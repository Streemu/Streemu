using System.Collections.Concurrent;
using System.Security.Cryptography;
using Streemu.Filme;
using Streemu.Net;

/// <summary>
/// Fechar o envio ou o download do arquivo no meio de uma leitura lenta (HD dormindo, pasta de rede, PC ocupado): o <c>Dispose</c> espera 500 ms e descarta as chaves, e o laço,
/// ao voltar, as usa. Exceção que sai de uma thread derruba o processo inteiro, com a live junto. O Emissor e o Receptor são os do app; o túnel e o log são de mentira (abaixo).
/// </summary>
static class FecharNoMeio
{
    static readonly TimeSpan Limite = TimeSpan.FromSeconds(10);
    static volatile string _caso = "";

    public static void Rodar(Action<string, Action> caso)
    {
        // sem isto a exceção solta só mataria o teste com a pilha na saída de erro; a linha FALHA diz qual caso derrubou o processo
        UnhandledExceptionEventHandler caiu = (_, e) =>
        {
            Console.WriteLine($"FALHA filme-envio-{_caso} : o processo cairia ({(e.ExceptionObject as Exception)?.GetType().Name} na thread {Thread.CurrentThread.Name})");
            Environment.Exit(1);
        };
        AppDomain.CurrentDomain.UnhandledException += caiu;
        void Um(string nome, Action f) => caso(nome, () => { _caso = nome; Streemu.Util.Log.Linhas.Clear(); f(); });

        Um("fechar-na-leitura-lenta", () =>
        {
            var t = new Tunnel();
            using var lendo = new ManualResetEventSlim();
            using var solta = new ManualResetEventSlim();
            Thread? laco = null;
            var e = new Emissor(t, _ => 5000, (_, _, _) => { laco = Thread.CurrentThread; lendo.Set(); solta.Wait(Limite); }, () => false);
            t.Arquivo!(Estado(t, seq: 1));
            Exige(lendo.Wait(Limite), "o envio não começou a ler o pedaço");
            e.Dispose();                       // desiste de esperar em 500 ms e descarta as chaves com a leitura em curso
            Exige(laco!.IsAlive, "o cenário devia fechar com a leitura ainda em curso");
            solta.Set();
            Exige(laco.Join(Limite), "o laço do envio não terminou");
            Exige(t.Enviados == 0, "nada devia sair depois de fechado");
            SemErroNoLog();
        });

        Um("receptor-erro-depois-de-fechar", () =>
        {
            // o tamanho do pedaço é o único ponto do laço do Receptor que o teste segura; a exceção é a que a chave descartada daria
            var t = new Tunnel();
            using var dentro = new ManualResetEventSlim();
            Thread? laco = null;
            var r = new Receptor(t, _ =>
            {
                laco = Thread.CurrentThread; dentro.Set();
                SpinWait.SpinUntil(() => t.Arquivo == null, Limite); // o Dispose já ligou o _fim
                throw new ObjectDisposedException("AesGcm");
            });
            r.Pedir([0u]);
            Exige(dentro.Wait(Limite), "o Receptor não pediu o pedaço");
            r.Dispose();
            Exige(laco!.Join(Limite), "o laço do Receptor não terminou");
            SemErroNoLog();
        });

        Um("pacote-atrasado-depois-de-fechar", () =>
        {
            // a thread do túnel pegou o tratador antes de o Dispose o tirar, e o Tunnel não tem catch em volta de ProcessPacket
            var t = new Tunnel();
            var e = new Emissor(t, _ => 5000, (_, _, _) => { }, () => false);
            var doEnvio = t.Arquivo!;
            var pkt = Estado(t, seq: 1);
            e.Dispose();
            doEnvio(pkt);
            var r = new Receptor(t, _ => 5000);
            var doReceptor = t.Arquivo!;
            r.Dispose();
            doReceptor(pkt);

            Span<byte> claro = stackalloc byte[Pacote.Max];
            var aes = new AesGcm(t.ChaveArquivo, 16);
            Exige(Pacote.Abrir(aes, pkt, claro, out _, out _, out _), "o pacote bom devia abrir");
            aes.Dispose();
            Exige(!Pacote.Abrir(aes, pkt, claro, out _, out _, out _), "com a chave descartada o pacote é inválido");
        });

        Um("erro-de-leitura-com-o-envio-aberto-vai-para-o-log", () =>
        {
            var t = new Tunnel();
            Thread? laco = null;
            using var leu = new ManualResetEventSlim();
            using var e = new Emissor(t, _ => 5000, (_, _, _) => { laco = Thread.CurrentThread; leu.Set(); throw new IOException("disco sumiu"); }, () => false);
            t.Arquivo!(Estado(t, seq: 1));
            Exige(leu.Wait(Limite) && laco!.Join(Limite), "o laço do envio devia parar");
            Exige(Streemu.Util.Log.Linhas.Any(l => l.Contains("o envio do arquivo parou")), "o motivo devia ir para o log");
        });

        AppDomain.CurrentDomain.UnhandledException -= caiu;
    }

    /// <summary>O estado de quem baixa, pedindo o pedaço 0 inteiro.</summary>
    static byte[] Estado(Tunnel t, uint seq)
    {
        var claro = new byte[17 + 6];
        claro[16] = 1;
        var pkt = new byte[Pacote.Max];
        using var aes = new AesGcm(t.ChaveArquivo, 16);
        return pkt[..Pacote.Selar(aes, Pacote.KEstado, 7, seq, claro, pkt)];
    }

    /// <summary>Só o "parou" dos laços: o TransferBoost pode registrar outra coisa (Windows que recusa a alta prioridade).</summary>
    static void SemErroNoLog() => Exige(!Streemu.Util.Log.Linhas.Any(l => l.Contains("parou")), "fechar não é defeito e não devia ir para o log: " + string.Join(" | ", Streemu.Util.Log.Linhas));

    static void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }
}

// ------------------------------------------------------------------ o que a Transferencia.cs usa do app, de mentira

namespace Streemu.Net
{
    public enum TunnelState { Connected, Lost }
    public enum CandKind { Direct, PeerRelay, ViaMyRelay }
    public sealed record Cand(CandKind Kind);

    /// <summary>Só o que o transporte do arquivo usa do túnel: sempre ligado e sem rede; conta o que sairia.</summary>
    public sealed class Tunnel
    {
        int _enviados;
        public int Enviados => Volatile.Read(ref _enviados);
        public Action<ReadOnlySpan<byte>>? Arquivo;
        public byte[] ChaveArquivo { get; } = new byte[32];
        public TunnelState State => TunnelState.Connected;
        public double RttMs => 1;
        public Cand? Target => null;
        public void SendArquivo(ReadOnlySpan<byte> data) => Interlocked.Increment(ref _enviados);
    }
}

namespace Streemu.Util
{
    public static class Log
    {
        public static readonly ConcurrentQueue<string> Linhas = new();
        public static void Info(string message) => Linhas.Enqueue(message);
    }
}

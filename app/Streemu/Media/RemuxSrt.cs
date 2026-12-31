using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using Streemu.Net;
using Streemu.Util;

namespace Streemu.Media;

/// <summary>Para onde a <see cref="PonteEntrada"/> escreve o TS (o ffmpeg de verdade, ou um de mentira no teste).</summary>
interface IRemux : IDisposable
{
    /// <summary>O player conectou. Uma vez.</summary>
    event Action? Abriu;
    /// <summary>Saiu sozinho (player fechou, erro).</summary>
    event Action? Morreu;
    /// <summary>Falso se a fila encheu (ninguém está lendo): o bloco e os anteriores foram jogados fora.</summary>
    bool Escrever(byte[] bloco);
    void Esvaziar();
}

/// <summary>
/// ffmpeg que só remuxa (-c copy) o TS que entra pela entrada padrão para um SRT em modo <c>listener</c> em 127.0.0.1, onde o player de sempre conecta.
/// Escreve numa thread própria: enquanto o player não conecta o ffmpeg para de ler, e quem recebe a rede não pode ficar preso nisso.
/// </summary>
sealed class RemuxSrt : IRemux
{
    const int MaiorFila = 12 * 1024 * 1024;
    /// <summary>No mesmo computador não há rede para absorver: 80 ms cobrem o agendador do Windows.</summary>
    public const int LatenciaMs = 80;

    readonly BlockingCollection<byte[]> _fila = new();
    readonly Process _ffmpeg;
    long _bytesNaFila;
    int _abriu, _fechado;

    public event Action? Abriu;
    public event Action? Morreu;

    public static string NovaSenha() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    public static int PortaLivre() => LocalRelay.FreeUdpPort();

    public RemuxSrt(int porta, string senha)
    {
        string url = $"srt://127.0.0.1:{porta}?mode=listener&latency={LatenciaMs * 1000}&passphrase={senha}&pbkeylen=16&transtype=live&pkt_size=1316";
        // -copyts e sem folga de muxer: o PTS que sai é o que a linha do tempo do RTP deu, sem atraso a mais
        string[] args =
        [
            "-hide_banner", "-loglevel", "info", "-nostats", "-fflags", "+nobuffer", "-probesize", "32768", "-analyzeduration", "100000", "-fpsprobesize", "0",
            "-f", "mpegts", "-i", "pipe:0", "-map", "0:v:0", "-map", "0:a:0", "-c", "copy", "-copyts",
            "-f", "mpegts", "-muxdelay", "0", "-muxpreload", "0", "-flush_packets", "1", url,
        ];
        _ffmpeg = Tools.Start(Tools.Ffmpeg, args, "navegador-entrada", redirectStdin: true, onStderr: l =>
        {
            // o ffmpeg só descreve a saída depois de o listener aceitar o player
            if (l.StartsWith("Output #0", StringComparison.Ordinal) && Interlocked.Exchange(ref _abriu, 1) == 0) Abriu?.Invoke();
        });
        _ffmpeg.Exited += (_, _) => { if (Volatile.Read(ref _fechado) == 0) Morreu?.Invoke(); };
        new Thread(Escoar) { IsBackground = true, Name = "navegador-entrada-ffmpeg" }.Start();
    }

    public bool Escrever(byte[] bloco)
    {
        if (Volatile.Read(ref _fechado) != 0) return true;
        if (Interlocked.Read(ref _bytesNaFila) > MaiorFila) { Esvaziar(); return false; }
        Interlocked.Add(ref _bytesNaFila, bloco.Length);
        try { _fila.Add(bloco); } catch (InvalidOperationException) { } // fechando
        return true;
    }

    public void Esvaziar()
    {
        while (_fila.TryTake(out var b)) Interlocked.Add(ref _bytesNaFila, -b.Length);
    }

    void Escoar()
    {
        try
        {
            var entrada = _ffmpeg.StandardInput.BaseStream;
            foreach (var bloco in _fila.GetConsumingEnumerable())
            {
                Interlocked.Add(ref _bytesNaFila, -bloco.Length);
                entrada.Write(bloco);
                if (_fila.Count == 0) entrada.Flush();
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { } // o ffmpeg saiu: o Exited avisa
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _fechado, 1) != 0) return;
        _fila.CompleteAdding();
        Tools.KillQuietly(_ffmpeg);
    }
}

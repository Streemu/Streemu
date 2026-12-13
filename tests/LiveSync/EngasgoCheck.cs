using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Streemu.Media;

/// <summary>
/// O engasgo do PC de quem transmite, com o ffmpeg do pin e o <see cref="LiveAudioPacer"/> de verdade: o ffmpeg para de ler o som por um instante e volta. Se o pacer
/// reancora o relógio antes de o ffmpeg ter a chance de pagar o atraso, o PTS do áudio fica para sempre atrás do vídeo, o ffmpeg segura o vídeo e o cfr repete quadros
/// (a live cai para 0 a 4 quadros reais por segundo até a captura reabrir). Fonte sintética: sem janela, captura de tela, dispositivo de som nem rede.
/// Uso: <c>LiveSyncTests.exe --engasgo [paradas em ms, separadas por vírgula]</c>; o padrão é o do campo, 700,1800.
/// </summary>
static class EngasgoCheck
{
    const int Fps = 60;
    const double ComecaAosS = 7, EsperaDepoisS = 4, MedeS = 8, MinimoAntes = 0.8, MinimoDepois = 0.5;

    const int PcOcupado = 2;

    public static int Run(string[] args)
    {
        int codigo = Tentar(args);
        if (codigo == PcOcupado) codigo = Tentar(args); // outra bateria no mesmo PC: uma segunda chance antes de reprovar
        return codigo == 0 ? 0 : 1;
    }

    static int Tentar(string[] args)
    {
        int i = Array.IndexOf(args, "--engasgo");
        int[] paradas = i + 1 < args.Length ? args[i + 1].Split(',').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray() : new[] { 700, 1800 };
        // o vídeo com a hora do relógio (RTCTIME), como o ddagrab: é o que faz o áudio atrasado segurar o vídeo
        string video = $"testsrc2=s=320x180:r={Fps},realtime=limit=0.03,setpts='if(eq(N,0),st(0,RTCTIME),0)*0+(RTCTIME-ld(0))/(TB*1000000)'[vcap]";
        var a = new List<string> { "-hide_banner", "-loglevel", "warning", "-stats", "-stats_period", "1" };
        a.AddRange(StreamSender.AudioInputArgs());
        a.AddRange(new[] { "-filter_complex", video, "-map", "[vcap]", "-map", "0:a:0",
            "-c:v", "libx264", "-preset", "ultrafast", "-tune", "zerolatency", "-b:v", "1000k", "-g", (Fps * 2).ToString(), "-bf", "0", "-fps_mode", "cfr", "-r", Fps.ToString() });
        a.AddRange(StreamSender.AudioEncoderArgs());
        a.AddRange(new[] { "-f", "mpegts", "-flush_packets", "1", "-muxdelay", "0", "-muxpreload", "0", "pipe:1" });

        var clock = Stopwatch.StartNew();
        var linhas = new List<(double S, int Quadros, int Repetidos)>();
        var outras = new List<string>();
        var ffmpeg = Tools.Start(Tools.Ffmpeg, a, "teste-engasgo", redirectStdin: true, binaryStdout: true, onStderr: linha =>
        {
            var f = Regex.Match(linha, @"frame=\s*(\d+)"); var d = Regex.Match(linha, @"dup=\s*(\d+)");
            lock (linhas)
            {
                if (f.Success) linhas.Add((clock.Elapsed.TotalSeconds, int.Parse(f.Groups[1].Value), d.Success ? int.Parse(d.Groups[1].Value) : 0));
                else if (linha.Trim() != "" && outras.Count < 5) outras.Add(linha.Trim());
            }
        });
        double fimDoEngasgo;
        string pacerNoFim;
        try
        {
            // o TS não interessa, mas tem que ser lido: pipe cheio travaria o ffmpeg por outro motivo
            new Thread(() => { var b = new byte[65536]; try { while (ffmpeg.StandardOutput.BaseStream.Read(b) > 0) { } } catch { } }) { IsBackground = true }.Start();
            using var porteiro = new Porteiro(ffmpeg.StandardInput.BaseStream, clock, ComecaAosS, paradas);
            using var pacer = new LiveAudioPacer();
            AudioPump.BeginPipe(ffmpeg.StandardInput.BaseStream);
            pacer.Attach(porteiro); // sem Push: o pacer manda silêncio no mesmo ritmo do som
            double limite = ComecaAosS + paradas.Sum() / 1000.0 + 10;
            while (porteiro.TerminouS == 0 && clock.Elapsed.TotalSeconds < limite && !ffmpeg.HasExited) Thread.Sleep(50);
            fimDoEngasgo = porteiro.TerminouS;
            if (fimDoEngasgo > 0)
                while (clock.Elapsed.TotalSeconds < fimDoEngasgo + EsperaDepoisS + MedeS && !ffmpeg.HasExited) Thread.Sleep(50);
            pacerNoFim = pacer.Snapshot().ToJsonString();
        }
        finally { Tools.KillQuietly(ffmpeg); }

        List<(double S, int Quadros, int Repetidos)> l; string avisos;
        lock (linhas) { l = linhas.ToList(); avisos = string.Join(" | ", outras); }
        var passos = l.Zip(l.Skip(1), (x, y) => (De: x.S, Ate: y.S, Saindo: y.Quadros - x.Quadros, Reais: y.Quadros - y.Repetidos - (x.Quadros - x.Repetidos))).ToList();
        Console.WriteLine($"      paradas {string.Join(" + ", paradas)} ms aos {ComecaAosS:0} s; o ffmpeg voltou a ler aos {fimDoEngasgo:0.0} s; a medida vale a partir de {fimDoEngasgo + EsperaDepoisS:0.0} s");
        Console.WriteLine("      hora (s)  " + string.Join(" ", passos.Select(p => $"{p.Ate,4:0.0}")));
        Console.WriteLine("      saindo    " + string.Join(" ", passos.Select(p => $"{p.Saindo,4}")));
        Console.WriteLine("      reais     " + string.Join(" ", passos.Select(p => $"{p.Reais,4}")));
        Console.WriteLine("      pacer     " + pacerNoFim);
        if (avisos != "") Console.WriteLine("      ffmpeg    " + avisos);

        if (fimDoEngasgo == 0) return Falha("o engasgo não chegou a acontecer (o ffmpeg saiu ou não leu o som)");
        // PC já sem dar conta antes do engasgo: o número de depois não diria nada sobre o relógio do áudio
        double antes = Media(passos.Where(p => p.De >= 3 && p.Ate <= ComecaAosS));
        if (antes < Fps * MinimoAntes) { Falha($"antes do engasgo já saíam só {antes:0} quadros reais/s: o PC está ocupado demais para este teste, rode de novo"); return PcOcupado; }
        var medidos = passos.Where(p => p.De >= fimDoEngasgo + EsperaDepoisS - 0.5).ToList();
        if (medidos.Count < 4) return Falha($"só {medidos.Count} segundos medidos depois do engasgo");
        double depois = Media(medidos);
        // metade do que saía antes: presa dá ~0,7/s e saudável ~60/s, então a folga é para o PC ocupado, não para o defeito
        if (depois < antes * MinimoDepois) return Falha($"depois do engasgo a live ficou em {depois:0.0} quadros reais/s (antes {antes:0.0}; esperado ao menos metade): o ffmpeg está repetindo quadros");
        Console.WriteLine($"OK    engasgo-do-host: {depois:0.0} quadros reais/s depois do engasgo (antes {antes:0.0})");
        return 0;
    }

    static int Falha(string motivo) { Console.WriteLine("FALHA engasgo-do-host: " + motivo); return 1; }

    static double Media(IEnumerable<(double De, double Ate, int Saindo, int Reais)> passos)
    {
        var p = passos.ToList();
        return p.Count == 0 ? 0 : p.Sum(x => x.Reais) / p.Sum(x => x.Ate - x.De);
    }

    /// <summary>Entre o pacer e o stdin do ffmpeg: prende uma escrita por parada, deixando UMA passar livre entre elas, e depois não atrapalha mais.</summary>
    sealed class Porteiro(Stream dentro, Stopwatch clock, double comecaAosS, int[] paradas) : Stream
    {
        int _proxima; bool _livre; double _terminou;
        public double TerminouS => Volatile.Read(ref _terminou);
        public override void Write(ReadOnlySpan<byte> b)
        {
            if (_proxima < paradas.Length && clock.Elapsed.TotalSeconds >= comecaAosS)
            {
                if (_livre) _livre = false;
                else
                {
                    Thread.Sleep(paradas[_proxima++]); _livre = true;
                    if (_proxima == paradas.Length) Volatile.Write(ref _terminou, clock.Elapsed.TotalSeconds);
                }
            }
            dentro.Write(b);
        }
        public override void Write(byte[] b, int o, int n) => Write(b.AsSpan(o, n));
        public override void Flush() => dentro.Flush();
        public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
        public override long Length => 0; public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override int Read(byte[] b, int o, int n) => throw new NotSupportedException();
        public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException(); public override void SetLength(long n) => throw new NotSupportedException();
    }
}

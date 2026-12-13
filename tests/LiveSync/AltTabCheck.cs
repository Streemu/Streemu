using System.Diagnostics;
using System.Text.Json.Nodes;
using Streemu.Media;

/// <summary>
/// O Alt+Tab da live com o ffmpeg do pin e o <see cref="LiveAudioPacer"/> de verdade: o som tem que VOLTAR depois da ida à tela de pausa e da volta à captura (caso
/// <c>alt-tab-som-volta</c>). No app, <c>ApplyPause</c> faz <c>Attach(null)</c>, mata o ffmpeg e abre outro (o da pausa, que só lê o stdin ~7 s depois de abrir; depois o da
/// captura, que só lê ~1,5 s depois), sempre com o MESMO pacer. No campo (2026-11-17) o ffmpeg novo ficava preso ao tempo real, o relógio nunca reancorava e o som virava
/// silêncio para sempre (<c>silencio_inserido_ms</c> e <c>descartado_ms</c> subindo 1 s/s). Aqui o ffmpeg só "começa a ler" no fim da espera porque a primeira escrita fica presa
/// (o cabeçalho WAV vai direto ao pipe, como no app) e o vídeo sintético com <c>realtime</c> prende o ffmpeg ao tempo real; o som real é o que SOBRA no TS que ele escreveu.
/// Uso: <c>LiveSyncTests.exe --alt-tab</c>. Sem janela, captura de tela, dispositivo de som nem rede.
/// </summary>
static class AltTabCheck
{
    const int Fps = 60;
    const double AtrasoPausaS = 7, AtrasoVoltaS = 1.5, VoltaS = 9, MedeS = 5, InicioS = 6;
    static readonly double[] PausasS = { 8.5, 4, 8.5 }; // a do meio volta ANTES de o ffmpeg da pausa ler o primeiro byte
    const double MinimoComSom = 0.90, MaiorSilencioS = 1.0, PotenciaDoSom = 0.05;
    const long TetoSilencioMs = 750, TetoDescartadoMs = 750;

    public static int Run(string[] args)
    {
        string dir = Path.Combine(Environment.GetEnvironmentVariable("STREEMU_TEST_DIR") is { Length: > 0 } t ? t : Path.GetTempPath(), "alt-tab-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try { return Tentar(dir); }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    static int Tentar(string dir)
    {
        var volta = new List<(string Nome, string Arquivo, long Silencio, long Descartado)>();
        var avisos = new List<string>();
        using var pacer = new LiveAudioPacer();
        var parar = new CancellationTokenSource();
        var produtor = new Thread(() => Produzir(pacer, parar.Token)) { IsBackground = true, Name = "teste-fonte-do-som" };
        produtor.Start();
        Fase? atual = null;
        string pacerNoFim;
        try
        {
            atual = Fase.Abrir(pacer, "captura", AtrasoVoltaS, Path.Combine(dir, "captura.ts"), avisos);
            Thread.Sleep(TimeSpan.FromSeconds(InicioS));
            for (int ciclo = 0; ciclo < PausasS.Length; ciclo++)
            {
                atual.Encerrar(pacer); // o ApplyPause(true): Attach(null), mata a captura, abre a pausa
                atual = Fase.Abrir(pacer, $"pausa-{ciclo + 1}", AtrasoPausaS, Path.Combine(dir, $"pausa-{ciclo + 1}.ts"), avisos);
                Thread.Sleep(TimeSpan.FromSeconds(PausasS[ciclo]));
                atual.Encerrar(pacer); // o ApplyPause(false): a volta à captura
                string nome = $"volta-{ciclo + 1}";
                atual = Fase.Abrir(pacer, nome, AtrasoVoltaS, Path.Combine(dir, nome + ".ts"), avisos);
                Thread.Sleep(TimeSpan.FromSeconds(VoltaS - MedeS));
                var a = pacer.Snapshot();
                Thread.Sleep(TimeSpan.FromSeconds(MedeS));
                var b = pacer.Snapshot();
                volta.Add((nome, atual.Arquivo, Campo(b, "silencio_inserido_ms") - Campo(a, "silencio_inserido_ms"), Campo(b, "descartado_ms") - Campo(a, "descartado_ms")));
            }
            atual.Encerrar(pacer); atual = null;
            pacerNoFim = pacer.Snapshot().ToJsonString();
        }
        finally { parar.Cancel(); atual?.Encerrar(pacer); }

        int falhas = 0;
        Console.WriteLine($"      pausa {AtrasoPausaS:0.#} s sem ler o stdin, volta {AtrasoVoltaS:0.#} s sem ler e depois tempo real; mede os {MedeS:0} s finais de {VoltaS:0} s (pausas {string.Join(" / ", PausasS)} s)");
        foreach (var v in volta)
        {
            var m = Medir(v.Arquivo);
            if (m == null) { Console.WriteLine($"      {v.Nome}: sem som decodificável (o ffmpeg não escreveu áudio)"); falhas++; continue; }
            var (duracao, comSom, maiorSilencio, zerosTotal, somTotal) = m.Value;
            Console.WriteLine($"      {v.Nome}: áudio de {duracao:0.0} s; nos {MedeS:0} s finais {comSom * 100:0}% com som, maior silêncio {maiorSilencio:0.0} s; no segmento inteiro {somTotal:0.0} s de som e {zerosTotal:0.0} s de zeros; no mesmo trecho o pacer inseriu {v.Silencio} ms de silêncio e descartou {v.Descartado} ms");
            if (duracao < MedeS) { Console.WriteLine($"FALHA alt-tab-som-volta: {v.Nome} escreveu só {duracao:0.0} s de áudio"); falhas++; }
            else if (comSom < MinimoComSom || maiorSilencio > MaiorSilencioS) { Console.WriteLine($"FALHA alt-tab-som-volta: {v.Nome} ficou sem som nos {MedeS:0} s finais ({comSom * 100:0}% com som, silêncio de até {maiorSilencio:0.0} s)"); falhas++; }
            else if (v.Silencio > TetoSilencioMs || v.Descartado > TetoDescartadoMs) { Console.WriteLine($"FALHA alt-tab-som-volta: {v.Nome} seguia inserindo silêncio ({v.Silencio} ms) ou descartando som ({v.Descartado} ms) nos {MedeS:0} s finais"); falhas++; }
        }
        Console.WriteLine("      pacer     " + pacerNoFim);
        // O ffmpeg novo que fica ~1,5 s sem ler paga, na abertura, mais de 500 ms da dívida: isso não é tempo perdido no meio da live, e contá-lo reabriria a captura depois de cada Alt+Tab.
        long perdidos = JsonNode.Parse(pacerNoFim)!["relogio_perdido"]!.GetValue<long>();
        if (perdidos != 0) { Console.WriteLine($"FALHA alt-tab-som-volta: relogio_perdido = {perdidos} (esperado 0): a recuperação da abertura foi lida como perda no meio da live"); falhas++; }
        if (avisos.Count > 0) Console.WriteLine("      ffmpeg    " + string.Join(" | ", avisos.Take(5)));
        if (falhas > 0) return 1;
        Console.WriteLine($"OK    alt-tab-som-volta: o som voltou nas {PausasS.Length} voltas da pausa (mínimo de {MinimoComSom * 100:0}% com som nos {MedeS:0} s finais)");
        return 0;
    }

    static long Campo(JsonObject o, string nome) => (long)(o[nome]?.GetValue<long>() ?? 0);

    /// <summary>Tom de 440 Hz em tempo real, em blocos de 20 ms, como o AudioPump entrega: o que o pacer não escrever vira silêncio ou descarte.</summary>
    static void Produzir(LiveAudioPacer pacer, CancellationToken parar)
    {
        int quadros = AudioPump.SampleRate / 50;
        var bloco = new byte[quadros * AudioPump.BlockAlign];
        long amostra = 0; var relogio = Stopwatch.StartNew(); long n = 0;
        while (!parar.IsCancellationRequested)
        {
            for (int i = 0; i < quadros; i++, amostra++)
            {
                float v = (float)(0.5 * Math.Sin(2 * Math.PI * 440 * amostra / AudioPump.SampleRate));
                BitConverter.TryWriteBytes(bloco.AsSpan(i * AudioPump.BlockAlign, 4), v);
                BitConverter.TryWriteBytes(bloco.AsSpan(i * AudioPump.BlockAlign + 4, 4), v);
            }
            pacer.Push(bloco);
            n++;
            double espera = n * 0.02 - relogio.Elapsed.TotalSeconds;
            if (espera > 0) Thread.Sleep(TimeSpan.FromSeconds(espera));
        }
    }

    /// <summary>Decodifica o TS e olha o que o ffmpeg de fato escreveu: (duração, fração dos blocos de 100 ms com som nos últimos MedeS, maior silêncio contínuo ali, zeros e som do segmento).</summary>
    static (double Duracao, double ComSom, double MaiorSilencio, double Zeros, double Som)? Medir(string ts)
    {
        if (!File.Exists(ts)) return null;
        var psi = new ProcessStartInfo(Tools.Ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var x in new[] { "-hide_banner", "-loglevel", "error", "-i", ts, "-vn", "-f", "f32le", "-ar", "48000", "-ac", "2", "pipe:1" }) psi.ArgumentList.Add(x);
        using var p = Process.Start(psi)!;
        p.ErrorDataReceived += (_, _) => { };
        var ms = new MemoryStream();
        var err = p.StandardError.ReadToEndAsync();
        p.StandardOutput.BaseStream.CopyTo(ms);
        p.WaitForExit(30000);
        var dados = ms.GetBuffer(); int quadros = (int)(ms.Length / AudioPump.BlockAlign);
        if (quadros < AudioPump.SampleRate / 10) return null;
        int bloco = AudioPump.SampleRate / 10, blocos = quadros / bloco;
        var comSom = new bool[blocos];
        for (int b = 0; b < blocos; b++)
        {
            float pico = 0;
            for (int i = 0; i < bloco; i += 8) pico = Math.Max(pico, Math.Abs(BitConverter.ToSingle(dados, (b * bloco + i) * AudioPump.BlockAlign)));
            comSom[b] = pico > PotenciaDoSom;
        }
        int dosUltimos = Math.Min(blocos, (int)(MedeS * 10));
        var fim = comSom.Skip(blocos - dosUltimos).ToArray();
        double maior = 0, corrente = 0;
        foreach (var s in fim) { corrente = s ? 0 : corrente + 0.1; maior = Math.Max(maior, corrente); }
        return (quadros / (double)AudioPump.SampleRate, fim.Count(s => s) / (double)Math.Max(1, fim.Length), maior, comSom.Count(s => !s) / 10.0, comSom.Count(s => s) / 10.0);
    }

    /// <summary>Um ffmpeg que escreve o TS num arquivo, ligado ao pacer por uma porta que prende a primeira escrita (o ffmpeg que ainda não lê o stdin).</summary>
    sealed class Fase
    {
        public string Arquivo = "";
        Process _ff = null!; Porta _porta = null!; Thread _leitor = null!; FileStream _saida = null!;

        public static Fase Abrir(LiveAudioPacer pacer, string nome, double atrasoS, string arquivo, List<string> avisos)
        {
            // o vídeo com a hora do relógio (RTCTIME), como o ddagrab: prende o ffmpeg ao tempo real, que é o que o áudio atrasado não consegue pagar
            string video = $"testsrc2=s=320x180:r={Fps},realtime=limit=0.03,setpts='if(eq(N,0),st(0,RTCTIME),0)*0+(RTCTIME-ld(0))/(TB*1000000)'[vcap]";
            var a = new List<string> { "-hide_banner", "-loglevel", "warning", "-nostats" };
            // o ffmpeg do campo só aceitava o som em tempo real (preso ao relógio do vídeo); "-re" na entrada do som dá isso de forma repetível: a dívida de uma parada nunca é paga
            var entrada = StreamSender.AudioInputArgs().ToList();
            entrada.Insert(entrada.Count - 2, "-re"); // antes do "-i pipe:0"
            a.AddRange(entrada);
            a.AddRange(new[] { "-filter_complex", video, "-map", "[vcap]", "-map", "0:a:0",
                "-c:v", "libx264", "-preset", "ultrafast", "-tune", "zerolatency", "-b:v", "1000k", "-g", (Fps * 2).ToString(), "-bf", "0", "-fps_mode", "cfr", "-r", Fps.ToString() });
            a.AddRange(StreamSender.AudioEncoderArgs());
            a.AddRange(new[] { "-f", "mpegts", "-flush_packets", "1", "-muxdelay", "0", "-muxpreload", "0", "pipe:1" });
            var f = new Fase { Arquivo = arquivo };
            f._ff = Tools.Start(Tools.Ffmpeg, a, "teste-" + nome, redirectStdin: true, binaryStdout: true, onStderr: l => { lock (avisos) if (l.Trim() != "") avisos.Add(nome + ": " + l.Trim()); });
            f._saida = File.Create(arquivo);
            f._leitor = new Thread(() => { var b = new byte[65536]; try { int n; while ((n = f._ff.StandardOutput.BaseStream.Read(b)) > 0) f._saida.Write(b, 0, n); } catch { } }) { IsBackground = true };
            f._leitor.Start();
            var stdin = f._ff.StandardInput.BaseStream;
            AudioPump.BeginPipe(stdin); // o cabeçalho WAV vai direto: cabe no pipe, não espera o ffmpeg ler
            f._porta = new Porta(stdin, atrasoS);
            pacer.Attach(f._porta);
            return f;
        }

        /// <summary>Como o ApplyPause: solta o pacer, mata o ffmpeg (a escrita presa falha, como num pipe cujo processo morreu) e fecha o arquivo.</summary>
        public void Encerrar(LiveAudioPacer pacer)
        {
            if (_ff == null) return;
            pacer.Attach(null);
            _porta.Cancelar();
            Tools.KillQuietly(_ff);
            _leitor.Join(3000);
            try { _saida.Dispose(); } catch { }
            _ff = null!;
        }
    }

    /// <summary>
    /// Entre o pacer e o stdin: a primeira escrita passa (no app ela já é presa pelo pipe de 4 KB só até o ffmpeg ler o primeiro pedaço, e é o fim dela que põe o relógio do
    /// pacer a andar) e a segunda só passa depois do atraso, o ffmpeg abrindo a captura/imagem; falha se o processo for morto antes. Depois passa direto e o ffmpeg dita o ritmo.
    /// </summary>
    sealed class Porta(Stream dentro, double atrasoS) : Stream
    {
        readonly ManualResetEventSlim _cancelada = new(false);
        int _escritas;
        public void Cancelar() => _cancelada.Set();
        public override void Write(ReadOnlySpan<byte> b)
        {
            if (++_escritas == 2) { if (_cancelada.Wait(TimeSpan.FromSeconds(atrasoS))) throw new IOException("processo encerrado"); }
            if (_cancelada.IsSet) throw new IOException("processo encerrado");
            dentro.Write(b);
        }
        public override void Write(byte[] b, int o, int n) => Write(b.AsSpan(o, n));
        public override void Flush() { if (_cancelada.IsSet) throw new IOException("processo encerrado"); dentro.Flush(); }
        public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
        public override long Length => 0; public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override int Read(byte[] b, int o, int n) => throw new NotSupportedException();
        public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException(); public override void SetLength(long n) => throw new NotSupportedException();
    }
}

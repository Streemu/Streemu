using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Text.Json.Nodes;
using Streemu.Util;

namespace Streemu.Media;

/// <summary>
/// Player de lives com ffplay e recuperação da decodificação por hardware via mpv/Direct3D 11.
/// </summary>
public sealed class Viewer
{
    /// <summary>Quanto esperar pelo mpv ao abrir a live direto pelo Direct3D 11 (o teste troca por um valor curto).</summary>
    internal static TimeSpan Direct3DPreparationTimeout = TimeSpan.FromSeconds(5);
    /// <summary>
    /// Quanto esperar pelo mpv na RECUPERAÇÃO de uma falha do Vulkan. Maior que o da abertura porque a live já está aberta e sem imagem, e cair na CPU
    /// custa mais que esperar: num PC AMD RDNA3 (2026-11-19) o mpv ainda baixava, terminou 1 s depois dos 5 s e a live inteira ficou na CPU.
    /// </summary>
    internal static TimeSpan Direct3DRecoveryPreparationTimeout = TimeSpan.FromSeconds(12);
    /// <summary>
    /// Quanto esperar pelo mpv quando só a placa o pede (<see cref="PlacaSemDecodificacaoVulkan"/>, sem outro motivo): sem ele a live abre como sempre abriu,
    /// então não vale fazer quem assiste esperar. O download segue em segundo plano e serve à próxima live.
    /// </summary>
    internal static TimeSpan Direct3DPlacaPreparationTimeout = TimeSpan.FromSeconds(2);
    /// <summary>Quanto o ffplay com hardware precisa rodar sem falha, depois do vídeo confirmado, para <see cref="VulkanWorked"/> valer (o teste troca por um valor curto).</summary>
    internal static TimeSpan VulkanWorkedAfter = TimeSpan.FromSeconds(30);
    /// <summary>Quanto a espera pelo mpv precisa passar para o palco avisar "Ajustando o player..." (esperas curtas, com o mpv já instalado, não piscam texto).</summary>
    internal static TimeSpan Direct3DPreparingNoticeAfter = TimeSpan.FromMilliseconds(300);
    /// <summary>
    /// Depois da falta de memória do Vulkan o ffplay só é encerrado depois deste tempo: a linha <c>get_buffer() failed</c> (a assinatura das RDNA3) chega
    /// logo depois da do OUT_OF_DEVICE_MEMORY, e matar o ffplay na primeira a perderia.
    /// </summary>
    internal static TimeSpan MemoryFailureKillDelay = TimeSpan.FromMilliseconds(300);
    /// <summary>
    /// Depois de um reset do driver (<see cref="MotivoMidia.DispositivoRemovido"/>), quanto esperar antes da segunda tentativa do Direct3D 11. LIV-140
    /// (2026-11-23): o mpv abria ~1,4 s depois do reset, e a captura do mesmo PC ainda falhava 2,3 s depois e só voltou em 5,3 s; o D3D11 batia no driver
    /// ainda voltando e a live caía na CPU. O teste troca por um valor curto.
    /// </summary>
    internal static TimeSpan Direct3DRetryDelay = TimeSpan.FromMilliseconds(1500);
    /// <summary>Até quanto depois do reset do driver a primeira falha do Direct3D 11 ainda vale uma segunda tentativa (passado isso, não foi o driver voltando).</summary>
    internal static TimeSpan Direct3DRetryWindow = TimeSpan.FromSeconds(12);
    /// <summary>
    /// Depois que o mpv sai sozinho de uma live que ele já estava mostrando, quanto esperar antes de chamar isso de queda (<see cref="Drop"/>). Quando
    /// quem transmite encerra a live, o SRT fecha e o mpv sai alguns instantes antes de a mensagem "parou de transmitir" chegar pela sala; o Stop()
    /// dessa mensagem, dentro deste prazo, tira o aviso e o evento de telemetria (não é queda). O teste troca por um valor curto.
    /// </summary>
    internal static TimeSpan DropGrace = TimeSpan.FromSeconds(3);
    /// <summary>De quanto em quanto tempo a sincronia do mpv vai para o log (a linha chega ~20 vezes por segundo).</summary>
    internal static readonly TimeSpan StatusLogEvery = TimeSpan.FromSeconds(10);
    static readonly TimeSpan Direct3DPlaybackTimeout = TimeSpan.FromSeconds(8);
    Process? _player;
    volatile bool _stopRequested;
    // Reopen também é chamado por threads de fundo (a vigia do player) além da UI: a guarda tem que ser atômica, senão dois pedidos juntos abrem dois mpv
    int _reopeningFlag;
    bool _reopening => Volatile.Read(ref _reopeningFlag) != 0;
    // a segunda tentativa do Direct3D 11 depois do reset do driver vale uma vez por recuperação
    int _retryDirect3DAfterReset;
    long _deviceLostAtMs;
    bool _direct3DActive;
    // O Direct3D 11 foi só PREFERIDO nesta abertura (live acima de 60 FPS, placa que não decodifica pelo Vulkan ou palco da casca) e ainda não houve falha do
    // Vulkan: se ele não ficar disponível ou falhar, a volta é o ffplay com Vulkan (o que a live usaria sem a preferência), não a CPU. Vale uma vez: depois da
    // volta, o caminho de recuperação é o normal.
    bool _direct3DOnlyPreferred;
    // 1 = o Direct3D 11 preferido ficou sem vídeo ou caiu, e a falha espera o ffplay da volta mostrar vídeo para contar: sem vídeo nele, a culpa era da rede
    // ou de quem transmite
    int _falhaPreferidoPendente;
    sealed record PlayerFailure(string Reason, Telemetria.MotivoMidia Motivo);
    /// <summary>A última linha de estado do mpv (<c>--term-status-msg</c>): áudio menos vídeo, descartes e os FPS que o mpv lê do fluxo (nulo se não disse).
    /// <paramref name="VfFps"/>: o fps que o mpv MEDE na saída do decodificador (<c>estimated-vf-fps</c>); é o que a <see cref="VigiaDoPlayer"/> usa, porque o <c>container-fps</c> (<paramref name="Fps"/>) veio 0 a live inteira no campo.</summary>
    internal sealed record Direct3DSample(int? AudioVideoMs, int RenderDrops, int DecoderDrops, int? Fps = null, int? VfFps = null);
    volatile Direct3DSample? _direct3DSample;
    // descartes/s na exibição (janela de ~1 s, só a thread de stdout escreve; double de 64 bits é atômico em x64); NaN sem medida
    double _dropRatePerS = double.NaN;
    volatile bool _videoSeen;
    readonly VigiaDoPlayer _vigia = new();
    // o botão de conserto da barra (spec 049): a regra é pura (Media/ConsertoManual.cs); aqui só se executam as ações e se medem as amostras da vigia
    readonly ConsertoManual _conserto;
    volatile bool _consertoVigiaViu;
    // fase B (spec 049): o conserto que terminou em "não voltou" avisa o host (TravouAqui) e espera até 5 s pela resposta; o conserto_manual sai só quando ela chega, o prazo acaba ou o player fecha
    readonly EsperaDaRespostaDoHost _hostEspera = new();
    readonly object _adiadoGate = new();
    (DecisaoDoConserto Decisao, bool VigiaViu)? _adiado;
    // quando a vigia pediu a última reabertura: um clique logo depois é "cedo demais" (o conserto não reabre por cima dela)
    const long SemReaberturaDaVigia = long.MinValue;
    long _vigiaReabriuEm = SemReaberturaDaVigia;
    // a reabertura da vigia dura do pedido até a primeira amostra do player novo (o mpv com D3D pode levar mais de 5 s até a primeira imagem); o teto evita bloquear o botão se ela nunca chega
    int _vigiaAguardaImagem, _vigiaPlayerNovoAbriu;
    const int VigiaOcupadoTetoMs = 15_000;
    // pipe do --input-ipc-server do mpv da live atual (nulo no ffplay); a vigia só manda "drop-buffers" por ele
    volatile string? _ipc;
    // a tentativa em que a vigia viu a imagem travar: é a ela que a recuperação (ou a desistência) pertence, mesmo depois de reabrir o player
    Telemetria.CaminhoMidia.Tentativa? _tentativaDaTrava;
    volatile int _fpsAnunciado, _ffplayFps;
    int _hz = VigiaDoPlayer.HzPadrao;
    long _hzLidoEm, _vigiaFfplayEm;
    long _srtDiscarded;

    /// <summary>
    /// O player (ffplay ou mpv) abriu e já mostrou vídeo neste ciclo de vida. Volta a falso a cada abertura ou reabertura do player. O aviso de qualidade
    /// da live (<c>QualidadeDaLive</c>) só começa a medir depois disto: antes não há imagem para ficar borrada.
    /// </summary>
    public bool VideoSeen => _videoSeen;

    /// <summary>A vigia viu a imagem travar neste PC com a rede limpa e o app está recuperando (a bolinha de qualidade diz isso).</summary>
    public bool PlayerTravado => _vigia.Travado;
    /// <summary>A vigia esgotou as tentativas de recuperar: só fechar e abrir a live de novo resolve (a bolinha diz isso).</summary>
    public bool PlayerDesistiu => _vigia.Desistiu;
    /// <summary>
    /// Os quadros por segundo que a qualidade anunciada pelo transmissor diz (0 = não sabe): o plano B da vigia quando o player não mede o fps do fluxo. Quem mostra a
    /// qualidade (<c>PlayerOverlay</c>) atualiza a cada amostra.
    /// </summary>
    public int FpsAnunciado { get => _fpsAnunciado; set => _fpsAnunciado = Math.Clamp(value, 0, 1000); }
    /// <summary>
    /// Lê a taxa de atualização (Hz) do monitor onde a janela <c>hwnd</c> está; nulo = não sabe (vale 60). Ligado pelo <c>PlayerOverlay</c> (o Viewer compila
    /// sem a tela, nos testes).
    /// </summary>
    public Func<IntPtr, int?>? HzDoMonitor { get; set; }

    /// <summary>
    /// Pacotes que o SRT do player desistiu de esperar desde que o Viewer existe (total; quem mede faz a diferença). Vem das linhas <c>RCV-DROPPED N packet(s)</c>
    /// do stderr do ffplay e do mpv (<see cref="SrtDescartes"/>): é o que vira borrão na imagem.
    /// </summary>
    public long SrtDiscarded => Interlocked.Read(ref _srtDiscarded);

    void CountSrtDrops(string line)
    {
        if (SrtDescartes.Contar(line) is > 0 and var n) Interlocked.Add(ref _srtDiscarded, n);
    }

    /// <summary>
    /// O mpv terminou ("End of file") numa live que já estava mostrando, sem a pessoa fechar a janela, sem o app pedir e sem o transmissor encerrar a live.
    /// <paramref name="PlayerBehind"/>: o player é que não acompanhou (o SRT estourou e o mpv estava com atraso grande ou descartando quadros); senão
    /// a conexão caiu por outro motivo (internet de quem transmite ou de quem assiste, PC do transmissor), que daqui não dá para separar.
    /// LIV-178 (2026-11-25): numa live de 3440x1370 a 120 FPS o buffer do SRT enchia em 1m52s, o mpv saía e a janela sumia sem aviso, 7 vezes.
    /// </summary>
    public sealed record PlayerDrop(bool PlayerBehind, int? Fps, int WatchedSeconds)
    {
        /// <summary>O aviso para quem assiste: o motivo provável e o que fazer. Os FPS só entram na dica quando passam de 60.</summary>
        public string Notice() => PlayerBehind
            ? "O player não conseguiu acompanhar a live e a conexão caiu. Entre de novo; se repetir, "
                + (Fps is > 60 ? "peça ao amigo para transmitir a 60 FPS." : "peça ao amigo para baixar a qualidade da transmissão.")
            : "A conexão caiu e a live fechou por aqui. Entre de novo; se repetir, veja se a internet de quem transmite está estável.";
    }

    /// <summary>Áudio menos vídeo (em módulo) a partir do qual o mpv conta como atrasado, para separar "o player não acompanhou" de "a conexão caiu".</summary>
    internal const int PlayerBehindAvMs = 2000;
    /// <summary>Quadros descartados (exibição + decodificador) nos últimos 10 a 20 s a partir dos quais o mpv conta como não acompanhando.</summary>
    internal const int PlayerBehindDrops = 10;

    /// <summary>
    /// O player não acompanhou a live: o SRT do ffmpeg estourou (<paramref name="srtSignal"/>) <b>e</b> a última amostra do mpv mostrava atraso grande
    /// (<see cref="PlayerBehindAvMs"/>, para qualquer lado) ou os descartes vinham subindo (<see cref="PlayerBehindDrops"/>). O SRT estourando sozinho também
    /// acontece quando a rede do transmissor cai, então ele sozinho não acusa o player.
    /// </summary>
    internal static bool PlayerFellBehind(bool srtSignal, Direct3DSample? last, int dropsGrowth) =>
        srtSignal && (last?.AudioVideoMs is { } av && Math.Abs((long)av) > PlayerBehindAvMs || dropsGrowth >= PlayerBehindDrops);

    /// <summary>
    /// Preenchido antes de <see cref="Exited"/> quando o player saiu sozinho (ver <see cref="PlayerDrop"/>); nulo quando alguém pediu para parar, a pessoa
    /// fechou a janela ou o player já saiu de outro jeito. Quem trata o <see cref="Exited"/> mostra o aviso só se isto não for nulo.
    /// </summary>
    public volatile PlayerDrop? Drop;

    /// <summary>
    /// O que se aprende das linhas do mpv (stdout e stderr) numa abertura: o SRT do ffmpeg que estoura e o motivo que o mpv dá ao sair
    /// ("Exiting... (Quit)" quando a janela é fechada, "(End of file)" quando o vídeo acaba ou a conexão cai).
    /// </summary>
    sealed class Direct3DRun
    {
        public readonly Stopwatch Playing = new();
        public volatile bool SrtFull, SrtSequence;
        public volatile string? ExitReason;
        public long LastStatusLogMs, LastVigiaMs, UltimaLinhaMs;
        /// <summary>A amostra entra pela thread do stdout e, com a linha parada, pela leitura do pipe.</summary>
        public readonly object Trava = new();
        // descartes (exibição + decodificador) vistos há 10 a 20 s e agora, para saber se vinham subindo quando o mpv saiu
        long _checkpointMs;
        int _checkpointDrops, _previousCheckpointDrops, _lastDrops;

        public void Track(Direct3DSample sample, long nowMs)
        {
            _lastDrops = sample.RenderDrops + sample.DecoderDrops;
            if (_checkpointMs == 0) { _checkpointMs = nowMs; _checkpointDrops = _previousCheckpointDrops = _lastDrops; }
            else if (nowMs - _checkpointMs >= (long)StatusLogEvery.TotalMilliseconds)
            {
                _previousCheckpointDrops = _checkpointDrops;
                _checkpointDrops = _lastDrops;
                _checkpointMs = nowMs;
            }
        }

        /// <summary>Quadros descartados desde a medida de 10 a 20 s atrás.</summary>
        public int DropsGrowth => _lastDrops - _previousCheckpointDrops;

        // taxa de descarte na exibição (quadros/s) numa janela de ~1 s, para o "quadros_mostrados_s" do snapshot; NaN até a primeira janela fechar
        long _rateMs; int _rateDrops;
        public double DropRatePerS { get; private set; } = double.NaN;

        public void TrackRate(Direct3DSample sample, long nowMs)
        {
            if (_rateMs == 0 || sample.RenderDrops < _rateDrops) { _rateMs = nowMs; _rateDrops = sample.RenderDrops; return; }   // contador voltou: recomeça
            if (nowMs - _rateMs < 1000) return;
            DropRatePerS = (sample.RenderDrops - _rateDrops) * 1000.0 / (nowMs - _rateMs);
            _rateMs = nowMs; _rateDrops = sample.RenderDrops;
        }

        public void Observe(string line)
        {
            if (line.Contains("No room to store", StringComparison.OrdinalIgnoreCase)) SrtFull = true;
            if (line.Contains("SEQUENCE DISCREPANCY", StringComparison.OrdinalIgnoreCase)) SrtSequence = true;
            if (ParseMpvExitReason(line) is { } reason) ExitReason = reason;
        }
    }

    /// <summary>"Exiting... (End of file)" → "End of file"; "Exiting... (Quit)" → "Quit". Nulo se a linha não é essa.</summary>
    internal static string? ParseMpvExitReason(string line)
    {
        const string prefix = "Exiting... (";
        var l = line.Trim();
        return l.StartsWith(prefix, StringComparison.Ordinal) && l.EndsWith(')') && l.Length > prefix.Length + 1 ? l[prefix.Length..^1] : null;
    }

    /// <summary>
    /// A linha <c>STREEMU_MPV_STATUS av descartes_exibicao descartes_decodificador [fps [fps_medido]]</c> (ver <see cref="Direct3DArgs"/>); "nan" no áudio-vídeo
    /// (ainda sem áudio) vira sem medida. Aceita as linhas de 4 e 5 campos de antes (sem o FPS medido, sem os FPS). Nulo se não é essa linha.
    /// </summary>
    internal static Direct3DSample? ParseMpvStatus(string line)
    {
        var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length is not (4 or 5 or 6) || fields[0] != "STREEMU_MPV_STATUS"
            || !int.TryParse(fields[2], out int renderDrops) || !int.TryParse(fields[3], out int decoderDrops))
            return null;
        int? avMs = double.TryParse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double av) && double.IsFinite(av)
            ? (int)Math.Clamp(Math.Round(av * 1000), int.MinValue, int.MaxValue) : null;
        int? fps = fields.Length >= 5 && double.TryParse(fields[4], NumberStyles.Float, CultureInfo.InvariantCulture, out double f) && f is > 0 and < 1000
            ? (int)Math.Round(f) : null;
        int? vfFps = fields.Length == 6 && double.TryParse(fields[5], NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v is > 0 and < 1000
            ? (int)Math.Round(v) : null;
        return new Direct3DSample(avMs, renderDrops, decoderDrops, fps, vfFps);
    }

    /// <summary>A linha que vai para o log, de tempos em tempos, com a última sincronia do mpv (a live de 120 FPS do LIV-178 chegou com 0 descartes e o vídeo na metade da velocidade).</summary>
    internal static string StatusLogText(Direct3DSample s) =>
        $"Player (mpv): áudio menos vídeo {(s.AudioVideoMs is { } av ? $"{av} ms" : "sem medida")}, quadros descartados {s.RenderDrops} na exibição e {s.DecoderDrops} no decodificador"
        + (s.Fps is { } fps ? $", {fps} FPS no fluxo." : ".");

    /// <summary>Verdadeiro uma vez a cada <paramref name="every"/>; <paramref name="lastMs"/> começa em 0 (a primeira amostra sempre vai para o log).</summary>
    internal static bool StatusLogDue(ref long lastMs, long nowMs, TimeSpan every)
    {
        if (lastMs != 0 && nowMs - lastMs < (long)every.TotalMilliseconds) return false;
        lastMs = nowMs;
        return true;
    }
    Process? _lastCpuProcess;
    TimeSpan _lastPlayerCpu;
    long _lastPlayerCpuAt;
    int? _playerCpuPerCore;
    // telemetria do caminho de mídia (Telemetria/CaminhoMidia.cs): só observa; a recuperação abaixo continua decidindo sozinha
    readonly Telemetria.CaminhoMidia.Tentativas _midia = new(Telemetria.CaminhoMidia.Viewer);

    // Chamado a cada amostra da telemetria. Reabrir o player começa uma medida nova.
    public int? SampleCpuPerCore()
    {
        var player = _player;
        try
        {
            if (player is not { HasExited: false }) return null;
            var cpu = player.TotalProcessorTime;
            long now = Environment.TickCount64;
            long elapsed = now - _lastPlayerCpuAt;
            if (!ReferenceEquals(_lastCpuProcess, player)) _playerCpuPerCore = null;
            else if (elapsed > 0) _playerCpuPerCore = (int)Math.Round((cpu - _lastPlayerCpu).TotalMilliseconds * 100 / elapsed);
            _lastCpuProcess = player;
            _lastPlayerCpuAt = now;
            _lastPlayerCpu = cpu;
            return _playerCpuPerCore;
        }
        catch (InvalidOperationException) { return null; }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }

    public JsonObject PlaybackSnapshot()
    {
        if (!_direct3DActive) return Sync.Snapshot();
        var sample = _direct3DSample;
        var o = new JsonObject
        {
            ["medida"] = sample == null ? "sem_medida_recente" : "relogios_do_player",
            ["decodificador"] = Decoder,
            ["audio_menos_video_ms"] = sample?.AudioVideoMs,
            ["quadros_descartados_exibicao"] = sample?.RenderDrops,
            ["quadros_descartados_decodificador"] = sample?.DecoderDrops,
        };
        AcrescentarMedidasDeFps(o, sample, _dropRatePerS, _hz);
        return o;
    }

    /// <summary>
    /// Acrescenta ao snapshot as medidas de fps (só as que existem; nunca 0 no lugar de "sem medida"): <c>vf_fps</c> (<c>estimated-vf-fps</c>, o que o mpv mede na saída do
    /// decodificador; substitui o container-fps, que vem 0 em live SRT/MPEG-TS), <c>fps_container</c> (<c>container-fps</c>) e <c>quadros_mostrados_s</c>. Esta última
    /// é DERIVADA, não lida do mpv: vf_fps menos a taxa de descarte na exibição (<c>frame-drop-count</c>, já lido na linha de estado) numa janela de ~1 s, limitada a [0, Hz].
    /// Não há contador direto barato (<c>estimated-display-fps</c> seria uma propriedade nova por segundo), então reaproveita o que a linha de estado já traz.
    /// </summary>
    internal static void AcrescentarMedidasDeFps(JsonObject o, Direct3DSample? sample, double dropRatePerS, int hz)
    {
        if (sample == null) return;
        if (sample.Fps is { } fc and > 0) o["fps_container"] = (double)fc;
        if (sample.VfFps is not { } vf) return;   // sem o fps medido não há o que derivar
        o["vf_fps"] = (double)vf;
        if (double.IsFinite(dropRatePerS))
            // Hz desconhecido (0) não pode virar teto de 1 quadro/s: aí só o piso 0 vale
            o["quadros_mostrados_s"] = Math.Round(hz > 0 ? Math.Clamp(vf - dropRatePerS, 0, hz) : Math.Max(vf - dropRatePerS, 0), 1);
    }
    int _relayPort, _latencyMs;
    /// <summary>Latência do SRT deste player (ms). Ler dá a que está em uso; trocar vale na PRÓXIMA abertura (<see cref="LiveUrl"/> lê a cada <c>Launch</c>), sem reabrir.</summary>
    public int LatencyMs { get => _latencyMs; set => _latencyMs = value; }
    string _passphrase = "", _title = "";
    readonly Dictionary<string, int> _errors = new();
    public ViewerSync Sync { get; } = new();

    public Viewer()
    {
        int? PlayerPid() => _player is { HasExited: false } p ? p.Id : null;
        Window = new PlayerWindow(PlayerPid);
        Audio = new PlayerAudio(PlayerPid);
        _conserto = new ConsertoManual(ms => _vigia.PodeReabrirManual(ms));
    }

    // ------------------------------------------------------------------ player hospedado (palco das lives na casca web)

    /// <summary>
    /// Dá o HWND da peça onde o mpv deve abrir (<c>--wid</c>). Lido em TODA abertura (inclusive <see cref="Reopen"/> e recuperação), de qualquer thread: quem liga tem de ser
    /// seguro fora da thread da tela (<c>PalcoNativo.Peca</c> é). Nulo (o padrão) = o player abre numa janela própria, igual a antes. Devolver zero, lançar ou dar um HWND que
    /// já não existe também abre na janela própria, com uma linha no log. Com o hospedeiro, o player segue a regra de sempre (ffplay, em janela própria que segue a peça;
    /// mpv na peça só quando a live pede o Direct3D 11): ver <see cref="PalcoPrefereMpv"/>. O ffplay nunca é hospedado.
    /// </summary>
    public Func<IntPtr>? Hospedeiro { get; set; }

    /// <summary>Só telemetria: o palco da casca passou a desenhar na tela de sempre (a casca morreu). Ligado junto do <see cref="Hospedeiro"/>.</summary>
    public Func<bool>? PalcoEmReserva { get; set; }
    /// <summary>A live está no palco da interface web agora? (telemetria: campo <c>interface</c>)</summary>
    public bool NaInterfaceWeb => Hospedeiro != null && PalcoEmReserva?.Invoke() != true;
    /// <summary>O caminho do player com a interface de agora; <paramref name="hospedado"/> nulo = ainda não se sabe.</summary>
    Func<System.Text.Json.Nodes.JsonObject?> Caminho(string decodificador, string renderizador, bool? hospedado) =>
        Telemetria.CaminhoMidia.NaInterface(Telemetria.CaminhoMidia.CaminhoDoPlayer(decodificador, renderizador, IsPreview, OpenAt), NaInterfaceWeb, hospedado);

    /// <summary>
    /// A janela própria seguida no palco da casca é escondida pelo próprio palco enquanto a live abre ou reabre. Só o conserto pedido pela pessoa não toma isso por "fora": o prazo dele anda e ele
    /// recebe as amostras (quem tira o vídeo da vista avisa por <see cref="ForaDeVista"/> e pelo anfitrião do <see cref="ConsertoPasso"/>). Para o resto (vigia sem conserto, linha parada,
    /// "não voltou" mandado ao host) janela escondida segue sendo fora: live atrás de outra em tela cheia não é medida nem reabre sozinha. Sem <see cref="Hospedeiro"/> (interface antiga) e no mpv hospedado, vale a janela.
    /// </summary>
    bool SeguidaNaCasca => Hospedeiro != null && !Window.Hospedada;
    bool EscondidaForaDoConserto() => !SeguidaNaCasca && Window.IsHidden;

    /// <summary>
    /// A ÚNICA escolha do player no palco da casca. Falso: a regra da interface antiga (ffplay, em janela própria que segue a peça; o mpv hospedado só quando preciso), porque o mpv gasta
    /// mais CPU (4 lives 720p60: 50 a 52% de um núcleo contra 20 a 22%, e CPU pesa mais que memória aqui; DESCOBERTAS, 2026-12-24). Verdadeiro: toda live tenta o mpv dentro da peça.
    /// </summary>
    internal const bool PalcoPrefereMpv = false;
    /// <summary><c>STREEMU_TEST_PALCO_MPV</c> (só instância de teste: <c>STREEMU_TEST_DIR</c> ou <c>STREEMU_NOSTATE=1</c>): 1 força o mpv hospedado, 0 força o ffplay; sem ela vale <see cref="PalcoPrefereMpv"/>.</summary>
    static bool PreferirMpvNoPalco() => (Environment.GetEnvironmentVariable("STREEMU_TEST_DIR") != null || Environment.GetEnvironmentVariable("STREEMU_NOSTATE") == "1"
        ? Environment.GetEnvironmentVariable("STREEMU_TEST_PALCO_MPV") : null) switch { "1" => true, "0" => false, _ => PalcoPrefereMpv };
    volatile bool _hospedado;
    /// <summary>
    /// <see cref="Hospedado"/> mudou (abriu na peça, caiu para a janela própria do ffplay, parou). Qualquer thread, inclusive a que chamou <see cref="Start"/>; quem ouve leva para a sua.
    /// </summary>
    public event Action? HospedagemMudou;
    /// <summary>
    /// Só com <see cref="Hospedeiro"/>: a janela própria do ffplay acabou de aparecer (<see cref="PlayerWindow.Handle"/> já vale), uma vez por abertura. É a hora de posicioná-la
    /// ou escondê-la. Vem da thread que lê o ffplay, na primeira linha de estado dele.
    /// </summary>
    public event Action? JanelaPropriaApareceu;
    void DefinirHospedado(bool sim)
    {
        if (_hospedado == sim) return;
        _hospedado = sim;
        HospedagemMudou?.Invoke();
    }
    /// <summary>A última abertura foi o mpv dentro da peça. Falso antes de abrir, com o ffplay (também na queda para ele), na prévia e depois do <see cref="Stop"/>: aí a janela é "seguida".</summary>
    public bool Hospedado => _hospedado;
    volatile bool _foraDeVista, _pecaPequena;
    // o pipe do mpv hospedado que já mostrou vídeo: só aí dá para mandar vid=no (antes disso derrubaria a confirmação do d3d11va)
    volatile string? _ipcPronto;
    readonly SemaphoreSlim _estadoDaPecaGate = new(1, 1);
    // o que já foi mandado ao processo atual do mpv (só dentro do gate): processo novo começa com os padrões dele
    string? _estadoIpc;
    bool _estadoFora, _estadoPequena;
    // os padrões do mpv do app (--list-options) para voltar da peça pequena; o teste com mpv de verdade confere que batem
    internal const string EscalaPadrao = "lanczos", ReducaoPadrao = "hermite";

    /// <summary>
    /// A peça não está à vista (outra tela da casca, janela minimizada): o mpv para de decodificar o vídeo (<c>vid=no</c>), o som continua, e a vigia e o conserto
    /// tratam como janela fora. Idempotente; reaplicado depois de reabrir. Não faz nada no mpv se o player não está hospedado (a janela seguida quem esconde é quem chama; escondida, a vigia a
    /// trata como fora e só o conserto ativo segue, ver <c>SeguidaNaCasca</c>).
    /// </summary>
    public void ForaDeVista(bool fora)
    {
        if (_foraDeVista == fora) return;
        _foraDeVista = fora;
        Interlocked.Increment(ref _vistaEpoca); // a espera pelo quadro de um vid=auto anterior não vale mais
        // a amostra seguinte com a janela à vista refaz a base e dá a graça (mesmo sem nenhuma amostra enquanto fora)
        if (fora) _vigiaEsperandoJanela = true;
        AplicarEstadoDaPeca();
    }

    /// <summary>Peça pequena usa a escala barata (<c>bilinear</c>) no mpv; volta ao padrão quando cresce. Idempotente; reaplicado depois de reabrir.</summary>
    public void PecaPequena(bool pequena)
    {
        if (_pecaPequena == pequena) return;
        _pecaPequena = pequena;
        AplicarEstadoDaPeca();
    }

    /// <summary>Manda ao mpv hospedado o que mudou, numa thread de fundo (nunca na da tela). Cada tarefa lê o desejado mais recente, então pedidos seguidos convergem.</summary>
    void AplicarEstadoDaPeca()
    {
        if (_ipcPronto == null) return;
        _ = Task.Run(async () =>
        {
            await _estadoDaPecaGate.WaitAsync().ConfigureAwait(false);
            try
            {
                for (int falhas = 0; ; )
                {
                    var ipc = _ipcPronto;
                    if (ipc == null || _stopRequested) return;
                    if (_estadoIpc != ipc) { _estadoIpc = ipc; _estadoFora = false; _estadoPequena = false; }
                    bool fora = _foraDeVista, pequena = _pecaPequena;
                    int epoca = Volatile.Read(ref _vistaEpoca);
                    if (fora != _estadoFora && await MandarAoMpv(ipc, "vid", fora ? "no" : "auto").ConfigureAwait(false))
                    {
                        _estadoFora = fora;
                        if (!fora) _ = ExigirQuadroAsync(ipc, epoca, Environment.TickCount64);
                    }
                    if (pequena != _estadoPequena
                        && await MandarAoMpv(ipc, "scale", pequena ? "bilinear" : EscalaPadrao).ConfigureAwait(false)
                        && await MandarAoMpv(ipc, "dscale", pequena ? "bilinear" : ReducaoPadrao).ConfigureAwait(false)) _estadoPequena = pequena;
                    if (_foraDeVista == _estadoFora && _pecaPequena == _estadoPequena) return;
                    if (++falhas > TentativasDoEstado) break;
                    await Task.Delay(EsperaEntreTentativasMs * falhas).ConfigureAwait(false);
                }
                // sem religar o vídeo a pessoa ficaria só com o som: um player novo nasce com ele
                if (!_foraDeVista && _estadoFora) ReabrirSemVideo("o mpv não aceitou religar o vídeo");
            }
            finally { _estadoDaPecaGate.Release(); }
        });
    }

    const int TentativasDoEstado = 4, EsperaEntreTentativasMs = 150;
    /// <summary>Quanto esperar pelo primeiro quadro depois de religar o vídeo (o d3d11va volta no próximo quadro-chave, ~1 s medido). O teste troca por um valor curto.</summary>
    internal static TimeSpan QuadroAposVidAutoPrazo = TimeSpan.FromSeconds(5);
    int _vistaEpoca;
    long _quadroEm; // quando a última linha de estado do mpv trouxe FPS medido (há quadros saindo do decodificador)

    /// <summary>
    /// O <c>vid=auto</c> foi aceito, mas aceitar não é mostrar: a volta pode falhar sem o hardware (o app não deixa decodificar por software). Sem quadro no prazo, reabre.
    /// </summary>
    async Task ExigirQuadroAsync(string ipc, int epoca, long desde)
    {
        while (true)
        {
            if (_stopRequested || _reopening || _ipc != ipc || Volatile.Read(ref _vistaEpoca) != epoca) return;
            if (Volatile.Read(ref _quadroEm) > desde) return;
            if (Environment.TickCount64 - desde >= (long)QuadroAposVidAutoPrazo.TotalMilliseconds) break;
            await Task.Delay(100).ConfigureAwait(false);
        }
        // o mpv só repete a linha de estado quando o texto muda: sem áudio ela pode voltar igual. Antes de reabrir, a pergunta direta
        if (await MpvIpc.LerNumeroAsync(ipc, "estimated-vf-fps", TimeSpan.FromSeconds(2)).ConfigureAwait(false) > 0) return;
        if (_stopRequested || _reopening || _ipc != ipc || Volatile.Read(ref _vistaEpoca) != epoca) return;
        ReabrirSemVideo("o vídeo não voltou depois de religar");
    }

    void ReabrirSemVideo(string motivo)
    {
        if (_stopRequested || _reopening || _foraDeVista || Window.IsMinimized || Window.IsHidden) return;
        Log.Info($"[aviso] Player: {motivo}; vou reabrir o player.");
        Reopen(OpenAt, Telemetria.GatilhoMidia.Recuperacao);
    }

    static async Task<bool> MandarAoMpv(string ipc, string propriedade, string valor)
    {
        bool ok = await MpvIpc.EnviarAsync(ipc, $"{{\"command\":[\"set_property\",\"{propriedade}\",\"{valor}\"]}}", TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        if (!ok) Log.Info($"[aviso] Player: o mpv não aceitou {propriedade}={valor}; sigo como está.");
        return ok;
    }

    /// <summary>O HWND da peça para ESTA abertura, ou zero (janela própria).</summary>
    IntPtr PecaDoHospedeiro()
    {
        if (Hospedeiro is not { } hospedeiro || IsPreview || _stopRequested) return IntPtr.Zero;
        IntPtr peca = IntPtr.Zero;
        try { peca = hospedeiro(); }
        catch (Exception e) when (e is not OutOfMemoryException) { Log.Info($"[aviso] Player: não consegui o lugar do player na janela ({e.GetType().Name})."); }
        if (peca != IntPtr.Zero && Native.IsWindow(peca)) return peca;
        if (_stopRequested) return IntPtr.Zero; // o palco cancelou o pedido porque a live fechou: não é problema de lugar
        Log.Info("[aviso] Player: não há lugar dentro da janela para este player; abrindo na janela própria.");
        return IntPtr.Zero;
    }

    /// <summary>O ffplay está sendo reaberto agora (a janela atual vai sumir).</summary>
    public bool Reopening => _reopening;
    public bool Running => _player is { HasExited: false };
    public bool UseHardware { get; set; } = true;
    public bool AvoidVulkan { get; init; }
    /// <summary>
    /// Abre pelo Direct3D 11 mesmo com o Vulkan liberado (live acima de 60 FPS, ver <see cref="PlayerPorFps"/>). Diferente de <see cref="AvoidVulkan"/>:
    /// se o Direct3D 11 faltar ou falhar, volta ao ffplay com Vulkan em vez da CPU, que não decodifica 3440x1440 a 120 FPS.
    /// </summary>
    public bool PreferDirect3D { get; init; }
    /// <summary>
    /// Numa abertura anterior o ffplay disse que esta placa não decodifica pelo Vulkan (<see cref="PlacaSemVulkan"/>) e seguiu na CPU: abre pelo Direct3D 11,
    /// que decodifica na placa. Como o <see cref="PreferDirect3D"/>, é só preferência: se faltar ou falhar, volta ao ffplay com Vulkan.
    /// </summary>
    public bool PlacaSemDecodificacaoVulkan { get; init; }
    /// <summary>
    /// Live de quem transmite pelo navegador (spec 045, 13.3): sempre o ffplay, decodificando na placa pelo d3d11va; se falhar, vai direto para a CPU, sem mpv. O H.264 do navegador
    /// troca de tamanho e perde quadros de referência nas rajadas de perda: com o decodificador Vulkan o ffplay caiu com 0xC0000005 (2026-12-30), e o d3d11va e a CPU passaram.
    /// Também não dispara <see cref="VulkanFailed"/> nem <see cref="VulkanWorked"/>: o que acontece aqui não diz nada sobre o Vulkan das lives de app. O desenho segue no
    /// renderizador Vulkan, que o ffplay liga sozinho para qualquer <c>-hwaccel</c>.
    /// </summary>
    public bool DeNavegador { get; init; }
    public Func<Task<string?>>? PrepareDirect3D { get; init; }
    string? _direct3DExecutable;
    public string Decoder => _direct3DActive ? (UsingHardware ? "d3d11va" : "inicializando_d3d11") : (UsingHardware ? (DeNavegador ? "d3d11va" : "vulkan_solicitado") : "cpu");
    /// <summary>
    /// O ffplay com Vulkan falhou de forma explícita (também na prévia da própria live). Leva o motivo (quem decide lembrar a falha só conta memória e
    /// Vulkan, não janela) e se a falha tem a assinatura da decodificação: falta de memória seguida de <c>get_buffer() failed</c> no mesmo ffplay. VRAM cheia
    /// de verdade dá falta de memória no renderizador, sem essa linha.
    /// </summary>
    public event Action<Telemetria.MotivoMidia, bool>? VulkanFailed;
    /// <summary>
    /// O app está esperando o mpv (Direct3D 11) ficar pronto, por mais que <see cref="Direct3DPreparingNoticeAfter"/>: liga ao passar do tempo e desliga
    /// quando a espera acaba (o palco mostra "Ajustando o player para a sua placa de vídeo..." no lugar do vídeo, que ainda não abriu).
    /// </summary>
    public event Action<bool>? PreparingDirect3D;
    volatile bool _preparingDirect3D;
    /// <summary>Verdadeiro enquanto <see cref="PreparingDirect3D"/> está ligado (o palco lê a cada 250 ms).</summary>
    public bool IsPreparingDirect3D => _preparingDirect3D;
    void SetPreparingDirect3D(bool on)
    {
        if (_preparingDirect3D == on) return;
        _preparingDirect3D = on;
        PreparingDirect3D?.Invoke(on);
    }
    /// <summary>O Vulkan deu vídeo e seguiu rodando sem falha por <see cref="VulkanWorkedAfter"/>: nesta placa ele funciona. Dispara uma vez por abertura do ffplay.</summary>
    public event Action? VulkanWorked;
    /// <summary>
    /// O ffplay com Vulkan mostrou vídeo, mas decodificando na CPU porque a placa não tem a extensão de decodificação. Sai no mesmo momento em que sairia o
    /// <see cref="VulkanWorked"/>, uma vez por abertura do ffplay. Nada é trocado nesta live: quem ouve lembra para as próximas.
    /// </summary>
    public event Action? VulkanNaoDecodifica;
    /// <summary>
    /// O Direct3D 11 que era só preferido falhou de verdade (não vale o mpv ainda não estar pronto, nem depois do <see cref="Stop"/>). Verdadeiro: definitiva
    /// (não abriu, ou não decodifica por hardware), na hora. Falso, falha comum: ficou sem vídeo ou caiu, e o ffplay da volta mostrou vídeo (só então dispara);
    /// não acompanhou a live (<see cref="PlayerFellBehind"/>); ou a <see cref="VigiaDoPlayer"/> desistiu de destravar a imagem.
    /// </summary>
    public event Action<bool>? Direct3DPreferidoFalhou;
    public event Action? Direct3DRejected;
    /// <summary>Janela do ffplay para mover e fixar no topo.</summary>
    public PlayerWindow Window { get; }
    /// <summary>Volume e mudo só do player.</summary>
    public PlayerAudio Audio { get; }
    /// <summary>Abre o ffplay sem moldura; só faz sentido com os controles do Streemu desenhados ao lado.</summary>
    public bool Borderless { get; set; }
    public bool UsingHardware { get; private set; }
    /// <summary>Por que caiu para a CPU nesta sessão do player (nulo se não caiu).</summary>
    public string? FellBackToCpu { get; private set; }
    public event Action? Exited;
    /// <summary>
    /// O player vai reabrir sozinho (ex.: caiu para a CPU). Quem transmite precisa refazer o envio ANTES: no teste da
    /// sala (PC do grupo, MH Wilds, 2026-11-06) o player novo batia no envio que ainda servia a conexão morta e ficava
    /// 8–10 s sem nada, até o SRT perceber.
    /// </summary>
    public event Action? Restarting;
    /// <summary>O conserto manual terminou em "não voltou" com a janela à vista (spec 049, fase B): quem conhece o host manda o <c>travou_aqui</c>. O Viewer não conhece o host.</summary>
    public event Action? TravouAqui;
    public DateTime? StartedAt { get; private set; }
    public string[] ExtraArgs { get; set; } = Array.Empty<string>();
    /// <summary>É a prévia da PRÓPRIA live (<see cref="StartLocal"/>): lê o vídeo já codificado em vez de uma conexão SRT, e é sem som (o jogo já toca).</summary>
    public bool IsPreview => _localTap != null;
    /// <summary>Se devolver um texto, a prévia não pode ir para a janela pequena (o texto diz o motivo). Só a prévia da própria live usa.</summary>
    public Func<string?>? SmallWindowGuard { get; set; }
    Func<Stream, IDisposable?>? _localTap;
    IDisposable? _tap;
    /// <summary>Onde o ffplay abre (pixels de tela). Nulo = 1280x720 onde o SDL quiser. Muda com <see cref="Reopen"/>.</summary>
    public Rectangle? OpenAt { get; set; }

    /// <summary>Tamanho do vídeo que chega (o ffplay diz ao achar o vídeo). Nulo até lá.</summary>
    public Size? VideoSize { get; private set; }
    /// <summary>
    /// Proporção do vídeo que chega (largura/altura, já com o SAR). Nulo até o ffplay achar o vídeo. Quem posiciona a janela do ffplay tem que seguir
    /// esta proporção: decodificando na placa (Vulkan/libplacebo) o ffplay ESTICA a imagem até preencher a janela, sem faixas pretas. A live de um PC do grupo
    /// (monitor 3440x1440, 21:9) aparecia esticada para quem tem monitor 16:9 porque o palco sempre dava ao vídeo uma janela 16:9 (2026-11-11).
    /// </summary>
    public double? VideoAspect { get; private set; }

    /// <summary>Erros do ffplay por tipo, desde que o player abriu (para o relatório).</summary>
    public System.Text.Json.Nodes.JsonObject ErrorCounts()
    {
        var o = new System.Text.Json.Nodes.JsonObject();
        lock (_errors) foreach (var (k, v) in _errors) o[k] = v;
        return o;
    }

    public void Start(int relayPort, string passphrase, int latencyMs, string title)
    {
        if (Running) return;
        _relayPort = relayPort; _passphrase = passphrase; _latencyMs = latencyMs; _title = title;
        _stopRequested = false;
        _fimAvisado = 0;
        FellBackToCpu = null;
        Drop = null;
        VideoSize = null; VideoAspect = null;
        lock (_errors) _errors.Clear();
        _direct3DExecutable = null;
        Volatile.Write(ref _retryDirect3DAfterReset, 0);
        _midia.NovaLive();
        _midia.Preparar(Telemetria.GatilhoMidia.Inicio);
        _direct3DOnlyPreferred = false;
        Volatile.Write(ref _falhaPreferidoPendente, 0);
        _vigia.Reiniciar();
        _conserto.Reiniciar();
        FecharEsperaDoHost(_hostEspera.Encerrar()); // live nova: quem ainda esperava a resposta do host fecha como sem_resposta
        Volatile.Write(ref _vigiaAguardaImagem, 0);
        _tentativaDaTrava = null;
        // o ffplay não aceita ser filho: preferir o mpv na peça é preferir o Direct3D 11; se o mpv faltar ou falhar, volta ao ffplay (janela seguida)
        if (!DeNavegador && UseHardware && (AvoidVulkan || PreferDirect3D || PlacaSemDecodificacaoVulkan || Hospedeiro != null && PreferirMpvNoPalco()) && PrepareDirect3D != null)
        {
            _direct3DOnlyPreferred = !AvoidVulkan;
            if (_direct3DOnlyPreferred) Log.Info(PreferDirect3D ? "Player: live acima de 60 FPS; abrindo pelo Direct3D 11 (o ffplay só mostra cerca de 60 quadros por segundo)."
                : PlacaSemDecodificacaoVulkan ? "Player: o Vulkan desta placa de vídeo não decodifica o vídeo; abrindo pelo Direct3D 11."
                : "Player: abrindo a live pelo Direct3D 11 para mostrar dentro da janela.");
            _ = TryDirect3DAsync(null, restartSender: false);
        }
        else
        {
            // na live de navegador o ffplay ainda DESENHA pelo Vulkan: onde ele é evitado (RTX 50, placa que já falhou), abre direto na CPU, que dá conta de 1080p60
            if (DeNavegador && UseHardware) Log.Info(AvoidVulkan ? "Player: live de navegador; decodificando na CPU, porque o Vulkan está evitado neste PC." : "Player: live de navegador; decodificando na placa pelo d3d11va.");
            Launch(UseHardware && !AvoidVulkan);
        }
    }

    /// <summary>
    /// Abre o player lendo o vídeo da PRÓPRIA transmissão, sem conexão nem túnel: <paramref name="attach"/> recebe a entrada do ffplay e liga um ouvinte no
    /// vídeo já codificado (<see cref="StreamSender.AttachPreview"/>). Sem som: o áudio do jogo já está tocando no PC e repetiria com atraso.
    /// Uso: <c>viewer.StartLocal(sink => sender.AttachPreview(sink), "Streemu — minha live");</c>
    /// </summary>
    public void StartLocal(Func<Stream, IDisposable?> attach, string title)
    {
        if (Running) return;
        _localTap = attach; _title = title;
        _stopRequested = false;
        _fimAvisado = 0;
        FellBackToCpu = null;
        VideoSize = null; VideoAspect = null;
        lock (_errors) _errors.Clear();
        _midia.NovaLive();
        _midia.Preparar(Telemetria.GatilhoMidia.Inicio);
        Launch(UseHardware);
    }

    /// <summary>Classifica uma linha do stderr do ffplay. Nulo = não é erro que interessa.</summary>
    static string? Classify(string l)
    {
        // antes do "Vulkan ... ailed": a primeira linha do reset ("[vk @ ...] Unable to submit command buffer: VK_ERROR_DEVICE_LOST") não tem nenhum dos dois
        if (l.Contains("VK_ERROR_DEVICE_LOST")) return "placa_reiniciou";
        if (l.Contains("VK_ERROR_OUT_OF_DEVICE_MEMORY") || l.Contains("No slab to serve")) return "sem_memoria_de_video";
        if (l.Contains("Vulkan") && (l.Contains("rror") || l.Contains("ailed"))) return "vulkan_outro";
        if (l.Contains("error while decoding") || l.Contains("concealing") || l.Contains("non-existing PPS") || l.Contains("decode_slice")) return "decodificacao";
        if (l.Contains("PES packet size mismatch") || l.Contains("Packet corrupt") || l.Contains("continuity check")) return "pacote_perdido_ou_corrompido";
        if (l.Contains("rror") || l.Contains("ailed")) return "outros";
        return null;
    }

    /// <summary>
    /// Lê o tamanho na linha que o ffplay escreve ao achar o vídeo, ex.:
    /// <c>Stream #0:0[0x100]: Video: h264 (Main) ([27][0][0][0] / 0x001B), yuv420p(progressive), 3440x1440 [SAR 1:1 DAR 43:18], 60 fps</c>.
    /// Nulo se a linha não é essa. O SAR entra na conta (pixel não quadrado); proporção fora de 1:3..5:1 é ignorada.
    /// </summary>
    internal static (Size Size, double Aspect)? ParseVideoLine(string line)
    {
        if (!line.Contains("Stream #") || !line.Contains("Video:")) return null;
        var m = System.Text.RegularExpressions.Regex.Match(line, @", (\d{2,5})x(\d{2,5})(?: \[SAR (\d+):(\d+))?");
        if (!m.Success) return null;
        int w = int.Parse(m.Groups[1].Value), h = int.Parse(m.Groups[2].Value);
        double sar = 1;
        if (m.Groups[3].Success && int.Parse(m.Groups[3].Value) is var n and > 0 && int.Parse(m.Groups[4].Value) is var d and > 0) sar = (double)n / d;
        double aspect = w * sar / h;
        if (aspect < 1.0 / 3 || aspect > 5) return null;
        return (new Size(w, h), aspect);
    }

    /// <summary>Os quadros por segundo da mesma linha de <see cref="ParseVideoLine"/> (<c>..., 60 fps, 60 tbr, ...</c>); nulo se a linha não diz ou diz algo fora de 1 a 999.</summary>
    internal static int? ParseVideoFps(string line)
    {
        var m = System.Text.RegularExpressions.Regex.Match(line, @", (\d{1,3}(?:\.\d+)?) fps");
        return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double f) && f is >= 1 and < 1000 ? (int)Math.Round(f) : null;
    }

    /// <summary>
    /// Lê o tamanho na linha "[verbose]" que o ffplay escreve ao (re)montar os filtros do vídeo, na abertura e quando o tamanho muda no meio, ex.:
    /// <c>[ffplay_buffer @ 0x..] [verbose] w:1888 h:848 pixfmt:yuv420p tb:1/90000 fr:60/1 sar:1/1 ...</c>. Nulo se a linha não é essa.
    /// </summary>
    internal static (Size Size, double Aspect)? ParseFilterInputLine(string line)
    {
        if (!line.Contains("ffplay_buffer ") && !line.Contains("ffplay_buffer @")) return null;
        var m = System.Text.RegularExpressions.Regex.Match(line, @"\bw:(\d{2,5}) h:(\d{2,5})\b.*?\bsar:(\d+)/(\d+)");
        if (!m.Success) return null;
        int w = int.Parse(m.Groups[1].Value), h = int.Parse(m.Groups[2].Value);
        double sar = int.Parse(m.Groups[3].Value) is var n and > 0 && int.Parse(m.Groups[4].Value) is var d and > 0 ? (double)n / d : 1;
        double aspect = w * sar / h;
        if (aspect < 1.0 / 3 || aspect > 5) return null;
        return (new Size(w, h), aspect);
    }

    PlayerFailure? OnStderr(string line)
    {
        Sync.Observe(line);
        if (line.Contains(" aq=")) return null; // linha de estado do ffplay (~30 por segundo): não é erro nem o tamanho
        // "[verbose]" só serve para o tamanho: nunca é erro ("failed to ..." de filtro opcional contaria como "outros")
        if (line.Contains("[verbose] ")) { if (ParseFilterInputLine(line) is { } resized) TakeVideoSize(resized); return null; }
        if (ParseVideoLine(line) is { } video) { TakeVideoSize(video); if (ParseVideoFps(line) is { } vfps) _ffplayFps = vfps; return null; }
        var kind = Classify(line);
        if (kind == null) return null;
        lock (_errors) _errors[kind] = _errors.GetValueOrDefault(kind) + 1;
        // Teste 0.1.8 (PC do grupo, Cyberpunk aberto): o renderizador Vulkan ficou sem VRAM e repetiu o erro em loop sem sair,
        // então o "saiu em menos de 4 s" nunca disparava. Outro PC (11/11): VK_KHR_surface ausente fecha com código ZERO.
        // O erro explícito do renderizador vale mesmo sem código de falha; pacote perdido/erro de rede não pede CPU.
        // Reset do driver (LIV-140, 2026-11-23: a captura do mesmo PC deu 887a0026 no mesmo milissegundo): não é defeito do Vulkan nesta placa. Recupera
        // como as outras falhas, mas com DispositivoRemovido, que a VulkanMemoria não grava no estado.json.
        if (kind == "placa_reiniciou") return new("a placa de vídeo reiniciou (o driver se recuperou de um erro)", Telemetria.MotivoMidia.DispositivoRemovido);
        if (kind == "sem_memoria_de_video") return new("falha ao alocar memória de vídeo no Vulkan", Telemetria.MotivoMidia.SemMemoria);
        if (kind == "vulkan_outro" || line.Contains("Failed to create window"))
            return new("o player não conseguiu abrir o vídeo pelo Vulkan", line.Contains("Failed to create window") ? Telemetria.MotivoMidia.JanelaNaoAbriu : Telemetria.MotivoMidia.VulkanFalhou);
        return null;
    }

    /// <summary>
    /// Guarda o tamanho e a proporção que o palco usa para a janela do ffplay (<see cref="VideoAspect"/>). Também no meio da live: o celular que gira
    /// passa de 848x1888 para 1888x848, e com a janela presa na proporção antiga o ffplay na placa esticava a imagem (2026-11-21).
    /// </summary>
    void TakeVideoSize((Size Size, double Aspect) video)
    {
        if (VideoSize == video.Size && VideoAspect is { } a && Math.Abs(a - video.Aspect) <= 0.001) return;
        string verbo = VideoSize == null ? "chega em" : "mudou para";
        Log.Info($"Player: o vídeo {verbo} {video.Size.Width}x{video.Size.Height} (proporção {video.Aspect:0.00}:1); a janela do player segue essa proporção.");
        VideoSize = video.Size;
        VideoAspect = video.Aspect;
    }

    void Launch(bool hardware)
    {
        _direct3DActive = false;
        DefinirHospedado(false);
        _ipcPronto = null;
        Window.Hospedar(IntPtr.Zero);
        _videoSeen = false;
        Sync.Reset();
        _ipc = null;
        _ffplayFps = 0;
        _vigia.RessincronizarDisponivel = false; // o ffplay não tem IPC: a recuperação é reabrir
        long abertoEm = Environment.TickCount64;
        _vigia.PlayerAberto(abertoEm);
        _conserto.PlayerAberto(abertoEm);
        VigiaPlayerAbriu();
        Tools.PassphraseHint = _passphrase;
        var args = new List<string>
        {
            // "info" e SEM -nostats: só assim o ffplay escreve a linha "Stream #0:0 ... Video: ... 3440x1440 [SAR 1:1 ...]", de onde sai a
            // proporção do vídeo (VideoAspect). Com -nostats ele não escreve essa linha. O "level+" marca cada linha com o nível: as "[info]"
            // (essa descrição, ~15 linhas do Vulkan por abertura e a linha de estado, ~30/s) não vão para o log (Tools.IsFfplayChatter).
            // "verbose" porque a troca de tamanho NO MEIO (celular que gira) só aparece nesse nível ("ffplay_buffer ... w: h:"); medido 2026-11-21:
            // ~20 linhas a mais, só na abertura e na troca, nenhuma por quadro.
            "-hide_banner", "-loglevel", "level+verbose",
            "-window_title", _title,
            "-fflags", "nobuffer", "-flags", "low_delay", "-framedrop",
            // probesize 64 KB não cabia um quadro-chave de 1440p a 13,5 Mbps: o ffplay desistia de achar o vídeo
            // ("Could not find codec parameters ... unspecified size") e ficava sem imagem (teste da sala, um amigo
            // assistindo outro). O teto sobe; quem limita a espera continua sendo o analyzeduration de 0,2 s.
            // 2026-11-09 (PC do grupo, RTX 5070, entrando numa live já aberta): 1 MB / 0,2 s também não bastam. O SPS/PPS só vem
            // a cada 2 s (um por quadro-chave), então quem entra logo depois de um IDR gasta o probe antes do próximo e o ffplay
            // fica sem achar o vídeo (38 s, depois o app derrubou o player). Medido com ffmpeg em cortes no meio do GOP a 8 Mbps:
            // 1 MB/0,2 s falha em 6 de 6, 4 MB/0,2 s e 1 MB/3 s também; 3 MB/2,5 s não falhou em nenhum. O probe para assim que
            // acha o SPS: só quem entra no meio do GOP espera até ~2 s.
            "-probesize", "3000000", "-analyzeduration", "2500000",
            "-sync", "audio", "-autoexit",
        };
        args.AddRange(WindowArgs(OpenAt));
        if (Borderless) args.Add("-noborder");
        // o codificador da placa do Chrome marca o H.264 como Baseline puro (sem o constraint_set1), e o ffplay recusava o d3d11va e seguia calado na CPU. O navegador não usa o
        // que separa os dois perfis (FMO/ASO), então a diferença pode ser ignorada (medido em 2026-12-31 com o vídeo da página real)
        if (hardware) args.AddRange(DeNavegador ? new[] { "-hwaccel", "d3d11va", "-hwaccel_flags", "+allow_profile_mismatch" } : new[] { "-enable_vulkan", "-hwaccel", "vulkan" });
        if (_localTap != null) args.Add("-an");
        // O que chega do amigo é só MPEG-TS com H.264 + Opus (o que o StreamSender gera). Um app adulterado no PC dele poderia mandar bytes
        // de outro formato para explorar demuxer/decodificador do ffmpeg (o build tem centenas, incluindo hls/concat/image2, que abrem outros
        // arquivos e URLs). Por isso formato, protocolo e decodificadores são fixados ANTES da entrada (valem só para o -i seguinte).
        // codec_whitelist confere o nome do DECODIFICADOR: h264 (com -hwaccel vulkan continua sendo o "h264") e opus/libopus (os dois que o
        // build tem para Opus). Medido com ffplay (CPU, Vulkan, pipe) e com SRT em loopback: o protocolo srt sozinho basta.
        args.AddRange(new[] { "-f", "mpegts", "-format_whitelist", "mpegts",
            "-protocol_whitelist", _localTap != null ? "pipe" : "srt", "-codec_whitelist", "h264,opus,libopus" });
        args.AddRange(ExtraArgs);
        args.Add(IsPreview ? "pipe:0" : LiveUrl());
        UsingHardware = hardware;
        StartedAt = DateTime.Now;
        var lifetime = Stopwatch.StartNew();
        PlayerFailure? fallback = null;
        Process? p = null;
        var tentativa = _midia.Comecar(Telemetria.GatilhoMidia.Outro,
            Caminho(!hardware ? "cpu" : DeNavegador ? "d3d11va" : "vulkan", hardware ? "vulkan" : "sdl", false)); // o ffplay nunca é hospedado
        Size? achado = null;
        // Duas marcas deste ffplay com hardware, lidas só depois do WaitForExitAsync (que drena o stderr): o ffplay é encerrado na primeira falha e as
        // linhas seguintes ainda chegam a tempo (ver MemoryFailureKillDelay).
        // decodificacao: "get_buffer() failed" depois da falta de memória é a assinatura das RDNA3 (alocação dos quadros da decodificação, com a VRAM
        // livre); a VRAM cheia de verdade dá falta de memória no renderizador (Failed creating LUT texture, No slab to serve), sem essa linha.
        // semHardware: o ffplay escreve que o hwaccel não iniciou e segue sozinho na CPU, sem sair; é decodificação de software, não "o Vulkan funcionou".
        // semExtensao: a placa (ou o driver) não tem a decodificação pelo Vulkan. Só a falha do hwaccel pode ser passageira; a falta da extensão não é.
        int decodificacao = 0, semHardware = 0, semExtensao = 0, fimDoStream = 0;
        var ultimasLinhas = new Queue<string>(); // o fim do stderr, para o log quando o ffplay cai sem dizer o motivo (ver EhQuedaDoPlayer)
        // As placas AMD RDNA3 com falha mostravam o primeiro quadro e só então davam OUT_OF_DEVICE_MEMORY: o vídeo confirmado sozinho não prova nada,
        // por isso o Vulkan só vale como "funcionou" se este ffplay segue rodando, sem falha nem reabertura, depois de um tempo.
        async Task ConfirmVulkanWorkedAsync()
        {
            await Task.Delay(VulkanWorkedAfter).ConfigureAwait(false);
            var atual = p;
            if (atual == null || _stopRequested || _reopening || fallback != null || !ReferenceEquals(_player, atual)) return;
            try { if (atual.HasExited) return; }
            catch (InvalidOperationException) { return; }
            if (Volatile.Read(ref semHardware) != 0)
            {
                if (Volatile.Read(ref semExtensao) != 0) VulkanNaoDecodifica?.Invoke();
                return;
            }
            VulkanWorked?.Invoke();
        }
        bool janelaAvisada = false; // JanelaPropriaApareceu: uma vez por processo
        // no palco da casca o ffplay abre várias vezes (cada live, cada conserto): a janela nova não pode tomar o teclado de quem está jogando nem o foco da página
        var ambiente = Hospedeiro != null ? new (string, string)[] { ("SDL_WINDOW_NO_ACTIVATION_WHEN_SHOWN", "1") } : null;
        p = Tools.Start(Tools.Ffplay, args, "ffplay", redirectStdin: _localTap != null, hideWindow: true, ambiente: ambiente, onStderr: l =>
        {
            CountSrtDrops(l);
            if (hardware && !l.Contains(" aq=", StringComparison.Ordinal))
            {
                GuardarUltimaLinha(ultimasLinhas, l);
                if (LinhaDeFimDeStream(l)) Volatile.Write(ref fimDoStream, 1);
            }
            if (_localTap == null && l.Contains(" aq=", StringComparison.Ordinal)) FeedVigiaFfplay();
            if (Hospedeiro != null && !janelaAvisada && l.Contains(" aq=", StringComparison.Ordinal) && Window.Handle != IntPtr.Zero)
            {
                janelaAvisada = true;
                JanelaPropriaApareceu?.Invoke();
            }
            // vídeo confirmado no ffplay: a descrição do vídeo e depois a linha de estado com vídeo (A-V/M-V), que só vem com o laço de exibição rodando
            if (!tentativa.TemVideo && !_stopRequested)
            {
                if (achado == null && ParseVideoLine(l) is { } v) achado = v.Size;
                else if (achado is { } t && l.Contains(" aq=") && (l.Contains("A-V") || l.Contains("M-V")))
                {
                    _videoSeen = true;
                    tentativa.VideoOk(() => new JsonObject { ["resolucao"] = Telemetria.CaminhoMidia.Resolucao(t.Width, t.Height) });
                    // há vídeo: a falha comum do Direct3D 11 preferido que esperava esta prova passa a contar (uma vez só, mesmo com reaberturas)
                    if (Interlocked.Exchange(ref _falhaPreferidoPendente, 0) == 1) Direct3DPreferidoFalhou?.Invoke(false);
                    if (hardware && !DeNavegador) _ = ConfirmVulkanWorkedAsync();
                }
            }
            if (hardware)
            {
                if (l.Contains("get_buffer() failed", StringComparison.OrdinalIgnoreCase)) Volatile.Write(ref decodificacao, 1);
                if (l.Contains("Failed setup for format vulkan", StringComparison.OrdinalIgnoreCase)
                    || l.Contains("hwaccel initialisation returned error", StringComparison.OrdinalIgnoreCase)) Volatile.Write(ref semHardware, 1);
                // a frase inteira, e não só o nome da extensão: no nível "verbose" o ffmpeg também escreve o nome dela quando a placa TEM a extensão
                if (l.Contains("does not support the VK_KHR_video_decode_queue", StringComparison.OrdinalIgnoreCase)) Volatile.Write(ref semExtensao, 1);
            }
            var failure = OnStderr(l);
            if (hardware && !_stopRequested && failure != null && Interlocked.CompareExchange(ref fallback, failure, null) == null)
                KillAfterFailure(failure);
        });
        // Falta de memória: dá um instante para a linha get_buffer() failed (a assinatura da decodificação) chegar antes de matar o ffplay.
        void KillAfterFailure(PlayerFailure f)
        {
            if (f.Motivo == Telemetria.MotivoMidia.SemMemoria) _ = Task.Delay(MemoryFailureKillDelay).ContinueWith(_ => Tools.KillQuietly(p), TaskScheduler.Default);
            else Tools.KillQuietly(p);
        }
        _player = p;
        if (_stopRequested) Tools.KillQuietly(p);
        // O stderr pode chegar antes de Tools.Start devolver o processo: não perder nem o erro nem a ordem de encerramento.
        if (fallback != null) KillAfterFailure(fallback);
        _tap?.Dispose();
        _tap = _localTap?.Invoke(p.StandardInput.BaseStream);
        if (_localTap != null && _tap == null) { Log.Info("Prévia da própria live: a transmissão não está rodando; fechando o player."); Tools.KillQuietly(p); }
        Audio.AttachWhenReady();
        _ = Task.Run(async () =>
        {
            // Exited pode chegar ANTES da última linha do stderr (visto em duas tentativas de outro PC).
            // WaitForExitAsync drena as leituras assíncronas e também cobre um processo que já saiu antes de registrar o observador.
            await p.WaitForExitAsync().ConfigureAwait(false);
            if (!ReferenceEquals(_player, p)) return;
            if (!_reopening && ReferenceEquals(_player, p)) { _tap?.Dispose(); _tap = null; } // a prévia solta o ouvinte do vídeo (se o player reabre, liga outro)
            if (_reopening) return; // fechei este ffplay de propósito para abrir outro em outro tamanho: o player não acabou
            int code = SafeExit(p);
            // 2026-12-18 (notebook com iGPU Intel, live 4K30): o ffplay com Vulkan mostrou vídeo aos ~4,5 s e caiu com 0xC0000005 logo depois, sem nenhuma linha de erro
            // no stderr. Como já tinha passado de 4 s, o teste abaixo tratava como fechamento normal e as três tentativas repetiram a queda. Código de queda do
            // Windows em hardware, a qualquer hora, é falha do Vulkan: vale o mesmo caminho de uma falha reconhecida no stderr.
            bool queda = hardware && !_stopRequested && EhQuedaDoPlayer(code, Volatile.Read(ref fimDoStream) != 0);
            if (queda)
            {
                string[] fim; lock (ultimasLinhas) fim = ultimasLinhas.ToArray();
                Log.Info($"Player: o ffplay caiu com o código 0x{unchecked((uint)code):X8} depois de {lifetime.Elapsed.TotalSeconds:0.0} s. Últimas linhas: {(fim.Length == 0 ? "(nenhuma)" : string.Join(" | ", fim))}");
                // na live de navegador a queda não é atribuída ao Vulkan (quem decodifica é o d3d11va): "saiu_cedo" com o codigo_saida
                Interlocked.CompareExchange(ref fallback, new PlayerFailure("o player da placa de vídeo fechou por erro",
                    DeNavegador ? Telemetria.MotivoMidia.SaiuCedo : Telemetria.MotivoMidia.VulkanFalhou), null);
            }
            if (hardware && !_stopRequested && (fallback != null || lifetime.Elapsed.TotalSeconds < 4 && code != 0))
            {
                // o Vulkan do ffplay decodifica e desenha: o erro que derruba (memória, superfície, janela) é do lado que desenha
                var erros = ErrorCounts();
                tentativa.Falhou(Telemetria.EtapaMidia.Renderizacao, fallback?.Motivo ?? Telemetria.MotivoMidia.SaiuCedo,
                    medidas: () =>
                    {
                        var m = new JsonObject { ["erros"] = erros };
                        if (queda) m["codigo_saida"] = $"0x{unchecked((uint)code):x8}"; // minúsculo: o painel só aceita código fechado [a-z0-9_]
                        return m;
                    });
                if (fallback != null && !DeNavegador) // navegador: direto para a CPU, sem contar contra o Vulkan e sem tentar o mpv
                {
                    // também na prévia da própria live: a falha dela vale como a de uma live de amigo (mesma placa, mesmo driver)
                    // lido aqui, depois do WaitForExitAsync: o get_buffer() failed chega logo depois da linha da falta de memória
                    VulkanFailed?.Invoke(fallback.Motivo, Volatile.Read(ref decodificacao) != 0);
                    // o Direct3D 11 só abre live de amigo: a prévia lê o vídeo pelo pipe e o mpv do app só aceita SRT
                    if (!IsPreview && PrepareDirect3D != null)
                    {
                        // reset do driver: se o Direct3D 11 também falhar logo em seguida, vale uma segunda tentativa (TryRetryDirect3DAfterReset)
                        _direct3DOnlyPreferred = false; // o Vulkan acabou de falhar: voltar a ele seria um laço
                        _deviceLostAtMs = Environment.TickCount64;
                        Volatile.Write(ref _retryDirect3DAfterReset, fallback.Motivo == Telemetria.MotivoMidia.DispositivoRemovido ? 1 : 0);
                        _midia.Preparar(Telemetria.GatilhoMidia.Recuperacao);
                        await TryDirect3DAsync(fallback.Reason, restartSender: true).ConfigureAwait(false);
                        return;
                    }
                }
                RecoverOnCpu(fallback?.Reason ?? $"ffplay não abriu na placa de vídeo (código {code})");
                return;
            }
            Log.Info($"Player fechado (código {code}).");
            AvisarFim();
        });
    }

    // ------------------------------------------------------------------ vigia do player (imagem travada neste PC)

    /// <summary>Os Hz do monitor onde a janela do player está, relidos no máximo a cada 5 s (a janela pode mudar de monitor). 60 se não deu para ler.</summary>
    int LerHz(long agora)
    {
        if (agora - _hzLidoEm < 5000) return _hz;
        _hzLidoEm = agora;
        try { if (Window.Handle is var h && h != IntPtr.Zero && HzDoMonitor?.Invoke(h) is int hz and > 0) _hz = hz; }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException) { }
        return _hz;
    }

    /// <summary>A amostra do mpv, da linha de estado ou repetida: contadores, taxa de descarte, vigia e conserto. Sempre sob <see cref="Direct3DRun.Trava"/>.</summary>
    void EntregarAmostra(Direct3DSample sample, Direct3DRun run)
    {
        _direct3DSample = sample;
        run.Track(sample, Environment.TickCount64);
        run.TrackRate(sample, Environment.TickCount64);
        _dropRatePerS = run.DropRatePerS;
        FeedVigiaMpv(sample, run);
    }

    const int LinhaParadaMs = 1500, EsperaEntreLeiturasMs = 1050;
    int _leiturasDaLinhaParada, _amostrasRepetidas; // o teste confere (live com áudio não lê nada)

    /// <summary>
    /// O mpv só reimprime a linha de estado quando o texto muda: sem áudio ela fica constante com o vídeo tocando, e a vigia e o conserto ficavam sem medida (o conserto
    /// reabria e dizia "não voltou"). Com a linha parada, pergunta o <c>time-pos</c> pelo pipe desta abertura e, só se ele andou desde a leitura anterior, entrega a última
    /// amostra com o FPS e os descartes lidos agora (medido em 2026-12-23: depois de um drop-buffers a linha para com o FPS vazio e não é redesenhada). Player congelado ou pipe sem resposta continua sem amostra. Uma leitura por vez, no máximo uma por segundo.
    /// </summary>
    async Task RepetirLinhaParadaAsync(Process player, string ipc, Direct3DRun run)
    {
        double? antes = null;
        int epocaAntes = 0;
        Task<double?> Ler(string propriedade) => MpvIpc.LerNumeroAsync(ipc, propriedade, TimeSpan.FromSeconds(1));
        try
        {
            while (true)
            {
                await Task.Delay(EsperaEntreLeiturasMs).ConfigureAwait(false);
                if (_stopRequested || !ReferenceEquals(_player, player) || _ipc != ipc || player.HasExited) return;
                long ultima = Volatile.Read(ref run.UltimaLinhaMs);
                int epoca = Volatile.Read(ref _vistaEpoca);
                if (!LinhaParada(ultima)) { antes = null; continue; }
                if (epoca != epocaAntes) { antes = null; epocaAntes = epoca; } // voltando de um vid=no: a posição de antes não vale
                Interlocked.Increment(ref _leiturasDaLinhaParada);
                double? agora = await Ler("time-pos").ConfigureAwait(false);
                bool andou = agora > antes;
                antes = agora;
                if (!andou) continue;
                // o mpv não redesenha a linha quando o FPS volta depois de um drop-buffers: os números saem do pipe, não da linha velha
                double? fps = await Ler("estimated-vf-fps").ConfigureAwait(false);
                double? exibicao = await Ler("frame-drop-count").ConfigureAwait(false);
                double? decodificador = await Ler("decoder-frame-drop-count").ConfigureAwait(false);
                lock (run.Trava)
                {
                    // uma linha nova chegou durante a leitura (já foi entregue), ou o estado mudou: nada a repetir
                    if (Volatile.Read(ref run.UltimaLinhaMs) != ultima || Volatile.Read(ref _vistaEpoca) != epoca || !ReferenceEquals(_player, player) || !LinhaParada(ultima)
                        || _direct3DSample is not { } amostra) continue;
                    Interlocked.Increment(ref _amostrasRepetidas);
                    EntregarAmostra(amostra with
                    {
                        VfFps = fps > 0 ? (int)Math.Round(fps.Value) : null,
                        RenderDrops = exibicao is { } e ? (int)e : amostra.RenderDrops,
                        DecoderDrops = decodificador is { } d ? (int)d : amostra.DecoderDrops,
                    }, run);
                }
            }
        }
        catch (InvalidOperationException) { } // o processo foi descartado
    }

    /// <summary>Vídeo já visto, à vista, sem reabrir nem parar, e nenhuma linha há mais de <see cref="LinhaParadaMs"/>.</summary>
    bool LinhaParada(long ultima) => _videoSeen && !_foraDeVista && !_estadoFora && !_reopening && !_stopRequested && ultima != 0
        && Environment.TickCount64 - ultima >= LinhaParadaMs && Window.Handle != IntPtr.Zero && !Window.IsMinimized && !Window.IsHidden;

    /// <summary>
    /// Entrega à <see cref="VigiaDoPlayer"/> uma amostra do mpv por segundo (a linha de estado chega ~20 vezes por segundo): o contador de quadros descartados na
    /// exibição, o fps que o mpv mede (ou o que a qualidade anunciada diz) e os Hz do monitor. Só depois do vídeo visto.
    /// </summary>
    void FeedVigiaMpv(Direct3DSample s, Direct3DRun run)
    {
        long agora = Environment.TickCount64;
        if (!_videoSeen || IsPreview || agora - run.LastVigiaMs < 1000) return;
        run.LastVigiaMs = agora;
        if (!JanelaVisivelParaVigia(agora)) return;
        ObservarVigia(new AmostraDaVigia(agora, s.RenderDrops, s.VfFps ?? 0, LerHz(agora), s.AudioVideoMs,
            DescartesDecodificador: s.DecoderDrops, SrtDescartados: SrtDiscarded, FpsAnunciado: _fpsAnunciado));
    }

    /// <summary>O mesmo para o ffplay: os quadros que ele descarta (<c>fd=</c>, via <see cref="ViewerSync.Descartes"/>) e o fps da descrição do vídeo.</summary>
    void FeedVigiaFfplay()
    {
        long agora = Environment.TickCount64;
        if (!_videoSeen || agora - _vigiaFfplayEm < 1000) return;
        _vigiaFfplayEm = agora;
        if (!JanelaVisivelParaVigia(agora)) return;
        ObservarVigia(new AmostraDaVigia(agora, Sync.Descartes, _ffplayFps, LerHz(agora), SrtDescartados: SrtDiscarded, FpsAnunciado: _fpsAnunciado));
    }

    /// <summary>Entrega a amostra à vigia, age sobre a decisão e registra (uma linha por episódio) quando a imagem parecia travada mas a rede ou o decodificador explicam.</summary>
    void ObservarVigia(in AmostraDaVigia a)
    {
        // o botão de conserto recebe a mesma amostra e, enquanto conserta, a vigia fica de fora (não reabre em cima do conserto)
        bool consertando = _conserto.Ativo;
        VigiaAmostraChegou();
        AplicarConserto(_conserto.Observar(a));
        // a resposta "reabrindo" do host vira o visto só com a mesma medida do conserto (descartes/s e fps), não com o fps sozinho
        _hostEspera.Observar(a);
        if (consertando) return;
        OnVigia(_vigia.Observar(a));
        if (_vigia.TomarBloqueio() is not { } b) return;
        Log.Info(b.Causa == "rede"
            ? $"Player: a imagem parecia travada ({b.TaxaPorS:0.#} descartes/s na exibição, {b.Fps} FPS em {b.Hz} Hz), mas a rede descartou {b.Quantidade} pacotes na janela de 10 s; não agi."
            : $"Player: a imagem parecia travada ({b.TaxaPorS:0.#} descartes/s na exibição, {b.Fps} FPS em {b.Hz} Hz), mas o decodificador descartou {b.Quantidade} quadros na janela de 10 s; não agi.");
    }

    bool _vigiaEsperandoJanela;

    /// <summary>
    /// Janela minimizada ou escondida (o app minimizado esconde o player): o mpv descarta quadros de propósito e reabrir traria o player por cima do jogo. Não alimenta a vigia
    /// nem age; quando a janela volta a ficar visível, a vigia refaz a base e dá a graça (<see cref="VigiaDoPlayer.JanelaVoltou"/>).
    /// </summary>
    bool JanelaVisivelParaVigia(long agora)
    {
        // Win32 puro sobre a janela do outro processo (IsIconic/IsWindowVisible/EnumWindows, sem Control.Handle): vale da thread do stdout do player. Sem janela (Handle zero,
        // ainda abrindo ou já fechada) conta como fora: não alimenta a vigia nem age
        bool consertoNoPalco = _conserto.Ativo && SeguidaNaCasca && Volatile.Read(ref _anfitriaoFora) == 0;
        bool fora = _foraDeVista || Window.Handle == IntPtr.Zero || Window.IsMinimized || Window.IsHidden && !consertoNoPalco;
        if (fora) { _vigiaEsperandoJanela = true; return false; }
        if (_vigiaEsperandoJanela) { _vigiaEsperandoJanela = false; _vigia.JanelaVoltou(agora); return false; }
        return true;
    }

    /// <summary>
    /// Age sobre o que a vigia decidiu: uma linha de log por decisão (nunca por amostra), um evento de telemetria na detecção e outro na recuperação ou desistência, e a
    /// ação (ressincronizar o mpv pelo IPC, ou reabrir o player no mesmo lugar). Nunca lança: um erro aqui não pode derrubar a leitura do player.
    /// </summary>
    internal void OnVigia(DecisaoDaVigia d)
    {
        if (d.Acao == AcaoDaVigia.Nada || _stopRequested) return;
        try
        {
            string medidas = $"descartes {d.TaxaPorS:0.#}/s na exibição, esperado {d.EsperadoPorS:0.#}/s, limite {d.LimiarPorS:0.#}/s, {d.Fps} FPS em {d.Hz} Hz{(d.AvMs is { } av ? $", áudio menos vídeo {av} ms" : "")}";
            string causa = d.Motivo == "sem_avanco" ? "o relógio do player parou por 10 s" : medidas;
            switch (d.Acao)
            {
                case AcaoDaVigia.Ressincronizar or AcaoDaVigia.Reabrir:
                    Log.Info(d.Deteccao
                        ? $"[aviso] Player: a imagem travou neste PC ({causa}); {(d.Acao == AcaoDaVigia.Ressincronizar ? "ressincronizando o mpv" : "reabrindo o player")}."
                        : d.NovaTentativa
                            ? $"[aviso] Player: a imagem segue travada {d.DesdeDeteccaoMs / 1000} s depois ({medidas}); nova tentativa: reabrindo o player."
                            : $"[aviso] Player: a imagem continua travada {d.DesdeDeteccaoMs / 1000} s depois ({medidas}); reabrindo o player ({d.ReaberturasNoEpisodio} de {VigiaDoPlayer.MaxReaberturasPorEpisodio}).");
                    if (d.Deteccao) RegistrarTrava(d, "detectado");
                    if (d.Acao == AcaoDaVigia.Ressincronizar) _ = RessincronizarAsync(_ipc);
                    else ReabrirPelaVigia();
                    break;
                case AcaoDaVigia.Recuperou:
                    Log.Info($"Player: a imagem voltou ao normal {d.AteRecuperarMs / 1000} s depois de travar ({d.Resolveu switch { "ressincronizar" => "ressincronizando o mpv", "reabrir" => "reabrindo o player", _ => "sem ajuda do app" }}; descartes {d.TaxaPorS:0.#}/s).");
                    var t = Interlocked.Exchange(ref _tentativaDaTrava, null);
                    t?.Recuperou(() => MedidasDaVigia(d, "recuperado"));
                    break;
                case AcaoDaVigia.Desistiu:
                    Log.Info($"[aviso] Player: a imagem continua travada {d.DesdeDeteccaoMs / 1000} s depois, mesmo depois de {d.ReaberturasNoEpisodio} reabertura(s) ({medidas}); por ora desisti; tento de novo mais tarde. Fechar e abrir a live de novo costuma resolver.");
                    // sem novo midia_falha: um episódio, uma falha; a desistência vai como `desistencias` no midia_recuperada (e falha sem recuperada = não voltou)
                    if (d.Deteccao) RegistrarTrava(d, "detectado");
                    // com o mpv só preferido, uma imagem que não destrava conta contra o Direct3D 11 nesta placa; a live aberta segue como está
                    if (_direct3DActive) AvisarPreferidoFalhou(definitiva: false);
                    break;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Log.Info($"[aviso] Player: a vigia do player falhou ({e.GetType().Name}); o player segue como está.");
        }
    }

    /// <summary>Falha de renderização "imagem travada" na tentativa atual; não interrompe (o vídeo segue aberto) e a recuperação vem da própria vigia.</summary>
    void RegistrarTrava(DecisaoDaVigia d, string resultado)
    {
        var t = _midia.Atual;
        _tentativaDaTrava = t;
        t?.Falhou(Telemetria.EtapaMidia.Renderizacao, Telemetria.MotivoMidia.ImagemTravada, interrompe: false, medidas: () => MedidasDaVigia(d, resultado));
    }

    /// <summary>Só números e códigos (nada de IP, nome ou caminho): vira os campos do <c>midia_falha</c> e do <c>midia_recuperada</c> da imagem travada.</summary>
    internal static JsonObject MedidasDaVigia(DecisaoDaVigia d, string resultado)
    {
        var o = new JsonObject
        {
            ["resultado"] = resultado,
            ["acao"] = d.Acao switch { AcaoDaVigia.Ressincronizar => "ressincronizar", AcaoDaVigia.Reabrir => "reabrir", AcaoDaVigia.Recuperou => "recuperou", AcaoDaVigia.Desistiu => "desistiu", _ => "nada" },
            ["motivo_trava"] = d.Motivo,
            ["taxa_descartes_s"] = d.TaxaPorS, ["esperado_s"] = d.EsperadoPorS, ["limiar_s"] = d.LimiarPorS,
            ["fps"] = d.Fps, ["monitor_hz"] = d.Hz, ["av_ms"] = d.AvMs,
            ["desde_deteccao_ms"] = d.DesdeDeteccaoMs, ["reaberturas"] = d.ReaberturasNoEpisodio, ["desistencias"] = d.DesistenciasNoEpisodio, ["desistencias_acumuladas"] = d.Desistencias,
        };
        if (d.AteRecuperarMs is { } ate) o["ate_recuperar_ms"] = ate;
        if (d.Resolveu != null) o["resolveu"] = d.Resolveu;
        return o;
    }

    async Task RessincronizarAsync(string? ipc)
    {
        bool ok = ipc != null && await MpvIpc.EnviarAsync(ipc, "{\"command\":[\"drop-buffers\"]}", TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        if (ok) { Log.Info("Player: pedi ao mpv para descartar os buffers e ressincronizar (drop-buffers)."); return; }
        if (_stopRequested) return;
        Log.Info("[aviso] Player: não consegui falar com o mpv para ressincronizar; vou reabrir o player.");
        // chega da continuação do IPC (até 2 s depois): a janela pode ter sido minimizada nesse meio tempo; o ReabrirPelaVigia confere
        OnVigia(_vigia.RessincronizacaoFalhou(Environment.TickCount64));
    }

    /// <summary>Reabre o player onde a janela está agora (mesma posição e tamanho; a tela cheia do palco o palco refaz). O <see cref="Restarting"/> avisa o transmissor, que manda quadro-chave novo.</summary>
    /// <summary>
    /// Todos os caminhos da vigia que reabrem passam por aqui, então a checagem da janela também (a ressincronização que falha chega até 2 s depois, e a pessoa pode ter
    /// minimizado ou voltado ao jogo nesse intervalo). Janela minimizada, escondida ou sem handle: não reabre (traria o player por cima do jogo), devolve a reabertura à vigia
    /// (que mede de novo desde a volta da janela) e registra uma vez. Devolve se pediu a reabertura.
    /// </summary>
    internal bool ReabrirPelaVigia()
    {
        if (_foraDeVista || Window.Handle == IntPtr.Zero || Window.IsMinimized || Window.IsHidden)
        {
            _vigia.ReaberturaAdiada(Environment.TickCount64);
            _vigiaEsperandoJanela = true;
            Log.Info("Player: a imagem travou, mas a janela do player está minimizada ou escondida; não agi (reabro quando ela voltar, se ainda estiver travada).");
            return false;
        }
        // um conserto manual em andamento é dono do player (o clique pode ter chegado depois de a vigia decidir, na mesma amostra): ela devolve a reabertura e mede de novo
        if (_conserto.Ativo)
        {
            _vigia.ReaberturaCedida(Environment.TickCount64); // sem ação em curso: se o conserto resolver, a recuperação não é atribuída a uma reabertura que não houve
            Log.Info("Player: a imagem travou, mas o botão de conserto está agindo; não reabri por cima.");
            return false;
        }
        VigiaPediuReabertura(Environment.TickCount64);
        Rectangle? onde = OpenAt;
        if (!Window.IsMinimized && Window.TryGetBounds(out var b) && b.Width >= 160 && b.Height >= 90) onde = b;
        Reopen(onde, Telemetria.GatilhoMidia.Recuperacao); // o gatilho da tentativa nova é a recuperação, não a troca de tamanho da janela
        return true;
    }

    // ------------------------------------------------------------------ botão de conserto (spec 049, fase A)

    /// <summary>Há um conserto manual em andamento (o ícone da barra gira).</summary>
    public bool ConsertoAtivo => _conserto.Ativo;

    /// <summary>O app está reabrindo este player por conta própria (conserto manual em andamento ou reabertura da vigia até a primeira imagem): o palco não deve dizer que a imagem "não chegou".</summary>
    public bool ReabrindoPeloApp => _conserto.Ativo || CliqueOcupado(Environment.TickCount64);

    /// <summary>A frase do conserto (dica do botão): "Consertando…" enquanto dura, o resultado por ~3 s depois, nulo fora disso.</summary>
    public string? TextoDoConserto => _conserto.Texto(Environment.TickCount64);

    /// <summary>O último resultado do conserto e há quantos ms saiu (nulo depois de ~3 s): o ícone da barra o conta com cor e glifo.</summary>
    public (ResultadoDoConserto Resultado, long DesdeMs)? UltimoConserto => _conserto.Ultimo(Environment.TickCount64);

    /// <summary>
    /// O clique no botão de conserto: ressincroniza na hora (mpv) e mede; se não melhorou, ou sem IPC (ffplay), reabre o player (o <see cref="Restarting"/> faz o transmissor mandar quadro-chave
    /// novo para este espectador) e mede de novo. Um clique a cada 10 s; a reabertura conta nos limites da vigia. Chamar da thread da tela; nunca lança.
    /// </summary>
    public void ConsertarAgora()
    {
        try
        {
            // sem player rodando só vale o clique durante uma reabertura (o player antigo já morreu e o novo ainda não abriu): ele responde "cedo demais" em vez de sumir sem resposta
            if (_stopRequested || IsPreview || !(Running || _reopening)) return;
            IniciarConserto(Environment.TickCount64);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Log.Info($"[aviso] Player: o conserto manual falhou ({e.GetType().Name}); o player segue como está."); }
    }

    /// <summary>O clique já aceito pelo <see cref="ConsertarAgora"/> (player rodando, não é prévia): o que o teste exercita sem player de verdade.</summary>
    internal void IniciarConserto(long agora)
    {
        bool vigiaViu = _vigia.Estado != EstadoDaVigia.Normal;
        var d = _conserto.Clicar(agora, _ipc != null, ocupado: CliqueOcupado(agora));
        // só o clique aceito mede o conserto: o recusado ("cedo demais") não pode regravar o que a vigia via no conserto que já está em andamento
        if (d.Resultado != ResultadoDoConserto.CedoDemais) _consertoVigiaViu = vigiaViu;
        AplicarConserto(d);
    }

    /// <summary>A vigia pediu a reabertura agora: o clique fica "ocupado" até a primeira amostra do player novo (<see cref="CliqueOcupado"/>).</summary>
    internal void VigiaPediuReabertura(long agora)
    {
        Volatile.Write(ref _vigiaPlayerNovoAbriu, 0);
        Volatile.Write(ref _vigiaReabriuEm, agora);
        Volatile.Write(ref _vigiaAguardaImagem, 1);
    }

    /// <summary>O player (re)abriu (<c>Launch</c>): a próxima amostra já é a do player novo.</summary>
    internal void VigiaPlayerAbriu() => Volatile.Write(ref _vigiaPlayerNovoAbriu, 1);

    /// <summary>Uma amostra do player chegou: se é a primeira do player que a vigia mandou abrir, a reabertura dela terminou. Amostra do player velho (antes do Launch) não conta.</summary>
    internal void VigiaAmostraChegou()
    {
        if (Volatile.Read(ref _vigiaAguardaImagem) != 0 && Volatile.Read(ref _vigiaPlayerNovoAbriu) != 0) Volatile.Write(ref _vigiaAguardaImagem, 0);
    }

    /// <summary>
    /// O clique cai no meio de uma reabertura? Vale a do próprio player (<c>_reopening</c>) e a que a vigia pediu: "ocupado" vai do pedido dela até a primeira amostra do player novo
    /// (o <c>_reopening</c> zera ~1,2 s depois de matar o player, antes do mpv com D3D mostrar a primeira imagem, o que pode passar de 5 s), com teto para não bloquear o
    /// botão se a imagem nunca chega. Sem pedido da vigia (sentinela) não há conta de tempo: <c>TickCount64 - long.MinValue</c> estoura.
    /// </summary>
    internal bool CliqueOcupado(long agora)
    {
        if (_reopening) return true;
        long em = Volatile.Read(ref _vigiaReabriuEm);
        if (em == SemReaberturaDaVigia || Volatile.Read(ref _vigiaAguardaImagem) == 0) return false;
        return agora - em < VigiaOcupadoTetoMs;
    }

    /// <summary>Faz andar os prazos do conserto quando não chegam amostras (player reabrindo, janela escondida). Barato fora do conserto; chamado pelo relógio da barra.</summary>
    public void ConsertoPasso(bool anfitriaoFora = false) => ConsertoPassoEm(Environment.TickCount64, anfitriaoFora);

    internal void ConsertoPassoEm(long agora, bool anfitriaoFora)
    {
        Volatile.Write(ref _anfitriaoFora, anfitriaoFora ? 1 : 0);
        FecharEsperaDoHost(_hostEspera.Passo(agora)); // os 5 s sem resposta do host andam com o relógio da barra, ativo ou não o conserto
        if (!_conserto.Ativo) return;
        // janela minimizada ou escondida (a pessoa voltou ao jogo): o prazo não anda nem o player reabre por cima do jogo; o conserto termina sem culpa. Sem handle ainda (player
        // reabrindo) não é "fora": a janela nova ainda vai abrir
        if (JanelaForaDoConserto()) { AplicarConserto(_conserto.JanelaFora(agora)); return; }
        AplicarConserto(_conserto.Passo(agora));
    }

    /// <summary>
    /// O ffplay é janela "dona" da principal (não filha): minimizar o app o esconde (IsWindowVisible falso), o que a checagem da janela do player pega, mas só quando o handle existe. Com o player
    /// reabrindo (handle zero, ~13 s no ffplay) a checagem da janela é cega, então a casca também diz se o anfitrião está minimizado ou escondido (<see cref="ConsertoPasso"/>).
    /// </summary>
    bool JanelaForaDoConserto() => _foraDeVista || Volatile.Read(ref _anfitriaoFora) != 0 || Window.Handle != IntPtr.Zero && (Window.IsMinimized || EscondidaForaDoConserto());
    int _anfitriaoFora;

    /// <summary>Só para teste: a regra do conserto deste player.</summary>
    internal ConsertoManual Conserto => _conserto;

    internal void AplicarConserto(DecisaoDoConserto d)
    {
        if (d.Acao == AcaoDoConserto.Nada) return;
        try
        {
            switch (d.Acao)
            {
                case AcaoDoConserto.Ressincronizar:
                    Log.Info("Player: conserto manual pedido; ressincronizando o mpv.");
                    _ = ConsertoRessincronizarAsync(_ipc);
                    break;
                case AcaoDoConserto.Reabrir:
                    // a reabertura pode chegar até 12 s depois do clique (a ressincronização não melhorou): a mesma checagem da vigia, senão o player abriria por cima do jogo
                    // (a mesma regra do ConsertoPasso: sem handle é player reabrindo, não janela fora)
                    if (JanelaForaDoConserto())
                    {
                        Log.Info("Player: conserto manual: a janela do player está minimizada ou escondida; não reabri.");
                        AplicarConserto(_conserto.ReaberturaRecusada(Environment.TickCount64));
                        break;
                    }
                    Log.Info("Player: conserto manual: reabrindo o player.");
                    Rectangle? onde = OpenAt;
                    if (!Window.IsMinimized && Window.TryGetBounds(out var b) && b.Width >= 160 && b.Height >= 90) onde = b;
                    _vigia.ReaberturaManual(Environment.TickCount64);
                    Reopen(onde, Telemetria.GatilhoMidia.ConsertoManual); // o Restarting manda o reabrir_player ao host
                    break;
                case AcaoDoConserto.Concluir when d.Resultado is { } r:
                    Log.Info($"Player: conserto manual: {ConsertoManual.Codigo(r)} ({d.Ms / 1000.0:0.#} s; descartes {d.DescartesAntes:0.#}/s e {d.FpsAntes} FPS antes, {d.DescartesDepois:0.#}/s e {d.FpsDepois} FPS depois).");
                    if (!d.Registrar) break;
                    if (r == ResultadoDoConserto.NaoVoltou && JanelaAVista())
                    {
                        // a imagem que chega já vem ruim: o problema parece estar no host. Avisa-o (uma vez por conserto) e segura o evento até a resposta, para ele levar o campo host
                        lock (_adiadoGate) _adiado = (d, _consertoVigiaViu);
                        _hostEspera.Iniciar(Environment.TickCount64);
                        try { TravouAqui?.Invoke(); } catch (Exception e) when (e is not OutOfMemoryException) { Log.Info($"[aviso] Player: não consegui avisar quem transmite ({e.GetType().Name})."); }
                    }
                    else Telemetria.CaminhoMidia.ConsertoManual(MedidasDoConserto(d, r, _consertoVigiaViu, NaInterfaceWeb));
                    break;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Log.Info($"[aviso] Player: o conserto manual falhou ({e.GetType().Name}); o player segue como está.");
        }
    }

    /// <summary>A janela do player está à vista (nem minimizada, nem escondida, nem o app fora): só então o "não voltou" vale como pedido ao host.</summary>
    bool JanelaAVista() => !_foraDeVista && Volatile.Read(ref _anfitriaoFora) == 0 && Window.Handle != IntPtr.Zero && !Window.IsMinimized && !Window.IsHidden;

    /// <summary>
    /// A resposta do host (<c>conserto_host</c>, entregue pelo MainForm). Vale só nos 5 s seguintes ao <c>travou_aqui</c> e uma vez; devolve se valeu. A resposta nunca traz a barra de volta
    /// (o ícone muda; quem mostra a barra é o mouse) e grava o <c>conserto_manual</c> adiado com o campo <c>host</c>.
    /// </summary>
    public bool RespostaDoHost(AcaoDoHost acao) => RespostaDoHost(acao, Environment.TickCount64);

    internal bool RespostaDoHost(AcaoDoHost acao, long ms)
    {
        var codigo = _hostEspera.Responder(acao, ms);
        if (codigo == null) return false;
        FecharEsperaDoHost(codigo);
        return true;
    }

    /// <summary>O que a resposta do host faz com o ícone e a dica agora (nada além do que o conserto já mostra, se não houve resposta).</summary>
    public VisaoDoHost HostNaBarra => _hostEspera.Visao(Environment.TickCount64);

    internal void ImagemNovaDoHost(long ms) => _hostEspera.ImagemNova(ms);

    /// <summary>Grava o <c>conserto_manual</c> do "não voltou" que esperava o host, com o campo <c>host</c> (resposta, <c>sem_resposta</c>). Uma vez só: o adiado sai da fila ao gravar.</summary>
    void FecharEsperaDoHost(string? host)
    {
        if (host == null) return;
        (DecisaoDoConserto Decisao, bool VigiaViu)? a;
        lock (_adiadoGate) { a = _adiado; _adiado = null; }
        if (a is not { } x || x.Decisao.Resultado is not { } r) return;
        var o = MedidasDoConserto(x.Decisao, r, x.VigiaViu, NaInterfaceWeb);
        o["host"] = host;
        Telemetria.CaminhoMidia.ConsertoManual(o);
    }

    /// <summary>Só números e códigos (nada de IP, nome ou caminho): os campos do <c>conserto_manual</c>.</summary>
    internal static JsonObject MedidasDoConserto(DecisaoDoConserto d, ResultadoDoConserto r, bool vigiaViu, bool web)
    {
        var o = new JsonObject
        {
            ["lado"] = Telemetria.CaminhoMidia.Viewer, ["resultado"] = ConsertoManual.Codigo(r), ["interface"] = Telemetria.CaminhoMidia.Interface(web),
            ["ms"] = d.Ms, ["descartes_s_antes"] = d.DescartesAntes, ["fps_antes"] = d.FpsAntes,
            ["descartes_s_depois"] = d.DescartesDepois, ["fps_depois"] = d.FpsDepois, ["vigia_viu"] = vigiaViu,
        };
        if (d.Etapa != null) o["etapa"] = d.Etapa;
        return o;
    }

    async Task ConsertoRessincronizarAsync(string? ipc)
    {
        bool ok = ipc != null && await MpvIpc.EnviarAsync(ipc, "{\"command\":[\"drop-buffers\"]}", TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        if (ok) { Log.Info("Player: conserto manual: pedi ao mpv para descartar os buffers e ressincronizar (drop-buffers)."); return; }
        if (_stopRequested) return;
        Log.Info("[aviso] Player: conserto manual: não consegui falar com o mpv para ressincronizar; vou reabrir o player.");
        AplicarConserto(_conserto.RessincronizacaoFalhou(Environment.TickCount64));
    }

    string LiveUrl() => $"srt://127.0.0.1:{_relayPort}?mode=caller&latency={_latencyMs * 1000L}&passphrase={_passphrase}&pbkeylen=16&transtype=live&connect_timeout=10000";

    async Task TryDirect3DAsync(string? vulkanFailure, bool restartSender)
    {
        try { await TryDirect3DCoreAsync(vulkanFailure, restartSender).ConfigureAwait(false); }
        finally { SetPreparingDirect3D(false); } // o aviso do palco some quando o vídeo abre (Direct3D 11 ou CPU), a live fecha ou a espera falha
    }

    async Task TryDirect3DCoreAsync(string? vulkanFailure, bool restartSender)
    {
        try
        {
            // A instalação pode terminar para a próxima live mesmo se esta precisar seguir na CPU.
            // na recuperação (o Vulkan acabou de falhar) a espera é maior que na abertura direta
            var timeout = vulkanFailure != null ? Direct3DRecoveryPreparationTimeout : Direct3DPreparationTimeout;
            if (vulkanFailure == null && PlacaSemDecodificacaoVulkan && !AvoidVulkan && !PreferDirect3D && Direct3DPlacaPreparationTimeout < timeout)
                timeout = Direct3DPlacaPreparationTimeout;
            var preparo = PrepareDirect3D!();
            // mpv já instalado: a tarefa termina na hora e nada pisca. Se a espera passa do aviso, o palco diz o que está acontecendo.
            if (!preparo.IsCompleted && Direct3DPreparingNoticeAfter < timeout
                && await Task.WhenAny(preparo, Task.Delay(Direct3DPreparingNoticeAfter)).ConfigureAwait(false) != preparo && !_stopRequested)
            {
                SetPreparingDirect3D(true);
                timeout -= Direct3DPreparingNoticeAfter; // o prazo total continua sendo o mesmo
            }
            _direct3DExecutable = await preparo.WaitAsync(timeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            Log.Info("Player: o Direct3D 11 ainda está sendo preparado.");
        }
        if (_stopRequested) return;
        if (_direct3DExecutable == null)
        {
            _midia.Comecar(Telemetria.GatilhoMidia.Outro, Caminho("d3d11va", "d3d11", null))
                .Falhou(Telemetria.EtapaMidia.Decodificacao, Telemetria.MotivoMidia.D3d11Indisponivel);
            RecoverFromDirect3D(vulkanFailure == null ? "Direct3D 11 indisponível" : $"{vulkanFailure}; Direct3D 11 indisponível", restartSender);
            return;
        }
        Log.Info(vulkanFailure == null ? "Player: abrindo a live com Direct3D 11."
            : $"Player: {vulkanFailure}; tentando Direct3D 11 nesta live.");
        if (restartSender) Relaunch(LaunchDirect3D);
        else LaunchDirect3D();
    }

    void LaunchDirect3D()
    {
        _direct3DActive = true;
        _videoSeen = false;
        _direct3DSample = null;
        _dropRatePerS = double.NaN;
        UsingHardware = false;
        StartedAt = DateTime.Now;
        Sync.Reset();
        _ipc = IsPreview ? null : MpvIpc.NovoNome();
        IntPtr peca = PecaDoHospedeiro();
        if (_stopRequested) return; // a live fechou enquanto o lugar era pedido: nada de processo nem de "hospedado"
        var ipc = _ipc; // o pipe DESTA abertura: os retornos abaixo podem chegar depois de outra já ter trocado o _ipc
        DefinirHospedado(peca != IntPtr.Zero);
        _ipcPronto = null;
        Window.Hospedar(peca);
        _vigia.RessincronizarDisponivel = _ipc != null;
        long abertoEm = Environment.TickCount64;
        _vigia.PlayerAberto(abertoEm);
        _conserto.PlayerAberto(abertoEm);
        VigiaPlayerAbriu();

        Process player;
        int result = 0; // 0: aguardando vídeo; 1: D3D11 confirmado; 2: sem decodificação por hardware.
        var tentativa = _midia.Comecar(Telemetria.GatilhoMidia.Outro, Caminho("d3d11va", "d3d11", peca != IntPtr.Zero));
        Process? opening = null;
        int descarteAgendado = 0; // o drop-buffers da abertura sai uma vez por processo, mesmo se o mpv repetir a linha de "tocando"
        var run = new Direct3DRun();
        try
        {
            player = Tools.Start(_direct3DExecutable!, Direct3DArgs(peca), "mpv-live", redirectStdin: false,
                onStderr: line => { CountSrtDrops(line); run.Observe(line); },
                onStdout: line =>
                {
                    const string prefix = "STREEMU_D3D11 ";
                    if (line.StartsWith("STREEMU_MPV_STATUS ", StringComparison.Ordinal))
                    {
                        // o mpv escreve esta linha ~20 vezes por segundo e ela nunca ia para o log (só para a amostra da telemetria): 1 a cada 10 s
                        if (ParseMpvStatus(line) is { } sample)
                        {
                            lock (run.Trava)
                            {
                                Volatile.Write(ref run.UltimaLinhaMs, Environment.TickCount64);
                                if (sample.VfFps > 0) Volatile.Write(ref _quadroEm, Environment.TickCount64);
                                EntregarAmostra(sample, run);
                            }
                            // sem o áudio ainda (avsync "nan") a linha não diz nada: a primeira amostra com medida abre a conta dos 10 s
                            if (sample.AudioVideoMs != null && StatusLogDue(ref run.LastStatusLogMs, Environment.TickCount64, StatusLogEvery)) Log.Info(StatusLogText(sample));
                        }
                        return;
                    }
                    run.Observe(line);
                    if (!line.StartsWith(prefix, StringComparison.Ordinal)) return;
                    // hospedado, desligar e religar o vídeo (vid=no/auto) pode repetir a linha, às vezes ainda sem hwdec: ela não vale de novo
                    if (peca != IntPtr.Zero && Volatile.Read(ref result) != 0) return;
                    var fields = line[prefix.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (fields.Length == 4 && fields[0] == "d3d11va")
                    {
                        if (int.TryParse(fields[1], out int w) && int.TryParse(fields[2], out int h) && w > 0 && h > 0)
                        {
                            VideoSize = new Size(w, h);
                            if (double.TryParse(fields[3], CultureInfo.InvariantCulture, out double aspect)
                                && aspect >= 1.0 / 3 && aspect <= 5)
                                VideoAspect = aspect;
                        }
                        UsingHardware = true;
                        Volatile.Write(ref result, 1);
                        run.Playing.Restart(); // o "tempo assistido" do evento de queda conta daqui
                        Log.Info("Player: decodificação por hardware confirmada pelo Direct3D 11.");
                        _videoSeen = true;
                        // só hospedado (Hospedeiro ligado): o modo antigo não muda (PR #597)
                        if (Hospedeiro != null && Interlocked.Exchange(ref descarteAgendado, 1) == 0) AgendarDescarteDaAbertura(() => opening, ipc);
                        if (peca != IntPtr.Zero && _ipc == ipc) { _ipcPronto = ipc; AplicarEstadoDaPeca(); }
                        var tamanho = VideoSize;
                        tentativa.VideoOk(() => tamanho is { } t ? new JsonObject { ["resolucao"] = Telemetria.CaminhoMidia.Resolucao(t.Width, t.Height) } : null);
                    }
                    else
                    {
                        Volatile.Write(ref result, 2);
                        Tools.KillQuietly(opening);
                    }
                });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            tentativa.Falhou(Telemetria.EtapaMidia.Renderizacao, Telemetria.MotivoMidia.D3d11NaoAbriu);
            if (TryRetryDirect3DAfterReset()) return;
            Direct3DRejected?.Invoke();
            AvisarPreferidoFalhou(definitiva: true);
            RecoverFromDirect3D("não consegui abrir o player Direct3D 11", restartSender: false);
            return;
        }

        opening = player;
        _player = player;
        if (_stopRequested || Volatile.Read(ref result) == 2) Tools.KillQuietly(player);
        Audio.AttachWhenReady();
        _ = ObserveDirect3DAsync();
        // só hospedado: o modo antigo não muda
        if (Hospedeiro != null && ipc != null && !IsPreview) _ = RepetirLinhaParadaAsync(player, ipc, run);

        async Task ObserveDirect3DAsync()
        {
            var exit = player.WaitForExitAsync();
            if (await Task.WhenAny(exit, Task.Delay(Direct3DPlaybackTimeout)).ConfigureAwait(false) != exit
                && ReferenceEquals(_player, player) && Volatile.Read(ref result) == 0)
                Tools.KillQuietly(player);
            await exit.ConfigureAwait(false);
            if (!ReferenceEquals(_player, player) || _reopening) return;
            int outcome = Volatile.Read(ref result);
            if (!_stopRequested && (outcome != 1 || SafeExit(player) != 0))
            {
                // sem hardware ou sem vídeo em 8 s: não decodificou; com vídeo e depois saída com erro: caiu já desenhando
                var amostra = _direct3DSample;
                tentativa.Falhou(outcome == 1 ? Telemetria.EtapaMidia.Renderizacao : Telemetria.EtapaMidia.Decodificacao,
                    outcome == 2 ? Telemetria.MotivoMidia.D3d11SemHardware : Telemetria.MotivoMidia.D3d11NaoManteve,
                    medidas: () => amostra == null ? null : new JsonObject
                    {
                        ["descartes_exibicao"] = amostra.RenderDrops, ["descartes_decodificador"] = amostra.DecoderDrops,
                    });
                // só a falha de abrir (sem hardware ou sem vídeo): quem já desenhou e caiu depois não foi o driver ainda voltando
                if (outcome != 1 && TryRetryDirect3DAfterReset()) return;
                if (outcome == 2)
                {
                    Direct3DRejected?.Invoke();
                    AvisarPreferidoFalhou(definitiva: true);
                }
                else if (_direct3DOnlyPreferred && !_stopRequested) Volatile.Write(ref _falhaPreferidoPendente, 1); // ver VideoOk no Launch
                RecoverFromDirect3D("o player Direct3D 11 não conseguiu manter a reprodução");
            }
            else
            {
                // saiu com código 0 depois de mostrar vídeo, sem ninguém pedir e sem a pessoa fechar a janela ("Quit"): "End of file" é a conexão que acabou
                if (!_stopRequested && outcome == 1 && !string.Equals(run.ExitReason, "Quit", StringComparison.Ordinal))
                    await DeclareDropAsync(run, tentativa).ConfigureAwait(false);
                AvisarFim();
            }
        }
    }

    /// <summary>
    /// O mpv saiu sozinho de uma live que ele mostrava. Espera <see cref="DropGrace"/> (se o transmissor encerrou a live, o Stop() da mensagem dele chega
    /// antes e isto não é queda) e então guarda o <see cref="Drop"/> e registra <c>midia_falha</c> fatal (a live fecha para quem assiste e nada tenta de
    /// novo): tempo assistido, se o SRT estourou, a última sincronia do mpv, os FPS e a resolução. Só códigos e números; sem IP nem nome.
    /// O motivo é <c>srt_estourou</c> só quando o player não acompanhou (<see cref="PlayerFellBehind"/>); nos outros casos é <c>conexao_caiu</c>, porque o
    /// mpv terminar com "End of file" também é a internet ou o PC de quem transmite caindo.
    /// </summary>
    async Task DeclareDropAsync(Direct3DRun run, Telemetria.CaminhoMidia.Tentativa tentativa)
    {
        await Task.Delay(DropGrace).ConfigureAwait(false);
        if (_stopRequested) return;
        var amostra = _direct3DSample;
        var tamanho = VideoSize;
        int assistiu = (int)run.Playing.Elapsed.TotalSeconds;
        bool srtFull = run.SrtFull, srtSequence = run.SrtSequence;
        int descartesRecentes = run.DropsGrowth;
        bool atrasado = PlayerFellBehind(srtFull || srtSequence, amostra, descartesRecentes);
        Drop = new PlayerDrop(atrasado, amostra?.Fps, assistiu);
        // a live fecha aqui, sem volta ao ffplay para esperar: o player não acompanhar já é prova contra ele (conexão caída não é)
        if (atrasado) AvisarPreferidoFalhou(definitiva: false);
        Log.Info($"[aviso] Player: o mpv terminou sozinho depois de {assistiu} s ({run.ExitReason ?? "sem motivo"}"
            + $"{(srtFull ? "; o buffer do SRT encheu" : "")}{(srtSequence ? "; o SRT perdeu a sequência" : "")}"
            + $"; {(atrasado ? "o player não acompanhou" : "tratado como conexão caída")}); a live fecha por aqui.");
        tentativa.Falhou(Telemetria.EtapaMidia.Recepcao, atrasado ? Telemetria.MotivoMidia.SrtEstourou : Telemetria.MotivoMidia.ConexaoCaiu, fatal: true,
            medidas: () =>
            {
                var o = new JsonObject
                {
                    ["assistiu_s"] = assistiu, ["srt_sem_espaco"] = srtFull, ["srt_sequencia"] = srtSequence, ["descartes_recentes"] = descartesRecentes,
                };
                if (amostra != null)
                {
                    o["av_ms"] = amostra.AudioVideoMs;
                    o["descartes_exibicao"] = amostra.RenderDrops;
                    o["descartes_decodificador"] = amostra.DecoderDrops;
                    o["fps"] = amostra.Fps;
                }
                if (tamanho is { } t) o["resolucao"] = Telemetria.CaminhoMidia.Resolucao(t.Width, t.Height);
                return o;
            });
    }

    /// <summary>
    /// A primeira tentativa do Direct3D 11 de uma recuperação de reset do driver falhou ao abrir, dentro de <see cref="Direct3DRetryWindow"/> do reset:
    /// o driver provavelmente ainda estava voltando. Espera <see cref="Direct3DRetryDelay"/> e tenta o Direct3D 11 mais uma vez, refazendo o SRT do
    /// transmissor (<see cref="Relaunch"/>). Nessa primeira falha o chamador não dispara <see cref="Direct3DRejected"/> (o app bloquearia o Direct3D 11
    /// por 2 min) nem cai na CPU. Vale uma vez por recuperação; a segunda falha segue o caminho de sempre. Devolve verdadeiro se agendou a nova tentativa.
    /// </summary>
    bool TryRetryDirect3DAfterReset()
    {
        if (_stopRequested || Interlocked.Exchange(ref _retryDirect3DAfterReset, 0) != 1) return false;
        if (Environment.TickCount64 - _deviceLostAtMs > (long)Direct3DRetryWindow.TotalMilliseconds) return false;
        Log.Info("Player: o Direct3D 11 falhou logo depois do reset da placa de vídeo; tentando de novo em instantes.");
        _midia.Preparar(Telemetria.GatilhoMidia.Recuperacao);
        _ = Task.Run(async () =>
        {
            await Task.Delay(Direct3DRetryDelay).ConfigureAwait(false);
            if (_stopRequested || _reopening) return;
            Relaunch(LaunchDirect3D);
        });
        return true;
    }

    internal const int DescarteDaAberturaMs = 3000;

    /// <summary>
    /// Uma vez por abertura do mpv da live hospedada: ~3 s depois do primeiro quadro pede um <c>drop-buffers</c>. Medido em 2026-12-10 (plano 048-f10, seção 5, S6): o mpv começa a tocar
    /// pelo primeiro dado e segue a 1x, então o atraso da abertura (~0,88 s de cache do demuxer) nunca é recuperado e a live fica ~0,8 s atrás do ffplay; um drop-buffers
    /// alguns segundos depois zerou o atraso (desligar o cache não resolveu). Não é ação da vigia: avisa-a (<see cref="VigiaDoPlayer.DescarteDaAbertura"/>) para que os ~1-2 s
    /// sem quadros até o próximo quadro-chave não a disparem, e não passa pelo <see cref="RessincronizarAsync"/> (falha do IPC é só log, nunca reabre).
    /// </summary>
    void AgendarDescarteDaAbertura(Func<Process?> doPlayer, string? ipc)
    {
        if (ipc == null || IsPreview) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(DescarteDaAberturaMs).ConfigureAwait(false);
                // a época: o processo que viu o quadro tem de ser o atual, ainda vivo, com o mesmo pipe
                // doPlayer: o processo DESTA abertura (o stdout pode chegar antes de a variável ser atribuída, por isso lido só depois da espera)
                var player = doPlayer();
                if (player == null || _stopRequested || _reopening || !ReferenceEquals(_player, player) || _ipc != ipc || player.HasExited) return;
                _vigia.DescarteDaAbertura(Environment.TickCount64);
                bool ok = await MpvIpc.EnviarAsync(ipc, "{\"command\":[\"drop-buffers\"]}", TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                Log.Info(ok ? "Player: descartei o atraso da abertura do mpv (drop-buffers)."
                            : "Player: não consegui descartar o atraso da abertura do mpv; sigo assim.");
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or System.ComponentModel.Win32Exception or ObjectDisposedException)
            {
                Log.Info("Player: não consegui descartar o atraso da abertura do mpv; sigo assim.");
            }
        });
    }

    string[] Direct3DArgs(IntPtr peca)
    {
        var size = OpenAt?.Size ?? new Size(1280, 720);
        return
        [
            "--no-config", "--load-scripts=no", "--load-auto-profiles=no", "--ytdl=no",
            "--access-references=no", "--autoload-files=no", "--sid=no", "--no-osc", "--drag-and-drop=no",
            "--profile=low-latency", "--video-sync=audio",
            // LIV-178 (campo, 2026-11-25): live de 3440x1370 a 120 FPS: o mpv mostrava o vídeo a cerca de metade da velocidade (áudio menos vídeo
            // crescendo ~0,5 s por segundo) com os dois contadores de descarte em 0, até o buffer do SRT encher e o mpv sair. Causa confirmada em
            // 2026-11-30: o perfil low-latency liga video-latency-hacks, e num monitor de 60 Hz o mpv tocava 12 s de vídeo em 24,6 s (avsync crescendo
            // ~1 s por segundo, 0 descartes). Com "--video-latency-hacks=no" (a ORDEM importa: tem que vir depois do perfil, que liga a opção) o mesmo teste
            // deu 12,6 s e descartou o excedente (716 quadros), que é o certo em 60 Hz; em 165 Hz deu 12,6 s e 0 descartes.
            "--video-latency-hacks=no",
            // "vo" já era o padrão do perfil; fica explícito. Não use "decoder": o manual do mpv não o recomenda, e descartar na decodificação do H.264
            // pode estragar a imagem até o próximo quadro-chave, com uma oscilação de rede já disparando isso por causa do video-sync=audio com latência baixa.
            "--framedrop=vo",
            "--vo=gpu-next", "--gpu-api=d3d11",
            "--gpu-context=d3d11", "--hwdec=d3d11va", "--hwdec-software-fallback=no",
            // A entrada continua restrita ao SRT local e aos formatos que o transmissor usa.
            "--demuxer=lavf", "--demuxer-lavf-format=mpegts", "--vd=h264", "--ad=opus,libopus",
            "--demuxer-lavf-probesize=3000000", "--demuxer-lavf-analyzeduration=2.5",
            "--stream-lavf-o=protocol_whitelist=srt",
            "--demuxer-lavf-o=protocol_whitelist=srt,format_whitelist=mpegts,codec_whitelist=%17%h264,opus,libopus",
            $"--title={_title}", $"--geometry={size.Width}x{size.Height}", Borderless ? "--no-border" : "--border",
            "--msg-color=no", "--term-osd=force",
            // pipe local para a VigiaDoPlayer mandar "drop-buffers" (ressincronizar) sem reabrir; nome único por processo, sem nada da pessoa
            .. (_ipc is { } ipc ? new[] { MpvIpc.Argumento(ipc) } : Array.Empty<string>()),
            "--term-playing-msg=STREEMU_D3D11 ${hwdec-current} ${width} ${height} ${video-params/aspect}",
            // os ":" são o valor de quando a propriedade ainda não existe (sem áudio o avsync fica vazio): sem eles a linha perde um campo e os outros deslizam
            "--term-status-msg=STREEMU_MPV_STATUS ${=avsync:nan} ${=frame-drop-count:0} ${=decoder-frame-drop-count:0} ${=container-fps:0} ${=estimated-vf-fps:0}",
            // hospedado: desenha dentro da peça; force-window mantém a janela com vid=no; teclado e mouse ficam com a peça (o mpv nem os lê)
            .. (peca != IntPtr.Zero ? new[] { $"--wid={peca.ToInt64()}", "--force-window=yes", "--input-default-bindings=no", "--input-vo-keyboard=no", "--input-cursor=no", "--cursor-autohide=no" } : Array.Empty<string>()),
            "--", LiveUrl(),
        ];
    }

    static string[] WindowArgs(Rectangle? at) => at is { } r
        ? new[] { "-x", r.Width.ToString(), "-y", r.Height.ToString(), "-left", r.X.ToString(), "-top", r.Y.ToString() }
        : new[] { "-x", "1280", "-y", "720" };

    /// <summary>
    /// Reabre o ffplay em outra posição e tamanho (a janela do ffplay não escala por fora: spike de 2026-11-06). Avisa quem transmite
    /// ANTES, como na volta para a CPU (<see cref="Restarting"/>), mantém o mesmo modo de decodificação e NÃO dispara
    /// <see cref="Exited"/>. A imagem some por alguns segundos, até o próximo quadro-chave. Nulo = tamanho normal.
    /// Uso: <c>viewer.Reopen(new Rectangle(1400, 780, 480, 270));</c>
    /// </summary>
    public void Reopen(Rectangle? at, Telemetria.GatilhoMidia gatilho = Telemetria.GatilhoMidia.ReaberturaJanela)
    {
        var old = _player;
        if (old is not { HasExited: false }) return;
        if (Interlocked.CompareExchange(ref _reopeningFlag, 1, 0) != 0) return;
        _videoSeen = false; // a imagem some até o próximo quadro-chave: o aviso de qualidade recomeça quando ela voltar
        _ipcPronto = null; // o pipe é do processo que vai morrer
        OpenAt = at;
        Task.Run(() =>
        {
            try
            {
                Restarting?.Invoke();
                Tools.KillQuietly(old);
                Thread.Sleep(1200); // dá tempo do envio novo ficar pronto
                _player = null;
                Volatile.Write(ref _reopeningFlag, 0);
                if (!_stopRequested)
                {
                    _midia.Preparar(gatilho);
                    if (_direct3DActive) LaunchDirect3D();
                    else Launch(UsingHardware);
                }
            }
            finally { Volatile.Write(ref _reopeningFlag, 0); }
        });
    }

    /// <summary>Só vale antes do <see cref="RecoverFromDirect3D"/>, que gasta a marca de "só preferido".</summary>
    void AvisarPreferidoFalhou(bool definitiva)
    {
        if (_direct3DOnlyPreferred && !_stopRequested) Direct3DPreferidoFalhou?.Invoke(definitiva);
    }

    /// <summary>
    /// O Direct3D 11 não ficou disponível ou não manteve a reprodução. Se ele foi só preferido (<see cref="PreferDirect3D"/> ou
    /// <see cref="PlacaSemDecodificacaoVulkan"/>), volta ao ffplay com Vulkan, que é o que a live usaria sem a preferência; se o Vulkan falhar depois, segue a recuperação de sempre. Nos outros casos (inclusive
    /// <see cref="AvoidVulkan"/>), cai na CPU como antes.
    /// </summary>
    void RecoverFromDirect3D(string reason, bool restartSender = true)
    {
        if (!_direct3DOnlyPreferred || !UseHardware) { RecoverOnCpu(reason, restartSender); return; }
        _direct3DOnlyPreferred = false;
        Log.Info($"[aviso] Player: {reason}; abrindo pelo ffplay com Vulkan.");
        _midia.Preparar(Telemetria.GatilhoMidia.Recuperacao);
        if (restartSender) Relaunch(() => Launch(true));
        else if (!_stopRequested) Launch(true);
    }

    void RecoverOnCpu(string reason, bool restartSender = true)
    {
        FellBackToCpu = reason;
        Log.Info($"[aviso] Player: {reason}; abrindo de novo decodificando na CPU.");
        _midia.Preparar(Telemetria.GatilhoMidia.Recuperacao);
        if (restartSender) Relaunch(() => Launch(false));
        else if (!_stopRequested) Launch(false);
    }

    void Relaunch(Action launch)
    {
        if (_stopRequested) return;
        Restarting?.Invoke();
        if (Restarting != null) Thread.Sleep(1200);
        if (!_stopRequested) launch();
    }

    static int SafeExit(Process? p) { try { return p?.ExitCode ?? -1; } catch { return -1; } }

    /// <summary>
    /// O ffplay terminou com um código de queda do Windows (violação de acesso, estouro de pilha/fail-fast, instrução ilegal, heap corrompido), não com uma saída normal
    /// (0, -autoexit) nem com o kill do app (que dá -1 ou 1, nunca estes). Não reaproveita o GuardaDaAtualizacao.EhQueda: aquela lista é de .NET e do carregador de DLL.
    /// </summary>
    /// <remarks>
    /// <paramref name="fimDoStream"/>: o stderr já disse que a conexão SRT acabou (<see cref="LinhaDeFimDeStream"/>), então a saída é o fim da live (-autoexit), não falha do Vulkan,
    /// mesmo que o driver derrube o ffplay no desmonte. Limitação: o ffplay não escreve nada ao fechar pela janela ou pelo 'q', e a janela some do mesmo jeito numa queda; sem
    /// sinal confiável de "a pessoa fechou", uma queda no desmonte depois disso ainda cai no fallback. O app não inventa heurística para isso.
    /// </remarks>
    internal static bool EhQuedaDoPlayer(int code, bool fimDoStream = false) => !fimDoStream && unchecked((uint)code) is 0xC0000005 or 0xC0000409 or 0xC000001D or 0xC0000374;

    /// <summary>Linha do stderr do ffplay que diz que a conexão com o transmissor terminou (mesmas linhas do caso network-close dos testes).</summary>
    internal static bool LinhaDeFimDeStream(string l) =>
        l.Contains("I/O error", StringComparison.OrdinalIgnoreCase) || l.Contains("Connection reset", StringComparison.OrdinalIgnoreCase)
        || l.Contains("Connection timed out", StringComparison.OrdinalIgnoreCase) || l.Contains("Broken pipe", StringComparison.OrdinalIgnoreCase)
        || l.Contains("Connection to ", StringComparison.Ordinal) && l.Contains("failed", StringComparison.OrdinalIgnoreCase);

    /// <summary>Anel de 10 linhas do stderr do ffplay; sem IP, caminho nem URL com segredo (a URL srt:// da live aparece nele).</summary>
    static void GuardarUltimaLinha(Queue<string> fila, string linha)
    {
        string t = Telemetria.Higiene.Limpar(System.Text.RegularExpressions.Regex.Replace(linha, @"srt://\S+", "srt://<url>")).Trim();
        if (t.Length == 0) return;
        if (t.Length > 200) t = t[..200];
        lock (fila) { fila.Enqueue(t); while (fila.Count > 10) fila.Dequeue(); }
    }

    public void Stop()
    {
        _stopRequested = true;
        Volatile.Write(ref _falhaPreferidoPendente, 0);
        _ipcPronto = null;
        DefinirHospedado(false);
        FecharEsperaDoHost(_hostEspera.Encerrar()); // fechou antes dos 5 s: grava sem_resposta na hora, uma vez só
        SetPreparingDirect3D(false);
        _midia.Encerrar();
        Tools.KillQuietly(_player);
        _tap?.Dispose();
        _tap = null;
        // hospedado, parar durante o preparo do mpv, a abertura ou uma reabertura não tem processo que avise: o fim sai daqui, uma vez só
        if (Hospedeiro != null) AvisarFim();
    }

    int _fimAvisado;

    /// <summary>Um <see cref="Exited"/> por abertura quando hospedado (o <see cref="Stop"/> e a saída do processo concorrem); sem hospedeiro, como sempre.</summary>
    void AvisarFim()
    {
        if (Hospedeiro != null && Interlocked.Exchange(ref _fimAvisado, 1) != 0) return;
        Exited?.Invoke();
    }
}

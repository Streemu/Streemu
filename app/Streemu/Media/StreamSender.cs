using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Streemu.Net;
using Streemu.Util;

namespace Streemu.Media;

/// <summary>
/// Transmissão: ffmpeg captura (gfxcapture ou ddagrab, ver <see cref="Capture"/>) na resolução nativa, reduz se precisar,
/// codifica e serve SRT em modo listener numa porta local. O <see cref="LocalRelay"/> leva os pacotes
/// pelo túnel até o player do amigo. Cada vez que um espectador sai, o ffmpeg é reiniciado.
///
/// Redução de resolução: a captura do Windows não reduz (o width/height dela CORTA a imagem), e nesta
/// versão do ffmpeg não dá para reduzir as texturas dela na GPU da NVIDIA. Então:
///   - resolução nativa: quadros ficam na GPU até o encoder (sem cópia);
///   - resolução menor: AMD tenta vpp_amf (na GPU); senão, copia para a CPU e reduz lá (~1 núcleo).
/// </summary>
public sealed class StreamSender : IDisposable
{
    public sealed record Settings(CaptureSource Source, Preset Preset, AudioMode Audio, EncoderChoice Encoder, int LatencyMs);

    public enum Path { Gpu, AmfMap, AmfVpp, Cpu }

    public sealed record Pipeline(string Encoder, Path Path)
    {
        public override string ToString() => $"{Encoder} ({Path switch
        {
            Path.Gpu => "quadros na GPU",
            Path.AmfMap => "quadros na GPU, mapeados para o AMF",
            Path.AmfVpp => "redução na GPU AMD",
            _ => "quadros copiados para a CPU"
        }})";
    }

    /// <summary>
    /// Um espectador: o relay local que leva os pacotes pelo túnel dele e o ffmpeg de envio SRT (só cópia, barato).
    /// Cada amigo que clica em Assistir pela sala ganha o seu.
    /// </summary>
    sealed class Output
    {
        public required string Key, Name;
        public required LocalRelay Relay;
        public required Func<string> Passphrase;
        public Process? Srt;
        public TsPipe? Pipe;
        public volatile bool Removed;
        public bool ThreadRunning;
        public long LastPacketTicks;
        public long TimestampJumps, NonMonotonic, CorruptPackets;
        public System.Text.Json.Nodes.JsonObject? LastPipeSync;
    }

    readonly PipelineMemory? _memory;
    readonly object _outGate = new();
    readonly Dictionary<string, Output> _outputs = new();
    volatile bool _running;
    Process? _ffmpeg;   // captura + encoder, solta mpegts no stdout
    TsSplitter? _splitter;
    ThumbnailFeeder? _thumbs;   // miniatura para o painel "Ao vivo agora" (spec 006); só liga enquanto alguém pede
    long _droppedByRemovedPipes;
    AudioPump? _audio;
    System.Text.Json.Nodes.JsonObject? _lastAudioSync, _lastTsSync;
    readonly Stopwatch _mediaClock = new();
    int _mediaEpoch;
    LiveSyncGuard _syncGuard = new();
    long _syncCheckedAt;
    /// <summary>O som do Streemu (player dos amigos) está fora da captura de áudio desta live (MainForm.AvisoSom.cs usa para avisar só quando vaza).</summary>
    public bool AppAudioRemoved => _audio?.RemovesAppAudio == true;
    /// <summary>
    /// Uma troca de qualidade/janela em fila. <paramref name="Interna"/>: pedida pelo app (FPS que segue a captura e quem assiste), não pela pessoa; o sinal viaja no próprio pedido para nunca valer para o pedido de outro.
    /// <paramref name="Motivo"/>, <paramref name="Mediana"/> e <paramref name="HzEspectador"/> (só na interna) vão para o <see cref="FpsAjustado"/> que <see cref="ApplyReconfigure"/> emite SE o FPS mudou de fato.
    /// </summary>
    sealed record PedidoDeTroca(Settings S, bool Interna, string? Motivo = null, int? Mediana = null, int? HzEspectador = null);
    /// <summary>O degrau decidido pela regra da captura e a mediana de quadros novos que o motivou, publicados juntos (um objeto imutável) para a thread do sensor e a do laço nunca lerem pela metade.</summary>
    sealed record TetoDaCapturaDecidido(int Fps, int Mediana);
    volatile PedidoDeTroca? _reconfigure;
    long _lowCaptureSeconds;
    bool _lowCaptureWarned;
    FrameStats? _session;
    FrameSensor? _sensor;      // conta quadros NOVOS quando a captura repete quadros (ddagrab); ver FrameSensor
    long _lastEncoded;
    double? _lastMbps;
    readonly object _observeGate = new();

    // vigia da captura (ver Watchdog)
    volatile string? _restartPending;
    bool? _preferDda;                 // null = padrão de Capture.For; true/false = o diagnóstico trocou o método
    int _stuckSeconds, _lowSeconds, _healthySeconds, _restarts, _lastUnique = -1;
    // batida de 1 s (ver Heartbeat): quando chegou o último segundo medido, quantos seguidos foram de sensor mudo, e quando o ffmpeg principal falou
    DateTime _lastSecondAt, _lastEncodedAt;
    int _silentStreak;
    // segundos seguidos com o contador e o stderr calados mas os pacotes saindo (leitura atrasada, ver LeituraAtrasada)
    int _leituraAtrasada;
    // quando (ticks de DateTime; 0 = nunca) houve o último segundo sem leitura do contador (mudo ou sem medida): o diagnóstico espera por ele antes de reabrir (Interlocked: o laço escreve, a sonda lê)
    long _semLeituraEm;
    // quando (Environment.TickCount64; 0 = nunca) veio a última sonda de taxa impossível: a seguinte só vale como vier se for logo depois (ver DescartaSonda)
    long _sondaImpossivelEm;
    // sobe no começo de cada reabertura ou troca (a _geracaoCaptura só sobe no StartCapture, segundos depois): o diagnóstico em andamento desiste (ver MesmaCaptura)
    int _trocasIniciadas;
    // quando (ticks de DateTime; 0 = nunca) o contador foi reaberto com a mesma captura no ar: ele é outra sessão e pode medir 60/s com a captura da live travada (ver ContadorServeDeProva)
    long _contadorReabertoEm;
    // quando o contador falou pela última vez: segundo que chega colado ao anterior, ou depois de um buraco, não entra no _outRing (sob o _observeGate)
    DateTime _ultimaDoContador;
    // últimos 8 s (quadros novos, quadros saindo) desta captura e quando o vigia reabriu por "encoder aos trancos" (ver EncoderStutters)
    readonly Queue<(int New, int Out)> _outRing = new();
    DateTime _stutterRestartAt = DateTime.MinValue;
    // os últimos segundos medidos (hora, quadros novos, se veio do contador e não de um silêncio): o diagnóstico olha a mediana do que a live recebeu durante a sonda, não um segundo só
    readonly Queue<(DateTime At, int Unique, bool DoContador)> _recent = new();
    volatile bool _diagnosing;
    DateTime _captureStartedAt, _nextDiagnosisAt;
    TimeSpan _backoff = TimeSpan.FromSeconds(10);
    // nesta live o diagnóstico já viu a captura TRAVAR (a nova pegava, a da live não): a próxima queda reabre sem a sonda (ver CanFastReopen)
    bool _staleConfirmed;
    readonly ReaberturaInutil _inutil = new();
    // o relógio do áudio perdeu tempo com esta captura e só reabrir realinha (ver ConferirRelogioDoAudio); o pedido espera aqui quando não dá para reabrir na hora
    readonly RealinhamentoDaCaptura _realinhamento = new();
    readonly PedidoDeRealinhamento _pedido = new(); // o pedido do relógio perdido, guardado até a espera acabar; a thread da medida só entrega segundos bons
    // travou_aqui dos espectadores (spec 049, fase B): a sala entrega pela thread da tela, mas os números do host (o detector, sob o _observeGate) e a espera de 30/60 s são lidos
    // na thread do laço. Por isso o MainForm só enfileira e o laço decide (ConferirRelogioDoAudio) e devolve a resposta pelo evento ConsertoRespondido: nada de lock novo na espera
    readonly System.Collections.Concurrent.ConcurrentQueue<(string Espectador, string Sessao)> _pedidosDeConserto = new();
    readonly PedidosDosEspectadores _decisaoDosPedidos = new();
    // o mesmo fato, só para dar o motivo certo aos trancos: quando (TickCount64, ms; 0 = não) o relógio foi dado como perdido, e vale por SegundosDoRelogioPerdido
    // ou até a captura reabrir, mesmo com o pedido descartado. Não segura mais nada (a imagem pode estar boa); trancos muito depois não são mais do engasgo
    long _relogioPerdeuEm;
    internal const int SegundosDoRelogioPerdido = 60;
    internal static bool RelogioPerdeuRecente(long perdeuEmMs, long agoraMs) => perdeuEmMs != 0 && agoraMs - perdeuEmMs <= SegundosDoRelogioPerdido * 1000L;
    // a imagem presa vista pela medida (rede de segurança): o detector anda com o _observeGate e publica aqui a série que o disparou; nulo = não está presa agora
    readonly DetectorDeVideoPreso _detectorPreso = new();
    readonly DeltaDeQuadros _deltaQuadros = new();
    volatile string? _imagemPresa;
    DateTime _fastReopenAt = DateTime.MinValue;
    readonly List<string> _diagnoses = new();
    // telemetria do caminho de mídia (Telemetria/CaminhoMidia.cs): só observa; nada daqui muda a escolha, a prioridade ou a recuperação
    readonly Telemetria.CaminhoMidia.Tentativas _midia = new(Telemetria.CaminhoMidia.Host);
    bool _lembrado;
    // a última linha do ffmpeg principal que não é de progresso: quando ele sai sozinho, é ela que diz em que etapa caiu (só o código sai do PC)
    volatile string? _ultimoErro;
    // o ffmpeg principal desta captura escreveu 887a0026 (DXGI_ERROR_ACCESS_LOST): o Windows tirou a tela do ddagrab. A última linha (_ultimoErro) não basta:
    // depois dela o ffmpeg ainda escreve a falha do filtro. Volta a falso a cada abertura da captura.
    volatile bool _acessoPerdido;
    // quedas do ddagrab do monitor por 887a0026: na 3ª em 120 s a live passa para o gfxcapture; se ele render quase nada e o ddagrab muito mais,
    // volta ao ddagrab (LIV-151, 2026-11-24). A regra vale para um monitor só.
    readonly TrocaPorAcessoPerdido _acesso = new();
    // número da abertura do ffmpeg principal: o stderr de um processo antigo que chega depois de o novo abrir é ignorado (ver ParseStats)
    int _geracaoCaptura;
    /// <summary>Teste: finge que a captura travou N s depois de abrir (-1 = nunca). Padrão: STREEMU_TEST_STUCK_AFTER.</summary>
    internal int TestStuckAfter { get; set; } = int.TryParse(Environment.GetEnvironmentVariable("STREEMU_TEST_STUCK_AFTER"), out var t) ? t : -1;
    /// <summary>Teste (--capture-test h): fecha o ffmpeg do sensor N s depois de a captura abrir, uma vez, para conferir a batida de 1 s e a reabertura do sensor.</summary>
    internal int TestKillSensorAfter { get; set; } = -1;
    bool _testSensorKilled;
    /// <summary>Teste: quantas vezes fingir o travamento (cada reabertura conta uma). Padrão 1; STREEMU_TEST_STUCK_TIMES=2 exercita a reabertura direta.</summary>
    internal int TestStuckTimes { get; set; } = int.TryParse(Environment.GetEnvironmentVariable("STREEMU_TEST_STUCK_TIMES"), out var n) && n > 0 ? n : 1;
    int _testStuckCount;
    bool _testStuckDone => _testStuckCount >= TestStuckTimes;

    public Settings? Current { get; private set; }
    int _fpsRequested;          // o FPS que o usuário escolheu; o efetivo (Current.Preset.Fps) pode ser menor, limitado pela taxa do monitor
    int? _monitorHz;            // taxa do monitor da fonte quando a live (re)começou; nulo = não deu para ler
    // FPS que segue a captura e quem assiste (Media/FpsDaLive.cs). _teto: degrau além do qual a captura não acompanhou nesta live (nulo = sem teto; só desce, e a escolha
    // da pessoa o zera; gravado pelo sensor, lido pelo laço: sempre por Volatile, uma leitura por avaliação); _hzEspectadoresBruto: menor taxa de monitor dos espectadores que disseram a deles (0 = ninguém)
    TetoDaCapturaDecidido? _teto, _tetoTratado;   // _tetoTratado: o último teto que já virou pedido de troca (só o laço); o teto novo tem motivo "captura"
    volatile int _hzEspectadoresBruto;
    volatile bool _fpsSegueCaptura = true;
    int _alvoTentado;
    volatile int _fpsDaCaptura;            // 0 = a captura abre no FPS da live; >0 = a descida do app manteve o ddagrab nesse framerate e só a saída caiu (FpsDaLive.FpsDaCaptura, LIV-418)
    string? _motivoFps;          // só o laço (AvaliarFps) escreve: "espectador", "espectador_saiu", "opcao_desligada"; o da captura vem do teto novo
    readonly SeguidorDaCaptura _seguidor = new();
    readonly LimiteDoEspectador _limiteEsp = new();
    Preset? _requestedPreset;   // o preset escolhido pelo usuário, antes de FitBitrateToOutput reduzir o bitrate
    public Pipeline? Chosen { get; private set; }
    public CaptureSpec? CaptureUsed { get; private set; }
    public (int W, int H) SourceSize { get; private set; }
    public (int W, int H) OutSize { get; private set; }
    public string AudioDescription { get; private set; } = "sem áudio";
    /// <summary>Aviso para quem transmite quando o monitor está em HDR (nulo se não está).</summary>
    public string? HdrWarning { get; private set; }
    public string LastStats { get; private set; } = "";
    public bool Running => _running;

    /// <summary>
    /// Um <c>travou_aqui</c> chegou pela sala (spec 049, fase B): só enfileira, sem decidir; o laço da transmissão decide e responde pelo <see cref="ConsertoRespondido"/>. Fora do ar é ignorado
    /// sem resposta. A fila tem teto (um app modificado não a enche).
    /// </summary>
    public void PedidoDeConserto(string espectador, string sessao)
    {
        if (!_running || _pedidosDeConserto.Count >= 64) return;
        _pedidosDeConserto.Enqueue((espectador, sessao));
        _loopWake.Set();
    }

    /// <summary>A resposta do host a um <c>travou_aqui</c> aceito: espectador, sessão e a ação (<see cref="PedidosDosEspectadores.Codigo(AcaoDoHost)"/>). Chamada na thread do laço: quem assina só manda a mensagem.</summary>
    public event Action<string, string, AcaoDoHost>? ConsertoRespondido;
    /// <summary>Dados locais, sem rede/disco e sem nomes de pessoas; cada envio tem sua própria fila.</summary>
    public System.Text.Json.Nodes.JsonObject SyncSnapshot() => new()
    {
        ["estado"] = !_running ? "parado" : _paused || _wantPause ? "pausa_de_privacidade" : "captura",
        ["audio"] = _audio?.SyncSnapshot() ?? _lastAudioSync?.DeepClone(),
        ["pacotes"] = _splitter?.SyncSnapshot() ?? _lastTsSync?.DeepClone(),
        ["protecao_origem"] = _syncGuard.Snapshot(),
        ["envios"] = new System.Text.Json.Nodes.JsonArray(Outputs().Select(o => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
        {
            ["ligacao"] = o.Key, ["fila"] = o.Pipe?.SyncSnapshot() ?? o.LastPipeSync?.DeepClone(), ["saltos_de_tempo"] = Interlocked.Read(ref o.TimestampJumps),
            ["tempos_nao_monotonicos"] = Interlocked.Read(ref o.NonMonotonic), ["pacotes_corrompidos_entrada"] = Interlocked.Read(ref o.CorruptPackets),
        }).ToArray()),
    };
    public bool ViewerActive => _running && Outputs().Any(o => Stopwatch.GetElapsedTime(Interlocked.Read(ref o.LastPacketTicks)).TotalSeconds < 2);
    public event Action<string>? Status;
    public event Action? Stopped;
    /// <summary>A troca de qualidade/janela durante a transmissão terminou (com sucesso ou não); a tela atualiza o que mostra.</summary>
    /// <summary>O argumento diz se a troca foi do app (FPS automático) e não da pessoa: a tela não deve tratar essa como "a minha troca terminou" nem mudar a escolha de qualidade dela.</summary>
    public event Action<bool>? Reconfigured;

    /// <summary>O FPS escolhido pelo usuário (a tela mostra este), mesmo que a live saia com menos por causa do monitor.</summary>
    public int RequestedFps => _fpsRequested > 0 ? _fpsRequested : Current?.Preset.Fps ?? 0;

    /// <summary>Taxa de atualização (Hz) do monitor da fonte, ou nulo.</summary>
    public int? MonitorHz => _monitorHz;

    /// <summary>
    /// Ponto único do limite pela taxa do monitor: pedir 120 quadros a um monitor de 60 Hz só gasta encoder e banda, a captura nunca tem quadros novos
    /// para isso. Usa o maior FPS do seletor que cabe (mínimo 30) e registra pedido e efetivo no log. Sem a taxa, não limita. Chamado ao começar e a cada troca.
    /// </summary>
    Settings LimitFpsToMonitor(Settings s, bool interna = false)
    {
        // a escolha da pessoa (começar ou trocar a qualidade) vale como pedido novo e zera o teto da captura; a troca do app (<paramref name="interna"/>) mantém os dois
        if (!interna) { _fpsRequested = s.Preset.Fps; _fpsDaCaptura = 0; _alvoTentado = 0; _motivoFps = null; lock (_observeGate) { Volatile.Write(ref _teto, null); _seguidor.Reiniciar(); } } // teto zerado sob o gate do sensor (SeguirACaptura): ele não republica um teto velho por cima da escolha
        var mon = s.Source.IsWindow ? Display.MonitorOf(s.Source.Handle) : s.Source.Handle;
        _monitorHz = Display.RefreshHz(mon);
        int? teto = Volatile.Read(ref _teto)?.Fps;
        int effective = FpsDaLive.Efetivo(_fpsRequested, _monitorHz, teto, _limiteEsp.Vigente);
        var porque = new List<string>();
        int f0 = Preset.FpsForRefresh(_fpsRequested, _monitorHz), f1 = Math.Min(f0, teto ?? f0);
        if (f0 < _fpsRequested) porque.Add("pela taxa do monitor");
        if (f1 < f0) porque.Add("porque a captura não acompanha");
        if (effective < f1) porque.Add($"pelo monitor de {_limiteEsp.Vigente} Hz de quem assiste");
        Log.Info($"FPS: pedido {_fpsRequested}, monitor {(_monitorHz is { } hz ? hz + " Hz" : "taxa desconhecida")}, efetivo {effective}" + (effective != _fpsRequested ? $" (limitado {string.Join(" e ", porque)})." : "."));
        return effective == s.Preset.Fps ? s : s with { Preset = s.Preset.WithFps(effective) };
    }

    /// <summary>A live em andamento muda o FPS sozinha por causa da captura ou de quem assiste: antes, depois, o porquê e o que o motivou (a interface leva à telemetria).</summary>
    public sealed record FpsAjustado(int Antes, int Depois, string Motivo, int? QuadrosNovosMediana, int? HzEspectador);
    public event Action<FpsAjustado>? FpsMudouSozinho;

    /// <summary>
    /// "Baixar o FPS sozinho quando o PC não acompanha" (Transmitir > Avançados). Ligado por padrão. Desligado, a captura nunca muda o FPS (só o aviso do log e a oferta de 30 FPS);
    /// um teto já aplicado nesta live sai e o FPS volta ao pedido (a pessoa disse que não quer o ajuste). O limite pela taxa de quem assiste não depende disto.
    /// </summary>
    public bool FpsSegueCaptura
    {
        get => _fpsSegueCaptura;
        set
        {
            if (_fpsSegueCaptura == value) return;
            _fpsSegueCaptura = value;
            lock (_observeGate) _seguidor.Reiniciar(); // religar não herda os segundos de antes de desligar
        }
    }

    /// <summary>Menor taxa de monitor (Hz) entre os espectadores que informaram a deles; nulo = nenhum informou (app antigo ou ninguém assistindo). Vale depois de alguns segundos estáveis.</summary>
    public void DefinirTaxaDosEspectadores(int? hz) => _hzEspectadoresBruto = hz is int h ? h : 0;

    /// <summary>Teto de FPS aplicado pela captura nesta live (nulo = sem teto) e limite vigente de quem assiste (nulo = nenhum): para o diagnóstico e a telemetria.</summary>
    public int? TetoDaCaptura => Volatile.Read(ref _teto)?.Fps;
    /// <summary>Mediana de quadros novos/s da janela da regra da captura (0 sem medida): o teste confere que a mudança de FPS esvazia a janela.</summary>
    public int MedianaDaJanela { get { lock (_observeGate) return _seguidor.Mediana; } }

    /// <summary>
    /// O FPS efetivo da live mudou (troca da pessoa, da captura ou de quem assiste): a janela da regra da captura não pode misturar amostras do FPS anterior (o limiar de 80% e
    /// a saída "ruim" são relativos ao FPS), então recomeça. Sem mudança, não faz nada.
    /// </summary>
    public void FpsEfetivoMudou(int antes, int depois)
    {
        if (antes == depois) return;
        lock (_observeGate) _seguidor.Reiniciar();
    }

    /// <summary>
    /// O evento do FPS que o app trocou sozinho, ou nulo se o FPS não mudou de fato (a troca falhou e a live ficou como estava) ou não houve motivo (troca da pessoa).
    /// Só quem sabe o FPS de depois da troca (<see cref="ApplyReconfigure"/>) o monta: avisar "a live desceu" antes disso mentia quando a troca não saía.
    /// </summary>
    public static FpsAjustado? AjusteDoApp(int antes, int depois, string? motivo, int? mediana, int? hzEspectador) =>
        motivo == null || antes == depois ? null : new FpsAjustado(antes, depois, motivo, mediana, hzEspectador);
    public int? LimiteDosEspectadores => _limiteEsp.Vigente;

    /// <summary>
    /// Confere, a cada 250 ms, se o FPS que a live deveria ter (<see cref="FpsDaLive.Efetivo"/>) é o que ela tem, e se não for pede a troca pelo MESMO caminho da troca de qualidade
    /// (<see cref="ApplyReconfigure"/>: só a captura reabre, os envios e os players ficam, quem assiste vê ~2 a 5 s parado, como numa reabertura do vigia). Nunca com outra troca em fila,
    /// em pausa ou com o vigia reabrindo; uma troca que falhou não é repetida até o alvo mudar.
    /// </summary>
    void AvaliarFps()
    {
        if (Current is not { } cur || _paused || _wantPause || _reconfigure != null || _restartPending != null || _diagnosing) return;
        double agora = Environment.TickCount64 / 1000.0;
        int bruto = _hzEspectadoresBruto;
        bool limiteMudou = _limiteEsp.Atualizar(agora, bruto == 0 ? null : bruto);
        var teto = Volatile.Read(ref _teto); // uma leitura por avaliação: teto e mediana vêm do mesmo objeto
        if (!_fpsSegueCaptura && teto != null) { Interlocked.CompareExchange(ref _teto, null, teto); teto = null; _motivoFps = "opcao_desligada"; }
        int alvo = FpsDaLive.Efetivo(_fpsRequested, _monitorHz, teto?.Fps, _limiteEsp.Vigente);
        if (limiteMudou && alvo != cur.Preset.Fps) _motivoFps ??= alvo < cur.Preset.Fps ? "espectador" : "espectador_saiu"; // guardado: se a troca ficar para depois, o motivo não se perde
        if (alvo == cur.Preset.Fps) { _alvoTentado = 0; _motivoFps = null; _tetoTratado = teto ?? _tetoTratado; return; } // teto já refletido no FPS atual: não é decisão nova, não rotula uma troca futura de "captura" // nada a trocar: o que sobrou da troca anterior (alvo que falhou, motivo) não vale para a próxima
        if (alvo == _alvoTentado) return; // já tentou e não deu: só tenta de novo quando o alvo mudar
        // só entra se nada está em fila: uma troca da pessoa que chegou agora sempre vale (Reconfigure sobrescreve), e esta fica para a próxima conferência
#pragma warning disable CS0420 // CompareExchange sobre campo volátil: é o que se quer
        // teto que ainda não virou pedido = decisão nova da regra da captura (o motivo vem do próprio teto, não de um campo escrito pelo sensor); o evento sai no fim da troca
        bool porCaptura = teto != null && !ReferenceEquals(teto, _tetoTratado) && alvo < cur.Preset.Fps
            && alvo < FpsDaLive.Efetivo(_fpsRequested, _monitorHz, null, _limiteEsp.Vigente); // o teto é o que de fato baixa o alvo (não só o monitor de quem assiste)
        string motivo = porCaptura ? "captura" : _motivoFps ?? "outro";
        int? mediana = porCaptura ? teto!.Mediana : null;
        if (Interlocked.CompareExchange(ref _reconfigure, new PedidoDeTroca(cur with { Preset = cur.Preset.WithFps(alvo) }, true, motivo, mediana, _limiteEsp.Vigente), null) != null) return;
#pragma warning restore CS0420
        _motivoFps = null;
        if (teto != null) _tetoTratado = teto; // entrou nesta troca (como motivo ou não): não rotula a próxima
        Log.Info(motivo switch
        {
            "captura" => $"[qualidade] a captura entrega só ~{mediana} quadros novos/s com a live em {cur.Preset.Fps} FPS e o encoder não acompanha: baixando para {alvo} FPS (a captura reabre; quem assiste vê ~2 a 5 s parado). Para desligar: Transmitir > Avançados.",
            "opcao_desligada" => $"[qualidade] ajuste automático do FPS desligado: a live volta a {alvo} FPS.",
            "espectador" => $"[qualidade] o monitor de quem assiste tem {_limiteEsp.Vigente} Hz: baixando a live de {cur.Preset.Fps} para {alvo} FPS (mais quadros que isso ele não mostra).",
            "espectador_saiu" => $"[qualidade] ninguém limita mais o FPS pela taxa de quem assiste: a live volta de {cur.Preset.Fps} para {alvo} FPS.",
            _ => $"[qualidade] FPS da live: {cur.Preset.Fps} → {alvo}.",
        });
        _alvoTentado = alvo;
    }
    /// <summary>
    /// Um segundo medido (quadros novos da captura, quadros que o encoder soltou). A telemetria guarda a série com a hora:
    /// o resumo do fim da live (mín/mediana/máx) não dizia QUANDO a captura caiu (live num PC do grupo no Hookshot, 10/11).
    /// Chamado na thread da captura: quem ouve só anota, não pode demorar. O terceiro valor diz de onde veio o segundo: "sensor", "mudo" (o contador
    /// não falou por mais de 1,5 s e o segundo vale 0 quadros novos), "sem_medida" (o contador fechou, ou a leitura das linhas do ffmpeg atrasou com os pacotes
    /// ainda saindo, ver <see cref="LeituraAtrasada"/>; quadros novos = -1) ou "pausa" (jogo fora da frente).
    /// </summary>
    public event Action<long, long, string>? SecondMeasured;
    /// <summary>
    /// Quantos dos quadros que o encoder soltou no último segundo medido eram repetidos (<c>dup=</c>); nulo = ainda não há de onde contar. Para ler dentro do
    /// <see cref="SecondMeasured"/>, e só em "sensor" e "mudo": em "pausa" e "sem_medida" o valor é o de um segundo anterior.
    /// </summary>
    public int? RepetidosNoSegundo { get; private set; }
    /// <summary>O jogo escolhido está com o foco agora (sempre true para tela inteira). Atualizado a cada 40 ms com a transmissão rodando.</summary>
    public bool GameInFront { get; private set; } = true;
    /// <summary>Trava de foco: true = o jogo saiu da frente e a imagem está parada para quem assiste.</summary>
    public event Action<bool>? FocusHeld;
    /// <summary>
    /// A pausa de agora é porque a janela transmitida sumiu (minimizou ou foi para a bandeja) com a captura pela janela, e não porque o jogo saiu da frente.
    /// Definida ANTES do <see cref="FocusHeld"/>, para a barra de status dizer o motivo certo na hora.
    /// </summary>
    public bool HeldByHiddenWindow { get; private set; }

    /// <summary>Saiu uma miniatura nova da transmissão (JPEG 192x108, thread de fundo). Só acontece enquanto alguém pede (<see cref="WantThumbnail"/>).</summary>
    public event Action<byte[]>? ThumbnailReady;
    /// <summary>A última miniatura gerada, ou nula.</summary>
    public byte[]? LatestThumbnail => _thumbs?.Latest;
    /// <summary>Alguém abriu o painel "Ao vivo agora": liga (ou mantém) a miniatura por mais 45 s. Sem transmissão rodando não faz nada.</summary>
    public void WantThumbnail() => _thumbs?.Want();

    public StreamSender(PipelineMemory? memory = null) => _memory = memory;

    Output[] Outputs() { lock (_outGate) return _outputs.Values.ToArray(); }

    /// <summary>
    /// Mais um espectador. Pode ser chamado com a transmissão parada (passa a valer quando ela começar) ou rodando
    /// (o envio dele abre na hora e começa no próximo quadro-chave, sem mexer em quem já está assistindo).
    /// </summary>
    public void AddOutput(string key, string name, LocalRelay relay, Func<string> passphrase)
    {
        var o = new Output { Key = key, Name = name, Relay = relay, Passphrase = passphrase };
        relay.PacketFromProcess += () => Interlocked.Exchange(ref o.LastPacketTicks, Stopwatch.GetTimestamp());
        lock (_outGate)
        {
            if (_outputs.TryGetValue(key, out var old)) { old.Removed = true; Tools.KillQuietly(old.Srt); }
            _outputs[key] = o;
        }
        if (_running) StartOutputThread(o);
    }

    public void RemoveOutput(string key)
    {
        Output? o;
        lock (_outGate) { if (!_outputs.Remove(key, out o)) return; }
        o.Removed = true;
        Tools.KillQuietly(o.Srt);
    }

    public int OutputCount { get { lock (_outGate) return _outputs.Count; } }

    /// <summary>
    /// Mais um ouvinte do vídeo JÁ codificado, para o usuário ver a própria live: o mesmo vídeo que sai para os amigos, repartido pelo
    /// <see cref="TsSplitter"/> (como cada espectador e a miniatura). Não abre conexão, não captura de novo e não codifica de novo: o único custo é
    /// quem lê (o player local) decodificar. Se o leitor travar o TsPipe descarta a fila, então a transmissão não sente. Nulo sem transmissão rodando.
    /// Uso: <c>var tap = sender.AttachPreview(ffplay.StandardInput.BaseStream); ... tap.Dispose();</c>
    /// </summary>
    public IDisposable? AttachPreview(Stream sink, Action? aoQuebrar = null)
    {
        var split = _splitter;
        if (split == null || !_running) return null;
        var pipe = new TsPipe(sink, startAtKey: true);
        if (aoQuebrar != null) pipe.Broken += aoQuebrar; // o espectador do navegador (spec 045, B7) precisa saber que a ponte caiu para liberar a vaga
        split.Add(pipe);
        return new PreviewTap(split, pipe);
    }

    sealed class PreviewTap(TsSplitter splitter, TsPipe pipe) : IDisposable
    {
        public void Dispose() { splitter.Remove(pipe); pipe.Dispose(); }
    }

    public async Task StartAsync(Settings s)
    {
        if (_running) return;
        _acesso.Reiniciar(); // live nova: o ddagrab volta a ser o padrão do monitor
        // fora da janela e antes de qualquer coisa: o ffmpeg tem que ser o conferido (SHA-256), e a conferência pode ainda estar rodando (BinarioIndisponivelException diz o que fazer)
        await Task.Run(() => Binarios.Exigir(Binario.Ffmpeg));
        if (!s.Source.StillExists()) throw new InvalidOperationException("a janela escolhida não existe mais; atualize a lista");
        _appRestoredWindow = false;
        if (s.Source.IsMinimized)
        {
            Log.Info($"[captura] a janela escolhida está minimizada: restaurando ({s.Source.ParaLog})");
            if (!await Task.Run(s.Source.RestoreIfMinimized))
                throw new InvalidOperationException($"não consegui restaurar a janela minimizada ({s.Source.ParaLog}); abra o jogo na frente e tente de novo");
            _appRestoredWindow = true;
        }
        // a janela pode minimizar de novo entre a restauração e a captura (o Discord faz isso): sem ela visível o tamanho da captura sairia errado
        await ExigirJanelaVisivelAsync(s);
        _limiteEsp.Zerar(); _hzEspectadoresBruto = 0; _alvoTentado = 0; _motivoFps = null; // live nova: ninguém limita até alguém dizer a taxa do monitor
        s = LimitFpsToMonitor(s);
        var (cap, rememberedWindow) = await Task.Run(() => InitialCapture(s));
        CaptureUsed = cap;
        SourceSize = (cap.Width, cap.Height);
        OutSize = s.Preset.OutputSize(cap.Width, cap.Height);
        _requestedPreset = s.Preset;
        s = FitBitrateToOutput(s);
        Current = s;
        Log.Info($"Captura: {cap}");
        if (cap.CapturesMonitor && s.Source.IsWindow)
            Log.Info($"Captura pelo monitor onde o jogo está ({cap.Name}), com trava de foco: se o jogo sair da frente (Alt+Tab), o amigo fica na última imagem do jogo.");
        var mon = s.Source.IsWindow ? Display.MonitorOf(s.Source.Handle) : s.Source.Handle;
        if (Display.OutputFor(mon) is { Hdr: true })
        {
            HdrWarning = "O HDR do Windows está ligado nesse monitor: a stream pode sair bem mais escura que a sua tela. Para transmitir, desligue em Configurações > Sistema > Tela > HDR.";
            Log.Info("[aviso] " + HdrWarning);
        }
        else HdrWarning = null;
        Status?.Invoke($"Testando o encoder para {OutSize.W}x{OutSize.H}@{s.Preset.Fps} (fonte {SourceSize.W}x{SourceSize.H})...");
        _midia.NovaLive();
        _midia.Preparar(Telemetria.GatilhoMidia.Inicio);
        await ExigirJanelaVisivelAsync(s); // de novo, logo antes do teste: ele leva alguns segundos e o encoder não recebe quadro de janela minimizada
        for (int tentativa = 1; ; tentativa++)
        {
            try { Chosen = await Task.Run(() => ChooseAndRemember(s, cap, fatal: true)); break; }
            // o teste falhou com a janela sumida: a falha é dela, não do encoder. Restaura e refaz uma vez; ChooseAndRemember só grava o
            // pipeline na memória depois de um teste que passou, então a falha não entra para a lista de encoders ruins
            catch (InvalidOperationException) when (WindowHidden(s))
            {
                if (tentativa >= 2) throw JanelaMinimizouAbrindo(s);
                Log.Info("[captura] o teste do encoder falhou com a janela minimizada; restaurando e testando de novo.");
                await ExigirJanelaVisivelAsync(s);
            }
        }
        Log.Info($"Pipeline escolhido: {Chosen}, fonte {SourceSize.W}x{SourceSize.H} -> saída {OutSize.W}x{OutSize.H}@{s.Preset.Fps}, {s.Preset.Kbps} kbps");
        _session = new FrameStats(s.Preset.Fps);
        _lowCaptureWarned = false;
        _preferDda = rememberedWindow ? false : null; _restarts = 0; _backoff = TimeSpan.FromSeconds(10); _nextDiagnosisAt = DateTime.MinValue;
        _staleConfirmed = false; _fastReopenAt = DateTime.MinValue; _inutil.Reiniciar(); _realinhamento.Reiniciar(); _pedido.Reiniciar();
        while (_pedidosDeConserto.TryDequeue(out _)) { } _decisaoDosPedidos.Reiniciar();
        _testStuckCount = 0;
        _reconfigure = null;
        _droppedByRemovedPipes = 0;
        lock (_diagnoses) _diagnoses.Clear();

        (_audio, AudioDescription) = await CreateAudioAsync(s);

        _liveOpenedAt = DateTime.Now;
        _running = true;
        new Thread(Loop) { IsBackground = true, Name = "sender-loop" }.Start();
    }

    /// <summary>O app restaurou a janela minimizada ao abrir esta live, e quando a live abriu. Base da segunda restauração (<see cref="JanelaMinimizada.RestauraDeNovo"/>).</summary>
    bool _appRestoredWindow;
    DateTime _liveOpenedAt = DateTime.MinValue;

    /// <summary>
    /// Janela sumida no começo da live (minimizou de novo depois de o app restaurar): restaura mais uma vez e, se continuar sumida, falha com o motivo.
    /// Não faz nada com monitor ou janela visível.
    /// </summary>
    async Task ExigirJanelaVisivelAsync(Settings s)
    {
        if (!WindowHidden(s)) return;
        Log.Info($"[captura] a janela escolhida sumiu de novo antes da live abrir: restaurando outra vez ({s.Source.ParaLog})");
        await Task.Run(s.Source.RestoreIfMinimized);
        _appRestoredWindow = true;
        if (WindowHidden(s)) throw JanelaMinimizouAbrindo(s);
    }

    static InvalidOperationException JanelaMinimizouAbrindo(Settings s) =>
        new($"a {s.Source.ParaLog} minimizou de novo enquanto a live abria; abra ela na frente e tente de novo, ou transmita o monitor");

    /// <summary>
    /// A captura do começo da live (e de uma troca de janela/qualidade). Jogo em tela cheia vai pelo monitor (ddagrab), a não ser que o vigia já tenha
    /// visto, com ESSE jogo, a captura do monitor quase não receber quadros e trocado para a da janela. Motivo (num PC do grupo, recomp do Ocarina of Time
    /// "Hookshot", 10/11): o ddagrab, até numa captura nova, recebia ~1 quadro/s com o jogo a ~51/s; a cada live (e a cada volta do Alt+Tab) o app
    /// abria pelo monitor de novo e quem assistia via ~24 s de slideshow até o vigia trocar. Devolve true quando abriu pela janela por causa da memória
    /// (ou pelo gfxcapture do monitor porque o ddagrab já perdeu o acesso várias vezes nesta live): quem chama passa a respeitar o método (<c>_preferDda = false</c>).
    /// </summary>
    (CaptureSpec Cap, bool RememberedWindow) InitialCapture(Settings s)
    {
        var src = s.Source;
        // troca de qualidade no mesmo monitor depois da troca por ACCESS_LOST: o monitor segue pelo gfxcapture (outro monitor ou uma janela não: a regra é de um monitor só)
        if (!src.IsWindow && _acesso.QuerGfxcapture(ChaveDaFonte(src, Display.DeviceNameOf(src.Handle))) && Environment.GetEnvironmentVariable("STREEMU_CAPTURE") == null)
        {
            Log.Info("[captura] o ddagrab já perdeu o acesso à tela várias vezes neste monitor; ele continua pelo gfxcapture.");
            return (Capture.Monitor(src.Handle, s.Preset.Fps, src.Label), true);
        }
        if (src.IsWindow && Environment.GetEnvironmentVariable("STREEMU_CAPTURE") == null && Capture.PreferDda(src)
            && RememberedWindowSince(_memory?.Recall(CaptureMemoryKey(src)), DateTime.Now) is DateTime since)
        {
            Log.Info($"Captura pela janela de {src.ProcessName}: em {since:dd/MM} a captura do monitor quase não recebia quadros desse jogo e o vigia trocou para a janela. " +
                     "Se a janela também ficar ruim, o vigia troca de novo.");
            return (Capture.Window(src, s.Preset.Fps), true);
        }
        return (Capture.For(src, s.Preset.Fps, _fpsDaCaptura), false);
    }

    static string CaptureMemoryKey(CaptureSource src) => "captura|" + src.ProcessName.ToLowerInvariant();

    /// <summary>A fonte onde a regra do <c>887a0026</c> vale: o monitor pelo nome do dispositivo (o identificador pode mudar), ou "janela".</summary>
    static string ChaveDaFonte(CaptureSource src, string? nomeDoMonitor) => TrocaPorAcessoPerdido.Chave(src.IsWindow, nomeDoMonitor);

    /// <summary>Quanto tempo vale a memória "esse jogo vai pela janela": driver e jogo mudam, e a captura do monitor costuma ser a melhor para jogo em tela cheia.</summary>
    internal static readonly TimeSpan CaptureMemoryLife = TimeSpan.FromDays(14);

    /// <summary>O valor guardado ("janela|2026-11-10") manda abrir pela janela? Devolve a data em que o vigia trocou, ou nulo (sem memória, "monitor" ou vencida).</summary>
    internal static DateTime? RememberedWindowSince(string? value, DateTime now)
    {
        if (value == null || !value.StartsWith("janela|", StringComparison.Ordinal)) return null;
        if (!DateTime.TryParseExact(value[7..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var since)) return null;
        return now - since <= CaptureMemoryLife ? since : null;
    }

    /// <summary>O vigia trocou o método de um jogo: lembra para a próxima live (e a volta do Alt+Tab) já abrir pelo método que funcionou.</summary>
    void RememberCaptureMethod(CaptureSource src, bool monitor)
    {
        if (!src.IsWindow || _memory == null) return;
        try { _memory.Remember(CaptureMemoryKey(src), monitor ? "monitor" : $"janela|{DateTime.Now:yyyy-MM-dd}"); }
        catch (Exception e) { Log.Info("[captura] não consegui guardar o método da captura: " + e.Message); }
    }

    Pipeline ChooseAndRemember(Settings s, CaptureSpec cap, bool fatal, Pipeline? emUso = null)
    {
        string memoryKey = MemoryKey(s, cap);
        // a chave da memória leva o FPS: sem lembrança neste FPS, a troca do app parte do encoder em uso (ver ApplyReconfigure)
        var remembered = ParsePipeline(_memory?.Recall(memoryKey)) ?? emUso;
        var (src, dst) = (SourceSize, OutSize);
        var p = ChoosePipeline(s.Encoder, s.Preset, cap, src, dst, remembered, (cand, linha, demorou) => FalhaNoTeste(s, cap, src, dst, cand, linha, demorou, fatal));
        _lembrado = remembered != null && p == remembered;
        _memory?.Remember(memoryKey, FormatPipeline(p));
        return p;
    }

    // ------------------------------------------------------------------ telemetria do caminho de mídia (só observa)

    static string CodigoDoCaminho(Path p) => p switch { Path.Gpu => "gpu", Path.AmfMap => "amf_map", Path.AmfVpp => "amf_vpp", _ => "cpu" };

    /// <summary>O caminho para a telemetria: só números e códigos aqui (thread do laço); a placa é resolvida na fila do CaminhoMidia.</summary>
    Func<System.Text.Json.Nodes.JsonObject?> CaminhoParaTelemetria(Settings s, CaptureSpec cap, Pipeline p, (int W, int H) src, (int W, int H) dst, bool lembrado)
    {
        var mon = cap.Dda ? IntPtr.Zero : s.Source.IsWindow ? Display.MonitorOf(s.Source.Handle) : s.Source.Handle;
        return Telemetria.CaminhoMidia.CaminhoDoEnvio(cap.Name, cap.Dda ? cap.Adapter : -1, mon, p.Encoder, CodigoDoCaminho(p.Path), src, dst,
            s.Preset.Fps, s.Preset.Kbps, s.Preset.Name, s.Encoder.ToString().ToLowerInvariant(), lembrado, _fpsRequested, _monitorHz);
    }

    /// <summary>Um candidato reprovou no teste de 3 quadros (ou nenhum passou: <paramref name="cand"/> nulo). Fatal só no começo da live, que não abre.</summary>
    void FalhaNoTeste(Settings s, CaptureSpec cap, (int W, int H) src, (int W, int H) dst, Pipeline? cand, string? linha, bool demorou, bool fatal)
    {
        if (!Telemetria.CaminhoMidia.Ligado || _midia.PreparadaOuAtual is not { } t) return;
        // janela minimizada não entrega quadro: a falha é dela, não do encoder, e não pode sujar a telemetria do caminho de mídia
        if (WindowHidden(s)) return;
        if (cand == null) { t.Falhou(Telemetria.EtapaMidia.Encoder, Telemetria.MotivoMidia.NenhumEncoder, fatal: fatal, teste: !fatal); return; }
        var (etapa, motivo) = Telemetria.CaminhoMidia.ClassificarFfmpeg(linha, demorou, Telemetria.EtapaMidia.Encoder, Telemetria.MotivoMidia.SaiuComErro);
        t.Falhou(etapa, motivo, teste: true, caminho: CaminhoParaTelemetria(s, cap, cand, src, dst, lembrado: false));
    }

    /// <summary>Medidas que já existem na hora da falha (nada novo é coletado): quadros do último segundo, reaberturas e pacotes descartados no envio.</summary>
    Func<System.Text.Json.Nodes.JsonObject?> MedidasDaFalha()
    {
        int novos = _lastUnique; long saindo = 0; int reaberturas = _restarts; long descartes = 0;
        try { saindo = EncodedNow(); descartes = Interlocked.Read(ref _droppedByRemovedPipes) + Outputs().Sum(x => x.Pipe?.DroppedPackets ?? 0); }
        catch { return () => null; } // sem as medidas, a falha sai mesmo assim
        return () => new System.Text.Json.Nodes.JsonObject
        {
            ["quadros_novos_s"] = novos, ["quadros_saindo_s"] = saindo, ["reaberturas"] = reaberturas, ["pacotes_descartados_envio"] = descartes,
        };
    }

    static async Task<(AudioPump?, string)> CreateAudioAsync(Settings s)
    {
        if (s.Audio == AudioMode.None) return (null, "sem áudio");
        try
        {
            AudioPump pump;
            if (s.Audio == AudioMode.OnlyApp && s.Source.IsWindow)
            {
                pump = await AudioPump.CreateAsync(s.Source.ProcessId, include: true, $"só o app {s.Source.ProcessName}");
            }
            else
            {
                if (s.Audio == AudioMode.OnlyApp) Log.Info("\"Só o app\" precisa de uma janela; com monitor, uso \"PC todo menos Discord\".");
                var discord = Sources.FindDiscordRoot();
                if (discord != null) pump = await AudioPump.CreateAsync(discord.Id, include: false, $"PC todo menos Discord (pid {discord.Id})");
                else pump = await AudioPump.CreateAsync(Environment.ProcessId, include: false, "PC todo (Discord não está aberto)");
            }
            return (pump, pump.Description);
        }
        catch (Exception e)
        {
            Log.Info("Não consegui capturar o áudio, sigo sem áudio: " + e.Message);
            return (null, "sem áudio (falhou: " + e.Message + ")");
        }
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        KillCapture();
        foreach (var o in Outputs()) Tools.KillQuietly(o.Srt);
        _lastAudioSync = _audio?.SyncSnapshot() ?? _lastAudioSync;
        _audio?.Dispose();
        _audio = null;
        _midia.Encerrar();
        Log.Info("Transmissão parada." + (_session is { Intervals: > 0 } ? " Resumo: " + _session.OneLine() + (_restarts > 0 ? $", captura reaberta {_restarts} vez(es)" : "") + "." : ""));
    }

    /// <summary>Resumo da sessão de transmissão para o relatório (quadros novos/s, rajadas, duplicados, reinícios).</summary>
    public System.Text.Json.Nodes.JsonObject? SessionSummary()
    {
        var o = _session?.Summary();
        if (o == null) return null;
        o["reinicios_da_captura"] = _restarts;
        o["fps_pedido"] = RequestedFps; o["fps_efetivo"] = Current?.Preset.Fps; o["monitor_hz"] = _monitorHz; o["beta"] = Preset.IsBeta(RequestedFps);
        o["fps_teto_captura"] = TetoDaCaptura; o["limite_espectador_hz"] = _limiteEsp.Vigente; // Media/FpsDaLive.cs: o que baixou o FPS efetivo além do monitor do host
        lock (_diagnoses) o["diagnosticos"] = new System.Text.Json.Nodes.JsonArray(_diagnoses.Select(d => (System.Text.Json.Nodes.JsonNode)d!).ToArray());
        o["pacotes_descartados_para_nao_atrasar"] = Interlocked.Read(ref _droppedByRemovedPipes) + Outputs().Sum(x => x.Pipe?.DroppedPackets ?? 0);
        o["espectadores"] = OutputCount;
        if (_splitter is { } sp) o["audio_menos_video_ms"] = $"agora {sp.AvOffsetMs?.ToString() ?? "-"}, pior {sp.MaxAvOffsetMs}";
        double heldNow = _focusHeldSince == DateTime.MinValue ? 0 : (DateTime.Now - _focusHeldSince).TotalSeconds;
        o["imagem_segurada_por_foco"] = _focusHolds == 0 ? "nunca"
            : $"{_focusHolds} vez(es), {Math.Round(_focusHeldSeconds + heldNow)} s no total" + (heldNow > 0 ? " (segurada agora)" : "");
        return o;
    }

    /// <summary>Pede para reabrir a captura (o envio SRT e o player do amigo continuam).</summary>
    public void RequestRestart(string reason) => _restartPending = reason;

    /// <summary>
    /// Troca qualidade, FPS ou janela sem parar a transmissão: só a captura é reaberta (como no vigia), então quem
    /// assiste vê alguns segundos parado e o player não fecha. Termina com <see cref="Reconfigured"/>.
    /// </summary>
    public void Reconfigure(Settings s)
    {
        if (!_running) return;
        _reconfigure = new PedidoDeTroca(s, false); // a escolha da pessoa sempre vale, mesmo sobre uma troca do app em fila; vale como pedido novo (ver LimitFpsToMonitor)
    }

    /// <summary>O amigo avisou que fechou o player: refaz o envio já, para ele poder abrir de novo sem esperar o SRT.</summary>
    public void ViewerLeft(string key)
    {
        if (!_running) return;
        Output? o;
        lock (_outGate) _outputs.TryGetValue(key, out o);
        Tools.KillQuietly(o?.Srt);
    }

    // ------------------------------------------------------------------ trava de foco (só o jogo aparece)

    int _focusHolds;
    double _focusHeldSeconds;
    DateTime _focusHeldSince = DateTime.MinValue;
    volatile bool _wantPause;   // o jogo está fora da frente (decidido pelo FocusLoop)
    bool _paused;               // o processo no ar é o da tela "Transmissão pausada" (só o Loop mexe)
    readonly AutoResetEvent _loopWake = new(false);
    /// <summary>Texto da tela de pausa (ex.: "Ana saiu do jogo por um instante").</summary>
    public string PauseCaption { get; set; } = "Volta já.";
    /// <summary>
    /// Cores da tela de pausa, pedidas a cada pausa (na thread do Loop, no momento em que o PNG é gerado): quem troca o tema durante a live vê a
    /// cor nova na próxima pausa. Quem cria o sender na janela liga isto ao tema; o envio não depende da interface.
    /// Sem ninguém ligar (teste de captura, testes): <see cref="PauseColors.Padrao"/>.
    /// </summary>
    public Func<PauseColors>? PauseColorsSource { get; set; }
    bool _pauseColorsFalhou;

    /// <summary>Cores da pausa; se quem ligou o <see cref="PauseColorsSource"/> lançar, usa o padrão para a exceção não derrubar o Loop da live (registra uma vez).</summary>
    PauseColors CurrentPauseColors()
    {
        try { return PauseColorsSource?.Invoke() ?? PauseColors.Padrao; }
        catch (Exception e)
        {
            if (!_pauseColorsFalhou) { _pauseColorsFalhou = true; Log.Info("[pausa] não consegui ler as cores do tema, uso as cores padrão: " + e.Message); }
            return PauseColors.Padrao;
        }
    }
    /// <summary>
    /// A janela transmitida ficou minimizada por mais de <see cref="JanelaMinimizada.AvisoDepois"/>: o texto diz o que fazer (uma vez por sumiço).
    /// Chamado na thread do foco.
    /// </summary>
    public event Action<string>? WindowHiddenWarning;

    /// <summary>
    /// A janela escolhida sumiu agora (minimizada, na bandeja ou com área absurda)? Falso para tela inteira. A captura de janela não recebe quadro
    /// nesse estado, então a live pausa em vez de testar encoder (ver <see cref="JanelaMinimizada"/>).
    /// </summary>
    static bool WindowHidden(Settings? s)
    {
        if (s is not { Source.IsWindow: true } || !Native.IsWindow(s.Source.Handle)) return false;
        var h = s.Source.Handle;
        var (w, hh) = s.Source.CurrentSize();
        return JanelaMinimizada.Sumiu(Native.IsIconic(h) || !Native.IsWindowVisible(h), w, hh);
    }

    /// <summary>
    /// Jogo em tela cheia/sem bordas é capturado pelo MONITOR (ddagrab: 60 quadros/s, contra 5–40 da captura da janela
    /// em jogo pesado; ver DESCOBERTAS). Como no Discord, quem escolheu um aplicativo transmite SÓ ele: quando o jogo sai
    /// da frente (Alt+Tab, outra janela com foco, jogo minimizado) a captura dá lugar a uma tela "Transmissão pausada",
    /// com o áudio do jogo tocando; quando ele volta, a captura volta.
    /// Por que não só "segurar o vídeo" (primeira versão, teste de 2026-11-06 18h): vídeo parado com áudio andando
    /// desalinhava os tempos; o ffmpeg do envio "corrigia" a cada pacote (timestamp discontinuity ×878), o player do
    /// amigo perdia quadros, enchia o buffer do SRT e caía. E quem entrava com a stream pausada nunca recebia vídeo.
    /// Não pausa: notificações e overlays que aparecem por cima SEM tirar o foco do jogo.
    /// </summary>
    void FocusLoop()
    {
        bool held = false;
        var minute = DateTime.Now;
        int logged = 0, unlogged = 0;
        DateTime frontSince = DateTime.MinValue;
        bool seenFront = true; DateTime seenSince = DateTime.Now;
        // hiddenWarned e reRestored são por live (este laço nasce com ela): o aviso e a segunda restauração saem no máximo uma vez
        DateTime hiddenSince = DateTime.MinValue; bool hiddenWarned = false, reRestored = false;
        HeldByHiddenWindow = false;
        while (_running)
        {
            Thread.Sleep(40);
            var s = Current; var cap = CaptureUsed;
            bool guard = s is { Source.IsWindow: true } && cap is { CapturesMonitor: true };
            bool inFront = s is not { Source.IsWindow: true } || InFront(s.Source);
            GameInFront = inFront;
            // Capturando pela JANELA a live não pausa, mas o Alt+Tab ainda importa: num jogo em tela cheia ele recria a imagem do
            // jogo e a captura aberta pode parar de receber quadros (PC do grupo, Hookshot, 10/11: travou 3 vezes e não havia registro
            // de foco para cruzar). Só registra, depois de 0,4 s estável (o Alt+Tab passa por várias janelas).
            // janela sumida pausa mesmo capturando pela janela: minimizada ela não entrega quadro, e a captura caía e testava todos os
            // encoders até encerrar a live (campo 2026-11-23, LIV-138: janela do Discord que voltava a minimizar)
            bool hidden = WindowHidden(s);
            if (inFront != seenFront && !guard)
            {
                if (DateTime.Now - seenSince > TimeSpan.FromMilliseconds(400))
                {
                    seenFront = inFront;
                    // com a janela sumida a linha da pausa já explica; esta diria "a captura continua", e não continua
                    if (!hidden)
                    {
                        if (DateTime.Now - minute > TimeSpan.FromMinutes(1)) { minute = DateTime.Now; logged = 0; }
                        if (++logged > 6) unlogged++;
                        else
                        {
                            Log.Info((inFront ? "[foco] O jogo voltou para a frente" : $"[foco] O jogo saiu da frente ({ForegroundName()} ficou na frente)")
                                + $"; a captura pela janela continua{(unlogged > 0 ? $" ({unlogged} trocas sem registro antes desta)" : "")}.");
                            unlogged = 0;
                        }
                    }
                }
            }
            else seenSince = DateTime.Now;
            if (guard) seenFront = inFront;
            if (!hidden) hiddenSince = DateTime.MinValue;
            else
            {
                if (hiddenSince == DateTime.MinValue) hiddenSince = DateTime.Now;
                // o Discord (campo 2026-11-23) minimizou ~0,4 s depois de o app restaurar a janela: restaura mais uma vez, sem ativar
                // (não rouba o foco de quem joga), e só nos primeiros segundos da live. Fora da thread da tela, e a pausa não espera por ela.
                if (JanelaMinimizada.RestauraDeNovo(_appRestoredWindow, DateTime.Now - _liveOpenedAt, reRestored))
                {
                    reRestored = true;
                    var h = s!.Source.Handle;
                    Log.Info($"[captura] a {s.Source.ParaLog} minimizou de novo logo depois de o app restaurar; restaurando mais uma vez, sem tirar o foco.");
                    _ = Task.Run(() => Native.ShowWindow(h, Native.SW_SHOWNOACTIVATE));
                }
                if (JanelaMinimizada.Avisa(!guard, DateTime.Now - hiddenSince, hiddenWarned))
                {
                    hiddenWarned = true;
                    string nome = GameName.Of(s!.Source);
                    Log.Info($"[captura] a {s.Source.ParaLog} está minimizada há {JanelaMinimizada.AvisoDepois.TotalSeconds:0} s; avisando para abrir ela na frente.");
                    WindowHiddenWarning?.Invoke(JanelaMinimizada.Aviso(nome));
                }
            }
            bool front = !JanelaMinimizada.Pausa(guard, inFront, hidden);
            if (front && frontSince == DateTime.MinValue) frontSince = DateTime.Now;
            if (!front) frontSince = DateTime.MinValue;
            // pausa na hora; só volta depois de 0,4 s com o jogo na frente (o Alt+Tab passa por várias janelas)
            bool hold = held ? !(front && DateTime.Now - frontSince > TimeSpan.FromMilliseconds(400)) : !front;
            if (hold == held) continue;
            held = hold;
            // até o processo da pausa entrar, nada novo do monitor sai (senão vaza um pedaço do Alt+Tab)
            if (hold && _splitter is { } split) split.HoldVideo = true;
            _wantPause = hold;
            _loopWake.Set();
            HeldByHiddenWindow = hold && !guard && hidden; // antes do evento: o handler lê para escolher o texto da barra de status
            FocusHeld?.Invoke(hold);
            if (hold) { _focusHolds++; _focusHeldSince = DateTime.Now; }
            else { _focusHeldSeconds += (DateTime.Now - _focusHeldSince).TotalSeconds; _focusHeldSince = DateTime.MinValue; }
            // Alt+Tab vai e volta várias vezes seguidas: no máximo 6 linhas por minuto
            if (DateTime.Now - minute > TimeSpan.FromMinutes(1)) { minute = DateTime.Now; logged = 0; }
            if (++logged > 6) { unlogged++; continue; }
            Log.Info((hold
                ? hidden
                    ? "A janela transmitida minimizou (ou foi para a bandeja): quem assiste vê \"Transmissão pausada\" até ela voltar; não testo encoder com ela minimizada."
                    : $"O jogo saiu da frente ({ForegroundName()} ficou na frente): quem assiste vê \"Transmissão pausada\"; o áudio do jogo continua."
                : "O jogo voltou para a frente: voltando a captura.") + (unlogged > 0 ? $" ({unlogged} trocas sem registro antes desta)" : ""));
            unlogged = 0;
        }
        if (_focusHeldSince != DateTime.MinValue) { _focusHeldSeconds += (DateTime.Now - _focusHeldSince).TotalSeconds; _focusHeldSince = DateTime.MinValue; }
        _wantPause = false;
        GameInFront = true;
        if (held) FocusHeld?.Invoke(false);
    }

    /// <summary>Troca entre a captura e a tela de pausa (thread do Loop).</summary>
    void ApplyPause(bool pause)
    {
        _audio?.Attach(null);
        KillCapture();
        _paused = pause;
        if (pause) StartPause(); else StartCapture(novaTentativa: false); // a volta da pausa reabre o mesmo caminho: não conta como tentativa
    }

    /// <summary>
    /// Tela "Transmissão pausada": imagem fixa no tamanho da saída, codificada com o mesmo encoder (quadros vindos da
    /// CPU, o que custa quase nada com a imagem parada), mais o áudio do jogo. A imagem é lida 2 vezes por segundo e os
    /// filtros "fps" e "realtime" completam os 60 quadros/s: ela não é lida 60 vezes por segundo (ver PauseArgs).
    /// </summary>
    void StartPause()
    {
        var s = Current!;
        string img = PauseImage(OutSize.W, OutSize.H, PauseCaption, CurrentPauseColors());
        bool withAudio = _audio != null;
        var a = PauseArgs(s, Chosen!, img, withAudio);
        ContinueMediaClock(a);
        var p = Tools.Start(Tools.Ffmpeg, a, "ffmpeg-pausa", redirectStdin: true, binaryStdout: true);
        _captureStartedAt = DateTime.Now;
        _pedido.Apagar(); Volatile.Write(ref _relogioPerdeuEm, 0);
        _ffmpeg = p;
        _splitter!.Feed(p.StandardOutput.BaseStream);
        _splitter.HoldVideo = false;
        _audio?.Attach(p.StandardInput.BaseStream);
    }

    internal static List<string> PauseArgs(Settings s, Pipeline chosen, string img, bool withAudio)
    {
        var a = new List<string> { "-hide_banner", "-loglevel", "warning", "-nostats" };
        if (withAudio) a.AddRange(AudioInputArgs());
        int imgInput = withAudio ? 1 : 0;
        // Sem "-re" na imagem: com "-re -loop 1 -framerate 2" o ffmpeg só começava a ler o stdin do áudio ~7,5 s depois de
        // abrir (medido 2026-11-17 em 3440x1440, nvenc e libx264), e o som da pausa era descartado. O ritmo vem do "realtime".
        // A imagem é lida UMA vez e repetida pelo filtro "loop" (a cor é convertida antes, uma vez só). Com "-loop 1 -framerate 2"
        // a entrada mandava um quadro a cada 500 ms, e o agendador do ffmpeg 8 segurava o som até o próximo: na tela de pausa o
        // som saía em blocos de ~500 ms, com ~10 faltas a cada 2 s no celular (2026-11-21). Medido com a linha do app: maior
        // intervalo do som de 497-512 ms para 46 ms.
        a.AddRange(new[] { "-i", img });
        string pix = chosen.Encoder == "libx264" ? "format=yuv420p" : "format=nv12";
        a.AddRange(new[] { "-map", $"{imgInput}:v:0", "-vf", $"{pix},loop=loop=-1:size=1:start=0,setpts=N/({s.Preset.Fps}*TB),realtime" });
        if (withAudio) a.AddRange(new[] { "-map", "0:a:0" });
        a.AddRange(EncoderArgs(new Pipeline(chosen.Encoder, Path.Cpu), s.Preset));
        if (withAudio) a.AddRange(AudioEncoderArgs());
        a.AddRange(new[] { "-f", "mpegts", "-flush_packets", "1", "-muxdelay", "0", "-muxpreload", "0", "pipe:1" });
        return a;
    }

    /// <summary>
    /// Quem desenha a imagem da tela de pausa: (largura, altura, legenda, cores) → caminho do arquivo de imagem. Ligado na carga do app ao
    /// <c>Ui/ImagemDaPausa.cs</c> (<c>Ui/LigacaoDoNucleo.cs</c>): o desenho com texto usa o System.Drawing.Common (só Windows desktop) e fica no app,
    /// para o envio ir para uma biblioteca sem WinForms. Sem ninguém ligar: <see cref="FundoDaPausa"/> (só a cor de fundo, sem texto).
    /// </summary>
    public static Func<int, int, string, PauseColors, string>? PintorDaPausa { get; set; }

    /// <summary>Imagem da tela de pausa no tamanho da saída (cores do tema do app, ver <see cref="PauseColorsSource"/>), guardada na pasta temporária.</summary>
    static string PauseImage(int w, int h, string caption, PauseColors colors) =>
        PintorDaPausa is { } pintor ? pintor(w, h, caption, colors) : FundoDaPausa(w, h, colors);

    static bool _avisouSemPintor;

    /// <summary>Sem o pintor do app: um PPM só com a cor de fundo (o ffmpeg lê PPM sem nada além do .NET base). Não acontece no app, que sempre liga o pintor.</summary>
    static string FundoDaPausa(int w, int h, PauseColors colors)
    {
        // uma vez por processo: quem usar o núcleo sem ligar o pintor vê no log por que a pausa saiu sem o texto
        if (!_avisouSemPintor) { _avisouSemPintor = true; Log.Info("[pausa] sem o pintor do app (StreamSender.PintorDaPausa): a tela de pausa sai só com a cor de fundo, sem texto."); }
        string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"streemu-pausa-{Environment.ProcessId}-{w}x{h}.ppm");
        var header = System.Text.Encoding.ASCII.GetBytes($"P6\n{w} {h}\n255\n");
        var px = new byte[w * h * 3];
        for (int i = 0; i < px.Length; i += 3) { px[i] = colors.Fundo.R; px[i + 1] = colors.Fundo.G; px[i + 2] = colors.Fundo.B; }
        using var f = System.IO.File.Create(file);
        f.Write(header);
        f.Write(px);
        return file;
    }

    /// <summary>Quem tirou o jogo da frente (para o log: "explorer" = Alt+Tab/área de trabalho, "Discord", etc.).</summary>
    static string ForegroundName()
    {
        var fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero) return "nenhuma janela";
        Native.GetWindowThreadProcessId(fg, out uint pid);
        try { return Process.GetProcessById((int)pid).ProcessName; } catch { return "outra janela"; }
    }

    /// <summary>
    /// O monitor transmitido mostra o jogo: a janela (ou outra do mesmo processo) tem o foco, ou o foco está numa janela de OUTRO monitor e o jogo segue
    /// cobrindo o monitor dele. Antes só valia o foco: um amigo (12/11) jogava na TV e abria a prévia no Streemu do outro monitor; a TV continuava
    /// mostrando o jogo, mas a live pausava ("Transmissão pausada") a cada olhada no app, e voltava só quando ele clicava no jogo de novo.
    /// </summary>
    static bool InFront(CaptureSource src)
    {
        if (!Native.IsWindow(src.Handle)) return false;
        bool iconic = Native.IsIconic(src.Handle);
        var fg = Native.GetForegroundWindow();
        bool focused = false, otherMonitor = false;
        if (fg != IntPtr.Zero)
        {
            Native.GetWindowThreadProcessId(fg, out uint pid);
            focused = fg == src.Handle || pid == src.ProcessId;
            otherMonitor = !focused && Display.MonitorOf(fg) != Display.MonitorOf(src.Handle);
        }
        return ShowsGame(iconic, focused, otherMonitor, !iconic && otherMonitor && src.CoversMonitorNow());
    }

    /// <summary>A regra do <see cref="InFront"/>, sem Win32 (para o --vigia-check).</summary>
    internal static bool ShowsGame(bool gameMinimized, bool gameFocused, bool focusOnOtherMonitor, bool gameCoversItsMonitor) =>
        !gameMinimized && (gameFocused || (focusOnOtherMonitor && gameCoversItsMonitor));

    DateTime _modeChangedSince = DateTime.MinValue;

    /// <summary>
    /// O jogo trocou de modo depois de a transmissão abrir (janela 720p → tela cheia 1080p, ou o contrário)? A captura por janela de um jogo em tela cheia
    /// entrega só ~17 a 22 quadros por segundo enquanto uma captura nova do monitor pega 60 (campo 2026-11-08, Dragon's Dogma 2 no PC do grupo: o app
    /// escolheu "janela" quando o jogo estava em 1280x720 e nunca reavaliou). Reabre a captura pelo método certo quando a mudança dura 3 s (o Alt+Tab passa
    /// por estados no meio). Não briga com o vigia (que força um método) nem com STREEMU_CAPTURE.
    /// </summary>
    void CheckGameMode()
    {
        var s = Current; var cap = CaptureUsed;
        // _preferDda == false: o vigia viu o monitor travar e escolheu a janela; respeita. Já a troca do vigia PARA o monitor (true) só vale enquanto a
        // janela cobre o monitor: se o jogo sai da tela cheia, volta para a janela (antes ficava no monitor até o fim e mostrava a área de trabalho).
        if (_paused || _wantPause || _preferDda == false || _restartPending != null || _diagnosing) return;
        if (s is not { Source.IsWindow: true } || cap == null || Environment.GetEnvironmentVariable("STREEMU_CAPTURE") != null) return;
        bool wantMonitor = WantMonitor(_preferDda, Capture.PreferDda(s.Source), _preferDda == true && s.Source.CoversMonitorNow());
        if (wantMonitor == cap.CapturesMonitor) { _modeChangedSince = DateTime.MinValue; return; }
        if (_modeChangedSince == DateTime.MinValue) { _modeChangedSince = DateTime.Now; return; }
        if (DateTime.Now - _modeChangedSince < TimeSpan.FromSeconds(3)) return;
        _modeChangedSince = DateTime.MinValue;
        if (!wantMonitor) _preferDda = null;
        Log.Info(wantMonitor
            ? "O jogo passou para tela cheia: troco a captura da janela pela do monitor (a da janela entrega bem menos quadros)."
            : "O jogo saiu da tela cheia: troco a captura do monitor pela da janela.");
        _restartPending = wantMonitor ? "o jogo foi para tela cheia" : "o jogo saiu da tela cheia";
    }

    /// <summary>
    /// A captura de uma janela deve ser pelo monitor? Pelo modo do jogo (<paramref name="fullScreenNow"/>, a regra do PR #62) ou porque o vigia trocou para o
    /// monitor (<paramref name="preferDda"/> true) e a janela ainda cobre o monitor inteiro (<paramref name="coversMonitor"/>).
    /// </summary>
    internal static bool WantMonitor(bool? preferDda, bool fullScreenNow, bool coversMonitor) =>
        fullScreenNow || (preferDda == true && coversMonitor);

    void Loop()
    {
        _lastAudioSync = _lastTsSync = null;
        _mediaEpoch = 0; _mediaClock.Reset();
        _syncGuard = new LiveSyncGuard(); _syncCheckedAt = 0;
        _splitter = new TsSplitter();
        _thumbs = new ThumbnailFeeder(_splitter);
        _thumbs.Ready += jpeg => ThumbnailReady?.Invoke(jpeg);
        _focusHolds = 0; _focusHeldSeconds = 0; _focusHeldSince = DateTime.MinValue;
        _wantPause = false; _paused = false;
        new Thread(FocusLoop) { IsBackground = true, Name = "sender-foco" }.Start();
        foreach (var o in Outputs()) StartOutputThread(o);
        Status?.Invoke("Transmitindo. Esperando alguém clicar em Assistir...");
        int captureFailures = 0;
        try { StartCapture(); }
        catch (Exception e)
        {
            Log.Info("Erro ao abrir a captura: " + e.Message);
            _midia.PreparadaOuAtual?.Falhou(Telemetria.EtapaMidia.Captura, Telemetria.MotivoMidia.CapturaNaoAbriu);
        }
        var modeCheck = new Stopwatch(); modeCheck.Start();
        while (_running)
        {
            _loopWake.WaitOne(250);
            if (!_running) break;
            try
            {
                if (modeCheck.ElapsedMilliseconds >= 1000) { modeCheck.Restart(); CheckGameMode(); }
                Heartbeat();
                AvaliarFps();
                // o jogo fechou (ou travou e sumiu): encerra com o motivo em vez de tentar reabrir uma janela que não existe
                // (campo 18:49: o vigia tentou reabrir a captura do Bloodborne já fechado e todos os encoders falharam)
                if (Current is { Source.IsWindow: true } cur && !cur.Source.StillExists())
                {
                    Log.Info($"A janela do jogo fechou ({cur.Source.ProcessName}). Encerrando a transmissão.");
                    Status?.Invoke("O jogo fechou; a transmissão foi encerrada.");
                    _running = false;
                    break;
                }
                if (_wantPause != _paused) { ApplyPause(_wantPause); continue; }
                // atômico: uma escolha da pessoa gravada entre a leitura e a limpeza não se perde
#pragma warning disable CS0420 // Exchange sobre campo volátil: é o que se quer
                if (Interlocked.Exchange(ref _reconfigure, null) is { } pedido) { ApplyReconfigure(pedido); continue; }
#pragma warning restore CS0420
                ConferirRelogioDoAudio();
                CheckSync();
                if (_restartPending is string why) { _restartPending = null; if (!_paused) RestartCapture(why); continue; }
                // a captura anterior reaberta durou: a tela voltou, e a próxima piscada ganha de novo os 10 s sem contar queda
                if (_vaziaDesde != 0 && _ffmpeg is { HasExited: false } && (DateTime.Now - _captureStartedAt).TotalSeconds >= 5) _vaziaDesde = 0;
                if (_ffmpeg is null or { HasExited: true })
                {
                    if (_paused)
                    {
                        Log.Info($"A tela de pausa saiu sozinha (código {SafeExitCode(_ffmpeg)}); abrindo de novo.");
                        StartPause();
                        continue;
                    }
                    // a janela minimizou e a captura caiu junto: não é falha do ffmpeg nem do encoder. O laço do foco põe a pausa em até 40 ms;
                    // reabrir agora só testaria os encoders com uma fonte de 144x20 (campo 2026-11-23, LIV-138)
                    bool hidden = WindowHidden(Current);
                    if (hidden) { captureFailures = 0; continue; }
                    RegistraQuedaPorAcessoPerdido();
                    // a captura caiu com amigos conectados: reabre só ela (os players não fecham)
                    // com a tela ainda sem voltar (reset do driver, LIV-141 22:18), a queda do ddagrab antigo não conta por até 10 s
                    captureFailures = VoltaDaCaptura.ContaQueda(JanelaMinimizada.ContaQueda(hidden, (DateTime.Now - _captureStartedAt).TotalSeconds), VaziaHaMs)
                        ? captureFailures + 1 : 0;
                    // o gfxcapture da troca por 887a0026 sai sozinho logo ao abrir: a volta de sempre depende da sonda, que precisa dele vivo. O ddagrab
                    // que cai de vez em quando é melhor que encerrar a live; a contagem recomeça, então se ele também não abrir a live para como sempre
                    if (captureFailures >= 5 && CaptureUsed?.Name == "gfxcapture-monitor" && _acesso.Volta(DateTime.Now))
                    {
                        string volta = "o gfxcapture (que entrou no lugar do ddagrab por causa do 887a0026) saiu sozinho logo ao abrir. Volto ao ddagrab em vez de encerrar a live" +
                                       (_acesso.Espera > TimeSpan.Zero ? $"; só tento o gfxcapture outra vez daqui a {_acesso.Espera.TotalMinutes:0} min." : ".");
                        Log.Info("[captura] " + volta);
                        lock (_diagnoses) { _diagnoses.Add($"{DateTime.Now:HH:mm:ss} {volta}"); if (_diagnoses.Count > 20) _diagnoses.RemoveAt(0); }
                        _preferDda = true;
                        _staleConfirmed = false; // a trava confirmada era do gfxcapture
                        captureFailures = 0;
                    }
                    if (captureFailures >= 5)
                    {
                        Log.Info("A captura caiu 5 vezes seguidas logo ao abrir. Parando a transmissão: o ffmpeg não consegue capturar essa fonte (detalhes nas linhas acima).");
                        _midia.Atual?.Falhou(Telemetria.EtapaMidia.Captura, Telemetria.MotivoMidia.CaiuRepetidas, fatal: true, medidas: MedidasDaFalha());
                        Status?.Invoke(Current is { Source.IsWindow: true }
                            ? "A captura dessa janela caiu 5 vezes seguidas. Deixe a janela aberta na frente, ou transmita o monitor (aba Telas)."
                            : "A captura desse monitor caiu 5 vezes seguidas. Tente de novo ou escolha outro monitor.");
                        _running = false;
                        break;
                    }
                    RestartCapture($"o ffmpeg da captura saiu sozinho (código {SafeExitCode(_ffmpeg)})");
                }
            }
            catch (Exception e) { Log.Info("Erro ao rodar ffmpeg: " + e.Message); }
        }
        _audio?.Attach(null);
        KillCapture();
        foreach (var o in Outputs()) Tools.KillQuietly(o.Srt);
        _thumbs?.Dispose(); _thumbs = null;
        _lastTsSync = _splitter.SyncSnapshot();
        _splitter.Dispose();
        _lastAudioSync = _audio?.SyncSnapshot() ?? _lastAudioSync;
        _audio?.Dispose();
        _audio = null;
        _midia.Encerrar();
        Stopped?.Invoke();
    }

    void StartOutputThread(Output o)
    {
        lock (o) { if (o.ThreadRunning) return; o.ThreadRunning = true; }
        new Thread(() =>
        {
            try { OutputLoop(o); }
            finally { lock (o) o.ThreadRunning = false; }
        }) { IsBackground = true, Name = "sender-out-" + o.Key }.Start();
    }

    /// <summary>
    /// Envio para um espectador: ffmpeg copiando o mpegts para SRT (listener), ligado ao relay local do túnel dele.
    /// Quando o player dele fecha o ffmpeg sai, e um novo fica esperando ele abrir de novo.
    /// </summary>
    void OutputLoop(Output o)
    {
        int quickFailures = 0;
        while (_running && !o.Removed)
        {
            // sem senha = o túnel desse espectador ainda não conectou (a saída já foi aberta, mas a ligação da sala ainda não conectou)
            string pass = o.Passphrase();
            if (pass == "") { Thread.Sleep(500); continue; }
            int port = LocalRelay.FreeUdpPort();
            o.Relay.FixedTarget = new IPEndPoint(IPAddress.Loopback, port);
            var started = Stopwatch.StartNew();
            try
            {
                var srt = Tools.Start(Tools.Ffmpeg, SrtArgs(Current!, port, pass), "ffmpeg-srt", redirectStdin: true, onStderr: line =>
                {
                    if (line.Contains("timestamp discontinuity")) Interlocked.Increment(ref o.TimestampJumps);
                    if (line.Contains("Non-monotonic DTS") || line.Contains("out of order")) Interlocked.Increment(ref o.NonMonotonic);
                    if (line.Contains("Packet corrupt")) Interlocked.Increment(ref o.CorruptPackets);
                });
                o.Srt = srt;
                // quem entra com a captura já rodando começa no próximo quadro-chave
                o.Pipe = new TsPipe(srt.StandardInput.BaseStream, startAtKey: true);
                _splitter?.Add(o.Pipe);
                while (_running && !o.Removed && !srt.WaitForExit(250)) { }
                if (_running && !o.Removed)
                    Log.Info($"Envio para {o.Name} terminou (código {SafeExitCode(srt)}) depois de {started.Elapsed.TotalSeconds:0.0} s; o player dele provavelmente fechou.");
            }
            catch (Exception e) { Log.Info($"Erro no envio para {o.Name}: " + e.Message); }
            _splitter?.Remove(o.Pipe);
            Tools.KillQuietly(o.Srt);
            if (o.Pipe != null) { o.LastPipeSync = o.Pipe.SyncSnapshot(); Interlocked.Add(ref _droppedByRemovedPipes, o.Pipe.DroppedPackets); o.Pipe.Dispose(); o.Pipe = null; }
            quickFailures = started.Elapsed.TotalSeconds < 3 ? quickFailures + 1 : 0;
            // um espectador com problema não derruba os outros: espera mais entre as tentativas dele
            if (quickFailures == 5)
            {
                Log.Info($"O envio para {o.Name} falhou 5 vezes seguidas logo ao abrir; tentando a cada 5 s (os outros espectadores seguem normais).");
                _midia.Atual?.Falhou(Telemetria.EtapaMidia.Envio, Telemetria.MotivoMidia.EnvioNaoAbre, interrompe: false); // o vídeo dos outros não para
            }
            Thread.Sleep(quickFailures >= 5 ? 5000 : 300);
        }
    }

    /// <summary>Aplica a troca pedida em <see cref="Reconfigure"/> (thread do loop). Se o encoder não aceitar, volta ao que estava.</summary>
    void ApplyReconfigure(PedidoDeTroca pedido)
    {
        Interlocked.Increment(ref _trocasIniciadas);
        var next = pedido.S; bool interna = pedido.Interna;
        var before = Current!;
        Log.Info($"Trocando a transmissão para {next.Source.ParaLog} em {next.Preset.Name} (quem assiste vê alguns segundos parado).");
        Status?.Invoke("Trocando a qualidade/janela...");
        _audio?.Attach(null);
        KillCapture();
        var oldCap = CaptureUsed; var oldChosen = Chosen; var oldSrc = SourceSize; var oldOut = OutSize; int oldFpsCaptura = _fpsDaCaptura;
        try
        {
            if (!next.Source.StillExists()) throw new InvalidOperationException("a janela escolhida não existe mais");
            next = LimitFpsToMonitor(next, interna);
            // troca por causa do monitor de quem assiste: o ddagrab segue no framerate de antes e só a saída cai (LIV-418; ver FpsDaLive.FpsDaCaptura). Descida por captura/gargalo e os outros casos abrem a captura no FPS da live, como sempre (a descida tem de aliviar a GPU)
            _fpsDaCaptura = FpsDaLive.FpsDaCaptura(_fpsDaCaptura, before.Preset.Fps, next.Preset.Fps, interna && pedido.Motivo is "espectador" or "espectador_saiu");
            // a regra da captura pode ter decidido um teto abaixo da base enquanto esta troca estava em fila: a captura não sustenta aquele framerate, então reabre no FPS novo
            if (Volatile.Read(ref _teto) is { } tetoAgora && tetoAgora.Fps < _fpsDaCaptura) _fpsDaCaptura = 0;
            var (cap, rememberedWindow) = InitialCapture(next);
            SourceSize = (cap.Width, cap.Height);
            OutSize = next.Preset.OutputSize(cap.Width, cap.Height);
            _requestedPreset = next.Preset;
            next = FitBitrateToOutput(next);
            _midia.Preparar(Telemetria.GatilhoMidia.TrocaConfig);
            // troca do app (FPS automático): com a GPU no limite, o teste de encoders pode cair noutro encoder ou na CPU; o que já está em uso, que funciona, é o primeiro a ser tentado
            Chosen = ChooseAndRemember(next, cap, fatal: false, interna ? oldChosen : null);
            CaptureUsed = cap;
            bool audioChanged = next.Audio != before.Audio || next.Source.ProcessId != before.Source.ProcessId || next.Source.IsWindow != before.Source.IsWindow;
            if (audioChanged)
            {
                _audio?.Dispose();
                (_audio, AudioDescription) = CreateAudioAsync(next).GetAwaiter().GetResult();
            }
            Current = next;
            // outro monitor ou uma janela: a regra do 887a0026 recomeça (a troca era do monitor anterior); a mesma fonte com outra qualidade mantém o estado
            if (_acesso.Fonte(ChaveDaFonte(next.Source, next.Source.IsWindow ? null : Display.DeviceNameOf(next.Source.Handle))))
                Log.Info("[captura] a fonte mudou: a regra de trocar o ddagrab pelo gfxcapture por 887a0026 recomeça nesta fonte.");
            _preferDda = rememberedWindow ? false : null;
            _staleConfirmed = false;
            // a troca do app (FPS automático) mantém a sessão: o resumo do fim da live segue cobrindo antes e depois da descida, com o FPS de cada trecho; só a troca da pessoa recomeça a contagem
            if (!interna || _session == null) _session = new FrameStats(next.Preset.Fps);
            else _session.MudarFps(next.Preset.Fps);
            Log.Info($"Captura: {cap}; pipeline {Chosen}, saída {OutSize.W}x{OutSize.H}@{next.Preset.Fps}, {next.Preset.Kbps} kbps");
            if (cap.Dda && _fpsDaCaptura > next.Preset.Fps) Log.Info($"[qualidade] o ddagrab segue em {_fpsDaCaptura} quadros/s e só a saída cai para {next.Preset.Fps}: reabri-lo no framerate menor entregou metade dos quadros novos no campo (LIV-418).");
        }
        catch (Exception e)
        {
            Log.Info("Não deu para trocar (" + e.Message + "); a transmissão continua como estava.");
            Current = before; CaptureUsed = oldCap; Chosen = oldChosen; SourceSize = oldSrc; OutSize = oldOut; _fpsDaCaptura = oldFpsCaptura;
        }
        int depois = Current!.Preset.Fps;
        FpsEfetivoMudou(before.Preset.Fps, depois); // a janela da regra da captura não mistura amostras do FPS anterior (troca da pessoa, da captura ou de quem assiste)
        if (_paused) StartPause(); else StartCapture();
        Status?.Invoke("Transmitindo.");
        Reconfigured?.Invoke(interna);
        // só agora se sabe o FPS que a live realmente tem: troca que falhou (teste do encoder reprovou, janela sumiu) não avisa que "a live desceu"
        if (interna && AjusteDoApp(before.Preset.Fps, depois, pedido.Motivo, pedido.Mediana, pedido.HzEspectador) is { } ajuste)
            try { FpsMudouSozinho?.Invoke(ajuste); } catch { }
        else if (interna && depois == before.Preset.Fps)
            Log.Info($"[qualidade] a troca do FPS para {pedido.S.Preset.Fps} não saiu; a live continua em {depois} FPS e o app não tenta de novo até o alvo mudar.");
    }

    void KillCapture()
    {
        var sensor = _sensor; _sensor = null;
        sensor?.Dispose();
        Tools.KillQuietly(_ffmpeg);
    }

    /// <summary>Lê a linha de progresso do ffmpeg e calcula quantos quadros por segundo a captura entrega de verdade.</summary>
    void ParseStats(string line, int geracao)
    {
        // o fim do stderr de um ffmpeg antigo pode chegar depois de o novo abrir: um 887a0026 dele marcaria a captura nova como "tela perdida"
        // (e contaria uma queda que não houve), e as linhas dele também sujariam o _ultimoErro e os quadros da sessão
        if (!TrocaPorAcessoPerdido.LinhaDoProcessoAtual(geracao, Volatile.Read(ref _geracaoCaptura))) return;
        if (line.Contains("887a0026", StringComparison.OrdinalIgnoreCase)) _acessoPerdido = true;
        var r = _session?.Feed(line);
        if (r == null) { if (!line.Contains("frame=")) _ultimoErro = line; return; }
        long encoded = (long)Math.Round(r.Value.Out);
        _lastEncoded = encoded; _lastEncodedAt = DateTime.Now;
        var br = Regex.Match(line, @"bitrate=\s*([\d.]+)kbits");
        if (br.Success) _lastMbps = double.Parse(br.Groups[1].Value, CultureInfo.InvariantCulture) / 1000;
        // com o sensor ligado (ddagrab) o ffmpeg principal não vê quadros repetidos; quem conta os novos é o sensor
        if (_sensor == null) Observe((long)Math.Round(r.Value.New), encoded, "sensor");
    }

    void OnSensorSecond(int unique)
    {
        _session?.SetNewRate(unique);
        Observe(unique, EncodedNow(), "sensor");
    }

    /// <summary>
    /// Quadros que o encoder soltou no último segundo, ou 0 se o ffmpeg principal não fala há mais de 1,5 s. Antes era o último valor lido, para sempre:
    /// com o ffmpeg principal parado o quadros.csv repetia o número antigo (126, 126, 136, 136 numa live de 12/11) e escondia a parada.
    /// </summary>
    long EncodedNow() => (DateTime.Now - _lastEncodedAt).TotalSeconds <= 1.5 ? _lastEncoded : 0;

    /// <summary>Um segundo de medida (quadros novos que a captura entrega, quadros que o encoder soltou): alimenta o vigia, o aviso de "câmera lenta" e o texto de estado.</summary>
    void Observe(long unique, long encoded, string medida)
    {
        lock (_observeGate) ObserveLocked(unique, encoded, medida);
    }

    /// <summary>
    /// Batida de 1 s pelo relógio do app (laço da transmissão, a cada 250 ms). Antes o "segundo" do vigia e do quadros.csv só existia quando o contador
    /// de quadros novos (sensor) imprimia uma linha: numa live de 12/11 às 12:19 a captura do monitor parou de vez (o ffmpeg principal ficou 139 s
    /// sem soltar quadro, o áudio terminou 129 s à frente) e o sensor emudeceu junto. O vigia ficou cego até o fim e o quadros.csv simplesmente acabou.
    /// Agora o silêncio vale 0 quadros novos (o vigia age) e o sensor morto ou mudo é reaberto.
    /// </summary>
    void Heartbeat()
    {
        var now = DateTime.Now;
        if (_paused || _wantPause)
        {
            // jogo fora da frente: a série continua com a hora, marcando a pausa (antes eram buracos que não diziam nada)
            if ((now - _lastSecondAt).TotalSeconds >= 1)
            {
                _lastSecondAt = now;
                try { SecondMeasured?.Invoke(0, 0, "pausa"); } catch { }
            }
            return;
        }
        if (_ffmpeg is null or { HasExited: true } || _restartPending != null || (now - _captureStartedAt).TotalSeconds < 3) return;
        if (TestKillSensorAfter >= 0 && !_testSensorKilled && _sensor is { } doomed && (now - _captureStartedAt).TotalSeconds >= TestKillSensorAfter)
        {
            _testSensorKilled = true;
            Log.Info("[sensor] teste: fechando o contador de quadros novos.");
            doomed.Kill();
        }
        double quiet = (now - _lastSecondAt).TotalSeconds;
        if (quiet < (_silentStreak > 0 ? 1.0 : 1.5)) return;
        _silentStreak++;
        bool sensorDied = _sensor is { HasExited: true };
        // contador vivo e calado, stderr do ffmpeg principal calado e pacotes saindo: quem atrasou foi a leitura, não a captura (ver LeituraAtrasada)
        var (atrasada, seguidos) = LeituraAtrasada(_sensor != null && !sensorDied, (now - _lastEncodedAt).TotalSeconds,
            _splitter?.SyncSnapshot()["idade_video_ms"]?.GetValue<double>(), _leituraAtrasada);
        _leituraAtrasada = seguidos;
        if (atrasada)
        {
            if (seguidos == 3) Log.Info("[sensor] o contador e o ffmpeg da captura estão calados, mas os pacotes de vídeo seguem saindo: é a leitura que atrasou. Não conto 0 quadros nem reabro.");
        }
        else if (seguidos == LeituraAtrasadaMaximoS + 1)
            Log.Info($"[sensor] as leituras seguem caladas depois de {LeituraAtrasadaMaximoS} s com os pacotes saindo; volto a contar 0 quadros novos por segundo.");
        else if (_silentStreak == 3) Log.Info($"[sensor] o contador de quadros novos não fala há {quiet + 2:0} s; conto 0 quadros novos por segundo enquanto ele estiver mudo.");
        if (_sensor is { } sensor && (sensorDied || (_silentStreak >= 5 && !atrasada)) && CaptureUsed is { CountGraph: not null } cap)
        {
            Log.Info(sensorDied ? "[sensor] o contador de quadros novos fechou sozinho; abrindo de novo." : "[sensor] o contador de quadros novos está mudo há 5 s; abrindo de novo.");
            _sensor = null;
            sensor.Dispose();
            Interlocked.Exchange(ref _contadorReabertoEm, now.Ticks);
            _sensor = FrameSensor.Start(cap, OnSensorSecond);
            _silentStreak = 0;
        }
        Interlocked.Exchange(ref _semLeituraEm, now.Ticks);
        if (sensorDied || atrasada)
        {
            // o contador FECHOU, ou a leitura atrasou: não diz nada sobre a captura (reabrir a captura por isso deixaria quem assiste ~2–5 s parado à toa). Grava o segundo sem medida.
            _lastSecondAt = now;
            try { SecondMeasured?.Invoke(-1, EncodedNow(), "sem_medida"); } catch { }
            return;
        }
        // o contador está vivo e calado: é a captura que não entrega nada (o caso da live das 12:19); vale 0 quadros novos e o vigia age
        Observe(0, EncodedNow(), "mudo");
    }

    /// <summary>Segundos seguidos, no máximo, em que o silêncio é lido como leitura atrasada; depois disso volta a valer 0 quadros novos.</summary>
    internal const int LeituraAtrasadaMaximoS = 10;

    /// <summary>
    /// O ffmpeg principal está calado há mais de 1,5 s e os pacotes de vídeo dele seguem saindo (o último com no máximo 500 ms)? Então a linha está presa na fila do pool.
    /// Num tranco de verdade a linha chega todo segundo dizendo que saíram 0 quadros, ou os pacotes param junto.
    /// </summary>
    internal static bool LinhaPresa(double ffmpegCaladoS, double? idadeDoPacoteMs) => ffmpegCaladoS > 1.5 && idadeDoPacoteMs is <= 500;

    bool LinhaDoEncoderPresa(double caladoS) => caladoS > 1.5 && LinhaPresa(caladoS, _splitter?.SyncSnapshot()["idade_video_ms"]?.GetValue<double>());

    /// <summary>
    /// O silêncio do contador é da leitura, e não da captura? Contador vivo, stderr do ffmpeg principal calado há mais de 1,5 s e o último pacote de vídeo (lido do stdout, por uma
    /// thread própria) com no máximo 500 ms: um encoder que solta pacotes escreve a estatística todo segundo, então as linhas estão presas na fila do pool (ver PoolDeThreads).
    /// Pacote em dia sozinho não prova saúde: na trava real o ddagrab repete quadros e os pacotes seguem saindo, mas o ffmpeg principal continua falando.
    /// Devolve também quantos segundos seguidos já foram assim (<paramref name="seguidos"/> é o valor anterior), para o limite de <see cref="LeituraAtrasadaMaximoS"/>.
    /// </summary>
    internal static (bool SemMedida, int Seguidos) LeituraAtrasada(bool contadorVivo, double ffmpegCaladoS, double? idadeDoPacoteMs, int seguidos)
    {
        if (!contadorVivo || !LinhaPresa(ffmpegCaladoS, idadeDoPacoteMs)) return (false, 0);
        seguidos++;
        return (seguidos <= LeituraAtrasadaMaximoS, seguidos);
    }

    /// <summary>
    /// A sonda deu uma taxa que não existe: mais de 1,15 vez o maior entre a taxa do monitor e a taxa pedida à captura. São linhas do ffmpeg que chegaram juntas
    /// (ver PoolDeThreads), e não servem de prova de trava nem para trocar de método. Sem a taxa do monitor, não julga.
    /// </summary>
    internal static bool SondaImpossivel(double sonda, int? monitorHz, int fpsPedido) =>
        monitorHz is { } hz && sonda > Math.Max(hz, fpsPedido) * 1.15;

    /// <summary>
    /// Descarta a sonda impossível só uma vez seguida: se a seguinte também vier assim, vale a regra de sempre, para uma trava real não ficar sem conserto.
    /// "Seguida" é até <see cref="SondaSeguidaS"/> s depois (a nova sonda sai em 5 s e leva até ~6): num atraso de leitura a captura volta ao normal sem outra sonda,
    /// e sem o prazo o próximo atraso, horas depois, reabriria uma captura boa.
    /// </summary>
    internal static bool DescartaSonda(bool impossivel, double? segundosDesdeAAnterior) => impossivel && segundosDesdeAAnterior is not <= SondaSeguidaS;
    internal const double SondaSeguidaS = 30;

    /// <summary>A linha do contador chegou ~1 s depois da anterior? Só assim o número dela é o ritmo de um segundo.</summary>
    internal static bool NoRitmo(DateTime anterior, DateTime agora) => (agora - anterior).TotalSeconds is >= 0.5 and <= 1.6;

    /// <summary>
    /// Os segundos do contador que medem mesmo o ritmo: os que chegaram ~1 s depois do anterior. Linhas presas na fila chegam coladas (o contador divide por 0,2 s, e
    /// 12 quadros viram 60/s) e a primeira delas divide um segundo de quadros pela espera inteira: nenhuma das duas prova saúde nem trava.
    /// </summary>
    internal static List<(DateTime At, int Unique)> MedidasNoRitmo(IEnumerable<(DateTime At, int Unique)> doContador, DateTime desde)
    {
        var boas = new List<(DateTime At, int Unique)>();
        DateTime? anterior = null;
        foreach (var m in doContador)
        {
            if (m.At >= desde && anterior is { } a && NoRitmo(a, m.At)) boas.Add(m);
            anterior = m.At;
        }
        return boas;
    }

    /// <summary>
    /// O contador que está medindo serve de prova de que a live voltou? Não se ele foi reaberto pouco antes da sonda ou durante ela: é uma sessão de captura nova, e na trava
    /// real (2026-11-12: ffmpeg principal parado 139 s e contador mudo junto) mediria 60/s com a imagem de quem assiste ainda parada.
    /// </summary>
    internal static bool ContadorServeDeProva(DateTime? reabertoEm, DateTime inicioDaSonda) => reabertoEm is not { } r || (inicioDaSonda - r).TotalSeconds > 15;

    /// <summary>
    /// Depois de um silêncio, a live voltou? Pelos segundos que o contador mediu (os zeros de silêncio ficam de fora), com o mesmo critério do <see cref="Recovered"/>.
    /// Só entram os do <see cref="MedidasNoRitmo"/>: cada segundo vale no máximo a meta, são precisos 2 ou mais, e com número par decide o do meio mais baixo.
    /// </summary>
    internal static bool VoltouDepoisDoSilencio(int fps, IEnumerable<int> segundosDoContador, out int mediana)
    {
        var v = segundosDoContador.Select(x => Math.Min(x, fps)).OrderBy(x => x).ToArray();
        mediana = v.Length == 0 ? 0 : v[(v.Length - 1) / 2];
        return v.Length >= 2 && Recovered(fps, mediana);
    }

    /// <summary>
    /// O encoder está soltando aos trancos com a captura em dia? Nos últimos 8 s medidos: pelo menos 3 segundos com a captura recebendo 75% da meta e o
    /// encoder soltando menos de 30%, e pelo menos 1 rajada (mais de 150% da meta). É o desenho de áudio e vídeo da captura desalinhados: o ffmpeg segura o
    /// vídeo esperando o áudio e depois tapa o buraco com quadros repetidos (RoR2 4K60, 12/11 13:24: "0 0 0 132 12 82 148 47" saindo com 60 novos).
    /// </summary>
    internal static bool EncoderStutters(IReadOnlyCollection<(int New, int Out)> last, int fps) =>
        last.Count >= 6
        && last.Count(x => x.New >= fps * 0.75 && x.Out < fps * 0.3) >= 3
        && last.Any(x => x.Out > fps * 1.5);

    /// <summary>
    /// O motivo da reabertura pelos trancos. Com o relógio do áudio perdido ou a imagem presa, a causa é o engasgo: com o motivo dele a reabertura não conta como gargalo
    /// e o FPS da live não desce.
    /// </summary>
    internal static string MotivoDosTrancos(bool relogioPerdeu, DetectorDeVideoPreso detector) =>
        relogioPerdeu ? MotivoRelogioPerdido : detector.Suspeita ? MotivoImagemRepetida : MotivoTrancos;

    /// <summary>
    /// Este segundo diz algo ao FPS automático? Com a imagem presa não: o encoder solta 0 porque o ffmpeg espera o som, e a <see cref="SeguidorDaCaptura"/> leria cinco
    /// desses como gargalo e desceria o FPS até o fim da live.
    /// </summary>
    internal static bool ServeAoSeguidor(DetectorDeVideoPreso detector) => !detector.Suspeita;

    /// <summary>
    /// Regra A (<see cref="SeguidorDaCaptura"/>): um segundo medido com a live em <paramref name="target"/> FPS. Se a captura não acompanha por tempo suficiente, fixa o teto
    /// no degrau abaixo e <see cref="AvaliarFps"/> faz a troca na thread do laço. Com a opção desligada (<see cref="FpsSegueCaptura"/>) não mede nem muda nada. Chamado com o <c>_observeGate</c>.
    /// </summary>
    public void SeguirACaptura(int target, long unique, long encoded, string medida)
    {
        if (!_fpsSegueCaptura || _paused || _wantPause || _reconfigure != null || _restartPending != null) return;
        if (_seguidor.Observar(target, (int)Math.Clamp(unique, -1, 100000), (int)Math.Clamp(encoded, 0, 100000), medida, CaptureUsed?.Dda == true ? _fpsDaCaptura : 0) is not int degrau || degrau >= target) return;
        // teto e mediana vão juntos, num objeto só, para o laço (AvaliarFps) ler os dois da mesma decisão; teto igual ou mais baixo já decidido (a troca não saiu e o FPS continua alto) não é republicado
        if (Volatile.Read(ref _teto) is not { } atual || degrau < atual.Fps) Volatile.Write(ref _teto, new TetoDaCapturaDecidido(degrau, _seguidor.Mediana));
        _seguidor.Reiniciar();
    }

    void ObserveLocked(long unique, long encoded, string medida)
    {
        var now = DateTime.Now;
        _lastSecondAt = now;
        if (medida != "mudo") { _silentStreak = 0; _leituraAtrasada = 0; }
        int target = Current?.Preset.Fps ?? 60;
        ObservarImagemPresa(now, unique, target, medida); // antes dos trancos: o motivo deles depende da suspeita deste segundo
        if (medida == "sensor" && !_paused && !_wantPause)
        {
            // linhas do contador que ficaram presas na fila chegam juntas, antes das do ffmpeg principal: quadros altos com 0 saindo parecem o encoder aos trancos e
            // reabririam uma captura boa. Sem o contador à parte não há o que separar: vale como sempre
            // o contrário também acontece (visto no sandbox em 2026-12-26: 60 0 0 0 0 0 300 com a live boa): só a linha do ffmpeg principal fica presa, e o 0 é falta de leitura
            if (_sensor == null || (NoRitmo(_ultimaDoContador, now) && !LinhaDoEncoderPresa((now - _lastEncodedAt).TotalSeconds))) _outRing.Enqueue(((int)unique, (int)encoded));
            _ultimaDoContador = now;
            while (_outRing.Count > 8) _outRing.Dequeue();
            // rede de segurança: reabrir a captura recomeça o ffmpeg e o relógio do áudio, e os dois voltam alinhados; no máximo uma vez por minuto
            // o limite por janela (ReaberturaInutil) também vale aqui: no campo (LIV-161) 11 das 53 reaberturas foram esta
            if (_restartPending == null && !_diagnosing && (now - _captureStartedAt).TotalSeconds >= 6 && (now - _stutterRestartAt).TotalMinutes >= 1
                && !_inutil.NoLimite(Environment.TickCount64 / 1000.0)
                && EncoderStutters(_outRing, target))
            {
                _stutterRestartAt = now;
                if (_inutil.ContarReabertura(Environment.TickCount64 / 1000.0)) AvisarLimiteDeReaberturas();
                string msg = $"a captura recebe ~{unique} quadros novos/s, mas o encoder solta aos trancos ({string.Join(" ", _outRing.Select(x => x.Out))} por segundo): " +
                             "áudio e vídeo da captura desalinharam. Reabrindo a captura para realinhar.";
                Log.Info("[captura] " + msg);
                lock (_diagnoses) { _diagnoses.Add($"{now:HH:mm:ss} {msg}"); if (_diagnoses.Count > 20) _diagnoses.RemoveAt(0); }
                _restartPending = MotivoDosTrancos(RelogioPerdeuRecente(Volatile.Read(ref _relogioPerdeuEm), Environment.TickCount64), _detectorPreso);
            }
        }
        // a captura não acompanha o FPS da live (Media/FpsDaLive.cs): desce um degrau; AvaliarFps faz a troca na thread do laço
        if (ServeAoSeguidor(_detectorPreso)) SeguirACaptura(target, unique, encoded, medida);
        // teste: finge que a captura travou N s depois de abrir (exercita o vigia sem precisar de um jogo dando load)
        if (TestStuckAfter >= 0 && !_testStuckDone && (DateTime.Now - _captureStartedAt).TotalSeconds >= TestStuckAfter) unique = 1;
        Watchdog((int)unique, target, medida != "mudo");
        if (unique < target * 0.75 && encoded >= target * 0.9) _lowCaptureSeconds++; else _lowCaptureSeconds = 0;
        if (_lowCaptureSeconds >= 5 && !_lowCaptureWarned)
        {
            _lowCaptureWarned = true;
            var cap = CaptureUsed;
            string advice = cap is { Dda: true }
                ? "Mesmo capturando o monitor direto da placa (ddagrab) chegam poucos quadros: o jogo está entregando menos que isso ou a GPU está a 100%. Limite o FPS do jogo (ex.: 60) ou escolha 30 fps."
                : cap?.Name == "gfxcapture-monitor"
                    ? "Você está capturando o MONITOR pela captura do Windows. Para jogo, em Transmitir escolha o jogo na aba Aplicativos (não a aba Telas)."
                    : "Se a tela está parada isso é normal. Com jogo rodando: limite o FPS do jogo (ex.: 60); jogo em janela comum vai pela captura do Windows, tente tela cheia/sem bordas.";
            Log.Info($"[aviso] A captura está entregando só ~{unique} quadros novos por segundo (o resto é repetido, e o amigo vê isso como \"câmera lenta\"). " + advice);
        }
        if (encoded > 0 && !_paused && !_wantPause && _midia.Atual is { TemVideo: false } tentativa) tentativa.VideoOk();
        LastStats = $"{unique} quadros novos/s de {encoded}" + (_lastMbps is { } mbps ? $", {mbps:0.0} Mbps médio" : "");
        try { SecondMeasured?.Invoke(unique, encoded, medida); } catch { }
    }

    // ------------------------------------------------------------------ captura: abrir, reabrir, vigiar

    static int SafeExitCode(Process? p) { try { return p?.ExitCode ?? -1; } catch { return -1; } }

    void StartCapture(bool novaTentativa = true)
    {
        var args = CaptureArgs(Current!, CaptureUsed!, Chosen!, _audio != null);
        // a geração sobe ANTES de zerar o que o stderr marca: o que um processo antigo ainda escrever já é descartado em ParseStats
        int geracao = Interlocked.Increment(ref _geracaoCaptura);
        _ultimoErro = null; _acessoPerdido = false;
        var fonte = Current!.Source;
        _monitorNome = Display.DeviceNameOf(fonte.IsWindow ? Display.MonitorOf(fonte.Handle) : fonte.Handle) ?? _monitorNome;
        ContinueMediaClock(args);
        var p = Tools.Start(Tools.Ffmpeg, args, "ffmpeg",
            redirectStdin: true, onStderr: linha => ParseStats(linha, geracao), binaryStdout: true);
        _captureStartedAt = DateTime.Now;
        if (CaptureUsed!.Name == "gfxcapture-monitor") _acesso.Abriu(_captureStartedAt); // só com o ffmpeg no ar: na pausa o gfxcapture ainda não abriu
        _pedido.Apagar(); Volatile.Write(ref _relogioPerdeuEm, 0); // o ffmpeg novo conta áudio e vídeo do zero: já volta alinhado
        lock (_observeGate) { _detectorPreso.Zerar(); _imagemPresa = null; }
        _stuckSeconds = 0; _lowSeconds = 0; _healthySeconds = 0; _lowCaptureSeconds = 0; _lastUnique = -1;
        _lastSecondAt = _captureStartedAt; _silentStreak = 0; _leituraAtrasada = 0;
        Interlocked.Exchange(ref _semLeituraEm, 0); Interlocked.Exchange(ref _contadorReabertoEm, 0); Interlocked.Exchange(ref _sondaImpossivelEm, 0);
        lock (_observeGate) { _outRing.Clear(); _seguidor.Reabriu(); }
        lock (_recent) _recent.Clear();
        _session?.NewProcess();
        _ffmpeg = p;
        _splitter!.Feed(p.StandardOutput.BaseStream);
        _splitter.HoldVideo = false;
        _audio?.Attach(p.StandardInput.BaseStream);
        _sensor = CaptureUsed!.CountGraph != null ? FrameSensor.Start(CaptureUsed, OnSensorSecond) : null;
        if (Telemetria.CaminhoMidia.Ligado && (novaTentativa || _midia.TemPreparada))
            try { _midia.Comecar(Telemetria.GatilhoMidia.Outro, CaminhoParaTelemetria(Current!, CaptureUsed, Chosen!, SourceSize, OutSize, _lembrado)); }
            catch { } // o ffmpeg já abriu: a telemetria nunca interrompe a abertura, a volta da pausa ou a troca de qualidade
    }

    internal void ContinueMediaClock(List<string> args)
    {
        // A captura e a pausa antes voltavam ambas a zero: a entrada MPEG-TS do envio às vezes lia isso como wrap de 26 h.
        // Um deslocamento COMUM mantém a relação áudio/vídeo e o mesmo SRT; não toca em frames, encoder, cor ou bitrate.
        if (_mediaEpoch++ == 0) { _mediaClock.Restart(); return; }
        args.InsertRange(args.Count - 1, new[] { "-output_ts_offset", _mediaClock.Elapsed.TotalSeconds.ToString("0.000000", CultureInfo.InvariantCulture) });
    }

    void CheckSync()
    {
        long now = Stopwatch.GetTimestamp();
        if (_syncCheckedAt != 0 && Stopwatch.GetElapsedTime(_syncCheckedAt, now).TotalMilliseconds < 950) return;
        _syncCheckedAt = now;
        var s = _splitter?.SyncSnapshot();
        bool eligible = _running && _audio != null && !_paused && !_wantPause && _reconfigure == null && _restartPending == null
            && !_diagnosing && s?["transicao"]?.GetValue<bool>() == false;
        int? delta = s?["audio_menos_video_ms"]?.GetValue<int>();
        if (!_syncGuard.Observe(delta, eligible, now)) return;
        // Só a captura. Nenhum túnel, envio SRT ou player é fechado, e os parâmetros do encoder continuam os mesmos.
        _restartPending = "tempos de áudio e vídeo da origem afastados por mais de 5 s";
        Log.Info($"[sincronia] origem com áudio menos vídeo em {delta} ms de forma persistente; realinhando a captura sem encerrar a live.");
    }

    /// <summary>Fecha só a captura e abre de novo (refazendo a escolha do monitor e, se o tamanho mudou, do encoder).</summary>
    void RestartCapture(string reason)
    {
        Interlocked.Increment(ref _trocasIniciadas);
        _restarts++;
        // gargalo do PC (não do jogo) é o sinal que a regra do FPS automático exige junto com os quadros novos baixos (Media/FpsDaLive.cs): "encoder aos trancos" vale com uma reabertura;
        // 887a0026 só com duas na validade (o Windows também o gera na troca de modo de vídeo, na tela cheia exclusiva e no UAC, com o host saudável)
        if (reason.StartsWith("encoder aos trancos", StringComparison.Ordinal)) lock (_observeGate) _seguidor.Reabertura();
        else if (_acessoPerdido) lock (_observeGate) _seguidor.AcessoPerdido();
        if (TestStuckAfter >= 0) _testStuckCount++;
        // campo 2026-11-25 (LIV-161): 53 reaberturas deixaram quem assistia parado de 2,4 a 5,5 s (mediana 3,8 s)
        Log.Info($"Reabrindo a captura ({reason}). O amigo vê ~2–5 s parado; o player dele não fecha.");
        if (Telemetria.CaminhoMidia.FalhaDaReabertura(reason) is { } falha)
        {
            var (etapa, motivo) = falha.Motivo == Telemetria.MotivoMidia.ProcessoSaiu
                ? Telemetria.CaminhoMidia.ClassificarFfmpeg(_ultimoErro, false, falha.Etapa, falha.Motivo) : falha;
            _midia.Atual?.Falhou(etapa, motivo, medidas: MedidasDaFalha());
        }
        _midia.Preparar(Telemetria.GatilhoMidia.Reabertura);
        _audio?.Attach(null);
        ContaRealinhamento(reason);
        KillCapture();
        var s = Current!;
        // a troca do vigia para o monitor não vale mais se a janela deixou de cobrir o monitor (mostraria a área de trabalho)
        if (_preferDda == true && s.Source.IsWindow && !WantMonitor(_preferDda, Capture.PreferDda(s.Source), s.Source.CoversMonitorNow())) _preferDda = null;
        // a troca por 887a0026 vale para o monitor onde aconteceu e continua PENDENTE até o gfxcapture abrir de verdade: se esta reabertura
        // ficar no ddagrab (fonte 0x0, teste do encoder falhou), a próxima queda tenta o gfxcapture de novo, sem depender de nova contagem
        bool gfxPorAcesso = QuerGfxcapturePorAcessoPerdido(s.Source);
        string? gfxNaoAbriu = null;
        try
        {
            var (mon, interrompida) = EsperaMonitorVoltar(ref s, gfxPorAcesso);
            // parar, pausar ou trocar a qualidade no meio da espera: o laço cuida disso agora e abre a captura (ou a pausa) do jeito certo
            if (interrompida) return;
            var cap = TrocaPorAcessoPerdido.ProximaCaptura(_preferDda, s.Source.IsWindow, s.Source.IsWindow && s.Source.StillExists(), gfxPorAcesso) switch
            {
                MetodoDaCaptura.Ddagrab => Capture.Dda(mon, s.Preset.Fps, s.Source.ParaLog, _fpsDaCaptura) ?? Capture.For(s.Source, s.Preset.Fps, _fpsDaCaptura),
                MetodoDaCaptura.Janela => Capture.Window(s.Source, s.Preset.Fps),
                // monitor (o monitor que a espera devolveu, já com o identificador novo se o Windows o recriou): o vigia viu o ddagrab quase sem
                // quadros e o gfxcapture do mesmo monitor pegando bem mais, ou o Windows tirou o acesso do ddagrab várias vezes (887a0026)
                MetodoDaCaptura.GfxcaptureMonitor => Capture.Monitor(mon, s.Preset.Fps, s.Source.ParaLog),
                _ => Capture.For(s.Source, s.Preset.Fps, _fpsDaCaptura)
            };
            bool eraDdagrab = CaptureUsed!.Dda;
            bool changed = (cap.Width, cap.Height) != SourceSize || cap.Dda != eraDdagrab;
            // a janela minimizou no meio da reabertura (a captura vê 144x20): fica com a captura e o encoder que funcionavam, e a pausa
            // espera a janela voltar. Testar os 9 encoders aqui gastava ~2,8 s por rodada e encerrava a live (campo 2026-11-23, LIV-138)
            bool hidden = s.Source.IsWindow && JanelaMinimizada.Sumiu(WindowHidden(s), cap.Width, cap.Height);
            // fonte 0x0 (o monitor ainda não voltou mesmo depois da espera): testar os encoders contra ela só gastava ~1,6 s (LIV-141, 2026-11-23)
            bool empty = VoltaDaCaptura.FonteVazia(cap.Width, cap.Height);
            bool keepOld = VoltaDaCaptura.MantemAnterior(changed, s.Source.IsWindow, hidden, cap.Width, cap.Height);
            if (!empty) _vaziaDesde = 0;
            if (keepOld && empty && !hidden)
            {
                // a queda seguinte (o ddagrab antigo com o monitor ainda fora) não conta para "caiu 5 vezes seguidas" por até 10 s: reset do driver
                if (_vaziaDesde == 0)
                {
                    _vaziaDesde = Stopwatch.GetTimestamp();
                    Log.Info($"[captura] a fonte nova veio sem tamanho ({cap.Width}x{cap.Height}, {cap.Name}): a tela ainda não voltou. Não testo o encoder; reabro a captura anterior e espero a tela voltar por até {VoltaDaCaptura.EsperaTotalMs / 1000} s.");
                }
            }
            else if (keepOld)
            {
                // reabre a captura anterior: com a janela minimizada ela cai, e o Loop entrega para a pausa sem contar como queda
                Log.Info(WindowHidden(s)
                    ? $"[captura] a janela está minimizada ({cap.Width}x{cap.Height}); não testo o encoder com ela. A live pausa até a janela voltar."
                    : $"[captura] a captura viu um tamanho pequeno ({cap.Width}x{cap.Height}) com a janela ainda visível; não testo o encoder com ele e reabro a captura anterior.");
            }
            else if (changed)
            {
                var src = (cap.Width, cap.Height);
                var dst = s.Preset.OutputSize(cap.Width, cap.Height);
                Log.Info($"A fonte mudou ({SourceSize.W}x{SourceSize.H} → {cap.Width}x{cap.Height}, {cap.Name}); testando o encoder de novo.");
                s = RefitBitrate(s, dst);
                // o pipeline que já funcionava vai primeiro: sem isso a troca janela ↔ tela cheia retestava todos os encoders (~9 s com a imagem parada; medido em 2026-11-08)
                var antes = Chosen;
                Chosen = ChoosePipeline(s.Encoder, s.Preset, cap, src, dst, Chosen, (cand, linha, demorou) => FalhaNoTeste(s, cap, src, dst, cand, linha, demorou, fatal: false));
                _lembrado = Chosen == antes;
                SourceSize = src; OutSize = dst;
            }
            if (!keepOld) { CaptureUsed = cap; Log.Info($"Captura: {cap}"); }
            // só na passagem do ddagrab para o gfxcapture: depois dela, reabrir o gfxcapture que já estava aberto não é novidade
            if (gfxPorAcesso && eraDdagrab)
            {
                if (!keepOld && cap.Name == "gfxcapture-monitor")
                    Log.Info($"[captura] gfxcapture aberto no monitor {_monitorNome ?? "?"} ({cap.Width}x{cap.Height}): a troca por 887a0026 está feita. Se ele render quase nada e o ddagrab muito mais, o vigia volta ao ddagrab.");
                else gfxNaoAbriu = keepOld && empty
                    ? $"a tela ainda não voltou (a fonte veio {cap.Width}x{cap.Height})"
                    : keepOld ? $"a captura viu um tamanho pequeno ({cap.Width}x{cap.Height})" : $"a captura escolhida foi {cap.Name}";
            }
        }
        catch (Exception e)
        {
            Log.Info("Não consegui refazer a captura com outra configuração; reabrindo a mesma: " + e.Message);
            if (gfxPorAcesso && CaptureUsed is { Dda: true }) gfxNaoAbriu = "deu erro ao refazer a captura: " + e.Message;
        }
        if (gfxNaoAbriu != null)
            Log.Info($"[captura] o gfxcapture ainda não abriu ({gfxNaoAbriu}); reabro a captura anterior e tento o gfxcapture de novo na próxima queda.");
        if (!_running) return; // parou durante o teste do encoder: o Stop já fechou a captura, não abre outra
        StartCapture();
    }

    /// <summary>
    /// A captura do monitor pelo ddagrab acabou de sair sozinha: se foi por <c>887a0026</c> pela 3ª vez em 120 s (regra em <see cref="TrocaPorAcessoPerdido"/>),
    /// a regra decide pelo gfxcapture do mesmo monitor. A decisão vale até a abertura dar certo: <see cref="RestartCapture"/> pergunta a ela
    /// (<see cref="QuerGfxcapturePorAcessoPerdido"/>) a cada reabertura, então uma abertura que ficou no ddagrab (fonte 0x0, encoder) tenta de novo na queda
    /// seguinte. Conta a queda de um ddagrab mesmo que o vigia tenha pedido o gfxcapture: o ddagrab que caiu é o fato. Fora do monitor com ddagrab
    /// (janela, gfxcapture) ou com STREEMU_CAPTURE forçando o método, não faz nada.
    /// </summary>
    void RegistraQuedaPorAcessoPerdido()
    {
        bool monitorNoDdagrab = CaptureUsed?.Dda == true && Current is { Source.IsWindow: false }
            && Environment.GetEnvironmentVariable("STREEMU_CAPTURE") == null;
        bool acessoPerdido = false;
        if (monitorNoDdagrab)
        {
            // o fim do stderr pode chegar um instante depois de o processo sair: sem esperar, a linha do 887a0026 às vezes ainda não foi lida
            try { var p = _ffmpeg; if (p != null) Task.Run(() => p.WaitForExit()).Wait(300); } catch { }
            acessoPerdido = _acessoPerdido;
        }
        if (!_acesso.Registra(DateTime.Now, monitorNoDdagrab, acessoPerdido, ChaveDoMonitorAberto(Current!.Source))) return;
        var (quedas, segundos) = _acesso.UltimaTroca;
        string msg = $"A captura da tela caiu {quedas} vezes em {segundos:0} s (o Windows tirou o acesso do ddagrab, 887a0026). Passando a capturar este monitor pelo gfxcapture; " +
                     "se ele render quase nada e o ddagrab muito mais, volto ao ddagrab.";
        Log.Info("[captura] " + msg);
        lock (_diagnoses) { _diagnoses.Add($"{DateTime.Now:HH:mm:ss} {msg}"); if (_diagnoses.Count > 20) _diagnoses.RemoveAt(0); }
        _staleConfirmed = false;
    }

    /// <summary>A fonte da regra do <c>887a0026</c>: o monitor pelo nome que a última abertura da captura viu (o identificador pode mudar), ou "janela".</summary>
    string ChaveDoMonitorAberto(CaptureSource src) => ChaveDaFonte(src, _monitorNome);

    /// <summary>A próxima abertura desta fonte é pelo gfxcapture por causa do <c>887a0026</c>? Só no monitor onde a troca aconteceu e sem STREEMU_CAPTURE.</summary>
    bool QuerGfxcapturePorAcessoPerdido(CaptureSource src) =>
        !src.IsWindow && _acesso.QuerGfxcapture(ChaveDoMonitorAberto(src)) && Environment.GetEnvironmentVariable("STREEMU_CAPTURE") == null;

    /// <summary>
    /// Devolve o monitor da fonte, esperando até <see cref="VoltaDaCaptura.EsperaMaximaMs"/> o DXGI listá-lo de novo quando o ddagrab acabou de cair
    /// (regra em <see cref="VoltaDaCaptura.EsperaMonitor"/>). Sem isso a reabertura imediata depois de um ACCESS_LOST caía para o gfxcapture 0x0.
    /// </summary>
    (IntPtr Monitor, bool Interrompida) EsperaMonitorVoltar(ref Settings s, bool gfxPorAcessoPerdido)
    {
        var src = s.Source;
        IntPtr Mon() => src.IsWindow ? Display.MonitorOf(src.Handle) : src.Handle;
        (bool Achou, IntPtr Monitor, bool PorNome) Olha(bool registrarFalha) =>
            VoltaDaCaptura.Acha(Display.Outputs(registrarFalha).Select(o => (o.DeviceName, o.Monitor)).ToList(), Mon(), _monitorNome);
        // a troca por 887a0026 também espera: o gfxcapture precisa do monitor válido, e logo depois da queda ele some do DXGI por um instante
        bool caiuNoDdagrab = CaptureUsed?.Dda == true, querDdagrab = VoltaDaCaptura.AguardaMonitor(_preferDda, gfxPorAcessoPerdido);
        var r = Olha(true);
        bool repetindo = _vaziaDesde != 0; // a tela já não voltou numa reabertura anterior: não repete as mesmas linhas no log a cada 1,7 s
        var sw = Stopwatch.StartNew();
        if (VoltaDaCaptura.EsperaMonitor(caiuNoDdagrab, querDdagrab, r.Achou, 0))
        {
            if (!repetindo)
                Log.Info(gfxPorAcessoPerdido
                    ? $"[captura] o monitor ainda não aparece na placa de vídeo; espero até {VoltaDaCaptura.EsperaMaximaMs / 1000.0:0.0} s antes de abrir o gfxcapture (ele precisa do monitor)."
                    : $"[captura] o monitor ainda não aparece na placa de vídeo; espero até {VoltaDaCaptura.EsperaMaximaMs / 1000.0:0.0} s antes de trocar para a captura do Windows (gfxcapture).");
            do
            {
                Thread.Sleep(VoltaDaCaptura.PassoMs);
                if (VoltaDaCaptura.Interrompe(_running, _wantPause != _paused, _reconfigure != null))
                {
                    Log.Info($"[captura] parei de esperar o monitor depois de {sw.ElapsedMilliseconds} ms: " +
                             (!_running ? "a live parou." : _reconfigure != null ? "a qualidade mudou." : "a live entrou ou saiu da pausa."));
                    return (Mon(), true);
                }
                r = Olha(false); // a janela pode ter ido para outro monitor, e o monitor pode voltar com outro identificador
            }
            while (VoltaDaCaptura.EsperaMonitor(caiuNoDdagrab, querDdagrab, r.Achou, sw.ElapsedMilliseconds));
            if (r.Achou) Log.Info($"[captura] o monitor voltou depois de {sw.ElapsedMilliseconds} ms; reabro pelo {(gfxPorAcessoPerdido ? "gfxcapture" : "ddagrab")}.");
            else if (!repetindo) Log.Info(gfxPorAcessoPerdido
                ? $"[captura] o monitor não voltou em {sw.ElapsedMilliseconds} ms; tento o gfxcapture mesmo assim (se vier 0x0, reabro o ddagrab e tento de novo na próxima queda)."
                : $"[captura] o monitor não voltou em {sw.ElapsedMilliseconds} ms; sigo para a captura do Windows (gfxcapture).");
        }
        if (r.Achou) _vaziaDesde = 0;
        if (r.PorNome && !src.IsWindow)
        {
            // fonte "monitor": o Windows recriou o monitor com outro identificador. A fonte passa a usar o novo, senão toda reabertura seguinte
            // desta live esperaria 1,5 s por um identificador que não existe mais (e a trava de foco compararia com o monitor errado)
            Log.Info($"[captura] o monitor {_monitorNome} voltou com outro identificador ({src.Handle.ToInt64()} → {r.Monitor.ToInt64()}); a live passa a usar o novo.");
            s = s with { Source = src.WithHandle(r.Monitor) };
            Current = s;
        }
        return (r.Monitor, false);
    }

    /// <summary>Nome do monitor (<c>\\.\DISPLAY1</c>) na última abertura da captura: reencontra o monitor se o Windows trocar o identificador dele.</summary>
    string? _monitorNome;

    /// <summary>Desde quando (Stopwatch) a reabertura só acha fonte sem tamanho; 0 quando a tela está de volta. Ver <see cref="VoltaDaCaptura.ContaQueda"/>.</summary>
    long _vaziaDesde;

    long? VaziaHaMs => _vaziaDesde == 0 ? null : (long)Stopwatch.GetElapsedTime(_vaziaDesde).TotalMilliseconds;

    /// <summary>
    /// Vigia (teste 0.1.9, num PC do grupo no Cyberpunk): depois de um load a captura do monitor passou a entregar ~2 quadros
    /// novos/s e só voltou ao normal reabrindo. Quando os quadros novos despencam (ver <see cref="ShouldProbe"/>), o diagnóstico abre uma captura
    /// de teste à parte e decide: captura travada (reabre), outro método funciona (troca) ou é o jogo (só avisa).
    /// </summary>
    void Watchdog(int unique, int fps, bool doContador)
    {
        _lastUnique = unique;
        var now = DateTime.Now;
        lock (_recent) { _recent.Enqueue((now, unique, doContador)); while (_recent.Count > 20) _recent.Dequeue(); }
        // jogo fora da frente: ele pode desenhar menos ou parar (minimizado); isso não é captura travada
        // (campo 18:49: o vigia reabriu a captura com o Bloodborne atrás e a transmissão caiu)
        if (_paused || _wantPause) { _stuckSeconds = 0; _lowSeconds = 0; return; }
        if (_inutil.Observar(Environment.TickCount64 / 1000.0, unique))
            Log.Info(_inutil.Desistiu
                ? $"[captura] reabrir não aumentou os quadros ({unique}/s depois); o PC está no limite, não a captura travada. Paro de reabrir e de trocar a captura nesta live. Para ficar liso, escolha 30 FPS."
                : $"[captura] a captura nova também ficou em ~{unique} quadros/s: reabrir não ajudou.");
        if (unique >= fps * 0.75)
        {
            _stuckSeconds = 0; _lowSeconds = 0;
            if (++_healthySeconds >= 10) _backoff = TimeSpan.FromSeconds(10);
            return;
        }
        _healthySeconds = 0;
        // duas reaberturas sem ganho: o limite é do PC, e cada reabertura ainda congela a imagem de quem assiste. Exceção: o gfxcapture da troca por 887a0026 parado
        bool desistiu = _inutil.Desistiu;
        if (desistiu && !TrocaPorAcessoPerdido.SondaMesmoDesistindo(_acesso.NoGfxcapture && CaptureUsed?.Name == "gfxcapture-monitor", unique, fps)) { _stuckSeconds = 0; _lowSeconds = 0; return; }
        // abaixo de 75%: conta como "ruim" até de 30% para cima. Antes só abaixo de 30% contava, e uma captura entregando 20–40 de 60 (a da janela num
        // jogo em tela cheia dá ~17–37/s, campo 2026-11-08 e capture-test de um PC do grupo) nunca passava pela sonda: quem assistia via a live engasgada até o fim
        _lowSeconds++;
        _stuckSeconds = unique >= fps * 0.3 ? 0 : _stuckSeconds + 1;
        // Janela cheia (4 reaberturas do vigia em 10 min, ver ReaberturaInutil): só a reabertura rápida, que age sem conferir, espera. O fluxo segue para a sonda, que só
        // reabre ou troca quando CONFIRMA a trava (as pausas de 1–3 s da LIV-161 voltam sozinhas durante ela), então uma trava de verdade não fica congelada até a janela esvaziar.
        if (!desistiu && _stuckSeconds > 0 && !_diagnosing && _restartPending == null
            && CanFastReopen(_staleConfirmed, _stuckSeconds, (now - _captureStartedAt).TotalSeconds, (now - _fastReopenAt).TotalSeconds, _inutil.NoLimite(Environment.TickCount64 / 1000.0)))
        {
            _fastReopenAt = now;
            string msg = $"a captura caiu de novo para ~{unique} quadros novos/s; nesta live ela já travou e voltou reabrindo, então reabro direto, sem o teste de ~4 s.";
            Log.Info("[captura] " + msg);
            lock (_diagnoses) { _diagnoses.Add($"{now:HH:mm:ss} {msg}"); if (_diagnoses.Count > 20) _diagnoses.RemoveAt(0); }
            RegistrarReaberturaDoVigia(LiveMedianSince(now.AddSeconds(-20)), fps);
            _restartPending = "captura travada de novo";
            return;
        }
        if (!ShouldProbe(_stuckSeconds, _lowSeconds) || _diagnosing || now < _nextDiagnosisAt || (now - _captureStartedAt).TotalSeconds < 4 || _restartPending != null) return;
        _diagnosing = true;
        // lidas aqui, e não na tarefa: se a captura reabrir antes de a tarefa começar, ela julgaria a captura nova pela queda da velha
        int geracao = Volatile.Read(ref _geracaoCaptura), trocas = Volatile.Read(ref _trocasIniciadas);
        _ = Task.Run(() =>
        {
            try { Diagnose(fps, geracao, trocas, desistiu); }
            catch (Exception e) { Log.Info("[captura] diagnóstico falhou: " + e.Message); }
            finally { _diagnosing = false; }
        });
    }

    /// <summary>
    /// Segundos de cada sonda. Eram 3 (com a abertura, ~5 s por sonda e ~10 s quando testava os dois métodos um depois do outro: no Hookshot de um PC do grupo,
    /// 10/11, foram 9,4 s entre a 1ª sonda e a troca). 2 s dão 4 medidas de meio segundo, o bastante para separar ~1/s de ~50/s.
    /// </summary>
    const double ProbeSeconds = 2;

    void Diagnose(int fps, int geracao, int trocas, bool desistiu)
    {
        var s = Current!;
        var cap = CaptureUsed!;
        int fpsCaptura = _fpsDaCaptura; // a sonda do ddagrab alternativo abre no mesmo framerate da captura em uso (LIV-418)
        int before = _lastUnique;
        var ffmpeg = _ffmpeg;
        // A captura que se julga ainda é a que está no ar? Se a live parou, pausou, mudou de configuração, ou se a captura caiu ou já vai reabrir, desiste:
        // pedir outra reabertura pararia a imagem de quem assiste duas vezes
        bool MesmaCaptura() => _running && !_paused && !_wantPause && _reconfigure == null && _restartPending == null
            && Volatile.Read(ref _geracaoCaptura) == geracao && Volatile.Read(ref _trocasIniciadas) == trocas && ffmpeg is { HasExited: false };
        // o outro método (monitor ↔ janela) é testado JUNTO com o atual, e não depois: quando o atual está ruim, a troca sai uns 4 s antes.
        // Janela → monitor só com a janela cobrindo o monitor inteiro (campo 2026-11-10, Spotify em janela num PC do grupo): uma janela parada entrega poucos
        // quadros (e está certo) enquanto o monitor, com outras janelas e o mouse mexendo, entrega muitos; o vigia concluía "a captura da janela travou",
        // trocava para o ddagrab e quem assistia via a ÁREA DE TRABALHO inteira. Num jogo em tela cheia/sem bordas a janela cobre o monitor e a troca segue.
        CaptureSpec? alt = null;
        string note = "";
        // a captura da live é o gfxcapture do monitor que a troca por 887a0026 abriu: é nela que a regra da volta ao ddagrab olha
        bool capturaDaTroca = !s.Source.IsWindow && cap.Name == "gfxcapture-monitor" && _acesso.NoGfxcapture;
        if (s.Source.IsWindow && s.Source.StillExists())
        {
            if (cap.CapturesMonitor) alt = Capture.Window(s.Source, fps);
            else if (s.Source.CoversMonitorNow()) alt = Capture.Dda(Display.MonitorOf(s.Source.Handle), fps, s.Source.ParaLog, fpsCaptura);
            else note = " A janela não cobre o monitor inteiro: não troco para a captura do monitor (mostraria a área de trabalho).";
        }
        else if (!s.Source.IsWindow)
        {
            // Monitor escolhido na aba Telas: o outro método é a outra captura do MESMO monitor (a imagem é a mesma, então trocar nunca mostra outra coisa).
            // Antes não havia alternativa e o vigia concluía "o jogo manda pouco" com o RoR2 rodando liso (2026-11-12: gfxcapture do monitor a ~1/s).
            alt = cap.Dda ? Capture.Monitor(s.Source.Handle, fps, s.Source.ParaLog) : Capture.Dda(s.Source.Handle, fps, s.Source.ParaLog, fpsCaptura);
            if (alt != null && alt.Name == cap.Name) alt = null; // cor avançada: o Dda devolve o próprio gfxcapture
            // o Windows já tirou a tela do ddagrab várias vezes (LIV-151) e a live está no gfxcapture por causa disso: o ddagrab só volta pela regra de
            // PodeVoltar (gfxcapture quase parado e ddagrab bem melhor); senão a live vai e volta e cada troca congela a imagem.
            // Com a troca ainda pendente (a captura é o ddagrab) não há o que medir no gfxcapture e a sonda do vigia nem testa o ddagrab.
            if (alt is { Dda: true } && !_acesso.PermiteDdagrab && !capturaDaTroca)
            {
                alt = null;
                note = " Não volto ao ddagrab: o Windows já tirou o acesso a ele várias vezes (887a0026).";
            }
        }
        var probeStart = DateTime.Now;
        var altProbe = alt != null ? Task.Run(() => Capture.Probe(alt, ProbeSeconds)) : null;
        double probe = Capture.Probe(cap, ProbeSeconds);
        if (!MesmaCaptura()) return;
        int now = LiveMedianSince(probeStart);
        string msg;
        // só é "travada" se a da transmissão AINDA estiver lá embaixo e a nova pegar bem mais
        // (sem isso, uma área de trabalho que parou e voltou a mexer durante a sonda virava reabertura à toa)
        bool voltou = Recovered(fps, now);
        bool travada = !voltou && IsStale(fps, now, probe);
        // o mesmo método numa captura nova também pega pouco: o outro método já foi testado junto
        double altFps = !voltou && !travada && altProbe != null ? altProbe.GetAwaiter().GetResult() : -1;
        if (!MesmaCaptura()) return; // a espera pela outra sonda também leva segundos
        // o vigia já desistiu de reabrir e a parada passou durante a sonda (a live voltou ao ritmo do PC, mesmo abaixo dos 75%): reabrir agora seria a
        // reabertura em série que a desistência evita (2026-11-22). Só a live ainda abaixo do piso segue
        if (desistiu && !TrocaPorAcessoPerdido.SondaMesmoDesistindo(capturaDaTroca, now, fps)) { _nextDiagnosisAt = DateTime.Now + _backoff; return; }
        int? monitorHz = Display.RefreshHz(s.Source.IsWindow ? Display.MonitorOf(s.Source.Handle) : s.Source.Handle) ?? _monitorHz;
        int pedido = Math.Max(fps, fpsCaptura);
        bool impossivel = !voltou && (SondaImpossivel(probe, monitorHz, pedido) || SondaImpossivel(altFps, monitorHz, pedido));
        long impossivelAntes = Interlocked.Exchange(ref _sondaImpossivelEm, impossivel ? Environment.TickCount64 : 0);
        bool descarta = DescartaSonda(impossivel, impossivelAntes == 0 ? null : (Environment.TickCount64 - impossivelAntes) / 1000.0);
        if (voltou)
            msg = $"a captura caiu para ~{before} quadros novos/s e voltou sozinha ({now}/s).";
        else if (descarta)
        {
            msg = $"a sonda contou mais quadros do que a tela consegue mostrar (~{Math.Max(probe, altFps):0}/s num monitor de {monitorHz} Hz): as linhas do ffmpeg chegaram juntas. Não reabro nem troco; confiro de novo em 5 s.";
            _nextDiagnosisAt = DateTime.Now.AddSeconds(5);
        }
        else if (travada)
        {
            // houve silêncio do contador durante a sonda ou logo antes: pode ter sido a leitura atrasada, então espera medidas de verdade antes de congelar a imagem de quem assiste
            int medianaDepois = 0;
            bool voltouDepois = false;
            if (Interlocked.Read(ref _semLeituraEm) >= probeStart.AddSeconds(-3).Ticks)
            {
                var inicio = DateTime.Now;
                for (var espera = Stopwatch.StartNew(); ; Thread.Sleep(100))
                {
                    if (!MesmaCaptura()) return;
                    (DateTime At, int Unique)[] doContador;
                    lock (_recent) doContador = _recent.Where(x => x.DoContador).Select(x => (x.At, x.Unique)).ToArray();
                    var medidos = MedidasNoRitmo(doContador, probeStart);
                    long reaberto = Interlocked.Read(ref _contadorReabertoEm);
                    voltouDepois = VoltouDepoisDoSilencio(fps, medidos.Select(x => x.Unique), out medianaDepois)
                        && ContadorServeDeProva(reaberto == 0 ? null : new DateTime(reaberto), probeStart);
                    // duas medidas boas depois da sonda já decidem; 3 s é o limite (a primeira linha depois de uma rajada pode vir colada e não contar)
                    if (voltouDepois || medidos.Count(x => x.At >= inicio) >= 2 || espera.ElapsedMilliseconds >= 3000) break;
                }
            }
            if (voltouDepois)
                msg = $"a captura caiu para ~{before} quadros novos/s e voltou sozinha ({medianaDepois}/s).";
            else
            {
                msg = $"a captura TRAVOU: o jogo está mandando ~{probe:0} quadros/s, mas a captura da transmissão recebe só ~{now}/s (acontece depois de load/troca de modo do jogo). Reabrindo a captura.";
                _staleConfirmed = true;
                Schedule("captura travada");
            }
        }
        else
        {
            // as sondas levam ~3 s: confere de novo se a janela ainda cobre o monitor (o jogo pode ter saído da tela cheia no meio)
            // fonte monitor: as duas capturas são do monitor inteiro, então "a janela cobre o monitor" não se aplica
            bool sameImage = !s.Source.IsWindow || (alt?.CapturesMonitor == true && s.Source.CoversMonitorNow());
            bool trocar = alt != null && ShouldSwitchMethod(fps, probe, altFps, alt.CapturesMonitor, sameImage);
            // gfxcapture da troca por 887a0026 → ddagrab: só abaixo do piso; acima dele o gfxcapture, mesmo ruim, fica
            bool voltaAoDdagrab = trocar && alt!.Dda && capturaDaTroca;
            bool fica = voltaAoDdagrab && !_acesso.PodeVoltar(true, fps, probe, now, altFps);
            if (trocar && !fica)
            {
                if (voltaAoDdagrab)
                {
                    _acesso.Volta(DateTime.Now);
                    var espera = _acesso.Espera;
                    msg = $"o gfxcapture (que entrou no lugar do ddagrab por causa do 887a0026) entrega só ~{Math.Max(probe, now):0} quadros/s e o ddagrab ~{altFps:0}/s. " +
                          "Volto ao ddagrab; se o Windows tirar a tela dele várias vezes de novo, " +
                          (espera > TimeSpan.Zero ? $"só tento o gfxcapture outra vez daqui a {espera.TotalMinutes:0} min (ele durou pouco)." : "tento o gfxcapture outra vez.");
                }
                else
                    msg = $"pelo {cap.Name} chegam só ~{probe:0} quadros/s, mas pelo {alt!.Name} chegam ~{altFps:0}/s. Trocando a captura para {alt.Name}" +
                          (s.Source.IsWindow ? $" (e da próxima vez {s.Source.ProcessName} já abre por ela)." : ".");
                _preferDda = alt!.Dda;
                _staleConfirmed = false;
                RememberCaptureMethod(s.Source, monitor: alt.Dda);
                Schedule($"trocando para {alt.Name}");
            }
            else if (fica)
            {
                // o ddagrab pega mais, mas o gfxcapture não está tão ruim a ponto de valer a volta (e o ddagrab que cai com 887a0026 congela ~2,3 s a cada queda)
                _staleConfirmed = false;
                msg = $"o gfxcapture entrega ~{Math.Max(probe, now):0} quadros/s e o ddagrab ~{altFps:0}/s, mas só volto ao ddagrab abaixo de " +
                      $"{Math.Min(TrocaPorAcessoPerdido.PisoGfxcapture, fps * 0.3):0}/s (ele perdeu o acesso à tela várias vezes, 887a0026). A transmissão segue e confiro de novo em {_backoff.TotalSeconds:0} s.";
                _nextDiagnosisAt = DateTime.Now + _backoff;
                _backoff = NextBackoff(_backoff, probe, fps);
            }
            else
            {
                // é o jogo mandando pouco (load, menu): a próxima queda passa pela sonda de novo, sem reabrir direto
                _staleConfirmed = false;
                double best = Math.Max(probe, altFps);
                msg = $"o próprio jogo está mandando poucos quadros agora (~{best:0}/s numa captura nova): tela de carregamento, menu parado ou GPU a 100%. " +
                      $"Nada para reabrir; a transmissão segue e confiro de novo em {_backoff.TotalSeconds:0} s." + note;
                _nextDiagnosisAt = DateTime.Now + _backoff;
                _backoff = NextBackoff(_backoff, best, fps);
            }
        }
        Log.Info("[captura] " + msg);
        lock (_diagnoses) { _diagnoses.Add($"{DateTime.Now:HH:mm:ss} {msg}"); if (_diagnoses.Count > 20) _diagnoses.RemoveAt(0); }
    }

    /// <summary>
    /// O diagnóstico troca de método (janela ↔ monitor)? Só quando o outro método pega bem mais quadros E, se o outro é o monitor, a janela cobre o monitor
    /// inteiro. Sem a segunda condição, um app em janela parado (Spotify) virava "captura travada" e a transmissão passava a mostrar a área de trabalho.
    /// </summary>
    /// <summary>
    /// Hora de passar pela sonda? 2 s quase parada (abaixo de 30%; eram 3 s) ou 6 s engasgada (abaixo de 75%). Cada segundo a mais aqui é um segundo de
    /// slideshow para quem assiste na PRIMEIRA live: a troca de método acontece com a live rodando e o player de quem assiste não fecha, então não
    /// tem por que esperar a pessoa parar e abrir de novo.
    /// </summary>
    internal static bool ShouldProbe(int stuckSeconds, int lowSeconds) => stuckSeconds >= 2 || lowSeconds >= 6;

    /// <summary>
    /// A live se recuperou sozinha durante a sonda? Pela mediana do que ela recebeu nesses ~3 s, e só se voltou a 75% (o mesmo "saudável" do vigia).
    /// Antes era o último segundo acima de 30%: numa live de 2026-11-12 (captura do monitor a ~1/s) um único segundo de 44/s, quando uma janela
    /// apareceu por cima, virou "voltou sozinha" e a sonda seguinte só veio depois.
    /// </summary>
    internal static bool Recovered(int fps, int liveMedian) => liveMedian >= fps * 0.75;

    /// <summary>
    /// Espera até a próxima sonda depois de "é o jogo mandando pouco". Quase parado (load, menu) costuma passar logo: no máximo 20 s entre sondas. Um jogo
    /// estável abaixo da meta (GPU a 100% dando 35–45 de 60) é o ritmo dele de verdade: aí espaça até 60 s para a sonda não pesar na placa a live inteira.
    /// Antes era sempre até 60 s, e numa live de 2026-11-12 foram 5 min de ~1/s com sondas a cada 10, 20, 40 e 60 s.
    /// </summary>
    internal static TimeSpan NextBackoff(TimeSpan current, double bestProbe, int fps) =>
        TimeSpan.FromSeconds(Math.Min(bestProbe >= fps * 0.3 ? 60 : 20, current.TotalSeconds * 2));

    /// <summary>
    /// A captura da live travou (uma nova do mesmo método pega bem mais)? Era "2x o que a live recebe", o que numa live engasgada a ~35/s pedia 70 de 60
    /// e nunca reabria. Com a mediana da live (não um segundo só), 1,5x basta, o mesmo critério da troca de método.
    /// </summary>
    internal static bool IsStale(int fps, int liveMedian, double probe) => probe >= fps * 0.6 && probe >= Math.Max(1, liveMedian) * 1.5;

    /// <summary>Mediana dos quadros novos/s que a live recebeu desde <paramref name="since"/> (o último segundo, se nada foi medido nesse tempo).</summary>
    int LiveMedianSince(DateTime since)
    {
        int[] v;
        lock (_recent) v = _recent.Where(x => x.At >= since).Select(x => x.Unique).OrderBy(x => x).ToArray();
        return v.Length == 0 ? _lastUnique : v[v.Length / 2];
    }

    internal static bool ShouldSwitchMethod(int fps, double probe, double altFps, bool altCapturesMonitor, bool windowCoversMonitor) =>
        (!altCapturesMonitor || windowCoversMonitor) && TrocaPorAcessoPerdido.OutroPegaBemMais(fps, probe, altFps);

    /// <summary>
    /// Reabre na hora, sem sonda? Só depois de o diagnóstico já ter visto, NESTA live e neste método, a captura travar enquanto uma nova pegava (o jogo
    /// mandando ~49/s, a live recebendo 0–16/s). Motivo (PC do grupo, Hookshot, 10/11): a captura da janela travou 3 vezes em 4 min e cada vez levou ~8 s
    /// (3 s caída + ~5 s de sonda) até reabrir, e reabrir resolvia sempre. Com <see cref="SegundosParadaParaReabrirDireto"/> s caída já reabre; no máximo uma vez a cada 30 s,
    /// para um trecho do jogo com poucos quadros de verdade (load) não virar reabertura em série. Se depois disso continuar caída, a sonda volta a decidir.
    /// </summary>
    internal static bool CanFastReopen(bool staleConfirmed, int stuckSeconds, double secondsSinceCaptureStart, double secondsSinceLastFastReopen, bool windowFull = false) =>
        staleConfirmed && stuckSeconds >= SegundosParadaParaReabrirDireto && secondsSinceCaptureStart >= 3 && secondsSinceLastFastReopen >= 30 && !windowFull;

    /// <summary>
    /// Segundos parada (abaixo de 30% do FPS) até a reabertura direta. Eram 2. Campo 2026-11-25 (LIV-161, gfxcapture no monitor): a captura ficou sem quadros novos
    /// em 126 períodos, 54 de 1 s, 27 de 2 s, 38 de 3 s, 4 de 4 s, 2 de 5 s e 1 de 6 s; quase todos voltavam sozinhos em 1–3 s, e cada reabertura congelava a imagem
    /// de quem assiste por 2,4–5,5 s: o vigia trocava uma pausa que passaria sozinha por um congelamento maior. Com 4 s só reabre o que não volta logo.
    /// </summary>
    internal const int SegundosParadaParaReabrirDireto = 4;

    void Schedule(string reason)
    {
        // depois de reabrir, espera um pouco antes de diagnosticar de novo; se continuar travando, espera mais, até 20 s (era até 60: numa live de
        // 12/11, depois de duas reaberturas a sonda seguinte disse "confiro de novo em 40 s" e a live ficou ruim até o fim, 35 s depois)
        _nextDiagnosisAt = DateTime.Now + _backoff;
        _backoff = TimeSpan.FromSeconds(Math.Min(20, _backoff.TotalSeconds * 2));
        // a sonda (que chega aqui) NÃO é barrada pelo limite por janela, de propósito: ela só chega aqui depois de confirmar a trava ou a troca de método (ver ReaberturaInutil);
        // a reabertura dela só entra na contagem da janela
        RegistrarReaberturaDoVigia(LiveMedianSince(DateTime.Now.AddSeconds(-20)), Current?.Preset.Fps ?? 60);
        _restartPending = reason;
    }

    /// <summary>
    /// Registra uma reabertura DO VIGIA (captura travada, troca de método) para o julgamento de ganho e para o limite por janela. A do ffmpeg que morreu
    /// (<c>RestartCapture</c> pelo laço) não passa por aqui: ela tem que continuar sempre, senão a live para.
    /// </summary>
    void RegistrarReaberturaDoVigia(double medianaAntes, int fps)
    {
        if (_inutil.Reabriu(Environment.TickCount64 / 1000.0, medianaAntes, fps)) AvisarLimiteDeReaberturas();
    }

    /// <summary>Uma vez cada vez que a janela enche (quem chama só avisa quando <see cref="ReaberturaInutil.ContarReabertura"/> devolve true).</summary>
    void AvisarLimiteDeReaberturas()
    {
        double agora = Environment.TickCount64 / 1000.0;
        int minutos = Math.Max(1, (int)Math.Round(_inutil.SegundosDaJanela(agora) / 60));
        Log.Info($"[captura] o vigia reabriu a captura {_inutil.ReaberturasRecentes(agora)} vezes em {minutos} min e cada reabertura congela a imagem de quem assiste; " +
                 $"a reabertura rápida e a do encoder aos trancos param até a mais antiga sair dos últimos {ReaberturaInutil.JanelaSegundos / 60:0} min (a sonda segue conferindo; o limite parece ser do PC ou do jogo).");
    }

    /// <summary>O motivo não pode começar com "encoder aos trancos": a regra do FPS automático leria um engasgo passageiro como gargalo do PC e desceria o FPS da live.</summary>
    internal const string MotivoRelogioPerdido = "relógio do áudio perdido";
    internal const string MotivoImagemRepetida = "imagem repetida com a captura em dia";
    /// <summary>A reabertura que o host atendeu a pedido de espectador (spec 049, fase B). Também não começa com "encoder aos trancos": não é gargalo do PC.</summary>
    internal const string MotivoPedidoDoEspectador = "pedido do espectador";
    const string MotivoTrancos = "encoder aos trancos";

    /// <summary>
    /// O relógio do áudio perdeu tempo no meio da live (<see cref="LiveAudioPacer.TirarRelogioPerdido"/>): daí em diante o ffmpeg segura o vídeo esperando o som e
    /// repete quadros (~1 FPS) até a captura reabrir. Reabre já, sem esperar o vigia, que via a captura em dia e demorava. Também decide a reabertura pela imagem
    /// presa que a medida viu (<see cref="ObservarImagemPresa"/>): as duas dividem a mesma espera. Thread do laço.
    /// </summary>
    void ConferirRelogioDoAudio()
    {
        var atendidos = AtenderPedidosDosEspectadores();
        var motivo = DecidirReaberturaDoLaco();
        if (atendidos != null) ResponderPedidosDosEspectadores(atendidos, motivo);
    }

    /// <summary>
    /// Decide os <c>travou_aqui</c> enfileirados (thread do laço): os números do host são lidos aqui (o detector e o anel do encoder, sob o <c>_observeGate</c>) e o pedido que a regra
    /// aceita entra no <see cref="PedidoDeRealinhamento"/>, que o <see cref="DecidirReaberturaDoLaco"/> libera quando a espera de 30/60 s deixar. Nulo se não havia pedido.
    /// </summary>
    List<(string Espectador, string Sessao, RespostaDoPedido Resposta, NumerosDoHost Numeros)>? AtenderPedidosDosEspectadores()
    {
        if (_pedidosDeConserto.IsEmpty) return null;
        List<(string, string, RespostaDoPedido, NumerosDoHost)>? feitos = null;
        long ms = Environment.TickCount64;
        while (_pedidosDeConserto.TryDequeue(out var p))
        {
            int target = Current?.Preset.Fps ?? 60;
            bool suspeita, trancos;
            lock (_observeGate) { suspeita = _detectorPreso.Suspeita; trancos = EncoderStutters(_outRing, target); }
            var numeros = new NumerosDoHost(RelogioPerdeuRecente(Volatile.Read(ref _relogioPerdeuEm), ms), suspeita, trancos);
            var r = _decisaoDosPedidos.Receber(p.Espectador, ms, _running, numeros);
            if (!r.Aceito) continue;
            if (r.Decisao != DecisaoDoPedido.SemSinal && !_paused && !_wantPause && _reconfigure == null) _pedido.PedirDoEspectador();
            (feitos ??= new()).Add((p.Espectador, p.Sessao, r, numeros));
        }
        return feitos;
    }

    /// <summary>Responde a cada pedido aceito (reabrindo, esperando ou sem sinal) e registra o <c>conserto_pedido</c>, sem id do espectador. Nunca lança para o laço.</summary>
    void ResponderPedidosDosEspectadores(List<(string Espectador, string Sessao, RespostaDoPedido Resposta, NumerosDoHost Numeros)> atendidos, MotivoDeReabertura motivo)
    {
        double agora = Environment.TickCount64 / 1000.0;
        bool guardado = _pedido.Pendente;
        foreach (var (espectador, sessao, r, n) in atendidos)
        {
            try
            {
                var acao = PedidosDosEspectadores.AcaoDaResposta(r.Decisao, reabreAgora: motivo != MotivoDeReabertura.Nenhum, pedidoGuardado: guardado);
                double resta = acao == AcaoDoHost.Esperando ? Math.Round(_realinhamento.RestanteS(agora, _inutil.NoLimite(agora)), 1) : 0;
                Log.Info($"[captura] um espectador pediu conserto (travou_aqui): {PedidosDosEspectadores.Codigo(r.Decisao)}; resposta {PedidosDosEspectadores.Codigo(acao)}.");
                Telemetria.CaminhoMidia.ConsertoPedido(new System.Text.Json.Nodes.JsonObject
                {
                    ["lado"] = Telemetria.CaminhoMidia.Host, ["decisao"] = PedidosDosEspectadores.Codigo(r.Decisao), ["acao"] = PedidosDosEspectadores.Codigo(acao),
                    ["relogio_perdido_recente"] = n.RelogioPerdidoRecente, ["imagem_suspeita"] = n.ImagemSuspeita, ["trancos"] = n.Trancos,
                    ["espera_restante_s"] = resta, ["pedidos_na_janela"] = r.PedidosNaJanela,
                });
                ConsertoRespondido?.Invoke(espectador, sessao, acao);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { Log.Info($"[aviso] Captura: a resposta ao pedido de conserto falhou ({e.GetType().Name})."); }
        }
    }

    /// <summary>A decisão de reabrir que já existia (relógio perdido, imagem presa) mais o pedido do espectador. Devolve o motivo que mandou reabrir agora, ou <see cref="MotivoDeReabertura.Nenhum"/>.</summary>
    MotivoDeReabertura DecidirReaberturaDoLaco()
    {
        double agora = Environment.TickCount64 / 1000.0;
        if (_audio?.TirarRelogioPerdido() == true) { _pedido.Pedir(); Volatile.Write(ref _relogioPerdeuEm, Math.Max(1, Environment.TickCount64)); }
        string? presa = _imagemPresa; // a medida apaga isto quando a imagem volta sozinha: aí não há o que reabrir
        if (!_pedido.Pendente && presa == null) return MotivoDeReabertura.Nenhum;
        // a tela de pausa é outro ffmpeg: a volta dela já abre uma captura nova, alinhada
        if (_paused || _wantPause || _reconfigure != null) { _pedido.Apagar(); return MotivoDeReabertura.Nenhum; }
        // Negado (a espera de 30 s ainda não acabou), o pedido FICA, com ou sem sensor: apagá-lo aqui deixava a imagem presa até o detector disparar (live 38jiznJMe7, a segunda
        // perda veio 23 s depois da primeira reabertura). Só some se a imagem provar que está boa (PedidoDeRealinhamento.SegundoMedido) ou se a captura for outra.
        // Decidir e apagar o pedido é um passo só, dentro do lock dele: a thread da medida pode entregar o 10º segundo bom entre os dois.
        bool livre = _running && _restartPending == null && !_diagnosing && _ffmpeg is not null and not { HasExited: true };
        var motivo = _pedido.Decidir(_realinhamento, agora, _inutil.NoLimite(agora), presa != null, livre);
        if (motivo == MotivoDeReabertura.Nenhum) return motivo;
        bool relogio = motivo == MotivoDeReabertura.RelogioPerdido;
        if (_inutil.ContarReabertura(agora)) AvisarLimiteDeReaberturas();
        string msg = relogio
            ? "o PC engasgou e o som da live perdeu tempo em relação ao vídeo; assim quem assiste veria a imagem quase parada. Reabrindo a captura para realinhar."
            : motivo == MotivoDeReabertura.PedidoDoEspectador
                ? "quem assiste pediu conserto e o PC confirmou (ou dois amigos pediram); a imagem pode estar quase parada para eles. Reabrindo a captura para realinhar."
                : $"a captura está em dia, mas a live repete quadros e quem assiste vê a imagem quase parada (saindo por segundo, com os repetidos entre parênteses: {presa}). Reabrindo a captura para realinhar.";
        Log.Info("[captura] " + msg);
        lock (_diagnoses) { _diagnoses.Add($"{DateTime.Now:HH:mm:ss} {msg}"); if (_diagnoses.Count > 20) _diagnoses.RemoveAt(0); }
        _restartPending = relogio ? MotivoRelogioPerdido : motivo == MotivoDeReabertura.PedidoDoEspectador ? MotivoPedidoDoEspectador : MotivoImagemRepetida;
        return motivo;
    }

    /// <summary>
    /// A captura vai reabrir por um dos dois motivos nossos, venha o pedido do laço ou dos trancos: conta na espera e limpa a regra do FPS automático, em que o engasgo
    /// deixou segundos com saída 0. Num lugar só, na reabertura de verdade: no pedido, um que chegasse pela thread da medida entre duas linhas do laço não contava.
    /// </summary>
    void ContaRealinhamento(string reason)
    {
        if (reason is not (MotivoRelogioPerdido or MotivoImagemRepetida or MotivoPedidoDoEspectador)) return;
        _realinhamento.Pediu(Environment.TickCount64 / 1000.0);
        _pedido.Reabriu(porImagem: reason == MotivoImagemRepetida); // venha o motivo do laço ou do vigia dos trancos: a espera seguinte depende dele
        lock (_observeGate) _seguidor.LimparJanela(); // só a janela: os 887a0026 e as reaberturas já contados seguem valendo como gargalo
    }

    /// <summary>
    /// O segundo entra no detector? A sonda de diagnóstico (<paramref name="sondando"/>, o <c>_diagnosing</c>) NÃO tira o segundo, de propósito: o <see cref="ConferirRelogioDoAudio"/>
    /// já não reabre durante ela, e zerar o detector aqui com o <see cref="ServeAoSeguidor"/> seguindo contando esses segundos zerados como gargalo descia o FPS até o fim da
    /// live (revisão 2026-12-10). O parâmetro existe só para o <c>VigiaCheck</c> travar essa regra.
    /// </summary>
    internal static bool SegundoServeAoDetector(string medida, bool temSensor, bool pausado, bool reconfigurando, bool reaberturaPendente, bool sondando, double segundosDesdeACaptura) =>
        medida == "sensor" && temSensor && !pausado && !reconfigurando && !reaberturaPendente && segundosDesdeACaptura >= 6;

    /// <summary>
    /// Um segundo medido: guarda quantos quadros saíram repetidos e alimenta o <see cref="DetectorDeVideoPreso"/>. Só com o sensor, que conta os quadros novos por
    /// fora (sem ele, "novos" já é saída menos repetidos e não há com o que comparar). Não reabre nada: quem decide é o laço. Chamado com o <c>_observeGate</c>.
    /// </summary>
    void ObservarImagemPresa(DateTime now, long unique, int fps, string medida)
    {
        var delta = _session is { } sessao ? _deltaQuadros.Tirar(sessao) : null;
        RepetidosNoSegundo = delta?.Repetidos;
        if (!SegundoServeAoDetector(medida, _sensor != null, _paused || _wantPause, _reconfigure != null, _restartPending != null, _diagnosing, (now - _captureStartedAt).TotalSeconds))
        {
            _detectorPreso.Zerar(); _imagemPresa = null;
            return;
        }
        if (delta is not { } d) return; // sem de onde contar este segundo (sessão nova): não diz nada
        // só vários segundos bons seguidos descartam o pedido de reabertura que espera a vez (um isolado não: presa, a live solta rajadas boas)
        _pedido.SegundoMedido(Environment.TickCount64 / 1000.0, PedidoDeRealinhamento.SegundoBom((int)Math.Clamp(unique, 0, 100000), d.Saindo, d.Repetidos, fps));
        _imagemPresa = _detectorPreso.Observar((int)Math.Clamp(unique, 0, 100000), d.Saindo, d.Repetidos, fps) ? _detectorPreso.Serie : null;
    }

    // ------------------------------------------------------------------ comandos

    internal static string? VideoFilter(Pipeline p, (int W, int H) src, (int W, int H) dst)
    {
        bool scale = src != dst;
        string fmt = p.Encoder == "libx264" ? "yuv420p" : "nv12";
        return p.Path switch
        {
            // O h264_qsv não negocia formato com a textura BGRA crua (o candidato sempre falhava no Intel). Mapeado para o QSV e convertido por vpp_qsv
            // para NV12, ele codifica na GPU com as cores certas (medido 2026-12-05, UHD/Iris, 1080p60: 150 fps; o MF na GPU dava 74 fps e trocava R e B).
            // Faixa e matriz explícitas: sem elas o vpp_qsv converte em BT.709 mas o vídeo sai sem dizer a matriz, e o player lê como BT.601
            // (vermelho puro da captura real, ddagrab e gfxcapture: (239,16,15); com limited + bt709, (253,0,0), igual ao caminho pela CPU).
            Path.Gpu => p.Encoder == "h264_qsv" ? "hwmap=derive_device=qsv,format=qsv,vpp_qsv=format=nv12:out_range=limited:out_color_matrix=bt709" : null,
            // o AMF recusava a textura da captura (erro 18: outro dispositivo D3D11); mapeando para AMF ele usa o mesmo
            Path.AmfMap => scale ? $"hwmap=derive_device=amf,vpp_amf=w={dst.W}:h={dst.H}:format=nv12" : "hwmap=derive_device=amf",
            Path.AmfVpp => $"vpp_amf=w={dst.W}:h={dst.H}:format=nv12",
            _ => scale
                ? $"hwdownload,format=bgra,scale={dst.W}:{dst.H}:flags=fast_bilinear,format={fmt}"
                : $"hwdownload,format=bgra,format={fmt}"
        };
    }

    /// <summary>Preset com o bitrate que cabe na saída (ver <see cref="Preset.ForOutput"/>); registra no log quando muda.</summary>
    Settings FitBitrateToOutput(Settings s)
    {
        var fitted = s.Preset.ForOutput(OutSize.W, OutSize.H);
        if (fitted.Kbps == s.Preset.Kbps) return s;
        Log.Info($"Bitrate ajustado: o preset {s.Preset.Name} pede {s.Preset.Kbps} kbps, mas a imagem sai em {OutSize.W}x{OutSize.H} (a fonte é {SourceSize.W}x{SourceSize.H}); uso {fitted.Kbps} kbps.");
        return s with { Preset = fitted };
    }

    /// <summary>
    /// Recalcula o bitrate a partir do preset que o usuário pediu, não do já reduzido: a janela 720p baixa o preset 1080p60 de 8000 para 3500 kbps e, quando o jogo
    /// vai para tela cheia 1080p, a imagem de 1080p60 saía com 3500 kbps (campo 2026-11-09, PC do grupo: stream borrada depois da troca janela → tela cheia).
    /// </summary>
    Settings RefitBitrate(Settings s, (int W, int H) dst)
    {
        var wanted = (_requestedPreset ?? s.Preset).ForOutput(dst.W, dst.H);
        if (wanted.Kbps == s.Preset.Kbps) return s;
        Log.Info($"Bitrate ajustado: a imagem agora sai em {dst.W}x{dst.H}; {s.Preset.Kbps} → {wanted.Kbps} kbps.");
        s = s with { Preset = wanted };
        Current = s;
        return s;
    }

    /// <summary>
    /// As placas de vídeo do PC ("Nome (driver X)"), ligadas na carga do app ao <c>SystemInfo.Gpus</c> (<c>Ui/LigacaoDoNucleo.cs</c>): a leitura é por WMI, que só
    /// passa pelo <c>Perfil.Wmi</c> (regra 9) e fica no app; o envio vai para uma biblioteca sem WinForms nem System.Management.
    /// Sem ninguém ligar: lista vazia, que o <see cref="HasAmdGpu"/> trata como "não sei" (mantém o AMF), e o <c>MemoryKey</c> fica sem a placa
    /// (o caminho lembrado deixa de separar PCs/placas): quem hospedar o núcleo fora deste app precisa ligar a fonte.
    /// </summary>
    public static Func<IReadOnlyCollection<string>> FonteDasPlacas { get; set; } = Array.Empty<string>;

    static string MemoryKey(Settings s, CaptureSpec cap) =>
        $"{string.Join("+", FonteDasPlacas())}|{(cap.Dda ? "dda" : "wgc")}|{cap.Width}x{cap.Height}->{s.Preset.OutputSize(cap.Width, cap.Height).W}x{s.Preset.OutputSize(cap.Width, cap.Height).H}@{s.Preset.Fps}|{s.Encoder}";

    static string FormatPipeline(Pipeline p) => $"{p.Encoder}|{p.Path}";

    static Pipeline? ParsePipeline(string? text)
    {
        var parts = text?.Split('|');
        return parts is { Length: 2 } && Enum.TryParse<Path>(parts[1], out var path) ? new Pipeline(parts[0], path) : null;
    }

    /// <summary>Argumentos do encoder. O filtro de vídeo não entra aqui: vai em <see cref="CaptureSpec.Args"/>.</summary>
    internal static List<string> EncoderArgs(Pipeline p, Preset preset, bool cfr = true)
    {
        string k = preset.Kbps + "k", half = (preset.Kbps / 2) + "k", gop = (preset.Fps * 2).ToString();
        var a = new List<string>();
        switch (p.Encoder)
        {
            case "h264_nvenc":
                a.AddRange(new[] { "-c:v", "h264_nvenc", "-preset", "p4", "-tune", "ll", "-rc", "cbr", "-zerolatency", "1" });
                break;
            case "h264_amf":
                // Medido na RX 6750 XT (PSNR por quadro, 20 s de 1080p60, docs/DESCOBERTAS.md 2026-11-09): com "speed" + buffer
                // de 0,5 s o quadro I (~240 KB) esvazia o buffer e os P seguintes saem em blocos (-10 dB nos 5 quadros depois
                // do IDR, a cada 2 s = a "pulsação" que todos veem). "balanced" + vbaq + buffer de 1 s + teto de tamanho do
                // quadro I corta essa queda para ~3,5 dB com o mesmo bitrate e a mesma velocidade de codificação.
                a.AddRange(new[] { "-c:v", "h264_amf", "-usage", "ultralowlatency", "-quality", "balanced", "-rc", "cbr",
                    "-vbaq", "true", "-max_au_size", (preset.Kbps * 150).ToString() });
                break;
            case "h264_qsv":
                a.AddRange(new[] { "-c:v", "h264_qsv", "-preset", "veryfast", "-low_power", "0" });
                break;
            case "h264_mf":
                // encoder do próprio Windows (Media Foundation): usa o hardware da placa (AMD/Intel/NVIDIA)
                // e aceita a textura da captura direto, sem precisar de Adrenalin
                a.AddRange(new[] { "-c:v", "h264_mf", "-hw_encoding", "1", "-scenario", "display_remoting", "-rate_control", "cbr" });
                break;
            default:
                a.AddRange(new[] { "-c:v", "libx264", "-preset", "veryfast", "-tune", "zerolatency" });
                break;
        }
        string buffer = p.Encoder == "h264_amf" ? k : half;   // AMF: 1 s de buffer (ver o comentário do case acima)
        a.AddRange(new[] { "-b:v", k, "-maxrate", k, "-bufsize", buffer, "-g", gop, "-bf", "0" });
        // A captura só entrega quadro quando a tela muda: fps constante + quadro-chave a cada 2 s,
        // senão a imagem congela no amigo quando a tela fica parada ou se perde um pacote.
        if (cfr) a.AddRange(new[] { "-fps_mode", "cfr", "-r", preset.Fps.ToString() });
        else a.AddRange(new[] { "-fps_mode", "passthrough" });
        a.AddRange(new[] { "-force_key_frames", "expr:gte(t,n_forced*2)" });
        if (p.Encoder == "h264_nvenc") a.AddRange(new[] { "-forced-idr", "1" });
        // Sem isso o h264_amf gera UM único IDR (o primeiro): os quadros-chave seguintes saem como quadros I comuns, sem
        // SPS/PPS, e quem entra depois do início (segundo player, reabertura, player que abre alguns segundos depois)
        // nunca consegue decodificar: o ffplay toca só o áudio e não abre a janela ("non-existing PPS 0 referenced").
        // Medido na RX 6750 XT em 8 s de vídeo: 1 IDR sem a opção, 4 IDR (cada um com SPS/PPS) com ela.
        if (p.Encoder == "h264_amf") a.AddRange(new[] { "-forced_idr", "1" });
        // O h264_qsv tem o mesmo defeito: sem -forced_idr os quadros-chave forçados saem como I comuns e só o primeiro é IDR.
        // Notebook do grupo (UHD 620, 720p30, 10/11): o envio de cada espectador espera o próximo quadro-chave (TsPipe) e ele
        // nunca veio; 4 tentativas de assistir terminaram com o ffplay desistindo do SRT em 10 s ("I/O error").
        if (p.Encoder == "h264_qsv") a.AddRange(new[] { "-forced_idr", "1" });
        return a;
    }

    /// <summary>Só a instância do sandbox de dev (mesmas travas do resto do sandbox) e com <c>STREEMU_TEST_TOM=1</c>: live sem áudio capturado ganha um tom de 440 Hz.</summary>
    static bool TomDeTeste => Environment.GetEnvironmentVariable("STREEMU_TEST_TOM") == "1" && Environment.GetEnvironmentVariable("STREEMU_TEST_SANDBOX") == "1"
        && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STREEMU_TEST_DIR"));

    /// <summary>Captura + encoder; o mpegts sai pelo stdout para o <see cref="TsPipe"/>.</summary>
    internal List<string> CaptureArgs(Settings s, CaptureSpec cap, Pipeline p, bool withAudio)
    {
        var a = new List<string> { "-hide_banner", "-loglevel", "warning", "-stats", "-stats_period", "1" };
        var outputs = new List<string>();
        int audioInput = cap.Args(VideoFilter(p, SourceSize, OutSize), a, outputs);
        bool tom = !withAudio && TomDeTeste; // o sandbox transmite sem som: o tom sintético prova o áudio de ponta a ponta sem captar o PC de ninguém
        if (withAudio) a.AddRange(AudioInputArgs());
        else if (tom) a.AddRange(new[] { "-re", "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000" });
        a.AddRange(outputs);
        if (withAudio || tom) a.AddRange(new[] { "-map", $"{audioInput}:a:0" });
        a.AddRange(EncoderArgs(p, s.Preset));
        if (withAudio || tom) a.AddRange(AudioEncoderArgs());
        if (tom) a.AddRange(new[] { "-ac", "2" });
        a.AddRange(new[] { "-f", "mpegts", "-flush_packets", "1", "-muxdelay", "0", "-muxpreload", "0", "pipe:1" });
        return a;
    }

    /// <summary>
    /// Envio: copia o TS para o mesmo SRT. Capture/pausa usam um relógio comum (ContinueMediaClock); copyts preserva esse relógio.
    /// O corretor global dts_delta_threshold alternava o deslocamento entre áudio e vídeo após uma descontinuidade de apenas um deles:
    /// no ensaio de 13/11 continuou corrigindo a cada pacote mesmo com a origem já recuperada; dois players terminaram ~860 ms fora.
    /// copyts + start_at_zero recuperou os dois sem reabrir nada. Não recodifica ou muda o conteúdo dos streams.
    /// </summary>
    internal static List<string> SrtArgs(Settings s, int port, string pass)
    {
        Tools.PassphraseHint = pass;
        long latencyUs = s.LatencyMs * 1000L;
        return new List<string> { "-hide_banner", "-loglevel", "warning", "-nostats", "-copyts", "-start_at_zero",
            "-fflags", "+nobuffer", "-probesize", "500000", "-analyzeduration", "500000", "-f", "mpegts", "-i", "pipe:0",
            "-map", "0", "-c", "copy",
            "-f", "mpegts", "-flush_packets", "1", "-muxdelay", "0", "-muxpreload", "0",
            $"srt://127.0.0.1:{port}?mode=listener&latency={latencyUs}&passphrase={pass}&pbkeylen=16&transtype=live&pkt_size=1316" };
    }

    /// <summary>
    /// O som do <see cref="AudioPump"/> pelo stdin. Em WAV com -max_size 3840 (10 ms) quando o ffmpeg aceita: o PCM cru (-f f32le) entra em pacotes
    /// de 4.096 amostras (85 ms) e o som saía da live em rajadas, ~100 ms sem som a cada 2 s no celular (2026-11-21; ver <see cref="Tools.WavAudioInput"/>).
    /// O cabeçalho WAV é escrito pelo <see cref="AudioPump.BeginPipe"/>.
    /// </summary>
    internal static string[] AudioInputArgs() => Tools.InputQueueArgs.Concat(new[] { "-probesize", "32", "-analyzeduration", "0", "-fflags", "nobuffer" })
        .Concat(Tools.WavAudioInput
            ? new[] { "-f", "wav", "-ignore_length", "1", "-max_size", (AudioPump.BytesPerSecond / 100).ToString() }
            : new[] { "-f", "f32le", "-ar", AudioPump.SampleRate.ToString(), "-ac", AudioPump.Channels.ToString() })
        .Concat(new[] { "-i", "pipe:0" }).ToArray();

    /// <summary>
    /// Limitador antes do Opus: o jogo passa de 0 dBFS nos golpes (o <see cref="AudioPump"/> agora entrega em float, sem cortar) e o Opus
    /// colado no teto ainda devolve picos acima de 1,0, que o ffplay de quem assiste corta ao tocar em 16 bits: era o grave estourando na live
    /// de um PC do grupo (Dragon's Dogma 2). limit 0,89 ≈ −1 dB de folga; level=0 porque o padrão (auto level) aumenta tudo de volta até o teto.
    /// attack 5 ms: com 1 ms o grave de 55 Hz distorce no próprio limitador. Medido (golpe simulado com pico +6,8 dBFS, Opus 128k): antes
    /// 4.021 amostras acima de 1,0 depois de decodificar; com o limitador nenhuma, pico −0,7 dBFS e o grave tão limpo quanto a origem.
    /// Sem golpe acima do teto o som sai igual. Custo: ~0,05% de um núcleo; atrasa o áudio ~5 ms. Não passa pela placa de vídeo.
    /// </summary>
    internal static string[] AudioEncoderArgs() => new[] { "-af", AudioFilter(),
        "-c:a", "libopus", "-b:a", "128k", "-application", "lowdelay", "-frame_duration", "10" };

    /// <summary>
    /// Antes do limitador, um compressor só abaixo de 120 Hz. Certos golpes do Dragon's Dogma 2 (live de 12/11) trazem um
    /// subgrave mono de ~60 Hz uns 40 dB acima do grave normal do jogo, e o "Alcance dinâmico" do jogo não muda isso (medido em Amplo
    /// e em Pequeno). Quem transmite ouve fraco (o fone dele quase não toca 60 Hz, ou o Windows comprime depois do ponto da captura);
    /// quem assiste sobe o volume para ouvir o jogo e o impacto estoura o fone. Medido no som do player de quem assistia: nos impactos
    /// o subgrave cai ~9 dB (até 11) e o resto quase não muda (−0,6 dB); fora deles, 0,0 dB. O limiar é fixo: num jogo com grave forte e
    /// volume alto ele também segura um pouco o grave fora dos impactos. Custo ~0,2% de um núcleo; não passa pela placa de vídeo.
    /// STREEMU_GRAVE=antigo tira o compressor (para comparar o antes e o depois); STREEMU_GRAVE=leve volta ao limiar de −26 dB que valia até 13/11.
    /// O limiar é −36 dB porque, na captura do DD2 de 13/11 (origem, sem clipping: pico 0,42), os −26 dB mal agiam (mediana −0,1 dB nos
    /// 151 impactos, −2,1 dB nos 15 mais fortes); com −36 dB os 15 mais fortes caem 6,7 dB e o grave de música/ambiente, 1,3 a 1,5 dB.
    /// Não está provado que isso resolve o estouro para quem assiste (falta medir o lado do player). Ver docs/DESCOBERTAS.md.
    /// </summary>
    internal static string AudioFilter()
    {
        const string limiter = "alimiter=limit=0.89:attack=5:release=50:level=0";
        string modo = Environment.GetEnvironmentVariable("STREEMU_GRAVE") ?? "";
        if (modo == "antigo") return limiter;
        int limiarDb = modo == "leve" ? -26 : -36;
        return $"acrossover=split=120:order=4th[lo][hi];[lo]acompressor=threshold={limiarDb}dB:ratio=4:attack=10:release=250:knee=6[loc];"
            + "[loc][hi]amix=inputs=2:normalize=0," + limiter;
    }

    /// <summary>Alguma placa AMD no PC? (nome da placa como o Windows lista). "Não sei" conta como sim, para não esconder o AMF:
    /// lista vazia ou só com "desconhecida: ..." (desde o #536 o SystemInfo.Gpus(), via <see cref="FonteDasPlacas"/>, devolve isso quando o WMI passa de 10 s ou falha,
    /// e o erro fica no cache até reabrir o app; sem isso, um PC AMD com WMI lento perdia o AMF em todas as lives da sessão).
    /// Errar para o sim custa só os ~2,4 s do teste do AMF num PC sem AMD; o AMF que não abre cai sozinho no teste.</summary>
    internal static bool HasAmdGpu(IReadOnlyCollection<string> gpus) =>
        gpus.All(g => g.StartsWith("desconhecida:", StringComparison.Ordinal))
        || gpus.Any(g => g.Contains("AMD", StringComparison.OrdinalIgnoreCase) || g.Contains("Radeon", StringComparison.OrdinalIgnoreCase));

    /// <summary>TODAS as placas do PC são Intel? (lista não vazia e todo nome com "Intel"). É o único cenário medido da troca de vermelho e azul do MF
    /// (2026-12-05); "não sei" (lista vazia, "desconhecida: ...", Microsoft Basic Display), NVIDIA ou AMD na lista contam como NÃO e deixam a ordem de antes.</summary>
    internal static bool SoIntel(IReadOnlyCollection<string> gpus) =>
        gpus.Count > 0 && gpus.All(g => !g.StartsWith("desconhecida:", StringComparison.Ordinal) && g.Contains("Intel", StringComparison.OrdinalIgnoreCase));

    /// <summary>Os pipelines que o <see cref="ChoosePipeline"/> testa, em ordem (sem ffmpeg: dá para conferir no --vigia-check).</summary>
    internal static List<Pipeline> Candidatos(EncoderChoice choice, bool scale, bool temAmd, bool soIntel)
    {
        var encoders = choice switch
        {
            EncoderChoice.Nvenc => new[] { "h264_nvenc" },
            EncoderChoice.Amf => new[] { "h264_amf" },
            EncoderChoice.Qsv => new[] { "h264_qsv" },
            EncoderChoice.X264 => new[] { "libx264" },
            EncoderChoice.Mf => new[] { "h264_mf" },
            _ => new[] { "h264_nvenc", "h264_amf", "h264_mf", "h264_qsv", "libx264" }
        };
        bool auto = choice == EncoderChoice.Auto;
        // Sem placa AMD o AMF nem abre ("amfrt64.dll failed to open"): os dois testes dele custavam ~2,4 s no começo de cada live
        // (PC do grupo, RTX 5070, 12/11, com redução 3440x1440 → 2580x1080, em que os caminhos do AMF vêm antes do NVENC).
        if (auto && !temAmd) encoders = encoders.Where(e => e != "h264_amf").ToArray();
        // Primeiro todos os caminhos que deixam o quadro na GPU (de todos os encoders), depois os que copiam para a CPU:
        // numa AMD do grupo a cópia para a CPU travava em ~47 fps, então Media Foundation na GPU vem antes dela.
        // Só no cenário medido, PC em que todas as placas são Intel: o MF na GPU lê a textura BGRA com vermelho e azul trocados (campo e medida de
        // 2026-12-05: quadro 0xFF0000 saía azul) e ainda é mais lento que o QSV (74 contra 150 fps a 1080p60), então sai da lista.
        // Qualquer outro caso (Intel + NVIDIA, Intel + AMD, NVIDIA só, AMD só, placa desconhecida) fica na ordem de antes, que não foi medida:
        // na NVIDIA o MF tem cor certa e 60 fps e é o que sobra quando o NVENC não abre (notebook UHD 620 + MX150, driver Intel de 2020: o MF na GPU
        // andava a 30–60/s sem queixa de cor, e o vpp_qsv desse driver não foi medido). Quem escolhe "Media Foundation" na mão continua com ele.
        bool semMfGpu = auto && soIntel && !temAmd;
        var candidates = new List<Pipeline>();
        foreach (var enc in encoders)
        {
            if (enc == "h264_amf") { candidates.Add(new Pipeline(enc, Path.AmfMap)); if (scale) candidates.Add(new Pipeline(enc, Path.AmfVpp)); }
            if (!scale && enc != "libx264" && !(enc == "h264_mf" && semMfGpu)) candidates.Add(new Pipeline(enc, Path.Gpu));
        }
        foreach (var enc in encoders)
            if (enc != "h264_mf" || encoders.Length == 1) candidates.Add(new Pipeline(enc, Path.Cpu));
        return candidates;
    }

    /// <summary>Testa encoders/caminhos em ordem e fica com o primeiro que codifica de verdade alguns quadros desta fonte.</summary>
    /// <param name="aoFalhar">Só observa (telemetria): o candidato que reprovou, a última linha do ffmpeg e se demorou demais; nulo no fim, quando nenhum passou.</param>
    internal static Pipeline ChoosePipeline(EncoderChoice choice, Preset preset, CaptureSpec cap, (int W, int H) src, (int W, int H) dst, Pipeline? remembered = null,
        Action<Pipeline?, string?, bool>? aoFalhar = null)
    {
        bool scale = src != dst;
        var gpus = choice == EncoderChoice.Auto ? FonteDasPlacas() : null;
        var candidates = Candidatos(choice, scale, gpus == null || HasAmdGpu(gpus), gpus != null && SoIntel(gpus));
        // um pipeline lembrado que a lista não tem mais (h264_mf|Gpu num PC só com placa Intel, de antes do 2026-12-05) não casa no Remove e some sozinho
        if (remembered != null && candidates.Remove(remembered))
        {
            candidates.Insert(0, remembered);
            Log.Info($"Tentando primeiro o pipeline que funcionou da última vez: {remembered}.");
        }
        var errors = new List<string>();
        foreach (var p in candidates)
        {
            var args = new List<string> { "-hide_banner", "-loglevel", "error" };
            var outputs = new List<string>();
            cap.Args(VideoFilter(p, src, dst), args, outputs);
            args.AddRange(outputs);
            args.AddRange(EncoderArgs(p, preset));
            args.AddRange(new[] { "-frames:v", "3", "-f", "null", "-" });
            var lines = new List<string>();
            using var proc = Tools.Start(Tools.Ffmpeg, args, "teste-encoder", redirectStdin: false, onStderr: l => { lock (lines) lines.Add(l); });
            bool exited = proc.WaitForExit(8000);
            if (!exited) Tools.KillQuietly(proc);
            proc.WaitForExit(1000);
            if (exited && proc.ExitCode == 0) { Log.Info($"Encoder OK: {p}"); return p; }
            string? last;
            lock (lines) last = lines.LastOrDefault(l => !string.IsNullOrWhiteSpace(l));
            string why = last ?? (exited ? $"código {proc.ExitCode}" : "demorou demais (a janela está minimizada?)");
            errors.Add($"{p}: {why}");
            Log.Info($"Encoder falhou: {p}: {why}");
            try { aoFalhar?.Invoke(p, last, !exited); } catch { }
        }
        try { aoFalhar?.Invoke(null, null, false); } catch { }
        throw new InvalidOperationException("nenhum encoder funcionou com essa fonte. " + string.Join(" | ", errors));
    }

    public void Dispose() => Stop();
}

/// <summary>Cores da tela "Transmissão pausada": fundo, barrinha de destaque, título e legenda (ver <see cref="StreamSender.PauseColorsSource"/>).</summary>
public sealed record PauseColors(Color Fundo, Color Destaque, Color Titulo, Color Legenda)
{
    /// <summary>
    /// Quando ninguém liga as cores (teste de captura, testes sem janela): os valores do tema escuro (Util/ThemePalette.cs, Dark: SurfaceInput, Accent, Text,
    /// TextMuted), que era o que esses caminhos pegavam quando o envio lia o tema direto (sem janela o tema nunca sai do escuro). Copiados aqui para o envio
    /// não depender da interface; se a paleta escura mudar, atualize junto.
    /// </summary>
    public static readonly PauseColors Padrao = new(
        Color.FromArgb(0x25, 0x21, 0x3A), Color.FromArgb(0x7C, 0x62, 0xDC), Color.FromArgb(0xF4, 0xF0, 0xFA), Color.FromArgb(0xC5, 0xBA, 0xDB));
}

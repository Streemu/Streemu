using Streemu.Media;
using Streemu.Net;
using Streemu.Ui.Multistream;
using Streemu.Util;

namespace Streemu.Ui;

/// <summary>
/// Barra de controles do player (mudo, volume, qualidade, tela cheia, fechar) sobre a janela do ffplay.
/// O ffplay desenha com a placa e não aceita ser filho de outra janela (plano 002, spike), então a barra é uma janela
/// à parte, DONA da dele (some e minimiza junto, nunca fica atrás) e sem roubar o foco (o teclado do ffplay, como F e Esc,
/// continua funcionando). Ela fica por cima do fim do vídeo, só aparece com o mouse mexendo sobre ele (ou com a roda e o M) e some depois de 2 s parado.
/// Uso: <c>PlayerOverlay.ShowFor(viewer, () =&gt; "1080p 60 FPS", () =&gt; RosterEntry.FromWatchers(room, streamerId, watcherIds));</c> logo depois de <c>viewer.Start(...)</c>.
/// </summary>
public sealed class PlayerOverlay : Form
{
    const int BarHeightAt96Dpi = 44;
    const int WsExNoActivate = 0x08000000, WsExToolWindow = 0x80;
    const string GlyphVolume = UiGlyphs.Volume, GlyphMuted = UiGlyphs.Muted, GlyphFullscreen = UiGlyphs.Fullscreen, GlyphClose = UiGlyphs.Close;
    const string GlyphSmall = UiGlyphs.SmallWindow, GlyphNormal = UiGlyphs.NormalWindow;
    /// <summary>
    /// Sair da tela cheia usa o \u00EDcone de recolher (E73F), n\u00E3o o de expandir: com o mesmo desenho nos dois estados, a \u00FAnica sa\u00EDda da tela cheia do palco
    /// parecia "entrar de novo" (avalia\u00E7\u00E3o da Tela 16, 13/11). O texto vai na dica e no nome acess\u00EDvel, porque o glifo sozinho n\u00E3o diz nada.
    /// </summary>
    const string GlyphExitFullscreen = UiGlyphs.ExitFullscreen;
    /// <summary>Spec 002 (B5): os controles somem 2 s depois do último movimento do mouse.</summary>
    static readonly TimeSpan HideAfter = TimeSpan.FromSeconds(2);

    readonly Viewer _viewer;
    readonly Func<string> _quality;
    readonly Func<IReadOnlyList<RosterEntry>> _people;
    readonly RosterStrip _roster = new() { BackColor = Theme.SurfaceInput, Margin = Padding.Empty };
    readonly FlowLayoutPanel _center = Zone(), _right = Zone();
    readonly RosterPopup _popup = new();
    readonly System.Windows.Forms.Timer _tick = new() { Interval = 100 };
    readonly Button _mute = IconButton(GlyphVolume), _fullscreen = IconButton(GlyphFullscreen), _close = IconButton(GlyphClose), _mini = IconButton(GlyphSmall);
    readonly Button _emphasis = new() { Text = "Destacar", FlatStyle = FlatStyle.Flat, BackColor = Theme.SurfaceInput, ForeColor = Theme.Text, Cursor = Cursors.Hand, TabStop = false, Margin = new Padding(2, 6, 2, 0), Font = UiTypography.Create(UiTypography.Caption), Visible = false };
    readonly ToolTip _tip = new() { InitialDelay = 300 };
    readonly IMiniPlayerStore? _store;
    readonly Action<string>? _notify;
    readonly PlayerInput _input;
    readonly IDisposable _hotkey;
    readonly PlayerStage? _stage;
    readonly Button _liveButton = IconButton(UiGlyphs.Sidebar);
    /// <summary>Bandeira vermelha "Denunciar esta live" (spec 029, E3): desenhada em vetor (o Segoe MDL2 não tem bandeira cheia), só com um <see cref="ReportHook"/>.</summary>
    readonly Button _report = IconButton("");
    /// <summary>
    /// Botão de conserto (spec 049): a chave inglesa que ressincroniza e, se não adianta, reabre o player. O glifo é desenhado por <see cref="PaintRepair"/> (gira enquanto conserta) e o resultado
    /// é contado pelo próprio ícone (visto verde, chave âmbar, tremido; a frase só na dica e no nome acessível): nenhum texto na barra, então nada se move. Cada player
    /// (inclusive cada tile do multistream) tem o seu e age só na live dele.
    /// </summary>
    readonly Button _fix = IconButton("");
    float _fixAngle;
    // O estado (não a cor): a cor é resolvida do Theme na hora de pintar, senão a troca de tema deixaria a chave com a cor do tema antigo.
    bool _fixActive, _fixWasActive;
    ResultadoDoConserto? _fixResult;
    long _fixSince;
    readonly ReportHook? _reportHook;
    bool _reportAvailable = true, _reportHover;
    readonly LiveHeaderOverlay _header = new(); // com uma live só no palco: cabeçalho por cima do vídeo, que some junto com a barra
    /// <summary>
    /// O aviso de qualidade desta live (rede ruim ou reconectando): uma pílula por player, presa ao canto de cima à direita do vídeo DELE e que NÃO some com a barra.
    /// Cada player tem o seu avaliador e a sua leitura da ligação dele (<see cref="QualityFeed"/>); sem leitura (a prévia da própria live) não há aviso.
    /// </summary>
    readonly QualityPillOverlay _pill = new();
    readonly QualityFeed? _feed;
    readonly QualidadeDaLive? _qualidade;
    readonly System.Windows.Forms.Timer? _qualityTimer;
    long _qualityAtMs;
    /// <summary>Teste (STREEMU_TEST_PANEL=1): abre o painel "Ao vivo agora" sozinho assim que o vídeo aparece.</summary>
    bool _openPanelForTest = Environment.GetEnvironmentVariable("STREEMU_TEST_PANEL") == "1";
    IntPtr _focusBack, _focusBackFromWindow;
    bool _small;
    IntPtr _topmostFor, _shapedFor;
    bool _smallByReopen;
    Rectangle? _normalBounds, _smallRect;
    Point _dragFrom, _dragWindowFrom;
    bool _dragging, _dragMoved;
    readonly VolumeSlider _volume = new() { Width = 110, Height = 32, Margin = new Padding(4, 6, 4, 0), TabStop = false }; // sem foco: o teclado continua com o ffplay
    readonly Label _percent = Caption(58), _badge = Caption(0);
    IntPtr _owner;
    bool? _fullscreenShown;
    Point _lastCursor;
    DateTime _lastMove = DateTime.MinValue;

    /// <summary>
    /// A denúncia desta live, entregue por quem sabe de quem ela é (o <c>MainForm</c>): <see cref="Target"/> diz grupo e live (nulo = não dá agora), <see cref="Open"/> abre a janela
    /// e entrega a função que tira a imagem (nulo se não há player para capturar; só é chamada depois do Enviar) e <see cref="Notice"/> mostra um aviso curto SEM escrever no log
    /// (spec 029, 15.16: o <c>notify</c> normal loga tudo que mostra).
    /// </summary>
    public sealed record ReportHook(Func<DenunciaAlvo?> Target, Action<DenunciaAlvo, Func<byte[]?>?> Open, Action<string> Notice);

    /// <summary>
    /// De onde vem a leitura de rede do aviso de qualidade desta live: <see cref="Read"/> devolve os totais do túnel da ligação DELA (lido a cada ~2 s na thread da tela)
    /// e <see cref="Label"/> é o id da ligação, que vai no log para separar as lives. Uma por player: nunca divida entre lives.
    /// </summary>
    public sealed record QualityFeed(Func<LeituraDeRede> Read, string Label);

    /// <summary>Cria a barra para este player; ela se fecha sozinha quando o player fecha. <paramref name="report"/> liga o botão de denunciar (a prévia da própria live não tem); <paramref name="feed"/> liga o aviso de qualidade.</summary>
    public static PlayerOverlay ShowFor(Viewer viewer, Func<string> quality, Func<IReadOnlyList<RosterEntry>> people, IMiniPlayerStore? mini = null, Action<string>? notify = null, PlayerStage? stage = null, ReportHook? report = null, QualityFeed? feed = null)
    {
        var overlay = new PlayerOverlay(viewer, quality, people, mini, notify, stage, report, feed);
        // Defesa extra: o FormClosed já para o relógio; parar antes do Close, na thread da tela, só estreita a janela em que um tick roda sobre o overlay em descarte (a guarda do OnTick é a proteção de fato).
        viewer.Exited += () => { if (overlay.IsHandleCreated && !overlay.IsDisposed) overlay.BeginInvoke(() => { overlay._tick.Stop(); overlay.Close(); }); };
        return overlay;
    }

    PlayerOverlay(Viewer viewer, Func<string> quality, Func<IReadOnlyList<RosterEntry>> people, IMiniPlayerStore? mini, Action<string>? notify, PlayerStage? stage, ReportHook? report, QualityFeed? feed)
    {
        _feed = feed;
        _reportHook = report;
        _store = mini;
        _notify = notify;
        _stage = stage;
        _viewer = viewer;
        viewer.HzDoMonitor = hwnd => Display.RefreshHz(Display.MonitorOf(hwnd)); // a vigia do player compara os descartes com o que este monitor consegue mostrar
        _input = new PlayerInput(viewer.Audio, () => Cursor.Position, () => viewer.Window.TryGetBounds(out var b) ? b : null,
                                 p => _popup.Visible && _popup.Bounds.Contains(p), // sobre a lista de pessoas a roda é dela
                                 () => [viewer.Window.Handle, IsHandleCreated ? Handle : IntPtr.Zero, _header.Handle, _pill.Handle]);
        _quality = quality;
        _people = people;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.SurfaceInput;
        Opacity = 0.93;
        BuildLayout();
        WireEvents();
        _hotkey = PlayerHotkey.Attach(ToggleSmallFromHotkey, text => { Log.Info(text); notify?.Invoke(text); });
        _ = Handle; // cria a janela escondida: o relógio roda sem ela aparecer
        _tick.Start();
        if (feed != null)
        {
            _qualidade = new QualidadeDaLive(Log.Info, feed.Label);
            _qualidade.Mudou += _pill.Present;
            _qualityAtMs = Environment.TickCount64;
            _qualityTimer = new System.Windows.Forms.Timer { Interval = QualitySampleMs };
            if (Environment.GetEnvironmentVariable("STREEMU_TEST_AVISO_QUALIDADE") == "1") StartQualityShowcase();
            else _qualityTimer.Tick += (_, _) => SampleQuality();
            _qualityTimer.Start();
        }
    }

    static int _showcaseCount;

    /// <summary>Vitrine de teste (<c>STREEMU_TEST_AVISO_QUALIDADE=1</c>): a pílula passa pelos estados do aviso a cada 4 s, cada player começando num estado diferente, para ver o desenho sem perda de rede de verdade.</summary>
    void StartQualityShowcase()
    {
        ResultadoDaQualidade[] estados = [
            AvaliadorDeQualidade.Exemplo(NivelDaQualidade.Alerta, CausaDaQualidade.Rede, EstadoDoAviso.Alerta),
            AvaliadorDeQualidade.Exemplo(NivelDaQualidade.Ruim, CausaDaQualidade.Rede, EstadoDoAviso.Ruim),
            AvaliadorDeQualidade.Exemplo(NivelDaQualidade.Ruim, CausaDaQualidade.Reconectando, EstadoDoAviso.Ruim),
            AvaliadorDeQualidade.Exemplo(NivelDaQualidade.Ruim, CausaDaQualidade.Aparelho, EstadoDoAviso.Ruim, playerTravado: 1),
            AvaliadorDeQualidade.Exemplo(NivelDaQualidade.Ruim, CausaDaQualidade.Aparelho, EstadoDoAviso.Ruim, playerTravado: 2),
            AvaliadorDeQualidade.Exemplo(NivelDaQualidade.Bom, CausaDaQualidade.Nenhuma, EstadoDoAviso.Normalizado),
            AvaliadorDeQualidade.Exemplo(NivelDaQualidade.Bom, CausaDaQualidade.Nenhuma, EstadoDoAviso.Bom) ];
        int i = Interlocked.Increment(ref _showcaseCount) - 1, passo = 0;
        _qualityTimer!.Tick += (_, _) => { if (++passo % 2 == 0) _pill.Present(estados[i++ % estados.Length]); };
        _pill.Present(estados[i++ % estados.Length]);
    }

    /// <summary>De quanto em quanto tempo a qualidade da live é amostrada (a janela das contas do <see cref="AvaliadorDeQualidade"/>: 2 s, como no Android).</summary>
    const int QualitySampleMs = 2000;

    /// <summary>
    /// Uma amostra de 2 s desta live: o túnel da ligação dela (conectado, bytes, pacotes recebidos e perdidos, ida e volta) e o player dela (rodando, já com vídeo,
    /// pacotes que o SRT desistiu de esperar). Reabrir o player (janela pequena, volta para a CPU) zera o avaliador, que só volta a medir quando a imagem volta.
    /// </summary>
    void SampleQuality()
    {
        if (_qualidade == null || _feed == null) return;
        long now = Environment.TickCount64;
        double seconds = Math.Clamp((now - _qualityAtMs) / 1000.0, 0.5, 10);
        _qualityAtMs = now;
        _viewer.FpsAnunciado = PlayerPorFps.FpsDaQualidade(_quality()); // plano B da vigia do player quando o mpv não mede o fps do fluxo
        _qualidade.Passo(new LeituraDeQualidade(_feed.Read(), _viewer.Running && !_viewer.Reopening, _viewer.VideoSeen, _viewer.SrtDiscarded,
            _viewer.PlayerTravado, _viewer.PlayerDesistiu), seconds);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WsExNoActivate | WsExToolWindow;
            return cp;
        }
    }

    static Button IconButton(string glyph) => new()
    {
        Text = glyph, Font = UiTypography.CreateSymbols(UiTypography.Symbol), Width = 40, Height = 32, FlatStyle = FlatStyle.Flat,
        BackColor = Theme.SurfaceInput, ForeColor = Theme.Text, Cursor = Cursors.Hand, Margin = new Padding(2, 6, 2, 0), TabStop = false,
    };

    static Label Caption(int width) => new()
    {
        AutoSize = false, Width = width, Height = 32, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.TextMuted,
        Font = UiTypography.Create(UiTypography.Caption), Margin = new Padding(4, 6, 4, 0),
    };

    void BuildLayout()
    {
        // tamanhos em pixels de 96 DPI viram pixels reais (a barra abre em monitores com escala de 125% a 200%)
        foreach (var b in new[] { _mute, _fullscreen, _close, _mini, _liveButton, _report, _fix }) { b.Width = LogicalToDeviceUnits(40); b.Height = LogicalToDeviceUnits(32); }
        _volume.Width = LogicalToDeviceUnits(110); _volume.Height = LogicalToDeviceUnits(32);
        _percent.Width = LogicalToDeviceUnits(52); _badge.Width = LogicalToDeviceUnits(150);
        _percent.Height = _badge.Height = LogicalToDeviceUnits(32);
        _mute.FlatAppearance.BorderSize = _fullscreen.FlatAppearance.BorderSize = _close.FlatAppearance.BorderSize = _mini.FlatAppearance.BorderSize = _liveButton.FlatAppearance.BorderSize = _report.FlatAppearance.BorderSize = _fix.FlatAppearance.BorderSize = 0;
        // só ícones, com o texto na dica (pedido de 2026-11-16: "Barra", "Tela cheia" e "Sair da live" escritos poluíam a barra); sair continua vermelho
        _close.ForeColor = Theme.Error;
        _close.FlatAppearance.MouseOverBackColor = Theme.Error;
        _close.MouseEnter += (_, _) => _close.ForeColor = Theme.AccentText;
        _close.MouseLeave += (_, _) => _close.ForeColor = Theme.Error;
        Describe(_mini, MiniTip);
        Describe(_close, _viewer.IsPreview ? "Fechar a prévia" : "Parar de assistir esta live");
        Describe(_liveButton, "Mostrar ou esconder a barra lateral");
        // bandeira vermelha, como o "sair": no mouse por cima o fundo fica vermelho e o desenho branco; a prévia da própria live (sem dono para denunciar) não tem o botão
        _report.Visible = _reportHook != null && !_viewer.IsPreview;
        _report.FlatAppearance.MouseOverBackColor = Theme.Error;
        _report.MouseEnter += (_, _) => { _reportHover = true; _report.Invalidate(); };
        _report.MouseLeave += (_, _) => { _reportHover = false; _report.Invalidate(); };
        _report.Paint += (_, e) => PaintFlag(e.Graphics);
        Describe(_report, "Denunciar esta live");
        // a chave inglesa só na live de outra pessoa: a prévia da própria live não tem o que consertar do lado de quem assiste
        _fix.Visible = !_viewer.IsPreview;
        _fix.Paint += (_, e) => PaintRepair(e.Graphics);
        Describe(_fix, RepairTip);
        _volume.AccessibleName = "Volume";
        _volume.BackColor = Theme.SurfaceInput;
        _right.Padding = new Padding(0, 0, LogicalToDeviceUnits(8), 0);
        // a prévia da própria live é sem som (o jogo já toca no PC): sem mudo nem volume
        _center.Controls.AddRange(_viewer.IsPreview ? new Control[] { _badge } : new Control[] { _mute, _volume, _percent, _badge });
        _liveButton.Visible = _stage != null;
        _emphasis.Width = LogicalToDeviceUnits(80); _emphasis.Height = LogicalToDeviceUnits(32); _emphasis.FlatAppearance.BorderSize = 0;
        _right.Controls.AddRange(new Control[] { _emphasis, _liveButton, _mini, _fullscreen, _fix, _report, _close });
        Controls.AddRange(new Control[] { _roster, _center, _right });
        RefreshAudio();
        RefreshFullscreen();
        LayoutZones();
    }

    /// <summary>Dica e nome acessível do mesmo texto: os botões de ícone não têm rótulo visível.</summary>
    void Describe(Control control, string text)
    {
        if (control.AccessibleName == text) return;
        control.AccessibleName = text;
        _tip.SetToolTip(control, text);
    }

    /// <summary>
    /// O que o botão de tela cheia faz agora. No palco ele vale para o palco inteiro (o estado é conhecido); fora dele, aperta o F do ffplay, que alterna
    /// sem avisar o app, então a dica fala em alternar.
    /// </summary>
    public static (string Glyph, string Text) FullscreenLook(bool onStage, bool stageFullscreen) =>
        !onStage ? (GlyphFullscreen, "Tela cheia ou voltar à janela (F)")
        : stageFullscreen ? (GlyphExitFullscreen, "Sair da tela cheia")
        : (GlyphFullscreen, "Tela cheia");

    /// <summary>Troca o ícone e a dica quando o palco entra ou sai da tela cheia (comparado a cada ciclo; só mexe no botão quando muda).</summary>
    void RefreshFullscreen()
    {
        bool onStage = _stage is { Active: true }, full = onStage && _stage!.Fullscreen;
        bool? now = onStage ? full : null;
        if (_fullscreenShown == now && _fullscreen.AccessibleName != null) return;
        _fullscreenShown = now;
        var (glyph, text) = FullscreenLook(onStage, full);
        _fullscreen.Text = glyph;
        Describe(_fullscreen, text);
        if (_center != null) LayoutZones();
    }

    /// <summary>Painel sem encaixe: quem posiciona é <see cref="LayoutZones"/>, para o centro ficar no meio da barra.</summary>
    static FlowLayoutPanel Zone() => new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_center != null) LayoutZones();
    }

    /// <summary>Faixa à esquerda; volume, qualidade e os botões juntos num grupo no meio da barra (conta em <see cref="BarLayout"/>).</summary>
    void LayoutZones()
    {
        ShedButtonsForWidth();
        _badge.Visible = true; // mede com o selo para saber quanto o centro ocupa por inteiro
        int full = _center.PreferredSize.Width, badge = _badge.Width + _badge.Margin.Horizontal;
        var z = BarLayout.Grouped(ClientSize.Width, full, full - badge, _right.PreferredSize.Width, LogicalToDeviceUnits(8));
        _badge.Visible = z.ShowQuality;
        _center.Location = new Point(z.CenterX, (ClientSize.Height - _center.Height) / 2);
        _right.Location = new Point(z.RightX, (ClientSize.Height - _right.Height) / 2);
        _roster.Visible = z.RosterWidth >= LogicalToDeviceUnits(40);
        _roster.SetBounds(z.RosterX, 0, z.RosterWidth, ClientSize.Height);
    }

    /// <summary>
    /// Barra estreita (vídeo estreito, como ao lado da coluna do Transmitir): sem lugar para tudo, os botões secundários saem na ordem barra lateral, janela pequena
    /// e tela cheia; sair da live e o volume ficam sempre. Voltam sozinhos quando a barra alarga.
    /// </summary>
    void ShedButtonsForWidth()
    {
        var optional = new Control[] { _liveButton, _mini, _fullscreen };
        _liveButton.Visible = _stage != null; _mini.Visible = true; _fullscreen.Visible = true;
        int needed = LogicalToDeviceUnits(230); // volume e um pouco de folga
        foreach (var button in optional)
        {
            if (ClientSize.Width <= 0 || _right.PreferredSize.Width + needed <= ClientSize.Width) break;
            button.Visible = false;
        }
    }

    void WireEvents()
    {
        _tick.Tick += (_, _) => OnTick();
        if (_stage != null) _stage.Placed += FollowStage;
        _mute.Click += (_, _) => _viewer.Audio.ToggleMuted();
        _volume.ValueChanged += OnVolumeDragged;
        _fullscreen.Click += (_, _) => { if (_stage is { Active: true }) _stage.ToggleFullscreen(); else _viewer.Window.PressKey((int)Keys.F); };
        _mini.Click += (_, _) => ToggleSmall();
        _liveButton.Click += (_, _) => ToggleLiveNow();
        _report.Click += (_, _) => OnReport();
        _fix.Click += (_, _) => { _viewer.ConsertarAgora(); RefreshRepair(); };
        _emphasis.Click += (_, _) => ToggleEmphasis();
        WireDrag(this);
        _close.Click += (_, _) => _viewer.Stop();
        _roster.OverflowClicked += TogglePeopleList;
        _viewer.Audio.Changed += RefreshAudio;
        _input.Used += () => _lastMove = DateTime.Now; // roda ou M sem mexer o mouse: a barra aparece para mostrar o volume novo
        FormClosed += (_, _) =>
        {
            if (_stage != null) _stage.Placed -= FollowStage;
            _tick.Stop();
            _qualityTimer?.Stop(); _qualityTimer?.Dispose();
            if (_qualidade != null) _qualidade.Mudou -= _pill.Present;
            _viewer.Audio.Changed -= RefreshAudio; _popup.Dispose(); _tip.Dispose(); _input.Dispose(); _hotkey.Dispose(); _header.Dispose(); _pill.Dispose();
        };
    }

    void OnVolumeDragged(int percent)
    {
        _viewer.Audio.SetPercent(percent);
        if (_viewer.Audio.Muted && percent > 0) _viewer.Audio.SetMuted(false); // arrastar desmuta, como no Discord
    }

    void RefreshAudio()
    {
        var audio = _viewer.Audio;
        _mute.Text = audio.Muted ? GlyphMuted : GlyphVolume;
        _mute.ForeColor = audio.Muted ? Theme.Error : Theme.Text;
        _volume.Muted = audio.Muted;
        _volume.Value = audio.Percent;
        _percent.Text = audio.Muted ? "mudo" : $"{audio.Percent}%";
        Describe(_mute, audio.Muted ? "Ativar o som (M)" : "Silenciar (M)");
    }

    void OnTick()
    {
        // O Dp do cabeçalho e da pílula usa Screen.FromControl: com um deles descartado lança ObjectDisposedException (campo: ERRO (UI) ao fechar a live, 7 sessões).
        if (IsDisposed || Disposing || !IsHandleCreated || _header.IsDisposed || _pill.IsDisposed) return;
        bool stageHidden = !_small && _stage is { HostHidden: true };
        _viewer.ConsertoPasso(stageHidden); // os prazos do conserto andam mesmo sem amostra do player (reabrindo, janela escondida); app minimizado interrompe mesmo com o player sem janela
        bool fixShown = RefreshRepair();
        if (stageHidden || !VideoRect(out var video) || _viewer.Window.IsMinimized || _viewer.Window.IsHidden) { HideBar(); _header.Place(null, false, IntPtr.Zero); _pill.Place(null, 0, IntPtr.Zero); return; }
        FollowOwner();
        KeepSmallOnTop();
        KeepSmallShape();
        KeepLiveNow();
        GiveFocusBack();
        _input.Update(); // roda e M só valem com o mouse sobre o player (plano 002, T6)
        var cursor = Cursor.Position;
        bool onList = _popup.Visible && _popup.Bounds.Contains(cursor);
        if (onList) _lastMove = DateTime.Now; // rolando a lista com a roda: não some no meio
        bool onVideo = video.Contains(cursor), onBar = Visible && (Bounds.Contains(cursor) || onList);
        if (cursor != _lastCursor && (onVideo || onBar)) _lastMove = DateTime.Now;
        _lastCursor = cursor;
        bool recent = DateTime.Now - _lastMove < HideAfter || _volume.Capture || _dragging;
        // Barra sempre à vista numa faixa embaixo do vídeo (eab521a, 2026-11-15) tirava a imersão (2026-11-16): voltou a sumir também no palco.
        // a barra não some enquanto o conserto gira (a pessoa o pediu); o resultado não a traz de volta
        if ((onVideo || onBar) && recent || fixShown) ShowBar(video); else HideBar();
        PlaceHeaderAndPill(video);
    }

    /// <summary>
    /// Põe o cabeçalho (live única) e o aviso de qualidade no lugar. A pílula do aviso fica no canto de cima à direita do vídeo, logo ABAIXO da faixa do cabeçalho
    /// quando ele está por cima do vídeo (live única: a pílula "AO VIVO" dele ocupa o canto de cima à direita) e rente ao alto do vídeo quando o cabeçalho tem
    /// faixa própria acima do vídeo (várias lives) ou não existe (janela pequena). Não depende da barra: fica à vista enquanto o avaliador mandar. Cada live tem a sua.
    /// </summary>
    void PlaceHeaderAndPill(Rectangle? video)
    {
        var caption = HeaderCaption;
        var window = _viewer.Window.Handle;
        _header.Place(caption, Visible, window, Handle, _pill.Handle);
        _pill.Place(video, caption?.Area.Height ?? 0, window, _header.Handle, Handle);
    }

    /// <summary>Cabeçalho por cima do vídeo: só com esta live sozinha no palco (com várias, cada uma tem o seu numa faixa do palco).</summary>
    StageCaption? HeaderCaption => _small ? null : _stage?.HeaderOver(_viewer);

    /// <summary>
    /// Onde está o vídeo. Na janela de streams vale o lugar que o palco acabou de dar: o ffplay muda de posição de forma assíncrona e ler a janela dele
    /// logo depois devolve a posição de antes (a barra ficava para trás quando a janela do app era arrastada).
    /// </summary>
    bool VideoRect(out Rectangle video)
    {
        if (!_small && _stage?.TargetOf(_viewer) is { } target) { video = target; return true; }
        return _viewer.Window.TryGetClientBounds(out video);
    }

    /// <summary>Onde a barra fica agora: no fim do vídeo, ou logo acima da barra de tarefas do Windows quando ela está à vista por cima do fim do vídeo.</summary>
    Rectangle BarBounds(Rectangle video)
    {
        var bar = BarRect(video, DeviceDpi);
        var probe = new Point(video.X + video.Width / 2, video.Bottom - 2);
        if (TaskbarCover.At(probe) is not { } taskbar || taskbar.Top <= video.Y + video.Height / 2) return bar;
        return bar with { Y = Math.Max(video.Y, taskbar.Top - bar.Height) };
    }

    /// <summary>
    /// A barra fica por cima do fim do vídeo, no palco e na janela pequena, e nunca mais alta que ele: num vídeo 32:9 de peça pequena do destaque ela
    /// passava do alto do vídeo e cobria a faixa do nome (bateria de estresse, 2026-11-20). Ex.: <c>PlayerOverlay.BarRect(video, 144)</c>.
    /// </summary>
    public static Rectangle BarRect(Rectangle video, int dpi)
    {
        int height = Math.Min(video.Height, (int)(BarHeightAt96Dpi * dpi / 96f));
        return new Rectangle(video.X, video.Bottom - height, video.Width, height);
    }

    /// <summary>O palco mexeu nos vídeos (janela arrastada, redimensionada, barra lateral deslizando): a barra, se está à vista, vai junto na hora.</summary>
    void FollowStage()
    {
        // com o app minimizado ou na bandeja os vídeos somem junto, mas o palco guarda as posições: a pílula só se põe com o palco à vista (o relógio da barra faz o mesmo)
        bool hostHidden = !_small && _stage is { HostHidden: true };
        PlaceHeaderAndPill(!hostHidden && VideoRect(out var placed) ? placed : null);
        if (!Visible || !VideoRect(out var video)) return;
        var bounds = BarBounds(video);
        if (Bounds != bounds) Bounds = bounds;
    }

    void FollowOwner() => PlayerWindowOrder.Follow(this, _viewer.Window.Handle, ref _owner);

    void ShowBar(Rectangle video)
    {
        Bounds = BarBounds(video);
        RefreshReport();
        _badge.Text = _quality();
        var people = _people();
        _roster.SetEntries(people);
        RefreshPeopleList(people);
        if (!Visible) Show();
        PlaceAbovePlayer();
    }

    /// <summary>Com a lista aberta: acompanha quem entra e sai, e fecha se o "+N" deixou de existir (todos cabem na faixa).</summary>
    void RefreshPeopleList(IReadOnlyList<RosterEntry> people)
    {
        if (!_popup.Visible) return;
        if (_roster.Hidden == 0) _popup.Hide();
        else _popup.ShowAbove(this, _roster.RectangleToScreen(_roster.ChipBounds), people);
    }

    void TogglePeopleList()
    {
        if (_popup.Visible) { _popup.Hide(); return; }
        _popup.ShowAbove(this, _roster.RectangleToScreen(_roster.ChipBounds), _people());
    }

    void PlaceAbovePlayer() => PlayerWindowOrder.PlaceAbove(this, _viewer.Window.Handle, _header.Handle, _pill.Handle);

    // ------------------------------------------------------------------ denunciar a live (spec 029, E3)

    /// <summary>
    /// Sem grupo ou live para denunciar (a live acabou de sair da lista, ou a sala não sabe de quem é), a bandeira fica apagada e a dica diz isso. O botão continua clicável
    /// de propósito: um botão desabilitado do WinForms não mostra dica, e o clique repete o motivo num aviso.
    /// </summary>
    void RefreshReport()
    {
        if (_reportHook == null || !_report.Visible) return;
        bool available = _reportHook.Target() != null;
        if (available == _reportAvailable && _report.AccessibleName != null) return;
        _reportAvailable = available;
        Describe(_report, available ? "Denunciar esta live" : Denuncia.SemAlvo);
        _report.Invalidate();
    }

    /// <summary>
    /// Nada é capturado ao clicar: a janela abre sem imagem e recebe a função de captura, que ela só chama depois do Enviar (spec 029, 10: em abuso infantil nenhuma imagem é tirada).
    /// Sem janela de player (nem ffplay) não há o que capturar e a janela abre sem a caixa da imagem.
    /// </summary>
    void OnReport()
    {
        if (_reportHook == null) return;
        if (_reportHook.Target() is not { } alvo) { _reportHook.Notice(Denuncia.SemAlvo); return; }
        _reportHook.Open(alvo, _viewer.Window.Handle != IntPtr.Zero ? CapturarPlayer : null);
    }

    /// <summary>Esconde a barra e o cabeçalho, tira a imagem do player e mostra a barra de novo (ela só voltaria sozinha quando o mouse mexesse).</summary>
    byte[]? CapturarPlayer()
    {
        var window = _viewer.Window.Handle;
        if (window == IntPtr.Zero) return null;
        _viewer.Window.TryGetClientBounds(out var video);
        try { return DenunciaCaptura.Capturar(window, video, () => { HideBar(); _header.Place(null, false, IntPtr.Zero); _pill.Place(null, 0, IntPtr.Zero); }); }
        finally { RestoreBarAfterCapture(); }
    }

    void RestoreBarAfterCapture()
    {
        _lastMove = DateTime.Now; // conta como mouse recente: a barra volta e some pelo tempo de sempre
        if (IsDisposed) return;
        if (VideoRect(out var video)) ShowBar(video);
        PlaceHeaderAndPill(VideoRect(out var placed) ? placed : null);
    }

    /// <summary>A bandeira (cabo e bandeirola cheia, na grade de 24 do <see cref="UiIcons"/>), vermelha; branca com o mouse por cima, apagada quando não dá para denunciar.</summary>
    void PaintFlag(Graphics g)
    {
        int size = LogicalToDeviceUnits(18);
        var color = !_reportAvailable ? Theme.TextMuted : _reportHover ? Theme.AccentText : Theme.Error;
        var saved = g.Save();
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TranslateTransform((_report.Width - size) / 2f, (_report.Height - size) / 2f);
        g.ScaleTransform(size / 24f, size / 24f);
        using var pen = new Pen(color, 2f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
        using var brush = new SolidBrush(color);
        g.DrawLine(pen, 5, 3, 5, 22);
        g.FillPolygon(brush, [new PointF(5, 4), new PointF(20, 4), new PointF(16.5f, 9), new PointF(20, 14), new PointF(5, 14)]);
        g.Restore(saved);
    }

    /// <summary>
    /// O botão de conserto: gira a chave enquanto o conserto dura (um passo a cada 100 ms do relógio da barra, sem timer nem thread novos) e conta o resultado pelo próprio ícone
    /// (<see cref="RepairLook"/>), sem texto na barra. A frase fica na dica e no nome acessível. Devolve se o conserto pedido está girando (a barra não some enquanto isso).
    /// </summary>
    bool RefreshRepair()
    {
        if (!_fix.Visible) return false;
        var ultimo = _viewer.UltimoConserto;
        bool active = _viewer.ConsertoAtivo;
        var host = _viewer.HostNaBarra;
        ApplyRepair(active, ultimo?.Resultado, ultimo?.DesdeMs ?? 0, host);
        // o conserto (ou o giro da resposta do host) acabou com a barra à vista: dá os 2 s normais para ver o resultado (com o mouse parado, _lastMove velho a esconderia no mesmo tick). Barra já sumida não volta.
        TrackRepairEnd(active || host.Visual == VisualDoHost.Girando);
        // a barra só fica à vista por causa do conserto enquanto ele gira (a pessoa o pediu); o resultado não a traz de volta nem a estica: ela some no ritmo normal de 2 s
        return BarraFicaPeloConserto(active, host, Visible);
    }

    /// <summary>
    /// O conserto que a pessoa pediu segura a barra enquanto gira. O giro da resposta do host (spec 049, fase B) só segura a barra que JÁ está à vista: nada automático a traz de volta
    /// (regra de design: a resposta chega sem a pessoa fazer nada, e a barra aparecendo por conta própria é o que a spec proíbe).
    /// </summary>
    internal static bool BarraFicaPeloConserto(bool active, VisaoDoHost host, bool barraVisivel) => active || host.Visual == VisualDoHost.Girando && barraVisivel;

    /// <summary>Na passagem de ativo para parado com a barra à vista, reinicia o relógio de sumiço (2 s normais); barra já escondida não volta.</summary>
    internal void TrackRepairEnd(bool active)
    {
        if (_fixWasActive && !active && Visible) _lastMove = DateTime.Now;
        _fixWasActive = active;
    }

    /// <summary>Põe o ícone no estado dado (o relógio passa o do <see cref="Viewer"/>; o teste, um à mão). A dica com a frase fica enquanto o resultado é recente (<see cref="ConsertoManual.MensagemMs"/>), mesmo depois da animação.</summary>
    internal void ApplyRepair(bool active, ResultadoDoConserto? result, long sinceMs, VisaoDoHost host = default)
    {
        string tip = RepairTip;
        if (active) tip = result == ResultadoDoConserto.CedoDemais && sinceMs < ConsertoManual.MensagemMs ? ConsertoManual.Mensagem(ResultadoDoConserto.CedoDemais) : ConsertoManual.MensagemConsertando; // clique recusado com a chave girando: a dica avisa por 3 s e volta
        else if (host.Frase != null) tip = host.Frase; // a resposta do host (fase B) só vai na dica e no nome acessível, nunca como texto na barra
        else if (result is { } r && r != ResultadoDoConserto.Interrompido && sinceMs < ConsertoManual.MensagemMs) tip = ConsertoManual.Mensagem(r);
        Describe(_fix, tip);
        var before = RepairNow();
        _fixActive = active; _fixResult = result; _fixSince = sinceMs; _fixHost = host;
        bool spinning = active || host.Visual == VisualDoHost.Girando;
        if (before != RepairNow() || spinning) _fix.Invalidate();
        if (spinning) _fixAngle = (_fixAngle + 30f) % 360f;
        else _fixAngle = 0;
    }

    VisaoDoHost _fixHost;

    /// <summary>O que o ícone mostra agora, com a cor do tema de agora.</summary>
    (string Glyph, Color Color, float Dx, bool Animating) RepairNow()
    {
        if (_fixActive) return (UiGlyphs.Repair, Theme.Accent, _fixResult == ResultadoDoConserto.CedoDemais ? RepairLook(ResultadoDoConserto.CedoDemais, _fixSince).Dx * Dp(1) : 0, true); // a chave segue girando e treme se o clique foi recusado
        // resposta do host (fase B): Warn, não Accent, para dizer que quem age é o outro lado; cores só do Theme
        if (_fixHost.Visual == VisualDoHost.Girando) return (UiGlyphs.Repair, Theme.Warn, 0, true);
        if (_fixHost.Visual == VisualDoHost.AmbarParado) return (UiGlyphs.Repair, Theme.Warn, 0, false);
        if (_fixHost.Visual == VisualDoHost.Voltou) { var l = RepairLook(ResultadoDoConserto.Voltou, _fixHost.DesdeMs); return (l.Glyph, l.Color, 0, l.Animating); }
        if (_fixResult is { } r) { var l = RepairLook(r, _fixSince); return (l.Glyph, l.Color, l.Dx * Dp(1), l.Animating); }
        return (UiGlyphs.Repair, Theme.Text, 0, false);
    }

    const string RepairTip = "Travou? Tentar consertar";
    const int RepairOkMs = 1200, RepairWarnMs = 2000, RepairFadeMs = 200, RepairShakeMs = 250;

    /// <summary>
    /// Como o ícone conta o resultado, <paramref name="sinceMs"/> ms depois dele: "voltou" troca a chave por um visto verde por ~1,2 s; "parece ser no PC de quem transmite" deixa a chave âmbar por
    /// ~2 s; os dois voltam à cor normal num fade de 200 ms; "cedo demais" e "limite" só tremem a chave por ~250 ms (sem cor nova); "interrompido" volta em silêncio. Dx em pixels lógicos.
    /// </summary>
    internal static (string Glyph, Color Color, float Dx, bool Animating) RepairLook(ResultadoDoConserto r, long sinceMs)
    {
        switch (r)
        {
            case ResultadoDoConserto.Voltou or ResultadoDoConserto.ReabriuVoltou:
                if (sinceMs < RepairOkMs) return (UiGlyphs.CheckMark, Theme.Ok, 0, true);
                if (sinceMs < RepairOkMs + RepairFadeMs) return (UiGlyphs.Repair, UiMotion.Blend(Theme.Ok, Theme.Text, (sinceMs - RepairOkMs) / (float)RepairFadeMs), 0, true);
                break;
            case ResultadoDoConserto.NaoVoltou:
                if (sinceMs < RepairWarnMs) return (UiGlyphs.Repair, Theme.Warn, 0, true);
                if (sinceMs < RepairWarnMs + RepairFadeMs) return (UiGlyphs.Repair, UiMotion.Blend(Theme.Warn, Theme.Text, (sinceMs - RepairWarnMs) / (float)RepairFadeMs), 0, true);
                break;
            case ResultadoDoConserto.CedoDemais or ResultadoDoConserto.Limite:
                if (sinceMs < RepairShakeMs) return (UiGlyphs.Repair, Theme.Text, 3f * MathF.Sin(sinceMs / (float)RepairShakeMs * MathF.PI * 4), true);
                break;
        }
        return (UiGlyphs.Repair, Theme.Text, 0, false);
    }

    int Dp(int v) => LogicalToDeviceUnits(v);

    /// <summary>A chave (Segoe MDL2 "Repair") ou o visto, desenhados com giro e deslocamento: o botão normal não gira o texto.</summary>
    void PaintRepair(Graphics g)
    {
        var saved = g.Save();
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        var now = RepairNow();
        g.TranslateTransform(_fix.Width / 2f + now.Dx, _fix.Height / 2f);
        if (_fixAngle != 0) g.RotateTransform(_fixAngle);
        using var brush = new SolidBrush(now.Color);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(now.Glyph, _fix.Font, brush, new RectangleF(-_fix.Width / 2f, -_fix.Height / 2f, _fix.Width, _fix.Height), format);
        g.Restore(saved);
    }

    // ------------------------------------------------------------------ painel "Ao vivo agora" (spec 006, M5)

    /// <summary>
    /// Abre ou fecha o painel. Quem posiciona o painel e redimensiona os vídeos é a <see cref="PlayerStage"/> (a janela de streams): o painel ocupa uma
    /// faixa própria e o vídeo encolhe para o resto, então nada fica por cima de nada. Na janela pequena não há painel.
    /// </summary>
    void ToggleLiveNow()
    {
        if (_stage == null || _small) return;
        _stage.TogglePanel();
    }

    void KeepLiveNow()
    {
        if (_openPanelForTest && _stage != null && _viewer.Window.TryGetBounds(out _)) { _openPanelForTest = false; _stage.OpenPanel(); }
        _liveButton.ForeColor = _stage is { PanelOpen: true } ? Theme.Accent : Theme.Text;
        bool several = _stage is { Count: >= 2 };
        if (_emphasis.Visible != several) { _emphasis.Visible = several; LayoutZones(); }
        bool mine = _stage?.IsEmphasized(_viewer) == true && _stage.EmphasisShown; // pedido sem lugar na janela: a tela é a grade, o botão não diz "Grade"
        _emphasis.ForeColor = mine ? Theme.Accent : Theme.Text;
        _emphasis.Text = mine ? "Grade" : "Destacar";
        Describe(_emphasis, mine ? "Voltar à grade com todas do mesmo tamanho" : "Deixar esta live maior que as outras");
        RefreshFullscreen();
    }

    /// <summary>
    /// Destaca esta live (ou volta à grade). Sem lugar para as outras continuarem assistíveis, o palco fica na grade e guarda o pedido: avisa o porquê,
    /// senão o clique pareceria não fazer nada.
    /// </summary>
    void ToggleEmphasis()
    {
        if (_stage == null) return;
        _stage.ToggleEmphasis(_viewer);
        if (_stage.IsEmphasized(_viewer) && !_stage.EmphasisShown)
            _notify?.Invoke("Não há espaço para destacar esta live nesta janela: aumente a janela ou diminua a escala da interface (Ctrl -).");
    }

    // ------------------------------------------------------------------ janela pequena (plano 002, T5)

    /// <summary>
    /// Alterna entre a janela normal e a pequena. A pequena é o ffplay REABERTO num tamanho menor (ele não escala por fora), no canto
    /// da tela, sempre por cima, arrastável pela barra; lembra onde ficou. A imagem some por alguns segundos até o próximo quadro-chave.
    /// </summary>
    /// <summary>A dica do botão mostra a tecla que vale NESTE PC (o Ctrl+Alt+M pode estar tomado e o atalho ter caído para J ou K).</summary>
    string MiniTip => (_small ? "Voltar ao tamanho normal" : "Janela pequena") + (PlayerHotkey.Current is { } k ? $" ({k})" : "");

    void ToggleSmall()
    {
        if (!_small && _viewer.SmallWindowGuard?.Invoke() is { } why) { Log.Info(why); _notify?.Invoke(why); return; }
        if (_stage is { Count: >= 2 } && !_small) return; // com várias streams o palco manda no tamanho de cada uma
        if (_small) RememberPosition();
        _small = !_small;
        _mini.Text = _small ? GlyphNormal : GlyphSmall;
        Describe(_mini, MiniTip);
        _topmostFor = IntPtr.Zero;
        _stage?.SetSmall(_viewer, _small); // a janela pequena sai do palco (e volta quando a normal volta)
        var target = _small ? MiniPlayerPlacement.Choose(_store?.Load(), Screen.AllScreens.Select(s => s.WorkingArea), Cursor.Position, DeviceDpi / 96.0) : (Rectangle?)null;
        if (target is { } t && _viewer.VideoAspect is { } aspect) target = MiniPlayerPlacement.MatchAspect(t, aspect);
        bool canResize = _viewer.Window.Handle != IntPtr.Zero && !_viewer.Reopening;
        if (!canResize || (!_small && _smallByReopen)) ToggleByReopen(target);
        else ToggleByResize(target);
    }

    /// <summary>Sem janela ainda, ou ela veio sem moldura de uma reabertura: o único jeito é reabrir o ffplay (a imagem some até o próximo quadro-chave).</summary>
    void ToggleByReopen(Rectangle? target)
    {
        _smallByReopen = _small;
        _viewer.Borderless = _small;
        _viewer.Reopen(target);
    }

    /// <summary>
    /// Troca de tamanho SEM reabrir o ffplay (spec 006, M3): a moldura sai por estilo e a janela é redimensionada por fora, então a imagem
    /// continua e quem transmite nem percebe (antes, reabrir derrubava a conexão por alguns segundos).
    /// </summary>
    void ToggleByResize(Rectangle? target)
    {
        _smallByReopen = false;
        if (_small && target is { } r)
        {
            _viewer.Window.TryGetBounds(out var normal);
            _normalBounds = MiniPlayerPlacement.LooksFullscreen(normal, Screen.AllScreens.Select(s => s.WorkingArea)) ? null : normal;
            _smallRect = r;
            ApplySmallShape(r);
            return;
        }
        _smallRect = null;
        _viewer.Window.SetFrame(true);
        _viewer.Window.SetBounds(_normalBounds ?? DefaultNormalBounds());
    }

    void ApplySmallShape(Rectangle r)
    {
        _viewer.Window.SetFrame(false);
        _viewer.Window.SetBounds(r);
        _shapedFor = _viewer.Window.Handle;
    }

    static Rectangle DefaultNormalBounds()
    {
        var area = Screen.PrimaryScreen!.WorkingArea;
        return new Rectangle(area.X + (area.Width - 1280) / 2, area.Y + (area.Height - 720) / 2, 1280, 720);
    }

    /// <summary>
    /// Mantém a janela pequena do jeito certo: sair da tela cheia do ffplay devolve a moldura (medido: estilo 0x16CF0000, 662x416), e um
    /// ffplay novo (volta para a CPU) abre normal. Nos dois casos tira a moldura e põe de volta onde estava.
    /// </summary>
    void KeepSmallShape()
    {
        var hwnd = _viewer.Window.Handle;
        if (!_small || _smallByReopen || _smallRect is not { } r || hwnd == IntPtr.Zero) return;
        // o ffplay só diz o tamanho do vídeo depois de abrir: aí a janela pequena passa para a proporção dele (sem esticar a imagem)
        if (_viewer.VideoAspect is { } aspect && MiniPlayerPlacement.MatchAspect(r, aspect) is var fit && fit != r
            && _viewer.Window.TryGetBounds(out var current) && !MiniPlayerPlacement.LooksFullscreen(current, Screen.AllScreens.Select(s => s.WorkingArea)))
        {
            _smallRect = fit;
            ApplySmallShape(fit);
            return;
        }
        if (hwnd == _shapedFor && !_viewer.Window.HasFrame) return;
        if (_viewer.Window.TryGetBounds(out var now) && MiniPlayerPlacement.LooksFullscreen(now, Screen.AllScreens.Select(s => s.WorkingArea)) && hwnd == _shapedFor) return;
        ApplySmallShape(r);
    }

    /// <summary>
    /// Atalho global: alterna a janela e DEVOLVE o foco a quem tinha (o jogo). O ffplay novo abre pegando o foco; sem isto o jogo
    /// perderia o teclado a cada troca (spec 002, B11). O atalho conta como entrada do usuário, então o Windows deixa devolver.
    /// </summary>
    void ToggleSmallFromHotkey()
    {
        _focusBack = Native.GetForegroundWindow();
        _focusBackFromWindow = _viewer.Window.Handle;
        ToggleSmall();
    }

    /// <summary>Quando a janela nova do ffplay aparece, devolve o foco a quem estava em primeiro plano ao apertar o atalho.</summary>
    void GiveFocusBack()
    {
        var hwnd = _viewer.Window.Handle;
        if (_focusBack == IntPtr.Zero || hwnd == IntPtr.Zero || hwnd == _focusBackFromWindow) return;
        if (Native.GetForegroundWindow() != _focusBack) PlayerHotkey.RestoreForeground(_focusBack);
        _focusBack = IntPtr.Zero;
    }

    /// <summary>A janela nova do ffplay nasce sem "sempre por cima": aplica quando ela aparece (e de novo se o player trocar de janela).</summary>
    void KeepSmallOnTop()
    {
        var hwnd = _viewer.Window.Handle;
        if (!_small || hwnd == IntPtr.Zero || hwnd == _topmostFor) return;
        _viewer.Window.SetTopMost(true);
        _topmostFor = hwnd;
    }

    void RememberPosition()
    {
        if (_store == null || !_viewer.Window.TryGetBounds(out var bounds)) return;
        if (MiniPlayerPlacement.LooksFullscreen(bounds, Screen.AllScreens.Select(s => s.WorkingArea))) return; // em tela cheia não há o que lembrar
        _store.Save(bounds);
    }

    /// <summary>Na janela pequena, arrastar a barra (fora dos botões) move o ffplay, e a barra vai junto.</summary>
    void WireDrag(Control control)
    {
        if (control is Button or VolumeSlider) return;
        control.MouseDown += (_, e) => BeginDrag(e);
        control.MouseMove += (_, e) => ContinueDrag(e);
        control.MouseUp += (_, e) => EndDrag(e);
        foreach (Control child in control.Controls) WireDrag(child);
    }

    void BeginDrag(MouseEventArgs e)
    {
        if (!_small || e.Button != MouseButtons.Left || !_viewer.Window.TryGetBounds(out var bounds)) return;
        _dragging = true;
        _dragMoved = false;
        _dragFrom = Cursor.Position;
        _dragWindowFrom = bounds.Location;
    }

    void ContinueDrag(MouseEventArgs e)
    {
        if (!_dragging) return;
        var now = Cursor.Position;
        if (now == _dragFrom && !_dragMoved) return;
        _dragMoved = true;
        _viewer.Window.MoveTo(new Point(_dragWindowFrom.X + now.X - _dragFrom.X, _dragWindowFrom.Y + now.Y - _dragFrom.Y));
        _lastMove = DateTime.Now;
        OnTick(); // a barra acompanha na hora, sem esperar o próximo ciclo
    }

    void EndDrag(MouseEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        if (_dragMoved) { RememberPosition(); if (_viewer.Window.TryGetBounds(out var moved)) _smallRect = moved; } // um clique sem arrastar não grava nada
    }

    void HideBar()
    {
        _popup.Hide();
        if (Visible) Hide();
    }
}

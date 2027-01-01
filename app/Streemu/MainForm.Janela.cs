using Streemu.Net;
using Streemu.Ui;
using Streemu.Ui.Multistream;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// A janela única (spec 006, modelo A + C, 2026-11-09): a janela principal tem a barra lateral à esquerda (aberta na home, recolhida em trilho de avatares
/// quando há stream) e, à direita, ou a home ou o palco com os vídeos. Os vídeos são janelas do ffplay dependentes desta janela, postas sobre o palco
/// pelo <see cref="PlayerStage"/>; quem transmite (host) não muda em nada. Fica fora do MainForm.Grupo.cs para dar menos conflito.
/// </summary>
public sealed partial class MainForm : IStageHost
{
    readonly SidePanel _side = new();
    readonly StageCanvas _stageCanvas = new() { Dock = DockStyle.Fill, Visible = false };
    readonly LiveCardsView _liveCards = new() { Width = 360, Margin = new Padding(0, 6, 0, 6) };
    readonly BufferedPanel _homeHost = new() { Dock = DockStyle.Fill, Composited = true }; // pinta o Início de uma vez quando a barra desliza (vídeo de 2026-11-25)
    readonly BufferedPanel _settingsHost = new() { Dock = DockStyle.Fill, Visible = false };
    bool _stageView, _settingsView, _fullscreenStage, _sideWasCollapsed;
    bool _settingsRailActive, _sideBeforeSettings;
    int _lastStreamCount;
    FormBorderStyle _borderBeforeFullscreen;
    FormWindowState _stateBeforeFullscreen;
    Util.Native.WINDOWPLACEMENT _lugarAntesDaTelaCheia;
    Rectangle _limitesAntesDaTelaCheia;
    bool _foraDosMonitoresAntes;
    bool _devolucaoPendente; // a tela cheia terminou com a janela na bandeja ou minimizada: ela volta ao que era quando reaparecer
    bool _thumbsAsked;
    DateTime _nextThumbAsk = DateTime.MinValue;
    SideFlyout? _flyout;
    readonly BufferedPanel _gruposHost = new() { Dock = DockStyle.Fill, Visible = false };
    readonly System.Windows.Forms.Timer _hoverTimer = new() { Interval = 80 };
    DateTime _hoverSince = DateTime.MinValue;

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    /// <summary>Monta a janela: o início (os controles de sempre), o palco e a barra lateral. A ordem de adição importa para o encaixe (Fill primeiro).</summary>
    void BuildShell(Control home, Control settings)
    {
        Text = UiBrand.Name + (_localMode ? " (MODO LOCAL)" : "");
        _homeHost.Controls.Add(home);
        _settingsHost.Controls.Add(settings);
        Controls.Add(_homeHost);
        Controls.Add(_settingsHost);
        Controls.Add(_filmeHost); // modo filme (MainForm.Filme.cs)
        Controls.Add(_arquivosHost); // enviar arquivo (MainForm.ArquivosTela.cs, spec 020)
        Controls.Add(_gruposHost); // grupos (MainForm.Grupos.cs)
        Controls.Add(_stageCanvas);
        Controls.Add(_side);
        _side.HomeClicked += () => ShowView(stage: false);
        _side.StageClicked += () => ShowView(stage: true);
        _side.SettingsClicked += () => { ZerarPedidoDoFichario(); ShowSettings(); };
        _side.TransmitClicked += OpenTransmission;
        _side.ProfileClicked += () => ShowSettingsAt("Perfil");
        _side.SelfClicked += ToggleMyLive; // MainForm.MinhaLive.cs
        _side.StopLiveClicked += () => EncerrarLive("barra lateral");
        _side.ToggleClicked += ToggleSidebar;
        _side.CollapsedChanged += AoMudarRecolhidaDaBarra; // MainForm.BarraWeb.cs: a página sabe do estado novo na hora (depois do layout, nos caminhos que o refazem); sem a barra web ligada sai no primeiro if
        _side.FriendClicked += friend => ToggleWatchFriend(friend.Id);
        LigarMenuAmigo(_side); // MainForm.MenuAmigo.cs
        _stageCanvas.CaptionDragged += (from, at, done) => CaptionDragged?.Invoke(from, at, done);
        _liveCards.Picked += PickLiveCard;
        _side.Slid += FinishSlide;
        _side.SizeChanged += (_, _) => { _playerStage?.Relayout(); RepintarConteudoDuranteDeslize(); }; // a barra desliza: os vídeos acompanham a cada passo
        InitPreparation();
        InitScale(); // Ctrl + / Ctrl - (MainForm.Escala.cs)
        InitMinhaLive(); // selo AO VIVO e opções (MainForm.MinhaLive.cs)
        InitFilme(); // modo filme (MainForm.Filme.cs)
        InitArquivosTela(); // enviar arquivo (MainForm.ArquivosTela.cs)
        AdicionarNovidades(); // tela Novidades (MainForm.Novidades.cs)
        AdicionarApoiar(); // tela Apoiar (MainForm.Apoiar.cs)
        IniciarDicasDeUso(); // MainForm.DicasDeUso.cs
        AdicionarMumu(); // aba da Mumu (MainForm.Mumu.cs)
        AdicionarFichario(); // fichário de insígnias, desligado sem a chave de teste (MainForm.Fichario.cs)
        AdicionarCascaWeb(); // casca WebView2 da interface, dormente: sem a chave não nasce nada (MainForm.CascaWeb.cs, spec 048)
        AdicionarBarraWeb(); // barra lateral em WebView2 (F8b), também atrás da chave: o _side segue como régua do lugar e como fallback (MainForm.BarraWeb.cs)
        _hoverTimer.Tick += (_, _) => TickFlyout();
        _hoverTimer.Start();
        LocationChanged += (_, _) => _playerStage?.Relayout(); // os vídeos acompanham a janela
        SizeChanged += (_, _) => { FitSidebarToWidth(); _playerStage?.Relayout(); if (_devolucaoPendente) BeginInvoke(AplicarDevolucaoPendente); }; // a pendência também espera a janela sair de minimizada
        VisibleChanged += (_, _) =>
        {
            _playerStage?.Relayout();
            // Visible dos filhos é false com a janela escondida (bandeja): um host que ganhou handle assim não contou na ordem e voltaria embaixo da barra
            if (Visible && IsHandleCreated) BeginInvoke(CorrigirOrdemDoEncaixe);
            if (Visible && IsHandleCreated && _devolucaoPendente) BeginInvoke(AplicarDevolucaoPendente); // depois: quem mostra ainda pode mexer no estado (ShowMain)
        };
        Shown += (_, _) => { CorrigirOrdemDoEncaixe(); AjustarAlturaMinima(); };
        VigiarOrdemDoEncaixe();
        DpiChanged += (_, _) => BeginInvoke(AjustarAlturaMinima); // outro monitor: a barra mede de novo no DPI dele
        // teste: abre direto nos ajustes ou na janela Transmitir (para conferir o layout sem clicar)
        string? testView = Environment.GetEnvironmentVariable("STREEMU_TEST_VIEW");
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_SIZE")?.Split('x') is [var tw, var th] && int.TryParse(tw, out var sw) && int.TryParse(th, out var sh))
            Shown += (_, _) => { StartPosition = FormStartPosition.Manual; Location = new Point(20, 20); Size = new Size(sw, sh); }; // teste: abre num tamanho dado (largura x altura)
        if (testView == "ajustes") Shown += (_, _) => ShowSettings();
        if (testView?.StartsWith("ajustes:") == true) Shown += (_, _) => BeginInvoke(() => ShowSettingsAt(testView[8..])); // teste: abre os Ajustes já numa seção (ex.: ajustes:Aparência)
        if (int.TryParse(Environment.GetEnvironmentVariable("STREEMU_TEST_PREPARAR_APOS"), out var prepararApos)) Shown += (_, _) => BeginInvoke(async () => { await Task.Delay(prepararApos * 1000); OpenGoLive(changing: false); }); // teste: abre a preparação N s depois, já com o palco de lives aberto
        if (testView == "grupos") Shown += (_, _) => BeginInvoke(async () => { for (int i = 0; i < 50 && _gruposTela == null; i++) await Task.Delay(200); MostrarGrupos(); }); // teste: abre a tela Grupos (ela só existe depois de o servidor dizer que tem contas)
        if (testView == "transmitir") Shown += (_, _) => BeginInvoke(() => OpenGoLive(changing: false));
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_FOTO") is { Length: > 0 } fotoArquivo) Shown += (_, _) => BeginInvoke(async () => await TesteFotoDaJanelaAsync(fotoArquivo)); // MainForm.BarraTeste.cs
        if (testView == "insignias") Shown += (_, _) => BeginInvoke(async () => await VitrineDeInsigniasAsync()); // MainForm.Insignias.cs
        if (Environment.GetEnvironmentVariable("STREEMU_REVELACAO_DEMO") is "1" or "leve") Shown += (_, _) => BeginInvoke(DemoDaRevelacao); // MainForm.Revelacao.cs: a revelação com insígnias falsas, sem conta nem servidor
        if (testView == "encerrar") Shown += (_, _) => BeginInvoke(async () => await TesteEncerrarBarraAsync()); // MainForm.BarraTeste.cs
    }

    bool _ordemAgendada;

    /// <summary>
    /// O encaixe do WinForms vai do último filho para o primeiro, então a barra lateral precisa vir DEPOIS dos painéis que enchem o resto (Início,
    /// Configurações, Cinema, palco). Ao criar os handles quando a janela aparece, o próprio WinForms reordena os filhos (CreateControl →
    /// UpdateChildZOrder → SetWindowPos → UpdateChildControlIndex) e a barra ia para antes deles: o Cinema pegava a janela inteira e ficava embaixo da
    /// barra (print de 2026-11-16). A ordem é refeita sempre que um layout acontece fora dela. Só conta quem está VISÍVEL: o escondido não entra no
    /// encaixe, e o WinForms (WmWindowPosChanged → UpdateChildControlIndex) põe a barra logo depois do último irmão com handle toda vez que ela muda de
    /// tamanho, o que dava um vaivém falso na abertura (campo de 2026-12-04). Painel que aparece cria o handle e dispara um layout (e o ApplyView corrige
    /// logo depois de mostrá-lo): aí ele já é visível e o SetChildIndex assenta de uma vez.
    /// </summary>
    bool OrdemDoEncaixeErrada()
    {
        if (_side.Parent != this) return false;
        int side = Controls.GetChildIndex(_side);
        return Controls.Cast<Control>().Any(c => c.Dock == DockStyle.Fill && c.Visible && Controls.GetChildIndex(c) > side)
            || FaixasDoTopo.Any(f => f.Parent == this && f.Visible && Controls.GetChildIndex(f) < side);
    }

    /// <summary>As faixas de largura toda no topo (atualização, diagnóstico e a casca que não abriu): encaixam antes da barra lateral, em cima dela.</summary>
    Control[] FaixasDoTopo => [_updateBar, _faixaDiagnostico, _faixaDaCasca];

    int _correcoesSeguidas;
    long _ultimaCorrecao;
    bool _ordemDesistiu;

    /// <summary>
    /// Campo de 2026-12-04 (0.6.0, ao trocar de conta): com uma faixa do topo visível e um painel Fill escondido e sem handle depois da barra, mover a
    /// BARRA para o fim não assentava: o WinForms recalcula o índice pelo irmão nativo anterior (UpdateChildControlIndex), e controle sem handle não existe
    /// na ordem nativa, então a barra voltava para antes do painel e o laço rodava ~1000 vezes por segundo, com a janela presa. Por isso movemos os PAINÉIS
    /// para antes da barra (ela fica quieta), e uma trava desiste se a ordem não assentar em poucas tentativas seguidas.
    /// </summary>
    void CorrigirOrdemDoEncaixe()
    {
        if (!OrdemDoEncaixeErrada()) return;
        if (IsHandleCreated) // sem handle não há ordem nativa nem laço: não conta (o construtor corrige várias vezes)
        {
            long agora = Environment.TickCount64;
            _correcoesSeguidas = agora - _ultimaCorrecao < 1000 ? _correcoesSeguidas + 1 : 1;
            if (_correcoesSeguidas <= 3) _ultimaCorrecao = agora; // desistir não renova o prazo: a janela sossega 1 s depois da última correção de verdade
        }
        else _correcoesSeguidas = 1;
        if (_correcoesSeguidas > 3)
        {
            if (_ordemDesistiu) return;
            _ordemDesistiu = true;
            Log.Info($"Ordem do encaixe não assenta: paro de corrigir até a janela sossegar. Ordem: {DescreverEncaixe()}");
            return;
        }
        if (_correcoesSeguidas == 1) Log.Info("Ordem do encaixe trocada pelo WinForms: os painéis voltam para antes da barra lateral.");
        foreach (var c in Controls.Cast<Control>().Where(c => c.Dock == DockStyle.Fill && c.Visible && Controls.GetChildIndex(c) > Controls.GetChildIndex(_side)).ToArray())
            Controls.SetChildIndex(c, Controls.GetChildIndex(_side));
        int side = Controls.GetChildIndex(_side);
        if (FaixasDoTopo.Any(f => f.Parent == this && f.Visible && Controls.GetChildIndex(f) < side))
            foreach (var f in FaixasDoTopo) if (f.Parent == this && f.Visible) Controls.SetChildIndex(f, Controls.Count - 1);
        PerformLayout();
    }

    /// <summary>Os filhos na ordem do encaixe, só com o tipo e as marcas (/F = Fill, /oculto, /semhandle): vai para o log quando a ordem não assenta.</summary>
    string DescreverEncaixe() => string.Join(" ", Controls.Cast<Control>().Select(c =>
        (c == _side ? "barra" : c == _updateBar ? "faixa-atualizacao" : c == _faixaDiagnostico ? "faixa-diagnostico" : c == _faixaDaCasca ? "faixa-casca" : c.GetType().Name)
        + (c.Dock == DockStyle.Fill ? "/F" : "") + (c.Visible ? "" : "/oculto") + (c.IsHandleCreated ? "" : "/semhandle")));

    void VigiarOrdemDoEncaixe() => Layout += (_, _) =>
    {
        if (_ordemAgendada || !IsHandleCreated || !OrdemDoEncaixeErrada()) return;
        _ordemAgendada = true; // mudar a ordem dentro do próprio layout o refaria em cascata: corrige logo depois
        BeginInvoke(() => { _ordemAgendada = false; CorrigirOrdemDoEncaixe(); });
    };

    // ------------------------------------------------------------------ IStageHost

    public Rectangle? VideoArea
    {
        get
        {
            if (!IsHandleCreated || !Visible || WindowState == FormWindowState.Minimized) return null;
            int left = _side.Visible ? _side.Width : 0, column = _preparationView && _prepColumn ? PrepColumnWidth : 0; // a coluna da preparação fica de fora dos vídeos
            return RectangleToScreen(new Rectangle(left, 0, Math.Max(0, ClientSize.Width - left - column), ClientSize.Height));
        }
    }

    public bool StageShown => _stageView;
    public bool Fullscreen => _fullscreenStage;
    public bool SidebarOpen => !_side.Collapsed;
    public int Dp(int at96) => UiScale.Dp(this, at96);

    public void StreamsChanged(int count)
    {
        // O Exited do player chega por Post, depois do fechar: sem isso, Collapsed -> Dp -> Screen.FromControl lançava ObjectDisposedException (campo: ERRO (UI) ao fechar a live, 7 sessões).
        if (IsDisposed || Disposing || !IsHandleCreated) return;
        bool first = count > 0 && _lastStreamCount == 0;
        if (count > _lastStreamCount && !_preparationView) { _stageView = true; _settingsView = false; } // quem acabou de abrir uma stream quer vê-la
        _lastStreamCount = count;
        if (first) _side.Collapsed = true; // a barra recolhe para dar a largura ao vídeo (o botão « » reabre)
        if (first && !Automated && (!Visible || WindowState == FormWindowState.Minimized)) ShowMain();
        if (count == 0)
        {
            _side.Collapsed = false;
            _stageView = false; _prepColumn = false;
            if (_fullscreenStage) ToggleFullscreen();
        }
        ApplyView();
    }

    public event Action<int, Point, bool>? CaptionDragged;
    public void HighlightCaption(int index) => _stageCanvas.HighlightCaption(index);

    public void ShowCaptions(IReadOnlyList<StageCaption> captions, int videosShown)
    {
        _stageCanvas.Message = "Nenhuma stream à vista. Quem está ao vivo aparece na barra à esquerda.";
        _stageCanvas.VideosShown = videosShown;
        _stageCanvas.SetCaptions(captions);
    }

    public void ShowLoading(IReadOnlyList<StageLoading> loading) => _stageCanvas.SetLoading(loading);

    bool _wasNarrow, _sideAutoCollapsed;
    int _baseMinHeight; // a altura mínima de sempre (MainForm.FitToScreen); a barra lateral pode pedir mais

    /// <summary>
    /// A janela não fica mais baixa que a barra lateral precisa para as linhas não se cobrirem (com live no ar e lives em tela, já encolhidas;
    /// <see cref="SidePanel.MinimumHeight"/>). Recalculada na abertura, na troca de escala (Ctrl +) e de DPI; nunca passa da área útil da tela.
    /// </summary>
    void AjustarAlturaMinima()
    {
        if (!IsHandleCreated || WindowState == FormWindowState.Minimized || _fullscreenStage) return;
        int moldura = Height - ClientSize.Height, faixa = FaixasDoTopo.Where(f => f.Visible).Sum(f => f.Height);
        int teto = Screen.FromControl(this).WorkingArea.Height - 40;
        int altura = Math.Min(teto, Math.Max(_baseMinHeight, (BarraWebAtiva ? 0 : _side.MinimumHeight()) + moldura + faixa));
        if (MinimumSize.Height != altura) MinimumSize = new Size(MinimumSize.Width, altura);
    }

    /// <summary>
    /// Janela estreita: a barra lateral vira trilho sozinha e devolve a largura ao conteúdo; larga de novo, ela reabre (se foi a janela que a recolheu).
    /// Quem clica no « » decide até a janela cruzar o limite de novo.
    /// </summary>
    void FitSidebarToWidth()
    {
        if (_fullscreenStage) return;
        bool narrow = ClientSize.Width < Dp(900);
        if (narrow == _wasNarrow) return;
        _wasNarrow = narrow;
        if (_settingsView) return; // Configurações conserva o trilho; o conteúdo adapta as categorias.
        if (narrow && !_side.Collapsed) { _side.Collapsed = true; _sideAutoCollapsed = true; }
        else if (!narrow && _sideAutoCollapsed && _lastStreamCount == 0) { _side.Collapsed = false; _sideAutoCollapsed = false; }
    }

    public void ToggleSidebar()
    {
        DispensarDicaDaBarra();
        if (FixarAbertaPeloMouse()) return; // aberta pelo mouse nas Configurações: o « a deixa aberta
        _sideAutoCollapsed = false;
        TrocarBarraAnimada(!_side.Collapsed); // MainForm.BarraAnimada.cs
    }

    /// <summary>Tela cheia do palco: a janela principal ocupa o monitor e a barra lateral some; de novo, tudo volta como estava.</summary>
    public void ToggleFullscreen()
    {
        if (!_fullscreenStage)
        {
            if (!_stageView && !_filmeView) return;
            AplicarDevolucaoPendente(); // senão guardaria os limites encolhidos como "os de antes"
            // ainda pendente (minimizada ou na bandeja): a janela de agora não é a de antes; valem os guardados
            if (!_devolucaoPendente)
            {
                _stateBeforeFullscreen = WindowState; _borderBeforeFullscreen = FormBorderStyle;
                GuardarLugarDaJanela();
            }
            _devolucaoPendente = false;
            _sideWasCollapsed = _side.Collapsed;
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None;
            CantosDaJanela(retos: true);
            WindowState = FormWindowState.Maximized;
            _side.Visible = false;
        }
        else
        {
            _side.Visible = true;
            _side.Collapsed = _sideWasCollapsed;
            // minimizada (a live acabou com a pessoa no jogo): mexer no estado a restauraria por cima do jogo; tudo volta quando ela restaurar
            if (Visible && WindowState == FormWindowState.Minimized) _devolucaoPendente = true;
            else
            {
                DevolverLugarNormalDaJanela();
                FormBorderStyle = _borderBeforeFullscreen;
                WindowState = _stateBeforeFullscreen;
                // de novo com o estado já reposto: quem voltou da bandeja em Normal sem moldura ganhava uma moldura no retângulo "normal" ao repor a moldura (~18x47)
                if (_stateBeforeFullscreen == FormWindowState.Maximized) DevolverLugarNormalDaJanela();
                DevolverLimitesDaJanela();
                CantosDaJanela(retos: false);
                _devolucaoPendente = !Visible;
            }
        }
        _fullscreenStage = !_fullscreenStage;
        PosicionarBarraWeb(); // o _side mudou com o valor antigo da tela cheia: sem isto a barra web seguia escondida na volta, e sobrava só o fundo
        PerformLayout();
        _playerStage?.Relayout();
        SincronizarTelaCheiaDoFilme();
    }

    // Tirar a moldura com a janela normal faz o WinForms conservar a área de dentro: os limites encolhem do tamanho da moldura, e era esse tamanho menor que voltava
    // (18x47 px por ciclo a 125%). Guardam-se os de antes e devolvem-se na saída.
    void GuardarLugarDaJanela()
    {
        var lugar = new Util.Native.WINDOWPLACEMENT { length = System.Runtime.InteropServices.Marshal.SizeOf<Util.Native.WINDOWPLACEMENT>() };
        _lugarAntesDaTelaCheia = IsHandleCreated && Util.Native.GetWindowPlacement(Handle, ref lugar) ? lugar : default;
        _limitesAntesDaTelaCheia = Bounds;
        _foraDosMonitoresAntes = !SystemInformation.VirtualScreen.IntersectsWith(Bounds);
    }

    /// <summary>
    /// O que não deu para devolver com a janela na bandeja (Alt+F4 em tela cheia e a live acaba depois) ou minimizada (moldura, estado e limites). Só com ela já à vista
    /// e fora de minimizada: não a mostra nem toma o foco (SHOWNOACTIVATE/SHOWNA).
    /// </summary>
    void AplicarDevolucaoPendente()
    {
        if (!_devolucaoPendente || _fullscreenStage || IsDisposed || !Visible || WindowState == FormWindowState.Minimized) return;
        _devolucaoPendente = false; // antes de mexer: o SizeChanged daqui de dentro não repete
        if (FormBorderStyle != _borderBeforeFullscreen) // a tela cheia terminou minimizada: a moldura ainda é a dela
        {
            DevolverLugarNormalDaJanela();
            FormBorderStyle = _borderBeforeFullscreen;
            CantosDaJanela(retos: false);
        }
        if (_lugarAntesDaTelaCheia.length != 0)
        {
            var lugar = _lugarAntesDaTelaCheia;
            lugar.showCmd = _stateBeforeFullscreen == FormWindowState.Normal ? Util.Native.SW_SHOWNOACTIVATE : Util.Native.SW_SHOWNA;
            lugar.flags = 0;
            Util.Native.SetWindowPlacement(Handle, ref lugar);
        }
        if (WindowState != _stateBeforeFullscreen) WindowState = _stateBeforeFullscreen; // SW_SHOWNA não maximiza nem restaura
        DevolverLimitesDaJanela();
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")] static extern int DwmCantos(IntPtr janela, int atributo, ref int valor, int tamanho);

    /// <summary>Em tela cheia pede cantos retos ao Windows 11 (DWMWCP_DONOTROUND) e devolve o padrão na saída. No Windows 10 o atributo não existe: a chamada só falha.</summary>
    void CantosDaJanela(bool retos)
    {
        if (!IsHandleCreated) return;
        int preferencia = retos ? 1 : 0; // DWMWCP_DONOTROUND : DWMWCP_DEFAULT
        try { _ = DwmCantos(Handle, 33, ref preferencia, sizeof(int)); } catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
    }

    /// <summary>Com a janela ainda maximizada sem moldura: troca só o retângulo "normal", e a volta vai direto a ele, sem passo intermediário.</summary>
    void DevolverLugarNormalDaJanela()
    {
        if (!Visible || _lugarAntesDaTelaCheia.length == 0) return;
        var lugar = _lugarAntesDaTelaCheia;
        lugar.showCmd = Util.Native.SW_SHOWNA; // conserva o estado de agora (não maximiza, não restaura, não ativa)
        lugar.flags = 0;
        Util.Native.SetWindowPlacement(Handle, ref lugar);
    }

    /// <summary>Janela que era normal: os limites exatos (encaixada na borda, ou fora dos monitores, o retângulo "normal" do Windows é outro). Monitor que sumiu no meio fica com o que o Windows escolheu.</summary>
    void DevolverLimitesDaJanela()
    {
        if (!Visible || _stateBeforeFullscreen != FormWindowState.Normal || WindowState != FormWindowState.Normal || Bounds == _limitesAntesDaTelaCheia) return;
        if (_foraDosMonitoresAntes || Screen.AllScreens.Any(t => t.Bounds.IntersectsWith(_limitesAntesDaTelaCheia))) Bounds = _limitesAntesDaTelaCheia;
    }

    /// <summary>
    /// A marca de tela cheia do player do filme sai daqui (quem alterna a tela cheia e quem troca de tela chamam), não de quem pediu: a tela cheia só é do filme com o
    /// Cinema à vista. Sem isso ela ficava velha (Transmitir, live entrando) e o vídeo cobria a página na volta.
    /// </summary>
    void SincronizarTelaCheiaDoFilme()
    {
        bool doFilme = _fullscreenStage && _filmeView && !_stageView;
        if (_filmeForm is { IsDisposed: false } filme && filme.EmTelaCheia != doFilme) filme.EmTelaCheia = doFilme;
        if (_streamTela is { IsDisposed: false, TopLevel: false } transmissao) transmissao.EmTelaCheia = doFilme; // na janela própria a marca é dela
    }

    // ------------------------------------------------------------------ vistas

    /// <summary>Alterna entre o início e o palco (a barra lateral tem os dois botões). Sem stream aberta o palco não existe.</summary>
    void ShowView(bool stage)
    {
        if (stage && (_playerStage?.Count ?? 0) == 0) return;
        if (_preparationBusy) return;
        _preparationView = false;
        _stageView = stage;
        _settingsView = false;
        _filmeView = _arquivosView = _gruposView = _novidadesView = _mumuView = _apoiarView = _ficharioView = false;
        ApplyView();
    }

    /// <summary>A engrenagem: todos os ajustes (apelido, avatar, Discord, estatísticas, opções avançadas, relatório, logs, firewall, atualização).</summary>
    void ShowSettings()
    {
        if (_preparationBusy) return;
        _preparationView = false;
        _settingsView = true;
        _filmeView = _arquivosView = _gruposView = _novidadesView = _mumuView = _apoiarView = _ficharioView = false;
        _stageView = false; // os vídeos estacionam fora da tela e continuam tocando
        ApplyView();
    }

    // A troca de tela pinta uma vez só, no fim, e a barra muda de largura na hora junto com ela (sem deslizar): antes, ao sair das Configurações,
    // a barra reabria deslizando e a página nova aparecia ~0,3 s com pedaços da anterior (vídeo de 2026-11-16).
    /// <summary>
    /// A pausa da pintura na troca de tela. Web para web: nenhuma (veja abaixo). Com a barra lateral web à vista a janela NÃO pode ser segurada: a pausa tira toda WebView2 filha dela da composição até o Dispose e a barra
    /// piscava a cada troca (7,7 quadros por troca, 33 na primeira; <c>--piscada-check --web</c>, 2026-12-13); então só os painéis das telas WinForms são seguros (a casca web fica de fora pelo mesmo motivo). Sem a barra
    /// web, a janela inteira, como sempre.
    /// </summary>
    PinturaPausada? PausaDaTrocaDeTela()
    {
        if (TrocaDeCascaParaCasca()) return null;
        if (!Visible) return null; // janela escondida (bandeja): não há pintura a segurar, e segurar filhos dela deixaria o estado do WS_VISIBLE por conta da pausa
        if (!BarraWebAtiva) return new PinturaPausada(this);
        return new PinturaPausada(Controls.Cast<Control>().Where(c => c.Dock == DockStyle.Fill && c != _cascaHost && c != _barraHost));
    }

    void ApplyView()
    {
        // Web para web (Configurações <-> Novidades): o host da casca já está à vista e só a página muda de tela, então não há pintura nativa a segurar. A pausa tirava a WebView2 da composição até o Dispose
        // e a casca mostrava o fundo vazio por ~50 ms a cada troca (medido com `StreemuInterface --piscada-check --web --cheia`, 2026-12-14: Configurações para Novidades 2,9 quadros piscados por troca com a pausa, 0,0 sem ela; Novidades para Configurações ainda pisca ~7,5, veja DESCOBERTAS).
        // A troca que muda a largura da barra (entrar/sair das Configurações) não precisa da pausa: o SnapCollapsed sem pausa não somou quadro na janela toda (medido igual ao conteúdo).
        // Com a barra lateral web ligada, a pausa da janela inteira a tiraria da composição (ela piscava a cada troca): PausaDaTrocaDeTela segura só os painéis das telas.
        using var pausa = PausaDaTrocaDeTela();
        using var avisoAdiado = AdiarAvisoDaBarra(); // o SnapCollapsed abaixo muda a largura da régua antes do layout: a página só é avisada no fim (MainForm.BarraWeb.cs)
        _abertaPeloMouse = false; // trocar de tela pela barra aberta com o mouse: quem decide a largura agora é a tela nova
        if (_settingsView && !_settingsRailActive)
        {
            _sideBeforeSettings = _side.Collapsed;
            _settingsRailActive = true;
            _side.SnapCollapsed(true);
        }
        else if (!_settingsView && _settingsRailActive)
        {
            _settingsRailActive = false;
            _side.SnapCollapsed(_lastStreamCount > 0 || _wasNarrow || _sideBeforeSettings);
        }
        if (_filmeView) _gruposView = _novidadesView = _mumuView = _apoiarView = _ficharioView = false; // o Cinema (MainForm.Filme.cs) não zera estas vistas: as telas de Grupos, Novidades, Mumu, Insígnias e Apoiar não podem sobrar por baixo dele
        SincronizarNovidades(); // MainForm.Novidades.cs: saiu da tela Novidades = o que ela mostrou vira visto
        _homeHost.Visible = !_stageView && !_settingsView && !_filmeView && !_preparationView && !_arquivosView && !_gruposView && !_novidadesView && !_mumuView && !_apoiarView && !_ficharioView;
        _preparationHost.Visible = _preparationView;
        _filmeHost.Visible = _filmeView && !_stageView && !_settingsView; // o filme continua tocando escondido
        // a preparação da live passa por cima e, ao voltar, a tela de arquivos reaparece (o _arquivosView não muda enquanto isso)
        _arquivosHost.Visible = _arquivosView && !_stageView && !_settingsView && !_filmeView && !_preparationView;
        _gruposHost.Visible = _gruposView && !_stageView && !_settingsView && !_filmeView && !_preparationView;
        _novidadesHost.Visible = _novidadesView && !_stageView && !_settingsView && !_filmeView && !_preparationView;
        _mumuHost.Visible = _mumuView && !_stageView && !_settingsView && !_filmeView && !_preparationView;
        _apoiarHost.Visible = _apoiarView && !_stageView && !_settingsView && !_filmeView && !_preparationView;
        _ficharioHost.Visible = _ficharioView && !_stageView && !_settingsView && !_filmeView && !_preparationView;
        SincronizarFichario(); // MainForm.Fichario.cs: a página só existe com o fichário à vista
        _settingsHost.Visible = _settingsView; // antes da casca: com a tela de Configurações da web de pé (F6) é a casca que a esconde, como faz com o host das Novidades
        SincronizarCascaWeb(); // MainForm.CascaWeb.cs: o host da casca só aparece numa tela migrada (Novidades desde a F5, Configurações desde a F6)
        SincronizarBarraWeb(); // MainForm.BarraWeb.cs: o navegador da barra lateral (F8b), por cima da régua _side
        _stageCanvas.Visible = _stageView;
        PlacePreparation();
        CobrirHostDaVista(); // o palco e a preparação mudam de visibilidade depois da casca (MainForm.ModulosWeb.cs)
        CorrigirOrdemDoEncaixe(); // mostrar um painel pela 1a vez cria o handle dele, e o WinForms pode trocar a ordem nessa hora
        PerformLayout();
        PintarSuperficieDaCasca(); // MainForm.CascaWeb.cs: só com o layout refeito o host da casca tem o retângulo de agora
        RefreshSide();
        _playerStage?.Relayout();
        SincronizarTelaCheiaDoFilme();
        NotificarTela(); // MainForm.Telemetria.cs: só grava quando a tela mudou de fato
    }

    /// <summary>A vista que está à frente (a barra marca o item dela; a telemetria grava o nome).</summary>
    SideView VistaAtual() => _preparationView ? SideView.Transmit : _settingsView ? SideView.Settings : _stageView ? SideView.Stage : _filmeView ? SideView.Filme
        : _arquivosView ? SideView.Arquivos : _gruposView ? SideView.Grupos : _novidadesView ? SideView.Novidades : _mumuView ? SideView.Mumu : _ficharioView ? SideView.Insignias : _apoiarView ? SideView.Apoiar : SideView.Home;

    /// <summary>Quem está na sala, ao vivo ou online, para a barra lateral e o trilho.</summary>
    void RefreshSide()
    {
        if (_vitrineInsignias) return; // MainForm.Insignias.cs: a vitrine mostra a barra com dados de mentira e a sala não pode sobrescrever
        ConferirMenuDeVisual(); // MainForm.Visual.cs: lê a insígnia e a cor da conta uma vez ao entrar e some o cartão sem conta
        var friends = FiltrarPorGrupo(_room?.Friends ?? Enumerable.Empty<Member>()) // seletor de grupo da barra (MainForm.Grupos.cs)
            .OrderByDescending(f => f.Live != null).ThenBy(f => NomeNaTela(f))
            .Select(f => new SideFriend(f.Id, NomeNaTela(f), DetalheComAcompanhar(f.Id, f.Live?.Game ?? "online"), f.Live != null, IsWatching(f.Id), _friendAvatars?.ImageOf(f.Id), Visual: f.Visual))
            .ToList();
        friends.AddRange(AusentesParaBarra()); // por último, em ordem alfabética (MainForm.Apelidos.cs); a sala antiga não tem ausentes
        GuardarNomesReais();
        var view = VistaAtual();
        var self = SelfForSide();
        _side.SetProfile(Nick, MyAvatarImage(), VisualProprio());
        _previaDoNome?.Atualizar();
        _side.SetData(friends, _playerStage?.Count ?? 0, view, _groupStatus.Text, self);
        _flyout?.Panel.SetProfile(Nick, MyAvatarImage(), VisualProprio());
        _flyout?.Panel.SetData(friends, _playerStage?.Count ?? 0, view, _groupStatus.Text, self);
        AtualizarBarraWeb(); // MainForm.BarraWeb.cs: só manda à página o que mudou
    }

    /// <summary>Assisto a live dele, pela ligação do app ou pelo navegador dele (ou estou abrindo).</summary>
    bool IsWatching(string friendId) => _links.Values.Any(l => !l.IAmSender && l.PeerId == friendId) || AssistirWebDe(friendId) != null;

    /// <summary>Clique num amigo ao vivo (na barra, no trilho ou num cartão): coloca a stream no palco; se já está, tira.</summary>
    void ToggleWatchFriend(string friendId)
    {
        var existing = _links.Values.FirstOrDefault(l => !l.IAmSender && l.PeerId == friendId);
        if (existing != null) { Acompanhando.Parar(friendId); EndLink(existing.SessionId, tellPeer: true, why: null); return; } // fechei eu: não esperar de volta (spec 038)
        if (AssistirWebDe(friendId) is { } web) { Acompanhando.Parar(friendId); EncerrarAssistirWeb(web.Sid, tellPeer: true, why: null); return; }
        if (PalcoCheioAvisou()) return;
        if (_room?.Find(friendId) is { Live: not null } member) _ = WatchAsync(member, "clique no amigo ao vivo (barra ou menu)");
    }

    /// <summary>O palco já tem o máximo de streams? Se sim, avisa a pessoa (o mesmo texto para a barra de sempre e para a barra web) e devolve verdadeiro: não abra outra live.</summary>
    bool PalcoCheioAvisou()
    {
        if (_playerStage is not { Full: true }) return false;
        Notify($"Já são {PlayerStage.MaxStreams} streams na janela. Feche uma para abrir outra.");
        return true;
    }

    /// <summary>
    /// A cada segundo: atualiza os cartões e a barra, e mantém as miniaturas chegando (o transmissor só manda por 45 s depois de cada pedido) enquanto os
    /// cartões estão à vista no início; sai da tela, para de pedir.
    /// </summary>
    void KeepLiveCards()
    {
        SetLiveCards();
        AtualizarAtividades(); // MainForm.Atividades.cs
        AtualizarConvites(); // MainForm.PrivadaConvidado.cs
        SinalSilencio(); // MainForm.Silencio.cs: o prazo pode ter acabado sozinho
        AcompanharOlharSala(); // MainForm.Acompanhar.cs: o prazo da espera acaba sem a sala mudar
        RefreshSide();
        ConferirInicioDaCasca(); // MainForm.InicioWeb.cs: entrar ou sair da conta troca a Início de interface
        ConferirReacoesAnunciadas(); // MainForm.Reacoes.cs
        TiqueDosEmotes(); // MainForm.Emotes.cs
        TickDosModulosWeb(); // MainForm.ModulosWeb.cs: só os módulos que dependem do tempo, com a tela à vista
        TiqueDasOutrasVersoes(); // MainForm.OutrasVersoesWeb.cs
        // na casca o host do WinForms fica escondido atrás dela: quem diz se a Início está à vista é a própria casca (MainForm.InicioWeb.cs)
        bool want = QuerMiniaturas(Visible && WindowState != FormWindowState.Minimized && _homeHost.Visible && _liveCards.Visible);
        if (want && DateTime.Now >= _nextThumbAsk) { _nextThumbAsk = DateTime.Now.AddSeconds(30); _thumbsAsked = true; AskThumbnails(true); }
        else if (!want && _thumbsAsked) { _thumbsAsked = false; _nextThumbAsk = DateTime.MinValue; AskThumbnails(false); }
    }

    /// <summary>Os cartões grandes e a fileira de avatares da home mostram as mesmas pessoas.</summary>
    void SetLiveCards()
    {
        if (CartoesDaVitrine()) return; // MainForm.Insignias.cs: a vitrine mostra os cartões de mentira
        var cards = LiveCards();
        _liveCards.SetCards(cards);
        UpdateLiveSummary(_room?.Friends.ToList() ?? []);
        AvisarInicio(); // a sala, uma ligação ou uma miniatura mudou (só sai com a Início da casca à vista e se mudou)
    }

    /// <summary>Os blocos da home ocupam a largura que a janela tem (menos a folga dos lados): margens iguais e texto que quebra na largura certa.</summary>
    /// <summary>
    /// A cada passo do deslize, repinta o conteúdo todo. Os filhos mudam de lugar mas o WinForms só repinta o que ele julga novo: sobravam pedaços do
    /// quadro anterior (a ponta dos botões e a barra de rolagem da coluna Transmitir apareciam duplicadas por ~0,15 s, vídeo de 2026-11-25 15:11).
    /// </summary>
    void RepintarConteudoDuranteDeslize()
    {
        if (SidePanel.Sliding) RepintarConteudo();
    }

    void RepintarConteudo()
    {
        if (_homeHost.Visible) _homeHost.Invalidate(true);
        if (_settingsHost.Visible) _settingsHost.Invalidate(true);
    }

    /// <summary>A barra parou: refaz o que ficou esperando durante o deslize (folgas, larguras dos cartões e quebras de linha) na largura final.</summary>
    void FinishSlide()
    {
        RepintarConteudo(); // o último passo (a largura final) acontece já com Sliding desligado
        foreach (var host in new Control[] { _homeHost, _settingsHost })
            if (host.Visible && host.Controls.Count > 0 && host.Controls[0] is TableLayoutPanel root) FitRootPadding(root);
        if (_homeHost.Visible) _homePage?.PerformLayout();
        if (!_settingsHost.Visible) return; // refazer a página escondida das Configurações a cada deslize da Início só custava tempo
        if (_settingsHost.Controls.Count > 0) WrapLabelsTo(_settingsHost.Controls[0]);
        _settingsPage?.RelayoutPage(); // a página ignorou os passos do deslize (SettingsView.LayoutPage)
    }

    // ------------------------------------------------------------------ trilho que abre ao passar o mouse

    /// <summary>
    /// Com a barra recolhida em trilho, passar o mouse sobre ele (por ~0,2 s) abre a barra completa por cima do conteúdo, sem empurrar nada; tirar o mouse
    /// fecha. O botão « » do alto dela fixa a barra aberta. Só abre quando é a nossa janela que está sob o mouse (não quando outro programa cobre o trilho).
    /// Não abre com vídeo na tela nem com um menu da barra aberto (ver <see cref="FlutuantePermitida"/>), e depois de um menu da barra só volta a abrir
    /// quando o mouse sai do trilho e volta.
    /// </summary>
    void TickFlyout()
    {
        ContarPrazoDaBarra(); // MainForm.BarraWeb.cs: a página que nunca avisa que desenhou
        if (!IsHandleCreated || _animandoBarra) return; // a barra flutuante está deslizando no lugar da encaixada (MainForm.BarraAnimada.cs)
        if (BarraWebAtiva) { TickBarraWeb(); return; } // a barra web abre por cima do conteúdo no lugar da flutuante (MainForm.BarraWeb.cs)
        if (_settingsView) { TickBarraNasConfiguracoes(); return; }
        var cursor = Cursor.Position;
        // com a interface só web a flutuante é só reserva; a trava fica aqui, e não em FlutuantePermitida, porque a barra web usa aquela para abrir pelo trilho
        bool canShow = FlutuantePermitida() && Streemu.Ui.Web.RegraDaInterface.BarraFlutuantePodeAbrir(InterfaceSoWeb, _barraDesistiu);
        var rail = canShow ? _side.RectangleToScreen(_side.ClientRectangle) : Rectangle.Empty;
        bool shown = _flyout is { Visible: true };
        bool overFlyout = shown && _flyout!.Bounds.Contains(cursor);
        bool overRail = !rail.IsEmpty && rail.Contains(cursor) && IsOurWindowAt(cursor);
        if (_esperaSairDoTrilho) { if (overRail) overRail = false; else _esperaSairDoTrilho = false; }
        if (overRail || (overFlyout && canShow))
        {
            if (shown && !_flyout!.Closing) return;
            if (shown) { ShowFlyout(rail); return; } // o mouse voltou enquanto a barra fechava: reabre na hora
            if (_hoverSince == DateTime.MinValue) _hoverSince = DateTime.Now;
            else if (DateTime.Now - _hoverSince > TimeSpan.FromMilliseconds(180)) ShowFlyout(rail);
            return;
        }
        _hoverSince = DateTime.MinValue;
        if (shown && !_flyout!.Closing) _flyout.Dismiss();
    }

    bool _menuDaBarraAberto, _esperaSairDoTrilho;

    /// <summary>
    /// A barra flutuante pode abrir? Só com a barra recolhida em trilho e a janela à vista, e nunca:
    /// com vídeo na tela (lives, multistream, Transmitir em coluna ao lado das lives, player do Cinema), porque ela cobria o vídeo e a barra de
    /// controles dele (relato de 2026-11-16); ali o « » abre a barra encaixada, empurrando o vídeo;
    /// com um menu aberto pela barra (amigo, sino), porque ela é "sempre por cima" e abria em cima do menu com o mouse ainda no trilho.
    /// Nas Configurações ela também não abre: ali o mouse abre a barra encaixada (MainForm.BarraConfiguracoes.cs).
    /// A barra web aberta pelo trilho (<c>TickBarraWeb</c>) obedece às mesmas travas.
    /// </summary>
    bool FlutuantePermitida() => _side.Visible && _side.Collapsed && Visible && WindowState != FormWindowState.Minimized && !_fullscreenStage
        && !_menuDaBarraAberto && !VideoNaTela() && !_settingsView;

    bool VideoNaTela() => (_stageView || _preparationView && _prepColumn) && (_playerStage?.Count ?? 0) > 0
        || _filmeView && _filmeForm is { VideoNaTela: true };

    /// <summary>Um menu da barra (amigo, sino) abriu: a barra flutuante fecha e só volta depois que ele fechar e o mouse sair do trilho.</summary>
    void SegurarBarraFlutuante(ContextMenuStrip menu)
    {
        _menuDaBarraAberto = true;
        HideFlyoutNow();
        menu.Closed += (_, _) => LiberarBarraFlutuante();
    }

    /// <summary>
    /// Igual ao menu, para um painel solto aberto pela barra (Atividade recente). Sem isto a barra flutuante fechava no clique, o mouse seguia sobre o trilho
    /// e ela reabria 180 ms depois por cima do painel; ao ir até o painel o mouse saía da barra e ela piscava de novo (vídeo de 2026-11-24).
    /// </summary>
    void SegurarBarraFlutuantePeloPainel(Form painel)
    {
        _menuDaBarraAberto = true;
        HideFlyoutNow();
        void AoEsconder(object? remetente, EventArgs e)
        {
            if (painel.Visible) return;
            painel.VisibleChanged -= AoEsconder;
            LiberarBarraFlutuante();
        }
        painel.VisibleChanged += AoEsconder;
    }

    void LiberarBarraFlutuante() { _menuDaBarraAberto = false; _esperaSairDoTrilho = true; }

    bool IsOurWindowAt(Point screenPoint)
    {
        var root = GetAncestor(WindowFromPoint(screenPoint), 2); // GA_ROOT
        return root == Handle || (_flyout != null && root == _flyout.Handle);
    }

    void ShowFlyout(Rectangle rail)
    {
        var flyout = EnsureFlyout();
        RefreshSide();
        flyout.ShowAt(new Rectangle(rail.Left, rail.Top, UiScale.Dp(this, SidePanel.OpenAt96), rail.Height), this);
    }

    void HideFlyout()
    {
        _hoverSince = DateTime.MinValue;
        RecolherBarraWebPorCima(); // a barra web aberta por cima também fecha (MainForm.BarraWeb.cs)
        _flyout?.Dismiss();
    }

    /// <summary>Esconde a barra flutuante sem animação, antes de abrir um menu ou painel que perde o foco ao fechar (<see cref="SideFlyout.HideNow"/>).</summary>
    void HideFlyoutNow()
    {
        _hoverSince = DateTime.MinValue;
        RecolherBarraWebPorCima();
        _flyout?.HideNow();
    }

    SideFlyout EnsureFlyout()
    {
        if (_flyout != null) return _flyout;
        var flyout = new SideFlyout();
        flyout.AnimationFinished += FimDaAnimacaoDaBarra;
        var panel = flyout.Panel;
        panel.HomeClicked += () => { HideFlyout(); ShowView(stage: false); };
        panel.FilmeVisivel = _side.FilmeVisivel;
        panel.FilmeTexto = _side.FilmeTexto;
        panel.FilmeClicked += () => { HideFlyout(); AbrirFilme(); };
        panel.ArquivosVisivel = _side.ArquivosVisivel;
        panel.ArquivosClicked += () => MostrarArquivos(); // MainForm.ArquivosTela.cs
        panel.GruposVisivel = _side.GruposVisivel;
        panel.GruposClicked += MostrarGrupos; // MainForm.Grupos.cs
        panel.NovidadesVisivel = _side.NovidadesVisivel;
        panel.NovidadesNovas = _side.NovidadesNovas;
        panel.NovidadesClicked += MostrarNovidades; // MainForm.Novidades.cs
        panel.MumuVisivel = _side.MumuVisivel;
        panel.MumuNovo = _side.MumuNovo;
        panel.MumuClicked += MostrarMumu; // MainForm.Mumu.cs
        panel.InsigniasVisivel = _side.InsigniasVisivel;
        panel.InsigniasNovas = _side.InsigniasNovas;
        panel.InsigniasClicked += MostrarFichario; // MainForm.Fichario.cs
        panel.ApoiarClicked += MostrarApoiar; // MainForm.Apoiar.cs
        panel.StageClicked += () => { HideFlyout(); ShowView(stage: true); };
        panel.SettingsClicked += () => { HideFlyout(); ZerarPedidoDoFichario(); ShowSettings(); };
        panel.ToggleClicked += () => { HideFlyout(); ToggleSidebar(); }; // o « » da barra flutuante a fixa aberta
        panel.FriendClicked += friend => ToggleWatchFriend(friend.Id);
        panel.FriendAvatarClicked += (amigo, foto) => { HideFlyout(); MostrarMenuAmigo(amigo, foto); };
        panel.TransmitClicked += () => { HideFlyout(); OpenTransmission(); };
        panel.ProfileClicked += () => { HideFlyout(); ShowSettingsAt("Perfil"); };
        panel.SelfClicked += () => { HideFlyout(); ToggleMyLive(); };
        panel.StopLiveClicked += () => { HideFlyout(); EncerrarLive("barra lateral"); };
        panel.ProblemClicked += () => { HideFlyout(); MarcarProblema(pedirNota: true); }; // MainForm.Telemetria.cs
        panel.DiagClicked += () => { HideFlyout(); ShowSettingsAt("Diagnóstico"); };
        panel.UpdateClicked += () => { HideFlyout(); _ = AtualizarPelaBarraAsync(); }; // MainForm.Atualizacao.cs
        panel.BellClicked += r => { HideFlyout(); MostrarMenuSino(r); }; // MainForm.Silencio.cs
        panel.AtividadeClicked += MostrarAtividades; // MainForm.Atividades.cs
        panel.ThemeClicked += _ => { HideFlyout(); ToggleTheme(Rectangle.Empty); }; // MainForm.Tema.cs
        panel.GroupFilterClicked += r => { HideFlyout(); MostrarMenuGrupos(r); }; // MainForm.Grupos.cs
        _flyout = flyout;
        AtualizarDicaDaBarra();
        SinalAtualizacao(); // a barra flutuante nasce já com o estado da atualização
        SinalSilencio(forcar: true);
        _ultimaAtividade = ""; // a barra flutuante nasce já com o ponto da atividade (no próximo segundo)
        TickTelemetria(); // a barra flutuante nasce já com o indicador do diagnóstico
        return flyout;
    }
}

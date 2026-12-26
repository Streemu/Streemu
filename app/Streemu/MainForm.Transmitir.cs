using Streemu.Ui;
using Streemu.Media;
using Streemu.Util;

namespace Streemu;

public sealed partial class MainForm
{
    readonly BufferedPanel _preparationHost = new() { Dock = DockStyle.Fill, Visible = false };
    GoLiveView? _preparation;
    HomeView? _homePage;
    bool _preparationView, _preparationChanging, _preparationBusy, _editingTransmission, _placingPreparation;
    SideView _beforePreparation = SideView.Home;
    readonly FlowLayoutPanel _liveControl = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
    readonly OwnLiveSummary _ownLiveStatus = new();
    readonly Button _ownPreview = new() { Text = "Ver sua prévia", AutoSize = true };
    readonly Button _changeSource = new() { Text = "Trocar fonte ou qualidade", AutoSize = true };
    readonly Button _backFromLive = new() { Text = "Voltar às lives", AutoSize = true };

    void InitPreparation()
    {
        Controls.Add(_preparationHost);
        Controls.SetChildIndex(_preparationHost, 0); // Fill depois da lateral no encaixe reverso do WinForms.
        _liveControl.Padding = new Padding(Dp(UiMetrics.PagePadding));
        _liveControl.Controls.AddRange([_backFromLive, _ownLiveStatus, _ownPreview, _changeSource, _convidadosBtn, _stopLive]);
        _backFromLive.Click += (_, _) => ReturnFromPreparation();
        _ownPreview.Click += (_, _) => ToggleMyLive();
        _changeSource.Click += (_, _) => OpenGoLive(true);
        Theme.Paint(_liveControl, new HashSet<Button>());
        Disposed += (_, _) => { if (_preparation is { IsDisposed: false }) _preparation.Dispose(); if (!_liveControl.IsDisposed) _liveControl.Dispose(); _hoverTimer.Dispose(); _liveThumbs.Dispose(); _flyout?.Dispose(); };
        _homePage!.PreparationSpaceChanged += PlacePreparation;
        VisibleChanged += (_, _) => PlacePreparation();
        SizeChanged += (_, _) => PlacePreparation();
        PlacePreparation();
    }

    void OpenGoLive(bool changing, string? convidarId = null)
    {
        if (_preparationBusy) return;
        if (ContaBloqueia()) return;
        if (!Visible && IsHandleCreated) ShowMain();
        if (_fullscreenStage) ToggleFullscreen();
        if (!_preparationView) _beforePreparation = _stageView ? SideView.Stage : _settingsView ? SideView.Settings : _filmeView ? SideView.Filme : SideView.Home;
        _preparationView = true;
        _editingTransmission = changing && _sender.Running;
        _prepColumn = ColumnPossible();
        _stageView = _prepColumn; _settingsView = _filmeView = false;
        if (TransmitirNaWeb)
        {
            // MainForm.TransmitirWeb.cs: a tela é a da casca, sem controle nem temporizador do WinForms. Se ela não cobrir, o ApplyView monta a de reserva com este rascunho
            AdotarPreparacaoNativa();
            PrepararRascunhoWeb(changing, convidarId);
        }
        else
        {
            EnsurePreparation(changing);
            _preparation!.RefreshFriends(ComNomesDaTela(_room?.Friends ?? []));
            if (convidarId != null) _preparation.Invite(convidarId);
        }
        ApplyView();
    }

    /// <summary>
    /// Transmitir/Sua transmissão da barra lateral, de qualquer tela (inclusive com o palco aberto): é a mesma linha que o #137 chamou de "Transmitir" na
    /// barra, aqui com uma linha só para os dois estados. O teste da barra (STREEMU_TEST_VIEW=encerrar) só conta o clique.
    /// </summary>
    void OpenTransmission()
    {
        if (_testeSemJanelaTransmitir) return;
        if (!_sender.Running) { OpenGoLive(false); return; }
        if (_preparationBusy) return;
        if (_fullscreenStage) ToggleFullscreen();
        if (!_preparationView) _beforePreparation = _stageView ? SideView.Stage : _settingsView ? SideView.Settings : _filmeView ? SideView.Filme : SideView.Home;
        _preparationView = true; _prepColumn = ColumnPossible(); _stageView = _prepColumn; _settingsView = _filmeView = false;
        _editingTransmission = false;
        ApplyView();
    }

    void EnsurePreparation(bool changing)
    {
        if (_preparation != null && _preparationChanging == changing) return;
        _preparation?.Dispose();
        _preparationChanging = changing;
        var current = changing ? _sender.Current : null;
        // tela de reserva de quem usa a interface nova: continua do que a web tinha escolhido (nulo na interface antiga, que nunca cria rascunho)
        var r = _rascunhoWeb != null || _convidadosDaQueCaiu != null ? GarantirRascunhoWeb(changing) : null;
        var daWeb = r == null ? null : r.FonteDesejada ?? (r.Selecionada == null ? null : _fontesWeb.Fonte(r.Selecionada));
        var view = new GoLiveView(daWeb ?? current?.Source, _state.GoLiveProcess, r?.Altura ?? (current?.Preset.IsSource == true ? 0 : current?.Preset.Height ?? _state.GoLiveHeight),
            r?.Fps ?? (current != null ? _sender.RequestedFps : _state.GoLiveFps), r?.Som ?? (current != null ? (int)current.Audio : _state.GoLiveAudio), changing, _room?.Friends.ToList() ?? [], null,
            [NovoInterruptorDaOfertaNaTransmissao(), Streemu.Ui.AjusteBlocos.Nota("Desligado, o aviso de 30 FPS aparece só na janela do Streemu."),
                NovoInterruptorDoFpsSegueCaptura(), Streemu.Ui.AjusteBlocos.Nota(NotaFpsSegueCaptura)]);
        _preparation = view;
        view.BackRequested += ReturnFromPreparation;
        view.SubmitRequested += async () => await SubmitPreparationAsync(view);
        if (r != null)
        {
            view.Restaurar(r.Privada, r.Marcados);
            view.EscolhidaPelaPessoa = daWeb != null && (r.FonteDaPessoa || r.FonteDesejada != null && r.DesejadaPelaPessoa); // na volta à casca a escolha dela continua dela
            view.SetFailure(r.Falha);
            if (!_preparationBusy) _rascunhoWeb = null; // a escolha passou para esta tela
        }
        if (_preparationBusy) view.SetBusy(true);
    }

    async Task SubmitPreparationAsync(GoLiveView view)
    {
        if (_preparationBusy || view.SelectedSource is not CaptureSource source) return;
        if (!_preparationView) _beforePreparation = SideView.Home;
        _preparationBusy = true; view.SetBusy(true); view.SetFailure(null);
        bool success = false;
        try
        {
            string? falha = await ExecutarPreparacaoAsync(source, view.SelectedPreset, view.AudioIndex, _preparationChanging, () => (view.Privada, view.ConvidadosIds));
            success = falha == null;
            if (!success && !view.IsDisposed) view.SetFailure(falha);
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested) { }
        catch (Exception ex) { if (!view.IsDisposed) view.SetFailure(FalhaAoPreparar(ex)); }
        finally { _preparationBusy = false; if (!view.IsDisposed) view.SetBusy(false); }
        if (success && !IsDisposed)
        {
            ReturnFromPreparation();
            // Uma live nova sempre começa pública; só o rascunho atual conserva a escolha ao voltar ou falhar.
            _preparation?.Dispose(); _preparation = null;
        }
    }

    static string FalhaAoPreparar(Exception ex) => "Não foi possível preparar a transmissão. " + ex.Message + " Confira a fonte e tente novamente.";

    /// <summary>
    /// O que "Começar a transmitir" e "Aplicar alteração" fazem, na tela WinForms e na web: confere a janela, guarda a escolha e começa (ou troca) a live pelos mesmos caminhos.
    /// Devolve nulo se deu certo, senão a frase do motivo. Quem chama cuida do <c>_preparationBusy</c>.
    /// </summary>
    async Task<string?> ExecutarPreparacaoAsync(CaptureSource source, Preset preset, int audio, bool trocando, Func<(bool Privada, IReadOnlyList<string> Convidados)> convite)
    {
        if (!source.StillExists()) return "A janela escolhida fechou. Abra o jogo e selecione a janela novamente.";
        RememberGoLive(source, preset, audio);
        bool success;
        if (trocando && _sender.Running && _sender.Current is { } current)
        {
            var next = current with { Source = source, Preset = preset, Audio = (AudioMode)audio };
            success = await ApplyPreparationChangeAsync(next);
        }
        else
        {
            var (privada, convidados) = convite();
            _comecarPrivada = privada; _convidarAoComecar = convidados.ToList();
            await StartWithAsync(source, preset, audio);
            success = _sender.Running;
        }
        if (success) return null;
        return trocando
            ? _sender.Running
                ? "Não foi possível trocar a fonte ou a qualidade. A transmissão continua como estava. Confira a janela escolhida e tente novamente."
                : "A transmissão parou durante a troca. Confira a fonte escolhida e tente começar novamente."
            : _sendStatus.Text + " Confira a fonte escolhida e tente novamente.";
    }

    async Task<bool> ApplyPreparationChangeAsync(StreamSender.Settings next)
    {
        var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        // a troca do app (FPS automático) que termina no meio da espera não é a troca da pessoa: ignora e espera a dela
        void Changed(bool interna) { if (!interna) finished.TrySetResult(_sender.Running && _sender.Current is { } actual
            && actual.Source.Handle == next.Source.Handle && actual.Source.IsWindow == next.Source.IsWindow
            && _sender.RequestedFps == next.Preset.Fps && actual.Preset.Height == next.Preset.Height && actual.Audio == next.Audio); }
        void Stopped() => finished.TrySetResult(false);
        _sender.Reconfigured += Changed; _sender.Stopped += Stopped;
        try { _sender.Reconfigure(next); return await finished.Task.WaitAsync(_closing.Token); }
        finally { _sender.Reconfigured -= Changed; _sender.Stopped -= Stopped; }
    }

    void ReturnFromPreparation()
    {
        if (_preparationBusy) return;
        _preparationView = false; _prepColumn = false;
        _stageView = _beforePreparation == SideView.Stage && (_playerStage?.Count ?? 0) > 0;
        _settingsView = _beforePreparation == SideView.Settings;
        _filmeView = _beforePreparation == SideView.Filme;
        ApplyView();
    }

    void PlacePreparation()
    {
        if (_homePage == null || _placingPreparation || IsDisposed) return;
        _placingPreparation = true;
        try { PlacePreparationCore(); }
        finally { _placingPreparation = false; }
    }

    /// <summary>Os botões do painel "Sua transmissão" ocupam a largura toda, como no desenho, e "Parar transmissão" é o vermelho (a ação que derruba a live).</summary>
    void FitLiveControlWidths()
    {
        int width = Math.Max(Dp(160), _liveControl.ClientSize.Width - _liveControl.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth);
        _ownLiveStatus.FitWidth(width);
        foreach (var button in new[] { _backFromLive, _ownPreview, _changeSource, _convidadosBtn, _stopLive })
        {
            button.AutoSize = false;
            button.Size = new Size(width, Dp(UiMetrics.ActionHeight));
        }
        _stopLive.BackColor = Theme.Error;
        _stopLive.FlatAppearance.MouseOverBackColor = ControlPaint.Light(Theme.Error, .15f);
        _stopLive.ForeColor = Theme.AccentText;
    }

    /// <summary>
    /// Preparação em coluna (desenho): com o palco de lives aberto e janela larga, "Transmitir" não cobre as lives: o painel vira uma coluna à direita e
    /// o palco fica com o resto (<see cref="VideoArea"/>). Sem espaço, ou sem lives, continua a página cheia de sempre.
    /// </summary>
    bool _prepColumn;

    // só o palco antigo divide a janela: o da casca mora na própria casca, que é quem mostra o Transmitir
    bool ColumnPossible() => _stageView && _playerStage is Streemu.Ui.Multistream.PlayerStage { Count: > 0 } && ClientSize.Width - (_side.Visible ? _side.Width : 0) >= Dp(UiMetrics.PreparationColumnWidth + 40 + 520); // coluna + ao menos 520 dp para os vídeos

    int PrepColumnWidth => Dp(UiMetrics.PreparationColumnWidth + 40);

    void PlaceHostAsColumnOrPage()
    {
        PlaceCascaAsColumnOrPage(); // MainForm.TransmitirWeb.cs: com a interface nova a coluna é a casca, na mesma medida
        if (_preparationView && _prepColumn)
        {
            _preparationHost.Dock = DockStyle.None;
            int left = _side.Visible ? _side.Width : 0, width = PrepColumnWidth;
            _preparationHost.Bounds = new Rectangle(ClientSize.Width - width, 0, width, ClientSize.Height);
            _preparationHost.BringToFront();
        }
        else if (_preparationHost.Dock != DockStyle.Fill) { _preparationHost.Dock = DockStyle.Fill; Controls.SetChildIndex(_preparationHost, 0); }
    }

    void PlacePreparationCore()
    {
        var home = _homePage!;
        bool active = _sender.Running;
        PlaceHostAsColumnOrPage();
        AjustarSugestaoNaTela(); // MainForm.Sugestao30Fps.cs: na tela Transmitir da casca a oferta é a da página
        if (_cascaCobre && !PaginaDeTesteDaCasca) // a casca é a tela: nada da preparação WinForms é criado nem liga temporizador (MainForm.TransmitirWeb.cs)
        {
            AdotarPreparacaoNativa();
            if (_preparation != null) _preparation.Visible = false;
            _liveControl.Visible = false;
            return;
        }
        Control? target = _preparationView ? _preparationHost : _homeHost.Visible && home.HasPreparationSpace ? home.PreparationHost : null;
        if (target == null) { if (_preparation != null) _preparation.Visible = false; _liveControl.Visible = false; return; }
        if (active && !_editingTransmission && !_preparationBusy)
        {
            if (_preparation != null) _preparation.Visible = false;
            if (_liveControl.Parent != target) target.Controls.Add(_liveControl);
            _liveControl.Visible = true;
            _ownLiveStatus.Update(_liveGame, LiveQuality, WatchingCount);
            FitLiveControlWidths();
            _ownPreview.Text = _myLive?.Running == true ? "Fechar sua prévia" : "Ver sua prévia";
            _convidadosBtn.Visible = Privada.Ligada;
            _stopLive.Visible = true;
            return;
        }
        _liveControl.Visible = false;
        if (target == home.PreparationHost && TransmitirNaWeb) // o Início não tem rascunho próprio com a interface nova: Transmitir é a tela da casca
        {
            if (_preparation != null) _preparation.Visible = false;
            return;
        }
        // ocupado e sem tela: a casca caiu (ou a chave desligou, ou a conta reabriu a tela) no meio de "Preparando…". Ela nasce ocupada, com o que a web tinha escolhido
        if (_preparation == null || !_preparationBusy) EnsurePreparation(_preparationBusy ? _rascunhoWeb?.Trocando ?? (active && _editingTransmission) : active && _editingTransmission);
        if (_preparation!.Parent != target) target.Controls.Add(_preparation);
        _preparation.SetInline(target != _preparationHost || _prepColumn, showBack: _prepColumn);
        _preparation.Visible = true;
        _preparation.RefreshActivity();
        _preparation.BringToFront();
    }
}

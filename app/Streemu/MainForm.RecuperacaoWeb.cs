using System.Diagnostics;
using Streemu.Telemetria;
using Streemu.Ui;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// A casca das telas que não abriu, na mesma sessão (spec 053, 4.5): o aviso, a nova tentativa sozinha e a do botão. Quando tentar e quantas vezes é da <see cref="TentativasDaCasca"/>; aqui se diz se o
/// momento serve (app parado e, sozinha, só na tela inicial ou com a janela fora de vista) e se faz a troca.
/// <para>Sem conta a janela é a tela de entrada: sozinha não começa nem troca, para não apagar o código que a pessoa está digitando; o botão vale.</para>
/// <para>A tentativa sobe num painel fora da janela, com a WinForms à vista e utilizável. Só quando a página está pronta o navegador passa para o painel da casca; se a live ou um pedido começar no
/// meio, ela é largada sem trocar nada.</para>
/// </summary>
public sealed partial class MainForm
{
    TentativasDaCasca _tentativasDaCasca = new(() => TimeSpan.FromMilliseconds(Environment.TickCount64));
    CascaWeb? _cascaEmProva;
    BufferedPanel? _hostDaProva;
    Stopwatch? _provaRelogio;
    bool _provaPeloBotao, _provaDoBotaoFalhou;

    MotivoDoFallbackWeb? _avisoDaCasca;
    /// <summary>O aviso é um por sessão: fechado, ou a casca voltou, não aparece de novo.</summary>
    bool _avisoDaCascaFechado;

    readonly FlowLayoutPanel _faixaDaCasca = new() { Dock = DockStyle.Top, AutoSize = true, Visible = false, WrapContents = true, Padding = new Padding(12, 6, 12, 6) };
    readonly Label _faixaDaCascaTexto = new() { AutoSize = true, Padding = new Padding(0, 7, 10, 0) };
    readonly Button _faixaDaCascaTentar = new() { Text = AvisoDaCasca.Botao, AutoSize = true };
    readonly Button _faixaDaCascaFechar = new() { Text = AvisoDaCasca.Fechar, AutoSize = true };
    /// <summary>O botão ao lado da opção em Sistema (MainForm.ConviteInterface.cs): "Tentar de novo" ou, sem o WebView2, "Instalar".</summary>
    readonly Button _interfaceNovaTentar = new() { Text = AvisoDaCasca.Botao, AutoSize = true, Visible = false };
    bool _interfaceNovaTentarNaTela;

    /// <summary>
    /// Live ou assistir começando: o <c>Idle</c> ainda não os vê (o envio só fica de pé segundos depois do clique, depois do ffmpeg, da captura e do teste do encoder, e a ligação de quem assiste só entra
    /// na lista depois de criada). Somam o <c>ToggleTransmitAsync</c> e o <c>WatchAsync</c>. Só a thread da tela mexe.
    /// </summary>
    int _liveComecando;

    /// <summary>Uma tentativa nova agora seria uma troca no meio de alguma coisa? Live, assistir (também começando), pedido pendente, filme, arquivo ou atualização: espera.</summary>
    bool AppParadoParaRecuperar => AppParadoParaTrocar && !TransferindoArquivo && !CartaoInstalandoWebView2 && !_preparationBusy && _liveComecando == 0;

    /// <summary><paramref name="peloBotao"/>: a pessoa pediu, então vale em qualquer tela; sozinha, fora da entrada e só na inicial ou com a janela fora de vista (não troca a tela debaixo de quem está usando).</summary>
    bool PodeRecuperar(bool peloBotao) =>
        IsHandleCreated && !IsDisposed && PacoteWebEmbutido && TentativasDaCasca.SeTenta(CascaWeb.Sessao.Fallback) && !CascaWeb.Sessao.Pegajoso
        && ChaveInterfaceWeb.LigadaNaChave && ChaveInterfaceWeb.QueridaNaConta && AmbienteWeb.Disponivel() && AppParadoParaRecuperar
        && (peloBotao || !_entradaPedida && !LinkDaLiveEmEspera && (!JanelaAVista || VistaAtual() == SideView.Home));

    void AoFalharACascaDasTelas(MotivoDoFallbackWeb motivo)
    {
        _tentativasDaCasca.Falhou(motivo);
        if (!_avisoDaCascaFechado) _avisoDaCasca = motivo;
    }

    /// <summary>A falta do WebView2 era passageira (spec 053, 4.10): a casca entra na recuperação de sempre (4.5), que só troca com o app parado, e o aviso de falta sai.</summary>
    void AFaltaDoRuntimeNaoSeConfirmou()
    {
        if (!CascaWeb.Sessao.FaltaNaoSeConfirmou()) return;
        _tentativasDaCasca.Falhou(MotivoDoFallbackWeb.CriarFalhou);
        _avisoDaCasca = null;
        AtualizarAvisoDaCasca();
    }

    /// <summary>Do tique de 1 s. Instância de teste automático não tenta nem avisa sozinha (quem testa chama <see cref="AvancarRecuperacao"/>).</summary>
    void TickDaRecuperacao()
    {
        if (!Automated) AvancarRecuperacao();
    }

    void AvancarRecuperacao()
    {
        if (IsDisposed) return;
        if (_cascaEmProva != null) ConcluirOuLargarAProva();
        else if (_tentativasDaCasca.Devida && PodeRecuperar(peloBotao: false) && _tentativasDaCasca.ComecarAutomatica()) IniciarProvaDaCasca(peloBotao: false);
        AtualizarAvisoDaCasca();
    }

    /// <summary>O "Tentar de novo" (aviso e Sistema). Não conta no teto das tentativas sozinhas.</summary>
    void TentarCascaDeNovo()
    {
        if (_cascaEmProva != null) _provaPeloBotao = true; // já há uma correndo: agora é pedida pela pessoa
        else if (PodeRecuperar(peloBotao: true) && _tentativasDaCasca.ComecarManual()) IniciarProvaDaCasca(peloBotao: true);
        AtualizarAvisoDaCasca();
        AtualizarOpcaoInterfaceNova();
    }

    void IniciarProvaDaCasca(bool peloBotao)
    {
        Log.Info($"Interface web: tento abrir a interface nova de novo ({(peloBotao ? "pelo botão" : "sozinho")}), com a de sempre na tela.");
        _provaPeloBotao = peloBotao;
        _provaDoBotaoFalhou = false;
        _provaRelogio = Stopwatch.StartNew();
        // fora da janela, mas "visível": o navegador carrega e a página roda sem cobrir nada (como o painel da barra antes de ela desenhar)
        var host = _hostDaProva = new BufferedPanel { Dock = DockStyle.None, TabStop = false, BackColor = FundoDaTelaDaCasca };
        host.Bounds = new Rectangle(-(ClientSize.Width + 6000), 0, Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height));
        Controls.Add(host);
        var casca = _cascaEmProva = NovaCascaWeb(host, deProva: true);
        void Conferir() { if (IsHandleCreated && !IsDisposed) BeginInvoke(() => { if (_cascaEmProva == casca) { ConcluirOuLargarAProva(); AtualizarAvisoDaCasca(); } }); } // fora do evento do navegador
        casca.PaginaPronta += Conferir;
        casca.PaginaIniciada += Conferir;
        _ = casca.IniciarAsync(); // não lança; a falha chega pelo CaiuParaWinForms
    }

    void ConcluirOuLargarAProva()
    {
        if (_cascaEmProva is not { } casca) return;
        try { ConcluirAProva(casca); }
        catch (Exception e) // sem isto a tentativa ficava pendurada, o tique repetia a exceção a cada segundo e o botão parava em "Abrindo..."
        {
            Log.Info($"Interface web: a nova tentativa quebrou ({e.GetType().Name}).");
            if (_cascaEmProva == casca) FalhouAProvaDaCasca(casca, MotivoDoFallbackWeb.CriarFalhou); // ainda não era a casca das telas; depois da troca ela já está no lugar e fica
        }
    }

    void ConcluirAProva(CascaWeb casca)
    {
        if (!PodeRecuperar(_provaPeloBotao))
        {
            LargarProvaDaCasca();
            _tentativasDaCasca.Descartar(); // não gastou: volta a valer quando o app parar
            Log.Info("Interface web: larguei a nova tentativa sem trocar a tela (o app deixou de estar parado ou a tela mudou).");
            return;
        }
        if (!(casca.EmPe && casca.Carregou && (PaginaDeTesteDaCasca || casca.Iniciou)))
        {
            if (_provaRelogio!.Elapsed > casca.Prazo + CascaWeb.PrazoDoInicio)
            {
                Log.Info($"Interface web: a nova tentativa passou do prazo total (navegador {(casca.EmPe ? "de pé" : "ausente")}, página {(casca.Carregou ? "carregada" : "não carregada")}, {(casca.Iniciou ? "iniciada" : "não iniciada")}).");
                FalhouAProvaDaCasca(casca, MotivoDoFallbackWeb.CriarDemorou);
            }
            return;
        }
        if (CascaWeb.Sessao.FicariaPegajoso(casca.QuedasDaTentativa))
        {
            Log.Info("Interface web: a nova tentativa abriu, mas com a queda dela a sessão chega a duas quedas; fico na interface de sempre.");
            FalhouAProvaDaCasca(casca, MotivoDoFallbackWeb.ProcessoCaiu); // promovida, o ApplyView a esconderia na hora, com a telemetria dizendo "recuperada"
            return;
        }
        double ms = _provaRelogio!.Elapsed.TotalMilliseconds;
        var host = _hostDaProva!;
        if (!_cascaNoLugar)
        {
            _cascaHost.BackColor = FundoDaTelaDaCasca;
            Controls.Add(_cascaHost);
            _cascaNoLugar = true;
            CorrigirOrdemDoEncaixe();
        }
        if (!casca.Promover(_cascaHost)) { FalhouAProvaDaCasca(casca, MotivoDoFallbackWeb.CriarFalhou); return; }
        // daqui em diante ela É a casca das telas: o estado primeiro (nada disto lança), o resto depois
        _cascaEmProva = null; _hostDaProva = null; _provaRelogio = null;
        _cascaWeb = casca;
        _cascaPaginaPronta = true;
        _tentativasDaCasca.Recuperou();
        _avisoDaCasca = null;
        _avisoDaCascaFechado = true;
        // o painel sai da janela já, mas só é descartado depois do que a casca tinha posto na fila dele (CascaWeb.Adiar): o Dispose joga fora os pendentes e a página esperaria a resposta até o prazo dela.
        // O Remove não destrói o handle (o WinForms o guarda na janela de estacionamento), então a fila continua andando
        Controls.Remove(host);
        Disposed += (_, _) => host.Dispose(); // a janela pode fechar antes da vez da fila
        // primeiro pela fila do próprio painel, depois pela da janela: um BeginInvoke da janela pedido daqui (que roda dentro de outro) passaria na frente, porque o WinForms esvazia a fila dela de uma vez
        if (host.IsHandleCreated) host.BeginInvoke(() => { if (IsHandleCreated && !IsDisposed) BeginInvoke(() => host.Dispose()); });
        else host.Dispose();
        RecuperarBarraEMenu();
        casca.AtualizarEscala();
        ApplyView(); // a casca cobre a vista de agora, avisa a página de qual é (tela.aberta) e sobe a barra
        casca.EmitirConfigMudou();
        AtualizarOpcaoInterfaceNova();
        Log.Info("Interface web: a nova tentativa abriu e a interface nova voltou.");
        CascaWeb.Telemetria?.Invoke(InterfaceNovaEventos.TipoRecuperada, InterfaceNovaEventos.Recuperada(_provaPeloBotao, _tentativasDaCasca.Tentativa, ms));
    }

    void FalhouAProvaDaCasca(CascaWeb casca, MotivoDoFallbackWeb motivo)
    {
        if (_cascaEmProva != casca) return;
        _provaDoBotaoFalhou = _provaPeloBotao;
        LargarProvaDaCasca();
        _tentativasDaCasca.FalhouATentativa(); // qualquer que seja o motivo dela: o da sessão continua o de antes
        _avisoDaCasca ??= motivo; // a falta que não se confirmou tirou o aviso: se a volta falhar, a pessoa fica sabendo
        AtualizarAvisoDaCasca();
        AtualizarOpcaoInterfaceNova();
    }

    void LargarProvaDaCasca()
    {
        var casca = _cascaEmProva;
        var host = _hostDaProva;
        _cascaEmProva = null; _hostDaProva = null; _provaRelogio = null;
        if (casca is { QuedasDaTentativa: > 0 }) CascaWeb.Sessao.AnotarQuedaEmTentativa();
        casca?.Dispose();
        if (host == null) return;
        if (!IsDisposed) Controls.Remove(host);
        host.Dispose();
    }

    /// <summary>A barra lateral e a janela de menus que desistiram junto voltam com a casca (a barra com queda de processo continua de fora).</summary>
    void RecuperarBarraEMenu()
    {
        if (_barraDesistiu && !_barraSessao.Pegajoso && _barraSessao.Fallback != MotivoDoFallbackWeb.ProcessoCaiu)
        {
            _barraSessao = new EstadoDaCasca();
            _barraDesistiu = false; // o ApplyView a sobe de novo
        }
        if (_janelaDePagina is { Desistiu: true } janela)
        {
            _janelaDePagina = null; // o próximo menu cria outra
            janela.Dispose();
        }
    }

    // ------------------------------------------------------------------ o aviso

    /// <summary>Uma faixa no topo, como a do diagnóstico: não bloqueia, não rouba o foco e nunca aparece sobre o jogo. Nunca durante a live: espera ela acabar.</summary>
    void AtualizarAvisoDaCasca()
    {
        if (_avisoDaCasca != null && _cascaPaginaPronta) _avisoDaCascaFechado = true; // voltou sozinha (entrou de novo numa tela depois de uma queda): se cair outra vez, não avisa duas
        // sem o WebView2, o aviso que fala na interface antiga não aparece para quem é novo (o cartão que instala já pede o componente) nem enquanto a pessoa adiou o cartão (spec 053, 4.13)
        bool quer = _avisoDaCasca != null && !_avisoDaCascaFechado && ChaveInterfaceWeb.QueridaNaConta && AppParadoParaRecuperar
            && !(_avisoDaCasca == MotivoDoFallbackWeb.RuntimeAusente && (_state.NasceuNaInterfaceNova || OfertaDoWebView2Adiada));
        if (!quer)
        {
            if (_faixaDaCascaNaTela) MostrarFaixaDaCasca(false);
            return;
        }
        var motivo = _avisoDaCasca!.Value;
        bool abrindo = _cascaEmProva != null && _provaPeloBotao, desistiu = FalhasDaCasca.PcDesistiu;
        MontarFaixaDaCasca();
        string texto = _provaDoBotaoFalhou ? AvisoDaCasca.NaoAbriuDeNovo : AvisoDaCasca.Texto(motivo, desistiu);
        if (_faixaDaCascaTexto.Text != texto) _faixaDaCascaTexto.Text = texto;
        _faixaDaCascaTexto.MaximumSize = new Size(Math.Max(UiScale.Dp(this, 200), ClientSize.Width - UiScale.Dp(this, 40)), 0);
        _faixaDaCascaTentar.Visible = !desistiu && TentativasDaCasca.SeTenta(CascaWeb.Sessao.Fallback);
        _faixaDaCascaTentar.Text = abrindo ? AvisoDaCasca.Abrindo : AvisoDaCasca.Botao;
        _faixaDaCascaTentar.Enabled = !abrindo;
        if (!_faixaDaCascaNaTela) MostrarFaixaDaCasca(true);
    }

    /// <summary>O <c>Visible</c> do controle responde falso com a janela na bandeja: aqui vale o que foi pedido.</summary>
    bool _faixaDaCascaNaTela;

    void MostrarFaixaDaCasca(bool mostrar)
    {
        _faixaDaCascaNaTela = _faixaDaCasca.Visible = mostrar;
        CorrigirOrdemDoEncaixe();
        AjustarAlturaMinima();
    }

    void MontarFaixaDaCasca()
    {
        if (_faixaDaCasca.Parent == this) return;
        Theme.StyleButton(_faixaDaCascaTentar, true); Theme.StyleButton(_faixaDaCascaFechar, false);
        _faixaDaCascaTentar.Click += (_, _) => TentarCascaDeNovo();
        _faixaDaCascaFechar.Click += (_, _) => { _avisoDaCascaFechado = true; AtualizarAvisoDaCasca(); };
        _faixaDaCasca.BackColor = Theme.SurfaceRaised;
        _faixaDaCascaTexto.ForeColor = Theme.Text;
        _faixaDaCasca.Controls.AddRange(new Control[] { _faixaDaCascaTexto, _faixaDaCascaTentar, _faixaDaCascaFechar });
        Controls.Add(_faixaDaCasca);
        _faixaDaCasca.SendToBack();
    }
}

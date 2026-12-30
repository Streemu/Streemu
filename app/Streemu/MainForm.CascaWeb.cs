using Streemu.Ui;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// A casca WebView2 da interface na janela principal (spec 048, F2; <see cref="CascaWeb"/>). <b>Atrás da chave</b>: o host (<c>Dock=Fill</c>, escondido) ocupa a área da tela e só aparece quando a tela atual está
/// em <see cref="TelasDaCasca"/> (desde a F5, só a Novidades; as outras seguem WinForms). Com a chave desligada (<see cref="ChaveInterfaceWeb"/>: <c>STREEMU_UI</c> ou a chave da conta) nada nasce:
/// nem o host entra na janela, nem o ambiente da WebView2. A casca só desenha: conta, live e player continuam na <c>MainForm</c>, e o fallback para o WinForms não mexe em nada deles.
/// <para>Teste (Debug ou teste automático): <c>STREEMU_TEST_CASCA_PAGINA=1</c> (com <c>STREEMU_UI=web</c>) abre a casca com uma página de teste (dois campos e um botão) no lugar de uma tela migrada.</para>
/// </summary>
public sealed partial class MainForm
{
    readonly BufferedPanel _cascaHost = new() { Dock = DockStyle.Fill, Visible = false };
    CascaWeb? _cascaWeb;
    bool _cascaNoLugar, _cascaIniciando;
    bool _cascaJaCriada; // a primeira criação logo depois de uma atualização ganha o prazo longo
    /// <summary>A página real já carregou (para os avisos <c>tela.aberta</c> e <c>novidades.aberta</c> só saírem quando ela existe).</summary>
    bool _cascaPaginaPronta;
    /// <summary>A tela que estava na casca na última sincronização (nulo = nenhuma): para avisar a página só na entrada, não a cada ApplyView.</summary>
    string? _telaNaCasca;
    Action? _aoMudarChaveWeb;

    static bool PaginaDeTesteDaCasca => Binarios.SubstituicaoLiberada && Environment.GetEnvironmentVariable("STREEMU_TEST_CASCA_PAGINA") == "1";

    /// <summary>
    /// O nome da tela atual na casca, ou nulo se a tela é do WinForms: a página de teste vence; depois, a rota da vista (<see cref="RotasDaCasca"/>), só se ela está migrada
    /// (MainForm.ModulosWeb.cs).
    /// </summary>
    string? TelaDaCasca() =>
        PaginaDeTesteDaCasca ? "teste"
        : PacoteWebEmbutido && RotaDaVistaAtual() is { } rota && TelasDaCasca.EstaMigrada(rota) ? rota
        : null;

    /// <summary>Build dev sem a pasta <c>web/</c> não embute a página: a casca abriria em branco, então a Novidades fica no WinForms (o aviso STREEMU_WEB do build já diz isso).</summary>
    static readonly Lazy<bool> _pacoteWeb = new(() => RecursosWeb.PaginaInicial().Length > 0);
    static bool PacoteWebEmbutido => _pacoteWeb.Value;

    /// <summary>A tela de Configurações é a vista de agora (fora da preparação de uma live).</summary>
    bool ConfiguracoesNaCasca => _settingsView && !_preparationView;

    /// <summary>Chamado no BuildShell: liga os avisos (chave, escala, janela escondida) e, só com a chave ligada e uma tela migrada, cria a casca. Com a chave desligada não cria nada.</summary>
    void AdicionarCascaWeb()
    {
        RegistrarTelasDaCasca(); // MainForm.ModulosWeb.cs
        CascaWeb.Telemetria = (tipo, dados) => _teleSessao?.Evento(tipo, dados); // Telemetria/InterfaceWebFallback.cs; a sessão local respeita diagnóstico desligado e modo anônimo
        var soltarFalhas = FalhasDaCasca.Ligar(_state, s => { if (Automated) return; if (InvokeRequired) Ui(s.Save); else s.Save(); }); // spec 053, 4.5: falhas seguidas da casca neste PC, no estado.json (teste automático nunca grava; fora da thread da tela, o Save vai para ela, como o resto do _state)
        // a última resposta do servidor sobre a interface nova, lembrada neste PC. Instância de teste (--local, STREEMU_TEST_DIR) nasce como instalação nova e não grava
        var soltarChave = Automated ? null : ChaveInterfaceWeb.Ligar(_state, s => { if (InvokeRequired) Ui(s.Save); else s.Save(); });
        FormClosed += (_, _) => FalhasDaCasca.AoFecharSessao(CascaWeb.Sessao); // fechou de verdade (FormClosed não vem quando só vai para a bandeja): sessão boa zera as falhas seguidas do PC
        _aoMudarChaveWeb = () => Ui(ApplyView); // a chave vem da thread da leitura da conta. ApplyView (que chama o SincronizarCascaWeb) e não só ele: mostrar/esconder o host da Novidades precisa passar pelo CorrigirOrdemDoEncaixe do fim dele
        ChaveInterfaceWeb.Mudou += _aoMudarChaveWeb;
        UiScale.Changed += AtualizarEscalaDaCasca;
        Theme.Changed += AoMudarOTemaDaCasca; // o fundo do host e da WebView2 não é um Theme.Surface: o ThemeSwitch não o troca sozinho
        LigarAvisosDeConfigWeb(); // config.mudou também para as opções de Live, Assistir e Sistema (MainForm.ConfigWeb.cs)
        Disposed += (_, _) => { LargarProvaDaCasca(); _dialogos?.CancelarTudo(); soltarFalhas(); soltarChave?.Invoke(); ChaveInterfaceWeb.Mudou -= _aoMudarChaveWeb; UiScale.Changed -= AtualizarEscalaDaCasca; Theme.Changed -= AoMudarOTemaDaCasca; DescartarCascaWeb(); CascaWeb.EncerrarSessao(); if (!_cascaNoLugar) _cascaHost.Dispose(); };
        DpiChanged += (_, _) => BeginInvoke(AtualizarEscalaDaCasca); // outro monitor: a compensação de 1,12 (UiScale.Factor) pode mudar
        VisibleChanged += (_, _) => AtualizarOlharDaCasca();
        SizeChanged += (_, _) => AtualizarOlharDaCasca(); // minimizar muda WindowState
        Shown += (_, _) => { SincronizarCascaWeb(); PintarSuperficieDaCasca(); };
    }

    /// <summary>Chamado a cada <see cref="ApplyView"/> e quando a chave muda: mostra o host só se a tela atual é migrada e a casca pode abrir; cria a casca ao precisar e a descarta com a chave desligada.</summary>
    void SincronizarCascaWeb()
    {
        SincronizarEntrada(); // MainForm.ContaWeb.cs: antes de decidir a tela, onde está a entrada
        if (!_settingsView) { ZerarPedidoDoFichario(); _categoriaPedidaNaWeb = null; } // os pedidos do fichário e de uma aba valem só até sair das Configurações (MainForm.ConfigWeb.cs)
        if (!ChaveInterfaceWeb.Ligada)
        {
            if (_cascaWeb != null || _cascaNoLugar) { DescartarCascaWeb(); CobrirHostDaVista(); } // a chave desligou com a tela aberta: volta a de sempre
            return;
        }
        var tela = TelaDaCasca();
        // depois de uma queda de processo (e só ela), a próxima entrada numa tela migrada tenta de novo; duas quedas na sessão = pegajoso (EstadoDaCasca.PodeEntrar)
        bool quer = CascaWeb.Sessao.PodeEntrar(tela != null && (TelasDaCasca.EstaMigrada(tela) || PaginaDeTesteDaCasca));
        if (quer && !_cascaNoLugar)
        {
            _cascaNoLugar = true;
            _cascaHost.BackColor = FundoDaTelaDaCasca;
            Controls.Add(_cascaHost);
            CorrigirOrdemDoEncaixe();
        }
        if (quer && tela != _telaNaCasca && IsHandleCreated) _pintarSuperficieDaCasca = true; // a cada entrada numa tela da casca (também de uma para outra: o vão acontece na troca de página); a pintura sai depois do layout
        _cascaHost.Visible = _cascaCobre = quer;
        // o ApplyView já deixou cada host como a vista pede; o da vista atual fica escondido enquanto a casca é a tela. Se a casca cair, o ApplyView mostra o de sempre (CaiuParaWinForms)
        CobrirHostDaVista();
        // entrou numa tela da casca com a página já de pé (voltou, ou trocou de uma para outra): ela precisa saber qual é e, nas Novidades, perguntar de novo o que foi marcado ao sair.
        // Na primeira entrada ela mesma pergunta ao carregar (o app.iniciar devolve a tela de agora)
        string? agora = quer ? tela : null, antes = _telaNaCasca;
        bool entrou = agora != null && agora != _telaNaCasca && _cascaPaginaPronta;
        // saiu da casca para uma tela WinForms (Início, Transmitir, Assistir, o Perfil de sempre...): a página não percebe sozinha (o visibilityState segue "visible" com o host escondido) e o fichário
        // seguia vivo escondido, com a ambiência tocando nas outras telas. O aviso a faz soltá-lo; a volta é o tela.aberta de sempre (entrou), que o monta de novo
        bool saiu = agora == null && _telaNaCasca != null && _cascaPaginaPronta;
        _telaNaCasca = agora;
        if (agora != RotasDaCasca.Inicio) FecharPainelDoTransmitir(); // MainForm.TransmitirWeb.cs
        if (saiu) _cascaWeb?.EmitirTelaFechada(); // antes do AtualizarOlharDaCasca: a política só suspende o navegador 5 s depois dele, tempo de sobra para a página desmontar
        if (agora != "configuracoes")
        {
            _paginaNaCasca = ""; // a categoria da web só vale com as Configurações na casca; a página avisa de novo ao voltar
            FecharRegistroDaCasca();
        }
        if (quer && _cascaWeb == null && !_cascaIniciando && IsHandleCreated) IniciarCascaWeb();
        AtualizarOlharDaCasca(); // antes do aviso: o navegador tem de estar retomado quando a mensagem chegar
        if (entrou && agora != "teste")
        {
            if (agora == "fichario") EmitirFicharioAberto(); else _cascaWeb?.EmitirTelaAberta(agora!); // MainForm.FicharioWeb.cs
            if (agora == "novidades") _cascaWeb?.EmitirEvento(Ponte.EventoNovidadesAberta, new System.Text.Json.Nodes.JsonObject()); // mantido da F5 (compatibilidade): quem só escuta as Novidades continua funcionando
            AvisarModuloDaTelaAtual();
        }
        if (antes != null && agora != antes) _dialogos?.CancelarDaTela(caixaPerdida: agora == null); // a pergunta era da tela que saiu
        SincronizarPalcoDoCinema(); // MainForm.CinemaWeb.cs
        PalcoDaCasca?.Relayout(); // MainForm.PalcoWeb.cs: o palco entrou ou saiu da vista
    }

    /// <summary>A entrada numa tela da casca pediu a pintura da superfície; sai no <see cref="PintarSuperficieDaCasca"/>, depois do layout (antes dele o host pode ter o retângulo velho).</summary>
    bool _pintarSuperficieDaCasca;

    /// <summary>
    /// O fundo que as telas da casca desenham de verdade: o <c>--tela-fundo</c> (web/src/telas.css liga <c>--surface</c> a ele), que é só da web e difere do <see cref="Theme.Surface"/> do WinForms. Pintar o vão de
    /// <see cref="Theme.Surface"/> deixaria um retângulo de outra cor aparecendo no vão da troca de página. Os valores são os de <c>CoresDaTela</c> em tests/WebTokens (mude os dois juntos).
    /// </summary>
    static Color FundoDaTelaDaCasca => FundoDasTelas.De(Theme.IsLight);

    /// <summary>O tema mudou: o host e a WebView2 da casca (que nascem com o fundo das telas) acompanham, como o fichário faz em <c>AoMudarOTemaDoFichario</c>.</summary>
    void AoMudarOTemaDaCasca()
    {
        _cascaHost.BackColor = FundoDaTelaDaCasca;
        _cascaWeb?.DefinirFundo(FundoDaTelaDaCasca);
    }

    /// <summary>
    /// Pinta de <see cref="FundoDaTelaDaCasca"/>, na superfície sob o host da casca, o que ficou pedido pelo <see cref="SincronizarCascaWeb"/>. Chamado DEPOIS do <c>PerformLayout</c> (ApplyView, Shown): o host oculto não entra no
    /// layout, então o <c>Bounds</c> dele só vale com o host visível e a janela já refeita (ex.: janela larga, Novidades para Configurações: a barra recolhe e o conteúdo alarga). Os filhos da janela (WS_CLIPCHILDREN) ficam fora de
    /// qualquer pintura do pai, então sob a WebView2 sobrava o último pixel que o Início do WinForms deixou ali; quando ela trocava de página e deixava de compor por ~100 ms, esse pixel velho aparecia (quadro salvo do
    /// <c>--piscada-check --par-novidades</c>: o "Ninguém está transmitindo" com a barra em trilho entre Novidades e Configurações). Com a superfície já na cor da tela, o mesmo vão mostra o fundo liso.
    /// <para>Pinta pelo DC do próprio host, <b>sem</b> recorte de filhos (<c>DCX_CLIPSIBLINGS</c> só, para não passar por cima da barra ou de outro irmão): janela e host dividem a mesma superfície do DWM, e o pixel velho está
    /// justo sob a WebView2, filha do host. Assim não se mexe no estilo da janela (que dispararia WM_STYLECHANGING/CHANGED e repintaria os filhos GDI).</para>
    /// </summary>
    void PintarSuperficieDaCasca()
    {
        if (!_pintarSuperficieDaCasca) return;
        if (!_cascaHost.Visible || !_cascaHost.IsHandleCreated || _cascaHost.Width <= 0 || _cascaHost.Height <= 0) return; // fica pedido para o próximo ApplyView
        _pintarSuperficieDaCasca = false;
        var dc = Native.GetDCEx(_cascaHost.Handle, IntPtr.Zero, Native.DCX_CACHE | Native.DCX_CLIPSIBLINGS);
        if (dc == IntPtr.Zero) return;
        try { using var g = Graphics.FromHdc(dc); using var b = new SolidBrush(FundoDaTelaDaCasca); g.FillRectangle(b, _cascaHost.ClientRectangle); }
        finally { Native.ReleaseDC(_cascaHost.Handle, dc); }
    }

    void IniciarCascaWeb()
    {
        var casca = _cascaWeb = NovaCascaWeb(_cascaHost, deProva: false, prazoLongo: (JustUpdated || ChaveInterfaceWeb.PrimeiraAbertura) && !_cascaJaCriada);
        _cascaJaCriada = true;
        _cascaIniciando = true;
        _ = IniciarCascaAsync(casca);
    }

    /// <summary>A tela que a página de <paramref name="casca"/> mostra: a da casca das telas, ou, numa tentativa nova ainda escondida (MainForm.RecuperacaoWeb.cs), a que ela mostraria ao entrar.</summary>
    string? TelaDaPagina(CascaWeb casca) => casca.EmProva ? TelaDaCasca() ?? RotasDaCasca.Inicio : _telaNaCasca;

    /// <summary>Monta uma casca das telas (a de sempre ou a tentativa nova) com os módulos e os avisos; quem chama a sobe.</summary>
    CascaWeb NovaCascaWeb(Control host, bool deProva, bool prazoLongo = false)
    {
        CascaWeb casca = null!;
        casca = new CascaWeb(host, PaginaDaCasca, () => UiScale.Factor(this), FundoDaTelaDaCasca, FonteDeNovidadesDaCasca(), FonteDeConfigDaCasca(), () => TelaDaPagina(casca), FonteDeDiagnosticoDaCasca(), FonteDePerfilDaCasca(),
            telaIdAtual: () => TelaDaPagina(casca) == "fichario" ? _ficharioDeQuem : null, deProva: deProva, prazoLongo: prazoLongo);
        LigarModulosNaCasca(casca);
        // o mesmo guard do ScaleKeyFilter: a tecla só vale com a janela principal ativa
        casca.AoPassoDeEscala = passo => { if (Form.ActiveForm == this) StepScale(passo); };
        casca.AoEscalaPadrao = () => { if (Form.ActiveForm == this) ApplyUserScale(1, save: true); };
        casca.AoEsc = () => Form.ActiveForm == this && SairDaTelaCheiaDoPalco();
        casca.PaginaPronta += () =>
        {
            if (_cascaWeb != casca) return;
            bool recarregou = _cascaPaginaPronta; // queda do renderizador: a caixa que estava na página se foi
            _cascaPaginaPronta = true; casca.AtualizarEscala(); if (PaginaDeTesteDaCasca) casca.Focar();
            if (recarregou) { _dialogos?.CancelarDaTela(caixaPerdida: true); FecharRegistroDaCasca(); EsquecerAreaDoCinema(); FecharPainelDoTransmitir(); } // a página nova nasce com o registro fechado
            // entre o app.iniciar e o fim da navegação a tela pode ter mudado sem a página saber: diz de novo qual é
            if (_telaNaCasca is { } atual && atual != "teste")
            {
                if (atual == "fichario") EmitirFicharioAberto(); else casca.EmitirTelaAberta(atual);
                AvisarModuloDaTelaAtual();
            }
        };
        casca.CaiuParaWinForms += motivo =>
        {
            if (casca.EmProva) { Ui(() => FalhouAProvaDaCasca(casca, motivo)); return; }
            Ui(() =>
            {
                AoFalharACascaDasTelas(motivo); // antes do "é a de agora?": na 3a falha do PC a chave já a descartou a caminho daqui
                if (_cascaWeb == casca) { DescartarCascaWeb(); ApplyView(); } // o ApplyView mostra a tela de sempre; o estado do app (conta, live, player) nem foi tocado
            });
        };
        return casca;
    }

    async Task IniciarCascaAsync(CascaWeb casca)
    {
        try { await casca.IniciarAsync(); }
        catch (Exception e) { Log.Info($"Interface web: erro ao subir a casca ({e.GetType().Name})."); } // IniciarAsync não lança; a rede de segurança é para nunca virar janela de erro
        finally { _cascaIniciando = false; }
    }

    string PaginaDaCasca() => PaginaDeTesteDaCasca
        ? "<!doctype html><html><head><meta charset=\"utf-8\"><title>casca</title></head><body>"
          + "<input id=\"a\" aria-label=\"a\"><input id=\"b\" aria-label=\"b\"><button id=\"c\">ok</button>"
          + "<script>window.teclas=[];addEventListener('keydown',function(e){window.teclas.push((e.ctrlKey?'C+':'')+e.key)});"
          + "window.mensagens=[];chrome.webview.addEventListener('message',function(e){window.mensagens.push(e.data)});</script></body></html>" // mensagens: o que a ponte devolve (--ponte-check)
        : RecursosWeb.PaginaDaCasca(Theme.IsLight ? "claro" : "escuro"); // a página real do pacote web (F5), com o raiz marcado data-casca="app" e já no tema de agora (sem piscar)

    bool TrocaDeCascaParaCasca() => ChaveInterfaceWeb.Ligada && _cascaNoLugar && _cascaHost.Visible && CascaWeb.Sessao.PodeAbrir && TelasDaCasca.EstaMigrada(TelaDaCasca());

    void AtualizarEscalaDaCasca() { _cascaWeb?.AtualizarEscala(); _barraWeb?.AtualizarEscala(); _janelaDePagina?.AtualizarEscala(); PalcoDaCasca?.Relayout(); }

    /// <summary>A página está à vista? Janela visível e não minimizada, com o host da casca aparecendo: senão, a política de suspensão conta 5 s e suspende o navegador.</summary>
    void AtualizarOlharDaCasca()
    {
        bool olhando = JanelaAVista && _cascaHost.Visible, voltou = olhando && !_cascaOlhando;
        // minimizar, bandeja e restaurar desligam e religam o vídeo na hora, sem esperar o relógio; postado, para ler o estado já assentado
        if (olhando != _cascaOlhando && PalcoDaCasca != null && IsHandleCreated) BeginInvoke(() => PalcoDaCasca?.Relayout());
        _cascaOlhando = olhando;
        _cascaWeb?.DefinirOlhando(olhando);
        if (voltou) AvisarModuloDaTelaAtual();
    }

    void DescartarCascaWeb()
    {
        var casca = _cascaWeb;
        _cascaWeb = null;
        _cascaPaginaPronta = false;
        _abaDoAteliePedida = null; // o "Editar perfil" que não chegou à página não pode abrir o Ateliê minutos depois, quando a casca voltar
        _telaNaCasca = null;
        FecharPainelDoTransmitir();
        _paginaNaCasca = "";
        FecharRegistroDaCasca();
        _cascaHost.Visible = _cascaCobre = false;
        DevolverPalcoDoCinema(); // antes do navegador sair: o vídeo não vai junto
        ReservarPalcoWeb();
        casca?.Dispose();
        _dialogos?.CancelarDaTela(caixaPerdida: true); // as globais vão para o diálogo do Windows
    }
}

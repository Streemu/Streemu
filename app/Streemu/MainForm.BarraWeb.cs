using Streemu.Avisos;
using Streemu.Net;
using Streemu.Ui;
using Streemu.Ui.Multistream;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// A barra lateral da interface web (spec 048, F8b; <c>Ui/Web/Ponte.Barra.cs</c>, <c>web/src/barra-tela.ts</c>): um SEGUNDO WebView2, só da barra, no lugar do <see cref="SidePanel"/>, no mesmo ambiente (mesmo processo de
/// navegador) da casca das telas. <b>Atrás da chave</b> (<see cref="ChaveInterfaceWeb"/>): sem ela, sem o pacote web, sem o runtime, com a criação falhando ou demorando, ou depois de quedas, nada muda: a barra de sempre (<c>_side</c>)
/// segue exatamente como era, e enquanto a página não avisa que desenhou (<c>barra.pronta</c>) ela é a que aparece.
/// <para><b>O <c>_side</c> continua sendo a régua do lugar.</b> Com a barra web de pé ele segue encaixado à esquerda, com a mesma largura (232 aberta, 64 recolhida, em dp) e a mesma animação, só que sem desenhar as linhas
/// (<see cref="SidePanel.ContentHidden"/>), e o navegador fica por cima dele, no mesmo retângulo. Assim tudo que lê a largura da barra (<see cref="VideoArea"/>, a coluna da preparação, o auto-recolher, a tela cheia do palco, a ordem do
/// encaixe) continua valendo sem uma linha nova: ninguém precisa saber de qual das duas barras se trata.</para>
/// <para><b>Por cima do conteúdo</b> (hover do mouse na barra recolhida, e o espaço do cartão de perfil): o navegador cresce, sem encaixe e sem empurrar nada, como o <see cref="SideFlyout"/>; o app vê o mouse (o mesmo tique de 80 ms
/// e as mesmas travas do <c>TickFlyout</c>: <see cref="FlutuantePermitida"/>, nunca com vídeo na tela) e a página só desenha o que o app manda. Quem manda é o app, nunca a página: o estado vai por <c>barra.obter</c> e <c>barra.mudou</c>.</para>
/// </summary>
public sealed partial class MainForm
{
    readonly BufferedPanel _barraHost = new() { Dock = DockStyle.None, Visible = false };
    CascaWeb? _barraWeb;
    /// <summary>Quedas e fallback só da barra: a barra cair (ou desistir) não tranca a casca das telas; já a casca pegajosa (<c>CascaWeb.Sessao.Pegajoso</c>) impede a barra de subir (<see cref="SincronizarBarraWeb"/>), porque duas quedas do navegador na sessão valem para o app todo (<see cref="CascaWeb"/>, <c>estadoProprio</c>).</summary>
    EstadoDaCasca _barraSessao = new();
    bool _barraNoLugar, _barraIniciando, _barraPronta, _barraDesistiu;
    /// <summary>A barra está aberta POR CIMA do conteúdo (hover do mouse; o cartão com a barra recolhida NÃO a abre: ele fica ao lado do trilho).</summary>
    bool _barraPorHover;
    /// <summary>A página pediu espaço para o cartão de perfil (<c>barra.hover</c>): a janelinha cresce até caber o cartão.</summary>
    bool _barraComCartao;
    /// <summary>Onde o cartão está dentro do navegador da barra (px da janelinha; a página o manda no <c>barra.hover</c>). Com ele o navegador larga só deixa à vista a barra e o cartão (<see cref="AplicarRegiaoDaBarra"/>): a tela de baixo aparece no resto.</summary>
    Rectangle? _barraCartaoNaPagina;
    DateTime _barraCartaoPedidoEm;
    (int, int, int, int, int, int)? _barraRegiaoAplicada;
    string _barraAssinatura = "";

    /// <summary>
    /// Dá para a barra aberta por cima o espaço do cartão: 360 + o respiro dos lados. A FONTE do valor é este (a janelinha é do app); <c>LARGURA_DO_CARTAO</c> em <c>web/src/barra-tela.ts</c> repete o mesmo número só para
    /// a página esperar a janelinha crescer: mude os dois juntos.
    /// </summary>
    const int LarguraDoCartaoDaBarra = 380;

    /// <summary>
    /// Pedidos de abrir a live de alguém já em andamento (o link só entra em <c>_links</c> depois de preparar o túnel), com a hora de início (<c>Environment.TickCount64</c>): um segundo clique no chip, antes de a barra mostrar
    /// "Assistindo", não abre de novo nem fecha. Vence em <see cref="RegraDoChip.PrazoDaAberturaMs"/>: se o preparo ou o envio do pedido travar (rede, relay), o chip não pode ficar morto para sempre.
    /// </summary>
    readonly Dictionary<string, long> _barraAbrindo = new();

    /// <summary>A barra web está de pé e já desenhou: é ela que aparece no lugar do <c>_side</c>.</summary>
    bool BarraWebAtiva => _barraPronta && _barraWeb is { EmPe: true } && !_barraDesistiu && ChaveInterfaceWeb.Ligada;

    /// <summary>Chamado no BuildShell: liga os avisos (largura da régua, escala, janela escondida). Com a chave desligada nada nasce.</summary>
    void AdicionarBarraWeb()
    {
        _side.SizeChanged += (_, _) => PosicionarBarraWeb(); // a régua mudou de largura (animação, escala, janela): o navegador acompanha a cada passo
        _side.LocationChanged += (_, _) => PosicionarBarraWeb();
        _side.VisibleChanged += (_, _) => PosicionarBarraWeb(); // tela cheia do palco esconde a régua, e a barra web com ela
        UiScale.Changed += AtualizarEscalaDaBarra;
        DpiChanged += (_, _) => BeginInvoke(AtualizarEscalaDaBarra);
        VisibleChanged += (_, _) => AtualizarOlharDaBarra();
        SizeChanged += (_, _) => AtualizarOlharDaBarra(); // minimizar muda WindowState
        Shown += (_, _) => SincronizarBarraWeb();
        Disposed += (_, _) => { UiScale.Changed -= AtualizarEscalaDaBarra; DescartarBarraWeb(); if (!_barraNoLugar) _barraHost.Dispose(); };
    }

    void AtualizarEscalaDaBarra() => _barraWeb?.AtualizarEscala();

    /// <summary>Quanto vale 1 px CSS da página da barra em pixels da tela: o <c>ZoomFactor</c> (escala do app) vezes o DPI da janela.</summary>
    double PxDaPagina => UiScale.Factor(this) * DeviceDpi / 96.0;

    /// <summary>
    /// Chamado a cada <see cref="ApplyView"/> e quando a chave muda: cria o navegador da barra ao precisar e o descarta com a chave desligada ou depois de uma desistência. Não mostra nada por si: quem mostra é o
    /// <see cref="PosicionarBarraWeb"/>, e só depois do <c>barra.pronta</c>.
    /// </summary>
    void SincronizarBarraWeb()
    {
        bool quer = ChaveInterfaceWeb.Ligada && PacoteWebEmbutido && !_barraDesistiu && !CascaWeb.Sessao.Pegajoso && !_vitrineInsignias && BarraWebPermitidaNoTeste;
        if (!quer)
        {
            if (_barraWeb != null || _barraNoLugar) DescartarBarraWeb();
            return;
        }
        if (!_barraNoLugar)
        {
            _barraNoLugar = true;
            _barraHost.BackColor = Theme.Surface;
            Controls.Add(_barraHost);
        }
        if (_barraWeb == null && !_barraIniciando && IsHandleCreated) IniciarBarraWeb();
        PosicionarBarraWeb();
    }

    /// <summary>Os testes da casca (<c>STREEMU_TEST_CASCA_PAGINA</c>) contam navegadores e ambientes: a barra web só entra neles se pedida (<c>STREEMU_TEST_BARRA_WEB=1</c>).</summary>
    static bool BarraWebPermitidaNoTeste => !PaginaDeTesteDaCasca || Environment.GetEnvironmentVariable("STREEMU_TEST_BARRA_WEB") == "1";

    bool _barraJaCriada; // a primeira criação logo depois de uma atualização ganha o prazo longo

    void IniciarBarraWeb()
    {
        var casca = _barraWeb = new CascaWeb(_barraHost, PaginaDaBarra, () => UiScale.Factor(this), Theme.Surface, perfil: FonteDePerfilDaBarra(), barra: FonteDaBarraWeb(), estadoProprio: _barraSessao, nomeAcessivel: "Barra lateral do Streemu", prazoLongo: (JustUpdated || ChaveInterfaceWeb.PrimeiraAbertura) && !_barraJaCriada);
        _barraJaCriada = true;
        // as mesmas teclas do app valem com o foco na barra (escala e o Esc da tela cheia do palco, como na casca); sem tela cheia o Esc segue para a página (fecha o cartão)
        casca.AoPassoDeEscala = passo => { if (Form.ActiveForm == this) StepScale(passo); };
        casca.AoEscalaPadrao = () => { if (Form.ActiveForm == this) ApplyUserScale(1, save: true); };
        casca.AoEsc = () => Form.ActiveForm == this && SairDaTelaCheiaDoPalco();
        casca.PaginaPronta += () =>
        {
            if (_barraWeb != casca) return;
            IniciarPrazoDaBarra();
            casca.AtualizarEscala();
            // a página nasce de novo (também depois da queda do renderizador, que a recarrega): sem cartão e sem estado enviado. O que o app lembrava de "barra aberta por cima" ou "cartão aberto" ficaria com o host largo
            bool estavaLarga = _barraPorHover || _barraComCartao;
            _barraPorHover = _barraComCartao = false;
            _barraAssinatura = "";
            if (estavaLarga) PosicionarBarraWeb();
            AtualizarBarraWeb();
        };
        casca.PaginaVaiRecarregar += () => { if (_barraWeb == casca) EsperarBarraRecarregada(); };
        // queda do navegador ou duas do renderizador: a barra de sempre volta e fica até reabrir o app; o motivo já foi ao log e à telemetria
        casca.CaiuParaWinForms += _ => Ui(() => { if (_barraWeb == casca) { _barraDesistiu = true; DescartarBarraWeb(); } });
        _barraIniciando = true;
        _ = IniciarBarraAsync(casca);
    }

    async Task IniciarBarraAsync(CascaWeb casca)
    {
        try { await casca.IniciarAsync(); }
        catch (Exception e) { Log.Info($"Interface web: erro ao subir a barra ({e.GetType().Name})."); } // IniciarAsync não lança; a rede de segurança é para nunca virar janela de erro
        finally { _barraIniciando = false; }
    }

    string PaginaDaBarra() => RecursosWeb.PaginaDaBarra(Theme.IsLight ? "claro" : "escuro");

    void DescartarBarraWeb()
    {
        var casca = _barraWeb;
        _barraWeb = null;
        bool estava = _barraPronta;
        _barraPronta = false;
        _barraPrazo = null;
        _barraPorHover = _barraComCartao = false;
        _barraAssinatura = "";
        _barraHost.Visible = false;
        casca?.Dispose();
        _barraNoLugar = false; // idêntico a nunca ter existido: o host sai da janela (a próxima subida o põe de volta) e o Disposed o descarta
        _barraAbrindo.Clear();
        if (IsDisposed) return;
        Controls.Remove(_barraHost);
        _side.ContentHidden = false; // a barra de sempre volta a se desenhar
        if (!IsHandleCreated) return;
        // sem depender de "estava": depois de uma queda do renderizador (EsperarBarraRecarregada) a barra já não está pronta, mas a janela segue com a altura mínima da web
        AjustarAlturaMinima();
        if (estava) RedesenharABarraDeSempre();
    }

    // ------------------------------------------------------------------ prazo do barra.pronta

    static int _prazoDaBarraProntaMs = 10_000; // os testes encurtam
    PrazoDaBarraPronta? _barraPrazo; // nulo = não contando

    void IniciarPrazoDaBarra() => (_barraPrazo = new PrazoDaBarraPronta(_prazoDaBarraProntaMs)).Iniciar(Environment.TickCount64);

    /// <summary>
    /// Chamado pelo tique de 80 ms. Página que carrega e nunca manda <c>barra.pronta</c> deixava a barra web de pé para sempre, e com a interface só web a flutuante de reserva não abria.
    /// A regra de quando desistir é a <see cref="PrazoDaBarraPronta"/>.
    /// </summary>
    void ContarPrazoDaBarra()
    {
        if (_barraPronta || _barraPrazo is not { } prazo || _barraWeb is not { EmPe: true } casca) return;
        if (prazo.Tique(Environment.TickCount64, JanelaAVista && !casca.Suspensa)) _ = ConferirBarraSemProntaAsync(casca, prazo);
    }

    async Task ConferirBarraSemProntaAsync(CascaWeb casca, PrazoDaBarraPronta prazo)
    {
        var resultado = SondagemDaBarra.Ruim; // sem resposta do script conta como uma conferência ruim
        try
        {
            if (await casca.ExecutarAsync("document.visibilityState").WaitAsync(TimeSpan.FromSeconds(2)) != "\"visible\"") resultado = SondagemDaBarra.Escondida;
        }
        catch (Exception e) { Log.Info($"Interface web: a barra não respondeu à conferência ({e.GetType().Name})."); }
        if (IsDisposed || _barraWeb != casca || _barraPrazo != prazo || _barraPronta || !prazo.Conferiu(resultado)) return;
        casca.DesistirSemPronta(); // o mesmo caminho das outras quedas da barra: log, telemetria e a barra de sempre (CaiuParaWinForms)
    }

    /// <summary>
    /// O renderizador caiu e a página vai ser recarregada: até o <c>barra.pronta</c> novo a barra de sempre volta a aparecer (a web ficaria em branco), e o prazo vale de novo.
    /// </summary>
    void EsperarBarraRecarregada()
    {
        IniciarPrazoDaBarra(); // também antes de a primeira pronta chegar, e se a navegação nunca terminar
        if (!_barraPronta) return;
        _barraPronta = false;
        _barraPorHover = _barraComCartao = false;
        _barraAssinatura = "";
        PosicionarBarraWeb(); // o navegador sai da vista e a régua volta a se desenhar
        RedesenharABarraDeSempre(); // sem subir a altura mínima: a página volta em instantes, e a janela baixa cresceria para sempre
    }

    void RedesenharABarraDeSempre()
    {
        if (!IsHandleCreated) return;
        BeginInvoke(() => { if (!IsDisposed) { _side.Invalidate(); PerformLayout(); _playerStage?.Relayout(); } });
    }

    /// <summary>A barra web está à vista? Janela visível e não minimizada: senão, a política de suspensão conta 5 s e suspende o navegador (minimizado ou na bandeja). Com a barra sempre à vista, não suspende de outro jeito.</summary>
    void AtualizarOlharDaBarra()
    {
        if (_barraWeb is not { } casca) return;
        bool olhando = Visible && WindowState != FormWindowState.Minimized;
        casca.DefinirOlhando(olhando);
        bool voltou = olhando && !_barraOlhando;
        _barraOlhando = olhando;
        // janela que estava escondida (bandeja, entrada do Windows) e voltou: a barra web ganha o retângulo e o estado de agora (adiado: PosicionarBarraWeb chama este método)
        if (voltou && !IsDisposed && IsHandleCreated) BeginInvoke(() =>
        {
            if (IsDisposed || _barraWeb != casca) return;
            PosicionarBarraWeb();
            _barraAssinatura = "";
            AtualizarBarraWeb();
        });
    }

    bool _barraOlhando;

    /// <summary>
    /// Põe o navegador da barra por cima do <c>_side</c>: o mesmo retângulo (ou, aberta por cima, mais larga). Enquanto a página não está pronta o navegador fica VIVO (visível para o Windows) mas fora da janela, para a barra de sempre
    /// aparecer sem janela em branco.
    /// </summary>
    void PosicionarBarraWeb()
    {
        if (!_barraNoLugar || IsDisposed) return;
        bool ativa = BarraWebAtiva;
        // só com a barra web de pé (ou subindo): sem ela o ContentHidden é da barra de sempre (a flutuante animada o liga e desliga: MainForm.BarraAnimada.cs)
        if (_barraWeb != null && !_animandoBarra && _side.ContentHidden != ativa) _side.ContentHidden = ativa;
        if (!ativa)
        {
            var fora = new Rectangle(-6000, 0, Math.Max(_side.Width, 64), Math.Max(_side.Height, 200));
            if (_barraHost.Bounds != fora) _barraHost.Bounds = fora;
            _barraHost.Visible = _barraWeb != null; // vivo, e fora da vista
            return;
        }
        int largura = _side.Width;
        if (_barraPorHover || _barraComCartao) largura = Math.Max(largura, Math.Min(LarguraDaBarraPorCima(), Math.Max(_side.Width, ClientSize.Width)));
        var area = new Rectangle(_side.Left, _side.Top, largura, _side.Height);
        if (_barraHost.Bounds != area) _barraHost.Bounds = area;
        AplicarRegiaoDaBarra();
        bool aparece = _side.Visible && !_fullscreenStage;
        if (_barraHost.Visible != aparece) _barraHost.Visible = aparece;
        if (aparece)
        {
            _barraHost.BringToFront(); // Dock.None no fim da lista ficaria atrás dos painéis; na frente, os painéis de Dock.Fill não o encaixam
            // a tela de entrada cobre a janela INTEIRA (barra incluída; MainForm.Conta.cs, GarantirEntrada) e tem de ser o primeiro da fila: sem isto o navegador da barra, trazido para a frente, ficava por cima dela
            // e cortava o logo e o título (campo de 2026-12-16, sem conta, com a barra encaixada)
            if (_entrada is { Visible: true } entrada && Controls.GetChildIndex(entrada) != 0) entrada.BringToFront();
        }
        AtualizarOlharDaBarra();
    }

    /// <summary>Largura (px da janelinha) da parte que é a barra: a aberta por cima (232 dp) ou, no trilho com o cartão, só a régua. O cartão fica à direita dela.</summary>
    int LarguraDaBarraDesenhada() => _barraPorHover ? UiScale.Dp(this, SidePanel.OpenAt96) : _side.Width;

    int LarguraDaBarraPorCima() => _barraComCartao ? LarguraDaBarraDesenhada() + UiScale.Dp(this, LarguraDoCartaoDaBarra) : UiScale.Dp(this, SidePanel.OpenAt96);

    /// <summary>
    /// O cartão do amigo é uma camada POR CIMA da tela: o navegador da barra cresce para ter onde desenhá-lo, mas fora da barra aberta e do cartão a janelinha some (<c>Control.Region</c>) e a tela de baixo (a casca web, o
    /// WinForms) segue à vista e clicável. Sem o retângulo do cartão (a página ainda não mediu) recorta só a barra, desde o pedido do cartão. O cartão não muda a casca de lugar: só o navegador da barra é mexido.
    /// </summary>
    void AplicarRegiaoDaBarra()
    {
        var host = _barraHost;
        if (!_barraComCartao) _barraCartaoNaPagina = null;
        if (!_barraComCartao || host.Width <= 0 || host.Height <= 0)
        {
            if (host.Region != null) { var velha = host.Region; host.Region = null; velha.Dispose(); }
            _barraRegiaoAplicada = null;
            return;
        }
        int largBarra = Math.Min(host.Width, LarguraDaBarraDesenhada());
        // Enquanto o cartão não disse onde está (a página mede depois de a janelinha crescer; no cartão da própria pessoa isso demora), recorta só a barra: sem isso a janelinha larga (barra + cartão,
        // ~850 px) aparecia inteira por cima da tela por uns instantes (campo de 2026-12-16, clique na própria insígnia ou foto).
        var cartao = _barraCartaoNaPagina is { } c ? Rectangle.Intersect(c, new Rectangle(0, 0, host.Width, host.Height)) : Rectangle.Empty;
        var chave = (largBarra, host.Height, cartao.X, cartao.Y, cartao.Width, cartao.Height);
        if (_barraRegiaoAplicada == chave) return;
        _barraRegiaoAplicada = chave;
        var regiao = new Region(new Rectangle(0, 0, largBarra, host.Height));
        if (!cartao.IsEmpty) regiao.Union(cartao);
        var anterior = host.Region;
        host.Region = regiao;
        anterior?.Dispose();
    }

    /// <summary>Os retângulos (na tela) que a janelinha da barra deixa à vista agora: a barra e, com o cartão, o cartão. Vazio se não há o que conferir.</summary>
    List<Rectangle> AreaVisivelDaBarraNaTela()
    {
        var origem = _barraHost.PointToScreen(Point.Empty);
        var lista = new List<Rectangle> { new(origem.X, origem.Y, Math.Min(_barraHost.Width, LarguraDaBarraDesenhada()), _barraHost.Height) };
        if (_barraCartaoNaPagina is { } c) lista.Add(new Rectangle(origem.X + c.X, origem.Y + c.Y, c.Width, c.Height));
        return lista;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern short GetAsyncKeyState(int tecla);
    const int VkBotaoEsquerdo = 0x01, VkBotaoDireito = 0x02, VkBotaoDoMeio = 0x04;

    /// <summary>Um botão do mouse foi apertado desde a última conferência (o bit baixo guarda os cliques curtos que caem entre dois tiques de 80 ms)?</summary>
    static bool AlgumBotaoDoMouseApertado() => (GetAsyncKeyState(VkBotaoEsquerdo) & 0x8001) != 0 || (GetAsyncKeyState(VkBotaoDireito) & 0x8001) != 0 || (GetAsyncKeyState(VkBotaoDoMeio) & 0x8001) != 0;

    /// <summary>De onde o app lê o mouse para o clique fora do cartão. Só os testes trocam (o mouse de verdade de quem está no PC não pode fechar o cartão de um teste, e o clique fora precisa ser simulado).</summary>
    static Func<bool> _mouseApertado = AlgumBotaoDoMouseApertado;

    /// <summary>
    /// Com o cartão aberto e a janelinha recortada, um clique FORA da barra e do cartão cai na tela de baixo e a página da barra nem fica sabendo (antes o painel largo o recebia e fechava o cartão): quem fecha é o app, que
    /// vê o mouse a cada tique. O clique segue para a tela de baixo (como num popup de qualquer app).
    /// </summary>
    bool CliqueForaDoCartao()
    {
        if (!_barraComCartao || _barraCartaoNaPagina == null) return false;
        if (!_mouseApertado()) return false;
        var cursor = Cursor.Position;
        return !AreaVisivelDaBarraNaTela().Any(r => r.Contains(cursor));
    }

    /// <summary>A barra pode abrir por cima do conteúdo agora? Nunca com vídeo na tela (o vídeo é uma janela à parte, sempre por cima), nem com menu da barra aberto, janela minimizada ou tela cheia do palco.</summary>
    bool PodeAbrirPorCima() => _side.Visible && Visible && WindowState != FormWindowState.Minimized && !_fullscreenStage && !_menuDaBarraAberto && !VideoNaTela();

    // ------------------------------------------------------------------ hover (o app vê o mouse, como o TickFlyout)

    /// <summary>De onde o app lê o mouse sobre o trilho. Só os testes trocam: a janela deles fica fora da tela, e o mouse de quem está no PC não se mexe.</summary>
    static Func<Point> _posicaoDoMouse = () => Cursor.Position;
    static Func<MainForm, Point, bool> _nossaJanelaSob = (form, ponto) => form.IsOurWindowAt(ponto);

    /// <summary>
    /// A cada tique de 80 ms (no lugar do <see cref="TickFlyout"/> com a barra web de pé): o mouse sobre o trilho por 180 ms abre a barra por cima, tirar o mouse fecha, com as mesmas travas da flutuante (<see cref="FlutuantePermitida"/>).
    /// Com o cartão aberto a barra fica até a página devolver o espaço. Nas Configurações a barra abre ENCAIXADA pelo mouse, como sempre (<see cref="TickBarraNasConfiguracoes"/>).
    /// </summary>
    void TickBarraWeb()
    {
        if (CliqueForaDoCartao()) // o clique caiu na tela de baixo: o cartão fecha (a página vê o espaço voltar e fecha o dela)
        {
            _barraComCartao = false;
            PosicionarBarraWeb();
            AtualizarBarraWeb();
        }
        // Com o espaço dado e o retângulo do cartão sem chegar, a janelinha fica recortada só na barra: o cartão (se existir) ficaria invisível e a barra presa no modo cartão. Passado o prazo, devolve o espaço.
        if (_barraComCartao && _barraCartaoNaPagina == null && DateTime.UtcNow - _barraCartaoPedidoEm > TimeSpan.FromMilliseconds(1500))
        {
            Log.Info("Barra web: o cartão não disse onde está em 1,5 s; devolvendo o espaço.");
            _barraComCartao = false;
            PosicionarBarraWeb();
            AtualizarBarraWeb();
        }
        if (_settingsView)
        {
            // nas Configurações (e no fichário) quem abre a barra é o mouse, ENCAIXADA (TickBarraNasConfiguracoes); só o cartão a abre "por cima", e este ramo nunca a fechava: depois do cartão o navegador ficava largo e a página desencontrada
            if (_barraPorHover && !_barraComCartao && !_barraHost.RectangleToScreen(_barraHost.ClientRectangle).Contains(Cursor.Position)) DefinirBarraPorCima(false);
            TickBarraNasConfiguracoes();
            return;
        }
        var cursor = _posicaoDoMouse();
        bool canShow = FlutuantePermitida();
        var trilho = canShow ? _side.RectangleToScreen(_side.ClientRectangle) : Rectangle.Empty;
        bool aberta = _barraPorHover;
        bool sobreAAberta = aberta && _barraHost.RectangleToScreen(_barraHost.ClientRectangle).Contains(cursor);
        bool sobreOTrilho = !trilho.IsEmpty && trilho.Contains(cursor) && _nossaJanelaSob(this, cursor);
        if (_esperaSairDoTrilho) { if (sobreOTrilho) sobreOTrilho = false; else _esperaSairDoTrilho = false; }
        if (sobreOTrilho || (sobreAAberta && (canShow || _barraComCartao)))
        {
            if (aberta) return;
            if (_barraComCartao) { _hoverSince = DateTime.MinValue; return; } // o cartão ao lado do trilho segura a barra recolhida: ela só abre por cima depois que ele fechar
            if (_hoverSince == DateTime.MinValue) _hoverSince = DateTime.Now;
            else if (DateTime.Now - _hoverSince > TimeSpan.FromMilliseconds(180)) DefinirBarraPorCima(true);
            return;
        }
        _hoverSince = DateTime.MinValue;
        if (aberta && !_barraComCartao) DefinirBarraPorCima(false);
    }

    void DefinirBarraPorCima(bool aberta)
    {
        if (_barraPorHover == aberta) return;
        _barraPorHover = aberta;
        if (!aberta) _barraComCartao = false;
        PosicionarBarraWeb();
        AtualizarBarraWeb();
    }

    /// <summary>
    /// Um menu ou painel vai abrir (HideFlyout/HideFlyoutNow): a barra aberta por cima fecha, como a flutuante fechava, e o espaço do cartão volta (com a barra aberta de vez o navegador também encolhe: sem o
    /// <see cref="PosicionarBarraWeb"/> direto ele ficaria largo, porque <see cref="DefinirBarraPorCima"/> não faz nada se <c>_barraPorHover</c> já era falso). A página fecha o cartão ao ver <c>cartao</c> ou <c>hover</c> caírem no estado.
    /// </summary>
    void RecolherBarraWebPorCima()
    {
        if (!_barraPorHover && !_barraComCartao) return;
        _barraPorHover = _barraComCartao = false;
        PosicionarBarraWeb();
        AtualizarBarraWeb();
    }

    // ------------------------------------------------------------------ o estado que a página lê

    EstadoDaBarraParaAPagina MontarEstadoDaBarra()
    {
        var self = SelfForSide();
        var (silenciado, textoSino) = _side.EstadoDoSino;
        string? engrenagem = _side.EstadoDoDiagnostico == DiagState.Fail ? "falha" : _side.NovidadesNovas ? "novidade" : null;
        string? convite = _sender.Running || _fakeLive ? (Privada.Ligada ? "enviar" : null) : "iniciar";
        string? vista = VistaAtual() switch
        {
            SideView.Home => "inicio", SideView.Stage => "assistindo", SideView.Settings => "configuracoes", SideView.Filme => "cinema", SideView.Transmit => "transmitir",
            SideView.Arquivos => "arquivos", SideView.Grupos => "grupos", SideView.Mumu => "mumu", _ => null,
        };
        return new EstadoDaBarraParaAPagina(
            Vista: vista, Recolhida: _side.Collapsed, Hover: _barraPorHover, HoverPermitido: PodeAbrirPorCima(),
            Sua: self == null ? null : new SuaTransmissaoParaAPagina(self.Game, self.Watching, self.Previewing, PodeCopiarLinkDaLive, RespostaDoLinkNaBarra), Assistindo: _playerStage?.Count ?? 0,
            Cinema: _side.FilmeVisivel, Arquivos: _side.ArquivosVisivel, Mumu: _side.MumuVisivel, Grupos: _side.GruposVisivel, RotuloCinema: _side.FilmeTexto,
            SeloArquivos: _side.ArquivosPendentes, SeloMumu: _side.MumuNovo || Ponte.AtelieEhNovidade(_perfilDaCasca?.TemAtelie == true, _state.FicharioDicasVistas), FiltroGrupo: _side.GroupFilterText,
            Silenciado: silenciado, TextoAvisos: textoSino, AtividadeNova: _side.AtividadeNovaNaBarra, Atualizacao: _side.EstadoDaAtualizacao == UpdateState.Available,
            Engrenagem: engrenagem, Convite: convite, Cartao: _barraComCartao, SeloInsignias: _insigniasNovas.Count);
    }

    /// <summary>
    /// A cada segundo (no <see cref="RefreshSide"/>) e a cada mudança que o app faz: compara com o que a página já recebeu e só manda o <c>barra.mudou</c> se algo mudou de fato (interface snappy: nada de mensagem a cada segundo
    /// sem mudança). Sem a barra web de pé não faz nada.
    /// </summary>
    void AtualizarBarraWeb()
    {
        if (!BarraWebAtiva || _barraWeb is not { } casca) return;
        try
        {
            var estado = MontarEstadoDaBarra();
            string assinatura = Ponte.JsonDaBarra(estado);
            if (assinatura == _barraAssinatura) return;
            _barraAssinatura = assinatura;
            casca.EmitirBarraMudou(estado);
        }
        catch (Exception e) { Log.Info($"Interface web: o estado da barra não saiu ({e.GetType().Name})."); } // a barra nunca vira janela de erro
    }

    /// <summary>
    /// <c>SidePanel.CollapsedChanged</c>: avisa a página na hora, a menos que o caminho tenha pedido <see cref="AdiarAvisoDaBarra"/> (ele muda a largura e só depois refaz o layout: avisar antes daria 1 quadro com o
    /// estado novo na largura velha). Adiado, só marca; o aviso sai uma vez no fim do escopo.
    /// </summary>
    void AoMudarRecolhidaDaBarra()
    {
        if (_avisoDaBarraAdiado > 0) { _avisoDaBarraPendente = true; return; }
        AtualizarBarraWeb();
    }

    int _avisoDaBarraAdiado;
    bool _avisoDaBarraPendente;

    /// <summary>Segura o aviso do <c>CollapsedChanged</c> até o fim do escopo (<c>using</c>), que então manda o estado de agora se algo mudou. Aninha: só o escopo de fora avisa.</summary>
    IDisposable AdiarAvisoDaBarra() { _avisoDaBarraAdiado++; return new AvisoAdiado(this); }

    sealed class AvisoAdiado(MainForm form) : IDisposable
    {
        bool _solto;
        public void Dispose()
        {
            if (_solto) return;
            _solto = true;
            if (--form._avisoDaBarraAdiado > 0 || !form._avisoDaBarraPendente) return;
            form._avisoDaBarraPendente = false;
            if (!form.IsDisposed) form.AtualizarBarraWeb(); // a assinatura do estado evita o duplicado se o RefreshSide do caminho já mandou
        }
    }

    // ------------------------------------------------------------------ o que a página pede

    FonteDeBarra FonteDaBarraWeb() => new(
        Obter: MontarEstadoDaBarra,
        Ir: pedido => { if (!IsDisposed) BeginInvoke(() => ExecutarIrDaBarra(pedido)); return null; }, // adiado: abrir tela ou menu de dentro do evento do navegador da barra poderia reentrar no layout
        Recolher: RecolherDaBarraWeb, // adiados também (recolher refaz o layout; hover redimensiona o navegador; assistir abre e fecha live): a resposta sai já, o resultado chega por barra.mudou
        Hover: HoverDaBarraWeb,
        Pronta: BarraWebPronta,
        Assistir: AssistirDaBarraWeb,
        Convidar: ConvidarDaBarraWeb,
        EnviarArquivo: EnviarArquivoDaBarraWeb);

    void BarraWebPronta()
    {
        if (_barraPronta || _barraWeb is not { EmPe: true }) return;
        _barraPronta = true;
        PrepararJanelaDePagina(); // MainForm.MenusWeb.cs: os menus da barra abrem na hora
        // a barra de sempre (a encaixada e a flutuante deslizando ou aberta por cima) sai de cena: nada dela fica por baixo ou por cima do navegador
        EncerrarAnimacaoDaBarra();
        _hoverSince = DateTime.MinValue;
        _flyout?.HideNow();
        PosicionarBarraWeb();
        AjustarAlturaMinima(); // a janela não precisa mais da altura da barra de sempre (a lista de amigos rola)
        PerformLayout();
        _playerStage?.Relayout();
        AtualizarBarraWeb();
        Log.Info(Visible && WindowState != FormWindowState.Minimized
            ? "Interface web: a barra lateral da interface nova está à vista."
            : "Interface web: a barra lateral da interface nova ficou pronta com a janela escondida.");
    }

    /// <summary>Adiado como o <c>barra.ir</c>: recolher refaz o layout da janela, e isso de dentro do evento do navegador da barra poderia reentrar. Devolve o que a página pediu; o estado de verdade chega por <c>barra.mudou</c>.</summary>
    bool RecolherDaBarraWeb(bool recolhida)
    {
        if (IsDisposed) return recolhida;
        BeginInvoke(() =>
        {
            if (IsDisposed) return;
            bool eraPorCima = _barraPorHover;
            _barraPorHover = _barraComCartao = false; // pedir o « da barra aberta por cima a deixa aberta de vez (ToggleSidebar)
            if (_side.Collapsed != recolhida || eraPorCima && !recolhida) ToggleSidebar();
            PosicionarBarraWeb();
            AtualizarBarraWeb();
        });
        return recolhida;
    }

    /// <summary>
    /// Adiado também (redimensiona o navegador de dentro do evento dele). Quem decide o aceite é <see cref="PodeAbrirPorCima"/>, lido na hora: a resposta sai com ele e a mudança vem logo depois (de novo conferida: o
    /// mundo pode ter mudado entre o pedido e a vez dele). A ordem dos pedidos se mantém (abrir e depois fechar o espaço do cartão).
    /// </summary>
    bool HoverDaBarraWeb(bool aberta, RetanguloDaPagina? cartao)
    {
        if (IsDisposed) return false;
        if (!aberta)
        {
            BeginInvoke(() =>
            {
                if (IsDisposed || !_barraComCartao) return;
                _barraComCartao = false; // o mouse decide se a barra por cima fecha, no próximo tique
                PosicionarBarraWeb();
                AtualizarBarraWeb();
            });
            return false;
        }
        // com o espaço já dado, um pedido com o retângulo só diz onde o cartão está (ele cresce quando o fichário chega): não depende do vídeo de agora, que quem fecha o espaço é o HideFlyout
        if (cartao != null)
        {
            if (!_barraComCartao) return false; // o espaço já voltou (clique fora, menu, vídeo): um aviso de lugar atrasado não o reabre
            BeginInvoke(() => { if (!IsDisposed && _barraComCartao) { GuardarRetanguloDoCartao(cartao); PosicionarBarraWeb(); } });
            return true;
        }
        if (!PodeAbrirPorCima()) return false;
        BeginInvoke(() =>
        {
            if (IsDisposed) return;
            if (!PodeAbrirPorCima()) { AtualizarBarraWeb(); return; }
            _barraComCartao = true;
            _barraCartaoNaPagina = null; // o cartão ainda vai nascer: a janelinha larga já fica recortada só na barra até ele dizer onde está
            _barraCartaoPedidoEm = DateTime.UtcNow;
            // do trilho o cartão abre AO LADO dele, sem abrir a barra (como no Discord): a janelinha cresce só até caber trilho + cartão
            PosicionarBarraWeb();
            AtualizarBarraWeb();
        });
        return true;
    }

    /// <summary>Guarda onde o cartão está (px CSS da página → px da janelinha). O clique que o abriu ainda está no bit de "apertado desde a última conferência": zera, para o primeiro tique não o tomar por clique fora.</summary>
    void GuardarRetanguloDoCartao(RetanguloDaPagina c)
    {
        double f = PxDaPagina;
        bool primeiro = _barraCartaoNaPagina == null;
        _barraCartaoNaPagina = new Rectangle((int)Math.Round(c.X * f), (int)Math.Round(c.Y * f), (int)Math.Round(c.Largura * f), (int)Math.Round(c.Altura * f));
        if (primeiro) _mouseApertado();
    }

    /// <summary>O retângulo da peça clicada (px CSS da página da barra) na tela, para o menu nativo abrir ao lado dela.</summary>
    Rectangle RetanguloDaBarraNaTela(PedidoDeIr p)
    {
        var origem = _barraHost.PointToScreen(Point.Empty);
        double f = PxDaPagina;
        return new Rectangle(origem.X + (int)Math.Round((p.X ?? 0) * f), origem.Y + (int)Math.Round((p.Y ?? 0) * f), (int)Math.Round((p.Largura ?? 0) * f), (int)Math.Round((p.Altura ?? 0) * f));
    }

    void ExecutarIrDaBarra(PedidoDeIr p)
    {
        try
        {
            if (IsDisposed || !BarraWebAtiva) return;
            switch (p.Destino)
            {
                case "inicio": HideFlyout(); ShowView(stage: false); break;
                case "assistindo": HideFlyout(); ShowView(stage: true); break;
                case "transmitir": HideFlyout(); OpenTransmission(); break;
                case "cinema": HideFlyout(); AbrirFilme(); break;
                case "arquivos": MostrarArquivos(); break;
                case "mumu": MostrarMumu(); break;
                case "grupos": MostrarGrupos(); break;
                case "configuracoes":
                    HideFlyout();
                    if (p.Categoria == "perfil") ShowSettingsAt("Perfil");
                    else { ZerarPedidoDoFichario(); ShowSettings(); }
                    break;
                case "encerrarLive": HideFlyout(); EncerrarLive("barra lateral"); break;
                case "minhaLive": HideFlyout(); ToggleMyLive(); break; // MainForm.MinhaLive.cs
                case "copiarLink":
                    // com um grupo só não há menu nem troca de tela: a barra aberta pelo mouse fica, e o próprio botão diz se copiou
                    var ancoraDoLink = AncoraAoLadoDaBarra(p);
                    if (_conta?.Grupos.Count > 1) HideFlyout();
                    PedirLinkDaLive(ancoraDoLink, opcoes: false, LadoDoMenu.Direita); // MainForm.LinkDaLive.cs
                    break;
                case "atualizar": HideFlyout(); _ = AtualizarPelaBarraAsync(); break; // MainForm.Atualizacao.cs
                case "marcarProblema": HideFlyout(); MarcarProblema(pedirNota: true); break; // MainForm.Telemetria.cs
                case "avisos": if (!AbrirCentralDeAvisos()) MostrarMenuAvisos(RetanguloDaBarraNaTela(p)); break;
                case "filtroGrupo": HideFlyout(); MostrarMenuGrupos(RetanguloDaBarraNaTela(p)); break; // MainForm.Grupos.cs
                case "menuAmigo": MostrarMenuAmigoDaBarra(p); break;
                case "fichario": HideFlyout(); AbrirFicharioNaCasca(p.Id, p.Atelie); break; // MainForm.FicharioWeb.cs
            }
        }
        catch (Exception e) { Log.Info($"Interface web: o clique da barra não deu certo ({e.GetType().Name})."); } // nunca janela de erro por causa da barra
        finally { AtualizarBarraWeb(); }
    }

    /// <summary>
    /// Avisos: a Atividade recente e o sino de silenciar no mesmo menu. As ações são as de sempre (<see cref="MostrarAtividades"/>, <c>ModoSilencio</c>), e o menu segura a barra aberta por cima como os outros.
    /// </summary>
    void MostrarMenuAvisos(Rectangle itemNaTela)
    {
        HideFlyoutNow();
        if (InterfaceSoWeb) { MostrarMenuAvisosDoApp(itemNaTela); return; }
        var menu = new ContextMenuStrip();
        TrayVisuals.Style(menu);
        menu.Items.Add(_side.AtividadeNovaNaBarra ? "Atividade recente do grupo (novidade)" : "Atividade recente do grupo", null, (_, _) => BeginInvoke(() => MostrarAtividades(itemNaTela)));
        menu.Items.Add(new ToolStripSeparator());
        if (ModoSilencio.Ativo)
        {
            menu.Items.Add("Ligar as notificações", null, (_, _) => ModoSilencio.Ligar());
            menu.Items.Add(new ToolStripSeparator());
        }
        menu.Items.Add(new ToolStripLabel("Silenciar por") { ForeColor = Theme.TextMuted });
        foreach (var prazo in Silencio.Prazos)
            menu.Items.Add(prazo.Texto, null, (_, _) => ModoSilencio.Silenciar(prazo.Duracao));
        // PENDENTE (plano 048, F8b): o tema saiu da barra e ainda não tem lugar nas Configurações web (Aparência). Até lá fica aqui, para ninguém perder a troca (MainForm.Tema.cs)
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Theme.IsLight ? "Trocar para o tema escuro" : "Trocar para o tema claro", null, (_, _) => BeginInvoke(() => ToggleTheme(Rectangle.Empty)));
        menu.Closed += (_, _) => menu.BeginInvoke(menu.Dispose);
        SegurarBarraFlutuante(menu);
        menu.Show(new Point(itemNaTela.Right, itemNaTela.Top));
    }

    /// <summary>O mesmo menu na interface só web (MainForm.MenusWeb.cs): pedido de novo no sino fecha. Abrir conta como ver a atividade.</summary>
    void MostrarMenuAvisosDoApp(Rectangle itemNaTela)
    {
        bool novidade = _side.AtividadeNovaNaBarra;
        IReadOnlyList<(string, string, string?)> Atividades()
        {
            var linhas = LinhasDoSino(_state.AtividadeVista).Take(AvisosDaPonte.LinhasNoMenuDoSino).ToList(); // as mesmas da central (MainForm.AvisosWeb.cs)
            // aqui, e não depois de abrir: com a página ainda subindo, o menu só é montado mais tarde
            if (MarcarAvisosDeEmoteVistos([.. linhas.Select(l => l.Emote).OfType<Net.AvisoDeEmotes>()])) BeginInvoke(AtualizarAtividades);
            return linhas.Select(l => (l.Linha.Texto, l.Linha.Quando, l.Linha.Grupo)).ToList();
        }
        AbrirMenuDoApp("avisos", null, () => AvisosDaPonte.MenuDoSino(
            Atividades(), FrasesDeAtividade.Vazio, novidade, ModoSilencio.Ativo, ModoSilencio.Ligar,
            Silencio.Prazos.Select(p => (p.Texto, (Action)(() => ModoSilencio.Silenciar(p.Duracao)))).ToList(),
            Theme.IsLight, () => BeginInvoke(() => ToggleTheme(Rectangle.Empty))), itemNaTela, LadoDoMenu.Direita);
        MarcarAtividadesVistas(); // MainForm.Atividades.cs
        _ultimaAtividade = "";
        AtualizarAtividades();
    }

    /// <summary>A pessoa como a barra de sempre a descreve (a mesma linha de <see cref="RefreshSide"/>), para reaproveitar o menu do amigo sem duplicar regra. Nulo = ela não está na sala.</summary>
    SideFriend? AmigoDaBarra(string id)
    {
        if (_room?.Find(id) is { } f && id != _room.MyId)
            return new SideFriend(f.Id, NomeNaTela(f), DetalheComAcompanhar(f.Id, f.Live?.Game ?? "online"), f.Live != null, IsWatching(f.Id), _friendAvatars?.ImageOf(f.Id), Visual: f.Visual);
        return _room?.Ausentes.FirstOrDefault(a => a.Id == id && a.Id != _room.MyId) is { } a
            ? new SideFriend(a.Id, NomeNaTela(a.Id, a.Nick), DetalheComAcompanhar(a.Id, "offline"), false, false, _friendAvatars?.ImageOf(a.Id), Offline: true, Visual: a.Visual)
            : null;
    }

    /// <summary>O retângulo clicado sem passar da borda da barra de verdade: a aberta pelo mouse fecha quando o menu abre, e ele nasce ao lado do trilho.</summary>
    Rectangle AncoraAoLadoDaBarra(PedidoDeIr p)
    {
        var linha = RetanguloDaBarraNaTela(p);
        int borda = _barraHost.PointToScreen(Point.Empty).X + _side.Width;
        return Rectangle.FromLTRB(Math.Min(linha.Left, borda - 1), linha.Top, Math.Min(linha.Right, borda), linha.Bottom);
    }

    /// <summary>
    /// O menu da foto (Assistir, Convidar, Enviar arquivo, apelido, silenciar): pelo botão direito ou a tecla de menu na linha do amigo, e quando a barra não pode abrir por cima para o cartão (vídeo na tela).
    /// Com o retângulo da linha ele abre ao lado dela (ao lado da barra, sem passar da régua); sem ele, no mouse.
    /// </summary>
    void MostrarMenuAmigoDaBarra(PedidoDeIr p)
    {
        if (p.Id == null || AmigoDaBarra(p.Id) is not { } amigo) return;
        var ancora = p.X != null ? AncoraAoLadoDaBarra(p) : new Rectangle(Cursor.Position.X, Cursor.Position.Y, 1, 1);
        HideFlyoutNow();
        MostrarMenuAmigo(amigo, ancora);
    }

    const string FraseForaDaSala = "Essa pessoa não está na sala agora. Espere ela entrar e tente de novo.";

    /// <summary>
    /// O chip Assistir/Assistindo da lista. <paramref name="abrir"/> é a intenção da pessoa (o que o chip dizia quando ela clicou) e só vale se bate com o estado AGORA: um segundo clique antes de a barra
    /// mostrar "Assistindo" (o link só entra depois de preparar o túnel) não pode fechar a live recém-aberta, que avisaria quem transmite. Não bateu = sem efeito. O trabalho é adiado, como o <c>barra.ir</c>;
    /// a frase de recusa (fora da sala, não está ao vivo) sai já.
    /// </summary>
    string? AssistirDaBarraWeb(string id, bool abrir)
    {
        if (IsDisposed) return null;
        if (_room?.Find(id) is not { } m || id == _room.MyId) return FraseForaDaSala;
        if (abrir && m.Live == null && !IsWatching(id)) return "Essa pessoa não está ao vivo agora.";
        BeginInvoke(() => ExecutarAssistirDaBarra(id, abrir));
        return null;
    }

    void ExecutarAssistirDaBarra(string id, bool abrir)
    {
        try
        {
            if (IsDisposed) return;
            bool abrindo = _barraAbrindo.TryGetValue(id, out long inicio) && RegraDoChip.AindaAbrindo(inicio, Environment.TickCount64);
            switch (RegraDoChip.Decidir(abrir, IsWatching(id), abrindo))
            {
                case AcaoDoChip.Fechar: ToggleWatchFriend(id); break; // fecha a live: EndLink avisa quem transmite
                case AcaoDoChip.Abrir:
                    if (_room?.Find(id) is not { Live: not null } membro) break; // a live acabou entre o clique e a vez dele
                    if (PalcoCheioAvisou()) break;
                    _ = AbrirLiveDaBarraAsync(membro);
                    break;
                // Nada: a intenção não bate com o estado (já abriu, já fechou, ou a abertura está a caminho)
            }
        }
        catch (Exception e) { Log.Info($"Interface web: o chip Assistir não deu certo ({e.GetType().Name})."); }
        finally { AvisarSalaDaBarra(); }
    }

    async Task AbrirLiveDaBarraAsync(Member membro)
    {
        long inicio = Environment.TickCount64;
        _barraAbrindo[membro.Id] = inicio;
        try { await WatchAsync(membro, "clique no amigo ao vivo (barra ou menu)"); }
        catch (Exception e) { Log.Info($"Interface web: o chip Assistir não abriu a live ({e.GetType().Name})."); }
        finally
        {
            if (_barraAbrindo.TryGetValue(membro.Id, out long atual) && atual == inicio) _barraAbrindo.Remove(membro.Id); // um pedido vencido que termina tarde não apaga o mais novo
            if (!IsDisposed) AvisarSalaDaBarra();
        }
    }

    /// <summary>A lista de amigos mudou por uma ação do app (abriu ou fechou uma live): a página lê a sala de novo na hora, sem esperar o tique de 2 s do Perfil, e o estado da barra ("Assistindo (N)") segue junto.</summary>
    void AvisarSalaDaBarra()
    {
        if (BarraWebAtiva) _barraWeb?.EmitirPerfilMudou("sala");
        AtualizarBarraWeb();
    }

    string? ConvidarDaBarraWeb(string id)
    {
        if (IsDisposed) return null;
        if (AmigoDaBarra(id) is not { Offline: false } amigo) return FraseForaDaSala;
        if (!(_sender.Running || _fakeLive)) { BeginInvoke(() => OpenGoLive(changing: false, convidarId: id)); return null; }
        if (!Privada.Ligada) return "A sua live é pública: ele já pode assistir.";
        if (Privada.EstaNaLista(id)) return "Ele já foi convidado para a sua transmissão.";
        _ = ConvidarDoMenuAsync(amigo);
        return null;
    }

    string? EnviarArquivoDaBarraWeb(string id)
    {
        if (IsDisposed) return null;
        if (AmigoDaBarra(id) is not { Offline: false }) return FraseForaDaSala;
        if (!ArquivosLigado) return "O envio de arquivos está desligado neste PC.";
        BeginInvoke(() => MostrarArquivos(id)); // spec 020, D9
        return null;
    }

    // ------------------------------------------------------------------ o Perfil da barra (lista de amigos e cartão)

    /// <summary>Quem a barra lista: os amigos do grupo escolhido no seletor (sem escolha, todos) mais a própria pessoa. A categoria Perfil das Configurações segue com todos.</summary>
    bool NoFiltroDeGrupo(string id) => _filtroGrupo == null || _salaUnida == null || _salaUnida.GruposDe(id).Contains(_filtroGrupo);

    FonteDePerfil FonteDePerfilDaBarra()
    {
        FonteDePerfilDaCasca(); // garante o tique de 2 s do Perfil (agora também com a barra web à vista)
        var p = PerfilDaCascaWeb;
        return new FonteDePerfil(p.Obter, p.Escolher, () => p.Membros().Where(m => m.Eu || NoFiltroDeGrupo(m.Id)).ToList(), p.Fichario, p.Ordenar, Destacar: p.Destacar);
    }
}

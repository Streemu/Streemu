using Streemu.Ui;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// A casca WebView2 da interface na janela principal (spec 048, F2; <see cref="CascaWeb"/>). <b>Dormente</b>: o host (<c>Dock=Fill</c>, escondido) ocupa a área da tela e só aparece quando a tela atual está
/// em <see cref="TelasDaCasca"/>, que está vazia (a primeira tela migrada, Novidades, é da F5). Com a chave desligada (<see cref="ChaveInterfaceWeb"/>: <c>STREEMU_UI</c> ou a chave da conta) nada nasce:
/// nem o host entra na janela, nem o ambiente da WebView2. A casca só desenha: conta, live e player continuam na <c>MainForm</c>, e o fallback para o WinForms não mexe em nada deles.
/// <para>Teste (Debug ou teste automático): <c>STREEMU_TEST_CASCA_PAGINA=1</c> (com <c>STREEMU_UI=web</c>) abre a casca com uma página de teste (dois campos e um botão) no lugar de uma tela migrada.</para>
/// </summary>
public sealed partial class MainForm
{
    readonly BufferedPanel _cascaHost = new() { Dock = DockStyle.Fill, Visible = false };
    CascaWeb? _cascaWeb;
    bool _cascaNoLugar, _cascaIniciando;
    Action? _aoMudarChaveWeb;

    static bool PaginaDeTesteDaCasca => Binarios.SubstituicaoLiberada && Environment.GetEnvironmentVariable("STREEMU_TEST_CASCA_PAGINA") == "1";

    /// <summary>
    /// O nome da tela atual na casca, ou nulo se a tela é do WinForms. Na F2 nenhuma tela migrou, então só a página de teste responde. A F5 mapeia aqui as vistas (<c>_novidadesView</c> etc.) para
    /// os nomes que registra em <see cref="TelasDaCasca"/>.
    /// </summary>
    string? TelaDaCasca() => PaginaDeTesteDaCasca ? "teste" : null;

    /// <summary>Chamado no BuildShell: liga os avisos (chave, escala, janela escondida) e, só com a chave ligada e uma tela migrada, cria a casca. Com a chave desligada não cria nada.</summary>
    void AdicionarCascaWeb()
    {
        CascaWeb.Telemetria = (tipo, dados) => _teleSessao?.Evento(tipo, dados); // Telemetria/InterfaceWebFallback.cs; a sessão local respeita diagnóstico desligado e modo anônimo
        _aoMudarChaveWeb = () => Ui(SincronizarCascaWeb); // a chave vem da thread da leitura da conta
        ChaveInterfaceWeb.Mudou += _aoMudarChaveWeb;
        UiScale.Changed += AtualizarEscalaDaCasca;
        Disposed += (_, _) => { ChaveInterfaceWeb.Mudou -= _aoMudarChaveWeb; UiScale.Changed -= AtualizarEscalaDaCasca; DescartarCascaWeb(); CascaWeb.EncerrarSessao(); if (!_cascaNoLugar) _cascaHost.Dispose(); };
        DpiChanged += (_, _) => BeginInvoke(AtualizarEscalaDaCasca); // outro monitor: a compensação de 1,12 (UiScale.Factor) pode mudar
        VisibleChanged += (_, _) => AtualizarOlharDaCasca();
        SizeChanged += (_, _) => AtualizarOlharDaCasca(); // minimizar muda WindowState
        Shown += (_, _) => SincronizarCascaWeb();
    }

    /// <summary>Chamado a cada <see cref="ApplyView"/> e quando a chave muda: mostra o host só se a tela atual é migrada e a casca pode abrir; cria a casca ao precisar e a descarta com a chave desligada.</summary>
    void SincronizarCascaWeb()
    {
        if (!ChaveInterfaceWeb.Ligada) { if (_cascaWeb != null || _cascaNoLugar) DescartarCascaWeb(); return; }
        var tela = TelaDaCasca();
        // depois de uma queda de processo (e só ela), a próxima entrada numa tela migrada tenta de novo; duas quedas na sessão = pegajoso (EstadoDaCasca.PodeEntrar)
        bool quer = CascaWeb.Sessao.PodeEntrar(tela != null && (TelasDaCasca.EstaMigrada(tela) || PaginaDeTesteDaCasca));
        if (quer && !_cascaNoLugar)
        {
            _cascaNoLugar = true;
            _cascaHost.BackColor = Theme.Surface;
            Controls.Add(_cascaHost);
            CorrigirOrdemDoEncaixe();
        }
        _cascaHost.Visible = quer;
        if (quer && _cascaWeb == null && !_cascaIniciando && IsHandleCreated) IniciarCascaWeb();
        AtualizarOlharDaCasca();
    }

    void IniciarCascaWeb()
    {
        var casca = _cascaWeb = new CascaWeb(_cascaHost, PaginaDaCasca, () => UiScale.Factor(this), Theme.Surface);
        // o mesmo guard do ScaleKeyFilter: a tecla só vale com a janela principal ativa
        casca.AoPassoDeEscala = passo => { if (Form.ActiveForm == this) StepScale(passo); };
        casca.AoEscalaPadrao = () => { if (Form.ActiveForm == this) ApplyUserScale(1, save: true); };
        casca.AoEsc = () => Form.ActiveForm == this && SairDaTelaCheiaDoPalco();
        casca.PaginaPronta += () => { if (_cascaWeb == casca) { casca.AtualizarEscala(); if (PaginaDeTesteDaCasca) casca.Focar(); } };
        casca.CaiuParaWinForms += _ => Ui(() => { if (_cascaWeb == casca) { DescartarCascaWeb(); ApplyView(); } }); // o ApplyView mostra a tela de sempre; o estado do app (conta, live, player) nem foi tocado
        _cascaIniciando = true;
        _ = IniciarCascaAsync(casca);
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
        : "";

    void AtualizarEscalaDaCasca() => _cascaWeb?.AtualizarEscala();

    /// <summary>A página está à vista? Janela visível e não minimizada, com o host da casca aparecendo: senão, a política de suspensão conta 5 s e suspende o navegador.</summary>
    void AtualizarOlharDaCasca() => _cascaWeb?.DefinirOlhando(Visible && WindowState != FormWindowState.Minimized && _cascaHost.Visible);

    void DescartarCascaWeb()
    {
        var casca = _cascaWeb;
        _cascaWeb = null;
        _cascaHost.Visible = false;
        casca?.Dispose();
    }
}

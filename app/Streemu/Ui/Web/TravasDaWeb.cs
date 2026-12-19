using Microsoft.Web.WebView2.Core;

namespace Streemu.Ui.Web;

/// <summary>
/// As travas de toda página do app que roda numa WebView2 (spec 048, 3.3), num só lugar: sem menu de contexto, zoom, arrastar, atalhos do navegador, caixas de diálogo, janela nova,
/// download nem permissão; só navega no endereço do <see cref="ServidorDeRecursos"/> (e na página que o app entrega); link para fora da página é decisão do app, nunca do navegador.
/// DevTools só em Debug. Uma instância por navegador (guarda a trava <c>_paginaEntregue</c>).
/// </summary>
internal sealed class TravasDaWeb
{
    readonly ServidorDeRecursos _servidor;
    readonly Action<string> _falhou;
    readonly Action<string>? _aoAbrirFora;
    bool _paginaEntregue;

    TravasDaWeb(ServidorDeRecursos servidor, Action<string> falhou, Action<string>? aoAbrirFora)
    {
        _servidor = servidor; _falhou = falhou; _aoAbrirFora = aoAbrirFora;
    }

    /// <summary>
    /// Trava <paramref name="web"/> e liga o servidor. <paramref name="falhou"/> recebe o motivo curto quando a navegação falha ou o processo do navegador cai.
    /// <paramref name="aoAbrirFora"/>: o endereço de um link que a página quis abrir fora (janela nova); nulo = descarta (a insígnia nunca abre link). O app é quem decide se abre.
    /// </summary>
    public static TravasDaWeb Aplicar(CoreWebView2 web, ServidorDeRecursos servidor, Action<string> falhou, Action<string>? aoAbrirFora = null)
    {
        var t = new TravasDaWeb(servidor, falhou, aoAbrirFora);
        t.Ligar(web);
        return t;
    }

    /// <summary>
    /// A trava de navegação: só a página que o app entrega (NavigateToString) e, dentro dela, o endereço de mentira; qualquer outra navegação é cancelada.
    /// O about:blank inicial não conta como a página do app: a trava só fecha quando ela chega de verdade.
    /// </summary>
    internal bool DeixaNavegar(string uri)
    {
        if (!_servidor.AceitaNavegacao(uri, _paginaEntregue)) return false;
        if (uri != "about:blank") _paginaEntregue = true;
        return true;
    }

    /// <summary>A página do app pode ser entregue de novo: o renderizador caiu e a casca recarrega a mesma página (spec 048, 3.2), que a trava, já fechada, cancelaria.</summary>
    internal void PermitirNovaEntrega() => _paginaEntregue = false;

    /// <summary>Só testes: uma trava sem navegador, para conferir a decisão de navegação.</summary>
    internal static TravasDaWeb ParaTeste(ServidorDeRecursos servidor) => new(servidor, _ => { }, null);

    void Ligar(CoreWebView2 web)
    {
        var s = web.Settings;
        s.AreDefaultContextMenusEnabled = false;
#if DEBUG
        s.AreDevToolsEnabled = true;
#else
        s.AreDevToolsEnabled = false;
#endif
        s.AreBrowserAcceleratorKeysEnabled = false; // sem F5, Ctrl+P, Ctrl+F, F12 etc. dentro da página
        s.AreDefaultScriptDialogsEnabled = false;
        s.AreHostObjectsAllowed = false;
        s.IsStatusBarEnabled = false;
        s.IsZoomControlEnabled = false;
        s.IsPinchZoomEnabled = false;
        s.IsSwipeNavigationEnabled = false;
        s.IsGeneralAutofillEnabled = false;
        s.IsPasswordAutosaveEnabled = false;
        s.IsBuiltInErrorPageEnabled = false;
        s.IsWebMessageEnabled = true;
        s.IsScriptEnabled = true;

        // De TODA origem de pedido, não só do documento: o filtro de dois argumentos vale só para pedidos "Document". Um iframe de outro endereço que a página (NavigateToString, origem
        // opaca) abre, como a revelação do fichário (/motor/revelacao.html), roda noutro processo; os subarquivos dele (CSS, JS) NÃO eram atendidos, ficavam parados (nem 200 nem erro) e
        // a página nunca terminava de carregar (medido em 2026-12-19 na WebView2 de verdade: só o 1o CSS e os 2 primeiros scripts chegavam ao app; o `iniciada` nunca saía e a casca desistia em 6 s).
        try { web.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All); }
        catch (Exception e) when (e is NotImplementedException or ArgumentException or System.Runtime.InteropServices.COMException) { web.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All); Streemu.Util.Log.Info($"Interface web: filtro de pedidos por origem indisponível ({e.GetType().Name}); runtime da WebView2 antigo, a revelação do fichário pode não abrir."); } // runtime velho sem o filtro por origem: o de antes
        web.WebResourceRequested += (_, e) => _servidor.Atender(web, e);
        web.NavigationStarting += (_, e) => { if (!DeixaNavegar(e.Uri)) e.Cancel = true; };
        web.NewWindowRequested += (_, e) => { e.Handled = true; if (_aoAbrirFora != null && !string.IsNullOrEmpty(e.Uri)) _aoAbrirFora(e.Uri); };
        web.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        web.DownloadStarting += (_, e) => e.Cancel = true;
        web.NavigationCompleted += (_, e) => { if (!e.IsSuccess) _falhou($"a navegação falhou ({e.WebErrorStatus})"); };
        web.ProcessFailed += (_, e) => { AmbienteWeb.AoCairProcesso(e.ProcessFailedKind); _falhou($"o processo do navegador caiu ({e.ProcessFailedKind})"); };
    }
}

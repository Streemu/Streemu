using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;

namespace Streemu.Ui.Web;

/// <summary>
/// Serve páginas e arquivos da memória do exe por um endereço de mentira (spec 048, 3.3), o padrão que a insígnia interativa já usava: <c>https://&lt;host&gt;.invalid/...</c>.
/// <c>.invalid</c> nunca resolve na rede: se a interceptação falhasse, nada sairia do PC. Só atende GET na própria origem; qualquer outro pedido (inclusive de fora) recebe 404 e nada sai pela rede.
/// Não guarda estado de navegação (a trava <c>_paginaEntregue</c> é de cada navegador, em <see cref="TravasDaWeb"/>): vários navegadores podem usar o mesmo servidor.
/// </summary>
internal sealed class ServidorDeRecursos
{
    /// <summary>O que o servidor decidiu para um pedido: 200 com o corpo e o tipo, ou 404.</summary>
    internal readonly record struct Resposta(int Status, byte[]? Corpo, string Tipo, string Caminho);

    readonly Func<string, byte[]?> _ler;
    readonly Func<string, string> _tipoDe;
    readonly string _prefixoDosRelativos;

    /// <param name="host">O nome do endereço de mentira, terminado em <c>.invalid</c>.</param>
    /// <param name="prefixoDosRelativos">Pasta dos arquivos que a página cita sem caminho (<c>href="pagina.css"</c> vira <c>https://host/&lt;prefixo&gt;pagina.css</c>), ex.: <c>motor/</c>.</param>
    /// <param name="ler">O conteúdo de um caminho (sem a barra do começo), ou nulo se não existe. Recebe texto que vem da página: quem lê confere o nome.</param>
    /// <param name="tipoDe">O Content-Type de um caminho.</param>
    public ServidorDeRecursos(string host, string prefixoDosRelativos, Func<string, byte[]?> ler, Func<string, string> tipoDe)
    {
        if (!host.EndsWith(".invalid", StringComparison.Ordinal)) throw new ArgumentException("o endereço de mentira tem que acabar em .invalid", nameof(host));
        Host = host;
        Origem = "https://" + host;
        _prefixoDosRelativos = prefixoDosRelativos;
        _ler = ler;
        _tipoDe = tipoDe;
    }

    public string Host { get; }
    public string Origem { get; }

    /// <summary>
    /// Esta navegação pode seguir? Só o endereço de mentira e, uma única vez, a página que o app entrega por <c>NavigateToString</c> (que chega como <c>data:text/html</c> ou <c>about:blank</c>).
    /// <paramref name="paginaEntregue"/>: a página do app já foi entregue; depois disso o <c>about:blank</c> e o <c>data:</c> são navegação de fora e são cancelados.
    /// </summary>
    public bool AceitaNavegacao(string uri, bool paginaEntregue) =>
        uri.StartsWith(Origem + "/", StringComparison.Ordinal)
        || (!paginaEntregue && (uri.StartsWith("data:text/html", StringComparison.Ordinal) || uri == "about:blank"));

    /// <summary>A mensagem da página vale? A página entregue por <c>NavigateToString</c> se apresenta como <c>about:blank</c>; as demais, pelo endereço de mentira. Qualquer outra origem é ignorada.</summary>
    public bool AceitaOrigemDaMensagem(string origem) => origem == "about:blank" || origem.StartsWith(Origem + "/", StringComparison.Ordinal);

    /// <summary>A decisão pura (sem WebView2): 200 só para GET na própria origem de um caminho que existe.</summary>
    public Resposta Decidir(string metodo, string uri)
    {
        if (uri.StartsWith(Origem + "/", StringComparison.Ordinal) && metodo == "GET" && Uri.TryCreate(uri, UriKind.Absolute, out var u))
        {
            string caminho = Uri.UnescapeDataString(u.AbsolutePath).TrimStart('/');
            if (_ler(caminho) is { } bytes) return new Resposta(200, bytes, _tipoDe(caminho), caminho);
            return new Resposta(404, null, "", caminho);
        }
        return new Resposta(404, null, "", "");
    }

    /// <summary>A arte do app não muda enquanto o exe é o mesmo e a mesma imagem reaparece a cada redesenho: pode ficar no cache (prazo curto, para a versão nova não mostrar a arte velha). O resto, nunca.</summary>
    internal static string CacheDe(string caminho) => caminho.StartsWith("arte/", StringComparison.Ordinal) || caminho.StartsWith("emotes/", StringComparison.Ordinal) ? "max-age=3600" : "no-store"; // o id do emote muda com a imagem

    /// <summary>Responde ao <c>WebResourceRequested</c>: a página e as camadas da memória do exe; o resto, 404.</summary>
    public void Atender(CoreWebView2 web, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var r = Decidir(e.Request.Method, e.Request.Uri);
        e.Response = r.Corpo == null
            ? web.Environment.CreateWebResourceResponse(null, 404, "Not Found", "Cache-Control: no-store")
            : web.Environment.CreateWebResourceResponse(new MemoryStream(r.Corpo), 200, "OK", $"Content-Type: {r.Tipo}\r\nAccess-Control-Allow-Origin: *\r\nCache-Control: {CacheDe(r.Caminho)}\r\nX-Content-Type-Options: nosniff");
    }

    /// <summary>
    /// A página com os endereços relativos trocados pelo endereço de mentira. Ela é entregue por <c>NavigateToString</c> e não por <c>Navigate</c> em <c>https://&lt;host&gt;/...</c>:
    /// medido em 2026-12-02, navegar para esse endereço a partir do <c>about:blank</c> inicial leva a WebView2 a abrir um processo de renderização novo e a página só começava a carregar uns 2 s
    /// depois do clique (a resposta da página saía em 13 ms; o primeiro pedido do CSS, 2 s depois). Com <c>NavigateToString</c> ela reaproveita o processo que já está de pé e começa em ~0,25 s.
    /// As camadas continuam saindo do endereço de mentira (<see cref="Atender"/>), por isso a política de conteúdo (CSP) da página passa a citá-lo no lugar de <c>'self'</c>.
    /// </summary>
    public string PaginaComEndereco(string html)
    {
        html = Regex.Replace(html, @"(<(?:link|script)\b[^>]*?\b(?:href|src)="")([a-z0-9._-]+"")", $"$1{Origem}/{_prefixoDosRelativos}$2");
        // entregue por NavigateToString a página não tem endereço (about:blank): o <base> faz os caminhos "/<id>/..." das camadas, miniaturas e bases da revelação e do fichário
        // caírem no endereço de mentira, como antes; a política de conteúdo libera só ele
        html = html.Replace("base-uri 'none'", $"base-uri {Origem}");
        html = Regex.Replace(html, @"<head>", $"<head>\n<base href=\"{Origem}/\">", RegexOptions.None, TimeSpan.FromSeconds(1));
        return html.Replace("'self'", Origem);
    }
}

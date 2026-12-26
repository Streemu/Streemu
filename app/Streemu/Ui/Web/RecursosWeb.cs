using System.Text.RegularExpressions;

namespace Streemu.Ui.Web;

/// <summary>
/// O pacote da interface web (a pasta <c>web/</c> da raiz do repositório) embutido no exe pelo target <c>StreemuWeb</c> do <c>Streemu.csproj</c> (spec 048, D4): o <c>web/public/index.html</c> e o que
/// o <c>npm run build</c> grava em <c>web/dist/</c>. Nada é extraído em disco: o <see cref="ServidorDeRecursos"/> os serve da memória. Nome do recurso: <c>Streemu.Web.&lt;caminho&gt;</c>.
/// <b>Lista fechada</b> (o caminho vem da página, que é conteúdo web): só os arquivos listados abaixo existem para ela, mais as imagens dos enfeites (<c>enfeites/&lt;nome&gt;.webp</c>, spec 057) que o build embutiu; tela nova que precise de outro arquivo o acrescenta aqui.
/// </summary>
internal static partial class RecursosWeb
{
    /// <summary>O caminho que a página pede (sem a barra do começo) e o nome do recurso embutido.</summary>
    static readonly Dictionary<string, string> Recursos = ComEnfeites(new(StringComparer.Ordinal)
    {
        ["index.html"] = "Streemu.Web.index.html",
        ["dist/principal.js"] = "Streemu.Web.dist/principal.js",
        ["dist/principal.css"] = "Streemu.Web.dist/principal.css",
    });

    [GeneratedRegex(@"\AStreemu\.Web\.(enfeites/[a-z0-9][a-z0-9-]{0,63}\.webp)\z")] private static partial Regex ImagemDeEnfeite();

    /// <summary>Os enfeites saem da lista de recursos do próprio exe (nada do que a página pede vira nome de recurso): só o que o build embutiu e tem o nome esperado.</summary>
    static Dictionary<string, string> ComEnfeites(Dictionary<string, string> recursos)
    {
        foreach (var nome in typeof(RecursosWeb).Assembly.GetManifestResourceNames())
            if (ImagemDeEnfeite().Match(nome) is { Success: true } m) recursos[m.Groups[1].Value] = nome;
        return recursos;
    }

    /// <summary>Os caminhos que existem para a página.</summary>
    public static IEnumerable<string> Caminhos => Recursos.Keys;

    /// <summary>O conteúdo do caminho, ou nulo se não está na lista ou o recurso não foi embutido (build sem a pasta <c>web/</c>).</summary>
    public static byte[]? Ler(string caminho)
    {
        if (!Recursos.TryGetValue(caminho, out var nome)) return null;
        using var fluxo = typeof(RecursosWeb).Assembly.GetManifestResourceStream(nome);
        if (fluxo == null) return null;
        var bytes = new byte[fluxo.Length];
        fluxo.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>O <c>index.html</c> embutido como texto (a página da casca, a partir da F5), ou vazio se não foi embutido.</summary>
    public static string PaginaInicial() => Ler("index.html") is { } b ? System.Text.Encoding.UTF8.GetString(b) : "";

    /// <summary>
    /// A página da casca do app: o <c>index.html</c> com o raiz marcado <c>data-casca="app"</c> (F5, herdado da F4). A casca entrega a página por <c>NavigateToString</c>, que não tem query string, então o
    /// <c>?casca=app</c> que a prova usa no navegador não chega; sem a marca, em janela abaixo de 600 px CSS apareceriam as abas de celular, que nunca são da casca do app (spec 048, seção 13).
    /// Com <paramref name="tema"/> (<c>claro</c> ou <c>escuro</c>, o do app agora) o raiz já sai com <c>data-tema</c>: sem isso o tema claro piscaria escuro até o <c>app.iniciar</c> responder.
    /// Qualquer outro valor é ignorado (o texto vai para dentro de um atributo HTML). Vazio se o pacote não foi embutido.
    /// </summary>
    public static string PaginaDaCasca(string? tema = null) => Marcar(PaginaInicial(), tema, null);

    /// <summary>
    /// A página da SEGUNDA WebView2, só da barra lateral (F8b, plano 048): o mesmo pacote e o mesmo <c>index.html</c>, com o raiz marcado <c>data-casca="app"</c> e <c>data-tela="barra"</c>. A página, ao ver a marca,
    /// monta só a barra (<c>barra-app.ts</c>). Mesma regra do tema: o raiz já sai com <c>data-tema</c>.
    /// </summary>
    public static string PaginaDaBarra(string? tema = null) => Marcar(PaginaInicial(), tema, "barra");

    /// <summary>A página da janela de página (menus, pergunta por cima do palco e caixa de denúncia): o mesmo pacote, com o raiz marcado <c>data-tela="menu"</c> (<c>menu-janela.ts</c>).</summary>
    public static string PaginaDoMenu(string? tema = null) => Marcar(PaginaInicial(), tema, "menu");

    /// <summary>A faixa de controles solta do palco, na janela por cima do vídeo (<c>palco-controles.ts</c>). <paramref name="papel"/> é <c>cheia</c> ou <c>pequena</c>.</summary>
    public static string PaginaDosControles(string papel, string? tema = null) =>
        Marcar(PaginaInicial(), tema, "palco-controles").Replace("data-tela=\"palco-controles\"", $"data-tela=\"palco-controles\" data-papel=\"{(papel == "cheia" ? "cheia" : "pequena")}\"", StringComparison.Ordinal);

    static string Marcar(string html, string? tema, string? tela)
    {
        int i = html.IndexOf("<html", StringComparison.Ordinal);
        if (i < 0) return html;
        string marcas = " data-casca=\"app\"" + (tela is "barra" or "menu" or "palco-controles" ? $" data-tela=\"{tela}\"" : "") + (tema is "claro" or "escuro" ? $" data-tema=\"{tema}\"" : "");
        return html.Insert(i + "<html".Length, marcas);
    }
}

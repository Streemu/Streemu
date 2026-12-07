namespace Streemu.Ui.Web;

/// <summary>
/// O pacote da interface web (a pasta <c>web/</c> da raiz do repositório) embutido no exe pelo target <c>StreemuWeb</c> do <c>Streemu.csproj</c> (spec 048, D4): o <c>web/public/index.html</c> e o que
/// o <c>npm run build</c> grava em <c>web/dist/</c>. Nada é extraído em disco: o <see cref="ServidorDeRecursos"/> os serve da memória. Nome do recurso: <c>Streemu.Web.&lt;caminho&gt;</c>.
/// <b>Lista fechada</b> (o caminho vem da página, que é conteúdo web): só os três arquivos abaixo existem para ela. A F5 acrescenta o que a tela precisar.
/// </summary>
internal static class RecursosWeb
{
    /// <summary>O caminho que a página pede (sem a barra do começo) e o nome do recurso embutido.</summary>
    static readonly Dictionary<string, string> Recursos = new(StringComparer.Ordinal)
    {
        ["index.html"] = "Streemu.Web.index.html",
        ["dist/principal.js"] = "Streemu.Web.dist/principal.js",
        ["dist/principal.css"] = "Streemu.Web.dist/principal.css",
    };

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
}

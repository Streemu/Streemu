using System.Text.RegularExpressions;

namespace Streemu.Ui.Insignias;

/// <summary>
/// Os arquivos de <c>app/Streemu/Insignias/</c> (o motor HTML/JS/CSS e as camadas de cada insígnia) que vão dentro do exe, porque o pacote de atualização é só o exe (spec 042, seção Insígnias).
/// O caminho é o da pasta com barra normal (<c>motor/pagina.html</c>, <c>mumu-shiny/fundo.webp</c>); o recurso se chama <c>Streemu.Insignia.&lt;pasta&gt;\&lt;arquivo&gt;</c> (Streemu.csproj).
/// Só lê o que está no exe: o caminho vem da página da WebView2, então é conferido antes (nada de <c>..</c>, letra maiúscula nem caminho absoluto).
/// </summary>
internal static class InsigniasEmbutidas
{
    const string Prefixo = "Streemu.Insignia.";
    static readonly Regex CaminhoValido = new(@"^[a-z0-9][a-z0-9._-]*(/[a-z0-9][a-z0-9._-]*)*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Os bytes do arquivo, ou nulo se o caminho é inválido ou não existe no exe.</summary>
    public static byte[]? LerRecurso(string caminho)
    {
        if (string.IsNullOrEmpty(caminho) || caminho.Length > 120 || !CaminhoValido.IsMatch(caminho)) return null;
        using var fluxo = typeof(InsigniasEmbutidas).Assembly.GetManifestResourceStream(Prefixo + caminho.Replace('/', '\\'));
        if (fluxo == null) return null;
        using var memoria = new MemoryStream((int)Math.Min(fluxo.Length, int.MaxValue));
        fluxo.CopyTo(memoria);
        return memoria.ToArray();
    }

    /// <summary>O Content-Type de cada extensão que as insígnias usam.</summary>
    public static string TipoDe(string caminho) => Path.GetExtension(caminho) switch
    {
        ".html" => "text/html; charset=utf-8",
        ".js" => "text/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".json" => "application/json; charset=utf-8",
        ".webp" => "image/webp",
        ".png" => "image/png",
        _ => "application/octet-stream",
    };
}

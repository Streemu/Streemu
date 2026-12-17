using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Streemu.Ui.Insignias.Pacotes;

/// <summary>
/// Uma insígnia do catálogo assinado (spec 043, 13.2). <see cref="Raridade"/> nula = raridade que este app não conhece: a insígnia grande não abre (só o cartão), como já é
/// com a Mumu convencida. <see cref="ExigeBilhete"/> = o pacote só sai do Worker das insígnias com o bilhete do relay (acesso <c>bilhete</c>). O campo <c>ganho</c> do servidor é ignorado.
/// </summary>
internal sealed record EntradaDoCatalogo(
    string Id, CatalogoDeInsignias.RaridadeDaInsignia? Raridade, string Nome, string Frase, bool ExigeBilhete, bool Especial, string? Dica,
    string PacoteSha, int PacoteTamanho, string? MiniaturaSha, bool Secreta = false);

/// <summary>O catálogo já conferido: <see cref="Versao"/> só cresce no servidor (segundos desde 1970 na montagem).</summary>
internal sealed record CatalogoDePacotes(long Versao, IReadOnlyList<EntradaDoCatalogo> Insignias);

/// <summary>
/// Lê e confere o <c>catalogo.json</c> (spec 043, 3 e 13.2). Puro: sem rede, disco nem estado, para provar com chave de teste.
/// O arquivo é um envelope <c>{"formato":1,"assinatura":"&lt;base64url&gt;","carga":"&lt;texto JSON&gt;"}</c>. A assinatura (ECDSA P-256, SHA-256, IEEE P1363) cobre os bytes UTF-8 de
/// <see cref="Prefixo"/> + a carga <b>como texto</b>; por isso a conferência vem ANTES de qualquer parse da carga: uma carga adulterada nunca chega ao leitor de JSON.
/// </summary>
internal static partial class CatalogoAssinado
{
    /// <summary>Separa este uso da chave de qualquer outro: uma assinatura do catálogo nunca vale como outra coisa. Igual ao do servidor (<c>insignias-pacotes/catalogo.js</c>).</summary>
    public const string Prefixo = "streemu-insignias-catalogo-v1\n";
    const int FormatoConhecido = 1;
    const int TamanhoMaximoDoEnvelope = 1024 * 1024; // um catálogo de verdade tem poucos KB; maior que isto é defeito ou ataque
    const int MaximoDeInsignias = 2000;

    [GeneratedRegex("^[a-z0-9-]{1,40}$")] private static partial Regex IdValido();
    [GeneratedRegex("^[0-9a-f]{64}$")] private static partial Regex ShaValido();

    /// <summary>A chave pública (SPKI DER em base64, uma linha) como <see cref="ECDsa"/>, ou nulo se o texto está vazio, torto ou não é P-256. Quem recebe nulo trata como "sem catálogo".</summary>
    public static ECDsa? ChaveDe(string? spkiBase64)
    {
        if (string.IsNullOrWhiteSpace(spkiBase64)) return null;
        ECDsa? chave = null;
        try
        {
            chave = ECDsa.Create();
            chave.ImportSubjectPublicKeyInfo(Convert.FromBase64String(spkiBase64.Trim()), out _);
            if (chave.KeySize == 256) return chave;
        }
        catch (Exception e) when (e is CryptographicException or FormatException or ArgumentException) { /* chave torta: sem catálogo */ }
        chave?.Dispose();
        return null;
    }

    /// <summary>
    /// Confere a assinatura e só então lê a carga. Nulo (com o motivo para o log, nunca para uma janela) se: o envelope não é JSON, o formato do envelope ou da carga é desconhecido
    /// (versão futura do formato: ignorada sem erro), a assinatura não bate ou a carga não é um catálogo. Entrada torta dentro de um catálogo assinado é pulada, não derruba o resto.
    /// </summary>
    public static CatalogoDePacotes? Ler(string? envelope, ECDsa chave, out string? motivo)
    {
        motivo = null;
        if (string.IsNullOrEmpty(envelope) || envelope.Length > TamanhoMaximoDoEnvelope) { motivo = "catálogo vazio ou grande demais"; return null; }
        string? cargaTexto;
        try
        {
            if (JsonNode.Parse(envelope) is not JsonObject env) { motivo = "o catálogo não é um objeto JSON"; return null; }
            if (!TemInteiro(env["formato"], FormatoConhecido)) { motivo = "formato de catálogo que este app não conhece"; return null; }
            cargaTexto = env["carga"] is JsonValue c && c.TryGetValue<string>(out var t) ? t : null;
            var assinatura = env["assinatura"] is JsonValue a && a.TryGetValue<string>(out var s) ? DeBase64Url(s) : null;
            if (cargaTexto == null || assinatura == null || assinatura.Length != 64) { motivo = "catálogo sem assinatura ou sem carga"; return null; }
            bool confere;
            try { confere = chave.VerifyData(Encoding.UTF8.GetBytes(Prefixo + cargaTexto), assinatura, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation); }
            catch (CryptographicException) { confere = false; }
            if (!confere) { motivo = "a assinatura do catálogo não confere"; return null; }
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException) { motivo = "o catálogo não é um JSON válido"; return null; }

        // a partir daqui a carga é de quem tem a chave privada
        try
        {
            if (JsonNode.Parse(cargaTexto) is not JsonObject carga) { motivo = "a carga do catálogo não é um objeto"; return null; }
            if (!TemInteiro(carga["formato"], FormatoConhecido)) { motivo = "formato de carga que este app não conhece"; return null; }
            if (carga["versao"] is not JsonValue v || !v.TryGetValue<long>(out var versao) || versao < 1) { motivo = "catálogo sem versão"; return null; }
            if (carga["insignias"] is not JsonArray lista) { motivo = "catálogo sem lista de insígnias"; return null; }
            var entradas = new List<EntradaDoCatalogo>();
            var vistos = new HashSet<string>(StringComparer.Ordinal);
            foreach (var no in lista.Take(MaximoDeInsignias))
                if (Entrada(no as JsonObject) is { } e && vistos.Add(e.Id)) entradas.Add(e);
            return new CatalogoDePacotes(versao, entradas);
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException) { motivo = "a carga do catálogo não é um JSON válido"; return null; }
    }

    static EntradaDoCatalogo? Entrada(JsonObject? o)
    {
        if (o == null) return null;
        var id = Texto(o["id"], 40);
        var nome = Texto(o["nome"], 60);
        var frase = Texto(o["frase"], 160);
        if (id == null || !IdValido().IsMatch(id) || nome == null || frase == null) return null;
        if (o["pacote"] is not JsonObject pacote || Texto(pacote["sha256"], 64) is not { } sha || !ShaValido().IsMatch(sha)) return null;
        if (pacote["tamanho"] is not JsonValue t || !t.TryGetValue<long>(out var tamanho) || tamanho < 1 || tamanho > PacoteDeInsignia.Limite) return null; // pacote maior que 4 MB: recusado aqui e no download
        string? miniatura = o["miniatura"] is JsonObject m && Texto(m["sha256"], 64) is { } ms && ShaValido().IsMatch(ms) ? ms : null;
        bool bilhete = Texto(o["acesso"], 20) != "livre"; // acesso ausente ou desconhecido conta como "bilhete": o lado seguro (sem bilhete o pacote só não baixa)
        bool especial = o["especial"] is JsonValue e && e.TryGetValue<bool>(out var b) && b;
        bool secreta = o["secreta"] is JsonValue sc && sc.TryGetValue<bool>(out var sb) && sb; // opcional; ausente ou torto = falso (catálogo antigo segue válido)
        return new EntradaDoCatalogo(id, ParaRaridade(Texto(o["raridade"], 20)), nome, frase, bilhete, especial, Texto(o["dica"], 160), sha, (int)tamanho, miniatura, secreta);
    }

    /// <summary>
    /// A raridade do catálogo para a do motor. O servidor escreve <c>única</c> com acento; <c>unica</c> também vale. Desconhecida (raridade nova de uma versão futura) = nulo: a insígnia
    /// aparece no catálogo mas não abre a grande, em vez de sair "comum" por engano.
    /// </summary>
    public static CatalogoDeInsignias.RaridadeDaInsignia? ParaRaridade(string? texto) => texto?.Trim().ToLowerInvariant() switch
    {
        "comum" => CatalogoDeInsignias.RaridadeDaInsignia.Comum,
        "incomum" => CatalogoDeInsignias.RaridadeDaInsignia.Incomum,
        "rara" => CatalogoDeInsignias.RaridadeDaInsignia.Rara,
        "ultrarara" => CatalogoDeInsignias.RaridadeDaInsignia.Ultrarara,
        "única" or "unica" => CatalogoDeInsignias.RaridadeDaInsignia.Unica,
        _ => null,
    };

    static bool TemInteiro(JsonNode? no, int esperado) => no is JsonValue v && v.TryGetValue<int>(out var n) && n == esperado;

    static string? Texto(JsonNode? no, int max) =>
        no is JsonValue v && v.TryGetValue<string>(out var s) && s.Length >= 1 && s.Length <= max && !s.Any(char.IsControl) ? s : null;

    /// <summary>Base64url sem preenchimento (o que o WebCrypto do servidor produz), ou nulo se não decodifica.</summary>
    public static byte[]? DeBase64Url(string? texto)
    {
        if (string.IsNullOrEmpty(texto)) return null;
        var t = texto.Replace('-', '+').Replace('_', '/');
        t = t.PadRight((t.Length + 3) / 4 * 4, '=');
        try { return Convert.FromBase64String(t); } catch (FormatException) { return null; }
    }
}

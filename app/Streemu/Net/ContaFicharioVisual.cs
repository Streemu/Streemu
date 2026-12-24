using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Streemu.Net;

/// <summary>
/// O fichário personalizado de uma conta (spec 042, 7.9): o tipo (material), a cor e o nome que os amigos veem. Cada campo nulo = o padrão (couro, a cor do tema, sem nome). Os ids são os do relay
/// (<c>FICHARIO_TIPOS</c> e <c>FICHARIO_CORES</c> em <c>relay/insignias.js</c>) e os da web (<c>fichario-visual-modelo.ts</c>); os valores de cor ficam só na web. O nome segue as regras do nome da conta
/// (<c>relay/nome.js</c>): até 24 caracteres, espaços colapsados, sem controle nem separador de linha; vazio = sem nome.
/// </summary>
public sealed record VisualDoFichario(string? Tipo = null, string? Cor = null, string? Nome = null, string? Bolso = null, string? Pingente = null, string? Fonte = null)
{
    public const int NomeMax = 24;

    /// <summary>Os tipos (capas) que existem: os do catálogo de enfeites (spec 057). Quem pode escolher cada um é decidido pela posse (<c>atelie</c>); sem ela, só os três de sempre (<see cref="TipoLivre"/>).</summary>
    public static readonly IReadOnlyList<string> Tipos = EnfeitesConhecidos.Do("capa");

    /// <summary>Os ids da paleta do fichário.</summary>
    public static readonly IReadOnlyList<string> Cores = ["ameixa", "lavanda", "menta", "pessego", "areia", "noite", "rosa", "musgo"];

    /// <summary>Nada escolhido (a linha nem existe no servidor).</summary>
    public bool Vazio => Tipo == null && Cor == null && Nome == null && Bolso == null && Pingente == null && Fonte == null;

    /// <summary>Os três tipos de todo mundo (os que valem com o relay antigo, sem o Ateliê).</summary>
    public static bool TipoLivre(string tipo) => tipo is "couro" or "tecido" or "fosco";

    /// <summary>
    /// Os invisíveis e os de direção que o nome não aceita (lista fechada, a mesma do relay e da web): hífen suave, marca de letra árabe, separador mongol, espaços de largura zero (U+200B, U+200C), marcas de direção
    /// (U+200E, U+200F, U+202A a U+202E, U+2066 a U+2069), operadores invisíveis (U+2060 a U+2064) e o U+FEFF (o JS o trata como espaço e o C# não). O ZWJ (U+200D) e as tags (U+E0020 a U+E007F) ficam de fora de propósito:
    /// sem eles não passam os emoji compostos (bandeira do arco-íris, pessoa com computador, bandeira da Inglaterra).
    /// </summary>
    public static bool Invisivel(int p) =>
        p is 0x00AD or 0x061C or 0x180E or 0x200B or 0x200C or 0x200E or 0x200F or 0xFEFF
        || p is >= 0x202A and <= 0x202E || p is >= 0x2060 and <= 0x2064 || p is >= 0x2066 and <= 0x2069;

    /// <summary>
    /// O nome pronto para enviar: espaços colapsados e aparado; só espaços ou nulo = nenhum (<paramref name="nome"/> nulo, vale). Falso se tem caractere de controle, invisível ou de direção (<see cref="Invisivel"/>) ou separador de linha, ou passa de 24 caracteres
    /// (a mesma regra do relay, que decide de verdade).
    /// </summary>
    public static bool NomeValido(string? texto, out string? nome)
    {
        nome = null;
        if (texto == null) return true;
        foreach (var r in texto.EnumerateRunes()) // por Rune, como o JS (que conta e confere por ponto de código)
        {
            var cat = Rune.GetUnicodeCategory(r);
            if (cat is UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator || Invisivel(r.Value)) return false;
        }
        if (texto.All(c => c == ' ')) return true; // vazio ou só espaços: sem nome
        var n = Regex.Replace(texto, @"\s+", " ").Trim();
        if (n.Length == 0 || n.EnumerateRunes().Count() > NomeMax) return false; // só NBSP e afins: o relay também recusa
        nome = n;
        return true;
    }

    /// <summary>O <c>visual</c> da resposta do relay, com tolerância: id que este app não conhece e nome fora da regra são ignorados (o relay pode ter id de uma versão futura). Nada válido = nulo.</summary>
    public static VisualDoFichario? DoJson(JsonNode? no)
    {
        if (no is not JsonObject o) return null;
        string? tipo = Conta.TextoDoJson(o["tipo"]), cor = Conta.TextoDoJson(o["cor"]);
        if (tipo != null && !Tipos.Contains(tipo)) tipo = null;
        if (cor != null && !Cores.Contains(cor)) cor = null;
        string? nome = NomeValido(Conta.TextoDoJson(o["nome"]), out var n) ? n : null;
        string? Enfeite(string lugar, string chave) => Conta.TextoDoJson(o[chave]) is { } s && EnfeitesConhecidos.Conhece(lugar, s) ? s : null;
        var v = new VisualDoFichario(tipo, cor, nome, Enfeite("bolso", "bolso"), Enfeite("pingente", "pingente"), Enfeite("fonte", "fonte"));
        return v.Vazio ? null : v;
    }
}

public sealed partial class Conta
{
    /// <summary>
    /// Grava o fichário personalizado (<c>POST /conta/fichario-visual</c>, spec 042, 7.9): o pedido TROCA tudo (campo nulo = padrão; nulo ou vazio limpa). A resposta traz o que o servidor guardou em
    /// <see cref="ResultadoVisual.FicharioVisual"/>. Servidor sem a rota (404) = <see cref="FalhaDoVisual.SemRota"/>.
    /// </summary>
    public Task<ResultadoVisual> DefinirFicharioVisualAsync(VisualDoFichario? visual)
    {
        // os campos do Ateliê (bolso, pingente, fonte) vão sempre, com nulo explícito: para o relay, AUSENTE é "mantém" (o app antigo não os conhece) e NULO é "volta ao padrão". Um relay antigo os ignora
        var corpo = new JsonObject { ["tipo"] = visual?.Tipo, ["cor"] = visual?.Cor, ["nome"] = visual?.Nome, ["bolso"] = visual?.Bolso, ["pingente"] = visual?.Pingente, ["fonte"] = visual?.Fonte };
        return ChamarVisualAsync(HttpMethod.Post, corpo, "/conta/fichario-visual");
    }
}

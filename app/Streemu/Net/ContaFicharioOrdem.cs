using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Streemu.Net;

/// <summary>A ordem que a pessoa deu às insígnias do próprio fichário, guardada na conta (vale em qualquer aparelho; a cópia local fica no estado do app).</summary>
public sealed partial class Conta
{
    /// <summary>Quantos ids a ordem leva no máximo (o mesmo teto do servidor).</summary>
    public const int OrdemMax = 500;

    /// <summary>
    /// Grava a ordem (<c>POST /conta/fichario-ordem</c>, corpo <c>{ ordem: [ids] }</c>, até 500 sem repetir, só insígnias da conta; lista vazia limpa). A resposta traz o que o servidor guardou em
    /// <see cref="ResultadoVisual.Ordem"/>. Servidor sem a rota ou conta não liberada (404) = <see cref="FalhaDoVisual.SemRota"/>; id que não é da conta (403, nada gravado) = <see cref="FalhaDoVisual.ItemIndisponivel"/>.
    /// </summary>
    public Task<ResultadoVisual> DefinirFicharioOrdemAsync(IEnumerable<string> ids) =>
        ChamarVisualAsync(HttpMethod.Post, new JsonObject { ["ordem"] = new JsonArray(ids.Select(id => (JsonNode?)JsonValue.Create(id)).ToArray()) }, "/conta/fichario-ordem");

    /// <summary>
    /// O campo <c>ordem</c> da resposta, com os três estados que o app precisa distinguir: chave ausente (servidor antigo ou conta não liberada) = <c>(false, null)</c>; <c>null</c> (a conta nunca guardou) =
    /// <c>(true, null)</c>; lista, até vazia = <c>(true, lista)</c>, só com ids de insígnia, sem repetir, até <see cref="OrdemMax"/>. Valor de outro tipo conta como ausente (nunca apaga a ordem local).
    /// </summary>
    internal static (bool NaConta, IReadOnlyList<string>? Ordem) OrdemDoJson(JsonObject j)
    {
        if (!j.ContainsKey("ordem")) return (false, null);
        var no = j["ordem"];
        if (no == null) return (true, null);
        if (no is not JsonArray lista) return (false, null);
        return (true, lista.Select(TextoDoJson).OfType<string>().Where(i => Regex.IsMatch(i, @"\A[a-z0-9][a-z0-9._-]{0,47}\z")).Distinct().Take(OrdemMax).ToList());
    }
}

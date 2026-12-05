using System.Net;
using System.Text.Json.Nodes;

namespace Streemu.Net;

/// <summary>
/// O que a conta tem para o baixador (<c>GET /conta/insignia</c>): os ids de itens, a insígnia em uso e os bilhetes (um por insígnia que a conta pode baixar; spec 043, 7.2 e 13.4).
/// Mora em <c>Net/</c> porque é o dado que a conta devolve: <c>Net/</c> não depende de <c>Ui/</c> (fase 4 do plano de módulos), e quem consome (o baixador em <c>Ui/Insignias/Pacotes</c>) é que importa este namespace.
/// </summary>
internal sealed record PosseDePacotes(IReadOnlyCollection<string> Itens, string? EmUso, IReadOnlyDictionary<string, string> Bilhetes);

public sealed partial class Conta
{
    /// <summary>
    /// O que o baixador de pacotes de insígnias precisa de <c>GET /conta/insignia</c> (spec 043, 7.2 e 13.4): os itens da conta, a insígnia em uso e os <c>bilhetes</c> (credenciais de 10 minutos, um por
    /// insígnia que a conta pode baixar; o app os trata como texto opaco). Nulo em qualquer falha (sem conta, sem rede, servidor antigo sem a rota): quem chama só não baixa nada nessa rodada.
    /// Roda de fundo, nunca na interface. Bilhete nunca vai ao log.
    /// </summary>
    internal async Task<PosseDePacotes?> ObterPosseDePacotesAsync()
    {
        ChamadaResultado? r = null;
        for (int tentativa = 0; tentativa < 2; tentativa++)
        {
            var token = await AcessoAsync(forcar: tentativa == 1);
            if (token == null) return null;
            r = await ChamarAsync(HttpMethod.Get, "/conta/insignia", null, token);
            if (r.SemRede) return null;
            if (r.Status != HttpStatusCode.Unauthorized) break;
        }
        if (r is not { Status: HttpStatusCode.OK, Json: { } j } || j["itens"] is not JsonArray itens) return null;
        var bilhetes = new Dictionary<string, string>(StringComparer.Ordinal);
        if (j["bilhetes"] is JsonObject lista)
            foreach (var (id, no) in lista)
                if (TextoDoJson(no) is { } bilhete) bilhetes[id] = bilhete;
        return new PosseDePacotes([.. itens.Select(x => TextoDoJson(x)).OfType<string>()], TextoDoJson(j["insignia"]), bilhetes);
    }
}

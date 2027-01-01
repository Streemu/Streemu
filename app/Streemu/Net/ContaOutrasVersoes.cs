using System.Net;
using System.Text.Json.Nodes;

namespace Streemu.Net;

/// <summary>
/// As rotas do cartão "outras versões" (spec 063, 4). Nada aqui lança nem vai para o log: servidor sem a rota (404), sem rede, demora ou resposta estranha
/// querem dizer "não mostra", em silêncio. Os pedidos só saem se a conta deste PC ainda for a pedida.
/// </summary>
public sealed partial class Conta
{
    const string RotaDasOutrasVersoes = "/conta/outras-versoes?de=windows";

    /// <summary>O que falta para esta conta conhecer; vazio ou nulo = não mostrar.</summary>
    public async Task<IReadOnlyList<string>?> OutrasVersoesAsync(string conta)
    {
        var r = await ChamarOutrasVersoesAsync(HttpMethod.Get, null, conta);
        return r is { Status: HttpStatusCode.OK } ? OutrasVersoes.LerFaltam(r.Json) : null;
    }

    /// <summary>"mostrou", "ver" ou "fechou". Verdadeiro só com o <c>ok</c> do servidor.</summary>
    public async Task<bool> ResponderOutrasVersoesAsync(string conta, string acao)
    {
        var r = await ChamarOutrasVersoesAsync(HttpMethod.Post, new JsonObject { ["acao"] = acao }, conta);
        return r is { Status: HttpStatusCode.OK } && r.Json?["ok"] is JsonValue v && v.TryGetValue<bool>(out var ok) && ok;
    }

    async Task<ChamadaResultado?> ChamarOutrasVersoesAsync(HttpMethod metodo, JsonObject? corpo, string conta)
    {
        try
        {
            ChamadaResultado? r = null;
            for (int tentativa = 0; tentativa < 2; tentativa++) // 401 renova o token e tenta uma vez mais
            {
                if (!TemConta || ContaId != conta) return null;
                var token = await AcessoAsync(forcar: tentativa == 1);
                if (token == null || ContaId != conta) return null;
                r = await ChamarAsync(metodo, RotaDasOutrasVersoes, corpo == null ? null : (JsonObject)corpo.DeepClone(), token);
                if (r.SemRede || r.Status != HttpStatusCode.Unauthorized) break;
            }
            return r;
        }
        catch (Exception) { return null; }
    }
}

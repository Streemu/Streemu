using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Streemu.Net;

/// <summary>Um enfeite como o servidor o descreve: <see cref="Ganho"/> é <c>livre</c>, <c>sorteio</c>, <c>nivel:N</c>, <c>acabamentos:N</c> ou <c>insignia:&lt;id&gt;</c>; <see cref="Preco"/> em retalhos (nulo = não se costura).</summary>
public sealed record ItemDoAtelie(string Id, string Raridade, string Ganho, int? Preco, bool Tem);

/// <summary>A escada de uma insígnia (spec 057, 3.1): passo (cópias + reforços), o maior acabamento liberado (0 a 3), o em uso, o passo do próximo e o preço do reforço (nulos = completa).</summary>
public sealed record CartaNoAtelie(int Passo, int Liberado, int EmUso, int? Proximo, int? Reforco);

/// <summary>O Ateliê da própria conta (chave <c>atelie</c> de <c>GET /conta/insignia</c>). Só da própria pessoa: nunca vai a amigo nem ao log.</summary>
public sealed record AtelieDaConta(int Retalhos, IReadOnlyList<ItemDoAtelie> Catalogo, IReadOnlyList<string> Novos, IReadOnlyDictionary<string, CartaNoAtelie> Cartas, EstiloDoNome? Nome)
{
    static readonly Regex Ganho = new(@"\A(?:livre|sorteio|nivel:[0-9]{1,4}|acabamentos:[0-9]{1,3}|insignia:[a-z0-9][a-z0-9._-]{0,47})\z", RegexOptions.CultureInvariant);
    static readonly Regex IdDeInsignia = new(@"\A[a-z0-9][a-z0-9._-]{0,47}\z", RegexOptions.CultureInvariant);
    static readonly string[] Raridades = ["comum", "incomum", "rara", "ultrarara", "unica"];

    /// <summary>
    /// Lê o <c>atelie</c> com tolerância: enfeite, insígnia ou valor que este app não conhece some sem derrubar a resposta. Nulo = não é o Ateliê (relay antigo, conta sem a interface nova ou sem <c>retalhos</c>).
    /// </summary>
    public static AtelieDaConta? DoJson(JsonNode? no)
    {
        if (no is not JsonObject o || Conta.InteiroDoJson(o["retalhos"]) is not { } retalhos) return null;
        var catalogo = new List<ItemDoAtelie>();
        var vistos = new HashSet<string>(StringComparer.Ordinal);
        if (o["catalogo"] is JsonArray lista)
            foreach (var item in lista.OfType<JsonObject>())
            {
                if (catalogo.Count >= 256 || Conta.TextoDoJson(item["id"]) is not { } id || !EnfeitesConhecidos.ConheceId(id) || !vistos.Add(id)) continue;
                if (Conta.TextoDoJson(item["raridade"]) is not { } raridade || !Raridades.Contains(raridade) || Conta.TextoDoJson(item["ganho"]) is not { } ganho || !Ganho.IsMatch(ganho)) continue;
                int? preco = Conta.InteiroDoJson(item["preco"]) is { } p && p is >= 0 and <= 99999 ? p : null;
                catalogo.Add(new(id, raridade, ganho, preco, Conta.BoolDoJson(item["tem"])));
            }
        var novos = o["novos"] is JsonArray n ? n.Select(Conta.TextoDoJson).OfType<string>().Where(EnfeitesConhecidos.ConheceId).Distinct().Take(64).ToList() : [];
        var cartas = new Dictionary<string, CartaNoAtelie>(StringComparer.Ordinal);
        if (o["cartas"] is JsonObject c)
            foreach (var (id, valor) in c)
            {
                if (cartas.Count >= 256 || !IdDeInsignia.IsMatch(id) || valor is not JsonObject v) continue;
                if (Conta.InteiroDoJson(v["passo"]) is not { } passo || Conta.InteiroDoJson(v["liberado"]) is not { } liberado) continue;
                liberado = Math.Clamp(liberado, 0, 3);
                int emUso = Math.Clamp(Conta.InteiroDoJson(v["em_uso"]) ?? 0, 0, liberado);
                int? Opcional(string chave) => Conta.InteiroDoJson(v[chave]) is { } x && x >= 0 ? Math.Min(x, 99999) : null;
                cartas[id] = new(Math.Clamp(passo, 0, 99999), liberado, emUso, Opcional("proximo"), Opcional("reforco"));
            }
        return new(Math.Clamp(retalhos, 0, 9_999_999), catalogo, novos, cartas, EstiloDoNome.DoJson(o["nome"]));
    }
}

/// <summary>A resposta de <c>POST /conta/atelie</c>: o Ateliê como ficou, ou a falha com a frase pronta do servidor.</summary>
public sealed record ResultadoAtelie(FalhaDoVisual Falha, string? Texto = null, AtelieDaConta? Atelie = null)
{
    public bool Ok => Falha == FalhaDoVisual.Nenhuma;
}

public sealed partial class Conta
{
    /// <summary>
    /// Costura, reforça, escolhe o acabamento ou o nome e marca enfeites vistos (<c>POST /conta/atelie</c>, spec 057, seção 8). O app nunca pede um prêmio: o servidor confere saldo e posse.
    /// Mesmo molde do <see cref="ChamarVisualAsync"/> (renova e tenta de novo no 401). Erro traz a frase do servidor (<c>texto</c>); nunca lança.
    /// </summary>
    public async Task<ResultadoAtelie> FazerNoAtelieAsync(JsonObject corpo)
    {
        ChamadaResultado? r = null;
        bool tinhaConta = TemConta;
        for (int tentativa = 0; tentativa < 2; tentativa++)
        {
            var token = await AcessoAsync(forcar: tentativa == 1);
            if (token == null)
                return TemConta ? new(FalhaDoVisual.SemRede, TextoSemRede) : new(FalhaDoVisual.Sessao, tinhaConta ? FraseSessaoEncerrada : "Entre na sua conta primeiro.");
            r = await ChamarAsync(HttpMethod.Post, "/conta/atelie", corpo, token);
            if (r.SemRede) return new(FalhaDoVisual.SemRede, TextoSemRede);
            if (r.Status != HttpStatusCode.Unauthorized) break;
        }
        if (r!.Status == HttpStatusCode.OK && AtelieDaConta.DoJson(r.Json?["atelie"]) is { } atelie) return new(FalhaDoVisual.Nenhuma, null, atelie);
        if (r.Status == HttpStatusCode.Unauthorized)
        {
            if (TextoDoJson(r.Json?["erro"]) == "conta_invalida") Apagar();
            return new(FalhaDoVisual.Sessao, FraseSessaoEncerrada);
        }
        var texto = TextoDoJson(r.Json?["texto"]) is { Length: <= 200 } t && !t.Any(char.IsControl) ? t : null;
        if (texto != null && r.Status != HttpStatusCode.OK) return new(FalhaDoVisual.Outra, texto);
        if (r.Status == HttpStatusCode.NotFound) return new(FalhaDoVisual.SemRota, "O servidor ainda não tem o Ateliê. Tente de novo mais tarde.");
        return new(FalhaDoVisual.Outra, "O servidor não aceitou. Tente de novo em instantes.");
    }
}

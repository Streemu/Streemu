using System.Text.Json.Nodes;

namespace Streemu.Net;

/// <summary>
/// Onde a conta está na barra de XP (spec 042, 7.2.1, emenda de 2026-12-03): o nível, os minutos já andados dentro dele (<see cref="Atual"/>), o custo do próximo nível
/// (<see cref="Proximo"/>) e o total acumulado. 1 XP = 1 minuto de uso. O servidor só manda o <c>xp_conta</c> para conta liberada pela chave das insígnias da 0.7.0; sem ele a barra não existe.
/// </summary>
public sealed record ProgressoDeNivel(int Nivel, int Atual, int Proximo, int Total)
{
    /// <summary>De 0 a 1, sempre abaixo de 1: a barra só fecha quando o nível sobe (o servidor também arredonda para baixo).</summary>
    public double Fracao => Proximo > 0 ? Math.Clamp((double)Atual / Proximo, 0, 0.999) : 0;

    /// <summary>Quantos XP (minutos de uso) faltam para o próximo nível; nunca zero (com zero o nível já teria subido).</summary>
    public int Faltam => Math.Max(1, Proximo - Atual);

    /// <summary>"Nível 7 · 28/72 XP": o texto curto da barra do cabeçalho e do cartão.</summary>
    public string Texto => $"Nível {Nivel} · {Atual}/{Proximo} XP";

    /// <summary>
    /// Lê o <c>xp_conta</c> da resposta (<c>atual</c>, <c>proximo</c> e <c>total</c>); o nível é o <c>nivel_conta</c> da mesma resposta (o guardado), sem cópia dentro do <c>xp_conta</c>. Nulo se faltar o objeto, o <c>nivel_conta</c> ou um dos campos, se algum número
    /// não for inteiro ou se o custo do próximo nível não for positivo: servidor antigo, conta sem a chave ou resposta torta nunca desenha barra nem derruba a leitura. Um <c>atual</c> acima do custo
    /// (relógio e servidor fora de compasso) é cortado para antes do fim.
    /// </summary>
    public static ProgressoDeNivel? DoJson(JsonNode? raiz)
    {
        if (raiz is not JsonObject j || j["xp_conta"] is not JsonObject xp) return null;
        if (Inteiro(j["nivel_conta"]) is not { } nivel || Inteiro(xp["atual"]) is not { } atual || Inteiro(xp["proximo"]) is not { } proximo || Inteiro(xp["total"]) is not { } total) return null;
        if (nivel < 0 || atual < 0 || proximo <= 0 || total < 0) return null;
        return new ProgressoDeNivel(nivel, Math.Min(atual, proximo - 1), proximo, total);
    }

    static int? Inteiro(JsonNode? no) => no is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;

    // ------------------------------------------------------------------ a curva da conta (só para a vitrine de teste; o servidor é quem manda os números de verdade)

    /// <summary>Quanto custa subir do nível <paramref name="n"/> - 1 ao <paramref name="n"/>: <c>min(144, 16 + 8n)</c> minutos (spec 044, 4.4). <b>Cópia</b> da curva do relay (<c>custoDoNivelDaConta</c>), só para a vitrine.</summary>
    public static int CustoDoNivel(int n) => Math.Min(144, 16 + 8 * n);

    /// <summary>Os minutos acumulados para chegar ao nível <paramref name="n"/>. <b>Cópia</b> da curva do relay (<c>minutosDoNivelDaConta</c>, <c>relay/uso.js</c>), só para a vitrine de teste: o app de verdade usa os números do servidor, então mudar a curva lá não exige mudar aqui (só a vitrine fica defasada).</summary>
    public static int MinutosDoNivel(int n) => n <= 0 ? 0 : n <= 16 ? 16 * n + 4 * n * (n + 1) : 1344 + 144 * (n - 16);

    /// <summary>Um progresso de mentira no nível <paramref name="nivel"/> com <paramref name="atual"/> minutos andados (cortado para caber no nível), pela curva da spec.</summary>
    public static ProgressoDeNivel DeTeste(int nivel, int atual)
    {
        nivel = Math.Max(0, nivel);
        int proximo = CustoDoNivel(nivel + 1);
        atual = Math.Clamp(atual, 0, proximo - 1);
        return new ProgressoDeNivel(nivel, atual, proximo, MinutosDoNivel(nivel) + atual);
    }
}

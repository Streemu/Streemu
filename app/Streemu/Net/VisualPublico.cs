using System.Text.Json.Nodes;
using Streemu.Util;

namespace Streemu.Net;

/// <summary>
/// O visual público de uma pessoa (spec 042, seção 5): a insígnia em uso, a cor do nome e o nível/moldura. Vem do servidor no campo opcional
/// <c>vis</c> = <c>{ "ins", "nv", "mol", "cor", "nc" }</c> (<c>nc</c> = nível da conta) e o app só desenha; quem decide o que a pessoa pode mostrar é o servidor.
/// Tudo é tolerante: campo ausente, de tipo errado ou com id que este app não conhece vira nulo no campo (app velho ou campo novo nunca derruba a lista).
/// </summary>
public sealed record VisualPublico(string? Insignia, string? Cor, int? Nivel, int? Moldura, int? NivelConta = null)
{
    /// <summary>Quantas faixas de moldura há e quantos níveis cada uma tem (spec 7.5: 5 faixas x 4 níveis).</summary>
    const int NiveisPorFaixa = 4;
    static readonly string[] Faixas = ["cobre", "prata", "ouro", "ametista", "lendario"];

    /// <summary>
    /// Quem sabe se um id de insígnia / de cor é conhecido: o catálogo da UI, ligado sozinho na carga do assembly (<c>Ui/Insignias/LigacaoComVisualPublico.cs</c>), para a rede não depender da UI.
    /// Sem a ligação nada é conhecido (o <c>Parse</c> devolve nulo), nunca lança.
    /// </summary>
    internal static Func<string?, bool> ConheceInsignia { get; set; } = _ => false;
    internal static Func<string?, bool> ConheceCor { get; set; } = _ => false;

    /// <summary>
    /// Lê o <c>vis</c> de uma pessoa. Devolve nulo se o campo não existe, não é objeto ou não sobrou nada que o app conheça; nunca lança nem registra log
    /// (aceite 2 da spec: o servidor pode mandar coisa nova antes de o app saber).
    /// </summary>
    public static VisualPublico? Parse(JsonNode? no)
    {
        if (no is not JsonObject o) return null;
        string? ins = Texto(o["ins"]);
        if (!ConheceInsignia(ins)) ins = null;
        string? cor = Texto(o["cor"]);
        if (!ConheceCor(cor)) cor = null;
        int? nivel = Inteiro(o["nv"]) is { } n && n > 0 ? n : null;
        int? moldura = Inteiro(o["mol"]) is { } m && m >= 0 ? m : null; // 0 é "sem moldura" e vale
        int? nivelConta = Inteiro(o["nc"]) is { } c && c > 0 ? c : null; // o nível da CONTA (spec 044, 4.3), que o cartão do perfil da interface web mostra; as telas de hoje não o leem
        if (ins == null && cor == null && nivelConta == null) return null; // nível e moldura sem insígnia não desenham nada; só o nc ainda vale (o cartão da interface web mostra o nível da conta; as telas de hoje só leem ins e cor)
        return new VisualPublico(ins, cor, nivel, moldura, nivelConta);
    }

    static string? Texto(JsonNode? no) => no is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;

    static int? Inteiro(JsonNode? no) => no is JsonValue v && v.TryGetValue<int>(out var n) ? n : null;

    /// <summary>
    /// O nível que decide a moldura: o <c>mol</c> que a pessoa escolheu mostrar (0 = sem moldura), senão o próprio <c>nv</c>, senão nenhum (fase 1: sem moldura).
    /// </summary>
    public int NivelDaMoldura => Moldura ?? Nivel ?? 0;

    /// <summary>
    /// A faixa e o número dentro dela (1 a 4) da moldura, ou nulo sem moldura. Níveis 1-4 cobre, 5-8 prata, 9-12 ouro, 13-16 ametista e 17-20 lendário (um desenho só,
    /// sempre o arquivo 1); acima de 20 continua lendário. Se a proposta da spec 7.5 mudar, muda aqui e no Android.
    /// </summary>
    public (string Faixa, int N)? FaixaDaMoldura => FaixaDoNivel(NivelDaMoldura);

    public static (string Faixa, int N)? FaixaDoNivel(int nivel)
    {
        if (nivel <= 0) return null;
        int faixa = Math.Min((nivel - 1) / NiveisPorFaixa, Faixas.Length - 1);
        string nome = Faixas[faixa];
        return (nome, nome == "lendario" ? 1 : (nivel - 1) % NiveisPorFaixa + 1);
    }

    /// <summary>
    /// STREEMU_TEST_INSIGNIA=&lt;ins&gt;,&lt;cor&gt;[,&lt;nivel&gt;] (ex.: <c>mumu-convencida,lilas,7</c>): o visual da PRÓPRIA pessoa só na tela local, para ver a insígnia sem o servidor.
    /// Só vale em Debug ou com teste ligado (<see cref="Binarios.SubstituicaoLiberada"/>, a mesma porta do STREEMU_FFMPEG_DIR); no Release fora de teste é ignorada.
    /// Nunca é enviada ao servidor nem aparece para outro: só a barra lateral deste PC lê.
    /// </summary>
    public static VisualPublico? DoTeste()
    {
        if (!Binarios.SubstituicaoLiberada) return null;
        return DoTeste(Environment.GetEnvironmentVariable("STREEMU_TEST_INSIGNIA"));
    }

    public static VisualPublico? DoTeste(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor)) return null;
        var partes = valor.Split(',', StringSplitOptions.TrimEntries);
        var obj = new JsonObject { ["ins"] = partes[0] };
        if (partes.Length > 1 && partes[1] != "") obj["cor"] = partes[1];
        if (partes.Length > 2 && int.TryParse(partes[2], out var nivel)) obj["nv"] = nivel;
        return Parse(obj);
    }
}

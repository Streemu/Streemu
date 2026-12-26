using System.Text.Json.Nodes;
using Streemu.Util;

namespace Streemu.Net;

/// <summary>
/// Os enfeites do Ateliê que este app conhece (spec 057, seção 4): a ÚNICA lista de valores por lugar no app. Os mesmos de <c>relay/enfeites.js</c> e de <c>web/src/enfeites-catalogo.ts</c>
/// (o teste <c>web-atelie-paridade-dos-enfeites</c> confere os três). Fica no núcleo porque o <c>vis</c> das pessoas (<see cref="VisualPublico"/>) também a usa.
/// Valor fora daqui some: nunca derruba a resposta nem vira classe CSS na página.
/// </summary>
public static class EnfeitesConhecidos
{
    public static readonly IReadOnlyList<string> Lugares = ["capa", "bolso", "pingente", "fonte", "efeito", "placa"];

    static readonly Dictionary<string, string[]> PorLugar = new(StringComparer.Ordinal)
    {
        ["capa"] = ["couro", "tecido", "fosco", "jeans", "cortica", "matelasse", "biblioteca", "vitral", "bosque", "fliperama", "grimorio", "aurora", "relicario", "horizonte"],
        ["bolso"] = ["liso", "leitoso", "bolinhas", "listras", "costurado", "glitter", "folhas", "perola", "vitral", "constelacao", "neon", "prisma", "horizonte"],
        ["pingente"] = ["metal", "patinha", "pipoca", "estrela", "coracao", "cogumelo", "lanterna", "guizo", "vitral", "controle", "lua", "cristal"],
        ["fonte"] = ["padrao", "livro", "caderno", "carta", "gibi", "terminal", "cartaz", "conto", "rabisco"],
        ["efeito"] = ["nenhum", "contorno", "pop", "costura", "ouro", "neon", "aurora", "aovivo", "estelar", "encanto", "horizonte"],
        ["placa"] = ["nenhuma", "xadrez", "bolinhas", "cozinha", "noite", "bosque", "fogueira", "vitral", "fliperama", "aurora"],
    };

    /// <summary>Os valores do lugar (vazio se o lugar não existe). O primeiro é o padrão.</summary>
    public static IReadOnlyList<string> Do(string lugar) => PorLugar.TryGetValue(lugar, out var v) ? v : [];

    public static bool Conhece(string lugar, string? valor) => valor != null && PorLugar.TryGetValue(lugar, out var v) && Array.IndexOf(v, valor) >= 0;

    /// <summary>O valor de quem não escolheu (o primeiro de cada lugar, como o <c>PADRAO</c> do relay).</summary>
    public static bool EhPadrao(string lugar, string? valor) => valor != null && PorLugar.TryGetValue(lugar, out var v) && v[0] == valor;

    /// <summary>O id completo (<c>lugar-valor</c>) de um enfeite conhecido.</summary>
    public static bool ConheceId(string? id)
    {
        if (id == null) return false;
        int i = id.IndexOf('-');
        return i > 0 && Conhece(id[..i], id[(i + 1)..]);
    }
}

/// <summary>O nome enfeitado (spec 057, seção 6): fonte, efeito e placa; nulo = padrão. Nada escolhido = o objeto nem existe.</summary>
public sealed record EstiloDoNome(string? Fonte = null, string? Efeito = null, string? Placa = null)
{
    /// <summary>Lê de um objeto com as chaves dadas (<c>f,e,p</c> no <c>vis</c>; <c>fonte,efeito,placa</c> no Ateliê). Valor desconhecido ou padrão some; nada sobrou = nulo.</summary>
    public static EstiloDoNome? DoJson(JsonNode? no, string fonte = "fonte", string efeito = "efeito", string placa = "placa")
    {
        if (no is not JsonObject o) return null;
        static string? Ler(JsonNode? n, string lugar) =>
            n is JsonValue v && v.TryGetValue<string>(out var s) && EnfeitesConhecidos.Conhece(lugar, s) && !EnfeitesConhecidos.EhPadrao(lugar, s) ? s : null;
        var estilo = new EstiloDoNome(Ler(o[fonte], "fonte"), Ler(o[efeito], "efeito"), Ler(o[placa], "placa"));
        return estilo == new EstiloDoNome() ? null : estilo;
    }
}

/// <summary>
/// O visual público de uma pessoa (spec 042, seção 5): a insígnia em uso, a cor do nome e o nível/moldura. Vem do servidor no campo opcional
/// <c>vis</c> = <c>{ "ins", "nv", "mol", "cor", "nc", "est" }</c> (<c>nc</c> = nível da conta; <c>est</c> = <c>{f, e, p}</c>, o nome enfeitado da spec 057) e o app só desenha; quem decide o que a pessoa pode mostrar é o servidor.
/// Tudo é tolerante: campo ausente, de tipo errado ou com id que este app não conhece vira nulo no campo (app velho ou campo novo nunca derruba a lista).
/// </summary>
public sealed record VisualPublico(string? Insignia, string? Cor, int? Nivel, int? Moldura, int? NivelConta = null, EstiloDoNome? Estilo = null, string? Foto = null)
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
        var estilo = EstiloDoNome.DoJson(o["est"], "f", "e", "p");
        // foto de perfil no servidor (spec 058): 32 hex; qualquer outra coisa é ignorada (o id vira parte de um endereço)
        string? foto = Texto(o["foto"]) is { Length: 32 } f && f.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f')) ? f : null;
        if (ins == null && cor == null && nivelConta == null && estilo == null && foto == null) return null; // nível e moldura sem insígnia não desenham nada; o nc e o nome enfeitado ainda valem (a interface web os mostra; as telas de hoje só leem ins e cor)
        return new VisualPublico(ins, cor, nivel, moldura, nivelConta, estilo, foto);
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

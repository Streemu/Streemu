using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text.Json;
using System.Text.Json.Nodes;
using Streemu.Net;
using Streemu.Util;

namespace Streemu.Ui.Insignias;

/// <summary>Uma insígnia da revelação: o que a página (<c>Insignias/motor/revelacao.js</c>) precisa para virar e mostrar a insígnia. <see cref="Manifesto"/> nulo = sem arte nenhuma (só o nome).</summary>
public sealed record ItemDaRevelacao(string Id, string Nome, string Frase, string Raridade, string Base, JsonNode? Manifesto)
{
    public JsonObject ToJson() => new()
    {
        ["id"] = Id,
        ["nome"] = Nome,
        ["frase"] = Frase,
        ["raridade"] = Raridade,
        ["base"] = Base,
        ["manifest"] = Manifesto?.DeepClone(),
    };
}

/// <summary>
/// As regras da revelação de insígnia nova (spec 042, seção 14), sem janela nem rede de verdade: quais ids valem, em que ordem as insígnias viram, o texto do indicador, o modo leve e a
/// mensagem que a página recebe. Quem fala com o servidor é o <c>MainForm.Revelacao.cs</c>; quem mostra é a <see cref="JanelaDeRevelacao"/>.
/// A ordem é da mais comum para a melhor (a que mais impressiona fica por último) e, entre raridades iguais, a que o servidor mandou.
/// </summary>
public static class RevelacaoDeInsignias
{
    /// <summary>As raridades, da menor para a maior: o mesmo vocabulário do motor de insígnias (<c>NIVEIS</c> em motor-insignia.js).</summary>
    public static readonly IReadOnlyList<string> Raridades = ["comum", "incomum", "rara", "ultrarara", "unica"];

    const int MaximoDeNovas = 64, LadoDaArte = 640, LadoDoRecorte = 128;
    /// <summary>Quanto a janela espera a arte do site chegar antes de abrir só com o recorte embutido: sem rede a pessoa não fica olhando um clique que não faz nada.</summary>
    static readonly TimeSpan EsperaDaArte = TimeSpan.FromSeconds(4);

    /// <summary>"comum", "incomum"... Insígnia sem insígnia (sem raridade definida) vale comum.</summary>
    public static string NomeDaRaridade(CatalogoDeInsignias.RaridadeDaInsignia? r) => r switch
    {
        CatalogoDeInsignias.RaridadeDaInsignia.Incomum => "incomum",
        CatalogoDeInsignias.RaridadeDaInsignia.Rara => "rara",
        CatalogoDeInsignias.RaridadeDaInsignia.Ultrarara => "ultrarara",
        CatalogoDeInsignias.RaridadeDaInsignia.Unica => "unica",
        _ => "comum",
    };

    /// <summary>
    /// As cartas de nível da conta (as mesmas de <c>CARTAS_DE_NIVEL</c> em <c>relay/conquistas.js</c>): chegam ao subir de nível e nenhuma entra no sorteio. A revelação na casca web põe estas antes das do sorteio
    /// (spec 054, decisão 5). O servidor não diz a origem de cada nova: o app deriva pelo id, e uma carta de nível futura que esta lista ainda não conhece vale como sorteio (só muda a ordem na fila).
    /// </summary>
    static readonly IReadOnlySet<string> CartasDeNivel = new HashSet<string>(StringComparer.Ordinal) { "mumu-aprendiz", "mumu-gruta", "mumu-guardia" };

    /// <summary>De onde veio a insígnia nova: <c>nivel</c> (carta de nível) ou <c>sorteio</c>.</summary>
    public static string Origem(string id) => CartasDeNivel.Contains(id) ? "nivel" : "sorteio";

    /// <summary>A posição da insígnia na ordem de raridade (0 = comum).</summary>
    public static int Posicao(string id) => Math.Max(0, Raridades.ToList().IndexOf(NomeDaRaridade(CatalogoDeInsignias.Raridade(id))));

    /// <summary>
    /// Os ids de <c>novas</c> que este app conhece, sem repetir. Id de uma versão futura do catálogo some: o servidor pode ter insígnia que este app ainda não desenha,
    /// e ela não vira insígnia vazia nem pontinho (nem conta no "N insígnias novas").
    /// </summary>
    public static IReadOnlyList<string> NovasConhecidas(IEnumerable<string>? novas) =>
        novas == null ? [] : novas.Where(CatalogoDeInsignias.Conhece).Distinct().Take(MaximoDeNovas).ToList();

    /// <summary>
    /// O filtro do spoiler (spec 042, 15.1), o único do app: as insígnias que a pessoa pode ver e escolher são as que a conta tem MENOS as ainda novas (não rereveladas). Insígnia nova
    /// não aparece na lista do Perfil, na prévia, na barra nem nas dicas até a insígnia virar; aí o servidor tira o id de <c>novas</c> e ela entra sozinha. A exceção é a que já está em uso
    /// (<paramref name="emUso"/>): o servidor não proíbe usar uma nova, e escondê-la do próprio menu deixaria a escolha marcada sem opção; ela fica como está. Mantém a ordem de <paramref name="possuidas"/>.
    /// </summary>
    public static IReadOnlyList<string> Escolhiveis(IEnumerable<string> possuidas, IEnumerable<string>? novas, string? emUso = null)
    {
        var escondidas = novas?.ToHashSet() ?? [];
        return possuidas.Where(id => !escondidas.Contains(id) || id == emUso).ToList();
    }

    /// <summary>Da mais comum para a melhor, mantendo a ordem de chegada entre raridades iguais.</summary>
    public static IReadOnlyList<string> Ordenar(IEnumerable<string> ids) =>
        ids.Select((id, i) => (id, i)).OrderBy(x => Posicao(x.id)).ThenBy(x => x.i).Select(x => x.id).ToList();

    /// <summary>
    /// A linha discreta do cartão "Insígnia e cor" ("1 insígnia nova", "3 insígnias novas"); vazio se não há nenhuma. A palavra é sempre "insígnia", nunca "insígnia nova" (spec 042, 15.2):
    /// "insígnia" é só o objeto visual.
    /// </summary>
    public static string TextoDasNovas(int quantas) => quantas <= 0 ? "" : quantas == 1 ? "1 insígnia nova" : $"{quantas} insígnias novas";

    /// <summary>O título da janela e da página da revelação: "Insígnia nova" para uma só, "Insígnias novas" para várias.</summary>
    public static string TituloDaRevelacao(int quantas) => quantas == 1 ? "Insígnia nova" : "Insígnias novas";

    /// <summary>
    /// O modo leve da insígnia interativa (e da revelação): o automático (live no ar, assistindo, jogo em tela cheia) OU a opção "Animações leves" dos Ajustes. A <b>revelação</b> não usa o
    /// automático (a animação toca sempre; decisão de 2026-12-02), só a opção: ver <see cref="LeveNaRevelacao"/>.
    /// </summary>
    public static bool Leve(bool automatico, bool opcao) => automatico || opcao;

    /// <summary>O modo leve das cartas na casca web (decisão de 2026-12-15): só a escolha da pessoa ("Animações leves" com as insígnias ligadas); nada automático (live, assistindo, Cinema, jogo em tela cheia, PC fraco).</summary>
    public static bool LeveDaCascaWeb(bool insigniasLigadas, bool animacoesLeves) => insigniasLigadas && animacoesLeves;

    /// <summary>O som do fichário web: o som que o app permite (sino, teste, modo silêncio) E fora da live (minha no ar, assistindo, Cinema, jogo em tela cheia). Regra de segurança do áudio: o corte é só de som.</summary>
    public static bool SomDaCascaWeb(bool somDoApp, bool emLive) => somDoApp && !emLive;

    /// <summary>A revelação só encurta com a opção "Animações leves"; live, assistindo e jogo em tela cheia não a tocam (a pessoa abre a revelação quando quer).</summary>
    public static bool LeveNaRevelacao(bool opcao) => opcao;

    /// <summary>Os ids que a página avisou ter virado (<c>{tipo:"vista", ids:[...]}</c>): só textos que este app conhece, sem repetir. Qualquer outra coisa vira lista vazia.</summary>
    public static IReadOnlyList<string> IdsDaVista(JsonElement raiz) =>
        raiz.TryGetProperty("ids", out var ids) && ids.ValueKind == JsonValueKind.Array
            ? NovasConhecidas(ids.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!))
            : [];

    /// <summary>A mensagem que a página espera depois do <c>iniciada</c>: as insígnias na ordem em que viram, o modo leve e a cor de fundo da janela.</summary>
    public static string Mensagem(IEnumerable<ItemDaRevelacao> itens, bool leve, Color fundo) => new JsonObject
    {
        ["tipo"] = "revelacao",
        ["itens"] = new JsonArray(itens.Select(i => (JsonNode?)i.ToJson()).ToArray()),
        ["leve"] = leve,
        ["fundo"] = $"#{fundo.R:x2}{fundo.G:x2}{fundo.B:x2}",
    }.ToJsonString();

    // ------------------------------------------------------------------ montar as insígnias

    /// <summary>
    /// As insígnias dos ids (já ordenados). A que tem insígnia interativa leva o manifesto embutido; a que não tem (a Mumu convencida) vira uma frente simples com a arte que o app já
    /// usa no cartão em GDI (a arte inteira do site, ou o recorte embutido se ela não chegar), com a abertura do círculo de uma insígnia comum. Nunca lança.
    /// </summary>
    public static async Task<IReadOnlyList<ItemDaRevelacao>> MontarAsync(IEnumerable<string> ids, CancellationToken ct = default)
    {
        var itens = new List<ItemDaRevelacao>();
        foreach (var id in ids)
        {
            if (!CatalogoDeInsignias.Conhece(id)) continue;
            try
            {
                if (CatalogoDeInsignias.Insignia(id) is { } dados && JsonNode.Parse(dados.ManifestoJson) is { } manifesto)
                    itens.Add(new(id, CatalogoDeInsignias.Nome(id), CatalogoDeInsignias.Frase(id), NomeDaRaridade(dados.Raridade), $"/{id}/", manifesto));
                else
                    itens.Add(new(id, CatalogoDeInsignias.Nome(id), CatalogoDeInsignias.Frase(id), "comum", "", await ManifestoSimplesAsync(id, ct)));
            }
            catch (Exception e) when (e is JsonException or IOException or System.Runtime.InteropServices.ExternalException or ArgumentException)
            {
                Log.Info($"Revelação: não consegui montar a insígnia de {id} ({e.GetType().Name}); ela segue como nova.");
            }
        }
        return itens;
    }

    /// <summary>O manifesto de uma frente simples: a arte numa camada só, e o recorte embutido no aro que abre. Nulo se nem o recorte existe.</summary>
    static async Task<JsonNode?> ManifestoSimplesAsync(string id, CancellationToken ct)
    {
        string? recorte = null, arte = null;
        if (CatalogoDeInsignias.Imagem(new VisualPublico(id, null, null, null), LadoDoRecorte) is { } bitmapDoRecorte) recorte = ComoDataUrl(bitmapDoRecorte, LadoDoRecorte); // do catálogo: não se descarta
        using (var inteira = await ObterArteAsync(id, ct)) if (inteira != null) arte = ComoDataUrl(inteira, LadoDaArte);
        arte ??= recorte;
        if (arte == null) return null;
        var (cx, cy) = CartaoDaInsignia.CentroDoRosto(id);
        var manifesto = new JsonObject
        {
            ["id"] = id,
            ["nome"] = CatalogoDeInsignias.Nome(id),
            ["frase"] = CatalogoDeInsignias.Frase(id),
            ["raridade"] = "comum",
            ["tamanho"] = new JsonArray(1000, 1400),
            ["rosto"] = new JsonArray(cx, cy),
            ["camadas"] = new JsonArray(new JsonObject { ["nome"] = "arte", ["arquivo"] = arte, ["profundidade"] = 0 }),
        };
        if (recorte != null) manifesto["insignia"] = recorte;
        return manifesto;
    }

    /// <summary>A arte inteira (embutida, ou a do site com espera curta); nula se não vier a tempo. Quem recebe descarta.</summary>
    static async Task<Bitmap?> ObterArteAsync(string id, CancellationToken ct)
    {
        if (CatalogoDeInsignias.ArteInteiraEmbutida(id) is { } embutida) return await Task.Run(() => (Bitmap?)UiBrand.LoadArt(embutida), ct);
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(EsperaDaArte);
        return await ArteInteira.ObterAsync(id, limite.Token); // nunca lança: o cancelamento vira nulo (o download segue e guarda no cache para a próxima vez)
    }

    /// <summary>O bitmap como PNG num <c>data:</c> URL, reduzido para caber em <paramref name="lado"/> (a janela mostra a arte em uns 300 px; a de 1024 só pesaria na mensagem).</summary>
    static string ComoDataUrl(Bitmap origem, int lado)
    {
        int maior = Math.Max(origem.Width, origem.Height);
        double f = maior > lado ? (double)lado / maior : 1;
        int w = Math.Max(1, (int)Math.Round(origem.Width * f)), h = Math.Max(1, (int)Math.Round(origem.Height * f));
        using var saida = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(saida))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(origem, 0, 0, w, h);
        }
        using var fluxo = new MemoryStream();
        saida.Save(fluxo, ImageFormat.Png);
        return "data:image/png;base64," + Convert.ToBase64String(fluxo.ToArray());
    }
}

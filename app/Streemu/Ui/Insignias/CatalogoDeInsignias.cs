using Streemu.Net;
using Streemu.Util;

namespace Streemu.Ui.Insignias;

/// <summary>
/// O catálogo de insígnias e cores do nome que este app sabe desenhar (spec 042). O servidor decide quem tem o quê; um id que não está aqui (insígnia
/// nova de uma versão futura) simplesmente não desenha nada. Também carrega, compõe e guarda os bitmaps: arte e moldura vêm de <c>Arte/</c>
/// (<c>insignia-&lt;id&gt;-&lt;px&gt;.png</c> e <c>moldura-&lt;faixa&gt;-&lt;n&gt;-&lt;px&gt;.png</c>).
/// Uso: <c>var img = CatalogoDeInsignias.Imagem(vis, Dp(28));</c> (28 dp é o lado da arte; o bitmap devolvido pode ser maior, por causa da moldura)
/// </summary>
public static class CatalogoDeInsignias
{
    public const string MumuConvencida = "mumu-convencida";
    /// <summary>A "Mumu brilhante", a primeira insígnia de raridade única (spec 042, seção Insígnias). O id é o mesmo da pasta da insígnia (<c>Insignias/mumu-shiny/</c>).</summary>
    public const string MumuBrilhante = "mumu-shiny";

    /// <summary>A insígnia na fonte de agora (<see cref="FonteDeInsignias.Atual"/>), ou nulo se o id é nulo ou desconhecido (insígnia nova de uma versão futura).</summary>
    static InsigniaDoCatalogo? Achar(string? id)
    {
        if (id == null) return null;
        foreach (var i in FonteDeInsignias.Atual.Catalogo()) if (i.Id == id) return i;
        return null;
    }

    public static bool Conhece(string? id) => Achar(id) != null;

    /// <summary>Todas as insígnias que a fonte tem, na ordem do menu do Perfil.</summary>
    public static IReadOnlyList<string> InsigniasConhecidas => [.. FonteDeInsignias.Atual.Catalogo().Select(i => i.Id)];

    /// <summary>O nome para a dica (tooltip), ou vazio se a insígnia não é conhecida.</summary>
    public static string Nome(string? id) => Achar(id)?.Nome ?? "";

    /// <summary>A frase do cartão (spec 042, 8.1), ou vazio se a insígnia não é conhecida.</summary>
    public static string Frase(string? id) => Achar(id)?.Frase ?? "";

    /// <summary>O "como obter" do catálogo assinado (spec 043), ou nulo se a insígnia não é conhecida ou o catálogo não diz.</summary>
    public static string? Dica(string? id) => Achar(id)?.Dica;

    /// <summary>A insígnia é secreta no catálogo (o fichário só a mostra a quem a tem)? Desconhecida ou catálogo sem o campo = falso.</summary>
    public static bool Secreta(string? id) => Achar(id)?.Secreta ?? false;

    /// <summary>A insígnia é especial no catálogo (dada só em ocasiões especiais)? Quem não a tem a vê sem nome, arte nem raridade, como no fichário de sempre. Desconhecida ou catálogo sem o campo = falso.</summary>
    public static bool Especial(string? id) => Achar(id)?.Especial ?? false;

    /// <summary>A raridade para listar a insígnia, mesmo sem pacote baixado ou sem insígnia grande (a do catálogo assinado quando a interativa não vale); nulo se desconhecida.</summary>
    public static RaridadeDaInsignia? RaridadeParaLista(string? id) => Achar(id) is { } i ? i.Raridade ?? i.RaridadeDoCatalogo : null;

    /// <summary>
    /// O arquivo da arte inteira no site (spec 042, 8.1), ou null se a insígnia não é conhecida ou não tem arte no site. Tem versão no nome: arte nova = arquivo novo
    /// (<c>-2</c>), nunca a troca do antigo, porque o site entrega com cache de um ano. O servidor nunca manda endereço; só este catálogo decide.
    /// A Mumu brilhante não tem: a insígnia dela vai dentro do app (<see cref="Insignia"/>), e o site ainda não serve as camadas. A Mumu convencida virou rara em 2026-12-02:
    /// a carta em camadas vai dentro do app, e o <c>-2</c> é um recorte quadrado da arte nova (3:4) em volta do rosto, para o cartão em GDI quando a carta não abre.
    /// </summary>
    public static string? ArquivoDaArteInteira(string? id) => id == MumuConvencida ? "mumu-convencida-2.png" : null;

    // ------------------------------------------------------------------ insígnias (spec 042, seção Insígnias)

    /// <summary>
    /// A raridade da insígnia, de cima para baixo no que a insígnia ganha (cada uma inclui as anteriores): comum = inclinação; incomum = borda brilhante; rara = cenário em camadas;
    /// ultrarara = Mumu holográfica saindo da moldura; única = animação exagerada na abertura e efeitos contínuos.
    /// </summary>
    public enum RaridadeDaInsignia { Comum, Incomum, Rara, Ultrarara, Unica }

    /// <summary>A insígnia interativa de uma insígnia: a raridade e o manifesto (o JSON que o motor lê, <c>Insignias/&lt;id&gt;/manifest.json</c>).</summary>
    public sealed record DadosDaInsignia(string Id, RaridadeDaInsignia Raridade, string ManifestoJson);

    /// <summary>A raridade da insígnia (da fonte), ou nulo se ela não tem insígnia interativa (só o cartão em GDI) ou o id é desconhecido.</summary>
    public static RaridadeDaInsignia? Raridade(string? id) => Achar(id)?.Raridade;

    /// <summary>A insígnia interativa, ou nulo se ela não tem (ou se o manifesto da fonte não abre).</summary>
    public static DadosDaInsignia? Insignia(string? id)
    {
        if (id == null || Raridade(id) is not { } raridade) return null;
        return FonteDeInsignias.Atual.Manifesto(id) is { } json ? new DadosDaInsignia(id, raridade, json) : null;
    }

    /// <summary>
    /// A arte inteira que vai dentro do exe (<c>Arte/&lt;nome&gt;.png</c>), para o cartão em GDI quando a insígnia interativa não abre (sem o runtime da WebView2); nulo se a insígnia
    /// não tem. É um recorte quadrado da arte da insígnia (a arte da Mumu convencida, ao contrário, vem do site, <see cref="ArquivoDaArteInteira"/>).
    /// </summary>
    public static string? ArteInteiraEmbutida(string? id) => id == MumuBrilhante ? "insignia-mumu-shiny-gdi.png" : null;

    // ------------------------------------------------------------------ cores do nome

    const string Lilas = "lilas";
    public const string RoxoDegrade = "roxo-degrade", RosaDegrade = "rosa-degrade", DouradoDegrade = "dourado-degrade", PretoBranco = "preto-branco", CromoGelo = "cromo-gelo";

    /// <summary>As duas paradas de cada tema (esquerda e direita) de um degradê horizontal.</summary>
    readonly record struct Paradas(Color EsquerdaClaro, Color DireitaClaro, Color EsquerdaEscuro, Color DireitaEscuro);

    /// <summary>Uma parada do cromo: a <see cref="Posicao"/> (0 = topo, 1 = base) na altura das letras (da caixa ascendente-descendente da fonte) e a cor ali.</summary>
    public readonly record struct ParadaDoCromo(float Posicao, Color Cor);

    /// <summary>As cores em degradê (esquerda para a direita), com duas paradas por tema. O preto-branco não está aqui: é o cromo, vertical (<see cref="Cromos"/>).</summary>
    /// <remarks>
    /// Regra: nenhum ponto do nome pode sumir nos fundos onde ele aparece (<c>Surface</c>, <c>SurfaceRaised</c>, a linha em destaque, o palco preto): 4,5:1 nos fundos de
    /// sempre e 3:1 no mínimo nos de destaque (o teste em <c>tests/Insignias</c> mede pelo <see cref="Ponto"/>). Nos degradês contínuos vale o preenchimento, com o matiz
    /// mudando bastante de uma ponta à outra (o brilho está preso pelo contraste).
    /// </remarks>
    static readonly Dictionary<string, Paradas> Degrades = new()
    {
        [RoxoDegrade] = new(Color.FromArgb(56, 60, 200), Color.FromArgb(150, 30, 160), Color.FromArgb(146, 168, 255), Color.FromArgb(240, 140, 255)),
        [RosaDegrade] = new(Color.FromArgb(184, 12, 92), Color.FromArgb(178, 60, 20), Color.FromArgb(255, 120, 196), Color.FromArgb(255, 176, 136)),
        [DouradoDegrade] = new(Color.FromArgb(164, 66, 0), Color.FromArgb(116, 96, 0), Color.FromArgb(255, 160, 60), Color.FromArgb(250, 230, 100)),
    };

    // ---- o cromo (preto-branco): degradê VERTICAL de 5 paradas, sem contorno, que imita metal espelhado: céu claro em cima, um corte seco do horizonte (em 0,50-0,51)
    // e a faixa escura embaixo, que volta a clarear até a base (o reflexo do chão). O id "preto-branco" fica o mesmo (já está nos servidores); só o desenho mudou do
    // blackwork (degradê horizontal com contorno inverso) para o cromo.
    // Duas cores do mesmo desenho: "preto-branco" é o cromo líquido (prata neutro; o nome na tela é "Cromo") e "cromo-gelo" é o cromo gelo (prata azulado).

    static ParadaDoCromo[] Cromo(params (float Posicao, int Rgb)[] paradas) =>
        [.. paradas.Select(p => new ParadaDoCromo(p.Posicao, Color.FromArgb(unchecked((int)0xFF000000) | p.Rgb)))];

    /// <summary>
    /// As paradas do cromo por tema (as duas cores, <see cref="PretoBranco"/> e <see cref="CromoGelo"/>, têm o mesmo desenho): topo (0), fim do céu (0,50), começo da faixa escura (0,51: o corte seco), meio do reflexo (0,75) e base (1).
    /// Exceções à regra de contraste do nome (o teste em <c>tests/Insignias</c> mede cada variante pelo <see cref="Ponto"/>): no escuro, o começo da faixa escura (0,50 a ~0,58)
    /// fica perto de 3,7:1 contra o Surface e só chega a 4,5:1 mais abaixo; no claro, o céu (0 a 0,50) é cinza médio e só se exige 3:1 nas pontas contra os fundos de sempre
    /// (a faixa escura de baixo, que é o corpo das letras, mantém os 4,5:1). Nos fundos de destaque o piso é menor nessas mesmas partes (~1,9:1 no escuro, ~2,5:1 no claro).
    /// O céu ficou no cinza médio do claro porque a linha clara/escura só aparece a 10 pt negrito se os dois lados forem bem diferentes.
    /// </summary>
    sealed record Cromos(ParadaDoCromo[] Claro, ParadaDoCromo[] Escuro);

    static readonly Dictionary<string, Cromos> CromosPorId = new()
    {
        [PretoBranco] = new(
            Claro: Cromo((0f, 0x5E6672), (.50f, 0x7A828E), (.51f, 0x121418), (.75f, 0x2E333C), (1f, 0x5E6674)),
            Escuro: Cromo((0f, 0xFFFFFF), (.50f, 0xE4E8EE), (.51f, 0x7C828D), (.75f, 0xA9B1BE), (1f, 0xEEF1F5))),
        [CromoGelo] = new(
            Claro: Cromo((0f, 0x506280), (.50f, 0x6F82A2), (.51f, 0x0B1220), (.75f, 0x263C5E), (1f, 0x4C6590)),
            Escuro: Cromo((0f, 0xF6FAFF), (.50f, 0xD7E3F2), (.51f, 0x6F82A6), (.75f, 0x9FBCDD), (1f, 0xE8F4FF))),
    };

    /// <summary>Onde o céu acaba e a faixa escura começa no cromo (o corte seco do horizonte), em fração da altura: o teste de contraste separa as duas partes aqui.</summary>
    public const float HorizonteDoCromo = 0.50f;

    /// <summary>A cor é o cromo: degradê vertical sem contorno (o desenho do nome segue outro caminho).</summary>
    public static bool EhCromo(string? id) => id != null && CromosPorId.ContainsKey(id);

    /// <summary>
    /// As paradas do cromo (topo para a base) na variante do tema de agora (ou do forçado), ou nulo se a cor não é um cromo. O desenho e a medição de contraste usam esta mesma lista.
    /// </summary>
    public static IReadOnlyList<ParadaDoCromo>? ParadasDoCromo(string? id, bool? light = null)
    {
        if (id == null || !CromosPorId.TryGetValue(id, out var c)) return null;
        return light ?? Theme.IsLight ? c.Claro : c.Escuro;
    }

    static Color Entre(Color a, Color b, float t) =>
        Color.FromArgb((int)Math.Round(a.R + (b.R - a.R) * t), (int)Math.Round(a.G + (b.G - a.G) * t), (int)Math.Round(a.B + (b.B - a.B) * t));

    /// <summary>
    /// A regra única do nome numa posição <paramref name="t"/>: a cor do preenchimento. Nos degradês horizontais, 0 = começo e 1 = fim do texto visível, linear entre as
    /// duas paradas; no cromo, 0 = topo e 1 = base da altura das letras, linear entre as paradas verticais. O desenho segue esta regra e o teste de contraste a mede.
    /// Nulo para cor sólida, desconhecida ou ausente.
    /// </summary>
    public static Color? Ponto(string? id, float t, bool? light = null)
    {
        t = Math.Clamp(t, 0f, 1f);
        if (ParadasDoCromo(id, light) is { } p)
        {
            for (int i = 1; i < p.Count; i++)
                if (t <= p[i].Posicao) return Entre(p[i - 1].Cor, p[i].Cor, p[i].Posicao <= p[i - 1].Posicao ? 1f : (t - p[i - 1].Posicao) / (p[i].Posicao - p[i - 1].Posicao));
            return p[^1].Cor;
        }
        if (id == null || !Degrades.TryGetValue(id, out var d)) return null;
        bool claro = light ?? Theme.IsLight;
        return Entre(claro ? d.EsquerdaClaro : d.EsquerdaEscuro, claro ? d.DireitaClaro : d.DireitaEscuro, t);
    }

    /// <summary>Todas as cores do nome que este app desenha (o lilás sólido e os degradês), na ordem da vitrine.</summary>
    public static IReadOnlyList<string> CoresConhecidas { get; } = [Lilas, RoxoDegrade, RosaDegrade, DouradoDegrade, PretoBranco, CromoGelo];

    public static bool ConheceCor(string? id) => id == Lilas || (id != null && (Degrades.ContainsKey(id) || CromosPorId.ContainsKey(id)));

    /// <summary>O nome que a pessoa lê no menu do Perfil, ou vazio se a cor não é conhecida. Curto de propósito: o chip mostra o nome escrito na própria cor.</summary>
    public static string NomeDaCor(string? id) => id switch
    {
        Lilas => "Lilás",
        RoxoDegrade => "Roxo",
        RosaDegrade => "Rosa",
        DouradoDegrade => "Dourado",
        PretoBranco => "Cromo",
        CromoGelo => "Cromo gelo",
        _ => "",
    };

    /// <summary>
    /// O degradê do nome (primeira e última parada) na variante do tema de agora (ou da forçada), ou nulo se a cor é sólida, desconhecida ou ausente. Nos degradês horizontais
    /// são a esquerda e a direita; no cromo, o topo e a base (o desenho do cromo usa todas as paradas, <see cref="ParadasDoCromo"/>).
    /// </summary>
    public static (Color Esquerda, Color Direita)? Degrade(string? id, bool? light = null)
    {
        if (ParadasDoCromo(id, light) is { } p) return (p[0].Cor, p[^1].Cor);
        if (id == null || !Degrades.TryGetValue(id, out var d)) return null;
        return light ?? Theme.IsLight ? (d.EsquerdaClaro, d.DireitaClaro) : (d.EsquerdaEscuro, d.DireitaEscuro);
    }

    /// <summary>
    /// A cor do nome na variante do tema de agora (cada cor tem a escura e a clara, spec aceite 5), ou nulo para uma cor desconhecida ou ausente. Num degradê, a cor sólida é a
    /// parada da esquerda: serve a quem não sabe pintar degradê (o mpv). No cromo, no escuro é a segunda parada (a do fim do céu, em 0,50: um cinza-prata claro) e no claro é a quarta
    /// (a terra, em 0,75: um grafite). No claro o céu é cinza médio (~3:1 no painel do mpv): a exceção de contraste do cromo só se justifica pelo efeito de metal, que no mpv não existe,
    /// então ali vale a regra de sempre (4,5:1 no painel, que segue o tema).
    /// </summary>
    public static Color? CorDoNome(string? id, bool? light = null) => id == Lilas
        ? (light ?? Theme.IsLight ? Color.FromArgb(118, 64, 214) : Color.FromArgb(184, 150, 255))
        : ParadasDoCromo(id, light) is { } p ? ((light ?? Theme.IsLight) ? p[3].Cor : p[1].Cor) : Degrade(id, light)?.Esquerda;

    // ------------------------------------------------------------------ bitmaps

    /// <summary>Tamanhos em que a arte do rosto existe (T8): a arte é sempre desenhada no lado pedido, nunca encolhida para caber na moldura.</summary>
    static readonly int[] TamanhosDaArte = [16, 20, 24, 28, 32, 40, 48, 56, 64, 72, 96, 128];
    /// <summary>Tamanhos em que cada moldura existe (spec 7.5): o menor que cobre o quadrado composto é reduzido até ele.</summary>
    static readonly int[] TamanhosDaMoldura = [36, 40, 48, 56, 64, 72, 96, 128];

    /// <summary>
    /// Quanto do quadrado composto a arte ocupa: 28/36 em TODAS as faixas (conceito Gatinho, spec 042 7.5): o anel é fino e igual em todas, e os enfeites (orelhas, coração,
    /// estrela) ficam nos cantos do quadrado, fora do miolo, então a arte não encolhe por faixa. Quadrado de 36 dp para arte de 28 dp, como no gerador das molduras.
    /// </summary>
    const double FracaoDaArteComMoldura = 28.0 / 36.0;

    /// <summary>A fração do quadrado que a arte ocupa: 1 sem moldura, ou a da faixa.</summary>
    static double FracaoDaArte(string? faixa) => faixa == null ? 1.0 : FracaoDaArteComMoldura;

    /// <summary>
    /// O lado, em pixels reais, do quadrado composto para uma arte de <paramref name="arte"/> pixels: a moldura fica POR FORA da arte (a arte nunca encolhe), então o quadrado
    /// cresce com o enfeite da faixa. Sem faixa (sem moldura) é a própria arte.
    /// </summary>
    public static int Lado(string? faixa, int arte) => (int)Math.Round(arte / FracaoDaArte(faixa));

    /// <summary>
    /// O maior quadrado composto que existe para esta arte (hoje igual em todas as faixas): a largura fixa do espaço da insígnia no fim da linha, para a ARTE de todas as linhas
    /// ficar na mesma coluna, qualquer que seja a moldura de cada pessoa.
    /// </summary>
    public static int LadoMaximo(int arte) => Lado("ouro", arte);

    const int MaxComposicoes = 64;
    static readonly object Gate = new();
    static readonly Dictionary<string, Bitmap?> Fontes = new();
    static readonly Dictionary<(string Id, string? Faixa, int N, int Arte), Bitmap> Prontas = new();

    /// <summary>
    /// A insígnia pronta: a arte com exatamente <paramref name="arte"/> pixels reais (passe <c>UiScale.Dp</c>) no centro e, se há nível, a moldura por fora, num quadrado de
    /// <see cref="Lado"/> pixels (o bitmap é maior que a arte com moldura). Nulo se a pessoa não tem insígnia que este app conheça. O bitmap é do catálogo (guardado e
    /// reaproveitado): quem chama só desenha, nunca descarta.
    /// </summary>
    public static Bitmap? Imagem(VisualPublico? vis, int arte)
    {
        if (vis?.Insignia is not { } id || !Conhece(id) || arte <= 0) return null;
        var faixa = vis.FaixaDaMoldura;
        var chave = (id, faixa?.Faixa, faixa?.N ?? 0, arte);
        lock (Gate)
        {
            if (Prontas.TryGetValue(chave, out var pronta)) return pronta;
            if (Prontas.Count >= MaxComposicoes) { foreach (var b in Prontas.Values) b.Dispose(); Prontas.Clear(); } // poucas medidas são usadas (DPI, escala); o teto só evita crescer sem fim
            var nova = Compor(id, faixa, arte);
            if (nova != null) Prontas[chave] = nova;
            return nova;
        }
    }

    static Bitmap? Compor(string id, (string Faixa, int N)? faixa, int arte)
    {
        int lado = Lado(faixa?.Faixa, arte);
        var moldura = faixa is { } f ? Fonte($"moldura-{f.Faixa}-{f.N}-{Escolher(TamanhosDaMoldura, lado)}.png") : null;
        if (moldura == null) lado = arte; // moldura que falta: só a arte, como sem nível
        var rosto = Fonte($"insignia-{id}-{Escolher(TamanhosDaArte, arte)}.png");
        if (rosto == null) return null;
        var pronta = new Bitmap(lado, lado, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(pronta);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        g.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighQuality;
        int folga = (lado - arte) / 2;
        g.DrawImage(rosto, new Rectangle(folga, folga, arte, arte));
        if (moldura != null) g.DrawImage(moldura, new Rectangle(0, 0, lado, lado)); // o miolo da moldura é transparente: o anel e os enfeites ficam por fora da arte
        return pronta;
    }

    /// <summary>O menor tamanho que cobre <paramref name="alvo"/> pixels reais; se nenhum cobre, o maior (reduzir é melhor que ampliar).</summary>
    static int Escolher(int[] tamanhos, int alvo)
    {
        foreach (int t in tamanhos) if (t >= alvo) return t;
        return tamanhos[^1];
    }

    /// <summary>Um PNG embutido, decodificado uma vez; arte que falta vira nulo (o nome aparece sem insígnia em vez de a tela falhar).</summary>
    static Bitmap? Fonte(string arquivo)
    {
        if (Fontes.TryGetValue(arquivo, out var guardado)) return guardado;
        Bitmap? bmp;
        try { bmp = UiBrand.LoadArt(arquivo); }
        catch (FileNotFoundException) { bmp = null; }
        Fontes[arquivo] = bmp;
        return bmp;
    }
}

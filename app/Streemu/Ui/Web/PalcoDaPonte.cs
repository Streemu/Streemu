using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Streemu.Ui.Web;

internal enum EstadoDaPeca { Abrindo, Tocando, Pausada, Consertando, Falhou }

internal enum NivelDaLive { Boa, Alerta, Ruim, Normalizada }

/// <summary>Os mesmos nomes do <c>GestoDaPeca</c> do host nativo (quem junta converte pelo nome), menos a roda: ela vai direto no volume, no app. <c>Reagir</c> não é do mouse: abre o campo das reações (spec 041).</summary>
internal enum TipoDeGesto { Clique, DuploClique, ArrastoComeco, ArrastoFim, Menu, Moveu, Reagir }

/// <summary><paramref name="Foto"/> é a chave para pedir a imagem (<c>palco.imagem</c>), nunca a imagem nem o id da conta.</summary>
internal sealed record PessoaNoPalco(string Nome, string? Foto = null);

internal sealed record QualidadeNoPalco(NivelDaLive Nivel, string Frase);

/// <param name="Id">Opaco, do <see cref="PalcoDaPonte.NumeradorDoPalco"/>.</param>
internal sealed record LiveNoPalco(string Id, string Nome, string Jogo, DateTimeOffset? Desde, string? Foto, bool Previa, EstadoDaPeca Estado, string? Frase, QualidadeNoPalco? Qualidade,
    int Volume, bool Mudo, IReadOnlyList<PessoaNoPalco> Quem, double Proporcao, bool PodeDenunciar, bool PodeConsertar, bool Pequena, string? Cor = null, string? Anunciada = null, bool Reacoes = false, bool ReagirNovo = false, bool LinkDaLive = false);

/// <param name="N">Só cresce: a página reage uma vez a cada um.</param>
internal sealed record GestoNoPalco(long N, string Id, TipoDeGesto Tipo, int X, int Y, string? Alvo = null);

internal sealed record EstadoDoPalco(IReadOnlyList<LiveNoPalco> Lives, string? TelaCheia, bool SomSegueFoco, string? AtalhoPequena, GestoNoPalco? Gesto, string? Aviso = null, bool MostrarReacoes = true, bool AnimarEmotes = true);

/// <summary>Uma peça que a página quer com vídeo, já em pixels físicos, relativa à área da casca.</summary>
internal sealed record PecaPedida(string Id, Rectangle Onde, bool Pequena);

/// <summary>A lista vai na ordem de empilhamento (a primeira é a de baixo). Quem não está nela não tem vídeo à vista.</summary>
internal sealed record LayoutPedido(int N, string Preset, IReadOnlyList<PecaPedida> Pecas);

/// <summary>
/// O JSON do módulo <c>palco</c> e a validação do que a página pede (CONTRATO-INTERFACE 3.22), sem janela nem player, para os testes conferirem. A página recebe só nomes e frases:
/// o id de cada live é um número de sessão, nunca IP, porta, código de pareamento nem id de conta.
/// </summary>
internal static partial class PalcoDaPonte
{
    public const string Modulo = "palco";
    public const int MaximoDePecas = 4, Frase = 200;
    /// <summary>Folga, em px CSS, para o arredondamento da conta da página contra o tamanho da própria página.</summary>
    const double Folga = 1;
    /// <summary>Quanto a página (px CSS vezes a escala) pode diferir da área, em px físicos: o <c>innerWidth</c> é inteiro, e 1 px CSS vira a escala.</summary>
    static double FolgaDaArea(double escala) => Math.Max(2, escala);
    /// <summary>Teto do que a página pode dizer medir: maior que três telas 8K lado a lado.</summary>
    const double LadoMaximo = 30_000;

    [GeneratedRegex(@"\Ap[1-9][0-9]{0,8}\z")] private static partial Regex IdDoPalco();

    public static bool EhId(string? id) => id != null && IdDoPalco().IsMatch(id);

    // as chaves de imagem como o Cinema as faz: a letra, o resumo de 16 e, na foto, a versão. Um id de conta, um endereço ou uma imagem não passam
    [GeneratedRegex(@"\A[fc][0-9a-f]{16}(-[0-9a-f]{1,8})?\z")] private static partial Regex ChaveDeImagem();
    // a porta que sobra depois de o IP virar marcadores
    [GeneratedRegex(@"•••:\d{1,5}")] private static partial Regex Porta();

    [GeneratedRegex(@"\A[a-z-]{1,24}\z")] private static partial Regex NomeDeCor();

    static string? Chave(string? foto) => foto != null && ChaveDeImagem().IsMatch(foto) ? foto : null;

    /// <summary>Um id por objeto de live enquanto ele existir (<c>p1</c>, <c>p2</c>...), sem segurar o objeto na memória. A live reaberta é outro objeto e ganha outro id.</summary>
    internal sealed class NumeradorDoPalco
    {
        readonly ConditionalWeakTable<object, string> _ids = [];
        int _numero;
        public string Id(object live) => _ids.GetValue(live, _ => "p" + ++_numero);
    }

    // ------------------------------------------------------------------ o estado

    static string Limpo(string? t, int maximo = Frase) => Porta().Replace(TransmitirDaPonte.LimparTexto(t, maximo), "•••");

    static string Minusculo<T>(T valor) where T : struct, Enum => JsonNamingPolicy.CamelCase.ConvertName(valor.ToString());

    /// <summary>Nunca lança por causa de um dado torto: live sem id opaco fica de fora, e referência a live que não está na lista vira nulo.</summary>
    public static JsonObject Montar(EstadoDoPalco e)
    {
        var lives = e.Lives.Where(l => EhId(l.Id)).DistinctBy(l => l.Id).ToList();
        var ids = lives.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
        return new JsonObject
        {
            ["lives"] = new JsonArray(lives.Select(l => (JsonNode)new JsonObject
            {
                ["id"] = l.Id,
                ["nome"] = Limpo(l.Nome, 60),
                ["jogo"] = Limpo(l.Jogo, 80),
                ["desde"] = l.Desde?.ToUnixTimeMilliseconds(),
                ["foto"] = Chave(l.Foto),
                ["previa"] = l.Previa,
                ["estado"] = Minusculo(l.Estado),
                ["frase"] = l.Frase is null ? null : Limpo(l.Frase),
                ["qualidade"] = l.Qualidade is not { } q ? null : new JsonObject { ["nivel"] = Minusculo(q.Nivel), ["frase"] = Limpo(q.Frase) },
                ["volume"] = Math.Clamp(l.Volume, 0, 100),
                ["mudo"] = l.Mudo,
                ["quem"] = new JsonArray(l.Quem.Select(p => (JsonNode)new JsonObject { ["nome"] = Limpo(p.Nome, 60), ["foto"] = Chave(p.Foto) }).ToArray()),
                // NaN ou infinito aqui derrubaria a serialização do estado inteiro
                ["proporcao"] = double.IsFinite(l.Proporcao) && l.Proporcao is >= 0.2 and <= 6 ? l.Proporcao : 16d / 9,
                ["podeDenunciar"] = l.PodeDenunciar,
                ["podeConsertar"] = l.PodeConsertar,
                ["pequena"] = l.Pequena,
                // o nome da cor (spec 042), nunca um valor de cor; a qualidade é a que o amigo anuncia
                ["cor"] = l.Cor is { } c && NomeDeCor().IsMatch(c) ? c : null,
                ["anunciada"] = string.IsNullOrWhiteSpace(l.Anunciada) ? null : Limpo(l.Anunciada, 40),
                ["reacoes"] = l.Reacoes,
                ["reagirNovo"] = l.Reacoes && l.ReagirNovo,
                // copiar o link é só na minha própria prévia (spec 059)
                ["linkDaLive"] = l.Previa && l.LinkDaLive,
            }).ToArray()),
            ["telaCheia"] = e.TelaCheia != null && ids.Contains(e.TelaCheia) ? e.TelaCheia : null,
            ["somSegueFoco"] = e.SomSegueFoco,
            ["mostrarReacoes"] = e.MostrarReacoes,
            ["animarEmotes"] = e.AnimarEmotes,
            ["aviso"] = e.Aviso is null ? null : Limpo(e.Aviso),
            ["atalhoPequena"] = e.AtalhoPequena is null ? null : Limpo(e.AtalhoPequena, 40),
            ["gesto"] = e.Gesto is not { } g || !ids.Contains(g.Id) ? null : new JsonObject
            {
                ["n"] = g.N,
                ["id"] = g.Id,
                ["tipo"] = Minusculo(g.Tipo),
                ["x"] = g.X,
                ["y"] = g.Y,
                ["alvo"] = g.Alvo != null && ids.Contains(g.Alvo) ? g.Alvo : null,
            },
        };
    }

    // ------------------------------------------------------------------ o que a página pede

    static RecusaDaPonte SumiuDoPalco() => new(Ponte.Motivo.ValorInvalido, "Essa live já saiu do palco.");

    /// <summary>O <c>id</c> do pedido, conferido contra as lives de agora.</summary>
    public static string LerId(LeitorDeDados d, IReadOnlyCollection<string> vivas)
    {
        string id = d.Texto("id", 16);
        return vivas.Contains(id) ? id : throw SumiuDoPalco();
    }

    /// <summary><c>volume {id, valor}</c>, na escala do <c>PlayerAudio</c> (0 a 100).</summary>
    public static (string Id, int Valor) LerVolume(LeitorDeDados d, IReadOnlyCollection<string> vivas) => (LerId(d, vivas), d.Inteiro("valor", 0, 100));

    /// <summary>O retângulo do botão na página que pediu, em px CSS (<c>emotes {id, x, y, largura, altura}</c>).</summary>
    public static Rectangle LerAncora(LeitorDeDados d) => new(d.Inteiro("x", -100, 20_000), d.Inteiro("y", -100, 20_000), d.Inteiro("largura", 0, 1000), d.Inteiro("altura", 0, 1000));

    /// <summary><c>tecla {id, tecla}</c>: lista fechada. F, M e as setas a página transforma nas ações próprias.</summary>
    public static (string Id, string Tecla) LerTecla(LeitorDeDados d, IReadOnlyCollection<string> vivas) => (LerId(d, vivas), d.UmDe("tecla", "esc"));

    /// <summary><c>imagem {chave}</c>.</summary>
    public static string LerChaveDeImagem(LeitorDeDados d) => d.Texto("chave", 64);

    /// <summary>O pedido foi feito para outro tamanho de página (redimensionamento em curso): recusa esperada, não defeito.</summary>
    public static bool PaginaAtrasada(JsonElement dados, double escala, Size area) =>
        dados.ValueKind == JsonValueKind.Object && dados.TryGetProperty("palco", out var p) && p.ValueKind == JsonValueKind.Object
        && p.TryGetProperty("w", out var w) && w.ValueKind == JsonValueKind.Number && w.TryGetDouble(out double largura) && p.TryGetProperty("h", out var h) && h.ValueKind == JsonValueKind.Number && h.TryGetDouble(out double altura)
        && (Math.Abs(largura * escala - area.Width) > FolgaDaArea(escala) || Math.Abs(altura * escala - area.Height) > FolgaDaArea(escala));

    /// <summary>
    /// <c>layout {n, preset, palco:{w,h}, pecas:[{id,x,y,w,h,pequena}]}</c> em px CSS, convertido para px físicos da área da casca. Qualquer coisa fora do lugar recusa o pedido INTEIRO
    /// (<see cref="RecusaDaPonte"/>), e quem chama fica com o último layout bom: meio layout deixaria um vídeo sobre a barra de outro.
    /// </summary>
    /// <param name="dados">O <c>dados</c> do envelope.</param>
    /// <param name="escala">Pixels físicos por px CSS da casca (DPI vezes zoom).</param>
    /// <param name="area">A área da casca (a da página) em pixels físicos. A página que diz medir outra coisa está atrasada num redimensionamento: recusa, e ela tenta de novo.</param>
    public static LayoutPedido LerLayout(JsonElement dados, double escala, Size area, IReadOnlyCollection<string> vivas)
    {
        if (!double.IsFinite(escala) || escala <= 0 || area.Width <= 0 || area.Height <= 0) throw LeitorDeDados.ForaDoFormato();
        var cabecalho = new LeitorDeDados(dados);
        int n = cabecalho.Inteiro("n", 1, int.MaxValue);
        string preset = cabecalho.UmDe("preset", "cheio", "lado", "foco", "grade", "janelinha");
        var pagina = Campo(dados, "palco", JsonValueKind.Object);
        double largura = Numero(pagina, "w"), altura = Numero(pagina, "h");
        if (largura <= 0 || altura <= 0 || largura > LadoMaximo || altura > LadoMaximo) throw LeitorDeDados.ForaDoFormato();
        if (Math.Abs(largura * escala - area.Width) > FolgaDaArea(escala) || Math.Abs(altura * escala - area.Height) > FolgaDaArea(escala)) throw LeitorDeDados.ForaDoFormato();
        var lista = Campo(dados, "pecas", JsonValueKind.Array);
        if (lista.GetArrayLength() > MaximoDePecas) throw LeitorDeDados.ForaDoFormato();

        var pecas = new List<PecaPedida>(MaximoDePecas);
        var vistos = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in lista.EnumerateArray())
        {
            var leitor = new LeitorDeDados(item);
            string id = leitor.Texto("id", 16);
            if (!vivas.Contains(id)) throw SumiuDoPalco();
            if (!vistos.Add(id)) throw LeitorDeDados.ForaDoFormato();
            double x = Numero(item, "x"), y = Numero(item, "y"), w = Numero(item, "w"), h = Numero(item, "h");
            if (x < 0 || y < 0 || w <= 0 || h <= 0 || x + w > largura + Folga || y + h > altura + Folga) throw LeitorDeDados.ForaDoFormato();
            // as quatro bordas são arredondadas em separado: a página já as alinhou aos pixels, e assim duas vizinhas não se sobrepõem
            int esquerda = Borda(x, escala, area.Width), topo = Borda(y, escala, area.Height), direita = Borda(x + w, escala, area.Width), base_ = Borda(y + h, escala, area.Height);
            if (direita <= esquerda || base_ <= topo) throw LeitorDeDados.ForaDoFormato();
            pecas.Add(new(id, Rectangle.FromLTRB(esquerda, topo, direita, base_), leitor.Booleano("pequena")));
        }
        return new(n, preset, pecas);
    }

    static int Borda(double css, double escala, int limite) => (int)Math.Clamp(Math.Round(css * escala, MidpointRounding.AwayFromZero), 0, limite);

    static JsonElement Campo(JsonElement de, string nome, JsonValueKind tipo) =>
        de.ValueKind == JsonValueKind.Object && de.TryGetProperty(nome, out var v) && v.ValueKind == tipo ? v : throw LeitorDeDados.ForaDoFormato();

    static double Numero(JsonElement de, string nome) =>
        Campo(de, nome, JsonValueKind.Number) is var v && v.TryGetDouble(out double n) && double.IsFinite(n) ? n : throw LeitorDeDados.ForaDoFormato();
}

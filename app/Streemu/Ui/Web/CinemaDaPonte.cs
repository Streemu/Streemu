using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Streemu.Ui.Web;

/// <summary>Uma pessoa na sala ou num cartão. <paramref name="Foto"/> é a chave para pedir a imagem (<c>cinema.imagem</c>), nunca a imagem.</summary>
internal sealed record PessoaDoCinema(string Nome, string? Papel = null, string? Estado = null, string Tom = "", string? Foto = null);

internal sealed record CartaoDoCinema(string Id, string Nome, string Anfitriao, string Estado, int? Pessoas, IReadOnlyList<PessoaDoCinema> Quem, string? Capa);

internal sealed record OpcaoDaPagina(string Codigo, string Titulo, string Detalhe, string Rotulo, bool Primario, bool Habilitado);

internal sealed record ProgressoDoCinema(int Pct, double BytesPorSegundo, string Falta);

internal sealed record EntradaDaPagina(string Id, string Tipo, string Titulo, string Subtitulo, string Estado, string Pergunta, string Rodape, IReadOnlyList<OpcaoDaPagina> Opcoes,
    string? Capa, ProgressoDoCinema? Progresso);

internal sealed record FilaDaPagina(IReadOnlyList<string> Itens, int Atual, bool Minha, string Dono, bool Aberta);

internal sealed record OpcoesDoAnfitriao(bool Todos, bool Transmitir, bool Esperar, bool EsperarVisivel);

/// <summary>Os botões que o mpv desenha dentro do vídeo; a página só os mostra quando a interface do mpv está desligada.</summary>
internal sealed record ControlesDoCinema(bool Tocando, bool PodeControlar, bool Aguardando, string Tempo);

internal sealed record SessaoDaPagina(string Id, string Tipo, string Titulo, string Dono, bool Anfitriao, string Linha, IReadOnlyList<PessoaDoCinema> Pessoas, FilaDaPagina Fila,
    OpcoesDoAnfitriao? Opcoes, ControlesDoCinema? Controles, bool TelaCheia);

internal sealed record EstadoDoCinema(string Vista, string? Aviso, string? SemRede, bool Participando, IReadOnlyList<CartaoDoCinema> Sessoes, EntradaDaPagina? Entrada, SessaoDaPagina? Sessao);

/// <summary>
/// O JSON do módulo <c>cinema</c> e as contas puras do buraco do vídeo (spec 048), sem janela nem mpv, para os testes conferirem. A página recebe só nomes e frases: nunca caminho, IP, código nem token
/// (todo texto livre passa pelo <see cref="TransmitirDaPonte.LimparTexto"/>).
/// </summary>
internal static class CinemaDaPonte
{
    public const string Modulo = "cinema";
    public const int Frase = 400;
    /// <summary>Menor buraco que vale: abaixo disso a medida é de uma página ainda se montando.</summary>
    public const int LarguraMinima = 160, AlturaMinima = 90;
    /// <summary>Quanto o vídeo fica no último lugar bom quando a página para de dizer onde é (recarregando, travada); depois ocupa a área toda, para nunca sumir com o filme tocando.</summary>
    public static readonly TimeSpan EsperaDaArea = TimeSpan.FromSeconds(2);

    public static string IdDoAnuncio(JsonObject anuncio) => "an-" + Resumo((string?)anuncio["de"] + "|" + (string?)anuncio["filme"]);

    public static string Resumo(string texto) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(texto)))[..16];

    static string Limpo(string? t, int maximo = Frase) => TransmitirDaPonte.LimparTexto(t, maximo);

    public static JsonObject Montar(EstadoDoCinema e) => new()
    {
        ["vista"] = e.Vista,
        ["aviso"] = e.Aviso is null ? null : Limpo(e.Aviso),
        ["semRede"] = e.SemRede is null ? null : Limpo(e.SemRede),
        ["participando"] = e.Participando,
        ["sessoes"] = new JsonArray(e.Sessoes.Select(s => (JsonNode)new JsonObject
        {
            ["id"] = s.Id, ["nome"] = Limpo(s.Nome, 160), ["anfitriao"] = Limpo(s.Anfitriao, 60), ["estado"] = s.Estado, ["pessoas"] = s.Pessoas,
            ["quem"] = Pessoas(s.Quem), ["capa"] = s.Capa,
        }).ToArray()),
        ["entrada"] = e.Entrada is not { } en ? null : new JsonObject
        {
            ["id"] = en.Id, ["tipo"] = en.Tipo, ["titulo"] = Limpo(en.Titulo, 160), ["subtitulo"] = Limpo(en.Subtitulo, 80), ["estado"] = en.Estado,
            ["pergunta"] = Limpo(en.Pergunta, 120), ["rodape"] = Limpo(en.Rodape), ["capa"] = en.Capa,
            ["opcoes"] = new JsonArray(en.Opcoes.Select(o => (JsonNode)new JsonObject
            {
                ["codigo"] = o.Codigo, ["titulo"] = Limpo(o.Titulo, 120), ["detalhe"] = Limpo(o.Detalhe), ["rotulo"] = Limpo(o.Rotulo, 60), ["primario"] = o.Primario, ["habilitado"] = o.Habilitado,
            }).ToArray()),
            ["progresso"] = en.Progresso is not { } p ? null : new JsonObject { ["pct"] = p.Pct, ["mbs"] = Math.Round(p.BytesPorSegundo / 1e6, 1), ["falta"] = p.Falta },
        },
        ["sessao"] = e.Sessao is not { } se ? null : new JsonObject
        {
            ["id"] = se.Id, ["tipo"] = se.Tipo, ["titulo"] = Limpo(se.Titulo, 160), ["dono"] = Limpo(se.Dono, 60), ["anfitriao"] = se.Anfitriao, ["linha"] = Limpo(se.Linha),
            ["pessoas"] = Pessoas(se.Pessoas),
            ["fila"] = new JsonObject
            {
                ["itens"] = new JsonArray(se.Fila.Itens.Select(i => (JsonNode)JsonValue.Create(Limpo(i, 160))!).ToArray()),
                ["atual"] = se.Fila.Atual, ["minha"] = se.Fila.Minha, ["dono"] = Limpo(se.Fila.Dono, 60), ["aberta"] = se.Fila.Aberta,
            },
            ["opcoes"] = se.Opcoes is not { } o2 ? null : new JsonObject { ["todos"] = o2.Todos, ["transmitir"] = o2.Transmitir, ["esperar"] = o2.Esperar, ["esperarVisivel"] = o2.EsperarVisivel },
            ["controles"] = se.Controles is not { } c ? null : new JsonObject { ["tocando"] = c.Tocando, ["podeControlar"] = c.PodeControlar, ["aguardando"] = c.Aguardando, ["tempo"] = c.Tempo },
            ["telaCheia"] = se.TelaCheia,
        },
    };

    static JsonArray Pessoas(IReadOnlyList<PessoaDoCinema> quem) => new(quem.Select(p => (JsonNode)new JsonObject
    {
        ["nome"] = Limpo(p.Nome, 60), ["papel"] = p.Papel, ["estado"] = p.Estado is null ? null : Limpo(p.Estado, 80), ["tom"] = p.Tom, ["foto"] = p.Foto,
    }).ToArray());

    // ------------------------------------------------------------------ o buraco do vídeo

    /// <summary>
    /// O retângulo que a página mediu (px CSS, relativo à área da casca) em pixels da janela: bordas de fora arredondadas para dentro da medida (não sobra fresta nem cobre o vizinho em mais de 1 px),
    /// preso à área da casca. Nulo se a medida não vale (zerada, fora da área ou menor que o mínimo).
    /// </summary>
    public static Rectangle? Converter(int x, int y, int largura, int altura, double fator, Size cliente)
    {
        if (fator <= 0 || largura <= 0 || altura <= 0 || cliente.Width <= 0 || cliente.Height <= 0) return null;
        int esquerda = Math.Clamp((int)Math.Floor(x * fator + 1e-6), 0, cliente.Width), topo = Math.Clamp((int)Math.Floor(y * fator + 1e-6), 0, cliente.Height);
        int direita = Math.Clamp((int)Math.Round((x + (double)largura) * fator, MidpointRounding.AwayFromZero), 0, cliente.Width);
        int base_ = Math.Clamp((int)Math.Round((y + (double)altura) * fator, MidpointRounding.AwayFromZero), 0, cliente.Height);
        return direita - esquerda >= LarguraMinima && base_ - topo >= AlturaMinima ? Rectangle.FromLTRB(esquerda, topo, direita, base_) : null;
    }

    /// <summary>
    /// Onde pôr o vídeo: tela cheia = a área toda; com medida válida, o buraco; sem medida, o último lugar bom por <see cref="EsperaDaArea"/> (nulo = escondido, se nunca houve) e depois a área toda.
    /// </summary>
    /// <param name="atual">A conversão da última medida recebida (nulo = a página não está dizendo onde é).</param>
    /// <param name="semAreaHa">Há quanto tempo está sem medida válida (só vale com <paramref name="atual"/> nulo).</param>
    public static Rectangle? Onde(bool telaCheia, Rectangle? atual, Rectangle? ultimaBoa, TimeSpan semAreaHa, Size cliente)
    {
        var tudo = new Rectangle(Point.Empty, cliente);
        if (telaCheia) return tudo;
        if (atual is { } a) return a;
        if (semAreaHa >= EsperaDaArea) return tudo;
        return ultimaBoa is { } u ? Rectangle.Intersect(u, tudo) : null;
    }

    // ------------------------------------------------------------------ teclas, nomes e imagens

    /// <summary>
    /// A tecla com o foco no vídeo vai ao motor? No arquivo, todas; na transmissão, só o Esc em tela cheia (o resto é da <see cref="Filme.StreamTela"/>). Quem vai ao motor é engolida: não alterna duas vezes.
    /// </summary>
    public static bool TeclaVaiAoMotor(bool transmissao, bool telaCheia, bool esc) => !transmissao || telaCheia && esc;

    /// <summary>O nome de quem transmite: o da sala (pelo id da conta), senão o do anúncio. Nunca o id.</summary>
    public static string NomeDoAnfitriao(string? daSala, string? doAnuncio) =>
        daSala is { Length: > 0 } ? daSala : doAnuncio is { Length: > 0 } ? doAnuncio : "o anfitrião";

    /// <summary>
    /// Desde quando o vídeo está sem medida, para a espera de <see cref="EsperaDaArea"/>. Conta de quando ele PASSA a precisar do buraco (a página só mede com a sessão à vista), ou de quando a medida
    /// que havia se perde (página recarregando).
    /// </summary>
    internal sealed class EsperaDoBuraco
    {
        DateTime _desde;
        bool _precisava;
        public void Perdeu(DateTime agora) => _desde = agora;
        /// <summary>Verdadeiro quando a contagem começou agora (ligue o temporizador).</summary>
        public bool Precisar(bool precisa, bool temMedida, DateTime agora)
        {
            bool comecou = precisa && !_precisava && !temMedida;
            if (comecou) _desde = agora;
            _precisava = precisa;
            return comecou;
        }
        public TimeSpan Ha(DateTime agora) => agora - _desde;
    }

    /// <summary>
    /// As imagens que a página pode pedir: as chaves do estado de agora e as do anterior (um pedido chega logo depois da troca de vista). Só guarda o que deu certo, com teto.
    /// </summary>
    internal sealed class ImagensDoCinema
    {
        const int Teto = 200;
        Dictionary<string, Func<string?>> _agora = new(StringComparer.Ordinal), _antes = new(StringComparer.Ordinal), _montando = new(StringComparer.Ordinal);
        readonly Dictionary<string, string> _prontas = new(StringComparer.Ordinal);

        public void Comecar() => _montando = new(StringComparer.Ordinal);
        public void Anunciar(string chave, Func<string?> fazer) => _montando[chave] = fazer;
        /// <summary>O mesmo estado montado de novo (o tique de 1 s) não empurra o anterior para fora.</summary>
        public void Terminar()
        {
            if (_montando.Count != _agora.Count || _montando.Keys.Any(k => !_agora.ContainsKey(k))) _antes = _agora;
            _agora = _montando;
        }

        public string? Obter(string chave)
        {
            if (_prontas.TryGetValue(chave, out var pronta)) return pronta;
            var nova = _agora.TryGetValue(chave, out var fazer) || _antes.TryGetValue(chave, out fazer) ? fazer() : null;
            if (nova != null)
            {
                if (_prontas.Count >= Teto) _prontas.Clear();
                _prontas[chave] = nova;
            }
            return nova;
        }
    }

    /// <summary>A identidade da sessão aberta que a página viu (<c>s1</c>, <c>s2</c>...): muda quando o objeto da sessão ou da transmissão muda.</summary>
    internal sealed class NumeradorDeSessao
    {
        object? _objeto; int _numero;
        public string? Id(object? sessao)
        {
            if (sessao == null) return null;
            if (!ReferenceEquals(sessao, _objeto)) { _objeto = sessao; _numero++; }
            return "s" + _numero;
        }
    }
}

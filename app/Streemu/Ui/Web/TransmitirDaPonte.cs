using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Streemu.Media;
using Streemu.Net;

namespace Streemu.Ui.Web;

/// <summary>Uma fonte como a página a vê: id de mentira (o identificador do Windows e o caminho do programa não saem), se é tela ou janela e o nome já limpo.</summary>
internal sealed record FonteDaPagina(string Id, bool Tela, string Nome);

internal sealed record PessoaDaTransmissao(string Id, string Nome, bool Marcado);

internal sealed record ConvidadosDaLive(IReadOnlyList<PessoaConvite> Pessoas, int NaSala, int Limite);

internal sealed record LiveDaTransmissao(string Jogo, string Qualidade, int Assistindo, IReadOnlyList<(string Id, string Nome, string? Foto)> Quem, bool PreviaAberta, bool Privada,
    FonteDaPagina? Fonte, int VersaoDaFonte, ConvidadosDaLive? Convidados, bool LinkDaLive = false);

/// <summary>Tudo o que o módulo <c>transmitir</c> mostra, já decidido pela janela. <see cref="TransmitirDaPonte.Montar"/> só vira JSON.</summary>
internal sealed record EstadoDaTransmissao(
    string Modo, bool Ocupado, string Progresso, string? Falha, bool Coluna,
    bool CarregandoFontes, IReadOnlyList<FonteDaPagina> Fontes, string? Selecionada, int Geracao,
    int Altura, int Fps, int Som, bool? Privada, IReadOnlyList<PessoaDaTransmissao> Amigos,
    IReadOnlyList<(string Id, string Rotulo, string Nota, bool Ligado)> Avancados,
    LiveDaTransmissao? Live, int? SugestaoTipico, int PedidoDeConvidados, bool SoAviso = false);

/// <summary>
/// A escolha que a pessoa faz na tela Transmitir da web: a mesma coisa que o <c>GoLiveView</c> guarda nos controles. Sobrevive a voltar às lives e a uma falha;
/// uma live que começou descarta o rascunho (a próxima nasce pública).
/// </summary>
internal sealed class RascunhoDaTransmissao
{
    public bool Trocando { get; init; }
    public int Altura { get; set; }
    public int Fps { get; set; }
    public int Som { get; set; }
    public bool Privada { get; set; }
    public HashSet<string> Marcados { get; } = new(StringComparer.Ordinal);
    public string? Selecionada { get; set; }
    public string? Falha { get; set; }
    /// <summary>A fonte inicial já foi escolhida (na primeira lista); depois disso, quem fecha a fonte escolhida fica sem seleção.</summary>
    public bool FonteEscolhida { get; set; }
    /// <summary>A fonte foi escolhida pela pessoa: o app não troca mais a escolha sozinho.</summary>
    public bool FonteDaPessoa { get; set; }
    /// <summary>A fonte escolhida na tela de reserva do WinForms, a marcar na próxima listagem.</summary>
    public CaptureSource? FonteDesejada { get; set; }
    /// <summary>Lá a pessoa clicou num cartão (senão foi a escolha automática de lá, que pode se refazer).</summary>
    public bool DesejadaPelaPessoa { get; set; }
    /// <summary>A <see cref="Falha"/> é o aviso de que a escolha automática mudou: deixa de valer quando a escolha muda outra vez.</summary>
    public bool AvisoDaFonte { get; set; }
    public void EsquecerAvisoDaFonte() { if (AvisoDaFonte) Falha = null; AvisoDaFonte = false; }
    /// <summary>A janela que o app tinha marcado fechou e só sobrou uma tela: a primeira janela que servir em um minuto toma o lugar (o jogo que fecha a abertura e abre a janela de verdade).</summary>
    public DateTime? EsperandoJanelaAte { get; set; }
    /// <summary>A live caiu no meio da troca deste rascunho: a frase vale para o rascunho novo.</summary>
    public bool CaiuNaTroca { get; set; }

    /// <summary>Os valores iniciais da tela WinForms: o FPS cai no da lista mais próximo para baixo e o som fora da faixa vira "só o app".</summary>
    public static RascunhoDaTransmissao Novo(bool trocando, int altura, int fps, int som) => new()
    {
        Trocando = trocando, Altura = altura, Fps = Preset.Pick(altura, fps).Fps, Som = som is >= 0 and <= 2 ? som : 0,
    };

    public static int MaximoDeConvidados => SalaPrivada.Limite - 1;
    public static string FraseDoLimite => $"A sala é de {SalaPrivada.Limite} pessoas contando você: no máximo {MaximoDeConvidados} convidados.";

    /// <summary>Marca ou desmarca um convidado; devolve a frase se passaria do limite (e não marca).</summary>
    public string? Marcar(string id, bool marcado)
    {
        if (!marcado) { Marcados.Remove(id); return null; }
        if (Marcados.Contains(id)) return null;
        if (Marcados.Count >= MaximoDeConvidados) return FraseDoLimite;
        Marcados.Add(id);
        return null;
    }
}

/// <summary>
/// As fontes abertas com um id estável para a página (<c>f1</c>, <c>f2</c>...). Quem continua aberta guarda o mesmo id;
/// o identificador do Windows não sai daqui.
/// </summary>
internal sealed class FontesDaTransmissao
{
    sealed record Item(string Id, CaptureSource Fonte, string Nome);

    List<Item> _itens = [];
    int _serie;

    public IReadOnlyList<CaptureSource> Fontes => _itens.Select(i => i.Fonte).ToList();
    public IReadOnlyList<FonteDaPagina> ParaAPagina => _itens.Select(i => new FonteDaPagina(i.Id, !i.Fonte.IsWindow, i.Nome)).ToList();
    public CaptureSource? Fonte(string id) => _itens.FirstOrDefault(i => i.Id == id)?.Fonte;
    public string? IdDe(CaptureSource? fonte) => fonte == null ? null : _itens.FirstOrDefault(i => i.Fonte.Handle == fonte.Handle && i.Fonte.IsWindow == fonte.IsWindow)?.Id;

    public void Limpar() => _itens = [];

    bool _refazerOrdem;
    /// <summary>A pessoa acabou de entrar na tela: a próxima lista vem na ordem normal (tela cheia primeiro), sem perder os ids nem a escolha.</summary>
    public void RefazerOrdem() => _refazerOrdem = true;

    /// <summary>
    /// Aplica a lista nova (telas primeiro). Verdadeiro se entrou, saiu ou mudou de nome alguma fonte. A janela que já estava fica na posição dela e a nova vai para o fim: a lista vem por título
    /// e se refaz a cada 1,5 s, então uma aba que muda de título trocava os cartões de lugar entre a mira e o clique, e a pessoa escolhia a janela errada (teste entre PCs de 2026-12-25).
    /// </summary>
    public bool Sincronizar(IReadOnlyList<(CaptureSource Fonte, string Nome)> novas, Func<CaptureSource, bool>? minimizada = null)
    {
        minimizada ??= f => f.IsMinimized;
        var antes = _itens;
        bool refazer = _refazerOrdem;
        _refazerOrdem = false;
        int Lugar(CaptureSource f) => refazer ? 0 : antes.FindIndex(a => a.Fonte.Handle == f.Handle && a.Fonte.IsWindow == f.IsWindow) is >= 0 and var i ? i : int.MaxValue;
        var depois = novas.OrderBy(n => n.Fonte.IsWindow ? 1 : 0).ThenBy(n => Lugar(n.Fonte)).Select(n =>
        {
            var velha = antes.FirstOrDefault(a => a.Fonte.Handle == n.Fonte.Handle && a.Fonte.IsWindow == n.Fonte.IsWindow);
            return new Item(velha?.Id ?? "f" + ++_serie, velha is { Fonte.IsFullScreen: true } && minimizada(n.Fonte) ? velha.Fonte : n.Fonte /* a de agora (o jogo que abriu em janela pode já estar em tela cheia); minimizado ele perde o tamanho, e vale o de antes */, TransmitirDaPonte.LimparTexto(n.Nome));
        }).ToList();
        _itens = depois;
        return !antes.Select(i => (i.Id, i.Nome)).SequenceEqual(depois.Select(i => (i.Id, i.Nome)));
    }
}

/// <summary>Os textos e o JSON do módulo <c>transmitir</c>, sem janela nem captura, para os testes conferirem.</summary>
internal static partial class TransmitirDaPonte
{
    public const string Modulo = "transmitir";
    public const string ModoPreparar = "preparar", ModoTrocar = "trocar", ModoMinhaLive = "minhaLive";
    public const string OpcaoOfertaNoJogo = "ofertaNoJogo", OpcaoFpsSegueCaptura = "fpsSegueCaptura";
    public const int MaximoDoNome = 120, MaximoDaFrase = 400;

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+")] private static partial Regex Email();
    // tudo até a última barra: sobra só o nome do arquivo (ou da pasta)
    [GeneratedRegex(@"(?:[A-Za-z]:\\|\\\\)(?:[^\\/:*?""<>|\r\n]+\\)*")] private static partial Regex PastaDoWindows();
    [GeneratedRegex(@"(?<![\d.])(?:\d{1,3}\.){3}\d{1,3}(?![\d.])")] private static partial Regex Ipv4();

    /// <summary>
    /// Título de janela e mensagem de erro podem trazer e-mail ("Caixa de entrada - alguem@..."), caminho de arquivo ou IP: nada disso vai à página.
    /// O e-mail vira "•••@domínio", do caminho fica só o nome e o IP vira "•••".
    /// </summary>
    public static string LimparTexto(string? texto, int maximo = MaximoDoNome)
    {
        if (string.IsNullOrEmpty(texto)) return "";
        var limpo = new string(texto.Select(c => char.IsControl(c) ? ' ' : c).ToArray());
        limpo = Email().Replace(limpo, m => "•••" + m.Value[m.Value.IndexOf('@')..]);
        limpo = PastaDoWindows().Replace(limpo, "");
        limpo = Ipv4().Replace(limpo, "•••");
        limpo = limpo.Trim();
        if (limpo.Length <= maximo) return limpo;
        int corte = char.IsHighSurrogate(limpo[maximo - 2]) ? maximo - 2 : maximo - 1;
        return limpo[..corte] + "…";
    }

    static readonly (int Valor, string Rotulo)[] Sons = [(1, "PC sem Discord"), (0, "Só o app escolhido"), (2, "Sem som")];

    public static string TituloDaTela(string modo) => modo switch { ModoMinhaLive => "Sua transmissão", ModoTrocar => "Trocar o que transmitir", _ => "Transmitir" };

    public static string RotuloDoBotao(string modo, bool ocupado, bool falhou) =>
        ocupado ? "Preparando…" : falhou ? "Tentar novamente" : modo == ModoTrocar ? "Aplicar alteração" : "Começar a transmitir";

    public static JsonObject Montar(EstadoDaTransmissao e)
    {
        var estado = new JsonObject
        {
            ["modo"] = e.Modo,
            ["titulo"] = TituloDaTela(e.Modo),
            ["coluna"] = e.Coluna,
            ["ocupado"] = e.Ocupado,
            ["progresso"] = e.Ocupado ? LimparTexto(e.Progresso, MaximoDaFrase) : "",
            ["falha"] = e.Falha == null ? null : LimparTexto(e.Falha, MaximoDaFrase),
            ["botao"] = RotuloDoBotao(e.Modo, e.Ocupado, e.Falha != null && !e.SoAviso),
            ["pedidoDeConvidados"] = e.PedidoDeConvidados,
            ["sugestao"] = e.SugestaoTipico is not { } quadros ? null : new JsonObject
            {
                ["titulo"] = SugestaoDe30Fps.TituloDaOferta,
                ["texto"] = SugestaoDe30Fps.TextoDaOferta(quadros),
                ["aceitar"] = SugestaoDe30Fps.BotaoAceitar,
                ["recusar"] = SugestaoDe30Fps.BotaoRecusar,
            },
            ["live"] = e.Live == null ? null : Live(e.Live),
        };
        if (e.Modo == ModoMinhaLive) return estado;

        bool escolhida = e.Selecionada != null && e.Fontes.Any(f => f.Id == e.Selecionada);
        estado["podeComecar"] = !e.Ocupado && escolhida;
        estado["fontes"] = new JsonObject
        {
            ["carregando"] = e.CarregandoFontes,
            ["geracao"] = e.Geracao,
            ["vazio"] = RegrasDaFonte.SemFontes,
            ["selecionada"] = escolhida ? e.Selecionada : null,
            ["itens"] = new JsonArray(e.Fontes.Select(f => (JsonNode?)Fonte(f)).ToArray()),
        };
        estado["opcoes"] = new JsonObject
        {
            ["altura"] = Preset.PickerHeights.Contains(e.Altura) ? e.Altura : Preset.PickerHeights[0],
            ["alturas"] = new JsonArray(Preset.PickerHeights.Select(h => (JsonNode?)new JsonObject { ["valor"] = h, ["rotulo"] = h == 0 ? "Original" : h + "p" }).ToArray()),
            ["fps"] = e.Fps,
            ["quadros"] = new JsonArray(Preset.PickerFps.Select(f => (JsonNode?)new JsonObject { ["valor"] = f, ["beta"] = Preset.IsBeta(f) }).ToArray()),
            ["som"] = e.Som,
            ["sons"] = new JsonArray(Sons.Select(s => (JsonNode?)new JsonObject { ["valor"] = s.Valor, ["rotulo"] = s.Rotulo }).ToArray()),
        };
        estado["privacidade"] = e.Privada is not { } privada ? null : new JsonObject
        {
            ["privada"] = privada,
            ["maximo"] = RascunhoDaTransmissao.MaximoDeConvidados,
            ["frase"] = RascunhoDaTransmissao.FraseDoLimite,
            ["vazio"] = "Nenhum amigo online agora. Dá para convidar depois, com a live no ar.",
            ["amigos"] = new JsonArray(e.Amigos.OrderBy(a => a.Nome, StringComparer.CurrentCultureIgnoreCase)
                .Select(a => (JsonNode?)new JsonObject { ["id"] = a.Id, ["nome"] = a.Nome, ["marcado"] = a.Marcado }).ToArray()),
        };
        estado["avancados"] = new JsonArray(e.Avancados.Select(a => (JsonNode?)new JsonObject { ["id"] = a.Id, ["rotulo"] = a.Rotulo, ["nota"] = a.Nota, ["ligado"] = a.Ligado }).ToArray());
        return estado;
    }

    static JsonObject Fonte(FonteDaPagina f) => new() { ["id"] = f.Id, ["tipo"] = f.Tela ? "tela" : "janela", ["nome"] = f.Nome };

    static JsonObject Live(LiveDaTransmissao l) => new()
    {
        ["jogo"] = LimparTexto(l.Jogo),
        ["qualidade"] = l.Qualidade,
        ["assistindo"] = l.Assistindo,
        ["resumo"] = l.Assistindo switch { 0 => "Esperando amigos", 1 => "1 pessoa assistindo", var n => $"{n} pessoas assistindo" },
        ["previaAberta"] = l.PreviaAberta,
        ["previa"] = l.PreviaAberta ? "Fechar sua prévia" : "Ver sua prévia",
        ["privada"] = l.Privada,
        ["linkDaLive"] = l.LinkDaLive,
        ["quem"] = new JsonArray(l.Quem.Select(q => (JsonNode?)new JsonObject { ["id"] = q.Id, ["nome"] = q.Nome, ["foto"] = q.Foto }).ToArray()),
        ["fonte"] = l.Fonte == null ? null : Fonte(l.Fonte),
        ["versao"] = l.VersaoDaFonte,
        ["convidados"] = l.Convidados == null ? null : new JsonObject
        {
            // os convidados primeiro, depois por nome, como a janela Convidados
            ["pessoas"] = new JsonArray(l.Convidados.Pessoas.OrderByDescending(p => p.Convidada).ThenBy(p => p.Apelido, StringComparer.CurrentCultureIgnoreCase)
                .Select(p => (JsonNode?)new JsonObject { ["id"] = p.Id, ["nome"] = p.Apelido, ["convidada"] = p.Convidada }).ToArray()),
            ["resumo"] = $"{l.Convidados.NaSala} de {l.Convidados.Limite} na sala (contando você).",
            ["vazio"] = "Ninguém online agora.",
        },
    };
}

using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Streemu.Arquivos;

namespace Streemu.Ui.Web;

/// <summary>Um amigo online na tela Arquivos. <paramref name="CorDoNome"/> e <paramref name="Insignia"/>: o visual público (spec 042).</summary>
internal sealed record AmigoDaPonte(string Id, string Apelido, string? CorDoNome, string? Insignia);

/// <summary>
/// De onde a tela Arquivos da casca lê e para onde manda (a <c>MainForm</c> implementa; os testes usam uma de mentira). Os caminhos de arquivo só existem deste lado: a página recebe ids.
/// Tudo na thread da tela.
/// </summary>
internal interface IFonteDeArquivos
{
    bool Ligado { get; }
    DateTime Agora { get; }
    /// <summary>Só quem está online, na ordem da tela.</summary>
    IReadOnlyList<AmigoDaPonte> Amigos { get; }
    /// <summary>A foto do amigo como data URL; nulo = a letra.</summary>
    string? Foto(string id);
    string? ArteDaInsignia(string id);
    IReadOnlyList<PedidoEmCurso> Pedidos { get; }
    IReadOnlyList<ItemHistorico> Historico { get; }
    string PastaRecebidos { get; }
    Task<string?> OferecerAsync(string amigoId, IReadOnlyList<string> caminhos);
    /// <summary>Aceitar, recusar, cancelar, mandar de novo e a resposta do relay; devolve o motivo se não deu.</summary>
    Task<string?> FazerNoPedidoAsync(string pedido, string codigo);
    Task<string?> PedirDeNovoAsync(ItemHistorico item);
    /// <summary>A janela do Windows; vazio = cancelou.</summary>
    Task<IReadOnlyList<string>> EscolherArquivosAsync();
    /// <summary>Os arquivos que a página acabou de soltar (a casca guarda os caminhos).</summary>
    IReadOnlyList<string> PegarSoltos();
    Task TrocarPastaAsync();
    void LimparHistorico();
    /// <summary>Abre o arquivo ou o mostra na pasta, sem perguntar; devolve o motivo se o Windows não abriu.</summary>
    string? Abrir(string caminho, bool naPasta);
    Task<string?> PerguntarAsync(DialogoWeb dialogo);
    void Avisar(string texto);
    /// <summary>O estado mudou: avisa a página.</summary>
    void Mudou();
}

/// <summary>
/// Os módulos da tela Arquivos (spec 048, fatia E): <c>arquivos</c> (envio e andamento), <c>arquivosamigos</c> (quem pode receber), <c>arquivoshistorico</c> e <c>pedidosarquivo</c>
/// (global: os pedidos esperando por mim, também na Início). Separados para o progresso, que muda várias vezes por segundo, não reenviar fotos nem histórico.
/// As regras são as mesmas da tela WinForms (<see cref="EscolhaDeArquivos"/>, <see cref="TextoDoPedido"/>); aqui só se monta o JSON e se confere o que veio da página.
/// </summary>
internal sealed partial class ArquivosDaPonte(IFonteDeArquivos fonte)
{
    public const string Nome = "arquivos", NomeDosAmigos = "arquivosamigos", NomeDoHistorico = "arquivoshistorico", NomeDosPedidos = "pedidosarquivo";
    /// <summary>Ações que abrem a janela do Windows: o prazo não pode correr enquanto a pessoa escolhe (o das perguntas da página a ponte já pausa).</summary>
    static readonly TimeSpan PrazoDaJanela = TimeSpan.FromMinutes(30);
    const string FraseDeArquivoNoPc = "Não consegui ler ou gravar o arquivo neste PC. Confira o arquivo, a pasta de recebidos e o espaço em disco.";

    const string FraseDeNaoAbriu = "O Windows não abriu o arquivo. Use Mostrar na pasta e escolha o programa.";
    const string FraseDePastaNaoAbriu = "O Windows não abriu a pasta. Abra a pasta de recebidos pelo Explorador de Arquivos.";

    /// <summary>O que o Windows disse ao não abrir; nulo quando foi a pessoa que cancelou a janela dele (1223), que não é falha.</summary>
    internal static string? FalhaAoAbrir(System.ComponentModel.Win32Exception e) => e.NativeErrorCode == 1223 ? null : $"O Windows não abriu o arquivo ({e.Message}).";

    /// <summary>Muda quando o que a lista do histórico mostra muda (itens, resultado, caminho e o dia, por causa do "hoje" e "ontem"). Barata: não monta linha nenhuma.</summary>
    internal static int AssinaturaDoHistorico(IReadOnlyList<ItemHistorico> itens, DateTime agora)
    {
        var h = new HashCode();
        h.Add(agora.Date);
        h.Add(itens.Count);
        foreach (var i in itens) h.Add(i);
        return h.ToHashCode();
    }

    readonly EscolhaDeArquivos _escolha = new();
    string? _amigo, _aviso;
    bool _janelaAberta, _enviando;

    /// <summary>O menu da foto do amigo abre a tela já com ele escolhido.</summary>
    public void EscolherAmigo(string id)
    {
        _amigo = id;
        fonte.Mudou();
    }

    // ------------------------------------------------------------------ módulos

    public ModuloDaPonte Modulo() => new ModuloDaPonte(Nome, Estado)
        .Acao("amigo", d =>
        {
            ExigirLigado();
            string id = d.Texto("id", 64);
            if (!Online(id)) throw new RecusaDaPonte("amigo_fora", "Esse amigo não está na sala agora. Escolha outro.");
            _amigo = id;
            fonte.Mudou();
            return null;
        })
        .AcaoAsync("escolher", async (_, _) =>
        {
            ExigirLigado();
            var caminhos = await ComJanela(fonte.EscolherArquivosAsync);
            if (caminhos.Count > 0) await AcrescentarAsync(caminhos);
            return null;
        }, PrazoDaJanela)
        .AcaoAsync("soltar", async (_, _) =>
        {
            var caminhos = fonte.PegarSoltos(); // antes de qualquer espera e de recusar: os objetos são da mensagem que acabou de chegar e não podem sobrar
            ExigirLigado();
            if (caminhos.Count == 0) throw new RecusaDaPonte("nada_solto", "Não recebi os arquivos soltos. Use o botão Escolher arquivos.");
            await AcrescentarAsync(caminhos);
            return null;
        })
        .Acao("tirar", d =>
        {
            ExigirLigado();
            if (!_escolha.Tirar(d.Texto("id", 16))) throw new RecusaDaPonte("nao_existe", "Esse arquivo já saiu da lista.");
            _aviso = null;
            fonte.Mudou();
            return null;
        })
        .AcaoAsync("enviar", async (_, _) => { await EnviarAsync(); return null; })
        .AcaoAsync("pedido", async (d, _) => { await NoPedidoAsync(d); return null; })
        .AcaoAsync("trocarPasta", async (_, _) => { await TrocarPastaAsync(); return null; }, PrazoDaJanela);

    public ModuloDaPonte ModuloDosAmigos() => new(NomeDosAmigos, () => new JsonObject
    {
        ["amigos"] = new JsonArray(fonte.Amigos.Select(a => (JsonNode?)new JsonObject
        {
            ["id"] = a.Id,
            ["apelido"] = Seguro(a.Apelido, "Amigo"),
            ["letra"] = Seguro(TextoDoPedido.Letra(a.Apelido), "?"),
            ["foto"] = fonte.Foto(a.Id),
            ["corDoNome"] = a.CorDoNome,
            ["insignia"] = a.Insignia is { } i ? fonte.ArteDaInsignia(i) : null,
        }).ToArray()),
    });

    public ModuloDaPonte ModuloDoHistorico() => new ModuloDaPonte(NomeDoHistorico, EstadoDoHistorico)
        .AcaoAsync("acao", async (d, _) => { await NoHistoricoAsync(d); return null; })
        .AcaoAsync("limpar", async (_, _) =>
        {
            ExigirLigado();
            if (fonte.Historico.Count == 0) throw new RecusaDaPonte("nada_a_limpar", "O histórico já está vazio.");
            var botao = await fonte.PerguntarAsync(new DialogoWeb("Limpar histórico", "Limpar o histórico de arquivos? Os arquivos recebidos continuam na pasta.",
                [new("cancelar", "Cancelar"), new("limpar", "Limpar", TipoDeBotao.Perigo)], "limpar"));
            if (botao != "limpar") return null;
            fonte.LimparHistorico();
            fonte.Mudou();
            return null;
        });

    public ModuloDaPonte ModuloDosPedidos() => new ModuloDaPonte(NomeDosPedidos, EstadoDosPedidos, global: true)
        .AcaoAsync("pedido", async (d, _) => { await NoPedidoAsync(d); return null; })
        .AcaoAsync("trocarPasta", async (_, _) => { await TrocarPastaAsync(); return null; }, PrazoDaJanela);

    // ------------------------------------------------------------------ estados

    JsonObject Estado()
    {
        if (!fonte.Ligado) return new JsonObject { ["ligado"] = false };
        var agora = fonte.Agora;
        string? amigo = _amigo != null && Online(_amigo) ? _amigo : null;
        return new JsonObject
        {
            ["ligado"] = true,
            ["amigo"] = amigo,
            ["escolhidos"] = new JsonArray(_escolha.Itens.Select(i => (JsonNode?)new JsonObject
            {
                ["id"] = i.Id,
                ["nome"] = NomeSeguroDe(i.Nome),
                ["tamanho"] = EscolhaDeArquivos.TextoDoTamanho(i.Tamanho),
                ["tipo"] = TipoDe(i.Nome),
            }).ToArray()),
            ["maximo"] = EscolhaDeArquivos.MaxArquivos,
            ["rodape"] = _escolha.Rodape(amigo == null),
            ["podeEnviar"] = amigo != null && _escolha.Itens.Count > 0 && !_enviando,
            ["aviso"] = _aviso,
            ["andamento"] = new JsonArray(fonte.Pedidos.OrderBy(p => p.Criado).Select(p =>
            {
                var o = Linha(TextoDoPedido.Linha(p, agora), $"Arquivos de {Seguro(p.Apelido, "amigo")}");
                o["pedido"] = p.Pedido;
                return (JsonNode?)o;
            }).ToArray()),
            ["pasta"] = NomeDaPasta(fonte.PastaRecebidos),
        };
    }

    JsonObject EstadoDoHistorico()
    {
        if (!fonte.Ligado) return new JsonObject { ["recebidos"] = new JsonArray(), ["enviados"] = new JsonArray() };
        var agora = fonte.Agora;
        var itens = fonte.Historico;
        JsonArray Lista(Sentido sentido) => new(itens.Where(i => i.Sentido == sentido).Select(i =>
        {
            var o = Linha(TextoDoPedido.LinhaDoHistorico(i, agora), NomeSeguroDe(i.Nome));
            o["id"] = IdDe(i);
            return (JsonNode?)o;
        }).ToArray());
        return new JsonObject { ["recebidos"] = Lista(Sentido.Recebido), ["enviados"] = Lista(Sentido.Enviado) };
    }

    JsonObject EstadoDosPedidos()
    {
        var lista = new JsonArray();
        if (!fonte.Ligado) return new JsonObject { ["pedidos"] = lista };
        var agora = fonte.Agora;
        var pedidos = fonte.Pedidos;
        if (pedidos.Count == 0) return new JsonObject { ["pedidos"] = lista };
        string pasta = NomeDaPasta(fonte.PastaRecebidos);
        foreach (var p in pedidos.OrderBy(p => p.Criado))
        {
            if (TextoDoPedido.Card(p, pasta, agora) is not { } c) continue;
            lista.Add(new JsonObject
            {
                ["pedido"] = c.Pedido,
                ["letra"] = Seguro(c.Letra, "?"),
                ["alerta"] = c.Alerta,
                ["titulo"] = Seguro(c.Titulo, "Um amigo quer te mandar arquivos"),
                ["apoio"] = Seguro(c.Apoio, ""),
                ["arquivos"] = new JsonArray(c.Arquivos.Select(a => (JsonNode?)new JsonObject { ["nome"] = NomeSeguroDe(a.Nome), ["tamanho"] = a.Tamanho }).ToArray()),
                ["pasta"] = c.Pasta,
                ["acoes"] = Acoes(c.Acoes),
            });
        }
        return new JsonObject { ["pedidos"] = lista };
    }

    static JsonObject Linha(DadosDaLinha l, string tituloDeReserva) => new()
    {
        ["letra"] = Seguro(l.Letra ?? "?", "?"),
        ["titulo"] = Seguro(l.Titulo, tituloDeReserva),
        ["apoio"] = Seguro(l.Subtitulo, FraseDeArquivoNoPc), // o motivo de uma falha pode trazer caminho: nunca fica em branco
        ["selo"] = l.Selo,
        ["tom"] = l.Tom == TomDoSelo.Nenhum ? null : l.Tom.ToString().ToLowerInvariant(),
        ["pct"] = l.Pct,
        ["acoes"] = Acoes(l.Acoes),
    };

    static JsonArray Acoes(IReadOnlyList<AcaoDaLinha> acoes) =>
        new(acoes.Select(a => (JsonNode?)new JsonObject { ["texto"] = a.Texto, ["principal"] = a.Principal, ["codigo"] = a.Codigo }).ToArray());

    // ------------------------------------------------------------------ ações

    async Task AcrescentarAsync(IReadOnlyList<string> caminhos)
    {
        var achados = await Task.Run(() => EscolhaDeArquivos.Olhar(caminhos)); // disco fora da thread da tela
        _aviso = _escolha.Adicionar(achados).Aviso;
        fonte.Mudou();
    }

    async Task EnviarAsync()
    {
        ExigirLigado();
        if (_enviando) throw new RecusaDaPonte("ocupado", "Já estou enviando o pedido.");
        string? amigo = _amigo != null && Online(_amigo) ? _amigo : null;
        if (EscolhaDeArquivos.MotivoDeNaoEnviar(amigo == null, _escolha.Itens.Count == 0) is { } falta) throw new RecusaDaPonte("falta", falta + ".");
        var enviados = _escolha.Itens.ToList();
        _enviando = true;
        fonte.Mudou();
        try
        {
            string? erro = await fonte.OferecerAsync(amigo!, enviados.Select(i => i.Caminho).ToList());
            if (erro != null) throw Recusa(erro);
            foreach (var i in enviados) _escolha.Tirar(i.Id); // o que entrou na lista enquanto enviava continua
            _aviso = null;
        }
        finally
        {
            _enviando = false;
            fonte.Mudou();
        }
    }

    async Task NoPedidoAsync(LeitorDeDados d)
    {
        ExigirLigado();
        string pedido = d.Texto("pedido", 32);
        string codigo = d.UmDe("codigo", TextoDoPedido.Aceitar, TextoDoPedido.Recusar, TextoDoPedido.Cancelar, TextoDoPedido.Mandar,
            TextoDoPedido.RelaySim, TextoDoPedido.RelayNao, TextoDoPedido.Abrir, TextoDoPedido.Pasta);
        var p = fonte.Pedidos.FirstOrDefault(x => x.Pedido == pedido);
        // só o que a linha ou o card do pedido oferece agora: a tela pode estar um passo atrás
        if (p == null || !Oferece(p, codigo)) throw new RecusaDaPonte("mudou_o_pedido", "Esse pedido mudou. Olhe a lista de novo.");
        if (codigo is TextoDoPedido.Abrir or TextoDoPedido.Pasta)
        {
            if (p.Caminhos.Values.FirstOrDefault() is { } caminho) await AbrirAsync(caminho, codigo == TextoDoPedido.Pasta);
            return;
        }
        if (await fonte.FazerNoPedidoAsync(pedido, codigo) is { } erro) throw Recusa(erro);
        fonte.Mudou();
    }

    bool Oferece(PedidoEmCurso p, string codigo) =>
        TextoDoPedido.Linha(p, fonte.Agora).Acoes.Concat(TextoDoPedido.Card(p, "", fonte.Agora)?.Acoes ?? []).Any(a => a.Codigo == codigo);

    async Task NoHistoricoAsync(LeitorDeDados d)
    {
        ExigirLigado();
        string id = d.Texto("id", 32);
        string codigo = d.UmDe("codigo", TextoDoPedido.Abrir, TextoDoPedido.Pasta, TextoDoPedido.DeNovo);
        var item = fonte.Historico.FirstOrDefault(i => IdDe(i) == id);
        if (item == null || !TextoDoPedido.LinhaDoHistorico(item, fonte.Agora).Acoes.Any(a => a.Codigo == codigo))
            throw new RecusaDaPonte("mudou_o_historico", "Essa linha do histórico mudou. Olhe a lista de novo.");
        if (codigo == TextoDoPedido.DeNovo)
        {
            if (await fonte.PedirDeNovoAsync(item) is { } erro) throw Recusa(erro);
            fonte.Avisar(Seguro(TextoDoPedido.AvisoDePedidoDeNovo(item.Apelido), "Pedido de novo. Quando chegar, chega sozinho."));
            fonte.Mudou();
            return;
        }
        if (item.Caminho is { } caminho) await AbrirAsync(caminho, codigo == TextoDoPedido.Pasta);
    }

    /// <summary>Abrir um programa ou script recebido pergunta antes, com as três saídas de sempre; o botão padrão nunca é abrir.</summary>
    async Task AbrirAsync(string caminho, bool naPasta)
    {
        if (!await Task.Run(() => File.Exists(caminho))) throw Sumiu();
        if (!naPasta && TipoArriscado.Eh(caminho))
        {
            string nome = Seguro(NomeSeguro.ParaMostrar(Path.GetFileName(caminho)), "Este arquivo");
            var botao = await fonte.PerguntarAsync(new DialogoWeb("Abrir programa recebido?",
                $"\"{nome}\" é um programa ou script recebido de um amigo. Abra só se você pediu esse arquivo e confia nele.",
                // "cancelar" antes de "abrir": a reserva do Windows liga o "Não" ao primeiro que não é o principal
                [new("cancelar", "Cancelar"), new("abrir", "Abrir mesmo assim", TipoDeBotao.Perigo), new("pasta", "Mostrar na pasta", TipoDeBotao.Primario)], "pasta"));
            if (botao is not ("abrir" or "pasta")) return;
            naPasta = botao == "pasta";
            if (!await Task.Run(() => File.Exists(caminho))) throw Sumiu(); // a pessoa pode ter demorado
        }
        // a mensagem do Windows traz o caminho: vai sempre a frase da casa (cancelar no Windows chega como nulo)
        if (fonte.Abrir(caminho, naPasta) != null) throw new RecusaDaPonte("nao_abriu", naPasta ? FraseDePastaNaoAbriu : FraseDeNaoAbriu);
    }

    static RecusaDaPonte Sumiu() => new("sumiu", "Esse arquivo saiu da pasta ou foi apagado.");

    async Task TrocarPastaAsync()
    {
        ExigirLigado();
        await ComJanela(async () => { await fonte.TrocarPastaAsync(); return true; });
        fonte.Mudou();
    }

    /// <summary>Uma janela do Windows por vez: dois cliques não abrem duas.</summary>
    async Task<T> ComJanela<T>(Func<Task<T>> abrir)
    {
        if (_janelaAberta) throw new RecusaDaPonte("ocupado", "A janela de escolher já está aberta.");
        _janelaAberta = true;
        try { return await abrir(); }
        finally { _janelaAberta = false; }
    }

    // ------------------------------------------------------------------ apoio

    void ExigirLigado()
    {
        if (!fonte.Ligado) throw new RecusaDaPonte("desligado", "O envio de arquivo ainda não está liberado.");
    }

    bool Online(string id) => fonte.Amigos.Any(a => a.Id == id);

    static RecusaDaPonte Recusa(string erro) => new("nao_deu", Seguro(erro, FraseDeArquivoNoPc));

    /// <summary>O id que a página usa para uma linha do histórico (o caminho e a identidade do arquivo não saem daqui).</summary>
    internal static string IdDe(ItemHistorico i) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{i.Sentido}|{i.Pedido}|{i.Identidade}")), 0, 8).ToLowerInvariant();

    [GeneratedRegex(@"[A-Za-z]:\\|\\\\")] private static partial Regex Caminho();

    /// <summary>Texto que vai à página: com cara de caminho (mensagem de erro do Windows), sai a reserva. IP e chave quem tira é a ponte, só do campo.</summary>
    internal static string Seguro(string texto, string reserva) => Caminho().IsMatch(texto) ? reserva : texto;

    static string NomeSeguroDe(string nome) => Seguro(NomeSeguro.ParaMostrar(nome), "arquivo" + Path.GetExtension(NomeSeguro.ParaMostrar(nome)));

    static string TipoDe(string nome) => TipoArriscado.Eh(nome) ? "programa" : "arquivo";

    /// <summary>Só o nome da pasta (o caminho tem o nome do usuário do Windows). Ex.: <c>Streemu</c>, <c>D:</c>.</summary>
    internal static string NomeDaPasta(string pasta)
    {
        string limpa = pasta.TrimEnd('\\', '/');
        string nome = Path.GetFileName(limpa);
        if (string.Equals(limpa, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), StringComparison.OrdinalIgnoreCase)) return "Sua pasta pessoal";
        return Seguro(nome.Length > 0 ? nome : limpa, "Pasta escolhida");
    }
}

/// <summary>
/// Os caminhos dos arquivos soltos na página, entre a mensagem que os traz e a ação <c>arquivos.soltar</c> que os consome. Só o app os vê.
/// Toda mensagem com objetos substitui a lista (mesmo por vazio) e uma recusa na hora os descarta: arquivo de um arrasto antigo nunca entra depois.
/// </summary>
internal sealed class ArquivosSoltos
{
    IReadOnlyList<string> _caminhos = [];

    public void Chegaram(IReadOnlyList<string> caminhos, bool deOrigemAceita) => _caminhos = deOrigemAceita ? caminhos : [];

    /// <summary>Depois de a ponte tratar uma mensagem comum: se era o <c>soltar</c> e a resposta saiu na hora, ele foi recusado sem rodar.</summary>
    public void Respondida(string json, string? resposta)
    {
        if (resposta != null && json.Contains("\"arquivos.soltar\"", StringComparison.Ordinal)) _caminhos = [];
    }

    public IReadOnlyList<string> Pegar()
    {
        var caminhos = _caminhos;
        _caminhos = [];
        return caminhos;
    }
}

using System.Text.Json.Nodes;
using Streemu.Net;
using Streemu.Ui.Insignias;
using Streemu.Util;

namespace Streemu.Ui.Web;

/// <summary>O que o Perfil lê e grava na conta; no app é a <see cref="Conta"/> (<see cref="PerfilDaCasca.DaConta"/>), nos testes uma conta de mentira.</summary>
internal interface IContaDoPerfil
{
    bool TemConta { get; }
    string? ContaId { get; }
    Task<ResultadoVisual> ObterVisualAsync();
    Task<ResultadoVisual> EscolherVisualAsync(JsonObject corpo, int? moldura, string? molduraDe);
    Task<ResultadoFichario> ObterFicharioAsync(string contaId);
}

/// <summary>Uma pessoa da sala como o app a conhece: o apelido na tela (já com o apelido local) e o visual que o servidor difunde. <see cref="Online"/> falso = guardada no grupo, com o app fechado.</summary>
internal sealed record PessoaDaSala(string Id, string Apelido, VisualPublico? Visual, bool Online);

/// <summary>
/// O Perfil da casca web (spec 048, F7), sem janela nem navegador: lê a conta e o fichário dos amigos em segundo plano, guarda o que leu, aplica a escolha da pessoa NA HORA (otimista, como o cartão do WinForms) e
/// a manda ao servidor numa fila de um pedido por vez; se o servidor recusar, relê a conta e a frase do motivo vai à página. A página nunca espera a rede: <see cref="Obter"/> responde com o que há (<c>carregando</c>)
/// e o aviso <c>perfil.mudou</c> diz quando chegou mais. As regras do que a pessoa pode escolher são as do <see cref="EscolhaDeVisual"/> (a mesma lista do menu do Perfil, sem as insígnias ainda novas); quem decide de verdade é o servidor.
/// Tudo roda na thread da tela (os <c>await</c> voltam a ela).
/// </summary>
internal sealed class PerfilDaCasca
{
    /// <param name="Conta">A conta de agora (a janela troca a conta); nulo = sem conta.</param>
    /// <param name="Sala">Quem está na sala e quem está guardado no grupo, sem a própria pessoa.</param>
    /// <param name="MeuApelido">O nome da pessoa na tela.</param>
    /// <param name="Avatar">O avatar como <c>data:</c> PNG de quem tem id (nulo = a própria pessoa), ou nulo se não tem.</param>
    /// <param name="MeuVisualDaSala">O que a sala difunde de mim (traz o <c>nc</c> antes de a leitura da conta voltar).</param>
    /// <param name="Liberado">As insígnias da 0.7.0 estão ligadas para esta conta (<see cref="Insignias07.Ligado"/>); desligado, a página só mostra o cartão sem insígnias.</param>
    /// <param name="Avisar">Manda o <c>perfil.mudou</c> (<c>eu</c>, <c>sala</c> ou <c>fichario</c> com o id).</param>
    public sealed record Ligacoes(
        Func<IContaDoPerfil?> Conta, Func<IReadOnlyList<PessoaDaSala>> Sala, Func<string> MeuApelido, Func<string?, string?> Avatar,
        Func<VisualPublico?> MeuVisualDaSala, Func<bool> Liberado, Action<string, string?> Avisar, Func<DateTime> Agora, Func<bool> Encerrado);

    static readonly TimeSpan Reler = TimeSpan.FromSeconds(60), TentarDeNovo = TimeSpan.FromSeconds(15);
    const string FraseSemInsignia = "Essa insígnia não está na sua conta. Escolha outra.";
    const string FraseSemMoldura = "Essa moldura ainda não foi alcançada nessa insígnia. Escolha uma já alcançada.";
    const string FraseLendo = "Ainda estou lendo a sua conta. Tente de novo em um instante.";
    const string FraseSemConta = "Entre na sua conta para escolher a insígnia e a moldura.";
    const string FraseSalvando = "Salvando...", FraseSalvo = "Salvo. Seus amigos já veem assim.";

    readonly Ligacoes _ligar;
    PerfilDaCasca(Ligacoes ligar) { _ligar = ligar; }

    public static PerfilDaCasca Criar(Ligacoes ligar) => new(ligar);

    /// <summary>A conta de verdade como a fonte do Perfil.</summary>
    public static IContaDoPerfil? DaConta(Conta? conta) => conta == null ? null : new AdaptadorDaConta(conta);

    sealed class AdaptadorDaConta(Conta conta) : IContaDoPerfil
    {
        public bool TemConta => conta.TemConta;
        public string? ContaId => conta.ContaId;
        public Task<ResultadoVisual> ObterVisualAsync() => conta.ObterVisualAsync();
        public Task<ResultadoVisual> EscolherVisualAsync(JsonObject corpo, int? moldura, string? molduraDe) => conta.EscolherVisualAsync(corpo, moldura, molduraDe);
        public Task<ResultadoFichario> ObterFicharioAsync(string contaId) => conta.ObterFicharioAsync(contaId);
    }

    // ------------------------------------------------------------------ o que a conta tem (lido) e o que a pessoa quer (escolhido)

    string? _daConta;
    bool _lido, _lendo, _falhou;
    /// <summary>Conta as escolhas e as falhas: uma leitura que começou antes da última mudança traz a escolha antiga e é descartada inteira (a próxima leitura a refaz).</summary>
    int _geracao;
    DateTime _lidoEm;
    IReadOnlyList<string> _itens = [], _novas = [];
    string? _insignia, _cor;
    bool _esconder;
    IReadOnlyDictionary<string, int> _niveis = new Dictionary<string, int>();
    Dictionary<string, int> _molduras = new();
    int? _nivelConta;
    double _fracao;
    string? _nota;
    bool _notaDeErro;
    readonly Queue<(JsonObject Corpo, int? Moldura, string? De)> _fila = new();
    bool _enviando;
    readonly Dictionary<string, (ResultadoFichario Resultado, DateTime Quando)> _fichas = new(StringComparer.Ordinal);
    readonly HashSet<string> _buscando = new(StringComparer.Ordinal);

    /// <summary>Entrou outra conta (ou saiu): nada do que era da anterior fica.</summary>
    void ConferirConta(IContaDoPerfil? conta)
    {
        string? id = conta is { TemConta: true } ? conta.ContaId ?? "?" : null;
        if (id == _daConta) return;
        _daConta = id;
        _lido = _lendo = _falhou = false; _enviando = false; _lidoEm = default; _geracao++;
        _itens = []; _novas = []; _insignia = _cor = null; _esconder = false; _niveis = new Dictionary<string, int>(); _molduras = new(); _nivelConta = null; _fracao = 0;
        _nota = null; _fila.Clear(); _fichas.Clear(); _buscando.Clear();
    }

    EstadoDoVisual Estado => new(_itens, _insignia, _cor, _esconder);

    async Task LerAsync(bool forcar = false)
    {
        var conta = _ligar.Conta();
        if (conta is not { TemConta: true } || _lendo) return;
        var daConta = _daConta;
        int geracao = _geracao;
        _lendo = true;
        try
        {
            var r = await conta.ObterVisualAsync();
            if (_ligar.Encerrado() || daConta != _daConta) return; // saiu da conta (ou trocou) durante a leitura
            if (geracao != _geracao) { _lidoEm = default; return; } // a pessoa escolheu (ou o envio falhou) depois que esta leitura saiu: ela traz a escolha antiga; a próxima leitura refaz
            _lidoEm = _ligar.Agora();
            if (!r.Ok || r.Itens == null) { _falhou = true; if (!_lido) { _nota = r.Texto ?? "Não deu para ler a sua conta agora."; _notaDeErro = true; } _ligar.Avisar("eu", null); return; }
            _falhou = false;
            _lido = true;
            _itens = r.Itens; _novas = r.Novas ?? [];
            if (forcar || !_enviando) { _insignia = r.Insignia; _cor = r.Cor; _esconder = r.Esconder; _molduras = new(r.Molduras ?? new Dictionary<string, int>()); } // há clique por salvar: a escolha dele vale; só o que o servidor sabe sozinho se renova
            _niveis = r.Niveis ?? new Dictionary<string, int>();
            foreach (var (id, m) in _molduras.ToList()) if (m > NivelDe(id)) _molduras.Remove(id); // o nível pode ter caído: moldura acima do alcançado não vale
            _nivelConta = r.NivelConta; _fracao = r.FracaoConta ?? 0;
            if (forcar || !_enviando) _nota = null; // o "Salvo" e a frase da falha anterior já cumpriram o papel; a releitura de 60 s as tira
            _ligar.Avisar("eu", null);
        }
        finally { _lendo = false; }
    }

    // ------------------------------------------------------------------ o perfil da própria pessoa

    int NivelDe(string id) => _niveis.TryGetValue(id, out int n) ? n : 0;

    /// <summary>O nível da moldura que a pessoa mostra naquela insígnia: a que escolheu (nunca acima do alcançado) ou, acompanhando, o próprio nível.</summary>
    int MolduraEfetiva(string id) => _molduras.TryGetValue(id, out int m) ? Math.Min(m, NivelDe(id)) : NivelDe(id);

    InsigniaParaAPagina DaInsignia(string id) => new(id, CatalogoDeInsignias.Nome(id), RevelacaoDeInsignias.NomeDaRaridade(CatalogoDeInsignias.Raridade(id)), ArteParaAPagina.DaInsignia(id),
        NivelDe(id), _molduras.TryGetValue(id, out int m) ? m : null);

    IReadOnlyList<string> Escolheveis => EscolhaDeVisual.InsigniasDaConta(Estado, RevelacaoDeInsignias.NovasConhecidas(_novas));

    public PerfilProprioParaAPagina Obter()
    {
        var conta = _ligar.Conta();
        ConferirConta(conta);
        bool comConta = conta is { TemConta: true };
        if (comConta && !_lendo && !_enviando && (!_lido && !_falhou || _ligar.Agora() - _lidoEm > (_falhou ? TentarDeNovo : Reler))) _ = LerAsync();
        var daSala = _ligar.MeuVisualDaSala();
        string? emUso = _lido ? EscolhaDeVisual.InsigniaMarcada(Estado) : daSala?.Insignia;
        string? cor = _lido ? EscolhaDeVisual.CorMarcada(Estado) : daSala?.Cor;
        int? nivel = emUso == null ? null : _lido ? MolduraEfetiva(emUso) : daSala?.NivelDaMoldura;
        var eu = new PessoaParaAPagina(conta?.ContaId ?? "", _ligar.MeuApelido(), _ligar.Avatar(null), emUso, cor, nivel > 0 ? nivel : null, _nivelConta ?? daSala?.NivelConta, true, Eu: true);
        var lista = comConta && _lido && _ligar.Liberado() ? Escolheveis.Select(DaInsignia).ToList() : [];
        return new PerfilProprioParaAPagina(comConta, comConta && !_lido && !_falhou, _nota, _notaDeErro, eu, _fracao, lista);
    }

    // ------------------------------------------------------------------ escolher (otimista, em fila)

    public ResultadoDaEscolha Escolher(EscolhaDoPerfil e)
    {
        var conta = _ligar.Conta();
        ConferirConta(conta);
        if (conta is not { TemConta: true }) return new(null, FraseSemConta);
        if (!_ligar.Liberado()) return new(null, FraseSemInsignia);
        if (!_lido) return new(null, FraseLendo);
        var disponiveis = Escolheveis;
        var corpo = new JsonObject();
        if (e.TemInsignia && e.Insignia != null && !disponiveis.Contains(e.Insignia)) return new(null, FraseSemInsignia);
        if (e.TemMoldura)
        {
            if (e.MolduraDe == null || !disponiveis.Contains(e.MolduraDe)) return new(null, FraseSemInsignia);
            if (e.Moldura is { } pedida && pedida > NivelDe(e.MolduraDe)) return new(null, FraseSemMoldura);
        }
        if (e.TemInsignia)
        {
            if (e.Insignia == null) { if (!_esconder) corpo["esconder"] = true; _esconder = true; }
            else { corpo["insignia"] = e.Insignia; corpo["esconder"] = false; _insignia = e.Insignia; _esconder = false; }
        }
        if (e.TemMoldura)
        {
            if (e.Moldura is { } m) _molduras[e.MolduraDe!] = m; else _molduras.Remove(e.MolduraDe!);
        }
        if (corpo.Count > 0 || e.TemMoldura)
        {
            _geracao++;
            _fila.Enqueue((corpo, e.TemMoldura ? e.Moldura : null, e.TemMoldura ? e.MolduraDe : null));
            _nota = FraseSalvando; _notaDeErro = false;
            if (!_enviando) _ = EnviarAsync();
        }
        return new(Obter(), null);
    }

    /// <summary>Um pedido por vez: o que está em voo termina antes do próximo (sem corrida entre dois pedidos). Falha limpa a fila, relê a conta e diz o motivo.</summary>
    async Task EnviarAsync()
    {
        var conta = _ligar.Conta();
        var daConta = _daConta;
        if (conta == null) return;
        _enviando = true;
        try
        {
            while (_fila.Count > 0)
            {
                var (corpo, moldura, de) = _fila.Dequeue();
                var r = await conta.EscolherVisualAsync(corpo, moldura, de);
                if (_ligar.Encerrado() || daConta != _daConta) return;
                if (!r.Ok)
                {
                    _fila.Clear();
                    _geracao++; // uma leitura em voo é da escolha que falhou
                    _lido = false; _falhou = false; // relê: volta ao que o servidor guardou (e a página não escolhe nada enquanto isso: FraseLendo); _enviando só cai no fim, para não abrir dois envios ao mesmo tempo
                    await LerAsync(forcar: true);
                    if (_ligar.Encerrado() || daConta != _daConta) return;
                    _nota = r.Falha switch
                    {
                        FalhaDoVisual.SemRede => "Sem conexão com o servidor. Sua escolha não foi salva; tente de novo.",
                        FalhaDoVisual.Sessao => "Sua sessão expirou. Entre na conta de novo.",
                        FalhaDoVisual.ItemIndisponivel => "Esse item não está mais na sua conta.",
                        _ => r.Texto ?? "O servidor não aceitou a escolha. Tente de novo em instantes.",
                    };
                    _notaDeErro = true; // depois da releitura, que limpa a nota
                    _ligar.Avisar("eu", null);
                    return;
                }
                if (_fila.Count == 0) // o que o servidor guardou vale, quando a pessoa não clicou em mais nada no meio
                {
                    _insignia = r.Insignia ?? _insignia; _esconder = r.Esconder; _cor = r.Cor;
                    if (r.Molduras != null) _molduras = new(r.Molduras);
                    if (r.Niveis != null) { _niveis = r.Niveis; foreach (var (id, m) in _molduras.ToList()) if (m > NivelDe(id)) _molduras.Remove(id); }
                    if (r.Itens != null) _itens = r.Itens;
                }
            }
            _nota = FraseSalvo; _notaDeErro = false;
            _ligar.Avisar("eu", null);
        }
        finally { _enviando = false; }
    }

    // ------------------------------------------------------------------ a sala e o fichário

    public IReadOnlyList<PessoaParaAPagina> Membros()
    {
        var eu = Obter().Eu;
        var lista = new List<PessoaParaAPagina> { eu };
        bool liberado = _ligar.Liberado(); // chave das insígnias desligada: os amigos aparecem só com nome e avatar, como no resto do app
        lista.AddRange(_ligar.Sala().OrderByDescending(p => p.Online).ThenBy(p => p.Apelido, StringComparer.CurrentCultureIgnoreCase)
            .Select(p => liberado
                ? new PessoaParaAPagina(p.Id, p.Apelido, _ligar.Avatar(p.Id), p.Visual?.Insignia, p.Visual?.Cor,
                    p.Visual?.Insignia == null || p.Visual.NivelDaMoldura <= 0 ? null : p.Visual.NivelDaMoldura, p.Visual?.NivelConta, p.Online)
                : new PessoaParaAPagina(p.Id, p.Apelido, _ligar.Avatar(p.Id), null, null, null, null, p.Online)));
        return lista;
    }

    public FicharioParaAPagina Fichario(string id)
    {
        var conta = _ligar.Conta();
        ConferirConta(conta);
        if (conta is { TemConta: true } && id == conta.ContaId)
        {
            var eu = Obter();
            return new(id, eu.Carregando, null, eu.Insignias, eu.Eu.Insignia, eu.Eu.NivelConta);
        }
        if (!_ligar.Liberado()) return new(id, false, null, [], null, null); // desligado: nada de rede nem de insígnia alheia
        var agora = _ligar.Agora();
        _fichas.TryGetValue(id, out var guardado);
        bool tem = guardado.Resultado != null;
        bool velho = !tem || agora - guardado.Quando > (guardado.Resultado!.Ok ? Reler : TentarDeNovo);
        if (velho && conta is { TemConta: true } && _buscando.Add(id)) _ = BuscarAsync(conta, id);
        if (!tem) return new(id, conta is { TemConta: true }, conta is { TemConta: true } ? null : FraseSemConta, [], null, DoVisualDaSala(id)?.NivelConta);
        var r = guardado.Resultado!;
        if (!r.Ok) return new(id, false, r.Texto ?? "Não deu para ler o fichário agora.", [], null, DoVisualDaSala(id)?.NivelConta);
        var insignias = (r.Insignias ?? []).Where(CatalogoDeInsignias.Conhece).Select(i => new InsigniaParaAPagina(i, CatalogoDeInsignias.Nome(i),
            RevelacaoDeInsignias.NomeDaRaridade(CatalogoDeInsignias.Raridade(i)), ArteParaAPagina.DaInsignia(i), r.Niveis != null && r.Niveis.TryGetValue(i, out int n) ? n : 0,
            r.Molduras != null && r.Molduras.TryGetValue(i, out int m) ? m : null)).ToList();
        string? emUso = r.EmUso != null && CatalogoDeInsignias.Conhece(r.EmUso) ? r.EmUso : null;
        return new(id, false, null, insignias, emUso, r.NivelConta ?? DoVisualDaSala(id)?.NivelConta);
    }

    VisualPublico? DoVisualDaSala(string id) => _ligar.Sala().FirstOrDefault(p => p.Id == id)?.Visual;

    async Task BuscarAsync(IContaDoPerfil conta, string id)
    {
        var daConta = _daConta;
        try
        {
            var r = await conta.ObterFicharioAsync(id);
            if (_ligar.Encerrado() || daConta != _daConta) return;
            _fichas[id] = (r, _ligar.Agora());
            _ligar.Avisar("fichario", id);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Log.Info($"Perfil web: não deu para ler um fichário ({e.GetType().Name}).");
            if (daConta == _daConta) _fichas[id] = (new ResultadoFichario(FalhaDoVisual.Outra, "Não deu para ler o fichário agora. Tente de novo em instantes."), _ligar.Agora());
        }
        finally { if (daConta == _daConta) _buscando.Remove(id); }
    }

    /// <summary>A leitura da conta quando a pessoa abre o Perfil e o cartão não leu ainda (a página pergunta <see cref="Obter"/>, que já dispara); exposto só para a janela chamar ao entrar na aba.</summary>
    public void LerAgora()
    {
        ConferirConta(_ligar.Conta());
        if (!_lendo && !_enviando && _ligar.Conta() is { TemConta: true }) _ = LerAsync();
    }
}

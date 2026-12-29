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
    Task<ResultadoVisual> DefinirDestaqueAsync(IReadOnlyList<string> ids);
    Task<ResultadoVisual> DefinirFicharioVisualAsync(VisualDoFichario? visual);
    /// <summary>Avisa o servidor de que a pessoa viu virar estas insígnias (<c>POST /conta/insignia/vista</c>); a resposta traz o que ainda é novo.</summary>
    Task<ResultadoVisual> MarcarVistasAsync(IReadOnlyList<string> ids);
    /// <summary><c>POST /conta/atelie</c> (spec 057). Quem não implementa responde que o servidor não tem.</summary>
    Task<ResultadoAtelie> FazerNoAtelieAsync(JsonObject corpo) => Task.FromResult(new ResultadoAtelie(FalhaDoVisual.SemRota, "O servidor ainda não tem o Ateliê. Tente de novo mais tarde."));
    /// <summary><c>POST /conta/fichario-ordem</c>: guarda a ordem do fichário na conta. Quem não implementa responde que o servidor não tem.</summary>
    Task<ResultadoVisual> DefinirFicharioOrdemAsync(IReadOnlyList<string> ids) => Task.FromResult(new ResultadoVisual(FalhaDoVisual.SemRota, "O servidor ainda não guarda a ordem do fichário."));
}

/// <summary>Uma pessoa da sala como o app a conhece: o apelido na tela (já com o apelido local) e o visual que o servidor difunde. <see cref="Online"/> falso = guardada no grupo, com o app fechado.</summary>
internal sealed record PessoaDaSala(string Id, string Apelido, VisualPublico? Visual, bool Online, bool AoVivo = false, bool Assistindo = false);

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
    /// <param name="OrdemDe">A ordem que a pessoa deu ao fichário desta conta (fichário web, F7b; a cópia local, guardada no estado do app: a da conta, quando o servidor a tem, chega pela leitura); nulo = sem ordem guardada.</param>
    /// <param name="GuardarOrdem">Guarda a cópia local da ordem da conta (id da conta, ids). Nulo = não guarda.</param>
    /// <param name="OrdemPendente">A ordem local desta conta ainda não foi confirmada pelo servidor? Nulo = sem persistir (a pendência fica só em memória).</param>
    /// <param name="MarcarOrdemPendente">Marca ou desmarca essa pendência (id da conta). Nulo = sem persistir.</param>
    /// <param name="XpDeTeste">O texto de <c>STREEMU_TEST_XP</c> (<c>nível,XP</c> ou <c>sem</c>), só em Debug ou teste: troca o XP lido pelo de mentira, para ver a barra sem o servidor. Nulo ou vazio = o da conta.</param>
    /// <param name="NovasMudaram">O conjunto de insígnias novas mudou (leitura da conta ou marcação como vista); leva a lista crua do servidor. O app a usa para o selo da barra e o pontinho (spec 054).</param>
    /// <param name="Avisar">Manda o <c>perfil.mudou</c> (<c>eu</c>, <c>sala</c> ou <c>fichario</c> com o id).</param>
    public sealed record Ligacoes(
        Func<IContaDoPerfil?> Conta, Func<IReadOnlyList<PessoaDaSala>> Sala, Func<string> MeuApelido, Func<string?, string?> Avatar,
        Func<VisualPublico?> MeuVisualDaSala, Func<bool> Liberado, Action<string, string?> Avisar, Func<DateTime> Agora, Func<bool> Encerrado,
        Func<string, IReadOnlyList<string>>? OrdemDe = null, Action<string, IReadOnlyList<string>>? GuardarOrdem = null,
        Func<string?>? XpDeTeste = null, Action<IReadOnlyList<string>>? NovasMudaram = null,
        Func<string, bool>? OrdemPendente = null, Action<string, bool>? MarcarOrdemPendente = null);

    static readonly TimeSpan Reler = TimeSpan.FromSeconds(60), TentarDeNovo = TimeSpan.FromSeconds(15);
    /// <summary>Ao ABRIR o próprio fichário a conta é relida se a última leitura boa passou disto: a ordem arrumada em outro aparelho aparece sem esperar os 60 s.</summary>
    static readonly TimeSpan RelerNoFichario = TimeSpan.FromSeconds(5);
    /// <summary>Espera mínima entre dois envios seguidos da ordem (o primeiro sai na hora): mover com as setas não estoura os 30 pedidos por minuto do servidor. Os testes encurtam.</summary>
    internal static TimeSpan IntervaloEntreEnviosDaOrdem = TimeSpan.FromSeconds(2);
    const string FraseSemInsignia = "Essa insígnia não está na sua conta. Escolha outra.";
    const string FraseSemMoldura = "Essa moldura ainda não foi alcançada nessa insígnia. Escolha uma já alcançada.";
    const string FraseLendo = "Ainda estou lendo a sua conta. Tente de novo em um instante.";
    const string FraseSemConta = "Entre na sua conta para escolher a insígnia e a moldura.";
    const string FraseSalvando = "Salvando...", FraseSalvo = "Salvo. Seus amigos já veem assim.";
    /// <summary>Quantas insígnias cabem no destaque (a mesma do relay, <c>DESTAQUE_MAX</c>).</summary>
    internal const int DestaqueMax = 3;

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
        public Task<ResultadoVisual> DefinirDestaqueAsync(IReadOnlyList<string> ids) => conta.DefinirDestaqueAsync(ids);
        public Task<ResultadoVisual> DefinirFicharioVisualAsync(VisualDoFichario? visual) => conta.DefinirFicharioVisualAsync(visual);
        public Task<ResultadoVisual> MarcarVistasAsync(IReadOnlyList<string> ids) => conta.MarcarInsigniasVistasAsync(ids);
        public Task<ResultadoAtelie> FazerNoAtelieAsync(JsonObject corpo) => conta.FazerNoAtelieAsync(corpo);
        public Task<ResultadoVisual> DefinirFicharioOrdemAsync(IReadOnlyList<string> ids) => conta.DefinirFicharioOrdemAsync(ids);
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
    IReadOnlyDictionary<string, int> _copias = new Dictionary<string, int>();
    IReadOnlyDictionary<string, DateTimeOffset> _desde = new Dictionary<string, DateTimeOffset>();
    double _fracao;
    ProgressoDeNivel? _progresso;
    string? _nota;
    bool _notaDeErro;
    readonly Queue<(JsonObject Corpo, int? Moldura, string? De)> _fila = new();
    bool _enviando;
    /// <summary>O destaque da conta (até 3 ids, na ordem; vazio = sem escolha). <see cref="_destaquePedido"/>: o último que a pessoa pediu e ainda não foi ao servidor (só o último vale).</summary>
    IReadOnlyList<string> _destaque = [];
    List<string>? _destaquePedido;
    bool _destacando;
    /// <summary>O fichário personalizado da conta (spec 042, 7.9; nulo = padrão). <see cref="_visualPendente"/>: há um pedido (<see cref="_visualPedido"/>, nulo = limpar) que ainda não foi ao servidor; só o último vale. <see cref="_definindoVisual"/>: a fila está enviando.</summary>
    VisualDoFichario? _ficharioVisual, _visualPedido;
    bool _visualPendente, _definindoVisual;
    /// <summary>Sobe a cada troca de conta: o <c>finally</c> de um envio ou leitura antigo só solta a trava se a conta ainda é a dele (senão zeraria a trava da conta nova).</summary>
    int _epoca;
    readonly Dictionary<string, (ResultadoFichario Resultado, DateTime Quando)> _fichas = new(StringComparer.Ordinal);
    readonly HashSet<string> _buscando = new(StringComparer.Ordinal);

    /// <summary>Entrou outra conta (ou saiu): nada do que era da anterior fica.</summary>
    void ConferirConta(IContaDoPerfil? conta)
    {
        string? id = conta is { TemConta: true } ? conta.ContaId ?? "?" : null;
        if (id == _daConta) return;
        _daConta = id;
        _epoca++; // os envios e leituras em voo da conta anterior não soltam as travas desta
        _lido = _lendo = _falhou = false; _enviando = false; _lidoEm = default; _geracao++;
        _itens = []; _novas = []; _insignia = _cor = null; _esconder = false; _niveis = new Dictionary<string, int>(); _molduras = new(); _nivelConta = null; _fracao = 0; _progresso = null;
        _copias = new Dictionary<string, int>(); _desde = new Dictionary<string, DateTimeOffset>();
        _nota = null; _fila.Clear(); _fichas.Clear(); _buscando.Clear();
        _destaque = []; _destaquePedido = null; _destacando = false;
        _vistasPendentes.Clear(); _novasAssinatura = ""; _enviandoVistas = false;
        _ficharioVisual = _visualPedido = null; _visualPendente = _definindoVisual = false;
        _atelie = null; _filaDoAtelie = new SemaphoreSlim(1, 1); _noAtelie = 0;
        _ordemNaConta = _ordemPedida = _enviandoOrdem = _ordemRecusada = false; _ordemEnviadaEm = null;
    }

    EstadoDoVisual Estado => new(_itens, _insignia, _cor, _esconder);

    // ------------------------------------------------------------------ as insígnias novas e a marcação como vista (spec 054)

    /// <summary>As que a pessoa virou e o servidor ainda não confirmou: ficam fora das novas até o aviso dar certo.</summary>
    readonly HashSet<string> _vistasPendentes = new(StringComparer.Ordinal);
    bool _enviandoVistas;
    string _novasAssinatura = "";

    /// <summary>As que a pessoa virou e o servidor ainda não confirmou. A leitura da WinForms (<c>VisualDoPerfil</c>) as traz como novas: o <c>MainForm.AplicarNovas</c> as desconta daqui, para o selo ter uma fonte só.</summary>
    public IReadOnlyCollection<string> VistasPendentes => _vistasPendentes;

    /// <summary>As novas que este app conhece, com a origem; nulo = nenhuma (ou sem a chave das insígnias, ou a conta ainda não foi lida).</summary>
    IReadOnlyList<NovaParaAPagina>? NovasParaAPagina() =>
        _lido && _ligar.Liberado() && RevelacaoDeInsignias.NovasConhecidas(_novas) is { Count: > 0 } ids ? ids.Select((i, k) => k < DetalhesDasNovas ? new NovaParaAPagina(i, RevelacaoDeInsignias.Origem(i), DaInsigniaPropria(i), ItemDaNova(i)) : new NovaParaAPagina(i, RevelacaoDeInsignias.Origem(i), null, null)).ToList() : null;

    /// <summary>Até quantas novas levam o detalhe (insígnia e item da revelação, com o manifesto): a ponte só manda esse tanto, então montar o resto seria trabalho jogado fora. Tem de ser igual ao teto de <c>Ponte.DetalhesDasNovas</c>.</summary>
    internal const int DetalhesDasNovas = 40;

    /// <summary>O item da revelação de sempre (spec 042, 14) com o manifesto embutido e a <c>base</c> das camadas em <c>/insignia/&lt;id&gt;/</c> (servidas da memória pela casca). Nulo se a insígnia não tem insígnia interativa: a página monta uma frente simples com a arte.</summary>
    static ItemDaRevelacao? ItemDaNova(string id)
    {
        try
        {
            if (CatalogoDeInsignias.Insignia(id) is not { } dados || System.Text.Json.Nodes.JsonNode.Parse(dados.ManifestoJson) is not { } manifesto) return null;
            return new ItemDaRevelacao(id, CatalogoDeInsignias.Nome(id), CatalogoDeInsignias.Frase(id), RevelacaoDeInsignias.NomeDaRaridade(dados.Raridade), $"/insignia/{id}/", manifesto);
        }
        catch (System.Text.Json.JsonException) { return null; } // manifesto ruim do pacote: a carta fica com a frente simples
    }

    /// <summary>O conjunto mudou desde o último aviso: avisa o app (selo da barra, pontinho) e a página (<c>perfil.mudou</c> com <c>quem: "novas"</c>). Barato: uma comparação de texto.</summary>
    void ConferirNovas(bool forcar = false)
    {
        // o enfeite novo (embrulho) chega à página pelo mesmo aviso das insígnias novas; sem nenhum, a assinatura é a de antes
        string assinatura = string.Join(",", _novas) + (_atelie is { Novos.Count: > 0 } a ? "|" + string.Join(",", a.Novos) : "");
        if (assinatura == _novasAssinatura && !forcar) return;
        _novasAssinatura = assinatura;
        _ligar.NovasMudaram?.Invoke(_novas);
        _ligar.Avisar("novas", null);
    }

    /// <summary>
    /// <c>conta.insignia.vista</c>: a pessoa virou estas cartas no fichário. Vale na hora (otimista: some do aviso e entra na lista do Perfil) e vai ao servidor em segundo plano, uma insígnia por vez;
    /// se falhar, a próxima leitura tenta de novo. Id que não é novo é ignorado (marcar de novo não faz nada).
    /// </summary>
    public ResultadoDasVistas MarcarVistas(IReadOnlyList<string> ids)
    {
        var conta = _ligar.Conta();
        ConferirConta(conta);
        if (conta is not { TemConta: true }) return new(null, FraseSemConta);
        if (!_ligar.Liberado()) return new(null, FraseSemInsignia);
        if (!_lido) return new(null, FraseLendo);
        var viraveis = RevelacaoDeInsignias.NovasConhecidas(_novas);
        var validos = ids.Where(viraveis.Contains).Distinct().ToList();
        if (validos.Count > 0)
        {
            foreach (var v in validos) _vistasPendentes.Add(v);
            _novas = _novas.Where(n => !validos.Contains(n)).ToList();
            _geracao++; // uma leitura em voo ainda traz estas como novas
            _ligar.Avisar("eu", null); // a lista do Perfil ganhou a carta
            ConferirNovas();
            if (!_enviandoVistas) _ = EnviarVistasAsync();
        }
        return new(NovasParaAPagina() ?? [], null);
    }

    async Task EnviarVistasAsync()
    {
        var conta = _ligar.Conta();
        var daConta = _daConta;
        if (conta == null) return;
        int epoca = _epoca;
        _enviandoVistas = true;
        try
        {
            while (_vistasPendentes.FirstOrDefault() is { } id)
            {
                var r = await conta.MarcarVistasAsync([id]);
                if (_ligar.Encerrado() || daConta != _daConta || epoca != _epoca) return;
                if (!r.Ok) return; // sem rede ou sem a rota: segue pendente; a próxima leitura tenta de novo (nunca vira janela de erro)
                _vistasPendentes.Remove(id);
                _geracao++; // uma leitura em voo ainda pode trazer esta como nova
                if (r.Novas != null) _novas = r.Novas.Where(n => !_vistasPendentes.Contains(n)).ToList(); // o que o servidor ainda tem como novo vale
                ConferirNovas(forcar: true); // a confirmação refaz o selo mesmo sem a lista ter mudado: a WinForms pode tê-lo ligado de novo enquanto o POST voava
            }
        }
        finally { if (epoca == _epoca) _enviandoVistas = false; }
    }

    async Task LerAsync(bool forcar = false)
    {
        var conta = _ligar.Conta();
        if (conta is not { TemConta: true } || _lendo) return;
        var daConta = _daConta;
        int geracao = _geracao, epoca = _epoca;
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
            _itens = r.Itens; _novas = (r.Novas ?? []).Where(n => !_vistasPendentes.Contains(n)).ToList(); // a que a pessoa já virou e o servidor ainda não soube não volta a ser nova
            if (forcar || !_enviando) { _insignia = r.Insignia; _cor = r.Cor; _esconder = r.Esconder; _molduras = new(r.Molduras ?? new Dictionary<string, int>()); } // há clique por salvar: a escolha dele vale; só o que o servidor sabe sozinho se renova
            if (forcar || !_destacando) _destaque = r.Destaque ?? []; // há destaque a caminho: a escolha dele vale; o servidor antigo não manda o campo
            if (forcar || !_definindoVisual) _ficharioVisual = r.FicharioVisual; // idem para o visual do fichário (nulo = padrão ou relay sem o campo)
            if (forcar || _noAtelie == 0) _atelie = r.Atelie; // há ação do Ateliê em voo: a resposta dela traz o estado; relay antigo = nulo
            _niveis = r.Niveis ?? new Dictionary<string, int>();
            foreach (var (id, m) in _molduras.ToList()) if (m > NivelDe(id)) _molduras.Remove(id); // o nível pode ter caído: moldura acima do alcançado não vale
            _nivelConta = r.NivelConta; _fracao = r.FracaoConta ?? 0; _progresso = r.Progresso;
            _copias = r.Copias ?? new Dictionary<string, int>(); _desde = r.Desde ?? new Dictionary<string, DateTimeOffset>(); // fichário web: do GET /conta/insignia; relay sem o `desde` = sem data
            if (forcar || !_enviando) _nota = null; // o "Salvo" e a frase da falha anterior já cumpriram o papel; a releitura de 60 s as tira
            bool enviarOrdem = ConferirOrdemDaConta(conta.ContaId, r); // antes do aviso: a ordem da conta já vai na resposta que a página pedir
            _ligar.Avisar("eu", null);
            ConferirNovas();
            if (_vistasPendentes.Count > 0 && !_enviandoVistas) _ = EnviarVistasAsync(); // a marcação que falhou tenta de novo na próxima leitura (spec 054, seção 7)
            if (enviarOrdem) PedirEnvioDaOrdem();
        }
        finally { if (epoca == _epoca) _lendo = false; }
    }

    /// <summary>
    /// Depois de um envio recusado (escolha, destaque, visual): relê a conta para voltar ao que o servidor guardou. O <see cref="LerAsync"/> sai calado se já há uma leitura em voo (<c>_lendo</c>), e as travas de envio
    /// seguram o <see cref="Obter"/> até o fim: com <c>_lido</c> falso e ninguém lendo, o perfil e o fichário ficavam em "Lendo..." para sempre (campo de 2026-12-16, destaque recusado). Por isso espera a leitura em voo
    /// (que é da escolha que falhou e se descarta), lê, e se mesmo assim não leu marca a falha: a página sai de "carregando" e o <see cref="Obter"/> tenta de novo depois.
    /// </summary>
    async Task RelerDepoisDaFalhaAsync()
    {
        var daConta = _daConta; int epoca = _epoca; // saiu da conta (ou trocou) durante a espera: a marca de falha não é desta conta
        for (int i = 0; i < 100 && _lendo; i++) await Task.Delay(50);
        try { await LerAsync(forcar: true); }
        catch (Exception) { /* a conta não respondeu: cai na marca de falha abaixo */ }
        if (daConta == _daConta && epoca == _epoca && !_lido && !_falhou) _falhou = true;
    }

    /// <summary>
    /// <c>STREEMU_TEST_XP</c> (só Debug ou teste; <see cref="Ligacoes.XpDeTeste"/>): <c>nível,XP no nível</c> (a curva da spec 044) ou <c>sem</c> (nenhum XP). Texto fora do formato ou ausente: não mexe. Devolve se o texto valeu.
    /// </summary>
    public static bool TentarXpDeTeste(string? texto, out ProgressoDeNivel? valor)
    {
        valor = null;
        texto = texto?.Trim();
        if (string.IsNullOrEmpty(texto)) return false;
        if (texto.Equals("sem", StringComparison.OrdinalIgnoreCase)) return true;
        var partes = texto.Split(',');
        if (partes.Length != 2 || !int.TryParse(partes[0], out int nivel) || !int.TryParse(partes[1], out int xp) || nivel is < 0 or > 9999 || xp < 0) return false;
        valor = ProgressoDeNivel.DeTeste(nivel, xp);
        return true;
    }

    /// <summary>O XP que a página recebe: o de teste (vale mesmo sem leitura da conta, para a vitrine) ou, na falta dele, o lido, que só existe depois de uma leitura boa.</summary>
    ProgressoDeNivel? XpDeTesteOu(ProgressoDeNivel? daConta) => TentarXpDeTeste(_ligar.XpDeTeste?.Invoke(), out var teste) ? teste : daConta;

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
        if (comConta && !_lendo && !_enviando && !_destacando && !_definindoVisual && (!_lido && !_falhou || _ligar.Agora() - _lidoEm > (_falhou ? TentarDeNovo : Reler))) _ = LerAsync();
        var daSala = _ligar.MeuVisualDaSala();
        string? emUso = _lido ? EscolhaDeVisual.InsigniaMarcada(Estado) : daSala?.Insignia;
        string? cor = _lido ? EscolhaDeVisual.CorMarcada(Estado) : daSala?.Cor;
        int? nivel = emUso == null ? null : _lido ? MolduraEfetiva(emUso) : daSala?.NivelDaMoldura;
        // Sem a chave das insígnias da 0.7.0 a página não recebe nível nem XP da conta: o app fica como era antes (o relay também só manda o XP para a conta liberada)
        bool liberado = _ligar.Liberado();
        var xp = liberado ? XpDeTesteOu(comConta && _lido ? _progresso : null) : null;
        // o "Nv N" do cabeçalho e a barra saem do mesmo XP (o de teste inclusive): os dois nunca divergem
        var atelie = comConta && _lido && liberado ? _atelie : null;
        var estilo = !liberado ? null : _lido ? _atelie?.Nome : daSala?.Estilo;
        var eu = new PessoaParaAPagina(conta?.ContaId ?? "", _ligar.MeuApelido(), _ligar.Avatar(null), emUso, cor, nivel > 0 ? nivel : null, liberado ? xp?.Nivel ?? _nivelConta ?? daSala?.NivelConta : null, true, Eu: true, Estilo: estilo);
        var lista = comConta && _lido && liberado ? Escolheveis.Select(DaInsignia).ToList() : [];
        var destaque = _destaque.Where(d => lista.Any(i => i.Id == d)).ToList();
        return new PerfilProprioParaAPagina(comConta, comConta && !_lido && !_falhou, _nota, _notaDeErro, eu, liberado ? xp?.Fracao ?? _fracao : 0, lista, xp, destaque.Count > 0 ? destaque : null, comConta && _lido && liberado ? _ficharioVisual : null, NovasParaAPagina(), atelie);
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
        int epoca = _epoca;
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
                    await RelerDepoisDaFalhaAsync();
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
        finally { if (epoca == _epoca) _enviando = false; }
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
                    p.Visual?.Insignia == null || p.Visual.NivelDaMoldura <= 0 ? null : p.Visual.NivelDaMoldura, p.Visual?.NivelConta, p.Online, AoVivo: p.AoVivo, Assistindo: p.Assistindo,
                    InsigniaNome: p.Visual?.Insignia is { } ins && CatalogoDeInsignias.Conhece(ins) ? CatalogoDeInsignias.Nome(ins) : null,
                    InsigniaArte: p.Visual?.Insignia is { } ins2 && CatalogoDeInsignias.Conhece(ins2) ? ArteParaAPagina.DaInsignia(ins2) : null, Estilo: p.Visual?.Estilo)
                : new PessoaParaAPagina(p.Id, p.Apelido, _ligar.Avatar(p.Id), null, null, null, null, p.Online, AoVivo: p.AoVivo, Assistindo: p.Assistindo)));
        return lista;
    }

    /// <summary>A insígnia da própria pessoa no fichário web: com cópias, a data da primeira obtenção (nula até o relay mandar) e a dica do catálogo.</summary>
    InsigniaParaAPagina DaInsigniaPropria(string id) => DaInsignia(id) with
    {
        Propria = true, Copias = _copias.TryGetValue(id, out int c) ? c : null, Desde = _desde.TryGetValue(id, out var d) ? d : null, Dica = CatalogoDeInsignias.Dica(id),
        Camadas = ArteParaAPagina.DaCarta(id)?.Camadas, Solo = ArteParaAPagina.DaCarta(id)?.Solo ?? false,
    };

    /// <summary>
    /// As insígnias do catálogo que a pessoa não tem e que não são secretas (sem arte), na ordem do catálogo. Quem tem a insígnia ainda não revelada não a vê aqui: <paramref name="tem"/> leva tudo o que a conta tem.
    /// A <c>especial</c> que falta vai SEM nome e SEM raridade (a regra do fichário de sempre, <c>CatalogoDoFichario.TextoEspecial</c>; plano 048 F7b). Decisão de 2026-12-17: não mostrar o nome, mostrar o requisito; a página mostra a <c>dica</c> no bolso fechado e, sem dica, um bolso "Especial" anônimo.
    /// </summary>
    static IReadOnlyList<InsigniaQueFalta> QueFaltam(IEnumerable<string> tem)
    {
        var set = tem.ToHashSet(StringComparer.Ordinal);
        // sem catálogo assinado (primeira execução, Worker fora) o app não sabe o que é especial: o seguro é não entregar nome nem raridade de nada que falta
        bool semCatalogo = FonteDeInsignias.Atual is Streemu.Ui.Insignias.Pacotes.FonteDePacotesDeInsignias { CatalogoAtual: null };
        return CatalogoDeInsignias.InsigniasConhecidas.Where(i => !set.Contains(i) && !CatalogoDeInsignias.Secreta(i))
            .Select(i => semCatalogo || CatalogoDeInsignias.Especial(i)
                ? new InsigniaQueFalta(i, null, null, CatalogoDeInsignias.Dica(i))
                : new InsigniaQueFalta(i, CatalogoDeInsignias.Nome(i), RevelacaoDeInsignias.NomeDaRaridade(CatalogoDeInsignias.RaridadeParaLista(i)), CatalogoDeInsignias.Dica(i))).ToList();
    }

    /// <summary>
    /// Spec 042, 7.8, <c>conta.destaque.definir</c>: grava o destaque (até 3 insígnias da conta, na ordem, sem repetir; lista vazia limpa). Vale na hora (otimista) e vai ao servidor num pedido por vez, só o último;
    /// se o servidor recusar (ou for antigo e não tiver a rota), relê a conta, a escolha volta ao que ele guardou e a nota diz o motivo. Devolve o fichário próprio como ficou.
    /// </summary>
    public ResultadoDaOrdem Destacar(IReadOnlyList<string> ids)
    {
        var conta = _ligar.Conta();
        ConferirConta(conta);
        if (conta is not { TemConta: true, ContaId: { } contaId }) return new(null, FraseSemConta);
        if (!_ligar.Liberado()) return new(null, FraseSemInsignia);
        if (!_lido) return new(null, FraseLendo);
        var tem = Escolheveis;
        if (ids.Count > DestaqueMax || ids.Distinct().Count() != ids.Count || ids.Any(i => !tem.Contains(i))) return new(null, FraseSemInsignia);
        _destaque = ids.ToList();
        _geracao++; // uma leitura em voo traz o destaque antigo
        _destaquePedido = ids.ToList();
        if (!_destacando) _ = EnviarDestaqueAsync();
        return new(MontarFichario(contaId), null);
    }

    async Task EnviarDestaqueAsync()
    {
        var conta = _ligar.Conta();
        var daConta = _daConta;
        if (conta == null) return;
        int epoca = _epoca;
        _destacando = true;
        try
        {
            while (_destaquePedido is { } ids)
            {
                _destaquePedido = null;
                var r = await conta.DefinirDestaqueAsync(ids);
                if (_ligar.Encerrado() || daConta != _daConta) return;
                if (!r.Ok)
                {
                    _destaquePedido = null;
                    _geracao++;
                    _lido = false; _falhou = false; // relê: volta ao que o servidor guardou
                    await RelerDepoisDaFalhaAsync();
                    if (_ligar.Encerrado() || daConta != _daConta) return;
                    _nota = r.Falha switch
                    {
                        FalhaDoVisual.SemRede => "Sem conexão com o servidor. O destaque não foi salvo; tente de novo.",
                        FalhaDoVisual.Sessao => "Sua sessão expirou. Entre na conta de novo.",
                        FalhaDoVisual.ItemIndisponivel => "Essa insígnia não está mais na sua conta.",
                        _ => r.Texto ?? "O servidor não aceitou o destaque. Tente de novo em instantes.",
                    };
                    _notaDeErro = true;
                    _ligar.Avisar("eu", null);
                    return;
                }
                if (_destaquePedido == null) _destaque = r.Destaque ?? []; // o que o servidor guardou vale, se a pessoa não mexeu de novo no meio
            }
            _ligar.Avisar("eu", null);
        }
        finally { if (epoca == _epoca) _destacando = false; }
    }

    const string FraseSemTipo = "Esse tipo de fichário ainda não é seu. Escolha outro.";

    /// <summary>Capa, bolso, pingente ou fonte que a pessoa pode pôr: nulo (padrão), um livre, ou um que o <c>atelie</c> diz que ela tem. Sem Ateliê (relay antigo), só os livres de sempre.</summary>
    bool PodeVestir(string lugar, string? valor, bool livre = false) => valor == null || livre || _atelie?.Catalogo.Any(i => i.Id == $"{lugar}-{valor}" && i.Tem) == true;

    /// <summary>
    /// Spec 042, 7.9, <c>fichario.visual.definir</c>: grava o tipo, a cor e o nome do fichário da pessoa (o pedido TROCA tudo; nulo = padrão; tudo nulo limpa). A ponte já conferiu a forma e o nome; aqui confere se o tipo está liberado para a conta.
    /// Vale na hora (otimista) e vai ao servidor num pedido por vez, só o último; se o servidor recusar (ou for antigo e não tiver a rota), relê a conta, o visual volta ao que ele guardou e a nota diz o motivo. Devolve o fichário próprio como ficou.
    /// </summary>
    public ResultadoDaOrdem DefinirVisualDoFichario(VisualDoFichario? visual)
    {
        var conta = _ligar.Conta();
        ConferirConta(conta);
        if (conta is not { TemConta: true, ContaId: { } contaId }) return new(null, FraseSemConta);
        if (!_ligar.Liberado()) return new(null, FraseSemInsignia);
        if (!_lido) return new(null, FraseLendo);
        if (visual != null)
        {
            // o padrão escrito vale o mesmo que ausente nos campos do Ateliê
            if (EnfeitesConhecidos.EhPadrao("bolso", visual.Bolso)) visual = visual with { Bolso = null };
            if (EnfeitesConhecidos.EhPadrao("pingente", visual.Pingente)) visual = visual with { Pingente = null };
            if (EnfeitesConhecidos.EhPadrao("fonte", visual.Fonte)) visual = visual with { Fonte = null };
            if (!PodeVestir("capa", visual.Tipo, visual.Tipo != null && VisualDoFichario.TipoLivre(visual.Tipo)) || !PodeVestir("bolso", visual.Bolso) || !PodeVestir("pingente", visual.Pingente) || !PodeVestir("fonte", visual.Fonte))
                return new(null, FraseSemTipo);
        }
        visual = visual is { Vazio: false } ? visual : null;
        _ficharioVisual = visual;
        _geracao++; // uma leitura em voo traz o visual antigo
        _visualPedido = visual; _visualPendente = true;
        if (!_definindoVisual) _ = EnviarVisualDoFicharioAsync();
        return new(MontarFichario(contaId), null);
    }

    async Task EnviarVisualDoFicharioAsync()
    {
        var conta = _ligar.Conta();
        var daConta = _daConta;
        if (conta == null) return;
        int epoca = _epoca;
        _definindoVisual = true;
        try
        {
            while (_visualPendente)
            {
                var pedido = _visualPedido;
                _visualPendente = false; _visualPedido = null;
                var r = await conta.DefinirFicharioVisualAsync(pedido);
                if (_ligar.Encerrado() || daConta != _daConta) return;
                if (!r.Ok)
                {
                    _visualPendente = false; _visualPedido = null;
                    _geracao++;
                    _lido = false; _falhou = false; // relê: volta ao que o servidor guardou
                    await RelerDepoisDaFalhaAsync();
                    if (_ligar.Encerrado() || daConta != _daConta) return;
                    _nota = r.Falha switch
                    {
                        FalhaDoVisual.SemRede => "Sem conexão com o servidor. O fichário não foi salvo; tente de novo.",
                        FalhaDoVisual.Sessao => "Sua sessão expirou. Entre na conta de novo.",
                        _ => r.Texto ?? "O servidor não aceitou a escolha do fichário. Tente de novo em instantes.",
                    };
                    _notaDeErro = true;
                    _ligar.Avisar("eu", null);
                    return;
                }
                if (!_visualPendente) _ficharioVisual = r.FicharioVisual; // o que o servidor guardou vale, se a pessoa não mexeu de novo no meio
            }
            _ligar.Avisar("eu", null);
        }
        finally { if (epoca == _epoca) _definindoVisual = false; }
    }

    // ------------------------------------------------------------------ o Ateliê (spec 057)

    /// <summary>O Ateliê da conta (nulo = relay antigo ou conta sem ele). <see cref="_noAtelie"/>: ações em voo, para uma leitura antiga não passar por cima.</summary>
    AtelieDaConta? _atelie;
    SemaphoreSlim _filaDoAtelie = new(1, 1);
    int _noAtelie;
    /// <summary>A última leitura da conta trouxe o Ateliê (e a chave das insígnias segue ligada): a barra lateral usa para o NOVO. Só memória.</summary>
    public bool TemAtelie => _atelie != null && _ligar.Liberado();
    const string FraseSemAtelie = "O Ateliê ainda não está disponível para esta conta.";
    const string FrasePedidoDoAtelie = "Esse item não está no seu Ateliê. Abra o fichário de novo.";

    static IReadOnlyDictionary<string, int>? AcabamentosEmUso(AtelieDaConta? atelie, IEnumerable<string> minhas)
    {
        if (atelie == null) return null;
        var tem = minhas.ToHashSet(StringComparer.Ordinal);
        var d = atelie.Cartas.Where(c => c.Value.EmUso > 0 && tem.Contains(c.Key)).ToDictionary(c => c.Key, c => c.Value.EmUso, StringComparer.Ordinal);
        return d.Count > 0 ? d : null;
    }

    /// <summary>
    /// <c>atelie.acao</c>: confere o pedido contra o que a conta tem (lista fechada, item e insígnia existentes, posse) e manda ao servidor, que é quem decide saldo e posse, um pedido por vez. Recusa na hora volta como tarefa
    /// já concluída; a resposta do servidor avisa a página pelo <c>perfil.mudou</c>, e o erro traz a frase dele.
    /// </summary>
    public Task<ResultadoDoAtelie> FazerNoAtelie(PedidoDoAtelie p)
    {
        static Task<ResultadoDoAtelie> Nao(string frase) => Task.FromResult(new ResultadoDoAtelie(null, frase));
        var conta = _ligar.Conta();
        ConferirConta(conta);
        if (conta is not { TemConta: true }) return Nao(FraseSemConta);
        if (!_ligar.Liberado()) return Nao(FraseSemAtelie);
        if (!_lido) return Nao(FraseLendo);
        if (_atelie is not { } atelie) return Nao(FraseSemAtelie);
        var corpo = new JsonObject { ["acao"] = p.Acao };
        ItemDoAtelie? Item(string? id) => atelie.Catalogo.FirstOrDefault(i => i.Id == id);
        switch (p.Acao)
        {
            case "costurar":
                if (Item(p.Item) is not { Preco: not null, Tem: false }) return Nao(FrasePedidoDoAtelie);
                corpo["item"] = p.Item;
                break;
            case "reforcar":
                if (p.Insignia == null || !atelie.Cartas.TryGetValue(p.Insignia, out var carta) || carta.Reforco == null) return Nao(FrasePedidoDoAtelie);
                corpo["insignia"] = p.Insignia; corpo["passo"] = carta.Passo; // o relay recusa se a carta já avançou (o pedido anterior chegou, a resposta não)
                break;
            case "acabamento":
                if (p.Insignia == null || p.Valor is not { } valor || !atelie.Cartas.TryGetValue(p.Insignia, out var escada) || valor < 0 || valor > escada.Liberado) return Nao(FrasePedidoDoAtelie);
                corpo["insignia"] = p.Insignia; corpo["valor"] = valor;
                break;
            case "nome":
                foreach (var (lugar, v) in new[] { ("fonte", p.Fonte), ("efeito", p.Efeito), ("placa", p.Placa) })
                {
                    if (v == null || EnfeitesConhecidos.EhPadrao(lugar, v)) continue;
                    if (Item($"{lugar}-{v}") is not { Tem: true }) return Nao(FrasePedidoDoAtelie);
                }
                corpo["fonte"] = p.Fonte; corpo["efeito"] = p.Efeito; corpo["placa"] = p.Placa;
                break;
            case "vistos":
                if (p.Itens is not { Count: > 0 } itens || itens.Any(i => !atelie.Novos.Contains(i))) return Nao(FrasePedidoDoAtelie);
                corpo["itens"] = new JsonArray(itens.Select(i => (JsonNode?)JsonValue.Create(i)).ToArray());
                break;
            default:
                return Nao(FrasePedidoDoAtelie);
        }
        return EnviarAoAtelieAsync(conta, corpo);
    }

    async Task<ResultadoDoAtelie> EnviarAoAtelieAsync(IContaDoPerfil conta, JsonObject corpo)
    {
        var daConta = _daConta;
        int epoca = _epoca;
        var fila = _filaDoAtelie;
        _noAtelie++;
        _geracao++; // uma leitura em voo é de antes desta ação
        bool semResposta = false;
        try
        {
            await fila.WaitAsync();
            ResultadoAtelie r;
            try { r = await conta.FazerNoAtelieAsync(corpo); }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Log.Info($"Perfil web: o pedido do Ateliê falhou ({e.GetType().Name}).");
                r = new ResultadoAtelie(FalhaDoVisual.Outra);
            }
            finally { fila.Release(); }
            if (_ligar.Encerrado() || daConta != _daConta || epoca != _epoca) return new(null, FraseSemConta);
            if (!r.Ok || r.Atelie == null)
            {
                _lidoEm = default; // o que a tela mostra pode estar velho (saldo, posse): a próxima leitura refaz
                semResposta = r.Falha == FalhaDoVisual.SemRede; // também é o prazo estourado, com o servidor já tendo gravado: não dá para afirmar que nada mudou
                if (semResposta) _geracao++; // a leitura que saiu durante a ação pode ser de antes da gravação
                return new(null, semResposta ? "Sem resposta do servidor. Confira antes de tentar de novo." : r.Texto ?? "Não deu para fazer isso no Ateliê agora. Tente de novo em instantes.");
            }
            _atelie = r.Atelie;
            _geracao++;
            _ligar.Avisar("eu", null);
            ConferirNovas();
            return new(r.Atelie, null);
        }
        finally
        {
            if (epoca == _epoca) _noAtelie--;
            if (semResposta && epoca == _epoca) _ = RelerDepoisDoSilencioAsync(); // depois do decremento: senão a leitura não guardaria o Ateliê
        }
    }

    /// <summary>A ação do Ateliê ficou sem resposta: relê a conta já, para a tela mostrar o saldo e o passo de verdade. Como o <see cref="RelerDepoisDaFalhaAsync"/> (espera a leitura em voo), mas sem pôr a tela em "Lendo..." nem passar por cima de escolha a caminho.</summary>
    async Task RelerDepoisDoSilencioAsync()
    {
        var daConta = _daConta; int epoca = _epoca;
        for (int i = 0; i < 100 && _lendo; i++) await Task.Delay(50);
        if (daConta != _daConta || epoca != _epoca || _ligar.Encerrado()) return;
        try { await LerAsync(); }
        catch (Exception) { /* a próxima leitura periódica tenta de novo (_lidoEm já está zerado) */ }
    }

    /// <summary>A ordem guardada desta conta, só com os ids de <paramref name="tem"/> e sem repetir. O que vai à página usa <see cref="Escolheveis"/>; o que vai ao servidor usa <see cref="_itens"/> (ver <see cref="OrdemDaPosse"/>).</summary>
    IReadOnlyList<string> OrdemDaConta(string contaId, IEnumerable<string> tem)
    {
        var set = tem.ToHashSet(StringComparer.Ordinal);
        return (_ligar.OrdemDe?.Invoke(contaId) ?? []).Where(set.Contains).Distinct().Take(Ponte.TetoDaOrdem).ToList();
    }

    /// <summary>
    /// A ordem que SOBE para a conta: filtrada pela posse que o servidor disse (<see cref="_itens"/>), nunca pelo que este app sabe mostrar. <see cref="Escolheveis"/> depende do catálogo carregado (ao abrir vale a
    /// fonte embutida, com 2 insígnias, e o catálogo chega segundos depois ou, em live, nem chega): filtrar por ela mandaria a ordem cortada, ou vazia, e a resposta ainda cortaria a cópia local.
    /// </summary>
    IReadOnlyList<string> OrdemDaPosse(string contaId) => OrdemDaConta(contaId, _itens);

    /// <summary>
    /// A ordem que a página pediu (<paramref name="nova"/>) encaixada na ordem <paramref name="antiga"/> (já filtrada pela posse, <see cref="OrdemDaPosse"/>): cada lugar da antiga cujo id está em <paramref name="nova"/>
    /// é uma vaga, preenchida em sequência com os ids de <paramref name="nova"/>; quem ela não cita fica no MESMO lugar; o que sobrar vai no fim. A sequência relativa de <paramref name="nova"/> é sempre a pedida.
    /// A página manda sempre todas as que mostra, então id não citado é id que ela não mostrava. Não se pergunta a <see cref="Escolheveis"/> quem manter: o catálogo pode carregar entre a leitura da página e o arrasto,
    /// e uma insígnia recém-conhecida sumiria da ordem. As duas listas vêm sem repetir.
    /// </summary>
    internal static List<string> EncaixarNaOrdem(IReadOnlyList<string> antiga, IReadOnlyList<string> nova, int teto)
    {
        var citadas = nova.ToHashSet(StringComparer.Ordinal);
        var fila = new Queue<string>(nova);
        var saida = new List<string>();
        foreach (var id in antiga) saida.Add(citadas.Contains(id) ? fila.Dequeue() : id);
        saida.AddRange(fila);
        return saida.Take(teto).ToList();
    }

    /// <summary>
    /// F7b, <c>fichario.ordem</c>: guarda a ordem das insígnias da própria pessoa (só as que ela tem; as que a página não mostra ficam no lugar, <see cref="EncaixarNaOrdem"/>; lista vazia limpa) e devolve o fichário próprio como ficou. A cópia local é gravada e respondida na hora; se o servidor
    /// guarda a ordem na conta, ela fica pendente e vai em segundo plano (<see cref="EnviarOrdemAsync"/>).
    /// </summary>
    public ResultadoDaOrdem Ordenar(IReadOnlyList<string> ordem)
    {
        var conta = _ligar.Conta();
        ConferirConta(conta);
        if (conta is not { TemConta: true, ContaId: { } contaId }) return new(null, FraseSemConta);
        if (!_ligar.Liberado()) return new(null, FraseSemInsignia);
        if (!_lido) return new(null, FraseLendo);
        var tem = Escolheveis;
        var guardar = ordem.Count == 0 ? new List<string>() : EncaixarNaOrdem(OrdemDaPosse(contaId), ordem.Where(tem.Contains).Distinct().ToList(), Ponte.TetoDaOrdem); // a lista vazia de propósito limpa; qualquer outra nunca apaga o que a conta tem
        _ligar.GuardarOrdem?.Invoke(contaId, guardar);
        if (_ordemNaConta)
        {
            MarcarPendente(contaId, true);
            _geracao++; // uma leitura em voo ainda traz a ordem velha
            _ordemRecusada = false;
            PedirEnvioDaOrdem();
        }
        return new(MontarFichario(contaId), null);
    }

    // ------------------------------------------------------------------ a ordem do fichário na conta

    /// <summary>A última leitura boa trouxe o campo <c>ordem</c>: o servidor guarda a ordem desta conta.</summary>
    bool _ordemNaConta;
    /// <summary><see cref="_ordemPedida"/>: há um envio a fazer (só o último vale, e o que vai é a cópia local da hora). <see cref="_ordemRecusada"/>: o servidor já recusou um id uma vez e a releitura forçada já foi pedida.</summary>
    bool _ordemPedida, _enviandoOrdem, _ordemRecusada;
    /// <summary>Quando saiu o último envio (relógio monotônico do Windows), para o intervalo entre dois.</summary>
    long? _ordemEnviadaEm;
    readonly HashSet<string> _pendentesNaMemoria = new(StringComparer.Ordinal);

    bool Pendente(string contaId) => _ligar.OrdemPendente?.Invoke(contaId) ?? _pendentesNaMemoria.Contains(contaId);

    void MarcarPendente(string contaId, bool pendente)
    {
        if (pendente) _pendentesNaMemoria.Add(contaId); else _pendentesNaMemoria.Remove(contaId);
        _ligar.MarcarOrdemPendente?.Invoke(contaId, pendente);
    }

    void PedirEnvioDaOrdem()
    {
        _ordemPedida = true;
        if (!_enviandoOrdem) _ = EnviarOrdemAsync();
    }

    /// <summary>
    /// O que a leitura da conta diz sobre a ordem. Campo ausente (servidor antigo ou conta não liberada): nada muda. Com o campo: a mudança local ainda não confirmada vale mais e é reenviada; sem ela, a
    /// ordem da conta substitui a cópia local; e se a conta nunca guardou (<c>null</c>), a local, se houver, sobe (migração; sem pendência, porque a próxima leitura ainda vê <c>null</c>).
    /// Devolve se há o que enviar.
    /// </summary>
    bool ConferirOrdemDaConta(string? contaId, ResultadoVisual r)
    {
        _ordemNaConta = r.OrdemNaConta;
        if (!r.OrdemNaConta || contaId == null || _enviandoOrdem) return false; // o envio em voo já leva a cópia local
        if (Pendente(contaId)) return true;
        if (r.Ordem is not { } daConta) return OrdemDaPosse(contaId).Count > 0;
        if (!(_ligar.OrdemDe?.Invoke(contaId) ?? []).SequenceEqual(daConta)) _ligar.GuardarOrdem?.Invoke(contaId, daConta);
        return false;
    }

    /// <summary>
    /// Um pedido por vez, só o último: vai a cópia local com o que a conta tem agora (<see cref="OrdemDaPosse"/>). Falha não desfaz nada nem mostra nota: a ordem fica no PC, a pendência também, e a próxima leitura boa reenvia.
    /// </summary>
    async Task EnviarOrdemAsync()
    {
        var conta = _ligar.Conta();
        var daConta = _daConta;
        if (conta?.ContaId is not { } contaId) return;
        int epoca = _epoca;
        bool Trocou() => _ligar.Encerrado() || daConta != _daConta || epoca != _epoca;
        _enviandoOrdem = true;
        try
        {
            while (_ordemPedida)
            {
                if (_ordemEnviadaEm is { } ultimo && IntervaloEntreEnviosDaOrdem - TimeSpan.FromMilliseconds(Environment.TickCount64 - ultimo) is var falta && falta > TimeSpan.Zero)
                {
                    await Task.Delay(falta);
                    if (Trocou()) return;
                }
                _ordemPedida = false;
                var enviada = OrdemDaPosse(contaId);
                _ordemEnviadaEm = Environment.TickCount64;
                ResultadoVisual r;
                try { r = await conta.DefinirFicharioOrdemAsync(enviada); }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    Log.Info($"Perfil web: não deu para enviar a ordem do fichário ({e.GetType().Name}).");
                    r = new ResultadoVisual(FalhaDoVisual.Outra);
                }
                if (Trocou()) return;
                if (!r.Ok)
                {
                    _ordemPedida = false;
                    // algum id não é mais da conta: relê para reenviar filtrada. Uma vez só, senão recusa e releitura se chamariam sem parar; depois disso vale o ritmo das leituras de sempre
                    if (r.Falha == FalhaDoVisual.ItemIndisponivel && !_ordemRecusada) { _ordemRecusada = true; _lidoEm = default; }
                    return;
                }
                _geracao++; // uma leitura que saiu antes desta conclusão traz a ordem velha
                _ordemRecusada = false;
                if (_ordemPedida) continue; // a pessoa arrumou de novo no meio: vale a nova
                MarcarPendente(contaId, false);
                if (r.Ordem is not { } guardada) continue;
                var mostrada = OrdemDaConta(contaId, Escolheveis);
                if (!(_ligar.OrdemDe?.Invoke(contaId) ?? []).SequenceEqual(guardada)) _ligar.GuardarOrdem?.Invoke(contaId, guardada);
                if (!mostrada.SequenceEqual(OrdemDaConta(contaId, Escolheveis))) _ligar.Avisar("eu", null);
            }
        }
        finally { if (epoca == _epoca) _enviandoOrdem = false; }
    }

    /// <summary>
    /// <c>perfil.fichario</c>. Abrir o PRÓPRIO fichário relê a conta se a última leitura passou de <see cref="RelerNoFichario"/> (a ordem arrumada em outro aparelho aparece); depois de falha segue o prazo do
    /// <see cref="Obter"/>. Não há laço: a leitura avisa a página, que pede o fichário de novo e já acha a leitura fresca.
    /// </summary>
    public FicharioParaAPagina Fichario(string id)
    {
        var conta = _ligar.Conta();
        ConferirConta(conta);
        if (conta is { TemConta: true } && (id == conta.ContaId || id == "eu") && _lido && !_falhou && !_lendo && !_enviando && !_destacando && !_definindoVisual && _ligar.Agora() - _lidoEm > RelerNoFichario) _ = LerAsync();
        return MontarFichario(id);
    }

    /// <summary>O fichário com o que há, sem a releitura de quem abre: é o que as respostas de ordenar, destacar e do visual devolvem.</summary>
    FicharioParaAPagina MontarFichario(string id)
    {
        var conta = _ligar.Conta();
        ConferirConta(conta);
        if (conta is { TemConta: true } && (id == conta.ContaId || id == "eu"))
        {
            string meuId = conta.ContaId ?? id;
            var eu = Obter();
            bool pronto = _lido && _ligar.Liberado();
            var lista = pronto ? Escolheveis.Select(DaInsigniaPropria).ToList() : [];
            var atelie = pronto ? _atelie : null;
            return new(meuId, eu.Carregando, null, lista, eu.Eu.Insignia, eu.Eu.NivelConta, Eu: true,
                Ordem: pronto ? OrdemDaConta(meuId, lista.Select(i => i.Id).ToList()) : [], Faltando: pronto ? QueFaltam(_itens) : null,
                Destaque: pronto && _destaque.Where(d => lista.Any(i => i.Id == d)).ToList() is { Count: > 0 } meu ? meu : null, Visual: pronto ? _ficharioVisual : null, Novas: NovasParaAPagina(),
                Atelie: atelie, Acabamentos: AcabamentosEmUso(atelie, lista.Select(i => i.Id)));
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
        var minhas = _itens.ToHashSet(StringComparer.Ordinal); // a dica de uma secreta que o amigo tem só vai a quem a tem também: quem não tem ainda não pode saber que ela existe
        var insignias = (r.Insignias ?? []).Where(CatalogoDeInsignias.Conhece).Select(i => new InsigniaParaAPagina(i, CatalogoDeInsignias.Nome(i),
            RevelacaoDeInsignias.NomeDaRaridade(CatalogoDeInsignias.Raridade(i)), ArteParaAPagina.DaInsignia(i), r.Niveis != null && r.Niveis.TryGetValue(i, out int n) ? n : 0,
            r.Molduras != null && r.Molduras.TryGetValue(i, out int m) ? m : null, Dica: CatalogoDeInsignias.Secreta(i) && !minhas.Contains(i) ? null : CatalogoDeInsignias.Dica(i),
            Camadas: ArteParaAPagina.DaCarta(i)?.Camadas, Solo: ArteParaAPagina.DaCarta(i)?.Solo ?? false)).ToList();
        string? emUso = r.EmUso != null && CatalogoDeInsignias.Conhece(r.EmUso) ? r.EmUso : null;
        var destaque = (r.Destaque ?? []).Where(d => insignias.Any(i => i.Id == d)).Take(DestaqueMax).ToList(); // só o que ele tem e este app conhece; vazio = sem escolha (a página mostra as 3 de maior nível)
        var acabamentos = r.Acabamentos?.Where(a => insignias.Any(i => i.Id == a.Key)).ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal);
        return new(id, false, null, insignias, emUso, r.NivelConta ?? DoVisualDaSala(id)?.NivelConta, Destaque: destaque.Count > 0 ? destaque : null, Visual: r.Visual, Acabamentos: acabamentos is { Count: > 0 } ? acabamentos : null); // o amigo não leva "faltando" nem o Ateliê: a página só os usa no fichário da própria pessoa
    }

    /// <summary>
    /// T2, <c>insignia.carta</c>: o item que o motor Costura monta na carta em ênfase (nome, frase, raridade, manifesto e a <c>base</c> das camadas em <c>/insignia/&lt;id&gt;/</c>, servidas da memória pela casca).
    /// Nulo se o app não conhece a insígnia, se ela ainda é nova (a de uma conta que ainda não a virou: sem spoiler) ou se não tem insígnia interativa. Só lê o que já está na fonte: nada de rede.
    /// </summary>
    public JsonObject? Carta(string id, string? dono = null)
    {
        if (!CatalogoDeInsignias.Conhece(id) || RevelacaoDeInsignias.NovasConhecidas(_novas).Contains(id)) return null;
        if (!PodeVerACarta(id, dono)) return null; // uma secreta que nem esta conta nem o dono do fichário à vista têm não entrega nome, frase nem manifesto
        try
        {
            if (CatalogoDeInsignias.Insignia(id) is not { } dados || JsonNode.Parse(dados.ManifestoJson) is not { } manifesto) return null;
            return new JsonObject
            {
                ["id"] = id, ["nome"] = CatalogoDeInsignias.Nome(id), ["frase"] = CatalogoDeInsignias.Frase(id), ["raridade"] = RevelacaoDeInsignias.NomeDaRaridade(dados.Raridade),
                ["base"] = $"/insignia/{id}/", ["manifest"] = manifesto,
            };
        }
        catch (System.Text.Json.JsonException) { return null; } // manifesto ruim do pacote: a carta fica só com a imagem parada
    }

    /// <summary>Esta conta tem a insígnia? (a fonte de <see cref="ArtesDaCasca.Possui"/>: secreta que ela não tem não sai da casca.)</summary>
    public bool Tem(string id) => _itens.Contains(id, StringComparer.Ordinal);

    bool PodeVerACarta(string id, string? dono) => !CatalogoDeInsignias.Secreta(id) || Tem(id) || TemNoFichario(dono, id);

    /// <summary>O fichário já lido de <paramref name="dono"/> (um amigo) tem a insígnia? Uma secreta que o amigo tem aparece de verdade no fichário dele (abre em ênfase e dá zoom); a que ninguém dos dois tem, não.</summary>
    bool TemNoFichario(string? dono, string id) =>
        dono is { Length: > 0 } && _fichas.TryGetValue(dono, out var g) && g.Resultado is { Ok: true, Insignias: { } l } && l.Contains(id, StringComparer.Ordinal);

    /// <summary>
    /// A fonte de <see cref="ArtesDaCasca.Possui"/>: a conta tem a insígnia OU algum fichário de amigo já lido a tem. As camadas chegam sem dizer de quem é a carta; ficam abertas só ao que um fichário lido
    /// do relay confirma (a secreta que ninguém dos dois tem continua sem camada). O nome, a frase e o manifesto são mais estritos: só saem por <see cref="Carta"/>, com o dono.
    /// </summary>
    public bool PodeVerAArte(string id) =>
        Tem(id) || _fichas.Values.Any(g => g.Resultado is { Ok: true, Insignias: { } l } && l.Contains(id, StringComparer.Ordinal));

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

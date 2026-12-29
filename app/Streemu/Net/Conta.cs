using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Streemu.Util;

namespace Streemu.Net;

/// <summary>O que o servidor do grupo diz sobre contas (<c>GET /conta/config</c>). Desde a spec 022 a conta é sempre obrigatória: não há mais "sem contas" nem "opcional".</summary>
public enum EstadoServidor
{
    /// <summary>O servidor tem contas: sem conta não se usa grupo nem transmissão.</summary>
    Obrigatoria,
    /// <summary>Não deu para perguntar (sem internet, servidor fora, 503). Nunca vira um modo sem conta: o app avisa e pergunta de novo.</summary>
    Indisponivel,
}

/// <summary>Resultado de uma operação de conta. <see cref="Texto"/> é em português, diz a próxima ação e NUNCA leva token, segredo, verificador nem código.</summary>
public sealed record ResultadoConta(bool Ok, string? Erro = null, string? Texto = null);

public sealed record ResultadoEntrada(bool Ok, string? Url, string? Texto);

/// <summary>Por que a leitura ou a escolha da insígnia e da cor (spec 042, 4.3) não deu certo; cada motivo pede um texto e uma ação diferentes na tela.</summary>
public enum FalhaDoVisual
{
    /// <summary>Deu certo.</summary>
    Nenhuma,
    /// <summary>Sem rede, servidor fora ou token vencido sem como renovar: a escolha não foi salva, mas a conta continua valendo.</summary>
    SemRede,
    /// <summary>O servidor não reconhece mais a sessão (401 depois de renovar).</summary>
    Sessao,
    /// <summary>403: o item não está (mais) na conta. A tela relê a lista.</summary>
    ItemIndisponivel,
    /// <summary>404: o servidor publicado ainda não tem a rota (o app sai antes do relay).</summary>
    SemRota,
    /// <summary>Qualquer outra resposta (400, 429, 500, corpo que não é o combinado).</summary>
    Outra,
}

/// <summary>
/// O que a conta tem e o que ela escolheu mostrar (<c>GET /conta/insignia</c>). <see cref="Esconder"/> guarda a insígnia mas não a mostra.
/// <see cref="Insignias07"/>: o servidor liberou as insígnias da 0.7.0 para esta conta (campo <c>insignias07</c>; ausente = falso).
/// </summary>
public sealed record EstadoDoVisual(IReadOnlyList<string> Itens, string? Insignia, string? Cor, bool Esconder, bool Insignias07 = false);

/// <summary>A interface nova da conta (spec 053, 4.2): <see cref="Convite"/> = o servidor convida: a pessoa ainda não escolheu, ou recusou antes da rodada em vigor (4.11, aí com <see cref="Escolheu"/>); <see cref="Aceita"/> = a escolha gravada na conta (vale em qualquer PC).</summary>
public readonly record struct InterfaceNovaDaConta(bool Convite, bool Aceita, bool Escolheu = false); // Escolheu: há escolha gravada (até a recusa), para a opção de religar não sumir

/// <summary>
/// Resultado de ler (<c>Itens</c> vem preenchido) ou escolher (<c>Itens</c> nulo) o visual. Em caso de falha, <see cref="Texto"/> é em português e nunca leva token.
/// <see cref="InterfaceWeb"/>: a chave por conta da interface web (spec 048; campo <c>interfaceWeb</c>, lido como o <c>insignias07</c>; ausente = falso). O Worker passa a mandar o campo quando o PR #572 entrar e for publicado (lista INTERFACE_WEB_TESTADORES); até lá só a variável liga, e servidor sem o campo = falso.
/// <see cref="Novas"/> são as insígnias que a conta recebeu e a pessoa ainda não viu virar (spec 042, 14); nulo = a resposta não trouxe o campo (servidor antigo, ou nenhuma nova).
/// Os cinco últimos são do Perfil da interface web (spec 048, F7) e todos tolerantes: <see cref="Niveis"/> (insígnia → nível da moldura, de <c>niveis</c>), <see cref="NivelConta"/> e <see cref="FracaoConta"/> (0 a 1),
/// <see cref="Copias"/> (quantas vezes a conta ganhou cada insígnia) e <see cref="Molduras"/> (insígnia → moldura que a pessoa escolheu mostrar; ausente na insígnia = acompanha o nível). Servidor sem o campo = nulo.
/// <see cref="Desde"/> (fichário web; campo <c>desde</c>, insígnia → quando a conta a ganhou, em UTC) também é tolerante: relay que ainda não o manda = nulo.
/// <see cref="Progresso"/> (barra de XP; campo <c>xp_conta</c>) só vem na leitura (GET) e só para a conta liberada; servidor antigo ou conta sem a chave = nulo (a barra não aparece).
/// <see cref="Destaque"/> (spec 042, 7.8; campo <c>destaque</c>): as até 3 insígnias que a pessoa pôs em destaque, na ordem; nulo = servidor sem o campo ou sem escolha (o cartão mostra as 3 de maior nível).
/// <see cref="FicharioVisual"/> (spec 042, 7.9; campo <c>visual</c>): tipo, cor e nome do fichário que a pessoa escolheu; nulo = servidor sem o campo ou sem escolha (couro, a cor do tema, sem nome).
/// <see cref="InterfaceNova"/> (spec 053, 4.2; campo <c>interfaceNova</c>): o convite da interface nova e a escolha da conta; campo ausente ou torto = <c>default</c> (sem convite e não aceita). Também vem na resposta de <c>POST /conta/interface</c>.
/// <see cref="OrdemNaConta"/> e <see cref="Ordem"/> (campo <c>ordem</c>, a ordem do fichário): ausente = <c>false</c> (servidor antigo ou conta não liberada); <c>null</c> = <c>true</c> e nulo (a conta nunca guardou); lista, até vazia = a ordem da conta. Também vem na resposta de <c>POST /conta/fichario-ordem</c>.
/// </summary>
public sealed record ResultadoVisual(FalhaDoVisual Falha, string? Texto = null, IReadOnlyList<string>? Itens = null, string? Insignia = null, string? Cor = null, bool Esconder = false, bool Insignias07 = false, IReadOnlyList<string>? Novas = null, bool InterfaceWeb = false,
    IReadOnlyDictionary<string, int>? Niveis = null, int? NivelConta = null, double? FracaoConta = null, IReadOnlyDictionary<string, int>? Copias = null, IReadOnlyDictionary<string, int>? Molduras = null,
    IReadOnlyDictionary<string, DateTimeOffset>? Desde = null, ProgressoDeNivel? Progresso = null, IReadOnlyList<string>? Destaque = null, VisualDoFichario? FicharioVisual = null,
    InterfaceNovaDaConta InterfaceNova = default, bool Navegador = false, AtelieDaConta? Atelie = null,
    bool OrdemNaConta = false, IReadOnlyList<string>? Ordem = null)
{
    public bool Ok => Falha == FalhaDoVisual.Nenhuma;
}

/// <summary>
/// O fichário de uma conta como os outros o veem (<c>GET /conta/&lt;id&gt;/fichario</c>, spec 043, 7.1): as insígnias que ela tem, a que está em uso, o nível da moldura de cada uma (<c>niveis</c>),
/// o nível da conta (<c>nc</c>) e a moldura que ela mostra por insígnia (<c>mol</c>). Os três últimos são novos no servidor (spec 048, F7): ausentes = nulo, e o cartão mostra só o que veio.
/// </summary>
public sealed record ResultadoFichario(FalhaDoVisual Falha, string? Texto = null, IReadOnlyList<string>? Insignias = null, string? EmUso = null,
    IReadOnlyDictionary<string, int>? Niveis = null, int? NivelConta = null, IReadOnlyDictionary<string, int>? Molduras = null, IReadOnlyList<string>? Destaque = null, VisualDoFichario? Visual = null,
    IReadOnlyDictionary<string, int>? Acabamentos = null)
{
    public bool Ok => Falha == FalhaDoVisual.Nenhuma;
}

/// <summary>O que a página do site faz em nome do app, com a conta já entrada (plano 019, etapa 6). O pedido sai preso à conta.</summary>
public enum AcaoConta
{
    /// <summary>Ligar o Google a uma conta de e-mail e senha.</summary>
    Vincular,
    /// <summary>Encerrar a sessão de todos os outros dispositivos. Este continua entrado.</summary>
    SairDeTodos,
    /// <summary>Apagar a conta: o servidor apaga os dados do Streemu e a página apaga o login no Firebase.</summary>
    Excluir,
}

public enum EstadoSessao
{
    /// <summary>Nunca entrou (ou saiu).</summary>
    SemConta,
    /// <summary>Sessão renovada.</summary>
    Ok,
    /// <summary>O servidor não reconhece mais esta sessão (conta ou dispositivo encerrado, segredo que não abre): as credenciais locais foram apagadas.</summary>
    Encerrada,
    /// <summary>Sem rede ou servidor fora: a credencial FICA e usa o token que tiver até vencer.</summary>
    SemRede,
}

/// <summary>
/// Conta Streemu no app (spec 019, etapa 5): entrar pelo navegador, guardar a sessão, renovar o token de acesso e sair. Não depende de tela
/// nem de <c>MainForm</c>. O segredo do dispositivo é gerado aqui e vai para o estado (cifrado pelo <see cref="Cofre"/>) ANTES de o servidor
/// conhecê-lo, e o <c>retirar</c> é idempotente por ele: se a resposta se perder, nada fica de fora. O verificador fica só em memória.
/// Nenhuma exceção sai daqui; nenhum texto de erro leva segredo.
/// </summary>
public sealed partial class Conta : IDisposable
{
    public const string FraseSessaoEncerrada = "Sua sessão foi encerrada. Entre de novo.";
    const int RenovarFaltando = 600; // renova quando faltam menos de 10 minutos

    readonly string _servidor;
    volatile string? _site;
    readonly AppState _estado;
    readonly Action _salvar;
    readonly Func<DateTimeOffset> _agora;
    readonly HttpClient _http;
    readonly HttpClient _httpFoto; // a foto (até 5 MB, ContaFoto.cs) precisa de mais que os 15 s das outras chamadas
    readonly SemaphoreSlim _renovando = new(1, 1);
    readonly object _gate = new();

    string? _verificador;
    string? _pedido;
    // pedido de uma ação da etapa 6 (vincular, sair de todos, excluir): separado do de entrada, que pode estar aberto ao mesmo tempo
    string? _acaoVerificador, _acaoPedido;
    AcaoConta _acaoAtual;
    string? _acesso;
    long _acessoExpira;
    string? _bilhete;
    DateTimeOffset _proximaTentativa = DateTimeOffset.MinValue;
    TimeSpan _espera = TimeSpan.FromSeconds(5);

    /// <param name="servidor">https://... do Worker do grupo.</param>
    /// <param name="salvar">Grava o estado (nos testes, não faz nada).</param>
    public Conta(string servidor, AppState estado, Action salvar, HttpMessageHandler? handler = null, Func<DateTimeOffset>? agora = null)
    {
        _servidor = servidor.TrimEnd('/');
        _estado = estado; _salvar = salvar;
        _agora = agora ?? (() => DateTimeOffset.UtcNow);
        _http = handler == null ? new HttpClient { Timeout = TimeSpan.FromSeconds(15) } : new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(15) };
        _httpFoto = handler == null ? new HttpClient { Timeout = TimeSpan.FromSeconds(120) } : new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(120) };
    }

    // ------------------------------------------------------------------ o que o app sabe

    public bool TemConta => !string.IsNullOrEmpty(_estado.DispositivoId) && !string.IsNullOrEmpty(_estado.ContaSegredoProtegido);
    public string? ContaId => _estado.ContaId;
    public string? Metodo => _estado.ContaMetodo;
    /// <summary>O nome da conta, igual em todos os aparelhos (spec 027). Nulo = a conta ainda não tem nome (ou o servidor é antigo e não manda o campo).</summary>
    public string? Nome => _estado.ContaNome;
    /// <summary>O servidor já respondeu com o campo <c>nome</c> nesta execução. Sem isso, <c>Nome == null</c> não quer dizer "conta sem nome": servidor antigo nunca manda o campo.</summary>
    public bool NomeConhecido => _nomeConhecido;
    volatile bool _nomeConhecido;
    /// <summary>Quando o nome foi dado pelo servidor ou por uma troca minha. A sala pode demorar a difundir o nome novo: até lá o nome dela não vale como novidade.</summary>
    public DateTimeOffset NomeDesde { get; private set; } = DateTimeOffset.MinValue;
    /// <summary>O renovar trouxe um nome para uma conta que não tinha (o servidor adotou o apelido na migração): a tela avisa uma vez. Argumento = o nome.</summary>
    public event Action<string>? NomeAdotadoNaMigracao;
    /// <summary>Esta conta já ligou um Google (neste PC). O servidor não guarda isso: a tela só usa para esconder o botão de vincular.</summary>
    public bool GoogleVinculado => _estado.ContaGoogleVinculado;
    public IReadOnlyList<GrupoSalvo> Grupos => _estado.Grupos;
    /// <summary>Bilhete do dia (diagnóstico anônimo). Nulo antes do primeiro login ou renovação.</summary>
    public string? Bilhete { get { lock (_gate) return _bilhete; } }
    /// <summary>Avisa a tela quando a conta, o método ou os grupos mudam.</summary>
    public event Action? Changed;

    // ------------------------------------------------------------------ servidor

    /// <summary>Pergunta o que o servidor faz com contas. Qualquer coisa diferente de um 200 com <c>contas: true</c> (Worker fora, 503 sem CONTA_SEGREDO) é "indisponível".</summary>
    public async Task<(EstadoServidor Estado, bool Codigo)> ConfigAsync()
    {
        var r = await ChamarAsync(HttpMethod.Get, "/conta/config", null, null);
        if (r.SemRede || r.Status != HttpStatusCode.OK || r.Json?["contas"]?.GetValue<bool>() != true) return (EstadoServidor.Indisponivel, true);
        bool codigo = r.Json["codigo"]?.GetValue<bool>() ?? true;
        // o endereço do site (www.streemu.com.br) para o link de convite; só https, só a origem. Sem ele, o link usa o próprio servidor do grupo.
        _site = Uri.TryCreate(r.Json["site"]?.GetValue<string>(), UriKind.Absolute, out var site) && site.Scheme == Uri.UriSchemeHttps
            ? site.GetLeftPart(UriPartial.Authority) : null;
        _linkDaLive = r.Json["link_live"] is JsonValue ligado && ligado.TryGetValue(out bool sim) && sim; // spec 059: ContaLinkLive.cs
        return (EstadoServidor.Obrigatoria, codigo); // o campo "obrigatoria" do servidor é ignorado: a conta é sempre obrigatória
    }

    /// <summary>Começa a entrada: gera verificador e segredo, guarda o segredo, cria o pedido e devolve o endereço da página (quem chama abre o navegador).</summary>
    public async Task<ResultadoEntrada> IniciarEntradaAsync()
    {
        var verificador = Base64Url(RandomNumberGenerator.GetBytes(32));
        var segredo = Base64Url(RandomNumberGenerator.GetBytes(32));
        var desafio = Base64Url(SHA256.HashData(Encoding.UTF8.GetBytes(verificador)));
        var r = await ChamarAsync(HttpMethod.Post, "/conta/login/iniciar", ComIds(new JsonObject { ["desafio"] = desafio, ["acao"] = "entrar" }), null);
        if (r.SemRede) return new(false, null, TextoSemRede);
        if (r.Status != HttpStatusCode.OK || r.Json?["pedido"]?.GetValue<string>() is not string pedido)
            return new(false, null, TextoDe(r, "O servidor não aceitou começar o login. Tente de novo em instantes."));
        lock (_gate) { _verificador = verificador; _pedido = pedido; }
        // o segredo vai para o estado ANTES de o servidor conhecê-lo; o DispositivoId só vem no retirar, então GarantirAsync ainda não o usa
        _estado.ContaSegredoProtegido = Cofre.Proteger(segredo);
        if (_estado.ContaSegredoProtegido == null) return new(false, null, "Não consegui guardar a sessão neste PC (o Windows não deixou proteger o segredo). Tente de novo.");
        _salvar();
        return new(true, $"{_servidor}/entrar?pedido={pedido}", null);
    }

    /// <summary>Termina a entrada com o código de 6 dígitos que a página mostrou. Aceita espaços e hífens.</summary>
    public async Task<ResultadoConta> ConcluirEntradaAsync(string codigo, string apelido)
    {
        string? verificador, pedido;
        lock (_gate) { verificador = _verificador; pedido = _pedido; }
        var segredo = Cofre.Abrir(_estado.ContaSegredoProtegido);
        if (verificador == null || pedido == null || segredo == null)
            return new(false, "pedido_vencido", "Este pedido de login não existe mais. Clique em Entrar de novo.");
        var limpo = new string((codigo ?? "").Where(char.IsDigit).ToArray());
        if (limpo.Length != 6) return new(false, "codigo_errado", "O código tem 6 dígitos. Confira o que apareceu no navegador.");
        var corpo = new JsonObject { ["pedido"] = pedido, ["verificador"] = verificador, ["codigo"] = limpo, ["segredo"] = segredo, ["apelido"] = apelido ?? "" };
        var r = await ChamarAsync(HttpMethod.Post, "/conta/login/retirar", corpo, null);
        if (r.SemRede) return new(false, "sem_rede", TextoSemRede);
        if (r.Status != HttpStatusCode.OK || r.Json?["dispositivo"]?.GetValue<string>() is not string disp)
        {
            // pedido que acabou ou foi usado não tem mais o que tentar
            var erro = r.Json?["erro"]?.GetValue<string>();
            if (erro is "pedido_vencido" or "pedido_usado" or "muitas_tentativas") lock (_gate) { _verificador = null; _pedido = null; }
            return new(false, erro ?? "erro", TextoDe(r, "O servidor não aceitou o código. Tente de novo."));
        }
        lock (_gate) { _verificador = null; _pedido = null; }
        _estado.ContaId = r.Json["conta"]?.GetValue<string>();
        _estado.DispositivoId = disp;
        _estado.ContaMetodo = r.Json["metodo"]?.GetValue<string>();
        GuardarSessao(r.Json);
        LerNome(r.Json);
        _salvar();
        Changed?.Invoke();
        return new(true);
    }

    /// <summary>Na abertura: se há sessão, renova. Sessão que o servidor não reconhece apaga as credenciais locais.</summary>
    public async Task<EstadoSessao> GarantirAsync()
    {
        if (!TemConta) return EstadoSessao.SemConta;
        var r = await RenovarAsync();
        return r;
    }

    /// <summary>Token de acesso válido, renovando sozinho quando faltam menos de 10 minutos (ou com <paramref name="forcar"/> depois de um 401).
    /// Sem rede devolve o que tem enquanto não venceu; nunca apaga a credencial por falta de rede. Nulo = sem conta ou token vencido sem rede.</summary>
    public async Task<string?> AcessoAsync(bool forcar = false)
    {
        if (!TemConta) return null;
        long agoraS = _agora().ToUnixTimeSeconds();
        string? atual; long expira;
        lock (_gate) { atual = _acesso; expira = _acessoExpira; }
        if (!forcar && atual != null && expira - agoraS > RenovarFaltando) return atual;
        if (_agora() >= _proximaTentativa || forcar || atual == null) await RenovarAsync();
        lock (_gate) return _acesso != null && _acessoExpira > _agora().ToUnixTimeSeconds() ? _acesso : null;
    }

    async Task<EstadoSessao> RenovarAsync()
    {
        await _renovando.WaitAsync();
        try
        {
            var segredo = Cofre.Abrir(_estado.ContaSegredoProtegido);
            if (segredo == null || string.IsNullOrEmpty(_estado.DispositivoId)) { Apagar(); return EstadoSessao.Encerrada; }
            // o apelido só vai enquanto a conta não tem nome: o servidor o adota na migração (spec 027, seção 5). Com nome, ele vale mais que qualquer apelido local.
            var corpo = new JsonObject { ["dispositivo"] = _estado.DispositivoId, ["segredo"] = segredo, ["apelido"] = _estado.ContaNome == null ? ApelidoAtual?.Invoke() ?? "" : "" };
            var r = await ChamarAsync(HttpMethod.Post, "/conta/renovar", ComIds(corpo), null);
            if (r.SemRede)
            {
                // espera crescente; a credencial fica
                _proximaTentativa = _agora() + _espera;
                _espera = TimeSpan.FromSeconds(Math.Min(300, _espera.TotalSeconds * 2));
                return EstadoSessao.SemRede;
            }
            if (r.Status == HttpStatusCode.OK && r.Json?["acesso"] != null)
            {
                _espera = TimeSpan.FromSeconds(5); _proximaTentativa = DateTimeOffset.MinValue;
                _estado.ContaId = r.Json["conta"]?.GetValue<string>() ?? _estado.ContaId;
                GuardarSessao(r.Json);
                var (antes, depois) = LerNome(r.Json);
                _salvar();
                Changed?.Invoke();
                if (antes == null && depois != null) NomeAdotadoNaMigracao?.Invoke(depois);
                return EstadoSessao.Ok;
            }
            if (r.Json?["erro"]?.GetValue<string>() == "conta_invalida") { Apagar(); return EstadoSessao.Encerrada; }
            // outro erro do servidor (500, 429...): não apaga nada, tenta de novo mais tarde
            _proximaTentativa = _agora() + _espera;
            _espera = TimeSpan.FromSeconds(Math.Min(300, _espera.TotalSeconds * 2));
            return EstadoSessao.SemRede;
        }
        finally { _renovando.Release(); }
    }

    /// <summary>
    /// Quem dá os ids deste aparelho (spec 029, seção 8.2): <c>pc</c> e <c>hw</c>, hashes de 16 hex com prefixo próprio da conta (não cruzam com os da telemetria).
    /// Chamado a cada login e renovação, então tem que ser instantâneo (só devolve o que já está em memória; o <c>hw</c> vem do WMI em segundo plano e
    /// fica nulo até ficar pronto). Sem o delegado, nenhum id vai. Não grava nada e não vai a log nem a telemetria.
    /// </summary>
    public Func<(string? Pc, string? Hw)>? IdsDoAparelho { get; set; }

    /// <summary>Acrescenta <c>pc</c> e <c>hw</c> ao corpo. Campo que não existe fica de fora (nem nulo, nem texto vazio); fora de 16 hex minúsculos também.</summary>
    JsonObject ComIds(JsonObject corpo)
    {
        (string? pc, string? hw) = IdsDoAparelho?.Invoke() ?? default;
        if (IdValido(pc)) corpo["pc"] = pc;
        if (IdValido(hw)) corpo["hw"] = hw;
        return corpo;
    }

    static bool IdValido(string? id) => id is { Length: 16 } && id.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    /// <summary>Quem dá o apelido salvo de antes da spec 027 (o servidor o adota como nome se a conta ainda não tem). Só é lido enquanto a conta não tem nome. Opcional.</summary>
    public Func<string>? ApelidoAtual { get; set; }

    /// <summary>Sai deste PC: apaga o que é local mesmo se o servidor não responder. <c>Ok</c> falso com texto = a sessão pode continuar valendo no servidor.</summary>
    public async Task<ResultadoConta> SairAsync()
    {
        var segredo = Cofre.Abrir(_estado.ContaSegredoProtegido);
        var disp = _estado.DispositivoId;
        ChamadaResultado? r = null;
        if (segredo != null && !string.IsNullOrEmpty(disp))
            r = await ChamarAsync(HttpMethod.Post, "/conta/sair", new JsonObject { ["dispositivo"] = disp, ["segredo"] = segredo }, null);
        Apagar();
        if (r == null || r.Status == HttpStatusCode.OK) return new(true);
        return new(false, "servidor_fora", "Saí deste PC, mas o servidor não respondeu: a sessão pode continuar valendo lá até vencer. Para encerrar de vez, entre de novo e saia com internet.");
    }

    // ------------------------------------------------------------------ nome da conta (spec 027)

    /// <summary>Troca o nome da conta (<c>POST /conta/nome</c>): vale em todos os aparelhos e grupos. Só muda o que o app guarda quando o servidor responde 200;
    /// sem rede, ou com erro, nada muda e <see cref="ResultadoConta.Texto"/> diz o motivo em português. 401 renova o token e tenta uma vez mais.</summary>
    public async Task<ResultadoConta> MudarNomeAsync(string nome)
    {
        var limpo = (nome ?? "").Trim();
        if (limpo.Length == 0) return new(false, "nome_invalido", "Escreva um nome para a conta.");
        var corpo = new JsonObject { ["nome"] = limpo };
        ChamadaResultado? r = null;
        bool tinhaConta = TemConta;
        for (int tentativa = 0; tentativa < 2; tentativa++)
        {
            var token = await AcessoAsync(forcar: tentativa == 1);
            if (token == null) return new(false, "sem_sessao", TemConta ? TextoSemRede : tinhaConta ? FraseSessaoEncerrada : "Entre na sua conta primeiro.");
            r = await ChamarAsync(HttpMethod.Post, "/conta/nome", corpo, token);
            if (r.SemRede) return new(false, "sem_rede", TextoSemRede);
            if (r.Status != HttpStatusCode.Unauthorized) break;
        }
        if (r!.Status == HttpStatusCode.OK && r.Json?["nome"]?.GetValue<string>() is { Length: > 0 } novo)
        {
            _estado.ContaNome = novo; _nomeConhecido = true; NomeDesde = _agora();
            _salvar();
            Changed?.Invoke();
            return new(true);
        }
        var erro = r.Json?["erro"]?.GetValue<string>();
        if (erro == "conta_invalida") { Apagar(); return new(false, erro, FraseSessaoEncerrada); }
        return new(false, erro ?? "erro", TextoDe(r, "O servidor não aceitou o nome. Tente de novo em instantes."));
    }

    /// <summary>A sala difundiu outro nome para a minha conta (troca feita em outro aparelho). Só vale se a conta já tem nome (senão o apelido da sala é o do <c>ola</c>,
    /// não o da conta) e se a troca minha não é recente (a sala pode ainda difundir o nome antigo). Devolve verdadeiro se mudou.</summary>
    public bool AdotarNomeDaSala(string nome)
    {
        var limpo = (nome ?? "").Trim();
        if (limpo.Length == 0 || _estado.ContaNome == null || limpo == _estado.ContaNome || _agora() - NomeDesde < TimeSpan.FromSeconds(15)) return false;
        _estado.ContaNome = limpo; NomeDesde = _agora();
        _salvar();
        Changed?.Invoke();
        return true;
    }

    // ------------------------------------------------------------------ insígnia e cor do nome (spec 042, 4.3)

    /// <summary>Lê o que a conta tem e o que está escolhido (<c>GET /conta/insignia</c>). Nada é guardado aqui: a tela guarda em memória.</summary>
    public Task<ResultadoVisual> ObterVisualAsync() => ChamarVisualAsync(HttpMethod.Get, null);

    /// <summary>
    /// Grava a escolha (<c>POST /conta/insignia</c>): o <paramref name="corpo"/> leva só os campos que mudam (<c>insignia</c>, <c>cor</c>, <c>esconder</c>; ver <c>EscolhaDeVisual.CorpoDoPost</c>).
    /// A resposta traz o que o servidor guardou, que é o que vale.
    /// </summary>
    /// <param name="corpo">Os campos que mudam (<c>insignia</c>, <c>cor</c>, <c>esconder</c>).</param>
    /// <param name="moldura">Só com <paramref name="molduraDe"/> (spec 042, 7.6; interface web, F7): o nível da moldura que a pessoa quer mostrar naquela insígnia, 0 = sem moldura e <c>null</c> = acompanhar o nível.</param>
    /// <param name="molduraDe">A insígnia a que a moldura se aplica (vai em <c>moldura_de</c>). Nulo = a escolha não mexe em moldura e <paramref name="moldura"/> é ignorada.</param>
    public Task<ResultadoVisual> EscolherVisualAsync(JsonObject corpo, int? moldura = null, string? molduraDe = null)
    {
        if (molduraDe != null)
        {
            corpo["moldura_de"] = molduraDe;
            corpo["moldura"] = moldura == null ? null : JsonValue.Create(Math.Max(0, moldura.Value));
        }
        return ChamarVisualAsync(HttpMethod.Post, corpo);
    }

    /// <summary>
    /// Grava o destaque (<c>POST /conta/destaque</c>, spec 042, 7.8): até 3 ids de insígnia da conta, na ordem; lista vazia limpa. A resposta traz o que o servidor guardou em <see cref="ResultadoVisual.Destaque"/>.
    /// Servidor sem a rota (404) = <see cref="FalhaDoVisual.SemRota"/>; insígnia que a conta não tem (403) = <see cref="FalhaDoVisual.ItemIndisponivel"/>.
    /// </summary>
    public Task<ResultadoVisual> DefinirDestaqueAsync(IEnumerable<string> ids) =>
        ChamarVisualAsync(HttpMethod.Post, new JsonObject { ["insignias"] = new JsonArray(ids.Select(id => (JsonNode?)JsonValue.Create(id)).ToArray()) }, "/conta/destaque");

    /// <summary>
    /// O fichário de uma conta do grupo (<c>GET /conta/&lt;id&gt;/fichario</c>, spec 043, 7.1; vale a própria conta ou uma de um grupo em comum). Um id que não tem a forma de conta (<c>c-</c> e 12 letras minúsculas ou números)
    /// nunca vai ao servidor. Nada é guardado aqui. Os campos novos (<c>niveis</c>, <c>nc</c>, <c>mol</c>) são lidos com tolerância: servidor sem eles devolve o resultado só com as insígnias.
    /// </summary>
    public async Task<ResultadoFichario> ObterFicharioAsync(string contaId)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(contaId ?? "", "^c-[a-z0-9]{12}$")) return new(FalhaDoVisual.Outra, "Não achei o fichário dessa pessoa.");
        ChamadaResultado? r = null;
        bool tinhaConta = TemConta;
        for (int tentativa = 0; tentativa < 2; tentativa++)
        {
            var token = await AcessoAsync(forcar: tentativa == 1);
            if (token == null)
                return TemConta ? new(FalhaDoVisual.SemRede, TextoSemRede) : new(FalhaDoVisual.Sessao, tinhaConta ? FraseSessaoEncerrada : "Entre na sua conta primeiro.");
            r = await ChamarAsync(HttpMethod.Get, $"/conta/{contaId}/fichario", null, token);
            if (r.SemRede) return new(FalhaDoVisual.SemRede, TextoSemRede);
            if (r.Status != HttpStatusCode.Unauthorized) break;
        }
        if (r!.Status == HttpStatusCode.OK && r.Json is { } j && j["insignias"] is JsonArray lista)
            return FicharioDoJson(j, lista);
        if (r.Status == HttpStatusCode.Unauthorized) return new(FalhaDoVisual.Sessao, FraseSessaoEncerrada);
        if (r.Status == HttpStatusCode.Forbidden || r.Status == HttpStatusCode.NotFound) return new(FalhaDoVisual.SemRota, "O fichário dessa pessoa não está disponível agora.");
        return new(FalhaDoVisual.Outra, "O servidor não respondeu como esperado. Tente de novo em instantes.");
    }

    /// <summary>
    /// Avisa o servidor de que a pessoa viu virar essas insígnias (<c>POST /conta/insignia/vista</c>, corpo <c>{itens:[...]}</c>); a resposta traz o que ainda é novo (<see cref="ResultadoVisual.Novas"/>).
    /// Falha (rede, servidor sem a rota) devolve o resultado com o motivo: quem chama só registra no log e a insígnia continua nova até o próximo aviso que der certo.
    /// </summary>
    public Task<ResultadoVisual> MarcarInsigniasVistasAsync(IEnumerable<string> ids) =>
        ChamarVisualAsync(HttpMethod.Post, new JsonObject { ["itens"] = new JsonArray(ids.Select(id => (JsonNode?)JsonValue.Create(id)).ToArray()) }, "/conta/insignia/vista");

    /// <summary>No molde do <see cref="MudarNomeAsync"/>: renova o token e tenta de novo uma vez no 401; falha de rede já vem como resultado do <see cref="ChamarAsync"/>.</summary>
    async Task<ResultadoVisual> ChamarVisualAsync(HttpMethod metodo, JsonObject? corpo, string caminho = "/conta/insignia")
    {
        ChamadaResultado? r = null;
        bool tinhaConta = TemConta;
        for (int tentativa = 0; tentativa < 2; tentativa++)
        {
            var token = await AcessoAsync(forcar: tentativa == 1);
            if (token == null)
                return TemConta ? new(FalhaDoVisual.SemRede, TextoSemRede) : new(FalhaDoVisual.Sessao, tinhaConta ? FraseSessaoEncerrada : "Entre na sua conta primeiro.");
            r = await ChamarAsync(metodo, caminho, corpo, token);
            if (r.SemRede) return new(FalhaDoVisual.SemRede, TextoSemRede);
            if (r.Status != HttpStatusCode.Unauthorized) break;
        }
        if (r!.Status == HttpStatusCode.OK && r.Json is { } j)
        {
            var itens = j["itens"] is JsonArray lista ? lista.Select(x => TextoDoJson(x)).OfType<string>().ToList() : null;
            if (metodo == HttpMethod.Get && itens == null) return new(FalhaDoVisual.Outra, "O servidor respondeu algo que o app não entendeu. Tente de novo em instantes.");
            var (ordemNaConta, ordem) = OrdemDoJson(j); // ContaFicharioOrdem.cs
            return new(FalhaDoVisual.Nenhuma, null, itens, TextoDoJson(j["insignia"]), TextoDoJson(j["cor"]), j["esconder"] is JsonValue e && e.TryGetValue<bool>(out var esconder) && esconder, BoolDoJson(j["insignias07"]), NovasDoJson(j["novas"]), BoolDoJson(j["interfaceWeb"]),
                InteirosPorIdDoJson(j["niveis"]), InteiroDoJson(j["nivel_conta"]), FracaoDoJson(j["fracao_conta"]), InteirosPorIdDoJson(j["copias"]), InteirosPorIdDoJson(j["molduras"]), DatasPorIdDoJson(j["desde"]), metodo == HttpMethod.Get ? ProgressoDeNivel.DoJson(j) : null, DestaqueDoJson(j["destaque"]), VisualDoFichario.DoJson(j["visual"]), InterfaceNovaDoJson(j["interfaceNova"]), BoolDoJson(j["navegador"]), metodo == HttpMethod.Get ? AtelieDaConta.DoJson(j["atelie"]) : null, ordemNaConta, ordem); // navegador: a chave por conta de atender quem assiste pelo navegador (spec 045, B7)
        }
        var erro = TextoDoJson(r.Json?["erro"]);
        if (r.Status == HttpStatusCode.Unauthorized)
        {
            if (erro == "conta_invalida") Apagar();
            return new(FalhaDoVisual.Sessao, FraseSessaoEncerrada);
        }
        if (r.Status == HttpStatusCode.Forbidden) return new(FalhaDoVisual.ItemIndisponivel, "Esse item não está mais na sua conta.");
        if (r.Status == HttpStatusCode.NotFound) return new(FalhaDoVisual.SemRota, "O servidor ainda não tem esta escolha. Tente de novo mais tarde.");
        return new(FalhaDoVisual.Outra, "O servidor não aceitou a escolha. Tente de novo em instantes.");
    }

    /// <summary>
    /// Grava a escolha da interface nova (<c>POST /conta/interface</c>, spec 053; só a própria conta). <c>true</c> aceita; <c>false</c> recusa, volta ou "Agora não" (fechar o cartão também conta como recusa).
    /// A resposta traz o estado que o servidor guardou em <see cref="ResultadoVisual.InterfaceNova"/>. Servidor sem a rota ou conta sem convite (404) = <see cref="FalhaDoVisual.SemRota"/>.
    /// <paramref name="peloConvite"/>: a recusa veio do cartão; se a conta já aceitou em outro PC, o servidor mantém o aceite e a resposta diz <c>aceita</c> (4.11).
    /// Não mexe na casca deste PC: quem chama decide o reinício (spec 053, fatia 4).
    /// </summary>
    public async Task<ResultadoVisual> DefinirInterfaceNovaAsync(bool nova, bool peloConvite = false)
    {
        var corpo = new JsonObject { ["nova"] = nova };
        if (!nova && peloConvite) corpo["convite"] = true;
        var r = await ChamarVisualAsync(HttpMethod.Post, corpo, "/conta/interface");
        if (r.Ok) return r;
        return r.Falha switch
        {
            FalhaDoVisual.SemRota => r with { Texto = "Esta conta não está convidada para a interface nova. Nada mudou." },
            FalhaDoVisual.ItemIndisponivel or FalhaDoVisual.Outra => r with { Texto = "O servidor não gravou a escolha da interface. Tente de novo em instantes." },
            _ => r,
        };
    }

    /// <summary>O <c>interfaceNova</c> da resposta (<c>{convite, aceita}</c>): só <c>true</c> vale em cada campo (<see cref="BoolDoJson"/>); ausente ou que não é objeto = os dois falsos.</summary>
    internal static InterfaceNovaDaConta InterfaceNovaDoJson(JsonNode? no) =>
        no is JsonObject o ? new(BoolDoJson(o["convite"]), BoolDoJson(o["aceita"]), BoolDoJson(o["escolheu"])) : default;

    /// <summary>Campo booleano do JSON: só <c>true</c> vale; ausente, nulo, falso ou de outro tipo é falso (servidor antigo ou torto nunca liga nada).</summary>
    internal static bool BoolDoJson(JsonNode? no) => no is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    /// <summary>
    /// A lista <c>novas</c> da resposta (spec 042, 14): só os textos, sem repetir, no máximo 64. Campo ausente ou que não é lista = nulo (servidor antigo: nada novo). Id que este app
    /// não conhece é filtrado por quem usa (<c>RevelacaoDeInsignias</c>), não aqui: o servidor pode ter insígnia de uma versão futura.
    /// </summary>
    public static IReadOnlyList<string>? NovasDoJson(JsonNode? no) =>
        no is JsonArray lista ? lista.Select(TextoDoJson).OfType<string>().Distinct().Take(64).ToList() : null;

    /// <summary>O destaque (<c>destaque</c>): até 3 ids de insígnia (formato do catálogo), sem repetir, na ordem. Ausente, vazio ou de outro tipo = nulo (sem escolha).</summary>
    public static IReadOnlyList<string>? DestaqueDoJson(JsonNode? no) =>
        no is JsonArray lista && lista.Select(TextoDoJson).OfType<string>().Where(i => System.Text.RegularExpressions.Regex.IsMatch(i, "^[a-z0-9][a-z0-9._-]{0,47}$")).Distinct().Take(3).ToList() is { Count: > 0 } ids ? ids : null;

    /// <summary>O fichário como o relay manda: <c>{ insignias, em_uso, niveis: {id: n}, nc, mol }</c>. <c>mol</c> é UM número (a moldura da insígnia em uso, só quando escolhida), não um mapa; sem <c>em_uso</c> ele não vale.</summary>
    internal static ResultadoFichario FicharioDoJson(JsonObject j, JsonArray lista)
    {
        string? emUso = TextoDoJson(j["em_uso"]);
        var molduras = emUso != null && InteiroDoJson(j["mol"]) is { } mol && mol is >= 0 and <= 99 ? new Dictionary<string, int> { [emUso] = mol } : null;
        return new(FalhaDoVisual.Nenhuma, null, lista.Select(x => TextoDoJson(x)).OfType<string>().Distinct().Take(256).ToList(), emUso,
            InteirosPorIdDoJson(j["niveis"]), InteiroDoJson(j["nc"]) is { } nc && nc > 0 ? nc : null, molduras, DestaqueDoJson(j["destaque"]), VisualDoFichario.DoJson(j["visual"]), AcabamentosDoJson(j["acabamentos"]));
    }

    /// <summary>Os <c>acabamentos</c> do fichário alheio (<c>{id: 1..3}</c>, spec 057): 0 e o que sai do intervalo somem (0 = original). Nada = nulo.</summary>
    internal static IReadOnlyDictionary<string, int>? AcabamentosDoJson(JsonNode? no) =>
        InteirosPorIdDoJson(no)?.Where(p => p.Value is >= 1 and <= 3).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal) is { Count: > 0 } d ? d : null;

    internal static int? InteiroDoJson(JsonNode? no) => no is JsonValue v && v.TryGetValue<int>(out var n) ? n : null;

    /// <summary>Fração de 0 a 1 (<c>fracao_conta</c>); fora disso ou de outro tipo é nulo.</summary>
    internal static double? FracaoDoJson(JsonNode? no) => no is JsonValue v && v.TryGetValue<double>(out var f) && double.IsFinite(f) && f >= 0 && f <= 1 ? f : null;

    /// <summary>
    /// Um objeto <c>{ id: número }</c> (<c>copias</c>, <c>molduras</c>, <c>mol</c>) ou <c>{ id: número | { nivel: número } }</c> (<c>niveis</c>: a leitura da própria conta traz <c>{nivel, fracao}</c> e a do fichário alheio, só o número).
    /// Só entram id de insígnia (letras minúsculas, números, ponto, hífen e sublinhado, até 48) e número de 0 a 99; o resto é ignorado, nunca lança. Nada no objeto = nulo.
    /// </summary>
    internal static IReadOnlyDictionary<string, int>? InteirosPorIdDoJson(JsonNode? no)
    {
        if (no is not JsonObject o) return null;
        var saida = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (id, valor) in o)
        {
            if (saida.Count >= 256 || id.Length is 0 or > 48 || !id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-' or '_')) continue;
            if ((valor is JsonObject filho ? InteiroDoJson(filho["nivel"]) : InteiroDoJson(valor)) is { } n && n is >= 0 and <= 99) saida[id] = n;
        }
        return saida.Count == 0 ? null : saida;
    }

    /// <summary>
    /// O <c>desde</c> da leitura da própria conta: <c>{ id: "&lt;ISO 8601&gt;" }</c>. Só entram id de insígnia (mesma regra do <see cref="InteirosPorIdDoJson"/>) e data legível entre 2020 e 2200 (em UTC);
    /// o resto é ignorado, nunca lança. Campo ausente (relay antigo) ou sem nenhuma data válida = nulo.
    /// </summary>
    internal static IReadOnlyDictionary<string, DateTimeOffset>? DatasPorIdDoJson(JsonNode? no)
    {
        if (no is not JsonObject o) return null;
        var saida = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        foreach (var (id, valor) in o)
        {
            if (saida.Count >= 256 || id.Length is 0 or > 48 || !id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-' or '_')) continue;
            if (TextoDoJson(valor) is { Length: <= 40 } t && DateTimeOffset.TryParse(t, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var quando)
                && quando.Year is >= 2020 and <= 2200) saida[id] = quando;
        }
        return saida.Count == 0 ? null : saida;
    }

    /// <summary>Texto de um campo do JSON, ou nulo se não é texto ou está vazio (servidor novo ou antigo nunca derruba a leitura).</summary>
    internal static string? TextoDoJson(JsonNode? no) => no is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;

    // ------------------------------------------------------------------ denúncia (spec 029, E3)

    /// <summary>
    /// Manda a denúncia (<c>POST /denuncia</c>, com o token da conta). O servidor sempre responde 200 e confere depois, então a resposta não diz nada e é ignorada:
    /// quem chama mostra o mesmo agradecimento de qualquer jeito. Erro de rede tem UMA nova tentativa (depois de <paramref name="espera"/>, padrão 3 s); 401 renova o
    /// token e tenta uma vez. <b>Não escreve em log nem em telemetria</b> (spec 029, 15.16): por isso não usa o <see cref="ChamarAsync"/>, que loga a falha de rede.
    /// </summary>
    public async Task DenunciarAsync(JsonObject corpo, TimeSpan? espera = null)
    {
        bool forcar = false, repetiuRede = false, repetiu401 = false;
        var json = corpo.ToJsonString();
        while (true)
        {
            var token = await AcessoAsync(forcar);
            if (token == null) return; // sem sessão não há como provar quem denuncia
            HttpStatusCode? status = null;
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, _servidor + "/denuncia") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var resp = await _http.SendAsync(req);
                status = resp.StatusCode;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException or IOException) { }
            if (status == null)
            {
                if (repetiuRede) return;
                repetiuRede = true;
                await Task.Delay(espera ?? TimeSpan.FromSeconds(3));
                continue;
            }
            if (status == HttpStatusCode.Unauthorized && !repetiu401) { repetiu401 = true; forcar = true; continue; }
            return;
        }
    }

    // ------------------------------------------------------------------ ações da conta (etapa 6)

    /// <summary>Começa vincular, sair de todos ou excluir: pede o pedido ao servidor (com o token da conta, que o prende a ela) e devolve o endereço da
    /// página (quem chama abre o navegador). Depois, <see cref="AguardarAcaoAsync"/> espera a página terminar. Não há código a digitar.</summary>
    public async Task<ResultadoEntrada> IniciarAcaoAsync(AcaoConta acao)
    {
        var verificador = Base64Url(RandomNumberGenerator.GetBytes(32));
        var desafio = Base64Url(SHA256.HashData(Encoding.UTF8.GetBytes(verificador)));
        var corpo = ComIds(new JsonObject { ["desafio"] = desafio, ["acao"] = NomeDaAcao(acao) });
        ChamadaResultado? r = null;
        bool tinhaConta = TemConta;
        for (int tentativa = 0; tentativa < 2; tentativa++)
        {
            var token = await AcessoAsync(forcar: tentativa == 1);
            if (token == null) return new(false, null, TemConta ? TextoSemRede : tinhaConta ? FraseSessaoEncerrada : "Entre na sua conta primeiro.");
            r = await ChamarAsync(HttpMethod.Post, "/conta/login/iniciar", corpo, token);
            if (r.SemRede) return new(false, null, TextoSemRede);
            if (r.Status != HttpStatusCode.Unauthorized) break; // 401: o token pode ter vencido no meio; renova e tenta uma vez mais
        }
        if (r!.Status != HttpStatusCode.OK || r.Json?["pedido"]?.GetValue<string>() is not string pedido)
        {
            if (r.Json?["erro"]?.GetValue<string>() == "conta_invalida") { Apagar(); return new(false, null, FraseSessaoEncerrada); }
            return new(false, null, TextoDe(r, "O servidor não aceitou começar. Tente de novo em instantes."));
        }
        lock (_gate) { _acaoVerificador = verificador; _acaoPedido = pedido; _acaoAtual = acao; }
        return new(true, $"{_servidor}/entrar?pedido={pedido}", null);
    }

    /// <summary>Espera a página terminar a ação iniciada por <see cref="IniciarAcaoAsync"/> (pergunta ao servidor a cada poucos segundos, provando-se
    /// pelo verificador). Ao terminar, aplica o efeito local: excluir apaga as credenciais deste PC; vincular guarda que o Google já está ligado.
    /// Sem rede, continua esperando. <c>Erro</c> = <c>pedido_vencido</c> (15 minutos) ou <c>cancelado</c>.</summary>
    public async Task<ResultadoConta> AguardarAcaoAsync(CancellationToken ct, TimeSpan? intervalo = null)
    {
        string? verificador, pedido; AcaoConta acao;
        lock (_gate) { verificador = _acaoVerificador; pedido = _acaoPedido; acao = _acaoAtual; }
        if (verificador == null || pedido == null) return new(false, "pedido_vencido", "Este pedido não existe mais. Clique no botão de novo.");
        var limite = _agora() + TimeSpan.FromMinutes(16); // o pedido vale 15
        var corpo = new JsonObject { ["pedido"] = pedido, ["verificador"] = verificador };
        while (true)
        {
            if (ct.IsCancellationRequested) return new(false, "cancelado");
            var r = await ChamarAsync(HttpMethod.Post, "/conta/login/estado", corpo, null);
            if (!r.SemRede)
            {
                if (r.Status == HttpStatusCode.OK && r.Json?["estado"]?.GetValue<string>() == "concluido")
                {
                    lock (_gate) { _acaoVerificador = null; _acaoPedido = null; }
                    if (acao == AcaoConta.Excluir) Apagar();
                    else if (acao == AcaoConta.Vincular) { _estado.ContaGoogleVinculado = true; _salvar(); Changed?.Invoke(); }
                    return new(true);
                }
                if (r.Json?["erro"]?.GetValue<string>() == "pedido_vencido") break;
            }
            if (_agora() > limite) break;
            try { await Task.Delay(intervalo ?? TimeSpan.FromSeconds(2), ct); } catch (OperationCanceledException) { return new(false, "cancelado"); }
        }
        lock (_gate) { _acaoVerificador = null; _acaoPedido = null; }
        return new(false, "pedido_vencido", "A página não terminou a tempo. Clique no botão de novo e conclua no navegador.");
    }

    /// <summary>Esquece o pedido de ação em andamento (a pessoa cancelou). O servidor apaga o pedido sozinho em 15 minutos.</summary>
    public void CancelarAcao() { lock (_gate) { _acaoVerificador = null; _acaoPedido = null; } }

    static string NomeDaAcao(AcaoConta a) => a switch { AcaoConta.Vincular => "vincular", AcaoConta.SairDeTodos => "sessoes", _ => "excluir" };

    // ------------------------------------------------------------------ interno

    void GuardarSessao(JsonObject j)
    {
        lock (_gate)
        {
            _acesso = j["acesso"]?.GetValue<string>();
            _acessoExpira = j["expira"]?.GetValue<long>() ?? 0;
            _bilhete = j["bilhete"]?.GetValue<string>() ?? _bilhete;
        }
        if (j["grupos"] is JsonArray gs)
            _estado.Grupos = gs.OfType<JsonObject>().Where(g => g["id"] != null)
                .Select(g => new GrupoSalvo { Id = g["id"]!.GetValue<string>(), Nome = g["nome"]?.GetValue<string>() ?? "" }).ToList();
    }

    /// <summary>Lê o <c>nome</c> do retirar/renovar. Servidor antigo não manda o campo: nada muda. Devolve (antes, depois).</summary>
    (string? Antes, string? Depois) LerNome(JsonObject j)
    {
        string? antes = _estado.ContaNome;
        if (!j.ContainsKey("nome")) return (antes, antes);
        string? n = j["nome"] is JsonValue v && v.TryGetValue<string>(out var t) && !string.IsNullOrWhiteSpace(t) ? t.Trim() : null;
        _nomeConhecido = true;
        _estado.ContaNome = n;
        if (n != antes) NomeDesde = _agora();
        return (antes, n);
    }

    void Apagar()
    {
        lock (_gate) { _acesso = null; _acessoExpira = 0; _bilhete = null; _verificador = null; _pedido = null; }
        _estado.ContaId = null; _estado.DispositivoId = null; _estado.ContaSegredoProtegido = null; _estado.ContaMetodo = null; _estado.ContaGoogleVinculado = false; _estado.Grupos = new();
        _estado.ContaNome = null; _estado.EscolhaDeNomeMostrada = false; _nomeConhecido = false;
        _salvar();
        Changed?.Invoke();
    }

    const string TextoSemRede = "Não consegui falar com o servidor do grupo. Confira a internet e tente de novo.";

    static string TextoDe(ChamadaResultado r, string padrao)
    {
        var t = r.Json?["texto"]?.GetValue<string>();
        return string.IsNullOrWhiteSpace(t) ? padrao : t; // o texto do servidor é em português e nunca leva segredo
    }

    sealed record ChamadaResultado(HttpStatusCode Status, JsonObject? Json, bool SemRede);

    async Task<ChamadaResultado> ChamarAsync(HttpMethod metodo, string caminho, JsonObject? corpo, string? bearer)
    {
        try
        {
            using var req = new HttpRequestMessage(metodo, _servidor + caminho);
            if (corpo != null) req.Content = new StringContent(corpo.ToJsonString(), Encoding.UTF8, "application/json");
            if (bearer != null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            using var resp = await _http.SendAsync(req);
            var texto = await resp.Content.ReadAsStringAsync();
            JsonObject? json = null;
            try { json = JsonNode.Parse(texto) as JsonObject; } catch { /* não é JSON */ }
            return new(resp.StatusCode, json, false);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException or IOException)
        {
            // o texto da exceção pode citar o endereço; no log vai só o tipo
            Log.Info($"Conta: sem resposta do servidor ({e.GetType().Name}).");
            return new(0, null, true);
        }
    }

    static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Abre o endereço no navegador padrão. Falha não lança: quem chama mostra o endereço para copiar.</summary>
    public static bool AbrirNavegador(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); return true; }
        catch { return false; }
    }

    public void Dispose() { _http.Dispose(); _httpFoto.Dispose(); }
}

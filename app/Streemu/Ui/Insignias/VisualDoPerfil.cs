using Streemu.Net;
using Streemu.Util;

namespace Streemu.Ui.Insignias;

/// <summary>
/// O cartão "Insígnia e cor" do Perfil (spec 042, 4.3): lê o que a conta tem, mostra, e grava cada clique no servidor (<c>GET/POST /conta/insignia</c>). As regras do que aparece e do que
/// se manda são do <see cref="EscolhaDeVisual"/>; o desenho é do <see cref="MenuDeVisual"/>. Aqui fica só a orquestração: ler, salvar em fila, a escolha otimista e a nota de estado.
/// O que é da janela (conta, sala, página de ajustes, prévia, barra, fichário, revelação) chega pelas <see cref="Ligacoes"/>, lidas na hora (a janela troca a conta e a sala);
/// o <c>MainForm.Visual.cs</c> só faz a ligação. Uso: <c>var visual = new VisualDoPerfil(new(...)); var menu = visual.CriarMenu(); ... visual.ConferirMenu();</c>
/// </summary>
public sealed class VisualDoPerfil(VisualDoPerfil.Ligacoes ligar)
{
    /// <summary>
    /// O que o cartão precisa da janela. Tudo é função (nunca valor guardado) porque a janela reatribui a conta, a sala e a página de ajustes.
    /// <paramref name="AtualizarBarra"/> repinta a barra lateral com o visual próprio (na vitrine, sem o RefreshSide); <paramref name="Encerrado"/> é o <c>IsDisposed</c> da janela.
    /// </summary>
    public sealed record Ligacoes(
        Func<Conta?> Conta,
        Func<ISala?> Sala,
        Func<bool> PerfilAberto,
        Action RelayoutDosAjustes,
        Func<bool> Vitrine,
        Func<VisualPublico?> VisualDaSalaOuDeTeste,
        Action AtualizarPrevia,
        Action AtualizarFichario,
        Action AtualizarBarra,
        Action<IReadOnlyList<string>?> AplicarNovas,
        Action AbrirRevelacao,
        Action<Action> Ui,
        Func<bool> Encerrado,
        TimeSpan ReleituraDasCartas);

    enum LeituraDoVisual { Nunca, Carregando, Ok, Falhou }

    const string NotaSalvando = "Salvando…", NotaSalvo = "Salvo. Seus amigos já veem assim.";
    const string NotaSemRedeAoSalvar = "Sem conexão com o servidor. Sua escolha não foi salva; tente de novo.";
    const string NotaSessaoExpirada = "Sua sessão expirou. Entre na conta de novo.";
    const string NotaItemSumiu = "Esse item não está mais na sua conta.";

    readonly Ligacoes _ligar = ligar;
    MenuDeVisual? _menuVisual;
    LeituraDoVisual _visualLeitura = LeituraDoVisual.Nunca;
    DateTime _visualUltimaLeitura;
    string? _visualDaConta;
    bool _visualSemRotaLogado;
    /// <summary>O que o servidor guardou (a última resposta dele).</summary>
    EstadoDoVisual? _visualConfirmado;
    /// <summary>O que a pessoa quer agora: o que o menu mostra marcado. É o que o laço de envio persegue; difere do confirmado enquanto há clique por salvar.</summary>
    EstadoDoVisual? _visualMostrado;
    bool _visualEnviando;
    /// <summary>O último <c>vis</c> que a sala difundiu de mim (para notar uma mudança vinda de fora); <see cref="_visualSalaVista"/> diz se já houve a primeira anotação.</summary>
    VisualPublico? _visualDaSalaVisto;
    bool _visualSalaVista;
    /// <summary>
    /// O visual otimista: do clique até a sala difundir o novo <c>vis</c> (aí volta a nada), para a prévia e a barra mudarem na hora. É um par (ativo, valor) porque
    /// "esconder a insígnia sem cor nenhuma" é um visual nulo que ainda assim vale mais que o da sala.
    /// </summary>
    bool _visualEscolhidoAtivo;
    VisualPublico? _visualEscolhido;
    /// <summary>Se a sala não difundir o visual até aqui, a escolha otimista cai (a sala pode estar fora do ar): nunca fica presa para sempre. Nulo = ainda salvando.</summary>
    DateTime? _visualEscolhidoAte;
    int _visualNotaVersao;
    static readonly TimeSpan EsperaDaSala = TimeSpan.FromSeconds(30), TentarDeNovo = TimeSpan.FromSeconds(30), NotaSalvaVisivel = TimeSpan.FromSeconds(3), Reler = TimeSpan.FromSeconds(60);

    /// <summary>O cartão, depois do <see cref="CriarMenu"/> (nulo antes: aí nada aqui lê nem mostra).</summary>
    public MenuDeVisual? Menu => _menuVisual;

    /// <summary>A conta de que o cartão fala ("vitrine" na vitrine; nulo sem conta). Quem espera uma resposta do servidor compara antes e depois para saber se a conta mudou no meio.</summary>
    public string? ContaAtual => _visualDaConta;

    /// <summary>O que o menu mostra marcado (os itens da conta e a escolha atual).</summary>
    public EstadoDoVisual? Mostrado => _visualMostrado;

    public MenuDeVisual CriarMenu()
    {
        var menu = new MenuDeVisual();
        menu.EscolheuInsignia += id => EscolherNoMenu(e => EscolhaDeVisual.ComInsignia(e, id));
        menu.EscolheuCor += id => EscolherNoMenu(e => EscolhaDeVisual.ComCor(e, id));
        menu.MudouDeTamanho += () => _ligar.RelayoutDosAjustes();
        menu.AbriuNovas += () => _ligar.AbrirRevelacao(); // MainForm.Revelacao.cs
        _menuVisual = menu;
        return menu;
    }

    // ------------------------------------------------------------------ o visual otimista (prévia e barra)

    /// <summary>
    /// Verdadeiro (e o visual em <paramref name="visual"/>) enquanto a escolha do Perfil vale mais que a da sala. Cai quando a sala já difunde a mesma insígnia e cor, ou depois de
    /// <see cref="EsperaDaSala"/> sem ela difundir. Na vitrine nunca cai (não há sala).
    /// </summary>
    public bool EscolhidoNoPerfil(out VisualPublico? visual)
    {
        visual = null;
        if (!_visualEscolhidoAtivo) return false;
        if (!_ligar.Vitrine())
        {
            var sala = _ligar.VisualDaSalaOuDeTeste();
            if ((sala?.Insignia == _visualEscolhido?.Insignia && sala?.Cor == _visualEscolhido?.Cor) || (_visualEscolhidoAte is { } ate && DateTime.UtcNow > ate))
            {
                _visualEscolhidoAtivo = false; _visualEscolhido = null; _visualEscolhidoAte = null;
                return false;
            }
        }
        visual = _visualEscolhido;
        return true;
    }

    /// <summary>Põe o que o menu mostra marcado como visual otimista e repinta a prévia do nome e a barra lateral.</summary>
    void AplicarVisualNaTela(bool otimista)
    {
        if (otimista && _visualMostrado is { } e)
        {
            var atual = _ligar.VisualDaSalaOuDeTeste(); // o nível e a moldura não são desta tela: ficam os que a sala já difunde
            _visualEscolhido = EscolhaDeVisual.Rascunho(e, atual?.Nivel, atual?.Moldura);
            _visualEscolhidoAtivo = true;
            _visualEscolhidoAte = null;
        }
        else { _visualEscolhidoAtivo = false; _visualEscolhido = null; _visualEscolhidoAte = null; }
        _ligar.AtualizarPrevia();
        _ligar.AtualizarFichario(); // MainForm.Fichario.cs: a insígnia "Em uso" do fichário acompanha a escolha
        _ligar.AtualizarBarra(); // na vitrine o RefreshSide não roda: a ligação pinta a barra direto
    }

    // ------------------------------------------------------------------ ler

    /// <summary>
    /// Chamado a cada <c>RefreshSide</c> (barato): some o cartão sem conta, zera tudo ao trocar de conta, lê o que a conta tem uma vez ao entrar e, se a leitura falhou
    /// (sem rede, servidor ainda sem a rota), tenta de novo com o Perfil aberto a cada <see cref="TentarDeNovo"/>.
    /// </summary>
    public void ConferirMenu()
    {
        if (_menuVisual == null) return;
        string? id = _ligar.Conta() is { TemConta: true } conta ? conta.ContaId ?? "?" : null;
        if (id != _visualDaConta) { _visualDaConta = id; ZerarVisual(); }
        if (id != null) ConferirVisualDaSala();
        if (id == null || _visualLeitura == LeituraDoVisual.Carregando) return;
        bool perfilAberto = _ligar.PerfilAberto();
        var desde = DateTime.UtcNow - _visualUltimaLeitura;
        // com o Perfil aberto, relê de tempos em tempos: um item concedido ou retirado pela moderação depois da primeira leitura aparece (ou some) sem reiniciar o app
        if (_visualLeitura == LeituraDoVisual.Nunca
            || perfilAberto && !_visualEnviando && (_visualLeitura == LeituraDoVisual.Falhou && desde > TentarDeNovo || _visualLeitura == LeituraDoVisual.Ok && desde > Reler)
            || Insignias07.Ligado && _visualLeitura == LeituraDoVisual.Ok && !_visualEnviando && desde > _ligar.ReleituraDasCartas) // com o Perfil fechado, uma releitura lenta: insígnia nova concedida com o app aberto vira pontinho
            _ = CarregarVisualAsync();
    }

    /// <summary>
    /// A sala difundiu outra insígnia ou cor para MIM (concessão ou retirada pela moderação, escolha em outro aparelho): relê a conta na hora, para o menu refletir sem esperar o
    /// Perfil abrir ou os 60 s. O eco da minha própria escolha (a sala já diz o que o servidor confirmou) não relê. Com leitura ou envio em curso, espera: não registra a mudança e o
    /// próximo <c>RefreshSide</c> (a cada segundo) tenta de novo. É só uma comparação por chamada; a leitura de 60 s com o Perfil aberto segue como rede de segurança
    /// (cobre concessão que não muda o <c>vis</c>, como uma insígnia nova que a pessoa ainda não escolheu).
    /// </summary>
    void ConferirVisualDaSala()
    {
        if (_ligar.Sala() is not { Connected: true } sala || sala.Find(sala.MyId) is not { } eu) return;
        var agora = eu.Visual;
        if (!_visualSalaVista) { _visualSalaVista = true; _visualDaSalaVisto = agora; return; } // a primeira vez só anota: a leitura de entrada já traz tudo
        if (!EscolhaDeVisual.MudouInsigniaOuCor(_visualDaSalaVisto, agora) || EscolhaDeVisual.SalaJaDiz(_visualConfirmado, agora)) { _visualDaSalaVisto = agora; return; }
        if (_visualLeitura == LeituraDoVisual.Carregando || _visualEnviando) return;
        _visualDaSalaVisto = agora;
        _ = CarregarVisualAsync();
    }

    /// <summary>Saiu da conta ou entrou em outra: nada do que era da anterior fica na tela, na barra nem na fila.</summary>
    void ZerarVisual()
    {
        _visualSalaVista = false; _visualDaSalaVisto = null;
        _visualConfirmado = _visualMostrado = null;
        _visualLeitura = LeituraDoVisual.Nunca;
        _visualNotaVersao++;
        bool tinhaEscolha = _visualEscolhidoAtivo;
        _visualEscolhidoAtivo = false; _visualEscolhido = null; _visualEscolhidoAte = null;
        _menuVisual?.Esconder();
        _ligar.AplicarNovas(null); // MainForm.Revelacao.cs: nada da conta anterior fica avisando
        if (tinhaEscolha) _ligar.AtualizarPrevia();
    }

    async Task CarregarVisualAsync()
    {
        var conta = _ligar.Conta();
        if (conta == null || _menuVisual == null || _visualLeitura == LeituraDoVisual.Carregando) return;
        var daConta = _visualDaConta;
        bool primeira = _visualConfirmado == null && _visualLeitura == LeituraDoVisual.Nunca;
        _visualLeitura = LeituraDoVisual.Carregando;
        _visualUltimaLeitura = DateTime.UtcNow;
        if (primeira) _menuVisual.Carregando();
        var r = await LerContaAsync(conta, () => !_ligar.Encerrado() && daConta == _visualDaConta);
        if (_ligar.Encerrado() || daConta != _visualDaConta) return; // saiu da conta (ou trocou) durante a leitura: o ZerarVisual já cuidou de tudo
        if (r.Ok && r.Itens != null)
        {
            _visualLeitura = LeituraDoVisual.Ok;
            _insignias07Lido = true;
            Insignias07.DefinirDoServidor(r.Insignias07); // cada leitura do cartão renova a chave por conta (a do início da sessão está em LerInsignias07Async)
            Streemu.Ui.Web.ChaveInterfaceWeb.DefinirDaConta(r.InterfaceWeb, r.InterfaceNova); // a chave da interface web (spec 048) vem na mesma resposta
            Streemu.Ui.Multistream.ChaveNavegador.DefinirDaConta(r.Navegador); // e a de atender o navegador (spec 045, B7)
            Streemu.Ui.Insignias.Pacotes.PacotesDeInsignias.PedirReleitura("leitura do Perfil"); // o Perfil acabou de ler a conta: se o baixador ficou sem a posse (login depois da abertura), recomeça agora
            var lido = new EstadoDoVisual(r.Itens, r.Insignia, r.Cor, r.Esconder, r.Insignias07);
            _visualConfirmado = lido;
            if (_visualEnviando && _visualMostrado is { } pedido) _visualMostrado = pedido with { Itens = lido.Itens }; // há clique por salvar: a escolha dele vale; só a lista de itens se renova
            else _visualMostrado = lido;
            _ligar.AplicarNovas(r.Novas); // MainForm.Revelacao.cs: o pontinho e a linha "N insígnias novas"; antes do Mostrar, para a fileira já nascer sem as insígnias novas (spec 042, 15.1)
            _menuVisual.Mostrar(_visualMostrado);
            return;
        }
        _visualLeitura = LeituraDoVisual.Falhou;
        if (r.Falha == FalhaDoVisual.SemRota)
        {
            if (!_visualSemRotaLogado) { _visualSemRotaLogado = true; Log.Info("Insígnia e cor: o servidor ainda não tem a rota /conta/insignia (404). O cartão fica sem escolha por enquanto."); }
            _menuVisual.SemRota();
            return;
        }
        _menuVisual.FalhouAoCarregar(r.Falha switch
        {
            FalhaDoVisual.SemRede => "Sem conexão com o servidor. Não deu para carregar; o app tenta de novo sozinho.",
            FalhaDoVisual.Sessao => NotaSessaoExpirada,
            _ => "O servidor não respondeu como esperado. Não deu para carregar; o app tenta de novo sozinho.",
        });
    }

    // ------------------------------------------------------------------ a chave por conta das insígnias da 0.7.0 (Ui/Insignias/Insignias07.cs)

    /// <summary>A leitura da conta; numa instalação nova, já com o aceite da interface nova gravado (spec 053, 4.12).</summary>
    static Task<ResultadoVisual> LerContaAsync(Conta conta, Func<bool> valeAinda) =>
        Streemu.Ui.Web.InterfaceNovaPadrao.LerAsync(conta.ObterVisualAsync, () => conta.DefinirInterfaceNovaAsync(true), valeAinda);

    string? _insignias07Conta;
    bool _insignias07Lido, _insignias07Lendo;

    /// <summary>Saiu da conta ou entrou em outra: a chave volta a desligada até a leitura da conta nova. Barato; roda a cada mudança da conta e do estado do servidor.</summary>
    public void ConferirInsignias07()
    {
        string? id = _ligar.Conta() is { TemConta: true } conta ? conta.ContaId : null;
        if (id == _insignias07Conta) return;
        _insignias07Conta = id;
        _insignias07Lido = false;
        Insignias07.Zerar();
        Streemu.Ui.Web.ChaveInterfaceWeb.Zerar();
        Streemu.Ui.Multistream.ChaveNavegador.Zerar();
    }

    /// <summary>
    /// Lê a chave logo depois de a sessão estar boa, sem esperar o Perfil abrir (as telas novas dependem dela desde o início). Uma vez por conta e por sessão; se a leitura falha
    /// (sem rede, servidor sem a rota), não faz barulho: a chave segue desligada e o próximo estado da sessão, ou a leitura do cartão do Perfil, tenta de novo.
    /// </summary>
    public async Task LerInsignias07Async()
    {
        ConferirInsignias07();
        var conta = _ligar.Conta();
        if (conta is not { TemConta: true } || _insignias07Lido || _insignias07Lendo) return;
        var daConta = _insignias07Conta;
        _insignias07Lendo = true;
        try
        {
            var r = await LerContaAsync(conta, () => !_ligar.Encerrado() && daConta == _insignias07Conta);
            if (_ligar.Encerrado() || daConta != _insignias07Conta) return; // saiu da conta (ou trocou) durante a leitura
            if (r.Ok && r.Itens != null)
            {
                _insignias07Lido = true;
                Insignias07.DefinirDoServidor(r.Insignias07);
                Streemu.Ui.Web.ChaveInterfaceWeb.DefinirDaConta(r.InterfaceWeb, r.InterfaceNova);
                Streemu.Ui.Multistream.ChaveNavegador.DefinirDaConta(r.Navegador); // e a de atender o navegador (spec 045, B7)
                Log.Info("Insígnias 0.7: " + (Insignias07.Ligado ? "ligadas" : "desligadas") + " para esta conta.");
            }
            else Log.Info($"Insígnias 0.7: não deu para ler a chave da conta ({r.Falha}); fica desligada por enquanto.");
        }
        finally { _insignias07Lendo = false; }
    }

    // ------------------------------------------------------------------ escolher e salvar

    public void EscolherNoMenu(Func<EstadoDoVisual, EstadoDoVisual> muda)
    {
        if (_visualMostrado is not { } atual || _menuVisual == null) return;
        _visualMostrado = muda(atual);
        AplicarVisualNaTela(otimista: true);
        if (_ligar.Vitrine()) { NotaPassageira(NotaSalvo); return; } // a vitrine não fala com o servidor
        DizerNotaDoVisual(NotaSalvando, erro: false);
        if (!_visualEnviando) _ = EnviarVisualAsync();
    }

    /// <summary>
    /// A fila de envio: enquanto o que a pessoa quer difere do que o servidor guardou, manda a diferença. Cliques seguidos não fazem fila de pedidos: o que está em voo termina e o
    /// laço compara de novo com o que a pessoa quer agora, então só a última escolha de cada fileira chega ao servidor, sem corrida entre dois pedidos.
    /// </summary>
    async Task EnviarVisualAsync()
    {
        var conta = _ligar.Conta();
        if (conta == null || _menuVisual == null) return;
        var daConta = _visualDaConta;
        _visualEnviando = true;
        try
        {
            for (int envios = 0; _visualConfirmado is { } enviado && _visualMostrado is { } desejado && EscolhaDeVisual.CorpoDoPost(enviado, desejado) is { } corpo; envios++)
            {
                if (envios >= 4) { Log.Info("Insígnia e cor: o servidor guardou algo diferente do pedido; mantenho o que ele guardou."); AdotarOQueOServidorGuardou(); return; }
                var r = await conta.EscolherVisualAsync(corpo);
                if (_ligar.Encerrado() || daConta != _visualDaConta) return;
                if (!r.Ok) { FalhouAoSalvar(r); return; }
                _visualConfirmado = EscolhaDeVisual.ComRespostaDoServidor(enviado, r);
            }
            _visualEscolhidoAte = DateTime.UtcNow + EsperaDaSala; // salvo: a sala difunde logo e o visual otimista sai; se não difundir, cai neste prazo
            NotaPassageira(NotaSalvo);
        }
        finally { _visualEnviando = false; }
    }

    /// <summary>O servidor não aceitou: volta à escolha anterior (a que ele confirmou) e diz o motivo e a próxima ação.</summary>
    void FalhouAoSalvar(ResultadoVisual r)
    {
        AdotarOQueOServidorGuardou();
        switch (r.Falha)
        {
            case FalhaDoVisual.SemRede: DizerNotaDoVisual(NotaSemRedeAoSalvar, erro: true); break;
            case FalhaDoVisual.Sessao: DizerNotaDoVisual(NotaSessaoExpirada, erro: true); break;
            case FalhaDoVisual.ItemIndisponivel:
                DizerNotaDoVisual(NotaItemSumiu, erro: true);
                // a lista de itens mudou no servidor: lê de novo (o item some do menu quando ela chegar)
                _ = CarregarVisualAsync();
                break;
            case FalhaDoVisual.SemRota:
                if (!_visualSemRotaLogado) { _visualSemRotaLogado = true; Log.Info("Insígnia e cor: o servidor ainda não tem a rota /conta/insignia (404)."); }
                _visualLeitura = LeituraDoVisual.Falhou;
                _menuVisual?.SemRota();
                break;
            default: DizerNotaDoVisual(r.Texto ?? "O servidor não aceitou a escolha. Tente de novo em instantes.", erro: true); break;
        }
    }

    /// <summary>Descarta o que estava só na tela: o menu, a prévia e a barra voltam ao que o servidor guardou.</summary>
    void AdotarOQueOServidorGuardou()
    {
        _visualMostrado = _visualConfirmado;
        if (_visualMostrado != null) _menuVisual?.Marcar(_visualMostrado);
        AplicarVisualNaTela(otimista: false);
    }

    // ------------------------------------------------------------------ a nota de estado

    void DizerNotaDoVisual(string? texto, bool erro)
    {
        _visualNotaVersao++; // cancela a limpeza agendada por uma nota passageira anterior
        _menuVisual?.DizerNota(texto, erro);
    }

    /// <summary>A nota some sozinha depois de <see cref="NotaSalvaVisivel"/>, a não ser que outra nota tenha vindo no meio.</summary>
    void NotaPassageira(string texto)
    {
        DizerNotaDoVisual(texto, erro: false);
        int versao = _visualNotaVersao;
        _ = Task.Delay(NotaSalvaVisivel).ContinueWith(_ => _ligar.Ui(() => { if (versao == _visualNotaVersao) _menuVisual?.DizerNota(null, erro: false); }), TaskScheduler.Default);
    }

    // ------------------------------------------------------------------ vitrine (STREEMU_TEST_INSIGNIAS_TELA=perfil, sem rede)

    /// <summary>
    /// A vitrine do Perfil enche o cartão com dados de mentira (todos os itens, a insígnia e uma cor marcadas) e não fala com o servidor. STREEMU_TEST_VISUAL=vazio (conta sem itens),
    /// erro-rede (cartão cheio com o aviso de falha ao salvar) ou sem-rota (servidor sem a rota) mostra os outros estados.
    /// </summary>
    public void PrepararVitrine(bool semInsigniaEmUso = false)
    {
        if (_menuVisual == null) return;
        _visualDaConta = "vitrine"; // o RefreshSide não roda na vitrine, mas se rodasse não deveria zerar o que está aqui
        _visualLeitura = LeituraDoVisual.Ok;
        var modo = Environment.GetEnvironmentVariable("STREEMU_TEST_VISUAL")?.ToLowerInvariant();
        var cheio = new EstadoDoVisual([.. CatalogoDeInsignias.InsigniasConhecidas, .. CatalogoDeInsignias.CoresConhecidas], semInsigniaEmUso ? null : CatalogoDeInsignias.MumuConvencida, CatalogoDeInsignias.RosaDegrade, false); // a vitrine das novas não usa nenhuma: a em uso nunca some do menu, e o que se quer ver é a fileira sem as novas
        var estado = modo == "vazio" ? new EstadoDoVisual([], null, null, false) : cheio;
        _visualConfirmado = _visualMostrado = estado;
        if (modo == "sem-rota") { _menuVisual.SemRota(); return; }
        _menuVisual.Mostrar(estado);
        if (modo == "erro-rede") _menuVisual.DizerNota(NotaSemRedeAoSalvar, erro: true);
        if (modo != "vazio") AplicarVisualNaTela(otimista: true); // a prévia mostra o que está marcado
    }
}

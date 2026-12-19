using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Streemu.Net;
using Streemu.Telemetria;
using Streemu.Util;

[assembly: InternalsVisibleTo("StreemuInterface")] // --casca-web-check (tests/StreemuInterface) abre a casca de verdade numa MainForm fora da tela

namespace Streemu.Ui.Web;

/// <summary>
/// A chave da interface web (spec 048, 3.1): quem decide se a casca WebView2 abre. <c>STREEMU_UI=web</c> liga e <c>STREEMU_UI=winforms</c> força desligado, em qualquer build (sem opção visível);
/// sem a variável vale a chave da conta (campo <c>interfaceWeb</c> da resposta de <c>GET /conta/insignia</c>, lido junto com o <c>insignias07</c>; ausente = falso).
/// Padrão: desligada, como o WinForms de hoje. Sem resposta, com erro, sem conta ou em conta trocada, a chave da conta fica desligada.
/// </summary>
internal static class ChaveInterfaceWeb
{
    static volatile bool _daConta;
    static bool _ultima;
    static readonly object _trava = new();

    /// <summary>
    /// O que a variável e a chave da conta dizem juntas: <c>winforms</c> vence tudo, <c>web</c> liga, qualquer outro valor segue a conta. <paramref name="pcDesistiu"/> (spec 053, 4.5: 3 falhas seguidas
    /// da casca neste PC, <see cref="FalhasDaCasca"/>) só tira a chave da conta: a variável <c>web</c> é escolha explícita e continua vencendo.
    /// </summary>
    internal static bool Efetiva(string? variavel, bool daConta, bool pcDesistiu = false) => variavel?.Trim().ToLowerInvariant() switch
    {
        "winforms" => false,
        "web" => true,
        _ => daConta && !pcDesistiu,
    };

    /// <summary>Verdadeiro se a interface web está ligada para esta conta e este PC (a chave; não diz se a casca está de pé: veja <see cref="CascaWeb.Sessao"/>).</summary>
    public static bool Ligada
    {
        get
        {
            bool quer = Efetiva(Environment.GetEnvironmentVariable("STREEMU_UI"), _daConta, FalhasDaCasca.PcDesistiu);
            lock (_trava)
            {
                if (quer && !_ligadaAplicada && !_parado && _decidida) return false; // spec 053, 4.6: depois de a casca ser decidida na sessão, ela nunca LIGA no meio da live (aceitou e a live começou durante o POST); espera o app parar. A primeira leitura da conta decide como no #627, mesmo ocupado (link de assistir). Desligar segue na hora (falha da casca)
                _ligadaAplicada = quer;
                return quer;
            }
        }
    }

    static bool _ligadaAplicada, _parado = true, _decidida;

    /// <summary>A janela diz se o app está parado (sem transmitir, assistir nem pedido de live; a cada segundo). Ao parar, a troca adiada vale e quem ouve <see cref="Mudou"/> é avisado.</summary>
    public static void DefinirParado(bool parado)
    {
        lock (_trava) { if (_parado == parado) return; _parado = parado; }
        Avisar();
    }

    /// <summary>O que o servidor disse da conta entrada (só a metade da chave; a variável pode mandar por cima).</summary>
    public static bool DaConta => _daConta;

    /// <summary>
    /// O convite e a escolha da interface nova na conta entrada (spec 053; <c>interfaceNova</c> da mesma resposta). Só informa: a casca segue <see cref="Ligada"/>. Sem leitura, sem conta ou em conta trocada = os dois falsos.
    /// Quem desenha o convite (fatia 4) confere também <see cref="AmbienteWeb.Disponivel"/>, a live e o fallback do PC.
    /// </summary>
    public static InterfaceNovaDaConta InterfaceNova { get { lock (_trava) return _interfaceNova; } }
    static InterfaceNovaDaConta _interfaceNova;

    /// <summary>Dispara quando o valor de <see cref="Ligada"/> muda. Chamado na thread de quem leu a conta; quem ouve não deve assumir a thread da tela.</summary>
    public static event Action? Mudou;

    /// <summary>O que a leitura da conta disse. A primeira leitura da sessão decide a casca sem a trava da live (spec 053, 4.6); as seguintes que ligarem com o app ocupado esperam ele parar.</summary>
    public static void DefinirDaConta(bool liberado, InterfaceNovaDaConta interfaceNova = default) => Definir(liberado, interfaceNova, leitura: true);

    static void Definir(bool liberado, InterfaceNovaDaConta interfaceNova, bool leitura)
    {
        _daConta = liberado;
        lock (_trava) _interfaceNova = interfaceNova;
        Avisar();
        if (leitura) lock (_trava) _decidida = true;
    }

    /// <summary>Saiu da conta, trocou de conta ou a leitura falhou: a chave da conta volta a desligada (não conta como a decisão da sessão).</summary>
    public static void Zerar() => Definir(false, default, leitura: false);

    /// <summary>Só testes: volta ao app parado e à casca nunca aplicada.</summary>
    internal static void ZerarParadoParaTeste() { lock (_trava) { _parado = true; _ligadaAplicada = false; _decidida = false; } }

    /// <summary>O contador de falhas deste PC mudou (<see cref="FalhasDaCasca"/>): a chave pode ter virado.</summary>
    internal static void Reavaliar() => Avisar();

    static void Avisar()
    {
        lock (_trava) // duas leituras de conta ao mesmo tempo não podem avisar duas vezes nem deixar de avisar
        {
            bool agora = Ligada;
            if (agora == _ultima) return;
            _ultima = agora;
        }
        Mudou?.Invoke();
    }
}

/// <summary>
/// As telas que já vivem na casca web (a <c>MainForm</c> chama <see cref="Registrar"/> para cada uma; desde a F5, a Novidades). Se nenhuma tela migrada é a de agora, a casca não aparece
/// e, com a chave desligada, nada é criado.
/// </summary>
internal static class TelasDaCasca
{
    static readonly HashSet<string> _migradas = new(StringComparer.Ordinal);
    static readonly object _trava = new();

    public static void Registrar(string tela) { lock (_trava) _migradas.Add(tela); }
    public static bool EstaMigrada(string? tela) { lock (_trava) return tela != null && _migradas.Contains(tela); }
    public static int Quantas { get { lock (_trava) return _migradas.Count; } }
    /// <summary>Só testes.</summary>
    internal static void LimparParaTeste() { lock (_trava) _migradas.Clear(); }
}

/// <summary>O que fazer com uma queda de processo da WebView2.</summary>
internal enum DecisaoDaQueda { Ignorar, Recarregar, Fallback }

/// <summary>
/// O estado da casca na sessão (spec 048, 3.2), sem janela nem navegador, para os testes conferirem as regras: queda só do <b>renderizador</b> recarrega a página <b>uma vez</b>; queda do
/// <b>navegador</b> ou a segunda queda do renderizador vai para o WinForms (<c>processo_caiu</c>); <b>depois de 2 quedas na sessão o fallback é pegajoso</b> (fica no WinForms até reabrir o app).
/// Outras quedas (GPU, utilitário, quadro) a WebView2 resolve sozinha e não contam. As quedas contam todas juntas, do renderizador ou do navegador.
/// </summary>
internal sealed class EstadoDaCasca
{
    readonly HashSet<MotivoDoFallbackWeb> _relatados = [];

    public int Quedas { get; private set; }
    /// <summary>Duas quedas na sessão: a casca não abre mais até o app ser reaberto (nem a troca da chave a traz de volta).</summary>
    public bool Pegajoso => Quedas >= 2;
    /// <summary>O último motivo de fallback da sessão (nulo se nunca houve).</summary>
    public MotivoDoFallbackWeb? Fallback { get; private set; }
    bool _aguardaSair, _recarregando;

    /// <summary>A primeira página da casca das telas carregou nesta sessão (só marca; ver <see cref="FalhasDaCasca.AoFecharSessao"/>).</summary>
    public bool AbriuBem { get; private set; }
    public void RegistrarAberturaBoa() => AbriuBem = true;

    bool _contouNoPc;
    /// <summary>Verdadeiro uma vez só por sessão: a falha desta sessão já soma no contador do PC (spec 053, 4.5).</summary>
    public bool ContarNoPc() { if (_contouNoPc) return false; _contouNoPc = true; return true; }

    /// <summary>A navegação do recarregamento terminou (bem ou mal): a página nova é outra vida, e uma queda dela conta de novo.</summary>
    public void PaginaRecarregada() => _recarregando = false;

    /// <summary>
    /// A casca pode abrir? Só queda de processo se perdoa, e uma vez (spec 048, 3.2): com uma queda, a próxima entrada numa tela migrada tenta de novo; com duas, pegajoso até reabrir o app.
    /// <c>runtime_ausente</c>, <c>criar_falhou</c> e <c>criar_demorou</c> NÃO se tentam de novo na sessão: o runtime não aparece sozinho, e cada tentativa que demora custaria outros 10 s de espera na cara da pessoa.
    /// </summary>
    public bool PodeAbrir => !Pegajoso && Fallback is null or MotivoDoFallbackWeb.ProcessoCaiu;

    /// <summary>
    /// A tela atual pede a casca? <paramref name="telaMigrada"/>: a tela atual é uma das migradas. Depois de um fallback a casca só volta quando a pessoa sair da tela migrada e entrar de novo
    /// (senão o app reabriria o navegador na hora, no meio da queda).
    /// </summary>
    public bool PodeEntrar(bool telaMigrada)
    {
        if (!telaMigrada) { _aguardaSair = false; return false; }
        return !_aguardaSair && PodeAbrir;
    }

    public DecisaoDaQueda AoCair(CoreWebView2ProcessFailedKind tipo)
    {
        bool navegador = tipo == CoreWebView2ProcessFailedKind.BrowserProcessExited;
        bool renderizador = tipo is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive;
        if (!navegador && !renderizador) return DecisaoDaQueda.Ignorar;
        // a mesma vida da página pode avisar duas vezes (travou e depois caiu): enquanto o recarregamento não termina, o renderizador que avisa de novo é o mesmo e não conta outra queda
        if (renderizador && _recarregando) return DecisaoDaQueda.Ignorar;
        Quedas++;
        if (renderizador && Quedas < 2 && !navegador) _recarregando = true;
        if (navegador || Quedas >= 2) return DecisaoDaQueda.Fallback; // quem desmonta a casca chama RegistrarFalha(ProcessoCaiu)
        return DecisaoDaQueda.Recarregar;
    }

    /// <summary>A casca voltou ao WinForms (runtime, criação ou queda). As quedas já foram contadas em <see cref="AoCair"/>.</summary>
    public void RegistrarFalha(MotivoDoFallbackWeb motivo) { Fallback = motivo; _aguardaSair = true; _recarregando = false; }

    /// <summary>O sinal da telemetria sai uma vez por motivo na sessão (queda de processo, no máximo 2 mesmo): uma tela que tenta abrir de novo não pode encher a fila.</summary>
    public bool DeveRelatar(MotivoDoFallbackWeb motivo) => motivo == MotivoDoFallbackWeb.ProcessoCaiu || _relatados.Add(motivo);
}

/// <summary>A tecla que a página recebeu e que é do app, não da página.</summary>
internal enum AcaoDeTecla { Nenhuma, MaisEscala, MenosEscala, EscalaPadrao, Esc }

/// <summary>Quais teclas (códigos virtuais do Windows) a casca entrega ao app: as mesmas do <c>MainForm.Escala.cs</c> (Ctrl +/−/0, com o teclado numérico) e o Esc da tela cheia do palco.</summary>
internal static class TeclasDaCasca
{
    public static AcaoDeTecla Mapear(uint teclaVirtual, bool ctrl, bool alt)
    {
        if (teclaVirtual == 0x1B && !ctrl && !alt) return AcaoDeTecla.Esc;
        if (!ctrl || alt) return AcaoDeTecla.Nenhuma;
        return teclaVirtual switch
        {
            0xBB or 0x6B => AcaoDeTecla.MaisEscala, // VK_OEM_PLUS, VK_ADD
            0xBD or 0x6D => AcaoDeTecla.MenosEscala, // VK_OEM_MINUS, VK_SUBTRACT
            0x30 or 0x60 => AcaoDeTecla.EscalaPadrao, // 0 e NUMPAD0
            _ => AcaoDeTecla.Nenhuma,
        };
    }
}

internal enum ResultadoDaCriacao { Ok, Falhou, Demorou }

/// <summary>A criação da WebView2 com prazo: <c>EnsureCoreWebView2Async</c> pode nunca voltar (runtime em atualização, antivírus segurando o navegador), e a casca não pode esperar para sempre.</summary>
internal static class CriacaoComLimite
{
    public static async Task<(ResultadoDaCriacao Resultado, Exception? Erro)> ExecutarAsync(Func<Task> criar, TimeSpan limite)
    {
        Task tarefa;
        try { tarefa = criar(); }
        catch (Exception e) { return (ResultadoDaCriacao.Falhou, e); }
        if (await Task.WhenAny(tarefa, Task.Delay(limite)) != tarefa)
        {
            _ = tarefa.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously); // a que terminar depois não vira exceção sem dono
            return (ResultadoDaCriacao.Demorou, null);
        }
        try { await tarefa; return (ResultadoDaCriacao.Ok, null); }
        catch (Exception e) { return (ResultadoDaCriacao.Falhou, e); }
    }
}

/// <summary>
/// A casca WebView2 da interface (spec 048, F2): um controle WebView2 na área da tela, com uma página só, sobre a infraestrutura de <c>Ui/Web/</c> (um ambiente, o servidor de recursos, as travas, a
/// política de suspensão). A <c>MainForm</c> continua sendo a janela e dona de tudo (conta, live, player): a casca só desenha. Só nasce com a chave ligada e uma tela migrada na vista (<see cref="TelasDaCasca"/>).
/// <para>Quando não dá, volta ao WinForms <b>sem janela de erro</b>, com o motivo no log e na telemetria (<see cref="MotivoDoFallbackWeb"/>; ver <see cref="EstadoDaCasca"/> para as quedas).</para>
/// <para>Teclado: Ctrl +/−/0 e Esc vão para o app (<see cref="AoPassoDeEscala"/> e companhia); o Tab sai da página para o controle nativo seguinte ou anterior. Escala: o <c>ZoomFactor</c> é a escala
/// efetiva do app (a do usuário e a compensação de 1,12 do <c>UiScale</c>), uma fonte só. Crie e chame na thread da tela.</para>
/// </summary>
internal sealed class CascaWeb : IDisposable
{
    /// <summary>O endereço de mentira da casca (nunca resolve na rede).</summary>
    public const string HostDeMentira = "interface.streemu.invalid";

    /// <summary>O prazo da criação (spec 048, 3.2). Só os testes encurtam.</summary>
    public static TimeSpan LimiteDeCriacao { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>O estado da sessão: quedas, fallback em vigor, sinais já mandados. Um por processo.</summary>
    public static EstadoDaCasca Sessao { get; private set; } = new();

    /// <summary>De onde saem os arquivos da página (o caminho sem a barra do começo): o pacote da interface web embutido no exe (<see cref="RecursosWeb"/>, F3). Só é lido com a casca de pé (chave ligada).</summary>
    public static Func<string, byte[]?> LerRecurso { get; set; } = LerRecursoPadrao;

    /// <summary>O pacote da interface e, além dele, as camadas das cartas e o motor da ênfase (<see cref="ArtesDaCasca"/>).</summary>
    internal static byte[]? LerRecursoPadrao(string caminho) => RecursosWeb.Ler(caminho) ?? ArtesDaCasca.Ler(caminho);

    /// <summary>Quem grava o evento de telemetria (a sessão da <c>MainForm</c>). Nulo = nada é registrado (testes, diagnóstico sem sessão).</summary>
    public static Action<string, JsonObject>? Telemetria { get; set; }

    /// <summary>A janela principal foi descartada: solta a telemetria (que aponta para a sessão dela) e zera o estado da sessão, para uma janela nova (testes) não herdar nada.</summary>
    internal static void EncerrarSessao() { Telemetria = null; Sessao = new EstadoDaCasca(); }

    /// <summary>Só testes: um estado novo (ou o dado) e a telemetria e o prazo de volta ao normal.</summary>
    internal static void ReiniciarParaTeste(EstadoDaCasca? estado = null)
    {
        Sessao = estado ?? new EstadoDaCasca();
        FalhasDaCasca.ZerarParaTeste();
        Telemetria = null;
        LimiteDeCriacao = TimeSpan.FromSeconds(10);
        LerRecurso = _ => null;
    }

    readonly Control _host;
    /// <summary>Só a segunda WebView2 (a barra lateral, F8b) tem o seu próprio estado de queda e fallback: a barra cair não pode trancar a casca das telas, nem o contrário. Nulo = o estado da sessão.</summary>
    readonly EstadoDaCasca? _estadoProprio;
    readonly string _nomeAcessivel;
    EstadoDaCasca Estado => _estadoProprio ?? Sessao;
    readonly Func<string> _pagina;
    readonly Func<double> _escala;
    Color _fundo;
    readonly ServidorDeRecursos _servidor;
    WebView2? _web;
    TravasDaWeb? _travas;
    PoliticaDeSuspensao? _politica;
    string? _html;
    Action? _aoMudarTema;
    bool _descartada, _caiu, _reservou, _liberou, _primeiraNavegacao = true, _olhando = true;

    /// <param name="host">O painel que recebe o navegador (ocupa a área da tela; o dono decide quando ele aparece).</param>
    /// <param name="pagina">O HTML da página (com os caminhos relativos; o servidor os põe no endereço de mentira).</param>
    /// <param name="escala">A escala efetiva do app agora (<c>UiScale.Factor</c>).</param>
    /// <param name="novidades">De onde a ponte lê a tela Novidades (F5); nulo nos testes que não a usam.</param>
    /// <param name="config">De onde a ponte lê e para onde grava as Configurações (F6); nulo nos testes que não a usam.</param>
    /// <param name="telaAtual">A tela da casca à vista agora (F6): o <c>app.iniciar</c> a devolve para a página abrir na tela certa.</param>
    /// <param name="diagnostico">De onde a ponte lê e para onde grava o Diagnóstico das Configurações (F9); nulo nos testes que não o usam.</param>
    /// <param name="perfil">De onde a ponte lê e para onde grava o Perfil das Configurações (F7); nulo nos testes que não o usam.</param>
    /// <param name="barra">De onde a ponte lê e para onde manda os cliques da barra lateral (F8b); nulo nas telas da casca.</param>
    /// <param name="estadoProprio">Estado de queda e fallback só desta WebView2 (a barra); nulo = o da sessão (as telas da casca).</param>
    /// <param name="telaIdAtual">De quem é o fichário à vista (F7b); nulo nas outras telas.</param>
    /// <param name="nomeAcessivel">O nome que o leitor de tela diz do navegador.</param>
    public CascaWeb(Control host, Func<string> pagina, Func<double> escala, Color fundo, FonteDeNovidades? novidades = null, FonteDeConfig? config = null, Func<string?>? telaAtual = null, FonteDeDiagnostico? diagnostico = null, FonteDePerfil? perfil = null,
        FonteDeBarra? barra = null, EstadoDaCasca? estadoProprio = null, string nomeAcessivel = "Interface do Streemu", Func<string?>? telaIdAtual = null)
    {
        _host = host; _pagina = pagina; _escala = escala; _fundo = fundo; _estadoProprio = estadoProprio; _nomeAcessivel = nomeAcessivel;
        _servidor = new ServidorDeRecursos(HostDeMentira, "", c => LerRecurso(c), TipoDe);
        _ponte = new Ponte(_servidor.Origem, () => PaginaEntregue, () => Theme.IsLight ? "claro" : "escuro", Program.Version, Log.Info, novidades, config) { TelaAtual = telaAtual, Diagnostico = diagnostico, Perfil = perfil, Barra = barra, TelaIdAtual = telaIdAtual };
    }

    readonly Ponte _ponte;
    /// <summary>A ponte com a página (CONTRATO-INTERFACE, seções 1 e 2): contadores e filtro para os testes.</summary>
    internal Ponte Ponte => _ponte;

    /// <summary>A página da casca já foi entregue ao navegador e a casca segue de pé: só então o <c>about:blank</c> da <c>NavigateToString</c> vale como origem da mensagem (<see cref="Ponte"/>).</summary>
    bool PaginaEntregue => _html != null && !Abandonada;

    /// <summary>A página carregou (também depois de um recarregamento por queda do renderizador).</summary>
    public event Action? PaginaPronta;
    /// <summary>A casca desistiu e voltou ao WinForms: o dono mostra a tela de sempre. Dispara uma vez, na thread da tela (quando o dono criou o controle com a janela).</summary>
    public event Action<MotivoDoFallbackWeb>? CaiuParaWinForms;

    /// <summary>Ctrl + / Ctrl − (+1 / −1), Ctrl 0 e Esc: o dono liga ao <c>MainForm.Escala.cs</c> e ao <c>SairDaTelaCheiaDoPalco</c>. O Esc devolve se o app usou a tecla; se não, ela segue para a página.</summary>
    public Action<int>? AoPassoDeEscala { get; set; }
    public Action? AoEscalaPadrao { get; set; }
    public Func<bool>? AoEsc { get; set; }

    public bool EmPe => _web?.CoreWebView2 != null && !_caiu && !_descartada;
    public bool Suspensa => _politica?.Suspensa == true;
    internal WebView2? Navegador => _web;

    /// <summary>
    /// Sobe a casca. Devolve verdadeiro se o navegador abriu e a página foi entregue; falso se voltou ao WinForms (o motivo já foi ao log e à telemetria, e <see cref="CaiuParaWinForms"/> disparou)
    /// ou se a sessão está pegajosa. Nunca lança.
    /// </summary>
    public async Task<bool> IniciarAsync()
    {
        try
        {
            if (_descartada) return false;
            if (!Estado.PodeAbrir) return false;
            if (!AmbienteWeb.Disponivel()) { Falhar(MotivoDoFallbackWeb.RuntimeAusente); return false; }
            AmbienteWeb.Reservar(); // ANTES do ambiente: a pasta temporária do teste não pode ser apagada no meio da criação
            _reservou = true;
            var (resultado, erro) = await CriacaoComLimite.ExecutarAsync(CriarAsync, LimiteDeCriacao);
            if (resultado == ResultadoDaCriacao.Demorou) { Falhar(MotivoDoFallbackWeb.CriarDemorou); return false; }
            if (resultado == ResultadoDaCriacao.Falhou) { Falhar(MotivoDoFallbackWeb.CriarFalhou, erro?.GetType().Name); return false; }
            return EmPe;
        }
        catch (Exception e)
        {
            Falhar(MotivoDoFallbackWeb.CriarFalhou, e.GetType().Name);
            return false;
        }
    }

    bool Abandonada => _caiu || _descartada;

    /// <summary>O tema do app mudou: o fundo que a WebView2 mostra antes de a página pintar acompanha (a página já troca o dela pelo CSS). No-op com a mesma cor.</summary>
    public void DefinirFundo(Color fundo)
    {
        if (fundo == _fundo) return;
        _fundo = fundo;
        if (_web != null) _web.DefaultBackgroundColor = fundo;
    }

    async Task CriarAsync()
    {
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_SEM_WEBVIEW2") == "falha" && Binarios.SubstituicaoLiberada) throw new InvalidOperationException("falha de teste"); // o caminho de volta com a janela já aberta
        var ambiente = await AmbienteWeb.ObterAsync();
        if (Abandonada) return;
        var web = _web = new WebView2 { DefaultBackgroundColor = _fundo, AccessibleName = _nomeAcessivel, TabStop = true, Dock = DockStyle.Fill };
        _host.Controls.Add(web);
        await web.EnsureCoreWebView2Async(ambiente);
        if (Abandonada) { LimparNavegador(); return; } // a criação passou do prazo e só agora voltou: o fallback já foi dado
        Configurar(web);
        _html = _servidor.PaginaComEndereco(_pagina());
        web.CoreWebView2.NavigateToString(_html);
    }

    void Configurar(WebView2 web)
    {
        var core = web.CoreWebView2;
        // o ambiente pode ter sido esquecido ao cair: a trava só deixa passar a página que o app entrega
        _travas = TravasDaWeb.Aplicar(core, _servidor, motivo => Log.Info($"Interface web: {motivo}."));
        core.NavigationCompleted += (_, e) => AoNavegar(e.IsSuccess, e.WebErrorStatus);
        core.ProcessFailed += (_, e) => AoCair(e.ProcessFailedKind);
        core.WebMessageReceived += (_, e) => AoReceberMensagem(e);
        _aoMudarTema = () => { if (_ponte.EventoDeTema() is { } evento) Adiar(() => Postar(evento)); }; // o tema muda na thread da tela; o evento segue o que a página já pode ler
        Theme.Changed += _aoMudarTema;
        // o controle WinForms repassa o AcceleratorKeyPressed do navegador como KeyDown (e copia o Handled de volta) e já trata o MoveFocusRequested (o Tab sai da página
        // para o controle nativo seguinte ou anterior): aqui só se escolhe o que é do app
        web.KeyDown += (_, e) => { if (TratarTecla((uint)e.KeyCode, e.Control, e.Alt)) e.Handled = true; };
        _politica = new PoliticaDeSuspensao(new AlvoWebView2(core));
        AtualizarEscala();
        if (!_olhando) DefinirOlhando(false);
    }

    void AoNavegar(bool ok, CoreWebView2WebErrorStatus erro)
    {
        if (Abandonada) return;
        bool primeira = _primeiraNavegacao;
        Estado.PaginaRecarregada();
        if (ok)
        {
            _primeiraNavegacao = false;
            if (primeira && _estadoProprio == null) Estado.RegistrarAberturaBoa(); // só marca a sessão: o contador do PC zera no FIM de uma sessão sem queda (FalhasDaCasca.AoFecharSessao), não aqui
            PaginaPronta?.Invoke();
            return;
        }
        if (primeira) { _primeiraNavegacao = false; Adiar(() => Falhar(MotivoDoFallbackWeb.CriarFalhou, $"navegação {erro}")); }
        else Log.Info($"Interface web: a navegação falhou ({erro}).");
    }

    // ------------------------------------------------------------------ ponte

    void AoReceberMensagem(CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (Abandonada) return;
        try
        {
            if (_ponte.Receber(e.Source, e.WebMessageAsJson) is { } resposta) Postar(resposta);
        }
        catch (Exception ex) { Log.Info($"Interface web: a ponte não respondeu ({ex.GetType().Name})."); } // a página nunca derruba o app
    }

    void Postar(string json)
    {
        if (Abandonada || _web?.CoreWebView2 is not { } core) return;
        try { core.PostWebMessageAsJson(json); }
        catch (Exception ex) { Log.Info($"Interface web: a ponte não enviou a mensagem ({ex.GetType().Name})."); }
    }

    /// <summary>Manda um evento à página (CONTRATO, seção 1). Só os da lista fechada da <see cref="Ponte"/>; com IP inteiro ou token nos dados ele é suprimido. Chame na thread da tela.</summary>
    internal void EmitirEvento(string tipo, JsonObject dados)
    {
        if (_ponte.Evento(tipo, dados) is { } evento) Postar(evento);
    }

    /// <summary>Manda o <c>config.mudou</c> com o estado de agora (as opções mudaram pela página, pela tela WinForms ou por outra parte do app). Sem fonte de Configurações não manda nada. Chame na thread da tela.</summary>
    internal void EmitirConfigMudou()
    {
        if (_ponte.EventoDeConfig() is { } evento) Postar(evento);
    }

    /// <summary>Manda o <c>diag.mudou</c> com o estado de agora (o modo, o resumo, o interruptor da série ou o histórico mudaram). Sem fonte do Diagnóstico não manda nada. Chame na thread da tela.</summary>
    internal void EmitirDiagMudou(DiagnosticoParaAPagina? montado = null)
    {
        if (_ponte.EventoDeDiagnostico(montado) is { } evento) Postar(evento);
    }

    /// <summary>Manda o <c>perfil.mudou</c> (<c>quem</c>: <c>eu</c>, <c>sala</c> ou <c>fichario</c> com o id): a página pergunta de novo o que corresponde. Sem fonte do Perfil não manda nada. Chame na thread da tela.</summary>
    internal void EmitirPerfilMudou(string quem, string? id = null, bool? leve = null, bool? som = null, bool? transmitindo = null, bool? foco = null)
    {
        if (_ponte.EventoDePerfil(quem, id, leve, som, transmitindo, foco) is { } evento) Postar(evento);
    }

    /// <summary>Manda o <c>barra.mudou</c> com o estado dado (a barra lateral mudou). Sem fonte da barra não manda nada. Chame na thread da tela.</summary>
    internal void EmitirBarraMudou(EstadoDaBarraParaAPagina estado)
    {
        if (_ponte.EventoDeBarra(estado) is { } evento) Postar(evento);
    }

    /// <summary>Avisa a página de que a pessoa entrou numa tela da casca (<c>tela.aberta</c>). Chame na thread da tela.</summary>
    internal void EmitirTelaAberta(string tela, string? id = null)
    {
        if (_ponte.EventoDeTela(tela, id) is { } evento) Postar(evento);
    }

    /// <summary>Avisa a página de que o app saiu da casca para uma tela WinForms (<c>tela.fechada</c>): ela solta o fichário. Chame na thread da tela.</summary>
    internal void EmitirTelaFechada()
    {
        if (_ponte.EventoDeTelaFechada() is { } evento) Postar(evento);
    }

    // ------------------------------------------------------------------ queda do processo

    internal void AoCair(CoreWebView2ProcessFailedKind tipo)
    {
        if (Abandonada) return;
        switch (Estado.AoCair(tipo))
        {
            case DecisaoDaQueda.Recarregar:
                Log.Info($"Interface web: o renderizador caiu ({tipo}); recarrego a página uma vez.");
                Adiar(RecarregarPagina);
                break;
            case DecisaoDaQueda.Fallback:
                Adiar(() => Falhar(MotivoDoFallbackWeb.ProcessoCaiu, tipo.ToString()));
                break;
        }
    }

    void RecarregarPagina()
    {
        if (Abandonada || _web?.CoreWebView2 is not { } core || _html == null) return;
        try
        {
            _travas?.PermitirNovaEntrega(); // a trava da página entregue já fechou: a mesma página volta a poder ser entregue
            core.NavigateToString(_html);
        }
        catch (Exception e) { Falhar(MotivoDoFallbackWeb.ProcessoCaiu, e.GetType().Name); }
    }

    /// <summary>Quem desmonta o navegador não pode fazê-lo de dentro do evento dele: o dono da thread da tela faz logo depois.</summary>
    void Adiar(Action acao)
    {
        if (_host.IsHandleCreated && !_host.IsDisposed)
        {
            try { _host.BeginInvoke(acao); return; }
            catch (InvalidOperationException) { /* a janela está fechando: faz aqui mesmo */ }
        }
        acao();
    }

    void Falhar(MotivoDoFallbackWeb motivo, string? detalhe = null)
    {
        if (Abandonada) return;
        _caiu = true;
        Estado.RegistrarFalha(motivo);
        // spec 053, 4.5: 3 seguidas e este PC fica na WinForms. Sem o runtime não conta: AmbienteWeb.Disponivel() decide isso a cada abertura (instalou o WebView2, a casca volta sozinha).
        // A barra tem fallback próprio e não entra. Só o motivo (código fechado) e o "desistiu" vão ao log e à telemetria abaixo
        // Uma sessão que caiu soma UMA (duas quedas de navegador na mesma sessão não somam duas), mesmo que a casca tenha aberto bem antes
        bool contou = _estadoProprio == null && motivo != MotivoDoFallbackWeb.RuntimeAusente && Estado.ContarNoPc();
        if (contou) FalhasDaCasca.RegistrarFalha();
        bool pcDesistiu = contou && FalhasDaCasca.PcDesistiu;
        if (motivo is MotivoDoFallbackWeb.CriarFalhou or MotivoDoFallbackWeb.CriarDemorou) AmbienteWeb.Esquecer(); // um ambiente velho pode travar em vez de lançar: a próxima tentativa recria
        Log.Info($"Interface web: voltei para a interface de sempre ({InterfaceWebFallback.Codigo(motivo)}{(detalhe == null ? "" : ", " + detalhe)}). A conta, a live e o player não dependem da página.");
        if (Estado.DeveRelatar(motivo))
        {
            try { Telemetria?.Invoke(InterfaceWebFallback.Tipo, InterfaceWebFallback.Evento(motivo, Estado.Quedas, _estadoProprio != null ? SuperficieWeb.Barra : SuperficieWeb.Casca, pcDesistiu)); } // só a barra tem estado próprio
            catch (Exception) { /* telemetria nunca vira erro para a pessoa */ }
        }
        Soltar();
        try { CaiuParaWinForms?.Invoke(motivo); }
        catch (Exception e) { Log.Info($"Interface web: o app não conseguiu mostrar a tela de sempre ({e.GetType().Name})."); }
    }

    // ------------------------------------------------------------------ teclado e foco

    /// <summary>A tecla é do app? Se for, chama a ação e devolve verdadeiro (o navegador a descarta). Teclas da página (Tab, setas, letras, Esc sem uso no app) seguem para ela.</summary>
    internal bool TratarTecla(uint teclaVirtual, bool ctrl, bool alt)
    {
        switch (TeclasDaCasca.Mapear(teclaVirtual, ctrl, alt))
        {
            case AcaoDeTecla.MaisEscala when AoPassoDeEscala != null: AoPassoDeEscala(+1); return true;
            case AcaoDeTecla.MenosEscala when AoPassoDeEscala != null: AoPassoDeEscala(-1); return true;
            case AcaoDeTecla.EscalaPadrao when AoEscalaPadrao != null: AoEscalaPadrao(); return true;
            case AcaoDeTecla.Esc when AoEsc != null: return AoEsc();
            default: return false;
        }
    }

    /// <summary>Põe o foco do teclado na página.</summary>
    public void Focar() => _web?.Focus();

    // ------------------------------------------------------------------ escala e suspensão

    /// <summary>A escala do app mudou (Ctrl +/−/0, outro monitor): o <c>ZoomFactor</c> segue. Uma fonte só: a mesma que desenha o WinForms.</summary>
    public void AtualizarEscala()
    {
        if (_web?.CoreWebView2 == null || Abandonada) return;
        try { _web.ZoomFactor = Math.Clamp(_escala(), 0.25, 5.0); }
        catch (Exception e) { Log.Info($"Interface web: a escala não valeu ({e.GetType().Name})."); }
    }

    /// <summary>
    /// A página está à vista? Falso quando a janela está minimizada ou escondida na bandeja, ou a tela não é a da casca: depois de uns 5 s o navegador é suspenso (<see cref="PoliticaDeSuspensao"/>).
    /// O <c>TrySuspendAsync</c> só funciona com o controle escondido: por isso o controle é escondido antes de a política contar, e mostrado antes de ela retomar.
    /// </summary>
    public void DefinirOlhando(bool olhando)
    {
        _olhando = olhando;
        if (_web == null || _politica == null || Abandonada) return;
        if (olhando) { _web.Visible = true; _politica.AoMostrar(); }
        else { _web.Visible = false; _politica.AoEsconder(); }
    }

    // ------------------------------------------------------------------ só testes (STREEMU_TEST_CASCA_PAGINA, tests/StreemuInterface)

    public Task<string> ExecutarAsync(string script) => _web?.CoreWebView2 is { } web ? web.ExecuteScriptAsync(script) : Task.FromResult("");

    /// <summary>Uma tecla de verdade para a página, pelo protocolo do navegador (sem foco do Windows nem teclado do usuário). Só testes.</summary>
    internal Task<string> TeclaParaAPaginaAsync(string tipo, string key, int vk, int modificadores = 0) =>
        _web?.CoreWebView2 is { } web
            ? web.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", new JsonObject
            {
                ["type"] = tipo, ["key"] = key, ["windowsVirtualKeyCode"] = vk, ["nativeVirtualKeyCode"] = vk, ["modifiers"] = modificadores,
            }.ToJsonString())
            : Task.FromResult("");

    public void Dispose()
    {
        if (_descartada) return;
        _descartada = true;
        Soltar();
    }

    void Soltar()
    {
        if (_aoMudarTema != null) { Theme.Changed -= _aoMudarTema; _aoMudarTema = null; }
        _politica?.Dispose(); _politica = null;
        LimparNavegador();
        if (_reservou && !_liberou) { _liberou = true; AmbienteWeb.Liberar(); }
    }

    void LimparNavegador()
    {
        var web = _web;
        _web = null;
        if (web == null) return;
        try { if (!_host.IsDisposed) _host.Controls.Remove(web); web.Dispose(); }
        catch (Exception e) { Log.Info($"Interface web: o navegador não saiu limpo ({e.GetType().Name})."); }
    }

    static string TipoDe(string caminho) => Path.GetExtension(caminho).ToLowerInvariant() switch
    {
        ".html" => "text/html; charset=utf-8",
        ".js" or ".mjs" => "text/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".json" => "application/json; charset=utf-8",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".woff2" => "font/woff2",
        _ => "application/octet-stream",
    };
}

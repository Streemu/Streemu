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
/// Desde 2026-12-23 o PC LEMBRA a última resposta confirmada do servidor (<c>AppState.InterfaceWebLembrada</c>): sem resposta, com erro, sem conta ou em conta trocada vale a lembrada, e o app já abre
/// (e mostra a entrada) na interface nova. "Não liberado" explícito apaga a lembrança na hora e desliga; com o app ocupado, a tela só troca quando ele parar (4.6). Desde a 1.0.1, instalação nova com o WebView2 nasce ligada (spec 053, 4.12).
/// Desde a spec 053, 4.13 (interface nova como padrão), o PC que já existia e tem o WebView2 também abre nela uma vez, antes de ler a conta (<c>AppState.InterfacePadraoAplicada</c>).
/// </summary>
internal static class ChaveInterfaceWeb
{
    static bool? _doServidor; // o que o servidor disse da conta de agora; nulo = ainda não disse (vale o lembrado)
    static bool _lembrada;
    static bool _instalacaoNova; // spec 053, 4.12: até a primeira resposta definitiva do servidor
    static bool _ligouPeloPadrao; // spec 053, 4.13: esta abertura é a primeira deste PC na interface nova
    static Action? _aoDecidirInstalacao, _aoAplicarPadrao;
    static bool _ultima;
    static readonly object _trava = new();

    /// <summary>A conta já foi lida nesta sessão (há resposta do servidor valendo)? Só para a telemetria dizer por que o PC está na interface antiga.</summary>
    internal static bool ServidorRespondeu { get { lock (_trava) return _doServidor != null; } }

    /// <summary>A resposta do servidor, ou, sem ela, a lembrada.</summary>
    static bool ChaveDoPc { get { lock (_trava) return _doServidor ?? _lembrada; } }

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

    /// <summary>O mesmo que <see cref="Ligada"/> sem a trava da live (nos dois sentidos) e sem mexer em nada: é a chave, não o que está na tela. Lida também pela telemetria, de outra thread.</summary>
    internal static bool LigadaNaChave => Efetiva(Environment.GetEnvironmentVariable("STREEMU_UI"), ChaveDoPc, FalhasDaCasca.PcDesistiu);

    /// <summary>
    /// A pessoa quer a interface nova (a chave da conta ou <c>STREEMU_UI</c>), com ou sem a desistência do PC: o aviso de falha e a nova tentativa perguntam isto. Quem desligou nas Configurações
    /// e ainda não reiniciou não quer.
    /// </summary>
    internal static bool QueridaNaConta
    {
        get
        {
            string? variavel = Environment.GetEnvironmentVariable("STREEMU_UI");
            return Efetiva(variavel, ChaveDoPc) && (variavel?.Trim().ToLowerInvariant() == "web" || InterfaceNova is not { Escolheu: true, Aceita: false });
        }
    }

    /// <summary>Verdadeiro se a interface web está ligada para esta conta e este PC (a chave; não diz se a casca está de pé: veja <see cref="CascaWeb.Sessao"/>).</summary>
    public static bool Ligada
    {
        get
        {
            string? variavel = Environment.GetEnvironmentVariable("STREEMU_UI");
            bool desistiu = FalhasDaCasca.PcDesistiu;
            bool quer = Efetiva(variavel, ChaveDoPc, desistiu);
            bool soDaConta = !quer && Efetiva(variavel, true, desistiu); // o "não" é só da chave da conta: com ela ligada, seria "sim" (winforms e PC desistido não)
            lock (_trava)
            {
                if (!_parado) // spec 053, 4.6: a casca não troca no meio da live
                {
                    // depois de decidida na sessão, ela não LIGA (aceitou e a live começou durante o POST). A primeira leitura da conta decide como no #627, mesmo ocupado (link de assistir)
                    if (quer && !_ligadaAplicada && _decidida) return false;
                    // nem DESLIGA por causa da conta (releitura de 5 em 5 min, primeira leitura depois da abertura forçada, troca de conta). Variável, PC desistido e falha da casca seguem na hora
                    if (soDaConta && _ligadaAplicada) return true;
                }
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

    /// <summary>O que o servidor disse da conta entrada (só a metade da chave; a variável pode mandar por cima). Sem resposta = falso, mesmo com o PC lembrando.</summary>
    public static bool DaConta { get { lock (_trava) return _doServidor == true; } }

    /// <summary>O que o PC lembra (a última resposta confirmada).</summary>
    public static bool Lembrada { get { lock (_trava) return _lembrada; } }

    /// <summary>A lembrança mudou. Quem guarda no disco ouve (<see cref="Ligar"/>).</summary>
    public static event Action<bool>? LembradaMudou;

    /// <summary>
    /// Liga a lembrança ao estado salvo: lê o que está lá (sem contar como a decisão do servidor) e grava cada mudança por <paramref name="salvar"/>. Devolve quem desfaz a ligação.
    /// Como o <see cref="FalhasDaCasca.Ligar"/>: chame antes de qualquer casca nascer; <paramref name="salvar"/> pode ser chamado de qualquer thread.
    /// </summary>
    /// <param name="temRuntime">O WebView2 existe neste PC? Só os testes trocam.</param>
    public static Action Ligar(AppState estado, Action<AppState> salvar, Func<bool>? temRuntime = null)
    {
        lock (_trava) { _lembrada = estado.InterfaceWebLembrada; _instalacaoNova = estado.InstalacaoNova; }
        Avisar();
        void Gravar(bool v) { estado.InterfaceWebLembrada = v; salvar(estado); }
        void Decidiu() { estado.InstalacaoNova = false; salvar(estado); }
        void Aplicou() { if (!estado.InterfacePadraoAplicada) { estado.InterfacePadraoAplicada = true; salvar(estado); } }
        LembradaMudou += Gravar;
        _aoDecidirInstalacao = Decidiu;
        _aoAplicarPadrao = Aplicou;
        // PC novo, ou PC que já existia e ainda não abriu na interface nova (4.13): abre nela antes de ler a conta; a resposta do servidor manda depois, como sempre.
        // Sem o runtime nada é marcado: vale quando ele existir (e o cartão oferece instalar).
        if ((estado.InstalacaoNova || !estado.InterfacePadraoAplicada) && (temRuntime ?? AmbienteWeb.Disponivel)())
        {
            // lido antes do Aplicou, que marca o campo. Vale mesmo com o PC já lembrando: é a primeira casca daqui (ex.: o WebView2 acabou de ser instalado), e o perfil nasce agora
            lock (_trava) _ligouPeloPadrao = !estado.InterfacePadraoAplicada;
            Aplicou(); // são duas gravações (esta e a do Lembrar): marcar primeiro, para um app fechado entre elas não voltar a forçar
            Lembrar(true);
            Avisar();
        }
        return () => { LembradaMudou -= Gravar; if (_aoDecidirInstalacao == Decidiu) _aoDecidirInstalacao = null; if (_aoAplicarPadrao == Aplicou) _aoAplicarPadrao = null; };
    }

    /// <summary>O perfil do WebView2 pode estar nascendo (instalação nova, ou a primeira abertura deste PC na interface nova): vale o prazo longo de criação.</summary>
    public static bool PrimeiraAbertura { get { lock (_trava) return _instalacaoNova || _ligouPeloPadrao; } }

    /// <summary>
    /// Instalação nova já aberta na interface nova, com uma conta convidada que nunca escolheu: o app aceita por ela (spec 053, 4.12; <see cref="InterfaceNovaPadrao"/>). Quem recusou, desligou ou não
    /// está convidado segue o que o servidor diz.
    /// </summary>
    public static bool AceitaPorPadrao(InterfaceNovaDaConta conta)
    {
        return InstalacaoNova && LigadaNaChave && conta is { Convite: true, Aceita: false, Escolheu: false };
    }

    /// <summary>Instalação nova, e o servidor ainda não deu a resposta definitiva de nenhuma conta.</summary>
    public static bool InstalacaoNova { get { lock (_trava) return _instalacaoNova; } }

    static void DecidirInstalacao()
    {
        lock (_trava) { if (!_instalacaoNova) return; _instalacaoNova = false; }
        try { _aoDecidirInstalacao?.Invoke(); }
        catch (Exception e) { Log.Info($"Interface web: não consegui guardar a escolha deste PC ({e.GetType().Name})."); }
    }

    static void Lembrar(bool valor)
    {
        lock (_trava) { if (_lembrada == valor) return; _lembrada = valor; }
        try { LembradaMudou?.Invoke(valor); }
        catch (Exception e) { Log.Info($"Interface web: não consegui guardar a escolha deste PC ({e.GetType().Name})."); }
    }

    /// <summary>A pessoa desligou a interface nova e o servidor gravou: a próxima abertura já vem na de sempre. A casca desta sessão segue até o reinício.</summary>
    public static void Esquecer()
    {
        lock (_trava) _doServidor ??= _lembrada; // sem leitura ainda, a de agora não muda por causa do esquecimento
        Lembrar(false);
        try { _aoAplicarPadrao?.Invoke(); } // escolheu a antiga: nenhuma abertura volta a forçar a nova
        catch (Exception e) { Log.Info($"Interface web: não consegui guardar a escolha deste PC ({e.GetType().Name})."); }
    }

    /// <summary>
    /// O convite e a escolha da interface nova na conta entrada (spec 053; <c>interfaceNova</c> da mesma resposta). Só informa: a casca segue <see cref="Ligada"/>. Sem leitura, sem conta ou em conta trocada = os dois falsos.
    /// Quem desenha o convite (fatia 4) confere também a live e o fallback do PC; sem o runtime (<see cref="AmbienteWeb.Disponivel"/>) o cartão é o que instala (4.10).
    /// </summary>
    public static InterfaceNovaDaConta InterfaceNova { get { lock (_trava) return _interfaceNova; } }
    static InterfaceNovaDaConta _interfaceNova;

    /// <summary>Dispara quando o valor de <see cref="Ligada"/> muda. Chamado na thread de quem leu a conta; quem ouve não deve assumir a thread da tela.</summary>
    public static event Action? Mudou;

    /// <summary>O que a leitura da conta disse (só resposta do servidor, nunca uma falha). Com o app ocupado, a casca não troca (spec 053, 4.6): desligar espera sempre; ligar espera depois da primeira leitura da sessão, que decide mesmo ocupado.</summary>
    public static void DefinirDaConta(bool liberado, InterfaceNovaDaConta interfaceNova = default)
    {
        lock (_trava) { _doServidor = liberado; _interfaceNova = interfaceNova; }
        Lembrar(liberado);
        DecidirInstalacao();
        Avisar();
        lock (_trava) _decidida = true;
    }

    /// <summary>Só a cópia do convite (a resposta do POST da escolha não traz <c>interfaceWeb</c>): a chave e a lembrança não mudam.</summary>
    public static void DefinirConvite(InterfaceNovaDaConta interfaceNova) { lock (_trava) _interfaceNova = interfaceNova; }

    /// <summary>Saiu da conta, trocou de conta ou a leitura falhou: a resposta da conta anterior cai e vale a lembrada (não conta como a decisão da sessão).</summary>
    public static void Zerar()
    {
        lock (_trava) { _doServidor = null; _interfaceNova = default; }
        Avisar();
    }

    /// <summary>Só testes: volta ao app parado e à casca nunca aplicada.</summary>
    internal static void ZerarParadoParaTeste() { lock (_trava) { _parado = true; _ligadaAplicada = false; _decidida = false; } }

    /// <summary>Só testes: instalação nova (nada lembrado, sem resposta do servidor, ninguém gravando).</summary>
    internal static void ReiniciarParaTeste()
    {
        LembradaMudou = null;
        _aoDecidirInstalacao = _aoAplicarPadrao = null;
        lock (_trava) _lembrada = _instalacaoNova = _ligouPeloPadrao = false;
        ZerarParadoParaTeste();
        Zerar();
    }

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
    public bool Pegajoso => FicariaPegajoso(0);
    /// <summary>Com as quedas de uma tentativa nova somadas (<see cref="Herdar"/>), a sessão fica pegajosa? Então a tentativa não pode virar a casca das telas.</summary>
    public bool FicariaPegajoso(int quedasDaTentativa) => Quedas + quedasDaTentativa >= 2;
    /// <summary>O último motivo de fallback da sessão (nulo se nunca houve ou se a casca se recuperou). Lido também pela thread da telemetria.</summary>
    public MotivoDoFallbackWeb? Fallback => _fallback < 0 ? null : (MotivoDoFallbackWeb)_fallback;
    volatile int _fallback = -1;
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
    /// Aqui <c>runtime_ausente</c>, <c>criar_falhou</c> e <c>criar_demorou</c> não reabrem a casca ao trocar de tela: a tela ficaria esperando outra vez na cara da pessoa. As duas de criação são
    /// tentadas de novo por fora, com a WinForms à vista (<see cref="TentativasDaCasca"/>); quando dá certo, <see cref="Recuperar"/>.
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

    /// <summary>Uma tentativa largada ou que falhou teve queda de processo: a sessão não fecha como boa (<see cref="FalhasDaCasca.AoFecharSessao"/>). Não soma às quedas, para não trancar a tentativa seguinte.</summary>
    public bool CaiuEmTentativa { get; private set; }
    public void AnotarQuedaEmTentativa() => CaiuEmTentativa = true;

    /// <summary>A tentativa virou a casca da sessão: as quedas dela (e o recarregamento em curso) passam a ser da sessão.</summary>
    public void Herdar(EstadoDaCasca tentativa) { Quedas += tentativa.Quedas; _recarregando = tentativa._recarregando; }

    /// <summary>
    /// A falta do runtime vista antes não se confirmou (spec 053, 4.10): a casca que ficou no WinForms por <c>runtime_ausente</c> passa a valer como criação que falhou, e a recuperação a tenta
    /// de novo. Falso se a falha era outra ou não havia.
    /// </summary>
    public bool FaltaNaoSeConfirmou()
    {
        if (Fallback != MotivoDoFallbackWeb.RuntimeAusente) return false;
        _fallback = (int)MotivoDoFallbackWeb.CriarFalhou;
        return true;
    }

    /// <summary>A casca voltou ao WinForms (runtime, criação ou queda). As quedas já foram contadas em <see cref="AoCair"/>.</summary>
    public void RegistrarFalha(MotivoDoFallbackWeb motivo) { _fallback = (int)motivo; _aguardaSair = true; _recarregando = false; }

    /// <summary>
    /// Uma nova tentativa abriu a casca: a falha de criação desta sessão deixa de valer (e, sem queda, a sessão fecha como boa e zera as falhas seguidas do PC, <see cref="FalhasDaCasca.AoFecharSessao"/>).
    /// As quedas de processo não se perdoam aqui, e o contador do PC já somado não muda (uma sessão soma uma só).
    /// </summary>
    public void Recuperar()
    {
        if (!TentativasDaCasca.SeTenta(Fallback)) return;
        _fallback = -1; _aguardaSair = false; _recarregando = false;
    }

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

    /// <summary>
    /// O prazo da criação (spec 048, 3.2). O longo vale onde o PC está reconhecidamente ocupado ou onde esperar não trava ninguém: a primeira criação da casca e da barra na abertura logo após uma
    /// atualização (<c>--atualizado</c>: antivírus e disco ainda no exe novo; em campo passou de 10 s e a pessoa ficou horas na interface antiga) e a tentativa nova, que corre atrás da WinForms.
    /// </summary>
    internal static TimeSpan PrazoDaCriacao(bool longo) => TimeSpan.FromSeconds(longo ? 20 : 10);

    static TimeSpan? _limiteDeCriacaoDoTeste;
    /// <summary>O prazo comum. Só os testes atribuem (encurtam), e aí vale para todas as cascas, também as de prazo longo.</summary>
    public static TimeSpan LimiteDeCriacao { get => _limiteDeCriacaoDoTeste ?? PrazoDaCriacao(false); set => _limiteDeCriacaoDoTeste = value; }
    readonly bool _prazoLongo;
    /// <summary>O prazo desta casca.</summary>
    internal TimeSpan Prazo => _limiteDeCriacaoDoTeste ?? PrazoDaCriacao(_prazoLongo);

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
        _limiteDeCriacaoDoTeste = null;
        PrazoDoInicio = TimeSpan.FromSeconds(15);
        LerRecurso = _ => null;
    }

    Control _host; // muda uma vez, quando uma casca de prova é promovida (Promover)
    /// <summary>Só a segunda WebView2 (a barra lateral, F8b) tem o seu próprio estado de queda e fallback: a barra cair não pode trancar a casca das telas, nem o contrário. Nulo = o estado da sessão.</summary>
    EstadoDaCasca? _estadoProprio;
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
    /// <param name="prazoLongo">A primeira criação da casca ou da barra logo depois de uma atualização ou numa instalação nova (quem cria é que sabe); a tentativa nova já o tem.</param>
    /// <param name="deProva">Nova tentativa da casca das telas com a WinForms à vista (<see cref="TentativasDaCasca"/>): estado próprio até <see cref="Promover"/>, para uma falha dela não somar no PC nem contar como tela web.</param>
    public CascaWeb(Control host, Func<string> pagina, Func<double> escala, Color fundo, FonteDeNovidades? novidades = null, FonteDeConfig? config = null, Func<string?>? telaAtual = null, FonteDeDiagnostico? diagnostico = null, FonteDePerfil? perfil = null,
        FonteDeBarra? barra = null, EstadoDaCasca? estadoProprio = null, string nomeAcessivel = "Interface do Streemu", Func<string?>? telaIdAtual = null, bool deProva = false, bool prazoLongo = false)
    {
        _prazoLongo = prazoLongo || deProva;
        _host = host; _pagina = pagina; _escala = escala; _fundo = fundo; _estadoProprio = deProva ? new EstadoDaCasca() : estadoProprio; _nomeAcessivel = nomeAcessivel;
        EmProva = deProva;
        _servidor = new ServidorDeRecursos(HostDeMentira, "", c => LerRecurso(c), TipoDe);
        _ponte = new Ponte(_servidor.Origem, () => PaginaEntregue, () => Theme.IsLight ? "claro" : "escuro", Program.Version, Log.Info, novidades, config) { TelaAtual = telaAtual, Diagnostico = diagnostico, Perfil = perfil, Barra = barra, TelaIdAtual = telaIdAtual,
            Superficie = barra != null ? "barra" : estadoProprio != null ? "janela" : "casca" };
        _ehBarra = barra != null;
        _principal = !deProva && (_ehBarra || estadoProprio == null);
        _ponte.Iniciada = AoIniciarAPagina;
        _ponte.Enviar = json => Adiar(() => Postar(json)); // a resposta de uma ação assíncrona, sempre na thread da tela
        _ponte.Adiar = Adiar; // e a ação começa fora do WebMessageReceived
    }

    readonly Ponte _ponte;
    /// <summary>A casca das telas ou a barra (não as janelas de menu e da faixa): são elas que dizem se a interface em uso é a web.</summary>
    bool _principal;
    readonly bool _ehBarra;
    bool _contadaEmPe;
    /// <summary>Depois de carregada e à vista, quanto a página tem para pedir o <c>app.iniciar</c> antes de virar <c>sem_inicio</c> na telemetria. Só observa.</summary>
    public static TimeSpan PrazoDoInicio { get; set; } = TimeSpan.FromSeconds(15); // só os testes encurtam
    System.Windows.Forms.Timer? _prazoDoInicio;
    bool _carregou, _iniciou, _semInicioRelatado;
    static int _instancias;
    /// <summary>Só em memória: separa a mesma queda avisada a várias cascas de duas quedas vistas pela mesma (<see cref="ErroWeb.DaQueda"/>).</summary>
    readonly int _instancia = Interlocked.Increment(ref _instancias);
    long _criacaoComecou;
    /// <summary>A ponte com a página (CONTRATO-INTERFACE, seções 1 e 2): contadores e filtro para os testes.</summary>
    internal Ponte Ponte => _ponte;

    /// <summary>A página da casca já foi entregue ao navegador e a casca segue de pé: só então o <c>about:blank</c> da <c>NavigateToString</c> vale como origem da mensagem (<see cref="Ponte"/>).</summary>
    bool PaginaEntregue => _html != null && !Abandonada;

    /// <summary>A página carregou (também depois de um recarregamento por queda do renderizador).</summary>
    public event Action? PaginaPronta;
    /// <summary>O renderizador caiu e a mesma página vai ser entregue de novo (antes da entrega: o que a página avisar depois é da vida nova).</summary>
    public event Action? PaginaVaiRecarregar;
    /// <summary>A casca desistiu e voltou ao WinForms: o dono mostra a tela de sempre. Dispara uma vez, na thread da tela (quando o dono criou o controle com a janela).</summary>
    public event Action<MotivoDoFallbackWeb>? CaiuParaWinForms;

    /// <summary>Ctrl + / Ctrl − (+1 / −1), Ctrl 0 e Esc: o dono liga ao <c>MainForm.Escala.cs</c> e ao <c>SairDaTelaCheiaDoPalco</c>. O Esc devolve se o app usou a tecla; se não, ela segue para a página.</summary>
    public Action<int>? AoPassoDeEscala { get; set; }
    public Action? AoEscalaPadrao { get; set; }
    public Func<bool>? AoEsc { get; set; }

    public bool EmPe => _web?.CoreWebView2 != null && !_caiu && !_descartada;
    /// <summary>Ainda é a tentativa nova, atrás da WinForms (não é a casca das telas).</summary>
    internal bool EmProva { get; private set; }
    /// <summary>A primeira navegação terminou bem.</summary>
    internal bool Carregou => _carregou;
    /// <summary>A página pediu o <c>app.iniciar</c> (é quando ela existe de verdade).</summary>
    internal bool Iniciou => _iniciou;
    /// <summary>O <c>app.iniciar</c> foi atendido.</summary>
    public event Action? PaginaIniciada;

    /// <summary>
    /// A tentativa nova deu certo: o navegador passa para o painel da casca das telas (a mesma página, sem recarregar) e ela vira a casca da sessão, que deixa de estar em falha.
    /// </summary>
    internal bool Promover(Control destino)
    {
        if (!EmProva || !EmPe || _web == null) return false;
        _ = destino.Handle; // o navegador precisa de um pai com janela, mesmo com o painel ainda escondido
        destino.Controls.Add(_web); // o que pode lançar vem antes de mudar o estado
        _web.TabStop = true;
        var daTentativa = _estadoProprio!;
        _host = destino;
        EmProva = false;
        _estadoProprio = null;
        _principal = true;
        _contadaEmPe = true;
        WebCusto.Entrou(false);
        Sessao.Recuperar();
        Sessao.Herdar(daTentativa); // uma queda do renderizador durante a tentativa conta na sessão: ela não fecha como "sem queda"
        Sessao.RegistrarAberturaBoa();
        return true;
    }
    /// <summary>Quedas de processo da tentativa nova, antes de virar a casca das telas.</summary>
    internal int QuedasDaTentativa => EmProva ? Estado.Quedas : 0;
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
            _criacaoComecou = System.Diagnostics.Stopwatch.GetTimestamp();
            var (resultado, erro) = await CriacaoComLimite.ExecutarAsync(CriarAsync, Prazo);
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
        // na prova o navegador fica fora do Tab: o TabStop = false do painel não tira o filho da ordem, e o foco cairia numa página que ninguém vê
        var web = _web = new WebView2 { DefaultBackgroundColor = _fundo, AccessibleName = _nomeAcessivel, TabStop = !EmProva, Dock = DockStyle.Fill };
        _host.Controls.Add(web);
        await web.EnsureCoreWebView2Async(ambiente);
        if (Abandonada) return; // a criação passou do prazo e só agora voltou: o fallback já foi dado e o controle, descartado (LimparNavegador)
        Configurar(web);
        AcompanharProcessos(ambiente);
        _html = _servidor.PaginaComEndereco(_pagina());
        web.CoreWebView2.NavigateToString(_html);
    }

    static readonly ConditionalWeakTable<CoreWebView2Environment, object> _acompanhados = new();

    /// <summary>Guarda para a telemetria os ids dos processos do ambiente, sempre que o WebView2 avisa que mudaram (na thread da tela). Só medição: falha aqui não derruba a casca.</summary>
    static void AcompanharProcessos(CoreWebView2Environment ambiente)
    {
        try
        {
            static void Anotar(CoreWebView2Environment a) => WebCusto.Processos([.. a.GetProcessInfos().Select(p => p.ProcessId)]);
            Anotar(ambiente);
            if (_acompanhados.TryGetValue(ambiente, out _)) return;
            _acompanhados.Add(ambiente, new object());
            ambiente.ProcessInfosChanged += (_, _) =>
            {
                try { Anotar(ambiente); }
                catch (Exception) { /* o ambiente pode estar saindo */ }
            };
        }
        catch (Exception e) { Log.Info($"Interface web: não consegui acompanhar os processos do navegador ({e.GetType().Name})."); }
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

    internal void AoNavegar(bool ok, CoreWebView2WebErrorStatus erro)
    {
        if (Abandonada) return;
        bool primeira = _primeiraNavegacao;
        Estado.PaginaRecarregada();
        if (ok)
        {
            _primeiraNavegacao = false;
            if (primeira && _principal)
            {
                _contadaEmPe = true;
                WebCusto.Entrou(_ehBarra);
            }
            _carregou = true;
            ArmarPrazoDoInicio();
            if (primeira && _estadoProprio == null) Estado.RegistrarAberturaBoa(); // só marca a sessão: o contador do PC zera no FIM de uma sessão sem queda (FalhasDaCasca.AoFecharSessao), não aqui
            PaginaPronta?.Invoke();
            return;
        }
        if (primeira) { _primeiraNavegacao = false; Adiar(() => Falhar(MotivoDoFallbackWeb.CriarFalhou, $"navegação {erro}")); }
        else Log.Info($"Interface web: a navegação falhou ({erro}).");
    }

    // ------------------------------------------------------------------ início da página (só medição)

    /// <summary>O <c>app.iniciar</c> foi atendido: é aqui que a casca abriu de verdade (a navegação termina mesmo com a página em branco).</summary>
    void AoIniciarAPagina()
    {
        _iniciou = true;
        CancelarPrazoDoInicio();
        if (_principal && _estadoProprio == null) WebCusto.Abriu(System.Diagnostics.Stopwatch.GetElapsedTime(_criacaoComecou).TotalMilliseconds);
        PaginaIniciada?.Invoke();
    }

    void ArmarPrazoDoInicio()
    {
        if (_semInicioRelatado || _iniciou || !_carregou || !_olhando || Abandonada || _prazoDoInicio != null) return;
        try
        {
            var prazo = _prazoDoInicio = new System.Windows.Forms.Timer { Interval = (int)PrazoDoInicio.TotalMilliseconds };
            prazo.Tick += (_, _) =>
            {
                CancelarPrazoDoInicio();
                if (_iniciou || !_olhando || Abandonada) return;
                _semInicioRelatado = true;
                ErroWeb.DaPonte(_ponte.Superficie, "app.iniciar", "sem_inicio");
            };
            prazo.Start();
        }
        catch (Exception e) { Log.Info($"Interface web: não consegui contar o prazo do início ({e.GetType().Name})."); }
    }

    void CancelarPrazoDoInicio()
    {
        var prazo = _prazoDoInicio;
        _prazoDoInicio = null;
        prazo?.Dispose();
    }

    // ------------------------------------------------------------------ ponte

    void AoReceberMensagem(CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (Abandonada) return;
        try
        {
            // arquivos soltos na página (postMessageWithAdditionalObjects): a mensagem só carrega os objetos; os caminhos ficam aqui até a ação pedir, nunca vão à página
            if (TemObjetos(e) || e.WebMessageAsJson == "\"arquivos.soltos\"")
            {
                _soltos.Chegaram(CaminhosSoltos(e), PaginaEntregue && _servidor.AceitaOrigemDaMensagem(e.Source));
                return;
            }
            string json = e.WebMessageAsJson;
            string? resposta = _ponte.Receber(e.Source, json);
            _soltos.Respondida(json, resposta);
            if (resposta != null) Postar(resposta);
        }
        catch (Exception ex) { Log.Info($"Interface web: a ponte não respondeu ({ex.GetType().Name})."); } // a página nunca derruba o app
    }

    readonly ArquivosSoltos _soltos = new();

    /// <summary>Os caminhos dos arquivos que a página acabou de soltar, uma vez só (a próxima leitura vem vazia). Só o app os vê.</summary>
    internal IReadOnlyList<string> PegarArquivosSoltos() => _soltos.Pegar();

    static bool TemObjetos(CoreWebView2WebMessageReceivedEventArgs e)
    {
        try { return e.AdditionalObjects?.Count > 0; }
        catch (Exception ex) when (ex is NotImplementedException or InvalidCastException or System.Runtime.InteropServices.COMException) { return false; } // runtime antigo sem os objetos
    }

    static IReadOnlyList<string> CaminhosSoltos(CoreWebView2WebMessageReceivedEventArgs e)
    {
        try { return e.AdditionalObjects?.OfType<CoreWebView2File>().Select(f => f.Path).Where(c => !string.IsNullOrEmpty(c)).ToList() ?? []; }
        catch (Exception ex) when (ex is NotImplementedException or InvalidCastException or System.Runtime.InteropServices.COMException) { return []; } // runtime antigo sem os objetos
    }

    void Postar(string json)
    {
        if (Abandonada || _web?.CoreWebView2 is not { } core) return;
        try { core.PostWebMessageAsJson(json); }
        catch (Exception ex) { Log.Info($"Interface web: a ponte não enviou a mensagem ({ex.GetType().Name})."); }
    }

    /// <summary>Manda um evento à página (CONTRATO, seção 1). Só os da lista fechada da <see cref="Ponte"/>; com IP inteiro ou token nos dados ele é suprimido. Chame na thread da tela.</summary>
    internal bool EmitirEvento(string tipo, JsonObject dados)
    {
        if (_ponte.Evento(tipo, dados) is not { } evento || !EmPe) return false;
        Postar(evento);
        return true;
    }

    /// <summary>O <c>&lt;nome&gt;.mudou</c> de um módulo registrado, se o estado mudou. Chame na thread da tela.</summary>
    internal void EmitirModuloMudou(string nome)
    {
        if (_ponte.EventoDeModulo(nome) is { } evento) Postar(evento);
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
    internal void EmitirTelaAberta(string tela, string? id = null, string? atelie = null)
    {
        if (_ponte.EventoDeTela(tela, id, atelie) is { } evento) Postar(evento);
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
        var decisao = Estado.AoCair(tipo);
        // telemetria: só observa, a decisão é a de cima. O renderizador ignorado é o mesmo que já contou (travou e depois caiu)
        bool renderizador = tipo is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive;
        if (!renderizador || decisao != DecisaoDaQueda.Ignorar) ErroWeb.DaQueda(_ponte.Superficie, NomeDaQueda(tipo), decisao == DecisaoDaQueda.Recarregar, _instancia);
        if (decisao != DecisaoDaQueda.Ignorar) { _carregou = false; _iniciou = false; CancelarPrazoDoInicio(); }
        switch (decisao)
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

    static string NomeDaQueda(CoreWebView2ProcessFailedKind tipo) => tipo switch
    {
        CoreWebView2ProcessFailedKind.GpuProcessExited => "gpu",
        CoreWebView2ProcessFailedKind.RenderProcessExited => "renderizador",
        CoreWebView2ProcessFailedKind.RenderProcessUnresponsive => "renderizador_travado",
        CoreWebView2ProcessFailedKind.BrowserProcessExited => "navegador",
        _ => "outro",
    };

    void RecarregarPagina()
    {
        if (Abandonada || _web?.CoreWebView2 is not { } core || _html == null) return;
        try
        {
            PaginaVaiRecarregar?.Invoke();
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

    /// <summary>A barra carregou e nunca avisou que desenhou (<see cref="PrazoDaBarraPronta"/>). Só a barra usa: ela tem estado próprio, então não soma queda à sessão nem ao PC.</summary>
    internal void DesistirSemPronta() => Falhar(MotivoDoFallbackWeb.SemPronta);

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
        Log.Info($"Interface web: {(EmProva ? "a nova tentativa não deu" : "voltei para a interface de sempre")} ({InterfaceWebFallback.Codigo(motivo)}{(detalhe == null ? "" : ", " + detalhe)}). A conta, a live e o player não dependem da página.");
        if ((EmProva ? Sessao : Estado).DeveRelatar(motivo)) // a tentativa nova é a mesma casca das telas: um sinal por motivo na sessão
        {
            try { Telemetria?.Invoke(InterfaceWebFallback.Tipo, InterfaceWebFallback.Evento(motivo, Estado.Quedas, _estadoProprio != null && !EmProva ? SuperficieWeb.Barra : SuperficieWeb.Casca, pcDesistiu)); } // fora a tentativa nova, só a barra tem estado próprio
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
        if (olhando) ArmarPrazoDoInicio(); else CancelarPrazoDoInicio();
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
        _ponte.Encerrar(); // ações em curso cancelam e nenhuma resposta atrasada sai
        if (_aoMudarTema != null) { Theme.Changed -= _aoMudarTema; _aoMudarTema = null; }
        _politica?.Dispose(); _politica = null;
        CancelarPrazoDoInicio();
        if (_contadaEmPe) { _contadaEmPe = false; WebCusto.Saiu(_ehBarra); }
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
        "" when caminho.StartsWith(EmotesDaPonte.Rota, StringComparison.Ordinal) => "image/png", // /emotes/<id>/<parte> não tem extensão
        ".webp" => "image/webp",
        ".woff2" => "font/woff2",
        _ => "application/octet-stream",
    };
}

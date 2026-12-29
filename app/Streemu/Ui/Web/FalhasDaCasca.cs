using Streemu.Util;

namespace Streemu.Ui.Web;

/// <summary>
/// As falhas SEGUIDAS da casca web neste PC (spec 053, 4.5), guardadas em <c>estado.json</c> (<c>AppState.CascaFalhasSeguidas</c>) para valerem entre aberturas. cada SESSÃO com fallback da casca das telas
/// (<see cref="MotivoDoFallbackWeb"/>, menos <c>RuntimeAusente</c>) soma uma; uma sessão que abre bem e fecha sem queda nem fallback zera (<see cref="AoFecharSessao"/>); religar a interface nova pelas Configurações zera (<see cref="Religar"/>, chamado pela fatia 4). Com
/// <see cref="ParaDesistir"/> falhas seguidas o PC desiste: <see cref="ChaveInterfaceWeb"/> deixa de seguir a conta e a WinForms fica, sem janela de erro. A escolha da conta não muda
/// (em outro PC a interface nova segue). <c>STREEMU_UI=web</c> continua vencendo. Só um número no disco: nada de motivo, texto de erro ou dado pessoal (o motivo vai à telemetria pelo evento de sempre).
/// </summary>
internal static class FalhasDaCasca
{
    /// <summary>Falhas seguidas, no mesmo PC, para a casca parar de tentar.</summary>
    public const int ParaDesistir = 3;

    static readonly object _trava = new();
    static int _seguidas;

    /// <summary>Quantas falhas seguidas o PC tem agora (0 a <see cref="ParaDesistir"/>).</summary>
    public static int Seguidas { get { lock (_trava) return _seguidas; } }

    /// <summary>O PC desistiu da interface nova: a WinForms fica, mesmo com a conta aceita.</summary>
    public static bool PcDesistiu => Seguidas >= ParaDesistir;

    /// <summary>O número mudou (já com o valor novo). Quem guarda no disco ouve (<see cref="Ligar"/>).</summary>
    public static event Action<int>? Mudou;

    /// <summary>
    /// Liga o contador ao estado salvo: lê o que está lá e passa a gravar cada mudança por <paramref name="salvar"/>. Devolve quem desfaz a ligação (a janela principal chama ao fechar).
    /// Chame antes de qualquer casca nascer (a <c>MainForm</c> liga no <c>AdicionarCascaWeb</c>, que roda no BuildShell; a casca só é criada depois, pelo <c>SincronizarCascaWeb</c>): o <see cref="Carregar"/> troca o
    /// valor da memória pelo do disco, então uma falha contada antes dele se perderia. <paramref name="salvar"/> pode ser chamado de qualquer thread; quem passa decide (a janela manda para a thread da tela).
    /// </summary>
    public static Action Ligar(AppState estado, Action<AppState> salvar)
    {
        Carregar(estado.CascaFalhasSeguidas);
        void Gravar(int n) { estado.CascaFalhasSeguidas = n; salvar(estado); }
        Mudou += Gravar;
        return () => Mudou -= Gravar;
    }

    /// <summary>Lê o valor guardado, sem gravar nem avisar. Valor torto no arquivo (negativo, absurdo) vira 0 ou o teto.</summary>
    public static void Carregar(int guardado)
    {
        lock (_trava) _seguidas = Math.Clamp(guardado, 0, ParaDesistir);
        ChaveInterfaceWeb.Reavaliar();
    }

    /// <summary>A casca das telas voltou à WinForms (runtime ausente, criação que falha ou demora, queda de processo): mais uma falha seguida.</summary>
    public static void RegistrarFalha() => Mudar(n => Math.Min(n + 1, ParaDesistir));

    /// <summary>
    /// O app fechou de verdade (não foi para a bandeja) e a casca das telas, nesta sessão, abriu bem e NÃO teve queda nem fallback: zera as falhas seguidas. Sessão que caiu já somou uma em <see cref="RegistrarFalha"/>
    /// (mesmo que tenha aberto bem antes) e aqui não zera; sessão sem casca (chave desligada, PC desistido, sem runtime) também não zera, senão o PC voltaria a tentar sozinho.
    /// </summary>
    public static void AoFecharSessao(EstadoDaCasca sessao)
    {
        if (sessao.AbriuBem && sessao.Fallback == null && sessao.Quedas == 0 && !sessao.CaiuEmTentativa) Mudar(_ => 0);
    }

    /// <summary>A pessoa religou a interface nova pelas Configurações: zera e o PC volta a tentar. A fatia 4 chama antes de reiniciar o app.</summary>
    public static void Religar() => Mudar(_ => 0);

    /// <summary>Só testes: zera sem gravar nem avisar, e solta todos os ouvintes (um teste que falhou no meio não pode deixar um <see cref="Ligar"/> gravando em outro estado depois).</summary>
    internal static void ZerarParaTeste()
    {
        lock (_trava) _seguidas = 0;
        Mudou = null;
    }

    static void Mudar(Func<int, int> regra)
    {
        int novo;
        lock (_trava)
        {
            novo = regra(_seguidas);
            if (novo == _seguidas) return;
            _seguidas = novo;
        }
        try { Mudou?.Invoke(novo); }
        catch (Exception e) { Log.Info($"Interface web: não consegui guardar o contador de falhas ({e.GetType().Name})."); } // guardar nunca vira erro para a pessoa
        ChaveInterfaceWeb.Reavaliar();
    }
}

using Streemu.Net;
using Streemu.Telemetria;

namespace Streemu.Ui.Web;

/// <summary>
/// Quem acabou de instalar o app começa na interface nova (spec 053, 4.12). A conta nova não tem escolha gravada e o servidor responde "não liberado", o que desligaria a casca logo depois do login:
/// aqui o app grava o aceite antes de essa resposta valer e lê a conta de novo.
/// </summary>
internal static class InterfaceNovaPadrao
{
    static readonly SemaphoreSlim _uma = new(1, 1);

    /// <summary>
    /// Lê a conta e, se for o caso, aceita e relê. O aceite que não gravou devolve a falha: quem chama não aplica nada, a tela fica como está e a próxima leitura tenta de novo.
    /// </summary>
    /// <param name="ler"><c>Conta.ObterVisualAsync</c>.</param>
    /// <param name="aceitar"><c>Conta.DefinirInterfaceNovaAsync(true)</c>.</param>
    /// <param name="valeAinda">A conta ainda é a mesma de quando a leitura começou?</param>
    public static async Task<ResultadoVisual> LerAsync(Func<Task<ResultadoVisual>> ler, Func<Task<ResultadoVisual>> aceitar, Func<bool> valeAinda)
    {
        if (!ChaveInterfaceWeb.InstalacaoNova) return await ler();
        // o Perfil e o começo da sessão leem a conta ao mesmo tempo: sem a fila, a resposta lida antes do aceite do outro chegaria por último e desligaria a casca
        await _uma.WaitAsync();
        try { return await LerEAceitarAsync(ler, aceitar, valeAinda); }
        finally { _uma.Release(); }
    }

    static async Task<ResultadoVisual> LerEAceitarAsync(Func<Task<ResultadoVisual>> ler, Func<Task<ResultadoVisual>> aceitar, Func<bool> valeAinda)
    {
        var lida = await ler();
        if (!lida.Ok || !valeAinda() || !ChaveInterfaceWeb.AceitaPorPadrao(lida.InterfaceNova)) return lida;
        var gravada = await aceitar();
        try { CascaWeb.Telemetria?.Invoke(InterfaceNovaEventos.TipoEscolha, InterfaceNovaEventos.PorPadrao(gravada.Ok)); }
        catch { /* telemetria nunca muda o que a escolha faz */ }
        return gravada.Ok ? await ler() : gravada;
    }
}

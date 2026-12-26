namespace Streemu.Ui.Web;

/// <summary>
/// A regra única de "só a interface nova" (spec 048): com ela, nada abre Form, MessageBox ou menu do WinForms, mesmo com a casca fora de vista (palco, Cinema, minimizado ou na bandeja): o que
/// precisa de resposta vai para a <see cref="JanelaDePagina"/>. Sem WebView2, com a chave desligada ou com a casca caída de vez é falso, e tudo segue como na interface de sempre.
/// </summary>
internal static class RegraDaInterface
{
    /// <param name="sessaoPodeAbrir">A casca não desistiu nesta sessão (<see cref="EstadoDaCasca.PodeAbrir"/>).</param>
    /// <param name="janelaDesistiu">A janela de página desistiu: sem ela não há onde perguntar com a casca fora de vista.</param>
    public static bool SoWeb(bool chaveLigada, bool webView2, bool pacoteNoExe, bool sessaoPodeAbrir, bool janelaDesistiu) =>
        chaveLigada && webView2 && pacoteNoExe && sessaoPodeAbrir && !janelaDesistiu;

    /// <summary>
    /// O que é opcional (nota do problema, convite da pesquisa) só abre com a casca à vista quando a interface é só web: fora de vista não abre nada. Sem a interface nova, as regras de sempre.
    /// </summary>
    public static bool OpcionalPodeAbrir(bool soWeb, bool cascaAVista) => !soWeb || cascaAVista;

    /// <summary>
    /// A barra flutuante do WinForms é reserva: com a interface só web ela só abre se a barra web desistiu. A que ainda está subindo (abertura, recarga) não é falha.
    /// </summary>
    public static bool BarraFlutuantePodeAbrir(bool soWeb, bool barraWebDesistiu) => !soWeb || barraWebDesistiu;
}

/// <summary>
/// "Problema marcado" com o diagnóstico desligado e a casca fora de vista (spec 018, seção 6): a pergunta espera. Uma pendência só, a mais nova; fica na memória e some ao fechar o app.
/// Nada sobe sem o "Enviar só isto".
/// </summary>
internal sealed class MarcacaoPendente
{
    /// <summary>Quanto esperar antes de perguntar de novo quando a pergunta não apareceu: página travada não pode gerar uma atrás da outra.</summary>
    public static readonly TimeSpan EsperaDeNovaTentativa = TimeSpan.FromSeconds(30);

    DateTime? _quando;
    DateTime _naoAntesDe;

    public bool Tem => _quando != null;

    /// <param name="naoAntesDe">Só pergunta a partir desta hora (nova tentativa); a padrão pergunta assim que puder.</param>
    public void Guardar(DateTime quando, DateTime naoAntesDe = default)
    {
        if (_quando is { } atual && quando < atual) return;
        _quando = quando;
        _naoAntesDe = naoAntesDe;
    }

    public void Descartar() => _quando = null;

    /// <summary>A hora marcada, uma vez só, quando já se pode perguntar; senão nulo e a pendência fica.</summary>
    public DateTime? Tirar(bool podePerguntar, DateTime agora)
    {
        if (!podePerguntar || agora < _naoAntesDe) return null;
        var quando = _quando;
        _quando = null;
        return quando;
    }
}

namespace Streemu.Ui.Web;

/// <summary>
/// A tabela única entre as vistas da janela (<see cref="SideView"/>) e os nomes das telas na página. Os nomes são os de <c>tela.aberta</c>, <c>tela.ir</c> e de <c>web/src/telas/registro.ts</c>:
/// mude os dois lados juntos. Estar na tabela não quer dizer migrada (isso é <see cref="TelasDaCasca"/>).
/// </summary>
internal static class RotasDaCasca
{
    public const string Inicio = "inicio", Palco = "palco", Configuracoes = "configuracoes", Cinema = "cinema", Transmitir = "transmitir", Arquivos = "arquivos",
        Grupos = "grupos", Novidades = "novidades", Mumu = "mumu", Apoiar = "apoiar", Fichario = "fichario";
    /// <summary>A tela sem conta. Não é vista da janela e a página não pede para ir até ela (<c>tela.ir</c> a recusa): só o app a mostra.</summary>
    public const string Entrada = "entrada";

    static readonly IReadOnlyDictionary<SideView, string> Rotas = new Dictionary<SideView, string>
    {
        [SideView.Home] = Inicio,
        [SideView.Stage] = Palco,
        [SideView.Settings] = Configuracoes,
        [SideView.Filme] = Cinema,
        [SideView.Transmit] = Transmitir,
        [SideView.Arquivos] = Arquivos,
        [SideView.Grupos] = Grupos,
        [SideView.Novidades] = Novidades,
        [SideView.Mumu] = Mumu,
        [SideView.Apoiar] = Apoiar,
        [SideView.Insignias] = Fichario,
    };

    public static string Tela(SideView vista) => Rotas[vista];

    public static bool EhRota(string tela) => Rotas.Values.Contains(tela, StringComparer.Ordinal);
}

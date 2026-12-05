using System.Runtime.CompilerServices;
using Streemu.Net;

namespace Streemu.Ui.Insignias;

/// <summary>
/// Liga o <see cref="VisualPublico"/> (módulo de rede, que não conhece a UI) ao catálogo de insígnias: o que é uma insígnia ou cor "conhecida" depende da fonte de agora
/// (embutida ou pacotes baixados) e das cores desenhadas aqui. Roda sozinho quando o assembly carrega (app e testes), antes de qualquer <see cref="VisualPublico.Parse"/>.
/// </summary>
static class LigacaoComVisualPublico
{
    [ModuleInitializer]
    internal static void Ligar()
    {
        VisualPublico.ConheceInsignia = CatalogoDeInsignias.Conhece;
        VisualPublico.ConheceCor = CatalogoDeInsignias.ConheceCor;
    }
}

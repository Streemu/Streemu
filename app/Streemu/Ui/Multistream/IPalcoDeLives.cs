using Streemu.Media;
using Streemu.Net;
using Streemu.Ui.Avatars;

namespace Streemu.Ui.Multistream;

/// <summary>
/// O que o app usa do palco das lives, seja o de sempre (<see cref="PlayerStage"/>, janelas do player) ou o da casca web (<c>Ui/Web/PalcoWeb.cs</c>).
/// O tipo é escolhido quando o palco nasce vazio e não muda com uma live aberta.
/// </summary>
public interface IPalcoDeLives : IDisposable
{
    int Count { get; }
    bool Full { get; }
    /// <summary>Chamar antes do <see cref="Viewer.Start"/>: é aqui que o palco diz ao player onde nascer.</summary>
    /// <returns>Falso = não entrou (o palco está cheio): quem chamou não dá o Start.</returns>
    bool Add(Viewer viewer, Func<string?>? caption = null, Func<AvatarImage?>? avatar = null, Func<VisualPublico?>? visual = null);
    /// <summary>A janela, a vista ou o tamanho mudaram.</summary>
    void Relayout();
}

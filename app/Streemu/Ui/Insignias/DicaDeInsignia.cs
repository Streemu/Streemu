using Streemu.Net;
using Streemu.Util;

namespace Streemu.Ui.Insignias;

/// <summary>
/// A dica (tooltip) com o nome da insígnia, para qualquer tela que a desenhe (spec 042, 6). A tela chama <see cref="Registrar"/> na pintura, com o retângulo que
/// <c>NomeDePessoa.DrawInsignia</c> devolveu, e <see cref="Atualizar"/> no <c>OnMouseMove</c>; a dica aparece só com o mouse em cima da insígnia, sem animação nem fade.
/// Tem um <see cref="ToolTip"/> próprio e o mostra à mão (<c>Show</c>), então não mexe nas dicas que a tela já põe com <c>SetToolTip</c>.
/// As áreas são por chave (id da pessoa): a tela diz qual chave está sob o mouse, porque a área guardada de uma linha que rolou para fora da vista fica velha até ela ser pintada de novo.
/// </summary>
public sealed class DicaDeInsignia : IDisposable
{
    readonly ToolTip _dica = new() { InitialDelay = 0, ReshowDelay = 0, AutoPopDelay = 5000, UseAnimation = false, UseFading = false };
    readonly Dictionary<string, (Rectangle Area, string Nome, VisualPublico? Vis)> _areas = new();
    string? _mostrando;

    /// <summary>
    /// Guarda onde a insígnia de <paramref name="chave"/> foi desenhada na última pintura. Retângulo vazio (sem insígnia) ou insígnia que o catálogo não conhece apaga a área.
    /// </summary>
    public void Registrar(string chave, Rectangle area, VisualPublico? vis)
    {
        string nome = CatalogoDeInsignias.Nome(vis?.Insignia);
        if (area.IsEmpty || nome.Length == 0) _areas.Remove(chave);
        else _areas[chave] = (area, nome, vis);
    }

    /// <summary>Esquece tudo (a lista mudou inteira).</summary>
    public void Esquecer() => _areas.Clear();

    /// <summary>O nome da insígnia de <paramref name="chave"/> se o ponto está em cima dela, senão nulo.</summary>
    public string? NomeEm(string? chave, Point ponto) =>
        chave != null && _areas.TryGetValue(chave, out var a) && a.Area.Contains(ponto) ? a.Nome : null;

    /// <summary>
    /// Mostra (ou esconde) a dica conforme o mouse: <paramref name="chave"/> é a pessoa da linha sob o mouse (nulo = nenhuma). Só age quando muda, então pode ir em todo
    /// <c>OnMouseMove</c>. Devolve verdadeiro se o mouse está em cima de uma insígnia.
    /// </summary>
    public bool Atualizar(Control dono, string? chave, Point mouse)
    {
        string? nome = NomeEm(chave, mouse);
        if (nome == _mostrando) return nome != null;
        _mostrando = nome;
        if (nome == null) _dica.Hide(dono);
        else
        {
            _dica.Show(nome, dono, mouse.X + UiScale.Dp(dono, 12), mouse.Y + UiScale.Dp(dono, 22)); // sem prazo: com prazo ela sumia e não voltava com o mouse parado na mesma insígnia; quem esconde é sair dela
            if (chave != null && _areas.TryGetValue(chave, out var a)) CartaoDaInsignia.Aquecer(a.Vis?.Insignia); // quem passa o mouse costuma clicar: a insígnia já espera carregada
        }
        return nome != null;
    }

    /// <summary>O mouse está em cima da insígnia de <paramref name="chave"/>? Serve ao cursor de mãozinha e ao clique (spec 042, 8.1): a mesma área da dica, a que foi desenhada.</summary>
    public bool EmCima(string? chave, Point ponto) => NomeEm(chave, ponto) != null;

    /// <summary>
    /// Clique em <paramref name="ponto"/> (coordenadas da tela <paramref name="dono"/>): se caiu em cima da insígnia de <paramref name="chave"/>, abre o cartão com a arte inteira
    /// ancorado nela e devolve verdadeiro (a tela NÃO faz o que faria com o clique na linha); senão devolve falso e a tela segue como antes.
    /// <paramref name="donoDoCartao"/>: de quem o cartão é "filho" (padrão: <paramref name="dono"/>). Um popup que se esconde ao perder o foco passa a janela principal, senão o cartão
    /// (janela filha) sumiria junto com ele.
    /// </summary>
    public bool TentarAbrirCartao(Control dono, string? chave, Point ponto, Control? donoDoCartao = null)
    {
        if (chave == null || !_areas.TryGetValue(chave, out var a) || !a.Area.Contains(ponto)) return false;
        Esconder(dono); // a dica não fica por cima do cartão
        CartaoDaInsignia.Mostrar(donoDoCartao ?? dono, dono.RectangleToScreen(a.Area), a.Vis?.Insignia, a.Vis);
        return true;
    }

    /// <summary>O mouse saiu da tela (ou a tela fechou): some com a dica.</summary>
    public void Esconder(Control dono)
    {
        if (_mostrando == null) return;
        _mostrando = null;
        _dica.Hide(dono);
    }

    public void Dispose() => _dica.Dispose();
}

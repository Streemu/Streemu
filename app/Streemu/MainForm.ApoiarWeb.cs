using Streemu.Ui;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>A tela Apoiar da casca (fatia F): o módulo <c>apoiar</c> usa a própria <see cref="ApoiarTela"/> para abrir o site, então a regra é uma só.</summary>
public sealed partial class MainForm
{
    ModuloDaPonte ModuloDoApoiar() => ApoiarDaPonte.Modulo(new FonteDoApoiar
    {
        Falhou = () => _apoiarTela?.Falhou == true,
        Abrir = () => { _apoiarTela?.Abrir(); AvisarModulo(ApoiarDaPonte.Nome); },
        Copiar = () =>
        {
            if (_apoiarTela is not { } tela) return false;
            try { tela.CopiarTexto(ApoiarLayout.EnderecoCurto); return true; }
            catch (Exception ex) { Log.Info("Apoiar: não copiou para a área de transferência: " + ex.Message); return false; }
        },
        Arte = tema => Task.Run(() => ArtesDaMumuNaPagina.Ler(tema == "claro" ? "mumu-apoio-claro.png" : "mumu-apoio.png", 720)),
    });
}

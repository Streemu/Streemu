using System.Diagnostics;
using Streemu.Net;
using Streemu.Ui;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>A tela Mumu da casca (fatia F): o módulo <c>mumu</c> sobre os mesmos recados, pose e envio da aba de sempre (MainForm.Mumu.cs).</summary>
public sealed partial class MainForm
{
    /// <summary>O último conteúdo mostrado, para a página desenhar o mesmo que a aba de sempre.</summary>
    RecadosNaPagina _mumuNaPagina = new([], false, null);

    /// <summary>
    /// Chamado por <see cref="MostrarRecadosDaMumu"/>. A resposta do servidor chega segundos depois de abrir, com o recado já visto: enquanto a tela é a mesma e o recado também,
    /// o "novo" continua (senão a Mumu dormiria na frente da pessoa). <see cref="MostrarMumu"/> zera ao abrir a aba.
    /// </summary>
    void GuardarRecadosDaPagina(IReadOnlyList<RecadoDaMumu> recados, bool novo, string? pose)
    {
        if (!novo && _mumuNaPagina.PrimeiroNovo && recados.Count > 0 && _mumuNaPagina.Recados.FirstOrDefault()?.Id == recados[0].Id)
        {
            novo = true;
            pose = _mumuNaPagina.Pose;
        }
        _mumuNaPagina = new(recados, novo, pose);
        AvisarModulo(MumuDaPonte.Nome);
    }

    ModuloDaPonte ModuloDaMumu() => MumuDaPonte.Modulo(new FonteDaMumu
    {
        Recados = () => _mumuNaPagina,
        Enviar = EnviarFeedbackAsync,
        Mudou = () => AvisarModulo(MumuDaPonte.Nome),
        AbrirInstagram = () =>
        {
            try { Process.Start(new ProcessStartInfo(MumuLinks.Instagram) { UseShellExecute = true }); return true; }
            catch (Exception ex) { Log.Info("Aba da Mumu: não abri o link (" + ex.GetType().Name + ")"); return false; }
        },
        Arte = nome => Task.Run(() => nome == MumuDaPonte.Quarto
            ? ArtesDaMumuNaPagina.Ler(UiBrand.RoomMumu, 1280, opaca: true)
            : ArtesDaMumuNaPagina.Ler($"mumu-{nome}.png", 640)),
    });
}

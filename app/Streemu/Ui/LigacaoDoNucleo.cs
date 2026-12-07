using System.Runtime.CompilerServices;
using Streemu.Media;
using Streemu.Util;

namespace Streemu.Ui;

/// <summary>
/// Liga o envio (Media/) ao que só o app tem: as placas de vídeo (WMI pelo <c>Perfil.Wmi</c>, regra 9), a placa no caminho de mídia da telemetria
/// (<c>ContextoMidia</c>, que lê a tela) e o desenho da tela de pausa (System.Drawing.Common). Media/ e Net/ vão para uma biblioteca sem WinForms, que
/// não pode chamar esses arquivos direto. Fica em Ui/ (como <c>Ui/Insignias/LigacaoComVisualPublico.cs</c>) porque liga o desenho da Ui e o Util/ não
/// depende da Ui. Roda sozinho quando o assembly do app carrega (app, --capture-test e os testes que referenciam o app), antes de qualquer
/// <see cref="StreamSender"/>, então nada muda para quem usa. O tests/CaminhoMidia confere que os três ganchos estão ligados.
/// </summary>
static class LigacaoDoNucleo
{
    [ModuleInitializer]
    internal static void Ligar()
    {
        StreamSender.FonteDasPlacas = SystemInfo.Gpus;
        StreamSender.PintorDaPausa = ImagemDaPausa.Desenhar;
        Telemetria.CaminhoMidia.ProvedorDoEnvio = Telemetria.ContextoMidia.Envio;
        Net.GroupRoom.VersaoDoApp = Program.Version;
    }
}

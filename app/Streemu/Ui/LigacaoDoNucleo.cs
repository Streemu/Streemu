using System.Runtime.CompilerServices;
using Streemu.Media;
using Streemu.Net;
using Streemu.Util;

namespace Streemu.Ui;

/// <summary>
/// Liga o envio (Media/) ao que só o app tem: as placas de vídeo (WMI pelo <c>Perfil.Wmi</c>, regra 9), a placa no caminho de mídia da telemetria
/// (<c>ContextoMidia</c>, que lê a tela), o desenho da tela de pausa (System.Drawing.Common) e, pela janela e pela conta, o token do relay, o servidor dos binários, o contexto de lives e o visual da sala no mpv. Media/ e Net/ vão para uma biblioteca sem WinForms, que
/// não pode chamar esses arquivos direto. Fica em Ui/ (como <c>Ui/Insignias/LigacaoComVisualPublico.cs</c>) porque liga o desenho da Ui e o Util/ não
/// depende da Ui. Roda sozinho quando o assembly do app carrega (app, --capture-test e os testes que referenciam o app), antes de qualquer
/// <see cref="StreamSender"/>, então nada muda para quem usa. O tests/CaminhoMidia confere que os ganchos do <see cref="Ligar"/> estão ligados.
/// <para>
/// Ganchos sem estado vão no <see cref="Ligar"/>. Os que dependem da janela ou da conta são ligados por ela (<see cref="LigarDaJanela"/>,
/// <see cref="LigarBinarios"/>, <see cref="LigarConta"/>) e nunca no ModuleInitializer, porque nulo tem significado: <c>RelayConfig.Token</c> nulo é
/// "sem conta" e <c>Binarios.Servidor</c> nulo é "não há de onde baixar" (testes e --capture-test).
/// </para>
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

    /// <summary>Construtor da janela principal, antes do BuildLayout. As funções leem na hora: a sala é trocada e o contexto de lives muda a cada segundo.</summary>
    internal static void LigarDaJanela(Func<ISala?> sala, Func<string> teleLives)
    {
        Telemetria.CaminhoMidia.Lives = () => System.Text.Json.Nodes.JsonNode.Parse(teleLives()); // mesmo contexto de lives do Vigia
        Filme.MpvUi.VisualDe = id => sala()?.Find(id)?.Visual; // a cor do nome na lista "Na sessão" do mpv (spec 042; MainForm.Insignias.cs)
    }

    /// <summary>
    /// Abertura (IniciarBinarios), e não o construtor: a telemetria do Load lê os binários (Perfil.Coletar → Binarios.Origem) depois de a conta pôr o token,
    /// e com o servidor já ligado um binário diferente nesse intervalo passaria a ser reparado em vez de ficar "sem conta" como hoje.
    /// </summary>
    internal static void LigarBinarios(AppState state) => Binarios.Servidor = () => RelayConfig.Load(state);

    /// <summary>Fim do StartRoom (IniciarConta), com a conta recém-criada. Não roda em teste automático sem conta de teste: o token fica nulo (sem conta).</summary>
    internal static void LigarConta(Conta c) => RelayConfig.Token = async () => c.TemConta ? await c.AcessoAsync() : null; // relay, ffmpeg e mpv só atendem quem tem conta
}

using Streemu.Telemetria;

namespace Streemu;

/// <summary>
/// A ligação do histórico de envios do diagnóstico (spec 018, seção 6.1, D37) com a janela: "Ver o que é enviado", a lista dos últimos 30 dias, o ponto no botão
/// Diagnóstico e a janela da marcação com o diagnóstico Desligado. A tela está em <see cref="TelaDoHistoricoDeEnvios"/>; aqui ficam só o que ela precisa da janela
/// e os nomes que os outros partials já chamam.
/// </summary>
public sealed partial class MainForm
{
    TelaDoHistoricoDeEnvios? _telaDeEnvios;

    /// <summary>Nasce no primeiro uso (o cartão da página de ajustes ou o início da telemetria, o que vier antes).</summary>
    TelaDoHistoricoDeEnvios TelaDeEnvios => _telaDeEnvios ??= new TelaDoHistoricoDeEnvios(new(
        Estado: _state,
        Ajustes: () => _settingsPage,
        BotaoVer: _teleVer,
        Tele: () => _tele,
        Gravador: () => _gravador,
        EnsinarAmigosAosPseudonimos: forcar => EnsinarAmigosAosPseudonimos(forcar),
        EnsinarNomesAoAnonimizador: forcar => EnsinarNomesAoAnonimizador(forcar),
        Ui: Ui,
        Notify: Notify,
        Automated: () => Automated,
        Encerrado: () => IsDisposed,
        Dono: this,
        AoMudarOInterruptor: () => { NotificarConfigWeb(); NotificarDiagnosticoWeb(); })); // MainForm.ConfigWeb.cs e MainForm.DiagnosticoWeb.cs

    /// <summary>O cartão da página Diagnóstico com o histórico do que o gravador enviou.</summary>
    Control CartaoHistoricoEnvios() => TelaDeEnvios.CartaoHistoricoEnvios();
    void IniciarHistoricoEnvios() => TelaDeEnvios.IniciarHistoricoEnvios();
    void TickHistoricoEnvios() => TelaDeEnvios.TickHistoricoEnvios();
    void PerguntarEnvioDesligado(DateTime quando) => TelaDeEnvios.PerguntarEnvioDesligado(quando);
}

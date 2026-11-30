using Streemu.Media;
using Streemu.Net;
using Streemu.Ui;

namespace Streemu;

public sealed partial class MainForm
{
    /// <summary>
    /// A fonte do aviso de qualidade de uma live que EU assisto: os totais do túnel da ligação dela (nunca o de outra), lidos pelo player a cada ~2 s.
    /// O rótulo é o id da sessão, o mesmo que a telemetria já guarda como <c>ligacao</c>: separa as lives no log, sem IP nem nome. Só lê contadores
    /// (o <c>RxViewer.Received/Lost</c> são os totais; a janela que a barra da interface zera, <c>TakeWindowLossPct</c>, não é tocada).
    /// </summary>
    static PlayerOverlay.QualityFeed QualidadeDaLigacao(PeerLink link) => new(() =>
    {
        var tunnel = link.Tunnel;
        var rx = tunnel.RxViewer;
        return new LeituraDeRede(tunnel.State == TunnelState.Connected, tunnel.RxBytes, rx.Received, rx.Lost, tunnel.RttMs);
    }, link.SessionId);
}

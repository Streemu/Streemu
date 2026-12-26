using Streemu.Media;

namespace Streemu.Ui.Multistream;

/// <summary>
/// Um espectador que assiste pelo navegador (spec 045, B7): a conta (<see cref="PeerId"/>), a conexão do navegador dela (<see cref="Cx"/>, a única para onde as
/// respostas vão) e o par WebRTC. Fica fora de <see cref="SessaoDeLive.Links"/> de propósito: não é um <c>PeerLink</c> (túnel SRT), então não entra nos
/// contadores nem nas telas dos espectadores do app (critério 5 da spec). Só a thread da tela mexe nele.
/// </summary>
sealed class SessaoWeb(string sid, string peerId, string cx, string? grupo, IParDoNavegador par)
{
    public string Sid { get; } = sid;
    public string PeerId { get; } = peerId;
    /// <summary>O <c>cx</c> que o relay carimbou no pedido; nunca vem do navegador.</summary>
    public string Cx { get; } = cx;
    /// <summary>De qual grupo veio o pedido, quando há várias salas juntas (<see cref="Net.SalaUnida"/>); a resposta volta pela mesma.</summary>
    public string? Grupo { get; } = grupo;
    public IParDoNavegador Par { get; } = par;
    public DateTime Aberta { get; } = DateTime.Now;
    public bool JaLigou { get; set; }
    /// <summary>Desde quando a conta não aparece na sala, com o vídeo já no ar; a mídia não passa pela sala, então a vaga só volta depois da folga.</summary>
    public DateTime? AusenteDesde { get; set; }
    /// <summary>A ponte pendurada no splitter da transmissão; sem ela (ainda não ligou) não há nada a soltar.</summary>
    public IDisposable? Tap { get; private set; }

    /// <summary>Pendura a ponte uma vez só: o <c>Ligou</c> repete a cada <c>connected</c>, e uma segunda ponte deixaria a primeira solta no splitter. Falso = já havia.</summary>
    public bool PendurarPonte(Func<IDisposable?> pendurar)
    {
        if (Tap != null) return false;
        Tap = pendurar();
        return true;
    }
}

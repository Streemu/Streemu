using Streemu.Media;
using Streemu.Net;
using Streemu.Util;

namespace Streemu.Ui.Multistream;

/// <summary>
/// A sessão de live da janela: a sala de agora, o envio (StreamSender), as ligações com cada amigo (quem assiste a você e a quem você assiste)
/// e o palco dos players. Era um punhado de campos soltos na MainForm (fase 6, passo 6); a MainForm continua com os mesmos nomes
/// (<c>_room</c>, <c>_sender</c>, <c>_links</c>, <c>_linkViewers</c>...) apontando para cá, então quem lia na thread da tela continua lendo nela.
/// Sem lock: como antes, só a thread da tela mexe nas ligações e no palco.
/// Mora no app (Ui/Multistream, junto do PlayerStage) e não em Media/ ou Net/: segura o palco, que é WinForms, e Media/Net vão para o núcleo sem WinForms.
/// </summary>
public sealed class SessaoDeLive
{
    /// <summary>A sala do grupo (ou a unida das contas) de agora; trocada quando a conta ou o grupo muda.</summary>
    public ISala? Room { get; set; }

    /// <summary>O envio desta janela: cada amigo que clica em Assistir ganha uma saída nele. Criado uma vez, por <see cref="CriarEnvio"/>;
    /// quem usa lê o campo <c>_sender</c> da MainForm, então aqui só serve para recusar o segundo envio.</summary>
    private StreamSender? _envio;

    /// <summary>As ligações abertas, por sessão (do lado de quem transmite e de quem assiste).</summary>
    public Dictionary<string, PeerLink> Links { get; } = new();
    /// <summary>O player de cada ligação em que você assiste.</summary>
    public Dictionary<string, Viewer> LinkViewers { get; } = new();
    /// <summary>Última vez que cada ligação estava conectada (o prazo de 30/45 s do tique conta daqui).</summary>
    public Dictionary<string, DateTime> LinkLastGood { get; } = new();
    /// <summary>Ligações que já conectaram uma vez (o som de "entrou"/"saiu" e o prazo de volta dependem disso).</summary>
    public HashSet<string> LinkEverConnected { get; } = new();
    /// <summary>Ligações cujo amigo sumiu da sala com o túnel ainda de pé (para registrar no log uma vez só).</summary>
    public HashSet<string> LinkPeerAway { get; } = new();

    /// <summary>A janela de streams (spec 006): organiza o painel "Ao vivo agora" e os vídeos de todas as streams que o usuário assiste.</summary>
    public IPalcoDeLives? PlayerStage { get; set; }

    /// <summary>Cria o envio no mesmo ponto do construtor da janela em que ele sempre foi criado (depois de carregar o estado). Uma vez só:
    /// a MainForm guarda o mesmo objeto no campo <c>_sender</c>, e um segundo envio deixaria os dois diferentes.</summary>
    public StreamSender CriarEnvio(PipelineMemory? memoria)
    {
        if (_envio != null) throw new InvalidOperationException("O envio da sessão de live já foi criado.");
        _envio = new StreamSender(memoria);
        return _envio;
    }

    /// <summary>Quantas ligações são de quem assiste a você.</summary>
    public int LigacoesDeEnvio => Links.Values.Count(l => l.IAmSender);

    /// <summary>Guarda uma ligação nova e começa a contar o prazo dela a partir de agora.</summary>
    public void RegistrarLigacao(PeerLink link)
    {
        Links[link.SessionId] = link;
        LinkLastGood[link.SessionId] = DateTime.Now;
    }

    /// <summary>Esquece a ligação, o prazo dela e a marca de "sumiu da sala". O "já conectou" e o player ficam com quem encerra (som e Stop).</summary>
    public void EsquecerLigacao(string sid)
    {
        Links.Remove(sid);
        LinkLastGood.Remove(sid);
        LinkPeerAway.Remove(sid);
    }
}

using Streemu.Net;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// Os emotes dos meus grupos (spec 061, E6): as listas do servidor (<see cref="EmotesDosGrupos"/>) entram no <see cref="ServicoDeEmotes"/>, e numa live só valem os grupos em comum
/// com quem transmite. A rede fica toda fora da thread da tela.
/// </summary>
public sealed partial class MainForm
{
    EmotesDosGrupos? _emotesDosGrupos;
    Conta? _contaDosEmotes;
    readonly VezDeGravar _vezDosEmotes = new(); // uma troca de conta larga o que a de antes ainda ia gravar

    /// <summary>Depois de as salas dos grupos serem acertadas (<see cref="SincronizarSalas"/>): lê os grupos novos e esquece os que saíram.</summary>
    void SincronizarEmotesDosGrupos()
    {
        if (Environment.GetEnvironmentVariable("STREEMU_EMOTES_CENTRAL") == "0" || _conta is not { TemConta: true } conta) { EsquecerEmotesDosGrupos(); return; }
        if (_emotesDosGrupos == null || _contaDosEmotes != conta) NascerEmotesDosGrupos(conta);
        _ = _emotesDosGrupos!.DefinirAsync([.. conta.Grupos.Select(g => (g.Id, g.Nome))]);
    }

    void NascerEmotesDosGrupos(Conta conta)
    {
        var listas = new EmotesDosGrupos(conta.LerEmotesAsync, Log.Info);
        _emotesDosGrupos = listas;
        _contaDosEmotes = conta;
        int vez = _vezDosEmotes.Nova();
        // em thread de fundo (o serviço mexe no disco), e lendo as listas já dentro da vez: a ordem entre duas gravações não importa
        bool Gravar() => _vezDosEmotes.Gravar(vez, () => Emotes.DefinirGrupos(listas.ParaOServico()));
        listas.Mudou += () => { if (Gravar()) Ui(EmotesDosGruposMudaram); };
        _ = Task.Run(Gravar); // conta trocada: o que era da antiga sai, mesmo que a nova não tenha grupo nenhum
    }

    /// <summary>A conta acabou: nada de emote de grupo continua valendo.</summary>
    void EsquecerEmotesDosGrupos()
    {
        if (_emotesDosGrupos == null) return;
        (_emotesDosGrupos, _contaDosEmotes) = (null, null);
        int vez = _vezDosEmotes.Nova();
        _ = Task.Run(() => _vezDosEmotes.Gravar(vez, () => Emotes.DefinirGrupos([])));
        EmotesDosGruposMudaram();
    }

    /// <summary>Uma lista chegou ou mudou (na thread da tela).</summary>
    void EmotesDosGruposMudaram()
    {
        AvisarModulo(EmotesDoGrupoDaPonte.Modulo);
        AvisarModulo(AvisosDaPonte.Nome); // a central do dono diz quem adicionou
    }

    /// <summary>
    /// "Fulano adicionou :festa:" para o dono (spec 061, Q2). Nada ao vivo, transmitindo ou assistindo (nunca por cima do jogo ou da live: fica para depois), nem na tela antiga (por escolha
    /// ou porque a casca caiu de vez), que não tem os emotes do grupo: o ponto acenderia sem nada que o apagasse.
    /// </summary>
    IReadOnlyList<AvisoDeEmotes> AvisosDosEmotesDoGrupo() =>
        _emotesDosGrupos is not { } listas || TransmitindoAgora || FotoAoVivo || !ChaveInterfaceWeb.Ligada || !CascaWeb.Sessao.PodeAbrir ? []
        : RegrasDoGrupoDeEmotes.Avisos(listas.Estado.Select(g => g.Lista).OfType<ListaDoGrupo>(), NomeNoGrupo, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

    /// <summary>As linhas destes avisos foram mostradas (central ou menu do sino): o ponto não acende mais por elas. Verdadeiro se alguma era novidade.</summary>
    bool MarcarAvisosDeEmoteVistos(IReadOnlyList<AvisoDeEmotes> mostrados)
    {
        if (!RegrasDoGrupoDeEmotes.Mostrar(mostrados, _state.AvisosDeEmoteVistos)) return false;
        if (!Automated) _state.Save();
        return true;
    }

    /// <summary>"Ver" na central: a tela Grupos, onde a página abre o painel dos emotes daquele grupo.</summary>
    void VerEmotesDoGrupo()
    {
        FecharCentralDeAvisos();
        BeginInvoke(MostrarGrupos); // adiado, como o barra.ir: trocar de tela de dentro do pedido da página poderia reentrar
    }

    /// <summary>A sala avisou (<c>{t:"emotes"}</c>) ou voltou de uma queda, quando o aviso pode ter se perdido (<see cref="SalaUnida"/>): relê só aquele grupo.</summary>
    void EmotesDoGrupoAvisados(string grupoId) => _ = _emotesDosGrupos?.LerAsync(grupoId);

    /// <summary>O que vale nesta live: quem assiste só vê os grupos em comum com quem transmite; quem transmite, os seus (spec 061, 4.1).</summary>
    ConjuntoDeEmotes EmotesDaLive(PeerLink link) =>
        link.IAmSender || _salaUnida is not { } sala ? Emotes.Conjunto : RegrasDoGrupoDeEmotes.DaLive(Emotes.Conjunto, sala.GruposDe(link.PeerId));

    /// <summary>Os ids com que a mensagem é desenhada nesta live (<see cref="RegrasDoGrupoDeEmotes.IdsNaLive"/>).</summary>
    IReadOnlyDictionary<string, string>? IdsNaLive(PeerLink link, string texto, IReadOnlyDictionary<string, string>? ids) =>
        RegrasDoGrupoDeEmotes.IdsNaLive(texto, ids, Emotes.Conjunto, EmotesDaLive(link));
}

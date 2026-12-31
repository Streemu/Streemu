using Streemu.Net;
using Streemu.Ui;
using Streemu.Ui.Multistream;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// A Início na casca (spec 048): o que o módulo <c>inicio</c> (<see cref="InicioDaPonte"/>) lê e faz. Tudo pelos mesmos métodos da tela de sempre; nada aqui muda como uma live abre ou fecha.
/// Sem conta entrada a Início continua a do WinForms (<see cref="InicioPodeSerDaCasca"/>): a entrada e o login na casca são de outra fatia.
/// </summary>
public sealed partial class MainForm
{
    bool _inicioFoiDaCasca;

    /// <summary>A Início pode ser a da casca agora? Sem conta (ou com a tela de entrada por cima) fica a de sempre. A entrada e o login na casca ligam aqui.</summary>
    bool InicioPodeSerDaCasca => _conta is { TemConta: true } && _entrada is not { Visible: true };

    /// <summary>Entrar e sair da conta não passam pelo <c>ApplyView</c>: o tique de 1 s confere se a Início trocou de interface.</summary>
    void ConferirInicioDaCasca()
    {
        if (!ChaveInterfaceWeb.Ligada || !IsHandleCreated || InicioPodeSerDaCasca == _inicioFoiDaCasca) return;
        _inicioFoiDaCasca = InicioPodeSerDaCasca;
        ApplyView();
    }

    /// <summary>A Início da casca é a tela à vista (o host do WinForms fica escondido atrás dela e não diz nada).</summary>
    bool InicioDaCascaAVista => _telaNaCasca == RotasDaCasca.Inicio && JanelaAVista;

    /// <summary>Algo que a Início mostra pode ter mudado.</summary>
    void AvisarInicio() => AvisarModulo(InicioDaPonte.Nome);

    ModuloDaPonte ModuloDoInicio() => InicioDaPonte.Modulo(new FonteDoInicio(
        LerOInicio,
        MiniaturaDoInicio,
        id => AssistirDoInicioAsync(id),
        id => DepoisDaRespostaDoInicio(() => { if (IsWatching(id)) ToggleWatchFriend(id); }), // o Toggle ABRIRIA se ela já tiver fechado
        () => DepoisDaRespostaDoInicio(AssistirTodosDoInicio),
        id => DepoisDaRespostaDoInicio(() => AceitarConvite(id)),
        RecusarConvite,
        () => DepoisDaRespostaDoInicio(ToggleMyLive),
        botao => DepoisDaRespostaDoInicio(() => PedirLinkDaLive(NaTelaDaCasca(botao), opcoes: false)), // MainForm.LinkDaLive.cs
        () => DepoisDaRespostaDoInicio(() => EncerrarLive("Início")), // a única porta para parar a própria live (MainForm.MinhaLive.cs)
        () => Log.Info("Clique ignorado: o Início acabou de mudar de lugar.")));

    /// <summary>O que abre janela ou troca de tela sai depois da resposta da ação.</summary>
    void DepoisDaRespostaDoInicio(Action fazer) => BeginInvoke(() =>
    {
        if (IsDisposed) return;
        try { fazer(); }
        catch (Exception e) { Log.Info($"Interface web: a ação do Início não deu certo ({e.GetType().Name})."); }
        finally { AvisarInicio(); }
    });

    DadosDoInicio LerOInicio()
    {
        var amigos = _room?.Friends.ToList() ?? [];
        var lives = amigos.Where(f => f.Live != null).OrderBy(f => f.Nick).Select(LiveParaOInicio).ToList(); // a mesma ordem dos cartões de sempre
        var minha = MinhaLiveNoAr ? new MinhaLiveNoInicio(_streamId!, _liveGame, LiveQuality, _liveSinceMs, WatchingCount, _myLive?.Running == true, Privada.Ligada, PodeCopiarLinkDaLive) : null;
        var convites = ConvitesVisiveis().Select(c => new ConviteNoInicio(c.AnfitriaoId, c.Apelido, c.Conectando)).ToList();
        var sala = new SalaNoInicio(_room?.Connected == true, _conta is { TemConta: true, Grupos.Count: 0 }, _room?.Status ?? "Entrando na sala do grupo...");
        return new DadosDoInicio(sala, lives, minha, convites, _groupStatus.Text, _groupStatus.ForeColor == Theme.Warn,
            _playerStage?.Count ?? 0, PlayerStage.MaxStreams, LeveDaCascaWeb, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    LiveNoInicio LiveParaOInicio(Member f)
    {
        var link = _links.Values.FirstOrDefault(l => !l.IAmSender && l.PeerId == f.Id);
        IReadOnlyList<PessoaNoInicio> pessoas = link == null ? [] : WatchersRoster(link)
            .Where(e => e.Id != f.Id)
            .Select(e => new PessoaNoInicio(e.Id, e.IsMe ? "Você" : e.Nick, e.Visual?.Cor, ArteParaAPagina.DoAvatar(e.Avatar))).ToList();
        var web = AssistirWebDe(f.Id); // live de navegador: não tem ligação, só a sessão (MainForm.NavegadorAssistir.cs)
        if (web != null) pessoas = RosterEntry.FromWatchers(_room, f.Id, new HashSet<string>(), AvatarOfMember, NomeNaTela).Where(e => e.Id != f.Id)
            .Select(e => new PessoaNoInicio(e.Id, e.IsMe ? "Você" : e.Nick, e.Visual?.Cor, ArteParaAPagina.DoAvatar(e.Avatar))).ToList();
        var (vendo, abrindo, podeDesistir) = InicioDaPonte.Abertura(link != null || web != null,
            link != null && _linkViewers.ContainsKey(link.SessionId) || web != null && _linkViewers.ContainsKey(web.Sid), AbrindoPelaCasca(f.Id));
        var quem = new PessoaNoInicio(f.Id, NomeNaTela(f), f.Visual?.Cor, ArteParaAPagina.DoAvatar(_friendAvatars?.ImageOf(f.Id)));
        return new LiveNoInicio(quem, f.Live!.Game, f.Live.Quality, f.Live.SinceUnixMs, f.Live.Watching, vendo, abrindo,
            _liveThumbs.Jpeg(f.Live.StreamId)?.Versao, pessoas, podeDesistir);
    }

    (string Versao, byte[] Jpeg)? MiniaturaDoInicio(string amigoId) => _room?.Find(amigoId)?.Live is { } live ? _liveThumbs.Jpeg(live.StreamId) : null;

    /// <summary>A barra ou a Início já pediu esta live e o pedido ainda está sendo preparado.</summary>
    bool AbrindoPelaCasca(string id) => _barraAbrindo.TryGetValue(id, out long desde) && RegraDoChip.AindaAbrindo(desde, Environment.TickCount64);

    bool QuerMiniaturas(bool cartoesDeSempreAVista) =>
        InicioDaPonte.QuerMiniaturas(InicioDaCascaAVista, () => _room?.Friends.Any(f => f.Live != null) == true, cartoesDeSempreAVista);

    /// <summary>"Assistir todos juntos" da casca: o mesmo do botão de sempre, mas pela abertura da Início, que não pede de novo o que já está a caminho.</summary>
    void AssistirTodosDoInicio()
    {
        if (_room == null) return;
        var lives = _room.Friends.Where(f => f.Live != null).OrderBy(f => f.Nick).Select(f =>
        {
            var link = _links.Values.FirstOrDefault(l => !l.IAmSender && l.PeerId == f.Id);
            var web = AssistirWebDe(f.Id);
            return (f.Id, link != null || web != null, link != null && _linkViewers.ContainsKey(link.SessionId) || web != null && _linkViewers.ContainsKey(web.Sid), AbrindoPelaCasca(f.Id));
        }).ToList();
        foreach (var id in InicioDaPonte.QuemAbrirJuntos(lives, _playerStage?.Count ?? 0, PlayerStage.MaxStreams))
            _ = AssistirDoInicioAsync(id, "botão Assistir todos juntos");
    }

    /// <summary>Abre pelo mesmo <c>WatchAsync</c> do cartão. A guarda de abertura é a da barra (<c>_barraAbrindo</c>): um clique lá e outro aqui não abrem duas vezes.</summary>
    async Task AssistirDoInicioAsync(string id, string origem = "cartão do Início")
    {
        if (_room?.Find(id) is not { Live: not null } membro) return;
        long inicio = Environment.TickCount64;
        _barraAbrindo[id] = inicio;
        AvisarInicio();
        try { await WatchAsync(membro, origem); }
        finally
        {
            if (_barraAbrindo.TryGetValue(id, out long atual) && atual == inicio) _barraAbrindo.Remove(id);
            if (!IsDisposed) { AvisarSalaDaBarra(); AvisarInicio(); }
        }
    }
}

using System.Drawing;
using Streemu.Media;
using Streemu.Net;
using Streemu.Ui;
using Streemu.Ui.Multistream;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// A junção do palco das lives com a casca web (módulo <c>palco</c>). Com a interface nova de pé, o palco que nasce é o <see cref="PalcoWeb"/> (player dentro da janela, controles na página);
/// senão, o de sempre (<see cref="PlayerStage"/>). O tipo nunca troca com uma live aberta.
/// </summary>
public sealed partial class MainForm
{
    /// <summary>O palco onde a próxima live entra: o de agora, se tem live ou já é do tipo certo; senão nasce outro.</summary>
    IPalcoDeLives PalcoParaNovaLive()
    {
        bool web = InterfaceSoWeb;
        if (_playerStage is { } atual)
        {
            if (atual.Count > 0 || (atual is PalcoWeb w ? web && !w.EmReserva : !web)) return atual;
            atual.Dispose();
        }
        return _playerStage = web ? new PalcoWeb(new DonoDoPalco(this)) : new PlayerStage(this);
    }

    PalcoWeb? PalcoDaCasca => _playerStage as PalcoWeb;

    ModuloDaPonte ModuloDoPalco()
    {
        FormClosed += (_, _) => PalcoDaCasca?.Dispose();
        return PalcoWeb.CriarModulo(() => PalcoDaCasca);
    }

    /// <summary>Depois do <see cref="Viewer.Start"/> de uma live de amigo: os controles do palco que ela entrou.</summary>
    void LigarControlesDaLive(IPalcoDeLives palco, Viewer v, PeerLink link)
    {
        string Qualidade() => _room?.Members.FirstOrDefault(m => m.Id == link.PeerId)?.Live?.Quality ?? "";
        var memoria = new AppStateMiniStore(_state, !Automated);
        if (palco is PalcoWeb web)
            web.Ligar(v, new DadosDaLive(() =>
            {
                var membro = _room?.Find(link.PeerId);
                var live = membro?.Live;
                return (membro != null ? NomeNaTela(membro) : NomeNaTela(link.PeerId, link.PeerNick), live?.Game ?? "",
                    live is { SinceUnixMs: > 0 } ? DateTimeOffset.FromUnixTimeMilliseconds(live.SinceUnixMs) : null);
            }, Qualidade, () => WatchersRoster(link), memoria, DenunciaDoPlayer(link), QualidadeDaLigacao(link), ReacoesDaLive(link))); // MainForm.Reacoes.cs
        else
            PlayerOverlay.ShowFor(v, Qualidade, () => WatchersRoster(link), memoria, text => Ui(() => Notify(text)), palco as PlayerStage, DenunciaDoPlayer(link), QualidadeDaLigacao(link)); // MainForm.Denuncia.cs; MainForm.QualidadeLive.cs
    }

    /// <summary>O mesmo para a prévia da própria live: sem denúncia, sem rede e sem ninguém "assistindo".</summary>
    void LigarControlesDaPrevia(IPalcoDeLives palco, Viewer v)
    {
        var memoria = new AppStateMiniStore(_state, !Automated);
        if (palco is PalcoWeb web)
            web.Ligar(v, new DadosDaLive(() => ("Você", _liveGame ?? "", null), () => LiveQuality, () => Array.Empty<RosterEntry>(), memoria));
        else
            PlayerOverlay.ShowFor(v, () => LiveQuality, () => Array.Empty<RosterEntry>(), memoria, text => Ui(() => Notify(text)), palco as PlayerStage);
    }

    /// <summary>A casca deixou de existir com live aberta: o vídeo vai para a tela de sempre (reserva), sem reabrir.</summary>
    void ReservarPalcoWeb()
    {
        if (PalcoDaCasca is { Count: > 0 } palco && !IsDisposed) palco.Reservar(_stageCanvas);
    }

    sealed class DonoDoPalco(MainForm app) : IDonoDoPalco
    {
        public Form Janela => app;
        public Control Casca => app._cascaHost;
        public Size AreaDaPagina => app._cascaWeb?.Navegador is { IsDisposed: false } pagina ? pagina.ClientSize : app._cascaHost.ClientSize;
        public double PxDaPagina => app.PxDaPagina;
        public double EscalaDaCasca => UiScale.Factor(app);
        public bool PalcoAVista => app.JanelaAVista && (app.PalcoDaCasca is { EmReserva: true } ? app._stageView : app._cascaCobre && app._telaNaCasca == RotasDaCasca.Palco);
        public bool TelaCheia => app._fullscreenStage;
        // a tela cheia do filme tem a marca dela no player: sai pelo caminho do Cinema
        public void AlternarTelaCheia()
        {
            if (app._filmeView && !app._stageView) app.AlternarTelaCheiaCinema();
            else app.ToggleFullscreen();
        }
        // com o Transmitir em coluna o _stageView também é verdadeiro, mas o palco não está à vista
        public bool NoPalco => app.VistaAtual() == SideView.Stage;
        public bool MostrarPalco()
        {
            if (!app.JanelaAVista) app.ShowMain();
            if (!NoPalco) app.ShowView(true);
            return NoPalco; // falso também quando o Transmitir está ocupado e recusa a troca
        }
        public void Contar(int lives) => app.StreamsChanged(lives);

        public void Mudou(bool jaJa)
        {
            if (app.IsDisposed) return;
            if (jaJa && app.ModuloPodeSair(PalcoDaPonte.Modulo)) app._cascaWeb?.EmitirModuloMudou(PalcoDaPonte.Modulo);
            else app.AvisarModulo(PalcoDaPonte.Modulo);
        }

        public void VideoApareceu()
        {
            app.FecharCentralDeAvisos();
            app._dialogos?.CancelarDaTela(caixaPerdida: true);
        }

        public bool MostrarReacoes { get => !app._state.ReacoesDosOutrosEscondidas; set => app.MostrarReacoesDosOutros(value); }
        public bool AnimarEmotes => app.AnimarEmotes;
        public Task<string?> EscolherEmoteAsync(string live, Rectangle ancora, Action devolverFoco, Func<bool> aindaVale, Net.ConjuntoDeEmotes? daLive) => app.EscolherEmoteAsync(live, ancora, devolverFoco, aindaVale, daLive);
        public void FecharEmotes() => app.FecharEmotes();
        public bool PodeCopiarLink => app.PodeCopiarLinkDaLive; // MainForm.LinkDaLive.cs
        public void PedirLink(Rectangle ancora, bool opcoes) => app.PedirLinkDaLive(ancora, opcoes);
        public void Avisar(string frase) => app.Ui(() => app.Notify(frase));
        public void FocarAPagina() { if (Form.ActiveForm == app) app._cascaWeb?.Focar(); }
    }

    // ------------------------------------------------------------------ para o sandbox e os testes: os mesmos caminhos da página, sem regra nova. Thread da tela.

    /// <summary>O palco da casca como o app o vê agora (vazio = sem live ou no palco de sempre).</summary>
    internal IReadOnlyList<LiveNoApp> PalcoSituacao() => PalcoDaCasca?.Situacao() ?? [];
    /// <summary>Assiste a live do amigo (id na sala), como o clique no cartão; se já assiste, não faz nada.</summary>
    internal void PalcoAssistir(string idDoAmigo) { if (!IsWatching(idDoAmigo)) ToggleWatchFriend(idDoAmigo); }
    internal bool PalcoParar(string id) => PalcoDaCasca?.Parar(id) == true;
    internal void PalcoTelaCheia(string id) => PalcoDaCasca?.TelaCheia(id);
    internal void PalcoPequena(string id) => PalcoDaCasca?.Pequena(id);
    internal void PalcoConsertar(string id) => PalcoDaCasca?.Consertar(id);
    internal void PalcoVolume(string id, int valor) => PalcoDaCasca?.Volume(id, valor);
    internal void PalcoMudo(string id) => PalcoDaCasca?.Mudo(id);
    /// <summary>O mesmo tratador do <see cref="PalcoNativo.Gesto"/>.</summary>
    internal void PalcoGesto(string id, GestoDaPeca tipo, Point naPeca, int roda = 0) => PalcoDaCasca?.AoGesto(id, tipo, naPeca, roda);
}

using Streemu.Net;
using Streemu.Ui;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// O link da live no app (spec 059, F3). Quem recebe: <c>streemu://live/&lt;código&gt;</c> pergunta antes de pôr alguém num grupo e abre a live pelo mesmo caminho do
/// link assistir (<c>TryPendingWatch</c>, MainForm.Grupo.cs). Quem transmite: copiar e cancelar o link, pelo botão da prévia no palco (só na interface nova).
/// As regras puras e as frases estão em <see cref="LinkDaLive"/> (Net/ContaLinkLive.cs). O código e o link nunca vão para o log.
/// </summary>
public sealed partial class MainForm
{
    /// <summary>Código que chegou por link e espera a conta (ou a vez).</summary>
    string? _linkLivePendente;
    /// <summary>Quando o último link chegou (o relógio do Windows ligado, em ms).</summary>
    long _linkLiveChegou;
    bool _abrindoLinkDaLive, _mexendoNoLink;
    /// <summary>A transmissão pedida pelo link da live e quem a transmite: <c>TryPendingWatch</c> espera mais por ela e a procura também pela pessoa.</summary>
    string? _watchDaLive, _donoDaLive;

    /// <summary>
    /// Há um link esperando a conta, a rede ou a resposta da pergunta: a atualização automática não pode reiniciar o app agora, senão ele se perde. Só por
    /// <see cref="LinkDaLive.ValidadeDaEspera"/>: um link esquecido na tela de entrada não pode deixar o app sem atualizar para sempre.
    /// </summary>
    bool LinkDaLiveEmEspera => (_linkLivePendente != null || _abrindoLinkDaLive) && LinkDaLive.EsperaVale(_linkLiveChegou, Environment.TickCount64);

    void GuardarLinkDaLive(string? codigo)
    {
        _linkLivePendente = codigo;
        if (codigo != null) _linkLiveChegou = Environment.TickCount64;
    }

    // ------------------------------------------------------------------ quem recebe

    /// <summary>O código que está sendo aberto agora e o último que levou a uma live: a página manda clicar de novo se nada acontecer, e o segundo clique não pode repetir a pergunta nem pedir a live duas vezes.</summary>
    string? _linkEmCurso, _linkAberto;
    /// <summary>Quando a live do link foi achada e pedida (<c>TryPendingWatch</c>); zero enquanto a sala não a mostrou.</summary>
    long _linkAbertoEm;

    /// <summary>A conta acabou: a live que o link pediu era dela. Sem isto, a próxima conta teria o clique ignorado e leria um aviso que não é dela. O link que ainda espera a conta fica.</summary>
    void EsquecerLiveDoLink()
    {
        if (_pendingWatch != null && _pendingWatch == _watchDaLive) _pendingWatch = null;
        _watchDaLive = _donoDaLive = _linkAberto = null;
    }

    /// <summary>Com o app aberto, minimizado ou na bandeja. Sem conta, o link fica guardado até entrar (como o convite).</summary>
    void ReceberLinkDaLive(string codigo)
    {
        ShowMain();
        bool esperandoASala = _pendingWatch != null && _pendingWatch == _watchDaLive;
        if (codigo == _linkEmCurso || codigo == _linkAberto && (esperandoASala || Environment.TickCount64 - _linkAbertoEm < 5000)) return;
        GuardarLinkDaLive(codigo);
        if (_conta is not { TemConta: true })
        {
            MostrarEntrada(true);
            Notify("Entre na sua conta para abrir a live. O link fica guardado por 30 minutos.");
            return;
        }
        _ = ProcessarLinkDaLiveAsync();
    }

    /// <summary>Chamado também quando a conta fica de pé e há um link guardado (MainForm.Conta.cs).</summary>
    async Task ProcessarLinkDaLiveAsync()
    {
        if (_abrindoLinkDaLive) return; // o que está em curso pega o mais novo quando acabar
        _abrindoLinkDaLive = true;
        try
        {
            while (!IsDisposed && _linkLivePendente is { } codigo && _conta is { TemConta: true } conta)
            {
                _linkLivePendente = null;
                if (!LinkDaLive.EsperaVale(_linkLiveChegou, Environment.TickCount64)) { AvisarNoApp(LinkDaLive.EsperouDemais, TipoDeAviso.Info); continue; } // esquecido na tela de entrada: não pergunta horas depois
                _linkEmCurso = codigo;
                await AbrirLinkDaLiveAsync(conta, codigo);
                _linkEmCurso = null;
            }
        }
        finally { _abrindoLinkDaLive = false; _linkEmCurso = null; }
    }

    async Task AbrirLinkDaLiveAsync(Conta conta, string codigo)
    {
        ShowMain();
        var sessao = await conta.RelerGruposAsync();
        if (IsDisposed) return;
        if (sessao == EstadoSessao.Encerrada || !conta.TemConta)
        {
            _linkLivePendente ??= codigo; // o link espera entrar de novo
            _ = VerificarContaAsync(); // leva à tela de entrada
            return;
        }
        if (sessao == EstadoSessao.SemRede) { AvisarNoApp("Sem internet ou o servidor não respondeu. Confira a conexão e clique no link de novo.", TipoDeAviso.Erro); return; }

        var quem = conta.ContaId;
        string grupo = LinkDaLive.GrupoDoCodigo(codigo);
        if (conta.Grupos.All(g => g.Id != grupo)) // quem já é do grupo vai direto à live
        {
            var (info, falha) = await conta.VerLinkDaLiveAsync(codigo);
            if (IsDisposed) return;
            if (info == null) { AvisarNoApp(falha ?? LinkDaLive.Acabou, TipoDeAviso.Erro); return; }
            if (info.Estado == "cheio") { AvisarNoApp(LinkDaLive.Cheio, TipoDeAviso.Erro); return; }
            bool aceitou = await PerguntarSobreOLinkAsync(info); // NUNCA entra sozinho
            if (IsDisposed) return;
            if (!conta.TemConta || conta.ContaId != quem) { _linkLivePendente ??= codigo; return; } // trocou de conta com a pergunta aberta: pergunta de novo à nova
            if (!aceitou) { AvisarNoApp("Você não entrou no grupo.", TipoDeAviso.Info); return; }
        }

        var r = await conta.EntrarPeloLinkAsync(codigo);
        if (IsDisposed) return;
        if (!conta.TemConta || conta.ContaId != quem) return; // a conta mudou com o pedido no ar: a live era da outra, e VoltarParaSalaVazia já a esqueceu
        if (!r.Ok) { AvisarNoApp(r.Texto ?? "Não deu certo. Clique no link de novo.", TipoDeAviso.Erro); return; }
        SincronizarSalas();
        _gruposInfo.Remove(r.GrupoId!);
        AtualizarGruposUi();
        if (r.Dono == conta.ContaId) { AvisarNoApp(LinkDaLive.Proprio, TipoDeAviso.Info); return; }
        if (r.Sala == null) { AvisarNoApp(LinkDaLive.Parou, TipoDeAviso.Info); return; }
        _pendingWatch = _watchDaLive = r.Sala;
        _donoDaLive = r.Dono;
        (_linkAberto, _linkAbertoEm) = (codigo, 0);
        _pendingWatchAt = DateTime.Now;
        TryPendingWatch();
    }

    /// <summary>Como a pergunta do convite: na interface nova é da página, com o foco em "Agora não"; na antiga, a caixa do Windows com o "Não" marcado.</summary>
    async Task<bool> PerguntarSobreOLinkAsync(LinkDaLivePublico l)
    {
        const string Titulo = "Assistir a uma live";
        var (texto, sim) = LinkDaLive.Pergunta(l);
        if (MenuNaPagina)
            return await PerguntarNoAppAsync(new DialogoWeb(Titulo, texto, [new("nao", "Agora não"), new("entrar", sim, TipoDeBotao.Primario)], FocoNoSeguro: true) { Global = true }) == "entrar";
        return MessageBox.Show(this, texto, Titulo, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    // ------------------------------------------------------------------ quem transmite

    /// <summary>O botão de copiar o link vale agora? O palco pergunta a cada passo, então some assim que deixa de valer.</summary>
    bool PodeCopiarLinkDaLive => _conta is { TemConta: true, LinkDaLiveLigado: true } c
        && LinkDaLive.PodeCopiar(c.LinkDaLiveLigado, NavegadorLigado, _streamId != null && (_sender.Running || _fakeLive), Privada.Ligada, c.Grupos.Count > 0);

    /// <summary>Os grupos com link copiado nesta sessão do app e ainda não cancelado (id e nome), e a conta que os criou. Só para oferecer o cancelar depois da live.</summary>
    readonly Dictionary<string, string> _meusLinks = new();
    string? _contaDosMeusLinks;
    /// <summary>Quando a live parou (ms do relógio do Windows ligado); nulo com ela no ar. O link segue valendo por mais um tempo (<see cref="LinkDaLive.ValidadeDepoisDaLive"/>).</summary>
    long? _livePublicaParou;

    /// <summary>A live começou: o link vencido não volta a valer, e a privada mata os que havia.</summary>
    void LinkDaLiveAoComecar()
    {
        if (Privada.Ligada || !LinkDaLive.ValeDepoisDaLive(_livePublicaParou, Environment.TickCount64)) _meusLinks.Clear();
        _livePublicaParou = null;
    }

    /// <summary>A live acabou. O botão de cancelar some com a prévia, então o cancelar passa para o menu da bandeja até o link vencer.</summary>
    /// <param name="avisar">Falso quando já há outro aviso para o fim da live.</param>
    void LinkDaLiveAoParar(bool avisar)
    {
        if (_meusLinks.Count == 0) return;
        _livePublicaParou = Environment.TickCount64;
        if (avisar) _ = AvisarQueAindaValeAsync();
    }

    /// <summary>A prévia sai do palco um pouco depois de a live parar. Avisar antes disso escreveria no topo do palco, que some junto com ela.</summary>
    async Task AvisarQueAindaValeAsync()
    {
        await Task.Delay(1500);
        if (IsDisposed || !MeuLinkAindaVale) return;
        AvisarDoLink(LinkDaLive.AindaVale, balao: false);
        if (!JanelaAVista && !Automated) MostrarBalao(5000, UiBrand.Name, LinkDaLive.AindaVale, ToolTipIcon.Info); // não responde a um clique: respeita o silêncio
    }

    /// <summary>A live parou e um link meu ainda põe gente no grupo. A atualização automática espera: reiniciar apagaria o cancelar da bandeja.</summary>
    bool MeuLinkAindaVale => _meusLinks.Count > 0 && _livePublicaParou is { } parou && LinkDaLive.ValeDepoisDaLive(parou, Environment.TickCount64);

    /// <summary>O cancelar no menu da bandeja, só depois da live e enquanto o link ainda vale (com ela no ar, o cancelar está no botão da prévia).</summary>
    void AddCancelarLinkNaBandeja(ContextMenuStrip menu)
    {
        if (!MeuLinkAindaVale || _conta is not { TemConta: true } conta || conta.ContaId != _contaDosMeusLinks) return;
        foreach (var (id, nome) in _meusLinks)
        {
            string rotulo = _meusLinks.Count == 1 ? "Cancelar link da live" : "Cancelar link da live do grupo " + nome.Replace("&", "&&");
            menu.Items.Add(rotulo, null, (_, _) => _ = CancelarMeuLinkAsync(id));
        }
    }

    /// <summary>O link passou a valer ou deixou de valer: os botões (prévia, Início, Transmitir e barra lateral) somem ou aparecem sem esperar o relógio.</summary>
    void ConferirBotoesDoLink()
    {
        PalcoDaCasca?.ConferirLink();
        AvisarInicio();
        AvisarModulo(ModuloTransmitir);
        AtualizarBarraWeb();
    }

    /// <summary>Um retângulo da página da casca (px CSS) na tela do Windows, para o menu se apoiar no botão clicado.</summary>
    Rectangle NaTelaDaCasca(Rectangle css)
    {
        double e = PxDaPagina;
        return _cascaHost.RectangleToScreen(new((int)Math.Round(css.X * e), (int)Math.Round(css.Y * e), (int)Math.Round(css.Width * e), (int)Math.Round(css.Height * e)));
    }

    /// <summary>O clique num dos botões (prévia, Início, Transmitir ou barra lateral). Com mais de um grupo, o menu pergunta qual antes de copiar.</summary>
    /// <param name="ancora">O botão, na tela.</param>
    /// <param name="opcoes">O menu do botão (cancelar), e não copiar.</param>
    /// <param name="lado">Para onde o menu de grupos abre: na barra lateral, à direita dela.</param>
    void PedirLinkDaLive(Rectangle ancora, bool opcoes, LadoDoMenu lado = LadoDoMenu.Acima)
    {
        if (!PodeCopiarLinkDaLive || _conta is not { } conta) { AvisarDoLink(LinkDaLive.SoNoArEPublica, passageiro: true); return; }
        var grupos = conta.Grupos.ToList();
        if (opcoes)
        {
            AbrirMenuDoApp("link-da-live-opcoes", null, () => conta.Grupos.Select(g => new ItemDeMenu("c:" + g.Id,
                conta.Grupos.Count == 1 ? "Cancelar link" : "Cancelar link do grupo " + g.Nome, () => _ = CancelarMeuLinkAsync(g.Id))).ToList(), ancora, LadoDoMenu.Acima);
            return;
        }
        if (grupos.Count == 1) { _ = CopiarMeuLinkAsync(grupos[0].Id, grupos[0].Nome); return; }
        AbrirMenuDoApp("link-da-live", "Link para qual grupo?", () => conta.Grupos.Select(g => new ItemDeMenu("g:" + g.Id,
            g.Nome.Length > 0 ? g.Nome : "(sem nome)", () => _ = CopiarMeuLinkAsync(g.Id, g.Nome))).ToList(), ancora, lado);
    }

    (bool Copiou, long Quando)? _respostaDoLink;

    /// <summary>O botão da barra diz por alguns segundos se copiou: ela aparece em toda tela, também onde não há aviso flutuante nem palco (o filme, uma tela de sempre). O tique de 1 s da barra a apaga.</summary>
    bool? RespostaDoLinkNaBarra => _respostaDoLink is { } r && Environment.TickCount64 - r.Quando < 4000 ? r.Copiou : null;

    void ResponderNaBarra(bool copiou)
    {
        _respostaDoLink = (copiou, Environment.TickCount64);
        AtualizarBarraWeb();
    }

    async Task CopiarMeuLinkAsync(string grupoId, string nome)
    {
        if (_mexendoNoLink || _conta is not { } conta) return;
        _mexendoNoLink = true;
        try
        {
            _respostaDoLink = null; // "Link copiado" do grupo anterior, com a cópia nova no ar, faria colar o convite errado
            AtualizarBarraWeb();
            AvisarDoLink("Copiando o link...", passageiro: true); // responde no clique; a rede vem depois
            var r = await conta.CriarLinkDaLiveAsync(grupoId);
            if (IsDisposed) return;
            if (!r.Ok) { Log.Info($"Link da live: não criou ({r.Erro})."); ConferirBotoesDoLink(); ResponderNaBarra(false); AvisarDoLink(r.Texto ?? "Não deu certo. Clique de novo.", passageiro: true); return; }
            if (_contaDosMeusLinks != conta.ContaId) _meusLinks.Clear();
            _contaDosMeusLinks = conta.ContaId;
            _meusLinks[grupoId] = LinkDaLive.DaRede(nome, 40, "sem nome"); // já existe no servidor, mesmo que a cópia falhe
            if (_streamId == null) _livePublicaParou ??= Environment.TickCount64; // a live parou com o pedido no ar
            if (!PodeCopiarLinkDaLive) { AvisarDoLink("A live mudou e o link não foi copiado. Com ela no ar e pública, clique de novo.", passageiro: true); return; }
            try { Clipboard.SetText(r.Link!); }
            catch (Exception e)
            {
                Log.Info($"Link da live: não consegui copiar ({e.GetType().Name}).");
                ResponderNaBarra(false);
                AvisarDoLink("Não consegui copiar: outro programa está usando a área de transferência. Clique de novo.", passageiro: true);
                return;
            }
            Log.Info("Link da live copiado.");
            ResponderNaBarra(true);
            AvisarDoLink(LinkDaLive.Copiado(LinkDaLive.DaRede(nome, 40, "do link")), passageiro: true);
        }
        finally { _mexendoNoLink = false; }
    }

    async Task CancelarMeuLinkAsync(string grupoId)
    {
        if (_conta is not { } conta) return;
        if (_mexendoNoLink) { AvisarDoLink("O link NÃO foi cancelado: outro pedido ainda está em curso. Tente de novo em alguns segundos."); return; }
        _mexendoNoLink = true;
        try
        {
            var r = await conta.CancelarLinkDaLiveAsync(grupoId);
            if (IsDisposed) return;
            if (r.Ok) _meusLinks.Remove(grupoId); else Log.Info($"Link da live: não cancelou ({r.Erro}).");
            AvisarDoLink(r.Ok ? "Link cancelado. Ninguém mais entra por ele; quem já entrou continua no grupo." : r.Texto ?? "Não deu certo. Tente cancelar de novo.");
        }
        finally { _mexendoNoLink = false; }
    }

    /// <summary>A última frase do link que foi para a linha de status.</summary>
    string? _fraseDoLinkNaLinha;

    /// <summary>Como o <c>Notify</c>, mas sem gravar no log: a frase leva o nome do grupo.</summary>
    /// <param name="balao">Com a janela fora da vista, mostra também o balão, mesmo no silêncio (responde a um clique).</param>
    /// <param name="passageiro">Resposta ao clique de copiar: com a página à vista basta o aviso flutuante (na linha de status viraria um bloco fixo no Início). O resto fica também na
    /// linha: a janela pode estar "à vista" atrás do jogo, e "ainda vale por 10 minutos" ou "NÃO foi cancelado" precisam durar mais que o flutuante (até a sala atualizar a linha).</param>
    void AvisarDoLink(string frase, bool balao = true, bool passageiro = false)
    {
        if (!(passageiro && CascaAVista)) _groupStatus.Text = _fraseDoLinkNaLinha = frase;
        else if (_fraseDoLinkNaLinha != null && _groupStatus.Text == _fraseDoLinkNaLinha) _groupStatus.Text = DefaultStatus(); // "Link cancelado" não pode ficar ao lado de "Link copiado"
        AvisoNaCasca(frase, repetir: true); // responde a um clique: copiar de novo em seguida também precisa de resposta
        PalcoDaCasca?.Avisar(frase); // com o vídeo por cima, o aviso flutuante ficaria atrás dele
        // o cancelar da bandeja: com a janela escondida ou minimizada, a falha não pode passar em branco. Sem o MostrarBalao: no silêncio ele cala (isto responde a um clique) e grava a frase no log
        if (balao && !JanelaAVista && !Automated) _tray?.ShowBalloonTip(5000, UiBrand.Name, frase, ToolTipIcon.Info);
    }
}

using System.Text.Json.Nodes;
using Streemu.Net;
using Streemu.Telemetria;
using Streemu.Util;

namespace Streemu.Filme;

/// <summary>
/// Filme pela transmissão (spec 011), lado de quem assiste: "Assistir agora, sem baixar" abre uma ligação própria com o anfitrião, pede o fluxo e mostra o player
/// (<see cref="StreamTela"/>) dentro da tela do filme. O lado do anfitrião está em <see cref="TransmissaoDoFilme"/>; a ligação desta classe com a janela, a série do
/// filme.csv e os testes automáticos ficam no <c>MainForm.FilmeStream.cs</c>.
/// O que é da janela chega pelas <see cref="Ligacoes"/>, lidas na hora (a janela troca a tela do filme, a sessão de telemetria e a tela cheia). Tudo roda na thread
/// da janela, menos o <see cref="Mpv.Find"/> e o <see cref="MpvInstalador"/> (com o <see cref="Ligacoes.Relay"/>), que já rodavam fora dela no MainForm.
/// </summary>
internal sealed class AssistirTransmissao(AssistirTransmissao.Ligacoes ligar)
{
    /// <summary>
    /// O que quem assiste precisa da janela. <paramref name="Tela"/> é a tela do filme aberta (o <c>_filmeForm</c>), <paramref name="Links"/> as ligações do filme por id
    /// (o dicionário da janela, nunca trocado), <paramref name="Encerrado"/> e <paramref name="Descartando"/> são o <c>IsDisposed</c> e o <c>Disposing</c> da janela,
    /// <paramref name="TelaCheia"/> e <paramref name="AlternarTelaCheia"/> o <c>_fullscreenStage</c> e o <c>ToggleFullscreen</c>, <paramref name="Relay"/> o
    /// <c>RelayConfig.Load(_state)</c> (lido fora da janela, no instalador do mpv), <paramref name="MeuId"/> o <c>_room?.MyId</c> e <paramref name="Telemetria"/> o <c>_teleSessao</c>.
    /// </summary>
    public sealed record Ligacoes(
        Func<FilmeTela?> Tela,
        IReadOnlyDictionary<string, PeerLink> Links,
        Func<bool> Encerrado,
        Func<bool> Descartando,
        Func<bool> Automatizado,
        Func<bool> TelaCheia,
        Action AlternarTelaCheia,
        Action MostrarFilme,
        Func<RelayConfig.Settings?> Relay,
        Func<JsonObject, Task<(string? Erro, PeerLink? Link)>> LigarAoAnfitriao,
        Action<string> SairLigacao,
        Func<string?> MeuId,
        Func<SessaoLocal?> Telemetria,
        Action GravarSerie,
        Action<string> Notify,
        Func<string> Nick);

    readonly Ligacoes _ligar = ligar;

    // os mesmos nomes do MainForm, lidos na hora: o corpo dos métodos veio de lá sem mudar
    FilmeTela? _filmeForm => _ligar.Tela();
    IReadOnlyDictionary<string, PeerLink> _filmeLinks => _ligar.Links;
    bool _fullscreenStage => _ligar.TelaCheia();
    bool Automated => _ligar.Automatizado();
    SessaoLocal? _teleSessao => _ligar.Telemetria();
    string Nick => _ligar.Nick();

    StreamTela? _streamTela;
    /// <summary>A ligação do player aberto aqui (quem assiste) e o nome do anfitrião dela.</summary>
    string? _streamSid, _streamAnfitriao;
    TaskCompletionSource<JsonObject>? _streamInfo;

    /// <summary>O player aberto aqui (nulo = nenhum).</summary>
    public StreamTela? Tela => _streamTela;
    /// <summary>A ligação do player aberto aqui. O MainForm.FilmeSinal.cs a zera de propósito quando o anfitrião some, para o player ficar aberto com o aviso.</summary>
    public string? Sid { get => _streamSid; set => _streamSid = value; }
    /// <summary>"Assistir agora" está conectando (o player ainda não existe).</summary>
    public bool Abrindo => _streamAbrindo;

    /// <summary>
    /// Mensagens da ligação do filme sobre o fluxo, nas ligações em que este PC assiste (<c>!link.IAmSender</c>); o FilmeStreamControle do MainForm manda as de
    /// <c>link.IAmSender</c> para o <see cref="TransmissaoDoFilme.Controle"/>.
    /// </summary>
    public void Controle(PeerLink link, JsonObject m)
    {
        switch (m["type"]?.GetValue<string>())
        {
            case "filme_estado" when !link.IAmSender && link.SessionId == _streamSid: _streamTela?.Estado(m); break;
            case "filme_permissoes" when !link.IAmSender && link.SessionId == _streamSid: _streamTela?.Permissoes(m); break;
            // fila de episódios e "Na sessão" inteira: o anfitrião manda a todos; app antigo não manda e a janela fica como era
            case "filme_pessoas" when !link.IAmSender && link.SessionId == _streamSid: _streamTela?.Pessoas(m); break;
            case "filme_fila" when !link.IAmSender && link.SessionId == _streamSid: _streamTela?.Fila(m); break;
            case "filme_trocar" when !link.IAmSender && link.SessionId == _streamSid: _streamTela?.Trocar(m); break;
            case "filme_stream_info" when !link.IAmSender && link.SessionId == _streamPedidoSid: _streamInfo?.TrySetResult(m); break;
            case "filme_stream_epoca" when !link.IAmSender && link.SessionId == _streamSid:
                _streamTela?.Epoca(m["epoca"]?.GetValue<int>() ?? 0, m["pos"]?.GetValue<double>() ?? 0);
                break;
            case "filme_stream_aviso" when !link.IAmSender && link.SessionId == _streamSid: _streamTela?.Aviso(m["texto"]?.GetValue<string>() ?? ""); break;
        }
    }

    // ------------------------------------------------------------------ quem assiste

    /// <summary>"Assistir agora, sem baixar": entra na sala do filme (ligação própria), pede o fluxo e abre a janela com o mpv.</summary>
    public async Task AssistirStreamAsync(JsonObject? anuncio, bool teste = false)
    {
        if (_streamTela is { IsDisposed: false }) { if (!teste) RetomarStreamFilme(); if (_filmeForm != null) _filmeForm.StreamAbrindo = false; return; }
        // caso de 11/11: um clique duplo abria dois players e duas ligações, porque a _streamTela só existe depois de conectar (~1 s)
        if (anuncio == null || _streamAbrindo) return;
        _streamAbrindo = true;
        try { await AssistirStreamLigarAsync(anuncio, teste); }
        finally { _streamAbrindo = false; _streamPedidoSid = null; _streamInfo = null; if (_filmeForm != null) _filmeForm.StreamAbrindo = false; }
    }

    bool _streamAbrindo;
    string? _streamPedidoSid;

    public void RetomarStreamFilme()
    {
        if (_streamTela is not { IsDisposed: false } tela) return;
        if (tela.TopLevel) { if (!Automated) tela.Activate(); return; }
        _ligar.MostrarFilme();
        _filmeForm?.RetomarPlayer();
    }

    /// <summary>A marca dos players sai do próprio ToggleFullscreen (MainForm.Janela.cs).</summary>
    public void AlternarTelaCheiaCinema() => _ligar.AlternarTelaCheia();

    async Task AssistirStreamLigarAsync(JsonObject anuncio, bool teste)
    {
        // caso de 11/11: sem o mpv, "Assistir agora" só mandava abrir o filme pelo botão normal; agora instala como ele (MpvInstalador), com o progresso no card do filme
        string? mpvExe = await Task.Run(Mpv.Find); // fora da janela: a primeira conferência do SHA-256 do mpv leva uns instantes
        if (mpvExe == null)
        {
            var tela = _filmeForm;
            try { mpvExe = await Task.Run(() => MpvInstalador.InstalarAsync(_ligar.Relay(), new Progress<string>(t => tela?.Avisar(t)), CancellationToken.None)); }
            catch (Exception e)
            {
                Log.Info($"[filme] mpv: {e.Message}");
                _ligar.Notify($"Não consegui baixar o player do filme: {e.Message}.");
                tela?.Avisar($"Não consegui baixar o player do filme: {e.Message}.");
                return;
            }
        }
        var (erro, link) = await _ligar.LigarAoAnfitriao(anuncio);
        if (erro != null || link == null) { _ligar.Notify(erro ?? "Não consegui conectar com o anfitrião."); return; }
        _streamInfo = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _streamPedidoSid = link.SessionId;
        link.Tunnel.SendControl(new JsonObject { ["type"] = "filme_stream_quero" });
        var pronto = await Task.WhenAny(_streamInfo.Task, Task.Delay(15000));
        if (pronto != _streamInfo.Task) { _ligar.Notify($"{link.PeerNick} não respondeu ao pedido para assistir. Ele precisa estar com a transmissão do filme ligada."); _ligar.SairLigacao(link.SessionId); return; }
        var info = _streamInfo.Task.Result;
        if (_ligar.Encerrado() || _ligar.Descartando() || !_filmeLinks.TryGetValue(link.SessionId, out var atual) || atual != link) return;
        try
        {
            string perfil = info["perfil"]?.GetValue<string>() ?? "";
            // a hora do anfitrião (o relógio comum da ligação, 7.2): a janela segue a linha do tempo da Sessao dele
            var tela = new StreamTela(info["titulo"]?.GetValue<string>() ?? (string?)anuncio["nome"] ?? "Filme", EnvioStream.UrlDoEspectador(link), info["duracao"]?.GetValue<double>() ?? 0, perfil,
                () => link.Tunnel.PeerClockOffsetUs is long o ? Tunnel.NowUs + o : null, link.PeerNick) { MeuNome = Nick, MeuId = _ligar.MeuId() ?? "" };
            tela.Comando += (cmd, pos) =>
            {
                Log.Info($"[filme] pedi {cmd}{(pos is double p ? $" {p:0.#} s" : "")} ao anfitrião pela transmissão.");
                link.Tunnel.SendControl(new JsonObject { ["type"] = "filme_stream_cmd", ["cmd"] = cmd, ["pos"] = pos });
            };
            tela.Carregado += (seq, filme) => link.Tunnel.SendControl(new JsonObject { ["type"] = "filme_stream_carregado", ["seq"] = seq, ["filme"] = filme });
            tela.Recarregar += () => link.Tunnel.SendControl(new JsonObject { ["type"] = "filme_stream_recarregar" });
            tela.BytesRecebidos = () => link.Tunnel.RxBytes;
            // quem assiste pela transmissão não tem Sessao: os eventos filme e filme_fim (papel "stream") saem daqui, para a análise não ficar cega deste lado
            string? Caminho() => link.Tunnel.Target is { } c ? (c.Kind == CandKind.Direct ? "direto" : "relay") : null;
            var filmeId = anuncio["filme"]?.DeepClone();
            tela.Fechou += () =>
            {
                var fim = tela.Resumo();
                fim["papel"] = "stream"; fim["filme"] = filmeId?.DeepClone(); fim["perfil"] = perfil; fim["caminho"] = Caminho(); fim["anfitriao"] = link.PeerNick;
                _teleSessao?.Evento("filme_fim", fim);
                _ligar.GravarSerie();
                // só a ligação desta janela: o SairSala() derrubava todas e deixava outra janela órfã (caso de 11/11)
                if (_streamTela == tela) { _streamTela = null; _streamSid = null; }
                _ligar.SairLigacao(link.SessionId);
                if (!teste && !_ligar.Encerrado() && !_ligar.Descartando() && _fullscreenStage && tela.EmTelaCheia) AlternarTelaCheiaCinema(); // a tela cheia de uma live por cima não é deste player
            };
            _streamTela = tela; _streamSid = link.SessionId; _streamAnfitriao = link.PeerNick;
            if (teste) { tela.ModoTeste(); tela.Show(); }
            else
            {
                tela.TelaCheiaPedida += AlternarTelaCheiaCinema;
                _filmeForm!.MostrarTransmissao(tela);
                _ligar.MostrarFilme();
            }
            await tela.AbrirAsync(mpvExe);
            if (tela.IsDisposed || _streamTela != tela) return;
            Log.Info($"[filme] assistindo {link.PeerNick} pela transmissão ({perfil}), caminho {Caminho() ?? "?"}.");
            _teleSessao?.Evento("filme", new JsonObject
            {
                ["papel"] = "stream", ["filme"] = filmeId?.DeepClone(), ["perfil"] = perfil, ["duracao_s"] = info["duracao"]?.DeepClone(), ["caminho"] = Caminho(),
                ["relogio_ida_volta_ms"] = Math.Round(link.Tunnel.PeerClockRttMs, 2), ["anfitriao"] = link.PeerNick,
            });
            if (info["estado"] is JsonObject estado) tela.Estado(estado);
            tela.Epoca(info["epoca"]?.GetValue<int>() ?? 0, info["pos"]?.GetValue<double>() ?? 0);
        }
        catch (Exception e)
        {
            Log.Info($"[filme] não deu para abrir o filme pela transmissão: {e.Message}");
            _ligar.Notify($"Não deu para abrir o filme: {e.Message}");
            if (_streamTela != null) _streamTela.Close(); else _ligar.SairLigacao(link.SessionId);
        }
    }

    /// <summary>A ligação com um amigo do filme acabou: se era a ligação do player aberto aqui, o player fecha (quem recebe o fluxo fica no <see cref="TransmissaoDoFilme.FimDaLigacao"/>).</summary>
    public void FimDaLigacao(string sid)
    {
        if (sid == _streamSid && _streamTela is { } t)
            FecharStreamTela(t, $"A conexão com {_streamAnfitriao} caiu. Clique em \"Assistir agora\" de novo.", "a ligação com o anfitrião acabou");
    }

    /// <summary>
    /// Quem assiste: o anfitrião fechou o filme (filme_fim pela ligação ou filme_fechado pela sala). Caso de 11/11: quem assiste não tem Sessao, o filme_fim não fazia
    /// nada e o player ficava aberto e congelado até a pessoa fechar o app.
    /// </summary>
    public void StreamAnfitriaoFechou(string peerId)
    {
        if (_streamTela is not { } t || _streamSid == null || !_filmeLinks.TryGetValue(_streamSid, out var l) || l.PeerId != peerId) return;
        FecharStreamTela(t, $"{l.PeerNick} fechou o filme.", "o anfitrião fechou o filme");
    }

    void FecharStreamTela(StreamTela t, string aviso, string motivo)
    {
        Log.Info($"[filme] fechando o player do filme pela transmissão: {motivo}.");
        _ligar.Notify(aviso);
        _filmeForm?.Avisar(aviso);
        t.FecharPor(motivo);
    }
}

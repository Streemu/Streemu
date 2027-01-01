using System.Text.Json.Nodes;
using Streemu.Media;
using Streemu.Net;
using Streemu.Telemetria;
using Streemu.Ui;
using Streemu.Ui.Multistream;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// O evento <c>live</c> de quem assiste a uma live de navegador (spec 045, 13). <c>via</c> é fechado ("navegador") e só existe neste caminho: a página
/// que transmite não manda telemetria, e sem ele o painel não sabe de onde veio a live. O evento de app para app não leva o campo.
/// </summary>
public static class LiveDoNavegadorNaTelemetria
{
    public const string Via = "navegador";

    public static JsonObject Assistindo(string transmissao, string ligacao, string amigo, bool salaDeConta)
    {
        var evento = new JsonObject { ["transmissao"] = transmissao, ["ligacao"] = ligacao, ["papel"] = "assiste", ["outro_install"] = amigo, ["outro_apelido"] = amigo, ["via"] = Via };
        if (salaDeConta) evento["outro_conta"] = amigo;
        return evento;
    }
}

/// <summary>
/// Assistir a quem transmite pelo navegador (spec 045, seção 13): o membro ao vivo com <c>versao</c> "web". O app oferta (<c>web_oferta</c>), a
/// <see cref="PonteEntrada"/> recebe por WebRTC e entrega ao player de sempre por SRT em 127.0.0.1, e a live entra no mesmo palco. Não usa
/// <see cref="PeerLink"/> nem o túnel: o caminho de app para app fica como estava. O player vai em <c>_linkViewers</c> (ícone, sincronia e status já olham lá);
/// o que é só de app (reações, conserto do host, taxa, miniatura) não sai daqui. Nunca imprime SDP, candidato nem IP (regras 4 e 9).
/// </summary>
public sealed partial class MainForm
{
    const string VersaoDoMembroWeb = "web";
    static readonly TimeSpan PrazoSemResposta = TimeSpan.FromSeconds(15), PrazoSemLigar = TimeSpan.FromSeconds(20), PrazoSemImagem = TimeSpan.FromSeconds(20),
        FolgaDaLiveSumida = TimeSpan.FromSeconds(5), EsperaDoTurn = TimeSpan.FromSeconds(3);
    /// <summary>
    /// Com o vídeo ligado e a conta presente sem live nenhuma, pode ser só a conexão web da sala piscando enquanto o app da mesma conta está aberto. O
    /// navegador espera o mesmo tempo pelo espectador que some (<c>FOLGA_SEM_SALA_MS</c>).
    /// </summary>
    static readonly TimeSpan FolgaDaSalaWebPiscando = TimeSpan.FromSeconds(20);
    const int MaiorMotivo = 200, MaiorFilaDeCandidatos = 100;

    /// <summary>Uma live de navegador que eu assisto (ou estou abrindo). Só a thread da tela mexe.</summary>
    sealed class AssistirWeb(string sid, string peerId, string peerNick, string streamId)
    {
        public string Sid { get; } = sid;
        public string PeerId { get; } = peerId;
        public string PeerNick { get; } = peerNick;
        public string StreamId { get; } = streamId;
        public DateTime Criada { get; } = DateTime.Now;
        public string? Grupo, Cx;
        public PonteEntrada? Ponte;
        public DateTime? OfertaEm, RespostaEm, LigadaEm, SemLiveDesde;
        public bool ImagemChegou;
        public List<CandidatoDoPar> MeusNaFila { get; } = new();
        public List<(string? Cx, CandidatoDoPar C)> DeleNaFila { get; } = new();
        public FileStream? CopiaDeTeste;
        public SessaoAssistida Resumo => new(PeerId, RespostaEm != null, Cx, LigadaEm != null);
    }

    readonly Dictionary<string, AssistirWeb> _assistindoWeb = new(StringComparer.Ordinal);

    AssistirWeb? AssistirWebDe(string amigoId) => _assistindoWeb.Values.FirstOrDefault(a => a.PeerId == amigoId);

    async Task AssistirNavegadorAsync(Member m, string origem)
    {
        if (m.Live == null || _room == null) return;
        string nome = NomeNaTela(m);
        if (!Tools.Available(out string falta)) { Notify(falta); return; }
        var a = new AssistirWeb(RandomId(12), m.Id, m.Nick, m.Live.StreamId) { Grupo = _salaUnida?.GrupoDaLive(m.Id, m.Live.StreamId) };
        _assistindoWeb[a.Sid] = a; // antes de qualquer await: já conta como assistindo (segundo clique, atualização, palco)
        _groupStatus.Text = $"Preparando a conexão com {nome}...";
        Log.Info($"Pedindo para assistir {m.Nick} ({m.Live.Quality}, pelo navegador) pelo {origem}.");
        RefreshMembers();
        try
        {
            var servidores = await ServidoresParaAssistirAsync();
            if (!AindaAssisto(a)) return;
            var copia = CopiaDoTsDeTeste(a);
            var ponte = await Task.Run(() => PonteEntrada.Nova(servidores, copia)); // o certificado da conexão leva um instante
            if (!AindaAssisto(a)) { ponte.Dispose(); return; }
            a.Ponte = ponte;
            LigarEventosDaEntrada(a, ponte);
            string oferta = await Task.Run(ponte.Ofertar);
            if (!AindaAssisto(a)) return;
            a.OfertaEm = DateTime.Now;
            EnviarAoNavegador(a, new JsonObject { ["tipo"] = "web_oferta", ["versao"] = VersaoDoProtocoloWeb, ["sala"] = a.StreamId, ["sdp"] = oferta });
            foreach (var c in a.MeusNaFila) EnviarCandidato(a, c);
            a.MeusNaFila.Clear();
        }
        catch (Exception e)
        {
            // só o tipo do erro: a mensagem da biblioteca pode trazer trecho do SDP (IP)
            Log.Info($"Não deu para preparar a conexão com o navegador de {m.Nick} ({e.GetType().Name}).");
            EncerrarAssistirWeb(a.Sid, tellPeer: false, why: $"Não deu para preparar a conexão com {nome}. Tente de novo; se repetir, reinicie o {UiBrand.Name}.");
        }
    }

    bool AindaAssisto(AssistirWeb a) => !IsDisposed && _assistindoWeb.TryGetValue(a.Sid, out var atual) && atual == a;

    /// <summary>STUN e, se o relay der, o TURN da conta. Vale mesmo sem a chave de transmitir para navegador: assistir não depende dela.</summary>
    async Task<ServidorIce[]> ServidoresParaAssistirAsync()
    {
        if (TurnGuardado == null) await Task.WhenAny(PrepararTurnDoNavegadorAsync(paraAssistir: true), Task.Delay(EsperaDoTurn));
        return TurnGuardado is { } turn ? [.. StunDoNavegador, turn] : StunDoNavegador;
    }

    Action<byte[]>? CopiaDoTsDeTeste(AssistirWeb a)
    {
        if (!Automated || TestDir == null || !File.Exists(Path.Combine(TestDir, "entrada-ts.ligado"))) return null;
        var arquivo = a.CopiaDeTeste = new FileStream(Path.Combine(TestDir, "entrada.ts"), FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        return b => { lock (arquivo) if (arquivo.CanWrite) { arquivo.Write(b); arquivo.Flush(); } };
    }

    void LigarEventosDaEntrada(AssistirWeb a, PonteEntrada ponte)
    {
        ponte.CandidatoLocal += c => Ui(() =>
        {
            if (!AindaAssisto(a)) return;
            if (a.OfertaEm == null) a.MeusNaFila.Add(c);
            else EnviarCandidato(a, c);
        });
        ponte.Ligou += () => Ui(() =>
        {
            if (!AindaAssisto(a) || a.LigadaEm != null) return;
            a.LigadaEm = DateTime.Now;
            Log.Info($"Navegador de {a.PeerNick} conectado em {(int)(a.LigadaEm.Value - a.Criada).TotalMilliseconds} ms (você assiste).");
            TelemetriaAssistirWeb(a, comecou: true);
            _room?.EnviarAtividade("assistindo", a.PeerId); // o mesmo aviso de quem assiste pelo app; live de navegador nunca é privada
        });
        ponte.Pronta += () => Ui(() => AbrirPlayerDoNavegador(a));
        ponte.Encerrou += frase => Ui(() =>
        {
            if (AindaAssisto(a)) EncerrarAssistirWeb(a.Sid, tellPeer: true, why: frase ?? $"A conexão com {a.PeerNick} caiu. Clique em Assistir de novo.");
        });
    }

    void EnviarCandidato(AssistirWeb a, CandidatoDoPar c) =>
        EnviarAoNavegador(a, new JsonObject { ["tipo"] = "web_candidato", ["candidato"] = c.Candidato, ["sdpMid"] = c.SdpMid, ["linha"] = c.Linha });

    /// <summary>Antes da resposta vai sem <c>cx</c> (o relay entrega à conexão que está ao vivo); depois, à conexão que respondeu.</summary>
    void EnviarAoNavegador(AssistirWeb a, JsonObject corpo, bool semCx = false)
    {
        corpo["sessao"] = a.Sid;
        if (a.Grupo == null) { _ = _room?.SendTo(a.PeerId, corpo); return; }
        corpo[SalaUnida.ChaveDoGrupo] = a.Grupo;
        _ = _room?.SendToConexao(a.PeerId, semCx ? null : a.Cx, corpo);
    }

    /// <summary>Trata a <c>web_*</c> de uma live que eu assisto. Falso: não é minha (segue para quem atende os meus espectadores).</summary>
    bool MensagemDaLiveDoNavegador(string tipo, string from, string sid, JsonObject msg)
    {
        _assistindoWeb.TryGetValue(sid, out var a);
        string? cx = TextoDe(msg, GroupRoom.ChaveDoCx);
        var destino = DespachoDoNavegador.Decidir(tipo, from, cx, a?.Resumo);
        if (destino == DestinoWeb.NaoEMinha) return false;
        if (destino == DestinoWeb.Ignorar || a?.Ponte == null) return true;
        int linha = msg["linha"] is JsonValue l && l.TryGetValue(out int n) ? n : 0;
        var candidato = TextoDe(msg, "candidato") is { Length: > 0 } c ? new CandidatoDoPar(c, TextoDe(msg, "sdpMid"), linha) : null;
        if (destino == DestinoWeb.Guardar) { if (candidato != null && a.DeleNaFila.Count < MaiorFilaDeCandidatos) a.DeleNaFila.Add((cx, candidato)); return true; }
        switch (tipo)
        {
            case "web_resposta":
                if (TextoDe(msg, "sdp") is not { } sdp) return true;
                a.RespostaEm = DateTime.Now;
                a.Cx = cx;
                if (TextoDe(msg, SalaUnida.ChaveDoGrupo) is { } grupo) a.Grupo = grupo;
                try { a.Ponte.Responder(sdp); }
                catch (Exception e)
                {
                    Log.Info($"A resposta do navegador de {a.PeerNick} não serviu ({e.GetType().Name}).");
                    EncerrarAssistirWeb(sid, tellPeer: true, why: $"O navegador de {a.PeerNick} não combinou o vídeo com o app. Peça para ele atualizar o navegador ou usar o Chrome.");
                    return true;
                }
                foreach (var (dele, guardado) in a.DeleNaFila) if (dele == cx) AdicionarDoNavegador(a, guardado);
                a.DeleNaFila.Clear();
                break;
            case "web_candidato":
                if (candidato != null) AdicionarDoNavegador(a, candidato);
                break;
            case "web_recusado":
                string motivo = TextoDe(msg, "motivo") is { Length: > 0 } texto ? texto[..Math.Min(texto.Length, MaiorMotivo)] : $"{a.PeerNick} não pode mostrar a live agora. Tente de novo em instantes.";
                EncerrarAssistirWeb(sid, tellPeer: false, why: motivo);
                break;
            case "web_parar":
                EncerrarAssistirWeb(sid, tellPeer: false, why: DespachoDoNavegador.FraseDoParar(a.PeerNick, msg["live_acabou"]));
                break;
        }
        return true;
    }

    void AdicionarDoNavegador(AssistirWeb a, CandidatoDoPar c)
    {
        try { a.Ponte?.AdicionarCandidato(c); }
        catch (Exception e) { Log.Info($"Um candidato do navegador foi recusado ({e.GetType().Name})."); }
    }

    /// <summary>A sala não entregou uma <c>web_*</c> de uma live que eu assisto: com o vídeo ligado não fecha nada. Falso: não é minha.</summary>
    bool NavegadorNaoEntregue(string sid)
    {
        if (!_assistindoWeb.TryGetValue(sid, out var a)) return false;
        if (a.LigadaEm == null) EncerrarAssistirWeb(sid, tellPeer: false, why: $"{a.PeerNick} saiu da página. Quando a live voltar, clique em Assistir.");
        return true;
    }

    /// <summary>O primeiro quadro-chave chegou: o player de sempre, no palco de sempre.</summary>
    void AbrirPlayerDoNavegador(AssistirWeb a)
    {
        if (!AindaAssisto(a) || a.Ponte is not { } ponte || _linkViewers.ContainsKey(a.Sid)) return;
        a.ImagemChegou = true;
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_NOSTREAM") == "1") return;
        var v = NovoPlayerDeAmigo(a.PeerId, deNavegador: true); // MainForm.Grupo.cs
        v.Exited += () => Ui(() => EncerrarAssistirWeb(a.Sid, tellPeer: true, why: v.Drop?.Notice()));
        v.Restarting += ponte.Reabrir; // o repasse para o player é deste PC: o navegador não precisa saber
        _linkViewers[a.Sid] = v;
        var stage = PalcoParaNovaLive();
        if (!stage.Add(v, () => StreamCaption(a.PeerId), () => AvatarOfMember(a.PeerId), () => _room?.Find(a.PeerId)?.Visual))
        {
            EncerrarAssistirWeb(a.Sid, tellPeer: true, why: $"Já são {PlayerStage.MaxStreams} streams na janela. Feche uma para abrir outra.");
            return;
        }
        v.Start(ponte.Porta, ponte.Senha, RemuxSrt.LatenciaMs, $"{UiBrand.Name} — {a.PeerNick}");
        LigarControlesDoNavegador(stage, v, a, ponte);
        _groupStatus.Text = DefaultStatus();
        AtualizarIconeAtividade();
        AvisarSomDoAmigoNaLive(); // MainForm.AvisoSom.cs
        RefreshMembers();
    }

    void LigarControlesDoNavegador(IPalcoDeLives palco, Viewer v, AssistirWeb a, PonteEntrada ponte)
    {
        string Qualidade() => _room?.Find(a.PeerId)?.Live?.Quality ?? "";
        var memoria = new AppStateMiniStore(_state, !Automated);
        IReadOnlyList<RosterEntry> Quem() => RosterEntry.FromWatchers(_room, a.PeerId, new HashSet<string>(), AvatarOfMember, NomeNaTela);
        var denuncia = new PlayerOverlay.ReportHook(() => AlvoDaDenuncia(a.PeerId, a.PeerNick, a.StreamId), AbrirDenuncia, AvisoDaDenuncia);
        var rede = new PlayerOverlay.QualityFeed(() =>
        {
            var s = ponte.Estatisticas;
            return new LeituraDeRede(ponte.Ligada, s.Bytes, s.Recebidos, s.Perdidos, 0);
        }, a.Sid);
        if (palco is PalcoWeb web)
            web.Ligar(v, new DadosDaLive(() =>
            {
                var membro = _room?.Find(a.PeerId);
                var live = membro?.Live;
                return (membro != null ? NomeNaTela(membro) : NomeNaTela(a.PeerId, a.PeerNick), live?.Game ?? "",
                    live is { SinceUnixMs: > 0 } ? DateTimeOffset.FromUnixTimeMilliseconds(live.SinceUnixMs) : null);
            }, Qualidade, Quem, memoria, denuncia, rede));
        else
            PlayerOverlay.ShowFor(v, Qualidade, Quem, memoria, text => Ui(() => Notify(text)), palco as PlayerStage, denuncia, rede);
    }

    void EncerrarAssistirWeb(string sid, bool tellPeer, string? why)
    {
        if (!_assistindoWeb.TryGetValue(sid, out var a)) return;
        // como no EndLink: o relatório do fim sai ANTES de desmontar, senão não acha mais a live nem o player
        TelemetriaAssistirWeb(a, comecou: false);
        _assistindoWeb.Remove(sid);
        _watchersBySession.Remove(sid);
        if (_linkViewers.Remove(sid, out var v)) v.Stop();
        if (tellPeer && a.OfertaEm != null)
        {
            EnviarAoNavegador(a, new JsonObject { ["tipo"] = "web_parar" });
            // a sala do navegador pode ter caído e voltado com outro cx: com o vídeo ligado, vai também sem ele
            if (a.LigadaEm != null && a.Cx != null) EnviarAoNavegador(a, new JsonObject { ["tipo"] = "web_parar" }, semCx: true);
        }
        a.Ponte?.Dispose();
        if (a.CopiaDeTeste is { } copia) lock (copia) copia.Dispose();
        if (why != null) Notify(why); else _groupStatus.Text = DefaultStatus();
        Log.Info($"Live do navegador de {a.PeerNick} encerrada.");
        UpdateLive();
        RefreshMembers();
    }

    string AmigoWebParaTelemetria(AssistirWeb a) => Telemetria.Pseudonimos.Para(a.PeerId, a.PeerNick) ?? "convidado";

    /// <summary>
    /// O que a <c>TelemetriaLigacao</c> faz por quem assiste pelo app (MainForm.Telemetria.cs): a live de navegador não tem <see cref="PeerLink"/> e não passa
    /// por ela. Sem isto o <c>GravarSincronia</c> somava no <c>ResumoLive.Viewer</c> sem ninguém fechar, e não saíam <c>live</c>, <c>live_fim</c> nem
    /// <c>live_resumo</c>. Só o pseudônimo do amigo sobe.
    /// </summary>
    void TelemetriaAssistirWeb(AssistirWeb a, bool comecou)
    {
        if (_teleSessao == null) return;
        string amigo = AmigoWebParaTelemetria(a);
        if (comecou)
        {
            _teleLiveDaLigacao[a.Sid] = a.StreamId;
            ResumoLive.Viewer.Iniciar(a.Sid);
            EssencialDaLive(a.Sid, "live_comecou", "assiste");
            _gravador?.LiveComecou(a.Sid);
            _teleSessao.Evento("live", LiveDoNavegadorNaTelemetria.Assistindo(a.StreamId, a.Sid, amigo, _salaDeConta));
            return;
        }
        if (!_teleLiveDaLigacao.ContainsKey(a.Sid)) return; // não chegou a conectar: não contou o começo
        EmitirResumoLive(ResumoLive.Viewer, a.Sid);
        EssencialDaLive(a.Sid, "live_acabou", null);
        RelatorioAutomatico("fim-assistir-" + amigo, new JsonObject { ["ligacao"] = a.Sid, ["amigo"] = amigo, ["transmissao"] = a.StreamId });
        _teleLiveDaLigacao.Remove(a.Sid);
        _teleSessao.Evento("live_fim", new JsonObject { ["transmissao"] = a.StreamId, ["ligacao"] = a.Sid });
        _seriePlayer?.Fechar();
        _gravador?.LiveAcabou(a.Sid);
        _tele?.Agora();
    }

    /// <summary>A live de navegador no bloco <c>ligacoes</c> do relatório: o player como nas do app, e os números da ponte no lugar dos do túnel.</summary>
    JsonObject LigacaoWebDoRelatorio(AssistirWeb a)
    {
        var e = a.Ponte?.Estatisticas;
        bool aberto = _linkViewers.TryGetValue(a.Sid, out var v);
        return new JsonObject
        {
            ["amigo"] = a.PeerNick,
            ["ligacao"] = a.Sid,
            ["papel"] = "assisto",
            ["via"] = "navegador",
            ["estado"] = a.Ponte?.Ligada == true ? "Connected" : "Connecting",
            ["tempo_para_conectar_ms"] = a.LigadaEm is { } ligada ? (long)(ligada - a.Criada).TotalMilliseconds : null,
            ["player_aberto"] = aberto && v!.Running,
            ["player"] = PlayerDaLigacaoNoRelatorio(v),
            ["bytes_recebidos"] = e?.Bytes,
            ["ponte"] = e == null ? null : new JsonObject
            {
                ["quadros"] = e.Quadros, ["chaves"] = e.Chaves, ["descartados"] = e.Descartados, ["recebidos"] = e.Recebidos, ["perdidos"] = e.Perdidos,
                ["recuperados"] = e.Recuperados, ["pli"] = e.PedidosDeChave, ["nack"] = e.ReenviosPedidos, ["som"] = e.PacotesDeSom, ["silencios"] = e.Silencios,
                ["kbps"] = e.Kbps, ["banda_kbps"] = e.BandaKbps, ["acerto_som_ms"] = e.CorrecaoDoSomMs, ["reaberturas"] = e.Reaberturas,
            },
        };
    }

    void EncerrarTudoQueAssistoNoNavegador(bool tellPeer)
    {
        foreach (var sid in _assistindoWeb.Keys.ToList()) EncerrarAssistirWeb(sid, tellPeer, why: null);
    }

    /// <summary>De segundo em segundo: os prazos, quem saiu da sala e a live que acabou sem aviso.</summary>
    void ConferirAssistirWeb(DateTime agora)
    {
        foreach (var a in _assistindoWeb.Values.ToList())
        {
            string? fim = null;
            if (a.LigadaEm == null && a.RespostaEm == null && a.OfertaEm is { } ofertada && agora - ofertada > PrazoSemResposta)
                fim = $"{a.PeerNick} não respondeu. Peça para ele conferir se a página continua aberta transmitindo e clique em Assistir de novo.";
            else if (a.LigadaEm == null && a.RespostaEm is { } respondida && agora - respondida > PrazoSemLigar)
                fim = $"Não consegui conectar com o navegador de {a.PeerNick}. A rede de um dos dois pode estar bloqueando: tente de novo ou peça para ele transmitir pelo app.";
            // só antes da primeira imagem: depois dela, imagem parada com a conexão de pé (janela minimizada) não derruba
            else if (a.LigadaEm is { } ligada && !a.ImagemChegou && agora - ligada > PrazoSemImagem)
                // conectado e nenhum pacote de vídeo: a janela minimizada não manda quadro (a mesma leitura da página, web/src/assistir-grade.ts)
                fim = a.Ponte is { Ligada: true, Estatisticas.Recebidos: 0 }
                    ? $"Sem imagem de {a.PeerNick}: a janela mostrada pode estar minimizada. Peça para restaurar a janela e clique em Assistir de novo."
                    : $"Conectei com {a.PeerNick}, mas a imagem não chegou. Peça para ele parar e começar a live de novo.";
            else if (_room is { Connected: true } sala)
            {
                var membro = sala.Find(a.PeerId);
                // o vídeo ligado segue quando a pessoa some da sala (a conexão com a sala cai e volta); a live que acabou ou mudou, não
                if (a.LigadaEm == null && !sala.IsPresent(a.PeerId) && agora - a.Criada > FolgaDaLiveSumida) fim = $"{a.PeerNick} saiu da página. Quando a live voltar, clique em Assistir.";
                else if (membro != null && sala.IsPresent(a.PeerId) && membro.Live?.StreamId != a.StreamId)
                {
                    // live trocada por outra é certeza; live nenhuma com o vídeo ligado pode ser a sala piscando
                    var folga = a.LigadaEm != null && membro.Live == null ? FolgaDaSalaWebPiscando : FolgaDaLiveSumida;
                    if (agora - (a.SemLiveDesde ??= agora) > folga) fim = $"{a.PeerNick} parou de transmitir.";
                }
                else a.SemLiveDesde = null;
            }
            if (fim != null) EncerrarAssistirWeb(a.Sid, tellPeer: true, why: fim);
        }
    }
}

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Streemu.Media;
using Streemu.Net;
using Streemu.Ui.Multistream;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// Quem transmite atende quem assiste pelo navegador (spec 045, B7). O pedido chega como <c>web_oferta</c> e passa pelas MESMAS recusas do <c>quero_assistir</c>
/// (live no ar, live privada, teto de 16 contando os do app); a imagem sai pela <see cref="PonteSaida"/> pendurada no splitter da transmissão, como a prévia.
/// DESLIGADO por padrão: só com <c>STREEMU_WEB=1</c> ou a chave da conta (<see cref="ChaveNavegador"/>); o app também só anuncia <c>proto</c> à sala com ela. Nunca imprime SDP nem candidato (regras 4 e 9).
/// Mora fora do <c>MainForm.Grupo.cs</c> para dar menos conflito; a regra é só dele, e levar o estado para a <see cref="SessaoDeLive"/> é decisão dos dois responsáveis.
/// </summary>
public sealed partial class MainForm
{
    const int MaxEspectadoresWeb = 5;
    const int VersaoDoProtocoloWeb = 1;
    static readonly TimeSpan PrazoParaLigarWeb = TimeSpan.FromSeconds(30);
    const string AbertaEmOutroNavegador = "Você abriu esta live em outro navegador.";
    // o par da sessão substituída só fecha depois: fechando já, a queda chegaria ao navegador antes da recusa e ele reconectaria, derrubando o novo
    static readonly TimeSpan FolgaDaRecusa = TimeSpan.FromSeconds(2);
    static readonly Regex SessaoWebValida = new("^[A-Za-z0-9_-]{1,64}$", RegexOptions.Compiled);
    static readonly ServidorIce[] StunDoNavegador = [new("stun:stun.l.google.com:19302"), new("stun:stun.cloudflare.com:3478")];
    // O /turn dura 12 h (relay/cota-turn.js); guardar 6 h dá folga e evita um pedido por espectador.
    static readonly TimeSpan ValidadeDoTurnGuardado = TimeSpan.FromHours(6);
    ServidorIce? _turnDoNavegador;
    DateTime _turnDoNavegadorEm;
    string? _turnDoNavegadorConta, _turnWebEmBuscaDaConta; // de quem é a credencial: ela gasta a cota do grupo dessa conta
    Task? _turnWebEmBusca;

    /// <summary>A credencial guardada, só se for da conta de agora e ainda nova; trocar de conta ou sair a descarta sem ninguém precisar avisar.</summary>
    ServidorIce? TurnGuardado => _turnDoNavegadorConta == _conta?.ContaId && DateTime.Now - _turnDoNavegadorEm < ValidadeDoTurnGuardado ? _turnDoNavegador : null;

    static bool NavegadorLigado => ChaveNavegador.Ligada;

    /// <summary>Os espectadores do navegador, por sessão. Só a thread da tela mexe.</summary>
    readonly Dictionary<string, SessaoWeb> _web = new();

    void IniciarNavegador()
    {
        GroupRoom.AnunciaNavegador = () => NavegadorLigado;
        _sender.Stopped += () => Ui(() => EncerrarTodosOsWeb("a live parou"));
        // a chave foi desligada (conta trocada, saiu da lista): quem já assistia pelo navegador não fica sem a regra que o liberou
        ChaveNavegador.Mudou += () => Ui(() =>
        {
            ConferirBotoesDoLink(); // sem atendimento ao navegador o link não abriria
            if (NavegadorLigado) { _room?.AnunciarDeNovo(); return; } // a chave chegou depois do `ola` da sala: sem repetir, o navegador não vê o proto até a sala reconectar
            _turnDoNavegador = null; // a credencial é da conta que saiu
            EncerrarTodosOsWeb("a chave do navegador foi desligada");
        });
    }

    /// <summary>
    /// STUN, mais o TURN da conta se já está guardado (o pedido é síncrono e não pode esperar a rede: a oferta e os candidatos do navegador chegam colados). Sem ele a
    /// negociação segue só com STUN e um pedido começa em segundo plano para o próximo espectador. O TURN conta na cota do grupo (spec 024) só quando o ICE o escolhe.
    /// </summary>
    ServidorIce[] ServidoresDoNavegador()
    {
        var turn = TurnGuardado;
        if (turn == null) _ = PrepararTurnDoNavegadorAsync();
        return turn == null ? StunDoNavegador : [.. StunDoNavegador, turn];
    }

    /// <summary>
    /// Busca o TURN no relay (o mesmo <c>/turn</c> do túnel). Chamado ao começar a live, quando falta e antes de assistir a um navegador
    /// (<paramref name="paraAssistir"/>, que não depende da chave de transmitir para navegador). Usuário e senha nunca vão para o log.
    /// </summary>
    Task PrepararTurnDoNavegadorAsync(bool paraAssistir = false)
    {
        if (!(paraAssistir || NavegadorLigado) || LinkRelay is not { } cfg) return Task.CompletedTask;
        if (_turnWebEmBusca is { IsCompleted: false } emBusca && _turnWebEmBuscaDaConta == _conta?.ContaId) return emBusca;
        _turnWebEmBuscaDaConta = _conta?.ContaId;
        return _turnWebEmBusca = BuscarTurnDoNavegadorAsync(cfg);
    }

    async Task BuscarTurnDoNavegadorAsync(RelayConfig.Settings cfg)
    {
        string? conta = _conta?.ContaId; // antes da espera: a conta pode mudar no meio
        try
        {
            var c = await RelayConfig.FetchAsync(cfg);
            _turnDoNavegador = new ServidorIce($"turn:{c.Server.Address}:{c.Server.Port}?transport=udp", c.Username, c.Password);
            _turnDoNavegadorEm = DateTime.Now;
            _turnDoNavegadorConta = conta;
        }
        catch (Exception e) { Log.Info($"O TURN do navegador não veio ({e.GetType().Name}); fica só o STUN até o próximo pedido."); }
    }

    static string? TextoDe(JsonObject msg, string chave) => msg[chave] is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    void OnWebOferta(string from, string nick, JsonObject msg)
    {
        if (!NavegadorLigado || _room == null) return;
        string? sid = TextoDe(msg, "sessao"), cx = TextoDe(msg, GroupRoom.ChaveDoCx), sdp = TextoDe(msg, "sdp");
        if (sid == null || !SessaoWebValida.IsMatch(sid) || cx == null || sdp == null)
        {
            Log.Info($"{nick} mandou um pedido do navegador incompleto; ignorei.");
            return;
        }
        var s = new SessaoWebPedida(from, sid, cx, msg[SalaUnida.ChaveDoGrupo]?.GetValue<string>());
        if (RecusaDoNavegador(from, msg) is { } motivo) { EnviarRecusaWeb(s, motivo); return; }
        AbrirWeb(nick, s, sdp);
    }

    /// <summary>Os dados do pedido que ainda não virou sessão (a recusa também precisa deles para responder).</summary>
    readonly record struct SessaoWebPedida(string PeerId, string Sid, string Cx, string? Grupo);

    /// <summary>O motivo de recusar o pedido (o texto vai para a página), ou nulo se pode assistir. Mesma ordem do <c>AcceptViewerAsync</c>.</summary>
    string? RecusaDoNavegador(string from, JsonObject msg)
    {
        if (!(msg["versao"] is JsonValue v && v.TryGetValue(out int versao) && versao == VersaoDoProtocoloWeb)) return $"Este {UiBrand.Name} não fala com a versão do seu navegador. Atualize o app.";
        if (!(_sender.Running || _fakeLive)) return $"{Nick} já parou de transmitir.";
        if (TextoDe(msg, "sala") != _streamId) return $"Essa transmissão do {Nick} acabou, mas tem outra no ar: clique em Assistir de novo.";
        if (PrivadaRecusa(from, TextoDe(msg, "codigo_convite"))) return $"{Nick} fez essa transmissão só para convidados.";
        int deOutros = _web.Values.Count(x => x.PeerId != from);
        if (deOutros >= MaxEspectadoresWeb) return $"{Nick} já tem o máximo de {MaxEspectadoresWeb} pessoas assistindo pelo navegador. Tente quando alguém sair.";
        if (SenderLinks + _aceitandoViewer.Count + deOutros >= MaxEspectadores) return $"{Nick} já tem o máximo de {MaxEspectadores} pessoas assistindo. Tente quando alguém sair.";
        return null;
    }

    void AbrirWeb(string nick, SessaoWebPedida pedido, string sdp)
    {
        // uma sessão do navegador por conta; a nova vale. Mesma conexão: é a própria página reconectando. Outra: a velha é avisada com recusa, que não faz a página insistir
        foreach (var velha in _web.Values.Where(x => x.PeerId == pedido.PeerId).ToList())
        {
            bool outroNavegador = velha.Cx != pedido.Cx;
            if (outroNavegador) AvisarFimWeb(velha, "web_recusado", AbertaEmOutroNavegador);
            EncerrarWeb(velha.Sid, avisar: false, fecharDepois: outroNavegador ? FolgaDaRecusa : null);
        }
        IParDoNavegador? par = null;
        try
        {
            par = new ParSipSorcery(ServidoresDoNavegador());
            var s = new SessaoWeb(pedido.Sid, pedido.PeerId, pedido.Cx, pedido.Grupo, par);
            string resposta = par.Responder(sdp);
            LigarEventosWeb(s);
            _web[s.Sid] = s;
            EnviarWeb(s, "web_resposta", new JsonObject { ["versao"] = VersaoDoProtocoloWeb, ["sdp"] = resposta });
            Log.Info($"{nick} pediu para assistir pelo navegador; negociando (agora são {_web.Count} pelo navegador).");
        }
        catch (Exception e)
        {
            par?.Dispose();
            // só o tipo do erro: a mensagem da biblioteca pode trazer trecho do SDP (IP) e não vai para log nem para a página
            Log.Info($"{nick} pediu para assistir pelo navegador, mas não deu para preparar a conexão ({e.GetType().Name}).");
            EnviarRecusaWeb(pedido, $"{Nick} não conseguiu preparar a conexão com o navegador. Tente de novo; se continuar, use o app.");
        }
    }

    void LigarEventosWeb(SessaoWeb s)
    {
        // O PediuQuadroChave do par NÃO é ligado ao encoder de propósito: o ffmpeg já força um IDR a cada 2 s (StreamSender, -force_key_frames) e não há pedido sob demanda
        // (criar um reiniciaria a captura para todos). O par já limita o pedido a 1 a cada 2 s, então quem perdeu quadro volta no próximo IDR, em até 2 s (prova da B6: pli sem perda).
        s.Par.CandidatoLocal += c => Ui(() => EnviarWeb(s, "web_candidato", new JsonObject { ["candidato"] = c.Candidato, ["sdpMid"] = c.SdpMid, ["linha"] = c.Linha }));
        s.Par.Ligou += () => Ui(() => AnexarWeb(s));
        s.Par.Encerrou += () => Ui(() => { if (_web.TryGetValue(s.Sid, out var atual) && atual == s) EncerrarWeb(s.Sid, avisar: true); });
    }

    /// <summary>A conexão fechou: pendura a ponte no splitter (entra no próximo quadro-chave). Sem transmissão rodando não há onde pendurar.</summary>
    void AnexarWeb(SessaoWeb s)
    {
        if (!_web.TryGetValue(s.Sid, out var atual) || atual != s) return;
        s.JaLigou = true;
        if (!s.PendurarPonte(() => _sender.AttachPreview(new PonteSaida(s.Par), () => Ui(() => { if (_web.TryGetValue(s.Sid, out var a) && a == s) EncerrarWeb(s.Sid, avisar: true); })))) return;
        if (s.Tap == null) { EncerrarWeb(s.Sid, avisar: true); return; }
        Log.Info($"Espectador do navegador conectado ({_web.Count} pelo navegador).");
    }

    void OnWebCandidato(string from, JsonObject msg)
    {
        if (SessaoWebDe(from, msg) is not { } s || string.IsNullOrEmpty(TextoDe(msg, "candidato"))) return;
        int linha = msg["linha"] is JsonValue l && l.TryGetValue(out int n) ? n : 0;
        try { s.Par.AdicionarCandidato(new CandidatoDoPar(TextoDe(msg, "candidato")!, TextoDe(msg, "sdpMid"), linha)); }
        catch (Exception e) { Log.Info($"Um candidato do navegador foi recusado ({e.GetType().Name})."); }
    }

    /// <summary>Quanto a conta pode sumir da sala antes de o vídeo já ligado ser fechado: a sala do navegador cai e volta (troca de rede, relay reiniciando).</summary>
    static readonly TimeSpan FolgaSemSalaWeb = TimeSpan.FromSeconds(20);

    void OnWebParar(string from, JsonObject msg)
    {
        // com o vídeo ligado, a sala do navegador pode ter reconectado (cx novo): o pedido de parar da mesma conta e sessão vale
        if (TextoDe(msg, "sessao") is { } sid && _web.TryGetValue(sid, out var s) && s.PeerId == from && (s.JaLigou || SessaoWebDe(from, msg) != null))
            EncerrarWeb(sid, avisar: false);
    }

    /// <summary>A sessão do navegador a que a mensagem se refere, só se veio do dono dela (a sala carimba o <c>from</c>, mas o <c>sessao</c> é do remetente).</summary>
    SessaoWeb? SessaoWebDe(string from, JsonObject msg)
    {
        if (TextoDe(msg, "sessao") is not { } sid || !_web.TryGetValue(sid, out var s) || s.PeerId != from) return null;
        string? cx = TextoDe(msg, GroupRoom.ChaveDoCx);
        return cx == null || cx == s.Cx ? s : null;
    }

    void EnviarWeb(SessaoWeb s, string tipo, JsonObject corpo) => EnviarWeb(s, s.Cx, tipo, corpo);

    void EnviarWeb(SessaoWeb s, string? cx, string tipo, JsonObject corpo)
    {
        corpo["tipo"] = tipo;
        corpo["sessao"] = s.Sid;
        if (s.Grupo != null) corpo[SalaUnida.ChaveDoGrupo] = s.Grupo;
        _ = _room?.SendToConexao(s.PeerId, cx, corpo);
    }

    /// <summary>
    /// Diz ao navegador que a sessão acabou (<c>web_parar</c> ou <c>web_recusado</c>). Com o vídeo no ar, a sala dele pode ter caído e voltado com outro <c>cx</c>, e o aviso ao antigo se perde
    /// (a página levava ~20 s para dizer que a live acabou): vai também sem <c>cx</c>, e só a dona da sessão reage.
    /// </summary>
    void AvisarFimWeb(SessaoWeb s, string tipo, string? motivo = null)
    {
        JsonObject Corpo() => motivo == null ? new JsonObject() : new JsonObject { ["motivo"] = motivo };
        EnviarWeb(s, tipo, Corpo());
        if (s.JaLigou) EnviarWeb(s, null, tipo, Corpo());
    }

    void EnviarRecusaWeb(SessaoWebPedida p, string motivo)
    {
        var corpo = new JsonObject { ["tipo"] = "web_recusado", ["sessao"] = p.Sid, ["motivo"] = motivo };
        if (p.Grupo != null) corpo[SalaUnida.ChaveDoGrupo] = p.Grupo;
        _ = _room?.SendToConexao(p.PeerId, p.Cx, corpo);
    }

    /// <summary>Fecha a sessão e solta a vaga: a ponte sai do splitter e o par fecha. <paramref name="avisar"/>: manda <c>web_parar</c> ao navegador.</summary>
    void EncerrarWeb(string sid, bool avisar, TimeSpan? fecharDepois = null)
    {
        if (!_web.Remove(sid, out var s)) return;
        if (avisar) AvisarFimWeb(s, "web_parar");
        try { s.Tap?.Dispose(); } catch (Exception e) { Log.Info($"A ponte do navegador não soltou direito ({e.GetType().Name})."); }
        if (fecharDepois is { } folga) _ = Task.Delay(folga).ContinueWith(_ => s.Par.Dispose());
        else s.Par.Dispose();
        Log.Info($"Espectador do navegador saiu ({_web.Count} pelo navegador).");
    }

    void EncerrarTodosOsWeb(string motivo)
    {
        if (_web.Count == 0) return;
        Log.Info($"Fechando os {_web.Count} espectadores do navegador: {motivo}.");
        foreach (var sid in _web.Keys.ToList()) EncerrarWeb(sid, avisar: true);
    }

    /// <summary>A sala não entregou uma mensagem <c>web_*</c>: o navegador daquela sessão saiu (o <c>cx</c> mudou ou fechou a aba), então a vaga volta.</summary>
    void OnWebNaoEntregue(JsonObject? msg)
    {
        // com o vídeo no ar, uma mensagem perdida na sala não fecha nada: quem saiu de vez é visto pelo ConferirWeb
        if (TextoDe(msg ?? new JsonObject(), "sessao") is { } sid && _web.TryGetValue(sid, out var s) && !s.JaLigou) EncerrarWeb(sid, avisar: false);
    }

    /// <summary>De segundo em segundo: quem saiu da sala perde a vaga, e quem não ligou em 30 s desiste (o ICE falho às vezes não avisa).</summary>
    void ConferirWeb(DateTime agora)
    {
        foreach (var s in _web.Values.ToList())
        {
            if (_room?.IsPresent(s.PeerId) == true) s.AusenteDesde = null;
            else if (!s.JaLigou || agora - (s.AusenteDesde ??= agora) > FolgaSemSalaWeb) { EncerrarWeb(s.Sid, avisar: false); continue; }
            if (!s.JaLigou && agora - s.Aberta > PrazoParaLigarWeb) EncerrarWeb(s.Sid, avisar: true);
        }
    }
}

using System.Text.Json.Nodes;
using Streemu.Media;
using Streemu.Net;
using Streemu.Ui;
using Streemu.Ui.Avatars;
using Streemu.Ui.ReacoesNaTela;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// As reações na live (spec 041): texto e emoji entre quem assiste e quem transmite, pelo túnel de cada ligação. Aqui os dois papéis se juntam ao app: o host recebe, mostra sobre o jogo e repassa;
/// quem assiste manda e vê sobre o vídeo daquela live (<see cref="PalcoWeb"/>). Só na interface web. O texto nunca vai a log nem a disco.
/// </summary>
public sealed partial class MainForm
{
    const string ModuloReacoes = "reacoes";
    static readonly bool ReacoesNestePc = Environment.GetEnvironmentVariable("STREEMU_REACOES") != "0";

    /// <summary>O que este PC sabe de uma live que assisto: se o host aceita reações e quanto ainda posso mandar.</summary>
    sealed class LiveComReacoes
    {
        public bool Pode, Respondeu;
        public BaldeDeReacoes Balde = BaldeDeReacoes.DeQuemManda();
    }

    readonly Dictionary<string, LiveComReacoes> _reacoesPorLigacao = new(StringComparer.Ordinal);
    readonly HostDeReacoes _reacoesDoHost = new();
    readonly ConversaDeReacoes _conversaDaLive = new();
    BaldeDeReacoes _baldeDoHost = BaldeDeReacoes.DeQuemManda();
    JanelaDeReacoes? _reacoesNoJogo;
    System.Windows.Forms.Timer? _exemploDeReacoes;
    bool _mostrandoExemplo;
    /// <summary>O último "pode" que os espectadores receberam; nulo = ninguém perguntou ainda.</summary>
    bool? _podeAnunciado;
    /// <summary>A live em que o botão Reagir aparece com a aura de novidade: só a primeira que a pessoa assiste, até ela abrir o campo ou a live acabar.</summary>
    string? _ligacaoDaNovidade;
    long _novidadeDesde;
    /// <summary>Live aberta e fechada antes disto não conta como a primeira: a pessoa mal viu a barra.</summary>
    const int NovidadeVistaMs = 10_000;

    bool ReacoesDisponiveis => ReacoesNestePc && InterfaceSoWeb;
    bool AceitoReacoes => ReacoesDisponiveis && !_state.ReacoesDesligadas;
    bool TransmitindoAgora => _sender.Running || _fakeLive;

    /// <summary>
    /// Os emotes da Mumu se mexem (spec 060), menos para quem pediu menos animação, no app ou no Windows. O modo leve automático não conta: ele liga durante a própria live, e congelaria os emotes
    /// justamente quando aparecem.
    /// </summary>
    bool AnimarEmotes => !LeveDaCascaWeb && UiMotion.Enabled;

    // ------------------------------------------------------------------ a ligação

    /// <summary>Do <see cref="AddLink"/>: na thread de rede só o tipo e o limite; o resto na da tela.</summary>
    void OuvirReacoes(PeerLink link)
    {
        if (!ReacoesNestePc) return;
        var porta = new PortaDeReacoes(link.IAmSender);
        link.Tunnel.Control += msg =>
        {
            if (porta.Deixar(msg, Environment.TickCount64) is { } tipo) Ui(() => { if (_links.ContainsKey(link.SessionId)) AoChegarReacao(link, tipo, msg); });
        };
    }

    /// <summary>A ligação conectou (ou voltou): quem assiste se apresenta. Sem resposta, o host tem app antigo, usa a interface antiga ou desligou o recurso, e o botão não aparece.</summary>
    void ApresentarReacoes(PeerLink link)
    {
        if (link.IAmSender || !ReacoesDisponiveis) return;
        // numa reconexão vale o que se sabia até o host responder: o botão não pisca, e quem está escrevendo não perde o campo
        var live = new LiveComReacoes();
        if (_reacoesPorLigacao.TryGetValue(link.SessionId, out var antesDaQueda)) (live.Pode, live.Balde) = (antesDaQueda.Pode, antesDaQueda.Balde);
        _reacoesPorLigacao[link.SessionId] = live;
        link.Tunnel.SendControl(Reacoes.MontarOla());
        _ = Repetir();

        async Task Repetir()
        {
            int antes = 0;
            foreach (int ms in Reacoes.EsperasDoOlaMs)
            {
                await Task.Delay(ms - antes); // volta à thread da tela
                antes = ms;
                if (!Esperando()) return;
                link.Tunnel.SendControl(Reacoes.MontarOla());
            }
            await Task.Delay(3000);
            if (!Esperando() || !live.Pode) return;
            live.Pode = false; // voltou sem reações (app antigo, interface antiga)
            AvisarModulo(PalcoDaPonte.Modulo);
        }

        bool Esperando() => !IsDisposed && !live.Respondeu && _reacoesPorLigacao.TryGetValue(link.SessionId, out var atual) && atual == live;
    }

    /// <summary>
    /// Do tique de 1 s: aceitar depende também da interface web, que pode cair (ou voltar) no meio da live. Sem o aviso, quem assiste seguiria mandando para ninguém.
    /// </summary>
    void ConferirReacoesAnunciadas()
    {
        if (_podeAnunciado is { } antes && antes != AceitoReacoes) AnunciarReacoes();
        if (_ligacaoDaNovidade != null && Environment.TickCount64 - _novidadeDesde >= NovidadeVistaMs) GuardarNovidadeVista();
    }

    void GuardarNovidadeVista()
    {
        if (_state.ReacoesApresentadas) return;
        _state.ReacoesApresentadas = true;
        if (!Automated) _state.Save();
    }

    /// <summary>A pessoa abriu o campo de reagir: já sabe que ele existe.</summary>
    void AbriuOCampoDeReagir()
    {
        GuardarNovidadeVista();
        if (_ligacaoDaNovidade == null) return;
        _ligacaoDaNovidade = null;
        AvisarModulo(PalcoDaPonte.Modulo);
    }

    void AnunciarReacoes()
    {
        bool pode = AceitoReacoes;
        _podeAnunciado = pode;
        foreach (string sessao in _reacoesDoHost.Capazes)
            if (_links.TryGetValue(sessao, out var l)) l.Tunnel.SendControl(Reacoes.MontarEstado(pode));
    }

    /// <summary>Do <see cref="EndLink"/>.</summary>
    void EsquecerReacoes(string sessao)
    {
        _reacoesPorLigacao.Remove(sessao);
        if (_ligacaoDaNovidade == sessao) _ligacaoDaNovidade = null;
        if (_reacoesDoHost.Saiu(sessao)) AvisarModulo(ModuloReacoes);
    }

    void AoChegarReacao(PeerLink link, string tipo, JsonObject msg)
    {
        switch (tipo)
        {
            case Reacoes.Ola: // sou o host
                _reacoesDoHost.Chegou(link.SessionId);
                _podeAnunciado ??= AceitoReacoes;
                if (!ReacoesDisponiveis) return; // sem resposta não há botão; se a interface web voltar, o anúncio chega a quem perguntou
                link.Tunnel.SendControl(Reacoes.MontarEstado(AceitoReacoes));
                AvisarModulo(ModuloReacoes);
                break;
            case Reacoes.Reacao:
                if (AceitoReacoes) AoReagirem(link, Reacoes.LerReacao(msg), Reacoes.LerEmotes(msg));
                break;
            case Reacoes.Estado when _reacoesPorLigacao.TryGetValue(link.SessionId, out var live) && Reacoes.LerEstado(msg) is { } pode:
                live.Respondeu = true;
                if (live.Pode == pode) return;
                live.Pode = pode;
                if (pode && !_state.ReacoesApresentadas && _ligacaoDaNovidade == null) (_ligacaoDaNovidade, _novidadeDesde) = (link.SessionId, Environment.TickCount64);
                AvisarModulo(PalcoDaPonte.Modulo);
                break;
            case Reacoes.ReacaoDe when Reacoes.LerReacaoDe(msg) is { } r && _reacoesPorLigacao.ContainsKey(link.SessionId):
                // o nome veio do host; quando conheço a pessoa vale o que eu uso para ela (o apelido local)
                MostrarSobreOVideo(link, Mensagem(r.De, r.Nome, r.Texto, IdsNaLive(link, r.Texto, Reacoes.LerEmotes(msg))));
                break;
        }
    }

    MensagemDeReacao Mensagem(string de, string nome, string texto, IReadOnlyDictionary<string, string>? ids = null)
    {
        // com "Mostrar na minha tela" desligado nada desenha a mensagem: sem pedir aqui, a conversa ficaria no código a live toda
        Emotes.QuererDoTexto(texto, ids);
        bool eu = de == _room?.MyId;
        return new(de, eu ? "Você" : Reacoes.LimparNome(_room?.Find(de) is { } m ? NomeNaTela(m) : NomeNaTela(de, nome)) is { Length: > 0 } limpo ? limpo : "?", texto, eu, ids);
    }

    Color CorDe(string id, bool claro) => CartaoDeReacao.CorDaPessoa(id, id == _room?.MyId ? null : _room?.Find(id)?.Visual?.Cor, claro);

    // ------------------------------------------------------------------ quem assiste

    GanchoDeReacoes ReacoesDaLive(PeerLink link) => new(
        () => ReacoesDisponiveis && _reacoesPorLigacao.TryGetValue(link.SessionId, out var l) && l.Pode && link.Connected,
        texto => ReagirNaLive(link, texto),
        () => _ligacaoDaNovidade == link.SessionId,
        AbriuOCampoDeReagir,
        () => EmotesDaLive(link));

    /// <summary>Manda para o host desta live; a recusa sai como a frase que a página mostra.</summary>
    void ReagirNaLive(PeerLink link, string texto)
    {
        if (!_links.ContainsKey(link.SessionId) || !_reacoesPorLigacao.TryGetValue(link.SessionId, out var live) || !live.Pode || !link.Connected)
            throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "Esta live não está aceitando reações agora.");
        var emotes = EmotesDaLive(link); // só os grupos em comum com quem transmite (MainForm.EmotesDoGrupo.cs)
        texto = Reacoes.Limpar(texto, emotes: emotes);
        if (texto.Length == 0) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "Escreva algo antes de enviar.");
        // queda de rede: o túnel só se dá por perdido em 8 s, e o que sai antes disso some depois de a página ter limpado o campo (teste entre PCs de 2026-12-27)
        if (link.Tunnel.SemOuvirHa(2500)) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "A conexão caiu. Tente de novo.");
        if (!live.Balde.Tirar(Environment.TickCount64)) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "Espere um instante para mandar outra.");
        var ids = Reacoes.EmotesDoTexto(texto, emotes); // só os de grupo; os globais valem pelo nome
        link.Tunnel.SendControl(Reacoes.MontarReacao(texto, ids));
        MostrarSobreOVideo(link, Mensagem(_room?.MyId ?? "eu", Nick, texto, IdsNaLive(link, texto, ids)) with { Nome = "Você", Eu = true }); // na hora, sem esperar a volta: o host não devolve a minha
    }

    void MostrarSobreOVideo(PeerLink link, MensagemDeReacao m)
    {
        if (_linkViewers.TryGetValue(link.SessionId, out var v)) PalcoDaCasca?.Reagiram(v, m, CorDe(m.De, claro: false), AvatarOfMember(m.De));
    }

    /// <summary>O olho da barra: vale para todos os vídeos e fica guardado.</summary>
    void MostrarReacoesDosOutros(bool ligado)
    {
        if (_state.ReacoesDosOutrosEscondidas == !ligado) return;
        _state.ReacoesDosOutrosEscondidas = !ligado;
        if (!Automated) _state.Save();
        PalcoDaCasca?.MudouOMostrar();
        AvisarModulo(PalcoDaPonte.Modulo);
        NotificarConfigWeb();
    }

    // ------------------------------------------------------------------ host

    void AoReagirem(PeerLink link, string texto, IReadOnlyDictionary<string, string>? ids)
    {
        if (!TransmitindoAgora || !_reacoesDoHost.Aceitar(link.PeerId, texto, Environment.TickCount64)) return;
        Repassar(link.PeerId, link.PeerNick, texto, ids, menos: link.SessionId); // o host repassa os ids mesmo sem conhecer os emotes
        var m = Mensagem(link.PeerId, link.PeerNick, texto, ids);
        _conversaDaLive.Acrescentar(m, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        MostrarSobreOJogo(m);
        AvisarModulo(ModuloReacoes);
    }

    void Repassar(string de, string nome, string texto, IReadOnlyDictionary<string, string>? ids, string? menos)
    {
        nome = Reacoes.LimparNome(nome);
        foreach (string sessao in _reacoesDoHost.Destinos(menos))
            if (_links.TryGetValue(sessao, out var l) && l.Connected) l.Tunnel.SendControl(Reacoes.MontarReacaoDe(de, nome, texto, ids));
    }

    /// <summary>O host escreve para todos (o campo de "Sua transmissão").</summary>
    void EnviarReacaoDoHost(string texto)
    {
        if (!TransmitindoAgora || !AceitoReacoes || _room == null) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "As reações estão desligadas nesta live.");
        var emotes = Emotes.Conjunto;
        texto = Reacoes.Limpar(texto, emotes: emotes);
        if (texto.Length == 0) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "Escreva algo antes de enviar.");
        if (!_baldeDoHost.Tirar(Environment.TickCount64)) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "Espere um instante para mandar outra.");
        var ids = Reacoes.EmotesDoTexto(texto, emotes);
        Repassar(_room.MyId, Nick, texto, ids, menos: null);
        _conversaDaLive.Acrescentar(Mensagem(_room.MyId, Nick, texto, ids), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        AvisarModulo(ModuloReacoes);
    }

    void PermitirReacoes(bool ligado)
    {
        if (_state.ReacoesDesligadas == !ligado) return;
        _state.ReacoesDesligadas = !ligado;
        if (!Automated) _state.Save();
        AnunciarReacoes();
        if (!ligado) _reacoesNoJogo?.Limpar();
        AvisarModulo(ModuloReacoes);
        NotificarConfigWeb();
    }

    void MostrarReacoesNaMinhaTela(bool ligado)
    {
        if (_state.ReacoesForaDaMinhaTela == !ligado) return;
        _state.ReacoesForaDaMinhaTela = !ligado;
        if (!Automated) _state.Save();
        if (!ligado) _reacoesNoJogo?.Limpar();
        AvisarModulo(ModuloReacoes);
        NotificarConfigWeb();
    }

    /// <summary>Da <see cref="OnLiveChanged"/>: conversa, silenciados e contas são de uma live só.</summary>
    void ReacoesMudouALive(bool acabou)
    {
        if (acabou && _reacoesDoHost.Aceitas + _reacoesDoHost.Recusadas > 0)
            Log.Info($"[reações] na live: {_reacoesDoHost.Aceitas} mensagem(ns) recebida(s), {_reacoesDoHost.Recusadas} descartada(s) por limite ou silêncio.");
        _reacoesDoHost.Zerar();
        _conversaDaLive.Limpar();
        _baldeDoHost = BaldeDeReacoes.DeQuemManda();
        if (acabou) SoltarReacoesDoJogo();
        AvisarModulo(ModuloReacoes);
    }

    void SoltarReacoesDoJogo()
    {
        if (_mostrandoExemplo) return; // o exemplo das Configurações acaba sozinho
        _reacoesNoJogo?.Dispose();
        _reacoesNoJogo = null;
    }

    // ------------------------------------------------------------------ por cima do jogo

    const int CartoesNoJogo = 5;
    /// <summary>Em teste automático nada aparece na tela de quem usa o PC, como o selo (STREEMU_TEST_SELO).</summary>
    bool SemJanelaNoTeste => Automated && Environment.GetEnvironmentVariable("STREEMU_TEST_SELO") is not ("1" or "visivel");

    JanelaDeReacoes JanelaNoJogo()
    {
        if (_reacoesNoJogo is { IsDisposed: false } j) return j;
        j = _reacoesNoJogo = new JanelaDeReacoes(sobreOJogo: true, CartoesNoJogo);
        j.MudouOMotivo += () => AvisarModulo(ModuloReacoes);
        // o aviso é do app: sem o id de ninguém, e a pessoa abre "Sua transmissão" para ler
        j.VoltouDaTelaCheia += n => j.Acrescentar(new("", UiBrand.Name, n == 1 ? "1 mensagem chegou com o jogo em tela cheia." : $"{n} mensagens chegaram com o jogo em tela cheia."), Color.White, null);
        return j;
    }

    void MostrarSobreOJogo(MensagemDeReacao m)
    {
        if (_state.ReacoesForaDaMinhaTela || SemJanelaNoTeste) return;
        var j = JanelaNoJogo();
        PosicionarNoJogo(j);
        j.Acrescentar(m, CorDe(m.De, claro: false), AvatarOfMember(m.De));
    }

    /// <summary>O lugar no monitor da live, no tamanho dele: a mesma mensagem ocupa a mesma parte da tela em 1080p e em 4K.</summary>
    void PosicionarNoJogo(JanelaDeReacoes j)
    {
        var monitor = _sender.Current is { } c ? MonitorBounds(c.Source) : Screen.PrimaryScreen?.Bounds ?? Rectangle.Empty;
        if (monitor.Width < 320 || monitor.Height < 240) return; // monitor desligado no meio da live: fica onde estava
        double tamanho = _state.ReacoesTamanho switch { 0 => 0.85, 2 => 1.3, _ => 1 };
        double escala = Math.Clamp(monitor.Height / 1080.0, 0.7, 2.5) * tamanho;
        int margem = (int)Math.Round(20 * escala), topo = (int)Math.Round(60 * escala); // em cima, abaixo do selo AO VIVO e do contador de FPS dos jogos
        var area = Rectangle.FromLTRB(monitor.Left + margem, monitor.Top + topo, monitor.Right - margem, monitor.Bottom - topo);
        j.Posicionar(area, (LugarDasReacoes)Math.Clamp(_state.ReacoesLugar, 0, 5), escala, (int)Math.Round(340 * escala), (int)(monitor.Height * 0.45), CartoesNoJogo);
    }

    void MudouAAparenciaDasReacoes()
    {
        if (!Automated) _state.Save();
        if (_reacoesNoJogo is { IsDisposed: false } j) PosicionarNoJogo(j);
        MostrarExemploDeReacoes(3);
    }

    /// <summary>"Ver como fica": mensagens de mentira no lugar escolhido, por alguns segundos.</summary>
    void MostrarExemploDeReacoes(int segundos = 5)
    {
        if (SemJanelaNoTeste) return;
        var j = JanelaNoJogo();
        PosicionarNoJogo(j);
        j.ConferirMotivo();
        if (j.Motivo is { } motivo)
        {
            // as de mentira não entram na conta das que o jogo escondeu
            Notify(motivo);
            if (!TransmitindoAgora) SoltarReacoesDoJogo();
            return;
        }
        if (!_mostrandoExemplo)
            foreach (var (de, nome, texto) in new[] { ("exemplo-1", "Bia", "🔥"), ("exemplo-2", "Caio", "Boa, essa foi no susto!") })
                j.Acrescentar(new(de, nome, texto), CorDe(de, claro: false), null);
        _mostrandoExemplo = true;
        _exemploDeReacoes?.Dispose();
        var relogio = _exemploDeReacoes = new System.Windows.Forms.Timer { Interval = segundos * 1000 };
        relogio.Tick += (_, _) =>
        {
            relogio.Dispose();
            _mostrandoExemplo = false;
            if (!TransmitindoAgora) SoltarReacoesDoJogo();
        };
        relogio.Start();
    }

    // ------------------------------------------------------------------ o módulo da página

    ModuloDaPonte ModuloDasReacoes()
    {
        FormClosed += (_, _) => { _exemploDeReacoes?.Dispose(); _reacoesNoJogo?.Dispose(); };
        return new ModuloDaPonte(ModuloReacoes, EstadoDasReacoes)
            .Acao("enviar", d => { EnviarReacaoDoHost(d.Texto("texto", 1000)); return new JsonObject(); })
            .Acao("permitir", d => { PermitirReacoes(d.Booleano("ligado")); return new JsonObject(); })
            .Acao("mostrar", d => { MostrarReacoesNaMinhaTela(d.Booleano("ligado")); return new JsonObject(); })
            .Acao("silenciar", d =>
            {
                if (_conversaDaLive.Achar(d.Inteiro("n", 1, int.MaxValue)) is not { Mensagem.Eu: false } linha) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "Essa mensagem já saiu da conversa.");
                _reacoesDoHost.Silenciar(linha.Mensagem.De);
                AvisarModulo(ModuloReacoes);
                return new JsonObject();
            })
            .Acao("dessilenciar", d => { _reacoesDoHost.Dessilenciar(d.Texto("id", Reacoes.MaximoDeId)); AvisarModulo(ModuloReacoes); return new JsonObject(); });
    }

    JsonObject EstadoDasReacoes()
    {
        bool claro = Theme.IsLight;
        static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        return new JsonObject
        {
            ["aoVivo"] = ReacoesDisponiveis && TransmitindoAgora,
            ["permitidas"] = !_state.ReacoesDesligadas,
            ["naMinhaTela"] = !_state.ReacoesForaDaMinhaTela,
            ["foraDaTela"] = _state.ReacoesForaDaMinhaTela ? null : _reacoesNoJogo?.Motivo,
            ["podem"] = _reacoesDoHost.Capazes.Count,
            ["animarEmotes"] = AnimarEmotes,
            ["mensagens"] = new JsonArray(_conversaDaLive.Linhas.Select(l => (JsonNode)new JsonObject
            {
                ["emotes"] = l.Mensagem.Ids is { } ids ? new JsonObject(ids.Select(e => KeyValuePair.Create(e.Key, (JsonNode?)JsonValue.Create(e.Value)))) : null,
                ["n"] = l.N, ["nome"] = l.Mensagem.Nome, ["cor"] = l.Mensagem.Eu ? null : Hex(CorDe(l.Mensagem.De, claro)), ["texto"] = l.Mensagem.Texto,
                ["quando"] = l.QuandoUnixMs, ["eu"] = l.Mensagem.Eu, ["vezes"] = l.Vezes, ["silenciado"] = _reacoesDoHost.EstaSilenciado(l.Mensagem.De),
            }).ToArray()),
            ["silenciados"] = new JsonArray(_reacoesDoHost.Silenciados.Select(id => (JsonNode)new JsonObject { ["id"] = id, ["nome"] = Mensagem(id, NomeNaConversa(id), "").Nome }).ToArray()),
        };
    }

    string NomeNaConversa(string id) => _conversaDaLive.Linhas.LastOrDefault(l => l.Mensagem.De == id)?.Mensagem.Nome ?? _links.Values.FirstOrDefault(l => l.PeerId == id)?.PeerNick ?? "?";
}

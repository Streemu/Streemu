using System.Text.Json.Nodes;
using Streemu.Net;
using Streemu.Util;

namespace Streemu.Filme;

/// <summary>
/// Filme pela transmissão (spec 011), lado do anfitrião: ele manda o arquivo dele como vídeo ao vivo e quem não tem o arquivo assiste sem baixar. Aqui ficam o envio
/// (<see cref="EnvioStream"/>), quem o recebe e as mensagens que chegam por ligações em que este PC é o anfitrião; o lado de quem assiste está em
/// <see cref="AssistirTransmissao"/> e os testes automáticos continuam no <c>MainForm.FilmeStream.cs</c>, que também faz a ligação das duas classes com a janela.
/// Mensagens pela ligação do filme (type): filme_stream_quero (quem assiste pede), filme_stream_info (resposta), filme_stream_epoca (tocar, pausar e pular),
/// filme_stream_cmd (pedido de quem assiste: tocar, pausar, ir) e filme_stream_aviso. Quem manda no tempo é a Sessao do anfitrião; o EnvioStream só a segue.
/// O que é da janela chega pelas <see cref="Ligacoes"/>, lidas na hora (a janela troca a tela do filme e o anúncio). Tudo roda na thread da janela, menos o
/// <see cref="Sessao.FluxoIds"/>, que a Sessao chama da thread dela (como já era no MainForm).
/// </summary>
internal sealed class TransmissaoDoFilme(TransmissaoDoFilme.Ligacoes ligar)
{
    /// <summary>
    /// O que a transmissão precisa da janela. <paramref name="Tela"/> é a tela do filme aberta (o <c>_filmeForm</c>), <paramref name="Links"/> as ligações do filme por id
    /// (o dicionário da janela, nunca trocado), <paramref name="Anuncio"/> o anúncio do meu filme na sala (o <c>_filmeMeu</c>), <paramref name="CortarDownloads"/> encerra quem baixa
    /// o arquivo (o <c>_filmeEnvios</c>) e <paramref name="Encerrado"/> é o <c>IsDisposed</c> da janela.
    /// </summary>
    public sealed record Ligacoes(
        Func<FilmeTela?> Tela,
        IReadOnlyDictionary<string, PeerLink> Links,
        Func<JsonObject?> Anuncio,
        Action<JsonObject?> AnunciarSala,
        Action CortarDownloads,
        Action<string> Notify,
        Func<string> Nick,
        Action<Action> Ui,
        Func<bool> Encerrado);

    /// <summary>Upload que o "Automático" supõe até o T6 medir o de verdade (Mbps).</summary>
    const double UploadSupostoMbps = 30;

    readonly Ligacoes _ligar = ligar;
    EnvioStream? _filmeStream;
    readonly HashSet<string> _streamSids = new();
    System.Windows.Forms.Timer? _streamSegue;
    bool _streamLigando;
    int _streamGeracao;
    bool? _streamTodosAntes;
    /// <summary>Quem assistiu pela transmissão neste filme, id da conta → nome (para os "amigos" do filme_fim do anfitrião; quem assiste assim não entra na Sessao).</summary>
    readonly Dictionary<string, string> _streamVistos = new();
    long _streamBytesAntes;

    // os mesmos nomes do MainForm, lidos na hora: o corpo dos métodos veio de lá sem mudar
    FilmeTela? _filmeForm => _ligar.Tela();
    string Nick => _ligar.Nick();

    /// <summary>O envio está ligado (o anúncio do filme na sala leva "stream").</summary>
    public bool Transmitindo => _filmeStream != null;
    /// <summary>O envio ligado agora (nulo = desligado).</summary>
    public EnvioStream? EnvioAtual => _filmeStream;
    /// <summary>O arquivo está sendo lido para ligar o envio.</summary>
    public bool Ligando => _streamLigando;
    /// <summary>Quantas ligações recebem o envio.</summary>
    public int Espectadores => _streamSids.Count;

    /// <summary>
    /// O filme_fim do anfitrião (MainForm.Filme.cs) ganha quem assistiu pela transmissão e como o envio andou. Os "amigos" da Sessao só têm quem tem o arquivo:
    /// em 11/11 o filme_fim saiu com amigos vazio e não dava para saber quem estava assistindo.
    /// </summary>
    public void ComplementarFimFilme(JsonObject campos)
    {
        if (_streamVistos.Count == 0 && _filmeStream == null) return;
        string pelaTransmissao = string.Join(",", _streamVistos.Values.Select(n => $"{n}=transmissão"));
        string antes = campos["amigos"]?.GetValue<string>() ?? "";
        if (pelaTransmissao.Length > 0) campos["amigos"] = antes.Length == 0 ? pelaTransmissao : antes + "," + pelaTransmissao;
        if (_filmeStream is { } e)
        {
            campos["stream_perfil"] = e.Perfil.ToString();
            campos["stream_epocas"] = e.Epoca;
            campos["stream_mb"] = Math.Round(e.BytesEnviados / 1e6, 1);
            campos["stream_velocidade_min"] = double.IsNaN(e.VelocidadeMin) ? null : Math.Round(e.VelocidadeMin, 2);
        }
        _streamVistos.Clear();
    }

    /// <summary>Os campos do filme fluxo no filme.csv (MainForm.Filme.cs) do lado do anfitrião: época, adiantado, velocidade, espectadores e Mbps do envio.</summary>
    public (string Epoca, string CacheS, string ParadoCache, string Velocidade, string Espectadores, string Mbps) SerieDoEnvio()
    {
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        if (_filmeStream is not { } e) { _streamBytesAntes = 0; return ("", "", "", "", "", ""); }
        long b = e.BytesEnviados, delta = Math.Max(0, b - _streamBytesAntes);
        _streamBytesAntes = b;
        double v = e.Velocidade, adiantado = e.Adiantado;
        // no anfitrião, stream_cache_s é quanto o envio já mandou à frente da posição do filme (o buffer que quem assiste deveria ter)
        return (e.Epoca.ToString(ci), double.IsNaN(adiantado) ? "" : adiantado.ToString("0.##", ci), "", double.IsNaN(v) ? "" : v.ToString("0.##", ci), _streamSids.Count.ToString(ci), (delta * 8 / 1e6).ToString("0.##", ci));
    }

    /// <summary>O anfitrião liga ou desliga "Transmitir para quem não tem o arquivo": lê o arquivo, escolhe o perfil e passa a seguir a Sessao.</summary>
    public async Task LigarStreamFilmeAsync(bool ligar)
    {
        if (!ligar) { DesligarStreamFilme(); return; }
        // já ligando (o filme abre com a transmissão ligada): espera terminar, para quem chamou ver o envio pronto
        if (_streamLigando)
        {
            int esperando = _streamGeracao;
            while (_streamLigando && esperando == _streamGeracao && !_ligar.Encerrado()) await Task.Delay(50);
            return;
        }
        if (_filmeStream != null) return;
        if (_filmeForm is not { ArquivoAnfitriao: string arquivo }) { _ligar.Notify("Abra um filme primeiro para transmiti-lo."); _filmeForm?.StreamRecusado(); return; }
        _streamLigando = true;
        int geracao = ++_streamGeracao;
        try
        {
            if (!Media.Tools.Available(out var falta)) throw new InvalidOperationException(falta);
            var info = await Task.Run(() => Fonte.Analisar(Media.Tools.Ffmpeg, arquivo));
            // o anfitrião fechou (ou trocou) o filme enquanto o arquivo era lido: não liga um envio para um arquivo que não está mais aberto
            if (geracao != _streamGeracao || _ligar.Encerrado()) return;
            if (_filmeForm?.ArquivoAnfitriao != arquivo) { _filmeForm?.StreamRecusado(); return; }
            var perfil = Fonte.Escolher(info, Math.Max(1, _streamSids.Count + 1), UploadSupostoMbps, nucleos: Environment.ProcessorCount);
            _streamPerfilForcado = Enum.TryParse(Environment.GetEnvironmentVariable("STREEMU_TEST_FILME_PERFIL"), true, out PerfilStream forcado);
            if (_streamPerfilForcado) perfil = forcado; // só em teste
            Log.Info($"[filme] transmitindo o filme sem download: {info.Resumo}; perfil {perfil} ({Environment.ProcessorCount} threads, placa {(perfil == PerfilStream.Copia ? "sem uso (cópia direta)" : ConversaoPlaca.Ligada ? "convertendo (Vulkan + AMF)" : Fonte.Placa ? "decodificando" : "desligada")}).");
            var e = _filmeStream = new EnvioStream(info, perfil) { UploadMbps = UploadSupostoMbps };
            e.Mudou += (epoca, pos, tocando) => _ligar.Ui(() => AvisarEspectadores(new JsonObject { ["type"] = "filme_stream_epoca", ["epoca"] = epoca, ["pos"] = pos, ["tocando"] = tocando }));
            e.Lento += v => _ligar.Ui(() => EnvioLento(e, v));
            await SeguirFaixaAudioAsync(e); // antes da primeira época: o fluxo já sai com a faixa que o anfitrião ouve
            if (!ReferenceEquals(_filmeStream, e)) return; // fechou o filme ou desligou enquanto lia
            _streamSegue = new System.Windows.Forms.Timer { Interval = 400 };
            _streamSegue.Tick += (_, _) => SeguirSessaoNoStream();
            _streamSegue.Start();
            if (_ligar.Anuncio() is { } meu) _ligar.AnunciarSala(meu);
        }
        catch (Exception e)
        {
            if (geracao != _streamGeracao || _ligar.Encerrado()) return;
            Log.Info($"[filme] não deu para transmitir o filme sem download: {e.Message}");
            _ligar.Notify($"Não deu para transmitir o filme: {e.Message}");
            _filmeForm?.StreamRecusado();
        }
        finally { if (geracao == _streamGeracao) _streamLigando = false; }
    }

    void DesligarStreamFilme()
    {
        // Desmarcar enquanto o cabeçalho é analisado também cancela a abertura; a resposta antiga não pode ligar o envio de novo.
        _streamGeracao++;
        _streamLigando = false;
        _streamSegue?.Stop(); _streamSegue?.Dispose(); _streamSegue = null;
        var e = _filmeStream; _filmeStream = null;
        _streamSids.Clear();
        _streamTodosAntes = null;
        _streamAvisouLento = false;
        if (_streamSessao is { } s) { s.Mudou -= SessaoMudouParaStream; s.FluxoIds = null; }
        _streamSessao = null;
        if (e != null) { Log.Info($"[filme] transmissão do filme desligada (época {e.Epoca})."); Task.Run(e.Dispose); }
        if (_ligar.Anuncio() is { } meu) _ligar.AnunciarSala(meu);
    }

    /// <summary>
    /// O anfitrião fechou o filme (AnunciarSala(null)). Caso de 11/11: o envio continuava ligado e o filme seguinte saía do arquivo ANTERIOR (o LigarStreamFilmeAsync
    /// via o envio velho e saía cedo, e o SeguirSessaoNoStream aplicava o filme novo a ele); o anúncio seguia com "stream" ligado.
    /// </summary>
    public void FimFilmeDoAnfitriao()
    {
        if (_filmeStream == null && !_streamLigando) return;
        DesligarStreamFilme();
        _filmeForm?.StreamRecusado(); // desmarca "Transmitir para quem não tem o arquivo" sem pedir para desligar de novo
    }

    Sessao? _streamSessao;

    /// <summary>A Sessao do anfitrião mudou (tocar, pausar, pular): o envio segue na hora, sem esperar a passada de 400 ms (um pulo para fora do buffer abre a época logo).</summary>
    void SessaoMudouParaStream() => _ligar.Ui(SeguirSessaoNoStream);

    /// <summary>
    /// O envio segue a Sessao do anfitrião: é ela que tem as permissões, o relógio comum e os botões. Quem assiste recebe o mesmo filme_estado que quem tem o arquivo e
    /// segue a linha do tempo pelo buffer do mpv; o envio só abre uma época nova quando o ponto não está guardado (EnvioStream.Seguir).
    /// </summary>
    void SeguirSessaoNoStream()
    {
        if (_filmeStream is not { } e || _filmeForm?.Sessao is not { Anfitriao: true } s) return;
        if (!ReferenceEquals(_streamSessao, s))
        {
            if (_streamSessao is { } velha) { velha.Mudou -= SessaoMudouParaStream; velha.FluxoIds = null; }
            _streamSessao = s;
            s.Mudou += SessaoMudouParaStream;
            // quem assiste pela transmissão conta para a hora marcada e para a espera do pulo (D4), pelo apelido da ligação
            s.FluxoIds = () => _streamSids.Select(sid => _ligar.Links.TryGetValue(sid, out var l) ? l.PeerId : null).OfType<string>().Distinct().ToList();
        }
        if (_streamTodosAntes != s.TodosControlam)
        {
            if (_streamTodosAntes != null) Log.Info($"[filme] \"Todos controlam\" {(s.TodosControlam ? "ligado" : "desligado")}: quem assiste pela transmissão {(s.TodosControlam ? "pode" : "não pode mais")} tocar, pausar e pular.");
            _streamTodosAntes = s.TodosControlam;
        }
        if (++_streamPassadas % 5 == 0) _ = SeguirFaixaAudioAsync(e); // a cada ~2 s: o anfitrião pode ter trocado a faixa de áudio no mpv dele
        e.Seguir(s.Posicao, s.Tocando);
    }

    int _streamPassadas;
    bool _streamLendoFaixa, _streamPerfilForcado, _streamAvisouLento, _streamRebaixou;

    // ------------------------------------------------------------------ fila de episódios: o anfitrião passou para o arquivo seguinte (FilmeTela.Fila.cs)

    /// <summary>Antes da troca: com a transmissão ligada, lê o arquivo novo (ffmpeg, fora da janela). Nulo = transmissão desligada ou arquivo ilegível.</summary>
    public async Task<FonteInfo?> AnalisarProximoParaStreamAsync(string caminho)
    {
        if (_filmeStream == null) return null;
        try
        {
            if (!Media.Tools.Available(out var falta)) throw new InvalidOperationException(falta);
            return await Task.Run(() => Fonte.Analisar(Media.Tools.Ffmpeg, caminho));
        }
        catch (Exception e) { Log.Info($"[filme] fila: não deu para ler o próximo arquivo para a transmissão: {e.Message}"); return null; }
    }

    /// <summary>
    /// A Sessão do anfitrião já é a do arquivo novo (mesmo trecho, sem espera): o envio passa a ler o arquivo novo numa época em 0 e quem baixa o arquivo velho é cortado
    /// (o que o <see cref="Envio"/> serve é o arquivo e o id velhos). Caso de 11/11 do FimFilmeDoAnfitriao: o envio não pode continuar mandando o arquivo anterior.
    /// </summary>
    public void AnfitriaoTrocouArquivo(FonteInfo? info, FaixaAudio? faixa)
    {
        _ligar.CortarDownloads();
        if (_filmeStream is not { } e) return;
        if (info == null)
        {
            // a transmissão estava ligada e o arquivo novo não pôde ser lido: parar é melhor que seguir mandando o arquivo velho para quem assiste
            AvisarEspectadores(new JsonObject { ["type"] = "filme_stream_aviso", ["texto"] = $"{Nick} passou para o próximo episódio e a transmissão não conseguiu abri-lo. Baixe o arquivo para continuar." });
            DesligarStreamFilme();
            _filmeForm?.StreamRecusado();
            _ligar.Notify("Não deu para transmitir o próximo episódio: a transmissão foi desligada. Quem assiste sem baixar precisa do arquivo.");
            return;
        }
        var perfil = Fonte.Escolher(info, Math.Max(1, _streamSids.Count), UploadSupostoMbps, nucleos: Environment.ProcessorCount);
        if (_streamPerfilForcado && Enum.TryParse(Environment.GetEnvironmentVariable("STREEMU_TEST_FILME_PERFIL"), true, out PerfilStream forcado)) perfil = forcado; // só em teste
        else if (_streamRebaixou && perfil < e.Perfil) perfil = e.Perfil; // o Leve por lentidão ou excesso de gente continua no episódio seguinte
        e.TrocarFonte(info, perfil, faixa);
        SeguirSessaoNoStream(); // já segue a Sessão nova (parada em 0): sem isso a passada de 400 ms ainda a veria como a velha
    }

    /// <summary>
    /// O envio anda abaixo do tempo real (caso de 11/11: ~0,3x num notebook recomprimindo um 4K HDR, e ninguém percebia). No Padrão cai para o Leve; no Leve, ou na
    /// cópia direta (que não recomprime: lento ali é disco, e o Leve só pioraria), avisa o anfitrião uma vez, porque quem assiste vai travar.
    /// </summary>
    void EnvioLento(EnvioStream e, double v)
    {
        if (!ReferenceEquals(_filmeStream, e)) return;
        string x = v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        if (e.Perfil == PerfilStream.Padrao && !_streamPerfilForcado)
        {
            _streamRebaixou = true; // o próximo episódio não volta a subir sozinho
            e.TrocarPerfil(PerfilStream.Leve, $"o envio andava a {x}x do tempo real");
            AvisarEspectadores(new JsonObject { ["type"] = "filme_stream_aviso", ["texto"] = $"O PC de {Nick} não estava dando conta: a imagem passou para a qualidade leve." });
            return;
        }
        if (_streamAvisouLento) return;
        _streamAvisouLento = true;
        _ligar.Notify($"Seu PC não está dando conta de transmitir o filme ({x}x do tempo real): quem assiste vai travar. Feche programas pesados ou peça para baixarem o arquivo.");
    }

    /// <summary>O envio manda a faixa de áudio que o mpv do anfitrião está tocando (Fonte.FaixaDoMpvAsync); se ela mudou, o EnvioStream abre uma época nova.</summary>
    async Task SeguirFaixaAudioAsync(EnvioStream e)
    {
        if (_streamLendoFaixa || _filmeForm?.Player is not { Exited: false } mpv) return;
        _streamLendoFaixa = true;
        try { if (await Fonte.FaixaDoMpvAsync(mpv) is { } faixa && ReferenceEquals(_filmeStream, e)) e.TrocarAudio(faixa); }
        catch (Exception x) { Log.Info($"[filme] não deu para ler a faixa de áudio do mpv: {x.Message}"); }
        finally { _streamLendoFaixa = false; }
    }

    void AvisarEspectadores(JsonObject m)
    {
        foreach (var sid in _streamSids.ToList())
            if (_ligar.Links.TryGetValue(sid, out var link) && m.DeepClone() is JsonObject copia) link.Tunnel.SendControl(copia);
    }

    /// <summary>A ligação com um amigo do filme acabou: ele deixa de receber o fluxo (o player de quem assiste fica no <see cref="AssistirTransmissao"/>).</summary>
    public void FimDaLigacao(string sid)
    {
        if (_streamSids.Remove(sid)) _filmeForm?.PessoasMudaram();
        _filmeStream?.Remover(sid);
    }

    /// <summary>
    /// Mensagens da ligação do filme sobre o fluxo, nas ligações em que este PC é o anfitrião (<see cref="PeerLink.IAmSender"/>); as de quem assiste ficam no
    /// FilmeStreamControle do MainForm, que chama este só com <c>link.IAmSender</c>.
    /// </summary>
    public void Controle(PeerLink link, JsonObject m)
    {
        switch (m["type"]?.GetValue<string>())
        {
            case "filme_stream_quero" when link.IAmSender && _filmeStream is { } e:
                // caso de 11/11: dois players abertos para a mesma pessoa; aqui aparece como o mesmo amigo pedindo por duas ligações
                int outras = _streamSids.Count(sid => sid != link.SessionId && _ligar.Links.TryGetValue(sid, out var l) && l.PeerId == link.PeerId);
                if (outras > 0) Log.Info($"[filme] [aviso] {link.PeerNick} pediu o filme pela transmissão por outra ligação e já recebe por {outras}: são dois players abertos para ele.");
                e.Adicionar(link); _streamSids.Add(link.SessionId); _streamVistos[link.PeerId] = link.PeerNick;
                _filmeForm?.PessoasMudaram(); // "Na sessão" de todos passa a ter esta pessoa (FilmeTela.Fila.cs)
                // o perfil foi escolhido para quem já assistia: com mais gente, a cópia direta pode não caber no upload (só desce de qualidade, nunca sobe no meio do filme)
                var cabe = Fonte.Escolher(e.Info, _streamSids.Count, UploadSupostoMbps, nucleos: Environment.ProcessorCount);
                if (!_streamPerfilForcado && cabe > e.Perfil)
                {
                    e.TrocarPerfil(cabe, $"{_streamSids.Count} assistindo");
                    AvisarEspectadores(new JsonObject { ["type"] = "filme_stream_aviso", ["texto"] = $"Mais gente entrou: a imagem passou para a qualidade {(cabe == PerfilStream.Leve ? "leve" : "padrão")}." });
                }
                // o envio abre (ou reabre) a época já, para a resposta levar o número dela; o estado da Sessao vai junto para quem entra no meio do filme
                SeguirSessaoNoStream();
                link.Tunnel.SendControl(new JsonObject
                {
                    ["type"] = "filme_stream_info", ["titulo"] = _ligar.Anuncio()?["nome"]?.DeepClone() ?? "filme", ["duracao"] = e.Info.DuracaoS,
                    ["perfil"] = $"{e.Perfil} · {e.Info.Resumo}", ["epoca"] = e.Epoca, ["pos"] = e.Posicao, ["tocando"] = e.Tocando,
                    ["estado"] = _filmeForm?.Sessao is { Anfitriao: true } sessao ? sessao.EstadoAtual() : null,
                });
                Log.Info($"[filme] {link.PeerNick} assiste pela transmissão ({e.Perfil}).");
                break;
            case "filme_stream_recarregar" when link.IAmSender && _filmeStream is { } e:
                // o envio decide (RegraDeEpoca.DecidirPedido): reabre, guarda o pedido enquanto o freio ou um pulo pendente o seguram, ou descarta (época ainda alcançando: sem o quadro-chave seguinte entregue,
                // o mpv de quem assiste ainda não tem o ponto, e reabrir só o faria esperar de novo); ele registra o que fez
                Log.Info($"[filme] {link.PeerNick} pediu para reabrir o envio do filme (não tem o ponto guardado).");
                e.Recarregar(link.SessionId, link.PeerNick);
                break;
            case "filme_stream_carregado" when link.IAmSender:
                // D4: quem assiste pela transmissão já está no ponto do pulo; vira o filme_carregado da Sessao com o id da ligação (o mesmo do FluxoIds)
                _filmeForm?.Receber(new JsonObject { ["type"] = "filme_carregado", ["filme"] = m["filme"]?.DeepClone(), ["seq"] = m["seq"]?.DeepClone(), ["nome"] = link.PeerNick, ["id"] = link.PeerId });
                break;
            case "filme_stream_quero" when link.IAmSender:
                link.Tunnel.SendControl(new JsonObject { ["type"] = "filme_stream_aviso", ["texto"] = $"{Nick} desligou a transmissão do filme." });
                break;
            case "filme_stream_cmd" when link.IAmSender: ComandoDeEspectador(link, m); break;
        }
    }

    /// <summary>Quem assiste pediu tocar, pausar ou pular: vale se o anfitrião deixou todos controlarem (as permissões da spec 010); senão, o motivo volta.</summary>
    void ComandoDeEspectador(PeerLink link, JsonObject m)
    {
        double? pos = m["pos"]?.GetValue<double>();
        string pedido = m["cmd"]?.GetValue<string>() + (pos is double p ? $" {p:0.#} s" : "");
        if (_filmeForm?.Sessao is not { Anfitriao: true } s) { Log.Info($"[filme] {link.PeerNick} pediu {pedido}: recusado (não há filme aberto como anfitrião)."); return; }
        if (!s.TodosControlam)
        {
            Log.Info($"[filme] {link.PeerNick} pediu {pedido} pela transmissão: recusado (só o anfitrião controla).");
            link.Tunnel.SendControl(new JsonObject { ["type"] = "filme_stream_aviso", ["texto"] = $"Só {Nick} controla o filme." });
            return;
        }
        Log.Info($"[filme] {link.PeerNick} pediu {pedido} pela transmissão: aceito (em {s.Posicao:0.#} s).");
        switch (m["cmd"]?.GetValue<string>())
        {
            case "tocar": s.Tocar(); break;
            case "pausar": s.Pausar(); break;
            case "ir" when pos != null: s.Ir(pos.Value); break;
        }
    }
}

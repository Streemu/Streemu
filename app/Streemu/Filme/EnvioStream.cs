using System.Diagnostics;
using System.Net;
using Streemu.Media;
using Streemu.Net;
using Streemu.Util;

namespace Streemu.Filme;

/// <summary>
/// O anfitrião manda o próprio arquivo como vídeo (spec 011, T2): um ffmpeg lê o arquivo e, para cada espectador, outro ffmpeg copia o mpegts para SRT (listener)
/// ligado ao <see cref="LocalRelay"/> da ligação do filme dele. É o mesmo caminho da live de jogo; muda a fonte e o jeito de repartir.
/// <para>
/// <b>Envio adiantado (buffer de quem assiste, spec 011 6 e 010 5.2).</b> Caso de 11/11 (um amigo assistindo o JoJo de outro): cada pausa parava o ffmpeg e o
/// "continuar" abria uma época nova no ponto do ANFITRIÃO; quem assiste estava 1 a 3 s atrás (o tempo de cada época começar a tocar), então voltava adiantado e perdia esse
    /// trecho a cada pausa. Agora o envio lê o arquivo mais rápido que o filme anda (<see cref="RitmoAgora"/>), até <see cref="AdiantadoS"/> à frente da posição da Sessão, e
/// segura a leitura aí (o ffmpeg fica parado no pipe). O mpv de quem assiste guarda o que chega e segue o relógio comum da Sessão (<see cref="StreamTela"/>): pausar e
/// continuar não mexem no envio, e pular para um ponto que todos já têm não reabre nada.
/// </para>
/// Cada "época" é um ponto de partida do ffmpeg: abre quando alguém começa a assistir, quando a Sessão pula para fora do que já foi mandado (ou para antes do que todos
/// guardam), ao trocar o perfil ou a faixa de áudio. Os espectadores abrem a conexão de novo (spike C1: o mpv recarregado volta a tocar em 0,5 a 1,5 s).
/// Por que não o <c>TsSplitter</c>/<c>TsPipe</c> da live: eles descartam a fila quando uma escrita fica parada mais de 400 ms e esperam o próximo quadro-chave, que num
/// filme vem a cada 2 a 10 s. Aqui o distribuidor guarda o trecho desde o último quadro-chave antes da posição (<see cref="TrechoDaEpoca"/>) e cada espectador começa dele quando CONECTA.
/// Quem manda no tempo é a <see cref="Sessao"/> do anfitrião; este objeto só segue o que ela diz (<see cref="Seguir"/>).
/// Quando uma época abre e quando NÃO abre (o freio contra laços de reabertura) é a <see cref="RegraDeEpoca"/>, pura e testada em <c>tests/FilmeEnvio</c>.
/// Uso: <c>var e = new EnvioStream(info, perfil); e.Adicionar(link); e.Seguir(sessao.Posicao, sessao.Tocando);</c>
/// </summary>
internal sealed partial class EnvioStream : IDisposable
{
    /// <summary>Latência do SRT: o filme não precisa de pouco atraso, mas cada época paga essa latência para voltar a tocar (teste local: 150 ms deu 0,5 s por época, 600 ms deu 1,0 s).</summary>
    public const int LatenciaMs = 150;
    /// <summary>Quanto o envio corre à frente da posição da Sessão: é o que quem assiste tem guardado para pular para frente sem recarregar (e para a rede engasgar sem travar).</summary>
    public const double AdiantadoS = 30;
    /// <summary>
    /// Quanto atrás da posição o mpv de quem assiste ainda tem (o <c>--demuxer-max-back-bytes</c> da <see cref="StreamTela"/> segura ~45 s até ~34 Mbps): pular para trás
    /// dentro disso não recarrega.
    /// </summary>
    public const double AtrasS = RegraDeEpoca.AtrasS;
    /// <summary>Folga da leitura logo depois de abrir a época (s de filme mandados de uma vez), como o 0,5 s do -re de antes, um pouco maior para o primeiro quadro chegar logo.</summary>
    const double RajadaS = 1.0;
    const int Ts = TrechoDaEpoca.Ts, Chunk = Ts * 256;

    sealed class Saida
    {
        public required PeerLink Link;
        public volatile bool Removida;
        public Process? Srt;
        /// <summary>Só existe com o espectador conectado no SRT (sob <c>_dist</c>).</summary>
        public FilaDoEspectador? Fila;
        /// <summary>Carimbo (s do filme) do primeiro quadro-chave que este espectador recebeu na época: antes disso ele não tem nada guardado. NaN até saber.</summary>
        public double Inicio = double.NaN;
    }

    readonly object _gate = new();
    readonly object _dist = new();
    readonly Dictionary<string, Saida> _saidas = new();
    /// <summary>As saídas com o espectador conectado no SRT (fila aberta); só mexe sob <c>_dist</c> (nunca pega <c>_gate</c> lá dentro: a ordem das travas é sempre _gate e depois _dist).</summary>
    readonly List<Saida> _ativas = new();
    /// <summary>O trecho da época para quem conecta e até onde ela já mandou (sempre sob <c>_dist</c>).</summary>
    readonly TrechoDaEpoca _trecho = new();
    /// <summary>Quando o maior carimbo mandado subiu pela última vez (Environment.TickCount64; sob <c>_dist</c>): fonte atrasada que ainda anda não é motivo para reabrir a época.</summary>
    long _avancouEm = Environment.TickCount64;
    // o ffmpeg da época em curso; nulo = parada. Volátil e zerado ANTES de limpar o cache: a leitura da fonte velha confere isto sob _dist e não escreve depois da limpeza
    volatile Process? _fonte;
    // a posição da Sessão (o que o envio segue) e quando ela foi lida, para andar entre uma leitura e outra
    double _pos;
    bool _tocando;
    readonly Stopwatch _posLida = Stopwatch.StartNew();
    double _epocaInicio;
    double _maiorPos;
    readonly Stopwatch _epocaRelogio = new();
    bool _fimDoArquivo, _fonteParou;
    // freio das reaberturas sem pulo (sob _gate): quantas vieram seguidas e se o log já avisou que uma foi segurada nesta época
    int _reabertSeguidas;
    bool _avisouFreio, _pedidoAvisado; // _pedidoAvisado: o log já falou de um pedido nesta época
    // quando o envio "alcançou" nesta época (Environment.TickCount64; 0 = ainda não; sob _gate): o último quadro-chave mandado ficou 2 s à frente da Sessão (RegraDeEpoca.Alcancou) ou o arquivo acabou.
    // É um trinco: depois de alcançar não volta atrás (tocando, o último quadro-chave volta a ficar perto da posição entre um quadro-chave e o seguinte). Atualizado a cada passada do Seguir e a cada Recarregar
    long _alcancouEm;
    // quantas reaberturas seguidas, com a Sessão parada, recomeçaram no mesmo ponto (laço C pausado); sob _gate
    int _noMesmoPonto;
    // os pedidos de recarga guardados (um por espectador, o último de cada; sob _gate): quem, em que época e quando chegou. Só se guarda o que espera o freio ou um pulo pendente;
    // são reavaliados a cada passada do Seguir, sem temporizador, e a época nova limpa todos
    sealed record PedidoGuardado(string Nick, int Epoca, long Em);
    readonly Dictionary<string, PedidoGuardado> _pedidos = new();
    volatile int _epoca;
    volatile bool _fim;

    public FonteInfo Info { get; private set; }
    public PerfilStream Perfil { get; private set; }
    /// <summary>Upload que o envio pode usar (Mbps), dividido entre os espectadores: decide o ritmo do envio adiantado.</summary>
    public double UploadMbps { get; set; } = 30;

    /// <summary>(época, ponto em que ela começa em s, tocando): chamado a cada época nova, para quem assiste reabrir o fluxo.</summary>
    public event Action<int, double, bool>? Mudou;

    public EnvioStream(FonteInfo info, PerfilStream perfil) { Info = info; Perfil = perfil; }

    public int Epoca => _epoca;
    public bool Tocando { get { lock (_gate) return _tocando; } }

    /// <summary>A posição da Sessão que o envio segue (anda enquanto toca).</summary>
    public double Posicao { get { lock (_gate) return PosicaoLocked(); } }

    double PosicaoLocked() => _tocando ? _pos + _posLida.Elapsed.TotalSeconds : _pos;

    /// <summary>Quantos s do filme o envio já mandou à frente da posição (NaN sem época ou antes do primeiro quadro).</summary>
    public double Adiantado { get { double p = Posicao; lock (_dist) return _trecho.PtsMax - p; } }

    // ------------------------------------------------------------------ seguir a Sessão

    double _posAntes = double.NaN;
    bool _tocandoAntes, _saltoPendente, _emRajada;
    readonly Stopwatch _passada = new(), _ultimoSalto = new();
    int _saltosJuntos;

    /// <summary>
    /// A Sessão do anfitrião está em <paramref name="pos"/> (tocando ou não): chamado a cada mudança dela e a cada 400 ms. Abre uma época nova só quando quem assiste não tem
    /// esse ponto guardado; pausar e continuar só mudam até onde a leitura vai.
    /// </summary>
    public void Seguir(double pos, bool tocando)
    {
        pos = Math.Max(0, pos);
        lock (_gate)
        {
            if (_fim) return;
            double passou = _passada.IsRunning ? _passada.Elapsed.TotalSeconds : 0;
            bool salto = !double.IsNaN(_posAntes) && Math.Abs(pos - (_posAntes + (_tocandoAntes ? passou : 0))) > 1.0;
            _posAntes = pos; _tocandoAntes = tocando; _passada.Restart();
            _pos = pos; _tocando = tocando; _posLida.Restart();
            _maiorPos = Math.Max(_maiorPos, pos);
            if (tocando) _noMesmoPonto = 0;
            if (salto)
            {
                // rajada = outro pulo há menos de 1,5 s (seta segurada, cliques seguidos na linha do tempo)
                _emRajada = _ultimoSalto.IsRunning && _ultimoSalto.ElapsedMilliseconds < 1500;
                _ultimoSalto.Restart();
                _saltoPendente = true;
            }
            if (_saidas.Count == 0) return; // ninguém assistindo: nada a ler (a primeira época abre quando alguém entra)
            var d = RegraDeEpoca.Decidir(EstadoLocked(pos));
            if (!d.Abrir)
            {
                // sem pulo e com o ponto guardado (ou a reabertura segurada pelo freio): nada a abrir
                if (d.Segurou != null && !_avisouFreio) { _avisouFreio = true; Log.Info($"[filme] {d.Segurou}."); }
                if (_saltoPendente && _saltosJuntos == 0 && d.Segurou == null) Log.Info($"[filme] pulo para {pos:0.#} s sem reabrir o envio: quem assiste já tem esse trecho.");
                bool pulouSemEpoca = _saltoPendente;
                _saltoPendente = false; _saltosJuntos = 0;
                // pulo atendido sem época nova (quem assiste já tem o trecho): os pedidos guardados eram de antes dele e não valem mais, mesmo pausado
                if (pulouSemEpoca) _pedidos.Clear();
                else AvaliarPedidosLocked(); // sem época nova a abrir: os pedidos de recarga guardados são reavaliados
                return;
            }
            // caso de 11/11: 13 pulos de +10 s em 2,5 s (seta segurada) reabriam o envio 5 vezes. O primeiro pulo vale na hora; numa rajada, o ponto vale só depois de
            // 600 ms sem pulo novo (este método roda a cada mudança da Sessão, inclusive entre um pulo e outro, e a cada 400 ms).
            if (_saltoPendente && _emRajada && _ultimoSalto.ElapsedMilliseconds < 600) { if (salto) _saltosJuntos++; return; }
            if (_saltosJuntos > 0) Log.Info($"[filme] {_saltosJuntos + 1} pulos seguidos juntados numa época só.");
            _saltosJuntos = 0; _saltoPendente = false;
            ReabrirLocked(pos, d.Motivo, d.Pulo, d.Livre, d.Parou);
        }
    }

    /// <summary>Abre uma época por decisão da <see cref="RegraDeEpoca"/> e atualiza a conta do freio (sob <c>_gate</c>).</summary>
    void ReabrirLocked(double pos, string motivo, bool pulo, bool livre, bool parou = false)
    {
        _noMesmoPonto = RegraDeEpoca.ProximoNoMesmoPonto(_noMesmoPonto, _tocando, pulo, livre, parou, pos, _epocaInicio);
        _reabertSeguidas = livre ? 0 : RegraDeEpoca.ProximaContagem(_reabertSeguidas, pulo, _epocaRelogio.Elapsed.TotalSeconds);
        IniciarEpocaLocked(pos, motivo);
    }

    /// <summary>
    /// O que a <see cref="RegraDeEpoca"/> precisa para decidir se quem assiste tem o ponto guardado (sob <c>_gate</c>; pega <c>_dist</c> só para ler). Para trás vale o primeiro quadro-chave que o
    /// espectador que entrou por último recebeu (e <see cref="AtrasS"/>); para frente, o que já foi mandado; num pulo, só o último quadro-chave mandado (o mpv só procura entre
    /// quadros-chave guardados; medido no teste de 11/11).
    /// </summary>
    EstadoDeEpoca EstadoLocked(double pos)
    {
        double idade = _epocaRelogio.Elapsed.TotalSeconds;
        lock (_dist)
        {
            double inicio = double.NaN; // o começo do que TODOS os espectadores conectados têm (o maior "primeiro quadro-chave" entre eles)
            foreach (var s in _ativas) if (!double.IsNaN(s.Inicio) && (double.IsNaN(inicio) || s.Inicio > inicio)) inicio = s.Inicio;
            long agora = Environment.TickCount64;
            double semAvanco = (agora - _avancouEm) / 1000.0;
            if (_alcancouEm == 0 && _fonte != null && RegraDeEpoca.Alcancou(_trecho.PtsChave, pos, _fimDoArquivo)) _alcancouEm = agora;
            double haQuanto = _alcancouEm == 0 ? double.NaN : (agora - _alcancouEm) / 1000.0;
            return new EstadoDeEpoca(pos, _saltoPendente, _fonte != null, _fonteParou, _epocaInicio, idade, semAvanco, _trecho.PtsMax, _trecho.PtsChave, inicio, _maiorPos, _fimDoArquivo, _reabertSeguidas, _tocando, _noMesmoPonto, haQuanto);
        }
    }

    /// <summary>
    /// Quem assiste (<paramref name="sessionId"/>) não tem o ponto (o cache dele começa depois, ou o fluxo parou de chegar): a <see cref="RegraDeEpoca.DecidirPedido"/> decide já e a cada passada do
    /// <see cref="Seguir"/>, sem temporizador. Abrir uma época nova no ponto da Sessão (se qualquer pedido guardado mandar), esperar (só se guarda o pedido que espera o freio ou um pulo pendente; o último
    /// de cada espectador vale, com a hora) ou desistir (época alcançando a posição, época com menos de 1,5 s, quem pediu saiu, pedido vencido com a Sessão tocando). O espectador repete o pedido enquanto precisa.
    /// </summary>
    public void Recarregar(string sessionId, string quem)
    {
        lock (_gate)
        {
            if (_fim || _saidas.Count == 0 || _fonte == null) return; // sem fonte, a primeira época ainda vai abrir
            _pedidos[sessionId] = new PedidoGuardado(quem, _epoca, Environment.TickCount64);
            AvaliarPedidosLocked();
        }
    }

    /// <summary>Reavalia os pedidos de recarga guardados (sob <c>_gate</c>): abre uma época se qualquer um mandar; tira os que desistiram; os que esperam ficam.</summary>
    void AvaliarPedidosLocked()
    {
        if (_pedidos.Count == 0) return;
        double pos = PosicaoLocked();
        var e = EstadoLocked(pos);
        string? abrirPor = null;
        List<string>? tirar = null;
        foreach (var (sid, p) in _pedidos)
        {
            var r = RegraDeEpoca.DecidirPedido(e, p.Epoca, _epoca, _saidas.ContainsKey(sid), (Environment.TickCount64 - p.Em) / 1000.0);
            if (r == PedidoDeRecarga.Abrir) abrirPor ??= p.Nick;
            else if (r == PedidoDeRecarga.Desistir) (tirar ??= new()).Add(sid);
            if (r != PedidoDeRecarga.Abrir && !_pedidoAvisado)
            {
                // uma linha por época (o espectador repete o pedido a cada 4 a 6 s)
                _pedidoAvisado = true;
                Log.Info($"[filme] pedido de {p.Nick} para reabrir o envio {(r == PedidoDeRecarga.Desistir ? "descartado" : "esperando")} (época {_epoca} com {e.IdadeS:0.#} s; intervalo mínimo {RegraDeEpoca.IntervaloMinimoS(_reabertSeguidas):0} s; pulo pendente {(e.PuloPendente ? "sim" : "não")}; envio {(double.IsNaN(e.PtsMax) ? "sem nada mandado" : $"em {e.PtsMax:0.#} s")}, Sessão em {e.Pos:0.#} s, {(_tocando ? "tocando" : "pausada")}).");
            }
        }
        if (tirar != null) foreach (var sid in tirar) _pedidos.Remove(sid);
        if (abrirPor != null) ReabrirLocked(pos, $"{abrirPor} não tinha o trecho guardado", pulo: false, livre: false); // a época nova limpa os pedidos
    }

    // ------------------------------------------------------------------ telemetria (spec 009)

    long _bytes;
    double _velocidade = double.NaN, _velocidadeMin = double.NaN;
    readonly Stopwatch _lento = new();
    bool _avisouLento;
    long _segurouEm = long.MinValue / 2;

    /// <summary>Bytes que já saíram para todos os espectadores (somados), para o Mbps do filme.csv.</summary>
    public long BytesEnviados => Interlocked.Read(ref _bytes);
    /// <summary>Velocidade do ffmpeg do envio contra o tempo real nos últimos ~6 s: abaixo de 1 o fluxo atrasa e quem assiste trava. NaN pausado ou sem leitura.</summary>
    public double Velocidade => Tocando ? Volatile.Read(ref _velocidade) : double.NaN;
    /// <summary>A menor velocidade vista (NaN se nunca leu), para o filme_fim.</summary>
    public double VelocidadeMin => Volatile.Read(ref _velocidadeMin);

    [System.Text.RegularExpressions.GeneratedRegex(@"time=\s*(\d+):(\d+):([\d.]+)")] private static partial System.Text.RegularExpressions.Regex TempoMidia();
    readonly Queue<(double Relogio, double Midia)> _amostrasFonte = new();

    /// <summary>
    /// A linha de estatística do ffmpeg do envio (a cada 2 s, -stats_period). Caso de 11/11: um i5-8250U recomprimindo um 4K HDR andava a ~0,3x e ninguém via.
    /// Não usa o "speed=" do ffmpeg: é a média desde que ele abriu, e abrir o arquivo ou pular o deixa baixo por muito tempo. Aqui é quanto o "time=" andou nos últimos
    /// ~6 s dividido pelo tempo real. Com o envio adiantado, o ffmpeg também fica parado de propósito (já mandou <see cref="AdiantadoS"/> à frente, ou pausado): essas
    /// janelas não contam, senão toda pausa viraria "lento".
    /// </summary>
    void LinhaFonte(string linha, int epoca, Stopwatch idade)
    {
        var m = TempoMidia().Match(linha);
        if (!m.Success || _epoca != epoca) return;
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        double midia = int.Parse(m.Groups[1].Value, ci) * 3600 + int.Parse(m.Groups[2].Value, ci) * 60 + double.Parse(m.Groups[3].Value, ci);
        double agora = idade.Elapsed.TotalSeconds;
        double v;
        lock (_amostrasFonte)
        {
            if (Environment.TickCount64 - Interlocked.Read(ref _segurouEm) < 7000) { _amostrasFonte.Clear(); _lento.Reset(); return; }
            _amostrasFonte.Enqueue((agora, midia));
            while (_amostrasFonte.Count > 1 && agora - _amostrasFonte.Peek().Relogio > 6.5) _amostrasFonte.Dequeue();
            var (r0, m0) = _amostrasFonte.Peek();
            if (agora - r0 < 3.5) return; // pouco tempo de janela ainda (começo da época)
            v = (midia - m0) / (agora - r0);
        }
        Volatile.Write(ref _velocidade, v);
        if (double.IsNaN(_velocidadeMin) || v < _velocidadeMin) Volatile.Write(ref _velocidadeMin, v);
        if (v >= 0.95) { _lento.Reset(); return; }
        if (!_lento.IsRunning) _lento.Start();
        if (_lento.Elapsed.TotalSeconds >= 6 && !_avisouLento)
        {
            _avisouLento = true;
            Log.Info($"[filme] [aviso] o envio do filme anda a {v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}x do tempo real há {_lento.Elapsed.TotalSeconds:0} s "
                + $"(época {epoca}, perfil {Perfil}, {Info.Resumo}): quem assiste vai travar. Provável: este PC não dá conta de recomprimir o arquivo; o perfil leve ajuda.");
            Lento?.Invoke(v); // o MainForm cai para o Leve ou avisa o anfitrião
        }
    }

    /// <summary>O envio anda abaixo de 0,95x do tempo real há 6 s nesta época (velocidade medida); chamado da thread do ffmpeg, uma vez por época.</summary>
    public event Action<double>? Lento;

    /// <summary>Muda o perfil (o envio ficou lento, entrou mais gente): com uma época aberta, abre outra no ponto da Sessão.</summary>
    public void TrocarPerfil(PerfilStream perfil, string motivo)
    {
        lock (_gate)
        {
            if (_fim || Perfil == perfil) return;
            Log.Info($"[filme] envio do filme passa do perfil {Perfil} para {perfil} ({motivo}).");
            Perfil = perfil;
            if (_fonte != null) IniciarEpocaLocked(PosicaoLocked(), motivo);
        }
    }

    FaixaAudio? _audio;
    /// <summary>A faixa de áudio do envio (a que o mpv do anfitrião toca); nula = a primeira do arquivo.</summary>
    public FaixaAudio? Audio { get { lock (_gate) return _audio; } }

    /// <summary>O anfitrião trocou a faixa de áudio no mpv dele: com uma época aberta, abre outra no ponto da Sessão.</summary>
    public void TrocarAudio(FaixaAudio faixa)
    {
        lock (_gate)
        {
            if (_fim || _audio?.Map == faixa.Map) return;
            bool primeira = _audio == null;
            _audio = faixa;
            Log.Info($"[filme] envio com a faixa de áudio {faixa.Descricao}{(primeira ? "" : " (o anfitrião trocou)")}.");
            if (_fonte != null) IniciarEpocaLocked(PosicaoLocked(), "faixa de áudio");
        }
    }

    /// <summary>
    /// Fila de episódios: o anfitrião passou para outro arquivo. O envio continua (as saídas e os SRT de quem assiste ficam), mas lê o arquivo novo desde 0 numa época nova, como
    /// o <see cref="TrocarPerfil"/> faz. Tudo que seguia o arquivo velho é zerado (posição, quadros-chave, faixa de áudio): o <see cref="Seguir"/> seguinte, com a
    /// Sessão nova parada em 0, não pode ver isso como um pulo e reabrir o arquivo velho. Chamar no mesmo trecho em que a Sessão do anfitrião é trocada.
    /// </summary>
    /// <param name="audio">A faixa que o mpv do anfitrião escolheu no arquivo novo (nula = a primeira).</param>
    public void TrocarFonte(FonteInfo nova, PerfilStream perfil, FaixaAudio? audio)
    {
        lock (_gate)
        {
            if (_fim) return;
            Log.Info($"[filme] envio do filme passa para o próximo arquivo da fila: {nova.Resumo}; perfil {perfil}.");
            PararFonteLocked();
            Info = nova; Perfil = perfil; _audio = audio;
            _pos = _maiorPos = _epocaInicio = 0; _tocando = false; _posLida.Restart();
            _posAntes = double.NaN; _tocandoAntes = false; _saltoPendente = false; _emRajada = false; _saltosJuntos = 0;
            _fimDoArquivo = _fonteParou = false; _reabertSeguidas = _noMesmoPonto = 0;
            // ninguém assistindo: nada a ler, a primeira época abre quando alguém entrar (Seguir)
            if (_saidas.Count > 0) IniciarEpocaLocked(0, "próximo da fila");
        }
    }

    public void Adicionar(PeerLink link)
    {
        var s = new Saida { Link = link };
        lock (_gate) { if (_fim || !_saidas.TryAdd(link.SessionId, s)) return; _reabertSeguidas = _noMesmoPonto = 0; } // quem entra pode precisar de uma época: o freio recomeça
        new Thread(() => LacoSaida(s)) { IsBackground = true, Name = "filme-stream-" + link.SessionId[..Math.Min(6, link.SessionId.Length)] }.Start();
    }

    public void Remover(string sessionId)
    {
        Saida? s;
        lock (_gate)
        {
            if (!_saidas.Remove(sessionId, out s)) return;
            // Sem espectadores, não há buffer a alimentar nem motivo para manter o arquivo e o encoder abertos.
            if (_saidas.Count == 0) PararFonteLocked();
        }
        s.Removida = true;
        Tools.KillQuietly(s.Srt);
    }

    public int Espectadores { get { lock (_gate) return _saidas.Count; } }

    // ------------------------------------------------------------------ fonte (o ffmpeg que lê o arquivo)

    void IniciarEpocaLocked(double pos, string motivo)
    {
        PararFonteLocked();
        _epoca++;
        _epocaInicio = _maiorPos = pos; _epocaRelogio.Restart(); _fimDoArquivo = _fonteParou = _avisouFreio = false;
        Log.Info($"[filme] época {_epoca}: envio a partir de {pos:0.#} s ({motivo}), {_saidas.Count} espectador(es), {(_tocando ? "tocando" : "pausado")}.");
        // as saídas de quem já assiste são derrubadas: cada uma abre um listener novo para a conexão nova do espectador
        foreach (var s in _saidas.Values) Tools.KillQuietly(s.Srt);
        var args = Fonte.ArgsEnvio(Info, Perfil, pos, _audio);
        Process p;
        int ep = _epoca;
        var idade = Stopwatch.StartNew();
        Volatile.Write(ref _velocidade, double.NaN); _lento.Reset(); _avisouLento = false;
        lock (_amostrasFonte) _amostrasFonte.Clear(); // as amostras são do relógio de cada época
        try { p = Tools.Start(Tools.Ffmpeg, args, "ffmpeg-filme", redirectStdin: false, onStderr: l => LinhaFonte(l, ep, idade), binaryStdout: true); }
        catch (Exception e) { Log.Info($"[filme] o envio do filme não abriu o ffmpeg: {e.Message}"); _fonteParou = true; return; }
        _fonte = p;
        bool placa = args.Contains("-hwaccel");
        new Thread(() => LerFonte(p, ep, placa)) { IsBackground = true, Name = "filme-stream-fonte" }.Start();
        bool tocando = _tocando;
        Task.Run(() => Mudou?.Invoke(ep, pos, tocando));
    }

    void PararFonteLocked()
    {
        var p = _fonte; _fonte = null; // antes da limpeza: a leitura desta fonte confere _fonte sob _dist e não escreve no cache já limpo (a época nova só incrementa _epoca depois)
        _fonteParou = false;
        _alcancouEm = 0;
        _pedidos.Clear(); _pedidoAvisado = false; // época nova (ou nenhuma): os pedidos de recarga de antes não valem mais
        if (p != null) Tools.KillQuietly(p);
        lock (_dist)
        {
            _trecho.Zerar(); _avancouEm = Environment.TickCount64;
            foreach (var s in _saidas.Values) s.Inicio = double.NaN;
        }
    }

    /// <summary>
    /// Lê o mpegts do ffmpeg em pacotes inteiros de 188 bytes, guarda o trecho para quem conectar e reparte para as filas dos espectadores conectados, na mesma ordem.
    /// O ritmo é daqui: no máximo <see cref="RitmoAgora"/> s de filme por s (para caber no upload; uma rajada solta no SRT "live" vira pacote descartado por atraso) e
    /// nunca mais de <see cref="AdiantadoS"/> à frente da Sessão. Parar de ler segura o ffmpeg no pipe, sem matar a época.
    /// </summary>
    void LerFonte(Process p, int epoca, bool placa)
    {
        var buf = new byte[Chunk * 2];
        int resto = 0;
        long lidos = 0;
        double credito = RajadaS, ultimoPts = double.NaN;
        var relogio = Stopwatch.StartNew();
        try
        {
            var stdout = p.StandardOutput.BaseStream;
            int n;
            while (_epoca == epoca && !_fim)
            {
                // ritmo: o crédito (s de filme) enche a RitmoAgora por segundo, até a rajada
                double dt = relogio.Elapsed.TotalSeconds; relogio.Restart();
                double pos = Posicao, adiantado;
                lock (_dist) adiantado = _trecho.PtsMax - pos;
                credito = Math.Min(Math.Max(RajadaS, credito), credito + dt * RitmoAgora(adiantado));
                if (adiantado > AdiantadoS) { Interlocked.Exchange(ref _segurouEm, Environment.TickCount64); Thread.Sleep(100); continue; }
                if (credito <= 0) { Thread.Sleep(15); continue; }
                if ((n = stdout.Read(buf, resto, buf.Length - resto)) <= 0) break;
                lidos += n;
                int total = resto + n, inteiros = total / Ts * Ts;
                if (inteiros > 0)
                {
                    var pedaco = buf.AsSpan(0, inteiros).ToArray();
                    double pts;
                    List<string>? encheram;
                    lock (_dist)
                    {
                        if (_epoca != epoca || !ReferenceEquals(_fonte, p)) return;
                        encheram = Repartir(pedaco, pos);
                        pts = _trecho.PtsMax;
                    }
                    if (encheram != null) Log.Info($"[filme] [aviso] a fila de {string.Join(", ", encheram)} encheu (a rede não acompanha): continua no próximo quadro-chave.");
                    if (!double.IsNaN(pts)) { if (!double.IsNaN(ultimoPts) && pts > ultimoPts) credito -= pts - ultimoPts; ultimoPts = double.IsNaN(ultimoPts) ? pts : Math.Max(ultimoPts, pts); }
                }
                resto = total - inteiros;
                if (resto > 0) Buffer.BlockCopy(buf, inteiros, buf, 0, resto);
            }
        }
        catch (Exception e) when (!_fim && _epoca == epoca) { Log.Info($"[filme] a leitura do filme parou: {e.Message}"); }
        if (_fim || _epoca != epoca) return;
        if (lidos > 0)
        {
            // fim do arquivo (o ffmpeg sai com 0): tudo já foi mandado e qualquer ponto até o fim está guardado. Outro motivo: a próxima passada abre outra época
            string saida = SaidaDe(p);
            lock (_gate)
            {
                if (_epoca != epoca || !ReferenceEquals(_fonte, p)) return;
                if (saida == "0") { _fimDoArquivo = true; Log.Info($"[filme] o envio leu o filme até o fim (época {epoca})."); }
                else { _fonteParou = true; Log.Info($"[filme] [aviso] o ffmpeg do envio parou no meio (saída {saida}, época {epoca}); abrindo de novo no ponto do filme."); }
            }
            return;
        }
        if (!placa) { lock (_gate) if (_epoca == epoca && ReferenceEquals(_fonte, p)) _fonteParou = true; return; }
        // o ffmpeg saiu sem escrever nada usando a placa (driver ou placa sem suporte): tenta a mesma época pelo caminho seguinte, e as próximas já vão por ele
        lock (_gate)
        {
            if (_fim || _epoca != epoca || !ReferenceEquals(_fonte, p)) return;
            string? largou = RecuarDaPlaca();
            if (largou == null) return;
            Log.Info($"[filme] [aviso] o envio do filme não abriu {largou} (saída {SaidaDe(p)}); tentando o caminho seguinte.");
            IniciarEpocaLocked(_epocaInicio, $"sem {largou}");
        }
    }

    /// <summary>Conversão inteira na placa → só decodificar na placa → CPU. Devolve o que foi desligado (para o log), ou nulo se já está na CPU.</summary>
    static string? RecuarDaPlaca()
    {
        if (ConversaoPlaca.Ligada) { ConversaoPlaca.Ligada = false; return "convertendo na placa (Vulkan + AMF)"; }
        if (!Fonte.Placa) return null;
        Fonte.Placa = false;
        return "decodificando na placa de vídeo";
    }

    /// <summary>
    /// S de filme por s de relógio (<see cref="RegraDeEpoca.Ritmo"/>): o upload (com 30% de folga) dividido pelo fluxo de cada espectador, entre 1,1 e 2, e até 4 enquanto o envio
    /// ainda não está 2 s à frente da posição (alcançando, no começo de cada época). Na cópia direta que mal cabe, fica perto de 1,1 (cresce devagar, mas não estoura o upload).
    /// </summary>
    double RitmoAgora(double adiantado)
    {
        int n; lock (_gate) n = Math.Max(1, _saidas.Count);
        return RegraDeEpoca.Ritmo(UploadMbps, Fonte.MbpsDoFluxo(Info, Perfil), n, adiantado);
    }

    static string SaidaDe(Process p) { try { return p.WaitForExit(2000) ? p.ExitCode.ToString() : "?"; } catch { return "?"; } }

    /// <summary>Sob <c>_dist</c>: guarda o que a fonte leu e o põe na fila de cada espectador conectado. Devolve de quem a fila encheu (o log fica para fora da trava).</summary>
    List<string>? Repartir(byte[] lido, double pos)
    {
        double antes = _trecho.PtsMax;
        var pedacos = _trecho.Guardar(lido, pos);
        if (!_trecho.PtsMax.Equals(antes)) _avancouEm = Environment.TickCount64;
        List<string>? encheram = null;
        foreach (var s in _ativas)
        {
            foreach (var p in pedacos)
            {
                // quem conectou antes do primeiro quadro-chave começa a ter o que procurar daqui
                if (p.Chave && double.IsNaN(s.Inicio)) s.Inicio = p.Pts;
                if (!s.Fila!.Por(p)) (encheram ??= new()).Add(s.Link.PeerNick);
            }
        }
        return encheram;
    }

    // ------------------------------------------------------------------ uma saída por espectador

    /// <summary>
    /// ffmpeg copiando o mpegts para SRT (listener) na porta local do relay da ligação dele. Quando o player dele reconecta (época nova) ou fecha, o ffmpeg sai e um novo
    /// fica esperando. A senha vem do túnel dele: sem ela (túnel ainda não conectou) espera.
    /// A fila só é ligada quando ele CONECTA (<see cref="Conectou"/>): ligada antes, uma queda de rede a enchia de filme vencido (<see cref="TrechoDaEpoca"/>).
    /// </summary>
    void LacoSaida(Saida s)
    {
        int rapidas = 0;
        while (!_fim && !s.Removida)
        {
            string pass = s.Link.Tunnel.Passphrase;
            if (string.IsNullOrEmpty(pass)) { Thread.Sleep(300); continue; }
            int epoca = _epoca;
            int porta = LocalRelay.FreeUdpPort();
            s.Link.Relay.FixedTarget = new IPEndPoint(IPAddress.Loopback, porta);
            var aberto = Stopwatch.StartNew();
            FilaDoEspectador? fila = null;
            using var conectou = new ManualResetEventSlim();
            try
            {
                // caso de 11/11: o ffmpeg do SRT morria ao abrir ("Could not write header") e a época não tocava para ninguém; o log dele não vira evento
                // (é de ffmpeg), então a primeira linha de erro de cada abertura vira "falhou" no log do app, que sobe como evento "falha"
                int avisou = 0;
                void Linha(string l)
                {
                    if (Conectou(l)) { try { conectou.Set(); } catch (ObjectDisposedException) { } }
                    if ((l.Contains("Could not write header") || l.Contains("Error opening output")) && Interlocked.Exchange(ref avisou, 1) == 0)
                        Log.Info($"[filme] o envio do filme para {s.Link.PeerNick} falhou na época {epoca}: {Tools.ForLog(l.Length > 200 ? l[..200] : l)}");
                }
                var srt = Tools.Start(Tools.Ffmpeg, ArgsSrt(porta, pass), "ffmpeg-srt-filme", redirectStdin: true, onStderr: Linha);
                s.Srt = srt;
                bool Vale() => !_fim && !s.Removida && _epoca == epoca;
                while (Vale() && !srt.HasExited && !conectou.Wait(100)) { }
                if (Vale() && conectou.IsSet)
                {
                    fila = Anexar(s, epoca);
                    if (fila is { } f) new Thread(() => Escrever(f, srt)) { IsBackground = true, Name = "filme-stream-escrita" }.Start();
                    while (Vale() && !srt.WaitForExit(250)) { }
                }
            }
            catch (Exception e) { Log.Info($"[filme] o envio do filme para {s.Link.PeerNick} falhou: {e.Message}"); }
            lock (_dist) { s.Fila = null; _ativas.Remove(s); s.Inicio = double.NaN; }
            fila?.Fechar();
            Tools.KillQuietly(s.Srt);
            // troca de época não é queda do SRT: não conta como "rápida" (RegraDeEpoca.DepoisDaSaida) e a espera acorda quando a época muda
            (rapidas, int espera) = RegraDeEpoca.DepoisDaSaida(rapidas, _epoca == epoca, aberto.Elapsed.TotalSeconds);
            EsperarSaida(s, epoca, espera);
        }
    }

    /// <summary>Espera até <paramref name="ms"/>, mas acorda logo se a época mudou (o espectador vai reconectar), a saída foi removida ou o envio acabou.</summary>
    void EsperarSaida(Saida s, int epoca, int ms)
    {
        var t = Stopwatch.StartNew();
        while (t.ElapsedMilliseconds < ms && !_fim && !s.Removida && _epoca == epoca) Thread.Sleep(Math.Clamp((int)(ms - t.ElapsedMilliseconds), 1, 50));
    }

    /// <summary>
    /// O espectador conectou: o ffmpeg ouvinte só escreve o cabeçalho da saída ("Output #0") depois que alguém conecta no SRT, e até lá não precisa de nenhum byte de entrada
    /// (medido em 2026-12-21: ouvinte aberto há 4 s sem linha nenhuma da saída, e ela aparece na conexão).
    /// </summary>
    static bool Conectou(string linha) => linha.Contains("Output #0", StringComparison.Ordinal);

    /// <summary>Liga o espectador que conectou ao distribuidor: primeiro o trecho desde o último quadro-chave antes da posição, depois o que a fonte for lendo. Nulo se a época já é outra.</summary>
    FilaDoEspectador? Anexar(Saida s, int epoca)
    {
        double pos = Posicao; // antes do _dist: pega o _gate
        FilaDoEspectador fila;
        double inicio;
        lock (_dist)
        {
            if (_epoca != epoca) return null;
            (var trecho, inicio, int urgentes) = _trecho.Desde(pos);
            fila = new FilaDoEspectador(trecho, bytesUrgentes: urgentes);
            s.Inicio = inicio; s.Fila = fila; _ativas.Add(s);
        }
        var (mbpsUrgente, _) = Ritmos();
        Log.Info($"[filme] {s.Link.PeerNick} conectou no envio (época {epoca}): começa em {(double.IsNaN(inicio) ? "um quadro-chave que ainda vem" : $"{inicio:0.#} s")}, Sessão em {pos:0.#} s, {fila.BytesDoTrecho / 1e6:0.0} MB guardados, {fila.BytesUrgentes / 1e6:0.0} MB urgentes a {mbpsUrgente:0.#} Mbps.");
        return fila;
    }

    /// <summary>Os ritmos deste momento (parte urgente e resto). Sem trava na mão: pega o <c>_gate</c> e depois o <c>_dist</c>, um de cada vez.</summary>
    (double Urgente, double Resto) Ritmos()
    {
        double upload = UploadMbps, fluxo = Fonte.MbpsDoFluxo(Info, Perfil);
        int n = Espectadores, u = 0;
        lock (_dist) foreach (var s in _ativas) if (s.Fila!.NaUrgencia) u++;
        return (FilaDoEspectador.RitmoUrgente(upload, fluxo, n, u), FilaDoEspectador.RitmoDoTrecho(upload, fluxo, n));
    }

    void Escrever(FilaDoEspectador fila, Process srt)
    {
        try
        {
            var stdin = srt.StandardInput.BaseStream;
            var relogio = Stopwatch.StartNew();
            while (fila.Proximo() is { } pedaco)
            {
                stdin.Write(pedaco, 0, pedaco.Length); stdin.Flush();
                Interlocked.Add(ref _bytes, pedaco.Length);
                if (fila.EmDia) continue; // o ritmo já é o da fonte: nada a calcular
                var (urgente, resto) = Ritmos(); // a cada pedaço: quantos estão na parte urgente muda durante o envio
                int espera = fila.Mandou(pedaco.Length, relogio.Elapsed.TotalSeconds, urgente, resto);
                if (espera > 0) fila.Esperar(espera);
            }
        }
        catch { /* o ffmpeg do SRT saiu (o espectador fechou ou a época mudou): o laço abre outro */ }
    }

    /// <summary>
    /// O ffmpeg do SRT só REPASSA os bytes do mpegts (<c>-f data</c>), sem abrir o mpegts. Caso de 11/11: ele lia o mpegts com uma sonda de 100 KB / 0,1 s, e quando o
    /// primeiro pacote de áudio (E-AC-3 ou AAC) vinha depois disso morria com "Could not find codec parameters", "sample rate not set" e "Could not write header", e a época
    /// não tocava. Aumentar a sonda não serve: no mpegts o ffmpeg lê até o teto mesmo depois de achar tudo (faixas podem aparecer no meio), e com o <c>-re</c> da fonte
    /// 3 s de sonda viraram 3,4 s a mais por época no teste local. O <c>-fflags +nobuffer</c> de antes ainda DESCARTAVA os pacotes lidos na sonda, então a época perdia
    /// o começo do quadro-chave guardado ("non-existing PPS 0 referenced"). Repassando, o primeiro byte sai na hora e nada se perde; quem lê o mpegts é o mpv.
    /// Pacotes de 1316 bytes (7 de 188, o pkt_size do SRT): o que chega no pipe já começa num pacote TS inteiro, então cada mensagem do SRT leva pacotes TS inteiros.
    /// </summary>
    /// <remarks><c>level+info</c>: a linha de quando o espectador conecta é [info] (<see cref="Conectou"/>); o Tools não leva linhas [info] para o log.</remarks>
    static List<string> ArgsSrt(int porta, string pass)
    {
        Tools.PassphraseHint = pass;
        return new List<string> { "-hide_banner", "-loglevel", "level+info", "-nostats", "-f", "data", "-raw_packet_size", "1316", "-i", "pipe:0",
            "-map", "0", "-c", "copy", "-f", "data", "-flush_packets", "1",
            $"srt://127.0.0.1:{porta}?mode=listener&latency={LatenciaMs * 1000L}&passphrase={pass}&pbkeylen=16&transtype=live&pkt_size=1316" };
    }

    /// <summary>O endereço que o mpv de quem assiste abre: a porta local do relay da ligação dele (o túnel leva até o anfitrião).</summary>
    public static string UrlDoEspectador(PeerLink link) =>
        $"srt://127.0.0.1:{link.Relay.Port}?mode=caller&latency={LatenciaMs * 1000L}&passphrase={link.Tunnel.Passphrase}&pbkeylen=16&transtype=live&connect_timeout=10000";

    public void Dispose()
    {
        List<Saida> todas;
        lock (_gate) { _fim = true; todas = _saidas.Values.ToList(); _saidas.Clear(); _tocando = false; PararFonteLocked(); }
        foreach (var s in todas) { s.Removida = true; Tools.KillQuietly(s.Srt); }
    }
}

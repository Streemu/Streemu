using System.Text.Json.Nodes;

namespace Streemu.Telemetria;

/// <summary>De onde sai a leitura de um player de quem assiste. Funções, não o <c>Viewer</c>: a série não depende do player para ser testada e quem a alimenta só entrega referências.</summary>
/// <param name="Ligacao">O mesmo identificador da ligação que <c>sincronia-N.ndjson</c> e <c>rede.ndjson</c> usam.</param>
/// <param name="Amigo">Já pseudônimo (<c>amigo-N</c>); nunca o nome.</param>
/// <param name="Snapshot">O <c>PlaybackSnapshot()</c> do viewer (seguro entre threads: leituras voláteis e o lock do <c>ViewerSync</c>).</param>
/// <param name="Hz">Taxa do monitor onde o player está (sem WMI). Só é chamada quando o cache de 30 s venceu. Nulo = não deu para ler AGORA (janela sem handle, por
/// exemplo): não fixa o cache e a leitura é tentada de novo no segundo seguinte.</param>
public sealed record FontePlayer(string Ligacao, string? Amigo, string? Transmissao, Func<bool> Ativo, Func<JsonObject> Snapshot, Func<int?> Hz);

/// <summary>
/// Série por segundo do player em <c>player-N.ndjson</c> (um por live, <see cref="SessaoLocal.ArquivoPlayer"/>): só de quem assiste (<c>papel:"assiste"</c>, um por
/// player). Quem transmite não tem espelho aqui: os mesmos números já estão no <c>quadros-N.csv</c>, que só sobe com disparo. Motivo (live de 2026-12-08): o mpv de quem
/// assistia ficou ~17 min a ~9 fps, descartando ~81 quadros/s, com a rede limpa, e a telemetria só tinha uma linha de texto a cada 10 s com o acumulado.
/// NÃO É SÉRIE DO GRAVADOR (decisão de 2026-12-09, spec 018 5.3/N10; <see cref="SessaoLocal.EhPlayer"/>): sobe pelo envio normal, por cursor, como o <c>rede.ndjson</c>,
/// no Ligado e no Anônimo (só <c>amigo-N</c>, nada identifica); no Desligado fica só no PC; com "só enviar a série quando eu marcar" é segurado como as séries
/// (<see cref="SessaoLocal.SerieAgora"/>, decisão gravada na sessão: não solta ao desligar a opção) e só a marcação o libera. Também vai nos disparos e na marcação do Desligado (<c>ArquivosDaLive</c>). O <c>live_resumo</c> por minuto (<c>descartes</c>, <c>hz_monitor</c>,
/// <c>zerou_contador</c>), que a <c>MainForm</c> alimenta com o mesmo <see cref="DescartesDoPlayer"/> e com <see cref="HzDe"/>.
/// <para>
/// Nada aqui roda na thread da tela nem na do player: a leitura é de um <see cref="System.Threading.Timer"/> próprio (1 s, prioridade do pool); a interface só
/// publica (<see cref="Fontes"/>) a lista de referências, e a linha do host nasce na thread da captura que já chamava a <see cref="SerieQuadros"/> (um
/// objeto pequeno e um <c>lock</c>). O disco é do <see cref="Gravador"/> (fila, thread própria). Qualquer exceção é contada em <see cref="Descartadas"/> e engolida.
/// </para>
/// <para>
/// Campos do <c>assiste</c> (ausente = não medido; <c>hora_utc</c> e <c>papel</c> como em <c>sincronia-N.ndjson</c>): hora_utc, papel, ligacao, amigo, transmissao, player (mpv|ffplay), av_ms, descartes_s (delta do contador de exibição),
/// descartes_dec_s (idem do decodificador), descartes_total (desde que a série viu o player, atravessando reinícios), zerou_contador (quantas quedas do acumulado;
/// só quando &gt; 0), fps_container, vf_fps, quadros_mostrados_s, hz_monitor, gpu_3d_pct, gpu_dec_pct. <c>vf_fps</c> (estimated-vf-fps do mpv, inteiro arredondado) e
/// <c>quadros_mostrados_s</c> (vf_fps menos os descartes/s da exibição) vêm do <c>PlaybackSnapshot</c> do caminho mpv/Direct3D; lidos de forma tolerante: sem a chave (ffplay, ou
/// um build sem ela) o campo é nulo e some da linha.
/// </para>
/// </summary>
public sealed class SeriePlayer : IDisposable
{
    /// <summary>Quanto fica na memória antes de ir para a fila do disco: não deixa 9 s só na memória como a <see cref="SerieQuadros"/>.</summary>
    public static readonly TimeSpan Flush = TimeSpan.FromSeconds(3);
    /// <summary>Teto de linhas esperando o flush (3 s de 1 player são 3; passar de 600 é bug ou disco parado): o resto é descartado e contado.</summary>
    public const int MaxPendentes = 600;
    public static readonly TimeSpan CacheHz = TimeSpan.FromSeconds(30);
    /// <summary>
    /// Quanto o player pode ficar ausente antes de a série esquecer o estado dele. <c>Viewer.Reopen</c> deixa <c>Running</c> falso por ≥ 1,2 s e o contador do mpv
    /// volta a zero: com a carência a volta conta como reinício do contador (<c>zerou_contador</c>) em vez de uma série nova com o total zerado.
    /// </summary>
    public static readonly TimeSpan Carencia = TimeSpan.FromSeconds(10);

    sealed class Estado
    {
        public readonly DescartesDoPlayer Exibicao = new(), Decodificador = new();
        public bool HzLido; public long HzEm; public int? Hz;
        public long AusenteDesde = -1; // -1 = presente
        public int Quedas; // amostras em que o contador (exibição OU decodificador) caiu: uma reabertura conta 1, não 2
    }

    readonly SessaoLocal _sessao;
    readonly Func<long> _agoraMs;
    readonly object _g = new();
    readonly object _gravacao = new(); // um por vez no disco: Fechar() (thread do Stopped) e o timer não invertem a ordem dos lotes
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _hz = new(); // o que a tela lê (HzDe): só um int, nunca P/Invoke
    readonly List<(string Arquivo, string Linha)> _pendentes = new();
    long _primeiraPendenteMs;
    long _descartadas;
    readonly Dictionary<string, Estado> _estados = new();
    volatile FontePlayer[] _fontes = Array.Empty<FontePlayer>();
    volatile UsoGpu? _gpu;
    readonly System.Threading.Timer? _timer;
    int _rodando;
    volatile bool _parando; // Dispose começou: o timer não abre amostra nova
    volatile bool _fechado;  // depois de esperar a amostra em andamento: nada mais entra na fila

    /// <param name="comTimer">Falso nos testes: eles chamam <see cref="Amostrar"/> à mão com o relógio que quiserem.</param>
    public SeriePlayer(SessaoLocal sessao, bool comTimer = true, Func<long>? agoraMs = null)
    {
        _sessao = sessao;
        _agoraMs = agoraMs ?? (() => Environment.TickCount64);
        if (comTimer) _timer = new System.Threading.Timer(_ => Amostrar(), null, 1000, 1000);
    }

    /// <summary>Linhas que não foram para a fila por excesso (ou por erro). Testes e diagnóstico.</summary>
    public long Descartadas => Interlocked.Read(ref _descartadas);

    /// <summary>
    /// O Hz do monitor do player da ligação (o último lido pelo timer), ou nulo. A thread da tela só lê um número em cache: quem chama o Windows é o timer.
    /// </summary>
    public int? HzDe(string ligacao) => _hz.TryGetValue(ligacao, out var h) ? h : null;

    /// <summary>Os players de quem assiste, publicados pela interface (uma troca de referência; nada de coleção compartilhada).</summary>
    public void Fontes(FontePlayer[] fontes, UsoGpu? gpu) { _fontes = fontes; _gpu = gpu; }

    /// <summary>Uma amostra de cada player ativo e o flush se venceu. Chamado pelo timer (ou pelo teste). Nunca lança nem roda duas vezes ao mesmo tempo.</summary>
    public void Amostrar()
    {
        if (_parando || Interlocked.Exchange(ref _rodando, 1) == 1) return;
        try
        {
            var fontes = _fontes;
            var gpu = _gpu?.Agora;
            var vistas = new HashSet<string>();
            long agora = _agoraMs();
            foreach (var f in fontes)
            {
                try
                {
                    if (!f.Ativo()) continue;
                    vistas.Add(f.Ligacao);
                    Estado e;
                    lock (_g)
                    {
                        if (!_estados.TryGetValue(f.Ligacao, out e!)) _estados[f.Ligacao] = e = new Estado();
                        if (e.AusenteDesde >= 0) e.HzLido = false; // voltou de uma reabertura: a janela pode estar noutro monitor, relê o Hz
                        e.AusenteDesde = -1;
                    }
                    Adicionar(AmostrarPlayer(f, e, gpu, agora));
                }
                catch { Interlocked.Increment(ref _descartadas); }
            }
            bool acabou = false;
            lock (_g)
                foreach (var k in _estados.Keys.Where(k => !vistas.Contains(k)).ToList())
                {
                    var e = _estados[k];
                    if (e.AusenteDesde < 0) { e.AusenteDesde = agora; acabou = true; } // o player parou: o resto do que ele gravou sai já
                    if (agora - e.AusenteDesde >= Carencia.TotalMilliseconds) { _estados.Remove(k); _hz.TryRemove(k, out _); } // sumiu de vez: a volta é uma série nova
                }
            Descarregar(forcar: acabou);
        }
        catch { Interlocked.Increment(ref _descartadas); }
        finally { Volatile.Write(ref _rodando, 0); }
    }

    /// <summary>Monta a linha do player (só toca no estado dele).</summary>
    JsonObject AmostrarPlayer(FontePlayer f, Estado e, UsoGpu.Amostra? gpu, long agoraMs)
    {
        var s = f.Snapshot();
        bool mpv = s.ContainsKey("quadros_descartados_exibicao");
        long? exib = Num(s[mpv ? "quadros_descartados_exibicao" : "quadros_descartados"]), dec = Num(s["quadros_descartados_decodificador"]);
        int zerouAntes = e.Exibicao.Zerou + e.Decodificador.Zerou;
        long? dExib = e.Exibicao.Delta(exib), dDec = e.Decodificador.Delta(dec);
        if (e.Exibicao.Zerou + e.Decodificador.Zerou > zerouAntes) e.Quedas++;
        if (!e.HzLido || agoraMs - e.HzEm >= CacheHz.TotalMilliseconds)
        {
            int? hz = null;
            try { hz = f.Hz(); } catch { }
            if (hz != null) { e.HzLido = true; e.HzEm = agoraMs; e.Hz = hz; _hz[f.Ligacao] = hz.Value; } // sem leitura (janela ainda sem handle): tenta de novo no próximo segundo
        }
        var o = Base("assiste");
        o["ligacao"] = f.Ligacao; o["amigo"] = f.Amigo; o["transmissao"] = f.Transmissao;
        o["player"] = mpv ? "mpv" : "ffplay";
        o["av_ms"] = ResumoLive.Inteiro(s["audio_menos_video_ms"]);
        o["descartes_s"] = dExib; o["descartes_dec_s"] = dDec;
        if (exib != null) o["descartes_total"] = e.Exibicao.Total;
        if (e.Quedas > 0) o["zerou_contador"] = e.Quedas;
        o["fps_container"] = ResumoLive.Inteiro(s["fps_container"]); // só vem quando > 0 (o container-fps do mpv chega 0 em live SRT/MPEG-TS)
        o["vf_fps"] = ResumoLive.Inteiro(s["vf_fps"]); o["quadros_mostrados_s"] = ResumoLive.Inteiro(s["quadros_mostrados_s"]); // ausentes no ffplay: nulos e podados
        o["hz_monitor"] = e.Hz;
        o["gpu_3d_pct"] = gpu?.Total3d; o["gpu_dec_pct"] = gpu?.Decoder;
        return Podar(o);
    }

    static long? Num(JsonNode? n) => ResumoLive.Inteiro(n);

    JsonObject Base(string papel) => new() { ["hora_utc"] = DateTime.UtcNow.ToString("O"), ["papel"] = papel };

    /// <summary>Tira os campos nulos: ausente = não medido (a linha fica ~40% menor e quem lê o JSON vê a mesma coisa).</summary>
    static JsonObject Podar(JsonObject o)
    {
        foreach (var k in o.Where(p => p.Value == null).Select(p => p.Key).ToList()) o.Remove(k);
        return o;
    }

    void Adicionar(JsonObject o)
    {
        string arquivo = _sessao.ArquivoPlayer, linha = o.ToJsonString();
        lock (_g)
        {
            if (_fechado) return; // depois do Dispose nada mais entra: o último descarregamento já levou o que havia
            if (_pendentes.Count >= MaxPendentes) { Interlocked.Increment(ref _descartadas); return; }
            if (_pendentes.Count == 0) _primeiraPendenteMs = _agoraMs();
            _pendentes.Add((arquivo, linha));
        }
    }

    /// <summary>Entrega à fila do disco o que está pendente se já passou o flush (ou se <paramref name="forcar"/>: fim da live, fim do app).</summary>
    public void Descarregar(bool forcar = true)
    {
        lock (_gravacao) // antes de tirar o lote: quem tirou primeiro grava primeiro
        {
            List<(string Arquivo, string Linha)> lote;
            lock (_g)
            {
                if (_pendentes.Count == 0 || (!forcar && _agoraMs() - _primeiraPendenteMs < Flush.TotalMilliseconds)) return;
                lote = new List<(string, string)>(_pendentes);
                _pendentes.Clear();
            }
            try
            {
                // por arquivo, na ordem: a live pode ter virado no meio do lote
                // SerieAgora ANTES do primeiro byte: com "só quando eu marcar" ligado ela grava a trava (SeguraPlayer) na sessão aqui, mesmo que o envio nunca chegue a montar o
                // arquivo (Aguardando, sem credencial, Anônimo sem nomes); senão a abertura seguinte, sem a opção na mão, soltaria o player-N inteiro. O Salvar é do timer, fora da tela.
                foreach (var g in lote.GroupBy(x => x.Arquivo)) { _sessao.SerieAgora(g.Key); _sessao.Acrescentar(g.Key, string.Join("\n", g.Select(x => x.Linha))); }
            }
            catch { Interlocked.Add(ref _descartadas, lote.Count); }
        }
    }

    /// <summary>Fim da live de quem transmite ou de uma ligação: o que ficou na memória segue para o disco.</summary>
    public void Fechar() => Descarregar(forcar: true);

    public void Dispose()
    {
        _parando = true; // o timer não começa outra amostra; a que está rodando termina e a linha dela ainda entra
        // Dispose simples, sem WaitHandle: o evento do Dispose(WaitHandle) seria sinalizado no fim do callback, e se a espera estourasse e o evento já estivesse
        // fechado o ThreadPool lançaria sem tratamento e derrubaria o app. Quem espera a amostra em andamento é o _rodando (teto de 500 ms).
        try { _timer?.Dispose(); } catch { }
        for (int i = 0; i < 50 && Volatile.Read(ref _rodando) == 1; i++) Thread.Sleep(10); // a amostra do timer ou a chamada à mão (teste): até 500 ms
        _fechado = true; // daqui em diante o Adicionar ignora (e, no lock dele, o Descarregar abaixo vê tudo o que entrou antes)
        Descarregar(forcar: true);
    }
}

using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Streemu.Media;

/// <summary>
/// A dívida do relógio do áudio ainda pode ser paga? Reancorar descarta o tempo atrasado: feito no meio da live, o PTS do áudio fica para sempre atrás do vídeo, o
/// ffmpeg segura o vídeo e o cfr repete quadros (a live cai para 0 a 4 quadros reais/s). Mas o ffmpeg que demorou a abrir conta o áudio a partir daí e só aceita em tempo
/// real: a dívida dele nunca é paga e sem reancorar o som vira silêncio. O que separa os dois é o que acontece com a dívida DEPOIS de o sink voltar a aceitar, não há
/// quanto tempo ela existe. Regra pura (relógio por parâmetro): uma chamada por volta do pacer, e uma volta é uma escrita aceita.
/// </summary>
sealed class CobrancaDaDivida
{
    /// <summary>Dívida a partir da qual se cobra; abaixo disso está tudo bem e a conta recomeça.</summary>
    public const long DividaMinimaMs = 500;
    public const double JanelaSegundos = 1.0;
    /// <summary>Uma escrita presa por vários segundos conta como uma só: a janela não fecha nela, e o sink ganha a chance de pagar quando volta.</summary>
    public const int EscritasDaJanela = 10;
    /// <summary>Pisos seguidos até esta distância: o sink aceita exatamente em tempo real.</summary>
    public const long ParadaMs = 100;
    /// <summary>Teto de janelas sem a dívida baixar de <see cref="DividaMinimaMs"/>: reancora assim mesmo, para o som nunca ficar mudo de vez.</summary>
    public const int MaximoDeJanelas = 8;

    /// <summary>Dívida que salta isto entre duas voltas = outra escrita presa: o piso de antes dela não se compara com o de depois.</summary>
    public const long SaltoMs = 250;

    double _inicio = -1;
    int _escritas, _janelas, _escritasDoTeto;
    long _piso, _pisoAnterior = -1, _ultima;

    public void Zerar() { _inicio = -1; _janelas = 0; _pisoAnterior = -1; }

    /// <summary>Devolve true quando a dívida é impagável e o relógio deve ser reancorado (a conta recomeça).</summary>
    public bool Impagavel(double agoraS, long dividaMs)
    {
        if (dividaMs < DividaMinimaMs) { Zerar(); return false; }
        long antes = _ultima; _ultima = dividaMs;
        if (_inicio < 0) { _escritasDoTeto = 0; Abrir(agoraS, dividaMs); return false; }
        _escritas++; _escritasDoTeto++;
        if (dividaMs - antes >= SaltoMs)
        {
            // Outra parada no meio: recomeça a comparação, senão um sink que paga a ~2,6x passa, por coincidência, pelo piso de antes da parada. O recomeço conta no
            // teto, senão um sink em tempo real que trava a toda hora nunca fecharia janela e o som ficaria mudo. Só conta com escritas suficientes desde a última
            // conta: num PC saturado em que TODA escrita demora 300 ms, oito saltos seguidos não são oito janelas.
            _pisoAnterior = -1;
            bool conta = _escritasDoTeto >= EscritasDaJanela;
            if (conta) { _escritasDoTeto = 0; if (++_janelas >= MaximoDeJanelas) { Zerar(); return true; } }
            Abrir(agoraS, dividaMs);
            return false;
        }
        // o piso, e não a última amostra: um sink em tempo real com travadinhas de ~150 ms oscila, mas volta sempre ao mesmo piso
        _piso = Math.Min(_piso, dividaMs);
        if (agoraS - _inicio < JanelaSegundos || _escritas < EscritasDaJanela) return false;
        // piso que caiu: está pagando. Piso que subiu: o PC está saturado e o sink passa fome, não está preso ao tempo real.
        bool parada = _pisoAnterior >= 0 && Math.Abs(_piso - _pisoAnterior) <= ParadaMs;
        if (parada || ++_janelas >= MaximoDeJanelas) { Zerar(); return true; }
        _pisoAnterior = _piso; _escritasDoTeto = 0;
        Abrir(agoraS, dividaMs);
        return false;
    }

    void Abrir(double agoraS, long dividaMs) { _inicio = agoraS; _escritas = 0; _piso = dividaMs; }
}

/// <summary>Relógio do PCM separado do dispositivo, para exercitar bloqueios e trocas reais de pipe sem capturar áudio do usuário.</summary>
sealed class LiveAudioPacer : IDisposable
{
    sealed record Destination(Stream Stream, int Epoch);
    readonly LiveAudioBuffer _buffer = new(AudioPump.BytesPerSecond / 2, AudioPump.BlockAlign);
    readonly Thread _thread;
    volatile bool _stopped;
    Destination? _destination;
    int _epoch;
    // Dívida atual com a época do destino que a mediu nos 32 bits de cima: quem lê só a considera se a época ainda é a atual. Zerar em Attach não bastava: a thread do
    // pacer pode estar entre medir e gravar quando o destino troca, e gravaria a dívida do destino antigo por cima do zero.
    long _debt;
    // Quando (Stopwatch) começou a escrita em andamento, 0 = nenhuma. A dívida só é gravada ENTRE escritas: com uma escrita presa ela repete o último valor por minutos
    // (live local com carga, 2026-12-10: "4017 ms por 35 s" é, muito provavelmente, isso; o mesmo retrato também aparece sem destino ligado, então confira pipe_ligado e epoca),
    // e pior_escrita_ms só conta as escritas terminadas.
    long _writeStart;
    long _maxDebtMs, _maxWriteMs, _blocked, _failures, _catchups;
    long _queueTrims, _reanchors, _perdas;
    int _perdidoNaEpoca; // época do destino que perdeu tempo no meio da live (0 = nenhuma; a primeira época é 1)

    public LiveAudioPacer()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "audio-pacer", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    public void Push(ReadOnlySpan<byte> pcm) => _buffer.Push(pcm);

    public void Attach(Stream? stream)
    {
        _buffer.Clear();
        int epoch = Interlocked.Increment(ref _epoch);
        Interlocked.Exchange(ref _destination, stream == null ? null : new Destination(stream, epoch));
    }

    /// <summary>
    /// O relógio perdeu tempo no meio da live com o destino ATUAL? Devolve true uma vez. Só reabrir o ffmpeg realinha áudio e vídeo. A reancoragem da abertura não
    /// conta: o ffmpeg ainda não tinha começado a contar o som, então nada ficou para trás (e a captura nova teria a mesma, reabrindo em laço). A época guardada
    /// impede que a perda do ffmpeg antigo peça a reabertura do novo.
    /// </summary>
    public bool TirarRelogioPerdido()
    {
        int epoca = Interlocked.Exchange(ref _perdidoNaEpoca, 0);
        return epoca != 0 && epoca == Volatile.Read(ref _epoch);
    }

    void SetDebt(int epoch, long ms) => Interlocked.Exchange(ref _debt, ((long)epoch << 32) | (uint)Math.Min(ms, uint.MaxValue));

    /// <summary>
    /// Há quanto tempo a escrita atual está em curso (0 = nenhuma). Se o destino trocou com o pacer ainda preso na escrita do antigo, ela aparece: é o pacer que está preso
    /// nela, e o destino novo não recebe nada até ela acabar.
    /// </summary>
    long WriteInProgressMs()
    {
        long start = Volatile.Read(ref _writeStart);
        return start == 0 ? 0 : (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    public JsonObject Snapshot()
    {
        long debt = Interlocked.Read(ref _debt);
        long atraso = (int)(debt >> 32) == Volatile.Read(ref _epoch) ? debt & uint.MaxValue : 0; // dívida de destino que já saiu não é a deste
        var c = _buffer.Counts;
        return new JsonObject
        {
            ["epoca"] = Volatile.Read(ref _epoch), ["pipe_ligado"] = Volatile.Read(ref _destination) != null,
            ["fila_ms"] = c.Queued * 1000L / AudioPump.BytesPerSecond,
            ["descartado_ms"] = c.Dropped * 1000L / AudioPump.BytesPerSecond,
            ["silencio_inserido_ms"] = c.Silence * 1000L / AudioPump.BytesPerSecond,
            ["atraso_pacer_ms"] = atraso, ["pior_atraso_pacer_ms"] = Interlocked.Read(ref _maxDebtMs),
            ["pior_escrita_ms"] = Interlocked.Read(ref _maxWriteMs), ["escrita_em_curso_ms"] = WriteInProgressMs(), ["escritas_bloqueadas"] = Interlocked.Read(ref _blocked),
            ["falhas_escrita"] = Interlocked.Read(ref _failures), ["retomadas_apos_bloqueio"] = Interlocked.Read(ref _catchups),
            ["correcoes_fila_persistente"] = Interlocked.Read(ref _queueTrims),
            ["relogio_reancorado"] = Interlocked.Read(ref _reanchors),
            ["relogio_perdido"] = Interlocked.Read(ref _perdas), // das reancoragens, as do meio da live (as outras são da abertura do ffmpeg)
        };
    }

    void Run()
    {
        var chunk = new byte[AudioPump.BytesPerSecond / 50];
        Destination? active = null;
        long written = 0;
        bool behind = false;
        long queueHighAt = 0, lastTrim = 0;
        var cobranca = new CobrancaDaDivida();
        // este destino já esteve em dia depois da abertura: a partir daí, reancorar é perder tempo que o ffmpeg já contava
        bool emDia = false;
        // Início do relógio deste destino: o fim da PRIMEIRA escrita aceita (0 = ainda não aceitou nada). Um ffmpeg novo
        // só lê o stdin depois de abrir ddagrab/nvenc (~1,5 s) ou a imagem da pausa (~7 s) e conta o tempo do áudio a
        // partir do 1º byte que lê; contar desde o Attach virava dívida que o ffmpeg, preso ao tempo real, nunca deixava pagar.
        long origin = 0;
        while (!_stopped)
        {
            Thread.Sleep(5);
            var target = Volatile.Read(ref _destination);
            if (target == null) { active = null; continue; }
            if (!ReferenceEquals(target, active)) { active = target; written = 0; behind = false; queueHighAt = 0; cobranca.Zerar(); emDia = false; origin = 0; }
            // Lotes limitados: uma parada longa não monopoliza um núcleo nem perde segundos do relógio do áudio.
            for (int batch = 0; batch < 50 && !_stopped && ReferenceEquals(target, Volatile.Read(ref _destination)); batch++)
            {
                long debt, ms = 0;
                if (origin == 0) debt = chunk.Length; // primeira escrita: sem relógio ainda, só entrega o som mais recente
                else
                {
                    double desdeOrigem = Stopwatch.GetElapsedTime(origin).TotalSeconds;
                    long due = (long)(desdeOrigem * AudioPump.BytesPerSecond) & ~(long)(AudioPump.BlockAlign - 1);
                    debt = Math.Max(0, due - written);
                    ms = debt * 1000 / AudioPump.BytesPerSecond;
                    SetDebt(target.Epoch, ms); Max(ref _maxDebtMs, ms);
                    if (ms >= 100) behind = true;
                    else if (behind) { Interlocked.Increment(ref _catchups); behind = false; }
                    // 3 s: a abertura lenta (~1,5 s) já teria surgido como dívida. O limite é o da cobrança, não os 100 ms: um ffmpeg que abriu 300 ms depois da
                    // 1ª escrita fica com 300 ms estáveis a live inteira, e a perda dele no meio da live também tem que pedir reabertura
                    if (ms < CobrancaDaDivida.DividaMinimaMs && desdeOrigem >= 3) emDia = true;
                    // Rede de segurança: o ffmpeg dita o ritmo e a dívida não baixa. Um sink que só aceita em tempo real nunca
                    // paga dívida; sem isto o buffer devolve silêncio para sempre. Antes bastava a dívida durar 1,5 s: duas escritas
                    // presas em seguida (700 ms + 1,8 s) reancoravam no instante em que o ffmpeg voltava, sem deixá-lo pagar.
                    // Não zera em escrita lenta: no campo (2026-11-17) o ffmpeg preso bloqueava ~3 escritas/s e a re-ancoragem
                    // nunca dispararia (o piso da janela não vê essas travadinhas).
                    if (cobranca.Impagavel(Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency, ms))
                    {
                        Interlocked.Increment(ref _reanchors);
                        // a época antes do contador: quem vê relogio_perdido subir já encontra o pedido guardado
                        if (emDia) { Interlocked.Exchange(ref _perdidoNaEpoca, target.Epoch); Interlocked.Increment(ref _perdas); }
                        origin = Stopwatch.GetTimestamp(); written = 0; behind = false;
                        SetDebt(target.Epoch, 0);
                        break;
                    }
                }
                if (debt < chunk.Length) break;
                // Fila persistentemente cheia pode atrasar o CONTEÚDO sem afastar os PTS. Não usar QPC de driver para decidir.
                // Só age com o pacer em dia, após 3 s acima de 250 ms; nenhuma espera ou mudança no PCM saudável.
                long now = Stopwatch.GetTimestamp();
                bool queued = ms < 100 && _buffer.Counts.Queued >= AudioPump.BytesPerSecond / 4;
                if (!queued) queueHighAt = 0;
                else if (queueHighAt == 0) queueHighAt = now;
                else if (Stopwatch.GetElapsedTime(queueHighAt, now).TotalSeconds >= 3
                    && (lastTrim == 0 || Stopwatch.GetElapsedTime(lastTrim, now).TotalSeconds >= 30))
                {
                    if (_buffer.KeepNewest(AudioPump.BytesPerSecond * 80 / 1000) > 0) Interlocked.Increment(ref _queueTrims);
                    lastTrim = now; queueHighAt = 0;
                }
                _buffer.Read(chunk, origin == 0 ? 0 : debt);
                if (!ReferenceEquals(target, Volatile.Read(ref _destination))) break;
                long started = Stopwatch.GetTimestamp();
                Volatile.Write(ref _writeStart, started);
                try { target.Stream.Write(chunk); target.Stream.Flush(); Volatile.Write(ref _writeStart, 0); }
                catch
                {
                    Volatile.Write(ref _writeStart, 0);
                    Interlocked.Increment(ref _failures);
                    // A escrita do processo antigo pode falhar DEPOIS de Attach(novo). Não desligar o destino novo.
                    Interlocked.CompareExchange(ref _destination, null, target);
                    break;
                }
                long writeMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                Max(ref _maxWriteMs, writeMs);
                if (writeMs >= 100) Interlocked.Increment(ref _blocked);
                if (origin == 0)
                {
                    origin = Stopwatch.GetTimestamp(); written = chunk.Length;
                    // Durante a espera a fila encheu com som que o ffmpeg ainda não podia ler; ficar com 0,5 s de som velho
                    // só atrasaria o áudio em relação ao vídeo ao vivo. Guarda o recente (a mesma poda da fila persistente).
                    if (writeMs >= 100) _buffer.KeepNewest(AudioPump.BytesPerSecond * 80 / 1000);
                    continue;
                }
                written += chunk.Length;
            }
        }
    }

    static void Max(ref long location, long value)
    {
        long before;
        do { before = Interlocked.Read(ref location); if (before >= value) return; }
        while (Interlocked.CompareExchange(ref location, value, before) != before);
    }

    public void Dispose()
    {
        _stopped = true; Interlocked.Exchange(ref _destination, null);
        if (Thread.CurrentThread != _thread) _thread.Join(1000);
    }
}

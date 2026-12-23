namespace Streemu.Filme;

/// <summary>Um pedaço do mpegts da época, em pacotes inteiros. <see cref="Chave"/>: começa num quadro-chave do vídeo, com o carimbo <see cref="Pts"/>.</summary>
internal readonly record struct PedacoTs(byte[] Dados, bool Chave, double Pts = double.NaN);

/// <summary>
/// O que o envio do filme guarda da época para quem conecta (spec 011, T2): tudo desde o último quadro-chave ANTES da posição da Sessão até o fim do que já foi lido, sem buraco.
/// Uma cópia só, para todos os espectadores; as filas deles (<see cref="FilaDoEspectador"/>) apontam para os mesmos bytes.
/// <para>
/// Caso de campo de 2026-12-21 (rede de quem assiste cortada por 20 s): cada espectador tinha a própria fila ligada antes de ele conectar. Durante a queda ela juntava filme que vencia e, cheia,
/// jogava fora o NOVO: na volta ele recebia primeiro o passado (~10 s atrás do relógio, 17 s até a imagem) e depois um buraco (~23 s).
/// Começar do ÚLTIMO quadro-chave lido também não serve: o envio lê até 30 s à frente, então esse quadro costuma estar à frente da posição, e a <see cref="RegraDeEpoca"/> abriria outra época
/// ("antes do que quem assiste tem guardado"), derrubando todos.
/// </para>
/// Sem trava, relógio, processo ou rede: quem usa chama sempre sob a mesma trava e passa a posição (testado em <c>tests/FilmeEnvio</c>).
/// </summary>
internal sealed class TrechoDaEpoca
{
    public const int Ts = 188;
    const int VideoPid = 0x100, PatPid = 0, PmtPid = 0x1000; // PIDs padrão do muxer mpegts do ffmpeg (o vídeo é o 1º stream), como no TsPipe
    /// <summary>Teto do trecho guardado: os 30 s adiantados e um GOP de 10 s da cópia direta mais pesada (~21 Mbps, <c>Fonte.Escolher</c>). Acima dele saem os quadros-chave mais antigos, nunca o meio.</summary>
    public const int MaxBytes = 110_000_000;
    /// <summary>Folga (s) para trás da posição: a hora de quem assiste e a da Sessão nunca são exatamente a mesma.</summary>
    public const double FolgaS = 0.5;
    /// <summary>
    /// Até que quadro-chave à frente da posição o trecho é urgente (s). O mpv só procura até o último quadro-chave FECHADO: quem volta de uma queda fica com a imagem parada até chegar o
    /// quadro-chave seguinte à posição, que anda enquanto o trecho sai (até ~10 s parado, conforme a fase; medido em 2026-12-23).
    /// </summary>
    public const double MargemS = 15;

    /// <summary>De um quadro-chave até o seguinte. O primeiro da época não tem carimbo (NaN): é o que veio antes do primeiro quadro-chave.</summary>
    sealed class Parte { public double Pts = double.NaN; public readonly List<PedacoTs> Pedacos = new(); public int Bytes; }

    readonly int _maxBytes;
    readonly LinkedList<Parte> _partes = new();
    byte[]? _pat, _pmt;
    bool _esperaChave; // o trecho estourou o teto dentro de um GOP só: recomeça no próximo quadro-chave

    public TrechoDaEpoca(int maxBytes = MaxBytes) { _maxBytes = maxBytes; }

    public int Bytes { get; private set; }
    /// <summary>Maior carimbo do vídeo lido na época (s do filme); NaN até o primeiro quadro.</summary>
    public double PtsMax { get; private set; } = double.NaN;
    /// <summary>Carimbo do último quadro-chave lido.</summary>
    public double PtsChave { get; private set; } = double.NaN;

    /// <summary>Época nova (ou nenhuma): nada do que foi guardado vale.</summary>
    public void Zerar()
    {
        _partes.Clear(); Bytes = 0; _pat = _pmt = null; _esperaChave = false;
        PtsMax = PtsChave = double.NaN;
    }

    /// <summary>Guarda o que a fonte leu (pacotes inteiros) e joga fora o que já venceu para <paramref name="pos"/>. Devolve os mesmos bytes cortados nos quadros-chave, para as filas de quem já está conectado.</summary>
    public List<PedacoTs> Guardar(byte[] lido, double pos)
    {
        var saida = new List<PedacoTs>(1);
        int inicio = 0; bool chave = false; double ptsDaChave = double.NaN;
        for (int i = 0; i + Ts <= lido.Length; i += Ts)
        {
            int pid = ((lido[i + 1] & 0x1F) << 8) | lido[i + 2];
            if (pid == PatPid) { _pat = lido.AsSpan(i, Ts).ToArray(); continue; }
            if (pid == PmtPid) { _pmt = lido.AsSpan(i, Ts).ToArray(); continue; }
            if (pid != VideoPid || (lido[i + 1] & 0x40) == 0) continue;
            double? pts = Pts(lido, i);
            if (pts is double p && (double.IsNaN(PtsMax) || p > PtsMax)) PtsMax = p;
            if (!InicioDeChave(lido, i)) continue;
            Fechar(i);
            inicio = i; chave = true; ptsDaChave = pts ?? PtsMax;
            PtsChave = ptsDaChave;
        }
        Fechar(lido.Length / Ts * Ts);
        Cortar(pos);
        return saida;

        void Fechar(int fim)
        {
            if (fim <= inicio) return;
            var p = new PedacoTs(inicio == 0 && fim == lido.Length ? lido : lido.AsSpan(inicio, fim - inicio).ToArray(), chave, ptsDaChave);
            saida.Add(p);
            Juntar(p);
        }
    }

    void Juntar(PedacoTs p)
    {
        if (p.Chave) { _partes.AddLast(new Parte { Pts = p.Pts }); _esperaChave = false; }
        else if (_esperaChave) return;
        else if (_partes.Count == 0) _partes.AddLast(new Parte());
        var ultima = _partes.Last!.Value;
        ultima.Pedacos.Add(p); ultima.Bytes += p.Dados.Length; Bytes += p.Dados.Length;
        while (Bytes > _maxBytes) { Tirar(); if (_partes.Count == 0) { _esperaChave = true; return; } }
    }

    /// <summary>Fica só do último quadro-chave antes da posição em diante.</summary>
    void Cortar(double pos)
    {
        while (_partes.First?.Next is { } segunda && segunda.Value.Pts <= pos - FolgaS) Tirar();
    }

    void Tirar() { Bytes -= _partes.First!.Value.Bytes; _partes.RemoveFirst(); }

    /// <summary>
    /// O que o espectador que conectou AGORA recebe de uma vez: PAT, PMT e do último quadro-chave antes de <paramref name="pos"/> até o fim do que já foi lido. <c>Inicio</c>: o primeiro quadro-chave
    /// que ele recebe (NaN se ainda não há nenhum: vale o próximo). <c>Urgentes</c>: os bytes do começo (com PAT e PMT) até o fim do primeiro pedaço que começa num quadro-chave
    /// <see cref="MargemS"/> ou mais à frente de <paramref name="pos"/>; sem esse quadro-chave, o trecho inteiro.
    /// </summary>
    public (List<PedacoTs> Pedacos, double Inicio, int Urgentes) Desde(double pos)
    {
        Cortar(pos);
        var l = new List<PedacoTs>();
        double inicio = double.NaN;
        int bytes = 0, urgentes = 0;
        if (_partes.Count == 0) return (l, inicio, urgentes);
        if (_pat != null && _pmt != null) { l.Add(new(_pat, false)); l.Add(new(_pmt, false)); bytes = _pat.Length + _pmt.Length; }
        foreach (var parte in _partes)
        {
            if (double.IsNaN(inicio)) inicio = parte.Pts;
            foreach (var p in parte.Pedacos)
            {
                l.Add(p); bytes += p.Dados.Length;
                if (urgentes == 0 && p.Chave && p.Pts >= pos + MargemS) urgentes = bytes;
            }
        }
        return (l, inicio, urgentes == 0 ? bytes : urgentes);
    }

    /// <summary>Início de quadro-chave: payload_unit_start + campo de adaptação com random_access_indicator (o mesmo teste do TsPipe).</summary>
    static bool InicioDeChave(byte[] b, int i) => (b[i + 1] & 0x40) != 0 && (b[i + 3] & 0x20) != 0 && b[i + 4] > 0 && (b[i + 5] & 0x40) != 0;

    /// <summary>O PTS (s) do cabeçalho PES que começa neste pacote TS; nulo se o pacote não traz um.</summary>
    internal static double? Pts(byte[] b, int i)
    {
        int af = (b[i + 3] >> 4) & 3;
        if (af == 2) return null; // só campo de adaptação, sem dados
        int p = i + 4 + (af == 3 ? 1 + b[i + 4] : 0);
        if (p + 14 > i + Ts || b[p] != 0 || b[p + 1] != 0 || b[p + 2] != 1 || (b[p + 7] & 0x80) == 0) return null;
        long pts = ((long)((b[p + 9] >> 1) & 7) << 30) | ((long)b[p + 10] << 22) | ((long)(b[p + 11] >> 1) << 15) | ((long)b[p + 12] << 7) | ((long)b[p + 13] >> 1);
        return pts / 90000.0;
    }
}

/// <summary>
/// A fila de UM espectador conectado: começa com o trecho guardado (<see cref="TrechoDaEpoca.Desde"/>) e recebe o que a fonte ler. Quem enche nunca espera. Passou do teto (o SRT dele não anda),
/// a fila é jogada fora e recomeça no próximo quadro-chave: jogar fora só o pedaço novo deixava um buraco no meio de um GOP.
/// </summary>
internal sealed class FilaDoEspectador
{
    /// <summary>Teto: o trecho guardado inteiro mais uma folga para o que chega enquanto ele sai.</summary>
    public const int MaxBytes = TrechoDaEpoca.MaxBytes + 16_000_000;

    readonly int _maxBytes;
    readonly Queue<byte[]> _fila = new();
    int _bytes;
    bool _esperaChave, _fechada;

    public FilaDoEspectador(IEnumerable<PedacoTs> trecho, int maxBytes = MaxBytes, int bytesUrgentes = 0)
    {
        _maxBytes = maxBytes;
        foreach (var p in trecho) { _fila.Enqueue(p.Dados); _bytes += p.Dados.Length; }
        BytesDoTrecho = _bytes;
        BytesUrgentes = Math.Clamp(bytesUrgentes, 0, _bytes);
    }

    /// <summary>Quanto do começo da fila é o trecho guardado.</summary>
    public int BytesDoTrecho { get; }
    /// <summary>Quanto do começo do trecho sai a <see cref="RitmoUrgente"/> (o <c>Urgentes</c> de <see cref="TrechoDaEpoca.Desde"/>).</summary>
    public int BytesUrgentes { get; }
    /// <summary>A fila já esvaziou uma vez: o trecho guardado, e o que a fonte leu enquanto ele saía, já foram. Daqui em diante o ritmo é o da fonte.</summary>
    public bool EmDia { get; private set; }

    /// <summary>Falso quando a fila passou do teto e foi jogada fora.</summary>
    public bool Por(PedacoTs p)
    {
        lock (_fila)
        {
            if (_fechada || (_esperaChave && !p.Chave)) return true;
            _esperaChave = false;
            bool cabe = _bytes + p.Dados.Length <= _maxBytes;
            if (!cabe) { _fila.Clear(); _bytes = 0; if (!p.Chave) { _esperaChave = true; return false; } }
            _fila.Enqueue(p.Dados); _bytes += p.Dados.Length;
            Monitor.Pulse(_fila);
            return cabe;
        }
    }

    /// <summary>O próximo pedaço para o SRT (espera chegar um); nulo quando a fila fecha.</summary>
    public byte[]? Proximo()
    {
        lock (_fila)
        {
            if (_fila.Count == 0) EmDia = true;
            while (_fila.Count == 0 && !_fechada) Monitor.Wait(_fila);
            if (_fechada) return null;
            var b = _fila.Dequeue(); _bytes -= b.Length;
            return b;
        }
    }

    /// <summary>Espera até <paramref name="ms"/>, mas acorda se a fila fechar.</summary>
    public void Esperar(int ms)
    {
        var t = System.Diagnostics.Stopwatch.StartNew();
        lock (_fila) while (!_fechada && t.ElapsedMilliseconds < ms) Monitor.Wait(_fila, (int)Math.Max(1, ms - t.ElapsedMilliseconds));
    }

    public void Fechar() { lock (_fila) { _fechada = true; _fila.Clear(); _bytes = 0; Monitor.PulseAll(_fila); } }

    /// <summary>
    /// Mbps com que sai o que passa da parte urgente: o ritmo da fonte quando alcança a posição (<see cref="RegraDeEpoca.Ritmo"/>; mais devagar que ela, a fila só cresceria), nunca menos de 1,5x o
    /// filme. Os até 30 s adiantados soltos de uma vez no SRT "live" viram pacote descartado por atraso, ou seja, outro buraco.
    /// </summary>
    public static double RitmoDoTrecho(double uploadMbps, double fluxoMbps, int espectadores) =>
        fluxoMbps * Math.Max(1.5, RegraDeEpoca.Ritmo(uploadMbps, fluxoMbps, espectadores, double.NaN));

    /// <summary>
    /// Teto do ritmo urgente. O upload é suposto (30 Mbps), não medido. Num link real de 15 Mbps, em 9 s: 15 perdeu 0,24 MB, 16 perdeu 4,8 MB e a rajada de antes 2,2 MB. Com 14, a 7,1 Mbps e quadro-chave
    /// a cada 10 s, a posição passava do quadro-chave seguinte antes de ele chegar em algumas fases (até 5,7 s parado).
    /// </summary>
    public const double UrgenteMaxMbps = 15;
    /// <summary>Quanto do upload suposto a parte urgente e quem já está em dia usam juntos. Com 0,8, dois voltando juntos (12 Mbps cada) recebiam o quadro-chave depois da regra de antes; com 0,85, antes dela.</summary>
    public const double ParteDoUpload = 0.85;

    /// <summary>
    /// Mbps da parte urgente, constante desde o primeiro byte: o que sobra da <see cref="ParteDoUpload"/> depois do fluxo de quem já passou dela, dividido entre os <paramref name="naUrgencia"/> que estão nela
    /// (a internet do anfitrião cai e todos voltam juntos), até <see cref="UrgenteMaxMbps"/>, nunca abaixo de <see cref="RitmoDoTrecho"/>.
    /// Sem rajada: medido em 2026-12-23 (SRT num link de 20 Mbps, fluxo de 7,1 Mbps), 18 MB soltos sem freio perderam 13 MB; 14, 17 e 18 Mbps constantes não perderam nada e entregaram
    /// mais cedo que a rajada de 2,5 MB seguida de 1,5x.
    /// </summary>
    public static double RitmoUrgente(double uploadMbps, double fluxoMbps, int espectadores, int naUrgencia = 1)
    {
        int n = Math.Max(1, espectadores), u = Math.Clamp(naUrgencia, 1, n);
        return Math.Max(RitmoDoTrecho(uploadMbps, fluxoMbps, n), Math.Min(UrgenteMaxMbps, (ParteDoUpload * uploadMbps - (n - u) * fluxoMbps) / u));
    }

    /// <summary>Quanto de atraso o envio pode recuperar de uma vez (s): depois de o SRT ficar travado, recuperar tudo seria uma rajada a toda velocidade, a que a medida mostrou perder dados.</summary>
    public const double RecuperaMaxS = 0.25;

    long _mandados;
    double _planejadoS;

    /// <summary>Ainda há parte urgente para sair (lido de outras threads, para dividir o upload).</summary>
    public bool NaUrgencia => !EmDia && Interlocked.Read(ref _mandados) < BytesUrgentes;

    /// <summary>
    /// Saiu um pedaço de <paramref name="bytes"/>, <paramref name="passouS"/> s depois do começo: quanto esperar (ms) antes do próximo. O que é urgente conta a <paramref name="mbpsUrgente"/> e o
    /// resto a <paramref name="mbps"/>; 0 com a fila em dia. A conta é acumulada aqui porque o ritmo muda no meio do envio: o que passar do teto de 1 s fica para a espera seguinte.
    /// Não basta contar os bytes do trecho: a fonte segue enchendo a fila enquanto ele sai, e esse resto (~7 MB em 10 s) iria de uma vez. Só a thread de escrita chama.
    /// </summary>
    public int Mandou(int bytes, double passouS, double mbpsUrgente, double mbps)
    {
        long urgentes = Math.Clamp(BytesUrgentes - _mandados, 0, bytes);
        Interlocked.Add(ref _mandados, bytes);
        if (EmDia || !(mbpsUrgente > 0) || !(mbps > 0)) return 0;
        _planejadoS = Math.Max(_planejadoS, passouS - RecuperaMaxS) + urgentes * 8 / (mbpsUrgente * 1e6) + (bytes - urgentes) * 8 / (mbps * 1e6);
        return (int)Math.Clamp((_planejadoS - passouS) * 1000, 0, 1000);
    }
}

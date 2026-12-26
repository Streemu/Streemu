namespace Streemu.Media;

/// <summary>Em que pé está a vigia: <see cref="Normal"/>; <see cref="Travado"/> (detectou e está agindo); <see cref="Desistiu"/> (esgotou as tentativas do momento; tenta de novo mais tarde).</summary>
public enum EstadoDaVigia { Normal, Travado, Desistiu }

/// <summary>O que a vigia pede ao player. <see cref="Recuperou"/> e <see cref="Desistiu"/> são resultados, não ordens.</summary>
public enum AcaoDaVigia { Nada, Ressincronizar, Reabrir, Recuperou, Desistiu }

/// <summary>
/// Uma leitura do player: o instante (ms, relógio monotônico de quem chama), o contador ACUMULADO de quadros descartados na exibição, os FPS medidos da live, os Hz
/// do monitor e, se houver, o áudio menos vídeo. <paramref name="Fps"/> 0 = não mediu; <paramref name="Hz"/> 0 = não sabe (vale 60).
/// <paramref name="Avancando"/>: o relógio do player andou? Nulo = não sabe (o app não preenche hoje: ver Viewer).
/// <paramref name="DescartesDecodificador"/> e <paramref name="SrtDescartados"/> (acumulados): se sobem MUITO na janela (<see cref="VigiaDoPlayer.LimiteDecodificadorNaJanela"/> e
/// <see cref="VigiaDoPlayer.LimiteSrtNaJanela"/>), o problema é a máquina que não decodifica ou a rede, não "imagem travada com a rede limpa", e a vigia não age.
/// <paramref name="FpsAnunciado"/>: o que o transmissor anunciou (0 = não sabe); limita o fps medido a +2%.
/// </summary>
public readonly record struct AmostraDaVigia(
    long Ms, long Descartes, int Fps, int Hz, int? AvMs = null, bool? Avancando = null,
    long DescartesDecodificador = 0, long SrtDescartados = 0, int FpsAnunciado = 0);

/// <summary>
/// O que a vigia decidiu, com as medidas para o log e a telemetria (números arredondados, nada pessoal). <see cref="Deteccao"/> é verdadeira na primeira
/// decisão de um episódio. <see cref="AteRecuperarMs"/> só vem em <see cref="AcaoDaVigia.Recuperou"/>. <see cref="Resolveu"/>: "ressincronizar", "reabrir" ou
/// "sozinho" (voltou sem a vigia ter agido, ou depois de ela desistir). <see cref="Desistencias"/>: quantas vezes desistiu até agora, somando episódios seguidos com menos de 10 min entre eles; <see cref="DesistenciasNoEpisodio"/>: só as do episódio atual. <see cref="NovaTentativa"/>: a reabertura veio depois de desistir.
/// </summary>
public readonly record struct DecisaoDaVigia(
    AcaoDaVigia Acao, bool Deteccao, long DesdeDeteccaoMs, long? AteRecuperarMs, double TaxaPorS, double EsperadoPorS, double LimiarPorS,
    int Fps, int Hz, int? AvMs, string Motivo, string? Resolveu, int ReaberturasNoEpisodio, int Desistencias = 0, bool NovaTentativa = false, int DesistenciasNoEpisodio = 0)
{
    public static readonly DecisaoDaVigia Nenhuma = default;
}

/// <summary>Por que a vigia NÃO agiu numa imagem que parecia travada: "rede" (o SRT descartou pacotes demais na janela) ou "decodificador" (a máquina descartou quadros).</summary>
public readonly record struct BloqueioDaVigia(string Causa, long Quantidade, double TaxaPorS, int Fps, int Hz);

/// <summary>
/// A vigia do player de quem ASSISTE: percebe que o mpv ficou descartando quadros demais na exibição com a rede limpa (campo, 2026-12-08: um engasgo da
/// captura do host deixou o mpv de um notebook Intel a 90 FPS/60 Hz descartando ~81/s, vendo ~9 quadros/s, por 17 min até voltar sozinho) e manda
/// ressincronizar ou reabrir. Regra pura: sem janela, processo nem relógio (quem chama passa o instante em cada amostra), para o teste cobrir a série de campo.
/// <para>
/// Detecção: numa janela de <see cref="JanelaMs"/> (10 s, cheia), descartes/s ≥ esperado + 0,65 × min(fps, Hz), onde esperado = max(0, fps − Hz) (o que o
/// monitor não consegue mostrar de qualquer jeito), e <b>as três partes da janela (~3, ~4 e ~3 s) também</b> (um engasgo de ~4 s a 130/s no meio de 30/s dá média de 70/s e não é travamento).
/// Em 90 FPS/60 Hz o limiar é 69/s: o normal (~30/s) e o engasgo curto (62/s) não disparam, os 81/s do campo sim. O fps é a mediana da janela (limitada a +2% do
/// anunciado); desconhecido: não avalia. Não age se o decodificador descartou <see cref="LimiteDecodificadorNaJanela"/> ou mais quadros na janela, ou se o SRT descartou
/// <see cref="LimiteSrtNaJanela"/> ou mais pacotes (é a máquina fraca ou a rede; perda esparsa, de uns poucos pacotes por janela, é normal com 80 ms de latência e não impede a ação).
/// Cada episódio assim bloqueado deixa um aviso (<see cref="TomarBloqueio"/>), uma vez só. Os primeiros <see cref="GracaMs"/> depois de abrir ou reabrir o player são ignorados.
/// </para>
/// <para>
/// Recuperação: ação 1 ressincronizar (só se <see cref="RessincronizarDisponivel"/>, no máximo <see cref="MaxRessincPorJanela"/> a cada 2 min, e só como primeira ação do
/// episódio); o mpv fica uns segundos sem quadros depois do <c>drop-buffers</c>, então a recuperação só é medida numa janela inteira que começa
/// <see cref="PosRessincMs"/> depois da ação; sem melhora, reabre; reaberto, espera a graça e uma janela cheia e, se ainda trava, reabre de novo. Por episódio no máximo
/// <see cref="MaxReaberturasPorEpisodio"/> reaberturas, no máximo <see cref="MaxReaberturasPorJanela"/> a cada 10 min e no máximo <see cref="MaxReaberturasPorHora"/> por hora
/// (o pior caso são 6 piscadas por hora; a ressincronização não pisca). Passado disso <b>desiste por um tempo</b> (3 min, depois 6, 12...) e então tenta reabrir de novo, sempre
/// dentro desses limites: nunca fica parado para sempre nem entra em laço. Um episódio que começa menos de 10 min depois de uma recuperação NÃO zera a espera crescente nem as
/// desistências (um PC sobrecarregado que volta e trava de novo não ganha a espera inicial de novo). Recuperado = taxa abaixo do limiar por
/// <see cref="RecuperadoMs"/>, medida desde a ação.
/// </para>
/// Seguro entre threads (o mpv chama pela thread do stdout; a tela lê o estado).
/// </summary>
public sealed class VigiaDoPlayer
{
    public const int JanelaMs = 10_000, GracaMs = 15_000, RecuperadoMs = 4_000, EsperaDaReaberturaMs = 20_000, ToleranciaMs = 500;
    /// <summary>Depois do <c>drop-buffers</c> o mpv espera o próximo quadro-chave (a cada ~2 s) sem quadros: o descarte cai a ~0 sem ter resolvido nada. A recuperação só conta depois disto.</summary>
    public const int PosRessincMs = 3_000;
    /// <summary>Quanto esperar pela ressincronização antes de reabrir: o atraso acima mais a janela de recuperação e uma folga. Sem janela medida até <see cref="EsperaMaximaDaRessincMs"/>, reabre mesmo assim.</summary>
    public const int EsperaDaRessincMs = PosRessincMs + RecuperadoMs + 1_000, EsperaMaximaDaRessincMs = 20_000;
    public const int MaxReaberturasPorEpisodio = 2, MaxReaberturasPorJanela = 3, JanelaDasReaberturasMs = 10 * 60_000;
    /// <summary>Teto da sessão: no máximo 6 reaberturas por hora (cada uma pisca a imagem), mesmo com episódios que vêm e vão.</summary>
    public const int MaxReaberturasPorHora = 6, JanelaDaHoraMs = 60 * 60_000;
    public const int MaxRessincPorJanela = 1, JanelaDasRessincMs = 2 * 60_000;
    /// <summary>Depois de desistir, a primeira nova tentativa vem em 3 min e a espera dobra a cada desistência (teto de 24 min).</summary>
    public const int EsperaInicialDesistiuMs = 3 * 60_000, EsperaMaximaDesistiuMs = 24 * 60_000;
    /// <summary>Descartes do decodificador na janela de 10 s a partir dos quais a vigia não age (no campo ficou em 0).</summary>
    public const int LimiteDecodificadorNaJanela = 5;
    /// <summary>
    /// Pacotes descartados pelo SRT na janela de 10 s a partir dos quais a vigia não age: ~0,5% dos ~1000 pacotes/s de uma live de 90 FPS (o Viewer só conta os descartados, não os
    /// recebidos, então é uma constante). <b>É um piso medido em linhas de log</b>, não 0,5% medido: o SRT suprime linhas de RCV-DROPPED (<c>SrtDescartes</c>), então a contagem fica abaixo da
    /// perda real. A perda percentual do túnel (<c>QualidadeDaLive</c>) vive na leitura da tela (<c>Ui/PlayerOverlay</c>), fora do Viewer; ligá-la aqui pede mexer fora de Media/ e fica para depois. No campo, com 80 ms de latência, saíram ~11 por janela de 10 s com a imagem travada, sem relação com o travamento.
    /// </summary>
    public const int LimiteSrtNaJanela = 50;
    /// <summary>O fps medido pelo mpv vale no máximo o anunciado mais esta margem (2%): 10% deixava o limiar em ~78/s e escondia o travamento de 72 a 77/s.</summary>
    public const double MargemDoFpsAnunciado = 0.02;
    /// <summary>Fração do menor entre FPS e Hz que o descarte pode passar do esperado antes de contar como travado (0,65: 62/s de um engasgo curto fica abaixo, 81/s do campo acima).</summary>
    public const double FracaoDoLimiar = 0.65;
    public const int HzPadrao = 60, AmostraMinimaMs = 500;

    readonly object _g = new();
    readonly List<AmostraDaVigia> _amostras = new();
    readonly Queue<long> _reaberturas = new(), _ressincs = new();
    long? _ignoraAte;
    long _ultimoMs = long.MinValue, _ultimaContagem = long.MinValue;
    int _fpsConhecido, _hzConhecido = HzPadrao;
    int _desistenciasNoEpisodio;
    long _pareceuLimpoDesde = long.MinValue;     // desde quando a imagem não parece travada (o aviso "não agi" só rearma depois de uma janela inteira assim)
    long _ultimaRecuperacaoMs = long.MinValue;   // quando o último episódio recuperou: um novo logo depois não zera a espera crescente
    BloqueioDaVigia? _bloqueio;                  // o aviso "parecia travado e não agi" ainda não tomado por quem chama
    bool _bloqueioAvisado;                       // já avisou deste episódio bloqueado (rearma quando a imagem deixa de parecer travada)
    long _limpoDesde = long.MinValue;      // amostras antes disto não contam para detectar (já eram de um episódio resolvido)
    EstadoDaVigia _estado;
    long _detectadoMs, _acaoMs, _proximaTentativaMs;
    string _ultimaAcao = "";               // "", "ressincronizar", "reabrir"
    int _reabertosNoEpisodio, _desistencias, _esperaDesistiuMs = EsperaInicialDesistiuMs;
    bool _reaberturaConfirmada;
    string _motivo = "descartes";

    /// <summary>O player aceita o comando de ressincronizar (mpv com IPC). Falso: a primeira ação já é reabrir.</summary>
    public bool RessincronizarDisponivel { get; set; }

    public EstadoDaVigia Estado { get { lock (_g) return _estado; } }
    /// <summary>A bolinha mostra "A imagem travou no seu PC; recuperando…": detectou e ainda tenta.</summary>
    public bool Travado => Estado == EstadoDaVigia.Travado;
    /// <summary>A vigia esgotou as tentativas do momento: a bolinha pede para fechar e abrir a live de novo (a vigia ainda tenta mais tarde).</summary>
    public bool Desistiu => Estado == EstadoDaVigia.Desistiu;

    /// <summary>Começo de uma live nova: esquece tudo, inclusive os limites.</summary>
    public void Reiniciar()
    {
        lock (_g)
        {
            LimparJanela(null);
            _estado = EstadoDaVigia.Normal;
            _ultimaAcao = ""; _reabertosNoEpisodio = _desistencias = _desistenciasNoEpisodio = 0; _reaberturaConfirmada = false;
            _esperaDesistiuMs = EsperaInicialDesistiuMs;
            _pareceuLimpoDesde = long.MinValue;
            _ultimaRecuperacaoMs = long.MinValue; _bloqueio = null; _bloqueioAvisado = false;
            _reaberturas.Clear(); _ressincs.Clear();
            _fpsConhecido = 0; _hzConhecido = HzPadrao;
        }
    }

    /// <summary>
    /// O player abriu ou reabriu (<paramref name="ms"/> = agora): a janela e o contador recomeçam e os próximos <see cref="GracaMs"/> não contam. O episódio, se
    /// houver, continua (é assim que a vigia sabe se a reabertura resolveu). É a única confirmação de reabertura.
    /// </summary>
    public void PlayerAberto(long ms)
    {
        lock (_g)
        {
            LimparJanela(ms);
            if (_estado == EstadoDaVigia.Normal) return;
            // o player abriu: pelo pedido da vigia, ou por outro caminho (troca de tamanho, queda do Direct3D) enquanto ela esperava a ressincronização. De qualquer modo é um
            // player novo: confirma e passa a medir desde agora, em vez de reabrir de novo sem ter medido
            if (_ultimaAcao == "ressincronizar") _ultimaAcao = "reabrir";
            if (_ultimaAcao == "reabrir") { _reaberturaConfirmada = true; _acaoMs = ms; }
        }
    }

    /// <summary>O aviso de que a imagem parecia travada mas a vigia não agiu (rede ou decodificador descartando), uma vez por episódio bloqueado; nulo se não há aviso novo.</summary>
    public BloqueioDaVigia? TomarBloqueio()
    {
        lock (_g) { var b = _bloqueio; _bloqueio = null; return b; }
    }

    /// <summary>
    /// A janela do player voltou a ficar visível (estava minimizada ou escondida, e a vigia não foi alimentada nem agiu): refaz a base e dá a graça, sem confirmar reabertura.
    /// </summary>
    public void JanelaVoltou(long ms)
    {
        lock (_g)
        {
            LimparJanela(ms);
            if (_estado != EstadoDaVigia.Normal && (_ultimaAcao == "ressincronizar" || _ultimaAcao == "reabrir" && _reaberturaConfirmada)) _acaoMs = ms;
        }
    }

    /// <summary>
    /// O app vai pedir o <c>drop-buffers</c> da abertura ao mpv (<see cref="Viewer"/>): o contador de descartes pode saltar e a imagem fica ~1-2 s sem quadros até o próximo quadro-chave.
    /// Refaz a base e dá a graça, sem confirmar reabertura, sem mexer no episódio e sem gastar ressincronização (<see cref="MaxRessincPorJanela"/>): não é ação da vigia.
    /// </summary>
    public void DescarteDaAbertura(long ms)
    {
        // com um episódio já aberto, renovar a graça só atrasaria a recuperação de um travamento de verdade
        lock (_g) { if (_estado == EstadoDaVigia.Normal) LimparJanela(ms); }
    }

    void LimparJanela(long? ms)
    {
        _amostras.Clear();
        _ultimaContagem = long.MinValue;
        _ultimoMs = long.MinValue;
        _limpoDesde = long.MinValue;
        _ignoraAte = ms == null ? null : ms + GracaMs;
    }

    /// <summary>A ressincronização não saiu (o pipe do mpv não abriu ou o comando falhou): reabre já, se ainda houver tentativa.</summary>
    public DecisaoDaVigia RessincronizacaoFalhou(long ms)
    {
        lock (_g)
        {
            if (_estado != EstadoDaVigia.Travado || _ultimaAcao != "ressincronizar") return DecisaoDaVigia.Nenhuma;
            RessincronizarDisponivel = false;
            return Acionar(ms, Ultima(), false);
        }
    }

    /// <summary>
    /// O app não pôde reabrir o player (a janela está minimizada, escondida ou sem handle: reabrir o traria por cima do jogo). Devolve a reabertura que a vigia já tinha
    /// contado (nem a do episódio nem a dos tetos por janela e por hora se gastam) e passa a medir desde a volta da janela (<see cref="JanelaVoltou"/>), como uma reabertura confirmada.
    /// </summary>
    public void ReaberturaAdiada(long ms)
    {
        lock (_g)
        {
            if (_estado != EstadoDaVigia.Travado || _ultimaAcao != "reabrir" || _reaberturaConfirmada) return;
            var r = _reaberturas.ToArray();
            _reaberturas.Clear();
            for (int i = 0; i < r.Length - 1; i++) _reaberturas.Enqueue(r[i]);
            if (_reabertosNoEpisodio > 0) _reabertosNoEpisodio--;
            _reaberturaConfirmada = true;
            _acaoMs = ms;
        }
    }

    /// <summary>
    /// O botão de conserto está agindo e a vigia pediu para reabrir na mesma amostra: o app não reabre. Como <see cref="ReaberturaAdiada"/> devolve a reabertura, mas a vigia fica sem ação
    /// em curso (e não com "reabrir"): se o conserto resolver pela ressincronização, o <c>midia_recuperada</c> não atribui a recuperação a uma reabertura que não houve.
    /// </summary>
    public void ReaberturaCedida(long ms)
    {
        lock (_g)
        {
            if (_estado != EstadoDaVigia.Travado || _ultimaAcao != "reabrir" || _reaberturaConfirmada) return;
            ReaberturaAdiada(ms);   // reentrante no lock
            _ultimaAcao = "";
        }
    }

    /// <summary>
    /// O botão de conserto (<see cref="ConsertoManual"/>) pode reabrir o player agora? Vale os mesmos limites da vigia: 3 reaberturas a cada 10 min, 6 por hora e, com um episódio
    /// em curso, 2 por episódio. Em <see cref="EstadoDaVigia.Desistiu"/> o teto do episódio já foi gasto (a vigia espera para tentar de novo), e a nova tentativa dela vale só os
    /// limites de tempo: o botão também (senão, num travamento longo, diria "muitas tentativas" com as janelas livres).
    /// </summary>
    public bool PodeReabrirManual(long ms)
    {
        lock (_g) return (_estado is EstadoDaVigia.Normal or EstadoDaVigia.Desistiu || _reabertosNoEpisodio < MaxReaberturasPorEpisodio) && PodeReabrir(ms);
    }

    /// <summary>
    /// O conserto manual reabriu o player: a reabertura entra nos limites (episódio, 10 min e hora). A graça recomeça quando o player abre (<see cref="PlayerAberto"/>), então a vigia não
    /// reabre em cima. Com um episódio em curso, a reabertura manual conta como a ação dele (o <see cref="PlayerAberto"/> a confirma).
    /// Em <see cref="EstadoDaVigia.Desistiu"/> só entra nos limites de tempo: a vigia segue em Desistiu, com a espera atual.
    /// </summary>
    public void ReaberturaManual(long ms)
    {
        lock (_g)
        {
            _reaberturas.Enqueue(ms);
            // Normal: só conta nos limites. Desistiu: a vigia espera a próxima tentativa dela; a reabertura do botão gasta os limites de tempo, mas se falhar não é uma
            // desistência nova (não soma nem dobra a espera) e não tira a vigia de Desistiu (o que a faria desistir de novo ao fim da medida)
            if (_estado is EstadoDaVigia.Normal or EstadoDaVigia.Desistiu) return;
            _reabertosNoEpisodio++;
            _ultimaAcao = "reabrir";
            _acaoMs = ms;
            _reaberturaConfirmada = false;
        }
    }

    AmostraDaVigia Ultima() => _amostras.Count > 0 ? _amostras[^1] : default;

    public DecisaoDaVigia Observar(in AmostraDaVigia a)
    {
        lock (_g)
        {
            _ignoraAte ??= a.Ms + GracaMs;
            // o contador do mpv pode zerar sem o player reabrir (campo, 2026-12-08: -1467 de uma amostra para outra): só refaz a base, sem graça e sem confirmar reabertura
            // (a confirmação vem só do PlayerAberto)
            if (_ultimaContagem != long.MinValue && a.Descartes < _ultimaContagem) { _amostras.Clear(); _ultimaContagem = long.MinValue; _limpoDesde = long.MinValue; }
            if (_ultimoMs != long.MinValue && a.Ms - _ultimoMs < AmostraMinimaMs) return DecisaoDaVigia.Nenhuma;
            if (a.Hz > 0) _hzConhecido = a.Hz;
            if (a.Ms < _ignoraAte) { _ultimaContagem = a.Descartes; _ultimoMs = a.Ms; return DecisaoDaVigia.Nenhuma; }
            _ultimaContagem = a.Descartes; _ultimoMs = a.Ms;
            _amostras.Add(a);
            long corte = a.Ms - JanelaMs - 2_000;
            _amostras.RemoveAll(s => s.Ms < corte);
            return _estado == EstadoDaVigia.Normal ? Detectar(a) : Acompanhar(a);
        }
    }

    // ------------------------------------------------------------------ medidas

    /// <summary>
    /// O fps da janela: a mediana dos medidos nas amostras de <paramref name="de"/> em diante (um pico de <c>estimated-vf-fps</c> depois do soluço não infla o limiar);
    /// com fps anunciado, no máximo anunciado + 2%; sem nenhum medido, o anunciado. 0 = não sabe.
    /// </summary>
    int FpsDaJanela(long de)
    {
        var medidos = new List<int>();
        int anunciado = 0;
        foreach (var s in _amostras)
        {
            if (s.Ms < de) continue;
            if (s.Fps is > 0 and < 1000) medidos.Add(s.Fps);
            if (s.FpsAnunciado is > 0 and < 1000) anunciado = s.FpsAnunciado;
        }
        int fps = 0;
        if (medidos.Count > 0) { medidos.Sort(); fps = medidos[medidos.Count / 2]; }
        if (anunciado > 0) fps = fps == 0 ? anunciado : Math.Min(fps, (int)Math.Floor(anunciado * (1 + MargemDoFpsAnunciado) + 1e-6));
        if (fps > 0) _fpsConhecido = fps;
        return fps;
    }

    /// <summary>A amostra de partida de uma janela de <paramref name="janelaMs"/> terminando na última amostra, sem usar amostras de antes de <paramref name="de"/>. Falso se a janela não está cheia.</summary>
    bool Partida(long janelaMs, long de, out AmostraDaVigia b)
    {
        b = default;
        if (_amostras.Count < 2) return false;
        var fim = _amostras[^1];
        bool achou = false;
        foreach (var s in _amostras)
            if (s.Ms >= de && s.Ms <= fim.Ms - janelaMs + ToleranciaMs) { b = s; achou = true; }
        return achou && fim.Ms > b.Ms;
    }

    /// <summary>Taxa de descartes/s numa janela de <paramref name="janelaMs"/> terminando na última amostra, sem usar amostras de antes de <paramref name="de"/>. Nulo se a janela não está cheia.</summary>
    double? Taxa(long janelaMs, long de)
    {
        if (!Partida(janelaMs, de, out var b)) return null;
        var fim = _amostras[^1];
        return Math.Max(0, fim.Descartes - b.Descartes) * 1000.0 / (fim.Ms - b.Ms);
    }

    /// <summary>O relógio do player parou (<c>Avancando</c> falso) em toda a janela? Só vale com a janela cheia de amostras que dizem isso.</summary>
    bool SemAvanco(long janelaMs, long de)
    {
        if (_amostras.Count < 2) return false;
        var fim = _amostras[^1];
        bool algumaCobre = false;
        foreach (var s in _amostras)
        {
            if (s.Ms < de || s.Ms < fim.Ms - janelaMs - ToleranciaMs) continue;
            if (s.Avancando != false) return false;
            if (s.Ms <= fim.Ms - janelaMs + ToleranciaMs) algumaCobre = true;
        }
        return algumaCobre;
    }

    static double Esperado(int fps, int hz) => Math.Max(0, fps - hz);
    /// <summary>O limiar de descartes/s da vigia para este fps e estes Hz (o conserto manual mede com o mesmo critério).</summary>
    public static double Limiar(int fps, int hz) => Esperado(fps, hz) + FracaoDoLimiar * Math.Min(fps, hz);

    DecisaoDaVigia Montar(AcaoDaVigia acao, bool deteccao, long agora, long? ate, double taxa, int fps, AmostraDaVigia a, string? resolveu) =>
        new(acao, deteccao, Math.Max(0, agora - _detectadoMs), ate, Math.Round(taxa, 1), Esperado(fps, _hzConhecido), Math.Round(Limiar(fps, _hzConhecido), 1),
            fps, _hzConhecido, a.AvMs, _motivo, resolveu, _reabertosNoEpisodio, _desistencias, false, _desistenciasNoEpisodio);

    // ------------------------------------------------------------------ máquina

    /// <summary>
    /// A janela de 10 s que termina na última amostra, sem amostras de antes de <paramref name="de"/>: a taxa, se passa do limiar nas três partes (~3, ~4 e ~3 s) e, se sim,
    /// se o decodificador ou o SRT descartaram o bastante para explicar (<c>Bloqueio</c> = "decodificador" ou "rede"). Usada para detectar e para decidir se segue travado.
    /// </summary>
    (bool Parece, double? Taxa, string? Bloqueio, long Quantidade) MedirJanela(long de, int fps)
    {
        if (fps <= 0 || !Partida(JanelaMs, de, out var b)) return (false, null, null, 0);
        var fim = _amostras[^1];
        double taxa = Math.Max(0, fim.Descartes - b.Descartes) * 1000.0 / (fim.Ms - b.Ms);
        double limiar = Limiar(fps, _hzConhecido);
        // as três partes (~3 s, ~4 s, ~3 s) também: a média de 10 s pode vir de um engasgo de poucos segundos (4 s a 130/s no meio de 30/s dá 70/s de média e,
        // com 5 s por metade, as duas metades ainda passavam). Um engasgo de 4 s nunca cobre as três partes de uma vez
        long span = fim.Ms - b.Ms;
        AmostraDaVigia p1 = b, p2 = b;
        foreach (var s in _amostras)
        {
            if (s.Ms >= b.Ms && s.Ms <= b.Ms + span / 3 + ToleranciaMs) p1 = s;
            if (s.Ms >= b.Ms && s.Ms <= b.Ms + 2 * span / 3 + ToleranciaMs) p2 = s;
        }
        bool PassaDe(AmostraDaVigia x, AmostraDaVigia y) => Math.Max(0, y.Descartes - x.Descartes) * 1000.0 / (y.Ms - x.Ms) >= limiar;
        // amostras esparsas demais para separar as três partes: não dá para afirmar que não foi um engasgo curto, então não detecta
        bool parece = taxa >= limiar && p1.Ms > b.Ms && p2.Ms > p1.Ms && p2.Ms < fim.Ms && PassaDe(b, p1) && PassaDe(p1, p2) && PassaDe(p2, fim);
        // decodificador descartando muito ou SRT perdendo muito: é a máquina que não decodifica ou a rede, não imagem travada com a rede limpa. Um ou outro pacote perdido
        // (~11 por janela no campo, com a imagem travada) não conta: um só bloquearia a vigia na maior parte do tempo. O SRT conta só as linhas RCV-DROPPED escritas (ele
        // suprime linhas), então os 50 são um piso, não 0,5% medido
        long dec = fim.DescartesDecodificador - b.DescartesDecodificador, srt = fim.SrtDescartados - b.SrtDescartados;
        string? bloqueio = !parece ? null : dec >= LimiteDecodificadorNaJanela ? "decodificador" : srt >= LimiteSrtNaJanela ? "rede" : null;
        return (parece, taxa, bloqueio, bloqueio == "decodificador" ? dec : srt);
    }

    void AvisarBloqueio((bool Parece, double? Taxa, string? Bloqueio, long Quantidade) m, int fps)
    {
        _bloqueioAvisado = true;
        _bloqueio = new BloqueioDaVigia(m.Bloqueio!, m.Quantidade, Math.Round(m.Taxa ?? 0, 1), fps, _hzConhecido);
    }

    DecisaoDaVigia Detectar(in AmostraDaVigia a)
    {
        bool semAvanco = SemAvanco(JanelaMs, _limpoDesde);
        int fps = FpsDaJanela(Math.Max(_limpoDesde, a.Ms - JanelaMs - ToleranciaMs));
        var m = MedirJanela(_limpoDesde, fps);
        double? taxa = m.Taxa;
        bool parece = m.Parece, descartes = parece && m.Bloqueio == null;
        if (m.Bloqueio != null && !_bloqueioAvisado) AvisarBloqueio(m, fps);
        // o aviso "não agi" é um por episódio bloqueado: só rearma depois de uma janela inteira sem parecer travada (ou ao agir)
        if (parece) _pareceuLimpoDesde = long.MinValue;
        else if (_pareceuLimpoDesde == long.MinValue) _pareceuLimpoDesde = a.Ms;
        if (descartes || _pareceuLimpoDesde != long.MinValue && a.Ms - _pareceuLimpoDesde >= JanelaMs) _bloqueioAvisado = false;
        if (!descartes && !semAvanco) return DecisaoDaVigia.Nenhuma;
        _motivo = descartes ? "descartes" : "sem_avanco";
        _estado = EstadoDaVigia.Travado;
        _detectadoMs = a.Ms;
        _ultimaAcao = "";
        _reabertosNoEpisodio = _desistenciasNoEpisodio = 0;
        // um episódio que começa menos de 10 min depois de uma recuperação continua a espera crescente e as desistências (PC sobrecarregado: trava, volta, trava...)
        if (_ultimaRecuperacaoMs == long.MinValue || a.Ms - _ultimaRecuperacaoMs >= JanelaDasReaberturasMs) { _desistencias = 0; _esperaDesistiuMs = EsperaInicialDesistiuMs; }
        _reaberturaConfirmada = false;
        return Acionar(a.Ms, a, true, taxa ?? 0, fps > 0 ? fps : _fpsConhecido);
    }

    DecisaoDaVigia Acionar(long agora, in AmostraDaVigia a, bool deteccao, double taxa = 0, int fps = 0)
    {
        if (fps == 0) fps = _fpsConhecido;
        while (_ressincs.Count > 0 && agora - _ressincs.Peek() > JanelaDasRessincMs) _ressincs.Dequeue();
        // a ressincronização só abre o episódio, e uma por janela de 2 min: quem "recuperou" por ela e travou de novo logo em seguida vai direto reabrir
        if (RessincronizarDisponivel && _ultimaAcao == "" && _ressincs.Count < MaxRessincPorJanela)
        {
            _ressincs.Enqueue(agora);
            _ultimaAcao = "ressincronizar";
            _acaoMs = agora;
            return Montar(AcaoDaVigia.Ressincronizar, deteccao, agora, null, taxa, fps, a, null);
        }
        if (_reabertosNoEpisodio < MaxReaberturasPorEpisodio && PodeReabrir(agora))
        {
            _reabertosNoEpisodio++;
            _reaberturas.Enqueue(agora);
            _ultimaAcao = "reabrir";
            _acaoMs = agora;
            _reaberturaConfirmada = false;
            return Montar(AcaoDaVigia.Reabrir, deteccao, agora, null, taxa, fps, a, null);
        }
        // sem tentativa agora: desiste por um tempo (3, 6, 12 min...) e tenta de novo depois, nunca antes de os limites das reaberturas liberarem
        _estado = EstadoDaVigia.Desistiu;
        _desistencias++; _desistenciasNoEpisodio++;
        _acaoMs = agora;
        _reaberturaConfirmada = true;   // não fica esperando uma reabertura que não houve
        _proximaTentativaMs = agora + _esperaDesistiuMs;
        _esperaDesistiuMs = Math.Min(_esperaDesistiuMs * 2, EsperaMaximaDesistiuMs);
        return Montar(AcaoDaVigia.Desistiu, deteccao, agora, null, taxa, fps, a, null);
    }

    DecisaoDaVigia Acompanhar(in AmostraDaVigia a)
    {
        bool aguardandoReabertura = _ultimaAcao == "reabrir" && !_reaberturaConfirmada;
        // reabertura pedida e ainda não confirmada: as amostras são do player velho; só vale esperar (e, se o player nunca reabrir, passar à próxima ação)
        if (aguardandoReabertura)
        {
            if (_estado == EstadoDaVigia.Travado && a.Ms - _acaoMs >= EsperaDaReaberturaMs) return Acionar(a.Ms, a, false, 0, _fpsConhecido);
            return DecisaoDaVigia.Nenhuma;
        }
        // depois do drop-buffers o mpv fica uns segundos sem quadros: só a janela que começa depois disso diz se resolveu
        long de = _ultimaAcao == "ressincronizar" ? _acaoMs + PosRessincMs : _acaoMs;
        int fps = FpsDaJanela(Math.Max(de, a.Ms - JanelaMs - ToleranciaMs));
        if (fps == 0) fps = _fpsConhecido;
        double limiar = fps > 0 ? Limiar(fps, _hzConhecido) : double.MaxValue;
        double? taxa4 = fps > 0 ? Taxa(RecuperadoMs, de) : null;
        bool parado4 = SemAvanco(RecuperadoMs, de);
        if (taxa4 is { } t4 && t4 < limiar && !parado4 || (fps == 0 && _motivo == "sem_avanco" && !parado4 && _amostras.Count >= 2 && a.Ms - de >= RecuperadoMs))
        {
            long ate = a.Ms - _detectadoMs;
            string resolveu = _estado == EstadoDaVigia.Desistiu || _ultimaAcao == "" ? "sozinho" : _ultimaAcao;
            var d = Montar(AcaoDaVigia.Recuperou, false, a.Ms, ate, taxa4 ?? 0, fps, a, resolveu);
            _estado = EstadoDaVigia.Normal;
            _ultimaAcao = ""; _reabertosNoEpisodio = 0; _reaberturaConfirmada = false;
            _ultimaRecuperacaoMs = a.Ms;   // a espera crescente e as desistências ficam: só um período limpo de 10 min as zera (ver Detectar)
            _bloqueioAvisado = false;
            _limpoDesde = a.Ms - RecuperadoMs;
            return d;
        }
        if (_estado == EstadoDaVigia.Desistiu) return NovaTentativa(a, fps);
        if (_ultimaAcao == "ressincronizar")
        {
            // reabre quando a janela pós-ressincronização está medida e ainda trava; sem janela nenhuma até o teto, reabre mesmo assim
            bool medido = taxa4 != null || parado4;
            return a.Ms - _acaoMs >= EsperaDaRessincMs && medido || a.Ms - _acaoMs >= EsperaMaximaDaRessincMs
                ? Acionar(a.Ms, a, false, taxa4 ?? 0, fps) : DecisaoDaVigia.Nenhuma;
        }
        // reaberto: depois da graça, uma janela cheia ainda travada pede a próxima ação
        // as mesmas três partes e o mesmo bloqueio do detectar: um salto do contador ou a rede piorando não gastam reabertura
        var m = MedirJanela(de, fps);
        if (m.Bloqueio != null && !_bloqueioAvisado) AvisarBloqueio(m, fps);
        bool ainda = m.Parece && m.Bloqueio == null || SemAvanco(JanelaMs, de);
        return ainda ? Acionar(a.Ms, a, false, m.Taxa ?? 0, fps) : DecisaoDaVigia.Nenhuma;
    }

    /// <summary>
    /// Desistiu e a espera acabou: reabre de novo, se a janela dos 10 min deixa (senão, espera ela liberar). O estado volta a Travado (a bolinha diz "recuperando") até o
    /// resultado: se a reabertura também não resolver, desiste outra vez, com o dobro da espera.
    /// </summary>
    DecisaoDaVigia NovaTentativa(in AmostraDaVigia a, int fps)
    {
        if (a.Ms < _proximaTentativaMs) return DecisaoDaVigia.Nenhuma;
        if (!PodeReabrir(a.Ms))
        {
            _proximaTentativaMs = LiberaEm();
            return DecisaoDaVigia.Nenhuma;
        }
        double taxa = Taxa(JanelaMs, _acaoMs) ?? 0;   // antes de mudar _acaoMs: é a taxa da janela até agora, não de uma janela vazia
        _estado = EstadoDaVigia.Travado;
        _reaberturas.Enqueue(a.Ms);
        _ultimaAcao = "reabrir";
        _acaoMs = a.Ms;
        _reaberturaConfirmada = false;
        return Montar(AcaoDaVigia.Reabrir, false, a.Ms, null, taxa, fps, a, null) with { NovaTentativa = true };
    }

    /// <summary>Cabe mais uma reabertura agora? No máximo <see cref="MaxReaberturasPorJanela"/> em 10 min e <see cref="MaxReaberturasPorHora"/> em 1 h.</summary>
    bool PodeReabrir(long agora)
    {
        while (_reaberturas.Count > 0 && agora - _reaberturas.Peek() > JanelaDaHoraMs) _reaberturas.Dequeue();
        int recentes = 0;
        foreach (var r in _reaberturas) if (agora - r <= JanelaDasReaberturasMs) recentes++;
        return recentes < MaxReaberturasPorJanela && _reaberturas.Count < MaxReaberturasPorHora;
    }

    /// <summary>Quando os limites das reaberturas deixam tentar de novo (o mais tardio dos dois, mais 1 s de folga).</summary>
    long LiberaEm()
    {
        var r = _reaberturas.ToArray();
        long t = 0;
        if (r.Length >= MaxReaberturasPorHora) t = Math.Max(t, r[r.Length - MaxReaberturasPorHora] + JanelaDaHoraMs);
        if (r.Length >= MaxReaberturasPorJanela) t = Math.Max(t, r[r.Length - MaxReaberturasPorJanela] + JanelaDasReaberturasMs);
        return t + 1_000;
    }
}

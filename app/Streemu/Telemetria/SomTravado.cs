using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Streemu.Telemetria;

/// <summary>
/// Quem transmite pode ficar com o som da live mudo sem a captura reabrir (escrita do áudio presa no ffmpeg; docs/DESCOBERTAS.md), e a série
/// <c>sincronia-N</c> só sobe num disparo do <see cref="GravadorLocal"/>. Esta regra pura (relógio e amostra por parâmetro, sem tela) olha a mesma amostra que
/// <c>GravarSincronia</c> já lê do transmissor e diz quando o som travou e quando voltou; quem chama grava o evento <c>falha</c> / <c>som_travado</c> (que
/// dispara o envio) e, no fim, <c>som_voltou</c> (que não dispara). Não muda nada no som, no vídeo, no relógio do áudio nem nas reaberturas.
/// <para>
/// Travado quando (a) a escrita atual do pacer está presa há 10 s ou mais, ou (b) numa janela de ~10 s o silêncio inserido E o descarte subiram os dois pelo menos
/// 60% da janela. Só silêncio não basta (jogo mudo não entrega pacote e insere silêncio), só descarte também não. A troca de época não zera o caso (a): o defeito
/// conhecido é uma escrita presa atravessando várias trocas de ffmpeg.
/// </para>
/// Não é thread-safe: roda na thread da tela, a mesma de <c>GravarSincronia</c>.
/// </summary>
public sealed class SomTravado
{
    public const long EscritaPresaMs = 10_000, JanelaMs = 10_000, JanelaMinimaMs = 8_000, SaltoMs = 5_000, FimMs = 10_000, EntreIniciosMs = 5 * 60_000;
    /// <summary>
    /// Para FECHAR o episódio (o limite para começar não muda): uma escrita em curso de 3 s ou mais, ou silêncio E descarte subindo, os dois, ao menos 5% do intervalo entre amostras, ainda contam como
    /// "som ruim" e adiam o fim. Live 38jiznJMe7 (2026-12-10): o som_voltou saiu em 41:24.5 (duracao_ms 12006) com uma escrita presa havia 7126 ms, e o som só se acertou ~41:42; os 5 min entre inícios
    /// impediam um segundo aviso, então o resto do episódio ficou sem registro. Só silêncio subindo não conta (jogo mudo insere silêncio o tempo todo), e só descarte também não.
    /// </summary>
    public const long EscritaRelevanteMs = 3_000;
    public const double FracaoParaFechar = 0.05;
    public const int MaximoPorLive = 5;
    public const double FracaoDaJanela = 0.6;
    public const string TipoFalha = "som_travado", MotivoEscrita = "escrita_presa", MotivoSilencioEDescarte = "silencio_e_descarte";

    /// <summary>O que a regra lê do áudio do transmissor. <see cref="T"/> é o relógio (ms) que quem chama usa em todas as amostras (<see cref="Agora"/>).</summary>
    public readonly record struct Amostra(long T, string Estado, long Epoca, bool PipeLigado, long DescartadoMs, long SilencioMs, long EscritaEmCursoMs,
        long FalhasEscrita, long RelogioPerdido, long RelogioReancorado);

    public enum Quando { Nada, Comecou, Voltou }

    /// <summary>O que a amostra provocou. <see cref="Motivo"/> só no começo; <see cref="DuracaoMs"/> e <see cref="LiveAcabou"/> só no fim.</summary>
    public readonly record struct Aviso(Quando Quando, string? Motivo = null, long DuracaoMs = 0, bool LiveAcabou = false);

    /// <summary>
    /// As chaves do <c>audio</c> do <c>StreamSender.SyncSnapshot()</c> (o <c>LiveAudioPacer.Snapshot()</c>) que <see cref="AmostraDe"/> lê. O teste do LiveSync exige todas no
    /// snapshot de verdade: renomear um campo sem passar por aqui zeraria a regra em silêncio.
    /// </summary>
    public static readonly string[] ChavesDoAudio = { "epoca", "pipe_ligado", "descartado_ms", "silencio_inserido_ms", "escrita_em_curso_ms", "falhas_escrita", "relogio_perdido", "relogio_reancorado" };

    readonly List<(long T, long Sil, long Desc, bool Pipe)> _janela = new();
    bool _ativa;                        // há amostra anterior contínua (sem salto de tempo nem contador que voltou)
    long _ultimoT, _ultimoSil, _ultimoDesc;
    long _refT;                         // a primeira amostra da sequência contínua atual
    bool _exigeContinuo;                // a sequência atual recomeçou no meio da live (salto, contador que voltou): (a) só vale depois de 10 s contínuos
    string? _livesDoInicio;             // o fim do episódio leva as mesmas lives do início (depois do fim da live a lista já pode estar vazia)
    bool _teveInicio; long _ultimoInicio; int _inicios;
    bool _emEpisodio; long _inicioReal, _ultimaCondicao;

    /// <summary>O relógio que casa com o <c>escrita_em_curso_ms</c> do pacer (ambos vêm do Stopwatch): um PC que dormiu aparece como salto nos dois.</summary>
    public static long Agora() => (long)Stopwatch.GetElapsedTime(0, Stopwatch.GetTimestamp()).TotalMilliseconds;

    /// <summary>Lê a amostra do <c>StreamSender.SyncSnapshot()</c>. Nulo = sem live, sem áudio ou parada (a live acabou para esta regra).</summary>
    public static Amostra? AmostraDe(JsonObject? sync, long t)
    {
        if (sync == null || sync["audio"] is not JsonObject au) return null;
        foreach (var k in ChavesDoAudio) if (!au.ContainsKey(k)) return null; // campo renomeado: sem amostra (e o teste do LiveSync reprova), nunca zero calado
        string? estado = sync["estado"] is JsonValue ev && ev.TryGetValue<string>(out var e) ? e : null;
        if (estado is null or "parado") return null;
        return new Amostra(t, estado == "pausa_de_privacidade" ? "pausa" : "captura", Num(au["epoca"]), au["pipe_ligado"] is JsonValue pv && pv.TryGetValue<bool>(out var p) && p,
            Num(au["descartado_ms"]), Num(au["silencio_inserido_ms"]), Num(au["escrita_em_curso_ms"]), Num(au["falhas_escrita"]), Num(au["relogio_perdido"]), Num(au["relogio_reancorado"]));
    }

    static long Num(JsonNode? n)
    {
        if (n is not JsonValue v) return 0;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<int>(out var i)) return i;
        return v.TryGetValue<double>(out var d) ? (long)d : 0;
    }

    public Aviso Observar(Amostra a)
    {
        // contador que voltou (AudioPump novo, live nova), tempo que andou para trás ou amostras muito espaçadas (PC que dormiu): recomeça a janela, e a
        // primeira amostra depois só serve de referência (uma escrita "presa há 3 h" logo ao acordar não prova nada)
        bool temReferencia = _ativa && a.T >= _ultimoT && a.T - _ultimoT <= SaltoMs && a.SilencioMs >= _ultimoSil && a.DescartadoMs >= _ultimoDesc;
        if (!temReferencia)
        {
            _janela.Clear();
            _exigeContinuo = _ativa; // o começo da live (nada antes) não é salto: ali o próprio limite de 10 s da escrita já basta
            _refT = a.T;
        }
        // o som ainda não se acertou? Mais frouxo que o limite para COMEÇAR, só para FECHAR o episódio (ver EscritaRelevanteMs). Lê os contadores da amostra anterior, antes de guardar esta.
        bool aindaRuim = temReferencia && a.T > _ultimoT
            && (a.EscritaEmCursoMs >= EscritaRelevanteMs && a.Estado != "pausa" // a tela de pausa leva ~7 s para o ffmpeg novo ler: a escrita da abertura dela não prova som ruim
                || a.PipeLigado && a.DescartadoMs - _ultimoDesc >= FracaoParaFechar * (a.T - _ultimoT) && a.SilencioMs - _ultimoSil >= FracaoParaFechar * (a.T - _ultimoT));
        _ativa = true; _ultimoT = a.T; _ultimoSil = a.SilencioMs; _ultimoDesc = a.DescartadoMs;
        _janela.Add((a.T, a.SilencioMs, a.DescartadoMs, a.PipeLigado));
        while (_janela.Count >= 2 && a.T - _janela[1].T >= JanelaMs) _janela.RemoveAt(0);

        string? motivo = null;
        // depois de um salto (o PC dormiu: a escrita "presa há horas" pode ser só o sono), (a) espera 10 s de amostras contínuas desde a nova referência;
        // numa live contínua, uma escrita presa que atravessa trocas de época dispara aos 10 s, sem atraso
        if (temReferencia && a.EscritaEmCursoMs >= EscritaPresaMs && (!_exigeContinuo || a.T - _refT >= EscritaPresaMs)) motivo = MotivoEscrita;
        else if (SilencioEDescarte(a)) motivo = MotivoSilencioEDescarte;
        if (motivo != null || _emEpisodio && aindaRuim) _ultimaCondicao = a.T;

        if (!_emEpisodio)
        {
            if (motivo == null) return default;
            if (_inicios >= MaximoPorLive || _teveInicio && a.T - _ultimoInicio < EntreIniciosMs) return default; // freio: este episódio não gera evento nem linha de log
            _emEpisodio = true; _inicios++; _teveInicio = true; _ultimoInicio = a.T;
            // o problema já existia antes de a regra poder afirmar: (a) desde o começo da escrita presa, (b) desde o começo da janela que o provou
            _inicioReal = motivo == MotivoEscrita ? a.T - a.EscritaEmCursoMs : _janela[0].T;
            return new Aviso(Quando.Comecou, motivo);
        }
        if (a.T - _ultimaCondicao < FimMs) return default;
        _emEpisodio = false;
        return new Aviso(Quando.Voltou, DuracaoMs: Math.Max(0, _ultimaCondicao - _inicioReal));
    }

    bool SilencioEDescarte(Amostra a)
    {
        if (_janela.Count < 2) return false;
        var ini = _janela[0];
        long span = a.T - ini.T;
        if (span < JanelaMinimaMs) return false;
        foreach (var s in _janela) if (!s.Pipe) return false; // sem destino ligado só o descarte sobe (e de propósito): não é o caso (b)
        return a.SilencioMs - ini.Sil >= span * FracaoDaJanela && a.DescartadoMs - ini.Desc >= span * FracaoDaJanela;
    }

    /// <summary>A live acabou (ou o transmissor parou/ficou sem áudio): fecha o episódio, se havia, com a duração até a última amostra com o problema, e zera a contagem da live.</summary>
    public Aviso FimDaLive()
    {
        if (!_ativa && !_emEpisodio) return default;
        var r = _emEpisodio ? new Aviso(Quando.Voltou, DuracaoMs: Math.Max(0, _ultimaCondicao - _inicioReal), LiveAcabou: true) : default;
        _emEpisodio = false; _ativa = false; _inicios = 0; _teveInicio = false; _janela.Clear(); // os 5 min entre inícios também não atravessam lives
        return r;
    }

    /// <summary>
    /// Monta o evento do aviso: o tipo ("falha" ou "som_voltou") e o JSON. O fim leva as mesmas <c>lives</c> do início do episódio (<paramref name="livesAgora"/>, um array JSON em texto,
    /// só vale se o início não foi visto por esta instância).
    /// </summary>
    public (string Tipo, JsonObject Evento)? Montar(Aviso r, Amostra? a, string livesAgora)
    {
        if (r.Quando == Quando.Comecou && a is { } am)
        {
            _livesDoInicio = livesAgora;
            return ("falha", EventoDeInicio(am, r.Motivo!, Lives(livesAgora)));
        }
        if (r.Quando != Quando.Voltou) return null;
        string l = _livesDoInicio ?? livesAgora;
        _livesDoInicio = null;
        return ("som_voltou", EventoDeFim(r, Lives(l)));
    }

    static JsonNode? Lives(string json) { try { return JsonNode.Parse(json); } catch { return new JsonArray(); } }

    /// <summary>
    /// O evento <c>falha</c> de início. Só números e textos fixos (nenhum título de janela, app ou nome); o <c>linha</c> fixo é para quem lê "falha" sem conhecer o tipo.
    /// <c>tipo_falha</c> diferente de "outra" é o que faz o <see cref="GravadorLocal"/> disparar o envio, respeitando os modos.
    /// </summary>
    public static JsonObject EventoDeInicio(Amostra a, string motivo, JsonNode? lives) => new()
    {
        ["linha"] = "Som da live sem sair (" + motivo + ").", ["tipo_falha"] = TipoFalha, ["motivo"] = motivo, ["estado"] = a.Estado, ["epoca"] = a.Epoca,
        ["pipe_ligado"] = a.PipeLigado, ["escrita_em_curso_ms"] = a.EscritaEmCursoMs, ["descartado_ms"] = a.DescartadoMs, ["silencio_inserido_ms"] = a.SilencioMs,
        ["falhas_escrita"] = a.FalhasEscrita, ["relogio_perdido"] = a.RelogioPerdido, ["relogio_reancorado"] = a.RelogioReancorado, ["lives"] = lives,
    };

    /// <summary>O evento <c>som_voltou</c> (nunca "falha": não dispara envio). <c>como</c> = "voltou" ou "live_acabou".</summary>
    public static JsonObject EventoDeFim(Aviso aviso, JsonNode? lives) => new()
    {
        ["duracao_ms"] = aviso.DuracaoMs, ["como"] = aviso.LiveAcabou ? "live_acabou" : "voltou", ["lives"] = lives,
    };

    /// <summary>
    /// A linha curta do log. Não pode casar com <see cref="Gravidade.EhFalha"/> (viraria um segundo evento "falha"): o prefixo [telemetria] a deixa de fora, e o teste confere.
    /// </summary>
    public static string Linha(Aviso aviso, Amostra? a) => aviso.Quando == Quando.Comecou
        ? $"[telemetria] som da live sem sair ({aviso.Motivo}): escrita em curso há {(a?.EscritaEmCursoMs ?? 0) / 1000} s, estado {a?.Estado}."
        : $"[telemetria] o som da live voltou ou a live acabou: durou {aviso.DuracaoMs / 1000} s.";
}

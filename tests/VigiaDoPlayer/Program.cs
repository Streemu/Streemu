using Streemu.Media;

// Vigia do player de quem assiste (Media/VigiaDoPlayer.cs): a série medida na live de 2026-12-08 (host a 90 FPS, viewer com mpv D3D11 num monitor de ~60 Hz)
// reproduzida segundo a segundo, mais os limites e os cantos (contador que cai, FPS desconhecido, 60 FPS em 60 Hz, 120 FPS em 144 Hz).
// Regra pura: o relógio é o das amostras. Saída: uma linha OK/FALHA por caso; o código de saída é 0 só sem falha.

var linhas = new List<string>();
int falhas = 0;
void Caso(string nome, Func<string?> corpo)
{
    string? erro;
    try { erro = corpo(); } catch (Exception e) { erro = e.ToString(); }
    if (erro == null) linhas.Add("OK    vigia-do-player-" + nome); else { linhas.Add($"FALHA vigia-do-player-{nome}: {erro}"); falhas++; }
}

static double T(string hms) { var p = hms.Split(':'); return int.Parse(p[0]) * 3600 + int.Parse(p[1]) * 60 + int.Parse(p[2]); }

// a taxa de cada janela de 10 s da série de campo: o ponto "22:13:37 74,7" vale para (22:13:27, 22:13:37]; antes do primeiro vale o primeiro; depois do último, o último
Func<double, double> Serie(params (string T, double R)[] pontos) => x =>
{
    foreach (var (t, r) in pontos) if (x <= T(t)) return r;
    return pontos[^1].R;
};

var Normal = new (string, double)[] { ("22:12:26", 30.1), ("22:12:36", 30.5), ("22:12:46", 30.1), ("22:12:56", 29.9), ("22:13:06", 30.0), ("22:13:16", 27.8) };
var Travamento = new (string, double)[] { ("22:13:27", 20.4), ("22:13:37", 74.7), ("22:13:47", 81.1), ("22:13:57", 80.7), ("22:14:07", 80.9), ("22:14:17", 80.7) };
var Recuperacao = new (string, double)[] { ("22:30:07", 80.9), ("22:30:17", 80.8), ("22:30:27", 81.0), ("22:30:37", 51.9), ("22:30:47", 30.0), ("22:30:57", 30.0) };
var EngasgoCurto = new (string, double)[] { ("21:08:26", 30.0), ("21:08:39", 28.6), ("21:08:49", 61.9), ("21:08:59", 30.1), ("21:09:09", 30.1) };

(string, double)[] Junta(params (string, double)[][] partes) => partes.SelectMany(p => p).ToArray();

// ---------------------------------------------------------------- a série de campo

Caso("normal: 30 descartes por segundo a 90 FPS em 60 Hz nunca trava", () =>
{
    var s = new Sim(T("22:12:16"));
    s.Roda(T("22:13:16"), Serie(Normal));
    return s.Eventos.Count == 0 && s.V.Estado == EstadoDaVigia.Normal ? null : "decidiu: " + s.Resumo;
});

Caso("travamento: detecta em ate 12 s depois do inicio real (22:13:27, a 1a janela alta) e pede ressincronizar", () =>
{
    var s = new Sim(T("22:12:16"));
    s.Roda(T("22:13:49"), Serie(Junta(Normal, Travamento)));
    if (s.Eventos.Count == 0) return "nao detectou";
    var (ms, d) = s.Eventos[0];
    double depois = ms / 1000.0 - T("22:13:27");   // o descarte alto comeca na janela (22:13:27, 22:13:37]: uma janela cheia mais as partes
    if (d.Acao != AcaoDaVigia.Ressincronizar || !d.Deteccao) return $"primeira decisao {d.Acao} deteccao={d.Deteccao}";
    if (depois > 12) return $"detectou {depois} s depois de 22:13:27";
    if (d.Fps != 90 || d.Hz != 60 || Math.Abs(d.EsperadoPorS - 30) > 0.01 || Math.Abs(d.LimiarPorS - 69) > 0.01) return $"medidas: fps {d.Fps} hz {d.Hz} esperado {d.EsperadoPorS} limiar {d.LimiarPorS}";
    return d.TaxaPorS is > 69 and < 90 ? null : $"taxa {d.TaxaPorS}";
});

Caso("travamento: sem melhora, reabre depois de ~8 s (3 s de silencio do mpv + janela de 4 s); sem ressincronizar, reabre direto", () =>
{
    var s = new Sim(T("22:12:16"));
    s.Roda(T("22:14:07"), Serie(Junta(Normal, Travamento)));
    var a = s.Eventos.Take(2).ToList();
    if (a.Count < 2 || a[0].D.Acao != AcaoDaVigia.Ressincronizar || a[1].D.Acao != AcaoDaVigia.Reabrir) return "acoes: " + s.Resumo;
    double espera = (a[1].Ms - a[0].Ms) / 1000.0;
    if (espera is < 7 or > 10) return $"esperou {espera} s";
    var direto = new Sim(T("22:12:16"), ressincronizar: false);
    direto.Roda(T("22:13:49"), Serie(Junta(Normal, Travamento)));
    return direto.Eventos.Count > 0 && direto.Eventos[0].D.Acao == AcaoDaVigia.Reabrir && direto.Ressincs == 0 ? null : "sem IPC: " + direto.Resumo;
});

Caso("travamento de 17 min: respeita os limites, desiste por um tempo, tenta de novo com espera crescente e nunca entra em laco", () =>
{
    var s = new Sim(T("22:12:16"));
    s.Roda(T("22:30:07"), Serie(Junta(Normal, Travamento)));   // 80,7/s ate o fim, como no campo
    var esperado = new[] { AcaoDaVigia.Ressincronizar, AcaoDaVigia.Reabrir, AcaoDaVigia.Reabrir, AcaoDaVigia.Desistiu,
        AcaoDaVigia.Reabrir, AcaoDaVigia.Desistiu, AcaoDaVigia.Reabrir, AcaoDaVigia.Desistiu };
    if (!s.Acoes.SequenceEqual(esperado)) return "acoes: " + s.Resumo;
    if (s.Reaberturas != 4 || s.Ressincs != 1) return $"{s.Reaberturas} reaberturas e {s.Ressincs} ressincronizacoes";
    if (s.V.Estado != EstadoDaVigia.Desistiu || s.V.Travado || !s.V.Desistiu) return "estado " + s.V.Estado;
    if (s.Negativo) return "taxa negativa";
    // nunca mais de 3 reaberturas em 10 min
    var reab = s.Eventos.Where(e => e.D.Acao == AcaoDaVigia.Reabrir).Select(e => e.Ms).ToList();
    for (int i = 0; i < reab.Count; i++) if (reab.Count(m => m >= reab[i] && m < reab[i] + 10 * 60_000) > 3) return "mais de 3 reaberturas em 10 min: " + s.Resumo;
    // as desistencias espacam: a 1.a tentativa nova ~3 min depois de desistir, a 2.a ~6 min depois da desistencia seguinte
    var des = s.Eventos.Where(e => e.D.Acao == AcaoDaVigia.Desistiu).Select(e => e.Ms).ToList();
    double e1 = (reab[2] - des[0]) / 1000.0, e2 = (reab[3] - des[1]) / 1000.0;
    if (e1 < 175 || e1 > 200 || e2 < 355 || e2 > 380) return $"esperas {e1} s e {e2} s: " + s.Resumo;
    return s.Eventos.Last().D.Desistencias == 3 ? null : "desistencias " + s.Eventos.Last().D.Desistencias;
});

Caso("recuperacao: o contador volta ao normal e a vigia marca recuperado", () =>
{
    var s = new Sim(T("22:12:16"));
    s.Roda(T("22:30:07"), Serie(Junta(Normal, Travamento)));
    s.Roda(T("22:31:00"), Serie(Junta(Recuperacao)));
    var r = s.Eventos.LastOrDefault();
    if (r.D.Acao != AcaoDaVigia.Recuperou) return "nao recuperou: " + s.Resumo;
    double quando = r.Ms / 1000.0;
    if (quando < T("22:30:27") || quando > T("22:30:47")) return $"recuperou em {quando - T("22:30:37")} s de 22:30:37";
    if (r.D.Resolveu != "sozinho" || r.D.AteRecuperarMs is not > 900_000) return $"resolveu {r.D.Resolveu}, ate {r.D.AteRecuperarMs}";
    if (s.V.Estado != EstadoDaVigia.Normal) return "estado " + s.V.Estado;
    return s.Eventos.Count(e => e.D.Acao == AcaoDaVigia.Recuperou) == 1 ? null : "recuperou mais de uma vez";
});

Caso("recuperacao pela ressincronizacao: volta em ate ~5 s e nao reabre", () =>
{
    var s = new Sim(T("22:12:16"));
    double curaEm = double.MaxValue;
    s.Roda(T("22:14:17"), (sim, x) => { if (sim.Ressincs > 0 && curaEm == double.MaxValue) curaEm = x; return x > curaEm ? 30 : Serie(Junta(Normal, Travamento))(x); });
    var r = s.Eventos.LastOrDefault();
    if (r.D.Acao != AcaoDaVigia.Recuperou || r.D.Resolveu != "ressincronizar") return "eventos: " + s.Resumo;
    return s.Reaberturas == 0 && r.D.AteRecuperarMs is >= 3000 and <= 8000 ? null : $"reaberturas {s.Reaberturas}, ate {r.D.AteRecuperarMs} ms";
});

Caso("recuperacao pela reabertura: o player novo volta bem e a vigia marca recuperado", () =>
{
    var s = new Sim(T("22:12:16"));
    s.Roda(T("22:16:00"), (sim, x) => sim.Reaberturas > 0 ? 30 : Serie(Junta(Normal, Travamento))(x));
    var r = s.Eventos.LastOrDefault();
    if (r.D.Acao != AcaoDaVigia.Recuperou || r.D.Resolveu != "reabrir") return "eventos: " + s.Resumo;
    return s.Reaberturas == 1 && s.V.Estado == EstadoDaVigia.Normal ? null : $"{s.Reaberturas} reaberturas";
});

Caso("engasgo curto que se recuperou sozinho nao dispara", () =>
{
    var s = new Sim(T("21:08:16"));
    s.Roda(T("21:09:09"), Serie(EngasgoCurto));
    return s.Eventos.Count == 0 ? null : "decidiu: " + s.Resumo;
});

Caso("engasgo curto no meio de uma live longa nao dispara (varias vezes)", () =>
{
    var s = new Sim(0);
    for (int i = 0; i < 6; i++)
    {
        double b = s.Ms / 1000.0;
        s.Roda(b + 60, x => 30);
        s.Roda(b + 70, x => 62);   // 62/s por 10 s, o pior do engasgo curto
        s.Roda(b + 130, x => 30);
    }
    return s.Eventos.Count == 0 ? null : "decidiu: " + s.Resumo;
});

// ---------------------------------------------------------------- cantos

Caso("contador que cai (player reaberto) nao gera taxa negativa nem alarme", () =>
{
    var v = new VigiaDoPlayer();
    long ms = 0, c = 0;
    for (int i = 0; i < 60; i++) { ms += 1000; c += 30; if (v.Observar(new(ms, c, 90, 60)).Acao != AcaoDaVigia.Nada) return "alarme antes de cair"; }
    for (int i = 0; i < 90; i++)
    {
        ms += 1000; c = i < 1 ? 5 : c + 30;   // caiu para 5 e segue normal
        var d = v.Observar(new(ms, c, 90, 60));
        if (d.Acao != AcaoDaVigia.Nada || d.TaxaPorS < 0) return $"decidiu {d.Acao} taxa {d.TaxaPorS} no segundo {i}";
    }
    return v.Estado == EstadoDaVigia.Normal ? null : "estado " + v.Estado;
});

Caso("contador que cai SEM reabrir so refaz a base: sem graca, sem confirmar reabertura", () =>
{
    var v = new VigiaDoPlayer();
    long ms = 0, c = 0;
    for (int i = 0; i < 40; i++) { ms += 1000; c += 30; v.Observar(new(ms, c, 90, 60)); }
    // o mpv zerou o contador sem reabrir (campo: -1467) e o travamento segue: detecta uma janela depois do zero, sem esperar 15 s de graca
    c = 0;
    DecisaoDaVigia d = default;
    int s = 0;
    while (d.Acao == AcaoDaVigia.Nada && s < 40) { s++; ms += 1000; c += 81; d = v.Observar(new(ms, c, 90, 60)); }
    if (d.Acao != AcaoDaVigia.Reabrir && d.Acao != AcaoDaVigia.Ressincronizar) return "nao detectou";
    if (s > 11) return $"detectou so {s} s depois do zero (graca indevida?)";
    return d.TaxaPorS > 0 ? null : "taxa nula";
});

Caso("contador que cai com reabertura pedida nao a confirma: so o PlayerAberto confirma", () =>
{
    var s = new Sim(0, ressincronizar: false) { NaoReabre = true };
    s.Roda(40, x => 30);
    s.Roda(60, x => 81);
    if (s.Reaberturas != 1) return "nao pediu a 1.a reabertura: " + s.Resumo;
    var v = s.V;
    // o contador cai (sem PlayerAberto): a reabertura segue "esperando"; so depois de 20 s sem confirmar a vigia passa a proxima acao
    s.ZeraContador();
    s.Roda(65, x => 81);
    if (s.Reaberturas != 1) return "reabriu de novo antes dos 20 s: " + s.Resumo;
    s.Roda(100, x => 81);
    return s.Reaberturas == 2 && !s.Negativo ? null : "acoes: " + s.Resumo;
});

Caso("FPS desconhecido (0): nao avalia, mesmo com descartes altos", () =>
{
    var s = new Sim(0) { Fps = 0 };
    s.Roda(300, x => 81);
    return s.Eventos.Count == 0 ? null : "decidiu: " + s.Resumo;
});

Caso("Hz desconhecido (0) vale 60", () =>
{
    var s = new Sim(0) { Hz = 0 };
    s.Roda(60, x => 30);
    s.Roda(100, x => 81);
    return s.Eventos.Count > 0 && s.Eventos[0].D.Hz == 60 ? null : "decidiu: " + s.Resumo;
});

Caso("60 FPS em 60 Hz (esperado 0): 45 descartes por segundo por 10 s dispara", () =>
{
    var s = new Sim(0) { Fps = 60, Hz = 60 };
    s.Roda(60, x => 2);
    s.Roda(90, x => 45);
    if (s.Eventos.Count == 0) return "nao disparou";
    var d = s.Eventos[0].D;
    return d.EsperadoPorS == 0 && Math.Abs(d.LimiarPorS - 39) < 0.01 ? null : $"esperado {d.EsperadoPorS} limiar {d.LimiarPorS}";
});

Caso("120 FPS em 144 Hz normal nao dispara; 120 em 60 Hz com os 60/s de sempre tambem nao", () =>
{
    var a = new Sim(0) { Fps = 120, Hz = 144 };
    a.Roda(300, x => 3);
    var b = new Sim(0) { Fps = 120, Hz = 60 };
    b.Roda(300, x => 60);
    return a.Eventos.Count == 0 && b.Eventos.Count == 0 ? null : $"144 Hz: {a.Resumo}; 60 Hz: {b.Resumo}";
});

Caso("ignora os primeiros 15 s depois de abrir e depois de reabrir", () =>
{
    var v = new VigiaDoPlayer();
    long c = 0;
    for (long ms = 1000; ms <= 24_000; ms += 1000) { c += 90; if (v.Observar(new(ms, c, 90, 60)).Acao != AcaoDaVigia.Nada) return $"decidiu aos {ms} ms"; }
    var s = new Sim(0, ressincronizar: false);
    s.Roda(60, x => 30);
    s.Roda(75, x => 81);   // 15 s depois de a janela ficar travada o vigia ja pediu reabrir; o player novo tem a graca
    int antes = s.Eventos.Count;
    s.Roda(s.Ms / 1000.0 + 10, x => 200);   // dentro da graca do player novo: nada
    return s.Eventos.Count == antes || s.Eventos.Skip(antes).All(e => e.D.Acao == AcaoDaVigia.Nada) ? null : "decidiu dentro da graca: " + s.Resumo;
});

Caso("limite de 3 reaberturas em 10 min entre episodios: a terceira e a ultima", () =>
{
    var s = new Sim(0, ressincronizar: false);
    s.Roda(40, x => 30);
    // episodio 1: duas reaberturas e o player novo volta bem
    s.Roda(200, (sim, x) => sim.Reaberturas >= 2 ? 30 : 81);
    if (s.Eventos.LastOrDefault().D.Acao != AcaoDaVigia.Recuperou) return "ep1 nao recuperou: " + s.Resumo;
    int depoisDoEp1 = s.Eventos.Count;
    // episodio 2: trava de novo; a terceira reabertura ainda vale, a quarta nao: desiste
    s.Roda(s.Ms / 1000.0 + 60, x => 30);
    s.Roda(s.Ms / 1000.0 + 200, x => 81);
    var ep2 = s.Eventos.Skip(depoisDoEp1).Select(e => e.D.Acao).ToList();
    if (!ep2.SequenceEqual(new[] { AcaoDaVigia.Reabrir, AcaoDaVigia.Desistiu })) return "ep2: " + string.Join(",", ep2);
    return s.Reaberturas == 3 ? null : $"{s.Reaberturas} reaberturas";
});

Caso("passados 10 min, a janela das reaberturas libera de novo", () =>
{
    var s = new Sim(0, ressincronizar: false);
    s.Roda(40, x => 30);
    s.Roda(200, (sim, x) => sim.Reaberturas >= 2 ? 30 : 81);
    s.Roda(s.Ms / 1000.0 + 11 * 60, x => 30);
    int antes = s.Reaberturas;
    s.Roda(s.Ms / 1000.0 + 200, (sim, x) => sim.Reaberturas >= antes + 2 ? 30 : 81);
    return s.Reaberturas == antes + 2 && s.Acoes.Last() == AcaoDaVigia.Recuperou ? null : $"{s.Reaberturas} reaberturas, ultima {s.Acoes.Last()}";
});

Caso("falha da ressincronizacao (pipe do mpv fora do ar): reabre na hora", () =>
{
    var v = new VigiaDoPlayer { RessincronizarDisponivel = true };
    long c = 0, ms = 0;
    DecisaoDaVigia d = default;
    for (int i = 0; i < 80 && d.Acao == AcaoDaVigia.Nada; i++) { ms += 1000; c += i < 30 ? 30 : 81; d = v.Observar(new(ms, c, 90, 60)); }
    if (d.Acao != AcaoDaVigia.Ressincronizar) return "nao pediu ressincronizar: " + d.Acao;
    var r = v.RessincronizacaoFalhou(ms + 100);
    return r.Acao == AcaoDaVigia.Reabrir && !r.Deteccao ? null : "veio " + r.Acao;
});

Caso("drop da abertura: depois da graca, os ~14 s sem avanco que a graca nova cobre nao viram acao e a ressincronizacao segue disponivel", () =>
{
    var s = new Sim(0) { Fps = 90 };
    s.V.PlayerAberto(0);
    s.Roda(30, x => 30);   // a graca de 15 s do PlayerAberto ja acabou: sem a graca nova, a parada abaixo travaria a vigia
    s.V.DescarteDaAbertura(s.Ms);   // o que o Viewer faz logo antes de mandar o drop-buffers
    s.ZeraContador();
    s.Roda(44, x => 0, avancando: false);
    s.Roda(70, x => 30);
    if (s.Eventos.Count != 0 || s.V.Estado != EstadoDaVigia.Normal) return "agiu ou detectou: " + s.Resumo;
    s.Roda(130, x => 81);   // travamento de verdade depois: a primeira acao ainda e a ressincronizacao (o limite nao foi gasto)
    return s.Eventos.Count > 0 && s.Eventos[0].D.Acao == AcaoDaVigia.Ressincronizar ? null : "veio: " + s.Resumo;
});

Caso("drop da abertura: com a vigia em episodio nao renova a graca nem atrasa a reabertura", () =>
{
    var s = new Sim(0) { Fps = 90 };
    s.V.PlayerAberto(0);
    for (int seg = 1; seg <= 60 && s.Ressincs == 0; seg++) s.Roda(seg, x => 81);
    if (s.Ressincs != 1) return "nao ressincronizou: " + s.Resumo;
    s.Roda((s.RessincEm + 4_000) / 1000.0, x => 81);
    s.V.DescarteDaAbertura(s.Ms);   // um player que abre no meio do episodio nao pode adiar a recuperacao
    s.Roda((s.RessincEm + 40_000) / 1000.0, x => 81);
    var r = s.Eventos.FirstOrDefault(e => e.D.Acao == AcaoDaVigia.Reabrir);
    if (r.D.Acao != AcaoDaVigia.Reabrir) return "nao reabriu: " + s.Resumo;
    return r.Ms - s.RessincEm <= 14_000 && s.Ressincs == 1 ? null : $"reabriu {(r.Ms - s.RessincEm) / 1000} s depois: " + s.Resumo;
});

Caso("sem avanco: o relogio do player parado por 10 s com o vídeo ja visto trava, mesmo sem FPS", () =>
{
    var s = new Sim(0) { Fps = 0 };
    s.Roda(40, x => 0);
    s.Roda(120, x => 0, avancando: false);
    var d = s.Eventos.FirstOrDefault().D;
    if (d.Acao == AcaoDaVigia.Nada || d.Motivo != "sem_avanco") return "decidiu: " + s.Resumo;
    var normal = new Sim(0) { Fps = 0 };
    normal.Roda(120, x => 0);   // Avancando desconhecido (nulo): nunca conta
    return normal.Eventos.Count == 0 ? null : "avancando nulo disparou";
});

Caso("so av alto nao dispara (o engasgo curto teve 4 s de av)", () =>
{
    var v = new VigiaDoPlayer();
    long c = 0;
    for (int i = 1; i <= 120; i++) if (v.Observar(new(i * 1000L, c += 30, 90, 60, i is > 50 and < 56 ? 4000 : 20)).Acao != AcaoDaVigia.Nada) return "disparou por av";
    return null;
});

Caso("amostras muito juntas (20 por segundo) nao pesam nem mudam a conta", () =>
{
    var v = new VigiaDoPlayer();
    long c = 0;
    for (long ms = 0; ms < 300_000; ms += 50) { c += 2; if (v.Observar(new(ms, c, 90, 60)).Acao != AcaoDaVigia.Nada) return $"disparou aos {ms} ms (40/s, normal)"; }
    return null;
});

Caso("Reiniciar (live nova) esquece os limites", () =>
{
    var s = new Sim(0, ressincronizar: false);
    s.Roda(40, x => 30);
    s.Roda(200, x => 81);
    if (s.V.Estado != EstadoDaVigia.Desistiu) return "nao desistiu antes: " + s.Resumo;
    s.V.Reiniciar();
    return s.V.Estado == EstadoDaVigia.Normal && !s.V.Travado && !s.V.Desistiu ? null : "estado " + s.V.Estado;
});

// ---------------------------------------------------------------- revisao: ressincronizacao, desistencia, causas que nao sao imagem travada

Caso("ressincronizar: o mpv fica 3 s sem quadros (descarte cai a ~0) e NAO conta como recuperado", () =>
{
    var s = new Sim(0);
    s.Roda(40, x => 30);
    s.Roda(300, (sim, x) => sim.Ressincs > 0 && x * 1000 - sim.RessincEm < 3000 ? 0 : 81);   // drop-buffers: 3 s sem quadros e volta travado
    if (s.Eventos.Any(e => e.D.Acao == AcaoDaVigia.Recuperou)) return "marcou recuperado no silencio: " + s.Resumo;
    var a = s.Acoes.Take(2).ToList();
    return a.Count == 2 && a[0] == AcaoDaVigia.Ressincronizar && a[1] == AcaoDaVigia.Reabrir ? null : "acoes: " + s.Resumo;
});

Caso("ressincronizar: o drop-buffers zera o contador e o travamento segue; reabre medindo (taxa nao nula)", () =>
{
    var s = new Sim(0);
    s.Roda(40, x => 30);
    bool zerou = false;
    s.Roda(120, (sim, x) => { if (sim.Ressincs > 0 && !zerou) { zerou = true; sim.ZeraContador(); } return 81; });
    var reab = s.Eventos.FirstOrDefault(e => e.D.Acao == AcaoDaVigia.Reabrir);
    if (reab.D.Acao != AcaoDaVigia.Reabrir) return "nao reabriu: " + s.Resumo;
    double depois = (reab.Ms - s.Eventos[0].Ms) / 1000.0;
    // a 1.a janela do pos-ressincronizacao foi medida: reabre de 8 a ~16 s depois, nunca com 15 s de graca a mais
    return depois is >= 8 and <= 16 && reab.D.TaxaPorS > 60 ? null : $"reabriu {depois} s depois, taxa {reab.D.TaxaPorS}";
});

Caso("ressincronizar: recuperou e travou de novo em menos de 60 s vai direto para reabrir (1 ressincronizacao por 2 min)", () =>
{
    var s = new Sim(0);
    s.Roda(40, x => 30);
    double curaEm = -1, volta = -1;
    s.Roda(220, (sim, x) =>
    {
        if (sim.Ressincs > 0 && curaEm < 0) curaEm = x;
        if (curaEm > 0 && x > curaEm + 25 && volta < 0) volta = x;   // trava de novo 25 s depois de curar
        return curaEm < 0 || volta > 0 ? 81 : 30;
    });
    var a = s.Acoes.ToList();
    if (a.Count < 3 || a[0] != AcaoDaVigia.Ressincronizar || a[1] != AcaoDaVigia.Recuperou) return "acoes: " + s.Resumo;
    return a[2] == AcaoDaVigia.Reabrir && s.Ressincs == 1 ? null : "depois de recuperar por ressincronizacao: " + s.Resumo;
});

Caso("desistiu: tenta de novo mais tarde (nunca para sempre) e a reabertura que nunca acontece nao trava a vigia", () =>
{
    var s = new Sim(0, ressincronizar: false) { NaoReabre = true };   // o player nunca reabre (Reopen sem efeito)
    s.Roda(40, x => 30);
    s.Roda(40 + 900, x => 81);
    var a = s.Acoes.ToList();
    if (a.Count < 5 || !a.Take(3).SequenceEqual(new[] { AcaoDaVigia.Reabrir, AcaoDaVigia.Reabrir, AcaoDaVigia.Desistiu })) return "acoes: " + s.Resumo;
    return a.Skip(3).Contains(AcaoDaVigia.Reabrir) ? null : "nao tentou de novo depois de desistir: " + s.Resumo;
});

Caso("desistiu e a taxa voltou ao normal: marca recuperado (sozinho) e zera a espera", () =>
{
    var s = new Sim(0, ressincronizar: false);
    s.Roda(40, x => 30);
    s.Roda(130, x => 81);
    if (s.V.Estado != EstadoDaVigia.Desistiu) return "nao desistiu: " + s.Resumo;
    s.Roda(160, x => 30);
    var r = s.Eventos.Last();
    return r.D.Acao == AcaoDaVigia.Recuperou && r.D.Resolveu == "sozinho" && r.D.Desistencias >= 1 && s.V.Estado == EstadoDaVigia.Normal ? null : "eventos: " + s.Resumo;
});

Caso("decodificador descartando (PC fraco): nao age, mesmo com a exibicao a 81/s", () =>
{
    var s = new Sim(0) { DecPorS = 3 };
    s.Roda(40, x => 30);
    s.Roda(200, x => 81);
    return s.Eventos.Count == 0 ? null : "agiu com o decodificador descartando: " + s.Resumo;
});

Caso("SRT perdendo muito (6 pacotes/s = 60 por janela): nao age e avisa UMA vez por episodio", () =>
{
    var s = new Sim(0) { SrtPorS = 6 };
    s.Roda(40, x => 30);
    s.Roda(200, x => 81);
    if (s.Eventos.Count != 0) return "agiu com o SRT descartando: " + s.Resumo;
    if (s.Bloqueios.Count != 1 || s.Bloqueios[0].Causa != "rede" || s.Bloqueios[0].Quantidade < VigiaDoPlayer.LimiteSrtNaJanela) return "avisos: " + string.Join(";", s.Bloqueios);
    s.Roda(260, x => 30);          // a imagem volta ao normal: rearma o aviso
    s.Roda(400, x => 81);
    return s.Eventos.Count == 0 && s.Bloqueios.Count == 2 ? null : $"segundo episodio: {s.Bloqueios.Count} avisos, {s.Resumo}";
});

Caso("SRT com perda esparsa (campo: ~11 pacotes por janela de 10 s a 80 ms): a vigia detecta e age", () =>
{
    var s = new Sim(0) { SrtPorS = 1.1 };
    s.Roda(40, x => 30);
    s.Roda(100, x => 81);
    return s.Eventos.Count > 0 && s.Eventos[0].D.Deteccao && s.Bloqueios.Count == 0 ? null : "nao agiu com perda esparsa: " + s.Resumo;
});

Caso("decodificador e SRT em 0 (campo): age normalmente", () =>
{
    var s = new Sim(0);
    s.Roda(40, x => 30);
    s.Roda(100, x => 81);
    return s.Eventos.Count > 0 ? null : "nao agiu";
});

Caso("fps: pico do estimated-vf-fps nao infla o limiar (mediana da janela)", () =>
{
    var s = new Sim(0) { FpsEm = ms => ms / 1000 % 5 == 0 ? 150 : 90 };   // 1 amostra em 5 mede 150 (rajada depois do soluco)
    s.Roda(40, x => 30);
    s.Roda(100, x => 75);   // acima do limiar de 90 FPS (69), abaixo do de 150 FPS (129)
    return s.Eventos.Count > 0 ? null : "o pico de fps escondeu o travamento";
});

Caso("fps: com fps anunciado, o medido fica limitado a anunciado + 2%", () =>
{
    var s = new Sim(0) { Fps = 150, FpsAnunciado = 90 };   // mede 150 sempre, anunciado 90: limite 91 (limiar 70)
    s.Roda(40, x => 30);
    s.Roda(100, x => 81);
    return s.Eventos.Count > 0 && s.Eventos[0].D.Fps == 91 ? null : "fps " + (s.Eventos.Count > 0 ? s.Eventos[0].D.Fps : -1) + ": " + s.Resumo;
});

Caso("fps: com 93-99 medidos e 90 anunciados, o travamento de 72 a 77/s ainda e detectado (ruido de +-10/s por segundo)", () =>
{
    foreach (int medido in new[] { 93, 99, 150 })
        foreach (double media in new[] { 73.0, 75.0, 77.0 })
            for (int semente = 1; semente <= 5; semente++)
            {
                var rnd = new Random(semente);
                var s = new Sim(0) { Fps = medido, FpsAnunciado = 90 };
                s.Roda(40, x => 30);
                s.Roda(130, x => media + (rnd.NextDouble() * 20 - 10));
                if (s.Eventos.Count == 0 || !s.Eventos[0].D.Deteccao) return $"medido {medido}, media {media}, semente {semente}: nao detectou";
                if (s.Eventos[0].D.LimiarPorS > 70.1) return $"limiar {s.Eventos[0].D.LimiarPorS} (esperado 70)";
            }
    return null;
});

Caso("fps: sem medida do mpv usa o anunciado", () =>
{
    var s = new Sim(0) { Fps = 0, FpsAnunciado = 90 };
    s.Roda(40, x => 30);
    s.Roda(100, x => 81);
    return s.Eventos.Count > 0 && s.Eventos[0].D.Fps == 90 ? null : "nao usou o anunciado: " + s.Resumo;
});

Caso("engasgo realista: 130 descartes/s concentrados em 4 s no meio de 30/s nao dispara, em qualquer alinhamento da janela", () =>
{
    for (int fase = 0; fase < 10; fase++)
    {
        var s = new Sim(0);
        s.Roda(100 + fase, x => 30);
        double ini = s.Ms / 1000.0;
        s.Roda(ini + 4, x => 130);
        s.Roda(ini + 60, x => 30);
        if (s.Eventos.Count != 0) return $"fase {fase}: " + s.Resumo;
    }
    return null;
});

Caso("janela minimizada ou escondida: nao alimenta, nao age; ao voltar, refaz a base e da a graca", () =>
{
    var s = new Sim(0, ressincronizar: false);
    s.Roda(40, x => 30);
    s.Oculto = true;
    s.Roda(200, x => 81);   // escondido por 2 min com o descarte alto (o mpv descarta de proposito)
    if (s.Eventos.Count != 0) return "agiu escondido: " + s.Resumo;
    s.Oculto = false;
    long voltouEm = s.Ms;
    s.Roda(s.Ms / 1000.0 + 20, x => 81);   // 20 s depois de voltar ainda esta na graca (15 s) + janela: nada
    if (s.Eventos.Count != 0) return "agiu antes da graca e da janela: " + s.Resumo;
    s.Roda(s.Ms / 1000.0 + 15, x => 81);   // passada a graca e uma janela cheia, o travamento real e tratado
    return s.Eventos.Count > 0 ? null : "nao agiu depois de voltar";
});

Caso("amostras esparsas (5 s entre uma e outra): nao da para separar as partes da janela, entao nao detecta", () =>
{
    var s = new Sim(0) { Passo = 5000 };
    s.Roda(100, x => 30);
    s.Roda(400, x => 81);
    return s.Eventos.Count == 0 ? null : "detectou sem poder checar as partes: " + s.Resumo;
});

Caso("reabertura nova tentativa: a decisao leva a taxa da janela (nao 0/s) e a marca de nova tentativa", () =>
{
    var s = new Sim(T("22:12:16"));
    s.Roda(T("22:30:07"), Serie(Junta(Normal, Travamento)));
    var novas = s.Eventos.Where(e => e.D.NovaTentativa).ToList();
    if (novas.Count == 0) return "nenhuma nova tentativa: " + s.Resumo;
    var ruim = novas.FirstOrDefault(e => e.D.TaxaPorS < 69 || e.D.Acao != AcaoDaVigia.Reabrir);
    return ruim.D.Acao == AcaoDaVigia.Nada ? null : $"nova tentativa com taxa {ruim.D.TaxaPorS}";
});

Caso("episodio novo menos de 10 min depois de recuperar nao zera a espera crescente nem as desistencias; depois de 10 min limpos, zera", () =>
{
    DecisaoDaVigia UltimaDesistencia(Sim x) => x.Eventos.Last(e => e.D.Acao == AcaoDaVigia.Desistiu).D;
    // episodio 1: desiste; recupera; episodio 2 logo depois: a desistencia dele e a 2a
    var s = new Sim(0, ressincronizar: false);
    s.Roda(40, x => 30);
    s.Roda(130, x => 81);
    if (s.V.Estado != EstadoDaVigia.Desistiu) return "nao desistiu: " + s.Resumo;
    s.Roda(160, x => 30);
    if (s.Eventos.Last().D.Acao != AcaoDaVigia.Recuperou) return "nao recuperou: " + s.Resumo;
    s.Roda(s.Ms / 1000.0 + 20, x => 30);
    s.Roda(s.Ms / 1000.0 + 150, x => 81);
    if (s.V.Estado != EstadoDaVigia.Desistiu || UltimaDesistencia(s).Desistencias != 2) return $"2o episodio logo depois: desistencias {UltimaDesistencia(s).Desistencias} (esperado 2): " + s.Resumo;
    // controle: com 11 min limpos no meio, o episodio novo recomeca do zero
    var c = new Sim(0, ressincronizar: false);
    c.Roda(40, x => 30);
    c.Roda(130, x => 81);
    c.Roda(160, x => 30);
    c.Roda(c.Ms / 1000.0 + 11 * 60, x => 30);
    c.Roda(c.Ms / 1000.0 + 150, x => 81);
    return c.V.Estado == EstadoDaVigia.Desistiu && UltimaDesistencia(c).Desistencias == 1 ? null : $"controle: desistencias {UltimaDesistencia(c).Desistencias} (esperado 1)";
});

Caso("teto da sessao: episodios que vem e vao (trava, volta, trava...) nunca passam de 6 reaberturas por hora", () =>
{
    var s = new Sim(0, ressincronizar: false);
    s.Roda(40, x => 30);
    for (int ciclo = 0; ciclo < 48; ciclo++)   // 48 ciclos de 150 s = 2 h
    {
        double ini = s.Ms / 1000.0; int base0 = s.Reaberturas;
        s.Roda(ini + 150, (sim, x) => x - ini < 100 && sim.Reaberturas == base0 ? 81 : 30);   // trava ate a vigia reabrir (ou 100 s); depois normal
    }
    var reab = s.Eventos.Where(e => e.D.Acao == AcaoDaVigia.Reabrir).Select(e => e.Ms).ToList();
    int pior = 0;
    foreach (long m in reab) pior = Math.Max(pior, reab.Count(o => o >= m && o < m + 60 * 60_000));
    int pior10 = 0;
    foreach (long m in reab) pior10 = Math.Max(pior10, reab.Count(o => o >= m && o < m + 10 * 60_000));
    if (pior > VigiaDoPlayer.MaxReaberturasPorHora) return $"{pior} reaberturas em 1 h (teto {VigiaDoPlayer.MaxReaberturasPorHora}): " + s.Resumo;
    if (pior10 > VigiaDoPlayer.MaxReaberturasPorJanela) return $"{pior10} reaberturas em 10 min";
    return pior >= 3 ? null : $"so {pior} reaberturas em 1 h: " + s.Resumo;
});

Caso("player aberto por outro caminho enquanto espera a ressincronizacao: conta como reabertura confirmada (mede a partir da, sem reabrir de novo logo)", () =>
{
    var s = new Sim(0);
    s.Roda(40, x => 30);
    while (s.Eventos.Count == 0 && s.Ms < 200_000) s.Roda(s.Ms / 1000.0 + 1, x => 81);   // para no segundo da ressincronizacao
    if (s.Eventos.Count == 0 || s.Eventos[0].D.Acao != AcaoDaVigia.Ressincronizar) return "nao ressincronizou: " + s.Resumo;
    long abriuEm = s.Ms + 1000;
    s.PedeReabrir = true;   // outro caminho (troca de tamanho, queda do Direct3D) reabre o player; o contador recomeca
    s.Roda(s.Ms / 1000.0 + 40, x => 81);
    var reab = s.Eventos.FirstOrDefault(e => e.D.Acao == AcaoDaVigia.Reabrir);
    if (reab.D.Acao != AcaoDaVigia.Reabrir) return "nunca reabriu: " + s.Resumo;
    double depois = (reab.Ms - abriuEm) / 1000.0;
    return depois >= 15 ? null : $"reabriu {depois} s depois da abertura (a graca e de 15 s): " + s.Resumo;
});

Caso("reabertura adiada (janela minimizada na hora): nao gasta a reabertura do episodio nem os tetos; reabre medindo depois", () =>
{
    var s = new Sim(0);
    s.Roda(40, x => 30);
    while (s.Eventos.Count == 0 && s.Ms < 200_000) s.Roda(s.Ms / 1000.0 + 1, x => 81);
    if (s.Eventos[0].D.Acao != AcaoDaVigia.Ressincronizar) return "nao ressincronizou: " + s.Resumo;
    var f = s.V.RessincronizacaoFalhou(s.Ms);   // o IPC falhou, 2 s depois: a vigia manda reabrir
    if (f.Acao != AcaoDaVigia.Reabrir) return "nao mandou reabrir: " + f.Acao;
    s.V.ReaberturaAdiada(s.Ms);                  // o app viu a janela minimizada e nao reabriu
    s.Roda(s.Ms / 1000.0 + 14, x => 81);   // antes da 2a reabertura legitima (graca de 15 s mais uma janela)
    var reab = s.Eventos.Where(e => e.D.Acao == AcaoDaVigia.Reabrir).ToList();
    if (reab.Count != 1 || reab[0].D.ReaberturasNoEpisodio != 1) return $"reaberturas {reab.Count}, no episodio {(reab.Count > 0 ? reab[0].D.ReaberturasNoEpisodio : -1)}: " + s.Resumo;
    return null;
});

Caso("ainda travado depois de detectar: salto do contador ou rede piorando nao gastam reabertura", () =>
{
    var s = new Sim(0, ressincronizar: false);
    s.Roda(40, x => 30);
    while (s.Reaberturas == 0 && s.Ms < 200_000) s.Roda(s.Ms / 1000.0 + 1, x => 81);
    if (s.Reaberturas != 1) return $"primeira reabertura: {s.Reaberturas}: " + s.Resumo;
    s.SrtPorS = 6;                       // a rede piora depois da reabertura, com a imagem ainda a 81/s
    s.Roda(s.Ms / 1000.0 + 90, x => 81);
    if (s.Reaberturas != 1) return $"reabriu com a rede descartando: {s.Reaberturas}: " + s.Resumo;
    var c = new Sim(0, ressincronizar: false);   // engasgo curto na janela da reabertura: as tres partes nao passam
    c.Roda(40, x => 30);
    while (c.Reaberturas == 0 && c.Ms < 200_000) c.Roda(c.Ms / 1000.0 + 1, x => 81);
    c.Roda(c.Ms / 1000.0 + 30, (sim, x) => x % 10 < 4 ? 130 : 20);   // media ~70/s, mas so 4 de cada 10 s altos
    return c.Reaberturas == 1 ? null : $"reabriu por media sem as tres partes: {c.Reaberturas}: " + c.Resumo;
});

Caso("aviso 'nao agi': um por episodio bloqueado, mesmo com a taxa oscilando; rearma depois de uma janela inteira sem parecer travada", () =>
{
    var s = new Sim(0) { SrtPorS = 6 };
    s.Roda(40, x => 30);
    s.Roda(100, x => 81);
    s.Roda(s.Ms / 1000.0 + 1, x => 30);   // um segundo normal no meio
    s.Roda(s.Ms / 1000.0 + 60, x => 81);
    if (s.Bloqueios.Count != 1) return $"{s.Bloqueios.Count} avisos no mesmo episodio";
    s.Roda(s.Ms / 1000.0 + 30, x => 30);  // bem mais de uma janela limpa
    s.Roda(s.Ms / 1000.0 + 60, x => 81);
    return s.Bloqueios.Count == 2 ? null : $"{s.Bloqueios.Count} avisos (esperado 2)";
});

Caso("desistencias: as do episodio e as acumuladas vem em campos separados", () =>
{
    var s = new Sim(0, ressincronizar: false);
    s.Roda(40, x => 30);
    s.Roda(130, x => 81);
    var d1 = s.Eventos.Last(e => e.D.Acao == AcaoDaVigia.Desistiu).D;
    s.Roda(160, x => 30);
    s.Roda(s.Ms / 1000.0 + 20, x => 30);
    s.Roda(s.Ms / 1000.0 + 150, x => 81);   // episodio 2 menos de 10 min depois: acumula
    var d2 = s.Eventos.Last(e => e.D.Acao == AcaoDaVigia.Desistiu).D;
    return d1.DesistenciasNoEpisodio == 1 && d1.Desistencias == 1 && d2.DesistenciasNoEpisodio == 1 && d2.Desistencias == 2 ? null
        : $"episodio1 {d1.DesistenciasNoEpisodio}/{d1.Desistencias}, episodio2 {d2.DesistenciasNoEpisodio}/{d2.Desistencias}";
});

Caso("avaliacao do Reiniciar zera a espera crescente", () =>
{
    var s = new Sim(0, ressincronizar: false);
    s.Roda(40, x => 30);
    s.Roda(200, x => 81);
    s.V.Reiniciar();
    return s.V.Estado == EstadoDaVigia.Normal ? null : "estado " + s.V.Estado;
});

foreach (var l in linhas) Console.WriteLine(l);
return falhas == 0 ? 0 : 1;

// o player simulado: uma amostra por segundo; quando a vigia manda reabrir, o contador do player novo recomeça em 0 e o player avisa a vigia que abriu
sealed class Sim
{
    public readonly VigiaDoPlayer V = new();
    public readonly List<(long Ms, DecisaoDaVigia D)> Eventos = new();
    public int Fps = 90, Hz = 60, FpsAnunciado, Reaberturas, Ressincs;
    public Func<long, int>? FpsEm;
    public bool PedeReabrir, NaoReabre, Oculto, _estavaOculto;
    public double DecPorS, SrtPorS;
    public int Passo = 1000;
    public readonly List<BloqueioDaVigia> Bloqueios = new();
    public long RessincEm;
    double _contador, _dec, _srt;
    public long Ms;
    public bool Negativo;

    public Sim(double inicioSeg, bool ressincronizar = true) { Ms = (long)(inicioSeg * 1000); V.RessincronizarDisponivel = ressincronizar; }

    /// <summary>O contador do mpv zera sem o player reabrir (visto no campo).</summary>
    public void ZeraContador() => _contador = 0;

    public void Roda(double ateSeg, Func<Sim, double, double> taxa, bool avancando = true)
    {
        while (Ms < (long)(ateSeg * 1000))
        {
            Ms += Passo;
            if (PedeReabrir) { PedeReabrir = false; _contador = 0; V.PlayerAberto(Ms); }
            _contador += taxa(this, Ms / 1000.0) * Passo / 1000.0;
            _dec += DecPorS * Passo / 1000.0; _srt += SrtPorS * Passo / 1000.0;
            if (Oculto) { _estavaOculto = true; continue; }
            if (_estavaOculto) { _estavaOculto = false; V.JanelaVoltou(Ms); continue; }   // o que o Viewer faz
            int fps = FpsEm?.Invoke(Ms) ?? Fps;
            var d = V.Observar(new AmostraDaVigia(Ms, (long)_contador, fps, Hz, 20, avancando ? null : false, (long)_dec, (long)_srt, FpsAnunciado));
            if (V.TomarBloqueio() is { } bq) Bloqueios.Add(bq);
            if (d.Acao == AcaoDaVigia.Nada) continue;
            Eventos.Add((Ms, d));
            if (d.Acao == AcaoDaVigia.Reabrir) { Reaberturas++; PedeReabrir = !NaoReabre; }
            if (d.Acao == AcaoDaVigia.Ressincronizar) { Ressincs++; RessincEm = Ms; }
            if (d.TaxaPorS < 0) Negativo = true;
        }
    }

    public void Roda(double ateSeg, Func<double, double> taxa, bool avancando = true) => Roda(ateSeg, (_, x) => taxa(x), avancando);
    public IEnumerable<AcaoDaVigia> Acoes => Eventos.Select(e => e.D.Acao);
    public string Resumo => string.Join(",", Eventos.Select(e => $"{e.D.Acao}@{e.Ms / 1000 % 86400 / 3600:00}:{e.Ms / 1000 % 3600 / 60:00}:{e.Ms / 1000 % 60:00}"));
}

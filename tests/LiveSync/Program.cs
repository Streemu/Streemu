using System.Diagnostics;
using System.Runtime.InteropServices;
using Streemu.Media;

Console.OutputEncoding = new System.Text.UTF8Encoding(false);
if (args.Contains("--media")) return await MediaCheck.Run(args);
if (args.Contains("--telemetria")) return await TelemetryCheck.Run();
if (args.Contains("--engasgo")) return EngasgoCheck.Run(args);
if (args.Contains("--alt-tab")) return AltTabCheck.Run(args);

var failures = 0;
void Check(string name, Action test)
{
    try { test(); Console.WriteLine("OK    " + name); }
    catch (Exception e) { failures++; Console.WriteLine("FALHA " + name + ": " + e.Message); }
}
void Require(bool value, string why) { if (!value) throw new Exception(why); }

Check("fila-saudavel-preserva-pcm", () =>
{
    var b = new LiveAudioBuffer(400, 4);
    byte[] input = Enumerable.Range(1, 200).Select(i => (byte)i).ToArray(), result = new byte[200];
    b.Push(input); b.Read(result, result.Length);
    Require(input.SequenceEqual(result) && b.Counts.Dropped == 0, "Alterou som sem sobrecarga.");
});
Check("sobrecarga-preserva-som-recente", () =>
{
    var b = new LiveAudioBuffer(40, 4);
    b.Push(Enumerable.Repeat((byte)1, 32).ToArray()); b.Push(Enumerable.Repeat((byte)2, 32).ToArray());
    var result = new byte[40]; b.Read(result, 40);
    Require(result.Take(8).All(x => x == 1) && result.Skip(8).All(x => x == 2) && b.Counts.Dropped == 24, "Preservou som velho ou perdeu duração.");
});
Check("retomada-buraco-antes-do-som", () =>
{
    var b = new LiveAudioBuffer(400, 4); b.Push(Enumerable.Repeat((byte)7, 200).ToArray());
    var result = new List<byte>();
    for (int behind = 800; behind > 0; behind -= 40) { var chunk = new byte[40]; b.Read(chunk, behind); result.AddRange(chunk); }
    Require(result.Take(600).All(x => x == 0) && result.Skip(600).All(x => x == 7), "Som recente foi encaixado no começo do atraso.");
});
Check("pacote-enorme-e-alinhamento", () =>
{
    var b = new LiveAudioBuffer(40, 4); b.Push(Enumerable.Range(0, 101).Select(i => (byte)i).ToArray());
    var result = new byte[40]; b.Read(result, 40);
    Require(result.SequenceEqual(Enumerable.Range(60, 40).Select(i => (byte)i)), "Não limitou/alinhar a fila.");
});
Check("falha-do-pipe-antigo-nao-desliga-o-novo", () =>
{
    using var old = new BlockingSink(); using var next = new CollectSink(); using var p = new LiveAudioPacer();
    p.Attach(old); Require(old.Entered.Wait(2000), "Não entrou na escrita antiga.");
    p.Attach(next); p.Push(new byte[AudioPump.BytesPerSecond / 10]); old.Release.Set();
    Require(SpinWait.SpinUntil(() => next.Count > 0, 2000), "A falha antiga desligou o destino novo.");
    Require(p.Snapshot()["pipe_ligado"]!.GetValue<bool>(), "O destino novo ficou desligado.");
});
Check("pacer-se-recupera-sem-reabrir-stream", () =>
{
    // Bloqueia a 2ª escrita: o relógio só começa depois da 1ª escrita aceita (um ffmpeg novo que ainda abre não gera dívida).
    using var sink = new BlockingSink(throws: false, blockAt: 2); using var p = new LiveAudioPacer();
    p.Attach(sink); Require(sink.Entered.Wait(2000), "Não bloqueou.");
    for (int i = 0; i < 40; i++) { p.Push(new byte[AudioPump.BytesPerSecond / 50]); Thread.Sleep(20); }
    sink.Release.Set();
    Require(SpinWait.SpinUntil(() => p.Snapshot()["retomadas_apos_bloqueio"]!.GetValue<long>() > 0, 3000), "Não recuperou o relógio.");
    var s = p.Snapshot();
    Require(s["epoca"]!.GetValue<int>() == 1 && s["escritas_bloqueadas"]!.GetValue<long>() > 0, "Recuperou trocando de stream.");
});
Check("fila-de-conteudo-persistente-se-realinha-sem-trocar-pipe", () =>
{
    using var sink = new CollectSink(); using var p = new LiveAudioPacer(); p.Attach(sink);
    var clock = Stopwatch.StartNew(); var packet = new byte[AudioPump.BytesPerSecond / 25];
    // Produção propositalmente duas vezes mais rápida: fila cheia com relógio do pipe em dia.
    while (clock.Elapsed.TotalSeconds < 6 && p.Snapshot()["correcoes_fila_persistente"]!.GetValue<long>() == 0) { p.Push(packet); Thread.Sleep(20); }
    var snapshot = p.Snapshot();
    Require(snapshot["correcoes_fila_persistente"]!.GetValue<long>() == 1 && snapshot["epoca"]!.GetValue<int>() == 1,
        "Não corrigiu a fila, corrigiu em repetição ou trocou o pipe.");
});
void RealTimeSinkCase(SlowOpenSink sink, bool expectReanchor)
{
    using var p = new LiveAudioPacer(); p.Attach(sink);
    var clock = Stopwatch.StartNew(); long pushed = 0; var packet = new byte[AudioPump.BytesPerSecond / 50]; MemoryMarshal.Cast<byte, float>(packet.AsSpan()).Fill(0.5f);
    long zeroMid = 0, silenceMid = 0, droppedMid = 0, realMid = 0; bool mid = false;
    while (clock.Elapsed.TotalSeconds < 8)
    {
        while (pushed * 1000 / AudioPump.BytesPerSecond < clock.ElapsedMilliseconds) { p.Push(packet); pushed += packet.Length; }
        if (!mid && clock.Elapsed.TotalSeconds >= 5)
        {
            mid = true; var m = p.Snapshot(); (zeroMid, realMid) = (sink.Zero, sink.Real);
            silenceMid = m["silencio_inserido_ms"]!.GetValue<long>(); droppedMid = m["descartado_ms"]!.GetValue<long>();
        }
        Thread.Sleep(5);
    }
    var e = p.Snapshot(); long zero = sink.Zero - zeroMid, real = sink.Real - realMid;
    long silence = e["silencio_inserido_ms"]!.GetValue<long>() - silenceMid, dropped = e["descartado_ms"]!.GetValue<long>() - droppedMid;
    Console.WriteLine($"      últimos 3 s: som real {real * 1000 / AudioPump.BytesPerSecond} ms, zeros {zero * 1000 / AudioPump.BytesPerSecond} ms, silêncio inserido {silence} ms, descartado {dropped} ms, relógio reancorado {e["relogio_reancorado"]}");
    Require(real > zero * 9, $"Depois da abertura o som virou silêncio (real {real}, zeros {zero}).");
    Require(silence < 300 && dropped < 300, $"Silêncio/descarte continuam subindo (silêncio {silence} ms, descartado {dropped} ms).");
    if (expectReanchor) Require(e["relogio_reancorado"]!.GetValue<long>() >= 1, "A dívida persistente não re-ancorou o relógio.");
}
// Alt+Tab real (2026-11-17): o ffmpeg novo só lê o stdin depois de ~1,3 s e então consome em tempo real.
Check("ffmpeg-novo-que-demora-a-ler-nao-vira-silencio-permanente", () =>
{
    using var sink = new SlowOpenSink(TimeSpan.FromMilliseconds(1300), periodicStallEvery: 50, periodicStall: TimeSpan.FromMilliseconds(150));
    RealTimeSinkCase(sink, expectReanchor: false);
});
// A 1ª escrita cabe no buffer do pipe (não bloqueia); a dívida nasce depois, de uma parada no meio, e o ffmpeg
// segue em tempo real com travadas de ~150 ms (~3 escritas bloqueadas/s no campo): exercita a re-ancoragem.
Check("divida-persistente-com-escritas-lentas-reancora-o-relogio", () =>
{
    using var sink = new SlowOpenSink(TimeSpan.Zero, stallAt: 10, stall: TimeSpan.FromMilliseconds(1500), periodicStallEvery: 50, periodicStall: TimeSpan.FromMilliseconds(150));
    RealTimeSinkCase(sink, expectReanchor: true);
});
// Contrato com o evento "som travado" (Telemetria/SomTravado.cs): o snapshot de verdade do pacer tem toda chave que a regra lê. Renomear um campo sem
// mudar a regra a zeraria em silêncio, com todo teste verde.
Check("snapshot-do-pacer-tem-as-chaves-do-som-travado", () =>
{
    using var p = new LiveAudioPacer();
    var audio = p.Snapshot();
    foreach (var k in Streemu.Telemetria.SomTravado.ChavesDoAudio) Require(audio.ContainsKey(k), $"O snapshot do pacer perdeu a chave '{k}', que o SomTravado lê: renomeie nos dois lados.");
    var sync = new System.Text.Json.Nodes.JsonObject { ["estado"] = "captura", ["audio"] = audio };
    Require(Streemu.Telemetria.SomTravado.AmostraDe(sync, 1) is { PipeLigado: false }, "O SomTravado não leu a amostra do snapshot do pacer.");
});
// O engasgo do host (a live presa a ~1 FPS): duas paradas em seguida e o ffmpeg volta a aceitar na hora. Ele paga o atraso; reancorar aqui perderia 2,5 s de relógio.
Check("engasgo-duplo-que-volta-a-aceitar-rapido-nao-perde-tempo", () =>
{
    using var sink = new StallingSink((10, 700), (12, 1800)); using var p = new LiveAudioPacer();
    p.Attach(sink); Thread.Sleep(5000);
    // os dois números saem de instantes vizinhos, não do mesmo: a folga cobre a escrita em voo e um Thread.Sleep atrasado do PC ocupado
    double esperado = sink.SinceFirst.TotalMilliseconds; long escrito = sink.Count * 1000 / AudioPump.BytesPerSecond;
    var s = p.Snapshot();
    Console.WriteLine($"      {esperado:0} ms desde a 1ª escrita, {escrito} ms de som escritos, pior atraso {s["pior_atraso_pacer_ms"]} ms");
    Require(s["pior_atraso_pacer_ms"]!.GetValue<long>() >= 1800, "O engasgo não aconteceu.");
    Require(s["relogio_reancorado"]!.GetValue<long>() == 0, "Reancorou sem deixar o ffmpeg pagar.");
    Require(Math.Abs(esperado - escrito) < 150, $"O relógio perdeu tempo: {esperado:0} ms de relógio e {escrito} ms de som.");
});
// Abertura 300 ms atrasada: a dívida fica em 300 ms, estável e sem reancorar. A perda que vem depois, no meio da live, tem que pedir a reabertura do mesmo jeito.
Check("perda-no-meio-da-live-com-divida-estavel-desde-a-abertura", () =>
{
    using var sink = new SlowOpenSink(TimeSpan.Zero, 200, TimeSpan.FromMilliseconds(1500), abertura: TimeSpan.FromMilliseconds(300)); using var p = new LiveAudioPacer(); p.Attach(sink);
    Thread.Sleep(3500);
    var s = p.Snapshot(); long divida = s["atraso_pacer_ms"]!.GetValue<long>();
    Require(divida is >= 150 and < 500 && s["relogio_reancorado"]!.GetValue<long>() == 0, $"A dívida da abertura não ficou estável ({divida} ms).");
    Require(SpinWait.SpinUntil(() => p.TirarRelogioPerdido(), 8000), "A perda no meio da live não pediu reabertura.");
});
Check("perda-no-meio-da-live-pede-reabertura-e-a-da-abertura-nao", () =>
{
    // Os três ffmpeg só aceitam em tempo real depois da parada, então os três reancoram; o que muda é quando a parada acontece. Correm juntos para não somar a espera.
    static SlowOpenSink Sink(int stallAt) => new(TimeSpan.Zero, stallAt, TimeSpan.FromMilliseconds(1500));
    using var sMeio = Sink(200); using var sAbertura = Sink(10); using var sTrocado = Sink(200); using var novo = new CollectSink();
    using var meio = new LiveAudioPacer(); using var abertura = new LiveAudioPacer(); using var trocado = new LiveAudioPacer();
    meio.Attach(sMeio); abertura.Attach(sAbertura); trocado.Attach(sTrocado);
    static long N(LiveAudioPacer p, string campo) => p.Snapshot()[campo]!.GetValue<long>();
    Require(!meio.TirarRelogioPerdido(), "Pediu reabertura antes de perder tempo.");
    Require(SpinWait.SpinUntil(() => N(meio, "relogio_perdido") == 1 && N(trocado, "relogio_perdido") == 1, 15000), "A perda no meio da live não foi contada.");
    Require(N(abertura, "relogio_reancorado") == 1 && N(abertura, "relogio_perdido") == 0 && !abertura.TirarRelogioPerdido(), "A reancoragem da abertura pediu reabertura: viraria laço.");
    Require(meio.TirarRelogioPerdido() && !meio.TirarRelogioPerdido(), "Tem que pedir a reabertura uma vez só.");
    trocado.Attach(novo);
    Require(!trocado.TirarRelogioPerdido(), "A perda do ffmpeg antigo pediu a reabertura do novo.");
});
// As três aberturas abaixo protegem contra laço de reabertura em QUALQUER regra futura que leia a recuperação da abertura como perda (hoje só o `emDia` pede reabertura).
// Um critério "pagou parte da dívida" foi tentado em 2026-12-10 e retirado: cada revisão achou uma abertura lenta que ele lia como perda (docs/DESCOBERTAS.md).
// O Alt+Tab (alt-tab-som-volta): o ffmpeg novo fica ~1,5 s sem ler e, ao abrir, paga em rajada o que o `-thread_queue_size 64` guardou (~640 ms), tudo nos primeiros ~2 s. É a recuperação da
// abertura: o que sobra ainda reancora (o ffmpeg dita o ritmo), mas nenhum pedido de reabertura, senão cada Alt+Tab reabriria a captura.
Check("abertura-que-paga-em-rajada-nos-primeiros-segundos-nao-pede-reabertura", () =>
{
    using var sink = new PagaDepoisPrendeSink(stallAt: 3, stall: TimeSpan.FromMilliseconds(1500), pagaMs: 640); using var p = new LiveAudioPacer(); p.Attach(sink);
    Require(SpinWait.SpinUntil(() => p.Snapshot()["relogio_reancorado"]!.GetValue<long>() >= 1, 15000), "A dívida que sobrou da abertura não reancorou.");
    Require(p.Snapshot()["relogio_perdido"]!.GetValue<long>() == 0 && !p.TirarRelogioPerdido(), "A recuperação da abertura (pagou ~640 ms nos primeiros 2 s) foi lida como perda no meio da live: reabriria a captura depois de cada Alt+Tab.");
});
// O ffmpeg novo que trava mais de 3 s logo depois da 1ª escrita aceita (a carência de 3 s do `emDia` acaba no meio da trava) e depois paga em rajada o que guardou. É a abertura
// lenta, não um relógio solto que se recuperou: se uma regra a lesse como perda, a captura nova abriria devagar de novo e reabriria a cada 60 s.
Check("abertura-que-trava-mais-que-a-carencia-e-paga-em-rajada-nao-pede-reabertura", () =>
{
    using var sink = new PagaDepoisPrendeSink(stallAt: 3, stall: TimeSpan.FromMilliseconds(3500), pagaMs: 640); using var p = new LiveAudioPacer(); p.Attach(sink);
    Require(SpinWait.SpinUntil(() => p.Snapshot()["relogio_reancorado"]!.GetValue<long>() >= 1, 15000), "A dívida que sobrou da abertura lenta não reancorou.");
    Require(p.Snapshot()["relogio_perdido"]!.GetValue<long>() == 0 && !p.TirarRelogioPerdido(), "A rajada que pagou a dívida logo depois de uma abertura de 3,5 s foi lida como perda no meio da live: reabriria a captura a cada 60 s.");
});
// Igual, mas pagando os ~600 ms aos poucos em ~1 s. A trava começa por volta de 2 s (escrita 100), longe dos 3 s: com o PC carregado, começar perto dos 3 s deixaria o `emDia`
// valer antes da trava e o teste falharia à toa.
Check("abertura-que-trava-mais-que-a-carencia-e-paga-aos-poucos-nao-pede-reabertura", () =>
{
    using var sink = new PagaDepoisPrendeSink(stallAt: 100, stall: TimeSpan.FromMilliseconds(3500), pagaMs: 600, pagaDuranteMs: 1000); using var p = new LiveAudioPacer(); p.Attach(sink);
    Require(SpinWait.SpinUntil(() => p.Snapshot()["relogio_reancorado"]!.GetValue<long>() >= 1, 20000), "A dívida que sobrou da abertura lenta não reancorou.");
    Require(p.Snapshot()["relogio_perdido"]!.GetValue<long>() == 0 && !p.TirarRelogioPerdido(), "O pagamento aos poucos logo depois da volta de uma trava de 3,5 s foi lido como perda no meio da live: reabriria a captura a cada 60 s.");
});
// Escrita presa (ffmpeg faminto, 2026-12-10): o atraso do pacer só é medido ENTRE escritas, então com a escrita presa ele repetia o último valor por minutos (era o "4017 ms por
// 35 s", muito provavelmente). `escrita_em_curso_ms` é a medida que cresce enquanto o pacer está preso; `pior_escrita_ms` só conta as escritas terminadas. Limites com folga de
// 500 ms (preempção com a CPU cheia), longe da parada de ~1,5 s. NÃO exercita a corrida que justifica a época empacotada no atraso (um "zerar no Attach" também passaria):
// essa está resolvida por construção.
Check("escrita-presa-aparece-em-curso-e-troca-de-destino-nao-herda-o-atraso", () =>
{
    long N(LiveAudioPacer p, string campo) => p.Snapshot()[campo]!.GetValue<long>();
    using var antigo = new GateSink { Livre = true }; using var novo = new GateSink { Livre = true }; using var p = new LiveAudioPacer();
    p.Attach(antigo); Thread.Sleep(300);
    Require(N(p, "escrita_em_curso_ms") < 500 && N(p, "pior_escrita_ms") < 500, "Com o sink livre não há escrita demorada.");
    antigo.Livre = false; // a próxima escrita fica presa
    Require(SpinWait.SpinUntil(() => antigo.Bloqueios >= 1, 3000), "O sink não prendeu a escrita.");
    Thread.Sleep(1000);
    long curso1 = N(p, "escrita_em_curso_ms"); Thread.Sleep(500); long curso2 = N(p, "escrita_em_curso_ms");
    Console.WriteLine($"      escrita presa: em curso {curso1} ms e {curso2} ms 500 ms depois; pior_escrita_ms {N(p, "pior_escrita_ms")}; atraso {N(p, "atraso_pacer_ms")} ms");
    Require(curso1 >= 900 && curso2 >= curso1 + 400, $"escrita_em_curso_ms não cresceu com a escrita presa ({curso1} e {curso2} ms).");
    Require(N(p, "pior_escrita_ms") < 500, "pior_escrita_ms contou a escrita que ainda não terminou.");
    // solta só a escrita presa; a volta seguinte mede a dívida (~1,5 s) e prende de novo, com essa dívida velha no snapshot
    antigo.Liberar(1);
    Require(SpinWait.SpinUntil(() => antigo.Bloqueios >= 2, 3000), "O sink não prendeu a escrita seguinte.");
    Thread.Sleep(200);
    long velho = N(p, "atraso_pacer_ms");
    Require(velho >= 1000, $"A dívida da escrita presa deveria estar no snapshot ({velho} ms).");
    Require(N(p, "pior_escrita_ms") >= 1400, "A escrita terminada não entrou em pior_escrita_ms.");
    // troca o destino com o pacer ainda preso na escrita do antigo: o atraso velho não vale para o novo; a escrita presa continua aparecendo, porque é nela que o pacer está
    p.Attach(novo);
    Require(N(p, "atraso_pacer_ms") == 0, $"O destino novo herdou o atraso do antigo ({N(p, "atraso_pacer_ms")} ms).");
    Require(N(p, "escrita_em_curso_ms") > 0, "A escrita presa do destino antigo sumiu, mas o pacer ainda está preso nela.");
    antigo.Liberar();
    Require(SpinWait.SpinUntil(() => N(p, "escrita_em_curso_ms") < 500, 3000), "escrita_em_curso_ms não voltou a 0 depois de a escrita acabar.");
    Thread.Sleep(400);
    long depois = N(p, "atraso_pacer_ms");
    Console.WriteLine($"      depois de liberar: atraso {depois} ms, em curso {N(p, "escrita_em_curso_ms")} ms");
    Require(depois < 300, $"O destino novo ficou com o atraso do antigo ({depois} ms).");
});

// Um sink simulado: aceita o som a `ritmo` vezes o tempo real (a dívida muda 1 - ritmo por segundo), uma escrita de 20 ms por volta. Devolve em que segundo a regra
// mandou reancorar, ou null se a dívida foi paga (ou se o tempo acabou).
static double? Cobrar(double dividaMs, double ritmo, int travadinhaMs = 0, double presaS = 0, double ateS = 60, int cada = 50)
{
    var regra = new CobrancaDaDivida(); double agora = 100;
    for (int n = 0; agora < 100 + ateS; n++)
    {
        if (regra.Impagavel(agora, (long)dividaMs)) return agora - 100;
        if (dividaMs < CobrancaDaDivida.DividaMinimaMs) return null;
        double passo = 0.020 / ritmo;
        if (n == 0 && presaS > 0) { agora += presaS; dividaMs += presaS * 1000; }
        // a travadinha atrasa uma escrita e o sink em tempo real recupera a agenda logo depois: a dívida sobe e volta ao mesmo lugar
        double salto = travadinhaMs > 0 && n % cada == cada - 1 ? travadinhaMs : travadinhaMs > 0 && n % cada == 0 && n > 0 ? -travadinhaMs : 0;
        agora += passo + Math.Max(0, salto) / 1000; dividaMs += (passo - 0.020) * 1000 + salto;
    }
    return null;
}
void Reancora(double? quando, double de, double ate, string caso) =>
    Require(quando >= de && quando <= ate, $"{caso}: esperava reancorar entre {de} e {ate} s, veio {quando?.ToString("0.0") ?? "nunca"}.");
Check("cobranca-preso-ao-tempo-real-reancora-em-duas-janelas", () =>
{
    Reancora(Cobrar(1500, 1), 1.9, 2.3, "tempo real");
    Reancora(Cobrar(1500, 1, travadinhaMs: 150), 1.9, 3.5, "tempo real com travadinhas");
});
Check("cobranca-quem-esta-pagando-nao-reancora", () =>
{
    Require(Cobrar(2500, 50) == null, "Reancorou um sink que paga em milissegundos.");
    Require(Cobrar(2500, 1.5) == null, "Reancorou um sink que paga devagar (500 ms por segundo).");
});
Check("cobranca-segunda-parada-recomeca-a-comparacao-mas-conta-no-teto", () =>
{
    // a dívida era 700 ms antes da parada de 1,8 s e volta a passar por ~700 ms um segundo depois: parecia um piso parado
    foreach (double ritmo in new[] { 2.5, 2.6, 2.7, 2.8 }) Require(Cobrar(700, ritmo, presaS: 1.8) == null, $"Reancorou um sink que paga a {ritmo}x.");
    Reancora(Cobrar(1500, 1, travadinhaMs: 300, cada: 40), 5, 10, "tempo real com travada de 300 ms a cada 0,8 s");
    // PC saturado: toda escrita demora 300 ms. Não é o ffmpeg preso ao tempo real; os saltos não podem esgotar o teto em 2 ou 3 s
    Reancora(Cobrar(600, 0.020 / 0.300), 20, 30, "toda escrita demora 300 ms");
});
Check("cobranca-passando-fome-nao-e-preso-e-o-teto-vale", () =>
{
    // aceita só 70% do tempo real: a dívida sobe 300 ms por segundo; não é o ffmpeg preso, mas o som não pode ficar mudo para sempre
    Reancora(Cobrar(600, 0.7, ateS: 60), 7.9, 9.5, "passando fome");
    var regra = new CobrancaDaDivida(); int janelas = 0;
    for (int n = 0; n < 2000; n++)
    {
        janelas = n / 50;
        if (regra.Impagavel(n * 0.020, 600 + janelas * 200)) break;
    }
    Require(janelas == CobrancaDaDivida.MaximoDeJanelas, $"O teto fechou com {janelas} janelas.");
});
Check("cobranca-uma-escrita-presa-de-12-s-ainda-pode-pagar", () =>
{
    Require(Cobrar(600, 50, presaS: 12) == null, "Reancorou no instante em que o sink voltou, sem deixá-lo pagar.");
    Reancora(Cobrar(600, 1, presaS: 12), 13.5, 15.5, "presa 12 s e depois em tempo real");
});
// Fome no meio da live (ffmpeg a uma fração do tempo real por alguns segundos, depois a CPU livre): a dívida sobe e depois é paga. Um teto por tempo (testado em 2026-12-10 e
// retirado) reancorava aqui e descartava o som e o tempo que o sink pagaria em segundos. Devolve (quando reancorou ou null, dívida ao fim, segundos da volta ao som em dia).
static (double? Quando, double DividaMs, double Volta) Fome(double ritmoFome, double fomeS, double ritmoLivre = 5)
{
    var regra = new CobrancaDaDivida(); double agora = 100, divida = 0, fim = 100 + fomeS;
    for (int n = 0; agora < fim + 30; n++)
    {
        if (regra.Impagavel(agora, (long)divida)) return (agora - 100, divida, -1);
        if (agora >= fim && divida < CobrancaDaDivida.DividaMinimaMs) return (null, divida, agora - fim);
        double passo = 0.020 / (agora < fim ? ritmoFome : ritmoLivre);
        agora += passo; divida = Math.Max(0, divida + (passo - 0.020) * 1000);
    }
    return (null, divida, -1);
}
Check("cobranca-fome-de-seis-segundos-no-meio-da-live-paga-sem-reancorar", () =>
{
    foreach (double ritmo in new[] { 0.2, 0.3 })
    {
        var r = Fome(ritmo, 6);
        Console.WriteLine($"      sink a {ritmo}x por 6 s: reancorou {(r.Quando?.ToString("0.0") ?? "nunca")}; dívida ao fim {r.DividaMs:0} ms; em dia {r.Volta:0.0} s depois da fome");
        Require(r.Quando == null, $"Reancorou aos {r.Quando:0.0} s um sink que só passou fome por 6 s a {ritmo}x: o tempo seria descartado e a imagem ficaria presa.");
        Require(r.DividaMs < 500 && r.Volta is >= 0 and < 3, $"A dívida não voltou ({r.DividaMs:0} ms, {r.Volta:0.0} s).");
    }
});
// O teto de 8 janelas: o som não pode ficar atrasado para sempre. Parada de 12 s e depois pagando a 2x (1 s de dívida por segundo): a dívida cai sem parar, então nenhuma janela
// vê um piso parado, e só as 8 janelas (a ~20 s do início) a reancoram.
Check("cobranca-teto-de-oito-janelas-reancora-quem-paga-devagar-demais", () =>
{
    Reancora(Cobrar(600, 2, presaS: 12), 19.5, 21.5, "parada de 12 s e depois pagando a 2x");
});
Check("realinhamento-espera-30-s-e-60-quando-nao-ajudou", () =>
{
    var r = new RealinhamentoDaCaptura();
    r.Viu(1000); Require(r.Pode(1000, false) && r.Pode(1000, true), "A primeira sai na hora, mesmo com a janela cheia."); r.Pediu(1000);
    Require(!r.Pode(1029, false) && r.Pode(1030, false), "Sem notícia do problema a espera é 30 s.");
    Require(!r.Pode(1059, true) && r.Pode(1060, true), "Com a janela do vigia cheia a espera é 60 s.");
    r.Viu(1019); r.Viu(1025);
    Require(!r.Pode(1059, false) && r.Pode(1060, false), "Voltou em 19 s: reabrir não ajudou, espera 60 s."); r.Pediu(1060);
    r.Viu(1081); r.Viu(1082);
    Require(r.Pode(1090, false), "Voltou depois de 20 s: 30 s bastam."); r.Pediu(1090);
    r.Viu(1095); r.Reiniciar(); Require(r.Pode(1096, true), "Live nova não recomeçou a conta.");
});
// Live 38jiznJMe7 (2026-12-10): reabertura 1 às 17:41:16 e a segunda perda ~23 s depois. A espera de 30 s negava e o pedido era apagado; ficou presa até o detector disparar, 25 s depois.
Check("pedido-de-reabertura-espera-a-vez-e-sai-quando-a-espera-acaba", () =>
{
    var r = new RealinhamentoDaCaptura(); var pedido = new PedidoDeRealinhamento();
    r.Viu(0); r.Pediu(0); // 17:41:16, reabertura 1
    pedido.Pedir(); double primeira = -1;
    for (double t = 23; t <= 40; t++)
    {
        if (pedido.Decidir(r, t, false, imagemPresa: false, livre: true) == MotivoDeReabertura.RelogioPerdido) { primeira = t; break; }
        Require(pedido.Pendente, $"O pedido sumiu na espera, em t={t} (segunda perda 23 s depois da reabertura).");
    }
    Require(primeira == 30, $"Tinha que reabrir assim que a espera de 30 s acabasse, e reabriu em t={primeira}.");
});
Check("pedido-de-reabertura-nao-some-por-um-segundo-bom-isolado", () =>
{
    var pedido = new PedidoDeRealinhamento(); pedido.Pedir();
    // as rajadas do campo: um segundo bom a cada ~4 s no meio de segundos presos
    for (double t = 0; t < 40; t++) pedido.SegundoMedido(t, bom: t % 4 == 0);
    Require(pedido.Pendente, "Rajadas boas isoladas (presa, a live solta uma a cada ~4 s) apagaram o pedido.");
    for (double t = 40; t < 40 + PedidoDeRealinhamento.SegundosBonsParaDescartar - 1; t++) pedido.SegundoMedido(t, bom: true);
    Require(pedido.Pendente, "Um segundo a menos que o necessário já apagou o pedido.");
    pedido.SegundoMedido(40 + PedidoDeRealinhamento.SegundosBonsParaDescartar - 1, bom: true);
    Require(!pedido.Pendente && pedido.Decidir(new RealinhamentoDaCaptura(), 100, false, false, true) == MotivoDeReabertura.Nenhum, "A imagem provou estar boa por vários segundos seguidos e o pedido continuou.");
    var lacuna = new PedidoDeRealinhamento(); lacuna.Pedir();
    for (double t = 0; t <= 10; t++) if (t != 5) lacuna.SegundoMedido(t, bom: true); // 10 segundos bons, mas o 5 não foi medido
    Require(lacuna.Pendente, "Um segundo sem medida no meio não pode contar como bom: a sequência tem que ser seguida.");
});
Check("pedido-de-reabertura-pertence-a-epoca-atual-do-audio", () =>
{
    var pedido = new PedidoDeRealinhamento(); pedido.Pedir(); pedido.Apagar();
    Require(!pedido.Pendente && pedido.Decidir(new RealinhamentoDaCaptura(), 100, false, false, true) == MotivoDeReabertura.Nenhum, "Pausa, troca de configuração ou captura nova tinham que apagar o pedido.");
    var presa = new PedidoDeRealinhamento(); var espera = new RealinhamentoDaCaptura(); espera.Pediu(0);
    Require(presa.Decidir(espera, 10, false, true, true) == MotivoDeReabertura.Nenhum && presa.Decidir(espera, 30, false, true, true) == MotivoDeReabertura.ImagemRepetida,
        "Imagem presa sem pedido: espera a vez e reabre quando pode.");
    Require(!PedidoDeRealinhamento.SegundoBom(0, 5, 0, 60) && !PedidoDeRealinhamento.SegundoBom(30, 10, 5, 60) && PedidoDeRealinhamento.SegundoBom(30, 30, 3, 60),
        "Segundo bom: quadros novos de sobra e metade deles saindo como reais.");
});
// Revisão 2026-12-10, achado 2: decidir e apagar são um passo só. Com a decisão e o apagar em locks separados, o 10º segundo bom da thread da medida entre os dois gerava uma
// reabertura "imagem repetida" com a série vazia (o pedido já tinha sumido). Aqui o pedido some no meio e a decisão tem que ser a de antes ou nenhuma, nunca a de imagem sem imagem presa.
Check("pedido-de-reabertura-decide-e-apaga-num-passo-so", () =>
{
    var espera = new RealinhamentoDaCaptura();
    var com = new PedidoDeRealinhamento(); com.Pedir();
    Require(com.Decidir(espera, 5, false, imagemPresa: false, livre: true) == MotivoDeReabertura.RelogioPerdido && !com.Pendente, "O pedido tinha que sair como relógio perdido e já apagado.");
    Require(com.Decidir(espera, 6, false, false, true) == MotivoDeReabertura.Nenhum, "Depois de reabrir não sobra pedido: o segundo Decidir não pode reabrir de novo.");
    var presa = new PedidoDeRealinhamento();
    Require(presa.Decidir(new RealinhamentoDaCaptura(), 5, false, imagemPresa: true, livre: true) == MotivoDeReabertura.ImagemRepetida, "Imagem presa sem pedido sai como imagem repetida.");
    // o pedido sumiu (10 segundos bons) e a imagem não está presa: nada a reabrir, em vez de "imagem repetida" sem série
    var sumiu = new PedidoDeRealinhamento(); sumiu.Pedir();
    for (double t = 0; t < PedidoDeRealinhamento.SegundosBonsParaDescartar; t++) sumiu.SegundoMedido(t, bom: true);
    Require(sumiu.Decidir(new RealinhamentoDaCaptura(), 20, false, imagemPresa: false, livre: true) == MotivoDeReabertura.Nenhum, "Pedido apagado pelos segundos bons e imagem não presa: não reabre.");
    // pedido E imagem presa: o relógio ganha, e os dois motivos saem num pedido só
    var ambos = new PedidoDeRealinhamento(); ambos.Pedir();
    Require(ambos.Decidir(new RealinhamentoDaCaptura(), 5, false, imagemPresa: true, livre: true) == MotivoDeReabertura.RelogioPerdido, "Com pedido e imagem presa, o motivo é o relógio perdido.");
    // não livre (reabertura pendente, sonda, ffmpeg morto): guarda o pedido
    var ocupado = new PedidoDeRealinhamento(); ocupado.Pedir();
    Require(ocupado.Decidir(new RealinhamentoDaCaptura(), 5, false, false, livre: false) == MotivoDeReabertura.Nenhum && ocupado.Pendente, "Sem estar livre o pedido tinha que ficar guardado.");
});
// Revisão 2026-12-10, achado 1: imagem presa durante a espera conta como "o problema voltou logo" (e dobra a espera para 60 s) só se a imagem já esteve boa depois da reabertura.
Check("espera-nao-dobra-por-imagem-que-nunca-ficou-boa", () =>
{
    var r = new RealinhamentoDaCaptura(); var pedido = new PedidoDeRealinhamento();
    r.Pediu(0); // reabertura 1
    Require(pedido.Decidir(r, 19, false, imagemPresa: true, livre: true) == MotivoDeReabertura.Nenhum, "Presa a 19 s da reabertura: ainda dentro da espera.");
    Require(pedido.Decidir(r, 30, false, imagemPresa: true, livre: true) == MotivoDeReabertura.ImagemRepetida, "A presa vista a 19 s, sem a imagem ter ficado boa, dobrou a espera: tinha que reabrir aos 30 s.");
    // com a imagem boa por 2 segundos seguidos depois da reabertura e presa de novo a 19 s, o problema voltou de verdade: 60 s
    var r2 = new RealinhamentoDaCaptura(); var p2 = new PedidoDeRealinhamento();
    r2.Pediu(0); p2.SegundoMedido(10, bom: true); p2.SegundoMedido(11, bom: true);
    Require(p2.Decidir(r2, 19, false, imagemPresa: true, livre: true) == MotivoDeReabertura.Nenhum && p2.Decidir(r2, 30, false, imagemPresa: true, livre: true) == MotivoDeReabertura.Nenhum
        && p2.Decidir(r2, 60, false, imagemPresa: true, livre: true) == MotivoDeReabertura.ImagemRepetida, "Presa de novo depois de ficar boa: é o problema que voltou logo, a espera tinha que ser de 60 s.");
    // um bom isolado não prova nada
    var r3 = new RealinhamentoDaCaptura(); var p3 = new PedidoDeRealinhamento();
    r3.Pediu(0); p3.SegundoMedido(10, bom: true);
    Require(p3.Decidir(r3, 19, false, imagemPresa: true, livre: true) == MotivoDeReabertura.Nenhum && p3.Decidir(r3, 30, false, imagemPresa: true, livre: true) == MotivoDeReabertura.ImagemRepetida, "Um bom isolado não conta como imagem boa.");
    // o pedido do relógio perdido dentro dos 20 s continua dobrando: reabrir não resolveu
    var r4 = new RealinhamentoDaCaptura(); var p4 = new PedidoDeRealinhamento();
    r4.Pediu(0); p4.Pedir();
    Require(p4.Decidir(r4, 15, false, false, true) == MotivoDeReabertura.Nenhum && p4.Decidir(r4, 30, false, false, true) == MotivoDeReabertura.Nenhum && p4.Decidir(r4, 60, false, false, true) == MotivoDeReabertura.RelogioPerdido,
        "Relógio perdido de novo a 15 s da reabertura segue valendo 60 s de espera.");
});
// Revisão 2026-12-10: a imagem presa que reabrir não resolve voltava a reabrir a cada 30 s (antes 60 s). Se a reabertura anterior foi por imagem presa e a imagem nunca ficou boa
// desde ela, reabrir não ajudou: a espera dobra, como antes. A reabertura anterior por relógio perdido não entra (live 38jiznJMe7: relógio 1, depois imagem às 41:55 com 30 s).
Check("imagem-presa-que-reabrir-nao-resolve-espera-60-s", () =>
{
    var r = new RealinhamentoDaCaptura(); var p = new PedidoDeRealinhamento();
    r.Pediu(0);
    Require(p.Decidir(r, 30, false, imagemPresa: true, livre: true) == MotivoDeReabertura.ImagemRepetida, "A primeira presa reabre quando a espera acaba.");
    r.Pediu(30); p.Reabriu(porImagem: true); p.Apagar(); // o StreamSender conta a reabertura (ContaRealinhamento) e a captura nova apaga o pedido
    Require(p.Decidir(r, 49, false, imagemPresa: true, livre: true) == MotivoDeReabertura.Nenhum && p.Decidir(r, 60, false, imagemPresa: true, livre: true) == MotivoDeReabertura.Nenhum
        && p.Decidir(r, 89, false, imagemPresa: true, livre: true) == MotivoDeReabertura.Nenhum && p.Decidir(r, 90, false, imagemPresa: true, livre: true) == MotivoDeReabertura.ImagemRepetida,
        "Reabriu por imagem presa, a imagem nunca ficou boa e voltou presa aos 19 s: reabrir não ajudou, a espera tinha que ser de 60 s.");
    // reabertura anterior por imagem, mas a presa só veio depois dos 20 s dela (não é "voltou logo"; este caso não alimenta SegundoMedido): espera normal de 30 s
    var r2 = new RealinhamentoDaCaptura(); var p2 = new PedidoDeRealinhamento();
    r2.Pediu(0); p2.Decidir(r2, 30, false, true, true); r2.Pediu(30); p2.Reabriu(porImagem: true); p2.Apagar();
    Require(p2.Decidir(r2, 55, false, imagemPresa: true, livre: true) == MotivoDeReabertura.Nenhum && p2.Decidir(r2, 60, false, imagemPresa: true, livre: true) == MotivoDeReabertura.ImagemRepetida,
        "Presa vista depois de 20 s da reabertura não é 'voltou logo': 30 s bastam.");
    // reabertura anterior pelo relógio perdido, imagem presa vista a 19 s: não dobra (o caso da live)
    var r3 = new RealinhamentoDaCaptura(); var p3 = new PedidoDeRealinhamento();
    r3.Pediu(0); p3.Pedir();
    Require(p3.Decidir(r3, 30, false, false, true) == MotivoDeReabertura.RelogioPerdido, "O relógio perdido reabre aos 30 s.");
    r3.Pediu(30); p3.Reabriu(porImagem: false); p3.Apagar();
    Require(p3.Decidir(r3, 49, false, imagemPresa: true, livre: true) == MotivoDeReabertura.Nenhum && p3.Decidir(r3, 60, false, imagemPresa: true, livre: true) == MotivoDeReabertura.ImagemRepetida,
        "Reabertura anterior pelo relógio e presa a 19 s: a presa de uma imagem que nunca ficou boa não dobra a espera.");
    // live nova recomeça a conta
    var p4 = new PedidoDeRealinhamento(); var r4 = new RealinhamentoDaCaptura();
    r4.Pediu(0); p4.Decidir(r4, 30, false, true, true); p4.Reabriu(porImagem: true); p4.Reiniciar(); r4.Reiniciar(); r4.Pediu(100);
    Require(p4.Decidir(r4, 119, false, imagemPresa: true, livre: true) == MotivoDeReabertura.Nenhum && p4.Decidir(r4, 130, false, imagemPresa: true, livre: true) == MotivoDeReabertura.ImagemRepetida,
        "Live nova não herda a reabertura por imagem da anterior.");
});
// Revisão 2026-12-10, achados 2 e 3: quem lembra a reabertura é o ponto único de reabertura de verdade (Reabriu), não a decisão: a do vigia ("encoder aos trancos") por imagem
// também liga a lembrança, e uma por relógio depois de uma por imagem a zera. E a espera só dobra para 60 s se a próxima também seria por imagem: o pedido do relógio perdido
// nunca espera 60 s por causa de imagem presa vista antes (reabrir pelo relógio resolve).
Check("lembranca-da-reabertura-por-imagem-vem-de-Reabriu-e-relogio-nao-espera-60-s-por-imagem-antiga", () =>
{
    // reabertura por imagem que veio dos trancos (o laço não decidiu nada): liga a lembrança, a presa a 19 s dobra a espera
    var r = new RealinhamentoDaCaptura(); var p = new PedidoDeRealinhamento();
    r.Pediu(0); p.Reabriu(porImagem: true); p.Apagar();
    Require(p.Decidir(r, 19, false, imagemPresa: true, livre: true) == MotivoDeReabertura.Nenhum && p.Decidir(r, 30, false, imagemPresa: true, livre: true) == MotivoDeReabertura.Nenhum
        && p.Decidir(r, 60, false, imagemPresa: true, livre: true) == MotivoDeReabertura.ImagemRepetida, "Reabertura por imagem dos trancos e presa de novo a 19 s: a espera tinha que ser de 60 s.");
    // reabertura por relógio perdido depois de uma por imagem zera a lembrança: a presa a 19 s não dobra
    var r2 = new RealinhamentoDaCaptura(); var p2 = new PedidoDeRealinhamento();
    r2.Pediu(0); p2.Reabriu(porImagem: true); p2.Apagar();
    r2.Pediu(40); p2.Reabriu(porImagem: false); p2.Apagar();
    Require(p2.Decidir(r2, 59, false, imagemPresa: true, livre: true) == MotivoDeReabertura.Nenhum && p2.Decidir(r2, 70, false, imagemPresa: true, livre: true) == MotivoDeReabertura.ImagemRepetida,
        "A reabertura por relógio perdido tinha que zerar a lembrança da por imagem: a presa a 19 s dela não dobra a espera.");
    // reabertura por imagem em t=0, presa vista em t=8, relógio perdido em t=25: reabre em t=30, não em t=60
    var r3 = new RealinhamentoDaCaptura(); var p3 = new PedidoDeRealinhamento();
    r3.Pediu(0); p3.Reabriu(porImagem: true); p3.Apagar();
    Require(p3.Decidir(r3, 8, false, imagemPresa: true, livre: true) == MotivoDeReabertura.Nenhum, "Presa a 8 s da reabertura: dentro da espera.");
    p3.Pedir();
    Require(p3.Decidir(r3, 25, false, false, true) == MotivoDeReabertura.Nenhum && p3.Decidir(r3, 30, false, false, true) == MotivoDeReabertura.RelogioPerdido,
        "O pedido do relógio perdido esperou os 60 s por causa de uma imagem presa vista antes: reabrir pelo relógio resolve, a espera é de 30 s.");
    // o relógio perdido vindo antes da presa: a presa depois não muda a espera dele
    var r4 = new RealinhamentoDaCaptura(); var p4 = new PedidoDeRealinhamento();
    r4.Pediu(0); p4.Reabriu(porImagem: true); p4.Apagar(); p4.Pedir();
    Require(p4.Decidir(r4, 25, false, imagemPresa: true, livre: true) == MotivoDeReabertura.Nenhum && p4.Decidir(r4, 30, false, imagemPresa: true, livre: true) == MotivoDeReabertura.RelogioPerdido,
        "Pedido do relógio com a presa junto: o relógio manda, 30 s.");
});
// Uma live de 1 h em que o relógio se perde `volta` s depois de cada reabertura. Devolve o maior tempo que a imagem ficou presa.
static double MaiorPresa(double volta, bool janelaCheia)
{
    var r = new RealinhamentoDaCaptura(); double perda = volta, maior = 0;
    for (double t = 0; t < 3600; t += 0.25)
    {
        if (t < perda) continue;
        r.Viu(t);
        if (!r.Pode(t, janelaCheia)) continue;
        maior = Math.Max(maior, t - perda); r.Pediu(t); perda = t + volta;
    }
    return maior;
}
Check("realinhamento-uma-hora-de-engasgos-nunca-fica-presa-por-muito-tempo", () =>
{
    Require(MaiorPresa(100, false) == 0 && MaiorPresa(100, true) == 0, "Engasgo a cada 100 s tem que reabrir sempre na hora.");
    foreach (bool cheia in new[] { false, true })
    {
        double dez = MaiorPresa(10, cheia), vinteCinco = MaiorPresa(25, cheia);
        Console.WriteLine($"      maior tempo presa: perda 10 s depois de cada volta {dez:0} s; 25 s depois {vinteCinco:0} s (janela {(cheia ? "cheia" : "livre")})");
        Require(dez <= 50 && vinteCinco <= (cheia ? 35 : 5), $"Ficou presa {dez:0} s / {vinteCinco:0} s.");
    }
});

Check("pts-wrap-e-pacotes-invalidos", () =>
{
    Require(TsAvMeter.Difference(90, (1L << 33) - 90) == 180, "Wrap virou atraso de 26 horas.");
    Require(TsAvMeter.Difference((1L << 33) - 90, 90) == -180, "Wrap negativo incorreto.");
    var packet = Packet(0x100, (1L << 33) - 225);
    Require(TsAvMeter.TryPts(packet, out int pid, out long pts) && pid == 0x100 && pts == (1L << 33) - 225, "Leu PTS errado.");
    packet[4] = 184; packet[3] = 0x30;
    Require(!TsAvMeter.TryPts(packet, out _, out _), "Aceitou adaptação fora dos limites.");
    packet = Packet(0x101, 100); packet[1] |= 0x80;
    Require(!TsAvMeter.TryPts(packet, out _, out _), "Aceitou pacote com erro de transporte.");
});
Check("ts-sem-audio-sem-avanco-e-transicao", () =>
{
    var meter = new TsAvMeter(); meter.BeginEpoch();
    for (int i = 0; i < 4; i++) meter.Observe(Packet(0x100, i * 1500));
    Require(meter.Snapshot()["audio_menos_video_ms"] == null, "Inventou medida de áudio inexistente.");
    for (int i = 0; i < 4; i++) { meter.Observe(Packet(0x100, i * 1500)); meter.Observe(Packet(0x101, i * 1500 + 90)); }
    Require(meter.Snapshot()["audio_menos_video_ms"]!.GetValue<int>() == 1, "Não mediu os dois fluxos.");
    meter.BeginEpoch();
    Require(meter.Snapshot()["audio_menos_video_ms"] == null && meter.Snapshot()["transicao"]!.GetValue<bool>(), "Misturou épocas.");
});
Check("player-parser-sem-audio-nan-cultura-e-sinais", () =>
{
    var saved = System.Globalization.CultureInfo.CurrentCulture;
    try
    {
        System.Globalization.CultureInfo.CurrentCulture = new("pt-BR");
        // Aquece o regex (limite de 25 ms): a 1a chamada do processo paga o JIT e, em PC ocupado, estoura o limite.
        for (int i = 0; i < 3 && !ViewerSync.TryStatus(Status(1, 0), out _, out _, out _, out _, out _); i++) { }
        Require(ViewerSync.TryStatus(Status(10, -1.02), out _, out int d, out _, out _, out _) && d == -1020, "Sinal/unidade/cultura incorretos.");
        Require(ViewerSync.TryStatus(Status(10, 1), out _, out d, out _, out _, out _) && d == 1000, "Ignorou áudio adiantado.");
        Require(!ViewerSync.TryStatus(Status(10, 0).Replace("0.000", "nan"), out _, out _, out _, out _, out _), "NaN virou zero.");
        Require(!ViewerSync.TryStatus(Status(10, 0).Replace("A-V:", "M-V:"), out _, out _, out _, out _, out _), "Sem áudio virou sincronizado.");
    }
    finally { System.Globalization.CultureInfo.CurrentCulture = saved; }
});
Check("protecao-persistencia-dois-sinais-limites-e-confirmacao", () =>
{
    foreach (int sign in new[] { -1, 1 })
    {
        var guard = new LiveSyncGuard(); long now = Stopwatch.GetTimestamp();
        bool Sample(int? d, bool eligible = true, int seconds = 1) { now += Stopwatch.Frequency * seconds; return guard.Observe(d, eligible, now); }
        Require(!Sample(1000 * sign), "Corrigiu na primeira amostra.");
        Sample(null); Sample(1000 * sign, false);
        for (int i = 0; i < 5; i++) Require(!Sample(1000 * sign), "Não esperou 5 s.");
        Require(Sample(1000 * sign), "Não protegeu descompasso persistente.");
        for (int i = 0; i < 3; i++) Require(!Sample(0), "Corrigiu stream saudável.");
        Require(guard.Snapshot()["recuperacoes_verificadas"]!.GetValue<int>() == 1, "Não verificou o resultado.");
        for (int i = 0; i < 50; i++) Require(!Sample(1000 * sign), "Repetiu antes do intervalo mínimo.");
        bool second = false;
        for (int i = 0; i < 10; i++) second |= Sample(1000 * sign);
        Require(second, "Não permitiu segunda recuperação após o intervalo.");
        for (int i = 0; i < 200; i++) Require(!Sample(1000 * sign), "Entrou em repetição sem limite.");
    }
});
Check("protecao-nao-confunde-jitter-perda-de-medida-e-wrap", () =>
{
    var guard = new LiveSyncGuard(); long now = Stopwatch.GetTimestamp();
    for (int i = 0; i < 100; i++)
    {
        now += Stopwatch.Frequency;
        Require(!guard.Observe(i % 2 == 0 ? 1000 : -1000, true, now), "Jitter alternado disparou.");
    }
    for (int i = 0; i < 20; i++)
    {
        now += Stopwatch.Frequency * 4;
        Require(!guard.Observe(1000, true, now), "Amostras esparsas dispararam.");
    }
    for (int i = 0; i < 20; i++) { now += Stopwatch.Frequency; Require(!guard.Observe(int.MaxValue, true, now), "Tempo inválido/wrap disparou."); }
});
Check("telemetria-grava-lote-isolado-e-mostra-falha-de-disco", () =>
{
    string testDir = Path.Combine(Path.GetTempPath(), "streemu-sincronia-tests-" + Guid.NewGuid().ToString("N"));
    string? before = Environment.GetEnvironmentVariable("STREEMU_TEST_DIR"); Environment.SetEnvironmentVariable("STREEMU_TEST_DIR", testDir);
    try
    {
        var session = Streemu.Telemetria.SessaoLocal.Criar("sessao-sincronia-teste", null, naoEnviar: true);
        using (var series = new Streemu.Telemetria.SerieSincronia(session))
            for (int i = 0; i < 5; i++) series.Add("live-teste", "ligacao-teste", "assiste", new() { ["delta_ms"] = i });
        Streemu.Telemetria.Gravador.Descarregar(TimeSpan.FromSeconds(10)); // a gravação é assíncrona (etapa 8)
        string file = Path.Combine(session.Dir, session.ArquivoSincronia); // uma série por live: sincronia-1.ndjson
        Require(File.ReadAllLines(file).Length == 5 && session.Arquivos().Any(x => x.Nome == Streemu.Telemetria.SessaoLocal.NomeSincronia(1)), "Perdeu lote final ou não incluiu no envio.");
        var broken = Streemu.Telemetria.SessaoLocal.Criar("sessao-disco-teste", null, naoEnviar: true);
        Directory.CreateDirectory(Path.Combine(broken.Dir, broken.ArquivoSincronia));
        using (var series = new Streemu.Telemetria.SerieSincronia(broken)) series.Add(null, "codigo", "assiste", new() { ["medida"] = "sem_medida_recente" });
        Streemu.Telemetria.Gravador.Descarregar(TimeSpan.FromSeconds(10));
        Require(!string.IsNullOrWhiteSpace(broken.FalhaLocal), "Falha de disco ficou invisível.");
    }
    finally { Environment.SetEnvironmentVariable("STREEMU_TEST_DIR", before); }
});
Check("player-persistencia-pausa-recuperacao-e-medida-velha", () =>
{
    long now = Stopwatch.GetTimestamp(); var monitor = new ViewerSync(() => now);
    void Sample(int sec, double delta, double? clock = null) { now += Stopwatch.Frequency; monitor.Observe(Status(clock ?? sec, delta)); }
    Sample(1, 0); Sample(2, 1); Sample(3, 0);
    Require(monitor.Snapshot()["incidentes_persistentes"]!.GetValue<int>() == 0, "Um pico virou incidente.");
    for (int i = 4; i <= 9; i++) Sample(i, -1);
    Require(monitor.Snapshot()["incidentes_persistentes"]!.GetValue<int>() == 1, "Não reconheceu atraso persistente.");
    Sample(10, 0); Sample(11, 0.25); Sample(12, 0); Sample(13, 0);
    Require(monitor.Snapshot()["recuperacoes_observadas"]!.GetValue<int>() == 0, "Somou medidas boas separadas por descompasso.");
    Sample(14, 0);
    Require(monitor.Snapshot()["recuperacoes_observadas"]!.GetValue<int>() == 1, "Não verificou a recuperação.");
    for (int i = 15; i <= 21; i++) Sample(i, 2, 14);
    Require(monitor.Snapshot()["incidentes_persistentes"]!.GetValue<int>() == 1 && monitor.Snapshot()["audio_menos_video_ms"] == null, "Pausa intencional gerou incidente.");
    now += Stopwatch.Frequency * 4;
    Require(monitor.Snapshot()["audio_menos_video_ms"] == null, "Reutilizou medida velha.");
});
Check("custo-medidor-ts-sem-alocacao-por-pacote", () =>
{
    var meter = new TsAvMeter(); meter.BeginEpoch();
    var batch = Enumerable.Range(0, 700).SelectMany(i => Packet(i % 2 == 0 ? 0x100 : 0x101, i * 900)).ToArray();
    meter.Observe(batch); long allocated = GC.GetAllocatedBytesForCurrentThread();
    using var proc = Process.GetCurrentProcess(); var cpu = proc.TotalProcessorTime; var sw = Stopwatch.StartNew();
    for (int i = 0; i < 2000; i++) meter.Observe(batch);
    long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
    Console.WriteLine($"      1,4 milhão de pacotes: {sw.Elapsed.TotalMilliseconds:0.0} ms, CPU {(proc.TotalProcessorTime - cpu).TotalMilliseconds:0.0} ms, alocação {bytes} bytes (inclui medição do processo).");
    Require(bytes < 100_000, "Alocou por pacote.");
});
return failures == 0 ? 0 : 1;

static string Status(double clock, double delta) => FormattableString.Invariant($"[info] {clock:0.00} A-V: {delta:0.000} fd= 3 aq= 8KB vq= 60KB sq= 0B");
static byte[] Packet(int pid, long pts)
{
    var p = new byte[188]; p[0] = 0x47; p[1] = (byte)(0x40 | (pid >> 8)); p[2] = (byte)pid; p[3] = 0x10;
    p[6] = 1; p[7] = 0xe0; p[10] = 0x80; p[11] = 0x80; p[12] = 5;
    p[13] = (byte)(0x21 | ((pts >> 30) & 7) << 1); p[14] = (byte)(pts >> 22); p[15] = (byte)(((pts >> 15) & 127) << 1 | 1);
    p[16] = (byte)(pts >> 7); p[17] = (byte)((pts & 127) << 1 | 1); return p;
}
sealed class BlockingSink(bool throws = true, int blockAt = 1) : MemoryStream
{
    public readonly ManualResetEventSlim Entered = new(), Release = new();
    int _first;
    public override void Write(ReadOnlySpan<byte> data)
    {
        if (Interlocked.Increment(ref _first) == blockAt) { Entered.Set(); if (!Release.Wait(5000)) throw new TimeoutException(); if (throws) throw new IOException("pipe antigo"); }
        base.Write(data);
    }
    protected override void Dispose(bool disposing) { Release.Set(); base.Dispose(disposing); }
}
sealed class CollectSink : Stream
{
    long _count;
    public long Count => Interlocked.Read(ref _count);
    public override void Write(ReadOnlySpan<byte> b) => Interlocked.Add(ref _count, b.Length);
    public override void Write(byte[] b, int o, int n) => Interlocked.Add(ref _count, n);
    public override void Flush() { }
    public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
    public override long Length => Count; public override long Position { get => Count; set => throw new NotSupportedException(); }
    public override int Read(byte[] b, int o, int n) => throw new NotSupportedException();
    public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException(); public override void SetLength(long n) => throw new NotSupportedException();
}

/// <summary>ffmpeg que prende escritas marcadas (número da escrita, ms) e nas outras aceita na hora; conta os bytes e o tempo desde a 1ª escrita.</summary>
sealed class StallingSink(params (int At, int Ms)[] stalls) : MemoryStream
{
    long _count, _firstAt; int _writes;
    public long Count => Interlocked.Read(ref _count);
    public TimeSpan SinceFirst => Stopwatch.GetElapsedTime(Interlocked.Read(ref _firstAt));
    public override void Write(ReadOnlySpan<byte> b)
    {
        int n = ++_writes;
        foreach (var (at, ms) in stalls) if (at == n) Thread.Sleep(ms);
        if (n == 1) Interlocked.Exchange(ref _firstAt, Stopwatch.GetTimestamp());
        Interlocked.Add(ref _count, b.Length);
    }
}

/// <summary>Sink de bancada: com <see cref="Livre"/> falso, cada escrita fica presa até <see cref="Liberar(int)"/> dar uma licença (ou até ficar livre de vez).</summary>
sealed class GateSink : Stream
{
    public volatile bool Livre; int _bloqueios; readonly SemaphoreSlim _licencas = new(0);
    public int Bloqueios => Volatile.Read(ref _bloqueios);
    public void Liberar(int licencas = 0) { if (licencas == 0) { Livre = true; licencas = 1000; } _licencas.Release(licencas); }
    public override void Write(ReadOnlySpan<byte> b)
    {
        if (Livre) return;
        Interlocked.Increment(ref _bloqueios); _licencas.Wait();
    }
    public override void Write(byte[] b, int o, int n) => Write(b.AsSpan(o, n));
    public override void Flush() { }
    protected override void Dispose(bool disposing) { if (disposing) Liberar(); base.Dispose(disposing); }
    public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
    public override long Length => 0; public override long Position { get => 0; set => throw new NotSupportedException(); }
    public override int Read(byte[] b, int o, int n) => throw new NotSupportedException();
    public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException(); public override void SetLength(long n) => throw new NotSupportedException();
}

/// <summary>ffmpeg que prende na escrita <c>stallAt</c> por <c>stall</c>, depois aceita sem esperar até pagar <c>pagaMs</c> de som (a dívida cai) e só então prende no tempo real.</summary>
sealed class PagaDepoisPrendeSink(int stallAt, TimeSpan stall, int pagaMs, int pagaDuranteMs = 0) : Stream
{
    // pagaDuranteMs > 0: paga os pagaMs aos poucos, em ~pagaDuranteMs de relógio (consome pagaMs + pagaDuranteMs de som nesse tempo) em vez de numa rajada
    int _writes; double _paidMs, _consumed; Stopwatch? _clock, _payClock;
    public override void Write(ReadOnlySpan<byte> b)
    {
        int n = ++_writes;
        if (n == 1) return;
        double ms = b.Length * 1000.0 / AudioPump.BytesPerSecond;
        if (n == stallAt) { Thread.Sleep(stall); _paidMs = 0; _clock = null; return; }
        if (n < stallAt) { _consumed += ms; _clock ??= Stopwatch.StartNew(); while (_clock.Elapsed.TotalMilliseconds < _consumed) Thread.Sleep(1); return; }
        if (pagaDuranteMs > 0 && _paidMs < pagaMs + pagaDuranteMs)
        {
            // o relógio (e não um Sleep por bloco, que a granularidade do timer arredonda para ~15 ms) dita o ritmo: pagaMs + pagaDuranteMs de som em pagaDuranteMs
            _payClock ??= Stopwatch.StartNew(); _clock = null; _paidMs += ms;
            while (_payClock.Elapsed.TotalMilliseconds < _paidMs * pagaDuranteMs / (pagaMs + pagaDuranteMs)) Thread.Sleep(1);
            return;
        }
        if (pagaDuranteMs == 0 && _paidMs < pagaMs) { _paidMs += ms; _clock = null; return; }
        if (_clock == null) { _clock = Stopwatch.StartNew(); _consumed = 0; }
        _consumed += ms; while (_clock.Elapsed.TotalMilliseconds < _consumed) Thread.Sleep(1);
    }
    public override void Write(byte[] b, int o, int n) => Write(b.AsSpan(o, n));
    public override void Flush() { }
    public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
    public override long Length => 0; public override long Position { get => 0; set => throw new NotSupportedException(); }
    public override int Read(byte[] b, int o, int n) => throw new NotSupportedException();
    public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException(); public override void SetLength(long n) => throw new NotSupportedException();
}

/// <summary>ffmpeg que abre devagar (1ª escrita bloqueada) e depois lê só no ritmo do tempo real, como o ddagrab ao vivo; opcionalmente trava de vez em quando.</summary>
sealed class SlowOpenSink(TimeSpan openTime, int stallAt = 0, TimeSpan stall = default, int periodicStallEvery = 0, TimeSpan periodicStall = default, TimeSpan abertura = default) : Stream
{
    long _zero, _real; int _writes; Stopwatch? _clock; double _consumed;
    public long Zero => Interlocked.Read(ref _zero);
    public long Real => Interlocked.Read(ref _real);
    void Restart() { _clock = Stopwatch.StartNew(); _consumed = 0; }
    public override void Write(ReadOnlySpan<byte> b)
    {
        int n = Interlocked.Increment(ref _writes);
        if (n == 1) { Thread.Sleep(openTime); Restart(); }
        else
        {
            if (n == 2 && abertura > TimeSpan.Zero) { Thread.Sleep(abertura); Restart(); } // aceitou a 1ª escrita no buffer e só depois começou a ler
            if (n == stallAt) { Thread.Sleep(stall); Restart(); }
            else if (periodicStallEvery > 0 && n % periodicStallEvery == 0) Thread.Sleep(periodicStall); // sem Restart: depois da travada o ffmpeg alcança a agenda
            // Agenda absoluta: Thread.Sleep(20) dorme ~31 ms no Windows e viraria um leitor mais lento que o tempo real.
            _consumed += b.Length * 1000.0 / AudioPump.BytesPerSecond;
            while (_clock!.Elapsed.TotalMilliseconds < _consumed) Thread.Sleep(1);
        }
        // 0,5f tem 3 de 4 bytes zerados: conta por amostra (float), não por byte.
        int zeros = 0; foreach (var f in MemoryMarshal.Cast<byte, float>(b)) if (f == 0f) zeros += 4;
        Interlocked.Add(ref _zero, zeros); Interlocked.Add(ref _real, b.Length - zeros);
    }
    public override void Write(byte[] b, int o, int n) => Write(b.AsSpan(o, n));
    public override void Flush() { }
    public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
    public override long Length => 0; public override long Position { get => 0; set => throw new NotSupportedException(); }
    public override int Read(byte[] b, int o, int n) => throw new NotSupportedException();
    public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException(); public override void SetLength(long n) => throw new NotSupportedException();
}

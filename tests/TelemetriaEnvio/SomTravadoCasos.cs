using System.Text.Json.Nodes;
using Streemu.Telemetria;

/// <summary>Os casos do evento "som travado" (Telemetria/SomTravado.cs): a regra pura, com relógio e amostra por parâmetro, e o disparo do GravadorLocal.</summary>
static partial class Casos
{
    static void RegistrarSomTravado()
    {
        Caso("som-travado-escrita-presa-10s-dispara-uma-vez-e-abertura-de-7s-nao", SomEscritaPresa10sEAbertura7s);
        Caso("som-travado-escrita-presa-atravessa-trocas-de-epoca-e-a-duracao-sai-certa", SomEscritaAtravessaEpocas);
        Caso("som-travado-silencio-e-descarte-dispara-so-um-dos-dois-nao", SomSilencioEDescarte);
        Caso("som-travado-limite-de-5-min-entre-inicios-e-5-por-live", SomLimites);
        Caso("som-travado-contador-que-volta-e-salto-de-tempo-recomecam-a-janela", SomContadorESalto);
        Caso("som-travado-fim-da-live-no-meio-do-episodio", SomFimDaLive);
        Caso("som-travado-pipe-alternando-duracao-em-b-freio-por-live-parada-paga-e-lives-do-inicio", SomCasosDaRevisao);
        Caso("som-travado-live-38jiznJMe7-so-fecha-quando-a-escrita-e-o-descarte-acalmam", SomSerieDaLive38jiznJMe7);
        Caso("som-travado-escrita-da-abertura-da-pausa-nao-segura-o-episodio-aberto", SomAberturaDaPausaNaoSegura);
        Caso("som-travado-jogo-mudo-so-silencio-subindo-nao-segura-o-episodio-aberto", SomJogoMudoNaoSegura);
        Caso("som-travado-evento-so-numeros-linha-nao-vira-falha-e-amostra-do-sender", SomEventoELinha);
        Caso("som-travado-dispara-no-ligado-e-no-anonimo-nao-no-desligado-nem-so-marcar-e-som-voltou-nunca", SomGravadorDispara);
    }

    /// <summary>Uma amostra: tempo (ms), silêncio e descarte acumulados (ms), escrita em curso (ms).</summary>
    static SomTravado.Amostra Am(long t, long sil = 0, long desc = 0, long escrita = 0, long epoca = 1, bool pipe = true, string estado = "captura") =>
        new(t, estado, epoca, pipe, desc, sil, escrita, 0, 0, 0);

    /// <summary>Anda de <paramref name="de"/> a <paramref name="ate"/> de 2 em 2 s (a cadência de GravarSincronia) e devolve os avisos com o tempo em que saíram.</summary>
    static List<(long T, SomTravado.Aviso A)> AndarSom(SomTravado d, long de, long ate, Func<long, SomTravado.Amostra> amostra)
    {
        var r = new List<(long, SomTravado.Aviso)>();
        for (long t = de; t <= ate; t += 2000)
        {
            var a = d.Observar(amostra(t));
            if (a.Quando != SomTravado.Quando.Nada) r.Add((t, a));
        }
        return r;
    }

    static int Quantos(List<(long T, SomTravado.Aviso A)> l, SomTravado.Quando q) => l.Count(x => x.A.Quando == q);

    static void SomEscritaPresa10sEAbertura7s()
    {
        var d = new SomTravado();
        // abertura da imagem da pausa: o ffmpeg novo leva ~7 s para começar a ler e a escrita fica em curso esse tempo todo
        var abertura = AndarSom(d, 0, 30_000, t => Am(t, escrita: t < 8000 ? t : 0));
        Exigir(abertura.Count == 0, "uma escrita de 7 s (abertura da pausa) não pode disparar: " + abertura.Count);
        // escrita presa de verdade: começa em 0, aos 10 s dispara, uma vez só
        d = new SomTravado();
        var r = AndarSom(d, 0, 60_000, t => Am(t, escrita: t < 30_000 ? t : 0));
        Exigir(Quantos(r, SomTravado.Quando.Comecou) == 1, "devia disparar uma vez: " + r.Count);
        var c = r.First(x => x.A.Quando == SomTravado.Quando.Comecou);
        Exigir(c.T == 10_000 && c.A.Motivo == SomTravado.MotivoEscrita, $"disparou em {c.T} com {c.A.Motivo}");
        Exigir(Quantos(r, SomTravado.Quando.Voltou) == 1, "e voltar uma vez");
        // 9,9 s não basta
        d = new SomTravado();
        Exigir(AndarSom(d, 0, 20_000, t => Am(t, escrita: t == 8000 ? 9_900 : t > 8000 ? 0 : t)).Count == 0, "9,9 s não é 10 s");
    }

    static void SomEscritaAtravessaEpocas()
    {
        var d = new SomTravado();
        // a escrita começa em 0 e acaba em 40 s; o ffmpeg troca 3 vezes (epoca 1, 2, 3, 4) com a MESMA escrita em curso; falhas_escrita parado
        var r = AndarSom(d, 0, 70_000, t => Am(t, escrita: t < 41_000 ? t : 0, epoca: 1 + t / 12_000));
        Exigir(Quantos(r, SomTravado.Quando.Comecou) == 1, "a troca de época não pode zerar nem reabrir o episódio: " + string.Join(",", r.Select(x => x.A.Quando + "@" + x.T)));
        var v = r.Single(x => x.A.Quando == SomTravado.Quando.Voltou);
        // a última amostra com a escrita presa foi a de 40 s e ela começou em 0: 40 s
        Exigir(v.A.DuracaoMs == 40_000 && !v.A.LiveAcabou, "duração: " + v.A.DuracaoMs);
        Exigir(v.T == 50_000, "voltou 10 s depois da última amostra ruim: " + v.T);
    }

    static void SomSilencioEDescarte()
    {
        // os dois subindo a 100% da janela: dispara com 8 s de janela, uma vez; depois que param, volta
        var d = new SomTravado();
        var r = AndarSom(d, 0, 60_000, t => Am(t, sil: Math.Min(t, 20_000), desc: Math.Min(t, 20_000)));
        var c = r.Single(x => x.A.Quando == SomTravado.Quando.Comecou);
        Exigir(c.T == 8000 && c.A.Motivo == SomTravado.MotivoSilencioEDescarte, $"{c.T} {c.A.Motivo}");
        Exigir(Quantos(r, SomTravado.Quando.Voltou) == 1, "devia voltar depois que os contadores pararam");
        // 60%: 70% dispara; 50% não
        d = new SomTravado();
        Exigir(Quantos(AndarSom(d, 0, 30_000, t => Am(t, sil: t * 7 / 10, desc: t * 7 / 10)), SomTravado.Quando.Comecou) == 1, "70% dos dois devia disparar");
        d = new SomTravado();
        Exigir(AndarSom(d, 0, 60_000, t => Am(t, sil: t / 2, desc: t / 2)).Count == 0, "50% dos dois não dispara");
        // só silêncio: jogo mudo insere silêncio o tempo todo e não entrega pacote
        d = new SomTravado();
        Exigir(AndarSom(d, 0, 60_000, t => Am(t, sil: t)).Count == 0, "só silêncio não basta");
        // só descarte, sem escrita presa
        d = new SomTravado();
        Exigir(AndarSom(d, 0, 60_000, t => Am(t, desc: t)).Count == 0, "só descarte não basta");
        // sem destino ligado o pacer descarta e insere silêncio de propósito
        d = new SomTravado();
        Exigir(AndarSom(d, 0, 60_000, t => Am(t, sil: t, desc: t, pipe: false)).Count == 0, "pipe desligado não conta");
        // pausa de privacidade conta do mesmo jeito (o caso conhecido atravessa a pausa e a captura)
        d = new SomTravado();
        Exigir(Quantos(AndarSom(d, 0, 30_000, t => Am(t, escrita: t, estado: "pausa")), SomTravado.Quando.Comecou) == 1, "na pausa também dispara");
    }

    static void SomLimites()
    {
        // escrita presa de 40 s em 0, depois de novo em 100 s (menos de 5 min do primeiro início, aos 10 s) e em 330 s (mais de 5 min)
        var d = new SomTravado();
        static long Presa(long t) => t is >= 0 and < 40_000 ? t : t is >= 100_000 and < 140_000 ? t - 100_000 : t is >= 330_000 and < 370_000 ? t - 330_000 : 0;
        var r = AndarSom(d, 0, 420_000, t => Am(t, escrita: Presa(t)));
        var inicios = r.Where(x => x.A.Quando == SomTravado.Quando.Comecou).Select(x => x.T).ToList();
        Exigir(inicios.SequenceEqual(new long[] { 10_000, 340_000 }), "inícios: " + string.Join(",", inicios));
        Exigir(Quantos(r, SomTravado.Quando.Voltou) == 2, "dois fins: " + Quantos(r, SomTravado.Quando.Voltou));
        // no máximo 5 por live: um episódio a cada 6 min
        d = new SomTravado();
        static long Seis(long t) { long m = t % 360_000; return t >= 0 && m < 30_000 ? m : 0; }
        r = AndarSom(d, 0, 360_000 * 8, t => Am(t, escrita: Seis(t)));
        Exigir(Quantos(r, SomTravado.Quando.Comecou) == 5, "o sexto episódio da mesma live não sai: " + Quantos(r, SomTravado.Quando.Comecou));
        // live nova: a conta zera (o espaço de 5 min entre inícios já passou)
        d.FimDaLive();
        long base0 = 360_000 * 8;
        r = AndarSom(d, base0, base0 + 40_000, t => Am(t, escrita: t - base0));
        Exigir(Quantos(r, SomTravado.Quando.Comecou) == 1, "a live seguinte volta a ter 5");
    }

    static void SomContadorESalto()
    {
        // contador que volta (AudioPump novo): a janela recomeça, e só 8 s depois do recomeço pode disparar
        var d = new SomTravado();
        var r = AndarSom(d, 0, 6000, t => Am(t, sil: t, desc: t));
        Exigir(r.Count == 0, "6 s de janela ainda não prova nada");
        r = AndarSom(d, 8000, 30_000, t => Am(t, sil: t - 8000, desc: t - 8000));
        Exigir(r.Count > 0 && r[0].T == 16_000, "recomeçou do zero aos 8 s: só dispara com 8 s novos: " + (r.Count > 0 ? r[0].T : -1));
        // salto de tempo (PC dormiu): os contadores e a escrita pulam juntos e a primeira amostra depois só serve de referência
        d = new SomTravado();
        AndarSom(d, 0, 4000, t => Am(t, sil: t, desc: t));
        long dep = 4000 + 3_600_000;
        var a = d.Observar(Am(dep, sil: 4000 + 3_600_000, desc: 4000 + 3_600_000, escrita: 3_600_000));
        Exigir(a.Quando == SomTravado.Quando.Nada, "a primeira amostra depois de um salto não prova nada");
        // a escrita em curso de horas (o sono do PC) só vale depois de 10 s contínuos desde a nova referência: 2 s, 4 s, 6 s e 8 s depois ainda não
        for (long k = 2000; k <= 8000; k += 2000)
            Exigir(d.Observar(Am(dep + k, sil: 4000 + 3_600_000, desc: 4000 + 3_600_000, escrita: 3_600_000 + k)).Quando == SomTravado.Quando.Nada, $"{k} ms depois do salto ainda é cedo");
        a = d.Observar(Am(dep + 10_000, sil: 4000 + 3_600_000, desc: 4000 + 3_600_000, escrita: 3_610_000));
        Exigir(a.Quando == SomTravado.Quando.Comecou && a.Motivo == SomTravado.MotivoEscrita, "escrita ainda presa 10 s depois do salto: " + a.Quando);
        // sem salto, uma escrita presa que atravessa trocas de época dispara aos 10 s (o defeito real não pode ser atrasado)
        d = new SomTravado();
        var cont = AndarSom(d, 0, 20_000, t => Am(t, escrita: t, epoca: 1 + t / 3000));
        Exigir(cont.Count == 1 && cont[0].T == 10_000, "sem salto dispara aos 10 s: " + string.Join(",", cont.Select(x => x.T)));
        // tempo andando para trás também recomeça
        d = new SomTravado();
        d.Observar(Am(100_000));
        Exigir(d.Observar(Am(50_000, escrita: 20_000)).Quando == SomTravado.Quando.Nada, "tempo que voltou recomeça");
    }

    static void SomCasosDaRevisao()
    {
        // (a) com pipe_ligado alternando e a época trocando a cada 3 s: continua uma escrita só, dispara uma vez aos 10 s
        var d = new SomTravado();
        var r = AndarSom(d, 0, 40_000, t => Am(t, escrita: t < 30_000 ? t : 0, epoca: 1 + t / 3000, pipe: t / 2000 % 2 == 0));
        Exigir(Quantos(r, SomTravado.Quando.Comecou) == 1 && r[0].T == 10_000 && r[0].A.Motivo == SomTravado.MotivoEscrita, "pipe alternando: " + string.Join(",", r.Select(x => x.A.Quando + "@" + x.T)));
        // duração em (b): da abertura da janela que provou (t = 0) até a última amostra com o problema (24 s: 60% de uma janela de 10 s)
        d = new SomTravado();
        r = AndarSom(d, 0, 60_000, t => Am(t, sil: Math.Min(t, 20_000), desc: Math.Min(t, 20_000)));
        var v = r.Single(x => x.A.Quando == SomTravado.Quando.Voltou);
        Exigir(v.A.DuracaoMs == 24_000, "duração em (b): " + v.A.DuracaoMs);
        // os 5 min entre inícios não atravessam lives: um episódio, a live acaba, a seguinte (1 min depois) também reporta
        d = new SomTravado();
        AndarSom(d, 0, 20_000, t => Am(t, escrita: t));
        d.FimDaLive();
        r = AndarSom(d, 80_000, 100_000, t => Am(t, escrita: t - 80_000));
        Exigir(Quantos(r, SomTravado.Quando.Comecou) == 1, "a live seguinte não herda o freio de 5 min");
        // parada de ~7 s já paga (o ffmpeg demorou e o pacer pagou com silêncio e descarte): dispara (b) mesmo com o som de volta. Comportamento conhecido, documentado
        d = new SomTravado();
        r = AndarSom(d, 0, 30_000, t => Am(t, sil: Math.Clamp(t - 2000, 0, 7000), desc: Math.Clamp(t - 2000, 0, 7000)));
        Exigir(Quantos(r, SomTravado.Quando.Comecou) == 1 && r[0].A.Motivo == SomTravado.MotivoSilencioEDescarte, "parada de 7 s já paga dispara (b): " + string.Join(",", r.Select(x => x.A.Quando + "@" + x.T)));
        // o fim leva as lives do início, mesmo que depois do fim da live a lista já esteja vazia
        d = new SomTravado();
        string lives = "[{\"transmissao\":\"LIV-9\",\"papel\":\"transmite\"}]";
        var ini = d.Observar(Am(0)); var c = default(SomTravado.Aviso);
        for (long t = 2000; c.Quando == SomTravado.Quando.Nada; t += 2000) c = d.Observar(Am(t, escrita: t));
        var ev = d.Montar(c, Am(10_000, escrita: 10_000), lives)!.Value;
        Exigir(ev.Tipo == "falha" && ev.Evento["lives"]![0]!["transmissao"]!.GetValue<string>() == "LIV-9", ev.Evento.ToJsonString());
        var fim = d.Montar(d.FimDaLive(), null, "[]")!.Value;
        Exigir(fim.Tipo == "som_voltou" && fim.Evento["lives"]![0]!["transmissao"]!.GetValue<string>() == "LIV-9" && fim.Evento["como"]!.GetValue<string>() == "live_acabou", fim.Evento.ToJsonString());
    }

    /// <summary>
    /// A série de áudio da live real 38jiznJMe7 (2026-12-10, hora 17, -03:00), uma amostra a cada ~2 s, de 41:02.4 a 41:54.5. O início saiu em 41:12.4 (silencio_e_descarte).
    /// O som_voltou antigo saiu em 41:24.5 com uma escrita presa havia 7126 ms; o som só se acertou por volta de 41:42.
    /// </summary>
    static void SomSerieDaLive38jiznJMe7()
    {
        // "min:seg.d epoca descartado_ms silencio_inserido_ms escrita_em_curso_ms", como no sincronia-1.ndjson
        string serie = "41:02.4 15 5290 650 0;41:04.4 15 5290 650 30;41:06.4 15 6926 2016 34;41:08.4 15 8576 3076 102;41:10.4 15 10346 5136 69;41:12.4 15 11936 6816 630;"
            + "41:14.4 15 13466 7356 36;41:16.4 16 14186 7636 0;41:18.4 17 14966 7656 1120;41:20.4 17 16416 7656 3117;41:22.4 17 17796 7656 5120;41:24.4 17 19196 7656 7126;"
            + "41:26.4 17 20836 7656 9119;41:28.4 17 22656 7656 128;41:30.4 17 23377 8677 76;41:32.4 17 24370 10110 21;41:34.4 17 26140 11450 27;41:36.5 17 28040 12690 22;"
            + "41:38.4 17 29980 16210 27;41:40.5 17 30920 16270 12;41:42.4 17 31180 16900 0;41:44.5 17 31180 16920 0;41:46.4 17 31180 17010 108;41:48.4 17 31180 17040 47;"
            + "41:50.5 17 31180 17110 0;41:52.4 17 31180 17130 0;41:54.5 17 31180 17220 219";
        var amostras = serie.Split(';').Select(s =>
        {
            var c = s.Split(' '); var h = c[0].Split(':'); var sd = h[1].Split('.');
            long t = (long.Parse(h[0]) * 60 + long.Parse(sd[0])) * 1000 + long.Parse(sd[1]) * 100;
            return Am(t, desc: long.Parse(c[2]), sil: long.Parse(c[3]), escrita: long.Parse(c[4]), epoca: long.Parse(c[1]));
        }).ToList();
        var d = new SomTravado();
        var r = new List<(long T, SomTravado.Aviso A)>();
        foreach (var a in amostras) { var av = d.Observar(a); if (av.Quando != SomTravado.Quando.Nada) r.Add((a.T, av)); }
        long t0 = amostras[0].T;
        var ini = r.Single(x => x.A.Quando == SomTravado.Quando.Comecou);
        Exigir(ini.T - t0 == 10_000 && ini.A.Motivo == SomTravado.MotivoSilencioEDescarte, $"início em 41:12.4 por silencio_e_descarte: {ini.T - t0} {ini.A.Motivo}");
        var fim = r.SingleOrDefault(x => x.A.Quando == SomTravado.Quando.Voltou);
        Exigir(fim.A.Quando == SomTravado.Quando.Voltou, "o episódio devia fechar até 41:54.5: " + string.Join(",", r.Select(x => x.A.Quando + "@" + (x.T - t0))));
        // o descarte e o silêncio subiram até 41:42.4 e a escrita presa só acabou em 41:28: fecha 10 s depois (41:52.4), não em 41:24.5 com a escrita presa há 7 s
        Exigir(fim.T - t0 == 50_000, "fechou 10 s depois da última amostra com o som ainda ruim (41:42.4): " + (fim.T - t0));
        Exigir(fim.A.DuracaoMs == 40_000 && !fim.A.LiveAcabou, "duração de 41:02.4 a 41:42.4: " + fim.A.DuracaoMs);
        // uma escrita presa a 4 s (ainda relevante) mantém o episódio aberto mesmo com o descarte e o silêncio parados
        d = new SomTravado();
        var q = AndarSom(d, 0, 80_000, t => Am(t, sil: Math.Min(t, 20_000), desc: Math.Min(t, 20_000), escrita: t is >= 22_000 and < 50_000 ? 4_000 : 0));
        var v = q.Single(x => x.A.Quando == SomTravado.Quando.Voltou);
        Exigir(v.T == 58_000, "escrita de 4 s mantém aberto até 10 s depois da última: " + v.T);
    }

    /// <summary>
    /// Revisão 2026-12-10: na fase de FECHAR, a escrita presa da abertura da tela de pausa (~7 s para o ffmpeg novo começar a ler, estado "pausa") não prova que o som segue ruim.
    /// Episódio aberto por silêncio e descarte até 20 s; a pausa abre aos 22 s com uma escrita que chega a 8 s: o episódio fecha 10 s depois da última condição de começar (24 s: a janela de 10 s ainda vê o descarte subindo), 34 s, não 10 s depois da escrita (40 s).
    /// </summary>
    static void SomAberturaDaPausaNaoSegura()
    {
        var d = new SomTravado();
        var r = AndarSom(d, 0, 60_000, t => t < 22_000 ? Am(t, sil: Math.Min(t, 20_000), desc: Math.Min(t, 20_000))
            : Am(t, sil: 20_000, desc: 20_000, escrita: t < 32_000 ? t - 22_000 : 0, estado: "pausa"));
        Exigir(Quantos(r, SomTravado.Quando.Comecou) == 1 && Quantos(r, SomTravado.Quando.Voltou) == 1, "um início e um fim: " + string.Join(",", r.Select(x => x.A.Quando + "@" + x.T)));
        var v = r.Single(x => x.A.Quando == SomTravado.Quando.Voltou);
        Exigir(v.T == 34_000, "a escrita da abertura da pausa (estado pausa) segurou o episódio aberto: fechou em " + v.T + " ms (era 34000; com a escrita contando, 40000)");
        // a mesma escrita em estado captura (o som da live de verdade) segue segurando: 8 s a partir de 22 s, última amostra relevante 30 s, fecha em 40 s
        d = new SomTravado();
        r = AndarSom(d, 0, 60_000, t => t < 22_000 ? Am(t, sil: Math.Min(t, 20_000), desc: Math.Min(t, 20_000))
            : Am(t, sil: 20_000, desc: 20_000, escrita: t < 32_000 ? t - 22_000 : 0));
        Exigir(r.Single(x => x.A.Quando == SomTravado.Quando.Voltou).T == 40_000, "em estado captura a escrita presa segue segurando o episódio");
    }

    /// <summary>Revisão 2026-12-10: um jogo mudo só soma silêncio (o descarte para): isso não é o som travado e não pode manter o episódio aberto na fase de fechar.</summary>
    static void SomJogoMudoNaoSegura()
    {
        var d = new SomTravado();
        // começa por escrita presa até 14 s; depois o jogo fica mudo (o silêncio sobe 1 s por segundo, nada é descartado)
        var r = AndarSom(d, 0, 120_000, t => t <= 14_000 ? Am(t, escrita: t) : Am(t, sil: t - 14_000, desc: 0));
        Exigir(Quantos(r, SomTravado.Quando.Comecou) == 1, "um início: " + string.Join(",", r.Select(x => x.A.Quando + "@" + x.T)));
        var v = r.Single(x => x.A.Quando == SomTravado.Quando.Voltou);
        Exigir(v.T == 24_000, "só silêncio subindo (descarte parado) manteve o episódio aberto: fechou em " + v.T + " ms (era 24000)");
    }

    static void SomFimDaLive()
    {
        var d = new SomTravado();
        var r = AndarSom(d, 0, 22_000, t => Am(t, escrita: t));
        Exigir(Quantos(r, SomTravado.Quando.Comecou) == 1, "começou");
        var f = d.FimDaLive();
        Exigir(f.Quando == SomTravado.Quando.Voltou && f.LiveAcabou && f.DuracaoMs == 22_000, $"fim da live: {f.Quando} {f.LiveAcabou} {f.DuracaoMs}");
        Exigir(d.FimDaLive().Quando == SomTravado.Quando.Nada, "o fim só sai uma vez");
        // sem episódio: nada
        d = new SomTravado();
        AndarSom(d, 0, 6000, t => Am(t));
        Exigir(d.FimDaLive().Quando == SomTravado.Quando.Nada, "live acabou sem episódio");
    }

    static void SomEventoELinha()
    {
        var lives = new JsonArray(new JsonObject { ["transmissao"] = "LIV-1", ["papel"] = "transmite", ["espectadores"] = 2 });
        var am = new SomTravado.Amostra(1, "pausa", 7, true, 8120, 6300, 10_240, 3, 2, 5);
        var j = SomTravado.EventoDeInicio(am, SomTravado.MotivoEscrita, lives);
        Exigir(j["tipo_falha"]!.GetValue<string>() == "som_travado" && j["motivo"]!.GetValue<string>() == "escrita_presa" && j["estado"]!.GetValue<string>() == "pausa", j.ToJsonString());
        Exigir(j["escrita_em_curso_ms"]!.GetValue<long>() == 10_240 && j["descartado_ms"]!.GetValue<long>() == 8120 && j["silencio_inserido_ms"]!.GetValue<long>() == 6300
            && j["epoca"]!.GetValue<long>() == 7 && j["pipe_ligado"]!.GetValue<bool>() && j["falhas_escrita"]!.GetValue<long>() == 3
            && j["relogio_perdido"]!.GetValue<long>() == 2 && j["relogio_reancorado"]!.GetValue<long>() == 5 && j["lives"] is JsonArray, j.ToJsonString());
        var chaves = j.Select(x => x.Key).OrderBy(x => x).ToArray();
        Exigir(chaves.SequenceEqual(new[] { "descartado_ms", "epoca", "escrita_em_curso_ms", "estado", "falhas_escrita", "linha", "lives", "motivo", "pipe_ligado", "relogio_perdido", "relogio_reancorado", "silencio_inserido_ms", "tipo_falha" }),
            "só os campos combinados (nada de janela, app ou nome): " + string.Join(",", chaves));
        var fim = SomTravado.EventoDeFim(new SomTravado.Aviso(SomTravado.Quando.Voltou, DuracaoMs: 40_000), lives.DeepClone()); // um nó só tem um pai
        Exigir(fim["duracao_ms"]!.GetValue<long>() == 40_000 && fim["como"]!.GetValue<string>() == "voltou" && fim["tipo_falha"] == null, fim.ToJsonString());
        // a linha de log não pode virar um segundo evento "falha" (Gravidade.EhFalha), com ou sem a hora na frente
        foreach (var aviso in new[] { new SomTravado.Aviso(SomTravado.Quando.Comecou, SomTravado.MotivoEscrita), new SomTravado.Aviso(SomTravado.Quando.Comecou, SomTravado.MotivoSilencioEDescarte),
                     new SomTravado.Aviso(SomTravado.Quando.Voltou, DuracaoMs: 40_000, LiveAcabou: true) })
            Exigir(!Gravidade.EhFalha("12:00:00.000 " + SomTravado.Linha(aviso, am)) && !Gravidade.EhFalha(SomTravado.Linha(aviso, null)), "a linha de log virou falha: " + SomTravado.Linha(aviso, am));
        // a amostra sai do mesmo JSON que o StreamSender.SyncSnapshot() entrega
        JsonObject Sync(string estado, JsonNode? audio) => new() { ["estado"] = estado, ["audio"] = audio, ["pacotes"] = null };
        JsonObject Audio() => new() { ["epoca"] = 4, ["pipe_ligado"] = true, ["descartado_ms"] = 100L, ["silencio_inserido_ms"] = 200L, ["escrita_em_curso_ms"] = 300L, ["falhas_escrita"] = 1L, ["relogio_perdido"] = 2L, ["relogio_reancorado"] = 3L };
        var lida = SomTravado.AmostraDe(Sync("captura", Audio()), 9)!.Value;
        Exigir(lida == new SomTravado.Amostra(9, "captura", 4, true, 100, 200, 300, 1, 2, 3), lida.ToString());
        Exigir(SomTravado.AmostraDe(Sync("pausa_de_privacidade", Audio()), 9)!.Value.Estado == "pausa", "pausa");
        Exigir(SomTravado.AmostraDe(Sync("parado", Audio()), 9) == null && SomTravado.AmostraDe(Sync("captura", null), 9) == null && SomTravado.AmostraDe(null, 9) == null, "parado, sem áudio e sem snapshot não dão amostra");
    }

    static void SomGravadorDispara()
    {
        var am = new SomTravado.Amostra(1, "captura", 7, true, 8120, 6300, 10_240, 0, 0, 0);
        JsonObject Inicio() => SomTravado.EventoDeInicio(am, SomTravado.MotivoEscrita, new JsonArray());
        JsonObject Fim() => SomTravado.EventoDeFim(new SomTravado.Aviso(SomTravado.Quando.Voltou, DuracaoMs: 40_000), new JsonArray());
        using var srv = new ServidorFalso();
        // Ligado (Completo): dispara como as outras falhas graves
        var s = Sessao(3, 1);
        using var envio = Criar(srv, s);
        var g = new GravadorLocal(envio); g.LiveComecou("propria");
        s.Evento("som_voltou", Fim());
        Exigir(!s.E.TetoPendente && s.E.Pacotes.Count == 0, "o fim do som travado nunca dispara envio");
        s.Evento("falha", Inicio());
        Exigir(s.E.TetoPendente && s.Motivo(Q1) == nameof(Disparo.FalhaGrave) && s.Pacote(Q1) != null, "no Ligado o som travado devia disparar: " + s.Motivo(Q1));
        // Anônimo: dispara também
        var a = Sessao(3, 1);
        using var ea = EnvioEssencial(srv, a, ModoEnvio.Anonimo);
        var ga = new GravadorLocal(ea); ga.LiveComecou("propria");
        a.Evento("falha", Inicio());
        Exigir(a.E.TetoPendente && a.Motivo(Q1) == nameof(Disparo.FalhaGrave), "no Anônimo o som travado devia disparar: " + a.Motivo(Q1));
        // Desligado: nunca
        var d0 = Sessao(3, 1); d0.E.NaoEnviar = true; d0.Salvar();
        using var ed = EnvioEssencial(srv, d0, ModoEnvio.Desligado);
        var gd = new GravadorLocal(ed); gd.LiveComecou("propria");
        d0.Evento("falha", Inicio());
        Exigir(!d0.E.TetoPendente && d0.E.Pacotes.Count == 0, "no Desligado nada sobe sozinho");
        // só quando eu marcar: só a marcação vale
        var m = Sessao(3, 1);
        using var em = Criar(srv, m);
        var gm = new GravadorLocal(em) { SoQuandoMarcar = () => true }; gm.LiveComecou("propria");
        m.Evento("falha", Inicio());
        Exigir(!m.E.TetoPendente && m.E.Pacotes.Count == 0, "com 'só quando eu marcar' o som travado não libera a série");
    }
}

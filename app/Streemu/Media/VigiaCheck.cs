using Streemu.Util;

namespace Streemu.Media;

/// <summary>
/// Confere as regras do vigia da captura com os números de casos de campo, sem abrir janela, captura nem rede: --vigia-check.
/// Grava vigia-check.txt ao lado do .exe; código de saída 0 = todas as regras certas. Roda no scripts/testes-locais.ps1.
/// </summary>
static class VigiaCheck
{
    public static int Run()
    {
        var lines = new List<string>();
        int failures = 0;
        void Check(string name, bool got, bool want)
        {
            bool ok = got == want;
            if (!ok) failures++;
            lines.Add($"{(ok ? "OK   " : "FALHA")} {name}: {(got ? "sim" : "não")}" + (ok ? "" : $" (esperado {(want ? "sim" : "não")})"));
        }
        static Native.RECT R(int l, int t, int w, int h) => new() { Left = l, Top = t, Right = l + w, Bottom = t + h };
        bool Covers(Native.RECT client, Native.RECT monitor) => CaptureSource.CoveredFraction(client, monitor) >= CaptureSource.MinCoverage;
        var mon = R(0, 0, 2560, 1440);
        var second = R(2560, 0, 1920, 1080);

        // quanto do monitor a janela cobre
        Check("Spotify 1270x1030 em janela num monitor 2560x1440 cobre o monitor", Covers(R(400, 200, 1270, 1030), mon), false);
        Check("jogo em tela cheia 2560x1440 cobre o monitor", Covers(R(0, 0, 2560, 1440), mon), true);
        Check("jogo sem bordas com 1 pixel a menos (2560x1439) cobre o monitor", Covers(R(0, 0, 2560, 1439), mon), true);
        Check("jogo sem bordas com 1 pixel a mais (2560x1441) cobre o monitor", Covers(R(0, 0, 2560, 1441), mon), true);
        Check("janela maximizada com barra de título e barra de tarefas (2560x1361) cobre o monitor", Covers(R(0, 31, 2560, 1361), mon), false);
        Check("janela 1920x1080 no monitor 2560x1440 (do tamanho do OUTRO monitor) cobre o monitor", Covers(R(0, 0, 1920, 1080), mon), false);
        Check("jogo em tela cheia no segundo monitor cobre o segundo monitor", Covers(R(2560, 0, 1920, 1080), second), true);
        Check("janela 2560x1440 metade fora do monitor cobre o monitor", Covers(R(1280, 0, 2560, 1440), mon), false);

        // a troca do vigia (60 fps)
        Check("campo 2026-11-10: Spotify parado em janela (janela ~1/s, monitor ~54/s) troca para o monitor",
            StreamSender.ShouldSwitchMethod(60, 1, 54, altCapturesMonitor: true, windowCoversMonitor: false), false);
        Check("jogo em tela cheia com a captura da janela travada (janela ~5/s, monitor ~58/s) troca para o monitor",
            StreamSender.ShouldSwitchMethod(60, 5, 58, altCapturesMonitor: true, windowCoversMonitor: true), true);
        Check("captura do monitor travada (monitor ~2/s, janela ~55/s) troca para a janela",
            StreamSender.ShouldSwitchMethod(60, 2, 55, altCapturesMonitor: false, windowCoversMonitor: false), true);
        Check("jogo em tela cheia mandando pouco de verdade (janela ~20/s, monitor ~25/s) troca",
            StreamSender.ShouldSwitchMethod(60, 20, 25, altCapturesMonitor: true, windowCoversMonitor: true), false);
        Check("janela ~30/s e monitor ~40/s (o outro não pega 1,5x mais) troca",
            StreamSender.ShouldSwitchMethod(60, 30, 40, altCapturesMonitor: true, windowCoversMonitor: true), false);
        // monitor escolhido na aba Telas: as duas capturas são do monitor inteiro (mesma imagem), então sempre pode trocar
        Check("campo 2026-11-12: monitor pelo gfxcapture ~1/s com o RoR2 em 4K, ddagrab do mesmo monitor ~60/s troca",
            StreamSender.ShouldSwitchMethod(60, 1, 60, altCapturesMonitor: true, windowCoversMonitor: true), true);
        Check("monitor pelo ddagrab ~2/s (Hookshot), gfxcapture do mesmo monitor ~50/s troca",
            StreamSender.ShouldSwitchMethod(60, 2, 50, altCapturesMonitor: true, windowCoversMonitor: true), true);
        Check("monitor parado de verdade (área de trabalho: ~1/s pelos dois) troca",
            StreamSender.ShouldSwitchMethod(60, 1, 2, altCapturesMonitor: true, windowCoversMonitor: true), false);

        // quando passar pela sonda (primeira live: cada segundo aqui é slideshow para quem assiste)
        Check("quase parada (~1/s) há 2 s: passa pela sonda", StreamSender.ShouldProbe(2, 2), true);
        Check("quase parada há só 1 s: passa pela sonda", StreamSender.ShouldProbe(1, 1), false);
        Check("engasgada (~25 de 60, janela de jogo em tela cheia) há 6 s: passa pela sonda", StreamSender.ShouldProbe(0, 6), true);
        Check("engasgada há só 5 s: passa pela sonda", StreamSender.ShouldProbe(0, 5), false);

        // a live voltou sozinha durante a sonda? (mediana do que ela recebeu)
        Check("campo 2026-11-12: um segundo de 44/s entre vários de ~1/s (mediana 1): voltou sozinha", StreamSender.Recovered(60, 1), false);
        Check("mediana 30 de 60 durante a sonda: voltou sozinha", StreamSender.Recovered(60, 30), false);
        Check("mediana 52 de 60 durante a sonda: voltou sozinha", StreamSender.Recovered(60, 52), true);

        // a captura travou (uma nova do mesmo método pega bem mais)?
        Check("Hookshot: live ~3/s, captura nova da janela ~49/s: travou", StreamSender.IsStale(60, 3, 49), true);
        Check("live engasgada ~30/s, captura nova ~58/s: travou", StreamSender.IsStale(60, 30, 58), true);
        Check("live ~30/s, captura nova ~38/s (o jogo é que está nisso): travou", StreamSender.IsStale(60, 30, 38), false);
        Check("live ~1/s, captura nova ~2/s (load): travou", StreamSender.IsStale(60, 1, 2), false);

        // espera até a próxima sonda depois de "é o jogo"
        Check("campo 2026-11-12: quase parado em toda sonda, a espera não passa de 20 s",
            StreamSender.NextBackoff(TimeSpan.FromSeconds(20), 2, 60) <= TimeSpan.FromSeconds(20), true);
        Check("jogo estável a ~40 de 60 (GPU a 100%): a espera chega a 40 s",
            StreamSender.NextBackoff(TimeSpan.FromSeconds(20), 40, 60) == TimeSpan.FromSeconds(40), true);
        Check("jogo estável a ~40 de 60: a espera passa de 60 s",
            StreamSender.NextBackoff(TimeSpan.FromSeconds(60), 40, 60) > TimeSpan.FromSeconds(60), false);

        // encoder aos trancos com a captura em dia (áudio e vídeo da captura desalinhados): reabre a captura
        Check("campo 2026-11-12 13:24: captura 60/s, encoder \"0 0 0 132 12 82 148 47\": encoder aos trancos",
            StreamSender.EncoderStutters(new[] { (60, 0), (59, 0), (60, 0), (60, 132), (59, 12), (60, 82), (60, 148), (60, 47) }, 60), true);
        Check("captura e encoder a 60/s: encoder aos trancos",
            StreamSender.EncoderStutters(new[] { (60, 60), (59, 61), (60, 59), (60, 60), (61, 60), (60, 60), (60, 61), (59, 60) }, 60), false);
        Check("placa cheia: captura a 5–30/s e encoder junto (13:23:47–58): encoder aos trancos",
            StreamSender.EncoderStutters(new[] { (5, 10), (6, 9), (33, 9), (28, 49), (15, 28), (20, 33), (18, 33), (9, 14) }, 60), false);
        Check("um tranco só (0 e depois 120) com o resto em dia: encoder aos trancos",
            StreamSender.EncoderStutters(new[] { (60, 60), (60, 0), (60, 120), (60, 60), (60, 60), (60, 60), (60, 60), (60, 60) }, 60), false);

        // imagem presa com a captura em dia (DetectorDeVideoPreso). Em que segundo (a partir de 1) dispara, ou 0 se nunca
        static int PresoEm(int fps, params (int Novos, int Saindo, int Repetidos)[] s)
        {
            var d = new DetectorDeVideoPreso();
            for (int i = 0; i < s.Length; i++) if (d.Observar(s[i].Novos, s[i].Saindo, s[i].Repetidos, fps)) return i + 1;
            return 0;
        }
        static (int, int, int)[] Serie(int novos, int[] saindo, int[] repetidos) => saindo.Zip(repetidos, (a, b) => (novos, a, b)).ToArray();
        static (int, int, int)[] Igual(int vezes, int novos, int saindo, int repetidos) => Enumerable.Repeat((novos, saindo, repetidos), vezes).ToArray();
        void Preso(string name, int got, int want) => Check($"{name} (disparou em {got}, esperado {want})", got == want, true);
        var preso60 = Serie(60, new[] { 57, 0, 0, 147, 0, 146, 0, 0, 147, 0, 146, 0, 0, 147 }, new[] { 0, 0, 0, 145, 0, 144, 0, 0, 145, 0, 144, 0, 0, 145 });
        Preso("ffmpeg real a 60 fps, presa a partir do 2º segundo: dispara em 7 s de imagem presa", PresoEm(60, preso60), 8);
        Preso("ffmpeg real a 120 fps, presa a partir do 2º segundo",
            PresoEm(120, Serie(118, new[] { 117, 0, 0, 293, 0, 293, 0, 0, 292 }, new[] { 0, 0, 0, 291, 0, 291, 0, 0, 290 })), 8);
        Preso("LIV-421: ~60 novos, 66 saindo, 58 de cada 60 repetidos, todo segundo", PresoEm(60, Igual(12, 60, 66, 64)), 7);
        Preso("parada de 4 s que o ffmpeg paga", PresoEm(60, Serie(60, new[] { 59, 0, 0, 0, 244, 60, 61, 61 }, new[] { 0, 0, 0, 0, 234, 0, 0, 0 })), 0);
        Preso("parada de 8 s que o ffmpeg paga (480 saindo, 486 repetidos)",
            PresoEm(60, Serie(60, new[] { 55, 0, 0, 0, 0, 0, 0, 0, 480, 70, 60, 61 }, new[] { 0, 0, 0, 0, 0, 0, 0, 0, 486, 1, 0, 0 })), 0);
        Preso("live normal a 90 FPS com 68 novos e 22 repetidos", PresoEm(90, Igual(30, 68, 90, 22)), 0);
        Preso("live normal a 120 FPS com 42% repetidos", PresoEm(120, Igual(30, 70, 120, 50)), 0);
        Preso("jogo a 20 quadros/s numa live de 120 pelo gfxcapture (83% repetidos)", PresoEm(120, Igual(30, 20, 120, 100)), 0);
        Preso("o mesmo jogo, com a saída irregular", PresoEm(120, Enumerable.Range(0, 30).Select(i => i % 2 == 0 ? (20, 108, 97) : (20, 132, 103)).ToArray()), 0);
        Preso("PC saturado: o encoder só recebe 1 em cada 5 quadros novos (reabrir não ajuda)", PresoEm(100, Igual(30, 100, 100, 80)), 0);
        Preso("carregamento (0 a 5 novos)", PresoEm(60, Enumerable.Range(0, 30).Select(i => (i % 6, 60, 60)).ToArray()), 0);
        Preso("tela parada", PresoEm(60, Igual(30, 0, 60, 60)), 0);
        Preso("encoder mudo de vez (0 saindo): é parada, não imagem repetida", PresoEm(60, Igual(30, 60, 0, 0)), 0);
        Preso("linha do stderr atrasada (0 e depois o dobro)", PresoEm(60, Enumerable.Range(0, 30).Select(i => i % 2 == 0 ? (60, 0, 0) : (60, 120, 0)).ToArray()), 0);
        Preso("presa com a linha do stderr atrasada: a soma da janela não muda e dispara igual",
            PresoEm(60, Serie(60, new[] { 57, 0, 0, 0, 147, 146, 0, 0, 147, 146 }, new[] { 0, 0, 0, 0, 145, 144, 0, 0, 145, 144 })), 8);
        var preso = new DetectorDeVideoPreso();
        foreach (var (n, sai, r) in preso60.Take(7)) preso.Observar(n, sai, r, 60);
        Check("imagem presa há 6 s: suspeita antes de disparar (os trancos já usam o motivo certo)", preso.Suspeita, true);
        preso.Zerar(); // pausa, captura nova e segundo que não é do sensor
        Check("pausa no meio: a suspeita some e a conta recomeça", preso.Suspeita || preso60.Skip(7).Take(6).Any(x => preso.Observar(x.Item1, x.Item2, x.Item3, 60)), false);
        preso.Zerar();
        foreach (var (n, sai, r) in preso60.Take(7)) preso.Observar(n, sai, r, 60);
        Check("troca de FPS no meio: a conta recomeça", preso.Observar(60, 0, 0, 90) || preso.Suspeita, false);
        preso.Zerar();
        bool seguiu = false;
        foreach (var (n, sai, r) in preso60) seguiu = preso.Observar(n, sai, r, 60);
        Check("enquanto segue presa, continua dizendo que está (a reabertura pode ter que esperar)", seguiu, true);
        // 2026-12-10, live 38jiznJMe7: presa, a live solta rajadas boas isoladas a cada ~4 s (21 a 34 reais com ~30 novos); um segundo bom só não prova que voltou
        Check("um segundo bom isolado (35 reais com 60 novos) não desfaz a imagem presa", preso.Observar(60, 90, 55, 60), true);
        Check("depois dele a suspeita continua", preso.Suspeita, true);
        for (int i = 0; i < 5; i++) preso.Observar(60, 60, 58, 60);
        Check("segundos ruins no meio desfazem a sequência de bons: o próximo bom também é isolado", preso.Observar(60, 90, 55, 60), true);
        Check("dois segundos bons seguidos: voltou sozinha antes de reabrir, desfaz", preso.Observar(60, 90, 55, 60) || preso.Suspeita, false);
        preso.Zerar();
        // a série real do campo (41:30 a 42:04, 60 FPS, jogo a ~30 novos/s): novos/saindo/repetidos por segundo; faltam segundos no arquivo original (42:02)
        var serieDaLive = "41:30 22/68/65;41:31 23/58/46;41:32 28/49/45;41:33 21/37/33;41:34 27/68/64;41:35 31/54/76;41:36 26/25/0;41:37 36/121/118;41:38 35/51/48;41:39 31/48/43;41:40 27/50/48;"
            + "41:41 34/97/102;41:42 54/56/39;41:43 54/44/39;41:44 32/71/86;41:45 33/64/39;41:46 31/51/48;41:47 36/60/79;41:48 32/70/40;41:49 29/57/53;41:50 31/51/48;41:51 31/58/82;"
            + "41:52 32/75/41;41:53 25/56/53;41:54 35/48/45;41:55 35/70/79;41:56 36/64/43;41:57 47/43/40;41:58 52/86/79;41:59 52/45/41;42:00 54/45/41;42:01 53/87/79;42:03 50/44/40;42:04 51/65/79";
        string primeiroDisparo = "nenhum";
        foreach (var p in serieDaLive.Split(';'))
        {
            var cab = p.Split(' '); var n = cab[1].Split('/').Select(int.Parse).ToArray();
            int seg = int.Parse(cab[0].Substring(0, 2)) * 60 + int.Parse(cab[0].Substring(3)); // minuto:segundo, da hora 17
            bool presa = preso.Observar(n[0], n[1], n[2], 60); // todo segundo entra: o detector real vê todos
            if (presa && seg >= 41 * 60 + 47 && primeiroDisparo == "nenhum") primeiroDisparo = cab[0];
        }
        Check($"série real da live 38jiznJMe7: com a espera de 30 s acabando em 41:47, o 1º disparo sai em 41:55 (saiu em {primeiroDisparo}; com o segundo bom isolado zerando era 42:04)", primeiroDisparo == "41:55", true);
        // A juntada de tudo na série real, como o laço do StreamSender faz (revisão 2026-12-10): detector + pedido do relógio + espera de 30 s, um passo por segundo medido.
        // Caso da live: só a imagem presa (reabertura 1 às 41:16.3). O cenário "segunda perda do relógio às 41:39.5" é HIPOTÉTICO: o pacer de hoje não a pede (a live não tinha ficado
        // em dia, e o critério "pagou" que a cobriria foi retirado), mas ele testa a regra pura do pedido junto da espera de 30 s. Antes da correção, a presa que o detector já via em 41:37 (a 20,7 s da reabertura 1; 19,7 s com a
        // reabertura 1 um segundo mais tarde) dobrava a espera para 60 s, e a reabertura 2 saía só em ~42:16-42:17, pior que os 42:04 de quando o detector zerava com 1 segundo bom.
        string Hora(double s) => $"{(int)(s / 60)}:{s % 60:00.0}";
        (double Reabriu, double PresaDesde, MotivoDeReabertura Motivo) Juntar(double reabertura1, bool segundaPerda)
        {
            var det = new DetectorDeVideoPreso(); var pedido = new PedidoDeRealinhamento(); var espera = new RealinhamentoDaCaptura();
            espera.Pediu(reabertura1);
            double presaDesde = -1; bool pediu = false;
            foreach (var p in serieDaLive.Split(';'))
            {
                var cab = p.Split(' '); var n = cab[1].Split('/').Select(int.Parse).ToArray();
                double seg = int.Parse(cab[0].Substring(0, 2)) * 60 + int.Parse(cab[0].Substring(3)); // minuto:segundo, da hora 17
                pedido.SegundoMedido(seg, PedidoDeRealinhamento.SegundoBom(n[0], n[1], n[2], 60));
                bool presa = det.Observar(n[0], n[1], n[2], 60);
                if (presa && presaDesde < 0) presaDesde = seg;
                if (segundaPerda && !pediu && seg >= 41 * 60 + 39.5) { pedido.Pedir(); pediu = true; }
                var m = pedido.Decidir(espera, seg, false, presa, true);
                if (m != MotivoDeReabertura.Nenhum) return (seg, presaDesde, m);
            }
            return (-1, presaDesde, MotivoDeReabertura.Nenhum);
        }
        foreach (var (r1, relogio) in new[] { (41 * 60 + 16.3, true), (41 * 60 + 17.3, true), (41 * 60 + 16.3, false), (41 * 60 + 17.3, false) })
        {
            var (reabriu, presaDesde, motivo) = Juntar(r1, relogio);
            Check($"série real, reabertura 1 às {Hora(r1)}{(relogio ? " e segunda perda do relógio às 41:39.5 (hipotético)" : ", só a imagem presa")}: a presa já vem às {Hora(presaDesde)} e a reabertura 2 sai às {Hora(reabriu)} ({motivo}), logo que a espera de 30 s acaba (não aos 60 s: 42:16)",
                presaDesde is >= 0 and <= 41 * 60 + 39 && reabriu >= r1 + 30 && reabriu <= 41 * 60 + 55 && motivo == (relogio ? MotivoDeReabertura.RelogioPerdido : MotivoDeReabertura.ImagemRepetida), true);
        }
        preso.Zerar();
        Check("depois da live presa e reaberta, a conta recomeça do zero", preso.Observar(50, 60, 5, 60) || preso.Suspeita, false);

        // a ligação: detector, trancos e FPS automático vendo os mesmos segundos, na ordem do ObserveLocked. 90 FPS com o jogo a 68 (mediana abaixo de 80% da meta, sem gargalo)
        var junto = new DetectorDeVideoPreso(); var seguidor = new SeguidorDaCaptura(); var anel = new Queue<(int, int)>();
        string? motivoDosTrancos = null; int trancosEm = 0, desceuEm = 0, segundo = 0;
        void Segundo(int saindo, int repetidos)
        {
            segundo++;
            junto.Observar(68, saindo, repetidos, 90);
            anel.Enqueue((68, saindo)); while (anel.Count > 8) anel.Dequeue();
            if (motivoDosTrancos == null && StreamSender.EncoderStutters(anel, 90)) { trancosEm = segundo; motivoDosTrancos = StreamSender.MotivoDosTrancos(relogioPerdeu: false, junto); }
            if (StreamSender.ServeAoSeguidor(junto) && seguidor.Observar(90, 68, saindo, "sensor") != null && desceuEm == 0) desceuEm = segundo;
        }
        for (int i = 0; i < 60; i++) Segundo(90, 22);
        for (int i = 0; i < 15; i++) Segundo(i % 5 is 2 or 4 ? 220 : 0, i % 5 is 2 or 4 ? 218 : 0); // presa, sem ninguém reabrir (a espera ainda vale)
        Check($"90 FPS, jogo a 68, 60 s boa e 15 s presa: o FPS automático desce (segundo {desceuEm})", desceuEm != 0, false);
        Check($"a mesma série: os trancos disparam no 4º segundo presa (segundo {trancosEm}) com o motivo da imagem presa, não o de gargalo (\"{motivoDosTrancos}\")",
            trancosEm == 64 && motivoDosTrancos == StreamSender.MotivoImagemRepetida, true);
        for (int i = 0; i < 60; i++) Segundo(i % 5 == 0 ? 30 : 88, i % 5 == 0 ? 0 : 20); // gargalo de verdade: saída baixa, sem ficar presa
        Check("depois, com gargalo de verdade na mesma live, o FPS automático ainda desce", desceuEm != 0, true);
        Check("relógio do áudio perdido: é o motivo dos trancos mesmo sem suspeita", StreamSender.MotivoDosTrancos(relogioPerdeu: true, new DetectorDeVideoPreso()) == StreamSender.MotivoRelogioPerdido, true);
        Check("trancos sem relógio perdido nem imagem presa: seguem como gargalo", StreamSender.MotivoDosTrancos(relogioPerdeu: false, new DetectorDeVideoPreso()) == "encoder aos trancos", true);
        // fase B da spec 049: o pedido do espectador entra no mesmo pedido guardado, com a mesma espera de 30/60 s
        {
            var esp = new RealinhamentoDaCaptura(); var ped = new PedidoDeRealinhamento();
            ped.PedirDoEspectador();
            Check("pedido do espectador conta como pendente", ped.Pendente, true);
            Check("sem espera anterior, o pedido do espectador sai na hora com o motivo novo", ped.Decidir(esp, 100, false, false, true) == MotivoDeReabertura.PedidoDoEspectador, true);
            Check("e o pedido some ao sair", ped.Pendente, false);
            esp.Pediu(100); ped.Reiniciar(); ped.PedirDoEspectador();
            Check("dentro dos 30 s o pedido do espectador não sai e fica guardado (a resposta é esperando)", ped.Decidir(esp, 125, false, false, true) == MotivoDeReabertura.Nenhum && ped.Pendente, true);
            Check("a espera acabando, o pedido guardado sai", ped.Decidir(esp, 130, false, false, true) == MotivoDeReabertura.PedidoDoEspectador, true);
            // não é por imagem: pedido a 10 s da reabertura dobra a espera para 60 s (como o relógio); a imagem presa sozinha, sem imagem boa antes, seguia nos 30 s
            var e2 = new RealinhamentoDaCaptura(); var p2 = new PedidoDeRealinhamento();
            e2.Pediu(100); p2.PedirDoEspectador();
            Check("pedido do espectador a 10 s da reabertura espera os 60 s (conta como não-imagem)", p2.Decidir(e2, 110, false, false, true) == MotivoDeReabertura.Nenhum && p2.Decidir(e2, 150, false, false, true) == MotivoDeReabertura.Nenhum && p2.Decidir(e2, 160, false, false, true) == MotivoDeReabertura.PedidoDoEspectador, true);
            var e3 = new RealinhamentoDaCaptura(); var p3 = new PedidoDeRealinhamento();
            e3.Pediu(100);
            Check("a imagem presa sozinha, nas mesmas condições, segue nos 30 s", p3.Decidir(e3, 110, false, true, true) == MotivoDeReabertura.Nenhum && p3.Decidir(e3, 130, false, true, true) == MotivoDeReabertura.ImagemRepetida, true);
            // o relógio perdido tem prioridade e leva o pedido do espectador junto (uma reabertura só)
            var p4 = new PedidoDeRealinhamento();
            p4.PedirDoEspectador(); p4.Pedir();
            Check("relógio perdido e pedido do espectador juntos saem com o motivo do relógio e limpam os dois", p4.Decidir(new RealinhamentoDaCaptura(), 100, false, false, true) == MotivoDeReabertura.RelogioPerdido && !p4.Pendente, true);
            // a imagem boa por 10 s seguidos descarta o pedido (como o do relógio); pausa e captura nova o apagam
            var p5 = new PedidoDeRealinhamento();
            p5.PedirDoEspectador();
            for (int s = 0; s < PedidoDeRealinhamento.SegundosBonsParaDescartar; s++) p5.SegundoMedido(200 + s, true);
            Check("10 segundos bons descartam o pedido do espectador", p5.Pendente, false);
            p5.PedirDoEspectador(); p5.Apagar();
            Check("a pausa ou a captura nova apagam o pedido do espectador", p5.Pendente, false);
            // não está livre (ffmpeg fora, reabertura já pendente): fica guardado
            var p6 = new PedidoDeRealinhamento();
            p6.PedirDoEspectador();
            Check("sem o laço livre o pedido do espectador não sai e continua guardado", p6.Decidir(new RealinhamentoDaCaptura(), 100, false, false, false) == MotivoDeReabertura.Nenhum && p6.Pendente, true);
            // quanto falta da espera (telemetria do conserto_pedido)
            var e7 = new RealinhamentoDaCaptura();
            Check("sem reabertura anterior não falta espera", e7.RestanteS(100, false) == 0, true);
            e7.Pediu(100);
            Check("30 s de espera, 12 s depois faltam 18", Math.Abs(e7.RestanteS(112, false) - 18) < 1e-9 && Math.Abs(e7.RestanteS(112, true) - 48) < 1e-9 && e7.RestanteS(200, false) == 0, true);
            Check("o motivo novo é uma reabertura sem imagem presa (ContaRealinhamento) e tem texto conhecido", StreamSender.MotivoPedidoDoEspectador == "pedido do espectador", true);
        }
        // revisão 2026-12-10, achado 1: a sonda de diagnóstico não tira o segundo do detector (senão o FPS automático contava os zerados como gargalo, sem o detector saber)
        Check("segundo do sensor com a captura aberta há 7 s serve ao detector", StreamSender.SegundoServeAoDetector("sensor", true, false, false, false, false, 7), true);
        Check("com a sonda de diagnóstico rodando o segundo ainda serve ao detector", StreamSender.SegundoServeAoDetector("sensor", true, false, false, false, true, 7), true);
        Check("pausa não serve ao detector", StreamSender.SegundoServeAoDetector("sensor", true, true, false, false, false, 7), false);
        Check("troca de configuração não serve ao detector", StreamSender.SegundoServeAoDetector("sensor", true, false, true, false, false, 7), false);
        Check("reabertura já pedida não serve ao detector", StreamSender.SegundoServeAoDetector("sensor", true, false, false, true, false, 7), false);
        Check("captura aberta há menos de 6 s não serve ao detector", StreamSender.SegundoServeAoDetector("sensor", true, false, false, false, false, 5), false);
        Check("segundo mudo não serve ao detector", StreamSender.SegundoServeAoDetector("mudo", true, false, false, false, false, 7), false);
        // achado 3: o relógio perdido só explica trancos por um minuto
        long t0 = 1_000_000;
        Check("relógio perdido há 10 s ainda explica os trancos", StreamSender.RelogioPerdeuRecente(t0, t0 + 10_000), true);
        Check("relógio perdido há 61 s não explica mais (trancos tardios são gargalo)", StreamSender.RelogioPerdeuRecente(t0, t0 + 61_000), false);
        Check("sem relógio perdido (0) nunca explica", StreamSender.RelogioPerdeuRecente(0, t0), false);
        var doisSegundos = new DetectorDeVideoPreso(); doisSegundos.Observar(60, 0, 0, 60);
        Check("um segundo só sem sair nada: suspeita", doisSegundos.Suspeita, false);
        doisSegundos.Observar(60, 0, 0, 60);
        Check("dois segundos seguidos sem sair nada, com a captura em dia: suspeita", doisSegundos.Suspeita, true);

        // trava de foco: o monitor transmitido mostra o jogo?
        Check("jogo com o foco: mostra o jogo", StreamSender.ShowsGame(false, true, false, false), true);
        Check("campo 2026-11-12: foco no Streemu do OUTRO monitor, jogo cobrindo a TV: mostra o jogo", StreamSender.ShowsGame(false, false, true, true), true);
        Check("foco em outra janela no MESMO monitor do jogo (Alt+Tab): mostra o jogo", StreamSender.ShowsGame(false, false, false, true), false);
        Check("foco em outro monitor, mas o jogo em janela (não cobre o monitor): mostra o jogo", StreamSender.ShowsGame(false, false, true, false), false);
        Check("jogo minimizado (tela cheia exclusiva perdendo o foco): mostra o jogo", StreamSender.ShowsGame(true, false, true, true), false);

        // testa o AMF só com placa AMD
        Check("PC com Parsec + RTX 5070: testa o AMF", StreamSender.HasAmdGpu(new[] { "Parsec Virtual Display Adapter (driver 0.45)", "NVIDIA GeForce RTX 5070 (driver 621.14)" }), false);
        Check("PC com RX 6750 XT: testa o AMF", StreamSender.HasAmdGpu(new[] { "AMD Radeon RX 6750 XT (driver 32.0)" }), true);
        Check("sem lista de placas: testa o AMF", StreamSender.HasAmdGpu(Array.Empty<string>()), true);
        Check("WMI estourou o tempo (placa desconhecida, #536): testa o AMF", StreamSender.HasAmdGpu(new[] { "desconhecida: Tempo limite esgotado" }), true);

        // a lista de pipelines do automático (2026-12-05: o MF na GPU trocava vermelho e azul no Intel; o QSV na GPU nunca abria)
        static string Lista(IEnumerable<StreamSender.Pipeline> l) => string.Join(" ", l.Select(p => $"{p.Encoder}|{p.Path}"));
        const string ordemMain = "h264_nvenc|Gpu h264_mf|Gpu h264_qsv|Gpu h264_nvenc|Cpu h264_qsv|Cpu libx264|Cpu";
        const string ordemMainAmd = "h264_nvenc|Gpu h264_amf|AmfMap h264_amf|Gpu h264_mf|Gpu h264_qsv|Gpu h264_nvenc|Cpu h264_amf|Cpu h264_qsv|Cpu libx264|Cpu";
        Check("só Intel, sem redução: sem h264_mf na GPU, o QSV na GPU antes dos caminhos pela CPU",
            Lista(StreamSender.Candidatos(EncoderChoice.Auto, scale: false, temAmd: false, soIntel: true))
                == "h264_nvenc|Gpu h264_qsv|Gpu h264_nvenc|Cpu h264_qsv|Cpu libx264|Cpu", true);
        Check("só Intel, com redução: sem caminho na GPU",
            Lista(StreamSender.Candidatos(EncoderChoice.Auto, scale: true, temAmd: false, soIntel: true)) == "h264_nvenc|Cpu h264_qsv|Cpu libx264|Cpu", true);
        Check("Intel + NVIDIA (UHD 620 + MX150) ou NVIDIA só, sem redução: a ordem da main, com o MF na GPU (não medido)",
            Lista(StreamSender.Candidatos(EncoderChoice.Auto, scale: false, temAmd: false, soIntel: false)) == ordemMain, true);
        Check("AMD só, Intel + AMD ou placa desconhecida, sem redução: a ordem da main (MF na GPU depois do AMF mapeado)",
            Lista(StreamSender.Candidatos(EncoderChoice.Auto, scale: false, temAmd: true, soIntel: false)) == ordemMainAmd, true);
        Check("com AMD, com redução: AMF mapeado e AMF vpp primeiro, sem MF",
            Lista(StreamSender.Candidatos(EncoderChoice.Auto, scale: true, temAmd: true, soIntel: false))
                == "h264_amf|AmfMap h264_amf|AmfVpp h264_nvenc|Cpu h264_amf|Cpu h264_qsv|Cpu libx264|Cpu", true);
        // soIntel: true com temAmd: false de propósito: só o "auto &&" do Candidatos segura a escolha manual
        Check("escolha manual do Media Foundation num PC só Intel: segue com o MF na GPU e na CPU",
            Lista(StreamSender.Candidatos(EncoderChoice.Mf, scale: false, temAmd: false, soIntel: true)) == "h264_mf|Gpu h264_mf|Cpu", true);
        Check("escolha manual do Quick Sync num PC só Intel: QSV na GPU e na CPU",
            Lista(StreamSender.Candidatos(EncoderChoice.Qsv, scale: false, temAmd: false, soIntel: true)) == "h264_qsv|Gpu h264_qsv|Cpu", true);
        Check("PC só com UHD Graphics: só Intel", StreamSender.SoIntel(new[] { "Intel(R) UHD Graphics (driver 31.0)" }), true);
        Check("UHD 620 + MX150: só Intel", StreamSender.SoIntel(new[] { "Intel(R) UHD Graphics 620 (driver 26.20)", "NVIDIA GeForce MX150 (driver 391.1)" }), false);
        Check("UHD + Radeon: só Intel", StreamSender.SoIntel(new[] { "Intel(R) UHD Graphics (driver 31.0)", "AMD Radeon RX 6600 (driver 32.0)" }), false);
        Check("PC só com RTX: só Intel", StreamSender.SoIntel(new[] { "NVIDIA GeForce RTX 5070 (driver 621.14)" }), false);
        Check("lista vazia: só Intel", StreamSender.SoIntel(Array.Empty<string>()), false);
        Check("WMI estourou o tempo (placa desconhecida): só Intel", StreamSender.SoIntel(new[] { "desconhecida: Tempo limite esgotado" }), false);
        Check("Intel + Microsoft Basic Display Adapter: só Intel", StreamSender.SoIntel(new[] { "Intel(R) UHD Graphics (driver 31.0)", "Microsoft Basic Display Adapter (driver 10.0)" }), false);
        Check("QSV na GPU: hwmap + vpp_qsv para NV12",
            StreamSender.VideoFilter(new StreamSender.Pipeline("h264_qsv", StreamSender.Path.Gpu), (1920, 1080), (1920, 1080)) == "hwmap=derive_device=qsv,format=qsv,vpp_qsv=format=nv12:out_range=limited:out_color_matrix=bt709", true);
        Check("NVENC na GPU: sem filtro", StreamSender.VideoFilter(new StreamSender.Pipeline("h264_nvenc", StreamSender.Path.Gpu), (1920, 1080), (1920, 1080)) == null, true);

        // que captura abre (sem STREEMU_CAPTURE)
        Check("monitor escolhido na aba Telas abre pelo ddagrab", Capture.WantsDda(null, isWindow: false, fullScreenNow: false), true);
        Check("jogo em tela cheia abre pelo ddagrab", Capture.WantsDda(null, isWindow: true, fullScreenNow: true), true);
        Check("app em janela comum abre pelo ddagrab", Capture.WantsDda(null, isWindow: true, fullScreenNow: false), false);
        Check("monitor com STREEMU_CAPTURE=wgc abre pelo ddagrab", Capture.WantsDda("WGC", isWindow: false, fullScreenNow: false), false);
        Check("app em janela com STREEMU_CAPTURE=dda abre pelo ddagrab", Capture.WantsDda("dda", isWindow: true, fullScreenNow: false), true);

        // a captura de uma janela deve ser pelo monitor?
        Check("app em janela, sem troca do vigia: captura pelo monitor", StreamSender.WantMonitor(null, fullScreenNow: false, coversMonitor: false), false);
        Check("jogo em tela cheia (PR #62): captura pelo monitor", StreamSender.WantMonitor(null, fullScreenNow: true, coversMonitor: true), true);
        Check("o vigia trocou para o monitor e o jogo segue em tela cheia: captura pelo monitor", StreamSender.WantMonitor(true, fullScreenNow: true, coversMonitor: true), true);
        Check("o vigia trocou para o monitor e o jogo segue sem bordas com 1 pixel a menos: captura pelo monitor", StreamSender.WantMonitor(true, fullScreenNow: false, coversMonitor: true), true);
        Check("o vigia trocou para o monitor e o jogo SAIU da tela cheia: captura pelo monitor", StreamSender.WantMonitor(true, fullScreenNow: false, coversMonitor: false), false);

        // reabrir direto, sem sonda (PC do grupo, Hookshot, 10/11: a captura da janela travou 3 vezes e reabrir sempre resolveu)
        // LIV-161 (2026-11-25): pausas do gfxcapture de 1–3 s voltam sozinhas; só 4 s ou mais parada reabre direto
        Check("captura já travou nesta live, caída há 4 s: reabre direto", StreamSender.CanFastReopen(true, 4, 60, 1e9), true);
        Check("captura já travou, caída há 2 s (volta sozinha): não reabre", StreamSender.CanFastReopen(true, 2, 60, 1e9), false);
        Check("captura já travou, caída há 3 s (volta sozinha): não reabre", StreamSender.CanFastReopen(true, 3, 60, 1e9), false);
        Check("captura nunca travou nesta live, caída há 4 s: reabre direto", StreamSender.CanFastReopen(false, 4, 60, 1e9), false);
        Check("captura já travou, caída há só 1 s: reabre direto", StreamSender.CanFastReopen(true, 1, 60, 1e9), false);
        Check("captura já travou, mas reabriu direto há 10 s (load longo?): reabre direto de novo", StreamSender.CanFastReopen(true, 4, 60, 10), false);
        Check("captura já travou e acabou de abrir (2 s): reabre direto", StreamSender.CanFastReopen(true, 4, 2, 1e9), false);
        // limite por janela (ReaberturaInutil): barra só a reabertura rápida; a sonda segue (o Watchdog só a bloqueia com Desistiu)
        var janela = new ReaberturaInutil();
        for (int i = 0; i < ReaberturaInutil.ReaberturasNaJanela; i++) janela.Reabriu(i * 37, 5, 60);
        double agoraJanela = (ReaberturaInutil.ReaberturasNaJanela - 1) * 37 + 30;
        Check("4 reaberturas em 10 min: janela cheia", janela.NoLimite(agoraJanela), true);
        Check("janela cheia: a reabertura rápida espera", StreamSender.CanFastReopen(true, 4, 60, 1e9, janela.NoLimite(agoraJanela)), false);
        Check("janela cheia não é desistência: a sonda continua liberada", janela.Desistiu, false);
        Check("janela vazia de novo (11 min depois): a reabertura rápida volta", StreamSender.CanFastReopen(true, 4, 60, 1e9, janela.NoLimite(agoraJanela + 700)), true);

        // memória do método por jogo
        var hoje = new DateTime(2026, 11, 10, 21, 0, 0);
        Check("Hookshot: o vigia trocou para a janela hoje, abre pela janela", StreamSender.RememberedWindowSince("janela|2026-11-10", hoje) != null, true);
        Check("trocou para a janela há 13 dias, abre pela janela", StreamSender.RememberedWindowSince("janela|2026-10-28", hoje) != null, true);
        Check("trocou para a janela há 20 dias (memória vencida), abre pela janela", StreamSender.RememberedWindowSince("janela|2026-10-21", hoje) != null, false);
        Check("o vigia depois trocou de volta para o monitor, abre pela janela", StreamSender.RememberedWindowSince("monitor", hoje) != null, false);
        Check("sem memória, abre pela janela", StreamSender.RememberedWindowSince(null, hoje) != null, false);
        Check("valor estragado, abre pela janela", StreamSender.RememberedWindowSince("janela|ontem", hoje) != null, false);

        // leitura atrasada: contador vivo e calado, ffmpeg principal calado e pacotes saindo não vale 0 quadros (5 ou mais envios e lives assistidas num PC de 12 threads)
        Check("leitura atrasada (ffmpeg calado há 2 s, pacote de 100 ms): sem medida, não 0", StreamSender.LeituraAtrasada(true, 2, 100, 0).SemMedida, true);
        Check("pacote de 500 ms ainda é pacote em dia", StreamSender.LeituraAtrasada(true, 2, 500, 0).SemMedida, true);
        Check("pacote parado há 3 s (nada sai): vale 0", StreamSender.LeituraAtrasada(true, 2, 3000, 0).SemMedida, false);
        Check("sem pacote nenhum: vale 0", StreamSender.LeituraAtrasada(true, 2, null, 0).SemMedida, false);
        Check("ffmpeg principal falando com o contador calado (trava real, o ddagrab repete quadros): vale 0", StreamSender.LeituraAtrasada(true, 0.8, 100, 0).SemMedida, false);
        Check("contador fechado ou inexistente: a regra não se aplica", StreamSender.LeituraAtrasada(false, 2, 100, 0).SemMedida, false);
        int atrasados = 0, semMedida = 0;
        var porSegundo = new List<bool>();
        for (int i = 0; i < 12; i++) { var r = StreamSender.LeituraAtrasada(true, 2 + i, 100, atrasados); atrasados = r.Seguidos; porSegundo.Add(r.SemMedida); if (r.SemMedida) semMedida++; }
        Check($"leitura atrasada vale sem medida por no máximo 10 s seguidos (foram {semMedida}); o 11º e o 12º voltam a valer 0", semMedida == 10 && !porSegundo[10] && !porSegundo[11], true);
        Check("o ffmpeg voltando a falar zera a conta", StreamSender.LeituraAtrasada(true, 0.5, 100, atrasados).Seguidos == 0, true);

        Check("encoder: linha calada há 3 s com pacote de 50 ms: linha presa, não tranco", StreamSender.LinhaPresa(3, 50), true);
        Check("encoder: linha em dia dizendo 0 quadros: é tranco, não linha presa", StreamSender.LinhaPresa(0.9, 50), false);
        Check("encoder: linha calada e pacote parado há 2 s: é tranco, não linha presa", StreamSender.LinhaPresa(3, 2000), false);

        // sonda impossível (linhas que chegaram juntas): não é prova de trava nem motivo para trocar
        Check("monitor de 60 Hz, sonda de 150/s: impossível", StreamSender.SondaImpossivel(150, 60, 60), true);
        Check("monitor de 60 Hz, sonda de 68/s: possível", StreamSender.SondaImpossivel(68, 60, 60), false);
        Check("monitor de 60 Hz, sonda de 75/s: impossível", StreamSender.SondaImpossivel(75, 60, 60), true);
        Check("monitor de 144 Hz, sonda de 150/s: possível", StreamSender.SondaImpossivel(150, 144, 60), false);
        Check("monitor de 144 Hz, sonda de 170/s: impossível", StreamSender.SondaImpossivel(170, 144, 60), true);
        Check("captura pedida a 120 num monitor de 60 Hz, sonda de 130/s: possível", StreamSender.SondaImpossivel(130, 60, 120), false);
        Check("monitor de taxa desconhecida: não julga", StreamSender.SondaImpossivel(300, null, 60), false);
        Check("primeira sonda impossível: descarta", StreamSender.DescartaSonda(true, null), true);
        Check("segunda impossível seguida: vale a regra de sempre", StreamSender.DescartaSonda(true, 10), false);
        Check("outra impossível 2 h depois (outro atraso): descarta de novo", StreamSender.DescartaSonda(true, 7200), true);
        Check("sonda possível depois de uma impossível: não descarta", StreamSender.DescartaSonda(false, 10), false);

        // reconferência depois de um silêncio, antes de reabrir por "captura travada"
        bool Voltou(params int[] segundos) => StreamSender.VoltouDepoisDoSilencio(60, segundos, out _);
        Check("rajada de um segundo só: voltou", Voltou(300), false);
        Check("um 0 e uma rajada: voltou", Voltou(0, 300), false);
        Check("volta real a 60 depois do silêncio: voltou", Voltou(0, 0, 60, 60, 60), true);
        Check("duas medidas boas: voltou", Voltou(60, 58), true);
        Check("trava real (0, 0, 1, 2, 1): voltou", Voltou(0, 0, 1, 2, 1), false);
        Check("nenhuma medida do contador na espera: voltou", Voltou(), false);

        // só as medidas ~1 s depois da anterior dizem o ritmo: a rajada (linhas coladas) e a primeira linha depois do buraco ficam de fora
        var inicioDaRajada = new DateTime(2026, 12, 26, 15, 43, 20);
        bool VoltouNoRitmo(params (double S, int Q)[] linhas) => StreamSender.VoltouDepoisDoSilencio(60,
            StreamSender.MedidasNoRitmo(linhas.Select(l => (inicioDaRajada.AddSeconds(l.S), l.Q)), inicioDaRajada).Select(x => x.Unique), out _);
        Check("só a rajada, como chega de verdade (20, 300, 85 coladas): voltou", VoltouNoRitmo((-1, 60), (4, 20), (4.01, 300), (4.02, 85)), false);
        Check("captura engasgada a ~15/s com 5 linhas coladas de 75: voltou", VoltouNoRitmo((-1, 15), (5, 3), (5.01, 75), (5.02, 75), (5.03, 75), (5.04, 75)), false);
        Check("engasgada a ~15/s, rajada e duas medidas normais: voltou", VoltouNoRitmo((-1, 15), (5, 3), (5.01, 75), (5.02, 75), (6, 15), (7, 15)), false);
        Check("captura boa, rajada e duas medidas normais de 60: voltou", VoltouNoRitmo((-1, 60), (5, 10), (5.01, 300), (5.02, 300), (6, 60), (7, 60)), true);

        Check("contador nunca reaberto: serve de prova", StreamSender.ContadorServeDeProva(null, inicioDaRajada), true);
        Check("contador reaberto 2 s antes da sonda (trava real, 60/s na sessão nova): serve de prova", StreamSender.ContadorServeDeProva(inicioDaRajada.AddSeconds(-2), inicioDaRajada), false);
        Check("contador reaberto durante a sonda: serve de prova", StreamSender.ContadorServeDeProva(inicioDaRajada.AddSeconds(2), inicioDaRajada), false);
        Check("contador reaberto há 5 min: serve de prova", StreamSender.ContadorServeDeProva(inicioDaRajada.AddMinutes(-5), inicioDaRajada), true);

        // mínimo de threads do pool na abertura do app
        Check("PC de 4 núcleos: o pool passa a 64", PoolDeThreads.Minimo(4) == 64, true);
        Check("PC de 12 núcleos: o pool passa a 64", PoolDeThreads.Minimo(12) == 64, true);
        Check("PC de 128 núcleos: nunca baixa (segue 128)", PoolDeThreads.Minimo(128) == 128, true);

        lines.Add(failures == 0 ? "RESULTADO: todas as regras do vigia certas" : $"RESULTADO: {failures} regra(s) erradas");
        foreach (var l in lines) Log.Info("VIGIA-CHECK: " + l);
        try { File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "vigia-check.txt"), lines, new System.Text.UTF8Encoding(true)); } catch { }
        return failures == 0 ? 0 : 1;
    }
}

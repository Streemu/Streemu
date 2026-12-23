using System.Collections.Concurrent;
using Streemu.Filme;

/// <summary>
/// A volta de quem assiste ao filme depois de uma queda de rede (spec 011; caso de campo de 2026-12-21: 20 s sem rede, fluxo ~10 s atrás do relógio numa volta e buraco de ~23 s noutra).
/// O mpegts é de mentira (pacotes de 188 bytes com PES, PTS e a marca de quadro-chave), a 25 quadros por s, e o tempo é simulado. A fila ANTIGA está copiada abaixo: tem que mostrar os dois
/// defeitos, senão o cenário não pegaria o bug.
/// </summary>
static class FilaVencida
{
    const double Quadro = 0.04;

    public static void Rodar(Action<string, Action> caso)
    {
        caso("volta-fila-antiga-mostra-o-defeito", () =>
        {
            var r = Queda(new Antiga(), quedaS: 20, gop: 2, ritmo: 2);
            Exige(r.Pos - r.Recebidos[0].Pts > 8, $"a fila antiga devia começar no vencido (Sessão {r.Pos:0.#}, começou em {r.Recebidos[0].Pts:0.#})");
            Exige(MaiorBuraco(r.Recebidos) > 5, $"a fila antiga devia ter um buraco (maior {MaiorBuraco(r.Recebidos):0.##} s)");
        });
        foreach (var (gop, ritmo) in new[] { (2.0, 2.0), (10.0, 2.0), (10.0, 1.1), (0.48, 4.0) })
            caso($"volta-sem-vencido-nem-buraco-gop-{gop}-ritmo-{ritmo}".Replace(',', '.'), () =>
            {
                var r = Queda(new Nova(), quedaS: 20, gop, ritmo);
                Volta(r, gop);
            });
        caso("volta-queda-longa-com-o-envio-segurado", () => Volta(Queda(new Nova(), quedaS: 120, gop: 10, ritmo: 2), 10));
        caso("comeco-da-epoca-inteiro", () =>
        {
            // conecta logo depois de a época abrir, com o envio lendo a 4x e quadro-chave curto: o último quadro-chave lido já passou da posição, e começar dele abriria outra época
            var r = Queda(new Nova(), quedaS: 1.5, gop: 1, ritmo: 4);
            Exige(r.UltimaChaveLida > r.Pos + 1, "o cenário devia ter um quadro-chave lido à frente da posição");
            Volta(r, 1);
        });
        caso("sem-quadro-chave-ainda", () =>
        {
            var t = new TrechoDaEpoca();
            var (vazio, i0, _) = t.Desde(10);
            Exige(vazio.Count == 0 && double.IsNaN(i0), "sem nada lido não há o que mandar");
            t.Guardar(Ts.Quadro(10.04, false), 10);
            var (antes, i1, _) = t.Desde(10);
            Exige(antes.Count == 1 && double.IsNaN(i1), "o que veio antes do primeiro quadro-chave vai junto, sem contar como início");
            t.Guardar(Ts.Quadro(10.08, true), 10);
            Exige(t.Desde(10).Inicio == 10.08, "o primeiro quadro-chave é o início");
        });
        caso("corta-no-meio-do-que-foi-lido", () =>
        {
            // uma leitura só com PAT, PMT e três quadros-chave
            var t = new TrechoDaEpoca();
            var lido = Ts.Junta(Ts.Tabela(0), Ts.Tabela(0x1000), Ts.Quadro(0, true), Ts.Quadro(1, false), Ts.Quadro(2, true), Ts.Quadro(3, false), Ts.Quadro(4, true));
            var p = t.Guardar(lido, 0);
            Exige(p.Count == 4 && p.Count(x => x.Chave) == 3 && p.Sum(x => x.Dados.Length) == lido.Length, $"cortes errados ({p.Count} pedaços)");
            Exige(p.SelectMany(x => x.Dados).SequenceEqual(lido), "os bytes mudaram");
            Exige(t.PtsMax == 4 && t.PtsChave == 4, "carimbos errados");
            var (l, inicio, _) = t.Desde(3.2);
            Exige(inicio == 2 && Ts.Pid(l[0].Dados) == 0 && Ts.Pid(l[1].Dados) == 0x1000 && l[2].Chave, "devia começar por PAT, PMT e o quadro-chave de 2 s");
            Exige(t.Desde(3.2).Pedacos.Count == l.Count, "o segundo espectador recebe o mesmo");
            t.Zerar();
            Exige(t.Bytes == 0 && double.IsNaN(t.PtsMax) && double.IsNaN(t.PtsChave) && t.Desde(3.2).Pedacos.Count == 0, "época nova não herda nada");
        });
        caso("trecho-cheio-perde-o-antigo-nunca-o-meio", () =>
        {
            int quadro = Ts.Quadro(0, true).Length;
            var t = new TrechoDaEpoca(quadro * 100); // 4 s
            for (int k = 0; k < 1000; k++) t.Guardar(Ts.Quadro(k * Quadro, k % 25 == 0), 0);
            Exige(t.Bytes <= quadro * 100, $"passou do teto ({t.Bytes})");
            var r = Ts.Ler(t.Desde(0).Pedacos.Select(p => p.Dados));
            Exige(r[0].Chave && MaiorBuraco(r) < Quadro * 1.5 && r[^1].Pts > 39.9, "devia sobrar o fim inteiro, começando num quadro-chave");
            // um GOP maior que o teto: nada a guardar até o próximo quadro-chave
            var g = new TrechoDaEpoca(quadro * 10);
            for (int k = 0; k < 30; k++) g.Guardar(Ts.Quadro(k * Quadro, k == 0), 0);
            Exige(g.Desde(0).Pedacos.Count == 0 && g.Bytes == 0, "GOP maior que o teto não pode ser guardado pela metade");
            g.Guardar(Ts.Quadro(30 * Quadro, true), 0);
            Exige(g.Desde(0).Pedacos.Count == 1, "volta a guardar no quadro-chave seguinte");
        });
        caso("fila-cheia-recomeca-no-quadro-chave", () =>
        {
            int quadro = Ts.Quadro(0, true).Length;
            var f = new FilaDoEspectador([], quadro * 10);
            int estouros = 0;
            for (int k = 0; k <= 30; k++) if (!f.Por(new(Ts.Quadro(k * Quadro, k % 15 == 0), k % 15 == 0))) estouros++;
            Exige(estouros == 2 && Ts.Ler([f.Proximo()!])[0] == (30 * Quadro, true), $"devia sobrar só do último quadro-chave ({estouros} estouros)");
            f.Fechar();
            Exige(f.Proximo() == null, "fechada, a fila acaba");
        });
        caso("trecho-guardado-sai-no-ritmo", () =>
        {
            var f = new FilaDoEspectador([new(new byte[20_000_000], true)], bytesUrgentes: 4_000_000);
            foreach (double fluxo in new[] { 3.15, 6.2, 10, 20, 40 })
                foreach (int n in new[] { 1, 3 })
                    Exige(FilaDoEspectador.RitmoDoTrecho(30, fluxo, n) >= fluxo * RegraDeEpoca.Ritmo(30, fluxo, n, double.NaN), $"a {fluxo} Mbps e {n} espectadores o trecho sai mais devagar do que a fonte lê");
            double mbps = FilaDoEspectador.RitmoDoTrecho(30, 6, 1);
            Exige(mbps == 15 && FilaDoEspectador.RitmoDoTrecho(30, 40, 3) == 60, "ritmo errado");
            Exige(Math.Abs(FilaDoEspectador.RitmoUrgente(25, 7.1, 2) - 14.15) < 1e-9, "urgente: 85% do upload menos o fluxo do outro");
            foreach (var (up, fl, n) in new[] { (30.0, 7.1, 1), (30.0, 7.1, 0), (60.0, 6.0, 3) })
                Exige(Math.Abs(FilaDoEspectador.RitmoUrgente(up, fl, n) - 15) < 1e-9, "urgente: teto de 15 Mbps");
            Exige(FilaDoEspectador.RitmoUrgente(10, 6, 3) == FilaDoEspectador.RitmoDoTrecho(10, 6, 3) && FilaDoEspectador.RitmoUrgente(30, 40, 1) == 60, "urgente nunca é mais lento que o trecho");
            Exige(f.BytesUrgentes == 4_000_000, "bytes urgentes");
            FilaDoEspectador Nova(int urgentes) => new([new(new byte[20_000_000], true)], bytesUrgentes: urgentes);
            Exige(Nova(4_000_000).Mandou(1_000_000, 0, 16, 8) == 500, "sem rajada: espera desde o primeiro pedaço");
            var g = Nova(1_000_000);
            Exige(g.NaUrgencia && g.Mandou(2_000_000, 0, 16, 8) == 1000 && !g.NaUrgencia, "o pedaço que cruza a fronteira conta nos dois ritmos"); // 0,5 s + 1 s
            Exige(g.Mandou(0, 1, 16, 8) == 500, "o teto de 1 s não apaga a dívida");
            var h = Nova(4_000_000);
            Exige(h.Mandou(500_000, 0, 16, 8) == 250 && h.Mandou(500_000, 0.25, 8, 8) == 500, "o ritmo muda no meio: a conta é a acumulada");
            // 1 MB a 16 Mbps = 0,5 s: aos 0,2 s espera o resto; aos 0,6 s só recupera 0,25 s do atraso
            Exige(Nova(4_000_000).Mandou(1_000_000, 0.2, 16, 8) == 300 && Nova(4_000_000).Mandou(1_000_000, 0.6, 16, 8) == 250, "atraso recuperado em no máximo 0,25 s");
            var i = Nova(4_000_000);
            Exige(i.Mandou(100_000, 0.2, 16, 8) == 0, "sem espera quando está atrasado");
            foreach (double ruim in new[] { 0, -1, double.NaN })
                Exige(Nova(4_000_000).Mandou(1_000_000, 0, ruim, 8) == 0 && Nova(4_000_000).Mandou(1_000_000, 0, 16, ruim) == 0, "ritmo inválido não espera");
        });
        caso("urgente-divide-o-upload-entre-quem-voltou-junto", () =>
        {
            Exige(Math.Abs(FilaDoEspectador.RitmoUrgente(30, 7.1, 2, 2) - 12.75) < 1e-9, "dois voltando juntos: 12,75 Mbps cada");
            Exige(FilaDoEspectador.RitmoUrgente(30, 7.1, 2, 0) == FilaDoEspectador.RitmoUrgente(30, 7.1, 2) && FilaDoEspectador.RitmoUrgente(30, 7.1, 2, 5) == FilaDoEspectador.RitmoUrgente(30, 7.1, 2, 2), "u fica entre 1 e n");
            foreach (double up in new[] { 10.0, 20, 30, 50, 100 })
                foreach (double fluxo in new[] { 3.15, 6, 7.1, 10, 20 })
                    for (int n = 1; n <= 4; n++)
                    {
                        double piso = FilaDoEspectador.RitmoDoTrecho(up, fluxo, n);
                        Exige(FilaDoEspectador.RitmoUrgente(up, fluxo, n) == Math.Max(piso, Math.Min(15, 0.85 * up - (n - 1) * fluxo)), "com um só na urgência, a conta de um só");
                        for (int u = 1; u <= n; u++)
                        {
                            double r = FilaDoEspectador.RitmoUrgente(up, fluxo, n, u);
                            Exige(r >= piso && (r == piso || u * r + (n - u) * fluxo <= 0.85 * up + 1e-9), $"upload {up}, fluxo {fluxo}, {u} de {n}: {r:0.##} Mbps cada passa de 85% do upload");
                        }
                    }
        });
        caso("depois-da-trava-nao-sai-rajada", () =>
        {
            // o SRT fica 2 s sem aceitar nada no meio do envio: recuperar o atraso inteiro seria 2 s de ritmo de uma vez
            const int bloco = 188 * 512;
            const double mbps = 15;
            var f = new FilaDoEspectador([new(new byte[20_000_000], true)], bytesUrgentes: 20_000_000);
            var saidas = new Queue<double>();
            double t = 0, maisEm1s = 0;
            bool travou = false;
            for (int k = 0; k < 200; k++)
            {
                if (!travou && t >= 2) { t += 2; travou = true; }
                saidas.Enqueue(t);
                while (saidas.Peek() <= t - 1) saidas.Dequeue();
                maisEm1s = Math.Max(maisEm1s, saidas.Count * bloco * 8 / 1e6);
                t += f.Mandou(bloco, t, mbps, mbps) / 1000.0;
            }
            double teto = 1.25 * mbps + bloco * 8 / 1e6;
            Exige(travou && maisEm1s <= teto, $"{maisEm1s:0.#} Mbit em 1 s depois da trava (teto {teto:0.#})");
        });
        caso("parte-urgente-vai-ate-o-quadro-chave-a-frente", () =>
        {
            // (GOP, posição, quadro-chave em que o trecho começa, quadro-chave em que a urgência acaba)
            foreach (var (gop, pos, comeco, fim) in new[]
            {
                (10.0, 610.6, 610.0, 630.0), // logo depois de um quadro-chave
                (10.0, 619.9, 610.0, 640.0), // logo antes
                (10.0, 604.9, 600.0, 620.0), (10.0, 605.0, 600.0, 620.0), (10.0, 605.1, 600.0, 630.0),
                (2.0, 602.6, 602.0, 618.0), (2.0, 603.9, 602.0, 620.0), (2.0, 605.0, 604.0, 620.0),
            })
            {
                var (l, inicio, urgentes) = Guardado(gop, pos, ate: 650).Desde(pos);
                int quadro = Ts.Quadro(0, true).Length;
                int esperado = 2 * 188 + ((int)Math.Round((fim - comeco) / Quadro) + 1) * quadro;
                Exige(inicio == comeco && urgentes == esperado && urgentes < l.Sum(p => p.Dados.Length), $"GOP {gop}, posição {pos}: começou em {inicio}, {urgentes} urgentes (esperado {esperado})");
                // sem quadro-chave tão à frente, tudo é urgente
                var (curto, _, todos) = Guardado(gop, pos, ate: pos + 10).Desde(pos);
                Exige(todos == curto.Sum(p => p.Dados.Length), $"GOP {gop}, posição {pos}: sem quadro-chave à frente, o trecho inteiro é urgente");
            }
        });
        caso("volta-o-quadro-chave-seguinte-chega-antes-de-precisar", QuadroChaveSeguinte);
        caso("o-que-junta-enquanto-o-trecho-sai-tambem-vai-no-ritmo", () =>
        {
            // 22 MB guardados a 15 Mbps e a fonte a 6 Mbps: tempo simulado. Contar só os bytes do trecho soltava o resto de uma vez
            const int bloco = 50_000;
            double mbps = FilaDoEspectador.RitmoDoTrecho(30, 6, 1), t = 0, maisEm1s = 0;
            var f = new FilaDoEspectador(Enumerable.Range(0, 440).Select(_ => new PedacoTs(new byte[bloco], false)));
            long mandados = 0, lidos = 0; int naFila = 440;
            var saidas = new Queue<double>();
            while (naFila > 0)
            {
                for (; lidos + bloco <= t * 6e6 / 8; lidos += bloco) { f.Por(new(new byte[bloco], false)); naFila++; }
                f.Proximo(); naFila--; mandados += bloco;
                saidas.Enqueue(t);
                while (saidas.Peek() < t - 1) saidas.Dequeue();
                maisEm1s = Math.Max(maisEm1s, saidas.Count * bloco * 8 / 1e6);
                t += f.Mandou(bloco, t, mbps, mbps) / 1000.0;
            }
            Exige(lidos > 5_000_000, "o cenário devia juntar filme enquanto o trecho sai");
            Exige(maisEm1s < mbps * 1.1, $"saíram {maisEm1s:0} Mbit em 1 s, com o ritmo em {mbps:0} Mbps");
            Exige(!f.EmDia, "ainda não pediu com a fila vazia");
            f.Fechar(); f.Proximo();
            Exige(f.EmDia && f.Mandou(bloco, 0, mbps, mbps) == 0, "em dia, o ritmo é o da fonte");
        });
    }

    /// <summary>Um trecho com quadro-chave a cada <paramref name="gop"/> s, de 600 s até <paramref name="ate"/>, um pedaço por quadro.</summary>
    static TrechoDaEpoca Guardado(double gop, double pos, double ate)
    {
        var t = new TrechoDaEpoca();
        t.Guardar(Ts.Junta(Ts.Tabela(0), Ts.Tabela(0x1000)), pos);
        int porGop = (int)Math.Round(gop / Quadro), total = (int)Math.Round((ate - 600) / Quadro);
        for (int k = 0; k <= total; k++) t.Guardar(Ts.Quadro(600 + k * Quadro, k % porGop == 0), pos);
        return t;
    }

    /// <summary>
    /// Volta de quem caiu, com o tempo simulado: fluxo de 7,1 Mbps, GOP de 10 s, 2 espectadores e 30 Mbps de upload, o envio 30 s à frente e lendo a 1 s/s. Para cada fase do quadro-chave, quanto a
    /// imagem fica parada se o mpv precisa, 9,5 s depois de conectar, do quadro-chave seguinte à posição (que continua andando). A regra de até 2026-12-23 (2,5 MB sem freio e o resto a 1,5x) é
    /// calculada aqui com a mesma fila: tem que passar de 8 s em alguma fase, senão o cenário não pegaria o defeito.
    /// </summary>
    static void QuadroChaveSeguinte()
    {
        const double upload = 30, fluxo = 7.1, trocaS = 9.5;
        const int decimos = 10 * 10; // um pedaço por 0,1 s de filme, GOP de 10 s
        // ~88,7 KB por pedaço (7,1 Mbps): o 1º pacote leva o PES, os outros são continuação
        var pedacos = Enumerable.Range(0, 600).Select(i =>
        {
            var b = new byte[188 * 472];
            Ts.Quadro(600 + i / 10.0, i % decimos == 0).CopyTo(b, 0);
            for (int p = 376; p < b.Length; p += 188) { b[p] = 0x47; b[p + 1] = 0x01; b[p + 3] = 0x10; }
            return b;
        }).ToArray();
        double mbit = pedacos[0].Length * 8 / 1e6;
        double urgente = FilaDoEspectador.RitmoUrgente(upload, fluxo, 2), resto = FilaDoEspectador.RitmoDoTrecho(upload, fluxo, 2), pior1s = 0;
        var novas = new List<(double Fase, double Espera)>();
        var antigas = new List<(double Fase, double Espera)>();
        var juntas = new List<(double Fase, double Espera)>(); // os dois voltando juntos: só informa
        double urgenteJuntos = FilaDoEspectador.RitmoUrgente(upload, fluxo, 2, 2);
        for (int fase = 5; fase <= 104; fase++)
        {
            double pos = 600 + fase / 10.0;
            foreach (var (antiga, lista, ritmoUrgente) in new[] { (false, novas, urgente), (false, juntas, urgenteJuntos), (true, antigas, 0.0) })
            {
                var t = new TrechoDaEpoca();
                int lidos = 0;
                for (; lidos < fase + 300; lidos++) t.Guardar(pedacos[lidos], pos);
                var (l, inicio, bytesUrgentes) = t.Desde(pos);
                Exige(inicio == 600, $"o trecho devia começar em 600 s ({inicio})");
                var f = new FilaDoEspectador(l, bytesUrgentes: bytesUrgentes);
                int naFila = l.Count;
                long mandados = 0;
                double agora = 0;
                var chaves = new SortedDictionary<double, double>(); // PTS do quadro-chave -> quando saiu
                var saidas = new Queue<(double T, double Mbit)>();
                while (agora < 30)
                {
                    for (; lidos < pedacos.Length && (lidos - fase - 300) / 10.0 <= agora; lidos++)
                        foreach (var p in t.Guardar(pedacos[lidos], pos + agora)) { f.Por(p); naFila++; }
                    if (naFila == 0) break;
                    var b = f.Proximo()!; naFila--; mandados += b.Length;
                    if (b.Length > 188 && TrechoDaEpoca.Pts(b, 0) is double pts && (b[5] & 0x40) != 0) chaves[pts] = agora;
                    if (lista == novas && mandados <= bytesUrgentes)
                    {
                        saidas.Enqueue((agora, b.Length * 8 / 1e6));
                        while (saidas.Peek().T <= agora - 1) saidas.Dequeue();
                        pior1s = Math.Max(pior1s, saidas.Sum(x => x.Mbit));
                    }
                    int ms = !antiga ? f.Mandou(b.Length, agora, ritmoUrgente, resto)
                        : mandados <= 2_500_000 ? 0 : (int)Math.Clamp(((mandados - 2_500_000) * 8 / (resto * 1e6) - agora) * 1000, 0, 1000);
                    agora += ms / 1000.0;
                }
                // o primeiro instante, a partir da troca, em que o quadro-chave seguinte à posição daquele instante já saiu
                double pronto = trocaS;
                while (true)
                {
                    var seguinte = chaves.FirstOrDefault(c => c.Key > pos + pronto + 1e-6);
                    Exige(seguinte.Key > 0, $"fase {fase / 10.0}: o quadro-chave seguinte não saiu");
                    if (seguinte.Value <= pronto) break;
                    pronto = seguinte.Value;
                }
                lista.Add((fase / 10.0, pronto - trocaS));
            }
        }
        var (piorNova, piorAntiga) = (novas.MaxBy(x => x.Espera), antigas.MaxBy(x => x.Espera));
        Console.WriteLine($"  urgente {urgente:0.##} Mbps, depois {resto:0.##} Mbps; espera na troca aos {trocaS} s: pior nova {piorNova.Espera:0.##} s (fase {piorNova.Fase}); "
            + $"pior antiga {piorAntiga.Espera:0.##} s (fase {piorAntiga.Fase}), {antigas.Count(x => x.Espera > 3.5)} de {antigas.Count} fases acima de 3,5 s; pior janela de 1 s urgente {pior1s:0.##} Mbit");
        Console.WriteLine($"  os dois voltando juntos ({urgenteJuntos:0.##} Mbps cada): pior espera {juntas.Max(x => x.Espera):0.##} s, {juntas.Count(x => x.Espera > 3.5)} de {juntas.Count} fases acima de 3,5 s");
        Exige(novas.All(x => x.Espera <= 3.5), $"fase {piorNova.Fase}: parada por {piorNova.Espera:0.##} s");
        Exige(piorAntiga.Espera > 8, $"a regra antiga devia passar de 8 s (pior {piorAntiga.Espera:0.##} s)");
        Exige(pior1s > 0 && pior1s <= 15.5 + mbit, $"{pior1s:0.##} Mbit em 1 s na parte urgente");
    }

    static void Volta(Resultado r, double gop)
    {
        var (pts, chave) = r.Recebidos[0];
        Exige(chave, "o primeiro quadro recebido não é quadro-chave");
        Exige(pts <= r.Pos, $"começou em {pts:0.##} s, à frente da Sessão ({r.Pos:0.##} s): abriria outra época");
        Exige(r.Pos - pts <= gop + TrechoDaEpoca.FolgaS + Quadro, $"começou {r.Pos - pts:0.#} s atrás da Sessão com quadro-chave a cada {gop} s");
        Exige(MaiorBuraco(r.Recebidos) < Quadro * 1.5, $"buraco de {MaiorBuraco(r.Recebidos):0.##} s");
        Exige(r.Recebidos[^1].Pts >= r.Lido - 1e-3, "não chegou até o fim do que foi lido");
    }

    record Resultado(double Pos, double Lido, double UltimaChaveLida, List<(double Pts, bool Chave)> Recebidos);

    /// <summary>A época abre com o espectador fora da rede: o envio lê a <paramref name="ritmo"/>x até 30 s à frente. Ele conecta depois de <paramref name="quedaS"/> e recebe por mais 3 s.</summary>
    static Resultado Queda(IEnvio e, double quedaS, double gop, double ritmo)
    {
        const double inicio = 600;
        int porGop = (int)Math.Round(gop / Quadro), n = 0, chave = 0;
        e.Ouvir();
        double pos = inicio;
        void Anda(double ate)
        {
            for (; pos < ate; pos += Quadro)
                while (n * Quadro <= Math.Min((pos - inicio) * ritmo + 1, pos - inicio + 30)) { if (n % porGop == 0) chave = n; e.Ler(Ts.Quadro(inicio + n * Quadro, n % porGop == 0), pos); n++; }
        }
        Anda(inicio + quedaS);
        double naVolta = pos, chaveNaVolta = inicio + chave * Quadro;
        e.Conectar(pos);
        Anda(pos + 3);
        return new(naVolta, inicio + (n - 1) * Quadro, chaveNaVolta, Ts.Ler(e.Recebido()));
    }

    interface IEnvio { void Ouvir(); void Ler(byte[] lido, double pos); void Conectar(double pos); IEnumerable<byte[]> Recebido(); }

    /// <summary>Como era até 2026-12-21: a fila de 400 pedaços ligada quando o OUVINTE abria, e o que não cabia era jogado fora calado.</summary>
    sealed class Antiga : IEnvio
    {
        readonly BlockingCollection<byte[]> _fila = new(400);
        readonly List<byte[]> _saiu = new();
        bool _conectado;
        void Escoar() { while (_fila.TryTake(out var b)) _saiu.Add(b); }
        public void Ouvir() { }
        public void Ler(byte[] lido, double pos) { _fila.TryAdd(lido); if (_conectado) Escoar(); }
        public void Conectar(double pos) { _conectado = true; Escoar(); }
        public IEnumerable<byte[]> Recebido() => _saiu;
    }

    sealed class Nova : IEnvio
    {
        readonly TrechoDaEpoca _t = new();
        readonly List<byte[]> _saiu = new();
        FilaDoEspectador? _f;
        int _naFila;
        public void Ouvir() { }
        public void Ler(byte[] lido, double pos)
        {
            foreach (var p in _t.Guardar(lido, pos)) if (_f != null) { Exige(_f.Por(p), "a fila encheu"); _naFila++; Escoar(); }
        }
        void Escoar() { for (; _naFila > 0; _naFila--) _saiu.Add(_f!.Proximo()!); }
        public void Conectar(double pos) { var (l, _, urgentes) = _t.Desde(pos); _f = new(l, bytesUrgentes: urgentes); _naFila = l.Count; Escoar(); }
        public IEnumerable<byte[]> Recebido() => _saiu;
    }

    static double MaiorBuraco(List<(double Pts, bool Chave)> l) => l.Zip(l.Skip(1), (a, b) => b.Pts - a.Pts).DefaultIfEmpty(0).Max();
    static void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }

    static class Ts
    {
        public static byte[] Quadro(double pts, bool chave)
        {
            var b = new byte[188 * 2]; // o quadro e uma continuação
            b[0] = b[188] = 0x47; b[1] = 0x41; b[189] = 0x01; b[191] = 0x10;
            b[3] = 0x30; b[4] = 1; b[5] = (byte)(chave ? 0x40 : 0);
            long t = (long)Math.Round(pts * 90000);
            int p = 6;
            b[p + 2] = 1; b[p + 3] = 0xE0; b[p + 6] = 0x80; b[p + 7] = 0x80; b[p + 8] = 5;
            b[p + 9] = (byte)(0x21 | (int)(t >> 29) & 0x0E); b[p + 10] = (byte)(t >> 22); b[p + 11] = (byte)(t >> 14 | 1); b[p + 12] = (byte)(t >> 7); b[p + 13] = (byte)(t << 1 | 1);
            return b;
        }
        public static byte[] Tabela(int pid) { var b = new byte[188]; b[0] = 0x47; b[1] = (byte)(0x40 | pid >> 8); b[2] = (byte)pid; b[3] = 0x10; return b; }
        public static byte[] Junta(params byte[][] l) => l.SelectMany(x => x).ToArray();
        public static int Pid(byte[] b) => (b[1] & 0x1F) << 8 | b[2];
        public static List<(double Pts, bool Chave)> Ler(IEnumerable<byte[]> l)
        {
            var r = new List<(double, bool)>();
            foreach (var b in l) for (int i = 0; i < b.Length; i += 188) if (TrechoDaEpoca.Pts(b, i) is double p) r.Add((p, (b[i + 5] & 0x40) != 0));
            return r;
        }
    }
}

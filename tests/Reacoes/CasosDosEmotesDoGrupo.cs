using System.Text.Json.Nodes;
using Streemu.Net;

// Os emotes do grupo (spec 061, E6): a lista do servidor, quem pode o quê, as frases, o envio, o que vale numa live e a leitura que junta os avisos da sala. Sem janela nem rede.
static class CasosDosEmotesDoGrupo
{
    static void Sim(bool ok, string que) { if (!ok) throw new Exception(que); }
    static void Igual<T>(T veio, T esperado, string que = "") { if (!Equals(veio, esperado)) throw new Exception($"{que}: veio '{veio}', esperava '{esperado}'"); }

    static string Id(int n) => n.ToString("x").PadLeft(32, '0');
    static string Item(string nome, int id, string extra = "") => $$"""{"nome":"{{nome}}","id":"{{Id(id)}}","estado":"ativo"{{extra}}}""";
    static string Lista(int versao, string topo, params string[] itens) => $$"""{"formato":1,"versao":{{versao}},"limite":50{{topo}},"emotes":[{{string.Join(',', itens)}}]}""";
    static ListaDoGrupo Ler(string json, string grupo = "g1") => ListaDoGrupo.Ler(json, grupo) ?? throw new Exception("a lista não foi lida: " + json);
    static ConjuntoDeEmotes Conjunto(params ListaDoGrupo[] listas) =>
        new(new CatalogoDeEmotes(1, [new Emote("mumu", Id(100))]), [.. listas.Select(l => new GrupoDeEmotes(l.Grupo, l.Grupo, l.Catalogo))]);
    static string Simples(int versao, params (string Nome, int Id)[] emotes) => Lista(versao, ",\"pode_adicionar\":true,\"dono\":false,\"todos\":true", [.. emotes.Select(e => Item(e.Nome, e.Id))]);

    static byte[] Png(int largura, int altura)
    {
        var s = new MemoryStream();
        s.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        void Bloco(string tipo, byte[] dados)
        {
            Span<byte> n = stackalloc byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(n, (uint)dados.Length);
            s.Write(n);
            s.Write(System.Text.Encoding.ASCII.GetBytes(tipo));
            s.Write(dados);
            s.Write(new byte[4]);
        }
        var ihdr = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(ihdr, (uint)largura);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4), (uint)altura);
        Bloco("IHDR", ihdr);
        Bloco("IDAT", new byte[16]);
        Bloco("IEND", []);
        return s.ToArray();
    }

    public static void Registrar(Action<string, Action> caso)
    {
        caso("grupo-lista", () =>
        {
            var l = Ler(Lista(0, ",\"pode_adicionar\":true,\"dono\":true,\"todos\":false,\"impedidos\":[\"c-aaaaaaaaaaaa\",7]",
                Item("festa", 1, ",\"meu\":false,\"conta\":\"c-bbbbbbbbbbbb\",\"quando\":1798500000000,\"novo\":true,\"quadros\":12,\"ms\":60"),
                Item("meu", 2, ",\"meu\":true"), "7", Item("x", 3)));
            Igual(l.Versao, 0, "grupo sem mudança ainda");
            Igual(string.Join(',', l.Emotes.Select(e => e.Nome)), "festa,meu", "item torto é pulado");
            Sim(l.Emotes[0] is { Meu: false, Conta: "c-bbbbbbbbbbbb", Quando: 1798500000000, Novo: true } && l.Emotes[0].Emote is { Quadros: 12, Grupo: "g1" }, "campos do dono");
            Sim(l.Dono && l.PodeAdicionar && !l.Todos && l.Impedidos.SequenceEqual(["c-aaaaaaaaaaaa"]) && l.Limite == 50, "topo");
            Igual(l.Novos, 1, "novidade");
            Sim(l.PodeMexer(l.Emotes[0]) && l.PodeMexer(l.Emotes[1]), "o dono mexe em todos");
            var membro = Ler(Lista(3, ",\"pode_adicionar\":false,\"dono\":false,\"todos\":false", Item("festa", 1, ",\"meu\":false,\"novo\":true"), Item("meu", 2, ",\"meu\":true")));
            Sim(!membro.PodeAdicionar && !membro.PodeMexer(membro.Emotes[0]) && membro.PodeMexer(membro.Emotes[1]), "membro só nos próprios");
            Igual(membro.Novos, 0, "o ponto é só do dono");
            Sim(ListaDoGrupo.Ler("{}", "g1") == null && ListaDoGrupo.Ler("x", "g1") == null && ListaDoGrupo.Ler(null, "g1") == null, "torto");
            var cheia = Ler(Lista(9, "", [.. Enumerable.Range(0, 50).Select(i => Item("e" + i.ToString("00"), i + 1))]));
            Sim(cheia.Cheio && cheia.Todos, "cheio; sem o campo todos, vale todos");
            var removidos = EmoteRemovido.LerLista($$"""{"formato":1,"emotes":[{"nome":"festa","id":"{{Id(1)}}","conta":"c-bbbbbbbbbbbb","quando":5},{"nome":"X","id":"1"},3]}""")!;
            Sim(removidos.Count == 1 && removidos[0] is { Nome: "festa", Conta: "c-bbbbbbbbbbbb", Quando: 5 }, "removidos");
            Sim(EmoteRemovido.LerLista("[1]") == null, "removidos torto");
        });

        caso("grupo-frases", () =>
        {
            foreach (string erro in new[] { "emote_formato", "emote_grande_demais", "emote_nome_invalido", "emote_nome_usado", "emotes_cheio", "emotes_sem_permissao", "emote_removido_pelo_dono", "emote_bloqueado", "muitos_emotes", "emotes_indisponivel", "emote_nao_encontrado" })
                Sim(RegrasDoGrupoDeEmotes.Frase(erro).Length > 10, erro + " precisa de frase");
            Igual(RegrasDoGrupoDeEmotes.Frase("emotes_sem_permissao"), RegrasDoGrupoDeEmotes.DonoCuida);
            Igual(RegrasDoGrupoDeEmotes.Frase("muitos_emotes", "Tente amanhã."), "Tente amanhã.", "o servidor distingue hora e dia");
            Igual(RegrasDoGrupoDeEmotes.Frase(null), RegrasDoGrupoDeEmotes.SemRede);
        });

        caso("grupo-na-live", () =>
        {
            var meu = Conjunto(Ler(Simples(1, ("festa", 1), ("so_a", 2)), "a"), Ler(Simples(1, ("festa", 3), ("so_b", 4)), "b"), Ler(Simples(1, ("so_c", 5)), "c"));
            var ambos = RegrasDoGrupoDeEmotes.DaLive(meu, ["a", "b"]);
            Igual(string.Join(',', ambos.Menu.Select(e => e.Nome)), "mumu,so_a,so_b", "conflito entre os em comum sai do menu");
            var soA = RegrasDoGrupoDeEmotes.DaLive(meu, ["a"]);
            Igual(soA.Achar("festa")?.Id, Id(1), "com um só em comum não há conflito");
            var ids = RegrasDoGrupoDeEmotes.IdsNaLive("oi :festa::so_b: :so_a: :mumu: :nada:", new Dictionary<string, string> { ["festa"] = Id(3) }, meu, soA)!;
            Igual(ids["festa"], RegrasDoGrupoDeEmotes.NenhumId, "id de grupo que não é o da live vira código");
            Igual(ids["so_b"], RegrasDoGrupoDeEmotes.NenhumId, "emote de grupo fora da live");
            Igual(ids["so_a"], Id(2));
            Sim(!ids.ContainsKey("mumu"), "o global não leva id");
            Sim(meu.Achar("so_b", ids["so_b"]) == null, "quem desenha com todos os grupos também mostra o código");
            Sim(RegrasDoGrupoDeEmotes.IdsNaLive("sem emote", null, meu, soA) == null, "sem código, sem campo");
            string[] partes = [.. Reacoes.Partir("x :so_b:", meu, ids).Where(p => p.Emote != null).Select(p => p.Emote!)];
            Igual(partes.Length, 0, "o código fica como texto");
        });

        caso("grupo-envio", () =>
        {
            byte[] g = Png(192, 192), p = Png(96, 96), ga = Png(192 * 3, 192), pa = Png(96 * 3, 96);
            Sim(RegrasDoGrupoDeEmotes.ConferirEnvio("festa", 1, 0, g, p, null, null) == null, "parado");
            Sim(RegrasDoGrupoDeEmotes.ConferirEnvio("festa", 3, 60, g, p, ga, pa) == null, "animado");
            Igual(RegrasDoGrupoDeEmotes.ConferirEnvio("Festa", 1, 0, g, p, null, null), "emote_nome_invalido");
            foreach (var (q, ms, a, b) in new (int, int, byte[]?, byte[]?)[] { (3, 60, ga, null), (3, 60, null, null), (1, 0, ga, pa), (3, 10, ga, pa), (4, 60, ga, pa) })
                Igual(RegrasDoGrupoDeEmotes.ConferirEnvio("festa", q, ms, g, p, a, b), "emote_formato", $"{q}/{ms}");
            Igual(RegrasDoGrupoDeEmotes.ConferirEnvio("festa", 1, 0, p, p, null, null), "emote_formato", "medida");
            var corpo = RegrasDoGrupoDeEmotes.Formulario("festa", 60, g, p, ga, pa);
            string texto = System.Text.Encoding.Latin1.GetString(corpo.ReadAsByteArrayAsync().GetAwaiter().GetResult());
            Sim(corpo.Headers.GetValues("Content-Type").Single().StartsWith("multipart/form-data; boundary=streemu"), "boundary sem aspas");
            foreach (string campo in new[] { "name=\"nome\"\r\n", "name=\"ms\"\r\n", "name=\"g\"; filename=\"g.png\"", "name=\"pa\"; filename=\"pa.png\"" })
                Sim(texto.Contains(campo), "faltou " + campo);
            Sim(!texto.Contains("filename*"), "o Worker não lê filename*");
        });

        caso("grupo-leitura", () =>
        {
            var respostas = new Dictionary<string, Queue<Task<RespostaDosEmotes>>>();
            var pedidos = new List<(string, string?)>();
            void Responder(string g, Task<RespostaDosEmotes> r) { if (!respostas.TryGetValue(g, out var q)) respostas[g] = q = new(); q.Enqueue(r); }
            var listas = new EmotesDosGrupos((g, etag) => { lock (pedidos) pedidos.Add((g, etag)); lock (respostas) return respostas[g].Dequeue(); });
            int avisos = 0;
            listas.Mudou += () => avisos++;

            Responder("a", Task.FromResult(new RespostaDosEmotes(200, Simples(1, ("festa", 1)), "\"v1\"")));
            Responder("b", Task.FromResult(new RespostaDosEmotes(404)));
            listas.DefinirAsync([("a", "Ana"), ("b", "Bia")]).GetAwaiter().GetResult();
            Igual(listas.Achar("a")!.Situacao, SituacaoDosEmotes.Pronta);
            Igual(listas.Achar("b")!.Situacao, SituacaoDosEmotes.SemRecurso, "404: nada aparece");
            Igual(string.Join(',', listas.ParaOServico().Select(g => g.Id)), "a");

            Responder("a", Task.FromResult(new RespostaDosEmotes(304)));
            int antes = avisos;
            listas.LerAsync("a").GetAwaiter().GetResult();
            Sim(avisos == antes && pedidos[^1] == ("a", "\"v1\""), "304 não avisa e manda o etag");
            Responder("a", Task.FromResult(new RespostaDosEmotes(0)));
            listas.LerAsync("a").GetAwaiter().GetResult();
            Sim(listas.Achar("a")!.Lista!.Emotes.Count == 1, "sem rede fica o último bom");

            // o aviso da sala que chega durante a leitura pede outra depois, uma só
            var presa = new TaskCompletionSource<RespostaDosEmotes>();
            Responder("a", presa.Task);
            Responder("a", Task.FromResult(new RespostaDosEmotes(200, Simples(3, ("festa", 1), ("outro", 2)), "\"v3\"")));
            int pedidosAntes = pedidos.Count;
            var primeira = listas.LerAsync("a");
            Sim(SpinWait.SpinUntil(() => { lock (pedidos) return pedidos.Count > pedidosAntes; }, 5000), "o primeiro pedido não saiu"); // aviso antes de o pedido sair não precisa de outro
            var segunda = listas.LerAsync("a");
            listas.LerAsync("a");
            presa.SetResult(new(200, Simples(2, ("festa", 1)), "\"v2\""));
            Task.WhenAll(primeira, segunda).GetAwaiter().GetResult();
            Igual(listas.Achar("a")!.Lista!.Versao, 3, "a leitura de depois vale");
            lock (respostas) Igual(respostas["a"].Count, 0, "sem leitura a mais");

            listas.Trocar("a", l => l with { Emotes = [.. l.Emotes.Where(e => e.Nome != "outro")] });
            Igual(listas.Achar("a")!.Lista!.Emotes.Count, 1, "a tela responde ao clique");
            Responder("a", Task.FromResult(new RespostaDosEmotes(403)));
            listas.LerAsync("a").GetAwaiter().GetResult();
            Sim(listas.Achar("a")!.Lista == null && pedidos[^1].Item2 == null, "fora do grupo a lista não vale; depois de trocar, sem etag");

            listas.DefinirAsync([("b", "Bia nova")]).GetAwaiter().GetResult();
            Sim(listas.Achar("a") == null && listas.Achar("b")!.Nome == "Bia nova", "saiu do grupo e renomeado");
            Responder("c", Task.FromException<RespostaDosEmotes>(new HttpRequestException()));
            listas.DefinirAsync([("b", "Bia nova"), ("c", "Caio")]).GetAwaiter().GetResult();
            Igual(listas.Achar("c")!.Situacao, SituacaoDosEmotes.Carregando, "nunca respondeu: nada aparece");
            listas.Limpar();
            Igual(listas.Estado.Count, 0);
        });

        caso("grupo-avisos", () =>
        {
            long agora = 1_800_000_000_000;
            EmoteDoGrupo E(string nome, int n, string conta, long haMs, bool novo = false, bool meu = false) => new(new Emote(nome, Id(n), Grupo: "g"), meu, conta, agora - haMs, novo);
            ListaDoGrupo L(bool dono, params EmoteDoGrupo[] e) => new("g", 1, 50, true, dono, true, [], e);
            var avisos = RegrasDoGrupoDeEmotes.Avisos([L(true, E("festa", 1, "b", 5_000), E("bolo", 2, "c", 9_000, novo: true), E("pix", 3, "c", 2_000),
                E("meu", 4, "a", 1_000, meu: true), E("velho", 5, "d", (long)TimeSpan.FromDays(8).TotalMilliseconds))], (_, conta) => conta == "b" ? "Teteu" : null, agora);
            Igual(string.Join(" / ", avisos.Select(a => a.Texto)), "Alguém adicionou 2 emotes / Teteu adicionou :festa:", "um por pessoa, o mais novo primeiro; o meu e o velho não entram");
            Sim(avisos[0].Novo && !avisos[1].Novo, "novo até o dono abrir");
            Igual(RegrasDoGrupoDeEmotes.Avisos([L(false, E("festa", 1, "b", 5_000))], (_, _) => null, agora).Count, 0, "só o dono é avisado");
        });

        // o app aberto sem rede, ou com o servidor respondendo 5xx antes do primeiro 404, não sabe se o recurso existe
        caso("grupo-sem-resposta", () =>
        {
            RespostaDosEmotes resposta = new(0);
            var listas = new EmotesDosGrupos((_, _) => Task.FromResult(resposta));
            void Ler_() => listas.LerAsync("a").GetAwaiter().GetResult();
            listas.DefinirAsync([("a", "Ana")]).GetAwaiter().GetResult();
            foreach (int status in new[] { 0, 500, 503, 403, 200 }) // o 200 ilegível (portal da rede) também não conta
            {
                resposta = new(status, status == 200 ? "<html>" : null);
                Ler_();
                Igual(listas.Achar("a")!.Situacao, SituacaoDosEmotes.Carregando, $"sem lista ainda, {status}");
            }
            resposta = new(200, Simples(1, ("festa", 1)));
            Ler_();
            resposta = new(403);
            Ler_();
            Igual(listas.Achar("a")!.Situacao, SituacaoDosEmotes.Falha, "já respondeu nesta conta: a falha aparece");
        });

        // a tela responde ao clique; sem rede, nem o pedido nem a releitura chegam, e o que era tem de voltar
        caso("grupo-desfazer", () =>
        {
            RespostaDosEmotes resposta = new(200, Simples(1, ("festa", 1), ("bolo", 2)), "\"v1\"");
            var listas = new EmotesDosGrupos((_, _) => Task.FromResult(resposta));
            listas.DefinirAsync([("a", "Ana")]).GetAwaiter().GetResult();
            string Nomes() => string.Join(',', listas.Achar("a")!.Lista!.Emotes.Select(e => e.Nome));
            static ListaDoGrupo Sem(ListaDoGrupo l, string nome) => l with { Emotes = [.. l.Emotes.Where(e => e.Nome != nome)] };

            resposta = new(0);
            var festa = listas.Trocar("a", l => Sem(l, "festa"));
            var bolo = listas.Trocar("a", l => Sem(l, "bolo"));
            Igual(Nomes(), "", "aparece na hora");
            Igual(listas.ParaOServico()[0].Catalogo.Emotes.Count, 0, "no menu também");
            festa(false);
            bolo(false);
            listas.LerAsync("a").GetAwaiter().GetResult();
            Igual(Nomes(), "festa,bolo", "duas recusas sem rede: volta tudo o que era");

            var aceito = listas.Trocar("a", l => Sem(l, "festa"));
            aceito(true);
            Igual(Nomes(), "bolo", "aceito fica, mesmo sem reler");

            var recusado = listas.Trocar("a", l => Sem(l, "bolo"));
            resposta = new(200, Simples(2, ("bolo", 2), ("pix", 3)), "\"v2\"");
            listas.LerAsync("a").GetAwaiter().GetResult();
            Igual(Nomes(), "pix", "a lista nova chega no meio: o que está pendente continua por cima");
            recusado(false);
            Igual(Nomes(), "bolo,pix", "desfaz sem apagar a lista mais nova");
            recusado(false);
            listas.Trocar("outro", l => l)(true);
        });

        caso("grupo-volta-da-sala", () =>
        {
            var v = new VoltaDaSala();
            Sim(!v.Voltou(false) && !v.Voltou(false), "antes de conectar a primeira vez não há queda");
            Sim(!v.Voltou(true) && !v.Voltou(true), "a abertura do app não pede em dobro");
            Sim(!v.Voltou(false) && !v.Voltou(false), "caiu");
            Sim(v.Voltou(true), "voltou: reler");
            Sim(!v.Voltou(true), "uma vez só");
        });

        // a mensagem com um emote recém-criado chega antes da lista dele
        caso("grupo-emote-antes-da-lista", () =>
        {
            var antes = Conjunto(Ler(Simples(1, ("so_a", 2)), "a"), Ler(Simples(1, ("so_c", 5)), "c"));
            var ids = RegrasDoGrupoDeEmotes.IdsNaLive(":novo:", new Dictionary<string, string> { ["novo"] = Id(9) }, antes, RegrasDoGrupoDeEmotes.DaLive(antes, ["a"]))!;
            Igual(ids["novo"], Id(9), "ainda desconhecido: o id que veio fica");
            foreach (var (grupo, aparece) in new[] { ("a", true), ("c", false) })
            {
                var depois = Conjunto(Ler(Simples(2, ("so_a", 2), ("novo", 9)), grupo), Ler(Simples(1, ("so_c", 5)), grupo == "a" ? "c" : "a"));
                var daLive = RegrasDoGrupoDeEmotes.DaLive(depois, ["a"]);
                Igual(Reacoes.Partir(":novo:", daLive, ids).Any(p => p.Emote != null), aparece, $"a lista chegou, grupo {grupo}: quem desenha com o conjunto da live");
            }
            var conhecido = RegrasDoGrupoDeEmotes.IdsNaLive(":so_c:", new Dictionary<string, string> { ["so_c"] = Id(5) }, antes, RegrasDoGrupoDeEmotes.DaLive(antes, ["a"]))!;
            Igual(conhecido["so_c"], RegrasDoGrupoDeEmotes.NenhumId, "conhecido e de fora da live: código");
            Sim(RegrasDoGrupoDeEmotes.IdsNaLive(":nada:", null, antes, RegrasDoGrupoDeEmotes.DaLive(antes, ["a"])) == null, "sem id e sem nome conhecido, nada a guardar");
        });

        caso("grupo-troca-de-conta", () =>
        {
            var vez = new VezDeGravar();
            string gravado = "";
            int velha = vez.Nova();
            using var dentro = new ManualResetEventSlim();
            using var solta = new ManualResetEventSlim();
            var gravando = Task.Run(() => vez.Gravar(velha, () => { dentro.Set(); solta.Wait(5000); gravado = "lista velha"; }));
            Sim(dentro.Wait(5000), "a gravação não começou");
            int nova = vez.Nova(); // não espera quem está gravando (vem da thread da tela)
            var limpeza = Task.Run(() => vez.Gravar(nova, () => gravado = ""));
            solta.Set();
            Sim(gravando.GetAwaiter().GetResult() && limpeza.GetAwaiter().GetResult(), "as duas entram");
            Igual(gravado, "", "a limpeza vale por último");
            Sim(!vez.Gravar(velha, () => gravado = "lista velha"), "a conta de antes não grava mais");
            Igual(gravado, "");
        });

        caso("grupo-cheio-so-com-ativos", () =>
        {
            string[] ativos = [.. Enumerable.Range(0, 49).Select(i => Item("e" + i.ToString("00"), i + 1))];
            string bloqueado = $$"""{"nome":"ruim","id":"{{Id(200)}}","estado":"bloqueado"}""";
            var l = Ler(Lista(1, "", [.. ativos, bloqueado]));
            Sim(l.Emotes.Count == 50 && l.Ativos == 49 && !l.Cheio, "o bloqueado não ocupa vaga");
            Sim(Ler(Lista(1, "", [.. ativos, bloqueado, Item("mais", 201)])).Cheio, "50 ativos");
        });

        // o fim de um envio não limpa nem mistura as partes de outro (painel fechado no meio e reaberto)
        caso("grupo-partes-por-envio", () =>
        {
            var p = new PartesDoEnvio();
            p.Guardar("um", "a", "g", [1]);
            p.Guardar("dois", "a", "g", [2]);
            p.Guardar("um", "a", "p", [11]);
            p.Guardar("dois", "a", "p", [22]);
            Sim(p.Achar("um", "a") is { Count: 2 } um && um["g"][0] == 1 && um["p"][0] == 11, "primeiro");
            p.Esquecer("um");
            Sim(p.Achar("um", "a") == null && p.Achar("dois", "a") is { Count: 2 } && p.Achar("dois", "b") == null, "o outro fica, e só no grupo dele");
            for (int i = 0; i < PartesDoEnvio.Maximo; i++) p.Guardar("x" + i, "a", "g", [3]);
            Sim(p.Achar("dois", "a") == null && p.Achar("x0", "a") != null, "envio largado sai, o mais velho primeiro");
        });

        // o ponto do sino por emote não depende de outra atividade mais nova: apaga quando a linha é mostrada
        caso("grupo-aviso-mostrado", () =>
        {
            var mostrados = new Dictionary<string, long>();
            AvisoDeEmotes a = new("x", 100, "a", true), b = new("y", 50, "b", true), visto = new("z", 200, "a", false);
            Sim(RegrasDoGrupoDeEmotes.Pendente(a, mostrados) && RegrasDoGrupoDeEmotes.Pendente(b, mostrados) && !RegrasDoGrupoDeEmotes.Pendente(visto, mostrados), "só o novo nunca mostrado");
            Sim(RegrasDoGrupoDeEmotes.Mostrar([a], mostrados) && !RegrasDoGrupoDeEmotes.Mostrar([a], mostrados), "marca uma vez");
            Sim(!RegrasDoGrupoDeEmotes.Pendente(a, mostrados) && RegrasDoGrupoDeEmotes.Pendente(b, mostrados), "por grupo: o mais antigo de outro grupo continua");
            Sim(RegrasDoGrupoDeEmotes.Pendente(a with { Hora = 101 }, mostrados), "um mais novo acende de novo");
        });

        caso("grupo-releitura", () =>
        {
            var hora = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            var status = 0;
            var pedidos = 0;
            var listas = new EmotesDosGrupos((_, _) => { Interlocked.Increment(ref pedidos); return Task.FromResult(new RespostaDosEmotes(status, status == 200 ? Simples(1, ("festa", 1)) : null)); }, agora: () => hora);
            void Tique(int minutos) { hora = hora.AddMinutes(minutos); listas.Tique(); }
            void Esperar(int quantos, string porque)
            {
                Sim(SpinWait.SpinUntil(() => Volatile.Read(ref pedidos) >= quantos, 5000), porque);
                listas.LerAsync("nenhum").GetAwaiter().GetResult();
                Thread.Sleep(50); // o fim da leitura em curso
                Igual(Volatile.Read(ref pedidos), quantos, porque);
            }

            listas.DefinirAsync([("a", "Ana")]).GetAwaiter().GetResult();
            Tique(0); Esperar(1, "logo depois de falhar não insiste");
            Tique(1); Esperar(2, "falha não é leitura feita: tenta em 1 min");
            Tique(1); Esperar(2, "a espera dobra");
            status = 200;
            Tique(1); Esperar(3, "2 min depois");
            Tique(59); Esperar(3, "com resposta, só na outra hora");
            Tique(1); Esperar(4, "de hora em hora");
        });
    }
}

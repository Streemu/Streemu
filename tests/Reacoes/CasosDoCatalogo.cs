using System.Net;
using System.Text.Json.Nodes;
using Streemu.Net;

// O catálogo de emotes (spec 061): leitura torta, formato novo, bloqueado, nomes em conflito, o campo das mensagens, a conferência do PNG e o baixador com um servidor de mentira. Sem janela nem rede de verdade.
static class CasosDoCatalogo
{
    static void Sim(bool ok, string que) { if (!ok) throw new Exception(que); }
    static void Igual<T>(T veio, T esperado, string que = "") { if (!Equals(veio, esperado)) throw new Exception($"{que}: veio '{veio}', esperava '{esperado}'"); }

    static string Id(int n) => n.ToString("x").PadLeft(32, '0');
    static string Item(string nome, int id, string estado = "ativo", string extra = "") => $$"""{"nome":"{{nome}}","id":"{{Id(id)}}","estado":"{{estado}}"{{extra}}}""";
    static string Json(int versao, params string[] itens) => $$"""{"formato":1,"versao":{{versao}},"emotes":[{{string.Join(',', itens)}}]}""";
    static CatalogoDeEmotes Lista(params Emote[] emotes) => new(1, emotes);
    static ConjuntoDeEmotes ComGrupos(CatalogoDeEmotes globais, params Emote[][] grupos) =>
        new(globais, grupos.Select((g, i) => new GrupoDeEmotes($"g{i}", $"Grupo {i}", new CatalogoDeEmotes(1, g.Select(e => e with { Grupo = $"g{i}" }).ToList()))).ToList());

    /// <summary>Um PNG só com o que a conferência olha: assinatura, IHDR, IDAT e IEND.</summary>
    static byte[] Png(int largura, int altura, int corpo = 16, string? extra = null)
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
        if (extra != null) Bloco(extra, new byte[8]);
        Bloco("IDAT", new byte[corpo]);
        Bloco("IEND", []);
        return s.ToArray();
    }

    sealed class Servidor : HttpMessageHandler
    {
        public string? Catalogo;
        public string Etag = "\"v1\"";
        public Dictionary<string, byte[]> Imagens = [];
        public readonly List<string> Pedidos = [];
        public int NaoMudou;
        /// <summary>Pedido de imagem que nunca responde: só sai cancelado.</summary>
        public bool Trava;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken ct)
        {
            string caminho = pedido.RequestUri!.AbsolutePath;
            lock (Pedidos) Pedidos.Add(caminho);
            if (caminho == "/emotes/catalogo")
            {
                if (pedido.Headers.IfNoneMatch.ToString() == Etag) { Interlocked.Increment(ref NaoMudou); return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified)); }
                if (Catalogo == null) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
                var r = new HttpResponseMessage { Content = new StringContent(Catalogo) };
                r.Headers.ETag = new(Etag);
                return Task.FromResult(r);
            }
            if (Trava)
            {
                var espera = new TaskCompletionSource<HttpResponseMessage>();
                ct.Register(() => espera.TrySetCanceled(ct));
                return espera.Task;
            }
            return Task.FromResult(Imagens.TryGetValue(caminho, out var bytes) ? new HttpResponseMessage { Content = new ByteArrayContent(bytes) } : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    public static void Registrar(Action<string, Action> caso)
    {
        caso("catalogo-torto", () =>
        {
            foreach (string? ruim in new[] { null, "", "não é json", "[1]", "{}", """{"formato":2,"versao":3,"emotes":[]}""", """{"formato":"1","versao":3,"emotes":[]}""", """{"formato":1,"versao":3}""",
                """{"formato":1,"versao":0,"emotes":[]}""", """{"formato":1,"versao":"3","emotes":[]}""", """{"formato":1,"formato":1,"versao":1,"emotes":[]}""" })
                Sim(CatalogoDeEmotes.Ler(ruim) == null, $"devia recusar: {ruim}");
            Sim(CatalogoDeEmotes.Ler(Json(0), "g1") != null, "grupo sem emote nenhum começa na versão 0");
            var c = CatalogoDeEmotes.Ler(Json(4, Item("bom", 1), "7", "null", """{"nome":"sem_id"}""", Item("A_grande", 2), Item("x", 3), Item("10", 4), Item("um_nome_grande_demais_x", 5),
                Item("quadros", 6, extra: ",\"quadros\":31,\"ms\":50"), Item("sem_ms", 7, extra: ",\"quadros\":4"), Item("rapido", 8, extra: ",\"quadros\":4,\"ms\":10"), Item("novidade", 9, "em_analise"),
                Item("bom", 10), Item("anda", 11, extra: ",\"quadros\":2,\"ms\":200,\"novo_campo\":1")))!;
            Igual(string.Join(',', c.Emotes.Select(e => e.Nome)), "bom,novidade,anda", "item torto é pulado, repetido fica o primeiro");
            Igual(c.Emotes[1].Estado, EstadoDoEmote.Retirado, "estado desconhecido");
            string repetida = $$"""{"nome":"dobrado","nome":"outro","id":"{{Id(30)}}"}""";
            Igual(string.Join(',', CatalogoDeEmotes.Ler(Json(1, repetida, Item("bom", 1)))!.Emotes.Select(e => e.Nome)), "bom", "chave repetida num item cai só ele");
            Sim(c.Emotes[2] is { Animado: true, Quadros: 2, Ms: 200 } && !c.Emotes[0].Animado, "quadros e ms");
        });

        caso("horario-nao-e-emote", () =>
        {
            var tudo = new ConjuntoDeEmotes(Lista(new Emote("abc", Id(1))));
            foreach (string t in new[] { "10:30:45", "das 10:30 às 11:45:00", "a:1b:c" }) Igual(Reacoes.Partir(t, tudo).Count(p => p.Emote != null), 0, t);
            Sim(!RegrasDeEmotes.NomeValido("30") && !RegrasDeEmotes.NomeValido("1abc") && !RegrasDeEmotes.NomeValido("a") && !RegrasDeEmotes.NomeValido("Abc") && !RegrasDeEmotes.NomeValido("abc\n") && RegrasDeEmotes.NomeValido("gg_2"), "regra do nome");
        });

        caso("catalogo-manda-e-bloqueado", () =>
        {
            var servidor = new ConjuntoDeEmotes(Lista(new Emote("smug", Id(1), EstadoDoEmote.Bloqueado), new Emote("velho", Id(2), EstadoDoEmote.Retirado), new Emote("novo", Id(3))));
            Igual(string.Join('|', Reacoes.Partir(":smug: :velho: :jam: :novo:", servidor).Where(p => p.Emote != null).Select(p => p.Emote)), "velho|novo", "bloqueado mostra o código; o que saiu do catálogo também");
            Igual(string.Join(',', servidor.Menu.Select(e => e.Nome)), "novo", "retirado e bloqueado fora do menu");
            var comGrupo = ComGrupos(servidor.Globais, [new Emote("smug", Id(9)), new Emote("velho", Id(8))]);
            Sim(comGrupo.Achar("smug", Id(9)) == null && comGrupo.Achar("velho", Id(8))!.Id == Id(2), "o global manda, até bloqueado");
        });

        caso("conflito-entre-grupos", () =>
        {
            var c = ComGrupos(Lista(new Emote("smug", Id(1))), [new Emote("festa", Id(10)), new Emote("bolo", Id(12))], [new Emote("festa", Id(11)), new Emote("bolo", Id(12))]);
            Sim(c.Achar("festa") == null && c.Achar("festa", Id(11))!.Id == Id(11) && c.Achar("festa", Id(99)) == null, "sem o id não é nenhum; com ele, o certo");
            Igual(c.Achar("bolo")!.Id, Id(12), "a mesma imagem nos dois vale");
            Igual(string.Join(',', c.Menu.Select(e => e.Nome)), "smug,bolo", "o conflito sai do menu");
            Sim(Reacoes.SoEmoji(":festa:", c, new Dictionary<string, string> { ["festa"] = Id(10) }) && !Reacoes.SoEmoji(":festa:", c), "o id da mensagem decide");
            var bloqueado = ComGrupos(Lista(), [new Emote("fora", Id(20), EstadoDoEmote.Bloqueado)]);
            Sim(bloqueado.Achar("fora") == null && bloqueado.Achar("fora", Id(20)) == null, "bloqueado de grupo");
        });

        caso("campo-das-mensagens", () =>
        {
            var c = ComGrupos(Lista(new Emote("smug", Id(1))), [.. Enumerable.Range(0, 12).Select(i => new Emote($"e{i:00}", Id(100 + i)))]);
            string texto = ":smug: " + string.Concat(Enumerable.Range(0, 12).Select(i => $":e{i:00}:"));
            var ids = Reacoes.EmotesDoTexto(texto, c)!;
            Sim(ids.Count == 10 && !ids.ContainsKey("smug") && ids["e00"] == Id(100), "só os de grupo, até 10");
            Sim(Reacoes.EmotesDoTexto("oi :smug:", c) == null, "só globais: sem o campo");
            var msg = (JsonObject)JsonNode.Parse(Reacoes.MontarReacaoDe("a", "Ana", texto, ids).ToJsonString())!;
            Igual(Reacoes.LerEmotes(msg)!.Count, 10, "vai e volta");
            Sim(!Reacoes.MontarReacao("oi").ContainsKey("emotes"), "mensagem sem emote de grupo é a de sempre");
            var alheio = new JsonObject { ["texto"] = ":desconhecido: :X: :sem_id: :numero: fora_do_texto",
                ["emotes"] = new JsonObject { ["desconhecido"] = Id(7), ["X"] = Id(7), ["sem_id"] = "abc", ["numero"] = 3, ["fora_do_texto"] = Id(7) } };
            Igual(string.Join(',', Reacoes.LerEmotes(alheio)!.Keys), "desconhecido", "o host repassa o que não conhece, mas confere a forma");
            foreach (string ruim in new[] { "{}", """{"emotes":[]}""", """{"emotes":"x"}""", """{"emotes":{}}""" }) Sim(Reacoes.LerEmotes((JsonObject)JsonNode.Parse(ruim)!) == null, ruim);
        });

        caso("png-conferido", () =>
        {
            Sim(RegrasDeEmotes.ConferirPng(Png(96, 96), ParteDoEmote.P, 0) && RegrasDeEmotes.ConferirPng(Png(192 * 3, 192), ParteDoEmote.Ga, 3), "os bons");
            Sim(!RegrasDeEmotes.ConferirPng(Png(192, 192), ParteDoEmote.P, 0), "medida de outra parte");
            Sim(!RegrasDeEmotes.ConferirPng(Png(96 * 4, 96), ParteDoEmote.Pa, 3), "quadros não batem");
            Sim(!RegrasDeEmotes.ConferirPng(Png(96, 96), ParteDoEmote.Pa, 1), "tira de um quadro");
            Sim(!RegrasDeEmotes.ConferirPng(Png(96, 96, 40 * 1024), ParteDoEmote.P, 0), "acima do teto");
            Sim(!RegrasDeEmotes.ConferirPng(Png(96, 96, extra: "acTL"), ParteDoEmote.P, 0), "APNG");
            var inteiro = Png(96, 96);
            for (int corte = 0; corte < inteiro.Length; corte++) Sim(!RegrasDeEmotes.ConferirPng(inteiro.AsSpan(0, corte), ParteDoEmote.P, 0), $"truncado em {corte}");
            Sim(!RegrasDeEmotes.ConferirPng([.. inteiro, 0], ParteDoEmote.P, 0), "bytes sobrando");
            Sim(!RegrasDeEmotes.ConferirPng("GIF89a não é png"u8, ParteDoEmote.P, 0), "outro formato");
            var mentiroso = (byte[])inteiro.Clone();
            mentiroso[33] = 0x7F; // o tamanho do IDAT aponta para muito além do fim
            Sim(!RegrasDeEmotes.ConferirPng(mentiroso, ParteDoEmote.P, 0), "tamanho mentiroso");
        });

        caso("baixador", () =>
        {
            string pasta = Path.Combine(Path.GetTempPath(), "streemu-emotes-" + Guid.NewGuid().ToString("N"));
            try
            {
                var servidor = new Servidor { Catalogo = Json(5, Item("novo", 1, extra: ",\"quadros\":2,\"ms\":50"), Item("torto", 2)) };
                servidor.Imagens[$"/emotes/{Id(1)}/p"] = Png(96, 96);
                servidor.Imagens[$"/emotes/{Id(1)}/pa"] = Png(192, 96);
                servidor.Imagens[$"/emotes/{Id(2)}/p"] = Png(10, 10); // mente a medida
                var registro = new List<string>();
                using (var s = new ServicoDeEmotes("https://x.invalid/", pasta, handler: servidor, registro: registro.Add))
                {
                    s.IniciarAsync().Wait(); s.Ocioso().Wait();
                    var novo = s.Conjunto.Achar("novo")!;
                    Sim(s.Conjunto.Achar("smug") == null, "catálogo bom é a lista inteira");
                    Sim(s.Bytes(Id(1), ParteDoEmote.P) != null && s.Pronto(novo, ParteDoEmote.Pa) && File.Exists(Path.Combine(pasta, Id(1) + ".pa")), "fora da live baixa p e pa");
                    Sim(s.Bytes(Id(2), ParteDoEmote.P) == null && !File.Exists(Path.Combine(pasta, Id(2) + ".p")), "a imagem que não confere não entra");
                    Sim(!servidor.Pedidos.Any(p => p.EndsWith("/g") || p.EndsWith("/ga")), "a grande só quando alguém pede");
                    Sim(File.Exists(Path.Combine(pasta, Id(1) + ".p")) && File.Exists(Path.Combine(pasta, "catalogo.json")), "guarda no disco");
                    Sim(!registro.Any(l => l.Contains("novo") || l.Contains("torto")), "nome de emote nunca vai ao log");
                }
                // reabre: catálogo e imagem do disco; o servidor responde 304 e nada é baixado de novo
                servidor.Pedidos.Clear();
                servidor.NaoMudou = 0;
                using (var s = new ServicoDeEmotes("https://x.invalid", pasta, handler: servidor))
                {
                    s.IniciarAsync().Wait(); s.Ocioso().Wait();
                    Sim(s.Conjunto.Achar("novo") != null && s.Bytes(Id(1), ParteDoEmote.P) != null, "veio do disco");
                    Sim(!servidor.Pedidos.Contains($"/emotes/{Id(1)}/p"), "não baixa de novo");
                    Igual(servidor.NaoMudou, 1, "o catálogo guardado vai com a marca dele e volta 304");

                    // erro, versão 0 e formato novo: fica o último bom
                    servidor.Etag = "\"v2\"";
                    foreach (var ruim in new[] { null, Json(0), """{"formato":2,"versao":9,"emotes":[]}""" })
                    {
                        servidor.Catalogo = ruim;
                        s.AtualizarAsync().Wait();
                        Igual(s.Conjunto.Globais.Versao, 5, "o último bom");
                    }

                    // bloqueado: sai do disco e da memória, e não volta
                    servidor.Catalogo = Json(6, Item("novo", 1, "bloqueado"));
                    s.AtualizarAsync().Wait(); s.Ocioso().Wait();
                    Sim(s.Bytes(Id(1), ParteDoEmote.P) == null && !File.Exists(Path.Combine(pasta, Id(1) + ".p")) && s.Conjunto.Achar("novo") == null, "bloqueado apaga do cache");
                }
            }
            finally { if (Directory.Exists(pasta)) Directory.Delete(pasta, recursive: true); }
        });

        caso("baixador-na-live", () =>
        {
            var servidor = new Servidor { Catalogo = Json(2, Item("novo", 1, extra: ",\"quadros\":2,\"ms\":50")) };
            servidor.Imagens[$"/emotes/{Id(1)}/p"] = Png(96, 96);
            servidor.Imagens[$"/emotes/{Id(1)}/pa"] = Png(192, 96);
            servidor.Imagens[$"/emotes/{Id(1)}/g"] = Png(192, 192);
            using var s = new ServicoDeEmotes("https://x.invalid", null, handler: servidor) { AoVivo = true };
            s.IniciarAsync().Wait(); s.Ocioso().Wait();
            Igual(string.Join(',', servidor.Pedidos), "/emotes/catalogo", "na live nada é adiantado");
            foreach (var parte in new[] { ParteDoEmote.G, ParteDoEmote.Pa, ParteDoEmote.P }) s.Bytes(Id(1), parte);
            s.Ocioso().Wait();
            Igual(string.Join(',', servidor.Pedidos), $"/emotes/catalogo,/emotes/{Id(1)}/p", "só a pequena do que aparece");
            var antes = s.Ocioso();
            foreach (var parte in new[] { ParteDoEmote.G, ParteDoEmote.Pa }) s.Bytes(Id(1), parte);
            Sim(ReferenceEquals(antes, s.Ocioso()), "o que ficou para depois não volta ao disco a cada quadro");
            s.AoVivo = false;
            s.Ocioso().Wait();
            Sim(servidor.Pedidos.Contains($"/emotes/{Id(1)}/g") && s.Bytes(Id(1), ParteDoEmote.G) != null && s.Bytes(Id(1), ParteDoEmote.Pa) != null, "a grande e a animada pedidas na live vêm depois dela");
        });

        caso("mensagem-pede-a-imagem", () =>
        {
            var servidor = new Servidor { Catalogo = Json(2, Item("novo", 1), Item("outro", 2)) };
            servidor.Imagens[$"/emotes/{Id(1)}/p"] = Png(96, 96);
            servidor.Imagens[$"/emotes/{Id(3)}/p"] = Png(96, 96);
            using var s = new ServicoDeEmotes("https://x.invalid", null, handler: servidor) { AoVivo = true };
            s.IniciarAsync().Wait();
            s.DefinirGrupos([new GrupoDeEmotes("g", "Grupo", Lista(new Emote("festa", Id(3), Grupo: "g")))]);
            s.QuererDoTexto("oi :novo: :festa: :nada:", new Dictionary<string, string> { ["festa"] = Id(3) });
            s.Ocioso().Wait();
            Igual(string.Join(',', servidor.Pedidos.Skip(1).Order()), $"/emotes/{Id(1)}/p,/emotes/{Id(3)}/p", "a pequena de cada emote da mensagem, mesmo sem desenhar nada");
        });

        caso("marca-so-com-o-catalogo", () =>
        {
            string pasta = Path.Combine(Path.GetTempPath(), "streemu-emotes-" + Guid.NewGuid().ToString("N"));
            try
            {
                var servidor = new Servidor { Catalogo = Json(1, Item("velho", 1)) };
                using (var s = new ServicoDeEmotes("https://x.invalid", pasta, handler: servidor))
                {
                    s.IniciarAsync().Wait();
                    Directory.CreateDirectory(Path.Combine(pasta, "catalogo.json.tmp")); // o catálogo seguinte não grava
                    (servidor.Catalogo, servidor.Etag) = (Json(2, Item("novo", 2)), "\"v2\"");
                    s.AtualizarAsync().Wait();
                    Sim(s.Conjunto.Achar("novo") != null, "vale na memória mesmo sem gravar");
                }
                using (var s = new ServicoDeEmotes("https://x.invalid", pasta, handler: servidor))
                {
                    s.IniciarAsync().Wait();
                    Sim(s.Conjunto.Achar("novo") != null, "reaberto, não fica preso ao catálogo velho por um 304");
                }
            }
            finally { if (Directory.Exists(pasta)) Directory.Delete(pasta, recursive: true); }
        });

        caso("grupos-durante-a-releitura", () =>
        {
            var servidor = new Servidor();
            using var s = new ServicoDeEmotes("https://x.invalid", null, handler: servidor);
            for (int versao = 1; versao <= 200; versao++)
            {
                (servidor.Catalogo, servidor.Etag) = (Json(versao, Item("novo", 1)), $"\"v{versao}\"");
                var releitura = s.AtualizarAsync();
                do s.DefinirGrupos([]); while (!releitura.IsCompleted);
                Igual(s.Conjunto.Globais.Versao, versao, "definir os grupos não repõe os globais velhos");
            }
        });

        caso("fechar-nao-e-falha", () =>
        {
            var servidor = new Servidor { Catalogo = Json(1, Item("novo", 1)), Trava = true };
            var registro = new List<string>();
            var s = new ServicoDeEmotes("https://x.invalid", null, handler: servidor, registro: registro.Add);
            s.IniciarAsync().Wait();
            Sim(SpinWait.SpinUntil(() => { lock (servidor.Pedidos) return servidor.Pedidos.Count > 1; }, 5000), "a imagem não foi pedida");
            var trabalho = s.Ocioso();
            s.Dispose();
            Sim(trabalho.Wait(5000), "o baixador não parou");
            Sim(!registro.Any(l => l.Contains("não carregou")), "cancelar ao fechar não vai ao log como falha");
        });

        caso("memoria-cheia", () =>
        {
            string pasta = Path.Combine(Path.GetTempPath(), "streemu-emotes-" + Guid.NewGuid().ToString("N"));
            try
            {
                const string anda = ",\"quadros\":2,\"ms\":50";
                var servidor = new Servidor { Catalogo = Json(1, Item("um", 1, extra: anda), Item("dois", 2, extra: anda)) };
                foreach (int n in new[] { 1, 2 })
                {
                    servidor.Imagens[$"/emotes/{Id(n)}/p"] = Png(96, 96, 1000);
                    servidor.Imagens[$"/emotes/{Id(n)}/pa"] = Png(192, 96, 1000);
                }
                using var s = new ServicoDeEmotes("https://x.invalid", pasta, handler: servidor) { TetoDasGrandes = 1500 }; // cabe uma animada
                int avisos = 0;
                s.Mudou += () => Interlocked.Increment(ref avisos);
                s.IniciarAsync().Wait(); s.Ocioso().Wait();
                Sim(s.Bytes(Id(1), ParteDoEmote.Pa) == null, "a animada adiantada fica no disco, não na memória");
                s.Ocioso().Wait();
                int antes = avisos, baixadas = servidor.Pedidos.Count;
                Sim(s.Bytes(Id(1), ParteDoEmote.Pa) != null, "pedida, veio do disco");
                for (int volta = 0; volta < 3; volta++)
                    foreach (int n in new[] { 2, 1 }) { s.Bytes(Id(n), ParteDoEmote.Pa); s.Ocioso().Wait(); Sim(s.Bytes(Id(n), ParteDoEmote.Pa) != null, "a que saiu volta"); }
                Igual(avisos, antes, "recarregar do disco não avisa: senão uma pediria a outra sem fim");
                Igual(servidor.Pedidos.Count, baixadas, "nada volta à rede");
                foreach (int n in new[] { 1, 2 })
                {
                    var e = s.Conjunto.PorId(Id(n))!;
                    Sim(s.Pronto(e, ParteDoEmote.Pa) && s.Pronto(e, ParteDoEmote.P), "o estado da página não pisca");
                    Sim(s.Bytes(Id(n), ParteDoEmote.P) != null, "a parada pequena nunca sai, nem com o teto estourado");
                }
            }
            finally { if (Directory.Exists(pasta)) Directory.Delete(pasta, recursive: true); }
        });

        caso("disco-nao-passa-por-cima", () =>
        {
            string pasta = Path.Combine(Path.GetTempPath(), "streemu-emotes-" + Guid.NewGuid().ToString("N"));
            try
            {
                var servidor = new Servidor { Catalogo = Json(1, Item("velho", 1)) };
                using (var s = new ServicoDeEmotes("https://x.invalid", pasta, handler: servidor)) s.IniciarAsync().Wait();
                Directory.CreateDirectory(Path.Combine(pasta, "catalogo.json.tmp")); // o disco fica no velho
                (servidor.Catalogo, servidor.Etag, servidor.NaoMudou) = (Json(2, Item("novo", 2)), "\"v2\"", 0);
                using var outro = new ServicoDeEmotes("https://x.invalid", pasta, handler: servidor);
                outro.AtualizarAsync().Wait(); // o servidor responde antes de o disco ser lido
                File.WriteAllText(Path.Combine(pasta, "catalogo.etag"), "\"v1\"");
                outro.IniciarAsync().Wait();
                Igual(outro.Conjunto.Globais.Versao, 2, "o do disco não passa por cima do servidor");
                Igual(servidor.NaoMudou, 1, "nem a marca dele");
            }
            finally { if (Directory.Exists(pasta)) Directory.Delete(pasta, recursive: true); }
        });

        caso("falha-volta-no-tique", () =>
        {
            var agora = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var servidor = new Servidor { Catalogo = Json(1, Item("um", 1), Item("dois", 2)) };
            using var s = new ServicoDeEmotes("https://x.invalid", null, handler: servidor, agora: () => agora);
            int Pedidas(int n) => servidor.Pedidos.Count(p => p == $"/emotes/{Id(n)}/p");
            void Passar(int segundos) { agora = agora.AddSeconds(segundos); s.Tique(); s.Lendo().Wait(); s.Ocioso().Wait(); }
            s.IniciarAsync().Wait(); s.Ocioso().Wait();
            Passar(5);
            Igual(Pedidas(1), 1, "ainda na espera");
            s.AoVivo = true;
            s.Bytes(Id(1), ParteDoEmote.P); // alguém pediu durante a espera
            Passar(30);
            Igual((Pedidas(1), Pedidas(2)), (2, 1), "na live só a que alguém pediu");
            s.AoVivo = false;
            s.Ocioso().Wait();
            for (int i = 0; i < 10; i++) Passar(3600);
            Igual((Pedidas(1), Pedidas(2)), (5, 5), "o Tique para no limite de tentativas");
            servidor.Imagens[$"/emotes/{Id(1)}/p"] = Png(96, 96);
            s.Bytes(Id(1), ParteDoEmote.P); s.Ocioso().Wait();
            Sim(s.Bytes(Id(1), ParteDoEmote.P) != null, "pedido de alguém ainda tenta");
        });

        caso("catalogo-sem-resposta", () =>
        {
            var agora = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var servidor = new Servidor();
            using var s = new ServicoDeEmotes("https://x.invalid", null, handler: servidor, agora: () => agora);
            int Lidas() => servidor.Pedidos.Count(p => p == "/emotes/catalogo");
            void Passar(int segundos, int esperadas, string que) { agora = agora.AddSeconds(segundos); s.Tique(); s.Lendo().Wait(); Igual(Lidas(), esperadas, que); }
            s.IniciarAsync().Wait();
            Passar(30, 1, "cedo demais");
            Passar(31, 2, "1 min depois da falha");
            Passar(61, 2, "a espera cresce");
            Passar(60, 3, "2 min");
            for (int i = 0; i < 8; i++) Passar(3600, 4 + i, "o teto é 1 h");
            servidor.Catalogo = Json(1, Item("um", 1));
            Passar(3600, 12, "voltou");
            Passar(3540, 12, "respondido: uma hora");
            Passar(61, 13, "relê");
            Passar(3540, 13, "o 304 também conta a hora");
            Passar(61, 14, "relê");
        });

        caso("sem-servidor", () =>
        {
            string arte = "";
            using var s = new ServicoDeEmotes(null, "nao-usa", (nome, parte) => { arte = $"{nome}:{parte}"; return [1]; });
            s.IniciarAsync().Wait();
            var smug = s.Conjunto.Achar("smug")!;
            Sim(s.Bytes(smug.Id, ParteDoEmote.P) is [1] && arte == "smug:P" && s.Pronto(smug, ParteDoEmote.Pa), "a reserva usa a arte do app");
            Sim(s.Conjunto.Menu.Count() == EmotesDaReserva.Lista.Count && !Directory.Exists("nao-usa"), "os de sempre, sem disco");
        });
    }
}

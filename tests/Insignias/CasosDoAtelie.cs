using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Streemu.Net;
using Streemu.Ui.Web;

/// <summary>O Ateliê (spec 057) na ponte e no app: leitura com tolerância, cada ação válida e inválida, relay antigo, o que não pode vazar e a paridade da lista de enfeites com o relay e a página.</summary>
static partial class CasosDaPonte
{
    const string AtelieDeTeste = """
    {"retalhos":185,
     "catalogo":[
       {"id":"capa-couro","raridade":"comum","ganho":"livre","preco":null,"tem":true},
       {"id":"capa-vitral","raridade":"rara","ganho":"sorteio","preco":180,"tem":true},
       {"id":"capa-bosque","raridade":"rara","ganho":"sorteio","preco":180,"tem":false},
       {"id":"capa-futuro","raridade":"rara","ganho":"sorteio","preco":180,"tem":true},
       {"id":"bolso-neon","raridade":"rara","ganho":"sorteio","preco":180,"tem":true},
       {"id":"pingente-lua","raridade":"rara","ganho":"sorteio","preco":180,"tem":true},
       {"id":"fonte-conto","raridade":"incomum","ganho":"sorteio","preco":80,"tem":true},
       {"id":"efeito-ouro","raridade":"incomum","ganho":"sorteio","preco":80,"tem":true},
       {"id":"placa-noite","raridade":"incomum","ganho":"sorteio","preco":80,"tem":false},
       {"id":"placa-bosque","raridade":"rara","ganho":"mandato:9","preco":80,"tem":false}
     ],
     "novos":["bolso-neon","bolso-futuro"],
     "cartas":{"mumu-shiny":{"passo":9,"liberado":2,"em_uso":1,"proximo":14,"reforco":100},"MAIUSCULO":{"passo":1,"liberado":1},"mumu-convencida":{"passo":4,"liberado":9,"em_uso":9,"proximo":null,"reforco":null}},
     "nome":{"fonte":"conto","efeito":"nenhum","placa":"placa-do-futuro"}}
    """;

    static AtelieDaConta LerAtelie() => AtelieDaConta.DoJson(JsonNode.Parse(AtelieDeTeste))!;

    static string RaizDoRepo()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "relay", "enfeites.js"))) d = d.Parent;
        return d?.FullName ?? throw new Exception("não achei a raiz do repositório (relay/enfeites.js)");
    }

    static (PerfilDaCasca Perfil, ContaDoPerfilDoCaso Conta, SalaDoCaso Sala, Ponte Ponte, List<string> Respostas) NovoAtelie(bool comAtelie = true, string? tela = "fichario")
    {
        var (perfil, conta, sala) = NovoPerfil();
        if (comAtelie) conta.Visual = conta.Visual with { Atelie = LerAtelie() };
        var respostas = new List<string>();
        var ponte = new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null, null)
        {
            TelaAtual = () => tela,
            Perfil = new FonteDePerfil(perfil.Obter, perfil.Escolher, perfil.Membros, perfil.Fichario, DefinirVisual: perfil.DefinirVisualDoFichario, FazerNoAtelie: perfil.FazerNoAtelie, Responder: respostas.Add),
        };
        perfil.Obter(); // primeira leitura (a conta de mentira responde na hora)
        return (perfil, conta, sala, ponte, respostas);
    }

    static string Pedir(Ponte p, string dados) => p.Receber(Origem + "/", Cmd("atelie.acao", dados: dados))!;

    static void RegistrarAtelie(Action<string, Action> caso)
    {
        caso("web-atelie-paridade-dos-enfeites", () =>
        {
            var raiz = RaizDoRepo();
            var app = EnfeitesConhecidos.Lugares.SelectMany(l => EnfeitesConhecidos.Do(l).Select(v => $"{l}-{v}")).ToList();
            var relay = Regex.Matches(File.ReadAllText(Path.Combine(raiz, "relay", "enfeites.js")), "\\be\\(\"((?:capa|bolso|pingente|fonte|efeito|placa)-[a-z0-9]+)\"").Select(m => m.Groups[1].Value).ToList();
            var web = Regex.Matches(File.ReadAllText(Path.Combine(raiz, "web", "src", "enfeites-catalogo.ts")), "\"((?:capa|bolso|pingente|fonte|efeito|placa)-[a-z0-9]+)\":").Select(m => m.Groups[1].Value).ToList();
            Exige(relay.Count > 50 && app.Order().SequenceEqual(relay.Order()), $"o app e o relay têm os mesmos enfeites (app {app.Count}, relay {relay.Count}): {string.Join(",", app.Except(relay).Concat(relay.Except(app)))}");
            Exige(app.Order().SequenceEqual(web.Order()), $"o app e a página têm os mesmos enfeites: {string.Join(",", app.Except(web).Concat(web.Except(app)))}");
            Exige(EnfeitesConhecidos.Do("capa")[0] == "couro" && EnfeitesConhecidos.Do("bolso")[0] == "liso" && EnfeitesConhecidos.Do("pingente")[0] == "metal" && EnfeitesConhecidos.Do("fonte")[0] == "padrao" && EnfeitesConhecidos.Do("efeito")[0] == "nenhum" && EnfeitesConhecidos.Do("placa")[0] == "nenhuma", "o primeiro de cada lugar é o padrão do relay");
        });

        caso("web-atelie-novo-na-barra", () =>
        {
            // o NOVO do item Insígnias: só com o Ateliê na conta, até a pessoa entrar em Insígnias (atelie-novidade, marcada pela página) ou já ter aberto o guia
            Exige(Ponte.AtelieEhNovidade(true, []) && Ponte.AtelieEhNovidade(true, ["fechado-zoom"]), "com Ateliê e sem as marcas");
            Exige(!Ponte.AtelieEhNovidade(false, []) && !Ponte.AtelieEhNovidade(true, ["atelie-novidade"]) && !Ponte.AtelieEhNovidade(true, ["guia-atelie"]), "sem Ateliê, ou já visto");
            var (com, _, _, _, _) = NovoAtelie();
            var (sem, _, _, _, _) = NovoAtelie(comAtelie: false);
            Exige(com.TemAtelie && !sem.TemAtelie, "a leitura da conta diz se há Ateliê");
            var vistas = new List<string>();
            var ponte = new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null, null)
            {
                TelaAtual = () => "fichario",
                Perfil = new FonteDePerfil(com.Obter, com.Escolher, com.Membros, com.Fichario, DicasVistas: () => [.. vistas], MarcarDicas: vistas.AddRange),
            };
            Exige((bool)Resp(ponte.Receber(Origem + "/", Cmd("fichario.dicas.vistas", dados: "{\"ids\":[\"atelie-novidade\"]}")))["ok"]! && vistas.SequenceEqual(["atelie-novidade"]), "a ponte aceita o id novo");
        });

        caso("web-atelie-leitura-com-tolerancia", () =>
        {
            var a = LerAtelie();
            Exige(a.Retalhos == 185 && a.Catalogo.Count == 8 && a.Catalogo.All(i => i.Id != "capa-futuro" && i.Id != "placa-bosque"), "enfeite desconhecido ou com ganho torto some");
            Exige(a.Novos.SequenceEqual(["bolso-neon"]), "novo desconhecido some");
            Exige(a.Cartas.Keys.Order().SequenceEqual(["mumu-convencida", "mumu-shiny"]) && a.Cartas["mumu-convencida"] is { Liberado: 3, EmUso: 3, Proximo: null } && a.Cartas["mumu-shiny"] is { EmUso: 1, Proximo: 14, Reforco: 100 }, "cartas com limites");
            Exige(a.Nome == new EstiloDoNome("conto"), "padrão e desconhecido somem do nome");
            Exige(AtelieDaConta.DoJson(null) == null && AtelieDaConta.DoJson(JsonNode.Parse("{}")) == null && AtelieDaConta.DoJson(JsonValue.Create("x")) == null, "sem retalhos não é o Ateliê");
            var v = VisualDoFichario.DoJson(JsonNode.Parse("{\"tipo\":\"vitral\",\"bolso\":\"neon\",\"pingente\":\"x\",\"fonte\":\"conto\"}"));
            Exige(v == new VisualDoFichario("vitral", null, null, "neon", null, "conto"), "capas e enfeites do fichário");
            var vis = VisualPublico.Parse(JsonNode.Parse("{\"est\":{\"f\":\"conto\",\"e\":\"ouro\",\"p\":\"nenhuma\"}}"));
            Exige(vis?.Estilo == new EstiloDoNome("conto", "ouro"), "o est do vis");
            Exige(VisualPublico.Parse(JsonNode.Parse("{\"est\":{\"f\":\"zzz\"}}")) == null, "est sem nada conhecido não cria visual");
            var f = Conta.FicharioDoJson((JsonObject)JsonNode.Parse("{\"insignias\":[\"mumu-shiny\"],\"acabamentos\":{\"mumu-shiny\":2,\"a\":0,\"b\":4}}")!, new JsonArray("mumu-shiny"));
            Exige(f.Acabamentos is { Count: 1 } ac && ac["mumu-shiny"] == 2, "acabamentos do amigo: só 1 a 3");
        });

        caso("web-atelie-na-pagina", () =>
        {
            var (perfil, conta, sala, ponte, _) = NovoAtelie();
            var eu = Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter")))["dados"]!;
            Exige((int)eu["atelie"]!["retalhos"]! == 185 && (int)eu["atelie"]!["cartas"]!["mumu-shiny"]!["emUso"]! == 1 && (string?)eu["eu"]!["estilo"]!["fonte"] == "conto", "o perfil leva o Ateliê e o estilo: " + eu.ToJsonString()[..200]);
            var meu = Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"eu\"}")))["dados"]!;
            Exige(meu["atelie"] != null && (int)meu["acabamentos"]!["mumu-shiny"]! == 1 && (int)meu["acabamentos"]!["mumu-convencida"]! == 3, "o fichário próprio leva o Ateliê e o que está em uso");
            conta.Fichario = conta.Fichario with { Acabamentos = new Dictionary<string, int> { ["mumu-shiny"] = 2, ["mumu-miojo"] = 3 } };
            ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}"));
            var amigo = Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")))["dados"]!;
            Exige(amigo["atelie"] == null && (int)amigo["acabamentos"]!["mumu-shiny"]! == 2 && amigo["acabamentos"]!["mumu-miojo"] == null && !amigo.ToJsonString().Contains("retalhos"), "o amigo leva só os acabamentos das que mostra: " + amigo.ToJsonString());
            sala.Pessoas = [new(AmigoId, "Lia", new VisualPublico("mumu-shiny", null, 14, null, 16, new EstiloDoNome(Placa: "noite")), true)];
            var membros = Resp(ponte.Receber(Origem + "/", Cmd("sala.membros")))["dados"]!["membros"]!.AsArray();
            Exige((string?)membros[1]!["estilo"]!["placa"] == "noite" && membros[1]!["estilo"]!["fonte"] == null, "o amigo da sala leva o estilo");
            Exige(sala.Avisos.Contains("novas:"), "o enfeite novo avisa pelo mesmo gatilho das insígnias novas: " + string.Join(";", sala.Avisos));
        });

        caso("web-atelie-relay-antigo", () =>
        {
            var (_, conta, sala, ponte, respostas) = NovoAtelie(comAtelie: false);
            var eu = Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter")))["dados"]!;
            Exige(eu["atelie"] == null && eu["eu"]!["estilo"] == null, "sem a chave, nada muda");
            ExigeErro(Pedir(ponte, "{\"acao\":\"costurar\",\"item\":\"capa-bosque\"}"), "valor_invalido");
            Exige(conta.PedidosDoAtelie.Count == 0 && respostas.Count == 0, "nada vai ao servidor");
            ExigeErro(ponte.Receber(Origem + "/", Cmd("fichario.visual.definir", dados: "{\"tipo\":\"vitral\"}")), "valor_invalido");
            ExigeErro(ponte.Receber(Origem + "/", Cmd("fichario.visual.definir", dados: "{\"bolso\":\"neon\"}")), "valor_invalido");
            Exige((bool)Resp(ponte.Receber(Origem + "/", Cmd("fichario.visual.definir", dados: "{\"tipo\":\"tecido\",\"bolso\":\"liso\"}")))["ok"]! && conta.VisuaisDoFichario[^1] == new VisualDoFichario("tecido"), "o padrão escrito vale como ausente");
        });

        caso("web-atelie-vestir-so-o-que-tem", () =>
        {
            var (_, conta, _, ponte, _) = NovoAtelie();
            var ok = Resp(ponte.Receber(Origem + "/", Cmd("fichario.visual.definir", dados: "{\"tipo\":\"vitral\",\"bolso\":\"neon\",\"pingente\":\"lua\",\"fonte\":\"conto\"}")));
            Exige((bool)ok["ok"]! && conta.VisuaisDoFichario[^1] == new VisualDoFichario("vitral", null, null, "neon", "lua", "conto") && (string?)ok["dados"]!["visual"]!["bolso"] == "neon", "o que tem, veste: " + ok.ToJsonString()[..200]);
            foreach (var ruim in new[] { "{\"tipo\":\"bosque\"}", "{\"bolso\":\"prisma\"}", "{\"pingente\":\"cristal\"}", "{\"fonte\":\"rabisco\"}" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("fichario.visual.definir", dados: ruim)), "valor_invalido");
            foreach (var torto in new[] { "{\"bolso\":\"zzz\"}", "{\"pingente\":1}", "{\"fonte\":\"../x\"}" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("fichario.visual.definir", dados: torto)), "requisicao_invalida");
        });

        caso("web-atelie-acoes", () =>
        {
            var (_, conta, sala, ponte, respostas) = NovoAtelie();
            conta.RespostaDoAtelie = new(FalhaDoVisual.Nenhuma, Atelie: LerAtelie() with { Retalhos = 5, Novos = [] });
            var validas = new (string Dados, string Corpo)[]
            {
                ("{\"acao\":\"costurar\",\"item\":\"capa-bosque\"}", "{\"acao\":\"costurar\",\"item\":\"capa-bosque\"}"),
                ("{\"acao\":\"reforcar\",\"insignia\":\"mumu-shiny\"}", "{\"acao\":\"reforcar\",\"insignia\":\"mumu-shiny\",\"passo\":9}"), // o passo é o app que põe
                ("{\"acao\":\"acabamento\",\"insignia\":\"mumu-shiny\",\"valor\":2}", "{\"acao\":\"acabamento\",\"insignia\":\"mumu-shiny\",\"valor\":2}"),
                ("{\"acao\":\"nome\",\"fonte\":\"conto\",\"efeito\":\"ouro\",\"placa\":null}", "{\"acao\":\"nome\",\"fonte\":\"conto\",\"efeito\":\"ouro\",\"placa\":null}"),
                ("{\"acao\":\"nome\",\"fonte\":\"padrao\"}", "{\"acao\":\"nome\",\"fonte\":\"padrao\",\"efeito\":null,\"placa\":null}"),
            };
            foreach (var (dados, corpo) in validas)
            {
                conta.Visual = conta.Visual with { Atelie = LerAtelie() };
                var (perfil2, conta2, sala2, ponte2, respostas2) = NovoAtelie();
                conta2.RespostaDoAtelie = conta.RespostaDoAtelie;
                sala2.Avisos.Clear();
                var r = Resp(Pedir(ponte2, dados));
                Exige((bool)r["ok"]! && (int)r["dados"]!["atelie"]!["retalhos"]! == 5 && respostas2.Count == 0, $"{dados} vale: {r.ToJsonString()[..120]}");
                Exige(conta2.PedidosDoAtelie.Single() == corpo, $"{dados}: o corpo foi {conta2.PedidosDoAtelie.Single()}");
                Exige(sala2.Avisos.Contains("eu:"), "avisa a página");
            }
            var (_, contaV, _, ponteV, _) = NovoAtelie();
            contaV.RespostaDoAtelie = new(FalhaDoVisual.Nenhuma, Atelie: LerAtelie() with { Novos = [] });
            Exige((bool)Resp(Pedir(ponteV, "{\"acao\":\"vistos\",\"itens\":[\"bolso-neon\"]}"))["ok"]! && contaV.PedidosDoAtelie.Single() == "{\"acao\":\"vistos\",\"itens\":[\"bolso-neon\"]}", "vistos");

            var (_, contaI, _, ponteI, _) = NovoAtelie();
            foreach (var torto in new[] { "{}", "{\"acao\":\"ganhar\",\"item\":\"capa-bosque\"}", "{\"acao\":\"costurar\"}", "{\"acao\":\"costurar\",\"item\":\"capa-zzz\"}", "{\"acao\":\"costurar\",\"item\":7}",
                "{\"acao\":\"reforcar\",\"insignia\":\"A B\"}", "{\"acao\":\"acabamento\",\"insignia\":\"mumu-shiny\",\"valor\":4}", "{\"acao\":\"acabamento\",\"insignia\":\"mumu-shiny\",\"valor\":\"2\"}",
                "{\"acao\":\"nome\",\"fonte\":\"zzz\"}", "{\"acao\":\"vistos\",\"itens\":[]}", "{\"acao\":\"vistos\",\"itens\":[\"bolso-neon\",\"bolso-neon\"]}", "{\"acao\":\"vistos\",\"itens\":[7]}" })
                ExigeErro(Pedir(ponteI, torto), "requisicao_invalida");
            foreach (var naoTem in new[] { "{\"acao\":\"costurar\",\"item\":\"capa-vitral\"}", "{\"acao\":\"costurar\",\"item\":\"capa-couro\"}", "{\"acao\":\"costurar\",\"item\":\"capa-aurora\"}",
                "{\"acao\":\"reforcar\",\"insignia\":\"mumu-miojo\"}", "{\"acao\":\"reforcar\",\"insignia\":\"mumu-convencida\"}", "{\"acao\":\"acabamento\",\"insignia\":\"mumu-shiny\",\"valor\":3}",
                "{\"acao\":\"nome\",\"placa\":\"noite\"}", "{\"acao\":\"vistos\",\"itens\":[\"bolso-liso\"]}" })
                ExigeErro(Pedir(ponteI, naoTem), "valor_invalido");
            Exige(contaI.PedidosDoAtelie.Count == 0, "nada disso vai ao servidor");
            var (_, _, _, ponteF, _) = NovoAtelie(tela: "inicio");
            ExigeErro(Pedir(ponteF, "{\"acao\":\"costurar\",\"item\":\"capa-bosque\"}"), "requisicao_invalida");
        });

        caso("web-atelie-sem-resposta-rele-na-hora", () =>
        {
            var (_, conta, _, ponte, _) = NovoAtelie();
            conta.RespostaDoAtelie = new(FalhaDoVisual.SemRede);
            int antes = conta.Leituras;
            var r = Resp(Pedir(ponte, "{\"acao\":\"reforcar\",\"insignia\":\"mumu-shiny\"}"));
            Exige(!(bool)r["ok"]! && (string?)r["erro"]!["frase"] == "Sem resposta do servidor. Confira antes de tentar de novo.", "a frase não promete que nada mudou: " + r.ToJsonString());
            Exige(SpinWait.SpinUntil(() => conta.Leituras == antes + 1, 5000), $"relê a conta na hora ({conta.Leituras - antes})");
            Exige(!(bool)Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter")))["dados"]!["carregando"]!, "sem voltar ao 'Lendo...'");
        });

        caso("web-atelie-resposta-depois-do-servidor", () =>
        {
            var (_, conta, _, ponte, respostas) = NovoAtelie();
            conta.AtelieEmVoo = new TaskCompletionSource<ResultadoAtelie>();
            Exige(ponte.Receber(Origem + "/", Cmd("atelie.acao", dados: "{\"acao\":\"costurar\",\"item\":\"capa-bosque\"}")) == null && respostas.Count == 0, "sem resposta enquanto o servidor não volta");
            conta.AtelieEmVoo.SetResult(new ResultadoAtelie(FalhaDoVisual.Outra, "Faltam retalhos para isso."));
            Exige(SpinWait.SpinUntil(() => respostas.Count == 1, 5000), "a resposta sai pelo Responder");
            var r = Resp(respostas[0]);
            Exige(!(bool)r["ok"]! && (string?)r["erro"]!["frase"] == "Faltam retalhos para isso." && (string?)r["re"] == "c1", "a frase do servidor: " + respostas[0]);
            // a frase com cara de IP ou chave não sai
            var (_, conta2, _, ponte2, _) = NovoAtelie();
            conta2.RespostaDoAtelie = new(FalhaDoVisual.Outra, "Erro em 10.0.0.7");
            var r2 = Pedir(ponte2, "{\"acao\":\"costurar\",\"item\":\"capa-bosque\"}");
            Exige(!r2.Contains("10.0.0.7"), r2);
        });
    }
}

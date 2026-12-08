using System.Text;
using System.Text.Json.Nodes;
using Streemu.Telemetria;
using Streemu.Ui.Web;
using Streemu.Util;

// Casos da ponte entre a página da casca e o app (spec 048, F3; app/Streemu/Ui/Web/Ponte.cs): validação do envelope, teto de 1 MiB, lista fechada, origem, o filtro de saída (IP inteiro e token
// nunca vão à página) e o pacote da interface web embutido no exe. Regra pura: nenhum caso abre navegador nem janela. A ponte de verdade, com a página no WebView2, é o --ponte-check
// (tests/StreemuInterface).
static class CasosDaPonte
{
    const string Origem = "https://interface.streemu.invalid";

    static void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }

    static Ponte Nova(List<string>? log = null, bool entregue = true, string tema = "escuro", string versao = "0.6.0") =>
        new(Origem, () => entregue, () => tema, versao, l => log?.Add(l));

    static string Cmd(string tipo = "app.iniciar", string id = "c1", string dados = "{\"interface\":\"app\",\"versaoUi\":\"t\"}", int v = 1) =>
        $"{{\"v\":{v},\"id\":\"{id}\",\"tipo\":\"{tipo}\",\"dados\":{dados}}}";

    static JsonObject Resp(string? json) => (JsonObject)JsonNode.Parse(json ?? throw new Exception("esperava uma resposta, veio nulo"))!;

    static void ExigeErro(string? json, string codigo, string re = "c1")
    {
        var r = Resp(json);
        Exige((int)r["v"]! == 1 && (string)r["re"]! == re && (bool)r["ok"]! == false, $"resposta de erro mal formada: {json}");
        Exige((string)r["erro"]!["codigo"]! == codigo, $"o código deveria ser {codigo}: {json}");
        string frase = (string)r["erro"]!["frase"]!;
        Exige(frase.Length >= 20 && frase.TrimEnd().EndsWith('.'), $"a frase do erro tem que dizer o motivo e a próxima ação: \"{frase}\"");
    }

    /// <summary>A fonte das Novidades dos casos: guarda o que a ponte mandou marcar, sem estado de verdade.</summary>
    sealed class FonteDoCaso
    {
        public IReadOnlyList<VersaoNovidade> Versoes = [];
        public IReadOnlyList<string>? VistasAgora;
        public readonly List<IReadOnlyList<string>> Marcadas = [];
        public void Marcar(IReadOnlyList<string> chaves) => Marcadas.Add(chaves.ToList());
    }

    public static void Registrar(Action<string, Action> caso)
    {
        caso("web-ponte-app-iniciar", () =>
        {
            var ponte = Nova(tema: "claro");
            var r = Resp(ponte.Receber(Origem + "/index.html", Cmd()));
            Exige((int)r["v"]! == 1 && (string)r["re"]! == "c1" && (bool)r["ok"]!, $"app.iniciar deveria responder ok com v=1 e re=c1: {r.ToJsonString()}");
            var d = r["dados"]!;
            Exige((string)d["versaoApp"]! == "0.6.0" && (int)d["versaoContrato"]! == 1 && (string)d["tema"]! == "claro", $"versão, contrato e tema: {d.ToJsonString()}");
            var cap = (JsonObject)d["capacidades"]!;
            Exige(cap.Count == Ponte.Capacidades.Count && Ponte.Capacidades.All(c => (bool?)cap[c] == true), $"todas as capacidades do app (CONTRATO 4) valem: {cap.ToJsonString()}");
            foreach (var chave in new[] { "transmitir", "audioDoJogo", "encoderDeHardware", "cinema", "arquivos", "bandeja", "atalhosGlobais", "iniciarComOWindows", "atualizacaoAutomatica",
                                          "avatarDoDiscord", "telemetriaDeHardware", "continuarAssistindoSemAba", "presetsAvancados" })
                Exige(cap.ContainsKey(chave), $"a capacidade {chave} da seção 4 do contrato faltou");
            Exige(((JsonObject)d["bloqueadas"]!).Count == 0, "no app nada fica bloqueado");
            Exige(Resp(Nova(tema: "escuro").Receber(Origem + "/", Cmd()))["dados"]!["tema"]!.ToString() == "escuro", "o tema é o de agora");
        });

        caso("web-ponte-origem", () =>
        {
            var log = new List<string>();
            var ponte = Nova(log, entregue: false);
            Exige(ponte.Receber("https://interface.streemu.invalid/", Cmd()) != null, "a origem do endereço de mentira vale");
            Exige(ponte.Receber("https://interface.streemu.invalid", Cmd()) != null, "a origem sem a barra final também");
            Exige(ponte.Receber("about:blank", Cmd()) == null && ponte.Contagem(Ponte.Motivo.OrigemErrada) == 1, "about:blank sem a página da casca entregue é origem errada (contada)");
            foreach (var errada in new[] { "https://www.streemu.com.br/", "https://interface.streemu.invalid.evil.com/x", "https://evil.com/?https://interface.streemu.invalid/", "", "data:text/html,x", "file:///c:/x.html", "http://interface.streemu.invalid/" })
                Exige(ponte.Receber(errada, Cmd()) == null, $"a origem \"{errada}\" deveria ser descartada");
            Exige(ponte.Contagem(Ponte.Motivo.OrigemErrada) == 8, $"as 8 origens erradas deveriam estar contadas, há {ponte.Contagem(Ponte.Motivo.OrigemErrada)}");
            // com a página da casca entregue, o about:blank da NavigateToString vale (o mesmo critério do ServidorDeRecursos.AceitaOrigemDaMensagem)
            var entregue = Nova(entregue: true);
            Exige(entregue.Receber("about:blank", Cmd()) != null, "about:blank vale enquanto a página entregue é a da casca");
            Exige(entregue.Receber("https://evil.com/", Cmd()) == null, "e outra origem continua descartada");
            Exige(log.Count > 0 && log.All(l => l.Contains("origem_errada") && !l.Contains("evil")), "o log leva o motivo e nunca o conteúdo nem a origem: " + string.Join(" | ", log));
        });

        caso("web-ponte-teto-de-1-mib", () =>
        {
            var ponte = Nova();
            string enchimento(int n) => new string('a', n);
            // exatamente no teto: passa
            string baseJson = "{\"v\":1,\"id\":\"c1\",\"tipo\":\"app.iniciar\",\"dados\":{\"interface\":\"app\",\"versaoUi\":\"t\"},\"x\":\"\"}";
            int sobra = Ponte.TetoDeBytes - Encoding.UTF8.GetByteCount(baseJson);
            string noTeto = baseJson.Replace("\"x\":\"\"", $"\"x\":\"{enchimento(sobra)}\"");
            Exige(Encoding.UTF8.GetByteCount(noTeto) == Ponte.TetoDeBytes && ponte.Receber(Origem + "/", noTeto) != null, "uma mensagem de exatamente 1 MiB ainda vale");
            Exige(ponte.Receber(Origem + "/", noTeto + " ") == null && ponte.Contagem(Ponte.Motivo.GrandeDemais) == 1, "1 byte a mais é descartado e contado");
            // o teto é em BYTES UTF-8, não em letras: 600 mil letras de 2 bytes passam de 1 MiB com menos de 1 M de caracteres
            string acentos = baseJson.Replace("\"x\":\"\"", $"\"x\":\"{new string('é', 600_000)}\"");
            Exige(acentos.Length < Ponte.TetoDeBytes && ponte.Receber(Origem + "/", acentos) == null && ponte.Contagem(Ponte.Motivo.GrandeDemais) == 2, "o teto conta bytes UTF-8");
        });

        caso("web-ponte-descartes", () =>
        {
            var ponte = Nova();
            Exige(ponte.Receber(Origem + "/", "{nao e json") == null && ponte.Contagem(Ponte.Motivo.JsonInvalido) == 1, "JSON inválido é descartado e contado");
            Exige(ponte.Receber(Origem + "/", "") == null && ponte.Contagem(Ponte.Motivo.JsonInvalido) == 2, "vazio é JSON inválido");
            foreach (var naoObjeto in new[] { "[]", "42", "\"texto\"", "null", "true" })
                Exige(ponte.Receber(Origem + "/", naoObjeto) == null, $"{naoObjeto} não é um objeto: descartado");
            Exige(ponte.Contagem(Ponte.Motivo.FormaInvalida) == 5, "os cinco não-objetos estão contados como forma_invalida");
            foreach (var semId in new[] { "{\"v\":1,\"tipo\":\"app.iniciar\"}", "{\"v\":1,\"id\":7,\"tipo\":\"app.iniciar\"}", "{\"v\":1,\"id\":null,\"tipo\":\"app.iniciar\"}", "{\"v\":1,\"id\":\"\",\"tipo\":\"app.iniciar\"}",
                                           "{\"v\":1,\"id\":\"" + new string('i', 129) + "\",\"tipo\":\"app.iniciar\"}" })
                Exige(ponte.Receber(Origem + "/", semId) == null, $"sem id de texto (1 a 128 letras) não há a quem responder: descartado ({semId.Length} bytes)");
            Exige(ponte.Contagem(Ponte.Motivo.FormaInvalida) == 10, "e os cinco sem id também");
            Exige(ponte.Receber(Origem + "/", Cmd(id: "192.168.0.10")) == null, "o id que carrega IP inteiro é descartado (a resposta o repetiria)");
            Exige(ponte.Receber(Origem + "/", new string('[', 100_000)) == null, "aninhamento absurdo é descartado, não derruba");
        });

        caso("web-ponte-requisicao-invalida", () =>
        {
            var ponte = Nova();
            ExigeErro(ponte.Receber(Origem + "/", "{\"id\":\"c1\",\"tipo\":\"app.iniciar\",\"dados\":{}}"), Ponte.Motivo.RequisicaoInvalida);          // sem v
            ExigeErro(ponte.Receber(Origem + "/", "{\"v\":\"1\",\"id\":\"c1\",\"tipo\":\"app.iniciar\",\"dados\":{}}"), Ponte.Motivo.RequisicaoInvalida); // v de texto
            ExigeErro(ponte.Receber(Origem + "/", "{\"v\":0,\"id\":\"c1\",\"tipo\":\"app.iniciar\",\"dados\":{}}"), Ponte.Motivo.RequisicaoInvalida);   // v abaixo de 1
            ExigeErro(ponte.Receber(Origem + "/", "{\"v\":1.5,\"id\":\"c1\",\"tipo\":\"app.iniciar\",\"dados\":{}}"), Ponte.Motivo.RequisicaoInvalida); // v fracionário
            ExigeErro(ponte.Receber(Origem + "/", "{\"v\":1,\"id\":\"c1\",\"dados\":{}}"), Ponte.Motivo.RequisicaoInvalida);                              // sem tipo
            ExigeErro(ponte.Receber(Origem + "/", "{\"v\":1,\"id\":\"c1\",\"tipo\":7,\"dados\":{}}"), Ponte.Motivo.RequisicaoInvalida);                   // tipo que não é texto
            ExigeErro(ponte.Receber(Origem + "/", "{\"v\":1,\"id\":\"c1\",\"tipo\":\"\",\"dados\":{}}"), Ponte.Motivo.RequisicaoInvalida);               // tipo vazio
            ExigeErro(ponte.Receber(Origem + "/", Cmd(dados: "[]")), Ponte.Motivo.RequisicaoInvalida);                                                    // dados que não é objeto
            ExigeErro(ponte.Receber(Origem + "/", "{\"v\":1,\"id\":\"c1\",\"tipo\":\"app.iniciar\"}"), Ponte.Motivo.RequisicaoInvalida);                  // app.iniciar sem dados
            ExigeErro(ponte.Receber(Origem + "/", Cmd(dados: "{\"interface\":\"app\"}")), Ponte.Motivo.RequisicaoInvalida);                              // sem versaoUi
            ExigeErro(ponte.Receber(Origem + "/", Cmd(dados: "{\"versaoUi\":\"t\"}")), Ponte.Motivo.RequisicaoInvalida);                                 // sem interface
            ExigeErro(ponte.Receber(Origem + "/", Cmd(dados: "{\"interface\":\"app\",\"versaoUi\":3}")), Ponte.Motivo.RequisicaoInvalida);                // versaoUi que não é texto
            ExigeErro(ponte.Receber(Origem + "/", Cmd(dados: "{\"interface\":\"outra\",\"versaoUi\":\"t\"}")), Ponte.Motivo.RequisicaoInvalida);          // interface fora de app|web
            ExigeErro(ponte.Receber(Origem + "/", Cmd(dados: "{\"interface\":\"web\",\"versaoUi\":\"t\"}")), Ponte.Motivo.RequisicaoInvalida);            // "web" é do navegador, não desta ponte
            ExigeErro(ponte.Receber(Origem + "/", Cmd(id: "outro-id", dados: "{}")), Ponte.Motivo.RequisicaoInvalida, "outro-id");                        // a resposta repete o id do pedido
            Exige(ponte.Contagem(Ponte.Motivo.RequisicaoInvalida) == 15, $"as 15 recusas estão contadas, há {ponte.Contagem(Ponte.Motivo.RequisicaoInvalida)}");
        });

        caso("web-ponte-versao-e-lista-fechada", () =>
        {
            var ponte = Nova();
            ExigeErro(ponte.Receber(Origem + "/", Cmd(v: 2)), Ponte.Motivo.VersaoNaoSuportada);
            ExigeErro(ponte.Receber(Origem + "/", Cmd(tipo: "coisa.desconhecida", v: 9)), Ponte.Motivo.VersaoNaoSuportada); // a versão vem antes do tipo
            foreach (var fora in new[] { "coisa.desconhecida", "conta.estado", "novidades.apagar", "live.transmitir", "app.tema", "App.Iniciar", "app.iniciar ", "config.definir" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd(tipo: fora)), Ponte.Motivo.ComandoDesconhecido);
            Exige(ponte.Contagem(Ponte.Motivo.ComandoDesconhecido) == 8 && ponte.Contagem(Ponte.Motivo.VersaoNaoSuportada) == 2, "as recusas estão contadas por motivo");
            Exige(Resp(ponte.Receber(Origem + "/", Cmd(v: 1)))["ok"]!.GetValue<bool>(), "e o comando da lista passa");
        });

        // ---- a tela Novidades (F5): novidades.obter e novidades.vistas, com a fonte injetada (nenhuma janela, nenhum navegador)

        static (Ponte Ponte, FonteDoCaso Fonte) ComNovidades(IReadOnlyList<string>? vistas, string? detalhe = null)
        {
            var fonte = new FonteDoCaso { VistasAgora = vistas };
            var itemA = new ItemNovidade("Novo", "Titulo A", detalhe ?? "Detalhe de A.", Novidades.Chave("Titulo A"));
            var itemB = new ItemNovidade("Correções", "Titulo B", "", Novidades.Chave("Titulo B"));
            fonte.Versoes =
            [
                new VersaoNovidade("", null, "", false, true, [itemA]),
                new VersaoNovidade("0.6.0", new DateOnly(2026, 12, 1), "Um resumo.", true, false, [itemB]),
            ];
            var ponte = new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { }, new FonteDeNovidades(() => fonte.Versoes, () => fonte.VistasAgora, fonte.Marcar));
            return (ponte, fonte);
        }

        caso("web-ponte-novidades-obter", () =>
        {
            var (ponte, fonte) = ComNovidades(["abc"]);
            var r = Resp(ponte.Receber(Origem + "/", Cmd("novidades.obter", dados: "{}")));
            Exige((bool)r["ok"]! && (string)r["re"]! == "c1", $"novidades.obter deveria responder ok: {r.ToJsonString()}");
            var d = (JsonObject)r["dados"]!;
            Exige((string)d["versaoInstalada"]! == "0.6.0", "a versão instalada é a do app");
            var versoes = (JsonArray)d["versoes"]!;
            Exige(versoes.Count == 2, "as duas versões, na ordem da tela");
            var v0 = (JsonObject)versoes[0]!;
            Exige((string)v0["rotulo"]! == "Não lançado" && v0["data"] is null && (string)v0["resumo"]! == "" && (bool)v0["obrigatoria"]! == false, $"o 'Não lançado' vira rótulo, sem data: {v0.ToJsonString()}");
            var v1 = (JsonObject)versoes[1]!;
            Exige((string)v1["rotulo"]! == "0.6.0" && (string)v1["data"]! == "2026-12-01" && (string)v1["resumo"]! == "Um resumo." && (bool)v1["obrigatoria"]! == true, $"versão com data AAAA-MM-DD: {v1.ToJsonString()}");
            var item = (JsonObject)((JsonArray)v0["itens"]!)[0]!;
            Exige(item.Count == 4 && (string)item["grupo"]! == "Novo" && (string)item["titulo"]! == "Titulo A" && (string)item["detalhe"]! == "Detalhe de A." && (string)item["chave"]! == Novidades.Chave("Titulo A"), $"item com grupo, titulo, detalhe e chave: {item.ToJsonString()}");
            Exige(((JsonArray)d["vistas"]!).Select(x => (string)x!).SequenceEqual(["abc"]), "as vistas são as do app");
            // primeira vez: vistas nulo (o literal null no JSON, não ausente)
            var (primeira, _) = ComNovidades(null);
            var dp = (JsonObject)Resp(primeira.Receber(Origem + "/", Cmd("novidades.obter", dados: "{}")))["dados"]!;
            Exige(dp.ContainsKey("vistas") && dp["vistas"] is null, "primeira vez: vistas é null");
            // dados ausentes também valem (o pedido não tem entrada)
            Exige((bool)Resp(ponte.Receber(Origem + "/", "{\"v\":1,\"id\":\"c9\",\"tipo\":\"novidades.obter\"}"))["ok"]!, "sem dados também responde");
            Exige(fonte.Marcadas.Count == 0, "obter nunca marca nada");
        });

        caso("web-ponte-novidades-vistas", () =>
        {
            string kA = Novidades.Chave("Titulo A"), kB = Novidades.Chave("Titulo B");
            var (ponte, fonte) = ComNovidades(["velha"]);
            var r = Resp(ponte.Receber(Origem + "/", Cmd("novidades.vistas", dados: $"{{\"chaves\":[\"{kA}\"]}}")));
            Exige((bool)r["ok"]! && ((JsonObject)r["dados"]!).Count == 0, $"novidades.vistas válida responde {{}}: {r.ToJsonString()}");
            Exige(fonte.Marcadas.Count == 1 && fonte.Marcadas[0].SequenceEqual([kA]), "marcou só a chave dada");
            Exige((bool)Resp(ponte.Receber(Origem + "/", Cmd("novidades.vistas", dados: $"{{\"chaves\":[\"{kA}\",\"{kB}\",\"{kA}\"]}}")))["ok"]!, "duas chaves (uma repetida) valem");
            Exige((bool)Resp(ponte.Receber(Origem + "/", Cmd("novidades.vistas", dados: "{\"chaves\":[]}")))["ok"]!, "lista vazia vale e não marca nada novo");
            // inválidas: nada é marcado (a lista inteira é recusada)
            int marcadas = fonte.Marcadas.Count;
            foreach (var ruim in new[]
            {
                "{}", "{\"chaves\":\"x\"}", "{\"chaves\":null}", "{\"chaves\":{}}", "{\"chaves\":[1]}", "{\"chaves\":[null]}", "{\"chaves\":[\"\"]}",
                $"{{\"chaves\":[\"{kA}\",\"naoexiste\"]}}",                       // uma desconhecida derruba a lista
                $"{{\"chaves\":[\"{new string('a', 65)}\"]}}",                   // grande demais
                "{\"outro\":[]}",
            })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("novidades.vistas", dados: ruim)), Ponte.Motivo.RequisicaoInvalida);
            ExigeErro(ponte.Receber(Origem + "/", Cmd("novidades.vistas", dados: "[]")), Ponte.Motivo.RequisicaoInvalida); // dados que não é objeto
            Exige(fonte.Marcadas.Count == marcadas, "nenhuma chamada inválida pode marcar algo");
            // teto de quantidade: 401 chaves são recusadas antes de olhar uma a uma
            string muitas = string.Join(",", Enumerable.Repeat($"\"{kA}\"", Novidades.TetoDeVistas + 1));
            ExigeErro(ponte.Receber(Origem + "/", Cmd("novidades.vistas", dados: $"{{\"chaves\":[{muitas}]}}")), Ponte.Motivo.RequisicaoInvalida);
            string noTeto = string.Join(",", Enumerable.Repeat($"\"{kA}\"", Novidades.TetoDeVistas));
            Exige((bool)Resp(ponte.Receber(Origem + "/", Cmd("novidades.vistas", dados: $"{{\"chaves\":[{noTeto}]}}")))["ok"]!, "exatamente o teto ainda vale");
        });

        caso("web-ponte-novidades-sem-fonte-e-filtro", () =>
        {
            // sem a fonte (a tela não está ligada) os comandos continuam desconhecidos
            var sem = Nova();
            ExigeErro(sem.Receber(Origem + "/", Cmd("novidades.obter", dados: "{}")), Ponte.Motivo.ComandoDesconhecido);
            ExigeErro(sem.Receber(Origem + "/", Cmd("novidades.vistas", dados: "{\"chaves\":[]}")), Ponte.Motivo.ComandoDesconhecido);
            // o texto das novidades passa pelo filtro de saída: IP inteiro ou token numa novidade troca a resposta por um erro (e nunca sai)
            var (suja, _) = ComNovidades([], detalhe: "Servidor em 192.168.0.10 ou sa1.eyJjIjoiYy0xMjM0In0.abc");
            string? saida = suja.Receber(Origem + "/", Cmd("novidades.obter", dados: "{}"));
            ExigeErro(saida, Ponte.Motivo.DadoRecusado);
            Exige(!saida!.Contains("192.168") && !saida.Contains("sa1."), "a resposta de erro não leva o dado");
            // o NOVIDADES.md de verdade (embutido no exe) passa pelo filtro: nenhuma novidade real pode ser barrada como se fosse segredo
            var real = new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { }, new FonteDeNovidades(() => Novidades.Embutidas(), () => [], _ => { }));
            var rr = Resp(real.Receber(Origem + "/", Cmd("novidades.obter", dados: "{}")));
            Exige((bool)rr["ok"]! && ((JsonArray)rr["dados"]!["versoes"]!).Count == Novidades.Embutidas().Count, $"as novidades reais saem inteiras: {(rr["ok"]!.GetValue<bool>() ? "ok" : rr.ToJsonString()[..Math.Min(200, rr.ToJsonString().Length)])}");
        });

        caso("web-ponte-log-sem-conteudo", () =>
        {
            var log = new List<string>();
            var ponte = Nova(log);
            ponte.Receber(Origem + "/", Cmd(tipo: "segredo-do-pedido-123"));
            ponte.Receber(Origem + "/", "{\"v\":1,\"id\":\"c1\",\"tipo\":\"app.iniciar\",\"dados\":{\"interface\":\"senha-hunter2\"}}");
            ponte.Receber(Origem + "/", "isto nao e json: senha-hunter2");
            Exige(log.Count == 3 && log.All(l => l.StartsWith("Interface web:")), "uma linha por recusa: " + string.Join(" | ", log));
            Exige(!log.Any(l => l.Contains("segredo-do-pedido-123") || l.Contains("hunter2")), "o log nunca leva o conteúdo da mensagem");
            Exige(log[0].Contains("comando_desconhecido") && log[1].Contains("requisicao_invalida") && log[2].Contains("json_invalido"), "cada linha traz o motivo da lista fechada");
            // uma página em laço não enche o log: as 5 primeiras e uma a cada 100
            var laco = new List<string>();
            var p2 = Nova(laco);
            for (int i = 0; i < 1000; i++) p2.Receber(Origem + "/", "{quebrado");
            Exige(p2.Contagem(Ponte.Motivo.JsonInvalido) == 1000 && laco.Count == 5 + 10, $"1000 descartes deveriam gerar 15 linhas, geraram {laco.Count}");
        });

        caso("web-ponte-filtro-de-saida", () =>
        {
            // a resposta que levaria IP inteiro, token da conta, Bearer ou JWT é trocada por um erro e nunca sai
            string jwt = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjMifQ.c2lnbmF0dXJl";
            foreach (var (nome, sujo) in new[] { ("ip", "build 192.168.0.10"), ("ip-publico", "203.0.113.7"), ("sa1", "sa1.eyJjIjoiYy0xMjM0In0.abc"), ("st1", "st1.abcDEF123"), ("bearer", "Bearer abc.def-123"), ("jwt", jwt) })
            {
                var log = new List<string>();
                var ponte = Nova(log, versao: sujo);
                string? saida = ponte.Receber(Origem + "/", Cmd());
                ExigeErro(saida, Ponte.Motivo.DadoRecusado);
                Exige(!Ponte.TemDadoSensivel(saida!), $"[{nome}] a troca não pode levar o dado");
                Exige(!saida!.Contains(sujo) && !log.Any(l => l.Contains(sujo)), $"[{nome}] nem a resposta nem o log levam o dado");
                Exige(ponte.Contagem(Ponte.Motivo.DadoRecusado) == 1 && log.Any(l => l.Contains("dado_recusado")), $"[{nome}] a recusa é contada e registrada");
            }
            // tema com dado: o mesmo caminho (todo campo da resposta passa pelo filtro, não só a versão)
            ExigeErro(Nova(tema: "10.1.2.3").Receber(Origem + "/", Cmd()), Ponte.Motivo.DadoRecusado);
            // versão de driver e número de versão não são IP
            Exige(Resp(Nova(versao: "32.0.16.1742").Receber(Origem + "/", Cmd()))["ok"]!.GetValue<bool>(), "uma versão de 4 partes não é IPv4");
            Exige(Resp(Nova(versao: "0.6.0").Receber(Origem + "/", Cmd()))["ok"]!.GetValue<bool>(), "a versão do app passa");
        });

        caso("web-ponte-eventos", () =>
        {
            var log = new List<string>();
            var ponte = Nova(log, tema: "claro");
            var e = Resp(ponte.EventoDeTema());
            Exige((int)e["v"]! == 1 && (string)e["tipo"]! == "app.tema" && (string)e["dados"]!["nome"]! == "claro" && !e.ContainsKey("re") && !e.ContainsKey("id"), $"evento app.tema: {e.ToJsonString()}");
            Exige(ponte.Evento("conta.mudou", new JsonObject()) == null && ponte.Contagem(Ponte.Motivo.EventoDesconhecido) == 1, "evento fora da lista fechada não sai");
            var aberta = Resp(ponte.Evento(Ponte.EventoNovidadesAberta, new JsonObject()));
            Exige((string)aberta["tipo"]! == "novidades.aberta" && ((JsonObject)aberta["dados"]!).Count == 0 && !aberta.ContainsKey("re"), $"evento novidades.aberta (F5): {aberta.ToJsonString()}");
            Exige(ponte.Evento("app.tema", new JsonObject { ["nome"] = "10.0.0.7" }) == null && ponte.Contagem(Ponte.Motivo.DadoRecusado) == 1, "evento com IP inteiro é suprimido e contado");
            Exige(ponte.Evento("app.tema", new JsonObject { ["nome"] = "Bearer aaaa.bbbb" }) == null, "evento com Bearer é suprimido");
            Exige(!log.Any(l => l.Contains("10.0.0.7") || l.Contains("aaaa")), "o log do evento suprimido não leva o dado");
        });

        // o filtro da saída copia as regras da Higiene (de propósito, para não mexer em Telemetria/): esta é a trava para uma não andar sem a outra
        caso("web-ponte-filtro-igual-a-higiene", () =>
        {
            foreach (var texto in new[]
            {
                "192.168.0.1", "ip 203.0.113.9 fim", "127.0.0.1", "32.0.16.1742", "0.6.0", "10.0.0.x", "1.2.3", "sa1.abc.def", "st1.xyz_-9", "sa1", "Bearer abc.def", "bearer   zzzz", "Bearer",
                "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjMifQ.c2lnbmF0dXJl", "eyJabc.def", "texto qualquer sem nada", "{\"nome\":\"escuro\"}", "v1.2.3.4.5",
            })
                Exige(Ponte.TemDadoSensivel(texto) == (Higiene.Limpar(texto) != texto), $"o filtro da ponte e a Higiene discordam em \"{texto}\"");
        });

        caso("web-ponte-pacote-embutido", () =>
        {
            var asm = typeof(Ponte).Assembly;
            foreach (var recurso in new[] { "Streemu.Web.index.html", "Streemu.Web.dist/principal.js", "Streemu.Web.dist/principal.css" })
                Exige(asm.GetManifestResourceNames().Contains(recurso), $"o recurso {recurso} não está embutido no exe (o target StreemuWeb do Streemu.csproj roda o npm run build; veja se a pasta web/ existe)");
            var html = Encoding.UTF8.GetString(RecursosWeb.Ler("index.html") ?? throw new Exception("RecursosWeb.Ler(index.html) veio nulo"));
            Exige(html.Contains("id=\"raiz\"") && html.Contains("/dist/principal.js"), "o index.html embutido é o de web/public");
            Exige((RecursosWeb.Ler("dist/principal.js")?.Length ?? 0) > 500, "o principal.js embutido tem corpo");
            Exige((RecursosWeb.Ler("dist/principal.css")?.Length ?? 0) > 100, "o principal.css embutido tem corpo");
            // lista fechada: o caminho vem da página
            foreach (var fora in new[] { "", "dist/", "dist/principal.js.map", "../Streemu.exe", "dist\\principal.js", "index.html/", "Index.html", "Streemu.Web.index.html" })
                Exige(RecursosWeb.Ler(fora) == null, $"o caminho \"{fora}\" não está na lista fechada");
            Exige(RecursosWeb.Caminhos.Count() == 3, "a lista fechada tem três caminhos");
            // a página da casca é o mesmo index.html com o raiz marcado (a NavigateToString não tem query string; sem a marca apareceriam as abas de celular em janela estreita)
            string pagina = RecursosWeb.PaginaDaCasca();
            Exige(pagina.Contains("<html data-casca=\"app\" lang=\"pt-BR\">") && pagina.Replace(" data-casca=\"app\"", "") == html, "PaginaDaCasca = index.html + data-casca=app no <html>, nada mais");
            // com o tema do app a página já sai no tema certo (sem piscar escuro no tema claro); valor fora da lista é ignorado
            string clara = RecursosWeb.PaginaDaCasca("claro");
            Exige(clara.Contains("<html data-casca=\"app\" data-tema=\"claro\" lang=\"pt-BR\">") && clara.Replace(" data-tema=\"claro\"", "") == pagina, "PaginaDaCasca(\"claro\") = a página da casca + data-tema no <html>");
            Exige(RecursosWeb.PaginaDaCasca("escuro").Contains("data-tema=\"escuro\"") && RecursosWeb.PaginaDaCasca("x\" onload=\"y") == pagina, "tema fora da lista não entra no HTML");
            Exige(html.IndexOf("data-casca", StringComparison.Ordinal) < 0, "o index.html do pacote não traz a marca (ela é só da casca do app; no navegador não vale)");
            // e depois do servidor trocar os caminhos pelo endereço de mentira a marca continua no raiz
            var servidor = new ServidorDeRecursos("interface.streemu.invalid", "", _ => null, _ => "");
            Exige(servidor.PaginaComEndereco(pagina).Contains("data-casca=\"app\""), "a marca sobrevive à troca de endereços");
        });
    }
}

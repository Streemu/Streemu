using System.Text;
using System.Text.Json.Nodes;
using Streemu.Net;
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

    /// <summary>A fonte das Configurações dos casos: guarda o que a ponte mandou gravar e abrir, sem estado de verdade.</summary>
    sealed class FonteDeConfigDoCaso
    {
        public Dictionary<string, object> Valores = new() { ["dicasDeUso"] = true };
        public Dictionary<string, string> Bloqueadas = new();
        public readonly List<(string Chave, bool Valor)> Definidas = [];
        public readonly List<string> Abertas = [];
        public readonly List<string> Telas = [];
        public readonly List<(string Pagina, int? Ms)> Categorias = [];
        public void Categoria(string pagina, int? ms) => Categorias.Add((pagina, ms));
        public bool Definir(string chave, bool valor) { Definidas.Add((chave, valor)); return valor; }
        public void Abrir(string categoria) => Abertas.Add(categoria);
        public void AbrirTela(string tela) => Telas.Add(tela);
    }

/// <summary>A fonte do Diagnóstico dos casos (F9): devolve o estado que o caso montou e guarda o que a ponte mandou mudar e abrir, sem estado de verdade.</summary>
    sealed class FonteDeDiagnosticoDoCaso
    {
        public DiagnosticoParaAPagina Estado = new("ligado", "ok", new DateTime(2026, 12, 8, 13, 5, 0, DateTimeKind.Utc), false, "Ctrl+Alt+B",
            [new EnvioParaAPagina("a1b2c3d4e5f6", new DateTime(2026, 12, 8, 1, 40, 0, DateTimeKind.Utc), "marcou", true, 3, 842)]);
        public readonly List<string> Modos = [];
        public readonly List<string> Acoes = [];
        public DiagnosticoParaAPagina Obter() => Estado;
        public string DefinirModo(string modo) { Modos.Add(modo); Estado = Estado with { Modo = modo }; return modo; }
        public bool Falha; // a fonte diz que não fez (copiar falhou ou o pedido foi descartado)
        public bool Acao(string acao) { Acoes.Add(acao); return !Falha; }
    }

    static (Ponte Ponte, FonteDeDiagnosticoDoCaso Fonte) ComDiag(DiagnosticoParaAPagina? estado = null, Func<string?>? tela = null)
    {
        var f = new FonteDeDiagnosticoDoCaso();
        if (estado != null) f.Estado = estado;
        var ponte = new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null, null) { TelaAtual = tela ?? (() => "configuracoes"), Diagnostico = new FonteDeDiagnostico(f.Obter, f.DefinirModo, f.Acao) };
        return (ponte, f);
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
            foreach (var fora in new[] { "coisa.desconhecida", "conta.estado", "novidades.apagar", "live.transmitir", "app.tema", "App.Iniciar", "app.iniciar ", "config.definir", "diag.obter", "diag.definirModo", "diag.acao" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd(tipo: fora)), Ponte.Motivo.ComandoDesconhecido);
            Exige(ponte.Contagem(Ponte.Motivo.ComandoDesconhecido) == 11 && ponte.Contagem(Ponte.Motivo.VersaoNaoSuportada) == 2, "as recusas estão contadas por motivo");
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

        // ---- as Configurações (F6): config.obter, config.definir (só as três da F6b), config.abrirNoApp e tela.abrir, com a fonte injetada (nenhuma janela, nenhum navegador)

        static (Ponte Ponte, FonteDeConfigDoCaso Fonte) ComConfig(Dictionary<string, object>? valores = null, Dictionary<string, string>? bloqueadas = null, Func<string?>? tela = null)
        {
            var f = new FonteDeConfigDoCaso();
            if (valores != null) f.Valores = valores;
            if (bloqueadas != null) f.Bloqueadas = bloqueadas;
            var ponte = new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null, new FonteDeConfig(() => f.Valores, () => f.Bloqueadas, f.Definir, f.Abrir, f.AbrirTela, f.Categoria)) { TelaAtual = tela };
            return (ponte, f);
        }

        caso("web-ponte-config-obter", () =>
        {
            var (ponte, _) = ComConfig(new Dictionary<string, object>
            {
                ["dicasDeUso"] = true, ["animacoesLeves"] = false, ["avisosDesligados"] = true, ["canalAtualizacao"] = "stable", ["decodificarNaPlaca"] = true,
                ["ContaSegredoProtegido"] = "nao-pode-sair", ["relayUrl"] = "https://nao-pode-sair.example", ["numero"] = 42, // fora da lista fechada, ou de tipo que a tela não usa: a ponte não deixa sair
            }, new Dictionary<string, string> { ["animacoesLeves"] = "Disponível só para quem recebeu a liberação das insígnias.", ["tokenQualquer"] = "fora" });
            string? saida = ponte.Receber(Origem + "/", Cmd("config.obter", dados: "{}"));
            var r = Resp(saida);
            Exige((bool)r["ok"]! && (string)r["re"]! == "c1" && (int)r["v"]! == 1, $"config.obter deveria responder ok: {saida}");
            var valores = (JsonObject)r["dados"]!["valores"]!;
            Exige((bool)valores["dicasDeUso"]! && !(bool)valores["animacoesLeves"]! && (bool)valores["avisosDesligados"]! && (string)valores["canalAtualizacao"]! == "stable" && (bool)valores["decodificarNaPlaca"]!, $"valores com o tipo certo: {valores.ToJsonString()}");
            Exige(valores.Count == 5 && !saida!.Contains("nao-pode-sair") && !saida.Contains("ContaSegredoProtegido") && !saida.Contains("42"), $"só as chaves da lista fechada saem: {valores.ToJsonString()}");
            var bloqueadas = (JsonObject)r["dados"]!["bloqueadas"]!;
            Exige(bloqueadas.Count == 1 && ((string)bloqueadas["animacoesLeves"]!).Contains("liberação"), $"bloqueadas só com chave da lista e com o motivo: {bloqueadas.ToJsonString()}");
            Exige((bool)Resp(ponte.Receber(Origem + "/", "{\"v\":1,\"id\":\"c2\",\"tipo\":\"config.obter\"}"))["ok"]!, "sem dados também responde");
            // a lista fechada tem as chaves que a tela usa e nenhuma do que o AppState guarda em segredo
            Exige(ConfigDaPonte.Chaves.SequenceEqual(["dicasDeUso", "animacoesLeves", "avisosDesligados", "liveBadgeHidden", "openMyLiveOnStart", "somNaLiveDesligado", "ofertaFpsSobreOJogoDesligada", "fpsSegueCapturaDesligado", "decodificarNaPlaca", "canalAtualizacao", "iniciarComWindows", "soQuandoMarcarSerie"]),
                "a lista fechada é só o que a tela usa: nenhuma chave de segredo, endereço ou id do AppState");
            Exige(ConfigDaPonte.Editaveis.OrderBy(c => c).SequenceEqual(["animacoesLeves", "avisosDesligados", "dicasDeUso", "soQuandoMarcarSerie"]) && ConfigDaPonte.Editaveis.All(ConfigDaPonte.Chaves.Contains), "só quatro chaves editam (as três da F6b e a da série da live, F9), e as quatro estão na lista de leitura");
        });

        caso("web-ponte-config-definir", () =>
        {
            var (ponte, fonte) = ComConfig();
            // válido: chama o gravador comum com a chave e o valor, devolve o que ficou
            var r = Resp(ponte.Receber(Origem + "/", Cmd("config.definir", dados: "{\"chave\":\"dicasDeUso\",\"valor\":false}")));
            Exige((bool)r["ok"]! && !(bool)r["dados"]!["valor"]! && ((JsonObject)r["dados"]!).Count == 1, $"config.definir válido responde {{ valor }}: {r.ToJsonString()}");
            Exige(fonte.Definidas.SequenceEqual([("dicasDeUso", false)]), "chamou o gravador uma vez com a chave e o valor");
            Exige((bool)Resp(ponte.Receber(Origem + "/", Cmd("config.definir", dados: "{\"chave\":\"avisosDesligados\",\"valor\":true}")))["dados"]!["valor"]!, "avisosDesligados também");
            Exige((bool)Resp(ponte.Receber(Origem + "/", Cmd("config.definir", dados: "{\"chave\":\"animacoesLeves\",\"valor\":true}")))["ok"]!, "animacoesLeves também (sem bloqueio)");
            Exige(fonte.Definidas.Count == 3, "três chamadas válidas");
            // chave fora da lista, ou na lista mas só de leitura: chave_desconhecida e NADA muda (nenhuma chamada ao gravador)
            foreach (var chave in new[] { "liveBadgeHidden", "canalAtualizacao", "iniciarComWindows", "decodificarNaPlaca", "contaSegredoProtegido", "ContaSegredoProtegido", "relayUrl", "DicasDeUso", "x", "temaClaro", "interfaceScale" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("config.definir", dados: $"{{\"chave\":\"{chave}\",\"valor\":true}}")), Ponte.Motivo.ChaveDesconhecida);
            // valor de tipo errado numa chave editável: valor_invalido
            foreach (var valor in new[] { "\"true\"", "1", "0", "null", "{}", "[]", "\"\"", "1.5" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("config.definir", dados: $"{{\"chave\":\"dicasDeUso\",\"valor\":{valor}}}")), Ponte.Motivo.ValorInvalido);
            // pedido fora do formato: requisicao_invalida
            foreach (var ruim in new[] { "{}", "{\"chave\":\"dicasDeUso\"}", "{\"valor\":true}", "{\"chave\":7,\"valor\":true}", "{\"chave\":null,\"valor\":true}", "{\"chave\":\"\",\"valor\":true}", $"{{\"chave\":\"{new string('a', 65)}\",\"valor\":true}}" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("config.definir", dados: ruim)), Ponte.Motivo.RequisicaoInvalida);
            ExigeErro(ponte.Receber(Origem + "/", Cmd("config.definir", dados: "[]")), Ponte.Motivo.RequisicaoInvalida); // dados que não é objeto
            ExigeErro(ponte.Receber(Origem + "/", "{\"v\":1,\"id\":\"c1\",\"tipo\":\"config.definir\"}"), Ponte.Motivo.RequisicaoInvalida); // sem dados
            Exige(fonte.Definidas.Count == 3, "nenhum pedido inválido pode ter chamado o gravador");
            // bloqueada nesta conta (animacoesLeves sem a liberação): chave_desconhecida com frase, nada muda
            var (bloqueada, f2) = ComConfig(bloqueadas: new Dictionary<string, string> { ["animacoesLeves"] = "sem liberação" });
            ExigeErro(bloqueada.Receber(Origem + "/", Cmd("config.definir", dados: "{\"chave\":\"animacoesLeves\",\"valor\":true}")), Ponte.Motivo.ChaveDesconhecida);
            Exige(f2.Definidas.Count == 0, "chave bloqueada não grava");
            Exige((bool)Resp(bloqueada.Receber(Origem + "/", Cmd("config.definir", dados: "{\"chave\":\"dicasDeUso\",\"valor\":true}")))["ok"]!, "as outras seguem valendo");
        });

        caso("web-ponte-config-abrir-e-tela", () =>
        {
            var (ponte, fonte) = ComConfig();
            foreach (var categoria in ConfigDaPonte.Categorias)
                Exige((bool)Resp(ponte.Receber(Origem + "/", Cmd("config.abrirNoApp", dados: $"{{\"categoria\":\"{categoria}\"}}")))["ok"]!, $"a categoria {categoria} da lista fechada abre");
            Exige(fonte.Abertas.SequenceEqual(["perfil", "aparencia", "live", "assistir", "avisos", "sistema", "firewall", "diagnostico"]), "as oito categorias, na ordem, e a Conexão não é uma delas: " + string.Join(",", fonte.Abertas));
            foreach (var ruim in new[] { "{}", "{\"categoria\":\"conexao\"}", "{\"categoria\":\"Perfil\"}", "{\"categoria\":3}", "{\"categoria\":null}", "{\"categoria\":\"\"}", "{\"categoria\":\"../x\"}" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("config.abrirNoApp", dados: ruim)), Ponte.Motivo.RequisicaoInvalida);
            Exige(fonte.Abertas.Count == 8, "categoria fora da lista não abre nada");
            Exige((bool)Resp(ponte.Receber(Origem + "/", Cmd("tela.abrir", dados: "{\"tela\":\"novidades\"}")))["ok"]!, "tela.abrir novidades");
            Exige(fonte.Telas.SequenceEqual(["novidades"]), "levou à tela Novidades");
            foreach (var ruim in new[] { "{}", "{\"tela\":\"configuracoes\"}", "{\"tela\":\"inicio\"}", "{\"tela\":1}", "{\"tela\":null}", "{\"tela\":\"\"}" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("tela.abrir", dados: ruim)), Ponte.Motivo.RequisicaoInvalida);
            Exige(fonte.Telas.Count == 1, "tela fora da lista não abre nada");
        });

        caso("web-ponte-config-categoria", () =>
        {
            var (ponte, fonte) = ComConfig(tela: () => "configuracoes");
            // as sete abas da web entram na lista fechada, sem o firewall, e cada uma tem um nome de telemetria (avisos vira notificacoes, live é valor novo)
            Exige(UiSinais.PaginasWeb.SequenceEqual(["perfil", "aparencia", "live", "assistir", "avisos", "sistema", "diagnostico"]), "as sete abas da web");
            Exige(UiSinais.PaginasWeb.SequenceEqual(ConfigDaPonte.Categorias.Where(c => c != "firewall")), "a lista das abas é a das categorias sem o firewall");
            foreach (var aba in UiSinais.PaginasWeb)
            {
                var r = Resp(ponte.Receber(Origem + "/", Cmd("config.categoria", dados: $"{{\"pagina\":\"{aba}\",\"ms\":12}}")));
                Exige((bool)r["ok"]! && r["dados"]!.ToJsonString() == "{}", $"a aba {aba} é aceita e responde {{}}: {r.ToJsonString()}");
            }
            Exige(fonte.Categorias.Select(c => c.Pagina).SequenceEqual(UiSinais.PaginasWeb) && fonte.Categorias.All(c => c.Ms == 12), "a fonte recebeu as sete abas com o tempo");
            Exige(UiSinais.NomeDaPaginaWeb("avisos") == "notificacoes" && UiSinais.NomeDaPaginaWeb("live") == "live" && UiSinais.NomeDaPaginaWeb("aparencia") == "aparencia", "o nome de telemetria de cada aba");
            Exige(UiSinais.PaginasWeb.All(a => UiSinais.NomeDaPaginaWeb(a) != "outra") && UiSinais.NomeDaPaginaWeb("firewall") == "outra", "toda aba tem nome; o resto vira outra");
            // limites de ms: 0 e 60000 valem; decimal arredonda
            foreach (var ms in new[] { "0", "60000", "0.4", "59999.9", "10000" })
                Exige((bool)Resp(ponte.Receber(Origem + "/", Cmd("config.categoria", dados: $"{{\"pagina\":\"perfil\",\"ms\":{ms}}}")))["ok"]!, $"ms {ms} vale");
            Exige(fonte.Categorias.Skip(7).Select(c => c.Ms).SequenceEqual([0, 60000, 0, 60000, 10000]), "ms inteiro e arredondado: " + string.Join(",", fonte.Categorias.Skip(7).Select(c => c.Ms)));
            // sem ms (a abertura): aceito, a fonte recebe só a página
            var semMs = Resp(ponte.Receber(Origem + "/", Cmd("config.categoria", dados: "{\"pagina\":\"live\"}")));
            Exige((bool)semMs["ok"]! && semMs["dados"]!.ToJsonString() == "{}", "sem ms também é aceito");
            Exige(fonte.Categorias[^1] == ("live", null), "sem ms a fonte recebe ms nulo");
            int aceitas = fonte.Categorias.Count;
            // página fora da lista, de outro tipo ou vazia: recusada sem eco do texto e sem efeito
            string longo = new string('x', 5000);
            foreach (var pagina in new[] { "\" perfil\"", "\"Perfil\"", "\"firewall\"", "\"Aparência\"", "\"conexao\"", "\"notificacoes\"", "\"\"", $"\"{longo}\"", "\"192.168.0.10\"", "\"sa1.eyJjIjoiYy0xMjM0In0.abc\"", "7", "null", "true", "{}", "[]" })
            {
                string? saida = ponte.Receber(Origem + "/", Cmd("config.categoria", dados: $"{{\"pagina\":{pagina},\"ms\":5}}"));
                ExigeErro(saida, Ponte.Motivo.RequisicaoInvalida);
                Exige(!saida!.Contains("xxxx") && !saida.Contains("192.168") && !saida.Contains("sa1.") && !saida.Contains("firewall") && !saida.Contains("Aparência") && saida.Length < 400, $"a recusa não repete o texto recebido: {saida}");
            }
            // ms fora de 0..60000 ou que não é número
            foreach (var ms in new[] { "-1", "-0.5", "60000.1", "60001", "1e9", "1e999", "\"5\"", "null", "true", "{}", "[]", "\"NaN\"" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("config.categoria", dados: $"{{\"pagina\":\"sistema\",\"ms\":{ms}}}")), Ponte.Motivo.RequisicaoInvalida);
            // sem dados, dados que não é objeto, ou faltando um campo
            ExigeErro(ponte.Receber(Origem + "/", "{\"v\":1,\"id\":\"c1\",\"tipo\":\"config.categoria\"}"), Ponte.Motivo.RequisicaoInvalida);
            foreach (var ruim in new[] { "{}", "{\"ms\":5}", "[]" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("config.categoria", dados: ruim)), Ponte.Motivo.RequisicaoInvalida);
            Exige(fonte.Categorias.Count == aceitas, "nenhum pedido inválido chegou à fonte");
            // fora das Configurações (outra tela da casca, ou nenhuma): recusado com código e sem efeito, mesmo com os campos certos
            // (é a corrida normal ao trocar de tela: o código é o mesmo, mas não entra no contador nem no log, para não ocupar os logs de erro real)
            foreach (Func<string?> onde in new Func<string?>[] { () => null, () => "novidades", () => "" })
            {
                var (fora, f2) = ComConfig(tela: onde);
                ExigeErro(fora.Receber(Origem + "/", Cmd("config.categoria", dados: "{\"pagina\":\"perfil\",\"ms\":5}")), Ponte.Motivo.RequisicaoInvalida);
                Exige(f2.Categorias.Count == 0, "fora das Configurações nada chega à telemetria");
                Exige(fora.Contagem(Ponte.Motivo.RequisicaoInvalida) == 0 && fora.Contadores.Count == 0, "a recusa por tela fora das Configurações não conta");
            }
            var (semTela, f3) = ComConfig(); // sem TelaAtual ligada
            ExigeErro(semTela.Receber(Origem + "/", Cmd("config.categoria", dados: "{\"pagina\":\"perfil\",\"ms\":5}")), Ponte.Motivo.RequisicaoInvalida);
            Exige(f3.Categorias.Count == 0, "sem a tela da casca nada chega à telemetria");
            Exige(semTela.Contagem(Ponte.Motivo.RequisicaoInvalida) == 0, "sem a tela da casca a recusa também não conta");
            Exige(ponte.Contagem(Ponte.Motivo.RequisicaoInvalida) > 0, "o formato inválido, com as Configurações à vista, continua contando");
            // uma fonte que lança não derruba a ponte
            var quebrada = new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null,
                new FonteDeConfig(() => new Dictionary<string, object>(), () => new Dictionary<string, string>(), (_, v) => v, _ => { }, _ => { }, (_, _) => throw new InvalidOperationException("boom"))) { TelaAtual = () => "configuracoes" };
            Exige((bool)Resp(quebrada.Receber(Origem + "/", Cmd("config.categoria", dados: "{\"pagina\":\"perfil\",\"ms\":5}")))["ok"]!, "erro na telemetria não vira erro da ponte");
            // o abrir_pagina da web: troca com ms >= 50 grava pagina, ms e interface "web"; abaixo de 50 e o WinForms não (o WinForms não leva o campo)
            var gravados = new List<(string Tipo, JsonObject Dados)>();
            var emitirAntes = UiSinais.Emitir;
            UiSinais.Emitir = (t, d) => gravados.Add((t, d));
            try
            {
                UiSinais.AbriuPagina("sistema", 120.4, web: true);
                UiSinais.AbriuPagina("sistema", 12, web: true); // rápida: sem evento
                UiSinais.AbriuPagina("aparencia", 80); // WinForms
                Exige(gravados.Count == 2 && gravados.All(g => g.Tipo == "abrir_pagina"), "dois abrir_pagina: " + gravados.Count);
                Exige((string)gravados[0].Dados["pagina"]! == "sistema" && (int)gravados[0].Dados["ms"]! == 120 && (string)gravados[0].Dados["interface"]! == "web", "a web grava pagina, ms e interface: " + gravados[0].Dados.ToJsonString());
                Exige(!gravados[1].Dados.ContainsKey("interface") && (int)gravados[1].Dados["ms"]! == 80, "o WinForms não leva o campo interface: " + gravados[1].Dados.ToJsonString());
            }
            finally { UiSinais.Emitir = emitirAntes; }
        });

        caso("web-ponte-config-sem-fonte-e-filtro", () =>
        {
            // sem a fonte (a tela não está ligada) os comandos continuam desconhecidos, como os das Novidades
            var sem = Nova();
            foreach (var tipo in new[] { "config.obter", "config.definir", "config.abrirNoApp", "config.categoria", "tela.abrir", "diag.obter", "diag.definirModo", "diag.acao" })
                ExigeErro(sem.Receber(Origem + "/", Cmd(tipo, dados: "{}")), Ponte.Motivo.ComandoDesconhecido);
            Exige(sem.EventoDeConfig() == null, "sem fonte não há evento config.mudou");
            // outro config.* continua desconhecido mesmo com a fonte
            var (com, _) = ComConfig();
            ExigeErro(com.Receber(Origem + "/", Cmd("config.apagar", dados: "{}")), Ponte.Motivo.ComandoDesconhecido);
            ExigeErro(com.Receber(Origem + "/", Cmd("tela.fechar", dados: "{}")), Ponte.Motivo.ComandoDesconhecido);
            // o filtro da saída vale para as Configurações: IP ou token num valor troca a resposta (e o evento) por um erro/silêncio
            var (suja, _) = ComConfig(new Dictionary<string, object> { ["canalAtualizacao"] = "192.168.0.10" });
            string? saida = suja.Receber(Origem + "/", Cmd("config.obter", dados: "{}"));
            ExigeErro(saida, Ponte.Motivo.DadoRecusado);
            Exige(!saida!.Contains("192.168"), "a resposta de erro não leva o dado");
            Exige(suja.EventoDeConfig() == null && suja.Contagem(Ponte.Motivo.DadoRecusado) == 2, "o evento com IP é suprimido e contado");
            // o pedido de definir NÃO devolve o valor de nenhuma outra chave: só { valor }
            var (limpa, _) = ComConfig(new Dictionary<string, object> { ["canalAtualizacao"] = "stable" });
            Exige(Resp(limpa.Receber(Origem + "/", Cmd("config.definir", dados: "{\"chave\":\"dicasDeUso\",\"valor\":true}")))["dados"]!.ToJsonString() == "{\"valor\":true}", "só { valor }");
        });

        caso("web-ponte-config-eventos-e-tela", () =>
        {
            var (ponte, fonte) = ComConfig(new Dictionary<string, object> { ["dicasDeUso"] = true, ["canalAtualizacao"] = "nightly" });
            var e = Resp(ponte.EventoDeConfig());
            Exige((int)e["v"]! == 1 && (string)e["tipo"]! == "config.mudou" && !e.ContainsKey("re") && !e.ContainsKey("id"), $"evento config.mudou: {e.ToJsonString()}");
            var obter = Resp(ponte.Receber(Origem + "/", Cmd("config.obter", dados: "{}")));
            Exige(e["dados"]!.ToJsonString() == obter["dados"]!.ToJsonString(), "os dados do config.mudou são os do config.obter (a página se refaz com eles)");
            var t = Resp(ponte.EventoDeTela("configuracoes"));
            Exige((string)t["tipo"]! == "tela.aberta" && (string)t["dados"]!["tela"]! == "configuracoes", $"evento tela.aberta: {t.ToJsonString()}");
            Exige(ponte.Evento(Ponte.EventoNovidadesAberta, new JsonObject()) != null, "o novidades.aberta da F5 segue valendo");
            // o app.iniciar diz a tela da casca à vista; sem fonte de tela, o campo não existe
            string? atual = "configuracoes";
            var (comTela, _) = ComConfig(tela: () => atual);
            Exige((string)Resp(comTela.Receber(Origem + "/", Cmd()))["dados"]!["tela"]! == "configuracoes", "app.iniciar traz a tela à vista");
            atual = null;
            Exige(!((JsonObject)Resp(comTela.Receber(Origem + "/", Cmd()))["dados"]!).ContainsKey("tela"), "sem tela à vista o campo não existe");
            Exige(!((JsonObject)Resp(Nova().Receber(Origem + "/", Cmd()))["dados"]!).ContainsKey("tela"), "sem fonte de tela o campo não existe");
            Exige(fonte.Definidas.Count == 0, "nenhum evento ou leitura grava");
        });

// ---- o Diagnóstico (F9): diag.obter, diag.definirModo, diag.acao e o evento diag.mudou, com a fonte injetada (nenhuma janela, nenhum navegador)

        caso("web-ponte-diag-obter", () =>
        {
            var (ponte, _) = ComDiag();
            string? saida = ponte.Receber(Origem + "/", Cmd("diag.obter", dados: "{}"));
            var r = Resp(saida);
            Exige((bool)r["ok"]! && (string)r["re"]! == "c1", $"diag.obter deveria responder ok: {saida}");
            var d = (JsonObject)r["dados"]!;
            Exige(d.Select(kv => kv.Key).OrderBy(k => k).SequenceEqual(["atalho", "estado", "historico", "modo", "soQuandoMarcar", "ultimoOkUtc"]), $"só estes campos saem: {d.ToJsonString()}");
            Exige((string)d["modo"]! == "ligado" && (string)d["estado"]! == "ok" && (string)d["ultimoOkUtc"]! == "2026-12-08T13:05:00Z" && !(bool)d["soQuandoMarcar"]! && (string)d["atalho"]! == "Ctrl+Alt+B", $"valores: {d.ToJsonString()}");
            var h = (JsonArray)d["historico"]!;
            var e = (JsonObject)h[0]!;
            Exige(h.Count == 1 && e.Select(kv => kv.Key).OrderBy(k => k).SequenceEqual(["anonimo", "arquivos", "id", "kb", "motivo", "quandoUtc"]), $"o envio tem só os seis campos: {e.ToJsonString()}");
            Exige((string)e["id"]! == "a1b2c3d4e5f6" && (string)e["quandoUtc"]! == "2026-12-08T01:40:00Z" && (string)e["motivo"]! == "marcou" && (bool)e["anonimo"]! && (int)e["arquivos"]! == 3 && (int)e["kb"]! == 842, $"envio: {e.ToJsonString()}");
            Exige((bool)Resp(ponte.Receber(Origem + "/", "{\"v\":1,\"id\":\"c2\",\"tipo\":\"diag.obter\"}"))["ok"]!, "sem dados também responde");
            Exige((bool)Resp(ponte.Receber(Origem + "/", Cmd("diag.obter", dados: "{}")))["ok"]!, "diag.obter vale mesmo com as Configurações fora da vista, por ser só leitura"); // a leitura não é gateada (config.obter também não)
            // as listas fechadas valem na saída: o que o app errar vira o valor mais seguro, nunca texto livre
            var sujo = new DiagnosticoParaAPagina("qualquer", "pior", null, true, "C:\\Users\\ana\\x.exe",
                [
                    new EnvioParaAPagina("a1b2", DateTime.UtcNow, "texto livre com o nome da Ana", false, -4, -1),
                    new EnvioParaAPagina("C:\\Users\\ana\\sessao", DateTime.UtcNow, "marcou", false, 1, 1),   // id que parece caminho: o envio não sai
                    new EnvioParaAPagina("10.1.2.3", DateTime.UtcNow, "marcou", false, 1, 1),                          // nem um que parece IP
                ]);
            var (limpa, _) = ComDiag(sujo);
            string? s2 = limpa.Receber(Origem + "/", Cmd("diag.obter", dados: "{}"));
            var d2 = (JsonObject)Resp(s2)["dados"]!;
            Exige((string)d2["modo"]! == "desligado" && (string)d2["estado"]! == "preparando" && d2["ultimoOkUtc"] == null && !d2.ContainsKey("atalho"), $"modo e estado fora da lista viram o mais seguro e o atalho que não é tecla não sai: {d2.ToJsonString()}");
            var h2 = (JsonArray)d2["historico"]!;
            Exige(h2.Count == 1 && (string)h2[0]!["motivo"]! == "outro" && (int)h2[0]!["arquivos"]! == 0 && (int)h2[0]!["kb"]! == 0, $"motivo fora da lista vira outro, número não fica negativo e id suspeito derruba o envio: {d2.ToJsonString()}");
            Exige(!s2!.Contains("nome da Ana") && !s2.Contains("\\ana\\") && !s2.Contains("\\\\ana\\\\") && !s2.Contains("Users") && !s2.Contains("10.1.2.3"), "nenhum nome, caminho ou endereço sai");
            // o teto de 30 envios
            var muitos = new DiagnosticoParaAPagina("ligado", "ok", null, false, null, Enumerable.Range(0, 80).Select(i => new EnvioParaAPagina($"id{i}", DateTime.UtcNow.AddMinutes(-i), "marcou", false, 1, 1)).ToList());
            var (cheia, _) = ComDiag(muitos);
            var h3 = (JsonArray)Resp(cheia.Receber(Origem + "/", Cmd("diag.obter", dados: "{}")))["dados"]!["historico"]!;
            Exige(h3.Count == DiagnosticoDaPonte.TetoDoHistorico && DiagnosticoDaPonte.TetoDoHistorico == 30 && (string)h3[0]!["id"]! == "id0", $"no máximo 30, os mais novos primeiro: {h3.Count}");
            // as listas fechadas
            Exige(DiagnosticoDaPonte.Modos.SequenceEqual(["ligado", "anonimo", "desligado"]) && DiagnosticoDaPonte.Estados.SequenceEqual(["preparando", "ok", "erro", "desligado"]), "modos e estados");
            Exige(DiagnosticoDaPonte.Motivos.SequenceEqual(["marcou", "falhaGrave", "problemaNaLive", "pedidoDeAmigo", "outro"]) && DiagnosticoDaPonte.Acoes.SequenceEqual(["marcar", "verEnviado", "sobre", "copiarRelatorio", "abrirPastaLogs"]), "motivos e ações");
            Exige(TelaDoHistoricoDeEnvios.MotivoParaAPagina(nameof(Disparo.Marcacao)) == "marcou" && TelaDoHistoricoDeEnvios.MotivoParaAPagina(nameof(Disparo.FalhaGrave)) == "falhaGrave"
                && TelaDoHistoricoDeEnvios.MotivoParaAPagina(nameof(Disparo.ResumoComProblema)) == "problemaNaLive" && TelaDoHistoricoDeEnvios.MotivoParaAPagina(nameof(Disparo.Pedido)) == "pedidoDeAmigo"
                && TelaDoHistoricoDeEnvios.MotivoParaAPagina("") == "outro" && TelaDoHistoricoDeEnvios.MotivoParaAPagina("Texto antigo") == "outro" && TelaDoHistoricoDeEnvios.MotivoParaAPagina(nameof(Disparo.Conserto)) == "outro" && Enum.GetValues<Disparo>().Length == 5,
                "os quatro disparos antigos têm motivo próprio; o do botão de conserto (spec 049) cai em outro de propósito, sem valor novo na lista fechada da ponte (outro disparo novo: decida se precisa de motivo)");
        });

        caso("web-ponte-diag-definir-modo", () =>
        {
            var (ponte, fonte) = ComDiag();
            foreach (var modo in DiagnosticoDaPonte.Modos)
            {
                var r = Resp(ponte.Receber(Origem + "/", Cmd("diag.definirModo", dados: $"{{\"modo\":\"{modo}\"}}")));
                Exige((bool)r["ok"]! && (string)r["dados"]!["modo"]! == modo && ((JsonObject)r["dados"]!).Count == 1, $"o modo {modo} é aceito e responde {{ modo }}: {r.ToJsonString()}");
            }
            Exige(fonte.Modos.SequenceEqual(["ligado", "anonimo", "desligado"]), "a fonte recebeu os três, na ordem");
            // fora da lista, ou que não é texto: valor_invalido e nada muda
            string longo = new string('x', 5000);
            foreach (var ruim in new[] { "\"Ligado\"", "\"completo\"", "\"Anonimo\"", "\"\"", "\" ligado\"", "\"192.168.0.10\"", $"\"{longo}\"", "null", "7", "true", "{}", "[]" })
            {
                string? saida = ponte.Receber(Origem + "/", Cmd("diag.definirModo", dados: $"{{\"modo\":{ruim}}}"));
                ExigeErro(saida, Ponte.Motivo.ValorInvalido);
                Exige(!saida!.Contains("xxxx") && !saida.Contains("192.168") && saida.Length < 400, $"a recusa não repete o texto recebido: {saida}");
            }
            // sem o campo, sem dados, ou dados que não é objeto: requisicao_invalida
            foreach (var ruim in new[] { "{}", "{\"outro\":\"ligado\"}", "[]" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("diag.definirModo", dados: ruim)), Ponte.Motivo.RequisicaoInvalida);
            ExigeErro(ponte.Receber(Origem + "/", "{\"v\":1,\"id\":\"c1\",\"tipo\":\"diag.definirModo\"}"), Ponte.Motivo.RequisicaoInvalida);
            Exige(fonte.Modos.Count == 3, "nenhum pedido inválido chegou à fonte");
            // fora das Configurações (outra tela da casca, ou nenhuma): recusado e sem efeito, e sem contar (a corrida normal ao trocar de tela)
            foreach (Func<string?> onde in new Func<string?>[] { () => null, () => "novidades", () => "" })
            {
                var (fora, f2) = ComDiag(tela: onde);
                ExigeErro(fora.Receber(Origem + "/", Cmd("diag.definirModo", dados: "{\"modo\":\"desligado\"}")), Ponte.Motivo.RequisicaoInvalida);
                Exige(f2.Modos.Count == 0 && fora.Contadores.Count == 0, "fora das Configurações nada muda e a recusa não conta");
            }
        });

        caso("web-ponte-diag-acao", () =>
        {
            var (ponte, fonte) = ComDiag();
            foreach (var acao in DiagnosticoDaPonte.Acoes)
            {
                var r = Resp(ponte.Receber(Origem + "/", Cmd("diag.acao", dados: $"{{\"acao\":\"{acao}\"}}")));
                Exige((bool)r["ok"]! && r["dados"]!.ToJsonString() == "{}", $"a ação {acao} é aceita e responde {{}}: {r.ToJsonString()}");
            }
            Exige(fonte.Acoes.SequenceEqual(["marcar", "verEnviado", "sobre", "copiarRelatorio", "abrirPastaLogs"]), "a fonte recebeu as cinco, na ordem");
            foreach (var ruim in new[] { "{}", "{\"acao\":\"apagar\"}", "{\"acao\":\"Marcar\"}", "{\"acao\":\"abrirPasta\"}", "{\"acao\":\"\"}", "{\"acao\":null}", "{\"acao\":3}", "{\"acao\":\"../x\"}", "{\"acao\":\"marcar \"}", "[]" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("diag.acao", dados: ruim)), Ponte.Motivo.RequisicaoInvalida);
            ExigeErro(ponte.Receber(Origem + "/", "{\"v\":1,\"id\":\"c1\",\"tipo\":\"diag.acao\"}"), Ponte.Motivo.RequisicaoInvalida);
            Exige(fonte.Acoes.Count == 5, "ação fora da lista não chega à fonte");
            // a fonte diz que não fez: a resposta é recusa com frase de motivo e próxima ação, nunca ok (a página não pode dizer "copiado")
            var recusasAntes = ponte.Contagem(Ponte.Motivo.RequisicaoInvalida);
            fonte.Falha = true;
            foreach (var acao in new[] { "copiarRelatorio", "marcar" })
            {
                var r = Resp(ponte.Receber(Origem + "/", Cmd("diag.acao", dados: $"{{\"acao\":\"{acao}\"}}")));
                Exige(!(bool)r["ok"]! && (string)r["erro"]!["codigo"]! == Ponte.Motivo.RequisicaoInvalida, $"a ação {acao} que a fonte não fez é recusada: {r.ToJsonString()}");
                var frase = (string)r["erro"]!["frase"]!;
                Exige(frase.Length > 20 && frase.EndsWith('.') && (acao != "copiarRelatorio" || frase.Contains("área de transferência")), $"a recusa diz o motivo e o que fazer: {frase}");
            }
            Exige(ponte.Contagem(Ponte.Motivo.RequisicaoInvalida) == recusasAntes, "a ação que não deu certo não conta como mensagem ruim da página");
            fonte.Falha = false;
            foreach (Func<string?> onde in new Func<string?>[] { () => null, () => "novidades", () => "" })
            {
                var (fora, f2) = ComDiag(tela: onde);
                ExigeErro(fora.Receber(Origem + "/", Cmd("diag.acao", dados: "{\"acao\":\"marcar\"}")), Ponte.Motivo.RequisicaoInvalida);
                Exige(f2.Acoes.Count == 0 && fora.Contadores.Count == 0, "fora das Configurações nenhuma janela abre e a recusa não conta");
            }
        });

        caso("web-ponte-diag-evento-e-fonte", () =>
        {
            var (ponte, fonte) = ComDiag();
            var e = Resp(ponte.EventoDeDiagnostico());
            Exige((int)e["v"]! == 1 && (string)e["tipo"]! == "diag.mudou" && !e.ContainsKey("re") && !e.ContainsKey("id"), $"evento diag.mudou: {e.ToJsonString()}");
            var obter = Resp(ponte.Receber(Origem + "/", Cmd("diag.obter", dados: "{}")));
            Exige(e["dados"]!.ToJsonString() == obter["dados"]!.ToJsonString(), "os dados do diag.mudou são os do diag.obter (a página se refaz com eles)");
            Exige(fonte.Modos.Count == 0 && fonte.Acoes.Count == 0, "nenhum evento ou leitura grava");
            // sem a fonte (a categoria não está ligada) os comandos continuam desconhecidos e não há evento; com só a das Configurações também
            var sem = Nova();
            foreach (var tipo in new[] { "diag.obter", "diag.definirModo", "diag.acao" })
                ExigeErro(sem.Receber(Origem + "/", Cmd(tipo, dados: "{}")), Ponte.Motivo.ComandoDesconhecido);
            Exige(sem.EventoDeDiagnostico() == null, "sem fonte não há evento diag.mudou");
            var (soConfig, _) = ComConfig();
            ExigeErro(soConfig.Receber(Origem + "/", Cmd("diag.obter", dados: "{}")), Ponte.Motivo.ComandoDesconhecido);
            // outro diag.* continua desconhecido mesmo com a fonte
            ExigeErro(ponte.Receber(Origem + "/", Cmd("diag.apagar", dados: "{}")), Ponte.Motivo.ComandoDesconhecido);
            ExigeErro(ponte.Receber(Origem + "/", Cmd("diag.enviarAgora", dados: "{}")), Ponte.Motivo.ComandoDesconhecido);
        });

        caso("web-ponte-config-serie-e-ir-para", () =>
        {
            // "Só enviar a série da live quando eu marcar" é a quarta chave editável (F9), pelo mesmo gravador comum
            var (ponte, fonte) = ComConfig(new Dictionary<string, object> { ["soQuandoMarcarSerie"] = true, ["dicasDeUso"] = true });
            var r = Resp(ponte.Receber(Origem + "/", Cmd("config.definir", dados: "{\"chave\":\"soQuandoMarcarSerie\",\"valor\":true}")));
            Exige((bool)r["ok"]! && (bool)r["dados"]!["valor"]! && fonte.Definidas.SequenceEqual([("soQuandoMarcarSerie", true)]), $"soQuandoMarcarSerie edita: {r.ToJsonString()}");
            ExigeErro(ponte.Receber(Origem + "/", Cmd("config.definir", dados: "{\"chave\":\"soQuandoMarcarSerie\",\"valor\":\"sim\"}")), Ponte.Motivo.ValorInvalido);
            ExigeErro(ponte.Receber(Origem + "/", Cmd("config.definir", dados: "{\"chave\":\"telemetriaModo\",\"valor\":true}")), Ponte.Motivo.ChaveDesconhecida); // o modo vai por diag.definirModo, não por aqui
            var valores = (JsonObject)Resp(ponte.Receber(Origem + "/", Cmd("config.obter", dados: "{}")))["dados"]!["valores"]!;
            Exige((bool)valores["soQuandoMarcarSerie"]!, "config.obter devolve a chave nova");
            // irPara: a aba que o app pede, uma vez só, só no config.obter e só se for uma das abas da web
            string? pedida = "diagnostico";
            var f = new FonteDeConfigDoCaso();
            var p2 = new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null, new FonteDeConfig(() => f.Valores, () => f.Bloqueadas, f.Definir, f.Abrir, f.AbrirTela, f.Categoria, () => { var a = pedida; pedida = null; return a; }));
            var d1 = (JsonObject)Resp(p2.Receber(Origem + "/", Cmd("config.obter", dados: "{}")))["dados"]!;
            Exige(d1.ContainsKey("irPara") && (string)d1["irPara"]! == "diagnostico", $"a primeira leitura traz o irPara: {d1.ToJsonString()}");
            var d2 = (JsonObject)Resp(p2.Receber(Origem + "/", Cmd("config.obter", dados: "{}")))["dados"]!;
            Exige(!d2.ContainsKey("irPara"), "a segunda leitura não repete o pedido");
            pedida = "diagnostico";
            Exige(!((JsonObject)Resp(p2.EventoDeConfig())["dados"]!).ContainsKey("irPara") && pedida == "diagnostico", "o config.mudou nunca leva o irPara nem gasta o pedido");
            foreach (var fora in new[] { "firewall", "Diagnostico", "../x", "", "perfil " })
            {
                pedida = fora;
                Exige(!((JsonObject)Resp(p2.Receber(Origem + "/", Cmd("config.obter", dados: "{}")))["dados"]!).ContainsKey("irPara"), $"aba fora da lista não sai: \"{fora}\"");
            }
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

        RegistrarPerfil(caso);
    }

    // ---------------------------------------------------------------- o Perfil da casca (F7): comandos, escolha otimista, fichário e leitura do servidor

    const string MeuId = "c-aaaaaaaaaaaa", AmigoId = "c-bbbbbbbbbbbb";

    /// <summary>Uma conta de mentira cujas respostas já vêm prontas (tarefas completas): o Perfil roda inteiro na thread do caso, sem rede.</summary>
    sealed class ContaDoPerfilDoCaso : IContaDoPerfil
    {
        public bool TemConta { get; set; } = true;
        public string? ContaId => MeuId;
        public ResultadoVisual Visual = new(FalhaDoVisual.Nenhuma, Itens: ["mumu-convencida", "mumu-shiny"], Insignia: "mumu-convencida", Insignias07: true,
            Niveis: new Dictionary<string, int> { ["mumu-convencida"] = 7, ["mumu-shiny"] = 12 }, NivelConta: 7, FracaoConta: 0.42, Molduras: new Dictionary<string, int> { ["mumu-shiny"] = 8 });
        public ResultadoVisual? RespostaDaEscolha; // nulo = devolve o Visual com a escolha aplicada
        public ResultadoFichario Fichario = new(FalhaDoVisual.Nenhuma, Insignias: ["mumu-shiny"], EmUso: "mumu-shiny", Niveis: new Dictionary<string, int> { ["mumu-shiny"] = 14 }, NivelConta: 11);
        public int Leituras, LeiturasDeFichario;
        public readonly List<(string Corpo, int? Moldura, string? De)> Escolhas = [];
        public Task<ResultadoVisual> ObterVisualAsync() { Leituras++; return Task.FromResult(Visual); }
        public Task<ResultadoVisual> EscolherVisualAsync(JsonObject corpo, int? moldura, string? molduraDe)
        {
            Escolhas.Add((corpo.ToJsonString(), moldura, molduraDe));
            if (RespostaDaEscolha != null) return Task.FromResult(RespostaDaEscolha);
            // o servidor aceita e guarda: a resposta é a conta como ficou
            var molduras = new Dictionary<string, int>(Visual.Molduras ?? new Dictionary<string, int>());
            if (molduraDe != null) { if (moldura is { } m) molduras[molduraDe] = m; else molduras.Remove(molduraDe); }
            Visual = Visual with
            {
                Insignia = corpo["insignia"]?.GetValue<string>() ?? Visual.Insignia,
                Esconder = corpo["esconder"]?.GetValue<bool>() ?? Visual.Esconder,
                Molduras = molduras,
            };
            return Task.FromResult(Visual);
        }
        public Task<ResultadoFichario> ObterFicharioAsync(string contaId) { LeiturasDeFichario++; return Task.FromResult(Fichario); }
    }

    sealed class SalaDoCaso
    {
        public List<PessoaDaSala> Pessoas = [new(AmigoId, "Lia", new VisualPublico("mumu-shiny", null, 14, null, 16), true), new("c-cccccccccccc", "Ana", null, false), new("c-dddddddddddd", "Bia", null, true)];
        public readonly List<string> Avisos = [];
        public DateTime Agora = new(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
    }

    static (PerfilDaCasca Perfil, ContaDoPerfilDoCaso Conta, SalaDoCaso Sala) NovoPerfil(bool liberado = true)
    {
        var conta = new ContaDoPerfilDoCaso();
        var sala = new SalaDoCaso();
        var perfil = PerfilDaCasca.Criar(new PerfilDaCasca.Ligacoes(() => conta, () => sala.Pessoas, () => "Mimi", id => id == null ? "data:image/png;base64,AAAA" : null,
            () => new VisualPublico("mumu-convencida", null, 7, null, 7), () => liberado, (quem, id) => sala.Avisos.Add(quem + ":" + id), () => sala.Agora, () => false));
        return (perfil, conta, sala);
    }

    static Ponte PonteComPerfil(PerfilDaCasca perfil, Func<string?>? tela = null) =>
        new(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null, null)
        {
            TelaAtual = tela ?? (() => "configuracoes"),
            Perfil = new FonteDePerfil(perfil.Obter, perfil.Escolher, perfil.Membros, perfil.Fichario),
        };

    static void RegistrarPerfil(Action<string, Action> caso)
    {
        caso("web-perfil-visual-publico-nc", () =>
        {
            var v = VisualPublico.Parse(JsonNode.Parse("{\"ins\":\"mumu-shiny\",\"nv\":12,\"mol\":8,\"nc\":9}"));
            Exige(v != null && v.NivelConta == 9 && v.Nivel == 12 && v.Moldura == 8 && v.NivelDaMoldura == 8, "o nc é o nível da conta, ao lado do nv e do mol");
            Exige(VisualPublico.Parse(JsonNode.Parse("{\"ins\":\"mumu-shiny\"}"))!.NivelConta == null, "servidor sem o campo novo: sem nível da conta, e o resto igual");
            Exige(VisualPublico.Parse(JsonNode.Parse("{\"ins\":\"mumu-shiny\",\"nc\":0}"))!.NivelConta == null && VisualPublico.Parse(JsonNode.Parse("{\"ins\":\"mumu-shiny\",\"nc\":\"x\"}"))!.NivelConta == null, "nc zero ou de outro tipo não vale");
            Exige(VisualPublico.Parse(JsonNode.Parse("{\"nc\":9}")) is { NivelConta: 9, Insignia: null, Cor: null }, "só o nc (sem insígnia nem cor) vale: o cartão da interface web mostra o nível da conta");
            Exige(VisualPublico.Parse(JsonNode.Parse("{\"nv\":9,\"mol\":3}")) == null, "nível e moldura sem insígnia nem nc não desenham nada");
        });

        caso("web-perfil-fichario-mol-numero", () =>
        {
            // o relay manda mol como UM número (a moldura da insígnia em uso), não como mapa; lido como mapa, a moldura do amigo nunca aparecia
            var j = (JsonObject)JsonNode.Parse("{\"insignias\":[\"mumu-shiny\",\"lua-pipoca\"],\"em_uso\":\"mumu-shiny\",\"niveis\":{\"mumu-shiny\":12},\"nc\":9,\"mol\":5}")!;
            var f = Conta.FicharioDoJson(j, (JsonArray)j["insignias"]!);
            Exige(f.EmUso == "mumu-shiny" && f.NivelConta == 9 && f.Molduras is { Count: 1 } m && m["mumu-shiny"] == 5, "mol numérico vira a moldura da insígnia em uso");
            var semUso = (JsonObject)JsonNode.Parse("{\"insignias\":[\"mumu-shiny\"],\"mol\":5}")!;
            Exige(Conta.FicharioDoJson(semUso, (JsonArray)semUso["insignias"]!).Molduras == null, "sem em_uso o mol não vale");
            var semMol = (JsonObject)JsonNode.Parse("{\"insignias\":[\"mumu-shiny\"],\"em_uso\":\"mumu-shiny\"}")!;
            Exige(Conta.FicharioDoJson(semMol, (JsonArray)semMol["insignias"]!).Molduras == null, "sem mol a insígnia acompanha o nível");
        });

        caso("web-perfil-conta-leitura-dos-niveis", () =>
        {
            var os = Conta.InteirosPorIdDoJson(JsonNode.Parse("{\"mumu-shiny\":{\"nivel\":12,\"fracao\":0.3},\"mumu-convencida\":7,\"Ruim Id\":3,\"x\":100,\"y\":-1,\"z\":\"a\"}"));
            Exige(os != null && os.Count == 2 && os["mumu-shiny"] == 12 && os["mumu-convencida"] == 7, "aceita {id:n} e {id:{nivel:n}}; descarta id fora do formato e valor fora de 0 a 99");
            Exige(Conta.InteirosPorIdDoJson(null) == null && Conta.InteirosPorIdDoJson(JsonNode.Parse("[1]")) == null, "servidor sem o campo: nulo, nunca erro");
            Exige(Conta.InteiroDoJson(JsonNode.Parse("\"7\"")) == null && Conta.InteiroDoJson(JsonNode.Parse("7")) == 7, "inteiro só de número");
        });

        caso("web-perfil-ponte-comandos", () =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            var ponte = PonteComPerfil(perfil);
            var r = Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")));
            Exige((bool)r["ok"]!, r.ToJsonString());
            var d = r["dados"]!;
            Exige((bool)d["comConta"]! && !(bool)d["carregando"]!, "a conta de mentira responde na hora: " + d.ToJsonString());
            Exige((string)d["eu"]!["apelido"]! == "Mimi" && (bool)d["eu"]!["eu"]! && (int)d["eu"]!["nivelConta"]! == 7 && (string)d["eu"]!["insignia"]! == "mumu-convencida" && (int)d["eu"]!["nivel"]! == 7, "eu: nome, nível da conta (D8), insígnia em uso e a moldura que acompanha o nível");
            Exige(Math.Abs((double)d["fracaoConta"]! - 0.42) < 1e-9 && (int)d["total"]! == 2, "barra de XP e contagem");
            var lista = (JsonArray)d["insignias"]!;
            var shiny = lista.First(x => (string)x!["id"]! == "mumu-shiny")!;
            Exige((int)shiny["nivel"]! == 12 && (int)shiny["moldura"]! == 8 && !string.IsNullOrEmpty((string)shiny["nome"]!), "cada insígnia leva o nível alcançado e a moldura escolhida");
            Exige(shiny["moldura"] != null && lista.First(x => (string)x!["id"]! == "mumu-convencida")!["moldura"] == null, "moldura nula = acompanha o nível");

            var m = Resp(ponte.Receber(Origem + "/", Cmd("sala.membros", dados: "{}")))["dados"]!["membros"]!.AsArray();
            Exige(m.Count == 4 && (bool)m[0]!["eu"]! && (string)m[1]!["apelido"]! == "Bia" && (string)m[2]!["apelido"]! == "Lia" && (string)m[3]!["apelido"]! == "Ana", "eu primeiro, depois online e offline em ordem de nome: " + m.ToJsonString());
            Exige((int)m[2]!["nivelConta"]! == 16 && (int)m[2]!["nivel"]! == 14 && !(bool)m[3]!["online"]!, "o nc e o nv da sala chegam à lista");

            var f = Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")))["dados"]!;
            Exige((bool)f["carregando"]! && ((JsonArray)f["insignias"]!).Count == 0 && conta.LeiturasDeFichario == 1, "fichário alheio: a primeira resposta é 'carregando' e a leitura sai de fundo");
            Exige(sala.Avisos.Contains("fichario:" + AmigoId), "e o perfil.mudou do fichário avisa quando chega");
            f = Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")))["dados"]!;
            Exige(!(bool)f["carregando"]! && (string)f["emUso"]! == "mumu-shiny" && (int)f["nivelConta"]! == 11 && (int)f["insignias"]![0]!["nivel"]! == 14 && conta.LeiturasDeFichario == 1, "depois vem do guardado, com o nível de cada insígnia, sem ler de novo");
            var proprio = Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + MeuId + "\"}")))["dados"]!;
            Exige(((JsonArray)proprio["insignias"]!).Count == 2 && conta.LeiturasDeFichario == 1, "o meu fichário vem dos dados locais, sem rede");
            foreach (var ruim in new[] { "{}", "{\"id\":5}", "{\"id\":\"c-ABC\"}", "{\"id\":\"../x\"}", "[]" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: ruim)), "requisicao_invalida");

            var mol = Resp(ponte.Receber(Origem + "/", Cmd("perfil.molduras", dados: "{}")))["dados"]!["molduras"]!.AsObject();
            Exige(mol.Count == 17 && mol.All(p => ((string)p.Value!).StartsWith("data:image/png;base64,")), "as 17 molduras como data: PNG, nunca endereço");

            Exige(ponte.EventoDePerfil("eu") is { } ev && ev.Contains("perfil.mudou") && ev.Contains("\"quem\":\"eu\""), "o evento perfil.mudou");
            Exige(ponte.EventoDePerfil("fichario", AmigoId)!.Contains(AmigoId) && !ponte.EventoDePerfil("fichario", "10.0.0.1")!.Contains("10.0.0.1") && ponte.EventoDePerfil("outro") == null, "o id do evento só vale no formato de conta; quem fora da lista não sai");
        });

        caso("web-perfil-ponte-sem-fonte-e-escolha-invalida", () =>
        {
            var semFonte = Nova();
            foreach (var tipo in new[] { "conta.visual.obter", "conta.visual.escolher", "sala.membros", "perfil.fichario", "perfil.molduras" })
                ExigeErro(semFonte.Receber(Origem + "/", Cmd(tipo, dados: "{}")), "comando_desconhecido");
            Exige(semFonte.EventoDePerfil("eu") == null, "sem a fonte o app não emite perfil.mudou");

            var (perfil, conta, _) = NovoPerfil();
            var ponte = PonteComPerfil(perfil);
            Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")));
            foreach (var ruim in new[] { "{}", "[]", "{\"insignia\":7}", "{\"insignia\":\"Ruim Id\"}", "{\"moldura\":3}", "{\"molduraDe\":\"mumu-shiny\",\"moldura\":18}", "{\"molduraDe\":\"mumu-shiny\",\"moldura\":-1}", "{\"molduraDe\":\"mumu-shiny\",\"moldura\":\"3\"}", "{\"molduraDe\":5}" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("conta.visual.escolher", dados: ruim)), "requisicao_invalida");
            Exige(conta.Escolhas.Count == 0, "pedido malformado nunca chega à conta");
            ExigeErro(PonteComPerfil(perfil, () => "inicio").Receber(Origem + "/", Cmd("conta.visual.escolher", dados: "{\"insignia\":\"mumu-shiny\"}")), "requisicao_invalida");
            ExigeErro(PonteComPerfil(perfil, () => null).Receber(Origem + "/", Cmd("conta.visual.escolher", dados: "{\"insignia\":\"mumu-shiny\"}")), "requisicao_invalida");
            Exige(conta.Escolhas.Count == 0, "fora das Configurações nada é gravado");
            ExigeErro(ponte.Receber(Origem + "/", Cmd("conta.visual.escolher", dados: "{\"insignia\":\"gato-que-nao-tenho\"}")), "valor_invalido");
            ExigeErro(ponte.Receber(Origem + "/", Cmd("conta.visual.escolher", dados: "{\"molduraDe\":\"mumu-shiny\",\"moldura\":13}")), "valor_invalido");
            ExigeErro(ponte.Receber(Origem + "/", Cmd("conta.visual.escolher", dados: "{\"molduraDe\":\"mumu-convencida\",\"moldura\":8}")), "valor_invalido");
            Exige(conta.Escolhas.Count == 0, "insígnia que a conta não tem e moldura acima do alcançado voltam com a frase e não gravam");
        });

        caso("web-perfil-escolha-otimista-e-falha", () =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            var ponte = PonteComPerfil(perfil);
            ExigeErro(ponte.Receber(Origem + "/", Cmd("conta.visual.escolher", dados: "{\"insignia\":\"mumu-shiny\"}")), "valor_invalido"); // ainda não leu a conta: não chuta
            Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")));
            var antes = conta.Leituras;
            var r = Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.escolher", dados: "{\"insignia\":\"mumu-shiny\"}")))["dados"]!;
            Exige((string)r["eu"]!["insignia"]! == "mumu-shiny" && (int)r["eu"]!["nivel"]! == 8, "a escolha já vale na resposta (otimista); a moldura mostrada é a escolhida (8): " + r.ToJsonString());
            Exige(conta.Escolhas.Count == 1 && conta.Escolhas[0].Corpo.Contains("\"insignia\":\"mumu-shiny\"") && conta.Escolhas[0].De == null, "e sai ao servidor, uma vez");
            Exige(((string)r["nota"]!).StartsWith("Salv") && !(bool)r["notaDeErro"]!, "a nota diz salvo");
            r = Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.escolher", dados: "{\"molduraDe\":\"mumu-shiny\",\"moldura\":0}")))["dados"]!;
            Exige(conta.Escolhas[1].Moldura == 0 && conta.Escolhas[1].De == "mumu-shiny" && (shinyDe(r)["moldura"]!.GetValue<int>() == 0), "moldura 0 = sem moldura, e vai com a insígnia dela");
            r = Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.escolher", dados: "{\"molduraDe\":\"mumu-shiny\",\"moldura\":null}")))["dados"]!;
            Exige(conta.Escolhas[2].Moldura == null && conta.Escolhas[2].De == "mumu-shiny" && shinyDe(r)["moldura"] == null, "moldura nula = acompanhar o nível");
            r = Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.escolher", dados: "{\"insignia\":null}")))["dados"]!;
            Exige(r["eu"]!["insignia"] == null && conta.Escolhas[3].Corpo.Contains("\"esconder\":true"), "Nenhuma esconde a insígnia");
            Exige(conta.Leituras == antes, "escolher não relê a conta quando o servidor aceita");

            // o servidor recusa: a página volta ao que o servidor tem e recebe a frase do motivo (como erro)
            conta.Visual = conta.Visual with { Insignia = "mumu-convencida", Esconder = false, Molduras = new Dictionary<string, int> { ["mumu-shiny"] = 8 } }; // o que o servidor tem de verdade
            conta.RespostaDaEscolha = new ResultadoVisual(FalhaDoVisual.Outra, "O servidor não aceitou a moldura. Tente de novo.");
            sala.Avisos.Clear();
            r = Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.escolher", dados: "{\"molduraDe\":\"mumu-shiny\",\"moldura\":3}")))["dados"]!;
            Exige(conta.Leituras == antes + 1, "depois da recusa a conta é lida de novo");
            Exige((bool)r["notaDeErro"]! && ((string)r["nota"]!).Contains("não aceitou"), "a frase do servidor chega com notaDeErro: " + r.ToJsonString());
            Exige((string)r["eu"]!["insignia"]! == "mumu-convencida" && shinyDe(r)["moldura"]!.GetValue<int>() == 8, "e o perfil volta ao guardado no servidor");
            Exige(sala.Avisos.Contains("eu:"), "a página é avisada por perfil.mudou");
            conta.RespostaDaEscolha = new ResultadoVisual(FalhaDoVisual.SemRede);
            r = Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.escolher", dados: "{\"insignia\":\"mumu-shiny\"}")))["dados"]!;
            Exige(((string)r["nota"]!).StartsWith("Sem conexão") && (bool)r["notaDeErro"]!, "sem rede a frase diz que não salvou");

            static JsonNode shinyDe(JsonNode d) => d["insignias"]!.AsArray().First(x => (string)x!["id"]! == "mumu-shiny")!;
        });

        caso("web-perfil-sem-conta-e-sem-insignias", () =>
        {
            var (perfil, conta, _) = NovoPerfil();
            conta.TemConta = false;
            var ponte = PonteComPerfil(perfil);
            var d = Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")))["dados"]!;
            Exige(!(bool)d["comConta"]! && !(bool)d["carregando"]! && ((JsonArray)d["insignias"]!).Count == 0 && conta.Leituras == 0, "sem conta: nada de leitura nem de insígnias");
            ExigeErro(ponte.Receber(Origem + "/", Cmd("conta.visual.escolher", dados: "{\"insignia\":\"mumu-shiny\"}")), "valor_invalido");
            var f = Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")))["dados"]!;
            Exige(!(bool)f["carregando"]! && f["erro"] != null && conta.LeiturasDeFichario == 0, "sem conta o fichário alheio diz o motivo, sem rede");

            var (perfil2, conta2, _) = NovoPerfil(liberado: false);
            var d2 = Resp(PonteComPerfil(perfil2).Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")))["dados"]!;
            Exige(((JsonArray)d2["insignias"]!).Count == 0 && (int)d2["eu"]!["nivelConta"]! == 7, "com as insígnias desligadas a lista vem vazia, mas o cartão ainda tem nome e nível");
            ExigeErro(PonteComPerfil(perfil2).Receber(Origem + "/", Cmd("conta.visual.escolher", dados: "{\"insignia\":\"mumu-shiny\"}")), "valor_invalido");
            Exige(conta2.Escolhas.Count == 0, "desligado nada é gravado");
        });

        caso("web-perfil-servidor-sem-os-campos-novos", () =>
        {
            var (perfil, conta, _) = NovoPerfil();
            conta.Visual = new ResultadoVisual(FalhaDoVisual.Nenhuma, Itens: ["mumu-shiny"], Insignia: "mumu-shiny", Insignias07: true); // servidor antigo: sem niveis, nc, fracao nem molduras
            conta.Fichario = new ResultadoFichario(FalhaDoVisual.Nenhuma, Insignias: ["mumu-shiny"], EmUso: "mumu-shiny");
            var ponte = PonteComPerfil(perfil);
            var d = Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")))["dados"]!;
            Exige((string)d["eu"]!["insignia"]! == "mumu-shiny" && (int)d["insignias"]![0]!["nivel"]! == 0 && d["insignias"]![0]!["moldura"] == null && (double)d["fracaoConta"]! == 0, "sem niveis: nível 0 e sem moldura, sem quebrar: " + d.ToJsonString());
            Exige((int)d["eu"]!["nivelConta"]! == 7, "o nível da conta cai no que a sala difunde");
            Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")));
            var f = Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")))["dados"]!;
            Exige(!(bool)f["carregando"]! && (int)f["insignias"]![0]!["nivel"]! == 0 && (int)f["nivelConta"]! == 16, "fichário alheio sem niveis: nível 0 e nc da sala");
        });

        caso("web-perfil-fichario-cache-e-falha", () =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            conta.Fichario = new ResultadoFichario(FalhaDoVisual.SemRede, "Sem conexão com o servidor. Tente de novo.");
            perfil.Fichario(AmigoId); // sai a leitura
            var f = perfil.Fichario(AmigoId);
            Exige(f.Erro != null && !f.Carregando && f.Insignias.Count == 0 && conta.LeiturasDeFichario == 1, "a falha vira a frase do motivo e fica guardada");
            sala.Agora += TimeSpan.FromSeconds(10);
            perfil.Fichario(AmigoId);
            Exige(conta.LeiturasDeFichario == 1, "antes de 15 s da falha não tenta de novo");
            sala.Agora += TimeSpan.FromSeconds(10);
            conta.Fichario = new ResultadoFichario(FalhaDoVisual.Nenhuma, Insignias: ["mumu-shiny", "insignia-que-o-app-nao-conhece"], EmUso: "mumu-shiny", Niveis: new Dictionary<string, int> { ["mumu-shiny"] = 4 });
            perfil.Fichario(AmigoId);
            f = perfil.Fichario(AmigoId);
            Exige(conta.LeiturasDeFichario == 2 && f.Erro == null && f.Insignias.Count == 1 && f.Insignias[0].Nivel == 4, "passados 15 s tenta de novo; insígnia que o app não conhece não aparece");
            sala.Agora += TimeSpan.FromSeconds(61);
            perfil.Fichario(AmigoId);
            Exige(conta.LeiturasDeFichario == 3, "o fichário bom vale 60 s");
        });

        caso("web-perfil-trocou-de-conta", () =>
        {
            var (perfil, conta, _) = NovoPerfil();
            perfil.Obter();
            conta.TemConta = false;
            var sem = perfil.Obter();
            Exige(!sem.ComConta && sem.Insignias.Count == 0, "saiu da conta: nada da anterior fica");
            conta.TemConta = true;
            var volta = perfil.Obter();
            Exige(volta.ComConta && volta.Insignias.Count == 2 && conta.Leituras == 2, "entrou de novo: lê outra vez");
        });
    }
}

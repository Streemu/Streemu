using Streemu.Ui;
using System.Text.Json;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;
using Streemu.Net;
using Streemu.Telemetria;
using Streemu.Ui.Insignias;
using Streemu.Ui.Web;
using Streemu.Util;

// Casos da ponte entre a página da casca e o app (spec 048, F3; app/Streemu/Ui/Web/Ponte.cs): validação do envelope, teto de 1 MiB, lista fechada, origem, o filtro de saída (IP inteiro e token
// nunca vão à página) e o pacote da interface web embutido no exe. Regra pura: nenhum caso abre navegador nem janela. A ponte de verdade, com a página no WebView2, é o --ponte-check
// (tests/StreemuInterface).
static partial class CasosDaPonte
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
        public readonly List<(string Chave, object Valor)> Definidas = [];
        public readonly List<string> Telas = [];
        public readonly List<(string Pagina, int? Ms)> Categorias = [];
        public void Categoria(string pagina, int? ms) => Categorias.Add((pagina, ms));
        public object Definir(string chave, object valor) { Definidas.Add((chave, valor)); return valor; }
        public void AbrirTela(string tela) => Telas.Add(tela);
        public int Procuradas;
        public void Procurar() => Procuradas++;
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
        RegistrarModulos(caso);
        RegistrarConta(caso); // CasosDaConta.cs
        RegistrarOrdemNaConta(caso);
        CasosDosAvisos.Registrar(caso);
        CasosDoErroWeb.Registrar(caso);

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

        // ---- as Configurações (F6): config.obter, config.definir (só as três da F6b), tela.abrir, com a fonte injetada (nenhuma janela, nenhum navegador)

        static (Ponte Ponte, FonteDeConfigDoCaso Fonte) ComConfig(Dictionary<string, object>? valores = null, Dictionary<string, string>? bloqueadas = null, Func<string?>? tela = null)
        {
            var f = new FonteDeConfigDoCaso();
            if (valores != null) f.Valores = valores;
            if (bloqueadas != null) f.Bloqueadas = bloqueadas;
            var ponte = new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null, new FonteDeConfig(() => f.Valores, () => f.Bloqueadas, f.Definir, f.AbrirTela, f.Categoria)) { TelaAtual = tela };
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
            Exige(ConfigDaPonte.Chaves.SequenceEqual(["dicasDeUso", "animacoesLeves", "avisosDesligados", "liveBadgeHidden", "openMyLiveOnStart", "somNaLiveDesligado", "ofertaFpsSobreOJogoDesligada", "fpsSegueCapturaDesligado", "decodificarNaPlaca", "canalAtualizacao", "iniciarComWindows", "soQuandoMarcarSerie", "interfaceAntiga", "interfaceAntigaErro",
                "seloEstilo", "seloTamanho", "seloOpacidade", "seloPiscar", "seloCanto", "seloEspectadores", "seloModoFotos", "seloCentroNoUltrawide",
                "reacoesPermitidas", "reacoesNaMinhaTela", "reacoesDosOutros", "reacoesCanto", "reacoesTamanho", "encoder", "latencia", "escala", "tema"]),
                "a lista fechada é só o que a tela usa: nenhuma chave de segredo, endereço ou id do AppState");
            Exige(ConfigDaPonte.Editaveis.OrderBy(c => c).SequenceEqual(ConfigDaPonte.Chaves.Where(c => c != "interfaceAntigaErro").OrderBy(c => c)), "tudo o que se lê se edita, menos o texto do erro da troca de interface");
        });

        caso("web-ponte-config-interface-nova", () =>
        {
            // spec 053: a interface nova edita pelo gravador comum; o erro da troca sai como texto; bloqueada na live, a recusa diz o motivo dela e nada é gravado
            var (ponte, fonte) = ComConfig(new Dictionary<string, object> { ["interfaceAntiga"] = false, ["interfaceAntigaErro"] = "O servidor não gravou a escolha. Tente de novo em instantes." });
            var valores = (JsonObject)Resp(ponte.Receber(Origem + "/", Cmd("config.obter", dados: "{}")))["dados"]!["valores"]!;
            Exige(!(bool)valores["interfaceAntiga"]! && ((string)valores["interfaceAntigaErro"]!).StartsWith("O servidor"), $"config.obter leva a opção e o erro: {valores.ToJsonString()}");
            var r = Resp(ponte.Receber(Origem + "/", Cmd("config.definir", dados: "{\"chave\":\"interfaceAntiga\",\"valor\":true}")));
            Exige((bool)r["ok"]! && (bool)r["dados"]!["valor"]! && fonte.Definidas.SequenceEqual([("interfaceAntiga", (object)true)]), $"interfaceAntiga edita: {r.ToJsonString()}");
            ExigeErro(ponte.Receber(Origem + "/", Cmd("config.definir", dados: "{\"chave\":\"interfaceAntigaErro\",\"valor\":true}")), Ponte.Motivo.ChaveDesconhecida);
            var (naLive, fonteLive) = ComConfig(new Dictionary<string, object> { ["interfaceAntiga"] = true }, new Dictionary<string, string> { ["interfaceAntiga"] = ConviteInterfaceNova.Bloqueada });
            string? recusa = naLive.Receber(Origem + "/", Cmd("config.definir", dados: "{\"chave\":\"interfaceAntiga\",\"valor\":false}"));
            ExigeErro(recusa, Ponte.Motivo.ChaveDesconhecida);
            Exige((string?)Resp(recusa)["erro"]!["frase"] == ConviteInterfaceNova.Bloqueada && fonteLive.Definidas.Count == 0, $"na live a recusa diz o motivo e não grava: {recusa}");
        });

        caso("web-ponte-config-definir", () =>
        {
            var (ponte, fonte) = ComConfig();
            // válido: chama o gravador comum com a chave e o valor, devolve o que ficou
            var r = Resp(ponte.Receber(Origem + "/", Cmd("config.definir", dados: "{\"chave\":\"dicasDeUso\",\"valor\":false}")));
            Exige((bool)r["ok"]! && !(bool)r["dados"]!["valor"]! && ((JsonObject)r["dados"]!).Count == 1, $"config.definir válido responde {{ valor }}: {r.ToJsonString()}");
            Exige(fonte.Definidas.SequenceEqual([("dicasDeUso", (object)false)]), "chamou o gravador uma vez com a chave e o valor");
            Exige((bool)Resp(ponte.Receber(Origem + "/", Cmd("config.definir", dados: "{\"chave\":\"avisosDesligados\",\"valor\":true}")))["dados"]!["valor"]!, "avisosDesligados também");
            Exige((bool)Resp(ponte.Receber(Origem + "/", Cmd("config.definir", dados: "{\"chave\":\"animacoesLeves\",\"valor\":true}")))["ok"]!, "animacoesLeves também (sem bloqueio)");
            Exige(fonte.Definidas.Count == 3, "três chamadas válidas");
            // chave fora da lista, ou na lista mas só de leitura: chave_desconhecida e NADA muda (nenhuma chamada ao gravador)
            foreach (var chave in new[] { "interfaceAntigaErro", "contaSegredoProtegido", "ContaSegredoProtegido", "relayUrl", "DicasDeUso", "x", "temaClaro", "interfaceScale", "telemetriaModo" })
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
            var (bloqueada, f2) = ComConfig(bloqueadas: new Dictionary<string, string> { ["animacoesLeves"] = "Disponível só para quem recebeu a liberação das insígnias." });
            ExigeErro(bloqueada.Receber(Origem + "/", Cmd("config.definir", dados: "{\"chave\":\"animacoesLeves\",\"valor\":true}")), Ponte.Motivo.ChaveDesconhecida);
            Exige(f2.Definidas.Count == 0, "chave bloqueada não grava");
            Exige((bool)Resp(bloqueada.Receber(Origem + "/", Cmd("config.definir", dados: "{\"chave\":\"dicasDeUso\",\"valor\":true}")))["ok"]!, "as outras seguem valendo");
        });

        caso("web-ponte-config-escolhas-e-numeros", () =>
        {
            var (ponte, fonte) = ComConfig();
            // cada chave de escolha aceita só os valores dela; o de número, só o intervalo; a resposta devolve no mesmo tipo
            foreach (var (chave, lista) in ConfigDaPonte.Opcoes)
                foreach (var valor in lista)
                {
                    var r = Resp(ponte.Receber(Origem + "/", Cmd("config.definir", dados: $"{{\"chave\":\"{chave}\",\"valor\":\"{valor}\"}}")));
                    Exige((bool)r["ok"]! && (string)r["dados"]!["valor"]! == valor, $"{chave} = {valor}: {r.ToJsonString()}");
                }
            foreach (var n in new[] { 30, 75, 100 })
                Exige((int)Resp(ponte.Receber(Origem + "/", Cmd("config.definir", dados: $"{{\"chave\":\"seloOpacidade\",\"valor\":{n}}}")))["dados"]!["valor"]! == n, $"opacidade {n}");
            foreach (var chave in new[] { "liveBadgeHidden", "openMyLiveOnStart", "somNaLiveDesligado", "ofertaFpsSobreOJogoDesligada", "fpsSegueCapturaDesligado", "decodificarNaPlaca", "iniciarComWindows", "seloPiscar", "seloEspectadores", "seloCentroNoUltrawide", "reacoesPermitidas", "reacoesNaMinhaTela", "reacoesDosOutros" })
                Exige((bool)Resp(ponte.Receber(Origem + "/", Cmd("config.definir", dados: $"{{\"chave\":\"{chave}\",\"valor\":true}}")))["ok"]!, $"{chave} liga");
            int aceitas = fonte.Definidas.Count;
            foreach (var (chave, valor) in new[] { ("seloEstilo", "\"Pilula\""), ("seloEstilo", "true"), ("seloCanto", "\"meio\""), ("reacoesCanto", "\"meio\""), ("reacoesTamanho", "1"), ("reacoesPermitidas", "\"nao\""), ("canalAtualizacao", "\"beta\""), ("encoder", "\"libx264\""), ("latencia", "80"), ("latencia", "\"90\""),
                ("escala", "100"), ("tema", "\"\""), ("seloOpacidade", "29"), ("seloOpacidade", "101"), ("seloOpacidade", "75.5"), ("seloOpacidade", "\"75\""), ("seloPiscar", "\"sim\"") })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("config.definir", dados: $"{{\"chave\":\"{chave}\",\"valor\":{valor}}}")), Ponte.Motivo.ValorInvalido);
            Exige(fonte.Definidas.Count == aceitas, "valor inválido não grava");
            // ao vivo, o encoder e a latência vêm bloqueados com o motivo
            const string motivo = "Você está ao vivo. Pare a live para trocar: vale para a próxima.";
            var (aoVivo, f2) = ComConfig(bloqueadas: new Dictionary<string, string> { ["encoder"] = motivo, ["latencia"] = motivo });
            string? recusa = aoVivo.Receber(Origem + "/", Cmd("config.definir", dados: "{\"chave\":\"encoder\",\"valor\":\"x264\"}"));
            ExigeErro(recusa, Ponte.Motivo.ChaveDesconhecida);
            Exige((string?)Resp(recusa)["erro"]!["frase"] == motivo && f2.Definidas.Count == 0, $"ao vivo diz o motivo e não grava: {recusa}");
        });

        caso("web-ajustes-firewall", () =>
        {
            Exige(AjustesDaPonte.Firewall(null).Estado == "verificando", "sem leitura: verificando");
            Exige(AjustesDaPonte.Firewall(new FirewallCheck.Result("Firewall ligado; regra de bloqueio", true, false, false)).Estado == "bloqueado", "bloqueando");
            Exige(AjustesDaPonte.Firewall(new FirewallCheck.Result("Firewall ligado; permitido", false, true, false)).Estado == "liberado", "liberado");
            Exige(AjustesDaPonte.Firewall(new FirewallCheck.Result("Firewall ligado; sem regra", false, false, true)).Estado == "semRegra", "sem regra");
            Exige(AjustesDaPonte.Firewall(new FirewallCheck.Result("Não deu para ler", false, false, false)).Estado == "desconhecido", "desconhecido");
            var d = (JsonObject)AjustesDaPonte.Estado(new FirewallCheck.Result("Firewall ligado; C:\\Users\\ana\\x.exe 192.168.0.10", false, false, true), true)["firewall"]!;
            Exige(d.Select(kv => kv.Key).SequenceEqual(["estado", "frase", "ocupado"]) && (bool)d["ocupado"]! && !d.ToJsonString().Contains("192.168") && !d.ToJsonString().Contains("ana"), $"o resumo técnico não sai: {d.ToJsonString()}");
        });

        caso("web-firewall-motivo-para-a-pagina", () =>
        {
            foreach (var casa in new[] { "a permissão de administrador foi recusada", "o netsh devolveu o código 1", "o comando do Firewall não terminou em 30 s", FirewallCheck.AindaBloqueado })
                Exige(FirewallCheck.MotivoParaAPagina(casa) == casa, $"a frase da casa passa: {casa}");
            foreach (var cru in new[] { "An error occurred trying to start process 'C:\\Windows\\system32\\cmd.exe' with working directory 'D:\\pasta\\ana'.", "o netsh devolveu o código 1 em D:\\pasta" })
            {
                string p = FirewallCheck.MotivoParaAPagina(cru);
                Exige(!p.Contains("cmd.exe") && !p.Contains("pasta\\") && !p.Contains("ana") && p.Contains("tente de novo"), $"mensagem de exceção não vai à página: {p}");
            }
        });

        caso("web-envio-falha-sem-detalhe-na-pagina", () =>
        {
            const string Cru = "Access to the path 'D:\\pasta\\ana\\log.txt' is denied (203.0.113.7).";
            var frases = new Func<bool, string>[] { p => FraseDeFalha.AoPrepararOEnvio(Cru, p), p => FraseDeFalha.NoEnvio(Cru, p), p => FraseDeFalha.AoFalarNoEnvio(Cru, p), p => FraseDeFalha.AoFalarParaApagar(Cru, p), p => FraseDeFalha.AoApagar(Cru, p) };
            foreach (var f in frases)
            {
                Exige(!f(true).Contains("pasta\\") && !f(true).Contains("203.0.113.7") && !f(true).Contains("denied"), $"o detalhe saiu para a página: {f(true)}");
                Exige(f(false).Contains("denied"), $"a janela do WinForms segue mostrando o detalhe: {f(false)}");
            }
        });

        caso("web-marcacao-desligada-pergunta", () =>
        {
            var pagina = DialogoNativo.Pagina(DiagnosticoDaPonte.PerguntaDaMarcacaoDesligada("texto", true));
            Exige(pagina.Buttons.Select(b => (b.Text, (string?)b.Tag)).SequenceEqual([("Não enviar", "nao"), ("Enviar só isto", "enviar")]) && (string?)pagina.DefaultButton!.Tag == "nao", "a reserva do Windows tem os mesmos rótulos e ids, com Não enviar como padrão");
            Exige(DiagnosticoDaPonte.PerguntaDaMarcacaoDesligada("texto", false).Botoes.Single().Id == "nao", "sem itens não há Enviar");
        });

        CasoSemBomba(caso, "web-firewall-pergunta-da-abertura", () =>
        {
            Exige(AjustesDaPonte.PerguntaDaAbertura().Global, "a pergunta da abertura é do app: trocar de tela não a cancela");
            var adiados = new Queue<Action>();
            var eventos = new List<(string Tipo, JsonObject Dados)>();
            var dialogos = new DialogosDaCasca(() => true, (t, d) => { eventos.Add((t, d)); return true; }, _ => throw new Exception("não deveria cair no nativo"), _ => { }, adiados.Enqueue);
            void Rodar() { while (adiados.Count > 0) adiados.Dequeue()(); }
            int liberou = 0, avisou = 0;
            foreach (var botao in new[] { "liberar", "depois", null })
            {
                var t = AjustesDaPonte.PerguntarNaAberturaAsync(dialogos, () => { liberou++; return Task.CompletedTask; }, () => avisou++, () => false);
                Rodar();
                dialogos.CancelarDaTela(caixaPerdida: false);
                Exige(!t.IsCompleted, "trocar de tela não responde pela pessoa");
                dialogos.Responder((string)eventos.Last(e => e.Tipo == DialogosDaCasca.EventoAbrir).Dados["id"]!, botao, null);
                Exige(t.Wait(5000), "a pergunta respondida tem de terminar");
                Rodar();
            }
            Exige(liberou == 1 && avisou == 1, $"liberar libera uma vez; sem resposta vale o aviso de bloqueio: liberou={liberou} avisou={avisou}");
        });

        caso("web-detalhes-linha-e-id", () =>
        {
            string l = DetalhesDaPonte.Linha("amigo ana@exemplo.com em 192.168.0.10 com sa1.eyJjIjoiYy0xMjM0In0.abcdefghij");
            Exige(!l.Contains("ana@exemplo.com") && !l.Contains("192.168.0.10") && !l.Contains("eyJj") && !Ponte.TemDadoSensivel(l), $"linha limpa: {l}");
            Exige(DetalhesDaPonte.Linha(new string('a', 5000)).Length <= DetalhesDaPonte.TetoDaLinha + 3, "linha comprida é cortada");
            var texto = DetalhesDaPonte.Texto("Título", "a\r\nb\n\n");
            Exige((string)texto["titulo"]! == "Título" && (string)texto["texto"]! == "a\nb", $"texto: {texto.ToJsonString()}");
            static string Id(string json) => DetalhesDaPonte.Id(new LeitorDeDados(System.Text.Json.JsonDocument.Parse(json).RootElement.Clone()));
            Exige(Id("{\"id\":\"a1b2c3d4e5f6\"}") == "a1b2c3d4e5f6", "id válido");
            foreach (var ruim in new[] { "{}", "{\"id\":\"\"}", "{\"id\":\"../x\"}", "{\"id\":\"a b\"}", "{\"id\":\"10.1.2.3\"}", "{\"id\":7}", $"{{\"id\":\"{new string('a', 33)}\"}}" })
            {
                bool recusou = false;
                try { Id(ruim); } catch (RecusaDaPonte) { recusou = true; }
                Exige(recusou, $"id recusado: {ruim}");
            }
        });

        caso("web-detalhes-registro", () =>
        {
            var registro = new RegistroDaCasca();
            Exige(!registro.Aberto && DetalhesDaPonte.Estado(registro, "x")["registro"] == null, "fechado não leva linha nenhuma");
            registro.Receber("antes de abrir");
            Exige(registro.Linhas().Count == 0, "fechado não junta");
            registro.Abrir();
            try
            {
                for (int i = 0; i < DetalhesDaPonte.TetoDeLinhas + 20; i++) registro.Receber($"linha {i} de 10.1.2.3");
                var linhas = registro.Linhas();
                Exige(linhas.Count == DetalhesDaPonte.TetoDeLinhas && linhas[^1].StartsWith($"linha {DetalhesDaPonte.TetoDeLinhas + 19}") && linhas.All(x => !x.Contains("10.1.2.3")), $"teto e filtro: {linhas.Count} {linhas[^1]}");
                var estado = (JsonObject)DetalhesDaPonte.Estado(registro, "✓ em dia 192.168.1.1")["registro"]!;
                Exige(!((string)estado["tecnico"]!).Contains("192.168.1.1") && ((JsonArray)estado["linhas"]!).Count == DetalhesDaPonte.TetoDeLinhas, "a linha técnica também passa pelo filtro");
            }
            finally { registro.Fechar(); }
            Exige(!registro.Aberto && registro.Linhas().Count == 0, "fechar esvazia");
        });

        caso("web-ponte-config-abrir-e-tela", () =>
        {
            var (ponte, fonte) = ComConfig();
            // não há mais como a página pedir a tela WinForms das Configurações
            ExigeErro(ponte.Receber(Origem + "/", Cmd("config.abrirNoApp", dados: "{\"categoria\":\"perfil\"}")), Ponte.Motivo.ComandoDesconhecido);
            Exige((bool)Resp(ponte.Receber(Origem + "/", Cmd("tela.abrir", dados: "{\"tela\":\"novidades\"}")))["ok"]!, "tela.abrir novidades");
            Exige(fonte.Telas.SequenceEqual(["novidades"]), "levou à tela Novidades");
            foreach (var ruim in new[] { "{}", "{\"tela\":\"configuracoes\"}", "{\"tela\":\"inicio\"}", "{\"tela\":1}", "{\"tela\":null}", "{\"tela\":\"\"}" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("tela.abrir", dados: ruim)), Ponte.Motivo.RequisicaoInvalida);
            Exige(fonte.Telas.Count == 1, "tela fora da lista não abre nada");
        });

        caso("web-ponte-config-categoria", () =>
        {
            var (ponte, fonte) = ComConfig(tela: () => "configuracoes");
            // as sete abas da web, na lista fechada, cada uma com um nome de telemetria (avisos vira notificacoes, live é valor novo)
            Exige(UiSinais.PaginasWeb.SequenceEqual(["perfil", "aparencia", "live", "assistir", "avisos", "sistema", "diagnostico"]), "as sete abas da web");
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
                new FonteDeConfig(() => new Dictionary<string, object>(), () => new Dictionary<string, string>(), (_, v) => v, _ => { }, (_, _) => throw new InvalidOperationException("boom"))) { TelaAtual = () => "configuracoes" };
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
            foreach (var tipo in new[] { "config.obter", "config.definir", "config.categoria", "tela.abrir", "atualizacao.procurar", "diag.obter", "diag.definirModo", "diag.acao" })
                ExigeErro(sem.Receber(Origem + "/", Cmd(tipo, dados: "{}")), Ponte.Motivo.ComandoDesconhecido);
            // fonte presente mas sem a ação de procurar atualização: o comando segue desconhecido
            var (semAcao, _) = ComConfig();
            ExigeErro(semAcao.Receber(Origem + "/", Cmd("atualizacao.procurar", dados: "{}")), Ponte.Motivo.ComandoDesconhecido);
            // com a ação: aceite imediato e a ação roda uma vez
            var fp = new FonteDeConfigDoCaso();
            var comAcao = new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null,
                new FonteDeConfig(() => fp.Valores, () => fp.Bloqueadas, fp.Definir, fp.AbrirTela, fp.Categoria, null, fp.Procurar));
            var respProcurar = Resp(comAcao.Receber(Origem + "/", Cmd("atualizacao.procurar", dados: "{}")));
            Exige((bool)respProcurar["ok"]! && respProcurar["dados"]!.ToJsonString() == "{\"resultado\":\"procurando\"}", "atualizacao.procurar responde o aceite: " + respProcurar.ToJsonString());
            Exige(fp.Procuradas == 1, "a ação de procurar roda uma vez: " + fp.Procuradas);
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
            Exige(DiagnosticoDaPonte.Motivos.SequenceEqual(["marcou", "falhaGrave", "problemaNaLive", "pedidoDeAmigo", "outro"]) && DiagnosticoDaPonte.Acoes.SequenceEqual(["marcar", "copiarRelatorio", "abrirPastaLogs"]), "motivos e ações");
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
            Exige(fonte.Acoes.SequenceEqual(["marcar", "copiarRelatorio", "abrirPastaLogs"]), "a fonte recebeu as três, na ordem");
            foreach (var ruim in new[] { "{}", "{\"acao\":\"apagar\"}", "{\"acao\":\"sobre\"}", "{\"acao\":\"verEnviado\"}", "{\"acao\":\"Marcar\"}", "{\"acao\":\"abrirPasta\"}", "{\"acao\":\"\"}", "{\"acao\":null}", "{\"acao\":3}", "{\"acao\":\"../x\"}", "{\"acao\":\"marcar \"}", "[]" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("diag.acao", dados: ruim)), Ponte.Motivo.RequisicaoInvalida);
            ExigeErro(ponte.Receber(Origem + "/", "{\"v\":1,\"id\":\"c1\",\"tipo\":\"diag.acao\"}"), Ponte.Motivo.RequisicaoInvalida);
            Exige(fonte.Acoes.Count == 3, "ação fora da lista não chega à fonte");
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
            Exige((bool)r["ok"]! && (bool)r["dados"]!["valor"]! && fonte.Definidas.SequenceEqual([("soQuandoMarcarSerie", (object)true)]), $"soQuandoMarcarSerie edita: {r.ToJsonString()}");
            ExigeErro(ponte.Receber(Origem + "/", Cmd("config.definir", dados: "{\"chave\":\"soQuandoMarcarSerie\",\"valor\":\"sim\"}")), Ponte.Motivo.ValorInvalido);
            ExigeErro(ponte.Receber(Origem + "/", Cmd("config.definir", dados: "{\"chave\":\"telemetriaModo\",\"valor\":true}")), Ponte.Motivo.ChaveDesconhecida); // o modo vai por diag.definirModo, não por aqui
            var valores = (JsonObject)Resp(ponte.Receber(Origem + "/", Cmd("config.obter", dados: "{}")))["dados"]!["valores"]!;
            Exige((bool)valores["soQuandoMarcarSerie"]!, "config.obter devolve a chave nova");
            // irPara: o que a fonte pedir (quando ela esquece é com o app), só no config.obter e só se for uma das abas da web
            string? pedida = "diagnostico";
            var f = new FonteDeConfigDoCaso();
            var p2 = new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null, new FonteDeConfig(() => f.Valores, () => f.Bloqueadas, f.Definir, f.AbrirTela, f.Categoria, () => { var a = pedida; pedida = null; return a; }));
            var d1 = (JsonObject)Resp(p2.Receber(Origem + "/", Cmd("config.obter", dados: "{}")))["dados"]!;
            Exige(d1.ContainsKey("irPara") && (string)d1["irPara"]! == "diagnostico", $"a primeira leitura traz o irPara: {d1.ToJsonString()}");
            var d2 = (JsonObject)Resp(p2.Receber(Origem + "/", Cmd("config.obter", dados: "{}")))["dados"]!;
            Exige(!d2.ContainsKey("irPara"), "a fonte que esqueceu o pedido não o repete");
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

        RegistrarAtelie(caso); // o Ateliê (spec 057): CasosDoAtelie.cs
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
            int enfeites = asm.GetManifestResourceNames().Count(n => n.StartsWith("Streemu.Web.enfeites/", StringComparison.Ordinal));
            Exige(RecursosWeb.Caminhos.Count() == 3 + enfeites, "a lista fechada tem os três caminhos da interface e as imagens dos enfeites embutidas");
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
        RegistrarBarra(caso);
    }

    // ---------------------------------------------------------------- o Perfil da casca (F7): comandos, escolha otimista, fichário e leitura do servidor

    const string MeuId = "c-aaaaaaaaaaaa", AmigoId = "c-bbbbbbbbbbbb";

    /// <summary>Uma conta de mentira cujas respostas já vêm prontas (tarefas completas): o Perfil roda inteiro na thread do caso, sem rede.</summary>
    sealed class ContaDoPerfilDoCaso : IContaDoPerfil
    {
        public bool TemConta { get; set; } = true;
        public string? ContaId { get; set; } = MeuId;
        public ResultadoVisual Visual = new(FalhaDoVisual.Nenhuma, Itens: ["mumu-convencida", "mumu-shiny"], Insignia: "mumu-convencida", Insignias07: true,
            Niveis: new Dictionary<string, int> { ["mumu-convencida"] = 7, ["mumu-shiny"] = 12 }, NivelConta: 7, FracaoConta: 0.42, Molduras: new Dictionary<string, int> { ["mumu-shiny"] = 8 });
        public ResultadoVisual? RespostaDaEscolha; // nulo = devolve o Visual com a escolha aplicada
        public ResultadoFichario Fichario = new(FalhaDoVisual.Nenhuma, Insignias: ["mumu-shiny"], EmUso: "mumu-shiny", Niveis: new Dictionary<string, int> { ["mumu-shiny"] = 14 }, NivelConta: 11);
        public int Leituras, LeiturasDeFichario;
        public readonly List<(string Corpo, int? Moldura, string? De)> Escolhas = [];
        public TaskCompletionSource<ResultadoVisual>? LeituraEmVoo; // se posto, a PRÓXIMA leitura fica esperando por ele (leitura em voo na hora do envio recusado)
        public Task<ResultadoVisual> ObterVisualAsync()
        {
            Leituras++;
            if (LeituraEmVoo is { } voo) { LeituraEmVoo = null; return voo.Task; }
            return Task.FromResult(Visual);
        }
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
        public readonly List<string[]> Destaques = [];
        public ResultadoVisual? RespostaDoDestaque; // nulo = o servidor aceita e guarda
        public TaskCompletionSource<ResultadoVisual>? DestaqueEmVoo; // se posto, o envio do destaque fica esperando por ele (corrida entre contas)
        public Task<ResultadoVisual> DefinirDestaqueAsync(IReadOnlyList<string> ids)
        {
            Destaques.Add(ids.ToArray());
            if (DestaqueEmVoo != null) return DestaqueEmVoo.Task;
            if (RespostaDoDestaque != null) return Task.FromResult(RespostaDoDestaque);
            Visual = Visual with { Destaque = ids.Count > 0 ? ids : null };
            return Task.FromResult(new ResultadoVisual(FalhaDoVisual.Nenhuma, Destaque: Visual.Destaque));
        }
        public readonly List<string[]> Vistas = [];
        public ResultadoVisual? RespostaDasVistas; // nulo = o servidor aceita e devolve o que ainda é novo
        public TaskCompletionSource<ResultadoVisual>? VistaEmVoo; // se posto, o aviso fica esperando por ele (POST que demora)
        public Task<ResultadoVisual> MarcarVistasAsync(IReadOnlyList<string> ids)
        {
            Vistas.Add(ids.ToArray());
            if (VistaEmVoo != null) return VistaEmVoo.Task;
            if (RespostaDasVistas != null) return Task.FromResult(RespostaDasVistas);
            Visual = Visual with { Novas = (Visual.Novas ?? []).Where(n => !ids.Contains(n)).ToList() };
            return Task.FromResult(new ResultadoVisual(FalhaDoVisual.Nenhuma, Novas: Visual.Novas));
        }
        public readonly List<string> PedidosDoAtelie = [];
        public ResultadoAtelie RespostaDoAtelie = new(FalhaDoVisual.Outra, "Faltam retalhos para isso.");
        public TaskCompletionSource<ResultadoAtelie>? AtelieEmVoo; // se posto, o pedido fica esperando por ele (a resposta só sai depois do servidor)
        public Task<ResultadoAtelie> FazerNoAtelieAsync(JsonObject corpo)
        {
            PedidosDoAtelie.Add(corpo.ToJsonString());
            return AtelieEmVoo?.Task ?? Task.FromResult(RespostaDoAtelie);
        }
        public readonly List<VisualDoFichario?> VisuaisDoFichario = [];
        public ResultadoVisual? RespostaDoVisualDoFichario; // nulo = o servidor aceita e guarda
        public Task<ResultadoVisual> DefinirFicharioVisualAsync(VisualDoFichario? visual)
        {
            VisuaisDoFichario.Add(visual);
            if (RespostaDoVisualDoFichario != null) return Task.FromResult(RespostaDoVisualDoFichario);
            Visual = Visual with { FicharioVisual = visual is { Vazio: false } ? visual : null };
            return Task.FromResult(new ResultadoVisual(FalhaDoVisual.Nenhuma, FicharioVisual: Visual.FicharioVisual));
        }
        public readonly List<string[]> Ordens = [];
        public ResultadoVisual? RespostaDaOrdem; // nulo = o servidor aceita e guarda
        public TaskCompletionSource<ResultadoVisual>? OrdemEmVoo; // se posto, o PRÓXIMO envio da ordem fica esperando por ele
        public bool OrdemLanca;
        public Task<ResultadoVisual> DefinirFicharioOrdemAsync(IReadOnlyList<string> ids)
        {
            Ordens.Add(ids.ToArray());
            if (OrdemLanca) throw new InvalidOperationException("falha do caso");
            if (OrdemEmVoo is { } voo) { OrdemEmVoo = null; return voo.Task; }
            if (RespostaDaOrdem != null) return Task.FromResult(RespostaDaOrdem);
            Visual = Visual with { OrdemNaConta = true, Ordem = ids.ToList() };
            return Task.FromResult(new ResultadoVisual(FalhaDoVisual.Nenhuma, OrdemNaConta: true, Ordem: ids.ToList()));
        }
    }

    /// <summary>Uma fonte de insígnias para o fichário web: duas que a conta de mentira tem, uma sem dona e com dica, e uma secreta.</summary>
    sealed class FonteDoFicharioWeb : IFonteDeInsignias
    {
        public IReadOnlyList<InsigniaDoCatalogo> Catalogo() =>
        [
            new("mumu-convencida", "Mumu convencida", "Frase.", Streemu.Ui.Insignias.CatalogoDeInsignias.RaridadeDaInsignia.Rara, "Dica da convencida."),
            new("mumu-shiny", "Mumu brilhante", "Frase.", Streemu.Ui.Insignias.CatalogoDeInsignias.RaridadeDaInsignia.Unica),
            new("mumu-miojo", "Mumu Miojo", "Frase.", null, "Abra três lives.", RaridadeDoCatalogo: Streemu.Ui.Insignias.CatalogoDeInsignias.RaridadeDaInsignia.Incomum),
            new("mumu-secreta", "Mumu secreta", "Frase.", null, "Não conte.", Secreta: true, RaridadeDoCatalogo: Streemu.Ui.Insignias.CatalogoDeInsignias.RaridadeDaInsignia.Rara),
            new("mumu-especial", "Nome que a especial não entrega", "Frase.", null, "Só em festa.", RaridadeDoCatalogo: Streemu.Ui.Insignias.CatalogoDeInsignias.RaridadeDaInsignia.Rara, Especial: true),
        ];
        public string? Manifesto(string id) => null;
        public byte[]? Arquivo(string id, string nome) => null;
    }

    /// <summary>Uma fonte com uma secreta com manifesto e camada, uma comum com manifesto que não é JSON e uma com manifesto que é texto vazio.</summary>
    sealed class FonteComSecretaEManifestoRuim : IFonteDeInsignias
    {
        public IReadOnlyList<InsigniaDoCatalogo> Catalogo() =>
        [
            new("mumu-shiny", "Mumu brilhante", "Frase.", Streemu.Ui.Insignias.CatalogoDeInsignias.RaridadeDaInsignia.Unica),
            new("mumu-secreta", "Mumu secreta", "Frase secreta.", Streemu.Ui.Insignias.CatalogoDeInsignias.RaridadeDaInsignia.Rara, "Não conte.", Secreta: true),
            new("mumu-torta", "Mumu torta", "Frase.", Streemu.Ui.Insignias.CatalogoDeInsignias.RaridadeDaInsignia.Comum),
        ];
        public int LeiturasDoManifestoRuim;
        public string? Manifesto(string id)
        {
            if (id == "mumu-torta") { LeiturasDoManifestoRuim++; return "{isto nao e json"; }
            return id is "mumu-shiny" or "mumu-secreta" ? "{\"camadas\":[{\"arquivo\":\"fundo.webp\"}]}" : null;
        }
        public byte[]? Arquivo(string id, string nome) => nome == "fundo.webp" && id is "mumu-shiny" or "mumu-secreta" ? [1, 2, 3, 4] : null;
    }

    /// <summary>Uma fonte com a Mumu brilhante com camadas (e uma que só acende) e a convencida só com a miniatura.</summary>
    sealed class FonteComCamadas : IFonteDeInsignias
    {
        public IReadOnlyList<InsigniaDoCatalogo> Catalogo() =>
        [
            new("mumu-convencida", "Mumu convencida", "Frase.", null),
            new("mumu-shiny", "Mumu brilhante", "Frase.", Streemu.Ui.Insignias.CatalogoDeInsignias.RaridadeDaInsignia.Unica),
        ];
        public string? Manifesto(string id) => id == "mumu-shiny" ? "{\"camadas\":[{\"arquivo\":\"fundo.webp\"},{\"arquivo\":\"mumu.webp\"},{\"arquivo\":\"luz.webp\",\"aceso\":true}]}" : null;
        public byte[]? Arquivo(string id, string nome) => id == "mumu-shiny" && nome == "fundo.webp" ? [1, 2, 3, 4] : id == "mumu-convencida" && nome == "miniatura.png" ? [9, 9] : null;
    }

    /// <summary>Uma fonte com a Mumu brilhante de 14 camadas: a carta do fichário corta em 12 (Ponte.MaxCamadasDaCarta).</summary>
    sealed class FonteCom14Camadas : IFonteDeInsignias
    {
        public IReadOnlyList<InsigniaDoCatalogo> Catalogo() => [new("mumu-shiny", "Mumu brilhante", "Frase.", Streemu.Ui.Insignias.CatalogoDeInsignias.RaridadeDaInsignia.Unica)];
        public string? Manifesto(string id) => id == "mumu-shiny" ? "{\"camadas\":[" + string.Join(",", Enumerable.Range(1, 14).Select(n => "{\"arquivo\":\"c" + n.ToString("00") + ".webp\"}")) + "]}" : null;
        public byte[]? Arquivo(string id, string nome) => id == "mumu-shiny" ? [1, 2, 3, 4] : null;
    }

    /// <summary>Uma fonte com uma insígnia só (sem arte embutida) cuja miniatura o caso troca no meio.</summary>
    sealed class FonteDeArte : IFonteDeInsignias
    {
        public byte[] Png = [];
        public IReadOnlyList<InsigniaDoCatalogo> Catalogo() => [new("arte-teste-x", "Arte teste", "Frase.", null)];
        public string? Manifesto(string id) => null;
        public byte[]? Arquivo(string id, string nome) => id == "arte-teste-x" && nome == "miniatura.png" ? Png : null;
    }

    sealed class SalaDoCaso
    {
        public List<PessoaDaSala> Pessoas = [new(AmigoId, "Lia", new VisualPublico("mumu-shiny", null, 14, null, 16), true), new("c-cccccccccccc", "Ana", null, false), new("c-dddddddddddd", "Bia", null, true)];
        public readonly List<string> Avisos = [];
        public DateTime Agora = new(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
        public readonly Dictionary<string, IReadOnlyList<string>> Ordens = new();
        public readonly HashSet<string> Pendentes = new(StringComparer.Ordinal);
    }

    static (PerfilDaCasca Perfil, ContaDoPerfilDoCaso Conta, SalaDoCaso Sala) NovoPerfil(bool liberado = true)
    {
        var conta = new ContaDoPerfilDoCaso();
        var sala = new SalaDoCaso();
        return (PerfilSobre(conta, sala, liberado), conta, sala);
    }

    /// <summary>Um Perfil novo sobre a mesma conta e o mesmo "estado salvo" (a <paramref name="sala"/>): é como o app depois de reiniciar.</summary>
    static PerfilDaCasca PerfilSobre(ContaDoPerfilDoCaso conta, SalaDoCaso sala, bool liberado = true) =>
        PerfilDaCasca.Criar(new PerfilDaCasca.Ligacoes(() => conta, () => sala.Pessoas, () => "Mimi", id => id == null ? "data:image/png;base64,AAAA" : null,
            () => new VisualPublico("mumu-convencida", null, 7, null, 7), () => liberado, (quem, id) => sala.Avisos.Add(quem + ":" + id), () => sala.Agora, () => false,
            id => sala.Ordens.TryGetValue(id, out var o) ? o : [], (id, o) => sala.Ordens[id] = o,
            OrdemPendente: sala.Pendentes.Contains, MarcarOrdemPendente: (id, p) => { if (p) sala.Pendentes.Add(id); else sala.Pendentes.Remove(id); }));

    /// <summary>Roda um caso da ordem na conta sem espera entre envios (salvo se o caso pedir) e sem SynchronizationContext, para as continuações não dependerem de um laço de mensagens.</summary>
    static void CasoDaOrdem(Action corpo, TimeSpan? intervalo = null)
    {
        var contexto = SynchronizationContext.Current;
        var antes = PerfilDaCasca.IntervaloEntreEnviosDaOrdem;
        try
        {
            SynchronizationContext.SetSynchronizationContext(null);
            PerfilDaCasca.IntervaloEntreEnviosDaOrdem = intervalo ?? TimeSpan.Zero;
            corpo();
        }
        finally { PerfilDaCasca.IntervaloEntreEnviosDaOrdem = antes; SynchronizationContext.SetSynchronizationContext(contexto); }
    }

    static void RegistrarOrdemNaConta(Action<string, Action> caso)
    {
        string[] Ab = ["mumu-shiny", "mumu-convencida"], Ba = ["mumu-convencida", "mumu-shiny"];
        void NoServidor(ContaDoPerfilDoCaso c, IReadOnlyList<string>? ordem) => c.Visual = c.Visual with { OrdemNaConta = true, Ordem = ordem };
        IReadOnlyList<string> NaPagina(PerfilDaCasca p) => p.Fichario("eu").Ordem!;
        // insígnias que a CONTA tem e a fonte do app não conhece (catálogo que ainda não carregou, app antigo)
        const string Fora = "insignia-so-do-catalogo", Outra = "outra-so-do-catalogo";
        void ComForaDaFonte(ContaDoPerfilDoCaso c) => c.Visual = c.Visual with { Itens = ["mumu-convencida", "mumu-shiny", Fora] };

        caso("web-fichario-ordem-encaixa-na-antiga", () =>
        {
            void Confere(string[] antiga, string[] nova, string[] esperada, int teto = 500)
            {
                var r = PerfilDaCasca.EncaixarNaOrdem(antiga, nova, teto);
                Exige(r.SequenceEqual(esperada), $"[{string.Join(",", antiga)}] + [{string.Join(",", nova)}] = [{string.Join(",", r)}], esperava [{string.Join(",", esperada)}]");
            }
            Confere(["c", "h1", "h2", "s", "h3"], ["s", "c"], ["s", "h1", "h2", "c", "h3"]);
            Confere(["c", "s"], ["s", "n", "c"], ["s", "n", "c"]); // id que a antiga não tinha: as vagas são preenchidas na sequência e a sobra vai no fim
            Confere(["h", "a"], ["n", "a"], ["h", "n", "a"]);
            Confere([], ["a", "b"], ["a", "b"]);
            Confere(["a", "h", "b"], [], ["a", "h", "b"]);
            Confere(["a", "b", "c"], ["c", "b", "a"], ["c", "b", "a"]);
            Confere(["a", "h", "b"], ["b", "a"], ["b", "h"], 2);
        });

        caso("web-fichario-ordem-catalogo-carrega-antes-do-arrasto", () => CasoDaOrdem(() =>
        {
            var original = FonteDeInsignias.Atual;
            try
            {
                var (perfil, conta, sala) = NovoPerfil();
                conta.Visual = conta.Visual with { Itens = ["mumu-convencida", "mumu-shiny", "mumu-miojo"] };
                NoServidor(conta, ["mumu-convencida", "mumu-miojo", "mumu-shiny"]);
                perfil.Obter();
                Exige(NaPagina(perfil).SequenceEqual(Ba), "antes do catálogo a página não mostra a terceira");
                FonteDeInsignias.Atual = new FonteDoFicharioWeb(); // o catálogo carregou depois de a página ler
                var r = perfil.Ordenar(Ab).Fichario!; // a página ainda manda só as duas que mostrava
                string[] esperada = ["mumu-shiny", "mumu-miojo", "mumu-convencida"];
                Exige(sala.Ordens[MeuId].SequenceEqual(esperada) && conta.Ordens.Count == 1 && conta.Ordens[0].SequenceEqual(esperada), "a recém-conhecida fica no lugar: " + string.Join(",", sala.Ordens[MeuId]));
                Exige(r.Ordem!.SequenceEqual(esperada), "e a resposta já a mostra");
                Exige(perfil.Ordenar([]).Fichario!.Ordem!.Count == 0 && sala.Ordens[MeuId].Count == 0 && conta.Ordens[^1].Length == 0, "a lista vazia de propósito continua limpando");
            }
            finally { FonteDeInsignias.Atual = original; }
        }));

        caso("web-fichario-ordem-carta-nova-fica-no-lugar", () => CasoDaOrdem(() =>
        {
            var original = FonteDeInsignias.Atual;
            try
            {
                FonteDeInsignias.Atual = new FonteDoFicharioWeb();
                var (perfil, conta, sala) = NovoPerfil();
                conta.Visual = conta.Visual with { Itens = ["mumu-convencida", "mumu-shiny", "mumu-miojo"], Novas = ["mumu-miojo"] };
                NoServidor(conta, ["mumu-miojo", "mumu-convencida", "mumu-shiny"]); // arrumada em outro aparelho, onde ela já foi virada
                perfil.Obter();
                var r = perfil.Ordenar(Ab).Fichario!;
                string[] esperada = ["mumu-miojo", "mumu-shiny", "mumu-convencida"];
                Exige(r.Ordem!.SequenceEqual(Ab), "a carta ainda não virada não entra na ordem da página");
                Exige(sala.Ordens[MeuId].SequenceEqual(esperada) && conta.Ordens.Count == 1 && conta.Ordens[0].SequenceEqual(esperada), "e fica no lugar: " + string.Join(",", sala.Ordens[MeuId]));
            }
            finally { FonteDeInsignias.Atual = original; }
        }));

        caso("web-fichario-ordem-conta-migracao-nao-corta-o-que-o-app-nao-mostra", () => CasoDaOrdem(() =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            ComForaDaFonte(conta);
            NoServidor(conta, null);
            string[] local = ["mumu-shiny", Fora, "mumu-convencida"];
            sala.Ordens[MeuId] = local;
            perfil.Obter();
            Exige(conta.Ordens.Count == 1 && conta.Ordens[0].SequenceEqual(local), "a migração leva tudo o que a conta tem: " + string.Join(",", conta.Ordens.SelectMany(o => o)));
            Exige(sala.Ordens[MeuId].SequenceEqual(local), "a cópia local não é cortada pela resposta");
            Exige(NaPagina(perfil).SequenceEqual(Ab), "a página só recebe o que mostra");
        }));

        caso("web-fichario-ordem-conta-pendencia-nao-corta-o-que-o-app-nao-mostra", () => CasoDaOrdem(() =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            ComForaDaFonte(conta);
            NoServidor(conta, Ab);
            string[] local = [Fora, "mumu-convencida", "mumu-shiny"];
            sala.Ordens[MeuId] = local;
            sala.Pendentes.Add(MeuId); // ficou de antes de reiniciar
            perfil.Obter();
            Exige(conta.Ordens.Count == 1 && conta.Ordens[0].SequenceEqual(local) && sala.Ordens[MeuId].SequenceEqual(local) && sala.Pendentes.Count == 0, "o reenvio leva tudo: " + string.Join(",", conta.Ordens.SelectMany(o => o)));
        }));

        caso("web-fichario-ordem-conta-arrasto-mantem-o-que-o-app-nao-mostra", () => CasoDaOrdem(() =>
        {
            foreach (var antigo in new[] { false, true })
            {
                var (perfil, conta, sala) = NovoPerfil();
                ComForaDaFonte(conta);
                if (antigo) sala.Ordens[MeuId] = ["mumu-convencida", Fora, "mumu-shiny"]; else NoServidor(conta, ["mumu-convencida", Fora, "mumu-shiny"]);
                perfil.Obter();
                var r = perfil.Ordenar(Ab).Fichario!;
                string[] esperada = ["mumu-shiny", Fora, "mumu-convencida"];
                Exige(r.Ordem!.SequenceEqual(Ab), "a escondida não vai à página");
                Exige(sala.Ordens[MeuId].SequenceEqual(esperada), "e fica na cópia local, no mesmo lugar: " + string.Join(",", sala.Ordens[MeuId]));
                Exige(antigo ? conta.Ordens.Count == 0 : conta.Ordens.Count == 1 && conta.Ordens[0].SequenceEqual(esperada), "no POST vai no mesmo lugar (servidor antigo não recebe nada)");
            }
        }));

        caso("web-fichario-ordem-conta-sem-nenhuma-da-fonte-nao-manda-vazio", () => CasoDaOrdem(() =>
        {
            string[] local = [Outra, Fora];
            foreach (var pendente in new[] { true, false })
            {
                var (perfil, conta, sala) = NovoPerfil();
                conta.Visual = conta.Visual with { Itens = [Fora, Outra], Insignia = null };
                NoServidor(conta, pendente ? [Fora] : null);
                sala.Ordens[MeuId] = local;
                if (pendente) sala.Pendentes.Add(MeuId);
                perfil.Obter();
                Exige(conta.Ordens.Count == 1 && conta.Ordens[0].SequenceEqual(local) && sala.Ordens[MeuId].SequenceEqual(local), $"pendente={pendente}: vai a ordem inteira, nunca []: {conta.Ordens.Count} envio(s), {string.Join(",", conta.Ordens.SelectMany(o => o))}");
            }
        }));

        caso("web-fichario-ordem-conta-servidor-antigo", () => CasoDaOrdem(() =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            sala.Ordens[MeuId] = Ab;
            perfil.Obter();
            Exige(NaPagina(perfil).SequenceEqual(Ab), "sem o campo vale a local");
            Exige(perfil.Ordenar(Ba).Fichario!.Ordem!.SequenceEqual(Ba), "ordenar responde na hora");
            sala.Agora += TimeSpan.FromSeconds(61);
            perfil.Obter();
            Exige(conta.Ordens.Count == 0 && sala.Pendentes.Count == 0 && sala.Ordens[MeuId].SequenceEqual(Ba), "servidor antigo: nenhum envio, nenhuma pendência, a local fica");
        }));

        caso("web-fichario-ordem-conta-migracao", () => CasoDaOrdem(() =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            NoServidor(conta, null);
            perfil.Obter();
            Exige(conta.Ordens.Count == 0, "sem ordem local não há o que migrar");

            (perfil, conta, sala) = NovoPerfil();
            NoServidor(conta, null);
            sala.Ordens[MeuId] = ["mumu-shiny", "nao-tenho-esta", "mumu-convencida"];
            conta.RespostaDaOrdem = new ResultadoVisual(FalhaDoVisual.SemRede);
            perfil.Obter();
            Exige(conta.Ordens.Count == 1 && conta.Ordens[0].SequenceEqual(Ab), "migra a local, só com o que a conta tem");
            Exige(sala.Pendentes.Count == 0, "a migração não marca pendência");
            conta.RespostaDaOrdem = null;
            sala.Agora += TimeSpan.FromSeconds(61);
            perfil.Obter();
            Exige(conta.Ordens.Count == 2, "falhou e o servidor ainda diz null: tenta de novo na leitura seguinte");
            sala.Agora += TimeSpan.FromSeconds(61);
            perfil.Obter();
            Exige(conta.Ordens.Count == 2 && sala.Ordens[MeuId].SequenceEqual(Ab), "com a ordem já na conta não migra de novo");
        }));

        caso("web-fichario-ordem-conta-vale-a-do-servidor", () => CasoDaOrdem(() =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            sala.Ordens[MeuId] = Ab;
            NoServidor(conta, Ba);
            perfil.Obter();
            Exige(NaPagina(perfil).SequenceEqual(Ba) && sala.Ordens[MeuId].SequenceEqual(Ba) && conta.Ordens.Count == 0, "havendo as duas vale a do servidor, gravada na cópia local");
            NoServidor(conta, []);
            sala.Agora += TimeSpan.FromSeconds(61);
            perfil.Obter();
            Exige(sala.Ordens[MeuId].Count == 0 && NaPagina(perfil).Count == 0 && conta.Ordens.Count == 0, "lista vazia do servidor vale e não migra");
        }));

        caso("web-fichario-ordem-conta-reordenar-envia", () => CasoDaOrdem(() =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            NoServidor(conta, []);
            perfil.Obter();
            sala.Avisos.Clear();
            Exige(perfil.Ordenar(Ba).Fichario!.Ordem!.SequenceEqual(Ba), "responde na hora");
            Exige(conta.Ordens.Count == 1 && conta.Ordens[0].SequenceEqual(Ba) && sala.Pendentes.Count == 0, "enviou e a pendência saiu");
            Exige(!sala.Avisos.Contains("eu:"), "o servidor guardou o mesmo que a tela mostra: sem aviso");
            conta.RespostaDaOrdem = new ResultadoVisual(FalhaDoVisual.Nenhuma, OrdemNaConta: true, Ordem: ["mumu-shiny"]);
            perfil.Ordenar(Ab);
            Exige(sala.Ordens[MeuId].SequenceEqual(["mumu-shiny"]) && sala.Avisos.Contains("eu:"), "o servidor devolveu outra: vale a dele e a página é avisada");
        }));

        caso("web-fichario-ordem-conta-varios-arrastos", () => CasoDaOrdem(() =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            NoServidor(conta, []);
            perfil.Obter();
            perfil.Ordenar(Ab);
            Exige(conta.Ordens.Count == 1, "o primeiro sai na hora");
            perfil.Ordenar(Ba);
            perfil.Ordenar(Ab); // diferente do primeiro que esperava: se fosse ele a sair, o caso pega
            Exige(conta.Ordens.Count == 1 && sala.Pendentes.Contains(MeuId), "os seguintes esperam o intervalo");
            Exige(SpinWait.SpinUntil(() => !sala.Pendentes.Contains(MeuId), 5000), "o último envio não saiu");
            Exige(conta.Ordens.Count == 2 && conta.Ordens[1].SequenceEqual(Ab), "vários arrastos viram o primeiro e o último");
        }, TimeSpan.FromMilliseconds(400)));

        caso("web-fichario-ordem-conta-um-pedido-por-vez", () => CasoDaOrdem(() =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            NoServidor(conta, []);
            perfil.Obter();
            var voo = conta.OrdemEmVoo = new TaskCompletionSource<ResultadoVisual>();
            perfil.Ordenar(Ab);
            perfil.Ordenar(Ab);
            perfil.Ordenar(Ba);
            Exige(conta.Ordens.Count == 1, "com um envio em voo nada mais sai");
            voo.SetResult(new ResultadoVisual(FalhaDoVisual.Nenhuma, OrdemNaConta: true, Ordem: Ab));
            Exige(conta.Ordens.Count == 2 && conta.Ordens[1].SequenceEqual(Ba) && sala.Ordens[MeuId].SequenceEqual(Ba) && sala.Pendentes.Count == 0, "depois sai só o último, e a resposta antiga não passa por cima");
        }));

        caso("web-fichario-ordem-conta-falha-mantem-e-reenvia", () => CasoDaOrdem(() =>
        {
            foreach (var excecao in new[] { false, true })
            {
                var (perfil, conta, sala) = NovoPerfil();
                NoServidor(conta, Ab);
                perfil.Obter();
                if (excecao) conta.OrdemLanca = true; else conta.RespostaDaOrdem = new ResultadoVisual(FalhaDoVisual.SemRede, "Sem conexão com o servidor.");
                perfil.Ordenar(Ba);
                Exige(sala.Ordens[MeuId].SequenceEqual(Ba) && sala.Pendentes.Contains(MeuId) && perfil.Obter().Nota == null, "a local fica, a pendência fica e não há nota");
                Exige(conta.Ordens.Count == 1, "sem laço de reenvio");
                conta.OrdemLanca = false; conta.RespostaDaOrdem = null;
                sala.Agora += TimeSpan.FromSeconds(61);
                perfil.Obter();
                Exige(conta.Ordens.Count == 2 && conta.Ordens[1].SequenceEqual(Ba) && sala.Pendentes.Count == 0 && sala.Ordens[MeuId].SequenceEqual(Ba), "a leitura seguinte reenvia (a do servidor não passa por cima)");
            }
        }));

        caso("web-fichario-ordem-conta-pendencia-sobrevive-ao-reinicio", () => CasoDaOrdem(() =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            NoServidor(conta, Ab);
            perfil.Obter();
            conta.RespostaDaOrdem = new ResultadoVisual(FalhaDoVisual.SemRede);
            perfil.Ordenar(Ba);
            conta.RespostaDaOrdem = null;
            var novo = PerfilSobre(conta, sala);
            novo.Obter();
            Exige(conta.Ordens.Count == 2 && conta.Ordens[1].SequenceEqual(Ba) && sala.Ordens[MeuId].SequenceEqual(Ba) && sala.Pendentes.Count == 0, "a pendência salva ganha da ordem do servidor");
        }));

        caso("web-fichario-ordem-conta-leitura-velha-nao-desfaz", () => CasoDaOrdem(() =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            NoServidor(conta, Ab);
            perfil.Obter();
            var velha = conta.Visual;
            // a leitura sai antes do arrasto e volta depois
            var leitura = conta.LeituraEmVoo = new TaskCompletionSource<ResultadoVisual>();
            sala.Agora += TimeSpan.FromSeconds(61);
            perfil.Obter();
            perfil.Ordenar(Ba);
            leitura.SetResult(velha);
            Exige(sala.Ordens[MeuId].SequenceEqual(Ba), "a leitura velha não desfaz o arrasto");
            // a leitura sai com o envio em voo e volta depois de o envio terminar
            var envio = conta.OrdemEmVoo = new TaskCompletionSource<ResultadoVisual>();
            perfil.Ordenar(Ab);
            velha = conta.Visual;
            leitura = conta.LeituraEmVoo = new TaskCompletionSource<ResultadoVisual>();
            sala.Agora += TimeSpan.FromSeconds(61);
            perfil.Obter();
            envio.SetResult(new ResultadoVisual(FalhaDoVisual.Nenhuma, OrdemNaConta: true, Ordem: Ab));
            leitura.SetResult(velha);
            Exige(sala.Ordens[MeuId].SequenceEqual(Ab) && sala.Pendentes.Count == 0, "a leitura que saiu antes da conclusão do envio é descartada");
        }));

        caso("web-fichario-ordem-conta-troca-de-conta-no-meio", () => CasoDaOrdem(() =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            NoServidor(conta, Ab);
            perfil.Obter();
            var envio = conta.OrdemEmVoo = new TaskCompletionSource<ResultadoVisual>();
            perfil.Ordenar(Ba);
            const string Outra = "c-zzzzzzzzzzzz";
            conta.ContaId = Outra;
            NoServidor(conta, ["mumu-shiny"]);
            perfil.Obter();
            envio.SetResult(new ResultadoVisual(FalhaDoVisual.Nenhuma, OrdemNaConta: true, Ordem: []));
            Exige(sala.Ordens[MeuId].SequenceEqual(Ba) && sala.Pendentes.SetEquals([MeuId]), "a resposta da conta antiga não mexe nela: a pendência fica para quando ela voltar");
            Exige(sala.Ordens[Outra].SequenceEqual(["mumu-shiny"]), "a conta nova fica com a dela");
            perfil.Ordenar(Ab);
            Exige(conta.Ordens.Count == 2 && conta.Ordens[1].SequenceEqual(Ab) && sala.Pendentes.SetEquals([MeuId]), "e envia normalmente (a trava da antiga não fica)");
        }));

        caso("web-fichario-ordem-conta-403-sem-laco", () => CasoDaOrdem(() =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            NoServidor(conta, Ab);
            perfil.Obter();
            conta.RespostaDaOrdem = new ResultadoVisual(FalhaDoVisual.ItemIndisponivel);
            int leituras = conta.Leituras;
            perfil.Ordenar(Ba); // com a conta de mentira a recusa já chega dentro do pedido
            for (int i = 0; i < 5; i++) perfil.Obter(); // a página pedindo de novo
            Exige(conta.Leituras == leituras + 1 && conta.Ordens.Count == 2, $"uma releitura e um reenvio, e para: {conta.Leituras - leituras} leituras, {conta.Ordens.Count} envios");
            Exige(sala.Ordens[MeuId].SequenceEqual(Ba) && sala.Pendentes.Contains(MeuId), "a local e a pendência ficam");
        }));

        caso("web-fichario-abrir-rele-depois-de-5s", () => CasoDaOrdem(() =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            var ponte = PonteComPerfil(perfil, () => "fichario");
            JsonNode Abrir(string id = "eu") => Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + id + "\"}")))["dados"]!;
            NoServidor(conta, Ab);
            perfil.Obter();
            sala.Agora += TimeSpan.FromSeconds(4);
            Abrir();
            Exige(conta.Leituras == 1, "antes de 5 s não relê");
            NoServidor(conta, Ba); // arrumada em outro aparelho
            sala.Agora += TimeSpan.FromSeconds(2);
            Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")));
            Exige(conta.Leituras == 1, "o conta.visual.obter (a barra o pede sempre) segue nos 60 s");
            perfil.Ordenar(Ab); perfil.Destacar(["mumu-shiny"]); perfil.DefinirVisualDoFichario(null);
            Exige(conta.Leituras == 1, "as respostas de ordenar, destacar e do visual não disparam leitura");
            NoServidor(conta, Ba);
            var r = Abrir(MeuId);
            Exige(conta.Leituras == 2 && r["ordem"]!.AsArray().Select(x => (string)x!).SequenceEqual(Ba), "abrir o próprio depois de 5 s relê e mostra a ordem da conta: " + r.ToJsonString());
            sala.Agora += TimeSpan.FromSeconds(10);
            Abrir(AmigoId);
            Exige(conta.Leituras == 2, "o fichário de um amigo não relê a minha conta");
            conta.Visual = new ResultadoVisual(FalhaDoVisual.SemRede);
            Abrir();
            sala.Agora += TimeSpan.FromSeconds(10);
            Abrir();
            Exige(conta.Leituras == 3, "depois de falha vale o prazo de 15 s");
        }));

        caso("web-fichario-ordem-conta-sem-laco-de-leituras", () => CasoDaOrdem(() =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            NoServidor(conta, null);
            sala.Ordens[MeuId] = Ab;
            // a página: a cada perfil.mudou pede o fichário de novo (depois de a leitura terminar, como na ponte)
            void Pagina()
            {
                for (int voltas = 0; sala.Avisos.Contains("eu:"); voltas++)
                {
                    Exige(voltas < 10, $"laço de avisos: {conta.Leituras} leituras, {conta.Ordens.Count} envios");
                    sala.Avisos.Clear();
                    perfil.Fichario("eu");
                }
            }
            perfil.Fichario("eu");
            Pagina();
            Exige(conta.Leituras == 1 && conta.Ordens.Count == 1, "abrir: uma leitura, um envio (a migração)");
            NoServidor(conta, Ba);
            sala.Agora += TimeSpan.FromSeconds(6);
            perfil.Fichario("eu");
            Pagina();
            Exige(conta.Leituras == 2 && conta.Ordens.Count == 1, "reabrir: uma leitura só");
            // uma leitura descartada pela geração (arrasto no meio) não vira rajada
            var velha = conta.Visual;
            var leitura = conta.LeituraEmVoo = new TaskCompletionSource<ResultadoVisual>();
            sala.Agora += TimeSpan.FromSeconds(6);
            perfil.Fichario("eu");
            perfil.Ordenar(Ab);
            leitura.SetResult(velha);
            Pagina();
            Exige(conta.Leituras == 3, "a descartada não se refaz sozinha");
            perfil.Fichario("eu");
            Pagina();
            Exige(conta.Leituras == 4 && sala.Ordens[MeuId].SequenceEqual(Ab), "e quem abre de novo lê uma vez");
        }));
    }


    /// <summary>O modo leve que a ponte de teste informa (o app de verdade usa o <c>IModoLeveDaInsignia</c>).</summary>
    static Func<bool>? ModoLeve;
    /// <summary>O som que a ponte de teste informa (o app de verdade usa o <c>SomDaInsignia</c>: sino e teste automático calam).</summary>
    static Func<bool>? Som;

    static Ponte PonteComPerfil(PerfilDaCasca perfil, Func<string?>? tela = null) =>
        new(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null, null)
        {
            TelaAtual = tela ?? (() => "configuracoes"),
            Perfil = new FonteDePerfil(perfil.Obter, perfil.Escolher, perfil.Membros, perfil.Fichario, perfil.Ordenar, perfil.Carta, perfil.Destacar, ModoLeve == null ? null : () => ModoLeve!(), Som == null ? null : () => Som!(), perfil.DefinirVisualDoFichario, perfil.MarcarVistas),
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
            // barra: cada pessoa leva só o nome da insígnia; a arte vem uma vez por id no mapa `insigniaArtes` (nunca repetida por pessoa)
            var membrosResp = Resp(ponte.Receber(Origem + "/", Cmd("sala.membros", dados: "{}")))["dados"]!;
            var artes = membrosResp["insigniaArtes"]?.AsObject();
            Exige(!string.IsNullOrEmpty((string?)m[2]!["insigniaNome"]) && m[1]!["insigniaNome"] == null && m.All(x => x!["insigniaArte"] == null), "insigniaNome só de quem tem insígnia equipada, e nenhuma pessoa leva a arte: " + m.ToJsonString());
            Exige(artes != null && artes.Count == 1 && ((string?)artes["mumu-shiny"] ?? "").StartsWith("data:image/png;base64,"), "o mapa insigniaArtes leva a arte (data:) uma vez por id de insígnia equipada");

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

        caso("web-perfil-escolher-no-fichario", () =>
        {
            // o fichário aberto pela barra é tela própria da casca ("fichario"), não as Configurações: escolher moldura e usar insígnia vale nas duas
            var (perfil, conta, _) = NovoPerfil();
            var ponte = PonteComPerfil(perfil, () => "fichario");
            Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")));
            var r = Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.escolher", dados: "{\"insignia\":\"mumu-shiny\"}")))["dados"]!;
            Exige((string)r["eu"]!["insignia"]! == "mumu-shiny" && conta.Escolhas.Count == 1, "usar a insígnia no fichário vale e vai ao servidor: " + r.ToJsonString());
            Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.escolher", dados: "{\"molduraDe\":\"mumu-shiny\",\"moldura\":3}")));
            Exige(conta.Escolhas.Count == 2 && conta.Escolhas[1].Moldura == 3, "escolher a moldura no fichário vale");
            ExigeErro(PonteComPerfil(perfil, () => "sala").Receber(Origem + "/", Cmd("conta.visual.escolher", dados: "{\"insignia\":\"mumu-shiny\"}")), "requisicao_invalida");
            Exige(conta.Escolhas.Count == 2, "fora do fichário e das Configurações segue recusado");
        });

        caso("web-arte-ajustada-chega-depois-de-invalidar", () =>
        {
            // a arte por id fica guardada a vida toda: sem Invalidar, uma miniatura ajustada num pacote novo nunca chegava à página
            var original = FonteDeInsignias.Atual;
            try
            {
                var fonte = new FonteDeArte { Png = PngDe(Color.Red) };
                FonteDeInsignias.Atual = fonte;
                ArteParaAPagina.Invalidar();
                var antes = ArteParaAPagina.DaInsignia("arte-teste-x");
                Exige(antes != null && antes.StartsWith("data:image/png;base64,"), "a miniatura da fonte vira data: PNG");
                fonte.Png = PngDe(Color.Blue);
                Exige(ArteParaAPagina.DaInsignia("arte-teste-x") == antes, "guardada: a arte nova não aparece sozinha");
                ArteParaAPagina.Invalidar();
                var depois = ArteParaAPagina.DaInsignia("arte-teste-x");
                Exige(depois != null && depois != antes, "depois de Invalidar a arte ajustada chega");
            }
            finally { FonteDeInsignias.Atual = original; ArteParaAPagina.Invalidar(); }

            static byte[] PngDe(Color cor)
            {
                using var b = new Bitmap(8, 8);
                using (var g = Graphics.FromImage(b)) g.Clear(cor);
                using var m = new MemoryStream();
                b.Save(m, System.Drawing.Imaging.ImageFormat.Png);
                return m.ToArray();
            }
        });

        caso("web-arte-do-pacote-real-chega-e-sem-pacote-cai-na-embutida", () =>
        {
            // o pacote real não tem miniatura.png: a arte do rosto é o arquivo do campo "insignia" do manifesto (fallback insignia-128.png)
            var original = FonteDeInsignias.Atual;
            var pasta = Path.Combine(Path.GetTempPath(), "streemu-arte-pacote-" + Guid.NewGuid().ToString("N"));
            try
            {
                var (privada, publica) = PacotesDeTeste.NovoPar();
                var vermelho = PngDe(Color.FromArgb(255, 220, 20, 20));
                var azul = PngDe(Color.FromArgb(255, 20, 20, 220));
                byte[] Pacote(string manifesto, params (string, byte[])[] a) => PacotesDeTeste.MontarPacote([("manifest.json", Encoding.UTF8.GetBytes(manifesto)), .. a]);
                var comCampo = Pacote("{\"id\":\"mumu-shiny\",\"insignia\":\"rosto-especial.png\"}", ("rosto-especial.png", vermelho), ("insignia-128.png", azul));
                var semCampo = Pacote("{\"id\":\"mumu-convencida\"}", ("insignia-128.png", azul));
                var carga = PacotesDeTeste.Carga(3, PacotesDeTeste.Entrada("mumu-shiny", "única", comCampo), PacotesDeTeste.Entrada("mumu-convencida", "rara", semCampo));
                var cache = new Streemu.Ui.Insignias.Pacotes.CacheDePacotes(pasta);
                var fonte = new Streemu.Ui.Insignias.Pacotes.FonteDePacotesDeInsignias(new FonteEmbutidaDeInsignias(), cache, Streemu.Ui.Insignias.Pacotes.CatalogoAssinado.ChaveDe(publica));
                FonteDeInsignias.Atual = fonte;
                ArteParaAPagina.Invalidar();
                var embutida = ArteParaAPagina.DaInsignia("mumu-shiny");
                Exige(embutida != null && embutida.StartsWith("data:image/png;base64,"), "sem pacote nenhum cai na arte embutida");

                Exige(fonte.AplicarCatalogo(PacotesDeTeste.Assinar(carga, privada)), "catálogo de teste aplicado");
                Exige(cache.Gravar(Streemu.Ui.Insignias.Pacotes.PacoteDeInsignia.Sha256(comCampo), comCampo) && fonte.CarregarPacote(Streemu.Ui.Insignias.Pacotes.PacoteDeInsignia.Sha256(comCampo)), "pacote carregado");
                ArteParaAPagina.Invalidar();
                var doPacote = ArteParaAPagina.DaInsignia("mumu-shiny");
                Exige(doPacote != null && Corte(doPacote).R > 150 && Corte(doPacote).B < 100, "a arte do pacote vem do arquivo do campo insignia (vermelho), reduzida à página");

                Exige(cache.Gravar(Streemu.Ui.Insignias.Pacotes.PacoteDeInsignia.Sha256(semCampo), semCampo) && fonte.CarregarPacote(Streemu.Ui.Insignias.Pacotes.PacoteDeInsignia.Sha256(semCampo)), "segundo pacote carregado");
                ArteParaAPagina.Invalidar();
                var padrao = ArteParaAPagina.DaInsignia("mumu-convencida");
                Exige(padrao != null && Corte(padrao).B > 150 && Corte(padrao).R < 100, "sem o campo no manifesto vale insignia-128.png (azul)");

                // pacote sem nenhum arquivo de rosto: cai na embutida, sem quebrar
                var vazio = Pacote("{\"id\":\"mumu-shiny\"}");
                var cargaVazia = PacotesDeTeste.Carga(4, PacotesDeTeste.Entrada("mumu-shiny", "única", vazio));
                Exige(fonte.AplicarCatalogo(PacotesDeTeste.Assinar(cargaVazia, privada)), "catálogo 4 aplicado");
                Exige(cache.Gravar(Streemu.Ui.Insignias.Pacotes.PacoteDeInsignia.Sha256(vazio), vazio) && fonte.CarregarPacote(Streemu.Ui.Insignias.Pacotes.PacoteDeInsignia.Sha256(vazio)), "pacote vazio carregado");
                ArteParaAPagina.Invalidar();
                var voltou = ArteParaAPagina.DaInsignia("mumu-shiny");
                Exige(voltou == embutida, "pacote sem arquivo de rosto: a embutida");
                privada.Dispose();
            }
            finally { FonteDeInsignias.Atual = original; ArteParaAPagina.Invalidar(); try { Directory.Delete(pasta, true); } catch { /* o Windows às vezes demora a soltar */ } }

            static Color Corte(string data)
            {
                using var m = new MemoryStream(Convert.FromBase64String(data["data:image/png;base64,".Length..]));
                using var b = new Bitmap(m);
                return b.GetPixel(b.Width / 2, b.Height / 2);
            }
            static byte[] PngDe(Color cor)
            {
                using var b = new Bitmap(8, 8);
                using (var g = Graphics.FromImage(b)) g.Clear(cor);
                using var m = new MemoryStream();
                b.Save(m, System.Drawing.Imaging.ImageFormat.Png);
                return m.ToArray();
            }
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
            Exige(((JsonArray)d2["insignias"]!).Count == 0 && d2["eu"]!["nivelConta"] == null && (double)d2["fracaoConta"]! == 0 && d2["xp"] == null, "com as insígnias desligadas a lista vem vazia e a página não recebe nível nem XP, só nome e avatar");
            ExigeErro(PonteComPerfil(perfil2).Receber(Origem + "/", Cmd("conta.visual.escolher", dados: "{\"insignia\":\"mumu-shiny\"}")), "valor_invalido");
            Exige(conta2.Escolhas.Count == 0, "desligado nada é gravado");
        });

        caso("web-perfil-xp-so-da-propria-conta-liberada", () =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            conta.Visual = conta.Visual with { Progresso = new ProgressoDeNivel(7, 28, 45, 238) };
            var ponte = PonteComPerfil(perfil);
            var d = Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")))["dados"]!;
            var xp = d["xp"] ?? throw new Exception("conta liberada com xp_conta: a página recebe o xp: " + d.ToJsonString());
            Exige((int)xp["nivel"]! == 7 && (int)xp["atual"]! == 28 && (int)xp["proximo"]! == 45 && (int)xp["total"]! == 238 && (string)xp["texto"]! == "Nível 7 · 28/45 XP" && Math.Abs((double)xp["fracao"]! - 28 / 45.0) < 1e-3, "campos do xp: " + xp.ToJsonString());
            // amigo nunca leva XP numérico, só o nível
            var m = Resp(ponte.Receber(Origem + "/", Cmd("sala.membros", dados: "{}")))["dados"]!.ToJsonString();
            Exige(!m.Contains("\"xp\"") && !m.Contains("atual") && !m.Contains("total"), "a lista de amigos não leva XP: " + m);
            var f = Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")))["dados"]!.ToJsonString();
            Exige(!f.Contains("\"xp\"") && !f.Contains("238"), "o fichário alheio não leva XP");
            // servidor antigo ou conta sem a chave (sem xp_conta): sem o campo, o resto igual
            conta.Visual = conta.Visual with { Progresso = null };
            var (perfil2, conta2, _) = NovoPerfil();
            var d2 = Resp(PonteComPerfil(perfil2).Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")))["dados"]!;
            Exige(d2["xp"] == null && (int)d2["eu"]!["nivelConta"]! == 7, "sem xp_conta: sem o campo xp");
            // chave das insígnias desligada: mesmo que a conta tenha mandado o XP, a página não o recebe
            var (perfil3, conta3, _) = NovoPerfil(liberado: false);
            conta3.Visual = conta3.Visual with { Progresso = new ProgressoDeNivel(7, 28, 45, 238) };
            var d3 = Resp(PonteComPerfil(perfil3).Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")))["dados"]!;
            Exige(d3["xp"] == null && d3["eu"]!["nivelConta"] == null && (double)d3["fracaoConta"]! == 0, "sem Insignias07: sem xp, sem nível, sem fração");
        });

        caso("web-perfil-releitura-do-xp-le-a-conta-e-avisa-a-pagina", () =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            conta.Visual = conta.Visual with { Progresso = new ProgressoDeNivel(7, 28, 45, 238) };
            perfil.Obter(); // a primeira leitura (a conta de mentira responde na hora)
            int leiturasAntes = conta.Leituras, avisosAntes = sala.Avisos.Count(a => a.StartsWith("eu:"));
            conta.Visual = conta.Visual with { Progresso = new ProgressoDeNivel(7, 29, 45, 239) }; // o servidor creditou 1 minuto depois do pulso
            perfil.LerAgora(); // o que a MainForm chama 20 s depois do pulso
            Exige(conta.Leituras == leiturasAntes + 1, "a releitura lê a conta uma vez");
            Exige(sala.Avisos.Count(a => a.StartsWith("eu:")) == avisosAntes + 1, "e avisa a página (perfil.mudou, quem eu)");
            var xp = Resp(PonteComPerfil(perfil).Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")))["dados"]!["xp"]!;
            Exige((int)xp["atual"]! == 29 && (int)xp["total"]! == 239, "a página vê o XP novo: " + xp.ToJsonString());
        });

        caso("web-perfil-xp-de-teste-do-ambiente", () =>
        {
            Exige(PerfilDaCasca.TentarXpDeTeste("7,28", out var p) && p == ProgressoDeNivel.DeTeste(7, 28) && p!.Proximo == 80, "nível,XP pela curva da spec 044");
            Exige(PerfilDaCasca.TentarXpDeTeste(" SEM ", out var nenhum) && nenhum == null, "sem = nenhum XP");
            Exige(!PerfilDaCasca.TentarXpDeTeste(null, out _) && !PerfilDaCasca.TentarXpDeTeste("", out _) && !PerfilDaCasca.TentarXpDeTeste("7", out _) && !PerfilDaCasca.TentarXpDeTeste("a,b", out _) && !PerfilDaCasca.TentarXpDeTeste("-1,3", out _), "texto torto ou ausente não vale");
            var conta = new ContaDoPerfilDoCaso();
            var sala = new SalaDoCaso();
            string? texto = "9,4";
            var perfil = PerfilDaCasca.Criar(new PerfilDaCasca.Ligacoes(() => conta, () => sala.Pessoas, () => "Mimi", _ => null, () => null, () => true, (q, i) => sala.Avisos.Add(q + ":" + i), () => sala.Agora, () => false, XpDeTeste: () => texto));
            var xp = Resp(PonteComPerfil(perfil).Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")))["dados"]!["xp"];
            Exige(xp != null && (int)xp["nivel"]! == 9 && (int)xp["atual"]! == 4 && (int)xp["proximo"]! == 96, "o XP de teste vale no lugar do da conta: " + xp?.ToJsonString());
            var eu = Resp(PonteComPerfil(perfil).Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")))["dados"]!["eu"]!;
            Exige((int)eu["nivelConta"]! == 9, "o Nv do cabeçalho segue o nível de teste, não o da conta (7)");
            // leitura da conta falha (sem servidor): a vitrine ainda mostra o XP de teste, e "sem" tira
            conta.Visual = new ResultadoVisual(FalhaDoVisual.SemRede, "sem servidor");
            var perfilSemServidor = PerfilDaCasca.Criar(new PerfilDaCasca.Ligacoes(() => conta, () => sala.Pessoas, () => "Mimi", _ => null, () => null, () => true, (q, i) => sala.Avisos.Add(q + ":" + i), () => sala.Agora, () => false, XpDeTeste: () => texto));
            var xp2 = Resp(PonteComPerfil(perfilSemServidor).Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")))["dados"]!["xp"];
            Exige(xp2 != null && (int)xp2["nivel"]! == 9, "sem servidor o XP de teste ainda aparece: " + xp2?.ToJsonString());
            texto = "sem";
            Exige(Resp(PonteComPerfil(perfilSemServidor).Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")))["dados"]!["xp"] == null, "sem = nenhum XP");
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

        caso("web-fichario-web-campos-da-propria-e-do-amigo", () =>
        {
            var original = FonteDeInsignias.Atual;
            try
            {
                FonteDeInsignias.Atual = new FonteDoFicharioWeb();
                var (perfil, conta, sala) = NovoPerfil();
                conta.Visual = conta.Visual with { Copias = new Dictionary<string, int> { ["mumu-shiny"] = 3 }, Desde = new Dictionary<string, DateTimeOffset> { ["mumu-shiny"] = new(2026, 12, 1, 15, 30, 0, TimeSpan.Zero) } };
                var ponte = PonteComPerfil(perfil);
                Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")));
                foreach (var quem in new[] { MeuId, "eu" })
                {
                    var f = Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + quem + "\"}")))["dados"]!;
                    Exige((string)f["id"]! == MeuId && (bool)f["eu"]!, "o fichário próprio (pelo id ou por \"eu\") traz eu e o id de verdade: " + f.ToJsonString());
                    var shiny = f["insignias"]!.AsArray().First(x => (string)x!["id"]! == "mumu-shiny")!;
                    Exige((int)shiny["copias"]! == 3 && (string)shiny["desde"]! == "2026-12-01T15:30:00.000Z" && shiny["dica"] == null, "cópias e data da primeira obtenção: " + shiny.ToJsonString());
                    var conv = f["insignias"]!.AsArray().First(x => (string)x!["id"]! == "mumu-convencida")!;
                    Exige(conv["copias"] == null && conv.AsObject().ContainsKey("desde") && conv["desde"] == null && (string)conv["dica"]! == "Dica da convencida.", "sem cópia nem data o app não chuta: desde nulo, e a dica vem do catálogo");
                    var faltando = f["faltando"]!.AsArray();
                    Exige(faltando.Count == 2 && (string)faltando[0]!["id"]! == "mumu-miojo" && (string)faltando[0]!["nome"]! == "Mumu Miojo" && (string)faltando[0]!["raridade"]! == "incomum" && (string)faltando[0]!["dica"]! == "Abra três lives." && faltando[0]!["arte"] == null, "falta só a que não é secreta e não tem: " + faltando.ToJsonString());
                    var especial = faltando[1]!.AsObject();
                    Exige((string)especial["id"]! == "especial-1" && !especial.ContainsKey("nome") && !especial.ContainsKey("raridade") && (string)especial["dica"]! == "Só em festa.", "a especial que falta vai com id opaco, sem nome e sem raridade (a regra do fichário de sempre), só com a dica: " + especial.ToJsonString());
                    Exige(!f.ToJsonString().Contains("mumu-especial") && !f.ToJsonString().Contains("Nome que a especial não entrega") && !f.ToJsonString().Contains("mumu-secreta") && f["ordem"]!.AsArray().Count == 0, "a secreta que não tenho nunca vai na resposta; sem ordem guardada a ordem vem vazia");
                }
                // o amigo: sem cópias, data nem ordem; as que faltam são calculadas com base nas dele
                Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")));
                var a = Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")))["dados"]!;
                var txt = a.ToJsonString();
                Exige(!(bool)a["eu"]! && !txt.Contains("\"copias\"") && !txt.Contains("\"desde\"") && a["ordem"] == null, "o amigo não recebe cópias, data nem ordem: " + txt);
                Exige(a["faltando"] == null && !txt.Contains("faltando"), "o amigo não recebe 'faltando': a página só o usa no fichário da própria pessoa: " + txt);
                // a dica de uma secreta que o amigo tem só vai a quem a tem também
                sala.Agora += TimeSpan.FromSeconds(61);
                conta.Fichario = new ResultadoFichario(FalhaDoVisual.Nenhuma, Insignias: ["mumu-shiny", "mumu-secreta"], EmUso: "mumu-shiny");
                Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")));
                var semMinha = Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")))["dados"]!["insignias"]!.AsArray();
                var secretaDele = semMinha.First(x => (string)x!["id"]! == "mumu-secreta")!;
                Exige(secretaDele["dica"] == null && (string)semMinha.First(x => (string)x!["id"]! == "mumu-shiny")!["id"]! == "mumu-shiny", "o amigo tem a secreta e eu não: vai sem dica: " + secretaDele.ToJsonString());
                conta.Visual = conta.Visual with { Itens = ["mumu-convencida", "mumu-shiny", "mumu-secreta"] };
                Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}"))); // a conta relida passa a ter a secreta
                var comMinha = Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")))["dados"]!["insignias"]!.AsArray();
                Exige((string?)comMinha.First(x => (string)x!["id"]! == "mumu-secreta")!["dica"] == "Não conte.", "se a minha conta também tem a secreta, a dica vai");
                // desligado: nada de faltando
                var (perfil2, _, _) = NovoPerfil(liberado: false);
                Exige(!PonteComPerfil(perfil2).Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + MeuId + "\"}"))!.Contains("mumu-miojo"), "com as insígnias desligadas o fichário não lista o catálogo");
            }
            finally { FonteDeInsignias.Atual = original; }
        });

        caso("web-fichario-sem-catalogo-assinado-tudo-que-falta-e-anonimo", () =>
        {
            // primeira execução com o Worker fora: a fonte de pacotes existe, mas sem catálogo assinado; nada do que falta entrega nome nem raridade
            var original = FonteDeInsignias.Atual;
            var pasta = Path.Combine(Path.GetTempPath(), "streemu-sem-catalogo-" + Guid.NewGuid().ToString("N"));
            try
            {
                var (privada, publica) = PacotesDeTeste.NovoPar();
                privada.Dispose();
                FonteDeInsignias.Atual = new Streemu.Ui.Insignias.Pacotes.FonteDePacotesDeInsignias(new FonteDoFicharioWeb(), new Streemu.Ui.Insignias.Pacotes.CacheDePacotes(pasta), Streemu.Ui.Insignias.Pacotes.CatalogoAssinado.ChaveDe(publica));
                var (perfil, _, _) = NovoPerfil();
                var ponte = PonteComPerfil(perfil);
                Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")));
                var f = Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + MeuId + "\"}")))["dados"]!;
                var faltando = f["faltando"]!.AsArray();
                Exige(faltando.Count == 2 && faltando.All(q => !q!.AsObject().ContainsKey("nome") && !q.AsObject().ContainsKey("raridade")), "sem catálogo assinado toda insígnia que falta vai anônima: " + faltando.ToJsonString());
                Exige(faltando.Select(q => (string)q!["id"]!).SequenceEqual(["especial-1", "especial-2"]) && !f.ToJsonString().Contains("mumu-miojo"), "com id opaco, sem o real: " + f.ToJsonString());
            }
            finally { FonteDeInsignias.Atual = original; try { Directory.Delete(pasta, true); } catch { /* ignora */ } }
        });

        caso("web-fichario-id-opaco-da-especial-nao-renumera", () =>
        {
            // o id opaco é dado na primeira vez que a insígnia aparece e não é reaproveitado: ganhar a especial-1 não faz a outra virar especial-1
            var original = FonteDeInsignias.Atual;
            var pasta = Path.Combine(Path.GetTempPath(), "streemu-id-opaco-" + Guid.NewGuid().ToString("N"));
            try
            {
                var (privada, publica) = PacotesDeTeste.NovoPar();
                privada.Dispose();
                FonteDeInsignias.Atual = new Streemu.Ui.Insignias.Pacotes.FonteDePacotesDeInsignias(new FonteDoFicharioWeb(), new Streemu.Ui.Insignias.Pacotes.CacheDePacotes(pasta), Streemu.Ui.Insignias.Pacotes.CatalogoAssinado.ChaveDe(publica));
                var (perfil, conta, sala) = NovoPerfil();
                var ponte = PonteComPerfil(perfil);
                Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")));
                string[] Ids() => Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + MeuId + "\"}")))["dados"]!["faltando"]!.AsArray().Select(q => (string)q!["id"]!).ToArray();
                Exige(Ids().SequenceEqual(["especial-1", "especial-2"]), "de início, as duas anônimas pela ordem em que aparecem");
                conta.Visual = conta.Visual with { Itens = ["mumu-convencida", "mumu-shiny", "mumu-miojo"] }; // ganha a primeira (a que era especial-1)
                conta.Fichario = new ResultadoFichario(FalhaDoVisual.Nenhuma, Insignias: ["mumu-shiny", "mumu-miojo"], EmUso: "mumu-shiny", Niveis: new Dictionary<string, int> { ["mumu-shiny"] = 14, ["mumu-miojo"] = 1 });
                sala.Agora += TimeSpan.FromSeconds(61);
                Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")));
                var depois = Ids();
                Exige(depois.SequenceEqual(["especial-2"]), "a que sobrou segue com o id que tinha, não vira especial-1: " + string.Join(",", depois));
            }
            finally { FonteDeInsignias.Atual = original; try { Directory.Delete(pasta, true); } catch { /* ignora */ } }
        });

        caso("web-arte-rosto-do-pacote-invalido-cai-na-embutida", () =>
        {
            var original = FonteDeInsignias.Atual;
            var pasta = Path.Combine(Path.GetTempPath(), "streemu-arte-rosto-ruim-" + Guid.NewGuid().ToString("N"));
            try
            {
                var (privada, publica) = PacotesDeTeste.NovoPar();
                var ruim = PacotesDeTeste.MontarPacote([("manifest.json", Encoding.UTF8.GetBytes("{\"id\":\"mumu-shiny\",\"insignia\":\"rosto.png\"}")), ("rosto.png", Encoding.UTF8.GetBytes("isto não é um PNG"))]);
                var cache = new Streemu.Ui.Insignias.Pacotes.CacheDePacotes(pasta);
                var fonte = new Streemu.Ui.Insignias.Pacotes.FonteDePacotesDeInsignias(new FonteEmbutidaDeInsignias(), cache, Streemu.Ui.Insignias.Pacotes.CatalogoAssinado.ChaveDe(publica));
                FonteDeInsignias.Atual = fonte;
                ArteParaAPagina.Invalidar();
                var embutida = ArteParaAPagina.DaInsignia("mumu-shiny");
                Exige(embutida != null, "a embutida existe");
                Exige(fonte.AplicarCatalogo(PacotesDeTeste.Assinar(PacotesDeTeste.Carga(3, PacotesDeTeste.Entrada("mumu-shiny", "única", ruim)), privada)), "catálogo aplicado");
                var sha = Streemu.Ui.Insignias.Pacotes.PacoteDeInsignia.Sha256(ruim);
                Exige(cache.Gravar(sha, ruim) && fonte.CarregarPacote(sha), "pacote com o rosto inválido carregado");
                ArteParaAPagina.Invalidar();
                var r = ArteParaAPagina.DaInsignia("mumu-shiny");
                Exige(r == embutida, "o rosto do pacote não decodifica: a embutida, sem exceção");
                Exige(ArteParaAPagina.DaInsignia("mumu-shiny") == embutida, "e a segunda leitura repete o resultado guardado");
                privada.Dispose();
            }
            finally { FonteDeInsignias.Atual = original; ArteParaAPagina.Invalidar(); try { Directory.Delete(pasta, true); } catch { /* o Windows às vezes demora a soltar */ } }
        });

        caso("web-fichario-reserva-embutida-marca-as-duas-como-especiais", () =>
        {
            Exige(new FonteEmbutidaDeInsignias().Catalogo().All(i => i.Especial), "a reserva marca as duas insígnias como especiais (padrão seguro)");
        });

        caso("web-fichario-ordem", () =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            var ponte = PonteComPerfil(perfil, () => "fichario");
            string Ordenar(string ordem) => ponte.Receber(Origem + "/", Cmd("fichario.ordem", dados: "{\"ordem\":" + ordem + "}"))!;
            ExigeErro(Ordenar("[\"mumu-shiny\"]"), "valor_invalido"); // ainda não leu a conta
            Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")));
            var r = Resp(Ordenar("[\"mumu-shiny\",\"mumu-convencida\"]"))["dados"]!;
            Exige((bool)r["eu"]! && r["ordem"]!.AsArray().Select(x => (string)x!).SequenceEqual(["mumu-shiny", "mumu-convencida"]), "responde o fichário próprio já com a ordem nova: " + r.ToJsonString());
            Exige(sala.Ordens[MeuId].SequenceEqual(["mumu-shiny", "mumu-convencida"]), "e guarda no estado, por conta");
            r = Resp(Ordenar("[\"mumu-convencida\",\"nao-tenho-esta\",\"mumu-shiny\"]"))["dados"]!;
            Exige(sala.Ordens[MeuId].SequenceEqual(["mumu-convencida", "mumu-shiny"]) && r["ordem"]!.AsArray().Count == 2, "só se guardam as insígnias que a conta tem");
            var proprio = Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + MeuId + "\"}")))["dados"]!;
            Exige((string)proprio["ordem"]![0]! == "mumu-convencida", "o perfil.fichario seguinte já traz a ordem guardada");
            Exige(Resp(Ordenar("[]"))["dados"]!["ordem"]!.AsArray().Count == 0 && sala.Ordens[MeuId].Count == 0, "lista vazia limpa a ordem");
            var antes = sala.Ordens[MeuId];
            string muitos = "[" + string.Join(",", Enumerable.Range(0, 501).Select(i => "\"ins-" + i + "\"")) + "]";
            foreach (var ruim in new[] { "{}", "[]", "{\"ordem\":\"x\"}", "{\"ordem\":[5]}", "{\"ordem\":[\"Ruim Id\"]}", "{\"ordem\":[\"mumu-shiny\",\"mumu-shiny\"]}", "{\"ordem\":" + muitos + "}" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("fichario.ordem", dados: ruim)), "requisicao_invalida");
            Exige(ReferenceEquals(sala.Ordens[MeuId], antes), "pedido malformado nunca grava");
            string quinhentos = "[" + string.Join(",", Enumerable.Range(0, 500).Select(i => "\"ins-" + i + "\"")) + "]";
            Exige((bool)Resp(Ordenar(quinhentos))["ok"]!, "500 ids é o teto e vale");
            ExigeErro(PonteComPerfil(perfil, () => "inicio").Receber(Origem + "/", Cmd("fichario.ordem", dados: "{\"ordem\":[]}")), "requisicao_invalida");
            Exige((bool)Resp(PonteComPerfil(perfil, () => "configuracoes").Receber(Origem + "/", Cmd("fichario.ordem", dados: "{\"ordem\":[]}")))["ok"]!, "vale também com as Configurações à vista");
            // sem a fonte do Perfil o comando não existe; com a fonte e sem o Ordenar, também não
            ExigeErro(Nova().Receber(Origem + "/", Cmd("fichario.ordem", dados: "{\"ordem\":[]}")), "comando_desconhecido");
            var semOrdenar = new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null, null) { TelaAtual = () => "fichario", Perfil = new FonteDePerfil(perfil.Obter, perfil.Escolher, perfil.Membros, perfil.Fichario) };
            ExigeErro(semOrdenar.Receber(Origem + "/", Cmd("fichario.ordem", dados: "{\"ordem\":[]}")), "comando_desconhecido");
            // outra conta nunca herda a ordem desta
            conta.TemConta = false;
            ExigeErro(Ordenar("[]"), "valor_invalido");
        });

        caso("web-fichario-visual", () =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            var ponte = PonteComPerfil(perfil, () => "fichario");
            string Definir(string dados, Ponte? p = null) => (p ?? ponte).Receber(Origem + "/", Cmd("fichario.visual.definir", dados: dados))!;
            JsonNode Eu() => Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"eu\"}")))["dados"]!;
            ExigeErro(Definir("{\"tipo\":\"tecido\"}"), "valor_invalido"); // ainda não leu a conta
            Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")));
            Exige(Eu()["visual"] == null, "sem escolha a chave nem vai: a página usa couro, a cor do tema e sem nome");
            var r = Resp(Definir("{\"tipo\":\"tecido\",\"cor\":\"menta\",\"nome\":\"  Meus   tesouros \"}"))["dados"]!;
            Exige((bool)r["eu"]! && (string?)r["visual"]?["tipo"] == "tecido" && (string?)r["visual"]?["cor"] == "menta" && (string?)r["visual"]?["nome"] == "Meus tesouros", "responde o fichário próprio já com o visual (nome normalizado): " + r.ToJsonString());
            Exige((string?)Eu()["visual"]?["cor"] == "menta", "o perfil.fichario seguinte traz o mesmo");
            var lido = Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")))["dados"]!; // a leitura do servidor, que já guardou, não desfaz a escolha
            Exige((string?)lido["visual"]?["nome"] == "Meus tesouros", "o conta.visual.obter também traz o visual");
            Exige(conta.VisuaisDoFichario.Count == 1 && conta.VisuaisDoFichario[0] == new VisualDoFichario("tecido", "menta", "Meus tesouros"), "e vai ao servidor, uma vez, já normalizado");
            // pedido torto ou fora da regra: nada vai ao servidor
            foreach (var ruim in new[] { "[]", "{\"tipo\":7}", "{\"cor\":[\"menta\"]}", "{\"tipo\":\"ouro\"}", "{\"cor\":\"verde-limao\"}", "{\"nome\":\"abcdefghijklmnopqrstuvwxy\"}", "{\"nome\":\"a\\nb\"}", "{\"nome\":\"a\\tb\"}", "{\"nome\":5}", "{\"nome\":\"\\u00a0\"}", "{\"nome\":\"a\\u202eb\"}", "{\"nome\":\"a\\u200bb\"}", "{\"nome\":\"\\ufeffa\"}" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("fichario.visual.definir", dados: ruim)), "requisicao_invalida");
            // nome com cara de IP ou chave: recusado com a frase de o que fazer (senão o filtro de saída derrubaria o fichário inteiro)
            foreach (var parece in new[] { "203.0.113.4", "Bearer x", "sa1.abc", "eyJhbGci.eyJzdWIi.abc", "Café.1.2.3", "\U0001F338.1.2.3", "ã.1.2.3", "\uFF11.\uFF12.\uFF13.\uFF14" })
            {
                var e = JsonNode.Parse(Definir("{\"nome\":\"" + parece + "\"}"))!;
                Exige(!(bool)e["ok"]! && (string?)e["erro"]?["codigo"] == "valor_invalido" && ((string?)e["erro"]?["frase"] ?? "").Contains("Escolha outro nome"), "\"" + parece + "\" deveria ser recusado com a frase: " + e.ToJsonString());
            }
            Exige(conta.VisuaisDoFichario.Count == 1 && (string?)Eu()["visual"]?["tipo"] == "tecido", "recusa não grava nem muda o que valia");
            Exige((bool)Resp(Definir("{\"nome\":\"Coleção da Zé 1.2\"}"))["ok"]!, "nome com acento e número que não é IP passa");
            // invisíveis e de direção (lista fechada) fora, igual ao JS; ZWJ e tags ficam, para os emoji compostos (a contagem é por ponto de código, como no JS)
            Exige(VisualDoFichario.NomeValido("Zé ñ", out _) && !VisualDoFichario.NomeValido("a\u202Eb", out _) && !VisualDoFichario.NomeValido("a\u200Bb", out _) && !VisualDoFichario.NomeValido("\uFEFF", out _) && !VisualDoFichario.NomeValido(" \uFEFFa", out _), "invisíveis fora, igual ao JS");
            foreach (var emoji in new[] { "\U0001F3F3\uFE0F\u200D\U0001F308", "\U0001F469\u200D\U0001F4BB", "\U0001F3F4\U000E0067\U000E0062\U000E0065\U000E006E\U000E0067\U000E007F" })
                Exige((bool)Resp(Definir("{\"nome\":\"" + emoji + "\"}"))["ok"]!, "emoji composto passa: " + emoji.Length);
            // 24 caracteres cabem (contados por caractere, não por byte)
            Exige((bool)Resp(Definir("{\"nome\":\"" + new string('é', 24) + "\"}"))["ok"]!, "24 cabem");
            // tudo nulo ou só espaços limpa e a chave some
            r = Resp(Definir("{\"tipo\":null,\"cor\":null,\"nome\":\"   \"}"))["dados"]!;
            Exige(r["visual"] == null && conta.VisuaisDoFichario[^1] == null, "vazio limpa e a chave some");
            // a tela à vista: Configurações e fichário valem; o resto, não
            Exige((bool)Resp(Definir("{\"cor\":\"noite\"}", PonteComPerfil(perfil, () => "configuracoes")))["ok"]!, "vale com as Configurações à vista");
            ExigeErro(Definir("{}", PonteComPerfil(perfil, () => "inicio")), "requisicao_invalida");
            ExigeErro(Definir("{}", PonteComPerfil(perfil, () => null)), "requisicao_invalida");
            // sem a fonte do Perfil o comando não existe; com a fonte e sem o DefinirVisual, também não
            ExigeErro(Nova().Receber(Origem + "/", Cmd("fichario.visual.definir", dados: "{}")), "comando_desconhecido");
            var semVisual = new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null, null) { TelaAtual = () => "fichario", Perfil = new FonteDePerfil(perfil.Obter, perfil.Escolher, perfil.Membros, perfil.Fichario) };
            ExigeErro(semVisual.Receber(Origem + "/", Cmd("fichario.visual.definir", dados: "{}")), "comando_desconhecido");
            // o fichário do amigo traz o visual dele, com tolerância (id que o app não conhece e nome torto somem)
            conta.Fichario = conta.Fichario with { Visual = new VisualDoFichario("fosco", "rosa", "Do Teo") };
            Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}"))); // a primeira resposta é 'carregando' e a leitura sai de fundo
            var amigo = Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")))["dados"]!;
            Exige((string?)amigo["visual"]?["tipo"] == "fosco" && (string?)amigo["visual"]?["nome"] == "Do Teo" && amigo["eu"]!.GetValue<bool>() == false, "o amigo vem com o visual dele: " + amigo.ToJsonString());
            // nome antigo com cara de IP ou chave (gravado antes da regra) não derruba a resposta: só o campo nome some, o resto do visual fica
            var (perfil2, conta2, _) = NovoPerfil(); // perfil novo: o do amigo acima já ficou em cache
            var ponte2 = PonteComPerfil(perfil2, () => "fichario");
            conta2.Fichario = conta2.Fichario with { Visual = new VisualDoFichario("fosco", "rosa", "10.0.0.7") };
            Resp(ponte2.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")));
            var antigo = Resp(ponte2.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")))["dados"]!;
            Exige((string?)antigo["visual"]?["tipo"] == "fosco" && (string?)antigo["visual"]?["cor"] == "rosa" && antigo["visual"]?["nome"] == null, "só o nome some: " + (string?)antigo["visual"]?.ToJsonString());
            // o nome escapado no JSON também forma IP ("Café.1.2.3" vira Caf\u00E9 seguido de ".1.2.3", e o escape termina em dígito, o que casa): some só o nome, o resto da resposta sai
            foreach (var escapado in new[] { "Café.1.2.3", "\U0001F338.1.2.3", "ã.1.2.3" })
            {
                var (perfil3, conta3, _) = NovoPerfil();
                var ponte3 = PonteComPerfil(perfil3, () => "fichario");
                conta3.Fichario = conta3.Fichario with { Visual = new VisualDoFichario("tecido", "menta", escapado) };
                Resp(ponte3.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")));
                var lidoEsc = Resp(ponte3.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")))["dados"]!;
                Exige((string?)lidoEsc["visual"]?["tipo"] == "tecido" && (string?)lidoEsc["visual"]?["cor"] == "menta" && lidoEsc["visual"]?["nome"] == null, "nome escapado omitido, o resto fica: " + escapado.Length);
            }
            var tolerante = VisualDoFichario.DoJson(JsonNode.Parse("{\"tipo\":\"ouro\",\"cor\":\"lavanda\",\"nome\":\"a\\nb\"}"));
            Exige(tolerante == new VisualDoFichario(null, "lavanda", null), "o relay de uma versão futura: só o que este app conhece");
            Exige(VisualDoFichario.DoJson(JsonNode.Parse("{}")) == null && VisualDoFichario.DoJson(JsonValue.Create("x")) == null, "sem nada válido = nulo");
        });

        caso("web-destaque", () =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            var ponte = PonteComPerfil(perfil, () => "fichario");
            string Destacar(string ids, Ponte? p = null) => (p ?? ponte).Receber(Origem + "/", Cmd("conta.destaque.definir", dados: "{\"insignias\":" + ids + "}"))!;
            JsonNode Eu() => Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"eu\"}")))["dados"]!;
            ExigeErro(Destacar("[\"mumu-shiny\"]"), "valor_invalido"); // ainda não leu a conta
            Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")));
            Exige(Eu()["destaque"] == null, "sem escolha a chave nem vai: a página mostra as 3 de maior nível");
            var r = Resp(Destacar("[\"mumu-shiny\",\"mumu-convencida\"]"))["dados"]!;
            Exige((bool)r["eu"]! && r["destaque"]!.AsArray().Select(x => (string)x!).SequenceEqual(["mumu-shiny", "mumu-convencida"]), "responde o fichário próprio já com o destaque na ordem pedida: " + r.ToJsonString());
            Exige(Eu()["destaque"]!.AsArray().Count == 2, "o perfil.fichario seguinte traz o mesmo");
            var lido = Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")))["dados"]!; // a leitura do servidor, que já guardou, não desfaz a escolha
            Exige(lido["destaque"]!.AsArray().Select(x => (string)x!).SequenceEqual(["mumu-shiny", "mumu-convencida"]), "o conta.visual.obter também traz o destaque (o cartão e a barra leem dele)");
            Exige(conta.Destaques.Count == 1 && conta.Destaques[0].SequenceEqual(["mumu-shiny", "mumu-convencida"]), "e vai ao servidor, uma vez");
            // pedido torto ou fora da regra: nada vai ao servidor
            foreach (var ruim in new[] { "{}", "{\"insignias\":\"x\"}", "{\"insignias\":[5]}", "{\"insignias\":[\"Ruim Id\"]}", "{\"insignias\":[\"mumu-shiny\",\"mumu-shiny\"]}", "{\"insignias\":[\"a\",\"b\",\"c\",\"d\"]}" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("conta.destaque.definir", dados: ruim)), "requisicao_invalida");
            ExigeErro(Destacar("[\"nao-tenho-esta\"]"), "valor_invalido");
            Exige(conta.Destaques.Count == 1 && Eu()["destaque"]!.AsArray().Count == 2, "recusa não grava nem muda o que valia");
            // lista vazia limpa
            r = Resp(Destacar("[]"))["dados"]!;
            Exige(r["destaque"] == null && conta.Destaques[^1].Length == 0, "lista vazia limpa e a chave some");
            // a tela à vista: Configurações e fichário valem; o resto, não
            Exige((bool)Resp(Destacar("[\"mumu-shiny\"]", PonteComPerfil(perfil, () => "configuracoes")))["ok"]!, "vale com as Configurações à vista");
            ExigeErro(Destacar("[]", PonteComPerfil(perfil, () => "inicio")), "requisicao_invalida");
            ExigeErro(Destacar("[]", PonteComPerfil(perfil, () => null)), "requisicao_invalida");
            // sem a fonte do Perfil o comando não existe; com a fonte e sem o Destacar, também não
            ExigeErro(Nova().Receber(Origem + "/", Cmd("conta.destaque.definir", dados: "{\"insignias\":[]}")), "comando_desconhecido");
            var semDestacar = new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null, null) { TelaAtual = () => "fichario", Perfil = new FonteDePerfil(perfil.Obter, perfil.Escolher, perfil.Membros, perfil.Fichario) };
            ExigeErro(semDestacar.Receber(Origem + "/", Cmd("conta.destaque.definir", dados: "{\"insignias\":[]}")), "comando_desconhecido");
        });

        caso("web-destaque-servidor-recusa-ou-nao-tem", () =>
        {
            var (perfil, conta, sala) = NovoPerfil();
            var ponte = PonteComPerfil(perfil, () => "fichario");
            Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")));
            conta.RespostaDoDestaque = new ResultadoVisual(FalhaDoVisual.SemRota, "O servidor ainda não tem esta escolha. Tente de novo mais tarde.");
            Resp(ponte.Receber(Origem + "/", Cmd("conta.destaque.definir", dados: "{\"insignias\":[\"mumu-shiny\"]}")));
            var p = Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")))["dados"]!;
            Exige((bool)p["notaDeErro"]! && ((string)p["nota"]!).Contains("servidor"), "relay antigo: a nota diz o motivo: " + p.ToJsonString());
            var eu = Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"eu\"}")))["dados"]!;
            Exige(eu["destaque"] == null, "e a escolha volta ao que o servidor guardou (nada)");
            Exige(sala.Avisos.Contains("eu:"), "o perfil.mudou avisa");
        });

        caso("web-insignias-novas-e-vista", () =>
        {
            // spec 054: a página recebe as novas (com a origem), marca como vista ao virar e o app tira na hora, avisando o servidor uma por vez; falha tenta de novo na próxima leitura
            var original = FonteDeInsignias.Atual;
            try
            {
                FonteDeInsignias.Atual = new FonteDoFicharioWeb();
                var (perfil, conta, sala) = NovoPerfil();
                conta.Visual = conta.Visual with { Novas = ["mumu-shiny", "id-de-outra-versao"] };
                var ponte = PonteComPerfil(perfil, () => "fichario");
                string Vista(string dados, Ponte? p = null) => (p ?? ponte).Receber(Origem + "/", Cmd("conta.insignia.vista", dados: dados))!;
                JsonNode Obter() => Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")))["dados"]!;
                Obter();
                var p1 = Obter();
                Exige(p1["novas"]!.AsArray().Count == 1 && (string)p1["novas"]![0]!["id"]! == "mumu-shiny" && (string)p1["novas"]![0]!["origem"]! == "sorteio", "só as novas que o app conhece, com a origem: " + p1.ToJsonString());
                Exige(p1["insignias"]!.AsArray().All(i => (string)i!["id"]! != "mumu-shiny"), "a nova ainda não está na lista do Perfil (spoiler)");
                Exige((string?)p1["novas"]![0]!["nome"] is { Length: > 0 } && (string?)p1["novas"]![0]!["raridade"] is { Length: > 0 } && p1["novas"]![0]!["dica"] == null && p1["novas"]![0]!["copias"] == null, "a nova leva nome e raridade para a revelação (e nada de dica nem cópias): " + p1["novas"]!.ToJsonString());
                var rev = p1["novas"]![0]!["revelacao"];
                Exige(CatalogoDeInsignias.Insignia("mumu-shiny") is null ? rev == null : rev != null && (string)rev["base"]! == "/insignia/mumu-shiny/" && rev["manifest"] is JsonObject && (string?)rev["frase"] is not null, "a nova leva o item da revelação de sempre (manifesto, base e frase) para a página hospedada, quando a fonte tem o manifesto: " + p1["novas"]!.ToJsonString());
                Exige(sala.Avisos.Contains("novas:"), "o perfil.mudou avisa que chegou carta nova");
                Exige((string)Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"eu\"}")))["dados"]!["novas"]![0]!["id"]! == "mumu-shiny", "o fichário próprio também leva as novas");
                Exige(RevelacaoDeInsignias.Origem("mumu-aprendiz") == "nivel" && RevelacaoDeInsignias.Origem("mumu-gruta") == "nivel" && RevelacaoDeInsignias.Origem("mumu-guardia") == "nivel" && RevelacaoDeInsignias.Origem("x") == "sorteio", "as cartas de nível são as do relay");
                // pedido torto: nada vai ao servidor
                foreach (var ruim in new[] { "{}", "{\"ids\":\"x\"}", "{\"ids\":[]}", "{\"ids\":[5]}", "{\"ids\":[\"Ruim Id\"]}", "{\"ids\":[\"a\",\"a\"]}" })
                    ExigeErro(Vista(ruim), "requisicao_invalida");
                ExigeErro(Vista("{\"ids\":[\"mumu-shiny\"]}", PonteComPerfil(perfil, () => "inicio")), "requisicao_invalida");
                ExigeErro(Nova().Receber(Origem + "/", Cmd("conta.insignia.vista", dados: "{\"ids\":[\"a\"]}")), "comando_desconhecido");
                var semMarcar = new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null, null) { TelaAtual = () => "fichario", Perfil = new FonteDePerfil(perfil.Obter, perfil.Escolher, perfil.Membros, perfil.Fichario) };
                ExigeErro(semMarcar.Receber(Origem + "/", Cmd("conta.insignia.vista", dados: "{\"ids\":[\"a\"]}")), "comando_desconhecido");
                Exige(conta.Vistas.Count == 0, "o pedido torto não chegou ao servidor");
                // virou: some das novas na hora, entra na lista e vai ao servidor
                var r = Resp(Vista("{\"ids\":[\"mumu-shiny\",\"mumu-convencida\"]}"))["dados"]!; // a segunda não é nova: ignorada
                Exige(r["novas"]!.AsArray().Count == 0, "nada mais é novo: " + r.ToJsonString());
                Exige(conta.Vistas.Count == 1 && conta.Vistas[0].SequenceEqual(["mumu-shiny"]), "um aviso ao servidor, só da que era nova");
                var p2 = Obter();
                Exige(p2["novas"] == null && p2["insignias"]!.AsArray().Any(i => (string)i!["id"]! == "mumu-shiny"), "sem novas, e a carta virada entra na lista");
                Exige(sala.Avisos.Count(a => a == "novas:") == 3, "avisou ao chegar, ao virar e ao confirmar (o aviso da confirmação é forçado)");
                Exige(((JsonArray)Resp(Vista("{\"ids\":[\"mumu-shiny\"]}"))["dados"]!["novas"]!).Count == 0 && conta.Vistas.Count == 1, "marcar de novo não faz nada");

                // falha do servidor: segue marcada como vista aqui e tenta de novo na próxima leitura
                var (perfil2, conta2, sala2) = NovoPerfil();
                conta2.Visual = conta2.Visual with { Novas = ["mumu-shiny"] };
                var ponte2 = PonteComPerfil(perfil2, () => "fichario");
                Resp(ponte2.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")));
                conta2.RespostaDasVistas = new ResultadoVisual(FalhaDoVisual.SemRede, "Sem conexão com o servidor.");
                Resp(ponte2.Receber(Origem + "/", Cmd("conta.insignia.vista", dados: "{\"ids\":[\"mumu-shiny\"]}")));
                Exige(conta2.Vistas.Count == 1, "tentou uma vez");
                conta2.RespostaDasVistas = null;
                sala2.Agora += TimeSpan.FromMinutes(2); // a leitura de 60 s vence
                var p3 = Resp(ponte2.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")))["dados"]!;
                Exige(p3["novas"] == null, "o servidor ainda tinha como nova, mas a que a pessoa virou não volta: " + p3.ToJsonString());
                Exige(conta2.Vistas.Count == 2 && conta2.Visual.Novas!.Count == 0, "a próxima leitura tentou de novo e o servidor aceitou");

                // sem a chave das insígnias: nada de novas nem de marcação
                var (perfil3, conta3, _) = NovoPerfil(liberado: false);
                conta3.Visual = conta3.Visual with { Novas = ["mumu-shiny"] };
                var ponte3 = PonteComPerfil(perfil3, () => "fichario");
                Resp(ponte3.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")));
                Exige(Resp(ponte3.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")))["dados"]!["novas"] == null, "chave desligada: sem novas");
                ExigeErro(ponte3.Receber(Origem + "/", Cmd("conta.insignia.vista", dados: "{\"ids\":[\"mumu-shiny\"]}")), "valor_invalido");
            }
            finally { FonteDeInsignias.Atual = original; ArteParaAPagina.Invalidar(); }
        });

        caso("web-ponte-dicas-do-fichario-vistas-sobrevivem", () =>
        {
            // a página da casca (about:blank) não tem localStorage: as dicas da primeira vez moram no app. O app.iniciar devolve as vistas, o comando soma (nunca tira) e recusa id que a página não conhece
            var (perfil, _, _) = NovoPerfil();
            var guardadas = new List<string> { "fechado-girar" };
            Ponte Com(List<string> lista, Func<string?>? tela = null) => new(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null, null)
            {
                TelaAtual = tela ?? (() => "fichario"),
                Perfil = new FonteDePerfil(perfil.Obter, perfil.Escolher, perfil.Membros, perfil.Fichario, DicasVistas: () => [.. lista], MarcarDicas: ids => { foreach (var i in ids) if (!lista.Contains(i)) lista.Add(i); }),
            };
            var ponte = Com(guardadas);
            var inicio = Resp(ponte.Receber(Origem + "/", Cmd()))["dados"]!;
            Exige(inicio["dicasVistas"]!.AsArray().Select(x => (string)x!).SequenceEqual(["fechado-girar"]), "o app.iniciar devolve as dicas já vistas: " + inicio.ToJsonString());
            var r = Resp(ponte.Receber(Origem + "/", Cmd("fichario.dicas.vistas", dados: "{\"ids\":[\"fechado-zoom\",\"fechado-girar\"]}")))["dados"]!;
            Exige(r["vistas"]!.AsArray().Select(x => (string)x!).SequenceEqual(["fechado-girar", "fechado-zoom"]), "soma sem repetir e devolve tudo: " + r.ToJsonString());
            Exige(guardadas.Count == 2, "o app guardou as duas");
            // uma "nova abertura": a ponte nova lê o que ficou guardado
            var inicio2 = Resp(Com(guardadas).Receber(Origem + "/", Cmd()))["dados"]!;
            Exige(inicio2["dicasVistas"]!.AsArray().Count == 2, "a dica vista não volta na abertura seguinte: " + inicio2.ToJsonString());
            foreach (var ruim in new[] { "{}", "{\"ids\":\"x\"}", "{\"ids\":[]}", "{\"ids\":[5]}", "{\"ids\":[\"dica-que-nao-existe\"]}", "{\"ids\":[\"fechado-zoom\",\"fechado-zoom\"]}" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("fichario.dicas.vistas", dados: ruim)), "requisicao_invalida");
            Exige(guardadas.Count == 2, "o pedido torto não gravou nada");
            // app antigo (sem a fonte): o comando é desconhecido e o app.iniciar não traz a lista (a página cai no localStorage do navegador)
            var antigo = PonteComPerfil(perfil, () => "fichario");
            ExigeErro(antigo.Receber(Origem + "/", Cmd("fichario.dicas.vistas", dados: "{\"ids\":[\"fechado-zoom\"]}")), "comando_desconhecido");
            Exige(Resp(antigo.Receber(Origem + "/", Cmd()))["dados"]!["dicasVistas"] == null, "sem a fonte, sem a lista");
            ExigeErro(Nova().Receber(Origem + "/", Cmd("fichario.dicas.vistas", dados: "{\"ids\":[\"fechado-zoom\"]}")), "comando_desconhecido");
        });

        caso("web-insignias-vista-em-voo-confirmada-refaz-o-selo-e-descarta-leitura-velha", () =>
        {
            // spec 054, revisão: (1) enquanto o POST voa a carta fica na lista de pendentes (o MainForm.AplicarNovas a desconta da leitura da WinForms) e a confirmação refaz o selo mesmo sem a lista ter mudado;
            // (2) a confirmação também descarta a leitura que já estava em voo e ainda traz a carta como nova
            var original = FonteDeInsignias.Atual;
            Task.Run(() =>
            {
                var bomba = new BombaDoCaso();
                var contextoAntigo = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(bomba);
                try
                {
                    FonteDeInsignias.Atual = new FonteDoFicharioWeb();
                    var conta = new ContaDoPerfilDoCaso();
                    var sala = new SalaDoCaso();
                    var avisosDeNovas = new List<string>();
                    conta.Visual = conta.Visual with { Novas = ["mumu-shiny"] };
                    var perfil = PerfilDaCasca.Criar(new PerfilDaCasca.Ligacoes(() => conta, () => sala.Pessoas, () => "Mimi", id => null, () => new VisualPublico("mumu-convencida", null, 7, null, 7), () => true,
                        (quem, id) => sala.Avisos.Add(quem + ":" + id), () => sala.Agora, () => false, NovasMudaram: n => avisosDeNovas.Add(string.Join(",", n))));
                    perfil.Obter();
                    Exige(perfil.Obter().Novas is { Count: 1 }, "a nova chegou");
                    var postando = conta.VistaEmVoo = new TaskCompletionSource<ResultadoVisual>();
                    Exige(perfil.MarcarVistas(["mumu-shiny"]).Erro == null, "virou");
                    Exige(perfil.VistasPendentes.Contains("mumu-shiny"), "enquanto o POST voa, a carta fica pendente: o AplicarNovas da WinForms a desconta");
                    var antigo = conta.Visual; // o servidor ainda a lista como nova
                    sala.Agora = sala.Agora.AddHours(2);
                    var voo = conta.LeituraEmVoo = new TaskCompletionSource<ResultadoVisual>();
                    perfil.Obter(); // a leitura periódica sai e espera o servidor
                    avisosDeNovas.Clear();
                    conta.Visual = antigo with { Novas = [] }; // o servidor confirma
                    postando.SetResult(new ResultadoVisual(FalhaDoVisual.Nenhuma, Novas: []));
                    bomba.Bombear(() => perfil.VistasPendentes.Count == 0, TimeSpan.FromSeconds(5));
                    Exige(perfil.VistasPendentes.Count == 0, "a confirmação tira a carta das pendentes");
                    Exige(avisosDeNovas.Count >= 1 && avisosDeNovas[^1] == "", "a confirmação refaz o selo (aviso forçado, lista sem a carta): " + string.Join("|", avisosDeNovas));
                    voo.SetResult(antigo); // a leitura velha termina, ainda com a carta como nova
                    bomba.Bombear(() => false, TimeSpan.FromMilliseconds(300));
                    Exige(perfil.Obter().Novas == null, "a leitura que já estava em voo é descartada: a carta confirmada não volta a ser nova");
                }
                finally { SynchronizationContext.SetSynchronizationContext(contextoAntigo); FonteDeInsignias.Atual = original; ArteParaAPagina.Invalidar(); }
            }).GetAwaiter().GetResult();
        });

        caso("web-destaque-recusado-com-leitura-em-voo-nao-fica-carregando", () =>
        {
            // na thread do pool: a thread do caso tem o contexto do WinForms (sem bomba de mensagens), onde a continuação depois do Task.Delay do app nunca rodaria.
            // Todas as continuações do app (a leitura em voo, o Task.Delay do relê) voltam a UMA bomba própria, que só anda quando o caso a bombeia: sem corrida entre o pool e o caso (o resultado dependia de quem chegava antes)
            Task.Run(() =>
            {
                var bomba = new BombaDoCaso();
                var contextoAntigo = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(bomba);
                try
                {
                var (perfil, conta, sala) = NovoPerfil();
                var ponte = PonteComPerfil(perfil, () => "fichario");
                Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")));
                sala.Agora = sala.Agora.AddHours(2);
                var voo = conta.LeituraEmVoo = new TaskCompletionSource<ResultadoVisual>();
                perfil.Obter(); // a leitura periódica sai e fica esperando o servidor (_lendo)
                conta.RespostaDoDestaque = new ResultadoVisual(FalhaDoVisual.SemRota, "O servidor ainda não tem esta escolha. Tente de novo mais tarde.");
                Exige(perfil.Destacar(["mumu-shiny"]).Erro == null, "o destaque sai com a leitura em voo");
                voo.SetResult(conta.Visual); // a leitura em voo termina (a da escolha que falhou)
                bomba.Bombear(() => !perfil.Obter().Carregando, TimeSpan.FromSeconds(5));
                var p = perfil.Obter();
                Exige(!p.Carregando && p.Insignias.Count > 0, $"o perfil sai de 'carregando' e relê a conta depois da recusa (carregando={p.Carregando}, insígnias={p.Insignias.Count}, leituras={conta.Leituras})");
                }
                finally { SynchronizationContext.SetSynchronizationContext(contextoAntigo); }
            }).GetAwaiter().GetResult();
        });

        caso("web-destaque-do-amigo", () =>
        {
            var (perfil, conta, _) = NovoPerfil();
            var ponte = PonteComPerfil(perfil, () => "fichario");
            conta.Fichario = new ResultadoFichario(FalhaDoVisual.Nenhuma, Insignias: ["mumu-shiny", "mumu-convencida"], EmUso: "mumu-shiny", Niveis: new Dictionary<string, int> { ["mumu-shiny"] = 14, ["mumu-convencida"] = 3 }, NivelConta: 11,
                Destaque: ["mumu-convencida", "mumu-que-ele-nao-tem", "mumu-shiny"]);
            string pedir() => ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}"))!;
            Resp(pedir());
            var f = Resp(pedir())["dados"]!;
            Exige(f["destaque"]!.AsArray().Select(x => (string)x!).SequenceEqual(["mumu-convencida", "mumu-shiny"]), "o destaque do amigo vai na ordem dele, só com o que ele tem e o app conhece: " + f.ToJsonString());
            Exige((bool)f["eu"]! == false, "e não é o próprio");
        });

        caso("web-barra-escolhe-visual-e-destaque", () =>
        {
            var (perfil, conta, _) = NovoPerfil();
            var f = new FonteDaBarraDoCaso();
            // a barra é a segunda WebView2: sem tela atual, com a fonte da barra. Só ela pode escolher sem a tela da casca à vista
            Ponte DaBarra() => new(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null, null)
            {
                Barra = new FonteDeBarra(f.Obter, f.Ir, f.Recolher, f.Hover, f.ProntaFeita, f.Assistir, f.Convidar, f.Enviar),
                Perfil = new FonteDePerfil(perfil.Obter, perfil.Escolher, perfil.Membros, perfil.Fichario, perfil.Ordenar, Destacar: perfil.Destacar),
            };
            var barra = DaBarra();
            ExigeErro(barra.Receber(Origem, Cmd("conta.visual.escolher", dados: "{\"insignia\":\"mumu-shiny\"}")), "valor_invalido"); // ainda não leu a conta: passa do gate e para na regra
            Resp(barra.Receber(Origem, Cmd("conta.visual.obter", dados: "{}")));
            var r = Resp(barra.Receber(Origem, Cmd("conta.visual.escolher", dados: "{\"molduraDe\":\"mumu-shiny\",\"moldura\":0}")))["dados"]!;
            Exige(r["insignias"]!.AsArray().Any(i => (string)i!["id"]! == "mumu-shiny" && (int)i["moldura"]! == 0), "a barra troca a moldura da foto (sem moldura)");
            Resp(barra.Receber(Origem, Cmd("conta.visual.escolher", dados: "{\"insignia\":\"mumu-shiny\"}")));
            Exige((bool)Resp(barra.Receber(Origem, Cmd("conta.destaque.definir", dados: "{\"insignias\":[\"mumu-shiny\"]}")))["ok"]!, "e o destaque");
            Exige(conta.Destaques.Count == 1, "chegou ao servidor");
            // o gate não se abre para o resto: a ordem do fichário e a carta continuam só da casca
            ExigeErro(barra.Receber(Origem, Cmd("fichario.ordem", dados: "{\"ordem\":[]}")), "requisicao_invalida");
            ExigeErro(barra.Receber(Origem, Cmd("insignia.carta", dados: "{\"id\":\"mumu-shiny\"}")), "comando_desconhecido");
            // a ponte da casca sem a tela (nem fonte da barra) continua recusando
            ExigeErro(new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null, null) { Perfil = new FonteDePerfil(perfil.Obter, perfil.Escolher, perfil.Membros, perfil.Fichario, Destacar: perfil.Destacar) }
                .Receber(Origem, Cmd("conta.visual.escolher", dados: "{\"insignia\":\"mumu-shiny\"}")), "requisicao_invalida");
        });

        caso("web-tela-fechada-sem-dados", () =>
        {
            var ponte = Nova();
            var t = Resp(ponte.EventoDeTelaFechada());
            Exige((string)t["tipo"]! == "tela.fechada" && t["dados"] is JsonObject { Count: 0 } && (int)t["v"]! == 1, $"o tela.fechada sai na lista fechada e sem dados: {t.ToJsonString()}");
            Exige(ponte.Contadores.Count == 0, "o tela.fechada não pode ser contado como evento desconhecido");
        });

        caso("web-fichario-tela-aberta-com-id-e-iniciar", () =>
        {
            var ponte = Nova();
            Exige(ponte.EventoDeTela("fichario", AmigoId)!.Contains("\"id\":\"" + AmigoId + "\"") && !ponte.EventoDeTela("fichario", "10.0.0.1")!.Contains("\"id\"") && !ponte.EventoDeTela("fichario")!.Contains("\"id\""), "o id do tela.aberta só vale no formato de conta");
            Exige((string)Resp(ponte.EventoDeTela("fichario", null, "nome"))["dados"]!["atelie"]! == "nome" && !ponte.EventoDeTela("fichario")!.Contains("atelie") && !ponte.EventoDeTela("fichario", AmigoId, "nome")!.Contains("atelie") && !ponte.EventoDeTela("fichario", null, "capa")!.Contains("atelie") && !ponte.EventoDeTela("configuracoes", null, "nome")!.Contains("atelie"), "a aba do Ateliê só sai no próprio fichário, e só a do nome");
            ponte.TelaAtual = () => "fichario"; ponte.TelaIdAtual = () => AmigoId;
            var d = Resp(ponte.Receber(Origem + "/", Cmd()))["dados"]!;
            Exige((string)d["tela"]! == "fichario" && (string)d["telaId"]! == AmigoId, "o app.iniciar devolve a tela e o telaId: " + d.ToJsonString());
            ponte.TelaIdAtual = () => null;
            Exige(Resp(ponte.Receber(Origem + "/", Cmd()))["dados"]!["telaId"] == null, "a própria pessoa: sem telaId");
        });

        caso("web-fichario-carta-camadas-e-artes-da-casca", () =>
        {
            // T1: a carta do fichário leva os NOMES das camadas (as "aceso" ficam de fora) e se é só o rosto; a casca serve as camadas e o motor, e nada além disso
            var original = FonteDeInsignias.Atual;
            try
            {
                FonteDeInsignias.Atual = new FonteComCamadas();
                ArteParaAPagina.Invalidar();
                var (perfil, _, _) = NovoPerfil();
                var ponte = PonteComPerfil(perfil);
                Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")));
                var f = Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + MeuId + "\"}")))["dados"]!;
                var shiny = f["insignias"]!.AsArray().First(x => (string)x!["id"]! == "mumu-shiny")!["carta"]!;
                Exige(string.Join(",", shiny["camadas"]!.AsArray().Select(c => (string)c!)) == "fundo.webp,mumu.webp" && !(bool)shiny["solo"]!, "as camadas da carta, sem a que só acende: " + shiny.ToJsonString());
                var conv = f["insignias"]!.AsArray().First(x => (string)x!["id"]! == "mumu-convencida")!["carta"]!;
                Exige((bool)conv["solo"]! && (string)conv["camadas"]!.AsArray()[0]! == "miniatura.png", "sem camadas, a carta é o rosto da miniatura: " + conv.ToJsonString());
                var obtido = Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")))["dados"]!.ToJsonString();
                Exige(!obtido.Contains("\"carta\""), "a leitura do perfil (cartão, barra) não carrega as camadas: só o fichário");
                // o que a casca serve
                Exige(ArtesDaCasca.Ler("insignia/mumu-shiny/fundo.webp") is { Length: 4 }, "a camada de uma insígnia que o app conhece sai da fonte");
                Exige(ArtesDaCasca.Ler("insignia/mumu-shiny/nao-existe.webp") == null, "arquivo que a fonte não tem: 404");
                Exige(ArtesDaCasca.Ler("insignia/desconhecida/fundo.webp") == null, "insígnia que o app não conhece: 404");
                Exige(ArtesDaCasca.Ler("insignia/mumu-shiny/../mumu-convencida/fundo.webp") == null && ArtesDaCasca.Ler("insignia/mumu-shiny/..%2Ffundo.webp") == null && ArtesDaCasca.Ler("insignia/mumu-shiny/a..b.webp") == null, "caminho com .. nunca passa");
                Exige(ArtesDaCasca.Ler("insignia/Mumu-Shiny/fundo.webp") == null && ArtesDaCasca.Ler("insignia/mumu-shiny/sub/fundo.webp") == null && ArtesDaCasca.Ler("insignia/mumu-shiny/") == null, "só /insignia/<id>/<arquivo> em minúsculas");
                Exige(ArtesDaCasca.Ler("motor/motor-costura.js") is { Length: > 1000 } && ArtesDaCasca.Ler("motor/revelacao-insignia.js") is { Length: > 1000 } && ArtesDaCasca.Ler("motor/verso-mumu.png") is { Length: > 100 }, "o motor da ênfase e o verso da abertura saem do exe");
                Exige(ArtesDaCasca.Ler("motor/fichario.js") == null && ArtesDaCasca.Ler("motor/pagina.html") == null && ArtesDaCasca.Ler("motor/../Program.cs") == null, "do motor só a lista fechada; as páginas da insígnia interativa não");
                // a casca de verdade passa pelo mesmo caminho (pacote da interface primeiro, depois as artes)
                Exige(CascaWeb.LerRecursoPadrao("insignia/mumu-shiny/fundo.webp") is { Length: 4 } && CascaWeb.LerRecursoPadrao("index.html") is { Length: > 100 }, "a casca serve as camadas e continua servindo o pacote da interface");
            }
            finally { FonteDeInsignias.Atual = original; ArteParaAPagina.Invalidar(); }
        });

        caso("web-fichario-carta-teto-de-12-camadas", () =>
        {
            // a Maga tem 9 camadas e o teto antigo (8) tirava as pétalas da frente; o teto novo é 12: uma carta com mais camadas é cortada em 12, a ordem se mantém
            var original = FonteDeInsignias.Atual;
            try
            {
                FonteDeInsignias.Atual = new FonteCom14Camadas();
                ArteParaAPagina.Invalidar();
                var (perfil, _, _) = NovoPerfil();
                var ponte = PonteComPerfil(perfil);
                Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")));
                var f = Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + MeuId + "\"}")))["dados"]!;
                var cam = f["insignias"]!.AsArray().First(x => (string)x!["id"]! == "mumu-shiny")!["carta"]!["camadas"]!.AsArray().Select(c => (string)c!).ToArray();
                Exige(cam.Length == 12 && cam[0] == "c01.webp" && cam[11] == "c12.webp", "a carta leva no máximo 12 camadas, em ordem: " + string.Join(",", cam));
            }
            finally { FonteDeInsignias.Atual = original; ArteParaAPagina.Invalidar(); }
        });

        caso("web-fichario-insignia-carta-para-a-enfase", () =>
        {
            // T2: o item do motor da carta (manifesto + base das camadas) só sai com o fichário na tela e só de insígnia que o app conhece e a conta já abriu
            var original = FonteDeInsignias.Atual;
            try
            {
                FonteDeInsignias.Atual = new FonteComCamadas();
                ArteParaAPagina.Invalidar();
                var (perfil, _, _) = NovoPerfil();
                var ponte = PonteComPerfil(perfil, () => "fichario");
                var ok = Resp(ponte.Receber(Origem + "/", Cmd("insignia.carta", dados: "{\"id\":\"mumu-shiny\"}")))["dados"]!["carta"]!;
                Exige((string)ok["id"]! == "mumu-shiny" && (string)ok["base"]! == "/insignia/mumu-shiny/" && ok["manifest"]!["camadas"]!.AsArray().Count == 3 && (string)ok["raridade"]! == "unica", "o item da carta: id, base das camadas, manifesto e raridade: " + ok.ToJsonString());
                var sem = Resp(ponte.Receber(Origem + "/", Cmd("insignia.carta", dados: "{\"id\":\"mumu-convencida\"}")))["dados"]!;
                Exige(sem["carta"] == null, "sem manifesto (só o rosto): nulo, a ênfase fica com a imagem parada");
                var desconhecida = Resp(ponte.Receber(Origem + "/", Cmd("insignia.carta", dados: "{\"id\":\"nao-existe\"}")))["dados"]!;
                Exige(desconhecida["carta"] == null, "insígnia que o app não conhece: nulo");
                var torta = ponte.Receber(Origem + "/", Cmd("insignia.carta", dados: "{\"id\":\"../x\"}"));
                Exige(!(bool)JsonNode.Parse(torta)!["ok"]!, "id fora do formato é recusado");
                var fora = PonteComPerfil(perfil, () => "inicio");
                Exige(!(bool)JsonNode.Parse(fora.Receber(Origem + "/", Cmd("insignia.carta", dados: "{\"id\":\"mumu-shiny\"}")))["ok"]!, "com outra tela na vista o pedido é recusado");
                var dentro = PonteComPerfil(perfil, () => "configuracoes"); // o fichário dentro da aba Perfil (como o fichario.ordem)
                Exige((bool)JsonNode.Parse(dentro.Receber(Origem + "/", Cmd("insignia.carta", dados: "{\"id\":\"mumu-shiny\"}")))!["ok"]!, "o fichário dentro das Configurações também pede a carta");
                Exige(Resp(ponte.Receber(Origem + "/", Cmd("insignia.carta", dados: "{\"id\":\"mumu-shiny\"}")))["dados"]!["leve"] == null, "sem fonte do modo leve a resposta não traz o campo");
                try
                {
                    ModoLeve = () => true;
                    var leve = PonteComPerfil(perfil, () => "fichario");
                    Exige((bool)Resp(leve.Receber(Origem + "/", Cmd("insignia.carta", dados: "{\"id\":\"mumu-shiny\"}")))["dados"]!["leve"]!, "com o app em modo leve a carta já vem leve (live no ar, assistindo, Cinema, jogo em tela cheia, Animações leves)");
                    ModoLeve = () => false;
                    Exige(!(bool)Resp(leve.Receber(Origem + "/", Cmd("insignia.carta", dados: "{\"id\":\"mumu-shiny\"}")))["dados"]!["leve"]!, "e volta ao normal quando o app sai do modo leve");
                    var ev = JsonNode.Parse(leve.EventoDePerfil("leve", null, true)!)!;
                    Exige((string)ev["tipo"]! == "perfil.mudou" && (string)ev["dados"]!["quem"]! == "leve" && (bool)ev["dados"]!["leve"]!, "o evento do modo leve leva o valor: " + ev.ToJsonString());
                    Exige(leve.EventoDePerfil("leve") == null && leve.EventoDePerfil("outro", null, true) == null, "leve sem valor e quem desconhecido não saem");
                    // o som do app (sino, teste automático) vai junto: na carta, no fichário que abre e no aviso
                    Exige(Resp(leve.Receber(Origem + "/", Cmd("insignia.carta", dados: "{\"id\":\"mumu-shiny\"}")))["dados"]!["som"] == null, "sem fonte do som a resposta não traz o campo");
                    Som = () => false;
                    var calado = PonteComPerfil(perfil, () => "fichario");
                    Exige(!(bool)Resp(calado.Receber(Origem + "/", Cmd("insignia.carta", dados: "{\"id\":\"mumu-shiny\"}")))["dados"]!["som"]!, "com o sino ou o teste automático o app manda som falso na carta");
                    var abertura = Resp(calado.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")))["dados"]!;
                    Exige((bool)abertura["leve"]! == false && !(bool)abertura["som"]!, "o fichário já abre com o modo leve e o som de agora");
                    var primeira = Resp(calado.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")))["dados"]!;
                    Exige((bool)primeira["leve"]! == false && !(bool)primeira["som"]!, "a primeira leitura do perfil já traz o modo leve e o som (a abertura do fichário nasce no modo certo)");
                    Som = () => true;
                    var comSom = PonteComPerfil(perfil, () => "fichario");
                    Exige((bool)Resp(comSom.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")))["dados"]!["som"]!, "e com o app liberado o som vai verdadeiro");
                    var evSom = JsonNode.Parse(comSom.EventoDePerfil("leve", null, false, true)!)!;
                    Exige((bool)evSom["dados"]!["som"]! && !(bool)evSom["dados"]!["leve"]!, "o aviso do modo leve leva o som: " + evSom.ToJsonString());
                    Exige(JsonNode.Parse(leve.EventoDePerfil("leve", null, true)!)!["dados"]!["som"] == null, "sem som informado o aviso não leva o campo");
                }
                finally { ModoLeve = null; Som = null; }
                var semPerfil = new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null, null) { TelaAtual = () => "fichario" };
                Exige(!(bool)JsonNode.Parse(semPerfil.Receber(Origem + "/", Cmd("insignia.carta", dados: "{\"id\":\"mumu-shiny\"}")))["ok"]!, "sem perfil ligado o comando não existe");
            }
            finally { FonteDeInsignias.Atual = original; ArteParaAPagina.Invalidar(); }
        });

        caso("web-perfil-foco-vai-separado-do-som", () =>
        {
            // a dica de gesto cala em live de amigo, Cinema e jogo em tela cheia (`foco`), não por o som estar desligado (sino): são sinais aditivos separados
            var (perfil, _, _) = NovoPerfil();
            bool foco = false, som = false;
            Ponte Com() => new(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null, null)
            {
                TelaAtual = () => "fichario",
                Perfil = new FonteDePerfil(perfil.Obter, perfil.Escolher, perfil.Membros, perfil.Fichario, ModoLeve: () => false, Som: () => som, Foco: () => foco),
            };
            var ponte = Com();
            var semFoco = Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")))["dados"]!;
            Exige(!(bool)semFoco["som"]! && !(bool)semFoco["foco"]!, "som desligado (sino) sem foco: a resposta diz foco falso: " + semFoco.ToJsonString());
            foco = true;
            var comFoco = Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")))["dados"]!;
            Exige((bool)comFoco["foco"]!, "assistindo, Cinema ou tela cheia: foco verdadeiro");
            var ev = JsonNode.Parse(ponte.EventoDePerfil("leve", null, false, false, false, true)!)!["dados"]!;
            Exige((bool)ev["foco"]! && !(bool)ev["som"]!, "o aviso leva o foco, separado do som: " + ev.ToJsonString());
            Exige(JsonNode.Parse(ponte.EventoDePerfil("leve", null, false, true)!)!["dados"]!["foco"] == null, "sem foco informado o aviso não leva o campo");
            var semFonte = new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null, null) { TelaAtual = () => "fichario", Perfil = new FonteDePerfil(perfil.Obter, perfil.Escolher, perfil.Membros, perfil.Fichario, ModoLeve: () => false) };
            Exige(Resp(semFonte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")))["dados"]!["foco"] == null, "sem fonte do foco a resposta não traz o campo");
        });

        caso("web-fichario-carta-secreta-so-de-quem-tem-e-manifesto-ruim", () =>
        {
            // uma secreta que esta conta não tem não entrega nome, frase, manifesto nem camada (nem a que vem do fichário de um amigo); com ela, entrega
            var original = FonteDeInsignias.Atual;
            try
            {
                FonteDeInsignias.Atual = new FonteComSecretaEManifestoRuim();
                ArteParaAPagina.Invalidar();
                var (perfil, conta, _) = NovoPerfil();
                var ponte = PonteComPerfil(perfil, () => "fichario");
                ArtesDaCasca.Possui = perfil.Tem;
                Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")));
                Exige(perfil.Carta("mumu-secreta") == null, "a secreta que a conta não tem: sem carta");
                Exige(ArtesDaCasca.Ler("insignia/mumu-secreta/fundo.webp") == null, "a secreta que a conta não tem: sem camada");
                Exige(ArtesDaCasca.Ler("insignia/mumu-shiny/fundo.webp") is { Length: 4 } && perfil.Carta("mumu-shiny") != null, "a comum que a conta tem sai normalmente");
                Exige(!Resp(ponte.Receber(Origem + "/", Cmd("insignia.carta", dados: "{\"id\":\"mumu-secreta\"}")))["dados"]!.ToJsonString().Contains("Frase secreta"), "nem pela ponte");
                conta.Visual = conta.Visual with { Itens = ["mumu-convencida", "mumu-shiny", "mumu-secreta"] };
                perfil.LerAgora();
                Exige(perfil.Tem("mumu-secreta"), "a conta relida tem a secreta");
                Exige(perfil.Carta("mumu-secreta") is { } c && (string)c["frase"]! == "Frase secreta.", "com a secreta na conta, a carta sai: " + perfil.Carta("mumu-secreta")?.ToJsonString());
                Exige(ArtesDaCasca.Ler("insignia/mumu-secreta/fundo.webp") is { Length: 4 }, "e a camada também");
                // manifesto que não é JSON: nulo, sem exceção, e o nulo é guardado (não relê o manifesto a cada pedido)
                var fonte = (FonteComSecretaEManifestoRuim)FonteDeInsignias.Atual;
                Exige(ArteParaAPagina.DaCarta("mumu-torta") == null && ArteParaAPagina.DaCarta("mumu-torta") == null, "manifesto ruim: sem camadas, sem exceção");
                Exige(fonte.LeiturasDoManifestoRuim == 1, "o nulo fica guardado: " + fonte.LeiturasDoManifestoRuim);
                Exige(perfil.Carta("mumu-torta") == null, "e a carta dele também fica sem item");
            }
            finally { ArtesDaCasca.Possui = null; FonteDeInsignias.Atual = original; ArteParaAPagina.Invalidar(); }
        });

        caso("web-fichario-carta-secreta-do-amigo-aparece-de-verdade", () =>
        {
            // Responsavel: no fichario de um amigo, a secreta que ELE tem abre em enfase (carta e camadas); a que ninguem dos dois tem continua fechada
            var original = FonteDeInsignias.Atual;
            try
            {
                FonteDeInsignias.Atual = new FonteComSecretaEManifestoRuim();
                ArteParaAPagina.Invalidar();
                var (perfil, conta, sala) = NovoPerfil();
                var ponte = PonteComPerfil(perfil, () => "fichario");
                ArtesDaCasca.Possui = perfil.PodeVerAArte;
                Resp(ponte.Receber(Origem + "/", Cmd("conta.visual.obter", dados: "{}")));
                Exige(!perfil.Tem("mumu-secreta"), "a minha conta nao tem a secreta");
                // o amigo ainda nao foi lido: nada sai
                Exige(perfil.Carta("mumu-secreta", AmigoId) == null && ArtesDaCasca.Ler("insignia/mumu-secreta/fundo.webp") == null, "sem o fichario do amigo lido, a secreta segue fechada");
                conta.Fichario = new ResultadoFichario(FalhaDoVisual.Nenhuma, Insignias: ["mumu-shiny", "mumu-secreta"], EmUso: "mumu-shiny");
                Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")));
                Resp(ponte.Receber(Origem + "/", Cmd("perfil.fichario", dados: "{\"id\":\"" + AmigoId + "\"}")));
                Exige(perfil.Carta("mumu-secreta", AmigoId) is { } c && (string)c["frase"]! == "Frase secreta.", "o amigo tem: a carta sai");
                Exige(ArtesDaCasca.Ler("insignia/mumu-secreta/fundo.webp") is { Length: 4 }, "e a camada tambem");
                var pela = Resp(ponte.Receber(Origem + "/", Cmd("insignia.carta", dados: "{\"id\":\"mumu-secreta\",\"dono\":\"" + AmigoId + "\"}")))["dados"]!;
                Exige(pela["carta"] != null && pela["carta"]!["frase"]!.ToString() == "Frase secreta.", "pela ponte, com o dono: " + pela.ToJsonString());
                Exige(Resp(ponte.Receber(Origem + "/", Cmd("insignia.carta", dados: "{\"id\":\"mumu-secreta\"}")))["dados"]!["carta"] == null, "sem o dono (ou na tela da propria pessoa) a secreta que nao tenho segue fechada");
                Exige(perfil.Carta("mumu-secreta", "c-cccccccccccc") == null && perfil.Carta("mumu-secreta", "dono-torto") == null, "outro dono (que nao tem) ou dono torto: fechada");
                Exige(!Resp(ponte.Receber(Origem + "/", Cmd("insignia.carta", dados: "{\"id\":\"mumu-secreta\",\"dono\":\"" + "x\\u0000" + "\"}")))["dados"]!.ToJsonString().Contains("Frase secreta"), "dono fora do formato nao abre");
            }
            finally { ArtesDaCasca.Possui = null; FonteDeInsignias.Atual = original; ArteParaAPagina.Invalidar(); }
        });

        caso("web-perfil-troca-de-conta-nao-solta-a-trava-da-nova", () =>
        {
            // o envio do destaque da conta antiga termina depois da troca: o finally dele não pode zerar a trava da conta nova (senão sairia um segundo envio ao mesmo tempo) e a leitura de 60 s não pode correr com um destaque em voo
            var a = new ContaDoPerfilDoCaso();
            var b = new ContaDoPerfilDoCaso { ContaId = AmigoId };
            var sala = new SalaDoCaso();
            IContaDoPerfil atual = a;
            var perfil = PerfilDaCasca.Criar(new PerfilDaCasca.Ligacoes(() => atual, () => sala.Pessoas, () => "Mimi", id => null, () => new VisualPublico("mumu-convencida", null, 7, null, 7), () => true,
                (quem, id) => sala.Avisos.Add(quem + ":" + id), () => sala.Agora, () => false, id => [], (id, o) => { }));
            perfil.Obter();
            a.DestaqueEmVoo = new TaskCompletionSource<ResultadoVisual>();
            Exige(perfil.Destacar(["mumu-shiny"]).Erro == null, "o destaque da conta A sai e fica esperando o servidor");
            atual = b;
            perfil.Obter(); // troca de conta: lê a B
            b.DestaqueEmVoo = new TaskCompletionSource<ResultadoVisual>();
            Exige(perfil.Destacar(["mumu-shiny"]).Erro == null && b.Destaques.Count == 1, "o destaque da conta B sai");
            a.DestaqueEmVoo.SetResult(new ResultadoVisual(FalhaDoVisual.Nenhuma, Destaque: ["mumu-shiny"])); // a resposta velha da A chega agora
            Exige(perfil.Destacar(["mumu-convencida"]).Erro == null && b.Destaques.Count == 1, "a trava da B continua: o segundo pedido espera na fila em vez de abrir outro envio: " + b.Destaques.Count);
            int leituras = b.Leituras;
            sala.Agora = sala.Agora.AddHours(2);
            perfil.Obter();
            Exige(b.Leituras == leituras, "com o destaque a caminho a leitura periódica espera (como com o envio da escolha)");
            b.DestaqueEmVoo.SetResult(new ResultadoVisual(FalhaDoVisual.Nenhuma, Destaque: ["mumu-convencida"]));
            Exige(b.Destaques.Count == 2, "terminado o primeiro, sai só o último pedido da fila");
        });

        caso("web-catalogo-secreta-opcional", () =>
        {
            var (privada, publica) = PacotesDeTeste.NovoPar();
            using var chave = Streemu.Ui.Insignias.Pacotes.CatalogoAssinado.ChaveDe(publica)!;
            var secreta = PacotesDeTeste.Entrada("coisa-secreta", "rara", null); secreta["secreta"] = true;
            var torta = PacotesDeTeste.Entrada("coisa-torta", "rara", null); torta["secreta"] = "sim";
            var cat = Streemu.Ui.Insignias.Pacotes.CatalogoAssinado.Ler(PacotesDeTeste.Assinar(PacotesDeTeste.Carga(1, PacotesDeTeste.Entrada("coisa-comum", "comum", null), secreta, torta), privada), chave, out var motivo) ?? throw new Exception(motivo);
            Exige(!cat.Insignias[0].Secreta && cat.Insignias[1].Secreta && !cat.Insignias[2].Secreta, "catálogo sem o campo continua válido (falso); true vale; valor torto vira falso");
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

    // ---------------------------------------------------------------- a barra lateral web (F8b): lista fechada, formato dos pedidos e o que sai (Ui/Web/Ponte.Barra.cs)

    /// <summary>Contexto de sincronização de uma thread só: as continuações caem numa fila e rodam quando o caso chama <see cref="Bombear"/>, na ordem em que chegaram.</summary>
    sealed class BombaDoCaso : SynchronizationContext
    {
        readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Cb, object? Estado)> _fila = new();
        public override void Post(SendOrPostCallback d, object? state) => _fila.Add((d, state));
        public override void Send(SendOrPostCallback d, object? state) => d(state);
        public void Bombear(Func<bool> pronto, TimeSpan limite)
        {
            var fim = DateTime.UtcNow + limite;
            while (!pronto() && DateTime.UtcNow < fim)
                if (_fila.TryTake(out var item, 20)) item.Cb(item.Estado);
        }
    }

    sealed class FonteDaBarraDoCaso
    {
        public EstadoDaBarraParaAPagina Estado = new("inicio", false, false, true, null, 0, true, true, true, true, null, 0, false, null, false, "Notificações", false, false, null, "iniciar");
        public readonly List<PedidoDeIr> Pedidos = [];
        public readonly List<string> Acoes = [];
        public bool Pronta, Aceita = true;
        public string? ErroDaAcao;
        public EstadoDaBarraParaAPagina Obter() => Estado;
        public string? Ir(PedidoDeIr p) { Pedidos.Add(p); return null; }
        public bool Recolher(bool r) { Acoes.Add("recolher:" + r); Estado = Estado with { Recolhida = r }; return r; }
        public RetanguloDaPagina? UltimoRetangulo;
        public bool Hover(bool a, RetanguloDaPagina? r) { Acoes.Add("hover:" + a); UltimoRetangulo = r; return a && Aceita; }
        public void ProntaFeita() => Pronta = true;
        public string? Assistir(string id, bool abrir) { Acoes.Add("assistir:" + id + ":" + abrir); return ErroDaAcao; }
        public string? Convidar(string id) { Acoes.Add("convidar:" + id); return ErroDaAcao; }
        public string? Enviar(string id) { Acoes.Add("enviar:" + id); return ErroDaAcao; }
    }

    static (Ponte Ponte, FonteDaBarraDoCaso Fonte) ComBarra()
    {
        var f = new FonteDaBarraDoCaso();
        var ponte = new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { }, null, null) { Barra = new FonteDeBarra(f.Obter, f.Ir, f.Recolher, f.Hover, f.ProntaFeita, f.Assistir, f.Convidar, f.Enviar) };
        return (ponte, f);
    }

    static void RegistrarBarra(Action<string, Action> caso)
    {
        caso("web-ponte-barra-sem-fonte", () =>
        {
            var ponte = Nova();
            foreach (var tipo in new[] { "barra.obter", "barra.ir", "barra.recolher", "barra.hover", "barra.pronta", "sala.assistir", "sala.convidar", "arquivo.enviar" })
                ExigeErro(ponte.Receber(Origem, Cmd(tipo, "c1", "{}")), "comando_desconhecido");
            Exige(ponte.EventoDeBarra(new FonteDaBarraDoCaso().Estado) == null, "sem a fonte da barra não sai evento");
        });

        caso("web-ponte-barra-obter-e-evento", () =>
        {
            var (ponte, f) = ComBarra();
            f.Estado = f.Estado with
            {
                Vista = "assistindo", Sua = new SuaTransmissaoParaAPagina("Jogo de teste", 2, true, true, true), Assistindo = 2, SeloArquivos = 3, SeloMumu = true, SeloInsignias = 120, FiltroGrupo = "Todos os grupos", Silenciado = true,
                TextoAvisos = "Silenciadas até 15:30", AtividadeNova = true, Atualizacao = true, Engrenagem = "falha", Convite = null,
            };
            var r = Resp(ponte.Receber(Origem, Cmd("barra.obter", "c1", "{}")));
            var d = (JsonObject)r["dados"]!;
            Exige((bool)r["ok"]! && (string)d["vista"]! == "assistindo" && (string)d["suaTransmissao"]!["jogo"]! == "Jogo de teste" && (int)d["suaTransmissao"]!["espectadores"]! == 2 && (bool)d["suaTransmissao"]!["minhaLiveAberta"]! && (bool)d["suaTransmissao"]!["linkDaLive"]! && (bool)d["suaTransmissao"]!["linkCopiado"]!, "a própria live vai no estado");
            Exige((int)d["assistindo"]! == 2 && (int)d["selos"]!["arquivos"]! == 3 && (bool)d["selos"]!["mumu"]! && (int)d["selos"]!["insignias"]! == 99 && (string)d["filtroGrupo"]! == "Todos os grupos" && (bool)d["atualizacao"]! && (string)d["engrenagem"]! == "falha" && d["convite"] == null, "itens, selos, filtro, atualização, engrenagem e convite");
            Exige((bool)d["avisos"]!["silenciado"]! && (string)d["avisos"]!["texto"]! == "Silenciadas até 15:30" && (bool)d["avisos"]!["atividadeNova"]!, "avisos: sino e atividade juntos");
            f.Estado = f.Estado with { Vista = "fora-da-lista", Engrenagem = "x", Convite = "y", Assistindo = 500 };
            var d2 = (JsonObject)Resp(ponte.Receber(Origem, Cmd("barra.obter", "c2", "{}")))["dados"]!;
            Exige(d2["vista"] == null && d2["engrenagem"] == null && d2["convite"] == null && (int)d2["assistindo"]! == 99, "vista e valores fora da lista fechada não saem; os números têm teto");
            var ev = JsonNode.Parse(ponte.EventoDeBarra(f.Estado)!)!;
            Exige((string)ev["tipo"]! == "barra.mudou" && (int)ev["v"]! == 1, "o evento barra.mudou existe e sai com o mesmo formato");
            string longo = new string('a', 400);
            f.Estado = f.Estado with { Sua = new SuaTransmissaoParaAPagina(longo, 1, false), TextoAvisos = longo, FiltroGrupo = longo };
            var d3 = (JsonObject)Resp(ponte.Receber(Origem, Cmd("barra.obter", "c3", "{}")))["dados"]!;
            Exige(((string)d3["suaTransmissao"]!["jogo"]!).Length == 80 && ((string)d3["avisos"]!["texto"]!).Length == 80 && ((string)d3["filtroGrupo"]!).Length == 60, "os textos têm teto");
            Exige(!(bool)d3["suaTransmissao"]!["linkDaLive"]! && d3["suaTransmissao"]!["linkCopiado"] == null, "sem link para copiar, o botão não aparece");
            f.Estado = f.Estado with { Sua = new SuaTransmissaoParaAPagina("Jogo em 192.168.0.10", 1, false) };
            ExigeErro(ponte.Receber(Origem, Cmd("barra.obter", "c4", "{}")), "dado_recusado", "c4");
        });

        caso("web-ponte-barra-ir-lista-fechada", () =>
        {
            var (ponte, f) = ComBarra();
            foreach (var destino in new[] { "inicio", "transmitir", "assistindo", "cinema", "arquivos", "mumu", "grupos", "configuracoes", "encerrarLive", "minhaLive", "atualizar", "marcarProblema" })
                Exige((bool)Resp(ponte.Receber(Origem, Cmd("barra.ir", "c1", $"{{\"destino\":\"{destino}\"}}")))["ok"]!, $"o destino {destino} vale");
            Exige(f.Pedidos.Count == 12 && f.Pedidos[0].Destino == "inicio", "cada destino chegou à fonte");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"apoiar\"}")), "requisicao_invalida");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"inicio\",\"retangulo\":{\"x\":1,\"y\":1,\"largura\":2,\"altura\":2}}")), "requisicao_invalida"); // retângulo só onde há menu
            ExigeErro(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"avisos\"}")), "requisicao_invalida"); // menu sem o retângulo
            ExigeErro(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"filtroGrupo\",\"retangulo\":{\"x\":-1,\"y\":1,\"largura\":2,\"altura\":2}}")), "requisicao_invalida");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"avisos\",\"retangulo\":{\"x\":1,\"y\":1,\"largura\":99999,\"altura\":2}}")), "requisicao_invalida");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"avisos\",\"retangulo\":{\"x\":1,\"y\":1,\"largura\":\"2\",\"altura\":2}}")), "requisicao_invalida");
            Exige((bool)Resp(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"avisos\",\"retangulo\":{\"x\":4,\"y\":5,\"largura\":32,\"altura\":32}}")))["ok"]!, "avisos com o retângulo vale");
            Exige(f.Pedidos[^1] is { Destino: "avisos", X: 4, Y: 5, Largura: 32, Altura: 32 }, "o retângulo chega em px CSS");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"copiarLink\"}")), "requisicao_invalida"); // o menu de grupos se apoia no botão
            Exige((bool)Resp(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"copiarLink\",\"retangulo\":{\"x\":8,\"y\":90,\"largura\":216,\"altura\":28}}")))["ok"]! && f.Pedidos[^1] is { Destino: "copiarLink", Y: 90 }, "copiarLink com o retângulo vale");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"menuAmigo\"}")), "requisicao_invalida");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"menuAmigo\",\"id\":\"c-ABC\"}")), "requisicao_invalida");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"inicio\",\"id\":\"c-bbbbbbbbbbbb\"}")), "requisicao_invalida");
            Exige((bool)Resp(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"menuAmigo\",\"id\":\"c-bbbbbbbbbbbb\"}")))["ok"]! && f.Pedidos[^1].Id == "c-bbbbbbbbbbbb", "menuAmigo com o id de conta vale");
            Exige((bool)Resp(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"menuAmigo\",\"id\":\"c-bbbbbbbbbbbb\",\"retangulo\":{\"x\":4,\"y\":5,\"largura\":200,\"altura\":44}}")))["ok"]! && f.Pedidos[^1].X == 4, "menuAmigo aceita a linha do amigo");
            Exige((bool)Resp(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"configuracoes\",\"categoria\":\"perfil\"}")))["ok"]! && f.Pedidos[^1].Categoria == "perfil", "configuracoes com a categoria perfil vale");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"configuracoes\",\"categoria\":\"live\"}")), "requisicao_invalida");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"mumu\",\"categoria\":\"perfil\"}")), "requisicao_invalida");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{}")), "requisicao_invalida");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":7}")), "requisicao_invalida");
        });

        caso("web-ponte-barra-ir-fichario", () =>
        {
            var (ponte, f) = ComBarra();
            Exige((bool)Resp(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"fichario\"}")))["ok"]! && f.Pedidos[^1] is { Destino: "fichario", Id: null }, "fichario sem id = a própria pessoa");
            Exige((bool)Resp(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"fichario\",\"id\":\"c-bbbbbbbbbbbb\"}")))["ok"]! && f.Pedidos[^1] is { Destino: "fichario", Id: "c-bbbbbbbbbbbb" }, "fichario com o id de conta");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"fichario\",\"id\":\"c-ABC\"}")), "requisicao_invalida");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"fichario\",\"retangulo\":{\"x\":1,\"y\":1,\"largura\":2,\"altura\":2}}")), "requisicao_invalida");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"fichario\",\"categoria\":\"perfil\"}")), "requisicao_invalida");
            Exige((bool)Resp(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"fichario\",\"atelie\":\"nome\"}")))["ok"]! && f.Pedidos[^1] is { Destino: "fichario", Id: null, Atelie: "nome" }, "fichario com a aba do Ateliê (Editar perfil)");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"fichario\",\"atelie\":\"capa\"}")), "requisicao_invalida");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"fichario\",\"id\":\"c-bbbbbbbbbbbb\",\"atelie\":\"nome\"}")), "requisicao_invalida"); // o Ateliê é só da própria pessoa
            ExigeErro(ponte.Receber(Origem, Cmd("barra.ir", "c1", "{\"destino\":\"inicio\",\"atelie\":\"nome\"}")), "requisicao_invalida");
            Exige(Ponte.DestinosDaBarra.Contains("fichario") && !Ponte.VistasDaBarra.Contains("fichario"), "a lista fechada de destinos ganhou o fichário; as vistas da barra não");
        });

        caso("web-ponte-barra-recolher-hover-pronta", () =>
        {
            var (ponte, f) = ComBarra();
            Exige((bool)Resp(ponte.Receber(Origem, Cmd("barra.recolher", "c1", "{\"recolhida\":true}")))["dados"]!["recolhida"]!, "recolher devolve o estado como ficou");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.recolher", "c1", "{\"recolhida\":\"sim\"}")), "requisicao_invalida");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.recolher", "c1", "{}")), "requisicao_invalida");
            Exige((bool)Resp(ponte.Receber(Origem, Cmd("barra.hover", "c1", "{\"aberta\":true}")))["dados"]!["aberta"]!, "o app aceita abrir por cima");
            f.Aceita = false;
            Exige(!(bool)Resp(ponte.Receber(Origem, Cmd("barra.hover", "c1", "{\"aberta\":true}")))["dados"]!["aberta"]!, "o app recusa (vídeo na tela): a página usa o menu do amigo");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.hover", "c1", "{\"aberta\":1}")), "requisicao_invalida");
            // o retângulo do cartão: só com aberta:true, só números de 0 a 20000; sem ele o pedido de sempre vale
            f.Aceita = true;
            Exige((bool)Resp(ponte.Receber(Origem, Cmd("barra.hover", "c1", "{\"aberta\":true,\"retangulo\":{\"x\":221,\"y\":253,\"largura\":360,\"altura\":262}}")))["ok"]! && f.UltimoRetangulo is { X: 221, Y: 253, Largura: 360, Altura: 262 }, "o retângulo do cartão chega em px CSS");
            Exige((bool)Resp(ponte.Receber(Origem, Cmd("barra.hover", "c1", "{\"aberta\":true}")))["ok"]! && f.UltimoRetangulo == null, "sem retângulo o pedido de sempre vale");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.hover", "c1", "{\"aberta\":false,\"retangulo\":{\"x\":1,\"y\":1,\"largura\":2,\"altura\":2}}")), "requisicao_invalida");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.hover", "c1", "{\"aberta\":true,\"retangulo\":{\"x\":-1,\"y\":1,\"largura\":2,\"altura\":2}}")), "requisicao_invalida");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.hover", "c1", "{\"aberta\":true,\"retangulo\":{\"x\":1,\"y\":1,\"largura\":99999,\"altura\":2}}")), "requisicao_invalida");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.hover", "c1", "{\"aberta\":true,\"retangulo\":{\"x\":1,\"y\":1,\"largura\":\"2\",\"altura\":2}}")), "requisicao_invalida");
            ExigeErro(ponte.Receber(Origem, Cmd("barra.hover", "c1", "{\"aberta\":true,\"retangulo\":{\"x\":1,\"y\":1}}")), "requisicao_invalida");
            Exige(!f.Pronta, "ainda não está pronta");
            Exige((bool)Resp(ponte.Receber(Origem, Cmd("barra.pronta", "c1", "{}")))["ok"]! && f.Pronta, "barra.pronta avisa o app");
        });

        caso("web-ponte-sala-assistir-convidar-enviar", () =>
        {
            var (ponte, f) = ComBarra();
            foreach (var tipo in new[] { "sala.assistir", "sala.convidar", "arquivo.enviar" })
            {
                string extra = tipo == "sala.assistir" ? ",\"abrir\":true" : "";
                Exige((bool)Resp(ponte.Receber(Origem, Cmd(tipo, "c1", "{\"id\":\"c-bbbbbbbbbbbb\"" + extra + "}")))["ok"]!, $"{tipo} com um id de conta vale");
                foreach (var ruim in new[] { "{}", "{\"id\":5", "{\"id\":\"alguem\"", "{\"id\":\"c-BBBBBBBBBBBB\"", "{\"id\":\"c-bbbbbbbbbbbb\\n\"", "{\"id\":\"c-bbbbbbbbbbbbb\"" })
                    ExigeErro(ponte.Receber(Origem, Cmd(tipo, "c1", ruim == "{}" ? ruim : ruim + extra + "}")), "requisicao_invalida");
            }
            // a intenção é obrigatória e booleana em sala.assistir, e proibida nos outros
            ExigeErro(ponte.Receber(Origem, Cmd("sala.assistir", "c1", "{\"id\":\"c-bbbbbbbbbbbb\"}")), "requisicao_invalida");
            ExigeErro(ponte.Receber(Origem, Cmd("sala.assistir", "c1", "{\"id\":\"c-bbbbbbbbbbbb\",\"abrir\":\"sim\"}")), "requisicao_invalida");
            ExigeErro(ponte.Receber(Origem, Cmd("sala.convidar", "c1", "{\"id\":\"c-bbbbbbbbbbbb\",\"abrir\":true}")), "requisicao_invalida");
            Exige((bool)Resp(ponte.Receber(Origem, Cmd("sala.assistir", "c1", "{\"id\":\"c-bbbbbbbbbbbb\",\"abrir\":false}")))["ok"]!, "fechar vale");
            Exige(f.Acoes.SequenceEqual(["assistir:c-bbbbbbbbbbbb:True", "convidar:c-bbbbbbbbbbbb", "enviar:c-bbbbbbbbbbbb", "assistir:c-bbbbbbbbbbbb:False"]), "só os pedidos de formato certo chegaram à fonte");
            f.ErroDaAcao = "Essa pessoa não está na sala agora. Espere ela entrar e tente de novo.";
            ExigeErro(ponte.Receber(Origem, Cmd("sala.assistir", "c1", "{\"id\":\"c-dddddddddddd\",\"abrir\":true}")), "valor_invalido"); // id de fora da sala: a fonte recusa com a frase
        });

        caso("web-ponte-chip-assistir-so-age-se-a-intencao-bate-com-o-estado", () =>
        {
            // abrir: só se não está vendo e não há abertura a caminho
            Exige(RegraDoChip.Decidir(abrir: true, vendo: true, abrindo: false) == AcaoDoChip.Nada, "abrir com a live já aberta: nada");
            Exige(RegraDoChip.Decidir(abrir: true, vendo: false, abrindo: true) == AcaoDoChip.Nada, "abrir com a abertura a caminho: nada");
            Exige(RegraDoChip.Decidir(abrir: true, vendo: false, abrindo: false) == AcaoDoChip.Abrir, "abrir de verdade: abre");
            // fechar: só se está vendo (o segundo clique do chip ainda dizendo Assistir não chega aqui como fechar)
            Exige(RegraDoChip.Decidir(abrir: false, vendo: false, abrindo: false) == AcaoDoChip.Nada, "fechar sem live aberta: nada");
            Exige(RegraDoChip.Decidir(abrir: false, vendo: false, abrindo: true) == AcaoDoChip.Nada, "fechar com a abertura só a caminho: nada (não fecha a live recém-aberta)");
            Exige(RegraDoChip.Decidir(abrir: false, vendo: true, abrindo: false) == AcaoDoChip.Fechar, "fechar de verdade: fecha");
            // a abertura em andamento vence em 30 s, para o chip não ficar morto se o preparo travar
            Exige(RegraDoChip.AindaAbrindo(1_000, 1_000) && RegraDoChip.AindaAbrindo(1_000, 30_999), "dentro do prazo ainda está abrindo");
            Exige(!RegraDoChip.AindaAbrindo(1_000, 31_000) && !RegraDoChip.AindaAbrindo(1_000, 90_000), "passado o prazo o pedido vence");
            Exige(!RegraDoChip.AindaAbrindo(5_000, 1_000), "relógio que anda para trás não segura o chip");
        });

        caso("web-ponte-barra-sala-membros-e-comandos-do-perfil", () =>
        {
            // com a fonte do Perfil e sem a da barra, sala.assistir não existe; com a da barra e sem a do Perfil, sala.membros não existe
            var (perfil, _, sala) = NovoPerfil();
            var soPerfil = PonteComPerfil(perfil);
            ExigeErro(soPerfil.Receber(Origem, Cmd("sala.assistir", "c1", "{\"id\":\"c-bbbbbbbbbbbb\",\"abrir\":true}")), "comando_desconhecido");
            Exige((bool)Resp(soPerfil.Receber(Origem, Cmd("sala.membros", "c1", "{}")))["ok"]!, "sala.membros segue valendo com a fonte do Perfil");
            var (soBarra, _) = ComBarra();
            ExigeErro(soBarra.Receber(Origem, Cmd("sala.membros", "c1", "{}")), "comando_desconhecido");
            // o campo aoVivo e assistindo saem em sala.membros
            sala.Pessoas = [new(AmigoId, "Lia", null, true, AoVivo: true, Assistindo: true), new("c-dddddddddddd", "Bia", null, true)];
            var membros = (JsonArray)Resp(soPerfil.Receber(Origem, Cmd("sala.membros", "c1", "{}")))["dados"]!["membros"]!;
            var lia = membros.OfType<JsonObject>().First(m => (string)m["apelido"]! == "Lia");
            var bia = membros.OfType<JsonObject>().First(m => (string)m["apelido"]! == "Bia");
            Exige((bool)lia["aoVivo"]! && (bool)lia["assistindo"]! && !(bool)bia["aoVivo"]! && !(bool)bia["assistindo"]!, "quem está ao vivo e quem eu estou assistindo saem na lista da sala");
        });
    }

    // ---- os módulos das telas, o tela.ir e os diálogos (Ui/Web/ModuloDaPonte.cs, Ponte.Modulos.cs, DialogosDaCasca.cs): regra pura, sem navegador e sem janela

    static (Ponte Ponte, BlockingCollection<string> Saidas, List<string> Log) ComModulo(ModuloDaPonte modulo)
    {
        var log = new List<string>();
        var saidas = new BlockingCollection<string>();
        var ponte = Nova(log);
        ponte.Registrar(modulo);
        ponte.Enviar = saidas.Add;
        return (ponte, saidas, log);
    }

    /// <summary>O caso bloqueia esperando: sem isso a continuação iria para a fila de mensagens que outros casos deixam na thread, e que ninguém bombeia aqui.</summary>
    static void CasoSemBomba(Action<string, Action> caso, string nome, Action corpo) => caso(nome, () =>
    {
        var antes = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try { corpo(); }
        finally { SynchronizationContext.SetSynchronizationContext(antes); }
    });

    static string Saida(BlockingCollection<string> saidas) => saidas.TryTake(out var s, TimeSpan.FromSeconds(10)) ? s : throw new Exception("a resposta assíncrona não saiu");

    static void ExigeLanca(Action acao, string msg)
    {
        try { acao(); }
        catch (ArgumentException) { return; }
        throw new Exception(msg);
    }

    static void RegistrarModulos(Action<string, Action> caso)
    {
        caso("web-ponte-modulo-lista-fechada", () =>
        {
            var semModulo = Nova();
            ExigeErro(semModulo.Receber(Origem + "/", Cmd("demo.obter", dados: "{}")), Ponte.Motivo.ComandoDesconhecido);
            int n = 1;
            var (ponte, _, _) = ComModulo(new ModuloDaPonte("demo", () => new JsonObject { ["n"] = n }).Acao("somar", d => { n += d.Inteiro("quanto", 1, 10); return null; }));
            Exige((int)Resp(ponte.Receber(Origem + "/", Cmd("demo.obter", dados: "{}")))["dados"]!["n"]! == 1, "obter devolve o estado");
            var r = Resp(ponte.Receber(Origem + "/", Cmd("demo.somar", dados: "{\"quanto\":3}")));
            Exige((bool)r["ok"]! && ((JsonObject)r["dados"]!).Count == 0 && n == 4, $"ação síncrona sem retorno responde {{}}: {r.ToJsonString()}");
            foreach (var fora in new[] { "demo.apagar", "demo.mudou", "demo", "demo.", "outro.obter", "Demo.obter" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd(fora, dados: "{}")), Ponte.Motivo.ComandoDesconhecido);
            ExigeErro(ponte.Receber(Origem + "/", Cmd("demo.somar", dados: "[]")), Ponte.Motivo.RequisicaoInvalida);
            ExigeErro(ponte.Receber(Origem + "/", Cmd("demo.somar", dados: "{\"quanto\":99}")), Ponte.Motivo.RequisicaoInvalida);
            ExigeErro(ponte.Receber(Origem + "/", "{\"v\":1,\"id\":\"c1\",\"tipo\":\"demo.somar\"}"), Ponte.Motivo.RequisicaoInvalida);
            Exige(ponte.Receber("https://evil.com/", Cmd("demo.obter", dados: "{}")) == null, "a origem vale para os módulos também");
        });

        caso("web-ponte-modulo-colisao", () =>
        {
            foreach (var reservado in new[] { "app", "novidades", "config", "tela", "atualizacao", "diag", "conta", "sala", "perfil", "fichario", "insignia", "barra", "arquivo", "dialogo", "aviso" })
                ExigeLanca(() => new ModuloDaPonte(reservado, () => new JsonObject()), $"o módulo \"{reservado}\" colide com um comando ou evento e deveria lançar");
            foreach (var ruim in new[] { "", "a", "Demo", "de.mo", "de-mo", "1demo", new string('a', 25) })
                ExigeLanca(() => new ModuloDaPonte(ruim, () => new JsonObject()), $"o nome de módulo \"{ruim}\" deveria ser recusado");
            var m = new ModuloDaPonte("arquivos", () => new JsonObject()).Acao("enviar", _ => null).Acao("pasta.abrir", _ => null);
            foreach (var ruim in new[] { "obter", "mudou", "enviar", "", "Enviar", "a..b", "a.", new string('a', 40) })
                ExigeLanca(() => m.Acao(ruim, _ => null), $"a ação \"{ruim}\" deveria ser recusada");
            var ponte = Nova();
            ponte.Registrar(m);
            ExigeLanca(() => ponte.Registrar(new ModuloDaPonte("arquivos", () => new JsonObject())), "o mesmo módulo duas vezes deveria lançar");
            var todas = new[] { "inicio", "transmitir", "palco", "cinema", "arquivos", "grupos", "mumu", "apoiar" };
            foreach (var rota in todas) _ = new ModuloDaPonte(rota, () => new JsonObject()); // os nomes das telas que ainda vêm precisam estar livres
        });

        caso("web-ponte-modulo-recusa-e-excecao", () =>
        {
            var (ponte, _, log) = ComModulo(new ModuloDaPonte("demo", () => new JsonObject())
                .Acao("recusar", _ => throw new RecusaDaPonte("grupo_cheio", "Esse grupo está cheio. Peça ao dono para abrir espaço."))
                .Acao("explodir", _ => throw new InvalidOperationException(@"D:\pasta-de-fulano\segredo.txt"))
                .Acao("vazar", _ => throw new RecusaDaPonte("falhou", "O servidor 203.0.113.25 não respondeu. Tente de novo.")));
            var r = Resp(ponte.Receber(Origem + "/", Cmd("demo.recusar", dados: "{}")));
            ExigeErro(r.ToJsonString(), "grupo_cheio");
            Exige(((string)r["erro"]!["frase"]!).StartsWith("Esse grupo"), "a frase da recusa vai como veio");
            string erro = ponte.Receber(Origem + "/", Cmd("demo.explodir", dados: "{}"))!;
            ExigeErro(erro, Ponte.Motivo.Falhou);
            Exige(!erro.Contains("fulano") && !erro.Contains("Invalid"), $"a mensagem da exceção não sai: {erro}");
            Exige(log.Any(l => l.Contains("InvalidOperationException")) && !log.Any(l => l.Contains("fulano")), "o log leva o tipo, nunca a mensagem: " + string.Join(" | ", log));
            string vazou = ponte.Receber(Origem + "/", Cmd("demo.vazar", dados: "{}"))!;
            Exige(!vazou.Contains("203.0.113.25"), $"a frase com IP é trocada: {vazou}");
        });

        CasoSemBomba(caso, "web-ponte-modulo-dado-sensivel", () =>
        {
            JsonObject Grupos() => new()
            {
                ["grupos"] = new JsonArray(new JsonObject { ["nome"] = "10.0.0.1", ["pessoas"] = 3 }, new JsonObject { ["nome"] = "Galera", ["pessoas"] = 5 }),
                ["apelidos"] = new JsonArray("Lia", "Bearer abc.def"),
            };
            var guardado = Grupos();
            var (ponte, saidas, log) = ComModulo(new ModuloDaPonte("demo", () => guardado)
                .Acao("listar", _ => Grupos())
                .AcaoAsync("listarDepois", async (_, _) => { await Task.Yield(); return Grupos(); })
                .Acao("chave", _ => new JsonObject { ["203.0.113.25"] = 1 }));
            void Confere(string json, string onde)
            {
                var d = Resp(json)["dados"]!;
                Exige(!json.Contains("10.0.0.1") && !json.Contains("abc.def"), $"{onde}: o texto sensível não sai: {json}");
                Exige((string)d["grupos"]![0]!["nome"]! == "•••" && (int)d["grupos"]![0]!["pessoas"]! == 3 && (string)d["grupos"]![1]!["nome"]! == "Galera"
                    && (string)d["apelidos"]![0]! == "Lia" && (string)d["apelidos"]![1]! == "•••", $"{onde}: só a folha é trocada: {d.ToJsonString()}");
            }
            Confere(ponte.Receber(Origem + "/", Cmd("demo.obter", dados: "{}"))!, "obter");
            Confere(ponte.EventoDeModulo("demo")!, "mudou");
            Confere(ponte.Receber(Origem + "/", Cmd("demo.listar", dados: "{}"))!, "ação");
            Exige(ponte.Receber(Origem + "/", Cmd("demo.listarDepois", dados: "{}")) == null, "a assíncrona não responde na hora");
            Confere(Saida(saidas), "ação assíncrona");
            Exige((string)guardado["grupos"]![0]!["nome"]! == "10.0.0.1", "o estado guardado pelo módulo não é alterado");
            Exige(log.Any(l => l.Contains("demo.obter.grupos[].nome")) && !log.Any(l => l.Contains("10.0.0.1") || l.Contains("abc.def")), "o log leva o caminho, nunca o valor: " + string.Join(" | ", log));
            int linhas = log.Count;
            ponte.Receber(Origem + "/", Cmd("demo.obter", dados: "{}"));
            Exige(log.Count == linhas, "o mesmo campo não enche o log");
            // o filtro da mensagem inteira continua como última barreira (aqui, o dado está no nome do campo)
            ExigeErro(ponte.Receber(Origem + "/", Cmd("demo.chave", dados: "{}")), Ponte.Motivo.DadoRecusado);
        });

        CasoSemBomba(caso, "web-ponte-modulo-assincrona", () =>
        {
            var liberar = new TaskCompletionSource();
            var cancelada = new TaskCompletionSource();
            var (ponte, saidas, _) = ComModulo(new ModuloDaPonte("demo", () => new JsonObject())
                .AcaoAsync("buscar", async (d, _) => { string nome = d.Texto("nome", 20); await liberar.Task; return new JsonObject { ["nome"] = nome }; })
                .AcaoAsync("falhar", async (_, _) => { await Task.Yield(); throw new HttpRequestException("segredo"); })
                .AcaoAsync("recusar", async (_, _) => { await Task.Yield(); throw new RecusaDaPonte("convite_invalido", "Esse convite não vale mais. Peça um novo."); })
                .AcaoAsync("demorar", async (_, ct) => { try { await Task.Delay(Timeout.Infinite, ct); } finally { cancelada.TrySetResult(); } return null; }, TimeSpan.FromMilliseconds(50)));
            Exige(ponte.Receber(Origem + "/", Cmd("demo.buscar", "a1", "{\"nome\":\"ana\"}")) == null && saidas.Count == 0, "a resposta não sai antes de a ação terminar");
            liberar.SetResult(); // os dados já foram copiados: o documento do pedido não existe mais
            var r = Resp(Saida(saidas));
            Exige((string)r["re"]! == "a1" && (bool)r["ok"]! && (string)r["dados"]!["nome"]! == "ana", $"a resposta sai depois, com o mesmo id: {r.ToJsonString()}");
            ponte.Receber(Origem + "/", Cmd("demo.falhar", dados: "{}"));
            string falha = Saida(saidas);
            ExigeErro(falha, Ponte.Motivo.Falhou);
            Exige(!falha.Contains("segredo"), "a mensagem da exceção não sai");
            ponte.Receber(Origem + "/", Cmd("demo.recusar", dados: "{}"));
            ExigeErro(Saida(saidas), "convite_invalido");
            ponte.Receber(Origem + "/", Cmd("demo.demorar", dados: "{}"));
            ExigeErro(Saida(saidas), Ponte.Motivo.Demorou);
            Exige(cancelada.Task.Wait(TimeSpan.FromSeconds(10)), "passado o prazo, o token da ação é cancelado");
            // sem por onde enviar, a assíncrona é recusada em vez de sumir
            var muda = Nova();
            muda.Registrar(new ModuloDaPonte("demo", () => new JsonObject()).AcaoAsync("x", (_, _) => Task.FromResult<JsonObject?>(null)));
            ExigeErro(muda.Receber(Origem + "/", Cmd("demo.x", dados: "{}")), Ponte.Motivo.Falhou);
        });

        CasoSemBomba(caso, "web-ponte-modulo-cancelamento", () =>
        {
            var comecou = new TaskCompletionSource();
            var cancelada = new TaskCompletionSource();
            var ordem = new List<string>();
            var (ponte, saidas, _) = ComModulo(new ModuloDaPonte("demo", () => new JsonObject())
                .AcaoAsync("anotar", (d, _) => { ordem.Add(d.Texto("n", 8)); return Task.FromResult<JsonObject?>(null); })
                .AcaoAsync("esperar", async (_, ct) => { comecou.SetResult(); try { await Task.Delay(Timeout.Infinite, ct); } finally { cancelada.TrySetResult(); } return null; }));
            // a ação começa fora do evento da página (postada), na ordem de chegada
            var postadas = new List<Action>();
            ponte.Adiar = postadas.Add;
            ponte.Receber(Origem + "/", Cmd("demo.anotar", dados: "{\"n\":\"um\"}"));
            ponte.Receber(Origem + "/", Cmd("demo.anotar", dados: "{\"n\":\"dois\"}"));
            Exige(ordem.Count == 0 && saidas.Count == 0 && postadas.Count == 2, "nada começa dentro do Receber");
            postadas.ForEach(x => x()); postadas.Clear();
            Exige(ordem.SequenceEqual(["um", "dois"]), "na ordem de chegada");
            Saida(saidas); Saida(saidas);
            var (encerrada, mudas, _) = ComModulo(new ModuloDaPonte("demo", () => new JsonObject()).AcaoAsync("anotar", (_, _) => { ordem.Add("não"); return Task.FromResult<JsonObject?>(null); }));
            encerrada.Adiar = postadas.Add;
            encerrada.Receber(Origem + "/", Cmd("demo.anotar", dados: "{}"));
            encerrada.Encerrar();
            postadas.ForEach(x => x()); postadas.Clear();
            Exige(!ordem.Contains("não") && mudas.Count == 0, "ponte encerrada entre postar e executar: a ação não roda");
            ponte.Adiar = acao => acao();
            ponte.Receber(Origem + "/", Cmd("demo.esperar", dados: "{}"));
            Exige(comecou.Task.Wait(TimeSpan.FromSeconds(10)), "a ação deveria ter começado");
            ponte.Encerrar();
            Exige(cancelada.Task.Wait(TimeSpan.FromSeconds(10)), "descartar a casca cancela a ação");
            Exige(!saidas.TryTake(out _, TimeSpan.FromMilliseconds(200)), "e nenhuma resposta sai depois");
        });

        caso("web-ponte-modulo-evento", () =>
        {
            int n = 1, montagens = 0;
            var guardado = new JsonObject { ["fixo"] = true };
            var (ponte, _, _) = ComModulo(new ModuloDaPonte("demo", () => { montagens++; return new JsonObject { ["n"] = n }; }));
            ponte.Registrar(new ModuloDaPonte("parado", () => guardado));
            var e = Resp(ponte.EventoDeModulo("demo"));
            Exige((string)e["tipo"]! == "demo.mudou" && (int)e["dados"]!["n"]! == 1 && montagens == 1, $"o primeiro aviso sai, montando o estado uma vez: {e.ToJsonString()}");
            Exige(ponte.EventoDeModulo("demo") == null, "estado igual não volta a viajar");
            n = 2;
            Exige(ponte.EventoDeModulo("demo") != null, "estado novo viaja");
            ponte.Receber(Origem + "/", Cmd("demo.obter", dados: "{}"));
            Exige(ponte.EventoDeModulo("demo") != null, "depois de um obter o próximo aviso sai, para a página não ficar atrás");
            Exige(ponte.EventoDeModulo("outro") == null && ponte.Evento("outro.mudou", new JsonObject()) == null, "só os módulos registrados têm evento");
            // um estado guardado (o mesmo objeto a cada chamada) não quebra na segunda vez
            Exige(ponte.EventoDeModulo("parado") != null && (bool)Resp(ponte.Receber(Origem + "/", Cmd("parado.obter", dados: "{}")))["ok"]!
                && (bool)Resp(ponte.Receber(Origem + "/", Cmd("parado.obter", dados: "{}")))["ok"]!, "o estado reaproveitado é copiado");
        });

        caso("web-ponte-leitor-estrito", () =>
        {
            using var doc = JsonDocument.Parse("{\"t\":\"abc\",\"vazio\":\"\",\"n\":5,\"f\":1.5,\"b\":true,\"id\":\"c-abcdefgh1234\",\"ruim\":\"c-ABC\",\"l\":[\"a\",\"b\"],\"lm\":[1],\"nulo\":null}");
            var d = new LeitorDeDados(doc.RootElement.Clone());
            Exige(d.Texto("t", 3) == "abc" && d.TextoOpcional("nada", 3) == null && d.TextoOpcional("nulo", 3) == null && d.TextoOpcional("vazio", 3) == "", "texto");
            Exige(d.Inteiro("n", 0, 5) == 5 && d.Booleano("b") && d.Id("id") == "c-abcdefgh1234" && d.UmDe("t", "x", "abc") == "abc", "número, sim/não, id e um-de");
            Exige(d.ListaDeTexto("l", 2, 1).SequenceEqual(["a", "b"]), "lista");
            void Recusa(Action ler, string oQue)
            {
                try { ler(); }
                catch (RecusaDaPonte r) when (r.Codigo == Ponte.Motivo.RequisicaoInvalida) { return; }
                throw new Exception($"deveria recusar: {oQue}");
            }
            Recusa(() => d.Texto("t", 2), "texto longo"); Recusa(() => d.Texto("vazio", 3), "texto vazio"); Recusa(() => d.Texto("nada", 3), "ausente"); Recusa(() => d.Texto("n", 3), "número como texto");
            Recusa(() => d.Inteiro("n", 6, 9), "abaixo do mínimo"); Recusa(() => d.Inteiro("f", 0, 9), "fracionário"); Recusa(() => d.Inteiro("t", 0, 9), "texto como número");
            Recusa(() => d.Booleano("n"), "número como sim/não"); Recusa(() => d.Id("ruim"), "id fora do formato"); Recusa(() => d.Id("t"), "id curto");
            Recusa(() => d.UmDe("t", "x"), "valor fora da lista"); Recusa(() => d.ListaDeTexto("l", 1, 5), "itens demais"); Recusa(() => d.ListaDeTexto("lm", 3, 5), "item que não é texto"); Recusa(() => d.ListaDeTexto("t", 3, 5), "não é lista");
            Recusa(() => new LeitorDeDados(default).Texto("t", 3), "sem dados");
        });

        caso("web-ponte-tela-ir", () =>
        {
            var idas = new List<(string, string?)>();
            var ponte = Nova();
            ExigeErro(ponte.Receber(Origem + "/", Cmd("tela.ir", dados: "{\"tela\":\"inicio\"}")), Ponte.Motivo.ComandoDesconhecido);
            ponte.IrParaTela = (t, id) => idas.Add((t, id));
            foreach (SideView vista in Enum.GetValues<SideView>())
                Exige((bool)Resp(ponte.Receber(Origem + "/", Cmd("tela.ir", dados: $"{{\"tela\":\"{RotasDaCasca.Tela(vista)}\"}}")))["ok"]!, $"a rota de {vista} deveria valer");
            Exige(idas.Count == Enum.GetValues<SideView>().Length && idas.Select(i => i.Item1).Distinct().Count() == idas.Count, "cada vista tem a sua rota");
            ponte.Receber(Origem + "/", Cmd("tela.ir", dados: "{\"tela\":\"fichario\",\"id\":\"c-abcdefgh1234\"}"));
            Exige(idas[^1] == ("fichario", "c-abcdefgh1234"), "o id vai junto");
            foreach (var ruim in new[] { "{\"tela\":\"fichario\",\"id\":\"amigo\"}", "{}", "{\"tela\":\"teste\"}", "{\"tela\":\"Inicio\"}", "{\"tela\":1}", "{\"tela\":\"inicio\",\"id\":\"../x\"}", "{\"tela\":\"inicio\",\"id\":1}" })
                ExigeErro(ponte.Receber(Origem + "/", Cmd("tela.ir", dados: ruim)), Ponte.Motivo.RequisicaoInvalida);
        });

        var sair = new DialogoWeb("Sair", "Sair do grupo?", [new("ficar", "Ficar"), new("sair", "Sair", TipoDeBotao.Perigo)]);
        var renomear = new DialogoWeb("Renomear", "Novo nome", [new("salvar", "Salvar", TipoDeBotao.Primario), new("cancelar", "Cancelar")], Campo: new(20, "Antigo"));

        CasoSemBomba(caso, "web-ponte-dialogo-na-casca", () =>
        {
            var eventos = new List<(string Tipo, JsonObject Dados)>();
            var adiados = new List<Action>();
            var dialogos = new DialogosDaCasca(() => true, (t, d) => { eventos.Add((t, d)); return true; }, _ => throw new Exception("não deveria cair no nativo"), _ => throw new Exception("não deveria cair no aviso nativo"), adiados.Add);
            var a = dialogos.PerguntarAsync(sair);
            var b = dialogos.PedirTextoAsync(renomear);
            void Bombear() { while (adiados.Count > 0) { var x = adiados[0]; adiados.RemoveAt(0); x(); } }
            Exige(eventos.Count == 0, "nada abre na pilha de quem pediu");
            Bombear();
            Exige(eventos.Count == 1 && eventos[0].Tipo == "dialogo.abrir", "um diálogo por vez");
            var d1 = eventos[0].Dados;
            Exige((string)d1["titulo"]! == "Sair" && (string)d1["padrao"]! == "sair" && (string)d1["botoes"]![1]!["tipo"]! == "perigo" && d1["campo"] == null, $"o evento leva a pergunta: {d1.ToJsonString()}");
            string id = (string)d1["id"]!;
            Exige(!dialogos.Responder("outro", "sair", null) && !a.IsCompleted, "resposta de outro diálogo é ignorada");
            Exige(dialogos.Responder(id, "sair", null) && a.Wait(5000) && a.Result == "sair", "a resposta resolve com o id do botão");
            Exige(!dialogos.Responder(id, "sair", null), "responder duas vezes não vale");
            Exige(eventos.Count == 1, "o próximo abre depois, fora do evento da página");
            Bombear();
            Exige(eventos.Count == 2 && (int)eventos[1].Dados["campo"]!["maximo"]! == 20, "o da fila abre em seguida");
            Exige(dialogos.Responder((string)eventos[1].Dados["id"]!, "salvar", "  Novo  ") && b.Wait(5000) && b.Result == "Novo", "o texto volta aparado");
            var c = dialogos.PedirTextoAsync(renomear);
            Bombear();
            Exige(dialogos.Responder((string)eventos[^1].Dados["id"]!, "cancelar", "Novo") && c.Wait(5000) && c.Result == null, "cancelar não devolve o texto");
            // resposta inválida do diálogo aberto: vale como cancelar e a fila anda
            string Abrir() { Bombear(); return (string)eventos[^1].Dados["id"]!; }
            var errado = dialogos.PerguntarAsync(sair);
            var longo = dialogos.PerguntarAsync(renomear);
            var semCampo = dialogos.PerguntarAsync(sair);
            Exige(!dialogos.Responder(Abrir(), "apagar", null) && errado.Wait(5000) && errado.Result == null, "botão que não é dele cancela");
            Exige(!dialogos.Responder(Abrir(), "salvar", new string('a', 21)) && longo.Wait(5000) && longo.Result == null, "texto acima do teto cancela");
            Exige(!dialogos.Responder(Abrir(), "sair", "texto sem campo") && semCampo.Wait(5000) && semCampo.Result == null, "texto sem campo cancela");
            var cortado = new DialogoWeb("t", "x", [new("ok", "OK")], Campo: new(3, "abcdef")).ParaJson("d9");
            var emoji = new DialogoWeb("t", "x", [new("ok", "OK")], Campo: new(3, "ab\U0001F600")).ParaJson("d9");
            Exige((string)cortado["campo"]!["valor"]! == "abc" && (string)emoji["campo"]!["valor"]! == "ab", "o valor inicial é cortado no teto, sem partir um emoji");
            var d = dialogos.PerguntarAsync(sair);
            var e = dialogos.PerguntarAsync(sair);
            Bombear();
            dialogos.CancelarTudo();
            Exige(d.Wait(5000) && e.Wait(5000) && d.Result == null && e.Result == null && eventos[^1].Tipo == "dialogo.fechar", "casca fora da vista: o aberto e a fila viram cancelado");
            dialogos.Avisar("Salvo.", TipoDeAviso.Sucesso);
            Exige(eventos[^1].Tipo == "aviso.mostrar" && (string)eventos[^1].Dados["tipo"]! == "sucesso", "o aviso vai à página");
            ExigeLanca(() => _ = dialogos.PerguntarAsync(new DialogoWeb("t", "x", [])).GetAwaiter().GetResult(), "sem botão deveria lançar");
            // os nomes dos eventos estão na lista fechada e o comando chega ao serviço
            var ponte = Nova();
            foreach (var (tipo, dados) in eventos) Exige(ponte.Evento(tipo, (JsonObject)dados.DeepClone()) != null, $"a ponte deveria deixar sair {tipo}");
            ExigeErro(ponte.Receber(Origem + "/", Cmd("dialogo.responder", dados: "{\"id\":\"d1\"}")), Ponte.Motivo.ComandoDesconhecido);
            var respostas = new List<(string, string?, string?)>();
            ponte.ResponderDialogo = (i, botao, texto) => respostas.Add((i, botao, texto));
            Exige((bool)Resp(ponte.Receber(Origem + "/", Cmd("dialogo.responder", dados: "{\"id\":\"d1\",\"botao\":\"sair\"}")))["ok"]!, "responder é aceito");
            ponte.Receber(Origem + "/", Cmd("dialogo.responder", dados: "{\"id\":\"d2\"}"));
            Exige(respostas.SequenceEqual([("d1", "sair", null), ("d2", null, null)]), "sem botão = cancelou");
            ExigeErro(ponte.Receber(Origem + "/", Cmd("dialogo.responder", dados: "{\"botao\":\"sair\"}")), Ponte.Motivo.RequisicaoInvalida);
            // fora do formato já na ponte: recusa o pedido e cancela o diálogo
            respostas.Clear();
            ExigeErro(ponte.Receber(Origem + "/", Cmd("dialogo.responder", dados: $"{{\"id\":\"d3\",\"botao\":\"{new string('a', 33)}\"}}")), Ponte.Motivo.RequisicaoInvalida);
            ExigeErro(ponte.Receber(Origem + "/", Cmd("dialogo.responder", dados: $"{{\"id\":\"d4\",\"botao\":\"sair\",\"texto\":\"{new string('a', 2001)}\"}}")), Ponte.Motivo.RequisicaoInvalida);
            Exige(respostas.SequenceEqual([("d3", null, null), ("d4", null, null)]), "resposta fora do formato chega como cancelamento");
        });

        CasoSemBomba(caso, "web-ponte-dialogo-troca-de-tela", () =>
        {
            var eventos = new List<(string Tipo, JsonObject Dados)>();
            var adiados = new Queue<Action>();
            void Bombear() { while (adiados.TryDequeue(out var x)) x(); }
            var nativos = new List<string>();
            var relogios = new List<Action>();
            bool aVista = true;
            int focos = 0;
            var dialogos = new DialogosDaCasca(() => aVista, (t, d) => { eventos.Add((t, d)); return true; }, d => { nativos.Add(d.Titulo); return new("sair", null); }, _ => { }, adiados.Enqueue)
            {
                Focar = () => focos++,
                Depois = (_, a) => relogios.Add(a),
            };
            var daLive = sair with { Titulo = "Encerrar", Global = true };
            var daTela = dialogos.PerguntarAsync(sair);
            var global = dialogos.PerguntarAsync(daLive);
            var naFila = dialogos.PerguntarAsync(sair);
            Exige(dialogos.Perguntando, "há pergunta");
            Bombear();
            Exige(focos == 1, "a casca recebe o foco quando a pergunta vai à página");
            dialogos.CancelarDaTela(caixaPerdida: false);
            Bombear();
            Exige(daTela.Wait(5000) && daTela.Result == null && naFila.Wait(5000) && naFila.Result == null && !global.IsCompleted, "a troca de tela cancela as da tela e deixa a global");
            string id = (string)eventos[^1].Dados["id"]!;
            Exige(eventos[^1].Tipo == "dialogo.abrir" && (string)eventos[^1].Dados["titulo"]! == "Encerrar", "a global abre em seguida");
            int antes = eventos.Count;
            dialogos.CancelarDaTela(caixaPerdida: false);
            Exige(eventos.Count == antes && !global.IsCompleted, "a global aberta atravessa a troca");
            dialogos.CancelarDaTela(caixaPerdida: true); // recarregou: a caixa se foi
            Bombear();
            Exige(eventos[^1].Tipo == "dialogo.abrir" && (string)eventos[^1].Dados["id"]! != id && !global.IsCompleted, "a global abre de novo");
            aVista = false;
            dialogos.CancelarDaTela(caixaPerdida: true); // a casca saiu da vista
            Bombear();
            Exige(global.Wait(5000) && global.Result == "sair" && nativos.SequenceEqual(["Encerrar"]) && !dialogos.Perguntando, "sem a casca, a global vai para o diálogo do Windows");

            // a página que não confirma que recebeu
            aVista = true; nativos.Clear(); relogios.Clear();
            var muda = dialogos.PerguntarAsync(sair);
            Bombear();
            relogios[^1]();
            Exige(eventos[^1].Tipo == "dialogo.fechar" && muda.Wait(5000) && muda.Result == "sair" && nativos.SequenceEqual(["Sair"]), "sem confirmação, vira diálogo do Windows e a fila anda");
            nativos.Clear();
            var ok = dialogos.PerguntarAsync(sair);
            Bombear();
            id = (string)eventos[^1].Dados["id"]!;
            dialogos.Abriu(id);
            relogios[^1]();
            Exige(nativos.Count == 0 && !ok.IsCompleted, "confirmada, fica na página");
            dialogos.Responder(id, "ficar", null);
            Exige(ok.Wait(5000) && ok.Result == "ficar", "e a resposta vale");

            var ponte = Nova();
            ExigeErro(ponte.Receber(Origem + "/", Cmd("dialogo.aberto", dados: "{\"id\":\"d1\"}")), Ponte.Motivo.ComandoDesconhecido);
            var chegaram = new List<string>();
            ponte.DialogoAberto = chegaram.Add;
            Exige((bool)Resp(ponte.Receber(Origem + "/", Cmd("dialogo.aberto", dados: "{\"id\":\"d1\"}")))["ok"]! && chegaram.SequenceEqual(["d1"]), "a confirmação chega ao serviço");
        });

        CasoSemBomba(caso, "web-ponte-modulo-prazo-e-pergunta", () =>
        {
            var fim = new TaskCompletionSource();
            var (ponte, saidas, _) = ComModulo(new ModuloDaPonte("demo", () => new JsonObject())
                .AcaoAsync("perguntar", async (_, _) => { await fim.Task; return null; }, TimeSpan.FromMilliseconds(100)));
            bool perguntando = true;
            ponte.Perguntando = () => Volatile.Read(ref perguntando);
            ponte.Receber(Origem + "/", Cmd("demo.perguntar", dados: "{}"));
            Exige(!saidas.TryTake(out _, TimeSpan.FromMilliseconds(600)), "com a pergunta esperando a pessoa o prazo não conta");
            Volatile.Write(ref perguntando, false);
            ExigeErro(Saida(saidas), Ponte.Motivo.Demorou);
        });

        caso("web-ponte-modulo-fora-da-tela", () =>
        {
            int n = 0;
            var (ponte, _, _) = ComModulo(new ModuloDaPonte("demo", () => new JsonObject()).Acao("somar", _ => { n++; return null; }));
            var global = new ModuloDaPonte("selo", () => new JsonObject(), global: true).Acao("somar", _ => { n++; return null; });
            ponte.Registrar(global);
            ponte.NaTela = _ => false;
            ExigeErro(ponte.Receber(Origem + "/", Cmd("demo.somar", dados: "{}")), Ponte.Motivo.ForaDaTela);
            Exige(n == 0 && (bool)Resp(ponte.Receber(Origem + "/", Cmd("demo.obter", dados: "{}")))["ok"]!, "fora da tela a ação é recusada e o obter vale");
            Exige((bool)Resp(ponte.Receber(Origem + "/", Cmd("selo.somar", dados: "{}")))["ok"]! && n == 1, "o módulo global age de qualquer tela");
            global.ConferirRota(null);
            new ModuloDaPonte("demo", () => new JsonObject()).ConferirRota("arquivos");
            ExigeLanca(() => new ModuloDaPonte("demo", () => new JsonObject()).ConferirRota(null), "módulo sem tela e não global deveria ser recusado");
        });

        caso("web-ponte-modulo-estado-que-lanca", () =>
        {
            var (ponte, _, log) = ComModulo(new ModuloDaPonte("demo", () => throw new InvalidOperationException("x")));
            for (int i = 0; i < 200; i++) Exige(ponte.EventoDeModulo("demo") == null, "estado que lança não vira evento");
            Exige(log.Count == 7, $"5 primeiras e uma a cada 100: {log.Count}");
        });

        CasoSemBomba(caso, "web-ponte-modulo-encerrar-com-defeito", () =>
        {
            var registrou = new TaskCompletionSource();
            var (ponte, _, log) = ComModulo(new ModuloDaPonte("demo", () => new JsonObject())
                .AcaoAsync("esperar", async (_, ct) => { ct.Register(() => throw new InvalidOperationException("callback")); registrou.SetResult(); await Task.Delay(Timeout.Infinite, ct); return null; }));
            ponte.Receber(Origem + "/", Cmd("demo.esperar", dados: "{}"));
            Exige(registrou.Task.Wait(5000), "a ação deveria ter começado");
            ponte.Encerrar(); // não pode lançar: quem descarta a casca ainda solta o navegador
            Exige(log.Any(l => l.Contains("cancelada")), "o defeito vai ao log: " + string.Join(" | ", log));
        });

        CasoSemBomba(caso, "web-ponte-dialogo-nativo", () =>
        {
            // o caso de Arquivos: três botões, o perigoso fora do padrão, em todas as ordens
            BotaoDoDialogo abrir = new("abrir", "Abrir", TipoDeBotao.Perigo), cancelar = new("cancelar", "Cancelar"), pasta = new("pasta", "Mostrar na pasta", TipoDeBotao.Primario);
            foreach (var ordem in new BotaoDoDialogo[][] { [abrir, cancelar, pasta], [abrir, pasta, cancelar], [cancelar, abrir, pasta], [cancelar, pasta, abrir], [pasta, abrir, cancelar], [pasta, cancelar, abrir] })
            {
                var d = new DialogoWeb("Abrir", "Abrir o arquivo?", ordem, "pasta");
                var pagina = DialogoNativo.Pagina(d);
                Exige(pagina.AllowCancel && DialogoNativo.Escolhido(TaskDialogButton.Cancel) == null, "Esc e X cancelam");
                Exige(pagina.Buttons.Select(b => (b.Text, DialogoNativo.Escolhido(b))).SequenceEqual(ordem.Select(b => ((string?)b.Rotulo, (string?)b.Id))), "cada rótulo leva o seu id");
                Exige(DialogoNativo.Escolhido(pagina.DefaultButton!) == "pasta" && pagina.Icon == TaskDialogIcon.Warning, "o padrão é o pedido, com o ícone de atenção");
                var reserva = DialogoNativo.Reserva(d);
                Exige(reserva.Ok == pasta && reserva.Texto.Contains("Mostrar na pasta") && !reserva.PadraoNoCancelar, "na reserva o OK é o padrão seguro");
                // principal de perigo: o Enter e o OK da reserva vão no que não destrói
                var perigo = d with { Padrao = "abrir" };
                Exige(DialogoNativo.Escolhido(DialogoNativo.Pagina(perigo).DefaultButton!) != "abrir" && DialogoNativo.Reserva(perigo).Ok is { Tipo: not TipoDeBotao.Perigo }, "o perigoso não é o padrão nem o OK da reserva");
                // o TaskDialog não abre: a reserva responde, e fechar (não deu OK) nunca escolhe nada
                int falhas = 0;
                Exige(DialogoNativo.Perguntar(perigo, _ => throw new InvalidOperationException(), _ => false, _ => falhas++) == null && falhas == 1, "fechar a reserva cancela");
                Exige(DialogoNativo.Perguntar(perigo, _ => throw new InvalidOperationException(), _ => true) is "cancelar" or "pasta", "o OK da reserva nunca abre");
                Exige(DialogoNativo.Perguntar(d, p => p.Buttons.First(b => b.Text == "Abrir"), _ => false) == "abrir", "o clique no TaskDialog vale pelo botão");
                Exige(DialogoNativo.Perguntar(perigo, _ => TaskDialogButton.Cancel, _ => true) == null, "fechar o TaskDialog cancela");
            }
            // FocoNoSeguro (convite por link): o principal não é de perigo, mas o Enter não pode aceitar sem querer
            var convite = new DialogoWeb("Convite", "Entrar?", [new("nao", "Agora não"), new("entrar", "Entrar no grupo", TipoDeBotao.Primario)], FocoNoSeguro: true);
            Exige(DialogoNativo.Inicial(convite).Id == "nao" && DialogoNativo.Reserva(convite) is { PadraoNoCancelar: true, Ok.Id: "entrar" }, "foco no seguro vale também no diálogo do Windows");
            // dois botões: a reserva confirma o perigoso só com OK, e o Enter fica no Cancelar
            var sairDoGrupo = DialogoNativo.Reserva(sair);
            Exige(sairDoGrupo.Ok?.Id == "sair" && sairDoGrupo.PadraoNoCancelar, "confirmação de perigo com o padrão no Cancelar");
            Exige(DialogoNativo.Escolhido(DialogoNativo.Pagina(sair).DefaultButton!) == "ficar", "no TaskDialog o Enter fica");
            // três de perigo: não há OK possível
            var todos = new DialogoWeb("t", "x", [new("a", "A", TipoDeBotao.Perigo), new("b", "B", TipoDeBotao.Perigo), new("c", "C & D", TipoDeBotao.Perigo)]);
            Exige(DialogoNativo.Reserva(todos).Ok == null && DialogoNativo.Perguntar(todos, _ => throw new InvalidOperationException(), _ => true) == null, "sem OK de perigo");
            Exige(DialogoNativo.Pagina(todos).Buttons.Any(b => b.Text == "C && D"), "o & do rótulo não vira atalho");
        });

        CasoSemBomba(caso, "web-ponte-dialogo-sem-casca", () =>
        {
            var nativos = new List<string>();
            var avisos = new List<string>();
            var adiados = new Queue<Action>();
            void Bombear() { while (adiados.TryDequeue(out var x)) x(); }
            DialogosDaCasca dialogos = null!;
            Task<string?>? reentrante = null;
            dialogos = new DialogosDaCasca(() => false, (_, _) => throw new Exception("sem casca nada vai à página"),
                d =>
                {
                    nativos.Add(d.Titulo);
                    if (nativos.Count == 1) { reentrante = dialogos.PerguntarAsync(renomear); Bombear(); Exige(nativos.Count == 1, "com um MessageBox aberto o próximo espera na fila"); }
                    return new("sair", d.Campo == null ? null : "Outro");
                }, avisos.Add, adiados.Enqueue);
            var a = dialogos.PerguntarAsync(sair);
            Exige(nativos.Count == 0 && !a.IsCompleted, "o MessageBox nunca abre na pilha de quem pediu");
            Bombear();
            Exige(a.Wait(5000) && a.Result == "sair" && reentrante!.Wait(5000) && nativos.SequenceEqual(["Sair", "Renomear"]), "cai no diálogo de sempre, um por vez");
            dialogos.Avisar("Salvo.");
            Exige(avisos.SequenceEqual(["Salvo."]), "e o aviso vai ao de sempre");
            // a página não aceitou o evento (dado suprimido): o nativo cobre
            var suprimido = new DialogosDaCasca(() => true, (_, _) => false, _ => null, avisos.Add, adiados.Enqueue);
            var c = suprimido.PerguntarAsync(sair);
            Bombear();
            Exige(c.Wait(5000) && c.Result == null, "evento que não saiu vira diálogo nativo");
        });
    }
}

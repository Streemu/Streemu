using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Streemu.Telemetria;
using Streemu.Ui.Web;

// O evento erro_web (docs/TELEMETRIA.md): o que a página e a ponte relatam. Sem janela nem navegador: a ponte é regra pura e o destino dos eventos é uma lista.
static class CasosDoErroWeb
{
    const string Origem = "https://interface.streemu.invalid";

    static void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }

    static void Caso(Action<string, Action> caso, string nome, Action<List<(string Tipo, string Json)>> corpo) => caso(nome, () =>
    {
        var antes = SynchronizationContext.Current;
        var emitirAntes = UiSinais.Emitir;
        var eventos = new List<(string, string)>();
        SynchronizationContext.SetSynchronizationContext(null); // as ações assíncronas não dependem de uma bomba de mensagens
        ErroWeb.ReiniciarParaTeste();
        UiSinais.Emitir = (tipo, dados) => { if (tipo == ErroWeb.Tipo) lock (eventos) eventos.Add((tipo, dados.ToJsonString())); };
        try { corpo(eventos); }
        finally { UiSinais.Emitir = emitirAntes; ErroWeb.ReiniciarParaTeste(); SynchronizationContext.SetSynchronizationContext(antes); }
    });

    static Ponte Nova(string superficie = "casca") => new(Origem, () => true, () => "escuro", "0.6.0", _ => { }) { Superficie = superficie };

    static string? Pedir(Ponte ponte, string tipo, JsonObject dados) =>
        ponte.Receber(Origem + "/", new JsonObject { ["v"] = 1, ["id"] = "c1", ["tipo"] = tipo, ["dados"] = dados }.ToJsonString());

    static JsonObject Evento(List<(string Tipo, string Json)> eventos, int i) { lock (eventos) return (JsonObject)JsonNode.Parse(eventos[i].Json)!; }

    public static void Registrar(Action<string, Action> caso)
    {
        Caso(caso, "web-ponte-erro-web-pagina-so-o-que-passa-na-regra", eventos =>
        {
            var ponte = Nova("barra");
            var r = Pedir(ponte, "app.erroDaPagina", new() { ["tipo"] = "TypeError", ["onde"] = "principal.js:1:234567", ["contexto"] = "tela" });
            Exige(r != null && r.Contains("\"ok\":true"), "o relato é aceito: " + r);
            var e = Evento(eventos, 0);
            Exige((string)e["origem"]! == "pagina" && (string)e["superficie"]! == "barra" && (string)e["nome_erro"]! == "TypeError" && (string)e["onde"]! == "principal.js:1:234567"
                  && (string)e["contexto"]! == "tela" && e["tela"] != null, "campos: " + e.ToJsonString());
            // texto livre, URL e caminho nunca passam
            foreach (var (tipo, onde, contexto) in new[] {
                ("Ana não achou", "https://interface.streemu.invalid/dist/principal.js:1:2", "clique da Ana"),
                ("C:\\Users\\ana", "C:\\Users\\ana\\a.js:1:2", "x"),
                ("a b", "principal.js?quem=ana:1:2", "y"),
                (new string('a', 41), "principal.js", "z") })
                Pedir(ponte, "app.erroDaPagina", new() { ["tipo"] = tipo, ["onde"] = onde, ["contexto"] = contexto, ["mensagem"] = "segredo da Ana", ["pilha"] = "C:\\Users\\ana" });
            string tudo; lock (eventos) tudo = string.Join("\n", eventos.Select(x => x.Json));
            Exige(!tudo.Contains("Ana", StringComparison.OrdinalIgnoreCase) && !tudo.Contains("http") && !tudo.Contains("Users") && !tudo.Contains('?'), "vazou texto livre: " + tudo);
            var ruim = Evento(eventos, 1);
            Exige((string)ruim["nome_erro"]! == "outro" && (string)ruim["contexto"]! == "outro" && ruim["onde"] == null, "fora da regra vira outro ou some: " + ruim.ToJsonString());
            Pedir(ponte, "app.erroDaPagina", new() { ["tipo"] = 7, ["onde"] = new JsonArray(), ["contexto"] = true });
            Exige(ErroWeb.LerPagina() == 6, "o contador conta todos os relatos");
        });

        Caso(caso, "web-ponte-erro-web-repetido-grava-um-e-ha-teto", eventos =>
        {
            var ponte = Nova();
            for (int i = 0; i < 5; i++) Pedir(ponte, "app.erroDaPagina", new() { ["tipo"] = "TypeError", ["contexto"] = "ouvinte" });
            Exige(eventos.Count == 1 && ErroWeb.LerPagina() == 5, $"o mesmo erro grava um evento e soma no contador ({eventos.Count})");
            for (int i = 0; i < 50; i++) ErroWeb.DaPagina("casca", "TypeError", $"principal.js:1:{i}", "tela");
            Exige(eventos.Count == ErroWeb.Teto && ErroWeb.LerPagina() == 50, $"o teto da sessão é {ErroWeb.Teto} e o contador segue ({eventos.Count})");
        });

        Caso(caso, "web-ponte-erro-web-pedido-que-falha-conta-e-recusa-nao", eventos =>
        {
            var ponte = Nova();
            ponte.Registrar(new ModuloDaPonte("teste", () => new JsonObject())
                .Acao("quebrar", _ => throw new InvalidOperationException("C:\\Users\\ana\\segredo"))
                .Acao("recusar", _ => throw new RecusaDaPonte("valor_invalido", "Escolha outro valor e tente de novo.")));
            Pedir(ponte, "teste.recusar", new());
            Exige(eventos.Count == 0 && ErroWeb.LerPonte() == 0, "RecusaDaPonte é resposta normal: não conta");
            Pedir(ponte, "teste.quebrar", new());
            var e = Evento(eventos, 0);
            Exige((string)e["origem"]! == "ponte" && (string)e["acao"]! == "teste.quebrar" && (string)e["motivo"]! == "falhou" && (string)e["tipo_excecao"]! == "InvalidOperationException"
                  && !e.ToJsonString().Contains("ana"), "campos: " + e.ToJsonString());
            Exige(ErroWeb.LerPonte() == 1, "conta no intervalo");
        });

        Caso(caso, "web-ponte-erro-web-prazo-estourado-conta", eventos =>
        {
            var saidas = new BlockingCollection<string>();
            var ponte = Nova("janela");
            ponte.Enviar = saidas.Add;
            ponte.Registrar(new ModuloDaPonte("teste", () => new JsonObject()).AcaoAsync("lenta", async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return null; }, TimeSpan.FromMilliseconds(80)));
            Pedir(ponte, "teste.lenta", new());
            Exige(saidas.TryTake(out var resposta, TimeSpan.FromSeconds(10)) && resposta.Contains("demorou"), "o app responde demorou");
            var e = Evento(eventos, 0);
            Exige((string)e["motivo"]! == "demorou" && (string)e["acao"]! == "teste.lenta" && (string)e["superficie"]! == "janela" && e["tipo_excecao"] == null, "campos: " + e.ToJsonString());
        });

        Caso(caso, "web-ponte-erro-web-nome-so-de-classe-de-erro-ou-codigo", eventos =>
        {
            foreach (var nome in new[] { "TypeError", "DOMException", "sem_resposta", "Maria", "AnaErrorSilva", "falhou" })
                ErroWeb.DaPagina("casca", nome, null, "tela");
            var nomes = Enumerable.Range(0, eventos.Count).Select(i => (string)Evento(eventos, i)["nome_erro"]!).ToArray();
            Exige(nomes.SequenceEqual(["TypeError", "DOMException", "sem_resposta", "outro"]), "nomes: " + string.Join(",", nomes));
        });

        Caso(caso, "web-ponte-erro-web-defeito-de-contrato-e-estado-que-nao-monta", eventos =>
        {
            var ponte = Nova();
            bool quebrado = false;
            ponte.Registrar(new ModuloDaPonte("teste", () => quebrado ? throw new InvalidOperationException("segredo") : new JsonObject())
                .Acao("formato", d => { d.Texto("nome", 5); return null; })
                .Acao("trocando", _ => throw LeitorDeDados.ForaDoFormato()));
            var regra = Pedir(ponte, "teste.trocando", new()); // recusa do módulo com o mesmo código: resposta normal, não vai
            Exige(eventos.Count == 0 && regra!.Contains("requisicao_invalida"), "recusa do módulo não vai à telemetria");
            var leitor = Pedir(ponte, "teste.formato", new()); // o leitor não achou o campo: defeito de contrato
            Exige(leitor == regra && eventos.Count == 1, "a resposta à página é a mesma e o defeito conta: " + leitor);
            var f = Evento(eventos, 0);
            Exige((string)f["motivo"]! == "requisicao_invalida" && (string)f["acao"]! == "teste.formato", "formato: " + f.ToJsonString());
            Pedir(ponte, "comando.que.nao.existe", new());
            var e = Evento(eventos, 1);
            Exige((string)e["motivo"]! == "comando_desconhecido" && (string)e["acao"]! == "outra", "comando desconhecido: " + e.ToJsonString());
            Pedir(ponte, "app.iniciar", new() { ["interface"] = "web" });
            e = Evento(eventos, 2);
            Exige((string)e["motivo"]! == "requisicao_invalida" && (string)e["acao"]! == "app.iniciar", "requisição fora do formato: " + e.ToJsonString());
            quebrado = true;
            Exige(ponte.EventoDeModulo("teste") == null, "estado que não monta não sai");
            e = Evento(eventos, 3);
            Exige((string)e["acao"]! == "teste.mudou" && (string)e["motivo"]! == "falhou" && (string)e["tipo_excecao"]! == "InvalidOperationException" && !e.ToJsonString().Contains("segredo"), "estado: " + e.ToJsonString());
        });

        Caso(caso, "web-ponte-erro-web-queda-de-processo", eventos =>
        {
            // GPU e navegador chegam a cada casca: contam uma vez; o renderizador é de cada uma
            ErroWeb.DaQueda("casca", "gpu", false, 1);
            ErroWeb.DaQueda("barra", "gpu", false, 2);
            ErroWeb.DaQueda("casca", "renderizador", true, 1);
            ErroWeb.DaQueda("barra", "renderizador", true, 2);
            ErroWeb.DaQueda("casca", "o que a Ana fez", false, 1);
            Exige(eventos.Count == 4 && ErroWeb.LerQuedas() == 4, $"quedas: {eventos.Count}");
            var e = Evento(eventos, 1);
            Exige((string)e["origem"]! == "processo" && (string)e["processo"]! == "renderizador" && (bool)e["recarregou"]! && (string)e["superficie"]! == "casca", "campos: " + e.ToJsonString());
            Exige((string)Evento(eventos, 3)["processo"]! == "outro", "fora da lista vira outro");
            for (int i = 0; i < 30; i++) ErroWeb.DaQueda("janela", "renderizador", false, 3);
            Exige(eventos.Count == ErroWeb.TetoDeQuedas && ErroWeb.LerQuedas() == 30, $"teto de eventos de queda ({eventos.Count})");
        });
    }
}

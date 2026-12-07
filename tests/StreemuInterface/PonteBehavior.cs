using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Streemu;
using Streemu.Ui.Web;
using Streemu.Util;

/// <summary>
/// --ponte-check (spec 048, F3): a ponte da casca WebView2 com a página de teste (STREEMU_TEST_CASCA_PAGINA=1) numa MainForm fora da tela (x=-8000), sem roubar o foco de ninguém.
/// A página posta comandos de verdade (<c>chrome.webview.postMessage</c>) e guarda o que o app devolve (<c>window.mensagens</c>). Confere: <c>app.iniciar</c> responde com versão do app, contrato 1,
/// todas as capacidades e o tema; tipo fora da lista recebe <c>comando_desconhecido</c>; versão maior, <c>versao_nao_suportada</c>; mensagem sem objeto é descartada sem resposta; a origem
/// <c>about:blank</c> da página entregue por NavigateToString vale (nenhum descarte por origem); e a troca de tema chega à página como o evento <c>app.tema</c>.
/// Sem o runtime da WebView2 o exe sai com 2 (PULEI).
/// </summary>
static class PonteBehavior
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly List<string> Erros = [];

    public static void Run()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Erros.Add($"exceção na thread da tela: {e.Exception.GetType().Name}: {e.Exception.Message}");
        TaskScheduler.UnobservedTaskException += (_, e) => Erros.Add($"exceção sem dono: {e.Exception.GetBaseException().Message}");
        if (!AmbienteWeb.Disponivel()) { Console.WriteLine("PULEI: o runtime da WebView2 não existe neste PC."); Environment.Exit(2); }

        Environment.SetEnvironmentVariable("STREEMU_UI", "web");
        Environment.SetEnvironmentVariable("STREEMU_TEST_CASCA_PAGINA", "1");
        CascaWeb.ReiniciarParaTeste();
        using var form = new MainForm(true) { StartPosition = FormStartPosition.Manual, Location = new Point(-8000, 0), Size = new Size(1100, 700), ShowInTaskbar = false, WindowState = FormWindowState.Normal };
        Exception? falha = null;
        form.Shown += async (_, _) =>
        {
            try { await Passos(form); }
            catch (Exception e) { falha = e; }
            finally { form.Close(); }
        };
        Application.Run(form);
        if (falha != null) throw falha;
        GC.Collect(); GC.WaitForPendingFinalizers();
        Pump(200);
        Check(Erros.Count == 0, string.Join(" | ", Erros));
        Console.WriteLine("ponte-check OK: app.iniciar, comando desconhecido, versão maior, descarte sem resposta e o evento app.tema passam pela página de verdade.");
    }

    static async Task Passos(MainForm form)
    {
        await Ate(() => Campo<CascaWeb?>(form, "_cascaWeb") is { EmPe: true }, 30_000, "a casca não subiu em 30 s");
        var casca = Campo<CascaWeb>(form, "_cascaWeb");
        await Ate(async () => await casca.ExecutarAsync("typeof window.mensagens === 'object' ? 'sim' : 'nao'") == "\"sim\"", 20_000, "a página de teste não carregou (window.mensagens)");

        // app.iniciar de verdade: página -> WebMessageReceived -> Ponte -> PostWebMessageAsJson -> página
        await Postar(casca, "{v:1,id:'t1',tipo:'app.iniciar',dados:{interface:'app',versaoUi:'teste'}}");
        var r1 = await Mensagem(casca, 0, form);
        Check((int?)r1["v"] == 1 && (string?)r1["re"] == "t1" && (bool?)r1["ok"] == true, "app.iniciar deveria responder ok: " + r1.ToJsonString());
        var d = r1["dados"]!;
        Check((string?)d["versaoApp"] == Streemu.Program.Version && (int?)d["versaoContrato"] == 1, "versão do app e do contrato: " + d.ToJsonString());
        Check((string?)d["tema"] == (Theme.IsLight ? "claro" : "escuro"), "o tema é o do app agora: " + d.ToJsonString());
        var cap = (JsonObject)d["capacidades"]!;
        Check(cap.Count == Ponte.Capacidades.Count && Ponte.Capacidades.All(c => (bool?)cap[c] == true) && ((JsonObject)d["bloqueadas"]!).Count == 0, "no app todas as capacidades valem: " + cap.ToJsonString());
        Console.WriteLine($"  app.iniciar: versão {(string?)d["versaoApp"]}, contrato 1, {cap.Count} capacidades, tema {(string?)d["tema"]}.");

        // tipo fora da lista, versão maior e campo inválido: erro com frase
        await Postar(casca, "{v:1,id:'t2',tipo:'conta.estado',dados:{}}");
        var r2 = await Mensagem(casca, 1, form);
        Check((string?)r2["re"] == "t2" && (bool?)r2["ok"] == false && (string?)r2["erro"]!["codigo"] == "comando_desconhecido" && ((string?)r2["erro"]!["frase"])?.Length > 20, "tipo desconhecido: " + r2.ToJsonString());
        await Postar(casca, "{v:2,id:'t3',tipo:'app.iniciar',dados:{}}");
        var r3 = await Mensagem(casca, 2, form);
        Check((string?)r3["re"] == "t3" && (string?)r3["erro"]!["codigo"] == "versao_nao_suportada", "versão maior: " + r3.ToJsonString());
        await Postar(casca, "{v:1,id:'t4',tipo:'app.iniciar',dados:{interface:'web',versaoUi:'teste'}}");
        var r4 = await Mensagem(casca, 3, form);
        Check((string?)r4["re"] == "t4" && (string?)r4["erro"]!["codigo"] == "requisicao_invalida", "interface web no app: " + r4.ToJsonString());
        Console.WriteLine("  comando_desconhecido, versao_nao_suportada e requisicao_invalida chegam à página com frase.");

        // sem objeto e sem id: descartado, sem resposta (o próximo comando valido responde logo depois, no índice seguinte)
        await Postar(casca, "42");
        await Postar(casca, "{v:1,tipo:'app.iniciar'}");
        await Postar(casca, "{v:1,id:'t5',tipo:'app.iniciar',dados:{interface:'app',versaoUi:'teste'}}");
        var r5 = await Mensagem(casca, 4, form);
        Check((string?)r5["re"] == "t5" && (bool?)r5["ok"] == true, "depois de dois descartes o seguinte responde, e nada respondeu aos descartados: " + r5.ToJsonString());
        Check(casca.Ponte.Contagem(Ponte.Motivo.FormaInvalida) == 2, $"os dois descartes estão contados: {Descreve(casca)}");
        Check(casca.Ponte.Contagem(Ponte.Motivo.OrigemErrada) == 0, $"o about:blank da página entregue por NavigateToString não pode ser origem errada: {Descreve(casca)}");
        Console.WriteLine("  mensagens sem objeto e sem id descartadas e contadas; a origem da página entregue vale.");

        // o tema muda no app e a página recebe o evento app.tema
        bool antes = Theme.IsLight;
        try
        {
            Theme.Use(!antes);
            var e = await Mensagem(casca, 5, form);
            Check((string?)e["tipo"] == "app.tema" && e["re"] == null && (string?)e["dados"]!["nome"] == (!antes ? "claro" : "escuro"), "evento app.tema: " + e.ToJsonString());
        }
        finally { Theme.Use(antes); }
        Console.WriteLine("  trocar o tema no app mandou o evento app.tema à página.");
    }

    static string Descreve(CascaWeb casca) => string.Join(", ", casca.Ponte.Contadores.Select(p => $"{p.Key}={p.Value}"));

    static async Task Postar(CascaWeb casca, string objetoJs)
    {
        string r = await casca.ExecutarAsync($"chrome.webview.postMessage({objetoJs});'ok'");
        Check(r == "\"ok\"", $"a página não conseguiu postar {objetoJs}: {r}");
    }

    /// <summary>A mensagem de índice <paramref name="i"/> que a página recebeu do app (espera até 10 s).</summary>
    static async Task<JsonObject> Mensagem(CascaWeb casca, int i, Control janela)
    {
        await Ate(async () => await casca.ExecutarAsync($"window.mensagens.length > {i} ? 'sim' : 'nao'") == "\"sim\"", 10_000,
            $"a página não recebeu a mensagem {i} (contadores: {Descreve(casca)}; recebidas: {await casca.ExecutarAsync("JSON.stringify(window.mensagens)")})");
        string texto = JsonSerializer.Deserialize<string>(await casca.ExecutarAsync($"JSON.stringify(window.mensagens[{i}])"))!;
        return (JsonObject)JsonNode.Parse(texto)!;
    }

    static async Task Ate(Func<Task<bool>> condicao, int ms, string motivo)
    {
        var fim = Environment.TickCount64 + ms;
        while (!await condicao()) { if (Environment.TickCount64 > fim) throw new InvalidOperationException(motivo); await Task.Delay(100); }
    }

    static async Task Ate(Func<bool> condicao, int ms, string motivo)
    {
        var fim = Environment.TickCount64 + ms;
        while (!condicao()) { if (Environment.TickCount64 > fim) throw new InvalidOperationException(motivo); await Task.Delay(50); }
    }

    static void Pump(int ms)
    {
        var fim = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < fim) { Application.DoEvents(); Thread.Sleep(5); }
    }

    static T Campo<T>(object o, string nome) => (T)o.GetType().GetField(nome, Hidden)!.GetValue(o)!;
    static void Check(bool ok, string motivo) { if (!ok) throw new InvalidOperationException(motivo); }
}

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
        NovidadesNaPaginaReal();
        GC.Collect(); GC.WaitForPendingFinalizers();
        Pump(200);
        Check(Erros.Count == 0, string.Join(" | ", Erros));
        Console.WriteLine("ponte-check OK: app.iniciar, comando desconhecido, versão maior, descarte sem resposta, o evento app.tema e as Novidades na página real passam pela página de verdade.");
    }

    // ---------------------------------------------------------------- F5: a tela Novidades, a página real do pacote web na casca

    static void NovidadesNaPaginaReal()
    {
        Environment.SetEnvironmentVariable("STREEMU_UI", "web");
        Environment.SetEnvironmentVariable("STREEMU_TEST_CASCA_PAGINA", null); // sem a página de teste: a casca entrega o index.html embutido (RecursosWeb.PaginaDaCasca)
        CascaWeb.ReiniciarParaTeste();
        CascaWeb.LerRecurso = RecursosWeb.Ler;
        using var form = new MainForm(true) { StartPosition = FormStartPosition.Manual, Location = new Point(-8000, 0), Size = new Size(1100, 700), ShowInTaskbar = false, WindowState = FormWindowState.Normal };
        Exception? falha = null;
        form.Shown += async (_, _) =>
        {
            try { await PassosNovidades(form); }
            catch (Exception e) { falha = e; }
            finally { form.Close(); }
        };
        Application.Run(form);
        if (falha != null) throw falha;
    }

    static async Task PassosNovidades(MainForm form)
    {
        var estado = Campo<AppState>(form, "_state");
        var todas = Novidades.Embutidas().SelectMany(v => v.Itens).Select(i => i.Chave).Distinct().ToList();
        Check(todas.Count >= 4, "o NOVIDADES.md embutido deveria ter itens para o teste");
        // metade vista, metade nova: as bolinhas de "novo" têm de aparecer
        var vistasAntes = todas.Where((_, n) => n % 2 == 0).ToList();
        estado.NovidadesVistas = [.. vistasAntes];
        var host = Campo<Control>(form, "_cascaHost");
        var hostWinForms = Campo<Control>(form, "_novidadesHost");

        form.GetType().GetMethod("MostrarNovidades", Hidden)!.Invoke(form, null); // o clique no item "Novidades" da barra
        await Ate(() => Campo<CascaWeb?>(form, "_cascaWeb") is { EmPe: true }, 30_000, "a casca não subiu para as Novidades em 30 s");
        var casca = Campo<CascaWeb>(form, "_cascaWeb");
        Check(host.Visible && !hostWinForms.Visible, "com a chave, a tela Novidades é a da casca e a do WinForms fica escondida");
        await Ate(async () => await casca.ExecutarAsync("document.querySelector('h1.pagina-titulo')?.textContent === 'Novidades' ? 'sim' : 'nao'") == "\"sim\"", 20_000,
            $"a página real das Novidades não desenhou (contadores: {Descreve(casca)})");
        Check(await casca.ExecutarAsync("document.documentElement.dataset.casca ?? ''") == "\"app\"", "o raiz da página tem de vir marcado data-casca=app (sem query string na NavigateToString)");
        Check(await casca.ExecutarAsync("document.documentElement.dataset.tema ?? ''") == (Theme.IsLight ? "\"claro\"" : "\"escuro\""), "o tema da página é o do app");
        Check(await casca.ExecutarAsync($"document.body.innerText.includes('{Streemu.Program.Version}') ? 'sim' : 'nao'") == "\"sim\"", "a versão instalada aparece na página");
        string pontos = await casca.ExecutarAsync("String(document.querySelectorAll('.ponto-novo').length)");
        Check(pontos != "\"0\"" && pontos != "0", $"com metade das novidades por ver deveria haver bolinhas de novo, veio {pontos}");
        Check(casca.Ponte.Contadores.Count == 0, $"a página real não pode ter sido recusada pela ponte: {Descreve(casca)}");
        Console.WriteLine($"  Novidades na página real: desenhou, data-casca=app, tema e versão certos, {pontos} bolinhas de novo, nenhuma recusa da ponte.");

        // foto da página dentro do app (só com STREEMU_TEST_FOTOS=<pasta>; fora do git): o que a casca desenha de verdade, para comparar com a da tela WinForms
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_FOTOS") is { Length: > 0 } pastaDeFotos)
        {
            Directory.CreateDirectory(pastaDeFotos);
            using var arquivo = File.Create(Path.Combine(pastaDeFotos, $"novidades-casca-app-{(Theme.IsLight ? "claro" : "escuro")}.png"));
            await casca.Navegador!.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, arquivo);
        }

        // a página NÃO marca ao abrir: depois de desenhar e de um tempo, as vistas continuam as de antes
        Pump(500);
        Check(estado.NovidadesVistas!.SequenceEqual(vistasAntes), "abrir a tela não pode marcar nada como visto (quem marca é o app, ao sair)");

        // novidades.vistas direto, como o navegador faria: uma chave existente entra; chave que não existe é recusada e nada muda
        string nova = todas.First(k => !vistasAntes.Contains(k));
        await Postar(casca, $"{{v:1,id:'v1',tipo:'novidades.vistas',dados:{{chaves:['{nova}']}}}}");
        await Ate(() => estado.NovidadesVistas!.Contains(nova), 5_000, "novidades.vistas com chave existente não marcou");
        int antes = estado.NovidadesVistas!.Count;
        await Postar(casca, "{v:1,id:'v2',tipo:'novidades.vistas',dados:{chaves:['naoexiste']}}");
        await Ate(() => casca.Ponte.Contagem(Ponte.Motivo.RequisicaoInvalida) == 1, 5_000, $"a chave que não existe deveria ser recusada: {Descreve(casca)}");
        Check(estado.NovidadesVistas!.Count == antes, "a recusa não pode marcar nada");

        // sair da tela: o app marca tudo (a mesma regra do WinForms) e o selo da barra some
        form.GetType().GetMethod("ShowView", Hidden)!.Invoke(form, [false]);
        Check(todas.All(k => estado.NovidadesVistas!.Contains(k)), "ao sair da tela o app marca tudo como visto");
        Check(!host.Visible, "fora da tela Novidades o host da casca fica escondido");        Check(!Campo<bool>(Campo<object>(form, "_side"), "_novidadesNovas"), "o selo NOVO da barra some junto");

        // voltar: o app avisa a página (evento novidades.aberta), ela pergunta de novo e se redesenha sem as bolinhas
        form.GetType().GetMethod("MostrarNovidades", Hidden)!.Invoke(form, null);
        await Ate(async () => await casca.ExecutarAsync("String(document.querySelectorAll('.ponto-novo').length)") is "\"0\"" or "0", 10_000,
            "ao voltar às Novidades a página deveria se redesenhar sem bolinhas");
        Console.WriteLine("  novidades.vistas aceita chave existente e recusa a que não existe; sair da tela marca tudo e apaga o selo; ao voltar a página se redesenha.");

        // a chave desliga com a tela Novidades aberta (a conta saiu ou o servidor tirou o acesso): volta a tela WinForms, sem a casca, e a ordem do encaixe segue certa
        bool OrdemErrada() => (bool)form.GetType().GetMethod("OrdemDoEncaixeErrada", Hidden)!.Invoke(form, null)!;
        Environment.SetEnvironmentVariable("STREEMU_UI", "web");
        Streemu.Ui.Web.ChaveInterfaceWeb.DefinirDaConta(true); // só para a chave "lembrar" que estava ligada: o aviso só sai quando o valor muda
        Environment.SetEnvironmentVariable("STREEMU_UI", "winforms");
        try
        {
            Streemu.Ui.Web.ChaveInterfaceWeb.DefinirDaConta(true); // ligada -> desligada: dispara o aviso que a MainForm escuta
            await Ate(() => Campo<CascaWeb?>(form, "_cascaWeb") == null && !host.Visible && hostWinForms.Visible, 10_000,
                $"com a chave desligada a tela Novidades deveria voltar ao WinForms (casca {(Campo<CascaWeb?>(form, "_cascaWeb") == null ? "descartada" : "viva")}, host da casca {host.Visible}, WinForms {hostWinForms.Visible})");
            Check(!OrdemErrada(), "ao desligar a chave com a tela aberta, o encaixe tem de seguir na ordem certa (a troca passa pelo ApplyView)");
        }
        finally { Environment.SetEnvironmentVariable("STREEMU_UI", "web"); Streemu.Ui.Web.ChaveInterfaceWeb.DefinirDaConta(false); } // religa: a casca volta
        // 60 s, não 30: religar recria a WebView2 do zero, e na C4 com 4 faixas em paralelo isso passou de 30 s uma vez em 2026-12-08 (isolado o caso inteiro leva ~25 s). A mensagem diz em que pé a casca ficou.
        await Ate(() => Campo<CascaWeb?>(form, "_cascaWeb") is { EmPe: true } && host.Visible && !hostWinForms.Visible, 60_000,
            $"ao religar a chave a casca deveria voltar às Novidades (casca {(Campo<CascaWeb?>(form, "_cascaWeb") is { } c ? (c.EmPe ? "de pé" : "subindo") : "ausente")}, host da casca {host.Visible}, WinForms {hostWinForms.Visible})");
        Console.WriteLine("  a chave desligando com a tela Novidades aberta devolve a tela WinForms; religar traz a casca de volta.");

        // a casca cai com a tela Novidades aberta: fallback para o WinForms, sem mexer no resto do app
        var viva = Campo<CascaWeb>(form, "_cascaWeb");
        viva.AoCair(Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.BrowserProcessExited);
        await Ate(() => Campo<CascaWeb?>(form, "_cascaWeb") == null && !host.Visible && hostWinForms.Visible, 15_000,
            "com a casca caindo na tela Novidades, a tela deveria voltar ao WinForms");
        Check(!OrdemErrada(), "depois do fallback o encaixe segue na ordem certa");
        Console.WriteLine("  a casca caindo com a tela Novidades aberta devolve a tela WinForms.");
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

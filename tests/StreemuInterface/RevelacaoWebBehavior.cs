using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Streemu;
using Streemu.Ui.Insignias;
using Streemu.Ui.Web;
using Streemu.Util;

/// <summary>
/// --revelacao-web-check (spec 054, fatia 3): a revelação de insígnia nova na casca REAL (WebView2 de verdade, a página do pacote web entregue por NavigateToString, o servidor de recursos e as travas do app),
/// sem conta, sem rede e sem estado do usuário (STREEMU_NOSTATE=1; janela fora da tela). A fonte do Perfil é falsa: o fichário próprio com 2 insígnias e 2 novas, com o item de revelação de verdade
/// (manifesto do pacote). Falha se o iframe da revelação não chegar a <c>data-estado="pronto"</c> (a página do motor terminou de carregar e avisou <c>iniciada</c> por postMessage) em 9 s: sem isso a casca
/// desiste (<c>aoFalhar</c>, 6 s) e os bolsos ficam com o verso. O navegador de mentira do node (web/conferir-revelacao-origem.mjs) não prova isso: lá a casca tem origem normal e o iframe fica no mesmo processo;
/// no app a casca é <c>about:blank</c> e o iframe, de outro endereço, roda em OUTRO processo, e os subarquivos dele só chegam ao app com o filtro de pedidos de toda origem (<c>TravasDaWeb</c>).
/// Com STREEMU_TEST_REVELACAO_LOG=1 imprime, se falhar, os pedidos e o status, o console e os erros do navegador (diagnóstico). Sai com 2 (PULEI) sem o runtime.
/// </summary>
static class RevelacaoWebBehavior
{
    static readonly List<string> Erros = [];
    static readonly List<string> Diario = [];

    public static void Run()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Erros.Add($"exceção na thread da tela: {e.Exception.GetType().Name}: {e.Exception.Message}");
        TaskScheduler.UnobservedTaskException += (_, e) => Erros.Add($"exceção sem dono: {e.Exception.GetBaseException().Message}");
        if (!AmbienteWeb.Disponivel()) { Console.WriteLine("PULEI: o runtime da WebView2 não existe neste PC."); Environment.Exit(2); }
        Environment.SetEnvironmentVariable("STREEMU_NOSTATE", "1"); // pasta de dados do navegador temporária: nada do usuário
        CascaWeb.ReiniciarParaTeste();
        CascaWeb.LerRecurso = CascaWeb.LerRecursoPadrao; // o pacote da interface e o motor/camadas da memória, como no app
        using var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-8000, 0), Size = new Size(1100, 700), ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None };
        var host = new Panel { Dock = DockStyle.Fill };
        form.Controls.Add(host);
        Exception? falha = null;
        form.Shown += async (_, _) =>
        {
            try { await Passos(host); }
            catch (Exception e) { falha = e; }
            finally { form.Close(); }
        };
        Application.Run(form);
        if (falha != null)
        {
            if (Environment.GetEnvironmentVariable("STREEMU_TEST_REVELACAO_LOG") == "1") foreach (var l in Diario) Console.WriteLine("  " + l);
            throw falha;
        }
        Check(Erros.Count == 0, string.Join(" | ", Erros));
        Console.WriteLine("revelacao-web-check OK: na casca real o iframe da revelação carregou a página do motor, ela avisou 'iniciada' e a revelação ficou pronta.");
    }

    static async Task Passos(Panel host)
    {
        // as duas novas: insígnias interativas de verdade (manifesto do pacote embutido); as duas que a conta já tem: só nome e raridade
        var ids = CatalogoDeInsignias.InsigniasConhecidas.Where(i => CatalogoDeInsignias.Insignia(i) != null).Take(2).ToList();
        Check(ids.Count == 2, $"o catálogo embutido deveria ter 2 insígnias interativas ({ids.Count})");
        var jaTem = new[] { new InsigniaParaAPagina("teste-a", "Teste A", "comum", null, 0, null, Propria: true, Copias: 1), new InsigniaParaAPagina("teste-b", "Teste B", "incomum", null, 0, null, Propria: true, Copias: 1) }.ToList();
        NovaParaAPagina Nova(string id)
        {
            var d = CatalogoDeInsignias.Insignia(id)!;
            var item = new ItemDaRevelacao(id, CatalogoDeInsignias.Nome(id), CatalogoDeInsignias.Frase(id), RevelacaoDeInsignias.NomeDaRaridade(d.Raridade), $"/insignia/{id}/", JsonNode.Parse(d.ManifestoJson));
            return new NovaParaAPagina(id, "sorteio", new InsigniaParaAPagina(id, CatalogoDeInsignias.Nome(id), item.Raridade, null, 0, null, Propria: true, Copias: 1), item);
        }
        var novas = ids.Select(Nova).ToList();
        var eu = new PessoaParaAPagina("c-aaaaaaaaaaaa", "teste", null, null, null, null, null, true, Eu: true);
        var fonte = new FonteDePerfil(
            () => new PerfilProprioParaAPagina(true, false, null, false, eu, 0, jaTem, Novas: novas),
            _ => new ResultadoDaEscolha(null, "sem escolha no teste"),
            () => [eu],
            _ => new FicharioParaAPagina("c-aaaaaaaaaaaa", false, null, jaTem, null, null, Eu: true, Novas: novas),
            MarcarVistas: _ => new ResultadoDasVistas([], null),
            ModoLeve: () => true, Som: () => false);
        using var casca = new CascaWeb(host, () => RecursosWeb.PaginaDaCasca("escuro"), () => 1.0, Color.Black, perfil: fonte, telaAtual: () => "fichario", telaIdAtual: () => null);
        casca.PaginaPronta += () => LigarDiagnostico(casca);
        Check(await casca.IniciarAsync(), "a casca não subiu");

        // abre o fichário (a capa); com novas o overlay da revelação abre sozinho
        await Ate(async () => await casca.ExecutarAsync("document.querySelector('.fich-objeto, .fich-livro') ? 'sim' : 'nao'") == "\"sim\"", 20_000, "o fichário não desenhou");
        if (await casca.ExecutarAsync("document.querySelector('.fich-objeto') ? 'sim' : 'nao'") == "\"sim\"") await casca.ExecutarAsync("document.querySelector('[data-foco=\"abrir-fichario\"]')?.click()");
        await Ate(async () => await casca.ExecutarAsync("document.querySelector('.fich-rev-overlay') ? 'sim' : 'nao'") == "\"sim\"", 15_000, "o overlay da revelação não abriu");
        try { await Ate(async () => await casca.ExecutarAsync("document.querySelector('.fich-rev-overlay')?.dataset.estado ?? ''") == "\"pronto\"", 9_000, "x"); }
        catch (InvalidOperationException)
        {
            string estado = await casca.ExecutarAsync("document.querySelector('.fich-rev-overlay')?.dataset.estado ?? 'sumiu'");
            throw new InvalidOperationException($"o iframe da revelação não chegou a 'pronto' em 9 s (estado {estado}; a página do motor não terminou de carregar/avisar 'iniciada', ou a casca a ignorou). Rode com STREEMU_TEST_REVELACAO_LOG=1 para ver os pedidos.");
        }
        Console.WriteLine("  overlay pronto.");
    }

    /// <summary>Só diagnóstico (STREEMU_TEST_REVELACAO_LOG=1): pedidos e status, console e erros, inclusive do iframe (que roda noutro processo: anexa pela sessão do alvo).</summary>
    static void LigarDiagnostico(CascaWeb casca)
    {
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_REVELACAO_LOG") != "1" || casca.Navegador?.CoreWebView2 is not { } web) return;
        web.WebResourceRequested += (_, e) => Diario.Add($"pedido {e.ResourceContext} {e.Request.Uri}");
        web.WebResourceResponseReceived += (_, e) => Diario.Add($"{e.Response.StatusCode} {e.Request.Uri}");
        void Ouvir(string evento) => web.GetDevToolsProtocolEventReceiver(evento).DevToolsProtocolEventReceived += (_, e) => Diario.Add($"{evento} [{e.SessionId}] {(e.ParameterObjectAsJson.Length > 400 ? e.ParameterObjectAsJson[..400] : e.ParameterObjectAsJson)}");
        foreach (var n in new[] { "Runtime.consoleAPICalled", "Runtime.exceptionThrown", "Log.entryAdded" }) Ouvir(n);
        web.GetDevToolsProtocolEventReceiver("Target.attachedToTarget").DevToolsProtocolEventReceived += (_, e) =>
        {
            if ((string?)JsonNode.Parse(e.ParameterObjectAsJson)!["sessionId"] is not { } sessao) return;
            Diario.Add("anexou " + sessao);
            foreach (var m in new[] { "Runtime.enable", "Log.enable", "Runtime.runIfWaitingForDebugger" }) _ = web.CallDevToolsProtocolMethodForSessionAsync(sessao, m, "{}");
        };
        _ = web.CallDevToolsProtocolMethodAsync("Target.setAutoAttach", "{\"autoAttach\":true,\"waitForDebuggerOnStart\":false,\"flatten\":true}");
        _ = web.CallDevToolsProtocolMethodAsync("Runtime.enable", "{}");
        _ = web.CallDevToolsProtocolMethodAsync("Log.enable", "{}");
    }

    static async Task Ate(Func<Task<bool>> condicao, int ms, string motivo)
    {
        var fim = Environment.TickCount64 + ms;
        while (!await condicao()) { if (Environment.TickCount64 > fim) throw new InvalidOperationException(motivo); await Task.Delay(100); }
    }

    static void Check(bool ok, string motivo) { if (!ok) throw new InvalidOperationException(motivo); }
}

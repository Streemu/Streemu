using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Streemu;
using Streemu.Telemetria;
using Streemu.Ui.Web;
using Streemu.Util;

/// <summary>
/// --casca-web-check (spec 048, F2): a casca WebView2 numa MainForm de verdade, fora da tela (x=-8000), com uma página de teste (STREEMU_TEST_CASCA_PAGINA=1; dois campos e um botão) e sem
/// roubar o foco nem o teclado de ninguém: as teclas vão para a página pelo protocolo do navegador (Input.dispatchKeyEvent), nunca por SendInput.
/// Confere: (A) com a chave desligada NADA é criado (nem o host, nem o ambiente da WebView2); (B) com STREEMU_UI=web a página abre, o ZoomFactor segue a escala efetiva do app,
/// a tecla chega à página, o Tab sai da página e o foco da janela vai para outro controle nativo, janela minimizada suspende o navegador e a restauração o retoma; (C) o processo do navegador
/// morto de verdade vira fallback sem janela de erro, com o motivo e a telemetria certos, e o app continua de pé; (D) a fundação das telas na página de verdade, com um módulo de demonstração
/// que só existe aqui: entrar, sair, trocar de tela, ação, pergunta, minimizar e queda do renderizador; e tudo o que está em TelasMigradasDaCasca() monta e registra.
/// O que NÃO dá para provar sem teclado real: que o Windows entrega Ctrl +/-/0 e Esc ao navegador e dele ao KeyDown do controle (o Input.dispatchKeyEvent não passa pelo AcceleratorKeyPressed; aqui o
/// KeyDown é disparado direto, o que prova a ligação). Isso fica para o roteiro à mão no tests/StreemuInterface/README.md.
/// </summary>
static class CascaWebBehavior
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly List<string> Erros = [];

    public static void Run()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Erros.Add($"exceção na thread da tela: {e.Exception.GetType().Name}: {e.Exception.Message}");
        TaskScheduler.UnobservedTaskException += (_, e) => Erros.Add($"exceção sem dono: {e.Exception.GetBaseException().Message}");
        if (!AmbienteWeb.Disponivel()) { Console.WriteLine("PULEI: o runtime da WebView2 não existe neste PC (o fallback sem runtime tem o caso interface-sem-webview2)."); Environment.Exit(2); }

        ChaveDesligada();
        Pump(300);
        ChaveLigada();
        Pump(300);
        ModulosDaCasca();
        GC.Collect(); GC.WaitForPendingFinalizers();
        Pump(200);
        Check(Erros.Count == 0, string.Join(" | ", Erros));
        Console.WriteLine("casca-web-check OK: sem a chave nada nasce; com a chave a página abre, a escala, o Tab, a suspensão, os módulos com perguntas e as quedas funcionam, sem janela de erro.");
    }

    // ---------------------------------------------------------------- A: chave desligada

    static void ChaveDesligada()
    {
        Environment.SetEnvironmentVariable("STREEMU_UI", null); // o padrão: nem a variável nem a chave da conta
        Environment.SetEnvironmentVariable("STREEMU_TEST_CASCA_PAGINA", "1"); // mesmo com a página de teste pedida, sem a chave nada abre
        using var form = NovaJanela();
        Exception? falha = null;
        form.Shown += (_, _) =>
        {
            try
            {
                Pump(600);
                Check(Campo<object?>(form, "_cascaWeb") == null, "sem a chave não pode existir casca");
                Check(!Campo<Control>(form, "_cascaHost").Visible && Campo<Control>(form, "_cascaHost").Parent == null, "sem a chave o host nem entra na janela");
                Check(typeof(AmbienteWeb).GetField("_tarefa", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null) == null, "sem a chave nem o ambiente da WebView2 é pedido");
                Environment.SetEnvironmentVariable("STREEMU_UI", "winforms");
                Check(!Streemu.Ui.Web.ChaveInterfaceWeb.Ligada, "STREEMU_UI=winforms força desligado");
            }
            catch (Exception e) { falha = e; }
            finally { form.Close(); }
        };
        Application.Run(form);
        if (falha != null) throw falha;
        Environment.SetEnvironmentVariable("STREEMU_UI", null);
    }

    // ---------------------------------------------------------------- B e C: chave ligada

    static void ChaveLigada()
    {
        Environment.SetEnvironmentVariable("STREEMU_UI", "web");
        Environment.SetEnvironmentVariable("STREEMU_TEST_CASCA_PAGINA", "1");
        CascaWeb.ReiniciarParaTeste();
        using var form = NovaJanela();
        var eventos = new List<string>();
        Exception? falha = null;
        form.Shown += async (_, _) =>
        {
            try { await Passos(form, eventos); }
            catch (Exception e) { falha = e; }
            finally { form.Close(); }
        };
        Application.Run(form);
        if (falha != null) throw falha;
    }

    static async Task Passos(MainForm form, List<string> eventos)
    {
        CascaWeb.Telemetria = (t, d) => { lock (eventos) eventos.Add(t + " " + d.ToJsonString()); }; // no lugar da sessão do app
        var host = Campo<Control>(form, "_cascaHost");
        await Ate(() => Campo<CascaWeb?>(form, "_cascaWeb") is { EmPe: true }, 30_000, "a casca não subiu em 30 s");
        var casca = Campo<CascaWeb>(form, "_cascaWeb");
        Check(host.Visible && host.Parent == form, "com a chave e uma tela migrada (a de teste) o host aparece na janela");
        Check(casca.AoPassoDeEscala != null && casca.AoEscalaPadrao != null && casca.AoEsc != null, "a MainForm deveria ter ligado Ctrl +/-/0 e Esc à casca");

        // a página de teste carregou
        await Ate(async () => await casca.ExecutarAsync("document.getElementById('c') ? 'sim' : 'nao'") == "\"sim\"", 20_000, "a página de teste não carregou");

        // escala: o ZoomFactor é a escala efetiva do app (UiScale.User x a compensação do monitor), uma fonte só
        await Ate(() => Math.Abs(casca.Navegador!.ZoomFactor - Streemu.Util.UiScale.Factor(form)) < .001, 5_000, $"ZoomFactor {casca.Navegador!.ZoomFactor} deveria ser {Streemu.Util.UiScale.Factor(form)}");
        form.GetType().GetMethod("ApplyUserScale", Hidden)!.Invoke(form, [1.25, false]);
        Check(Math.Abs(casca.Navegador!.ZoomFactor - Streemu.Util.UiScale.Factor(form)) < .001 && Streemu.Util.UiScale.User == 1.25, $"depois de Ctrl+ o ZoomFactor deveria ser {Streemu.Util.UiScale.Factor(form)}, é {casca.Navegador!.ZoomFactor}");
        form.GetType().GetMethod("ApplyUserScale", Hidden)!.Invoke(form, [1.0, false]);
        Check(Math.Abs(casca.Navegador!.ZoomFactor - Streemu.Util.UiScale.Factor(form)) < .001, "a escala voltou ao normal e o ZoomFactor foi junto");

        // as teclas do app: a casca as trata; sem a janela ativa (o teste não rouba o foco) o gancho da MainForm respeita o mesmo guard do ScaleKeyFilter e não muda a escala
        double antes = Streemu.Util.UiScale.User;
        bool ativa = Form.ActiveForm == form;
        Check(casca.TratarTecla(0xBB, true, false), "Ctrl + é do app");
        Check(ativa || Streemu.Util.UiScale.User == antes, "com a janela inativa Ctrl + não pode mudar a escala");
        if (ativa) form.GetType().GetMethod("ApplyUserScale", Hidden)!.Invoke(form, [1.0, false]);
        Check(!casca.TratarTecla(0x1B, false, false), "Esc sem tela cheia do palco não é do app: segue para a página");
        Check(!casca.TratarTecla(0x09, false, false), "Tab é da página");

        // a tecla chega à página, sem foco do Windows (protocolo do navegador)
        await casca.ExecutarAsync("document.getElementById('a').focus()");
        await casca.TeclaParaAPaginaAsync("rawKeyDown", "a", 0x41);
        await casca.TeclaParaAPaginaAsync("keyUp", "a", 0x41);
        await Ate(async () => (await casca.ExecutarAsync("window.teclas.join(',')")).Contains("a"), 5_000, "a tecla não chegou à página");

        // Esc e Ctrl +/-/0 chegam ao app pelo KeyDown do controle (o controle WinForms repassa o AcceleratorKeyPressed do navegador como KeyDown e copia o Handled de volta). O Input.dispatchKeyEvent
        // não passa pelo AcceleratorKeyPressed (testado: o Esc dele nunca chega ao KeyDown), então aqui se dispara o KeyDown do controle direto: prova a ligação (a assinatura, o mapeamento e o Handled);
        // a entrega pelo Windows com teclado de verdade é o roteiro manual do README.
        var chamadas = new List<string>();
        casca.AoEsc = () => { chamadas.Add("esc"); return true; };
        casca.AoPassoDeEscala = p => chamadas.Add("passo" + p);
        casca.AoEscalaPadrao = () => chamadas.Add("padrao");
        bool Dispara(Keys tecla)
        {
            var e = new KeyEventArgs(tecla);
            typeof(Control).GetMethod("OnKeyDown", Hidden)!.Invoke(casca.Navegador!, [e]);
            return e.Handled;
        }
        Check(Dispara(Keys.Escape) && Dispara(Keys.Control | Keys.Oemplus) && Dispara(Keys.Control | Keys.OemMinus) && Dispara(Keys.Control | Keys.D0), "o KeyDown do controle deveria marcar Esc e Ctrl +/-/0 como tratados");
        Check(chamadas.SequenceEqual(["esc", "passo1", "passo-1", "padrao"]), "chamadas do KeyDown: " + string.Join(",", chamadas));
        Check(!Dispara(Keys.A) && !Dispara(Keys.Tab) && !Dispara(Keys.Oemplus), "letra, Tab e + sem Ctrl são da página");
        Console.WriteLine("  Esc e Ctrl +/-/0 ligados ao KeyDown do controle.");

        // Tab: dentro da página anda entre os campos; do último, o foco sai da página para o controle nativo seguinte (o controle WinForms trata o MoveFocusRequested)
        var web = casca.Navegador!;
        form.ActiveControl = web;
        Check(form.ActiveControl == web, "o foco da janela deveria estar na página antes do Tab");
        await casca.ExecutarAsync("document.getElementById('a').focus()");
        await casca.TeclaParaAPaginaAsync("rawKeyDown", "Tab", 0x09); await casca.TeclaParaAPaginaAsync("keyUp", "Tab", 0x09);
        await Ate(async () => await casca.ExecutarAsync("document.activeElement && document.activeElement.id") == "\"b\"", 5_000, "o Tab deveria passar do campo a para o b dentro da página");
        Check(form.ActiveControl == web, "andar dentro da página não pode tirar o foco dela");
        await casca.ExecutarAsync("document.getElementById('c').focus()");
        await casca.TeclaParaAPaginaAsync("rawKeyDown", "Tab", 0x09); await casca.TeclaParaAPaginaAsync("keyUp", "Tab", 0x09);
        await Ate(() => form.ActiveControl != web && form.ActiveControl != null, 5_000, "o Tab no último controle da página deveria passar o foco da janela para outro controle nativo");
        Console.WriteLine($"  Tab saiu da página: o foco foi para {form.ActiveControl!.GetType().Name}.");

        // janela minimizada: depois de ~5 s o navegador é suspenso; restaurada, volta
        form.WindowState = FormWindowState.Minimized;
        await Ate(() => casca.Suspensa, 15_000, "minimizada, a casca deveria ser suspensa depois de uns 5 s");
        form.WindowState = FormWindowState.Normal;
        await Ate(() => !casca.Suspensa, 10_000, "restaurada, a casca deveria ser retomada");
        await Ate(async () => await casca.ExecutarAsync("1+1") == "2", 10_000, "depois de retomar a página deveria responder");
        Console.WriteLine("  suspendeu minimizada e retomou ao restaurar.");

        // telemetria da interface nova: com navegador de verdade os processos são medidos e a interface é a web
        var antesDaQueda = WebCusto.Bloco();
        Check((string?)antesDaQueda["interface"] == "web" && (int?)antesDaQueda["processos"] > 0, "bloco web com a casca de pé: " + antesDaQueda.ToJsonString());
        var errosWeb = new List<string>();
        var emitirAntes = UiSinais.Emitir;
        ErroWeb.ReiniciarParaTeste();
        UiSinais.Emitir = (t, d) => { if (t == ErroWeb.Tipo) lock (errosWeb) errosWeb.Add(d.ToJsonString()); };

        // C: o processo do navegador morre de verdade: fallback sem janela de erro
        int aberturas = Application.OpenForms.Count;
        int pid = (int)casca.Navegador!.CoreWebView2.BrowserProcessId;
        using (var navegador = Process.GetProcessById(pid)) navegador.Kill(entireProcessTree: true);
        await Ate(() => Campo<object?>(form, "_cascaWeb") == null, 20_000, "com o navegador morto a casca deveria cair para o WinForms");
        Check(!host.Visible && casca.Navegador == null, "o host some e o navegador é descartado");
        Check(CascaWeb.Sessao.Fallback == MotivoDoFallbackWeb.ProcessoCaiu && CascaWeb.Sessao.Quedas == 1 && !CascaWeb.Sessao.Pegajoso, "uma queda de navegador: processo_caiu, não pegajoso");
        lock (errosWeb) Check(errosWeb.Count(e => e.Contains("\"processo\":\"navegador\"")) == 1, "a queda do navegador deveria virar um erro_web: " + string.Join(" | ", errosWeb));
        var depoisDaQueda = WebCusto.Bloco();
        Check((string?)depoisDaQueda["interface"] == "winforms" && (int?)depoisDaQueda["quedas_processo"] >= 1, "bloco web depois da queda: " + depoisDaQueda.ToJsonString());
        UiSinais.Emitir = emitirAntes;
        lock (eventos) Check(eventos.SequenceEqual(["interface_web_fallback {\"motivo\":\"processo_caiu\",\"quedas\":1,\"superficie\":\"casca\"}"]), "telemetria: " + string.Join(" | ", eventos));
        Check(Application.OpenForms.Count == aberturas && !form.IsDisposed, "o fallback não abre janela de erro e o app continua de pé");
        Pump(500);
        Check(Campo<object?>(form, "_cascaWeb") == null, "a casca não tenta subir de novo sozinha");
        Console.WriteLine("  navegador morto: fallback processo_caiu, sem janela.");
    }

    // ---------------------------------------------------------------- D: a fundação das telas (módulos, perguntas, troca), com a página de verdade

    static void ModulosDaCasca()
    {
        Environment.SetEnvironmentVariable("STREEMU_UI", "web");
        Environment.SetEnvironmentVariable("STREEMU_TEST_CASCA_PAGINA", null);
        CascaWeb.ReiniciarParaTeste();
        CascaWeb.LerRecurso = CascaWeb.LerRecursoPadrao; // o pacote web de verdade
        using var form = NovaJanela();
        Exception? falha = null;
        form.Shown += async (_, _) =>
        {
            try { await PassosDosModulos(form); }
            catch (Exception e) { falha = e; }
            finally { form.Close(); }
        };
        Application.Run(form);
        if (falha != null) throw falha;
    }

    static async Task PassosDosModulos(MainForm form)
    {
        object? Chamar(string metodo, params object?[] args) => form.GetType().GetMethod(metodo, Hidden)!.Invoke(form, args);
        void Definir(string campo, object? valor) => form.GetType().GetField(campo, Hidden)!.SetValue(form, valor);

        // tudo o que está migrado monta e registra numa ponte nova: nome, rota, ações e estado
        var conferencia = new Ponte("https://conferencia.invalid", () => true, () => "escuro", "0", _ => { }, null);
        foreach (var item in (System.Collections.IEnumerable)Chamar("TelasMigradasDaCasca")!)
        {
            string? rota = (string?)item!.GetType().GetProperty("Rota")!.GetValue(item);
            Check(rota == null || rota == RotasDaCasca.Entrada || RotasDaCasca.EhRota(rota), $"rota desconhecida: {rota}"); // a entrada é o app quem abre: o tela.ir não a aceita
            if (item.GetType().GetProperty("Modulo")!.GetValue(item) is not Func<ModuloDaPonte> fabrica) continue;
            var modulo = fabrica();
            modulo.ConferirRota(rota);
            conferencia.Registrar(modulo);
            _ = modulo.Estado().ToJsonString();
        }

        // a preparação é a rota transmitir na tela toda e em coluna (ali a casca não cobre as lives: ela se ancora à direita, conferido adiante)
        Definir("_preparationView", true);
        Definir("_prepColumn", true);
        Check((string?)Chamar("RotaDaVistaAtual") == "transmitir", "a preparação em coluna também é da casca");
        Definir("_prepColumn", false);
        Check((string?)Chamar("RotaDaVistaAtual") == "transmitir", "a preparação na tela toda é a rota transmitir");
        Definir("_preparationView", false);

        // o módulo de demonstração, preso às Configurações, antes de a casca nascer
        int somas = 0;
        string resposta = "";
        var dialogos = (DialogosDaCasca)form.GetType().GetProperty("Dialogos", Hidden)!.GetValue(form)!;
        var pergunta = new DialogoWeb("Demonstração", "Continuar a demonstração?", [new("nao", "Não"), new("sim", "Sim", TipoDeBotao.Primario)]);
        var demo = new ModuloDaPonte("demo", () => new JsonObject { ["somas"] = somas, ["resposta"] = resposta })
            .Acao("somar", _ => { somas++; return null; })
            .AcaoAsync("perguntar", async (d, _) =>
            {
                resposta = await dialogos.PerguntarAsync(d.Booleano("global") ? pergunta with { Global = true } : pergunta) ?? "cancelou";
                return new JsonObject { ["botao"] = resposta };
            });
        var lista = (System.Collections.IList)Campo<object>(form, "_modulosWeb");
        var tipoDoItem = lista.GetType().GetGenericArguments()[0];
        var telaDoDemo = Activator.CreateInstance(tipoDoItem.GetGenericArguments()[0], RotasDaCasca.Configuracoes, null, false);
        lista.Add(Activator.CreateInstance(tipoDoItem, telaDoDemo, demo));

        var host = Campo<Control>(form, "_cascaHost");
        CascaWeb casca = null!;
        async Task<string> Js(string script) => await casca.ExecutarAsync(script);
        Task Esperar(string condicao, string motivo) => Ate(async () => await Js(condicao) == "true", 20_000, motivo);
        Task Ouvir() => Js("window.__m=[];chrome.webview.addEventListener('message',function(e){window.__m.push(e.data)});true");
        int serie = 0;
        async Task<string> Mandar(string tipo, string dados = "{}")
        {
            string id = "t" + ++serie;
            await Js($"chrome.webview.postMessage({{v:1,id:'{id}',tipo:'{tipo}',dados:{dados}}});true");
            return id;
        }
        async Task<JsonNode> Resposta(string id)
        {
            await Esperar($"window.__m.some(function(m){{return m.re==='{id}'}})", $"sem resposta do pedido {id}");
            string cru = await Js($"JSON.stringify(window.__m.find(function(m){{return m.re==='{id}'}}))");
            return JsonNode.Parse(JsonSerializer.Deserialize<string>(cru)!)!;
        }
        async Task<JsonNode> Pedir(string tipo, string dados = "{}") => await Resposta(await Mandar(tipo, dados));
        const string HaCaixa = "!!document.querySelector('.dlg')", SemCaixa = "!document.querySelector('.dlg')";
        async Task<string> Perguntar(bool global)
        {
            string id = await Mandar("demo.perguntar", global ? "{global:true}" : "{global:false}");
            await Esperar(HaCaixa, "a pergunta não apareceu na página");
            return id;
        }
        const string Clicar = "document.querySelector('.dlg [data-botao=\"sim\"]').click();true";
        async Task Ir(string rota)
        {
            Chamar("IrParaRota", rota, null);
            await Ate(() => Campo<string?>(form, "_telaNaCasca") == (rota == "inicio" ? null : rota), 10_000, $"a tela {rota} não entrou");
        }

        // entrar e agir
        await Ir("configuracoes");
        await Ate(() => Campo<CascaWeb?>(form, "_cascaWeb") is { EmPe: true } && Campo<bool>(form, "_cascaPaginaPronta"), 30_000, "a casca não subiu");
        casca = Campo<CascaWeb>(form, "_cascaWeb");
        await Esperar("!!document.querySelector('.config-pagina .config, .config-pagina > *')", "as Configurações não montaram");
        await Ouvir();
        Check((bool)(await Pedir("demo.somar"))["ok"]! && somas == 1, "a ação do módulo da tela à vista vale");
        Chamar("AvisarModulo", "demo");
        await Esperar("window.__m.some(function(m){return m.tipo==='demo.mudou'})", "o demo.mudou não chegou");

        // pergunta: vai e volta pela página
        string q = await Perguntar(global: false);
        await Js(Clicar);
        Check((string)(await Resposta(q))["dados"]!["botao"]! == "sim", "a resposta da página volta para a ação");
        await Esperar(SemCaixa, "a caixa ficou na tela");

        // trocar de tela cancela a pergunta da tela e tranca as ações dela
        q = await Perguntar(global: false);
        await Ir("novidades");
        Check((string)(await Resposta(q))["dados"]!["botao"]! == "cancelou", "trocar de tela cancela");
        await Esperar(SemCaixa, "a caixa cancelada ficou na tela");
        Check((string)(await Pedir("demo.somar"))["erro"]!["codigo"]! == "fora_da_tela" && somas == 1, "fora da tela a ação é recusada");
        Check((bool)(await Pedir("demo.obter"))["ok"]!, "e o obter segue valendo");

        // a global atravessa a troca
        await Ir("configuracoes");
        q = await Perguntar(global: true);
        await Ir("novidades");
        await Task.Delay(500);
        Check(await Js(HaCaixa) == "true", "a pergunta global continua na tela");
        await Js(Clicar);
        Check((string)(await Resposta(q))["dados"]!["botao"]! == "sim", "e responde");

        // sair para uma tela WinForms e voltar
        await Ir("inicio");
        Check(!host.Visible, "o Início não é da casca");
        await Ir("configuracoes");
        Check(host.Visible && (bool)(await Pedir("demo.somar"))["ok"]!, "de volta, a ação vale de novo");

        // minimizar: suspende e retoma
        form.WindowState = FormWindowState.Minimized;
        await Ate(() => casca.Suspensa, 15_000, "minimizada, a casca deveria ser suspensa");
        form.WindowState = FormWindowState.Normal;
        await Ate(() => !casca.Suspensa, 10_000, "restaurada, a casca deveria ser retomada");
        Check((bool)(await Pedir("demo.obter"))["ok"]!, "depois de retomar o módulo responde");

        // Transmitir monta na página e, em coluna, a casca se ancora à direita sem cobrir o resto. Sem listar nem capturar janela nenhuma
        string? soTela = Environment.GetEnvironmentVariable("STREEMU_TEST_UI_ONLY");
        Environment.SetEnvironmentVariable("STREEMU_TEST_UI_ONLY", "1");
        await Ir("transmitir");
        await Esperar("!!document.querySelector('.tx .tx-comecar')", "a tela Transmitir não montou");
        Definir("_prepColumn", true);
        Chamar("PlaceCascaAsColumnOrPage");
        int coluna = (int)form.GetType().GetProperty("PrepColumnWidth", Hidden)!.GetValue(form)!;
        Check(host.Dock == DockStyle.None && host.Width == coluna && host.Right == form.ClientSize.Width, $"em coluna a casca fica à direita: {host.Bounds}, coluna {coluna}");
        Definir("_preparationView", true); // a coluna só conta na área dos vídeos com a preparação aberta
        var video = form.VideoArea;
        Definir("_preparationView", false);
        Check(video is { } area && area.Right == form.RectangleToScreen(host.Bounds).Left, $"os vídeos ficam com o resto, sem passar por baixo da coluna: {video}, casca {form.RectangleToScreen(host.Bounds)}");
        Definir("_prepColumn", false);
        Chamar("PlaceCascaAsColumnOrPage");
        Check(host.Dock == DockStyle.Fill, "sem coluna a casca volta a ocupar a área");
        await Ir("configuracoes");
        Environment.SetEnvironmentVariable("STREEMU_TEST_UI_ONLY", soTela);

        // um erro de verdade da página de verdade vira erro_web
        var errosWeb = new List<string>();
        var emitirAntes = UiSinais.Emitir;
        ErroWeb.ReiniciarParaTeste();
        UiSinais.Emitir = (t, d) => { if (t == ErroWeb.Tipo) lock (errosWeb) errosWeb.Add(d.ToJsonString()); };
        bool Chegou(params string[] partes) { lock (errosWeb) return errosWeb.Any(e => partes.All(e.Contains)); }
        await Js("setTimeout(function(){ throw new TypeError('teste') }, 0); true");
        await Ate(() => Chegou("\"origem\":\"pagina\"", "\"nome_erro\":\"TypeError\""), 10_000, "o erro da página não virou erro_web");

        // o renderizador cai com uma pergunta aberta: a página recarrega, a pergunta vira cancelamento e nada fica preso
        await Perguntar(global: false);
        resposta = "";
        _ = casca.Navegador!.CoreWebView2.CallDevToolsProtocolMethodAsync("Page.crash", "{}").ContinueWith(t => _ = t.Exception, TaskScheduler.Default); // a chamada morre junto com a página
        await Ate(() => CascaWeb.Sessao.Quedas == 1, 20_000, "o renderizador não caiu");
        await Ate(() => Chegou("\"processo\":\"renderizador\"", "\"recarregou\":true"), 10_000, "a queda do renderizador não virou erro_web");
        UiSinais.Emitir = emitirAntes;
        await Ate(() => resposta == "cancelou", 30_000, "a pergunta da página que caiu ficou presa");
        await Ate(async () => await Js("typeof window.__m === 'undefined' && !!document.querySelector('.config-pagina > *')") == "true", 30_000, "a página não voltou");
        await Ouvir();
        q = await Perguntar(global: false);
        await Js(Clicar);
        Check((string)(await Resposta(q))["dados"]!["botao"]! == "sim" && CascaWeb.Sessao.Fallback == null, "a página recarregada pergunta e responde");
        await TransmitirWebBehavior.Run(form, Js, Esperar); // por último: derruba a sessão da casca de propósito
        Console.WriteLine("  módulo de demonstração: ação, pergunta, troca, saída, minimizar e queda do renderizador.");
    }

    static MainForm NovaJanela() => new(true) { StartPosition = FormStartPosition.Manual, Location = new Point(-8000, 0), Size = new Size(1100, 700), ShowInTaskbar = false, WindowState = FormWindowState.Normal };

    static async Task Ate(Func<bool> condicao, int ms, string motivo)
    {
        var fim = Environment.TickCount64 + ms;
        while (!condicao()) { if (Environment.TickCount64 > fim) throw new InvalidOperationException(motivo); await Task.Delay(50); }
    }

    static async Task Ate(Func<Task<bool>> condicao, int ms, string motivo)
    {
        var fim = Environment.TickCount64 + ms;
        while (!await condicao()) { if (Environment.TickCount64 > fim) throw new InvalidOperationException(motivo); await Task.Delay(100); }
    }

    static void Pump(int ms)
    {
        var fim = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < fim) { Application.DoEvents(); Thread.Sleep(5); }
    }

    static T Campo<T>(object o, string nome) => (T)o.GetType().GetField(nome, Hidden)!.GetValue(o)!;
    static void Check(bool ok, string motivo) { if (!ok) throw new InvalidOperationException(motivo); }
}

using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Streemu;
using Streemu.Telemetria;
using Streemu.Ui;
using Streemu.Ui.Web;
using Streemu.Util;

/// <summary>
/// --casca-web-check (spec 048, F2): a casca WebView2 numa MainForm de verdade, fora da tela (x=-8000), com uma página de teste (STREEMU_TEST_CASCA_PAGINA=1; dois campos e um botão) e sem
/// roubar o foco nem o teclado de ninguém: as teclas vão para a página pelo protocolo do navegador (Input.dispatchKeyEvent), nunca por SendInput.
/// Confere: (A) com a chave desligada NADA é criado (nem o host, nem o ambiente da WebView2); (B) com STREEMU_UI=web a página abre, o ZoomFactor segue a escala efetiva do app,
/// a tecla chega à página, o Tab sai da página e o foco da janela vai para outro controle nativo, janela minimizada suspende o navegador e a restauração o retoma; (C) o processo do navegador
/// morto de verdade vira fallback sem janela de erro, com o motivo e a telemetria certos, e o app continua de pé; (D) a fundação das telas na página de verdade, com um módulo de demonstração
/// que só existe aqui: entrar, sair, trocar de tela, ação, pergunta, minimizar e queda do renderizador; e tudo o que está em TelasMigradasDaCasca() monta e registra.
/// (E) a criação que passa do prazo (spec 053, 4.5): a WinForms fica, a tentativa nova é largada se um pedido de assistir começa no meio, e a seguinte (sozinha ou pelo botão) traz a casca e a barra
/// de volta sem reabrir o app; (F) o ambiente ou o controle atrasados não deixam página de navegador; (G) a mesma volta com a página de verdade do pacote, pelo botão nas Configurações e sozinha com a
/// janela escondida.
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

        ControleAtrasado();
        Pump(300);
        ChaveDesligada();
        Pump(300);
        ChaveLigada();
        Pump(300);
        ModulosDaCasca();
        Pump(300);
        Recuperacao(peloBotao: false);
        Pump(300);
        Recuperacao(peloBotao: true);
        Pump(300);
        FaltaPassageira();
        Pump(300);
        SegundaQueda();
        Pump(300);
        PaginaReal(escondida: true);
        Pump(300);
        PaginaReal(escondida: false);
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

    // ---------------------------------------------------------------- F: o ambiente ou o controle demoram mais que o prazo

    /// <summary>
    /// A criação que termina depois do prazo não deixa página de navegador de pé. Com o ambiente atrasado nenhum controle chega a nascer; com o controle atrasado, quem diz é a lista de processos do
    /// ambiente (nenhum <c>Renderer</c>), e um navegador vivo no fim prova que a lista os enxerga. Os outros processos do navegador (o principal, a GPU) não entram na afirmação.
    /// </summary>
    static void ControleAtrasado()
    {
        CascaWeb.ReiniciarParaTeste();
        CoreWebView2Environment? tardio = null;
        AmbienteWeb.ReiniciarParaTeste(async pasta =>
        {
            await Task.Delay(3000);
            return tardio = await CriarAmbiente(pasta);
        });
        using var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-8000, 0), Size = new Size(600, 400), ShowInTaskbar = false };
        var painel = new Panel { Dock = DockStyle.Fill };
        form.Controls.Add(painel);
        Exception? falha = null;
        form.Shown += async (_, _) =>
        {
            try
            {
                int criados = 0;
                painel.ControlAdded += (_, _) => criados++;
                using (var semAmbiente = new CascaWeb(painel, () => "<!doctype html><p>sem ambiente</p>", () => 1, Color.Black))
                {
                    CascaWeb.LimiteDeCriacao = TimeSpan.FromMilliseconds(200);
                    Check(!await semAmbiente.IniciarAsync() && CascaWeb.Sessao.Fallback == MotivoDoFallbackWeb.CriarDemorou, "o ambiente deveria passar do prazo");
                    await Ate(() => tardio != null, 30_000, "o ambiente atrasado não terminou de nascer");
                    await Task.Delay(3000); // o resto da criação antiga teria rodado aqui
                    Check(criados == 0 && !tardio!.GetProcessInfos().Any(p => p.Kind == CoreWebView2ProcessKind.Renderer), $"com o ambiente atrasado não nasce controle nem página: controles {criados}");
                }
                CascaWeb.ReiniciarParaTeste();
                AmbienteWeb.ReiniciarParaTeste();
                var ambiente = await AmbienteWeb.ObterAsync();
                using var casca = new CascaWeb(painel, () => "<!doctype html><p>atrasada</p>", () => 1, Color.Black);
                CascaWeb.LimiteDeCriacao = TimeSpan.FromMilliseconds(1);
                Check(!await casca.IniciarAsync() && CascaWeb.Sessao.Fallback == MotivoDoFallbackWeb.CriarDemorou, "o controle deveria passar do prazo");
                Check(criados == 1 && painel.Controls.Count == 0, $"o atraso tem de ser do controle, que sai do painel: criados {criados}, no painel {painel.Controls.Count}");
                await Task.Delay(8000); // a criação pendente termina depois
                string vivos = string.Join(",", ambiente.GetProcessInfos().Select(p => p.Kind.ToString()));
                Check(!ambiente.GetProcessInfos().Any(p => p.Kind == CoreWebView2ProcessKind.Renderer), "sobrou página de um navegador solto: " + vivos);
                // a medida serve? Com um navegador vivo a lista tem de mostrar a página dele
                CascaWeb.ReiniciarParaTeste();
                var deNovo = await AmbienteWeb.ObterAsync();
                using var viva = new CascaWeb(painel, () => "<!doctype html><p>viva</p>", () => 1, Color.Black);
                Check(await viva.IniciarAsync(), "a segunda criação deveria abrir");
                await Ate(() => deNovo.GetProcessInfos().Any(p => p.Kind == CoreWebView2ProcessKind.Renderer), 10_000, "um navegador vivo não aparece na lista do ambiente: a medida acima não provaria nada");
                Console.WriteLine($"  ambiente e controle fora do prazo: nenhuma página de navegador sobrou (processos do ambiente do controle: {(vivos.Length == 0 ? "nenhum" : vivos)}).");
            }
            catch (Exception e) { falha = e; }
            finally { form.Close(); }
        };
        try
        {
            Application.Run(form);
            if (falha != null) throw falha;
        }
        finally { CascaWeb.ReiniciarParaTeste(); AmbienteWeb.ReiniciarParaTeste(); }
    }

    // ---------------------------------------------------------------- E: a criação passa do prazo e a casca volta na mesma sessão

    static void Recuperacao(bool peloBotao)
    {
        Environment.SetEnvironmentVariable("STREEMU_UI", "web");
        Environment.SetEnvironmentVariable("STREEMU_TEST_CASCA_PAGINA", "1");
        Environment.SetEnvironmentVariable("STREEMU_TEST_BARRA_WEB", "1");
        CascaWeb.ReiniciarParaTeste();
        CascaWeb.LerRecurso = CascaWeb.LerRecursoPadrao; // a barra é a página de verdade
        ChaveInterfaceWeb.ReiniciarParaTeste();
        PrimeiroAmbienteLento();
        using var form = NovaJanela();
        var eventos = new List<string>();
        Exception? falha = null;
        form.Shown += async (_, _) =>
        {
            try { await PassosDaRecuperacao(form, eventos, peloBotao); }
            catch (Exception e) { falha = e; }
            finally { form.Close(); }
        };
        try
        {
            Application.Run(form);
            if (falha != null) throw falha;
        }
        finally
        {
            AmbienteWeb.ReiniciarParaTeste();
            ChaveInterfaceWeb.ReiniciarParaTeste();
            FalhasDaCasca.ZerarParaTeste();
            Environment.SetEnvironmentVariable("STREEMU_TEST_BARRA_WEB", null);
            Environment.SetEnvironmentVariable("STREEMU_TEST_CASCA_PAGINA", null);
        }
    }

    /// <summary>A abertura achou que faltava o WebView2 e não faltava (ele se atualizava): a casca volta pela recuperação, e se a volta falhar o aviso aparece.</summary>
    static void FaltaPassageira()
    {
        Environment.SetEnvironmentVariable("STREEMU_UI", "web");
        Environment.SetEnvironmentVariable("STREEMU_TEST_CASCA_PAGINA", "1");
        CascaWeb.ReiniciarParaTeste();
        ChaveInterfaceWeb.ReiniciarParaTeste();
        AmbienteWeb.ReiniciarParaTeste();
        AmbienteWeb.LerVersao = () => throw new WebView2RuntimeNotFoundException();
        using var form = NovaJanela();
        Exception? falha = null;
        form.Shown += async (_, _) =>
        {
            try { await PassosDaFaltaPassageira(form); }
            catch (Exception e) { falha = e; }
            finally { form.Close(); }
        };
        try
        {
            Application.Run(form);
            if (falha != null) throw falha;
        }
        finally
        {
            AmbienteWeb.ReiniciarParaTeste();
            ChaveInterfaceWeb.ReiniciarParaTeste();
            FalhasDaCasca.ZerarParaTeste();
            Environment.SetEnvironmentVariable("STREEMU_TEST_CASCA_PAGINA", null);
        }
    }

    static async Task PassosDaFaltaPassageira(MainForm form)
    {
        object? Chamar(string metodo, params object?[] args) => form.GetType().GetMethod(metodo, Hidden)!.Invoke(form, args);
        T Ler<T>(string campo) => Campo<T>(form, campo);
        var relogio = TimeSpan.Zero;
        var tentativas = new TentativasDaCasca(() => relogio);
        form.GetType().GetField("_tentativasDaCasca", Hidden)!.SetValue(form, tentativas);

        await Ate(() => CascaWeb.Sessao.Fallback == MotivoDoFallbackWeb.RuntimeAusente && Ler<MotivoDoFallbackWeb?>("_avisoDaCasca") != null, 20_000, "sem o runtime a casca deveria ficar na WinForms"); // a janela só anota a falha num passo seguinte da fila dela
        AmbienteWeb.LerVersao = () => "159.0.4402.78";
        Check(AmbienteWeb.Reler(), "a releitura deveria achar o runtime");
        Chamar("AFaltaDoRuntimeNaoSeConfirmou");
        Check(CascaWeb.Sessao.Fallback == MotivoDoFallbackWeb.CriarFalhou && Ler<MotivoDoFallbackWeb?>("_avisoDaCasca") == null && FalhasDaCasca.Seguidas == 0,
            "vira criação que falhou, sem aviso e sem contar no PC");

        bool primeira = true;
        AmbienteWeb.Criador = async pasta =>
        {
            if (primeira) { primeira = false; await Task.Delay(6000); }
            return await CriarAmbiente(pasta);
        };
        CascaWeb.LimiteDeCriacao = TimeSpan.FromSeconds(3);
        relogio = TimeSpan.FromSeconds(31);
        Chamar("AvancarRecuperacao");
        Check(Ler<CascaWeb?>("_cascaEmProva") != null, "a recuperação deveria tentar");
        await Ate(() => Ler<CascaWeb?>("_cascaEmProva") == null, 40_000, "a tentativa que passa do prazo não acabou");
        Check(Ler<CascaWeb?>("_cascaWeb") == null && Ler<MotivoDoFallbackWeb?>("_avisoDaCasca") == MotivoDoFallbackWeb.CriarDemorou, "a volta que falha avisa a pessoa");

        CascaWeb.LimiteDeCriacao = TimeSpan.FromSeconds(30);
        relogio += TimeSpan.FromMinutes(6);
        Chamar("AvancarRecuperacao");
        Check(Ler<CascaWeb?>("_cascaEmProva") != null, "a segunda tentativa deveria começar");
        await Ate(() => Ler<CascaWeb?>("_cascaEmProva") == null, 60_000, "a segunda tentativa não acabou");
        Check(Ler<CascaWeb?>("_cascaWeb") != null && CascaWeb.Sessao.Fallback == null && Ler<MotivoDoFallbackWeb?>("_avisoDaCasca") == null && FalhasDaCasca.Seguidas == 0,
            $"a casca deveria voltar: {CascaWeb.Sessao.Fallback}");
        Console.WriteLine("  falta passageira do runtime: a casca voltou pela recuperação.");
    }

    /// <summary>Uma queda na sessão e outra na tentativa: ela fica pronta e não é promovida (seria escondida na hora, por pegajosa).</summary>
    static void SegundaQueda()
    {
        Environment.SetEnvironmentVariable("STREEMU_UI", "web");
        Environment.SetEnvironmentVariable("STREEMU_TEST_CASCA_PAGINA", "1");
        CascaWeb.ReiniciarParaTeste();
        ChaveInterfaceWeb.ReiniciarParaTeste();
        PrimeiroAmbienteLento();
        using var form = NovaJanela();
        var eventos = new List<string>();
        Exception? falha = null;
        form.Shown += async (_, _) =>
        {
            try { await PassosDaSegundaQueda(form, eventos); }
            catch (Exception e) { falha = e; }
            finally { form.Close(); }
        };
        try
        {
            Application.Run(form);
            if (falha != null) throw falha;
        }
        finally
        {
            AmbienteWeb.ReiniciarParaTeste();
            ChaveInterfaceWeb.ReiniciarParaTeste();
            FalhasDaCasca.ZerarParaTeste();
            Environment.SetEnvironmentVariable("STREEMU_TEST_CASCA_PAGINA", null);
        }
    }

    static async Task PassosDaSegundaQueda(MainForm form, List<string> eventos)
    {
        object? Chamar(string metodo, params object?[] args) => form.GetType().GetMethod(metodo, Hidden)!.Invoke(form, args);
        T Ler<T>(string campo) => Campo<T>(form, campo);
        CascaWeb.Telemetria = (t, d) => { lock (eventos) eventos.Add(t); };
        var relogio = TimeSpan.Zero;
        var tentativas = new TentativasDaCasca(() => relogio);
        form.GetType().GetField("_tentativasDaCasca", Hidden)!.SetValue(form, tentativas);

        await Ate(() => CascaWeb.Sessao.Fallback == MotivoDoFallbackWeb.CriarDemorou && Ler<MotivoDoFallbackWeb?>("_avisoDaCasca") != null, 20_000, "a primeira criação deveria passar do prazo"); // a janela só anota a falha num passo seguinte da fila dela: antes disso a tentativa não vale
        CascaWeb.LimiteDeCriacao = TimeSpan.FromSeconds(30);
        CascaWeb.Sessao.AoCair(CoreWebView2ProcessFailedKind.RenderProcessExited);
        Chamar("TentarCascaDeNovo");
        var prova = Ler<CascaWeb?>("_cascaEmProva");
        Check(prova != null, "a tentativa deveria começar");
        prova!.AoCair(CoreWebView2ProcessFailedKind.RenderProcessExited);
        await Ate(() => Ler<CascaWeb?>("_cascaEmProva") == null, 40_000, "a tentativa com a segunda queda não acabou");
        Check(Ler<CascaWeb?>("_cascaWeb") == null && !Ler<Control>("_cascaHost").Visible && Navegadores(form) == 0, "com a segunda queda a tentativa não é promovida");
        lock (eventos) Check(!eventos.Contains(InterfaceNovaEventos.TipoRecuperada), "nem a telemetria diz que recuperou: " + string.Join(" | ", eventos));
        Check(CascaWeb.Sessao.Fallback == MotivoDoFallbackWeb.CriarDemorou && CascaWeb.Sessao.Quedas == 1 && CascaWeb.Sessao.CaiuEmTentativa && !tentativas.EmCurso && tentativas.Tentativa == 1,
            "conta como tentativa que falhou: o motivo fica e a sessão não fecha como boa");
        Console.WriteLine("  segunda queda na tentativa: nada é promovido.");
    }

    // ---------------------------------------------------------------- G: a volta com a página de verdade do pacote

    /// <summary>A mesma volta, sem a página de teste: a tentativa só vale depois do <c>app.iniciar</c>, carregada fora da tela (<paramref name="escondida"/>: com a janela na bandeja).</summary>
    static void PaginaReal(bool escondida)
    {
        Environment.SetEnvironmentVariable("STREEMU_UI", "web");
        Environment.SetEnvironmentVariable("STREEMU_TEST_CASCA_PAGINA", null);
        CascaWeb.ReiniciarParaTeste();
        CascaWeb.LerRecurso = CascaWeb.LerRecursoPadrao;
        ChaveInterfaceWeb.ReiniciarParaTeste();
        PrimeiroAmbienteLento();
        using var form = NovaJanela();
        ContaDeMentira(form);
        Exception? falha = null;
        form.Shown += async (_, _) =>
        {
            try { await PassosDaPaginaReal(form, escondida); }
            catch (Exception e) { falha = e; }
            finally { form.Close(); }
        };
        try
        {
            Application.Run(form);
            if (falha != null) throw falha;
        }
        finally
        {
            AmbienteWeb.ReiniciarParaTeste();
            ChaveInterfaceWeb.ReiniciarParaTeste();
            FalhasDaCasca.ZerarParaTeste();
        }
    }

    /// <summary>Sem conta a Início é a do WinForms e a casca nem é pedida na abertura. Esta só existe na memória (servidor inalcançável, nada no estado salvo): a instância de teste não liga a conta.</summary>
    static void ContaDeMentira(MainForm form) => form.GetType().GetField("_conta", Hidden)!.SetValue(form,
        new Streemu.Net.Conta("http://127.0.0.1:1", new AppState { DispositivoId = "teste", ContaSegredoProtegido = Cofre.Proteger("teste") }, () => { }));

    static async Task PassosDaPaginaReal(MainForm form, bool escondida)
    {
        object? Chamar(string metodo, params object?[] args) => form.GetType().GetMethod(metodo, Hidden)!.Invoke(form, args);
        T Ler<T>(string campo) => Campo<T>(form, campo);
        var relogio = TimeSpan.Zero;
        form.GetType().GetField("_tentativasDaCasca", Hidden)!.SetValue(form, new TentativasDaCasca(() => relogio));
        var host = Ler<Control>("_cascaHost");

        await Ate(() => CascaWeb.Sessao.Fallback == MotivoDoFallbackWeb.CriarDemorou && Ler<MotivoDoFallbackWeb?>("_avisoDaCasca") != null, 20_000, "a primeira criação deveria passar do prazo"); // a janela só anota a falha num passo seguinte da fila dela: antes disso a tentativa não vale
        CascaWeb.LimiteDeCriacao = TimeSpan.FromSeconds(30);
        relogio = TimeSpan.FromSeconds(31);
        string tela = ".ini-pg";
        if (escondida) { form.Hide(); Chamar("AvancarRecuperacao"); }
        else
        {
            tela = ".config-pagina";
            Chamar("IrParaRota", "configuracoes", null);
            Chamar("TentarCascaDeNovo");
        }
        var prova = Ler<CascaWeb?>("_cascaEmProva");
        Check(prova != null, "a tentativa deveria começar");
        await Ate(() => Ler<CascaWeb?>("_cascaEmProva") == null, 60_000, "a tentativa com a página de verdade não acabou");
        var casca = Ler<CascaWeb?>("_cascaWeb");
        Check(casca == prova && casca!.Iniciou && CascaWeb.Sessao.Fallback == null,
            $"a página de verdade deveria iniciar fora da tela e a tentativa virar a casca: carregada {prova!.Carregou}, iniciada {prova.Iniciou}, motivo {CascaWeb.Sessao.Fallback}");
        string Visivel() => "(() => { const e = document.querySelector('" + tela + "'); return !!e && e.getClientRects().length > 0; })()";
        if (escondida)
        {
            await Ate(() => casca!.Suspensa, 20_000, "com a janela na bandeja a casca recuperada deveria ser suspensa");
            form.Show();
            await Ate(() => !casca!.Suspensa, 10_000, "ao voltar a casca deveria ser retomada");
        }
        Check(host.Visible && casca!.Navegador!.Parent == host, "a casca recuperada cobre a janela");
        await Ate(async () => await casca!.ExecutarAsync(Visivel()) == "true", 20_000, $"depois da troca a página deveria estar na tela {tela}");
        Console.WriteLine($"  página de verdade: voltou {(escondida ? "com a janela na bandeja, na Início" : "pelo botão, nas Configurações")}.");
    }

    /// <summary>O PC lento da abertura: só a primeira criação do ambiente demora mais que o prazo (encurtado aqui).</summary>
    static void PrimeiroAmbienteLento()
    {
        bool primeira = true;
        AmbienteWeb.ReiniciarParaTeste(async pasta =>
        {
            if (primeira) { primeira = false; await Task.Delay(6000); }
            return await CriarAmbiente(pasta);
        });
        CascaWeb.LimiteDeCriacao = TimeSpan.FromSeconds(3);
    }

    static Task<CoreWebView2Environment> CriarAmbiente(string pasta) =>
        CoreWebView2Environment.CreateAsync(null, pasta, new CoreWebView2EnvironmentOptions { Language = AmbienteWeb.Idioma, AdditionalBrowserArguments = AmbienteWeb.ArgumentosDoNavegador });

    static async Task PassosDaRecuperacao(MainForm form, List<string> eventos, bool peloBotao)
    {
        object? Chamar(string metodo, params object?[] args) => form.GetType().GetMethod(metodo, Hidden)!.Invoke(form, args);
        void Definir(string campo, object? valor) => form.GetType().GetField(campo, Hidden)!.SetValue(form, valor);
        T Ler<T>(string campo) => Campo<T>(form, campo);
        CascaWeb.Telemetria = (t, d) =>
        {
            lock (eventos) eventos.Add(t + " " + d.ToJsonString());
            if (t == InterfaceNovaEventos.TipoRecuperada) throw new InvalidOperationException("falha de teste"); // depois da troca, um erro não pode desfazer nada
        };
        var relogio = TimeSpan.Zero;
        var tentativas = new TentativasDaCasca(() => relogio);
        Definir("_tentativasDaCasca", tentativas);
        var host = Ler<Control>("_cascaHost");
        var faixa = Ler<Control>("_faixaDaCasca");

        await Ate(() => CascaWeb.Sessao.Fallback == MotivoDoFallbackWeb.CriarDemorou && Ler<bool>("_barraDesistiu"), 20_000, "a primeira criação deveria passar do prazo na casca e na barra");
        Check(Ler<CascaWeb?>("_cascaWeb") == null && !host.Visible, "a WinForms fica à vista depois do prazo");
        Check(FalhasDaCasca.Seguidas == 1, $"a sessão soma uma falha, somou {FalhasDaCasca.Seguidas}");
        CascaWeb.LimiteDeCriacao = TimeSpan.FromSeconds(30);

        // o aviso e a opção de Sistema de quem aceitou
        ChaveInterfaceWeb.DefinirConvite(new(Convite: false, Aceita: true, Escolheu: true));
        Chamar("AvancarRecuperacao");
        Check(faixa.Visible && faixa.Parent == form, "o aviso de falha aparece");
        Chamar("AtualizarOpcaoInterfaceNova");
        Check(!Ler<CheckBox>("_interfaceAntigaOpcao").Checked && Ler<Label>("_interfaceNovaNota").Text == AvisoDaCasca.NotaFalhou && Ler<bool>("_interfaceNovaTentarNaTela"),
            "em Sistema Interface antiga segue desligada, a nota diz que não abriu e há o Tentar de novo");

        // nada antes da hora, e nada com um pedido de assistir pendente
        Check(Ler<CascaWeb?>("_cascaEmProva") == null, "antes dos 30 s não há tentativa sozinha");
        relogio = TimeSpan.FromSeconds(31);
        Definir("_pendingWatch", "alguem");
        Chamar("AvancarRecuperacao");
        Check(Ler<CascaWeb?>("_cascaEmProva") == null && tentativas.Tentativa == 0 && !faixa.Visible, "com um pedido pendente não tenta, não gasta a tentativa e o aviso some");
        Definir("_pendingWatch", null);

        // sem conta a janela é a entrada: sozinha não começa, nem com a janela escondida
        Definir("_entradaPedida", true);
        Chamar("AvancarRecuperacao");
        form.Hide();
        Chamar("AvancarRecuperacao");
        form.Show();
        Check(Ler<CascaWeb?>("_cascaEmProva") == null && tentativas.Tentativa == 0, "na entrada a tentativa sozinha não começa, com a janela à vista ou não");
        Definir("_entradaPedida", false);

        // o pedido de assistir começa no meio da tentativa: larga, sem trocar a tela e sem gastar
        if (peloBotao) Chamar("TentarCascaDeNovo"); else Chamar("AvancarRecuperacao");
        Check(Ler<CascaWeb?>("_cascaEmProva") != null && Ler<CascaWeb?>("_cascaWeb") == null && !host.Visible, "a tentativa sobe com a WinForms à vista");
        Definir("_pendingWatch", "alguem");
        Chamar("AvancarRecuperacao");
        Check(Ler<CascaWeb?>("_cascaEmProva") == null && Ler<CascaWeb?>("_cascaWeb") == null && !host.Visible && tentativas.Tentativa == 0 && CascaWeb.Sessao.Fallback == MotivoDoFallbackWeb.CriarDemorou,
            "com o pedido no meio a tela não troca e a tentativa não é gasta");
        Definir("_pendingWatch", null);
        Chamar("AvancarRecuperacao");
        Check(Ler<CascaWeb?>("_cascaEmProva") == null, "largada, a próxima sozinha espera 30 s");
        relogio += TentativasDaCasca.EsperaDepoisDeLargar;

        // live ou assistir começando (o Idle ainda não vê): não começa, e a que está em curso é largada sem gastar
        foreach (var (campo, ligado, desligado) in new (string, object, object)[] { ("_liveComecando", 1, 0), ("_preparationBusy", true, false) })
        {
            void Tentar() => Chamar(peloBotao ? "TentarCascaDeNovo" : "AvancarRecuperacao");
            Definir(campo, ligado);
            Tentar();
            Check(Ler<CascaWeb?>("_cascaEmProva") == null && tentativas.Tentativa == 0, $"com {campo} a tentativa não começa");
            Definir(campo, desligado);
            Tentar();
            Check(Ler<CascaWeb?>("_cascaEmProva") != null, $"sem {campo} a tentativa começa");
            Definir(campo, ligado);
            Chamar("AvancarRecuperacao");
            Check(Ler<CascaWeb?>("_cascaEmProva") == null && Ler<CascaWeb?>("_cascaWeb") == null && tentativas.Tentativa == 0, $"com {campo} a tentativa em curso é largada sem gastar");
            Definir(campo, desligado);
            relogio += TentativasDaCasca.EsperaDepoisDeLargar;
        }

        if (!peloBotao)
        {
            // sozinha só na tela inicial: nas Configurações espera
            Chamar("IrParaRota", "configuracoes", null);
            Chamar("AvancarRecuperacao");
            Check(Ler<CascaWeb?>("_cascaEmProva") == null, "fora da tela inicial a tentativa sozinha espera");
            Chamar("IrParaRota", "inicio", null);
            Chamar("AvancarRecuperacao");
            Check(Ler<CascaWeb?>("_cascaEmProva") != null, "parado no Início a tentativa sozinha começa");
            Definir("_entradaPedida", true); // o app pediu a entrada no meio: larga, sem trocar
            Chamar("AvancarRecuperacao");
            Check(Ler<CascaWeb?>("_cascaEmProva") == null && Ler<CascaWeb?>("_cascaWeb") == null && tentativas.Tentativa == 0, "na entrada a tentativa sozinha não promove");
            Definir("_entradaPedida", false);
            relogio += TentativasDaCasca.EsperaDepoisDeLargar;
            Chamar("AvancarRecuperacao");
        }
        else
        {
            Chamar("IrParaRota", "configuracoes", null); // o botão de Sistema: a pessoa está nas Configurações
            var painelBom = host;
            var painelQuebrado = new BufferedPanel();
            painelQuebrado.Dispose();
            Definir("_cascaHost", painelQuebrado); // a troca lança no meio: a tentativa tem de acabar limpa, sem ficar em "Abrindo..."
            Chamar("TentarCascaDeNovo");
            await Ate(() => Ler<CascaWeb?>("_cascaEmProva") == null, 40_000, "a tentativa que quebrou ficou pendurada");
            Definir("_cascaHost", painelBom);
            Check(Ler<object?>("_hostDaProva") == null && Ler<CascaWeb?>("_cascaWeb") == null && CascaWeb.Sessao.Fallback == MotivoDoFallbackWeb.CriarDemorou, "troca quebrada: nada fica para trás e a sessão segue em falha");
            Check(Navegadores(form) == 0 && faixa.Visible && Ler<Button>("_faixaDaCascaTentar") is { Visible: true, Enabled: true }, "sem navegador solto, e o botão segue valendo");
            Definir("_entradaPedida", true); // o botão vale mesmo com a entrada pedida
            Ler<Button>("_faixaDaCascaTentar").PerformClick();
            Check(Ler<CascaWeb?>("_cascaEmProva") != null, "pelo botão a tentativa começa");
            Definir("_entradaPedida", false);
        }
        Check(Ler<CascaWeb?>("_cascaEmProva") != null && !host.Visible, "a nova tentativa começou, ainda com a WinForms");
        // o que a casca põe na fila do painel da prova antes da troca tem de rodar, e o navegador invisível fica fora do Tab
        var prova = Ler<CascaWeb>("_cascaEmProva");
        var painelDaProva = Ler<Control>("_hostDaProva");
        bool tabNaProva = true, filaAndou = false;
        prova.PaginaPronta += () => // depois do aviso da MainForm na lista: a troca já está na fila da janela e roda antes disto
        {
            tabNaProva = prova.Navegador!.TabStop;
            painelDaProva.BeginInvoke(() => filaAndou = prova == Ler<CascaWeb?>("_cascaWeb") && painelDaProva.Parent == null && !painelDaProva.IsDisposed);
        };

        await Ate(() => Ler<CascaWeb?>("_cascaWeb") is { EmPe: true }, 40_000, "a nova tentativa não trouxe a casca");
        var casca = Ler<CascaWeb>("_cascaWeb");
        await Ate(() => painelDaProva.IsDisposed, 10_000, "o painel da prova não foi descartado");
        Check(filaAndou, "o que estava na fila do painel da prova roda depois da troca, antes do descarte");
        Check(!tabNaProva && casca.Navegador!.TabStop, "o navegador fica fora do Tab na prova e volta na troca");
        Check(host.Visible && casca.Navegador!.Parent == host && casca.Navegador.Size == host.ClientSize, $"o navegador passou para o painel da casca e o ocupa: {casca.Navegador!.Bounds} em {host.ClientSize}");
        Check(Ler<CascaWeb?>("_cascaEmProva") == null && Ler<object?>("_hostDaProva") == null && Ler<bool>("_cascaPaginaPronta"), "nada da tentativa fica para trás");
        await Ate(async () => await casca.ExecutarAsync("document.getElementById('c') ? 'sim' : 'nao'") == "\"sim\"", 10_000, "a página trocada de painel deveria seguir respondendo");
        Check(CascaWeb.Sessao.Fallback == null && CascaWeb.Sessao.AbriuBem && !casca.EmProva, "a sessão deixa de estar em falha");
        Check(!faixa.Visible && !Ler<bool>("_interfaceNovaTentarNaTela"), "o aviso e o Tentar de novo somem");
        await Ate(() => !Ler<bool>("_barraDesistiu") && Ler<CascaWeb?>("_barraWeb") is { EmPe: true }, 30_000, "a barra lateral deveria voltar junto");
        Check((string?)WebCusto.Bloco()["interface"] == "web" && WebCusto.Bloco()["motivo_antiga"] == null, "o bloco web volta a dizer web: " + WebCusto.Bloco().ToJsonString());
        lock (eventos)
        {
            string como = peloBotao ? "botao" : "automatica";
            int tentativa = peloBotao ? 2 : 1; // pelo botão, a primeira foi a que quebrou na troca
            Check(eventos.Count(e => e.StartsWith("interface_web_recuperada {\"como\":\"" + como + "\",\"tentativa\":" + tentativa + ",\"ms\":")) == 1, "evento da recuperação: " + string.Join(" | ", eventos));
            Check(eventos.Count(e => e.StartsWith("interface_web_fallback") && e.Contains("\"superficie\":\"casca\"")) == 1, "um só sinal de falha da casca: " + string.Join(" | ", eventos));
        }

        // a criação antiga termina depois: não disputa com a nova (na janela ficam só os dois; navegador solto fora dela quem mede é o ControleAtrasado)
        await Task.Delay(4000);
        Check(Navegadores(form) == 2, $"na janela, só os controles da casca e da barra, há {Navegadores(form)}");
        Check(Ler<CascaWeb>("_cascaWeb") == casca && casca.EmPe, "a casca recuperada segue de pé");
        FalhasDaCasca.AoFecharSessao(CascaWeb.Sessao);
        Check(FalhasDaCasca.Seguidas == 0, "sessão recuperada e sem queda zera as falhas do PC");

        // caída depois disso, a nota de Sistema manda reabrir, sem "Tentar de novo"
        CascaWeb.Sessao.RegistrarFalha(MotivoDoFallbackWeb.ProcessoCaiu);
        Definir("_cascaPaginaPronta", false);
        Chamar("AtualizarOpcaoInterfaceNova");
        Check(Ler<Label>("_interfaceNovaNota").Text == AvisoDaCasca.NotaCaiu && !Ler<bool>("_interfaceNovaTentarNaTela"), "nota da queda: " + Ler<Label>("_interfaceNovaNota").Text);
        Definir("_cascaPaginaPronta", true);
        Console.WriteLine($"  criação fora do prazo: casca e barra voltaram na mesma sessão ({(peloBotao ? "pelo botão" : "sozinha")}).");
    }

    static int Navegadores(Control c) => (c is Microsoft.Web.WebView2.WinForms.WebView2 ? 1 : 0) + c.Controls.Cast<Control>().Sum(Navegadores);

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

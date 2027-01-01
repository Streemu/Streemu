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
        OutrasVersoesSemJanela(); // antes de tudo: não precisa da WebView2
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
        ConfiguracoesNaPaginaReal();
        GC.Collect(); GC.WaitForPendingFinalizers();
        Pump(200);
        Check(Erros.Count == 0, string.Join(" | ", Erros));
        Console.WriteLine("ponte-check OK: app.iniciar, comando desconhecido, versão maior, descarte sem resposta, o evento app.tema, as Novidades e as Configurações na página real passam pela página de verdade.");
    }

    // ---------------------------------------------------------------- F6: a tela de Configurações, a página real do pacote web na casca

    static void ConfiguracoesNaPaginaReal()
    {
        Environment.SetEnvironmentVariable("STREEMU_UI", "web");
        Environment.SetEnvironmentVariable("STREEMU_TEST_CASCA_PAGINA", null);
        CascaWeb.ReiniciarParaTeste();
        CascaWeb.LerRecurso = RecursosWeb.Ler;
        using var form = new MainForm(true) { StartPosition = FormStartPosition.Manual, Location = new Point(-8000, 0), Size = new Size(1100, 700), ShowInTaskbar = false, WindowState = FormWindowState.Normal };
        Exception? falha = null;
        form.Shown += async (_, _) =>
        {
            try { await PassosConfiguracoes(form); }
            catch (Exception e) { falha = e; }
            finally { form.Close(); }
        };
        Application.Run(form);
        if (falha != null) throw falha;
    }

    static async Task PassosConfiguracoes(MainForm form)
    {
        var estado = Campo<AppState>(form, "_state");
        var host = Campo<Control>(form, "_cascaHost");
        var hostWinForms = Campo<Control>(form, "_settingsHost");
        var dicasWinForms = Campo<CheckBox>(form, "_dicasDeUso");
        var avisosWinForms = Campo<CheckBox>(form, "_avisos");
        var side = Campo<object>(form, "_side");
        bool DicaDaBarra() => (bool)side.GetType().GetProperty("DicaToggle")!.GetValue(side)!;
        estado.DicaBarraVista = false;
        dicasWinForms.Checked = true; avisosWinForms.Checked = true; // o ponto de partida: dicas ligadas e avisos ligados (estado e interruptores iguais)
        Check(estado.DicasDeUso && !estado.AvisosDesligados, "o ponto de partida do teste");

        // a engrenagem (ShowSettings, sem seção): com a chave, é a Configurações da casca; a do WinForms fica escondida
        form.GetType().GetMethod("ShowSettings", Hidden)!.Invoke(form, null);
        await Ate(() => Campo<CascaWeb?>(form, "_cascaWeb") is { EmPe: true }, 30_000, "a casca não subiu para as Configurações em 30 s");
        var casca = Campo<CascaWeb>(form, "_cascaWeb");
        Check(host.Visible && !hostWinForms.Visible, "com a chave, as Configurações são as da casca e as do WinForms ficam escondidas");
        async Task<string> Js(string script) => await casca.ExecutarAsync(script);
        async Task EsperaJs(string condicao, string motivo, int ms = 20_000) =>
            await Ate(async () => await Js($"({condicao}) ? 'sim' : 'nao'") == "\"sim\"", ms, $"{motivo} (contadores: {Descreve(casca)})");
        const string Dicas = "document.querySelector('.config-pagina:not([hidden]) [data-opcao=\"dicas\"]')";
        await EsperaJs("document.querySelector('.config-pagina:not([hidden]) h1.pagina-titulo')?.textContent === 'Configurações' && " + Dicas + " !== null", "a página real das Configurações não desenhou");
        Check(await Js("document.documentElement.dataset.casca ?? ''") == "\"app\"", "o raiz da página tem de vir marcado data-casca=app");

        // as sete categorias da 047, sem Conexão; o app.iniciar disse à página que a tela era a de Configurações
        string nomes = await Js("JSON.stringify([...document.querySelectorAll('.config-categoria')].map(b => b.textContent))");
        Check(JsonSerializer.Deserialize<string>(nomes) == "[\"Perfil\",\"Aparência\",\"Live\",\"Assistir\",\"Avisos\",\"Sistema\",\"Diagnóstico\"]", $"as categorias da página: {nomes}");
        // o valor que a página mostra é o do AppState
        Check(await Js(Dicas + ".getAttribute('aria-checked')") == "\"true\"", "a página mostra as dicas de uso ligadas, como o AppState");
        Check(casca.Ponte.Contadores.Count == 0, $"a página real não pode ter sido recusada pela ponte: {Descreve(casca)}");
        Console.WriteLine("  Configurações na página real: sete categorias, valor igual ao do AppState, nenhuma recusa da ponte.");

        if (Environment.GetEnvironmentVariable("STREEMU_TEST_FOTOS") is { Length: > 0 } pasta)
        {
            Directory.CreateDirectory(pasta);
            using var arquivo = File.Create(Path.Combine(pasta, $"configuracoes-casca-app-{(Theme.IsLight ? "claro" : "escuro")}.png"));
            await casca.Navegador!.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, arquivo);
        }

        // trocar a opção PELA PÁGINA: o AppState muda, o interruptor do WinForms acompanha e a dica da barra segue (o mesmo código nas duas interfaces)
        Check(DicaDaBarra(), "com as dicas ligadas e a dica da barra ainda não vista, a barra mostra a dica");
        await Js(Dicas + ".click(); 'ok'");
        await Ate(() => !estado.DicasDeUso, 5_000, "clicar no interruptor da página não desligou as dicas de uso");
        Check(!dicasWinForms.Checked, "o interruptor do WinForms tem de acompanhar a mudança feita pela página");
        Check(!DicaDaBarra(), "a dica da barra tem de sumir ao desligar as dicas pela página (efeito colateral do mesmo código)");
        await EsperaJs(Dicas + ".getAttribute('aria-checked') === 'false'", "a página não refletiu o interruptor desligado");

        // trocar PELO WINFORMS: o app avisa a página (config.mudou) e ela acompanha
        dicasWinForms.Checked = true;
        Check(estado.DicasDeUso && DicaDaBarra(), "pelo WinForms o mesmo código roda: estado ligado e dica de volta");
        await EsperaJs(Dicas + ".getAttribute('aria-checked') === 'true'", "o config.mudou não chegou à página quando o WinForms mudou a opção");
        Console.WriteLine("  dicasDeUso: pela página muda o AppState, o interruptor e a dica da barra; pelo WinForms a página acompanha (config.mudou).");

        // avisos de amigos: a chave é invertida (avisosDesligados) e desligar esvazia a fila, como no WinForms
        await Js("[...document.querySelectorAll('.config-categoria')].find(b => b.textContent === 'Avisos').click(); 'ok'");
        const string Avisos = "document.querySelector('.config-pagina:not([hidden]) [data-opcao=\"avisos-amigos\"]')";
        await EsperaJs(Avisos + " !== null && " + Avisos + ".getAttribute('aria-checked') === 'true'", "a categoria Avisos não mostrou o interruptor ligado");
        var fila = form.GetType().GetProperty("FilaAvisos", Hidden)!.GetValue(form)!;
        var lista = fila.GetType().GetField("_avisoFila", Hidden)!.GetValue(fila)!;
        lista.GetType().GetMethod("Add")!.Invoke(lista, [("amigo-1", "fulano", "começou uma live", "fulano começou uma live")]); // o teste automático nunca enfileira: põe um aviso na fila à mão
        Check(!(bool)fila.GetType().GetProperty("Vazia")!.GetValue(fila)!, "o aviso de teste devia estar na fila");
        await Js(Avisos + ".click(); 'ok'");
        await Ate(() => estado.AvisosDesligados, 5_000, "desligar os avisos pela página não gravou avisosDesligados");
        Check(!avisosWinForms.Checked, "o interruptor de avisos do WinForms acompanha");
        Check((bool)fila.GetType().GetProperty("Vazia")!.GetValue(fila)!, "desligar os avisos pela página tem de esvaziar a fila (efeito colateral do mesmo código)");
        await EsperaJs(Avisos + ".getAttribute('aria-checked') === 'false'", "a página não mostrou os avisos desligados");
        Console.WriteLine("  avisosDesligados: a chave invertida e o efeito colateral (fila limpa) são os mesmos do WinForms.");

        // chave só de leitura e valor de tipo errado: o app recusa e nada muda; as opções de Live mudam pela página, pelo mesmo controle do WinForms
        bool sinalAntes = estado.LiveBadgeHidden;
        await Js("chrome.webview.postMessage({v:1,id:'d1',tipo:'config.definir',dados:{chave:'interfaceAntigaErro',valor:true}});'ok'");
        await Ate(() => casca.Ponte.Contagem(Ponte.Motivo.ChaveDesconhecida) == 1, 5_000, $"config.definir de uma chave só de leitura deveria ser recusado: {Descreve(casca)}");
        await Js("chrome.webview.postMessage({v:1,id:'d2',tipo:'config.definir',dados:{chave:'dicasDeUso',valor:'sim'}});'ok'");
        await Ate(() => casca.Ponte.Contagem(Ponte.Motivo.ValorInvalido) == 1, 5_000, $"valor de tipo errado deveria ser recusado: {Descreve(casca)}");
        Check(estado.LiveBadgeHidden == sinalAntes && estado.DicasDeUso, "as recusas não podem ter mudado nada");
        await Js("[...document.querySelectorAll('.config-categoria')].find(b => b.textContent === 'Live').click(); 'ok'");
        const string Sinal = "document.querySelector('.config-pagina:not([hidden]) [data-opcao=\"sinal\"]')";
        var sinalWinForms = Campo<CheckBox>(form, "_badgeOn");
        try
        {
            await EsperaJs(Sinal + " !== null && " + Sinal + ".getAttribute('aria-checked') === '" + (sinalAntes ? "false" : "true") + "' && !" + Sinal + ".disabled", "a categoria Live não mostrou o sinal como o estado de agora");
            await Js(Sinal + ".click(); 'ok'");
            await Ate(() => estado.LiveBadgeHidden != sinalAntes, 5_000, "clicar no sinal pela página não mudou o AppState");
            Check(sinalWinForms.Checked == !estado.LiveBadgeHidden, "o interruptor do sinal no WinForms acompanha");
        }
        finally { sinalWinForms.Checked = !sinalAntes; estado.LiveBadgeHidden = sinalAntes; }
        Console.WriteLine("  chave só de leitura e valor de tipo errado recusados pelo app; o sinal muda pela página e o WinForms acompanha.");

        // config.mudou quando o WinForms muda uma opção de Live: a página (categoria Live, aberta) acompanha. Só _openMyLive: ele só grava o estado
        // (o _somNaLiveOn mexeria no SomDaLive estático)
        var minhaLive = Campo<CheckBox>(form, "_openMyLive");
        bool minhaLiveAntes = minhaLive.Checked;
        const string MinhaLive = "document.querySelector('.config-pagina:not([hidden]) [data-opcao=\"minha-live\"]')";
        try
        {
            await EsperaJs(MinhaLive + ".getAttribute('aria-checked') === '" + (minhaLiveAntes ? "true" : "false") + "'", "a página deveria mostrar a opção Abrir a minha live como o estado de agora");
            minhaLive.Checked = !minhaLiveAntes;
            await EsperaJs(MinhaLive + ".getAttribute('aria-checked') === '" + (!minhaLiveAntes ? "true" : "false") + "'", "o config.mudou de uma opção mudada pelo WinForms não chegou à página");
        }
        finally { minhaLive.Checked = minhaLiveAntes; estado.OpenMyLiveOnStart = minhaLiveAntes; }
        Console.WriteLine("  config.mudou também quando o WinForms muda uma opção de Live (openMyLiveOnStart).");

        // Sistema: o botão "Ver novidades" leva à tela Novidades (já migrada) e a volta às Configurações traz a página certa
        await Js("[...document.querySelectorAll('.config-categoria')].find(b => b.textContent === 'Sistema').click(); 'ok'");
        await EsperaJs("document.querySelector('.config-pagina:not([hidden]) [data-opcao=\"novidades\"]') !== null", "o botão Ver novidades não apareceu em Sistema");
        // config.categoria na página real: a troca de aba avisa o app (a telemetria passa a ter a página); um pedido inválido é recusado e não muda nada
        await Ate(() => Streemu.Telemetria.UiSinais.PaginaAtual == "sistema", 5_000, "a página não avisou a aba Sistema (config.categoria)");
        var ponteReal = Campo<CascaWeb>(form, "_cascaWeb").Ponte;
        int recusasDaCategoria = ponteReal.Contagem(Ponte.Motivo.RequisicaoInvalida);
        await Js("chrome.webview.postMessage({v:1,id:'k1',tipo:'config.categoria',dados:{pagina:'firewall',ms:5}});chrome.webview.postMessage({v:1,id:'k2',tipo:'config.categoria',dados:{pagina:'assistir',ms:-1}});'ok'");
        await Js("chrome.webview.postMessage({v:1,id:'k3',tipo:'config.categoria',dados:{pagina:'assistir',ms:7}});'ok'");
        await Ate(() => Streemu.Telemetria.UiSinais.PaginaAtual == "assistir", 5_000, "o config.categoria válido (assistir) não chegou à telemetria");
        Check(ponteReal.Contagem(Ponte.Motivo.RequisicaoInvalida) == recusasDaCategoria + 2, "firewall e ms negativo deveriam ser recusados pela ponte real");
        Console.WriteLine("  config.categoria: a troca de aba chega à telemetria; página fora da lista e ms negativo são recusados.");
        // o Firewall vem do módulo "ajustes" (só leitura do Windows aqui: nenhum botão é clicado)
        await Js("[...document.querySelectorAll('.config-categoria')].find(b => b.textContent === 'Sistema').click(); 'ok'");
        const string Firewall = "document.querySelector('.config-pagina:not([hidden]) [data-opcao=\"firewall\"]')";
        await EsperaJs(Firewall + " !== null && !" + Firewall + ".disabled", "o Firewall não leu o estado (módulo ajustes)", 60_000);
        // "Em outros aparelhos": o pedido chega ao app, que numa instância de teste recusa em vez de abrir o navegador, e a frase dele volta à página
        await Js("document.querySelector('.config-pagina:not([hidden]) [data-opcao=\"aparelho-web\"]').click(); 'ok'");
        await EsperaJs("document.querySelector('.config-pagina:not([hidden]) .config-erro')?.textContent?.includes('não abre o navegador') === true", "o Abrir do Navegador não trouxe a recusa da instância de teste");
        Console.WriteLine("  Em outros aparelhos > Navegador > Abrir: recusado na instância de teste, com a frase na página.");
        await Js("document.querySelector('[data-opcao=\"novidades\"]').click(); 'ok'");
        await Ate(() => Campo<bool>(form, "_novidadesView"), 5_000, "o botão Ver novidades não abriu a tela Novidades do app");
        await Ate(() => Streemu.Telemetria.UiSinais.PaginaAtual == "", 5_000, "ao sair das Configurações a página da telemetria deveria zerar (não ficar em assistir)");
        await EsperaJs("document.querySelector('.pagina:not([hidden]) h1.pagina-titulo')?.textContent === 'Novidades' && document.querySelector('.config-pagina').hidden", "a página não trocou para as Novidades");
        form.GetType().GetMethod("ShowSettings", Hidden)!.Invoke(form, null);
        await EsperaJs("!document.querySelector('.config-pagina').hidden && document.querySelector('.pagina').hidden", "ao voltar às Configurações a página deveria mostrar a tela certa (tela.aberta)");
        Console.WriteLine("  Sistema > Ver novidades abre a tela Novidades; voltar às Configurações mostra a página certa (tela.aberta).");

        // nada abre mais no WinForms: o pedido antigo é desconhecido, e o atalho do avatar (Perfil) abre a web direto na aba
        int recusasDeAbrir = casca.Ponte.Contagem(Ponte.Motivo.ComandoDesconhecido);
        await Js("chrome.webview.postMessage({v:1,id:'a1',tipo:'config.abrirNoApp',dados:{categoria:'perfil'}});'ok'");
        await Ate(() => casca.Ponte.Contagem(Ponte.Motivo.ComandoDesconhecido) == recusasDeAbrir + 1, 5_000, "config.abrirNoApp não existe mais");
        Check(host.Visible && !hostWinForms.Visible, "a recusa não pode trocar de tela");
        form.GetType().GetMethod("ShowView", Hidden)!.Invoke(form, [false]); // sai das Configurações
        form.GetType().GetMethod("ShowSettingsAt", Hidden)!.Invoke(form, ["Perfil"]);
        await Ate(() => host.Visible && !hostWinForms.Visible, 10_000, "o atalho do avatar deveria abrir as Configurações da web");
        await EsperaJs("document.querySelector('.config-pagina:not([hidden]) .config-categoria.selecionada')?.textContent === 'Perfil' && document.querySelector('.config-pagina:not([hidden]) .conta-bloco')?.hidden === false", "o atalho do avatar deveria abrir a web direto na aba Perfil (irPara), com o nome e a conta");
        Console.WriteLine("  o Perfil abre na própria web (aba Perfil); não há mais comando para abrir a tela WinForms.");

        // Diagnóstico (F9): o sinal da barra abre a web direto na aba; a escolha do modo passa pelos interruptores do WinForms (e vice-versa); o interruptor da série vai por config.definir; ação fora da lista é recusada
        var enviarWinForms = Campo<CheckBox>(form, "_teleEnviar");
        var anonimoWinForms = Campo<CheckBox>(form, "_teleAnonimo");
        var modoAntes = Streemu.Telemetria.Envio.ModoDosAjustes(estado);
        bool soMarcarAntes = estado.TelemetriaSoQuandoMarcar;
        try
        {
            form.GetType().GetMethod("ShowSettingsAt", Hidden)!.Invoke(form, ["Diagnóstico"]); // o que o sinal do diagnóstico faz
            // Resposta perdida (prazo, suspensão, página recarregada): um config.obter cuja resposta ninguém recebe, antes dos pedidos da própria página (que só rodam quando esta volta do laço acabar).
            // O pedido da aba não pode ser gasto nele.
            var navegador = Campo<Microsoft.Web.WebView2.WinForms.WebView2>(casca, "_web");
            var perdida = casca.Ponte.Receber(navegador.CoreWebView2.Source, "{\"v\":1,\"id\":\"perdida\",\"tipo\":\"config.obter\",\"dados\":{}}");
            Check(perdida != null && perdida.Contains("\"irPara\":\"diagnostico\""), "o primeiro config.obter depois do sinal deveria trazer o irPara");
            await Ate(() => host.Visible && !hostWinForms.Visible, 10_000, "o sinal do diagnóstico deveria abrir as Configurações da web");
            string Modo(string m) => "document.querySelector('.config-pagina:not([hidden]) [data-opcao=\"modo-" + m + "\"]')";
            try
            {
                await EsperaJs("document.querySelector('.config-pagina:not([hidden]) .config-categoria.selecionada')?.textContent === 'Diagnóstico' && " + Modo("ligado") + " !== null", "o sinal do diagnóstico deveria abrir a web direto na aba Diagnóstico (irPara)");
            }
            catch (InvalidOperationException e)
            {
                // qual das duas metades falhou: a aba (irPara) ou o desenho do Diagnóstico (diag.obter)
                throw new InvalidOperationException(e.Message + " | página: " + await Js("JSON.stringify({aba:document.querySelector('.config-pagina .config-categoria.selecionada')?.textContent,diag:document.querySelector('.config-pagina .diag-tela')?.textContent?.slice(0,120)})"), e);
            }
            await Ate(() => Streemu.Telemetria.UiSinais.PaginaAtual == "diagnostico", 5_000, "a aba Diagnóstico não foi avisada à telemetria (config.categoria)");
            // ponto de partida: Ligado nos dois lados
            Streemu.Telemetria.Envio.GravarModo(estado, Streemu.Telemetria.ModoEnvio.Completo);
            enviarWinForms.Checked = true;
            await EsperaJs(Modo("ligado") + ".getAttribute('aria-checked') === 'true' && " + Modo("desligado") + ".getAttribute('aria-checked') === 'false'", "a página deveria mostrar o Ligado");
            await Js(Modo("desligado") + ".click(); 'ok'");
            await Ate(() => Streemu.Telemetria.Envio.ModoDosAjustes(estado) == Streemu.Telemetria.ModoEnvio.Desligado && !enviarWinForms.Checked && !anonimoWinForms.Checked, 5_000, "escolher Desligado na página deveria gravar o modo e o interruptor do WinForms acompanhar");
            await EsperaJs(Modo("desligado") + ".getAttribute('aria-checked') === 'true'", "a página não refletiu o Desligado");
            await Js(Modo("anonimo") + ".click(); 'ok'");
            await Ate(() => Streemu.Telemetria.Envio.ModoDosAjustes(estado) == Streemu.Telemetria.ModoEnvio.Anonimo && anonimoWinForms.Checked && !enviarWinForms.Checked, 5_000, "escolher Anônimo na página deveria gravar o modo e o interruptor do WinForms acompanhar");
            // pelo WinForms (o interruptor "Enviar diagnóstico"): a página acompanha (diag.mudou)
            enviarWinForms.Checked = true;
            await Ate(() => Streemu.Telemetria.Envio.ModoDosAjustes(estado) == Streemu.Telemetria.ModoEnvio.Completo, 5_000, "o interruptor do WinForms deveria gravar o Ligado");
            await EsperaJs(Modo("ligado") + ".getAttribute('aria-checked') === 'true'", "o diag.mudou do WinForms não chegou à página");
            // o texto da 018 está na página e o histórico (só leitura) não traz caminho
            await EsperaJs("document.querySelector('.config-pagina:not([hidden]) .diag-tela')?.textContent.includes('Anônimo não é anonimato completo') && document.querySelector('.config-pagina:not([hidden]) .diag-tela').textContent.includes('sem IP ou senhas')", "os textos obrigatórios da spec 018 deveriam estar na página");
            // módulo "detalhes": o que é enviado abre na própria página e o registro ao vivo mostra linhas do app
            await Js("document.querySelector('.config-pagina:not([hidden]) [data-opcao=\"ver-previa\"]').click(); 'ok'");
            await EsperaJs("(document.querySelector('.config-pagina:not([hidden]) .diag-texto pre')?.textContent.length ?? 0) > 0", "Ver o que é enviado não mostrou o texto na página");
            await Js("document.querySelector('.config-pagina:not([hidden]) [data-opcao=\"registro\"]').click(); 'ok'");
            await EsperaJs("(document.querySelector('.config-pagina:not([hidden]) .diag-registro')?.textContent.length ?? 0) > 0", "o log ao vivo não chegou à página");
            // sair das Configurações com o registro aberto: quem fecha é o app, e a página só esconde o painel (um pedido dela seria recusado com fora_da_tela)
            var registro = Campo<object>(form, "_registroDaCasca");
            bool RegistroAberto() => (bool)registro.GetType().GetProperty("Aberto")!.GetValue(registro)!;
            Check(RegistroAberto(), "o registro deveria estar aberto");
            int foraDaTela = casca.Ponte.Contagem(Ponte.Motivo.RequisicaoInvalida);
            form.GetType().GetMethod("ShowView", Hidden)!.Invoke(form, [false]);
            Check(!RegistroAberto(), "sair das Configurações deveria fechar o registro no app");
            form.GetType().GetMethod("ShowSettingsAt", Hidden)!.Invoke(form, ["Diagnóstico"]);
            await EsperaJs("document.querySelector('.config-pagina:not([hidden]) [data-opcao=\"registro\"]')?.getAttribute('aria-expanded') === 'false'", "de volta, o painel do registro deveria estar fechado");
            Check(casca.Ponte.Contagem(Ponte.Motivo.RequisicaoInvalida) == foraDaTela, "sair da tela não pode pedir nada à ponte");
            // o interruptor da série vai por config.definir, pelo mesmo caminho do interruptor do WinForms
            const string SoMarcar = "document.querySelector('.config-pagina:not([hidden]) [data-opcao=\"so-marcar\"]')";
            await Js(SoMarcar + ".click(); 'ok'");
            await Ate(() => estado.TelemetriaSoQuandoMarcar == !soMarcarAntes, 5_000, "clicar em 'só enviar a série quando eu marcar' deveria gravar o AppState");
            await EsperaJs(SoMarcar + ".getAttribute('aria-checked') === '" + (estado.TelemetriaSoQuandoMarcar ? "true" : "false") + "'", "a página não refletiu o interruptor da série");
            // pedido fora da lista: recusado, e nada muda
            int recusasDiag = casca.Ponte.Contagem(Ponte.Motivo.RequisicaoInvalida), valoresDiag = casca.Ponte.Contagem(Ponte.Motivo.ValorInvalido);
            var modoAgora = Streemu.Telemetria.Envio.ModoDosAjustes(estado);
            await Js("chrome.webview.postMessage({v:1,id:'g1',tipo:'diag.acao',dados:{acao:'apagarTudo'}});chrome.webview.postMessage({v:1,id:'g2',tipo:'diag.definirModo',dados:{modo:'completo'}});'ok'");
            await Ate(() => casca.Ponte.Contagem(Ponte.Motivo.RequisicaoInvalida) == recusasDiag + 1 && casca.Ponte.Contagem(Ponte.Motivo.ValorInvalido) == valoresDiag + 1, 5_000, "diag.acao fora da lista e diag.definirModo fora da lista deveriam ser recusados");
            Check(Streemu.Telemetria.Envio.ModoDosAjustes(estado) == modoAgora, "a recusa não pode mudar o modo");
            Console.WriteLine("  Diagnóstico: o sinal abre a aba (irPara); o modo muda pela página e pelos interruptores do WinForms, e a página acompanha (diag.mudou); o interruptor da série e a recusa fora da lista passam.");
        }
        finally
        {
            Streemu.Telemetria.Envio.GravarModo(estado, modoAntes);
            enviarWinForms.Checked = modoAntes == Streemu.Telemetria.ModoEnvio.Completo; anonimoWinForms.Checked = modoAntes == Streemu.Telemetria.ModoEnvio.Anonimo; // restaura (nada de teste é salvo)
            estado.TelemetriaSoQuandoMarcar = soMarcarAntes;
        }

        // Animações leves ponta a ponta: a chave das insígnias liga, a opção aparece na página, a página muda pelo mesmo AplicarAnimacoesLeves do WinForms; a chave desliga e a opção some (e a ponte recusa a chave)
        var animacoesWinForms = Campo<CheckBox>(form, "_animacoesLeves");
        Check(!Streemu.Ui.Insignias.Insignias07.Ligado, "o ponto de partida: sem a chave das insígnias");
        const string Animacoes = "document.querySelector('.config-pagina:not([hidden]) [data-opcao=\"animacoes\"]')";
        await Js("[...document.querySelectorAll('.config-categoria')].find(b => b.textContent === 'Aparência').click(); 'ok'");
        await EsperaJs(Animacoes + " === null && document.querySelector('.config-pagina:not([hidden]) [data-opcao]') !== null", "sem a chave das insígnias a opção Animações leves não pode aparecer");
        bool animacoesAntes = estado.AnimacoesLeves;
        try
        {
            Streemu.Ui.Insignias.Insignias07.DefinirDoServidor(true);
            form.GetType().GetMethod("AoMudarInsignias07", Hidden)!.Invoke(form, null); // o que a leitura da conta faz ao avisar (aqui sem conta)
            await EsperaJs(Animacoes + " !== null", "com a chave das insígnias a opção Animações leves tinha de entrar na página (config.mudou)");
            await Js(Animacoes + ".click(); 'ok'");
            await Ate(() => estado.AnimacoesLeves == !animacoesAntes, 5_000, "clicar em Animações leves na página não mudou o AppState");
            Check(animacoesWinForms.Checked == estado.AnimacoesLeves, "o interruptor do WinForms acompanha as Animações leves mudadas pela página");
            await EsperaJs(Animacoes + ".getAttribute('aria-checked') === '" + (estado.AnimacoesLeves ? "true" : "false") + "'", "a página não refletiu as Animações leves");
        }
        finally
        {
            estado.AnimacoesLeves = animacoesAntes; if (animacoesWinForms.Checked != animacoesAntes) animacoesWinForms.Checked = animacoesAntes; // restaura o estado (nada de teste é salvo)
            Streemu.Ui.Insignias.Insignias07.DefinirDoServidor(false);
            form.GetType().GetMethod("AoMudarInsignias07", Hidden)!.Invoke(form, null);
        }
        await EsperaJs(Animacoes + " === null", "sem a chave das insígnias (desligada com a página aberta) a opção Animações leves tinha de sair da página");
        int recusasAntes = casca.Ponte.Contagem(Ponte.Motivo.ChaveDesconhecida);
        await Js("chrome.webview.postMessage({v:1,id:'z1',tipo:'config.definir',dados:{chave:'animacoesLeves',valor:true}});'ok'");
        await Ate(() => casca.Ponte.Contagem(Ponte.Motivo.ChaveDesconhecida) == recusasAntes + 1, 5_000, "com a chave das insígnias desligada o config.definir de animacoesLeves devia ser recusado");
        Check(estado.AnimacoesLeves == animacoesAntes, "a recusa não pode mudar as Animações leves");
        Console.WriteLine("  Animações leves: a chave das insígnias liga (a opção entra, a página muda pelo mesmo método do WinForms) e desliga (a opção sai e a ponte recusa).");

        // a chave da interface web desliga com as Configurações abertas: volta a tela WinForms, sem a casca, e o encaixe segue na ordem certa; religar traz a casca de volta
        bool OrdemErrada() => (bool)form.GetType().GetMethod("OrdemDoEncaixeErrada", Hidden)!.Invoke(form, null)!;
        Environment.SetEnvironmentVariable("STREEMU_UI", "web");
        Streemu.Ui.Web.ChaveInterfaceWeb.DefinirDaConta(true);
        Environment.SetEnvironmentVariable("STREEMU_UI", "winforms");
        try
        {
            Streemu.Ui.Web.ChaveInterfaceWeb.DefinirDaConta(true);
            await Ate(() => Campo<CascaWeb?>(form, "_cascaWeb") == null && !host.Visible && hostWinForms.Visible, 10_000, "com a chave desligada as Configurações deveriam voltar ao WinForms");
            Check(!OrdemErrada(), "ao desligar a chave com as Configurações abertas, o encaixe tem de seguir na ordem certa");
        }
        finally { Environment.SetEnvironmentVariable("STREEMU_UI", "web"); Streemu.Ui.Web.ChaveInterfaceWeb.DefinirDaConta(false); }
        await Ate(() => Campo<CascaWeb?>(form, "_cascaWeb") is { EmPe: true } && host.Visible && !hostWinForms.Visible, 60_000,
            $"ao religar a chave a casca deveria voltar às Configurações (casca {(Campo<CascaWeb?>(form, "_cascaWeb") is { } c ? (c.EmPe ? "de pé" : "subindo") : "ausente")}, host da casca {host.Visible}, WinForms {hostWinForms.Visible})");
        Console.WriteLine("  a chave desligando com as Configurações abertas devolve a tela WinForms; religar traz a casca de volta.");

        // a queda do navegador com as Configurações abertas: o mesmo fallback da F5, sem mexer no resto do app
        Campo<CascaWeb>(form, "_cascaWeb").AoCair(Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.BrowserProcessExited);
        await Ate(() => Campo<CascaWeb?>(form, "_cascaWeb") == null && !host.Visible && hostWinForms.Visible, 15_000, "com a casca caindo nas Configurações, a tela deveria voltar ao WinForms");
        Check(!OrdemErrada(), "depois do fallback o encaixe segue na ordem certa");
        Console.WriteLine("  a casca caindo com as Configurações abertas devolve a tela WinForms.");
        form.GetType().GetMethod("ShowView", Hidden)!.Invoke(form, [false]);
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
            // o tema também é uma opção das Configurações: o config.mudou pode chegar junto, antes ou depois do app.tema
            for (int i = 6; (string?)e["tipo"] == "config.mudou" && i < 9; i++) e = await Mensagem(casca, i, form);
            Check((string?)e["tipo"] == "app.tema" && e["re"] == null && (string?)e["dados"]!["nome"] == (!antes ? "claro" : "escuro"), "evento app.tema: " + e.ToJsonString());
        }
        finally { Theme.Use(antes); }
        Console.WriteLine("  trocar o tema no app mandou o evento app.tema à página.");

        // o cartão das outras versões está registrado na MainForm; sem conta não há o que mostrar, e nenhuma ação quebra
        foreach (var (id, comando) in new[] { ("o1", "obter"), ("o2", "mostrou"), ("o3", "fechou") })
        {
            await Postar(casca, $"{{v:1,id:'{id}',tipo:'outrasversoes.{comando}',dados:{{}}}}");
            await Ate(async () => await casca.ExecutarAsync($"window.mensagens.some(m => m.re === '{id}') ? 'sim' : 'nao'") == "\"sim\"", 10_000, $"outrasversoes.{comando} não respondeu");
            var r = (JsonObject)JsonNode.Parse(JsonSerializer.Deserialize<string>(await casca.ExecutarAsync($"JSON.stringify(window.mensagens.find(m => m.re === '{id}'))"))!)!;
            Check((bool?)r["ok"] == true, $"outrasversoes.{comando}: " + r.ToJsonString());
            if (comando == "obter") Check(r["dados"]!["faltam"] is JsonArray { Count: 0 }, "sem conta não falta nada: " + r.ToJsonString());
        }
        Console.WriteLine("  outrasversoes.obter, mostrou e fechou respondem na MainForm de verdade; sem conta, faltam vazio.");

        var segurar = typeof(MainForm).GetProperty("SegurarOCartao", Hidden)!;
        var faixa = typeof(MainForm).GetField("_faixaDeAtualizacaoAberta", Hidden)!;
        bool Segura() => (bool)segurar.GetValue(form)!;
        Check(!Segura(), "parado e sem convite na tela, nada segura o cartão");
        faixa.SetValue(form, true);
        try { Check(Segura(), "com a faixa de atualização aberta o cartão espera"); }
        finally { faixa.SetValue(form, false); }
        Console.WriteLine("  a faixa de atualização segura o cartão.");
    }

    // ---------------------------------------------------------------- spec 063, F4: o cartão das outras versões (a regra e o módulo, sem janela e sem rede)

    sealed class GuardaDeMentira : Streemu.Net.IGuardaDasOutrasVersoes
    {
        public readonly Dictionary<string, string> Itens = new(StringComparer.Ordinal);
        public string? Ler(string chave) => Itens.GetValueOrDefault(chave);
        public void Gravar(string chave, string? valor) { if (valor == null) Itens.Remove(chave); else Itens[chave] = valor; }
    }

    static void OutrasVersoesSemJanela()
    {
        const string a = "c-aaaaaaaaaaaa", b = "c-bbbbbbbbbbbb";
        Check(Streemu.Net.OutrasVersoes.LerFaltam((JsonObject)JsonNode.Parse("{\"mostrar\":true,\"faltam\":[\"web\",\"windows\",\"android\",7,\"x\"],\"novo\":1}")!).SequenceEqual(["android", "web"]),
            "faltam: só o que não é o Windows, na ordem");
        foreach (var ruim in new[] { "{}", "{\"mostrar\":false,\"faltam\":[\"web\"]}", "{\"mostrar\":\"sim\",\"faltam\":[\"web\"]}", "{\"mostrar\":true,\"faltam\":\"web\"}" })
            Check(Streemu.Net.OutrasVersoes.LerFaltam((JsonObject)JsonNode.Parse(ruim)!).Count == 0, "resposta que não manda mostrar: " + ruim);

        var agora = new DateTimeOffset(2027, 1, 10, 15, 0, 0, TimeSpan.Zero); // 12:00 em Brasília
        var guarda = new GuardaDeMentira();
        var consultas = new List<string>();
        var enviados = new List<string>();
        bool semRede = false;
        int mudancas = 0;
        Streemu.Net.OutrasVersoes Nova() => new(guarda,
            c => { consultas.Add(c); return Task.FromResult<IReadOnlyList<string>?>(semRede ? null : ["android", "web"]); },
            (c, acao) => { enviados.Add(c + ":" + acao); return Task.FromResult(!semRede); },
            () => mudancas++, () => agora);

        var r = Nova();
        r.ConferirAsync(a).Wait(); r.ConferirAsync(a).Wait();
        Check(consultas.Count == 1 && r.Faltam(a).Count == 2 && mudancas == 1, "uma consulta por abertura e por conta");
        r.MostrouAsync(a).Wait(); r.MostrouAsync(a).Wait();
        var outraAbertura = Nova();
        outraAbertura.ConferirAsync(a).Wait(); outraAbertura.MostrouAsync(a).Wait();
        Check(enviados.SequenceEqual([a + ":mostrou"]), "mostrou uma vez por dia, mesmo reabrindo: " + string.Join(",", enviados));

        // voltar depois de 30 min escondido, ou virar o dia de Brasília com o app aberto, é abertura nova
        r.Tique(false); agora += Streemu.Net.OutrasVersoes.FundoQueReabre - TimeSpan.FromSeconds(1); r.Tique(true);
        Check(r.Faltam(a).Count == 2, "voltou logo: a mesma abertura");
        r.Tique(false); agora += Streemu.Net.OutrasVersoes.FundoQueReabre; r.Tique(true);
        Check(r.Faltam(a).Count == 0, "depois de 30 min some até consultar de novo");
        int antes = consultas.Count;
        r.ConferirAsync(a).Wait();
        Check(consultas.Count == antes + 1 && r.Faltam(a).Count == 2, "e consulta de novo");
        agora = new DateTimeOffset(2027, 1, 11, 3, 0, 0, TimeSpan.Zero);
        Check(r.Faltam(a).Count == 0, "a resposta de ontem não vale");
        r.Tique(true); r.ConferirAsync(a).Wait(); enviados.Clear(); r.MostrouAsync(a).Wait();
        Check(enviados.SequenceEqual([a + ":mostrou"]), "no dia seguinte conta de novo");

        // responder sem rede: some na hora, fica pendente por conta e não aparece de novo
        semRede = true; enviados.Clear();
        r.ResponderAsync(a, "fechou").Wait();
        Check(r.Faltam(a).Count == 0 && r.Pendente(a) == "fechou", "some na hora e fica pendente");
        r.ConferirAsync(b).Wait();
        Check(r.Pendente(b) == null, "a pendência não passa para outra conta");
        r.ResponderAsync(a, "ver").Wait();
        Check(r.Pendente(a) == "fechou" && enviados.SequenceEqual([a + ":fechou"]), "clique da conta que saiu não vale");
        semRede = false; enviados.Clear(); antes = consultas.Count;
        var depois = Nova();
        depois.ConferirAsync(a).Wait();
        Check(depois.Faltam(a).Count == 0 && enviados.SequenceEqual([a + ":fechou"]) && consultas.Count == antes && depois.Pendente(a) == null, "reenvia na abertura seguinte, sem mostrar");

        // o módulo da ponte: o estado, as três ações e o que nunca vai à página
        var chamadas = new List<string>();
        IReadOnlyList<string> faltam = ["android", "web"];
        var ponte = new Ponte("https://streemu.app", () => true, () => "escuro", "0.6.0", _ => { });
        ponte.Registrar(OutrasVersoesDaPonte.Modulo(new FonteDasOutrasVersoes
        {
            Faltam = () => faltam, Conferir = () => chamadas.Add("conferir"), Mostrou = () => chamadas.Add("mostrou"), Responder = acao => chamadas.Add(acao),
        }));
        JsonObject Pedir(string acao) => (JsonObject)JsonNode.Parse(ponte.Receber("https://streemu.app/", $"{{\"v\":1,\"id\":\"{acao}\",\"tipo\":\"outrasversoes.{acao}\",\"dados\":{{}}}}")!)!;
        var estado = Pedir("obter");
        Check((bool?)estado["ok"] == true && estado["dados"]!.ToJsonString() == "{\"faltam\":[\"android\",\"web\"]}", "estado do módulo: " + estado.ToJsonString());
        Check((bool?)Pedir("mostrou")["ok"] == true && (bool?)Pedir("ver")["ok"] == true && (bool?)Pedir("fechou")["ok"] == true, "as três ações respondem");
        Check(chamadas.SequenceEqual(["conferir", "mostrou", "ver", "fechou"]), "cada ação chega à janela: " + string.Join(",", chamadas));
        Check((bool?)Pedir("apagar")["ok"] == false, "ação fora da lista é recusada");
        Console.WriteLine("  outras versões: a regra (abertura, dia, pendência, troca de conta) e o módulo outrasversoes.");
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

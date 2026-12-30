using Microsoft.Web.WebView2.Core;
using Streemu.Telemetria;
using Streemu.Ui.Insignias;
using Streemu.Ui.Web;
using Streemu.Util;

// Casos da infraestrutura da WebView2 (spec 048, F1; app/Streemu/Ui/Web/): o ambiente único, o servidor de recursos e a política de suspensão.
// Nenhum caso abre navegador nem janela: o criador do ambiente é trocado por um falso e o servidor e a política são regra pura. O fallback sem o runtime
// (cartão, revelação e fichário) abre janelas de verdade e fica em tests/StreemuInterface (--sem-webview2-check).
static class CasosDaWeb
{
    static void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }

    static void ComVariaveis(IEnumerable<(string Nome, string? Valor)> novas, Action f)
    {
        var antes = novas.Select(v => (v.Nome, Valor: Environment.GetEnvironmentVariable(v.Nome))).ToList();
        try
        {
            foreach (var (nome, valor) in novas) Environment.SetEnvironmentVariable(nome, valor);
            f();
        }
        finally { foreach (var (nome, valor) in antes) Environment.SetEnvironmentVariable(nome, valor); }
    }

    /// <summary>Uma sessão em que a casca abriu bem e nada caiu.</summary>
    static EstadoDaCasca SessaoBoa() { var e = new EstadoDaCasca(); e.RegistrarAberturaBoa(); return e; }

    public static void Registrar(Action<string, Action> caso)
    {
        // ---- AmbienteWeb: pasta de dados, argumentos congelados e ambiente único
        caso("web-ambiente-pasta-de-dados", () =>
        {
            const string estado = "C:\\Users\\ana\\estado-de-teste";
            ComVariaveis([("STREEMU_NOSTATE", null), ("STREEMU_TEST_DIR", estado), ("STREEMU_TEST_INSIGNIA_PERFIL", null)], () =>
            {
                var p = AmbienteWeb.PastaDeDados(out var temporaria);
                Exige(p == Path.Combine(estado, "webview2") && temporaria == null, $"STREEMU_TEST_DIR deveria dar <pasta>\\webview2, veio {p}");
            });
            ComVariaveis([("STREEMU_NOSTATE", "1"), ("STREEMU_TEST_DIR", "C:\\Users\\ana\\estado-de-teste"), ("STREEMU_TEST_INSIGNIA_PERFIL", null)], () =>
            {
                var p = AmbienteWeb.PastaDeDados(out var temporaria);
                var esperada = Path.Combine(Path.GetTempPath(), $"streemu-webview2-{Environment.ProcessId}");
                Exige(p == esperada && temporaria == esperada, $"STREEMU_NOSTATE=1 manda (pasta temporária por processo, apagável), veio {p}");
            });
            ComVariaveis([("STREEMU_NOSTATE", null), ("STREEMU_TEST_DIR", null), ("STREEMU_TEST_INSIGNIA_PERFIL", null)], () =>
            {
                var p = AmbienteWeb.PastaDeDados(out var temporaria);
                var esperada = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Streemu", "webview2");
                Exige(p == esperada && temporaria == null, $"sem variável a pasta é %LOCALAPPDATA%\\Streemu\\webview2, veio {p}");
            });
        });
        caso("web-ambiente-argumentos-congelados", () =>
        {
            // o exe antigo e o novo podem ficar vivos juntos (guarda da spec 046) e o CreateAsync falha com argumentos diferentes no mesmo UDF: mudar este texto exige versionar a pasta
            Exige(AmbienteWeb.ArgumentosDoNavegador == "--autoplay-policy=no-user-gesture-required", $"os argumentos do navegador mudaram: \"{AmbienteWeb.ArgumentosDoNavegador}\"");
            Exige(AmbienteWeb.NomeDaPasta == "webview2" && AmbienteWeb.Idioma == "pt-BR", "o nome da pasta do UDF e o idioma são os de sempre");
        });
        caso("web-ambiente-uma-so-tarefa", () =>
        {
            int criacoes = 0;
            string? pastaPedida = null;
            var espera = new TaskCompletionSource<CoreWebView2Environment>();
            try
            {
                ComVariaveis([("STREEMU_NOSTATE", null), ("STREEMU_TEST_DIR", "C:\\Users\\ana\\estado-de-teste"), ("STREEMU_TEST_INSIGNIA_PERFIL", null)], () =>
                {
                    AmbienteWeb.ReiniciarParaTeste(pasta => { criacoes++; pastaPedida = pasta; return criacoes == 1 ? espera.Task : new TaskCompletionSource<CoreWebView2Environment>().Task; });
                    var a = AmbienteWeb.ObterAsync();
                    var b = AmbienteWeb.ObterAsync();
                    Exige(ReferenceEquals(a, b), "duas chamadas deveriam dar a MESMA tarefa (um só ambiente)");
                    Exige(criacoes == 1, $"o ambiente deveria ser criado uma vez, foi {criacoes}");
                    Exige(pastaPedida == Path.Combine("C:\\Users\\ana\\estado-de-teste", "webview2"), $"a criação deveria usar a pasta única, usou {pastaPedida}");

                    // criação que falhou não fica guardada: a próxima chamada tenta de novo
                    espera.SetException(new InvalidOperationException("sem runtime"));
                    try { a.Wait(TimeSpan.FromSeconds(5)); } catch (AggregateException) { /* esperado */ }
                    var c = AmbienteWeb.ObterAsync();
                    Exige(criacoes == 2 && !ReferenceEquals(a, c), "depois de uma falha a próxima chamada deveria criar de novo");
                });

                // com a pasta temporária (STREEMU_NOSTATE=1), quando o último navegador sai o ambiente é esquecido e o próximo começa limpo
                int criacoes2 = 0;
                ComVariaveis([("STREEMU_NOSTATE", "1"), ("STREEMU_TEST_INSIGNIA_PERFIL", null)], () =>
                {
                    AmbienteWeb.ReiniciarParaTeste(_ => { criacoes2++; return new TaskCompletionSource<CoreWebView2Environment>().Task; });
                    var a = AmbienteWeb.ObterAsync();
                    AmbienteWeb.Reservar(); AmbienteWeb.Reservar();
                    AmbienteWeb.Liberar();
                    Exige(ReferenceEquals(a, AmbienteWeb.ObterAsync()) && criacoes2 == 1, "com outro navegador vivo o ambiente continua o mesmo");
                    AmbienteWeb.Liberar();
                    var b = AmbienteWeb.ObterAsync();
                    Exige(!ReferenceEquals(a, b) && criacoes2 == 2, "sem navegador vivo e com pasta temporária, o próximo pede um ambiente novo");
                });
            }
            finally { AmbienteWeb.ReiniciarParaTeste(); }
        });

        // ---- ServidorDeRecursos: o filtro (só a própria origem, só GET, CSP na página entregue)
        var servidor = new ServidorDeRecursos("teste.streemu.invalid", "motor/", c => c == "motor/a.js" ? [1, 2, 3] : null, _ => "text/javascript");
        caso("web-servidor-recusa-outra-origem-e-caminho", () =>
        {
            Exige(servidor.Origem == "https://teste.streemu.invalid", "a origem é o host de mentira");
            var ok = servidor.Decidir("GET", "https://teste.streemu.invalid/motor/a.js");
            Exige(ok is { Status: 200, Corpo.Length: 3 } && ok.Tipo == "text/javascript", "o arquivo que existe, na própria origem, deveria sair com 200");
            foreach (var (metodo, uri) in new[]
            {
                ("GET", "https://teste.streemu.invalid/motor/nao-existe.js"), // caminho que o servidor não tem
                ("GET", "https://teste.streemu.invalid/"),
                ("GET", "https://outro.streemu.invalid/motor/a.js"), // outra origem .invalid
                ("GET", "https://teste.streemu.invalid.example.com/motor/a.js"), // o host de mentira como prefixo de um host de verdade
                ("GET", "http://teste.streemu.invalid/motor/a.js"), // sem TLS é outra origem
                ("GET", "https://example.com/motor/a.js"),
                ("GET", "file:///C:/Users/ana/a.js"),
                ("POST", "https://teste.streemu.invalid/motor/a.js"), // só GET
                ("GET", "data:text/html,oi"),
            })
            {
                var r = servidor.Decidir(metodo, uri);
                Exige(r.Status == 404 && r.Corpo == null, $"{metodo} {uri} deveria dar 404, deu {r.Status}");
            }
            bool recusou = false;
            try { _ = new ServidorDeRecursos("teste.example.com", "motor/", _ => null, _ => ""); } catch (ArgumentException) { recusou = true; }
            Exige(recusou, "o servidor só aceita host .invalid (que nunca resolve na rede)");
        });
        caso("web-servidor-navegacao-so-na-origem-e-na-pagina-entregue", () =>
        {
            Exige(servidor.AceitaNavegacao("https://teste.streemu.invalid/motor/a.js", false) && servidor.AceitaNavegacao("https://teste.streemu.invalid/motor/a.js", true), "o endereço de mentira sempre vale");
            // a página que o app entrega por NavigateToString (data:text/html ou about:blank) vale só ANTES de entregue
            Exige(servidor.AceitaNavegacao("about:blank", false) && servidor.AceitaNavegacao("data:text/html;charset=utf-8,x", false), "antes da entrega a página do app deveria passar");
            Exige(!servidor.AceitaNavegacao("about:blank", true) && !servidor.AceitaNavegacao("data:text/html;charset=utf-8,x", true), "depois da entrega, about:blank e data: deveriam ser cancelados");
            foreach (var fora in new[] { "https://example.com/", "http://teste.streemu.invalid/", "https://teste.streemu.invalid.example.com/", "file:///C:/Users/ana/a.html", "javascript:alert(1)", "data:text/plain,x", "ms-browser-extension://x" })
                Exige(!servidor.AceitaNavegacao(fora, false) && !servidor.AceitaNavegacao(fora, true), $"{fora} deveria ser cancelada");
            Exige(servidor.AceitaOrigemDaMensagem("about:blank") && servidor.AceitaOrigemDaMensagem("https://teste.streemu.invalid/motor/a.js"), "mensagem da página entregue e da origem de mentira vale");
            Exige(!servidor.AceitaOrigemDaMensagem("https://example.com/") && !servidor.AceitaOrigemDaMensagem("https://teste.streemu.invalid.example.com/") && !servidor.AceitaOrigemDaMensagem(""), "mensagem de outra origem é ignorada");
        });
        caso("web-travas-navegacao-fecha-depois-da-pagina-do-app", () =>
        {
            var t = TravasDaWeb.ParaTeste(servidor);
            Exige(t.DeixaNavegar("about:blank"), "o about:blank inicial deveria passar");
            Exige(t.DeixaNavegar("about:blank"), "o about:blank inicial não fecha a trava (ainda passa)");
            Exige(!t.DeixaNavegar("https://example.com/"), "navegar para fora deveria ser cancelado");
            Exige(t.DeixaNavegar("data:text/html;charset=utf-8,x"), "a página que o app entrega deveria passar");
            Exige(!t.DeixaNavegar("data:text/html;charset=utf-8,y") && !t.DeixaNavegar("about:blank"), "depois da página do app, nova entrega e about:blank deveriam ser cancelados");
            Exige(t.DeixaNavegar("https://teste.streemu.invalid/motor/a.js"), "o endereço de mentira continua valendo");
            Exige(!TravasDaWeb.ParaTeste(servidor).DeixaNavegar("file:///C:/Users/ana/a.html"), "file: nunca passa");
        });
        caso("web-ambiente-esquece-quando-o-navegador-cai", () =>
        {
            int criacoes = 0;
            try
            {
                ComVariaveis([("STREEMU_NOSTATE", null), ("STREEMU_TEST_DIR", "C:\\Users\\ana\\estado-de-teste"), ("STREEMU_TEST_INSIGNIA_PERFIL", null)], () =>
                {
                    AmbienteWeb.ReiniciarParaTeste(_ => { criacoes++; return new TaskCompletionSource<CoreWebView2Environment>().Task; });
                    AmbienteWeb.Reservar();
                    var a = AmbienteWeb.ObterAsync();
                    AmbienteWeb.AoCairProcesso(CoreWebView2ProcessFailedKind.RenderProcessExited);
                    Exige(ReferenceEquals(a, AmbienteWeb.ObterAsync()), "queda só do renderizador não invalida o ambiente");
                    AmbienteWeb.AoCairProcesso(CoreWebView2ProcessFailedKind.BrowserProcessExited);
                    var b = AmbienteWeb.ObterAsync();
                    Exige(!ReferenceEquals(a, b) && criacoes == 2, "queda do processo do navegador deveria esquecer o ambiente");
                    AmbienteWeb.Esquecer();
                    Exige(!ReferenceEquals(b, AmbienteWeb.ObterAsync()) && criacoes == 3, "Esquecer (runtime atualizado) deveria recriar na próxima abertura");
                });
            }
            finally { AmbienteWeb.ReiniciarParaTeste(); }
        });
        caso("web-ambiente-queda-com-dois-navegadores", () =>
        {
            int criacoes = 0;
            try
            {
                ComVariaveis([("STREEMU_NOSTATE", null), ("STREEMU_TEST_DIR", "C:\\Users\\ana\\estado-de-teste"), ("STREEMU_TEST_INSIGNIA_PERFIL", null)], () =>
                {
                    AmbienteWeb.ReiniciarParaTeste(_ => { criacoes++; return new TaskCompletionSource<CoreWebView2Environment>().Task; });
                    AmbienteWeb.Reservar(); AmbienteWeb.Reservar();
                    var a = AmbienteWeb.ObterAsync();
                    AmbienteWeb.AoCairProcesso(CoreWebView2ProcessFailedKind.BrowserProcessExited);
                    Exige(ReferenceEquals(a, AmbienteWeb.ObterAsync()) && criacoes == 1, "com outro navegador vivo a primeira queda mantém o ambiente");
                    AmbienteWeb.Liberar();
                    AmbienteWeb.AoCairProcesso(CoreWebView2ProcessFailedKind.BrowserProcessExited);
                    Exige(!ReferenceEquals(a, AmbienteWeb.ObterAsync()) && criacoes == 2, "a segunda queda, com um só navegador, esquece o ambiente");
                });
            }
            finally { AmbienteWeb.ReiniciarParaTeste(); }
        });
        caso("web-ambiente-pasta-temporaria-nova-a-cada-geracao", () =>
        {
            var pastas = new List<string>();
            try
            {
                ComVariaveis([("STREEMU_NOSTATE", "1"), ("STREEMU_TEST_INSIGNIA_PERFIL", null)], () =>
                {
                    AmbienteWeb.ReiniciarParaTeste(p => { pastas.Add(p); return new TaskCompletionSource<CoreWebView2Environment>().Task; });
                    AmbienteWeb.Reservar();
                    _ = AmbienteWeb.ObterAsync();
                    AmbienteWeb.Liberar(); // o último saiu: a pasta 1 vai ser apagada em segundo plano
                    AmbienteWeb.Reservar();
                    _ = AmbienteWeb.ObterAsync();
                    AmbienteWeb.Liberar();
                    Exige(pastas.Count == 2 && pastas[0] != pastas[1], $"cada geração deveria ter a sua pasta, veio {string.Join(" | ", pastas)}");

                    // Esquecer com navegador vivo: a pasta velha fica de órfã e a próxima geração usa outra
                    AmbienteWeb.Reservar();
                    _ = AmbienteWeb.ObterAsync();
                    AmbienteWeb.Reservar();
                    AmbienteWeb.Esquecer();
                    _ = AmbienteWeb.ObterAsync();
                    Exige(pastas.Count == 4 && pastas[2] != pastas[3], "depois de Esquecer a geração nova usa pasta nova");
                    AmbienteWeb.Liberar(); AmbienteWeb.Liberar();
                });
            }
            finally { AmbienteWeb.ReiniciarParaTeste(); }
        });
        caso("web-servidor-csp-nas-tres-paginas", () =>
        {
            // as três páginas do app (insígnia, revelação e fichário) saem pelo mesmo servidor: cada uma com a política de conteúdo citando só o endereço de mentira
            const string origem = "https://insignia.streemu.invalid";
            foreach (var pagina in new[] { "motor/pagina.html", "motor/revelacao.html", "motor/fichario.html" })
            {
                var html = InsigniaInterativa.PaginaComEndereco(pagina);
                Exige(html.Contains("Content-Security-Policy"), $"{pagina}: a página deveria trazer a política de conteúdo");
                Exige(html.Contains("default-src 'none'") && html.Contains("connect-src 'none'"), $"{pagina}: a política continua sem rede");
                Exige(!html.Contains("'self'") && html.Contains(origem), $"{pagina}: a política deveria citar o endereço de mentira no lugar de 'self'");
                Exige(html.Contains($"<base href=\"{origem}/\">"), $"{pagina}: o <base> deveria apontar para o endereço de mentira");
                // a carta do motor Costura abre em qualquer uma das três; a folha dele não entra na página (só no shadow root da carta), porque usa classes com os mesmos nomes
                Exige(html.Contains($"{origem}/motor/motor-costura.js") && !html.Contains("motor-costura.css"), $"{pagina}: traz o motor Costura, sem a folha dele solta na página");
            }
        });

        // ---- PoliticaDeSuspensao
        caso("web-suspensao-so-depois-do-prazo", () =>
        {
            var alvo = new AlvoFalso(); var relogio = new RelogioFalso();
            using var politica = new PoliticaDeSuspensao(alvo, PoliticaDeSuspensao.EsperaPadrao, relogio.Agendar);
            Exige(PoliticaDeSuspensao.EsperaPadrao == TimeSpan.FromSeconds(5), "o prazo padrão é 5 s");
            Exige(alvo.Chamadas.Count == 0, "nada acontece antes de esconder");
            politica.AoEsconder();
            Exige(politica.Escondida && !politica.Suspensa && alvo.Chamadas.Count == 0 && relogio.Espera == TimeSpan.FromSeconds(5), "esconder só começa a contar 5 s");
            politica.AoEsconder();
            Exige(relogio.Agendamentos == 1, "esconder de novo com ela já escondida não reinicia a contagem");
            relogio.Dispara();
            Exige(politica.Suspensa && alvo.Chamadas.SequenceEqual(["memoria-baixa", "suspender"]), $"no prazo: memória baixa e suspender, veio {string.Join(",", alvo.Chamadas)}");
            politica.AoMostrar();
            Exige(!politica.Suspensa && !politica.Escondida && alvo.Chamadas.TakeLast(2).SequenceEqual(["retomar", "memoria-normal"]), $"ao voltar: retomar e memória normal, veio {string.Join(",", alvo.Chamadas)}");
        });
        caso("web-suspensao-volta-antes-do-prazo-cancela", () =>
        {
            var alvo = new AlvoFalso(); var relogio = new RelogioFalso();
            using var politica = new PoliticaDeSuspensao(alvo, null, relogio.Agendar);
            politica.AoEsconder();
            politica.AoMostrar();
            Exige(relogio.Cancelado, "voltar antes do prazo cancela o relógio");
            relogio.Dispara(); // um disparo atrasado não pode suspender uma página que já voltou
            Exige(alvo.Chamadas.Count == 0 && !politica.Suspensa, $"não deveria ter tocado no navegador, veio {string.Join(",", alvo.Chamadas)}");
            politica.AoMostrar();
            Exige(alvo.Chamadas.Count == 0, "mostrar sem estar escondida não faz nada");
        });
        caso("web-suspensao-volta-durante-a-suspensao-desfaz", () =>
        {
            var alvo = new AlvoFalso { Porta = new TaskCompletionSource<bool>() }; var relogio = new RelogioFalso();
            using var politica = new PoliticaDeSuspensao(alvo, null, relogio.Agendar);
            politica.AoEsconder();
            relogio.Dispara(); // TrySuspendAsync ainda pendente
            politica.AoMostrar();
            alvo.Porta.SetResult(true); // o navegador terminou de suspender depois de a página voltar
            Exige(!politica.Suspensa && alvo.Chamadas.TakeLast(2).SequenceEqual(["retomar", "memoria-normal"]), $"a suspensão tardia deveria ser desfeita, veio {string.Join(",", alvo.Chamadas)}");
        });
        caso("web-suspensao-recusada-ou-com-falha-nao-lanca", () =>
        {
            var recusa = new AlvoFalso { Resultado = false }; var relogio = new RelogioFalso();
            using (var p1 = new PoliticaDeSuspensao(recusa, null, relogio.Agendar))
            {
                p1.AoEsconder(); relogio.Dispara();
                Exige(!p1.Suspensa && recusa.Chamadas.SequenceEqual(["memoria-baixa", "suspender", "memoria-normal"]), $"suspensão recusada devolve a memória ao normal, veio {string.Join(",", recusa.Chamadas)}");
            }
            var quebrado = new AlvoFalso { Quebra = true }; var relogio2 = new RelogioFalso();
            using var p2 = new PoliticaDeSuspensao(quebrado, null, relogio2.Agendar);
            p2.AoEsconder(); relogio2.Dispara();
            Exige(!p2.Suspensa, "navegador que falha ao suspender não fica marcado como suspenso");
            p2.AoMostrar();
        });

        RegistrarCasca(caso);
    }

    // ---- a casca WebView2 (spec 048, F2): chave, queda de processo, teclas e o fallback sem janela. Nada abre navegador: o criador do ambiente é falso e o painel dono nunca é mostrado.
    static void RegistrarCasca(Action<string, Action> caso)
    {
        caso("web-casca-chave-variavel-e-conta", () =>
        {
            var tabela = new (string? Variavel, bool Conta, bool Esperado)[]
            {
                (null, false, false), (null, true, true), ("", true, true), ("web", false, true), ("WEB", false, true), ("web", true, true),
                ("winforms", true, false), ("winforms", false, false), (" WinForms ", true, false), ("outra", true, true), ("outra", false, false),
            };
            foreach (var (variavel, conta, esperado) in tabela)
                Exige(ChaveInterfaceWeb.Efetiva(variavel, conta) == esperado, $"STREEMU_UI={variavel ?? "(ausente)"} com a chave da conta {conta} deveria dar {esperado}");
            ComVariaveis([("STREEMU_UI", null)], () =>
            {
                int avisos = 0;
                void Ouvir() => avisos++;
                ChaveInterfaceWeb.Mudou += Ouvir;
                try
                {
                    ChaveInterfaceWeb.ReiniciarParaTeste(); avisos = 0;
                    Exige(!ChaveInterfaceWeb.Ligada, "sem variável e sem chave da conta, o padrão é o WinForms");
                    ChaveInterfaceWeb.DefinirDaConta(true);
                    Exige(ChaveInterfaceWeb.Ligada && ChaveInterfaceWeb.DaConta && avisos == 1, "a conta liberou: liga e avisa uma vez");
                    ChaveInterfaceWeb.DefinirDaConta(true);
                    Exige(avisos == 1, "o mesmo valor de novo não avisa");
                    Environment.SetEnvironmentVariable("STREEMU_UI", "winforms");
                    Exige(!ChaveInterfaceWeb.Ligada, "winforms força desligado mesmo com a chave da conta");
                    Environment.SetEnvironmentVariable("STREEMU_UI", null);
                    ChaveInterfaceWeb.Zerar();
                    Exige(ChaveInterfaceWeb.Ligada && !ChaveInterfaceWeb.DaConta && avisos == 1, "saiu, trocou de conta ou a leitura falhou: vale a lembrada");
                    ChaveInterfaceWeb.DefinirDaConta(false);
                    Exige(!ChaveInterfaceWeb.Ligada && !ChaveInterfaceWeb.Lembrada && avisos == 2, "não liberado: desliga na hora e apaga a lembrança");
                    ChaveInterfaceWeb.Zerar();
                    Exige(!ChaveInterfaceWeb.Ligada && avisos == 2, "sem nada lembrado, sair não liga nada");
                    Environment.SetEnvironmentVariable("STREEMU_UI", "web");
                    Exige(ChaveInterfaceWeb.Ligada, "web liga sem a chave da conta");
                }
                finally { Environment.SetEnvironmentVariable("STREEMU_UI", null); ChaveInterfaceWeb.ReiniciarParaTeste(); ChaveInterfaceWeb.Mudou -= Ouvir; }
            });
        });
        caso("web-casca-chave-lembrada-no-pc", () =>
        {
            // 2026-12-23: o PC lembra a última resposta do servidor. Combinações: variável x servidor (sim, não, sem resposta) x lembrada x PC desistido
            var pasta = Directory.CreateTempSubdirectory("streemu-chave-").FullName;
            var anterior = AppState.ArquivoParaTeste;
            try
            {
                AppState.ArquivoParaTeste = Path.Combine(pasta, "estado.json");
                ComVariaveis([("STREEMU_UI", null)], () =>
                {
                    foreach (var variavel in new string?[] { null, "web", "winforms" })
                        foreach (var lembrada in new[] { false, true })
                            foreach (var servidor in new bool?[] { null, false, true })
                                foreach (var desistiu in new[] { false, true })
                                {
                                    Environment.SetEnvironmentVariable("STREEMU_UI", variavel);
                                    ChaveInterfaceWeb.ReiniciarParaTeste(); FalhasDaCasca.ZerarParaTeste();
                                    var estado = new AppState { InterfaceWebLembrada = lembrada, InterfacePadraoAplicada = true }; // PC que já abriu uma vez na nova (4.13): vale o que ele lembra
                                    var soltar = ChaveInterfaceWeb.Ligar(estado, s => s.Save());
                                    if (desistiu) FalhasDaCasca.Carregar(FalhasDaCasca.ParaDesistir);
                                    if (servidor is { } sim) ChaveInterfaceWeb.DefinirDaConta(sim);
                                    else ChaveInterfaceWeb.Zerar();
                                    bool esperado = variavel == "web" || (variavel == null && (servidor ?? lembrada) && !desistiu);
                                    string qual = $"STREEMU_UI={variavel ?? "(ausente)"} lembrada {lembrada} servidor {servidor?.ToString() ?? "sem resposta"} desistiu {desistiu}";
                                    Exige(ChaveInterfaceWeb.Ligada == esperado, qual + $": deveria dar {esperado}");
                                    Exige(estado.InterfaceWebLembrada == (servidor ?? lembrada), qual + ": a lembrança só muda com resposta do servidor");
                                    soltar();
                                }
                    Environment.SetEnvironmentVariable("STREEMU_UI", null);

                    // grava no disco, e a abertura seguinte já vem ligada sem contar como a decisão do servidor
                    ChaveInterfaceWeb.ReiniciarParaTeste(); FalhasDaCasca.ZerarParaTeste();
                    var um = new AppState { InterfacePadraoAplicada = true };
                    var solta = ChaveInterfaceWeb.Ligar(um, s => s.Save());
                    Exige(!ChaveInterfaceWeb.Ligada, "PC sem nada lembrado: interface de sempre");
                    ChaveInterfaceWeb.DefinirDaConta(true);
                    ChaveInterfaceWeb.Zerar();
                    solta();
                    Exige(AppState.Load().InterfaceWebLembrada, "liberado grava no estado.json, e sair não apaga");
                    ChaveInterfaceWeb.ReiniciarParaTeste();
                    ChaveInterfaceWeb.DefinirParado(false);
                    var solta2 = ChaveInterfaceWeb.Ligar(AppState.Load(), s => s.Save());
                    Exige(ChaveInterfaceWeb.Ligada, "a abertura já vem na interface nova, antes de ler a conta");
                    ChaveInterfaceWeb.DefinirDaConta(false);
                    Exige(ChaveInterfaceWeb.Ligada && !ChaveInterfaceWeb.LigadaNaChave && !AppState.Load().InterfaceWebLembrada, "primeira leitura com o app ocupado diz não: a tela não troca no meio da live, e o disco já esquece");
                    ChaveInterfaceWeb.Zerar();
                    Exige(ChaveInterfaceWeb.Ligada, "sair ou trocar de conta na live também não troca a tela");
                    ChaveInterfaceWeb.DefinirParado(true);
                    Exige(!ChaveInterfaceWeb.Ligada, "a live acabou: o não vale");
                    ChaveInterfaceWeb.DefinirParado(false);
                    ChaveInterfaceWeb.DefinirDaConta(true);
                    Exige(!ChaveInterfaceWeb.Ligada, "no meio da sessão, na live, continua sem ligar");
                    ChaveInterfaceWeb.Zerar();
                    Exige(!ChaveInterfaceWeb.Ligada, "nem pela lembrança");
                    ChaveInterfaceWeb.DefinirParado(true);
                    Exige(ChaveInterfaceWeb.Ligada, "a live acabou: vale a lembrada");
                    solta2();

                    // lembrança desligada e app ocupado na abertura: a primeira resposta do servidor ainda decide como antes
                    ChaveInterfaceWeb.ReiniciarParaTeste();
                    ChaveInterfaceWeb.DefinirParado(false);
                    var solta3 = ChaveInterfaceWeb.Ligar(new AppState { InterfacePadraoAplicada = true }, s => s.Save());
                    Exige(!ChaveInterfaceWeb.Ligada, "nada lembrado");
                    ChaveInterfaceWeb.DefinirDaConta(true);
                    Exige(ChaveInterfaceWeb.Ligada, "ler a lembrança não é a decisão do servidor");
                    solta3();

                    // a pessoa desligou nas Configurações: a próxima abertura já vem na de sempre, esta sessão segue
                    ChaveInterfaceWeb.ReiniciarParaTeste();
                    ChaveInterfaceWeb.DefinirDaConta(true);
                    var escolha = new EscolhaDaInterface(_ => Task.FromResult(new Streemu.Net.ResultadoVisual(Streemu.Net.FalhaDoVisual.Nenhuma, InterfaceNova: new(false, false, true))), () => { }, () => { });
                    Exige(escolha.Escolher(false, reiniciar: false).GetAwaiter().GetResult() == null && ChaveInterfaceWeb.Ligada && !ChaveInterfaceWeb.Lembrada, "desligar esquece sem trocar a casca de agora");
                    ChaveInterfaceWeb.ReiniciarParaTeste();
                    ChaveInterfaceWeb.DefinirDaConta(true);
                    var cartaoVelho = new EscolhaDaInterface(_ => Task.FromResult(new Streemu.Net.ResultadoVisual(Streemu.Net.FalhaDoVisual.Nenhuma, InterfaceNova: new(false, true, true))), () => { }, () => { });
                    Exige(cartaoVelho.Escolher(false, reiniciar: false).GetAwaiter().GetResult() == null && ChaveInterfaceWeb.Lembrada && ChaveInterfaceWeb.InterfaceNova.Aceita, "aceitou em outro PC com o cartão aberto aqui: o aceite fica (4.11)");
                    // o PC do cartão velho de verdade: na de sempre, com o convite à vista
                    ChaveInterfaceWeb.ReiniciarParaTeste();
                    ChaveInterfaceWeb.DefinirDaConta(false, new(true, false, true));
                    var anotados = new List<(bool, bool)>();
                    (cartaoVelho with { Registrar = (nova, gravou) => anotados.Add((nova, gravou)) }).Escolher(false, reiniciar: false).GetAwaiter().GetResult();
                    Exige(anotados.SequenceEqual([(false, false)]) && !ChaveInterfaceWeb.Ligada && ChaveInterfaceWeb.InterfaceNova is { Aceita: true, Convite: false }, "a recusa que o servidor não gravou não conta como negou, e o convite não volta");
                });
            }
            finally { FalhasDaCasca.ZerarParaTeste(); ChaveInterfaceWeb.ReiniciarParaTeste(); AppState.ArquivoParaTeste = anterior; try { Directory.Delete(pasta, true); } catch { } }
        });
        caso("web-casca-instalacao-nova-comeca-na-interface-nova", () =>
        {
            // spec 053, 4.12: PC sem estado salvo abre na nova e aceita por quem nunca escolheu; quem já usava (4.13: abre uma vez na nova, sem aceitar por ele), recusou ou não tem o runtime segue o servidor
            var pasta = Directory.CreateTempSubdirectory("streemu-nova-").FullName;
            var anterior = AppState.ArquivoParaTeste;
            var telemetria = CascaWeb.Telemetria;
            var soltar = new List<Action>();
            string arquivo = Path.Combine(pasta, "estado.json");
            Streemu.Net.ResultadoVisual Conta(bool liberada, bool convite, bool escolheu) => new(Streemu.Net.FalhaDoVisual.Nenhuma, Itens: [], InterfaceWeb: liberada, InterfaceNova: new(convite, liberada, escolheu));
            AppState Abrir(bool runtime)
            {
                foreach (var s in soltar) s();
                soltar.Clear();
                ChaveInterfaceWeb.ReiniciarParaTeste(); FalhasDaCasca.ZerarParaTeste();
                var e = AppState.Load();
                soltar.Add(ChaveInterfaceWeb.Ligar(e, x => x.Save(), () => runtime));
                return e;
            }
            // o que o VisualDoPerfil faz com a leitura: só a resposta boa é aplicada
            (int Lidas, int Aceites, bool Aplicou) Entrar(Streemu.Net.ResultadoVisual antes, bool grava = true, bool mesmaConta = true)
            {
                int lidas = 0, aceites = 0;
                var r = InterfaceNovaPadrao.LerAsync(
                    () => { lidas++; return Task.FromResult(aceites > 0 && grava ? Conta(true, false, true) : antes); },
                    () => { aceites++; return Task.FromResult(new Streemu.Net.ResultadoVisual(grava ? Streemu.Net.FalhaDoVisual.Nenhuma : Streemu.Net.FalhaDoVisual.SemRede)); },
                    () => mesmaConta).GetAwaiter().GetResult();
                bool aplica = r.Ok && r.Itens != null && mesmaConta;
                if (aplica) ChaveInterfaceWeb.DefinirDaConta(r.InterfaceWeb, r.InterfaceNova);
                return (lidas, aceites, aplica);
            }
            void Zerado() { if (File.Exists(arquivo)) File.Delete(arquivo); }
            try
            {
                AppState.ArquivoParaTeste = arquivo;
                var eventos = new List<string>();
                CascaWeb.Telemetria = (t, d) => eventos.Add(t + d.ToJsonString());
                ComVariaveis([("STREEMU_UI", null)], () =>
                {
                    var e = Abrir(runtime: true);
                    Exige(ChaveInterfaceWeb.Ligada && e.InstalacaoNova, "instalação nova com o runtime: já abre na interface nova, antes da conta");
                    Exige(Abrir(runtime: true).InstalacaoNova && ChaveInterfaceWeb.Ligada, "fechou antes de entrar na conta: a segunda abertura continua sendo a primeira vez");
                    int apagou = 0;
                    void Ouvir() { if (!ChaveInterfaceWeb.Ligada) apagou++; }
                    ChaveInterfaceWeb.Mudou += Ouvir;
                    try
                    {
                        Exige(Entrar(Conta(false, true, false), grava: false) == (1, 1, false) && ChaveInterfaceWeb.Ligada && AppState.Load().InstalacaoNova, "o aceite não gravou: fica na nova e tenta depois");
                        Exige(Entrar(Conta(false, true, false), mesmaConta: false) == (1, 0, false), "saiu da conta no meio da leitura: não aceita por ela");
                        Exige(Entrar(Conta(false, true, false)) == (2, 1, true) && ChaveInterfaceWeb.Ligada && ChaveInterfaceWeb.InterfaceNova.Aceita && apagou == 0, "conta nova: aceita, relê e a casca não apaga no caminho");
                    }
                    finally { ChaveInterfaceWeb.Mudou -= Ouvir; }
                    Exige(eventos.SequenceEqual(["interface_escolha{\"acao\":\"padrao\",\"origem\":\"instalacao\",\"gravou\":false}", "interface_escolha{\"acao\":\"padrao\",\"origem\":\"instalacao\",\"gravou\":true}"]), "telemetria: " + string.Join("|", eventos));
                    Exige(!AppState.Load().InstalacaoNova && AppState.Load().InterfaceWebLembrada, "decidido: vira um PC como os outros, na interface nova");
                    Exige(Entrar(Conta(false, true, false)).Aceites == 0 && !ChaveInterfaceWeb.Ligada, "outra conta depois disso recebe o convite de sempre");

                    foreach (var (qual, conta) in new[] { ("recusou", Conta(false, false, true)), ("recusou antes da rodada", Conta(false, true, true)), ("sem convite", Conta(false, false, false)) })
                    {
                        Zerado(); Abrir(runtime: true);
                        Exige(Entrar(conta) == (1, 0, true) && !ChaveInterfaceWeb.Ligada && !AppState.Load().InstalacaoNova && !AppState.Load().InterfaceWebLembrada, qual + ": vale o que o servidor diz, e a próxima abertura não volta para a nova");
                    }

                    // as duas leituras juntas (Perfil e começo da sessão): a que leu antes do aceite não pode desligar a casca depois
                    Zerado(); Abrir(runtime: true);
                    bool aceita = false; int aceites = 0;
                    var porta = new TaskCompletionSource();
                    async Task Ler(bool primeira)
                    {
                        var r = await InterfaceNovaPadrao.LerAsync(
                            async () => { var antes = aceita ? Conta(true, false, true) : Conta(false, true, false); if (!primeira) await porta.Task; return antes; },
                            () => { aceites++; aceita = true; return Task.FromResult(Conta(false, false, true)); }, () => true);
                        ChaveInterfaceWeb.DefinirDaConta(r.InterfaceWeb, r.InterfaceNova);
                    }
                    var juntas = new[] { Ler(true), Ler(false) };
                    porta.SetResult();
                    Task.WhenAll(juntas).WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                    Exige(aceites == 1 && ChaveInterfaceWeb.Ligada, "duas leituras juntas: um aceite só, e a casca fica");

                    Zerado(); Abrir(runtime: false);
                    Exige(!ChaveInterfaceWeb.Ligada && Entrar(Conta(false, true, false)) == (1, 0, true) && !ChaveInterfaceWeb.Ligada, "sem o WebView2: a de sempre, com o convite que instala");

                    Zerado(); new AppState().Save(); Abrir(runtime: true);
                    Exige(!ChaveInterfaceWeb.InstalacaoNova && Entrar(Conta(false, true, false)).Aceites == 0 && !ChaveInterfaceWeb.Ligada, "quem já usava o app não é aceito por ela: vale o servidor");
                    File.WriteAllText(arquivo, "{ estragado"); var estragado = Abrir(runtime: true);
                    Exige(!ChaveInterfaceWeb.InstalacaoNova && !estragado.NasceuNaInterfaceNova, "arquivo que não abre não é instalação nova");

                    Zerado(); Environment.SetEnvironmentVariable("STREEMU_UI", "winforms"); Abrir(runtime: true);
                    Exige(!ChaveInterfaceWeb.Ligada && Entrar(Conta(false, true, false)).Aceites == 0, "STREEMU_UI=winforms vence e não aceita nada");
                });
            }
            finally { foreach (var s in soltar) s(); CascaWeb.Telemetria = telemetria; FalhasDaCasca.ZerarParaTeste(); ChaveInterfaceWeb.ReiniciarParaTeste(); AppState.ArquivoParaTeste = anterior; try { Directory.Delete(pasta, true); } catch { } }
        });
        caso("web-casca-pc-antigo-abre-na-interface-nova", () =>
        {
            // spec 053, 4.13: a interface nova é o padrão. O PC que já existia abre nela uma vez, antes de ler a conta; depois manda o servidor, e quem é novo não vê a opção de voltar
            var pasta = Directory.CreateTempSubdirectory("streemu-padrao-").FullName;
            var anterior = AppState.ArquivoParaTeste;
            var soltar = new List<Action>();
            string arquivo = Path.Combine(pasta, "estado.json");
            AppState Abrir(bool runtime = true)
            {
                foreach (var s in soltar) s();
                soltar.Clear();
                ChaveInterfaceWeb.ReiniciarParaTeste(); FalhasDaCasca.ZerarParaTeste();
                var e = AppState.Load();
                soltar.Add(ChaveInterfaceWeb.Ligar(e, x => x.Save(), () => runtime));
                return e;
            }
            void Antigo() { File.WriteAllText(arquivo, "{}"); } // estado.json de antes dos campos novos
            try
            {
                AppState.ArquivoParaTeste = arquivo;
                ComVariaveis([("STREEMU_UI", null)], () =>
                {
                    Antigo(); Abrir(runtime: false);
                    Exige(!ChaveInterfaceWeb.Ligada && !ChaveInterfaceWeb.PrimeiraAbertura && !AppState.Load().InterfacePadraoAplicada, "sem o WebView2 nada é marcado: vale quando o runtime existir");
                    // PC sem o runtime com a conta liberada já lembrada: instala o WebView2 e reinicia. O perfil nasce nesta abertura, então vale o prazo longo
                    new AppState { InterfaceWebLembrada = true }.Save(); Abrir(runtime: false);
                    Exige(!ChaveInterfaceWeb.PrimeiraAbertura, "ainda sem o runtime não há primeira abertura");
                    Abrir();
                    Exige(ChaveInterfaceWeb.Ligada && ChaveInterfaceWeb.PrimeiraAbertura, "com o runtime e a lembrança já ligada: prazo longo nesta abertura");
                    Abrir();
                    Exige(ChaveInterfaceWeb.Ligada && !ChaveInterfaceWeb.PrimeiraAbertura, "só nesta");
                    // abertura forçada com link de assistir: a primeira leitura diz não com o app ocupado, e a tela só troca quando parar
                    Antigo(); Abrir();
                    ChaveInterfaceWeb.DefinirParado(false);
                    ChaveInterfaceWeb.DefinirDaConta(false, new(false, false, true));
                    Exige(ChaveInterfaceWeb.Ligada, "aberta à força e ocupada: não troca no meio");
                    ChaveInterfaceWeb.DefinirParado(true);
                    Exige(!ChaveInterfaceWeb.Ligada, "parou: vai para a antiga");
                    Antigo();
                    var e = Abrir();
                    Exige(ChaveInterfaceWeb.Ligada && ChaveInterfaceWeb.PrimeiraAbertura && !ChaveInterfaceWeb.InstalacaoNova && !e.NasceuNaInterfaceNova, "PC antigo com o runtime: abre na nova, com o prazo longo, antes de ler a conta");
                    Exige(AppState.Load() is { InterfacePadraoAplicada: true, InterfaceWebLembrada: true }, "guardado no disco");
                    Abrir();
                    Exige(ChaveInterfaceWeb.Ligada && !ChaveInterfaceWeb.PrimeiraAbertura, "a segunda abertura é uma abertura como as outras, pela lembrança");
                    ChaveInterfaceWeb.DefinirDaConta(false, new(false, false, true));
                    Exige(!ChaveInterfaceWeb.Ligada, "o servidor disse não (escolheu a antiga depois do padrão): desliga");
                    for (int i = 0; i < 2; i++)
                    {
                        Abrir();
                        Exige(!ChaveInterfaceWeb.Ligada && !ChaveInterfaceWeb.PrimeiraAbertura, "e nenhuma abertura volta a forçar a nova");
                        ChaveInterfaceWeb.DefinirDaConta(false, new(false, false, true));
                        Exige(!ChaveInterfaceWeb.Ligada, "continua na antiga depois de ler a conta");
                    }
                    // escolheu a antiga num PC sem o runtime (nada aplicado ainda): quando o runtime aparecer, não é forçado
                    Antigo(); Abrir(runtime: false);
                    ChaveInterfaceWeb.DefinirDaConta(true, new(false, true));
                    var escolhe = new EscolhaDaInterface(_ => Task.FromResult(new Streemu.Net.ResultadoVisual(Streemu.Net.FalhaDoVisual.Nenhuma, InterfaceNova: new(false, false, true))), () => { }, () => { });
                    Exige(escolhe.Escolher(false, reiniciar: false).GetAwaiter().GetResult() == null && AppState.Load() is { InterfacePadraoAplicada: true, InterfaceWebLembrada: false }, "desligar marca o PC como já decidido");
                    Abrir();
                    Exige(!ChaveInterfaceWeb.Ligada, "a abertura seguinte fica na antiga");

                    // quem é novo não vê a opção na interface nova; quem já usava, quem escolheu e quem está na antiga veem
                    var liberada = new Streemu.Net.InterfaceNovaDaConta(false, true);
                    var escolheu = new Streemu.Net.InterfaceNovaDaConta(false, true, true);
                    File.Delete(arquivo);
                    var novo = Abrir(); novo.Save(); ChaveInterfaceWeb.DefinirDaConta(true, liberada);
                    Exige(AppState.Load() is { NasceuNaInterfaceNova: true, InstalacaoNova: false }, "nasceu na nova: o campo fica para sempre");
                    Exige(!ConviteInterfaceNova.OpcaoVisivel(liberada, nasceuNaNova: true, naAntiga: false), "quem é novo não sabe que existe uma antiga");
                    Exige(ConviteInterfaceNova.OpcaoVisivel(liberada, nasceuNaNova: true, naAntiga: true), "na antiga (falha, desistência, sem o runtime) a opção é o caminho de volta");
                    Exige(ConviteInterfaceNova.OpcaoVisivel(escolheu, nasceuNaNova: true, naAntiga: false), "quem já escolheu continua vendo");
                    Exige(ConviteInterfaceNova.OpcaoVisivel(liberada, nasceuNaNova: false, naAntiga: false), "quem já usava o app vê");
                    Exige(!ConviteInterfaceNova.OpcaoVisivel(default, nasceuNaNova: false, naAntiga: true), "sem resposta da conta não há onde gravar a escolha");

                    // PC sem o WebView2, conta liberada: o cartão que instala aparece; "Agora não" só adia neste PC
                    Exige(ConviteInterfaceNova.PodeConvidar(liberada, null, false, true, jaLigada: true, semRuntime: true), "liberada sem o runtime: oferece instalar, mesmo sem convite");
                    Exige(!ConviteInterfaceNova.PodeConvidar(liberada, null, false, true, jaLigada: true, semRuntime: true, adiada: true), "adiado neste PC: não volta agora");
                    Exige(!ConviteInterfaceNova.PodeConvidar(liberada, null, false, false, semRuntime: true), "nunca na live, filme ou transferência");
                    Exige(!ConviteInterfaceNova.PodeConvidar(new(false, false, true), null, false, true, semRuntime: true), "quem escolheu a antiga não é chamado");
                    Exige(!ConviteInterfaceNova.PodeConvidar(liberada, "winforms", false, true, semRuntime: true) && !ConviteInterfaceNova.PodeConvidar(liberada, null, true, true, semRuntime: true), "nem com STREEMU_UI ou PC desistido");
                    Exige(!ConviteInterfaceNova.PodeConvidar(liberada, null, false, true), "com o runtime, conta liberada não tem cartão");
                    Exige(ConviteInterfaceNova.Adiamento == TimeSpan.FromDays(7), "adia 7 dias");
                    var ate = DateTime.UtcNow + ConviteInterfaceNova.Adiamento;
                    new AppState { OfertaWebView2AdiadaAte = ate }.Save();
                    Exige(AppState.Load().OfertaWebView2AdiadaAte == ate, "a data do adiamento fica no estado.json");
                });
            }
            finally { foreach (var s in soltar) s(); FalhasDaCasca.ZerarParaTeste(); ChaveInterfaceWeb.ReiniciarParaTeste(); AppState.ArquivoParaTeste = anterior; try { Directory.Delete(pasta, true); } catch { } }
        });
        caso("web-casca-tres-falhas-seguidas-deixam-o-pc-na-winforms", () =>
        {
            // spec 053, 4.5: 3 falhas seguidas da casca neste PC e a chave da conta deixa de ligá-la; STREEMU_UI manda por cima
            foreach (var (variavel, conta, desistiu, esperado) in new (string?, bool, bool, bool)[]
                { (null, true, false, true), (null, true, true, false), (null, false, true, false), ("web", true, true, true), ("winforms", true, false, false), ("outra", true, true, false) })
                Exige(ChaveInterfaceWeb.Efetiva(variavel, conta, desistiu) == esperado, $"STREEMU_UI={variavel ?? "(ausente)"} conta {conta} PC desistiu {desistiu} deveria dar {esperado}");
            ComVariaveis([("STREEMU_UI", null)], () =>
            {
                int avisos = 0;
                void Ouvir() => avisos++;
                ChaveInterfaceWeb.Mudou += Ouvir;
                try
                {
                    FalhasDaCasca.ZerarParaTeste();
                    ChaveInterfaceWeb.DefinirDaConta(true); avisos = 0;
                    Exige(ChaveInterfaceWeb.Ligada && FalhasDaCasca.Seguidas == 0, "conta aceita e PC sem falhas: liga");
                    FalhasDaCasca.RegistrarFalha(); FalhasDaCasca.RegistrarFalha();
                    Exige(ChaveInterfaceWeb.Ligada && FalhasDaCasca.Seguidas == 2 && !FalhasDaCasca.PcDesistiu && avisos == 0, "duas falhas: ainda tenta");
                    FalhasDaCasca.RegistrarFalha();
                    Exige(!ChaveInterfaceWeb.Ligada && ChaveInterfaceWeb.DaConta && FalhasDaCasca.PcDesistiu && avisos == 1, "três seguidas: este PC fica na WinForms, a conta continua aceita, e a casca é avisada");
                    FalhasDaCasca.RegistrarFalha();
                    Exige(FalhasDaCasca.Seguidas == FalhasDaCasca.ParaDesistir && avisos == 1, "o contador não passa do teto");
                    Environment.SetEnvironmentVariable("STREEMU_UI", "web");
                    Exige(ChaveInterfaceWeb.Ligada, "STREEMU_UI=web continua vencendo");
                    Environment.SetEnvironmentVariable("STREEMU_UI", null);
                    FalhasDaCasca.Religar();
                    Exige(ChaveInterfaceWeb.Ligada && FalhasDaCasca.Seguidas == 0 && avisos == 2, "religar pelas Configurações zera e a casca volta a ser tentada");
                    FalhasDaCasca.RegistrarFalha(); FalhasDaCasca.RegistrarFalha();
                    FalhasDaCasca.AoFecharSessao(SessaoBoa());
                    FalhasDaCasca.RegistrarFalha(); FalhasDaCasca.RegistrarFalha();
                    Exige(ChaveInterfaceWeb.Ligada && FalhasDaCasca.Seguidas == 2, "uma sessão boa (abriu bem e fechou sem queda) zera: as falhas só contam seguidas");
                }
                finally { Environment.SetEnvironmentVariable("STREEMU_UI", null); FalhasDaCasca.ZerarParaTeste(); ChaveInterfaceWeb.ReiniciarParaTeste(); ChaveInterfaceWeb.Mudou -= Ouvir; }
            });
        });
        caso("web-convite-interface-nova-quando-aparece", () =>
        {
            // spec 053, 4.4 e 4.6: o cartão só com as três condições (convite sem escolha, PC que não desistiu, app parado; sem WebView2 muda o cartão, não esconde, 4.10), sem STREEMU_UI=winforms, depois da espera e uma vez por sessão
            var convite = new Streemu.Net.InterfaceNovaDaConta(true, false);
            var depois = ConviteInterfaceNova.Espera;
            Exige(ConviteInterfaceNova.Deve(convite, null, false, true, depois, false), "as três condições e a espera: aparece");
            Exige(!ConviteInterfaceNova.Deve(convite, null, false, true, depois - TimeSpan.FromMilliseconds(1), false), "antes da espera: não compete com a tela inicial");
            Exige(!ConviteInterfaceNova.Deve(convite, null, false, false, depois, false), "em live (ou assistindo, ou com pedido de live): não aparece");
            Exige(!ConviteInterfaceNova.Deve(convite, null, true, true, depois, false), "PC desistiu: não aparece");
            Exige(!ConviteInterfaceNova.Deve(default, null, false, true, depois, false), "sem convite: não aparece");
            Exige(ConviteInterfaceNova.Deve(new(true, false, true), null, false, true, depois, false), "recusou antes e o servidor convidou de novo (4.11): aparece");
            Exige(ConviteInterfaceNova.TextoDoConvite(new(true, false, true)) == ConviteInterfaceNova.TextoDeNovo && ConviteInterfaceNova.TextoDoConvite(convite) == ConviteInterfaceNova.Texto, "o texto de quem já viu o convite é outro");
            Exige(!ConviteInterfaceNova.Deve(new(true, true), null, false, true, depois, false), "já aceitou: não aparece");
            Exige(!ConviteInterfaceNova.Deve(convite, " WinForms ", false, true, depois, false), "STREEMU_UI=winforms: não aparece");
            Exige(!ConviteInterfaceNova.Deve(convite, null, false, true, depois, true), "já respondeu nesta sessão: não volta");
            Exige(!ConviteInterfaceNova.PodeConvidar(convite, null, false, false), "a live começou com o cartão aberto: ele deixa de valer e some");
            // a opção de Configurações: com convite, aceita ou escolhida, inclusive com o PC desistido (é o caminho de volta) e sem WebView2 (abre o cartão que instala)
            Exige(ConviteInterfaceNova.OpcaoVisivel(convite) && ConviteInterfaceNova.OpcaoVisivel(new(false, true)), "convidada ou aceita: a opção aparece");
            Exige(!ConviteInterfaceNova.OpcaoVisivel(default), "sem convite: some");
            Exige(ConviteInterfaceNova.OpcaoVisivel(new(false, false, true)), "recusou ou desligou (escolheu): a opção fica para religar");
            // fechar o cartão: só a pessoa fechando é recusa
            Exige(ConviteInterfaceNova.FecharEhRecusa(CloseReason.UserClosing, false, false), "X ou 'Agora não': recusa");
            Exige(!ConviteInterfaceNova.FecharEhRecusa(CloseReason.UserClosing, true, false), "o app saindo não é recusa");
            Exige(!ConviteInterfaceNova.FecharEhRecusa(CloseReason.FormOwnerClosing, false, false) && !ConviteInterfaceNova.FecharEhRecusa(CloseReason.ApplicationExitCall, false, false)
                && !ConviteInterfaceNova.FecharEhRecusa(CloseReason.WindowsShutDown, false, false), "fechar o app ou o Windows não é recusa");
            Exige(!ConviteInterfaceNova.FecharEhRecusa(CloseReason.UserClosing, false, true), "já escolheu (aceitou ou trocou pelas Configurações): fechar não grava recusa");
            // a espera de 4 s recomeça depois da live e quando a janela some
            var t0 = new DateTime(2026, 12, 17, 12, 0, 0);
            var marco = ConviteInterfaceNova.MarcoDaTelaInicial(null, true, true, t0);
            Exige(marco == t0 && ConviteInterfaceNova.MarcoDaTelaInicial(marco, true, true, t0.AddSeconds(9)) == t0, "parado à vista: o marco fica");
            Exige(ConviteInterfaceNova.MarcoDaTelaInicial(marco, true, false, t0.AddSeconds(9)) == null, "na live o marco zera");
            Exige(ConviteInterfaceNova.MarcoDaTelaInicial(null, true, true, t0.AddSeconds(60)) == t0.AddSeconds(60), "depois da live a espera começa de novo");
            Exige(ConviteInterfaceNova.MarcoDaTelaInicial(marco, false, true, t0.AddSeconds(9)) == null, "janela escondida: zera");
            Exige(!ConviteInterfaceNova.AntigaLigada(new(false, true), false) && ConviteInterfaceNova.AntigaLigada(new(false, true), true)
                && ConviteInterfaceNova.AntigaLigada(convite, false) && ConviteInterfaceNova.AntigaLigada(new(false, false, true), false), "\"Interface antiga\" é a escolha da conta e a desistência do PC");
            Exige(ConviteInterfaceNova.PedeInstalar(new(false, true), false, temRuntime: false), "conta liberada sem o WebView2: interruptor desligado e botão Instalar");
            Exige(!ConviteInterfaceNova.PedeInstalar(new(false, true), false, temRuntime: true) && !ConviteInterfaceNova.PedeInstalar(new(false, true), true, temRuntime: false)
                && !ConviteInterfaceNova.PedeInstalar(new(false, false, true), false, temRuntime: false), "com o runtime, PC desistido ou quem escolheu a antiga: sem o botão");
        });
        caso("web-convite-interface-nova-escolhas", () =>
        {
            // spec 053, 4.7: aceitar grava true, zera as falhas do PC e pede o reinício; "Agora não" (e fechar o cartão) grava false sem reiniciar; erro devolve o texto e não reinicia.
            // A chave interfaceWeb não muda até o reinício (a resposta do POST não a traz).
            try
            {
                FalhasDaCasca.ZerarParaTeste();
                ChaveInterfaceWeb.DefinirDaConta(false, new(true, false));
                var gravados = new List<bool>();
                int religados = 0, reinicios = 0;
                Streemu.Net.ResultadoVisual resposta = new(Streemu.Net.FalhaDoVisual.Nenhuma, InterfaceWeb: true, InterfaceNova: new(false, true));
                var escolha = new EscolhaDaInterface(nova => { gravados.Add(nova); return Task.FromResult(resposta); }, () => religados++, () => reinicios++);
                Exige(escolha.Escolher(true, reiniciar: true).GetAwaiter().GetResult() == null, "aceitar dá certo");
                Exige(gravados.SequenceEqual([true]) && religados == 1 && reinicios == 1, $"aceitar: POST true, Religar e reinício ({string.Join(",", gravados)}, {religados}, {reinicios})");
                Exige(!ChaveInterfaceWeb.DaConta && ChaveInterfaceWeb.InterfaceNova == new Streemu.Net.InterfaceNovaDaConta(false, true), "a cópia do convite segue o servidor e a chave da casca não liga antes do reinício");
                resposta = new(Streemu.Net.FalhaDoVisual.Nenhuma, InterfaceNova: new(false, false, true));
                Exige(escolha.Escolher(false, reiniciar: false).GetAwaiter().GetResult() == null && gravados.SequenceEqual([true, false]) && religados == 1 && reinicios == 1, "Agora não: POST false, sem Religar nem reinício");
                Exige(!ChaveInterfaceWeb.InterfaceNova.Convite && ConviteInterfaceNova.OpcaoVisivel(ChaveInterfaceWeb.InterfaceNova), "depois do Agora não o convite some, mas a opção de religar fica (escolheu)");
                resposta = new(Streemu.Net.FalhaDoVisual.Nenhuma, InterfaceNova: new(false, true, true));
                Exige(escolha.Escolher(true, reiniciar: true).GetAwaiter().GetResult() == null && religados == 2 && reinicios == 2, "religar depois do Agora não: POST true, Religar e reinício");
                resposta = new(Streemu.Net.FalhaDoVisual.SemRede, "Sem conexão. Tente de novo.");
                Exige(escolha.Escolher(true, reiniciar: true).GetAwaiter().GetResult() == "Sem conexão. Tente de novo." && religados == 2 && reinicios == 2, "erro: devolve o motivo e não reinicia");
                var quebra = new EscolhaDaInterface(_ => throw new HttpRequestException("x"), () => religados++, () => reinicios++);
                Exige(quebra.Escolher(true, reiniciar: true).GetAwaiter().GetResult() == EscolhaDaInterface.SemResposta && reinicios == 2, "exceção vira texto curto, sem reinício");
            }
            finally { FalhasDaCasca.ZerarParaTeste(); ChaveInterfaceWeb.ReiniciarParaTeste(); }
        });
        caso("web-convite-interface-nova-casca-nao-liga-na-live", () =>
        {
            // spec 053, 4.6: a casca não troca no meio da live. Aceitou e a live começou durante o POST: ligar espera parar. A releitura da conta diz não (ou a conta muda): desligar também espera.
            // Variável winforms e PC desistido não esperam.
            ComVariaveis([("STREEMU_UI", null)], () =>
            {
                int avisos = 0;
                void Ouvir() => avisos++;
                ChaveInterfaceWeb.Mudou += Ouvir;
                try
                {
                    FalhasDaCasca.ZerarParaTeste(); ChaveInterfaceWeb.Zerar(); ChaveInterfaceWeb.ZerarParadoParaTeste(); avisos = 0;
                    // abertura: a primeira leitura da conta decide como no #627, mesmo com o app ocupado (link de assistir, continuar assistindo)
                    ChaveInterfaceWeb.DefinirParado(false);
                    ChaveInterfaceWeb.Zerar();
                    Exige(!ChaveInterfaceWeb.Ligada, "antes da leitura: desligada");
                    ChaveInterfaceWeb.DefinirDaConta(true, new(false, true, true));
                    Exige(ChaveInterfaceWeb.Ligada && avisos == 1, "primeira leitura com o app ocupado: a casca entra na abertura");
                    // meio da sessão: desligou e religou com o app ocupado = adiado
                    ChaveInterfaceWeb.DefinirParado(true);
                    ChaveInterfaceWeb.DefinirDaConta(false);
                    Exige(!ChaveInterfaceWeb.Ligada && avisos == 2, "desligou");
                    ChaveInterfaceWeb.DefinirParado(false);
                    ChaveInterfaceWeb.DefinirDaConta(true, new(false, true, true));
                    Exige(!ChaveInterfaceWeb.Ligada && ChaveInterfaceWeb.DaConta && avisos == 2, "no meio da sessão, na live, a casca não liga nem avisa");
                    ChaveInterfaceWeb.DefinirParado(true);
                    Exige(ChaveInterfaceWeb.Ligada && avisos == 3, "a live acabou: liga e avisa uma vez");
                    ChaveInterfaceWeb.DefinirParado(false);
                    Exige(ChaveInterfaceWeb.Ligada, "já ligada: a live seguinte não a derruba");
                    ChaveInterfaceWeb.DefinirDaConta(false);
                    Exige(ChaveInterfaceWeb.Ligada && !ChaveInterfaceWeb.LigadaNaChave && avisos == 3, "não liberado no meio da live: a casca fica, sem avisar ninguém");
                    ChaveInterfaceWeb.DefinirDaConta(true);
                    ChaveInterfaceWeb.DefinirParado(true);
                    Exige(ChaveInterfaceWeb.Ligada && avisos == 3, "voltou a sim antes de parar: nada troca");
                    ChaveInterfaceWeb.DefinirParado(false);
                    ChaveInterfaceWeb.DefinirDaConta(false);
                    ChaveInterfaceWeb.DefinirParado(true);
                    Exige(!ChaveInterfaceWeb.Ligada && avisos == 4, "a live acabou: desliga e avisa uma vez");

                    // sair ou trocar de conta na live, sem nada lembrado (ex.: escolheu a antiga e a live recusou o reinício)
                    ChaveInterfaceWeb.DefinirDaConta(true);
                    ChaveInterfaceWeb.Esquecer();
                    ChaveInterfaceWeb.DefinirParado(false);
                    ChaveInterfaceWeb.Zerar();
                    Exige(ChaveInterfaceWeb.Ligada && !ChaveInterfaceWeb.LigadaNaChave && avisos == 5, "troca de conta na live: a tela espera");
                    ChaveInterfaceWeb.DefinirParado(true);
                    Exige(!ChaveInterfaceWeb.Ligada && avisos == 6, "parou: aplica");

                    ChaveInterfaceWeb.DefinirDaConta(true);
                    ChaveInterfaceWeb.DefinirParado(false);
                    for (int i = 0; i < FalhasDaCasca.ParaDesistir; i++) FalhasDaCasca.RegistrarFalha();
                    Exige(!ChaveInterfaceWeb.Ligada && avisos == 8, "PC desistido: sai na hora, mesmo na live");
                    ChaveInterfaceWeb.DefinirParado(true);
                    FalhasDaCasca.Religar();
                    ChaveInterfaceWeb.DefinirParado(false);
                    Exige(ChaveInterfaceWeb.Ligada, "religado com o app parado");
                    Environment.SetEnvironmentVariable("STREEMU_UI", "winforms");
                    Exige(!ChaveInterfaceWeb.Ligada, "STREEMU_UI=winforms vale na hora, mesmo na live");
                    Environment.SetEnvironmentVariable("STREEMU_UI", null);
                }
                finally { ChaveInterfaceWeb.Mudou -= Ouvir; ChaveInterfaceWeb.ReiniciarParaTeste(); FalhasDaCasca.ZerarParaTeste(); }
            });
        });
        caso("web-casca-prazo-maior-logo-depois-de-atualizar", () =>
        {
            Exige(CascaWeb.PrazoDaCriacao(false) == TimeSpan.FromSeconds(10) && CascaWeb.PrazoDaCriacao(true) == TimeSpan.FromSeconds(20), "10 s no normal, 20 s na abertura depois de atualizar");
            try
            {
                CascaWeb.ReiniciarParaTeste();
                using var painel = new Panel();
                using var comum = new CascaWeb(painel, () => "", () => 1, Color.Black);
                using var aposAtualizar = new CascaWeb(painel, () => "", () => 1, Color.Black, prazoLongo: true);
                using var prova = new CascaWeb(painel, () => "", () => 1, Color.Black, deProva: true);
                Exige(CascaWeb.LimiteDeCriacao == TimeSpan.FromSeconds(10) && comum.Prazo == TimeSpan.FromSeconds(10), "quem não pede o longo fica com 10 s");
                Exige(aposAtualizar.Prazo == TimeSpan.FromSeconds(20) && prova.Prazo == TimeSpan.FromSeconds(20), "20 s na primeira depois de atualizar e na tentativa nova");
                CascaWeb.LimiteDeCriacao = TimeSpan.FromMilliseconds(250);
                Exige(comum.Prazo == TimeSpan.FromMilliseconds(250) && aposAtualizar.Prazo == comum.Prazo && prova.Prazo == comum.Prazo, "o teste encurta todas");
            }
            finally { CascaWeb.ReiniciarParaTeste(); }
        });
        caso("web-casca-tentativas-na-mesma-sessao", () =>
        {
            var agora = TimeSpan.Zero;
            var t = new TentativasDaCasca(() => agora);
            Exige(!t.Devida && !t.ComecarManual(), "sem falha não há o que tentar");
            foreach (var motivo in new[] { MotivoDoFallbackWeb.RuntimeAusente, MotivoDoFallbackWeb.ProcessoCaiu, MotivoDoFallbackWeb.SemPronta })
            {
                t.Falhou(motivo);
                agora += TimeSpan.FromHours(1);
                Exige(!t.Devida && !t.ComecarManual(), $"{motivo} não se tenta de novo");
            }
            agora = TimeSpan.Zero;
            t.Falhou(MotivoDoFallbackWeb.CriarDemorou);
            agora = TimeSpan.FromSeconds(29);
            Exige(!t.Devida && !t.ComecarAutomatica(), "antes dos 30 s não");
            agora = TimeSpan.FromSeconds(30);
            Exige(t.Devida && t.Devida && t.Tentativa == 0, "esperar o momento servir não gasta a tentativa");
            agora = TimeSpan.FromHours(1);
            Exige(t.ComecarAutomatica() && t.EmCurso && t.Tentativa == 1 && !t.Devida && !t.ComecarManual(), "uma por vez");
            t.Descartar();
            Exige(!t.EmCurso && t.Tentativa == 0, "largada no meio (a live começou): devolvida");
            agora += TentativasDaCasca.EsperaDepoisDeLargar;
            Exige(t.ComecarAutomatica(), "e vale de novo depois da espera");
            t.Falhou(MotivoDoFallbackWeb.CriarFalhou);
            agora += TimeSpan.FromSeconds(299);
            Exige(!t.Devida, "a segunda só 5 min depois da falha");
            agora += TimeSpan.FromSeconds(1);
            Exige(t.ComecarAutomatica() && t.Tentativa == 2, "a segunda");
            t.Falhou(MotivoDoFallbackWeb.CriarDemorou);
            agora += TimeSpan.FromHours(3);
            Exige(!t.Devida, "duas sozinhas por sessão");
            Exige(t.ComecarManual() && t.Tentativa == 3, "o botão não conta nesse teto");
            t.Descartar();
            Exige(t.ComecarManual(), "e largada volta a valer");
            t.Recuperou();
            Exige(!t.EmCurso && !t.Devida && !t.ComecarManual(), "recuperada, acabou");
        });
        caso("web-casca-tentativa-largada-espera-30s", () =>
        {
            var agora = TimeSpan.Zero;
            var t = new TentativasDaCasca(() => agora);
            t.Falhou(MotivoDoFallbackWeb.CriarDemorou);
            for (int i = 0; i < 5; i++) // a condição oscila: nenhuma largada gasta o teto, e nenhuma sozinha sai antes dos 30 s
            {
                agora += TentativasDaCasca.EsperaDepoisDeLargar;
                Exige(t.ComecarAutomatica() && t.Tentativa == 1, $"volta {i}: passada a espera, vale e é a primeira");
                t.Descartar();
                Exige(!t.Devida && !t.ComecarAutomatica(), "recém-largada não recomeça");
                agora += TentativasDaCasca.EsperaDepoisDeLargar - TimeSpan.FromSeconds(1);
                Exige(!t.Devida, "aos 29 s ainda espera");
                agora -= TentativasDaCasca.EsperaDepoisDeLargar - TimeSpan.FromSeconds(1);
            }
            Exige(t.ComecarManual(), "o botão não espera");
        });
        caso("web-casca-tentativa-que-falha-segue-tentavel", () =>
        {
            // o motivo com que a tentativa acaba (até a queda do navegador dela) não entra na conta: o botão não pode virar enfeite
            var agora = TimeSpan.Zero;
            var t = new TentativasDaCasca(() => agora);
            t.Falhou(MotivoDoFallbackWeb.CriarDemorou);
            agora = TimeSpan.FromSeconds(30);
            Exige(t.ComecarAutomatica(), "a primeira sozinha");
            t.FalhouATentativa();
            Exige(!t.EmCurso && !t.Devida, "a próxima sozinha espera a vez");
            Exige(t.ComecarManual(), "o botão continua valendo");
            t.FalhouATentativa();
            agora += TentativasDaCasca.Esperas[1];
            Exige(t.ComecarAutomatica(), "a segunda sozinha");
            t.FalhouATentativa();
            agora += TimeSpan.FromHours(3);
            Exige(!t.Devida && !t.ComecarAutomatica(), "o teto de duas sozinhas continua");
            Exige(t.ComecarManual(), "e o botão também");
        });
        caso("web-casca-nota-de-queda-nao-manda-tentar-de-novo", () =>
        {
            Exige(AvisoDaCasca.Nota(MotivoDoFallbackWeb.ProcessoCaiu) == AvisoDaCasca.NotaCaiu, "queda de processo tem nota própria");
            Exige(AvisoDaCasca.NotaCaiu.Contains("Reabra") && !AvisoDaCasca.NotaCaiu.Contains("Tente") && !TentativasDaCasca.SeTenta(MotivoDoFallbackWeb.ProcessoCaiu), "manda reabrir, porque não há botão: " + AvisoDaCasca.NotaCaiu);
            foreach (var motivo in new[] { MotivoDoFallbackWeb.CriarFalhou, MotivoDoFallbackWeb.CriarDemorou })
                Exige(AvisoDaCasca.Nota(motivo) == AvisoDaCasca.NotaFalhou && TentativasDaCasca.SeTenta(motivo), $"{motivo}: a nota manda tentar de novo e o botão existe");
        });
        caso("web-casca-quedas-da-tentativa-ficam-na-sessao", () =>
        {
            try
            {
                FalhasDaCasca.ZerarParaTeste();
                FalhasDaCasca.RegistrarFalha();
                var tentativa = new EstadoDaCasca();
                Exige(tentativa.AoCair(CoreWebView2ProcessFailedKind.RenderProcessExited) == DecisaoDaQueda.Recarregar, "o renderizador caiu uma vez na tentativa");
                tentativa.PaginaRecarregada();
                var promovida = new EstadoDaCasca();
                promovida.RegistrarFalha(MotivoDoFallbackWeb.CriarDemorou);
                promovida.Recuperar(); promovida.Herdar(tentativa); promovida.RegistrarAberturaBoa();
                FalhasDaCasca.AoFecharSessao(promovida);
                Exige(promovida.Quedas == 1 && FalhasDaCasca.Seguidas == 1, "a queda da tentativa promovida conta: a sessão não fecha como sem queda");

                var largada = new EstadoDaCasca();
                largada.RegistrarAberturaBoa();
                largada.AnotarQuedaEmTentativa();
                FalhasDaCasca.AoFecharSessao(largada);
                Exige(largada.Quedas == 0 && FalhasDaCasca.Seguidas == 1, "tentativa largada com queda: não soma quedas, mas a sessão não fecha como boa");
            }
            finally { FalhasDaCasca.ZerarParaTeste(); ChaveInterfaceWeb.ReiniciarParaTeste(); }
        });
        caso("web-casca-tentativa-com-a-segunda-queda-nao-promove", () =>
        {
            var sessao = new EstadoDaCasca();
            Exige(!sessao.FicariaPegajoso(0) && !sessao.FicariaPegajoso(1) && sessao.FicariaPegajoso(2), "sem queda na sessão, uma na tentativa ainda promove");
            sessao.AoCair(CoreWebView2ProcessFailedKind.RenderProcessExited);
            Exige(!sessao.Pegajoso && !sessao.FicariaPegajoso(0) && sessao.FicariaPegajoso(1), "com uma na sessão, a queda da tentativa é a segunda: não promove");
            sessao.PaginaRecarregada();
            sessao.AoCair(CoreWebView2ProcessFailedKind.RenderProcessExited);
            Exige(sessao.Pegajoso && sessao.FicariaPegajoso(0), "com duas, pegajosa");
        });
        caso("web-casca-falta-do-runtime-nao-confirmada-vira-criar-falhou", () =>
        {
            try
            {
                FalhasDaCasca.ZerarParaTeste();
                var limpa = new EstadoDaCasca();
                Exige(!limpa.FaltaNaoSeConfirmou() && limpa.Fallback == null, "sem falha, nada muda");
                foreach (var motivo in Enum.GetValues<MotivoDoFallbackWeb>().Where(m => m != MotivoDoFallbackWeb.RuntimeAusente))
                {
                    var outra = new EstadoDaCasca();
                    outra.RegistrarFalha(motivo);
                    Exige(!outra.FaltaNaoSeConfirmou() && outra.Fallback == motivo, $"{motivo}: continua");
                }
                var sessao = new EstadoDaCasca();
                sessao.RegistrarFalha(MotivoDoFallbackWeb.RuntimeAusente);
                Exige(!TentativasDaCasca.SeTenta(sessao.Fallback), "a falta do runtime sozinha não é tentada de novo");
                Exige(sessao.FaltaNaoSeConfirmou() && sessao.Fallback == MotivoDoFallbackWeb.CriarFalhou && TentativasDaCasca.SeTenta(sessao.Fallback) && !sessao.PodeAbrir, "vira criação que falhou: a recuperação tenta");
                Exige(!sessao.FaltaNaoSeConfirmou() && FalhasDaCasca.Seguidas == 0, $"uma vez só, e o contador do PC não anda ({FalhasDaCasca.Seguidas})");
                sessao.Recuperar();
                Exige(sessao.Fallback == null && sessao.PodeAbrir, "recuperada");
            }
            finally { FalhasDaCasca.ZerarParaTeste(); }
        });
        caso("web-casca-recuperada-fecha-como-sessao-boa", () =>
        {
            try
            {
                FalhasDaCasca.ZerarParaTeste();
                var sessao = new EstadoDaCasca();
                sessao.RegistrarFalha(MotivoDoFallbackWeb.CriarDemorou);
                if (sessao.ContarNoPc()) FalhasDaCasca.RegistrarFalha();
                sessao.Recuperar();
                Exige(sessao.Fallback == null && sessao.PodeAbrir && sessao.PodeEntrar(true), "a casca volta a poder entrar na hora");
                sessao.RegistrarAberturaBoa();
                Exige(FalhasDaCasca.Seguidas == 1 && !sessao.ContarNoPc(), "a sessão soma uma só, mesmo se falhar de novo");
                FalhasDaCasca.AoFecharSessao(sessao);
                Exige(FalhasDaCasca.Seguidas == 0, "recuperada e sem queda: fecha como boa e zera");

                foreach (var motivo in new[] { MotivoDoFallbackWeb.RuntimeAusente, MotivoDoFallbackWeb.ProcessoCaiu })
                {
                    var outra = new EstadoDaCasca();
                    outra.RegistrarFalha(motivo);
                    outra.Recuperar();
                    Exige(outra.Fallback == motivo, $"{motivo} não se apaga com tentativa nova");
                }
                var caiu = new EstadoDaCasca();
                caiu.AoCair(CoreWebView2ProcessFailedKind.BrowserProcessExited);
                caiu.RegistrarFalha(MotivoDoFallbackWeb.CriarFalhou);
                FalhasDaCasca.RegistrarFalha();
                caiu.Recuperar(); caiu.RegistrarAberturaBoa();
                FalhasDaCasca.AoFecharSessao(caiu);
                Exige(FalhasDaCasca.Seguidas == 1, "com queda de processo na sessão não zera");
            }
            finally { FalhasDaCasca.ZerarParaTeste(); ChaveInterfaceWeb.ReiniciarParaTeste(); }
        });
        caso("web-casca-tentativa-nova-que-falha-nao-soma", () =>
        {
            try
            {
                CascaWeb.ReiniciarParaTeste();
                var eventos = new List<string>();
                CascaWeb.Telemetria = (tipo, d) => eventos.Add(tipo + " " + d.ToJsonString());
                AmbienteWeb.ReiniciarParaTeste(_ => throw new InvalidOperationException("falha de teste"));
                for (int i = 0; i < 2; i++)
                {
                    using var painel = new Panel();
                    using var prova = new CascaWeb(painel, () => "", () => 1, Color.Black, deProva: true);
                    Exige(prova.EmProva && !Esperar(() => prova.IniciarAsync()) && !prova.Promover(painel), "a tentativa nova falha e não é promovida");
                }
                Exige(FalhasDaCasca.Seguidas == 0 && CascaWeb.Sessao.Fallback == null, "tentativa nova não soma no PC nem mexe no estado da sessão");
                Exige(eventos.SequenceEqual(["interface_web_fallback {\"motivo\":\"criar_falhou\",\"quedas\":0,\"superficie\":\"casca\"}"]), "um sinal por motivo, da casca das telas: " + string.Join(" | ", eventos));
            }
            finally { CascaWeb.ReiniciarParaTeste(); AmbienteWeb.ReiniciarParaTeste(); }
        });
        caso("web-casca-motivo-de-estar-na-antiga", () =>
        {
            var sem = default(Streemu.Net.InterfaceNovaDaConta);
            var convidada = new Streemu.Net.InterfaceNovaDaConta(true, false);
            var aceita = new Streemu.Net.InterfaceNovaDaConta(false, true, true);
            var recusou = new Streemu.Net.InterfaceNovaDaConta(false, false, true);
            static string M(Streemu.Net.InterfaceNovaDaConta conta, string? variavel = null, bool desistiu = false, MotivoDoFallbackWeb? falha = null, bool ligada = false, bool semRuntime = false, bool respondeu = true) =>
                InterfaceNovaEventos.MotivoDaAntiga(variavel, desistiu, falha, ligada, semRuntime, conta, respondeu);
            var casos = new (string Esperado, string Veio, string Nome)[]
            {
                ("variavel", M(recusou, " WinForms ", true, MotivoDoFallbackWeb.CriarDemorou, semRuntime: true), "a variável vence tudo"),
                ("pc_desistiu", M(recusou, desistiu: true, falha: MotivoDoFallbackWeb.CriarDemorou, semRuntime: true), "depois o PC desistido"),
                ("nao_quis", M(recusou, falha: MotivoDoFallbackWeb.CriarFalhou), "recusou vence a falha"),
                ("nao_quis", M(recusou, semRuntime: true), "recusou num PC sem o runtime"),
                ("recusou_antes", M(new(true, false, true)), "recusou antes e foi convidada de novo"),
                ("recusou_antes", M(new(true, false, true), semRuntime: true), "o mesmo num PC sem o runtime"),
                ("sem_runtime", M(aceita, ligada: true, semRuntime: true), "aceita sem o runtime"),
                ("sem_runtime", M(convidada, semRuntime: true), "convidada sem o runtime"),
                ("sem_runtime", M(new(false, true), semRuntime: true), "liberada pelo padrão, sem escolha gravada, sem o runtime"),
                ("sem_runtime", M(sem, ligada: true, falha: MotivoDoFallbackWeb.RuntimeAusente), "a casca achou o runtime ausente"),
                ("falhou", M(aceita, ligada: true, falha: MotivoDoFallbackWeb.CriarDemorou), "não abriu"),
                ("falhou", M(aceita, ligada: true, falha: MotivoDoFallbackWeb.ProcessoCaiu), "caiu"),
                ("abrindo", M(aceita, ligada: true), "ligada e ainda não de pé"),
                ("abrindo", M(sem, ligada: true, respondeu: false), "lembrada no PC, sem resposta ainda"),
                ("nao_respondeu", M(convidada), "convite pendente"),
                ("sem_convite", M(sem), "o servidor respondeu sem convite"),
                ("sem_convite", M(sem, semRuntime: true), "sem convite o runtime não é o motivo"),
                ("sem_resposta", M(sem, respondeu: false), "conta não lida"),
                ("abrindo", M(recusou, "web", desistiu: true), "com STREEMU_UI=web a escolha e a desistência não contam"),
            };
            foreach (var (esperado, veio, nome) in casos) Exige(veio == esperado, $"{nome}: esperado {esperado}, veio {veio}");
            ComVariaveis([("STREEMU_UI", "winforms")], () =>
                Exige((string?)Streemu.Telemetria.WebCusto.Bloco()["motivo_antiga"] == "variavel", "o bloco web leva o motivo quando a interface é a antiga: " + Streemu.Telemetria.WebCusto.Bloco().ToJsonString()));
        });
        caso("web-convite-interface-escolha-na-telemetria", () =>
        {
            Exige(InterfaceNovaEventos.Escolha(true, peloConvite: true, gravou: true).ToJsonString() == "{\"acao\":\"aceitou\",\"origem\":\"convite\",\"gravou\":true}", "aceitou no convite");
            Exige(InterfaceNovaEventos.Escolha(false, peloConvite: true, gravou: true, jaTinhaEscolhido: true).ToJsonString() == "{\"acao\":\"recusou\",\"origem\":\"convite\",\"gravou\":true,\"de_novo\":true}", "recusou de novo");
            Exige(!InterfaceNovaEventos.Escolha(true, peloConvite: false, gravou: true, jaTinhaEscolhido: true).ContainsKey("de_novo"), "em Sistema não leva de_novo");
            Exige(InterfaceNovaEventos.Escolha(false, peloConvite: true, gravou: false).ToJsonString() == "{\"acao\":\"recusou\",\"origem\":\"convite\",\"gravou\":false}", "recusou no convite");
            Exige(InterfaceNovaEventos.Escolha(true, peloConvite: false, gravou: true).ToJsonString() == "{\"acao\":\"ligou\",\"origem\":\"sistema\",\"gravou\":true}", "ligou em Sistema");
            Exige(InterfaceNovaEventos.Escolha(false, peloConvite: false, gravou: true).ToJsonString() == "{\"acao\":\"desligou\",\"origem\":\"sistema\",\"gravou\":true}", "desligou em Sistema");
            Exige(InterfaceNovaEventos.Recuperada(false, 1, 1234.6).ToJsonString() == "{\"como\":\"automatica\",\"tentativa\":1,\"ms\":1234}" && (string?)InterfaceNovaEventos.Recuperada(true, 2, 5)["como"] == "botao", "a recuperação");
            try
            {
                FalhasDaCasca.ZerarParaTeste();
                var anotados = new List<(bool Nova, bool Gravou)>();
                Streemu.Net.ResultadoVisual resposta = new(Streemu.Net.FalhaDoVisual.Nenhuma, InterfaceNova: new(false, true, true));
                int reinicios = 0, anotadosNoReinicio = 0;
                var escolha = new EscolhaDaInterface(_ => Task.FromResult(resposta), () => { }, () => { reinicios++; anotadosNoReinicio = anotados.Count; }, (nova, gravou) => anotados.Add((nova, gravou)));
                escolha.Escolher(true, reiniciar: true).GetAwaiter().GetResult();
                resposta = new(Streemu.Net.FalhaDoVisual.SemRede, "Sem conexão.");
                escolha.Escolher(false, reiniciar: true).GetAwaiter().GetResult();
                new EscolhaDaInterface(_ => throw new HttpRequestException("x"), () => { }, () => { }, (nova, gravou) => anotados.Add((nova, gravou))).Escolher(true, reiniciar: false).GetAwaiter().GetResult();
                Exige(anotados.SequenceEqual([(true, true), (false, false), (true, false)]), "uma anotação por escolha, com o que o servidor disse: " + string.Join(",", anotados));
                Exige(reinicios == 1 && anotadosNoReinicio == 1, "anota antes de reiniciar");
                var quebrada = new EscolhaDaInterface(_ => Task.FromResult(new Streemu.Net.ResultadoVisual(Streemu.Net.FalhaDoVisual.Nenhuma, InterfaceNova: new(false, true, true))), () => { }, () => { }, (_, _) => throw new InvalidOperationException());
                Exige(quebrada.Escolher(true, reiniciar: false).GetAwaiter().GetResult() == null, "telemetria que quebra não muda a escolha");
                Exige(ChaveInterfaceWeb.QueridaNaConta == false, "sem chave nem lembrança a pessoa não tem a interface nova");
                ChaveInterfaceWeb.DefinirDaConta(true, new(false, true, true));
                for (int i = 0; i < FalhasDaCasca.ParaDesistir; i++) FalhasDaCasca.RegistrarFalha();
                ComVariaveis([("STREEMU_UI", null)], () =>
                {
                    Exige(ChaveInterfaceWeb.QueridaNaConta && !ChaveInterfaceWeb.LigadaNaChave, "PC desistido: a pessoa ainda quer, o PC é que não abre");
                    ChaveInterfaceWeb.DefinirConvite(new(false, false, true));
                    Exige(!ChaveInterfaceWeb.QueridaNaConta, "desligou nas Configurações: não quer");
                });
                Exige(AvisoDaCasca.Texto(MotivoDoFallbackWeb.CriarDemorou, false).StartsWith("A interface nova não abriu e voltei para a antiga.") && AvisoDaCasca.Texto(MotivoDoFallbackWeb.CriarDemorou, true).Contains("3 vezes"), "o texto do aviso diz o que houve e o que fazer");
            }
            finally { FalhasDaCasca.ZerarParaTeste(); ChaveInterfaceWeb.ReiniciarParaTeste(); }
        });
        caso("web-casca-falha-da-casca-conta-e-a-da-barra-nao", () =>
        {
            try
            {
                CascaWeb.ReiniciarParaTeste();
                var eventos = new List<string>();
                CascaWeb.Telemetria = (t, d) => eventos.Add(d.ToJsonString());
                ComVariaveis([("STREEMU_TEST_SEM_WEBVIEW2", "1")], () =>
                {
                    using var painel = new Panel();
                    using var casca = new CascaWeb(painel, () => "", () => 1, Color.Black);
                    Exige(!Esperar(() => casca.IniciarAsync()) && FalhasDaCasca.Seguidas == 0, "sem o runtime a falha NÃO conta: AmbienteWeb.Disponivel() decide a cada abertura");
                });
                ComVariaveis([("STREEMU_TEST_SEM_WEBVIEW2", null)], () =>
                {
                    AmbienteWeb.ReiniciarParaTeste(_ => Task.FromException<CoreWebView2Environment>(new InvalidOperationException("falha de teste")));
                    using var painel = new Panel();
                    using (var barra = new CascaWeb(painel, () => "", () => 1, Color.Black, estadoProprio: new EstadoDaCasca()))
                        Exige(!Esperar(() => barra.IniciarAsync()) && FalhasDaCasca.Seguidas == 0, "a barra tem fallback próprio e não entra na conta do PC");
                    eventos.Clear();
                    for (int i = 1; i <= 3; i++)
                    {
                        CascaWeb.ReiniciarParaTeste(); // sessão nova a cada abertura (o contador do PC vem de FalhasDaCasca, que o ReiniciarParaTeste zera: refaz o número)
                        for (int j = 1; j < i; j++) FalhasDaCasca.RegistrarFalha();
                        CascaWeb.Telemetria = (t, d) => eventos.Add(d.ToJsonString());
                        using var casca = new CascaWeb(painel, () => "", () => 1, Color.Black);
                        Exige(!Esperar(() => casca.IniciarAsync()) && FalhasDaCasca.Seguidas == i, $"criar_falhou conta uma seguida (esperava {i}, veio {FalhasDaCasca.Seguidas})");
                    }
                    Exige(FalhasDaCasca.PcDesistiu, "a terceira fecha");
                });
                Exige(eventos.Count == 3 && eventos.Take(2).All(e => !e.Contains("pc_desistiu")) && eventos[2] == "{\"motivo\":\"criar_falhou\",\"quedas\":0,\"superficie\":\"casca\",\"pc_desistiu\":true}",
                    "a telemetria só leva pc_desistiu na falha que fechou as 3: " + string.Join(";", eventos));
            }
            finally { CascaWeb.ReiniciarParaTeste(); AmbienteWeb.ReiniciarParaTeste(); ChaveInterfaceWeb.ReiniciarParaTeste(); }
        });
        caso("web-casca-falhas-seguidas-persistem-no-estado", () =>
        {
            // spec 053, 4.5: o contador vive no estado.json (aqui um arquivo de teste: nunca o estado real) e sobrevive à reabertura; só um número no disco
            var pasta = Path.Combine(Path.GetTempPath(), "streemu-falhas-casca-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(pasta);
            var anterior = AppState.ArquivoParaTeste;
            try
            {
                AppState.ArquivoParaTeste = Path.Combine(pasta, "estado.json");
                FalhasDaCasca.ZerarParaTeste();
                var estado = new AppState();
                var soltar = FalhasDaCasca.Ligar(estado, s => s.Save());
                FalhasDaCasca.RegistrarFalha(); FalhasDaCasca.RegistrarFalha();
                Exige(AppState.Load().CascaFalhasSeguidas == 2, "duas falhas gravadas no estado");
                var json = File.ReadAllText(AppState.ArquivoParaTeste);
                Exige(json.Contains("\"CascaFalhasSeguidas\": 2"), "o número vai ao arquivo: " + json);
                soltar();
                // outra execução: carrega o que está no disco, completa 3 e o PC desiste
                FalhasDaCasca.ZerarParaTeste();
                var reaberto = AppState.Load();
                var soltar2 = FalhasDaCasca.Ligar(reaberto, s => s.Save());
                Exige(FalhasDaCasca.Seguidas == 2 && !FalhasDaCasca.PcDesistiu, "a nova execução começa com 2");
                FalhasDaCasca.RegistrarFalha();
                Exige(FalhasDaCasca.PcDesistiu && AppState.Load().CascaFalhasSeguidas == 3, "a terceira, na outra execução, fecha a conta e fica gravada");
                soltar2();
                // uma terceira execução: ainda desistida; abrir bem zera no disco
                FalhasDaCasca.ZerarParaTeste();
                var terceira = AppState.Load();
                var soltar3 = FalhasDaCasca.Ligar(terceira, s => s.Save());
                Exige(FalhasDaCasca.PcDesistiu, "a desistência vale entre aberturas");
                FalhasDaCasca.Religar();
                Exige(!FalhasDaCasca.PcDesistiu && AppState.Load().CascaFalhasSeguidas == 0, "religar zera no disco");
                FalhasDaCasca.RegistrarFalha(); FalhasDaCasca.AoFecharSessao(SessaoBoa());
                Exige(AppState.Load().CascaFalhasSeguidas == 0, "sessão boa zera no disco");
                soltar3();
                FalhasDaCasca.RegistrarFalha();
                Exige(AppState.Load().CascaFalhasSeguidas == 0, "depois de soltar, o contador não grava mais");
                // arquivo torto: valor fora da faixa vira o limite, nunca lança
                FalhasDaCasca.Carregar(-5); Exige(FalhasDaCasca.Seguidas == 0, "negativo vira 0");
                FalhasDaCasca.Carregar(99); Exige(FalhasDaCasca.PcDesistiu && FalhasDaCasca.Seguidas == FalhasDaCasca.ParaDesistir, "absurdo vira o teto");
            }
            // primeiro solta os ouvintes (ZerarParaTeste), depois devolve o arquivo: um Exige que falhou no meio não pode deixar um Ligar gravando no estado real
            finally { FalhasDaCasca.ZerarParaTeste(); AppState.ArquivoParaTeste = anterior; ChaveInterfaceWeb.ReiniciarParaTeste(); try { Directory.Delete(pasta, true); } catch { } }
        });
        caso("web-casca-sessao-que-cai-soma-uma-e-sessao-boa-zera", () =>
        {
            // decisão de 2026-12-17: zera no FIM de uma sessão sem queda nem fallback, não ao abrir bem; sessão que caiu soma 1, mesmo tendo aberto bem antes
            var sessaoQueCai = new EstadoDaCasca();
            Exige(sessaoQueCai.ContarNoPc() && !sessaoQueCai.ContarNoPc(), "uma sessão conta uma vez só (duas quedas de navegador na mesma sessão não somam duas)");
            try
            {
                FalhasDaCasca.ZerarParaTeste();
                var aberta = new EstadoDaCasca(); aberta.RegistrarAberturaBoa();
                FalhasDaCasca.AoFecharSessao(aberta);
                Exige(FalhasDaCasca.Seguidas == 0, "sessão boa sem nada para zerar fica em 0");
                FalhasDaCasca.RegistrarFalha(); FalhasDaCasca.RegistrarFalha();
                // abre bem + cai = soma, e o fechamento não zera
                var cai = new EstadoDaCasca(); cai.RegistrarAberturaBoa();
                Exige(cai.AoCair(CoreWebView2ProcessFailedKind.BrowserProcessExited) == DecisaoDaQueda.Fallback, "o navegador caiu depois de abrir bem");
                cai.RegistrarFalha(MotivoDoFallbackWeb.ProcessoCaiu);
                if (cai.ContarNoPc()) FalhasDaCasca.RegistrarFalha();
                FalhasDaCasca.AoFecharSessao(cai);
                Exige(FalhasDaCasca.Seguidas == 3 && FalhasDaCasca.PcDesistiu, "abre bem + cai soma (2 + 1 = 3) e fechar a sessão não zera");
                // recarregou uma queda do renderizador sem fallback: nem soma, nem zera
                FalhasDaCasca.ZerarParaTeste(); FalhasDaCasca.RegistrarFalha();
                var recarregou = new EstadoDaCasca(); recarregou.RegistrarAberturaBoa(); recarregou.AoCair(CoreWebView2ProcessFailedKind.RenderProcessExited);
                FalhasDaCasca.AoFecharSessao(recarregou);
                Exige(FalhasDaCasca.Seguidas == 1, "sessão com queda (mesmo recarregada) não zera");
                // sessão em que a casca nunca abriu (chave desligada, PC desistido, sem runtime) também não zera
                FalhasDaCasca.AoFecharSessao(new EstadoDaCasca());
                Exige(FalhasDaCasca.Seguidas == 1, "sessão sem casca não zera");
                // abre bem + fecha sem queda = zera
                FalhasDaCasca.AoFecharSessao(SessaoBoa());
                Exige(FalhasDaCasca.Seguidas == 0, "abre bem + fecha sem queda zera");
                // 3 sessões com queda = o PC desiste
                for (int i = 1; i <= 3; i++)
                {
                    var s = new EstadoDaCasca(); s.RegistrarAberturaBoa();
                    s.AoCair(CoreWebView2ProcessFailedKind.BrowserProcessExited); s.RegistrarFalha(MotivoDoFallbackWeb.ProcessoCaiu);
                    if (s.ContarNoPc()) FalhasDaCasca.RegistrarFalha();
                    FalhasDaCasca.AoFecharSessao(s);
                    Exige(FalhasDaCasca.Seguidas == i && FalhasDaCasca.PcDesistiu == (i == 3), $"sessão {i} com queda: {FalhasDaCasca.Seguidas}");
                }
            }
            finally { FalhasDaCasca.ZerarParaTeste(); ChaveInterfaceWeb.ReiniciarParaTeste(); }
        });
        caso("web-casca-nenhuma-tela-migrada-na-f2", () =>
        {
            TelasDaCasca.LimparParaTeste();
            Exige(TelasDaCasca.Quantas == 0 && !TelasDaCasca.EstaMigrada("novidades") && !TelasDaCasca.EstaMigrada(null), "na F2 nenhuma tela migrou: o registro começa vazio");
            TelasDaCasca.Registrar("novidades");
            Exige(TelasDaCasca.EstaMigrada("novidades") && !TelasDaCasca.EstaMigrada("config"), "o ponto de registro da F5 funciona");
            TelasDaCasca.LimparParaTeste();
        });
        caso("web-casca-queda-do-renderizador-recarrega-uma-vez-e-a-segunda-e-fallback-pegajoso", () =>
        {
            var e = new EstadoDaCasca();
            Exige(e.PodeAbrir && !e.Pegajoso && e.Quedas == 0, "estado novo pode abrir");
            Exige(e.AoCair(CoreWebView2ProcessFailedKind.GpuProcessExited) == DecisaoDaQueda.Ignorar && e.AoCair(CoreWebView2ProcessFailedKind.UtilityProcessExited) == DecisaoDaQueda.Ignorar
                && e.AoCair(CoreWebView2ProcessFailedKind.FrameRenderProcessExited) == DecisaoDaQueda.Ignorar && e.Quedas == 0, "GPU, utilitário e quadro a WebView2 resolve: não contam");
            Exige(e.AoCair(CoreWebView2ProcessFailedKind.RenderProcessExited) == DecisaoDaQueda.Recarregar && e.Quedas == 1 && e.PodeAbrir, "a primeira queda do renderizador recarrega");
            e.PaginaRecarregada(); // o recarregamento terminou: a página nova é outra vida
            Exige(e.AoCair(CoreWebView2ProcessFailedKind.RenderProcessUnresponsive) == DecisaoDaQueda.Fallback && e.Quedas == 2, "a segunda (travado conta igual) vai para o WinForms");
            e.RegistrarFalha(MotivoDoFallbackWeb.ProcessoCaiu); // quem desmonta a casca registra
            Exige(e.Fallback == MotivoDoFallbackWeb.ProcessoCaiu && e.Pegajoso && !e.PodeAbrir, "depois de 2 quedas o fallback é pegajoso");
            Exige(!e.PodeEntrar(false) && !e.PodeEntrar(true), "pegajoso: sair e entrar de novo numa tela migrada não traz a casca de volta");
        });
        caso("web-casca-aviso-repetido-da-mesma-pagina-conta-uma-queda", () =>
        {
            var e = new EstadoDaCasca();
            Exige(e.AoCair(CoreWebView2ProcessFailedKind.RenderProcessUnresponsive) == DecisaoDaQueda.Recarregar && e.Quedas == 1, "o primeiro aviso recarrega");
            Exige(e.AoCair(CoreWebView2ProcessFailedKind.RenderProcessUnresponsive) == DecisaoDaQueda.Ignorar && e.AoCair(CoreWebView2ProcessFailedKind.RenderProcessExited) == DecisaoDaQueda.Ignorar
                && e.Quedas == 1 && !e.Pegajoso, "travou e depois caiu antes do recarregamento: a mesma queda, sem segundo fallback");
            Exige(e.AoCair(CoreWebView2ProcessFailedKind.BrowserProcessExited) == DecisaoDaQueda.Fallback && e.Quedas == 2, "o navegador caindo sempre conta");
            var f = new EstadoDaCasca();
            f.AoCair(CoreWebView2ProcessFailedKind.RenderProcessExited);
            f.PaginaRecarregada();
            Exige(f.AoCair(CoreWebView2ProcessFailedKind.RenderProcessExited) == DecisaoDaQueda.Fallback && f.Quedas == 2 && f.Pegajoso, "depois do recarregamento concluído, uma queda da página nova é a segunda");
        });
        caso("web-casca-queda-do-navegador-vai-direto-ao-fallback", () =>
        {
            var e = new EstadoDaCasca();
            Exige(e.PodeEntrar(true), "estado novo: a tela migrada pede a casca");
            Exige(e.AoCair(CoreWebView2ProcessFailedKind.BrowserProcessExited) == DecisaoDaQueda.Fallback && e.Quedas == 1, "o navegador caiu: fallback na hora");
            e.RegistrarFalha(MotivoDoFallbackWeb.ProcessoCaiu);
            Exige(!e.Pegajoso && e.PodeAbrir, "uma queda só: não é pegajoso e queda de processo se perdoa");
            Exige(!e.PodeEntrar(true), "na mesma tela migrada a casca não reabre na hora (o app reabriria o navegador no meio da queda)");
            Exige(!e.PodeEntrar(false) && e.PodeEntrar(true), "saiu da tela migrada e entrou de novo: tenta reabrir");
            Exige(e.AoCair(CoreWebView2ProcessFailedKind.RenderProcessExited) == DecisaoDaQueda.Fallback && e.Pegajoso && e.Quedas == 2, "a segunda queda da sessão (do renderizador) já é fallback e pegajosa");
            e.RegistrarFalha(MotivoDoFallbackWeb.ProcessoCaiu);
            Exige(!e.PodeEntrar(false) && !e.PodeEntrar(true), "com duas quedas a casca não volta mais nesta sessão");
        });
        caso("web-casca-motivos-e-evento-lista-fechada", () =>
        {
            var esperados = new (MotivoDoFallbackWeb, string)[]
            {
                (MotivoDoFallbackWeb.RuntimeAusente, "runtime_ausente"), (MotivoDoFallbackWeb.CriarFalhou, "criar_falhou"),
                (MotivoDoFallbackWeb.CriarDemorou, "criar_demorou"), (MotivoDoFallbackWeb.ProcessoCaiu, "processo_caiu"), (MotivoDoFallbackWeb.SemPronta, "sem_pronta"),
            };
            Exige(Enum.GetValues<MotivoDoFallbackWeb>().Length == esperados.Length, "a lista de motivos é fechada: cinco");
            foreach (var (motivo, codigo) in esperados) Exige(InterfaceWebFallback.Codigo(motivo) == codigo, $"{motivo} deveria ter o código {codigo}");
            Exige(InterfaceWebFallback.Tipo == "interface_web_fallback", "o tipo do evento");
            var campos = InterfaceWebFallback.Evento(MotivoDoFallbackWeb.CriarDemorou, 1).Select(p => p.Key).OrderBy(k => k).ToArray();
            Exige(campos.SequenceEqual(["motivo", "quedas", "superficie"]), "campos do evento: " + string.Join(",", campos));
            Exige(InterfaceWebFallback.Evento(MotivoDoFallbackWeb.ProcessoCaiu, 2).ToJsonString() == "{\"motivo\":\"processo_caiu\",\"quedas\":2,\"superficie\":\"casca\"}", "o corpo exato do evento");
            Exige(InterfaceWebFallback.Evento(MotivoDoFallbackWeb.ProcessoCaiu, 1, SuperficieWeb.Barra).ToJsonString() == "{\"motivo\":\"processo_caiu\",\"quedas\":1,\"superficie\":\"barra\"}", "a falha da barra leva a superfície barra");
            Exige(Enum.GetValues<SuperficieWeb>().Length == 2, "a lista de superfícies é fechada: duas");
        });
        caso("web-casca-teclas-do-app", () =>
        {
            var tabela = new (uint Tecla, bool Ctrl, bool Alt, AcaoDeTecla Esperada)[]
            {
                (0xBB, true, false, AcaoDeTecla.MaisEscala), (0x6B, true, false, AcaoDeTecla.MaisEscala), (0xBD, true, false, AcaoDeTecla.MenosEscala), (0x6D, true, false, AcaoDeTecla.MenosEscala),
                (0x30, true, false, AcaoDeTecla.EscalaPadrao), (0x60, true, false, AcaoDeTecla.EscalaPadrao), (0x1B, false, false, AcaoDeTecla.Esc),
                (0xBB, false, false, AcaoDeTecla.Nenhuma), (0x30, false, false, AcaoDeTecla.Nenhuma), (0xBB, true, true, AcaoDeTecla.Nenhuma), (0x1B, true, false, AcaoDeTecla.Nenhuma),
                (0x09, false, false, AcaoDeTecla.Nenhuma), (0x41, true, false, AcaoDeTecla.Nenhuma), // o Tab e as letras são da página
            };
            foreach (var (tecla, ctrl, alt, esperada) in tabela) Exige(TeclasDaCasca.Mapear(tecla, ctrl, alt) == esperada, $"tecla 0x{tecla:X} ctrl={ctrl} alt={alt} deveria dar {esperada}");
            // o que a casca faz com cada ação: chama o gancho que o app ligou (e marca a tecla como tratada), ou deixa a tecla para a página
            using var painel = new Panel();
            using var casca = new CascaWeb(painel, () => "", () => 1, Color.Black);
            Exige(!casca.TratarTecla(0xBB, true, false), "sem gancho ligado a tecla é da página");
            var chamadas = new List<string>();
            bool esc = true;
            casca.AoPassoDeEscala = p => chamadas.Add("passo" + p); casca.AoEscalaPadrao = () => chamadas.Add("padrao"); casca.AoEsc = () => { chamadas.Add("esc"); return esc; };
            Exige(casca.TratarTecla(0xBB, true, false) && casca.TratarTecla(0xBD, true, false) && casca.TratarTecla(0x30, true, false) && casca.TratarTecla(0x1B, false, false), "as teclas do app são tratadas");
            Exige(chamadas.SequenceEqual(["passo1", "passo-1", "padrao", "esc"]), "chamadas: " + string.Join(",", chamadas));
            esc = false;
            Exige(!casca.TratarTecla(0x1B, false, false), "Esc que o app não usou segue para a página (fechar um painel dela, por exemplo)");
            Exige(!casca.TratarTecla(0x09, false, false) && !casca.TratarTecla(0x41, true, false), "Tab e Ctrl+letra seguem para a página");
        });
        caso("web-casca-sem-runtime-volta-ao-winforms-sem-criar-nada", () =>
        {
            int criacoes = 0;
            try
            {
                CascaWeb.ReiniciarParaTeste();
                var eventos = new List<(string Tipo, string Json)>();
                CascaWeb.Telemetria = (t, d) => eventos.Add((t, d.ToJsonString()));
                AmbienteWeb.ReiniciarParaTeste(_ => { criacoes++; return new TaskCompletionSource<CoreWebView2Environment>().Task; });
                ComVariaveis([("STREEMU_TEST_SEM_WEBVIEW2", "1")], () =>
                {
                    using var painel = new Panel();
                    using var casca = new CascaWeb(painel, () => "", () => 1, Color.Black);
                    MotivoDoFallbackWeb? avisado = null;
                    casca.CaiuParaWinForms += m => avisado = m;
                    Exige(!Esperar(() => casca.IniciarAsync()), "sem o runtime a casca não sobe");
                    Exige(avisado == MotivoDoFallbackWeb.RuntimeAusente && CascaWeb.Sessao.Fallback == MotivoDoFallbackWeb.RuntimeAusente, $"o motivo deveria ser runtime_ausente, veio {avisado}");
                    Exige(criacoes == 0 && painel.Controls.Count == 0, "sem runtime nada é criado (nem o ambiente, nem o navegador)");
                    Exige(eventos.Count == 1 && eventos[0].Tipo == "interface_web_fallback" && eventos[0].Json == "{\"motivo\":\"runtime_ausente\",\"quedas\":0,\"superficie\":\"casca\"}", "a telemetria leva só o motivo, as quedas e a superfície: " + string.Join(";", eventos));
                    Exige(!CascaWeb.Sessao.PodeAbrir && !CascaWeb.Sessao.Pegajoso && !CascaWeb.Sessao.PodeEntrar(false) && !CascaWeb.Sessao.PodeEntrar(true), "sem runtime a casca não é tentada de novo na sessão (não é pegajoso: é só inútil)");
                });
            }
            finally { CascaWeb.ReiniciarParaTeste(); AmbienteWeb.ReiniciarParaTeste(); }
        });
        caso("web-casca-criar-falhou-e-criar-demorou", () =>
        {
            int criacoes = 0;
            try
            {
                CascaWeb.ReiniciarParaTeste();
                var eventos = new List<string>();
                CascaWeb.Telemetria = (t, d) => eventos.Add(d.ToJsonString());
                ComVariaveis([("STREEMU_NOSTATE", null), ("STREEMU_TEST_DIR", "C:\\Users\\ana\\estado-de-teste"), ("STREEMU_TEST_INSIGNIA_PERFIL", null), ("STREEMU_TEST_SEM_WEBVIEW2", null)], () =>
                {
                    // 1) o ambiente lança: criar_falhou, sem janela de erro
                    AmbienteWeb.ReiniciarParaTeste(_ => { criacoes++; return Task.FromException<CoreWebView2Environment>(new InvalidOperationException("sem runtime")); });
                    using (var painel = new Panel())
                    using (var casca = new CascaWeb(painel, () => "", () => 1, Color.Black))
                    {
                        MotivoDoFallbackWeb? avisado = null;
                        casca.CaiuParaWinForms += m => avisado = m;
                        Exige(!Esperar(() => casca.IniciarAsync()) && avisado == MotivoDoFallbackWeb.CriarFalhou, $"o ambiente que lança deveria dar criar_falhou, veio {avisado}");
                        Exige(painel.Controls.Count == 0 && !casca.EmPe, "nenhum navegador sobra");
                    }
                    Exige(eventos.SequenceEqual(["{\"motivo\":\"criar_falhou\",\"quedas\":0,\"superficie\":\"casca\"}"]), "telemetria: " + string.Join(";", eventos));
                    Exige(!CascaWeb.Sessao.PodeAbrir, "enquanto o fallback vale, a casca não tenta de novo");
                    using (var painel = new Panel())
                    using (var casca = new CascaWeb(painel, () => "", () => 1, Color.Black))
                        Exige(!Esperar(() => casca.IniciarAsync()) && criacoes == 1, "com o fallback em vigor nem o ambiente é pedido");

                    Exige(!CascaWeb.Sessao.PodeEntrar(false) && !CascaWeb.Sessao.PodeEntrar(true), "criar_falhou não se tenta de novo na sessão (cada tentativa que demora custaria 10 s)");

                    // 2) outra sessão (estado novo). Agora a criação nunca termina: criar_demorou no prazo (encurtado para o teste)
                    CascaWeb.ReiniciarParaTeste();
                    CascaWeb.Telemetria = (t, d) => eventos.Add(d.ToJsonString());
                    CascaWeb.LimiteDeCriacao = TimeSpan.FromMilliseconds(250);
                    var nunca = new TaskCompletionSource<CoreWebView2Environment>();
                    AmbienteWeb.ReiniciarParaTeste(_ => { criacoes++; return nunca.Task; });
                    using (var painel = new Panel())
                    using (var casca = new CascaWeb(painel, () => "", () => 1, Color.Black))
                    {
                        MotivoDoFallbackWeb? avisado = null;
                        casca.CaiuParaWinForms += m => avisado = m;
                        var relogio = System.Diagnostics.Stopwatch.StartNew();
                        Exige(!Esperar(() => casca.IniciarAsync()) && avisado == MotivoDoFallbackWeb.CriarDemorou, $"a criação que não termina deveria dar criar_demorou, veio {avisado}");
                        Exige(relogio.ElapsedMilliseconds is >= 200 and < 5000, $"o prazo foi respeitado ({relogio.ElapsedMilliseconds} ms)");
                        int antes = criacoes;
                        _ = AmbienteWeb.ObterAsync();
                        Exige(criacoes == antes + 1, "o ambiente que travou foi esquecido: a próxima abertura recria");
                        nunca.TrySetException(new InvalidOperationException("tarde demais")); // a criação que volta depois do prazo não pode virar exceção sem dono nem navegador
                    }
                    Exige(eventos.Count == 2 && eventos[1] == "{\"motivo\":\"criar_demorou\",\"quedas\":0,\"superficie\":\"casca\"}", "telemetria: " + string.Join(";", eventos));
                    // repetir o mesmo motivo na sessão não enche a fila de telemetria
                    Exige(!CascaWeb.Sessao.PodeAbrir && !CascaWeb.Sessao.DeveRelatar(MotivoDoFallbackWeb.CriarDemorou), "criar_demorou sai uma vez por sessão");
                    Exige(CascaWeb.Sessao.DeveRelatar(MotivoDoFallbackWeb.ProcessoCaiu) && CascaWeb.Sessao.DeveRelatar(MotivoDoFallbackWeb.ProcessoCaiu), "cada queda de processo (no máximo duas) sai");
                });
            }
            finally { CascaWeb.ReiniciarParaTeste(); AmbienteWeb.ReiniciarParaTeste(); }
        });
        caso("web-casca-queda-reabre-na-proxima-entrada-e-quedas-na-telemetria", () =>
        {
            try
            {
                CascaWeb.ReiniciarParaTeste();
                var eventos = new List<string>();
                CascaWeb.Telemetria = (t, d) => eventos.Add(d.ToJsonString());
                var sessao = CascaWeb.Sessao;
                Exige(sessao.PodeEntrar(true), "a primeira entrada pede a casca");
                // 1ª queda: o navegador cai com a página aberta
                using (var painel = new Panel())
                using (var casca = new CascaWeb(painel, () => "", () => 1, Color.Black))
                {
                    MotivoDoFallbackWeb? avisado = null;
                    casca.CaiuParaWinForms += m => avisado = m;
                    casca.AoCair(CoreWebView2ProcessFailedKind.BrowserProcessExited);
                    Exige(avisado == MotivoDoFallbackWeb.ProcessoCaiu && sessao.Quedas == 1 && !sessao.Pegajoso, "a primeira queda vai ao WinForms, sem ser pegajosa");
                }
                Exige(!sessao.PodeEntrar(true) && !sessao.PodeEntrar(false) && sessao.PodeEntrar(true), "sair da tela migrada e voltar reabre a casca depois de uma queda");
                // 2ª queda: pegajoso
                using (var painel = new Panel())
                using (var casca = new CascaWeb(painel, () => "", () => 1, Color.Black))
                    casca.AoCair(CoreWebView2ProcessFailedKind.RenderProcessUnresponsive);
                Exige(sessao.Quedas == 2 && sessao.Pegajoso && !sessao.PodeEntrar(false) && !sessao.PodeEntrar(true), "duas quedas: pegajoso até reabrir o app");
                Exige(eventos.SequenceEqual(["{\"motivo\":\"processo_caiu\",\"quedas\":1,\"superficie\":\"casca\"}", "{\"motivo\":\"processo_caiu\",\"quedas\":2,\"superficie\":\"casca\"}"]), "a telemetria leva a contagem de quedas: " + string.Join(";", eventos));
            }
            finally { CascaWeb.ReiniciarParaTeste(); }
        });
        // telemetria da casca (docs/TELEMETRIA.md, erro_web), sem navegador: o fim da navegação e a queda de processo são chamados direto
        caso("web-casca-sem-inicio-e-abertura", () => ComErrosWeb((erros, painel) =>
        {
            CascaWeb.PrazoDoInicio = TimeSpan.FromMilliseconds(150);
            int SemInicio() => erros.Count(e => e.Contains("sem_inicio"));
            void Iniciar(CascaWeb c) => c.Ponte.Receber("https://" + CascaWeb.HostDeMentira + "/", """{"v":1,"id":"c1","tipo":"app.iniciar","dados":{"interface":"app","versaoUi":"x"}}""");
            using (var muda = new CascaWeb(painel, () => "", () => 1, Color.Black))
            {
                muda.AoNavegar(true, CoreWebView2WebErrorStatus.Unknown);
                Exige(Streemu.Telemetria.WebCusto.Bloco()["abertura_ms"] == null, "navegação terminada ainda não é casca aberta");
                Bombear(600);
                Exige(SemInicio() == 1, "a página muda relata uma vez: " + SemInicio());
            }
            Streemu.Telemetria.ErroWeb.ReiniciarParaTeste(); erros.Clear();
            using (var cedo = new CascaWeb(painel, () => "", () => 1, Color.Black))
            {
                Iniciar(cedo); // o app.iniciar chega antes do fim da navegação
                cedo.AoNavegar(true, CoreWebView2WebErrorStatus.Unknown);
                Bombear(500);
                Exige(SemInicio() == 0, "quem já iniciou não relata");
                Exige(Streemu.Telemetria.WebCusto.Bloco()["abertura_ms"] != null, "a abertura é medida no app.iniciar");
                cedo.AoCair(CoreWebView2ProcessFailedKind.RenderProcessExited); // recarrega: a página nova tem de iniciar de novo
                cedo.AoNavegar(true, CoreWebView2WebErrorStatus.Unknown);
                Bombear(600);
                Exige(SemInicio() == 1, "a página recarregada volta a contar: " + SemInicio());
            }
            Streemu.Telemetria.ErroWeb.ReiniciarParaTeste(); erros.Clear();
            using (var escondida = new CascaWeb(painel, () => "", () => 1, Color.Black))
            {
                escondida.DefinirOlhando(false);
                escondida.AoNavegar(true, CoreWebView2WebErrorStatus.Unknown);
                Bombear(500);
                Exige(SemInicio() == 0, "escondida não relata");
            }
        }));
        caso("web-casca-queda-de-gpu-conta-por-queda", () => ComErrosWeb((erros, painel) =>
        {
            using var casca = new CascaWeb(painel, () => "", () => 1, Color.Black);
            using var barra = new CascaWeb(painel, () => "", () => 1, Color.Black, estadoProprio: new EstadoDaCasca());
            foreach (var c in new[] { casca, barra, casca, barra }) c.AoCair(CoreWebView2ProcessFailedKind.GpuProcessExited);
            Exige(erros.Count == 2 && erros.All(e => e.Contains("\"processo\":\"gpu\"") && e.Contains("\"recarregou\":false") && !e.Contains("instancia")), "duas quedas vistas pelas duas cascas: " + string.Join(";", erros));
        }));
        caso("web-casca-pegajosa-nao-cria-nada", () =>
        {
            int criacoes = 0;
            try
            {
                var estado = new EstadoDaCasca();
                estado.AoCair(CoreWebView2ProcessFailedKind.RenderProcessExited); estado.PaginaRecarregada(); estado.AoCair(CoreWebView2ProcessFailedKind.RenderProcessExited);
                CascaWeb.ReiniciarParaTeste(estado);
                var eventos = new List<string>();
                CascaWeb.Telemetria = (t, d) => eventos.Add(d.ToJsonString());
                AmbienteWeb.ReiniciarParaTeste(_ => { criacoes++; return new TaskCompletionSource<CoreWebView2Environment>().Task; });
                using var painel = new Panel();
                using var casca = new CascaWeb(painel, () => "", () => 1, Color.Black);
                Exige(!Esperar(() => casca.IniciarAsync()) && criacoes == 0 && painel.Controls.Count == 0 && eventos.Count == 0, "depois de 2 quedas a casca nem tenta, nem manda telemetria de novo");
            }
            finally { CascaWeb.ReiniciarParaTeste(); AmbienteWeb.ReiniciarParaTeste(); }
        });
        caso("web-casca-criacao-com-limite", () =>
        {
            var (ok, _) = Esperar(() => CriacaoComLimite.ExecutarAsync(() => Task.CompletedTask, TimeSpan.FromSeconds(5)));
            Exige(ok == ResultadoDaCriacao.Ok, "criação que termina é ok");
            var (falhou, erro) = Esperar(() => CriacaoComLimite.ExecutarAsync(() => Task.FromException(new InvalidOperationException("x")), TimeSpan.FromSeconds(5)));
            Exige(falhou == ResultadoDaCriacao.Falhou && erro is InvalidOperationException, "criação que lança é falhou, com a exceção");
            var (sincrono, _) = Esperar(() => CriacaoComLimite.ExecutarAsync(() => throw new InvalidOperationException("x"), TimeSpan.FromSeconds(5)));
            Exige(sincrono == ResultadoDaCriacao.Falhou, "criação que lança antes de devolver a tarefa também é falhou");
            var (demorou, _) = Esperar(() => CriacaoComLimite.ExecutarAsync(() => new TaskCompletionSource().Task, TimeSpan.FromMilliseconds(100)));
            Exige(demorou == ResultadoDaCriacao.Demorou, "criação que não termina é demorou");
        });
    }

    // fora da thread do teste: depois do primeiro Control o .NET instala o contexto do WinForms, e um await que volta para ele travaria contra o Wait daqui
    /// <summary>Uma casca sem navegador e os erro_web que ela gera, com o estado de telemetria e de casca novo.</summary>
    static void ComErrosWeb(Action<List<string>, Panel> corpo)
    {
        var emitirAntes = Streemu.Telemetria.UiSinais.Emitir;
        var erros = new List<string>();
        try
        {
            CascaWeb.ReiniciarParaTeste();
            Streemu.Telemetria.ErroWeb.ReiniciarParaTeste();
            Streemu.Telemetria.WebCusto.ReiniciarParaTeste();
            Streemu.Telemetria.UiSinais.Emitir = (t, d) => { if (t == Streemu.Telemetria.ErroWeb.Tipo) erros.Add(d.ToJsonString()); };
            using var painel = new Panel();
            corpo(erros, painel);
        }
        finally
        {
            Streemu.Telemetria.UiSinais.Emitir = emitirAntes;
            Streemu.Telemetria.ErroWeb.ReiniciarParaTeste();
            Streemu.Telemetria.WebCusto.ReiniciarParaTeste();
            CascaWeb.ReiniciarParaTeste();
        }
    }

    /// <summary>Roda as mensagens da thread por um tempo: é o que dispara o relógio do WinForms.</summary>
    static void Bombear(int ms)
    {
        var fim = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < fim) { Application.DoEvents(); Thread.Sleep(5); }
    }

    static T Esperar<T>(Func<Task<T>> f)
    {
        var t = Task.Run(f);
        if (!t.Wait(TimeSpan.FromSeconds(30))) throw new Exception("a tarefa não terminou em 30 s");
        return t.Result;
    }

    sealed class AlvoFalso : IAlvoDaSuspensao
    {
        public List<string> Chamadas { get; } = [];
        public bool Resultado = true, Quebra;
        public TaskCompletionSource<bool>? Porta;
        public void DefinirMemoriaBaixa(bool baixa) => Chamadas.Add(baixa ? "memoria-baixa" : "memoria-normal");
        public Task<bool> SuspenderAsync()
        {
            Chamadas.Add("suspender");
            if (Quebra) throw new InvalidOperationException("o navegador caiu");
            return Porta?.Task ?? Task.FromResult(Resultado);
        }
        public void Retomar() => Chamadas.Add("retomar");
    }

    /// <summary>Um relógio que só dispara quando o teste manda.</summary>
    sealed class RelogioFalso
    {
        Action? _acao;
        public TimeSpan? Espera;
        public int Agendamentos;
        public bool Cancelado;
        public IDisposable Agendar(TimeSpan espera, Action acao)
        {
            Espera = espera; _acao = acao; Agendamentos++; Cancelado = false;
            return new Cancela(this);
        }
        public void Dispara() => _acao?.Invoke();
        sealed class Cancela(RelogioFalso relogio) : IDisposable { public void Dispose() => relogio.Cancelado = true; }
    }
}

using Microsoft.Web.WebView2.Core;
using Streemu.Ui.Insignias;
using Streemu.Ui.Web;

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

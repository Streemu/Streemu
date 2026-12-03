using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Streemu.Util;

namespace Streemu.Ui.Insignias;

/// <summary>
/// A insígnia interativa de uma insígnia (spec 042, seção Insígnias): uma WebView2 dentro da janela do <see cref="CartaoDaInsignia"/> que roda o motor de insígnias (Insignias/motor/).
/// Nasce no <see cref="IniciarAsync"/> e o <see cref="Dispose"/> encerra o navegador. A insígnia do cartão é a exceção: <see cref="Aquecer"/> e <see cref="Devolver"/> deixam uma página dela
/// carregada e escondida por até 45 s (medido: abrir do zero leva ~2,3 s, com a página aquecida ~35 ms); passado o prazo, ou sem uso, tudo é descartado.
/// O que a protege: a página e as camadas saem do exe pela memória (<see cref="InsigniasEmbutidas"/>; nada vai a disco e nenhum pedido sai pela rede, tudo que não é da insígnia recebe 404);
/// só navega no próprio endereço, sem janela nova, download, permissão, menu de contexto, DevTools nem atalhos do navegador. Qualquer falha avisa pelo <see cref="Falhou"/> e o
/// cartão volta ao desenho em GDI; nunca vira janela de erro.
/// Uso: <c>var c = new InsigniaInterativa(janela); c.PedeFechar += ...; c.Falhou += ...; _ = c.IniciarAsync(dados, Theme.SurfaceRaised, leve);</c>
/// O mesmo navegador também roda a revelação de insígnia nova (spec 042, seção 14): <see cref="IniciarRevelacaoAsync"/> carrega <c>motor/revelacao.html</c> no lugar da página da insígnia
/// e o <see cref="Vista"/> avisa que a pessoa virou insígnias. As proteções são as mesmas.
/// </summary>
internal sealed class InsigniaInterativa : IDisposable
{
    /// <summary>O endereço de mentira de onde a página "vem". <c>.invalid</c> nunca resolve na rede: se a interceptação falhasse, nada sairia do PC.</summary>
    const string Servidor = "insignia.streemu.invalid";
    const string Origem = "https://" + Servidor;
    static readonly TimeSpan TempoParaIniciar = TimeSpan.FromSeconds(10);

    static bool? _runtimeDisponivel;
    static int _vivas; // navegadores vivos neste processo: a pasta temporária do teste só se apaga quando o último sai

    // ---- medição da abertura (só em Debug ou teste: STREEMU_TEST_INSIGNIA_MEDIR=<arquivo.json>): marcas de tempo desde o clique, tempo de quadro e tarefas longas da página.
    static long _cliqueEm;
    static string? ArquivoDeMedida => Binarios.SubstituicaoLiberada && Environment.GetEnvironmentVariable("STREEMU_TEST_INSIGNIA_MEDIR") is { Length: > 0 } a ? a : null;
    readonly Dictionary<string, double> _marcas = new();
    System.Windows.Forms.Timer? _pulsoDaTela;
    long _ultimoPulso;
    double _piorPausaDaTela;

    /// <summary>O instante do clique que abriu o cartão (para as marcas da medição).</summary>
    public static void MarcarClique() => _cliqueEm = System.Diagnostics.Stopwatch.GetTimestamp();

    void Marcar(string nome)
    {
        if (ArquivoDeMedida == null || _marcas.ContainsKey(nome)) return;
        _marcas[nome] = Math.Round(System.Diagnostics.Stopwatch.GetElapsedTime(_cliqueEm).TotalMilliseconds, 1);
    }

    /// <summary>Com a medição ligada, um relógio de 10 ms na thread da tela anota a maior pausa entre dois toques: a thread da tela travada durante a abertura aparece aqui.</summary>
    void IniciarPulsoDaTela()
    {
        if (ArquivoDeMedida == null) return;
        _ultimoPulso = System.Diagnostics.Stopwatch.GetTimestamp();
        _pulsoDaTela = new System.Windows.Forms.Timer { Interval = 10 };
        _pulsoDaTela.Tick += (_, _) =>
        {
            long agora = System.Diagnostics.Stopwatch.GetTimestamp();
            _piorPausaDaTela = Math.Max(_piorPausaDaTela, System.Diagnostics.Stopwatch.GetElapsedTime(_ultimoPulso, agora).TotalMilliseconds);
            _ultimoPulso = agora;
        };
        _pulsoDaTela.Start();
    }

    void GravarMedida(JsonElement pagina)
    {
        if (ArquivoDeMedida is not { } arquivo) return;
        try
        {
            _pulsoDaTela?.Stop();
            var o = new JsonObject
            {
                ["app_ms_desde_o_clique"] = JsonSerializer.SerializeToNode(_marcas),
                ["pior_pausa_da_thread_da_tela_ms"] = Math.Round(_piorPausaDaTela, 1),
                ["pagina"] = JsonNode.Parse(pagina.GetRawText()),
            };
            File.WriteAllText(arquivo, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new System.Text.UTF8Encoding(false));
        }
        catch (Exception e) { Log.Info($"Insígnia: a medição não foi gravada ({e.GetType().Name})."); }
    }

    Control _pai;
    readonly TaskCompletionSource _iniciada = new(TaskCreationOptions.RunContinuationsAsynchronously);
    WebView2? _web;
    CoreWebView2Environment? _ambiente;
    string? _pastaTemporaria;
    CatalogoDeInsignias.DadosDaInsignia? _dados;
    IReadOnlyList<ItemDaRevelacao>? _revelacao;
    Color _fundo;
    bool _leve, _som, _descartada, _falhou, _paginaEntregue, _fichario;
    /// <summary>A página da insígnia está carregada e esperando, escondida na janela principal, até um cartão a adotar (<see cref="Aquecer"/>). Quando o cartão abre, ela já está pronta.</summary>
    bool _aquecendo, _adotada;
    // medição de abertura (uma linha no log por insígnia aberta): onde o tempo vai entre o clique e o primeiro quadro da animação
    readonly System.Diagnostics.Stopwatch _relogio = new();
    long _tAmbiente, _tControle, _tPagina, _tIniciada;

    /// <summary>A pessoa pediu para fechar (X ou Esc da página). Chega na thread da tela.</summary>
    public event Action? PedeFechar;
    /// <summary>(Na revelação e no fichário) a pessoa virou estas insígnias: os ids que o app conhece (no fichário, quem chama confere de novo que foram entregues à página). Chega na thread da tela.</summary>
    public event Action<IReadOnlyList<string>>? Vista;
    /// <summary>A abertura da insígnia terminou.</summary>
    public event Action? Aberta;
    /// <summary>(Só no fichário) a página carregou e espera os dados: quem chama manda a primeira mensagem com <see cref="Enviar"/>. Chega na thread da tela.</summary>
    public event Action? PaginaPronta;
    /// <summary>(Só no fichário) a pessoa clicou numa insígnia guardada: o id que o app conhece. Chega na thread da tela.</summary>
    public event Action<string>? PedeAbrir;
    /// <summary>(Só no fichário) a pessoa apertou "Usar no meu nome" na insígnia grande: o id que o app conhece. Chega na thread da tela.</summary>
    public event Action<string>? PedeUsar;
    /// <summary>
    /// (Só no fichário) a pessoa clicou numa insígnia nova, ainda de costas. A página não sabe qual é (sem spoiler): diz só o lugar do bolso (o índice no catálogo) ou <c>-1</c> para "Virar todas",
    /// e o app responde com a revelação dentro da própria página. Chega na thread da tela.
    /// </summary>
    public event Action<int>? PedeVirar;
    /// <summary>A WebView2 não subiu ou caiu; o argumento é o motivo curto (vai ao log). Dispara uma vez, na thread da tela.</summary>
    public event Action<string>? Falhou;

    public InsigniaInterativa(Control pai) => _pai = pai;

    // ------------------------------------------------------------------ navegador aquecido
    // Medido em 2026-12-02: abrir a WebView2 do zero leva uns 2,3 s todas as vezes (navegador 0,2 s, página 1,3 s, scripts 0,7 s; imagens e montagem da insígnia, menos de 0,1 s) e o ambiente
    // (CoreWebView2Environment) não ajuda: ele custa ~0 ms e os processos do navegador morrem quando o último controle sai, esteja o ambiente guardado ou não. Por isso o cartão da insígnia
    // aquece UMA página da insígnia quando a pessoa passa o mouse numa insígnia (e a devolve, vazia, ao fechar): o próximo clique só manda a insígnia para uma página já carregada.
    // O preço é um navegador parado (uns 6 processos) escondido na janela principal; ele é descartado sozinho se ninguém o usar em ValidadeDaAquecidaMs, e nunca é aquecido com a live no ar,
    // assistindo ou com jogo em tela cheia (IModoLeveDaInsignia).

    const int ValidadeDaAquecidaMs = 45_000;
    static InsigniaInterativa? _aquecida;
    static System.Windows.Forms.Timer? _validade;

    /// <summary>A janela principal (a que sabe se o app está ocupado): é onde a página aquecida espera, escondida.</summary>
    static Form? JanelaPrincipal()
    {
        foreach (Form janela in Application.OpenForms)
            if (janela is IModoLeveDaInsignia && !janela.IsDisposed && janela.IsHandleCreated) return janela;
        return null;
    }

    /// <summary>
    /// Prepara a página da insígnia para o próximo cartão (ou renova o prazo da que já está pronta). Barato quando já está aquecida; não faz nada sem runtime da WebView2, sem janela principal ou
    /// com o app ocupado. Não lança.
    /// </summary>
    public static void Aquecer()
    {
        try
        {
            if (!Disponivel()) return;
            if (_aquecida is { _descartada: false, _falhou: false }) { RenovarValidade(); return; }
            if (JanelaPrincipal() is not { } casa || ((IModoLeveDaInsignia)casa).ModoLeveDaInsignia) return;
            var nova = _aquecida = new InsigniaInterativa(casa) { _aquecendo = true, _fundo = Theme.SurfaceRaised };
            nova.Falhou += _ => nova.Dispose();
            RenovarValidade();
            _ = nova.IniciarPaginaAsync("motor/pagina.html", "Insígnia");
        }
        catch (Exception e) { Log.Info($"Insígnia: o aquecimento falhou ({e.GetType().Name})."); }
    }

    static void RenovarValidade()
    {
        if (_validade == null)
        {
            _validade = new System.Windows.Forms.Timer { Interval = ValidadeDaAquecidaMs };
            _validade.Tick += (_, _) => { _validade!.Stop(); _aquecida?.Dispose(); };
        }
        _validade.Stop();
        _validade.Start();
    }

    /// <summary>A página aquecida, se há uma viva (ainda carregando serve: o cartão continua de onde ela parou). Quem toma passa a ser o dono dela e a descarta ou <see cref="Devolver"/>.</summary>
    public static InsigniaInterativa? TomarAquecida()
    {
        var a = _aquecida;
        _aquecida = null;
        _validade?.Stop();
        if (a == null) return null;
        if (a._descartada || a._falhou || a._web is { IsDisposed: true }) { a.Dispose(); return null; }
        return a;
    }

    /// <summary>Esta página veio do aquecimento e ainda não foi adotada por um cartão.</summary>
    public bool EstaAquecida => _aquecendo;

    /// <summary>Cartão que adotou a página aquecida: ela entra na janela dele e recebe a insígnia (de uma vez se já carregou; senão assim que carregar).</summary>
    public void Adotar(Control novoPai, CatalogoDeInsignias.DadosDaInsignia dados, Color fundo, bool leve, bool som = false)
    {
        _dados = dados; _fundo = fundo; _leve = leve; _som = som;
        _aquecendo = false; _adotada = true;
        _relogio.Restart(); // daqui em diante conta a partir do clique
        _pai = novoPai;
        if (_web != null)
        {
            _web.DefaultBackgroundColor = fundo;
            _web.AccessibleName = CatalogoDeInsignias.Nome(dados.Id);
            _web.Dock = DockStyle.Fill;
            novoPai.Controls.Add(_web); // sai da janela principal, onde esperava
            _web.Visible = true;
        }
        if (_iniciada.Task.IsCompleted) { EnviarInsignia(); _web?.Focus(); }
    }

    /// <summary>
    /// O cartão fechou: em vez de matar o navegador, esvazia a insígnia e o devolve, escondido, à janela principal, para o próximo cartão (ver o aquecimento acima). Sem condições para isso
    /// (página que falhou, app ocupado, outra já esperando), descarta como antes.
    /// </summary>
    public void Devolver()
    {
        var casa = JanelaPrincipal();
        if (_descartada || _falhou || _fichario || _revelacao != null || _web?.CoreWebView2 == null || !_iniciada.Task.IsCompleted || _aquecida != null
            || casa == null || ((IModoLeveDaInsignia)casa).ModoLeveDaInsignia) { Dispose(); return; }
        PedeFechar = null; Vista = null; Aberta = null; PaginaPronta = null; PedeAbrir = null; PedeUsar = null; PedeVirar = null; Falhou = null;
        try { _web.CoreWebView2.PostWebMessageAsJson("{\"tipo\":\"limpar\"}"); } catch (Exception) { Dispose(); return; } // a página destrói a insígnia (e o canvas de partículas) agora
        _dados = null; _adotada = false; _aquecendo = true;
        _web.Visible = false;
        _web.Dock = DockStyle.None;
        _web.Bounds = new Rectangle(-10, -10, 8, 8);
        _pai = casa;
        casa.Controls.Add(_web); // sai da janela do cartão, que está fechando
        Falhou += _ => Dispose();
        _aquecida = this;
        RenovarValidade();
    }

    /// <summary>
    /// O runtime da WebView2 existe neste PC? Vem com o Windows 11 e com o Edge, mas pode faltar (Windows 10 sem Edge, instalação cortada); sem ele o cartão usa o GDI.
    /// STREEMU_TEST_SEM_WEBVIEW2=1 (só em Debug ou teste) finge que falta; =falha finge que ela falhou ao subir, com a janela já aberta (o caminho de volta nos dois casos).
    /// </summary>
    public static bool Disponivel()
    {
        if (Binarios.SubstituicaoLiberada && Environment.GetEnvironmentVariable("STREEMU_TEST_SEM_WEBVIEW2") == "1") return false;
        if (_runtimeDisponivel is { } guardado) return guardado;
        try { _runtimeDisponivel = !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString()); }
        catch (Exception) { _runtimeDisponivel = false; } // WebView2RuntimeNotFoundException, ou o WebView2Loader.dll que não abriu
        return _runtimeDisponivel.Value;
    }

    /// <summary>
    /// Pasta de dados do navegador: dentro do estado do app, como o resto. STREEMU_NOSTATE=1 usa uma pasta temporária própria (apagada ao fechar); STREEMU_TEST_DIR usa uma dentro dele.
    /// </summary>
    static string PastaDeDados(out string? temporaria)
    {
        temporaria = null;
        if (Binarios.SubstituicaoLiberada && Environment.GetEnvironmentVariable("STREEMU_TEST_INSIGNIA_PERFIL") is { Length: > 0 } fixa) return fixa; // medição: o mesmo perfil entre as rodadas (perfil já usado, como no app instalado)
        if (Environment.GetEnvironmentVariable("STREEMU_NOSTATE") == "1") return temporaria = Path.Combine(Path.GetTempPath(), $"streemu-webview2-{Environment.ProcessId}");
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_DIR") is { Length: > 0 } teste) return Path.Combine(teste, "webview2");
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Streemu", "webview2");
    }

    /// <summary>
    /// Cria a WebView2 dentro da janela e carrega a página; a insígnia é montada quando a página avisa que está pronta. Não lança: falha vira o evento <see cref="Falhou"/>.
    /// <paramref name="som"/>: a opção de sons do app deixa tocar (fora do teste e do silêncio). Só a única usa: o ambiente da revelação, mudo no modo leve (spec 042, 14.4).
    /// </summary>
    public Task IniciarAsync(CatalogoDeInsignias.DadosDaInsignia dados, Color fundo, bool leve, bool som = false)
    {
        _dados = dados; _fundo = fundo; _leve = leve; _som = som;
        return IniciarPaginaAsync("motor/pagina.html", CatalogoDeInsignias.Nome(dados.Id));
    }

    /// <summary>A revelação de insígnia nova: as insígnias (já na ordem em que viram) vão para a página quando ela avisar que carregou. Não lança.</summary>
    public Task IniciarRevelacaoAsync(IReadOnlyList<ItemDaRevelacao> itens, Color fundo, bool leve)
    {
        _revelacao = itens; _fundo = fundo; _leve = leve;
        return IniciarPaginaAsync("motor/revelacao.html", RevelacaoDeInsignias.TituloDaRevelacao(itens.Count));
    }

    /// <summary>
    /// O fichário de insígnias (spec 042, seção 15.3): a página <c>motor/fichario.html</c> na área de conteúdo, com a mesma proteção da insígnia. A página só fala por mensagem
    /// (<see cref="PaginaPronta"/>, <see cref="PedeAbrir"/>, <see cref="PedeUsar"/>) e o app responde com <see cref="Enviar"/>. Não lança.
    /// </summary>
    public Task IniciarFicharioAsync(Color fundo, bool leve)
    {
        _fichario = true; _fundo = fundo; _leve = leve;
        return IniciarPaginaAsync("motor/fichario.html", "Suas insígnias");
    }

    /// <summary>Manda uma mensagem JSON à página (só depois do <see cref="PaginaPronta"/>); sem página, não faz nada.</summary>
    public void Enviar(string json)
    {
        if (!_descartada && _iniciada.Task.IsCompleted && _web?.CoreWebView2 is { } web) web.PostWebMessageAsJson(json);
    }

    async Task IniciarPaginaAsync(string pagina, string nomeAcessivel)
    {
        try
        {
            if (Binarios.SubstituicaoLiberada && Environment.GetEnvironmentVariable("STREEMU_TEST_SEM_WEBVIEW2") == "falha") throw new InvalidOperationException("falha de teste"); // o caminho de volta com a janela já aberta
            Marcar("inicio");
            IniciarPulsoDaTela();
            _relogio.Restart();
            var pasta = PastaDeDados(out _pastaTemporaria);
            _ambiente = await CoreWebView2Environment.CreateAsync(null, pasta, new CoreWebView2EnvironmentOptions { Language = "pt-BR", AdditionalBrowserArguments = ArgumentosDoNavegador });
            _tAmbiente = _relogio.ElapsedMilliseconds;
            if (_descartada) return;
            Marcar("ambiente_criado");
            _web = new WebView2 { DefaultBackgroundColor = _fundo, AccessibleName = nomeAcessivel, TabStop = true };
            if (_aquecendo) _web.Bounds = new Rectangle(-10, -10, 8, 8); else _web.Dock = DockStyle.Fill; // esperando, o navegador fica minúsculo e fora da vista (e some logo abaixo)
            _vivas++;
            _pai.Controls.Add(_web);
            await _web.EnsureCoreWebView2Async(_ambiente);
            _tControle = _relogio.ElapsedMilliseconds;
            if (_descartada) return;
            Marcar("webview_pronta");
            Configurar(_web.CoreWebView2);
            Marcar("navegar");
            _web.CoreWebView2.NavigateToString(PaginaComEndereco(pagina));
            if (await Task.WhenAny(_iniciada.Task, Task.Delay(TempoParaIniciar)) != _iniciada.Task && !_descartada) Falhar("a página da insígnia não respondeu a tempo");
        }
        catch (Exception e)
        {
            if (!_descartada) Falhar($"{e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>
    /// A carta única aberta pelo Perfil toca o ambiente sem clique dentro da página (o clique foi no app): sem isto o AudioContext nasce suspenso e não sai som.
    /// Só a página do app roda aqui (nada de fora), e todas as janelas da insígnia usam a mesma pasta, então os argumentos têm de ser sempre estes (a WebView2 recusa outro conjunto com o navegador aberto).
    /// </summary>
    internal const string ArgumentosDoNavegador = "--autoplay-policy=no-user-gesture-required";

    /// <summary>
    /// A página (<c>motor/pagina.html</c>) com os endereços relativos trocados pelo endereço de mentira. Ela é entregue por <c>NavigateToString</c> e não por <c>Navigate</c> em
    /// <c>https://insignia.streemu.invalid/...</c>: medido em 2026-12-02, navegar para esse endereço a partir do <c>about:blank</c> inicial leva a WebView2 a abrir um processo de renderização novo
    /// e a página só começava a carregar uns 2 s depois do clique (a resposta da página saía em 13 ms; o primeiro pedido do CSS, 2 s depois). Com <c>NavigateToString</c> ela reaproveita o
    /// processo que já está de pé e começa em ~0,25 s. As camadas continuam saindo do endereço de mentira (<see cref="AoPedirRecurso"/>), por isso a política de conteúdo passa a citá-lo.
    /// </summary>
    internal static string PaginaComEndereco(string pagina = "motor/pagina.html")
    {
        var html = System.Text.Encoding.UTF8.GetString(InsigniasEmbutidas.LerRecurso(pagina) ?? throw new InvalidOperationException($"{pagina} não está no exe"));
        html = Regex.Replace(html, @"(<(?:link|script)\b[^>]*?\b(?:href|src)="")([a-z0-9._-]+"")", $"$1{Origem}/motor/$2");
        // entregue por NavigateToString a página não tem endereço (about:blank): o <base> faz os caminhos "/<id>/..." das camadas, miniaturas e bases da revelação e do fichário
        // caírem no endereço de mentira, como antes; a política de conteúdo libera só ele
        html = html.Replace("base-uri 'none'", $"base-uri {Origem}");
        html = Regex.Replace(html, @"<head>", $"<head>\n<base href=\"{Origem}/\">", RegexOptions.None, TimeSpan.FromSeconds(1));
        return html.Replace("'self'", Origem);
    }

    void Configurar(CoreWebView2 web)
    {
        var s = web.Settings;
        s.AreDefaultContextMenusEnabled = false;
        s.AreDevToolsEnabled = false;
        s.AreBrowserAcceleratorKeysEnabled = false; // sem F5, Ctrl+P, Ctrl+F, F12 etc. dentro do cartão
        s.AreDefaultScriptDialogsEnabled = false;
        s.AreHostObjectsAllowed = false;
        s.IsStatusBarEnabled = false;
        s.IsZoomControlEnabled = false;
        s.IsPinchZoomEnabled = false;
        s.IsSwipeNavigationEnabled = false;
        s.IsGeneralAutofillEnabled = false;
        s.IsPasswordAutosaveEnabled = false;
        s.IsBuiltInErrorPageEnabled = false;
        s.IsWebMessageEnabled = true;
        s.IsScriptEnabled = true;

        web.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        web.WebResourceRequested += AoPedirRecurso;
        web.NavigationStarting += (_, e) =>
        {
            // só a página que o app entrega (NavigateToString: "data:text/html") e, dentro dela, o endereço de mentira; qualquer outra navegação é cancelada
            bool daInsignia = e.Uri.StartsWith(Origem + "/", StringComparison.Ordinal) || (!_paginaEntregue && e.Uri.StartsWith("data:text/html", StringComparison.Ordinal));
            if (!daInsignia) e.Cancel = true; else _paginaEntregue = true;
        };
        web.NewWindowRequested += (_, e) => e.Handled = true;
        web.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        web.DownloadStarting += (_, e) => e.Cancel = true;
        web.NavigationCompleted += (_, e) => { Marcar("navegacao_completa"); if (!e.IsSuccess) Falhar($"a navegação falhou ({e.WebErrorStatus})"); };
        web.ProcessFailed += (_, e) => Falhar($"o processo do navegador caiu ({e.ProcessFailedKind})");
        web.WebMessageReceived += AoReceberMensagem;
    }

    /// <summary>Serve a página e as camadas da memória do exe; qualquer outro pedido (inclusive de fora) recebe 404 e nada sai pela rede.</summary>
    void AoPedirRecurso(object? remetente, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (_ambiente == null) return;
        if (ArquivoDeMedida != null) Marcar("pedido " + e.Request.Uri.Split('/').Last());
        if (_tPagina == 0) _tPagina = _relogio.ElapsedMilliseconds; // o primeiro pedido da página: o navegador já subiu e está carregando
        byte[]? bytes = null;
        string caminho = "";
        if (e.Request.Uri.StartsWith(Origem + "/", StringComparison.Ordinal) && e.Request.Method == "GET" && Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri))
        {
            caminho = Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/');
            bytes = LerDaFonte(caminho);
        }
        e.Response = bytes == null
            ? _ambiente.CreateWebResourceResponse(null, 404, "Not Found", "Cache-Control: no-store")
            : _ambiente.CreateWebResourceResponse(new MemoryStream(bytes), 200, "OK", $"Content-Type: {InsigniasEmbutidas.TipoDe(caminho)}\r\nAccess-Control-Allow-Origin: *\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
    }

    /// <summary>
    /// <c>&lt;id&gt;/&lt;arquivo&gt;</c> vem da fonte das insígnias (embutida ou pacote baixado; spec 043), que só mexe na memória; o motor (<c>motor/...</c>) continua só no exe. O caminho vem da
    /// página, então a fonte também confere o nome do arquivo.
    /// </summary>
    static byte[]? LerDaFonte(string caminho)
    {
        int barra = caminho.IndexOf('/');
        if (barra > 0 && caminho[..barra] != "motor")
        {
            // o pacote é plano (spec 043, 4): <id>/<arquivo>. Com subpasta, se o id é de uma insígnia da fonte, é 404; nunca cai no exe, que serviria o arquivo embutido no lugar do pacote
            if (barra == caminho.LastIndexOf('/') && barra < caminho.Length - 1) return FonteDeInsignias.Atual.Arquivo(caminho[..barra], caminho[(barra + 1)..]);
            if (CatalogoDeInsignias.Conhece(caminho[..barra])) return null;
        }
        return InsigniasEmbutidas.LerRecurso(caminho);
    }

    void AoReceberMensagem(object? remetente, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (e.Source != "about:blank" && !e.Source.StartsWith(Origem + "/", StringComparison.Ordinal)) return; // a página entregue por NavigateToString se apresenta como about:blank
        try
        {
            using var documento = JsonDocument.Parse(e.WebMessageAsJson);
            string tipo = documento.RootElement.TryGetProperty("tipo", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
            switch (tipo)
            {
                case "marcas": // só a insígnia do cartão: os tempos de dentro da página, em ms desde que ela recebeu os dados
                    string etapas = _adotada ? "navegador aquecido" : $"ambiente {_tAmbiente}, navegador {_tControle - _tAmbiente}, página {_tPagina - _tControle}, scripts {_tIniciada - _tPagina}";
                    Log.Info($"Insígnia: abertura em {_relogio.ElapsedMilliseconds} ms ({etapas}; "
                        + $"na página: montagem {Marca(documento.RootElement, "montou")}, imagens {Marca(documento.RootElement, "decodificou")}, 1º quadro {Marca(documento.RootElement, "quadro")}).");
                    break;
                case "iniciada":
                    Marcar("pagina_iniciada");
                    _tIniciada = _relogio.ElapsedMilliseconds;
                    if (_fichario) { _iniciada.TrySetResult(); PaginaPronta?.Invoke(); }
                    else
                    {
                        if (_revelacao != null) EnviarRevelacao(); else if (!_aquecendo) EnviarInsignia(); // aquecendo, ainda não há insígnia: ela vai quando um cartão adotar a página
                        _iniciada.TrySetResult();
                    }
                    if (!_aquecendo) _web?.Focus(); // a janela acabou de abrir: o teclado (Esc) já vale na insígnia (aquecendo, o foco não é para um navegador escondido)
                    else if (_web != null) { _web.Visible = false; Log.Info($"Insígnia: página aquecida em {_relogio.ElapsedMilliseconds} ms."); } // carregou: daqui em diante o navegador fica escondido e não pinta nada (escondido desde o início, o carregamento não andava)
                    break;
                case "aberta": Marcar("aberta"); Aberta?.Invoke(); break;
                case "medida": if (documento.RootElement.TryGetProperty("medida", out var medida)) GravarMedida(medida); break;
                case "vista":
                    if (RevelacaoDeInsignias.IdsDaVista(documento.RootElement) is { Count: > 0 } vistas) Vista?.Invoke(vistas);
                    break;
                case "fechar": PedeFechar?.Invoke(); break;
                case "abrir" or "usar" when _fichario:
                    // o id vem da página: só vale texto que o app conhece (o fichário confere de novo se a pessoa pode ver essa insígnia)
                    if (documento.RootElement.TryGetProperty("id", out var idJson) && idJson.ValueKind == JsonValueKind.String && idJson.GetString() is { } id && CatalogoDeInsignias.Conhece(id))
                    { if (tipo == "abrir") PedeAbrir?.Invoke(id); else PedeUsar?.Invoke(id); }
                    break;
                case "virar" when _fichario:
                    // o app confere o lugar (FicharioDeInsignias.NovasParaVirar): aqui só vale um inteiro não negativo, ou "todas"
                    if (documento.RootElement.TryGetProperty("todas", out var todas) && todas.ValueKind == JsonValueKind.True) PedeVirar?.Invoke(-1);
                    else if (documento.RootElement.TryGetProperty("posicao", out var lugar) && lugar.ValueKind == JsonValueKind.Number && lugar.TryGetInt32(out var indice) && indice >= 0) PedeVirar?.Invoke(indice);
                    break;
                case "erro":
                    string texto = documento.RootElement.TryGetProperty("texto", out var x) && x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : "";
                    Log.Info($"Insígnia: erro na página ({(texto.Length > 160 ? texto[..160] : texto)}).");
                    break;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { /* mensagem que o motor não manda: ignora */ }
    }

    static string Marca(JsonElement raiz, string nome) => raiz.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.Number ? $"{v.GetDouble():0}" : "?";

    void EnviarInsignia()
    {
        if (_web?.CoreWebView2 == null || _dados == null) return;
        var mensagem = new JsonObject
        {
            ["tipo"] = "insignia",
            ["manifest"] = JsonNode.Parse(_dados.ManifestoJson),
            ["base"] = $"{Origem}/{_dados.Id}/",
            ["leve"] = _leve,
            ["fundo"] = $"#{_fundo.R:x2}{_fundo.G:x2}{_fundo.B:x2}",
            ["som"] = _som,
        };
        if (ArquivoDeMedida != null) mensagem["medir"] = true;
        _web.CoreWebView2.PostWebMessageAsJson(mensagem.ToJsonString());
    }

    void EnviarRevelacao()
    {
        if (_web?.CoreWebView2 == null || _revelacao == null) return;
        _web.CoreWebView2.PostWebMessageAsJson(RevelacaoDeInsignias.Mensagem(_revelacao, _leve, _fundo));
    }

    /// <summary>Liga ou desliga o modo leve (sem foil, efeitos animados nem partículas) com a insígnia aberta.</summary>
    public void DefinirLeve(bool leve)
    {
        _leve = leve;
        if (_iniciada.Task.IsCompleted && _web?.CoreWebView2 != null)
            _web.CoreWebView2.PostWebMessageAsJson(new JsonObject { ["tipo"] = "leve", ["leve"] = leve }.ToJsonString());
    }

    /// <summary>O tema do app mudou com a insígnia aberta: o fundo da página e o da WebView2 acompanham o do cartão.</summary>
    public void DefinirFundo(Color fundo)
    {
        if (fundo == _fundo) return;
        _fundo = fundo;
        if (_web == null) return;
        _web.DefaultBackgroundColor = fundo;
        if (_iniciada.Task.IsCompleted && _web.CoreWebView2 != null)
            _web.CoreWebView2.PostWebMessageAsJson(new JsonObject { ["tipo"] = "fundo", ["fundo"] = $"#{fundo.R:x2}{fundo.G:x2}{fundo.B:x2}" }.ToJsonString());
    }

    void Falhar(string motivo)
    {
        if (_falhou || _descartada) return;
        _falhou = true;
        Log.Info($"Insígnia: a WebView2 não abriu a insígnia ({motivo}); o cartão volta ao desenho simples.");
        Falhou?.Invoke(motivo);
    }

    // ---- só testes (STREEMU_TEST_INSIGNIA_FOTO, ver CartaoDaInsignia): foto do conteúdo da WebView2 (a foto da janela do WinForms não pega o navegador) e um script de teste

    public async Task FotografarAsync(string arquivo)
    {
        if (_web?.CoreWebView2 is not { } web) return;
        await using var saida = File.Create(arquivo);
        await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, saida);
    }

    public Task<string> ExecutarAsync(string script) => _web?.CoreWebView2 is { } web ? web.ExecuteScriptAsync(script) : Task.FromResult("");

    public void Dispose()
    {
        if (_descartada) return;
        _descartada = true;
        _pulsoDaTela?.Dispose(); _pulsoDaTela = null;
        if (ReferenceEquals(_aquecida, this)) { _aquecida = null; _validade?.Stop(); }
        var web = _web;
        _web = null;
        if (web != null)
        {
            try { _pai.Controls.Remove(web); } catch (Exception) { /* a janela já está fechando */ }
            try { web.Dispose(); } catch (Exception) { /* o navegador já caiu */ }
            _vivas--;
        }
        _ambiente = null;
        if (_pastaTemporaria is { } pasta && _vivas <= 0) _ = ApagarAsync(pasta); // com outro navegador vivo na mesma pasta (a página aquecida), quem sair por último apaga
    }

    /// <summary>O navegador ainda segura a pasta por um instante depois do Dispose: tenta algumas vezes e desiste sem avisar (sobra de teste em pasta temporária).</summary>
    static async Task ApagarAsync(string pasta)
    {
        for (int i = 0; i < 6; i++)
        {
            await Task.Delay(1000);
            try { if (Directory.Exists(pasta)) Directory.Delete(pasta, recursive: true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* ainda em uso */ }
        }
    }
}

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Streemu.Util;

namespace Streemu.Ui.Insignias;

/// <summary>
/// A insígnia interativa de uma insígnia (spec 042, seção Insígnias): uma WebView2 dentro da janela do <see cref="CartaoDaInsignia"/> que roda o motor de insígnias (Insignias/motor/).
/// Vive só enquanto a insígnia está aberta: nasce no <see cref="IniciarAsync"/> e o <see cref="Dispose"/> encerra o navegador junto, sem nada em segundo plano.
/// O que a protege: a página e as camadas saem do exe pela memória (<see cref="InsigniasEmbutidas"/>; nada vai a disco e nenhum pedido sai pela rede, tudo que não é da insígnia recebe 404);
/// só navega no próprio endereço, sem janela nova, download, permissão, menu de contexto, DevTools nem atalhos do navegador. Qualquer falha avisa pelo <see cref="Falhou"/> e o
/// cartão volta ao desenho em GDI; nunca vira janela de erro.
/// Uso: <c>var c = new InsigniaInterativa(janela); c.PedeFechar += ...; c.Falhou += ...; _ = c.IniciarAsync(dados, Theme.SurfaceRaised, leve);</c>
/// </summary>
internal sealed class InsigniaInterativa : IDisposable
{
    /// <summary>O endereço de mentira de onde a página "vem". <c>.invalid</c> nunca resolve na rede: se a interceptação falhasse, nada sairia do PC.</summary>
    const string Servidor = "insignia.streemu.invalid";
    const string Origem = "https://" + Servidor;
    static readonly TimeSpan TempoParaIniciar = TimeSpan.FromSeconds(10);

    static bool? _runtimeDisponivel;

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

    readonly Control _pai;
    readonly TaskCompletionSource _iniciada = new(TaskCreationOptions.RunContinuationsAsynchronously);
    WebView2? _web;
    CoreWebView2Environment? _ambiente;
    string? _pastaTemporaria;
    CatalogoDeInsignias.DadosDaInsignia? _dados;
    Color _fundo;
    bool _leve, _descartada, _falhou, _paginaEntregue;

    /// <summary>A pessoa pediu para fechar (X ou Esc da página). Chega na thread da tela.</summary>
    public event Action? PedeFechar;
    /// <summary>A abertura da insígnia terminou.</summary>
    public event Action? Aberta;
    /// <summary>A WebView2 não subiu ou caiu; o argumento é o motivo curto (vai ao log). Dispara uma vez, na thread da tela.</summary>
    public event Action<string>? Falhou;

    public InsigniaInterativa(Control pai) => _pai = pai;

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

    /// <summary>Cria a WebView2 dentro da janela e carrega a página; a insígnia é montada quando a página avisa que está pronta. Não lança: falha vira o evento <see cref="Falhou"/>.</summary>
    public async Task IniciarAsync(CatalogoDeInsignias.DadosDaInsignia dados, Color fundo, bool leve)
    {
        _dados = dados; _fundo = fundo; _leve = leve;
        try
        {
            if (Binarios.SubstituicaoLiberada && Environment.GetEnvironmentVariable("STREEMU_TEST_SEM_WEBVIEW2") == "falha") throw new InvalidOperationException("falha de teste"); // o caminho de volta com a janela já aberta
            Marcar("inicio");
            IniciarPulsoDaTela();
            var pasta = PastaDeDados(out _pastaTemporaria);
            _ambiente = await CoreWebView2Environment.CreateAsync(null, pasta, new CoreWebView2EnvironmentOptions { Language = "pt-BR" });
            if (_descartada) return;
            Marcar("ambiente_criado");
            _web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = fundo, AccessibleName = CatalogoDeInsignias.Nome(dados.Id), TabStop = true };
            _pai.Controls.Add(_web);
            await _web.EnsureCoreWebView2Async(_ambiente);
            if (_descartada) return;
            Marcar("webview_pronta");
            Configurar(_web.CoreWebView2);
            Marcar("navegar");
            _web.CoreWebView2.NavigateToString(PaginaComEndereco());
            if (await Task.WhenAny(_iniciada.Task, Task.Delay(TempoParaIniciar)) != _iniciada.Task && !_descartada) Falhar("a página da insígnia não respondeu a tempo");
        }
        catch (Exception e)
        {
            if (!_descartada) Falhar($"{e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>
    /// A página (<c>motor/pagina.html</c>) com os endereços relativos trocados pelo endereço de mentira. Ela é entregue por <c>NavigateToString</c> e não por <c>Navigate</c> em
    /// <c>https://insignia.streemu.invalid/...</c>: medido em 2026-12-02, navegar para esse endereço a partir do <c>about:blank</c> inicial leva a WebView2 a abrir um processo de renderização novo
    /// e a página só começava a carregar uns 2 s depois do clique (a resposta da página saía em 13 ms; o primeiro pedido do CSS, 2 s depois). Com <c>NavigateToString</c> ela reaproveita o
    /// processo que já está de pé e começa em ~0,25 s. As camadas continuam saindo do endereço de mentira (<see cref="AoPedirRecurso"/>), por isso a política de conteúdo passa a citá-lo.
    /// </summary>
    internal static string PaginaComEndereco()
    {
        var html = System.Text.Encoding.UTF8.GetString(InsigniasEmbutidas.LerRecurso("motor/pagina.html") ?? throw new InvalidOperationException("motor/pagina.html não está no exe"));
        html = Regex.Replace(html, @"(<(?:link|script)\b[^>]*?\b(?:href|src)="")([a-z0-9._-]+"")", $"$1{Origem}/motor/$2");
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
        byte[]? bytes = null;
        string caminho = "";
        if (e.Request.Uri.StartsWith(Origem + "/", StringComparison.Ordinal) && e.Request.Method == "GET" && Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri))
        {
            caminho = Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/');
            bytes = InsigniasEmbutidas.LerRecurso(caminho);
        }
        e.Response = bytes == null
            ? _ambiente.CreateWebResourceResponse(null, 404, "Not Found", "Cache-Control: no-store")
            : _ambiente.CreateWebResourceResponse(new MemoryStream(bytes), 200, "OK", $"Content-Type: {InsigniasEmbutidas.TipoDe(caminho)}\r\nAccess-Control-Allow-Origin: *\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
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
                case "iniciada":
                    Marcar("pagina_iniciada");
                    EnviarInsignia();
                    _iniciada.TrySetResult();
                    _web?.Focus(); // a janela acabou de abrir: o teclado (Esc) já vale na insígnia
                    break;
                case "aberta": Marcar("aberta"); Aberta?.Invoke(); break;
                case "medida": if (documento.RootElement.TryGetProperty("medida", out var medida)) GravarMedida(medida); break;
                case "fechar": PedeFechar?.Invoke(); break;
                case "erro":
                    string texto = documento.RootElement.TryGetProperty("texto", out var x) && x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : "";
                    Log.Info($"Insígnia: erro na página ({(texto.Length > 160 ? texto[..160] : texto)}).");
                    break;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { /* mensagem que o motor não manda: ignora */ }
    }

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
        };
        if (ArquivoDeMedida != null) mensagem["medir"] = true;
        _web.CoreWebView2.PostWebMessageAsJson(mensagem.ToJsonString());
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
        var web = _web;
        _web = null;
        if (web != null)
        {
            try { _pai.Controls.Remove(web); } catch (Exception) { /* a janela já está fechando */ }
            try { web.Dispose(); } catch (Exception) { /* o navegador já caiu */ }
        }
        _ambiente = null;
        if (_pastaTemporaria is { } pasta) _ = ApagarAsync(pasta);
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

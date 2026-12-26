using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using Streemu.Util;

namespace Streemu.Ui.Web;

/// <summary>Como a instalação do WebView2 terminou. Lista fechada: o código vai para o log e a telemetria (docs/TELEMETRIA.md).</summary>
internal enum ResultadoDaInstalacao { Instalado, SemInternet, BaixarFalhou, Tempo, Assinatura, Bloqueado, UacCancelado, InstaladorFalhou, RuntimeAusente, Desistiu }

internal enum EtapaDaInstalacao { Baixando, Conferindo, Instalando }

internal readonly record struct AndamentoDaInstalacao(EtapaDaInstalacao Etapa, int? Porcento = null);

/// <summary>Os prazos da instalação. Os testes encurtam.</summary>
internal sealed record PrazosDaInstalacao(TimeSpan Baixar, TimeSpan Instalar, TimeSpan Detectar, TimeSpan Intervalo)
{
    public static readonly PrazosDaInstalacao Padrao = new(TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(500));
}

/// <summary>
/// Instala o WebView2 Runtime sem sair do app (spec 053, 4.10), sem janela: baixa o Evergreen Bootstrapper oficial, confere que é da Microsoft, roda silencioso e pergunta ao PC se o runtime
/// apareceu. O código de saída do instalador só dá o motivo da falha; quem decide é a detecção. Nunca lança (vira <see cref="ResultadoDaInstalacao"/>) e nunca mata o instalador que já está
/// rodando: cortar uma instalação no meio é pior que deixá-la terminar.
/// </summary>
internal sealed class InstaladorDoWebView2
{
    /// <summary>O endereço oficial do Evergreen Bootstrapper (~2 MB); redireciona para o CDN de entrega da Microsoft.</summary>
    public const string Endereco = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";
    public const string PrefixoDaPasta = "streemu-webview2-setup-";
    public const string NomeDoArquivo = "MicrosoftEdgeWebview2Setup.exe";
    public const string Argumentos = "/silent /install";
    public const long TetoDoDownload = 20 * 1024 * 1024;

    readonly Func<string, IProgress<int>, CancellationToken, Task> _baixar;
    readonly Func<FileStream, bool> _conferir;
    readonly Func<string, Task<int>> _executar;
    readonly Func<bool> _detectar;
    readonly PrazosDaInstalacao _prazos;
    readonly string _raiz;
    volatile Task<int>? _emExecucao;

    /// <param name="baixar">Grava o instalador no caminho dado, com o andamento em %.</param>
    /// <param name="conferir">A assinatura do arquivo, que fica aberto até o processo iniciar.</param>
    /// <param name="executar">Inicia o instalador (lança já na chamada se o Windows recusar) e devolve a espera do código de saída.</param>
    /// <param name="detectar">O runtime existe neste PC?</param>
    public InstaladorDoWebView2(Func<string, IProgress<int>, CancellationToken, Task> baixar, Func<FileStream, bool> conferir, Func<string, Task<int>> executar,
        Func<bool> detectar, PrazosDaInstalacao? prazos = null, string? raizTemporaria = null)
    {
        (_baixar, _conferir, _executar, _detectar) = (baixar, conferir, executar, detectar);
        _prazos = prazos ?? PrazosDaInstalacao.Padrao;
        _raiz = raizTemporaria ?? Path.GetTempPath();
    }

    /// <summary>O instalador iniciado (o app pode ter deixado de esperar por ele, por prazo ou cancelamento).</summary>
    public Task? EmExecucao => _emExecucao;

    public static string Codigo(ResultadoDaInstalacao r) => r switch
    {
        ResultadoDaInstalacao.Instalado => "instalado",
        ResultadoDaInstalacao.SemInternet => "sem_internet",
        ResultadoDaInstalacao.BaixarFalhou => "baixar_falhou",
        ResultadoDaInstalacao.Tempo => "tempo",
        ResultadoDaInstalacao.Assinatura => "assinatura",
        ResultadoDaInstalacao.Bloqueado => "bloqueado",
        ResultadoDaInstalacao.UacCancelado => "uac_cancelado",
        ResultadoDaInstalacao.InstaladorFalhou => "instalador_falhou",
        ResultadoDaInstalacao.RuntimeAusente => "runtime_ausente",
        ResultadoDaInstalacao.Desistiu => "desistiu",
        _ => throw new ArgumentOutOfRangeException(nameof(r)),
    };

    /// <summary>
    /// O instalador de verdade. Com <c>STREEMU_TEST_SEM_WEBVIEW2=1</c> (só em Debug ou teste) é uma simulação: nada é baixado nem executado, o andamento passa em passos curtos e termina em
    /// <c>runtime_ausente</c>, porque o PC continua "sem" o runtime. Dá para ver o cartão no app de teste sem tocar no Windows.
    /// </summary>
    public static InstaladorDoWebView2 DeVerdade()
    {
        if (Binarios.SubstituicaoLiberada && Environment.GetEnvironmentVariable("STREEMU_TEST_SEM_WEBVIEW2") == "1") return Simulado();
        return new InstaladorDoWebView2(
            (destino, andamento, token) => BaixarAsync(new HttpClientHandler { UseCookies = false }, new Uri(Endereco), destino, andamento, token),
            AssinaturaMicrosoft.Conferir, Executar, AmbienteWeb.PerguntarAoPc);
    }

    static InstaladorDoWebView2 Simulado() => new(
        async (destino, andamento, token) =>
        {
            for (int p = 0; p <= 100; p += 20) { andamento.Report(p); await Task.Delay(150, token); }
            await File.WriteAllTextAsync(destino, "simulacao", token); // o passo da assinatura abre o arquivo; este nunca é executado
        },
        _ => { Thread.Sleep(300); return true; },
        async _ => { await Task.Delay(1500); return 0; },
        () => false,
        PrazosDaInstalacao.Padrao with { Detectar = TimeSpan.FromSeconds(1), Intervalo = TimeSpan.FromMilliseconds(200) });

    public Task<ResultadoDaInstalacao> InstalarAsync(IProgress<AndamentoDaInstalacao>? andamento, CancellationToken token) => Task.Run(async () =>
    {
        int? saida = null;
        ResultadoDaInstalacao r;
        try { r = await Passos(andamento, token, s => saida = s); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { r = ResultadoDaInstalacao.Desistiu; }
        catch (Exception) { r = ResultadoDaInstalacao.InstaladorFalhou; }
        Log.Info($"WebView2: instalação {Codigo(r)}{(saida is { } numero ? $", saída {numero}" : "")}."); // só o código e o número: sem caminho nem mensagem
        return r;
    });

    async Task<ResultadoDaInstalacao> Passos(IProgress<AndamentoDaInstalacao>? andamento, CancellationToken token, Action<int> anotarSaida)
    {
        if (token.IsCancellationRequested) return ResultadoDaInstalacao.Desistiu;
        if (Detectar()) return ResultadoDaInstalacao.Instalado; // instalou por fora (pela página da Microsoft): nada a baixar
        if (_emExecucao is { IsCompleted: false } rodando) // o de antes ainda trabalha (o prazo passou ou a pessoa cancelou): espera por ele em vez de abrir outro por cima
        {
            andamento?.Report(new(EtapaDaInstalacao.Instalando));
            return await EsperarInstaladorAsync(rodando, token, anotarSaida);
        }
        ApagarSobras();
        string pasta = Path.Combine(_raiz, PrefixoDaPasta + Guid.NewGuid().ToString("N")); // pasta nova: nenhuma DLL plantada ao lado do exe
        try
        {
            Directory.CreateDirectory(pasta);
            string exe = Path.Combine(pasta, NomeDoArquivo);
            andamento?.Report(new(EtapaDaInstalacao.Baixando, 0));
            using (var prazo = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                prazo.CancelAfter(_prazos.Baixar);
                try { await _baixar(exe, new Porcento(andamento), prazo.Token).WaitAsync(prazo.Token); }
                catch (OperationCanceledException) { return token.IsCancellationRequested ? ResultadoDaInstalacao.Desistiu : ResultadoDaInstalacao.Tempo; }
                catch (HttpRequestException e) when (e.StatusCode == null && e.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError) { return ResultadoDaInstalacao.SemInternet; }
                catch (Exception) { return token.IsCancellationRequested ? ResultadoDaInstalacao.Desistiu : ResultadoDaInstalacao.BaixarFalhou; }
            }
            token.ThrowIfCancellationRequested();

            andamento?.Report(new(EtapaDaInstalacao.Conferindo));
            FileStream aberto;
            try { aberto = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read); } // ninguém escreve nem troca daqui até o processo iniciar
            catch (Exception) { return ResultadoDaInstalacao.Bloqueado; } // o antivírus levou o arquivo
            Task<int> execucao;
            using (aberto)
            {
                bool autentico;
                try { autentico = _conferir(aberto); }
                catch (Exception) { autentico = false; }
                if (!autentico) return ResultadoDaInstalacao.Assinatura;
                token.ThrowIfCancellationRequested();
                andamento?.Report(new(EtapaDaInstalacao.Instalando));
                try { _emExecucao = execucao = _executar(exe); }
                catch (Win32Exception e) { return e.NativeErrorCode == 1223 ? ResultadoDaInstalacao.UacCancelado : ResultadoDaInstalacao.Bloqueado; }
                catch (Exception) { return ResultadoDaInstalacao.Bloqueado; }
            }

            return await EsperarInstaladorAsync(execucao, token, anotarSaida);
        }
        finally { Apagar(pasta); }
    }

    async Task<ResultadoDaInstalacao> EsperarInstaladorAsync(Task<int> execucao, CancellationToken token, Action<int> anotarSaida)
    {
        int? saida = null;
        try { saida = await execucao.WaitAsync(_prazos.Instalar, token); anotarSaida(saida.Value); }
        catch (TimeoutException) { return ResultadoDaInstalacao.Tempo; }
        catch (OperationCanceledException) { return ResultadoDaInstalacao.Desistiu; }
        catch (Exception) { /* a espera falhou: a detecção decide */ }

        var relogio = Stopwatch.StartNew();
        while (true)
        {
            if (Detectar()) return ResultadoDaInstalacao.Instalado;
            if (relogio.Elapsed >= _prazos.Detectar) break;
            await Task.Delay(_prazos.Intervalo, token);
        }
        return saida == 0 ? ResultadoDaInstalacao.RuntimeAusente : ResultadoDaInstalacao.InstaladorFalhou;
    }

    bool Detectar()
    {
        try { return _detectar(); }
        catch (Exception) { return false; }
    }

    void ApagarSobras()
    {
        try { foreach (var velha in Directory.GetDirectories(_raiz, PrefixoDaPasta + "*")) Apagar(velha); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* sem as sobras o fluxo segue */ }
    }

    static void Apagar(string pasta)
    {
        try { if (Directory.Exists(pasta)) Directory.Delete(pasta, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* o instalador ainda usa o arquivo: a próxima tentativa apaga */ }
    }

    /// <summary>Baixa por HTTPS, sem cabeçalho que identifique a pessoa, com teto de tamanho. A URL final (depois dos redirecionamentos) também precisa ser HTTPS.</summary>
    internal static async Task BaixarAsync(HttpMessageHandler transporte, Uri endereco, string destino, IProgress<int>? andamento, CancellationToken token)
    {
        using var http = new HttpClient(transporte, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan }; // o prazo é do token
        using var resposta = await http.GetAsync(endereco, HttpCompletionOption.ResponseHeadersRead, token);
        resposta.EnsureSuccessStatusCode();
        if (resposta.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps) throw new InvalidDataException("endereço final sem HTTPS");
        long? total = resposta.Content.Headers.ContentLength;
        if (total > TetoDoDownload) throw new InvalidDataException("arquivo grande demais");
        using var origem = await resposta.Content.ReadAsStreamAsync(token);
        using var arquivo = new FileStream(destino, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var bloco = new byte[81920];
        long lidos = 0;
        int n;
        while ((n = await origem.ReadAsync(bloco, token)) > 0)
        {
            lidos += n;
            if (lidos > TetoDoDownload) throw new InvalidDataException("arquivo grande demais");
            await arquivo.WriteAsync(bloco.AsMemory(0, n), token);
            if (total > 0) andamento?.Report((int)Math.Min(100, lidos * 100 / total.Value));
        }
        if (lidos == 0 || (total is { } esperado && lidos != esperado)) throw new InvalidDataException("download incompleto");
    }

    internal static Task<int> Executar(string exe)
    {
        // UseShellExecute=false e nada de pedir administrador: sem elevação, o instalador da Microsoft instala por usuário
        var processo = Process.Start(new ProcessStartInfo(exe, Argumentos) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory })
            ?? throw new InvalidOperationException("o Windows não iniciou o instalador");
        return Esperar(processo);

        static async Task<int> Esperar(Process p)
        {
            using (p) { await p.WaitForExitAsync().ConfigureAwait(false); return p.ExitCode; }
        }
    }

    sealed class Porcento(IProgress<AndamentoDaInstalacao>? destino) : IProgress<int>
    {
        int _ultimo = -1;
        public void Report(int valor)
        {
            if (valor == _ultimo) return;
            _ultimo = valor;
            destino?.Report(new(EtapaDaInstalacao.Baixando, valor));
        }
    }
}

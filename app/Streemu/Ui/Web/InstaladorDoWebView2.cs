using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using Streemu.Util;

namespace Streemu.Ui.Web;

/// <summary>Como a instalação do WebView2 terminou. Lista fechada: o código vai para o log e a telemetria (docs/TELEMETRIA.md).</summary>
internal enum ResultadoDaInstalacao { Instalado, SemInternet, BaixarFalhou, Tempo, Assinatura, Bloqueado, UacCancelado, InstaladorFalhou, RuntimeAusente, Desistiu, SemEspaco, ConsertoFalhou, NaoAbriu, SemConserto }

/// <summary>Na ordem em que acontecem: a lista do cartão conta como feito o que vem antes da etapa informada.</summary>
internal enum EtapaDaInstalacao { Baixando, Conferindo, PedindoPermissao, Instalando, Verificando }

/// <param name="Conserto">A etapa é da execução com administrador (spec 053, 4.14).</param>
/// <param name="JaRodando">Há quanto tempo o processo do instalador roda: ao esperar de novo por ele, o tempo na tela continua do começo de verdade.</param>
internal readonly record struct AndamentoDaInstalacao(EtapaDaInstalacao Etapa, int? Porcento = null, bool Conserto = false, TimeSpan? JaRodando = null);

/// <summary>Os prazos da instalação. Os testes encurtam.</summary>
internal sealed record PrazosDaInstalacao(TimeSpan Baixar, TimeSpan Instalar, TimeSpan Detectar, TimeSpan Intervalo)
{
    public static readonly PrazosDaInstalacao Padrao = new(TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(500));
}

/// <summary>O conserto de quando os arquivos do WebView2 sumiram (spec 053, 4.14).</summary>
/// <param name="Registro">O diagnóstico, só leitura.</param>
/// <param name="Elevar">Roda o instalador com o pedido de administrador do Windows; nulo = este caminho nunca pede (<c>--instalar-webview2</c>).</param>
internal sealed record ConsertoDoWebView2(RegistroOrfaoDoWebView2 Registro, Func<string, Task<int>>? Elevar);

/// <summary>
/// Instala o WebView2 Runtime sem sair do app (spec 053, 4.10), sem janela: baixa o Evergreen Bootstrapper oficial, confere que é da Microsoft, roda silencioso e pergunta ao PC se o runtime
/// apareceu. O código de saída do instalador só dá o motivo da falha; quem decide é a detecção. Nunca lança (vira <see cref="ResultadoDaInstalacao"/>) e nunca mata o instalador que já está
/// rodando: cortar uma instalação no meio é pior que deixá-la terminar. Com os arquivos sumidos e o registro dizendo que há runtime (4.14), o mesmo instalador roda com administrador, uma vez por clique.
/// </summary>
internal sealed class InstaladorDoWebView2
{
    /// <summary>O endereço oficial do Evergreen Bootstrapper (~2 MB); redireciona para o CDN de entrega da Microsoft.</summary>
    public const string Endereco = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";
    public const string PrefixoDaPasta = "streemu-webview2-setup-";
    public const string NomeDoArquivo = "MicrosoftEdgeWebview2Setup.exe";
    public const string Argumentos = "/silent /install";
    public const long TetoDoDownload = 20 * 1024 * 1024;
    /// <summary>0x80040828, a saída do instalador quando o registro diz que o runtime já está instalado.</summary>
    public const int JaInstalado = unchecked((int)0x80040828);
    /// <summary>0x80040902, a saída do instalador quando o disco enche (medido numa VM; só vale como falta de espaço se o livre confirmar).</summary>
    public const int SemEspacoNoInstalador = unchecked((int)0x80040902);
    /// <summary>Até quando um instalador (ou o pedido de administrador) segura a atualização automática do app.</summary>
    public static readonly TimeSpan TetoDaEspera = TimeSpan.FromMinutes(30);

    readonly Func<string, IProgress<int>, CancellationToken, Task> _baixar;
    readonly Func<FileStream, bool> _conferir;
    readonly Func<string, Task<int>> _executar;
    readonly Func<bool> _detectar;
    readonly PrazosDaInstalacao _prazos;
    readonly string _raiz;
    readonly ConsertoDoWebView2? _conserto;
    readonly EspacoDoWebView2? _espaco;
    readonly Func<TimeSpan> _agora;
    volatile Execucao? _emExecucao;

    /// <summary>Um instalador iniciado. <c>Pedido</c> é a chamada ao Windows (com administrador, ela só volta quando a pessoa responde) e <c>Saida</c> o código do processo.</summary>
    sealed class Execucao(Task pedido, Task<int> saida, bool elevada, TimeSpan inicio)
    {
        long _processoDesde = -1; // em ms do relógio; -1 = o processo ainda não começou
        public Task Pedido => pedido;
        public Task<int> Saida => saida;
        public bool Elevada => elevada;
        /// <summary>Quando a tentativa começou (com administrador, antes da resposta ao pedido).</summary>
        public TimeSpan Inicio => inicio;
        public bool TetoAvisado;
        public void ProcessoComecou(TimeSpan agora) => Interlocked.CompareExchange(ref _processoDesde, (long)agora.TotalMilliseconds, -1);
        public TimeSpan? ProcessoHa(TimeSpan agora) => Interlocked.Read(ref _processoDesde) is var desde and >= 0 ? agora - TimeSpan.FromMilliseconds(desde) : null;
    }

    /// <param name="baixar">Grava o instalador no caminho dado, com o andamento em %.</param>
    /// <param name="conferir">A assinatura do arquivo, que fica aberto (ninguém escreve nem apaga) até o processo terminar.</param>
    /// <param name="executar">Inicia o instalador (lança já na chamada se o Windows recusar) e devolve a espera do código de saída.</param>
    /// <param name="detectar">O runtime existe neste PC?</param>
    /// <param name="conserto">Nulo = não olha o registro nem pede administrador (simulação e testes).</param>
    /// <param name="espaco">Nulo = não mede o disco (simulação e testes).</param>
    public InstaladorDoWebView2(Func<string, IProgress<int>, CancellationToken, Task> baixar, Func<FileStream, bool> conferir, Func<string, Task<int>> executar,
        Func<bool> detectar, PrazosDaInstalacao? prazos = null, string? raizTemporaria = null, ConsertoDoWebView2? conserto = null, EspacoDoWebView2? espaco = null, Func<TimeSpan>? relogio = null)
    {
        _agora = relogio ?? (() => AmbienteWeb.Agora);
        (_baixar, _conferir, _executar, _detectar) = (baixar, conferir, executar, detectar);
        _prazos = prazos ?? PrazosDaInstalacao.Padrao;
        _raiz = raizTemporaria ?? Path.GetTempPath();
        (_conserto, _espaco) = (conserto, espaco);
    }

    /// <summary>O instalador iniciado ou o pedido de administrador aberto (o app pode ter deixado de esperar por ele, por prazo ou cancelamento). Termina com o processo ou com a recusa.</summary>
    public Task? EmExecucao => _emExecucao?.Saida;
    /// <summary>Há um instalador rodando ou um pedido de administrador aberto, com ou sem cartão esperando.</summary>
    public bool Rodando => _emExecucao is { Saida.IsCompleted: false };
    /// <summary>
    /// Há um instalador rodando ou um pedido de administrador aberto, com ou sem cartão esperando, e a atualização automática (que reabre o app) ainda espera por ele? Só até
    /// <see cref="TetoDaEspera"/>: um instalador preso não a segura para sempre.
    /// </summary>
    public bool SeguraAtualizacao
    {
        get
        {
            if (_emExecucao is not { Saida.IsCompleted: false } execucao) return false;
            if (_agora() - execucao.Inicio < TetoDaEspera) return true;
            if (!execucao.TetoAvisado)
            {
                execucao.TetoAvisado = true;
                Log.Info($"WebView2: o instalador passou de {TetoDaEspera.TotalMinutes:0} min; a atualização do app deixa de esperar por ele.");
            }
            return false;
        }
    }

    /// <summary>A última tentativa achou o registro de um runtime cujos arquivos sumiram.</summary>
    public bool OrfaDetectada { get; private set; }
    /// <summary>A última tentativa rodou o instalador com administrador.</summary>
    public bool ConsertoElevado { get; private set; }
    /// <summary>O que faltou no disco, quando a última tentativa deu <see cref="ResultadoDaInstalacao.SemEspaco"/>.</summary>
    public FaltaDeEspaco? FaltaDeEspaco { get; private set; }
    /// <summary>O registro órfão, como se sabe agora (lido uma vez e guardado).</summary>
    public ChaveDoWebView2 OrfaConhecida => _conserto?.Registro.Conhecido() ?? ChaveDoWebView2.Nenhuma;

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
        ResultadoDaInstalacao.SemEspaco => "sem_espaco",
        ResultadoDaInstalacao.ConsertoFalhou => "conserto_falhou",
        ResultadoDaInstalacao.NaoAbriu => "nao_abriu",
        ResultadoDaInstalacao.SemConserto => "sem_conserto",
        _ => throw new ArgumentOutOfRangeException(nameof(r)),
    };

    /// <summary>
    /// O instalador de verdade. Com <c>STREEMU_TEST_SEM_WEBVIEW2=1</c> (só em Debug ou teste) é uma simulação: nada é baixado nem executado, o andamento passa em passos curtos e termina em
    /// <c>runtime_ausente</c>, porque o PC continua "sem" o runtime. Dá para ver o cartão no app de teste sem tocar no Windows.
    /// </summary>
    /// <param name="podeElevar">Falso no <c>--instalar-webview2</c>: sem janela nem clique, nunca se pede administrador.</param>
    public static InstaladorDoWebView2 DeVerdade(bool podeElevar = true)
    {
        if (Binarios.SubstituicaoLiberada && Environment.GetEnvironmentVariable("STREEMU_TEST_SEM_WEBVIEW2") == "1") return Simulado();
        return new InstaladorDoWebView2(
            (destino, andamento, token) => BaixarAsync(new HttpClientHandler { UseCookies = false }, new Uri(Endereco), destino, andamento, token),
            AssinaturaMicrosoft.Conferir, Executar, AmbienteWeb.PerguntarAoPc,
            conserto: new(RegistroOrfaoDoWebView2.DoApp, podeElevar ? ExecutarElevado : null), espaco: EspacoDoWebView2.DeVerdade());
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
        (OrfaDetectada, ConsertoElevado, FaltaDeEspaco) = (false, false, null);
        try { r = await Passos(andamento, token, s => saida = s); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { r = ResultadoDaInstalacao.Desistiu; }
        catch (Exception) { r = ResultadoDaInstalacao.InstaladorFalhou; }
        // o disco encheu no meio: o motivo certo é o espaço, não o instalador nem o conserto
        if (saida == SemEspacoNoInstalador && r is ResultadoDaInstalacao.InstaladorFalhou or ResultadoDaInstalacao.ConsertoFalhou && _espaco?.FaltaDoInstalador() is { } falta)
            (FaltaDeEspaco, r) = (falta, ResultadoDaInstalacao.SemEspaco);
        _conserto?.Registro.Esquecer(); // a tentativa pode ter mudado o PC: a próxima pergunta lê de novo
        Log.Info($"WebView2: instalação {Codigo(r)}{(saida is { } numero ? $", saída {numero}" : "")}{(OrfaDetectada ? ", arquivos sumidos" : "")}{(ConsertoElevado ? ", com administrador" : "")}."); // só códigos e números: sem caminho nem mensagem
        return r;
    });

    async Task<ResultadoDaInstalacao> Passos(IProgress<AndamentoDaInstalacao>? andamento, CancellationToken token, Action<int> anotarSaida)
    {
        if (token.IsCancellationRequested) return ResultadoDaInstalacao.Desistiu;
        if (Detectar()) return ResultadoDaInstalacao.Instalado; // instalou por fora (pela página da Microsoft): nada a baixar
        var orfas = _conserto?.Registro.Diagnosticar() ?? ChaveDoWebView2.Nenhuma; // uma leitura por tentativa
        OrfaDetectada = orfas != ChaveDoWebView2.Nenhuma;
        bool consertarDireto = false;
        if (_emExecucao is { Saida.IsCompleted: false } rodando) // o de antes ainda trabalha ou o pedido segue aberto: espera por ele em vez de abrir outro por cima
        {
            andamento?.Report(new(rodando is { Elevada: true, Pedido.IsCompleted: false } ? EtapaDaInstalacao.PedindoPermissao : EtapaDaInstalacao.Instalando,
                Conserto: rodando.Elevada, JaRodando: rodando.ProcessoHa(_agora())));
            int? dele = null;
            var depois = await EsperarInstaladorAsync(rodando, andamento, token, s => { dele = s; anotarSaida(s); });
            if (rodando.Elevada) return DoConserto(depois);
            if (depois != ResultadoDaInstalacao.InstaladorFalhou || dele != JaInstalado || _conserto?.Elevar == null) return depois;
            consertarDireto = true; // o de antes, sem administrador, só podia dizer "já instalado": agora conserta
        }
        ApagarSobras();
        if (_espaco?.Falta() is not null)
        {
            _espaco.LimparSobras();
            if (_espaco.Falta() is { } aindaFalta) { FaltaDeEspaco = aindaFalta; return ResultadoDaInstalacao.SemEspaco; }
        }
        string pasta = Path.Combine(_raiz, PrefixoDaPasta + Guid.NewGuid().ToString("N")); // pasta nova: nenhuma DLL plantada ao lado do exe
        FileStream? aberto = null;
        Task<int>? iniciado = null; // o processo desta tentativa: o arquivo fica travado até ele terminar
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
            try { aberto = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read); } // ninguém escreve nem troca daqui até o processo terminar
            catch (Exception) { return ResultadoDaInstalacao.Bloqueado; } // o antivírus levou o arquivo
            bool autentico;
            try { autentico = _conferir(aberto); }
            catch (Exception) { autentico = false; }
            if (!autentico) return ResultadoDaInstalacao.Assinatura;
            token.ThrowIfCancellationRequested();

            // os arquivos sumiram e o registro do PC diz que há runtime: sem administrador o instalador recusa, então vai direto com ele
            if (_conserto?.Elevar != null && (consertarDireto || (orfas & ChaveDoWebView2.Maquina) != 0)) return await ConsertarAsync();

            andamento?.Report(new(EtapaDaInstalacao.Instalando));
            Task<int> processo;
            try { processo = _executar(exe); }
            catch (Exception e) { return Recusa(e); }
            var normal = new Execucao(Task.CompletedTask, processo, false, _agora());
            normal.ProcessoComecou(normal.Inicio);
            (_emExecucao, iniciado) = (normal, processo);
            int? saida = null;
            var r = await EsperarInstaladorAsync(_emExecucao, andamento, token, s => { saida = s; anotarSaida(s); });
            if (r != ResultadoDaInstalacao.InstaladorFalhou || saida != JaInstalado) return r;
            // "já instalado" sem o runtime: só o administrador resolve (uma vez, sem laço)
            if (_conserto?.Elevar != null) return await ConsertarAsync();
            Log.Info("WebView2: o instalador diz que já está instalado; consertar precisa de administrador, que aqui não se pede. O app oferece o conserto ao abrir.");
            return r;

            async Task<ResultadoDaInstalacao> ConsertarAsync()
            {
                token.ThrowIfCancellationRequested();
                // com administrador só com os arquivos comprovadamente sumidos, conferido agora: o WebView2 podia estar se atualizando, ou a leitura de antes estar errada
                if (Detectar()) return ResultadoDaInstalacao.Instalado;
                var agora = _conserto!.Registro.Diagnosticar();
                OrfaDetectada = agora != ChaveDoWebView2.Nenhuma;
                if ((agora & ChaveDoWebView2.Maquina) == 0)
                {
                    Log.Info("WebView2: não há registro do PC com os arquivos sumidos; não peço administrador.");
                    // sumidos só no registro da pessoa: o administrador não mexe nele, e dizer que o WebView2 está no PC seria falso
                    return OrfaDetectada ? ResultadoDaInstalacao.SemConserto : ResultadoDaInstalacao.NaoAbriu;
                }
                // a pasta é do Temp: com qualquer coisa além do instalador ali (uma DLL posta ao lado), não se pede administrador
                if (!SoOInstalador(pasta, exe))
                {
                    Log.Info("WebView2: há outra coisa na pasta do instalador; não peço administrador.");
                    return ResultadoDaInstalacao.Bloqueado;
                }
                andamento?.Report(new(EtapaDaInstalacao.PedindoPermissao, Conserto: true));
                // publicado antes de chamar o Windows: o Process.Start com "runas" só volta quando a pessoa responde, e uma segunda tentativa nesse meio tempo tem de esperar por esta
                var pedido = new Task<Task<int>>(() => _conserto!.Elevar!(exe));
                var execucao = new Execucao(pedido, pedido.Unwrap(), true, _agora());
                _ = pedido.ContinueWith(_ => execucao.ProcessoComecou(_agora()), CancellationToken.None,
                    TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                (_emExecucao, iniciado) = (execucao, execucao.Saida);
                pedido.Start(TaskScheduler.Default);
                return DoConserto(await EsperarInstaladorAsync(execucao, andamento, token, anotarSaida));
            }
        }
        finally { Soltar(iniciado, aberto, pasta); }
    }

    /// <summary>O Windows não iniciou: 1223 é a pessoa recusando o pedido de administrador.</summary>
    static ResultadoDaInstalacao Recusa(Exception e) => e is Win32Exception { NativeErrorCode: 1223 } ? ResultadoDaInstalacao.UacCancelado : ResultadoDaInstalacao.Bloqueado;

    static bool SoOInstalador(string pasta, string exe)
    {
        try { return Directory.GetFileSystemEntries(pasta) is [var unico] && unico.Equals(exe, StringComparison.OrdinalIgnoreCase); }
        catch (Exception) { return false; }
    }

    static ResultadoDaInstalacao DoConserto(ResultadoDaInstalacao r) => r == ResultadoDaInstalacao.InstaladorFalhou ? ResultadoDaInstalacao.ConsertoFalhou : r;

    /// <summary>Solta o arquivo e apaga a pasta quando o processo terminar (já, se terminou ou não chegou a rodar).</summary>
    static void Soltar(Task<int>? processo, FileStream? aberto, string pasta)
    {
        void Fechar() { aberto?.Dispose(); Apagar(pasta); }
        if (processo is { IsCompleted: false }) processo.ContinueWith(t => { _ = t.Exception; Fechar(); }, TaskScheduler.Default);
        else { _ = processo?.Exception; Fechar(); }
    }

    async Task<ResultadoDaInstalacao> EsperarInstaladorAsync(Execucao execucao, IProgress<AndamentoDaInstalacao>? andamento, CancellationToken token, Action<int> anotarSaida)
    {
        // primeiro a resposta ao pedido do Windows; cancelar larga a espera na hora, sem esperar a pessoa responder
        try { await execucao.Pedido.WaitAsync(_prazos.Instalar, token); }
        catch (TimeoutException) { return ResultadoDaInstalacao.Tempo; }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return ResultadoDaInstalacao.Desistiu; }
        catch (Exception e)
        {
            await ((Task)execucao.Saida).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing); // termina junto: solta o arquivo já
            return Recusa(e);
        }
        if (execucao.Elevada)
        {
            ConsertoElevado = true; // só agora o processo iniciou
            execucao.ProcessoComecou(_agora());
            andamento?.Report(new(EtapaDaInstalacao.Instalando, Conserto: true, JaRodando: execucao.ProcessoHa(_agora())));
        }

        int? saida = null;
        try { saida = await execucao.Saida.WaitAsync(_prazos.Instalar, token); anotarSaida(saida.Value); }
        catch (TimeoutException) { return ResultadoDaInstalacao.Tempo; }
        catch (OperationCanceledException) { return ResultadoDaInstalacao.Desistiu; }
        catch (Exception) { /* a espera falhou: a detecção decide */ }

        if (saida != null) andamento?.Report(new(EtapaDaInstalacao.Verificando, Conserto: execucao.Elevada)); // o processo saiu
        var relogio = Stopwatch.StartNew();
        while (true)
        {
            if (Detectar()) return ResultadoDaInstalacao.Instalado;
            if (saida == JaInstalado || relogio.Elapsed >= _prazos.Detectar) break; // "já instalado" não instalou nada: não adianta esperar aparecer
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

    static void Apagar(string pasta) => EspacoDoWebView2.Apagar(pasta); // o instalador ainda usa o arquivo: a próxima tentativa apaga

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
    }

    /// <summary>
    /// O próprio instalador, assinado pela Microsoft (é o nome que o pedido do Windows mostra), com administrador: o molde do <c>FirewallCheck.AllowThisApp</c>.
    /// </summary>
    internal static ProcessStartInfo PedidoElevado(string exe) =>
        new(exe, Argumentos) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Environment.SystemDirectory };

    /// <summary>Recusado o pedido, o Windows lança 1223 já na chamada.</summary>
    internal static Task<int> ExecutarElevado(string exe) =>
        Esperar(Process.Start(PedidoElevado(exe)) ?? throw new InvalidOperationException("o Windows não iniciou o instalador"));

    static async Task<int> Esperar(Process p)
    {
        using (p) { await p.WaitForExitAsync().ConfigureAwait(false); return p.ExitCode; }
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

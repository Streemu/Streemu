using Microsoft.Web.WebView2.Core;
using Streemu.Util;

namespace Streemu.Ui.Web;

/// <summary>A resposta do PC sobre o runtime: existe, falta, ou não deu para perguntar (o <c>WebView2Loader.dll</c> que não abriu, por exemplo).</summary>
internal enum RuntimeDoPc { Existe, Falta, SemResposta }

/// <summary>
/// O ambiente único da WebView2 do app (spec 048, 3.3): uma pasta de dados (UDF), um conjunto de argumentos e uma só <see cref="Task"/> que cria o <see cref="CoreWebView2Environment"/>.
/// A insígnia interativa, a revelação, o Fichário e (na F2) a casca web usam este ambiente; nunca haverá um segundo, porque a WebView2 recusa dois conjuntos de argumentos no mesmo UDF.
/// </summary>
internal static class AmbienteWeb
{
    /// <summary>
    /// Os argumentos do navegador, CONGELADOS. A carta única aberta pelo Perfil toca o ambiente sem clique dentro da página (o clique foi no app): sem isto o AudioContext nasce suspenso e não sai som.
    /// Não mude este texto: o exe antigo e o novo podem ficar vivos juntos (a guarda da spec 046 deixa o antigo rodando até a pessoa parar de transmitir ou assistir) e o
    /// <c>CreateAsync</c> falha quando o segundo pede argumentos diferentes dos do primeiro no mesmo UDF. Se for preciso mudar, mude também o nome da pasta do UDF (<see cref="NomeDaPasta"/>, que passa a ser
    /// <c>webview2-2</c> etc.), para a versão nova não dividir o navegador com a antiga.
    /// </summary>
    internal const string ArgumentosDoNavegador = "--autoplay-policy=no-user-gesture-required";

    /// <summary>O idioma do navegador (menus, páginas de erro, <c>navigator.language</c>).</summary>
    internal const string Idioma = "pt-BR";

    /// <summary>O nome da pasta de dados dentro do estado do app. Versionar junto com <see cref="ArgumentosDoNavegador"/>.</summary>
    internal const string NomeDaPasta = "webview2";

    static readonly object Trava = new();
    static Task<CoreWebView2Environment>? _tarefa;
    static string? _pastaTemporaria;
    static int _geracao;
    static readonly List<string> _orfas = []; // pastas temporárias de ambientes esquecidos com navegador ainda vivo
    static int _vivas; // navegadores vivos neste processo: a pasta temporária do teste só se apaga quando o último sai
    static RuntimeDoPc? _runtime;
    static TimeSpan _perguntadoEm;
    static bool _avisouSemResposta;

    /// <summary>A pergunta ao SDK. Só os testes trocam.</summary>
    internal static Func<string?> LerVersao = VersaoDeVerdade;
    static string? VersaoDeVerdade() => CoreWebView2Environment.GetAvailableBrowserVersionString();

    /// <summary>Quem cria o ambiente de verdade (pasta, argumentos). Só os testes trocam, para conferir o uso único sem o runtime.</summary>
    internal static Func<string, Task<CoreWebView2Environment>> Criador = CriarDeVerdade;

    static Task<CoreWebView2Environment> CriarDeVerdade(string pasta) =>
        CoreWebView2Environment.CreateAsync(null, pasta, new CoreWebView2EnvironmentOptions { Language = Idioma, AdditionalBrowserArguments = ArgumentosDoNavegador });

    /// <summary>
    /// O runtime da WebView2 existe neste PC? Vem com o Windows 11 e com o Edge, mas pode faltar (Windows 10 sem Edge, instalação cortada); sem ele a interface cai para o WinForms
    /// (o cartão da insígnia em GDI, a revelação simples, o rótulo no Fichário).
    /// STREEMU_TEST_SEM_WEBVIEW2=1 (só em Debug ou teste) finge que falta; =falha finge que ela falhou ao subir, com a janela já aberta (o caminho de volta nos dois casos).
    /// </summary>
    public static bool Disponivel()
    {
        if (FingeQueFalta) return false;
        return (_runtime ?? Guardar(Perguntar())) == RuntimeDoPc.Existe;
    }

    static RuntimeDoPc Guardar(RuntimeDoPc resposta)
    {
        _perguntadoEm = Agora;
        _runtime = resposta;
        return resposta;
    }

    /// <summary>O relógio monotônico das confirmações e da instalação.</summary>
    internal static TimeSpan Agora => TimeSpan.FromMilliseconds(Environment.TickCount64);
    /// <summary>Quando a resposta guardada foi lida (<see cref="Agora"/>).</summary>
    internal static TimeSpan PerguntadoEm => _perguntadoEm;
    /// <summary>A resposta guardada é "não deu para perguntar": o app não abre sozinho o cartão que instala.</summary>
    internal static bool SemRespostaConhecida => !FingeQueFalta && _runtime == RuntimeDoPc.SemResposta;

    /// <summary>Já se sabe que falta o runtime? Só lê o que foi perguntado antes, sem perguntar nem guardar nada (a telemetria lê de outra thread).</summary>
    internal static bool SemRuntimeConhecido => FingeQueFalta || _runtime is RuntimeDoPc.Falta or RuntimeDoPc.SemResposta;

    /// <summary>
    /// Esquece a resposta guardada e pergunta de novo ao PC (spec 053, 4.10: o runtime acabou de ser instalado com o app aberto). Chame da thread da tela, com o app parado.
    /// </summary>
    public static bool Reler()
    {
        Guardar(Perguntar());
        RegistroOrfaoDoWebView2.DoApp.Esquecer(); // o diagnóstico do registro também se relê (spec 053, 4.14)
        return Disponivel();
    }

    /// <summary>Pergunta ao PC agora, sem guardar: serve de qualquer thread (o instalador roda fora da tela) e não liga a casca no meio de uma live.</summary>
    public static bool PerguntarAoPc() => Perguntar() == RuntimeDoPc.Existe;

    /// <summary><see cref="PerguntarAoPc"/> separando "não existe" de "não consegui perguntar" (spec 053, 4.10). O tipo da exceção do segundo caso vai ao log uma vez por sessão.</summary>
    public static RuntimeDoPc Perguntar()
    {
        if (FingeQueFalta) return RuntimeDoPc.Falta;
        try { return string.IsNullOrEmpty(LerVersao()) ? RuntimeDoPc.Falta : RuntimeDoPc.Existe; }
        catch (WebView2RuntimeNotFoundException) { return RuntimeDoPc.Falta; }
        catch (Exception e) when (ArquivoDoRuntimeNaoAchado(e)) { return RuntimeDoPc.Falta; }
        catch (Exception e)
        {
            if (!_avisouSemResposta)
            {
                _avisouSemResposta = true;
                Log.Info($"[webview2] não deu para perguntar se o runtime existe ({e.GetType().Name}).");
            }
            return RuntimeDoPc.SemResposta;
        }
    }

    /// <summary>
    /// O Windows respondendo "arquivo não encontrado" (0x80070002) ou "caminho não encontrado" (0x80070003) ao SDK também é falta. O nome do arquivo separa isso de um assembly do app que não
    /// carregou (<c>FileNotFoundException</c> com o mesmo código, mas com <c>FileName</c>), e o <c>WebView2Loader.dll</c> ausente é <c>DllNotFoundException</c>, com outro código.
    /// </summary>
    static bool ArquivoDoRuntimeNaoAchado(Exception e) =>
        e is (FileNotFoundException { FileName: null or "" } or DirectoryNotFoundException or System.Runtime.InteropServices.COMException)
        && e.HResult is unchecked((int)0x80070002) or unchecked((int)0x80070003);

    internal static bool FingeQueFalta => Binarios.SubstituicaoLiberada && Environment.GetEnvironmentVariable("STREEMU_TEST_SEM_WEBVIEW2") == "1";

    /// <summary>
    /// Pasta de dados do navegador: dentro do estado do app, como o resto. STREEMU_NOSTATE=1 usa uma pasta temporária própria (apagada quando o último navegador sai);
    /// STREEMU_TEST_DIR usa uma dentro dele.
    /// </summary>
    internal static string PastaDeDados(out string? temporaria)
    {
        temporaria = null;
        if (Binarios.SubstituicaoLiberada && Environment.GetEnvironmentVariable("STREEMU_TEST_INSIGNIA_PERFIL") is { Length: > 0 } fixa) return fixa; // medição: o mesmo perfil entre as rodadas (perfil já usado, como no app instalado)
        if (Environment.GetEnvironmentVariable("STREEMU_NOSTATE") == "1") return temporaria = Path.Combine(Path.GetTempPath(), $"streemu-webview2-{Environment.ProcessId}");
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_DIR") is { Length: > 0 } teste) return Path.Combine(teste, NomeDaPasta);
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Streemu", NomeDaPasta);
    }

    /// <summary>
    /// O ambiente, criado uma vez (a mesma <see cref="Task"/> para quem chamar depois). Chame da thread da tela: a WebView2 pede a thread de interface na criação.
    /// Criação que falhou ou foi cancelada não fica guardada: a próxima chamada tenta de novo. Chame <see cref="Reservar"/> ANTES, para a pasta temporária não ser apagada no meio da criação.
    /// </summary>
    public static Task<CoreWebView2Environment> ObterAsync()
    {
        lock (Trava)
        {
            if (_tarefa is { } existente) return existente;
            var pasta = PastaDeDados(out var temporaria);
            // pasta temporária nova a cada geração: o ApagarAsync da anterior (até 6 s) nunca apaga a pasta de um ambiente criado depois
            if (temporaria != null) pasta = _pastaTemporaria = $"{temporaria}-{++_geracao}"; else _pastaTemporaria = null;
            Task<CoreWebView2Environment> nova;
            try { nova = Criador(pasta); }
            catch (Exception e) { nova = Task.FromException<CoreWebView2Environment>(e); }
            _tarefa = nova;
            _ = nova.ContinueWith(t =>
            {
                lock (Trava) { if (ReferenceEquals(_tarefa, t)) _tarefa = null; }
                _ = t.Exception; // observada: o erro chega a quem espera a tarefa
            }, TaskContinuationOptions.NotOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously);
            return nova;
        }
    }

    /// <summary>
    /// Esquece o ambiente guardado (a próxima <see cref="ObterAsync"/> cria outro). Para quando o ambiente guardado deixou de servir: o runtime Evergreen foi atualizado com o app aberto
    /// e o <c>EnsureCoreWebView2Async</c> recusou o ambiente antigo, ou o processo do navegador morreu. Antes cada janela criava o seu e a abertura seguinte já tentava de novo.
    /// </summary>
    public static void Esquecer()
    {
        string[]? apagar = null;
        lock (Trava) { apagar = EsquecerSemTrava(); }
        ApagarTodas(apagar);
    }

    /// <summary>
    /// Esquece o ambiente e, com pasta temporária, deixa a da geração velha na lista de órfãs: o navegador velho ainda pode segurá-la, então ela só é apagada quando o último sai
    /// (<see cref="Liberar"/>) ou já agora, se não há nenhum vivo. Chame com a trava.
    /// </summary>
    static string[]? EsquecerSemTrava()
    {
        _tarefa = null;
        if (_pastaTemporaria is { } velha) { _orfas.Add(velha); _pastaTemporaria = null; }
        if (_vivas > 0 || _orfas.Count == 0) return null;
        var lista = _orfas.ToArray(); _orfas.Clear();
        return lista;
    }

    static void ApagarTodas(string[]? pastas) { if (pastas != null) foreach (var p in pastas) _ = ApagarAsync(p); }

    /// <summary>O processo do navegador caiu. Se ele saiu (<c>BrowserProcessExited</c>) o ambiente guardado está velho: esquece, quando não há outro navegador vivo (o que avisou ainda conta).</summary>
    public static void AoCairProcesso(CoreWebView2ProcessFailedKind tipo)
    {
        if (tipo != CoreWebView2ProcessFailedKind.BrowserProcessExited) return;
        string[]? apagar = null;
        lock (Trava) { if (_vivas <= 1) apagar = EsquecerSemTrava(); }
        ApagarTodas(apagar);
    }

    /// <summary>Um navegador (ou a criação do ambiente dele) passou a usar a pasta: chame ANTES de <see cref="ObterAsync"/> e solte com <see cref="Liberar"/>.</summary>
    public static void Reservar() { lock (Trava) _vivas++; }

    /// <summary>
    /// O navegador foi descartado. Com a pasta temporária (STREEMU_NOSTATE=1) o último a sair a apaga e o ambiente é esquecido, para o próximo recomeçar numa pasta limpa;
    /// com a pasta do estado nada se apaga.
    /// </summary>
    public static void Liberar()
    {
        string[]? apagar = null;
        lock (Trava)
        {
            _vivas--;
            if (_vivas <= 0 && (_pastaTemporaria != null || _orfas.Count > 0)) apagar = EsquecerSemTrava();
        }
        ApagarTodas(apagar);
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

    /// <summary>Só testes: esquece o ambiente guardado e a conta de navegadores. Com um criador falso o runtime "existe" (quem decide o que acontece é o criador); sem ele, volta a perguntar ao PC.</summary>
    internal static void ReiniciarParaTeste(Func<string, Task<CoreWebView2Environment>>? criador = null)
    {
        lock (Trava) { _tarefa = null; _pastaTemporaria = null; _vivas = 0; _orfas.Clear(); _runtime = criador != null ? RuntimeDoPc.Existe : null; }
        Criador = criador ?? CriarDeVerdade;
        LerVersao = VersaoDeVerdade;
        _avisouSemResposta = false;
    }
}

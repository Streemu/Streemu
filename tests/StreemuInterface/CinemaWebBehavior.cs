using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Streemu;
using Streemu.Filme;
using Streemu.Ui.Web;

/// <summary>
/// --cinema-web-check (spec 048): o Cinema com a página de verdade no WebView2, numa MainForm fora da tela e sem tomar o foco. A sessão é uma <see cref="StreamTela"/> sem mpv (nada de player, mídia, captura
/// nem rede). Confere: a rota do Cinema é da casca; o palco do vídeo sobe para dentro da casca, no retângulo do buraco que a página mediu e por cima da WebView2; o HWND do vídeo não muda ao entrar, ao sair para
/// outra tela e voltar, nem ao desligar a chave (volta para a tela do WinForms); e a ponte recusa identidade velha.
/// Não prova: o mpv desenhando dentro do painel, o teclado com o foco de verdade e a escala de outro monitor (roteiro à mão). Sem o runtime da WebView2 o exe sai com 2 (PULEI).
/// </summary>
static class CinemaWebBehavior
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);

    public static void Run()
    {
        if (!AmbienteWeb.Disponivel()) { Console.WriteLine("PULEI: o runtime da WebView2 não existe neste PC."); Environment.Exit(2); }
        Environment.SetEnvironmentVariable("STREEMU_UI", "web");
        Environment.SetEnvironmentVariable("STREEMU_TEST_CASCA_PAGINA", null);
        CascaWeb.ReiniciarParaTeste();
        CascaWeb.LerRecurso = RecursosWeb.Ler;
        using var form = new MainForm(true) { StartPosition = FormStartPosition.Manual, Location = new Point(-8000, 0), Size = new Size(1300, 800), ShowInTaskbar = false, WindowState = FormWindowState.Normal };
        Exception? falha = null;
        form.Shown += async (_, _) =>
        {
            try { await Passos(form); }
            catch (Exception e) { falha = e; }
            finally { form.Close(); }
        };
        Application.Run(form);
        if (falha != null) throw falha;
        Console.WriteLine("cinema-web-check OK: a tela na casca, o vídeo no buraco por cima da WebView2, o mesmo HWND nas trocas de vista e a recusa de identidade velha.");
    }

    static async Task Passos(MainForm form)
    {
        var tela = (FilmeTela)Call(form, "AbrirFilme")!;
        var motor = tela.Motor;
        var host = Field<Panel>(form, "_cascaHost");
        await Ate(() => Field<bool>(form, "_cascaPaginaPronta") && motor.Palco.Parent == host, 30_000, "a casca não assumiu o Cinema");
        var casca = Field<object>(form, "_cascaWeb");
        async Task<string> Js(string script) => await (Task<string>)casca.GetType().GetMethod("ExecutarAsync", Hidden | BindingFlags.Public)!.Invoke(casca, [script])!;
        await Ate(async () => await Js("!!document.querySelector('.cn-raiz .pg-titulo')") == "true", 15_000, "a lista do Cinema não apareceu na página");
        Check(!motor.Palco.Visible, "sem sessão o vídeo ficou na tela");
        Check(!tela.Visible, "a tela do WinForms ficou à vista junto com a página");

        var stream = new StreamTela("Filme escolhido", "srt://127.0.0.1:1", 5400, "perfil do ensaio", () => null, "Ana");
        motor.MostrarTransmissao(stream);
        var video = Field<Panel>(stream, "_tela");
        IntPtr hwnd = video.Handle, palco = motor.Palco.Handle, doArquivo = motor.Palco.Video.Handle;

        await Ate(async () => await Js("!!document.querySelector('.cn-sessao:not([hidden]) .cn-buraco')") == "true", 15_000, "a sessão não apareceu na página");
        double fator = (double)typeof(MainForm).GetProperty("PxDaPagina", Hidden)!.GetValue(form)!;
        async Task<Rectangle> Buraco()
        {
            using var r = JsonDocument.Parse(await Js("(function(){var r=document.querySelector('.cn-buraco').getBoundingClientRect();return [Math.round(r.left),Math.round(r.top),Math.round(r.width),Math.round(r.height)]})()"));
            var v = r.RootElement;
            return CinemaDaPonte.Converter(v[0].GetInt32(), v[1].GetInt32(), v[2].GetInt32(), v[3].GetInt32(), fator, host.ClientSize) ?? Rectangle.Empty;
        }
        await Ate(async () => motor.Palco.Visible && motor.Palco.Bounds == await Buraco(), 10_000, $"o vídeo não foi para o buraco: {motor.Palco.Bounds}");
        Check(host.Controls.GetChildIndex(motor.Palco) == 0 && host.Controls.Count >= 2, "o vídeo não está por cima da WebView2");
        Check(GetWindow(palco, 3 /* GW_HWNDPREV */) == IntPtr.Zero, "há uma janela acima do vídeo dentro da casca");
        Check(video.Handle == hwnd && motor.Palco.Handle == palco, "entrar na casca recriou o HWND");

        // identidade velha: a ponte recusa e nada muda
        var modulo = Modulo(form);
        foreach (var (acao, dados) in new[] { ("sair", """{"sessao":"s999"}"""), ("entrar", """{"id":"an-nada"}"""), ("escolher", """{"id":"an-nada"}""") })
        {
            try { modulo.Acoes[acao].Sincrona!(new LeitorDeDados(JsonDocument.Parse(dados).RootElement.Clone())); throw new InvalidOperationException($"{acao} aceitou identidade velha"); }
            catch (Exception e) when (e.GetType().Name == "RecusaDaPonte") { }
        }
        Check(motor.Transmissao == stream, "a recusa mexeu na sessão");

        // outra tela e de volta: o filme segue no mesmo painel
        Call(form, "IrParaRota", "inicio", null);
        await Ate(() => !motor.Palco.Visible, 5_000, "o vídeo ficou por cima de outra tela");
        Call(form, "AbrirFilme");
        motor.RetomarPlayer();
        await Ate(() => motor.Palco.Visible && motor.Palco.Parent == host, 10_000, "o vídeo não voltou");
        Check(video.Handle == hwnd && motor.Transmissao == stream, "ir e voltar recriou o player");

        await MarcaDaTelaCheia(form, motor, Buraco);

        // chave desligada: volta a tela de sempre, com o mesmo painel
        Environment.SetEnvironmentVariable("STREEMU_UI", "winforms");
        Call(form, "ApplyView");
        await Ate(() => motor.Palco.Parent == tela, 5_000, "o vídeo não voltou para a tela do WinForms");
        Check(video.Handle == hwnd && motor.Palco.Handle == palco && motor.Palco.Video.Handle == doArquivo && !motor.Palco.IsDisposed && motor.Transmissao == stream,
            "a volta ao WinForms recriou o HWND ou derrubou a sessão");
        await TelaCheiaLimites.Conferir(form, "Cinema, interface antiga");
        stream.FecharPor("fim do teste");
    }

    /// <summary>Quem sai da tela cheia por fora do player (Transmitir, live que entra) não pode deixar a marca do filme velha: o vídeo cobria a página na volta.</summary>
    static async Task MarcaDaTelaCheia(MainForm form, CinemaMotor motor, Func<Task<Rectangle>> buraco)
    {
        bool Cheia() => Field<bool>(form, "_fullscreenStage");
        var opacidade = form.Opacity;
        form.Opacity = 0; // maximiza num monitor de verdade
        try
        {
            async Task NoBuraco(string oQue)
            {
                Call(form, "AbrirFilme");
                motor.RetomarPlayer();
                Check(!motor.EmTelaCheia && !Cheia(), $"{oQue}: a marca de tela cheia do filme ficou velha");
                await Ate(async () => motor.Palco.Visible && motor.Palco.Bounds == await buraco(), 10_000, $"{oQue}: o vídeo cobriu a página: {motor.Palco.Bounds}");
            }
            async Task Entrar()
            {
                motor.PedirTelaCheia();
                await Task.Delay(300);
                Check(Cheia() && motor.EmTelaCheia, "o filme não entrou em tela cheia");
            }

            await Entrar();
            Call(form, "OpenGoLive", false, null);
            Check(!Cheia() && !motor.EmTelaCheia, "Transmitir saiu da tela cheia e a marca do filme ficou");
            await NoBuraco("filme em tela cheia, Transmitir e volta");

            await Entrar();
            form.StreamsChanged(1); // uma live entra sozinha (Acompanhar): a tela cheia passa a ser dela
            Check(Cheia() && !motor.EmTelaCheia && Field<bool>(form, "_stageView"), "a live que entrou não ficou com a tela cheia");
            var esc = new Message { Msg = 0x100, WParam = (IntPtr)Keys.Escape };
            Check((bool)Call(form, "ProcessCmdKey", esc, Keys.Escape)! && !Cheia(), "Esc não saiu da tela cheia da live que entrou por cima do filme");
            form.StreamsChanged(0);
            await NoBuraco("filme em tela cheia, live entra, sai e volta");

            await Entrar();
            form.StreamsChanged(1);
            form.StreamsChanged(0); // a live acaba ainda em tela cheia
            await NoBuraco("filme em tela cheia, live entra e acaba");
        }
        finally { form.Opacity = opacidade; }
    }

    static ModuloDaPonte Modulo(MainForm form)
    {
        var lista = (System.Collections.IEnumerable)typeof(MainForm).GetField("_modulosWeb", Hidden)!.GetValue(form)!;
        foreach (var item in lista)
            if (item.GetType().GetField("Item2")!.GetValue(item) is ModuloDaPonte { Nome: "cinema" } m) return m;
        throw new InvalidOperationException("o módulo cinema não foi registrado");
    }

    static T Field<T>(object o, string name) => (T)o.GetType().GetField(name, Hidden)!.GetValue(o)!;
    static object? Call(object o, string name, params object?[] args) => o.GetType().GetMethod(name, Hidden)!.Invoke(o, args);
    static void Check(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }

    static Task Ate(Func<bool> condicao, int ms, string motivo) => Ate(() => Task.FromResult(condicao()), ms, motivo);
    static async Task Ate(Func<Task<bool>> condicao, int ms, string motivo)
    {
        var relogio = System.Diagnostics.Stopwatch.StartNew();
        while (!await condicao())
        {
            if (relogio.ElapsedMilliseconds > ms) throw new TimeoutException(motivo);
            await Task.Delay(50);
        }
    }
}

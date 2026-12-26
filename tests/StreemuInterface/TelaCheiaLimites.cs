using System.Reflection;
using Streemu;

/// <summary>
/// A volta da tela cheia devolve os limites exatos da janela, partindo de Normal e de Maximizada, por 3 ciclos (a moldura sumia do tamanho: 18x47 px por ciclo a 125%).
/// A janela fica transparente (e o clique atravessa) enquanto maximiza num monitor de verdade. Quem chama já está no palco ou no Cinema.
/// </summary>
static class TelaCheiaLimites
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    public static async Task Conferir(MainForm form, string oQue)
    {
        var (limites, estado, opacidade) = (form.Bounds, form.WindowState, form.Opacity);
        form.Opacity = 0;
        try
        {
            var area = Screen.PrimaryScreen!.WorkingArea;
            var naTela = new Rectangle(area.X + 40, area.Y + 30, limites.Width, limites.Height);
            foreach (var (onde, partida) in new[] { (naTela, FormWindowState.Normal), (limites, FormWindowState.Normal), (naTela, FormWindowState.Maximized) })
            {
                string caso = $"{oQue}, partindo de {partida} em {onde.Location}";
                form.WindowState = FormWindowState.Normal;
                form.Bounds = onde;
                await Task.Delay(200);
                var restaurada = form.Bounds;
                form.WindowState = partida;
                await Task.Delay(200);
                var antes = form.Bounds;
                for (int ciclo = 1; ciclo <= 3; ciclo++)
                {
                    form.ToggleFullscreen();
                    await Task.Delay(150);
                    Check(Cheia(form) && form.WindowState == FormWindowState.Maximized && form.FormBorderStyle == FormBorderStyle.None, $"{caso}: não entrou em tela cheia");
                    form.ToggleFullscreen();
                    await Task.Delay(150);
                    Check(!Cheia(form) && form.WindowState == partida && form.Bounds == antes, $"{caso}, ciclo {ciclo}: era {partida} {antes} e voltou {form.WindowState} {form.Bounds}");
                }
                if (partida == FormWindowState.Maximized)
                {
                    form.WindowState = FormWindowState.Normal;
                    await Task.Delay(200);
                    Check(form.Bounds == restaurada, $"{caso}: restaurada devia ter {restaurada} e tem {form.Bounds}");
                }
            }
            foreach (var partida in new[] { FormWindowState.Normal, FormWindowState.Maximized })
            {
                await SaidaNaBandeja(form, naTela, partida, $"{oQue}, saindo escondida, partindo de {partida}");
            }
            await VoltaDaBandejaEmNormal(form, naTela, $"{oQue}, minimizada em tela cheia e devolvida em Normal");
            foreach (var (onde, partida) in new[] { (naTela, FormWindowState.Normal), (limites, FormWindowState.Normal), (naTela, FormWindowState.Maximized) })
                foreach (string por in new[] { "pelo app", "pela bandeja, escondida", "pela barra de tarefas" })
                    await VoltaComTelaCheiaLigada(form, onde, partida, por, $"{oQue}, em {onde.Location}, minimizada em tela cheia e trazida de volta {por}, partindo de {partida}");
            foreach (var partida in new[] { FormWindowState.Normal, FormWindowState.Maximized })
            {
                await SaidaMinimizada(form, naTela, partida, devolvidaEmNormal: false, $"{oQue}, saindo minimizada, partindo de {partida}");
                await SaidaMinimizada(form, naTela, partida, devolvidaEmNormal: true, $"{oQue}, saindo minimizada e devolvida em Normal, partindo de {partida}");
                await NovaEntradaMinimizada(form, naTela, partida, $"{oQue}, nova tela cheia antes de restaurar, partindo de {partida}");
                await SaidaMinimizadaNaBandeja(form, naTela, partida, $"{oQue}, minimizada e na bandeja, partindo de {partida}");
            }
            Console.WriteLine($"  limites da janela depois de 3 ciclos de tela cheia, da bandeja e de minimizada, com e sem a saída minimizada ({oQue}): ok");
        }
        finally
        {
            form.WindowState = FormWindowState.Normal;
            form.Bounds = limites;
            form.WindowState = estado;
            form.Opacity = opacidade;
        }
    }

    // Alt+F4 em tela cheia esconde na bandeja; a live acaba depois e a tela cheia termina sem janela à vista
    static async Task SaidaNaBandeja(MainForm form, Rectangle onde, FormWindowState partida, string caso)
    {
        var (restaurada, antes) = await Preparar(form, onde, partida);
        form.ToggleFullscreen();
        await Task.Delay(150);
        form.Hide();
        form.ToggleFullscreen();
        await Task.Delay(150);
        Check(!Cheia(form) && !form.Visible, $"{caso}: sair da tela cheia mostrou a janela");
        form.Show();
        await Task.Delay(300);
        Check(form.WindowState == partida && form.Bounds == antes, $"{caso}: era {partida} {antes} e voltou {form.WindowState} {form.Bounds}");
        await ConferirRestaurada(form, partida, restaurada, caso);
    }

    // a janela posta em Normal ainda sem moldura (outro programa, ou o próprio Windows; o ShowMain volta maximizada)
    static async Task VoltaDaBandejaEmNormal(MainForm form, Rectangle onde, string caso)
    {
        var (restaurada, antes) = await Preparar(form, onde, FormWindowState.Maximized);
        form.ToggleFullscreen();
        await Task.Delay(150);
        form.WindowState = FormWindowState.Minimized;
        await Task.Delay(200);
        form.WindowState = FormWindowState.Normal;
        await Task.Delay(200);
        form.ToggleFullscreen();
        await Task.Delay(150);
        Check(form.WindowState == FormWindowState.Maximized && form.Bounds == antes, $"{caso}: era Maximized {antes} e voltou {form.WindowState} {form.Bounds}");
        await ConferirRestaurada(form, FormWindowState.Maximized, restaurada, caso);
    }

    // a pessoa minimiza em tela cheia e volta com ela ligada (bandeja, segunda abertura, aviso ou barra de tarefas): a janela ocupa o monitor, e a saída devolve o de antes
    static async Task VoltaComTelaCheiaLigada(MainForm form, Rectangle onde, FormWindowState partida, string por, string caso)
    {
        var (restaurada, antes) = await Preparar(form, onde, partida);
        var moldura = form.FormBorderStyle;
        form.ToggleFullscreen();
        await Task.Delay(150);
        var cheia = form.Bounds;
        form.WindowState = FormWindowState.Minimized;
        await Task.Delay(200);
        if (por == "pela bandeja, escondida") { form.Hide(); await Task.Delay(150); form.Show(); }
        if (por != "pela barra de tarefas") typeof(MainForm).GetMethod("Desminimizar", Hidden)!.Invoke(form, null); // o passo do ShowMain (o resto dele poria a janela de teste na barra de tarefas)
        else ShowWindow(form.Handle, 9); // SW_RESTORE
        await Task.Delay(300);
        var voltou = (form.WindowState, form.Bounds);
        form.ToggleFullscreen();
        await Task.Delay(300);
        var saiu = (form.WindowState, form.Bounds, form.FormBorderStyle);
        string medidas = $"tela cheia {cheia}, voltou {voltou}, saiu {saiu}, antes ({partida}, {antes}, {moldura}), monitor {Screen.FromRectangle(cheia).Bounds}";
        Check(voltou == (FormWindowState.Maximized, cheia) && voltou.Bounds.Contains(Screen.FromRectangle(cheia).Bounds), $"{caso}: não voltou ocupando o monitor: {medidas}");
        Check(saiu == (partida, antes, moldura), $"{caso}: a saída não devolveu: {medidas}");
        await ConferirRestaurada(form, partida, restaurada, caso);
    }

    // a live acaba com a pessoa no jogo: a tela cheia termina sem restaurar a janela, e tudo volta quando ela restaurar
    static async Task SaidaMinimizada(MainForm form, Rectangle onde, FormWindowState partida, bool devolvidaEmNormal, string caso)
    {
        var (restaurada, antes) = await Preparar(form, onde, partida);
        var moldura = form.FormBorderStyle;
        form.ToggleFullscreen();
        await Task.Delay(150);
        form.WindowState = FormWindowState.Minimized;
        await Task.Delay(200);
        form.ToggleFullscreen();
        await Task.Delay(150);
        Check(!Cheia(form) && form.WindowState == FormWindowState.Minimized, $"{caso}: sair da tela cheia restaurou a janela ({form.WindowState})");
        if (devolvidaEmNormal) form.WindowState = FormWindowState.Normal; // como o ShowMain
        else ShowWindow(form.Handle, 9); // SW_RESTORE, como o clique na barra de tarefas
        await Task.Delay(300);
        Check(form.WindowState == partida && form.FormBorderStyle == moldura && form.Bounds == antes, $"{caso}: era {partida} {antes} e voltou {form.WindowState} {form.Bounds} {form.FormBorderStyle}");
        await ConferirRestaurada(form, partida, restaurada, caso);
    }

    static async Task NovaEntradaMinimizada(MainForm form, Rectangle onde, FormWindowState partida, string caso)
    {
        var (restaurada, antes) = await Preparar(form, onde, partida);
        var moldura = form.FormBorderStyle;
        form.ToggleFullscreen();
        await Task.Delay(150);
        form.WindowState = FormWindowState.Minimized;
        await Task.Delay(200);
        form.ToggleFullscreen(); // sai minimizada: fica pendente
        form.ToggleFullscreen(); // entra de novo antes de a pessoa restaurar: os de antes continuam os mesmos
        await Task.Delay(200);
        Check(Cheia(form), $"{caso}: não entrou em tela cheia");
        form.ToggleFullscreen();
        await Task.Delay(200);
        Check(form.WindowState == partida && form.FormBorderStyle == moldura && form.Bounds == antes, $"{caso}: era {partida} {antes} e voltou {form.WindowState} {form.Bounds} {form.FormBorderStyle}");
        await ConferirRestaurada(form, partida, restaurada, caso);
    }

    // minimizada em tela cheia, depois para a bandeja: a live acaba e a pessoa reabre pelo ícone (como o ShowMain)
    static async Task SaidaMinimizadaNaBandeja(MainForm form, Rectangle onde, FormWindowState partida, string caso)
    {
        var (restaurada, antes) = await Preparar(form, onde, partida);
        var moldura = form.FormBorderStyle;
        form.ToggleFullscreen();
        await Task.Delay(150);
        form.WindowState = FormWindowState.Minimized;
        await Task.Delay(200);
        form.Hide();
        await Task.Delay(150);
        form.ToggleFullscreen();
        await Task.Delay(150);
        Check(!Cheia(form) && !form.Visible, $"{caso}: sair da tela cheia mostrou a janela");
        form.Show();
        if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
        await Task.Delay(300);
        Check(form.WindowState == partida && form.FormBorderStyle == moldura && form.Bounds == antes, $"{caso}: era {partida} {antes} e voltou {form.WindowState} {form.Bounds} {form.FormBorderStyle}");
        await ConferirRestaurada(form, partida, restaurada, caso);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr janela, int comando);

    static async Task<(Rectangle Restaurada, Rectangle Antes)> Preparar(MainForm form, Rectangle onde, FormWindowState partida)
    {
        form.WindowState = FormWindowState.Normal;
        form.Bounds = onde;
        await Task.Delay(200);
        var restaurada = form.Bounds;
        form.WindowState = partida;
        await Task.Delay(200);
        return (restaurada, form.Bounds);
    }

    static async Task ConferirRestaurada(MainForm form, FormWindowState partida, Rectangle restaurada, string caso)
    {
        if (partida != FormWindowState.Maximized) return;
        form.WindowState = FormWindowState.Normal;
        await Task.Delay(200);
        Check(form.Bounds == restaurada, $"{caso}: restaurada devia ter {restaurada} e tem {form.Bounds}");
    }

    static bool Cheia(MainForm form) => (bool)typeof(MainForm).GetField("_fullscreenStage", Hidden)!.GetValue(form)!;
    static void Check(bool ok, string oQue) { if (!ok) throw new InvalidOperationException(oQue); }
}

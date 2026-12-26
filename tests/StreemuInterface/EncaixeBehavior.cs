using System.Reflection;
using Streemu;
using Streemu.Util;

/// <summary>
/// A ordem do encaixe da janela não pode virar laço (campo de 2026-12-04: ~1000 linhas/s de "Ordem do encaixe trocada" e a janela presa). Três casos:
/// (1) faixa do topo com handle + painel Fill escondido e sem handle depois da barra: corrige sem repetir; (2) um layout que estraga a ordem de propósito:
/// a trava desiste e a janela continua respondendo; (3) uma enxurrada de linhas de log de outra thread não prende a tela nem incha a caixa.
/// </summary>
static class EncaixeBehavior
{
    const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    const string Trocada = "Ordem do encaixe trocada";
    const string NaoAssenta = "Ordem do encaixe não assenta";
    static int _naoAssentaNaAbertura; // conta desde antes de criar a janela: o construtor corrige a ordem várias vezes e isso não pode virar "não assenta"
    static void ContarAbertura(string l) { if (l.Contains(NaoAssenta)) Interlocked.Increment(ref _naoAssentaNaAbertura); }

    public static void Run(string? output)
    {
        Log.Line += ContarAbertura;
        using var form = new MainForm(true) { StartPosition = FormStartPosition.Manual, Location = new Point(-8000, 0), ShowInTaskbar = false };
        var problems = new List<string>();
        Exception? failure = null;
        form.Shown += async (_, _) =>
        {
            try { await CasesAsync(form, problems); }
            catch (Exception ex) { failure = ex; }
            finally { form.Close(); }
        };
        Application.Run(form);
        if (failure != null) throw failure;
        if (problems.Count > 0) throw new Exception($"{problems.Count} falha(s) no encaixe:\n" + string.Join("\n", problems));
        Console.WriteLine("OK: o encaixe se corrige sem laço (faixa visível + painel sem handle), desiste quando a ordem não assenta e a caixa de log não prende a tela.");
    }

    static async Task CasesAsync(MainForm form, List<string> problems)
    {
        int trocada = 0, naoAssenta = 0;
        void OnLine(string l)
        {
            if (l.Contains(Trocada)) Interlocked.Increment(ref trocada);
            if (l.Contains(NaoAssenta)) Interlocked.Increment(ref naoAssenta);
        }
        Log.Line += OnLine;
        // se a tela prender no laço, nada aqui roda: um vigia fora da tela encerra o teste dizendo quantas linhas saíram
        using var vigia = new System.Threading.Timer(_ =>
        {
            if (Volatile.Read(ref trocada) < 200) return;
            Console.Error.WriteLine($"LAÇO: {trocada} linhas \"{Trocada}\" e a janela presa");
            System.Diagnostics.Process.GetCurrentProcess().Kill();
        }, null, 2000, 500);
        try
        {
            await Settle(500);
            if (_naoAssentaNaAbertura != 0) problems.Add($"abertura: {_naoAssentaNaAbertura} linha(s) \"{NaoAssenta}\" (esperado 0): alarme falso ao abrir a janela");
            var faixa = Field<FlowLayoutPanel>(form, "_faixaDiagnostico");
            var side = Field<Control>(form, "_side");

            // caso 0 (abertura real): vários Fill escondidos e sem handle depois da barra, e a barra redimensionada algumas vezes: escondido não é ordem errada
            trocada = 0; naoAssenta = 0;
            var escondidos = Enumerable.Range(0, 5).Select(_ => new Panel { Dock = DockStyle.Fill, Visible = false }).ToArray();
            form.Controls.AddRange(escondidos);
            foreach (int w in new[] { 300, 240, 320, 260, 300 }) { side.Width = w; await Settle(100); }
            await Settle(500);
            Console.WriteLine($"caso 0: {trocada} correção(ões), {naoAssenta} aviso(s) 'não assenta' com 5 Fill escondidos e a barra redimensionada");
            if (naoAssenta != 0) problems.Add($"caso 0: {naoAssenta} linhas \"{NaoAssenta}\" (esperado 0): alarme falso com painéis escondidos");
            if (trocada > 1) problems.Add($"caso 0: {trocada} correções (esperado no máximo 1)");
            foreach (var p in escondidos) { form.Controls.Remove(p); p.Dispose(); }
            await Settle(1200);

            // caso 1: faixa visível (com handle) e painel Fill escondido, sem handle, depois da barra: escondido não é ordem errada; ao aparecer, 1 correção e assenta
            trocada = 0;
            if (faixa.Parent != form) Call(form, "CriarFaixaDiagnostico"); // no app ela é montada quando a sala mostra o aviso
            faixa.Visible = true;
            await Settle(200);
            using var painel = new Panel { Dock = DockStyle.Fill, Visible = false };
            form.Controls.Add(painel);
            Call(form, "CorrigirOrdemDoEncaixe");
            await Settle(500);
            if ((bool)Call(form, "OrdemDoEncaixeErrada")!) problems.Add($"caso 1: painel escondido contou como ordem errada: {Call(form, "DescreverEncaixe")}");
            if (trocada != 0) problems.Add($"caso 1: {trocada} correção(ões) com o painel ainda escondido (esperado 0)");
            painel.Visible = true;
            Call(form, "CorrigirOrdemDoEncaixe");
            await Settle(1000);
            Console.WriteLine($"caso 1: {trocada} linha(s) 'Ordem do encaixe trocada' em ~1 s depois de o painel aparecer");
            if (trocada != 1) problems.Add($"caso 1: {trocada} linhas \"{Trocada}\" (esperado 1): laço do encaixe ou correção que não veio");
            if ((bool)Call(form, "OrdemDoEncaixeErrada")!) problems.Add($"caso 1: a ordem continua errada: {Call(form, "DescreverEncaixe")}");
            form.Controls.Remove(painel);
            faixa.Visible = false;
            await Settle(1200); // a trava de "correções seguidas" esfria

            // caso 2: um layout que estraga a ordem de propósito (no máximo 40 vezes, para o teste terminar mesmo sem trava)
            trocada = 0; naoAssenta = 0;
            int sabotagens = 0;
            void Sabotar(object? s, LayoutEventArgs e)
            {
                if (sabotagens >= 40 || !form.IsHandleCreated) return;
                sabotagens++;
                form.BeginInvoke(() => form.Controls.SetChildIndex(side, 0));
            }
            form.Layout += Sabotar;
            form.Controls.SetChildIndex(side, 0);
            await Settle(1000);
            form.Layout -= Sabotar;
            Console.WriteLine($"caso 2: {trocada} correção(ões), {naoAssenta} aviso(s) 'não assenta', {sabotagens} sabotagem(ns)");
            if (trocada > 3) problems.Add($"caso 2: {trocada} correções (esperado no máximo 3)");
            if (naoAssenta != 1) problems.Add($"caso 2: {naoAssenta} linhas \"{NaoAssenta}\" (esperado 1)");
            if (!await Responde(form, 2000)) problems.Add("caso 2: a janela não respondeu em 2 s");
            Call(form, "CorrigirOrdemDoEncaixe");
            await Settle(1200);

            // caso 3: enxurrada de log de outra thread
            var log = Field<TextBox>(form, "_log");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await Task.Run(() => { for (int i = 0; i < 20_000; i++) Log.Info($"linha de prova do encaixe {i} " + new string('x', 40)); });
            var prova = await Responde(form, 2000);
            Console.WriteLine($"caso 3: 20 mil linhas em {sw.ElapsedMilliseconds} ms; a tela respondeu: {prova}");
            if (!prova) problems.Add("caso 3: a tela não respondeu em 2 s depois de 20 mil linhas de log");
            await Settle(500);
            if (log.TextLength > 200_000) problems.Add($"caso 3: a caixa de log passou do limite ({log.TextLength} caracteres)");

            // caso 4: janela escondida (bandeja) com um Fill que ganha handle depois da barra; ao voltar a janela, a ordem se arruma sozinha
            form.Hide();
            await Settle(300);
            using var host = new Panel { Dock = DockStyle.Fill };
            form.Controls.Add(host);
            _ = host.Handle;
            form.Show();
            await Settle(1000);
            Console.WriteLine($"caso 4: ordem errada depois de mostrar a janela: {Call(form, "OrdemDoEncaixeErrada")}");
            if ((bool)Call(form, "OrdemDoEncaixeErrada")!) problems.Add($"caso 4: o host que ganhou handle com a janela escondida ficou depois da barra: {Call(form, "DescreverEncaixe")}");
            form.Controls.Remove(host);
        }
        finally { Log.Line -= OnLine; }
    }

    // ---------------------------------------------------------------- --encaixe-barra-check (spec 048, F8b): o mesmo guarda do laço, com a barra lateral web de pé

    /// <summary>
    /// O mesmo guarda do laço do encaixe, mas com a interface web ligada e a barra lateral em WebView2 de pé (STREEMU_UI=web; STREEMU_TEST_BARRA_WEB=1 deixa a barra entrar mesmo se a página de teste da casca
    /// estivesse pedida). A barra é um controle Dock=None no fim da lista, sobre a régua do SidePanel: o risco é ela entrar na conta de CorrigirOrdemDoEncaixe e virar laço. Confere: a barra sobe e fica à vista;
    /// recolher/abrir a régua, abrir por cima e recolher por cima (o navegador encolhe de volta) e painéis Fill que aparecem não geram mais que umas poucas correções; uma ordem sabotada de propósito desiste;
    /// descartar a barra devolve a janela como era (host fora da janela, régua desenhando de novo). Sem o runtime da WebView2 ou sem o pacote web embutido o exe sai com 2 (PULEI).
    /// </summary>
    public static void RunBarra()
    {
        if (!Streemu.Ui.Web.AmbienteWeb.Disponivel()) { Console.WriteLine("PULEI: o runtime da WebView2 não existe neste PC."); Environment.Exit(2); }
        if (Streemu.Ui.Web.RecursosWeb.PaginaInicial().Length == 0) { Console.WriteLine("PULEI: o pacote web não está embutido neste build (sem a pasta web/)."); Environment.Exit(2); }
        Environment.SetEnvironmentVariable("STREEMU_UI", "web");
        Environment.SetEnvironmentVariable("STREEMU_TEST_CASCA_PAGINA", null);
        Environment.SetEnvironmentVariable("STREEMU_TEST_BARRA_WEB", "1");
        Environment.SetEnvironmentVariable("STREEMU_TEST_BARRA_AMIGOS", "14"); // a lista de amigos da barra (o cartão e o trilho cheio)
        // O "eu" (avatar, insígnia e XP no rodapé) só existe com esta variável; sem defini-la aqui o caso do cartão do "eu" nunca rodava na bateria.
        Environment.SetEnvironmentVariable("STREEMU_TEST_BARRA_EU", "1");
        Streemu.Ui.Web.CascaWeb.ReiniciarParaTeste();
        Streemu.Ui.Web.CascaWeb.LerRecurso = Streemu.Ui.Web.RecursosWeb.Ler;
        Log.Line += ContarAbertura;
        using var form = new MainForm(true) { StartPosition = FormStartPosition.Manual, Location = new Point(-8000, 0), Size = new Size(1100, 700), ShowInTaskbar = false, WindowState = FormWindowState.Normal };
        var problems = new List<string>();
        Exception? failure = null;
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_BARRA_EU") == "1") BarraEuDeMentira.Instalar(form); // o rodapé com avatar, insígnia e XP: o cartão do "eu"
        form.Shown += async (_, _) =>
        {
            try { await BarraAsync(form, problems); }
            catch (Exception ex) { failure = ex; }
            finally { form.Close(); }
        };
        Application.Run(form);
        if (failure != null) throw failure;
        if (problems.Count > 0) throw new Exception($"{problems.Count} falha(s) no encaixe com a barra web:\n" + string.Join("\n", problems));
        Console.WriteLine("OK: com a barra web de pé o encaixe se corrige sem laço, desiste quando a ordem não assenta e descartar a barra devolve a janela como era.");
    }

    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    static object? CallAny(object o, string name, params object[] args) => o.GetType().GetMethod(name, Any)!.Invoke(o, args);

    static async Task BarraAsync(MainForm form, List<string> problems)
    {
        int trocada = 0, naoAssenta = 0;
        void OnLine(string l)
        {
            if (l.Contains(Trocada)) Interlocked.Increment(ref trocada);
            if (l.Contains(NaoAssenta)) Interlocked.Increment(ref naoAssenta);
        }
        Log.Line += OnLine;
        using var vigia = new System.Threading.Timer(_ =>
        {
            if (Volatile.Read(ref trocada) < 200) return;
            Console.Error.WriteLine($"LAÇO: {trocada} linhas \"{Trocada}\" e a janela presa (com a barra web)");
            System.Diagnostics.Process.GetCurrentProcess().Kill();
        }, null, 2000, 500);
        try
        {
            var side = Field<Control>(form, "_side");
            var host = Field<Control>(form, "_barraHost");
            bool Escondida() => (bool)side.GetType().GetProperty("ContentHidden")!.GetValue(side)!;
            bool Errada() => (bool)Call(form, "OrdemDoEncaixeErrada")!;

            // a barra sobe e desenha (barra.pronta): até lá a de sempre aparece e nada muda
            var limite = Environment.TickCount64 + 60_000;
            while (!Field<bool>(form, "_barraPronta") && Environment.TickCount64 < limite) await Settle(100);
            if (!Field<bool>(form, "_barraPronta")) { problems.Add("a barra web não ficou pronta em 60 s (a página não desenhou ou a janela caiu para a barra de sempre)"); return; }
            await Settle(500);
            if (_naoAssentaNaAbertura != 0) problems.Add($"abertura: {_naoAssentaNaAbertura} linha(s) \"{NaoAssenta}\" (esperado 0)");
            if (host.Parent != form || !host.Visible) problems.Add("a barra web pronta deveria estar na janela e à vista");
            if (!Escondida()) problems.Add("com a barra web à vista a régua não deveria desenhar as linhas (ContentHidden)");
            if (Errada()) problems.Add($"depois de a barra subir a ordem está errada: {Call(form, "DescreverEncaixe")}");

            // recolher e abrir a régua (o navegador acompanha a largura), abrir por cima e recolher por cima (o navegador volta ao tamanho da régua)
            trocada = 0; naoAssenta = 0;
            for (int i = 0; i < 4; i++) { CallAny(form, "ToggleSidebar"); await Settle(250); }
            await Settle(300);
            if (host.Width != side.Width) problems.Add($"o navegador da barra ({host.Width}) deveria ter a largura da régua ({side.Width}) depois de recolher e abrir");
            if (!Field<bool>(form, "_barraPronta") || !host.Visible) problems.Add("recolher e abrir não pode derrubar a barra web");
            bool aceitou = (bool)CallAny(form, "HoverDaBarraWeb", true, (object?)null!)!; // o cartão de perfil pede a barra por cima
            await Settle(400);
            if (aceitou && host.Width <= side.Width) problems.Add($"com o espaço do cartão o navegador ({host.Width}) deveria passar da régua ({side.Width})");
            CallAny(form, "RecolherBarraWebPorCima");
            await Settle(400);
            if (host.Width != side.Width) problems.Add($"depois de recolher por cima o navegador ({host.Width}) deveria voltar à largura da régua ({side.Width}): ele ficou largo");
            Console.WriteLine($"barra: {trocada} correção(ões), {naoAssenta} aviso(s) 'não assenta' em recolher/abrir/por cima");
            if (trocada > 3) problems.Add($"recolher/abrir/por cima: {trocada} correções (esperado no máximo 3)");
            if (naoAssenta != 0) problems.Add($"recolher/abrir/por cima: {naoAssenta} linhas \"{NaoAssenta}\" (esperado 0)");

            await BarraCartaoBehavior.HoverNoTrilhoAsync(form, problems);

            // o cartão do amigo por cima da casca (campo de 2026-12-14): a lista de amigos de mentira e o fichário na casca
            await BarraCartaoBehavior.TrilhoAsync(form, problems, 700, 760, 900);
            await BarraCartaoBehavior.CartaoAsync(form, problems);
            await BarraCartaoBehavior.SairDoFicharioAsync(form, problems); // sair do fichário (para o WinForms e para as Configurações) o desmonta; a volta o monta
            // a tela de entrada (sem conta) cobre a janela inteira: o navegador da barra, que se traz para a frente a cada posicionamento, não pode ficar por cima dela
            CallAny(form, "MostrarEntrada", true);
            CallAny(form, "PosicionarBarraWeb");
            await Settle(300);
            var entrada = Field<Control>(form, "_entrada");
            if (form.Controls.GetChildIndex(entrada) != 0 || form.Controls.GetChildIndex(host) < 1) problems.Add($"entrada: com a tela de entrada à vista ela deveria ser a primeira da fila, por cima da barra web (entrada {form.Controls.GetChildIndex(entrada)}, barra {form.Controls.GetChildIndex(host)})");
            CallAny(form, "MostrarEntrada", false);
            CallAny(form, "PosicionarBarraWeb");
            await Settle(300);
            if (Errada()) problems.Add($"depois da tela de entrada a ordem está errada: {Call(form, "DescreverEncaixe")}");
            if (Environment.GetEnvironmentVariable("STREEMU_TEST_BARRA_EU") == "1") await BarraCartaoBehavior.CartaoDoEuAsync(form, problems);
            trocada = 0; naoAssenta = 0;

            // Início -> Cinema -> Início (campo de 2026-12-14): a pausa da pintura da troca (WM_SETREDRAW) ligava WS_VISIBLE num painel que o WinForms tinha escondido, e ele cobria a tela de agora.
            // Nenhuma janela filha pode ter o estado Win32 diferente do Control.Visible depois da troca
            string Vazios() => string.Join(", ", form.Controls.Cast<Control>().Where(c => c.IsHandleCreated && c.Visible != ((GetWindowLong(c.Handle, -16) & 0x10000000) != 0)).Select(c => c.GetType().Name + "#" + form.Controls.GetChildIndex(c) + (c.Visible ? "(.NET visível, Win32 oculto)" : "(.NET oculto, Win32 visível)")));
            CallAny(form, "AbrirFilme"); await Settle(600);
            if (Vazios() != "") problems.Add($"Cinema: janela com o estado Win32 diferente do .NET: {Vazios()}");
            CallAny(form, "ShowView", false); await Settle(600);
            if (Vazios() != "") problems.Add($"Início depois do Cinema: janela com o estado Win32 diferente do .NET: {Vazios()}");
            trocada = 0; naoAssenta = 0;

            // painel Fill escondido e depois visível, com a barra no fim da lista: corrige sem repetir
            trocada = 0; naoAssenta = 0;
            using var painel = new Panel { Dock = DockStyle.Fill, Visible = false };
            form.Controls.Add(painel);
            Call(form, "CorrigirOrdemDoEncaixe");
            await Settle(400);
            if (Errada()) problems.Add($"painel escondido contou como ordem errada: {Call(form, "DescreverEncaixe")}");
            painel.Visible = true;
            Call(form, "CorrigirOrdemDoEncaixe");
            await Settle(1000);
            Console.WriteLine($"barra: {trocada} correção(ões) depois de o painel aparecer");
            if (trocada > 3) problems.Add($"painel Fill que aparece: {trocada} correções (esperado no máximo 3)");
            if (Errada()) problems.Add($"o painel que apareceu deixou a ordem errada: {Call(form, "DescreverEncaixe")}");
            form.Controls.Remove(painel);
            await Settle(1200); // a trava esfria

            // um layout que estraga a ordem de propósito (no máximo 40 vezes): a trava desiste e a janela responde
            trocada = 0; naoAssenta = 0;
            int sabotagens = 0;
            void Sabotar(object? s, LayoutEventArgs e)
            {
                if (sabotagens >= 40 || !form.IsHandleCreated) return;
                sabotagens++;
                form.BeginInvoke(() => form.Controls.SetChildIndex(side, 0));
            }
            form.Layout += Sabotar;
            form.Controls.SetChildIndex(side, 0);
            await Settle(1000);
            form.Layout -= Sabotar;
            Console.WriteLine($"barra: {trocada} correção(ões), {naoAssenta} aviso(s) 'não assenta', {sabotagens} sabotagem(ns)");
            if (trocada > 3) problems.Add($"sabotagem: {trocada} correções (esperado no máximo 3)");
            if (!await Responde(form, 2000)) problems.Add("sabotagem: a janela não respondeu em 2 s");
            Call(form, "CorrigirOrdemDoEncaixe");
            await Settle(1200);

            // descartar a barra (queda ou chave desligada) devolve a janela como era: sem host, a régua desenhando, ordem certa
            // o caminho da queda do renderizador: a barra já não está pronta quando é descartada, e a altura mínima tem de voltar à da barra de sempre assim mesmo.
            // A sentinela (100 px) só sai se o descarte recalcular
            CallAny(form, "EsperarBarraRecarregada");
            form.MinimumSize = new Size(form.MinimumSize.Width, 100);
            CallAny(form, "DescartarBarraWeb");
            await Settle(500);
            int depois = form.MinimumSize.Height;
            Call(form, "AjustarAlturaMinima");
            if (depois == 100 || depois != form.MinimumSize.Height) problems.Add($"descartada a barra que caiu, a altura mínima ficou em {depois} px (esperado {form.MinimumSize.Height})");
            if (Field<bool>(form, "_barraNoLugar") || host.Parent != null) problems.Add("descartada a barra, o host deveria sair da janela (_barraNoLugar falso)");
            if (Escondida()) problems.Add("descartada a barra, a régua deveria voltar a desenhar as linhas");
            if (Errada()) problems.Add($"depois de descartar a barra a ordem está errada: {Call(form, "DescreverEncaixe")}");

            // outra barra: a queda do renderizador recarrega a página, e a que nunca avisa que desenhou é descartada
            CallAny(form, "SincronizarBarraWeb");
            limite = Environment.TickCount64 + 60_000;
            while (!Field<bool>(form, "_barraPronta") && Environment.TickCount64 < limite) await Settle(100);
            if (!Field<bool>(form, "_barraPronta")) { problems.Add("a segunda barra web não ficou pronta em 60 s"); return; }
            await BarraCartaoBehavior.RecargaDaBarraAsync(form, problems);
            await BarraCartaoBehavior.PrazoDaProntaAsync(form, problems);
            if (Escondida() || Field<bool>(form, "_barraNoLugar")) problems.Add("vencido o prazo, a barra de sempre deveria voltar e o navegador sair da janela");
        }
        finally { Log.Line -= OnLine; }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr hWnd, int index);

    static async Task<bool> Responde(MainForm form, int ms)
    {
        var tcs = new TaskCompletionSource();
        form.BeginInvoke(() => tcs.TrySetResult());
        return await Task.WhenAny(tcs.Task, Task.Delay(ms)) == tcs.Task;
    }

    static async Task Settle(int ms)
    {
        var end = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < end) { Application.DoEvents(); await Task.Delay(15); }
    }

    static T Field<T>(object o, string name) => (T)o.GetType().GetField(name, Hidden)!.GetValue(o)!;
    static object? Call(object o, string name) => o.GetType().GetMethod(name, Hidden)?.Invoke(o, null);
}

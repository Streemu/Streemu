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

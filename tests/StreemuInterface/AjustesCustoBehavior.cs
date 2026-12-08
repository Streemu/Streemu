using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Streemu;
using Streemu.Ui;

/// <summary>
/// Linha de base do custo das Configurações (plano de correção das Configurações, F0): abre e fecha as Configurações N vezes, abre cada categoria em
/// cada volta e imprime os objetos GDI/USER, a memória, os handles e os tempos. <b>Só imprime</b>: sem limite e sem falha (as fatias seguintes
/// acrescentam o limite a partir destes números). O MainForm abre com a janela Normal fora da tela (x=-8000), sem rede, sem estado pessoal e sem player.
/// Uso: <c>StreemuInterface.exe --ajustes-custo [voltas]</c> (padrão 30). As voltas rodam SEM <c>GC.Collect</c> (é a situação real do app);
/// o resumo mostra os objetos antes e depois de uma coleta para separar "vazou" de "ainda não coletado".
/// </summary>
static class AjustesCustoBehavior
{
    const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr process, int flags);

    public static void Run(string? voltasArg)
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false); // os nomes das categorias têm acento
        int voltas = int.TryParse(voltasArg, out var v) && v > 0 ? v : 30;
        using var form = new MainForm(true) { StartPosition = FormStartPosition.Manual, Location = new Point(-8000, 0), ShowInTaskbar = false }; // Normal fora da tela (x=-8000), como o encaixe e o palco: minimizado o layout não corre e a medida sai menor que a real
        Exception? failure = null;
        form.Shown += async (_, _) =>
        {
            try { await Medir(form, voltas); }
            catch (Exception ex) { failure = ex; }
            finally { form.Close(); }
        };
        Application.Run(form);
        if (failure != null) throw failure;
    }

    static async Task Medir(MainForm form, int voltas)
    {
        await Task.Delay(800); // a abertura assenta antes de medir
        var pagina = Field<SettingsView>(form, "_settingsPage");
        var categorias = new List<string> { "Perfil", "Aparência", "Assistir", "Notificações", "Conexão", "Sistema", "Diagnóstico" }; // as do BuildSettingsPage (MainForm.Ajustes.cs)
        double montagem = (double)form.GetType().GetField("_montagemAjustesMs", Hidden)!.GetValue(form)!;
        Console.WriteLine($"AJUSTES-CUSTO voltas={voltas} categorias={categorias.Count}");
        Console.WriteLine($"montagem_ms={montagem:F1} (BuildSettingsPage no construtor, uma vez)");
        Print("inicio", Snapshot());

        var tempos = categorias.ToDictionary(c => c, _ => new List<double>());
        var abrirTela = new List<double>();
        for (int volta = 0; volta < voltas; volta++)
        {
            var w = Stopwatch.StartNew();
            Call(form, "ShowSettings");
            abrirTela.Add(w.Elapsed.TotalMilliseconds);
            foreach (var c in categorias)
            {
                // sai da categoria atual para a abertura ser real (SelectCategory ignora a que já está à vista)
                if (pagina.SelectedCategory == c) pagina.SelectCategory(categorias.First(x => x != c));
                w.Restart();
                pagina.SelectCategory(c);
                tempos[c].Add(w.Elapsed.TotalMilliseconds);
            }
            Call(form, "ShowView", false);
            Application.DoEvents();
            if (volta == 0) Print("volta1", Snapshot());
        }
        Print("fim_sem_coleta", Snapshot());
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        await Task.Delay(300);
        Print("fim_apos_coleta", Snapshot());

        Console.WriteLine($"abrir_configuracoes_ms mediana={Mediana(abrirTela):F1} p95={P95(abrirTela):F1} max={abrirTela.Max():F1} (ShowSettings, com a barra e o layout)");
        foreach (var c in categorias)
        {
            var t = tempos[c];
            Console.WriteLine($"categoria {c}: primeira={t[0]:F1} mediana={Mediana(t):F1} p95={P95(t):F1} max={t.Max():F1} ms");
        }
        Console.WriteLine("OK: so mediu (sem limite).");
    }

    static (int Gdi, int GdiPico, int User, int UserPico, double WorkingMb, double ManagedMb, int Handles) Snapshot()
    {
        using var p = Process.GetCurrentProcess();
        return (GetGuiResources(p.Handle, 0), GetGuiResources(p.Handle, 2), GetGuiResources(p.Handle, 1), GetGuiResources(p.Handle, 4),
            p.WorkingSet64 / 1048576.0, GC.GetTotalMemory(false) / 1048576.0, p.HandleCount);
    }

    static void Print(string nome, (int Gdi, int GdiPico, int User, int UserPico, double WorkingMb, double ManagedMb, int Handles) s) =>
        Console.WriteLine($"{nome}: gdi={s.Gdi} (pico {s.GdiPico}) user={s.User} (pico {s.UserPico}) working_mb={s.WorkingMb:F0} gerenciado_mb={s.ManagedMb:F0} handles={s.Handles}");

    static double Mediana(List<double> l) { var o = l.OrderBy(x => x).ToList(); return o[o.Count / 2]; }
    static double P95(List<double> l) { var o = l.OrderBy(x => x).ToList(); return o[Math.Min(o.Count - 1, (int)Math.Ceiling(o.Count * 0.95) - 1)]; }
    static T Field<T>(object o, string name) => (T)o.GetType().GetField(name, Hidden)!.GetValue(o)!;
    static object? Call(object o, string name, params object[] args) => o.GetType().GetMethod(name, Hidden)!.Invoke(o, args);
}

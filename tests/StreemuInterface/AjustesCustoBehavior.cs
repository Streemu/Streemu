using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Streemu;
using Streemu.Ui;
using Streemu.Util;

/// <summary>
/// Linha de base do custo das Configurações (plano de correção das Configurações, F0): abre e fecha as Configurações N vezes, abre cada categoria em
/// cada volta e imprime os objetos GDI/USER, a memória, os handles e os tempos. Os tempos <b>só são impressos</b>, sem limite (as fatias seguintes
/// o acrescentam a partir destes números); só falha a conta de recálculos do histórico, no fim (<c>ConferirHistorico</c>). O MainForm abre com a janela Normal fora da tela (x=-8000), sem rede, sem estado pessoal e sem player.
/// Uso: <c>StreemuInterface.exe --ajustes-custo [voltas]</c> (padrão 30). As voltas rodam SEM <c>GC.Collect</c> (é a situação real do app);
/// o resumo mostra os objetos antes e depois de uma coleta para separar "vazou" de "ainda não coletado".
/// Fixa <c>STREEMU_UI=winforms</c> (a casca web contamina a medida). Depois da passada principal (linhas <c>categoria X:</c>, intactas para comparar com a F0),
/// <c>MedirPartes</c> repete o SelectCategory por reflexão em até 10 voltas e imprime uma linha <c>partes X:</c> por categoria (medianas por parte, outros, máximo do total, relayout_aninhado e
/// a mediana da passada principal ao lado, para conferir a fidelidade da réplica) e uma <c>segmented X:</c> por categoria (custo de medir texto dos Segmented).
/// </summary>
static class AjustesCustoBehavior
{
    const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr process, int flags);

    public static void Run(string? voltasArg)
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false); // os nomes das categorias têm acento
        int voltas = int.TryParse(voltasArg, out var v) && v > 0 ? v : 30;
        // Mede a página WinForms de verdade: com a casca web ligada (ChaveInterfaceWeb.Ligada lê a variável a cada chamada) a medida sai contaminada.
        Environment.SetEnvironmentVariable("STREEMU_UI", "winforms");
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
        // worktree antigo pode não ter o campo: NaN em vez de quebrar
        double montagem = form.GetType().GetField("_montagemAjustesMs", Hidden)?.GetValue(form) is double m ? m : double.NaN;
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
        MedirPartes(form, pagina, categorias, voltas, tempos);
        ConferirHistorico(form, pagina);
        Console.WriteLine("OK: tempos so medidos (sem limite); recalculos do historico dentro do limite.");
    }

    /// <summary>
    /// Cada envio do histórico não pode voltar a custar uma conta de layout em todos os painéis acima dele: com 14 envios o Diagnóstico levava 2,6 s para abrir (2026-12-29).
    /// Conta eventos <c>Layout</c>, e não tempo, para não depender do PC: eram 20 por envio e passaram a 8. Fictício, na pasta temporária do teste (<c>Program.IsolarTelemetria</c>).
    /// </summary>
    static void ConferirHistorico(MainForm form, SettingsView pagina)
    {
        const int envios = 14, limite = 12;
        // N contra 2N, não contra zero: a parte fixa da página (e a rolagem, que aparece nos dois) se cancela
        int[] contas = new int[2];
        Streemu.Telemetria.HistoricoEnvios.Apagar();
        for (int i = 0; i < envios * 2; i++)
        {
            Streemu.Telemetria.HistoricoEnvios.Registrar($"pacote-{i}", "FalhaGrave", "Completo", "sessao", "sincronia-1.csv", 40_000 + i);
            if ((i + 1) % envios == 0) contas[i / envios] = Recalculos(form, pagina);
        }
        Streemu.Telemetria.HistoricoEnvios.Apagar();
        double porEnvio = (contas[1] - contas[0]) / (double)envios;
        Console.WriteLine($"historico: recalculos com_{envios}={contas[0]} com_{envios * 2}={contas[1]} por_envio={porEnvio:F1} (limite {limite})");
        if (porEnvio <= 0) throw new InvalidOperationException("histórico: os envios fictícios não apareceram na página Diagnóstico, a conta não provou nada");
        if (porEnvio > limite) throw new InvalidOperationException($"histórico: {porEnvio:F1} recálculos de layout por envio (limite {limite}); o Diagnóstico volta a demorar para abrir com histórico (SettingsLayout.Constrain)");
    }

    /// <summary>Quantas contas de layout a troca para o Diagnóstico dispara, com as linhas do histórico já montadas por uma abertura anterior.</summary>
    static int Recalculos(MainForm form, SettingsView pagina)
    {
        Call(form, "ShowSettings");
        pagina.SelectCategory("Perfil");
        pagina.SelectCategory("Diagnóstico");
        pagina.SelectCategory("Perfil");
        int total = 0;
        LayoutEventHandler contar = (_, _) => total++;
        var controles = Descendentes(Field<Panel>(pagina, "_body")).ToList();
        foreach (var c in controles) c.Layout += contar;
        pagina.SelectCategory("Diagnóstico");
        foreach (var c in controles) c.Layout -= contar;
        Call(form, "ShowView", false);
        return total;
    }

    /// <summary>
    /// Decompõe o <c>SettingsView.SelectCategory</c> (Ui/SettingsView.cs) em partes, repetindo-o por reflexão com um cronômetro entre uma etapa e outra.
    /// Roda DEPOIS da passada acima, que fica intacta para comparar com a F0. Se o SelectCategory mudar, esta réplica precisa acompanhar.
    /// </summary>
    static void MedirPartes(MainForm form, SettingsView pagina, List<string> categorias, int voltas, Dictionary<string, List<double>> principal)
    {
        var body = Field<Panel>(pagina, "_body");
        var pages = (System.Collections.IList)Field<object>(pagina, "_pages");
        var scroll = Field<Dictionary<string, int>>(pagina, "_scroll");
        var category = Field<CategoryPicker>(pagina, "_category");
        var selectedField = typeof(SettingsView).GetField("_selected", Hidden)!;
        var style = typeof(SettingsView).GetMethod("StyleCategoryButton", BindingFlags.NonPublic | BindingFlags.Static)!;
        // eventos de campo: o campo de apoio tem o nome do evento; ausente em worktree antigo -> pula
        var changed = typeof(SettingsView).GetField("CategoryChanged", Hidden)?.GetValue(pagina) as Action<string>;
        var opened = typeof(SettingsView).GetField("CategoryOpened", Hidden)?.GetValue(pagina) as Action<string, double>;
        var itens = pages.Cast<object>().Select(p => (Name: (string)p.GetType().GetField("Item1")!.GetValue(p)!,
            Content: (Control)p.GetType().GetField("Item2")!.GetValue(p)!, Button: (Button)p.GetType().GetField("Item3")!.GetValue(p)!)).ToList();
        var layingOutPage = typeof(SettingsView).GetField("_layingOutPage", Hidden);
        string[] partes = ["visivel", "indice", "resume", "layout_constrain", "layout_resume", "rolagem", "tratador_changed", "tratador_opened", "outros", "total"];
        var t = categorias.ToDictionary(c => c, _ => partes.ToDictionary(p => p, _ => new List<double>()));
        var nested = categorias.ToDictionary(c => c, _ => 0);
        double Ms(long a, long b) => Stopwatch.GetElapsedTime(a, b).TotalMilliseconds;
        voltas = Math.Min(voltas, 10); // a decomposição não precisa das 30 voltas da passada principal (o caso tem limite de tempo)

        Call(form, "ShowSettings");
        for (int volta = 0; volta < voltas; volta++)
        {
            foreach (var c in categorias)
            {
                if (pagina.SelectedCategory == c) pagina.SelectCategory(categorias.First(x => x != c)); // abertura real: sai da categoria antes (não medido)
                // o ResumeLayout do corpo pode disparar o ClientSizeChanged, que no real chama o LayoutPage inteiro (SettingsView.cs:29) dentro da parte "resume": conta-os
                int aninhados = 0;
                EventHandler contar = (_, _) => aninhados++;
                body.ClientSizeChanged += contar;
                long t0 = Stopwatch.GetTimestamp();
                string atual = pagina.SelectedCategory;
                if (atual.Length > 0) scroll[atual] = -body.AutoScrollPosition.Y;
                body.SuspendLayout();
                long t1 = Stopwatch.GetTimestamp();
                foreach (var p in itens) { p.Content.Visible = p.Name == c; style.Invoke(null, [p.Button, p.Name == c]); }
                long t2 = Stopwatch.GetTimestamp();
                selectedField.SetValue(pagina, c);
                body.AutoScrollPosition = Point.Empty;
                category.SelectedIndex = itens.FindIndex(p => p.Name == c);
                long t3 = Stopwatch.GetTimestamp();
                body.ResumeLayout();
                long t4 = Stopwatch.GetTimestamp();
                // LayoutPage (Ui/SettingsView.cs:149-164) como no real: _layingOutPage ligado e Constrain dentro do Suspend/Resume do corpo; sem o guarda de deslize
                var content = itens.First(p => p.Name == c).Content;
                int pad = UiScale.Dp(pagina, UiMetrics.PagePadding);
                int width = Math.Max(UiScale.Dp(pagina, 180), Math.Min(UiScale.Dp(pagina, UiMetrics.SettingsContentMax), body.ClientSize.Width - pad * 2 - SystemInformation.VerticalScrollBarWidth));
                long t5, t6, t7;
                layingOutPage?.SetValue(pagina, true);
                try
                {
                    body.SuspendLayout();
                    t5 = Stopwatch.GetTimestamp();
                    SettingsLayout.Constrain(content, width);
                    t6 = Stopwatch.GetTimestamp();
                    content.Location = new Point(pad, pad + body.AutoScrollPosition.Y);
                    body.ResumeLayout();
                    t7 = Stopwatch.GetTimestamp();
                }
                finally { layingOutPage?.SetValue(pagina, false); }
                body.AutoScrollPosition = new Point(0, scroll.GetValueOrDefault(c));
                long t8 = Stopwatch.GetTimestamp();
                changed?.Invoke(c);
                long t9 = Stopwatch.GetTimestamp();
                opened?.Invoke(c, Ms(t0, t9));
                long t10 = Stopwatch.GetTimestamp();
                body.ClientSizeChanged -= contar;
                nested[c] += aninhados;
                var d = t[c];
                d["visivel"].Add(Ms(t1, t2)); d["indice"].Add(Ms(t2, t3)); d["resume"].Add(Ms(t3, t4));
                d["layout_constrain"].Add(Ms(t5, t6)); d["layout_resume"].Add(Ms(t6, t7));
                d["rolagem"].Add(Ms(t7, t8)); d["tratador_changed"].Add(Ms(t8, t9)); d["tratador_opened"].Add(Ms(t9, t10));
                d["total"].Add(Ms(t0, t10));
                d["outros"].Add(Ms(t0, t10) - (Ms(t1, t2) + Ms(t2, t3) + Ms(t3, t4) + Ms(t5, t6) + Ms(t6, t7) + Ms(t7, t8) + Ms(t8, t9) + Ms(t9, t10))); // o que ficou entre as marcas (Suspend, leitura do tamanho)
            }
        }
        Call(form, "ShowView", false);
        Application.DoEvents();
        // Uma linha por categoria (o Rodar-InterfaceCheck só mostra as últimas 40 linhas): medianas em ms, máximo só do total (com 10 voltas o p95 seria o máximo), "outros" = total menos a soma das partes, "relayout_aninhado" = ClientSizeChanged do corpo nas voltas (cada um roda um LayoutPage real); "principal" é a mediana
        // da passada principal da mesma categoria, para conferir que a réplica reproduz o SelectCategory real.
        foreach (var c in categorias)
        {
            var d = t[c];
            string partesTxt = string.Join(" ", partes.Where(p => p != "total").Select(p => $"{p}={Mediana(d[p]):F2}"));
            Console.WriteLine($"partes {c}: {partesTxt} total={Mediana(d["total"]):F2} total_max={d["total"].Max():F2} relayout_aninhado={nested[c]} principal={Mediana(principal[c]):F2} ms (mediana de {voltas} voltas)");
        }
        // Segmented: custo de medir texto, somado por categoria em todos os Segmented da página; mediana de 10 repetições.
        // FitWidth chama ItemWidth duas vezes por dentro: os dois totais NÃO somam.
        var itemWidth = typeof(Segmented).GetProperty("ItemWidth", Hidden);
        foreach (var p in itens)
        {
            var segs = Descendentes(p.Content).OfType<Segmented>().ToList();
            var fits = new List<double>(); var items = new List<double>();
            for (int i = 0; i < 10; i++)
            {
                var w = Stopwatch.StartNew();
                foreach (var s in segs) s.FitWidth(Math.Max(1, s.Width));
                fits.Add(w.Elapsed.TotalMilliseconds);
                w.Restart();
                if (itemWidth != null) foreach (var s in segs) _ = itemWidth.GetValue(s);
                items.Add(itemWidth != null ? w.Elapsed.TotalMilliseconds : double.NaN);
            }
            Console.WriteLine($"segmented {p.Name}: n={segs.Count} FitWidth_total={Mediana(fits):F2} ItemWidth_total={Mediana(items):F2} ms (mediana de 10)");
        }
    }

    static IEnumerable<Control> Descendentes(Control raiz)
    {
        foreach (Control filho in raiz.Controls) { yield return filho; foreach (var neto in Descendentes(filho)) yield return neto; }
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

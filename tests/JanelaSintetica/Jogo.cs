using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

/// <summary>
/// Faz de conta que é um jogo em tela cheia sem borda (docs/TESTE-ENTRE-DOIS-PCS.md): toma o foco ao abrir, desenha a 60 fps e grava num arquivo tudo o que um jogo sentiria
/// (perder o foco ou o teclado, ser minimizado, outra janela por cima) e os quadros de cada segundo. Não mede placa de vídeo: o desenho é na CPU. Esc fecha.
/// </summary>
sealed class Jogo : Form
{
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint qual);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Ret r);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, char[] nome, int max);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int qual, out int valor, int tamanho);
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
    struct Ret { public int L, T, R, B; }
    const uint Acima = 3; // GW_HWNDPREV

    readonly StreamWriter _arq;
    readonly Stopwatch _relogio = Stopwatch.StartNew();
    readonly HashSet<string> _porCima = [];
    readonly BufferedGraphicsContext _contexto = new();
    BufferedGraphics? _tela;
    volatile bool _fechando;
    bool _fechado;
    int _quadros, _total;
    double _ultimo, _maior;

    public Jogo(string arquivo, int monitor)
    {
        _arq = new StreamWriter(arquivo, append: false) { AutoFlush = true };
        Text = "StreemuSintetica-jogo";
        FormBorderStyle = FormBorderStyle.None; AutoScaleMode = AutoScaleMode.None; StartPosition = FormStartPosition.Manual; KeyPreview = true;
        var telas = Screen.AllScreens;
        Bounds = telas[Math.Clamp(monitor, 0, telas.Length - 1)].Bounds;
        SetStyle(ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }

    void Anotar(string o) { if (!_fechado) _arq.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {o}"); } // fechando, o Windows ainda avisa a perda do foco

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Activate();
        timeBeginPeriod(1);
        Anotar($"abriu {Width}x{Height}");
        var seg = new System.Windows.Forms.Timer { Interval = 1000 };
        seg.Tick += (_, _) => { Anotar($"quadros {_quadros} maior_intervalo_ms {_maior:0}"); _quadros = 0; _maior = 0; OlharPorCima(); };
        seg.Start();
        new Thread(() =>
        {
            while (!_fechando)
            {
                double espera = (_total + 1) * 1000.0 / 60 - _relogio.Elapsed.TotalMilliseconds;
                if (espera > 1) Thread.Sleep((int)espera);
                try { Invoke(Quadro); } catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException) { return; }
            }
        }) { IsBackground = true }.Start();
    }

    void Quadro()
    {
        if (_fechando) return;
        double agora = _relogio.Elapsed.TotalMilliseconds;
        if (_ultimo > 0) _maior = Math.Max(_maior, agora - _ultimo);
        _ultimo = agora;
        _total = Math.Max(_total + 1, (int)(agora * 60 / 1000)); // atrasou: pula, como um jogo com limite de fps
        _quadros++;
        if (ClientSize.Width < 100) return;
        _tela ??= _contexto.Allocate(CreateGraphics(), ClientRectangle);
        var g = _tela.Graphics;
        g.SmoothingMode = SmoothingMode.None;
        g.Clear(Color.FromArgb(24, 60, 48));
        using var fonte = new Font("Segoe UI", ClientSize.Height / 10f, FontStyle.Bold, GraphicsUnit.Pixel);
        g.DrawString("jogo de teste " + _total, fonte, Brushes.White, 60, ClientSize.Height * 0.4f);
        g.FillRectangle(Brushes.Orange, (int)(_total * 9L % (ClientSize.Width - 80)), ClientSize.Height * 0.65f, 80, 80);
        _tela.Render();
    }

    /// <summary>Janelas à vista acima desta e sobre ela. A das mensagens aparecer aqui é o esperado; a principal do Streemu, não.</summary>
    void OlharPorCima()
    {
        var agora = new HashSet<string>();
        for (var h = GetWindow(Handle, Acima); h != IntPtr.Zero; h = GetWindow(h, Acima))
        {
            if (!IsWindowVisible(h) || !GetWindowRect(h, out var r) || r.R - r.L < 2 || r.B - r.T < 2) continue;
            if (DwmGetWindowAttribute(h, 14, out var escondida, 4) == 0 && escondida != 0) continue;
            if (!Bounds.IntersectsWith(Rectangle.FromLTRB(r.L, r.T, r.R, r.B))) continue;
            GetWindowThreadProcessId(h, out var pid);
            var classe = new char[80]; int n = GetClassNameW(h, classe, classe.Length);
            string dono; try { using var p = Process.GetProcessById((int)pid); dono = p.ProcessName; } catch (ArgumentException) { continue; }
            // sem o título: pode ter coisa pessoal de quem usa o PC
            agora.Add($"{dono} {new string(classe, 0, n)} {r.R - r.L}x{r.B - r.T}");
        }
        foreach (var j in agora) if (_porCima.Add(j)) Anotar("por_cima " + j);
        foreach (var j in _porCima.Where(j => !agora.Contains(j)).ToArray()) { _porCima.Remove(j); Anotar("saiu_de_cima " + j); }
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case 0x0006: Anotar((m.WParam.ToInt64() & 0xFFFF) == 0 ? "PERDEU_FOCO" : "ganhou_foco"); break;                 // WM_ACTIVATE
            case 0x0008: Anotar("PERDEU_TECLADO"); break;                                                                     // WM_KILLFOCUS
            case 0x001C: Anotar(m.WParam == IntPtr.Zero ? "APP_DESATIVADO" : "app_ativado"); break;                          // WM_ACTIVATEAPP
            case 0x0005 when m.WParam.ToInt64() == 1: Anotar("MINIMIZADO"); break;                                          // WM_SIZE
        }
        base.WndProc(ref m);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _fechando = true; timeEndPeriod(1);
        Anotar("fechou"); _fechado = true; _tela?.Dispose(); _contexto.Dispose(); _arq.Dispose();
        base.OnFormClosed(e);
    }
}

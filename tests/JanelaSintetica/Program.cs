using System.Diagnostics;
using System.Runtime.InteropServices;

// Fonte sintética do sandbox de dev (spec 056, F6): uma janela nossa, animada a 60 fps, para o app transmitir no lugar de um jogo.
// "JanelaSintetica jogo <arquivo> [monitor]" abre o jogo de mentira do teste entre dois PCs (Jogo.cs).
// Uso: JanelaSintetica <nome> <#RRGGBB>. Título "StreemuSintetica-<nome>" (o app a escolhe por ele). Fundo na cor da pessoa, nome e contador grandes
// e, no alto, o contador em 16 blocos preto/branco (bit mais alto à esquerda), que o sandbox decodifica dos quadros do player de quem assiste.
// Abre sem tomar o foco e atrás das outras janelas (nunca minimizada: o gfxcapture não lê janela minimizada).
var nome = args.Length > 0 ? args[0] : "fonte";
var cor = nome == "jogo" ? Color.Empty : ColorTranslator.FromHtml(args.Length > 1 ? args[1] : "#2060C0");
ApplicationConfiguration.Initialize();
Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
if (nome == "jogo") Application.Run(new Jogo(args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "streemu-jogo.txt"), args.Length > 2 && int.TryParse(args[2], out int m) ? m : 0));
else Application.Run(new Janela(nome, cor));

sealed class Janela : Form
{
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr depois, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int modo);
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
    static readonly IntPtr Fundo = 1;
    const uint SemMover = 0x2, SemTamanho = 0x1, SemAtivar = 0x10;
    const int MostrarSemAtivar = 4;

    readonly string _nome;
    readonly Color _cor;
    readonly Stopwatch _relogio = Stopwatch.StartNew();
    volatile bool _fechando;
    int _quadro;

    public Janela(string nome, Color cor)
    {
        _nome = nome; _cor = cor;
        Text = "StreemuSintetica-" + nome;
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.Manual; Location = new Point(40, 40);
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(1280, 720); // nunca o tamanho de um monitor: o app trataria como jogo em tela cheia e capturaria o monitor
        DoubleBuffered = true;
        SetStyle(ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        SetWindowPos(Handle, Fundo, 0, 0, 0, 0, SemMover | SemTamanho | SemAtivar);
        timeBeginPeriod(1);
        new Thread(() =>
        {
            long prox = 0;
            while (!_fechando)
            {
                prox++;
                double espera = prox * 1000.0 / 60 - _relogio.Elapsed.TotalMilliseconds;
                if (espera > 1) Thread.Sleep((int)espera);
                try { if (!_fechando) BeginInvoke(() => { _quadro = (int)(_relogio.Elapsed.TotalSeconds * 60); Invalidate(); }); }
                catch (InvalidOperationException) { return; } // fechando
            }
        }) { IsBackground = true }.Start();
    }

    // "Mostrar área de trabalho" minimiza mesmo sem o botão, e minimizada a captura para: volta sozinha, sem foco e atrás das outras.
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState != FormWindowState.Minimized || _fechando || !IsHandleCreated) return;
        BeginInvoke(() =>
        {
            if (_fechando) return;
            ShowWindow(Handle, MostrarSemAtivar);
            SetWindowPos(Handle, Fundo, 0, 0, 0, 0, SemMover | SemTamanho | SemAtivar);
        });
    }

    protected override void OnFormClosed(FormClosedEventArgs e) { _fechando = true; timeEndPeriod(1); base.OnFormClosed(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int w = ClientSize.Width, h = ClientSize.Height, q = _quadro;
        if (w <= 80 || h < 8) return; // minimizada: área 0 daria letra de tamanho 0 (exceção na tela em 2026-12-24)
        g.Clear(_cor);
        int faixa = h / 8;
        for (int i = 0; i < 16; i++)
            g.FillRectangle((q >> (15 - i) & 1) != 0 ? Brushes.White : Brushes.Black, i * w / 16, 0, (i + 1) * w / 16 - i * w / 16, faixa);
        using var grande = new Font("Segoe UI", h / 8f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(_nome, grande, Brushes.White, new RectangleF(0, h * 0.25f, w, h * 0.2f), fmt);
        g.DrawString(q.ToString(), grande, Brushes.White, new RectangleF(0, h * 0.55f, w, h * 0.2f), fmt);
        int x = (int)((q * 7L) % (w - 80));
        g.FillRectangle(Brushes.Yellow, x, h - 100, 80, 80);
    }
}

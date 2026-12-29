using System.Runtime.InteropServices;
using Streemu.Util;

namespace Streemu.Ui.Web;

// As duas janelas nossas do palco na casca web. Nenhuma tem interface desenhada em WinForms: a faixa é uma página (palco-controles) e a janela pequena só hospeda o vídeo.

/// <summary>
/// A faixa de controles solta sobre o vídeo (tela cheia e janela pequena): janela sem borda com um navegador próprio. Nasce quente e escondida; aparecer não toma o foco.
/// Quem decide sumir é a página (<c>palco.controles</c>).
/// </summary>
internal sealed class FaixaDoPalco : Form
{
    /// <summary>A medida da faixa em px CSS: a da barra (40 de altura mais a folga de 4), que a página preenche inteira.</summary>
    const int Largura = 720, Altura = 48;

    readonly Panel _miolo = new() { Dock = DockStyle.Fill };
    readonly string _papel;
    readonly Func<ModuloDaPonte> _modulo;
    readonly Func<double> _pxDaPagina, _escala;
    CascaWeb? _casca;
    bool _paginaPronta;
    int _quedas;
    Form? _dona;
    Rectangle _onde;
    /// <summary>Depois de tantas quedas da página, a faixa não é mais tentada nesta live.</summary>
    const int TentativasDaPagina = 3;

    public FaixaDoPalco(string papel, Func<ModuloDaPonte> modulo, Func<double> pxDaPagina, Func<double> escala)
    {
        _papel = papel; _modulo = modulo; _pxDaPagina = pxDaPagina; _escala = escala;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Text = UiBrand.Name;
        BackColor = Theme.SurfaceRaised;
        Location = new Point(-32000, -32000);
        Controls.Add(_miolo);
    }

    /// <summary>A pessoa quer a faixa à vista (a janela pode ainda estar subindo o navegador).</summary>
    public bool Querida { get; private set; }

    protected override bool ShowWithoutActivation => true;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try { int redondo = 2; _ = DwmSetWindowAttribute(Handle, 33, ref redondo, sizeof(int)); } // cantos arredondados do Windows 11; no 10 ficam retos
        catch (DllNotFoundException) { }
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr janela, int atributo, ref int valor, int tamanho);

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80; // WS_EX_TOOLWINDOW: fora do Alt+Tab
            return cp;
        }
    }

    /// <summary>Sobe o navegador uma vez, com a janela fora da tela.</summary>
    public void Aquecer(Form dono)
    {
        if (_casca != null || IsDisposed || _quedas >= TentativasDaPagina) return;
        _dona = dono;
        Location = new Point(-32000, -32000);
        Size = Medida(int.MaxValue);
        Show(dono);
        var casca = _casca = new CascaWeb(_miolo, () => RecursosWeb.PaginaDosControles(_papel, Theme.IsLight ? "claro" : "escuro"), _escala,
            Theme.SurfaceRaised, estadoProprio: new EstadoDaCasca(), nomeAcessivel: "Controles da live");
        casca.Ponte.Registrar(_modulo());
        casca.Ponte.Registrar(EmotesDaPonte.Criar(() => ReacoesNaTela.ImagensDosEmotes.Servico));
        // a janela só vai para cima do vídeo com a página pronta: antes disso ela é um retângulo opaco
        casca.PaginaPronta += () => { if (_casca != casca) return; _paginaPronta = true; BeginInvoke(PorNoLugar); };
        casca.CaiuParaWinForms += _ => { if (IsHandleCreated && !IsDisposed) BeginInvoke(() => Cair(casca)); };
        _ = Subir(casca);
    }

    async Task Subir(CascaWeb casca)
    {
        if (!await casca.IniciarAsync()) Cair(casca);
    }

    public void EmotesMudaram() => _casca?.EmitirModuloMudou(EmotesDaPonte.Modulo);

    /// <summary>A página morreu (ou nem subiu): sem ela não há quem mande esconder. A próxima vez recria, até o limite.</summary>
    void Cair(CascaWeb casca)
    {
        if (_casca != casca || IsDisposed) return;
        _casca = null;
        _paginaPronta = false;
        _quedas++;
        Hide();
        casca.Dispose();
    }

    void PorNoLugar()
    {
        if (IsDisposed || !_paginaPronta) return;
        if (!Querida) { Hide(); return; }
        if (_onde.IsEmpty) return;
        if (Bounds != _onde) Bounds = _onde;
        if (!Visible && _dona is { IsDisposed: false } dona) Show(dona);
        Apareceu?.Invoke();
    }

    Size Medida(int larguraDoVideo)
    {
        double e = _pxDaPagina();
        return new Size(Math.Max(120, Math.Min((int)Math.Round(Largura * e), larguraDoVideo)), (int)Math.Round(Altura * e));
    }

    /// <summary>Aparece embaixo e no meio do vídeo (px de tela), sem tomar o foco.</summary>
    public void Mostrar(Form dono, Rectangle video)
    {
        if (IsDisposed || video.IsEmpty) return;
        Querida = true;
        _dona = dono;
        Aquecer(dono);
        var medida = Medida(video.Width);
        _onde = new Rectangle(video.X + (video.Width - medida.Width) / 2, video.Bottom - medida.Height - Math.Min(16, video.Height / 20), medida.Width, medida.Height);
        PorNoLugar();
    }

    /// <summary>Dá o teclado à página da faixa, para escrever uma reação (spec 041). É a pessoa quem pede, com o Streemu em uso: nunca acontece sozinho.</summary>
    public void Focar()
    {
        if (IsDisposed || !_paginaPronta || !Visible) return;
        Activate();
        _casca?.Focar();
    }

    public void Esconder()
    {
        Querida = false;
        if (!IsDisposed && ActiveForm == this) // escondida com o teclado nela, o Windows o daria a outro programa
        {
            _dona?.Activate();
            DevolveuOTeclado?.Invoke();
        }
        if (!IsDisposed && Visible && _paginaPronta) Hide();
        else if (!IsDisposed && !_paginaPronta) Location = new Point(-32000, -32000); // ainda subindo: fica fora da tela
    }

    /// <summary>A faixa sumiu com o teclado nela e a dona está ativa de novo. O WinForms devolve o teclado ao último controle dele, que pode ser a barra lateral escondida, e é a página do palco que trata R, M e F.</summary>
    public event Action? DevolveuOTeclado;

    /// <summary>A faixa acabou de ir para cima do vídeo.</summary>
    public event Action? Apareceu;

    public void Atualizar() => _casca?.EmitirModuloMudou(PalcoDaPonte.Modulo);

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _casca?.Dispose(); _casca = null; }
        base.Dispose(disposing);
    }
}

/// <summary>
/// A janela pequena de uma live: sem borda, sempre no topo, com a peça do vídeo dentro. A moldura fina redimensiona (na proporção do vídeo); arrastar o vídeo (ou a faixa de cima,
/// quando o player é uma janela própria) move. Fechá-la devolve o vídeo ao palco e nunca encerra a live.
/// </summary>
internal sealed class JanelaPequenaDoPalco : Form
{
    const int Borda = 5, FaixaDeArrasto = 22;
    const int WmNcHitTest = 0x84, WmNcLButtonDown = 0xA1, WmSizing = 0x214, HtCaption = 2;

    bool _seguida;

    /// <summary>Onde a peça do vídeo entra (ou sobre onde a janela própria do player fica).</summary>
    public Panel Conteudo { get; } = new() { Dock = DockStyle.Fill, BackColor = Theme.VideoMargin };
    /// <summary>A proporção do vídeo, para o redimensionar.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<double> Proporcao { get; set; } = () => 16d / 9;
    /// <summary>Pediram para fechar (Alt+F4): o dono devolve o vídeo ao palco.</summary>
    public event Action? Voltar;
    /// <summary>A janela andou ou mudou de tamanho.</summary>
    public event Action? Mexeu;

    /// <summary>Uma tecla com o foco nesta janela; verdadeiro = tratada.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<Keys, bool>? Tecla { get; set; }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) => Tecla?.Invoke(keyData) == true || base.ProcessCmdKey(ref msg, keyData);

    public JanelaPequenaDoPalco(bool seguida)
    {
        _seguida = seguida;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        Text = $"{UiBrand.Name} — janela pequena";
        BackColor = Theme.SurfaceRaised;
        MinimumSize = new Size(240, 140);
        Padding = new Padding(Borda, seguida ? FaixaDeArrasto : Borda, Borda, Borda);
        Controls.Add(Conteudo);
    }

    public Rectangle VideoNaTela => Conteudo.RectangleToScreen(Conteudo.ClientRectangle);

    /// <summary>O player passou a ter (ou deixou de ter) janela própria: a faixa de arrasto entra ou sai.</summary>
    public void DefinirSeguida(bool seguida)
    {
        if (seguida == _seguida) return;
        _seguida = seguida;
        Padding = new Padding(Borda, seguida ? FaixaDeArrasto : Borda, Borda, Borda);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80;
            return cp;
        }
    }

    /// <summary>Começa o arrasto da janela pelo mouse, como numa barra de título (o botão já está apertado sobre o vídeo).</summary>
    public void Arrastar()
    {
        if (IsDisposed || (Control.MouseButtons & MouseButtons.Left) == 0) return;
        ReleaseCapture();
        SendMessage(Handle, WmNcLButtonDown, HtCaption, IntPtr.Zero);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.CloseReason != CloseReason.UserClosing) return;
        e.Cancel = true;
        Voltar?.Invoke();
    }

    protected override void OnMove(EventArgs e) { base.OnMove(e); Mexeu?.Invoke(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Mexeu?.Invoke(); }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmNcHitTest)
        {
            var p = PointToClient(new Point((short)((long)m.LParam & 0xFFFF), (short)(((long)m.LParam >> 16) & 0xFFFF)));
            const int Canto = 14;
            bool esquerda = p.X < Borda, direita = p.X >= Width - Borda, topo = p.Y < Borda, base_ = p.Y >= Height - Borda;
            if ((esquerda || direita) && p.Y < Canto) topo = true;
            if ((esquerda || direita) && p.Y >= Height - Canto) base_ = true;
            if ((topo || base_) && p.X < Canto) esquerda = true;
            if ((topo || base_) && p.X >= Width - Canto) direita = true;
            int codigo = topo ? esquerda ? 13 : direita ? 14 : 12 : base_ ? esquerda ? 16 : direita ? 17 : 15 : esquerda ? 10 : direita ? 11
                : _seguida && p.Y < FaixaDeArrasto ? HtCaption : 0;
            if (codigo != 0) { m.Result = codigo; return; }
        }
        if (m.Msg == WmSizing) Travar(ref m);
        base.WndProc(ref m);
    }

    /// <summary>Redimensionar mantém a proporção do vídeo (sem faixas pretas).</summary>
    void Travar(ref Message m)
    {
        var r = Marshal.PtrToStructure<Native.RECT>(m.LParam);
        int beira = (int)m.WParam; // 1 esquerda, 2 direita, 3 topo, 4 topo-esq, 5 topo-dir, 6 base, 7 base-esq, 8 base-dir
        int extraL = Padding.Horizontal, extraA = Padding.Vertical;
        double p = Math.Clamp(Proporcao(), 0.5, 4);
        if (beira is 3 or 6) r.Right = r.Left + (int)Math.Round((r.Bottom - r.Top - extraA) * p) + extraL;
        else
        {
            int altura = (int)Math.Round((r.Right - r.Left - extraL) / p) + extraA;
            if (beira is 4 or 5) r.Top = r.Bottom - altura; else r.Bottom = r.Top + altura;
        }
        Marshal.StructureToPtr(r, m.LParam, false);
        m.Result = 1;
    }

    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, int wParam, IntPtr lParam);
}

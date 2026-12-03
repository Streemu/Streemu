using Streemu.Util;

namespace Streemu.Ui.Insignias;

/// <summary>
/// A janela da revelação de insígnia nova (spec 042, seção 14): as insígnias novas de costas, uma por vez, da mais comum para a melhor; um clique vira (<c>Insignias/motor/revelacao.html</c>, numa
/// WebView2 pelo <see cref="InsigniaInterativa"/>). Só abre quando a pessoa pede (o pontinho e a linha "N insígnias novas" são o aviso); nada abre sozinho.
/// Sem o runtime da WebView2 (ou se ela cair), a janela vira a versão simples: o verso desenhado em GDI, um clique por insígnia e a frente é o cartão de sempre (<see cref="CartaoDaInsignia"/>),
/// sem animação nem som. Fechar no meio guarda o que ainda não virou: só o que passou por <c>aoVirar</c> é avisado ao servidor (quem chama).
/// Uso: <c>JanelaDeRevelacao.Mostrar(this, itens, leve, ids =&gt; ..., () =&gt; ...);</c>
/// </summary>
public sealed class JanelaDeRevelacao : Form
{
    const int LarguraDp = 560, AlturaDp = 740, MinimaLarguraDp = 420, MinimaAlturaDp = 600, VersoLarguraDp = 240, VersoAlturaDp = 336;

    static JanelaDeRevelacao? _aberta;
    /// <summary>A janela aberta agora (nula se não há); a vitrine de teste a fotografa.</summary>
    internal static JanelaDeRevelacao? Aberta => _aberta is { IsDisposed: false } a ? a : null;

    readonly Action<IReadOnlyList<string>> _aoVirar;
    readonly Action _aoFechar;
    readonly Queue<ItemDaRevelacao> _fila;
    readonly bool _leve;
    readonly int _total;
    InsigniaInterativa? _insignia;
    // a versão simples (GDI)
    Label? _dica;
    VersoDaInsignia? _verso;
    Button? _fechar;

    /// <summary>Abre a janela (se já há uma, só a traz para a frente). <paramref name="itens"/> já vêm na ordem em que viram; <paramref name="leve"/> é a opção "Animações leves".</summary>
    public static void Mostrar(Form dono, IReadOnlyList<ItemDaRevelacao> itens, bool leve, Action<IReadOnlyList<string>> aoVirar, Action aoFechar)
    {
        if (Aberta is { } existente) { existente.Activate(); return; }
        if (itens.Count == 0 || dono.IsDisposed) return;
        var janela = _aberta = new JanelaDeRevelacao(dono, itens, leve, aoVirar, aoFechar);
        janela.Show(dono);
        janela.Iniciar(itens);
    }

    JanelaDeRevelacao(Form dono, IReadOnlyList<ItemDaRevelacao> itens, bool leve, Action<IReadOnlyList<string>> aoVirar, Action aoFechar)
    {
        _aoVirar = aoVirar; _aoFechar = aoFechar; _leve = leve;
        _fila = new Queue<ItemDaRevelacao>(itens);
        _total = itens.Count;
        Text = RevelacaoDeInsignias.TituloDaRevelacao(itens.Count);
        AccessibleName = Text;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = false; MinimizeBox = false; ShowIcon = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.None; // as medidas vêm do dono (UiScale.Dp); escalar de novo dobraria o tamanho num monitor de outro DPI
        ClientSize = new Size(UiScale.Dp(dono, LarguraDp), UiScale.Dp(dono, AlturaDp));
        MinimumSize = new Size(UiScale.Dp(dono, MinimaLarguraDp), UiScale.Dp(dono, MinimaAlturaDp));
        KeyPreview = true;
        BackColor = Theme.SurfaceRaised;
        ForeColor = Theme.Text;
        Theme.Apply(this);
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); } };
        FormClosed += (_, _) =>
        {
            if (ReferenceEquals(_aberta, this)) _aberta = null;
            _insignia?.Dispose(); _insignia = null;
            _aoFechar();
        };
    }

    void Iniciar(IReadOnlyList<ItemDaRevelacao> itens)
    {
        if (!InsigniaInterativa.Disponivel()) { MontarVersaoSimples(); return; }
        var insignia = _insignia = new InsigniaInterativa(this);
        insignia.PedeFechar += () => { if (!IsDisposed) Close(); };
        var viradas = new HashSet<string>();
        insignia.Vista += ids => { if (!IsDisposed) { viradas.UnionWith(ids); _aoVirar(ids); } };
        insignia.Falhou += _ =>
        {
            if (IsDisposed || !ReferenceEquals(_insignia, insignia)) return;
            _insignia?.Dispose(); _insignia = null;
            // a versão simples continua de onde a WebView parou: o que já virou não vira de novo
            var resto = _fila.Where(i => !viradas.Contains(i.Id)).ToList();
            _fila.Clear(); foreach (var i in resto) _fila.Enqueue(i);
            MontarVersaoSimples();
        };
        _ = insignia.IniciarRevelacaoAsync(itens, Theme.SurfaceRaised, _leve);
    }

    // ------------------------------------------------------------------ a versão simples (sem WebView2)

    void MontarVersaoSimples()
    {
        _dica = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Top, Height = UiScale.Dp(this, 48), ForeColor = Theme.Text };
        _verso = new VersoDaInsignia { Size = new Size(UiScale.Dp(this, VersoLarguraDp), UiScale.Dp(this, VersoAlturaDp)), TabStop = true, AccessibleName = "Insígnia nova, de costas. Clique para virar", Cursor = Cursors.Hand };
        _fechar = new Button { Text = "Fechar", AutoSize = true, DialogResult = DialogResult.Cancel };
        _fechar.Click += (_, _) => Close();
        _verso.Click += (_, _) => Virar();
        _verso.KeyDown += (_, e) => { if (e.KeyCode is Keys.Enter or Keys.Space) { e.Handled = true; Virar(); } };
        Controls.Add(_verso); Controls.Add(_dica); Controls.Add(_fechar);
        Resize += (_, _) => Posicionar();
        Theme.Apply(this, _fechar);
        Posicionar();
        AtualizarTexto();
        _verso.Focus();
    }

    void Posicionar()
    {
        if (_verso == null || _fechar == null) return;
        _verso.Location = new Point((ClientSize.Width - _verso.Width) / 2, Math.Max(_dica!.Bottom + UiScale.Dp(this, 12), (ClientSize.Height - _verso.Height) / 2 - UiScale.Dp(this, 20)));
        _fechar.Location = new Point((ClientSize.Width - _fechar.Width) / 2, ClientSize.Height - _fechar.Height - UiScale.Dp(this, 20));
    }

    void AtualizarTexto()
    {
        if (_dica == null || _verso == null) return;
        _verso.Visible = _fila.Count > 0;
        _dica.Text = _fila.Count switch
        {
            0 => _total == 1 ? "Pronto. Sua insígnia já está no seu Perfil, em Insígnia e cor." : "Pronto. Suas insígnias já estão no seu Perfil, em Insígnia e cor.",
            1 => "Clique na insígnia para virar",
            _ => $"{RevelacaoDeInsignias.TextoDasNovas(_fila.Count)} · clique na insígnia para virar",
        };
    }

    /// <summary>Vira a próxima: avisa quem chama (o servidor marca como vista) e abre o cartão de sempre com a arte da insígnia, como se a pessoa a tivesse clicado no perfil.</summary>
    void Virar()
    {
        if (_verso == null || _fila.Count == 0) return;
        var item = _fila.Dequeue();
        _aoVirar([item.Id]);
        CartaoDaInsignia.Mostrar(this, _verso.RectangleToScreen(_verso.ClientRectangle), item.Id);
        AtualizarTexto();
        if (_fila.Count == 0) _fechar?.Focus(); else _verso.Focus();
    }

    /// <summary>O verso da insígnia em GDI: roxo fundo com a marca. Só existe na versão simples.</summary>
    sealed class VersoDaInsignia : Control
    {
        public VersoDaInsignia()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var area = new Rectangle(1, 1, Width - 3, Height - 3);
            using var caminho = Theme.RoundedPath(area, UiScale.Dp(this, 14));
            using (var fundo = new System.Drawing.Drawing2D.PathGradientBrush(caminho) { CenterColor = Color.FromArgb(0x3B, 0x2A, 0x6B), SurroundColors = [Color.FromArgb(0x1A, 0x14, 0x30)] })
                g.FillPath(fundo, caminho);
            using (var borda = new Pen(Focused ? Color.FromArgb(0xB7, 0x9C, 0xFF) : Color.FromArgb(0x4A, 0x3C, 0x78), Focused ? 3 : 2)) g.DrawPath(borda, caminho);
            TextRenderer.DrawText(g, UiBrand.Name, Font, new Rectangle(0, Height - UiScale.Dp(this, 52), Width, UiScale.Dp(this, 24)), Color.FromArgb(120, 233, 228, 245), TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override bool IsInputKey(Keys keyData) => keyData is Keys.Enter or Keys.Space || base.IsInputKey(keyData);
    }
}

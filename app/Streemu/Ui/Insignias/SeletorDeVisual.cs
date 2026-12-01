using System.Drawing.Drawing2D;
using Streemu.Net;
using Streemu.Util;

namespace Streemu.Ui.Insignias;

/// <summary>
/// Uma fileira do menu "Insígnia e cor" do Perfil (spec 042, 4.3): chips em fluxo que quebra de linha, um escolhido. Só desenha e avisa a escolha (<see cref="Escolheu"/>);
/// não conhece rede nem conta: quem monta diz as opções (<see cref="EscolhaDeVisual"/>) e o que está marcado.
/// No chip de cor o nome vem escrito na própria cor (degradê e blackwork de verdade, pelo <see cref="NomeDePessoa"/>); no de insígnia vai a arte e o nome.
/// Teclado: uma parada de Tab, as setas movem e já escolhem (como o <see cref="Segmented"/>), Home e End vão às pontas. Para o leitor de tela é uma lista de botões de opção.
/// </summary>
public sealed class SeletorDeVisual : Control
{
    const int AlturaAt96 = 40, PadHAt96 = 12, PadDireitaAt96 = 22, EspacoAt96 = 8, MinimoAt96 = 88, VistoAt96 = 12, VistoMargemAt96 = 5, EntreArteETextoAt96 = 8, LarguraInicialAt96 = 480;
    readonly bool _cor;
    List<OpcaoDeVisual> _opcoes = [];
    List<Rectangle> _celulas = [];
    int _marcada, _hover = -1, _hoverAnterior = -1;
    int _larguraAlvo;
    readonly UiMotion _movimento;

    /// <summary>A pessoa escolheu pelo mouse ou pelo teclado (não dispara ao <see cref="Definir"/> nem ao <see cref="Marcar"/>). Argumento: o id da opção, ou nulo em "Nenhuma"/"Sem cor".</summary>
    public event Action<string?>? Escolheu;

    /// <param name="nomeFalado">O nome da lista para o leitor de tela ("Insígnia", "Cor do nome").</param>
    /// <param name="cor">Fileira de cor: o chip escreve o nome na própria cor. Senão é a de insígnias (arte e nome).</param>
    public SeletorDeVisual(string nomeFalado, bool cor)
    {
        _cor = cor;
        _movimento = new(this, Invalidate);
        _movimento.Snap(1);
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleName = nomeFalado;
        AccessibleRole = AccessibleRole.List;
        Margin = new Padding(0, 2, 0, 6);
        Theme.Changed += Invalidate;
        Recalcular();
    }

    /// <summary>Troca as opções e o que está marcado (<paramref name="marcada"/> nulo = a primeira, "Nenhuma"/"Sem cor"). Não dispara <see cref="Escolheu"/>.</summary>
    public void Definir(IReadOnlyList<OpcaoDeVisual> opcoes, string? marcada)
    {
        _opcoes = [.. opcoes];
        _hover = _hoverAnterior = -1;
        _marcada = Math.Max(0, _opcoes.FindIndex(o => o.Id == marcada));
        Recalcular();
        Invalidate();
        AccessibilityNotifyClients(AccessibleEvents.Reorder, -1);
    }

    /// <summary>Só muda a marca (a escolha foi desfeita ou confirmada por outro caminho). Não dispara <see cref="Escolheu"/>.</summary>
    public void Marcar(string? id)
    {
        int i = _opcoes.FindIndex(o => o.Id == id);
        if (i < 0 || i == _marcada) return;
        _marcada = i;
        Invalidate();
        AccessibilityNotifyClients(AccessibleEvents.Selection, i);
    }

    /// <summary>A opção marcada agora (nulo em "Nenhuma"/"Sem cor" ou sem opções).</summary>
    public string? Marcada => _marcada < _opcoes.Count ? _opcoes[_marcada].Id : null;

    int Dp(int at96) => UiScale.Dp(this, at96);

    /// <summary>Encaixa na largura da página: os chips quebram de linha em vez de passar dela (chamado pelo <c>SettingsLayout.Constrain</c>).</summary>
    public void FitWidth(int width)
    {
        _larguraAlvo = Math.Max(1, width);
        Recalcular();
    }

    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Recalcular(); Invalidate(); }
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); Recalcular(); Invalidate(); }

    int ArteDoChip => Dp(NomeDePessoa.ArteDp);

    int LarguraDoChip(OpcaoDeVisual o)
    {
        int texto = TextRenderer.MeasureText(o.Texto, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
        int arte = !_cor && o.Id != null ? ArteDoChip + Dp(EntreArteETextoAt96) : 0;
        // +2 px de folga: o texto medido e o desenhado diferem de 1 px e o EndEllipsis cortava o fim ("Nenhu...")
        return Math.Max(Dp(MinimoAt96), Dp(PadHAt96) + arte + texto + Dp(PadDireitaAt96) + 2);
    }

    /// <summary>Põe cada chip na linha e quebra quando não cabe; o controle fica com a altura das linhas.</summary>
    void Recalcular()
    {
        int largura = _larguraAlvo > 0 ? _larguraAlvo : Dp(LarguraInicialAt96);
        int altura = Dp(AlturaAt96), espaco = Dp(EspacoAt96), x = 0, y = 0;
        _celulas = [];
        foreach (var o in _opcoes)
        {
            int w = Math.Min(LarguraDoChip(o), largura);
            if (x > 0 && x + w > largura) { x = 0; y += altura + espaco; }
            _celulas.Add(new Rectangle(x, y, w, altura));
            x += w + espaco;
        }
        Size = new Size(largura, _celulas.Count == 0 ? altura : _celulas[^1].Bottom);
    }

    int IndiceEm(Point p) => _celulas.FindIndex(c => c.Contains(p));

    // ------------------------------------------------------------------ mouse e teclado

    void MudarHover(int agora)
    {
        if (agora == _hover) return;
        _hoverAnterior = _hover; _hover = agora;
        _movimento.Snap(0); // sem animação ligada (Windows) a troca é seca: o To termina na hora
        _movimento.To(1, UiMotion.HoverMs);
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); MudarHover(IndiceEm(e.Location)); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); MudarHover(-1); }
    protected override void OnMouseClick(MouseEventArgs e) { base.OnMouseClick(e); if (e.Button == MouseButtons.Left) Escolher(IndiceEm(e.Location)); }

    void Escolher(int i)
    {
        if (i < 0 || i >= _opcoes.Count || i == _marcada) return;
        _marcada = i;
        Invalidate();
        AccessibilityNotifyClients(AccessibleEvents.Selection, i);
        Escolheu?.Invoke(_opcoes[i].Id);
    }

    /// <summary>O chip mais próximo (pelo centro) na linha de cima (<paramref name="sentido"/> = -1) ou de baixo (+1); a própria marcada se não há outra linha.</summary>
    int VizinhoNaOutraLinha(int sentido)
    {
        if (_marcada >= _celulas.Count) return _marcada;
        var linhas = _celulas.Select(c => c.Y).Distinct().OrderBy(y => y).ToList();
        int alvo = linhas.IndexOf(_celulas[_marcada].Y) + sentido;
        if (alvo < 0 || alvo >= linhas.Count) return _marcada;
        int centro = _celulas[_marcada].X + _celulas[_marcada].Width / 2;
        int melhor = -1;
        for (int i = 0; i < _celulas.Count; i++)
        {
            if (_celulas[i].Y != linhas[alvo]) continue;
            if (melhor < 0 || Math.Abs(_celulas[i].X + _celulas[i].Width / 2 - centro) < Math.Abs(_celulas[melhor].X + _celulas[melhor].Width / 2 - centro)) melhor = i;
        }
        return melhor < 0 ? _marcada : melhor;
    }

    protected override bool IsInputKey(Keys keys) => (keys & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End || base.IsInputKey(keys);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        int? alvo = e.KeyCode switch
        {
            Keys.Left => _marcada - 1,
            Keys.Right => _marcada + 1,
            Keys.Up => VizinhoNaOutraLinha(-1),
            Keys.Down => VizinhoNaOutraLinha(1),
            Keys.Home => 0,
            Keys.End => _opcoes.Count - 1,
            _ => null,
        };
        if (alvo is { } i) { Escolher(i); e.Handled = e.SuppressKeyPress = true; }
        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    // ------------------------------------------------------------------ desenho

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.SurfaceRaised);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        for (int i = 0; i < _opcoes.Count && i < _celulas.Count; i++) DesenharChip(g, i);
    }

    float PesoDoHover(int i) => i == _hover ? _movimento.Value : i == _hoverAnterior ? 1 - _movimento.Value : 0;

    void DesenharChip(Graphics g, int i)
    {
        var opcao = _opcoes[i];
        var c = _celulas[i];
        bool marcada = i == _marcada;
        var r = new Rectangle(c.X, c.Y, c.Width - 1, c.Height - 1);
        var fundo = marcada ? Theme.CardSelected : UiMotion.Blend(Theme.Surface, Theme.SurfaceInput, PesoDoHover(i));
        using (var caminho = Theme.RoundedPath(Rectangle.Inflate(r, -1, -1), Dp(UiMetrics.SmallRadius)))
        {
            using (var pincel = new SolidBrush(fundo)) g.FillPath(pincel, caminho);
            using var borda = new Pen(marcada ? Theme.CardSelectedBorder : Theme.CardBorder, marcada ? Math.Max(2f, Dp(2)) : Math.Max(1f, Dp(1)));
            g.DrawPath(borda, caminho);
        }
        if (marcada && Focused) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(r, -Dp(3), -Dp(3)), Theme.Text, fundo);

        int x = r.X + Dp(PadHAt96);
        if (!_cor && opcao.Id != null)
        {
            int arte = ArteDoChip;
            if (CatalogoDeInsignias.Imagem(new VisualPublico(opcao.Id, null, null, null), arte) is { } imagem)
            {
                var antes = g.InterpolationMode;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(imagem, new Rectangle(x, r.Y + (r.Height - arte) / 2, arte, arte));
                g.InterpolationMode = antes;
            }
            x += arte + Dp(EntreArteETextoAt96);
        }
        var area = new Rectangle(x, r.Y, Math.Max(1, c.Right - Dp(PadDireitaAt96) - x), r.Height);
        const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        if (_cor && opcao.Id != null) NomeDePessoa.Draw(g, area, opcao.Texto, new VisualPublico(null, opcao.Id, null, null), Font, false, corPadrao: Theme.Text, flags: flags, fundo: fundo);
        else TextRenderer.DrawText(g, opcao.Texto, Font, area, opcao.Id == null ? Theme.TextMuted : Theme.Text, flags);
        if (marcada) DesenharVisto(g, r);
    }

    /// <summary>O visto pequeno no canto de cima à direita do chip escolhido: a escolha não depende só da cor da borda.</summary>
    void DesenharVisto(Graphics g, Rectangle r)
    {
        int d = Dp(VistoAt96), m = Dp(VistoMargemAt96);
        var disco = new Rectangle(r.Right - m - d, r.Y + m, d, d);
        using (var pincel = new SolidBrush(Theme.CardSelectedBorder)) g.FillEllipse(pincel, disco);
        using var traco = new Pen(Theme.AccentText, Math.Max(1.5f, Dp(2) * 0.75f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(traco, new PointF[]
        {
            new(disco.X + d * 0.27f, disco.Y + d * 0.52f), new(disco.X + d * 0.44f, disco.Y + d * 0.69f), new(disco.X + d * 0.75f, disco.Y + d * 0.33f),
        });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { Theme.Changed -= Invalidate; _movimento.Dispose(); }
        base.Dispose(disposing);
    }

    // ------------------------------------------------------------------ leitor de tela: uma lista de botões de opção ("Cor do nome: Rosa, selecionada")

    protected override AccessibleObject CreateAccessibilityInstance() => new ListaAcessivel(this);

    sealed class ListaAcessivel : ControlAccessibleObject
    {
        readonly SeletorDeVisual _dono;
        public ListaAcessivel(SeletorDeVisual dono) : base(dono) => _dono = dono;
        public override int GetChildCount() => _dono._opcoes.Count;
        public override AccessibleObject? GetChild(int index) => index >= 0 && index < _dono._opcoes.Count ? new ItemAcessivel(this, _dono, index) : null;
        public override AccessibleObject? GetSelected() => GetChild(_dono._marcada);
        public override AccessibleObject? GetFocused() => _dono.Focused ? GetChild(_dono._marcada) : null;
    }

    sealed class ItemAcessivel : AccessibleObject
    {
        readonly ListaAcessivel _pai;
        readonly SeletorDeVisual _dono;
        readonly int _indice;
        public ItemAcessivel(ListaAcessivel pai, SeletorDeVisual dono, int indice) { _pai = pai; _dono = dono; _indice = indice; }
        bool Marcada => _indice == _dono._marcada;
        public override AccessibleObject? Parent => _pai;
        public override AccessibleRole Role => AccessibleRole.RadioButton;
        public override string? Name
        {
            get => _indice < _dono._opcoes.Count ? $"{_dono.AccessibleName}: {_dono._opcoes[_indice].Texto}{(Marcada ? ", selecionada" : "")}" : null;
            set { }
        }
        public override AccessibleStates State => AccessibleStates.Selectable | AccessibleStates.Focusable | (Marcada ? AccessibleStates.Selected | AccessibleStates.Checked : 0) | (Marcada && _dono.Focused ? AccessibleStates.Focused : 0);
        public override Rectangle Bounds => _indice < _dono._celulas.Count ? _dono.RectangleToScreen(_dono._celulas[_indice]) : Rectangle.Empty;
        public override string? DefaultAction => "Selecionar";
        public override void DoDefaultAction() => _dono.Escolher(_indice);
        public override AccessibleObject? Navigate(AccessibleNavigation direction) => direction switch
        {
            AccessibleNavigation.Next or AccessibleNavigation.Right or AccessibleNavigation.Down => _pai.GetChild(_indice + 1),
            AccessibleNavigation.Previous or AccessibleNavigation.Left or AccessibleNavigation.Up => _pai.GetChild(_indice - 1),
            _ => null,
        };
    }
}

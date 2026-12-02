using Streemu.Net;
using Streemu.Ui.Insignias;
using Streemu.Util;

namespace Streemu.Ui;

/// <summary>
/// A linha "Como seus amigos veem:" da página Perfil (spec 042): o nome que a pessoa está digitando, com a cor ou o degradê e a insígnia no fim da linha, como a barra lateral e as
/// listas o desenham. O campo de nome é um TextBox e não mostra nada disso. Some (sem deixar buraco, pela <see cref="Control.Visible"/>) sem texto ou sem cor e insígnia conhecidas.
/// </summary>
public sealed class PreviaDoNome : Control
{
    const int LarguraAt96 = 480, FolgaAt96 = 8, MargemAt96 = 4;
    const string ChaveDaDica = "perfil";
    readonly Func<string> _texto;
    readonly Func<VisualPublico?> _visual;
    readonly DicaDeInsignia _dica = new();
    readonly Font _fonteRotulo = UiTypography.Create(UiTypography.Caption), _fonteNome = UiTypography.Create(UiTypography.Body);

    /// <param name="texto">O que está no campo agora (a prévia mostra o que a pessoa digita, não só o que já foi salvo).</param>
    /// <param name="visual">O visual da própria pessoa (cor e insígnia); lido a cada pintura, então o dono só precisa chamar <see cref="Atualizar"/> quando ele muda.</param>
    public PreviaDoNome(Func<string> texto, Func<VisualPublico?> visual)
    {
        _texto = texto;
        _visual = visual;
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint, true);
        Width = LarguraAt96;
        Theme.Changed += Invalidate; // as cores do texto e do degradê vêm do tema na hora de pintar
        Atualizar();
    }

    /// <summary>
    /// Regra pura de quando a prévia existe: há um nome e o visual muda algo (cor ou degradê que este app conhece, ou uma insígnia que o catálogo conhece). Sem isso a linha
    /// só repetiria o campo logo acima.
    /// </summary>
    public static bool DeveAparecer(string? texto, VisualPublico? vis) =>
        !string.IsNullOrWhiteSpace(texto) && (NomeDePessoa.TemInsignia(vis) || CatalogoDeInsignias.CorDoNome(vis?.Cor, null) != null || CatalogoDeInsignias.Degrade(vis?.Cor, null) != null);

    /// <summary>Reavalia se aparece e repinta; chame quando o texto ou o visual mudam.</summary>
    public void Atualizar()
    {
        bool aparece = DeveAparecer(_texto(), _visual());
        // Sem comparar com o getter: com a página de Configurações fechada ele já dá false, e o "esconder" se perderia (a linha voltava vazia ao abrir o Perfil).
        Visible = aparece; // escondido, a Coluna não reserva a linha
        if (!aparece) _dica.Esconder(this); // some sem OnMouseLeave: a dica mostrada à mão ficaria presa
        else Height = AlturaDaLinha(); // a insígnia apareceu ou sumiu; fora do OnPaint para não brigar com o layout
        Invalidate();
    }

    // O construtor de Control lê DefaultSize antes dos campos desta classe serem atribuídos. UiScale.Dp(this, ...) acha o monitor por Screen.FromControl, que num controle sem pai
    // cria o handle na hora: o OnHandleCreated rodava ainda sem o _visual e dava NullReferenceException em AlturaDaLinha ("ERRO (UI)" no log ao abrir o app). Por isso aqui só o
    // tamanho a 96 dpi, sem tocar no handle; o construtor e o OnHandleCreated aplicam a escala de verdade.
    protected override Size DefaultSize => new(LarguraAt96, 32);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Width = UiScale.Dp(this, LarguraAt96);
        Height = AlturaDaLinha();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); Width = UiScale.Dp(this, LarguraAt96); Height = AlturaDaLinha(); }

    /// <summary>A linha é tão alta quanto a insígnia (a maior peça) ou o texto, com uma folga pequena.</summary>
    int AlturaDaLinha() => Math.Max(NomeDePessoa.LarguraDoSlot(this, _visual(), segueEscala: false), _fonteNome.Height) + UiScale.Dp(this, MargemAt96) * 2;

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        var vis = _visual();
        string nome = _texto().Trim();
        var fundo = Parent?.BackColor ?? Theme.Surface;
        g.Clear(fundo);
        if (!DeveAparecer(nome, vis)) return;
        const TextFormatFlags centro = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        int folga = UiScale.Dp(this, FolgaAt96);
        int rotuloW = TextRenderer.MeasureText(g, Rotulo, _fonteRotulo, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
        TextRenderer.DrawText(g, Rotulo, _fonteRotulo, new Rectangle(0, 0, rotuloW, Height), Theme.TextMuted, centro);
        int x = rotuloW + folga;
        int slotW = NomeDePessoa.LarguraDoSlot(this, vis, segueEscala: false); // as fontes desta linha só seguem o DPI: a insígnia também, senão a 150% ela passa do texto
        int folgaDoSlot = slotW > 0 ? NomeDePessoa.Dp(this, NomeDePessoa.FolgaDp, segueEscala: false) : 0;
        // Aqui não há coluna de nomes para alinhar: a insígnia vem colada ao nome (no fim da largura ela ficava solta, longe dele). Nome longo corta antes dela.
        int nomeW = Math.Min(TextRenderer.MeasureText(g, nome, _fonteNome, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width,
                             Math.Max(0, Width - x - slotW - folgaDoSlot));
        NomeDePessoa.Draw(g, new Rectangle(x, 0, nomeW, Height), nome, vis, _fonteNome, false, corPadrao: Theme.Text, flags: centro, fundo: fundo);
        if (slotW > 0)
        {
            var slot = new Rectangle(x + nomeW + folgaDoSlot, 0, slotW, Height);
            _dica.Registrar(ChaveDaDica, NomeDePessoa.DrawInsignia(g, slot, vis, false, this, segueEscala: false), vis);
        }
        else _dica.Registrar(ChaveDaDica, Rectangle.Empty, vis);
    }

    const string Rotulo = "Como seus amigos veem:";

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Cursor = _dica.Atualizar(this, ChaveDaDica, e.Location) ? Cursors.Hand : Cursors.Default; }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _dica.Esconder(this); Cursor = Cursors.Default; }

    /// <summary>Clique na insígnia abre o cartão com a arte inteira (spec 042, 8.1); no resto da linha não há ação, como antes.</summary>
    protected override void OnMouseClick(MouseEventArgs e) { base.OnMouseClick(e); if (e.Button == MouseButtons.Left) _dica.TentarAbrirCartao(this, ChaveDaDica, e.Location); }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { Theme.Changed -= Invalidate; _dica.Dispose(); _fonteRotulo.Dispose(); _fonteNome.Dispose(); }
        base.Dispose(disposing);
    }
}

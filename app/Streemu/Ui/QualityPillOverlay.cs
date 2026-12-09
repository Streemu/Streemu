using Streemu.Media;
using Streemu.Util;

namespace Streemu.Ui;

/// <summary>
/// O aviso de qualidade de UMA live, por cima do canto de cima à direita do vídeo dela: uma pílula pequena com a bolinha da gravidade (amarela = rede oscilando,
/// vermelha = rede instável ou reconectando, verde = tudo certo de novo) e o ícone da causa. Clicar mostra a frase por 4 s ao lado; passar o mouse mostra a mesma
/// frase como dica. Em vídeo estreito (menos de 240 px lógicos) é só a bolinha. Mesmo desenho do app Android (<c>IndicadorDeQualidade</c>).
/// É uma janela à parte, como a barra de controles e o <see cref="LiveHeaderOverlay"/>, porque o ffplay e o mpv desenham com a placa e ficam por cima de tudo
/// que é desenhado na janela do app. Sem foco, sem roubar clique do resto do vídeo (a janela só cobre a própria pílula) e SEM relógio de desenho: só pinta quando
/// o estado muda, e só anima (20 ms por passo) durante o fade de 200 ms (600 ms quando o aviso é recolhido ou depois do verde).
/// Uso: <c>pill.Present(resultado)</c> quando o avaliador muda; <c>pill.Place(video, alturaDoCabecalho, janelaDoPlayer, outrasJanelasNossas)</c> a cada ciclo da barra.
/// </summary>
internal sealed class QualityPillOverlay : Form
{
    const int WsExNoActivate = 0x08000000, WsExToolWindow = 0x80;
    /// <summary>A janela inteira tem esta opacidade (o fade mexe nela): o fundo preto fica a ~85% e a bolinha e o ícone junto, para a pílula se ler sobre qualquer imagem.</summary>
    const double PeakOpacity = 0.85;
    const int FadeStepMs = 20, PhraseMs = 4000;
    // Segoe MDL2 Assets: WiFi, Refresh (reconectar) e CheckMark
    const string GlyphWifi = "", GlyphReconnect = "", GlyphOk = "";

    readonly System.Windows.Forms.Timer _fade = new() { Interval = FadeStepMs }, _phraseTimer = new() { Interval = PhraseMs };
    readonly ToolTip _tip = new() { ShowAlways = true, InitialDelay = 300 };
    ResultadoDaQualidade _result;
    bool _wanted, _phrase, _dotOnly;
    double _fadeTo, _fadeMs = 200;
    IntPtr _owner;
    Rectangle? _video;
    int _top;

    public QualityPillOverlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.Black;
        Opacity = 0;
        Cursor = Cursors.Hand;
        Font = UiTypography.Create(UiTypography.Caption);
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        _fade.Tick += (_, _) => FadeStep();
        _phraseTimer.Tick += (_, _) => HidePhrase();
        _ = Handle;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WsExNoActivate | WsExToolWindow;
            return cp;
        }
    }

    int Dp(int at96) => UiScale.Dp(this, at96);

    static bool Shows(EstadoDoAviso e) => e is EstadoDoAviso.Alerta or EstadoDoAviso.Ruim or EstadoDoAviso.Normalizado;

    /// <summary>O avaliador mudou o que mostrar. Entra e sai com fade; trocar de um aviso visível para outro só muda a cor e o ícone.</summary>
    public void Present(ResultadoDaQualidade result)
    {
        var before = _result.Estado;
        bool had = _wanted;
        _result = result;
        _wanted = Shows(result.Estado);
        HidePhrase();
        _tip.SetToolTip(this, _wanted ? result.Frase : "");
        AccessibleName = _wanted ? result.Frase : null;
        if (_wanted && !had) { Opacity = 0; _fadeTo = PeakOpacity; _fadeMs = 200; _fade.Start(); }
        else if (!_wanted && had) { _fadeTo = 0; _fadeMs = before == EstadoDoAviso.Normalizado || result.Estado == EstadoDoAviso.Recolhido ? 600 : 200; _fade.Start(); }
        else if (_wanted) { _fadeTo = PeakOpacity; if (!_fade.Enabled) Opacity = PeakOpacity; } // trocou de aviso: sem piscar
        Relayout();
        Invalidate();
    }

    void FadeStep()
    {
        double step = PeakOpacity * FadeStepMs / _fadeMs;
        Opacity = Opacity < _fadeTo ? Math.Min(_fadeTo, Opacity + step) : Math.Max(_fadeTo, Opacity - step);
        if (Math.Abs(Opacity - _fadeTo) > 0.001) return;
        _fade.Stop();
        if (_fadeTo == 0 && Visible) Hide();
    }

    /// <summary>
    /// Põe a pílula no canto de cima à direita do vídeo (pixels de tela), <paramref name="top"/> pixels abaixo do alto dele (a altura do cabeçalho que a live única
    /// tem por cima, para não cobrir o selo "AO VIVO"; 0 com várias lives, em que o cabeçalho tem faixa própria acima do vídeo). Nulo esconde.
    /// <paramref name="ours"/>: as outras janelas nossas coladas no mesmo player (a ordem entre elas não pode trocar a cada ciclo).
    /// </summary>
    public void Place(Rectangle? video, int top, IntPtr player, params IntPtr[] ours)
    {
        _video = video;
        _top = top;
        bool animating = _fade.Enabled;
        if (video is not { } v || player == IntPtr.Zero || (!_wanted && !animating) || v.Width < Dp(60) || v.Height < Dp(40))
        {
            if (Visible) Hide();
            if (!_wanted) { _fade.Stop(); Opacity = 0; }
            return;
        }
        ApplyBounds(v);
        PlayerWindowOrder.Follow(this, player, ref _owner);
        if (!Visible)
        {
            if (!animating) Opacity = _wanted ? PeakOpacity : 0;
            Show();
        }
        PlayerWindowOrder.PlaceAbove(this, player, ours);
    }

    void Relayout()
    {
        if (_video is { } v && Visible) ApplyBounds(v);
    }

    void ApplyBounds(Rectangle video)
    {
        const int PhrasePadAt96 = 10;
        int margin = Dp(8);
        bool dotOnly = video.Width < Dp(240);
        int h = dotOnly ? Dp(16) : Dp(24), zone = dotOnly ? Dp(16) : Dp(48), w = zone;
        if (_phrase && _wanted)
        {
            int room = Math.Max(zone, video.Width - 2 * margin) - zone - 2 * Dp(PhrasePadAt96);
            int text = TextRenderer.MeasureText(_result.Frase, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
            w = zone + 2 * Dp(PhrasePadAt96) + Math.Max(0, Math.Min(text, room));
        }
        var bounds = new Rectangle(video.Right - margin - w, video.Y + _top + Dp(6), w, h);
        _dotOnly = dotOnly;
        if (Bounds != bounds) Bounds = bounds; // o recorte arredondado acompanha (OnResize)
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Width <= 0 || Height <= 0) return;
        var old = Region;
        using (var path = Theme.RoundedPath(new Rectangle(Point.Empty, Size), Height / 2)) Region = new Region(path);
        old?.Dispose();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left || !_wanted) return;
        if (_phrase) { HidePhrase(); return; }
        _phrase = true;
        _phraseTimer.Stop();
        _phraseTimer.Start();
        Relayout();
        Invalidate();
    }

    void HidePhrase()
    {
        _phraseTimer.Stop();
        if (!_phrase) return;
        _phrase = false;
        Relayout();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (!_wanted) return;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        int zone = _dotOnly ? Dp(16) : Dp(48), zoneX = Width - zone;
        if (_phrase)
        {
            var text = new Rectangle(Dp(10), 0, Math.Max(0, zoneX - Dp(10)), Height);
            TextRenderer.DrawText(g, _result.Frase, Font, text, Theme.OnMedia, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
        var color = _result.Estado == EstadoDoAviso.Normalizado ? Theme.Ok : _result.Estado == EstadoDoAviso.Ruim ? Theme.Error : Theme.Warn;
        int dot = Dp(10), dotX = _dotOnly ? zoneX + (zone - dot) / 2 : zoneX + Dp(10);
        using (var brush = new SolidBrush(color)) g.FillEllipse(brush, new Rectangle(dotX, (Height - dot) / 2, dot, dot));
        if (_dotOnly) return;
        string glyph = _result.Estado == EstadoDoAviso.Normalizado ? GlyphOk : _result.Causa == CausaDaQualidade.Reconectando ? GlyphReconnect : _result.Causa == CausaDaQualidade.Aparelho ? UiGlyphs.Device : GlyphWifi;
        using var symbols = UiTypography.CreateSymbols((float)(10 * UiScale.User));
        var icon = new Rectangle(zoneX + Dp(26), 0, Dp(16), Height);
        TextRenderer.DrawText(g, glyph, symbols, icon, Theme.OnMedia, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _fade.Stop(); _phraseTimer.Stop();
            _fade.Dispose(); _phraseTimer.Dispose(); _tip.Dispose();
        }
        base.Dispose(disposing);
    }
}

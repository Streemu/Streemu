using System.Drawing.Drawing2D;
using System.Globalization;
using Streemu.Ui.Avatars;
using Streemu.Util;

namespace Streemu.Ui;

/// <summary>
/// Onde cada peça do selo fica dentro da janela quando a pilha de fotos aparece (spec 040): a parte vermelha de sempre num canto e, colada, a parte escura.
/// <see cref="DarkBackground"/> entra um pouco por baixo do vermelho para as duas formas parecerem uma peça só.
/// </summary>
public readonly record struct BadgeGeometry(Size Total, Rectangle Red, Rectangle DarkBackground, Rectangle DarkContent);

/// <summary>O aviso já medido: o nome e o resto da frase em partes (cores diferentes), a largura inteira e quanto dela já abriu (0 a 1).</summary>
public sealed record AnnouncementText(string Name, string Tail, int FullWidth, double Open)
{
    public int VisibleWidth => (int)Math.Round(FullWidth * Open);
}

/// <summary>O que a parte escura mostra num instante: as fotos, como elas se agrupam, o tamanho da foto, o lado e o aviso (ou nulo).</summary>
public sealed record ViewersFrame(IReadOnlyList<ShownViewer> Shown, ViewersStack Stack, int PhotoPx, bool Mirrored, AnnouncementText? Text);

/// <summary>
/// Conta e desenho da parte escura do selo (fotos de quem assiste, "+K" e o aviso de entrada). Separado do <see cref="LiveBadge"/> para ele não passar de 500
/// linhas; a conta de quantas fotos cabem mora em <see cref="LiveViewersLayout"/> e a do tempo em <see cref="ViewersTimeline"/>, que não dependem de tela.
/// Uso: <c>var geo = LiveBadgeViewersView.Arrange(redSize, frame); LiveBadgeViewersView.Draw(g, geo, frame);</c>
/// </summary>
public static class LiveBadgeViewersView
{
    const int NameMaxGraphemes = 14, NameMaxDp = 150, GapAt24 = 6;

    /// <summary>
    /// Posiciona o vermelho e a parte escura. Nos cantos da direita o desenho é espelhado: o vermelho continua no canto e o mais recente continua colado
    /// nele; o aviso fica na ponta de dentro, depois das fotos.
    /// </summary>
    public static BadgeGeometry Arrange(Size red, ViewersFrame frame)
    {
        int margin = LiveViewersLayout.MarginPx(frame.PhotoPx);
        int textW = frame.Text is { } t ? t.VisibleWidth + (t.VisibleWidth > 0 ? Gap(frame.PhotoPx) : 0) : 0;
        int contentW = RosterLayout.WidthOf(frame.Stack.Slots, frame.PhotoPx, LiveViewersLayout.StepPx(frame.PhotoPx)) + 2 * margin + textW;
        int height = Math.Max(red.Height, frame.PhotoPx + 2 * margin);
        int overlap = red.Height / 2; // o fundo escuro passa por baixo do arredondado do vermelho
        var redRect = new Rectangle(frame.Mirrored ? contentW : 0, (height - red.Height) / 2, red.Width, red.Height);
        var content = new Rectangle(frame.Mirrored ? 0 : red.Width, 0, contentW, height);
        var background = frame.Mirrored ? new Rectangle(0, 0, contentW + overlap, height) : new Rectangle(red.Width - overlap, 0, contentW + overlap, height);
        return new BadgeGeometry(new Size(red.Width + contentW, height), redRect, background, content);
    }

    static int Gap(int photoPx) => Math.Max(2, photoPx * GapAt24 / LiveViewersLayout.PhotoDp);

    /// <summary>O contorno de tudo (vermelho mais parte escura), para a <c>Region</c> da janela.</summary>
    public static Region OutlineOf(BadgeGeometry geo, Func<Rectangle, GraphicsPath> redShape)
    {
        using var dark = Theme.RoundedPath(geo.DarkBackground, geo.DarkBackground.Height / 2);
        var region = new Region(dark);
        using var red = redShape(geo.Red);
        region.Union(red);
        return region;
    }

    /// <summary>Mede o aviso: "Bia entrou" ou "Bia e mais 2 entraram", com o nome cortado por grafema se for longo.</summary>
    public static AnnouncementText MeasureAnnouncement(JoinAnnouncement join, int photoPx)
    {
        string name = ShortName(join.Name), tail = join.Others == 0 ? " entrou" : $" e mais {join.Others} entraram";
        using var font = NameFont(photoPx);
        int maxName = photoPx * NameMaxDp / LiveViewersLayout.PhotoDp;
        int nameW = Math.Min(maxName, TextRenderer.MeasureText(name, font, Size.Empty, TextFormatFlags.NoPadding).Width);
        int tailW = TextRenderer.MeasureText(tail, font, Size.Empty, TextFormatFlags.NoPadding).Width;
        return new AnnouncementText(name, tail, nameW + tailW, join.Open);
    }

    /// <summary>Nome com no máximo 14 caracteres visíveis (emoji conta um) e "…" no fim se cortou.</summary>
    public static string ShortName(string name)
    {
        var elements = StringInfo.GetTextElementEnumerator(name.Trim());
        var kept = new System.Text.StringBuilder();
        for (int i = 0; elements.MoveNext(); i++)
        {
            if (i == NameMaxGraphemes) return kept + "…";
            kept.Append(elements.GetTextElement());
        }
        return kept.ToString();
    }

    static Font NameFont(int photoPx) => UiTypography.Create(Math.Max(7f, photoPx * 10f / LiveViewersLayout.PhotoDp * 72f / 96f * 1.0f), FontStyle.Regular, GraphicsUnit.Point);

    /// <summary>Pinta o fundo escuro, as fotos (a inicial colorida quando não há foto), o "+K" e o aviso.</summary>
    public static void Draw(Graphics g, BadgeGeometry geo, ViewersFrame frame)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bg = new SolidBrush(Theme.Backdrop)) g.FillRectangle(bg, geo.DarkBackground);
        int step = LiveViewersLayout.StepPx(frame.PhotoPx), margin = LiveViewersLayout.MarginPx(frame.PhotoPx);
        // da ponta mais distante para perto do vermelho, para o mais recente ficar por cima
        for (int slot = frame.Stack.Slots - 1; slot >= 0; slot--)
        {
            var rect = SlotRect(geo, slot, step, margin, frame);
            if (slot < frame.Stack.Photos) DrawShown(g, rect, frame.Shown[slot], frame.PhotoPx);
            else DrawExtraChip(g, rect, frame.Stack.Extra, frame.PhotoPx);
        }
        if (frame.Text is { VisibleWidth: > 0 } text) DrawAnnouncement(g, geo, frame, text);
    }

    static Rectangle SlotRect(BadgeGeometry geo, int slot, int step, int margin, ViewersFrame frame)
    {
        int photo = frame.PhotoPx;
        int y = (geo.Total.Height - photo) / 2;
        int x = frame.Mirrored ? geo.DarkContent.Right - margin - photo - slot * step : geo.DarkContent.Left + margin + slot * step;
        return new Rectangle(x, y, photo, photo);
    }

    static void DrawShown(Graphics g, Rectangle slot, ShownViewer shown, int photoPx)
    {
        DrawCut(g, slot, LiveViewersLayout.CutPx(photoPx));
        var rect = Shrink(slot, shown.Scale);
        // elapsedMs = 0: o selo mostra sempre o primeiro quadro, para um GIF de perfil não animar por cima do jogo (spec 040, 4.5)
        AvatarBadge.Draw(g, rect, shown.Viewer.Photo, shown.Viewer.Name, 0);
        if (shown.Ring) DrawRing(g, rect, photoPx);
    }

    static Rectangle Shrink(Rectangle r, double scale)
    {
        int w = Math.Max(1, (int)Math.Round(r.Width * scale)), h = Math.Max(1, (int)Math.Round(r.Height * scale));
        return new Rectangle(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
    }

    /// <summary>O corte na cor do fundo que separa a foto da vizinha.</summary>
    static void DrawCut(Graphics g, Rectangle photo, int cut)
    {
        using var brush = new SolidBrush(Theme.Backdrop);
        g.FillEllipse(brush, Rectangle.Inflate(photo, cut, cut));
    }

    static void DrawRing(Graphics g, Rectangle photo, int photoPx)
    {
        float w = Math.Max(1.5f, photoPx * 2f / LiveViewersLayout.PhotoDp);
        using var pen = new Pen(Theme.AccentSoft, w);
        g.DrawEllipse(pen, Rectangle.Inflate(photo, (int)(w / 2), (int)(w / 2)));
    }

    static void DrawExtraChip(Graphics g, Rectangle rect, int extra, int photoPx)
    {
        DrawCut(g, rect, LiveViewersLayout.CutPx(photoPx));
        using (var fill = new SolidBrush(Theme.Surface)) g.FillEllipse(fill, rect);
        using var font = UiTypography.Create(Math.Max(7f, rect.Height * 0.36f * 72f / 96f), FontStyle.Bold, GraphicsUnit.Point);
        TextRenderer.DrawText(g, $"+{extra}", font, rect, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    static void DrawAnnouncement(Graphics g, BadgeGeometry geo, ViewersFrame frame, AnnouncementText text)
    {
        int margin = LiveViewersLayout.MarginPx(frame.PhotoPx), gap = Gap(frame.PhotoPx);
        int slotsW = RosterLayout.WidthOf(frame.Stack.Slots, frame.PhotoPx, LiveViewersLayout.StepPx(frame.PhotoPx));
        int x = frame.Mirrored ? geo.DarkContent.Left + margin : geo.DarkContent.Left + margin + slotsW + gap;
        var area = new Rectangle(x, 0, text.VisibleWidth, geo.Total.Height);
        var state = g.Save();
        g.SetClip(area); // o texto abre e fecha como uma cortina, sem mexer na fonte
        using var font = NameFont(frame.PhotoPx);
        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.Left;
        var full = new Rectangle(frame.Mirrored ? area.Right - text.FullWidth : area.X, 0, text.FullWidth, geo.Total.Height);
        int nameW = TextRenderer.MeasureText(text.Name, font, Size.Empty, TextFormatFlags.NoPadding).Width;
        TextRenderer.DrawText(g, text.Name, font, full, Theme.Text, flags);
        TextRenderer.DrawText(g, text.Tail, font, new Rectangle(full.X + nameW, 0, full.Width, full.Height), Theme.TextMuted, flags);
        g.Restore(state);
    }
}

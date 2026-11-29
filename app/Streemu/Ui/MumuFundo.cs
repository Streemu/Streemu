using System.Drawing.Drawing2D;
using Streemu.Util;

namespace Streemu.Ui;

/// <summary>
/// O quarto da Mumu (<see cref="UiBrand.RoomMumu"/>) como fundo da aba dela: a ilustração cobre a área, com a Mumu na parte esquerda, e some em direção ao tema
/// onde ficam os cartões (modelo aprovado em 2026-11-29). Compõe uma vez por tamanho e tema; libera o bitmap quando a aba some, como a <see cref="MumuArte"/>.
/// </summary>
public sealed class MumuFundo : IDisposable
{
    const float MumuNaArte = .437f; // onde a Mumu está na ilustração (fração da largura)
    Bitmap? _composto;
    Size _tamanho;
    bool _clara, _esmaecido;

    /// <summary>Pinta o fundo de <paramref name="area"/> em <paramref name="g"/>. <paramref name="esmaecido"/> deixa a arte discreta (janela estreita, sem coluna para ela).</summary>
    public void Pintar(Graphics g, Rectangle area, bool esmaecido)
    {
        if (area.Width <= 0 || area.Height <= 0) return;
        try
        {
            if (_composto == null || _tamanho != area.Size || _clara != Theme.IsLight || _esmaecido != esmaecido) Compor(area.Size, esmaecido);
        }
        catch (Exception ex) { Log.Info($"Fundo da Mumu não carregou: {ex.Message}"); return; }
        g.DrawImageUnscaled(_composto!, area.Location);
    }

    void Compor(Size tamanho, bool esmaecido)
    {
        Liberar();
        using var arte = UiBrand.LoadArt(UiBrand.RoomMumu);
        var composto = new Bitmap(tamanho.Width, tamanho.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var gr = Graphics.FromImage(composto))
        {
            gr.Clear(Theme.Surface);
            gr.InterpolationMode = InterpolationMode.HighQualityBicubic;
            gr.PixelOffsetMode = PixelOffsetMode.HighQuality;
            if (esmaecido) { DesenharCobrindo(gr, arte, tamanho); Cobrir(gr, new Rectangle(Point.Empty, tamanho), Theme.Surface, 215); }
            else DesenharArte(gr, arte, tamanho);
        }
        _composto = composto; _tamanho = tamanho; _clara = Theme.IsLight; _esmaecido = esmaecido;
    }

    /// <summary>
    /// A ilustração ocupa a coluna esquerda, do alto (12% da altura) até o rodapé, com a Mumu ao centro; a borda de cima e a da direita somem na cor da tela
    /// (mockup de 2026-11-29). É a mesma arte, escura, nos dois temas: o escuro e o claro só mudam a cor em que ela some.
    /// </summary>
    static void DesenharArte(Graphics g, Bitmap arte, Size area)
    {
        var onde = new Rectangle(0, (int)(area.Height * .12f), (int)(area.Width * .47f), area.Height - (int)(area.Height * .12f));
        float esc = Math.Max((float)onde.Width / arte.Width, (float)onde.Height / arte.Height);
        float w = arte.Width * esc, h = arte.Height * esc;
        float x = Math.Clamp(onde.Width * .53f - arte.Width * MumuNaArte * esc, onde.Width - w, 0);
        g.SetClip(onde);
        g.DrawImage(arte, x, onde.Bottom - h, w, h);
        g.ResetClip();
        Sumir(g, onde);
    }

    /// <summary>Some a borda de cima e a da direita da arte na cor da tela, para ela não parecer um retângulo colado.</summary>
    static void Sumir(Graphics g, Rectangle onde)
    {
        var cor = Theme.Surface;
        var direita = new Rectangle(onde.Right - (int)(onde.Width * .30f), onde.Top, (int)(onde.Width * .30f) + 1, onde.Height);
        using (var d = new LinearGradientBrush(direita, Color.FromArgb(0, cor), cor, LinearGradientMode.Horizontal)) g.FillRectangle(d, direita);
        var alto = new Rectangle(onde.Left, onde.Top, onde.Width, (int)(onde.Height * .14f));
        using var c = new LinearGradientBrush(alto, cor, Color.FromArgb(0, cor), LinearGradientMode.Vertical);
        g.FillRectangle(c, alto);
    }

    /// <summary>Janela estreita: a arte cobre tudo e fica só como textura atrás dos cartões.</summary>
    static void DesenharCobrindo(Graphics g, Bitmap arte, Size area)
    {
        float esc = Math.Max((float)area.Width / arte.Width, (float)area.Height / arte.Height);
        float w = arte.Width * esc, h = arte.Height * esc;
        g.DrawImage(arte, Math.Clamp(area.Width * .5f - arte.Width * MumuNaArte * esc, area.Width - w, 0), (area.Height - h) / 2, w, h);
    }

    static void Cobrir(Graphics g, Rectangle onde, Color cor, int opacidade)
    {
        using var veu = new SolidBrush(Color.FromArgb(opacidade, cor));
        g.FillRectangle(veu, onde);
    }

    public void Liberar()
    {
        _composto?.Dispose();
        _composto = null;
    }

    public void Dispose() => Liberar();
}

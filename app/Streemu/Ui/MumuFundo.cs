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
    const int Passos = 16; // a mistura é quantizada: um passo a cada ~1/16 da faixa de transição basta para parecer contínua sem recompor a cada pixel
    Bitmap? _arte; // decodificada uma vez por vez que a aba aparece: decodificar o PNG de 1,3 MB a cada passo do arrasto era o grosso do custo
    bool _clara, _rapido;
    int _passo = -1;

    /// <summary>
    /// Pinta o fundo de <paramref name="area"/> em <paramref name="g"/>. <paramref name="mistura"/> vai de 0 (janela estreita: a arte cobre tudo, discreta) a 1 (larga: a Mumu na
    /// coluna esquerda) e passa pelo meio com os dois desenhos misturados, para a arte não saltar quando a largura cruza o limite. <paramref name="rapido"/> usa uma redução barata:
    /// no arrasto da borda a composição em qualidade a cada passo travava a janela e deixava restos de desenho.
    /// </summary>
    public void Pintar(Graphics g, Rectangle area, double mistura, bool rapido = false)
    {
        if (area.Width <= 0 || area.Height <= 0) return;
        int passo = (int)Math.Round(Math.Clamp(mistura, 0, 1) * Passos);
        try
        {
            if (_composto == null || _tamanho != area.Size || _clara != Theme.IsLight || _passo != passo || (_rapido && !rapido)) Compor(area.Size, passo, rapido);
        }
        catch (Exception ex) { Log.Info($"Fundo da Mumu não carregou: {ex.Message}"); return; }
        g.DrawImageUnscaled(_composto!, area.Location);
    }

    void Compor(Size tamanho, int passo, bool rapido)
    {
        DescartarComposto();
        var arte = _arte ??= UiBrand.LoadArt(UiBrand.RoomMumu);
        var composto = Nova(tamanho);
        using (var gr = Preparar(composto, rapido))
        {
            if (passo < Passos) { DesenharCobrindo(gr, arte, tamanho); Cobrir(gr, new Rectangle(Point.Empty, tamanho), Theme.Surface, 215); }
            if (passo == Passos) DesenharArte(gr, arte, tamanho);
            else if (passo > 0) MisturarLargo(gr, arte, tamanho, passo, rapido);
        }
        _composto = composto; _tamanho = tamanho; _clara = Theme.IsLight; _passo = passo; _rapido = rapido;
    }

    static Bitmap Nova(Size tamanho) => new(tamanho.Width, tamanho.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);

    static Graphics Preparar(Bitmap alvo, bool rapido)
    {
        var gr = Graphics.FromImage(alvo);
        gr.Clear(Theme.Surface);
        gr.InterpolationMode = rapido ? InterpolationMode.Bilinear : InterpolationMode.HighQualityBicubic;
        gr.PixelOffsetMode = rapido ? PixelOffsetMode.Default : PixelOffsetMode.HighQuality;
        return gr;
    }

    /// <summary>Desenha a versão larga numa folha à parte e a põe por cima da estreita com a opacidade do passo.</summary>
    static void MisturarLargo(Graphics destino, Bitmap arte, Size tamanho, int passo, bool rapido)
    {
        using var folha = Nova(tamanho);
        using (var gr = Preparar(folha, rapido)) DesenharArte(gr, arte, tamanho);
        var matriz = new System.Drawing.Imaging.ColorMatrix { Matrix33 = passo / (float)Passos };
        using var atributos = new System.Drawing.Imaging.ImageAttributes();
        atributos.SetColorMatrix(matriz);
        destino.DrawImage(folha, new Rectangle(Point.Empty, tamanho), 0, 0, tamanho.Width, tamanho.Height, GraphicsUnit.Pixel, atributos);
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
        // TileFlipXY: com o modo padrão o GDI+ pinta uma coluna/linha de 1 px com a cor do outro extremo na ponta do degradê, e aqui o outro extremo é a cor escura
        // da tela: virava uma linha preta fina sobre o rosto da Mumu (vídeo de 2026-11-30).
        using (var d = new LinearGradientBrush(direita, Color.FromArgb(0, cor), cor, LinearGradientMode.Horizontal) { WrapMode = WrapMode.TileFlipXY }) g.FillRectangle(d, direita);
        var alto = new Rectangle(onde.Left, onde.Top, onde.Width, (int)(onde.Height * .14f));
        using var c = new LinearGradientBrush(alto, cor, Color.FromArgb(0, cor), LinearGradientMode.Vertical) { WrapMode = WrapMode.TileFlipXY };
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

    void DescartarComposto()
    {
        _composto?.Dispose();
        _composto = null;
    }

    /// <summary>Solta o composto e a arte decodificada (a aba sumiu); voltam sozinhos na próxima pintura.</summary>
    public void Liberar()
    {
        DescartarComposto();
        _arte?.Dispose();
        _arte = null;
    }

    public void Dispose() => Liberar();
}

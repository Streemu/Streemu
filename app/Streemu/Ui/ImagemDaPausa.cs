using Streemu.Media;

namespace Streemu.Ui;

/// <summary>
/// Desenha a tela "Transmissão pausada" que o <see cref="StreamSender"/> manda no lugar do jogo. Fica no app, e não no envio, porque o desenho com texto usa o
/// System.Drawing.Common (só Windows desktop) e o envio vai para uma biblioteca sem WinForms; ligado em <see cref="StreamSender.PintorDaPausa"/> por <c>Ui/LigacaoDoNucleo.cs</c>.
/// </summary>
static class ImagemDaPausa
{
    /// <summary>PNG da tela de pausa no tamanho da saída (cores do tema do app, ver <see cref="StreamSender.PauseColorsSource"/>), guardado na pasta temporária.</summary>
    internal static string Desenhar(int w, int h, string caption, PauseColors colors)
    {
        string file = Path.Combine(Path.GetTempPath(), $"streemu-pausa-{Environment.ProcessId}-{w}x{h}.png");
        using var bmp = new Bitmap(w, h);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(colors.Fundo);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            float k = h / 1080f;
            using var big = new Font("Segoe UI", 54 * k, FontStyle.Bold, GraphicsUnit.Pixel);
            using var small = new Font("Segoe UI", 30 * k, GraphicsUnit.Pixel);
            using var accent = new SolidBrush(colors.Destaque);
            int bar = (int)(10 * k);
            g.FillRectangle(accent, w / 2 - 60 * k, h / 2 - 110 * k, 120 * k, bar);
            var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using var text = new SolidBrush(colors.Titulo);
            using var muted = new SolidBrush(colors.Legenda);
            g.DrawString("Transmissão pausada", big, text, new RectangleF(0, h / 2 - 70 * k, w, 90 * k), fmt);
            g.DrawString(caption, small, muted, new RectangleF(0, h / 2 + 25 * k, w, 60 * k), fmt);
        }
        bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
        return file;
    }
}

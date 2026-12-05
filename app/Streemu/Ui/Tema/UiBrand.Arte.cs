namespace Streemu.Util;

// A parte da marca que depende do tema (escolhe a arte clara ou escura e pinta o contorno com a cor da paleta). Fica em Ui/Tema/ para Util/
// não usar o tema (modularização, refactor 1, PR #532); o nome, os textos, a carga da arte e os ícones estão em Util/UiBrand.cs.
// Na fase 6 da modularização, com projetos separados, esta parte vira uma classe própria.

/// <summary>O gato e o logo do Streemu desenhados conforme o tema (claro ou escuro), com as cópias reduzidas guardadas por tamanho.</summary>
public static partial class UiBrand
{
    static readonly Dictionary<(Size Size, bool Light), Bitmap> WordmarkSizes = new();
    const string LightSuffix = "-claro";
    static readonly Dictionary<bool, Bitmap> MarkSources = new();
    // Cópias do gato já reduzidas, para a lateral não reamostrar 256 px a cada pintura; poucas medidas são usadas (aberta, trilho, DPI), com teto.
    static readonly Dictionary<(int Size, bool Light), Bitmap> MarkSizes = new();
    const int MaxMarkSizes = 8;

    /// <summary>
    /// A arte para o tema de agora: <c>mumu-pipoca.png</c> vira <c>mumu-pipoca-claro.png</c> no tema claro, se essa versão existir embutida
    /// (a Mumu do controle não tem versão clara). Uso: <c>UiBrand.ThemedName("gato.png")</c>.
    /// </summary>
    public static string ThemedName(string name, bool? light = null)
    {
        if (!(light ?? Theme.IsLight)) return name;
        string themed = Path.GetFileNameWithoutExtension(name) + LightSuffix + Path.GetExtension(name);
        return typeof(UiBrand).Assembly.GetManifestResourceNames().Contains("Streemu.Arte." + themed) ? themed : name;
    }

    /// <summary>Esvazia as cópias do gato guardadas (o tema mudou e a arte é outra).</summary>
    public static void ForgetMarks()
    {
        foreach (var scaled in MarkSizes.Values.Concat(WordmarkSizes.Values)) scaled.Dispose();
        MarkSizes.Clear();
        WordmarkSizes.Clear();
    }

    /// <summary>O gato da marca dentro de <paramref name="bounds"/> (quadrado centrado), no tema de agora ou em <paramref name="light"/> (a tela de entrada é sempre escura). Só na thread da tela.</summary>
    public static void DrawMark(Graphics g, Rectangle bounds, bool? light = null)
    {
        int size = Math.Min(bounds.Width, bounds.Height);
        if (size <= 0) return;
        bool useLight = light ?? Theme.IsLight;
        if (!MarkSizes.TryGetValue((size, useLight), out var scaled))
        {
            if (!MarkSources.TryGetValue(useLight, out var source)) MarkSources[useLight] = source = LoadArt(ThemedName(Mark, useLight));
            if (MarkSizes.Count >= MaxMarkSizes) ForgetMarks();
            var outline = useLight ? ThemePalette.Light.MarkOutline : ThemePalette.Dark.MarkOutline;
            scaled = WithOutline(Scale(source, size), outline, Math.Max(1, (int)Math.Round(size / 32f)));
            MarkSizes[(size, useLight)] = scaled;
        }
        g.DrawImage(scaled, bounds.X + (bounds.Width - size) / 2, bounds.Y + (bounds.Height - size) / 2, size, size);
    }

    /// <summary>
    /// O logo inteiro, o maior que cabe em <paramref name="bounds"/> sem distorcer, encostado à esquerda e centrado na altura; no tema de agora ou em
    /// <paramref name="light"/>. Só na thread da tela. Ex.: <c>UiBrand.DrawWordmark(g, new Rectangle(14, 12, 180, 42), light: false)</c>.
    /// </summary>
    public static void DrawWordmark(Graphics g, Rectangle bounds, bool? light = null)
    {
        var size = WordmarkSize(bounds.Size);
        if (size.Width <= 0 || size.Height <= 0) return;
        bool useLight = light ?? Theme.IsLight;
        if (!WordmarkSizes.TryGetValue((size, useLight), out var scaled))
        {
            if (WordmarkSizes.Count >= MaxMarkSizes) ForgetMarks();
            using var source = LoadArt(ThemedName(Wordmark, useLight));
            WordmarkSizes[(size, useLight)] = scaled = Scale(source, size);
        }
        g.DrawImage(scaled, bounds.X, bounds.Y + (bounds.Height - size.Height) / 2, size.Width, size.Height);
    }

    /// <summary>
    /// Acrescenta um contorno de <paramref name="radius"/> px em volta da silhueta (a transparência da arte dilatada), por baixo da arte. Feito uma vez
    /// por tamanho, no cache; descarta <paramref name="art"/> e devolve um bitmap novo.
    /// </summary>
    static Bitmap WithOutline(Bitmap art, Color outline, int radius)
    {
        int w = art.Width, h = art.Height;
        var alpha = new byte[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) alpha[y * w + x] = art.GetPixel(x, y).A;
        var result = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            int max = 0;
            for (int dy = -radius; dy <= radius; dy++) for (int dx = -radius; dx <= radius; dx++)
            {
                int nx = x + dx, ny = y + dy;
                if (dx * dx + dy * dy > radius * radius || nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                max = Math.Max(max, alpha[ny * w + nx]);
            }
            if (max > 0) result.SetPixel(x, y, Color.FromArgb(max * outline.A / 255, outline.R, outline.G, outline.B));
        }
        using (var g = Graphics.FromImage(result)) g.DrawImage(art, 0, 0, w, h);
        art.Dispose();
        return result;
    }
}

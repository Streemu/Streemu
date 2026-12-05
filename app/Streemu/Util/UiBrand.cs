using System.Drawing.Drawing2D;

namespace Streemu.Util;

/// <summary>
/// A marca do Streemu (spec 014: o gato é a marca para ícone, bandeja e atalhos) e a arte das telas, num lugar só. O gato e a Mumu são a arte
/// recebida em 13/11/2026 (embutida em <c>Arte/</c>; o gato e o logo foram trocados em 19/11/2026); o ícone ocioso é o mesmo <c>streemu.ico</c> do exe e do instalador, e há mais três (assistindo, transmitindo, cinema) que a janela e a bandeja trocam conforme a atividade (<see cref="AtividadeIcone"/>). Trocar a arte é trocar esses
/// arquivos: a lateral, a janela, a bandeja e o Início mudam juntos.
/// </summary>
public static class UiBrand
{
    public const string Name = "Streemu";
    /// <summary>O nome do item da barra lateral onde a Mumu fala com a pessoa (spec 031, D1): curto, para caber ao lado dos outros.</summary>
    public const string NomeDaAbaMumu = "Mumu";
    /// <summary>O nome da insígnia para a dica (tooltip), com acento (spec 042). Cada insígnia nova do catálogo ganha o seu aqui.</summary>
    public const string NomeDaInsigniaMumuConvencida = "Mumu convencida";
    /// <summary>A frase do cartão da insígnia (spec 042, 8.1): curta, com o jeito da insígnia. Cada insígnia nova ganha a sua aqui.</summary>
    public const string FraseDaInsigniaMumuConvencida = "Só quem chegou primeiro tem. E ela sabe disso.";
    /// <summary>A primeira insígnia de raridade única (spec 042, seção Insígnias): o nome e a frase da insígnia.</summary>
    public const string NomeDaInsigniaMumuBrilhante = "Mumu brilhante";
    public const string FraseDaInsigniaMumuBrilhante = "Rara até entre as estrelas.";
    /// <summary>O cartão da insígnia quando a arte inteira não chega (sem rede, 404, arquivo ruim, 10 s): fica o recorte e esta linha (spec 042, 8.1).</summary>
    public const string ArteDaInsigniaFalhou = "Não deu para carregar a arte completa agora. Tente de novo mais tarde.";
    /// <summary>Nome acessível e dica do X do cartão da insígnia.</summary>
    public const string FecharCartaoDaInsignia = "Fechar";
    /// <summary>O título da tela da Mumu (spec 031, D1): o item da barra é "Mumu", a tela se chama "Cantinho da Mumu".</summary>
    public const string TituloDaTelaMumu = "Cantinho da Mumu";
    /// <summary>A página de apoio voluntário no site (plano 035): o app só leva até ela, sem valor nem forma de pagamento.</summary>
    public const string UrlApoio = "https://www.streemu.com.br/apoie";
    public const string Mark = "gato.png", SleepingMumu = "mumu-dormindo.png", PopcornMumu = "mumu-pipoca.png", NewsMumu = "mumu-novidades.png";
    /// <summary>O quarto da Mumu (ilustração larga), fundo da aba dela; não tem versão clara.</summary>
    public const string RoomMumu = "mumu-quarto.png";
    /// <summary>O logo inteiro (o gato dormindo com o "Streemu"), de 2026-11-19; <c>gato.png</c> é o mesmo gato recortado, para onde só cabe um quadrado.</summary>
    public const string Wordmark = "logo.png";
    const float WordmarkAspect = 800f / 161; // medida de Arte/logo.png
    static readonly Dictionary<(Size Size, bool Light), Bitmap> WordmarkSizes = new();
    /// <summary>O gato dormindo na gaveta da área de soltar arquivos (a versão clara é <c>gato-arquivo-claro.png</c>).</summary>
    public const string FileCabinetCat = "gato-arquivo.png";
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

    static Stream Resource(string name) =>
        typeof(UiBrand).Assembly.GetManifestResourceStream("Streemu.Arte." + name) ?? throw new FileNotFoundException("arte embutida ausente", name);

    /// <summary>Uma arte embutida, decodificada agora; quem chama é dono do bitmap e o descarta.</summary>
    public static Bitmap LoadArt(string name)
    {
        using var stream = Resource(name);
        using var image = Image.FromStream(stream);
        return new Bitmap(image);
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

    /// <summary>O maior tamanho do logo dentro de <paramref name="room"/>, na proporção da arte. Ex.: <c>WordmarkSize(new(400, 40))</c> → 199 × 40.</summary>
    public static Size WordmarkSize(Size room)
    {
        int width = Math.Min(room.Width, (int)(room.Height * WordmarkAspect));
        return new Size(width, (int)(width / WordmarkAspect));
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

    /// <summary>Reduz uma arte com boa qualidade uma vez (o desenho de cada pintura só copia).</summary>
    public static Bitmap Scale(Image source, int size) => Scale(source, new Size(size, size));

    static Bitmap Scale(Image source, Size size)
    {
        var result = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(result);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.DrawImage(source, new Rectangle(Point.Empty, size));
        return result;
    }

    /// <summary>
    /// O ícone da atividade com todos os tamanhos (o Windows escolhe o certo na barra de título, na barra de tarefas e na bandeja). Cada
    /// atividade tem o seu <c>.ico</c> pronto (o de transmitindo já traz o indicador ao vivo); quem chama guarda o resultado e não recria a cada tick.
    /// </summary>
    public static Icon CreateIcon(AtividadeIcone atividade)
    {
        using var stream = Resource(IconeAtividade.Arquivo(atividade));
        return new Icon(stream);
    }
}

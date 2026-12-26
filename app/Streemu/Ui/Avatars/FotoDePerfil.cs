using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using static Streemu.Ui.Avatars.AvatarFormatDetector;

namespace Streemu.Ui.Avatars;

/// <summary>Os dois arquivos que vão ao servidor (spec 058): <see cref="Grande"/> (512 px, ou o GIF) e <see cref="Mini"/> (128 px, parada). Ou o motivo de não dar.</summary>
public sealed record FotoPreparada(byte[] Grande, byte[] Mini, bool Animada, string? Erro = null)
{
    public static FotoPreparada Recusa(string motivo) => new([], [], false, motivo);
}

/// <summary>
/// Reduz a foto que a pessoa escolheu para os tetos do servidor (spec 058, seções 2 e 4): recorte central, orientação do EXIF aplicada, sem metadados.
/// A pessoa só vê os limites de ENTRADA (25 MB e 50 milhões de pixels); os do servidor são resolvidos aqui. É trabalho pesado: chame fora da thread da interface.
/// Uso: <c>var f = await Task.Run(() => FotoDePerfil.Preparar(caminho));</c>
/// </summary>
public static class FotoDePerfil
{
    public const long EntradaMaxBytes = 25L * 1024 * 1024;
    public const long EntradaMaxPixels = 50_000_000;
    public const int LadoGrande = 512, LadoMini = 128, LadoGif = 1024, QuadrosGif = 600;
    public const int ParadaMaxBytes = 1024 * 1024, GifMaxBytes = 5 * 1024 * 1024, MiniMaxBytes = 48 * 1024;

    const int TagOrientacao = 0x0112, TagTempos = 0x5100;
    static Color Fundo => AvatarDecoder.AnimatedBackdrop; // o mesmo fundo do avatar animado
    static readonly (int Lado, int Quadros)[] Degraus = [(512, 150), (384, 100), (320, 80), (256, 60), (192, 48), (160, 32), (128, 24), (128, 8), (96, 2)];

    const string Formatos = "Use JPEG, PNG, BMP, GIF ou WebP.";
    const string Danificada = "Essa imagem está danificada ou incompleta. Salve de novo ou escolha outra.";

    public static FotoPreparada Preparar(string caminho)
    {
        try
        {
            var info = new FileInfo(caminho);
            if (info.Length > EntradaMaxBytes) return FotoPreparada.Recusa($"A foto tem {FormatSize(info.Length)}; o máximo é 25 MB. Escolha uma menor.");
            return Preparar(File.ReadAllBytes(caminho));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return FotoPreparada.Recusa("Não consegui abrir o arquivo. Confira se ele ainda existe e tente de novo.");
        }
    }

    public static FotoPreparada Preparar(byte[] dados)
    {
        if (dados.Length == 0) return FotoPreparada.Recusa("O arquivo está vazio. Escolha outra imagem.");
        if (dados.Length > EntradaMaxBytes) return FotoPreparada.Recusa($"A foto tem {FormatSize(dados.Length)}; o máximo é 25 MB. Escolha uma menor.");
        var formato = Detect(dados);
        if (formato == AvatarFormat.Unknown) return FotoPreparada.Recusa("Não reconheci esse arquivo como imagem. " + Formatos);
        try
        {
            if (formato == AvatarFormat.WebP) return DoWebP(dados);
            if (!AvatarDecoder.IsComplete(dados, formato)) return FotoPreparada.Recusa(Danificada);
            using (var cabecalho = Image.FromStream(new MemoryStream(dados), false, false))
                if ((long)cabecalho.Width * cabecalho.Height > EntradaMaxPixels) return GrandeDemais(cabecalho.Width, cabecalho.Height);
            using var imagem = Image.FromStream(new MemoryStream(dados), false, true);
            if (formato == AvatarFormat.Gif && imagem.GetFrameCount(FrameDimension.Time) > 1) return Animada(dados, imagem);
            return Parada(imagem, Orientacao(imagem));
        }
        catch (Exception e) when (e is ArgumentException or OutOfMemoryException or ExternalException or InvalidOperationException or OverflowException)
        {
            return FotoPreparada.Recusa(Danificada);
        }
    }

    static FotoPreparada GrandeDemais(int w, int h) => FotoPreparada.Recusa($"A imagem tem {w}x{h} pixels; o máximo é 50 milhões. Reduza e tente de novo.");

    /// <summary>O GDI+ não garante WebP; o decodificador do próprio Windows (WIC) abre quando o codec está no PC. WebP animado vira o primeiro quadro.</summary>
    static FotoPreparada DoWebP(byte[] dados)
    {
        try
        {
            var decoder = BitmapDecoder.CreateAsync(new MemoryStream(dados).AsRandomAccessStream()).AsTask().GetAwaiter().GetResult();
            int w = (int)decoder.OrientedPixelWidth, h = (int)decoder.OrientedPixelHeight;
            if ((long)w * h > EntradaMaxPixels) return GrandeDemais(w, h);
            var pixels = decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new BitmapTransform(),
                ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask().GetAwaiter().GetResult().DetachPixelData();
            using var bitmap = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            var trava = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try { Marshal.Copy(pixels, 0, trava.Scan0, w * h * 4); }
            finally { bitmap.UnlockBits(trava); }
            return Parada(bitmap, RotateFlipType.RotateNoneFlipNone);
        }
        catch (Exception e) when (e is COMException or ArgumentException or InvalidOperationException or NotSupportedException or OutOfMemoryException or ExternalException)
        {
            return FotoPreparada.Recusa("Não consegui abrir esse WebP neste PC. Salve como PNG ou JPEG e escolha de novo.");
        }
    }

    static RotateFlipType Orientacao(Image imagem)
    {
        if (!imagem.PropertyIdList.Contains(TagOrientacao)) return RotateFlipType.RotateNoneFlipNone;
        return (int)BitConverter.ToUInt16(imagem.GetPropertyItem(TagOrientacao)!.Value!, 0) switch
        {
            2 => RotateFlipType.RotateNoneFlipX, 3 => RotateFlipType.Rotate180FlipNone, 4 => RotateFlipType.RotateNoneFlipY,
            5 => RotateFlipType.Rotate90FlipX, 6 => RotateFlipType.Rotate90FlipNone,
            7 => RotateFlipType.Rotate270FlipX, 8 => RotateFlipType.Rotate270FlipNone, _ => RotateFlipType.RotateNoneFlipNone,
        };
    }

    /// <summary>O quadrado do centro, reduzido (nunca ampliado). Girar depois do recorte central dá o mesmo que girar antes, sem copiar a foto inteira.</summary>
    static Bitmap Quadrado(Image origem, int ladoMax)
    {
        int menor = Math.Min(origem.Width, origem.Height), lado = Math.Max(1, Math.Min(ladoMax, menor));
        var saida = new Bitmap(lado, lado, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(saida);
        using var borda = new ImageAttributes();
        borda.SetWrapMode(WrapMode.TileFlipXY);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(origem, new Rectangle(0, 0, lado, lado), (origem.Width - menor) / 2, (origem.Height - menor) / 2, menor, menor, GraphicsUnit.Pixel, borda);
        return saida;
    }

    static FotoPreparada Parada(Image origem, RotateFlipType giro)
    {
        foreach (int lado in (int[])[LadoGrande, 384, 256])
        {
            using var grande = Quadrado(origem, lado);
            grande.RotateFlip(giro);
            var bytes = TemTransparencia(grande) ? Png(grande) : Jpeg(grande, 90);
            if (bytes.Length <= ParadaMaxBytes) return new(bytes, Mini(grande), false);
        }
        return FotoPreparada.Recusa("Não consegui reduzir essa imagem. Salve como JPEG e escolha de novo.");
    }

    static byte[] Mini(Image quadrado)
    {
        using var mini = Quadrado(quadrado, LadoMini);
        if (TemTransparencia(mini) && Png(mini) is var png && png.Length <= MiniMaxBytes) return png;
        using var chapada = new Bitmap(mini.Width, mini.Height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(chapada))
        {
            g.Clear(Fundo);
            g.DrawImage(mini, new Rectangle(0, 0, mini.Width, mini.Height));
        }
        foreach (int q in (int[])[88, 75, 60])
            if (Jpeg(chapada, q) is var jpeg && jpeg.Length <= MiniMaxBytes) return jpeg;
        return Jpeg(chapada, 35);
    }

    static int[] Pixels(Bitmap b)
    {
        var saida = new int[b.Width * b.Height];
        var trava = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try { Marshal.Copy(trava.Scan0, saida, 0, saida.Length); }
        finally { b.UnlockBits(trava); }
        return saida;
    }

    static bool TemTransparencia(Bitmap b) => Pixels(b).Any(p => (uint)p >> 24 < 250);

    public static byte[] Png(Image imagem)
    {
        using var s = new MemoryStream();
        imagem.Save(s, ImageFormat.Png);
        return s.ToArray();
    }

    static byte[] Jpeg(Image imagem, int qualidade)
    {
        using var s = new MemoryStream();
        var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var p = new EncoderParameters(1);
        p.Param[0] = new EncoderParameter(Encoder.Quality, (long)qualidade);
        imagem.Save(s, codec, p);
        return s.ToArray();
    }

    /// <summary>GIF dentro dos tetos vai como está; fora deles perde lado e quadros (os tempos somam, a animação dura o mesmo) até caber.</summary>
    static FotoPreparada Animada(byte[] dados, Image gif)
    {
        int total = gif.GetFrameCount(FrameDimension.Time);
        byte[] mini;
        gif.SelectActiveFrame(FrameDimension.Time, 0);
        using (var primeiro = Quadrado(gif, LadoGrande)) mini = Mini(primeiro);
        var limpo = GifAnimado.Conferir(dados, out int w, out int h, out int quadros);
        if (limpo != null && limpo.Length <= GifMaxBytes && w <= LadoGif && h <= LadoGif && quadros >= 2 && quadros <= QuadrosGif) return new(limpo, mini, true);
        var tempos = Tempos(gif, total);
        foreach (var (lado, maximo) in Degraus)
        {
            int passo = Math.Max(1, (total + maximo - 1) / maximo);
            var imagens = new List<int[]>();
            var duracoes = new List<int>();
            int usado = 0;
            for (int i = 0; i < total; i += passo)
            {
                gif.SelectActiveFrame(FrameDimension.Time, i);
                using var q = Quadrado(gif, lado);
                usado = q.Width;
                imagens.Add(Pixels(q));
                duracoes.Add(Math.Min(10_000, tempos.Skip(i).Take(passo).Sum()));
            }
            if (imagens.Count < 2) break;
            if (GifAnimado.Gravar(imagens, duracoes, usado, GifMaxBytes) is { } menor) return new(menor, mini, true);
        }
        return FotoPreparada.Recusa("Não consegui reduzir esse GIF. Escolha um mais curto ou uma imagem parada.");
    }

    static int[] Tempos(Image gif, int total)
    {
        var tempos = Enumerable.Repeat(100, total).ToArray();
        if (!gif.PropertyIdList.Contains(TagTempos)) return tempos;
        byte[] cru = gif.GetPropertyItem(TagTempos)!.Value!;
        for (int i = 0; i < total && (i + 1) * 4 <= cru.Length; i++)
        {
            int ms = BitConverter.ToInt32(cru, i * 4) * 10;
            tempos[i] = ms < 20 ? 100 : Math.Min(ms, 10_000);
        }
        return tempos;
    }
}

using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Streemu.Net;
using Streemu.Ui.Avatars;
using Streemu.Ui.Insignias;

namespace Streemu.Ui.Web;

/// <summary>
/// A arte do Perfil como a página a recebe (spec 048, F7; docs/CONTRATO-INTERFACE.md, seção 5): PNG pequeno em <c>data:</c>, nunca endereço. A página nunca baixa nada: nem bilhete de insígnia nem endereço do servidor
/// chegam a ela, só os bytes que o app já tem (arte embutida ou do pacote já baixado, avatar já decodificado). Cada imagem é feita uma vez e guardada: a leitura do Perfil custa uma busca no dicionário.
/// Os lados são pequenos de propósito (a mensagem tem teto de 1 MiB): a insígnia e o avatar em 72 px e a moldura em 72 px (o quadrado inteiro; a arte ocupa 28/36 dele, como em <see cref="CatalogoDeInsignias.Lado"/>).
/// </summary>
internal static class ArteParaAPagina
{
    /// <summary>O lado, em px, da arte da insígnia, do avatar e da moldura que vão à página.</summary>
    public const int Lado = 72;

    /// <summary>Quantos níveis de moldura existem (spec 042, 7.5): 4 faixas de 4 níveis e o Lendário no 17.</summary>
    public const int NivelMaximoDaMoldura = 17;

    static readonly object Gate = new();
    static readonly Dictionary<string, string?> Insignias = new(StringComparer.Ordinal);
    static readonly Dictionary<int, string?> Molduras = new();
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<AvatarImage, string> Avatares = new();

    public static string DataPng(byte[] png) => "data:image/png;base64," + Convert.ToBase64String(png);

    /// <summary>
    /// A arte de uma insígnia: o <c>insignia-&lt;id&gt;-72.png</c> embutido (a arte do rosto, a mesma do WinForms) ou, para a insígnia que só vem em pacote, a miniatura dela na fonte de agora
    /// (<see cref="FonteDeInsignias"/>), reduzida a 72 px. Nulo se a insígnia não tem arte (a página mostra o ícone). Só ids do catálogo (letras minúsculas, números, hífen).
    /// </summary>
    public static string? DaInsignia(string id)
    {
        if (id.Length is 0 or > 48 || !id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-')) return null;
        lock (Gate)
        {
            if (Insignias.TryGetValue(id, out var guardada)) return guardada;
            string? pronta = null;
            try
            {
                using var embutida = typeof(ArteParaAPagina).Assembly.GetManifestResourceStream($"Streemu.Arte.insignia-{id}-{Lado}.png");
                if (embutida != null)
                {
                    using var memoria = new MemoryStream();
                    embutida.CopyTo(memoria);
                    pronta = DataPng(memoria.ToArray());
                }
                else if (FonteDeInsignias.Atual.Arquivo(id, FonteEmbutidaDeInsignias.NomeDaMiniatura) is { Length: > 0 } bytes)
                    pronta = DataPng(Reduzir(bytes, Lado));
            }
            catch (Exception e) when (e is ArgumentException or IOException or ExternalException or OutOfMemoryException) { pronta = null; } // arte ruim: a insígnia aparece sem arte, a tela não cai
            if (pronta != null) Insignias[id] = pronta; // sem arte não guarda: o pacote pode terminar de baixar depois
            return pronta;
        }
    }

    /// <summary>A moldura do nível dado (1 a 17) no quadrado de 72 px, ou nulo (nível fora da faixa, arte ausente). Guardada depois da primeira vez.</summary>
    public static string? DaMoldura(int nivel)
    {
        if (nivel is < 1 or > NivelMaximoDaMoldura || VisualPublico.FaixaDoNivel(nivel) is not { } f) return null;
        lock (Gate)
        {
            if (Molduras.TryGetValue(nivel, out var guardada)) return guardada;
            string? pronta = null;
            try
            {
                using var fluxo = typeof(ArteParaAPagina).Assembly.GetManifestResourceStream($"Streemu.Arte.moldura-{f.Faixa}-{f.N}-{Lado}.png");
                if (fluxo != null)
                {
                    using var memoria = new MemoryStream();
                    fluxo.CopyTo(memoria);
                    pronta = DataPng(memoria.ToArray());
                }
            }
            catch (IOException) { pronta = null; }
            Molduras[nivel] = pronta;
            return pronta;
        }
    }

    /// <summary>O primeiro quadro do avatar, em 72 px, ou nulo (sem avatar: a página mostra a inicial). Guardado por imagem enquanto ela existe.</summary>
    public static string? DoAvatar(AvatarImage? imagem)
    {
        if (imagem == null) return null;
        try
        {
            if (Avatares.TryGetValue(imagem, out var pronto)) return pronto;
            string novo;
            using (var quadro = new Bitmap(imagem.FrameAt(0)))
                novo = DataPng(Codificar(quadro, Lado));
            Avatares.AddOrUpdate(imagem, novo);
            return novo;
        }
        catch (Exception e) when (e is ArgumentException or ExternalException or ObjectDisposedException or InvalidOperationException or OutOfMemoryException) { return null; } // o avatar pode ser descartado no meio: a página fica com a inicial
    }

    static byte[] Reduzir(byte[] bytes, int lado)
    {
        using var origem = new MemoryStream(bytes);
        using var imagem = Image.FromStream(origem);
        return Codificar(imagem, lado);
    }

    static byte[] Codificar(Image origem, int lado)
    {
        using var reduzida = new Bitmap(lado, lado, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(reduzida))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.DrawImage(origem, new Rectangle(0, 0, lado, lado));
        }
        using var saida = new MemoryStream();
        reduzida.Save(saida, ImageFormat.Png);
        return saida.ToArray();
    }
}

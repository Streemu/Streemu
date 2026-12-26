using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Streemu.Net;
using Streemu.Ui.Avatars;
using Streemu.Ui.Insignias;
using Streemu.Ui.Insignias.Pacotes;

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
    static readonly Dictionary<string, (IReadOnlyList<string> Camadas, bool Solo)?> Cartas = new(StringComparer.Ordinal);
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<AvatarImage, string> Avatares = new();

    public static string DataPng(byte[] png) => "data:image/png;base64," + Convert.ToBase64String(png);

    /// <summary>
    /// A arte de uma insígnia, nesta ordem: o rosto do pacote baixado (o arquivo do campo <c>insignia</c> do manifesto) reduzido a 72 px; senão (sem pacote ou rosto que não decodifica) o <c>insignia-&lt;id&gt;-72.png</c> embutido (a mesma do WinForms);
    /// senão a miniatura da reserva (<see cref="FonteDeInsignias"/>). Nulo se não há arte (a página mostra o ícone). O resultado, inclusive "sem arte", fica guardado até o <see cref="Invalidar"/>. Só ids do catálogo (letras minúsculas, números, hífen).
    /// </summary>
    public static string? DaInsignia(string id)
    {
        if (id.Length is 0 or > 48 || !id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-')) return null;
        lock (Gate)
        {
            if (Insignias.TryGetValue(id, out var guardada)) return guardada;
            string? pronta = null;
            var fonte = FonteDeInsignias.Atual;
            // o pacote baixado vale mais que a arte embutida: é por ele que a arte ajustada chega sem atualizar o app (a embutida é a reserva)
            if (fonte is FonteDePacotesDeInsignias pacotes && pacotes.TemPacoteDe(id))
            {
                try { if (pacotes.ArteDoRosto(id) is { Length: > 0 } doPacote) pronta = DataPng(Reduzir(doPacote, Lado)); }
                catch (Exception e) when (ArteRuim(e)) { pronta = null; } // o rosto do pacote não decodifica: cai na embutida, sem reler o pacote a cada leitura
            }
            if (pronta == null)
            {
                try
                {
                    using var embutida = typeof(ArteParaAPagina).Assembly.GetManifestResourceStream($"Streemu.Arte.insignia-{id}-{Lado}.png");
                    if (embutida != null)
                    {
                        using var memoria = new MemoryStream();
                        embutida.CopyTo(memoria);
                        pronta = DataPng(memoria.ToArray());
                    }
                    else if (fonte.Arquivo(id, FonteEmbutidaDeInsignias.NomeDaMiniatura) is { Length: > 0 } bytes)
                        pronta = DataPng(Reduzir(bytes, Lado));
                }
                catch (Exception e) when (ArteRuim(e)) { pronta = null; } // arte ruim: a insígnia aparece sem arte, a tela não cai
            }
            Insignias[id] = pronta; // também o "sem arte": não decodifica de novo a cada leitura; o Invalidar (pacote novo) refaz
            return pronta;
        }
    }

    /// <summary>
    /// A carta de uma insígnia para o fichário (T1): os nomes dos arquivos das camadas empilhadas (as mesmas da miniatura do fichário em WinForms, sem as camadas "aceso") e se é só o rosto (<c>solo</c>).
    /// A página as pede em <c>/insignia/&lt;id&gt;/&lt;arquivo&gt;</c> (<see cref="ArtesDaCasca"/>) e as assa numa imagem parada. Nulo = sem carta (a página usa só a arte pequena).
    /// Guardada por id (ler o manifesto custa um JSON) até o <see cref="Invalidar"/>.
    /// </summary>
    public static (IReadOnlyList<string> Camadas, bool Solo)? DaCarta(string id)
    {
        if (id.Length is 0 or > 48 || !id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-')) return null;
        lock (Gate)
        {
            if (Cartas.TryGetValue(id, out var guardada)) return guardada;
            (IReadOnlyList<string>, bool)? pronta = null;
            try
            {
                if (FicharioDeInsignias.Miniatura(id) is { } mini && mini["urls"] is System.Text.Json.Nodes.JsonArray urls)
                {
                    string prefixo = $"/{id}/";
                    var arquivos = urls.Select(u => u?.GetValue<string>()).Where(u => u != null && u.StartsWith(prefixo, StringComparison.Ordinal)).Select(u => u![prefixo.Length..]).ToList();
                    if (arquivos.Count > 0) pronta = (arquivos, mini["solo"]?.GetValue<bool>() == true);
                }
            }
            catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or FormatException or ArgumentException or IOException) { pronta = null; } // manifesto ruim do pacote: a carta fica sem camadas e o nulo é guardado (não relê o arquivo a cada pedido)
            Cartas[id] = pronta;
            return pronta;
        }
    }

    static bool ArteRuim(Exception e) => e is ArgumentException or IOException or ExternalException or OutOfMemoryException;

    /// <summary>Esquece a arte das insígnias guardada: chamado quando o catálogo ou um pacote mudou (a arte ajustada chega sem o id mudar). A moldura e o avatar não dependem disso.</summary>
    public static void Invalidar() { lock (Gate) { Insignias.Clear(); Cartas.Clear(); } }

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

    /// <summary>O lado do avatar na página: maior que os 72 px de antes (telas com escala); 30 pessoas ainda cabem no teto da mensagem.</summary>
    public const int LadoDoAvatar = 96;

    /// <summary>O primeiro quadro do avatar, em 96 px, ou nulo (sem avatar: a página mostra a inicial). Guardado por imagem enquanto ela existe.</summary>
    public static string? DoAvatar(AvatarImage? imagem)
    {
        if (imagem == null) return null;
        try
        {
            if (Avatares.TryGetValue(imagem, out var pronto)) return pronto;
            string novo;
            using (var quadro = new Bitmap(imagem.FrameAt(0)))
                novo = DataPng(Codificar(quadro, LadoDoAvatar));
            Avatares.AddOrUpdate(imagem, novo);
            return novo;
        }
        catch (Exception e) when (e is ArgumentException or ExternalException or ObjectDisposedException or InvalidOperationException or OutOfMemoryException) { return null; } // o avatar pode ser descartado no meio: a página fica com a inicial
    }

    /// <summary>O lado máximo da minha foto no Perfil.</summary>
    public const int LadoDoPerfil = 192;

    /// <summary>A minha foto como o Perfil a desenha (88 px, em tela com escala): o primeiro quadro em até 192 px, nunca ampliado. A animada (e a recém-aberta) só tem quadros de 64 px na memória:
    /// aí vale a <paramref name="mini"/> parada da foto (128 px, spec 058), já em bytes, sem decodificar o GIF. Nulo = não deu.</summary>
    public static string? DoPerfil(AvatarImage imagem, byte[]? mini)
    {
        try
        {
            using var quadro = new Bitmap(imagem.FrameAt(0));
            if (mini != null)
            {
                using var fluxo = new MemoryStream(mini);
                using var parada = Image.FromStream(fluxo);
                if (parada.Width > quadro.Width) return DataPng(Codificar(parada, Math.Min(parada.Width, LadoDoPerfil)));
            }
            return DataPng(Codificar(quadro, Math.Min(quadro.Width, LadoDoPerfil)));
        }
        catch (Exception e) when (e is ArgumentException or ExternalException or ObjectDisposedException or InvalidOperationException or OutOfMemoryException) { return null; }
    }

    /// <summary>A capa de um filme (spec 017) como a página a recebe: JPEG com no máximo 360 x 540, ou nulo.</summary>
    public static string? DaCapa(Image capa)
    {
        try
        {
            double escala = Math.Min(1, Math.Min(360.0 / capa.Width, 540.0 / capa.Height));
            using var reduzida = new Bitmap(Math.Max(1, (int)(capa.Width * escala)), Math.Max(1, (int)(capa.Height * escala)), PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(reduzida))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(capa, new Rectangle(Point.Empty, reduzida.Size));
            }
            using var saida = new MemoryStream();
            reduzida.Save(saida, ImageFormat.Jpeg);
            return "data:image/jpeg;base64," + Convert.ToBase64String(saida.ToArray());
        }
        catch (Exception e) when (e is ArgumentException or ExternalException or ObjectDisposedException or InvalidOperationException or OutOfMemoryException) { return null; }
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

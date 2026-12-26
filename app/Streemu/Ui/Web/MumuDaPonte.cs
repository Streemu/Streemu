using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text.Json.Nodes;
using Streemu.Net;
using Streemu.Util;

namespace Streemu.Ui.Web;

/// <summary>O que a aba da Mumu está mostrando: os recados (do mais novo ao mais antigo), se o primeiro é novo e a pose dela (arquivo, como em <see cref="MumuPoses"/>; nulo = dormindo no quarto).</summary>
internal sealed record RecadosNaPagina(IReadOnlyList<RecadoDaMumu> Recados, bool PrimeiroNovo, string? Pose);

/// <summary>O que a janela (MainForm.MumuWeb.cs) dá à tela Mumu da casca. Regra de recado, pose e envio continua no C#: a página só desenha e pede.</summary>
internal sealed class FonteDaMumu
{
    public required Func<RecadosNaPagina> Recados { get; init; }
    /// <summary>Manda o feedback pela conta (texto, com o nome). A frase já é a que a pessoa lê, dando certo ou não.</summary>
    public required Func<string, bool, Task<(bool Ok, string Frase)>> Enviar { get; init; }
    /// <summary>Abre o Instagram no navegador; falso = não deu.</summary>
    public required Func<bool> AbrirInstagram { get; init; }
    /// <summary>A arte pedida (um dos nomes de <see cref="MumuDaPonte.Artes"/>) como <c>data:</c>, ou nulo se não carregou.</summary>
    public required Func<string, Task<string?>> Arte { get; init; }
    /// <summary>O estado do módulo mudou por dentro (o envio acabou): a janela avisa a página.</summary>
    public required Action Mudou { get; init; }
}

/// <summary>O módulo <c>mumu</c> (docs/CONTRATO-INTERFACE.md, "Fatia F").</summary>
internal static class MumuDaPonte
{
    public const string Nome = "mumu";
    public const string Quarto = "quarto";
    public const string FraseInstagramFalhou = "Não deu para abrir o navegador. Procure @streemuapp no Instagram.";
    public const string FraseEnviando = "A mensagem anterior ainda está indo. Espere terminar.";
    public const string FraseVazia = "Escreva alguma coisa antes de enviar.";

    /// <summary>As artes que a página pode pedir: o quarto e as poses.</summary>
    public static readonly string[] Artes = [Quarto, "pulando", "acenando", "carta", "animada", "apontando", "balao", "prancheta"];

    /// <summary>"mumu-acenando.png" vira "acenando"; sem pose (dormindo) é o quarto.</summary>
    public static string NomeDaArte(string? pose)
    {
        if (pose == null) return Quarto;
        string nome = pose.StartsWith("mumu-", StringComparison.Ordinal) && pose.EndsWith(".png", StringComparison.Ordinal) ? pose[5..^4] : pose;
        return Artes.Contains(nome, StringComparer.Ordinal) ? nome : Quarto;
    }

    public static JsonObject Estado(RecadosNaPagina n, bool enviando) => new()
    {
        ["titulo"] = UiBrand.TituloDaTelaMumu,
        ["padrao"] = MumuTela.RecadoPadrao,
        ["recados"] = new JsonArray(n.Recados.Select((r, i) => (JsonNode?)new JsonObject
        {
            ["id"] = r.Id,
            ["titulo"] = r.Titulo ?? "Recado da Mumu",
            ["texto"] = r.Texto,
            ["data"] = r.Data is { } d ? d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : null,
            ["dataExtenso"] = r.Data is { } e ? e.ToString("d 'de' MMMM 'de' yyyy", CultureInfo.GetCultureInfo("pt-BR")) : null,
            ["novo"] = i == 0 && n.PrimeiroNovo,
        }).ToArray()),
        ["arte"] = NomeDaArte(n.PrimeiroNovo && n.Recados.Count > 0 ? n.Pose ?? MumuPoses.Sorteaveis[0] : null),
        ["textoFeedback"] = MumuTela.TextoFeedback,
        ["textoMax"] = FeedbackDaMumu.TextoMax,
        ["textoRedes"] = MumuTela.TextoRedes,
        ["enviando"] = enviando,
    };

    public static ModuloDaPonte Modulo(FonteDaMumu fonte)
    {
        bool enviando = false;
        return new ModuloDaPonte(Nome, () => Estado(fonte.Recados(), enviando))
            .AcaoAsync("feedback.enviar", async (dados, _) =>
            {
                string texto = dados.Texto("texto", FeedbackDaMumu.TextoMax);
                bool comNome = dados.Booleano("comNome");
                if (string.IsNullOrWhiteSpace(texto)) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, FraseVazia);
                if (enviando) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, FraseEnviando);
                enviando = true;
                try
                {
                    var (ok, frase) = await fonte.Enviar(texto, comNome);
                    return new JsonObject { ["ok"] = ok, ["frase"] = frase };
                }
                finally
                {
                    enviando = false;
                    fonte.Mudou(); // a página que recarregou durante o envio só sabe que acabou por aqui
                }
            })
            .Acao("instagram", _ => fonte.AbrirInstagram() ? null : throw new RecusaDaPonte(Ponte.Motivo.Falhou, FraseInstagramFalhou))
            .AcaoAsync("arte", async (dados, _) =>
            {
                string nome = dados.UmDe("nome", Artes);
                return new JsonObject { ["nome"] = nome, ["url"] = await fonte.Arte(nome) };
            });
    }
}

/// <summary>
/// A arte da Mumu como a página a recebe: <c>data:</c> no tamanho de tela (o quarto, sem transparência, em JPEG; as demais em PNG), para caber na mensagem da ponte.
/// Decodifica e reduz fora da thread da tela (quem chama usa <c>Task.Run</c>) e guarda o resultado.
/// </summary>
internal static class ArtesDaMumuNaPagina
{
    static readonly object Trava = new();
    static readonly Dictionary<string, string?> Feitas = new(StringComparer.Ordinal);

    /// <param name="arquivo">O nome em <c>Arte/</c> (embutido).</param>
    /// <param name="larguraMaxima">Acima dela, reduz.</param>
    /// <param name="opaca">Sem transparência: sai em JPEG, bem menor.</param>
    public static string? Ler(string arquivo, int larguraMaxima, bool opaca = false)
    {
        lock (Trava)
        {
            if (Feitas.TryGetValue(arquivo, out var guardada)) return guardada;
            string? pronta = null;
            try
            {
                using var origem = typeof(UiBrand).Assembly.GetManifestResourceStream("Streemu.Arte." + arquivo);
                if (origem != null)
                {
                    using var bytes = new MemoryStream();
                    origem.CopyTo(bytes);
                    pronta = Converter(bytes.ToArray(), larguraMaxima, opaca);
                }
            }
            catch (Exception e) when (e is ArgumentException or System.Runtime.InteropServices.ExternalException or OutOfMemoryException)
            {
                Log.Info($"Interface web: a arte {arquivo} não carregou ({e.GetType().Name}).");
            }
            Feitas[arquivo] = pronta;
            return pronta;
        }
    }

    static string Converter(byte[] png, int larguraMaxima, bool opaca)
    {
        using var entrada = new MemoryStream(png);
        using var imagem = Image.FromStream(entrada);
        if (!opaca && imagem.Width <= larguraMaxima) return ArteParaAPagina.DataPng(png);
        int largura = Math.Min(imagem.Width, larguraMaxima), altura = Math.Max(1, (int)Math.Round(imagem.Height * (largura / (double)imagem.Width)));
        using var menor = new Bitmap(largura, altura, opaca ? PixelFormat.Format24bppRgb : PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(menor))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.DrawImage(imagem, new Rectangle(0, 0, largura, altura));
        }
        using var saida = new MemoryStream();
        if (!opaca) { menor.Save(saida, ImageFormat.Png); return ArteParaAPagina.DataPng(saida.ToArray()); }
        var jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var opcoes = new EncoderParameters(1);
        opcoes.Param[0] = new EncoderParameter(Encoder.Quality, 85L);
        menor.Save(saida, jpeg, opcoes);
        return "data:image/jpeg;base64," + Convert.ToBase64String(saida.ToArray());
    }
}

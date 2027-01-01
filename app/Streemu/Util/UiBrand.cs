using System.Drawing.Drawing2D;

namespace Streemu.Util;

// A classe é dividida em duas partes porque Util/ não usa o tema (modularização, refactor 1, PR #532): aqui ficam o nome, os textos,
// os nomes das artes, a carga da arte embutida e os ícones; o que escolhe a arte pelo tema e desenha o gato e o logo está em
// Ui/Tema/UiBrand.Arte.cs. Na fase 6 da modularização, com projetos separados, aquela parte vira uma classe própria.

/// <summary>
/// A marca do Streemu (spec 014: o gato é a marca para ícone, bandeja e atalhos) e a arte das telas, num lugar só. O gato e a Mumu são a arte
/// recebida em 13/11/2026 (embutida em <c>Arte/</c>; o gato e o logo foram trocados em 19/11/2026); o ícone ocioso é o mesmo <c>streemu.ico</c> do exe e do instalador, e há mais três (assistindo, transmitindo, cinema) que a janela e a bandeja trocam conforme a atividade (<see cref="AtividadeIcone"/>). Trocar a arte é trocar esses
/// arquivos: a lateral, a janela, a bandeja e o Início mudam juntos. O desenho conforme o tema (gato e logo) fica em <c>Ui/Tema/UiBrand.Arte.cs</c>.
/// </summary>
public static partial class UiBrand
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
    public const string FraseDaInsigniaMumuBrilhante = "Rara até entre as estrelas!";
    /// <summary>O cartão da insígnia quando a arte inteira não chega (sem rede, 404, arquivo ruim, 10 s): fica o recorte e esta linha (spec 042, 8.1).</summary>
    public const string ArteDaInsigniaFalhou = "Não deu para carregar a arte completa agora. Tente de novo mais tarde.";
    /// <summary>Nome acessível e dica do X do cartão da insígnia.</summary>
    public const string FecharCartaoDaInsignia = "Fechar";
    /// <summary>O título da tela da Mumu (spec 031, D1): o item da barra é "Mumu", a tela se chama "Cantinho da Mumu".</summary>
    public const string TituloDaTelaMumu = "Cantinho da Mumu";
    /// <summary>A página de apoio voluntário no site (plano 035): o app só leva até ela, sem valor nem forma de pagamento.</summary>
    public const string UrlApoio = "https://www.streemu.com.br/apoie";
    /// <summary>Os destinos de "Em outros aparelhos" (spec 063): a versão do navegador e o download do Android (o mesmo endereço do QR da interface web).</summary>
    public const string UrlNavegador = "https://www.streemu.com.br/app";
    public const string UrlBaixarAndroid = "https://www.streemu.com.br/baixar/android";
    public const string Mark = "gato.png", SleepingMumu = "mumu-dormindo.png", PopcornMumu = "mumu-pipoca.png", NewsMumu = "mumu-novidades.png";
    /// <summary>O quarto da Mumu (ilustração larga), fundo da aba dela; não tem versão clara.</summary>
    public const string RoomMumu = "mumu-quarto.png";
    /// <summary>O logo inteiro (o gato dormindo com o "Streemu"), de 2026-11-19; <c>gato.png</c> é o mesmo gato recortado, para onde só cabe um quadrado.</summary>
    public const string Wordmark = "logo.png";
    const float WordmarkAspect = 800f / 161; // medida de Arte/logo.png
    /// <summary>O gato dormindo na gaveta da área de soltar arquivos (a versão clara é <c>gato-arquivo-claro.png</c>).</summary>
    public const string FileCabinetCat = "gato-arquivo.png";

    static Stream Resource(string name) =>
        typeof(UiBrand).Assembly.GetManifestResourceStream("Streemu.Arte." + name) ?? throw new FileNotFoundException("arte embutida ausente", name);

    /// <summary>Uma arte embutida, decodificada agora; quem chama é dono do bitmap e o descarta.</summary>
    public static Bitmap LoadArt(string name)
    {
        using var stream = Resource(name);
        using var image = Image.FromStream(stream);
        return new Bitmap(image);
    }

    /// <summary>O maior tamanho do logo dentro de <paramref name="room"/>, na proporção da arte. Ex.: <c>WordmarkSize(new(400, 40))</c> → 199 × 40.</summary>
    public static Size WordmarkSize(Size room)
    {
        int width = Math.Min(room.Width, (int)(room.Height * WordmarkAspect));
        return new Size(width, (int)(width / WordmarkAspect));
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

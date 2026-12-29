using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Streemu.Ui.Avatars;
using Streemu.Ui.Insignias;
using Streemu.Util;

namespace Streemu.Ui.ReacoesNaTela;

/// <summary>
/// O desenho de uma mensagem: pílula escura translúcida, a foto (ou a inicial), nome, texto (com os emotes) e o ×N. Só emoji ou emote aparece grande. Desenhado uma vez, num bitmap (o emote que se mexe é redesenhado por cima, spec 060); as cores são as da mídia (fundo escuro
/// nos dois temas), porque atrás está um jogo ou um vídeo.
/// </summary>
internal static class CartaoDeReacao
{
    const float FonteBase = 15, FonteDoEmoji = 34, FotoBase = 24, FolgaX = 9, FolgaY = 6, RaioBase = 13, EmoteNoTexto = 28, EmoteGrande = 56;
    static readonly Color Fundo = Color.FromArgb(166, 18, 12, 26), CorDoTexto = Color.FromArgb(250, 247, 252);

    // legíveis no fundo de cada tema e distintas entre si; quem escolheu a cor do nome (spec 042) usa a dele
    static readonly Color[] NoEscuro = [C(0xFFB3C7), C(0xFFD08A), C(0xF4E48B), C(0xB9E88F), C(0x8FE6C4), C(0x8FD9F5), C(0xA9C1FF), C(0xD9B6FF)];
    static readonly Color[] NoClaro = [C(0xA82A55), C(0x8A5200), C(0x6E5E00), C(0x3B6B12), C(0x0B6B50), C(0x0C6285), C(0x3350B0), C(0x7440B5)];
    static Color C(int rgb) => Color.FromArgb(255, Color.FromArgb(rgb));

    /// <summary>A cor do nome de uma pessoa: a escolhida por ela, ou uma fixa pelo id (a mesma em todos os PCs).</summary>
    public static Color CorDaPessoa(string id, string? corEscolhida, bool claro)
    {
        uint soma = 2166136261;
        foreach (char c in id) soma = unchecked((soma ^ c) * 16777619);
        return CatalogoDeInsignias.CorDoNome(corEscolhida, claro) ?? (claro ? NoClaro : NoEscuro)[soma % (uint)NoEscuro.Length];
    }

    /// <param name="animados">Com uma lista, os emotes que se mexem ficam fora do desenho e os lugares deles (no cartão) vão para ela; nula, todos saem parados.</param>
    /// <param name="emotes">Quem resolve os códigos; nulo = o de agora (<see cref="ImagensDosEmotes.Emotes"/>).</param>
    /// <param name="usados">Recebe, pelo id, os emotes dos lugares de <paramref name="animados"/>.</param>
    public static Bitmap Desenhar(MensagemDeReacao m, int vezes, Color corDoNome, AvatarImage? foto, double escala, int larguraMaxima, List<EmoteNoLugar>? animados = null,
        Net.IResolvedorDeEmotes? emotes = null, Dictionary<string, Net.Emote>? usados = null, List<string>? comImagem = null)
    {
        emotes ??= ImagensDosEmotes.Emotes;
        int D(float v) => Math.Max(1, (int)Math.Round(v * escala));
        int lado = D(FotoBase), folgaX = D(FolgaX), folgaY = D(FolgaY);
        float fonte = (float)(FonteBase * escala);
        var pedacos = Net.Reacoes.Partir(m.Texto, emotes, m.Ids).Select(p => (p.Texto, Emote: p.Emote is { } nome ? emotes.Achar(nome, m.Ids?.GetValueOrDefault(nome)) : null)).ToList();
        // quem não tem a imagem ainda mostra o código, no tamanho do texto
        bool grande = Net.Reacoes.SoEmoji(m.Texto, emotes, m.Ids) && pedacos.All(p => p.Emote == null || ImagensDosEmotes.Imagem(p.Emote, D(EmoteGrande)) != null);
        // as marcas isolam a direção: um nome em árabe não inverte a mensagem ao lado
        var trechos = new List<Trecho> { new($"\u2068{m.Nome}\u2069  ", corDoNome, fonte, Forte: true) };
        float fonteDoTexto = grande ? (float)(FonteDoEmoji * escala) : fonte;
        int ladoDoEmote = D(grande ? EmoteGrande : EmoteNoTexto);
        foreach (var (pedaco, emote) in pedacos)
        {
            if (emote == null || ImagensDosEmotes.Imagem(emote, ladoDoEmote) is not { } imagem) { trechos.Add(new(pedaco, CorDoTexto, fonteDoTexto)); continue; }
            bool anima = animados != null && emote.Animado;
            if (anima && usados != null) usados[emote.Id] = emote;
            comImagem?.Add(emote.Nome);
            trechos.Add(new("\uFFFC", CorDoTexto, ladoDoEmote, Imagem: imagem, Animado: anima ? emote.Id : null));
        }
        if (vezes > 1) trechos.Add(new($"  ×{vezes}", corDoNome, fonte, Forte: true));
        var lugares = animados == null ? null : new List<EmoteNoLugar>();
        using var texto = TextoColorido.Desenhar(trechos, Math.Max(D(60), larguraMaxima - lado - folgaX * 3), lugares) ?? new Bitmap(1, 1, PixelFormat.Format32bppPArgb);
        int altura = Math.Max(lado, texto.Height) + folgaY * 2, esquerda = folgaX + lado + folgaX;
        var bmp = new Bitmap(esquerda + texto.Width + folgaX, altura, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var caminho = Theme.RoundedPath(new Rectangle(0, 0, bmp.Width - 1, bmp.Height - 1), Math.Min(D(RaioBase), altura / 2)))
        using (var fundo = new SolidBrush(Fundo)) g.FillPath(fundo, caminho);
        // numa mensagem longa a foto fica na altura da primeira linha, e não no meio
        int topoDaFoto = grande || texto.Height <= lado * 1.4 ? (altura - lado) / 2 : folgaY;
        DesenharFoto(g, new Rectangle(folgaX, topoDaFoto, lado, lado), m.Nome, corDoNome, foto);
        int topoDoTexto = (altura - texto.Height) / 2;
        g.DrawImage(texto, new Rectangle(esquerda, topoDoTexto, texto.Width, texto.Height));
        if (lugares != null) foreach (var l in lugares) animados!.Add(l with { Onde = l.Onde with { X = l.Onde.X + esquerda, Y = l.Onde.Y + topoDoTexto } });
        return bmp;
    }

    static void DesenharFoto(Graphics g, Rectangle onde, string nome, Color cor, AvatarImage? foto)
    {
        if (foto != null)
        {
            var antes = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            try { g.DrawImage(foto.FrameAt(0), onde); return; } // GIF fica parado: animar redesenharia a janela sobre o jogo sem parar
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { } // a foto trocou e foi solta neste instante: vai a inicial
            finally { g.InterpolationMode = antes; }
        }
        using var fundo = new SolidBrush(Color.FromArgb(70, cor));
        g.FillEllipse(fundo, onde);
        string inicial = nome.Length == 0 ? "?" : System.Globalization.StringInfo.GetNextTextElement(nome).ToUpperInvariant();
        using var letra = TextoColorido.Desenhar([new(inicial, cor, onde.Height * 0.52f, Forte: true)], onde.Width * 2);
        if (letra != null) g.DrawImage(letra, new Rectangle(onde.X + (onde.Width - letra.Width) / 2, onde.Y + (onde.Height - letra.Height) / 2, letra.Width, letra.Height));
    }
}

using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Streemu.Net;
using Streemu.Ui.Insignias;
using Streemu.Util;

namespace Streemu.Ui;

/// <summary>
/// O nome e a insígnia de uma pessoa (spec 042, seção 6), numa peça só para todas as telas desenharem igual. Sem estado, no molde do <see cref="Avatars.AvatarBadge"/>.
/// A insígnia NÃO fica ao lado do nome: fica num espaço fixo (o "slot") no fim da linha da pessoa, e o nome e o status vão só até a esquerda dele. A tela faz a conta:
/// <c>slot = LarguraDoSlot(...)</c>, o texto termina em <c>slot.Left - Folga</c> e <see cref="Draw"/> escreve o nome nesse espaço, <see cref="DrawInsignia"/> desenha a insígnia no slot.
/// Regras: a arte tem sempre <see cref="ArteDp"/> dp, e a moldura fica por fora dela (o quadrado composto cresce, a arte não encolhe); o slot tem a largura do maior quadrado
/// composto, então a ARTE de todas as linhas cai na mesma coluna qualquer que seja a moldura; offline, nome e insígnia ficam esmaecidos juntos; a cor vem do
/// <see cref="VisualPublico.Cor"/> na variante do tema. Sem <c>vis</c> (ou sem insígnia conhecida) o slot não existe e o desenho é exatamente o <c>TextRenderer.DrawText</c> que a tela já fazia.
/// </summary>
public static class NomeDePessoa
{
    /// <summary>O lado da ARTE da insígnia nas listas, em dp (96 dpi): 24 sumia e 32 competia com o avatar; 28 foi o tamanho aprovado na prévia de 2026-11-30 (spec 7.5).</summary>
    public const int ArteDp = 28;
    /// <summary>O espaço entre o fim do texto (nome e status) e o slot da insígnia, em dp.</summary>
    public const int FolgaDp = 6;
    /// <summary>Quanto da insígnia (e da cor do nome) aparece de quem está offline: o mesmo véu de 150/255 que a barra põe sobre o avatar deixa ~41%.</summary>
    const float OpacidadeOffline = 1f - 150f / 255f;
    public const TextFormatFlags Padrao = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping;

    /// <summary>
    /// dp para px na escala do host. Barra e seletor seguem a escala do usuário (<see cref="UiScale.Dp"/>); as telas que medem a linha e a fonte só pelo DPI
    /// (<c>LogicalToDeviceUnits</c>) passam <paramref name="segueEscala"/> = false: a insígnia tem de crescer junto com o texto e a linha DAQUELA tela, senão a 150% ela fica maior que a linha.
    /// </summary>
    public static int Dp(Control dono, int v, bool segueEscala = true) => segueEscala ? UiScale.Dp(dono, v) : (int)Math.Round(v * dono.DeviceDpi / 96.0);

    /// <summary>A pessoa tem uma insígnia que este app conhece (é ela que decide se existe slot).</summary>
    public static bool TemInsignia(VisualPublico? vis) => CatalogoDeInsignias.Conhece(vis?.Insignia);

    /// <summary>
    /// A largura do slot da insígnia no fim da linha (zero sem insígnia): a do maior quadrado composto, fixa para todas as pessoas, para a arte ficar numa coluna só.
    /// </summary>
    public static int LarguraDoSlot(Control dono, VisualPublico? vis, bool segueEscala = true) => TemInsignia(vis) ? CatalogoDeInsignias.LadoMaximo(Dp(dono, ArteDp, segueEscala)) : 0;

    /// <summary>
    /// Quanto a linha reserva no fim para a insígnia: o slot mais a <see cref="FolgaDp"/> até o texto (zero sem insígnia). O texto da tela termina em <c>fim - Reserva(...)</c>.
    /// </summary>
    public static int Reserva(Control dono, VisualPublico? vis, bool segueEscala = true) => TemInsignia(vis) ? LarguraDoSlot(dono, vis, segueEscala) + Dp(dono, FolgaDp, segueEscala) : 0;

    /// <summary>
    /// Escreve o nome em <paramref name="area"/> (já sem o slot da insígnia). <paramref name="corPadrao"/> é a cor que a tela já usava (a do <c>vis.Cor</c> tem prioridade);
    /// <paramref name="fundo"/> serve só para esmaecer a cor do <c>vis</c> de quem está offline (a cor padrão do chamador já vem esmaecida, como o <c>TextMuted</c> de hoje).
    /// <paramref name="flags"/> são os do texto da tela (<c>VerticalCenter</c> centra a linha na área; sem ele o texto fica no topo, como hoje).
    /// <paramref name="temaClaro"/>: força a variante da cor do <c>vis</c> para telas cujo fundo não acompanha o tema (o palco de vídeo é sempre escuro: <c>false</c>); nulo usa o tema de agora.
    /// Esta peça só escreve o nome: a tela que não quer insígnia (card de live) simplesmente não chama <see cref="DrawInsignia"/>.
    /// </summary>
    public static void Draw(Graphics g, Rectangle area, string nome, VisualPublico? vis, Font fonte, bool offline,
        Color? corPadrao = null, TextFormatFlags flags = Padrao, Color? fundo = null, bool? temaClaro = null)
    {
        flags |= TextFormatFlags.NoPrefix; // apelido nunca é atalho: sem isto "Tom & Jerry" virava "Tom _Jerry" no sólido e "Tom & Jerry" no degradê
        if (CatalogoDeInsignias.Degrade(vis?.Cor, temaClaro) is { } degrade)
        {
            Color Apagar(Color c) => offline ? Misturar(c, fundo ?? Theme.Surface, OpacidadeOffline) : c;
            // blackwork: o contorno vai do inverso da parada da esquerda ao da direita (regra do CatalogoDeInsignias.Ponto), esmaecido junto quando offline
            (Color Esquerda, Color Direita)? contorno = CatalogoDeInsignias.Blackwork(vis?.Cor)
                ? (Apagar(CatalogoDeInsignias.Inverso(degrade.Esquerda)), Apagar(CatalogoDeInsignias.Inverso(degrade.Direita))) : null;
            DrawDegrade(g, area, nome, fonte, flags, Apagar(degrade.Esquerda), Apagar(degrade.Direita), contorno);
            return;
        }
        var corDoVis = CatalogoDeInsignias.CorDoNome(vis?.Cor, temaClaro);
        Color cor = corDoVis is { } c ? (offline ? Misturar(c, fundo ?? Theme.Surface, OpacidadeOffline) : c) : corPadrao ?? (offline ? Theme.TextMuted : Theme.Text);
        TextRenderer.DrawText(g, nome, fonte, area, cor, flags);
    }

    // ------------------------------------------------------------------ nome em degradê

    const int MaxLadoDoNome = 4096, MaxAlturaDoNome = 512, MaxNomesProntos = 128;
    const TextFormatFlags MedirTexto = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
    static readonly object PortaDosNomes = new();
    static readonly Dictionary<(string Visivel, string Fonte, float Pontos, FontStyle Estilo, float Dpi, int A, TextFormatFlags Vertical, int Esq, int Dir, int ContornoEsq, int ContornoDir, bool ComContorno), Bitmap> NomesProntos = new();
    static readonly Dictionary<(string Fonte, float Pontos, FontStyle Estilo, float Dpi, int Altura, TextFormatFlags Vertical), int> AjustesVerticais = new();

    /// <summary>
    /// O nome com a cor variando da esquerda para a direita (<see cref="LinearGradientBrush"/> esticado só sobre a largura do texto que ficou visível, não da área toda).
    /// O texto visível e a posição de cada letra vêm do TextRenderer (o mesmo corte com reticências e as mesmas larguras do nome sólido: a largura medida e o espaço da insígnia não mudam);
    /// só o desenho da letra é do GDI+, com antialias em tons de cinza. O resultado fica guardado (a barra repinta o tempo todo).
    /// Com <paramref name="contorno"/> (blackwork) as letras ganham um traço por fora e o bitmap tem uma margem nos quatro lados para ele: o bitmap é desenhado essa margem
    /// para cima e para a esquerda, então o texto cai no mesmo lugar e o contorno usa a folga que a linha já tem (a reserva da insígnia não muda).
    /// </summary>
    static void DrawDegrade(Graphics g, Rectangle area, string nome, Font fonte, TextFormatFlags flags, Color esquerda, Color direita, (Color Esquerda, Color Direita)? contorno = null)
    {
        if (area.Width <= 0 || area.Height <= 0 || nome.Length == 0) return;
        if (area.Width > MaxLadoDoNome || area.Height > MaxAlturaDoNome) { TextRenderer.DrawText(g, nome, fonte, area, esquerda, flags); return; } // área fora do normal: sem degradê, mas sem sumir o nome
        // o texto visível é decidido a cada pintura (uma medida quando o nome cabe) e o bitmap guarda só ele: a chave não leva a largura da área, então a barra
        // deslizando ou a janela mudando de tamanho não refazem o desenho a cada passo; só um corte novo (outro "Nome...") gera bitmap novo
        string visivel = flags.HasFlag(TextFormatFlags.EndEllipsis) ? TextoVisivel(g, nome, fonte, area.Width) : nome;
        int total = MedidaGdi(g, visivel, fonte).Width;
        if (total <= 0) return;
        var vertical = flags & (TextFormatFlags.VerticalCenter | TextFormatFlags.Bottom);
        var chave = (visivel, fonte.Name, fonte.SizeInPoints, fonte.Style, g.DpiY, area.Height, vertical, esquerda.ToArgb(), direita.ToArgb(),
            contorno?.Esquerda.ToArgb() ?? 0, contorno?.Direita.ToArgb() ?? 0, contorno != null);
        int margem = contorno != null ? MargemDoContorno(fonte, g.DpiY) : 0;
        Bitmap pronto;
        lock (PortaDosNomes)
        {
            if (!NomesProntos.TryGetValue(chave, out pronto!))
            {
                if (NomesProntos.Count >= MaxNomesProntos) { foreach (var b in NomesProntos.Values) b.Dispose(); NomesProntos.Clear(); }
                pronto = NomeEmDegrade(visivel, total, fonte, vertical, area.Height, g.DpiX, g.DpiY, esquerda, direita, contorno, margem);
                NomesProntos[chave] = pronto;
            }
        }
        // alinhado como o TextRenderer: à esquerda por padrão; o bitmap tem uma folga à direita para a letra que passa da caixa (itálico, "f"), cortada no fim da área
        // (com contorno, o corte fica a margem depois do fim da área: o traço do fim do nome cai na folga até a insígnia, que é maior que ele)
        int x = flags.HasFlag(TextFormatFlags.Right) ? area.Right - total : flags.HasFlag(TextFormatFlags.HorizontalCenter) ? area.X + (area.Width - total) / 2 : area.X;
        int largura = Math.Min(pronto.Width, area.Right + margem - (x - margem));
        if (largura <= 0) return;
        var interpolacao = g.InterpolationMode;
        var deslocamento = g.PixelOffsetMode;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(pronto, new Rectangle(x - margem, area.Y - margem, largura, pronto.Height), 0, 0, largura, pronto.Height, GraphicsUnit.Pixel);
        g.InterpolationMode = interpolacao;
        g.PixelOffsetMode = deslocamento;
    }

    /// <summary>Folga à direita do bitmap do nome, em px, para o fim da última letra que o GDI+ desenha além da largura medida pelo GDI.</summary>
    const int FolgaDoBitmap = 4;

    static Size MedidaGdi(Graphics g, string texto, Font fonte) =>
        texto.Length == 0 ? Size.Empty : TextRenderer.MeasureText(g, texto, fonte, new Size(int.MaxValue, int.MaxValue), MedirTexto);

    /// <summary>O que o <c>EndEllipsis</c> mostraria: o nome inteiro se cabe, senão o maior começo dele com "..." que ainda cabe em <paramref name="largura"/> (medido pelo mesmo GDI do texto sólido).</summary>
    static string TextoVisivel(Graphics g, string nome, Font fonte, int largura)
    {
        if (MedidaGdi(g, nome, fonte).Width <= largura) return nome;
        int baixo = 0, alto = nome.Length;
        while (baixo < alto)
        {
            int meio = (baixo + alto + 1) / 2;
            if (MedidaGdi(g, nome[..meio] + "...", fonte).Width <= largura) baixo = meio; else alto = meio - 1;
        }
        if (baixo > 0 && char.IsHighSurrogate(nome[baixo - 1])) baixo--; // não corta um emoji ao meio
        return nome[..baixo] + "...";
    }

    /// <summary>
    /// Quantos pixels o GDI+ desenha mais alto que o TextRenderer para esta fonte, nesta altura de área e neste alinhamento vertical: o GDI+ arredonda a linha de outro modo
    /// (e o GDI arredonda o centro conforme a paridade da altura), e o nome sobe 1-2 px. Medido uma vez, escrevendo um "H" nos dois e comparando o topo da letra.
    /// </summary>
    static int AjusteVertical(Graphics g, Font fonte, int alturaDaArea, TextFormatFlags vertical, int yDoGdip)
    {
        var chave = (fonte.Name, fonte.SizeInPoints, fonte.Style, g.DpiY, alturaDaArea, vertical);
        lock (AjustesVerticais) { if (AjustesVerticais.TryGetValue(chave, out int guardado)) return guardado; }
        const int Largura = 64;
        int topoGdi = TopoDaTinta(Largura, alturaDaArea, g, gm => TextRenderer.DrawText(gm, "H", fonte, new Rectangle(0, 0, Largura, alturaDaArea), Color.Black, TextFormatFlags.NoPadding | vertical));
        int topoGdip = TopoDaTinta(Largura, alturaDaArea, g, gm =>
        {
            gm.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            using var formato = FormatoDaLetra();
            gm.DrawString("H", fonte, Brushes.Black, new PointF(0, yDoGdip), formato);
        });
        int ajuste = topoGdi < 0 || topoGdip < 0 ? 0 : topoGdi - topoGdip;
        lock (AjustesVerticais) AjustesVerticais[chave] = ajuste;
        return ajuste;
    }

    static StringFormat FormatoDaLetra()
    {
        var f = (StringFormat)StringFormat.GenericTypographic.Clone();
        f.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
        return f;
    }

    /// <summary>A primeira linha com tinta numa tela de <paramref name="largura"/> x <paramref name="altura"/> px onde <paramref name="desenhar"/> escreveu em preto sobre branco, ou -1.</summary>
    static int TopoDaTinta(int largura, int altura, Graphics referencia, Action<Graphics> desenhar)
    {
        using var bmp = new Bitmap(largura, altura, PixelFormat.Format32bppArgb);
        bmp.SetResolution(referencia.DpiX, referencia.DpiY);
        using (var gm = Graphics.FromImage(bmp)) { gm.Clear(Color.White); desenhar(gm); }
        for (int y = 0; y < altura; y++)
            for (int x = 0; x < largura; x++)
            {
                var c = bmp.GetPixel(x, y);
                if (765 - (c.R + c.G + c.B) >= 150) return y;
            }
        return -1;
    }

    /// <summary>
    /// A espessura do contorno do blackwork, em px, para o lado de fora da letra: 1/18 do em (0,74 px no Segoe UI 10 a 100%, 1,1 px a 150%), no mínimo 0,6 px.
    /// Fino de propósito: com 1/12 do em a borda ficou agressiva demais e fechava os vãos das letras pequenas (prova de 2026-12-01).
    /// </summary>
    static float EspessuraDoContorno(Font fonte, float dpiY) => Math.Max(0.6f, fonte.SizeInPoints * dpiY / 72f / 18f);

    /// <summary>A margem do bitmap com contorno nos quatro lados: a espessura arredondada para cima e mais 1 px para o antialias da borda.</summary>
    static int MargemDoContorno(Font fonte, float dpiY) => (int)Math.Ceiling(EspessuraDoContorno(fonte, dpiY)) + 1;

    /// <summary>
    /// O <paramref name="visivel"/> (já cortado) pintado em degradê num bitmap com a altura da área e a largura do texto (mais a folga); a posição X é de quem desenha.
    /// Com <paramref name="contorno"/> (blackwork) o bitmap ganha <paramref name="margem"/> px em cada lado e o texto é desenhado deslocado dela.
    /// </summary>
    static Bitmap NomeEmDegrade(string visivel, int total, Font fonte, TextFormatFlags vertical, int alturaDaArea, float dpiX, float dpiY, Color esquerda, Color direita,
        (Color Esquerda, Color Direita)? contorno = null, int margem = 0)
    {
        var bmp = new Bitmap(total + FolgaDoBitmap + 2 * margem, alturaDaArea + 2 * margem, PixelFormat.Format32bppArgb);
        bmp.SetResolution(dpiX, dpiY);
        using var g = Graphics.FromImage(bmp);
        int altura = MedidaGdi(g, "Ag", fonte).Height;
        // o texto no topo, no centro ou embaixo da área, como o TextRenderer
        int y0 = vertical.HasFlag(TextFormatFlags.Bottom) ? alturaDaArea - altura : vertical.HasFlag(TextFormatFlags.VerticalCenter) ? (alturaDaArea - altura) / 2 : 0;
        y0 += AjusteVertical(g, fonte, alturaDaArea, vertical, y0);
        const int x0 = 0;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; // tons de cinza (o ClearType não existe sobre fundo transparente); com a grade o traço fica firme como o do GDI
        using var formato = FormatoDaLetra();
        // a string visível inteira de uma vez, com as larguras do próprio GDI+: pôr cada letra pela largura do GDI deixava o nome espaçado ("A m i g o").
        // O GDI+ (sem a grade de pixels do GDI) escreve o mesmo nome até ~8% mais estreito: um esticão horizontal pequeno (no máximo 12%) iguala a largura do sólido sem espaçar as letras
        float larguraGdip = Math.Max(1f, g.MeasureString(visivel, fonte, PointF.Empty, formato).Width);
        float esticar = Math.Clamp(total / larguraGdip, 0.95f, 1.12f);
        if (contorno is { } c)
        {
            DesenharBlackwork(g, visivel, fonte, formato, y0, margem, larguraGdip, esticar, alturaDaArea, (esquerda, direita), c, EspessuraDoContorno(fonte, dpiY));
            return bmp;
        }
        g.TranslateTransform(x0, 0);
        g.ScaleTransform(esticar, 1f);
        using var pincel = new LinearGradientBrush(new RectangleF(0, 0, larguraGdip, Math.Max(1, alturaDaArea)), esquerda, direita, LinearGradientMode.Horizontal) { WrapMode = WrapMode.TileFlipX };
        g.DrawString(visivel, fonte, pincel, new PointF(0, y0), formato);
        return bmp;
    }

    /// <summary>
    /// O blackwork: as letras viram um caminho (o mesmo formato e o mesmo esticão do degradê), o contorno é um traço de 2x a espessura em volta dele (metade fica por baixo do
    /// preenchimento, metade por fora) e o preenchimento vem por cima. O preenchimento é o degradê linear entre as paradas; o contorno vai do inverso de uma ponta ao da outra
    /// pela curva de <see cref="CatalogoDeInsignias.TrocaDoContorno"/> (a regra de <see cref="CatalogoDeInsignias.Ponto"/>).
    /// </summary>
    static void DesenharBlackwork(Graphics g, string visivel, Font fonte, StringFormat formato, int y0, int margem, float larguraGdip, float esticar, int alturaDaArea,
        (Color Esquerda, Color Direita) preenchimento, (Color Esquerda, Color Direita) contorno, float espessura)
    {
        float emPx = fonte.SizeInPoints * g.DpiY / 72f;
        using var caminho = new GraphicsPath();
        caminho.AddString(visivel, fonte.FontFamily, (int)fonte.Style, emPx, new PointF(0, y0), formato);
        using (var m = new Matrix())
        {
            m.Translate(margem, margem);
            m.Scale(esticar, 1f); // aplicado antes da translação: o esticão é o mesmo do DrawString do degradê
            caminho.Transform(m);
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float largura = Math.Max(1f, larguraGdip * esticar);
        var faixa = new RectangleF(margem, 0, largura, Math.Max(1, alturaDaArea + 2 * margem));
        using var pincelDoContorno = PincelDoContorno(faixa, contorno.Esquerda, contorno.Direita);
        using var pincel = new LinearGradientBrush(faixa, preenchimento.Esquerda, preenchimento.Direita, LinearGradientMode.Horizontal) { WrapMode = WrapMode.TileFlipX };
        using (var caneta = new Pen(pincelDoContorno, 2 * espessura) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawPath(caneta, caminho);
        g.FillPath(pincel, caminho);
    }

    /// <summary>O pincel do contorno: a cor da esquerda até a troca, a curva de <see cref="CatalogoDeInsignias.TrocaDoContorno"/> no meio e a da direita depois (fora da faixa do texto, cada ponta repete a sua cor).</summary>
    static LinearGradientBrush PincelDoContorno(RectangleF faixa, Color esquerda, Color direita)
    {
        const int Passos = 12; // a curva em 12 trechos retos: a diferença para a curva exata fica em ~1 nível de cinza (de 255)
        float inicio = CatalogoDeInsignias.MeioDoBlackwork - CatalogoDeInsignias.TrocaDoBlackwork / 2;
        var cores = new Color[Passos + 3];
        var posicoes = new float[Passos + 3];
        cores[0] = esquerda; posicoes[0] = 0f;
        for (int i = 0; i <= Passos; i++)
        {
            float t = inicio + CatalogoDeInsignias.TrocaDoBlackwork * i / Passos, s = CatalogoDeInsignias.TrocaDoContorno(t);
            posicoes[i + 1] = t;
            cores[i + 1] = Color.FromArgb((int)Math.Round(esquerda.R + (direita.R - esquerda.R) * s), (int)Math.Round(esquerda.G + (direita.G - esquerda.G) * s), (int)Math.Round(esquerda.B + (direita.B - esquerda.B) * s));
        }
        cores[^1] = direita; posicoes[^1] = 1f;
        return new LinearGradientBrush(faixa, esquerda, direita, LinearGradientMode.Horizontal)
        {
            WrapMode = WrapMode.TileFlipX,
            InterpolationColors = new ColorBlend { Colors = cores, Positions = posicoes },
        };
    }

    /// <summary>
    /// Desenha a insígnia no <paramref name="slot"/> (a largura é a de <see cref="LarguraDoSlot"/>; a altura é a da linha): centrada na horizontal e na vertical, de modo que a
    /// ARTE (não o quadrado com a moldura) caia sempre no mesmo ponto do slot. Devolve o retângulo desenhado (vazio sem insígnia), para dica ou clique.
    /// </summary>
    public static Rectangle DrawInsignia(Graphics g, Rectangle slot, VisualPublico? vis, bool offline, Control dono, bool segueEscala = true)
    {
        int arte = Dp(dono, ArteDp, segueEscala);
        var imagem = CatalogoDeInsignias.Imagem(vis, arte);
        if (imagem == null) return Rectangle.Empty;
        var destino = AreaNoSlot(slot, arte, imagem.Width);
        Desenhar(g, imagem, destino, offline ? OpacidadeOffline : 1f);
        return destino;
    }

    /// <summary>
    /// O rosto fica centrado no slot e a moldura se estende em volta dele: com a mesma folga que o catálogo usou para compor o bitmap, a arte não anda 1 px entre molduras de lado par e ímpar.
    /// <paramref name="lado"/> é o lado do bitmap composto (igual à arte quando a moldura falta; <see cref="DrawInsignia"/> passa o do bitmap real).
    /// </summary>
    static Rectangle AreaNoSlot(Rectangle slot, int arte, int lado)
    {
        int folga = (lado - arte) / 2;
        return new Rectangle(slot.X + (slot.Width - arte) / 2 - folga, slot.Y + (slot.Height - arte) / 2 - folga, lado, lado);
    }

    static void Desenhar(Graphics g, Bitmap imagem, Rectangle destino, float opacidade)
    {
        var antes = g.InterpolationMode;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic; // o bitmap já tem o tamanho real: 1:1, sem reamostrar
        if (opacidade >= 1f) g.DrawImage(imagem, destino);
        else
        {
            using var atributos = new ImageAttributes();
            atributos.SetColorMatrix(new ColorMatrix { Matrix33 = opacidade });
            g.DrawImage(imagem, destino, 0, 0, imagem.Width, imagem.Height, GraphicsUnit.Pixel, atributos);
        }
        g.InterpolationMode = antes;
    }

    /// <summary>A cor <paramref name="a"/> com <paramref name="parte"/> (0 a 1) dela sobre <paramref name="b"/>: o "esmaecer" do texto, que o GDI não faz com transparência.</summary>
    static Color Misturar(Color a, Color b, float parte) => Color.FromArgb(
        (int)Math.Round(a.R * parte + b.R * (1 - parte)), (int)Math.Round(a.G * parte + b.G * (1 - parte)), (int)Math.Round(a.B * parte + b.B * (1 - parte)));
}

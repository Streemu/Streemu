using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Streemu.Util;

namespace Streemu.Ui.ReacoesNaTela;

/// <summary>
/// Um pedaço do texto com a sua cor, tamanho (px) e peso. Com <paramref name="Imagem"/> (um emote), <paramref name="Tamanho"/> é o lado dela em px e <paramref name="Texto"/>, o caractere que guarda o lugar
/// (um só, <c>\uFFFC</c>). A imagem é de quem chama. Com <paramref name="Animado"/> (o id do emote) ela não é desenhada: o lugar volta na lista de quem chama, que a redesenha a cada quadro.
/// </summary>
internal sealed record Trecho(string Texto, Color Cor, float Tamanho, bool Forte = false, Bitmap? Imagem = null, string? Animado = null);

/// <summary>Um emote que se mexe e o quadrado dele no desenho.</summary>
internal readonly record struct EmoteNoLugar(string Id, Rectangle Onde);

/// <summary>
/// Texto com emoji COLORIDO num bitmap transparente. O GDI+ e o <c>TextRenderer</c> só desenham emoji numa cor; quem sabe a cor é o Direct2D. Ele roda em modo software (a GPU é do jogo) e
/// uma vez por mensagem. Se falhar neste PC, cai para o GDI+: emoji sem cor é melhor que mensagem nenhuma. Só na thread da tela.
/// </summary>
internal static class TextoColorido
{
    const string Fonte = UiTypography.Family;
    static IntPtr _d2d, _dwrite, _alvo;
    static bool _semDirect2D;

    /// <summary>O Direct2D serviu até agora (para o teste saber se a foto é a colorida).</summary>
    public static bool Colorido => !_semDirect2D;

    /// <summary>O texto quebrado em <paramref name="larguraMaxima"/> px, num bitmap do tamanho dele (quem chama descarta). Nulo se não há o que desenhar.</summary>
    /// <param name="animados">Recebe os lugares dos trechos com <see cref="Trecho.Animado"/>.</param>
    public static Bitmap? Desenhar(IReadOnlyList<Trecho> trechos, int larguraMaxima, List<EmoteNoLugar>? animados = null)
    {
        if (trechos.All(t => t.Imagem == null && t.Texto.Trim().Length == 0) || larguraMaxima < 1) return null;
        // duas vezes: o Windows pode pedir para recriar o alvo, e isso não é motivo para ficar sem cor até reabrir o app
        for (int vez = 1; !_semDirect2D; vez++)
        {
            try { return ComDirect2D(trechos, larguraMaxima, animados); }
            catch (Exception e) // cada HRESULT vira um tipo de exceção: qualquer um deles tem a mesma saída
            {
                Soltar(ref _alvo);
                if (vez == 1) continue;
                _semDirect2D = true;
                Log.Info($"[reações] o Direct2D não desenhou o texto (0x{e.HResult:X8}); os emojis saem sem cor neste PC.");
            }
        }
        return ComGdi(trechos, larguraMaxima, animados);
    }

    // ------------------------------------------------------------------ Direct2D

    static Bitmap ComDirect2D(IReadOnlyList<Trecho> trechos, int largura, List<EmoteNoLugar>? animados)
    {
        Preparar();
        string texto = string.Concat(trechos.Select(t => t.Texto));
        IntPtr formato = IntPtr.Zero, layout = IntPtr.Zero;
        var pinceis = new List<IntPtr>();
        var objetos = new List<IntPtr>();
        var imagens = new List<(Trecho T, LugarDaImagem Lugar)>();
        try
        {
            Ok(Metodo<CriarFormato>(_dwrite, 15)(_dwrite, Fonte, IntPtr.Zero, 400, 0, 5, trechos[0].Tamanho, "pt-BR", out formato));
            Ok(Metodo<ComInteiro>(formato, 5)(formato, 2)); // palavra maior que a linha quebra no meio, em vez de sair do cartão
            Ok(Metodo<CriarLayout>(_dwrite, 18)(_dwrite, texto, texto.Length, formato, largura, 4096, out layout));
            int inicio = 0;
            foreach (var t in trechos)
            {
                var faixa = new Faixa { Inicio = inicio, Quantos = t.Texto.Length };
                inicio += t.Texto.Length;
                pinceis.Add(Pincel(t.Cor));
                if (t.Imagem != null)
                {
                    var lugar = new LugarDaImagem(t.Tamanho);
                    objetos.Add(Marshal.GetComInterfaceForObject<LugarDaImagem, IObjetoNaLinha>(lugar));
                    imagens.Add((t, lugar));
                    Ok(Metodo<ObjetoNaFaixa>(layout, 39)(layout, objetos[^1], faixa));
                    continue;
                }
                Ok(Metodo<PesoNaFaixa>(layout, 32)(layout, t.Forte ? 700 : 400, faixa));
                Ok(Metodo<TamanhoNaFaixa>(layout, 35)(layout, t.Tamanho, faixa));
                Ok(Metodo<EfeitoNaFaixa>(layout, 38)(layout, pinceis[^1], faixa));
            }
            Ok(Metodo<LerMedidas>(layout, 60)(layout, out var m));
            // folga: acento e emoji passam um pouco da medida
            var tamanho = new Size(Math.Clamp((int)Math.Ceiling(m.Esquerda + m.LarguraComEspaco) + 2, 1, largura + 2), Math.Clamp((int)Math.Ceiling(m.Altura) + 2, 1, 4096));
            using var tela = new TelaDeMemoria(tamanho);
            var area = new Native.RECT { Right = tamanho.Width, Bottom = tamanho.Height };
            Ok(Metodo<LigarNoDc>(_alvo, 57)(_alvo, tela.Dc, ref area));
            Metodo<SemRetorno>(_alvo, 48)(_alvo); // BeginDraw
            var nada = default(CorDoD2D);
            Metodo<Limpar>(_alvo, 47)(_alvo, ref nada);
            Metodo<DesenharLayout>(_alvo, 28)(_alvo, new Ponto { X = 1, Y = 1 }, layout, pinceis[0], 4); // 4 = fonte colorida
            int fim = Metodo<Encerrar>(_alvo, 49)(_alvo, IntPtr.Zero, IntPtr.Zero);
            if (fim < 0) { Soltar(ref _alvo); Ok(fim); }
            var bitmap = tela.Copiar();
            if (imagens.Count > 0) DesenharImagens(bitmap, imagens, animados);
            return bitmap;
        }
        finally
        {
            foreach (var p in pinceis) Marshal.Release(p);
            Soltar(ref layout);
            Soltar(ref formato);
            foreach (var o in objetos) Marshal.Release(o); // depois do layout, que ainda os segura
        }
    }

    // por cima, pelo GDI+: levar as imagens ao Direct2D pediria um bitmap do alvo para cada uma, e a redução do GDI+ preserva melhor o contorno
    static void DesenharImagens(Bitmap bitmap, List<(Trecho T, LugarDaImagem Lugar)> imagens, List<EmoteNoLugar>? animados)
    {
        using var g = Graphics.FromImage(bitmap);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        foreach (var (t, lugar) in imagens)
        {
            if (lugar.Onde is not { } onde) continue;
            var quadrado = new Rectangle((int)Math.Round(onde.X + lugar.Folga / 2), (int)Math.Round(onde.Y), (int)lugar.Lado, (int)lugar.Lado);
            if (t.Animado is { } id && animados != null) animados.Add(new(id, quadrado));
            else g.DrawImage(t.Imagem!, quadrado);
        }
    }

    static void Preparar()
    {
        if (_d2d == IntPtr.Zero) Ok(D2D1CreateFactory(0, new Guid("06152247-6f50-465a-9245-118bfd3b6007"), IntPtr.Zero, out _d2d));
        if (_dwrite == IntPtr.Zero) Ok(DWriteCreateFactory(0, new Guid("b859ee5a-d838-4b5b-a2e8-1adc7d93db48"), out _dwrite));
        if (_alvo != IntPtr.Zero) return;
        var p = new PropriedadesDoAlvo { Tipo = 1 /* software */, Formato = 87 /* BGRA de 8 bits */, Alfa = 1 /* premultiplicado */, DpiX = 96, DpiY = 96 };
        Ok(Metodo<CriarAlvo>(_d2d, 16)(_d2d, ref p, out _alvo));
        Metodo<InteiroSemRetorno>(_alvo, 34)(_alvo, 2); // tons de cinza: o ClearType precisa de um fundo opaco
    }

    static IntPtr Pincel(Color c)
    {
        var cor = new CorDoD2D { R = c.R / 255f, G = c.G / 255f, B = c.B / 255f, A = c.A / 255f };
        Ok(Metodo<CriarPincel>(_alvo, 8)(_alvo, ref cor, IntPtr.Zero, out var pincel));
        return pincel;
    }

    static void Soltar(ref IntPtr p) { if (p != IntPtr.Zero) Marshal.Release(p); p = IntPtr.Zero; }
    static void Ok(int hr) => Marshal.ThrowExceptionForHR(hr, -1); // -1: sem o IErrorInfo de outra chamada

    /// <summary>O método de número <paramref name="n"/> da tabela do objeto COM (a ordem é a do <c>d2d1.h</c> e do <c>dwrite.h</c>, contando os três do IUnknown).</summary>
    static T Metodo<T>(IntPtr objeto, int n) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(objeto), n * IntPtr.Size));

    [StructLayout(LayoutKind.Sequential)] struct PropriedadesDoAlvo { public int Tipo, Formato, Alfa; public float DpiX, DpiY; public int Uso, Nivel; }
    [StructLayout(LayoutKind.Sequential)] struct CorDoD2D { public float R, G, B, A; }
    [StructLayout(LayoutKind.Sequential)] struct Ponto { public float X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Faixa { public int Inicio, Quantos; }
    [StructLayout(LayoutKind.Sequential)] struct Medidas { public float Esquerda, Topo, Largura, LarguraComEspaco, Altura, LarguraDoLayout, AlturaDoLayout; public int Bidi, Linhas; }
    [StructLayout(LayoutKind.Sequential)] struct MedidasDoObjeto { public float Largura, Altura, Base; public int DeLado; }
    [StructLayout(LayoutKind.Sequential)] struct Sobras { public float Esquerda, Topo, Direita, Baixo; }

    /// <summary>O <c>IDWriteInlineObject</c> do <c>dwrite.h</c>, na ordem dele.</summary>
    [ComImport, Guid("8339FDE3-106F-47ab-8373-1C6295EB10B3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IObjetoNaLinha
    {
        [PreserveSig] int Draw(IntPtr contexto, IntPtr desenhista, float x, float y, int deLado, int daDireita, IntPtr efeito);
        [PreserveSig] int GetMetrics(out MedidasDoObjeto medidas);
        [PreserveSig] int GetOverhangMetrics(out Sobras sobras);
        [PreserveSig] int GetBreakConditions(out int antes, out int depois);
    }

    /// <summary>O lugar de uma imagem no meio do texto: o DirectWrite a mede e quebra a linha como se fosse uma letra, e o <see cref="Draw"/> só anota onde ela caiu.</summary>
    [ComVisible(true)]
    sealed class LugarDaImagem(float lado) : IObjetoNaLinha
    {
        public float Lado => lado;
        /// <summary>Respiro dividido pelos dois lados: dois emotes seguidos não se encostam.</summary>
        public float Folga { get; } = MathF.Round(lado / 12);
        /// <summary>O canto de cima à esquerda, ou nulo se o texto não chegou a desenhá-la.</summary>
        public PointF? Onde { get; private set; }

        public int Draw(IntPtr contexto, IntPtr desenhista, float x, float y, int deLado, int daDireita, IntPtr efeito) { Onde = new(x, y); return 0; }
        // a linha de base a 0,72 do lado deixa a imagem centrada nas letras (e nos emojis, quando é grande)
        public int GetMetrics(out MedidasDoObjeto medidas) { medidas = new() { Largura = lado + Folga, Altura = lado, Base = MathF.Round(lado * 0.72f) }; return 0; }
        public int GetOverhangMetrics(out Sobras sobras) { sobras = default; return 0; }
        public int GetBreakConditions(out int antes, out int depois) { antes = depois = 0; return 0; } // neutro: quebra como o texto em volta
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CriarAlvo(IntPtr self, ref PropriedadesDoAlvo p, out IntPtr alvo);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CriarPincel(IntPtr self, ref CorDoD2D cor, IntPtr propriedades, out IntPtr pincel);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int LigarNoDc(IntPtr self, IntPtr dc, ref Native.RECT area);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void SemRetorno(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void InteiroSemRetorno(IntPtr self, int valor);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void Limpar(IntPtr self, ref CorDoD2D cor);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DesenharLayout(IntPtr self, Ponto origem, IntPtr layout, IntPtr pincel, int opcoes);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Encerrar(IntPtr self, IntPtr tag1, IntPtr tag2);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CriarFormato(IntPtr self, [MarshalAs(UnmanagedType.LPWStr)] string fonte, IntPtr colecao, int peso, int estilo, int largura, float tamanho, [MarshalAs(UnmanagedType.LPWStr)] string idioma, out IntPtr formato);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CriarLayout(IntPtr self, [MarshalAs(UnmanagedType.LPWStr)] string texto, int tamanho, IntPtr formato, float largura, float altura, out IntPtr layout);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ComInteiro(IntPtr self, int valor);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PesoNaFaixa(IntPtr self, int peso, Faixa faixa);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int TamanhoNaFaixa(IntPtr self, float tamanho, Faixa faixa);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int EfeitoNaFaixa(IntPtr self, IntPtr pincel, Faixa faixa);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ObjetoNaFaixa(IntPtr self, IntPtr objeto, Faixa faixa);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int LerMedidas(IntPtr self, out Medidas medidas);

    [DllImport("d2d1.dll")] static extern int D2D1CreateFactory(int tipo, in Guid iid, IntPtr opcoes, out IntPtr fabrica);
    [DllImport("dwrite.dll")] static extern int DWriteCreateFactory(int tipo, in Guid iid, out IntPtr fabrica);

    // ------------------------------------------------------------------ reserva

    static Bitmap ComGdi(IReadOnlyList<Trecho> trechos, int largura, List<EmoteNoLugar>? animados)
    {
        using var forma = new StringFormat(StringFormat.GenericTypographic);
        using var medidor = new Bitmap(1, 1);
        using var gm = Graphics.FromImage(medidor);
        // sem a quebra do Direct2D: cada trecho no seu bloco, um embaixo do outro
        var blocos = new List<(Trecho T, Font? F, SizeF Tamanho)>();
        try
        {
            foreach (var t in trechos.Where(t => t.Imagem != null || t.Texto.Trim().Length > 0))
            {
                if (t.Imagem != null) { blocos.Add((t, null, new SizeF(t.Tamanho, t.Tamanho))); continue; }
                var f = new Font(Fonte, t.Tamanho, t.Forte ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
                blocos.Add((t, f, gm.MeasureString(t.Texto.Trim(), f, largura, forma)));
            }
            var bmp = new Bitmap(Math.Clamp((int)Math.Ceiling(blocos.Max(b => b.Tamanho.Width)) + 2, 1, largura + 2), Math.Max(1, (int)Math.Ceiling(blocos.Sum(b => b.Tamanho.Height)) + 2), PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(bmp);
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            float y = 1;
            foreach (var (t, f, tamanho) in blocos)
            {
                if (t.Animado is { } id && animados != null) animados.Add(new(id, new Rectangle(1, (int)y, (int)tamanho.Width, (int)tamanho.Height)));
                else if (t.Imagem != null) g.DrawImage(t.Imagem, new RectangleF(1, y, tamanho.Width, tamanho.Height));
                else
                {
                    using var pincel = new SolidBrush(t.Cor);
                    g.DrawString(t.Texto.Trim(), f!, pincel, new RectangleF(1, y, largura, tamanho.Height + 1), forma);
                }
                y += tamanho.Height;
            }
            return bmp;
        }
        finally { foreach (var b in blocos) b.F?.Dispose(); }
    }
}

/// <summary>Um bitmap de 32 bits com alfa que o GDI, o Direct2D e o GDI+ enxergam ao mesmo tempo (seção DIB num DC de memória).</summary>
internal sealed class TelaDeMemoria : IDisposable
{
    readonly IntPtr _bits, _dib, _antes;
    bool _solta;
    public IntPtr Dc { get; }
    public Size Tamanho { get; }

    public TelaDeMemoria(Size tamanho)
    {
        Tamanho = tamanho;
        Dc = CreateCompatibleDC(IntPtr.Zero);
        var cabecalho = new Cabecalho { Tamanho = Marshal.SizeOf<Cabecalho>(), Largura = tamanho.Width, Altura = -tamanho.Height /* de cima para baixo */, Planos = 1, Bits = 32 };
        _dib = Dc == IntPtr.Zero ? IntPtr.Zero : CreateDIBSection(Dc, ref cabecalho, 0, out _bits, IntPtr.Zero, 0);
        if (_dib == IntPtr.Zero)
        {
            if (Dc != IntPtr.Zero) DeleteDC(Dc);
            throw new ExternalException("sem memória para o desenho");
        }
        _antes = SelectObject(Dc, _dib);
    }

    /// <summary>O mesmo desenho, visto pelo GDI+. Vale enquanto esta tela existir.</summary>
    public Bitmap Imagem() => new(Tamanho.Width, Tamanho.Height, Tamanho.Width * 4, PixelFormat.Format32bppPArgb, _bits);

    /// <summary>Um bitmap só dele. Nada de <c>Bitmap.Clone</c>: no mesmo formato ele continua lendo a memória daqui, e o app caiu (violação de acesso) quando ela foi solta.</summary>
    public Bitmap Copiar()
    {
        GdiFlush(); // o GDI pode ainda ter o desenho na fila
        var copia = new Bitmap(Tamanho.Width, Tamanho.Height, PixelFormat.Format32bppPArgb);
        var d = copia.LockBits(new Rectangle(Point.Empty, Tamanho), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            var linha = new byte[Tamanho.Width * 4];
            for (int y = 0; y < Tamanho.Height; y++) { Marshal.Copy(_bits + y * linha.Length, linha, 0, linha.Length); Marshal.Copy(linha, 0, d.Scan0 + y * d.Stride, linha.Length); }
        }
        finally { copia.UnlockBits(d); }
        return copia;
    }

    public void Dispose()
    {
        if (_solta) return;
        _solta = true;
        SelectObject(Dc, _antes);
        DeleteObject(_dib);
        DeleteDC(Dc);
    }

    [StructLayout(LayoutKind.Sequential)] struct Cabecalho { public int Tamanho, Largura, Altura; public short Planos, Bits; public int Compressao, Bytes, PpmX, PpmY, Usadas, Importantes; }
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref Cabecalho cabecalho, uint uso, out IntPtr bits, IntPtr secao, uint deslocamento);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr objeto);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr objeto);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
}

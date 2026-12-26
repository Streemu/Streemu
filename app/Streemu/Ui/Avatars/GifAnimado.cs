namespace Streemu.Ui.Avatars;

/// <summary>
/// Grava um GIF animado (o Windows não grava um com os tempos certos sem dependência) e confere a estrutura de um GIF pronto, como o servidor faz (spec 058, seção 2).
/// Uma paleta só para a animação (corte pela mediana) e quadros inteiros; simples, e basta para foto de perfil.
/// Uso: <c>var bytes = GifAnimado.Gravar(quadrosArgb, temposMs, lado, maxBytes);</c>
/// </summary>
public static class GifAnimado
{
    const int Transparente = 255;

    /// <summary>Os bytes até o fim do GIF (o que sobrar depois sai), ou nulo se a estrutura não fecha ou um quadro é maior que a tela declarada.</summary>
    public static byte[]? Conferir(byte[] b, out int largura, out int altura, out int quadros)
    {
        largura = altura = quadros = 0;
        if (b.Length < 14 || b[0] != 'G' || b[1] != 'I' || b[2] != 'F') return null;
        largura = U16(b, 6); altura = U16(b, 8);
        int i = 13 + ((b[10] & 0x80) != 0 ? 3 * (2 << (b[10] & 7)) : 0);
        if (i > b.Length) return null;
        // só passam o cabeçalho, o controle de quadro, a repetição, as imagens e o fim (as regras do relay/imagem.js): comentário e XMP ficam para trás
        using var limpo = new MemoryStream();
        limpo.Write(b, 0, i);
        while (i < b.Length)
        {
            if (b[i] == 0x3B)
            {
                if (quadros == 0) return null;
                limpo.WriteByte(0x3B);
                return limpo.ToArray();
            }
            int inicio = i;
            if (b[i] == 0x21)
            {
                i = FimDosBlocos(b, i + 2);
                if (i < 0) return null;
                if (b[inicio + 1] == 0xF9) { if (b[inicio + 2] != 4 || i != inicio + 8) return null; limpo.Write(b, inicio, i - inicio); }
                else if (b[inicio + 1] == 0xFF && i >= inicio + 19 && b[inicio + 2] == 11 && b.AsSpan(inicio + 3, 11) is var app
                         && (app.SequenceEqual("NETSCAPE2.0"u8) || app.SequenceEqual("ANIMEXTS1.0"u8)) && b[inicio + 14] == 3 && b[inicio + 15] == 1)
                {
                    limpo.Write(b, inicio, 18);
                    limpo.WriteByte(0);
                }
            }
            else if (b[i] == 0x2C && i + 10 <= b.Length)
            {
                int x = U16(b, i + 1), y = U16(b, i + 3), w = U16(b, i + 5), h = U16(b, i + 7);
                if (w == 0 || h == 0 || x + w > largura || y + h > altura) return null;
                i = FimDosBlocos(b, i + 10 + ((b[i + 9] & 0x80) != 0 ? 3 * (2 << (b[i + 9] & 7)) : 0) + 1);
                if (i < 0) return null;
                limpo.Write(b, inicio, i - inicio);
                quadros++;
            }
            else return null;
        }
        return null;
    }

    static int U16(byte[] b, int i) => b[i] | (b[i + 1] << 8);

    static int FimDosBlocos(byte[] b, int i)
    {
        while (i >= 0 && i < b.Length)
        {
            int n = b[i];
            i += 1 + n;
            if (n == 0) return i;
        }
        return -1;
    }

    /// <summary>Os quadros são <paramref name="lado"/> x <paramref name="lado"/> em ARGB. Devolve nulo se passar de <paramref name="maxBytes"/> (quem chama reduz e tenta de novo).</summary>
    public static byte[]? Gravar(IReadOnlyList<int[]> quadros, IReadOnlyList<int> temposMs, int lado, long maxBytes)
    {
        var (paleta, mapa) = Paleta(quadros);
        bool transparente = quadros.Any(q => q.Any(p => (uint)p >> 24 < 128));
        using var s = new MemoryStream();
        s.Write("GIF89a"u8);
        Curto(s, lado); Curto(s, lado);
        s.WriteByte(0xF7); s.WriteByte(0); s.WriteByte(0); // tabela global de 256 cores
        s.Write(paleta);
        s.Write([0x21, 0xFF, 11]); s.Write("NETSCAPE2.0"u8); s.Write([3, 1, 0, 0, 0]); // repete para sempre
        var indices = new byte[lado * lado];
        for (int q = 0; q < quadros.Count; q++)
        {
            var origem = quadros[q];
            for (int i = 0; i < indices.Length; i++) indices[i] = (uint)origem[i] >> 24 < 128 ? (byte)Transparente : mapa[Chave(origem[i])];
            // com transparência cada quadro limpa o anterior; sem, o próximo cobre tudo
            s.Write([0x21, 0xF9, 4, (byte)(transparente ? 0x09 : 0x04)]);
            Curto(s, Math.Clamp((temposMs[q] + 5) / 10, 2, ushort.MaxValue));
            s.WriteByte(Transparente); s.WriteByte(0);
            s.WriteByte(0x2C); Curto(s, 0); Curto(s, 0); Curto(s, lado); Curto(s, lado); s.WriteByte(0);
            Lzw(s, indices);
            if (s.Length >= maxBytes) return null;
        }
        s.WriteByte(0x3B);
        return s.Length <= maxBytes ? s.ToArray() : null;
    }

    static void Curto(Stream s, int v) { s.WriteByte((byte)v); s.WriteByte((byte)(v >> 8)); }

    static int Chave(int argb) => ((argb >> 9) & 0x7C00) | ((argb >> 6) & 0x3E0) | ((argb >> 3) & 0x1F); // 5 bits por canal

    /// <summary>Até 255 cores (a última posição é a transparente) e o mapa "cor de 15 bits" -> índice.</summary>
    static (byte[] Paleta, byte[] Mapa) Paleta(IReadOnlyList<int[]> quadros)
    {
        var conta = new int[32768];
        foreach (var q in quadros)
            foreach (int p in q)
                if ((uint)p >> 24 >= 128) conta[Chave(p)]++;
        var cores = new List<int>();
        for (int c = 0; c < conta.Length; c++) if (conta[c] > 0) cores.Add(c);
        if (cores.Count == 0) cores.Add(0);
        var caixas = new List<List<int>> { cores };
        static int Canal(int cor, int canal) => (cor >> (10 - 5 * canal)) & 31;
        while (caixas.Count < 255)
        {
            int melhor = -1, eixo = 0; long peso = 0;
            for (int i = 0; i < caixas.Count; i++)
            {
                if (caixas[i].Count < 2) continue;
                long total = 0; foreach (int c in caixas[i]) total += conta[c];
                for (int canal = 0; canal < 3; canal++)
                {
                    int min = 31, max = 0;
                    foreach (int c in caixas[i]) { int v = Canal(c, canal); if (v < min) min = v; if (v > max) max = v; }
                    long p = total * (max - min);
                    if (p > peso) { peso = p; melhor = i; eixo = canal; }
                }
            }
            if (melhor < 0) break;
            var caixa = caixas[melhor];
            caixa.Sort((a, b) => Canal(a, eixo).CompareTo(Canal(b, eixo)));
            long meta = 0; foreach (int c in caixa) meta += conta[c];
            long soma = 0; int corte = 1;
            for (; corte < caixa.Count - 1; corte++) { soma += conta[caixa[corte - 1]]; if (soma >= meta / 2) break; }
            caixas.Add(caixa.GetRange(corte, caixa.Count - corte));
            caixas[melhor] = caixa.GetRange(0, corte);
        }
        var paleta = new byte[768];
        var mapa = new byte[32768];
        for (int i = 0; i < caixas.Count; i++)
        {
            long r = 0, g = 0, b = 0, n = 0;
            foreach (int c in caixas[i])
            {
                long w = Math.Max(1, conta[c]);
                r += Canal(c, 0) * w; g += Canal(c, 1) * w; b += Canal(c, 2) * w; n += w;
                mapa[c] = (byte)i;
            }
            paleta[i * 3] = (byte)(r * 255 / (n * 31)); paleta[i * 3 + 1] = (byte)(g * 255 / (n * 31)); paleta[i * 3 + 2] = (byte)(b * 255 / (n * 31));
        }
        return (paleta, mapa);
    }

    /// <summary>LZW do GIF (códigos de 9 a 12 bits, sub-blocos de até 255 bytes).</summary>
    static void Lzw(Stream saida, byte[] dados)
    {
        const int Limpar = 256, Fim = 257;
        saida.WriteByte(8);
        var bloco = new byte[255];
        int usados = 0, bits = 0, acumulado = 0, tamanho = 9, proximo = 258;
        var tabela = new Dictionary<int, int>(5000);
        void Byte(int b)
        {
            bloco[usados++] = (byte)b;
            if (usados < 255) return;
            saida.WriteByte(255); saida.Write(bloco); usados = 0;
        }
        void Codigo(int c)
        {
            acumulado |= c << bits; bits += tamanho;
            while (bits >= 8) { Byte(acumulado & 0xFF); acumulado >>= 8; bits -= 8; }
        }
        Codigo(Limpar);
        int atual = dados[0];
        for (int i = 1; i < dados.Length; i++)
        {
            int chave = (atual << 8) | dados[i];
            if (tabela.TryGetValue(chave, out var existe)) { atual = existe; continue; }
            Codigo(atual);
            if (proximo == 4096) { Codigo(Limpar); tabela.Clear(); tamanho = 9; proximo = 258; }
            else
            {
                if (proximo == 1 << tamanho) tamanho++;
                tabela[chave] = proximo++;
            }
            atual = dados[i];
        }
        Codigo(atual);
        Codigo(Fim);
        if (bits > 0) Byte(acumulado & 0xFF);
        if (usados > 0) { saida.WriteByte((byte)usados); saida.Write(bloco, 0, usados); }
        saida.WriteByte(0);
    }
}

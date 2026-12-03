using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Streemu.Ui.Insignias.Pacotes;

/// <summary>
/// Um pacote de insígnia (<c>.pack</c>) aberto na memória (spec 043, 4 e 13.3). Layout: <c>"SMP1"</c>, um uint32 little-endian com o tamanho N do índice, o índice JSON UTF-8
/// <c>{"arquivos":[{"nome","pos","tam"}]}</c> e a área de dados; <c>pos</c> é contado a partir do começo da área de dados. Puro: nenhuma leitura de disco aqui.
/// Quem abre já conferiu o SHA-256 do arquivo inteiro contra o catálogo assinado (é o nome do pacote); este leitor confere o formato e que nenhum arquivo sai da área de dados,
/// para um pacote torto nunca virar leitura fora dos limites.
/// </summary>
internal sealed partial class PacoteDeInsignia
{
    /// <summary>O maior pacote aceito, em bytes (spec 043, 11): o app recusa maior mesmo que o catálogo diga outra coisa.</summary>
    public const int Limite = 4 * 1024 * 1024;
    public const string Marca = "SMP1";

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{0,63}$")] private static partial Regex NomeDeArquivo();

    readonly byte[] _bytes;
    readonly int _inicio;
    readonly Dictionary<string, (int Pos, int Tam)> _arquivos;

    PacoteDeInsignia(byte[] bytes, int inicio, Dictionary<string, (int, int)> arquivos) { _bytes = bytes; _inicio = inicio; _arquivos = arquivos; }

    /// <summary>O tamanho do pacote inteiro, em bytes (conta no limite de memória da fonte).</summary>
    public int Tamanho => _bytes.Length;

    public IEnumerable<string> Nomes => _arquivos.Keys;

    /// <summary>
    /// Nome que o app serve à página: só letras minúsculas, números, ponto, hífen e sublinhado (até 64), começando por letra ou número, e nunca com <c>..</c>. O nome vem da página
    /// (WebView2), então é conferido na entrada e não só no índice.
    /// </summary>
    public static bool NomeValido(string? nome) => !string.IsNullOrEmpty(nome) && NomeDeArquivo().IsMatch(nome) && !nome.Contains("..", StringComparison.Ordinal);

    /// <summary>O SHA-256 dos bytes em hexadecimal minúsculo: o nome do pacote no cache e no catálogo.</summary>
    public static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>Abre o pacote. Nulo (com o motivo para o log) em qualquer defeito: maior que 4 MB, marca errada, índice fora dos limites, nome torto ou repetido, arquivo fora da área de dados.</summary>
    public static PacoteDeInsignia? Ler(byte[]? bytes, out string? motivo)
    {
        motivo = null;
        if (bytes == null || bytes.Length < 8) { motivo = "pacote vazio ou curto demais"; return null; }
        if (bytes.Length > Limite) { motivo = "pacote maior que o limite de 4 MB"; return null; }
        if (Encoding.ASCII.GetString(bytes, 0, 4) != Marca) { motivo = "marca de pacote desconhecida"; return null; }
        long n = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4, 4));
        if (n == 0 || 8 + n > bytes.Length) { motivo = "índice do pacote fora dos limites"; return null; }
        int inicio = (int)(8 + n);
        long area = bytes.Length - inicio;
        var arquivos = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
        try
        {
            using var doc = JsonDocument.Parse(new ReadOnlyMemory<byte>(bytes, 8, (int)n));
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("arquivos", out var lista) || lista.ValueKind != JsonValueKind.Array || lista.GetArrayLength() == 0)
            { motivo = "índice do pacote sem arquivos"; return null; }
            foreach (var a in lista.EnumerateArray())
            {
                if (a.ValueKind != JsonValueKind.Object
                    || !a.TryGetProperty("nome", out var nome) || nome.ValueKind != JsonValueKind.String
                    || !a.TryGetProperty("pos", out var p) || !p.TryGetInt64(out var pos)
                    || !a.TryGetProperty("tam", out var t) || !t.TryGetInt64(out var tam))
                { motivo = "entrada do índice torta"; return null; }
                var nomeTexto = nome.GetString();
                if (!NomeValido(nomeTexto) || arquivos.ContainsKey(nomeTexto!)) { motivo = "nome de arquivo inválido ou repetido no índice"; return null; }
                if (pos < 0 || tam < 0 || pos + tam > area) { motivo = $"arquivo fora da área de dados: {nomeTexto}"; return null; }
                arquivos[nomeTexto!] = ((int)pos, (int)tam);
            }
        }
        catch (JsonException) { motivo = "índice do pacote não é JSON"; return null; }
        return new PacoteDeInsignia(bytes, inicio, arquivos);
    }

    /// <summary>Uma cópia dos bytes do arquivo (a página recebe um fluxo próprio, e o pacote em memória nunca é alterado por quem lê), ou nulo se o nome é inválido ou não está no pacote.</summary>
    public byte[]? Arquivo(string? nome)
    {
        if (!NomeValido(nome) || !_arquivos.TryGetValue(nome!, out var a)) return null;
        return _bytes.AsSpan(_inicio + a.Pos, a.Tam).ToArray();
    }
}

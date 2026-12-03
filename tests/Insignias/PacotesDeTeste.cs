using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Streemu.Util;
using Streemu.Ui.Insignias.Pacotes;

/// <summary>
/// Ferramentas dos testes dos pacotes de insígnias (spec 043, passo 2): monta um <c>.pack</c> no mesmo layout do servidor (<c>insignias-pacotes/pacote.js</c>), gera um par de chaves de TESTE, assina um
/// catálogo como o servidor assina (ECDSA P-256, SHA-256, IEEE P1363, prefixo) e, com <c>--gerar-pacote-teste &lt;pasta&gt;</c>, grava uma pasta <c>catalogo.json</c> + <c>pacotes/&lt;sha&gt;.pack</c> da Mumu brilhante
/// para o app ler no lugar da rede (<c>STREEMU_TEST_INSIGNIAS_PACOTES</c>). A chave privada de teste nunca é gravada: só a pública vai ao disco (<c>chave-publica.txt</c>).
/// </summary>
internal static class PacotesDeTeste
{
    public static byte[] MontarPacote(params (string Nome, byte[] Bytes)[] arquivos)
    {
        var ordenados = arquivos.OrderBy(a => a.Nome, StringComparer.Ordinal).ToArray();
        int pos = 0;
        var indice = new JsonArray();
        foreach (var a in ordenados) { indice.Add(new JsonObject { ["nome"] = a.Nome, ["pos"] = pos, ["tam"] = a.Bytes.Length }); pos += a.Bytes.Length; }
        var json = Encoding.UTF8.GetBytes(new JsonObject { ["arquivos"] = indice }.ToJsonString());
        var saida = new byte[8 + json.Length + pos];
        Encoding.ASCII.GetBytes("SMP1").CopyTo(saida, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(saida.AsSpan(4), (uint)json.Length);
        json.CopyTo(saida, 8);
        int cursor = 8 + json.Length;
        foreach (var a in ordenados) { a.Bytes.CopyTo(saida, cursor); cursor += a.Bytes.Length; }
        return saida;
    }

    public static (ECDsa Privada, string Publica) NovoPar()
    {
        var chave = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (chave, Convert.ToBase64String(chave.ExportSubjectPublicKeyInfo()));
    }

    static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>O envelope <c>catalogo.json</c> com a <paramref name="carga"/> assinada pela chave de teste.</summary>
    public static string Assinar(string carga, ECDsa privada)
    {
        var assinatura = privada.SignData(Encoding.UTF8.GetBytes(CatalogoAssinado.Prefixo + carga), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return new JsonObject { ["formato"] = 1, ["assinatura"] = Base64Url(assinatura), ["carga"] = carga }.ToJsonString();
    }

    public static JsonObject Entrada(string id, string raridade, byte[]? pacote, string acesso = "livre", string? nome = null) => new()
    {
        ["id"] = id, ["raridade"] = raridade, ["nome"] = nome ?? "Insígnia " + id, ["frase"] = "Frase de " + id, ["acesso"] = acesso, ["especial"] = false, ["dica"] = null,
        ["ganho"] = new JsonObject { ["tipo"] = "campo-que-o-app-ignora" },
        ["pacote"] = new JsonObject { ["sha256"] = pacote == null ? new string('a', 64) : PacoteDeInsignia.Sha256(pacote), ["tamanho"] = pacote?.Length ?? 100 },
        ["miniatura"] = new JsonObject { ["sha256"] = new string('b', 64), ["tamanho"] = 10 },
    };

    public static string Carga(long versao, params JsonObject[] entradas) =>
        new JsonObject { ["formato"] = 1, ["versao"] = versao, ["insignias"] = new JsonArray([.. entradas.Select(e => (JsonNode?)e.DeepClone())]) }.ToJsonString();

    /// <summary><c>--gerar-pacote-teste &lt;pasta&gt; [&lt;pasta da insígnia&gt;]</c>: monta o pacote da Mumu brilhante, assina o catálogo com uma chave nova e imprime <c>CHAVE_PUBLICA=...</c>.</summary>
    public static int Gerar(string[] args)
    {
        if (args.Length < 2) { Console.Error.WriteLine("uso: --gerar-pacote-teste <pasta de saída> [<pasta app/Streemu/Insignias/mumu-shiny>]"); return 2; }
        var saida = Path.GetFullPath(args[1]);
        var origem = args.Length > 2 ? Path.GetFullPath(args[2]) : AcharPastaDaInsignia();
        if (origem == null || !Directory.Exists(origem)) { Console.Error.WriteLine("não achei app/Streemu/Insignias/mumu-shiny (rode da raiz do repositório ou passe a pasta)."); return 2; }
        var arquivos = Directory.GetFiles(origem).Select(f => (Path.GetFileName(f).ToLowerInvariant(), File.ReadAllBytes(f))).ToArray();
        var pacote = MontarPacote(arquivos);
        if (pacote.Length > PacoteDeInsignia.Limite) { Console.Error.WriteLine("a pasta passa de 4 MB."); return 2; }
        var (privada, publica) = NovoPar();
        using (privada)
        {
            var entrada = Entrada("mumu-shiny", "única", pacote, nome: UiBrand.NomeDaInsigniaMumuBrilhante);
            entrada["frase"] = UiBrand.FraseDaInsigniaMumuBrilhante;
            var carga = Carga(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), entrada);
            Directory.CreateDirectory(Path.Combine(saida, "pacotes"));
            File.WriteAllBytes(Path.Combine(saida, "pacotes", PacoteDeInsignia.Sha256(pacote) + ".pack"), pacote);
            File.WriteAllText(Path.Combine(saida, "catalogo.json"), Assinar(carga, privada));
            File.WriteAllText(Path.Combine(saida, "chave-publica.txt"), publica);
        }
        Console.WriteLine($"Pacote de teste gravado em {saida} ({pacote.Length / 1024} KB, {arquivos.Length} arquivos).");
        Console.WriteLine("CHAVE_PUBLICA=" + publica);
        return 0;
    }

    static string? AcharPastaDaInsignia()
    {
        for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "app", "Streemu", "Insignias", "mumu-shiny");
            if (Directory.Exists(p)) return p;
        }
        return null;
    }
}

/// <summary>Um transporte de mentira: devolve o que está em <see cref="Pacotes"/> e anota o que foi pedido.</summary>
sealed class TransporteFalso : ITransporteDePacotes
{
    public Dictionary<string, byte[]> Pacotes = new();
    int _chamadas;
    public int Chamadas => _chamadas;
    public volatile string? UltimoBilhete;
    public volatile bool UltimoDevagar;
    public Task<RespostaDoCatalogo> CatalogoAsync(string? etag, CancellationToken ct) => Task.FromResult(default(RespostaDoCatalogo));
    /// <summary>Resposta forçada (403, 5xx...): quando preenchida, vale no lugar do que está em <see cref="Pacotes"/>.</summary>
    public Func<string, RespostaDoPacote>? Responde;
    public Task<RespostaDoPacote> PacoteAsync(string sha, string? bilhete, bool devagar, Func<bool> continuar, CancellationToken ct)
    {
        Interlocked.Increment(ref _chamadas); UltimoBilhete = bilhete; UltimoDevagar = devagar;
        if (Responde != null) return Task.FromResult(Responde(sha));
        return Task.FromResult(Pacotes.TryGetValue(sha, out var b) ? RespostaDoPacote.Ok(b) : RespostaDoPacote.Desistir);
    }
}

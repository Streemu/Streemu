using System.Text.RegularExpressions;
using Streemu.Util;

namespace Streemu.Ui.Insignias.Pacotes;

/// <summary>
/// O cache de pacotes em disco (spec 043, 5): <c>&lt;pasta&gt;\&lt;sha256&gt;.pack</c>, mais o último <c>catalogo.json</c> conferido (para abrir sem rede). A pasta é injetada: o app usa
/// <c>%LOCALAPPDATA%\Streemu\pacotes-insignias</c> (<see cref="PacotesDeInsignias.PastaDoCache"/>) e os testes uma pasta temporária.
/// Todo método faz disco e/ou hash: só chame de uma thread de fundo, nunca da interface nem do quadro da animação (princípio 5 da spec).
/// Nunca lança por disco cheio, arquivo bloqueado ou pasta sumida: o erro vai ao log e o pacote fica "não está no cache", que é o estado seguro (cai na insígnia embutida).
/// </summary>
internal sealed partial class CacheDePacotes
{
    /// <summary>Limite do cache (spec 043, 11): passou disso, sai o pacote usado há mais tempo.</summary>
    public const long LimitePadrao = 200L * 1024 * 1024;
    const string ArquivoDoCatalogo = "catalogo.json";

    [GeneratedRegex("^[0-9a-f]{64}$")] private static partial Regex ShaValido();

    readonly object _trava = new();

    public CacheDePacotes(string pasta, long limiteTotal = LimitePadrao) { Pasta = pasta; LimiteTotal = limiteTotal; }

    public string Pasta { get; }
    public long LimiteTotal { get; }

    string Caminho(string sha) => Path.Combine(Pasta, sha + ".pack");

    /// <summary>O pacote está no cache (só olha o disco; a conferência do hash é a do <see cref="Ler"/>).</summary>
    public bool Tem(string sha) { lock (_trava) return ShaValido().IsMatch(sha) && File.Exists(Caminho(sha)); }

    /// <summary>
    /// Os bytes do pacote, com o SHA-256 conferido DE NOVO contra o nome (spec 043, 5): disco que muda, arquivo trocado ou cortado nunca passa. Não bate (ou passa de 4 MB): o arquivo é
    /// apagado e o resultado é nulo, o que faz o baixador buscá-lo outra vez. Ler marca o pacote como usado agora (é o que o despejo olha).
    /// </summary>
    public byte[]? Ler(string sha)
    {
        if (!ShaValido().IsMatch(sha)) return null;
        lock (_trava)
        {
            var caminho = Caminho(sha);
            try
            {
                if (!File.Exists(caminho)) return null;
                if (new FileInfo(caminho).Length > PacoteDeInsignia.Limite) { Apagar(caminho, "passa de 4 MB"); return null; }
                var bytes = File.ReadAllBytes(caminho);
                if (PacoteDeInsignia.Sha256(bytes) != sha) { Apagar(caminho, "o hash não bate"); return null; }
                try { File.SetLastWriteTimeUtc(caminho, DateTime.UtcNow); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* só perde a ordem do despejo */ }
                return bytes;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Info($"Pacotes de insígnias: não consegui ler {sha[..8]}… do cache ({e.GetType().Name}).");
                return null;
            }
        }
    }

    /// <summary>
    /// Grava o pacote se o hash dos bytes é <paramref name="sha"/> e ele cabe nos 4 MB (recusa senão), por arquivo temporário + troca, e despeja o que passar do limite, menos
    /// <paramref name="protegidos"/> (a insígnia em uso) e o recém-gravado. Devolve se ficou no cache.
    /// </summary>
    public bool Gravar(string sha, byte[] bytes, IReadOnlyCollection<string>? protegidos = null)
    {
        if (!ShaValido().IsMatch(sha) || bytes.Length == 0 || bytes.Length > PacoteDeInsignia.Limite || PacoteDeInsignia.Sha256(bytes) != sha) return false;
        lock (_trava)
        {
            try
            {
                Directory.CreateDirectory(Pasta);
                var tmp = Caminho(sha) + ".tmp";
                File.WriteAllBytes(tmp, bytes);
                File.Move(tmp, Caminho(sha), overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Info($"Pacotes de insígnias: não consegui gravar {sha[..8]}… no cache ({e.GetType().Name}).");
                return false;
            }
            Despejar(sha, protegidos);
            return true;
        }
    }

    /// <summary>Apaga os pacotes menos usados até o total caber em <see cref="LimiteTotal"/>. Nunca apaga <paramref name="manter"/> nem os <paramref name="protegidos"/>. Devolve quantos apagou.</summary>
    public int Despejar(string? manter = null, IReadOnlyCollection<string>? protegidos = null)
    {
        lock (_trava)
        {
            try
            {
                if (!Directory.Exists(Pasta)) return 0;
                var arquivos = new DirectoryInfo(Pasta).GetFiles("*.pack").OrderBy(f => f.LastWriteTimeUtc).ThenBy(f => f.Name, StringComparer.Ordinal).ToList();
                long total = arquivos.Sum(f => f.Length);
                int apagados = 0;
                foreach (var f in arquivos)
                {
                    if (total <= LimiteTotal) break;
                    var sha = Path.GetFileNameWithoutExtension(f.Name);
                    if (sha == manter || protegidos?.Contains(sha) == true) continue;
                    long tamanho = f.Length; // antes do Delete: depois dele o FileInfo já não acha o arquivo e o Length lança
                    try { f.Delete(); total -= tamanho; apagados++; Log.Info($"Pacotes de insígnias: cache cheio, saiu {sha[..Math.Min(8, sha.Length)]}…."); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* em uso: fica para a próxima */ }
                }
                return apagados;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
        }
    }

    /// <summary>Os hashes dos pacotes que estão no cache (só os nomes; sem conferir o conteúdo).</summary>
    public IReadOnlyList<string> Hashes()
    {
        lock (_trava)
        {
            try { return Directory.Exists(Pasta) ? [.. new DirectoryInfo(Pasta).GetFiles("*.pack").Select(f => Path.GetFileNameWithoutExtension(f.Name)).Where(s => ShaValido().IsMatch(s))] : []; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
        }
    }

    /// <summary>O último catálogo (envelope) guardado, ou nulo. Quem lê confere a assinatura de novo: o arquivo é do disco, não é de confiança por estar aqui.</summary>
    public string? LerCatalogo()
    {
        lock (_trava)
        {
            try { var c = Path.Combine(Pasta, ArquivoDoCatalogo); return File.Exists(c) ? File.ReadAllText(c) : null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        }
    }

    /// <summary>Apaga a cópia do catálogo (a versão aceita fica: ela é o que barra um catálogo velho). Para a cópia do disco que a chave embutida não confere.</summary>
    public void ApagarCatalogo()
    {
        lock (_trava)
        {
            try { var c = Path.Combine(Pasta, ArquivoDoCatalogo); if (File.Exists(c)) File.Delete(c); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info($"Pacotes de insígnias: não consegui apagar o catálogo guardado ({e.GetType().Name})."); }
        }
    }

    public void GravarCatalogo(string envelope)
    {
        lock (_trava)
        {
            try
            {
                Directory.CreateDirectory(Pasta);
                var tmp = Path.Combine(Pasta, ArquivoDoCatalogo + ".tmp");
                File.WriteAllText(tmp, envelope);
                File.Move(tmp, Path.Combine(Pasta, ArquivoDoCatalogo), overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info($"Pacotes de insígnias: não consegui guardar o catálogo ({e.GetType().Name})."); }
        }
    }

    /// <summary>
    /// A maior <c>versao</c> de catálogo já aceita, guardada em <c>catalogo-versao</c> à parte da cópia do catálogo: sem isto, apagar ou estragar a cópia deixaria um catálogo antigo (ainda com
    /// assinatura válida) voltar. 0 se não há registro.
    /// </summary>
    public long LerVersaoAceita()
    {
        lock (_trava)
        {
            try { var c = Path.Combine(Pasta, "catalogo-versao"); return File.Exists(c) && long.TryParse(File.ReadAllText(c).Trim(), out var v) && v > 0 ? v : 0; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
        }
    }

    public void GravarVersaoAceita(long versao)
    {
        lock (_trava)
        {
            try { Directory.CreateDirectory(Pasta); File.WriteAllText(Path.Combine(Pasta, "catalogo-versao"), versao.ToString()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info($"Pacotes de insígnias: não consegui guardar a versão do catálogo ({e.GetType().Name})."); }
        }
    }

    static void Apagar(string caminho, string porque)
    {
        try { File.Delete(caminho); Log.Info($"Pacotes de insígnias: apaguei {Path.GetFileName(caminho)[..8]}… do cache ({porque}); vai ser baixado de novo."); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* na próxima leitura tenta de novo */ }
    }
}

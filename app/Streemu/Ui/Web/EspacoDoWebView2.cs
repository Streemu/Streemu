using System.Globalization;
using Streemu.Util;

namespace Streemu.Ui.Web;

/// <summary>O que falta para instalar: a unidade (<c>C:</c>), o que há e o que precisa, em bytes.</summary>
internal sealed record FaltaDeEspaco(string Unidade, long Livre, long Precisa);

/// <summary>
/// O disco antes de baixar o WebView2 (spec 053, 4.14). Faltando espaço, apaga só as sobras do próprio Streemu que não estão em uso (instaladores antigos do WebView2 e pastas de preparo de atualização) e
/// mede de novo. Nunca o Temp em si nem arquivo de outro programa, e sem seguir link ou junção.
/// </summary>
internal sealed class EspacoDoWebView2
{
    /// <summary>
    /// 1,2 GB na unidade do Windows quando não há Edge no PC. Medido numa VM (2026-12-30) com tudo do Edge apagado e administrador: com 1000 MB livres saiu 0; com 700 MB e com 400 MB falhou com
    /// 0x80040902 e nada ficou instalado. Com folga o pico chega a 1786 MB e ficam 828 MB ocupados.
    /// </summary>
    public const long MinimoNoWindows = 1229L << 20;
    /// <summary>Com o Edge instalado o runtime aproveita os arquivos dele (pico medido de 30 MB): 300 MB bastam, e se não bastar a falha do instalador diz.</summary>
    public const long MinimoComEdge = 300L << 20;
    /// <summary>Temp em outra unidade, sem o Edge: só o download e o que o instalador abre ali.</summary>
    public const long MinimoNoTemp = 500L << 20;
    /// <summary>Pasta de preparo mais nova que isto pode ser de uma atualização em andamento em outro processo (o instalador roda <c>--atualizar</c>).</summary>
    public static readonly TimeSpan IdadeDaSobra = TimeSpan.FromHours(1);

    readonly Func<string, long?> _livre;
    readonly string _windows, _temp, _atualizacao;
    readonly Func<string?> _preparoEmCurso;
    readonly Func<bool> _temEdge;
    readonly Func<DateTime> _agoraUtc;

    /// <param name="livre">O espaço livre da unidade de um caminho; nulo = não deu para medir (segue).</param>
    /// <param name="pastaDoWindows">Qualquer caminho na unidade do Windows.</param>
    /// <param name="temp">A pasta Temp, onde o instalador é baixado.</param>
    /// <param name="pastaDaAtualizacao">A do <see cref="Updater"/>.</param>
    /// <param name="preparoEmCurso">A pasta de preparo que este processo está usando agora, se houver.</param>
    /// <param name="temEdge">Há um <c>msedge.exe</c> do Edge do PC?</param>
    public EspacoDoWebView2(Func<string, long?> livre, string pastaDoWindows, string temp, string pastaDaAtualizacao, Func<string?> preparoEmCurso, Func<bool> temEdge, Func<DateTime>? agoraUtc = null)
    {
        (_livre, _windows, _temp, _atualizacao, _preparoEmCurso, _temEdge) = (livre, pastaDoWindows, temp, pastaDaAtualizacao, preparoEmCurso, temEdge);
        _agoraUtc = agoraUtc ?? (() => DateTime.UtcNow);
    }

    public static EspacoDoWebView2 DeVerdade() =>
        new(Livre, Environment.SystemDirectory, Path.GetTempPath(), Updater.Folder, () => Updater.PreparoEmCurso,
            () => File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe")));

    static long? Livre(string caminho)
    {
        try { return new DriveInfo(Path.GetPathRoot(caminho)!).AvailableFreeSpace; }
        catch (Exception) { return null; }
    }

    public FaltaDeEspaco? Falta()
    {
        var windows = Raiz(_windows);
        var temp = Raiz(_temp);
        bool edge = TemEdge();
        long noWindows = edge ? MinimoComEdge : MinimoNoWindows, noTemporario = edge ? MinimoComEdge : MinimoNoTemp;
        if (Medir(_windows) is { } livre && livre < noWindows) return new(windows, livre, noWindows);
        if (!temp.Equals(windows, StringComparison.OrdinalIgnoreCase) && Medir(_temp) is { } livreNoTemp && livreNoTemp < noTemporario) return new(temp, livreNoTemp, noTemporario);
        return null;
    }

    /// <summary>O instalador falhou por falta de espaço (0x80040902): a unidade do Windows está abaixo do que ele precisa sem a ajuda do Edge?</summary>
    public FaltaDeEspaco? FaltaDoInstalador() =>
        Medir(_windows) is { } livre && livre < MinimoNoWindows ? new(Raiz(_windows), livre, MinimoNoWindows) : null;

    bool TemEdge()
    {
        try { return _temEdge(); }
        catch (Exception) { return false; }
    }

    static string Raiz(string caminho) => (Path.GetPathRoot(caminho) ?? "").TrimEnd('\\');

    long? Medir(string caminho)
    {
        try { return _livre(caminho); }
        catch (Exception) { return null; }
    }

    public void LimparSobras()
    {
        foreach (var pasta in Pastas(_temp, InstaladorDoWebView2.PrefixoDaPasta + "*")) Apagar(pasta); // o exe de um instalador rodando está travado: fica
        var emCurso = _preparoEmCurso();
        foreach (var pasta in Pastas(_atualizacao, Updater.PrefixoDoPreparo + "*"))
        {
            if (emCurso != null && Path.GetFullPath(pasta).Equals(Path.GetFullPath(emCurso), StringComparison.OrdinalIgnoreCase)) continue;
            try { if (_agoraUtc() - Directory.GetLastWriteTimeUtc(pasta) < IdadeDaSobra) continue; }
            catch (Exception) { continue; }
            Apagar(pasta);
        }
    }

    static string[] Pastas(string onde, string padrao)
    {
        try { return Directory.Exists(onde) ? Directory.GetDirectories(onde, padrao) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Apaga uma pasta do Streemu sem seguir link ou junção: nem a própria pasta, se for um, nem os de dentro (o .NET remove o link e não entra).</summary>
    public static void Apagar(string pasta)
    {
        try
        {
            if (!Directory.Exists(pasta) || (File.GetAttributes(pasta) & FileAttributes.ReparsePoint) != 0) return;
            Directory.Delete(pasta, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* em uso: a próxima tentativa apaga */ }
    }

    static readonly CultureInfo Portugues = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Arredonda para baixo: "há 1,5 GB, precisa de 1,5 GB" não diria nada.</summary>
    public static string Tamanho(long bytes) => bytes >= 1L << 30
        ? (Math.Floor(bytes * 10.0 / (1L << 30)) / 10).ToString("0.#", Portugues) + " GB"
        : (bytes >> 20).ToString(Portugues) + " MB";
}

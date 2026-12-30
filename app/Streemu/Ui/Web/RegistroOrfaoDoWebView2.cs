using Microsoft.Win32;

namespace Streemu.Ui.Web;

/// <summary>Onde a chave do WebView2 no registro está: as duas visões do HKLM (32 e 64 bits) e o HKCU.</summary>
[Flags]
internal enum ChaveDoWebView2 { Nenhuma = 0, Maquina32 = 1, Maquina64 = 2, Usuario = 4, Maquina = Maquina32 | Maquina64 }

/// <summary>Os dois valores da chave que o diagnóstico lê; nulo = a chave não tem o valor.</summary>
internal sealed record ChaveLida(string? Pv, string? Location);

/// <summary>
/// O registro que sobra quando os arquivos do WebView2 somem (ferramenta que tira o Edge; spec 053, 4.14): a chave do EdgeUpdate continua dizendo que há uma versão, o app não acha o runtime e o instalador da
/// Microsoft, sem administrador, se recusa a instalar ("already installed", 0x80040828). Só lê: nada do registro é apagado nem alterado. Qualquer dúvida ou erro de leitura vale "não é órfã".
/// Serve para o texto do cartão, para ir direto à instalação com administrador e para oferecer o conserto de novo.
/// </summary>
internal sealed class RegistroOrfaoDoWebView2
{
    public const string Identificador = "{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
    /// <summary>A chave, igual nas três raízes.</summary>
    public const string Chave = @"SOFTWARE\Microsoft\EdgeUpdate\Clients\" + Identificador;
    public const string Executavel = "msedgewebview2.exe";

    static readonly ChaveDoWebView2[] Todas = [ChaveDoWebView2.Maquina32, ChaveDoWebView2.Maquina64, ChaveDoWebView2.Usuario];

    readonly Func<ChaveDoWebView2, ChaveLida?> _ler;
    readonly Func<bool> _detectar;
    readonly Func<string, bool> _existe;
    readonly Func<string, IEnumerable<string>> _subpastas;
    readonly IReadOnlyList<string> _pastasPadrao;
    volatile int _conhecido = -1;

    /// <param name="ler">A chave numa raiz; nulo = não existe; lança = não deu para ler.</param>
    /// <param name="detectar">O app acha o runtime?</param>
    /// <param name="existe">O arquivo existe? Lança se não der para saber.</param>
    /// <param name="subpastas">As pastas dentro de uma pasta (nenhuma se ela não existe); lança se não der para saber.</param>
    /// <param name="pastasPadrao">As <c>...\Microsoft\EdgeWebView\Application</c> do PC e do usuário.</param>
    public RegistroOrfaoDoWebView2(Func<ChaveDoWebView2, ChaveLida?> ler, Func<bool> detectar, Func<string, bool> existe, Func<string, IEnumerable<string>> subpastas, IReadOnlyList<string> pastasPadrao)
    {
        (_ler, _detectar, _existe, _subpastas, _pastasPadrao) = (ler, detectar, existe, subpastas, pastasPadrao);
    }

    /// <summary>O registro deste PC. Com o runtime "fingido" ausente (<c>STREEMU_TEST_SEM_WEBVIEW2=1</c>) não há órfã e o registro nem é lido.</summary>
    public static RegistroOrfaoDoWebView2 DoApp { get; } = new(LerDeVerdade,
        () => AmbienteWeb.FingeQueFalta || AmbienteWeb.Perguntar() != RuntimeDoPc.Falta, // sem resposta é dúvida: não conta como sumido
        ExisteDeVerdade, SubpastasDeVerdade,
        new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData }
            .Select(p => Environment.GetFolderPath(p) is { Length: > 0 } raiz ? Path.Combine(raiz, "Microsoft", "EdgeWebView", "Application") : "").ToArray());

    /// <summary>O diagnóstico lido uma vez e guardado (o tique de 1 s pergunta por ele): relê só depois de <see cref="Esquecer"/>.</summary>
    public ChaveDoWebView2 Conhecido()
    {
        int visto = _conhecido;
        if (visto < 0) _conhecido = visto = (int)Diagnosticar();
        return (ChaveDoWebView2)visto;
    }

    public void Esquecer() => _conhecido = -1;

    /// <summary>
    /// Lê agora. Uma raiz tem chave órfã só se TODAS valem: o app não acha o runtime, <c>pv</c> é uma versão diferente de 0.0.0.0 e o <c>msedgewebview2.exe</c> não está em lugar nenhum esperado (o
    /// <c>location\pv</c> da chave e as pastas padrão, em qualquer versão).
    /// </summary>
    public ChaveDoWebView2 Diagnosticar()
    {
        try
        {
            if (_detectar()) return ChaveDoWebView2.Nenhuma;
            var achadas = ChaveDoWebView2.Nenhuma;
            var esperados = new List<string>();
            foreach (var onde in Todas)
            {
                if (_ler(onde) is not { Pv: { Length: > 0 } pv } chave || pv == "0.0.0.0") continue;
                if (!Version.TryParse(pv, out _)) return ChaveDoWebView2.Nenhuma; // um pv que não é versão: não entendi
                if (chave.Location is { Length: > 0 } local)
                {
                    if (!Path.IsPathFullyQualified(local)) return ChaveDoWebView2.Nenhuma;
                    esperados.Add(Path.Combine(local, pv, Executavel));
                }
                achadas |= onde;
            }
            if (achadas == ChaveDoWebView2.Nenhuma || esperados.Any(_existe)) return ChaveDoWebView2.Nenhuma;
            foreach (var raiz in _pastasPadrao)
            {
                if (!Path.IsPathFullyQualified(raiz)) return ChaveDoWebView2.Nenhuma;
                if (_subpastas(raiz).Any(versao => _existe(Path.Combine(versao, Executavel)))) return ChaveDoWebView2.Nenhuma;
            }
            return achadas;
        }
        catch (Exception) { return ChaveDoWebView2.Nenhuma; }
    }

    static ChaveLida? LerDeVerdade(ChaveDoWebView2 onde)
    {
        var (raiz, visao) = onde switch
        {
            ChaveDoWebView2.Maquina32 => (RegistryHive.LocalMachine, RegistryView.Registry32),
            ChaveDoWebView2.Maquina64 => (RegistryHive.LocalMachine, RegistryView.Registry64),
            ChaveDoWebView2.Usuario => (RegistryHive.CurrentUser, RegistryView.Default),
            _ => throw new ArgumentOutOfRangeException(nameof(onde)),
        };
        using var base_ = RegistryKey.OpenBaseKey(raiz, visao);
        using var chave = base_.OpenSubKey(Chave); // só leitura
        if (chave == null) return null;
        return new(Texto(chave, "pv"), Texto(chave, "location"));
    }

    static string? Texto(RegistryKey chave, string nome) => chave.GetValue(nome) switch
    {
        null => null,
        string s => s,
        _ => throw new InvalidDataException("tipo inesperado no registro"),
    };

    /// <summary>Diferente do <c>File.Exists</c>: "não consegui olhar" lança, em vez de virar "não existe".</summary>
    static bool ExisteDeVerdade(string caminho)
    {
        try { File.GetAttributes(caminho); return true; }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return false; }
    }

    static IEnumerable<string> SubpastasDeVerdade(string pasta)
    {
        try { return Directory.GetDirectories(pasta); }
        catch (DirectoryNotFoundException) { return []; }
    }
}

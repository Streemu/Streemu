using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace Streemu.Ui.Web;

/// <summary>
/// Confere que um executável baixado é mesmo da Microsoft antes de o app o executar (spec 053, 4.10): assinatura válida pelo Windows (WinVerifyTrust), signatário
/// <c>O=Microsoft Corporation</c> e cadeia terminando numa raiz da Microsoft (um certificado "Microsoft Corporation" emitido por outra autoridade não passa).
/// Quem chama mantém o arquivo aberto (<see cref="FileShare.Read"/>) desde antes da conferência até o processo ter iniciado, para ninguém trocá-lo no meio.
/// Qualquer falha ou exceção é "inválida".
/// </summary>
internal static class AssinaturaMicrosoft
{
    public const string Organizacao = "Microsoft Corporation";

    public static bool Conferir(FileStream aberto)
    {
        try
        {
            var (resultado, ok) = Verificar(aberto, semRevogacao: false);
            // sem resposta do servidor de revogação (offline, rede que o bloqueia) não trava: repete sem ela. Certificado REVOGADO é outro código e segue reprovado.
            if (resultado is SemServidorDeRevogacao or SemChecagemDeRevogacao or FalhaDeRevogacao) (resultado, ok) = Verificar(aberto, semRevogacao: true);
            return resultado == 0 && ok;
        }
        catch (Exception) { return false; }
    }

    const int SemChecagemDeRevogacao = unchecked((int)0x80092012), SemServidorDeRevogacao = unchecked((int)0x80092013), FalhaDeRevogacao = unchecked((int)0x800B010E);

    static (int Resultado, bool DaMicrosoft) Verificar(FileStream aberto, bool semRevogacao)
    {
        var arquivo = new WINTRUST_FILE_INFO
        {
            cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
            pcwszFilePath = aberto.Name,
            hFile = aberto.SafeFileHandle.DangerousGetHandle(),
        };
        var pArquivo = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
        try
        {
            Marshal.StructureToPtr(arquivo, pArquivo, false);
            var dados = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = 2, // WTD_UI_NONE
                fdwRevocationChecks = semRevogacao ? 0u : 1u, // WTD_REVOKE_WHOLECHAIN
                dwUnionChoice = 1, // WTD_CHOICE_FILE
                pFile = pArquivo,
                dwStateAction = 1, // WTD_STATEACTION_VERIFY
                dwProvFlags = semRevogacao ? 0x10u : 0x80u, // WTD_REVOCATION_CHECK_NONE (0 deixaria valer a política do PC) ou WTD_REVOCATION_CHECK_CHAIN_EXCLUDE_ROOT
            };
            var acao = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
            var semJanela = new IntPtr(-1);
            int resultado = WinVerifyTrust(semJanela, ref acao, ref dados);
            try { return (resultado, resultado == 0 && AssinanteDaMicrosoft(dados.hWVTStateData)); }
            finally
            {
                dados.dwStateAction = 2; // WTD_STATEACTION_CLOSE: solta todo o estado nativo
                WinVerifyTrust(semJanela, ref acao, ref dados);
            }
        }
        finally
        {
            Marshal.DestroyStructure<WINTRUST_FILE_INFO>(pArquivo);
            Marshal.FreeHGlobal(pArquivo);
        }
    }

    static bool AssinanteDaMicrosoft(IntPtr estado)
    {
        var provedor = WTHelperProvDataFromStateData(estado);
        if (provedor == IntPtr.Zero) return false;
        var pAssinante = WTHelperGetProvSignerFromChain(provedor, 0, false, 0);
        if (pAssinante == IntPtr.Zero) return false;
        var assinante = Marshal.PtrToStructure<CRYPT_PROVIDER_SGNR>(pAssinante);
        if (assinante.csCertChain == 0 || assinante.pasCertChain == IntPtr.Zero || assinante.pChainContext == IntPtr.Zero) return false;
        var folha = Marshal.PtrToStructure<CRYPT_PROVIDER_CERT>(assinante.pasCertChain);
        if (folha.pCert == IntPtr.Zero) return false;
        using var certificado = new X509Certificate2(folha.pCert);
        bool organizacao = certificado.SubjectName.EnumerateRelativeDistinguishedNames()
            .Any(n => !n.HasMultipleElements && n.GetSingleElementType().FriendlyName == "O" /* organizationName; o código numérico parece um IP para a trava do espelho público */ && n.GetSingleElementValue() == Organizacao);
        // as duas raízes da Microsoft: a dos produtos e, com a flag MICROSOFT_ROOT_CERT_CHAIN_POLICY_CHECK_APPLICATION_ROOT_FLAG (0x00020000), a das aplicações (Microsoft Root Certificate
        // Authority 2011, a que assina o Edge e o instalador do WebView2). Nunca a 0x00010000: ela também aceita as raízes de TESTE da Microsoft.
        return organizacao && (RaizDaMicrosoft(assinante.pChainContext, 0) || RaizDaMicrosoft(assinante.pChainContext, 0x00020000));
    }

    static bool RaizDaMicrosoft(IntPtr cadeia, uint flags)
    {
        var parametros = new CERT_CHAIN_POLICY_PARA { cbSize = (uint)Marshal.SizeOf<CERT_CHAIN_POLICY_PARA>(), dwFlags = flags };
        var situacao = new CERT_CHAIN_POLICY_STATUS { cbSize = (uint)Marshal.SizeOf<CERT_CHAIN_POLICY_STATUS>() };
        return CertVerifyCertificateChainPolicy(new IntPtr(7) /* CERT_CHAIN_POLICY_MICROSOFT_ROOT */, cadeia, ref parametros, ref situacao) && situacao.dwError == 0;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
        public IntPtr hFile, pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData, pSIPClientData;
        public uint dwUIChoice, fdwRevocationChecks, dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData, pwszURLReference;
        public uint dwProvFlags, dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct CRYPT_PROVIDER_SGNR
    {
        public uint cbStruct, verificadoEmBaixo, verificadoEmAlto, csCertChain;
        public IntPtr pasCertChain;
        public uint dwSignerType;
        public IntPtr psSigner;
        public uint dwError, csCounterSigners;
        public IntPtr pasCounterSigners, pChainContext;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct CRYPT_PROVIDER_CERT
    {
        public uint cbStruct;
        public IntPtr pCert;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct CERT_CHAIN_POLICY_PARA
    {
        public uint cbSize, dwFlags;
        public IntPtr pvExtraPolicyPara;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct CERT_CHAIN_POLICY_STATUS
    {
        public uint cbSize, dwError;
        public int lChainIndex, lElementIndex;
        public IntPtr pvExtraPolicyStatus;
    }

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
    static extern int WinVerifyTrust(IntPtr hwnd, ref Guid pgActionID, ref WINTRUST_DATA pWVTData);

    [DllImport("wintrust.dll")]
    static extern IntPtr WTHelperProvDataFromStateData(IntPtr hStateData);

    [DllImport("wintrust.dll")]
    static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr pProvData, uint idxSigner, [MarshalAs(UnmanagedType.Bool)] bool fCounterSigner, uint idxCounterSigner);

    [DllImport("crypt32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CertVerifyCertificateChainPolicy(IntPtr pszPolicyOID, IntPtr pChainContext, ref CERT_CHAIN_POLICY_PARA pPolicyPara, ref CERT_CHAIN_POLICY_STATUS pPolicyStatus);
}

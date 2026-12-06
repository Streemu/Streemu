using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace Streemu.Util;

/// <summary>
/// O guarda da atualização (spec 046, seção 4): roda no exe ANTIGO (<c>Streemu.old.exe --guardar-atualizacao ...</c>), abre o exe novo como processo filho
/// (assim o código de saída dele chega mesmo se morrer antes de rodar uma linha) e decide, pela tabela da spec (4.3), se está tudo bem ou se volta o exe antigo.
/// Sem janela, sem rede, sem estado. Códigos: 0 sem volta, 2 voltou, 3 não conseguiu abrir o novo (voltou).
/// </summary>
public static class GuardaDaAtualizacao
{
    public const string MarcadorPrefixo = ".atualizacao-ok-", SinalPrefixo = ".guarda-", RecusaNome = ".atualizacao-recusada.json", RecusadoNome = "Streemu.recusado.exe";
    public const string ArgDesfeita = "--atualizacao-desfeita";

    [DllImport("kernel32.dll")] internal static extern uint SetErrorMode(uint modo);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int indice);
    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeoutMs, out IntPtr result);
    const uint WM_NULL = 0, SMTO_ABORTIFHUNG = 2;
    internal const uint SEM_FAILCRITICALERRORS = 0x1, SEM_NOGPFAULTERRORBOX = 0x2;
    const int SM_SHUTTINGDOWN = 0x2000;

    /// <summary>Códigos de saída de queda (exceção não tratada, FailFast, violação de acesso, pilha, carregador do Windows, host do .NET). Outros não voltam.</summary>
    public static bool EhQueda(uint c) => c is 0xE0434352 or 0x80131506 or 0x80131623 or 0xC0000409 or 0xC0000005 or 0xC00000FD or 0xC0000135 or 0xC0000142 or 0xC000007B or 0xC0000417
        || (c >= 0x80008080 && c <= 0x800080AF);

    static string? Valor(string[] args, string nome)
    {
        int i = Array.FindIndex(args, a => a.Equals(nome, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    /// <summary>
    /// Alguma janela de topo do processo (inclusive escondida) responde a um WM_NULL em 5 s? Antes de encerrar um app "sem confirmar" o guarda confere isto:
    /// se o marcador não pôde ser gravado (ex.: Acesso controlado a pastas barrando o exe novo na pasta de instalação), o app pode estar são e só mudo.
    /// </summary>
    static bool AlgumaJanelaResponde(int pid)
    {
        bool responde = false;
        try
        {
            EnumWindows((h, _) =>
            {
                GetWindowThreadProcessId(h, out uint dono);
                if (dono == (uint)pid && SendMessageTimeout(h, WM_NULL, IntPtr.Zero, IntPtr.Zero, SMTO_ABORTIFHUNG, 5000, out _) != IntPtr.Zero) responde = true;
                return !responde;
            }, IntPtr.Zero);
        }
        catch { }
        return responde;
    }

    static (long Tamanho, long Data)? Impressao(string arquivo)
    {
        try { var f = new FileInfo(arquivo); return f.Exists ? (f.Length, f.LastWriteTimeUtc.Ticks) : null; }
        catch { return null; }
    }

    public static int Run(string[] args)
    {
        string exeAntigo = Environment.ProcessPath ?? "";
        string dir = Path.GetDirectoryName(exeAntigo) ?? AppContext.BaseDirectory;
        string novoExe = Path.Combine(dir, "Streemu.exe");
        int.TryParse(Valor(args, "--pid"), out int pidAntigo);
        string arvore = Valor(args, "--arvore") is { } a && a != "-" ? a : "";
        string commit = Valor(args, "--commit") is { } c && c != "-" ? c : "";
        bool inicio = args.Any(x => x.Equals(StartWithWindows.Arg, StringComparison.OrdinalIgnoreCase));
        // o limite só muda em teste (STREEMU_TEST_DIR): em produção a variável não vale
        int limiteS = Environment.GetEnvironmentVariable("STREEMU_TEST_DIR") != null && int.TryParse(Environment.GetEnvironmentVariable("STREEMU_TESTE_GUARDA_LIMITE_S"), out int l) && l > 0 ? l : 600;

        Updater.PrecarregarParaTroca(); // o guarda renomeia o próprio exe ao voltar: tudo que ele usa depois tem de estar carregado antes (ver o método)
        Log.Info($"Guarda da atualização: aberto no {Path.GetFileName(exeAntigo)} (app antigo {pidAntigo}, árvore {Abrev(arvore)}).");
        // o sinal diz ao app antigo que o guarda subiu: ele pode fechar sem abrir o novo por conta própria
        try { File.WriteAllText(Path.Combine(dir, SinalPrefixo + Environment.ProcessId), "ok"); } catch (Exception e) { Log.Info("Guarda: não consegui gravar o sinal (" + e.Message + ")."); }

        var impressao = Impressao(novoExe);
        var cron = Stopwatch.StartNew();
        // antivírus ou o Windows podem segurar o exe recém-copiado por alguns segundos: tenta de novo a cada 2 s por até 30 s (teste: STREEMU_TESTE_GUARDA_ABRIR_S)
        int abrirS = Environment.GetEnvironmentVariable("STREEMU_TEST_DIR") != null && int.TryParse(Environment.GetEnvironmentVariable("STREEMU_TESTE_GUARDA_ABRIR_S"), out int ab) && ab > 0 ? ab : 30;
        Process? novo = null;
        for (int tentativa = 1; ; tentativa++)
        {
            uint modoAntigo = SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX); // o filho herda: sem "parou de funcionar" segurando o processo (a cada tentativa)
            try
            {
                var psi = new ProcessStartInfo(novoExe, $"--atualizado --pid {pidAntigo}" + (inicio ? " " + StartWithWindows.Arg : ""))
                { UseShellExecute = false, WorkingDirectory = dir };
                psi.Environment["DOTNET_DISABLE_GUI_ERRORS"] = "1";
                if (Environment.GetEnvironmentVariable("STREEMU_TEST_DIR") != null) psi.WindowStyle = ProcessWindowStyle.Minimized; // só em teste: o app de teste não aparece na cara de quem está usando o PC
                novo = Process.Start(psi);
            }
            catch (Exception e) { Log.Info($"Guarda: o Windows não abriu o Streemu.exe novo, tentativa {tentativa} ({e.GetType().Name}: {e.Message})."); }
            finally { SetErrorMode(modoAntigo); }
            if (novo != null || !File.Exists(novoExe) || cron.Elapsed.TotalSeconds >= abrirS) break;
            Thread.Sleep(2000);
        }

        if (novo == null)
        {
            Volta(dir, exeAntigo, novoExe, pidAntigo, impressao, arvore, commit, "nao-abriu", cron.Elapsed.TotalSeconds, inicio);
            return 3;
        }

        using (novo)
        {
            // o marcador vale em duas pastas: a do exe e a da atualização (%LOCALAPPDATA%): uma delas pode estar fechada ao exe novo
            string marcador = Path.Combine(dir, MarcadorPrefixo + novo.Id), marcador2 = Path.Combine(Updater.Folder, MarcadorPrefixo + novo.Id);
            bool Confirmado() => File.Exists(marcador) || File.Exists(marcador2);
            while (true)
            {
                if (Confirmado()) return Bem(marcador, marcador2, cron);
                if (novo.HasExited)
                {
                    uint codigo = unchecked((uint)novo.ExitCode);
                    if (Confirmado()) return Bem(marcador, marcador2, cron);
                    if (EhQueda(codigo) && GetSystemMetrics(SM_SHUTTINGDOWN) == 0)
                    {
                        Log.Info($"Guarda: o Streemu novo caiu antes de confirmar (código 0x{codigo:X8}, {cron.Elapsed.TotalSeconds:0.0} s). Voltando a versão anterior.");
                        Volta(dir, exeAntigo, novoExe, pidAntigo, impressao, arvore, commit, "0x" + codigo.ToString("X8"), cron.Elapsed.TotalSeconds, inicio);
                        return 2;
                    }
                    Log.Info($"Guarda: o Streemu novo saiu sem confirmar com o código 0x{codigo:X8}, que não é de queda (ou o Windows está desligando); não volto nada.");
                    return 0;
                }
                if (cron.Elapsed.TotalSeconds > limiteS)
                {
                    if (AlgumaJanelaResponde(novo.Id))
                    {
                        Log.Info($"Guarda: o Streemu novo está vivo e respondendo sem confirmar ({limiteS} s); não volto (o marcador pode não ter sido gravado).");
                        return 0;
                    }
                    Log.Info($"Guarda: o Streemu novo está há {limiteS} s aberto sem confirmar e sem janela que responda. Encerrando ele e voltando a versão anterior.");
                    try { novo.Kill(entireProcessTree: false); novo.WaitForExit(15000); } catch (Exception e) { Log.Info("Guarda: não consegui encerrar o novo (" + e.Message + ")."); }
                    Volta(dir, exeAntigo, novoExe, pidAntigo, impressao, arvore, commit, "travou", cron.Elapsed.TotalSeconds, inicio);
                    return 2;
                }
                Thread.Sleep(500);
            }
        }
    }

    static int Bem(string marcador, string marcador2, Stopwatch cron)
    {
        try { File.Delete(marcador); } catch { }
        try { File.Delete(marcador2); } catch { }
        Log.Info($"Guarda: o Streemu novo confirmou que abriu bem ({cron.Elapsed.TotalSeconds:0.0} s). Nada a voltar.");
        return 0;
    }

    static string Abrev(string s) => s.Length > 7 ? s[..7] : (s.Length == 0 ? "?" : s);

    /// <summary>Espera o app antigo fechar e faz a troca atômica de volta (spec 4.4). Nunca lança.</summary>
    static void Volta(string dir, string exeAntigo, string novoExe, int pidAntigo, (long, long)? impressao, string arvore, string commit, string codigo, double segundos, bool inicio)
    {
        try
        {
            if (pidAntigo > 0)
            {
                try { using var antigo = Process.GetProcessById(pidAntigo); if (!antigo.WaitForExit(30000)) Log.Info("Guarda: o app antigo ainda não fechou em 30 s; sigo mesmo assim."); }
                catch (ArgumentException) { }
            }
            var agora = Impressao(novoExe);
            // sumiu (antivírus pôs o exe novo em quarentena) também volta: não há nada de outra atualização para proteger, e sem isso o PC ficaria sem Streemu.exe
            if (agora != null && agora != impressao)
            {
                Log.Info("Guarda: o Streemu.exe da pasta não é o que eu abri (outra atualização passou); não mexo em nada.");
                return;
            }
            try { if (File.Exists(novoExe)) { string rec = Path.Combine(dir, RecusadoNome); File.Copy(novoExe, rec, overwrite: true); File.SetLastWriteTimeUtc(rec, DateTime.UtcNow); } } // a data de agora: o CleanupOld apaga pela data (1 h)
            catch (Exception e) { Log.Info("Guarda: não guardei o exe recusado para diagnóstico (" + e.Message + ")."); }

            // o texto da recusa fica pronto ANTES de renomear o exe: depois do File.Move, num exe de arquivo único, o .NET pode não achar partes ainda não carregadas (spec 046)
            string textoRecusa;
            try
            {
                textoRecusa = new JsonObject
                {
                    ["arvore"] = arvore, ["commit"] = commit, ["codigo"] = codigo, ["segundos"] = Math.Round(segundos, 1),
                    ["quando"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                }.ToJsonString();
            }
            catch (Exception e) { Log.Info("Guarda: não montei a recusa (" + e.Message + ")."); textoRecusa = ""; }

            // a volta não desiste em 2 min: o antivírus ou o relatório de erro do Windows podem segurar o arquivo por muito tempo. Intervalo de 1 s crescendo até 15 s, por até 30 min.
            bool voltou = false;
            var fim = DateTime.UtcNow.AddMinutes(30);
            int espera = 1;
            while (true)
            {
                try { File.Move(exeAntigo, novoExe, overwrite: true); voltou = true; break; }
                catch (Exception e)
                {
                    if (DateTime.UtcNow > fim) { Log.Info($"Guarda: não consegui recolocar o Streemu.exe anterior em 30 min ({e.GetType().Name}: {e.Message}). A versão boa ficou em {Path.GetFileName(exeAntigo)}."); break; }
                    Thread.Sleep(espera * 1000);
                    espera = Math.Min(15, espera * 2);
                }
            }

            // a recusa vale mesmo sem a volta: o app não oferece de novo a árvore ruim por 24 h
            try
            {
                if (textoRecusa.Length > 0) File.WriteAllText(Path.Combine(dir, RecusaNome), textoRecusa, new System.Text.UTF8Encoding(false));
            }
            catch (Exception e) { Log.Info("Guarda: não gravei a recusa (" + e.Message + ")."); }
            if (!voltou) return;
            Log.Info($"Guarda: a versão anterior voltou para Streemu.exe (motivo: {codigo}).");

            string argsReabrir = ArgDesfeita + (inicio ? " " + StartWithWindows.Arg : "");
            if (Environment.GetEnvironmentVariable("STREEMU_TEST_DIR") != null) { Log.Info($"Guarda: reabriria Streemu.exe {argsReabrir} (teste: não reabro)."); return; }
            // o app antigo pode ainda estar fechando: o reaberto não pode entregar o pedido a ele (a vaga da instância única)
            if (pidAntigo > 0)
            {
                try { using var antigo = Process.GetProcessById(pidAntigo); if (!antigo.WaitForExit(120000)) Log.Info("Guarda: o app antigo ainda não fechou em 2 min; reabro mesmo assim."); }
                catch (ArgumentException) { }
            }
            Process.Start(new ProcessStartInfo(novoExe, argsReabrir) { UseShellExecute = false, WorkingDirectory = dir })?.Dispose();
        }
        catch (Exception e) { Log.Info("Guarda: erro ao voltar a versão anterior: " + e); }
    }

    /// <summary>Lê a recusa gravada pelo guarda; nulo se não há ou está ilegível (nunca bloqueia nada).</summary>
    public static Recusa? LerRecusa()
    {
        try
        {
            string? dir = Path.GetDirectoryName(Environment.ProcessPath ?? "");
            if (dir == null) return null;
            string f = Path.Combine(dir, RecusaNome);
            if (!File.Exists(f)) return null;
            var j = JsonNode.Parse(File.ReadAllText(f, System.Text.Encoding.UTF8)) as JsonObject;
            if (j == null) return null;
            return new Recusa(j["arvore"]?.GetValue<string>() ?? "", j["commit"]?.GetValue<string>() ?? "", j["codigo"]?.GetValue<string>() ?? "",
                j["segundos"]?.GetValue<double>() ?? 0, j["quando"]?.GetValue<long>() ?? 0);
        }
        catch { return null; }
    }

    public sealed record Recusa(string Arvore, string Commit, string Codigo, double Segundos, long Quando)
    {
        public TimeSpan Idade => TimeSpan.FromSeconds(Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - Quando));
    }
}

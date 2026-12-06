using System.Reflection;
using System.Runtime.CompilerServices;
using Streemu.Util;

namespace Streemu;

// Na raiz do projeto (e não em Util/): o Util não pode depender da MainForm (o núcleo em assembly à parte, PR #542, tira o Util do exe).

/// <summary>
/// <c>Streemu.exe --checar-abertura</c> (spec 046, seção 3): confere que o exe tem tudo o que precisa para abrir, sem janela, rede nem estado.
/// Carrega as partes que o exe referencia direto (e as do próprio Streemu), roda o construtor estático da janela principal e COMPILA (não executa)
/// todos os métodos não genéricos das partes do Streemu: compilar resolve cada tipo e membro usado, então parte faltando ou membro sumido aparece aqui.
/// O resultado só depende do exe, não do PC. Códigos: 0 ok, 1 falhou (motivo no log, na saída e em checar-abertura.txt da pasta de teste).
/// </summary>
public static class ChecarAbertura
{
    public static int Run()
    {
        var relogio = System.Diagnostics.Stopwatch.StartNew();
        int partes = 0, metodos = 0;
        string? falha = null;
        try
        {
            var entrada = Assembly.GetEntryAssembly() ?? typeof(ChecarAbertura).Assembly;
            var carregados = new List<Assembly> { entrada };
            foreach (var r in entrada.GetReferencedAssemblies())
            {
                carregados.Add(Assembly.Load(r));
                partes++;
            }
            // as partes do próprio Streemu (hoje só o exe; o núcleo em assembly à parte também entra)
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                if (!carregados.Contains(a) && (a.GetName().Name ?? "").StartsWith("Streemu", StringComparison.Ordinal)) carregados.Add(a);
            partes++; // o próprio exe

            RuntimeHelpers.RunClassConstructor(typeof(MainForm).TypeHandle);

            foreach (var a in carregados.Where(a => (a.GetName().Name ?? "").StartsWith("Streemu", StringComparison.Ordinal)))
                metodos += CompilarTudo(a);
        }
        catch (Exception e) { falha = Motivo(e); }

        string linha = falha == null
            ? $"ABERTURA OK: {partes} partes, {metodos} métodos ({relogio.Elapsed.TotalSeconds:0.0} s)."
            : $"ABERTURA FALHOU: {falha}";
        Log.Info(linha);
        try { Console.WriteLine(linha); } catch { } // exe WinExe: o console pode não existir
        try
        {
            if (Environment.GetEnvironmentVariable("STREEMU_TEST_DIR") is { Length: > 0 } t)
                File.WriteAllText(Path.Combine(t, "checar-abertura.txt"), linha + Environment.NewLine, new System.Text.UTF8Encoding(true)); // com BOM: o PowerShell 5.1 que lê o arquivo acerta os acentos
        }
        catch { }
        return falha == null ? 0 : 1;
    }

    static int CompilarTudo(Assembly a)
    {
        int n = 0;
        Type[] tipos;
        try { tipos = a.GetTypes(); }
        catch (ReflectionTypeLoadException e)
        {
            var interno = e.LoaderExceptions.FirstOrDefault(x => x != null);
            throw new TypeLoadException("tipo não carregou em " + a.GetName().Name + ": " + (interno?.Message ?? e.Message), e);
        }
        const BindingFlags todos = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var tipo in tipos)
        {
            if (tipo.ContainsGenericParameters) continue;
            var membros = new List<MethodBase>();
            membros.AddRange(tipo.GetConstructors(todos));
            membros.AddRange(tipo.GetMethods(todos));
            if (tipo.TypeInitializer != null) membros.Add(tipo.TypeInitializer);
            foreach (var m in membros)
            {
                if (m.IsAbstract || m.ContainsGenericParameters || m.IsGenericMethodDefinition) continue;
                if ((m.Attributes & MethodAttributes.PinvokeImpl) != 0) continue;
                var impl = m.GetMethodImplementationFlags();
                if ((impl & (MethodImplAttributes.InternalCall | MethodImplAttributes.Runtime)) != 0) continue;
                try { RuntimeHelpers.PrepareMethod(m.MethodHandle); n++; }
                catch (Exception e) when (!EhDeFalta(e)) { } // o que não dá para preparar por outro motivo (ex.: genérico fechado de forma estranha) não prova nada
            }
        }
        return n;
    }

    /// <summary>Falta de parte ou de membro: o que o spec 046 conta como falha.</summary>
    static bool EhDeFalta(Exception e)
    {
        for (Exception? x = e; x != null; x = x.InnerException)
            if (x is FileNotFoundException or FileLoadException or TypeLoadException or MissingMemberException or BadImageFormatException) return true;
        return false;
    }

    static string Motivo(Exception e)
    {
        var baseE = e;
        for (Exception? x = e; x != null; x = x.InnerException) if (x is FileNotFoundException or FileLoadException or TypeLoadException or MissingMemberException or BadImageFormatException) { baseE = x; break; }
        string tipo = baseE.GetType().Name;
        string msg = string.IsNullOrWhiteSpace(baseE.Message) ? Updater.Describe(baseE) : baseE.Message;
        return $"{tipo}: {msg}".Replace('\r', ' ').Replace('\n', ' ');
    }
}

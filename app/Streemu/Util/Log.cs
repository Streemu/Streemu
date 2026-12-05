namespace Streemu.Util;

/// <summary>
/// O que o <see cref="Log"/> e o <see cref="AppState"/> precisam da cifra local (spec 018, D21) sem conhecer o cofre: a <c>Telemetria</c> depende de <c>Util</c>, não o contrário.
/// Quem implementa é o <c>CifradorDoCofre</c> (DPAPI + AES-GCM); o <c>Program</c> o instala em <see cref="Cifrador.Atual"/> antes de <see cref="Log.Init"/>.
/// </summary>
public interface ICifradorLocal
{
    /// <summary>A cifra vale agora (desligada em teste automático).</summary>
    bool Ligado { get; }
    /// <summary>A chave local está aberta agora.</summary>
    bool ChaveAberta { get; }
    /// <summary>Começo de toda linha cifrada.</summary>
    string Prefixo { get; }
    /// <summary>Cifra a linha; devolve o texto como veio se a cifra está desligada ou sem chave.</summary>
    string Linha(string texto);
    /// <summary>Abre uma linha cifrada; nulo se não abre, e também se a linha não tem o <see cref="Prefixo"/> (quem lê texto em claro trata esse caso antes).</summary>
    string? Abrir(string linha);
}

/// <summary>O cifrador em uso. O padrão não cifra (o mesmo que o cofre desligado): quem quer cifrar instala o seu antes de gravar log ou estado.</summary>
public static class Cifrador
{
    sealed class SemCifra : ICifradorLocal
    {
        public bool Ligado => false;
        public bool ChaveAberta => false;
        public string Prefixo => "";
        public string Linha(string texto) => texto;
        public string? Abrir(string linha) => null;
    }

    static volatile ICifradorLocal _atual = new SemCifra();
    public static ICifradorLocal Atual { get => _atual; set => _atual = value ?? new SemCifra(); }
}

/// <summary>Log simples em arquivo (%LOCALAPPDATA%\Streemu\logs, ou &lt;STREEMU_TEST_DIR&gt;\logs em teste: <see cref="PastaPadrao"/>; uma linha cifrada por linha de log: <see cref="Cifrador"/>) e em memória para a tela e o relatório.</summary>
public static class Log
{
    static readonly object Gate = new();
    static StreamWriter? _writer;
    static readonly LinkedList<string> Recent = new();

    public static string FilePath { get; private set; } = "";
    /// <summary>Por que o arquivo de log não está sendo gravado (nulo = gravando). O indicador do diagnóstico fica vermelho com isso.</summary>
    public static string? FalhaGravacao { get; private set; }
    public static string Folder { get; private set; } = "";
    public static event Action<string>? Line;
    /// <summary>
    /// Filtro opcional aplicado à mensagem antes de gravar e de disparar <see cref="Line"/> (plano 019, etapa 7): o <c>MainForm</c> instala um que troca o apelido
    /// local de um amigo pelo nome real, para o apelido que só a pessoa vê nunca ir ao arquivo, ao relatório nem à telemetria. Nulo (sem apelidos) = não filtra.
    /// </summary>
    public static Func<string, string>? Filtro { get; set; }

    /// <summary>
    /// Pasta dos logs: <c>%LOCALAPPDATA%\Streemu\logs</c>; com <c>STREEMU_TEST_DIR</c>, <c>&lt;STREEMU_TEST_DIR&gt;\logs</c>. O teste automático grava o log em
    /// texto (<see cref="ICifradorLocal.Ligado"/> desliga a cifra para os scripts lerem), e na pasta real ficavam centenas de logs em claro por rodada,
    /// misturados aos de uso que a limpeza e o envio da telemetria olham (visto em 2026-12-04: 981 arquivos). Mesma regra da pasta da telemetria.
    /// </summary>
    public static string PastaPadrao(string? pastaDeTeste) => pastaDeTeste is { Length: > 0 } t
        ? Path.Combine(t, "logs")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Streemu", "logs");

    public static void Init()
    {
        Folder = PastaPadrao(Environment.GetEnvironmentVariable("STREEMU_TEST_DIR"));
        Directory.CreateDirectory(Folder);
        FilePath = Path.Combine(Folder, $"sessao-{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}.log");
        try { _writer = new StreamWriter(FilePath, append: true, System.Text.Encoding.UTF8) { AutoFlush = true }; }
        catch (Exception e) { _writer = null; FalhaGravacao = e.Message; }
        // as linhas só têm a hora local: a data e o fuso ficam no começo, para alinhar PCs diferentes (spec 009)
        var agora = DateTimeOffset.Now;
        Info($"Log de {agora:yyyy-MM-dd}, fuso UTC{agora:zzz} (agora são {agora.UtcDateTime:HH:mm:ss} UTC).");
    }

    public static void Info(string message)
    {
        if (Filtro is { } filtro) { try { message = filtro(message); } catch { message = "(linha omitida: o filtro do log falhou)"; } }
        string line = $"{DateTime.Now:HH:mm:ss.fff} {message}";
        lock (Gate)
        {
            // disco cheio ou arquivo bloqueado não pode derrubar quem chamou o log (era exceção solta na thread que logava)
            // o arquivo guarda cada linha cifrada (spec 018, D21): o log tem nome de amigo, de jogo e de arquivo. A tela e o relatório usam a linha em memória.
            try { _writer?.WriteLine(Cifrador.Atual.Linha(line)); if (_writer != null) FalhaGravacao = null; }
            catch (Exception e) { FalhaGravacao = e.Message; }
            Recent.AddLast(line);
            while (Recent.Count > 1500) Recent.RemoveFirst();
        }
        Line?.Invoke(line);
    }

    public static string[] Tail(int count)
    {
        lock (Gate) return Recent.Skip(Math.Max(0, Recent.Count - count)).ToArray();
    }

    /// <summary>
    /// Últimas linhas para o relatório, com no máximo <paramref name="childBudget"/> linhas de ffmpeg/ffplay:
    /// os eventos do app (conexão, transmissão, assistir) ficam mesmo que um processo filho tenha gritado
    /// (no teste 0.1.8 um ffplay do grupo tomou o log inteiro e a linha do tempo se perdeu).
    /// </summary>
    public static string[] TailForReport(int count, int childBudget)
    {
        var picked = new List<string>();
        int child = 0, skipped = 0;
        lock (Gate)
        {
            for (var n = Recent.Last; n != null && picked.Count < count; n = n.Previous)
            {
                bool isChild = IsChildLine(n.Value);
                if (isChild && child >= childBudget) { skipped++; continue; }
                if (isChild) child++;
                picked.Add(n.Value);
            }
        }
        picked.Reverse();
        if (skipped > 0) picked.Insert(0, $"({skipped} linhas de ffmpeg/ffplay omitidas no relatório; o arquivo de log tem tudo)");
        return picked.ToArray();
    }

    static bool IsChildLine(string line)
    {
        // "HH:mm:ss.fff [ffmpeg] ..." (a linha do comando "[ffmpeg] ffmpeg.exe ..." conta como evento do app)
        int i = line.IndexOf(' ');
        if (i < 0 || i + 1 >= line.Length || line[i + 1] != '[') return false;
        int j = line.IndexOf(']', i);
        if (j < 0) return false;
        string tag = line[(i + 2)..j];
        if (tag is not ("ffmpeg" or "ffmpeg-srt" or "ffplay" or "sonda" or "teste-encoder" or "teste-captura" or "teste-ouvinte")) return false;
        return !line.AsSpan(j + 1).TrimStart().StartsWith(tag + ".exe");
    }
}

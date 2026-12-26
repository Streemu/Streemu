using System.Collections.Concurrent;
using System.Diagnostics;

namespace Streemu.Util
{
    static class Log
    {
        public static readonly ConcurrentQueue<string> Lines = new();
        public static void Info(string line) => Lines.Enqueue(line);
    }

    // O Tools.cs de verdade pede o caminho ao Binarios (só o embutido, conferido por SHA-256). Aqui o "ffplay" é uma cópia do apphost deste teste, ao lado do exe:
    // a conferência de verdade é do tests/Binarios; este teste só quer o ciclo de vida do Viewer.
    enum Binario { Ffmpeg, Ffplay, Mpv }

    sealed class BinarioIndisponivelException : InvalidOperationException
    {
        public BinarioIndisponivelException(string m) : base(m) { }
    }

    static class Binarios
    {
        public static string? Caminho(Binario b) => b == Binario.Ffplay ? Path.Combine(AppContext.BaseDirectory, "ffplay.exe") : null;
        public static string Exigir(Binario b) => Caminho(b) ?? throw new BinarioIndisponivelException("sem " + b);
        public static string Motivo(Binario b) => "sem " + b;
    }

    static class Native
    {
        /// <summary>HWNDs que o teste considera vivos (o Viewer confere a peça antes de usar o --wid).</summary>
        public static bool IsWindow(IntPtr h) => h != IntPtr.Zero && h != new IntPtr(0xDEAD);
        public static void AddToKillOnCloseJob(Process p)
        {
            // Força o caso de campo: saída zero ANTES de Tools.Start devolver o processo e de o stderr ser lido.
            if (Environment.GetEnvironmentVariable("VIEWER_FAKE_CASE") == "surface-zero" &&
                p.StartInfo.ArgumentList.Contains("-enable_vulkan"))
                if (!p.WaitForExit(3000)) throw new Exception("O player simulado não encerrou.");
        }
    }
}

namespace Streemu.Media
{
    public sealed class PlayerWindow
    {
        public PlayerWindow(Func<int?> pid) { }
        /// <summary>A última peça que o Viewer pediu para hospedar (zero = janela própria).</summary>
        public IntPtr Peca;
        public void Hospedar(IntPtr peca) => Peca = peca;
        public bool Hospedada => Peca != IntPtr.Zero;
        /// <summary>Onde a janela "está" para a vigia reabrir no mesmo lugar (nulo = sem janela).</summary>
        public static System.Drawing.Rectangle? Fake;
        /// <summary>O estado da janela "do outro processo" para a vigia: com handle, visível e fora da barra por padrão.</summary>
        public static IntPtr FakeHandle = new(1);
        public static bool FakeMinimizada, FakeEscondida;
        public IntPtr Handle => FakeHandle;
        public bool IsMinimized => FakeMinimizada;
        public bool IsHidden => FakeEscondida;
        public bool TryGetBounds(out System.Drawing.Rectangle bounds) { bounds = Fake ?? System.Drawing.Rectangle.Empty; return Fake != null; }
    }
    public sealed class PlayerAudio
    {
        public PlayerAudio(Func<int?> pid) { }
        public void AttachWhenReady() { }
    }
}

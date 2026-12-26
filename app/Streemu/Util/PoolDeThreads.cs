namespace Streemu.Util;

/// <summary>
/// O mínimo de threads de trabalho do pool. O stderr de cada ffmpeg/ffplay é lido com <c>BeginErrorReadLine</c> (<see cref="Media.Tools.Start"/>), e cada leitura
/// pendente segura uma thread do pool, que começa com uma por núcleo lógico: com 5 ou mais envios e lives assistidas num PC de 12 threads as leituras entravam em fila
/// por 2 a 6 s e chegavam juntas depois, e o vigia da captura lia o silêncio como 0 quadros e reabria uma captura boa. Subir o mínimo não cria thread nenhuma: elas
/// só nascem quando há trabalho. Ler em threads próprias não serve, porque o <c>WaitForExit</c>/<c>WaitForExitAsync</c> dependem de o <c>Begin*ReadLine</c> drenar a saída.
/// </summary>
static class PoolDeThreads
{
    internal const int MinimoDeTrabalho = 64;

    /// <summary>O mínimo a pedir para um PC que começa com <paramref name="atual"/> threads de trabalho: nunca abaixo do que já está.</summary>
    internal static int Minimo(int atual) => Math.Max(atual, MinimoDeTrabalho);

    /// <summary>Uma vez, na abertura do app e antes de qualquer ffmpeg. O mínimo de E/S fica como está.</summary>
    public static void Aumentar()
    {
        ThreadPool.GetMinThreads(out int trabalho, out int es);
        if (!ThreadPool.SetMinThreads(Minimo(trabalho), es))
            Log.Info($"[aviso] O Windows recusou o mínimo de {Minimo(trabalho)} threads no pool (segue em {trabalho}): com muitas lives ao mesmo tempo, as leituras do ffmpeg podem atrasar.");
    }
}

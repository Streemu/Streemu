using System.IO.Pipes;
using System.Text;

namespace Streemu.Media;

/// <summary>
/// Um comando avulso para o mpv da live pelo pipe nomeado do <c>--input-ipc-server</c> (mesmo mecanismo do <c>Filme/Mpv.cs</c>, sem a conexão permanente: a live só
/// precisa de um comando, de vez em quando, quando a <see cref="VigiaDoPlayer"/> pede). Nunca bloqueia a thread de quem chama (é assíncrono, com prazo) e nunca lança:
/// devolve falso se o pipe não abriu ou a escrita falhou, e quem chama segue para reabrir o player.
/// </summary>
internal static class MpvIpc
{
    static int _seq;

    /// <summary>Nome único por processo do mpv (o pipe é local à máquina; não leva nada da pessoa).</summary>
    internal static string NovoNome() => $"streemu-live-{Environment.ProcessId}-{Interlocked.Increment(ref _seq)}";

    /// <summary>O argumento do mpv que abre o pipe.</summary>
    internal static string Argumento(string nome) => $@"--input-ipc-server=\\.\pipe\{nome}";

    /// <summary>
    /// Manda <paramref name="comando"/> (uma linha JSON, ex.: <c>{"command":["drop-buffers"]}</c>) e espera a resposta por até <paramref name="prazo"/>. Verdadeiro se o comando
    /// foi escrito e o mpv não respondeu com erro (sem resposta no prazo, o comando já foi entregue: conta como enviado).
    /// </summary>
    internal static Task<bool> EnviarAsync(string nome, string comando, TimeSpan prazo) =>
        ConversarAsync(nome, comando, prazo, static linha => linha.Contains("\"error\":\"success\"", StringComparison.Ordinal));

    /// <summary>O valor numérico de uma propriedade do mpv agora; nulo se não há (sem vídeo, sem resposta no prazo ou sem pipe).</summary>
    internal static async Task<double?> LerNumeroAsync(string nome, string propriedade, TimeSpan prazo)
    {
        double? valor = null;
        await ConversarAsync(nome, $"{{\"command\":[\"get_property\",\"{propriedade}\"]}}", prazo, linha =>
        {
            try
            {
                using var json = System.Text.Json.JsonDocument.Parse(linha);
                if (json.RootElement.TryGetProperty("data", out var d) && d.ValueKind == System.Text.Json.JsonValueKind.Number) valor = d.GetDouble();
            }
            catch (System.Text.Json.JsonException) { }
            return true;
        }).ConfigureAwait(false);
        return valor;
    }

    static async Task<bool> ConversarAsync(string nome, string comando, TimeSpan prazo, Func<string, bool> aoResponder)
    {
        try
        {
            using var cts = new CancellationTokenSource(prazo);
            using var pipe = new NamedPipeClientStream(".", nome, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(cts.Token).ConfigureAwait(false);
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(comando + "\n"), cts.Token).ConfigureAwait(false);
            await pipe.FlushAsync(cts.Token).ConfigureAwait(false);
            try
            {
                using var leitor = new StreamReader(pipe, new UTF8Encoding(false), false, 512, leaveOpen: true);
                while (await leitor.ReadLineAsync(cts.Token).ConfigureAwait(false) is { } linha)
                {
                    if (!linha.Contains("\"error\"", StringComparison.Ordinal)) continue;   // eventos do mpv que chegam antes da resposta
                    return aoResponder(linha);
                }
            }
            catch (OperationCanceledException) { }
            return true;
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException or ObjectDisposedException or InvalidOperationException)
        {
            return false;
        }
    }
}

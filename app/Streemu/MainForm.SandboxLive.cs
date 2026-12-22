using System.Text.Json.Nodes;
using Streemu.Media;

namespace Streemu;

// Comando `live` do sandbox de DEV (spec 056; plano 045, B9): liga e desliga a transmissão de uma instância pelo MESMO caminho do botão Transmitir
// (ToggleTransmitAsync), para um agente provar assistir pelo app e pelo navegador sem ninguém. Só é chamado de SandboxExecutarAsync, que só roda com
// STREEMU_TEST_SANDBOX=1; não há regra de live nova aqui.
public sealed partial class MainForm
{
    /// <summary>
    /// Liga a live da instância. <paramref name="trecho"/> escolhe a fonte pelo nome (ex.: "Monitor"); vazio = a escolha padrão do app (jogo em tela cheia, senão o
    /// monitor principal). Sem áudio, para não captar a call de ninguém. Uso: <c>sandbox.ps1 live ana iniciar</c>.
    /// </summary>
    async Task<JsonObject> SandboxLiveIniciarAsync(string? trecho)
    {
        if (_sender.Running) return SandboxEstadoLive();
        await EsperarAsync(() => _salaDeConta && _room is { Connected: true }, 60);
        RefreshSources();
        if (!string.IsNullOrWhiteSpace(trecho) && !SandboxEscolherFonte(trecho))
            return new JsonObject { ["erro"] = $"nenhuma fonte com '{trecho}' no nome; esperado um trecho do nome de um monitor ou janela" };
        _audio.SelectedIndex = (int)AudioMode.None;
        await ToggleTransmitAsync();
        if (!_sender.Running) return new JsonObject { ["erro"] = "a live nao ligou: " + _sendStatus.Text };
        return SandboxEstadoLive();
    }

    bool SandboxEscolherFonte(string trecho)
    {
        var itens = _source.Items.Cast<CaptureSource>().ToList();
        int i = itens.FindIndex(s => s.ToString().Contains(trecho, StringComparison.OrdinalIgnoreCase));
        if (i < 0) return false;
        _source.SelectedIndex = i;
        return true;
    }

    async Task<JsonObject> SandboxLivePararAsync()
    {
        if (_sender.Running) await ToggleTransmitAsync();
        return SandboxEstadoLive();
    }

    /// <summary>Uma linha da live: se transmite, quantos assistem pelo app e o total que o app conta (<see cref="WatchingCount"/>, que já inclui o navegador).</summary>
    JsonObject SandboxEstadoLive() => new()
    {
        ["pessoa"] = TestRole, ["transmitindo"] = _sender.Running, ["sala"] = _room is { Connected: true },
        ["ligacoes_de_envio"] = SenderLinks, ["assistindo"] = WatchingCount,
    };
}

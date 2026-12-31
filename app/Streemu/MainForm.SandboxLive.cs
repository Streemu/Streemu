using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Streemu.Media;
using Streemu.Net;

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
        bool sintetica = trecho?.StartsWith(SandboxTituloFonte, StringComparison.OrdinalIgnoreCase) == true;
        if (!string.IsNullOrWhiteSpace(trecho) && !SandboxEscolherFonte(trecho, sintetica))
            return new JsonObject
            {
                ["erro"] = sintetica
                    ? $"a janela de teste '{trecho}' nao esta na lista de fontes (abra com: sandbox.ps1 fonte <pessoa> abrir, sem minimizar); nunca caio para o monitor"
                    : $"nenhuma fonte com '{trecho}' no nome; esperado um trecho do nome de um monitor ou janela",
            };
        _audio.SelectedIndex = (int)AudioMode.None;
        await ToggleTransmitAsync();
        if (!_sender.Running) return new JsonObject { ["erro"] = "a live nao ligou: " + _sendStatus.Text };
        if (sintetica)
        {
            var ate = System.Diagnostics.Stopwatch.StartNew();
            while (_sender.CaptureUsed == null && ate.Elapsed.TotalSeconds < 15) await Task.Delay(150);
            if (_sender.CaptureUsed?.Name != "gfxcapture-janela")
            {
                string usada = _sender.CaptureUsed?.Name ?? "nenhuma";
                await ToggleTransmitAsync();
                return new JsonObject { ["erro"] = $"a captura da janela de teste virou '{usada}'; desliguei a live para nao capturar o monitor" };
            }
        }
        return SandboxEstadoLive();
    }

    const string SandboxTituloFonte = "StreemuSintetica-";

    bool SandboxEscolherFonte(string trecho, bool soJanela)
    {
        var itens = _source.Items.Cast<CaptureSource>().ToList();
        // o trecho sintético casa o título inteiro da janela de teste ("...-ana " e não "...-anabela "), e nunca um monitor nem tela cheia
        int i = itens.FindIndex(s => soJanela
            ? s.IsWindow && !s.IsFullScreen && s.ToString().Contains(trecho + " (", StringComparison.OrdinalIgnoreCase)
            : s.ToString().Contains(trecho, StringComparison.OrdinalIgnoreCase));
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
        ["captura"] = _sender.Running ? _sender.CaptureUsed?.Name : null, ["quadros_enviados"] = _sender.Running ? SandboxQuadrosEnviados() : null,
    };

    /// <summary>Total de quadros que o encoder soltou desde o começo da live (contador da sessão do ffmpeg, lido por reflexão: só o sandbox usa).</summary>
    long? SandboxQuadrosEnviados()
    {
        const System.Reflection.BindingFlags f = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        object? sessao = typeof(StreamSender).GetField("_session", f)?.GetValue(_sender);
        return sessao?.GetType().GetField("_totalFrames", f)?.GetValue(sessao) as long?;
    }

    // ------------------------------------------------------------------ assistir (o botão Assistir da interface em uso)

    /// <summary>"assistir ana bia,caio": pede cada live pelo mesmo caminho do botão (Início web quando a casca está em uso, senão o cartão antigo) e espera o primeiro quadro.</summary>
    async Task<JsonObject> SandboxAssistirLiveAsync(string? donos)
    {
        var lista = SandboxDonos(donos);
        if (lista.Count == 0) return new JsonObject { ["erro"] = "uso: sandbox.ps1 assistir <pessoa> <dono>[,<dono>]" };
        await EsperarAsync(() => _salaDeConta && _room is { Connected: true }, 60);
        foreach (var dono in lista)
        {
            if (SandboxAssistidas(dono).Count > 0) continue;
            Member? m = null;
            var ate = System.Diagnostics.Stopwatch.StartNew();
            while (m == null && ate.Elapsed.TotalSeconds < 60)
            {
                m = _room?.Friends.FirstOrDefault(f => f.Live != null && string.Equals(f.Nick, dono, StringComparison.OrdinalIgnoreCase));
                if (m == null) await Task.Delay(300);
            }
            if (m == null) return new JsonObject { ["erro"] = $"{dono} nao esta ao vivo na sala (60 s)" };
            if (InterfaceSoWeb) await AssistirDoInicioAsync(m.Id, "sandbox (botao Assistir da interface web)");
            else await WatchAsync(m, "sandbox (botão Assistir)");
        }
        var prazo = System.Diagnostics.Stopwatch.StartNew();
        bool ComImagem(string d) => SandboxAssistidas(d).Any(sid => _linkViewers.TryGetValue(sid, out var v) && v.VideoSeen);
        while (prazo.Elapsed.TotalSeconds < 90 && !lista.All(ComImagem))
            await Task.Delay(250);
        var r = SandboxEstadoAssistir();
        var sem = lista.Where(d => !ComImagem(d)).ToList();
        if (sem.Count > 0) r["erro"] = "sem imagem em 90 s de: " + string.Join(", ", sem) + "; ultimo aviso: " + _groupStatus.Text;
        return r;
    }

    /// <summary>"assistir ana parar [dono]": fecha como o botão de fechar da peça (<see cref="Viewer.Stop"/>; o <c>Exited</c> encerra a ligação e avisa o dono).</summary>
    async Task<JsonObject> SandboxPararAssistirAsync(string? donos)
    {
        var lista = SandboxDonos(donos);
        var alvos = _links.Values.Where(l => !l.IAmSender && (lista.Count == 0 || lista.Contains(l.PeerNick, StringComparer.OrdinalIgnoreCase))).Select(l => l.SessionId)
            .Concat(_assistindoWeb.Values.Where(a => lista.Count == 0 || lista.Contains(a.PeerNick, StringComparer.OrdinalIgnoreCase)).Select(a => a.Sid)).ToList();
        foreach (var sid in alvos)
        {
            if (_linkViewers.TryGetValue(sid, out var v)) v.Stop();
            else if (_assistindoWeb.ContainsKey(sid)) EncerrarAssistirWeb(sid, tellPeer: true, why: null);
            else EndLink(sid, tellPeer: true, why: null);
        }
        bool Sobrou() => alvos.Any(sid => _links.ContainsKey(sid) || _assistindoWeb.ContainsKey(sid));
        var ate = System.Diagnostics.Stopwatch.StartNew();
        while (ate.Elapsed.TotalSeconds < 10 && Sobrou()) await Task.Delay(150);
        var r = SandboxEstadoAssistir();
        if (Sobrou()) r["erro"] = "a ligacao nao saiu em 10 s depois de parar";
        return r;
    }

    static List<string> SandboxDonos(string? donos) => (donos ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();

    List<PeerLink> SandboxLigacoesDe(string dono) => _links.Values.Where(l => !l.IAmSender && string.Equals(l.PeerNick, dono, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>As sessões em que assisto este dono: a ligação do app ou a do navegador dele.</summary>
    List<string> SandboxAssistidas(string dono) => _links.Values.Where(l => !l.IAmSender && string.Equals(l.PeerNick, dono, StringComparison.OrdinalIgnoreCase)).Select(l => l.SessionId)
        .Concat(_assistindoWeb.Values.Where(a => string.Equals(a.PeerNick, dono, StringComparison.OrdinalIgnoreCase)).Select(a => a.Sid)).ToList();

    JsonObject SandboxEstadoAssistir()
    {
        var lives = new JsonArray();
        JsonObject Live(string dono, string sid, string ligacao)
        {
            _linkViewers.TryGetValue(sid, out var v);
            var tela = v is { Running: true, VideoSeen: true } ? SandboxLerPlayer(v) : default;
            return new JsonObject
            {
                ["dono"] = dono, ["ligacao"] = ligacao, ["rodando"] = v?.Running ?? false, ["video"] = v?.VideoSeen ?? false,
                ["hospedado"] = v?.Hospedado ?? false, ["largura"] = v?.VideoSize?.Width, ["altura"] = v?.VideoSize?.Height,
                // lidos dos pixels do player: o contador que a janela sintética desenha e a cor de fundo dela (nulo = não deu para ler)
                ["quadro"] = tela.Quadro, ["cor"] = tela.Cor,
                // o que o próprio player diz dos quadros e do desvio entre som e imagem (onde a fotografia da janela não lê, é o que vale)
                ["player"] = v?.PlaybackSnapshot(),
            };
        }
        foreach (var l in _links.Values.Where(l => !l.IAmSender).ToList()) lives.Add(Live(l.PeerNick, l.SessionId, l.Tunnel.State.ToString()));
        foreach (var a in _assistindoWeb.Values.ToList())
        {
            var live = Live(a.PeerNick, a.Sid, a.Ponte?.Ligada == true ? "Connected" : "Connecting");
            if (a.Ponte?.Estatisticas is { } s)
                live["navegador"] = new JsonObject
                {
                    ["quadros"] = s.Quadros, ["chaves"] = s.Chaves, ["descartados"] = s.Descartados, ["recebidos"] = s.Recebidos, ["perdidos"] = s.Perdidos,
                    ["recuperados"] = s.Recuperados, ["pli"] = s.PedidosDeChave, ["nack"] = s.ReenviosPedidos, ["som"] = s.PacotesDeSom, ["silencios"] = s.Silencios,
                    ["kbps"] = s.Kbps, ["banda_kbps"] = s.BandaKbps, ["acerto_som_ms"] = s.CorrecaoDoSomMs, ["reaberturas"] = s.Reaberturas,
                };
            lives.Add(live);
        }
        return new JsonObject { ["pessoa"] = TestRole, ["sala"] = _room is { Connected: true }, ["lives"] = lives, ["peca_no_palco"] = _playerStage?.Count ?? 0 };
    }

    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);

    /// <summary>
    /// Fotografa a janela do player (PW_CLIENTONLY | PW_RENDERFULLCONTENT) e lê o que a janela sintética desenhou: os 16 blocos do contador no alto (branco = 1, bit mais
    /// alto à esquerda) e a cor de fundo (ponto a 4% da largura e 40% da altura, onde não há texto). A live precisa estar em 16:9 na peça; faixa preta deixa o contador nulo.
    /// </summary>
    static (int? Quadro, string? Cor) SandboxLerPlayer(Viewer v)
    {
        IntPtr h = v.Window.Handle;
        if (h == IntPtr.Zero || !Util.Native.GetClientRect(h, out var rc) || rc.Width < 64 || rc.Height < 36) return default;
        using var bmp = new Bitmap(rc.Width, rc.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            IntPtr hdc = g.GetHdc();
            try { if (!PrintWindow(h, hdc, 1 | 2)) return default; }
            finally { g.ReleaseHdc(hdc); }
        }
        int w = bmp.Width, a = bmp.Height, quadro = 0;
        bool legivel = true;
        for (int i = 0; i < 16; i++)
        {
            var p = bmp.GetPixel((int)((i + 0.5) * w / 16), a / 16);
            int luz = (p.R + p.G + p.B) / 3;
            if (luz is > 80 and < 175) legivel = false; // nem preto nem branco: não é o contador
            quadro = quadro << 1 | (luz >= 175 ? 1 : 0);
        }
        var c = bmp.GetPixel(w / 25, a * 2 / 5);
        return (legivel ? quadro : null, $"#{c.R:X2}{c.G:X2}{c.B:X2}");
    }
}

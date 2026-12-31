using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Streemu.Media;
using Streemu.Ui.Web;

namespace Streemu;

// Comando `palco` do sandbox de dev (spec 056): olha e mexe no palco das lives pelos mesmos caminhos de quem usa (métodos internal de MainForm.PalcoWeb.cs, mensagens de mouse
// postadas na peça real, clique no botão da própria página, pipe do mpv, queda do renderizador pelo DevTools). Só roda por SandboxExecutarAsync (STREEMU_TEST_SANDBOX=1).
public sealed partial class MainForm
{
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Util.Native.RECT r);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);

    /// <summary>
    /// A instância nasce pelo Start-Process minimizado, que ativa a janela: quem usa o PC perde o teclado. O <c>sandbox.ps1 pc</c> diz qual janela estava na frente, e quem a
    /// tomou (nós) tem o direito de devolver.
    /// </summary>
    void SandboxDevolverFoco()
    {
        if (!long.TryParse(Environment.GetEnvironmentVariable("STREEMU_TEST_SANDBOX_FRENTE"), out var h) || h == 0) return;
        Util.Native.GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
        if (pid == Environment.ProcessId) SetForegroundWindow((IntPtr)h);
    }

    // a janela de outro processo que o `palco <p> atras` pôs à frente do app: o estado diz se o vídeo da janela seguida continua abaixo dela
    IntPtr _sandboxIntrusa;

    /// <summary>arg = "sub|a|b" (vindo de `sandbox.ps1 palco &lt;pessoa&gt; sub [a] [b]`).</summary>
    async Task<JsonObject> SandboxPalcoAsync(string? arg)
    {
        var partes = (arg ?? "estado").Split('|');
        string sub = partes[0], a = partes.Length > 1 ? partes[1] : "";
        var donos = SandboxDonos(a);
        try
        {
            switch (sub)
            {
                case "estado": break;
                case "semplaca": // o mesmo que desmarcar a decodificação na placa: a próxima live abre no ffplay, em janela seguida
                    _hwDecode.Checked = false;
                    break;
                case "atras": // atras|<HWND>: o app e os players seguidos logo abaixo daquela janela, sem ativar nada
                {
                    if (!long.TryParse(a, out var alvo) || alvo == 0) return new JsonObject { ["erro"] = "uso: palco <p> atras <HWND>" };
                    _sandboxIntrusa = (IntPtr)alvo;
                    const uint soEla = Util.Native.SWP_NOMOVE | Util.Native.SWP_NOSIZE | Util.Native.SWP_NOACTIVATE | 0x200 /* SWP_NOOWNERZORDER */;
                    Util.Native.SetWindowPos(Handle, _sandboxIntrusa, 0, 0, 0, 0, Util.Native.SWP_NOMOVE | Util.Native.SWP_NOSIZE | Util.Native.SWP_NOACTIVATE);
                    foreach (var v in _linkViewers.Values.Where(v => v.Running && !v.Hospedado)) Util.Native.SetWindowPos(v.Window.Handle, _sandboxIntrusa, 0, 0, 0, 0, soEla);
                    await Task.Delay(300);
                    break;
                }
                case "tela": // a mesma troca do `tela.ir` da página
                    IrParaRota(a, null);
                    await Task.Delay(400);
                    break;
                case "disposicao":
                {
                    if (_cascaWeb == null) return new JsonObject { ["erro"] = "sem casca" };
                    string preset = a == "auto" ? "" : a;
                    if (preset.Any(c => !char.IsAsciiLetterLower(c))) return new JsonObject { ["erro"] = "disposicao invalida" };
                    string r = await _cascaWeb.ExecutarAsync($"(()=>{{const b=document.querySelector('.pl-presets [data-preset=\"{preset}\"]'); if(!b||b.closest('[hidden]')) return 'ausente'; b.click(); return 'ok'}})()");
                    if (r != "\"ok\"") return new JsonObject { ["erro"] = $"a pagina nao tem o botao da disposicao '{a}' agora ({r})" };
                    await Task.Delay(500);
                    break;
                }
                case "derrubarpagina": // o mesmo jeito dos testes da casca: o renderizador cai e a página recarrega
                {
                    var web = _cascaWeb?.Navegador?.CoreWebView2;
                    if (web == null) return new JsonObject { ["erro"] = "sem casca" };
                    int antes = CascaWeb.Sessao.Quedas;
                    _ = web.CallDevToolsProtocolMethodAsync("Page.crash", "{}").ContinueWith(t => _ = t.Exception, TaskScheduler.Default); // a chamada morre junto com a página
                    var ate = System.Diagnostics.Stopwatch.StartNew();
                    while (CascaWeb.Sessao.Quedas == antes && ate.Elapsed.TotalSeconds < 20) await Task.Delay(100);
                    if (CascaWeb.Sessao.Quedas == antes) return new JsonObject { ["erro"] = "o renderizador nao caiu" };
                    await Task.Delay(2500);
                    break;
                }
                case "barra": // o que a barra de cada live mostra (spec 048): o texto da qualidade anunciada e a largura que decide se ele aparece (palco.css, container queries)
                {
                    if (_cascaWeb == null) return new JsonObject { ["erro"] = "sem casca" };
                    string r = await _cascaWeb.ExecutarAsync("JSON.stringify([...document.querySelectorAll('.pl-barra')].filter(b=>b.offsetWidth).map(b=>({nome:b.querySelector('.pl-nome')?.textContent,largura:b.clientWidth,anunciada:b.querySelector('.pl-anunciada')?.textContent,aparece:(a=>!!a?.offsetWidth&&a.getBoundingClientRect().top<a.parentElement.getBoundingClientRect().bottom-1)(b.querySelector('.pl-anunciada'))})))");
                    return new JsonObject { ["barras"] = JsonNode.Parse(System.Text.Json.JsonSerializer.Deserialize<string>(r) ?? "[]"), ["escala"] = DeviceDpi / 96.0 };
                }
                case "telacheiaprova": // MainForm.SandboxTelaCheia.cs: telacheiaprova|<dono>|<imagem.png>
                    return await SandboxTelaCheiaAsync(a, partes.Length > 2 ? partes[2] : "");
                case "foto":
                    return SandboxFotografar(a);
                default:
                {
                    var alvos = donos.Count > 0 ? donos : PalcoSituacao().Select(l => l.Nome).Take(1).ToList();
                    if (alvos.Count == 0) return new JsonObject { ["erro"] = "o palco da casca nao tem live" };
                    var live = PalcoSituacao().FirstOrDefault(l => string.Equals(l.Nome, alvos[0], StringComparison.OrdinalIgnoreCase));
                    if (live == null) return new JsonObject { ["erro"] = $"'{alvos[0]}' nao esta no palco da casca" };
                    if (await SandboxAgirNoPalcoAsync(sub, live, alvos) is { } erro) return new JsonObject { ["erro"] = erro };
                    break;
                }
            }
        }
        catch (RecusaDaPonte r) { return new JsonObject { ["erro"] = "recusa: " + r.Frase }; }
        return SandboxEstadoPalco();
    }

    async Task<string?> SandboxAgirNoPalcoAsync(string sub, LiveNoApp live, List<string> donos)
    {
        string id = live.Id;
        switch (sub)
        {
            case "telacheia": PalcoTelaCheia(id); break;
            // em tela cheia a instância cobre um monitor de verdade e quem usa o PC pode clicar nela: o foco volta para quem o tinha
            case "sairtelacheia": if (_fullscreenStage) PalcoTelaCheia(id); await Task.Delay(500); SandboxDevolverFoco(); break;
            case "consertar": PalcoConsertar(id); break;
            case "reordenar": // minimiza, restaura e manda a janela para trás e para a frente, sem ativar: o vídeo em janela própria tem de voltar por cima
            {
                Util.Native.ShowWindow(Handle, 7 /* SW_SHOWMINNOACTIVE */); await Task.Delay(1500);
                Util.Native.ShowWindow(Handle, 4 /* SW_SHOWNOACTIVATE */); await Task.Delay(1500);
                foreach (var depois in new[] { (IntPtr)1 /* HWND_BOTTOM */, IntPtr.Zero /* HWND_TOP */ })
                    Util.Native.SetWindowPos(Handle, depois, 0, 0, 0, 0, Util.Native.SWP_NOMOVE | Util.Native.SWP_NOSIZE | Util.Native.SWP_NOACTIVATE);
                await Task.Delay(500);
                SandboxDevolverFoco(); // restaurar uma janela minimizada pode entregar o foco a ela
                break;
            }
            case "parar": PalcoParar(id); break;
            case "voltar": if (PalcoSituacao().Any(l => l.Id == id && l.Pequena)) PalcoPequena(id); break;
            case "pequena":
            {
                var frente = GetForegroundWindow();
                if (!PalcoSituacao().Any(l => l.Id == id && l.Pequena)) PalcoPequena(id);
                if (PalcoDaCasca?.JanelaPequena is { } j)
                {
                    // ela nasce num monitor de verdade (a memória é limitada à área útil): sai dali na hora e devolve o foco
                    var v = SystemInformation.VirtualScreen;
                    Util.Native.SetWindowPos(j.Handle, IntPtr.Zero, v.Left - j.Width - 1600, Math.Max(v.Top, 0) + 40, 0, 0, 0x0001 | 0x0004 | 0x0010); // NOSIZE | NOZORDER | NOACTIVATE
                    if (frente != IntPtr.Zero) SetForegroundWindow(frente);
                }
                break;
            }
            case "mpvsair": // pede ao próprio player para sair (não é encerramento forçado): o mpv pelo pipe, o ffplay pela tecla Q da janela dele
            {
                if (SandboxViewerDe(live.Nome) is not { } v) return "sem player";
                if (!v.Hospedado && v.Window.Handle != IntPtr.Zero) { v.Window.PressKey('Q'); break; }
                var ipc = typeof(Viewer).GetField("_ipc", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(v) as string;
                if (ipc == null) return "este player nao tem pipe do mpv (nao e o mpv)";
                if (!await MpvIpc.EnviarAsync(ipc, "{\"command\":[\"quit\"]}", TimeSpan.FromSeconds(3))) return "o mpv nao aceitou o quit";
                break;
            }
            case "clique": case "duploclique": case "arrastar": case "menu": case "roda":
            {
                // a rota do Windows: a janela que está sob o meio do vídeo (com o ffplay, o mouse tem de atravessá-lo) e a mensagem nela
                var (sob, peca) = SandboxSobOMouse(live);
                if (sob != "peca") return $"sob o mouse, no meio do video de {live.Nome}, esta '{sob}' e nao a peça dela";
                if (!GetWindowRect(peca, out var r)) return "sem a janela da peça";
                var meio = new Point(live.NaTela.X + live.NaTela.Width / 2 - r.Left, live.NaTela.Y + live.NaTela.Height / 2 - r.Top);
                const uint baixo = 0x201, cima = 0x202, duplo = 0x203, move = 0x200, direitoBaixo = 0x204, direitoCima = 0x205, roda = 0x20A;
                void Post(uint msg, int w, Point p) => Util.Native.PostMessage(peca, msg, (IntPtr)w, (IntPtr)((p.Y << 16) | (p.X & 0xFFFF)));
                if (sub == "arrastar")
                {
                    if (donos.Count < 2) return "uso: palco <p> arrastar <de>,<para>";
                    var para = PalcoSituacao().FirstOrDefault(l => string.Equals(l.Nome, donos[1], StringComparison.OrdinalIgnoreCase));
                    if (para == null) return $"'{donos[1]}' nao esta no palco";
                    var destino = new Point(para.NaTela.X + para.NaTela.Width / 2 - r.Left, para.NaTela.Y + para.NaTela.Height / 2 - r.Top);
                    Post(baixo, 1, meio); Post(move, 1, new Point(meio.X + 40, meio.Y + 40)); await Task.Delay(60);
                    Post(move, 1, destino); await Task.Delay(60); Post(cima, 0, destino);
                }
                else if (sub == "menu") { Post(direitoBaixo, 2, meio); Post(direitoCima, 0, meio); }
                else if (sub == "roda") // um dente para baixo; na roda o ponto vai em px de tela
                    Util.Native.PostMessage(peca, roda, (IntPtr)unchecked((int)0xFF880000), (IntPtr)(((meio.Y + r.Top) << 16) | ((meio.X + r.Left) & 0xFFFF)));
                else
                {
                    Post(baixo, 1, meio); Post(cima, 0, meio);
                    if (sub == "duploclique") { Post(duplo, 1, meio); Post(cima, 0, meio); }
                }
                await Task.Delay(150);
                break;
            }
            default: return $"palco: '{sub}' nao existe";
        }
        await Task.Delay(150);
        return null;
    }

    Viewer? SandboxViewerDe(string dono) => SandboxAssistidas(dono).Select(sid => _linkViewers.TryGetValue(sid, out var v) ? v : null).FirstOrDefault(v => v != null);

    /// <summary>O que o Windows entrega ao mouse no meio do vídeo desta live: <c>peca</c> (a dela, com a janela devolvida), <c>nada</c>, <c>outro programa</c> (a instância sem foco atrás dele) ou a classe de quem está na frente.</summary>
    (string Quem, IntPtr Janela) SandboxSobOMouse(LiveNoApp live)
    {
        if (live.NaTela.IsEmpty) return ("fora de vista", IntPtr.Zero);
        var h = WindowFromPoint(new Point(live.NaTela.X + live.NaTela.Width / 2, live.NaTela.Y + live.NaTela.Height / 2));
        if (h == IntPtr.Zero) return ("nada", h);
        var c = Control.FromHandle(h);
        if (c?.GetType().Name == "PecaDoPalco")
            return (c.GetType().GetProperty("Id")!.GetValue(c) as string == live.Id ? "peca" : "peca de outra live", h);
        // pelo processo da janela de cima: as nossas (app, faixa, janela de página) e a do player contam como falha; a de outro programa de quem usa o PC, não
        var raiz = GetAncestor(h, 2); // GA_ROOT
        Util.Native.GetWindowThreadProcessId(raiz, out uint pid);
        if (pid != Environment.ProcessId && !_linkViewers.Values.Any(v => v.Running && SandboxPidDoPlayer(v) == pid)) return ("outro programa", h);
        var nome = new System.Text.StringBuilder(64);
        GetClassName(h, nome, nome.Capacity);
        return (nome.ToString(), h);
    }

    static bool SandboxAcima(IntPtr janela, IntPtr de)
    {
        for (var a = Util.Native.GetWindow(de, Util.Native.GW_HWNDPREV); a != IntPtr.Zero; a = Util.Native.GetWindow(a, Util.Native.GW_HWNDPREV))
            if (a == janela) return true;
        return false;
    }

    static int SandboxJanelasAcima(IntPtr h)
    {
        int n = 0;
        for (var a = Util.Native.GetWindow(h, Util.Native.GW_HWNDPREV); a != IntPtr.Zero; a = Util.Native.GetWindow(a, Util.Native.GW_HWNDPREV)) n++;
        return n;
    }

    static int? SandboxPidDoPlayer(Viewer v)
    {
        var p = typeof(Viewer).GetField("_player", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(v) as System.Diagnostics.Process;
        try { return p is { HasExited: false } ? p.Id : null; } catch (InvalidOperationException) { return null; }
    }

    static JsonObject Ret(Rectangle r) => new() { ["x"] = r.X, ["y"] = r.Y, ["l"] = r.Width, ["a"] = r.Height };

    JsonObject SandboxEstadoPalco()
    {
        var lives = new JsonArray();
        var situacao = PalcoSituacao().ToDictionary(l => l.Nome, StringComparer.OrdinalIgnoreCase);
        // as ligações do app e as lives de navegador (spec 045, seção 13): o palco é o mesmo
        var vistas = _links.Values.Where(l => !l.IAmSender).Select(l => (l.SessionId, l.PeerId, l.PeerNick))
            .Concat(_assistindoWeb.Values.Select(a => (SessionId: a.Sid, a.PeerId, a.PeerNick))).ToList();
        foreach (var l in vistas)
        {
            _linkViewers.TryGetValue(l.SessionId, out var v);
            var s = situacao.GetValueOrDefault(_room?.Find(l.PeerId) is { } m ? NomeNaTela(m) : l.PeerNick);
            var lida = v is { Running: true } ? SandboxLerLive(v, s) : default;
            lives.Add(new JsonObject
            {
                ["dono"] = l.PeerNick, ["id"] = s?.Id, ["estado"] = s?.Estado, ["rodando"] = v?.Running ?? false, ["video"] = v?.VideoSeen ?? false,
                ["hospedado"] = v?.Hospedado ?? false, ["visivel"] = s?.Visivel, ["na_tela"] = s == null ? null : Ret(s.NaTela), ["tela_cheia"] = s?.TelaCheia, ["pequena"] = s?.Pequena,
                ["pid"] = v == null ? null : SandboxPidDoPlayer(v), ["quadro"] = lida.Quadro, ["cor"] = lida.Cor,
                // a janela própria do player (ffplay seguido), onde ela está de fato: para o teste conferir que cobre a peça e some junto
                ["janela"] = v is { Hospedado: false, Running: true } && !v.Window.IsHidden && v.Window.TryGetBounds(out var jr) ? Ret(jr) : null,
                ["sob_o_mouse"] = s == null ? null : SandboxSobOMouse(s).Quem,
                // a janela própria não pode ter o foco: q, espaço e o duplo clique do ffplay não agem
                ["focada"] = v is { Hospedado: false, Running: true } && GetForegroundWindow() == v.Window.Handle,
                ["volume"] = v?.Audio.Percent,
                // o mouse atravessa a janela própria, então só a ordem diz se o vídeo dela está à vista sobre o app
                ["sobre_o_app"] = v is { Hospedado: false, Running: true } ? SandboxAcima(v.Window.Handle, s?.Pequena == true ? PalcoDaCasca?.JanelaPequena?.Handle ?? Handle : Handle) : null,
                ["abaixo_da_intrusa"] = v is { Hospedado: false, Running: true } && _sandboxIntrusa != IntPtr.Zero ? SandboxAcima(_sandboxIntrusa, v.Window.Handle) : null,
                // quantas janelas estão acima dela (menor = mais à frente): prova a ordem das janelas que se sobrepõem
                ["acima"] = v is { Hospedado: false, Running: true } ? SandboxJanelasAcima(v.Window.Handle) : null,
            });
        }
        return new JsonObject
        {
            ["pessoa"] = TestRole, ["tela"] = _telaNaCasca, ["palco"] = PalcoDaCasca != null ? "web" : _playerStage != null ? "antigo" : "nenhum",
            ["reserva"] = PalcoDaCasca?.EmReserva ?? false, ["tela_cheia"] = _fullscreenStage, ["sob_pagina"] = PalcoDaCasca?.SobreAPagina ?? false,
            ["casca"] = _cascaHost.IsHandleCreated && _cascaHost.Visible ? Ret(_cascaHost.RectangleToScreen(_cascaHost.ClientRectangle)) : null,
            ["pequena_janela"] = PalcoDaCasca?.JanelaPequena is { } j ? Ret(j.Bounds) : null, ["lives"] = lives,
            // "sempre no topo" de verdade (WS_EX_TOPMOST): sem isso a janela pequena vai para trás do jogo
            ["pequena_topo"] = SandboxTopoDaPequena(),
            ["gesto"] = PalcoDaCasca?.UltimoGesto,
        };
    }

    JsonObject? SandboxTopoDaPequena()
    {
        if (PalcoDaCasca is not { JanelaPequena: { } j } p || PalcoSituacao().FirstOrDefault(l => l.Pequena) is not { } s) return null;
        static bool Topo(IntPtr h) => h != IntPtr.Zero && (Util.Native.GetWindowLongPtr(h, -20 /* GWL_EXSTYLE */).ToInt64() & 0x8 /* WS_EX_TOPMOST */) != 0;
        var v = SandboxViewerDe(s.Nome);
        return new JsonObject { ["janela"] = Topo(j.Handle), ["faixa"] = Topo(p.FaixaPequena), ["player"] = v is { Hospedado: false, Running: true } ? Topo(v.Window.Handle) : null };
    }

    // ------------------------------------------------------------------ pixels

    /// <summary>A janela inteira (PW_RENDERFULLCONTENT: compõe WebView2, D3D do mpv e o ffplay).</summary>
    static Bitmap? SandboxCapturar(IntPtr h, out Rectangle onde)
    {
        onde = Rectangle.Empty;
        if (h == IntPtr.Zero || !GetWindowRect(h, out var r) || r.Width < 32 || r.Height < 32) return null;
        onde = new Rectangle(r.Left, r.Top, r.Width, r.Height);
        var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        IntPtr hdc = g.GetHdc();
        bool ok;
        try { ok = PrintWindow(h, hdc, 2); }
        finally { g.ReleaseHdc(hdc); }
        if (ok) return bmp;
        bmp.Dispose();
        return null;
    }

    /// <summary>O que a janela sintética desenhou, lido da peça hospedada (janela do app ou a pequena) ou da janela do player (ffplay).</summary>
    (int? Quadro, string? Cor) SandboxLerLive(Viewer v, LiveNoApp? s)
    {
        if (!v.Hospedado) return SandboxLerPlayer(v);
        if (s == null || s.NaTela.IsEmpty) return default;
        var janela = s.Pequena ? PalcoDaCasca?.JanelaPequena?.Handle ?? IntPtr.Zero : Handle;
        using var bmp = SandboxCapturar(janela, out var onde);
        if (bmp == null) return default;
        // o vídeo 16:9 centralizado na peça (o mpv completa com preto)
        var p = s.NaTela;
        int l = Math.Min(p.Width, p.Height * 16 / 9), alt = l * 9 / 16;
        var video = new Rectangle(p.X + (p.Width - l) / 2 - onde.X, p.Y + (p.Height - alt) / 2 - onde.Y, l, alt);
        return SandboxDecodificar(bmp, video);
    }

    /// <summary>Os 16 blocos do contador no alto (branco = 1) e a cor de fundo (4% da largura, 40% da altura) dentro de <paramref name="video"/> (px do bitmap).</summary>
    static (int? Quadro, string? Cor) SandboxDecodificar(Bitmap bmp, Rectangle video)
    {
        if (video.Width < 64 || video.Height < 36 || !new Rectangle(0, 0, bmp.Width, bmp.Height).Contains(video)) return default;
        int quadro = 0;
        bool legivel = true;
        for (int i = 0; i < 16; i++)
        {
            var px = bmp.GetPixel(video.X + (int)((i + 0.5) * video.Width / 16), video.Y + video.Height / 16);
            int luz = (px.R + px.G + px.B) / 3;
            if (luz is > 80 and < 175) legivel = false;
            quadro = quadro << 1 | (luz >= 175 ? 1 : 0);
        }
        var c = bmp.GetPixel(video.X + video.Width / 25, video.Y + video.Height * 2 / 5);
        return (legivel ? quadro : null, $"#{c.R:X2}{c.G:X2}{c.B:X2}");
    }

    /// <summary>PNG da janela do app (ou da janela pequena, se houver), com as janelas seguidas (ffplay) por cima. Só a janela da instância de teste.</summary>
    JsonObject SandboxFotografar(string arquivo)
    {
        if (string.IsNullOrWhiteSpace(arquivo)) return new JsonObject { ["erro"] = "uso: palco <p> foto <arquivo.png>" };
        var pequena = PalcoDaCasca?.JanelaPequena;
        using var bmp = SandboxCapturar(pequena?.Handle ?? Handle, out var onde);
        if (bmp == null) return new JsonObject { ["erro"] = "nao consegui capturar a janela" };
        using (var g = Graphics.FromImage(bmp))
            foreach (var v in _linkViewers.Values.Where(v => v.Running && !v.Hospedado))
            {
                using var player = SandboxCapturar(v.Window.Handle, out var p);
                if (player != null && onde.IntersectsWith(p)) g.DrawImage(player, p.X - onde.X, p.Y - onde.Y);
            }
        bmp.Save(arquivo, ImageFormat.Png);
        return new JsonObject { ["foto"] = arquivo, ["l"] = bmp.Width, ["a"] = bmp.Height, ["pequena"] = pequena != null };
    }
}

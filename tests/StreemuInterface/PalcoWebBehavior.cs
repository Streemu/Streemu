using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using Streemu;
using Streemu.Media;
using Streemu.Ui;
using Streemu.Ui.Multistream;
using Streemu.Ui.Web;
using Streemu.Util;

/// <summary>
/// --palco-web-check [--mpv &lt;mpv.exe&gt; --ffmpeg &lt;ffmpeg.exe&gt;] (spec 048): o palco das lives na casca, com a página de verdade no WebView2, numa MainForm fora da tela e sem tomar o foco.
/// Aparecem num monitor de verdade, porque o app as põe lá: a tela cheia e a janela pequena (e, por instantes, os limites de janela do TelaCheiaLimites e o app restaurado de minimizado).
/// Sem player: o palco que nasce é o da casca, a rota é dele, nenhuma janela do palco antigo é criada e a saída não deixa nada. Com o mpv de verdade (forçado por STREEMU_TEST_PALCO_MPV=1) e uma fonte local (testsrc2 e silêncio por SRT em
/// 127.0.0.1): duas lives hospedadas nas peças que a página mediu, tela cheia, roda, troca de tela, janela pequena e a queda da casca com a live aberta; o ffplay em janela seguida
/// (com o que a denúncia vê sob o vídeo) e a queda dele, escondido, para o mpv.
/// Não prova: teclado e mouse de verdade, escala de outro monitor, a placa de vídeo do ffplay, a imagem da denúncia copiada da tela e rede. Sem o runtime da WebView2 o exe sai com 2 (PULEI).
/// </summary>
static class PalcoWebBehavior
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly List<Process> Fontes = [];
    static readonly Dictionary<Viewer, Action> Reconectar = [];
    static readonly Rectangle ForaDaTela = new(-8000, 0, 1500, 900);
    static Func<IntPtr>? hospedeiroDoCaio; // o lugar de verdade da última live aberta em janela própria, para o teste devolvê-la à peça

    public static void Run(string[] args)
    {
        string? Arg(string nome) { int i = Array.IndexOf(args, nome); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        if (!AmbienteWeb.Disponivel()) { Console.WriteLine("PULEI: o runtime da WebView2 não existe neste PC."); Environment.Exit(2); }
        Environment.SetEnvironmentVariable("STREEMU_UI", "web");
        Environment.SetEnvironmentVariable("STREEMU_TEST_CASCA_PAGINA", null);
        // o executor da bateria limpa as STREEMU_*: o ffplay sai da mesma pasta do ffmpeg da fonte (o app confere o pin)
        if (Arg("--ffmpeg") is { } caminho) Environment.SetEnvironmentVariable("STREEMU_FFMPEG_DIR", Path.GetDirectoryName(caminho));
        // as peças hospedadas (clique, duplo clique, janela pequena) são do caminho do mpv; o ffplay seguido é o caso do fim, sem hardware, e o do sandbox-palco
        Environment.SetEnvironmentVariable("STREEMU_NOSTATE", "1");
        Environment.SetEnvironmentVariable("STREEMU_TEST_PALCO_MPV", "1");
        HandleEscondidoNaoSeApaga();
        CascaWeb.ReiniciarParaTeste();
        CascaWeb.LerRecurso = RecursosWeb.Ler;
        using var form = new MainForm(true) { StartPosition = FormStartPosition.Manual, Location = ForaDaTela.Location, Size = ForaDaTela.Size, ShowInTaskbar = false, WindowState = FormWindowState.Normal };
        Exception? falha = null;
        bool completo = false;
        form.Shown += async (_, _) =>
        {
            try { Console.WriteLine("  janela aberta"); await Passos(form, Arg("--mpv"), Arg("--ffmpeg")); completo = true; }
            catch (Exception e) { falha = e; }
            finally { form.Close(); }
        };
        try { Application.Run(form); }
        finally
        {
            foreach (var f in Fontes) try { if (!f.HasExited) f.Kill(); } catch (InvalidOperationException) { }
        }
        if (falha != null) ExceptionDispatchInfo.Capture(falha).Throw(); // a pilha de onde falhou de verdade
        Check(completo, "a janela fechou antes de o teste terminar");
        Console.WriteLine("palco-web-check OK.");
    }

    /// <summary>
    /// Duas threads leem a janela do player: a que enumerou antes e não achou nada (a janela já escondida) não pode apagar o que a outra achou. A segunda leitura é feita de dentro da
    /// primeira, no pedido do PID, para a ordem ser sempre essa.
    /// </summary>
    static void HandleEscondidoNaoSeApaga()
    {
        using var janela = new SemFoco { StartPosition = FormStartPosition.Manual, Location = new Point(-9000, 0), Size = new Size(200, 200), ShowInTaskbar = false };
        PlayerWindow player = null!;
        bool outraLeu = false;
        IntPtr daOutra = 0;
        player = new PlayerWindow(() =>
        {
            if (outraLeu) return Environment.ProcessId;
            outraLeu = true; janela.Show(); daOutra = player.Handle; janela.Hide();
            return int.MaxValue; // a leitura atrasada não acha nada, tenha o processo de teste outra janela à vista ou não
        });
        var minha = player.Handle;
        Check(daOutra != 0 && daOutra == janela.Handle, "o cenário não montou: a outra leitura não achou a janela");
        Check(minha == daOutra && player.Handle == daOutra, $"a leitura atrasada apagou a janela já achada: {minha} e {player.Handle}, era {daOutra}");
        Console.WriteLine("  janela escondida continua achada: ok");
    }

    static async Task Passos(MainForm form, string? mpv, string? ffmpeg)
    {
        var host = Field<Panel>(form, "_cascaHost");
        // sem casca ainda (nenhuma tela migrada foi aberta): o palco tem de subi-la ao entrar a primeira live
        var eventos = new List<string>();
        CascaWeb.Telemetria = (tipo, dados) => { if (tipo == "palco_web") eventos.Add(dados.ToJsonString()); };
        var palco = (IPalcoDeLives)Call(form, "PalcoParaNovaLive")!;
        Check(palco.GetType().Name == "PalcoWeb", $"com a casca de pé nasceu {palco.GetType().Name}");
        Check(!typeof(PlayerStage).IsInstanceOfType(palco), "palco antigo criado");
        bool comPlayer = mpv != null && ffmpeg != null;

        if (comPlayer)
        {
            await CasosDeAbertura(form, palco, mpv!, ffmpeg!);
            eventos.Clear(); // o palco esvaziou no fim deles: o resto é outra sessão
        }
        var a = NovaLive(form, palco, mpv, ffmpeg, "Ana");
        await Ate(() => Field<bool>(form, "_cascaPaginaPronta"), 30_000, "a casca não subiu");
        await Ate(() => Field<string?>(form, "_telaNaCasca") == RotasDaCasca.Palco, 10_000, "a casca não assumiu o palco");
        SemJanelaAntiga(form);
        var casca = Field<object>(form, "_cascaWeb");
        async Task<string> Js(string script) => await (Task<string>)casca.GetType().GetMethod("ExecutarAsync", Hidden | BindingFlags.Public)!.Invoke(casca, [script])!;
        await Ate(async () => await Js("document.querySelectorAll('.pl-peca').length") == "1", 15_000, "a página não desenhou a peça");
        await TelaCheiaLimites.Conferir(form, "palco, interface nova");

        if (comPlayer)
        {
            IReadOnlyList<LiveNoApp> Situacao() => form.PalcoSituacao();
            double fator = (double)typeof(MainForm).GetProperty("PxDaPagina", Hidden)!.GetValue(form)!;
            async Task<Rectangle> NaPagina(string id)
            {
                using var r = JsonDocument.Parse(await Js($"(function(){{var e=document.querySelector('.pl-peca[data-id=\"{id}\"] .pl-video');if(!e)return null;var r=e.getBoundingClientRect();return [r.left,r.top,r.right,r.bottom]}})()"));
                if (r.RootElement.ValueKind != JsonValueKind.Array) return Rectangle.Empty;
                int V(int i) => (int)Math.Round(r.RootElement[i].GetDouble() * fator, MidpointRounding.AwayFromZero);
                var origem = host.PointToScreen(Point.Empty);
                return Rectangle.FromLTRB(origem.X + V(0), origem.Y + V(1), origem.X + V(2), origem.Y + V(3));
            }
            static bool Perto(Rectangle x, Rectangle y) => Math.Abs(x.Left - y.Left) <= 2 && Math.Abs(x.Top - y.Top) <= 2 && Math.Abs(x.Right - y.Right) <= 2 && Math.Abs(x.Bottom - y.Bottom) <= 2;
            async Task NoLugar(string oQue) => await Ate(async () =>
            {
                foreach (var l in Situacao()) if (!l.Visivel || !Perto(l.NaTela, await NaPagina(l.Id))) return false;
                return true;
            }, 10_000, $"{oQue}: {string.Join(" | ", Situacao().Select(l => $"{l.Id} {l.Estado} hospedado={l.Hospedado} visivel={l.Visivel} {l.NaTela}"))}");

            await Ate(() => Situacao() is [{ VideoVisto: true, Hospedado: true }], 30_000, "a live não abriu hospedada");
            await NoLugar("a peça não foi para o lugar da página");
            Console.WriteLine($"  hospedada: {Situacao()[0].NaTela}, escala {fator:0.###}");
            var nativo = Field<PalcoNativo>(palco, "_host");
            Check(nativo.Parent == host && host.Controls.GetChildIndex(nativo) == 0, "o vídeo não está por cima da WebView2");

            var b = NovaLive(form, palco, mpv, ffmpeg, "Bruno");
            await Ate(() => Situacao().Count == 2 && Situacao().All(l => l.VideoVisto && l.Hospedado), 30_000, "a segunda live não abriu hospedada");
            await NoLugar("duas peças fora do lugar");
            Check(!Situacao()[0].NaTela.IntersectsWith(Situacao()[1].NaTela), "as peças se sobrepõem");
            SemJanelaAntiga(form);
            Console.WriteLine($"  duas peças: {Situacao()[0].NaTela} e {Situacao()[1].NaTela}");

            // o clique de verdade: as mensagens do Windows na janela da peça, pelo PalcoNativo até a página (um clique escolhe 250 ms depois; o duplo é tela cheia e não escolhe)
            var antes = Situacao().Select(l => l.NaTela).ToArray();
            bool Mudou() => !Situacao().Select(l => l.NaTela).SequenceEqual(antes);
            var segunda = nativo.Peca(Situacao()[1].Id);
            void Mouse(int mensagem) => PostMessage(segunda, mensagem, mensagem == WM_LBUTTONUP ? 0 : 1, (20 << 16) | 20);
            Mouse(WM_LBUTTONDOWN); Mouse(WM_LBUTTONUP);
            await Task.Delay(120);
            Check(!Mudou(), "o clique escolheu a live antes da espera do duplo clique");
            await Ate(Mudou, 5_000, "o clique na peça não chegou à página");
            await NoLugar("depois do clique");
            await Task.Delay(400);
            antes = Situacao().Select(l => l.NaTela).ToArray();
            segunda = nativo.Peca(Situacao()[0].Id);
            var escolhida = Situacao()[0].Id;
            var areaAntes = (form.ClientSize, host.Bounds);
            Mouse(WM_LBUTTONDOWN); Mouse(WM_LBUTTONUP); Mouse(WM_LBUTTONDBLCLK); Mouse(WM_LBUTTONUP);
            await Ate(() => Situacao()[0] is { TelaCheia: true } && Field<bool>(form, "_fullscreenStage"), 5_000, "o duplo clique na peça não abriu a tela cheia");
            await Task.Delay(500);
            form.PalcoTelaCheia(escolhida);
            await Ate(() => !Field<bool>(form, "_fullscreenStage") && Situacao().All(l => l.Visivel), 10_000, "não saiu da tela cheia do duplo clique");
            await Task.Delay(800);
            await NoLugar("depois do duplo clique");
            Check(Situacao()[1].NaTela.Width > 2 * Situacao()[0].NaTela.Width, "o duplo clique também escolheu a live: " + string.Join(" | ", Situacao().Select(l => l.NaTela.ToString())));
            Console.WriteLine($"  área antes da tela cheia {areaAntes} e depois {(form.ClientSize, host.Bounds)}");
            Console.WriteLine("  clique e duplo clique nativos: ok");

            // o aviso do app com vídeo à vista vai na linha do topo do palco
            Call(form, "Notify", "Caio parou de transmitir.");
            await Ate(async () => (await Js("document.querySelector('.pl-aviso').textContent")).Contains("parou de transmitir"), 5_000, "o aviso não chegou ao topo do palco");
            await Ate(async () => (await Js("document.querySelector('.pl-aviso').textContent")) == "\"\"", 9_000, "o aviso não sumiu sozinho");

            string id = Situacao()[0].Id;
            form.PalcoGesto(id, GestoDaPeca.Roda, new Point(10, 10), -240);
            Check(Situacao()[0].Volume == 90, $"a roda não baixou o volume: {Situacao()[0].Volume}");

            form.PalcoTelaCheia(id);
            await Ate(() => Situacao()[0] is { TelaCheia: true, Visivel: true } l && l.NaTela == host.RectangleToScreen(host.ClientRectangle), 10_000, "a tela cheia não ocupou a janela");
            Check(Field<bool>(form, "_fullscreenStage") && !Situacao()[1].Visivel, "tela cheia deixou a outra live à vista");
            // a faixa solta cuja página morre sai do vídeo, e volta com uma página nova no próximo movimento
            var faixa = Field<Form>(palco, "_faixaCheia");
            await Ate(() => faixa.Visible && faixa.Bounds.IntersectsWith(host.RectangleToScreen(host.ClientRectangle)), 15_000, "a faixa não apareceu");
            var paginaDaFaixa = Field<object>(faixa, "_casca");
            Morrer(paginaDaFaixa, Streemu.Telemetria.MotivoDoFallbackWeb.ProcessoCaiu);
            // a página nova sobe com a janela à vista, mas longe da tela: o que não pode é a faixa ficar sobre o vídeo
            await Ate(() => !faixa.Visible || !faixa.Bounds.IntersectsWith(host.RectangleToScreen(host.ClientRectangle)), 5_000, "a faixa sem página ficou sobre o vídeo",
                () => $"visivel={faixa.Visible} em {faixa.Bounds}, mesma página={ReferenceEquals(Field<object>(faixa, "_casca"), paginaDaFaixa)}");
            form.PalcoGesto(id, GestoDaPeca.Moveu, new Point(20, 20));
            await Ate(() => faixa.Visible && faixa.Bounds.IntersectsWith(host.RectangleToScreen(host.ClientRectangle)) && !ReferenceEquals(Field<object>(faixa, "_casca"), paginaDaFaixa), 15_000, "a faixa não voltou com página nova");
            // a tela cheia acabada por fora (Esc com o foco na página, F11) chega à página na hora
            Check(await Js("document.querySelector('.pl-topo').hidden") == "true", "o topo não sumiu na tela cheia");
            Call(form, "ToggleFullscreen");
            await Ate(async () => await Js("document.querySelector('.pl-topo').hidden") == "false", 500, "a página não soube que a tela cheia acabou");
            form.PalcoTelaCheia(id);
            await Ate(() => Situacao()[0] is { TelaCheia: true }, 5_000, "não voltou à tela cheia");
            form.PalcoTelaCheia(id);
            await Ate(() => !Field<bool>(form, "_fullscreenStage") && Situacao().All(l => l.Visivel && !l.TelaCheia), 10_000, "não saiu da tela cheia");
            await NoLugar("depois da tela cheia");
            // campo de 2026-12-27: a barra lateral web ficava escondida depois da tela cheia, e sobrava só o fundo (a de sempre não se desenha com a web de pé)
            Check(Field<bool>(form, "_barraPronta"), "a barra web não estava pronta: a conferência abaixo não vale");
            await Ate(() => Field<Control>(form, "_barraHost").Visible, 1_000, "a barra lateral não voltou depois da tela cheia");

            Call(form, "ShowView", false);
            await Ate(() => Situacao().All(l => !l.Visivel) && ForaDeVista(a), 10_000, "fora do palco o vídeo continuou à vista");
            Call(form, "ShowView", true);
            await NoLugar("na volta ao palco");
            Check(!ForaDeVista(a), "a volta não religou o vídeo");

            // a queda do renderizador/recarregamento: a página nova pede o estado e reenvia o layout
            await Js("location.reload()");
            await NoLugar("depois de recarregar a página");

            b.Stop();
            await Ate(() => Situacao().Count == 1, 15_000, "a live encerrada ficou no palco");

            // sem hardware o player é o ffplay, em janela própria que segue a peça
            var c = NovaLive(form, palco, mpv, ffmpeg, "Caio", hardware: false);
            var naPeca = hospedeiroDoCaio!;
            await Ate(() => Situacao().Count == 2 && c.VideoSeen, 30_000, "o ffplay não abriu");
            await Ate(() => !c.Hospedado && c.Window.Handle != IntPtr.Zero, 10_000, $"o ffplay não ficou em janela própria: hospedado={c.Hospedado} rodando={c.Running} janela={c.Window.Handle}");
            async Task Seguida(string oQue) => await Ate(async () => !c.Window.IsHidden && c.Window.TryGetBounds(out var r) && Perto(r, await NaPagina(Situacao()[1].Id)), 10_000, $"{oQue}: {Situacao()[1]}");
            await Seguida("a janela do ffplay não seguiu a peça");
            SemJanelaAntiga(form);
            Call(form, "ShowView", false);
            await Ate(() => c.Window.IsHidden, 10_000, "a janela do ffplay ficou à vista fora do palco");
            Call(form, "ShowView", true);
            await Seguida("a janela do ffplay não voltou");
            // outro programa minimiza só o vídeo: ele volta sozinho ao lugar, sem tomar o foco nem levar o app para cima da janela que estava na frente dele
            using (var naFrente = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = form.Bounds, ShowInTaskbar = false })
            {
                SetWindowPos(naFrente.Handle, 0 /* HWND_TOP */, form.Left, form.Top, form.Width, form.Height, 0x10 /* NOACTIVATE */ | 0x40 /* SHOWWINDOW */);
                Check(Acima(naFrente.Handle, form.Handle), "o teste não conseguiu cobrir o app");
                ShowWindow(c.Window.Handle, 7 /* SW_SHOWMINNOACTIVE */);
                Check(c.Window.IsMinimized, "o teste não conseguiu minimizar o ffplay");
                await Ate(() => !c.Window.IsMinimized, 5_000, "o ffplay minimizado por fora não voltou");
                await Seguida("o ffplay minimizado por fora não voltou ao lugar");
                Check(GetForegroundWindow() != c.Window.Handle, "o ffplay restaurado tomou o foco");
                await Ate(() => Acima(naFrente.Handle, c.Window.Handle) && Acima(c.Window.Handle, form.Handle), 5_000, "o ffplay restaurado ficou fora de ordem",
                    () => $"frente sobre o app: {Acima(naFrente.Handle, form.Handle)}, frente sobre o vídeo: {Acima(naFrente.Handle, c.Window.Handle)}, vídeo sobre o app: {Acima(c.Window.Handle, form.Handle)}, dona: {GetWindow(c.Window.Handle, 4 /* GW_OWNER */) == form.Handle}, no topo: {(GetWindowLong(c.Window.Handle, -20) & 8) != 0}");
                Check(Acima(naFrente.Handle, form.Handle), "restaurar o ffplay levou o app para cima da janela da frente");
            }
            // o ffplay que reabre com o palco fora de vista nasce à vista: tem de ser escondido de novo
            Call(form, "ShowView", false);
            await Ate(() => c.Window.IsHidden, 10_000, "a janela do ffplay ficou à vista fora do palco");
            var velha = c.Window.Handle;
            var fonteVelha = Fontes[^1];
            c.Reopen(c.OpenAt, Streemu.Telemetria.GatilhoMidia.Recuperacao);
            // a fonte local atende um cliente só: a queda do player a encerra, e a nova só sobe com a porta livre
            await Ate(() => fonteVelha.HasExited, 15_000, "a fonte antiga não saiu");
            Reconectar[c]();
            await Ate(() => c.Window.Handle != IntPtr.Zero && c.Window.Handle != velha && c.Window.IsHidden, 30_000, "o ffplay reaberto ficou à vista sobre o app");
            await Task.Delay(1500);
            Check(c.Window.IsHidden, "o ffplay reaberto voltou a aparecer sobre o app");
            Call(form, "ShowView", true);
            await Seguida("o ffplay reaberto não voltou");
            // em tela cheia a janela própria fica na proporção do vídeo, dentro do app (o ffplay na placa estica)
            form.PalcoTelaCheia(Situacao()[1].Id);
            await Ate(() => Field<bool>(form, "_fullscreenStage") && !c.Window.IsHidden && c.Window.TryGetBounds(out var r) && NaProporcao(r, host.RectangleToScreen(host.ClientRectangle)), 10_000,
                "tela cheia do ffplay fora de proporção: " + Situacao()[1]);
            await Ate(() => Field<Form>(palco, "_faixaCheia") is { Visible: true } x && Acima(x.Handle, c.Window.Handle), 15_000, "a faixa da tela cheia ficou atrás do ffplay");
            form.PalcoTelaCheia(Situacao()[1].Id);
            await Ate(() => !Field<bool>(form, "_fullscreenStage"), 10_000, "não saiu da tela cheia do ffplay");
            await Seguida("o ffplay não voltou da tela cheia");
            // a página ainda pode estar repondo o topo e as peças: a área do vídeo só vale com o layout assentado
            await Ate(async () => await Js("document.querySelector('.pl-topo').hidden") == "false", 5_000, "o topo não voltou depois da tela cheia do ffplay");
            await NoLugar("o layout não assentou depois da tela cheia do ffplay");
            // denúncia: o mouse atravessa o ffplay e o WindowFromPoint devolve a peça; sem a regra da peça a imagem sairia sempre "coberta"
            Rectangle video = default;
            var nosPontos = (Func<IntPtr, bool>)Call(palco, "NosPontosDaDenuncia", Situacao()[1].Id)!;
            bool Livre(Func<IntPtr, bool>? filha) => Streemu.Ui.DenunciaCaptura.VideoLivre(c.Window.Handle, video, WindowFromPoint, h => GetAncestor(h, 2 /* GA_ROOT */), filha);
            try { await Ate(() => c.Window.TryGetClientBounds(out video) && Livre(nosPontos), 5_000, "a denúncia viu o ffplay seguido como coberto"); }
            catch (InvalidOperationException e) { throw new InvalidOperationException($"{e.Message}; vídeo {video}; {NosCincoPontos(video, nosPontos)}"); }
            Check(!Livre(null), "sem a regra da peça o teste não prova nada: o WindowFromPoint devolveu o próprio player");
            using (var cobre = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = video, ShowInTaskbar = false })
            {
                SetWindowPos(cobre.Handle, -1 /* HWND_TOPMOST */, video.X, video.Y, video.Width, video.Height, 0x10 /* NOACTIVATE */ | 0x40 /* SHOWWINDOW */);
                Check(!Livre(nosPontos), "a denúncia aceitou outra janela por cima do vídeo");
            }
            Console.WriteLine("  denúncia com o ffplay seguido: ok");

            // o ffplay escondido (palco fora de vista) cai para o mpv na peça: a marca de escondida não pode ir junto, nem tirar a live da conta do que cobre o vídeo
            Call(form, "ShowView", false);
            await Ate(() => c.Window.IsHidden, 10_000, "a janela do ffplay ficou à vista fora do palco");
            var fonteDoFfplay = Fontes[^1];
            c.UseHardware = true;
            c.Hospedeiro = naPeca;
            Definir(c, "_direct3DExecutable", mpv);
            Definir(c, "_direct3DActive", true);
            c.Reopen(c.OpenAt, Streemu.Telemetria.GatilhoMidia.Recuperacao);
            await Ate(() => fonteDoFfplay.HasExited, 15_000, "a fonte do ffplay não saiu");
            Reconectar[c]();
            await Ate(() => c.Hospedado && c.VideoSeen, 30_000, "o ffplay escondido não passou para o mpv na peça");
            Call(form, "ShowView", true);
            await NoLugar("o mpv depois do ffplay não foi para o lugar");
            CoberturaNoPalco(palco, a: Situacao()[0].Id, c: Situacao()[1].Id);
            await NoLugar("depois de conferir a cobertura");
            c.Stop();
            await Ate(() => Situacao().Count == 1, 15_000, "o ffplay encerrado ficou no palco");
            Console.WriteLine("  ffplay em janela seguida: ok");
            id = Situacao()[0].Id;
            form.PalcoPequena(id);
            await Ate(() => Situacao()[0].Pequena && Application.OpenForms.Cast<Form>().Any(f => f.GetType().Name == "JanelaPequenaDoPalco" && f.TopMost), 10_000, "a janela pequena não abriu");
            Call(form, "ShowView", false);
            await Task.Delay(500);
            Check(!ForaDeVista(a) && Situacao()[0].Visivel, "a janela pequena parou o vídeo ao sair do palco");
            Call(form, "ShowView", true);
            form.PalcoPequena(id);
            await Ate(() => !Situacao()[0].Pequena, 5_000, "não voltou da janela pequena");
            await NoLugar("depois da janela pequena");
            Check(!Application.OpenForms.Cast<Form>().Any(f => f.GetType().Name == "JanelaPequenaDoPalco"), "a janela pequena sobrou");

            // janela pequena: ela fica acima de todas as peças; a denunciada nela nunca está coberta
            form.PalcoPequena(id);
            await Ate(() => Situacao()[0].Pequena, 5_000, "não foi para a janela pequena");
            Check(!Coberto(palco, id, Situacao()[0].NaTela), "a live na janela pequena foi dada como coberta");
            Check(Coberto(palco, "nao-existe", Situacao()[0].NaTela), "uma live fora do palco não pode liberar a cópia da tela");
            form.PalcoPequena(id);
            await NoLugar("depois da janela pequena da denúncia");
            form.PalcoTelaCheia(id);
            await Ate(() => Situacao()[0] is { TelaCheia: true, Visivel: true }, 10_000, "não entrou em tela cheia");
            Check(!Coberto(palco, id, Situacao()[0].NaTela), "a live em tela cheia foi dada como coberta");
            form.PalcoTelaCheia(id);
            await Ate(() => !Field<bool>(form, "_fullscreenStage") && Situacao()[0].Visivel, 10_000, "não saiu da tela cheia");
            await NoLugar("depois da tela cheia da denúncia");

            // sem isto, um player que tivesse caído antes seria contado como falha da passagem para a tela de reserva
            await Ate(() => a.Running && Situacao() is [{ Visivel: true, VideoVisto: true }], 10_000, "o vídeo já não estava à vista antes da queda da casca",
                () => $"player={a.Running} | {string.Join(" | ", Situacao().Select(l => $"{l.Estado} hospedado={l.Hospedado} visivel={l.Visivel} visto={l.VideoVisto} {l.NaTela}"))}");
            Morrer(Field<object>(form, "_cascaWeb"), Streemu.Telemetria.MotivoDoFallbackWeb.CriarFalhou);
            var tela = Field<Control>(form, "_stageCanvas");
            await Ate(() => nativo.Parent == tela && Situacao() is [{ Visivel: true, VideoVisto: true }], 10_000, "a queda da casca não levou o vídeo para a tela de sempre",
                () => $"reserva={nativo.Parent == tela} pai={nativo.Parent?.GetType().Name ?? "nenhum"} palco={Field<bool>(form, "_stageView")} janela={form.WindowState}/{form.Visible} | {string.Join(" | ", Situacao().Select(l => $"{l.Estado} hospedado={l.Hospedado} visivel={l.Visivel} visto={l.VideoVisto} {l.NaTela}"))}");
            Check(a.Running, "a queda da casca reabriu ou encerrou o player");
            Check(!Coberto(palco, id, Situacao()[0].NaTela), "na tela de reserva a live foi dada como coberta");
            SemJanelaAntiga(form);
            Console.WriteLine("  roda, tela cheia, troca de tela, recarga, janela pequena e queda da casca: ok");
        }

        foreach (var l in form.PalcoSituacao()) form.PalcoParar(l.Id);
        if (!comPlayer) palco.GetType().GetMethod("Remove", [typeof(Viewer)])!.Invoke(palco, [a]);
        await Ate(() => palco.Count == 0, 15_000, "parar não esvaziou o palco");
        await Task.Delay(300);
        Check(!Application.OpenForms.Cast<Form>().Any(f => f.GetType().Name is "FaixaDoPalco" or "JanelaPequenaDoPalco"), "sobrou janela do palco");
        Check(eventos.Count == 1, $"o palco vazio devia gravar um evento, gravou {eventos.Count}");
        Console.WriteLine("  " + eventos[0]);
        // depois de a casca morrer, a live seguinte entra no palco de sempre, não na reserva
        if (comPlayer) Check(Call(form, "PalcoParaNovaLive") is PlayerStage, "a live nova abriu na reserva do palco web");
        if (comPlayer) Check(eventos[0].Contains("\"lives_max\":2") && eventos[0].Contains("\"hospedadas\":2") && eventos[0].Contains("\"janela_propria\":1") && eventos[0].Contains("\"casca_caiu\":true"), "o evento do palco não bate: " + eventos[0]);
        SemJanelaAntiga(form);
    }

    /// <summary>Uma live como a de um amigo: entra no palco, abre o player numa fonte local e liga os controles (sem sala nem ligação).</summary>
    static Viewer NovaLive(MainForm form, IPalcoDeLives palco, string? mpv, string? ffmpeg, string nome, bool hardware = true, Task<string?>? preparo = null, bool comSom = true)
    {
        var viewer = new Viewer { UseHardware = hardware, PrepareDirect3D = preparo != null ? () => preparo : hardware ? () => Task.FromResult(mpv) : null };
        viewer.Audio.Restore(100, false);
        palco.Add(viewer, () => nome);
        // sem lugar na janela o player abre na janela própria, como na queda para o ffplay
        if (!hardware) { hospedeiroDoCaio = viewer.Hospedeiro; viewer.Hospedeiro = () => IntPtr.Zero; }
        if (mpv != null && ffmpeg != null)
        {
            int porta = PortaUdpLivre();
            const string senha = "somente-teste-local";
            void Fonte() => Fontes.Add(Tools.Start(ffmpeg,
            [
                "-hide_banner", "-loglevel", "error", "-re", "-f", "lavfi", "-i", "testsrc2=size=1280x720:rate=60",
                .. comSom ? new[] { "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo" } : [],
                "-c:v", "libx264", "-preset", "ultrafast", "-tune", "zerolatency", "-g", "60", "-pix_fmt", "yuv420p",
                .. comSom ? new[] { "-c:a", "libopus", "-b:a", "64k" } : ["-an"],
                "-f", "mpegts",
                $"srt://127.0.0.1:{porta}?mode=listener&latency=80000&passphrase={senha}&pbkeylen=16&transtype=live",
            ], "fonte-teste", redirectStdin: false));
            Fonte();
            Reconectar[viewer] = Fonte;
            viewer.Exited += () => { };
            viewer.Start(porta, senha, 80, "palco de teste");
        }
        Ligar(palco, viewer, nome);
        return viewer;
    }

    static void Ligar(IPalcoDeLives palco, Viewer viewer, string nome)
    {
        var dados = Activator.CreateInstance(typeof(MainForm).Assembly.GetType("Streemu.Ui.Web.DadosDaLive")!,
            (Func<(string, string, DateTimeOffset?)>)(() => (nome, "Jogo de teste", null)), (Func<string>)(() => "720p 60 FPS"),
            (Func<IReadOnlyList<RosterEntry>>)(() => []), new SemMemoria(), null, null, null)!;
        palco.GetType().GetMethod("Ligar")!.Invoke(palco, [viewer, dados]);
    }

    /// <summary>A fonte da prévia: o ffmpeg de teste escrevendo MPEG-TS no lugar do encoder.</summary>
    static IDisposable? Alimentar(string ffmpeg, Stream sink)
    {
        var fonte = Tools.Start(ffmpeg,
        [
            "-hide_banner", "-loglevel", "error", "-re", "-f", "lavfi", "-i", "testsrc2=size=1280x720:rate=30",
            "-c:v", "libx264", "-preset", "ultrafast", "-tune", "zerolatency", "-g", "30", "-pix_fmt", "yuv420p", "-f", "mpegts", "pipe:1",
        ], "fonte-teste", redirectStdin: false, binaryStdout: true);
        Fontes.Add(fonte);
        _ = Task.Run(async () => { try { await fonte.StandardOutput.BaseStream.CopyToAsync(sink); } catch (IOException) { } catch (ObjectDisposedException) { } catch (InvalidOperationException) { } });
        return fonte; // sem um tap o player da prévia fecha; o processo quem encerra é a lista de fontes
    }

    /// <summary>A live que ainda está abrindo (o preparo do mpv fica na mão do teste): parar, janela pequena, queda para o ffplay, tela cheia vinda de outra tela e minimizar. E a live sem áudio.</summary>
    static async Task CasosDeAbertura(MainForm form, IPalcoDeLives palco, string mpv, string ffmpeg)
    {
        IReadOnlyList<LiveNoApp> Situacao() => form.PalcoSituacao();
        Task NoPalco() => Ate(() => Field<bool>(form, "_cascaPaginaPronta") && Field<string?>(form, "_telaNaCasca") == RotasDaCasca.Palco, 30_000, "a casca não assumiu o palco");
        static Form? Pequena() => Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.GetType().Name == "JanelaPequenaDoPalco");
        static Rectangle VideoDaPequena(Form janela) => (Rectangle)janela.GetType().GetProperty("VideoNaTela")!.GetValue(janela)!;
        async Task Encerrar(Viewer v, Func<int> fins)
        {
            form.PalcoParar(Situacao()[0].Id);
            await Ate(() => palco.Count == 0, 15_000, "parar não tirou a live do palco");
            await Task.Delay(500);
            Check(!v.Running && fins() == 1, $"parar devia dar um fim só: {fins()}, rodando={v.Running}");
        }
        (Viewer, TaskCompletionSource<string?>, Func<int>) Nova(string nome, bool comSom = true)
        {
            var espera = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var v = NovaLive(form, palco, mpv, ffmpeg, nome, preparo: espera.Task, comSom: comSom);
            int fins = 0;
            v.Exited += () => Interlocked.Increment(ref fins);
            return (v, espera, () => Volatile.Read(ref fins));
        }

        // palco cheio: a quinta live não entra (quem chama não dá o Start)
        var cheias = Enumerable.Range(0, 5).Select(_ => new Viewer()).ToArray();
        Check(cheias.Select(v => palco.Add(v)).SequenceEqual([true, true, true, true, false]), "a quinta live entrou no palco cheio");
        foreach (var v in cheias) palco.GetType().GetMethod("Remove", [typeof(Viewer)])!.Invoke(palco, [v]);
        Check(palco.Count == 0, "o palco cheio não esvaziou");
        // denúncia de peça hospedada: a mesma raiz (o app inteiro) não vale, só a própria peça ou filha dela
        var area = new Rectangle(0, 0, 320, 180);
        Check(Streemu.Ui.DenunciaCaptura.VideoLivre(1, area, _ => 9, _ => 7)
            && !Streemu.Ui.DenunciaCaptura.VideoLivre(1, area, _ => 9, _ => 7, h => h == 2)
            && Streemu.Ui.DenunciaCaptura.VideoLivre(1, area, _ => 2, _ => 7, h => h == 2), "a denúncia aceitou outra janela do app sobre o vídeo");

        // parar durante o preparo do mpv (não há processo para avisar o fim)
        var (d, esperaD, finsD) = Nova("Dani");
        await NoPalco();
        Check(palco.Count == 1 && !d.Running, "a live devia estar abrindo");
        await Encerrar(d, finsD);
        esperaD.SetResult(mpv);
        await Task.Delay(800);
        Check(!d.Running && finsD() == 1 && palco.Count == 0, "o preparo que terminou depois abriu a live parada");
        Console.WriteLine("  parar abrindo: ok");

        // janela pequena com a live ainda abrindo; o mpv nasce dentro dela
        var (e, esperaE, finsE) = Nova("Edu");
        await NoPalco();
        form.PalcoPequena(Situacao()[0].Id);
        await Ate(() => Situacao()[0].Pequena && Pequena() != null, 10_000, "a janela pequena não abriu");
        esperaE.SetResult(mpv);
        await Ate(() => Situacao() is [{ Hospedado: true, VideoVisto: true }], 30_000, "a live não abriu hospedada na janela pequena");
        var peca = Field<PalcoNativo>(palco, "_host").Peca(Situacao()[0].Id);
        Check(IsChild(Pequena()!.Handle, peca) && IsWindowVisible(peca) && Situacao()[0].NaTela == VideoDaPequena(Pequena()!), "o vídeo não foi para a janela pequena");

        // tela cheia a partir da pequena, com outra tela aberta
        Call(form, "ShowView", false);
        form.PalcoTelaCheia(Situacao()[0].Id);
        await Ate(() => Field<bool>(form, "_fullscreenStage") && Field<bool>(form, "_stageView") && Situacao() is [{ TelaCheia: true, Visivel: true, Pequena: false }] && Pequena() == null, 10_000,
            "tela cheia vinda da janela pequena: " + Situacao()[0]);
        form.PalcoTelaCheia(Situacao()[0].Id);
        await Ate(() => !Field<bool>(form, "_fullscreenStage") && Situacao()[0].Visivel, 10_000, "não saiu da tela cheia");

        // Transmitir com o palco da casca abre inteiro (nada de coluna), e a tela cheia a partir dali volta ao palco
        Call(form, "ShowView", true);
        Call(form, "OpenGoLive", false, null!);
        Check(Field<bool>(form, "_preparationView") && !Field<bool>(form, "_stageView"), "o Transmitir abriu em coluna sobre o palco da casca");
        form.PalcoPequena(Situacao()[0].Id);
        await Ate(() => Pequena() != null, 10_000, "a janela pequena não abriu no Transmitir");
        form.PalcoTelaCheia(Situacao()[0].Id);
        await Ate(() => Field<bool>(form, "_fullscreenStage") && !Field<bool>(form, "_preparationView") && Situacao() is [{ TelaCheia: true, Visivel: true }] && Pequena() == null, 10_000,
            "tela cheia vinda do Transmitir: " + Situacao()[0]);
        // em tela cheia e minimizado, pedir a tela cheia traz o palco de volta
        form.WindowState = FormWindowState.Minimized;
        await Task.Delay(300);
        form.PalcoTelaCheia(Situacao()[0].Id);
        await Ate(() => form.WindowState == FormWindowState.Maximized && Field<bool>(form, "_fullscreenStage") && Situacao() is [{ TelaCheia: true, Visivel: true }], 10_000,
            "tela cheia pedida com o app minimizado: " + Situacao()[0]);
        form.PalcoTelaCheia(Situacao()[0].Id);
        await Ate(() => !Field<bool>(form, "_fullscreenStage"), 10_000, "não saiu da tela cheia");

        // minimizar e restaurar desligam e religam o vídeo na hora (o relógio aqui é de 1 s)
        await Task.Delay(1500);
        form.WindowState = FormWindowState.Minimized;
        await Ate(() => ForaDeVista(e), 500, "minimizar não desligou o vídeo na hora");
        form.WindowState = FormWindowState.Normal;
        await Ate(() => !ForaDeVista(e), 500, "restaurar não religou o vídeo na hora");
        form.Bounds = ForaDaTela; // o ShowMain de cima liga o ShowInTaskbar (desligado só nesta janela), recria o handle e ela passa a restaurar num monitor: o resto do teste segue fora da tela
        await Encerrar(e, finsE);
        Console.WriteLine("  janela pequena abrindo, tela cheia de outra tela e minimizar: ok");

        // o mpv não veio e caiu para o ffplay com a pequena aberta: janela própria sobre ela, com a faixa de arrasto
        var (f, esperaF, finsF) = Nova("Fabi");
        await NoPalco();
        form.PalcoPequena(Situacao()[0].Id);
        await Ate(() => Pequena() != null, 10_000, "a janela pequena não abriu");
        int topo = Pequena()!.Padding.Top;
        esperaF.SetResult(null);
        await Ate(() => f.Window.Handle != IntPtr.Zero && f.VideoSeen && Pequena() is { } q && q.Padding.Top > topo && !f.Window.IsHidden && f.Window.TryGetBounds(out var r) && NaProporcao(r, VideoDaPequena(q)), 30_000,
            "a queda para o ffplay na janela pequena: " + Situacao()[0], () => Estado(f));
        // a janela própria fica acima da dona (que é TopMost), e deixa de ser TopMost na volta
        await Ate(() => Pequena() is { } q && Acima(f.Window.Handle, q.Handle), 5_000, "o ffplay ficou atrás da janela pequena", () => Estado(f));
        // a faixa some sozinha com o mouse parado: num PC ocupado ela já podia ter saído quando a conferência chega aqui
        form.PalcoGesto(Situacao()[0].Id, GestoDaPeca.Moveu, new Point(20, 20));
        await Ate(() => Pequena() is { } q && Field<Form>(palco, "_faixaPequena") is { Visible: true } x && x.Bounds.IntersectsWith(q.Bounds) && Acima(x.Handle, f.Window.Handle), 15_000,
            "a faixa da janela pequena ficou atrás do ffplay", () => Estado(f) + (Field<Form>(palco, "_faixaPequena") is { } x ? $", faixa visível={x.Visible} em {x.Bounds}, acima do vídeo={Acima(x.Handle, f.Window.Handle)}" : ", sem faixa"));
        // o "sempre no topo" do player ainda na fila e uma janela comum logo acima dele: ordenar a faixa ali a tirava do topo e levava a janela pequena junto (para trás do jogo)
        {
            var faixa = Field<Form>(palco, "_faixaPequena");
            using var intrusa = new SemFoco { StartPosition = FormStartPosition.Manual, Location = new Point(-9000, 0), Size = new Size(200, 200), ShowInTaskbar = false };
            const uint parada = 0x1 | 0x2 | 0x10; // sem mover, sem tamanho, sem ativar
            intrusa.Show();
            IntPtr player = f.Window.Handle, pequena = Pequena()!.Handle;
            // tudo na mesma volta da tela, para o relógio do palco não repor a ordem no meio; solta da dona, sair do topo não a leva junto
            SetWindowLongPtr(player, -8 /* GWLP_HWNDPARENT */, 0);
            SetWindowPos(player, -2 /* NOTOPMOST */, 0, 0, 0, 0, parada);
            SetWindowPos(intrusa.Handle, 0 /* TOP */, 0, 0, 0, 0, parada);
            SetWindowPos(player, intrusa.Handle, 0, 0, 0, 0, parada);
            bool Topo(IntPtr h) => (GetWindowLong(h, -20) & 0x8) != 0;
            Check(!Topo(player) && Topo(faixa.Handle) && Topo(pequena), $"o cenário não montou: player={Topo(player)} faixa={Topo(faixa.Handle)} pequena={Topo(pequena)}");
            Call(palco, "OrdenarFaixas");
            bool faixaNoTopo = Topo(faixa.Handle), pequenaNoTopo = Topo(pequena);
            SetWindowLongPtr(player, -8, pequena);
            SetWindowPos(player, -1 /* TOPMOST */, 0, 0, 0, 0, parada | 0x200);
            Check(faixaNoTopo && pequenaNoTopo, $"a faixa tirou a janela pequena do topo: faixa={faixaNoTopo} pequena={pequenaNoTopo}");
        }
        PostMessage(Pequena()!.Handle, 0x100 /* WM_KEYDOWN */, (int)Keys.M, 0);
        await Ate(() => f.Audio.Muted, 5_000, "o M com o foco na janela pequena não silenciou");
        f.Audio.ToggleMuted();
        PostMessage(Pequena()!.Handle, 0x100, (int)Keys.Escape, 0);
        await Ate(() => Pequena() == null && (GetWindowLong(f.Window.Handle, -20) & 0x8) == 0, 5_000, "o Esc não voltou da janela pequena, ou o ffplay seguiu sempre no topo");
        await Encerrar(f, finsF);
        Console.WriteLine("  queda para o ffplay na janela pequena: ok");

        // sem áudio a linha de estado do mpv não muda: voltar de outra tela não pode reabrir o player
        var (g, esperaG, finsG) = Nova("Gabi", comSom: false);
        esperaG.SetResult(mpv);
        await NoPalco();
        await Ate(() => Situacao() is [{ Hospedado: true, VideoVisto: true }], 30_000, "a live sem áudio não abriu");
        int Pid() => Field<Process?>(g, "_player")?.Id ?? 0;
        int antes = Pid();
        await Task.Delay(1500);
        Call(form, "ShowView", false);
        await Ate(() => ForaDeVista(g), 5_000, "outra tela não desligou o vídeo");
        await Task.Delay(1000);
        Call(form, "ShowView", true);
        await Task.Delay(8000); // o prazo do quadro depois de religar é de 5 s
        Check(antes != 0 && Pid() == antes && g.VideoSeen, $"a live sem áudio reabriu na volta: processo {antes} e depois {Pid()}");
        await Encerrar(g, finsG);
        Console.WriteLine("  sem áudio volta sem reabrir: ok");

        // o que a falha precisa dizer quando a espera é por algo da janela pequena
        string Estado(Viewer v) => $"janela pequena {(Pequena() == null ? "sumiu" : "aberta")}, player {(v.Running ? "rodando" : "parado")}";

        // a prévia da própria live na janela pequena: o ffplay deixa o mouse passar, então a peça tem de ir junto (sem ela os gestos não chegam)
        var previa = new Viewer { UseHardware = false };
        palco.Add(previa, () => "Você");
        previa.StartLocal(sink => Alimentar(ffmpeg, sink), "palco de teste — minha live");
        Ligar(palco, previa, "Você");
        await NoPalco();
        await Ate(() => previa.VideoSeen && previa.Window.Handle != IntPtr.Zero, 30_000, "a prévia não abriu");
        string idPrevia = Situacao()[0].Id;
        form.PalcoPequena(idPrevia);
        await Ate(() => Pequena() != null, 10_000, "a prévia não foi para a janela pequena");
        SetWindowPos(Pequena()!.Handle, 0, -8000, 100, 0, 0, 0x1 /* NOSIZE */ | 0x4 /* NOZORDER */ | 0x10 /* NOACTIVATE */);
        var nativo = Field<PalcoNativo>(palco, "_host");
        var pecaDaPrevia = nativo.Peca(idPrevia);
        await Ate(() => Pequena() is { } q && IsChild(q.Handle, pecaDaPrevia) && IsWindowVisible(pecaDaPrevia) && Situacao()[0].NaTela is { IsEmpty: false } r && !previa.Hospedado
            && WindowFromPoint(new Point(r.X + r.Width / 2, r.Y + r.Height / 2)) == pecaDaPrevia, 10_000, "sob o mouse, no meio da prévia na janela pequena, não está a peça dela: " + (Situacao().Count > 0 ? Situacao()[0].ToString() : "palco vazio"), () => Estado(previa));
        PostMessage(pecaDaPrevia, WM_LBUTTONDOWN, 1, (20 << 16) | 20); PostMessage(pecaDaPrevia, WM_LBUTTONUP, 0, (20 << 16) | 20);
        PostMessage(pecaDaPrevia, WM_LBUTTONDBLCLK, 1, (20 << 16) | 20); PostMessage(pecaDaPrevia, WM_LBUTTONUP, 0, (20 << 16) | 20);
        // o duplo clique age como nas outras lives: a página leva para a tela cheia, e a peça volta da janela pequena
        await Ate(() => (string?)palco.GetType().GetProperty("UltimoGesto", Hidden)!.GetValue(palco) == "DuploClique:" + idPrevia, 5_000, "o duplo clique na prévia não chegou ao palco");
        await Ate(() => Field<bool>(form, "_fullscreenStage") && Pequena() == null && IsChild(nativo.Handle, pecaDaPrevia) && Situacao() is [{ TelaCheia: true }], 10_000, "o duplo clique na prévia não agiu: " + Situacao()[0]);
        form.PalcoTelaCheia(idPrevia);
        await Ate(() => !Field<bool>(form, "_fullscreenStage"), 10_000, "não saiu da tela cheia da prévia");
        form.PalcoParar(idPrevia);
        await Ate(() => palco.Count == 0, 15_000, "parar não tirou a prévia do palco");
        Console.WriteLine("  prévia na janela pequena recebe o mouse: ok");
    }

    static bool Coberto(IPalcoDeLives palco, string id, Rectangle video) => (bool)Call(palco, "CobertoPorOutraPeca", id, video)!;

    /// <summary>
    /// Duas peças sobrepostas, como na Janelinha (a primeira é a de baixo), postas e conferidas na mesma volta da tela, para a página não mandar outro layout no meio. Só a de baixo está
    /// coberta, nas duas ordens.
    /// </summary>
    static void CoberturaNoPalco(IPalcoDeLives palco, string a, string c)
    {
        var campo = palco.GetType().GetField("_layout", Hidden)!;
        var antes = campo.GetValue(palco)!;
        var tipoDoLayout = antes.GetType();
        var tipoDaPeca = typeof(MainForm).Assembly.GetType("Streemu.Ui.Web.PecaPedida")!;
        var grande = new Rectangle(0, 0, 640, 360);
        var miniatura = new Rectangle(500, 280, 160, 90);
        var host = Field<PalcoNativo>(palco, "_host");
        foreach (var (baixo, cima) in new[] { (a, c), (c, a) })
        {
            var pecas = Array.CreateInstance(tipoDaPeca, 2);
            pecas.SetValue(Activator.CreateInstance(tipoDaPeca, baixo, grande, false), 0);
            pecas.SetValue(Activator.CreateInstance(tipoDaPeca, cima, miniatura, true), 1);
            campo.SetValue(palco, Activator.CreateInstance(tipoDoLayout, 0, "teste", pecas));
            Call(palco, "Relayout");
            Check(Coberto(palco, baixo, host.RetanguloNaTela(baixo)), $"a miniatura {cima} sobre a live {baixo} não recusou a cópia da tela");
            Check(!Coberto(palco, cima, host.RetanguloNaTela(cima)), $"a miniatura {cima}, por cima, foi dada como coberta");
        }
        campo.SetValue(palco, antes);
        Call(palco, "Relayout");
    }

    /// <summary>O que o Windows diz sob cada ponto que a denúncia confere: classe e PID, nunca o título (pode ter dado pessoal).</summary>
    static string NosCincoPontos(Rectangle v, Func<IntPtr, bool> vale) => string.Join(" | ", new[]
    {
        new Point(v.X + v.Width / 2, v.Y + v.Height / 2), new Point(v.X + v.Width / 4, v.Y + v.Height / 4), new Point(v.X + v.Width * 3 / 4, v.Y + v.Height / 4),
        new Point(v.X + v.Width / 4, v.Y + v.Height * 3 / 4), new Point(v.X + v.Width * 3 / 4, v.Y + v.Height * 3 / 4),
    }.Select(p =>
    {
        var h = WindowFromPoint(p);
        var classe = new System.Text.StringBuilder(128);
        if (h != 0) GetClassName(h, classe, classe.Capacity);
        GetWindowThreadProcessId(h, out uint pid);
        return $"{p}: {(h == 0 ? "nada" : classe.ToString())} pid={pid} vale={h != 0 && vale(h)}";
    }));

    /// <summary>Janela do teste que aparece sem ativar: não tira o foco de quem está usando o PC.</summary>
    sealed class SemFoco : Form { protected override bool ShowWithoutActivation => true; }

    static void Definir(object alvo, string nome, object? valor) => alvo.GetType().GetField(nome, Hidden)!.SetValue(alvo, valor);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder nome, int tamanho);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

    /// <summary>A página morre como numa queda de verdade (o aviso ao dono inclusive).</summary>
    static void Morrer(object casca, Streemu.Telemetria.MotivoDoFallbackWeb motivo) => casca.GetType().GetMethod("Falhar", Hidden)!.Invoke(casca, [motivo, null]);

    static bool Acima(IntPtr janela, IntPtr de)
    {
        for (var h = GetWindow(de, 3 /* GW_HWNDPREV */); h != IntPtr.Zero; h = GetWindow(h, 3))
            if (h == janela) return true;
        return false;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, int cmd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int indice);

    static bool NaProporcao(Rectangle r, Rectangle dentro) => dentro.Contains(r) && Math.Abs(r.Width - r.Height * 16.0 / 9) <= 3 && (r.Width >= dentro.Width - 3 || r.Height >= dentro.Height - 3);

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsChild(IntPtr pai, IntPtr filho);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point ponto);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint qual);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr depois, int x, int y, int cx, int cy, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int comando);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int indice, IntPtr valor);

    sealed class SemMemoria : IMiniPlayerStore
    {
        public Rectangle? Load() => null;
        public void Save(Rectangle bounds) { }
    }

    const int WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_LBUTTONDBLCLK = 0x203;
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int mensagem, nint w, nint l);

    static int PortaUdpLivre()
    {
        using var s = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)s.Client.LocalEndPoint!).Port;
    }

    static bool ForaDeVista(Viewer v) => (bool)typeof(Viewer).GetField("_foraDeVista", Hidden)!.GetValue(v)!;

    static void SemJanelaAntiga(MainForm form)
    {
        var antigas = Application.OpenForms.Cast<Form>().Where(f => f.GetType().Name is "PlayerOverlay" or "LiveHeaderOverlay" or "QualityPillOverlay").Select(f => f.GetType().Name).ToList();
        Check(antigas.Count == 0, "o palco antigo criou janela: " + string.Join(", ", antigas));
    }

    static object? Call(object alvo, string nome, params object[] args) => alvo.GetType().GetMethod(nome, Hidden | BindingFlags.Public)!.Invoke(alvo, args);
    static T Field<T>(object alvo, string nome) => (T)alvo.GetType().GetField(nome, Hidden)!.GetValue(alvo)!;
    static void Check(bool ok, string oQue) { if (!ok) throw new InvalidOperationException(oQue); }

    static Task Ate(Func<bool> ok, int ms, string oQue) => Ate(() => Task.FromResult(ok()), ms, oQue);

    static Task Ate(Func<bool> ok, int ms, string oQue, Func<string> detalhe) => Ate(() => Task.FromResult(ok()), ms, oQue, detalhe);

    static async Task Ate(Func<Task<bool>> ok, int ms, string oQue, Func<string>? detalhe = null)
    {
        var relogio = Stopwatch.StartNew();
        while (!await ok())
        {
            if (relogio.ElapsedMilliseconds >= ms) Check(false, detalhe == null ? oQue : $"{oQue} ({detalhe()})");
            await Task.Delay(50);
        }
    }
}

using System.Diagnostics;
using System.Drawing;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Streemu.Media;
using Streemu.Ui.Web;
using Streemu.Util;

// O palco das lives na casca web (PalcoNativo) e o player hospedado nele. Todas as janelas ficam FORA DA TELA e sem ativar; o mouse é simulado por mensagem de janela.
// Sem argumentos de player: só o host (peças, região, mover, gestos, vazamento). Com --mpv <mpv.exe> --ffmpeg <ffmpeg.exe>: o mpv de verdade tocando uma fonte local
// gerada (testsrc2 + silêncio: nada a ouvir), por SRT em 127.0.0.1, sem túnel, conta, Discord nem captura.
static class Program
{
    static readonly List<string> Linhas = [];
    static int _falhas;

    [STAThread]
    static int Main(string[] args)
    {
        string? Arg(string nome) => Array.IndexOf(args, nome) is var i && i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        string? mpv = Arg("--mpv"), ffmpeg = Arg("--ffmpeg"), saida = Arg("--saida");
        ApplicationConfiguration.Initialize();
        var janela = new JanelaFora { ClientSize = new Size(1280, 720) };
        janela.Shown += async (_, _) =>
        {
            try
            {
                if (mpv != null && ffmpeg != null) await ComPlayer(janela, mpv, ffmpeg);
                else await SoHost(janela);
            }
            catch (Exception e) { Registrar(false, "palco-inesperado", e.ToString().Replace('\n', ' ')); }
            finally { janela.Close(); }
        };
        Application.Run(janela);
        if (saida != null) File.WriteAllLines(saida, Linhas);
        return _falhas == 0 ? 0 : 1;
    }

    static void Registrar(bool ok, string nome, string detalhe = "")
    {
        if (!ok) _falhas++;
        var linha = (ok ? "OK    " : "FALHA ") + nome + (detalhe.Length > 0 ? ": " + detalhe : "");
        Linhas.Add(linha);
        Console.WriteLine(linha);
    }

    static async Task Caso(string nome, Func<Task> corpo)
    {
        try { await corpo(); Registrar(true, nome); }
        catch (Exception e) { Registrar(false, nome, e.Message); }
    }

    static void Exigir(bool condicao, string erro) { if (!condicao) throw new Exception(erro); }

    static async Task Ate(Func<bool> condicao, string oQue, int ms = 8000)
    {
        var r = Stopwatch.StartNew();
        while (!condicao())
        {
            Exigir(r.ElapsedMilliseconds < ms, "não aconteceu a tempo: " + oQue);
            await Task.Delay(20);
        }
    }

    static bool Perto(Rectangle a, Rectangle b, int folga = 1) =>
        Math.Abs(a.X - b.X) <= folga && Math.Abs(a.Y - b.Y) <= folga && Math.Abs(a.Width - b.Width) <= folga && Math.Abs(a.Height - b.Height) <= folga;

    /// <summary>Retângulo real da janela em coordenadas do cliente do pai dado.</summary>
    static Rectangle NoCliente(IntPtr h, Control pai)
    {
        Exigir(GetWindowRect(h, out var r), "GetWindowRect falhou");
        return pai.RectangleToClient(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom));
    }

    static Rectangle CaixaDaRegiao(Control c)
    {
        var rgn = CreateRectRgn(0, 0, 0, 0);
        try
        {
            if (GetWindowRgn(c.Handle, rgn) <= 1) return Rectangle.Empty; // erro ou região vazia
            GetRgnBox(rgn, out var r);
            return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        }
        finally { DeleteObject(rgn); }
    }

    static PalcoNativo NovoPalco(Form janela)
    {
        var palco = new PalcoNativo { Bounds = new Rectangle(0, 0, 1280, 720) };
        janela.Controls.Add(palco);
        _ = palco.Handle;
        return palco;
    }

    // ------------------------------------------------------------------ host, sem player

    static async Task SoHost(JanelaFora janela)
    {
        var palco = NovoPalco(janela);
        var a = new Rectangle(10, 20, 600, 340);
        var b = new Rectangle(640, 20, 600, 340);

        await Caso("palco-peca-nasce-escondida", () =>
        {
            var h = palco.Peca("a");
            Exigir(h != IntPtr.Zero && IsWindow(h), "sem HWND");
            Exigir(!IsWindowVisible(h), "peça sem layout apareceu");
            Exigir(palco.Peca("a") == h, "a segunda chamada criou outra janela");
            Exigir(CaixaDaRegiao(palco).IsEmpty, "host sem peça visível cobre a página: " + CaixaDaRegiao(palco));
            return Task.CompletedTask;
        });

        await Caso("palco-aplicar-posiciona-e-recorta", () =>
        {
            var ha = palco.Peca("a"); var hb = palco.Peca("b");
            palco.Aplicar([new("a", a, true), new("b", b, true)]);
            Exigir(IsWindowVisible(ha) && IsWindowVisible(hb), "peças não apareceram");
            Exigir(Perto(NoCliente(ha, palco), a), "a fora do lugar: " + NoCliente(ha, palco));
            Exigir(Perto(NoCliente(hb, palco), b), "b fora do lugar: " + NoCliente(hb, palco));
            Exigir(Perto(CaixaDaRegiao(palco), Rectangle.Union(a, b), 0), "região: " + CaixaDaRegiao(palco));
            Exigir(!palco.Region!.IsVisible(new Point(625, 100)), "o vão entre as peças está coberto (a página não é clicável ali)");
            Exigir(palco.Region!.IsVisible(new Point(100, 100)), "a peça está fora da região");
            Exigir(Perto(palco.RetanguloNaTela("a"), palco.RectangleToScreen(a)), "RetanguloNaTela: " + palco.RetanguloNaTela("a"));
            Exigir(palco.RetanguloNaTela("nao-existe").IsEmpty, "id desconhecido devolveu retângulo");
            return Task.CompletedTask;
        });

        await Caso("palco-sem-mudanca-nao-reposiciona", () =>
        {
            int antes = palco.Reposicionamentos;
            for (int i = 0; i < 20; i++) palco.Aplicar([new("a", a, true), new("b", b, true)]);
            Exigir(palco.Reposicionamentos == antes, $"reposicionou {palco.Reposicionamentos - antes} vezes sem mudança");
            palco.Aplicar([new("a", a with { Width = 500 }, true), new("b", b, true)]);
            Exigir(palco.Reposicionamentos == antes + 1, "uma mudança devia ser um lote só");
            palco.Aplicar([new("a", a, true), new("b", b, true)]);
            return Task.CompletedTask;
        });

        await Caso("palco-escondida-continua-escondida", () =>
        {
            var ha = palco.Peca("a"); var hb = palco.Peca("b");
            palco.Aplicar([new("a", a, true), new("b", b, false)]);
            Exigir(IsWindowVisible(ha) && !IsWindowVisible(hb), "b devia estar escondida");
            Exigir(Perto(CaixaDaRegiao(palco), a, 0), "região com peça escondida: " + CaixaDaRegiao(palco));
            palco.Visible = false; palco.Visible = true;
            Exigir(IsWindowVisible(ha) && !IsWindowVisible(hb), "esconder e mostrar o host trouxe a peça escondida de volta");
            palco.Aplicar([]);
            Exigir(!IsWindowVisible(ha) && !IsWindowVisible(hb), "layout vazio não escondeu tudo");
            Exigir(CaixaDaRegiao(palco).IsEmpty, "layout vazio deixou região: " + CaixaDaRegiao(palco));
            return Task.CompletedTask;
        });

        await Caso("palco-pedido-antes-da-peca", () =>
        {
            var c = new Rectangle(100, 400, 320, 180);
            palco.Aplicar([new("c", c, true)]);
            Exigir(Perto(palco.RetanguloNaTela("c"), palco.RectangleToScreen(c)), "sem peça, o retângulo pedido devia valer");
            var h = palco.Peca("c");
            Exigir(IsWindowVisible(h) && Perto(NoCliente(h, palco), c), "a peça não nasceu no lugar: " + NoCliente(h, palco));
            Exigir(Perto(CaixaDaRegiao(palco), c, 0), "região: " + CaixaDaRegiao(palco));
            palco.Remover("c");
            return Task.CompletedTask;
        });

        await Caso("palco-ordem-da-lista-empilha", () =>
        {
            var grande = new Rectangle(0, 0, 800, 450);
            var mini = new Rectangle(560, 300, 220, 124);
            var mini2 = new Rectangle(330, 300, 220, 124);
            var hg = palco.Peca("a"); var hm = palco.Peca("b");
            // de cima para baixo, só as três do teste
            string Pilha(IntPtr h3 = default)
            {
                var nomes = new List<string>();
                for (var h = GetWindow(palco.Handle, GW_CHILD); h != IntPtr.Zero; h = GetWindow(h, GW_HWNDNEXT))
                    if (h == hg) nomes.Add("a"); else if (h == hm) nomes.Add("b"); else if (h == h3) nomes.Add("m");
                return string.Join(",", nomes);
            }
            palco.Aplicar([new("a", grande, true), new("b", mini, true)]);
            Exigir(Pilha() == "b,a", "a miniatura devia estar por cima: " + Pilha());
            int antes = palco.Reposicionamentos;
            palco.Aplicar([new("a", grande, true), new("b", mini, true)]);
            Exigir(palco.Reposicionamentos == antes, "reordenou sem a ordem mudar");
            palco.Aplicar([new("b", mini, true), new("a", grande, true)]);
            Exigir(Pilha() == "a,b" && palco.Reposicionamentos == antes + 1, $"troca de ordem num lote só: {Pilha()}, lotes {palco.Reposicionamentos - antes}");
            Exigir(Perto(NoCliente(hg, palco), grande) && Perto(NoCliente(hm, palco), mini), "reordenar mexeu no lugar");

            // peça que nasce depois do layout entra no lugar dela na pilha
            palco.Aplicar([new("a", grande, true), new("m", mini2, true), new("b", mini, true)]);
            var h3 = palco.Peca("m");
            Exigir(Pilha(h3) == "b,m,a", "peça nova fora da ordem: " + Pilha(h3));
            antes = palco.Reposicionamentos;
            palco.Aplicar([new("a", grande, true), new("m", mini2, true), new("b", mini, true)]);
            Exigir(palco.Reposicionamentos == antes, "a peça nova deixou a ordem por acertar");

            // quem volta da janela pequena também
            using var fora = new JanelaFora();
            fora.Show();
            palco.MoverPara("b", fora);
            palco.Devolver("b");
            Exigir(Pilha(h3) == "b,m,a", "a peça devolvida perdeu o lugar na pilha: " + Pilha(h3));
            palco.Remover("m");
            palco.Aplicar([new("a", a, true), new("b", b, true)]);
            return Task.CompletedTask;
        });

        await Caso("palco-peca-de-outra-thread", async () =>
        {
            var daTela = palco.Peca("a");
            Exigir(await Task.Run(() => palco.Peca("a")) == daTela, "outra thread recebeu outro HWND");
            var nova = await Task.Run(() => palco.Peca("d"));
            Exigir(nova != IntPtr.Zero && GetParent(nova) == palco.Handle, "peça criada a pedido de outra thread não é filha do host");
            palco.Remover("d");
            Exigir(!IsWindow(nova), "Remover não destruiu a janela");
            palco.Remover("d"); palco.Remover("nunca-existiu");
        });

        await Caso("palco-pedido-de-outra-thread-cancelado", async () =>
        {
            // a tela ocupada (sem bombear mensagens): o pedido de outra thread fica na fila
            var porRemover = Task.Run(() => palco.Peca("p1"));
            Thread.Sleep(300);
            palco.Remover("p1");
            Exigir(await porRemover == IntPtr.Zero, "Remover não cancelou o pedido pendente");
            int filhos = palco.Controls.Count;
            var estourado = Task.Run(() => palco.Peca("p2"));
            Thread.Sleep(2600); // passa do prazo de 2 s do pedido
            await Task.Delay(100);
            Exigir(await estourado == IntPtr.Zero, "o pedido estourado devolveu janela");
            Exigir(palco.Controls.Count == filhos, $"sobrou peça órfã ({palco.Controls.Count - filhos})");
            var viva = await Task.Run(() => palco.Peca("p1"));
            Exigir(viva != IntPtr.Zero, "um pedido novo depois de Remover não criou a peça");
            palco.Remover("p1");
        });

        await Caso("palco-dpi-e-tamanho-refazem-o-pedido", async () =>
        {
            palco.Aplicar([new("a", a, true), new("b", b, true)]);
            var ha = palco.Peca("a");
            void Baguncar() => SetWindowPos(ha, IntPtr.Zero, 3, 3, 100, 100, 0x14 /* NOZORDER | NOACTIVATE */);
            Baguncar();
            SendMessage(palco.Handle, 0x2E3 /* WM_DPICHANGED_AFTERPARENT */, 0, 0);
            await Ate(() => Perto(NoCliente(ha, palco), a), "a peça voltar ao lugar pedido depois do DPI", 2000);
            Exigir(Perto(CaixaDaRegiao(palco), Rectangle.Union(a, b), 0), "região depois do DPI: " + CaixaDaRegiao(palco));
            Baguncar();
            palco.Size = new Size(1300, 740);
            Exigir(Perto(NoCliente(ha, palco), a), "o tamanho do host mudou e o pedido não foi refeito: " + NoCliente(ha, palco));
            Exigir(Perto(CaixaDaRegiao(palco), Rectangle.Union(a, b), 0), "região depois do tamanho: " + CaixaDaRegiao(palco));
            palco.Size = new Size(1280, 720);
            palco.Remover("b");
            palco.Size = new Size(1281, 720);
            Exigir(palco.RetanguloNaTela("b").IsEmpty, "refazer o pedido trouxe de volta a peça removida");
            palco.Size = new Size(1280, 720);
            palco.Peca("b");
        });

        await Caso("palco-mover-e-devolver", () =>
        {
            palco.Aplicar([new("a", a, true), new("b", b, true)]);
            var h = palco.Peca("a");
            using var pequena = new JanelaFora { ClientSize = new Size(320, 180) };
            pequena.Show();
            palco.MoverPara("a", pequena);
            Exigir(palco.Peca("a") == h, "o HWND mudou ao mover");
            Exigir(GetParent(h) == pequena.Handle, "a peça não mudou de pai");
            Exigir(IsWindowVisible(h) && Perto(NoCliente(h, pequena), pequena.ClientRectangle), "não ocupou a janela: " + NoCliente(h, pequena));
            Exigir(Perto(CaixaDaRegiao(palco), b, 0), "a região ainda cobre o lugar da peça que saiu: " + CaixaDaRegiao(palco));
            pequena.ClientSize = new Size(480, 270);
            Exigir(Perto(NoCliente(h, pequena), pequena.ClientRectangle), "não acompanhou o tamanho: " + NoCliente(h, pequena));
            var novo = a with { Y = 40 };
            palco.Aplicar([new("a", novo, true), new("b", b, true)]);
            Exigir(Perto(NoCliente(h, pequena), pequena.ClientRectangle), "o layout mexeu na peça que está fora");
            palco.Devolver("a");
            Exigir(GetParent(h) == palco.Handle && Perto(NoCliente(h, palco), novo), "não voltou para o último lugar pedido: " + NoCliente(h, palco));
            Exigir(IsWindowVisible(h), "voltou escondida");
            palco.Devolver("a"); // quem não saiu não muda
            Exigir(GetParent(h) == palco.Handle, "Devolver repetido mexeu no pai");
            return Task.CompletedTask;
        });

        await Caso("palco-janela-pequena-fechada-sem-devolver", () =>
        {
            var h = palco.Peca("a");
            var pequena = new JanelaFora { ClientSize = new Size(320, 180) };
            pequena.Show();
            palco.MoverPara("a", pequena);
            pequena.Close(); // Close de janela sem dono dispõe os filhos
            pequena.Dispose();
            Exigir(IsWindow(h), "a peça morreu junto com a outra janela (o mpv morreria)");
            Exigir(GetParent(h) == palco.Handle, "a peça não voltou para o host");
            return Task.CompletedTask;
        });

        await Caso("palco-gestos", async () =>
        {
            palco.Aplicar([new("a", a, true), new("b", b, true)]);
            var h = palco.Peca("a");
            var gestos = new List<(string Id, GestoDaPeca Tipo, Point Ponto, int Roda)>();
            void Ouvir(string id, GestoDaPeca t, Point p, int r) => gestos.Add((id, t, p, r));
            palco.Gesto += Ouvir;
            try
            {
                string Tipos() => string.Join(",", gestos.Where(g => g.Tipo != GestoDaPeca.Moveu).Select(g => g.Tipo));
                void Manda(int msg, int w, int x, int y) => SendMessage(h, msg, w, Lp(x, y));

                await Task.Delay(150);
                Manda(WM_MOUSEMOVE, 0, 40, 50);
                for (int i = 1; i <= 50; i++) Manda(WM_MOUSEMOVE, 0, 40 + i, 50);
                Exigir(gestos.Count(g => g.Tipo == GestoDaPeca.Moveu) == 1, $"Moveu sem freio: {gestos.Count} em rajada");
                await Task.Delay(150);
                Manda(WM_MOUSEMOVE, 0, 91, 50); // mesmo ponto de antes: não é movimento
                Manda(WM_MOUSEMOVE, 0, 91, 50);
                Exigir(gestos.Count(g => g.Tipo == GestoDaPeca.Moveu) <= 2, "Moveu repetiu parado");

                gestos.Clear();
                Manda(WM_LBUTTONDOWN, MK_LBUTTON, 30, 40); Manda(WM_LBUTTONUP, 0, 30, 40);
                Exigir(Tipos() == "Clique" && gestos.Single(g => g.Tipo == GestoDaPeca.Clique) is { Id: "a", Ponto: { X: 30, Y: 40 } }, "clique: " + Tipos());

                gestos.Clear();
                Manda(WM_LBUTTONDBLCLK, MK_LBUTTON, 30, 40); Manda(WM_LBUTTONUP, 0, 30, 40);
                Exigir(Tipos() == "DuploClique", "duplo clique: " + Tipos());

                gestos.Clear();
                Manda(WM_RBUTTONDOWN, MK_RBUTTON, 12, 13); Manda(WM_RBUTTONUP, 0, 12, 13);
                Exigir(Tipos() == "Menu", "menu: " + Tipos());

                gestos.Clear();
                var tela = palco.RectangleToScreen(a).Location;
                SendMessage(h, WM_MOUSEWHEEL, unchecked((int)0xFF880000), Lp(tela.X + 5, tela.Y + 6)); // -120
                Exigir(gestos.Single() is { Tipo: GestoDaPeca.Roda, Roda: -120, Ponto: { X: 5, Y: 6 } }, "roda: " + string.Join(",", gestos));

                gestos.Clear();
                await Task.Delay(150);
                Manda(WM_LBUTTONDOWN, MK_LBUTTON, 100, 100);
                Manda(WM_MOUSEMOVE, MK_LBUTTON, 101, 100);
                Exigir(Tipos() == "", "tremor de 1 px virou arrasto");
                Manda(WM_MOUSEMOVE, MK_LBUTTON, 300, 100);
                Manda(WM_MOUSEMOVE, MK_LBUTTON, 700, 100);
                Manda(WM_LBUTTONUP, 0, 700, 100);
                Exigir(Tipos() == "ArrastoComeco,ArrastoFim", "arrasto: " + Tipos());
                var fim = gestos.Last(g => g.Tipo == GestoDaPeca.ArrastoFim).Ponto;
                Exigir(fim == new Point(a.X + 700, a.Y + 100), "ArrastoFim não veio em coordenadas do host: " + fim);

                gestos.Clear();
                Manda(WM_LBUTTONDOWN, MK_LBUTTON, 100, 100);
                Manda(WM_MOUSEMOVE, MK_LBUTTON, 260, 100);
                ReleaseCapture(); // outra janela tomou o mouse no meio do arrasto
                Exigir(Tipos() == "ArrastoComeco,ArrastoFim" && gestos.Last(g => g.Tipo == GestoDaPeca.ArrastoFim).Ponto == new Point(-1, -1), "arrasto tomado: " + Tipos());
            }
            finally { palco.Gesto -= Ouvir; }
        });

        await Caso("palco-nao-rouba-o-foco", () =>
        {
            Exigir(!palco.CanSelect && !palco.TabStop, "o host aceita foco");
            var filho = Control.FromHandle(palco.Peca("a"))!;
            Exigir(!filho.CanSelect && !filho.TabStop, "a peça aceita foco");
            return Task.CompletedTask;
        });

        await Caso("palco-sem-vazar-janela-nem-gdi", async () =>
        {
            palco.Aplicar([]);
            foreach (var id in new[] { "a", "b" }) palco.Remover(id);
            void Volta(int i)
            {
                var id = "v" + i;
                palco.Peca(id);
                palco.Aplicar([new(id, new Rectangle(i % 7, i % 5, 300 + i % 3, 200), true)]);
                palco.Remover(id);
            }
            for (int i = 0; i < 20; i++) Volta(i);
            var eu = (IntPtr)(-1); // pseudo-handle do próprio processo (o do Process.GetCurrentProcess fecha quando o GC o leva)
            GC.Collect(); GC.WaitForPendingFinalizers(); await Task.Delay(100);
            uint gdi = GetGuiResources(eu, 0), usr = GetGuiResources(eu, 1);
            for (int i = 0; i < 300; i++) Volta(i);
            GC.Collect(); GC.WaitForPendingFinalizers(); await Task.Delay(100);
            uint gdi2 = GetGuiResources(eu, 0), usr2 = GetGuiResources(eu, 1);
            Console.WriteLine($"      300 peças: GDI {gdi} -> {gdi2}, USER {usr} -> {usr2}");
            Exigir(gdi2 <= gdi + 20 && usr2 <= usr + 20, $"vazou: GDI {gdi}->{gdi2}, USER {usr}->{usr2}");
        });

        await Caso("palco-descartar-leva-as-pecas", () =>
        {
            var p2 = NovoPalco(janela);
            var h1 = p2.Peca("x"); var h2 = p2.Peca("y");
            using var fora = new JanelaFora();
            fora.Show();
            p2.MoverPara("y", fora);
            p2.Dispose();
            Exigir(!IsWindow(h1) && !IsWindow(h2), "sobrou janela depois do Dispose");
            Exigir(p2.Peca("z") == IntPtr.Zero, "palco descartado criou peça");
            p2.Aplicar([new("x", new Rectangle(0, 0, 10, 10), true)]); p2.Devolver("y"); p2.Remover("x");
            return Task.CompletedTask;
        });

        palco.Dispose();
    }

    // ------------------------------------------------------------------ com o mpv de verdade

    static async Task ComPlayer(JanelaFora janela, string mpv, string ffmpeg)
    {
        var palco = NovoPalco(janela);
        var cheio = new Rectangle(0, 0, 960, 540);
        var menor = new Rectangle(20, 30, 480, 270);
        const string senha = "somente-teste-local";
        int porta = PortaUdpLivre();

        Process? fonte = null;
        bool somDaFonte = true;
        Process Fonte(int onde) => Tools.Start(ffmpeg,
            [
                "-hide_banner", "-loglevel", "error", "-re", "-f", "lavfi", "-i", "testsrc2=size=1280x720:rate=60",
                .. somDaFonte ? new[] { "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo" } : [],
                "-c:v", "libx264", "-preset", "ultrafast", "-tune", "zerolatency", "-g", "60", "-pix_fmt", "yuv420p",
                .. somDaFonte ? new[] { "-c:a", "libopus", "-b:a", "64k" } : ["-an"],
                "-f", "mpegts",
                $"srt://127.0.0.1:{onde}?mode=listener&latency=80000&passphrase={senha}&pbkeylen=16&transtype=live",
            ], "fonte-teste", redirectStdin: false);
        void AbrirFonte()
        {
            FecharFonte();
            fonte = Fonte(porta);
        }
        void FecharFonte()
        {
            try { if (fonte is { HasExited: false }) { fonte.Kill(); fonte.WaitForExit(3000); } }
            catch (InvalidOperationException) { }
            fonte = null;
        }

        // as constantes são do núcleo (internal): lidas por reflexão para o teste não pedir visibilidade a mais
        T Constante<T>(string nome) => (T)typeof(Viewer).GetField(nome, BindingFlags.Static | BindingFlags.NonPublic)!.GetRawConstantValue()!;
        int descarteMs = Constante<int>("DescarteDaAberturaMs");
        string escalaPadrao = Constante<string>("EscalaPadrao"), reducaoPadrao = Constante<string>("ReducaoPadrao");

        var viewer = new Viewer
        {
            UseHardware = true,
            PrepareDirect3D = () => Task.FromResult<string?>(mpv),
            // se o mpv falhar e o app cair para o ffplay, ele abre fora da tela
            OpenAt = new Rectangle(-31000, -31000, 320, 180),
        };
        viewer.Hospedeiro = () => palco.Peca("a");
        viewer.Restarting += AbrirFonte; // como o transmissor: refaz o envio quando o player vai reabrir

        T? Privado<T>(string campo) => (T?)typeof(Viewer).GetField(campo, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(viewer);
        int PidDoMpv() => Privado<Process>("_player") is { HasExited: false } p ? p.Id : 0;
        IntPtr FilhoDoMpv(string id)
        {
            var peca = palco.Peca(id);
            int pid = PidDoMpv();
            IntPtr achado = IntPtr.Zero;
            EnumChildWindows(peca, (h, _) => { GetWindowThreadProcessId(h, out var dono); if (dono == pid && GetParent(h) == peca) achado = h; return achado == IntPtr.Zero; }, IntPtr.Zero);
            return achado;
        }
        bool FilhoEnche(Control pai)
        {
            var f = FilhoDoMpv("a");
            return f != IntPtr.Zero && GetClientRect(f, out var c) && GetClientRect(GetParent(f), out var p) && Math.Abs(c.Right - p.Right) <= 1 && Math.Abs(c.Bottom - p.Bottom) <= 1;
        }
        async Task<string?> Propriedade(string nome)
        {
            var pipe = Privado<string>("_ipc");
            return pipe == null ? null : await Task.Run(() => Perguntar(pipe, nome));
        }
        // numa fonte ao vivo o estimated-frame-number do mpv fica em 0: a prova de vídeo é o relógio andando, o FPS medido e a decodificação por hardware
        async Task<double> Numero(string nome) => double.TryParse(await Propriedade(nome), System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : -1;
        async Task AtePropriedade(string nome, Func<string?, bool> ok, string oQue, int ms = 8000)
        {
            var r = Stopwatch.StartNew();
            string? v;
            while (!ok(v = await Propriedade(nome)))
            {
                Exigir(r.ElapsedMilliseconds < ms, $"{oQue} (veio {v ?? "nada"})");
                await Task.Delay(30);
            }
        }
        async Task AteOVideoAndar(string oQue)
        {
            var r = Stopwatch.StartNew();
            double antes = await Numero("time-pos");
            while (true)
            {
                await Task.Delay(50);
                double agora = await Numero("time-pos");
                if (antes >= 0 && agora > antes && await Numero("estimated-vf-fps") > 0 && await Propriedade("hwdec-current") == "d3d11va") return;
                if (antes < 0) antes = agora;
                Exigir(r.ElapsedMilliseconds < 10000, $"o vídeo não andou: {oQue} (time-pos {agora}, fps {await Propriedade("estimated-vf-fps")}, hwdec {await Propriedade("hwdec-current")})");
            }
        }

        try
        {
            bool abriu = false;
            await Caso("palco-mpv-abre-na-peca", async () =>
            {
                palco.Aplicar([new("a", cheio, true)]);
                AbrirFonte();
                await Task.Delay(300);
                var r = Stopwatch.StartNew();
                viewer.Start(porta, senha, 80, "palco de teste");
                await Ate(() => viewer.VideoSize != null, "primeiro quadro do mpv", 20000);
                Console.WriteLine($"      primeiro quadro na peça: {r.ElapsedMilliseconds} ms");
                Exigir(viewer.Hospedado, "não ficou hospedado (caiu para o ffplay?)");
                await Ate(() => FilhoDoMpv("a") != IntPtr.Zero, "janela do mpv dentro da peça");
                await Ate(() => FilhoEnche(palco), "a janela do mpv encher a peça");
                Exigir(viewer.Window.Handle == palco.Peca("a") && !viewer.Window.IsHidden && !viewer.Window.IsMinimized, "PlayerWindow não vê a peça");
                abriu = true;
            });
            if (!abriu) return;

            await Caso("palco-mpv-janela-desabilitada-sem-layout-novo", async () =>
            {
                // o app não manda layout quando o player abre: a peça tem de desabilitar sozinha, para o clique cair nela
                await Ate(() => !IsWindowEnabled(FilhoDoMpv("a")), "o filho do mpv ficar desabilitado", 3000);
            });

            await Caso("palco-mpv-descarte-da-abertura", async () =>
            {
                await Task.Delay(descarteMs + 1500);
                await AteOVideoAndar("depois do drop-buffers");
                Exigir(viewer.Running && viewer.Hospedado, "o descarte derrubou o player");
            });

            await Caso("palco-mpv-troca-de-tamanho", async () =>
            {
                var r = Stopwatch.StartNew();
                palco.Aplicar([new("a", menor, true)]);
                long aplicar = r.ElapsedMilliseconds;
                await Ate(() => FilhoEnche(palco), "o mpv acompanhar o tamanho novo");
                Console.WriteLine($"      Aplicar: {aplicar} ms; mpv no tamanho novo: {r.ElapsedMilliseconds} ms");
                palco.Aplicar([new("a", cheio, true)]);
                await Ate(() => FilhoEnche(palco), "o mpv voltar ao tamanho grande");
                Exigir(!IsWindowEnabled(FilhoDoMpv("a")), "a janela do mpv voltou habilitada");
            });

            await Caso("palco-mpv-peca-pequena", async () =>
            {
                Exigir(await Propriedade("scale") == escalaPadrao, "o padrão de scale do mpv mudou: " + await Propriedade("scale"));
                Exigir(await Propriedade("dscale") == reducaoPadrao, "o padrão de dscale do mpv mudou: " + await Propriedade("dscale"));
                viewer.PecaPequena(true);
                await AtePropriedade("scale", v => v == "bilinear", "scale não foi para bilinear");
                viewer.PecaPequena(false);
                await AtePropriedade("scale", v => v == escalaPadrao, "scale não voltou");
                await AtePropriedade("dscale", v => v == reducaoPadrao, "dscale não voltou");
            });

            await Caso("palco-mpv-fora-de-vista-e-volta", async () =>
            {
                int pid = PidDoMpv();
                viewer.ForaDeVista(true);
                palco.Aplicar([]);
                await AtePropriedade("vid", v => v is "False" or "no", "vid não foi para no");
                Exigir(!viewer.Window.IsHidden, "a peça escondida não devia contar como janela fora (quem diz é o ForaDeVista)");
                await Task.Delay(1500);
                Exigir(PidDoMpv() == pid && FilhoDoMpv("a") != IntPtr.Zero, "o mpv ou a janela dele sumiu com vid=no");
                await AtePropriedade("core-idle", v => v == "False", "o som parou junto com o vídeo");
                palco.Aplicar([new("a", cheio, true)]);
                var r = Stopwatch.StartNew();
                viewer.ForaDeVista(false);
                await AtePropriedade("vid", v => v is not (null or "False" or "no"), "vid não voltou");
                await AteOVideoAndar("vid=auto");
                Console.WriteLine($"      vídeo de volta: {r.ElapsedMilliseconds} ms");
                await AtePropriedade("hwdec-current", v => v == "d3d11va", "voltou sem decodificação por hardware");
                await Ate(() => FilhoEnche(palco) && !IsWindowEnabled(FilhoDoMpv("a")), "janela do mpv inteira e desabilitada depois de voltar", 3000);
            });

            await Caso("palco-mpv-janela-pequena-sem-reabrir", async () =>
            {
                int pid = PidDoMpv();
                var mpvHwnd = FilhoDoMpv("a");
                using var pequena = new JanelaFora { ClientSize = new Size(320, 180) };
                pequena.Show();
                var r = Stopwatch.StartNew();
                palco.MoverPara("a", pequena);
                await Ate(() => FilhoEnche(pequena), "o mpv encher a janela pequena");
                Console.WriteLine($"      mover para a janela pequena: {r.ElapsedMilliseconds} ms");
                Exigir(PidDoMpv() == pid && FilhoDoMpv("a") == mpvHwnd, "o mpv reabriu ao trocar o pai");
                await AteOVideoAndar("na janela pequena");
                r.Restart();
                palco.Devolver("a");
                await Ate(() => FilhoEnche(palco), "o mpv voltar ao host");
                Console.WriteLine($"      devolver: {r.ElapsedMilliseconds} ms");
                Exigir(PidDoMpv() == pid && FilhoDoMpv("a") == mpvHwnd, "o mpv reabriu ao voltar");
                await AteOVideoAndar("de volta ao host");

                using var fechada = new JanelaFora { ClientSize = new Size(320, 180) };
                fechada.Show();
                palco.MoverPara("a", fechada);
                fechada.Close();
                await Ate(() => FilhoEnche(palco), "a peça voltar quando a janela pequena fecha");
                await AteOVideoAndar("depois de fechar a janela pequena");
                Exigir(PidDoMpv() == pid, "o mpv morreu com a janela pequena");
            });

            await Caso("palco-mpv-reabre-na-peca-com-o-estado", async () =>
            {
                int pid = PidDoMpv();
                viewer.PecaPequena(true);
                viewer.ForaDeVista(true);
                await AtePropriedade("vid", v => v is "False" or "no", "vid não foi para no");
                var r = Stopwatch.StartNew();
                viewer.Reopen(null);
                await Ate(() => PidDoMpv() is var n && n != 0 && n != pid && viewer.VideoSize != null && FilhoDoMpv("a") != IntPtr.Zero, "mpv novo dentro da peça", 25000);
                Console.WriteLine($"      reabrir (inclui 1,2 s de espera do app): {r.ElapsedMilliseconds} ms");
                Exigir(viewer.Hospedado, "reabriu fora da peça");
                await AtePropriedade("vid", v => v is "False" or "no", "vid=no não foi reaplicado");
                await AtePropriedade("scale", v => v == "bilinear", "scale não foi reaplicado");
                viewer.ForaDeVista(false);
                viewer.PecaPequena(false);
                await AteOVideoAndar("depois de reabrir");
                await Ate(() => FilhoEnche(palco) && !IsWindowEnabled(FilhoDoMpv("a")), "janela nova inteira e desabilitada", 3000);
            });

            await Caso("palco-mpv-abre-com-a-peca-escondida", async () =>
            {
                viewer.Stop();
                await Ate(() => !viewer.Running, "o mpv fechar");
                FecharFonte();
                palco.Aplicar([]);
                AbrirFonte();
                await Task.Delay(300);
                viewer.Start(porta, senha, 80, "palco de teste");
                await Ate(() => viewer.VideoSize != null, "primeiro quadro com a peça escondida", 20000);
                // peça escondida só por estar abrindo não vira "fora de vista": quem decide é quem chama ForaDeVista
                await AteOVideoAndar("com a peça escondida e sem ForaDeVista");
                Exigir(await Propriedade("vid") is not ("False" or "no"), "o vídeo foi desligado sem ninguém pedir");
                viewer.ForaDeVista(true);
                await AtePropriedade("vid", v => v is "False" or "no", "vid=no não valeu na abertura");
                Exigir(viewer.Running && viewer.Hospedado, "a peça escondida derrubou o player");
                palco.Aplicar([new("a", cheio, true)]);
                viewer.ForaDeVista(false);
                await AteOVideoAndar("ao voltar à vista");
            });

            await Caso("palco-mpv-conserto-com-a-peca-escondida", async () =>
            {
                palco.Aplicar([]); // abrindo ou consertando: a peça some, mas não é "janela fora"
                Exigir(!viewer.Window.IsHidden, "a peça escondida contou como janela fora");
                await AteOVideoAndar("com a peça escondida");
                await Task.Delay(3000); // amostras para o "antes" do conserto
                var r = Stopwatch.StartNew();
                viewer.ConsertarAgora();
                Exigir(viewer.ConsertoAtivo, "o conserto não começou");
                while (viewer.ConsertoAtivo)
                {
                    Exigir(r.ElapsedMilliseconds < 45000, "o conserto não chegou ao fim");
                    viewer.ConsertoPasso();
                    await Task.Delay(200);
                }
                var fim = viewer.UltimoConserto?.Resultado;
                Console.WriteLine($"      conserto com a peça escondida: {fim} em {r.ElapsedMilliseconds} ms");
                Exigir(fim is ResultadoDoConserto.Voltou or ResultadoDoConserto.ReabriuVoltou, "resultado do conserto: " + fim);
            });

            int Contador(string campo) => (int)typeof(Viewer).GetField(campo, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(viewer)!;
            await Caso("palco-mpv-com-audio-nao-le-a-linha", async () =>
            {
                // só o trecho estável conta: a leitura extra é a reserva para quando a linha do mpv para, e o contador vem desde a primeira abertura do teste.
                // Em 2026-12-25 ele chegou aqui em 9 uma vez, sem causa provada (0 em 12 repetições): por isso o valor de antes sai sempre na saída
                await AteOVideoAndar("antes de medir as leituras com áudio");
                await Task.Delay(1600); // mais que LinhaParadaMs: uma parada de antes não entra na conta
                int antes = Contador("_leiturasDaLinhaParada");
                Linhas.Add($"      leituras extras antes do trecho estável: {antes}"); // o runner só guarda as Linhas
                await Task.Delay(5000);
                int extras = Contador("_leiturasDaLinhaParada") - antes;
                Exigir(extras == 0, $"live com áudio fez {extras} leitura(s) extra(s) em 5 s ({antes} antes; saída de som {await Propriedade("current-ao") ?? "nenhuma"}, avsync {await Propriedade("avsync") ?? "nenhum"})");
            });

            await Caso("palco-mpv-vigia-reabre-com-a-peca-escondida", async () =>
            {
                int pid = PidDoMpv();
                var reabrir = typeof(Viewer).GetMethod("ReabrirPelaVigia", BindingFlags.Instance | BindingFlags.NonPublic)!;
                Exigir((bool)reabrir.Invoke(viewer, null)!, "a vigia recusou reabrir com a peça só escondida");
                await Ate(() => PidDoMpv() is var n && n != 0 && n != pid && viewer.VideoSize != null && FilhoDoMpv("a") != IntPtr.Zero, "mpv novo", 25000);
                await AteOVideoAndar("depois da reabertura da vigia");
                palco.Aplicar([new("a", cheio, true)]);
            });

            await Caso("palco-mpv-duas-pecas", async () =>
            {
                int porta2 = PortaUdpLivre();
                Process? fonte2 = null;
                var outro = new Viewer { UseHardware = true, PrepareDirect3D = () => Task.FromResult<string?>(mpv), OpenAt = new Rectangle(-31000, -31000, 320, 180) };
                outro.Hospedeiro = () => palco.Peca("b");
                outro.Restarting += () => { Tools.KillQuietly(fonte2); fonte2 = Fonte(porta2); };
                try
                {
                    var esquerda = new Rectangle(0, 0, 640, 360);
                    var direita = new Rectangle(640, 0, 640, 360);
                    palco.Aplicar([new("a", esquerda, true), new("b", direita, true)]);
                    fonte2 = Fonte(porta2);
                    await Task.Delay(300);
                    outro.Start(porta2, senha, 80, "palco de teste 2");
                    await Ate(() => outro.VideoSize != null, "segundo player", 20000);
                    Exigir(outro.Hospedado && viewer.Hospedado, "os dois deviam estar hospedados");
                    Process P2() => (Process)typeof(Viewer).GetField("_player", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(outro)!;
                    bool Enche(string id, int pid)
                    {
                        var peca = palco.Peca(id);
                        var achou = false;
                        EnumChildWindows(peca, (h, _) =>
                        {
                            GetWindowThreadProcessId(h, out var dono);
                            if (dono == pid && GetParent(h) == peca && GetClientRect(h, out var c) && GetClientRect(peca, out var p))
                                achou = Math.Abs(c.Right - p.Right) <= 1 && !IsWindowEnabled(h);
                            return !achou;
                        }, IntPtr.Zero);
                        return achou;
                    }
                    await Ate(() => Enche("a", PidDoMpv()) && Enche("b", P2().Id), "cada mpv inteiro na sua peça");
                    await AteOVideoAndar("o primeiro com o segundo aberto");
                    // esconder e calar um não mexe no outro
                    viewer.ForaDeVista(true);
                    palco.Aplicar([new("b", cheio, true)]);
                    await AtePropriedade("vid", v => v is "False" or "no", "vid do primeiro");
                    await Ate(() => Enche("b", P2().Id), "o segundo ocupar a tela");
                    viewer.ForaDeVista(false);
                    palco.Aplicar([new("a", cheio, true)]);
                    await AteOVideoAndar("o primeiro de volta");
                    Exigir(outro.Running && outro.Hospedado, "o segundo caiu");
                }
                finally
                {
                    outro.Stop();
                    palco.Remover("b");
                    Tools.KillQuietly(fonte2);
                }
            });

            await Caso("palco-mpv-peca-removida-encerra-o-mpv", async () =>
            {
                var p = Privado<Process>("_player")!;
                var r = Stopwatch.StartNew();
                palco.Remover("a");
                Exigir(r.ElapsedMilliseconds < 1000, $"Remover travou a tela por {r.ElapsedMilliseconds} ms");
                await Ate(() => p.HasExited, "o mpv encerrar sozinho quando a peça some");
                Console.WriteLine($"      mpv encerrou {r.ElapsedMilliseconds} ms depois de Remover");
            });

            await Caso("palco-ffplay-janela-propria-avisa", async () =>
            {
                viewer.Stop();
                await Ate(() => !viewer.Running, "o player anterior fechar");
                FecharFonte();
                // sem mpv: a live cai para o ffplay, fora da tela e sem nada a ouvir
                var semMpv = new Viewer { UseHardware = true, PrepareDirect3D = () => Task.FromResult<string?>(null), OpenAt = new Rectangle(-31000, -31000, 320, 180) };
                semMpv.Hospedeiro = () => palco.Peca("a");
                int avisos = 0; IntPtr janelaNoAviso = IntPtr.Zero;
                semMpv.JanelaPropriaApareceu += () => { janelaNoAviso = semMpv.Window.Handle; Interlocked.Increment(ref avisos); };
                try
                {
                    AbrirFonte();
                    await Task.Delay(300);
                    semMpv.Start(porta, senha, 80, "palco de teste");
                    await Ate(() => Volatile.Read(ref avisos) > 0, "o aviso da janela do ffplay", 20000);
                    await Task.Delay(1500);
                    Exigir(avisos == 1 && janelaNoAviso != IntPtr.Zero && !semMpv.Hospedado, $"avisos {avisos}, janela {janelaNoAviso}, hospedado {semMpv.Hospedado}");
                }
                finally { semMpv.Stop(); }
            });

            await Caso("palco-mpv-travado-nao-prende-a-tela", async () =>
            {
                FecharFonte();
                palco.Aplicar([new("a", cheio, true)]);
                AbrirFonte();
                await Task.Delay(300);
                viewer.Start(porta, senha, 80, "palco de teste");
                await Ate(() => viewer.VideoSize != null && viewer.Hospedado && FilhoDoMpv("a") != IntPtr.Zero, "o mpv na peça", 20000);
                await Ate(() => FilhoEnche(palco), "o mpv encher a peça");
                await Task.Delay(1000);
                var p = Privado<Process>("_player")!;
                var peca = palco.Peca("a");
                using var pequena = new JanelaFora { ClientSize = new Size(320, 180) };
                pequena.Show();
                var tempos = new List<string>();
                var presos = new List<string>();
                // se a tela prender, o processo é retomado depois de 3 s (senão o teste travaria junto) e o tempo medido denuncia
                long Medir(string nome, Action acao)
                {
                    using var fim = new ManualResetEventSlim();
                    var guarda = new Thread(() => { if (!fim.Wait(3000)) NtResumeProcess(p.Handle); }) { IsBackground = true };
                    guarda.Start();
                    var r = Stopwatch.StartNew();
                    acao();
                    long ms = r.ElapsedMilliseconds;
                    fim.Set(); guarda.Join();
                    tempos.Add($"{nome} {ms}");
                    if (ms >= 100) presos.Add(nome);
                    return ms;
                }
                NtSuspendProcess(p.Handle);
                try
                {
                    await Task.Delay(300);
                    // uma janela nova do mpv habilitada é o que faria o EnableWindow esperar por ele
                    Medir("Aplicar(tamanho)", () => palco.Aplicar([new("a", menor, true)]));
                    Medir("Aplicar(esconder)", () => palco.Aplicar([]));
                    Medir("Aplicar(mostrar)", () => palco.Aplicar([new("a", cheio, true)]));
                    Medir("MoverPara", () => palco.MoverPara("a", pequena));
                    Medir("Devolver", () => palco.Devolver("a"));
                    bool clicou = false;
                    void Ouvir(string id, GestoDaPeca t, Point pt, int roda) => clicou |= t == GestoDaPeca.Clique;
                    palco.Gesto += Ouvir;
                    var r = Stopwatch.StartNew();
                    PostMessage(peca, WM_LBUTTONDOWN, MK_LBUTTON, Lp(10, 10));
                    PostMessage(peca, WM_LBUTTONUP, 0, Lp(10, 10));
                    while (!clicou && r.ElapsedMilliseconds < 2000) await Task.Delay(5);
                    palco.Gesto -= Ouvir;
                    tempos.Add($"clique {r.ElapsedMilliseconds}");
                    if (!clicou || r.ElapsedMilliseconds >= 100) presos.Add("clique");
                    Medir("Remover", () => palco.Remover("a"));
                    Console.WriteLine("      mpv suspenso (ms): " + string.Join(", ", tempos));
                    Exigir(presos.Count == 0, "prendeu a tela: " + string.Join(", ", presos) + " (" + string.Join(", ", tempos) + ")");
                    Exigir(!IsWindowVisible(peca), "a peça removida continua à vista");
                    NtResumeProcess(p.Handle);
                    await Ate(() => !IsWindow(peca), "a peça removida ser destruída quando o mpv voltar a responder");
                }
                finally
                {
                    NtResumeProcess(p.Handle);
                    viewer.Stop();
                }
                await Ate(() => p.HasExited, "o mpv retomado encerrar");
            });

            // por último: parar a fonte ou o mpv derruba a ligação, e nada depois depende dela
            await Caso("palco-mpv-sem-audio-conserta-sem-reabrir", async () =>
            {
                somDaFonte = false;
                palco.Aplicar([new("a", cheio, true)]);
                AbrirFonte();
                await Task.Delay(300);
                viewer.Start(porta, senha, 80, "palco de teste");
                await Ate(() => viewer.VideoSize != null && viewer.Hospedado && FilhoDoMpv("a") != IntPtr.Zero, "o mpv sem áudio na peça", 20000);
                await AteOVideoAndar("sem áudio");
                // passa o descarte da abertura e junta as amostras do "antes": com a linha parada elas vêm da leitura do time-pos
                int antesDeRepetir = Contador("_amostrasRepetidas");
                await Ate(() => Contador("_amostrasRepetidas") >= antesDeRepetir + 6, "linha parada sem amostra repetida", 30000);
                int pid = PidDoMpv();
                var r = Stopwatch.StartNew();
                viewer.ConsertarAgora();
                while (viewer.ConsertoAtivo)
                {
                    Exigir(r.ElapsedMilliseconds < 45000, "o conserto não chegou ao fim");
                    viewer.ConsertoPasso();
                    await Task.Delay(200);
                }
                var fim = viewer.UltimoConserto?.Resultado;
                Console.WriteLine($"      conserto sem áudio: {fim} em {r.ElapsedMilliseconds} ms, {Contador("_amostrasRepetidas")} amostras repetidas");
                Exigir(fim == ResultadoDoConserto.Voltou && PidDoMpv() == pid, $"sem áudio: {fim}, processo {pid} e depois {PidDoMpv()}");
            });

            await Caso("palco-mpv-travado-sem-audio-fica-sem-amostra", async () =>
            {
                var p = Privado<Process>("_player")!;
                // a fonte parada: o mpv responde pelo pipe, mas o time-pos não anda (menos que o prazo do SRT)
                NtSuspendProcess(fonte!.Handle);
                try
                {
                    await Task.Delay(2500);
                    int repetidas = Contador("_amostrasRepetidas");
                    await Task.Delay(2200);
                    Exigir(Contador("_amostrasRepetidas") == repetidas, "repetiu amostra com o vídeo parado");
                }
                finally { NtResumeProcess(fonte!.Handle); }
                await AteOVideoAndar("a fonte de volta");
                await Task.Delay(20000); // o intervalo entre consertos
                // o mpv travado: nem o pipe responde; nenhuma amostra, e o conserto não o dá por bom
                NtSuspendProcess(p.Handle);
                try
                {
                    await Task.Delay(2000);
                    int repetidas = Contador("_amostrasRepetidas");
                    var r = Stopwatch.StartNew();
                    viewer.ConsertarAgora();
                    Exigir(viewer.ConsertoAtivo, "o conserto não começou com o mpv travado");
                    while (viewer.ConsertoAtivo && PidDoMpv() == p.Id)
                    {
                        Exigir(r.ElapsedMilliseconds < 45000, "o conserto do mpv travado não chegou ao fim nem reabriu");
                        viewer.ConsertoPasso();
                        await Task.Delay(200);
                    }
                    Exigir(PidDoMpv() != p.Id || viewer.UltimoConserto?.Resultado != ResultadoDoConserto.Voltou, "o mpv travado passou por bom");
                    if (PidDoMpv() == p.Id) Exigir(Contador("_amostrasRepetidas") == repetidas, "repetiu amostra com o mpv travado");
                }
                finally
                {
                    try { NtResumeProcess(p.Handle); } catch (InvalidOperationException) { } // o conserto já o encerrou
                    viewer.Stop();
                }
            });
        }
        finally
        {
            viewer.Restarting -= AbrirFonte;
            viewer.Stop();
            FecharFonte();
            palco.Dispose();
        }
    }

    static int PortaUdpLivre()
    {
        using var u = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)u.Client.LocalEndPoint!).Port;
    }

    static string? Perguntar(string nome, string propriedade)
    {
        try
        {
            using var cts = new CancellationTokenSource(1500);
            using var pipe = new NamedPipeClientStream(".", nome, PipeDirection.InOut, PipeOptions.Asynchronous);
            pipe.ConnectAsync(cts.Token).GetAwaiter().GetResult();
            var cmd = Encoding.UTF8.GetBytes($"{{\"command\":[\"get_property\",\"{propriedade}\"],\"request_id\":7}}\n");
            pipe.WriteAsync(cmd, cts.Token).AsTask().GetAwaiter().GetResult();
            using var leitor = new StreamReader(pipe, new UTF8Encoding(false), false, 512, leaveOpen: true);
            while (leitor.ReadLineAsync(cts.Token).AsTask().GetAwaiter().GetResult() is { } linha)
            {
                using var doc = JsonDocument.Parse(linha);
                if (!doc.RootElement.TryGetProperty("request_id", out var id) || id.GetInt32() != 7) continue;
                return doc.RootElement.TryGetProperty("data", out var d) ? d.ToString() : null;
            }
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or JsonException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>Janela de teste fora da tela, que não toma o foco nem aparece na barra de tarefas.</summary>
    sealed class JanelaFora : Form
    {
        public JanelaFora()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-20000, -20000);
        }

        protected override bool ShowWithoutActivation => true;
    }

    const int WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_LBUTTONDBLCLK = 0x203, WM_RBUTTONDOWN = 0x204, WM_RBUTTONUP = 0x205, WM_MOUSEWHEEL = 0x20A;
    const int MK_LBUTTON = 1, MK_RBUTTON = 2;
    static nint Lp(int x, int y) => (nint)(((y & 0xFFFF) << 16) | (x & 0xFFFF));

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr depois, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, nint w, nint l);
    [DllImport("ntdll.dll")] static extern int NtSuspendProcess(IntPtr processo);
    [DllImport("ntdll.dll")] static extern int NtResumeProcess(IntPtr processo);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
    const uint GW_HWNDNEXT = 2, GW_CHILD = 5;
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint qual);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr pai, EnumProc proc, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] static extern nint SendMessage(IntPtr h, int msg, nint w, nint l);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr h, IntPtr rgn);
    [DllImport("user32.dll")] static extern uint GetGuiResources(IntPtr processo, uint tipo);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
    [DllImport("gdi32.dll")] static extern int GetRgnBox(IntPtr rgn, out RECT r);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
}

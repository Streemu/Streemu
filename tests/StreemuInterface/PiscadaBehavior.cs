using System.Diagnostics;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Streemu;
using Streemu.Ui;

/// <summary>
/// --piscada-check (spec 047, fatia 0): mede a piscada que a tela dá ao trocar de opção na barra lateral. A janela principal aparece DE VERDADE na tela (canto superior esquerdo, por cima das
/// outras, alguns segundos por rodada): o que importa é o que o monitor mostra, e isso só se vê com a janela pintando. Não é teste de campo (sem rede, sem player, sem estado pessoal).
///
/// Como mede: para cada ordem de telas (A -> B), guarda uma foto estável de A e de B (a área da janela na tela, pelo DC da tela, que já vem composta pelo DWM) e depois troca de A para B pelo
/// mesmo caminho do clique da barra (ShowView/ShowSettings/MostrarX, que desembocam no ApplyView) com uma thread fotografando a janela sem parar (~a cada 5-10 ms). Cada quadro é comparado com
/// as fotos de A e de B em uma grade de pixels: quadro que não parece A nem B (menos de 98,5% dos pontos iguais) é um "quadro piscado" (fundo vazio, mistura das duas telas ou parte pintada).
/// Mede a janela toda e só a área de conteúdo (sem a barra, onde mora a barra flutuante), conta WM_ERASEBKGND e WM_PAINT que chegaram à janela, à barra e a cada host, e o tempo do ApplyView.
///
/// O que NÃO pega: pintura que dura menos que um quadro do DWM (16 ms) e nunca chega à tela; efeito de GPU/vídeo; tela que anima de propósito (a barra deslizando conta como "piscado" se estiver
/// no meio, por isso o limite é só no conteúdo); páginas web que carregam depois da troca (elas se pintam por conta própria; a medição fecha 500 ms depois da troca).
/// Uso: <c>--piscada-check [pasta] [--reps N] [--web] [--flyout] [--barra | --barra-na-hora] [--par-novidades] [--cheia] [--tamanho LxA] [--salvar] [--limite N]</c> (<c>--cheia</c> fotografa a janela inteira; <c>--tamanho 1800x1000</c> muda o tamanho da janela).
/// </summary>
static class PiscadaBehavior
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    const int Passo = 5;          // grade de pontos: 1 a cada 5 px nos dois eixos
    const int Tolerancia = 3;     // diferença máxima por canal para dois pontos serem "iguais": o DWM entrega o mesmo pixel; o fundo da janela e o das telas diferem por pouco e uma tolerância grande esconderia a piscada de fundo
    const double Igual = 0.985;   // fração de pontos iguais para o quadro "parecer" uma das fotos

    record Tela(string Nome, string Metodo, object?[] Args, string Vista);

    static readonly Tela[] Candidatas =
    [
        new("inicio", "ShowView", [false], "Home"),
        new("configuracoes", "ShowSettings", [], "Settings"),
        new("diagnostico", "ShowSettingsAt", ["Diagnóstico", false], "Settings"), // a aba do sinal da barra: web para WinForms/web na spec 047 §1.4
        new("novidades", "MostrarNovidades", [], "Novidades"),
        // a Mumu fica de fora do anel: anima a cena de fundo de propósito e a foto dela nunca assenta (--mumu a inclui)
        new("apoiar", "MostrarApoiar", [], "Apoiar"),
        new("insignias", "MostrarFichario", [], "Insignias"),
        new("grupos", "MostrarGrupos", [], "Grupos"),
        new("arquivos", "MostrarArquivos", [null], "Arquivos"),
    ];

    static bool Cheia;

    static bool SoBarra, BarraNaHora;
    // --par-novidades: o par Configurações <-> Novidades, ida e volta, sem a rodada fria (Novidades já aberta uma vez). A bateria de todas as telas chega a
    // Novidades vindo do Início e esconde a piscada de Novidades para Configurações/Diagnóstico (DESCOBERTAS 2026-12-14). Com --limite N, falha se a média passar de N.
    static bool ParNovidades;
    /// <summary>O tamanho da janela (<c>--tamanho</c> ou 1100x700): o restauro da janela nascida minimizada volta a ele.</summary>
    static Size TamanhoPedido = new(1100, 700);
    // --barra: o caminho do clique real em « » com a barra web: a página pede (RecolherDaBarraWeb), o app faz ToggleSidebar -> TrocarBarraAnimada e manda o estado novo à página (AtualizarBarraWeb). Chamar só
    // TrocarBarraAnimada (como antes) NÃO manda o estado: a página só o recebia no tick de 1 s do RefreshSide e a coluna da barra ficava ~0,5 s com os ícones do trilho esticados na largura aberta (DESCOBERTAS 2026-12-14).
    static readonly Tela[] AnelDaBarra = [new("barra-recolhida", "RecolherDaBarraWeb", [true], "Home"), new("barra-aberta", "RecolherDaBarraWeb", [false], "Home")];
    // --barra-na-hora: a largura muda de uma vez, sem animação (TrocarBarraNaHora, que só roda pela barra flutuante: o outro uso do PinturaPausada)
    static readonly Tela[] AnelDaBarraNaHora = [new("barra-recolhida", "TrocarBarraNaHora", [true], "Home"), new("barra-aberta", "TrocarBarraNaHora", [false], "Home")];

    sealed class Quadro { public double Ms; public float ATodo, BTodo, ACont, BCont; }

    sealed class Resultado
    {
        public string De = "", Para = "";
        public int Rep, QuadrosTotal, QuadrosDepois, PiscadosTodo, PiscadosConteudo, PiscadosBarra, RuidoAntes;
        public double ApplyMs, PiscadoMsTodo, PiscadoMsConteudo, PrimeiroPiscadoMs, UltimoPiscadoMs, IntervaloMedioMs;
        public Dictionary<string, int> Erase = [], Paint = [];
        public float FinalBarraIgualAoRepintado = 1, FinalConteudoIgualAoRepintado = 1; // a mesma conta, só na coluna da barra e só no conteúdo (a barra web tem transição de CSS e pode diferir sem estar suja)
        public float FinalIgualAoRepintado = 1; // janela inteira: a tela que assentou é igual à que sai de um repaint forçado de tudo? (< 0,999 = sobrou pedaço sujo, p.ex. item da barra sem repintar)
        public int EstadosSuperficie, EstadosIntermediarios;                // superfície GDI da janela (o que o DWM vai compor), um retrato depois de cada mensagem de pintura
        public double IntermediariosMs, MaiorIntermediarioMs;               // quanto tempo os estados intermediários ficaram de pé (até o retrato seguinte)
        public string Intermediarios = "";                                  // mensagens que deixaram a superfície nem como A nem como B
    }

    public static void Run(string[] args)
    {
        var pasta = args.FirstOrDefault(a => !a.StartsWith("--")) ?? Environment.GetEnvironmentVariable("STREEMU_TEST_DIR") ?? Path.Combine(Path.GetTempPath(), "streemu-piscada");
        int reps = ValorInt(args, "--reps", 3), limite = ValorInt(args, "--limite", -1);
        bool web = args.Contains("--web"), flyout = args.Contains("--flyout"), salvar = args.Contains("--salvar");
        ParNovidades = args.Contains("--par-novidades"); if (ParNovidades) reps = Math.Max(reps, 3);
        Cheia = args.Contains("--cheia"); BarraNaHora = args.Contains("--barra-na-hora"); SoBarra = args.Contains("--barra") || BarraNaHora;
        var tam = args.SkipWhile(a => a != "--tamanho").Skip(1).FirstOrDefault()?.Split('x');
        if (tam is { Length: 2 }) TamanhoPedido = new Size(int.Parse(tam[0]), int.Parse(tam[1]));
        Directory.CreateDirectory(pasta);
        if (web) Environment.SetEnvironmentVariable("STREEMU_UI", "web"); else if (Environment.GetEnvironmentVariable("STREEMU_UI") == null) Environment.SetEnvironmentVariable("STREEMU_UI", "winforms");
        using var form = new MainForm(true) { StartPosition = FormStartPosition.Manual, Location = new Point(40, 40), Size = TamanhoPedido, ShowInTaskbar = false, WindowState = FormWindowState.Normal, TopMost = true };
        var resultados = new List<Resultado>();
        Exception? falha = null;
        form.Shown += async (_, _) =>
        {
            try { await Rodar(form, pasta, reps, flyout, salvar, resultados); }
            catch (Exception e) { falha = e; }
            finally { form.Close(); }
        };
        Application.Run(form);
        if (falha != null) throw falha;
        if (ParNovidades) resultados.RemoveAll(r => r.Rep == 1); // a 1ª rodada abre cada tela pela 1ª vez: o critério é das trocas quentes
        Resumir(resultados, pasta, web, flyout, limite);
    }

    static int ValorInt(string[] args, string chave, int padrao)
    {
        int i = Array.IndexOf(args, chave);
        return i >= 0 && i + 1 < args.Length && int.TryParse(args[i + 1], out int v) ? v : padrao;
    }

    static async Task Rodar(MainForm form, string pasta, int reps, bool flyout, bool salvar, List<Resultado> resultados)
    {
        await Task.Delay(2500); // a janela termina de abrir (barra, fontes, páginas)
        // um processo lançado de um shell oculto herda o "mostrar minimizado" do STARTUPINFO e a 1ª janela nasce minimizada (237x39 na barra de tarefas): a foto sairia vazia e toda medida daria 0 piscados
        if (IsIconic(form.Handle)) { ShowWindow(form.Handle, 9 /* SW_RESTORE */); await Task.Delay(1500); form.Bounds = new Rectangle(40, 40, TamanhoPedido.Width, TamanhoPedido.Height); await Task.Delay(1000); }
        var janela = form.Bounds;
        // sem a barra web de pé a medida da barra é da flutuante (outro caminho): diz qual é, para ninguém comparar números de caminhos diferentes
        Console.WriteLine($"  barra web de pé: {(typeof(MainForm).GetProperty("BarraWebAtiva", Hidden)?.GetValue(form) is true ? "sim" : "NÃO")}; janela {janela.Width}x{janela.Height} em ({janela.X},{janela.Y}), estado {form.WindowState}");
        // a faixa: a foto cheia leva ~17 ms (um quadro do DWM) e a faixa não é mais rápida (o DC da tela espera o quadro), então a cheia só atrapalha o tamanho dos dados; fica a faixa do meio, que pega fundo vazio igual
        var area = Cheia ? janela : new Rectangle(janela.X, janela.Y + janela.Height * 3 / 10, janela.Width, 200);
        var grade = new Grade();
        grade.Montar(area.Size, BordaDaBarra(form));
        _form = form; _faixaRel = Cheia ? new Rectangle(0, 0, janela.Width, janela.Height) : new Rectangle(0, janela.Height * 3 / 10, janela.Width, 200);
        _gradeS = grade; _bmpS = new Bitmap(_faixaRel.Width, _faixaRel.Height, PixelFormat.Format32bppArgb);
        var contadores = ContarMensagens(form);
        // todos os pares ordenados (ida E volta de cada par): a ida e a volta não são a mesma troca (entrar nas Configurações recolhe a barra, sair a reabre). A 1ª volta é FRIA (cada tela abre pela 1ª vez)
        var telas = (BarraNaHora ? AnelDaBarraNaHora : SoBarra ? AnelDaBarra : Candidatas).ToList();
        if (ParNovidades) telas = Candidatas.Where(t => t.Nome is "configuracoes" or "novidades").ToList();
        if (Environment.GetEnvironmentVariable("STREEMU_PISCADA_TELAS") is { Length: > 0 } so) telas = telas.Where(t => so.Split(',').Contains(t.Nome)).ToList(); // só estas telas (nomes separados por vírgula): mede um par sem rodar o resto
        for (int rep = 1; rep <= reps; rep++)
        {
            foreach (var a in telas.ToArray())
            {
                foreach (var b in telas.ToArray())
                {
                    if (a == b || !telas.Contains(b)) continue;
                    Trocar(form, a);
                    await EstavelAsync(form, area, grade);
                    if (flyout) { Call(form, "ShowFlyout", form.RectangleToScreen(new Rectangle(0, 0, 60, form.ClientSize.Height))); await Task.Delay(450); }
                    var r = await Transicao(form, a, b, grade, area, contadores, rep, salvar ? pasta : null);
                    if (r == null) { Console.WriteLine($"  rep {rep} {a.Nome} -> {b.Nome}: tela não alcançada, pulei"); telas.Remove(b); continue; }
                    resultados.Add(r);
                    Console.WriteLine($"  rep {rep}{(rep == 1 ? " (fria)" : "")} {a.Nome} -> {b.Nome}: {r.PiscadosConteudo} piscados no conteúdo ({r.PiscadoMsConteudo:0} ms), {r.PiscadosTodo} na janela toda, ApplyView {r.ApplyMs:0} ms, {r.QuadrosDepois} quadros");
                }
            }
        }
    }

    static int BordaDaBarra(MainForm form) => (int)(SidePanelAbertoPx(form)) + 12;
    static double SidePanelAbertoPx(MainForm form) => Streemu.Ui.SidePanel.OpenAt96 * form.DeviceDpi / 96.0;

    static void Trocar(MainForm form, Tela t) => Call(form, t.Metodo, t.Args);

    /// <summary>Espera a tela parar (duas fotos seguidas, 150 ms entre elas, iguais) e devolve a foto final.</summary>
    static async Task<byte[]> EstavelAsync(MainForm form, Rectangle area, Grade g, int max = 6000)
    {
        var inicio = Environment.TickCount64;
        byte[]? anterior = null;
        while (true)
        {
            await Task.Delay(150);
            var f = Fotografar(area, g);
            if (anterior != null && Fracao(f, anterior, g, false) >= 0.998) return f;
            if (Environment.TickCount64 - inicio > max) return f;
            anterior = f;
        }
    }

    sealed class Grade : IDisposable
    {
        public int Largura, Altura, Pontos; public bool[] Conteudo = [];
        Bitmap? _bmp;
        public Bitmap Bmp(Size s) => _bmp ??= new Bitmap(s.Width, s.Height, PixelFormat.Format32bppArgb);
        public void Montar(Size s, int x0)
        {
            Largura = s.Width; Altura = s.Height;
            var c = new List<bool>();
            for (int y = 0; y < s.Height; y += Passo) for (int x = 0; x < s.Width; x += Passo) c.Add(x >= x0);
            Conteudo = c.ToArray(); Pontos = Conteudo.Length;
        }
        public void Dispose() { _bmp?.Dispose(); _bmp = null; }
    }

    /// <summary>Uma foto da área na tela, já reduzida à grade (B,G,R de cada ponto).</summary>
    static byte[] Fotografar(Rectangle area, Grade g, Bitmap? reuso = null)
    {
        var bmp = reuso ?? new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb);
        try
        {
            // tela bloqueada ou trocada (sessão, protetor) faz o CopyFromScreen falhar com "Identificador inválido": espera a área de trabalho voltar em vez de derrubar a medição
            for (int tentativa = 0; ; tentativa++)
            {
                try { using var gr = Graphics.FromImage(bmp); gr.CopyFromScreen(area.Location, Point.Empty, area.Size, CopyPixelOperation.SourceCopy); break; }
                catch (System.ComponentModel.Win32Exception) when (tentativa < 600) { Thread.Sleep(500); }
            }
            return Amostrar(bmp, g);
        }
        finally { if (reuso == null) bmp.Dispose(); }
    }

    static byte[] Amostrar(Bitmap bmp, Grade g)
    {
        var d = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var saida = new byte[g.Pontos * 3];
            int k = 0;
            var tudo = new byte[d.Stride * bmp.Height];
            Marshal.Copy(d.Scan0, tudo, 0, tudo.Length);
            for (int y = 0; y < bmp.Height; y += Passo)
                for (int x = 0; x < bmp.Width; x += Passo) { int p = y * d.Stride + x * 4; saida[k++] = tudo[p]; saida[k++] = tudo[p + 1]; saida[k++] = tudo[p + 2]; }
            return saida;
        }
        finally { bmp.UnlockBits(d); }
    }

    /// <summary>Fração de pontos iguais entre duas fotos; com <paramref name="soConteudo"/>, só a área de conteúdo.</summary>
    static float Fracao(byte[] f, byte[] r, Grade g, bool soConteudo, bool soBarra = false)
    {
        int n = 0, iguais = 0;
        for (int i = 0; i < g.Pontos; i++)
        {
            if (soConteudo && !g.Conteudo[i]) continue;
            if (soBarra && g.Conteudo[i]) continue; // só a coluna da barra lateral (a barra web é um navegador à parte e some da composição se a janela segura a pintura)
            n++;
            int j = i * 3;
            if (Math.Abs(f[j] - r[j]) <= Tolerancia && Math.Abs(f[j + 1] - r[j + 1]) <= Tolerancia && Math.Abs(f[j + 2] - r[j + 2]) <= Tolerancia) iguais++;
        }
        return n == 0 ? 1 : (float)iguais / n;
    }

    static async Task<Resultado?> Transicao(MainForm form, Tela a, Tela b, Grade g, Rectangle area, Contadores contadores, int rep, string? salvarEm)
    {
        var quadros = new List<(double ms, byte[] f)>();
        var parar = false;
        var sw = Stopwatch.StartNew();
        var fotoA = Fotografar(area, g); // a tela de onde se sai, parada
        var superficieA = Retrato();
        _relogioS = sw; lock (Estados) Estados.Clear();
        var thread = new Thread(() =>
        {
            using var bmp = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb);
            while (!Volatile.Read(ref parar))
            {
                var t = sw.Elapsed.TotalMilliseconds;
                try { var f = Fotografar(area, g, bmp); lock (quadros) quadros.Add((t, f)); } catch { }
            }
        }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
        thread.Start();
        await Task.Delay(120); // linha de base: o que a janela mostra ANTES de trocar
        contadores.Zerar();
        double t0 = sw.Elapsed.TotalMilliseconds;
        _snapAtivo = true;
        Trocar(form, b);
        double t1 = sw.Elapsed.TotalMilliseconds;
        bool chegou = Call(form, "VistaAtual")!.ToString() == b.Vista;
        await Task.Delay(550); // a UI fica livre e a tela termina de pintar
        _snapAtivo = false;
        var fotoB = await EstavelAsync(form, area, g); // a foto de destino é a que a tela assenta (a página web pode demorar a nascer)
        var superficieB = Retrato();
        float limpo = 1, limpoBarra = 1, limpoCont = 1;
        { // o estado final tem de ser igual ao de um repaint forçado de tudo: pedaço que ninguém repintou (item da barra, host) aparece aqui, e não nas fotos A/B, que são o que assentou
            var j = form.Bounds; using var gf = new Grade(); gf.Montar(j.Size, 0);
            using var gb = new Grade(); gb.Montar(j.Size, BordaDaBarra(form));
            var antes = Fotografar(j, gf);
            form.Refresh(); await Task.Delay(150);
            var depoisR = Fotografar(j, gf);
            limpo = Fracao(depoisR, antes, gf, false);
            limpoBarra = Fracao(depoisR, antes, gb, false, true); limpoCont = Fracao(depoisR, antes, gb, true);
        }
        if (salvarEm != null && rep == 1) { var j = form.Bounds; using var bmpB = new Bitmap(j.Width, j.Height, PixelFormat.Format32bppArgb); using (var gr = Graphics.FromImage(bmpB)) gr.CopyFromScreen(j.Location, Point.Empty, j.Size); bmpB.Save(Path.Combine(salvarEm, $"tela-{b.Nome}.png"), ImageFormat.Png); }
        Volatile.Write(ref parar, true);
        thread.Join();
        if (!chegou) return null;
        var r = new Resultado { FinalIgualAoRepintado = limpo, FinalBarraIgualAoRepintado = limpoBarra, FinalConteudoIgualAoRepintado = limpoCont, De = a.Nome, Para = b.Nome, Rep = rep, ApplyMs = t1 - t0, Erase = contadores.Erase(), Paint = contadores.Paint() };
        (double ms, byte[] f)[] todos; lock (quadros) todos = quadros.ToArray();
        r.QuadrosTotal = todos.Length;
        r.RuidoAntes = todos.Count(q => q.ms < t0 && Fracao(q.f, fotoA, g, false) < Igual);
        var depois = todos.Where(q => q.ms >= t0 && q.ms < t0 + 550).ToArray(); // a espera pela foto final já é de outra janela de tempo
        r.QuadrosDepois = depois.Length;
        r.IntervaloMedioMs = depois.Length > 1 ? (depois[^1].ms - depois[0].ms) / (depois.Length - 1) : 0;
        var pTodo = new List<double>(); var pCont = new List<double>(); int pBarra = 0;
        var salvos = new List<double>();
        foreach (var (ms, f) in depois)
        {
            if (Fracao(f, fotoA, g, false) < Igual && Fracao(f, fotoB, g, false) < Igual) pTodo.Add(ms);
            if (Fracao(f, fotoA, g, true) < Igual && Fracao(f, fotoB, g, true) < Igual) pCont.Add(ms);
            if (Fracao(f, fotoA, g, false, true) < Igual && Fracao(f, fotoB, g, false, true) < Igual) pBarra++;
        }
        r.PiscadosTodo = pTodo.Count; r.PiscadosConteudo = pCont.Count; r.PiscadosBarra = pBarra;
        r.PiscadoMsTodo = pTodo.Count * r.IntervaloMedioMs; r.PiscadoMsConteudo = pCont.Count * r.IntervaloMedioMs;
        if (superficieA != null && superficieB != null)
        {
            (double ms, string tag, byte[] f)[] es; lock (Estados) es = Estados.ToArray();
            r.EstadosSuperficie = es.Length;
            var inter = new List<(double ms, string tag, double dur)>();
            for (int i = 0; i < es.Length; i++)
            {
                if (Fracao(es[i].f, superficieA, g, true) >= Igual || Fracao(es[i].f, superficieB, g, true) >= Igual) continue; // a faixa de conteúdo: o recorte já exclui o miolo da barra? não: a grade marca o conteúdo
                double fim = i + 1 < es.Length ? es[i + 1].ms : es[i].ms;
                inter.Add((es[i].ms, es[i].tag, fim - es[i].ms));
            }
            r.EstadosIntermediarios = inter.Count; r.IntermediariosMs = inter.Sum(x => x.dur); r.MaiorIntermediarioMs = inter.Count > 0 ? inter.Max(x => x.dur) : 0;
            r.Intermediarios = string.Join(",", inter.Select(x => x.tag).Distinct());
        }
        r.PrimeiroPiscadoMs = pTodo.Count > 0 ? pTodo[0] - t0 : 0; r.UltimoPiscadoMs = pTodo.Count > 0 ? pTodo[^1] - t0 : 0;
        if (salvarEm != null && pTodo.Count > 0)
        {
            // grava só a faixa do quadro piscado mais cedo (a foto cheia da janela está em tela-*.png do modo --cheia)
            // STREEMU_PISCADA_SEQUENCIA=N grava um quadro piscado a cada N (a sequência do que a tela mostrou), em vez de só o primeiro
            int cada = int.TryParse(Environment.GetEnvironmentVariable("STREEMU_PISCADA_SEQUENCIA"), out int n) && n > 0 ? n : int.MaxValue;
            for (int i = 0; i < pTodo.Count; i += cada)
            {
                var quadro = depois.First(q => q.ms == pTodo[i]);
                using var bmp = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb);
                using var gr2 = Graphics.FromImage(bmp);
                int k = 0;
                for (int y = 0; y < area.Height; y += Passo) for (int x = 0; x < area.Width; x += Passo, k += 3) { using var pen = new SolidBrush(Color.FromArgb(quadro.f[k + 2], quadro.f[k + 1], quadro.f[k])); gr2.FillRectangle(pen, x, y, Passo, Passo); }
                bmp.Save(Path.Combine(salvarEm, $"quadro-{a.Nome}-{b.Nome}-r{rep}-{pTodo[i] - t0:0}ms.png"), ImageFormat.Png);
            }
        }
        return r;
    }

    // ------------------------------------------------------------------ retratos da superfície GDI (o que o DWM compõe), no meio da troca

    // A foto da tela só vê o que passa por um quadro do DWM (16,7 ms em 60 Hz; um monitor de 144 Hz vê estados de 7 ms). Por isso, além da foto, tira-se um retrato do DC da janela
    // logo depois de cada mensagem de pintura que a janela e os hosts recebem: é o estado que o DWM pegaria se compusesse naquele instante, mesmo sem durar um quadro neste PC.
    // A WebView2 (DirectComposition) não está nessa superfície; as páginas web só entram na foto da tela.
    static MainForm? _form; static Rectangle _faixaRel; static Grade? _gradeS; static Bitmap? _bmpS; static Stopwatch? _relogioS;
    static bool _snapAtivo; static readonly List<(double ms, string tag, byte[] f)> Estados = [];
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern IntPtr GetWindowDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);

    static byte[]? Retrato()
    {
        if (_form is not { IsHandleCreated: true } f || _bmpS == null || _gradeS == null) return null;
        var src = GetWindowDC(f.Handle);
        try
        {
            using (var gr = Graphics.FromImage(_bmpS)) { var dst = gr.GetHdc(); try { BitBlt(dst, 0, 0, _faixaRel.Width, _faixaRel.Height, src, _faixaRel.X, _faixaRel.Y, 0x00CC0020); } finally { gr.ReleaseHdc(dst); } }
        }
        finally { ReleaseDC(f.Handle, src); }
        return Amostrar(_bmpS, _gradeS);
    }

    static void RetratarDepoisDe(string tag)
    {
        if (!_snapAtivo) return;
        var t = _relogioS!.Elapsed.TotalMilliseconds;
        var r = Retrato();
        if (r != null) Estados.Add((t, tag, r));
    }

    // ------------------------------------------------------------------ contagem de mensagens de pintura (subclasse dos hosts)

    sealed class Contadores
    {
        public readonly Dictionary<string, int[]> Itens = [];
        public void Zerar() { foreach (var v in Itens.Values) { v[0] = 0; v[1] = 0; } }
        public Dictionary<string, int> Erase() => Itens.Where(k => k.Value[0] > 0).ToDictionary(k => k.Key, k => k.Value[0]);
        public Dictionary<string, int> Paint() => Itens.Where(k => k.Value[1] > 0).ToDictionary(k => k.Key, k => k.Value[1]);
    }

    delegate IntPtr SubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, IntPtr id, IntPtr dados);
    static readonly List<SubclassProc> Mantidos = [];
    [DllImport("comctl32.dll")] static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc proc, IntPtr id, IntPtr dados);
    [DllImport("comctl32.dll")] static extern IntPtr DefSubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    static Contadores ContarMensagens(MainForm form)
    {
        var c = new Contadores();
        void Ligar(string nome, Control? ctl)
        {
            if (ctl == null || !ctl.IsHandleCreated) return;
            var v = c.Itens[nome] = new int[2];
            SubclassProc proc = (h, m, w, l, id, d) =>
            {
                if (m == 0x14) v[0]++; else if (m == 0x0F) v[1]++;
                var ret = DefSubclassProc(h, m, w, l);
                if (m is 0x14 or 0x0F or 0x0B or 0x47 or 0x18 or 0x05) RetratarDepoisDe($"{nome}:{(m == 0x14 ? "ERASE" : m == 0x0F ? "PAINT" : m == 0x0B ? "SETREDRAW" : m == 0x47 ? "POS" : m == 0x18 ? "SHOW" : "SIZE")}");
                return ret;
            };
            Mantidos.Add(proc);
            SetWindowSubclass(ctl.Handle, proc, IntPtr.Zero, IntPtr.Zero);
        }
        Ligar("janela", form);
        foreach (var nome in new[] { "_side", "_homeHost", "_settingsHost", "_novidadesHost", "_mumuHost", "_apoiarHost", "_ficharioHost", "_gruposHost", "_arquivosHost", "_cascaHost", "_preparationHost", "_filmeHost" })
            Ligar(nome.TrimStart('_'), form.GetType().GetField(nome, Hidden)?.GetValue(form) as Control);
        return c;
    }

    // ------------------------------------------------------------------ resumo

    static void Resumir(List<Resultado> rs, string pasta, bool web, bool flyout, int limite)
    {
        if (rs.Count == 0)
            throw new Exception("nenhuma troca foi medida: o filtro STREEMU_PISCADA_TELAS pode ter nomes errados, ou as telas não foram alcançadas. Confira os nomes válidos (inicio, configuracoes, diagnostico, novidades, apoiar, insignias, grupos, arquivos; com --barra, barra-recolhida e barra-aberta) e use ao menos duas telas.");
        var json = Path.Combine(pasta, $"piscada{(web ? "-web" : "")}{(flyout ? "-flyout" : "")}.jsonl");
        File.WriteAllLines(json, rs.Select(r => JsonSerializer.Serialize(r, new JsonSerializerOptions { IncludeFields = true })));
        var todas = rs;
        rs = rs.Where(r => r.De != "mumu" && r.Para != "mumu").ToList(); // a Mumu anima a cena de fundo de propósito: não é piscada, e a foto dela nunca "assenta"
        double Media(Func<Resultado, double> f) => rs.Count == 0 ? 0 : rs.Average(f);
        var pares = todas.GroupBy(r => $"{r.De}->{r.Para}").Select(gp => $"{gp.Key}: {gp.Average(r => r.PiscadosConteudo):0.0} quadros ({gp.Average(r => r.PiscadoMsConteudo):0} ms) no conteúdo, {gp.Average(r => r.PiscadosTodo):0.0} na janela toda, ApplyView {gp.Average(r => r.ApplyMs):0} ms");
        Console.WriteLine($"  estado final sujo só na coluna da barra: {rs.Count(r => r.FinalBarraIgualAoRepintado < 0.999)} de {rs.Count}; só no conteúdo: {rs.Count(r => r.FinalConteudoIgualAoRepintado < 0.999)} de {rs.Count}");
        Console.WriteLine($"  estado final sujo (janela inteira diferente de um repaint forçado, < 99,9 %): {rs.Count(r => r.FinalIgualAoRepintado < 0.999)} de {rs.Count} trocas; pior {rs.Min(r => r.FinalIgualAoRepintado):P2}");
        Console.WriteLine($"  superfície GDI (o que o DWM comporia em qualquer instante): estados de pintura por troca {Media(r => r.EstadosSuperficie):0.0}; intermediários (nem A nem B, só conteúdo) {Media(r => r.EstadosIntermediarios):0.00} por troca, {Media(r => r.IntermediariosMs):0.0} ms de pé, o maior {rs.Max(r => r.MaiorIntermediarioMs):0.0} ms; quem os deixou: {string.Join(" | ", rs.Select(r => r.Intermediarios).Where(x => x != "").Distinct())}");
        foreach (var l in pares) Console.WriteLine("  " + l);
        Console.WriteLine($"RESUMO (sem a Mumu, que anima){(web ? " [web]" : "")}{(flyout ? " [com a barra flutuante aberta]" : "")}: {rs.Count} trocas; quadros piscados por troca: conteúdo {Media(r => r.PiscadosConteudo):0.00} (máx {rs.Max(r => r.PiscadosConteudo)}), coluna da barra {Media(r => r.PiscadosBarra):0.00} (máx {rs.Max(r => r.PiscadosBarra)}), janela toda {Media(r => r.PiscadosTodo):0.00} (máx {rs.Max(r => r.PiscadosTodo)}); ms piscando por troca: conteúdo {Media(r => r.PiscadoMsConteudo):0}, toda {Media(r => r.PiscadoMsTodo):0}; ApplyView médio {Media(r => r.ApplyMs):0} ms; ruído antes da troca {Media(r => r.RuidoAntes):0.00} quadros; intervalo entre fotos {Media(r => r.IntervaloMedioMs):0.0} ms");
        foreach (var k in rs.SelectMany(r => r.Erase.Keys).Distinct().OrderBy(x => x))
            Console.WriteLine($"  mensagens por troca em '{k}': WM_ERASEBKGND {rs.Average(r => r.Erase.GetValueOrDefault(k)):0.0}, WM_PAINT {rs.Average(r => r.Paint.GetValueOrDefault(k)):0.0}");
        foreach (var k in rs.SelectMany(r => r.Paint.Keys).Except(rs.SelectMany(r => r.Erase.Keys)).Distinct().OrderBy(x => x))
            Console.WriteLine($"  mensagens por troca em '{k}': WM_ERASEBKGND 0.0, WM_PAINT {rs.Average(r => r.Paint.GetValueOrDefault(k)):0.0}");
        Console.WriteLine($"linhas em {json}");
        if (limite >= 0 && Media(r => r.PiscadosConteudo) > limite) throw new Exception($"{Media(r => r.PiscadosConteudo):0.00} quadros piscados por troca no conteúdo (limite {limite})");
    }

    static object? Call(object o, string nome, params object?[] args)
    {
        var m = o.GetType().GetMethods(Hidden | BindingFlags.Public).First(x => x.Name == nome && x.GetParameters().Length == args.Length);
        return m.Invoke(o, args);
    }
}

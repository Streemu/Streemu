using System.Drawing.Imaging;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using Streemu;
using Streemu.Ui.Web;

/// <summary>
/// A barra web com muitos amigos (STREEMU_TEST_BARRA_AMIGOS) e a página real, dentro do <c>--encaixe-barra-check</c>. Dois guardas de campo de 2026-12-14:
/// (1) o cartão do amigo aberto pela barra: com o trilho recolhido e o fichário na casca, clicar num amigo offline deixava a barra e a casca desencontradas (um painel liso cobria a metade esquerda da tela e a barra
/// encolhia por baixo do cartão). O cartão é uma camada POR CIMA: a casca nunca muda de lugar por causa dele, o navegador da barra só cresce para dar onde desenhá-lo, o que não é barra nem cartão deixa a tela de baixo à vista
/// (<c>Control.Region</c> da janelinha) e, fechado o cartão, tudo volta; (2) o trilho recolhido com a lista cheia: só avatares inteiros, sem rolagem à vista e o grupo "+N" centrado.
/// Com <c>STREEMU_TEST_FOTOS=&lt;pasta&gt;</c> grava PNGs da janela (PrintWindow, fora da tela).
/// </summary>
static class BarraCartaoBehavior
{
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    static T Field<T>(object o, string nome) => (T)o.GetType().GetField(nome, Any)!.GetValue(o)!;
    static object? CallAny(object o, string nome, params object[] args) => o.GetType().GetMethod(nome, Any)!.Invoke(o, args);
    static bool Colapsada(Control side) => (bool)side.GetType().GetProperty("Collapsed")!.GetValue(side)!;

    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    static async Task Settle(int ms)
    {
        long fim = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < fim) { Application.DoEvents(); await Task.Delay(15); }
    }

    static async Task<bool> Ate(Func<Task<bool>> cond, int ms)
    {
        long fim = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < fim) { if (await cond()) return true; await Settle(50); }
        return false;
    }

    static async Task<string> Js(CascaWeb c, string script) => (await c.ExecutarAsync(script)).Trim('"');

    /// <summary>Grava a janela inteira (com a página da barra e da casca por dentro) em PNG, se a pasta de fotos foi pedida.</summary>
    static void Foto(MainForm form, string nome)
    {
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_FOTOS") is not { Length: > 0 } pasta) return;
        try
        {
            Directory.CreateDirectory(pasta);
            using var bmp = new Bitmap(form.Width, form.Height);
            using (var g = Graphics.FromImage(bmp))
            {
                var dc = g.GetHdc();
                try { PrintWindow(form.Handle, dc, 2); } finally { g.ReleaseHdc(dc); }
            }
            bmp.Save(Path.Combine(pasta, nome + ".png"), ImageFormat.Png);
        }
        catch (Exception e) { Console.WriteLine($"foto {nome}: {e.GetType().Name}"); }
    }

    /// <summary>
    /// O trilho recolhido com muitos amigos (campo de 2026-12-14: o último avatar cortado ao meio, a rolagem roxa grossa na lateral e o grupo Offline "+N" torto). Nas alturas de janela dadas confere que a lista
    /// mostra só avatares inteiros, sem barra de rolagem à vista, cada avatar dentro da largura do trilho e o grupo "+N" centrado; imprime as medidas.
    /// </summary>
    public static async Task TrilhoAsync(MainForm form, List<string> problems, params int[] alturas)
    {
        var side = Field<Control>(form, "_side");
        var barra = Field<CascaWeb>(form, "_barraWeb");
        if (!Colapsada(side)) { CallAny(form, "ToggleSidebar"); await Settle(400); }
        var tamanhoDeAntes = form.Size;
        foreach (int altura in alturas)
        {
            form.Size = new Size(1100, altura);
            await Settle(700);
            const string Medir = @"(() => {
              const r = document.querySelector('.barra-amigos-rolagem'); if (!r) return 'sem-lista';
              const rr = r.getBoundingClientRect();
              const linhas = [...r.querySelectorAll('.barra-amigo')];
              const inteiras = linhas.filter(l => { const b = l.getBoundingClientRect(); return b.top >= rr.top - 0.5 && b.bottom <= rr.bottom + 0.5; }).length;
              const cortadas = linhas.filter(l => { const b = l.getBoundingClientRect(); return b.bottom > rr.top + 0.5 && b.top < rr.bottom - 0.5 && (b.top < rr.top - 0.5 || b.bottom > rr.bottom + 0.5); }).length;
              const largura = document.querySelector('.barra').getBoundingClientRect().width;
              const fora = linhas.filter(l => { const a = l.querySelector('.moldurado, .avatar'); if (!a) return false; const b = a.getBoundingClientRect(); return b.left < -0.5 || b.right > largura + 0.5; }).length;
              const cab = document.querySelector('.barra-offline-cab'); let cx = 'sem';
              if (cab) { const c = cab.getBoundingClientRect(); const filhos = [...cab.children].filter(f => getComputedStyle(f).display !== 'none').map(f => { const b = f.getBoundingClientRect(); return Math.abs((b.left + b.right) / 2 - (c.left + c.right) / 2); }); cx = filhos.length ? Math.max(...filhos).toFixed(1) : 'nada'; }
              const barraRolagem = r.offsetWidth - r.clientWidth;
              return [Math.round(rr.height), inteiras, cortadas, fora, cx, barraRolagem, Math.round(document.documentElement.clientHeight)].join(',');
            })()";
            string medida = await Js(barra, Medir);
            Console.WriteLine($"trilho: janela 1100x{altura} (altura da lista, inteiras, cortadas, fora, desvio do +N, barra de rolagem, viewport) = {medida}");
            Foto(form, $"trilho-{altura}");
            var p = medida.Split(',');
            if (p.Length < 7) { problems.Add($"trilho {altura}: sem medida ({medida})"); continue; }
            if (p[2] != "0") problems.Add($"trilho {altura}: {p[2]} avatar(es) cortado(s) pela borda da lista");
            if (p[3] != "0") problems.Add($"trilho {altura}: {p[3]} avatar(es) fora da largura do trilho");
            if (p[5] != "0") problems.Add($"trilho {altura}: a rolagem ocupa {p[5]} px na lateral (deveria estar oculta no trilho)");
            if (double.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var desvio) && desvio > 1.0) problems.Add($"trilho {altura}: o grupo +N está {desvio} px fora do centro");
            if (altura >= 700 && int.TryParse(p[1], out int inteiras) && inteiras < 2) problems.Add($"trilho {altura}: só {inteiras} avatar inteiro na lista (esperado ao menos 2)");
        }
        form.Size = tamanhoDeAntes;
        await Settle(500);
    }

    /// <summary>
    /// Com a interface só web, o mouse sobre o trilho recolhido abre a barra por cima pelo <c>TickBarraWeb</c> de verdade (a trava da flutuante de reserva já a impediu de abrir). A posição do mouse e
    /// o "é a nossa janela que está sob ele" são do teste: a janela fica fora da tela, e o mouse de quem está no PC não se mexe.
    /// </summary>
    public static async Task HoverNoTrilhoAsync(MainForm form, List<string> problems)
    {
        var side = Field<Control>(form, "_side");
        var host = Field<Control>(form, "_barraHost");
        CallAny(form, "ShowView", false);
        if (!Colapsada(side)) CallAny(form, "ToggleSidebar");
        await Settle(500);
        if (!(bool)typeof(MainForm).GetProperty("InterfaceSoWeb", Any)!.GetValue(form)!) { problems.Add("hover no trilho: o teste precisa da interface só web"); return; }
        var posicao = typeof(MainForm).GetField("_posicaoDoMouse", BindingFlags.NonPublic | BindingFlags.Static)!;
        var janela = typeof(MainForm).GetField("_nossaJanelaSob", BindingFlags.NonPublic | BindingFlags.Static)!;
        var (posicaoDeVerdade, janelaDeVerdade) = (posicao.GetValue(null), janela.GetValue(null));
        var trilho = side.RectangleToScreen(side.ClientRectangle);
        var fora = new Point(trilho.Right + 600, trilho.Top + 5);
        var onde = fora;
        try
        {
            posicao.SetValue(null, new Func<Point>(() => onde));
            janela.SetValue(null, new Func<MainForm, Point, bool>((_, _) => true));
            await Settle(300);
            onde = new Point(trilho.Left + trilho.Width / 2, trilho.Top + trilho.Height / 2);
            bool abriu = await Ate(() => Task.FromResult(Field<bool>(form, "_barraPorHover") && host.Width > side.Width), 3000);
            Console.WriteLine($"hover no trilho: abriu={abriu} régua={side.Width} barra={host.Bounds}");
            if (!abriu) problems.Add("hover no trilho: com a interface só web o mouse sobre o trilho deveria abrir a barra por cima");
            onde = fora;
            if (!await Ate(() => Task.FromResult(!Field<bool>(form, "_barraPorHover") && host.Width == side.Width), 3000)) problems.Add("hover no trilho: tirar o mouse deveria fechar a barra");
        }
        finally
        {
            posicao.SetValue(null, posicaoDeVerdade);
            janela.SetValue(null, janelaDeVerdade);
            CallAny(form, "ToggleSidebar");
            await Settle(400);
        }
    }

    /// <summary>A queda do renderizador (avisada à casca da barra) recarrega a página: a barra de sempre volta até o <c>barra.pronta</c> novo.</summary>
    public static async Task RecargaDaBarraAsync(MainForm form, List<string> problems)
    {
        var side = Field<Control>(form, "_side");
        bool Escondida() => (bool)side.GetType().GetProperty("ContentHidden")!.GetValue(side)!;
        var casca = Field<CascaWeb>(form, "_barraWeb");
        bool voltouADeSempre = false;
        CallAny(casca, "AoCair", Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.RenderProcessExited);
        bool recarregou = await Ate(() =>
        {
            voltouADeSempre |= !Field<bool>(form, "_barraPronta") && !Escondida();
            return Task.FromResult(voltouADeSempre && Field<bool>(form, "_barraPronta") && Escondida());
        }, 30_000);
        Console.WriteLine($"recarga da barra: de sempre no meio={voltouADeSempre} pronta de novo={recarregou}");
        if (!recarregou) problems.Add($"recarga da barra: a de sempre deveria aparecer até a página nova avisar pronta (apareceu={voltouADeSempre})");
    }

    /// <summary>
    /// Página que carrega e nunca manda <c>barra.pronta</c> (simulada voltando o estado para "não pronta" com o prazo curto): com a janela minimizada o prazo não corre; à vista, ele vence e a barra
    /// web sai de cena. Deixa a barra descartada.
    /// </summary>
    public static async Task PrazoDaProntaAsync(MainForm form, List<string> problems)
    {
        var prazo = typeof(MainForm).GetField("_prazoDaBarraProntaMs", BindingFlags.NonPublic | BindingFlags.Static)!;
        var antes = prazo.GetValue(null);
        try
        {
            prazo.SetValue(null, 600);
            form.WindowState = FormWindowState.Minimized;
            await Settle(300);
            typeof(MainForm).GetField("_barraPronta", Any)!.SetValue(form, false);
            CallAny(form, "IniciarPrazoDaBarra");
            await Settle(1500);
            if (Field<bool>(form, "_barraDesistiu")) problems.Add("prazo da barra: não pode vencer com a janela minimizada");
            form.WindowState = FormWindowState.Normal;
            bool desistiu = await Ate(() => Task.FromResult(Field<bool>(form, "_barraDesistiu")), 8000);
            Console.WriteLine($"prazo da barra: desistiu={desistiu}");
            if (!desistiu) problems.Add("prazo da barra: sem barra.pronta e à vista, a barra web deveria ser descartada");
            var sessao = Field<object>(form, "_barraSessao");
            if (sessao.GetType().GetProperty("Fallback")!.GetValue(sessao)?.ToString() != "SemPronta") problems.Add("prazo da barra: o motivo deveria ser sem_pronta");
            if (CascaWeb.Sessao.Fallback != null || CascaWeb.Sessao.Quedas != 0) problems.Add("prazo da barra: a desistência da barra não pode contar na sessão da casca");
        }
        finally { prazo.SetValue(null, antes); }
    }

    /// <summary>O cartão do amigo offline com o trilho recolhido e o fichário de pé na casca, nos dois jeitos de a barra estar: só o trilho (o cartão a abre por cima) e aberta pelo mouse, encaixada, como nas Configurações.</summary>
    public static async Task CartaoAsync(MainForm form, List<string> problems)
    {
        var side = Field<Control>(form, "_side");
        // o mouse de verdade de quem está no PC não pode fechar o cartão do teste (um clique fora o fecha): o app lê o mouse por este ponto, que o teste controla
        var mouse = typeof(MainForm).GetField("_mouseApertado", BindingFlags.NonPublic | BindingFlags.Static)!;
        var mouseDeVerdade = mouse.GetValue(null);
        mouse.SetValue(null, new Func<bool>(() => false));
        try { await CartaoComMouseDoTesteAsync(form, problems, mouse); }
        finally { mouse.SetValue(null, mouseDeVerdade); }
    }

    static async Task CartaoComMouseDoTesteAsync(MainForm form, List<string> problems, FieldInfo mouse)
    {
        var side = Field<Control>(form, "_side");
        if (!Colapsada(side)) { CallAny(form, "ToggleSidebar"); await Settle(400); }
        CallAny(form, "AbrirFicharioNaCasca", null!, null!);
        bool noFichario = await Ate(() => Task.FromResult(Field<string?>(form, "_telaNaCasca") == "fichario" && Field<bool>(form, "_cascaPaginaPronta")), 30_000);
        if (!noFichario) { problems.Add("cartão: o fichário não abriu na casca em 30 s"); return; }
        await Settle(800);
        await CenarioAsync(form, problems, peloMouse: false);
        await CenarioAsync(form, problems, peloMouse: true);
        await CenarioAsync(form, problems, peloMouse: false, porCima: true);

        // um clique do mouse FORA da barra e do cartão (o mouse de verdade está fora de ambos): o cartão fecha e o espaço volta. A janelinha recortada não deixa a página ver esse clique; quem o vê é o app
        var host = Field<Control>(form, "_barraHost");
        var barra = Field<CascaWeb>(form, "_barraWeb");
        await Js(barra, "document.querySelector('#barra-offline [data-abre-cartao]')?.click(); 'ok'");
        bool abriu = await Ate(async () => await Js(barra, "document.querySelector('.cartao-perfil') ? 'sim' : 'nao'") == "sim", 8000);
        await Settle(500);
        if (!abriu) { problems.Add("clique fora: o cartão não abriu"); return; }
        if (host.Region == null) problems.Add("clique fora: o cartão aberto deveria ter a região recortada");
        mouse.SetValue(null, new Func<bool>(() => true));
        bool fechou = await Ate(async () => await Js(barra, "document.querySelector('.cartao-perfil') ? 'sim' : 'nao'") == "nao" && host.Region == null && host.Width == side.Width, 4000);
        mouse.SetValue(null, new Func<bool>(() => false));
        Console.WriteLine($"clique fora: fechou={fechou} barra={host.Bounds} regiao={(host.Region == null ? "nenhuma" : "sim")}");
        if (!fechou) problems.Add("clique fora: um clique fora da barra e do cartão deveria fechar o cartão e devolver o espaço");
        await Settle(400);

        // Esc fecha o cartão aberto (a casca não se mexe e o espaço volta)
        var cascaDoEsc = Field<Control>(form, "_cascaHost").Bounds;
        await Js(barra, "document.querySelector('#barra-offline [data-abre-cartao]')?.click(); 'ok'");
        bool abriuEsc = await Ate(async () => await Js(barra, "document.querySelector('.cartao-perfil') ? 'sim' : 'nao'") == "sim", 8000);
        await Settle(400);
        if (!abriuEsc) { problems.Add("esc: o cartão não abriu"); return; }
        await Js(barra, "document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true })); 'ok'");
        bool fechouEsc = await Ate(async () => await Js(barra, "document.querySelector('.cartao-perfil') ? 'sim' : 'nao'") == "nao" && host.Region == null && host.Width == side.Width, 4000);
        Console.WriteLine($"esc: fechou={fechouEsc} barra={host.Bounds}");
        if (!fechouEsc) problems.Add("esc: Esc deveria fechar o cartão e devolver o espaço");
        if (Field<Control>(form, "_cascaHost").Bounds != cascaDoEsc) problems.Add("esc: a casca mudou de lugar com o cartão");
        await Settle(300);
    }

    /// <summary>
    /// Sair do fichário solta tudo (2026-12-19): o fichário escondido seguia vivo (a ambiência tocava nas outras telas). Para uma tela WinForms o app manda <c>tela.fechada</c> e a página o desmonta; para as
    /// Configurações, o <c>tela.aberta</c> da outra tela faz o mesmo; a volta monta de novo. As leituras da página saem antes dos 5 s da suspensão do navegador escondido.
    /// </summary>
    public static async Task SairDoFicharioAsync(MainForm form, List<string> problems)
    {
        CallAny(form, "AbrirFicharioNaCasca", null!, null!);
        if (!await Ate(() => Task.FromResult(Field<string?>(form, "_telaNaCasca") == "fichario" && Field<bool>(form, "_cascaPaginaPronta")), 30_000)) { problems.Add("sair do fichário: o fichário não abriu na casca em 30 s"); return; }
        var casca = Field<CascaWeb>(form, "_cascaWeb");
        const string ComFichario = "(() => { const f = document.querySelector('.fich-pagina'); return f && !f.hidden && f.childElementCount > 0 ? 'sim' : 'nao'; })()";
        const string SemFichario = "(() => { const f = document.querySelector('.fich-pagina'); return f && f.childElementCount === 0 && !document.querySelector('.enf') ? 'sim' : 'nao'; })()";
        if (!await Ate(async () => await Js(casca, ComFichario) == "sim", 10_000)) { problems.Add("sair do fichário: a página não montou o fichário"); return; }

        // para uma tela WinForms (sai das Configurações, onde o fichário mora): tela.fechada, e o fichário sai do DOM antes de o navegador ser suspenso
        CallAny(form, "ShowView", false);
        bool saiu = Field<string?>(form, "_telaNaCasca") == null;
        bool soltou = saiu && await Ate(async () => await Js(casca, SemFichario) == "sim", 4000);
        Console.WriteLine($"sair do fichário (WinForms): telaNaCasca={Field<string?>(form, "_telaNaCasca") ?? "nenhuma"} soltou={soltou}");
        if (!saiu) problems.Add("sair do fichário: sair das Configurações deveria deixar a casca sem tela");
        else if (!soltou) problems.Add("sair do fichário: com o tela.fechada a página deveria desmontar o fichário (ele seguia vivo escondido)");
        if (casca.Ponte.Contadores.Count != 0) problems.Add($"sair do fichário: a ponte recusou algo ({string.Join(", ", casca.Ponte.Contadores.Select(c => $"{c.Key}={c.Value}"))})");

        // a volta monta de novo
        CallAny(form, "AbrirFicharioNaCasca", null!, null!);
        bool voltou = await Ate(async () => Field<string?>(form, "_telaNaCasca") == "fichario" && await Js(casca, ComFichario) == "sim", 10_000);
        if (!voltou) problems.Add("sair do fichário: a volta deveria montar o fichário de novo");

        // para outra tela da casca (as Configurações): o tela.aberta delas o solta, e elas aparecem. Pela engrenagem de verdade (o evento da barra, que zera o pedido do fichário antes do ShowSettings)
        var lado = Field<object>(form, "_side");
        ((Delegate?)lado.GetType().GetField("SettingsClicked", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(lado))?.DynamicInvoke();
        bool trocou = await Ate(async () => Field<string?>(form, "_telaNaCasca") == "configuracoes" && await Js(casca, SemFichario) == "sim" && await Js(casca, "document.querySelector('.config-pagina')?.hidden === false ? 'sim' : 'nao'") == "sim", 10_000);
        Console.WriteLine($"sair do fichário (Configurações): voltou={voltou} trocou={trocou}");
        if (!trocou) problems.Add("sair do fichário: trocar para as Configurações deveria desmontar o fichário e mostrar as Configurações");

        CallAny(form, "AbrirFicharioNaCasca", null!, null!); // deixa como estava: o fichário na casca
        await Ate(async () => await Js(casca, ComFichario) == "sim", 10_000);
        await Settle(300);
    }

    /// <summary>
    /// O cartão da PRÓPRIA pessoa (campo de 2026-12-16: clicar na insígnia ou na foto do rodapé deixava a barra cortada à direita): com a conta de mentira (<see cref="BarraEuDeMentira"/>) clica o avatar e a insígnia do
    /// rodapé com a barra recolhida e aberta por cima pelo hover, e confere que todo botão desenhado da barra está dentro da região visível da janelinha.
    /// </summary>
    public static async Task CartaoDoEuAsync(MainForm form, List<string> problems)
    {
        var mouse = typeof(MainForm).GetField("_mouseApertado", BindingFlags.NonPublic | BindingFlags.Static)!;
        var mouseDeVerdade = mouse.GetValue(null);
        mouse.SetValue(null, new Func<bool>(() => false));
        try
        {
            foreach (string alvo in new[] { "eu", "insignia" })
                foreach (var modo in new[] { "trilho", "cima", "aberta" })
                    await CartaoDoEuCenarioAsync(form, problems, alvo, modo);
            await EditarPerfilAsync(form, problems);
        }
        finally { mouse.SetValue(null, mouseDeVerdade); }
    }

    /// <summary>
    /// "Editar perfil" no cartão da própria pessoa: o clique na página da barra abre, na OUTRA página (a casca), o fichário já com o Ateliê na aba Nome. O pedido vale uma vez: sair e voltar ao fichário não reabre o Ateliê.
    /// </summary>
    static async Task EditarPerfilAsync(MainForm form, List<string> problems)
    {
        const string AbaNome = "document.querySelector('.atl [data-foco=\"aba-nome\"]')?.getAttribute('aria-selected') === 'true' ? 'sim' : 'nao'";
        const string SoFichario = "document.querySelector('.fich-pagina')?.childElementCount > 0 && !document.querySelector('.atl') ? 'sim' : 'nao'";
        var barra = Field<CascaWeb>(form, "_barraWeb");
        await Js(barra, "document.querySelector('[data-foco=eu]').click(); 'ok'");
        if (!await Ate(async () => await Js(barra, "document.querySelector('[data-foco=editar-perfil]') ? 'sim' : 'nao'") == "sim", 8000)) { problems.Add("editar perfil: o cartão da própria pessoa não tem o botão"); return; }
        Foto(form, "editar-perfil-0-cartao");
        await Js(barra, "document.querySelector('[data-foco=editar-perfil]').click(); 'ok'");
        bool abriu = await Ate(async () => Field<string?>(form, "_telaNaCasca") == "fichario" && Field<bool>(form, "_cascaPaginaPronta") && await Js(Field<CascaWeb>(form, "_cascaWeb"), AbaNome) == "sim", 30_000);
        await Settle(600);
        Foto(form, "editar-perfil-1-atelie");
        if (!abriu) { problems.Add("editar perfil: o fichário deveria abrir com o Ateliê na aba Nome"); return; }
        var casca = Field<CascaWeb>(form, "_cascaWeb");
        CallAny(form, "ShowView", false);
        await Ate(async () => await Js(casca, "document.querySelector('.atl') ? 'sim' : 'nao'") == "nao", 4000);
        CallAny(form, "AbrirFicharioNaCasca", null!, null!);
        bool limpo = await Ate(async () => await Js(casca, SoFichario) == "sim", 10_000);
        await Settle(1000);
        limpo = limpo && await Js(casca, SoFichario) == "sim";
        Console.WriteLine($"editar perfil: abriu={abriu} volta sem o Ateliê={limpo}");
        if (!limpo) problems.Add("editar perfil: voltar ao fichário não pode reabrir o Ateliê (o pedido vale uma vez)");
    }

    static async Task CartaoDoEuCenarioAsync(MainForm form, List<string> problems, string alvo, string modo)
    {
        bool porCima = modo == "cima", aberta = modo == "aberta"; // aberta = a barra encaixada aberta (232 px), o caso do vídeo de 2026-12-16
        string nome = $"cartão do eu ({alvo}, {(porCima ? "barra por cima" : aberta ? "barra aberta" : "trilho")})";
        string seletor = alvo == "insignia" ? ".barra-eu-insignia" : "[data-foco=eu]"; // o rodapé é um botão só: clicar na insígnia, dentro dele, também abre o cartão
        var side = Field<Control>(form, "_side");
        var host = Field<Control>(form, "_barraHost");
        var barra = Field<CascaWeb>(form, "_barraWeb");
        if (Colapsada(side) == aberta) { CallAny(form, "ToggleSidebar"); await Settle(400); }
        var tique = Field<System.Windows.Forms.Timer>(form, "_hoverTimer");
        if (!(await Ate(async () => await Js(barra, $"document.querySelector('{seletor}') ? 'sim' : 'nao'") == "sim", 20_000))) { problems.Add($"{nome}: o rodapé da barra não tem o botão (a conta de mentira não entrou?)"); return; }
        if (porCima) { tique.Stop(); CallAny(form, "DefinirBarraPorCima", true); await Ate(() => Task.FromResult(host.Width > 150), 3000); await Settle(500); }
        Console.WriteLine($"{nome}: antes régua={side.Width} barra={host.Bounds} dpi={form.DeviceDpi} escala={Streemu.Util.UiScale.Factor(host)}");
        string slug = $"eu-{alvo}-{modo}";
        Foto(form, slug + "-0-antes");
        // o botão pode estar escondido no trilho (a insígnia só aparece com a barra aberta): o clique do teste vai no que existe
        // a largura da coluna da barra e o rodapé (foto, XP, ajustes, insígnia) logo após o clique, ANTES de o cartão nascer: a janelinha já cresceu mas a página não pode se diagramar na largura nova (vídeo de 2026-12-16)
        const string medirRodape = @"(() => { const b = document.querySelector('.barra').getBoundingClientRect(); const xp = document.querySelector('.barra-xp'); const vis = [...document.querySelectorAll('.barra-rodape button')].filter(x => x.offsetParent !== null).length; return Math.round(b.width) + ',' + (xp ? Math.round(xp.getBoundingClientRect().width) : -1) + ',' + vis; })()";
        string antesDoClique = await Js(barra, medirRodape);
        string clicou = await Js(barra, $"(() => {{ const b = document.querySelector('{seletor}'); if (!b || b.offsetParent === null) return 'escondido'; b.click(); return 'ok'; }})()");
        if (clicou == "ok")
        {
            var instantes = new List<string>();
            int espera = 0;
            foreach (int t in new[] { 0, 50, 150 }) { if (t > espera) await Task.Delay(t - espera); espera = t; instantes.Add(await Js(barra, medirRodape)); }
            Console.WriteLine($"{nome}: rodapé antes={antesDoClique} logo após o clique (0/50/150 ms)={string.Join(" | ", instantes)}");
            foreach (var m in instantes) if (m != antesDoClique) problems.Add($"{nome}: logo após o clique o rodapé mudou (largura da barra, do XP, botões): antes={antesDoClique} depois={m}");
        }
        if (clicou != "ok") { if (porCima) tique.Start(); Console.WriteLine($"{nome}: {clicou}, pulei"); await Settle(300); return; }
        bool abriu = await Ate(async () => await Js(barra, "document.querySelector('.cartao-perfil') ? 'sim' : 'nao'") == "sim", 8000);
        if (porCima) tique.Start();
        await Settle(1500);
        double fator = Streemu.Util.UiScale.Factor(host) * host.DeviceDpi / 96.0;
        string medida = await Js(barra, @"(() => {
          const t = document.querySelector('.casca-trilho'); const b = document.querySelector('.barra').getBoundingClientRect();
          const botoes = [...document.querySelectorAll('.barra button, .barra .barra-xp')].filter(x => x.offsetParent !== null).map(x => { const r = x.getBoundingClientRect(); return [x.dataset.foco || x.className, Math.round(r.left), Math.round(r.top), Math.round(r.right), Math.round(r.bottom)].join(':'); });
          return [t.dataset.estado + '/' + t.dataset.largo, Math.round(b.width), document.documentElement.clientWidth, botoes.join('|')].join(';');
        })()");
        var regiao = host.Region;
        Console.WriteLine($"{nome}: durante abriu={abriu} régua={side.Width} barra={host.Bounds} regiao={(regiao == null ? "nenhuma" : "sim")} porHover={Field<bool>(form, "_barraPorHover")} fator={fator:0.###} medida={medida}");
        Foto(form, slug + "-1-durante");
        if (!abriu) problems.Add($"{nome}: o cartão não abriu");
        else if (regiao != null)
        {
            // o cartão nasce à direita da BARRA inteira, nunca por cima do XP, dos ajustes e da insígnia do rodapé (a âncora é só a foto, à esquerda)
            var lados = (await Js(barra, "(() => { const c = document.querySelector('.cartao-perfil').getBoundingClientRect(); const b = document.querySelector('.barra').getBoundingClientRect(); return c.left + ',' + b.right; })()")).Split(',');
            if (double.Parse(lados[0], CultureInfo.InvariantCulture) < double.Parse(lados[1], CultureInfo.InvariantCulture) - 0.5) problems.Add($"{nome}: o cartão (x {lados[0]}) cobre a barra (borda {lados[1]} px CSS)");
            // todo botão da barra tem de ficar à vista: o centro da borda direita de cada um dentro da região
            foreach (var item in medida.Split(';')[3].Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = item.Split(':');
                if (p.Length < 5) continue;
                int dir = (int)(double.Parse(p[3], CultureInfo.InvariantCulture) * fator) - 2, meio = (int)((double.Parse(p[2], CultureInfo.InvariantCulture) + double.Parse(p[4], CultureInfo.InvariantCulture)) / 2 * fator);
                if (meio < 0 || meio > host.Height) continue; // amigo rolado para fora da lista
                if (!regiao.IsVisible(new Point(dir, meio))) problems.Add($"{nome}: \"{p[0]}\" ficou cortado pela região da janelinha (borda direita x={dir})");
            }
        }
        await Js(barra, "document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true })); 'ok'");
        await Ate(() => Task.FromResult(host.Region == null && host.Width == side.Width || porCima && host.Region == null), 5000);
        await Settle(600);
        Console.WriteLine($"{nome}: depois régua={side.Width} barra={host.Bounds} regiao={(host.Region == null ? "nenhuma" : "sim")}");
        Foto(form, slug + "-2-depois");
        if (host.Region != null) problems.Add($"{nome}, cartão fechado: a janelinha ainda está recortada");
    }

    /// <summary>porCima: a barra recolhida aberta só pelo hover, POR CIMA do conteúdo (<c>_barraPorHover</c>; a régua segue no trilho). Campo de 2026-12-16: clicar na insígnia ou na foto com ela assim deixava a barra cortada.</summary>
    static async Task CenarioAsync(MainForm form, List<string> problems, bool peloMouse, bool porCima = false)
    {
        string nome = porCima ? "cartão (barra aberta por cima, pelo hover)" : peloMouse ? "cartão (barra aberta pelo mouse)" : "cartão (só o trilho)";
        string foto = porCima ? "cartao-hover" : peloMouse ? "cartao-mouse" : "cartao-trilho";
        var side = Field<Control>(form, "_side");
        var host = Field<Control>(form, "_barraHost");
        var casca = Field<Control>(form, "_cascaHost");
        var barra = Field<CascaWeb>(form, "_barraWeb");

        if (!(await Ate(async () => await Js(barra, "String(document.querySelectorAll('[data-abre-cartao]').length)") is not ("0" or ""), 15_000))) { problems.Add($"{nome}: a lista de amigos de teste não apareceu na barra"); return; }
        // o mouse de verdade não está na janela de teste: o tique de 80 ms fecharia a barra aberta pelo mouse na hora. Fica parado até o cartão abrir, e a partir daí roda com o mouse FORA da barra e do cartão
        // (o caso do campo: o mouse está no cartão, que não é a régua)
        var tique = Field<System.Windows.Forms.Timer>(form, "_hoverTimer");
        if (peloMouse) { tique.Stop(); CallAny(form, "AbrirPeloMouse"); await Ate(() => Task.FromResult(side.Width > 150), 3000); await Settle(500); }
        if (porCima) { tique.Stop(); CallAny(form, "DefinirBarraPorCima", true); await Ate(() => Task.FromResult(host.Width > 150), 3000); await Settle(500); }

        var cascaAntes = casca.Bounds; var hostAntes = host.Bounds; int ladoAntes = side.Width;
        Console.WriteLine($"{nome}: antes régua={ladoAntes} recolhida={Colapsada(side)} abertaPeloMouse={Field<bool>(form, "_abertaPeloMouse")} animando={Field<bool>(form, "_animandoBarra")} casca={cascaAntes} barra={hostAntes}");
        if (porCima && (!Field<bool>(form, "_barraPorHover") || ladoAntes >= 150)) problems.Add($"{nome}: a barra não abriu por cima, com a régua no trilho (régua {ladoAntes}); o cenário não foi exercitado");
        if (peloMouse && ladoAntes < 150) problems.Add($"{nome}: a barra não abriu encaixada pelo mouse (régua {ladoAntes}); o cenário não foi exercitado");
        Foto(form, foto + "-0-antes");

        // abre o grupo offline (se ainda fechado) e clica no primeiro amigo dele
        await Js(barra, "if (!document.querySelector('#barra-offline [data-abre-cartao]')) document.querySelector('.barra-offline-cab')?.click(); 'ok'");
        await Settle(300);
        string clicou = await Js(barra, "(() => { const b = document.querySelector('#barra-offline [data-abre-cartao]'); if (!b) return 'sem'; b.click(); return 'ok'; })()");
        if (clicou != "ok") { tique.Start(); problems.Add($"{nome}: não achei um amigo offline para clicar ({clicou})"); return; }
        bool abriu = await Ate(async () => await Js(barra, "document.querySelector('.cartao-perfil') ? 'sim' : 'nao'") == "sim", 8000);
        if (peloMouse || porCima) tique.Start();
        await Settle(1200); // com o cartão aberto o tique de 80 ms roda vários passes (o mouse de verdade está fora): nada pode se mexer
        var cascaDurante = casca.Bounds; var hostDurante = host.Bounds; int ladoDurante = side.Width;
        string cartaoCss = await Js(barra, "(() => { const c = document.querySelector('.cartao-perfil'); if (!c) return 'sem'; const r = c.getBoundingClientRect(); return [r.left, r.top, r.width, r.height].map(Math.round).join(','); })()");
        string estado = await Js(barra, "(() => { const t = document.querySelector('.casca-trilho'); return t.dataset.estado + '/' + t.dataset.largo; })()");
        // a largura (px CSS) que a página desenha para a barra: o trilho (64) ou a aberta (232)
        double barraCss = double.Parse(await Js(barra, "String(document.querySelector('.barra').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
        double fator = Streemu.Util.UiScale.Factor(host) * host.DeviceDpi / 96.0; // px da tela por px CSS: a escala do app (1,12 a 120 dpi em 2560x1440) entra, como no PxDaPagina do app
        string estadoDoCartao = await Js(barra, "document.querySelector('.cartao-estado')?.textContent ?? 'sem'");
        var regiao = host.Region;
        Console.WriteLine($"{nome}: durante abriu={abriu} régua={ladoDurante} casca={cascaDurante} barra={hostDurante} regiao={(regiao == null ? "nenhuma" : "sim")} cartaoCss={cartaoCss} trilho={estado} estadoDoCartao={estadoDoCartao} dpi={form.DeviceDpi}");
        Foto(form, foto + "-1-durante");
        if (!abriu) { problems.Add($"{nome}: o cartão do amigo offline não abriu"); return; }
        if (cascaDurante != cascaAntes) problems.Add($"{nome}, cartão aberto: a casca mudou de lugar ({cascaAntes} -> {cascaDurante})");
        if (ladoDurante != ladoAntes) problems.Add($"{nome}, cartão aberto: a régua da barra mudou de largura ({ladoAntes} -> {ladoDurante}): a tela de baixo foi empurrada");
        if (estadoDoCartao != "Offline") problems.Add($"{nome}: o cartão do amigo offline deveria dizer \"Offline\" (disse \"{estadoDoCartao}\")");
        if (porCima)
        {
            // aberta por cima: o app recorta a janelinha na barra desenhada (232 dp), não no trilho; a página desenha a barra inteira (rodapé com XP, ajustes e avatar)
            if (!estado.StartsWith("hover/")) problems.Add($"{nome}: a página deveria desenhar a barra aberta por cima ({estado})");
            if (barraCss < 200) problems.Add($"{nome}: a barra aberta por cima ficou estreita com o cartão ({barraCss} px CSS)");
            if (!Field<bool>(form, "_barraPorHover")) problems.Add($"{nome}: o cartão não deveria fechar a barra aberta por cima");
        }
        else if (peloMouse)
        {
            if (!estado.EndsWith("/1")) problems.Add($"{nome}: com a barra aberta e o cartão aberto a página deveria estar no modo largo ({estado})");
            if (estado.StartsWith("recolhida")) problems.Add($"{nome}: com a barra aberta o cartão não pode deixá-la desenhada só com os ícones do trilho ({estado})");
            if (barraCss < 200) problems.Add($"{nome}: a barra aberta ficou estreita com o cartão ({barraCss} px CSS)");
        }
        else
        {
            // decisão de 2026-12-14: do trilho o cartão abre AO LADO dele, sem abrir a barra (como no Discord)
            if (!estado.StartsWith("recolhida/")) problems.Add($"{nome}: com o cartão aberto a página deveria seguir desenhando o trilho recolhido ({estado})");
            if (barraCss > 80) problems.Add($"{nome}: o cartão aberto expandiu a barra ({barraCss} px CSS; o trilho tem 64)");
            if (host.Width <= side.Width) problems.Add($"{nome}: a janelinha deveria crescer até caber trilho + cartão (largura {host.Width}, régua {side.Width})");
            if (Field<bool>(form, "_barraPorHover")) problems.Add($"{nome}: o cartão aberto do trilho não deveria abrir a barra por cima");
        }
        // a janelinha é larga, mas só a barra e o cartão ficam à vista: o resto deixa a tela de baixo aparecer (e receber o clique)
        if (regiao == null) problems.Add($"{nome}: com o cartão aberto a janelinha larga da barra deveria ser recortada (Region) em volta da barra e do cartão");
        else
        {
            var c = cartaoCss.Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
            double f = Streemu.Util.UiScale.Factor(host) * host.DeviceDpi / 96.0;
            var meioDoCartao = new Point((int)((c[0] + c[2] / 2) * f), (int)((c[1] + c[3] / 2) * f));
            var vazioAcimaDoCartao = new Point((int)((c[0] + c[2] / 2) * f), 10);
            if (!regiao.IsVisible(meioDoCartao)) problems.Add($"{nome}: o meio do cartão ficou fora da região visível");
            if (!regiao.IsVisible(new Point(20, 10))) problems.Add($"{nome}: a barra ficou fora da região visível");
            // a barra desenhada (trilho, aberta ou aberta por cima) aparece inteira: o canto de baixo à direita dela (onde ficam o XP, os ajustes e o avatar do rodapé) está à vista
            if (!regiao.IsVisible(new Point((int)(barraCss * fator) - 6, host.Height - 10))) problems.Add($"{nome}: a barra desenhada ({barraCss} px CSS) ficou cortada pela região (o rodapé some)");
            if (regiao.IsVisible(vazioAcimaDoCartao)) problems.Add($"{nome}: o vazio entre a barra e o cartão deveria deixar a tela de baixo aparecer (fora da região), mas está à vista");
            // a barra recortada tem a largura da barra desenhada (trilho ou aberta), não a da barra aberta
            if (!peloMouse && regiao.IsVisible(new Point((int)(barraCss * fator) + 4, 10))) problems.Add($"{nome}: ao lado do trilho, acima do cartão, a tela de baixo deveria aparecer (a região cobre mais que o trilho)");
            if (!peloMouse && c[0] * fator < side.Width - 2) problems.Add($"{nome}: o cartão deveria ficar à direita do trilho (x {c[0]} px CSS)");
        }

        // fecha (o mesmo clique) e confere que tudo voltou
        await Js(barra, "document.querySelector('#barra-offline [data-abre-cartao]')?.click(); 'ok'");
        await Ate(async () => await Js(barra, "document.querySelector('.cartao-perfil') ? 'sim' : 'nao'") == "nao", 5000);
        // com a barra aberta pelo mouse e o mouse de verdade fora dela, ela recolhe sozinha depois do cartão (animada); só o trilho volta ao tamanho da régua
        await Ate(() => Task.FromResult(host.Width == side.Width && host.Region == null && (!peloMouse || side.Width < 150) && (!porCima || !Field<bool>(form, "_barraPorHover"))), 5000);
        await Settle(400);
        Console.WriteLine($"{nome}: depois régua={side.Width} casca={casca.Bounds} barra={host.Bounds} regiao={(host.Region == null ? "nenhuma" : "sim")}");
        Foto(form, foto + "-2-depois");
        if (host.Region != null) problems.Add($"{nome}, cartão fechado: a janelinha da barra ainda está recortada");
        if (host.Width != side.Width) problems.Add($"{nome}, cartão fechado: o navegador da barra ({host.Width}) não voltou à largura da régua ({side.Width})");
        if (!peloMouse && !porCima && (casca.Bounds != cascaAntes || host.Bounds != hostAntes)) problems.Add($"{nome}, cartão fechado: casca e barra não voltaram ({cascaAntes}/{hostAntes} -> {casca.Bounds}/{host.Bounds})");
        if (peloMouse && side.Width >= 150) problems.Add($"{nome}, cartão fechado: a barra aberta pelo mouse deveria recolher quando o mouse não está nela (régua {side.Width})");
        if (porCima && Field<bool>(form, "_barraPorHover")) problems.Add($"{nome}, cartão fechado: a barra aberta por cima deveria fechar quando o mouse não está nela");
        if (peloMouse) await Settle(600);
    }
}

using System.Diagnostics;
using Streemu.Net;
using Streemu.Ui.ReacoesNaTela;
using Streemu.Ui.Web;

/// <summary>
/// --menu-web-check (spec 048): a janela de página (<see cref="JanelaDePagina"/>) com a página de verdade no WebView2, fora da tela e sem tomar o foco. Confere o menu (itens, escolha, Esc),
/// o tempo de abrir (quente e depois de suspensa), a caixa de denúncia (devolve o pedido com a janela já escondida; nada é enviado) e a pergunta. Os cliques são do DOM, nunca SendInput.
/// Não prova: a posição na tela, o foco do teclado ao abrir e o fechamento ao clicar fora (precisam de janela ativa; roteiro à mão).
/// </summary>
static class MenuWebBehavior
{
    public static void Run()
    {
        if (!AmbienteWeb.Disponivel()) { Console.WriteLine("PULEI: o runtime da WebView2 não existe neste PC."); Environment.Exit(2); }
        using var dono = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-8000, 0), Size = new Size(900, 600), ShowInTaskbar = false };
        Exception? falha = null;
        dono.Shown += async (_, _) =>
        {
            try { await Conferir(dono); await ConferirSemMedida(dono); }
            catch (Exception e) { falha = e; }
            finally { dono.Close(); }
        };
        Application.Run(dono);
        if (falha != null) throw falha;
        Console.WriteLine("menu-web-check OK: menu, escolha, Esc, denúncia e pergunta na janela de página.");
    }

    static async Task Conferir(Form dono)
    {
        using var janela = new JanelaDePagina(dono, () => 1.0, _ => throw new InvalidOperationException("não era para cair no diálogo do Windows"), _ => { }) { ForaDaTelaParaTeste = true };
        janela.EsperaDaMedidaParaTeste(9_000);
        var relogio = Stopwatch.StartNew();
        Check(await janela.PrepararAsync(), "a página da janela não ficou pronta");
        Console.WriteLine($"  preparo (uma vez): {relogio.ElapsedMilliseconds} ms");

        int feitos = 0, fechados = 0;
        IReadOnlyList<ItemDeMenu> itens =
        [
            new("assistir", "Assistir", () => feitos++),
            new("silenciar", "Silenciar", () => feitos++),
            ItemDeMenu.Divisoria,
            new("acompanhar", "Continuar assistindo", Filhos: [new("acompanhar.5", "5 minutos", () => feitos++)]),
        ];
        Task<string> Js(string script) => janela.Casca!.ExecutarAsync(script);
        Task Esperar(string condicao, string motivo) => Ate(async () => await Js(condicao) == "true", 10_000, motivo);
        async Task Abrir(string chave)
        {
            Check(janela.MostrarMenu(chave, "Lia", () => itens, new Rectangle(0, 0, 10, 10), LadoDoMenu.Direita, () => fechados++, () => { }), "o menu não abriu");
            await Ate(() => janela.Visible && janela.Width > 100, 10_000, "a janela não mostrou o menu");
        }

        await Abrir("amigo:a");
        Check(janela.Width is >= 220 and <= 360 && janela.Height is > 100 and < 300, $"o tamanho veio da página: {janela.Size}");
        Check(await Js("document.querySelectorAll('[role^=menuitem]').length") == "4", "os itens do menu");
        double quente = janela.UltimaAberturaMs;
        await Js("document.querySelector('.menu-item').click()");
        await Ate(() => feitos == 1 && !janela.Visible && fechados == 1, 5_000, "a escolha não executou e fechou");

        await Task.Delay(400);
        await Abrir("amigo:b");
        double segunda = janela.UltimaAberturaMs;
        await Js("document.querySelector('.menu-item').dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}))");
        await Ate(() => !janela.Visible && fechados == 2, 5_000, "o Esc não fechou");

        await Task.Delay(7_000); // passa da suspensão (5 s escondida)
        await Abrir("amigo:c");
        double suspensa = janela.UltimaAberturaMs;
        janela.Cancelar();
        Console.WriteLine($"  abrir o menu: primeira {quente:0} ms, seguinte {segunda:0} ms, depois de suspensa {suspensa:0} ms");
        Check(segunda < 250 && suspensa < 1000, "abrir o menu demorou demais");

        // o menu de emotes (spec 060): a grade inteira numa tela só, os animados se mexendo, a escolha pelo clique e o Esc; com a animação desligada, todos parados
        string? emote = null;
        async Task AbrirEmotes(string chave, bool animar)
        {
            await Task.Delay(400);
            Check(janela.MostrarEmotes(chave, () => [.. Reacoes.Emotes.Select(id => new ItemDeMenu(id, id, () => emote = id))], animar, new Rectangle(0, 0, 10, 10), () => { }, () => fechados++, () => { }), "o menu de emotes não abriu");
            await Ate(() => janela.Visible && janela.Width > 300, 10_000, "a janela não mostrou os emotes");
        }
        const string Andando = "document.querySelectorAll('.emt-item img.andando').length";
        fechados = 0;
        await AbrirEmotes("emotes:p1", true);
        double emotesMs = janela.UltimaAberturaMs;
        Check(await Js("document.querySelectorAll('.emt-item').length") == $"{Reacoes.Emotes.Count}", "faltou emote no menu");
        await Esperar($"{Andando}==={Reacoes.Animados.Count}", "nem todos os animados se mexem");
        Check(await Js("(e=>Math.ceil(e.offsetWidth)+'x'+Math.ceil(e.scrollHeight+e.offsetHeight-e.clientHeight))(document.querySelector('.emt'))") == $"\"{janela.Width}x{janela.Height}\"", $"o menu de emotes não coube na janela: {janela.Size}");
        await Js("document.querySelector('.emt').dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowDown',bubbles:true}))");
        Check(await Js("document.activeElement.dataset.emote+document.querySelector('.emt-pe').textContent") == "\"smug:smug:\"", "a seta não entrou no primeiro emote");
        await Js("document.querySelector('[data-emote=jam]').closest('button').click()");
        await Ate(() => emote == "jam" && !janela.Visible && fechados == 1, 5_000, "o emote escolhido não voltou");
        Check(await Js("document.querySelectorAll('.emt').length") == "0", "fechado, o menu continuou montado");
        await AbrirEmotes("emotes:p2", false);
        await Task.Delay(500);
        Check(await Js(Andando) == "0", "com a animação desligada os emotes se mexeram");
        await Js("document.querySelector('.emt').dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}))");
        await Ate(() => !janela.Visible && fechados == 2, 5_000, "o Esc não fechou os emotes");
        await AbrirEmotes("emotes:p3", true);
        janela.FecharEmotes();
        Check(!janela.Visible && fechados == 3 && emote == "jam" && janela.Owner == dono, "fechar pelo app (a live acabou)");
        Console.WriteLine($"  abrir os emotes: {emotesMs:0} ms, {janela.Size}");

        // com grupos (spec 061): abas e seções; passando de 30, a busca. A arte é a da reserva com outros nomes, para não precisar de servidor.
        var servico = ImagensDosEmotes.Servico;
        GrupoDeEmotes Grupo(string nome, int quantos) => new("g-" + nome, nome, new CatalogoDeEmotes(1,
            [.. EmotesDaReserva.Lista.Take(quantos).Select(e => e with { Nome = $"{nome.ToLowerInvariant()}_{e.Nome}", Grupo = "g-" + nome })]));
        async Task AbrirComGrupos(string chave, params GrupoDeEmotes[] grupos)
        {
            servico.DefinirGrupos(grupos);
            janela.EmotesMudaram();
            await Task.Delay(400);
            Check(janela.MostrarEmotes(chave, () => [.. servico.Conjunto.Menu.Select(e => new ItemDeMenu(e.Nome, e.Nome, () => emote = e.Nome))], true, new Rectangle(0, 0, 10, 10), () => { }, () => fechados++, () => { }), "o menu com grupos não abriu");
            await Ate(() => janela.Visible && janela.Width > 300, 10_000, "a janela não mostrou o menu com grupos");
        }
        const string Coube = "(e=>Math.ceil(e.offsetWidth)+'x'+Math.ceil(e.scrollHeight+e.offsetHeight-e.clientHeight))(document.querySelector('.emt'))";
        fechados = 0;
        await AbrirComGrupos("emotes:g1", Grupo("Boteco", 3));
        await Esperar("document.querySelectorAll('.emt-item').length===24", "os emotes do grupo não entraram");
        Check(await Js("[...document.querySelectorAll('.emt-aba')].map(a=>a.textContent).join()+'|'+document.querySelectorAll('.emt-titulo').length+'|'+document.querySelectorAll('.emt-busca').length") == "\"Mumu,Boteco|2|0\"", "abas e títulos, sem busca até 30");
        await Esperar($"{Andando}>0&&{Andando}<=21", "no máximo 21 se mexem de uma vez");
        await Task.Delay(300);
        Check(await Js(Coube) == $"\"{janela.Width}x{janela.Height}\"", $"o menu com grupo não coube na janela: {janela.Size}");
        await Js("document.querySelector('.emt').dispatchEvent(new KeyboardEvent('keydown',{key:'End',bubbles:true}))");
        Check(await Js("document.activeElement.dataset.emote") == $"\"boteco_{EmotesDaReserva.Lista[2].Nome}\"", "o End não chegou ao último do grupo");
        janela.FecharEmotes();

        await AbrirComGrupos("emotes:g2", Grupo("Boteco", 8), Grupo("Ranked", 8));
        await Esperar("!!document.querySelector('.emt-busca')", "faltou a busca com mais de 30");
        await Task.Delay(300);
        string comBusca = $"{janela.Width}x{janela.Height}";
        Check(await Js(Coube) == $"\"{comBusca}\"", $"o menu com busca não coube: {janela.Size}");
        await Js("var b=document.querySelector('.emt-busca');b.value='ranked_jam';b.dispatchEvent(new Event('input',{bubbles:true}))");
        Check(await Js("[...document.querySelectorAll('.emt-item')].filter(x=>!x.closest('[hidden]')).map(x=>x.dataset.emote).join()") == "\"ranked_jam\"", "a busca não filtrou");
        await Js("var b=document.querySelector('.emt-busca');b.value='zzz';b.dispatchEvent(new Event('input',{bubbles:true}))");
        Check(await Js("document.querySelector('.emt-nada').hidden") == "false", "faltou o aviso de busca vazia");
        await Task.Delay(300);
        Check($"{janela.Width}x{janela.Height}" == comBusca, "o menu pulou de tamanho ao filtrar");
        await Js("var b=document.querySelector('.emt-busca');b.value='';b.dispatchEvent(new Event('input',{bubbles:true}));var a=document.querySelector('.emt-aba[tabindex=\"0\"]');a.focus();a.dispatchEvent(new KeyboardEvent('keydown',{key:'r',bubbles:true}))");
        Check(await Js("document.activeElement.classList.contains('emt-busca')") == "true", "digitar numa aba não foi para a busca");
        await Js("var b=document.querySelector('.emt-busca');b.value='ranked_smug';b.dispatchEvent(new Event('input',{bubbles:true}));b.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}))");
        await Ate(() => emote == "ranked_smug" && !janela.Visible, 5_000, "o Enter na busca não escolheu o primeiro");
        servico.DefinirGrupos([]);
        janela.EmotesMudaram();
        fechados = 3;
        emote = "jam";

        var denuncia = janela.PedirDenunciaAsync("Lia", podeCapturar: true);
        await Esperar("!!document.querySelector('.denuncia')", "a caixa de denúncia não apareceu");
        await Js("var r=document.querySelectorAll('.denuncia input[type=radio]')[1];r.checked=true;r.dispatchEvent(new Event('change',{bubbles:true}));document.querySelector('.denuncia .botao.primario').click()");
        await Ate(() => denuncia.IsCompleted, 10_000, "a denúncia não devolveu o pedido");
        var pedido = await denuncia;
        Check(pedido is { Categoria: CategoriaDenuncia.Odio, Anexar: true } && !janela.Visible, $"o pedido da caixa, já com a janela escondida: {pedido}");

        var pergunta = janela.Dialogos.PerguntarAsync(new DialogoWeb("Convite", "Entrar no grupo?", [new("nao", "Agora não"), new("entrar", "Entrar", TipoDeBotao.Primario)], FocoNoSeguro: true));
        await Esperar("!!document.querySelector('.dlg')", "a pergunta não apareceu na janela");
        await Js("document.querySelector('.dlg .botao.primario').click()");
        await Ate(() => pergunta.IsCompleted, 10_000, "a resposta não voltou");
        Check(await pergunta == "entrar", "o botão escolhido");
        await Ate(() => !janela.Visible, 5_000, "a janela ficou na tela depois da resposta");

        static DialogoWeb Pergunta() => new("Convite", "Entrar no grupo?", [new("nao", "Agora não"), new("entrar", "Entrar", TipoDeBotao.Primario)], FocoNoSeguro: true);

        // denúncia pedida com a pergunta aberta: o recolher adiado da pergunta não esconde a denúncia nem a deixa pendente
        var trocada = janela.Dialogos.PerguntarAsync(Pergunta());
        await Esperar("!!document.querySelector('.dlg')", "a pergunta não apareceu");
        var porCima = janela.PedirDenunciaAsync("Lia", podeCapturar: false);
        Check(await trocada == null, "a pergunta trocada vira cancelada");
        await Esperar("!!document.querySelector('.denuncia')", "a denúncia não apareceu por cima da pergunta");
        await Task.Delay(500);
        Check(janela.Visible && !porCima.IsCompleted, "a janela sumiu com a denúncia aberta");

        // pergunta nova com a denúncia aberta: espera, e o texto escrito continua lá
        await Js("var t=document.querySelector('.denuncia textarea');t.value='escrevi isto';t.dispatchEvent(new Event('input',{bubbles:true}))");
        var esperando = janela.Dialogos.PerguntarAsync(Pergunta());
        await Task.Delay(500);
        Check(!porCima.IsCompleted && !esperando.IsCompleted && await Js("document.querySelector('.denuncia textarea').value") == "\"escrevi isto\"", "a pergunta tomou o lugar da denúncia");
        await Js("document.querySelector('.denuncia .botao:not(.primario)').click()");
        Check(await porCima == null && !janela.DenunciaSemPagina, "cancelar a denúncia");
        await Esperar("!!document.querySelector('.dlg')", "a pergunta que esperava não abriu");
        await Js("document.querySelector('.dlg .botao.primario').click()");
        Check(await esperando == "entrar", "a resposta da pergunta que esperou");
        await Ate(() => !janela.Visible, 5_000, "a janela ficou na tela");

        // o zoom da página segue a escala do app (o mesmo fator que dimensiona a janela)
        janela.Casca!.Navegador!.ZoomFactor = 2;
        janela.AtualizarEscala();
        Check(Math.Abs(janela.Casca.Navegador.ZoomFactor - Streemu.Util.UiScale.Factor(dono)) < 0.001, "o zoom não acompanhou a escala");

        // WM_DPICHANGED: o retângulo sugerido pelo Windows não passa por cima do calculado
        await Abrir("amigo:dpi");
        var antes = janela.Bounds;
        MandarDpi(janela, 144, new Rectangle(-32000, -32000, 900, 700));
        Check(janela.Bounds == antes, $"o retângulo sugerido foi aplicado: {antes} -> {janela.Bounds}");
        MandarDpi(janela, 96, antes);
        janela.Cancelar();

        // a captura que falha não some com a denúncia: vai sem imagem
        var anexar = new PedidoDeDenuncia(CategoriaDenuncia.Odio, "x", true);
        Check(Streemu.MainForm.ImagemDaDenuncia(anexar, () => throw new InvalidOperationException("sem player")) == null, "a captura que lança");
        Check(Streemu.MainForm.ImagemDaDenuncia(anexar, () => [1])!.Length == 1, "a captura que funciona");
    }

    /// <summary>A página para de dizer o tamanho (como um PC travado): a primeira falta recria o navegador e a pergunta vai para o Windows; só a terceira seguida desiste e solta tudo.</summary>
    static async Task ConferirSemMedida(Form dono)
    {
        var nativos = new List<string>();
        using var janela = new JanelaDePagina(dono, () => 1.0, d => { nativos.Add(d.Titulo); return new("sim", null); }, _ => { }) { ForaDaTelaParaTeste = true };
        Check(await janela.PrepararAsync(), "a página não ficou pronta (sem medida)");
        janela.IgnorarMedidasParaTeste = true;
        for (int volta = 1; volta <= 3; volta++)
        {
            Check(await janela.PrepararAsync(), $"a janela não voltou depois da falta {volta - 1}");
            var pergunta = janela.Dialogos.PerguntarAsync(new DialogoWeb("Sair", "Sair do grupo?", [new("nao", "Não"), new("sim", "Sair", TipoDeBotao.Perigo)]));
            await Ate(() => pergunta.IsCompleted, 15_000, "a pergunta ficou presa sem medida");
            Check(await pergunta == "sim" && nativos.Count == volta, "a pergunta sem página vai para o diálogo do Windows, não vira cancelada");
            Check(janela.Desistiu == (volta == 3), $"desistiu cedo ou tarde demais (falta {volta})");
        }
        Check(janela.Casca == null && !await janela.PrepararAsync(), "ao desistir, o navegador é solto");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr janela, int mensagem, IntPtr w, ref Retangulo l);
    struct Retangulo { public int Esquerda, Topo, Direita, Baixo; }

    static void MandarDpi(Form janela, int dpi, Rectangle sugerido)
    {
        var r = new Retangulo { Esquerda = sugerido.Left, Topo = sugerido.Top, Direita = sugerido.Right, Baixo = sugerido.Bottom };
        SendMessage(janela.Handle, 0x02E0, (dpi << 16) | dpi, ref r);
    }

    static async Task Ate(Func<bool> condicao, int ms, string motivo)
    {
        var fim = Environment.TickCount64 + ms;
        while (!condicao()) { Check(Environment.TickCount64 < fim, motivo); await Task.Delay(20); }
    }

    static async Task Ate(Func<Task<bool>> condicao, int ms, string motivo)
    {
        var fim = Environment.TickCount64 + ms;
        while (!await condicao()) { Check(Environment.TickCount64 < fim, motivo); await Task.Delay(50); }
    }

    static void Check(bool ok, string motivo) { if (!ok) throw new InvalidOperationException(motivo); }
}

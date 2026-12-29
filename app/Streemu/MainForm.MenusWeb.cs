using Streemu.Net;
using Streemu.Ui;
using Streemu.Ui.Web;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// Os menus e as perguntas que precisam aparecer por cima de tudo, com a interface nova (spec 048): a <see cref="JanelaDePagina"/>. Os itens são os mesmos <see cref="ItemDeMenu"/> que viram
/// <see cref="ContextMenuStrip"/> na interface de sempre; aqui só se escolhe onde desenhar. Chave desligada, sem o pacote web ou com a janela falhando, tudo é o de antes.
/// </summary>
public sealed partial class MainForm
{
    JanelaDePagina? _janelaDePagina;

    /// <summary>A interface nova pode desenhar menus e perguntas neste PC agora?</summary>
    bool MenuNaPagina => ChaveInterfaceWeb.Ligada && PacoteWebEmbutido && !_vitrineInsignias && BarraWebPermitidaNoTeste && !CascaWeb.Sessao.Pegajoso && _janelaDePagina is not { Desistiu: true } && IsHandleCreated && !IsDisposed;

    /// <summary>A regra única (<see cref="RegraDaInterface"/>): verdadeiro = nenhuma ação abre tela, menu ou caixa do WinForms, mesmo com a casca fora de vista.</summary>
    bool InterfaceSoWeb => MenuNaPagina && RegraDaInterface.SoWeb(ChaveInterfaceWeb.Ligada, AmbienteWeb.Disponivel(), PacoteWebEmbutido, CascaWeb.Sessao.PodeAbrir, _janelaDePagina is { Desistiu: true });

    /// <summary>A pergunta de <see cref="Dialogos"/> quando a casca não está à vista (<see cref="DialogosDaCasca.Fora"/>). Nulo = segue o diálogo do Windows.</summary>
    Task<RespostaDoDialogo?>? ForaDaCasca(DialogoWeb dialogo, Func<bool> aindaVale) => InterfaceSoWeb ? NaJanelaDePaginaAsync(dialogo, aindaVale) : null;

    async Task<RespostaDoDialogo?> NaJanelaDePaginaAsync(DialogoWeb dialogo, Func<bool> aindaVale)
    {
        var janela = Janela();
        bool pronta = await janela.PrepararAsync();
        if (IsDisposed || !aindaVale()) return null;
        return pronta ? await janela.Dialogos.RespostaAsync(dialogo) : PerguntarNativo(dialogo); // a janela de página falhou: a última reserva
    }

    JanelaDePagina Janela()
    {
        if (_janelaDePagina is { IsDisposed: false } pronta) return pronta;
        var janela = _janelaDePagina = new JanelaDePagina(this, () => PxDaPagina, PerguntarNativo, Notify);
        Disposed += (_, _) => janela.Dispose();
        return janela;
    }

    /// <summary>Sobe o navegador da janela antes do primeiro clique (abrir o menu custa só mostrar). Chamado quando a barra web aparece.</summary>
    void PrepararJanelaDePagina()
    {
        if (MenuNaPagina) BeginInvoke(() => { if (MenuNaPagina) _ = Janela().PrepararAsync(); });
    }

    /// <summary>
    /// Um menu do app ao lado de <paramref name="ancora"/> (na tela). <paramref name="montar"/> devolve os itens pelo estado de agora (é chamado de novo na escolha).
    /// <paramref name="chave"/> identifica o menu: clicar no botão que o abriu o fecha em vez de reabrir.
    /// </summary>
    /// <returns>O menu de sempre, quando foi ele que abriu (nulo = abriu o da página).</returns>
    ContextMenuStrip? AbrirMenuDoApp(string chave, string? titulo, Func<IReadOnlyList<ItemDeMenu>> montar, Rectangle ancora, LadoDoMenu lado)
    {
        if (!MenuNaPagina) return MostrarMenuNativo(titulo, montar(), ancora, lado);
        _ = AbrirMenuNaPaginaAsync(chave, titulo, montar, ancora, lado);
        return null;
    }

    async Task AbrirMenuNaPaginaAsync(string chave, string? titulo, Func<IReadOnlyList<ItemDeMenu>> montar, Rectangle ancora, LadoDoMenu lado)
    {
        try
        {
            var janela = Janela();
            if (!await janela.PrepararAsync()) { if (!IsDisposed) MostrarMenuNativo(titulo, montar(), ancora, lado); return; }
            if (IsDisposed || janela.Ocupada) { janela.TrazerParaFrente(); return; }
            if (!janela.MostrarMenu(chave, titulo, montar, ancora, lado, LiberarBarraFlutuante, () => { if (!IsDisposed) MostrarMenuNativo(titulo, montar(), ancora, lado); })) return;
            // como o menu de sempre: a barra aberta por cima fecha e não volta a abrir enquanto o menu está na tela (MainForm.Janela.cs).
            // Depois do MostrarMenu: ele pode ter fechado o menu anterior, que solta a barra
            _menuDaBarraAberto = true;
            HideFlyoutNow();
        }
        catch (Exception e) { Log.Info($"Interface web: o menu não abriu ({e.GetType().Name})."); LiberarBarraFlutuante(); }
    }

    /// <summary>Depois disto o menu de emotes esquecido aberto fecha sozinho. Menor que o prazo da ação <c>palco.emotes</c>.</summary>
    static readonly TimeSpan EsperaDoEmote = TimeSpan.FromMinutes(4);

    /// <summary>O menu de emotes acima de <paramref name="ancora"/> (na tela). O emote escolhido, ou nulo (fechou, não abriu ou a live acabou).</summary>
    /// <param name="aindaVale">Conferido depois do preparo, que pode levar segundos: a live pode ter acabado nesse meio.</param>
    async Task<string?> EscolherEmoteAsync(string live, Rectangle ancora, Action devolverFoco, Func<bool> aindaVale, ConjuntoDeEmotes? daLive)
    {
        var escolha = new TaskCompletionSource<string?>();
        bool noDoWindows = false;
        // o menu fecha antes de executar a escolha: o "não escolheu" espera a vez dela. Se a página caiu e o menu do Windows assumiu, quem responde é ele
        void Terminar() { if (IsHandleCreated && !IsDisposed) BeginInvoke(() => escolha.TrySetResult(null)); else escolha.TrySetResult(null); }
        void Fechou() { LiberarBarraFlutuante(); if (IsHandleCreated && !IsDisposed) BeginInvoke(() => { if (!noDoWindows) Terminar(); }); else Terminar(); }
        // o catálogo de agora (MainForm.Emotes.cs); o que ainda não tem imagem passa na frente da fila
        var grupos = daLive?.Grupos.Select(g => g.Id).ToList(); // numa live, só os grupos em comum (MainForm.EmotesDoGrupo.cs)
        ConjuntoDeEmotes DaVez() => grupos == null ? Emotes.Conjunto : RegrasDoGrupoDeEmotes.DaLive(Emotes.Conjunto, grupos);
        IReadOnlyList<ItemDeMenu> Itens() => [.. DaVez().Menu.Select(e => new ItemDeMenu(e.Nome, $":{e.Nome}:", () => escolha.TrySetResult(e.Nome)))];
        Emotes.QuererDoMenu(DaVez()); // só o que o menu mostra
        void Nativo()
        {
            noDoWindows = true;
            if (IsDisposed || !aindaVale()) { escolha.TrySetResult(null); return; }
            var menu = _emotesDoWindows = MostrarMenuNativo(DaVez().MenuDosGrupos.Count == 0 ? "Emotes da Mumu" : "Emotes", Itens(), ancora, LadoDoMenu.Acima);
            menu.Closed += (_, _) => { if (_emotesDoWindows == menu) _emotesDoWindows = null; Terminar(); }; // o clique no item só roda depois deste aviso
        }

        if (!MenuNaPagina || !await Janela().PrepararAsync()) Nativo();
        else
        {
            if (IsDisposed || !aindaVale() || !Janela().MostrarEmotes("emotes:" + live, Itens, AnimarEmotes, ancora, devolverFoco, Fechou, Nativo, grupos)) return null;
            _menuDaBarraAberto = true;
            HideFlyoutNow();
        }
        if (await Task.WhenAny(escolha.Task, Task.Delay(EsperaDoEmote)) == escolha.Task) return await escolha.Task;
        FecharEmotes();
        return null;
    }

    ContextMenuStrip? _emotesDoWindows;

    void FecharEmotes()
    {
        _janelaDePagina?.FecharEmotes();
        _emotesDoWindows?.Close();
    }

    ContextMenuStrip MostrarMenuNativo(string? titulo, IReadOnlyList<ItemDeMenu> itens, Rectangle ancora, LadoDoMenu lado)
    {
        var menu = new ContextMenuStrip();
        TrayVisuals.Style(menu);
        if (titulo != null) menu.Items.Add(new ToolStripLabel(titulo) { ForeColor = Theme.TextMuted });
        foreach (var item in ItensNativos(itens)) menu.Items.Add(item);
        menu.Closed += (_, _) => menu.BeginInvoke(menu.Dispose);
        SegurarBarraFlutuante(menu); // MainForm.Janela.cs: a barra flutuante não abre por cima do menu
        if (lado == LadoDoMenu.Acima) menu.Show(ancora.Location, ToolStripDropDownDirection.AboveRight);
        else menu.Show(lado == LadoDoMenu.Direita ? new Point(ancora.Right + 4, ancora.Top) : new Point(ancora.Left, ancora.Bottom));
        return menu;
    }

    static IEnumerable<ToolStripItem> ItensNativos(IReadOnlyList<ItemDeMenu> itens)
    {
        foreach (var i in itens)
        {
            if (i.Separador) { yield return new ToolStripSeparator(); continue; }
            var item = new ToolStripMenuItem(i.Rotulo) { Checked = i.Marcado, Enabled = !i.Desligado };
            if (i.Fazer is { } fazer) item.Click += (_, _) => fazer();
            if (i.Filhos is { Count: > 0 } filhos) item.DropDownItems.AddRange(ItensNativos(filhos).ToArray());
            yield return item;
        }
    }

    // ------------------------------------------------------------------ perguntas que valem com qualquer tela à vista

    /// <summary>A casca está à vista (a pergunta cabe nela)?</summary>
    bool CascaAVista => _cascaPaginaPronta && _cascaWeb is { EmPe: true } && _cascaHost.Visible && JanelaAVista && !PalcoSobreAPagina;

    /// <summary>A fila de diálogos para uma pergunta que pode chegar com qualquer tela: a da casca se ela está à vista, senão a da janela de página; sem as duas, a da casca cai no diálogo do Windows.</summary>
    async Task<DialogosDaCasca> DialogosDoAppAsync() =>
        !CascaAVista && MenuNaPagina && await Janela().PrepararAsync() && !IsDisposed ? Janela().Dialogos : Dialogos;

    /// <summary>O id do botão escolhido, ou nulo (cancelou).</summary>
    async Task<string?> PerguntarNoAppAsync(DialogoWeb dialogo) => await (await DialogosDoAppAsync()).PerguntarAsync(dialogo);

    /// <summary>O texto confirmado (pode vir vazio), ou nulo se cancelou.</summary>
    async Task<string?> PedirTextoNoAppAsync(DialogoWeb dialogo) => await (await DialogosDoAppAsync()).PedirTextoAsync(dialogo, aceitaVazio: true);

    /// <summary>Um aviso curto onde a pessoa está olhando: na casca, se à vista; senão o de sempre.</summary>
    void AvisarNoApp(string texto, TipoDeAviso tipo)
    {
        if (CascaAVista) Dialogos.Avisar(texto, tipo); else Notify(texto);
    }
}

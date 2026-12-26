using Streemu.Net;
using Streemu.Ui;
using Streemu.Ui.Insignias;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// O fichário de insígnias (spec 042, seção 15.3): o item "Insígnias" da barra lateral (logo abaixo de "Mumu") e o clique no avatar do rodapé abrem uma página com 3 x 3 bolsos,
/// uma WebView2 só, criada ao abrir e descartada ao sair. O app decide o estado de cada bolso (<see cref="FicharioDeInsignias.Bolsos"/>, com o filtro único do spoiler) e a página só desenha:
/// a insígnia nova chega sem id, nome nem arte. Fica desligado para quem usa: só liga com a chave por conta da 0.7.0 (<see cref="Insignias07"/>) ou, em Debug ou teste, com <c>STREEMU_TEST_FICHARIO=1</c>.
/// </summary>
public sealed partial class MainForm
{
    readonly BufferedPanel _ficharioHost = new() { Dock = DockStyle.Fill, Visible = false };
    InsigniaInterativa? _ficharioWeb;
    /// <summary>A página do fichário está à vista (vista da janela, como _mumuView).</summary>
    bool _ficharioView;
    /// <summary>A página já pediu os dados (o <c>iniciada</c> chegou): daí em diante o app manda o estado a cada mudança.</summary>
    bool _ficharioPronto;
    Label? _ficharioAviso;
    /// <summary>Os ids que o app entregou à página do fichário para virar (a revelação dentro dela, spec 043 passo 4). Só o que está aqui pode ser marcado como visto ou usado pela página; esvazia ao descartá-la.</summary>
    readonly HashSet<string> _ficharioEntregues = [];

    /// <summary>O fichário vale para esta conta: a chave por conta da 0.7.0 liberou, ou a variável de teste (Debug ou teste) forçou.</summary>
    static bool FicharioAtivo => Insignias07.Ligado || FicharioDeInsignias.Ligado;

    bool _ficharioNoLugar;

    /// <summary>
    /// Chamado no BuildShell e a cada mudança da chave por conta (<see cref="AoMudarInsignias07"/>): sem a chave, nada nasce (o host nem entra na janela) e a barra fica como sempre foi.
    /// A chave só chega depois do login, então o item entra e sai da barra aqui; se ela cai com o fichário aberto, a janela volta ao Início.
    /// </summary>
    void AdicionarFichario()
    {
        bool ativo = FicharioAtivo;
        if (ativo == _side.InsigniasVisivel) return;
        if (ativo)
        {
            if (!_ficharioNoLugar)
            {
                _ficharioNoLugar = true;
                _ficharioHost.BackColor = Theme.Surface;
                Controls.Add(_ficharioHost);
                CorrigirOrdemDoEncaixe(); // o host nasce escondido e isto não faz nada: a ordem só é arrumada no ApplyView, quando ele aparece (MainForm.Janela.cs)
                _side.InsigniasClicked += MostrarFichario;
            }
            _side.InsigniasVisivel = true;
            if (_flyout != null) _flyout.Panel.InsigniasVisivel = true;
            AtualizarFichario(); // o selo "Insígnias · N novas" de agora
        }
        else
        {
            if (_ficharioView) { _ficharioView = false; ApplyView(); } // antes de esconder o item: o ApplyView é quem descarta a página
            _side.InsigniasVisivel = false;
            _side.InsigniasNovas = 0;
            if (_flyout != null) { _flyout.Panel.InsigniasVisivel = false; _flyout.Panel.InsigniasNovas = 0; }
        }
        AjustarAlturaMinima(); // um item a mais (ou a menos) na navegação: a janela não pode ficar mais baixa que a barra
    }

    /// <summary>O item "Insígnias" da barra e o avatar do rodapé: abre a página no lugar do Início (mesmo jeito da Mumu e das Novidades).</summary>
    void MostrarFichario()
    {
        if (!_side.InsigniasVisivel) return;
        HideFlyout();
        if (_preparationBusy) return;
        if (!_vitrineInsignias && ContaBloqueia()) return;
        if (CascaPodeAbrirFichario) { AbrirFicharioNaCasca(null); return; } // interface nova: os bolsos viram o fichário da casca
        _preparationView = _stageView = _settingsView = _filmeView = _arquivosView = _gruposView = _novidadesView = _mumuView = _apoiarView = false;
        _ficharioView = true;
        ApplyView();
    }

    /// <summary>
    /// Chamado a cada <see cref="ApplyView"/>: a página só existe com o fichário à vista (cria ao abrir, descarta ao sair, sem WebView2 parada em segundo plano).
    /// </summary>
    void SincronizarFichario()
    {
        if (!_side.InsigniasVisivel) return;
        if (_ficharioHost.Visible && _ficharioWeb == null && _ficharioAviso == null) IniciarPaginaDoFichario();
        else if (!_ficharioHost.Visible && (_ficharioWeb != null || _ficharioAviso != null)) DescartarPaginaDoFichario();
    }

    void IniciarPaginaDoFichario()
    {
        if (!InsigniaInterativa.Disponivel())
        {
            DizerNoFichario("O fichário precisa do Microsoft Edge WebView2, que não está neste PC. Instale o WebView2 e abra o Streemu de novo.");
            return;
        }
        var web = _ficharioWeb = new InsigniaInterativa(_ficharioHost);
        _ficharioPronto = false;
        web.PaginaPronta += () => { if (_ficharioWeb == web) { _ficharioPronto = true; EnviarEstadoDoFichario(); _ = TesteDoFicharioAsync(web); } };
        web.PedeAbrir += id => { if (_ficharioWeb == web) _ = AbrirInsigniaDoFicharioAsync(web, id); };
        web.PedeUsar += id => { if (_ficharioWeb == web) UsarInsigniaDoFichario(id); };
        web.PedeVirar += posicao => { if (_ficharioWeb == web) _ = VirarNoFicharioAsync(web, posicao); };
        web.Vista += ids => { if (_ficharioWeb == web) AoVirarNoFichario(ids); };
        web.Falhou += motivo =>
        {
            Log.Info($"Fichário: a página não abriu ({motivo}).");
            if (_ficharioWeb != web) return;
            DescartarPaginaDoFichario();
            DizerNoFichario("Não deu para abrir o fichário agora. Volte para outra tela e abra de novo; se repetir, feche e abra o Streemu.");
        };
        Theme.Changed += AoMudarOTemaDoFichario;
        _ = web.IniciarFicharioAsync(Theme.Surface, ((IModoLeveDaInsignia)this).ModoLeveDaInsignia);
    }

    void DescartarPaginaDoFichario()
    {
        Theme.Changed -= AoMudarOTemaDoFichario;
        _ficharioPronto = false;
        _ficharioEntregues.Clear();
        var web = _ficharioWeb;
        _ficharioWeb = null;
        web?.Dispose();
        if (_ficharioAviso is { } aviso) { _ficharioAviso = null; _ficharioHost.Controls.Remove(aviso); aviso.Dispose(); }
    }

    /// <summary>O fichário não abre (sem WebView2 ou a página caiu): um texto que diz o motivo e o que fazer, no lugar da página.</summary>
    void DizerNoFichario(string texto)
    {
        if (_ficharioAviso != null) return;
        var aviso = _ficharioAviso = new Label
        {
            Dock = DockStyle.Fill, Text = texto, TextAlign = ContentAlignment.MiddleCenter, Padding = new Padding(Dp(40)),
            ForeColor = Theme.TextMuted, BackColor = Theme.Surface,
        };
        _ficharioHost.Controls.Add(aviso);
    }

    void AoMudarOTemaDoFichario()
    {
        _ficharioHost.BackColor = Theme.Surface;
        if (_ficharioAviso is { } aviso) { aviso.BackColor = Theme.Surface; aviso.ForeColor = Theme.TextMuted; }
        _ficharioWeb?.DefinirFundo(Theme.Surface);
        EnviarEstadoDoFichario();
    }

    /// <summary>
    /// O que muda o fichário: virar uma insígnia nova (<see cref="AplicarNovas"/>), escolher a do nome e o servidor responder (o <c>AplicarVisualNaTela</c> do <see cref="VisualDoPerfil"/>). Atualiza o contador da barra
    /// (o selo "Insígnias · N novas") e, com a página aberta, manda o estado de novo. Barato: sem página aberta, só o número.
    /// </summary>
    void AtualizarFichario()
    {
        if (!_side.InsigniasVisivel) return;
        _side.InsigniasNovas = _insigniasNovas.Count;
        if (_flyout != null) _flyout.Panel.InsigniasNovas = _insigniasNovas.Count;
        EnviarEstadoDoFichario();
    }

    /// <summary>Os bolsos de agora: o que a conta tem (o que o Perfil leu), o que ainda é novo e a insígnia que está no nome.</summary>
    IReadOnlyList<BolsoDoFichario> BolsosDoFichario() =>
        FicharioDeInsignias.Bolsos(Visual.Mostrado?.Itens.Where(CatalogoDeInsignias.Conhece) ?? [], _insigniasNovas, Visual.Mostrado is { } v ? EscolhaDeVisual.InsigniaMarcada(v) : null);

    void EnviarEstadoDoFichario()
    {
        if (_ficharioWeb is not { } web || !_ficharioPronto) return;
        var tema = FicharioDeInsignias.Tema(Theme.Surface, Theme.SurfaceRaised, Theme.Border, Theme.Text, Theme.TextMuted, Theme.Accent, Theme.AccentText);
        web.Enviar(FicharioDeInsignias.Mensagem(BolsosDoFichario(), ((IModoLeveDaInsignia)this).ModoLeveDaInsignia, tema, RevelacaoDeInsignias.LeveNaRevelacao(_state.AnimacoesLeves)));
    }

    /// <summary>
    /// A pessoa clicou numa insígnia guardada: monta a insígnia (manifesto da fonte de insígnias) e manda para a página abrir a insígnia grande. O id vem da página, então o app confere de novo
    /// que ele é uma coletada: uma nova, ainda não virada, nunca sai daqui (sem spoiler).
    /// </summary>
    async Task AbrirInsigniaDoFicharioAsync(InsigniaInterativa web, string id)
    {
        if (!BolsosDoFichario().Any(b => b.Estado == EstadoDoBolso.Coletada && b.Id == id)) return;
        var itens = await RevelacaoDeInsignias.MontarAsync([id]);
        if (IsDisposed || _ficharioWeb != web || itens.Count == 0) return;
        web.Enviar(new System.Text.Json.Nodes.JsonObject
        {
            ["tipo"] = "insignia", ["item"] = itens[0].ToJson(), ["leve"] = ((IModoLeveDaInsignia)this).ModoLeveDaInsignia, ["som"] = !Automated && !ModoSilencio.Ativo, // o ambiente da única segue os sons de aviso (spec 042, 14.4)
        }.ToJsonString());
    }

    /// <summary>"Usar no meu nome": a mesma escolha de insígnia do Perfil (vai para o servidor pela fila de envio de lá). Só vale uma coletada.</summary>
    void UsarInsigniaDoFichario(string id)
    {
        if (!FicharioDeInsignias.PodeUsar(id, BolsosDoFichario(), _ficharioEntregues)) return; // guardada, ou virada agora há pouco (o servidor ainda pode chamá-la de nova)
        EscolherNoMenu(e => EscolhaDeVisual.ComInsignia(e, id)); // o AplicarVisualNaTela do VisualDoPerfil já manda o estado novo à página
    }

    // ------------------------------------------------------------------ revelar uma insígnia nova dentro do fichário (spec 042, 15.4; spec 043, passo 4)

    /// <summary>Quais novas o clique pede (o bolso de <paramref name="posicao"/>, ou todas com <c>-1</c>), a partir do que a conta tem agora.</summary>
    IReadOnlyList<(int Posicao, string Id)> AlvosDaRevelacaoNoFichario(int posicao) =>
        FicharioDeInsignias.NovasParaVirar(Visual.Mostrado?.Itens.Where(CatalogoDeInsignias.Conhece) ?? [], _insigniasNovas, Visual.Mostrado is { } v ? EscolhaDeVisual.InsigniaMarcada(v) : null, posicao);

    /// <summary>
    /// A pessoa clicou numa insígnia nova (ou em "Virar todas"): o app confere que o bolso é de uma nova da conta, monta a insígnia e manda para a página revelar ali mesmo, por cima dos bolsos,
    /// sem janela. É a primeira vez que a página conhece a insígnia (sem spoiler). Pedido que não bate com uma nova da conta (bolso errado, já virada, mensagem forjada) só destrava o clique.
    /// </summary>
    async Task VirarNoFicharioAsync(InsigniaInterativa web, int posicao)
    {
        var leve = RevelacaoDeInsignias.LeveNaRevelacao(_state.AnimacoesLeves);
        var alvos = AlvosDaRevelacaoNoFichario(posicao);
        IReadOnlyList<ItemDaRevelacao> itens = alvos.Count == 0 ? [] : await RevelacaoDeInsignias.MontarAsync(alvos.Select(a => a.Id));
        if (IsDisposed || _ficharioWeb != web) return;
        // de novo depois da espera: o servidor pode ter respondido (a insígnia deixou de ser nova) enquanto a arte vinha
        var vivos = AlvosDaRevelacaoNoFichario(posicao).Select(a => (a.Posicao, Item: itens.FirstOrDefault(i => i.Id == a.Id))).Where(x => x.Item != null).Select(x => (x.Posicao, x.Item!)).ToList();
        foreach (var (_, item) in vivos) _ficharioEntregues.Add(item.Id);
        web.Enviar(FicharioDeInsignias.MensagemDaRevelacao(vivos, leve));
    }

    /// <summary>
    /// A página virou a insígnia (a frente apareceu): marca como vista pelo mesmo caminho da janela antiga (<see cref="MarcarVistasAsync"/>). Só vale o que o app entregou a ela e que ainda é novo.
    /// </summary>
    void AoVirarNoFichario(IReadOnlyList<string> ids)
    {
        var validas = FicharioDeInsignias.VistasConfirmadas(ids, _ficharioEntregues, _insigniasNovas);
        if (validas.Count == 0) return;
        _revelacaoDemo = _vitrineInsignias;
        _ = MarcarVistasAsync(validas);
    }

    // ------------------------------------------------------------------ vitrine e foto (só Debug ou teste)

    /// <summary>
    /// STREEMU_TEST_INSIGNIAS_TELA=fichario|fichario-novas|fichario-revelar (scripts/vitrine-insignias.ps1 -Tela fichario): abre o fichário com dados de mentira, sem servidor. "fichario-novas" deixa a
    /// insígnia de STREEMU_TEST_INSIGNIA (sem carta nela, a Mumu brilhante) como nova (de costas); "fichario-revelar" faz o mesmo e já clica nela (STREEMU_TEST_FICHARIO_VIRAR=1). Ligue com STREEMU_TEST_FICHARIO=1.
    /// </summary>
    async Task VitrineDoFicharioAsync(bool comNovas)
    {
        await EsperarPacoteDaVitrineAsync();
        if (IsDisposed) return;
        _nick.Text = "Seu apelido de teste";
        PrepararVitrineDoMenuDeVisual(semInsigniaEmUso: comNovas); // MainForm.Visual.cs: a conta de mentira com as duas insígnias
        if (comNovas) AplicarNovas([InsigniaPedidaNaVitrine()]);
        MostrarFichario();
    }

    /// <summary>
    /// Teste: STREEMU_TEST_FICHARIO_PAGINA=&lt;n&gt; vai à página n (0 é a primeira); STREEMU_TEST_FICHARIO_INSIGNIA=&lt;id&gt; abre a insígnia grande dessa insígnia;
    /// STREEMU_TEST_FICHARIO_FOTO=&lt;a.png&gt; fotografa a página (a foto da janela do WinForms não pega o navegador) e, com a insígnia aberta, de novo em &lt;a&gt;-insignia.png;
    /// STREEMU_TEST_FICHARIO_FECHAR=1 fecha o app no fim. STREEMU_TEST_FICHARIO_VIRAR=1 clica na primeira insígnia nova (a revelação dentro da página) e, com a foto, fotografa a antecipação
    /// (&lt;a&gt;-antecipa.png) e a insígnia já virada (&lt;a&gt;-virada.png); STREEMU_TEST_FICHARIO_REVER=1 abre a insígnia grande de STREEMU_TEST_FICHARIO_INSIGNIA e clica em "Rever a abertura"
    /// (fotos &lt;a&gt;-rever.png, de costas no começo, e &lt;a&gt;-rever-virada.png).
    /// </summary>
    async Task TesteDoFicharioAsync(InsigniaInterativa web)
    {
        if (!Binarios.SubstituicaoLiberada) return;
        string? Var(string nome) => Environment.GetEnvironmentVariable(nome) is { Length: > 0 } v ? v : null;
        var pagina = Var("STREEMU_TEST_FICHARIO_PAGINA"); var insignia = Var("STREEMU_TEST_FICHARIO_INSIGNIA"); var foto = Var("STREEMU_TEST_FICHARIO_FOTO");
        bool virar = Var("STREEMU_TEST_FICHARIO_VIRAR") == "1", rever = Var("STREEMU_TEST_FICHARIO_REVER") == "1";
        if (pagina == null && insignia == null && foto == null && !virar) return;
        string Irmao(string sufixo) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(foto!))!, Path.GetFileNameWithoutExtension(foto!) + sufixo + ".png");
        await Task.Delay(1200); // as imagens das miniaturas e a primeira desenhada
        if (IsDisposed || _ficharioWeb != web) return;
        // medição (Debug): tarefas longas da página (>50 ms, [início, duração] desde aqui) e os instantes dos cliques, para o log final
        await web.ExecutarAsync("window.__lt=[];window.__mk=[];window.__t0=performance.now();try{new PerformanceObserver(l=>l.getEntries().forEach(e=>__lt.push([Math.round(e.startTime-__t0),Math.round(e.duration)]))).observe({type:'longtask'})}catch(_){}0");
        if (int.TryParse(pagina, out var n) && n >= 0) { await web.ExecutarAsync($"window.Fichario && window.Fichario.ir({n})"); await Task.Delay(700); }
        if (foto != null) await web.FotografarAsync(foto);
        if (virar)
        {
            await web.ExecutarAsync("window.Fichario && window.Fichario.virarPrimeira()");
            await Task.Delay(1500); // sobe do bolso e começa a antecipação
            if (foto != null && !IsDisposed && _ficharioWeb == web) await web.FotografarAsync(Irmao("-antecipa"));
            await Task.Delay(4500); // vira, a abertura toca e o nome aparece
            if (foto != null && !IsDisposed && _ficharioWeb == web) await web.FotografarAsync(Irmao("-virada"));
        }
        if (int.TryParse(Var("STREEMU_TEST_FICHARIO_ESPERA"), out var espera) && espera > 0) await Task.Delay(Math.Min(espera, 20000)); // medição: dá tempo ao aquecimento em hora ociosa antes de abrir a insígnia grande
        if (insignia != null)
        {
            await web.ExecutarAsync("window.__mk.push(['abrirGrande',Math.round(performance.now()-__t0)])");
            await AbrirInsigniaDoFicharioAsync(web, insignia);
            await Task.Delay(2200);
            if (foto != null && !IsDisposed && _ficharioWeb == web) await web.FotografarAsync(Irmao("-insignia"));
            if (rever)
            {
                await web.ExecutarAsync("window.__mk.push(['rever',Math.round(performance.now()-__t0)])");
                await web.ExecutarAsync("window.Fichario && window.Fichario.rever()");
                await Task.Delay(600);
                if (foto != null && !IsDisposed && _ficharioWeb == web) await web.FotografarAsync(Irmao("-rever"));
                await Task.Delay(5500);
                if (foto != null && !IsDisposed && _ficharioWeb == web) await web.FotografarAsync(Irmao("-rever-virada"));
                Log.Info("Fichário: medida do Rever " + await web.ExecutarAsync("JSON.stringify({cliques:window.__mk,longas:window.__lt,lente:(window.MotorCostura?MotorCostura.marcas.filter(m=>/^lente/.test(m.n)||/^abertura/.test(m.n)):[])})"));
            }
        }
        if (Var("STREEMU_TEST_FICHARIO_FECHAR") == "1" && !IsDisposed) ExitApp();
    }
}

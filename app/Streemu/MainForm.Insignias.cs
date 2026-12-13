using Streemu.Net;
using Streemu.Ui;
using Streemu.Ui.Insignias;
using Streemu.Ui.Multistream;
using Streemu.Util;

namespace Streemu;

/// <summary>
/// Insígnia no fim da linha da pessoa (spec 042): o visual da própria pessoa para o cabeçalho da barra e a vitrine de teste
/// (<c>STREEMU_TEST_VIEW=insignias</c>, ver <c>scripts/vitrine-insignias.ps1</c>), que preenche a barra à mão com amigos de mentira para ver cada moldura e o corte do nome.
/// </summary>
public sealed partial class MainForm : IModoLeveDaInsignia
{
    /// <summary>
    /// A insígnia interativa fica em modo leve (sem foil, efeitos animados nem partículas; spec 042, seção Insígnias) enquanto o app tem algo mais importante a fazer:
    /// minha live no ar, assistindo a live de um amigo (ou ao Cinema) ou um jogo em tela cheia exclusiva (<c>QUNS_RUNNING_D3D_FULL_SCREEN</c>). O <c>QUNS_BUSY</c> (2) fica de fora de propósito:
    /// ele também pega vídeo em tela cheia e apresentação, que não são jogo.
    /// </summary>
    bool IModoLeveDaInsignia.ModoLeveDaInsignia =>
        RevelacaoDeInsignias.Leve(MinhaLiveNoAr || AssistindoLiveDeAmigo || NoCinema || JogoEmTelaCheiaExclusiva(), Insignias07.Ligado && _state.AnimacoesLeves); // a opção "Animações leves" (Ajustes > Aparência) só vale para quem a chave por conta liberou

    /// <summary>O ambiente da carta única segue os sons de aviso (<see cref="TocarSom"/>): calado no teste automático e com as notificações silenciadas.</summary>
    bool IModoLeveDaInsignia.SomDaInsignia => Insignias07.Ligado && !Automated && !ModoSilencio.Ativo; // o ambiente da carta única é da 0.7.0: só com a chave por conta

    /// <summary>A vitrine está ativa: o refresco normal da sala (<see cref="RefreshSide"/>) não pode sobrescrever os dados de mentira.</summary>
    bool _vitrineInsignias;
    VisualPublico? _visualDaVitrine;
    /// <summary>STREEMU_TEST_INSIGNIA lida uma vez (o refresco da barra roda a cada poucos segundos).</summary>
    static readonly Lazy<VisualPublico?> VisualDeTeste = new(VisualPublico.DoTeste);

    /// <summary>
    /// O <c>vis</c> da própria pessoa para o cabeçalho da barra: o de teste (STREEMU_TEST_INSIGNIA, só em Debug ou teste, só na tela local) ou o que a sala diz
    /// dela mesma, pelo id da conta. Sem nenhum dos dois, nulo e o cabeçalho fica como sempre foi.
    /// Enquanto a escolha feita no Perfil ainda não voltou pela sala, vale ela (MainForm.Visual.cs): a barra e a prévia mudam no clique.
    /// </summary>
    VisualPublico? VisualProprio() => VisualEscolhidoNoPerfil(out var escolhido) ? escolhido : VisualDaSalaOuDeTeste();

    VisualPublico? VisualDaSalaOuDeTeste() => _visualDaVitrine ?? VisualDeTeste.Value ?? (_room is { } sala ? sala.Find(sala.MyId)?.Visual : null);

    /// <summary>
    /// Vitrine: abre na Início com a barra lateral preenchida à mão (nomes de mentira, nenhum dado real) mostrando sem insígnia, sem moldura, cobre, prata, ouro, ametista,
    /// lendário, um nome longo e um offline, mais o cabeçalho próprio com a insígnia. STREEMU_TEST_TEMA=claro|escuro força o tema. Nada vai ao servidor.
    /// STREEMU_TEST_INSIGNIAS_TELA=inicio|grupos|popup|faixa|perfil acrescenta (além da barra) a tela dessas outras peças, também com dados de mentira.
    /// </summary>
    async Task VitrineDeInsigniasAsync()
    {
        if (!Binarios.SubstituicaoLiberada) return; // só Debug ou teste, como as outras variáveis STREEMU_TEST_*
        _vitrineInsignias = true;
        _visualDaVitrine = VisualDeTeste.Value ?? VisualPublico.DoTeste($"{CatalogoDeInsignias.MumuConvencida},lilas,7");
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_SIZE") == null) Size = new Size(1100, 900);
        // para a foto a janela fica fora da tela: o teste não atrapalha quem está usando o PC
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_FOTO") is { Length: > 0 }) { StartPosition = FormStartPosition.Manual; Location = new Point(-5000, 20); }
        switch (Environment.GetEnvironmentVariable("STREEMU_TEST_TEMA")?.ToLowerInvariant())
        {
            case "claro": ThemeSwitch.Set(this, light: true); break;
            case "escuro": ThemeSwitch.Set(this, light: false); break;
        }
        _side.SetThemeLight(Theme.IsLight, animate: false); // o botão de tema da barra acompanha
        await Task.Delay(800); // a escala de STREEMU_TEST_ESCALA e o tema se aplicam depois de a janela abrir
        if (_side.Collapsed) { _side.Collapsed = false; _sideAutoCollapsed = false; } // em escala alta a janela fica "estreita" e a barra se recolhe sozinha: a vitrine é da barra aberta
        var amigos = new List<SideFriend>
        {
            Amigo("Amigo 1", "online"),
            Amigo("Amigo 2", "online", Vis(null)),                                  // lilás sólido
            Amigo("Amigo 3", "Jogo de teste", Vis(1, CatalogoDeInsignias.RoxoDegrade), live: true),
            Amigo("Amigo 4", "online", Vis(4, CatalogoDeInsignias.RosaDegrade)),
            Amigo("Amigo 5", "online", Vis(6, CatalogoDeInsignias.DouradoDegrade)),
            Amigo("Amigo 6", "Jogo de teste", Vis(8, CatalogoDeInsignias.PretoBranco), live: true),
            Amigo("Amigo 7", "online", Vis(11)),
            Amigo("Amigo 8", "online", Vis(16, CatalogoDeInsignias.RoxoDegrade)),
            Amigo("Amigo 9", "online", Vis(18, CatalogoDeInsignias.RosaDegrade)),
            Amigo("NomeMuitoLongoDeTesteParaCortar", "online", Vis(7, CatalogoDeInsignias.DouradoDegrade)),
            Amigo("Amigo 10", "online · acompanhando a live do Amigo 3", Vis(14, CatalogoDeInsignias.PretoBranco)), // status mais largo que o nome: corta antes da insígnia
            Amigo("Amigo 13", "online", Vis(9, CatalogoDeInsignias.CromoGelo)),
            Amigo("Amigo 11", "offline", Vis(5, CatalogoDeInsignias.RosaDegrade), offline: true),
            Amigo("Amigo 12", "offline", offline: true),
        };
        _side.SetProfile("Seu apelido de teste", null, _visualDaVitrine);
        _side.SetData(amigos, 0, SideView.Home, "Na sala do grupo como Seu apelido de teste");
        if (int.TryParse(Environment.GetEnvironmentVariable("STREEMU_TEST_INSIGNIAS_ROLAR"), out var rolar) && rolar > 0) _side.RolarAmigos(rolar); // quem fica abaixo da dobra (junto de STREEMU_TEST_FOTO)
        switch (Environment.GetEnvironmentVariable("STREEMU_TEST_INSIGNIAS_TELA")?.ToLowerInvariant())
        {
            case "inicio": VitrineInicio(); break;
            case "grupos": VitrineGrupos(); break;
            case "popup": await VitrinePopupAsync(); break;
            case "faixa": await VitrineFaixaAsync(); break;
            case "perfil": VitrinePerfil(); break;
            case "novas": VitrineNovas(); break; // MainForm.Revelacao.cs
            case "insignia": await VitrineInsigniaAsync(); break;
            case "fichario": await VitrineDoFicharioAsync(comNovas: false); break; // MainForm.Fichario.cs (precisa de STREEMU_TEST_FICHARIO=1)
            case "fichario-novas" or "fichario-revelar": await VitrineDoFicharioAsync(comNovas: true); break; // "-revelar" também clica na nova: STREEMU_TEST_FICHARIO_VIRAR=1 (o script liga)
        }
    }

    /// <summary>O id escrito em STREEMU_TEST_INSIGNIA. Vem da variável e não do <c>_visualDaVitrine</c>: uma carta que só existe no pacote de teste ainda era desconhecida quando ele foi lido.</summary>
    static string? IdPedidoNaVitrine => Environment.GetEnvironmentVariable("STREEMU_TEST_INSIGNIA")?.Split(',')[0].Trim() is { Length: > 0 } id ? id : null;

    /// <summary>A insígnia que a vitrine mostra: a pedida, se ela tem carta; senão, a Mumu brilhante.</summary>
    static string InsigniaPedidaNaVitrine() => CatalogoDeInsignias.Raridade(IdPedidoNaVitrine) != null ? IdPedidoNaVitrine! : CatalogoDeInsignias.MumuBrilhante;

    /// <summary>Vitrine com -Pacotes: espera o pacote da insígnia pedida, para abrir já servida por ele. Sem a chave de teste, não espera.</summary>
    static Task EsperarPacoteDaVitrineAsync() =>
        Streemu.Ui.Insignias.Pacotes.PacotesDeInsignias.EsperarPacoteAsync(IdPedidoNaVitrine ?? CatalogoDeInsignias.MumuBrilhante, TimeSpan.FromSeconds(10));

    /// <summary>
    /// A insígnia interativa (spec 042, seção Insígnias), a de STREEMU_TEST_INSIGNIA quando ela tem carta (senão a Mumu brilhante): abre o cartão ancorado na insígnia do cabeçalho da barra. Com STREEMU_TEST_FOTO, o cartão fica fora da tela e
    /// STREEMU_TEST_INSIGNIA_FOTO=&lt;a.png&gt; fotografa a insígnia (STREEMU_TEST_INSIGNIA_INCLINAR=1 inclina e fotografa de novo); STREEMU_TEST_SEM_WEBVIEW2=1 mostra o cartão simples.
    /// </summary>
    async Task VitrineInsigniaAsync()
    {
        await Task.Delay(300);
        await EsperarPacoteDaVitrineAsync();
        var area = new Rectangle(Dp(16), Dp(16), Dp(28), Dp(28));
        string id = InsigniaPedidaNaVitrine();
        // STREEMU_TEST_INSIGNIA_REPETIR=N abre e fecha o cartão N vezes (a cada ~6 s) e grava as linhas "Insígnia:" do log em STREEMU_TEST_INSIGNIA_TEMPOS=<a.txt> (o arquivo do log é cifrado):
        // mede quanto a insígnia demora a aparecer na primeira vez e nas seguintes, no mesmo processo
        if (int.TryParse(Environment.GetEnvironmentVariable("STREEMU_TEST_INSIGNIA_REPETIR"), out int vezes) && vezes > 1)
        {
            if (Environment.GetEnvironmentVariable("STREEMU_TEST_INSIGNIA_TEMPOS") is { Length: > 0 } tempos)
                Log.Line += linha => { if (linha.Contains("Insignia:")) try { File.AppendAllText(tempos, linha + Environment.NewLine); } catch (IOException) { } };
            if (Environment.GetEnvironmentVariable("STREEMU_TEST_INSIGNIA_AQUECER") == "1") // o mouse sobre a insígnia, 4 s antes do primeiro clique
            {
                CartaoDaInsignia.Aquecer(id);
                await Task.Delay(4000);
            }
            for (int i = 1; i < vezes; i++)
            {
                CartaoDaInsignia.Mostrar(this, RectangleToScreen(area), id, new VisualPublico(id, "lilas", null, null));
                await Task.Delay(6000);
                CartaoDaInsignia.Aberto?.Close();
                await Task.Delay(1000);
            }
        }
        CartaoDaInsignia.Mostrar(this, RectangleToScreen(area), id, new VisualPublico(id, "lilas", null, null));
        // o cartão simples (em GDI) a janela principal consegue fotografar: <foto>-insignia.png; a insígnia interativa, só pelo STREEMU_TEST_INSIGNIA_FOTO
        if (FotoExtra("insignia") is { } foto)
        {
            await Task.Delay(2500);
            if (CartaoDaInsignia.Aberto is { } cartao) Fotografar(cartao, foto);
        }
    }

    /// <summary>Configurações › Perfil: o campo do nome com a prévia "Como seus amigos veem:" logo abaixo (cor do nome e insígnia do visual de teste).</summary>
    void VitrinePerfil()
    {
        _nick.Text = "Seu apelido de teste"; // sem estado salvo o campo vem vazio, e sem texto a prévia some
        PrepararVitrineDoMenuDeVisual(); // MainForm.Visual.cs: o cartão "Insígnia e cor" com dados de mentira, sem rede
        ShowSettingsAt("Perfil");
        _previaDoNome?.Atualizar();
    }

    // ------------------------------------------------------------------ as outras telas da vitrine (STREEMU_TEST_INSIGNIAS_TELA=inicio|grupos|popup|faixa)

    /// <summary>Os cartões de live de mentira da vitrine do Início; nulo fora dela. <see cref="SetLiveCards"/> os usa no lugar dos da sala.</summary>
    IReadOnlyList<LiveCard>? _cartoesDaVitrine;

    /// <summary>A vitrine do Início tem cartões de mentira: <see cref="SetLiveCards"/> os mostra (e ajusta o título) em vez de ler a sala, que aqui está vazia.</summary>
    bool CartoesDaVitrine()
    {
        if (!_vitrineInsignias || _cartoesDaVitrine == null) return false;
        _liveCards.SetCards(_cartoesDaVitrine);
        _liveSummaryText.Text = $"Ao vivo agora · {_cartoesDaVitrine.Count}"; _liveSummaryText.Visible = true; _emptyLive.Visible = false;
        return true;
    }

    static LiveCard Cartao(string nome, VisualPublico? vis, bool emTela = false) => new("vitrine-" + nome, nome, "Jogo de teste", "1080p · 60 FPS", null, emTela, null, vis);

    /// <summary>Início: o cartão de live só leva a cor do nome (sem insígnia). Mostra sem vis, só com cor, com insígnia, com nome longo e um que já está em tela (apagado).</summary>
    void VitrineInicio()
    {
        _cartoesDaVitrine = new[]
        {
            Cartao("Amigo 1", null), Cartao("Amigo 2", SoCor("lilas")), Cartao("Amigo 3", Vis(1, CatalogoDeInsignias.RoxoDegrade)),
            Cartao("NomeMuitoLongoDeTesteParaCortar", Vis(7, CatalogoDeInsignias.RosaDegrade)),
            Cartao("Amigo 5", SoCor(CatalogoDeInsignias.DouradoDegrade), emTela: true), Cartao("Amigo 6", Vis(8, CatalogoDeInsignias.PretoBranco)),
        };
        SetLiveCards();
    }

    /// <summary>Grupos: um grupo de mentira, visto como dono, com membros de todos os jeitos (sem vis, só cor, insígnia com moldura, nome longo).</summary>
    void VitrineGrupos()
    {
        var lista = new GruposView();
        var membros = new List<MembroInfo>
        {
            new("vitrine-dono", "Seu apelido de teste", "dono", _visualDaVitrine),
            new("vitrine-1", "Amigo 1", "membro"), new("vitrine-2", "Amigo 2", "membro", Vis(null)), new("vitrine-3", "Amigo 3", "membro", Vis(1, CatalogoDeInsignias.RoxoDegrade)),
            new("vitrine-4", "Amigo 4", "membro", Vis(8, CatalogoDeInsignias.RosaDegrade)), new("vitrine-5", "Amigo 5", "membro", SoCor(CatalogoDeInsignias.DouradoDegrade)),
            new("vitrine-7", "Amigo 6", "membro", Vis(12, CatalogoDeInsignias.PretoBranco)),
            new("vitrine-6", "NomeMuitoLongoDeTesteParaCortarNaLinha", "membro", Vis(16, CatalogoDeInsignias.RosaDegrade)),
        };
        lista.Mostrar([new GrupoLinha("vitrine-g", "Grupo de teste", "dono", membros)]);
        _gruposHost.BackColor = Theme.Surface;
        _gruposHost.Controls.Add(new GruposTela(lista));
        _preparationView = _stageView = _settingsView = _filmeView = _arquivosView = _novidadesView = _mumuView = _apoiarView = _ficharioView = false;
        _gruposView = true;
        ApplyView();
    }

    /// <summary>Com STREEMU_TEST_FOTO=&lt;a.png&gt;, as fotos extras da vitrine vão para &lt;a&gt;-&lt;sufixo&gt;.png (e as janelas extras ficam fora da tela); sem ela, nulo.</summary>
    static string? FotoExtra(string sufixo) =>
        Environment.GetEnvironmentVariable("STREEMU_TEST_FOTO") is { Length: > 0 } f ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(f))!, Path.GetFileNameWithoutExtension(f) + "-" + sufixo + ".png") : null;

    static void Fotografar(Form janela, string arquivo)
    {
        using var foto = new Bitmap(janela.Width, janela.Height);
        janela.DrawToBitmap(foto, new Rectangle(0, 0, janela.Width, janela.Height));
        foto.Save(arquivo);
    }

    /// <summary>Uma janelinha de apoio da vitrine (dona: a principal, some com ela); em foto fica fora da tela.</summary>
    Form JanelaDeApoio(string titulo, Size tamanho)
    {
        var janela = new Form { Text = titulo, Owner = this, ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.FixedToolWindow, StartPosition = FormStartPosition.Manual, BackColor = Theme.Surface };
        janela.ClientSize = tamanho;
        janela.Location = FotoExtra("x") != null ? new Point(-5000, 20) : new Point(Left + 80, Top + 80);
        return janela;
    }

    /// <summary>Popup "Para quem": o seletor com o amigo escolhido e a lista aberta (nome com cor e insígnia no fim da linha). Fotos: &lt;a&gt;-seletor.png e &lt;a&gt;-lista.png.</summary>
    async Task VitrinePopupAsync()
    {
        var amigos = new List<AmigoParaArquivo>
        {
            new("vitrine-1", "Amigo 1", 1), new("vitrine-2", "Amigo 2", 2, Vis(null)), new("vitrine-3", "Amigo 3", 3, Vis(1, CatalogoDeInsignias.RoxoDegrade)), new("vitrine-4", "Amigo 4", 4, Vis(8, CatalogoDeInsignias.RosaDegrade)),
            new("vitrine-5", "NomeMuitoLongoDeTesteParaCortar", 5, Vis(16, CatalogoDeInsignias.DouradoDegrade)), new("vitrine-6", "Amigo 6", 6, SoCor(CatalogoDeInsignias.PretoBranco)),
        };
        var apoio = JanelaDeApoio("Vitrine: Para quem", new Size(Dp(520), Dp(120)));
        var seletor = new SeletorDeAmigo { Location = new Point(Dp(16), Dp(16)) };
        seletor.Mostrar(amigos, "vitrine-3");
        seletor.Size = new Size(Math.Max(Dp(360), seletor.GetPreferredSize(Size.Empty).Width), seletor.GetPreferredSize(Size.Empty).Height);
        apoio.Controls.Add(seletor);
        apoio.Show(this);
        var lista = new ListaDeAmigosPopup();
        lista.Mostrar(apoio, seletor.RectangleToScreen(seletor.ClientRectangle), amigos, "vitrine-3");
        if (FotoExtra("x") != null) lista.Left = -5000 + Dp(16); // fora da tela, sob o seletor
        await Task.Delay(700);
        if (FotoExtra("seletor") is { } a) Fotografar(apoio, a);
        if (FotoExtra("lista") is { } b && lista.Visible) Fotografar(lista, b);
    }

    /// <summary>Lista do "+N" da faixa de participantes do player (RosterPopup): nome com cor e insígnia no fim da linha. A faixa de círculos não escreve nome, então não muda. Fotos: &lt;a&gt;-faixa.png e &lt;a&gt;-lista.png.</summary>
    async Task VitrineFaixaAsync()
    {
        var entradas = RosterEntry.Ordered(new[]
        {
            new RosterEntry("Amigo 3", true, false, null, "vitrine-3", Vis(1, CatalogoDeInsignias.RoxoDegrade)), new RosterEntry("Seu apelido de teste", false, true, null, "vitrine-eu", _visualDaVitrine),
            new RosterEntry("Amigo 1", false, false, null, "vitrine-1"), new RosterEntry("Amigo 2", false, false, null, "vitrine-2", Vis(null)),
            new RosterEntry("Amigo 4", false, false, null, "vitrine-4", Vis(8, CatalogoDeInsignias.RosaDegrade)), new RosterEntry("NomeMuitoLongoDeTesteParaCortar", false, false, null, "vitrine-5", Vis(16, CatalogoDeInsignias.DouradoDegrade)),
            new RosterEntry("Amigo 6", false, false, null, "vitrine-6", SoCor(CatalogoDeInsignias.PretoBranco)),
        });
        var apoio = JanelaDeApoio("Vitrine: faixa do player", new Size(Dp(360), Dp(460)));
        var faixa = new RosterStrip { BackColor = Theme.SurfaceInput, Location = new Point(Dp(16), Dp(400)), Size = new Size(Dp(150), Dp(44)) };
        faixa.SetEntries(entradas);
        apoio.Controls.Add(faixa);
        apoio.Show(this);
        var lista = new RosterPopup();
        if (FotoExtra("x") != null) lista.Opacity = 0; // não pisca na tela: a foto lê o desenho da janela, não a tela
        lista.ShowAbove(apoio, faixa.RectangleToScreen(faixa.ChipBounds.IsEmpty ? faixa.ClientRectangle : faixa.ChipBounds), entradas);
        if (FotoExtra("x") != null) lista.Left = -5000 + Dp(16);
        await Task.Delay(700);
        if (FotoExtra("faixa") is { } a) Fotografar(apoio, a);
        if (FotoExtra("lista") is { } b) Fotografar(lista, b);
    }

    /// <summary>Insígnia de teste com a cor do nome (lilás sólido se não disser); <paramref name="nivel"/> nulo = sem nível (sem moldura).</summary>
    static VisualPublico Vis(int? nivel, string cor = "lilas") => new(CatalogoDeInsignias.MumuConvencida, cor, nivel, null);

    /// <summary>Só a cor do nome, sem insígnia.</summary>
    static VisualPublico SoCor(string cor) => new(null, cor, null, null);

    static SideFriend Amigo(string nome, string detalhe, VisualPublico? vis = null, bool live = false, bool offline = false) =>
        new("vitrine-" + nome, nome, detalhe, live, false, null, offline, vis);
}

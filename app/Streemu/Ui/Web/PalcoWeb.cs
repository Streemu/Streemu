using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Streemu.Media;
using Streemu.Net;
using Streemu.Ui.Avatars;
using Streemu.Ui.Multistream;
using Streemu.Ui.ReacoesNaTela;
using Streemu.Util;

namespace Streemu.Ui.Web;

/// <summary>O que o palco da casca precisa do app (a MainForm).</summary>
internal interface IDonoDoPalco
{
    Form Janela { get; }
    /// <summary>O controle sob o qual o <see cref="PalcoNativo"/> fica.</summary>
    Control Casca { get; }
    /// <summary>A área da página em px físicos (a da WebView2).</summary>
    Size AreaDaPagina { get; }
    double PxDaPagina { get; }
    double EscalaDaCasca { get; }
    /// <summary>A pessoa está vendo o palco: tela do palco, janela visível e não minimizada.</summary>
    bool PalcoAVista { get; }
    bool TelaCheia { get; }
    /// <summary>A tela do app é a do palco (mesmo com a janela minimizada).</summary>
    bool NoPalco { get; }
    /// <summary>Traz a janela e vai para o palco; falso se o app não pôde trocar de tela agora.</summary>
    bool MostrarPalco();
    void AlternarTelaCheia();
    /// <summary>Quantas lives o palco tem (<c>StreamsChanged</c>).</summary>
    void Contar(int lives);
    /// <summary>O estado do módulo <c>palco</c> pode ter mudado; <paramref name="jaJa"/> = um gesto, que não espera o próximo ciclo.</summary>
    void Mudou(bool jaJa);
    /// <summary>Um vídeo passou a cobrir a página: nada pode ficar esperando atrás dele.</summary>
    void VideoApareceu();
    void Avisar(string frase);
    /// <summary>Põe o teclado na página do palco, se a janela do app está ativa.</summary>
    void FocarAPagina();
    /// <summary>As mensagens da live aparecem sobre os vídeos (spec 041): escolha da pessoa, guardada.</summary>
    bool MostrarReacoes { get => true; set { } }
    /// <summary>Os emotes que se mexem podem se mexer (a pessoa não pediu menos animação).</summary>
    bool AnimarEmotes => true;
    /// <summary>O menu de emotes acima de <paramref name="ancora"/> (na tela); nulo = não escolheu. <paramref name="devolverFoco"/> põe o teclado de volta em quem o abriu.</summary>
    Task<string?> EscolherEmoteAsync(string live, Rectangle ancora, Action devolverFoco, Func<bool> aindaVale, Net.ConjuntoDeEmotes? daLive) => Task.FromResult<string?>(null);
    void FecharEmotes() { }
    /// <summary>A minha live pode ter o link copiado agora (spec 059): o botão aparece só na prévia.</summary>
    bool PodeCopiarLink => false;
    /// <summary>Copiar o link da minha live, ou (<paramref name="opcoes"/>) abrir o menu dele, junto do botão (<paramref name="ancora"/>, na tela).</summary>
    void PedirLink(Rectangle ancora, bool opcoes) { }
}

/// <summary>O que o palco sabe de uma live além do player: quem, o quê, quem assiste, denúncia e a leitura de rede.</summary>
internal sealed record DadosDaLive(
    Func<(string Nome, string Jogo, DateTimeOffset? Desde)> Sobre,
    Func<string> Qualidade,
    Func<IReadOnlyList<RosterEntry>> Quem,
    IMiniPlayerStore Memoria,
    PlayerOverlay.ReportHook? Denuncia = null,
    PlayerOverlay.QualityFeed? Rede = null,
    GanchoDeReacoes? Reacoes = null);

/// <summary>Uma live como o app a vê agora (para o sandbox e os testes): o estado do player e onde o vídeo está na tela.</summary>
internal sealed record LiveNoApp(string Id, string Nome, string Estado, bool Hospedado, bool Visivel, Rectangle NaTela, bool TelaCheia, bool Pequena, bool VideoVisto,
    double? Quadros, int Volume, bool Mudo);

/// <summary>
/// O palco das lives na casca web: cada live tem uma peça de um <see cref="PalcoNativo"/>; o ffplay (o normal) fica em janela própria seguindo a peça e o mpv, quando preciso, abre dentro dela, a página decide a disposição
/// e desenha os controles, e aqui ficam as regras que precisam do player: fora de vista, tela cheia, janela pequena, volume pela roda, conserto e qualidade.
/// Nasce quando o palco está vazio e a casca está de pé; se a casca morrer de vez, segue na tela de sempre como reserva (<see cref="Reservar"/>). Thread da tela.
/// </summary>
internal sealed partial class PalcoWeb : IPalcoDeLives
{
    const long AreaPequena = 640 * 360;
    const float FatorForaDoFoco = 0.3f;

    sealed class Live
    {
        public required Viewer Viewer;
        public required string Id;
        public DateTime Desde = DateTime.Now;
        public DadosDaLive? Dados;
        public Func<string?>? Legenda;
        public Func<AvatarImage?>? Avatar;
        public Func<VisualPublico?>? Visual;
        public MedidorDaLive? Medidor;
        public ResultadoDaQualidade Qualidade;
        public readonly RodaDoVolume Roda = new();
        public IntPtr JanelaSeguida, DonoDaSeguida;
        public bool SeguidaEscondida, Visivel, Contada;
        public Action? AoMudarAudio, AoMudarAJanela;
        public JanelaDeReacoes? Reacoes; // PalcoWeb.Reacoes.cs
        public Form? DonoDasReacoes;
    }

    readonly IDonoDoPalco _dono;
    readonly PalcoNativo _host = new() { Visible = false };
    readonly List<Live> _lives = [];
    readonly PalcoDaPonte.NumeradorDoPalco _numeros = new();
    readonly CinemaDaPonte.ImagensDoCinema _imagens = new();
    readonly System.Windows.Forms.Timer _relogio = new() { Interval = 1000 };
    readonly SynchronizationContext _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

    LayoutPedido? _layout;
    JsonElement _pedido;
    double _escalaDoLayout;
    List<PecaNoPalco> _pedidas = []; // as últimas aplicadas, na ordem de desenho (a primeira é a de baixo)
    string? _cheia, _pequena;
    JanelaPequenaDoPalco? _janelaPequena;
    FaixaDoPalco? _faixaCheia, _faixaPequena;
    StageEscape? _esc;
    IDisposable? _atalho;
    GestoNoPalco? _gesto;
    /// <summary>O último gesto entregue à página, para o sandbox conferir que o mouse chegou.</summary>
    internal string? UltimoGesto => _gesto is { } g ? $"{g.Tipo}:{g.Id}" : null;
    long _gestos;
    bool _somSegueFoco, _havia, _aplicando, _descartado;
    readonly ContagemDoPalco _uso = new();
    Control? _reserva;
    static Cursor? _semCursor;

    public PalcoWeb(IDonoDoPalco dono)
    {
        _dono = dono;
        _dono.Casca.Controls.Add(_host);
        _dono.Casca.SizeChanged += AoMudarOTamanho;
        _dono.Janela.Move += AoMoverAJanela;
        _host.Gesto += AoGesto;
        _ = _host.Handle; // o player pede a peça de thread de fundo, e a casca pode ainda não estar na janela
        _relogio.Tick += (_, _) => Passo();
    }

    public int Count => _lives.Count;
    public bool Full => _lives.Count >= PlayerStage.MaxStreams;
    /// <summary>A casca morreu e o palco segue na tela de sempre.</summary>
    public bool EmReserva => _reserva != null;
    /// <summary>Há vídeo por cima da página (ela não pode mostrar caixa nenhuma ali).</summary>
    public bool SobreAPagina => _reserva == null && _dono.PalcoAVista && _lives.Any(l => l.Visivel);
    /// <summary>O host nativo, para os testes.</summary>
    internal PalcoNativo Host => _host;
    internal JanelaPequenaDoPalco? JanelaPequena => _janelaPequena;
    /// <summary>A janela da faixa da janela pequena (zero sem ela), para o sandbox conferir que segue no topo.</summary>
    internal IntPtr FaixaPequena => _faixaPequena is { IsHandleCreated: true, IsDisposed: false } f ? f.Handle : IntPtr.Zero;

    // ------------------------------------------------------------------ entrar e sair

    public bool Add(Viewer viewer, Func<string?>? caption = null, Func<AvatarImage?>? avatar = null, Func<VisualPublico?>? visual = null)
    {
        if (_lives.Any(l => l.Viewer == viewer)) return true;
        if (_descartado || Full) return false;
        var live = new Live { Viewer = viewer, Id = _numeros.Id(viewer), Legenda = caption, Avatar = avatar, Visual = visual };
        _lives.Add(live);
        _uso.LivesMax = Math.Max(_uso.LivesMax, _lives.Count);
        string id = live.Id;
        viewer.Hospedeiro = () => _host.Peca(id);
        viewer.PalcoEmReserva = () => EmReserva;
        viewer.HzDoMonitor = hwnd => Display.RefreshHz(Display.MonitorOf(hwnd));
        // a janela própria (ffplay, prévia) abre já perto de onde a peça vai ficar
        var area = _dono.Casca.RectangleToScreen(_dono.Casca.ClientRectangle);
        viewer.OpenAt = new Rectangle(area.X + area.Width / 4, area.Y + area.Height / 4, Math.Max(320, area.Width / 2), Math.Max(180, area.Height / 2));
        live.AoMudarAudio = () => _ui.Post(_ => Publicar(), null);
        viewer.Audio.Changed += live.AoMudarAudio;
        viewer.Exited += () => _ui.Post(_ => Remove(viewer), null);
        // a janela seguida entra, sai ou nasce sem esperar o relógio (os dois avisos vêm de qualquer thread)
        live.AoMudarAJanela = () => _ui.Post(_ => Relayout(), null);
        viewer.HospedagemMudou += live.AoMudarAJanela;
        viewer.JanelaPropriaApareceu += live.AoMudarAJanela;
        _atalho ??= PlayerHotkey.Attach(AlternarPeloAtalho, _dono.Avisar);
        _dono.Contar(_lives.Count);
        _relogio.Start();
        Publicar();
        return true;
    }

    /// <summary>Depois do <see cref="Viewer.Start"/>: o que no palco de sempre o <see cref="PlayerOverlay"/> ligava.</summary>
    public void Ligar(Viewer viewer, DadosDaLive dados)
    {
        if (_lives.FirstOrDefault(l => l.Viewer == viewer) is not { } live) return;
        live.Dados = dados;
        if (dados.Rede is { } rede)
        {
            live.Medidor = new MedidorDaLive(viewer, dados.Qualidade, rede.Read, Log.Info, rede.Label);
            live.Medidor.Avaliador.Mudou += r => { live.Qualidade = r; Publicar(); };
        }
        if (_faixaCheia == null && _reserva == null)
        {
            _faixaCheia = NovaFaixa("cheia");
            _faixaCheia.Aquecer(_dono.Janela);
        }
        Publicar();
    }

    public void Remove(Viewer viewer)
    {
        if (_lives.FirstOrDefault(l => l.Viewer == viewer) is not { } live) return;
        viewer.Stop(); // antes de tirar a peça (idempotente)
        if (_pequena == live.Id) VoltarDaPequena();
        if (_cheia == live.Id) SairDaCheia();
        Soltar(live);
        _lives.Remove(live);
        _host.Remover(live.Id);
        if (_lives.Count == 0)
        {
            _layout = null; _pedido = default; _gesto = null;
            _relogio.Stop();
            _atalho?.Dispose(); _atalho = null;
            _faixaCheia?.Dispose(); _faixaCheia = null;
            _esc?.Dispose(); _esc = null;
            _host.Visible = false;
            _havia = false;
            _uso.Enviar(CascaWeb.Telemetria);
        }
        _dono.Contar(_lives.Count);
        Relayout();
        Publicar();
    }

    /// <summary>Para a live pelo mesmo caminho do "fechar o player": o <c>Exited</c> encerra a ligação e a tira do palco.</summary>
    internal bool Parar(string id)
    {
        if (Achar(id) is not { } live) return false;
        live.Viewer.Stop();
        return true;
    }

    void Soltar(Live live)
    {
        if (live.Id == _emotesDe) _dono.FecharEmotes();
        SoltarReacoes(live);
        if (live.AoMudarAudio != null) live.Viewer.Audio.Changed -= live.AoMudarAudio;
        if (live.AoMudarAJanela != null) { live.Viewer.HospedagemMudou -= live.AoMudarAJanela; live.Viewer.JanelaPropriaApareceu -= live.AoMudarAJanela; }
    }

    public void Dispose()
    {
        if (_descartado) return;
        // parar antes de destruir as peças: com o mpv ainda dentro, destruir a janela prende a tela se ele travar
        foreach (var live in _lives.ToArray()) live.Viewer.Stop();
        VoltarDaPequena();
        SairDaCheia();
        _descartado = true;
        _uso.Enviar(CascaWeb.Telemetria);
        _relogio.Stop(); _relogio.Dispose();
        _atalho?.Dispose(); _atalho = null;
        _esc?.Dispose(); _esc = null;
        _faixaCheia?.Dispose(); _faixaCheia = null;
        foreach (var live in _lives) Soltar(live);
        _lives.Clear();
        _dono.Casca.SizeChanged -= AoMudarOTamanho;
        _dono.Janela.Move -= AoMoverAJanela;
        if (_reserva != null) _reserva.SizeChanged -= AoMudarOTamanho;
        _host.Gesto -= AoGesto;
        _host.Parent?.Controls.Remove(_host);
        _host.Dispose();
    }

    // ------------------------------------------------------------------ posições

    void AoMudarOTamanho(object? sender, EventArgs e) => Relayout();

    public void Relayout()
    {
        if (_descartado || _aplicando) return;
        var cheiaAntes = _cheia;
        _aplicando = true;
        try { Aplicar(); }
        finally { _aplicando = false; }
        // a tela cheia acabou por fora (Esc com o foco na página, F11, troca de tela): a página precisa saber já, senão o vídeo cobre o topo e a barra
        if (cheiaAntes != null && _cheia == null) Publicar(jaJa: true);
    }

    /// <summary><c>palco.layout</c>: o pedido fora do formato é recusado inteiro e o último bom fica.</summary>
    internal void Pedir(JsonElement dados)
    {
        if (_descartado || _reserva != null) return;
        double escala = _dono.PxDaPagina;
        try { _layout = PalcoDaPonte.LerLayout(dados, escala, _dono.AreaDaPagina, Vivas()); }
        catch (RecusaDaPonte)
        {
            if (PalcoDaPonte.PaginaAtrasada(dados, escala, _dono.AreaDaPagina)) _uso.LayoutAtrasado++; else _uso.LayoutRecusado++;
            throw;
        }
        _uso.Preset(_layout.Preset);
        _pedido = dados.Clone();
        _escalaDoLayout = escala;
        Relayout();
    }

    /// <summary>A escala mudou (outro monitor, Ctrl +/−): o último layout bom é convertido de novo até a página mandar o dela.</summary>
    void Reconverter()
    {
        double escala = _dono.PxDaPagina;
        if (_layout == null || _pedido.ValueKind != JsonValueKind.Object || escala == _escalaDoLayout) return;
        try { _layout = PalcoDaPonte.LerLayout(_pedido, escala, _dono.AreaDaPagina, Vivas()); _escalaDoLayout = escala; }
        catch (RecusaDaPonte) { /* a área já é outra: fica o último até a página mandar */ }
    }

    HashSet<string> Vivas() => _lives.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);

    Live? Achar(string id) => _lives.FirstOrDefault(l => l.Id == id);

    void Aplicar()
    {
        if (_descartado || _lives.Count == 0) return;
        bool aVista = _dono.PalcoAVista;
        if (!_dono.TelaCheia && _cheia != null) EsquecerCheia();
        var area = _reserva ?? _dono.Casca;
        if (_host.Parent == area && _host.Bounds != area.ClientRectangle) _host.Bounds = area.ClientRectangle;
        if (_reserva == null) Reconverter();

        var pedidas = new List<PecaNoPalco>(PlayerStage.MaxStreams);
        if (_cheia != null) pedidas.Add(new(_cheia, _host.ClientRectangle, true));
        else if (_reserva != null) pedidas.AddRange(Grade());
        else if (_layout != null)
            foreach (var p in _layout.Pecas)
                if (Achar(p.Id) != null) pedidas.Add(new(p.Id, p.Onde, true));
        pedidas.RemoveAll(p => p.Id == _pequena);

        foreach (var live in _lives)
        {
            bool pequena = live.Id == _pequena;
            var peca = pedidas.FirstOrDefault(p => p.Id == live.Id);
            live.Visivel = !pequena && peca != null && aVista;
            // fora de vista é só outra tela, minimizado ou bandeja: peça escondida por abrir ou consertar segue decodificando, e a janela pequena segue à vista
            live.Viewer.ForaDeVista(!pequena && !aVista);
            var tamanho = pequena ? _janelaPequena?.VideoNaTela.Size : peca?.Onde.Size;
            if (tamanho is { } t) live.Viewer.PecaPequena((long)t.Width * t.Height < AreaPequena);
        }
        // o mpv caiu para o ffplay com a janela pequena aberta: ela ganha a faixa de arrasto
        if (_janelaPequena != null && _pequena != null && Achar(_pequena) is { } na) _janelaPequena.DefinirSeguida(JanelaPropria(na));
        // a janela própria deixa o mouse passar: a peça embaixo dela precisa existir para os gestos (o mpv a cria ao abrir; o ffplay não)
        foreach (var p in pedidas)
            if (Achar(p.Id) is { } propria && JanelaPropria(propria)) _host.Peca(p.Id);
        _host.Aplicar(pedidas);
        _pedidas = pedidas;
        _host.Visible = aVista;
        if (aVista && _host.Parent is { } pai && pai.Controls.GetChildIndex(_host) != 0) _host.BringToFront();
        SeguirJanelas(aVista);
        OrdenarSeguidas(pedidas);
        SeguirReacoes(aVista);
        Atenuar(pedidas);

        bool ha = SobreAPagina;
        if (ha && !_havia) _dono.VideoApareceu();
        _havia = ha;
    }

    /// <summary>"O som segue o foco": a maior peça toca no volume escolhido e as outras mais baixas. Nunca é salvo como volume de ninguém.</summary>
    void Atenuar(List<PecaNoPalco> pedidas)
    {
        string? foco = null;
        if (_somSegueFoco && _lives.Count > 1)
        {
            if (_cheia != null) foco = _cheia;
            else
            {
                var porTamanho = pedidas.OrderByDescending(p => (long)p.Onde.Width * p.Onde.Height).Take(2).ToList();
                if (porTamanho.Count == 2 && porTamanho[0].Onde.Width > porTamanho[1].Onde.Width * 1.2) foco = porTamanho[0].Id;
            }
        }
        foreach (var live in _lives) live.Viewer.Audio.Atenuar(foco == null || live.Id == foco ? 1 : FatorForaDoFoco);
    }

    // ------------------------------------------------------------------ janela seguida (ffplay e a prévia)

    static bool Seguida(Live l) => !l.Viewer.Hospedado && !l.Viewer.Window.Hospedada;

    /// <summary>Já se sabe que o player tem janela própria (prévia, ou o ffplay aberto): abrindo ainda não conta.</summary>
    static bool JanelaPropria(Live l) => l.Viewer.IsPreview || Seguida(l) && l.Viewer.Window.Handle != IntPtr.Zero;

    /// <summary>O maior retângulo na proporção do vídeo, centrado: o ffplay na placa de vídeo estica para a janela que recebe.</summary>
    static Rectangle Encaixar(Rectangle r, double proporcao)
    {
        int largura = Math.Min(r.Width, (int)Math.Round(r.Height * proporcao)), altura = Math.Min(r.Height, (int)Math.Round(largura / proporcao));
        return new(r.X + (r.Width - largura) / 2, r.Y + (r.Height - altura) / 2, largura, altura);
    }

    /// <summary>Onde o vídeo desta live está na tela agora (vazio = em lugar nenhum).</summary>
    Rectangle NaTela(Live l, bool aVista)
    {
        var onde = l.Id == _pequena ? _janelaPequena?.VideoNaTela ?? Rectangle.Empty : aVista && l.Visivel ? _host.RetanguloNaTela(l.Id) : Rectangle.Empty;
        // a peça do layout já vem na proporção; a tela cheia e a janela pequena não
        return (l.Id == _cheia || l.Id == _pequena) && !onde.IsEmpty && Seguida(l) ? Encaixar(onde, l.Viewer.VideoAspect ?? TileLayout.Aspect) : onde;
    }

    void SeguirJanelas(bool aVista)
    {
        foreach (var live in _lives)
        {
            // a marca de escondida é da janela seguida: quem passa a hospedada (o ffplay escondido que cai para o mpv) não pode levá-la
            if (!Seguida(live)) { live.JanelaSeguida = IntPtr.Zero; live.SeguidaEscondida = false; continue; }
            var window = live.Viewer.Window;
            var janela = window.Handle;
            if (janela == IntPtr.Zero) continue;
            if (janela != live.JanelaSeguida) live.SeguidaEscondida = false; // é da janela: o ffplay reaberto nasce à vista
            var alvo = NaTela(live, aVista);
            // só o vídeo minimizado por fora: ele não aparece na barra de tarefas, então ninguém consegue restaurá-lo (visto no teste entre PCs de 2026-12-25)
            if (!alvo.IsEmpty && window.IsMinimized)
            {
                window.SetOwner(IntPtr.Zero); // restaurar com dona sobe o app inteiro por cima do jogo
                window.DesfazerMinimizar();
                live.JanelaSeguida = IntPtr.Zero; // o passo que o achar restaurado refaz a dona, a moldura e a ordem
                continue;
            }
            var dono = live.Id == _pequena && _janelaPequena != null ? _janelaPequena.Handle : _dono.Janela.Handle;
            if (janela != live.JanelaSeguida || dono != live.DonoDaSeguida)
            {
                window.SetOwner(dono);
                window.SetFrame(false, seguida: true);
                window.DeixarOMousePassar(); // antes da ordem: mudar o estilo pode pôr a janela atrás da dona
                window.SetTopMost(live.Id == _pequena, seguida: true); // a dona da pequena é TopMost: sem isto o vídeo fica atrás dela
                // no fundo das janelas do app; também na troca de dona, porque sair de TopMost leva a janela ao topo das comuns, por cima de outro programa
                if (live.Id != _pequena) LogoAcima(janela, dono);
                live.JanelaSeguida = janela; live.DonoDaSeguida = dono;
            }
            if (alvo.IsEmpty)
            {
                // pela janela, não só pela marca: o ffplay cria a janela e a mostra depois, já com ela escondida por nós. E pela marca: um mostrar nosso pode ainda não ter valido
                if (!window.IsHidden || !live.SeguidaEscondida) window.Mostrar(false);
                live.SeguidaEscondida = true;
                continue;
            }
            window.DeixarOMousePassar(); // roda, M, clique e arrasto são os da peça, como com o mpv
            live.Viewer.OpenAt = alvo; // reaberto (conserto, queda), o ffplay nasce já no lugar da peça
            if (window.HasFrame) window.SetFrame(false, seguida: true); // o duplo clique do ffplay devolve a moldura
            if (!window.TryGetBounds(out var agora) || agora != alvo) window.SetBounds(alvo);
            if (live.SeguidaEscondida)
            {
                // sem esperar o player responder; a ordem é pedida depois do mostrar, na mesma fila da janela, para valer a última
                window.Mostrar(true);
                live.SeguidaEscondida = false;
                if (live.Id != _pequena) LogoAcima(janela, dono);
            }
            // a janela que deixa o mouse passar pode ficar atrás da própria dona (visto na janela pequena): o vídeo sumiria sem ninguém clicar em nada
            if (!Acima(janela, dono)) { if (live.Id == _pequena) window.SetTopMost(true, seguida: true); else LogoAcima(janela, dono); }
        }
        OrdenarFaixas();
        var cheia = _lives.FirstOrDefault(l => l.Id == _cheia && Seguida(l) && l.JanelaSeguida != IntPtr.Zero);
        if (cheia != null) (_esc ??= new StageEscape(SairDaCheiaPeloUsuario)).Update(true, [cheia.JanelaSeguida]);
        else _esc?.Update(false, []);
    }

    /// <summary>
    /// Na Janelinha as miniaturas ficam sobre a grande: entre janelas próprias quem decide é o Windows (a recém-aberta e a clicada sobem ou descem), então a ordem do layout (de baixo para cima)
    /// é reposta a cada passo.
    /// </summary>
    void OrdenarSeguidas(List<PecaNoPalco> pedidas)
    {
        var deBaixo = pedidas.Select(p => Achar(p.Id)).Where(l => l != null && Seguida(l) && !l.SeguidaEscondida && l.JanelaSeguida != IntPtr.Zero).ToList();
        for (int i = 1; i < deBaixo.Count; i++)
            for (int j = 0; j < i; j++)
            {
                Live cima = deBaixo[i]!, baixo = deBaixo[j]!;
                if (_host.RetanguloNaTela(cima.Id).IntersectsWith(_host.RetanguloNaTela(baixo.Id)) && !Acima(cima.JanelaSeguida, baixo.JanelaSeguida))
                    LogoAcima(cima.JanelaSeguida, baixo.JanelaSeguida);
            }
    }

    static bool Acima(IntPtr janela, IntPtr de)
    {
        // teto de voltas: a ordem das janelas muda enquanto se anda nela, e o laço não pode prender a tela
        var h = Native.GetWindow(de, Native.GW_HWNDPREV);
        for (int voltas = 0; h != IntPtr.Zero && voltas < TetoDeJanelas; voltas++, h = Native.GetWindow(h, Native.GW_HWNDPREV))
            if (h == janela) return true;
        return false;
    }

    /// <summary>
    /// Põe a janela logo acima de <paramref name="de"/>. A do player que acabou de nascer vem no topo de tudo, até de outro programa em foco e da pergunta ou do menu abertos: logo acima
    /// da dona ela fica abaixo das outras janelas do app (janela de página, faixa) e na altura do app entre os programas.
    /// </summary>
    static void LogoAcima(IntPtr janela, IntPtr de)
    {
        var acima = Native.GetWindow(de, Native.GW_HWNDPREV);
        // já está logo acima, mas pede assim mesmo: um sair de TopMost ou um mostrar ainda na fila pode subi-la depois desta leitura
        if (acima == janela) acima = Native.GetWindow(janela, Native.GW_HWNDPREV);
        // atrás de uma janela "sempre no topo" a nossa viraria "sempre no topo": aí o topo das comuns é o lugar certo
        if (acima != IntPtr.Zero && NoTopo(acima)) acima = IntPtr.Zero;
        Native.SetWindowPos(janela, acima, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | PlayerWindow.DaSeguida);
    }

    static bool NoTopo(IntPtr janela) => (Native.GetWindowLongPtr(janela, GwlExStyle).ToInt64() & WsExTopMost) != 0;

    /// <summary>A faixa solta fica logo acima da janela própria do player (o ffplay por cima dela a escondia), como na interface de sempre.</summary>
    void OrdenarFaixas()
    {
        foreach (var live in _lives)
        {
            if (!Seguida(live) || live.JanelaSeguida == IntPtr.Zero) continue;
            var faixa = live.Id == _cheia ? _faixaCheia : live.Id == _pequena ? _faixaPequena : null;
            if (faixa is not { IsDisposed: false, Visible: true, Querida: true }) continue;
            // na pequena o "sempre no topo" do player ainda pode estar na fila: pôr a faixa atrás de uma janela comum a tiraria do topo e, pela regra do SetWindowPos, a dona junto
            // (a janela pequena ia para trás do jogo). O passo seguinte ordena
            if (live.Id == _pequena && !NoTopo(live.JanelaSeguida)) continue;
            // as mensagens da live moram no mesmo lugar: encostadas no player, em qualquer ordem, nenhuma das duas se mexe
            if (live.Reacoes is { AVista: true } r) PlayerWindowOrder.PlaceAbove(faixa, live.JanelaSeguida, r.Handle);
            else PlayerWindowOrder.PlaceAbove(faixa, live.JanelaSeguida);
        }
    }

    // ------------------------------------------------------------------ o relógio

    void Passo()
    {
        if (_descartado) return;
        bool aVista = _dono.PalcoAVista, rapido = false, medio = false;
        foreach (var live in _lives.ToList())
        {
            if (!live.Contada && live.Viewer.VideoSeen) { live.Contada = true; _uso.Imagem(live.Viewer.Hospedado, DateTime.Now - live.Desde); }
            live.Viewer.ConsertoPasso(!aVista && live.Id != _pequena);
            if (live.Medidor is { } m && m.DesdeMs >= MedidorDaLive.AmostraMs) m.Amostrar();
            rapido |= live.Viewer.ConsertoAtivo || Seguida(live) && live.Viewer.Running;
            medio |= !live.Viewer.VideoSeen;
        }
        Relayout();
        int intervalo = rapido ? 100 : medio ? 200 : 1000;
        if (_relogio.Interval != intervalo) _relogio.Interval = intervalo;
        // a 100 ms só a posição: o estado sai quando algo mudou, ou uma vez por segundo (tempo, qualidade, quem assiste)
        if (Resumo() != _resumo || Environment.TickCount64 - _publicadoEm >= 1000) Publicar();
    }

    string _resumo = "";
    string? _aviso;
    long _avisoAte;
    const int DuracaoDoAvisoMs = 6000;
    string? AvisoDeAgora => _aviso != null && Environment.TickCount64 < _avisoAte ? _aviso : null;

    /// <summary>Com vídeo à vista o aviso do app não tem onde flutuar: vai na linha do topo do palco (em tela cheia, na faixa) e some sozinho.</summary>
    public void Avisar(string frase)
    {
        if (!SobreAPagina) return;
        _aviso = frase;
        _avisoAte = Environment.TickCount64 + DuracaoDoAvisoMs;
        if (_cheia != null) MostrarFaixa(_cheia);
        Publicar(jaJa: true);
    }

    long _publicadoEm;

    /// <summary>O link da live passou a valer ou deixou de valer (privada, fim da live, navegador): o botão da prévia some ou aparece sem esperar o relógio.</summary>
    public void ConferirLink()
    {
        if (!_descartado && _lives.Count > 0 && Resumo() != _resumo) Publicar(jaJa: true);
    }

    /// <summary>O que, mudando, a página precisa saber sem esperar.</summary>
    string Resumo() => _cheia + _pequena + AvisoDeAgora + _dono.PodeCopiarLink + string.Concat(_lives.Select(l =>
        $"|{l.Id}{l.Viewer.VideoSeen}{l.Viewer.Reopening}{l.Viewer.ConsertoAtivo}{l.Viewer.IsPreparingDirect3D}{l.Viewer.Audio.Percent}{l.Viewer.Audio.Muted}{l.Visivel}{l.Qualidade.Estado}{PodeReagir(l)}{ReagirENovo(l)}"));

    void Publicar(bool jaJa = false)
    {
        if (_descartado) return;
        _resumo = Resumo();
        _publicadoEm = Environment.TickCount64;
        _dono.Mudou(jaJa);
        AtualizarFaixas();
    }

    /// <summary>Faixa escondida não monta estado: recebe o de agora ao aparecer.</summary>
    void AtualizarFaixas()
    {
        if (_faixaCheia is { Querida: true }) _faixaCheia.Atualizar();
        if (_faixaPequena is { Querida: true }) _faixaPequena.Atualizar();
    }

    void Publicar(string id, TipoDeGesto tipo, Point naPeca, string? alvo = null)
    {
        // no palco ninguém usa o mouse mexendo: só a faixa solta, em tela cheia e na janela pequena
        if (tipo == TipoDeGesto.Moveu && id != _cheia && id != _pequena) return;
        _gesto = new GestoNoPalco(++_gestos, id, tipo, naPeca.X, naPeca.Y, alvo);
        if (tipo == TipoDeGesto.Moveu) MostrarFaixa(id);
        _dono.Mudou(true);
        AtualizarFaixas();
    }

    // ------------------------------------------------------------------ gestos sobre o vídeo

    /// <summary>O tratador do <see cref="PalcoNativo.Gesto"/> (o sandbox injeta por aqui o mesmo gesto do mouse).</summary>
    internal void AoGesto(string id, GestoDaPeca tipo, Point ponto, int roda)
    {
        if (Achar(id) is not { } live) return;
        double e = _dono.PxDaPagina;
        var css = new Point((int)Math.Round(ponto.X / e), (int)Math.Round(ponto.Y / e));
        if (tipo == GestoDaPeca.Roda)
        {
            int dentes = live.Viewer.IsPreview ? 0 : live.Roda.Acumular(roda); // a prévia não tem som
            if (dentes != 0) RodaDoVolume.Aplicar(live.Viewer.Audio, dentes);
            Publicar(id, TipoDeGesto.Moveu, css); // a faixa solta reaparece com o volume
            return;
        }
        if (tipo == GestoDaPeca.ArrastoComeco && id == _pequena) { _dono.Janela.BeginInvoke(() => _janelaPequena?.Arrastar()); return; }
        if (_reserva != null) { GestoNaReserva(live, tipo); return; }
        string? alvo = tipo == GestoDaPeca.ArrastoFim ? _layout?.Pecas.LastOrDefault(p => p.Id != id && p.Onde.Contains(ponto))?.Id : null;
        Publicar(id, Enum.Parse<TipoDeGesto>(tipo.ToString()), css, alvo);
    }

    // ------------------------------------------------------------------ as ações (a página, a faixa e o sandbox passam por aqui)

    static RecusaDaPonte Recusa(string frase) => new(Ponte.Motivo.ValorInvalido, frase);

    Live Exigir(string id) => Achar(id) ?? throw Recusa("Essa live já saiu do palco.");

    internal void Volume(string id, int valor)
    {
        if (Exigir(id).Viewer is { IsPreview: false } v) RodaDoVolume.Escolher(v.Audio, valor);
        Publicar();
    }

    internal void Mudo(string id)
    {
        if (Exigir(id).Viewer is { IsPreview: false } v) v.Audio.ToggleMuted();
        Publicar();
    }

    internal void SomSegueFoco(bool ligado)
    {
        _somSegueFoco = ligado;
        Relayout();
        Publicar();
    }

    internal void Consertar(string id)
    {
        var v = Exigir(id).Viewer;
        v.ConsertarAgora();
        _uso.Consertos++;
        _relogio.Interval = 100;
        Publicar();
        if (v.UltimoConserto is { Resultado: ResultadoDoConserto.CedoDemais }) throw Recusa(ConsertoManual.Mensagem(ResultadoDoConserto.CedoDemais));
    }

    /// <summary>A live não pode ir para a janela pequena agora: a frase diz o motivo (a volta ao palco sempre pode).</summary>
    void ConferirPequena(string id)
    {
        var live = Exigir(id);
        if (_pequena == id) return;
        if (live.Viewer.SmallWindowGuard?.Invoke() is { } porque) { Log.Info(porque); throw Recusa(porque); }
        if (!JanelaPequenaRegra.PodeAlternar(false, _lives.Count)) throw Recusa("A janela pequena é para uma live só. Feche as outras e tente de novo.");
    }

    // ------------------------------------------------------------------ tela cheia

    /// <summary>Liga a tela cheia nesta live, ou sai se ela já está.</summary>
    internal void TelaCheia(string id)
    {
        if (Achar(id) == null) return;
        if (_dono.TelaCheia && _cheia == id && _dono.PalcoAVista) { SairDaCheiaPeloUsuario(); return; }
        // a tela cheia de outra coisa (o filme) sai antes: o app só alterna a da tela em que está
        if (_dono.TelaCheia && !_dono.NoPalco) _dono.AlternarTelaCheia();
        // fora de vista (outra tela, minimizado, bandeja), mesmo já em tela cheia: o palco volta primeiro
        if (!_dono.PalcoAVista && !_dono.MostrarPalco()) { Relayout(); Publicar(); return; }
        if (!_dono.TelaCheia)
        {
            // a janela muda de tamanho antes de o app se dizer em tela cheia: um Relayout no meio esqueceria a escolha
            _aplicando = true;
            try { _dono.AlternarTelaCheia(); }
            finally { _aplicando = false; }
            if (!_dono.TelaCheia) { Relayout(); Publicar(); return; } // a janela recusou: a pequena continua como estava
        }
        if (id == _pequena) VoltarDaPequena();
        _cheia = id;
        _uso.TelaCheia++;
        Relayout();
        MostrarFaixa(id);
        Publicar();
    }

    void SairDaCheiaPeloUsuario()
    {
        if (_dono.TelaCheia) _dono.AlternarTelaCheia();
        EsquecerCheia();
        Relayout();
        Publicar();
    }

    void SairDaCheia()
    {
        if (_cheia == null) return;
        if (_dono.TelaCheia) _dono.AlternarTelaCheia();
        EsquecerCheia();
    }

    /// <summary>A tela cheia acabou (botão, Esc, F11, troca de tela): a faixa sai e o cursor volta.</summary>
    void EsquecerCheia()
    {
        _dono.FecharEmotes();
        _cheia = null;
        _faixaCheia?.Esconder();
        _host.Cursor = Cursors.Default;
    }

    // ------------------------------------------------------------------ faixa solta

    /// <summary>Catálogo de emotes novo: os botões de reagir das faixas se atualizam (spec 061).</summary>
    public void EmotesMudaram()
    {
        _faixaCheia?.EmotesMudaram();
        _faixaPequena?.EmotesMudaram();
    }

    FaixaDoPalco NovaFaixa(string papel)
    {
        var faixa = new FaixaDoPalco(papel, () => CriarModulo(() => this, papel), () => _dono.PxDaPagina, () => _dono.EscalaDaCasca);
        if (papel == "cheia") faixa.DevolveuOTeclado += _dono.FocarAPagina; // a janela pequena trata as teclas ela mesma (TeclaNaPequena)
        faixa.Apareceu += OrdenarFaixas; // a página pode ficar pronta depois de a janela do player já estar no lugar
        return faixa;
    }

    void MostrarFaixa(string id)
    {
        if (Achar(id) is not { } live) return;
        var video = NaTela(live, _dono.PalcoAVista);
        var faixa = id == _cheia ? _faixaCheia : id == _pequena ? _faixaPequena : null;
        if (id != _cheia && (id != _pequena || _janelaPequena == null)) return;
        bool estava = faixa?.Querida == true;
        faixa?.Mostrar(id == _cheia ? _dono.Janela : _janelaPequena!, video);
        if (!estava) faixa?.Atualizar();
        OrdenarFaixas();
        _host.Cursor = Cursors.Default;
        if (_janelaPequena != null) _janelaPequena.Cursor = Cursors.Default;
    }

    void Controles(string papel, bool visiveis)
    {
        if (visiveis) return; // quem traz de volta é o movimento do mouse
        (papel == "cheia" ? _faixaCheia : _faixaPequena)?.Esconder();
        if (papel == "cheia" && _cheia != null) _host.Cursor = _semCursor ??= CursorVazio();
    }

    static Cursor CursorVazio()
    {
        using var nada = new Bitmap(32, 32);
        return new Cursor(nada.GetHicon());
    }

    // ------------------------------------------------------------------ janela pequena

    void AlternarPeloAtalho()
    {
        var alvo = _lives.FirstOrDefault(l => l.Id == _pequena) ?? (_lives.Count == 1 ? _lives[0] : null);
        if (alvo == null) return; // com várias o palco manda no tamanho de cada uma
        var antes = GetForegroundWindow();
        try { Pequena(alvo.Id); }
        catch (RecusaDaPonte r) { _dono.Avisar(r.Frase); }
        PlayerHotkey.RestoreForeground(antes);
    }

    /// <summary>Leva a live para a janela pequena, ou a traz de volta.</summary>
    internal void Pequena(string id)
    {
        if (_pequena == id) { VoltarDaPequena(); Relayout(); Publicar(); return; }
        ConferirPequena(id);
        var live = Exigir(id);
        SairDaCheia();
        bool seguida = JanelaPropria(live);
        var janela = new JanelaPequenaDoPalco(seguida) { Proporcao = () => live.Viewer.VideoAspect ?? 16d / 9 };
        var alvo = JanelaPequenaRegra.Alvo(live.Dados?.Memoria.Load(), Screen.AllScreens.Select(s => s.WorkingArea), Cursor.Position, _dono.Janela.DeviceDpi / 96.0, live.Viewer.VideoAspect);
        janela.Bounds = new Rectangle(alvo.X - janela.Padding.Left, alvo.Y - janela.Padding.Top, alvo.Width + janela.Padding.Horizontal, alvo.Height + janela.Padding.Vertical);
        janela.Voltar += () => { VoltarDaPequena(); Relayout(); Publicar(); };
        janela.Mexeu += () => { if (_janelaPequena == janela) { SeguirJanelas(_dono.PalcoAVista); SeguirReacoes(_dono.PalcoAVista); _faixaPequena?.Esconder(); } };
        janela.Tecla = tecla => TeclaNaPequena(id, tecla);
        _uso.JanelaPequena++;
        // só depois do Show: ele avisa Mexeu ainda criando a janela, e o ffplay ganhava dona pela metade, deixando a janela pequena fora do "sempre no topo" (atrás do jogo)
        janela.Show();
        _pequena = id;
        _janelaPequena = janela;
        // mesmo ainda abrindo: o mpv nasce dentro da peça, que já tem de estar na janela. A da prévia vai também (nunca hospeda o player): é ela que recebe o mouse sob o ffplay
        _host.MoverPara(id, janela.Conteudo);
        _faixaPequena = NovaFaixa("pequena");
        _faixaPequena.Aquecer(janela);
        Relayout();
        MostrarFaixa(id);
        Publicar();
    }

    /// <summary>As teclas da faixa, também com o foco na própria janela pequena.</summary>
    bool TeclaNaPequena(string id, Keys tecla)
    {
        if (Achar(id) is not { } live) return false;
        // voltar e tela cheia destroem a janela: saem do tratamento da tecla antes
        void Depois(Action fazer) => _dono.Janela.BeginInvoke(() => { if (!_descartado && _pequena == id) fazer(); });
        switch (tecla)
        {
            case Keys.Escape: Depois(() => Pequena(id)); return true;
            case Keys.F: Depois(() => TelaCheia(id)); return true;
            case Keys.R: Compor(id); return true;
            case Keys.M: Mudo(id); break;
            case Keys.Up or Keys.Right: if (!live.Viewer.IsPreview) RodaDoVolume.Aplicar(live.Viewer.Audio, 1); break;
            case Keys.Down or Keys.Left: if (!live.Viewer.IsPreview) RodaDoVolume.Aplicar(live.Viewer.Audio, -1); break;
            default: return false;
        }
        MostrarFaixa(id);
        return true;
    }

    /// <summary>Devolve o vídeo ao palco. Nunca encerra a live.</summary>
    void VoltarDaPequena()
    {
        if (_pequena is not { } id || _janelaPequena is not { } janela) return;
        _dono.FecharEmotes(); // o botão que o abriu vai sumir
        var live = Achar(id);
        JanelaPequenaRegra.Lembrar(live?.Dados?.Memoria, janela.VideoNaTela, Screen.AllScreens.Select(s => s.WorkingArea));
        _pequena = null;
        _janelaPequena = null;
        if (live != null) SoltarReacoes(live); // eram desta janela, que vai ser destruída
        _faixaPequena?.Dispose(); _faixaPequena = null;
        if (live != null && Seguida(live) && live.Viewer.Window.Handle != IntPtr.Zero)
        {
            live.Viewer.Window.SetOwner(_dono.Janela.Handle); // antes de a dona sumir: senão o Windows leva a janela junto
            live.Viewer.Window.SetTopMost(false, seguida: true);
            LogoAcima(live.Viewer.Window.Handle, _dono.Janela.Handle); // sair de TopMost a leva ao topo das comuns, por cima de outro programa
            live.DonoDaSeguida = _dono.Janela.Handle;
        }
        _host.Devolver(id);
        janela.Dispose();
    }

    // ------------------------------------------------------------------ a casca morreu (reserva)

    /// <summary>A casca morreu de vez com live aberta: o vídeo vai para a tela de sempre, numa grade simples, e nenhuma live reabre.</summary>
    public void Reservar(Control tela)
    {
        if (_descartado || _reserva == tela) return;
        VoltarDaPequena();
        SairDaCheia();
        _faixaCheia?.Dispose(); _faixaCheia = null;
        foreach (var live in _lives) SoltarReacoes(live);
        _reserva = tela;
        _uso.CascaCaiu = true;
        _layout = null;
        _dono.Casca.SizeChanged -= AoMudarOTamanho;
        tela.Controls.Add(_host);
        tela.SizeChanged += AoMudarOTamanho;
        Relayout();
        Log.Info("[palco] a interface nova saiu; as lives seguem na tela de sempre.");
    }

    IEnumerable<PecaNoPalco> Grade()
    {
        var celulas = TileLayout.Grid(_lives.Count, _host.ClientRectangle, new TileRules(8));
        for (int i = 0; i < _lives.Count && i < celulas.Count; i++)
        {
            var c = celulas[i];
            double p = _lives[i].Viewer.VideoAspect ?? TileLayout.Aspect;
            int largura = Math.Min(c.Width, (int)(c.Height * p)), altura = Math.Min(c.Height, (int)(largura / p));
            yield return new(_lives[i].Id, new Rectangle(c.X + (c.Width - largura) / 2, c.Y + (c.Height - altura) / 2, largura, altura), true);
        }
    }

    void GestoNaReserva(Live live, GestoDaPeca tipo)
    {
        if (tipo == GestoDaPeca.DuploClique) TelaCheia(live.Id);
        if (tipo != GestoDaPeca.Menu) return;
        var menu = new ContextMenuStrip();
        if (!live.Viewer.IsPreview)
        {
            menu.Items.Add(live.Viewer.Audio.Muted ? "Ligar o som" : "Mudo", null, (_, _) => live.Viewer.Audio.ToggleMuted());
            menu.Items.Add("Aumentar o volume", null, (_, _) => RodaDoVolume.Aplicar(live.Viewer.Audio, 2));
            menu.Items.Add("Baixar o volume", null, (_, _) => RodaDoVolume.Aplicar(live.Viewer.Audio, -2));
        }
        menu.Items.Add(_cheia == live.Id ? "Sair da tela cheia" : "Tela cheia", null, (_, _) => TelaCheia(live.Id));
        if (!live.Viewer.IsPreview) menu.Items.Add("Tentar consertar", null, (_, _) => live.Viewer.ConsertarAgora());
        if (!live.Viewer.IsPreview && live.Dados?.Denuncia?.Target() != null) menu.Items.Add("Denunciar", null, (_, _) => Denunciar(live.Id));
        menu.Items.Add(live.Viewer.IsPreview ? "Fechar a prévia" : "Parar de assistir", null, (_, _) => live.Viewer.Stop());
        menu.Closed += (_, _) => _dono.Janela.BeginInvoke(menu.Dispose);
        menu.Show(Cursor.Position);
    }

    // ------------------------------------------------------------------ o estado

    JsonObject Estado()
    {
        _imagens.Comecar();
        var lives = _lives.Select(Descrever).ToList();
        _imagens.Terminar();
        return PalcoDaPonte.Montar(new(lives, _cheia, _somSegueFoco, PlayerHotkey.Current, _gesto, AvisoDeAgora, _dono.MostrarReacoes, _dono.AnimarEmotes));
    }

    static JsonObject Vazio() => PalcoDaPonte.Montar(new([], null, false, null, null));

    /// <summary>O que o app vê de cada live agora (sandbox e testes).</summary>
    internal IReadOnlyList<LiveNoApp> Situacao() => _lives.Select(l =>
    {
        var d = Descrever(l);
        var quadros = l.Viewer.PlaybackSnapshot()["quadros_mostrados_s"] is JsonValue q && q.TryGetValue(out double fps) ? fps : (double?)null;
        return new LiveNoApp(l.Id, d.Nome, d.Estado.ToString(), l.Viewer.Hospedado, l.Visivel || l.Id == _pequena, NaTela(l, _dono.PalcoAVista),
            _cheia == l.Id, _pequena == l.Id, l.Viewer.VideoSeen, quadros, d.Volume, d.Mudo);
    }).ToList();

    string Foto(string quem, AvatarImage imagem)
    {
        string chave = "f" + CinemaDaPonte.Resumo($"{quem}|{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(imagem)}");
        _imagens.Anunciar(chave, () => ArteParaAPagina.DoAvatar(imagem));
        return chave;
    }

    LiveNoPalco Descrever(Live l)
    {
        var v = l.Viewer;
        var sobre = l.Dados?.Sobre() ?? (l.Legenda?.Invoke()?.Split(" · ")[0] ?? "", "", null);
        bool atrasada = DateTime.Now - l.Desde > EsperaDaImagem.Prazo && !v.ReabrindoPeloApp;
        var estado = v.VideoSeen && !v.Reopening ? EstadoDaPeca.Tocando : v.ConsertoAtivo ? EstadoDaPeca.Consertando : atrasada ? EstadoDaPeca.Falhou : EstadoDaPeca.Abrindo;
        var ultimo = v.UltimoConserto;
        string conserto = ConsertoNaTela.Frase(v.ConsertoAtivo, ultimo?.Resultado, ultimo?.DesdeMs ?? 0, v.HostNaBarra);
        string? frase = estado switch
        {
            EstadoDaPeca.Tocando => conserto == ConsertoNaTela.Dica ? null : conserto,
            EstadoDaPeca.Consertando => v.TextoDoConserto ?? ConsertoManual.MensagemConsertando,
            _ => v.IsPreparingDirect3D ? EsperaDaImagem.Direct3D : EsperaDaImagem.Frase(sobre.Nome, v.IsPreview, estado == EstadoDaPeca.Falhou),
        };
        var q = l.Qualidade;
        QualidadeNoPalco? qualidade = q.Estado switch
        {
            EstadoDoAviso.Alerta => new(NivelDaLive.Alerta, q.Frase),
            EstadoDoAviso.Ruim => new(NivelDaLive.Ruim, q.Frase),
            EstadoDoAviso.Normalizado => new(NivelDaLive.Normalizada, q.Frase),
            _ => null,
        };
        var quem = (l.Dados?.Quem() ?? []).Select(p => new PessoaNoPalco(p.Nick, p.Avatar is { } a ? Foto(p.Id.Length > 0 ? p.Id : p.Nick, a) : null)).ToList();
        return new(l.Id, sobre.Nome, sobre.Jogo, sobre.Desde, l.Avatar?.Invoke() is { } foto ? Foto(l.Id, foto) : null, v.IsPreview, estado, frase, qualidade,
            v.Audio.Percent, v.Audio.Muted, quem, v.VideoAspect ?? 16d / 9,
            !v.IsPreview && l.Dados?.Denuncia?.Target() != null, !v.IsPreview, l.Id == _pequena, l.Visual?.Invoke()?.Cor, l.Dados?.Qualidade(), PodeReagir(l), ReagirENovo(l), v.IsPreview && _dono.PodeCopiarLink);
    }

    // ------------------------------------------------------------------ denúncia

    internal void Denunciar(string id)
    {
        var live = Exigir(id);
        if (live.Viewer.IsPreview || live.Dados?.Denuncia is not { } gancho || gancho.Target() is not { } alvo) throw Recusa("Essa live não pode ser denunciada agora.");
        _dono.Janela.BeginInvoke(() => gancho.Open(alvo, () =>
        {
            // sem o vídeo desta live à vista, a tela mostra outra coisa: a denúncia vai sem imagem
            if (_descartado || !(live.Visivel || live.Id == _pequena)) return null;
            var janela = live.Viewer.Window.Handle;
            if (janela == IntPtr.Zero || !live.Viewer.Window.TryGetClientBounds(out var video)) return null;
            return DenunciaCaptura.Capturar(janela, video, () => { _faixaCheia?.Esconder(); _faixaPequena?.Esconder(); foreach (var l in _lives) SoltarReacoes(l); }, NosPontosDaDenuncia(id), () => CobertoPorOutraPeca(id, video));
        }));
    }

    /// <summary>Outra live desenhada acima desta (miniatura da Janelinha, janela pequena) cruza o vídeo, ou esta nem está à vista? A cópia da tela levaria a imagem de outra coisa.</summary>
    internal bool CobertoPorOutraPeca(string id, Rectangle video)
    {
        bool aVista = _dono.PalcoAVista;
        var deBaixo = _pedidas.Select(p => Achar(p.Id)).Where(l => l is { Visivel: true }).Select(l => (l!.Id, Onde: NaTela(l, aVista))).ToList();
        // a janela pequena é sempre no topo: fica acima de todas as peças do palco
        if (_pequena != null && _janelaPequena != null) deBaixo.Add((_pequena, _janelaPequena.Bounds));
        return DenunciaCaptura.CobertoPorPecaAcima(video, deBaixo, id);
    }

    /// <summary>
    /// O que, sob os pontos do vídeo, ainda é esta live (para o <see cref="DenunciaCaptura.VideoLivre"/>). Hospedada, a "mesma raiz" é o app inteiro: só vale a própria peça (ou filha dela).
    /// Em janela própria o mouse atravessa o player e o <c>WindowFromPoint</c> devolve a peça embaixo: vale ela, com o player acima da dona (abaixo dela, a tela mostra o app).
    /// </summary>
    internal Func<IntPtr, bool>? NosPontosDaDenuncia(string id)
    {
        if (Achar(id) is not { } live) return null;
        var janela = live.Viewer.Window.Handle;
        if (!Seguida(live)) return h => IsChild(janela, h);
        var dono = live.Id == _pequena && _janelaPequena != null ? _janelaPequena.Handle : _dono.Janela.Handle;
        return DenunciaCaptura.PecaSobASeguida(_host.Peca(id), () => Acima(janela, dono), IsChild);
    }

    /// <summary>Um dos botões do link na barra da prévia (spec 059). <paramref name="botao"/> é o retângulo dele, em px CSS da página do palco.</summary>
    internal void Link(string id, Rectangle botao, bool opcoes)
    {
        if (!Exigir(id).Viewer.IsPreview || !_dono.PodeCopiarLink) throw Recusa("O link só existe com a sua live no ar e pública.");
        double e = _dono.PxDaPagina;
        var ancora = _dono.Casca.RectangleToScreen(new((int)Math.Round(botao.X * e), (int)Math.Round(botao.Y * e), (int)Math.Round(botao.Width * e), (int)Math.Round(botao.Height * e)));
        _dono.Janela.BeginInvoke(() => { if (!_descartado) _dono.PedirLink(ancora, opcoes); }); // o menu não abre de dentro do evento do navegador
    }

    // ------------------------------------------------------------------ o módulo

    /// <summary>
    /// O módulo <c>palco</c>. O da casca é registrado uma vez e acha o palco de agora (nenhum = estado vazio); cada faixa solta tem o seu, com o papel dela.
    /// </summary>
    public static ModuloDaPonte CriarModulo(Func<PalcoWeb?> atual, string? papel = null)
    {
        PalcoWeb Palco() => atual() is { _descartado: false } p ? p : throw Recusa("Essa live já saiu do palco.");
        // o que mexe em janela ou encerra o player sai do evento do navegador antes
        static JsonObject Depois(PalcoWeb p, Action fazer)
        {
            p._dono.Janela.BeginInvoke(() =>
            {
                if (p._descartado) return;
                try { fazer(); }
                catch (RecusaDaPonte r) { p._dono.Avisar(r.Frase); }
            });
            return new JsonObject();
        }
        JsonObject ComId(LeitorDeDados d, Action<PalcoWeb, string> fazer)
        {
            var p = Palco();
            fazer(p, PalcoDaPonte.LerId(d, p.Vivas()));
            return new JsonObject();
        }

        return new ModuloDaPonte(PalcoDaPonte.Modulo, () => atual() is { _descartado: false } p ? p.Estado() : Vazio())
            .Acao("layout", d =>
            {
                atual()?.Pedir(d.Dados);
                return new JsonObject();
            })
            .Acao("volume", d =>
            {
                var p = Palco();
                var (id, valor) = PalcoDaPonte.LerVolume(d, p.Vivas());
                p.Volume(id, valor);
                return new JsonObject();
            })
            .Acao("mudo", d => ComId(d, (p, id) => p.Mudo(id)))
            .Acao("telaCheia", d => ComId(d, (p, id) => Depois(p, () => p.TelaCheia(id))))
            // a recusa vai na resposta, para a barra dizer o motivo
            .Acao("pequena", d => ComId(d, (p, id) => { p.ConferirPequena(id); Depois(p, () => p.Pequena(id)); }))
            .Acao("consertar", d => ComId(d, (p, id) => p.Consertar(id)))
            .Acao("copiarLink", d => ComId(d, (p, id) => p.Link(id, PalcoDaPonte.LerAncora(d), opcoes: false)))
            .Acao("opcoesDoLink", d => ComId(d, (p, id) => p.Link(id, PalcoDaPonte.LerAncora(d), opcoes: true)))
            .Acao("denunciar", d => ComId(d, (p, id) => p.Denunciar(id)))
            .Acao("parar", d => ComId(d, (p, id) => Depois(p, () => p.Parar(id))))
            .Acao("somSegueFoco", d => { bool ligado = d.Booleano("ligado"); Palco().SomSegueFoco(ligado); return new JsonObject(); })
            .Acao("reagir", d => ComId(d, (p, id) => p.Reagir(id, d.Texto("texto", 1000))))
            .AcaoAsync("emotes", async (d, encerrou) =>
            {
                var p = Palco();
                string id = PalcoDaPonte.LerId(d, p.Vivas());
                var ancora = PalcoDaPonte.LerAncora(d);
                await Task.Yield(); // nada de janela abrindo de dentro do evento do navegador
                return new JsonObject { ["emote"] = p._descartado ? null : await p.EscolherEmoteAsync(id, ancora, papel, encerrou) };
            }, PrazoDosEmotes)
            .Acao("compor", d => ComId(d, (p, id) => Depois(p, () => p.Compor(id))))
            .Acao("abriuReagir", d => ComId(d, (p, id) => p.Achar(id)?.Dados?.Reacoes?.AbriuOCampo()))
            .Acao("mostrarReacoes", d => { bool ligado = d.Booleano("ligado"); Palco()._dono.MostrarReacoes = ligado; return new JsonObject(); })
            .Acao("imagem", d =>
            {
                string chave = PalcoDaPonte.LerChaveDeImagem(d);
                return new JsonObject { ["imagem"] = Palco()._imagens.Obter(chave) };
            })
            .Acao("tecla", d =>
            {
                var p = Palco();
                var (id, _) = PalcoDaPonte.LerTecla(d, p.Vivas());
                return Depois(p, () =>
                {
                    if (p._dono.TelaCheia) p.SairDaCheiaPeloUsuario();
                    else if (p._pequena == id) p.Pequena(id);
                });
            })
            .Acao("controles", d =>
            {
                bool visiveis = d.Booleano("visiveis");
                return papel == null || atual() is not { _descartado: false } p ? new JsonObject() : Depois(p, () => p.Controles(papel, visiveis));
            });
    }

    /// <summary>Quem fecha o menu esquecido aberto é o app (<c>MainForm.EscolherEmoteAsync</c>), antes disto.</summary>
    static readonly TimeSpan PrazoDosEmotes = TimeSpan.FromMinutes(5);
    const int GwlExStyle = -20, TetoDeJanelas = 10_000;
    const long WsExTopMost = 0x8;
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsChild(IntPtr pai, IntPtr filho);
}

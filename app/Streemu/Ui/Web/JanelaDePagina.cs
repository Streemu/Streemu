using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Streemu.Net;
using Streemu.Util;

namespace Streemu.Ui.Web;

/// <summary>O que a pessoa mandou na caixa de denúncia da página.</summary>
internal sealed record PedidoDeDenuncia(CategoriaDenuncia Categoria, string? Texto, bool Anexar);

/// <summary>
/// Uma janela pequena e sem borda, com um navegador próprio, para o que precisa aparecer POR CIMA de qualquer coisa: os menus do app (a barra lateral é uma página estreita, menor que o menu),
/// a pergunta quando o palco nativo está à vista e a caixa de denúncia. É a mesma página do app (<see cref="RecursosWeb.PaginaDoMenu"/>) no mesmo ambiente da casca. Ela nasce escondida e fica
/// pronta (abrir custa só mostrar), é suspensa depois de fechar (sem custo parado) e o app é quem decide o que ela desenha: a página só mede e devolve a escolha.
/// <para>Uma coisa por vez: um menu aberto é trocado por qualquer outro pedido; com uma pergunta ou a denúncia abertas, um menu não abre (só traz a janela para a frente).</para>
/// </summary>
internal sealed class JanelaDePagina : Form
{
    static readonly TimeSpan EsperaDaPagina = TimeSpan.FromSeconds(10), EsperaDaMedida = TimeSpan.FromSeconds(2);
    const int ReabrirDepoisDeMs = 300;
    /// <summary>Quantas vezes seguidas a página pode não responder (sem medida ou sem ficar pronta) antes de a janela desistir na sessão: com o jogo a 100% de CPU uma falta só não quer dizer que o navegador morreu.</summary>
    const int FalhasParaDesistir = 3;

    enum Modo { Nada, Menu, Dialogo, Denuncia }

    readonly Panel _miolo = new() { Dock = DockStyle.Fill };
    readonly Func<double> _pxDaPagina;
    readonly Form _dono;
    readonly System.Windows.Forms.Timer _semMedida = new();
    CascaWeb? _casca;
    TaskCompletionSource<bool>? _preparo;
    bool _paginaPronta, _quemAtivaNaoImporta = true, _descartando;
    int _seq, _falhas;
    Modo _modo;
    (int Largura, int Altura) _medida;
    JsonObject _conteudo = MenuDaPonte.Vazio(0);

    // o menu aberto
    Func<IReadOnlyList<ItemDeMenu>>? _montar;
    Rectangle _ancora;
    LadoDoMenu _lado;
    Action? _aoFecharMenu, _menuSemPagina, _devolverFoco;
    bool _semDono;
    string _chaveDoMenu = "", _chaveFechada = "";
    long _fechadoEm;

    TaskCompletionSource<PedidoDeDenuncia?>? _denuncia;
    readonly Stopwatch _abrindo = new();

    /// <summary>Quanto a última abertura levou, do pedido à janela na tela (ms). Só os testes leem.</summary>
    internal double UltimaAberturaMs { get; private set; }

    /// <summary>Só o <c>--menu-web-check</c>: a janela abre fora da tela e sem tomar o foco (ninguém vê nem perde o teclado).</summary>
    internal bool ForaDaTelaParaTeste;

    /// <summary>Só o <c>--menu-web-check</c>: as medidas da página se perdem (como numa página travada).</summary>
    internal bool IgnorarMedidasParaTeste;

    /// <summary>Só o <c>--menu-web-check</c>: o prazo da medida (com o PC carregado pela bateria, 2 s estouram e o menu sairia pelo caminho de sempre).</summary>
    internal void EsperaDaMedidaParaTeste(int ms) => _semMedida.Interval = ms;

    /// <summary>A página parou de responder com a caixa de denúncia esperando: quem pediu abre a janela de sempre, para a denúncia não se perder.</summary>
    public bool DenunciaSemPagina { get; private set; }

    /// <summary>As perguntas quando a casca não está à vista, na mesma fila e protocolo de <see cref="DialogosDaCasca"/>.</summary>
    public DialogosDaCasca Dialogos { get; }

    public JanelaDePagina(Form dono, Func<double> pxDaPagina, Func<DialogoWeb, RespostaDoDialogo?> nativo, Action<string> avisoNativo)
    {
        _dono = dono;
        _pxDaPagina = pxDaPagina;
        AutoScaleMode = AutoScaleMode.None; // a medida vem da página, já em pixels CSS
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Text = UiBrand.Name; // o leitor de tela diz o nome do app
        BackColor = Theme.SurfaceRaised;
        Size = new Size(360, 240);
        Location = new Point(-32000, -32000);
        Controls.Add(_miolo);
        _semMedida.Interval = (int)EsperaDaMedida.TotalMilliseconds;
        _semMedida.Tick += (_, _) => AoNaoMedir();
        Dialogos = new DialogosDaCasca(() => Pronta, EmitirDialogo, nativo, avisoNativo, acao => { if (IsHandleCreated && !IsDisposed) BeginInvoke(acao); else acao(); })
        { Segurar = () => _modo == Modo.Denuncia }; // a pergunta espera a denúncia fechar: o texto escrito não se perde
        Theme.Changed += AoMudarTema;
    }

    public bool Pronta => _paginaPronta && _casca is { EmPe: true } && !IsDisposed;

    /// <summary>A casca desta janela desistiu (queda do navegador ou criação falha): não adianta tentar de novo.</summary>
    public bool Desistiu { get; private set; }

    /// <summary>Uma pergunta ou a denúncia estão abertas (um menu não pode tirá-las da tela).</summary>
    public bool Ocupada => _modo is Modo.Dialogo or Modo.Denuncia;

    protected override bool ShowWithoutActivation => _quemAtivaNaoImporta;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80; // WS_EX_TOOLWINDOW: fora do Alt+Tab
            cp.ClassStyle |= 0x20000; // CS_DROPSHADOW: a sombra curta dos menus do Windows
            return cp;
        }
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr janela, int atributo, ref int valor, int tamanho);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try { int redondo = 2; _ = DwmSetWindowAttribute(Handle, 33, ref redondo, sizeof(int)); } // cantos arredondados do Windows 11; no 10 não faz nada
        catch (Exception erro) when (erro is DllNotFoundException or EntryPointNotFoundException) { }
    }

    /// <summary>Catálogo novo ou imagem que chegou: o menu de emotes aberto se atualiza.</summary>
    public void EmotesMudaram() => _casca?.EmitirModuloMudou(EmotesDaPonte.Modulo);

    // ------------------------------------------------------------------ preparo

    /// <summary>Sobe o navegador uma vez, com a janela fora da tela, e espera a página dizer que está pronta. Falso = não deu (use o menu e o diálogo de sempre).</summary>
    public async Task<bool> PrepararAsync()
    {
        if (Desistiu || IsDisposed) return false;
        if (Pronta) return true;
        if (_preparo != null) return await _preparo.Task;
        var preparo = _preparo = new TaskCompletionSource<bool>();
        try
        {
            Show(_dono); // fora da tela e sem roubar o foco: o navegador precisa de uma janela de verdade para nascer
            var casca = _casca = new CascaWeb(_miolo, () => RecursosWeb.PaginaDoMenu(Theme.IsLight ? "claro" : "escuro"), () => UiScale.Factor(_dono),
                Theme.SurfaceRaised, estadoProprio: new EstadoDaCasca(), nomeAcessivel: "Menu do " + UiBrand.Name);
            casca.Ponte.Registrar(MenuDaPonte.Criar(Fonte()));
            casca.Ponte.Registrar(EmotesDaPonte.Criar(() => ReacoesNaTela.ImagensDosEmotes.Servico));
            casca.Ponte.ResponderDialogo = ResponderDialogo;
            casca.Ponte.DialogoAberto = id => Dialogos.Abriu(id);
            casca.CaiuParaWinForms += _ => { if (_casca == casca) Desistir(); };
            if (!await casca.IniciarAsync()) { if (_casca == casca) Desistir(); return await preparo.Task; }
            _ = EstourarPreparoAsync(preparo);
        }
        catch (Exception e)
        {
            Log.Info($"Interface web: a janela de menu não abriu ({e.GetType().Name}).");
            Desistir();
        }
        return await preparo.Task;
    }

    async Task EstourarPreparoAsync(TaskCompletionSource<bool> preparo)
    {
        if (await Task.WhenAny(preparo.Task, Task.Delay(EsperaDaPagina)) != preparo.Task && !IsDisposed)
        {
            Log.Info("Interface web: a janela de menu não ficou pronta em 10 s.");
            Falhou();
        }
    }

    /// <summary>A página não respondeu: descarta o navegador e sobe outro; só depois de <see cref="FalhasParaDesistir"/> faltas seguidas desiste na sessão.</summary>
    void Falhou()
    {
        if (Desistiu || IsDisposed) return;
        if (++_falhas >= FalhasParaDesistir) { Desistir(); return; }
        Soltar();
        Depois(() => _ = PrepararAsync());
    }

    void Desistir()
    {
        if (Desistiu) return;
        Desistiu = true;
        Soltar();
    }

    /// <summary>Solta o navegador e leva o que estava aberto para o jeito de sempre: o menu nativo, a janela de denúncia e o diálogo do Windows (a pergunta não vira "não").</summary>
    void Soltar()
    {
        var casca = _casca;
        var preparo = _preparo;
        var semPagina = _modo == Modo.Menu ? _menuSemPagina : null;
        DenunciaSemPagina = _denuncia != null;
        _paginaPronta = false;
        _preparo = null;
        switch (_modo)
        {
            case Modo.Menu: FecharMenu(); break;
            case Modo.Denuncia: TerminarDenuncia(null); break;
            default: Recolher(); break;
        }
        _casca = null;
        casca?.Dispose();
        Dialogos.PaginaPerdida();
        preparo?.TrySetResult(false);
        semPagina?.Invoke(); // o menu pedido ainda sai, do jeito de sempre
    }

    FonteDaJanela Fonte() => new(
        Estado: () => (JsonObject)_conteudo.DeepClone(),
        Pronta: () => Depois(() =>
        {
            if (_paginaPronta || _casca == null) return;
            _paginaPronta = true;
            if (_modo == Modo.Nada) Recolher();
            _preparo?.TrySetResult(true);
        }),
        Medido: (seq, largura, altura) => Depois(() => AoMedir(seq, largura, altura)),
        Escolher: (seq, item) => Depois(() => AoEscolher(seq, item)),
        Fechar: seq => Depois(() => { if (seq == _seq) FecharEDevolver(Cancelar); }),
        Enviar: (seq, categoria, texto, anexar) => Depois(() => AoEnviar(seq, categoria, texto, anexar)));

    /// <summary>Nada de janela mexendo de dentro do evento do navegador.</summary>
    void Depois(Action acao)
    {
        if (IsDisposed || !IsHandleCreated) return;
        BeginInvoke(() => { if (!IsDisposed) acao(); });
    }

    // ------------------------------------------------------------------ mostrar

    void Publicar(Modo modo, Func<int, JsonObject> conteudo)
    {
        _devolverFoco = null; // é do que está aberto agora
        _semDono = false;
        _modo = modo;
        _conteudo = conteudo(++_seq);
        if (_casca is not { } casca) return;
        casca.DefinirOlhando(true); // acorda a página antes de ela receber o conteúdo
        casca.EmitirModuloMudou(MenuDaPonte.Modulo);
    }

    /// <summary>
    /// Abre um menu ao lado de <paramref name="ancora"/> (tela). <paramref name="montar"/> é chamado agora e de novo na escolha, para o item valer pelo estado daquele momento.
    /// Falso se há pergunta ou denúncia aberta, ou o mesmo menu acabou de fechar pelo clique no próprio botão dele.
    /// </summary>
    public bool MostrarMenu(string chave, string? titulo, Func<IReadOnlyList<ItemDeMenu>> montar, Rectangle ancora, LadoDoMenu lado, Action aoFechar, Action semPagina) =>
        Abrir(chave, montar, ancora, lado, aoFechar, semPagina, (seq, itens) => MenuDaPonte.DeMenu(seq, titulo, itens));

    /// <summary>
    /// O menu de emotes, acima do botão da barra de uma live. Nasce sem dona e por cima de tudo: em tela cheia e na janela pequena o vídeo e a faixa também são "sempre por cima", e com dona
    /// ele puxaria a janela principal para a frente do jogo. <paramref name="devolverFoco"/>: quem recebe o teclado de volta (a página da barra que o abriu).
    /// </summary>
    public bool MostrarEmotes(string chave, Func<IReadOnlyList<ItemDeMenu>> montar, bool animar, Rectangle ancora, Action devolverFoco, Action aoFechar, Action semPagina, IReadOnlyList<string>? grupos = null)
    {
        if (!Abrir(chave, montar, ancora, LadoDoMenu.Acima, aoFechar, semPagina, (seq, _) => MenuDaPonte.DeEmotes(seq, animar, grupos))) return false;
        _devolverFoco = devolverFoco;
        _semDono = true;
        return true;
    }

    /// <summary>A live do menu de emotes acabou ou trocou de lugar: ele fecha sem escolher.</summary>
    public void FecharEmotes()
    {
        if (_modo != Modo.Menu || !_semDono) return;
        if (Form.ActiveForm == this) FecharEDevolver(FecharMenu); else FecharMenu();
    }

    bool Abrir(string chave, Func<IReadOnlyList<ItemDeMenu>> montar, Rectangle ancora, LadoDoMenu lado, Action aoFechar, Action semPagina, Func<int, IReadOnlyList<ItemDeMenu>, JsonObject> conteudo)
    {
        if (!Pronta) return false;
        if (Ocupada) { TrazerParaFrente(); return false; }
        if (chave == _chaveFechada && Environment.TickCount64 - _fechadoEm < ReabrirDepoisDeMs) return false;
        if (_modo == Modo.Menu) FecharMenu();
        var itens = montar();
        _abrindo.Restart();
        _chaveDoMenu = chave; _montar = montar; _ancora = ancora; _lado = lado; _aoFecharMenu = aoFechar; _menuSemPagina = semPagina;
        TopMost = false;
        Publicar(Modo.Menu, seq => conteudo(seq, itens));
        _semMedida.Stop(); _semMedida.Start();
        return true;
    }

    bool EmitirDialogo(string tipo, JsonObject dados)
    {
        if (_casca is not { } casca) return false;
        if (tipo == DialogosDaCasca.EventoFechar)
        {
            bool saiu = casca.EmitirEvento(tipo, dados);
            int fechada = _seq; // o recolher é adiado: se nesse meio entrou outra coisa (denúncia, menu, pergunta), ele não é mais daqui
            if (_modo == Modo.Dialogo) Depois(() => { if (_seq == fechada && _modo == Modo.Dialogo) Recolher(); });
            return saiu;
        }
        if (tipo == DialogosDaCasca.EventoAbrir)
        {
            if (_modo == Modo.Menu) FecharMenu();
            TopMost = false;
            _abrindo.Restart();
            Publicar(Modo.Dialogo, MenuDaPonte.DeDialogo);
            _semMedida.Stop(); _semMedida.Start();
        }
        return casca.EmitirEvento(tipo, dados);
    }

    void ResponderDialogo(string id, string? botao, string? texto) => Depois(() =>
    {
        int antes = _seq;
        Dialogos.Responder(id, botao, texto); // resposta inválida também encerra a pergunta (vale como cancelar)
        Depois(() => { if (_seq == antes && _modo == Modo.Dialogo && !Dialogos.Perguntando) { Recolher(); DevolverFoco(); } }); // sem outra pergunta na fila
    });

    /// <summary>A caixa de denúncia, por cima de tudo. Nulo = cancelou. Ao devolver, a janela já está escondida (ela não pode sair na imagem da tela).</summary>
    public Task<PedidoDeDenuncia?> PedirDenunciaAsync(string apelido, bool podeCapturar)
    {
        DenunciaSemPagina = false;
        if (!Pronta) return Task.FromResult<PedidoDeDenuncia?>(null);
        if (_modo == Modo.Denuncia) { TrazerParaFrente(); return Task.FromResult<PedidoDeDenuncia?>(null); }
        if (_modo == Modo.Dialogo) Dialogos.CancelarTudo();
        if (_modo == Modo.Menu) FecharMenu();
        _denuncia = new TaskCompletionSource<PedidoDeDenuncia?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tarefa = _denuncia.Task;
        TopMost = true; // a barra do player é "sempre por cima" em tela cheia
        _abrindo.Restart();
        Publicar(Modo.Denuncia, seq => MenuDaPonte.DeDenuncia(seq, apelido, podeCapturar));
        _semMedida.Stop(); _semMedida.Start();
        return tarefa;
    }

    void AoNaoMedir()
    {
        _semMedida.Stop();
        if (Visible && Location.X > -30000) return;
        Log.Info("Interface web: a página do menu não disse o tamanho; subo outra.");
        Falhou();
    }

    void AoMedir(int seq, int largura, int altura)
    {
        if (IgnorarMedidasParaTeste || seq != _seq || _modo == Modo.Nada) return;
        _semMedida.Stop();
        _falhas = 0;
        _medida = (largura, altura);
        double f = _pxDaPagina();
        var tamanho = new Size((int)Math.Ceiling(largura * f), (int)Math.Ceiling(altura * f));
        bool donoAVista = _dono.Visible && _dono.WindowState != FormWindowState.Minimized; // minimizado o "centro do dono" cairia fora da tela
        var area = Screen.FromRectangle(_modo == Modo.Menu ? _ancora : donoAVista ? _dono.Bounds : Screen.PrimaryScreen!.WorkingArea).WorkingArea;
        tamanho = new Size(Math.Min(tamanho.Width, area.Width), Math.Min(tamanho.Height, area.Height)); // mais alto que a tela: a página rola
        Point canto;
        if (_modo == Modo.Menu) canto = MenuDaPonte.Posicionar(_ancora, tamanho, area, _lado);
        else
        {
            var centro = donoAVista ? _dono.Bounds : area;
            canto = MenuDaPonte.Dentro(new Point(centro.Left + (centro.Width - tamanho.Width) / 2, centro.Top + (centro.Height - tamanho.Height) / 2), tamanho, area);
        }
        bool primeira = !(Visible && Location.X > -30000);
        if (ForaDaTelaParaTeste) canto = new Point(-32000, -32000);
        Bounds = new Rectangle(canto, tamanho);
        if (!primeira) return; // a pergunta cresceu ou o submenu abriu: só o tamanho muda
        _quemAtivaNaoImporta = ForaDaTelaParaTeste;
        if (_semDono) { Owner = null; TopMost = true; if (!Visible) Show(); }
        else if (!Visible) Show(_dono);
        if (!ForaDaTelaParaTeste) { Activate(); _casca?.Focar(); }
        UltimaAberturaMs = _abrindo.Elapsed.TotalMilliseconds;
    }

    /// <summary>A escala do app ou o monitor mudou: o zoom da página segue (o mesmo fator que <see cref="AoMedir"/> usa) e a janela aberta se ajusta.</summary>
    public void AtualizarEscala()
    {
        _casca?.AtualizarEscala();
        if (_modo != Modo.Nada && Visible && _medida.Largura > 0) AoMedir(_seq, _medida.Largura, _medida.Altura);
    }

    /// <summary>
    /// Ao sair de -32000 para outro monitor o Windows manda WM_DPICHANGED com um retângulo sugerido, e o WinForms o aplicaria por cima do que <see cref="AoMedir"/> calculou. A janela se mede sozinha
    /// (<see cref="AutoScaleMode.None"/>): o sugerido é ignorado.
    /// </summary>
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        e.Cancel = true;
        base.OnDpiChanged(e);
    }

    public void TrazerParaFrente()
    {
        if (!Visible) return;
        Activate();
        _casca?.Focar();
    }

    // ------------------------------------------------------------------ escolher e fechar

    void AoEscolher(int seq, string item)
    {
        if (seq != _seq || _modo != Modo.Menu || _montar == null) return;
        var montar = _montar;
        FecharEDevolver(FecharMenu);
        MenuDaPonte.Achar(montar(), item)?.Fazer!(); // remontado: o que deixou de valer não faz nada
    }

    void AoEnviar(int seq, CategoriaDenuncia categoria, string? texto, bool anexar)
    {
        if (seq != _seq || _modo != Modo.Denuncia) return;
        TerminarDenuncia(new(categoria, texto, anexar));
        DevolverFoco();
    }

    void TerminarDenuncia(PedidoDeDenuncia? pedido)
    {
        var tarefa = _denuncia;
        _denuncia = null;
        Recolher(); // primeiro some da tela: a imagem, se pedida, é tirada depois
        tarefa?.TrySetResult(pedido);
        Dialogos.Retomar(); // depois do resultado: a captura (na continuação de quem pediu) entra na fila antes da pergunta que esperava
    }

    void FecharMenu()
    {
        if (_modo != Modo.Menu) return;
        var aoFechar = _aoFecharMenu;
        _aoFecharMenu = _menuSemPagina = null;
        _montar = null;
        _chaveFechada = _chaveDoMenu;
        _fechadoEm = Environment.TickCount64;
        Recolher();
        aoFechar?.Invoke();
    }

    /// <summary>Esc, clique fora ou a janela sendo descartada: o que estiver aberto vira "cancelou".</summary>
    public void Cancelar()
    {
        switch (_modo)
        {
            case Modo.Menu: FecharMenu(); break;
            case Modo.Denuncia: TerminarDenuncia(null); break;
            case Modo.Dialogo: Dialogos.CancelarTudo(); Recolher(); break;
        }
    }

    /// <summary>Esconde, limpa a página e a deixa suspender (sem custo parado).</summary>
    void Recolher()
    {
        _semMedida.Stop();
        var orfa = _denuncia; // nenhum caminho deixa a denúncia pendente para sempre
        _denuncia = null;
        _modo = Modo.Nada;
        _quemAtivaNaoImporta = true;
        if (Visible) Hide();
        Location = new Point(-32000, -32000);
        TopMost = false;
        if (_semDono) { _semDono = false; if (!_dono.IsDisposed) Owner = _dono; }
        if (_casca is { } casca)
        {
            _conteudo = MenuDaPonte.Vazio(++_seq);
            casca.EmitirModuloMudou(MenuDaPonte.Modulo);
            casca.DefinirOlhando(false);
        }
        orfa?.TrySetResult(null);
    }

    /// <summary>Fecha e devolve o teclado. O menu sem dona devolve antes de sumir: escondido com o teclado nele, o Windows o daria a outro programa.</summary>
    void FecharEDevolver(Action fechar)
    {
        if (_semDono) { DevolverFoco(); fechar(); }
        else { fechar(); DevolverFoco(); }
    }

    /// <summary>A janela fechou por uma ação da pessoa nela (não por clicar em outro programa): o foco volta ao app.</summary>
    void DevolverFoco()
    {
        if (ForaDaTelaParaTeste) return; // o teste não mexe no teclado de ninguém
        if (_devolverFoco is { } devolver) { _devolverFoco = null; devolver(); return; }
        if (!_dono.IsDisposed && _dono.Visible && _dono.WindowState != FormWindowState.Minimized) _dono.Activate();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (_modo == Modo.Menu && !_descartando) Depois(() => { if (_modo == Modo.Menu && Form.ActiveForm != this) FecharMenu(); });
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Cancelar(); return; } // Alt+F4 cancela; a janela fica para a próxima
        _descartando = true;
        base.OnFormClosing(e);
    }

    void AoMudarTema()
    {
        if (IsDisposed) return;
        BackColor = Theme.SurfaceRaised;
        _casca?.DefinirFundo(Theme.SurfaceRaised);
    }

    internal CascaWeb? Casca => _casca;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _descartando = true;
            Theme.Changed -= AoMudarTema;
            _denuncia?.TrySetResult(null);
            _denuncia = null;
            _preparo?.TrySetResult(false);
            _semMedida.Dispose();
            _casca?.Dispose();
            _casca = null;
        }
        base.Dispose(disposing);
    }
}

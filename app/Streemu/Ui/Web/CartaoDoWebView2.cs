using System.Diagnostics;
using Streemu.Telemetria;
using Streemu.Util;

namespace Streemu.Ui.Web;

internal enum EstadoDoCartao { Oferta, Trabalhando, Falhou, Reiniciando, Fechado }

internal enum Marca { Pendente, Atual, Feita, Falhou }

/// <summary>
/// As etapas que o cartão mostra enquanto instala (spec 053, 4.10), sem janela. Só vira feita a etapa que o código confirmou: o que vem antes da informada pelo instalador, e a última só quando
/// a detecção achou o runtime. A do pedido de administrador só existe no conserto e pode entrar no meio (4.14).
/// </summary>
internal sealed class EtapasDaInstalacao
{
    EtapaDaInstalacao? _atual;
    bool _conserto, _falhou, _concluida, _parada;

    public int? Porcento { get; private set; }
    public bool Comecou => _atual != null;
    /// <summary>A etapa em andamento; nulo antes da primeira, depois da falha e no fim.</summary>
    public EtapaDaInstalacao? Atual => _falhou || _concluida || _parada ? null : _atual;
    /// <summary>O que está rodando de verdade, só enquanto há um pedido ou um instalador.</summary>
    public string? Comando => Atual is EtapaDaInstalacao.PedindoPermissao or EtapaDaInstalacao.Instalando ? ConviteInterfaceNova.Comando : null;

    /// <param name="conserto">O registro já diz que vai pedir administrador: a etapa aparece desde o começo.</param>
    public void Recomecar(bool conserto) => (_atual, Porcento, _conserto, _falhou, _concluida, _parada) = (null, null, conserto, false, false, false);

    public void Andar(AndamentoDaInstalacao a)
    {
        if (_falhou || _concluida || _parada) return;
        if (a.Etapa == EtapaDaInstalacao.PedindoPermissao) _conserto = true;
        else if (a.Etapa >= EtapaDaInstalacao.Instalando) _conserto = a.Conserto;
        (_atual, Porcento) = (a.Etapa, a.Porcento);
    }

    /// <param name="resultado">Como o instalador falhou. Com o processo já fora (conferindo), só <c>runtime_ausente</c> saiu bem: nos demais quem falhou foi instalar.</param>
    public void Falhar(ResultadoDaInstalacao? resultado = null)
    {
        if (_concluida) return;
        // o WebView2 está no PC (ou o pedido não chegou a ser feito): nenhuma etapa falhou, o que rodou fica feito e o resto não precisou
        if (resultado == ResultadoDaInstalacao.NaoAbriu || resultado == ResultadoDaInstalacao.SemConserto && _atual == EtapaDaInstalacao.Conferindo)
        {
            if (_atual == EtapaDaInstalacao.Conferindo) _atual = EtapaDaInstalacao.PedindoPermissao; // a assinatura já tinha sido conferida
            _parada = true;
            return;
        }
        if (_atual == EtapaDaInstalacao.Verificando && resultado is not (null or ResultadoDaInstalacao.RuntimeAusente)) _atual = EtapaDaInstalacao.Instalando;
        _falhou = true;
    }
    public void Concluir() => _concluida = true;

    public IReadOnlyList<(EtapaDaInstalacao Etapa, Marca Marca)> Linhas => Enum.GetValues<EtapaDaInstalacao>()
        .Where(e => _conserto || e != EtapaDaInstalacao.PedindoPermissao)
        .Select(e => (e, _concluida || e < _atual ? Marca.Feita : e != _atual || _parada ? Marca.Pendente : _falhou ? Marca.Falhou : Marca.Atual))
        .ToArray();

    public static string Titulo(EtapaDaInstalacao etapa, Marca marca) => etapa switch
    {
        EtapaDaInstalacao.Baixando => ConviteInterfaceNova.EtapaBaixar,
        EtapaDaInstalacao.Conferindo => ConviteInterfaceNova.EtapaConferir,
        EtapaDaInstalacao.PedindoPermissao => marca == Marca.Atual ? ConviteInterfaceNova.CliqueEmSim : ConviteInterfaceNova.EtapaPermissao,
        EtapaDaInstalacao.Instalando => ConviteInterfaceNova.EtapaInstalar,
        _ => ConviteInterfaceNova.EtapaVerificar,
    };

    /// <summary>Para o leitor de tela: cada etapa com o estado. Sem porcentagem nem tempo, que mudariam o tempo todo.</summary>
    public string Descricao => string.Join(" ", Linhas.Select(l => $"{Titulo(l.Etapa, l.Marca)}: {l.Marca switch { Marca.Feita => "feito", Marca.Atual => "em andamento", Marca.Falhou => "falhou", _ => "pendente" }}."));
}

/// <summary>
/// A regra do cartão de instalar o WebView2 (spec 053, 4.10), sem janela: os estados, o que é recusa, o que se grava e quando o aceite é gravado (só com o runtime presente e o app parado).
/// Quem desenha é o <see cref="CartaoDoWebView2"/>.
/// </summary>
/// <param name="gravarEReiniciar">Grava o aceite na conta e pede o reinício; devolve o texto de erro, ou nulo.</param>
/// <param name="parado">App sem live, filme nem arquivo transferindo.</param>
/// <param name="recusar">O "Agora não" do cartão que o app ofereceu (<see cref="OrigemWebView2.Convite"/>): grava a recusa na conta, ou, para conta já liberada, só adia neste PC (spec 053, 4.13).</param>
/// <param name="conta">A conta entrada agora: o aceite só vale para a de quem clicou, e a instalação leva minutos.</param>
internal sealed class FluxoDoWebView2(InstaladorDoWebView2 instalador, OrigemWebView2 origem, Func<Task<string?>> gravarEReiniciar, Func<bool> parado, Action recusar,
    Action<AcaoWebView2, ResultadoDaInstalacao?, TimeSpan?> registrar, Func<string?>? conta = null)
{
    CancellationTokenSource? _cancelar;
    bool _aceitou;
    int _tentativa;

    public OrigemWebView2 Origem => origem;
    public InstaladorDoWebView2 Instalador => instalador;
    /// <summary>Os arquivos sumiram e o registro do PC diz que há runtime: o instalador vai pedir administrador (spec 053, 4.14).</summary>
    public bool VaiConsertar => (instalador.OrfaConhecida & ChaveDoWebView2.Maquina) != 0;
    /// <summary>Como a última tentativa falhou, quando foi o instalador que falhou.</summary>
    public ResultadoDaInstalacao? Falha { get; private set; }
    public EstadoDoCartao Estado { get; private set; } = EstadoDoCartao.Oferta;
    /// <summary>O texto do estado <see cref="EstadoDoCartao.Falhou"/>.</summary>
    public string Motivo { get; private set; } = "";
    /// <summary>A pessoa respondeu (ou desistiu no meio): o cartão não volta nesta sessão.</summary>
    public bool NaoVoltaNaSessao { get; private set; }
    /// <summary>A tentativa em curso (ou a última).</summary>
    public Task Trabalho { get; private set; } = Task.CompletedTask;

    public event Action? Mudou;
    public event Action<AndamentoDaInstalacao>? Andou;

    /// <summary>"Instalar e usar" e "Tentar de novo": os dois passam pela detecção, então vale para quem instalou pela página.</summary>
    public Task Instalar() => Estado is EstadoDoCartao.Oferta or EstadoDoCartao.Falhou ? Trabalho = FazerAsync() : Task.CompletedTask;

    async Task FazerAsync()
    {
        try
        {
            if (!parado()) { Fechar(pelaPessoa: false); return; }
            if (!_aceitou) { _aceitou = true; registrar(AcaoWebView2.Aceito, null, null); }
            var contaDoClique = conta?.Invoke();
            Falha = null;
            var cancelar = _cancelar = new CancellationTokenSource();
            var relogio = Stopwatch.StartNew();
            int tentativa = ++_tentativa;
            Ir(EstadoDoCartao.Trabalhando); // resposta imediata ao clique
            // o andamento é entregue depois: o que chegar atrasado, já em outro estado ou de outra tentativa, não muda nada
            var andamento = new Progress<AndamentoDaInstalacao>(a => { if (Estado == EstadoDoCartao.Trabalhando && tentativa == _tentativa) Andou?.Invoke(a); });
            var resultado = await instalador.InstalarAsync(andamento, cancelar.Token);
            if (Estado == EstadoDoCartao.Fechado || resultado == ResultadoDaInstalacao.Desistiu) return;
            if (resultado != ResultadoDaInstalacao.Instalado)
            {
                registrar(AcaoWebView2.Falhou, resultado, relogio.Elapsed);
                Falha = resultado;
                Falhar(ConviteInterfaceNova.MotivoDaInstalacao(resultado, instalador.FaltaDeEspaco));
                return;
            }
            registrar(AcaoWebView2.Instalado, null, relogio.Elapsed);
            if (!parado() || conta?.Invoke() != contaDoClique) { Fechar(pelaPessoa: false); return; } // a live começou ou a conta mudou enquanto instalava: não grava, e o convite volta depois
            Ir(EstadoDoCartao.Reiniciando);
            var erro = await gravarEReiniciar();
            if (Estado == EstadoDoCartao.Fechado) return;
            if (erro != null) { Falhar(erro); return; }
            NaoVoltaNaSessao = true;
            Ir(EstadoDoCartao.Fechado); // o reinício já está na fila
        }
        catch (Exception e)
        {
            Log.Info($"Interface nova: a instalação pelo cartão falhou ({e.GetType().Name}).");
            if (Estado != EstadoDoCartao.Fechado) Falhar(ConviteInterfaceNova.MotivoDaInstalacao(ResultadoDaInstalacao.InstaladorFalhou));
        }
    }

    /// <summary>Fecha o cartão. <paramref name="pelaPessoa"/> falso (live, filme, transferência, app saindo, troca pela opção) nunca grava nada.</summary>
    public void Fechar(bool pelaPessoa)
    {
        var antes = Estado;
        if (antes == EstadoDoCartao.Fechado) return;
        Estado = EstadoDoCartao.Fechado;
        if (antes == EstadoDoCartao.Trabalhando)
        {
            _cancelar?.Cancel(); // para de esperar; o instalador que já roda não é cortado
            registrar(AcaoWebView2.Cancelado, null, null);
            if (pelaPessoa) NaoVoltaNaSessao = true; // cancelar não é recusa
        }
        else if (antes is EstadoDoCartao.Oferta or EstadoDoCartao.Falhou && pelaPessoa)
        {
            NaoVoltaNaSessao = true;
            registrar(AcaoWebView2.Recusado, null, null);
            if (origem == OrigemWebView2.Convite) recusar();
        }
        Mudou?.Invoke();
    }

    void Falhar(string motivo) { Motivo = motivo; Ir(EstadoDoCartao.Falhou); }
    void Ir(EstadoDoCartao estado) { Estado = estado; Mudou?.Invoke(); }
}

/// <summary>
/// O cartão de quem está num PC sem o WebView2 (spec 053, 4.10): o mesmo visual do convite, sem roubar o foco de quem está digitando ou jogando e sem botão padrão (um Enter de outro lugar não
/// aceita por engano).
/// </summary>
internal sealed class CartaoDoWebView2 : Form
{
    readonly FluxoDoWebView2 _fluxo;
    readonly Label _texto;
    readonly FlowLayoutPanel _botoes;
    readonly ListaDeEtapas _etapas;
    readonly int _larguraBase;
    bool _consertoPrevisto;
    readonly Button _principal = new(), _cancelar = new(), _liberar = new(), _pagina = new(), _agoraNao = new();
    bool _fechou, _semGravar;

    protected override bool ShowWithoutActivation => true;

    public CartaoDoWebView2(FluxoDoWebView2 fluxo, int largura, Func<bool> appSaindo, Action abrirPagina, Action? liberarEspaco = null)
    {
        _fluxo = fluxo;
        Text = ConviteInterfaceNova.TituloSemRuntime;
        FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.Manual;
        MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(largura * 16 / 360); // na escala da tela, como a largura
        BackColor = Theme.Surface; ForeColor = Theme.Text;

        int borda = largura * 16 / 360;
        var layout = new FlowLayoutPanel { Location = new Point(borda, borda), FlowDirection = FlowDirection.TopDown, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
        _texto = new Label { AutoSize = true, MinimumSize = new Size(largura, 0), MaximumSize = new Size(largura, 0), Margin = new Padding(0, 0, 0, 12) };
        _etapas = new ListaDeEtapas { Width = largura, Margin = new Padding(0, 0, 0, 12), Visible = false };
        var botoes = _botoes = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, MaximumSize = new Size(largura, 0) };
        _larguraBase = largura;
        _cancelar.Text = ConviteInterfaceNova.Cancelar; _pagina.Text = ConviteInterfaceNova.AbrirPagina; _agoraNao.Text = ConviteInterfaceNova.Recusar;
        _liberar.Text = ConviteInterfaceNova.LiberarEspaco;
        foreach (var b in new[] { _principal, _cancelar, _liberar, _pagina, _agoraNao }) { b.AutoSize = true; Theme.StyleButton(b, b == _principal); }
        botoes.Controls.AddRange(new Control[] { _principal, _cancelar, _liberar, _pagina, _agoraNao });
        layout.Controls.AddRange(new Control[] { _etapas, _texto, botoes });
        Controls.Add(layout);
        Dimensionar();

        _principal.Click += (_, _) => _ = fluxo.Instalar();
        _cancelar.Click += (_, _) => Close();
        _agoraNao.Click += (_, _) => Close();
        _pagina.Click += (_, _) => abrirPagina();
        _liberar.Click += (_, _) => (liberarEspaco ?? AbrirLimpezaDoWindows)();
        fluxo.Mudou += Aplicar;
        fluxo.Andou += Andar;
        // no FormClosed, não no FormClosing: o X da janela principal avisa os cartões e depois desiste de fechar (vai para a bandeja), e o cartão ficaria na tela com o fluxo morto
        FormClosed += (_, e) =>
        {
            _fechou = true;
            fluxo.Fechar(!_semGravar && e.CloseReason == CloseReason.UserClosing && !appSaindo());
        };
        Aplicar();
    }

    /// <summary>Com o "Tamanho do texto" do Windows maior, a letra cresce e a escala da tela não: o cartão alarga até caber o maior título, sem passar da área útil.</summary>
    void Dimensionar()
    {
        int util = (Screen.PrimaryScreen?.WorkingArea.Width ?? int.MaxValue) - Padding.Horizontal * 2 - SystemInformation.FrameBorderSize.Width * 2;
        int largura = Math.Min(Math.Max(_larguraBase, ListaDeEtapas.LarguraDosTitulos(Font)), util);
        _texto.MaximumSize = Size.Empty; // o mínimo não pode passar do máximo enquanto muda
        _texto.MinimumSize = new Size(largura, 0);
        _texto.MaximumSize = new Size(largura, 0);
        _botoes.MaximumSize = new Size(largura, 0);
        _etapas.Width = largura;
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        if (_etapas != null) Dimensionar();
    }

    public OrigemWebView2 Origem => _fluxo.Origem;
    /// <summary>A pessoa já clicou em instalar e o cartão está no meio disso.</summary>
    public bool Trabalhando => _fluxo.Estado is EstadoDoCartao.Trabalhando or EstadoDoCartao.Reiniciando;

    /// <summary>A live (ou o filme, ou uma transferência) começou, o app vai sair ou a escolha veio por outro caminho: fecha sem gravar nada.</summary>
    public void FecharSemGravar()
    {
        _semGravar = true;
        _fluxo.Fechar(pelaPessoa: false);
        if (!_fechou && !IsDisposed) Close();
    }

    /// <summary>Abre a página oficial no navegador da pessoa. Falha não derruba nada: o texto do cartão já diz o motivo.</summary>
    public static void AbrirNoNavegador()
    {
        try { using var _ = Process.Start(new ProcessStartInfo(ConviteInterfaceNova.PaginaDaMicrosoft) { UseShellExecute = true }); }
        catch (Exception e) { Log.Info($"Interface nova: não abri a página da Microsoft ({e.GetType().Name})."); }
    }

    /// <summary>Abre o Armazenamento do Windows, onde a pessoa libera espaço. O app não apaga nada que não seja dele.</summary>
    public static void AbrirLimpezaDoWindows()
    {
        try { using var _ = Process.Start(new ProcessStartInfo(ConviteInterfaceNova.LimpezaDoWindows) { UseShellExecute = true }); }
        catch (Exception e) { Log.Info($"Interface nova: não abri o Armazenamento do Windows ({e.GetType().Name})."); }
    }

    void Aplicar()
    {
        if (IsDisposed) return;
        var estado = _fluxo.Estado;
        if (estado == EstadoDoCartao.Fechado) { if (!_fechou) { _semGravar = true; Close(); } return; }
        bool consertar = estado == EstadoDoCartao.Oferta && _fluxo.VaiConsertar;
        bool semEspaco = estado == EstadoDoCartao.Falhou && _fluxo.Falha == ResultadoDaInstalacao.SemEspaco;
        SuspendLayout();
        if (estado == EstadoDoCartao.Oferta) _consertoPrevisto = consertar;
        else if (estado == EstadoDoCartao.Trabalhando) _etapas.Etapas.Recomecar(_consertoPrevisto);
        else if (estado == EstadoDoCartao.Falhou) _etapas.Etapas.Falhar(_fluxo.Falha);
        else _etapas.Etapas.Concluir();
        bool comEtapas = estado == EstadoDoCartao.Trabalhando || (estado != EstadoDoCartao.Oferta && _etapas.Etapas.Comecou); // sem etapa nenhuma (faltou espaço antes de baixar), só o motivo
        if (comEtapas) _etapas.Visible = true;
        // o foco fica na lista, que não faz nada com Enter: escondido o botão focado (e ao voltar do pedido do Windows), o Windows o passaria para "Cancelar", e um Enter cancelaria
        if (estado == EstadoDoCartao.Trabalhando) ActiveControl = _etapas;
        else if (!comEtapas && ActiveControl == _etapas) ActiveControl = null;
        _etapas.Visible = comEtapas;
        _etapas.Atualizar(estado == EstadoDoCartao.Trabalhando);
        _texto.Text = estado switch
        {
            EstadoDoCartao.Oferta => consertar ? ConviteInterfaceNova.TextoDoConserto : ConviteInterfaceNova.TextoSemRuntime,
            EstadoDoCartao.Falhou => _fluxo.Motivo,
            EstadoDoCartao.Reiniciando => ConviteInterfaceNova.Reiniciando,
            _ => "",
        };
        _texto.Visible = estado != EstadoDoCartao.Trabalhando;
        _principal.Text = estado == EstadoDoCartao.Falhou ? ConviteInterfaceNova.TentarDeNovo : consertar ? ConviteInterfaceNova.ConsertarEInstalar : ConviteInterfaceNova.InstalarEUsar;
        _principal.Visible = estado is EstadoDoCartao.Oferta or EstadoDoCartao.Falhou;
        _cancelar.Visible = estado == EstadoDoCartao.Trabalhando;
        _liberar.Visible = semEspaco;
        _pagina.Visible = estado == EstadoDoCartao.Falhou && !semEspaco; // faltando espaço, a página não resolve
        _agoraNao.Visible = estado is EstadoDoCartao.Oferta or EstadoDoCartao.Falhou;
        ResumeLayout(true);
    }

    void Andar(AndamentoDaInstalacao andamento)
    {
        if (IsDisposed || _fluxo.Estado != EstadoDoCartao.Trabalhando) return;
        if (andamento.Etapa == EtapaDaInstalacao.PedindoPermissao) _consertoPrevisto = true; // o "Tentar de novo" já começa com a etapa
        _etapas.Andar(andamento);
    }

    /// <summary>O cartão muda de tamanho entre os estados: se está numa tela, não sai dela.</summary>
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (!Visible || !Screen.AllScreens.Any(s => s.Bounds.IntersectsWith(Bounds))) return;
        var area = Screen.FromControl(this).WorkingArea;
        var p = new Point(Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - Width)), Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - Height)));
        if (p != Location) Location = p;
    }
}

/// <summary>
/// As etapas na tela, desenhadas com as cores do tema. Instalando, a altura é sempre a mesma (cabem as cinco etapas e a linha do que está rodando). Só a etapa atual se mexe, e não com as animações do
/// Windows desligadas; o relógio só anda com a lista à vista.
/// </summary>
internal sealed class ListaDeEtapas : Control
{
    readonly System.Windows.Forms.Timer _relogio = new();
    Font? _negrito, _fonteDoComando;
    bool _instalando, _animar;
    long _desde;
    int _angulo;

    public EtapasDaInstalacao Etapas { get; } = new();
    public bool Animando => _relogio.Enabled;

    public ListaDeEtapas()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, true); // recebe o foco enquanto instala, mas o Tab segue para os botões
        TabStop = false;
        AccessibleRole = AccessibleRole.StaticText;
        _relogio.Tick += (_, _) =>
        {
            if (!Visible) { AjustarRelogio(); return; }
            if (FindForm()?.WindowState == FormWindowState.Minimized) return;
            if (_animar) _angulo = (_angulo + 18) % 360;
            Invalidate();
        };
    }

    Font Negrito => _negrito ??= new Font(Font, FontStyle.Bold);
    Font FonteDoComando => _fonteDoComando ??= UiTypography.CreateMono(Font.SizeInPoints - 1);
    int Linha => Negrito.Height * 3 / 2;
    int LinhaDoComando => FonteDoComando.Height + Negrito.Height / 4;
    int RespiroDoComando => Negrito.Height * 2 / 3; // sem ele a linha do comando parece parte da última etapa
    int Recuo => Negrito.Height * 3 / 2; // onde o texto começa, depois da marca

    /// <param name="instalando">Verdadeiro enquanto a instalação está em curso: a altura fica fixa.</param>
    public void Atualizar(bool instalando)
    {
        _instalando = instalando;
        _animar = UiMotion.Enabled;
        int altura = instalando ? Enum.GetValues<EtapaDaInstalacao>().Length * Linha + RespiroDoComando + LinhaDoComando : Etapas.Linhas.Count * Linha;
        if (Height != altura) Height = altura;
        Descrever();
    }

    public void Andar(AndamentoDaInstalacao andamento)
    {
        var antes = Etapas.Atual;
        Etapas.Andar(andamento);
        if (Etapas.Atual == EtapaDaInstalacao.Instalando && (antes != EtapaDaInstalacao.Instalando || andamento.JaRodando != null))
            _desde = Environment.TickCount64 - (long)(andamento.JaRodando?.TotalMilliseconds ?? 0); // esperando um instalador que já rodava, o tempo é o dele
        Descrever();
    }

    /// <summary>O tempo decorrido da instalação, como aparece na tela.</summary>
    internal string Tempo
    {
        get
        {
            var tempo = TimeSpan.FromMilliseconds(Environment.TickCount64 - _desde);
            return $"{(int)tempo.TotalMinutes}:{tempo.Seconds:00}";
        }
    }

    void Descrever()
    {
        string nome = Etapas.Descricao;
        AccessibleDescription = Etapas.Comando;
        if (AccessibleName != nome)
        {
            AccessibleName = nome;
            if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.NameChange, -1);
        }
        AjustarRelogio();
        Invalidate();
    }

    void AjustarRelogio()
    {
        var atual = Etapas.Atual;
        _relogio.Interval = _animar ? 50 : 500; // sem animação, só o tempo decorrido muda
        _relogio.Enabled = Visible && !IsDisposed && atual != null && (_animar || atual == EtapaDaInstalacao.Instalando);
    }

    /// <summary>A porcentagem do download ou o tempo de instalação, à direita da etapa atual.</summary>
    string Detalhe(EtapaDaInstalacao etapa, Marca marca)
    {
        if (marca != Marca.Atual) return "";
        if (etapa == EtapaDaInstalacao.Baixando) return $"{Math.Clamp(Etapas.Porcento ?? 0, 0, 100)}%";
        return etapa == EtapaDaInstalacao.Instalando ? Tempo : "";
    }

    /// <summary>A largura que os títulos pedem nesta letra, em andamento (negrito) e com o detalhe que podem ter ao lado.</summary>
    public static int LarguraDosTitulos(Font fonte)
    {
        using var negrito = new Font(fonte, FontStyle.Bold);
        return negrito.Height * 3 / 2 + Enum.GetValues<EtapaDaInstalacao>().Max(etapa =>
        {
            string detalhe = etapa == EtapaDaInstalacao.Baixando ? "100%" : etapa == EtapaDaInstalacao.Instalando ? "00:00" : "";
            int titulo = Math.Max(Medir(EtapasDaInstalacao.Titulo(etapa, Marca.Atual), negrito), Medir(EtapasDaInstalacao.Titulo(etapa, Marca.Pendente), negrito));
            return titulo + (detalhe.Length == 0 ? 0 : Medir(detalhe, fonte) + negrito.Height / 2);
        });
    }

    /// <summary>Cada texto desenhado com o que precisa e o que tem de largura: o teste confere que nenhum título sai cortado (a linha do comando pode ganhar reticências).</summary>
    internal IEnumerable<(string Texto, int Precisa, int Tem)> Medidas()
    {
        foreach (var (etapa, marca) in Etapas.Linhas)
        {
            string titulo = EtapasDaInstalacao.Titulo(etapa, marca), detalhe = Detalhe(etapa, marca);
            var fonte = marca == Marca.Atual ? Negrito : Font;
            yield return (titulo, Medir(titulo, fonte), Width - Recuo - LarguraDoDetalhe(detalhe));
        }
        if (Etapas.Comando is { } comando) yield return (comando, Medir(comando, FonteDoComando), Width - Recuo);
    }

    const TextFormatFlags Formato = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
    // medir é sem as reticências: com elas, o MeasureText devolve a largura do texto já cortado
    static int Medir(string texto, Font fonte) =>
        TextRenderer.MeasureText(texto, fonte, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
    int LarguraDoDetalhe(string detalhe) => detalhe.Length == 0 ? 0 : Medir(detalhe, Font) + Negrito.Height / 2;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Surface);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        int alturaDoTexto = Negrito.Height, linha = Linha;
        float d = alturaDoTexto * 0.85f, traco = Math.Max(1.5f, d / 8);
        var linhas = Etapas.Linhas;
        for (int i = 0; i < linhas.Count; i++)
        {
            var (etapa, marca) = linhas[i];
            float cx = d / 2 + traco, cy = i * linha + linha / 2f;
            var bola = new RectangleF(cx - d / 2, cy - d / 2, d, d);
            if (i + 1 < linhas.Count) // o fio até a próxima etapa
                using (var fio = new Pen(marca == Marca.Feita ? Theme.Ok : Theme.Border, traco)) g.DrawLine(fio, cx, cy + d / 2 + traco, cx, cy + linha - d / 2 - traco);
            if (marca is Marca.Feita or Marca.Falhou)
            {
                using var fundo = new SolidBrush(marca == Marca.Feita ? Theme.Ok : Theme.Error);
                g.FillEllipse(fundo, bola);
                using var sinal = new Pen(Theme.Surface, traco) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
                if (marca == Marca.Feita) g.DrawLines(sinal, [new PointF(cx - d * .23f, cy), new PointF(cx - d * .06f, cy + d * .17f), new PointF(cx + d * .24f, cy - d * .17f)]);
                else
                {
                    g.DrawLine(sinal, cx - d * .18f, cy - d * .18f, cx + d * .18f, cy + d * .18f);
                    g.DrawLine(sinal, cx + d * .18f, cy - d * .18f, cx - d * .18f, cy + d * .18f);
                }
            }
            else
            {
                using var aro = new Pen(marca == Marca.Atual && !_animar ? Theme.Accent : Theme.Border, traco);
                g.DrawEllipse(aro, bola);
                if (marca == Marca.Atual && _animar)
                {
                    using var arco = new Pen(Theme.Accent, traco) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
                    g.DrawArc(arco, bola, _angulo - 90, 110);
                }
                else if (marca == Marca.Atual)
                {
                    using var ponto = new SolidBrush(Theme.Accent);
                    g.FillEllipse(ponto, cx - d * .2f, cy - d * .2f, d * .4f, d * .4f);
                }
            }
            string detalhe = Detalhe(etapa, marca);
            var area = new Rectangle(Recuo, i * linha, Width - Recuo - LarguraDoDetalhe(detalhe), linha);
            TextRenderer.DrawText(g, EtapasDaInstalacao.Titulo(etapa, marca), marca == Marca.Atual ? Negrito : Font, area, marca == Marca.Pendente ? Theme.TextMuted : Theme.Text, Formato);
            if (detalhe.Length > 0) TextRenderer.DrawText(g, detalhe, Font, new Rectangle(0, i * linha, Width, linha), Theme.TextMuted, Formato | TextFormatFlags.Right);
        }
        if (_instalando && Etapas.Comando is { } comando) // ancorado embaixo: não anda quando uma etapa entra
            TextRenderer.DrawText(g, comando, FonteDoComando, new Rectangle(Recuo, Height - LinhaDoComando, Width - Recuo, LinhaDoComando), Theme.TextMuted, Formato);
    }

    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); AjustarRelogio(); } // escondendo a janela este aviso não chega: o relógio se para sozinho

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        _negrito?.Dispose();
        _negrito = null;
        _fonteDoComando?.Dispose();
        _fonteDoComando = null;
        Atualizar(_instalando);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _relogio.Dispose(); _negrito?.Dispose(); _fonteDoComando?.Dispose(); }
        base.Dispose(disposing);
    }
}

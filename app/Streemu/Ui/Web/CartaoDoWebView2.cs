using System.Diagnostics;
using Streemu.Telemetria;
using Streemu.Util;

namespace Streemu.Ui.Web;

internal enum EstadoDoCartao { Oferta, Trabalhando, Falhou, Reiniciando, Fechado }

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

    public OrigemWebView2 Origem => origem;
    public InstaladorDoWebView2 Instalador => instalador;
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
            var cancelar = _cancelar = new CancellationTokenSource();
            var relogio = Stopwatch.StartNew();
            Ir(EstadoDoCartao.Trabalhando); // resposta imediata ao clique
            var resultado = await instalador.InstalarAsync(new Progress<AndamentoDaInstalacao>(a => { if (Estado == EstadoDoCartao.Trabalhando) Andou?.Invoke(a); }), cancelar.Token);
            if (Estado == EstadoDoCartao.Fechado || resultado == ResultadoDaInstalacao.Desistiu) return;
            if (resultado != ResultadoDaInstalacao.Instalado)
            {
                registrar(AcaoWebView2.Falhou, resultado, relogio.Elapsed);
                Falhar(ConviteInterfaceNova.MotivoDaInstalacao(resultado));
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
    readonly BarraFina _barra;
    readonly Button _principal = new(), _cancelar = new(), _pagina = new(), _agoraNao = new();
    bool _fechou, _semGravar;

    protected override bool ShowWithoutActivation => true;

    public CartaoDoWebView2(FluxoDoWebView2 fluxo, int largura, Func<bool> appSaindo, Action abrirPagina)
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
        _barra = new BarraFina { Width = largura, Height = Math.Max(4, largura / 60), Margin = new Padding(0, 0, 0, 12) };
        var botoes = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, MaximumSize = new Size(largura, 0) };
        _cancelar.Text = ConviteInterfaceNova.Cancelar; _pagina.Text = ConviteInterfaceNova.AbrirPagina; _agoraNao.Text = ConviteInterfaceNova.Recusar;
        foreach (var b in new[] { _principal, _cancelar, _pagina, _agoraNao }) { b.AutoSize = true; Theme.StyleButton(b, b == _principal); }
        botoes.Controls.AddRange(new Control[] { _principal, _cancelar, _pagina, _agoraNao });
        layout.Controls.AddRange(new Control[] { _texto, _barra, botoes });
        Controls.Add(layout);

        _principal.Click += (_, _) => _ = fluxo.Instalar();
        _cancelar.Click += (_, _) => Close();
        _agoraNao.Click += (_, _) => Close();
        _pagina.Click += (_, _) => abrirPagina();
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

    void Aplicar()
    {
        if (IsDisposed) return;
        var estado = _fluxo.Estado;
        if (estado == EstadoDoCartao.Fechado) { if (!_fechou) { _semGravar = true; Close(); } return; }
        if (estado == EstadoDoCartao.Trabalhando) ActiveControl = null; // esconder o botão focado passaria o foco para "Cancelar", e um Enter segurado cancelaria
        SuspendLayout();
        _texto.Text = estado switch
        {
            EstadoDoCartao.Oferta => ConviteInterfaceNova.TextoSemRuntime,
            EstadoDoCartao.Trabalhando => ConviteInterfaceNova.Baixando,
            EstadoDoCartao.Falhou => _fluxo.Motivo,
            _ => ConviteInterfaceNova.Reiniciando,
        };
        _barra.Visible = estado == EstadoDoCartao.Trabalhando;
        _barra.Porcento = 0;
        _principal.Text = estado == EstadoDoCartao.Falhou ? ConviteInterfaceNova.TentarDeNovo : ConviteInterfaceNova.InstalarEUsar;
        _principal.Visible = estado is EstadoDoCartao.Oferta or EstadoDoCartao.Falhou;
        _cancelar.Visible = estado == EstadoDoCartao.Trabalhando;
        _pagina.Visible = estado == EstadoDoCartao.Falhou;
        _agoraNao.Visible = estado is EstadoDoCartao.Oferta or EstadoDoCartao.Falhou;
        ResumeLayout(true);
    }

    void Andar(AndamentoDaInstalacao andamento)
    {
        if (IsDisposed || _fluxo.Estado != EstadoDoCartao.Trabalhando) return;
        _texto.Text = andamento.Etapa switch
        {
            EtapaDaInstalacao.Baixando => ConviteInterfaceNova.Baixando,
            EtapaDaInstalacao.Conferindo => ConviteInterfaceNova.Conferindo,
            _ => ConviteInterfaceNova.Instalando,
        };
        _barra.Porcento = andamento.Etapa == EtapaDaInstalacao.Baixando ? Math.Clamp(andamento.Porcento ?? 0, 0, 100) : null; // conferir e instalar não têm porcentagem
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

/// <summary>A barra fina de andamento, nas cores do tema (a do Windows é verde e cinza). Sem porcentagem, um trecho passeia; o relógio só anda com ela à vista.</summary>
internal sealed class BarraFina : Control
{
    readonly System.Windows.Forms.Timer _relogio = new() { Interval = 50 };
    int? _porcento = 0;
    float _posicao;

    public BarraFina()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        AccessibleRole = AccessibleRole.ProgressBar;
        _relogio.Tick += (_, _) => { _posicao = (_posicao + 0.02f) % 1f; Invalidate(); };
    }

    /// <summary>0 a 100, ou nulo quando não dá para saber.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int? Porcento
    {
        get => _porcento;
        set { if (_porcento == value) return; _porcento = value; AjustarRelogio(); Invalidate(); }
    }

    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); AjustarRelogio(); }
    void AjustarRelogio() => _relogio.Enabled = _porcento == null && Visible && !IsDisposed;

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Theme.Neutral);
        using var cor = new SolidBrush(Theme.Accent);
        if (_porcento is { } p) { e.Graphics.FillRectangle(cor, 0, 0, Width * p / 100f, Height); return; }
        float trecho = Width * 0.3f;
        e.Graphics.FillRectangle(cor, _posicao * (Width + trecho) - trecho, 0, trecho, Height);
    }

    protected override void Dispose(bool disposing) { if (disposing) _relogio.Dispose(); base.Dispose(disposing); }
}

using Streemu.Ui.Web;
using Streemu.Util;
using B = Streemu.Ui.AjusteBlocos;

namespace Streemu;

/// <summary>
/// O convite da interface nova e a opção "Interface nova (beta)" de Sistema (spec 053, fatia 4; regras em <see cref="ConviteInterfaceNova"/>). A WinForms está congelada: o cartão é uma janelinha no molde
/// do convite da pesquisa (MainForm.Pesquisa.cs), mas que não ativa (não rouba o foco de quem está digitando ou jogando), e a opção é um interruptor de sempre num cartão de Sistema.
/// </summary>
public sealed partial class MainForm
{
    /// <summary>Janela que aparece sem ativar (como a <c>JanelaSemFoco</c> de TelaDoHistoricoDeEnvios.cs).</summary>
    sealed class CartaoSemFoco : Form { protected override bool ShowWithoutActivation => true; }

    Form? _conviteInterface;
    DateTime? _telaInicialDesde;
    bool _conviteInterfaceRespondido, _conviteInterfaceSaiuPelaLive, _interfaceNovaMudando, _interfaceNovaLivre = true;
    Control? _cartaoInterfaceNova;
    readonly CheckBox _interfaceNovaOpcao = new Ui.ToggleSwitch { Text = ConviteInterfaceNova.Opcao, AutoSize = true };
    readonly Label _interfaceNovaNota = B.Nota(ConviteInterfaceNova.OpcaoDica);

    EscolhaDaInterface EscolhaDaInterface() => new(
        nova => _conta is { TemConta: true } c ? c.DefinirInterfaceNovaAsync(nova) : Task.FromResult(new Net.ResultadoVisual(Net.FalhaDoVisual.Sessao, "Entre na sua conta para escolher a interface.")),
        FalhasDaCasca.Religar,
        () => BeginInvoke(() => { if (!IsDisposed && ReiniciarSemPacote() is { } motivo) AvisarInterfaceNova(motivo); })); // fora do evento que pediu (clique ou ponte da WebView2)

    bool AppParadoParaTrocar => Idle && !_updating;

    bool PodeConvidarInterfaceNova() => ConviteInterfaceNova.PodeConvidar(ChaveInterfaceWeb.InterfaceNova, Environment.GetEnvironmentVariable("STREEMU_UI"),
        AmbienteWeb.Disponivel(), FalhasDaCasca.PcDesistiu, AppParadoParaTrocar, ChaveInterfaceWeb.Ligada);

    /// <summary>Chamado a cada segundo pelo timer da telemetria: abre o cartão na hora certa, fecha sem escolher se a live começou e mantém a opção de Sistema em dia.</summary>
    void TalvezConvidarInterfaceNova()
    {
        if (Automated) return;
        bool parado = AppParadoParaTrocar;
        ChaveInterfaceWeb.DefinirParado(parado); // spec 053, 4.6: a casca aceita durante a live só liga quando ela acabar
        AtualizarOpcaoInterfaceNova();
        if (_conviteInterface != null)
        {
            if (!PodeConvidarInterfaceNova() && !_interfaceNovaMudando) { _conviteInterfaceSaiuPelaLive = true; _conviteInterface.Close(); } // 4.6: nunca durante a live; volta depois dela
            return;
        }
        // a espera recomeça quando a janela some ou durante a live: o cartão só aparece 4 s depois da tela parada à vista
        _telaInicialDesde = ConviteInterfaceNova.MarcoDaTelaInicial(_telaInicialDesde, Visible && WindowState != FormWindowState.Minimized && _convitePesquisa == null, parado, DateTime.Now);
        if (_telaInicialDesde is not { } desde) return;
        if (!ConviteInterfaceNova.Deve(ChaveInterfaceWeb.InterfaceNova, Environment.GetEnvironmentVariable("STREEMU_UI"), AmbienteWeb.Disponivel(), FalhasDaCasca.PcDesistiu,
                parado, DateTime.Now - desde, _conviteInterfaceRespondido, ChaveInterfaceWeb.Ligada)) return;
        MostrarConviteInterface();
    }

    void MostrarConviteInterface()
    {
        var f = new CartaoSemFoco
        {
            Text = ConviteInterfaceNova.Titulo, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.Manual,
            MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(16), BackColor = Theme.Surface, ForeColor = Theme.Text,
        };
        var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        var texto = new Label { Text = ConviteInterfaceNova.Texto, AutoSize = true, MaximumSize = new Size(UiScale.Dp(this, 360), 0), Margin = new Padding(0, 0, 0, 12) };
        layout.Controls.Add(texto);
        var botoes = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = true };
        var aceitar = new Button { Text = ConviteInterfaceNova.Aceitar, AutoSize = true };
        var agoraNao = new Button { Text = ConviteInterfaceNova.Recusar, AutoSize = true };
        Theme.StyleButton(aceitar, true); Theme.StyleButton(agoraNao, false);
        botoes.Controls.AddRange(new Control[] { aceitar, agoraNao });
        layout.Controls.Add(botoes);
        f.Controls.Add(layout);
        // sem AcceptButton: um Enter de quem digitava em outro lugar não pode aceitar por engano
        bool decidiu = false;
        _conviteInterfaceSaiuPelaLive = false;
        aceitar.Click += async (_, _) =>
        {
            try
            {
                aceitar.Enabled = agoraNao.Enabled = false;
                _interfaceNovaMudando = true;
                texto.Text = ConviteInterfaceNova.Reiniciando;
                string? erro;
                try { erro = await EscolhaDaInterface().Escolher(true, reiniciar: true); }
                finally { _interfaceNovaMudando = false; }
                if (f.IsDisposed) return;
                if (erro == null) { decidiu = true; _conviteInterfaceRespondido = true; f.Close(); return; } // o reinício já está na fila; se a live o recusar, a conta já aceitou e a próxima abertura vem na interface nova
                texto.Text = erro;
                aceitar.Enabled = agoraNao.Enabled = true;
            }
            catch (Exception e) { Log.Info($"Interface nova: o aceite do convite falhou ({e.GetType().Name})."); }
        };
        agoraNao.Click += (_, _) => f.Close();
        f.FormClosed += (_, e) =>
        {
            _conviteInterface = null;
            f.Dispose();
            // Só a pessoa fechando (X ou "Agora não") é recusa; o app fechando, a live ou a troca pelas Configurações não gravam nada
            if (_conviteInterfaceSaiuPelaLive || !ConviteInterfaceNova.FecharEhRecusa(e.CloseReason, _exiting, decidiu || _conviteInterfaceRespondido)) return;
            _conviteInterfaceRespondido = true;
            _ = EscolhaDaInterface().Escolher(false, reiniciar: false).ContinueWith(t => { if (t.IsFaulted || t.Result != null) Log.Info("Interface nova: o 'Agora não' não foi gravado."); }, TaskScheduler.Default);
        };
        _conviteInterface = f;
        // CenterParent não vale para Show: centra à mão sobre a janela principal, sem sair da tela, ANTES de mostrar (senão pisca no canto)
        var tam = f.GetPreferredSize(Size.Empty);
        f.Size = tam;
        var area = Screen.FromControl(this).WorkingArea;
        int x = Left + (Width - tam.Width) / 2, y = Top + (Height - tam.Height) / 2;
        f.Location = new Point(Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - tam.Width)), Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - tam.Height)));
        f.Show(this);
    }

    /// <summary>O cartão "Interface nova" de Sistema (spec 053, 3.4): liga, desliga e reinicia. Só aparece com WebView2 e conta convidada, que aceitou ou que já escolheu (<see cref="ConviteInterfaceNova.OpcaoVisivel"/>).</summary>
    Control CartaoDeInterfaceNova()
    {
        _cartaoInterfaceNova = B.Cartao(B.Legenda("Interface"), _interfaceNovaOpcao, _interfaceNovaNota);
        _cartaoInterfaceNova.Visible = false;
        AtualizarOpcaoInterfaceNova();
        _interfaceNovaOpcao.CheckedChanged += async (_, _) =>
        {
            if (_interfaceNovaSincronizando) return;
            try { await MudarInterfaceNova(_interfaceNovaOpcao.Checked); }
            catch (Exception e) { Log.Info($"Interface nova: a troca pela opção falhou ({e.GetType().Name})."); }
        };
        return _cartaoInterfaceNova;
    }

    bool _interfaceNovaSincronizando;

    /// <summary>Visível, ligada e bloqueada conforme a conta, o PC e a live. Barato: roda a cada segundo.</summary>
    void AtualizarOpcaoInterfaceNova()
    {
        bool livre = Updater.MotivoDeNaoReiniciar(!Idle, _updating) == null;
        if (livre != _interfaceNovaLivre)
        {
            _interfaceNovaLivre = livre;
            if (livre && _erroInterfaceNova is { } erro && (erro == Updater.MotivoOcupado || erro == Updater.MotivoAtualizando)) { _erroInterfaceNova = null; _interfaceNovaNotaDeErro = false; } // o erro era a live: acabou, sai
            NotificarConfigWeb(); // a página tira ou põe o bloqueio
        }
        if (_cartaoInterfaceNova == null) return;
        var conta = ChaveInterfaceWeb.InterfaceNova;
        bool visivel = ConviteInterfaceNova.OpcaoVisivel(conta, AmbienteWeb.Disponivel());
        if (_cartaoInterfaceNova.Visible != visivel) { _cartaoInterfaceNova.Visible = visivel; _settingsPage?.RelayoutPage(); }
        if (!visivel || _interfaceNovaMudando) return;
        if (_interfaceNovaOpcao.Enabled != livre) _interfaceNovaOpcao.Enabled = livre;
        string nota = _interfaceNovaNotaDeErro && _erroInterfaceNova != null ? _erroInterfaceNova : livre ? ConviteInterfaceNova.OpcaoDica : ConviteInterfaceNova.Bloqueada;
        if (_interfaceNovaNota.Text != nota) _interfaceNovaNota.Text = nota;
        bool ligada = ConviteInterfaceNova.OpcaoLigada(conta, FalhasDaCasca.PcDesistiu);
        if (_interfaceNovaOpcao.Checked != ligada) { _interfaceNovaSincronizando = true; _interfaceNovaOpcao.Checked = ligada; _interfaceNovaSincronizando = false; }
    }

    bool _interfaceNovaNotaDeErro;

    /// <summary>
    /// A regra única de ligar ou desligar pela opção (a da WinForms e a da casca, <c>config.definir</c> em MainForm.ConfigWeb.cs): bloqueada na live, grava na conta e reinicia. Erro vira texto curto
    /// na nota da opção e na página (<c>interfaceNovaErro</c>), sem janela. Escolher por aqui responde o convite: o cartão, se aberto, fecha sem gravar recusa.
    /// </summary>
    async Task MudarInterfaceNova(bool nova)
    {
        if (_interfaceNovaMudando) return;
        if (Updater.MotivoDeNaoReiniciar(!Idle, _updating) is { } motivo) { AvisarInterfaceNova(motivo); return; }
        _conviteInterfaceRespondido = true;
        _conviteInterface?.Close();
        _interfaceNovaMudando = true;
        _erroInterfaceNova = null;
        _interfaceNovaNotaDeErro = false;
        _interfaceNovaNota.Text = ConviteInterfaceNova.Reiniciando;
        string? erro;
        try { erro = await EscolhaDaInterface().Escolher(nova, reiniciar: true); }
        finally { _interfaceNovaMudando = false; }
        if (erro != null) AvisarInterfaceNova(erro);
    }

    string? _erroInterfaceNova;

    /// <summary>A troca não aconteceu: o texto aparece na opção (WinForms e casca) e o interruptor volta ao que a conta diz.</summary>
    void AvisarInterfaceNova(string texto)
    {
        Log.Info("Interface nova: a troca não aconteceu.");
        _erroInterfaceNova = texto;
        _interfaceNovaNota.Text = texto;
        _interfaceNovaNotaDeErro = true;
        AtualizarOpcaoInterfaceNova();
        NotificarConfigWeb();
    }
}

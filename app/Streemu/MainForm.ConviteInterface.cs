using Streemu.Arquivos;
using Streemu.Telemetria;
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

    EscolhaDaInterface EscolhaDaInterface(bool peloConvite, bool depoisDeInstalar = false)
    {
        bool jaTinhaEscolhido = ChaveInterfaceWeb.InterfaceNova.Escolheu; // lido antes de gravar: a resposta e a próxima leitura da conta mudam o valor
        return new(
        nova => _conta is { TemConta: true } c ? c.DefinirInterfaceNovaAsync(nova, peloConvite) : Task.FromResult(new Net.ResultadoVisual(Net.FalhaDoVisual.Sessao, "Entre na sua conta para escolher a interface.")),
        FalhasDaCasca.Religar,
        () => BeginInvoke(() => // fora do evento que pediu (clique ou ponte da WebView2)
        {
            if (IsDisposed) return;
            if (depoisDeInstalar && TransferindoArquivo) { AvisarInterfaceNova(ConviteInterfaceNova.AbreDepois); Notify(ConviteInterfaceNova.AbreDepois); return; } // o arquivo começou durante a gravação: reiniciar o cortaria
            if (ReiniciarSemPacote() is { } motivo) AvisarInterfaceNova(motivo);
        }),
        (nova, gravou) => CascaWeb.Telemetria?.Invoke(InterfaceNovaEventos.TipoEscolha, InterfaceNovaEventos.Escolha(nova, peloConvite, gravou, jaTinhaEscolhido)));
    }

    bool AppParadoParaTrocar => Idle && !_updating;

    /// <summary>Um arquivo já aceito: conectando, confirmando o relay ou transferindo. Oferta à espera de resposta não conta.</summary>
    bool TransferindoArquivo => _pedidosArquivo.Values.Any(p => p.Fase is FaseArquivo.Conectando or FaseArquivo.ConfirmandoRelay or FaseArquivo.Transferindo);

    /// <summary>A pessoa clicou em instalar e o cartão está no meio disso: a atualização automática espera, para não reabrir o app com o instalador rodando.</summary>
    bool InstalandoWebView2 => _conviteInterface is CartaoDoWebView2 { Trabalhando: true };

    /// <summary>Instalar o WebView2 termina em reinício: além de live e filme, um arquivo no meio da transferência também segura (spec 053, 4.10).</summary>
    bool ParadoParaInstalar => AppParadoParaTrocar && !TransferindoArquivo;

    /// <summary>O "parado" do convite: sem o WebView2 o cartão instala, e vale a regra da instalação. O cartão abre sozinho e aceitar reinicia o app: com um link da live em espera, ele viria por cima da pergunta e perderia o link.</summary>
    bool ParadoParaConvidar => !LinkDaLiveEmEspera && (AmbienteWeb.Disponivel() ? AppParadoParaTrocar : ParadoParaInstalar);

    bool PodeConvidarInterfaceNova() => ConviteInterfaceNova.PodeConvidar(ChaveInterfaceWeb.InterfaceNova, Environment.GetEnvironmentVariable("STREEMU_UI"),
        FalhasDaCasca.PcDesistiu, ParadoParaConvidar, ChaveInterfaceWeb.Ligada);

    RegistroWebView2? _registroWebView2;
    RegistroWebView2 RegistroDoWebView2 => _registroWebView2 ??= new((tipo, dados) => _teleSessao?.Evento(tipo, dados));
    InstaladorDoWebView2? _instaladorWebView2;
    volatile bool _relerWebView2; // a instalação acabou, ou o instalador que o app deixou de esperar terminou: perguntar ao PC de novo quando estiver parado

    /// <summary>Chamado a cada segundo pelo timer da telemetria: abre o cartão na hora certa, fecha sem escolher se a live começou e mantém a opção de Sistema em dia.</summary>
    void TalvezConvidarInterfaceNova()
    {
        if (Automated) return;
        bool parado = AppParadoParaTrocar;
        ChaveInterfaceWeb.DefinirParado(parado); // spec 053, 4.6: a casca aceita durante a live só liga quando ela acabar
        if (_relerWebView2 && ParadoParaInstalar) { _relerWebView2 = false; AmbienteWeb.Reler(); }
        AtualizarOpcaoInterfaceNova();
        if (_conviteInterface is CartaoDoWebView2 instalacao)
        {
            // 4.10: live, filme ou transferência no meio (mesmo baixando ou instalando) cancela e fecha sem gravar. Depois do clique a leitura da conta não fecha mais (sair ou trocar de conta zera o convite): o fluxo confere a conta antes de gravar
            if (!_interfaceNovaMudando && (!ParadoParaInstalar || (instalacao.Origem == OrigemWebView2.Convite && !instalacao.Trabalhando && !PodeConvidarInterfaceNova()))) instalacao.FecharSemGravar();
            return;
        }
        if (_conviteInterface != null)
        {
            if (!PodeConvidarInterfaceNova() && !_interfaceNovaMudando) { _conviteInterfaceSaiuPelaLive = true; _conviteInterface.Close(); } // 4.6: nunca durante a live; volta depois dela
            return;
        }
        // a espera recomeça quando a janela some ou durante a live: o cartão só aparece 4 s depois da tela parada à vista
        bool livre = ParadoParaConvidar;
        _telaInicialDesde = ConviteInterfaceNova.MarcoDaTelaInicial(_telaInicialDesde, Visible && WindowState != FormWindowState.Minimized && _convitePesquisa == null, livre, DateTime.Now);
        if (_telaInicialDesde is not { } desde) return;
        if (!ConviteInterfaceNova.Deve(ChaveInterfaceWeb.InterfaceNova, Environment.GetEnvironmentVariable("STREEMU_UI"), FalhasDaCasca.PcDesistiu,
                livre, DateTime.Now - desde, _conviteInterfaceRespondido, ChaveInterfaceWeb.Ligada)) return;
        MostrarConviteInterface();
    }

    void MostrarConviteInterface()
    {
        if (!AmbienteWeb.Disponivel()) { MostrarCartaoDoWebView2(OrigemWebView2.Convite); return; }
        var f = new CartaoSemFoco
        {
            Text = ConviteInterfaceNova.Titulo, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.Manual,
            MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(16), BackColor = Theme.Surface, ForeColor = Theme.Text,
        };
        var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        var texto = new Label { Text = ConviteInterfaceNova.TextoDoConvite(ChaveInterfaceWeb.InterfaceNova), AutoSize = true, MaximumSize = new Size(UiScale.Dp(this, 360), 0), Margin = new Padding(0, 0, 0, 12) };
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
                try { erro = await EscolhaDaInterface(peloConvite: true).Escolher(true, reiniciar: true); }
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
            GravarRecusaDaInterfaceNova();
        };
        _conviteInterface = f;
        MostrarSemFocoNoCentro(f);
    }

    void GravarRecusaDaInterfaceNova() =>
        _ = EscolhaDaInterface(peloConvite: true).Escolher(false, reiniciar: false).ContinueWith(t => { if (t.IsFaulted || t.Result != null) Log.Info("Interface nova: o 'Agora não' não foi gravado."); }, TaskScheduler.Default);

    /// <summary>O cartão de quem está sem o WebView2: instala e só então grava o aceite (spec 053, 4.10).</summary>
    void MostrarCartaoDoWebView2(OrigemWebView2 origem)
    {
        var instalador = _instaladorWebView2 ??= InstaladorDoWebView2.DeVerdade(); // um por sessão: se o anterior ainda roda, o cartão novo espera por ele
        var fluxo = new FluxoDoWebView2(instalador, origem, () => GravarEReiniciarDepoisDeInstalar(origem), () => ParadoParaInstalar, GravarRecusaDaInterfaceNova,
            (acao, motivo, duracao) => RegistroDoWebView2.Registrar(acao, origem, motivo, duracao), () => _conta?.ContaId);
        var f = new CartaoDoWebView2(fluxo, UiScale.Dp(this, 360), () => _exiting, CartaoDoWebView2.AbrirNoNavegador);
        f.FormClosed += (_, _) =>
        {
            _conviteInterface = null;
            if (fluxo.NaoVoltaNaSessao) _conviteInterfaceRespondido = true;
            // o instalador que continua rodando não é cortado; quando ele sair, o runtime é relido uma vez
            _ = fluxo.Trabalho.ContinueWith(_ => (instalador.EmExecucao ?? Task.CompletedTask).ContinueWith(_ => _relerWebView2 = true, TaskScheduler.Default), TaskScheduler.Default);
            f.Dispose();
        };
        _conviteInterface = f;
        MostrarSemFocoNoCentro(f);
        RegistroDoWebView2.Registrar(AcaoWebView2.Oferecido, origem);
    }

    async Task<string?> GravarEReiniciarDepoisDeInstalar(OrigemWebView2 origem)
    {
        _interfaceNovaMudando = true;
        try { return await EscolhaDaInterface(origem == OrigemWebView2.Convite, depoisDeInstalar: true).Escolher(true, reiniciar: true); }
        finally { _interfaceNovaMudando = false; }
    }

    void MostrarSemFocoNoCentro(Form f)
    {
        // CenterParent não vale para Show: centra à mão sobre a janela principal, sem sair da tela, ANTES de mostrar (senão pisca no canto)
        var tam = f.GetPreferredSize(Size.Empty);
        f.Size = tam;
        var area = Screen.FromControl(this).WorkingArea;
        int x = Left + (Width - tam.Width) / 2, y = Top + (Height - tam.Height) / 2;
        f.Location = new Point(Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - tam.Width)), Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - tam.Height)));
        f.Show(this);
    }

    /// <summary>O cartão "Interface nova" de Sistema (spec 053, 3.4): liga, desliga e reinicia. Só aparece para conta convidada, que aceitou ou que já escolheu (<see cref="ConviteInterfaceNova.OpcaoVisivel"/>); sem WebView2 fica desligada e abre o cartão que instala.</summary>
    Control CartaoDeInterfaceNova()
    {
        _cartaoInterfaceNova = B.Cartao(B.Legenda("Interface"), _interfaceNovaOpcao, _interfaceNovaNota, _interfaceNovaTentar);
        Theme.StyleButton(_interfaceNovaTentar, false);
        _interfaceNovaTentar.Click += (_, _) => TentarCascaDeNovo(); // MainForm.RecuperacaoWeb.cs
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
        if ((_erroInterfaceNova == ConviteInterfaceNova.BloqueadaPorArquivo || _erroInterfaceNova == ConviteInterfaceNova.AbreDepois) && !TransferindoArquivo) { _erroInterfaceNova = null; _interfaceNovaNotaDeErro = false; }
        if (_cartaoInterfaceNova == null) return;
        var conta = ChaveInterfaceWeb.InterfaceNova;
        bool visivel = ConviteInterfaceNova.OpcaoVisivel(conta);
        if (_cartaoInterfaceNova.Visible != visivel) { _cartaoInterfaceNova.Visible = visivel; _settingsPage?.RelayoutPage(); }
        if (!visivel || _interfaceNovaMudando) return;
        bool runtime = AmbienteWeb.Disponivel();
        bool arquivo = !runtime && TransferindoArquivo;
        if (_interfaceNovaOpcao.Enabled != (livre && !arquivo)) _interfaceNovaOpcao.Enabled = livre && !arquivo;
        // ligada na conta e não abriu nesta sessão: o interruptor segue ligado (é a escolha dela); a nota diz o que houve
        bool desistiu = FalhasDaCasca.PcDesistiu && conta.Aceita;
        bool falhou = !desistiu && conta.Aceita && !_cascaPaginaPronta && CascaWeb.Sessao.Fallback is { } f && f != MotivoDoFallbackWeb.RuntimeAusente;
        bool tentar = falhou && TentativasDaCasca.SeTenta(CascaWeb.Sessao.Fallback);
        if (_interfaceNovaTentarNaTela != tentar) { _interfaceNovaTentarNaTela = _interfaceNovaTentar.Visible = tentar; _settingsPage?.RelayoutPage(); } // Visible lido do controle responde falso com a página fora de vista
        if (tentar)
        {
            bool abrindo = _cascaEmProva != null;
            _interfaceNovaTentar.Text = abrindo ? AvisoDaCasca.Abrindo : AvisoDaCasca.Botao;
            _interfaceNovaTentar.Enabled = !abrindo && AppParadoParaRecuperar;
        }
        string nota = _interfaceNovaNotaDeErro && _erroInterfaceNova != null ? _erroInterfaceNova : !livre ? ConviteInterfaceNova.Bloqueada
            : arquivo ? ConviteInterfaceNova.BloqueadaPorArquivo : desistiu && runtime ? AvisoDaCasca.NotaPcDesistiu : falhou ? AvisoDaCasca.Nota(CascaWeb.Sessao.Fallback!.Value)
            : runtime ? ConviteInterfaceNova.OpcaoDica : ConviteInterfaceNova.OpcaoDicaSemRuntime;
        if (_interfaceNovaNota.Text != nota) _interfaceNovaNota.Text = nota;
        bool ligada = runtime && ConviteInterfaceNova.OpcaoLigada(conta, FalhasDaCasca.PcDesistiu);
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
        bool instalar = nova && !AmbienteWeb.Disponivel(); // sem o runtime, ligar abre o cartão que instala: nada é gravado agora
        if (instalar && TransferindoArquivo) { AvisarInterfaceNova(ConviteInterfaceNova.BloqueadaPorArquivo); return; }
        if (instalar && (InstalandoWebView2 || _conviteInterface is CartaoDoWebView2 { Origem: OrigemWebView2.Sistema })) { AtualizarOpcaoInterfaceNova(); return; } // o cartão aberto já faz isso
        _conviteInterfaceRespondido = true;
        if (_conviteInterface is CartaoDoWebView2 aberto) aberto.FecharSemGravar(); // Close() contaria como a pessoa recusando
        else _conviteInterface?.Close();
        if (instalar)
        {
            _erroInterfaceNova = null;
            _interfaceNovaNotaDeErro = false;
            MostrarCartaoDoWebView2(OrigemWebView2.Sistema);
            AtualizarOpcaoInterfaceNova(); // o interruptor volta para desligado
            return;
        }
        _interfaceNovaMudando = true;
        _erroInterfaceNova = null;
        _interfaceNovaNotaDeErro = false;
        _interfaceNovaNota.Text = ConviteInterfaceNova.Reiniciando;
        string? erro;
        try { erro = await EscolhaDaInterface(peloConvite: false).Escolher(nova, reiniciar: true); }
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

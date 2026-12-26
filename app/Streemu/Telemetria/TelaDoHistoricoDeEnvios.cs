using System.Diagnostics;
using System.Text;
using Streemu.Ui;
using Streemu.Util;
using B = Streemu.Ui.AjusteBlocos;

namespace Streemu.Telemetria;

/// <summary>
/// O aviso visível do gravador local (spec 018, seção 6.1, D37): em Ajustes > Diagnóstico, "Ver o que é enviado" (o que sobe no próximo envio e o que fica só no
/// PC, nos três estados), o histórico dos últimos 30 dias do que o gravador mandou, com "Ver o que foi" e "Apagar", e um ponto no botão Diagnóstico quando há
/// envio novo. Nada de pop-up, notificação ou som: a pessoa só vê quando abre a página. Depois do primeiro Apagar, uma pergunta única (nunca desliga o diagnóstico).
/// A lógica de quando a série sobe fica em <see cref="GravadorLocal"/>; aqui só a tela. O que é da janela chega pelas <see cref="Ligacoes"/>; o
/// <c>MainForm.HistoricoDiagnostico.cs</c> só faz a ligação. Não confundir com <see cref="HistoricoEnvios"/>, que guarda a lista no disco.
/// </summary>
public sealed class TelaDoHistoricoDeEnvios(TelaDoHistoricoDeEnvios.Ligacoes ligar)
{
    /// <summary>
    /// O que a tela precisa da janela. O envio, o gravador e a página de ajustes são funções (lidas na hora) porque a janela os cria e troca depois;
    /// <paramref name="Automated"/> também. <paramref name="Estado"/>, <paramref name="BotaoVer"/> e <paramref name="Dono"/> não mudam enquanto a janela vive.
    /// <paramref name="Encerrado"/> é o <c>IsDisposed</c> da janela; <paramref name="Dono"/> é a janela (dono das caixas de mensagem e régua da escala).
    /// </summary>
    public sealed record Ligacoes(
        AppState Estado,
        Func<SettingsView?> Ajustes,
        Button BotaoVer,
        Func<Envio?> Tele,
        Func<GravadorLocal?> Gravador,
        Action<bool> EnsinarAmigosAosPseudonimos,
        Action<bool> EnsinarNomesAoAnonimizador,
        Action<Action> Ui,
        Action<string> Notify,
        Func<bool> Automated,
        Func<bool> Encerrado,
        Form Dono,
        Action? AoMudarOInterruptor = null);

    readonly Ligacoes _ligar = ligar;
    readonly FlowLayoutPanel _histLista = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
    readonly Label _histVazio = B.Nota("Nada da série da live foi enviado nos últimos 30 dias.", alinhadaAoInterruptor: false);
    readonly CheckBox _teleSoMarcar = new Ui.ToggleSwitch { Text = "Só enviar a série da live quando eu marcar", AutoSize = true };
    bool _histMudando;
    int _histTick;
    string _histAssinatura = "\0";

    /// <summary>O cartão da página Diagnóstico com o histórico do que o gravador enviou.</summary>
    public Control CartaoHistoricoEnvios() => B.Cartao(
        B.Legenda("Séries da live enviadas"),
        B.Nota("A série segundo a segundo da live (quadros, sincronia) fica 7 dias só no seu PC. Ela só sobe se você marcar um problema, se o app tiver uma falha grave, se a live tiver um problema que dura vários minutos (inclusive imagem travando forte) ou se um amigo da mesma live marcar um problema. A série do player de quem assiste sobe junto com o diagnóstico normal. O que subiu aparece aqui por 30 dias; você pode ver o que foi e apagar do servidor.", alinhadaAoInterruptor: false),
        _histVazio, _histLista, _teleSoMarcar,
        B.Nota("Com isto ligado, só a sua marcação sobe a série da live (a do player também espera). O diagnóstico em si não desliga."));

    public void IniciarHistoricoEnvios()
    {
        _ligar.BotaoVer.Click += (_, _) => MostrarPrevia();
        _histMudando = true;
        _teleSoMarcar.Checked = _ligar.Estado.TelemetriaSoQuandoMarcar;
        _histMudando = false;
        _teleSoMarcar.CheckedChanged += (_, _) =>
        {
            if (_histMudando) return;
            GravarSoQuandoMarcar(_teleSoMarcar.Checked);
        };
        if (_ligar.Ajustes() is { } ajustes) ajustes.CategoryChanged += nome => { if (nome == "Diagnóstico") { AtualizarHistorico(marcarVistos: true); _ligar.Ajustes()?.SetBadge("Diagnóstico", false); } };
        AtualizarHistorico(marcarVistos: false);
    }

    /// <summary>O mesmo que mexer no interruptor "Só enviar a série da live quando eu marcar": a página web (<c>config.definir</c>, F9) chama aqui e o interruptor do WinForms acompanha, sem disparar o próprio caminho duas vezes. Devolve o valor que ficou.</summary>
    public bool AplicarSoQuandoMarcar(bool valor)
    {
        if (_ligar.Estado.TelemetriaSoQuandoMarcar == valor) return valor; // já está assim: nada a gravar, registrar nem avisar
        _histMudando = true;
        try { _teleSoMarcar.Checked = valor; } finally { _histMudando = false; }
        GravarSoQuandoMarcar(valor);
        return _ligar.Estado.TelemetriaSoQuandoMarcar;
    }

    void GravarSoQuandoMarcar(bool valor)
    {
        _ligar.Estado.TelemetriaSoQuandoMarcar = valor;
        if (!_ligar.Automated()) _ligar.Estado.Save();
        Log.Info(valor ? "A série da live só sobe quando a pessoa marca o problema." : "A série da live volta a subir também nas falhas graves, nos problemas que duram e nos pedidos de amigos.");
        _ligar.AoMudarOInterruptor?.Invoke(); // a página web (config.mudou e diag.mudou) acompanha
    }

    /// <summary>Roda a cada segundo com os Ajustes à vista: a cada 3 s atualiza o ponto do botão (ou a lista, se a pessoa já está na página).</summary>
    public void TickHistoricoEnvios()
    {
        if (_histTick++ % 3 != 0 || _ligar.Ajustes() is not { } ajustes) return;
        if (ajustes.SelectedCategory == "Diagnóstico") { AtualizarHistorico(marcarVistos: true); ajustes.SetBadge("Diagnóstico", false); }
        else ajustes.SetBadge("Diagnóstico", HistoricoEnvios.TemNovo());
    }

    static string Tamanho(long bytes) => bytes >= 1024 * 1024 ? $"{bytes / 1024.0 / 1024.0:0.#} MB" : bytes >= 1024 ? $"{bytes / 1024.0:0.#} KB" : $"{bytes} B";

    /// <summary>
    /// O motivo do envio na lista fechada da ponte (F9, <c>DiagnosticoDaPonte.Motivos</c>): o histórico antigo pode ter motivo vazio ou de uma versão que o app não conhece, que vira <c>outro</c>.
    /// </summary>
    public static string MotivoParaAPagina(string motivo) => motivo switch
    {
        nameof(Disparo.Marcacao) => "marcou",
        nameof(Disparo.FalhaGrave) => "falhaGrave",
        nameof(Disparo.ResumoComProblema) => "problemaNaLive",
        nameof(Disparo.Pedido) => "pedidoDeAmigo",
        _ => "outro", // inclusive Conserto: a lista fechada da ponte (F9) não ganhou valor novo; a página mostra "outro"
    };

    static string MotivoDoEnvio(string motivo) => motivo switch
    {
        nameof(Disparo.Marcacao) => "você marcou um problema",
        nameof(Disparo.FalhaGrave) => "falha grave do app",
        nameof(Disparo.ResumoComProblema) => "problema que durou na live",
        nameof(Disparo.Pedido) => "um amigo da live marcou um problema",
        nameof(Disparo.Conserto) => "você usou o botão de conserto",
        _ => "envio da série da live",
    };

    void AtualizarHistorico(bool marcarVistos)
    {
        var lista = HistoricoEnvios.Listar();
        string assinatura = string.Join("|", lista.Select(e => $"{e.Pacote}:{e.Bytes}"));
        bool temNovo = lista.Any(e => !e.Visto);
        if (assinatura != _histAssinatura)
        {
            _histAssinatura = assinatura;
            _histLista.SuspendLayout();
            foreach (Control c in _histLista.Controls.Cast<Control>().ToList()) { _histLista.Controls.Remove(c); c.Dispose(); }
            foreach (var e in lista)
            {
                var envio = e;
                string quando = DateTime.TryParse(e.Quando, null, System.Globalization.DateTimeStyles.RoundtripKind, out var q) ? q.ToLocalTime().ToString("dd/MM HH:mm") : e.Quando;
                string anonimo = e.Modo == nameof(ModoEnvio.Anonimo) ? " (anônimo)" : "";
                var texto = new Label
                {
                    Text = $"{(e.Visto ? "" : "Novo · ")}{quando} · {MotivoDoEnvio(e.Motivo)}{anonimo} · {e.Arquivos.Count} arquivo(s), {Tamanho(e.Bytes)}",
                    AutoSize = true, MaximumSize = new Size(560, 0), Margin = new Padding(0, 6, 0, 0),
                };
                var ver = new Button { Text = "Ver o que foi", AutoSize = true };
                var apagar = new Button { Text = "Apagar", AutoSize = true };
                Theme.StyleButton(ver, false); Theme.StyleButton(apagar, false);
                ver.Click += (_, _) => MostrarEnvio(envio);
                apagar.Click += (_, _) => ApagarEnvio(envio);
                _histLista.Controls.Add(texto);
                _histLista.Controls.Add(B.Botoes(ver, apagar));
            }
            _histLista.ResumeLayout();
            _histVazio.Visible = lista.Count == 0;
            _ligar.Ajustes()?.RelayoutPage();
        }
        if (marcarVistos && temNovo) HistoricoEnvios.MarcarVistos();
    }

    /// <summary>"Ver o que foi": o que o pacote levou, sem abrir o conteúdo (ele está nos arquivos da sessão, na pasta local, por 7 dias).</summary>
    void MostrarEnvio(EntradaEnvio e) => MostrarJanelaDeTexto("O que foi enviado", TextoDoEnvio(e), ("Abrir a pasta local", AbrirPastaDiagnostico));

    /// <summary>O texto de "Ver o que foi", o mesmo na janela e na casca web.</summary>
    public static string TextoDoEnvio(EntradaEnvio e)
    {
        string quando = DateTime.TryParse(e.Quando, null, System.Globalization.DateTimeStyles.RoundtripKind, out var q) ? q.ToLocalTime().ToString("dd/MM/yyyy HH:mm") : e.Quando;
        var t = new StringBuilder();
        t.AppendLine($"Enviado em {quando}.");
        t.AppendLine($"Motivo: {MotivoDoEnvio(e.Motivo)}.");
        t.AppendLine($"Estado do diagnóstico: {(e.Modo == nameof(ModoEnvio.Anonimo) ? "anônimo (sem o seu nome nem o dos amigos)" : "identificado")}.");
        t.AppendLine($"Arquivos: {string.Join(", ", e.Arquivos)} ({Tamanho(e.Bytes)} no total).");
        t.AppendLine();
        t.AppendLine("É a série segundo a segundo da live: quadros por segundo, atraso, sincronia de áudio e vídeo e o uso da placa. Não tem imagem, nem áudio, nem o texto do que você escreveu.");
        t.AppendLine("O conteúdo exato está nos arquivos da sessão, na pasta local do diagnóstico, até completarem 7 dias.");
        t.AppendLine();
        t.AppendLine("Apagar tira este envio do servidor; os outros envios e o resto do diagnóstico não mudam.");
        return t.ToString();
    }

    /// <summary>"Ver o que é enviado": o que sobe no próximo envio e o que fica só no PC, nos três estados.</summary>
    public void MostrarPrevia() => MostrarJanelaDeTexto("O que é enviado", TextoDaPrevia("em Ajustes > Diagnóstico"), ("Abrir a pasta local", AbrirPastaDiagnostico));

    /// <summary>O texto de "Ver o que é enviado". Só lê (tamanhos de arquivo e a lista de envios): pode rodar fora da thread da tela.</summary>
    public string TextoDaPrevia(string ondeFicaALista)
    {
        var t = new StringBuilder();
        var modo = _ligar.Tele()?.Modo ?? Envio.ModoDosAjustes(_ligar.Estado);
        t.AppendLine(modo switch
        {
            ModoEnvio.Completo => "Diagnóstico identificado: o que sobe leva o seu id de PC e de instalação, o seu nome no app e os amigos como amigo-N.",
            ModoEnvio.Anonimo => "Diagnóstico anônimo: o que sobe não leva o seu nome, o seu Discord nem o nome dos amigos (trocados por pessoa-N).",
            _ => "Diagnóstico desligado: nada abaixo sobe. Fica só no PC, para você ver. Se você marcar um problema, uma janela mostra o que iria e só envia se você apertar \"Enviar só isto\".",
        });
        t.AppendLine();
        if (_ligar.Tele() is not { } tele) t.AppendLine("O diagnóstico não ligou nesta abertura: nada sobe agora.");
        else
        {
            var itens = tele.Previa();
            var sobe = itens.Where(i => i.Sobe).ToList(); var fica = itens.Where(i => !i.Sobe).ToList();
            t.AppendLine("VAI SUBIR NO PRÓXIMO ENVIO");
            if (sobe.Count == 0) t.AppendLine("- nada além do que já subiu");
            foreach (var i in sobe) t.AppendLine($"- {i.Arquivo} ({Tamanho(i.Bytes)}): {i.Motivo}");
            t.AppendLine();
            t.AppendLine("FICA SÓ NO SEU PC");
            if (fica.Count == 0) t.AppendLine("- nada");
            foreach (var i in fica) t.AppendLine($"- {i.Arquivo} ({Tamanho(i.Bytes)}): {i.Motivo}");
        }
        t.AppendLine();
        var enviados = HistoricoEnvios.Listar();
        t.AppendLine($"JÁ ENVIADO (série da live, 30 dias): {enviados.Count} envio(s). A lista está {ondeFicaALista}, com \"Ver o que foi\" e \"Apagar\".");
        t.AppendLine();
        t.AppendLine("Só a camada essencial sobe sempre: contagem de uso e de falhas graves, sem guardar quem foi, e os minutos de uso da sua conta.");
        return t.ToString();
    }

    // ---------------------------------------------------------------- marcação com o diagnóstico Desligado (spec 018, seção 6)

    /// <summary>Janela que aparece sem tomar o foco (quem está jogando não perde o jogo); os botões funcionam ao clicar.</summary>
    sealed class JanelaSemFoco : Form { protected override bool ShowWithoutActivation => true; }

    Form? _janelaMarcacao;

    static string NomeDoArquivoParaAPessoa(string arquivo) => arquivo switch
    {
        SessaoLocal.Log => "o log do Streemu desta abertura",
        SessaoLocal.Eventos => "os eventos desta abertura (lives, falhas e a sua marcação)",
        _ when arquivo.StartsWith("quadros", StringComparison.Ordinal) => "a série por segundo da sua transmissão (quadros, espectadores e uso da placa)",
        _ when arquivo.StartsWith("sincronia", StringComparison.Ordinal) => "a série por segundo da live (atraso e sincronia de áudio e vídeo)",
        _ when arquivo.StartsWith("player", StringComparison.Ordinal) => "a série por segundo do player de quem assiste (quadros descartados e taxa do monitor)",
        _ => arquivo,
    };

    /// <summary>
    /// Marcou um problema com o diagnóstico Desligado (botão, atalho ou bandeja): nada sobe sozinho. Esta janela diz o que iria, com os tamanhos, e só envia no
    /// "Enviar só isto"; "Não enviar", o X e o Esc não mandam nada. Sem som, sem tomar o foco, não modal. Os dois botões têm o mesmo tamanho para nenhum puxar o clique.
    /// O envio é uma vez só e não liga o diagnóstico (<see cref="GravadorLocal.EnviarMarcacaoDesligada"/>).
    /// </summary>
    public void PerguntarEnvioDesligado(DateTime quando)
    {
        if (_ligar.Tele() == null || _ligar.Gravador() == null || _ligar.Encerrado()) return;
        _janelaMarcacao?.Close(); // marcou de novo sem responder: vale a janela mais nova, com os tamanhos de agora
        if (TextoDaMarcacaoDesligada(quando) is not { } marcacao) return;
        int largura = UiScale.Dp(_ligar.Dono, 420);
        var f = new JanelaSemFoco
        {
            Text = "Problema marcado", FormBorderStyle = FormBorderStyle.FixedToolWindow, StartPosition = FormStartPosition.CenterScreen,
            ShowInTaskbar = false, TopMost = true, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12),
            BackColor = Theme.Surface, ForeColor = Theme.Text,
        };
        var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        var texto = new Label { Text = marcacao.Texto, AutoSize = true, MaximumSize = new Size(largura, 0) };
        var estado = new Label { Text = "", AutoSize = true, MaximumSize = new Size(largura, 0), Margin = new Padding(3, 8, 3, 0), ForeColor = SystemColors.GrayText };
        var enviar = new Button { Text = "Enviar só isto", Dock = DockStyle.Fill, Enabled = marcacao.TemItens };
        var naoEnviar = new Button { Text = "Não enviar", Dock = DockStyle.Fill };
        Theme.StyleButton(enviar, false); Theme.StyleButton(naoEnviar, false);
        var botoes = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Width = largura, Height = UiScale.Dp(_ligar.Dono, 36), Margin = new Padding(3, 10, 3, 0) };
        botoes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); botoes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        botoes.Controls.Add(enviar, 0, 0); botoes.Controls.Add(naoEnviar, 1, 0);
        layout.Controls.Add(texto); layout.Controls.Add(estado); layout.Controls.Add(botoes);
        f.Controls.Add(layout);
        f.CancelButton = naoEnviar; // Esc fecha sem enviar; o Enter não manda nada (nenhum botão é o padrão)
        naoEnviar.Click += (_, _) => f.Close();
        enviar.Click += (_, _) =>
        {
            enviar.Enabled = false; naoEnviar.Enabled = false;
            estado.Text = "Enviando...";
            EnviarSoEsteAsync().ContinueWith(r => _ligar.Ui(() =>
            {
                var (ok, mensagem) = r.Result;
                if (f.IsDisposed) { if (ok) { AtualizarHistorico(marcarVistos: false); _ligar.Notify(mensagem); } return; }
                estado.Text = mensagem;
                naoEnviar.Enabled = true;
                if (ok) { enviar.Text = "Enviado"; naoEnviar.Text = "Fechar"; AtualizarHistorico(marcarVistos: false); }
                else enviar.Enabled = true; // falhou: dá para tentar de novo, e o que não subiu continua só no PC
            }));
        };
        f.FormClosed += (_, _) => { if (ReferenceEquals(_janelaMarcacao, f)) _janelaMarcacao = null; f.Dispose(); };
        _janelaMarcacao = f;
        f.Show(); // sem dono: o app pode estar na bandeja, e a janela não tem que puxar a principal
    }

    /// <summary>O que a marcação com o diagnóstico Desligado diz e se há algo para mandar; nulo sem serviço de envio nesta abertura.</summary>
    public (string Texto, bool TemItens)? TextoDaMarcacaoDesligada(DateTime quando)
    {
        if (_ligar.Tele() is not { } tele || _ligar.Gravador() is not { } gravador) return null;
        var itens = tele.TamanhosDoEnvioUnico(gravador.ArquivosDaMarcacaoDesligada());
        var t = new StringBuilder();
        t.AppendLine($"Você marcou um problema às {quando:HH:mm:ss}. O diagnóstico está desligado: nada saiu do seu PC.");
        t.AppendLine();
        if (itens.Count == 0) t.AppendLine("Não há nada novo para enviar desta abertura.");
        else
        {
            t.AppendLine("Se quiser mandar só este problema, vai isto:");
            foreach (var (arquivo, bytes) in itens) t.AppendLine($"- {NomeDoArquivoParaAPessoa(arquivo)}: {Tamanho(bytes)}");
            t.AppendLine();
            t.AppendLine("Sem o seu nome nem o dos amigos que o Streemu conhece (trocados por pessoa-N). Sobe uma vez e o diagnóstico continua desligado.");
        }
        return (t.ToString().TrimEnd(), itens.Count > 0);
    }

    /// <summary>"Enviar só isto". Chamar na thread da tela; o envio roda fora dela e nunca lança (a falha vem na mensagem).</summary>
    public async Task<(bool Ok, string Mensagem)> EnviarSoEsteAsync(bool paraAPagina = false)
    {
        if (_ligar.Gravador() is not { } gravador) return (false, "O diagnóstico não ligou nesta abertura: nada saiu do PC.");
        // no Desligado o app não ensinava os nomes (a sala, o apelido, o Discord) ao troca-nomes: ensina agora, com a mesma regra do anônimo (só fica pronto depois de a sala trazer os amigos ou de 60 s)
        _ligar.EnsinarAmigosAosPseudonimos(true);
        _ligar.EnsinarNomesAoAnonimizador(true);
        try { return await Task.Run(() => gravador.EnviarMarcacaoDesligada(paraAPagina)); }
        catch (Exception e)
        {
            Log.Info("[telemetria] o envio desta marcação falhou: " + Higiene.Limpar(e.GetBaseException().Message));
            return (false, FraseDeFalha.AoPrepararOEnvio(e.GetBaseException().Message, paraAPagina));
        }
    }

    static void AbrirPastaDiagnostico()
    {
        try { Directory.CreateDirectory(Pasta.Raiz); Process.Start(new ProcessStartInfo("explorer.exe", Pasta.Raiz) { UseShellExecute = true }); } catch { }
    }

    /// <summary>Janela simples de texto, não modal, com um botão de ação opcional e o Fechar.</summary>
    void MostrarJanelaDeTexto(string titulo, string texto, (string Rotulo, Action Acao)? acao = null)
    {
        var f = new Form
        {
            Text = titulo, FormBorderStyle = FormBorderStyle.Sizable, StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, Padding = new Padding(12),
            BackColor = Theme.Surface, ForeColor = Theme.Text,
            ClientSize = new Size(UiScale.Dp(_ligar.Dono, 560), UiScale.Dp(_ligar.Dono, 420)), MinimumSize = new Size(UiScale.Dp(_ligar.Dono, 380), UiScale.Dp(_ligar.Dono, 260)),
        };
        var box = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, WordWrap = true, TabStop = false,
            Text = texto.Replace("\r\n", "\n").Replace("\n", "\r\n"), BackColor = Theme.Surface, ForeColor = Theme.Text, BorderStyle = BorderStyle.None,
        };
        var fechar = new Button { Text = "Fechar", AutoSize = true, Dock = DockStyle.Bottom };
        Theme.StyleButton(fechar, true);
        f.Controls.Add(box);
        if (acao is { } a)
        {
            var botao = new Button { Text = a.Rotulo, AutoSize = true, Dock = DockStyle.Bottom };
            Theme.StyleButton(botao, false);
            botao.Click += (_, _) => a.Acao();
            f.Controls.Add(botao);
        }
        f.Controls.Add(fechar);
        f.AcceptButton = fechar; f.CancelButton = fechar;
        fechar.Click += (_, _) => f.Close();
        f.FormClosed += (_, _) => f.Dispose();
        f.Show(_ligar.Dono);
        box.SelectionStart = 0; box.SelectionLength = 0;
    }

    public const string SemEnvioParaApagar = "O diagnóstico não está ligado nesta abertura: não consigo falar com o servidor para apagar. Abra o Streemu de novo e tente outra vez.";
    public const string PerguntaDeApagar = "Apagar este envio do servidor? Só este; os outros e o resto do diagnóstico não mudam. Não dá para desfazer.";
    public const string PerguntaDaSerie = "Quer que a série da live só suba quando você mesmo marcar um problema? O diagnóstico continua ligado; muda só quando a série sobe. Dá para trocar depois em Ajustes > Diagnóstico.";

    /// <summary>Há serviço de envio nesta abertura para pedir o apagamento.</summary>
    public bool PodeApagar => _ligar.Tele() != null;

    /// <summary>"Apagar": pede ao servidor para apagar só este pacote; na primeira vez, depois de apagar, a pergunta única.</summary>
    async void ApagarEnvio(EntradaEnvio e)
    {
        if (!PodeApagar) { _ligar.Notify(SemEnvioParaApagar); return; }
        var r = MessageBox.Show(_ligar.Dono, PerguntaDeApagar, "Apagar envio", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (r != DialogResult.Yes) return;
        var (ok, mensagem) = await ApagarNoServidorAsync(e);
        if (_ligar.Encerrado()) return;
        _ligar.Notify(mensagem);
        if (ok) PerguntarDepoisDoPrimeiroApagar();
    }

    /// <summary>Apaga o pacote no servidor (fora da thread da tela) e, se deu certo, tira da lista. Chamar na thread da tela; a falha vem na mensagem.</summary>
    public async Task<(bool Ok, string Mensagem)> ApagarNoServidorAsync(EntradaEnvio e, bool paraAPagina = false)
    {
        if (_ligar.Tele() is not { } envio) return (false, SemEnvioParaApagar);
        bool ok; string mensagem;
        try { (ok, mensagem) = await Task.Run(() => envio.ApagarPacote(e.Pacote, e.Modo, paraAPagina)); }
        catch (Exception x)
        {
            Log.Info("[telemetria] apagar o envio falhou: " + Higiene.Limpar(x.GetBaseException().Message));
            return (false, FraseDeFalha.AoApagar(x.GetBaseException().Message, paraAPagina));
        }
        if (!ok) return (false, mensagem);
        HistoricoEnvios.Remover(e.Pacote);
        AtualizarHistorico(marcarVistos: false);
        return (true, "Envio apagado do servidor.");
    }

    /// <summary>
    /// A pergunta única depois do primeiro Apagar (spec 018, D37): "só quando eu marcar" é uma escolha da pessoa, nunca um desligamento automático do
    /// diagnóstico. Seja qual for a resposta, não pergunta de novo.
    /// </summary>
    void PerguntarDepoisDoPrimeiroApagar()
    {
        if (!TomarPerguntaDaSerie()) return;
        var r = MessageBox.Show(_ligar.Dono, PerguntaDaSerie, "Série da live", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (r == DialogResult.Yes) AplicarSoQuandoMarcar(true);
    }

    /// <summary>Verdadeiro uma vez só (grava que já perguntou): quem recebe faz a <see cref="PerguntaDaSerie"/>.</summary>
    public bool TomarPerguntaDaSerie()
    {
        if (_ligar.Estado.TelemetriaPerguntouApagar) return false;
        _ligar.Estado.TelemetriaPerguntouApagar = true;
        if (!_ligar.Automated()) _ligar.Estado.Save();
        return true;
    }
}

/// <summary>
/// As frases de falha do envio e do apagar. A janela do WinForms mostra o detalhe do erro, como sempre; a página web (<c>paraAPagina</c>) só recebe frase da casa: a mensagem de uma exceção pode levar
/// caminho (com o nome do usuário do Windows), endereço ou token. Quem chama põe o detalhe no log.
/// </summary>
public static class FraseDeFalha
{
    public static string AoPrepararOEnvio(string detalhe, bool paraAPagina) => paraAPagina
        ? "Não consegui preparar o envio. Feche o Streemu pela bandeja (Sair), abra e marque o problema de novo. Nada saiu do PC."
        : "Não consegui enviar (" + detalhe + "). Nada saiu do PC; tente de novo mais tarde.";

    public static string NoEnvio(string? detalhe, bool paraAPagina) =>
        (paraAPagina ? "Não consegui enviar: o servidor não confirmou. Confira a internet." : $"Não consegui enviar ({(detalhe ?? "o servidor não respondeu").TrimEnd('.', ' ')}).")
        + " Pode ter subido só uma parte: o que subiu aparece em Ajustes > Diagnóstico, onde dá para apagar. Tente de novo mais tarde.";

    public static string AoFalarNoEnvio(string detalhe, bool paraAPagina) =>
        (paraAPagina ? "Não consegui falar com o servidor. Confira a internet." : "Não consegui falar com o servidor (" + detalhe + ").")
        + " Pode ter subido só uma parte; veja em Ajustes > Diagnóstico. Tente de novo mais tarde.";

    public static string AoFalarParaApagar(string detalhe, bool paraAPagina) =>
        (paraAPagina ? "Não consegui falar com o servidor. Confira a internet." : "Não consegui falar com o servidor (" + detalhe + ").")
        + " Tente de novo mais tarde; o pacote continua no servidor.";

    public static string AoApagar(string detalhe, bool paraAPagina) => paraAPagina
        ? "Não consegui apagar. Tente de novo mais tarde; o pacote continua no servidor."
        : "Não consegui apagar: " + detalhe;
}

using System.Text.Json.Nodes;
using Streemu.Ui;
using Streemu.Util;

namespace Streemu.Filme;

/// <summary>
/// Com quem o filme acontece: a sala do grupo, com uma ligação por amigo. O MainForm monta a ligação (a direta por código acabou na spec 022).
/// </summary>
/// <param name="SemRede">Por que não dá para assistir junto agora (nulo = dá).</param>
/// <param name="Anuncio">Filme que alguém abriu (filme, nome, anfitriao), ou nulo.</param>
/// <param name="Anunciar">Anfitrião: conta ao grupo (nulo = fechou).</param>
/// <param name="Entrar">Quem assiste: liga ao anfitrião do anúncio; devolve o erro para a tela ou nulo.</param>
/// <param name="Enviar">Anfitrião: para todos que entraram; quem assiste: para o anfitrião.</param>
/// <param name="OffsetAnfitriaoUs">Hora do anfitrião menos a minha (relógio comum, 7.2); nulo enquanto não mediu.</param>
/// <param name="IdaVolta">Maior ida e volta entre os que estão juntos (folga da hora marcada).</param>
/// <param name="Avatar">A foto de uma pessoa: o id da conta (nulo no anúncio de app antigo, que só leva o nome) e o nome (só para o caso sem id).</param>
/// <param name="MeuId">O id da minha conta; vai junto do nome nas mensagens da sessão.</param>
/// <param name="NomeDe">O nome atual de uma pessoa pelo id da conta (texto de tela; nulo = o último nome que ela mandou).</param>
/// <param name="Capa">A capa de um filme pelo id e o hash do anúncio (spec 017); nulo = o degradê.</param>
public sealed record FilmeLigacao(string MeuNome, Func<string?> SemRede, Func<JsonObject?> Anuncio, Action<JsonObject?> Anunciar,
    Func<JsonObject, Task<string?>> Entrar, Action Sair, Action<JsonObject> Enviar, Func<long?> OffsetAnfitriaoUs, Func<double> IdaVolta,
    Func<Net.RelayConfig.Settings?> Grupo, Func<Net.Tunnel?> TunelAnfitriao,
    Func<IReadOnlyList<JsonObject>>? Anuncios = null, Func<bool>? OutraParticipacao = null, Action? Retomar = null,
    Func<string?, string, Ui.Avatars.AvatarImage?>? Avatar = null, Func<string, string?, Image?>? Capa = null,
    Func<string>? MeuId = null, Func<string, string?>? NomeDe = null);

/// <summary>
/// A vista do Cinema no WinForms (spec 010, 11.1 e 11.2), dentro da janela principal, no lugar do Início: palco preto com o mpv dentro (--wid), a
/// sala de espera à direita (quem está pronto, baixando ou conferindo) e a barra de baixo. Toda a lógica é do <see cref="CinemaMotor"/>: aqui só se desenha e se repassa o clique. Tela cheia é a janela
/// principal sem borda (como o palco das lives): o mpv nunca troca de janela, então não pisca nem reabre.
/// </summary>
public sealed class FilmeTela : UserControl
{
    public CinemaMotor Motor { get; }
    readonly Ui.CinemaEntryView _card;
    readonly Ui.CinemaView _cinema;
    readonly CinemaSelection _selecao;
    readonly Panel _transmissaoHost;
    readonly System.Windows.Forms.Timer _relogioTela;
    // a entrada numa sessão (11.1, mockup "Cinema Formas de entrada"): assistir sem baixar, baixar e assistir, ou o próprio arquivo
    readonly Button _principal = BotaoCard(primario: true), _tenho = BotaoCard(), _stream = BotaoCard();
    readonly Label _sala = new() { Dock = DockStyle.Right, Width = 260, ForeColor = Theme.Text, BackColor = Theme.SurfaceRaised, Padding = new Padding(14, 14, 10, 10), Font = UiTypography.Create(UiTypography.Action), Visible = false };
    readonly Label _status = new() { Dock = DockStyle.Top, Height = 30, ForeColor = Theme.Text, BackColor = Theme.SurfaceRaised, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 10, 0) };
    readonly Panel _barra = new() { Dock = DockStyle.Bottom, Height = 44, BackColor = Theme.SurfaceRaised };
    readonly FlowLayoutPanel _barraEsq = new() { Dock = DockStyle.Fill, Padding = new Padding(8, 6, 0, 0), WrapContents = false };
    readonly FlowLayoutPanel _barraDir = new() { Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 6, 2, 0), WrapContents = false };
    readonly Button _tocar = Botao("▶"), _voltar = Botao("−10 s"), _avancar = Botao("+10 s"),
        _telaCheia = Botao("Tela cheia"), _sair = Botao("Sair do filme");
    readonly Label _tempo = new() { AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(10, 8, 10, 0) };
    readonly CheckBox _todos = new() { Text = "Todos controlam", AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(10, 7, 0, 0), Visible = false };
    readonly CheckBox _transmitir = new() { Text = "Transmitir para quem não tem o arquivo", AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(10, 7, 0, 0), Visible = false };
    readonly CheckBox _esperar = new() { Text = "Esperar todos", Checked = true, AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(10, 7, 0, 0), Visible = false };
    readonly ToolTip _dica = new();
    readonly Ui.FilaFilmeView _filaView = new() { Dock = DockStyle.Right, Width = 300, Visible = false };
    readonly FlowLayoutPanel _playerNav = new() { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, BackColor = Theme.SurfaceRaised };
    readonly Button _voltarCinema = new() { Text = "Voltar ao Cinema", AutoSize = true, AccessibleName = "Voltar ao Cinema sem sair da sessão" };
    readonly Button _sairTransmissao = new() { Text = "Sair da sessão", AutoSize = true };

    public FilmeTela(FilmeLigacao lig, bool teste)
    {
        Motor = new CinemaMotor(lig, teste) { AVista = () => Visible, Dono = () => FindForm() };
        _selecao = Motor.Selecao; _transmissaoHost = Motor.Palco.Transmissao; _relogioTela = Motor.Relogio;
        Dock = DockStyle.Fill;
        BackColor = Theme.VideoMargin;
        _card = new Ui.CinemaEntryView([_stream, _principal, _tenho]);
        _playerNav.Padding = new Padding(UiScale.Dp(this, 8), UiScale.Dp(this, 4), 0, UiScale.Dp(this, 4));
        Theme.StyleButton(_voltarCinema, false);
        _voltarCinema.Click += (_, _) => Motor.MostrarCatalogo();
        _playerNav.Controls.Add(_voltarCinema);
        Theme.StyleButton(_sairTransmissao, false);
        _sairTransmissao.Click += (_, _) => Motor.Transmissao?.FecharPor("a pessoa saiu da sessão");
        _playerNav.Controls.Add(_sairTransmissao);
        _cinema = new Ui.CinemaView(_card);
        if (lig.Avatar is { } avatar) _cinema.AvatarOf = avatar;
        _cinema.CoverOf = Motor.CapaDe;
        // "Assistir agora" é o roxo cheio do mockup; baixar e escolher o arquivo, o roxo apagado (o Pintar troca no criar e no baixar)
        foreach (var button in new[] { _principal, _stream, _tenho }) { Theme.StyleButton(button, button == _stream); if (button != _stream) Estilo(button, primario: false); }
        _cinema.SessionPicked += Motor.SelecionarCinema;
        _cinema.CreatePicked += Motor.Criar;
        _cinema.BackPicked += Motor.Voltar;
        _cinema.ResumePicked += Motor.Retomar;
        _stream.Enabled = false;
        _dica.SetToolTip(_stream, "O anfitrião ainda não ligou \"Transmitir para quem não tem o arquivo\".");
        _stream.Click += (_, _) => Motor.AssistirSemBaixar();
        _transmitir.CheckedChanged += (_, _) => Motor.DefinirTransmitir(_transmitir.Checked);
        _dica.SetToolTip(_transmitir, "Quem não tem o arquivo assiste agora, sem baixar, em qualidade menor. O som e a imagem saem do seu arquivo.");
        _barraEsq.Controls.AddRange(new Control[] { _tocar, _voltar, _avancar, _tempo, _todos, _transmitir, _esperar });
        _barraDir.Controls.AddRange(new Control[] { _telaCheia, _sair });
        _barra.Controls.Add(_barraEsq); _barra.Controls.Add(_barraDir);
        _dica.SetToolTip(_esperar, "O primeiro ▶ espera todos terminarem de baixar e conferir; o filme começa sozinho.");
        // o palco fica na frente (índice 0) e ocupa o que sobra dos painéis ancorados
        Controls.Add(Motor.Palco); Controls.Add(_cinema); Controls.Add(_sala); Controls.Add(_filaView); Controls.Add(_barra); Controls.Add(_status); Controls.Add(_playerNav);
        _filaView.Tocar += Motor.TocarDaFila;
        _filaView.Remover += Motor.RemoverDaFila;
        _filaView.Mover += Motor.MoverNaFila;
        _filaView.Anterior += () => _ = Motor.AnteriorAsync();
        _filaView.Proximo += () => _ = Motor.ProximoAsync();
        _filaView.Adicionar += Motor.AdicionarPeloDialogo;
        _filaView.Fechar += () => Motor.AlternarFila(false);
        _principal.Click += async (_, _) => await Motor.PrincipalAsync();
        _tenho.Click += async (_, _) => await Motor.EscolherAsync(null);
        _tocar.Click += (_, _) => Motor.TocarOuPausar();
        // com a interface dentro do mpv (MpvUi, o padrão): ela tem tudo desta barra, até as escolhas do anfitrião e o "Sair do filme" (a barra some no Pintar)
        _voltar.Click += (_, _) => Motor.Pular(-10);
        _avancar.Click += (_, _) => Motor.Pular(10);
        _todos.CheckedChanged += (_, _) => Motor.DefinirTodos(_todos.Checked);
        _esperar.CheckedChanged += (_, _) => Motor.DefinirEsperar(_esperar.Checked);
        _telaCheia.Click += (_, _) => Motor.PedirTelaCheia();
        _sair.Click += (_, _) => Motor.SairDoFilme();
        Motor.Redesenhar += Pintar;
        VisibleChanged += (_, _) => Atualizar();
        Atualizar();
    }

    /// <summary>Espaço, setas e Esc valem com o foco em qualquer controle da tela (o mpv não recebe teclado: --input-vo-keyboard=no).</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) => Motor.Tecla(keyData) || base.ProcessCmdKey(ref msg, keyData);

    void Atualizar() => Motor.Atualizar();

    /// <summary>Copia o estado do motor para os controles. Só roda à vista (o motor não chama fora de vista).</summary>
    void Pintar()
    {
        if (IsDisposed || Motor.Palco.Parent != this) return; // na casca web quem desenha é a página
        var s = Motor.Sessao;
        bool navegando = Motor.Navegando;
        _tocar.Enabled = _voltar.Enabled = _avancar.Enabled = s is { PodeControlar: true };
        _tocar.Text = s is { Tocando: true } ? "⏸" : s is { Aguardando: true } ? "▶ Começar agora" : "▶";
        _todos.Visible = s is { Anfitriao: true };
        _transmitir.Visible = s is { Anfitriao: true };
        _esperar.Visible = s != null && CinemaMotor.MostraEsperar(s);
        _todos.Checked = Motor.TodosMarcado; _transmitir.Checked = Motor.TransmitirLigado; _esperar.Checked = Motor.EsperarMarcado;
        _cinema.Visible = navegando; Motor.Palco.Visible = !navegando;
        // com a interface do mpv o vídeo ocupa a página toda, como nos mockups: "Sair da sessão" fica na barra do player e o Cinema da
        // barra lateral volta às sessões sem sair (o "Voltar à sessão" traz o player de volta)
        _playerNav.Visible = !navegando && !Motor.EmTelaCheia && !MpvUi.Ligada;
        _sairTransmissao.Visible = Motor.Transmissao != null && !MpvUi.Ligada;
        if (navegando) _cinema.SetSessions(Motor.Anuncios(), !Motor.ListaCinema && _selecao.Detail && s == null, Motor.Participando, Motor.SemRede);
        _tempo.Text = s == null ? "" : Sessao.Tempo(s.Posicao) + (double.IsNaN(s.UltimoErroMs) || !s.Tocando ? "" : $"   ·   {s.UltimoErroMs:+0;-0} ms");
        if (s is { PodeControlar: false }) _dica.SetToolTip(_tocar, $"Só {s.NomeAnfitriao} controla"); else _dica.SetToolTip(_tocar, null);
        Texto(_status, Motor.Linha);
        _sair.Visible = Motor.Ocupado;
        _telaCheia.Text = Motor.EmTelaCheia ? "Sair da tela cheia" : "Tela cheia";
        _sala.Visible = Motor.SalaVisivel;
        Texto(_sala, Motor.SalaTexto);
        if (Motor.Entrada is { } entrada) PintarEntrada(entrada);
        // com o card na tela, a linha de cima só aparece para avisos e a barra de baixo (controles do filme) some
        // com a interface do mpv, a linha de cima vai para dentro do vídeo durante o filme
        _status.Visible = Motor.StatusVisivel;
        if (_status.Visible && _cinema.Visible)
            _status.Height = Math.Max(UiScale.Dp(this, 30), TextRenderer.MeasureText(_status.Text, _status.Font,
                new Size(Math.Max(1, ClientSize.Width - _status.Padding.Horizontal), int.MaxValue), TextFormatFlags.WordBreak).Height + UiScale.Dp(this, 12));
        _barra.Visible = Motor.BarraVisivel;
        PintarFila();
    }

    /// <summary>O painel da fila: encolhe o vídeo só enquanto está aberto (quem assiste a pediu).</summary>
    void PintarFila()
    {
        var fila = Motor.FilaNaTela;
        bool mostrar = fila.Aberta;
        if (Motor.Sessao != null) _filaView.Mostrar(fila.Itens, fila.Atual, fila.Minha, fila.Dono);
        if (mostrar) _filaView.Width = UiScale.Dp(this, 300);
        if (_filaView.Visible != mostrar) _filaView.Visible = mostrar;
    }

    void PintarEntrada(EntradaDoCinema e)
    {
        _card.ShowHeader(e.Titulo, e.Subtitulo, e.ComEstado ? Ui.CinemaStatus.Of(e.Estado) : null, e.CapaSemente, e.Poster, Motor.CapaDe(e.Anuncio));
        if (e.RotuloAssistir is { } assistir) Texto(_stream, assistir);
        if (e.AssistirHabilitado is { } ah) _stream.Enabled = ah;
        if (e.DicaAssistir is { } dica) _dica.SetToolTip(_stream, dica);
        if (e.RotuloPrincipal is { } rotulo) Texto(_principal, rotulo);
        if (e.PrincipalPrimario is { } primario) Estilo(_principal, primario);
        if (e.RotuloTenho is { } tenho) Texto(_tenho, tenho);
        if (e.PrincipalHabilitado is { } ph) _principal.Enabled = ph;
        if (e.TenhoHabilitado is { } th) _tenho.Enabled = th;
        _card.ShowOptions(e.Pergunta, e.Opcoes.Select(o => new Ui.CinemaEntryView.Option(o.Titulo, o.Detalhe, o.Codigo switch { "assistir" => _stream, "tenho" => _tenho, _ => _principal })).ToArray(), e.Rodape);
    }

    // ------------------------------------------------------------------ o que o resto do app usa (o dono é o motor)

    public event Action<bool>? TransmitirPedido { add => Motor.TransmitirPedido += value; remove => Motor.TransmitirPedido -= value; }
    public event Action<JsonObject?>? AssistirStreamPedido { add => Motor.AssistirStreamPedido += value; remove => Motor.AssistirStreamPedido -= value; }
    public event Action? TelaCheiaPedida { add => Motor.TelaCheiaPedida += value; remove => Motor.TelaCheiaPedida -= value; }
    public event Action<string, JsonObject>? Telemetria { add => Motor.Telemetria += value; remove => Motor.Telemetria -= value; }
    public event Action? Saiu { add => Motor.Saiu += value; remove => Motor.Saiu -= value; }

    public Sessao? Sessao => Motor.Sessao;
    public Sessao? UltimaSessao => Motor.UltimaSessao;
    public string? ArquivoAnfitriao => Motor.ArquivoAnfitriao;
    public Download? UltimoDownload => Motor.UltimoDownload;
    public Mpv? Player => Motor.Player;
    public bool Ocupado => Motor.Ocupado;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool EmTelaCheia { get => Motor.EmTelaCheia; set => Motor.EmTelaCheia = value; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool StreamAbrindo { get => Motor.StreamAbrindo; set => Motor.StreamAbrindo = value; }
    public void StreamRecusado() => Motor.StreamRecusado();
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<string, Task<FonteInfo?>>? AnalisarParaTransmissao { get => Motor.AnalisarParaTransmissao; set => Motor.AnalisarParaTransmissao = value; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Action<FonteInfo?, FaixaAudio?>? AnfitriaoTrocouArquivo { get => Motor.AnfitriaoTrocouArquivo; set => Motor.AnfitriaoTrocouArquivo = value; }
    public int TrocasDaFila => Motor.TrocasDaFila;
    public IReadOnlyList<string> FilaItens => Motor.FilaItens;
    public IReadOnlyList<string> NomesNaSessao => Motor.NomesNaSessao;
    public int FilaIndice => Motor.FilaIndice;
    public string? AnfitriaoSelecionado => Motor.AnfitriaoSelecionado;
    public bool VideoNaTela => Motor.VideoNaTela;

    public Task EscolherAsync(string? caminho) => Motor.EscolherAsync(caminho);
    public Task BaixarAsync(string? pasta) => Motor.BaixarAsync(pasta);
    public void Receber(JsonObject m) => Motor.Receber(m);
    public void AmigoSaiu(string id) => Motor.AmigoSaiu(id);
    public void Avisar(string texto) => Motor.Avisar(texto);
    public void AvisoFixo(string? texto) => Motor.AvisoFixo(texto);
    public void AnfitriaoCaiu(string texto) => Motor.AnfitriaoCaiu(texto);
    public void Fechar() => Motor.Fechar();
    public void MostrarTransmissao(StreamTela tela) => Motor.MostrarTransmissao(tela);
    public void RetomarPlayer() => Motor.RetomarPlayer();
    void SelecionarCinema(JsonObject anuncio) => Motor.SelecionarCinema(anuncio);
    public void MostrarCatalogo() => Motor.MostrarCatalogo();
    public void AtualizarAnuncios() => Motor.Atualizar();
    public void AtualizarCapas() { _cinema.RefreshCovers(); Motor.Atualizar(); }
    public void AdicionarNaFila(IEnumerable<string> caminhos) => Motor.AdicionarNaFila(caminhos);
    public Task ProximoAsync(string motivo = "proximo") => Motor.ProximoAsync(motivo);
    public Task AnteriorAsync() => Motor.AnteriorAsync();
    public void PessoasMudaram() => Motor.PessoasMudaram();

    /// <summary>O palco voltou para esta vista (a casca deixou de ser a tela do Cinema).</summary>
    public void ReceberPalco()
    {
        if (Motor.Palco.Parent == this) return;
        Motor.PalcoEm(this);
        Motor.AVista = () => Visible;
        Motor.Palco.Dock = DockStyle.Fill;
        Motor.Palco.Visible = !Motor.Navegando;
        Atualizar();
    }

    static Button BotaoCard(bool primario = false) => new()
    {
        AutoSize = false, FlatStyle = FlatStyle.Flat, Font = UiTypography.Create(UiTypography.Body),
        BackColor = primario ? Theme.Accent : Theme.Neutral, ForeColor = primario ? Theme.AccentText : Theme.Text, Margin = new Padding(0, 0, 0, 8),
        FlatAppearance = { BorderSize = 0 },
    };

    static Button Botao(string t) => new()
    {
        Text = t, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Theme.Neutral, ForeColor = Theme.Text, Margin = new Padding(0, 0, 6, 0),
        FlatAppearance = { BorderSize = 0 },
    };

    /// <summary>O botão principal da caixa é roxo; os outros jeitos de entrar usam o roxo apagado do mockup.</summary>
    static void Estilo(Button b, bool primario)
    {
        b.BackColor = primario ? Theme.Accent : Theme.AccentMuted;
        b.FlatAppearance.MouseOverBackColor = primario ? Theme.AccentHover : Theme.AccentMutedHover;
    }

    static void Texto(Control c, string t) { if (c.Text != t) c.Text = t; }

    protected override void Dispose(bool disposing)
    {
        // o palco volta para cá antes do motor fechar o filme: ele pode estar dentro da casca
        if (disposing) { Motor.PalcoEm(this); Motor.Redesenhar -= Pintar; Motor.Dispose(); _dica.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>Teste: a tela do filme numa janela fora da tela e sem foco (a janela principal do teste fica minimizada; regra 2 do AGENTS).</summary>
sealed class JanelaFilmeTeste : Form
{
    public JanelaFilmeTeste()
    {
        StartPosition = FormStartPosition.Manual;
        Location = new Point(-4000, 0);
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.None;
        ClientSize = new Size(1024, 650);
    }

    protected override bool ShowWithoutActivation => true;
}

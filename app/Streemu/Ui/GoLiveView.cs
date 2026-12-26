using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using Streemu.Media;
using Streemu.Net;
using Streemu.Util;

namespace Streemu.Ui;

/// <summary>
    /// Preparação compartilhada pela Home e pela página interna. Selecionar fonte nunca transmite;
    /// somente SubmitRequested entrega a intenção ao comando da sessão.
/// </summary>
public sealed class GoLiveView : UserControl, IAparenciaDoTema
{
    List<CaptureSource> _sources = new();
    readonly CaptureSource? _current;
    readonly string? _lastProcess;
    bool _loaded, _busy;
    readonly bool _changing;
    bool _inline;
    bool _showBack;
    /// <summary>
    /// <paramref name="showBack"/>: na coluna ao lado das lives (preparação com o palco aberto) o painel também leva o link "← Voltar às lives" no alto, como no desenho.
    /// </summary>
    public void SetInline(bool inline, bool showBack = false) { if (_inline == inline && _showBack == showBack) return; _inline = inline; _showBack = showBack; PerformLayout(); }
    readonly CancellationTokenSource _lifetime = new();
    public event Action? SubmitRequested, BackRequested;
    readonly System.Windows.Forms.Timer _watch = new() { Interval = 1500 };
    Label? _emptyHint;
    bool _watching;
    // grade posicionada à mão (OnLayout): o FlowLayoutPanel quebrava a linha por 1 px de arredondamento e deixava os cartões numa coluna só
    readonly Panel _grid = new() { AutoScroll = false };
    readonly Segmented _tabs = new("Aplicativos", "Telas");
    readonly Segmented _resSeg = new("720p", "1080p", "1440p", "Original");
    readonly Segmented _fpsSeg = new("30", "60", "90", "120"); // 90/120 levam selo beta (abaixo); o rótulo "FPS" já está no título da seção, como no desenho
    // a ordem na tela é a do desenho (PC sem Discord primeiro); o valor é o AudioMode de sempre (0 = só o app, 1 = PC sem Discord, 2 = sem som)
    readonly OptionList _audioSeg = new(("PC sem Discord", UiIcon.Monitor, 1), ("Só o app escolhido", UiIcon.Gamepad, 0), ("Sem som", UiIcon.SpeakerOff, 2)) { CenterContent = true };
    readonly Segmented _privacySeg = new("Aberta ao grupo", "Só convidados");
    readonly FlowLayoutPanel _inviteesPanel = new() { AutoSize = true, WrapContents = true, Visible = false, Margin = new Padding(0, 4, 0, 4), MaximumSize = new Size(560, 0) };
    readonly List<(CheckBox Box, string Id)> _inviteBoxes = new();
    Label? _inviteesCaption;
    readonly Label _summary = new() { AutoSize = false, AutoEllipsis = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Height = 30, TextAlign = ContentAlignment.MiddleLeft, ForeColor = SystemColors.GrayText };
    readonly Button _go;
    readonly List<Tile> _tiles = new();
    bool _showScreens;
    int _height, _fps;

    public CaptureSource? SelectedSource { get; private set; }
    /// <summary>A pessoa clicou num cartão; falso enquanto vale a escolha automática.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool EscolhidaPelaPessoa { get; set; }
    public Preset SelectedPreset => Preset.Pick(_height, _fps);
    public int AudioIndex => _audioSeg.Selected;
    /// <summary>Spec 012: a live é só para convidados (D6: a janela sempre abre em "Aberta ao grupo").</summary>
    public bool Privada => _privacySeg.Selected == 1;
    public IReadOnlyList<string> ConvidadosIds => _inviteBoxes.Where(b => b.Box.Checked).Select(b => b.Id).ToList();

    /// <param name="current">Fonte atual (transmitindo) ou nula.</param>
    /// <param name="lastProcess">Processo da última transmissão, para selecionar de novo.</param>
    /// <param name="friendsOnline">Amigos na sala para a escolha dos convidados; nulo ao trocar (a privacidade vale para a transmissão inteira).</param>
    /// <param name="convidarId">Id de um amigo para abrir já em "Só convidados" com ele marcado (menu da foto, spec 013); ignorado se ele não está em <paramref name="friendsOnline"/>.</param>
    /// <param name="avancados">Opções para a seção recolhível "Avançados" no fim das opções (ex.: o aviso de 30 FPS sobre o jogo); nulo ou vazio, sem a seção.</param>
    public GoLiveView(CaptureSource? current, string? lastProcess, int height, int fps, int audio, bool changing, IReadOnlyList<Member>? friendsOnline = null, string? convidarId = null, Control[]? avancados = null)
    {
        _current = current; _lastProcess = lastProcess; _changing = changing;
        Dock = DockStyle.Fill;
        _grid.Dock = DockStyle.None;
        Font = new Font(UiTypography.Family, UiTypography.Body);
        _height = height;
        int fpsIndex = Math.Max(0, Array.IndexOf(Preset.PickerFps, Preset.Pick(height, fps).Fps)); // valores salvos antigos/intermediários caem no mais próximo para baixo
        _fps = Preset.PickerFps[fpsIndex];

        _title.Text = changing ? "Trocar o que transmitir" : "Transmitir";
        _title.Font = UiTypography.TitleFont();
        _showLabel.Font = new Font(Font, FontStyle.Bold);
        UiScale.WatchFont(this); UiScale.WatchFont(_title);
        // os três seletores são do mesmo tipo e começam na mesma coluna: a janela fica simétrica (antes eram botões soltos de larguras diferentes)
        _tabs.Visible = false; // as telas e as janelas moram na mesma lista (sem abas)
        _summary.Visible = false;
        _resSeg.StretchColumns = 2; _fpsSeg.StretchColumns = 2; _privacySeg.StretchColumns = 2;
        _resSeg.Selected = Math.Max(0, Array.IndexOf(Preset.PickerHeights, height));
        _fpsSeg.Selected = fpsIndex;
        for (int i = 0; i < Preset.PickerFps.Length; i++) if (Preset.IsBeta(Preset.PickerFps[i])) _fpsSeg.SetBadge(i, "BETA"); // só o selo, sem frase de aviso
        _audioSeg.Selected = audio is >= 0 and <= 2 ? audio : 0;
        _resSeg.SelectedChanged += i => { _height = Preset.PickerHeights[i]; UpdateSummary(); };
        _fpsSeg.SelectedChanged += i => { _fps = Preset.PickerFps[i]; UpdateSummary(); };

        AddOption(_options, 0, "Qualidade", _resSeg);
        AddOption(_options, 1, "FPS", _fpsSeg);
        AddOption(_options, 2, "Som", _audioSeg);
        if (!changing && friendsOnline != null) AddPrivacyOptions(_options, friendsOnline, convidarId);
        if (avancados is { Length: > 0 })
        {
            _avancados = new SettingsDisclosure("Avançados", avancados) { Margin = new Padding(0, UiMetrics.Gap, 0, 0) };
            _avancados.SizeChanged += (_, _) => { _options.PerformLayout(); PerformLayout(); }; // abrir ou fechar muda a altura das opções
            _options.Controls.Add(_avancados, 0, _options.RowCount++);
        }
        _back.Click += (_, _) => { if (!_busy) BackRequested?.Invoke(); };
        _go = new Button { Text = changing ? "Aplicar alteração" : "Começar a transmitir", AccessibleName = changing ? "Aplicar alteração" : "Começar a transmitir" };
        _go.Click += (_, _) => { if (!_busy && SelectedSource != null) SubmitRequested?.Invoke(); };
        _footer.Controls.Add(_go);
        _body.Controls.AddRange([_title, _showLabel, _grid, _options, _summary, _failure]);
        Controls.AddRange([_body, _footer, _back]);
        ScrollSkin.Attach(_body);
        Theme.Paint(this, new HashSet<Button> { _go });
        _back.ForeColor = Theme.AccentSoft;
        _back.KeyDown += (_, e) => { if (e.KeyCode is Keys.Enter or Keys.Space) { _back.Focus(); if (!_busy) BackRequested?.Invoke(); e.Handled = true; } };
        _grid.BackColor = Theme.Surface;
        _go.Enabled = false;
        _watch.Tick += (_, _) => { WatchSources(); RefreshThumbnails(); };
        VisibleChanged += (_, _) => UpdateActivity();
        HandleCreated += (_, _) => { UpdateActivity(); ShowBroadcastIcon(); };
    }

    SettingsDisclosure? _avancados;
    readonly Panel _body = new() { AutoScroll = true };
    readonly Panel _footer = new();
    /// <summary>"← Voltar às lives" é um link, não um botão (desenho): texto roxo claro, sem fundo, alinhado à esquerda da coluna.</summary>
    readonly Label _back = new() { Text = "←  Voltar às lives", AccessibleName = "Voltar às lives", AccessibleRole = AccessibleRole.PushButton, Cursor = Cursors.Hand, TextAlign = ContentAlignment.MiddleLeft, TabStop = true };
    readonly Label _title = new() { AutoSize = true };
    /// <summary>"O que mostrar" acima da lista de telas e janelas, como no desenho.</summary>
    readonly Label _showLabel = new() { AutoSize = true, Text = "O que mostrar" };
    readonly NoticeBox _failure = new();
    readonly TableLayoutPanel _options = new() { ColumnCount = 1, AutoSize = true };
    bool _layout;

    public void SetBusy(bool busy)
    {
        _busy = busy;
        _body.Enabled = _back.Enabled = !busy;
        _go.Enabled = !busy && SelectedSource != null;
        _go.Text = busy ? "Preparando…" : _changing ? "Aplicar alteração" : "Começar a transmitir";
        UpdateActivity();
    }
    public void SetFailure(string? message)
    {
        _failure.Message = message ?? "";
        _failure.Visible = !string.IsNullOrEmpty(message);
        _retry = _failure.Visible;
        _go.Text = _busy ? "Preparando…" : _retry ? "Tentar novamente" : _changing ? "Aplicar alteração" : "Começar a transmitir"; // como no desenho: depois da falha o botão grande vira "Tentar novamente"
        ShowBroadcastIcon();
        PerformLayout();
        if (_failure.Visible) _body.ScrollControlIntoView(_failure);
    }
    public void Invite(string id) => PreSelecionar(id);
    /// <summary>A privacidade que a pessoa já tinha escolhido na tela da casca (a tela de reserva nunca volta para "Aberta" sozinha). Não faz nada ao trocar.</summary>
    public void Restaurar(bool privada, IReadOnlyCollection<string> convidados)
    {
        if (!privada || _changing) return;
        _privacySeg.Selected = 1;
        foreach (var (box, id) in _inviteBoxes) if (convidados.Contains(id)) box.Checked = true;
    }
    public void RefreshFriends(IReadOnlyList<Member> friends)
    {
        if (_changing) return;
        var signature = string.Join("\n", friends.Select(f => f.Id + ":" + f.Nick));
        if (signature == _friendsSignature) return;
        _friendsSignature = signature;
        var selected = ConvidadosIds.ToHashSet();
        foreach (Control child in _inviteesPanel.Controls.Cast<Control>().ToArray()) child.Dispose();
        _inviteBoxes.Clear();
        FillInvitees(friends);
        foreach (var pair in _inviteBoxes) pair.Box.Checked = selected.Contains(pair.Id);
        Theme.Paint(_inviteesPanel, []);
    }
    string? _friendsSignature;
    void UpdateActivity()
    {
        _watch.Enabled = Visible && IsHandleCreated && FindForm()?.WindowState != FormWindowState.Minimized && !_busy && Environment.GetEnvironmentVariable("STREEMU_TEST_UI_ONLY") != "1";
        if (_watch.Enabled && !_loaded) WatchSources();
    }
    public void RefreshActivity() => UpdateActivity();
    public void ApplyAppearance() { Theme.StyleButton(_go, true); ShowBroadcastIcon(); }

    /// <summary>O botão grande do desenho leva o ícone de transmissão antes do texto; só em "Começar a transmitir" (trocar a fonte não é começar).</summary>
    bool _retry;

    void ShowBroadcastIcon()
    {
        _go.Image?.Dispose();
        _go.Image = null;
        if (_changing || !IsHandleCreated) return;
        int size = S(22);
        var bitmap = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bitmap)) { g.SmoothingMode = SmoothingMode.AntiAlias; UiIcons.Draw(g, _retry ? UiIcon.Update : UiIcon.Broadcast, new Rectangle(0, 0, size, size), Theme.AccentText); }
        _go.Image = bitmap;
        _go.ImageAlign = ContentAlignment.MiddleCenter;
        _go.TextImageRelation = TextImageRelation.ImageBeforeText;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!_inline) return;
        using var line = new Pen(Theme.Neutral);
        e.Graphics.DrawLine(line, 0, 0, 0, Height);
    }

    /// <summary>Mudou de monitor ou a escala do Windows: a largura útil e o tamanho de tudo mudam, e o número de colunas junto.</summary>
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); PerformLayout(); }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_layout || _go == null) return;
        _layout = true;
        try
        {
            int pad = S(UiMetrics.PagePadding), gap = S(UiMetrics.Gap);
            bool page = !_inline;
            _grid.BackColor = Theme.Surface; // os cartões ficam direto sobre o fundo (página e painel do Início), sem placa atrás da lista; os cartões também limpam com Surface
            foreach (var choice in new[] { _resSeg, _fpsSeg, _privacySeg }) choice.Outline = page;
            _audioSeg.Outline = page;
            int width = Math.Max(1, Math.Min(S(UiMetrics.PreparationMaxWidth), ClientSize.Width - pad * 2)); // conteúdo centrado e alinhado à grade
            _back.Visible = !_inline || _showBack;
            int outerX = (ClientSize.Width - width) / 2;
            _back.Bounds = new Rectangle(outerX, gap, Math.Min(width, TextRenderer.MeasureText(_back.Text, _back.Font).Width + S(16)), S(UiMetrics.ActionHeight)); // só o texto é clicável
            _footer.Bounds = new Rectangle(0, Math.Max(_back.Bottom, ClientSize.Height - S(64)), ClientSize.Width, S(64));
            _go.Bounds = new Rectangle(outerX, gap, width, S(UiMetrics.ActionHeight));
            int bodyTop = !_inline || _showBack ? _back.Bottom + gap : 0;
            int edge = _inline ? 1 : 0; // no painel do Início uma linha fina separa a lista de lives do Transmitir, como no desenho
            _body.Bounds = new Rectangle(edge, bodyTop, ClientSize.Width - edge, Math.Max(0, _footer.Top - bodyTop));
            int available = Math.Max(1, Math.Min(width, _body.ClientSize.Width - pad * 2 - SystemInformation.VerticalScrollBarWidth));
            int x = (_body.ClientSize.Width - available) / 2;
            _back.Left = x; _go.Left = x; _go.Width = available; // a página tem uma só coluna: o link, os cartões, as opções e o botão grande começam e terminam nas mesmas bordas
            int y = pad + _body.AutoScrollPosition.Y;
            _title.MaximumSize = new Size(available, 0);
            _title.Location = new Point(x, y); y += _title.PreferredHeight + gap;
            _showLabel.Visible = !_changing;
            if (_showLabel.Visible) { _showLabel.Location = new Point(x, y); y += _showLabel.PreferredHeight + S(6); }
            // Grade de todas as fontes (sem "Mostrar mais"): 3 colunas, menos se o cartão ficar pequeno demais para a largura útil de AGORA (mais só se ficar grande), e os
            // cartões dividem a largura toda. Recalculada a cada layout (janela, escala do Windows e escala do Streemu mudam a largura útil).
            y = ArrumarGrade(x, y, available) + gap;
            SettingsLayout.Constrain(_options, available);
            if (_avancados != null && _avancados.Width != available) _avancados.Width = available;
            _options.Location = new Point(x, y);
            // a altura vem de onde termina o último controle visível: o PreferredSize da tabela deixava um vazio de ~500 px no fim da página com os controles novos (mais altos)
            int optionsHeight = _options.Controls.Cast<Control>().Where(c => c.Visible).Select(c => c.Bottom + c.Margin.Bottom).DefaultIfEmpty(0).Max();
            _options.MaximumSize = new Size(available, Math.Max(1, optionsHeight)); // sem isso a tabela ficava ~500 px mais alta que as opções e a rolagem da página ganhava um vazio no fim
            y += optionsHeight + gap;
            if (_summary.Visible) { _summary.AutoSize = true; _summary.MaximumSize = new Size(available, 0); _summary.Location = new Point(x, y); y += _summary.PreferredHeight + gap; }
            _failure.FitWidth(available); _failure.Location = new Point(x, y);
            _body.AutoScrollMinSize = new Size(0, y - _body.AutoScrollPosition.Y + (_failure.Visible ? _failure.Height + gap : 0));
        }
        finally { _layout = false; }
    }
    /// <summary>
    /// Põe os cartões das fontes em grade dentro de <c>_grid</c> e devolve o y logo abaixo dela. Posição e tamanho saem só da largura útil (<paramref name="available"/>),
    /// sem depender do que o WinForms mediu antes. Antes eram no máximo 2 colunas num FlowLayoutPanel que passava para 1 se faltasse 1 px, e a lista mostrava só 4
    /// peças até clicar em "Mostrar mais" (teste de primeiro uso, 2026-11-19). Quem rola é a página (<c>_body</c>, com a barra do tema).
    /// </summary>
    /// <summary>Cartão mínimo legível (dp) na coluna do Início e na página: a coluna de 400 dp tem ~335 dp úteis, o que dá 3 cartões de ~105 dp (80 dp é o piso quando ela encolhe).</summary>
    const int MinCardInline = 80, MinCardPage = 96, BigCard = 220;

    /// <summary>
    /// Regra das colunas (px já na escala atual): 3 por padrão; cai para 2 e depois 1 quando o cartão ficaria menor que <paramref name="minCard"/>;
    /// sobe para 4 só se cada cartão, com 4 colunas, continuar com <paramref name="bigCard"/> ou mais. Pública para o check de interface conferir a mesma regra.
    /// </summary>
    public static int ColunasDaGrade(int available, int cardGap, int minCard, int bigCard)
    {
        int Card(int cols) => (available - (cols - 1) * cardGap) / cols;
        if (Card(4) >= bigCard) return 4;
        int columns = 3;
        while (columns > 1 && Card(columns) < minCard) columns--;
        return columns;
    }

    int ArrumarGrade(int x, int y, int available)
    {
        int cardGap = S(10);
        int columns = ColunasDaGrade(available, cardGap, S(_inline ? MinCardInline : MinCardPage), S(BigCard));
        int cardWidth = Math.Max(1, (available - (columns - 1) * cardGap) / columns);
        int extra = Math.Max(0, available - (columns * cardWidth + (columns - 1) * cardGap)); // os pixels que sobram vão 1 a 1 para as primeiras colunas
        int rowHeight = 0;
        for (int i = 0; i < _tiles.Count; i++)
        {
            var tile = _tiles[i];
            tile.Visible = true;
            tile.FitWidth(cardWidth + (i % columns < extra ? 1 : 0));
            rowHeight = Math.Max(rowHeight, tile.Height);
        }
        for (int i = 0; i < _tiles.Count; i++)
        {
            int column = i % columns;
            _tiles[i].Location = new Point(column * (cardWidth + cardGap) + Math.Min(column, extra), i / columns * (rowHeight + cardGap));
        }
        int height;
        if (_emptyHint != null)
        {
            _emptyHint.MaximumSize = new Size(Math.Max(1, available - S(16)), 0);
            _emptyHint.Location = new Point(S(8), S(8));
            height = _emptyHint.PreferredHeight + S(16);
        }
        else
        {
            int rows = (_tiles.Count + columns - 1) / columns;
            height = rows == 0 ? 0 : rows * rowHeight + (rows - 1) * cardGap + S(4);
        }
        _grid.Bounds = new Rectangle(x, y, available, height);
        return _grid.Bottom;
    }

    void ChooseInitialSource()
    {
        SelectedSource = RegrasDaFonte.Inicial(_sources, _current, _lastProcess); // a mesma escolha da tela web (MainForm.TransmitirWeb.cs)
        if (_current == null || SelectedSource?.Handle != _current.Handle || SelectedSource.IsWindow != _current.IsWindow) EscolhidaPelaPessoa = false; // a dela já tinha fechado: esta é a automática
        ShowTab(SelectedSource is { IsWindow: false });
    }

    int S(int px) => UiScale.Dp(this, px);

    /// <summary>Linha "PRIVADA" e, só quando ela está ligada, a lista dos amigos online para marcar (até 5, o anfitrião é o sexto).</summary>
    void AddPrivacyOptions(TableLayoutPanel options, IReadOnlyList<Member> friends, string? convidarId)
    {
        AddOption(options, 3, "Privacidade", _privacySeg);
        _inviteesCaption = new Label { Text = "Convidados", AutoSize = true, Anchor = AnchorStyles.None, Visible = false, ForeColor = Theme.TextMuted, Margin = new Padding(0, UiMetrics.Gap, 0, UiMetrics.Space) };
        options.Controls.Add(_inviteesCaption, 0, options.RowCount++);
        options.Controls.Add(_inviteesPanel, 0, options.RowCount++);
        FillInvitees(friends);
        _privacySeg.SelectedChanged += i =>
        {
            bool on = i == 1;
            _inviteesCaption.Visible = _inviteesPanel.Visible = on;
            PerformLayout();
        };
        PreSelecionar(convidarId);
    }

    /// <summary>Liga "Só convidados" e marca o amigo; se ele já saiu da sala, a janela abre como sempre (aberta, ninguém marcado).</summary>
    public void PreSelecionar(string? convidarId)
    {
        if (convidarId == null) return;
        var alvo = _inviteBoxes.FirstOrDefault(b => b.Id == convidarId).Box;
        if (alvo == null) return;
        _privacySeg.Selected = 1;
        alvo.Checked = true;
    }

    void FillInvitees(IReadOnlyList<Member> friends)
    {
        int max = SalaPrivada.Limite - 1;
        if (friends.Count == 0) _inviteesPanel.Controls.Add(new Label { Text = "Nenhum amigo online agora. Dá para convidar depois, com a live no ar.", AutoSize = true, ForeColor = SystemColors.GrayText });
        foreach (var friend in friends.OrderBy(f => f.Nick, StringComparer.CurrentCultureIgnoreCase))
        {
            var box = new CheckBox { Text = friend.Nick, AutoSize = true, Margin = new Padding(0, 2, 16, 2) };
            box.CheckedChanged += (_, _) =>
            {
                if (_inviteBoxes.Count(b => b.Box.Checked) <= max) return;
                box.Checked = false;
                _summary.Text = $"A sala é de {SalaPrivada.Limite} pessoas contando você: no máximo {max} convidados.";
            };
            _inviteBoxes.Add((box, friend.Id));
            _inviteesPanel.Controls.Add(box);
        }
    }

    /// <summary>Uma linha de opção: a etiqueta numa coluna fixa e o seletor sempre começando no mesmo ponto.</summary>
    static void AddOption(TableLayoutPanel table, int row, string caption, Control control)
    {
        var label = new Label { Text = caption, AutoSize = true, Anchor = AnchorStyles.Left, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Text, Margin = new Padding(0, UiMetrics.Gap, 0, UiMetrics.Space) };
        label.Font = new Font(label.Font, FontStyle.Bold);
        control.AccessibleName = caption;
        table.Controls.Add(label, 0, table.RowCount++);
        table.Controls.Add(control, 0, table.RowCount++);
    }

    /// <summary>O que vai ao ar, numa linha: a tela ou janela escolhida, a resolução, os quadros e o teto de bitrate.</summary>
    void UpdateSummary()
    {
        var p = Preset.Pick(_height, _fps);
        string quality = $"{(_height == 0 ? "Original" : _height + "p")} · {_fps} FPS · até {p.Kbps / 1000.0:0.#} Mbps";
        string? what = _tiles.FirstOrDefault(t => t.Selected)?.Caption;
        _summary.Text = what == null ? quality : $"{what} · {quality}";
    }

    void ShowTab(bool screens)
    {
        _showScreens = screens;
        _grid.SuspendLayout();
        foreach (var t in _tiles) t.Dispose();
        _tiles.Clear();
        _grid.Controls.Clear();
        _emptyHint = null;
        foreach (var s in RegrasDaFonte.TelasPrimeiro(_sources)) AddTile(s);
        ShowEmptyHint();
        _grid.ResumeLayout();
        PerformLayout(); // a altura da lista acompanha quantas fontes a aba tem
        _go.Enabled = !_busy && SelectedSource != null;
        UpdateSummary();
    }

    void AddTile(CaptureSource s)
    {
        string caption = RegrasDaFonte.Legenda(s, _sources);
        var tile = new Tile(s, caption, UiMetrics.SourceWidth, UiMetrics.SourceHeight) { Selected = s == SelectedSource };
        tile.Click += (_, _) => Select(tile);
        // Selecionar uma miniatura nunca começa a transmissão.
        _tiles.Add(tile);
        _grid.Controls.Add(tile);
        LoadThumbnail(tile);
    }

    /// <summary>A mensagem de "nada aqui" só existe enquanto não há nenhuma peça.</summary>
    void ShowEmptyHint()
    {
        if (_tiles.Count > 0)
        {
            if (_emptyHint != null) { _grid.Controls.Remove(_emptyHint); _emptyHint.Dispose(); _emptyHint = null; }
            return;
        }
        if (_emptyHint != null) return;
        _emptyHint = new Label { Text = RegrasDaFonte.SemFontes, AutoSize = true, ForeColor = Theme.TextMuted };
        _grid.Controls.Add(_emptyHint);
    }

    // ------------------------------------------------------------------ lista em tempo real

    /// <summary>
    /// Confere de tempos em tempos o que está aberto: quem abre um jogo ou programa com esta janela já aberta o vê aparecer (e some quando fecha), sem
    /// precisar fechar e reabrir. Só mexe no que mudou: as miniaturas que já existem ficam como estão e a seleção é mantida.
    /// </summary>
    async void WatchSources()
    {
        if (_watching || IsDisposed || !Visible || _busy) return;
        _watching = true;
        try
        {
            var fresh = await Task.Run(Sources.List);
            if (IsDisposed || !Visible) return;
            if (!_loaded) { _sources = fresh; ChooseInitialSource(); _loaded = true; }
            else SyncSources(fresh);
        }
        catch (Exception ex) { Log.Info($"[transmitir] não consegui atualizar a lista de janelas: {ex.Message}"); }
        finally { _watching = false; }
    }

    DateTime _lastPreviewRefresh = DateTime.Now;
    /// <summary>
    /// Atualiza a prévia das peças que estão à vista a cada ~8 s enquanto a tela está aberta (o _watch só roda com ela visível, a janela fora de minimizada
    /// e sem transmissão em andamento). Peça cuja captura anterior ainda não terminou é pulada; a imagem antiga é descartada pelo setter do cartão.
    /// </summary>
    void RefreshThumbnails()
    {
        if (!_loaded || IsDisposed || Form.ActiveForm == null || Form.ActiveForm != FindForm() || DateTime.Now - _lastPreviewRefresh < TimeSpan.FromSeconds(8)) return;
        // só com o Streemu em foco: o painel do Início fica visível com o app atrás do jogo, e um PrintWindow no jogo a cada 8 s pode dar engasgo nele
        _lastPreviewRefresh = DateTime.Now;
        var viewport = _body.RectangleToScreen(_body.ClientRectangle);
        foreach (var t in _tiles.ToList())
            if (!t.Loading && !t.IsDisposed && t.Visible && viewport.IntersectsWith(t.RectangleToScreen(t.ClientRectangle))) LoadThumbnail(t);
    }

    void SyncSources(List<CaptureSource> fresh)
    {
        if (fresh.Select(s => (s.Handle, s.IsWindow, s.Label)).SequenceEqual(_sources.Select(s => (s.Handle, s.IsWindow, s.Label)))) return;
        // quem já estava na lista continua sendo o mesmo objeto (a seleção e a peça apontam para ele)
        var merged = fresh.Select(f => _sources.FirstOrDefault(o => o.Handle == f.Handle && o.IsWindow == f.IsWindow) ?? f).ToList();
        var shown = RegrasDaFonte.TelasPrimeiro(merged).ToList();
        _sources = merged;
        int shownBefore = _tiles.Count;
        _grid.SuspendLayout();
        foreach (var gone in _tiles.Where(t => !shown.Contains(t.Source)).ToList()) { _tiles.Remove(gone); _grid.Controls.Remove(gone); gone.Dispose(); }
        foreach (var s in shown.Where(s => _tiles.All(t => t.Source != s))) AddTile(s);
        ShowEmptyHint();
        _tiles.Sort((a, b) => shown.IndexOf(a.Source).CompareTo(shown.IndexOf(b.Source))); // a ordem da lista (e a do Tab) é a das fontes, telas primeiro
        for (int i = 0; i < _tiles.Count; i++) _grid.Controls.SetChildIndex(_tiles[i], i);
        _grid.ResumeLayout();
        if (_tiles.Count != shownBefore) PerformLayout(); // jogo abriu ou fechou: a lista cresce ou encolhe junto
        if (SelectedSource != null && !merged.Contains(SelectedSource)) SelectedSource = null; // o app escolhido fechou
        _go.Enabled = !_busy && SelectedSource != null;
        UpdateSummary();
    }

    void Select(Tile tile)
    {
        SelectedSource = tile.Source;
        EscolhidaPelaPessoa = true;
        foreach (var t in _tiles) t.Selected = t == tile;
        _go.Enabled = !_busy;
        UpdateSummary();
    }

    /// <summary>Miniatura em segundo plano (<see cref="MiniaturaDaFonte"/>): a captura fica fora da thread da tela, duas por vez.</summary>
    async void LoadThumbnail(Tile tile)
    {
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_UI_ONLY") == "1") return;
        int w = tile.ThumbSize.Width, h = tile.ThumbSize.Height;
        var src = tile.Source;
        var token = _lifetime.Token;
        Bitmap? thumbnail = null;
        if (tile.Loading) return;
        tile.Loading = true;
        try
        {
            await MiniaturaDaFonte.Portao.WaitAsync(token);
            try
            {
                if (token.IsCancellationRequested || tile.IsDisposed) return;
                thumbnail = await Task.Run(() => MiniaturaDaFonte.Gerar(src, w, h));
                if (!tile.IsDisposed && !token.IsCancellationRequested) { tile.Image = thumbnail; thumbnail = null; }
            }
            finally { MiniaturaDaFonte.Portao.Release(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Info("[transmitir] miniatura indisponível: " + ex.Message); }
        finally { thumbnail?.Dispose(); tile.Loading = false; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed) { _lifetime.Cancel(); _lifetime.Dispose(); _watch.Dispose(); _title.Font.Dispose(); Font.Dispose(); }
        base.Dispose(disposing);
    }

    /// <summary>Miniatura + nome, com borda de destaque quando selecionada.</summary>
    sealed class Tile : Control
    {
        Image? _image;
        bool _selected, _hover;
        public CaptureSource Source { get; }
        public Size ThumbSize { get; }
        public string Caption { get; }
        /// <summary>Há uma captura da prévia em andamento (evita duas ao mesmo tempo na mesma peça).</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Loading { get; set; }

        public Tile(CaptureSource source, string caption, int w, int h)
        {
            Source = source; Caption = caption; ThumbSize = new Size(w, h);
            AccessibleName = caption; AccessibleRole = AccessibleRole.RadioButton; TabStop = true;
            Size = new Size(w + 10, h + 10 + Font.Height + 16);
            Margin = new Padding(6);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            MouseEnter += (_, _) => { _hover = true; Invalidate(); };
            MouseLeave += (_, _) => { _hover = false; Invalidate(); };
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Image? Image { get => _image; set { _image?.Dispose(); _image = value; Invalidate(); } }
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }

        public void FitWidth(int width) => Size = new Size(width, ThumbHeightFor(width) + CaptionHeight + 10);
        /// <summary>A miniatura ocupa a largura do cartão menos a borda; a legenda (ícone e nome) fica numa linha embaixo dela, como no desenho.</summary>
        static int ThumbHeightFor(int width) => Math.Max(1, width - 10) * 9 / 16;
        int CaptionHeight => Font.Height + 16;
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode is Keys.Space or Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = e.SuppressKeyPress = true; }
            base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Surface);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var card = new Rectangle(1, 1, Math.Max(1, Width - 3), Math.Max(1, Height - 3));
            int radius = Math.Clamp(Width / 14, 5, 10); // cartão estreito: cantos e traços menores
            using (var cardPath = Rounded(card, radius))
            {
                using (var bg = new SolidBrush(Theme.SurfaceInput)) g.FillPath(bg, cardPath);
                using var pen = new Pen(_selected ? Theme.Accent : _hover || Focused ? Theme.NeutralHover : Theme.Neutral, _selected ? (Width < 130 ? 2.5f : 3) : (Width < 130 ? 1.5f : 2));
                g.DrawPath(pen, cardPath);
            }
            var thumbRect = new Rectangle(card.X + 4, card.Y + 4, Math.Max(1, card.Width - 8), Math.Max(1, card.Width - 8) * 9 / 16);
            using (var round = Rounded(thumbRect, Math.Max(3, radius - 3)))
            {
                using (var bg = new SolidBrush(Theme.SurfaceRaised)) g.FillPath(bg, round);
                if (_image != null) { g.SetClip(round); g.DrawImage(_image, thumbRect); g.ResetClip(); }
            }
            DrawCaption(g, thumbRect);
            if (_selected) DrawCheck(g, thumbRect);
        }

        /// <summary>A legenda fica embaixo da miniatura, com o ícone de tela ou de janela e o nome em negrito.</summary>
        void DrawCaption(Graphics g, Rectangle thumb)
        {
            var row = new Rectangle(thumb.X, thumb.Bottom, thumb.Width, Math.Max(1, Height - 4 - thumb.Bottom));
            int icon = Width < 130 ? Font.Height * 4 / 5 : Font.Height;
            UiIcons.Draw(g, Source.IsWindow ? UiIcon.Window : UiIcon.Monitor, new Rectangle(row.X + 6, row.Y + (row.Height - icon) / 2, icon, icon), Theme.Text);
            using var bold = new Font(Font.FontFamily, Width < 130 ? Font.Size * 0.88f : Font.Size, FontStyle.Bold, Font.Unit); // cartão estreito: nome um pouco menor, com reticências
            TextRenderer.DrawText(g, Caption, bold, new Rectangle(row.X + 6 + icon + 6, row.Y, Math.Max(1, row.Width - icon - 18), row.Height), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }

        /// <summary>O selo de "esta é a fonte" no canto de cima à direita.</summary>
        static void DrawCheck(Graphics g, Rectangle thumb)
        {
            int size = Math.Clamp(thumb.Width / 6, 14, 20), margin = size >= 20 ? 6 : 4; // selo menor em cartão estreito
            var badge = new Rectangle(thumb.Right - size - margin, thumb.Y + margin, size, size);
            using (var fill = new SolidBrush(Theme.Accent)) g.FillEllipse(fill, badge);
            UiIcons.Draw(g, UiIcon.Check, Rectangle.Inflate(badge, -size / 5, -size / 5), Color.White);
        }

        static GraphicsPath Rounded(Rectangle r, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _image?.Dispose(); _image = null; }
            base.Dispose(disposing);
        }
    }
}

/// <summary>Como as fontes se chamam, em que ordem aparecem e qual já vem marcada: a mesma regra na tela WinForms e na tela web do Transmitir.</summary>
internal static class RegrasDaFonte
{
    public const string SemFontes = "Nenhuma tela ou janela encontrada. Abra o jogo e ele aparece aqui.";

    /// <summary>A fonte atual; senão a janela do último jogo em tela cheia, outra em tela cheia, a do último programa e, por fim, o monitor principal.</summary>
    public static CaptureSource? Inicial(IReadOnlyList<CaptureSource> fontes, CaptureSource? atual, string? ultimoProcesso, Func<CaptureSource, bool>? minimizada = null)
    {
        minimizada ??= s => s.IsMinimized;
        bool DoUltimo(CaptureSource s) => ultimoProcesso != null && s.IsWindow && s.ProcessName.Equals(ultimoProcesso, StringComparison.OrdinalIgnoreCase);
        return (atual != null ? fontes.FirstOrDefault(s => s.Handle == atual.Handle && s.IsWindow == atual.IsWindow) : null)
            ?? fontes.FirstOrDefault(s => DoUltimo(s) && s.IsFullScreen)
            ?? fontes.FirstOrDefault(s => s.IsFullScreen && !minimizada(s)) // o jogo aberto agora antes do que ficou minimizado
            ?? fontes.FirstOrDefault(s => s.IsFullScreen)
            ?? fontes.FirstOrDefault(DoUltimo)
            ?? fontes.FirstOrDefault(s => !s.IsWindow && s.IsPrimary);
    }

    /// <summary>As telas primeiro e as janelas depois, cada grupo na ordem de sempre (o OrderBy do LINQ é estável).</summary>
    public static IEnumerable<CaptureSource> TelasPrimeiro(IEnumerable<CaptureSource> fontes) => fontes.OrderBy(s => s.IsWindow ? 1 : 0);

    /// <summary>"Tela inteira" quando há um monitor só; com vários, "Tela 1 (principal)", "Tela 2"...; janela leva o título dela.</summary>
    public static string Legenda(CaptureSource s, IReadOnlyList<CaptureSource> fontes)
    {
        if (s.IsWindow) return TituloDaJanela(s);
        var telas = fontes.Where(x => !x.IsWindow).ToList();
        if (telas.Count <= 1) return "Tela inteira";
        return $"Tela {telas.IndexOf(s) + 1}" + (s.IsPrimary ? " (principal)" : "");
    }

    static string TituloDaJanela(CaptureSource s)
    {
        var sb = new StringBuilder(256);
        Native.GetWindowText(s.Handle, sb, sb.Capacity);
        var t = sb.ToString().Trim();
        return t.Length > 0 ? t : s.ProcessName;
    }
}

/// <summary>
/// A miniatura de uma fonte: PrintWindow com PW_RENDERFULLCONTENT (pega janelas DirectX na maioria dos casos); tela pela área de trabalho. Se vier preta (jogo em tela cheia
/// exclusiva, janela minimizada), o ícone do jogo. Chame fora da thread da tela, com o <see cref="Portao"/> (duas capturas por vez, somando as duas interfaces).
/// </summary>
internal static class MiniaturaDaFonte
{
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);

    public static readonly SemaphoreSlim Portao = new(2);

    public static Bitmap? Gerar(CaptureSource src, int w, int h)
    {
        Bitmap? shot = null;
        try { shot = src.IsWindow ? CaptureWindow(src.Handle) : CaptureMonitor(src.Handle); } catch { }
        using (shot) return shot != null && !IsBlank(shot) ? Fit(shot, w, h) : IconThumb(src, w, h);
    }

    static Bitmap? CaptureWindow(IntPtr hwnd)
    {
        if (IsIconic(hwnd)) return null;
        Native.GetWindowRect(hwnd, out var r);
        if (r.Width <= 0 || r.Height <= 0) return null;
        var bmp = new Bitmap(r.Width, r.Height);
        using var g = Graphics.FromImage(bmp);
        IntPtr hdc = g.GetHdc();
        bool ok = PrintWindow(hwnd, hdc, 2);
        g.ReleaseHdc(hdc);
        if (!ok) { bmp.Dispose(); return null; }
        return bmp;
    }

    static Bitmap CaptureMonitor(IntPtr monitor)
    {
        var info = new Native.MONITORINFOEX { cbSize = Marshal.SizeOf<Native.MONITORINFOEX>() };
        Native.GetMonitorInfo(monitor, ref info);
        var r = info.rcMonitor;
        var bmp = new Bitmap(r.Width, r.Height);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(r.Left, r.Top, 0, 0, new Size(r.Width, r.Height));
        return bmp;
    }

    static bool IsBlank(Bitmap b)
    {
        int bright = 0;
        for (int i = 1; i <= 8; i++)
            for (int j = 1; j <= 8; j++)
            {
                var c = b.GetPixel(b.Width * i / 9, b.Height * j / 9);
                if (c.R + c.G + c.B > 30) bright++;
            }
        return bright < 3;
    }

    static Bitmap Fit(Bitmap src, int w, int h)
    {
        var dst = new Bitmap(w, h);
        using var g = Graphics.FromImage(dst);
        g.Clear(Theme.VideoMargin);
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        double k = Math.Min((double)w / src.Width, (double)h / src.Height);
        int dw = (int)(src.Width * k), dh = (int)(src.Height * k);
        g.DrawImage(src, (w - dw) / 2, (h - dh) / 2, dw, dh);
        return dst;
    }

    static Bitmap? IconThumb(CaptureSource s, int w, int h)
    {
        var dst = new Bitmap(w, h);
        using var g = Graphics.FromImage(dst);
        g.Clear(Theme.SurfaceRaised);
        try
        {
            var exe = s.IsWindow ? GameName.ExePath(s.ProcessId) : null;
            using var icon = exe != null ? Icon.ExtractAssociatedIcon(exe) : null;
            if (icon != null)
            {
                int size = Math.Min(48, h - 16);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                using var bitmap = icon.ToBitmap();
                g.DrawImage(bitmap, (w - size) / 2, (h - size) / 2, size, size);
            }
        }
        catch { }
        return dst;
    }
}

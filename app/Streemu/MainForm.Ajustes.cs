using Streemu.Ui;
using Streemu.Util;

namespace Streemu;

public sealed partial class MainForm
{
    SettingsView? _settingsPage;
    /// <summary>A página Perfil: o cartão da conta entra nela depois da montagem (MainForm.Conta.cs), quando o servidor tem contas.</summary>
    TableLayoutPanel? _paginaPerfil;
    /// <summary>A linha "Como seus amigos veem:" do cartão do Perfil (cor e insígnia do nome); o RefreshSide a atualiza quando o visual próprio muda.</summary>
    PreviaDoNome? _previaDoNome;

    /// <summary>Quanto levou montar as Configurações no construtor (o evento <c>abrir_pagina</c> "montagem" sai quando a telemetria liga).</summary>
    double _montagemAjustesMs;

    /// <summary>Reutiliza os controles e seus eventos; apenas a categoria escolhida fica na área rolável.</summary>
    Control BuildSettingsPage(Control transmitDetails)
    {
        var cronometro = System.Diagnostics.Stopwatch.StartNew();
        _settingsPage = new SettingsView();
        _chooseAvatar.Text = "Escolher imagem";
        var avatarLigado = BuildAvatarOptions(); // liga o avatar e seus eventos; o PerfilLayout remonta os mesmos controles no cartão novo
        _previaDoNome = new PreviaDoNome(() => _nick.Text, VisualProprio);
        _nick.TextChanged += (_, _) => _previaDoNome.Atualizar(); // a prévia mostra o que a pessoa está digitando
        var menuVisual = CriarMenuDeVisual(); // MainForm.Visual.cs
        _settingsPage.AddCategory("Perfil", _paginaPerfil = SettingsSection("Perfil", PerfilLayout.Montar(_nick, _previaDoNome, _myAvatarBadge!, _chooseAvatar, _removeAvatar, _useDiscordAvatar, DiscordJoinOption(), menuVisual)));
        avatarLigado.Dispose(); // já sem filhos: os controles foram para o cartão
        _settingsPage.AddCategory("Aparência", PaginaAparencia());
        _settingsPage.AddCategory("Assistir", PaginaAssistir());
        _settingsPage.AddCategory("Notificações", PaginaNotificacoes());
        _settingsPage.AddCategory("Conexão", PaginaConexao());
        _settingsPage.AddCategory("Sistema", PaginaSistema());
        _settingsPage.AddCategory("Diagnóstico", PaginaDiagnostico());

        // As tabelas antigas só serviram para montar os controles; os controles funcionais já foram transferidos.
        transmitDetails.Dispose();
        _settingsPage.CategoryChanged += _ => NotificarTela(); // trocar de categoria dentro das Configurações também é troca de tela (MainForm.Telemetria.cs)
        _settingsPage.CategoryOpened += (nome, ms) => Telemetria.UiSinais.AbriuPagina(Telemetria.UiSinais.NomeDaPagina(nome), ms); // só grava o que passa do limite (Telemetria/UiSinais.cs)
        _montagemAjustesMs = cronometro.Elapsed.TotalMilliseconds;
        return _settingsPage;
    }

    /// <param name="noWinForms">A casca web pediu a tela WinForms (<c>config.abrirNoApp</c>, MainForm.ConfigWeb.cs). O Perfil vai sempre à de sempre enquanto a web só tem a frase de que ele chega na fatia F7; o Diagnóstico (sinal da barra) abre a web na aba dele.</param>
    void ShowSettingsAt(string section, bool noWinForms = false)
    {
        _ajustesNoWinForms = noWinForms || SecaoSoDoWinForms(section);
        _categoriaPedidaNaWeb = _ajustesNoWinForms ? null : AbaDaWebDaSecao(section); // a página lê no config.obter (irPara)
        bool jaNaWeb = _telaNaCasca == "configuracoes"; // com as Configurações já à vista na casca não há "entrada": a página precisa de um aviso para ler o pedido
        _telaAdiada = true; // a vista e a categoria mudam juntas: sai um "tela" só, com a seção certa (MainForm.Telemetria.cs)
        try
        {
            ShowSettings();
            _settingsPage?.SelectCategory(section);
        }
        finally { _telaAdiada = false; }
        if (!_settingsView) _categoriaPedidaNaWeb = null; // o ShowSettings saiu cedo (ex.: preparando uma live): o pedido não pode ficar para uma abertura futura
        if (jaNaWeb && _categoriaPedidaNaWeb != null && _telaNaCasca == "configuracoes" && _cascaPaginaPronta) _cascaWeb?.EmitirTelaAberta("configuracoes");
        NotificarTela();
        TickTelemetria();
    }

    static IEnumerable<Control> Descendants(Control parent) => parent.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(Descendants(c)));

    // A home e Configurações têm colunas diferentes; cada uma mede os próprios textos.
    void WrapLabelsTo(Control root)
    {
        if (root is SettingsView) { root.PerformLayout(); return; }
        int width = Math.Max(UiScale.Dp(this, 240), root.ClientSize.Width - root.Padding.Horizontal - UiScale.Dp(this, 80));
        // Campos e menus de Configurações (itens 4 e 8 do diagnóstico de UX, #138) encolhem em SettingsLayout.Constrain, que limita cada campo à largura
        // da categoria e deixa o botão ao lado descer de linha; não há uma segunda conta de largura aqui para não disputar com ela.
        foreach (var label in _wrapLabels.Where(l => !l.IsDisposed)) label.MaximumSize = new Size(Math.Max(1, width), 0);
    }

    static TableLayoutPanel SettingsSection(string title, params Control[] rows)
    {
        var table = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Margin = Padding.Empty };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.Controls.Add(new Label { Text = title, AutoSize = true, Font = UiTypography.Create(UiTypography.PageTitle, FontStyle.Bold), Margin = new Padding(0, 0, 0, 26) }, 0, 0);
        foreach (var row in rows)
        {
            row.Margin = new Padding(0, 0, 0, 14);
            row.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            table.Controls.Add(row, 0, table.Controls.Count);
        }
        return table;
    }


    static Control Disclosure(string title, params Control[] controls)
    {
        return new SettingsDisclosure(title, controls);
    }

    Control LogToggle()
    {
        _log.Dock = DockStyle.None;
        _log.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _log.Height = UiScale.Dp(this, 170);
        return Disclosure("Log ao vivo", _log);
    }
}

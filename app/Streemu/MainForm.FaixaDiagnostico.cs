using Streemu.Net;
using Streemu.Telemetria;
using Streemu.Util;
using Streemu.Ui.Web;

namespace Streemu;

/// <summary>
/// A faixa do diagnóstico, no lugar da janela que abria na primeira abertura, antes de a pessoa sequer entrar (assustava e tomava o lugar da Mumu).
/// Aparece no topo só depois de a pessoa entrar e estar num grupo, com os mesmos caminhos da spec 018 (D13): Tudo certo e Desligar (do mesmo tamanho,
/// para desligar não custar mais que aceitar), Saiba mais e o link discreto para a política. Quem tinha desligado antes vê a faixa uma vez, com o texto
/// da camada essencial (seção 2.1), e continua desligado.
/// Fica até ser fechada por um botão; até lá nada do diagnóstico sobe (<see cref="Envio.Aguardando"/>).
/// </summary>
public sealed partial class MainForm
{
    readonly FlowLayoutPanel _faixaDiagnostico = new() { Dock = DockStyle.Top, AutoSize = true, Visible = false, WrapContents = true, Padding = new Padding(12, 6, 12, 6) };
    readonly Label _faixaDiagnosticoTexto = new() { AutoSize = true, Padding = new Padding(0, 7, 10, 0) };
    readonly Button _faixaDiagnosticoDesligar = new() { Text = "Desligar", AutoSize = true };
    readonly Button _faixaDiagnosticoSaibaMais = new() { Text = "Saiba mais", AutoSize = true };
    readonly ToolTip _faixaDiagnosticoDica = new() { AutoPopDelay = 30000 };
    readonly LinkLabel _faixaDiagnosticoPolitica = new() { Text = TextoDiagnostico.TextoDoLink, AutoSize = true, Padding = new Padding(4, 7, 0, 0), Margin = Padding.Empty };

    /// <summary>A faixa está pedida: na faixa de sempre ou, com a interface nova, na casca (MainForm.AvisosWeb.cs).</summary>
    bool _faixaDiagnosticoAberta;

    /// <summary>Sem conta ou sem grupo a pessoa ainda está chegando: o aviso espera ela ter onde usar o app.</summary>
    bool PodeMostrarFaixaDiagnostico => _conta is { TemConta: true } conta && conta.Grupos.Count > 0 && _entrada is not { Visible: true };

    /// <summary>Monta a faixa escondida. Fica no topo como a de atualização (a ordem do encaixe é refeita em MainForm.Janela.cs).</summary>
    void CriarFaixaDiagnostico()
    {
        var entendi = new Button { Text = "Tudo certo", AutoSize = true };
        var saibaMais = _faixaDiagnosticoSaibaMais; // campo: a faixa do uso (MainForm.Uso.cs) o esconde
        // Tudo certo e Desligar saem do mesmo tamanho (D13): a largura mínima é igual e maior que o texto de qualquer um dos dois
        entendi.MinimumSize = _faixaDiagnosticoDesligar.MinimumSize = new Size(UiScale.Dp(this, 110), 0);
        Theme.StyleButton(entendi, true); Theme.StyleButton(_faixaDiagnosticoDesligar, false); Theme.StyleButton(saibaMais, false);
        entendi.Click += (_, _) => FecharFaixaDiagnostico();
        _faixaDiagnosticoDesligar.Click += (_, _) => DesligarPelaFaixa();
        _faixaDiagnosticoPolitica.LinkBehavior = LinkBehavior.HoverUnderline;
        _faixaDiagnosticoPolitica.UseCompatibleTextRendering = false;
        _faixaDiagnosticoPolitica.LinkClicked += (_, _) => Conta.AbrirNavegador(TextoDiagnostico.UrlPolitica);
        saibaMais.Click += (_, _) => MostrarSobreDiagnostico();
        _faixaDiagnostico.BackColor = Theme.SurfaceRaised;
        _faixaDiagnosticoTexto.ForeColor = Theme.Text;
        _faixaDiagnosticoPolitica.BackColor = Color.Transparent;
        _faixaDiagnosticoPolitica.LinkColor = _faixaDiagnosticoPolitica.VisitedLinkColor = Theme.AccentText;
        _faixaDiagnostico.Controls.AddRange(new Control[] { _faixaDiagnosticoTexto, entendi, _faixaDiagnosticoDesligar, saibaMais, _faixaDiagnosticoPolitica });
        Controls.Add(_faixaDiagnostico);
        _faixaDiagnostico.SendToBack();
    }

    /// <summary>O texto curto na faixa; o aviso inteiro de antes fica na dica do texto, e a página completa no "Saiba mais".</summary>
    void MostrarFaixaDiagnostico()
    {
        var modo = Envio.ModoDosAjustes(_state);
        _faixaEhDoUso = false; _faixaDiagnosticoSaibaMais.Visible = true; // a mesma faixa serve ao aviso do uso (MainForm.Uso.cs)
        _faixaDiagnosticoTexto.Text = TextoDiagnostico.Faixa(modo);
        _faixaDiagnosticoDica.SetToolTip(_faixaDiagnosticoTexto, TextoDiagnostico.Aviso(modo));
        _faixaDiagnosticoDesligar.Visible = modo == ModoEnvio.Completo; // quem já escolheu desligar ou anônimo muda isso em Ajustes
        _faixaDiagnosticoAberta = true;
        AplicarFaixas();
        CorrigirOrdemDoEncaixe();
        AvisarModulo(AvisosDaPonte.Nome);
    }

    /// <summary>"Desligar" da faixa: o mesmo caminho do interruptor de Ajustes (vira Desligado, não anônimo).</summary>
    void DesligarPelaFaixa()
    {
        _teleEnviar.Checked = false;
        FecharFaixaDiagnostico();
    }

    void FecharFaixaDiagnostico()
    {
        _faixaDiagnosticoAberta = false;
        AplicarFaixas();
        AvisarModulo(AvisosDaPonte.Nome);
        if (_faixaEhDoUso) { _faixaEhDoUso = false; MarcarAvisoDoUsoVisto(); } // o aviso do uso não mexe no do diagnóstico (nem libera o envio dele)
        else MarcarAvisoDiagnosticoVisto();
    }
}

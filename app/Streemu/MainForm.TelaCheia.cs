namespace Streemu;

/// <summary>
/// Saída da tela cheia do palco de lives pelo teclado da janela principal e a volta de minimizada com ela ligada. Fica fora do MainForm.Janela.cs para dar menos conflito.
/// </summary>
public sealed partial class MainForm
{
    /// <summary>
    /// Esc sai da tela cheia do palco quando o foco está na janela do app (por exemplo, depois de clicar na margem escura entre os vídeos). Com o foco no
    /// vídeo, quem pega o Esc é o <see cref="Ui.Multistream.StageEscape"/> do palco (decisão de 13/11/2026: sai da tela cheia em vez de fechar a live).
    /// O Cinema trata o próprio Esc (FilmeTela e StreamTela); aqui só o palco de lives, para não alternar duas vezes.
    /// </summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && SairDaTelaCheiaDoPalco()) return true;
        if (TeclaNoVideoDaCasca(keyData)) return true; // MainForm.CinemaWeb.cs
        if (TryScaleKey(keyData)) return true; // MainForm.Escala.cs
        return base.ProcessCmdKey(ref msg, keyData);
    }

    bool SairDaTelaCheiaDoPalco()
    {
        if (!_fullscreenStage || !_stageView) return false; // _filmeView continua verdadeiro quando uma live entra por cima do filme em tela cheia
        ToggleFullscreen();
        return true;
    }

    /// <summary>Tira a janela de minimizada (o passo do <c>ShowMain</c>). Com a tela cheia ainda ligada volta maximizada: em Normal ela ficava sem moldura e pequena, sem ocupar o monitor.</summary>
    void Desminimizar()
    {
        if (WindowState == FormWindowState.Minimized) WindowState = _fullscreenStage ? FormWindowState.Maximized : FormWindowState.Normal;
    }
}

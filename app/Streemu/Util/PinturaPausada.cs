using System.Runtime.InteropServices;

namespace Streemu.Util;

/// <summary>
/// Segura a pintura de uma janela enquanto ela troca de tela e pinta tudo de uma vez no fim. Sem isso, cada controle que aparece, some ou muda de
/// lugar se pinta na hora, e quem olha via ~0,3 s de pedaços da tela anterior misturados com a nova (vídeo de 2026-11-16).
/// Uso: <c>using (new PinturaPausada(this)) { painelA.Visible = false; painelB.Visible = true; PerformLayout(); }</c>
/// </summary>
internal sealed class PinturaPausada : IDisposable
{
    const int WmSetRedraw = 0x000B;
    const uint RdwInvalidate = 0x1, RdwErase = 0x4, RdwAllChildren = 0x80, RdwUpdateNow = 0x100, RdwFrame = 0x400;
    readonly List<Control> _controles = [];

    public PinturaPausada(Control control)
    {
        if (!control.IsHandleCreated || !control.Visible) return; // sem janela à vista não há o que segurar
        Pausar(control);
    }

    /// <summary>
    /// Segura só estes controles, não a janela. Para quando há na janela uma WebView2 (a barra lateral web) que NÃO pode sair da composição: segurar a janela inteira tira toda WebView2 filha dela da tela até o
    /// Dispose, e o navegador ainda leva ~0,1 a 0,3 s para voltar (barra vazia a cada troca, medido com <c>--piscada-check --web</c>). Controle sem handle (ainda não criado) fica de fora.
    /// </summary>
    public PinturaPausada(IEnumerable<Control> controles)
    {
        foreach (var c in controles) if (c.IsHandleCreated && !c.IsDisposed) Pausar(c);
    }

    void Pausar(Control control)
    {
        _controles.Add(control);
        SendMessage(control.Handle, WmSetRedraw, IntPtr.Zero, IntPtr.Zero);
    }

    public void Dispose()
    {
        foreach (var control in _controles) Soltar(control);
        _controles.Clear();
    }

    static void Soltar(Control control)
    {
        if (control is not { IsDisposed: false, IsHandleCreated: true }) return;
        SendMessage(control.Handle, WmSetRedraw, (IntPtr)1, IntPtr.Zero);
        // WM_SETREDRAW(TRUE) liga WS_VISIBLE em toda janela que não o tem, também na que o WinForms escondeu durante a pausa (a lista de painéis da troca de tela inclui os escondidos com handle).
        // Campo de 2026-12-14 (barra web de pé: a pausa só segura painéis): Início -> Cinema -> Início deixava o painel da tela anterior "visível" para o Windows e por cima, e a área ficava vazia com o fundo liso.
        // Quem manda na visibilidade é o Control.Visible.
        // Janela escondida (bandeja) nunca chega aqui: o construtor e PausaDaTrocaDeTela não pausam sem a janela à vista, então o filho segue com o WS_VISIBLE de antes e a tela volta inteira ao reabrir.
        if (!control.Visible) ShowWindow(control.Handle, SwHide);
        // RDW_ALLCHILDREN não sai: sem ele o item da barra e outros filhos ficam sem repintar (medido com `StreemuInterface --piscada-check`, 2026-12-13: o estado final diferia de um repaint forçado
        // em 8 de 8 trocas, com a barra marcando a tela antiga). A pausa também não serve para a troca web para web (veja ApplyView).
        RedrawWindow(control.Handle, IntPtr.Zero, IntPtr.Zero, RdwInvalidate | RdwErase | RdwFrame | RdwAllChildren | RdwUpdateNow);
    }

    const int SwHide = 0;
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr hWnd, IntPtr update, IntPtr region, uint flags);
}

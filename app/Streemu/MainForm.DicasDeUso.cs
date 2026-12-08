using Streemu.Util;

namespace Streemu;

/// <summary>
/// Dicas de uso discretas da interface (relato de 2026-11-24: ninguém entendia o que a seta da barra lateral fazia). Cada dica aparece até a pessoa
/// usar o recurso uma vez, e "Mostrar dicas de uso" em Ajustes > Aparência desliga todas.
/// </summary>
public sealed partial class MainForm
{
    readonly CheckBox _dicasDeUso = new Ui.ToggleSwitch { Text = "Mostrar dicas de uso", AutoSize = true };

    void IniciarDicasDeUso()
    {
        _dicasDeUso.Checked = _state.DicasDeUso;
        _dicasDeUso.CheckedChanged += (_, _) => AplicarDicasDeUso(_dicasDeUso.Checked);
        AtualizarDicaDaBarra();
    }

    /// <summary>
    /// A regra única de ligar ou desligar as dicas: a tela WinForms (o interruptor) e a casca web (<c>config.definir</c>, MainForm.ConfigWeb.cs) chamam este método. Grava, atualiza a dica da barra, deixa o
    /// interruptor igual ao estado e avisa a página (<c>config.mudou</c>). A guarda no começo corta o retorno do próprio <c>CheckedChanged</c> quando a mudança veio da web.
    /// </summary>
    void AplicarDicasDeUso(bool ligadas)
    {
        if (_state.DicasDeUso == ligadas && _dicasDeUso.Checked == ligadas) return;
        _state.DicasDeUso = ligadas;
        if (!Automated) _state.Save();
        AtualizarDicaDaBarra();
        if (_dicasDeUso.Checked != ligadas) _dicasDeUso.Checked = ligadas;
        NotificarConfigWeb();
    }

    /// <summary>A dica do botão de recolher vale até o primeiro uso e só com as dicas ligadas. Ex.: <c>AtualizarDicaDaBarra()</c> depois de mudar o estado.</summary>
    void AtualizarDicaDaBarra()
    {
        bool dica = _state.DicasDeUso && !_state.DicaBarraVista;
        _side.DicaToggle = dica;
        if (_flyout != null) _flyout.Panel.DicaToggle = dica;
    }

    /// <summary>A pessoa usou o botão de recolher: a dica some para sempre.</summary>
    void DispensarDicaDaBarra()
    {
        if (_state.DicaBarraVista) return;
        _state.DicaBarraVista = true;
        if (!Automated) _state.Save();
        AtualizarDicaDaBarra();
    }
}

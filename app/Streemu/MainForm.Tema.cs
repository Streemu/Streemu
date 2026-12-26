using Microsoft.Win32;
using Streemu.Ui;
using Streemu.Util;

namespace Streemu;

/// <summary>O botão de tema da barra lateral: escuro (padrão) ou claro, guardado no estado do usuário. As Configurações da casca web têm também o automático, que segue o tema dos apps do Windows.</summary>
public sealed partial class MainForm
{
    /// <summary>
    /// Chamado depois do <see cref="Theme.Apply"/>. Tudo nasce no tema escuro (os campos da janela copiam cores antes de o estado ser lido); se o escolhido da
    /// última vez foi o claro, a mesma troca do botão converte os controles já criados, sem transição porque a janela ainda não está na tela.
    /// </summary>
    void InitTheme()
    {
        _side.ThemeClicked += hole => ToggleTheme(hole);
        if (_state.TemaAutomatico) _state.TemaClaro = WindowsUsaTemaClaro(_state.TemaClaro);
        if (_state.TemaClaro) ThemeSwitch.Set(this, light: true);
        _side.SetThemeLight(Theme.IsLight, animate: false);
        UserPreferenceChangedEventHandler aoMudarOWindows = (_, e) =>
        {
            if (e.Category != UserPreferenceCategory.General || !IsHandleCreated || IsDisposed) return; // vem de outra thread
            try { BeginInvoke(() => { if (!IsDisposed && _state.TemaAutomatico) AplicarTema(WindowsUsaTemaClaro(Theme.IsLight), Rectangle.Empty); }); }
            catch (InvalidOperationException) { } // a janela está fechando
        };
        SystemEvents.UserPreferenceChanged += aoMudarOWindows;
        Disposed += (_, _) => SystemEvents.UserPreferenceChanged -= aoMudarOWindows; // evento estático: sem isto a janela fechada ficaria presa nele
    }

    /// <summary>
    /// Troca de tema com a transição suave. <paramref name="holeOnScreen"/> é o botão: fica fora da foto para o puxador deslizar ao vivo.
    /// Testes automáticos e o modo local não gravam a escolha (regra 3 do AGENTS.md).
    /// </summary>
    void ToggleTheme(Rectangle holeOnScreen)
    {
        _state.TemaAutomatico = false; // quem clica no botão escolheu o tema: deixa de seguir o Windows
        AplicarTema(!Theme.IsLight, holeOnScreen);
    }

    /// <summary>A escolha das Configurações da casca web: <c>escuro</c>, <c>claro</c> ou <c>automatico</c>.</summary>
    void DefinirTema(string tema)
    {
        _state.TemaAutomatico = tema == "automatico";
        bool claro = _state.TemaAutomatico ? WindowsUsaTemaClaro(Theme.IsLight) : tema == "claro";
        if (claro != Theme.IsLight) AplicarTema(claro, Rectangle.Empty);
        else PersistTheme(claro);
    }

    /// <summary>O "modo do aplicativo" do Windows; sem resposta, fica o que está.</summary>
    static bool WindowsUsaTemaClaro(bool atual)
    {
        try
        {
            using var chave = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return chave?.GetValue("AppsUseLightTheme") is int v ? v != 0 : atual;
        }
        catch { return atual; }
    }

    void AplicarTema(bool light, Rectangle holeOnScreen)
    {
        if (light == Theme.IsLight) return;
        _side.SetThemeLight(light, animate: true);
        _flyout?.Panel.SetThemeLight(light, animate: true);
        ThemeSwitch.Set(this, light, holeOnScreen.IsEmpty ? null : holeOnScreen, PersistTheme);
        if (_tray?.ContextMenuStrip is { } trayMenu) TrayVisuals.Style(trayMenu); // o menu da bandeja nasce uma vez e não está em OpenForms
    }

    void PersistTheme(bool light)
    {
        _state.TemaClaro = light;
        if (_localMode || TestDir != null) return;
        _state.Save();
    }
}

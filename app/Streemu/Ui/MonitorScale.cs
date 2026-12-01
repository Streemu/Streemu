using System.Runtime.InteropServices;

namespace Streemu.Ui;

/// <summary>
/// A escala do Windows do monitor onde o selo vai ficar, não a de onde a janela está agora: com monitores de escalas diferentes, medir pela janela dá o
/// tamanho errado no primeiro quadro depois de mudar o selo de monitor (spec 040, 5.2).
/// Uso: <c>double scale = MonitorScale.Of(monitorBounds, fallbackDpi: DeviceDpi);</c>
/// </summary>
public static class MonitorScale
{
    const uint MonitorDefaultToNearest = 2;
    const int EffectiveDpi = 0;

    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point p, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    /// <summary>Escala (1,0 = 96 dpi) do monitor que contém o centro de <paramref name="monitor"/>; usa <paramref name="fallbackDpi"/> se o Windows não responder.</summary>
    public static double Of(Rectangle monitor, int fallbackDpi)
    {
        try
        {
            var center = new Point(monitor.Left + monitor.Width / 2, monitor.Top + monitor.Height / 2);
            if (GetDpiForMonitor(MonitorFromPoint(center, MonitorDefaultToNearest), EffectiveDpi, out uint dpi, out _) == 0 && dpi > 0) return dpi / 96.0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { } // Windows sem a API: segue com a escala da janela
        return fallbackDpi / 96.0;
    }
}

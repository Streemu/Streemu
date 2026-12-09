using System.Globalization;
using System.Text.RegularExpressions;

namespace Streemu.Media;

/// <summary>
/// Escolha do player de quem assiste pela taxa de quadros da live. Regra pura (sem processo nem rede), para o teste cobrir sem abrir nada.
/// </summary>
public static class PlayerPorFps
{
    // "1440p 120 FPS", "Fonte 90 FPS" (<see cref="Preset.Short"/>); o número vem antes de "FPS"
    static readonly Regex Fps = new(@"(?<!\d)(\d{1,3})\s*FPS", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// Verdadeiro quando a live acima de 60 FPS deve abrir direto pelo Direct3D 11 (mpv). Medido em 2026-11-30 com um vídeo 3440x1440 a 120 FPS
    /// (RTX 4070 Ti, monitor de 165 Hz): o ffplay só exibe cerca de 60 quadros por segundo, com Vulkan ou sem (723 de 1440 quadros descartados com
    /// Vulkan, 682 sem), e a imagem fica picotada mesmo com a rede limpa; o mpv no Direct3D 11 não descartou nenhum. Até 60 FPS o ffplay dá conta,
    /// então nada muda. Sem a qualidade, vazia ou sem número de FPS, devolve falso (o caminho de sempre).
    /// </summary>
    public static bool AbrePeloDirect3D(string? qualidade) => FpsDaQualidade(qualidade) > 60;

    /// <summary>
    /// Os quadros por segundo que a qualidade anunciada diz ("1440p 120 FPS" → 120); 0 se não diz. É o plano B da <see cref="VigiaDoPlayer"/> quando o player não
    /// mede o fps do fluxo (o mpv da live já chegou a dar 0 no container-fps com SRT/mpegts).
    /// </summary>
    public static int FpsDaQualidade(string? qualidade)
    {
        if (string.IsNullOrWhiteSpace(qualidade)) return 0;
        var m = Fps.Match(qualidade);
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int fps) ? fps : 0;
    }
}

namespace Streemu.Ui;

/// <summary>Como a pilha de fotos do selo fica: quantas fotos aparecem e quantos viram o "+K" (spec 040, seção 4.3).</summary>
public readonly record struct ViewersStack(int Photos, int Extra)
{
    public bool HasExtraChip => Extra > 0;
    public int Slots => Photos + (HasExtraChip ? 1 : 0);
}

/// <summary>
/// A conta da pilha de quem assiste, sem tela, para ser testada (como <see cref="RosterLayout"/>). O selo é pequeno e sempre por cima do jogo:
/// a pilha tem teto de 5 espaços, então com 16 pessoas ocupa o mesmo que com 6.
/// Uso: <c>var stack = LiveViewersLayout.Fit(8); /* 4 fotos + "+4" */ int px = LiveViewersLayout.PhotoPx(scale: 1.5, monitorHeight: 2160);</c>
/// </summary>
public static class LiveViewersLayout
{
    public const int MaxSlots = 5, PhotoDp = 24, StepDp = 17, InnerMarginDp = 4, MonitorHeightDivisor = 45;
    static readonly double[] SizeFactor = { 0.8, 1.0, 4.0 / 3.0 };

    /// <summary>Até <see cref="MaxSlots"/> pessoas aparecem todas; com mais, 4 fotos e o "+K" com o resto.</summary>
    public static ViewersStack Fit(int watching)
    {
        if (watching <= 0) return new ViewersStack(0, 0);
        if (watching <= MaxSlots) return new ViewersStack(watching, 0);
        return new ViewersStack(MaxSlots - 1, watching - (MaxSlots - 1));
    }

    /// <summary>Passo, margem interna e corte entre fotos, na mesma proporção da foto (24 : 17 : 4 : 2), para tudo crescer junto em 4K.</summary>
    public static int StepPx(int photoPx) => Math.Max(1, (int)Math.Round(photoPx * StepDp / (double)PhotoDp));
    public static int MarginPx(int photoPx) => Math.Max(1, (int)Math.Round(photoPx * InnerMarginDp / (double)PhotoDp));
    public static int CutPx(int photoPx) => Math.Max(1, (int)Math.Round(photoPx * 2 / (double)PhotoDp));

    /// <summary>Monitor mais largo que 1,9:1 (21:9 e 32:9): onde a opção "perto do centro" vale.</summary>
    public static bool IsWide(Rectangle monitor) => monitor.Height > 0 && (double)monitor.Width / monitor.Height > 1.9;

    /// <summary>A faixa central 16:9 de um monitor largo (altura × 16/9, centralizada): onde o selo ancora com "perto do centro". Em monitor que não é largo, é o monitor todo.</summary>
    public static Rectangle CentralArea(Rectangle monitor)
    {
        if (!IsWide(monitor)) return monitor;
        int width = (int)Math.Round(monitor.Height * 16.0 / 9.0);
        return new Rectangle(monitor.Left + (monitor.Width - width) / 2, monitor.Top, width, monitor.Height);
    }

    /// <summary>Largura da parte escura em dp (tamanho M); zero quando ninguém assiste e ela não aparece.</summary>
    public static int DarkPartWidthDp(ViewersStack stack) =>
        stack.Slots == 0 ? 0 : RosterLayout.WidthOf(stack.Slots, PhotoDp, StepDp) + 2 * InnerMarginDp;

    /// <summary>Monitor com largura e altura maiores que 0; sem isso o selo não monta o quadro (PhotoPx lança de propósito).</summary>
    public static bool MonitorValido(Rectangle monitor) => monitor.Width > 0 && monitor.Height > 0;

    /// <summary>
    /// Foto em pixels: o maior entre o tamanho em dp na escala do Windows e 1/45 da altura do monitor, para o selo não ficar minúsculo em 4K com escala
    /// baixa. <paramref name="size"/> é o P/M/G do selo (0, 1, 2).
    /// </summary>
    public static int PhotoPx(double scale, int monitorHeight, int size = 1)
    {
        if (scale <= 0) throw new ArgumentOutOfRangeException(nameof(scale), scale, "esperado: escala do Windows maior que 0 (ex.: 1.5)");
        if (monitorHeight <= 0) throw new ArgumentOutOfRangeException(nameof(monitorHeight), monitorHeight, "esperado: altura do monitor em pixels, maior que 0 (ex.: 1440)");
        double factor = SizeFactor[Math.Clamp(size, 0, SizeFactor.Length - 1)];
        return (int)Math.Round(Math.Max(PhotoDp * scale, (double)monitorHeight / MonitorHeightDivisor) * factor);
    }
}

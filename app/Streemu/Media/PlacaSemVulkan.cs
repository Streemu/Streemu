namespace Streemu.Media;

/// <summary>
/// O que o app lembra de uma placa em que o Vulkan do ffplay abre mas não decodifica vídeo. Fica em <c>estado.json</c> (<c>AppState.VulkanSemDecodificacao</c>).
/// <see cref="Placas"/> é a chave da placa com o driver (<see cref="VulkanMemoria.Chave"/>); <see cref="DesdeUnixMs"/> (ms Unix, UTC) conta o prazo do reteste
/// (<see cref="VulkanMemoria.Reteste"/>); <see cref="Direct3DNaoServe"/> diz que o Direct3D 11 também não deu certo e o app fica como antes (ffplay);
/// <see cref="UltimaFalhaUnixMs"/> é o instante da última falha do Direct3D 11 que foi contada.
/// </summary>
public sealed record VulkanSemDecodificacao(string Placas, long DesdeUnixMs, int FalhasDirect3D, bool Direct3DNaoServe, long UltimaFalhaUnixMs);

/// <summary>
/// Regra pura (sem Win32, WMI nem janela) de quando as próximas lives de amigo preferem o Direct3D 11 porque a placa não decodifica pelo Vulkan.
/// Intel UHD (i3-1005G1, driver 31.0.101.2130) e uma RX 550: o ffplay escreve que falta a extensão VK_KHR_video_decode_queue e segue na CPU, sem sair; na
/// LIV-913 (2027-01-01) o notebook descartou cerca de 43 de 60 quadros por segundo. É diferente da <see cref="VulkanMemoria"/>: lá o Vulkan FALHA e é evitado
/// (a volta é a CPU); aqui o Direct3D 11 é só preferido, e se ele não servir a volta é o ffplay de sempre.
/// </summary>
public static class PlacaSemVulkan
{
    /// <summary>Falhas comuns do Direct3D 11 (sem vídeo, caiu, não acompanhou ou imagem travada) para desistir dele nesta placa.</summary>
    public const int FalhasDirect3DParaDesistir = 2;

    /// <summary>Falhas comuns mais próximas que isto da última contada são o mesmo episódio (várias lives juntas) e contam uma vez.</summary>
    public static readonly TimeSpan MesmoEpisodio = TimeSpan.FromMinutes(10);

    /// <summary>Uma falha comum mais antiga que isto está esquecida: a próxima recomeça a conta em 1.</summary>
    public static readonly TimeSpan FalhaEsquecida = TimeSpan.FromDays(7);

    /// <summary>Verdadeiro só se o registro é destas mesmas placas e drivers, o prazo não venceu e o Direct3D 11 ainda não se mostrou ruim.</summary>
    public static bool Preferir(VulkanSemDecodificacao? registro, string placasAtuais, DateTimeOffset agora)
        => registro is { Direct3DNaoServe: false } && placasAtuais.Length > 0 && registro.Placas == placasAtuais && !Vencido(registro, agora);

    /// <summary>
    /// O ffplay avisou que esta placa não decodifica pelo Vulkan. Na mesma placa e dentro do prazo não muda nada, também quando o Direct3D 11 não serve:
    /// a volta ao ffplay dá o mesmo aviso, e recomeçar o registro abriria o Direct3D 11 de novo, em laço. Placa ou driver diferente, ou prazo vencido, recomeça.
    /// Sem chave de placa nada é lembrado.
    /// </summary>
    public static VulkanSemDecodificacao? RegistrarAviso(VulkanSemDecodificacao? registro, string placasAtuais, DateTimeOffset agora)
    {
        if (placasAtuais.Length == 0) return registro;
        if (registro != null && registro.Placas == placasAtuais && !Vencido(registro, agora)) return registro;
        return new VulkanSemDecodificacao(placasAtuais, agora.ToUnixTimeMilliseconds(), 0, false, 0);
    }

    /// <summary>
    /// O Direct3D 11 preferido falhou. Definitiva (não abriu, ou sem decodificação por hardware) ou a segunda falha comum de episódios diferentes
    /// (<see cref="MesmoEpisodio"/>, <see cref="FalhaEsquecida"/>): o app desiste dele nesta placa, com o prazo contando de agora. Sem registro, de outra placa
    /// ou já desistido não muda nada.
    /// </summary>
    public static VulkanSemDecodificacao? RegistrarFalhaDirect3D(VulkanSemDecodificacao? registro, string placasAtuais, DateTimeOffset agora, bool definitiva)
    {
        if (registro == null || placasAtuais.Length == 0 || registro.Placas != placasAtuais || registro.Direct3DNaoServe) return registro;
        long agoraMs = agora.ToUnixTimeMilliseconds();
        int falhas = registro.FalhasDirect3D + 1;
        if (!definitiva && registro.FalhasDirect3D > 0)
        {
            // em módulo: com o relógio atrasado a "última" fica no futuro, e isso não pode prender a conta
            var distancia = TimeSpan.FromMilliseconds(Math.Abs(agoraMs - registro.UltimaFalhaUnixMs));
            // o instante não anda com a falha repetida: senão uma sequência de falhas esticaria o episódio para sempre
            if (distancia < MesmoEpisodio) return registro;
            if (distancia > FalhaEsquecida) falhas = 1;
        }
        var contado = registro with { FalhasDirect3D = falhas, UltimaFalhaUnixMs = agoraMs };
        if (!definitiva && falhas < FalhasDirect3DParaDesistir) return contado;
        return contado with { Direct3DNaoServe = true, DesdeUnixMs = agoraMs };
    }

    static bool Vencido(VulkanSemDecodificacao registro, DateTimeOffset agora)
        => agora.ToUnixTimeMilliseconds() >= registro.DesdeUnixMs + (long)VulkanMemoria.Reteste.TotalMilliseconds;
}

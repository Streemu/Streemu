using System.Text.RegularExpressions;

namespace Streemu.Media;

/// <summary>
/// Conta os pacotes que o SRT desistiu de esperar (o que vira borrão na imagem) a partir da linha que o ffplay e o mpv escrevem no stderr, ex.:
/// <c>SRT.br: @1000238203: RCV-DROPPED 4 packet(s). Packet seqno %356023486 delayed for 55.510 ms ++SUPPRESSED: 8</c>.
/// O <c>++SUPPRESSED: N</c> do próprio SRT NÃO entra na conta: ele soma as linhas suprimidas desde a última escrita, que pode ter sido minutos antes
/// (no log de 2026-11-30, "RCV-DROPPED 5 ... ++SUPPRESSED: 148" às 15:12:06, depois de uma linha às 15:11:01). Somar aqui jogaria descartes antigos
/// na janela de 2 s de agora e deixaria o aviso vermelho sem motivo. Numa tempestade, a perda no túnel ainda põe o aviso em "rede oscilando".
/// Uso: <c>SrtDescartes.Contar(linha)</c> devolve 0 quando a linha não é essa.
/// </summary>
public static class SrtDescartes
{
    static readonly Regex Dropped = new(@"RCV-DROPPED (\d+) packet", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));

    public static long Contar(string? linha)
    {
        if (linha == null || !linha.Contains("RCV-DROPPED", StringComparison.Ordinal)) return 0;
        try
        {
            if (Dropped.Match(linha) is not { Success: true } m || !long.TryParse(m.Groups[1].Value, out long pacotes)) return 0;
            return Math.Min(pacotes, 1_000_000);
        }
        catch (RegexMatchTimeoutException) { return 0; }
    }
}

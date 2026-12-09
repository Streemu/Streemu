namespace Streemu.Telemetria;

/// <summary>
/// De um contador ACUMULADO de quadros descartados do player (o <c>frame-drop-count</c> do mpv) tira o que caiu em cada intervalo. Regra pura, sem relógio nem I/O.
/// Motivo (live de 2026-12-08): o mpv ficou ~17 min a ~9 fps, descartando ~81 quadros/s, e só o acumulado ia para o log; o acumulado ZERA quando o player
/// reabre e também SEM reabrir, quando o host pausa/reabre a captura (reinício do fluxo). Por isso <b>qualquer queda do acumulado é um reinício</b>: o delta é o
/// valor novo (o que foi descartado desde o zero) e <see cref="Zerou"/> conta a queda. Sem amostra (nulo) nada muda: o próximo delta cobre o intervalo todo.
/// Uma instância por contador (exibição e decodificador são contadores diferentes). Não é segura entre threads: quem usa serializa.
/// </summary>
public sealed class DescartesDoPlayer
{
    long? _anterior;

    /// <summary>Soma dos deltas desde a primeira amostra, atravessando reinícios.</summary>
    public long Total { get; private set; }

    /// <summary>Quantas vezes o acumulado caiu (reinício do contador, com o player reaberto ou não).</summary>
    public int Zerou { get; private set; }

    /// <summary>
    /// Registra a leitura do acumulado e devolve o delta desde a anterior; nulo se não houve leitura. A primeira leitura só fixa a base (delta 0): o que veio
    /// antes de a série começar não é desta série.
    /// </summary>
    public long? Delta(long? acumulado)
    {
        if (acumulado is not { } v) return null;
        long delta;
        if (_anterior is not { } a) delta = 0;
        else if (v < a) { delta = Math.Max(0, v); Zerou++; }
        else delta = v - a;
        _anterior = v;
        Total += delta;
        return delta;
    }
}

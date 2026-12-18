namespace Streemu.Media;

/// <summary>
/// Um espectador do navegador visto como destino de um <see cref="TsPipe"/> (spec 045, B6): a fila, o descarte quando trava, a volta no quadro-chave
/// e o isolamento (o <c>Broken</c> fecha só este) são os que o app já usa para cada espectador. O encoder não sabe que ele existe.
/// Ex.: <c>par.Ligou += () => splitter.Add(new TsPipe(new PonteSaida(par), startAtKey: true));</c>
/// </summary>
sealed class PonteSaida : Stream
{
    const int AmostrasPorPacoteOpus = 480; // o envio codifica Opus em quadros de 10 ms a 48 kHz
    const int FolgaDoAudio = 960;
    readonly IParDoNavegador par;
    readonly PonteSaidaTs _demux;
    uint _audioRtp;
    bool _audioIniciado;
    long _quadrosDeVideo, _pacotesDeAudio;
    volatile bool _caiu;

    public PonteSaida(IParDoNavegador par)
    {
        this.par = par;
        _demux = new PonteSaidaTs(Enviar);
        par.Encerrou += () => _caiu = true;
    }

    public long QuadrosDeVideo => Interlocked.Read(ref _quadrosDeVideo);
    public long PacotesDeAudio => Interlocked.Read(ref _pacotesDeAudio);

    /// <summary>Depois que a conexão cai, escrever falha: é o que faz o <see cref="TsPipe"/> disparar o <c>Broken</c> deste espectador.</summary>
    public override void Write(byte[] buffer, int offset, int count)
    {
        if (_caiu) throw new IOException("A conexão com o navegador caiu; esperado um par ligado.");
        _demux.Alimentar(buffer.AsSpan(offset, count));
    }

    void Enviar(PonteSaidaQuadro q)
    {
        if (!par.Ligado) return;
        if (q.Midia == PonteSaidaMidia.Audio) { EnviarAudio(q); return; }
        par.EnviarVideo(unchecked((uint)q.Pts90k), q.Dados);
        Interlocked.Increment(ref _quadrosDeVideo);
    }

    void EnviarAudio(PonteSaidaQuadro q)
    {
        // Reancora no PTS quando o áudio sai do relógio (pausa, captura reaberta): sem isso A/V desalinharia para sempre.
        uint doTs = unchecked((uint)(q.Pts90k * 48 / 90));
        if (!_audioIniciado || Math.Abs(unchecked((int)(doTs - _audioRtp))) > FolgaDoAudio) { _audioRtp = doTs; _audioIniciado = true; }
        foreach (var opus in PonteSaidaTs.PacotesOpus(q.Dados))
        {
            par.EnviarAudio(_audioRtp, opus);
            _audioRtp += AmostrasPorPacoteOpus;
            Interlocked.Increment(ref _pacotesDeAudio);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) par.Dispose();
        base.Dispose(disposing);
    }

    public override void Flush() { }
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException("PonteSaida só recebe o mpegts; não tem tamanho.");
    public override long Position { get => throw new NotSupportedException("PonteSaida não tem posição."); set => throw new NotSupportedException($"PonteSaida não tem posição: pediram {value}."); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("PonteSaida é só de escrita.");
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException($"PonteSaida não volta no fluxo: pediram {offset} a partir de {origin}.");
    public override void SetLength(long value) => throw new NotSupportedException($"PonteSaida não tem tamanho: pediram {value}.");
}

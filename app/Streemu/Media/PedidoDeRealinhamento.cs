namespace Streemu.Media;

/// <summary>
/// O pedido de reabertura que o relógio do áudio perdido deixa até a captura poder reabrir. Live 38jiznJMe7 (2026-12-10): a segunda perda veio ~23 s depois da primeira
/// reabertura, o <see cref="RealinhamentoDaCaptura"/> pedia 30 s e o pedido era apagado na negativa (com o sensor ligado, "quem decide é a medida"): a imagem ficou a ~4 quadros
/// reais/s até o detector de imagem repetida disparar, 25 s depois. Aqui o pedido espera a vez, e só some quando a imagem prova que está boa (vários segundos seguidos
/// bons, não um isolado: presa, a live solta rajadas boas a cada ~4 s) ou quando a época do áudio acaba (pausa, troca de configuração, captura nova).
/// Regra pura (relógio por parâmetro). O pedido nasce e é decidido na thread do laço, mas os segundos bons chegam pela thread da medida: por isso o lock.
/// </summary>
public sealed class PedidoDeRealinhamento
{
    /// <summary>Segundos bons seguidos que provam a imagem boa e descartam o pedido.</summary>
    public const int SegundosBonsParaDescartar = 10;
    /// <summary>Um segundo sem medida no meio desfaz a sequência: não dá para jurar que a imagem esteve boa nele.</summary>
    public const double LacunaMaximaS = 1.5;

    readonly object _gate = new();
    // a última reabertura foi por imagem presa (decidida aqui); só a live nova ou outra reabertura a desfaz, não o Apagar da captura nova que essa reabertura abre
    bool _pendente, _boaDesdeAReabertura, _ultimaPorImagem;
    // o pedido do espectador (spec 049, fase B): guardado como o do relógio, com a mesma espera, mas sem a certeza de que o áudio perdeu tempo; o relógio tem prioridade no motivo
    bool _pendenteEspectador;
    int _bons;
    double _ultimoBom = double.NegativeInfinity;

    public bool Pendente { get { lock (_gate) return _pendente || _pendenteEspectador; } }

    public void Pedir() { lock (_gate) { _pendente = true; _bons = 0; } }

    /// <summary>O host decidiu atender um <c>travou_aqui</c>: reabre quando a espera de 30/60 s deixar (motivo <see cref="MotivoDeReabertura.PedidoDoEspectador"/>); a imagem boa por 10 s seguidos o descarta, como ao do relógio.</summary>
    public void PedirDoEspectador() { lock (_gate) { _pendenteEspectador = true; _bons = 0; } }

    /// <summary>O pedido pertence à época atual do áudio: pausa, troca de configuração e captura nova o apagam (e a captura nova recomeça a conta de "a imagem ficou boa").</summary>
    public void Apagar() { lock (_gate) Limpar(); }

    /// <summary>
    /// A captura reabre de verdade (o <c>ContaRealinhamento</c> do laço, venha o motivo do pedido, da imagem presa ou do vigia dos trancos): lembra se foi por imagem presa. Aqui e não no
    /// <see cref="Decidir"/>, que só vê as reaberturas que ele mesmo decide: a do vigia por imagem não passava por ele e uma por relógio não zerava a lembrança da anterior.
    /// </summary>
    public void Reabriu(bool porImagem) { lock (_gate) _ultimaPorImagem = porImagem; }

    /// <summary>Live nova: tudo recomeça, inclusive a lembrança de que a última reabertura foi por imagem presa.</summary>
    public void Reiniciar() { lock (_gate) { Limpar(); _ultimaPorImagem = false; } }

    void Limpar() { _pendente = false; _pendenteEspectador = false; _boaDesdeAReabertura = false; _bons = 0; }

    /// <summary>Um segundo bom é o que o <see cref="DetectorDeVideoPreso"/> também chama de bom, com quadros novos de sobra: segundo sem quadro novo não prova nada.</summary>
    public static bool SegundoBom(int novos, int saindo, int repetidos, int fps) =>
        novos >= DetectorDeVideoPreso.NovosMinimos && saindo - repetidos >= DetectorDeVideoPreso.FracaoDeSegundoBom * Math.Min(novos, fps);

    /// <summary>
    /// Um segundo medido pelo sensor (<paramref name="bom"/> por <see cref="SegundoBom"/>). Com <see cref="SegundosBonsParaDescartar"/> seguidos, o pedido some;
    /// com <see cref="DetectorDeVideoPreso.SegundosBonsParaZerar"/> seguidos, a imagem já esteve boa depois da reabertura (ver <see cref="Decidir"/>).
    /// </summary>
    public void SegundoMedido(double agoraS, bool bom)
    {
        lock (_gate)
        {
            if (!bom) { _bons = 0; return; }
            _bons = agoraS - _ultimoBom <= LacunaMaximaS ? _bons + 1 : 1;
            _ultimoBom = agoraS;
            if (_bons >= DetectorDeVideoPreso.SegundosBonsParaZerar) _boaDesdeAReabertura = true;
            if (_bons >= SegundosBonsParaDescartar) { _pendente = false; _pendenteEspectador = false; }
        }
    }

    /// <summary>
    /// Reabre agora? Decide E apaga o pedido num lock só: com a decisão e o apagar separados, o décimo segundo bom vindo da thread da medida entre os dois gerava uma reabertura
    /// "imagem repetida" com a série vazia. Devolve o motivo (<see cref="MotivoDeReabertura.Nenhum"/>: não reabre; o pedido, se houver, continua guardado).
    /// <para>Também decide o que conta como "o problema voltou logo" (<see cref="RealinhamentoDaCaptura.Viu"/>, que dobra a espera para 60 s): o pedido do relógio sempre conta,
    /// mas a imagem presa só conta se a imagem já esteve boa depois da reabertura. Live 38jiznJMe7: a imagem nunca ficou boa depois da reabertura 1 (o relógio ainda estava
    /// perdido), e a presa vista a ~20 s dela (o detector, com 2 segundos bons, já a via em 41:37) dobraria a espera e adiaria a reabertura 2 para ~42:16 em vez de ~41:47.
    /// Uma imagem que nunca ficou boa não "voltou" a ficar ruim. Exceção: se a reabertura anterior TAMBÉM foi por imagem presa (<see cref="Reabriu"/>) e a próxima também seria por
    /// imagem, reabrir por imagem não resolveu e a espera dobra para 60 s (sem isso a imagem presa que reabrir não conserta reabria a cada 30 s; quem segura o laço de reaberturas
    /// inúteis é também o <see cref="ReaberturaInutil"/>). O pedido do relógio perdido nunca espera os 60 s por causa de uma imagem presa vista antes: reabrir pelo relógio resolve,
    /// e o aviso dele refaz a conta do aviso da imagem (<see cref="RealinhamentoDaCaptura.Viu"/>).</para>
    /// </summary>
    /// <param name="livre">O laço pode agir agora (transmitindo, sem reabertura pendente, sem sonda e com o ffmpeg vivo); senão só registra o que viu.</param>
    public MotivoDeReabertura Decidir(RealinhamentoDaCaptura espera, double agoraS, bool janelaCheia, bool imagemPresa, bool livre)
    {
        lock (_gate)
        {
            bool algum = _pendente || _pendenteEspectador; // o do espectador conta como "não é por imagem" na regra dos 60 s, como o do relógio
            if (!algum && !imagemPresa) return MotivoDeReabertura.Nenhum;
            if (algum) espera.Viu(agoraS, porImagem: false);
            else if (_boaDesdeAReabertura || _ultimaPorImagem) espera.Viu(agoraS, porImagem: true);
            if (!livre || !espera.Pode(agoraS, janelaCheia)) return MotivoDeReabertura.Nenhum;
            var motivo = _pendente ? MotivoDeReabertura.RelogioPerdido : _pendenteEspectador ? MotivoDeReabertura.PedidoDoEspectador : MotivoDeReabertura.ImagemRepetida;
            Limpar();
            return motivo;
        }
    }
}

public enum MotivoDeReabertura { Nenhum, RelogioPerdido, ImagemRepetida, PedidoDoEspectador }

namespace Streemu.Media;

/// <summary>Por que o host decidiu como decidiu diante de um <c>travou_aqui</c> (códigos da telemetria <c>conserto_pedido</c>).</summary>
public enum DecisaoDoPedido { Confirmado, DoisEspectadores, SemSinal }

/// <summary>O que o host responde ao espectador (<c>conserto_host</c>, campo <c>acao</c>).</summary>
public enum AcaoDoHost { Reabrindo, Esperando, SemSinalNoHost }

/// <summary>Os números do próprio host no instante do pedido: relógio do áudio perdido nos últimos 60 s, imagem suspeita de presa, encoder aos trancos.</summary>
public readonly record struct NumerosDoHost(bool RelogioPerdidoRecente, bool ImagemSuspeita, bool Trancos)
{
    public bool Confirma => RelogioPerdidoRecente || ImagemSuspeita || Trancos;
}

/// <summary><see cref="Aceito"/> falso: ignorado sem resposta (live fora do ar ou espectador acima do limite). <see cref="PedidosNaJanela"/>: espectadores distintos com pedido aceito nos últimos 10 s, contando este.</summary>
public readonly record struct RespostaDoPedido(bool Aceito, DecisaoDoPedido Decisao, int PedidosNaJanela);

/// <summary>
/// A decisão do host diante do <c>travou_aqui</c> (spec 049, fase B). Regra pura: o tempo vem por parâmetro, sem relógio nem thread; quem chama (a thread do laço da
/// transmissão) lê os <see cref="NumerosDoHost"/> na thread certa. O host nunca reabre só porque alguém clicou: reabre se os números dele confirmam OU se dois espectadores
/// diferentes pediram em até 10 s. No máximo um pedido por espectador a cada 10 s (o botão já limita, mas a mensagem pode vir de um app modificado): o resto é ignorado.
/// </summary>
public sealed class PedidosDosEspectadores
{
    public const int IntervaloPorEspectadorMs = 10_000, JanelaDeDoisMs = 10_000;

    readonly Dictionary<string, long> _aceitos = new();

    public void Reiniciar() => _aceitos.Clear();

    public RespostaDoPedido Receber(string espectador, long ms, bool liveNoAr, NumerosDoHost numeros)
    {
        if (!liveNoAr) return new RespostaDoPedido(false, DecisaoDoPedido.SemSinal, 0);
        foreach (var k in _aceitos.Where(p => ms - p.Value >= JanelaDeDoisMs).Select(p => p.Key).ToList()) _aceitos.Remove(k);
        if (_aceitos.TryGetValue(espectador, out long ultimo) && ms - ultimo < IntervaloPorEspectadorMs) return new RespostaDoPedido(false, DecisaoDoPedido.SemSinal, _aceitos.Count);
        int outros = _aceitos.Count;
        _aceitos[espectador] = ms;
        var decisao = numeros.Confirma ? DecisaoDoPedido.Confirmado : outros >= 1 ? DecisaoDoPedido.DoisEspectadores : DecisaoDoPedido.SemSinal;
        return new RespostaDoPedido(true, decisao, outros + 1);
    }

    /// <summary>
    /// A resposta: <c>reabrindo</c> se o pedido saiu agora; <c>esperando</c> se ficou guardado pela espera de 30/60 s; <c>sem_sinal_no_host</c> se não pediu (ou se a imagem boa já apagou o pedido).
    /// </summary>
    public static AcaoDoHost AcaoDaResposta(DecisaoDoPedido decisao, bool reabreAgora, bool pedidoGuardado) =>
        decisao == DecisaoDoPedido.SemSinal ? AcaoDoHost.SemSinalNoHost
        : reabreAgora ? AcaoDoHost.Reabrindo
        : pedidoGuardado ? AcaoDoHost.Esperando : AcaoDoHost.SemSinalNoHost;

    public static string Codigo(AcaoDoHost a) => a switch { AcaoDoHost.Reabrindo => "reabrindo", AcaoDoHost.Esperando => "esperando", _ => "sem_sinal_no_host" };
    public static string Codigo(DecisaoDoPedido d) => d switch { DecisaoDoPedido.Confirmado => "confirmado", DecisaoDoPedido.DoisEspectadores => "dois_espectadores", _ => "sem_sinal" };

    /// <summary>Lê o campo <c>acao</c> do <c>conserto_host</c>; texto desconhecido (app novo demais, valor estranho) é nulo e a mensagem é ignorada.</summary>
    public static AcaoDoHost? LerAcao(string? codigo) => codigo switch
    {
        "reabrindo" => AcaoDoHost.Reabrindo, "esperando" => AcaoDoHost.Esperando, "sem_sinal_no_host" => AcaoDoHost.SemSinalNoHost, _ => null,
    };
}

/// <summary>O que o ícone do espectador mostra por causa da resposta do host (<see cref="Nada"/>: nada além do que o conserto já mostra).</summary>
public enum VisualDoHost { Nada, Girando, AmbarParado, Voltou }

/// <summary><see cref="DesdeMs"/>: há quanto tempo o estado vale (para o visto e o fade). <see cref="Frase"/>: dica e nome acessível; nunca vai para a barra como texto.</summary>
public readonly record struct VisaoDoHost(VisualDoHost Visual, long DesdeMs, string? Frase);

/// <summary>
/// A espera do espectador pela resposta do host depois do <c>travou_aqui</c> (spec 049, fase B). Regra pura, tempo por parâmetro. A resposta vale só nos 5 s seguintes ao pedido;
/// sem ela (app antigo do host) fecha como <c>sem_resposta</c>, uma vez só, e nada muda além do âmbar de "não voltou". Seguro entre threads (a resposta vem da sala, o resto da barra).
/// </summary>
public sealed class EsperaDaRespostaDoHost
{
    public const int EsperaMs = 5_000, GiroMs = 15_000, AmbarMs = 15_000, FraseSemSinalMs = 3_000, VistoMs = 1_400;
    public const string FraseReabrindo = "Quem transmite está reabrindo a captura", FraseEsperando = "Quem transmite vai reabrir a captura em instantes",
        FraseSemSinal = "O PC de quem transmite não viu problema; tente de novo em instantes";

    enum Estado { Nada, Aguardando, Reabrindo, Esperando, SemSinal, Voltou }

    readonly object _g = new();
    Estado _e;
    long _inicioMs, _desdeMs;

    public void Reiniciar() { lock (_g) _e = Estado.Nada; }

    /// <summary>O <c>travou_aqui</c> saiu agora.</summary>
    public void Iniciar(long ms) { lock (_g) { _e = Estado.Aguardando; _inicioMs = ms; } }

    /// <summary>A resposta do host. Devolve o código para a telemetria se valeu (primeira dentro dos 5 s); nulo se ninguém esperava ou se veio tarde.</summary>
    public string? Responder(AcaoDoHost acao, long ms)
    {
        lock (_g)
        {
            if (_e != Estado.Aguardando || ms - _inicioMs > EsperaMs) return null;
            _e = acao switch { AcaoDoHost.Reabrindo => Estado.Reabrindo, AcaoDoHost.Esperando => Estado.Esperando, _ => Estado.SemSinal };
            _desdeMs = ms; _baseMs = -1;
            return PedidosDosEspectadores.Codigo(acao);
        }
    }

    /// <summary>O relógio andando: passados 5 s sem resposta, fecha como <c>sem_resposta</c> (devolvido uma vez).</summary>
    public string? Passo(long ms)
    {
        lock (_g)
        {
            if (_e != Estado.Aguardando || ms - _inicioMs < EsperaMs) return null;
            _e = Estado.Nada;
            return "sem_resposta";
        }
    }

    /// <summary>O player fechou (ou a live acabou): quem ainda esperava fecha como <c>sem_resposta</c> na hora.</summary>
    public string? Encerrar()
    {
        lock (_g)
        {
            bool esperava = _e == Estado.Aguardando;
            _e = Estado.Nada;
            return esperava ? "sem_resposta" : null;
        }
    }

    long _baseMs = -1, _baseDescartes;

    /// <summary>
    /// Uma amostra do player. Só em <c>reabrindo</c>: a imagem voltou quando a MESMA medida do conserto (<see cref="ConsertoManual"/>: descartes/s abaixo do limiar da vigia e fps de pelo
    /// menos metade do anunciado, por ~3 s) sai boa, contada 2 s depois da resposta (o fluxo antigo ainda chega). O "não voltou" também ocorre com fps normal e descartes altos, então o fps
    /// sozinho não basta. Em <c>esperando</c> não há visto: o host ainda não reabriu e nada o avisa de quando reabre; a chave âmbar some em 15 s.
    /// </summary>
    public void Observar(in AmostraDaVigia a)
    {
        lock (_g)
        {
            if (_e != Estado.Reabrindo || a.Ms - _desdeMs < ConsertoManual.PosAberturaMs) return;
            int fps = a.Fps is > 0 and < 1000 ? a.Fps : 0;
            bool fpsOk = fps > 0 && (a.FpsAnunciado <= 0 || fps >= a.FpsAnunciado * ConsertoManual.PisoDoFps);
            if (!fpsOk || _baseMs < 0 || a.Descartes < _baseDescartes) { _baseMs = fpsOk ? a.Ms : -1; _baseDescartes = a.Descartes; return; }
            long dt = a.Ms - _baseMs;
            if (dt < ConsertoManual.MedirMs - VigiaDoPlayer.ToleranciaMs) return;
            double taxa = Math.Max(0, a.Descartes - _baseDescartes) * 1000.0 / dt;
            if (taxa < VigiaDoPlayer.Limiar(fps, a.Hz > 0 ? a.Hz : VigiaDoPlayer.HzPadrao)) { _e = Estado.Voltou; _desdeMs = a.Ms; }
            else { _baseMs = a.Ms; _baseDescartes = a.Descartes; } // a janela anda: a imagem pode voltar depois
        }
    }

    /// <summary>Só testes: força o visto (resposta reabrindo).</summary>
    internal void ImagemNova(long ms)
    {
        lock (_g)
        {
            if (_e != Estado.Reabrindo) return;
            _e = Estado.Voltou; _desdeMs = ms;
        }
    }

    public VisaoDoHost Visao(long ms)
    {
        lock (_g)
        {
            long d = ms - _desdeMs;
            return _e switch
            {
                Estado.Reabrindo when d < GiroMs => new(VisualDoHost.Girando, d, FraseReabrindo),
                Estado.Esperando when d < AmbarMs => new(VisualDoHost.AmbarParado, d, FraseEsperando),
                Estado.SemSinal when d < FraseSemSinalMs => new(VisualDoHost.Nada, d, FraseSemSinal),
                Estado.Voltou when d < VistoMs => new(VisualDoHost.Voltou, d, null),
                _ => new(VisualDoHost.Nada, 0, null),
            };
        }
    }
}

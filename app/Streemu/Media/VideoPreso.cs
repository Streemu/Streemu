namespace Streemu.Media;

/// <summary>
/// A live está presa a ~1 quadro real por segundo? Rede de segurança para quando o ffmpeg segura o vídeo esperando o som (ou outra causa parecida): a captura entrega
/// quadros novos, o encoder solta rajadas e quase tudo é quadro repetido pelo cfr (<c>dup=</c>). Medido com o ffmpeg do pin a 60 fps: saindo "57 0 0 147 0 146 0 0 147",
/// repetidos "0 0 0 145 0 144 0 0 145". O "encoder aos trancos" só via parte disso e contava como gargalo do PC.
/// Regra pura, uma chamada por segundo medido pelo sensor, sempre da mesma thread (a da medida).
/// </summary>
public sealed class DetectorDeVideoPreso
{
    public const int Janela = 5, SeguidosParaDisparar = 3, NovosMinimos = 15, SegundosBonsParaZerar = 2;
    public const double FracaoRepetida = 0.8, FracaoDeSegundoBom = 0.5, FracaoDePreso = 0.15;

    readonly Queue<(int Novos, int Saindo, int Repetidos)> _segundos = new();
    int _suspeitos, _quaseNada, _bonsSeguidos, _fps;

    /// <summary>
    /// Já tem cara de imagem presa, ainda sem certeza para reabrir: 2 segundos seguidos com quadros novos chegando e quase nenhum saindo. Vale antes da janela encher porque
    /// o "encoder aos trancos" dispara no 4º segundo, e cada segundo destes que entrasse na regra do FPS automático contaria como gargalo do PC.
    /// </summary>
    public bool Suspeita => _suspeitos > 0 || _quaseNada >= 2;

    /// <summary>Os segundos da janela como "saindo(repetidos)", para o log.</summary>
    public string Serie => string.Join(" ", _segundos.Select(s => $"{s.Saindo}({s.Repetidos})"));

    public void Zerar() { _segundos.Clear(); _suspeitos = _quaseNada = _bonsSeguidos = 0; }

    /// <summary>Um segundo: quadros novos da captura, quadros que o encoder soltou e quantos deles eram repetidos. Devolve true enquanto a imagem está presa.</summary>
    public bool Observar(int novos, int saindo, int repetidos, int fps)
    {
        if (fps != _fps) { Zerar(); _fps = fps; }
        int Esperado(int n) => Math.Min(n, fps);
        // Um segundo bom ISOLADO não prova que a imagem voltou. A live 38jiznJMe7 (2026-12-10), presa com o jogo a ~30 novos/s, soltou rajadas de 21 a 34 reais a cada ~4 s,
        // e cada uma zerava a conta (o disparo veio 9 s depois do que a regra de 2 segundos daria). Só zera com SegundosBonsParaZerar seguidos (o limite de 15% não muda).
        // O isolado NÃO é descartado: entra na janela como qualquer segundo (os reais dele pesam nos 15%, então a rajada ainda segura o disparo enquanto estiver na janela),
        // mas não apaga os segundos ruins que a janela já tem.
        bool bom = saindo - repetidos >= FracaoDeSegundoBom * Esperado(novos);
        _bonsSeguidos = bom ? _bonsSeguidos + 1 : 0;
        if (_bonsSeguidos >= SegundosBonsParaZerar) { Zerar(); return false; }
        _quaseNada = novos >= NovosMinimos && saindo - repetidos < FracaoDePreso * Esperado(novos) ? _quaseNada + 1 : 0;
        _segundos.Enqueue((novos, saindo, repetidos));
        while (_segundos.Count > Janela) _segundos.Dequeue();
        int soma = _segundos.Sum(s => s.Saindo), rep = _segundos.Sum(s => s.Repetidos);
        // soma 0 = o encoder não soltou nada em 5 s: é parada (ou o ffmpeg ainda vai pagar o atraso), não imagem repetida.
        // Reais contra os NOVOS, e não contra o FPS: um jogo a 20 quadros/s numa live de 120 pelo gfxcapture tem 83% de repetidos e está saudável.
        // Só 15%: presa, a live solta 0 a 4 reais/s (~7%); um PC saturado que ainda codifica 1 em cada 5 quadros também repete 80%, e reabrir não o ajuda.
        bool suspeito = _segundos.Count == Janela && soma > 0 && rep >= FracaoRepetida * soma
            && _segundos.All(s => s.Novos >= NovosMinimos)
            && soma - rep < FracaoDePreso * _segundos.Sum(s => Esperado(s.Novos));
        _suspeitos = suspeito ? _suspeitos + 1 : 0;
        return _suspeitos >= SeguidosParaDisparar;
    }
}

/// <summary>
/// Quadros e repetidos por segundo MEDIDO, a partir dos totais do ffmpeg (<see cref="FrameStats.Totais"/>). Pelos totais, uma linha do stderr que atrasa (nenhuma num
/// segundo, duas no outro) não some nem conta em dobro.
/// </summary>
public sealed class DeltaDeQuadros
{
    object? _sessao;
    long _quadros, _repetidos;

    /// <summary>Quanto andou desde a chamada anterior; nulo na primeira de uma sessão ou se os totais voltaram (não há de onde contar).</summary>
    public (int Saindo, int Repetidos)? Tirar(FrameStats sessao)
    {
        var (q, r) = sessao.Totais;
        bool mesma = ReferenceEquals(sessao, _sessao) && q >= _quadros && r >= _repetidos;
        (int, int)? delta = mesma ? ((int)(q - _quadros), (int)(r - _repetidos)) : null;
        _sessao = sessao; _quadros = q; _repetidos = r;
        return delta;
    }
}

/// <summary>
/// Espera entre as reaberturas da captura que realinham áudio e vídeo (o relógio do áudio perdeu tempo e o ffmpeg passou a repetir quadros: a live cai para 0 a 4 quadros
/// reais por segundo e só reabrir resolve). A primeira sai na hora; depois, 30 s desde a última, porque cada reabertura congela a imagem de quem assiste por alguns
/// segundos. Sobe para 60 s quando reabrir não ajudou (o problema voltou logo) ou quando o vigia já reabriu demais (<see cref="ReaberturaInutil"/>). Não passa disso:
/// esperar é ficar preso a ~1 FPS, o que é pior que reabrir (a LIV-412 ficou 62 min).
/// Regra pura (relógio por parâmetro), só da thread do laço da transmissão.
/// </summary>
public sealed class RealinhamentoDaCaptura
{
    public const double EsperaS = 30, EsperaLongaS = 60, VoltouLogoS = 20;

    double? _ultima;
    bool _visto, _voltouLogo, _vistoPorImagem;

    public void Reiniciar() { _ultima = null; _visto = _voltouLogo = _vistoPorImagem = false; }

    /// <summary>
    /// O laço viu o problema. Só o primeiro aviso depois de cada reabertura diz se ela ajudou. Exceção: o aviso do relógio perdido refaz a conta de um aviso de imagem presa
    /// (<paramref name="porImagem"/>), porque a imagem presa vista antes não prova que reabrir pelo relógio não ajuda.
    /// </summary>
    public void Viu(double agoraS, bool porImagem = false)
    {
        if (_visto && !(_vistoPorImagem && !porImagem)) return;
        _visto = true; _vistoPorImagem = porImagem;
        _voltouLogo = agoraS - _ultima < VoltouLogoS;
    }

    /// <summary>Pode reabrir agora? <paramref name="janelaCheia"/>: o vigia já esgotou as reaberturas da janela dele.</summary>
    public bool Pode(double agoraS, bool janelaCheia) =>
        _ultima is not { } ultima || agoraS - ultima >= (_voltouLogo || janelaCheia ? EsperaLongaS : EsperaS);

    /// <summary>Quanto falta (s) para a espera deixar reabrir; 0 se já deixa ou se nunca reabriu (só a telemetria do <c>conserto_pedido</c> lê).</summary>
    public double RestanteS(double agoraS, bool janelaCheia) =>
        _ultima is not { } ultima ? 0 : Math.Max(0, ultima + (_voltouLogo || janelaCheia ? EsperaLongaS : EsperaS) - agoraS);

    public void Pediu(double agoraS) { _ultima = agoraS; _visto = _voltouLogo = _vistoPorImagem = false; }
}

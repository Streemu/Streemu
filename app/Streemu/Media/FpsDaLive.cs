namespace Streemu.Media;

/// <summary>
/// Quantos quadros por segundo a live realmente leva a quem assiste. Três freios automáticos, todos só para BAIXO (quem pediu 90 e tem um PC e um monitor que
/// aguentam continua em 90): a taxa do monitor de quem transmite (<see cref="Preset.FpsForRefresh"/>), o que a captura consegue entregar
/// (<see cref="SeguidorDaCaptura"/>) e a taxa do menor monitor entre quem assiste (<see cref="LimiteDoEspectador"/>).
/// Campo 2026-12-08: live a 90 FPS com a GPU do host a ~94% no jogo: a captura entregava ~69 quadros novos/s, o encoder saía aos trancos e o vigia reabria a captura
/// (887a0026) 4 vezes em 4,5 min, cada uma deixando o espectador 2 a 9 s parado. O mesmo host a 90 com a GPU a 48% não engasgava (0,2% dos segundos com saída
/// abaixo de 30, contra 4,0%). O espectador, num monitor de 60 Hz, ainda descartava 30 quadros/s na exibição, o que é inofensivo mas é banda e encoder gastos à toa.
/// Lógica pura (sem relógio próprio, sem interface): o teste cobre os números em <c>tests/CaminhoMidia</c>.
/// </summary>
public static class FpsDaLive
{
    /// <summary>A regra da captura nunca desce abaixo disto sozinha: de 60 para 30 a diferença é grande demais para o app decidir (a oferta de 30 FPS, <see cref="SugestaoDe30Fps"/>, é da pessoa).</summary>
    public const int PisoDaCaptura = 60;
    /// <summary>O limite pela taxa de quem assiste também não desce abaixo disto (e só atua com a live acima disto).</summary>
    public const int PisoDoEspectador = 60;
    /// <summary>Um degrau só serve se a captura entrega pelo menos esta fração dele (a mesma folga que dispara a descida).</summary>
    public const double FracaoSustentada = 0.8;
    /// <summary>Taxas de monitor fora desta faixa não são de monitor de verdade (mensagem corrompida ou de app adulterado): ignoradas.</summary>
    public const int HzMinimoValido = 24, HzMaximoValido = 1000;

    /// <summary>
    /// O FPS que a live deve ter agora: o pedido, limitado pelo monitor de quem transmite, pelo teto da captura (<paramref name="tetoDaCaptura"/>, nulo = sem teto) e
    /// pelo menor monitor de quem assiste com taxa conhecida (<paramref name="hzEspectadores"/>, nulo = ninguém disse). Sempre um degrau de <see cref="Preset.PickerFps"/>, nunca abaixo de 30.
    /// </summary>
    public static int Efetivo(int pedido, int? hzMonitor, int? tetoDaCaptura, int? hzEspectadores)
    {
        int f = Preset.FpsForRefresh(pedido, hzMonitor);
        if (tetoDaCaptura is { } teto) f = Math.Min(f, teto);
        // quem assiste só limita live ACIMA de 60, e nunca para baixo de 60: um monitor de 50 ou 30 Hz não justifica tirar a live de 60 FPS de todos os outros espectadores
        if (hzEspectadores is { } hz && f > PisoDoEspectador) f = Math.Max(PisoDoEspectador, Preset.FpsForRefresh(f, hz));
        return Math.Max(30, f);
    }

    /// <summary>
    /// A taxa em que a captura (ddagrab) deve seguir aberta depois de uma troca do FPS pelo app, ou 0 = a do próprio FPS da live. LIV-418 (2026-12-09): o app baixou a live de 120
    /// para 60 e reabriu o ddagrab com framerate=60; com o jogo a ~55 a 66 FPS o ddagrab entregou ~31 quadros novos/s por ~22 s (batimento entre o relógio fixo dele e o do jogo),
    /// enquanto a 120 a mesma cena dava ~66/s. Quando a troca é por causa do monitor de quem assiste (<paramref name="porEspectador"/>: a live baixa sem a GPU estar no limite) o ddagrab continua no framerate de antes
    /// (<paramref name="baseAtual"/> ou, se ainda não havia, o FPS de antes) e só a saída cai (filtro fps logo depois do ddagrab, ver <see cref="Capture.Dda"/>); a captura ainda reabre, o que muda é o framerate dela.
    /// Descida por captura/gargalo (ela precisa aliviar a GPU), troca da pessoa e live nova: 0. Subida parcial ainda abaixo da base mantém a base; até ou acima dela, 0.
    /// </summary>
    public static int FpsDaCaptura(int baseAtual, int antes, int depois, bool porEspectador)
    {
        if (!porEspectador) return 0;
        if (depois == antes) return baseAtual;
        if (depois < antes) return Math.Max(baseAtual, antes);
        return baseAtual > depois ? baseAtual : 0; // subida parcial ainda abaixo da base mantém a base; até ou acima dela a captura volta a seguir o FPS
    }

    /// <summary>Menor taxa válida entre as que os espectadores disseram (nulo se nenhum disse): é o que vale, porque o vídeo é um só para todos.</summary>
    public static int? MenorTaxa(IEnumerable<int> taxas)
    {
        int? menor = null;
        foreach (int hz in taxas)
            if (hz is >= HzMinimoValido and <= HzMaximoValido && (menor == null || hz < menor)) menor = hz;
        return menor;
    }

    /// <summary>
    /// O degrau para onde descer quando a captura entrega <paramref name="mediana"/> quadros novos/s com a live em <paramref name="fpsAtual"/>: o maior degrau abaixo
    /// do atual que a captura sustenta (mediana de pelo menos <see cref="FracaoSustentada"/> dele); se nenhum, o piso. Nulo se já está no piso ou abaixo.
    /// </summary>
    public static int? DegrauParaCaptura(int fpsAtual, int mediana)
    {
        var abaixo = Preset.PickerFps.Where(f => f < fpsAtual && f >= PisoDaCaptura).OrderByDescending(f => f).ToList();
        if (abaixo.Count == 0) return null;
        foreach (int f in abaixo)
            if (mediana >= f * FracaoSustentada) return f;
        return abaixo[^1];
    }
}

/// <summary>
/// A mensagem da sala <c>taxa_espectador</c> (espectador para quem transmite): <c>{ tipo, sessao, hz }</c>, ADITIVA. O relay repassa sem ler, e quem não conhece o tipo o ignora
/// (o <c>switch</c> de <c>MainForm.Grupo.cs</c> não tem <c>default</c>): transmissor antigo não limita, espectador antigo não manda e o transmissor então não limita por ele.
/// Nenhum campo existente muda; o formato do código de pareamento e o do túnel ficam como estão.
/// </summary>
public static class TaxaDoEspectador
{
    public const string Tipo = "taxa_espectador";

    public static System.Text.Json.Nodes.JsonObject Montar(string sessao, int hz) =>
        new() { ["tipo"] = Tipo, ["sessao"] = sessao, ["hz"] = hz };

    /// <summary>Renovação, em segundos, da mesma taxa (o transmissor esquece quem some).</summary>
    public const double RenovaACada = 30;

    /// <summary>
    /// Ler o monitor neste tique de 1 s? A primeira vez para a ligação, sim, sem esperar o tique de 5 s: LIV-418 (2026-12-09), a taxa chegou ao host ~14 s depois de o
    /// espectador conectar e a live ficou todo esse tempo em 120 FPS para um monitor de 60 Hz. Depois, só a cada 5 s (<paramref name="tiqueDeRenovar"/>).
    /// </summary>
    public static bool LerAgora(bool jaEnviou, bool tiqueDeRenovar) => !jaEnviou || tiqueDeRenovar;

    /// <summary>Mandar esta taxa? Sim se for a primeira, se mudou ou se passaram <see cref="RenovaACada"/> s; a mesma taxa dentro disso não se repete.</summary>
    public static bool Enviar(int? ultimoHz, double segundosDesdeAUltima, int hz) => ultimoHz != hz || segundosDesdeAUltima >= RenovaACada;

    /// <summary>A taxa dita pela mensagem, ou nulo se não veio, não é número inteiro ou está fora da faixa de monitor (<see cref="FpsDaLive.HzMinimoValido"/> a <see cref="FpsDaLive.HzMaximoValido"/>).</summary>
    public static int? Ler(System.Text.Json.Nodes.JsonObject? msg)
    {
        try
        {
            if (msg?["hz"] is not System.Text.Json.Nodes.JsonValue v || !v.TryGetValue<int>(out int hz)) return null;
            return hz is >= FpsDaLive.HzMinimoValido and <= FpsDaLive.HzMaximoValido ? hz : null;
        }
        catch { return null; }
    }
}

/// <summary>
/// Regra A: a captura não acompanha o FPS da live. Olha os quadros NOVOS por segundo (o resto sai repetido) e, quando ficam bem abaixo do FPS efetivo por
/// tempo suficiente para não ser um carregamento de fase, devolve o degrau para onde descer. Nunca sobe de volta sozinha: subir testaria de novo o mesmo
/// limite e trocaria o FPS (e cortaria a imagem de quem assiste) a cada poucos minutos. Cada captura nova (<see cref="Reiniciar"/>) recomeça a contagem.
/// </summary>
public sealed class SeguidorDaCaptura
{
    /// <summary>Segundos de abertura ignorados (a captura e o encoder ainda esquentam).</summary>
    public const int SegundosDeAbertura = 15;
    /// <summary>Janela de segundos válidos olhada. A mediana dela abaixo do limiar exige mais da metade (23 s) de segundos ruins: um carregamento curto não conta.</summary>
    public const int Janela = 45;
    /// <summary>Mediana abaixo desta fração do FPS efetivo dispara a descida.</summary>
    public const double FracaoParaDescer = 0.8;

    /// <summary>Segundos com o encoder saindo abaixo de <see cref="FracaoDaSaidaRuim"/> do FPS que a janela precisa ter para a descida valer (sinal de gargalo, ver <see cref="Observar"/>).</summary>
    public const int SegundosDeSaidaRuim = 5;
    /// <summary>Saída do encoder abaixo desta fração do FPS alvo conta como segundo de gargalo.</summary>
    public const double FracaoDaSaidaRuim = 0.5;
    /// <summary>Uma reabertura do vigia por "encoder aos trancos", ou duas por 887a0026, valem como gargalo por tantos segundos (a janela inteira, mais a abertura).</summary>
    public const int SegundosDeValidadeDaReabertura = Janela + SegundosDeAbertura + 30;
    /// <summary>Quantas quedas por 887a0026 (DXGI_ERROR_ACCESS_LOST) na validade fazem gargalo. Uma só não prova nada: o Windows também a gera na troca de modo de vídeo, na tela cheia exclusiva e no UAC, com o host saudável; no campo (2026-12-08) foram 4 em 4,5 min.</summary>
    public const int AcessosPerdidosParaGargalo = 2;

    readonly Queue<(int Novos, int Saida)> _janela = new();
    readonly Queue<int> _reaberturas = new(), _acessosPerdidos = new();
    int _vistos, _segundos;

    public void Reiniciar() { _janela.Clear(); _reaberturas.Clear(); _acessosPerdidos.Clear(); _vistos = 0; }

    /// <summary>
    /// Esquece só os segundos medidos (e a abertura volta a ser ignorada), preservando as reaberturas e os 887a0026 já contados: é o que a reabertura por engasgo faz
    /// (<c>ContaRealinhamento</c>), pois o engasgo deixa segundos com saída 0 que não dizem nada, mas o gargalo anterior continua valendo. <see cref="Reiniciar"/> apagaria os dois.
    /// </summary>
    public void LimparJanela() { _janela.Clear(); _vistos = 0; }

    /// <summary>O vigia reabriu a captura por "encoder aos trancos": é prova de gargalo (o PC, não o jogo), vale por <see cref="SegundosDeValidadeDaReabertura"/> segundos.</summary>
    public void Reabertura() => _reaberturas.Enqueue(_segundos);

    /// <summary>A captura caiu por 887a0026: só com <see cref="AcessosPerdidosParaGargalo"/> na validade conta como gargalo (uma isolada é troca de modo, tela cheia exclusiva ou UAC).</summary>
    public void AcessoPerdido() => _acessosPerdidos.Enqueue(_segundos);

    /// <summary>
    /// A captura reabriu (vigia, queda): os segundos de abertura voltam a ser ignorados, mas a janela fica. No campo o vigia reabriu a cada ~67 s por "encoder aos trancos":
    /// zerar tudo a cada reabertura faria a regra nunca juntar os 15 + 45 s que pede, justamente no caso em que ela mais importa.
    /// </summary>
    public void Reabriu() => _vistos = 0;

    /// <summary>Mediana dos últimos segundos válidos (0 sem nenhum): vai para o log e a telemetria.</summary>
    public int Mediana => _janela.Count == 0 ? 0 : _janela.Select(x => x.Novos).OrderBy(x => x).ElementAt(_janela.Count / 2);

    /// <summary>
    /// Um segundo medido (<paramref name="medida"/> é a do <c>SecondMeasured</c>: só "sensor" conta; "mudo", "pausa" e "sem_medida" não dizem o ritmo do jogo).
    /// <paramref name="saida"/>: quadros que o encoder soltou nesse segundo. Devolve o degrau para descer, ou nulo. Depois de devolver, quem chama troca a captura e chama <see cref="Reiniciar"/>.
    /// Quadros novos baixos sozinhos NÃO bastam: cutscene em 30, loading, menu parado e Alt+Tab também dão poucos quadros novos com o PC folgado (a descida seria por
    /// conteúdo, e ficaria até o fim da live). Exige também sinal de GARGALO na janela: pelo menos <see cref="SegundosDeSaidaRuim"/> segundos com o encoder saindo abaixo de
    /// <see cref="FracaoDaSaidaRuim"/> do FPS (campo 2026-12-08: ~40 de 187 s com saída 0 a 57), uma reabertura do vigia por "encoder aos trancos" (<see cref="Reabertura"/>) ou duas por 887a0026 (<see cref="AcessoPerdido"/>).
    /// </summary>
    public int? Observar(int fpsEfetivo, int quadrosNovos, int saida, string medida, int fpsDaCaptura = 0)
    {
        if (fpsEfetivo <= FpsDaLive.PisoDaCaptura) { Reiniciar(); return null; }
        _segundos++;
        if (medida != "sensor") return null;
        if (++_vistos <= SegundosDeAbertura) return null;
        // com a captura aberta ACIMA da saída (FpsDaCaptura) o sensor pode contar até o framerate dela: o despejo vale em relação a ele e os quadros novos entram limitados ao FPS efetivo
        if (quadrosNovos < 0 || quadrosNovos > Math.Max(fpsEfetivo, fpsDaCaptura) + 10) return null; // despejo do contador depois de um engasgo, não o ritmo do jogo
        if (fpsDaCaptura > fpsEfetivo) quadrosNovos = Math.Min(quadrosNovos, fpsEfetivo);
        _janela.Enqueue((quadrosNovos, Math.Max(0, saida)));
        while (_janela.Count > Janela) _janela.Dequeue();
        while (_reaberturas.Count > 0 && _segundos - _reaberturas.Peek() > SegundosDeValidadeDaReabertura) _reaberturas.Dequeue();
        while (_acessosPerdidos.Count > 0 && _segundos - _acessosPerdidos.Peek() > SegundosDeValidadeDaReabertura) _acessosPerdidos.Dequeue();
        if (_janela.Count < Janela) return null;
        int mediana = Mediana;
        if (mediana >= fpsEfetivo * FracaoParaDescer) return null;
        bool gargalo = _reaberturas.Count > 0 || _acessosPerdidos.Count >= AcessosPerdidosParaGargalo || _janela.Count(x => x.Saida < fpsEfetivo * FracaoDaSaidaRuim) >= SegundosDeSaidaRuim;
        return gargalo ? FpsDaLive.DegrauParaCaptura(fpsEfetivo, mediana) : null;
    }
}

/// <summary>
/// Regra B: o menor monitor entre quem assiste. O valor bruto (menor taxa conhecida agora) oscila: quem reabre o player ou reconecta some e volta em segundos,
/// e cada troca de FPS corta a imagem de todos. Então a descida espera <see cref="SegundosParaDescer"/> de estabilidade e a volta, <see cref="SegundosParaVoltar"/>
/// (a causa sumiu, mas voltar cedo demais refaz o corte se a pessoa só reconectou). Quem chama passa o relógio.
/// </summary>
public sealed class LimiteDoEspectador
{
    public const double SegundosParaDescer = 5, SegundosParaVoltar = 30;

    int? _candidato; bool _temCandidato; double _desde;

    /// <summary>O limite em vigor (menor taxa de quem assiste, depois do debounce); nulo = ninguém limita.</summary>
    public int? Vigente { get; private set; }

    /// <summary>Atualiza com o valor bruto de agora. Devolve true quando <see cref="Vigente"/> mudou.</summary>
    public bool Atualizar(double agora, int? bruto)
    {
        if (bruto == Vigente) { _temCandidato = false; return false; }
        if (!_temCandidato || _candidato != bruto) { _candidato = bruto; _temCandidato = true; _desde = agora; }
        bool desce = bruto != null && (Vigente == null || bruto < Vigente);
        if (agora - _desde < (desce ? SegundosParaDescer : SegundosParaVoltar)) return false;
        Vigente = bruto; _temCandidato = false;
        return true;
    }

    /// <summary>Live nova: ninguém limita até alguém dizer.</summary>
    public void Zerar() { Vigente = null; _temCandidato = false; }
}

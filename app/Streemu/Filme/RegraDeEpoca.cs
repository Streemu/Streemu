namespace Streemu.Filme;

/// <summary>
/// O que o <see cref="EnvioStream"/> sabe, num instante, para decidir se abre uma "época" nova (o ffmpeg do envio recomeça e o SRT de todo espectador cai).
/// Tudo em s do filme ou s de relógio; NaN onde ainda não se sabe.
/// </summary>
/// <param name="Pos">Posição da Sessão do anfitrião.</param>
/// <param name="PuloPendente">A Sessão pulou (mais de 1 s fora do que o relógio previa) e esse pulo ainda não foi atendido.</param>
/// <param name="FonteAberta">Há um ffmpeg de envio vivo (a primeira época ainda não abriu quando é falso).</param>
/// <param name="FonteParou">O ffmpeg do envio saiu no meio, ou não chegou a abrir.</param>
/// <param name="EpocaInicio">Ponto da Sessão em que a época atual foi pedida.</param>
/// <param name="IdadeS">Há quanto tempo a época atual abriu.</param>
/// <param name="SemAvancoS">Há quanto tempo o maior carimbo mandado não sobe (conta desde a abertura da época).</param>
/// <param name="PtsMax">Maior carimbo mandado na época (NaN até o primeiro quadro).</param>
/// <param name="PtsChave">Carimbo do último quadro-chave mandado.</param>
/// <param name="InicioDeTodos">O começo do que TODOS os espectadores conectados têm (o maior "primeiro quadro-chave" entre eles); NaN se nenhum contou o seu.</param>
/// <param name="MaiorPos">A maior posição que a Sessão teve nesta época (voltar não devolve o que o mpv já descartou).</param>
/// <param name="FimDoArquivo">O envio leu o arquivo até o fim.</param>
/// <param name="Seguidas">Quantas reaberturas SEM pulo vieram uma depois da outra (zera com pulo real, espectador novo, troca de arquivo ou época longa).</param>
/// <param name="Tocando">A Sessão está tocando.</param>
/// <param name="HaQuantoAlcancouS">Há quanto tempo o envio "alcançou" nesta época (o último quadro-chave mandado esteve <see cref="RegraDeEpoca.AlcanceAteS"/> à frente da Sessão, ou o arquivo acabou): NaN até acontecer; depois não volta atrás (tocando, o último quadro-chave volta a ficar perto da posição entre um quadro-chave e o seguinte).</param>
/// <param name="NoMesmoPonto">Quantas reaberturas seguidas, com a Sessão parada, recomeçaram no mesmo ponto da época anterior (zera com pulo, espectador novo, troca de arquivo ou ao voltar a tocar).</param>
internal readonly record struct EstadoDeEpoca(
    double Pos, bool PuloPendente, bool FonteAberta, bool FonteParou,
    double EpocaInicio, double IdadeS, double SemAvancoS,
    double PtsMax, double PtsChave, double InicioDeTodos, double MaiorPos,
    bool FimDoArquivo, int Seguidas, bool Tocando = true, int NoMesmoPonto = 0, double HaQuantoAlcancouS = double.NaN);

/// <summary>
/// A resposta da regra. <see cref="Abrir"/> falso e <see cref="Segurou"/> não nulo = precisava reabrir mas o freio segurou (o texto vai para o log, uma vez por época).
/// </summary>
/// <param name="Pulo">A época é por causa de um pulo real da Sessão (os outros motivos não são pulo e passam pelo freio).</param>
/// <param name="Livre">Primeira época (ninguém assistia até agora): abre na hora e não entra na conta do freio.</param>
/// <param name="Parou">A época é por causa do ffmpeg do envio que parou ou não abriu (não entra na conta do "mesmo ponto parado").</param>
internal readonly record struct DecisaoDeEpoca(bool Abrir, string Motivo, bool Pulo, bool Livre, string? Segurou, bool Parou = false)
{
    public static readonly DecisaoDeEpoca Nada = new(false, "", false, false, null);
}

/// <summary>
/// Quando o envio do filme abre uma época nova (spec 011), como regra pura: sem relógio, processo, rede ou trava, para o teste simular o tempo em passos de 400 ms.
/// Caso de campo de 2026-12-05 e 06 (anfitrião com rede e CPU sobrando, cópia direta, quadro-chave a cada ~10 s): um filme teve 110 épocas em 14 min, e cada época derrubava o
/// SRT de todos os espectadores e fazia o player recarregar. Três laços sem ninguém pular: (A) a época começa no quadro-chave ANTERIOR ao ponto e o envio a reabria antes de
/// alcançá-lo, (B) a saída contava a reabertura por troca de época como "rápida" e dormia 5 s, e ao voltar estava "antes do que quem assiste tem guardado", (C) o primeiro quadro-chave
/// da época não contava como início do espectador e o seguinte, já à frente da posição, reabria no mesmo ponto, para sempre.
/// </summary>
internal static class RegraDeEpoca
{
    /// <summary>Quanto atrás da posição o mpv de quem assiste ainda tem (o <c>--demuxer-max-back-bytes</c> da <see cref="StreamTela"/>): pular para trás dentro disso não recarrega.</summary>
    public const double AtrasS = 40;
    /// <summary>Uma época recém-aberta, sem pulo, tem esse tempo para mandar algo e alcançar a Sessão antes de ser reaberta (arquivo grande leva s para soltar o 1º bloco).</summary>
    public const double AberturaMaxS = 10;
    /// <summary>Uma fonte atrasada que ainda anda não é motivo para reabrir: reabrir recomeça do mesmo quadro-chave (~10 s antes do ponto) e joga fora o que já foi mandado.</summary>
    public const double SemAvancoMaxS = 3;
    /// <summary>Menor intervalo entre duas reaberturas sem pulo; dobra a cada reabertura seguida, até <see cref="IntervaloTetoS"/>.</summary>
    public const double IntervaloBaseS = 3;
    public const double IntervaloTetoS = 24;
    /// <summary>Uma época que viveu mais que isso foi uma época de verdade: a troca dela não conta como laço.</summary>
    public const double EpocaLongaS = 30;
    /// <summary>Enquanto o adiantado é menor que isso, o envio está alcançando a posição e pode ir mais rápido.</summary>
    public const double AlcanceAteS = 2;
    /// <summary>O espectador repete o pedido de recarga a cada 4 a 6 s (Windows e Android): um pedido sem repetição há mais que isso, com a Sessão tocando, já não vale.</summary>
    public const double PedidoVenceS = 7;
    /// <summary>Uma época ainda alcançando a posição não guarda pedido de recarga (reabrir só recomeça do quadro-chave e, quando ela alcançasse, o pedido guardado abriria outra época antes de o espectador mostrar a imagem), mas só até essa idade.</summary>
    public const double AlcancandoTetoS = 180;
    /// <summary>Depois de alcançar, a rede ainda leva isto para entregar ao espectador o quadro-chave seguinte: o mpv só procura (e só mostra o ponto) até o fim da faixa procurável, que só cresce quando chega o quadro-chave SEGUINTE.</summary>
    public const double AlcancouFolgaS = 2;
    /// <summary>Pedido que chega com a época menos velha que isso foi feito antes de o espectador receber a época nova (ele pede de novo se ainda precisar): descartado.</summary>
    public const double PedidoCedoDemaisS = 1.5;
    /// <summary>Com a Sessão parada, reabrir no mesmo ponto (a menos de <see cref="MesmoPontoS"/>) dá o mesmo resultado: só se tenta isso <see cref="MesmoPontoMax"/> vezes seguidas.</summary>
    public const double MesmoPontoS = 0.5;
    public const int MesmoPontoMax = 2;

    /// <summary>
    /// Tempo mínimo de vida da época para ela ser trocada sem pulo, depois de <paramref name="seguidas"/> reaberturas sem pulo seguidas: 3, 6, 12, 24 s (teto). É o freio contra
    /// qualquer laço, qualquer que seja a causa.
    /// </summary>
    public static double IntervaloMinimoS(int seguidas) => Math.Min(IntervaloTetoS, IntervaloBaseS * Math.Pow(2, Math.Clamp(seguidas, 0, 10)));

    /// <summary>A conta do freio depois de abrir uma época: pulo real zera; trocar uma época que viveu mais de <see cref="EpocaLongaS"/> zera; senão mais uma seguida.</summary>
    public static int ProximaContagem(int seguidas, bool pulo, double idadeDaEpocaTrocadaS) => pulo || idadeDaEpocaTrocadaS > EpocaLongaS ? 0 : seguidas + 1;

    public static DecisaoDeEpoca Decidir(in EstadoDeEpoca e)
    {
        if (!e.FonteAberta && !e.FonteParou) return new(true, "alguém começou a assistir", false, true, null);
        if (e.FonteParou)
        {
            // pulo real com o ffmpeg parado: a fonte não vai mandar o ponto, então abre na hora e conta como pulo (zera o freio)
            if (e.PuloPendente) return Abre($"pulo para {e.Pos:0.#} s com o ffmpeg do envio parado", true) with { Parou = true };
            var parou = ComFreio(e, e.FonteAberta ? "o ffmpeg do envio parou" : "o ffmpeg do envio não abriu") with { Parou = true };
            if (parou.Abrir) return parou;
        }
        bool pulo = e.PuloPendente;
        // época que ainda está abrindo, ou fonte atrasada que ainda anda: sem pulo de verdade ela tem tempo (caso de 22/11 no Android: reabrir a cada 400 ms deixava o filme preto)
        bool abrindo = !pulo && e.FonteAberta && !e.FonteParou && (e.IdadeS < AberturaMaxS || e.SemAvancoS < SemAvancoMaxS);
        if (double.IsNaN(e.PtsMax))
        {
            // a época acabou de abrir: os dados do ponto dela estão vindo
            if (Math.Abs(e.Pos - e.EpocaInicio) < 2 || abrindo) return DecisaoDeEpoca.Nada;
            return pulo
                ? Abre($"pulo para {e.Pos:0.#} s antes de a época anterior mandar algo", true)
                : ComFreio(e, $"a época não mandou nada em {AberturaMaxS:0} s (a Sessão está em {e.Pos:0.#} s)");
        }
        double inicio = double.IsNaN(e.InicioDeTodos) ? e.EpocaInicio - 10 : e.InicioDeTodos;
        double atras = Math.Max(inicio, e.MaiorPos - AtrasS);
        if (e.Pos < atras - 0.2)
            return pulo
                ? Abre($"pulo para {e.Pos:0.#} s, antes do que quem assiste tem guardado ({atras:0.#} s)", true)
                : ParadoNoMesmoPonto(e)
                    ? new(false, "", false, false, $"a Sessão está parada em {e.Pos:0.#} s e a época já recomeçou {e.NoMesmoPonto} vezes nesse ponto sem o espectador ter o início ({atras:0.#} s); sem reabrir até pulo, espectador novo ou voltar a tocar")
                    : ComFreio(e, $"a Sessão está em {e.Pos:0.#} s, antes do que quem assiste tem guardado ({atras:0.#} s)");
        double frente = e.FimDoArquivo ? double.MaxValue : pulo ? e.PtsChave : e.PtsMax + 2;
        if (e.Pos > frente && !abrindo)
            return pulo
                ? Abre($"pulo para {e.Pos:0.#} s, além do que já foi mandado ({e.PtsChave:0.#} s)", true)
                : ComFreio(e, $"a Sessão está em {e.Pos:0.#} s, além do que já foi mandado ({e.PtsMax:0.#} s)");
        return DecisaoDeEpoca.Nada;
    }

    static DecisaoDeEpoca Abre(string motivo, bool pulo) => new(true, motivo, pulo, false, null);

    /// <summary>
    /// O envio "alcançou" a posição para quem assiste: o último QUADRO-CHAVE mandado está <see cref="AlcanceAteS"/> à frente da Sessão (o carimbo de qualquer quadro, PtsMax, não serve: medido com o mpv real,
    /// a faixa procurável só cresce quando chega o quadro-chave seguinte, e <c>PosicionarAsync</c> só dá Pronto com o alvo dentro dela), ou o arquivo foi lido até o fim. O EnvioStream guarda o instante uma vez por época.
    /// </summary>
    public static bool Alcancou(double ptsChave, double pos, bool fimDoArquivo) => fimDoArquivo || (!double.IsNaN(ptsChave) && ptsChave >= pos + AlcanceAteS);

    /// <summary>Sessão parada, e a época já recomeçou <see cref="MesmoPontoMax"/> vezes seguidas no ponto em que está: reabrir de novo recomeçaria do mesmo quadro-chave (laço C).</summary>
    static bool ParadoNoMesmoPonto(in EstadoDeEpoca e) => !e.Tocando && Math.Abs(e.Pos - e.EpocaInicio) < MesmoPontoS && e.NoMesmoPonto >= MesmoPontoMax;

    /// <summary>A conta do "mesmo ponto parado" depois de abrir uma época: soma só reabertura sem pulo, com a Sessão parada, que recomeça a menos de <see cref="MesmoPontoS"/> da anterior; a do ffmpeg que parou fica como está.</summary>
    public static int ProximoNoMesmoPonto(int atual, bool tocando, bool pulo, bool livre, bool porParada, double posNova, double epocaInicioAnterior)
    {
        if (porParada) return atual;
        return !tocando && !pulo && !livre && Math.Abs(posNova - epocaInicioAnterior) < MesmoPontoS ? atual + 1 : 0;
    }

    /// <summary>
    /// O pedido de recarga de quem assiste (Windows repete a cada 4-5 s, Android a cada 6 s). O anfitrião guarda um por espectador, só se o pedido espera o freio ou um pulo pendente, e os reavalia a cada passada
    /// de 400 ms, sem temporizador. Desistir (não guarda; o espectador repete se ainda precisar): a época já mudou, quem pediu saiu, a época tem menos de <see cref="PedidoCedoDemaisS"/> (o pedido é de antes de ele
    /// receber a época nova), a Sessão está parada no mesmo ponto pela terceira vez, tocando o pedido tem mais de <see cref="PedidoVenceS"/> (pausado não vence por tempo), ou a época ainda está alcançando a
    /// posição: o envio ainda não "alcançou" (<see cref="Alcancou"/>, visto uma vez na época) ou alcançou há menos de <see cref="AlcancouFolgaS"/> (a rede entrega o quadro-chave seguinte), enquanto a fonte avança (avançou há menos de
    /// <see cref="SemAvancoMaxS"/>; sem avançar há mais que isso libera o pedido, para um GOP maior que a leitura adiantada não prender), ou nada mandado e menos de <see cref="AberturaMaxS"/> de idade; até
    /// <see cref="AlcancandoTetoS"/> de idade. Reabrir alcançando só recomeça do quadro-chave anterior, e um pedido guardado abriria outra época no instante em que ela alcançasse, antes de a imagem aparecer.
    /// Esperar: há pulo pendente (a época dele já vem) ou a época ainda não tem o intervalo mínimo do freio (recalculado a cada passada: espectador novo zera o freio e vale na hora). Abrir: o resto.
    /// </summary>
    public static PedidoDeRecarga DecidirPedido(in EstadoDeEpoca e, int epocaDoPedido, int epocaAtual, bool quemPediuAssiste, double idadeDoPedidoS)
    {
        if (epocaDoPedido != epocaAtual || !quemPediuAssiste) return PedidoDeRecarga.Desistir;
        if (e.Tocando && idadeDoPedidoS > PedidoVenceS) return PedidoDeRecarga.Desistir;
        if (ParadoNoMesmoPonto(e)) return PedidoDeRecarga.Desistir;
        if (e.IdadeS < PedidoCedoDemaisS) return PedidoDeRecarga.Desistir;
        bool alcancando = e.IdadeS < AlcancandoTetoS
            && (double.IsNaN(e.PtsMax) ? e.IdadeS < AberturaMaxS
                : double.IsNaN(e.HaQuantoAlcancouS) ? e.SemAvancoS < SemAvancoMaxS : e.HaQuantoAlcancouS < AlcancouFolgaS);
        if (alcancando) return PedidoDeRecarga.Desistir;
        return e.PuloPendente || e.IdadeS < IntervaloMinimoS(e.Seguidas) ? PedidoDeRecarga.Esperar : PedidoDeRecarga.Abrir;
    }

    /// <summary>Reabertura sem pulo: só com a época velha o bastante para o intervalo mínimo da conta de agora.</summary>
    static DecisaoDeEpoca ComFreio(in EstadoDeEpoca e, string motivo)
    {
        double minimo = IntervaloMinimoS(e.Seguidas);
        if (e.IdadeS >= minimo) return Abre(motivo, false);
        return new(false, "", false, false, $"{motivo}; reabertura segurada: a época tem {e.IdadeS:0.#} s e o intervalo mínimo agora é {minimo:0} s");
    }

    /// <summary>
    /// S de filme por s de relógio: o upload (com 30% de folga; o upload é suposto, não medido) dividido pelo fluxo de cada espectador, entre 1,1 e 2. Enquanto o envio ainda não está
    /// <see cref="AlcanceAteS"/> à frente da posição (ou ainda não mandou nada: NaN) o ritmo pode subir até 4: alcançando = o maior entre o calmo e min(4, 0,5 x upload / fluxo), então a parte que
    /// ACELERA usa no máximo metade do upload suposto (o calmo continua a 70% e tem piso de 1,1): depois de cada época ele precisa alcançar o ponto, e é esse o tempo em que quem assiste fica sem imagem. Com 1 espectador num 1080p recomprimido (6 Mbps) o calmo é 2: o buffer de quem assiste cresce 1 s por s tocando e 2 s pausado.
    /// </summary>
    public static double Ritmo(double uploadMbps, double fluxoMbps, int espectadores, double adiantadoS)
    {
        int n = Math.Max(1, espectadores);
        double r = uploadMbps * 0.7 / (fluxoMbps * n);
        double calmo = Math.Clamp(double.IsFinite(r) ? r : 1.1, 1.1, 2.0);
        if (!double.IsNaN(adiantadoS) && adiantadoS >= AlcanceAteS) return calmo;
        // alcançando: a aceleração usa no máximo metade do upload suposto (6 Mbps com 1 espectador: ~2,5x, não 3,4x), e filme leve vai a 4x; o calmo (70%, piso 1,1) nunca é reduzido
        double rapido = uploadMbps * 0.5 / (fluxoMbps * n);
        return Math.Max(calmo, Math.Min(4.0, double.IsFinite(rapido) ? rapido : 1.1));
    }

    /// <summary>
    /// O que fazer depois que o ffmpeg do SRT de um espectador saiu. Só conta "rápida" (viveu menos de 3 s) quando o SRT caiu sozinho na MESMA época: a troca de época derruba o SRT
    /// de propósito, e contá-la fazia a saída dormir 5 s depois de 5 reaberturas, voltar já "antes do que quem assiste tem guardado" e provocar a época seguinte (laço B).
    /// </summary>
    public static (int Rapidas, int EsperaMs) DepoisDaSaida(int rapidas, bool mesmaEpoca, double viveuS)
    {
        if (!mesmaEpoca) return (0, 100);
        rapidas = viveuS < 3 ? rapidas + 1 : 0;
        return (rapidas, rapidas >= 5 ? 5000 : 100);
    }
}

internal enum PedidoDeRecarga { Abrir, Esperar, Desistir }

/// <summary>
/// Quem assiste: o fluxo parou de chegar? Caso de campo de 2026-12-05: o SRT caiu no MEIO de uma época, depois da primeira imagem, e ninguém reabriu: o mpv tocou os ~30 s guardados e
/// congelou. Pede ao anfitrião para reabrir quando o player está tocando, o ponto de agora não chegou (ou o mpv não tem posição) e o fim do que foi guardado não cresce há
/// <see cref="ParadoS"/>. Se o fim cresce (rede lenta) não pede; perto do fim do filme (o fluxo acabou de propósito) e com o anfitrião caído também não. Sem relógio: quem chama
/// passa o tempo (s).
/// </summary>
internal sealed class VigiaDoFluxo
{
    public const double ParadoS = 5, PertoDoFimS = 5;
    double _fimVisto = double.NaN, _desde;

    /// <param name="agoraS">Relógio, em s.</param>
    /// <param name="pontoChegou">O mpv está no ponto da linha do tempo (ou dentro do que chegou).</param>
    /// <param name="fimGuardadoS">O fim do que o mpv tem guardado (NaN sem nada).</param>
    /// <param name="alvoS">Onde a linha do tempo está agora.</param>
    /// <param name="duracaoS">Duração do filme (0 ou NaN se desconhecida).</param>
    public bool Parou(double agoraS, bool tocando, bool pontoChegou, double fimGuardadoS, double alvoS, double duracaoS, bool anfitriaoCaiu)
    {
        if (!tocando || pontoChegou || anfitriaoCaiu) { Zerar(); return false; }
        double fim = double.IsNaN(fimGuardadoS) ? 0 : fimGuardadoS;
        // o fim cresceu (rede lenta) ou recuou (fluxo novo, cache zerado): a contagem recomeça
        if (double.IsNaN(_fimVisto) || Math.Abs(fim - _fimVisto) > 0.05) { _fimVisto = fim; _desde = agoraS; return false; }
        if (agoraS - _desde < ParadoS) return false;
        if (duracaoS > 0 && (alvoS >= duracaoS - PertoDoFimS || fim >= duracaoS - PertoDoFimS)) return false;
        _desde = agoraS; // o próximo pedido, se ainda for preciso, só daqui a ParadoS
        return true;
    }

    void Zerar() { _fimVisto = double.NaN; }
}

/// <summary>
/// Quem assiste: o fluxo MORREU e a ligação com o anfitrião já voltou? Então o próprio player reabre o fluxo (loadfile da mesma URL) no ouvinte da MESMA época, sem pedir nada ao anfitrião.
/// Medido no sandbox (2026-12-21): uns 5 s depois da queda o SRT cai dos dois lados (o ffmpeg do anfitrião sai e o laço dele abre outro ouvinte; o do mpv desiste), e o mpv, que fez um único loadfile,
/// não reconecta: toca os ~30 s guardados, congela, e o <see cref="VigiaDoFluxo"/> só conta DEPOIS disso e pede época nova (~9 s de imagem parada, e reinicia o fluxo de TODOS os espectadores).
/// O sinal de "morreu" é direto: o demuxer do mpv chegou ao fim do fluxo (<c>demuxer-cache-state.eof</c>) longe do fim do filme, ou o mpv ficou ocioso (a abertura falhou). Pausado, cheio e segurado de
/// propósito pelo anfitrião (ele para de mandar além do adiantado, mas a ligação SRT segue viva) NÃO dão eof. Sem laço: <see cref="MaxTentativas"/> por época, com espera crescente entre elas; o que
/// passar disso fica com o <see cref="VigiaDoFluxo"/> (pedido de época de sempre). Sem relógio: quem chama passa o tempo (s).
/// </summary>
internal sealed class ReconexaoDoFluxo
{
    /// <summary>Quanto o eof (ou o mpv ocioso) tem que durar antes de valer: uma troca de época do anfitrião mata o ffmpeg dele um instante antes de a época nova chegar.</summary>
    public const double MorreuS = 1.5;
    /// <summary>Quanto a ligação tem que estar chegando (bytes do túnel crescendo) antes de reconectar: o ouvinte novo do anfitrião só alcança quem tem caminho.</summary>
    public const double LigacaoVoltouS = 0.5;
    public const int MaxTentativas = 3;
    /// <summary>Fluxo vivo por esse tempo depois de uma reconexão: a próxima queda é outra, com tentativas novas (uma live de 2 h tem várias quedas na mesma época).</summary>
    public const double SaudavelS = 10;
    /// <summary>Perto do fim do filme o fluxo acaba de propósito (o anfitrião leu o arquivo até o fim).</summary>
    public const double PertoDoFimS = 5;

    double _mortoDesde = double.NaN, _viaDesde = double.NaN, _vivoDesde = double.NaN, _ultima = double.NaN;
    int _tentativas;

    /// <summary>Tentativas gastas desde o último fluxo saudável (para o log e o teste).</summary>
    public int Tentativas => _tentativas;

    /// <summary>
    /// Ainda há tentativa de reconexão para gastar. Com o fluxo morto e isto verdadeiro, o <see cref="VigiaDoFluxo"/> espera: o pedido de época dele reinicia o fluxo de TODOS os espectadores e, medido no
    /// sandbox (corte de 34 s), disparava no instante em que a rede voltava, antes de a reconexão (que pede 1 s de ligação de volta) agir. Gastas as tentativas, ou sem sinal de eof, o vigia volta a valer.
    /// </summary>
    public bool PodeTentar => _tentativas < MaxTentativas;

    /// <summary>Guardado que sobra no fim (s) para abrir o fluxo novo POR TRÁS (pré-carga: <c>loadfile append</c> com <c>--prefetch-playlist</c>) em vez de trocar na hora: abaixo disso não dá tempo de encher o cache novo.</summary>
    public const double SobraMinS = 2.0;
    /// <summary>Troca para a entrada pré-carregada quando o guardado da atual chega a esse tanto (s); o mpv também troca sozinho no fim dela.</summary>
    public const double TrocaComSobraS = 1.0;

    /// <summary>Há guardado de sobra para a pré-carga (NaN conta como sem sobra: troca na hora, como sem guardado).</summary>
    public static bool ComPreCarga(double sobraS) => !double.IsNaN(sobraS) && sobraS >= SobraMinS;

    /// <summary>A posição do mpv parada por esse tempo (s) com a pré-carga pendente: ele não consome o guardado (pausado esperando dados de uma entrada que morreu, como medido na oscilação de rede), então "sobra 1 s" nunca chegaria.</summary>
    public const double ParadoParaTrocarS = 1.5;

    /// <summary>Hora de passar para a entrada pré-carregada: o guardado da atual quase acabou, o mpv já passou sozinho, ou a posição parou de andar (<see cref="ParadoParaTrocarS"/>).</summary>
    public static bool HoraDeTrocar(double sobraS, bool mpvJaTrocou, bool posicaoParada = false) => mpvJaTrocou || posicaoParada || double.IsNaN(sobraS) || sobraS <= TrocaComSobraS;

    /// <summary>Época nova (ou troca de episódio): o ouvinte é outro e as contas recomeçam.</summary>
    public void Zerar() { _mortoDesde = _viaDesde = _vivoDesde = _ultima = double.NaN; _tentativas = 0; }

    /// <summary>Espera antes da tentativa de número <paramref name="feitas"/> + 1 (a primeira é logo): 4 s, depois 10 s.</summary>
    public static double EsperaS(int feitas) => feitas <= 0 ? 0 : feitas == 1 ? 4 : 10;

    /// <param name="agoraS">Relógio, em s.</param>
    /// <param name="tocando">A linha do tempo do anfitrião está tocando (pausado, o guardado segue na tela: reconectar só o descartaria).</param>
    /// <param name="fluxoMorto">O demuxer chegou ao eof ou o mpv ficou ocioso depois de a época tocar.</param>
    /// <param name="fluxoSaudavel">Há demuxer e ele NÃO está em eof (nada lido ainda não conta como saudável nem como morto).</param>
    /// <param name="ligacaoViva">Chegaram pacotes do anfitrião agora há pouco (e o túnel está conectado).</param>
    /// <param name="fimGuardadoS">O fim do que o mpv guardou (NaN sem nada); perto do fim do filme o fluxo acaba de propósito.</param>
    public bool Reconectar(double agoraS, bool tocando, bool fluxoMorto, bool fluxoSaudavel, bool ligacaoViva, double fimGuardadoS, double duracaoS, bool anfitriaoCaiu)
    {
        if (anfitriaoCaiu || !tocando) { _mortoDesde = double.NaN; _viaDesde = double.NaN; return false; }
        if (!ligacaoViva) _viaDesde = double.NaN; else if (double.IsNaN(_viaDesde)) _viaDesde = agoraS;
        if (!fluxoMorto)
        {
            _mortoDesde = double.NaN;
            if (!fluxoSaudavel) { _vivoDesde = double.NaN; return false; }
            if (double.IsNaN(_vivoDesde)) _vivoDesde = agoraS;
            else if (_tentativas > 0 && agoraS - _vivoDesde >= SaudavelS) _tentativas = 0;
            return false;
        }
        _vivoDesde = double.NaN;
        if (double.IsNaN(_mortoDesde)) _mortoDesde = agoraS;
        if (duracaoS > 0 && !double.IsNaN(fimGuardadoS) && fimGuardadoS >= duracaoS - PertoDoFimS) return false;
        if (agoraS - _mortoDesde < MorreuS || double.IsNaN(_viaDesde) || agoraS - _viaDesde < LigacaoVoltouS) return false;
        if (_tentativas >= MaxTentativas) return false;
        if (!double.IsNaN(_ultima) && agoraS - _ultima < EsperaS(_tentativas)) return false;
        _tentativas++; _ultima = agoraS; _mortoDesde = double.NaN; // a abertura nova tem que provar que vive: o eof só vale de novo depois de MorreuS
        return true;
    }
}

/// <summary>
/// A ligação com o anfitrião voltou de verdade? Um pacote isolado não basta (rede que pisca): são precisas <see cref="LeiturasMin"/> leituras seguidas do contador de bytes do túnel, espaçadas de
/// <see cref="EspacoS"/>, cada uma maior que a anterior (o túnel manda um ping por segundo, então uma ligação saudável cresce a cada leitura). Uma leitura sem crescer zera a conta. Sem relógio: quem chama passa o tempo (s).
/// </summary>
internal sealed class LigacaoViva
{
    public const int LeiturasMin = 3;
    public const double EspacoS = 1.0;
    double _ultimaS = double.NaN;
    long _ultimoBytes = -1;
    int _seguidas;

    /// <summary>Registra o contador de bytes recebidos agora; devolve se a ligação está viva.</summary>
    public bool Amostrar(double agoraS, long bytes)
    {
        if (double.IsNaN(_ultimaS)) { _ultimaS = agoraS; _ultimoBytes = bytes; return false; }
        if (agoraS - _ultimaS >= EspacoS)
        {
            _seguidas = bytes > _ultimoBytes ? _seguidas + 1 : 0;
            _ultimaS = agoraS; _ultimoBytes = bytes;
        }
        return _seguidas >= LeiturasMin;
    }
}

/// <summary>
/// Quem assiste, esperando os dados do ponto depois de abrir uma época (ou reconectar): quando desistir e pedir época nova. Pedir época reinicia o fluxo de TODOS os espectadores e reabre no mesmo ritmo, então
/// não ajuda enquanto o que chega ainda cresce (medido: com 7 Mbps o trecho sai a ~1,5x e o ponto só entra na faixa procurável quando chega o quadro-chave seguinte, passando dos 12 s fixos de antes).
/// Passou de <see cref="EsperaMinS"/> e o fim do guardado (cache-end) parou de crescer há <see cref="ParouHaS"/>, ou passou do teto de <see cref="TetoS"/> (o adiantado do anfitrião é de 30 s de filme: mais espera que isso é fluxo preso).
/// </summary>
internal static class EsperaDoPonto
{
    public const double EsperaMinS = 12, ParouHaS = 3, TetoS = 30;
    /// <summary>Janela depois de uma reconexão do fluxo (ou da pré-carga dela) em que a espera estendida vale.</summary>
    public const double JanelaReconexaoS = 90;
    /// <summary>
    /// <paramref name="aposReconexao"/>: o mecanismo de reconexão agiu há pouco (ou está em andamento). Só então vale a espera estendida (fim guardado crescendo, até o teto): fora disso é o comportamento de antes, pedir época aos 12 s.
    /// </summary>
    public static bool Desistir(double esperaS, double haQuantoCresceuS, bool aposReconexao)
        => aposReconexao ? (esperaS > TetoS || (esperaS > EsperaMinS && haQuantoCresceuS > ParouHaS)) : esperaS > EsperaMinS;

    /// <summary>Até quanto atrás do ponto (s) o player começa em vez de ficar parado esperando o quadro-chave seguinte.</summary>
    public const double AtrasMaxS = 3;
    /// <summary>Quanto já precisa ter chegado depois de onde ele começa (s): sem isso a imagem pararia de novo logo adiante.</summary>
    public const double ChegouDepoisS = 1;
    /// <summary>
    /// De onde começar quando o ponto ainda não dá para procurar: o fim da faixa procurável que fica logo atrás dele; NaN = esperar. Caso de 2026-12-23 (`sandbox-filme`): o quadro-chave de 110 s chegou uns
    /// 0,1 s depois de a Sessão passar por ele, e o player ficou 5 s parado até o de 120 s. Tocar um pouco atrás e deixar a correção de sempre acertar (velocidade até 1 s, pulo quando o ponto chega) não para a imagem.
    /// </summary>
    public static double ComecarAtras(double alvoS, double fimProcuravelS, double fimGuardadoS)
        => alvoS > fimProcuravelS && alvoS - fimProcuravelS <= AtrasMaxS && fimGuardadoS - fimProcuravelS >= ChegouDepoisS ? fimProcuravelS - 0.05 : double.NaN;

    /// <summary>
    /// O mesmo limite com o fluxo RECÉM-ABERTO (abertura, época nova, reconexão), quando não há mais nada para mostrar: o envio começa no quadro-chave antes da Sessão, com 10 s entre eles o começo fica até 10 s atrás,
    /// mais o que leva para chegar. Medido em 2026-12-23 com corte de 34 s: a imagem esperava 5 a 10 s depois de reabrir, com filme chegando que dava para mostrar.
    /// </summary>
    public const double AtrasFluxoNovoS = 12;
    /// <summary>
    /// <see cref="ComecarAtras(double,double,double)"/> com o fluxo recém-aberto: vale também a posição em que o mpv abriu (<paramref name="posicaoS"/>, o primeiro quadro do fluxo, antes de haver faixa procurável) e
    /// até <see cref="AtrasFluxoNovoS"/> atrás, desde que não repita mais de <see cref="AtrasMaxS"/> do que a pessoa já viu (<paramref name="vistoS"/>; NaN = nada visto).
    /// </summary>
    public static double ComecarAtras(double alvoS, double fimProcuravelS, double fimGuardadoS, double posicaoS, double vistoS)
    {
        if (fimProcuravelS >= alvoS) return double.NaN; // o ponto está no que dá para procurar (ou o que chegou começa depois dele)
        double de = double.IsNaN(fimProcuravelS) ? double.NaN : fimProcuravelS - 0.05;
        if (posicaoS <= alvoS && !(de >= posicaoS)) de = posicaoS;
        if (double.IsNaN(de) || !(fimGuardadoS - de >= ChegouDepoisS)) return double.NaN;
        double limite = vistoS <= alvoS && de < vistoS - AtrasMaxS ? AtrasMaxS : AtrasFluxoNovoS;
        return alvoS - de <= limite ? de : double.NaN;
    }
}

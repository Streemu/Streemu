namespace Streemu.Media;

/// <summary>
/// Como o conserto manual terminou. Os nomes viram os códigos da telemetria (<see cref="ConsertoManual.Codigo"/>).
/// <see cref="Interrompido"/>: a janela do player foi minimizada ou escondida no meio do conserto (a pessoa voltou ao jogo): não há como medir nem reabrir, e a culpa não é de ninguém.
/// </summary>
public enum ResultadoDoConserto { Voltou, ReabriuVoltou, NaoVoltou, CedoDemais, Limite, Interrompido }

/// <summary>O que o conserto pede ao player. <see cref="Concluir"/> é resultado, não ordem.</summary>
public enum AcaoDoConserto { Nada, Ressincronizar, Reabrir, Concluir }

/// <summary>
/// A decisão do conserto, com as medidas para a telemetria (só números e códigos). <see cref="Registrar"/>: vale um evento <c>conserto_manual</c>.
/// <see cref="Etapa"/>: a última ação que o conserto tomou ("ressincronizou" ou "reabriu"; nulo se nem chegou a agir). Descartes/s e fps "antes" são os de
/// poucos segundos antes do clique, "depois" os da janela medida ao fim (0 = não mediu).
/// </summary>
public readonly record struct DecisaoDoConserto(
    AcaoDoConserto Acao, ResultadoDoConserto? Resultado = null, string? Etapa = null, long Ms = 0,
    double DescartesAntes = 0, int FpsAntes = 0, double DescartesDepois = 0, int FpsDepois = 0, bool Registrar = false)
{
    public static readonly DecisaoDoConserto Nenhuma = default;
}

/// <summary>
/// O botão de conserto do player (spec 049, fase A): a regra do que o clique faz e de como o resultado é lido. Pura: sem janela, player nem relógio (quem chama
/// passa o instante, em ms de um relógio monotônico). O <c>Viewer</c> executa as ações e entrega as amostras da mesma leitura da <see cref="VigiaDoPlayer"/>.
/// <para>
/// Clique: no máximo um a cada <see cref="IntervaloMs"/> (10 s) por live ("cedo demais" não age). Com IPC (mpv) ressincroniza (<c>drop-buffers</c>); sem IPC (ffplay)
/// reabre direto. Depois do <c>drop-buffers</c> o mpv fica ~3 s sem quadros (espera o quadro-chave): a medida só conta a partir de <see cref="PosRessincMs"/> e dura
/// <see cref="MedirMs"/>, com o critério da vigia (descartes/s abaixo do limiar de <see cref="VigiaDoPlayer.Limiar"/>) mais um piso de fps: o fps medido abaixo da
/// metade do anunciado é imagem que não chega, mesmo com descarte baixo. Melhorou: "Voltou". Não melhorou (ou a ressincronização não saiu, ou deu
/// <see cref="EsperaMaxRessincMs"/> sem medida): reabre, se os limites da vigia deixam (<c>podeReabrir</c>); senão termina em "limite". Reaberto, a medida começa
/// <see cref="PosAberturaMs"/> depois de o player abrir e das amostras voltarem; melhorou: "voltou" (etapa reabriu); não melhorou, ou <see cref="EsperaMaxReaberturaMs"/>
/// sem imagem: "não voltou" (a imagem que chega já vem ruim: o problema parece estar em quem transmite).
/// </para>
/// Sem fps conhecido a janela não se avalia: depois da ressincronização isso conta como "não melhorou"; depois da reabertura, como "voltou" (reabriu e não há o que
/// dizer em contrário). Seguro entre threads (o clique vem da tela, as amostras da thread do player).
/// </summary>
public sealed class ConsertoManual
{
    public const int IntervaloMs = 10_000, MedirMs = 3_000, MensagemMs = 3_000;
    /// <summary>Depois do <c>drop-buffers</c> o descarte cai a ~0 sem ter resolvido nada: a mesma espera da vigia.</summary>
    public const int PosRessincMs = VigiaDoPlayer.PosRessincMs;
    /// <summary>Depois de o player reabrir (e as amostras voltarem), quanto esperar antes de medir: o <c>estimated-vf-fps</c> do mpv leva uns segundos para assentar.</summary>
    public const int PosAberturaMs = 2_000;
    public const int EsperaMaxRessincMs = 12_000, EsperaMaxReaberturaMs = 25_000;
    /// <summary>Fração do fps anunciado abaixo da qual o fps medido diz que a imagem não está chegando.</summary>
    public const double PisoDoFps = 0.5;

    public const string Ressincronizou = "ressincronizou", Reabriu = "reabriu";

    enum Fase { Parado, Ressincronizando, Reabrindo }

    readonly object _g = new();
    readonly Func<long, bool> _podeReabrir;
    readonly List<AmostraDaVigia> _amostras = new();
    Fase _fase;
    long _cliqueMs = long.MinValue, _acaoMs, _de;
    bool _temIpc, _avisouCedo, _aguardaAmostra;
    string? _etapa, _etapaAntesDeReabrir;
    double _antesTaxa; int _antesFps;
    string? _texto; long _textoAte;
    ResultadoDoConserto? _ultimo; long _ultimoMs;

    /// <param name="podeReabrir">Os limites de reabertura da vigia (por episódio, 10 min e hora) deixam reabrir agora? Recebe o instante.</param>
    public ConsertoManual(Func<long, bool> podeReabrir) => _podeReabrir = podeReabrir;

    /// <summary>Há um conserto em andamento (o ícone da barra gira e a vigia fica de fora).</summary>
    public bool Ativo { get { lock (_g) return _fase != Fase.Parado; } }

    /// <summary>Live nova: esquece tudo, inclusive o intervalo.</summary>
    public void Reiniciar()
    {
        lock (_g)
        {
            _fase = Fase.Parado; _amostras.Clear(); _cliqueMs = long.MinValue; _etapa = null; _texto = null; _ultimo = null; _avisouCedo = false; _aguardaAmostra = false;
        }
    }

    public static string Codigo(ResultadoDoConserto r) => r switch
    {
        ResultadoDoConserto.Voltou => "voltou", ResultadoDoConserto.ReabriuVoltou => "reabriu_voltou", ResultadoDoConserto.NaoVoltou => "nao_voltou",
        ResultadoDoConserto.CedoDemais => "cedo_demais", ResultadoDoConserto.Interrompido => "interrompido", _ => "limite",
    };

    /// <summary>A frase do resultado (dica e nome acessível do botão), em português claro.</summary>
    public static string Mensagem(ResultadoDoConserto r) => r switch
    {
        ResultadoDoConserto.Voltou or ResultadoDoConserto.ReabriuVoltou => "Voltou",
        ResultadoDoConserto.NaoVoltou => "Parece ser no PC de quem transmite",
        ResultadoDoConserto.CedoDemais => "Espere um pouco para tentar de novo",
        ResultadoDoConserto.Interrompido => "Conserto interrompido",
        _ => "Muitas tentativas; espere um pouco",
    };

    public const string MensagemConsertando = "Consertando…";

    /// <summary>A frase do botão agora: "Consertando…" durante o conserto, o resultado por <see cref="MensagemMs"/> depois, nulo fora disso.</summary>
    public string? Texto(long ms)
    {
        lock (_g)
        {
            if (_fase != Fase.Parado) return MensagemConsertando;
            return _texto != null && ms < _textoAte ? _texto : null;
        }
    }

    /// <summary>O clique. Dentro do intervalo, com um conserto em curso ou com o player no meio de uma reabertura (<paramref name="ocupado"/>) não faz nada ("cedo demais"); senão começa o conserto.</summary>
    public DecisaoDoConserto Clicar(long ms, bool temIpc, bool ocupado = false)
    {
        lock (_g)
        {
            if (_fase != Fase.Parado || ocupado || _cliqueMs != long.MinValue && ms - _cliqueMs < IntervaloMs)
            {
                bool registrar = !_avisouCedo;   // um evento por clique aceito: quem martela o botão não enche a telemetria
                _avisouCedo = true;
                Mostrar(ms, ResultadoDoConserto.CedoDemais);
                return new DecisaoDoConserto(AcaoDoConserto.Concluir, ResultadoDoConserto.CedoDemais, null, 0, Registrar: registrar);
            }
            _cliqueMs = ms; _avisouCedo = false; _etapa = null; _temIpc = temIpc;
            _texto = null; _ultimo = null; // um "cedo demais" de poucos segundos atrás não vale para o conserto que começa agora
            var antes = Medir(ms - 5_000, ms);
            (_antesTaxa, _antesFps) = antes.Ok ? (antes.Taxa, antes.Fps) : (0, 0);
            if (temIpc) return Ressincronizar(ms);
            if (_podeReabrir(ms)) return Reabrir(ms);
            return Concluir(ms, ResultadoDoConserto.Limite, null, default);
        }
    }

    DecisaoDoConserto Ressincronizar(long ms)
    {
        _fase = Fase.Ressincronizando; _acaoMs = ms; _de = ms + PosRessincMs; _etapa = Ressincronizou;
        _amostras.RemoveAll(s => s.Ms >= ms); // o que vem depois do comando é a medida
        return new DecisaoDoConserto(AcaoDoConserto.Ressincronizar, Etapa: _etapa);
    }

    DecisaoDoConserto Reabrir(long ms)
    {
        _etapaAntesDeReabrir = _etapa;
        _fase = Fase.Reabrindo; _acaoMs = ms; _de = long.MaxValue; _etapa = Reabriu; // só mede depois de o player abrir
        return new DecisaoDoConserto(AcaoDoConserto.Reabrir, Etapa: _etapa);
    }

    DecisaoDoConserto Concluir(long ms, ResultadoDoConserto r, string? etapa, Medida depois)
    {
        _fase = Fase.Parado; _aguardaAmostra = false;
        Mostrar(ms, r);
        return new DecisaoDoConserto(AcaoDoConserto.Concluir, r, etapa, ms - _cliqueMs, Math.Round(_antesTaxa, 1), _antesFps,
            depois.Ok ? Math.Round(depois.Taxa, 1) : 0, depois.Ok ? depois.Fps : 0, true);
    }

    void Mostrar(long ms, ResultadoDoConserto r) { _texto = Mensagem(r); _textoAte = ms + MensagemMs; _ultimo = r; _ultimoMs = ms; }

    /// <summary>
    /// O último resultado e há quanto tempo (ms) ele saiu, enquanto a barra ainda o mostra (<see cref="MensagemMs"/>); nulo fora disso. A barra não escreve o texto: conta o resultado
    /// com a cor e o glifo do ícone (e a frase vai só na dica e no nome acessível).
    /// </summary>
    public (ResultadoDoConserto Resultado, long DesdeMs)? Ultimo(long ms)
    {
        lock (_g) return _ultimo is { } r && _texto != null && ms >= _ultimoMs && ms < _textoAte ? (r, ms - _ultimoMs) : null;
    }

    /// <summary>A ressincronização não saiu (o pipe do mpv não abriu ou o comando falhou): segue para a reabertura, se os limites deixam.</summary>
    public DecisaoDoConserto RessincronizacaoFalhou(long ms)
    {
        lock (_g) return _fase == Fase.Ressincronizando ? SemMelhora(ms, default) : DecisaoDoConserto.Nenhuma;
    }

    /// <summary>
    /// A janela do player saiu de vista (minimizada ou escondida) com o conserto em curso: termina em "interrompido", sem medir, sem reabrir e sem culpar ninguém (o prazo de 25 s
    /// não pode virar "não voltou" só porque a pessoa voltou ao jogo). Fora do conserto não faz nada. O intervalo de 10 s do clique continua contando.
    /// </summary>
    public DecisaoDoConserto JanelaFora(long ms)
    {
        lock (_g) return _fase == Fase.Parado ? DecisaoDoConserto.Nenhuma : Concluir(ms, ResultadoDoConserto.Interrompido, _etapa, default);
    }

    /// <summary>
    /// O app recusou a reabertura que o conserto pediu (a janela está minimizada ou escondida): termina em "interrompido" com a etapa que de fato aconteceu antes do pedido
    /// (<c>ressincronizou</c> se houve ressincronização; nula se o clique pediu reabrir direto). Fora do conserto não faz nada.
    /// </summary>
    public DecisaoDoConserto ReaberturaRecusada(long ms)
    {
        lock (_g) return _fase == Fase.Parado ? DecisaoDoConserto.Nenhuma : Concluir(ms, ResultadoDoConserto.Interrompido, _etapaAntesDeReabrir, default);
    }

    /// <summary>
    /// O player abriu (ou reabriu): qualquer medida em curso recomeça (o contador do mpv zerou). A medida só começa <see cref="PosAberturaMs"/> depois da primeira amostra
    /// que chegar daqui, não do <c>Launch</c>: as amostras só vêm depois de a imagem aparecer, e contar do <c>Launch</c> media o fps ainda subindo.
    /// </summary>
    public void PlayerAberto(long ms)
    {
        lock (_g)
        {
            _amostras.Clear();
            if (_fase == Fase.Parado) return;
            _de = long.MaxValue; _aguardaAmostra = true;
        }
    }

    /// <summary>Uma amostra do player (a mesma da vigia). Sempre guardada (o "antes" do próximo clique); durante o conserto, mede e decide.</summary>
    public DecisaoDoConserto Observar(in AmostraDaVigia a)
    {
        lock (_g)
        {
            // o contador do mpv zerou sem o player reabrir: a base é nova
            if (_amostras.Count > 0 && a.Descartes < _amostras[^1].Descartes) _amostras.Clear();
            _amostras.Add(a);
            long corte = a.Ms - 20_000;
            _amostras.RemoveAll(s => s.Ms < corte);
            if (_aguardaAmostra && _fase != Fase.Parado) { _aguardaAmostra = false; _de = a.Ms + PosAberturaMs; }
            return _fase == Fase.Parado ? DecisaoDoConserto.Nenhuma : Avaliar(a.Ms);
        }
    }

    /// <summary>O relógio andando sem amostra (a janela escondida, o player reabrindo): só os prazos.</summary>
    public DecisaoDoConserto Passo(long ms)
    {
        lock (_g) return _fase == Fase.Parado ? DecisaoDoConserto.Nenhuma : Avaliar(ms);
    }

    DecisaoDoConserto Avaliar(long ms)
    {
        var m = _de == long.MaxValue ? default : Medir(_de, long.MaxValue);
        if (_fase == Fase.Ressincronizando)
        {
            if (m.Ok && m.Boa) return Concluir(ms, ResultadoDoConserto.Voltou, Ressincronizou, m);
            if (m.Ok && !m.Boa || ms - _acaoMs >= EsperaMaxRessincMs || m.Completa && m.Fps == 0) return SemMelhora(ms, m);
            return DecisaoDoConserto.Nenhuma;
        }
        if (m.Ok && m.Boa || m.Completa && m.Fps == 0) return Concluir(ms, ResultadoDoConserto.ReabriuVoltou, Reabriu, m);
        if (m.Ok || ms - _acaoMs >= EsperaMaxReaberturaMs) return Concluir(ms, ResultadoDoConserto.NaoVoltou, Reabriu, m);
        return DecisaoDoConserto.Nenhuma;
    }

    DecisaoDoConserto SemMelhora(long ms, Medida m)
    {
        if (_podeReabrir(ms)) return Reabrir(ms);
        return Concluir(ms, ResultadoDoConserto.Limite, Ressincronizou, m);
    }

    // ------------------------------------------------------------------ medida

    /// <summary>
    /// <see cref="Ok"/>: a janela tem fps conhecido e ao menos <see cref="MedirMs"/> (menos a tolerância) de amostras; <see cref="Completa"/>: tem a duração mas o fps é desconhecido;
    /// <see cref="Boa"/>: descartes/s abaixo do limiar e fps acima do piso.
    /// </summary>
    readonly record struct Medida(bool Ok, bool Completa, bool Boa, double Taxa, int Fps);

    /// <summary>A medida das amostras de <paramref name="de"/> a <paramref name="ate"/> (sem amostra antes de <paramref name="de"/>).</summary>
    Medida Medir(long de, long ate)
    {
        AmostraDaVigia? primeira = null, ultima = null;
        var fps = new List<int>();
        int anunciado = 0, hz = 0;
        foreach (var s in _amostras)
        {
            if (s.Ms < de || s.Ms > ate) continue;
            primeira ??= s; ultima = s;
            if (s.Fps is > 0 and < 1000) fps.Add(s.Fps);
            if (s.FpsAnunciado is > 0 and < 1000) anunciado = s.FpsAnunciado;
            if (s.Hz > 0) hz = s.Hz;
        }
        if (primeira is not { } p || ultima is not { } u || u.Ms - p.Ms < MedirMs - VigiaDoPlayer.ToleranciaMs) return default;
        int f = 0;
        if (fps.Count > 0) { fps.Sort(); f = fps[fps.Count / 2]; }
        if (anunciado > 0) f = f == 0 ? anunciado : Math.Min(f, (int)Math.Floor(anunciado * (1 + VigiaDoPlayer.MargemDoFpsAnunciado) + 1e-6));
        double taxa = Math.Max(0, u.Descartes - p.Descartes) * 1000.0 / (u.Ms - p.Ms);
        if (f == 0) return new Medida(false, true, false, taxa, 0);
        bool boa = taxa < VigiaDoPlayer.Limiar(f, hz > 0 ? hz : VigiaDoPlayer.HzPadrao) && !(anunciado > 0 && fps.Count > 0 && f < anunciado * PisoDoFps);
        return new Medida(true, true, boa, taxa, f);
    }
}

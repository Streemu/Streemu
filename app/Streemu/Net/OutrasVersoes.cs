using System.Globalization;
using System.Text.Json.Nodes;

namespace Streemu.Net;

/// <summary>Onde ficam, por conta, a resposta ao cartão que o servidor ainda não confirmou e o dia do último "mostrou". No app é o estado salvo; no teste, um dicionário.</summary>
public interface IGuardaDasOutrasVersoes
{
    string? Ler(string chave);
    /// <summary>Nulo apaga.</summary>
    void Gravar(string chave, string? valor);
}

/// <summary>
/// A regra do cartão "outras versões" do Início (spec 063, 4) no app do Windows: quando consultar o servidor, o "mostrou" de uma vez por dia e a resposta que
/// ainda não chegou. A mesma regra do navegador (web/src/outras-versoes-regra.ts). C# puro, sem tela e sem rede; usada só na thread da tela. Na dúvida, silêncio.
/// </summary>
public sealed class OutrasVersoes
{
    public const string AcaoMostrou = "mostrou", AcaoVer = "ver", AcaoFechou = "fechou";
    /// <summary>Tempo escondido (bandeja ou minimizado) a partir do qual voltar conta como abrir o app de novo.</summary>
    public static readonly TimeSpan FundoQueReabre = TimeSpan.FromMinutes(30);

    readonly IGuardaDasOutrasVersoes _guarda;
    readonly Func<string, Task<IReadOnlyList<string>?>> _consultar;
    readonly Func<string, string, Task<bool>> _responder;
    readonly Action _mudou;
    readonly Func<DateTimeOffset> _agora;

    string? _conta;                  // de quem é o que está na memória
    bool _consultado;                // nesta abertura, para esta conta
    IReadOnlyList<string> _faltam = [];
    string? _diaDaConsulta;          // dia de Brasília em que esta abertura consultou
    string? _mostrouTentadoEm;       // um envio por dia e por abertura, mesmo que falhe
    DateTimeOffset? _saiuEm;         // quando o app saiu de vista; nulo = está à vista
    int _geracao;                    // sobe ao trocar de conta, reabrir ou responder: resposta que saiu antes está velha

    /// <param name="consultar">O <c>GET</c> da conta dita; nulo = não mostrar (sem rota, sem rede, demora, resposta estranha).</param>
    /// <param name="responder">O <c>POST</c> (conta, ação) na conta dita e em nenhuma outra; verdadeiro só se o servidor confirmou.</param>
    /// <param name="mudou">O que <see cref="Faltam"/> devolve pode ter mudado.</param>
    public OutrasVersoes(IGuardaDasOutrasVersoes guarda, Func<string, Task<IReadOnlyList<string>?>> consultar, Func<string, string, Task<bool>> responder, Action mudou,
        Func<DateTimeOffset>? agora = null)
    {
        _guarda = guarda; _consultar = consultar; _responder = responder; _mudou = mudou;
        _agora = agora ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>O <c>faltam</c> de uma resposta do servidor, sem o Windows (é a versão em uso). Vazio = não mostrar. Campo desconhecido é ignorado.</summary>
    public static IReadOnlyList<string> LerFaltam(JsonObject? resposta)
    {
        try
        {
            if (resposta?["mostrar"] is not JsonValue m || !m.TryGetValue<bool>(out var mostrar) || !mostrar) return [];
            if (resposta["faltam"] is not JsonArray lista) return [];
            var veio = lista.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var t) ? t : null).ToHashSet();
            return new[] { "android", "web" }.Where(veio.Contains).ToArray();
        }
        catch (Exception) { return []; } // campo repetido no JSON, por exemplo: só estoura na leitura
    }

    /// <summary>
    /// Chamada sempre que o Início pode mostrar o cartão: só na primeira vez por abertura (e quando a conta muda) vai ao servidor. Com uma resposta pendente,
    /// só tenta mandá-la: a pessoa já respondeu, então nesta abertura o cartão não aparece de qualquer jeito.
    /// </summary>
    public async Task ConferirAsync(string? conta)
    {
        if (conta != _conta) Zerar(conta);
        if (conta == null || _consultado) return;
        _consultado = true;
        _diaDaConsulta = Hoje();
        int geracao = _geracao;
        try
        {
            if (Pendente(conta) != null) { await EnviarPendenteAsync(conta); return; }
            var faltam = await _consultar(conta);
            if (geracao != _geracao || faltam is not { Count: > 0 }) return;
            _faltam = faltam;
            _mudou();
        }
        catch (Exception) { /* silêncio */ }
    }

    /// <summary>O que falta para esta conta conhecer; vazio = não mostrar.</summary>
    public IReadOnlyList<string> Faltam(string? conta) =>
        // de um dia para o outro a resposta envelhece (o servidor conta os dias): some até a próxima abertura
        conta == null || conta != _conta || _diaDaConsulta != Hoje() || Pendente(conta) != null ? [] : _faltam;

    /// <summary>O cartão está de fato na tela: manda "mostrou", uma vez por dia de Brasília.</summary>
    public async Task MostrouAsync(string? conta)
    {
        var hoje = Hoje();
        if (conta == null || Faltam(conta).Count == 0 || _mostrouTentadoEm == hoje || _guarda.Ler(ChaveDoDia(conta)) == hoje) return;
        _mostrouTentadoEm = hoje;
        try { if (await _responder(conta, AcaoMostrou)) _guarda.Gravar(ChaveDoDia(conta), hoje); }
        catch (Exception) { /* o servidor conta de novo outro dia */ }
    }

    /// <summary>"Ver como" ou ✕: o cartão some na hora, e a resposta fica guardada até o servidor confirmar.</summary>
    public async Task ResponderAsync(string? conta, string acao)
    {
        if (conta == null || conta != _conta || acao is not (AcaoVer or AcaoFechou)) return;
        _guarda.Gravar(ChaveDaPendente(conta), acao); // antes de mandar: se o app fechar no meio, vai na próxima abertura
        _faltam = [];
        _geracao++;
        _mudou();
        await EnviarPendenteAsync(conta);
    }

    /// <summary>A resposta desta conta que o servidor ainda não confirmou.</summary>
    public string? Pendente(string conta) => _guarda.Ler(ChaveDaPendente(conta)) is AcaoVer or AcaoFechou ? _guarda.Ler(ChaveDaPendente(conta)) : null;

    /// <summary>
    /// De tempos em tempos, com o app à vista ou não: depois de <see cref="FundoQueReabre"/> escondido, ou noutro dia de Brasília, é uma abertura nova e a próxima
    /// <see cref="ConferirAsync"/> consulta outra vez (ou reenvia a resposta pendente).
    /// </summary>
    public void Tique(bool aVista)
    {
        if (!aVista) { _saiuEm ??= _agora(); return; }
        var saiu = _saiuEm;
        _saiuEm = null;
        if ((saiu is { } s && _agora() - s >= FundoQueReabre) || (_consultado && _diaDaConsulta != Hoje())) Zerar(_conta);
    }

    void Zerar(string? conta)
    {
        bool tinha = _faltam.Count > 0;
        _conta = conta; _consultado = false; _faltam = []; _diaDaConsulta = null; _mostrouTentadoEm = null;
        _geracao++;
        if (tinha) _mudou();
    }

    async Task EnviarPendenteAsync(string conta)
    {
        try { if (Pendente(conta) is { } acao && await _responder(conta, acao)) _guarda.Gravar(ChaveDaPendente(conta), null); }
        catch (Exception) { /* fica para a próxima abertura */ }
    }

    static string ChaveDaPendente(string conta) => "pendente:" + conta;
    static string ChaveDoDia(string conta) => "mostrou:" + conta;

    // dias de Brasília, como o servidor conta (sem horário de verão desde 2019)
    string Hoje() => _agora().ToOffset(TimeSpan.FromHours(-3)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

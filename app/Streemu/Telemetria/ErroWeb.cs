using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Streemu.Telemetria;

/// <summary>
/// O evento <c>erro_web</c> (docs/TELEMETRIA.md): a interface nova (WebView2) falhou, na página (erro de JavaScript) ou na ponte (um pedido da tela ao app falhou ou estourou o prazo).
/// Regra 9: só nomes de listas fechadas e textos que passam numa regra estrita; nunca a mensagem do erro, pilha, nome de pessoa, título de janela, URL nem caminho.
/// O mesmo erro grava um evento só, e a sessão grava no máximo <see cref="Teto"/>; os contadores do intervalo (<c>telemetria_custo.web</c>) contam tudo o que chega. Nunca lança.
/// Sai por <see cref="UiSinais.Emitir"/>: vale o mesmo liga e desliga dos outros sinais da tela.
/// </summary>
public static partial class ErroWeb
{
    public const string Tipo = "erro_web";
    public const int Teto = 20;
    /// <summary>Máximo de eventos de queda de processo por sessão (fora do <see cref="Teto"/>).</summary>
    public const int TetoDeQuedas = 10;
    /// <summary>A queda de um processo que as superfícies dividem (GPU, navegador, outro) chega a cada uma delas: dentro desta janela é a mesma.</summary>
    static readonly TimeSpan MesmaQueda = TimeSpan.FromSeconds(5);

    // só nomes de classe de erro (ou os códigos da ponte que nascem na página): um "name" qualquer poderia levar texto da pessoa
    [GeneratedRegex(@"\A[A-Za-z]{0,35}(Error|Exception)\z")] private static partial Regex NomeDeErro();
    // só o nome de um arquivo .js (sem caminho, URL nem query), linha e coluna
    [GeneratedRegex(@"\A[A-Za-z0-9_-]{1,40}\.m?js:[0-9]{1,7}:[0-9]{1,7}\z")] private static partial Regex ArquivoLinhaColuna();
    [GeneratedRegex(@"\A[A-Za-z0-9_.-]{1,64}\z")] private static partial Regex NomeDeAcao();
    [GeneratedRegex(@"\A[A-Za-z0-9_`]{1,80}\z")] private static partial Regex NomeDeExcecao();

    static readonly object _trava = new();
    static readonly HashSet<string> _gravados = new(StringComparer.Ordinal);
    // por processo dividido: quando a queda de agora começou e quais cascas já a avisaram
    static readonly Dictionary<string, (long Quando, HashSet<int> Cascas)> _ultimaQueda = new(StringComparer.Ordinal);
    static int _pagina, _ponte, _quedas, _quedasGravadas;

    /// <summary>Erros de página desde a última leitura (e zera).</summary>
    internal static int LerPagina() => Interlocked.Exchange(ref _pagina, 0);
    /// <summary>Falhas da ponte desde a última leitura (e zera).</summary>
    internal static int LerPonte() => Interlocked.Exchange(ref _ponte, 0);
    /// <summary>Quedas de processo do WebView2 desde a última leitura (e zera).</summary>
    internal static int LerQuedas() => Interlocked.Exchange(ref _quedas, 0);

    static bool CodigoDaPagina(string c) => c is "sem_resposta" or "resposta_invalida" or "transporte_falhou" or "mensagem_grande_demais" or "dados_invalidos";
    static string Motivo(string m) => m is "demorou" or "sem_inicio" or "comando_desconhecido" or "requisicao_invalida" or "dado_recusado" ? m : "falhou";

    static string Superficie(string s) => s is "casca" or "barra" or "janela" ? s : "outra";
    static string Contexto(string? c) => c is "inesperado" or "promessa" or "tela" or "ouvinte" ? c : "outro";

    /// <summary>Um erro de JavaScript que a página relatou. O nome do erro (<paramref name="tipo"/>, que sai como <c>nome_erro</c>) fora da regra vira <c>outro</c>; <paramref name="onde"/> fora da regra não vai.</summary>
    public static void DaPagina(string superficie, string? tipo, string? onde, string? contexto)
    {
        try
        {
            Interlocked.Increment(ref _pagina);
            var o = new JsonObject
            {
                ["origem"] = "pagina",
                ["superficie"] = Superficie(superficie),
                ["nome_erro"] = tipo != null && (NomeDeErro().IsMatch(tipo) || CodigoDaPagina(tipo)) ? tipo : "outro", // "tipo" é o nome do evento (SessaoLocal.Evento o sobrescreve)
                ["contexto"] = Contexto(contexto),
            };
            if (onde != null && ArquivoLinhaColuna().IsMatch(onde)) o["onde"] = onde;
            Gravar(o);
        }
        catch { }
    }

    /// <summary>Um pedido da tela falhou (<c>falhou</c>), passou do prazo (<c>demorou</c>), foi recusado por defeito de contrato ou a página não se iniciou (<c>sem_inicio</c>). <paramref name="acao"/> é o tipo do pedido que a ponte conhece.</summary>
    public static void DaPonte(string superficie, string acao, string motivo, string? tipoExcecao = null)
    {
        try
        {
            Interlocked.Increment(ref _ponte);
            var o = new JsonObject
            {
                ["origem"] = "ponte",
                ["superficie"] = Superficie(superficie),
                ["acao"] = NomeDeAcao().IsMatch(acao) ? acao : "outra",
                ["motivo"] = Motivo(motivo),
            };
            if (tipoExcecao != null && NomeDeExcecao().IsMatch(tipoExcecao)) o["tipo_excecao"] = tipoExcecao;
            Gravar(o);
        }
        catch { }
    }

    /// <summary>
    /// Um processo do WebView2 caiu (<c>gpu</c>, <c>renderizador</c>, <c>renderizador_travado</c>, <c>navegador</c> ou <c>outro</c>). Cada queda grava um evento, até <see cref="TetoDeQuedas"/>.
    /// Queda de GPU, navegador ou outro chega a cada casca de pé: conta uma vez (a superfície é a primeira que avisou). A mesma casca (<paramref name="instancia"/>, que nunca vai no evento)
    /// avisando de novo é outra queda. Queda de renderizador conta por superfície.
    /// </summary>
    public static void DaQueda(string superficie, string processo, bool recarregou, int instancia)
    {
        try
        {
            if (processo is not ("gpu" or "renderizador" or "renderizador_travado" or "navegador")) processo = "outro";
            bool gravar;
            var emitir = UiSinais.Emitir;
            lock (_trava)
            {
                if (processo is "gpu" or "navegador" or "outro")
                {
                    long agora = Environment.TickCount64;
                    // Add devolve verdadeiro para uma casca que ainda não avisou desta queda: é o mesmo aviso, repetido em outra
                    if (_ultimaQueda.TryGetValue(processo, out var antes) && agora - antes.Quando < MesmaQueda.TotalMilliseconds && antes.Cascas.Add(instancia)) return;
                    _ultimaQueda[processo] = (agora, [instancia]);
                }
                Interlocked.Increment(ref _quedas);
                gravar = emitir != null && _quedasGravadas < TetoDeQuedas;
                if (gravar) _quedasGravadas++;
            }
            if (!gravar) return;
            var o = new JsonObject { ["origem"] = "processo", ["superficie"] = Superficie(superficie), ["processo"] = processo, ["recarregou"] = recarregou };
            ComTela(o);
            emitir!(Tipo, o);
        }
        catch { }
    }

    static void ComTela(JsonObject o)
    {
        var v = UiSinais.Atual;
        o["tela"] = v.Tela;
        if (v.Pagina.Length > 0) o["pagina"] = v.Pagina;
    }

    static void Gravar(JsonObject o)
    {
        var emitir = UiSinais.Emitir;
        if (emitir == null) return; // telemetria desligada ou ainda não ligou: não gasta o teto
        string chave = o.ToJsonString(); // sem a tela: o mesmo erro em outra tela é o mesmo erro
        lock (_trava)
        {
            if (_gravados.Count >= Teto || !_gravados.Add(chave)) return;
        }
        ComTela(o);
        emitir(Tipo, o);
    }

    /// <summary>Só testes: sessão nova.</summary>
    internal static void ReiniciarParaTeste()
    {
        lock (_trava) { _gravados.Clear(); _ultimaQueda.Clear(); _quedasGravadas = 0; }
        Interlocked.Exchange(ref _quedas, 0);
        Interlocked.Exchange(ref _pagina, 0);
        Interlocked.Exchange(ref _ponte, 0);
    }
}

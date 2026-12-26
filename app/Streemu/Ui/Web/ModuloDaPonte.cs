using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Streemu.Ui.Web;

/// <summary>Recusa que a pessoa lê: a ponte responde erro com este código e esta frase (motivo provável e próxima ação).</summary>
internal sealed class RecusaDaPonte(string codigo, string frase) : Exception(frase)
{
    public string Codigo { get; } = codigo;
    public string Frase { get; } = frase;
    /// <summary>A página mandou um campo que o <see cref="LeitorDeDados"/> não lê: defeito de contrato, conta na telemetria. As outras recusas são resposta normal.</summary>
    public bool DefeitoDeContrato { get; init; }
}

/// <summary>Uma ação registrada: síncrona (responde na hora) ou assíncrona (responde depois, dentro do prazo).</summary>
internal sealed record AcaoDoModulo(Func<LeitorDeDados, JsonObject?>? Sincrona, Func<LeitorDeDados, CancellationToken, Task<JsonObject?>>? Assincrona, TimeSpan Prazo);

/// <summary>
/// O que uma tela da casca expõe à página: <c>&lt;nome&gt;.obter</c> (o estado), <c>&lt;nome&gt;.&lt;ação&gt;</c> e o evento <c>&lt;nome&gt;.mudou</c>. A ponte só atende o que foi registrado (lista fechada),
/// então cada tela nova tem o seu módulo e ninguém precisa mexer na ponte. O estado e as ações rodam na thread da tela: nada de disco, rede nem WMI antes do primeiro <c>await</c>.
/// </summary>
internal sealed partial class ModuloDaPonte
{
    public static readonly TimeSpan PrazoPadrao = TimeSpan.FromSeconds(60);

    // o tipo do envelope tem teto de 64: nome (24) + ponto + ação (39)
    [GeneratedRegex(@"\A[a-z][a-z0-9]{1,23}\z")] private static partial Regex NomeDeModulo();
    [GeneratedRegex(@"\A(?=.{1,39}\z)[a-z][a-zA-Z0-9]*(\.[a-z][a-zA-Z0-9]*)*\z")] private static partial Regex NomeDeAcao();

    readonly Dictionary<string, AcaoDoModulo> _acoes = new(StringComparer.Ordinal);

    /// <param name="nome">Minúsculas e números; não pode ser o começo de um comando que já existe (<c>config</c>, <c>conta</c>, <c>sala</c>...).</param>
    /// <param name="estado">Monta o estado de agora, um objeto novo a cada chamada.</param>
    /// <param name="global">O <c>mudou</c> sai mesmo com a tela do módulo fora da vista (ex.: um selo).</param>
    public ModuloDaPonte(string nome, Func<JsonObject> estado, bool global = false)
    {
        if (!NomeDeModulo().IsMatch(nome)) throw new ArgumentException($"Nome de módulo inválido: '{nome}' (minúsculas e números, 2 a 24).", nameof(nome));
        if (Ponte.PrefixoReservado(nome)) throw new ArgumentException($"O módulo '{nome}' colide com comandos ou eventos que já existem.", nameof(nome));
        Nome = nome; Estado = estado; Global = global;
    }

    public string Nome { get; }
    public bool Global { get; }
    public Func<JsonObject> Estado { get; }
    public IReadOnlyDictionary<string, AcaoDoModulo> Acoes => _acoes;

    /// <summary>Um módulo sem tela só faz sentido se for global: as ações dele nunca valeriam e o <c>mudou</c> nunca sairia.</summary>
    public void ConferirRota(string? rota)
    {
        if (rota == null && !Global) throw new ArgumentException($"O módulo '{Nome}' não tem tela: diga a rota ou marque como global.", nameof(rota));
    }

    public ModuloDaPonte Acao(string nome, Func<LeitorDeDados, JsonObject?> fazer) => Registrar(nome, new AcaoDoModulo(fazer, null, PrazoPadrao));

    /// <summary>Começa na thread da tela e pode esperar rede ou disco. O token cancela quando o prazo passa ou a casca é descartada.</summary>
    public ModuloDaPonte AcaoAsync(string nome, Func<LeitorDeDados, CancellationToken, Task<JsonObject?>> fazer, TimeSpan? prazo = null) =>
        Registrar(nome, new AcaoDoModulo(null, fazer, prazo ?? PrazoPadrao));

    ModuloDaPonte Registrar(string nome, AcaoDoModulo acao)
    {
        if (!NomeDeAcao().IsMatch(nome)) throw new ArgumentException($"Nome de ação inválido: '{nome}'.", nameof(nome));
        if (nome is "obter" or "mudou") throw new ArgumentException($"'{nome}' já é do módulo '{Nome}' (estado e aviso).", nameof(nome));
        if (!_acoes.TryAdd(nome, acao)) throw new ArgumentException($"A ação '{Nome}.{nome}' foi registrada duas vezes.", nameof(nome));
        return this;
    }
}

/// <summary>Leitura estrita dos <c>dados</c> de um pedido: campo ausente ou fora do formato vira <see cref="RecusaDaPonte"/> (<c>requisicao_invalida</c>). Campo a mais é ignorado.</summary>
internal sealed class LeitorDeDados
{
    readonly JsonElement _dados;

    /// <param name="dados">O <c>dados</c> do envelope; <c>default</c> quando não veio. Precisa sobreviver ao documento (clone).</param>
    public LeitorDeDados(JsonElement dados) => _dados = dados;

    /// <summary>O <c>dados</c> cru, para quem tem formato aninhado e o valida por conta própria (<see cref="PalcoDaPonte.LerLayout"/>).</summary>
    public JsonElement Dados => _dados;

    public static RecusaDaPonte ForaDoFormato() => new(Ponte.Motivo.RequisicaoInvalida, "O pedido da tela veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.");

    /// <summary>A recusa do próprio leitor, que a telemetria conta; a resposta à página é a mesma de <see cref="ForaDoFormato"/>.</summary>
    static RecusaDaPonte CampoForaDoFormato() => new(Ponte.Motivo.RequisicaoInvalida, ForaDoFormato().Frase) { DefeitoDeContrato = true };

    bool Achar(string nome, out JsonElement valor)
    {
        valor = default;
        return _dados.ValueKind == JsonValueKind.Object && _dados.TryGetProperty(nome, out valor) && valor.ValueKind != JsonValueKind.Null;
    }

    JsonElement Exigir(string nome) => Achar(nome, out var v) ? v : throw CampoForaDoFormato();

    static string Ler(JsonElement v, int min, int max) =>
        v.ValueKind == JsonValueKind.String && v.GetString() is { } s && s.Length >= min && s.Length <= max ? s : throw CampoForaDoFormato();

    /// <summary>Texto obrigatório, de 1 a <paramref name="max"/> letras.</summary>
    public string Texto(string nome, int max) => Ler(Exigir(nome), 1, max);

    /// <summary>Texto que pode faltar (nulo) ou vir vazio.</summary>
    public string? TextoOpcional(string nome, int max) => Achar(nome, out var v) ? Ler(v, 0, max) : null;

    public int Inteiro(string nome, int min, int max)
    {
        var v = Exigir(nome);
        return v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) && n >= min && n <= max ? n : throw CampoForaDoFormato();
    }

    public bool Booleano(string nome) => Exigir(nome).ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw CampoForaDoFormato(),
    };

    /// <summary>Id de conta (<c>c-</c> e 12 caracteres), a mesma regra do resto da ponte.</summary>
    public string Id(string nome)
    {
        string s = Texto(nome, 64);
        return Ponte.IdDeConta().IsMatch(s) ? s : throw CampoForaDoFormato();
    }

    public string UmDe(string nome, params string[] valores)
    {
        string s = Texto(nome, 64);
        return valores.Contains(s, StringComparer.Ordinal) ? s : throw CampoForaDoFormato();
    }

    public IReadOnlyList<string> ListaDeTexto(string nome, int maxItens, int maxLetras)
    {
        var v = Exigir(nome);
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() > maxItens) throw CampoForaDoFormato();
        return v.EnumerateArray().Select(item => Ler(item, 1, maxLetras)).ToList();
    }
}

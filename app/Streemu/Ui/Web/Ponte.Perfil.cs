using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Streemu.Ui.Web;

/// <summary>
/// Uma insígnia como a página a vê: <see cref="Arte"/> é um PNG pequeno em <c>data:</c> (nulo = sem arte, a página mostra o ícone); <see cref="Nivel"/> é o nível da moldura alcançado nela (0 = ainda sem moldura);
/// <see cref="Moldura"/> é a moldura que a pessoa escolheu mostrar (0 = nenhuma; nulo = acompanha o nível). Nada de bilhete, endereço nem id do servidor.
/// </summary>
internal sealed record InsigniaParaAPagina(string Id, string Nome, string Raridade, string? Arte, int Nivel, int? Moldura);

/// <summary>Uma pessoa da sala ou do grupo para a lista e o cartão: <see cref="Nivel"/> é o nível da moldura que ela mostra e <see cref="NivelConta"/>, o da conta (<c>nc</c>); nulos = o servidor não disse.</summary>
internal sealed record PessoaParaAPagina(string Id, string Apelido, string? Avatar, string? Insignia, string? Cor, int? Nivel, int? NivelConta, bool Online, bool Eu = false);

/// <summary>O perfil da própria pessoa (<c>conta.visual.obter</c>). <see cref="Carregando"/>: a primeira leitura da conta ainda não voltou. <see cref="Nota"/>: a frase de um aviso (salvando, falha ao salvar) para a página mostrar.</summary>
internal sealed record PerfilProprioParaAPagina(
    bool ComConta, bool Carregando, string? Nota, bool NotaDeErro, PessoaParaAPagina Eu, double FracaoConta, IReadOnlyList<InsigniaParaAPagina> Insignias);

/// <summary>O fichário de uma pessoa (<c>perfil.fichario</c>): <see cref="Carregando"/> até a resposta do servidor chegar (aí vem o evento <c>perfil.mudou</c>); <see cref="Erro"/> é a frase do motivo.</summary>
internal sealed record FicharioParaAPagina(string Id, bool Carregando, string? Erro, IReadOnlyList<InsigniaParaAPagina> Insignias, string? EmUso, int? NivelConta);

/// <summary>O que a página quer mudar (<c>conta.visual.escolher</c>), já validado pela ponte quanto à forma. <see cref="TemInsignia"/>: o campo <c>insignia</c> veio (nulo dentro dele = "Nenhuma"). <see cref="TemMoldura"/>: veio <c>molduraDe</c> (e <see cref="Moldura"/> nulo = acompanhar o nível).</summary>
internal sealed record EscolhaDoPerfil(bool TemInsignia, string? Insignia, bool TemMoldura, string? MolduraDe, int? Moldura);

/// <summary>A resposta de uma escolha: o perfil como ficou (a escolha já vale na tela, o servidor confirma em seguida) ou a frase de por que não deu.</summary>
internal sealed record ResultadoDaEscolha(PerfilProprioParaAPagina? Perfil, string? Erro);

/// <summary>
/// De onde a ponte lê o Perfil e para onde manda as escolhas (F7): quem monta é a <c>MainForm</c> (<c>MainForm.PerfilWeb.cs</c>) sobre o <see cref="PerfilDaCasca"/>. Nada daqui bloqueia: a leitura do servidor
/// é de fundo e avisa a página por <c>perfil.mudou</c>. Chamado na thread da tela.
/// </summary>
internal sealed record FonteDePerfil(
    Func<PerfilProprioParaAPagina> Obter,
    Func<EscolhaDoPerfil, ResultadoDaEscolha> Escolher,
    Func<IReadOnlyList<PessoaParaAPagina>> Membros,
    Func<string, FicharioParaAPagina> Fichario);

internal sealed partial class Ponte
{
    /// <summary>O evento da F7. <c>perfil.mudou</c>: <c>{ quem: "eu" | "sala" | "fichario", id? }</c>; a página pergunta de novo o que corresponde (<c>conta.visual.obter</c>, <c>sala.membros</c>, <c>perfil.fichario</c>). PROPOSTA ao dono do Motor (spec 045 D7).</summary>
    public const string EventoPerfilMudou = "perfil.mudou";

    /// <summary>De onde o Perfil lê e para onde grava (F7). Nulo = a tela não está ligada e <c>conta.*</c>, <c>sala.membros</c>, <c>perfil.*</c> são comandos desconhecidos.</summary>
    internal FonteDePerfil? Perfil { get; init; }

    [GeneratedRegex(@"^[a-z0-9][a-z0-9._-]{0,47}$")] private static partial Regex IdDeInsignia();
    [GeneratedRegex(@"^c-[a-z0-9]{12}$")] private static partial Regex IdDeConta();

    /// <summary>Até quantas pessoas e insígnias a página recebe numa resposta (o grupo é de amigos; o teto só protege o teto de mensagem).</summary>
    const int TetoDePessoas = 100, TetoDeInsignias = 200;

    /// <summary>O evento <c>perfil.mudou</c>, ou nulo se a tela do Perfil não está ligada. <paramref name="id"/> só vale com <c>fichario</c> (id de conta).</summary>
    public string? EventoDePerfil(string quem, string? id = null)
    {
        if (Perfil == null || quem is not ("eu" or "sala" or "fichario")) return null;
        var dados = new JsonObject { ["quem"] = quem };
        if (id != null && IdDeConta().IsMatch(id)) dados["id"] = id;
        return Evento(EventoPerfilMudou, dados);
    }

    static JsonObject DaInsignia(InsigniaParaAPagina i) => new()
    {
        ["id"] = i.Id, ["nome"] = i.Nome, ["raridade"] = i.Raridade, ["arte"] = i.Arte,
        ["nivel"] = Math.Clamp(i.Nivel, 0, 99), ["moldura"] = i.Moldura is { } m ? Math.Clamp(m, 0, 99) : null,
    };

    static JsonObject DaPessoa(PessoaParaAPagina p) => new()
    {
        ["id"] = p.Id, ["apelido"] = p.Apelido, ["avatar"] = p.Avatar, ["insignia"] = p.Insignia, ["cor"] = p.Cor,
        ["nivel"] = p.Nivel is { } n ? Math.Clamp(n, 0, 99) : null, ["nivelConta"] = p.NivelConta is { } c ? Math.Clamp(c, 0, 9999) : null,
        ["online"] = p.Online, ["eu"] = p.Eu,
    };

    /// <summary>Até onde a resposta do Perfil pode crescer (o teto da mensagem é 1 MiB; sobra margem para o envelope). Acima disso as artes e os avatares ficam de fora, do último para o primeiro.</summary>
    internal const int TetoDaResposta = 900_000;

    /// <summary>Se o JSON passa do teto, tira (deixa nulo) a <c>arte</c> e o <c>avatar</c> dos <paramref name="candidatos"/>, na ordem dada, até caber; a página mostra o ícone ou a inicial. Registra no log, sem nome nem conteúdo.</summary>
    void CabeNaMensagem(JsonObject saida, IEnumerable<JsonObject> candidatos)
    {
        long tamanho = saida.ToJsonString().Length;
        if (tamanho <= TetoDaResposta) return;
        int tirados = 0;
        foreach (var c in candidatos)
        {
            foreach (var campo in new[] { "arte", "avatar" })
                if (c[campo] is JsonValue v && v.TryGetValue<string>(out var texto) && texto is { Length: > 0 }) { tamanho -= texto.Length; c[campo] = null; tirados++; }
            if (tamanho <= TetoDaResposta) break;
        }
        _log($"Interface web: a resposta do Perfil passava do teto; {tirados} imagem(ns) ficaram de fora.");
    }

    static JsonArray DasInsignias(IEnumerable<InsigniaParaAPagina> lista) => new(lista.Take(TetoDeInsignias).Select(i => (JsonNode)DaInsignia(i)).ToArray());

    static JsonObject DoPerfilProprio(PerfilProprioParaAPagina p)
    {
        var saida = new JsonObject
        {
            ["comConta"] = p.ComConta, ["carregando"] = p.Carregando, ["eu"] = DaPessoa(p.Eu),
            ["fracaoConta"] = Math.Clamp(double.IsFinite(p.FracaoConta) ? p.FracaoConta : 0, 0, 1),
            ["total"] = p.Insignias.Count, ["insignias"] = DasInsignias(p.Insignias),
        };
        if (p.Nota is { Length: > 0 and <= 200 } nota) { saida["nota"] = nota; saida["notaDeErro"] = p.NotaDeErro; }
        return saida;
    }

    JsonObject DoPerfilProprioCabendo(PerfilProprioParaAPagina p)
    {
        var saida = DoPerfilProprio(p);
        CabeNaMensagem(saida, ((JsonArray)saida["insignias"]!).OfType<JsonObject>().Reverse().Append((JsonObject)saida["eu"]!));
        return saida;
    }

    /// <summary>CONTRATO 3.9, <c>conta.visual.obter</c>: <c>{}</c> → <c>{ comConta, carregando, eu, fracaoConta, total, insignias, nota?, notaDeErro? }</c>. Responde na hora com o que o app já sabe; se a leitura da conta ainda não voltou, <c>carregando</c> é verdadeiro e o <c>perfil.mudou</c> avisa quando chegar.</summary>
    string VisualObter(string id) => Ok(id, DoPerfilProprioCabendo(Perfil!.Obter()));

    /// <summary>
    /// PROPOSTA (F7), <c>conta.visual.escolher</c>: <c>{ insignia?, moldura?, molduraDe? }</c> → o mesmo de <c>conta.visual.obter</c>. <c>insignia</c> é o id da insígnia a usar ou <c>null</c> para "Nenhuma"; <c>molduraDe</c> é a insígnia
    /// e <c>moldura</c>, o nível (0 a 17; 0 = sem moldura; <c>null</c> = acompanhar o nível). Pelo menos um dos dois; <c>moldura</c> sem <c>molduraDe</c>, id fora do formato ou nível fora de 0 a 17 é <c>requisicao_invalida</c>.
    /// Só com as Configurações à vista na casca (a mesma regra do <c>diag.definirModo</c>). Insígnia que a conta não tem: <c>valor_invalido</c> (nada muda). O servidor confirma depois; se recusar, o <c>perfil.mudou</c> traz o perfil de volta com a nota.
    /// </summary>
    string VisualEscolher(string id, JsonElement dados)
    {
        const string Frase = "O pedido de escolher a insígnia ou a moldura veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.";
        if (dados.ValueKind != JsonValueKind.Object) return Recusar(id, Motivo.RequisicaoInvalida, Frase);
        bool temInsignia = dados.TryGetProperty("insignia", out var ins), temMolduraDe = dados.TryGetProperty("molduraDe", out var de), temMoldura = dados.TryGetProperty("moldura", out var mol);
        string? insignia = null, molduraDe = null;
        int? moldura = null;
        if (temInsignia && ins.ValueKind != JsonValueKind.Null)
        {
            if (ins.ValueKind != JsonValueKind.String || ins.GetString() is not { } s || !IdDeInsignia().IsMatch(s)) return Recusar(id, Motivo.RequisicaoInvalida, Frase);
            insignia = s;
        }
        if (temMolduraDe)
        {
            if (!temMoldura) return Recusar(id, Motivo.RequisicaoInvalida, Frase); // o servidor exige a chave moldura sempre que há moldura_de (null = acompanhar)
            if (de.ValueKind != JsonValueKind.String || de.GetString() is not { } s || !IdDeInsignia().IsMatch(s)) return Recusar(id, Motivo.RequisicaoInvalida, Frase);
            molduraDe = s;
            if (temMoldura && mol.ValueKind != JsonValueKind.Null)
            {
                if (mol.ValueKind != JsonValueKind.Number || !mol.TryGetInt32(out int n) || n is < 0 or > ArteParaAPagina.NivelMaximoDaMoldura) return Recusar(id, Motivo.RequisicaoInvalida, Frase);
                moldura = n;
            }
        }
        else if (temMoldura) return Recusar(id, Motivo.RequisicaoInvalida, Frase); // moldura sem dizer de qual insígnia
        if (!temInsignia && !temMolduraDe) return Recusar(id, Motivo.RequisicaoInvalida, Frase);
        if (TelaAtual?.Invoke() != "configuracoes")
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido de escolher a insígnia veio com as Configurações fora da vista. Reabra o Streemu; se continuar, avise o grupo.", contar: false);
        var r = Perfil!.Escolher(new EscolhaDoPerfil(temInsignia, insignia, temMolduraDe, molduraDe, moldura));
        if (r.Perfil == null) return Recusar(id, Motivo.ValorInvalido, r.Erro ?? "Essa insígnia ou moldura não está na sua conta. Escolha outra.", contar: false);
        return Ok(id, DoPerfilProprioCabendo(r.Perfil));
    }

    /// <summary>CONTRATO 3.9, <c>sala.membros</c>: <c>{}</c> → <c>{ membros: [{ id, apelido, avatar, insignia, cor, nivel, nivelConta, online, eu }] }</c>: a própria pessoa primeiro, depois quem está online e quem está offline, em ordem de nome. Sem sala, lista vazia.</summary>
    string SalaMembros(string id)
    {
        var saida = new JsonObject { ["membros"] = new JsonArray(Perfil!.Membros().Take(TetoDePessoas).Select(p => (JsonNode)DaPessoa(p)).ToArray()) };
        CabeNaMensagem(saida, ((JsonArray)saida["membros"]!).OfType<JsonObject>().Reverse());
        return Ok(id, saida);
    }

    /// <summary>
    /// PROPOSTA (F7), <c>perfil.fichario</c>: <c>{ id }</c> → <c>{ id, carregando, erro?, insignias, emUso, nivelConta? }</c>. <c>id</c> é o de uma pessoa da sala (formato de conta, <c>c-</c> e 12 letras minúsculas ou números); outro formato é <c>requisicao_invalida</c>.
    /// O fichário alheio vem do servidor: a primeira resposta pode vir com <c>carregando</c> e o <c>perfil.mudou</c> (<c>quem: "fichario"</c>) avisa quando chegar. Cada insígnia leva o nível da moldura (<c>nivel</c>); nunca XP nem data.
    /// </summary>
    string PerfilFichario(string id, JsonElement dados)
    {
        if (dados.ValueKind != JsonValueKind.Object || !dados.TryGetProperty("id", out var j) || j.ValueKind != JsonValueKind.String || j.GetString() is not { } alvo || !IdDeConta().IsMatch(alvo))
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido do fichário veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.");
        var f = Perfil!.Fichario(alvo);
        var saida = new JsonObject
        {
            ["id"] = alvo, ["carregando"] = f.Carregando, ["insignias"] = DasInsignias(f.Insignias),
            ["emUso"] = f.EmUso is { } e && IdDeInsignia().IsMatch(e) ? e : null,
            ["nivelConta"] = f.NivelConta is { } n ? Math.Clamp(n, 0, 9999) : null,
        };
        if (f.Erro is { Length: > 0 and <= 200 } erro) saida["erro"] = erro;
        CabeNaMensagem(saida, ((JsonArray)saida["insignias"]!).OfType<JsonObject>().Reverse());
        return Ok(id, saida);
    }

    /// <summary>
    /// PROPOSTA (F7), <c>perfil.molduras</c>: <c>{}</c> → <c>{ molduras: { "1": "data:image/png;base64,...", ... "17": ... } }</c>: as 17 molduras (quadrado de 72 px, a arte da insígnia ocupa 28/36 dele). Imutáveis: a página as pede uma vez.
    /// </summary>
    string PerfilMolduras(string id)
    {
        var molduras = new JsonObject();
        for (int n = 1; n <= ArteParaAPagina.NivelMaximoDaMoldura; n++)
            if (ArteParaAPagina.DaMoldura(n) is { } png) molduras[n.ToString(System.Globalization.CultureInfo.InvariantCulture)] = png;
        return Ok(id, new JsonObject { ["molduras"] = molduras });
    }
}

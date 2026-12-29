using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Streemu.Net;
using Streemu.Ui.Insignias;

namespace Streemu.Ui.Web;

/// <summary>
/// Uma insígnia como a página a vê: <see cref="Arte"/> é um PNG pequeno em <c>data:</c> (nulo = sem arte, a página mostra o ícone); <see cref="Nivel"/> é o nível da moldura alcançado nela (0 = ainda sem moldura);
/// <see cref="Moldura"/> é a moldura que a pessoa escolheu mostrar (0 = nenhuma; nulo = acompanha o nível). Nada de bilhete, endereço nem id do servidor.
/// </summary>
internal sealed record InsigniaParaAPagina(string Id, string Nome, string Raridade, string? Arte, int Nivel, int? Moldura,
    bool Propria = false, int? Copias = null, DateTimeOffset? Desde = null, string? Dica = null, IReadOnlyList<string>? Camadas = null, bool Solo = false);

/// <summary>Uma insígnia do catálogo que a pessoa ainda não tem e que não é secreta (fichário web): sem arte. <see cref="Raridade"/> no formato de <see cref="InsigniaParaAPagina"/>. <see cref="Nome"/> e <see cref="Raridade"/> nulos = insígnia especial: não entrega nada dela (a ponte troca o id por um opaco, <c>especial-N</c>).</summary>
internal sealed record InsigniaQueFalta(string Id, string? Nome, string? Raridade, string? Dica);

/// <summary>Uma pessoa da sala ou do grupo para a lista e o cartão: <see cref="Nivel"/> é o nível da moldura que ela mostra e <see cref="NivelConta"/>, o da conta (<c>nc</c>); nulos = o servidor não disse.</summary>
internal sealed record PessoaParaAPagina(string Id, string Apelido, string? Avatar, string? Insignia, string? Cor, int? Nivel, int? NivelConta, bool Online, bool Eu = false, bool AoVivo = false, bool Assistindo = false, string? InsigniaNome = null, string? InsigniaArte = null, EstiloDoNome? Estilo = null);

/// <summary>Uma insígnia nova (recebida e ainda não virada) para a revelação no fichário (spec 054). <see cref="Origem"/>: <c>nivel</c> (carta de nível) ou <c>sorteio</c>; o servidor não diz, o app deriva pelo id. <see cref="Detalhe"/> (fatia 3): nome, raridade, arte e camadas da carta, para o fichário saber qual bolso ela ocupa; <see cref="Revelacao"/>: o item da revelação de sempre (spec 042, 14) para a página dela (<c>motor/revelacao.html</c>, num iframe do fichário) virar a carta; nulo = a carta não tem insígnia interativa (a página monta uma frente simples com a <c>arte</c>). Só das novas da própria conta, que são as únicas que chegam aqui.</summary>
internal sealed record NovaParaAPagina(string Id, string Origem, InsigniaParaAPagina? Detalhe = null, ItemDaRevelacao? Revelacao = null);

/// <summary>A resposta de <c>conta.insignia.vista</c>: o que ainda é novo depois da marcação, ou a frase de por que não deu.</summary>
internal sealed record ResultadoDasVistas(IReadOnlyList<NovaParaAPagina>? Novas, string? Erro);

/// <summary>O perfil da própria pessoa (<c>conta.visual.obter</c>). <see cref="Carregando"/>: a primeira leitura da conta ainda não voltou. <see cref="Nota"/>: a frase de um aviso (salvando, falha ao salvar) para a página mostrar.</summary>
internal sealed record PerfilProprioParaAPagina(
    bool ComConta, bool Carregando, string? Nota, bool NotaDeErro, PessoaParaAPagina Eu, double FracaoConta, IReadOnlyList<InsigniaParaAPagina> Insignias, ProgressoDeNivel? Xp = null, IReadOnlyList<string>? Destaque = null, VisualDoFichario? Visual = null, IReadOnlyList<NovaParaAPagina>? Novas = null, AtelieDaConta? Atelie = null);

/// <summary>O fichário de uma pessoa (<c>perfil.fichario</c>): <see cref="Carregando"/> até a resposta do servidor chegar (aí vem o evento <c>perfil.mudou</c>); <see cref="Erro"/> é a frase do motivo.</summary>
internal sealed record FicharioParaAPagina(string Id, bool Carregando, string? Erro, IReadOnlyList<InsigniaParaAPagina> Insignias, string? EmUso, int? NivelConta,
    bool Eu = false, IReadOnlyList<string>? Ordem = null, IReadOnlyList<InsigniaQueFalta>? Faltando = null, IReadOnlyList<string>? Destaque = null, VisualDoFichario? Visual = null, IReadOnlyList<NovaParaAPagina>? Novas = null,
    AtelieDaConta? Atelie = null, IReadOnlyDictionary<string, int>? Acabamentos = null);

/// <summary>A resposta de <c>fichario.ordem</c>: o fichário próprio como ficou, ou a frase de por que não deu.</summary>
internal sealed record ResultadoDaOrdem(FicharioParaAPagina? Fichario, string? Erro);

/// <summary>O que a página quer mudar (<c>conta.visual.escolher</c>), já validado pela ponte quanto à forma. <see cref="TemInsignia"/>: o campo <c>insignia</c> veio (nulo dentro dele = "Nenhuma"). <see cref="TemMoldura"/>: veio <c>molduraDe</c> (e <see cref="Moldura"/> nulo = acompanhar o nível).</summary>
internal sealed record EscolhaDoPerfil(bool TemInsignia, string? Insignia, bool TemMoldura, string? MolduraDe, int? Moldura);

/// <summary>A resposta de uma escolha: o perfil como ficou (a escolha já vale na tela, o servidor confirma em seguida) ou a frase de por que não deu.</summary>
internal sealed record ResultadoDaEscolha(PerfilProprioParaAPagina? Perfil, string? Erro);

/// <summary>Um <c>atelie.acao</c> da página (spec 057), com a forma já conferida pela ponte: <see cref="Acao"/> é <c>costurar</c>, <c>reforcar</c>, <c>acabamento</c>, <c>nome</c> ou <c>vistos</c>, e só os campos dela vêm preenchidos.</summary>
internal sealed record PedidoDoAtelie(string Acao, string? Item = null, string? Insignia = null, int? Valor = null, string? Fonte = null, string? Efeito = null, string? Placa = null, IReadOnlyList<string>? Itens = null);

/// <summary>A resposta de uma ação do Ateliê: o Ateliê como ficou, ou a frase de por que não deu (a do servidor, quando ele a deu).</summary>
internal sealed record ResultadoDoAtelie(AtelieDaConta? Atelie, string? Erro);

/// <summary>
/// De onde a ponte lê o Perfil e para onde manda as escolhas (F7): quem monta é a <c>MainForm</c> (<c>MainForm.PerfilWeb.cs</c>) sobre o <see cref="PerfilDaCasca"/>. Nada daqui bloqueia: a leitura do servidor
/// é de fundo e avisa a página por <c>perfil.mudou</c>. Chamado na thread da tela.
/// </summary>
internal sealed record FonteDePerfil(
    Func<PerfilProprioParaAPagina> Obter,
    Func<EscolhaDoPerfil, ResultadoDaEscolha> Escolher,
    Func<IReadOnlyList<PessoaParaAPagina>> Membros,
    Func<string, FicharioParaAPagina> Fichario,
    Func<IReadOnlyList<string>, ResultadoDaOrdem>? Ordenar = null,
    Func<string, string?, JsonObject?>? Carta = null,
    Func<IReadOnlyList<string>, ResultadoDaOrdem>? Destacar = null,
    Func<bool>? ModoLeve = null,
    Func<bool>? Som = null,
    Func<VisualDoFichario?, ResultadoDaOrdem>? DefinirVisual = null,
    Func<IReadOnlyList<string>, ResultadoDasVistas>? MarcarVistas = null,
    Func<IReadOnlyList<string>>? DicasVistas = null,
    Action<IReadOnlyList<string>>? MarcarDicas = null, Func<bool>? Transmitindo = null, Func<bool>? Foco = null,
    Func<PedidoDoAtelie, Task<ResultadoDoAtelie>>? FazerNoAtelie = null,
    Action<string>? Responder = null); // a resposta que só fica pronta depois do servidor (o Ateliê): a janela a entrega à mesma página que pediu

internal sealed partial class Ponte
{
    /// <summary>O evento da F7. <c>perfil.mudou</c>: <c>{ quem: "eu" | "sala" | "fichario" | "novas", id? }</c> (<c>novas</c>, spec 054: o conjunto de insígnias novas mudou; a página pergunta <c>conta.visual.obter</c>) ou <c>{ quem: "leve", leve, som? }</c> (o modo leve ou o som do app mudou: o fichário e a carta em ênfase o seguem); a página pergunta de novo o que corresponde (<c>conta.visual.obter</c>, <c>sala.membros</c>, <c>perfil.fichario</c>). PROPOSTA ao dono do Motor (spec 045 D7).</summary>
    public const string EventoPerfilMudou = "perfil.mudou";

    /// <summary>De onde o Perfil lê e para onde grava (F7). Nulo = a tela não está ligada e <c>conta.*</c>, <c>sala.membros</c>, <c>perfil.*</c> são comandos desconhecidos.</summary>
    internal FonteDePerfil? Perfil { get; init; }

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9._-]{0,47}\z")] private static partial Regex IdDeInsignia();
    [GeneratedRegex(@"\Ac-[a-z0-9]{12}\z")] internal static partial Regex IdDeConta();
    [GeneratedRegex(@"\A[a-z0-9][a-z0-9._-]{0,63}\z")] private static partial Regex ArquivoDeCamada();

    /// <summary>Até quantas pessoas e insígnias a página recebe numa resposta (o grupo é de amigos; o teto só protege o teto de mensagem).</summary>
    const int TetoDePessoas = 100, TetoDeInsignias = 200;

    /// <summary>O evento <c>perfil.mudou</c>, ou nulo se a tela do Perfil não está ligada. <paramref name="id"/> só vale com <c>fichario</c> (id de conta).</summary>
    public string? EventoDePerfil(string quem, string? id = null, bool? leve = null, bool? som = null, bool? transmitindo = null, bool? foco = null)
    {
        if (Perfil == null || quem is not ("eu" or "sala" or "fichario" or "leve" or "novas")) return null;
        if (quem == "leve" && leve == null) return null;
        var dados = new JsonObject { ["quem"] = quem };
        if (quem == "leve") { dados["leve"] = leve; if (som != null) dados["som"] = som; if (transmitindo != null) dados["transmitindo"] = transmitindo; if (foco != null) dados["foco"] = foco; }
        if (id != null && IdDeConta().IsMatch(id)) dados["id"] = id;
        return Evento(EventoPerfilMudou, dados);
    }

    /// <summary>Teto de camadas da carta mandadas ao fichário web. A Mumu Maga tem 9 (e o corte em 8 tirava as pétalas da frente); 12 deixa folga para a próxima carta sem deixar a página assar uma pilha sem fim.</summary>
    internal const int MaxCamadasDaCarta = 12;

    static JsonObject DaInsignia(InsigniaParaAPagina i)
    {
        var o = new JsonObject
        {
            ["id"] = i.Id, ["nome"] = i.Nome, ["raridade"] = i.Raridade, ["arte"] = i.Arte,
            ["nivel"] = Math.Clamp(i.Nivel, 0, 99), ["moldura"] = i.Moldura is { } m ? Math.Clamp(m, 0, 99) : null,
        };
        // fichário web: cópias e data só da própria pessoa (o fichário alheio nunca os leva); a dica é do catálogo
        if (i.Propria)
        {
            if (i.Copias is { } c) o["copias"] = Math.Clamp(c, 0, 99999);
            o["desde"] = i.Desde is { } d ? d.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture) : null;
        }
        if (i.Dica is { Length: > 0 and <= 200 } dica) o["dica"] = dica;
        // fichário de cartas: os nomes dos arquivos das camadas (a página os pede em /insignia/<id>/<arquivo>, servidos da memória); só nomes de arquivo comuns, no máximo <see cref="MaxCamadasDaCarta"/>
        if (i.Camadas is { Count: > 0 } camadas)
            o["carta"] = new JsonObject { ["camadas"] = new JsonArray(camadas.Where(c => ArquivoDeCamada().IsMatch(c)).Take(MaxCamadasDaCarta).Select(c => (JsonNode)JsonValue.Create(c)!).ToArray()), ["solo"] = i.Solo };
        return o;
    }

    static JsonObject DaPessoa(PessoaParaAPagina p)
    {
        var o = new JsonObject
        {
            ["id"] = p.Id, ["apelido"] = p.Apelido, ["avatar"] = p.Avatar, ["insignia"] = p.Insignia, ["cor"] = p.Cor,
            ["nivel"] = p.Nivel is { } n ? Math.Clamp(n, 0, 99) : null, ["nivelConta"] = p.NivelConta is { } c ? Math.Clamp(c, 0, 9999) : null,
            ["online"] = p.Online, ["eu"] = p.Eu, ["aoVivo"] = p.AoVivo, ["assistindo"] = p.Assistindo,
        };
        if (p.Estilo is { } estilo) o["estilo"] = DoEstilo(estilo);
        // aditivo (barra lateral): o nome da insígnia equipada, para a linha do amigo mostrá-la; a arte vai uma vez por id no mapa `insigniaArtes` de sala.membros; ausente sem insígnia
        if (p.InsigniaNome is { Length: > 0 } nome) o["insigniaNome"] = nome.Length <= 60 ? nome : nome[..60];
        return o;
    }

    /// <summary>Até onde a resposta do Perfil pode crescer (o teto da mensagem é 1 MiB; sobra margem para o envelope). Acima disso as artes e os avatares ficam de fora, do último para o primeiro (em <c>sala.membros</c>, o mapa de artes das insígnias sai primeiro).</summary>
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

    /// <summary>As insígnias novas (spec 054): só ids de formato válido e a origem da lista fechada.</summary>
    static JsonArray DasNovas(IEnumerable<NovaParaAPagina> novas) => new(novas.Where(n => IdDeInsignia().IsMatch(n.Id)).Take(TetoDeInsignias)
        .Select((n, k) => DaNova(n, k < DetalhesDasNovas)).ToArray());

    /// <summary>Quantas novas levam o detalhe (arte em <c>data:</c>): as demais ficam só com o aviso, para a resposta não crescer sem limite.</summary>
    internal const int DetalhesDasNovas = PerfilDaCasca.DetalhesDasNovas;

    static JsonNode DaNova(NovaParaAPagina n, bool comDetalhe)
    {
        var o = new JsonObject { ["id"] = n.Id, ["origem"] = n.Origem == "nivel" ? "nivel" : "sorteio" };
        if (comDetalhe && n.Detalhe is { } d)
        {
            // o mesmo desenho de uma insígnia da lista (nome, raridade, arte, nível e camadas); cópias, data e dica não fazem parte da revelação
            var i = DaInsignia(d with { Propria = false, Dica = null });
            foreach (var chave in new[] { "nome", "raridade", "arte", "nivel", "carta" })
                if (i[chave] is { } v) { i.Remove(chave); o[chave] = v; }
        }
        if (comDetalhe && n.Revelacao is { Manifesto: { } manifesto } r)
            o["revelacao"] = new JsonObject { ["frase"] = r.Frase, ["base"] = r.Base, ["manifest"] = manifesto.DeepClone() };
        return o;
    }

    static JsonObject DoPerfilProprio(PerfilProprioParaAPagina p)
    {
        var saida = new JsonObject
        {
            ["comConta"] = p.ComConta, ["carregando"] = p.Carregando, ["eu"] = DaPessoa(p.Eu),
            ["fracaoConta"] = Math.Clamp(double.IsFinite(p.FracaoConta) ? p.FracaoConta : 0, 0, 1),
            ["total"] = p.Insignias.Count, ["insignias"] = DasInsignias(p.Insignias),
        };
        if (p.Nota is { Length: > 0 and <= 200 } nota) { saida["nota"] = nota; saida["notaDeErro"] = p.NotaDeErro; }
        // o destaque próprio (spec 042, 7.8): ids na ordem escolhida; sem a chave = sem escolha. O cartão e a barra leem daqui sem pedir o fichário inteiro
        if (p.Destaque is { Count: > 0 } destaque) saida["destaque"] = new JsonArray(destaque.Where(d => IdDeInsignia().IsMatch(d)).Take(PerfilDaCasca.DestaqueMax).Select(d => (JsonNode)JsonValue.Create(d)!).ToArray());
        // o fichário personalizado próprio (spec 042, 7.9): `visual`, só com o que a pessoa escolheu; o fichário e as Configurações leem daqui
        if (p.Visual is { Vazio: false } visual) saida["visual"] = DoVisualDoFichario(visual);
        if (p.Novas is { Count: > 0 } novas) saida["novas"] = DasNovas(novas);
        if (p.Atelie is { } atelie) saida["atelie"] = DoAtelie(atelie);
        // XP em números: só da própria pessoa (e só com a chave ligada: quem monta o perfil já decidiu); amigo nunca recebe, só o nível
        if (p.Xp is { } xp) saida["xp"] = new JsonObject
        {
            ["nivel"] = Math.Clamp(xp.Nivel, 0, 9999), ["atual"] = Math.Clamp(xp.Atual, 0, 99999), ["proximo"] = Math.Clamp(xp.Proximo, 1, 99999), ["total"] = Math.Clamp(xp.Total, 0, 99999999),
            ["fracao"] = Math.Round(xp.Fracao, 4), ["texto"] = xp.Texto,
        };
        return saida;
    }

    JsonObject DoPerfilProprioCabendo(PerfilProprioParaAPagina p)
    {
        var saida = DoPerfilProprio(p);
        CabeNaMensagem(saida, ((JsonArray)saida["insignias"]!).OfType<JsonObject>().Reverse().Append((JsonObject)saida["eu"]!));
        return saida;
    }

    /// <summary>CONTRATO 3.9, <c>conta.visual.obter</c>: <c>{}</c> → <c>{ comConta, carregando, eu, fracaoConta, total, insignias, nota?, notaDeErro?, xp?, destaque?, leve?, som? }</c>. <c>leve</c> e <c>som</c> (quando a fonte os dá): o modo leve do app e se ele deixa tocar som. <c>destaque</c> (ids, até 3) só vem se a pessoa escolheu. <c>xp</c> (<c>{ nivel, atual, proximo, total, fracao, texto }</c>, minutos) só vem para a própria pessoa liberada nas insígnias da 0.7.0 e com o servidor novo. Responde na hora com o que o app já sabe; se a leitura da conta ainda não voltou, <c>carregando</c> é verdadeiro e o <c>perfil.mudou</c> avisa quando chegar.</summary>
    string VisualObter(string id)
    {
        var saida = DoPerfilProprioCabendo(Perfil!.Obter());
        AcrescentarModo(saida); // o modo leve e o som já na primeira leitura: a tela do fichário desenha a abertura no modo certo (a 1ª carta e o som dela), sem esperar o aviso de 2 s
        return Ok(id, saida);
    }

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
        if (!PodeEscolherNoPerfil)
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido de escolher a insígnia veio com as Configurações e o fichário fora da vista. Reabra o Streemu; se continuar, avise o grupo.", contar: false);
        var r = Perfil!.Escolher(new EscolhaDoPerfil(temInsignia, insignia, temMolduraDe, molduraDe, moldura));
        if (r.Perfil == null) return Recusar(id, Motivo.ValorInvalido, r.Erro ?? "Essa insígnia ou moldura não está na sua conta. Escolha outra.", contar: false);
        return Ok(id, DoPerfilProprioCabendo(r.Perfil));
    }

    /// <summary>
    /// De onde a pessoa pode MUDAR o próprio perfil (<c>conta.visual.escolher</c>, <c>conta.destaque.definir</c>): as Configurações e o fichário da casca ou a barra lateral (o miniperfil dela). A barra é a segunda WebView2,
    /// criada sem <see cref="TelaAtual"/> e com a fonte da barra (<see cref="Barra"/>): é só ela que cai no terceiro caso. A casca que não é nenhuma dessas telas (ou a barra com a casca fora da vista) continua recusada.
    /// </summary>
    bool PodeEscolherNoPerfil => TelaAtual == null ? Barra != null : TelaAtual() is "configuracoes" or "fichario";

    /// <summary>
    /// Spec 042, 7.8 (PROPOSTA), <c>conta.destaque.definir</c>: <c>{ insignias: string[] }</c> → o mesmo de <c>perfil.fichario</c> da própria pessoa, já com o destaque novo (<c>destaque</c>). Até 3 ids de insígnia, sem repetir, na ordem;
    /// lista vazia limpa (a página volta a mostrar as 3 de maior nível). Fora do formato, mais de 3 ou repetido é <c>requisicao_invalida</c>; insígnia que a conta não tem, <c>valor_invalido</c> (nada muda). O servidor confirma depois;
    /// se recusar, o <c>perfil.mudou</c> traz o perfil de volta com a nota. Mesma regra de tela do <c>conta.visual.escolher</c> (<see cref="PodeEscolherNoPerfil"/>).
    /// </summary>
    string DestaqueDefinir(string id, JsonElement dados)
    {
        const string Frase = "O pedido de escolher o destaque veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.";
        if (dados.ValueKind != JsonValueKind.Object || !dados.TryGetProperty("insignias", out var lista) || lista.ValueKind != JsonValueKind.Array || lista.GetArrayLength() > PerfilDaCasca.DestaqueMax)
            return Recusar(id, Motivo.RequisicaoInvalida, Frase);
        var ids = new List<string>();
        var vistos = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in lista.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } s || !IdDeInsignia().IsMatch(s) || !vistos.Add(s)) return Recusar(id, Motivo.RequisicaoInvalida, Frase);
            ids.Add(s);
        }
        if (Perfil!.Destacar == null) return Recusar(id, Motivo.ComandoDesconhecido, "O app não conhece esse pedido da tela. Atualize o Streemu; se continuar, avise o grupo.");
        if (!PodeEscolherNoPerfil)
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido de escolher o destaque veio com as Configurações e o fichário fora da vista. Reabra o Streemu; se continuar, avise o grupo.", contar: false);
        var r = Perfil.Destacar(ids);
        if (r.Fichario == null) return Recusar(id, Motivo.ValorInvalido, r.Erro ?? "Essa insígnia não está na sua conta. Escolha outra.", contar: false);
        return Ok(id, DoFichario(r.Fichario));
    }

    /// <summary>CONTRATO 3.9, <c>sala.membros</c>: <c>{}</c> → <c>{ membros: [{ id, apelido, avatar, insignia, cor, nivel, nivelConta, online, eu }] }</c>: a própria pessoa primeiro, depois quem está online e quem está offline, em ordem de nome. Sem sala, lista vazia.</summary>
    string SalaMembros(string id)
    {
        var pessoas = Perfil!.Membros().Take(TetoDePessoas).ToList();
        var saida = new JsonObject { ["membros"] = new JsonArray(pessoas.Select(p => (JsonNode)DaPessoa(p)).ToArray()) };
        // aditivo (barra): a arte pequena de cada insígnia equipada, uma vez por id (várias pessoas usam a mesma); só `data:` e só de quem tem nome (o catálogo conhece)
        var artes = new JsonObject();
        foreach (var p in pessoas)
            if (p.Insignia is { } ins && p.InsigniaNome is { Length: > 0 } && p.InsigniaArte is { Length: > 0 } arte && !artes.ContainsKey(ins) && IdDeInsignia().IsMatch(ins)) artes[ins] = arte;
        if (artes.Count > 0) saida["insigniaArtes"] = artes;
        // passou do teto: o mapa de artes sai primeiro (a barra mostra a linha sem o selo), depois os avatares
        if (artes.Count > 0 && saida.ToJsonString().Length > TetoDaResposta) { saida.Remove("insigniaArtes"); _log("Interface web: a resposta do Perfil passava do teto; o mapa de artes das insígnias ficou de fora."); }
        CabeNaMensagem(saida, ((JsonArray)saida["membros"]!).OfType<JsonObject>().Reverse());
        return Ok(id, saida);
    }

    /// <summary>
    /// PROPOSTA (F7), <c>perfil.fichario</c>: <c>{ id }</c> → <c>{ id, carregando, erro?, insignias, emUso, nivelConta?, leve?, som? }</c>. <c>id</c> é o de uma pessoa da sala (formato de conta, <c>c-</c> e 12 letras minúsculas ou números); outro formato é <c>requisicao_invalida</c>.
    /// O fichário alheio vem do servidor: a primeira resposta pode vir com <c>carregando</c> e o <c>perfil.mudou</c> (<c>quem: "fichario"</c>) avisa quando chegar. Cada insígnia leva o nível da moldura (<c>nivel</c>); nunca XP nem data.
    /// </summary>
    string PerfilFichario(string id, JsonElement dados)
    {
        // "eu" (a página ainda não sabe o id da própria conta) vale como a própria pessoa: o app responde com o id de verdade
        if (dados.ValueKind != JsonValueKind.Object || !dados.TryGetProperty("id", out var j) || j.ValueKind != JsonValueKind.String || j.GetString() is not { } alvo || (alvo != "eu" && !IdDeConta().IsMatch(alvo)))
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido do fichário veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.");
        var f = Perfil!.Fichario(alvo);
        var saida = DoFichario(f);
        AcrescentarModo(saida); // o modo leve e o som já na abertura do fichário: o voo da primeira carta e o som dela nascem no modo certo, sem esperar o aviso de 2 s
        return Ok(id, saida);
    }

    /// <summary>O modo leve de agora e se o app deixa tocar som (sino, teste automático): a carta em ênfase e o fichário seguem os dois. Sem fonte, a chave nem existe.</summary>
    void AcrescentarModo(JsonObject resposta)
    {
        if (Perfil?.ModoLeve is { } leve) resposta["leve"] = leve();
        if (Perfil?.Som is { } som) resposta["som"] = som();
        if (Perfil?.Transmitindo is { } transmitindo) resposta["transmitindo"] = transmitindo(); // a dica de gesto do fichário não aparece em quem está ao vivo
        if (Perfil?.Foco is { } foco) resposta["foco"] = foco(); // assistindo, Cinema ou jogo em tela cheia: a dica de gesto cala (o som desligado, sozinho, não)
    }

    /// <summary>
    /// A resposta do fichário (<c>perfil.fichario</c> e <c>fichario.ordem</c>). Fichário web (CONTRATO 3.10): <c>eu</c> (a própria pessoa), <c>ordem</c> (só a própria), <c>faltando</c> (catálogo que a pessoa não tem e não é secreto, sem arte)
    /// e, em cada insígnia, <c>dica</c> (e <c>copias</c> e <c>desde</c> só da própria). Insígnia secreta que a pessoa não tem nunca entra aqui.
    /// </summary>
    JsonObject DoFichario(FicharioParaAPagina f)
    {
        var saida = new JsonObject
        {
            ["id"] = f.Id, ["carregando"] = f.Carregando, ["insignias"] = DasInsignias(f.Insignias),
            ["emUso"] = f.EmUso is { } e && IdDeInsignia().IsMatch(e) ? e : null,
            ["nivelConta"] = f.NivelConta is { } n ? Math.Clamp(n, 0, 9999) : null,
            ["eu"] = f.Eu,
        };
        if (f.Erro is { Length: > 0 and <= 200 } erro) saida["erro"] = erro;
        // o destaque (spec 042, 7.8): até 3 ids na ordem escolhida; sem a chave = a pessoa não escolheu (a página mostra as 3 de maior nível)
        if (f.Destaque is { Count: > 0 } destaque) saida["destaque"] = new JsonArray(destaque.Where(d => IdDeInsignia().IsMatch(d)).Take(PerfilDaCasca.DestaqueMax).Select(d => (JsonNode)JsonValue.Create(d)!).ToArray());
        // o fichário personalizado (spec 042, 7.9): `visual: { tipo?, cor?, nome? }` só com o que a pessoa escolheu; sem a chave = padrão (couro, a cor do tema, sem nome). A página só põe o nome como texto (textContent)
        if (f.Visual is { Vazio: false } visual) saida["visual"] = DoVisualDoFichario(visual);
        if (f.Eu && f.Novas is { Count: > 0 } novas) saida["novas"] = DasNovas(novas);
        if (f.Eu && f.Atelie is { } atelie) saida["atelie"] = DoAtelie(atelie);
        // os acabamentos em uso (próprio) ou o que o amigo mostra (spec 057): {id: 1..3}
        if (f.Acabamentos is { Count: > 0 } acabamentos)
        {
            var a = new JsonObject();
            foreach (var (insignia, valor) in acabamentos.Take(TetoDeInsignias))
                if (IdDeInsignia().IsMatch(insignia) && valor is >= 1 and <= 3) a[insignia] = valor;
            saida["acabamentos"] = a;
        }
        if (f.Eu && f.Ordem != null) saida["ordem"] = new JsonArray(f.Ordem.Where(o => IdDeInsignia().IsMatch(o)).Take(TetoDaOrdem).Select(o => (JsonNode)JsonValue.Create(o)!).ToArray());
        if (f.Faltando != null)
        {
            saida["faltando"] = new JsonArray(f.Faltando.Take(TetoDeInsignias).Select(q =>
            {
                // a especial que falta não entrega nem o id real (ele diz o nome): um id opaco (ver IdOpacoDaEspecial)
                var o = new JsonObject { ["id"] = q.Nome == null ? IdOpacoDaEspecial(q.Id) : q.Id };
                if (q.Nome != null) o["nome"] = q.Nome; // a especial que falta não leva nome nem raridade (a chave nem existe)
                if (q.Raridade != null) o["raridade"] = q.Raridade;
                o["dica"] = q.Dica is { Length: > 0 and <= 200 } d ? d : null;
                return (JsonNode)o;
            }).ToArray());
        }
        CabeNaMensagem(saida, ((JsonArray)saida["insignias"]!).OfType<JsonObject>().Reverse());
        return saida;
    }

    /// <summary>
    /// O nome tem cara de IP ou chave? Confere o texto cru E o serializado: o <c>ToJsonString()</c> escapa o que não é ASCII ("Café.1.2.3" vira <c>Caf\u00E9</c> seguido de ".1.2.3", e o escape termina em dígito, que junto dos três números parece um IP) e o filtro de saída
    /// (<see cref="Ok"/>) olha o serializado, então só o cru deixaria passar um nome que derruba a resposta inteira.
    /// </summary>
    static bool NomeComCaraDeDadoSensivel(string nome) => TemDadoSensivel(nome) || TemDadoSensivel(JsonValue.Create(nome)!.ToJsonString());

    /// <summary>O <c>visual</c> do fichário como vai à página: só ids que o app conhece e o nome dentro da regra (o que sai da regra nem vai).</summary>
    static JsonObject DoVisualDoFichario(VisualDoFichario v)
    {
        var o = new JsonObject();
        if (v.Tipo != null && VisualDoFichario.Tipos.Contains(v.Tipo)) o["tipo"] = v.Tipo;
        if (EnfeitesConhecidos.Conhece("bolso", v.Bolso)) o["bolso"] = v.Bolso;
        if (EnfeitesConhecidos.Conhece("pingente", v.Pingente)) o["pingente"] = v.Pingente;
        if (EnfeitesConhecidos.Conhece("fonte", v.Fonte)) o["fonte"] = v.Fonte;
        if (v.Cor != null && VisualDoFichario.Cores.Contains(v.Cor)) o["cor"] = v.Cor;
        // nome com cara de IP ou chave (gravado antes desta regra) sai sozinho do visual: se fosse na resposta, o filtro de saída derrubaria o fichário inteiro
        if (v.Nome != null && VisualDoFichario.NomeValido(v.Nome, out var nome) && nome != null && !NomeComCaraDeDadoSensivel(nome)) o["nome"] = nome;
        return o;
    }

    /// <summary>
    /// Spec 042, 7.9 e 057 (PROPOSTA), <c>fichario.visual.definir</c>: <c>{ tipo, cor, nome, bolso?, pingente?, fonte? }</c> (cada um texto ou <c>null</c>/ausente = padrão; tudo nulo limpa) → o mesmo de <c>perfil.fichario</c> da própria pessoa, já com o <c>visual</c> novo. O pedido TROCA tudo.
    /// <c>tipo</c> e <c>cor</c> têm de ser ids que existem (<see cref="VisualDoFichario.Tipos"/>, <see cref="VisualDoFichario.Cores"/>) e <c>nome</c> segue as regras do nome da conta (até 24 caracteres, sem controle nem quebra de linha; só espaços = sem nome);
    /// fora disso é <c>requisicao_invalida</c> e nada vai ao servidor. Tipo que existe mas a conta não tem (futuro), sem conta, sem leitura ainda ou com as insígnias desligadas: <c>valor_invalido</c> com a frase. O servidor confirma depois;
    /// se recusar, o <c>perfil.mudou</c> traz o perfil de volta com a nota. Mesma regra de tela do <c>conta.destaque.definir</c> (<see cref="PodeEscolherNoPerfil"/>).
    /// </summary>
    string FicharioVisualDefinir(string id, JsonElement dados)
    {
        const string Frase = "O pedido de personalizar o fichário veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.";
        if (dados.ValueKind != JsonValueKind.Object) return Recusar(id, Motivo.RequisicaoInvalida, Frase);
        string? Campo(string nome, out bool ruim)
        {
            ruim = false;
            if (!dados.TryGetProperty(nome, out var c) || c.ValueKind == JsonValueKind.Null) return null;
            if (c.ValueKind != JsonValueKind.String) { ruim = true; return null; }
            return c.GetString();
        }
        string? tipo = Campo("tipo", out bool r1), cor = Campo("cor", out bool r2), texto = Campo("nome", out bool r3);
        string? bolso = Campo("bolso", out bool r4), pingente = Campo("pingente", out bool r5), fonte = Campo("fonte", out bool r6);
        if (r1 || r2 || r3 || r4 || r5 || r6 || (tipo != null && !VisualDoFichario.Tipos.Contains(tipo)) || (cor != null && !VisualDoFichario.Cores.Contains(cor)) || !VisualDoFichario.NomeValido(texto, out var nome)
            || (bolso != null && !EnfeitesConhecidos.Conhece("bolso", bolso)) || (pingente != null && !EnfeitesConhecidos.Conhece("pingente", pingente)) || (fonte != null && !EnfeitesConhecidos.Conhece("fonte", fonte)))
            return Recusar(id, Motivo.RequisicaoInvalida, Frase);
        // o filtro de saída recusa a resposta inteira que levar IP ou chave: o nome com essa cara nunca pode ser gravado (a mesma regra do relay e da web)
        if (nome != null && NomeComCaraDeDadoSensivel(nome)) return Recusar(id, Motivo.ValorInvalido, "O nome do fichário não pode parecer um endereço IP nem uma chave. Escolha outro nome.", contar: false);
        if (Perfil!.DefinirVisual == null) return Recusar(id, Motivo.ComandoDesconhecido, "O app não conhece esse pedido da tela. Atualize o Streemu; se continuar, avise o grupo.");
        if (!PodeEscolherNoPerfil)
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido de personalizar o fichário veio com as Configurações e o fichário fora da vista. Reabra o Streemu; se continuar, avise o grupo.", contar: false);
        var r = Perfil.DefinirVisual(new VisualDoFichario(tipo, cor, nome, bolso, pingente, fonte));
        if (r.Fichario == null) return Recusar(id, Motivo.ValorInvalido, r.Erro ?? "Não deu para salvar o fichário agora. Tente de novo em instantes.", contar: false);
        return Ok(id, DoFichario(r.Fichario));
    }

    static JsonObject DoEstilo(EstiloDoNome e)
    {
        var o = new JsonObject();
        if (EnfeitesConhecidos.Conhece("fonte", e.Fonte)) o["fonte"] = e.Fonte;
        if (EnfeitesConhecidos.Conhece("efeito", e.Efeito)) o["efeito"] = e.Efeito;
        if (EnfeitesConhecidos.Conhece("placa", e.Placa)) o["placa"] = e.Placa;
        return o;
    }

    /// <summary>O Ateliê como vai à página (<c>AtelieDoPerfil</c>): só ids conhecidos; <c>em_uso</c> do servidor vira <c>emUso</c>.</summary>
    static JsonObject DoAtelie(AtelieDaConta a)
    {
        var cartas = new JsonObject();
        foreach (var (insignia, c) in a.Cartas.Take(TetoDeInsignias))
            if (IdDeInsignia().IsMatch(insignia)) cartas[insignia] = new JsonObject { ["passo"] = c.Passo, ["liberado"] = c.Liberado, ["emUso"] = c.EmUso, ["proximo"] = c.Proximo, ["reforco"] = c.Reforco };
        return new JsonObject
        {
            ["retalhos"] = a.Retalhos,
            ["catalogo"] = new JsonArray(a.Catalogo.Where(i => EnfeitesConhecidos.ConheceId(i.Id)).Take(256).Select(i => (JsonNode)new JsonObject { ["id"] = i.Id, ["raridade"] = i.Raridade, ["ganho"] = i.Ganho, ["preco"] = i.Preco, ["tem"] = i.Tem }).ToArray()),
            ["novos"] = new JsonArray(a.Novos.Where(EnfeitesConhecidos.ConheceId).Take(64).Select(i => (JsonNode)JsonValue.Create(i)!).ToArray()),
            ["cartas"] = cartas,
            ["nome"] = a.Nome is { } n ? DoEstilo(n) : new JsonObject(),
        };
    }

    /// <summary>
    /// <c>atelie.acao</c> (spec 057, seção 8): <c>{ acao: "costurar", item }</c>, <c>{ acao: "reforcar", insignia }</c>, <c>{ acao: "acabamento", insignia, valor: 0..3 }</c>, <c>{ acao: "nome", fonte, efeito, placa }</c> (cada um texto ou <c>null</c>)
    /// ou <c>{ acao: "vistos", itens }</c> (1 a 64) → <c>{ atelie }</c>. Lista fechada, campo a campo: fora do formato é <c>requisicao_invalida</c>; o que a conta não tem, <c>valor_invalido</c> com a frase. A resposta só sai depois do
    /// servidor (devolve nulo aqui e <see cref="FonteDePerfil.Responder"/> a entrega); o erro leva a frase dele. Só com o fichário ou as Configurações à vista.
    /// </summary>
    string? AtelieAcao(string id, JsonElement dados)
    {
        const string Frase = "O pedido do Ateliê veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.";
        if (dados.ValueKind != JsonValueKind.Object || !dados.TryGetProperty("acao", out var a) || a.ValueKind != JsonValueKind.String) return Recusar(id, Motivo.RequisicaoInvalida, Frase);
        string? Texto(string campo) => dados.TryGetProperty(campo, out var c) && c.ValueKind == JsonValueKind.String && c.GetString() is { Length: <= 64 } s ? s : null;
        bool Opcional(string lugar, string campo, out string? valor)
        {
            valor = null;
            if (!dados.TryGetProperty(campo, out var c) || c.ValueKind == JsonValueKind.Null) return true;
            if (c.ValueKind != JsonValueKind.String || !EnfeitesConhecidos.Conhece(lugar, c.GetString())) return false;
            valor = c.GetString();
            return true;
        }
        PedidoDoAtelie? pedido = null;
        switch (a.GetString())
        {
            case "costurar":
                if (Texto("item") is { } item && EnfeitesConhecidos.ConheceId(item)) pedido = new("costurar", Item: item);
                break;
            case "reforcar":
                if (Texto("insignia") is { } r && IdDeInsignia().IsMatch(r)) pedido = new("reforcar", Insignia: r);
                break;
            case "acabamento":
                if (Texto("insignia") is { } i && IdDeInsignia().IsMatch(i) && dados.TryGetProperty("valor", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) && n is >= 0 and <= 3)
                    pedido = new("acabamento", Insignia: i, Valor: n);
                break;
            case "nome":
                if (Opcional("fonte", "fonte", out var fonte) && Opcional("efeito", "efeito", out var efeito) && Opcional("placa", "placa", out var placa)) pedido = new("nome", Fonte: fonte, Efeito: efeito, Placa: placa);
                break;
            case "vistos":
                if (dados.TryGetProperty("itens", out var lista) && lista.ValueKind == JsonValueKind.Array && lista.GetArrayLength() is >= 1 and <= 64)
                {
                    var itens = lista.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : null).ToList();
                    if (itens.All(EnfeitesConhecidos.ConheceId) && itens.Distinct().Count() == itens.Count) pedido = new("vistos", Itens: itens.OfType<string>().ToList());
                }
                break;
        }
        if (pedido == null) return Recusar(id, Motivo.RequisicaoInvalida, Frase);
        if (Perfil!.FazerNoAtelie == null || Perfil.Responder == null) return Recusar(id, Motivo.ComandoDesconhecido, "O app não conhece esse pedido da tela. Atualize o Streemu; se continuar, avise o grupo.");
        if (TelaAtual?.Invoke() is not ("fichario" or "configuracoes"))
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido do Ateliê veio com o fichário fora da vista. Reabra o Streemu; se continuar, avise o grupo.", contar: false);
        var tarefa = Perfil.FazerNoAtelie(pedido);
        if (tarefa.IsCompletedSuccessfully) return RespostaDoAtelie(id, tarefa.Result);
        _ = EntregarDoAtelieAsync(id, tarefa, Perfil.Responder);
        return null;
    }

    string RespostaDoAtelie(string id, ResultadoDoAtelie r)
    {
        if (r.Atelie != null) return Ok(id, new JsonObject { ["atelie"] = DoAtelie(r.Atelie) });
        // a frase vem do servidor: a com cara de IP ou chave não sai
        string frase = r.Erro is { Length: > 0 and <= 200 } e && !NomeComCaraDeDadoSensivel(e) ? e : "Não deu para fazer isso no Ateliê agora. Tente de novo em instantes.";
        return Recusar(id, Motivo.ValorInvalido, frase, contar: false);
    }

    async Task EntregarDoAtelieAsync(string id, Task<ResultadoDoAtelie> tarefa, Action<string> responder)
    {
        try { responder(RespostaDoAtelie(id, await tarefa)); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Telemetria.ErroWeb.DaPonte(Superficie, "atelie.acao", "falhou", e.GetType().Name);
            _log($"Interface web: a resposta do Ateliê não saiu ({e.GetType().Name}).");
        }
    }

    readonly Dictionary<string, string> _idsOpacos = new(StringComparer.Ordinal);

    /// <summary>
    /// O id opaco (<c>especial-N</c>) de uma insígnia que falta e não entrega o nome. N cresce na ordem em que cada insígnia aparece pela primeira vez e nunca é reaproveitado nesta sessão do app:
    /// pela posição, ganhar uma especial faria a outra herdar o id e o detalhe aberto na página passaria a mostrar outra insígnia. Sem hash do id real: com poucos ids ele se reverteria.
    /// </summary>
    string IdOpacoDaEspecial(string idReal)
    {
        lock (_idsOpacos)
        {
            if (!_idsOpacos.TryGetValue(idReal, out var opaco)) _idsOpacos[idReal] = opaco = "especial-" + (_idsOpacos.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return opaco;
        }
    }

    /// <summary>O teto da ordem guardada (e do que a página pode mandar).</summary>
    internal const int TetoDaOrdem = 500;

    /// <summary>
    /// F7b (PROPOSTA), <c>fichario.ordem</c>: <c>{ ordem: string[] }</c> → o mesmo de <c>perfil.fichario</c> da própria pessoa, já com a ordem nova. A lista tem até 500 ids no formato de insígnia, sem repetir (senão <c>requisicao_invalida</c>);
    /// o app guarda só os que a conta tem, na cópia local e, quando o servidor tem o campo, na conta (vale em qualquer aparelho). Só com o fichário ou as Configurações à vista; sem conta, sem a leitura da conta ainda ou com as insígnias desligadas, <c>valor_invalido</c> com a frase.
    /// </summary>
    string FicharioOrdem(string id, JsonElement dados)
    {
        const string Frase = "O pedido de guardar a ordem do fichário veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.";
        if (dados.ValueKind != JsonValueKind.Object || !dados.TryGetProperty("ordem", out var lista) || lista.ValueKind != JsonValueKind.Array || lista.GetArrayLength() > TetoDaOrdem)
            return Recusar(id, Motivo.RequisicaoInvalida, Frase);
        var ids = new List<string>();
        var vistos = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in lista.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } s || !IdDeInsignia().IsMatch(s) || !vistos.Add(s)) return Recusar(id, Motivo.RequisicaoInvalida, Frase);
            ids.Add(s);
        }
        if (Perfil!.Ordenar == null) return Recusar(id, Motivo.ComandoDesconhecido, "O app não conhece esse pedido da tela. Atualize o Streemu; se continuar, avise o grupo.");
        if (TelaAtual?.Invoke() is not ("fichario" or "configuracoes"))
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido de guardar a ordem veio com o fichário fora da vista. Reabra o Streemu; se continuar, avise o grupo.", contar: false);
        var r = Perfil.Ordenar(ids);
        if (r.Fichario == null) return Recusar(id, Motivo.ValorInvalido, r.Erro ?? "Não deu para guardar a ordem agora. Tente de novo em instantes.", contar: false);
        return Ok(id, DoFichario(r.Fichario));
    }

    /// <summary>As dicas da primeira vez que a página conhece (<c>fichario-gestos-modelo.ts</c>, <c>TODAS_AS_DICAS</c>); id fora daqui é recusado.</summary>
    internal static readonly string[] DicasConhecidas =
    [
        "fechado-girar", "fechado-zoom", "fechado-abrir", "aberto-tirar", "aberto-girar", "enfase-inclinar", "enfase-virar", "enfase-lupa", "enfase-guardar",
        "guia-atelie", // o guia do Ateliê já aberto (`atelie-guia.ts`, GUIA_NAS_DICAS): apaga o ponto do "?"
        "atelie-novidade", // a pessoa já entrou em Insígnias com o Ateliê disponível: apaga o NOVO do item na barra lateral (marcado pela página do fichário)
    ];

    /// <summary>
    /// O NOVO do item Insígnias na barra lateral: a conta tem Ateliê e a pessoa ainda não entrou em Insígnias com ele (<c>atelie-novidade</c>) nem abriu o guia (<c>guia-atelie</c>).
    /// Roda a cada segundo na thread da janela: só olha a memória.
    /// </summary>
    internal static bool AtelieEhNovidade(bool temAtelie, ICollection<string> vistas) => temAtelie && !vistas.Contains("atelie-novidade") && !vistas.Contains("guia-atelie");

    /// <summary>
    /// <c>fichario.dicas.vistas</c>: <c>{ ids: string[] }</c> (ids conhecidos, sem repetir) → <c>{ vistas: string[] }</c>, todas as que o app tem guardadas neste PC. Só soma (nunca desmarca); a lista inicial vem em <c>app.iniciar</c> (<c>dicasVistas</c>).
    /// Não depende da tela à vista: a dica some e é marcada onde a pessoa estiver.
    /// </summary>
    string FicharioDicasVistas(string id, JsonElement dados)
    {
        const string Frase = "O pedido de marcar a dica como vista veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.";
        if (dados.ValueKind != JsonValueKind.Object || !dados.TryGetProperty("ids", out var lista) || lista.ValueKind != JsonValueKind.Array || lista.GetArrayLength() < 1 || lista.GetArrayLength() > DicasConhecidas.Length)
            return Recusar(id, Motivo.RequisicaoInvalida, Frase);
        var ids = new List<string>();
        foreach (var item in lista.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } s || Array.IndexOf(DicasConhecidas, s) < 0 || ids.Contains(s)) return Recusar(id, Motivo.RequisicaoInvalida, Frase);
            ids.Add(s);
        }
        if (Perfil!.MarcarDicas == null || Perfil.DicasVistas == null) return Recusar(id, Motivo.ComandoDesconhecido, "O app não conhece esse pedido da tela. Atualize o Streemu; se continuar, avise o grupo.");
        Perfil.MarcarDicas(ids);
        return Ok(id, new JsonObject { ["vistas"] = new JsonArray(Perfil.DicasVistas().Select(d => (JsonNode?)JsonValue.Create(d)).ToArray()) });
    }

    /// <summary>
    /// Spec 054 (PROPOSTA), <c>conta.insignia.vista</c>: <c>{ ids: string[] }</c> (1 a 64 ids de insígnia, sem repetir) → <c>{ novas: [{ id, origem }] }</c>, o que ainda é novo. A página manda quando a carta VIRA (não quando assenta);
    /// o app tira do aviso na hora e avisa o servidor em segundo plano, uma por vez (a mesma rota <c>POST /conta/insignia/vista</c> da WinForms). Só com o fichário ou as Configurações à vista; id que não é novo é ignorado;
    /// sem conta, sem a leitura da conta ainda ou com as insígnias desligadas, <c>valor_invalido</c> com a frase.
    /// </summary>
    string InsigniaVista(string id, JsonElement dados)
    {
        const string Frase = "O pedido de marcar a insígnia como vista veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.";
        if (dados.ValueKind != JsonValueKind.Object || !dados.TryGetProperty("ids", out var lista) || lista.ValueKind != JsonValueKind.Array || lista.GetArrayLength() is < 1 or > 64)
            return Recusar(id, Motivo.RequisicaoInvalida, Frase);
        var ids = new List<string>();
        foreach (var item in lista.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } s || !IdDeInsignia().IsMatch(s) || ids.Contains(s)) return Recusar(id, Motivo.RequisicaoInvalida, Frase);
            ids.Add(s);
        }
        if (Perfil!.MarcarVistas == null) return Recusar(id, Motivo.ComandoDesconhecido, "O app não conhece esse pedido da tela. Atualize o Streemu; se continuar, avise o grupo.");
        if (TelaAtual?.Invoke() is not ("fichario" or "configuracoes"))
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido de marcar como vista veio com o fichário fora da vista. Reabra o Streemu; se continuar, avise o grupo.", contar: false);
        var r = Perfil.MarcarVistas(ids);
        if (r.Novas == null) return Recusar(id, Motivo.ValorInvalido, r.Erro ?? "Não deu para marcar agora. Tente de novo em instantes.", contar: false);
        return Ok(id, new JsonObject { ["novas"] = DasNovas(r.Novas) });
    }

    /// <summary>
    /// T2 (PROPOSTA), <c>insignia.carta</c>: <c>{ id }</c> → <c>{ carta: { id, nome, frase, raridade, base, manifest } | null, leve?, som? }</c>: o que o motor Costura precisa para montar a carta em ênfase (o mesmo item do fichário em WinForms,
    /// com a <c>base</c> das camadas em <c>/insignia/&lt;id&gt;/</c>, servidas da memória pela casca). <c>null</c> = a carta não tem insígnia interativa (ou a insígnia ainda é nova): a página fica com a imagem parada.
    /// Só com o fichário à vista; id fora do formato é <c>requisicao_invalida</c>. <c>leve</c> e <c>som</c> (quando a fonte os dá): o modo leve do app e se ele deixa tocar som (sino, teste automático); a página toca os sons do fichário só com <c>som</c> e sem <c>leve</c>.
    /// </summary>
    string InsigniaCarta(string id, JsonElement dados)
    {
        if (dados.ValueKind != JsonValueKind.Object || !dados.TryGetProperty("id", out var j) || j.ValueKind != JsonValueKind.String || j.GetString() is not { } alvo || !IdDeInsignia().IsMatch(alvo))
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido da carta veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.");
        if (Perfil!.Carta == null) return Recusar(id, Motivo.ComandoDesconhecido, "O app não conhece esse pedido da tela. Atualize o Streemu; se continuar, avise o grupo.");
        if (TelaAtual?.Invoke() is not ("fichario" or "configuracoes")) // o fichário também mora dentro das Configurações (aba Perfil), como no fichario.ordem
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido da carta veio com o fichário fora da vista. Reabra o Streemu; se continuar, avise o grupo.", contar: false);
        // o dono do fichário à vista (opcional): uma secreta que ELE tem aparece de verdade; quem manda é o fichário dele lido do relay, não a página
        string? dono = dados.TryGetProperty("dono", out var d) && d.ValueKind == JsonValueKind.String && d.GetString() is { } sd && IdDeConta().IsMatch(sd) ? sd : null;
        var resposta = new JsonObject { ["carta"] = Perfil.Carta(alvo, dono) };
        AcrescentarModo(resposta); // o modo leve e o som de agora: a carta em ênfase nasce no modo certo e depois segue o perfil.mudou (quem: "leve")
        return Ok(id, resposta);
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

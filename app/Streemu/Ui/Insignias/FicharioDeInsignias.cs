using System.Text.Json.Nodes;
using Streemu.Util;

namespace Streemu.Ui.Insignias;

/// <summary>De que tipo é um lugar do fichário: uma insígnia que o app desenha, uma vaga de conquista (ainda sem insígnia) ou uma vaga especial.</summary>
public enum TipoDeEntrada { Insignia, Conquista, Especial }

/// <summary>
/// Um lugar (bolso) do catálogo do fichário. <see cref="Id"/> é o da insígnia (<see cref="TipoDeEntrada.Insignia"/>) ou o da vaga (<c>conquista-...</c>, <c>especial-...</c>), que nunca é id de insígnia.
/// <see cref="Dica"/> é o texto de "como ganhar" e só existe nas conquistas.
/// </summary>
public sealed record EntradaDoFichario(string Id, TipoDeEntrada Tipo, string? Dica = null);

/// <summary>
/// O catálogo do fichário (spec 042, 15.3): quais lugares existem, em que ordem e a dica de cada conquista. Está dentro do app de propósito: o servidor só diz o que a conta tem e nunca manda texto de dica (seção 2).
/// A ordem não muda entre uma abertura e outra, para cada insígnia ter o seu lugar como numa coleção de verdade e o buraco de uma que falta ficar onde ela estaria. As insígnias são as que a fonte lista
/// (<see cref="FonteDeInsignias"/>), da mais comum para a mais rara (a mesma ordem da revelação; entre iguais, a ordem da fonte); as vagas de conquista e especiais ficam logo depois, como no desenho aprovado em 2026-12-02.
/// As vagas de conquista abaixo são as do protótipo aprovado e são provisórias: as conquistas de verdade chegam com o XP (fase 2, 0.7.0) e, quando existirem, cada vaga vira uma insígnia com id próprio.
/// </summary>
public static class CatalogoDoFichario
{
    /// <summary>O que o bolso de uma insígnia que a conta não tem diz. Hoje toda insígnia só é concedida pelos responsáveis, então ela aparece como especial: nunca com nome, arte nem raridade.</summary>
    public const string TextoEspecial = "Especial · dada em ocasiões especiais";

    /// <summary>Os lugares do fichário: as insígnias da fonte (da mais comum para a mais rara) e depois as vagas.</summary>
    public static IReadOnlyList<EntradaDoFichario> Entradas =>
        [.. CatalogoDeInsignias.InsigniasConhecidas.OrderBy(RevelacaoDeInsignias.Posicao).Select(id => new EntradaDoFichario(id, TipoDeEntrada.Insignia)), .. Vagas];

    /// <summary>
    /// Os lugares que ESTA conta vê: <see cref="Entradas"/> sem a insígnia secreta que ela não tem (um bolso a mais já contaria que ela existe, como em <c>PerfilDaCasca.QueFaltam</c>). É a lista única dos bolsos e do índice
    /// que a página manda no clique: se um lado pulasse a secreta e o outro não, os índices andariam e o clique viraria a insígnia errada.
    /// </summary>
    public static IReadOnlyList<EntradaDoFichario> EntradasDaConta(ISet<string> possuidas) =>
        [.. Entradas.Where(e => !(e.Tipo == TipoDeEntrada.Insignia && CatalogoDeInsignias.Conhece(e.Id) && CatalogoDeInsignias.Secreta(e.Id) && !possuidas.Contains(e.Id)))];

    static readonly EntradaDoFichario[] Vagas =
    [
        new("conquista-madrugada", TipoDeEntrada.Conquista, "Abra ou participe de uma live depois das 2h da manhã"),
        new("conquista-plateia", TipoDeEntrada.Conquista, "Assista a 5 lives de amigos diferentes"),
        new("especial-1", TipoDeEntrada.Especial),
        new("conquista-maratona", TipoDeEntrada.Conquista, "Transmita por 3 horas seguidas"),
        new("conquista-cinema", TipoDeEntrada.Conquista, "Veja um filme no Cinema com o grupo"),
        new("especial-2", TipoDeEntrada.Especial),
        new("conquista-arquivo", TipoDeEntrada.Conquista, "Mande um arquivo para um amigo"),
        new("conquista-grupo", TipoDeEntrada.Conquista, "Entre em um grupo novo"),
        new("conquista-sequencia", TipoDeEntrada.Conquista, "Abra o Streemu 7 dias seguidos"),
    ];

    /// <summary>Quantos bolsos cabem numa página do fichário (3 x 3).</summary>
    public const int BolsosPorPagina = 9;
}

/// <summary>O que um bolso mostra: a insígnia guardada, uma insígnia nova ainda não virada, uma conquista que falta ou uma vaga especial.</summary>
public enum EstadoDoBolso { Coletada, Nova, Faltando, Especial }

/// <summary>
/// Um bolso do fichário já decidido. <see cref="Id"/>, <see cref="Nome"/> e <see cref="Raridade"/> só existem na <see cref="EstadoDoBolso.Coletada"/>: a nova e as que faltam não entregam nada da insígnia
/// (sem spoiler, spec 042, 15.1). <see cref="Dica"/> só na que falta.
/// </summary>
public sealed record BolsoDoFichario(EstadoDoBolso Estado, string? Id = null, string? Nome = null, string? Raridade = null, string? Dica = null, bool EmUso = false);

/// <summary>
/// As regras do fichário (spec 042, seção 15.3), sem janela nem rede: dado o que a conta tem, o que ainda é novo e o que está em uso, diz o estado de cada bolso do catálogo e monta a mensagem que a página recebe.
/// O filtro do spoiler é o mesmo do resto do app (<see cref="RevelacaoDeInsignias.Escolhiveis"/>): coletada = possuída menos nova. A nova aparece só como verso, sem id, nome, arte nem raridade.
/// </summary>
public static class FicharioDeInsignias
{
    /// <summary>Liga o fichário (item "Insígnias" da barra e clique no avatar). Só em Debug ou teste, como as outras variáveis STREEMU_TEST_*: o passo 6 da spec 043 troca isto pela chave final.</summary>
    public const string VariavelDeTeste = "STREEMU_TEST_FICHARIO";

    public static bool Ligado => Binarios.SubstituicaoLiberada && Environment.GetEnvironmentVariable(VariavelDeTeste) == "1";

    /// <summary>"insígnia" é a palavra, nunca "insígnia nova" (15.2). Texto do item da barra: "Insígnias · 1 nova".</summary>
    public static string TextoDoItem(int novas) => novas <= 0 ? "Insígnias" : novas == 1 ? "Insígnias · 1 nova" : $"Insígnias · {novas} novas";

    /// <summary>
    /// Os bolsos, na ordem do catálogo. <paramref name="possuidas"/> são os ids que a conta tem; <paramref name="novas"/> os ainda não virados; <paramref name="emUso"/> a insígnia no nome (só vale numa coletada).
    /// Insígnia que a conta não tem vira "especial" (hoje só os responsáveis concedem); conquista que falta, "faltando" com a dica.
    /// </summary>
    public static IReadOnlyList<BolsoDoFichario> Bolsos(IEnumerable<string> possuidas, IEnumerable<string>? novas, string? emUso)
    {
        var tem = possuidas.ToHashSet();
        var escondidas = novas?.ToHashSet() ?? [];
        var coletadas = RevelacaoDeInsignias.Escolhiveis(tem, escondidas, emUso).ToHashSet(); // o filtro único do app (a insígnia em uso nunca some, como no Perfil)
        var bolsos = new List<BolsoDoFichario>();
        foreach (var e in CatalogoDoFichario.EntradasDaConta(tem))
        {
            if (e.Tipo == TipoDeEntrada.Insignia && CatalogoDeInsignias.Conhece(e.Id))
            {
                if (coletadas.Contains(e.Id)) bolsos.Add(new(EstadoDoBolso.Coletada, e.Id, CatalogoDeInsignias.Nome(e.Id), RevelacaoDeInsignias.NomeDaRaridade(CatalogoDeInsignias.Raridade(e.Id)), EmUso: e.Id == emUso));
                else if (tem.Contains(e.Id)) bolsos.Add(new(EstadoDoBolso.Nova));
                else bolsos.Add(new(EstadoDoBolso.Especial)); // a secreta que a conta não tem já saiu da lista em EntradasDaConta
            }
            else if (e.Tipo == TipoDeEntrada.Conquista) bolsos.Add(new(EstadoDoBolso.Faltando, Dica: e.Dica));
            else bolsos.Add(new(EstadoDoBolso.Especial));
        }
        return bolsos;
    }

    /// <summary>Camada só da segunda fase da carta (<c>estado: "b"</c>) ou a imagem estática da lente (<c>lente.leve</c>, o estado B parado): fica fora da miniatura. Regra pelo manifesto, sem caso por id.</summary>
    static bool DoEstadoB(JsonNode? camada, string? lenteLeve)
    {
        if (camada?["estado"] is JsonValue e && e.TryGetValue<string>(out var estado) && string.Equals(estado, "b", StringComparison.OrdinalIgnoreCase)) return true;
        return lenteLeve != null && camada?["arquivo"] is JsonValue f && f.TryGetValue<string>(out var arquivo) && string.Equals(arquivo, lenteLeve, StringComparison.OrdinalIgnoreCase);
    }

    static bool Verdadeiro(JsonNode? camada, string campo) => camada?[campo] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    /// <summary>"2 de 11": quantas insígnias a pessoa já guardou e quantos lugares o fichário tem.</summary>
    public static string Contador(IReadOnlyList<BolsoDoFichario> bolsos) => $"{bolsos.Count(b => b.Estado == EstadoDoBolso.Coletada)} de {bolsos.Count}";

    /// <summary>
    /// A miniatura de uma insígnia coletada: as URLs das imagens empilhadas (a arte inteira reduzida pelo navegador; a imagem fica parada). Quem tem insígnia interativa usa as próprias camadas;
    /// quem não tem (a Mumu convencida) usa a arte pequena do rosto (<c>miniatura.png</c>), que a página mostra inteira em vez de cortar. Nulo se não há imagem nenhuma.
    /// </summary>
    public static JsonObject? Miniatura(string id)
    {
        if (CatalogoDeInsignias.Insignia(id) is { } dados && JsonNode.Parse(dados.ManifestoJson) is { } manifesto && manifesto["camadas"] is JsonArray camadas)
        {
            string? lenteLeve = manifesto["lente"]?["leve"] is JsonValue l && l.TryGetValue<string>(out var arqLeve) ? arqLeve : null;
            var urls = camadas.Where(c => !Verdadeiro(c, "aceso") || Verdadeiro(c, "naParada")) // "aceso" só aparece com a luz da carta apagada (motor Costura): na miniatura, parada, ficaria aceso para sempre; "naParada" a mantém (a Maga: miolo e laços são parte da arte e só ficam por cima do escuro)
                .Where(c => !DoEstadoB(c, lenteLeve)) // a carta que muda de estado ("continua") aparece parada na PRIMEIRA fase (A): o que é só da fase B e a imagem estática da lente não entram
                .Select(c => c?["arquivo"]?.GetValue<string>()).Where(a => !string.IsNullOrEmpty(a)).Select(a => $"/{id}/{a}").ToArray();
            if (urls.Length > 0) return new() { ["urls"] = new JsonArray(urls.Select(u => (JsonNode?)u).ToArray()), ["solo"] = false };
        }
        return FonteDeInsignias.Atual.Arquivo(id, FonteEmbutidaDeInsignias.NomeDaMiniatura) != null
            ? new() { ["urls"] = new JsonArray($"/{id}/{FonteEmbutidaDeInsignias.NomeDaMiniatura}"), ["solo"] = true }
            : null;
    }

    /// <summary>
    /// A mensagem que a página recebe depois do <c>iniciada</c>: os bolsos (a nova leva só <c>{estado:"nova"}</c>), o contador e o tema do app. Quem muda (escolher, virar uma nova, tema) manda de novo.
    /// </summary>
    public static string Mensagem(IReadOnlyList<BolsoDoFichario> bolsos, bool leve, JsonObject tema, bool leveRevelacao = false)
    {
        var itens = new JsonArray();
        foreach (var b in bolsos)
        {
            var o = new JsonObject { ["estado"] = b.Estado switch { EstadoDoBolso.Coletada => "coletada", EstadoDoBolso.Nova => "nova", EstadoDoBolso.Faltando => "faltando", _ => "especial" } };
            switch (b.Estado)
            {
                case EstadoDoBolso.Coletada:
                    o["id"] = b.Id; o["nome"] = b.Nome; o["raridade"] = b.Raridade; o["emUso"] = b.EmUso; o["mini"] = Miniatura(b.Id!);
                    break;
                case EstadoDoBolso.Faltando: o["dica"] = b.Dica; break;
                case EstadoDoBolso.Especial: o["texto"] = CatalogoDoFichario.TextoEspecial; break;
            }
            itens.Add(o);
        }
        return new JsonObject
        {
            ["tipo"] = "fichario",
            ["bolsos"] = itens,
            ["porPagina"] = CatalogoDoFichario.BolsosPorPagina,
            ["contador"] = Contador(bolsos),
            ["coletadas"] = bolsos.Count(b => b.Estado == EstadoDoBolso.Coletada),
            ["total"] = bolsos.Count,
            ["novas"] = bolsos.Count(b => b.Estado == EstadoDoBolso.Nova),
            ["leve"] = leve,
            ["leveRevelacao"] = leveRevelacao, // só a opção "Animações leves" encurta a revelação e o "Rever a abertura" (spec 042, 14.7)
            ["tema"] = tema.DeepClone(),
        }.ToJsonString();
    }

    // ------------------------------------------------------------------ revelar uma insígnia nova dentro do fichário (spec 042, 15.4; spec 043, passo 4)

    /// <summary>
    /// Quais insígnias novas o clique pede para virar, com o lugar de cada uma no catálogo (o índice do bolso). A página só diz <paramref name="posicao"/> (o bolso em que clicou, ou
    /// <c>-1</c> para "Virar todas") e nunca o id: quem decide qual insígnia é o app, a partir do que a conta tem. Posição que não é um bolso novo (coletada, faltando, fora do catálogo)
    /// não devolve nada, então uma mensagem forjada nunca tira uma insígnia que ainda não pode ser vista. Várias vêm da mais comum para a melhor, a ordem da janela de revelação.
    /// </summary>
    public static IReadOnlyList<(int Posicao, string Id)> NovasParaVirar(IEnumerable<string> possuidas, IEnumerable<string>? novas, string? emUso, int posicao)
    {
        var tem = possuidas.ToHashSet();
        var entradas = CatalogoDoFichario.EntradasDaConta(tem); // a mesma lista dos bolsos: o índice da página bate com ela
        var bolsos = Bolsos(tem, novas, emUso);
        var alvos = new List<(int Posicao, string Id)>();
        for (int i = 0; i < bolsos.Count; i++)
            if (bolsos[i].Estado == EstadoDoBolso.Nova && (posicao < 0 || posicao == i)) alvos.Add((i, entradas[i].Id));
        return posicao >= 0 ? alvos : alvos.OrderBy(a => RevelacaoDeInsignias.Posicao(a.Id)).ThenBy(a => a.Posicao).ToList();
    }

    /// <summary>
    /// A resposta ao clique: as insígnias que vão virar (já na ordem) com o lugar de cada uma. É a primeira vez que a página fica sabendo quais são (sem spoiler, 15.1). Lista vazia = o app recusou
    /// o pedido; a página só destrava o clique.
    /// </summary>
    public static string MensagemDaRevelacao(IEnumerable<(int Posicao, ItemDaRevelacao Item)> itens, bool leve) => new JsonObject
    {
        ["tipo"] = "revelar",
        ["itens"] = new JsonArray(itens.Select(i => (JsonNode?)new JsonObject { ["posicao"] = i.Posicao, ["item"] = i.Item.ToJson() }).ToArray()),
        ["leve"] = leve,
    }.ToJsonString();

    /// <summary>
    /// Dos ids que a página disse ter virado (<c>vista</c>), os que o app de fato lhe entregou para virar (<paramref name="entregues"/>) e que ainda são novos da conta (<paramref name="novas"/>).
    /// A página não consegue marcar como vista uma insígnia que nunca recebeu.
    /// </summary>
    public static IReadOnlyList<string> VistasConfirmadas(IEnumerable<string> vistas, ISet<string> entregues, IEnumerable<string> novas)
    {
        var aindaNovas = novas.ToHashSet();
        return vistas.Where(id => entregues.Contains(id) && aindaNovas.Contains(id)).Distinct().ToList();
    }

    /// <summary>"Usar no meu nome" vale para uma insígnia guardada ou para uma que a página acabou de virar (o servidor ainda pode chamá-la de nova por um instante): <paramref name="entregues"/> a cobre.</summary>
    public static bool PodeUsar(string id, IEnumerable<BolsoDoFichario> bolsos, ISet<string> entregues) =>
        entregues.Contains(id) || bolsos.Any(b => b.Estado == EstadoDoBolso.Coletada && b.Id == id);

    /// <summary>As cores do app para a página (ela não tem tema próprio: o fichário é do app, claro ou escuro).</summary>
    public static JsonObject Tema(Color fundo, Color painel, Color borda, Color texto, Color mudo, Color destaque, Color textoDoDestaque) => new()
    {
        ["fundo"] = Hex(fundo), ["painel"] = Hex(painel), ["borda"] = Hex(borda), ["texto"] = Hex(texto), ["mudo"] = Hex(mudo), ["destaque"] = Hex(destaque), ["sobreDestaque"] = Hex(textoDoDestaque),
    };

    static string Hex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";
}

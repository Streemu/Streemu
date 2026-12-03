using System.Text.Json.Nodes;
using Streemu.Net;

namespace Streemu.Ui.Insignias;

/// <summary>Uma opção de uma fileira do menu "Insígnia e cor". <see cref="Id"/> nulo é a opção que tira ("Nenhuma" na insígnia, "Sem cor" na cor).</summary>
public sealed record OpcaoDeVisual(string? Id, string Texto);

/// <summary>
/// As regras do menu "Insígnia e cor" do Perfil (spec 042, 4.3 e 8), sem janela nem rede: dado o que o servidor disse (<see cref="EstadoDoVisual"/>), diz que opções cada fileira
/// mostra, qual está marcada, como fica o visual de prévia e o que mandar ao servidor. A tela só desenha o que sai daqui.
/// Só aparece o que a conta TEM e este app conhece: item que a conta não tem não vira opção bloqueada (nada de cara de loja), e id desconhecido (insígnia de uma versão futura) some.
/// </summary>
public static class EscolhaDeVisual
{
    public const string TextoNenhuma = "Nenhuma", TextoSemCor = "Sem cor";
    public const string NotaSemNada = "Você ainda não tem insígnia nem cor. Quando uma for liberada na sua conta, ela aparece aqui.";

    /// <summary>
    /// As insígnias da conta que este app desenha, na ordem do catálogo (a ordem do servidor não manda: o menu é igual para todos). Com <paramref name="novas"/> (as ainda não viradas), tira
    /// essas da lista: insígnia nova não é oferecida antes da revelação (spec 042, 15.1; o filtro é o <see cref="RevelacaoDeInsignias.Escolhiveis"/>). A que já está em uso fica.
    /// </summary>
    public static IReadOnlyList<string> InsigniasDaConta(EstadoDoVisual e, IEnumerable<string>? novas = null) =>
        RevelacaoDeInsignias.Escolhiveis(CatalogoDeInsignias.InsigniasConhecidas.Where(id => e.Itens.Contains(id)), novas, e.Esconder ? null : e.Insignia);

    /// <summary>As cores da conta que este app desenha, na ordem do catálogo.</summary>
    public static IReadOnlyList<string> CoresDaConta(EstadoDoVisual e) => CatalogoDeInsignias.CoresConhecidas.Where(id => e.Itens.Contains(id)).ToList();

    /// <summary>A conta não tem nenhuma insígnia nem cor que o app conheça: o cartão mostra só a nota (<see cref="NotaSemNada"/>).</summary>
    public static bool SemNada(EstadoDoVisual e, IEnumerable<string>? novas = null) => InsigniasDaConta(e, novas).Count == 0 && CoresDaConta(e).Count == 0;

    /// <summary>"Nenhuma" e depois as insígnias da conta (sem as <paramref name="novas"/>); vazio se não sobra nenhuma (a fileira inteira some).</summary>
    public static IReadOnlyList<OpcaoDeVisual> OpcoesDeInsignia(EstadoDoVisual e, IEnumerable<string>? novas = null)
    {
        var ids = InsigniasDaConta(e, novas);
        return ids.Count == 0 ? [] : [new(null, TextoNenhuma), .. ids.Select(id => new OpcaoDeVisual(id, CatalogoDeInsignias.Nome(id)))];
    }

    /// <summary>"Sem cor" e depois as cores da conta; vazio se a conta não tem nenhuma.</summary>
    public static IReadOnlyList<OpcaoDeVisual> OpcoesDeCor(EstadoDoVisual e)
    {
        var ids = CoresDaConta(e);
        return ids.Count == 0 ? [] : [new(null, TextoSemCor), .. ids.Select(id => new OpcaoDeVisual(id, CatalogoDeInsignias.NomeDaCor(id)))];
    }

    /// <summary>
    /// A insígnia marcada, ou nulo ("Nenhuma"): escondida, nunca escolhida, ou que a conta não tem mais. Não precisa das novas: a marcada é a em uso, e a em uso nunca é filtrada
    /// (<see cref="RevelacaoDeInsignias.Escolhiveis"/>). Por isso a prévia "Como seus amigos veem" e a barra lateral, que só desenham a marcada, nunca mostram uma insígnia nova que a pessoa não escolheu.
    /// </summary>
    public static string? InsigniaMarcada(EstadoDoVisual e) => !e.Esconder && e.Insignia is { } id && InsigniasDaConta(e).Contains(id) ? id : null;

    /// <summary>A cor marcada, ou nulo ("Sem cor"): nunca escolhida ou que a conta não tem mais.</summary>
    public static string? CorMarcada(EstadoDoVisual e) => e.Cor is { } id && CoresDaConta(e).Contains(id) ? id : null;

    /// <summary>
    /// O visual para a prévia e a barra lateral (o mesmo que a sala difundiria): a insígnia e a cor marcadas. O nível e a moldura não são desta tela e vêm do que a sala já diz da pessoa
    /// (<paramref name="nivel"/>, <paramref name="moldura"/>); sem insígnia não há moldura. Nulo se não sobra nada a desenhar, como o <see cref="VisualPublico.Parse"/>.
    /// </summary>
    public static VisualPublico? Rascunho(EstadoDoVisual e, int? nivel, int? moldura)
    {
        var ins = InsigniaMarcada(e);
        var cor = CorMarcada(e);
        return ins == null && cor == null ? null : new VisualPublico(ins, cor, ins == null ? null : nivel, ins == null ? null : moldura);
    }

    /// <summary>
    /// A insígnia ou a cor que a sala difunde da pessoa mudou entre <paramref name="visto"/> e <paramref name="agora"/>? O nível e a moldura não contam: eles andam sozinhos
    /// (tempo de uso) e não mudam o que o menu oferece.
    /// </summary>
    public static bool MudouInsigniaOuCor(VisualPublico? visto, VisualPublico? agora) => visto?.Insignia != agora?.Insignia || visto?.Cor != agora?.Cor;

    /// <summary>
    /// A sala já difunde o que o servidor confirmou (<paramref name="confirmado"/>)? Sim = o <c>vis</c> novo é o eco da própria escolha (ou o menu já está em dia) e reler a conta não traria nada.
    /// Não (ou sem leitura ainda) = a conta mudou por fora, como uma concessão ou retirada da moderação: vale reler os itens.
    /// </summary>
    public static bool SalaJaDiz(EstadoDoVisual? confirmado, VisualPublico? sala) =>
        confirmado != null && InsigniaMarcada(confirmado) == sala?.Insignia && CorMarcada(confirmado) == sala?.Cor;

    /// <summary>O estado depois de escolher uma insígnia; <c>null</c> = "Nenhuma": esconde e GUARDA a insígnia, para a pessoa voltar a ela sem perder nada.</summary>
    public static EstadoDoVisual ComInsignia(EstadoDoVisual e, string? id) => id == null ? e with { Esconder = true } : e with { Insignia = id, Esconder = false };

    /// <summary>O estado depois de escolher uma cor; <c>null</c> = "Sem cor".</summary>
    public static EstadoDoVisual ComCor(EstadoDoVisual e, string? id) => e with { Cor = id };

    /// <summary>O estado depois de o servidor aceitar uma escolha: vale o que ele guardou (<c>insignia</c>, <c>cor</c>, <c>esconder</c>); a lista de itens continua a de antes.</summary>
    public static EstadoDoVisual ComRespostaDoServidor(EstadoDoVisual e, ResultadoVisual r) =>
        new(r.Itens ?? e.Itens, r.Insignia, r.Cor, r.Esconder);

    /// <summary>
    /// O corpo do <c>POST /conta/insignia</c> para ir do que o servidor tem (<paramref name="enviado"/>) ao que a pessoa quer (<paramref name="desejado"/>), só com o que muda;
    /// nulo se não muda nada. "Nenhuma" manda <c>esconder: true</c> (sem mexer na insígnia guardada); uma insígnia manda <c>insignia</c> e <c>esconder: false</c>;
    /// "Sem cor" manda <c>cor: null</c>. Cliques seguidos viram um corpo só: o laço de envio compara com o que o servidor confirmou, então só a última escolha de cada fileira vai.
    /// </summary>
    public static JsonObject? CorpoDoPost(EstadoDoVisual enviado, EstadoDoVisual desejado)
    {
        var corpo = new JsonObject();
        if (desejado.Esconder)
        {
            if (!enviado.Esconder) corpo["esconder"] = true;
        }
        else if (enviado.Esconder || enviado.Insignia != desejado.Insignia)
        {
            corpo["insignia"] = desejado.Insignia;
            corpo["esconder"] = false;
        }
        if (enviado.Cor != desejado.Cor) corpo["cor"] = desejado.Cor;
        return corpo.Count == 0 ? null : corpo;
    }
}

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Streemu.Ui.Web;

/// <summary>A própria live no ar, como a barra a mostra ("Sua transmissão"). <paramref name="LinkDaLive"/>: o link pode ser copiado agora (spec 059), e o botão aparece.
/// <paramref name="LinkCopiado"/>: a última cópia deu certo (ou não), por alguns segundos; nulo = nada a dizer.</summary>
internal sealed record SuaTransmissaoParaAPagina(string Jogo, int Espectadores, bool MinhaLiveAberta, bool LinkDaLive = false, bool? LinkCopiado = null);

/// <summary>
/// O estado da barra lateral como a página a vê (F8b; CONTRATO 3.11). Texto só do que o app já mostra na barra de sempre: nada de endereço, bilhete nem id do servidor.
/// <c>SeloMumu</c>: o NOVO do item Insígnias (a Mumu virou fichário, ou o Ateliê é novidade: <see cref="Ponte.AtelieEhNovidade"/>).
/// <see cref="Cartao"/>: o app deu à janelinha o espaço do cartão de perfil (verdadeiro enquanto vale o <c>barra.hover</c> aberto); a página fecha o cartão quando ele volta a falso. <see cref="Vista"/> é um destino da lista de <see cref="Ponte.VistasDaBarra"/> (ou nulo); <see cref="Convite"/> é <c>iniciar</c>, <c>enviar</c> ou nulo; <see cref="Engrenagem"/> é <c>falha</c>, <c>novidade</c> ou nulo.
/// </summary>
internal sealed record EstadoDaBarraParaAPagina(
    string? Vista, bool Recolhida, bool Hover, bool HoverPermitido, SuaTransmissaoParaAPagina? Sua, int Assistindo,
    bool Cinema, bool Arquivos, bool Mumu, bool Grupos, string? RotuloCinema, int SeloArquivos, bool SeloMumu,
    string? FiltroGrupo, bool Silenciado, string TextoAvisos, bool AtividadeNova, bool Atualizacao, string? Engrenagem, string? Convite, bool Cartao = false, int SeloInsignias = 0);

/// <summary>O que a página mandou junto com o destino do <c>barra.ir</c>, já validado quanto à forma. O retângulo é em px CSS (o app converte para a tela).</summary>
internal sealed record PedidoDeIr(string Destino, double? X, double? Y, double? Largura, double? Altura, string? Id, string? Categoria, string? Atelie = null)
{
    public bool TemRetangulo => X != null && Y != null && Largura != null && Altura != null;
}

/// <summary>
/// De onde a ponte lê a barra e para onde manda os cliques (F8b): quem monta é a <c>MainForm</c> (<c>MainForm.BarraWeb.cs</c>) sobre o que ela já faz para a barra de sempre (<c>_side</c>). Chamado na thread da tela.
/// As ações que podem falhar devolvem a frase do motivo (ou nulo se deu certo): a ponte a repassa como <c>valor_invalido</c>.
/// </summary>
internal sealed record FonteDeBarra(
    Func<EstadoDaBarraParaAPagina> Obter,
    Func<PedidoDeIr, string?> Ir,
    Func<bool, bool> Recolher,
    Func<bool, RetanguloDaPagina?, bool> Hover,
    Action Pronta,
    Func<string, bool, string?> Assistir,
    Func<string, string?> Convidar,
    Func<string, string?> EnviarArquivo);

/// <summary>Um retângulo da página da barra em px CSS (origem no canto da janelinha): onde o cartão de perfil está. O app o converte para a tela e deixa só ele e a barra à vista dentro da janelinha larga.</summary>
internal sealed record RetanguloDaPagina(double X, double Y, double Largura, double Altura);

/// <summary>O que o chip Assistir/Assistindo faz depois de conferir a intenção da página com o estado do app.</summary>
internal enum AcaoDoChip { Nada, Abrir, Fechar }

/// <summary>
/// A regra do chip (CONTRATO 3.11, <c>sala.assistir</c>), pura para os testes: a intenção da página só vale se bate com o estado de agora. Um segundo clique antes de a barra mostrar "Assistindo" não pode fechar a live
/// recém-aberta (o <c>EndLink</c> avisa quem transmite).
/// </summary>
internal static class RegraDoChip
{
    /// <summary>Quanto tempo uma abertura em andamento segura novos pedidos: passado isso (preparo do túnel ou envio do pedido travados) o chip volta a valer.</summary>
    public const long PrazoDaAberturaMs = 30_000;

    public static AcaoDoChip Decidir(bool abrir, bool vendo, bool abrindo) =>
        abrir ? (vendo || abrindo ? AcaoDoChip.Nada : AcaoDoChip.Abrir) : (vendo ? AcaoDoChip.Fechar : AcaoDoChip.Nada);

    public static bool AindaAbrindo(long inicioMs, long agoraMs) => agoraMs - inicioMs is >= 0 and < PrazoDaAberturaMs;
}

internal sealed partial class Ponte
{
    /// <summary>O evento da F8b. <c>barra.mudou</c>: os mesmos dados do <c>barra.obter</c>, só quando o estado mudou de fato (o app compara a assinatura). PROPOSTA ao dono do Motor (spec 045 D7).</summary>
    public const string EventoBarraMudou = "barra.mudou";

    /// <summary>De onde a barra lê e para onde manda os cliques (F8b). Nulo = a barra não está ligada e <c>barra.*</c>, <c>sala.assistir</c>, <c>sala.convidar</c> e <c>arquivo.enviar</c> são comandos desconhecidos.</summary>
    internal FonteDeBarra? Barra { get; init; }

    /// <summary>As vistas que a página pode marcar na barra (o <c>vista</c> do estado). Lista fechada.</summary>
    internal static readonly IReadOnlyList<string> VistasDaBarra = ["inicio", "transmitir", "assistindo", "cinema", "arquivos", "mumu", "grupos", "configuracoes"];

    /// <summary>Os destinos do <c>barra.ir</c>. Lista fechada: qualquer outro é <c>requisicao_invalida</c>. <c>avisos</c>, <c>filtroGrupo</c> e <c>copiarLink</c> abrem menu (o do link, só com mais de um grupo) e pedem o retângulo; <c>menuAmigo</c> pede o <c>id</c> (e aceita o retângulo).</summary>
    internal static readonly IReadOnlyList<string> DestinosDaBarra =
        ["inicio", "transmitir", "assistindo", "cinema", "arquivos", "mumu", "grupos", "configuracoes", "encerrarLive", "minhaLive", "copiarLink", "atualizar", "marcarProblema", "avisos", "filtroGrupo", "menuAmigo", "fichario"];

    static bool ComandoDaBarra(string tipo) => tipo.StartsWith("barra.", StringComparison.Ordinal) || tipo is "sala.assistir" or "sala.convidar" or "arquivo.enviar";

    /// <summary>O teto do retângulo (px CSS): a janelinha da barra nunca passa disso; fora dele é <c>requisicao_invalida</c>.</summary>
    const double TetoDoRetangulo = 20_000;

    /// <summary>O estado como JSON de uma linha: a assinatura que o app compara para só mandar o <c>barra.mudou</c> quando algo mudou.</summary>
    internal static string JsonDaBarra(EstadoDaBarraParaAPagina e) => DoEstadoDaBarra(e).ToJsonString();

    static JsonObject DoEstadoDaBarra(EstadoDaBarraParaAPagina e)
    {
        string Curto(string? s, int teto) => s == null ? "" : s.Length <= teto ? s : s[..teto];
        var saida = new JsonObject
        {
            ["vista"] = e.Vista != null && VistasDaBarra.Contains(e.Vista) ? e.Vista : null,
            ["recolhida"] = e.Recolhida,
            ["hover"] = e.Hover,
            ["hoverPermitido"] = e.HoverPermitido,
            ["cartao"] = e.Cartao,
            ["suaTransmissao"] = e.Sua is { } s ? new JsonObject { ["jogo"] = Curto(s.Jogo, 80), ["espectadores"] = Math.Clamp(s.Espectadores, 0, 9999), ["minhaLiveAberta"] = s.MinhaLiveAberta, ["linkDaLive"] = s.LinkDaLive, ["linkCopiado"] = s.LinkCopiado } : null,
            ["assistindo"] = Math.Clamp(e.Assistindo, 0, 99),
            ["itens"] = new JsonObject { ["cinema"] = e.Cinema, ["arquivos"] = e.Arquivos, ["mumu"] = e.Mumu, ["grupos"] = e.Grupos },
            ["rotuloCinema"] = e.RotuloCinema is { Length: > 0 } rc ? Curto(rc, 60) : null,
            ["selos"] = new JsonObject { ["arquivos"] = Math.Clamp(e.SeloArquivos, 0, 9999), ["mumu"] = e.SeloMumu, ["insignias"] = Math.Clamp(e.SeloInsignias, 0, 99) },
            ["filtroGrupo"] = e.FiltroGrupo is { } f ? Curto(f, 60) : null,
            ["avisos"] = new JsonObject { ["silenciado"] = e.Silenciado, ["texto"] = Curto(e.TextoAvisos, 80), ["atividadeNova"] = e.AtividadeNova },
            ["atualizacao"] = e.Atualizacao,
            ["engrenagem"] = e.Engrenagem is "falha" or "novidade" ? e.Engrenagem : null,
            ["convite"] = e.Convite is "iniciar" or "enviar" ? e.Convite : null,
        };
        return saida;
    }

    /// <summary>O evento <c>barra.mudou</c> com o estado dado, ou nulo se a barra não está ligada.</summary>
    public string? EventoDeBarra(EstadoDaBarraParaAPagina estado) => Barra == null ? null : Evento(EventoBarraMudou, DoEstadoDaBarra(estado));

    /// <summary>CONTRATO 3.11, <c>barra.obter</c>: <c>{}</c> → o estado da barra (vista, recolhida, hover, sua transmissão, itens, selos, filtro de grupo, avisos, atualização, engrenagem, convite).</summary>
    string BarraObter(string id) => Ok(id, DoEstadoDaBarra(Barra!.Obter()));

    /// <summary>
    /// CONTRATO 3.11, <c>barra.ir</c>: <c>{ destino, retangulo?, id?, categoria?, atelie? }</c> → <c>{}</c>. <c>destino</c> da lista fechada <see cref="DestinosDaBarra"/>. <c>retangulo</c> (<c>{ x, y, largura, altura }</c>, números de 0 a 20000, px CSS)
    /// é obrigatório em <c>avisos</c>, <c>filtroGrupo</c> e <c>copiarLink</c>, opcional em <c>menuAmigo</c> (a linha do amigo, para o menu abrir ao lado) e proibido nos outros; <c>id</c> (formato de conta) é obrigatório em <c>menuAmigo</c>, opcional em <c>fichario</c> (ausente = a própria; abre o fichário na casca) e proibido nos outros; <c>categoria</c> só <c>perfil</c> e só com <c>configuracoes</c>; <c>atelie</c> só <c>nome</c> e só com <c>fichario</c> sem <c>id</c> (o "Editar perfil": abre já no Ateliê, nessa aba).
    /// </summary>
    string BarraIr(string id, JsonElement dados)
    {
        const string Frase = "O pedido da barra veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.";
        if (dados.ValueKind != JsonValueKind.Object || !dados.TryGetProperty("destino", out var d) || d.ValueKind != JsonValueKind.String || d.GetString() is not { } destino || !DestinosDaBarra.Contains(destino))
            return Recusar(id, Motivo.RequisicaoInvalida, Frase);
        double? x = null, y = null, largura = null, altura = null;
        if (dados.TryGetProperty("retangulo", out var r) && r.ValueKind != JsonValueKind.Null)
        {
            if (r.ValueKind != JsonValueKind.Object || !Numero(r, "x", out var rx) || !Numero(r, "y", out var ry) || !Numero(r, "largura", out var rl) || !Numero(r, "altura", out var ra)) return Recusar(id, Motivo.RequisicaoInvalida, Frase);
            (x, y, largura, altura) = (rx, ry, rl, ra);
        }
        bool pedeRetangulo = destino is "avisos" or "filtroGrupo" or "copiarLink";
        if (destino != "menuAmigo" && pedeRetangulo != (x != null)) return Recusar(id, Motivo.RequisicaoInvalida, Frase);
        string? alvo = null;
        if (dados.TryGetProperty("id", out var j) && j.ValueKind != JsonValueKind.Null)
        {
            if (j.ValueKind != JsonValueKind.String || j.GetString() is not { } s || !IdDeConta().IsMatch(s)) return Recusar(id, Motivo.RequisicaoInvalida, Frase);
            alvo = s;
        }
        if (destino != "fichario" && (destino == "menuAmigo") != (alvo != null)) return Recusar(id, Motivo.RequisicaoInvalida, Frase); // fichario: o id é opcional (ausente = a própria pessoa)
        string? categoria = null;
        if (dados.TryGetProperty("categoria", out var c) && c.ValueKind != JsonValueKind.Null)
        {
            if (c.ValueKind != JsonValueKind.String || c.GetString() != "perfil" || destino != "configuracoes") return Recusar(id, Motivo.RequisicaoInvalida, Frase);
            categoria = "perfil";
        }
        string? atelie = null;
        if (dados.TryGetProperty("atelie", out var t) && t.ValueKind != JsonValueKind.Null)
        {
            if (t.ValueKind != JsonValueKind.String || t.GetString() != "nome" || destino != "fichario" || alvo != null) return Recusar(id, Motivo.RequisicaoInvalida, Frase);
            atelie = "nome";
        }
        string? erro = Barra!.Ir(new PedidoDeIr(destino, x, y, largura, altura, alvo, categoria, atelie));
        return erro == null ? Ok(id, new JsonObject()) : Recusar(id, Motivo.ValorInvalido, erro, contar: false);
    }

    static bool Numero(JsonElement o, string nome, out double valor)
    {
        valor = 0;
        return o.TryGetProperty(nome, out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetDouble(out valor) && double.IsFinite(valor) && valor is >= 0 and <= TetoDoRetangulo;
    }

    /// <summary>CONTRATO 3.11, <c>barra.recolher</c>: <c>{ recolhida }</c> (booleano) → <c>{ recolhida }</c> como ficou. O app guarda como guarda o « » da barra de sempre.</summary>
    string BarraRecolher(string id, JsonElement dados)
    {
        if (dados.ValueKind != JsonValueKind.Object || !dados.TryGetProperty("recolhida", out var v) || v.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido de recolher a barra veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.");
        return Ok(id, new JsonObject { ["recolhida"] = Barra!.Recolher(v.GetBoolean()) });
    }

    /// <summary>
    /// CONTRATO 3.11, <c>barra.hover</c>: <c>{ aberta, retangulo? }</c> → <c>{ aberta }</c>. A página pede a barra aberta POR CIMA do conteúdo (o cartão de perfil precisa do espaço); <c>aberta: false</c> na resposta = o app recusou
    /// (vídeo na tela, menu aberto, janela minimizada) e a página usa o menu do amigo. <c>aberta: false</c> no pedido devolve o espaço. <c>retangulo</c> (<c>{ x, y, largura, altura }</c>, números de 0 a 20000, px CSS) só vale
    /// com <c>aberta: true</c>: onde o cartão está; o app deixa à vista, dentro da janelinha larga, só a barra e esse retângulo (a tela de baixo aparece no resto) e o atualiza a cada pedido (o cartão cresce quando o fichário chega).
    /// </summary>
    string BarraHover(string id, JsonElement dados)
    {
        const string Frase = "O pedido de abrir a barra veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.";
        if (dados.ValueKind != JsonValueKind.Object || !dados.TryGetProperty("aberta", out var v) || v.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return Recusar(id, Motivo.RequisicaoInvalida, Frase);
        RetanguloDaPagina? retangulo = null;
        if (dados.TryGetProperty("retangulo", out var r) && r.ValueKind != JsonValueKind.Null)
        {
            if (v.ValueKind != JsonValueKind.True || r.ValueKind != JsonValueKind.Object || !Numero(r, "x", out var x) || !Numero(r, "y", out var y) || !Numero(r, "largura", out var l) || !Numero(r, "altura", out var a)) return Recusar(id, Motivo.RequisicaoInvalida, Frase);
            retangulo = new RetanguloDaPagina(x, y, l, a);
        }
        return Ok(id, new JsonObject { ["aberta"] = Barra!.Hover(v.GetBoolean(), retangulo) });
    }

    /// <summary>CONTRATO 3.11, <c>barra.pronta</c>: <c>{}</c> → <c>{}</c>. A página desenhou a barra pela primeira vez; o app mostra o navegador no lugar da barra de sempre.</summary>
    string BarraPronta(string id)
    {
        Barra!.Pronta();
        return Ok(id, new JsonObject());
    }

    /// <summary>
    /// CONTRATO 3.11, <c>sala.assistir</c>, <c>sala.convidar</c> e <c>arquivo.enviar</c>: <c>{ id }</c> (formato de conta) → <c>{}</c>. O app confere que a pessoa está na sala (senão <c>valor_invalido</c>) e faz o que o item do
    /// menu do amigo fazia (assistir/fechar a live, convidar, abrir o envio de arquivo). <c>sala.assistir</c> leva também <c>abrir</c> (booleano obrigatório): a intenção da pessoa; o app não faz nada se ela não bate
    /// com o estado atual (um segundo clique antes da barra atualizar não fecha a live recém-aberta).
    /// </summary>
    string BarraSobrePessoa(string id, string tipo, JsonElement dados)
    {
        const string Frase = "O pedido sobre a pessoa veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.";
        if (dados.ValueKind != JsonValueKind.Object || !dados.TryGetProperty("id", out var j) || j.ValueKind != JsonValueKind.String || j.GetString() is not { } alvo || !IdDeConta().IsMatch(alvo))
            return Recusar(id, Motivo.RequisicaoInvalida, Frase);
        bool temAbrir = dados.TryGetProperty("abrir", out var a);
        if ((tipo == "sala.assistir") != temAbrir || (temAbrir && a.ValueKind is not (JsonValueKind.True or JsonValueKind.False))) return Recusar(id, Motivo.RequisicaoInvalida, Frase);
        string? erro = tipo switch { "sala.assistir" => Barra!.Assistir(alvo, a.ValueKind == JsonValueKind.True), "sala.convidar" => Barra!.Convidar(alvo), _ => Barra!.EnviarArquivo(alvo) };
        return erro == null ? Ok(id, new JsonObject()) : Recusar(id, Motivo.ValorInvalido, erro, contar: false);
    }
}

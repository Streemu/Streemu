using System.Text.Json.Nodes;
using Streemu.Net;

namespace Streemu.Ui.Web;

/// <summary>
/// O módulo <c>emotes</c> (spec 061): o catálogo já resolvido, para a conversa, o botão de reagir e o menu. As imagens não vão no estado: a página as pede em <c>/emotes/&lt;id&gt;/&lt;parte&gt;</c>,
/// a mesma rota do site, e o app responde da memória (<see cref="Recurso"/>). O mesmo módulo vale na casca, na janela de menu e nas faixas do palco.
/// </summary>
internal static class EmotesDaPonte
{
    public const string Modulo = "emotes";
    /// <summary>O começo do caminho das imagens.</summary>
    public const string Rota = "emotes/";

    public static ModuloDaPonte Criar(Func<ServicoDeEmotes> servico) =>
        new ModuloDaPonte(Modulo, () => Estado(servico()), global: true)
            // o menu vai aparecer: a imagem que ainda falta vem na frente
            .Acao("menu", _ => { servico().QuererDoMenu(); return new JsonObject(); });

    public static JsonObject Estado(ServicoDeEmotes servico)
    {
        var conjunto = servico.Conjunto;
        JsonArray Lista(IEnumerable<Emote> emotes) => new(emotes.Select(e =>
        {
            var o = new JsonObject { ["nome"] = e.Nome, ["id"] = e.Id, ["estado"] = e.Estado switch { EstadoDoEmote.Ativo => "ativo", EstadoDoEmote.Retirado => "retirado", _ => "bloqueado" } };
            if (e.Animado) (o["quadros"], o["ms"]) = (e.Quadros, e.Ms);
            o["pronto"] = servico.Pronto(e, ParteDoEmote.P);
            o["animado"] = servico.Pronto(e, ParteDoEmote.Pa);
            return (JsonNode)o;
        }).ToArray());
        return new JsonObject
        {
            ["globais"] = Lista(conjunto.Globais.Emotes),
            ["grupos"] = new JsonArray(conjunto.Grupos.Select(g => (JsonNode)new JsonObject { ["id"] = g.Id, ["nome"] = g.Nome, ["emotes"] = Lista(g.Catalogo.Emotes) }).ToArray()),
        };
    }

    /// <summary>A imagem de <c>emotes/&lt;id&gt;/&lt;parte&gt;</c>, ou nulo (não existe, ainda não chegou ou está bloqueada). O caminho vem da página.</summary>
    public static byte[]? Recurso(string caminho, ServicoDeEmotes servico)
    {
        var partes = caminho.Split('/');
        return partes is ["emotes", var id, var nome] && RegrasDeEmotes.IdValido(id) && RegrasDeEmotes.Parte(nome) is { } parte ? servico.Bytes(id, parte) : null;
    }
}

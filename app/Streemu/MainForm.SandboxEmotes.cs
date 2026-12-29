using System.Drawing.Imaging;
using System.Text.Json;
using System.Text.Json.Nodes;
using Streemu.Net;
using Streemu.Ui.Web;

namespace Streemu;

// Comando `emotes` do sandbox de dev (specs 061 e 056): os mesmos pedidos que a página faz ao módulo `emotesgrupo`. Só roda por SandboxExecutarAsync; os nomes só vão na resposta, nunca no log.
public sealed partial class MainForm
{
    /// <summary>arg = "sub|nome" (`sandbox.ps1 emotes &lt;pessoa&gt; sub [nome]`); vale o primeiro grupo com o recurso.</summary>
    async Task<JsonObject> SandboxEmotesAsync(string? arg)
    {
        var partes = (arg ?? "estado").Split('|', 2);
        string nome = partes.Length > 1 ? partes[1] : "";
        var modulo = ModuloDosEmotesDoGrupo(); // um só por comando: as partes do envio ficam nele
        var lista = _emotesDosGrupos?.Estado.Select(g => g.Lista).OfType<ListaDoGrupo>().FirstOrDefault();
        Task<JsonObject?> Pedir(string acao, JsonObject dados) =>
            modulo.Acoes[acao].Assincrona!(new LeitorDeDados(JsonSerializer.SerializeToElement(dados)), CancellationToken.None);
        JsonObject? pedido = null;
        try
        {
            switch (partes[0])
            {
                case "estado": break;
                case "atualizar":
                    if (_emotesDosGrupos is { } listas) await listas.LerTodosAsync();
                    break;
                case "adicionar":
                    if (lista == null) return new JsonObject { ["erro"] = "nenhum grupo com emotes" };
                    foreach (var (parte, lado) in new[] { ("g", 192), ("p", 96) })
                        await Pedir("parte", new JsonObject { ["grupo"] = lista.Grupo, ["envio"] = nome, ["parte"] = parte, ["dados"] = Convert.ToBase64String(SandboxPngDeEmote(nome, lado)) });
                    pedido = await Pedir("enviar", new JsonObject { ["grupo"] = lista.Grupo, ["envio"] = nome, ["nome"] = nome, ["quadros"] = 1, ["ms"] = 0 });
                    break;
                case "remover":
                    if (lista?.Emotes.FirstOrDefault(e => e.Nome == nome) is not { } emote) return new JsonObject { ["erro"] = "nao ha emote com esse nome" };
                    pedido = await Pedir("remover", new JsonObject { ["grupo"] = lista.Grupo, ["id"] = emote.Id });
                    break;
                default: return new JsonObject { ["erro"] = $"emotes: '{partes[0]}' nao existe" };
            }
        }
        catch (RecusaDaPonte r) { return new JsonObject { ["erro"] = "recusa: " + r.Frase }; }
        var conjunto = Emotes.Conjunto;
        return new JsonObject
        {
            ["pessoa"] = TestRole,
            ["pedido"] = pedido,
            ["catalogo"] = new JsonObject
            {
                ["reserva"] = ReferenceEquals(conjunto.Globais, CatalogoDeEmotes.Reserva),
                ["nomes"] = new JsonArray([.. conjunto.Globais.Emotes.Select(e => (JsonNode)JsonValue.Create(e.Nome)!)]),
            },
            ["grupos"] = new JsonArray([.. (_emotesDosGrupos?.Estado ?? []).Select(g => (JsonNode)new JsonObject
            {
                ["situacao"] = g.Situacao.ToString(),
                ["emotes"] = new JsonArray([.. (g.Lista?.Emotes ?? []).Select(e => (JsonNode)new JsonObject
                {
                    ["nome"] = e.Nome, ["id"] = e.Id, ["ativo"] = e.Emote.Estado == EstadoDoEmote.Ativo, ["meu"] = e.Meu,
                })]),
            })]),
            ["menu"] = new JsonArray([.. conjunto.MenuDosGrupos.SelectMany(g => g.Emotes).Select(e => (JsonNode)JsonValue.Create(e.Nome)!)]),
            ["avisos"] = AvisosDosEmotesDoGrupo().Count,
        };
    }

    /// <summary>Um quadrado liso cuja cor vem do nome: dois emotes diferentes não saem com os mesmos bytes (nem com o mesmo id).</summary>
    static byte[] SandboxPngDeEmote(string nome, int lado)
    {
        int semente = nome.Aggregate(17, (h, c) => unchecked(h * 31 + c));
        using var imagem = new Bitmap(lado, lado, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(imagem)) g.Clear(Color.FromArgb(255, semente & 255, (semente >> 8) & 255, (semente >> 16) & 255));
        using var saida = new MemoryStream();
        imagem.Save(saida, ImageFormat.Png);
        return saida.ToArray();
    }
}

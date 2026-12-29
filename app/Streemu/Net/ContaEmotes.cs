using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Streemu.Util;

namespace Streemu.Net;

/// <summary>Como terminou uma ação nos emotes do grupo. <see cref="Texto"/> é em português, diz a próxima ação e nunca leva token nem nome de emote.</summary>
public sealed record ResultadoEmote(bool Ok, string? Erro = null, string? Texto = null, JsonObject? Corpo = null);

/// <summary>As ações nos emotes de um grupo, para quem desenha a tela (e os testes) não depender da <see cref="Conta"/>.</summary>
public interface IContaDosEmotes
{
    Task<ResultadoEmote> EnviarEmoteAsync(string grupoId, string nome, int ms, byte[] g, byte[] p, byte[]? ga, byte[]? pa);
    Task<ResultadoEmote> RenomearEmoteAsync(string grupoId, string id, string nome);
    Task<ResultadoEmote> RemoverEmoteAsync(string grupoId, string id);
    Task<ResultadoEmote> PermissaoDosEmotesAsync(string grupoId, bool todos);
    Task<ResultadoEmote> PermitirAdicionarAsync(string grupoId, string conta, bool pode);
    Task<ResultadoEmote> LiberarEmoteAsync(string grupoId, string id);
    Task<ResultadoEmote> MarcarEmotesVistosAsync(string grupoId, int versao);
    Task<IReadOnlyList<EmoteRemovido>?> EmotesRemovidosAsync(string grupoId);
    Task<byte[]?> ImagemRemovidaAsync(string grupoId, string id);
}

/// <summary>Os pedidos dos emotes do grupo (spec 061, 6.5), com o token de acesso da conta. O 401 renova o token e tenta uma vez mais.</summary>
public sealed partial class Conta : IContaDosEmotes
{
    static string RotaDosEmotes(string grupoId, string resto = "") => "/grupos/" + Uri.EscapeDataString(grupoId) + "/emotes" + resto;

    public async Task<RespostaDosEmotes> LerEmotesAsync(string grupoId, string? etag)
    {
        var (status, bytes, marca) = await ChamarEmotesAsync(HttpMethod.Get, RotaDosEmotes(grupoId), null, etag);
        return new(status, bytes == null ? null : System.Text.Encoding.UTF8.GetString(bytes), marca);
    }

    public Task<ResultadoEmote> EnviarEmoteAsync(string grupoId, string nome, int ms, byte[] g, byte[] p, byte[]? ga, byte[]? pa) =>
        AcaoNosEmotesAsync(RotaDosEmotes(grupoId), () => RegrasDoGrupoDeEmotes.Formulario(nome, ms, g, p, ga, pa));

    public Task<ResultadoEmote> RenomearEmoteAsync(string grupoId, string id, string nome) => PostNosEmotesAsync(grupoId, "/renomear", new() { ["id"] = id, ["nome"] = nome });
    public Task<ResultadoEmote> RemoverEmoteAsync(string grupoId, string id) => PostNosEmotesAsync(grupoId, "/remover", new() { ["id"] = id });
    /// <summary>"Só eu adiciono emotes" é <c>todos = false</c>.</summary>
    public Task<ResultadoEmote> PermissaoDosEmotesAsync(string grupoId, bool todos) => PostNosEmotesAsync(grupoId, "/permissao", new() { ["todos"] = todos });
    public Task<ResultadoEmote> PermitirAdicionarAsync(string grupoId, string conta, bool pode) => PostNosEmotesAsync(grupoId, "/permissao", new() { ["conta"] = conta, ["pode"] = pode });
    public Task<ResultadoEmote> LiberarEmoteAsync(string grupoId, string id) => PostNosEmotesAsync(grupoId, "/liberar", new() { ["id"] = id });
    public Task<ResultadoEmote> MarcarEmotesVistosAsync(string grupoId, int versao) => PostNosEmotesAsync(grupoId, "/visto", new() { ["versao"] = versao });

    public async Task<IReadOnlyList<EmoteRemovido>?> EmotesRemovidosAsync(string grupoId)
    {
        var (status, bytes, _) = await ChamarEmotesAsync(HttpMethod.Get, RotaDosEmotes(grupoId, "/removidos"), null, null);
        return status == 200 && bytes != null ? EmoteRemovido.LerLista(System.Text.Encoding.UTF8.GetString(bytes)) : null;
    }

    /// <summary>A imagem pequena de um removido: só o dono a lê, com a conta dele.</summary>
    public async Task<byte[]?> ImagemRemovidaAsync(string grupoId, string id)
    {
        var (status, bytes, _) = await ChamarEmotesAsync(HttpMethod.Get, RotaDosEmotes(grupoId, "/removidos/" + Uri.EscapeDataString(id)), null, null);
        return status == 200 && bytes != null && RegrasDeEmotes.ConferirPng(bytes, ParteDoEmote.P, 0) ? bytes : null;
    }

    Task<ResultadoEmote> PostNosEmotesAsync(string grupoId, string acao, JsonObject corpo)
    {
        string texto = corpo.ToJsonString();
        return AcaoNosEmotesAsync(RotaDosEmotes(grupoId, acao), () => new StringContent(texto, System.Text.Encoding.UTF8, "application/json"));
    }

    async Task<ResultadoEmote> AcaoNosEmotesAsync(string caminho, Func<HttpContent> corpo)
    {
        var (status, bytes, _) = await ChamarEmotesAsync(HttpMethod.Post, caminho, corpo, null);
        JsonObject? json = null;
        try { json = bytes == null ? null : JsonNode.Parse(System.Text.Encoding.UTF8.GetString(bytes)) as JsonObject; } catch { }
        if (status == 200) return new(true, Corpo: json);
        string? erro = TextoDoJson(json?["erro"]) ?? (status == 0 ? null : status == 404 ? "nao_encontrado" : "erro");
        return new(false, erro, RegrasDoGrupoDeEmotes.Frase(erro, TextoDoJson(json?["texto"])));
    }

    /// <summary>Status 0 = sem sessão ou sem rede. O corpo é refeito a cada tentativa. Nada vai ao log além do tipo da falha.</summary>
    async Task<(int Status, byte[]? Corpo, string? Etag)> ChamarEmotesAsync(HttpMethod metodo, string caminho, Func<HttpContent>? corpo, string? etag)
    {
        var conta = ContaId; // o pedido é desta conta: se entrarem com outra no meio, não repete com o token dela
        for (int tentativa = 0; ; tentativa++)
        {
            var token = await AcessoAsync(forcar: tentativa == 1);
            if (token == null || ContaId != conta) return (0, null, null);
            try
            {
                using var req = new HttpRequestMessage(metodo, _servidor + caminho) { Content = corpo?.Invoke() };
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                if (etag != null && EntityTagHeaderValue.TryParse(etag, out var marca)) req.Headers.IfNoneMatch.Add(marca);
                using var resp = await _httpFoto.SendAsync(req); // o mesmo prazo longo da foto: o envio anima pode levar 700 KB
                if (resp.StatusCode == HttpStatusCode.Unauthorized && tentativa == 0) continue;
                if (resp.Content.Headers.ContentLength > 512 * 1024) return (0, null, null);
                return ((int)resp.StatusCode, await resp.Content.ReadAsByteArrayAsync(), resp.Headers.ETag?.ToString());
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException or IOException)
            {
                Log.Info($"Emotes do grupo: sem resposta do servidor ({e.GetType().Name}).");
                return (0, null, null);
            }
        }
    }
}

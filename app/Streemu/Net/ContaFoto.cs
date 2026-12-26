using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Streemu.Util;

namespace Streemu.Net;

/// <summary>Como terminou um pedido da foto de perfil (spec 058).</summary>
public enum FalhaDaFoto
{
    Nenhuma,
    /// <summary>O servidor não guarda foto (antigo, sem bucket): segue só com o que o app já fazia, sem avisar.</summary>
    SemSuporte,
    /// <summary>O servidor disse não (formato, tamanho, bloqueio, ritmo): a foto anterior volta.</summary>
    Recusada,
    /// <summary>Sem rede, servidor com problema ou sessão vencida: dá para tentar de novo.</summary>
    Temporaria,
    /// <summary>O envio sozinho chegou tarde: a conta já teve foto (409). Fica como está, sem avisar.</summary>
    JaTeve,
}

/// <summary><see cref="Foto"/> = o id da foto da conta (nulo = sem foto). <see cref="Texto"/> é em português e nunca leva token nem endereço.</summary>
public sealed record ResultadoFoto(FalhaDaFoto Falha, string? Foto = null, string? Texto = null)
{
    /// <summary>Só o servidor que diz <c>foto_ja_teve: false</c> libera o envio sozinho; sem o campo, não (spec 058, 4.4).</summary>
    public bool NuncaTeve { get; init; }

    /// <summary>O servidor disse <c>foto_ja_teve: true</c> (sem o campo, falso).</summary>
    public bool JaTeve { get; init; }

    public bool Ok => Falha == FalhaDaFoto.Nenhuma;
}

public sealed partial class Conta
{
    const string TextoFotoSemEnvio = "Não consegui enviar a foto. Confira a internet e tente de novo.";

    /// <summary>A foto que o servidor tem (<c>GET /conta</c>). Resposta sem o campo <c>foto</c> = <see cref="FalhaDaFoto.SemSuporte"/>.</summary>
    public async Task<ResultadoFoto> LerFotoAsync()
    {
        var (status, json) = await ChamarFotoAsync(HttpMethod.Get, "/conta", null);
        if (status == HttpStatusCode.OK && json != null)
            return !json.ContainsKey("foto") ? new(FalhaDaFoto.SemSuporte)
                : new(FalhaDaFoto.Nenhuma, TextoDoJson(json["foto"]) is { } id && Ui.Avatars.FotosDoServidor.IdValido(id) ? id : null)
                    { NuncaTeve = JaTeveFoto(json) == false, JaTeve = JaTeveFoto(json) == true };
        return new(FalhaDaFoto.Temporaria);
    }

    static bool? JaTeveFoto(JsonObject json) => json["foto_ja_teve"] is JsonValue v && v.TryGetValue(out bool teve) ? teve : null;

    /// <summary>Envia os dois arquivos já reduzidos (<c>POST /conta/foto</c>, spec 058). O 401 renova o token e tenta uma vez mais.</summary>
    /// <param name="inicial">O primeiro envio, sem a pessoa pedir: o servidor recusa (409) se a conta já teve foto.</param>
    public async Task<ResultadoFoto> EnviarFotoAsync(byte[] grande, byte[] mini, bool inicial = false)
    {
        var (status, json) = await ChamarFotoAsync(HttpMethod.Post, "/conta/foto",
            () => Formulario(grande, mini), inicial);
        if (status == HttpStatusCode.OK && TextoDoJson(json?["foto"]) is { } id && Ui.Avatars.FotosDoServidor.IdValido(id)) return new(FalhaDaFoto.Nenhuma, id);
        return FalhaDoEnvio(status, TextoDoJson(json?["erro"]));
    }

    /// <summary>
    /// O corpo como o navegador manda: <c>name</c> e <c>filename</c> entre aspas e o boundary sem. O padrão do .NET (sem aspas e com <c>filename*</c>) o Worker de verdade
    /// não lê e respondia erro a toda foto (visto em 2026-12-24 no Worker local; o leitor do Node aceita).
    /// </summary>
    static MultipartFormDataContent Formulario(byte[] grande, byte[] mini)
    {
        var limite = "streemu" + Guid.NewGuid().ToString("N");
        var corpo = new MultipartFormDataContent(limite);
        corpo.Headers.Remove("Content-Type");
        corpo.Headers.TryAddWithoutValidation("Content-Type", "multipart/form-data; boundary=" + limite);
        foreach (var (nome, arquivo, bytes) in new[] { ("grande", "g", grande), ("mini", "m", mini) })
        {
            var parte = new ByteArrayContent(bytes);
            parte.Headers.TryAddWithoutValidation("Content-Disposition", $"form-data; name=\"{nome}\"; filename=\"{arquivo}\"");
            corpo.Add(parte);
        }
        return corpo;
    }

    /// <summary>Remove a foto da conta (<c>POST /conta/foto/remover</c>); sem foto também dá certo.</summary>
    public async Task<ResultadoFoto> RemoverFotoAsync()
    {
        var (status, json) = await ChamarFotoAsync(HttpMethod.Post, "/conta/foto/remover", null);
        if (status == HttpStatusCode.OK) return new(FalhaDaFoto.Nenhuma);
        var r = FalhaDoEnvio(status, TextoDoJson(json?["erro"]));
        return r.Falha == FalhaDaFoto.Temporaria ? r with { Texto = "Não consegui remover a foto no servidor. Tente de novo." } : r;
    }

    /// <summary>Cada erro da spec 058 (seção 3) numa frase curta e na próxima ação.</summary>
    internal static ResultadoFoto FalhaDoEnvio(HttpStatusCode? status, string? erro)
    {
        static ResultadoFoto Recusa(string texto) => new(FalhaDaFoto.Recusada, null, texto);
        return erro switch
        {
            "foto_formato" => Recusa("O servidor não aceitou o formato. Escolha um JPEG, PNG ou GIF."),
            "foto_invalida" or "requisicao_invalida" => Recusa("O servidor não conseguiu ler essa imagem. Salve de novo ou escolha outra."),
            "foto_dimensoes" or "foto_quadros" or "foto_grande_demais" => Recusa("O servidor achou a imagem grande demais. Escolha outra."),
            "foto_bloqueada" => Recusa("A troca de foto desta conta está bloqueada por um tempo. Tente de novo mais tarde."),
            "muitas_fotos_hora" => Recusa("Você trocou de foto muitas vezes. Tente de novo daqui a uma hora."),
            "muitas_fotos_dia" => Recusa("Você trocou de foto muitas vezes hoje. Tente de novo amanhã."),
            "token_recusado" or "conta_invalida" => new(FalhaDaFoto.Temporaria, null, "Sua sessão não vale mais. Entre de novo para trocar a foto."),
            "foto_indisponivel" => new(FalhaDaFoto.SemSuporte),
            "foto_ja_teve" => new(FalhaDaFoto.JaTeve),
            _ => status switch
            {
                HttpStatusCode.NotFound or HttpStatusCode.ServiceUnavailable => new(FalhaDaFoto.SemSuporte),
                HttpStatusCode.RequestEntityTooLarge => Recusa("O servidor achou a imagem grande demais. Escolha outra."),
                _ => new(FalhaDaFoto.Temporaria, null, TextoFotoSemEnvio),
            },
        };
    }

    /// <summary>Status nulo = sem sessão ou sem rede. O corpo é refeito a cada tentativa.</summary>
    async Task<(HttpStatusCode? Status, JsonObject? Json)> ChamarFotoAsync(HttpMethod metodo, string caminho, Func<HttpContent>? corpo, bool inicial = false)
    {
        HttpStatusCode? status = null;
        JsonObject? json = null;
        var conta = ContaId; // o pedido é desta conta: se entrarem com outra no meio, não repete com o token dela
        for (int tentativa = 0; tentativa < 2; tentativa++)
        {
            var token = await AcessoAsync(forcar: tentativa == 1);
            if (token == null || ContaId != conta) return (null, null);
            try
            {
                using var req = new HttpRequestMessage(metodo, _servidor + caminho) { Content = corpo?.Invoke() };
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                if (inicial) req.Headers.Add("X-Streemu-Foto-Inicial", "1");
                using var resp = await _httpFoto.SendAsync(req);
                status = resp.StatusCode;
                try { json = JsonNode.Parse(await resp.Content.ReadAsStringAsync()) as JsonObject; } catch { json = null; }
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException or IOException)
            {
                Log.Info($"Foto: sem resposta do servidor ({e.GetType().Name}).");
                return (null, null);
            }
            if (status != HttpStatusCode.Unauthorized) break;
        }
        return (status, json);
    }
}

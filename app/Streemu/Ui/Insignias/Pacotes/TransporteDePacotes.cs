using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace Streemu.Ui.Insignias.Pacotes;

/// <summary>A resposta do catálogo: <see cref="Texto"/> novo, <see cref="NaoModificado"/> (304) ou nada (falha: sem rede, erro do servidor, 404 sem catálogo).</summary>
internal readonly record struct RespostaDoCatalogo(string? Texto, string? Etag, bool NaoModificado);

/// <summary>
/// O resultado de baixar um pacote. <see cref="Repetir"/> só é verdadeiro para o que pode passar sozinho (sem rede, tempo esgotado, erro 5xx, ou abortado porque a live começou): 403 (bilhete
/// recusado ou vencido), 404, outro 4xx, 429 (limite do Worker: insistir só piora) e corpo acima de 4 MB não melhoram tentando de novo agora.
/// </summary>
internal readonly record struct RespostaDoPacote(byte[]? Bytes, bool Repetir)
{
    public static RespostaDoPacote Ok(byte[] bytes) => new(bytes, false);
    public static RespostaDoPacote Tentar => new(null, true);
    public static RespostaDoPacote Desistir => new(null, false);
}

/// <summary>De onde vêm o catálogo e os pacotes: a rede (<see cref="TransporteHttp"/>) ou uma pasta de teste (<see cref="TransportePasta"/>). Quem chama já está numa thread de fundo.</summary>
internal interface ITransporteDePacotes
{
    /// <summary>Pergunta o catálogo; <paramref name="etag"/> é o da última resposta (o servidor responde 304 vazio se nada mudou).</summary>
    Task<RespostaDoCatalogo> CatalogoAsync(string? etag, CancellationToken ct);

    /// <summary>
    /// Baixa o pacote de hash <paramref name="sha"/> (sem bytes em qualquer falha, dizendo se vale repetir; o motivo vai ao log, nunca a uma janela). <paramref name="bilhete"/> vai em <c>Authorization: Bearer</c> (pacote de
    /// acesso <c>bilhete</c>). <paramref name="devagar"/> = uma insígnia nova durante a live: lê em blocos pequenos com espera entre eles, para quase não pesar na banda da live.
    /// <paramref name="continuar"/> é consultado entre os blocos: falso aborta (a pessoa começou a transmitir no meio do download).
    /// </summary>
    Task<RespostaDoPacote> PacoteAsync(string sha, string? bilhete, bool devagar, Func<bool> continuar, CancellationToken ct);
}

/// <summary>
/// O Worker das insígnias (spec 043, 13.1). O endereço-base é embutido no exe e o servidor nunca manda URL (princípio 1): o app só monta <c>/catalogo.json</c> e <c>/pacotes/&lt;sha256&gt;.pack</c>.
/// Sem redirecionamento (o Worker não redireciona: um 3xx seria sinal de algo errado), tempo limite por pedido e teto de 4 MB lido mesmo que o servidor não diga o tamanho.
/// </summary>
internal sealed class TransporteHttp : ITransporteDePacotes, IDisposable
{
    public const string BasePadrao = "https://insignias.streemu.com.br";
    static readonly TimeSpan TempoDoCatalogo = TimeSpan.FromSeconds(20), TempoDoPacote = TimeSpan.FromSeconds(90), TempoDoPacoteDevagar = TimeSpan.FromMinutes(5);
    const int Bloco = 16 * 1024;
    static readonly TimeSpan EsperaEntreBlocos = TimeSpan.FromMilliseconds(30); // uns 500 KB/s: um pacote de 4 MB leva ~8 s e não disputa a banda da live

    readonly HttpClient _http;
    readonly string _base;

    public TransporteHttp(string? baseUrl = null, HttpMessageHandler? handler = null)
    {
        _base = (baseUrl ?? BasePadrao).TrimEnd('/');
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan }; // o tempo limite é por pedido, com o CancellationToken
    }

    public async Task<RespostaDoCatalogo> CatalogoAsync(string? etag, CancellationToken ct)
    {
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(TempoDoCatalogo);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, _base + "/catalogo.json");
            if (!string.IsNullOrEmpty(etag) && EntityTagHeaderValue.TryParse(etag, out var e)) req.Headers.IfNoneMatch.Add(e);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limite.Token);
            if (resp.StatusCode == HttpStatusCode.NotModified) return new(null, etag, true);
            if (resp.StatusCode != HttpStatusCode.OK) return default;
            var bytes = await LerComTeto(resp, 1024 * 1024, devagar: false, () => true, limite.Token);
            return bytes == null ? default : new(Encoding.UTF8.GetString(bytes), resp.Headers.ETag?.ToString(), false);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException) { return default; }
    }

    public async Task<RespostaDoPacote> PacoteAsync(string sha, string? bilhete, bool devagar, Func<bool> continuar, CancellationToken ct)
    {
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(devagar ? TempoDoPacoteDevagar : TempoDoPacote);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{_base}/pacotes/{sha}.pack");
            if (!string.IsNullOrEmpty(bilhete)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bilhete);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limite.Token);
            if (resp.StatusCode != HttpStatusCode.OK)
            {
                int codigo = (int)resp.StatusCode;
                Util.Log.Info($"Pacotes de insígnias: o servidor respondeu {codigo} para {sha[..8]}….");
                return codigo >= 500 ? RespostaDoPacote.Tentar : RespostaDoPacote.Desistir; // só falha do servidor passa sozinha; 403, 404 e 429 não melhoram insistindo
            }
            var bytes = await LerComTeto(resp, PacoteDeInsignia.Limite, devagar, continuar, limite.Token);
            if (bytes != null) return RespostaDoPacote.Ok(bytes);
            return continuar() ? RespostaDoPacote.Desistir : RespostaDoPacote.Tentar; // nulo com a live no ar = abortado (volta para a fila); nulo sem ela = passou de 4 MB
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            Util.Log.Info($"Pacotes de insígnias: falha ao baixar {sha[..8]}… ({ex.GetType().Name}).");
            return RespostaDoPacote.Tentar;
        }
    }

    /// <summary>Lê o corpo em blocos, parando no teto (mesmo sem Content-Length) e, se pedido, esperando entre os blocos. Nulo se passou do teto ou se <paramref name="continuar"/> mandou parar.</summary>
    static async Task<byte[]?> LerComTeto(HttpResponseMessage resp, int teto, bool devagar, Func<bool> continuar, CancellationToken ct)
    {
        if (resp.Content.Headers.ContentLength is long n && n > teto) return null;
        await using var fluxo = await resp.Content.ReadAsStreamAsync(ct);
        using var memoria = new MemoryStream();
        var bloco = new byte[Bloco];
        int lido;
        while ((lido = await fluxo.ReadAsync(bloco, ct)) > 0)
        {
            if (memoria.Length + lido > teto) return null;
            memoria.Write(bloco, 0, lido);
            if (!continuar()) return null;
            if (devagar) await Task.Delay(EsperaEntreBlocos, ct);
        }
        return memoria.ToArray();
    }

    public void Dispose() => _http.Dispose();
}

/// <summary>
/// Só os testes (<c>STREEMU_TEST_INSIGNIAS_PACOTES=&lt;pasta&gt;</c>): lê <c>catalogo.json</c> e <c>pacotes/&lt;sha&gt;.pack</c> de uma pasta em vez da rede, para provar o app inteiro sem servidor.
/// Não existe em produção (ver <see cref="PacotesDeInsignias"/>).
/// </summary>
internal sealed class TransportePasta(string pasta) : ITransporteDePacotes
{
    public Task<RespostaDoCatalogo> CatalogoAsync(string? etag, CancellationToken ct)
    {
        var arquivo = Path.Combine(pasta, "catalogo.json");
        try
        {
            if (!File.Exists(arquivo)) return Task.FromResult(default(RespostaDoCatalogo));
            var versao = File.GetLastWriteTimeUtc(arquivo).Ticks.ToString();
            return Task.FromResult(versao == etag ? new RespostaDoCatalogo(null, etag, true) : new RespostaDoCatalogo(File.ReadAllText(arquivo), versao, false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Task.FromResult(default(RespostaDoCatalogo)); }
    }

    public Task<RespostaDoPacote> PacoteAsync(string sha, string? bilhete, bool devagar, Func<bool> continuar, CancellationToken ct)
    {
        try
        {
            var arquivo = Path.Combine(pasta, "pacotes", sha + ".pack");
            return Task.FromResult(File.Exists(arquivo) ? RespostaDoPacote.Ok(File.ReadAllBytes(arquivo)) : RespostaDoPacote.Desistir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Task.FromResult(RespostaDoPacote.Tentar); }
    }
}

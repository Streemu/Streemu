using System.Drawing.Imaging;
using System.Net;
using System.Runtime.CompilerServices;
using Streemu.Ui.Avatars;
using Streemu.Util;

[assembly: InternalsVisibleTo("Insignias")] // o teste sem rede da arte inteira (tests/Insignias) usa os ganchos internos abaixo

namespace Streemu.Ui.Insignias;

/// <summary>
/// A arte inteira de uma insígnia, baixada do site no primeiro clique e guardada no disco (spec 042, 8.1; plano T12). O que protege o app:
/// só baixa do endereço embutido (<see cref="EnderecoBase"/>) e só o arquivo que o <see cref="CatalogoDeInsignias"/> decide, nunca um endereço vindo da sala ou do servidor;
/// o pedido é um GET simples (sem conta, token, id da pessoa nem parâmetro) e não segue redirecionamento (um 3xx não pode levar o app a outro domínio);
/// o arquivo só entra no cache depois de passar por todas as conferências (PNG de verdade, até 2 MB, até 2048 px de lado, decodifica inteiro). Qualquer falha devolve nulo.
/// Uso: <c>using var arte = await ArteInteira.ObterAsync(vis.Insignia, ct); if (arte != null) caixa.Image = arte;</c>
/// </summary>
public static class ArteInteira
{
    /// <summary>De onde as artes vêm. Fixo no código: o arquivo é que tem versão no nome (arte nova = arquivo novo), então o cache do site e o nosso nunca ficam velhos.</summary>
    public const string EnderecoBase = "https://www.streemu.com.br/insignias/";

    const int MaxBytes = 2 * 1024 * 1024, MaxLado = 2048;
    static readonly TimeSpan TempoLimitePadrao = TimeSpan.FromSeconds(10);

    // ---- ganchos só dos testes (tests/Insignias): nada de rede de verdade, pasta própria e tempo curto

    /// <summary>Troca a rede por uma de mentira.</summary>
    internal static HttpMessageHandler? HandlerDeTeste;
    /// <summary>Pasta do cache no lugar da padrão (nulo = a padrão).</summary>
    internal static string? PastaDoCacheDeTeste;
    /// <summary>Tempo limite do download inteiro (10 s no app; o teste encurta para não esperar).</summary>
    internal static TimeSpan TempoLimite = TempoLimitePadrao;

    static readonly Lazy<HttpClient> ClientePadrao = new(() =>
    {
        // sem redirecionamento: o arquivo vem direto do endereço embutido; um 3xx é falha, não um passeio por outro domínio
        var cliente = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan }; // o tempo limite é nosso, do download inteiro
        cliente.DefaultRequestHeaders.UserAgent.ParseAdd("Streemu");
        return cliente;
    });

    // Quem baixa é uma Task por arquivo, compartilhada por quem pediu ao mesmo tempo: dois cliques seguidos não fazem dois downloads nem dois renames sobre o mesmo arquivo.
    // A Task entrega só os BYTES já conferidos: cada chamador decodifica o seu próprio Bitmap (o dono dele dá o Dispose), em vez de dividir um objeto só.
    static readonly object Porta = new();
    static readonly Dictionary<string, Task<byte[]?>> EmAndamento = new();

    /// <summary>
    /// A arte inteira da insígnia: do cache, ou baixada do site no primeiro pedido. Nulo em qualquer falha (id que o catálogo não conhece, sem rede, 404, arquivo ruim,
    /// tempo esgotado, pedido cancelado), com uma linha curta no log e nenhuma exceção. Quem recebe o bitmap é dono dele (Dispose).
    /// </summary>
    public static async Task<Bitmap?> ObterAsync(string? id, CancellationToken ct = default)
    {
        string? arquivo = CatalogoDeInsignias.ArquivoDaArteInteira(id);
        if (arquivo == null) return null; // id fora do catálogo nunca faz pedido
        try
        {
            string? pasta = PastaDoCache();
            if (pasta != null && await Task.Run(() => LerDoCache(pasta, arquivo), ct) is { } doCache) return doCache;
            Task<byte[]?> baixando;
            lock (Porta)
            {
                if (!EmAndamento.TryGetValue(arquivo, out baixando!))
                {
                    baixando = Task.Run(() => BaixarEGuardarAsync(arquivo, pasta));
                    EmAndamento[arquivo] = baixando;
                }
            }
            byte[]? bytes = await baixando.WaitAsync(ct); // quem desiste de esperar não derruba o download dos outros
            return bytes == null ? null : await Task.Run(() => Decodificar(bytes), ct);
        }
        catch (Exception e) // inclui o cancelamento: o cartão que fechou antes da arte chegar não precisa de aviso
        {
            if (e is not OperationCanceledException) Registrar(arquivo, e.GetType().Name);
            return null;
        }
    }

    static string? PastaDoCache()
    {
        if (PastaDoCacheDeTeste != null) return PastaDoCacheDeTeste;
        if (Environment.GetEnvironmentVariable("STREEMU_NOSTATE") == "1") return null; // sem estado em disco: a arte só vive em memória e baixa de novo no próximo clique
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_DIR") is string teste) return Path.Combine(teste, "cache", "insignias"); // teste nunca mistura com o cache de verdade
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Streemu", "cache", "insignias");
    }

    /// <summary>O arquivo do cache decodificado, ou nulo. Arquivo corrompido (disco, meia gravação de uma versão antiga) conta como ausente: é apagado e baixa de novo.</summary>
    static Bitmap? LerDoCache(string pasta, string arquivo)
    {
        string caminho = Path.Combine(pasta, arquivo);
        try
        {
            if (!File.Exists(caminho)) return null;
            var bitmap = Decodificar(File.ReadAllBytes(caminho));
            if (bitmap != null) return bitmap;
            Registrar(arquivo, "arquivo do cache estragado");
            File.Delete(caminho);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Registrar(arquivo, "cache ilegível"); }
        return null;
    }

    static async Task<byte[]?> BaixarEGuardarAsync(string arquivo, string? pasta)
    {
        try
        {
            byte[]? bytes = await BaixarAsync(arquivo);
            if (bytes == null) return null;
            using (var teste = Decodificar(bytes)) // confere antes de guardar: o que não passa não vai ao cache
            {
                if (teste == null) { Registrar(arquivo, "arquivo recebido não é um PNG aceito"); return null; }
            }
            if (pasta != null) Guardar(pasta, arquivo, bytes);
            return bytes;
        }
        catch (Exception e)
        {
            Registrar(arquivo, e.GetType().Name);
            return null;
        }
        finally
        {
            lock (Porta) EmAndamento.Remove(arquivo);
        }
    }

    static async Task<byte[]?> BaixarAsync(string arquivo)
    {
        using var limite = new CancellationTokenSource(TempoLimite); // vale para o download inteiro, não só para a primeira resposta
        HttpClient cliente = HandlerDeTeste is { } h ? new HttpClient(h, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan } : ClientePadrao.Value;
        try
        {
            using var pedido = new HttpRequestMessage(HttpMethod.Get, EnderecoBase + arquivo);
            using var resposta = await cliente.SendAsync(pedido, HttpCompletionOption.ResponseHeadersRead, limite.Token);
            if (resposta.StatusCode != HttpStatusCode.OK) { Registrar(arquivo, "HTTP " + (int)resposta.StatusCode); return null; }
            if (resposta.Content.Headers.ContentLength > MaxBytes) { Registrar(arquivo, "arquivo grande demais"); return null; }
            using var corpo = await resposta.Content.ReadAsStreamAsync(limite.Token);
            using var inteiro = new MemoryStream();
            var bloco = new byte[16 * 1024];
            int n;
            while ((n = await corpo.ReadAsync(bloco, limite.Token)) > 0)
            {
                if (inteiro.Length + n > MaxBytes) { Registrar(arquivo, "arquivo grande demais"); return null; } // o servidor pode não avisar o tamanho: para de ler ao passar do teto
                inteiro.Write(bloco, 0, n);
            }
            return inteiro.ToArray();
        }
        catch (OperationCanceledException) { Registrar(arquivo, "tempo esgotado"); return null; }
        catch (HttpRequestException) { Registrar(arquivo, "sem conexão"); return null; }
        finally { if (HandlerDeTeste != null) cliente.Dispose(); }
    }

    /// <summary>
    /// Os bytes viram um Bitmap, ou nulo. O formato vem dos bytes (não do nome nem do Content-Type), o PNG tem de estar inteiro e o tamanho é lido do cabeçalho ANTES de decodificar
    /// (uma imagem de 60000 px de lado não pode estourar a memória). Mesmas regras do <see cref="AvatarDecoder"/>, mas aqui a imagem inteira é mantida, e não o recorte redondo do avatar.
    /// </summary>
    static Bitmap? Decodificar(byte[] dados)
    {
        if (dados.Length == 0 || dados.Length > MaxBytes || AvatarFormatDetector.Detect(dados) != AvatarFormat.Png || !TemFim(dados)) return null;
        try
        {
            using (var cabecalho = new MemoryStream(dados))
            using (var sonda = Image.FromStream(cabecalho, false, false)) // só o cabeçalho: dá o tamanho sem decodificar os pixels
                if (sonda.Width <= 0 || sonda.Height <= 0 || Math.Max(sonda.Width, sonda.Height) > MaxLado) return null;
            using var fluxo = new MemoryStream(dados);
            using var origem = Image.FromStream(fluxo, false, true);
            var copia = new Bitmap(origem.Width, origem.Height, PixelFormat.Format32bppPArgb); // o Bitmap decodificado fica preso ao fluxo; a cópia é livre
            using (var g = Graphics.FromImage(copia)) g.DrawImage(origem, 0, 0, origem.Width, origem.Height);
            return copia;
        }
        catch (Exception e) when (e is ArgumentException or OutOfMemoryException or System.Runtime.InteropServices.ExternalException or InvalidOperationException) { return null; }
    }

    /// <summary>O GDI+ aceita PNG cortado e devolve metade da imagem sem avisar: o IEND perto do fim prova que o arquivo veio inteiro (mesma conferência do avatar).</summary>
    static bool TemFim(byte[] d)
    {
        ReadOnlySpan<byte> iend = "IEND"u8;
        for (int i = d.Length - iend.Length; i >= Math.Max(0, d.Length - 16); i--)
            if (d.AsSpan(i, iend.Length).SequenceEqual(iend)) return true;
        return false;
    }

    /// <summary>Grava num temporário e renomeia (nunca fica um PNG pela metade) e apaga a versão anterior da mesma insígnia. Falha ao gravar não derruba nada: a arte aparece, só não fica guardada.</summary>
    static void Guardar(string pasta, string arquivo, byte[] bytes)
    {
        string temporario = Path.Combine(pasta, $"{arquivo}.{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(pasta);
            File.WriteAllBytes(temporario, bytes);
            File.Move(temporario, Path.Combine(pasta, arquivo), overwrite: true);
            ApagarVersoesAnteriores(pasta, arquivo);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Registrar(arquivo, "não consegui guardar no disco");
            try { File.Delete(temporario); } catch (Exception) { /* já falhou uma vez; o próximo clique tenta de novo */ }
        }
    }

    /// <summary><c>mumu-convencida-1.png</c> apaga <c>mumu-convencida-0.png</c>, <c>-2.png</c> etc.: arte nova é arquivo novo, e a velha não tem mais quem a peça.</summary>
    static void ApagarVersoesAnteriores(string pasta, string arquivo)
    {
        // temporário de uma gravação que o app não terminou (caiu entre gravar e renomear): ninguém mais vai renomeá-lo
        foreach (string tmp in Directory.GetFiles(pasta, arquivo + ".*.tmp"))
            try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* em uso agora: sai na próxima */ }
        int corte = arquivo.LastIndexOf('-');
        if (corte <= 0) return;
        string prefixo = arquivo[..(corte + 1)]; // "mumu-convencida-"
        foreach (string caminho in Directory.GetFiles(pasta, prefixo + "*.png"))
        {
            string nome = Path.GetFileName(caminho);
            if (nome == arquivo) continue;
            var versao = nome[prefixo.Length..^".png".Length];
            if (versao.Length == 0 || !versao.All(char.IsAsciiDigit)) continue; // outro nome que só começa igual: não é versão desta insígnia
            try { File.Delete(caminho); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* em uso agora: sai na próxima */ }
        }
    }

    /// <summary>Uma linha curta no log: o arquivo e o motivo, sem endereço completo nem IP.</summary>
    static void Registrar(string arquivo, string motivo) => Log.Info($"Insígnia: arte inteira {arquivo} indisponível ({motivo}).");
}

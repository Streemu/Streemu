using System.Text.RegularExpressions;
using Streemu.Util;

namespace Streemu.Ui.Avatars;

/// <summary>
/// As fotos de perfil guardadas no servidor (spec 058): <c>GET /fotos/&lt;id&gt;/m|g</c>, sem credencial. Baixa em fundo (2 por vez), com tamanho e prazo limitados, confere
/// os bytes no decodificador e guarda no disco pelo id (o id muda quando a foto muda, então a cópia nunca envelhece). Falha não é erro: tenta de novo depois.
/// O id e o endereço nunca vão para o log.
/// Uso: <c>var img = fotos.Pegar(id); fotos.Chegou += id => ...;</c> (nulo = ainda não chegou).
/// </summary>
public sealed partial class FotosDoServidor
{
    public const long TetoDoDisco = 40L * 1024 * 1024;
    [GeneratedRegex("^[0-9a-f]{32}$")] private static partial Regex Id();

    public static bool IdValido(string? id) => id != null && Id().IsMatch(id);

    readonly string _servidor;
    readonly string? _pasta;
    readonly AvatarCache _cache;
    readonly HttpClient _http;
    readonly Func<bool> _podeAnimar;
    readonly SemaphoreSlim _vagas = new(2, 2);
    readonly object _gate = new();
    readonly HashSet<string> _emCurso = new();
    readonly Dictionary<string, (int Falhas, DateTime Depois)> _falhas = new();
    /// <summary>Ids cuja grande já se sabe se é parada (ou já virou a animação): não perguntar de novo.</summary>
    readonly HashSet<string> _animacaoResolvida = new();
    /// <summary>Ids cuja cópia em disco foi apagada: um download que ainda estava no ar não a grava de volta.</summary>
    readonly HashSet<string> _apagados = new();

    /// <summary>A foto deixou de ser usada (trocada, removida, amigo saiu): a cópia em disco sai. A da memória fica até a nova chegar.</summary>
    public void ApagarCopia(string id)
    {
        if (!IdValido(id)) return;
        lock (_gate) _apagados.Add(id);
        foreach (var parte in (string[])["m", "g", "parada"]) Esquecer(id, parte);
    }

    /// <summary>A foto voltou a ser usada: pode ser gravada de novo.</summary>
    public void Querer(string id) { lock (_gate) _apagados.Remove(id); }

    /// <param name="podeAnimar">Falso durante a live: o GIF (até 5 MB para decodificar) espera.</param>
    public FotosDoServidor(string servidor, string? pasta, AvatarCache cache, HttpMessageHandler? handler = null, Func<bool>? podeAnimar = null)
    {
        _servidor = servidor.TrimEnd('/');
        _pasta = pasta;
        _cache = cache;
        _podeAnimar = podeAnimar ?? (() => true);
        _http = handler == null ? new HttpClient(new SocketsHttpHandler { MaxAutomaticRedirections = 3 }) : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = Timeout.InfiniteTimeSpan;
    }

    /// <summary>Em thread de fundo: a foto deste id ficou pronta (ou ganhou a animação).</summary>
    public event Action<string>? Chegou;

    /// <summary>A foto pronta, ou nulo (e pede em fundo). Barato o bastante para chamar ao desenhar.</summary>
    public AvatarImage? Pegar(string id)
    {
        if (!IdValido(id)) return null;
        var imagem = _cache.Get("foto:" + id);
        bool falta = imagem == null;
        lock (_gate)
        {
            if (!falta && _animacaoResolvida.Contains(id)) return imagem;
            if (!falta && !_podeAnimar()) return imagem;
            if (_falhas.TryGetValue(id, out var f) && DateTime.UtcNow < f.Depois) return imagem;
            if (!_emCurso.Add(id)) return imagem;
        }
        _ = Task.Run(() => CarregarAsync(id));
        return imagem;
    }

    async Task CarregarAsync(string id)
    {
        bool ok = false;
        try
        {
            await _vagas.WaitAsync();
            try
            {
                if (_cache.Get("foto:" + id) == null)
                {
                    var mini = await BaixarAsync(id, "m");
                    var load = mini == null ? null : AvatarDecoder.Load(mini, AvatarOrigin.Remote, FotoDePerfil.LadoMini);
                    if (load?.Image == null) { Esquecer(id, "m"); return; }
                    _cache.Put("foto:" + id, load.Image);
                    Chegou?.Invoke(id);
                }
                ok = !_podeAnimar() || await AnimarAsync(id);
            }
            finally { _vagas.Release(); }
        }
        catch (Exception e) { Log.Info($"Foto de um amigo não carregou ({e.GetType().Name}); tento de novo depois."); }
        finally
        {
            lock (_gate)
            {
                _emCurso.Remove(id);
                if (ok) _falhas.Remove(id);
                else
                {
                    int n = _falhas.TryGetValue(id, out var f) ? f.Falhas + 1 : 1;
                    _falhas[id] = (n, DateTime.UtcNow + TimeSpan.FromSeconds(n == 1 ? 30 : n == 2 ? 120 : 600));
                }
            }
        }
    }

    /// <summary>A mini é sempre parada: pergunta o tipo da grande e, se é GIF, baixa e troca a imagem pela animada (as regras de quando animar são as de sempre).</summary>
    async Task<bool> AnimarAsync(string id)
    {
        string? marca = _pasta == null ? null : Path.Combine(_pasta, id + ".parada");
        if (marca != null && File.Exists(marca)) { Renovar(marca); Resolvida(id); return true; }
        if (!Existe(id, "g"))
        {
            using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            using var pedido = new HttpRequestMessage(HttpMethod.Head, Endereco(id, "g"));
            try
            {
                using var r = await _http.SendAsync(pedido, prazo.Token);
                if (!r.IsSuccessStatusCode) return false;
                if (r.Content.Headers.ContentType?.MediaType != "image/gif")
                {
                    Gravar(id, marca, []);
                    Resolvida(id);
                    return true;
                }
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException) { return false; }
        }
        var bytes = await BaixarAsync(id, "g");
        if (bytes == null) return false;
        if (AvatarFormatDetector.Detect(bytes) == AvatarFormat.Gif)
        {
            var load = GifAnimado.Conferir(bytes, out int w, out int h, out _) != null && w <= FotoDePerfil.LadoGif && h <= FotoDePerfil.LadoGif
                ? AvatarDecoder.Load(bytes, AvatarOrigin.LocalFile) : null;
            if (load?.Squares != null) foreach (var q in load.Squares) q.Dispose();
            if (load?.Image == null) { Esquecer(id, "g"); return false; }
            _cache.Put("foto:" + id, load.Image);
            Chegou?.Invoke(id);
        }
        Resolvida(id);
        return true;
    }

    void Resolvida(string id) { lock (_gate) _animacaoResolvida.Add(id); }

    string Endereco(string id, string parte) => $"{_servidor}/fotos/{id}/{parte}";
    bool Existe(string id, string parte) => _pasta != null && File.Exists(Path.Combine(_pasta, $"{id}.{parte}"));

    /// <summary>Os bytes de uma das partes (disco, depois rede), ou nulo se falhou, passou do teto ou demorou. Nunca lança por rede.</summary>
    public async Task<byte[]?> BaixarAsync(string id, string parte, CancellationToken cancelar = default)
    {
        if (!IdValido(id)) return null;
        int teto = parte == "m" ? FotoDePerfil.MiniMaxBytes : FotoDePerfil.GifMaxBytes;
        string? arquivo = _pasta == null ? null : Path.Combine(_pasta, $"{id}.{parte}");
        try
        {
            if (arquivo != null && File.Exists(arquivo) && new FileInfo(arquivo).Length <= teto) { Renovar(arquivo); return await File.ReadAllBytesAsync(arquivo, cancelar); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        using var prazo = CancellationTokenSource.CreateLinkedTokenSource(cancelar);
        prazo.CancelAfter(TimeSpan.FromSeconds(parte == "m" ? 8 : 30));
        try
        {
            using var r = await _http.GetAsync(Endereco(id, parte), HttpCompletionOption.ResponseHeadersRead, prazo.Token);
            if (!r.IsSuccessStatusCode || r.Content.Headers.ContentLength > teto) return null;
            using var corpo = await r.Content.ReadAsStreamAsync(prazo.Token);
            using var saida = new MemoryStream();
            var balde = new byte[32 * 1024];
            int n;
            while ((n = await corpo.ReadAsync(balde, prazo.Token)) > 0)
            {
                if (saida.Length + n > teto) return null;
                saida.Write(balde, 0, n);
            }
            var bytes = saida.ToArray();
            Gravar(id, arquivo, bytes);
            return bytes;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException) { return null; }
    }

    // o que se usa não vence nos 90 dias da limpeza (Manutencao.LimparAvatares); no máximo uma escrita por dia
    static void Renovar(string arquivo)
    {
        try { if (DateTime.UtcNow - File.GetLastWriteTimeUtc(arquivo) > TimeSpan.FromDays(1)) File.SetLastWriteTimeUtc(arquivo, DateTime.UtcNow); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    void Gravar(string id, string? arquivo, byte[] bytes)
    {
        if (arquivo == null) return;
        lock (_gate) if (_apagados.Contains(id)) return;
        try
        {
            Directory.CreateDirectory(_pasta!);
            AvatarStore.Gravar(arquivo, bytes);
            var arquivos = new DirectoryInfo(_pasta!).GetFiles().OrderByDescending(f => f.LastWriteTimeUtc).ToList();
            long soma = 0;
            foreach (var f in arquivos) if ((soma += f.Length) > TetoDoDisco) f.Delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    void Esquecer(string id, string parte)
    {
        if (_pasta == null) return;
        try { File.Delete(Path.Combine(_pasta, $"{id}.{parte}")); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

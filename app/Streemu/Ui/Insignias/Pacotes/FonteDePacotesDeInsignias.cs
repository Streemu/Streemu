using System.Security.Cryptography;
using Streemu.Util;

namespace Streemu.Ui.Insignias.Pacotes;

/// <summary>
/// A fonte da spec 043 (passo 2): a lista, o nome, a frase e a raridade vêm do catálogo assinado, e a arte, do pacote baixado. Por insígnia, <b>sem pacote válido na memória cai na
/// <see cref="IFonteDeInsignias"/> de reserva</b> (a embutida), e sem catálogo tudo é da reserva: desligar, perder a rede ou pegar um pacote estragado nunca deixa a insígnia sem arte.
/// <para>O mais importante: <see cref="Catalogo"/>, <see cref="Manifesto"/> e <see cref="Arquivo"/> são chamados da <b>thread da interface</b> (a WebView2 pede cada arquivo ali) e só
/// olham a memória. Disco, hash e rede ficam em <see cref="AplicarCatalogo"/>/<see cref="CarregarPacote"/>, chamados de uma thread de fundo (princípio 5 da spec). Os pacotes
/// conferidos ficam na memória até <see cref="LimiteDeMemoria"/> (o mais antigo sai primeiro; quem sai volta sozinho, em fundo, no próximo pedido).</para>
/// </summary>
internal sealed class FonteDePacotesDeInsignias : IFonteDeInsignias
{
    public const long LimiteDeMemoria = 64L * 1024 * 1024;

    sealed class NaMemoria(PacoteDeInsignia pacote, string? manifesto) { public PacoteDeInsignia Pacote = pacote; public string? Manifesto = manifesto; public long Uso; }

    readonly IFonteDeInsignias _reserva;
    readonly CacheDePacotes _cache;
    readonly ECDsa? _chave;
    readonly Action<string>? _recarregar;
    readonly object _trava = new();
    readonly Dictionary<string, NaMemoria> _memoria = new(StringComparer.Ordinal); // por hash do pacote
    readonly HashSet<string> _servidos = new(StringComparer.Ordinal); // hashes de pacote já anunciados no log
    public static readonly TimeSpan EsperaAposFalha = TimeSpan.FromSeconds(60);
    readonly Dictionary<string, DateTime> _tentouEm = new(StringComparer.Ordinal); // sha -> última tentativa de recarga a partir de um pedido da página
    readonly HashSet<string> _arquivosPedidos = new(StringComparer.Ordinal);
    long _relogio;
    long _versaoAceita = -1; // -1 = ainda não lida do disco
    CatalogoDePacotes? _catalogo;
    IReadOnlyList<InsigniaDoCatalogo> _lista;
    Dictionary<string, EntradaDoCatalogo> _porId = new(StringComparer.Ordinal);

    /// <param name="chave">A chave pública do catálogo; nula = sem catálogo = tudo da reserva.</param>
    /// <param name="recarregar">Chamado com o hash quando <see cref="Arquivo"/> acha o pacote só no cache (saiu da memória): quem chama põe <see cref="CarregarPacote"/> numa thread de fundo. Nulo = não recarrega.</param>
    public FonteDePacotesDeInsignias(IFonteDeInsignias reserva, CacheDePacotes cache, ECDsa? chave, Action<string>? recarregar = null)
    {
        _reserva = reserva; _cache = cache; _chave = chave; _recarregar = recarregar;
        _lista = reserva.Catalogo();
    }

    /// <summary>Sem chave pública não há catálogo: o app nem pergunta à rede.</summary>
    public bool TemChave => _chave != null;

    /// <summary>O cache em disco que esta fonte lê (o baixador grava no mesmo, para os dois usarem a mesma trava).</summary>
    public CacheDePacotes Cache => _cache;

    /// <summary>A insígnia tem pacote válido aberto na memória, ou seja, <see cref="Arquivo"/> serve dele e não da reserva.</summary>
    public bool TemPacoteDe(string id) { lock (_trava) return _porId.TryGetValue(id, out var e) && _memoria.ContainsKey(e.PacoteSha); }

    /// <summary>
    /// O que identifica a arte em uso: o hash do pacote e o da miniatura de cada insígnia com pacote aberto na memória. Muda quando chega um pacote (ou um pacote novo de um id já conhecido), e é o que faz a página
    /// reler a arte; só lê memória, sem disco. Vazio sem pacote nenhum.
    /// </summary>
    public string ImpressaoDaArte()
    {
        lock (_trava)
            return string.Join(",", _porId.Where(p => _memoria.ContainsKey(p.Value.PacoteSha)).OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => p.Key + "=" + p.Value.PacoteSha + "/" + p.Value.MiniaturaSha));
    }

    /// <summary>O pacote já está aberto na memória (sem tocar o disco).</summary>
    public bool TemNaMemoria(string sha) { lock (_trava) return _memoria.ContainsKey(sha); }

    /// <summary>O catálogo conferido em uso, ou nulo (sem chave, sem catálogo ou assinatura que não bate).</summary>
    public CatalogoDePacotes? CatalogoAtual { get { lock (_trava) return _catalogo; } }

    /// <summary>
    /// Confere a assinatura do envelope e, se vale, passa a usá-lo (e o guarda no cache para abrir sem rede). Falso, sem alterar nada, se não há chave, a assinatura não bate, o formato é
    /// desconhecido ou a versão é <b>mais velha</b> que a em uso (um catálogo velho e assinado, reenviado, não faz a arte voltar atrás). Mesma versão passa (é o mesmo catálogo).
    /// Disco: só de fundo.
    /// </summary>
    public bool AplicarCatalogo(string? envelope, bool guardar = true)
    {
        if (_chave == null) return false;
        var novo = CatalogoAssinado.Ler(envelope, _chave, out var motivo);
        if (novo == null)
        {
            // A cópia do disco pode ser de outra chave (sobra de um teste com --gerar-pacote-teste): o aviso diz que é a cópia, e ela sai do disco para não acusar de novo a cada abertura.
            // O catálogo que vem da rede não passa por aqui com guardar falso, então nunca apaga o que acabou de chegar.
            if (!guardar) { Log.Info($"Pacotes de insígnias: o catálogo guardado no disco foi descartado ({motivo}); vale o da rede."); _cache.ApagarCatalogo(); }
            else Log.Info($"Pacotes de insígnias: catálogo ignorado ({motivo}).");
            return false;
        }
        // Contra o replay: um catálogo antigo continua com assinatura válida para sempre, e quem o reenviasse (ou um disco restaurado de backup) esconderia as insígnias novas e traria de volta
        // pacotes trocados. Por isso o app guarda a MAIOR versão já aceita (no disco, à parte da cópia do catálogo, que pode sumir) e recusa menor; igual é o mesmo catálogo e passa.
        if (_versaoAceita < 0) _versaoAceita = _cache.LerVersaoAceita();
        long maxima;
        lock (_trava) maxima = Math.Max(_versaoAceita, _catalogo?.Versao ?? 0);
        if (novo.Versao < maxima) { Log.Info($"Pacotes de insígnias: catálogo mais velho ({novo.Versao}) que o já aceito ({maxima}); ignorado."); return false; }
        lock (_trava)
        {
            _catalogo = novo;
            Reconstruir();
        }
        if (novo.Versao > _versaoAceita) { _versaoAceita = novo.Versao; _cache.GravarVersaoAceita(novo.Versao); }
        if (guardar && envelope != null) _cache.GravarCatalogo(envelope);
        return true;
    }

    /// <summary>
    /// Abre o último catálogo guardado e carrega para a memória os pacotes que já estão no cache (o do catálogo atual, do hash conferido de novo). É o que deixa o app abrir sem rede.
    /// Disco e hash: de fundo.
    /// </summary>
    public void CarregarDoCache()
    {
        if (_chave == null || _cache.LerCatalogo() is not { } envelope || !AplicarCatalogo(envelope, guardar: false)) return;
        foreach (var e in (CatalogoAtual?.Insignias ?? []).ToList())
            if (_cache.Tem(e.PacoteSha)) CarregarPacote(e.PacoteSha);
    }

    /// <summary>
    /// Lê o pacote do cache (que confere o hash de novo e apaga o que não bate), abre o formato e o põe na memória, valendo a partir daí para <see cref="Arquivo"/>. Só pacote de um hash
    /// que está no catálogo em uso. Falso se não deu (ausente, estragado, fora do catálogo). Disco e hash: de fundo.
    /// </summary>
    public bool CarregarPacote(string sha)
    {
        EntradaDoCatalogo? entrada;
        lock (_trava) entrada = _catalogo?.Insignias.FirstOrDefault(e => e.PacoteSha == sha);
        if (entrada == null) return false;
        var bytes = _cache.Ler(sha);
        if (bytes == null) return false;
        var pacote = PacoteDeInsignia.Ler(bytes, out var motivo);
        if (pacote == null) { Log.Info($"Pacotes de insígnias: o pacote de {entrada.Id} não abre ({motivo}); fica a embutida."); return false; }
        string? manifesto = pacote.Arquivo("manifest.json") is { } m ? System.Text.Encoding.UTF8.GetString(m) : null;
        lock (_trava)
        {
            _tentouEm.Remove(sha);
            _memoria[sha] = new NaMemoria(pacote, manifesto) { Uso = ++_relogio };
            Despejar(sha);
            Reconstruir();
        }
        Log.Info($"Pacotes de insígnias: carreguei o pacote de {entrada.Id} ({bytes.Length / 1024} KB).");
        return true;
    }

    public IReadOnlyList<InsigniaDoCatalogo> Catalogo() { lock (_trava) return _lista; }

    public string? Manifesto(string id)
    {
        if (PacoteDe(id) is { } m) return m.Manifesto;
        return _reserva.Manifesto(id);
    }

    public byte[]? Arquivo(string id, string nome)
    {
        if (!PacoteDeInsignia.NomeValido(nome)) return null; // o nome vem da página: nunca chega ao pacote nem à reserva sem passar por aqui
        if (PacoteDe(id) is { } m)
        {
            bool primeiro; lock (_trava) primeiro = _arquivosPedidos.Add(id + "/" + m.Pacote.Tamanho);
            if (primeiro) Log.Info($"Pacotes de insígnias: a página pediu arquivos de {id} ao pacote (primeiro: {nome})."); // prova de que a WebView2 lê do pacote
            // a miniatura do fichário de uma insígnia sem camadas é a arte pequena embutida; o pacote não a traz, e só ela cai na reserva (o resto nunca cai: o pacote é a verdade do arquivo)
            return m.Pacote.Arquivo(nome) ?? (nome == FonteEmbutidaDeInsignias.NomeDaMiniatura ? _reserva.Arquivo(id, nome) : null);
        }
        return _reserva.Arquivo(id, nome);
    }

    /// <summary>
    /// A arte do rosto da insígnia para o Perfil web (C#, não a WebView2): o arquivo que o manifesto do pacote indica em <c>insignia</c> (padrão <c>insignia-128.png</c>), ou nulo se a insígnia não tem pacote
    /// na memória ou o pacote não traz o arquivo. Só memória. Não grava a linha "a página pediu arquivos" (ela prova que a WebView2 lê do pacote); a daqui sai no máximo uma vez por insígnia e pacote.
    /// </summary>
    public byte[]? ArteDoRosto(string id)
    {
        if (PacoteDe(id) is not { } m) return null;
        string nome = "insignia-128.png";
        try
        {
            if (m.Manifesto != null && System.Text.Json.Nodes.JsonNode.Parse(m.Manifesto) is System.Text.Json.Nodes.JsonObject o
                && o["insignia"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var indicado) && PacoteDeInsignia.NomeValido(indicado))
                nome = indicado;
        }
        catch (System.Text.Json.JsonException) { /* manifesto torto: vale o nome padrão */ }
        var bytes = m.Pacote.Arquivo(nome);
        if (bytes == null) return null;
        bool primeiro; lock (_trava) primeiro = _arquivosPedidos.Add("rosto:" + id + "/" + m.Pacote.Tamanho);
        if (primeiro) Log.Info($"Pacotes de insígnias: o perfil web leu a arte de {id} do pacote.");
        return bytes;
    }

    /// <summary>O pacote na memória da insígnia, ou nulo. Se o pacote está no cache mas saiu da memória, pede a volta em fundo e esta chamada ainda usa a reserva.</summary>
    NaMemoria? PacoteDe(string id)
    {
        string? faltou = null;
        lock (_trava)
        {
            if (_porId.TryGetValue(id, out var entrada))
            {
                if (_memoria.TryGetValue(entrada.PacoteSha, out var m))
                {
                    m.Uso = ++_relogio;
                    if (_servidos.Add(entrada.PacoteSha)) Log.Info($"Pacotes de insígnias: servindo {id} do pacote (uma vez por pacote)."); // prova no log de que a arte não é a embutida; a trava é curta e o log não bloqueia
                    return m;
                }
                faltou = entrada.PacoteSha;
            }
        }
        if (faltou != null && _recarregar != null && PrecisaTentarDeNovo(faltou)) _recarregar(faltou); // sem tocar o disco: quem recarrega confere se o arquivo existe, em fundo
        return null;
    }

    /// <summary>
    /// Há um pedido de recarga em curso ou que falhou há menos de <see cref="EsperaAposFalha"/>? Então não dispara outro: sem isto, um pacote que nunca existe no cache (ainda não baixou)
    /// dispararia uma tarefa de fundo a cada arquivo que a página pede. Marca a tentativa agora; <see cref="CarregarPacote"/> limpa a marca quando dá certo (e um download novo chega por ele).
    /// </summary>
    bool PrecisaTentarDeNovo(string sha)
    {
        lock (_trava)
        {
            var agora = DateTime.UtcNow;
            if (_tentouEm.TryGetValue(sha, out var antes) && agora - antes < EsperaAposFalha) return false;
            _tentouEm[sha] = agora;
            return true;
        }
    }

    /// <summary>Tira da memória os pacotes mais antigos até caber em <see cref="LimiteDeMemoria"/>, menos <paramref name="manter"/>. Sob a trava.</summary>
    void Despejar(string manter)
    {
        long total = _memoria.Values.Sum(m => (long)m.Pacote.Tamanho);
        foreach (var par in _memoria.Where(p => p.Key != manter).OrderBy(p => p.Value.Uso).ToList())
        {
            if (total <= LimiteDeMemoria) break;
            _memoria.Remove(par.Key);
            total -= par.Value.Pacote.Tamanho;
        }
    }

    /// <summary>
    /// Refaz a lista e o índice por id. Cada insígnia do catálogo com pacote na memória mostra os dados do catálogo (assinados); sem pacote válido, mostra a da reserva se ela tem
    /// o id (nome, frase e raridade daquela arte embutida); se a reserva não tem, entra só com o nome e a frase do catálogo e sem raridade (só o cartão, sem insígnia grande).
    /// As da reserva que o catálogo não traz continuam na lista (a reserva só sai no passo 6 da spec). Sob a trava.
    /// </summary>
    void Reconstruir()
    {
        var reserva = _reserva.Catalogo();
        if (_catalogo == null) { _lista = reserva; _porId = new(StringComparer.Ordinal); return; }
        var daReserva = reserva.ToDictionary(i => i.Id, StringComparer.Ordinal);
        var lista = new List<InsigniaDoCatalogo>();
        var porId = new Dictionary<string, EntradaDoCatalogo>(StringComparer.Ordinal);
        foreach (var e in _catalogo.Insignias)
        {
            porId[e.Id] = e;
            if (_memoria.ContainsKey(e.PacoteSha)) lista.Add(new InsigniaDoCatalogo(e.Id, e.Nome, e.Frase, e.Raridade, e.Dica, e.Secreta, e.Raridade, e.Especial));
            else lista.Add(daReserva.TryGetValue(e.Id, out var r) ? r with { Dica = e.Dica, Secreta = e.Secreta, RaridadeDoCatalogo = e.Raridade, Especial = e.Especial } : new InsigniaDoCatalogo(e.Id, e.Nome, e.Frase, null, e.Dica, e.Secreta, e.Raridade, e.Especial));
        }
        lista.AddRange(reserva.Where(r => !porId.ContainsKey(r.Id)));
        _lista = lista;
        _porId = porId;
    }
}

using System.Security.Cryptography;
using Streemu.Util;

namespace Streemu.Ui.Insignias.Pacotes;

/// <summary>O que a conta tem para o baixador (<c>GET /conta/insignia</c>): os ids de itens, a insígnia em uso e os bilhetes (um por insígnia que a conta pode baixar; spec 043, 7.2 e 13.4).</summary>
internal sealed record PosseDePacotes(IReadOnlyCollection<string> Itens, string? EmUso, IReadOnlyDictionary<string, string> Bilhetes);

/// <summary>
/// A ligação dos pacotes com o app (spec 043, passo 2): cria a fonte, o cache e o baixador e dá o compasso das releituras. Tudo atrás da chave por conta da 0.7.0 (<see cref="Insignias07"/>; <c>STREEMU_TEST_FICHARIO=1</c> em teste) até o passo 6 ligar
/// para todos; desligado, <see cref="CriarFonteInicial"/> devolve a fonte embutida e nada mais acontece (comportamento idêntico ao de antes).
/// </summary>
internal static class PacotesDeInsignias
{
    /// <summary>
    /// A chave pública do catálogo (SPKI DER em base64, uma linha; 91 bytes antes do base64). Gerada em 2026-12-02; a privada fica só no segredo
    /// <c>INSIGNIAS_CHAVE_PRIVADA</c> do ambiente <c>insignias-production</c> (workflow <c>publicar-insignias.yml</c>), e esta mesma linha está na variável <c>INSIGNIAS_CHAVE_PUBLICA</c>,
    /// que faz o workflow recusar assinar com um segredo que não seja o par desta. Vazia = sem catálogo = tudo embutido.
    /// Trocar a chave é nível 3 e pede versão nova com as duas chaves por um tempo (spec 043, 8).
    /// </summary>
    public const string ChavePublica = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE8JJY8eXqX5dNRij3t4eb6uP7cdHpqjjtfkL/f9CmrmrnYeF9nvJjfTWvEznhrt79BEQgCZAhOwu9VOP4BA4U6w==";

    const string VarLigar = "STREEMU_TEST_FICHARIO", VarPasta = "STREEMU_TEST_INSIGNIAS_PACOTES", VarChave = "STREEMU_TEST_INSIGNIAS_CHAVE";
    static readonly TimeSpan PrimeiraLeitura = TimeSpan.FromSeconds(8), IntervaloReal = TimeSpan.FromMinutes(15), IntervaloDeTeste = TimeSpan.FromSeconds(20);

    static readonly object Trava = new();
    static FonteDePacotesDeInsignias? _fonte;
    static BaixadorDePacotes? _baixador;
    static ITransporteDePacotes? _transporte;
    static bool _transporteDePasta;
    static string? _etag, _shaEmUso;
    static bool _iniciado;
    static volatile bool _ocupado;
    static Func<Task<PosseDePacotes?>>? _posse;
    static readonly CompassoDeLeituras Compasso = new();
    static bool _semPosseLogado;
    static int _atualizando;
    static readonly HashSet<string> NovasPendentes = new(StringComparer.Ordinal);
    static readonly HashSet<string> Recarregando = new(StringComparer.Ordinal);

    static readonly bool PorVariavel = Environment.GetEnvironmentVariable(VarLigar) == "1"; // lida uma vez: o Ligado é perguntado a cada uso da fonte; só vale com Binarios.SubstituicaoLiberada (abaixo)

    /// <summary>
    /// A chave dos pacotes está ligada: a chave por conta da 0.7.0 (<see cref="Insignias07"/>) liberou, ou <c>STREEMU_TEST_FICHARIO=1</c> em Debug ou teste (como as outras variáveis de teste:
    /// num Release de usuário uma variável de ambiente nunca liga o que é da 0.7.0).
    /// </summary>
    public static bool Ligado => Insignias07.Ligado || PorVariavel && Binarios.SubstituicaoLiberada;

    /// <summary>A chave por conta só chega depois do login: quando ela liga, a releitura do catálogo e da posse sai já no próximo compasso, sem esperar o intervalo.</summary>
    static PacotesDeInsignias() => Insignias07.Mudou += () => PedirReleitura("chave por conta das insígnias");

    /// <summary>
    /// Substituições de teste (pasta no lugar da rede, chave no lugar da embutida) só valem em Debug ou teste automático: a mesma regra do <c>STREEMU_FFMPEG_DIR</c> (<c>Binarios.SubstituicaoLiberada</c>).
    /// No Release de um usuário uma variável de ambiente nunca troca a chave que confere o catálogo.
    /// </summary>
    static string? Teste(string variavel) => Binarios.SubstituicaoLiberada && Environment.GetEnvironmentVariable(variavel) is { Length: > 0 } v ? v : null;

    /// <summary>A pasta do cache: <c>%LOCALAPPDATA%\Streemu\pacotes-insignias</c>; com <c>STREEMU_TEST_DIR</c>, dentro dela; com <c>STREEMU_NOSTATE=1</c> ou pasta de teste, uma pasta <c>-teste</c> à parte (nunca mistura com o cache de uso real).</summary>
    public static string PastaDoCache()
    {
        if (Environment.GetEnvironmentVariable("STREEMU_TEST_DIR") is { Length: > 0 } dir) return Path.Combine(dir, "pacotes-insignias");
        bool teste = Environment.GetEnvironmentVariable("STREEMU_NOSTATE") == "1" || Teste(VarPasta) != null;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Streemu", teste ? "pacotes-insignias-teste" : "pacotes-insignias");
    }

    /// <summary>
    /// A fonte inicial de <see cref="FonteDeInsignias.Atual"/>: a embutida, ou, com <c>STREEMU_TEST_FICHARIO=1</c>, a dos pacotes (que cai na embutida por insígnia). Nada de disco aqui: o catálogo
    /// do cache e os pacotes são carregados em fundo por <see cref="Tique"/>, e até lá vale a embutida.
    /// </summary>
    public static IFonteDeInsignias CriarFonteInicial()
    {
        if (!Ligado) return new FonteEmbutidaDeInsignias();
        lock (Trava)
        {
            if (_fonte != null) return _fonte; // perguntada a cada arquivo que a página pede: depois da primeira vez, nada é criado
            var embutida = new FonteEmbutidaDeInsignias();
            var chave = CatalogoAssinado.ChaveDe(Teste(VarChave) ?? ChavePublica);
            if (chave == null) Log.Info("Pacotes de insígnias: sem chave pública do catálogo; ficam as insígnias embutidas.");
            var cache = new CacheDePacotes(PastaDoCache());
            _fonte = new FonteDePacotesDeInsignias(embutida, cache, chave, RecarregarEmFundo);
            return _fonte;
        }
    }

    /// <summary>Só a vitrine de teste: espera (até <paramref name="limite"/>) o pacote da insígnia chegar à memória, para o cartão abrir já servido por ele. Sem o pacote, segue com a embutida.</summary>
    public static async Task EsperarPacoteAsync(string id, TimeSpan limite)
    {
        if (!Ligado || FonteDeInsignias.Atual is not FonteDePacotesDeInsignias fonte || !fonte.TemChave) return;
        var fim = DateTime.UtcNow + limite;
        while (!fonte.TemPacoteDe(id) && DateTime.UtcNow < fim) await Task.Delay(200);
    }

    /// <summary>Marca a insígnia como nova: o pacote dela baixa mesmo durante a live, devagar (spec 043, 5).</summary>
    public static void MarcarNova(string id)
    {
        lock (Trava) { NovasPendentes.Add(id); _baixador?.MarcarNova(id); } // o baixador só nasce na primeira releitura: os ids marcados antes dele esperam aqui e passam ao criá-lo
    }

    /// <summary>Pede uma releitura do catálogo e da posse já no próximo <see cref="Tique"/> (a conta entrou ou releu <c>GET /conta/insignia</c>).</summary>
    public static void PedirReleitura(string motivo)
    {
        if (!Ligado) return;
        Compasso.Pedir(DateTime.UtcNow);
        Log.Info($"Pacotes de insígnias: releitura pedida por {motivo}.");
    }

    /// <summary>
    /// O compasso: chamado a cada segundo da thread da interface. Só anota se o app está ocupado (live, Cinema, transmissão, assistindo) e, de tempos em tempos, dispara a releitura numa
    /// thread de fundo (nunca durante a live: nem o catálogo é lido). <paramref name="posse"/> lê o que a conta tem (nulo = sem conta: o catálogo é lido, mas nada é baixado).
    /// </summary>
    public static void Tique(bool ocupado, Func<Task<PosseDePacotes?>>? posse)
    {
        if (!Ligado) return;
        _ocupado = ocupado;
        _posse = posse;
        if (FonteDeInsignias.Atual is not FonteDePacotesDeInsignias fonte || !fonte.TemChave) return;
        bool deTeste = Teste(VarPasta) != null;
        if (!Compasso.Devida(DateTime.UtcNow, ocupado, deTeste ? TimeSpan.FromSeconds(1) : PrimeiraLeitura, deTeste ? IntervaloDeTeste : IntervaloReal, emCurso: Volatile.Read(ref _atualizando) != 0)) return;
        if (Interlocked.CompareExchange(ref _atualizando, 1, 0) != 0) return;
        _ = Task.Run(async () =>
        {
            try { await AtualizarAsync(fonte); }
            catch (Exception e) { Log.Info($"Pacotes de insígnias: a releitura falhou ({e.GetType().Name}: {e.Message})."); } // nunca vira janela de erro
            finally { Volatile.Write(ref _atualizando, 0); }
        });
    }

    static async Task AtualizarAsync(FonteDePacotesDeInsignias fonte)
    {
        if (!_iniciado)
        {
            fonte.CarregarDoCache(); // o último catálogo e os pacotes do cache valem antes da rede: o app abre sem rede
            lock (Trava)
            {
                var pasta = Teste(VarPasta);
                _transporteDePasta = pasta != null;
                _transporte = pasta != null ? new TransportePasta(pasta) : new TransporteHttp();
                _baixador = new BaixadorDePacotes(_transporte, fonte.Cache, () => _ocupado, e => fonte.CarregarPacote(e.PacoteSha), () => _shaEmUso is { } s ? [s] : []);
                foreach (var id in NovasPendentes) _baixador.MarcarNova(id);
                _iniciado = true;
            }
        }
        var baixador = _baixador!;

        var resposta = await _transporte!.CatalogoAsync(_etag, CancellationToken.None);
        if (resposta.Texto != null && fonte.AplicarCatalogo(resposta.Texto)) _etag = resposta.Etag;
        if (fonte.CatalogoAtual is not { } catalogo) { Log.Info("Pacotes de insígnias: ainda sem catálogo válido (rede, assinatura ou formato); nada a baixar."); return; }

        PosseDePacotes? posse = null;
        if (!_transporteDePasta && _posse is { } ler) posse = await ler();
        if (!_transporteDePasta && posse == null)
        {
            // foi o que aconteceu em campo (2026-12-02): a primeira leitura vem 8 s depois da abertura, ainda sem conta, e a seguinte só 15 min depois, com a pessoa já logada e nada baixado.
            // Sem conta (ou sem rede, ou servidor sem a rota) tenta de novo logo; e o login e a leitura do Perfil também pedem a releitura (PedirReleitura).
            Compasso.Antecipar(DateTime.UtcNow + CompassoDeLeituras.SemConta);
            if (!_semPosseLogado) { _semPosseLogado = true; Log.Info($"Pacotes de insígnias: sem a posse da conta (sem conta, sem rede ou o servidor não respondeu como esperado); nada baixa. Tento de novo em {CompassoDeLeituras.SemConta.TotalSeconds:0} s."); }
            return;
        }
        _semPosseLogado = false;
        _shaEmUso = catalogo.Insignias.FirstOrDefault(e => e.Id == posse?.EmUso)?.PacoteSha;
        var plano = Planejar(catalogo, posse, _transporteDePasta);
        Log.Info($"Pacotes de insígnias: catálogo v{catalogo.Versao} com {catalogo.Insignias.Count} insígnia(s); a conta tem {plano.Desejadas.Count} delas e recebeu {posse?.Bilhetes.Count ?? 0} bilhete(s).");
        foreach (var id in plano.SemBilhete) Log.Info($"Pacotes de insígnias: sem bilhete para {id} (o servidor não mandou); fica a embutida e tento na próxima releitura.");
        foreach (var (e, bilhete) in plano.Pedir)
        {
            if (fonte.Cache.Tem(e.PacoteSha)) { if (!fonte.TemNaMemoria(e.PacoteSha)) RecarregarEmFundo(e.PacoteSha); } // está no disco e não na memória (primeira leitura, ou saiu da memória)
            else { Log.Info($"Pacotes de insígnias: pedi o pacote de {e.Id}{(bilhete != null ? " (com bilhete)" : "")}."); baixador.Pedir(e, bilhete); }
        }
    }

    /// <summary>O que baixar a partir do catálogo e do que a conta tem. Pura (sem rede nem disco), para o teste.</summary>
    internal sealed record PlanoDaBaixa(IReadOnlyList<EntradaDoCatalogo> Desejadas, IReadOnlyList<(EntradaDoCatalogo Entrada, string? Bilhete)> Pedir, IReadOnlyList<string> SemBilhete);

    internal static PlanoDaBaixa Planejar(CatalogoDePacotes catalogo, PosseDePacotes? posse, bool dePasta)
    {
        // com a pasta de teste não há conta: baixa tudo o que o catálogo tem. Com a conta, só o que ela tem (princípio 4 da spec: sem spoiler na rede), a em uso primeiro
        var desejadas = catalogo.Insignias.Where(e => dePasta || posse?.Itens.Contains(e.Id) == true).OrderByDescending(e => e.Id == posse?.EmUso).ToList();
        var pedir = new List<(EntradaDoCatalogo, string?)>(); var semBilhete = new List<string>();
        foreach (var e in desejadas)
        {
            string? bilhete = null;
            if (e.ExigeBilhete && !dePasta && posse?.Bilhetes.TryGetValue(e.Id, out bilhete) != true) { semBilhete.Add(e.Id); continue; } // sem bilhete aquele pacote só não baixa: fica a embutida
            pedir.Add((e, bilhete));
        }
        return new PlanoDaBaixa(desejadas, pedir, semBilhete);
    }

    static void RecarregarEmFundo(string sha)
    {
        if (_fonte is not { } fonte) return;
        lock (Recarregando) if (!Recarregando.Add(sha)) return;
        _ = Task.Run(() =>
        {
            try { fonte.CarregarPacote(sha); }
            finally { lock (Recarregando) Recarregando.Remove(sha); }
        });
    }
}

/// <summary>
/// Quando ler o catálogo e a posse da conta de novo (sem relógio nem thread próprios: quem chama passa a hora, e o teste também). A primeira leitura espera a abertura do app; depois vem o
/// intervalo normal, a live que acabou, o login ou o Perfil (<see cref="Pedir"/>) e a nova tentativa curta de quando a conta ainda não respondeu (<see cref="Antecipar"/>).
/// </summary>
internal sealed class CompassoDeLeituras
{
    /// <summary>Quanto esperar para tentar de novo quando a leitura não trouxe a posse da conta (ainda sem login, sem rede).</summary>
    public static readonly TimeSpan SemConta = TimeSpan.FromSeconds(30);

    /// <summary>Entre o começo de uma leitura e o próximo pedido de releitura: o Perfil lê várias vezes e não pode virar uma chamada ao servidor por clique.</summary>
    public static readonly TimeSpan MinimoEntreLeituras = TimeSpan.FromSeconds(20);

    readonly object _trava = new();
    DateTime _proxima, _ultimaLeitura = DateTime.MinValue;
    bool _estavaOcupado;

    /// <summary>Chamado a cada segundo. Verdadeiro uma vez quando é hora de ler (e já marca a leitura seguinte para daqui a <paramref name="intervalo"/>).</summary>
    public bool Devida(DateTime agora, bool ocupado, TimeSpan primeira, TimeSpan intervalo, bool emCurso = false)
    {
        lock (_trava)
        {
            // a live acabou: os bilhetes que esperaram nela já venceram (10 min). Lê agora, que traz bilhete fresco e o põe na fila antes de o baixador retomar
            if (_estavaOcupado && !ocupado && _proxima != default) _proxima = agora;
            _estavaOcupado = ocupado;
            if (_proxima == default) { _proxima = agora + primeira; return false; } // não disputa com a abertura do app
            if (ocupado || emCurso || agora < _proxima) return false;
            _proxima = agora + intervalo;
            _ultimaLeitura = agora;
            return true;
        }
    }

    /// <summary>A conta entrou ou o Perfil releu a conta: lê no próximo tique, mas não antes de <see cref="MinimoEntreLeituras"/> depois da última. Antes da primeira leitura não faz nada (ela já vem).</summary>
    public void Pedir(DateTime agora)
    {
        lock (_trava)
        {
            if (_proxima == default) return;
            var alvo = _ultimaLeitura + MinimoEntreLeituras;
            if (alvo < agora) alvo = agora;
            if (alvo < _proxima) _proxima = alvo;
        }
    }

    /// <summary>Traz a próxima leitura para <paramref name="quando"/>, se ela estava mais longe.</summary>
    public void Antecipar(DateTime quando) { lock (_trava) if (_proxima != default && quando < _proxima) _proxima = quando; }
}

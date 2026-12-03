using Streemu.Util;

namespace Streemu.Ui.Insignias.Pacotes;

/// <summary>
/// O download em segundo plano dos pacotes (spec 043, 5). Uma tarefa de fundo só, <b>um pacote por vez</b>, com tempo limite (no transporte) e até <see cref="Tentativas"/> tentativas com
/// espera crescente. Erro de rede só vai ao log, nunca a uma janela. Nada aqui toca a interface.
/// <para>Atividade: enquanto <c>ocupado()</c> (live, Cinema, transmissão ou assistindo) nada baixa, e um download em andamento é abortado e volta para a fila quando a atividade começa. Exceção
/// única: o pacote de uma insígnia <b>nova</b> (<see cref="MarcarNova"/>), que baixa devagar (blocos pequenos com espera) para o pontinho não esperar a live acabar.</para>
/// </summary>
internal sealed class BaixadorDePacotes : IDisposable
{
    public const int Tentativas = 3;

    /// <summary>Quanto vale o bilhete (10 minutos no servidor, spec 043, 7.2) menos uma folga: pedido com bilhete mais velho que isto não serve mais e sai da fila.</summary>
    public static readonly TimeSpan ValidadeDoBilhete = TimeSpan.FromMinutes(8);

    /// <param name="Quando">Quando o bilhete foi recebido (relógio injetável nos testes).</param>
    sealed record Pedido(EntradaDoCatalogo Entrada, string? Bilhete, DateTime Quando);

    readonly ITransporteDePacotes _transporte;
    readonly CacheDePacotes _cache;
    readonly Func<bool> _ocupado;
    readonly Action<EntradaDoCatalogo> _aoBaixar;
    readonly Func<IReadOnlyCollection<string>>? _protegidos;
    readonly Func<int, TimeSpan> _espera;
    readonly TimeSpan _pausa;
    readonly Func<DateTime> _agora;
    readonly CancellationTokenSource _parar = new();
    readonly object _trava = new();
    readonly List<Pedido> _fila = [];
    readonly HashSet<string> _novas = new(StringComparer.Ordinal);
    readonly HashSet<string> _emCurso = new(StringComparer.Ordinal); // hashes na fila ou baixando: o mesmo pacote nunca entra duas vezes
    Task _tarefa = Task.CompletedTask;

    /// <param name="ocupado">Verdadeiro durante live, Cinema, transmissão ou assistindo. Chamado da thread de fundo: tem que ser só leitura de campo (nada de controle de interface).</param>
    /// <param name="aoBaixar">Chamado (na thread de fundo) com o pacote já no cache e conferido.</param>
    /// <param name="protegidos">Hashes que o despejo nunca apaga (a insígnia em uso).</param>
    /// <param name="espera">Quanto esperar antes da tentativa seguinte (argumento: a tentativa que acabou de falhar, 1 ou 2). Padrão 2 s e 8 s.</param>
    /// <param name="pausa">De quanto em quanto tempo olhar de novo se a atividade acabou (padrão 3 s).</param>
    public BaixadorDePacotes(ITransporteDePacotes transporte, CacheDePacotes cache, Func<bool> ocupado, Action<EntradaDoCatalogo> aoBaixar,
        Func<IReadOnlyCollection<string>>? protegidos = null, Func<int, TimeSpan>? espera = null, TimeSpan? pausa = null, Func<DateTime>? agora = null)
    {
        _agora = agora ?? (() => DateTime.UtcNow);
        _transporte = transporte; _cache = cache; _ocupado = ocupado; _aoBaixar = aoBaixar; _protegidos = protegidos;
        _espera = espera ?? (n => TimeSpan.FromSeconds(n == 1 ? 2 : 8));
        _pausa = pausa ?? TimeSpan.FromSeconds(3);
    }

    /// <summary>Marca a insígnia como nova: o pacote dela baixa mesmo durante a live, devagar (spec 043, 5). Vale para pedidos já na fila e futuros.</summary>
    public void MarcarNova(string id) { lock (_trava) _novas.Add(id); }

    /// <summary>
    /// Põe o pacote na fila (ignora se já está no cache ou baixando). A ordem da chamada é a ordem do download: quem chama põe a insígnia em uso primeiro. Se o pacote já está na fila, só o
    /// bilhete é trocado pelo novo: o da fila pode ter ficado esperando a live acabar e vencido (vale 10 minutos).
    /// </summary>
    public void Pedir(EntradaDoCatalogo entrada, string? bilhete)
    {
        if (_cache.Tem(entrada.PacoteSha)) return;
        lock (_trava)
        {
            if (_parar.IsCancellationRequested) return;
            if (!_emCurso.Add(entrada.PacoteSha))
            {
                int i = _fila.FindIndex(p => p.Entrada.PacoteSha == entrada.PacoteSha);
                if (i >= 0 && bilhete != null) _fila[i] = _fila[i] with { Bilhete = bilhete, Quando = _agora() };
                return;
            }
            _fila.Add(new Pedido(entrada, bilhete, _agora()));
            if (_tarefa.IsCompleted) _tarefa = Task.Run(RodarAsync);
        }
    }

    /// <summary>Completa quando a fila esvaziou e nada está baixando. Só para os testes.</summary>
    public Task Terminar() { lock (_trava) return _tarefa; }

    async Task RodarAsync()
    {
        try
        {
            while (!_parar.IsCancellationRequested)
            {
                Pedido? pedido;
                lock (_trava)
                {
                    if (_fila.Count == 0) { _tarefa = Task.CompletedTask; return; } // sob a trava: um Pedir que chegue agora já enxerga a tarefa terminada e cria outra
                    pedido = Escolher();
                }
                if (pedido == null) { await Task.Delay(_pausa, _parar.Token); continue; } // só há o que espera a live acabar
                await BaixarAsync(pedido);
            }
        }
        catch (OperationCanceledException) { /* o app está fechando */ }
        catch (Exception e)
        {
            Log.Info($"Pacotes de insígnias: o baixador parou ({e.GetType().Name}: {e.Message}).");
            lock (_trava) { _fila.Clear(); _emCurso.Clear(); _tarefa = Task.CompletedTask; }
        }
    }

    /// <summary>Tira da fila o próximo que pode baixar agora: primeiro as insígnias novas (a qualquer hora), depois o resto, só com o app livre. Sob a trava.</summary>
    Pedido? Escolher()
    {
        // bilhete que passou da validade não serve mais (esperou a live acabar): sai da fila e a releitura que o app pede quando a live termina o pede de novo com bilhete fresco
        foreach (var velho in _fila.Where(p => p.Entrada.ExigeBilhete && _agora() - p.Quando > ValidadeDoBilhete).ToList())
        {
            _fila.Remove(velho);
            _emCurso.Remove(velho.Entrada.PacoteSha);
        }
        int i = _fila.FindIndex(p => _novas.Contains(p.Entrada.Id));
        if (i < 0 && !_ocupado()) i = 0;
        if (i < 0) return null;
        var pedido = _fila[i];
        _fila.RemoveAt(i);
        return pedido;
    }

    async Task BaixarAsync(Pedido pedido)
    {
        var e = pedido.Entrada;
        bool nova; lock (_trava) nova = _novas.Contains(e.Id);
        bool Continuar() => nova || !_ocupado();
        try
        {
            for (int tentativa = 1; tentativa <= Tentativas && !_parar.IsCancellationRequested; tentativa++)
            {
                if (!Continuar()) { Devolver(pedido); return; } // a live começou: espera ela acabar, sem gastar tentativa
                var resposta = await _transporte.PacoteAsync(e.PacoteSha, pedido.Bilhete, devagar: nova && _ocupado(), Continuar, _parar.Token);
                var bytes = resposta.Bytes;
                if (bytes == null && !Continuar()) { Devolver(pedido); return; } // abortado por causa da live
                if (bytes == null && !resposta.Repetir) { Log.Info($"Pacotes de insígnias: {e.Id} não baixa agora e repetir não ajuda; tento na próxima releitura."); return; } // 403, 404, 429...
                if (bytes != null)
                {
                    // a conferência do servidor não vale nada sem a do app: hash do catálogo assinado, formato do pacote e teto de 4 MB, tudo ANTES de entrar no cache
                    if (bytes.Length <= PacoteDeInsignia.Limite && PacoteDeInsignia.Sha256(bytes) == e.PacoteSha && PacoteDeInsignia.Ler(bytes, out _) != null)
                    {
                        if (_cache.Gravar(e.PacoteSha, bytes, _protegidos?.Invoke())) { Log.Info($"Pacotes de insígnias: baixei {e.Id} ({bytes.Length / 1024} KB)."); _aoBaixar(e); }
                        Concluir(e);
                        return;
                    }
                    Log.Info($"Pacotes de insígnias: o pacote de {e.Id} baixado não confere com o catálogo; descartado.");
                }
                if (tentativa < Tentativas) await Task.Delay(_espera(tentativa), _parar.Token);
            }
            Log.Info($"Pacotes de insígnias: desisti de {e.Id} por agora; tento de novo na próxima releitura.");
        }
        finally
        {
            lock (_trava) { if (!_fila.Contains(pedido)) _emCurso.Remove(e.PacoteSha); }
        }
    }

    void Devolver(Pedido pedido) { lock (_trava) _fila.Insert(0, pedido); }

    void Concluir(EntradaDoCatalogo e) { lock (_trava) _novas.Remove(e.Id); }

    public void Dispose() { try { _parar.Cancel(); } catch (ObjectDisposedException) { } }
}

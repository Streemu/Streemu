using Streemu.Net;
using Streemu.Util;

namespace Streemu.Ui.Avatars;

/// <summary>
/// A foto da conta entre este PC e o servidor (spec 058): escolher, remover, o primeiro envio (uma vez por conta) e acompanhar a troca feita em outro aparelho.
/// A foto do servidor manda. O pedido que não chegou fica guardado por conta, com o id que o servidor tinha (a base): se ele mudou quando der para retomar, o pedido é
/// abandonado, para um PC parado não desfazer o que outro aparelho (ou a moderação) fez. Os métodos são chamados na thread da interface (o trabalho pesado vai para o
/// fundo aqui dentro) e nenhum deles lança por rede ou arquivo.
/// Uso: <c>var (recusa, aviso) = await sincronia.EscolherAsync(caminho); await sincronia.SincronizarAsync();</c>
/// </summary>
public sealed class SincroniaDaFoto
{
    const string Enviar = "enviar", Remover = "remover", NaoSei = "?";

    readonly Func<Conta?> _conta;
    readonly AppState _estado;
    readonly Action _salvar;
    readonly AvatarStore _store;
    readonly Func<FotosDoServidor?> _fotos;
    readonly string? _pastaBase;
    readonly Func<bool> _aoVivo;
    readonly SemaphoreSlim _fila = new(1, 1);
    /// <summary>Por conta, o que valia antes da troca ainda não confirmada (só bytes): volta se o servidor recusar.</summary>
    readonly Dictionary<string, FotoGuardada?> _anteriores = new();
    /// <summary>Contas em que a pessoa mandou remover nesta execução do app: só delas vale uma remoção feita sem o servidor lido.</summary>
    readonly HashSet<string> _removidasAgora = new();
    int _pedidos, _aceito, _vez;
    string? _contaDoStore;

    public SincroniaDaFoto(Func<Conta?> conta, AppState estado, Action salvar, AvatarStore store, Func<FotosDoServidor?> fotos, string? pastaBase, Func<bool>? aoVivo = null)
    {
        _conta = conta; _estado = estado; _salvar = salvar; _store = store; _fotos = fotos; _pastaBase = pastaBase;
        _aoVivo = aoVivo ?? (() => false);
    }

    /// <summary>Falso = o servidor disse que não guarda foto (nada é avisado); nulo = ainda não se sabe.</summary>
    public bool? ServidorGuarda { get; private set; }
    /// <summary>A frase do estado (enviando ou falhou), ou nulo.</summary>
    public string? Situacao { get; private set; }
    public bool PodeTentarDeNovo { get; private set; }
    /// <summary>A conferência automática ficou para depois da live: quem hospeda chama <see cref="SincronizarAsync"/> quando ela acabar.</summary>
    public bool EsperandoALive { get; private set; }
    public event Action? Mudou;

    void Mostrar(string? situacao, bool podeTentar = false)
    {
        if (Situacao == situacao && PodeTentarDeNovo == podeTentar) return;
        Situacao = situacao; PodeTentarDeNovo = podeTentar;
        Mudou?.Invoke();
    }

    string? ContaAtual => _conta() is { TemConta: true } c ? c.ContaId : null;

    /// <summary>
    /// Outra conta no mesmo PC não herda a foto: a primeira fica com a pasta de sempre; as outras, com uma subpasta. Barato (só compara o id), para ser chamado antes de
    /// qualquer coisa que mostre ou mande a foto.
    /// </summary>
    public void UsarPastaDaConta()
    {
        if (ContaAtual is not { } conta || conta == _contaDoStore) return;
        var anterior = _contaDoStore;
        _contaDoStore = conta; // antes de trocar: o aviso de troca pode voltar aqui
        Mostrar(null);
        if (_pastaBase == null) { if (anterior != null) _store.Clear(); return; }
        if (_estado.FotoDono == null) { _estado.FotoDono = conta; _salvar(); }
        _store.TrocarPasta(_estado.FotoDono == conta ? _pastaBase : Path.Combine(_pastaBase, "conta-" + conta));
    }

    /// <summary><c>Recusa</c> = a imagem não serve (ou o servidor não quis) e nada mudou; <c>Aviso</c> = valeu, com ressalva.</summary>
    public async Task<(string? Recusa, string? Aviso)> EscolherAsync(string caminho)
    {
        int pedido = ++_pedidos;
        var contaNoPedido = ContaAtual;
        var (foto, erro) = await Task.Run(() => AvatarStore.DoArquivo(caminho));
        // arquivo que não serve não mexe no que estiver em andamento
        if (foto == null) return (erro, null);
        if (pedido < _aceito || (contaNoPedido != null && ContaAtual != contaNoPedido)) return (null, null); // veio outra escolha (ou outra conta) depois
        _aceito = pedido;
        int vez = ++_vez;
        UsarPastaDaConta();
        var conta = ContaAtual;
        if (conta != null && !_anteriores.ContainsKey(conta)) _anteriores[conta] = _store.Copia();
        string? aviso = _store.Aplicar(foto);
        Log.Info($"Foto escolhida ({(foto.Format == AvatarFormat.Strip ? "animada" : "parada")}, {AvatarFormatDetector.FormatSize(foto.Grande!.Length)}).");
        if (conta == null) return (null, aviso);
        Pedir(Enviar, conta);
        if (ServidorGuarda != false) Mostrar("Enviando a foto...");
        await _fila.WaitAsync();
        try
        {
            UsarPastaDaConta(); // a conta pode ter mudado enquanto esperava
            // outra escolha, outra conta, ou a conferência que rodava já resolveu este pedido
            if (vez != _vez || ContaAtual != conta || Pendente(conta)?.Tipo != Enviar) return (null, aviso);
            var r = await EnviarAsync(conta);
            return (r?.Falha == FalhaDaFoto.Recusada ? r.Texto : null, aviso);
        }
        catch (Exception e)
        {
            Log.Info($"Foto: não consegui enviar ({e.GetType().Name}).");
            Mostrar("Não consegui enviar a foto.", true);
            return (null, aviso);
        }
        finally { _fila.Release(); }
    }

    public async Task RemoverAsync()
    {
        _aceito = ++_pedidos;
        int vez = ++_vez;
        UsarPastaDaConta();
        _store.Clear();
        if (ContaAtual is not { } conta) return;
        _anteriores.Remove(conta);
        _removidasAgora.Add(conta);
        Pedir(Remover, conta); // antes de esquecer o id: ele é a base do pedido
        _estado.FotosDaConta[conta] = ""; // nunca reenviar depois de remover (spec 058, 4.4)
        _salvar();
        Mostrar(null);
        await _fila.WaitAsync();
        try
        {
            UsarPastaDaConta();
            if (vez == _vez && ContaAtual == conta && Pendente(conta)?.Tipo == Remover) await RemoverNoServidorAsync(conta);
        }
        catch (Exception e)
        {
            Log.Info($"Foto: não consegui remover ({e.GetType().Name}).");
            Mostrar("Não consegui remover a foto no servidor.", true);
        }
        finally { _fila.Release(); }
    }

    /// <summary>Depois de entrar, quando a minha foto na sala muda, de tempos em tempos e no "Tentar de novo".</summary>
    /// <param name="pelaPessoa">Ela pediu agora: não espera a live acabar.</param>
    public async Task SincronizarAsync(bool pelaPessoa = false)
    {
        if (ContaAtual == null) return;
        UsarPastaDaConta(); // antes da fila: um envio demorado de outra conta não segura a foto dela na tela
        if (Adiar(pelaPessoa)) return;
        await _fila.WaitAsync();
        try
        {
            UsarPastaDaConta();
            if (Adiar(pelaPessoa)) return; // a live pode ter começado enquanto esperava a vez
            if (ContaAtual is not { } conta || _conta() is not { } servidor) return;
            await _store.AfinarAsync();
            int vez = _vez;
            var r = await servidor.LerFotoAsync();
            if (vez != _vez || ContaAtual != conta) return;
            var pendente = Pendente(conta);
            if (r.Falha == FalhaDaFoto.SemSuporte) { ServidorGuarda = false; Mostrar(null); return; } // o pedido espera o servidor passar a guardar
            if (!r.Ok)
            {
                if (pendente != null) Mostrar(pendente.Value.Tipo == Enviar ? "Não consegui enviar a foto. Confira a internet." : "Não consegui remover a foto no servidor.", true);
                return;
            }
            ServidorGuarda = true;
            if (pendente is var (tipo, base_))
            {
                // sem base (nunca tinha lido o servidor): o envio só vale se nada aconteceu lá; a remoção só se foi pedida nesta execução (a de uma abertura anterior é velha demais)
                bool mudou = base_ != NaoSei ? (r.Foto ?? "") != base_
                    : tipo == Enviar ? r.Foto != null || r.JaTeve : !_removidasAgora.Contains(conta);
                if (!mudou)
                {
                    if (tipo == Enviar) await EnviarAsync(conta);
                    else
                    {
                        Rebasear(conta, r.Foto ?? ""); // agora o servidor foi lido: se outro aparelho trocar antes de isto chegar, o pedido cai
                        await RemoverNoServidorAsync(conta);
                    }
                    return;
                }
                Log.Info("Foto: a conta mudou em outro aparelho; o pedido antigo deste PC não vale mais.");
                Concluir(conta);
                Mostrar(null);
                if (r.Foto == null) { Limpar(conta); return; }
            }
            bool conhecida = _estado.FotosDaConta.TryGetValue(conta, out var tida);
            if (r.Foto is { } id)
            {
                if ((tida != id || _store.Grande == null) && !Adiar(pelaPessoa)) await AdotarAsync(conta, id, vez);
            }
            else if (!conhecida)
            {
                // primeiro envio (spec 058, 4.4): só se há foto escolhida neste PC e o servidor garante que a conta nunca teve foto
                if (r.NuncaTeve && _store.HasAvatar) { if (!Adiar(pelaPessoa)) await EnviarAsync(conta, inicial: true); }
                else if (r.JaTeve) Limpar(conta); // removida em outro aparelho antes de este sincronizar: a cópia daqui não segue por P2P
            }
            else if (tida != "") Limpar(conta); // removida em outro aparelho (ou pela moderação)
        }
        catch (Exception e) { Log.Info($"Foto: não consegui sincronizar ({e.GetType().Name})."); }
        finally { _fila.Release(); }
    }

    /// <summary>Com live no ar, o que é automático e pesado fica para depois (<see cref="EsperandoALive"/>).</summary>
    bool Adiar(bool pelaPessoa) => EsperandoALive = !pelaPessoa && _aoVivo();

    void Limpar(string conta)
    {
        var tinha = _estado.FotosDaConta.GetValueOrDefault(conta);
        _store.Clear();
        _estado.FotosDaConta[conta] = "";
        _salvar();
        if (tinha != null) _fotos()?.ApagarCopia(tinha);
    }

    /// <summary>Trocada em outro aparelho: baixa e passa a ser a minha (a mini correspondente segue por P2P para apps antigos).</summary>
    async Task AdotarAsync(string conta, string id, int vez)
    {
        if (_fotos() is not { } fotos) return;
        fotos.Querer(id);
        var grande = await fotos.BaixarAsync(id, "g");
        var mini = grande == null ? null : await fotos.BaixarAsync(id, "m");
        if (grande == null || mini == null) return; // fica o que está na tela; tenta na próxima
        var montada = await Task.Run(() => AvatarStore.Montar(grande, mini));
        if (montada == null) { fotos.ApagarCopia(id); return; } // cópia estragada: baixa de novo na próxima
        if (vez != _vez || ContaAtual != conta) return;
        _store.Aplicar(montada);
        var antes = _estado.FotosDaConta.GetValueOrDefault(conta);
        _estado.FotosDaConta[conta] = id;
        _salvar();
        fotos.ApagarCopia(id); // a minha já está guardada na pasta da foto
        if (antes != null && antes != id) fotos.ApagarCopia(antes);
        Log.Info("Foto da conta atualizada pelo servidor.");
    }

    async Task<ResultadoFoto?> EnviarAsync(string conta, bool inicial = false)
    {
        if (_conta() is not { TemConta: true } servidor || ContaAtual != conta || _contaDoStore != conta) return null; // o store precisa ser desta conta
        if (_store.ParaEnviar() is not var (grande, mini)) { Concluir(conta); Mostrar(null); return null; }
        var subiu = _store.Copia(); // o que está indo, para voltar a ela se a próxima escolha for recusada
        int vez = _vez;
        var r = await servidor.EnviarFotoAsync(grande, mini, inicial);
        if (r.Falha == FalhaDaFoto.Nenhuma)
        {
            ServidorGuarda = true;
            _estado.FotosDaConta[conta] = r.Foto!;
            // veio outro pedido no meio: a base dele passa a ser o que acabou de subir, senão ele pareceria velho
            if (vez != _vez)
            {
                Rebasear(conta, r.Foto!);
                if (Pendente(conta)?.Tipo == Enviar) _anteriores[conta] = subiu;
            }
            else { Concluir(conta); if (ContaAtual == conta) Mostrar(null); Log.Info("Foto enviada à conta."); }
            return r;
        }
        if (vez != _vez || ContaAtual != conta) return null; // o pedido continua guardado para a conta dele
        switch (r.Falha)
        {
            case FalhaDaFoto.JaTeve:
                _estado.FotosDaConta.Remove(conta); // outro aparelho chegou antes (ou removeu): a próxima leitura traz o que valer
                Concluir(conta);
                Mostrar(null);
                break;
            case FalhaDaFoto.SemSuporte:
                // o pedido fica: o servidor que sabidamente guarda teve um problema passageiro; o que ainda não guarda passa a guardar depois
                if (ServidorGuarda == true) { Mostrar("Não consegui enviar a foto agora.", true); break; }
                ServidorGuarda = false;
                Mostrar(null);
                break;
            case FalhaDaFoto.Recusada:
                Log.Info("Foto: o servidor recusou.");
                bool havia = _anteriores.TryGetValue(conta, out var anterior);
                if (havia) _store.Restaurar(anterior);
                // sem o que restaurar (app reaberto): "?" faz a próxima leitura adotar a do servidor; sem nada antes, a escolha local fica
                if (!_estado.FotosDaConta.ContainsKey(conta)) _estado.FotosDaConta[conta] = "";
                else if (!havia) _estado.FotosDaConta[conta] = NaoSei;
                Concluir(conta);
                Mostrar(r.Texto);
                break;
            default:
                Mostrar(r.Texto ?? "Não consegui enviar a foto.", true);
                break;
        }
        return r;
    }

    async Task RemoverNoServidorAsync(string conta)
    {
        if (_conta() is not { TemConta: true } servidor || ContaAtual != conta) return;
        int vez = _vez;
        var r = await servidor.RemoverFotoAsync();
        if (r.Falha == FalhaDaFoto.Nenhuma)
        {
            ServidorGuarda = true;
            if (vez != _vez) Rebasear(conta, "");
            else { _estado.FotosDaConta[conta] = ""; Concluir(conta); Mostrar(null); }
            return;
        }
        if (vez != _vez || ContaAtual != conta) return;
        if (r.Falha == FalhaDaFoto.Temporaria) Mostrar(r.Texto ?? "Não consegui remover a foto no servidor.", true);
        else if (r.Falha == FalhaDaFoto.SemSuporte)
        {
            if (ServidorGuarda == true) { Mostrar("Não consegui remover a foto agora.", true); return; }
            ServidorGuarda = false;
            Mostrar(null);
        }
        else { Concluir(conta); Mostrar(r.Texto); }
    }

    (string Tipo, string Base)? Pendente(string conta) =>
        _estado.FotosPendentes.GetValueOrDefault(conta)?.Split(':', 2) is { Length: 2 } p ? (p[0], p[1]) : null;

    /// <summary>Guarda o pedido; um pedido por cima de outro não confirmado mantém a base do primeiro.</summary>
    void Pedir(string tipo, string conta)
    {
        string base_ = Pendente(conta)?.Base ?? _estado.FotosDaConta.GetValueOrDefault(conta) ?? NaoSei;
        _estado.FotosPendentes[conta] = tipo + ":" + base_;
        _salvar();
    }

    void Rebasear(string conta, string base_)
    {
        if (Pendente(conta) is var (tipo, _)) _estado.FotosPendentes[conta] = tipo + ":" + base_;
        _salvar();
    }

    void Concluir(string conta)
    {
        _estado.FotosPendentes.Remove(conta);
        _anteriores.Remove(conta);
        _removidasAgora.Remove(conta);
        _salvar();
    }
}

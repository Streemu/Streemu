using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Streemu.Ui.Web;

/// <summary>
/// Os módulos das telas na ponte (CONTRATO-INTERFACE, "Módulos"), a resposta que sai depois (ações assíncronas), o <c>tela.ir</c> e o <c>dialogo.responder</c>.
/// </summary>
internal sealed partial class Ponte
{
    public const string SufixoDeMudanca = ".mudou";

    readonly Dictionary<string, ModuloDaPonte> _modulos = new(StringComparer.Ordinal);
    /// <summary>O último evento <c>mudou</c> de cada módulo: estado igual não volta a viajar.</summary>
    readonly Dictionary<string, string> _ultimoDoModulo = new(StringComparer.Ordinal);
    readonly CancellationTokenSource _encerrada = new();

    /// <summary>Para onde vai a resposta de uma ação assíncrona (a casca posta na thread da tela). Sem isso, a ação assíncrona é recusada.</summary>
    public Action<string>? Enviar { get; set; }

    /// <summary><c>tela.ir</c>: rota já validada e id opcional. Nulo = o comando não existe. Deve só enfileirar na janela.</summary>
    public Action<string, string?>? IrParaTela { get; set; }

    /// <summary><c>dialogo.responder</c>: id do diálogo, botão (nulo = cancelou) e texto do campo. Nulo = o comando não existe.</summary>
    public Action<string, string?, string?>? ResponderDialogo { get; set; }

    /// <summary>Para onde as ações assíncronas vão antes de começar (a casca posta na thread da tela, na ordem de chegada), para poderem abrir um diálogo do Windows fora do evento da página.</summary>
    public Action<Action> Adiar { get; set; } = acao => acao();

    /// <summary><c>dialogo.aberto</c>: a página recebeu a pergunta. Nulo = o comando não existe.</summary>
    public Action<string>? DialogoAberto { get; set; }

    /// <summary>Há pergunta esperando a pessoa? Enquanto houver, o prazo das ações assíncronas não conta.</summary>
    public Func<bool> Perguntando { get; set; } = static () => false;

    /// <summary>A tela do módulo é a de agora? Falso recusa as ações (<c>fora_da_tela</c>) de quem não é global; o <c>obter</c> segue valendo. Nulo = sempre vale.</summary>
    public Func<string, bool>? NaTela { get; set; }

    readonly Dictionary<string, int> _tropecos = new(StringComparer.Ordinal);

    /// <summary>Um estado que lança a cada tique não pode encher o log: o mesmo teto do <see cref="Contar"/>.</summary>
    void LogarComTeto(string chave, string linha)
    {
        int n = _tropecos[chave] = _tropecos.GetValueOrDefault(chave) + 1;
        if (n <= 5 || n % 100 == 0) _log($"{linha} ({n}ª vez)");
    }

    [GeneratedRegex(@"\A[A-Za-z0-9._:-]{1,64}\z")] private static partial Regex IdDeRota();

    /// <summary>O nome é o começo de um comando ou evento fixo? Um módulo com ele se misturaria à lista fechada.</summary>
    internal static bool PrefixoReservado(string nome)
    {
        string prefixo = nome + ".";
        return Comandos.Any(c => c.StartsWith(prefixo, StringComparison.Ordinal)) || Eventos.Any(e => e.StartsWith(prefixo, StringComparison.Ordinal));
    }

    public void Registrar(ModuloDaPonte modulo)
    {
        if (!_modulos.TryAdd(modulo.Nome, modulo)) throw new ArgumentException($"O módulo '{modulo.Nome}' foi registrado duas vezes.", nameof(modulo));
    }

    /// <summary>A casca foi descartada: cancela as ações em curso e nenhuma resposta atrasada sai.</summary>
    public void Encerrar()
    {
        try { _encerrada.Cancel(); }
        catch (Exception e) { _log($"Interface web: uma ação reclamou ao ser cancelada ({e.GetType().Name})."); } // quem descarta a casca ainda tem o navegador para soltar
    }

    bool EhEventoDeModulo(string tipo) => tipo.EndsWith(SufixoDeMudanca, StringComparison.Ordinal) && _modulos.ContainsKey(tipo[..^SufixoDeMudanca.Length]);

    /// <summary>O <c>&lt;nome&gt;.mudou</c> com o estado de agora, ou nulo se o módulo não existe, se nada mudou desde o último ou se o estado não pode sair.</summary>
    public string? EventoDeModulo(string nome)
    {
        if (!_modulos.TryGetValue(nome, out var modulo)) return null;
        try
        {
            var estado = modulo.Estado();
            string tipo = nome + SufixoDeMudanca;
            string? evento = Evento(tipo, SemTextoSensivel(tipo, estado));
            if (evento == null || (_ultimoDoModulo.TryGetValue(nome, out var antes) && antes == evento)) return null;
            _ultimoDoModulo[nome] = evento;
            return evento;
        }
        catch (Exception e)
        {
            Telemetria.ErroWeb.DaPonte(Superficie, nome + SufixoDeMudanca, "falhou", e.GetType().Name);
            LogarComTeto(nome, $"Interface web: o estado de '{nome}' não montou ({e.GetType().Name}).");
            return null;
        }
    }

    bool AcharAcaoDeModulo(string tipo, out ModuloDaPonte modulo, out string acao)
    {
        modulo = null!; acao = "";
        int ponto = tipo.IndexOf('.');
        if (ponto <= 0 || !_modulos.TryGetValue(tipo[..ponto], out var achado)) return false;
        modulo = achado; acao = tipo[(ponto + 1)..];
        return acao == "obter" || achado.Acoes.ContainsKey(acao);
    }

    string? TratarModulo(string id, string tipo, ModuloDaPonte modulo, string nomeDaAcao, JsonElement dados)
    {
        var leitor = new LeitorDeDados(dados.ValueKind == JsonValueKind.Object ? dados.Clone() : default); // o documento morre antes de uma ação assíncrona terminar
        if (nomeDaAcao == "obter")
        {
            _ultimoDoModulo.Remove(modulo.Nome); // a página passou a ter este estado: o próximo aviso sai, mesmo igual ao último evento
            return Executar(id, tipo, modulo.Estado);
        }
        if (!modulo.Global && NaTela?.Invoke(modulo.Nome) == false) return Recusar(id, Motivo.ForaDaTela, "Essa tela já não está aberta. Abra a tela de novo e repita.");
        var acao = modulo.Acoes[nomeDaAcao];
        if (acao.Sincrona is { } agora) return Executar(id, tipo, () => agora(leitor));
        if (Enviar == null) return Recusar(id, Motivo.Falhou, FraseDeFalha);
        Adiar(() => { if (!_encerrada.IsCancellationRequested) _ = ResponderDepoisAsync(id, tipo, leitor, acao); });
        return null;
    }

    const string FraseDeFalha = "O app não conseguiu fazer isso agora. Tente de novo; se continuar, reabra o Streemu e avise o grupo.";
    const string FraseDeDemora = "O app demorou demais para responder. Confira a internet e tente de novo; se continuar, reabra o Streemu.";

    string Executar(string id, string tipo, Func<JsonObject?> fazer)
    {
        try { return OkDoModulo(id, tipo, fazer()); }
        catch (Exception e) { return Tropeco(id, tipo, e); }
    }

    string OkDoModulo(string id, string tipo, JsonObject? saida) => Ok(id, saida == null ? new JsonObject() : SemTextoSensivel(tipo, saida), tipo);

    const string Oculto = "•••";
    readonly HashSet<string> _camposOcultados = new(StringComparer.Ordinal);

    /// <summary>
    /// Uma cópia do que o módulo devolveu (um estado guardado já pode ter pai e não é alterado), com cada texto que leva IP inteiro ou token trocado por "•••": um nome de pessoa ou de grupo
    /// com essa cara não derruba o estado inteiro. No log vai só o caminho do campo, uma vez cada. <see cref="Ok"/> e <see cref="Evento"/> seguem como última barreira.
    /// </summary>
    JsonObject SemTextoSensivel(string tipo, JsonObject saida)
    {
        var copia = (JsonObject)saida.DeepClone();
        Ocultar(copia, tipo);
        return copia;
    }

    void Ocultar(JsonNode no, string caminho)
    {
        if (no is JsonObject objeto)
            foreach (var (nome, filho) in objeto.ToList())
            {
                string aqui = $"{caminho}.{(TemDadoSensivel(nome) ? Oculto : nome)}";
                if (TextoSensivel(filho, aqui)) objeto[nome] = Oculto;
                else if (filho != null) Ocultar(filho, aqui);
            }
        else if (no is JsonArray lista)
            for (int i = 0; i < lista.Count; i++)
            {
                if (TextoSensivel(lista[i], caminho + "[]")) lista[i] = Oculto;
                else if (lista[i] is { } item) Ocultar(item, caminho + "[]");
            }
    }

    bool TextoSensivel(JsonNode? no, string caminho)
    {
        if (no is not JsonValue valor || !valor.TryGetValue(out string? texto) || !TemDadoSensivel(texto)) return false;
        if (_camposOcultados.Add(caminho)) _log($"Interface web: texto com cara de endereço ou chave ocultado em '{caminho}'.");
        return true;
    }

    /// <summary>Da exceção só sai o nome do tipo, no log: a mensagem pode levar caminho, endereço ou o que a pessoa digitou.</summary>
    string Tropeco(string id, string tipo, Exception e)
    {
        if (e is RecusaDaPonte r) return Recusar(id, r.Codigo, TemDadoSensivel(r.Frase) ? FraseDeFalha : r.Frase, defeito: r.DefeitoDeContrato, acao: tipo);
        Telemetria.ErroWeb.DaPonte(Superficie, tipo, "falhou", e.GetType().Name);
        LogarComTeto(tipo, $"Interface web: '{tipo}' falhou ({e.GetType().Name}).");
        return Recusar(id, Motivo.Falhou, FraseDeFalha);
    }

    async Task ResponderDepoisAsync(string id, string tipo, LeitorDeDados leitor, AcaoDoModulo acao)
    {
        var cancelar = CancellationTokenSource.CreateLinkedTokenSource(_encerrada.Token);
        Task<JsonObject?>? tarefa = null;
        string resposta;
        try
        {
            tarefa = acao.Assincrona!(leitor, cancelar.Token); // sem ConfigureAwait: a ação e a volta ficam na thread da tela
            resposta = OkDoModulo(id, tipo, await NoPrazoAsync(tarefa, acao.Prazo));
        }
        catch (TimeoutException) when (tarefa is { IsCompleted: false })
        {
            Telemetria.ErroWeb.DaPonte(Superficie, tipo, "demorou");
            resposta = Recusar(id, Motivo.Demorou, FraseDeDemora);
        }
        catch (Exception) when (_encerrada.IsCancellationRequested) { return; }
        catch (Exception e) { resposta = Tropeco(id, tipo, e); }
        finally
        {
            if (tarefa is { IsCompleted: false })
            {
                try { cancelar.Cancel(); }
                catch (AggregateException e) { _log($"Interface web: '{tipo}' reclamou ao ser cancelada ({e.InnerException?.GetType().Name})."); }
                _ = tarefa.ContinueWith(t => { _ = t.Exception; cancelar.Dispose(); }, TaskScheduler.Default);
            }
            else cancelar.Dispose();
        }
        if (_encerrada.IsCancellationRequested) return;
        try { Enviar?.Invoke(resposta); }
        catch (Exception e) { _log($"Interface web: a resposta de '{tipo}' não saiu ({e.GetType().Name})."); }
    }

    /// <summary>O prazo da ação só conta enquanto ninguém está respondendo a uma pergunta: a demora da pessoa não é falha do app.</summary>
    async Task<JsonObject?> NoPrazoAsync(Task<JsonObject?> tarefa, TimeSpan prazo)
    {
        var passo = TimeSpan.FromMilliseconds(Math.Clamp(prazo.TotalMilliseconds / 10, 10, 250));
        var relogio = Stopwatch.StartNew();
        TimeSpan gasto = default, antes = default;
        while (!tarefa.IsCompleted)
        {
            if (gasto >= prazo) throw new TimeoutException();
            bool perguntando = Perguntando();
            await Task.WhenAny(tarefa, Task.Delay(passo, _encerrada.Token)); // sem ConfigureAwait: a volta fica na thread da tela
            _encerrada.Token.ThrowIfCancellationRequested();
            var agora = relogio.Elapsed;
            if (!perguntando && !Perguntando()) gasto += agora - antes;
            antes = agora;
        }
        return await tarefa;
    }

    string TelaIr(string id, JsonElement dados)
    {
        var leitor = new LeitorDeDados(dados);
        try
        {
            string tela = leitor.Texto("tela", 32);
            string? alvo = leitor.TextoOpcional("id", 64);
            // no fichário o id é de uma conta (sem id é o próprio)
            if (!RotasDaCasca.EhRota(tela) || (alvo != null && !(tela == RotasDaCasca.Fichario ? IdDeConta() : IdDeRota()).IsMatch(alvo))) throw LeitorDeDados.ForaDoFormato();
            IrParaTela!(tela, alvo);
            return Ok(id, new JsonObject());
        }
        catch (Exception e) { return Tropeco(id, "tela.ir", e); }
    }

    string DialogoAbriu(string id, JsonElement dados)
    {
        var leitor = new LeitorDeDados(dados);
        try
        {
            DialogoAberto!(leitor.Texto("id", 32));
            return Ok(id, new JsonObject());
        }
        catch (Exception e) { return Tropeco(id, "dialogo.aberto", e); }
    }

    string DialogoResponder(string id, JsonElement dados)
    {
        var leitor = new LeitorDeDados(dados);
        try
        {
            string dialogo = leitor.Texto("id", 32);
            string? botao, texto;
            try
            {
                botao = leitor.TextoOpcional("botao", 32);
                texto = leitor.TextoOpcional("texto", DialogoWeb.MaximoDoCampo);
            }
            catch (RecusaDaPonte) { ResponderDialogo!(dialogo, null, null); throw; } // a página já fechou a caixa: resposta fora do formato cancela, senão a fila prende
            ResponderDialogo!(dialogo, botao, texto);
            return Ok(id, new JsonObject()); // diálogo que já fechou: a resposta atrasada é só ignorada
        }
        catch (Exception e) { return Tropeco(id, "dialogo.responder", e); }
    }
}

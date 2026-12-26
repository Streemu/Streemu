using System.Text.Json.Nodes;

namespace Streemu.Ui.Web;

internal enum TipoDeBotao { Primario, Neutro, Perigo }

internal enum TipoDeAviso { Info, Sucesso, Atencao, Erro }

internal sealed record BotaoDoDialogo(string Id, string Rotulo, TipoDeBotao Tipo = TipoDeBotao.Neutro);

/// <summary>A linha de texto do diálogo (renomear, apelido...).</summary>
internal sealed record CampoDoDialogo(int Maximo, string Valor = "", string? Rotulo = null)
{
    /// <summary>O valor inicial cortado no teto (sem partir um emoji ao meio): acima dele a resposta da página seria recusada.</summary>
    public string ValorNoTeto => Valor.Length <= Maximo ? Valor : Valor[..(char.IsHighSurrogate(Valor[Maximo - 1]) ? Maximo - 1 : Maximo)];
}

/// <summary>
/// Uma pergunta à pessoa. Os rótulos dos botões aparecem na casca e no diálogo do Windows (<see cref="DialogoNativo"/>); só a última reserva (MessageBox) os perde, e aí o texto diz o que o OK faz.
/// </summary>
/// <param name="Padrao">O botão do Enter e o que confirma o texto. Nulo = o primeiro primário ou de perigo.</param>
/// <param name="FocoNoSeguro">O foco começa num botão que não é o principal (como já acontece com o principal de perigo): um Enter por engano não aceita.</param>
internal sealed record DialogoWeb(string Titulo, string Texto, IReadOnlyList<BotaoDoDialogo> Botoes, string? Padrao = null, CampoDoDialogo? Campo = null, bool FocoNoSeguro = false)
{
    public const int MaximoDoCampo = 2000;

    /// <summary>A pergunta não é da tela (ex.: encerrar a live): sobrevive à troca de tela. Sem isto, trocar de tela cancela.</summary>
    public bool Global { get; init; }

    /// <summary>
    /// Pergunta que ninguém pediu (nota do problema, pesquisa): sobrevive à troca entre telas da casca, mas some quando a casca sai de vista e <b>nunca</b> vai para o diálogo do Windows
    /// (ele é modal e cairia por cima da live). Sumir vale como cancelar.
    /// </summary>
    public bool Opcional { get; init; }

    /// <summary>Segundos até a página fechar a pergunta sozinha, só se o campo estiver vazio (texto digitado nunca é descartado). Nulo = fica até a resposta.</summary>
    public int? ExpiraSemTexto { get; init; }

    public BotaoDoDialogo Principal => Botoes.FirstOrDefault(b => b.Id == Padrao) ?? Botoes.FirstOrDefault(b => b.Tipo != TipoDeBotao.Neutro) ?? Botoes[0];

    public void Conferir()
    {
        if (Botoes.Count is < 1 or > 3) throw new ArgumentException("Um diálogo tem de 1 a 3 botões.");
        if (Botoes.Any(b => b.Id.Length is 0 or > 32) || Botoes.Select(b => b.Id).Distinct(StringComparer.Ordinal).Count() != Botoes.Count) throw new ArgumentException("Cada botão precisa de um id próprio, de 1 a 32 letras.");
        if (Campo is { Maximo: < 1 or > MaximoDoCampo }) throw new ArgumentException($"O campo aceita de 1 a {MaximoDoCampo} letras.");
    }

    public JsonObject ParaJson(string id)
    {
        var dados = new JsonObject
        {
            ["id"] = id,
            ["titulo"] = Titulo,
            ["texto"] = Texto,
            ["botoes"] = new JsonArray(Botoes.Select(b => (JsonNode?)new JsonObject { ["id"] = b.Id, ["rotulo"] = b.Rotulo, ["tipo"] = b.Tipo.ToString().ToLowerInvariant() }).ToArray()),
            ["padrao"] = Principal.Id,
        };
        if (FocoNoSeguro) dados["focoNoSeguro"] = true;
        if (Campo is { } c)
        {
            var campo = new JsonObject { ["maximo"] = c.Maximo, ["valor"] = c.ValorNoTeto };
            if (c.Rotulo != null) campo["rotulo"] = c.Rotulo;
            dados["campo"] = campo;
        }
        if (ExpiraSemTexto is { } segundos) dados["expiraSemTexto"] = segundos;
        return dados;
    }
}

internal sealed record RespostaDoDialogo(string Botao, string? Texto);

/// <summary>O MessageBox de último recurso: OK/Cancelar. <paramref name="Ok"/> nulo = nenhum botão é seguro para um OK e ele só avisa.</summary>
internal sealed record ReservaNativa(string Titulo, string Texto, BotaoDoDialogo? Ok, bool Atencao, bool FocoNoSeguro = false)
{
    /// <summary>OK que apaga ou perde algo (ou que a pergunta pede para não aceitar sem querer) não pode sair de um Enter distraído: o padrão vai no Cancelar.</summary>
    public bool PadraoNoCancelar => FocoNoSeguro || Ok?.Tipo == TipoDeBotao.Perigo;
}

/// <summary>
/// A pergunta no diálogo do Windows (sem casca à vista): TaskDialog com os rótulos de verdade. A resposta vem do botão clicado (pelo <c>Tag</c>), nunca da posição, e fechar (Esc ou X) é cancelar.
/// Só montagem, sem abrir janela; quem abre é a <c>MainForm</c>.
/// </summary>
internal static class DialogoNativo
{
    /// <summary>O botão do Enter: o principal, a não ser que ele seja de perigo (ou a pergunta peça <see cref="DialogoWeb.FocoNoSeguro"/>) e haja outro que não destrói (a mesma regra da página, <c>dialogo.ts</c>).</summary>
    public static BotaoDoDialogo Inicial(DialogoWeb d) =>
        (d.FocoNoSeguro || d.Principal.Tipo == TipoDeBotao.Perigo) && d.Botoes.FirstOrDefault(b => b != d.Principal && b.Tipo != TipoDeBotao.Perigo) is { } seguro ? seguro : d.Principal;

    static bool Atencao(DialogoWeb d) => d.Botoes.Any(b => b.Tipo == TipoDeBotao.Perigo);

    public static TaskDialogPage Pagina(DialogoWeb d)
    {
        var pagina = new TaskDialogPage
        {
            Caption = d.Titulo,
            Text = d.Texto,
            Icon = Atencao(d) ? TaskDialogIcon.Warning : TaskDialogIcon.Information,
            AllowCancel = true,
            SizeToContent = true,
        };
        var inicial = Inicial(d);
        foreach (var b in d.Botoes)
        {
            var botao = new TaskDialogButton(b.Rotulo.Replace("&", "&&")) { Tag = b.Id }; // um & sozinho viraria atalho
            pagina.Buttons.Add(botao);
            if (b == inicial) pagina.DefaultButton = botao;
        }
        return pagina;
    }

    /// <summary>O id do botão clicado; nulo = cancelou (o Cancel do sistema, que o Esc e o X devolvem, não tem id).</summary>
    public static string? Escolhido(TaskDialogButton clicado) => clicado.Tag as string;

    /// <summary>Com três botões o OK nunca é de perigo: sem os rótulos, a pessoa não saberia o que está confirmando.</summary>
    public static ReservaNativa Reserva(DialogoWeb d)
    {
        var ok = d.Botoes.Count > 2 && d.Principal.Tipo == TipoDeBotao.Perigo ? d.Botoes.FirstOrDefault(b => b.Tipo != TipoDeBotao.Perigo) : d.Principal;
        return new(d.Titulo, ok == null ? d.Texto : $"{d.Texto}\n\nOK: {ok.Rotulo}", ok, Atencao(d), d.FocoNoSeguro);
    }

    /// <summary>Tenta o TaskDialog; se ele não abrir (sem estilos visuais, comctl32 antigo), o MessageBox. <paramref name="messageBox"/> devolve se a pessoa deu OK.</summary>
    public static string? Perguntar(DialogoWeb d, Func<TaskDialogPage, TaskDialogButton> taskDialog, Func<ReservaNativa, bool> messageBox, Action<Exception>? falhou = null)
    {
        try { return Escolhido(taskDialog(Pagina(d))); }
        catch (Exception e)
        {
            falhou?.Invoke(e);
            var reserva = Reserva(d);
            return messageBox(reserva) ? reserva.Ok?.Id : null;
        }
    }
}

/// <summary>
/// Perguntas e avisos da casca: um diálogo por vez, em fila, na página quando ela está à vista; senão o MessageBox e o aviso de sempre. Tudo na thread da tela.
/// </summary>
/// <param name="aVista">A casca está de pé, com a página pronta e a janela à vista?</param>
/// <param name="emitir">Manda o evento à página; falso = não saiu (cai no nativo).</param>
/// <param name="nativo">O diálogo do Windows; nulo = cancelou.</param>
/// <param name="adiar">Para a próxima volta do laço de mensagens: nada abre na pilha de quem pediu (um MessageBox dentro do evento da página trava a WebView2).</param>
internal sealed class DialogosDaCasca(Func<bool> aVista, Func<string, JsonObject, bool> emitir, Func<DialogoWeb, RespostaDoDialogo?> nativo, Action<string> avisoNativo, Action<Action> adiar)
{
    public const string EventoAbrir = "dialogo.abrir", EventoFechar = "dialogo.fechar", EventoAviso = "aviso.mostrar";

    /// <summary>Quanto a página tem para dizer que recebeu a pergunta (<c>dialogo.aberto</c>) antes de ela ir para o diálogo do Windows.</summary>
    public static readonly TimeSpan PrazoDeConfirmacao = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Onde perguntar quando a página não está à vista, no lugar do diálogo do Windows (interface só web: a janela de página). Devolve nulo para seguir pelo nativo. O segundo argumento
    /// diz se a pergunta ainda vale (pode ter sido cancelada enquanto a janela subia).
    /// </summary>
    public Func<DialogoWeb, Func<bool>, Task<RespostaDoDialogo?>?>? Fora { get; set; }

    /// <summary>A pergunta encaminhada por <see cref="Fora"/> deixou de valer.</summary>
    public Action<DialogoWeb>? CancelarFora { get; set; }

    /// <summary>As que foram por <see cref="Fora"/> e ainda esperam a resposta.</summary>
    readonly List<Pendente> _fora = [];

    /// <summary>A resposta inteira (botão e texto), para quem encaminha a pergunta a outra fila.</summary>
    public Task<RespostaDoDialogo?> RespostaAsync(DialogoWeb dialogo) => EnfileirarAsync(dialogo);

    /// <summary>Chamado quando uma pergunta foi à página: o teclado tem de estar nela.</summary>
    public Action? Focar { get; set; }

    /// <summary>Relógio de um disparo, na thread da tela. Nulo = a falta de confirmação não é vigiada.</summary>
    public Action<TimeSpan, Action>? Depois { get; set; }

    /// <summary>Enquanto for verdade, nada da fila abre (a denúncia está na tela); quem segura chama <see cref="Retomar"/> ao soltar.</summary>
    public Func<bool>? Segurar { get; set; }

    public void Retomar() { if (_fila.Count > 0) adiar(Proximo); }

    /// <summary>A página sumiu (travou ou foi recriada): a pergunta que estava nela vai para o diálogo do Windows em vez de virar "cancelou".</summary>
    public void PaginaPerdida()
    {
        if (_aberto is not { } p || _nativoAberto) { Retomar(); return; }
        adiar(() =>
        {
            if (_aberto != p || _nativoAberto) return;
            NoNativo(p);
            Proximo();
        });
    }

    /// <summary>Há pergunta esperando a pessoa (ou na fila)?</summary>
    public bool Perguntando => _aberto != null || _fila.Count > 0 || _fora.Count > 0;

    sealed record Pendente(DialogoWeb Dialogo, TaskCompletionSource<RespostaDoDialogo?> Resposta)
    {
        public string Id { get; set; } = "";
        /// <summary>A página disse que a pergunta chegou.</summary>
        public bool Confirmado { get; set; }
    }

    readonly List<Pendente> _fila = [];
    Pendente? _aberto;
    bool _nativoAberto;
    int _serie;

    /// <summary>
    /// Como <see cref="PerguntarAsync"/>, e diz se a pergunta chegou a aparecer (a página confirmou ou respondeu). Serve à opcional, em que "não apareceu" e "a pessoa cancelou" voltam nulos.
    /// </summary>
    public async Task<(string? Botao, bool Apareceu)> PerguntarSeApareceuAsync(DialogoWeb dialogo)
    {
        var pendente = Enfileirar(dialogo);
        var resposta = await pendente.Resposta.Task;
        return (resposta?.Botao, pendente.Confirmado);
    }

    /// <summary>O id do botão escolhido, ou nulo se a pessoa cancelou (Esc), a casca caiu ou saiu da vista.</summary>
    public async Task<string?> PerguntarAsync(DialogoWeb dialogo) => (await EnfileirarAsync(dialogo))?.Botao;

    /// <summary>O texto do campo, sem espaços nas pontas, quando a pessoa confirmou pelo botão principal; senão nulo. Vazio também é nulo, a não ser com <paramref name="aceitaVazio"/> (ex.: apelido vazio tira o apelido).</summary>
    public async Task<string?> PedirTextoAsync(DialogoWeb dialogo, bool aceitaVazio = false)
    {
        if (dialogo.Campo == null) throw new ArgumentException("PedirTextoAsync precisa de um campo.", nameof(dialogo));
        var r = await EnfileirarAsync(dialogo);
        return r != null && r.Botao == dialogo.Principal.Id && r.Texto?.Trim() is { } texto && (aceitaVazio || texto.Length > 0) ? texto : null;
    }

    public void Avisar(string texto, TipoDeAviso tipo = TipoDeAviso.Info)
    {
        if (!aVista() || !emitir(EventoAviso, new JsonObject { ["texto"] = texto, ["tipo"] = tipo.ToString().ToLowerInvariant() })) avisoNativo(texto);
    }

    Task<RespostaDoDialogo?> EnfileirarAsync(DialogoWeb dialogo) => Enfileirar(dialogo).Resposta.Task;

    Pendente Enfileirar(DialogoWeb dialogo)
    {
        dialogo.Conferir();
        var pendente = new Pendente(dialogo, new TaskCompletionSource<RespostaDoDialogo?>(TaskCreationOptions.RunContinuationsAsynchronously));
        _fila.Add(pendente);
        adiar(Proximo);
        return pendente;
    }

    void Proximo()
    {
        while (_aberto == null && _fila.Count > 0 && Segurar?.Invoke() != true)
        {
            var p = _fila[0];
            _fila.RemoveAt(0);
            _aberto = p;
            p.Id = "d" + ++_serie;
            p.Confirmado = false;
            if (aVista() && emitir(EventoAbrir, p.Dialogo.ParaJson(p.Id))) { NaPagina(p); return; }
            if (p.Dialogo.Opcional) Desistir(p);
            else if (!Encaminhar(p)) NoNativo(p);
        }
    }

    bool Encaminhar(Pendente p)
    {
        if (Fora?.Invoke(p.Dialogo, () => !p.Resposta.Task.IsCompleted) is not { } resposta) return false;
        _aberto = null;
        _fora.Add(p);
        _ = EsperarDeForaAsync(p, resposta);
        return true;
    }

    async Task EsperarDeForaAsync(Pendente p, Task<RespostaDoDialogo?> resposta)
    {
        try { p.Resposta.TrySetResult(await resposta); }
        catch (Exception e) { p.Resposta.TrySetException(e); }
        finally { _fora.Remove(p); }
    }

    void CancelarEncaminhadas(Func<Pendente, bool> quais)
    {
        foreach (var p in _fora.Where(quais).ToList())
        {
            _fora.Remove(p);
            p.Resposta.TrySetResult(null);
            CancelarFora?.Invoke(p.Dialogo);
        }
    }

    void NaPagina(Pendente p)
    {
        Focar?.Invoke();
        string id = p.Id;
        Depois?.Invoke(PrazoDeConfirmacao, () =>
        {
            if (_aberto != p || p.Id != id || p.Confirmado || _nativoAberto) return;
            emitir(EventoFechar, new JsonObject { ["id"] = id }); // se ela chegar atrasada, a caixa não fica na tela
            if (p.Dialogo.Opcional) Desistir(p);
            else NoNativo(p);
            adiar(Proximo);
        });
    }

    /// <summary>A opcional que não pode aparecer na página vale como cancelada.</summary>
    void Desistir(Pendente p)
    {
        _aberto = null;
        p.Resposta.TrySetResult(null);
    }

    /// <summary>O aberto no diálogo do Windows. Ele roda o próprio laço de mensagens: quem chegar enquanto isso espera na fila.</summary>
    void NoNativo(Pendente p)
    {
        _nativoAberto = true;
        try { p.Resposta.TrySetResult(nativo(p.Dialogo)); }
        catch (Exception e) { p.Resposta.TrySetException(e); }
        finally { _nativoAberto = false; _aberto = null; }
    }

    /// <summary>A página recebeu a pergunta (<c>dialogo.aberto</c>).</summary>
    public void Abriu(string id)
    {
        if (_aberto is { } p && p.Id == id) p.Confirmado = true;
    }

    /// <summary>
    /// A pessoa trocou de tela, ou a página saiu ou recarregou: as perguntas da tela viram "cancelou". As <see cref="DialogoWeb.Global"/> ficam; se a caixa se foi junto
    /// (<paramref name="caixaPerdida"/>), a aberta abre de novo (na página, ou no diálogo do Windows se a casca não está à vista).
    /// As <see cref="DialogoWeb.Opcional"/> ficam na troca de tela e são canceladas quando a caixa se vai.
    /// </summary>
    public void CancelarDaTela(bool caixaPerdida)
    {
        bool Fica(Pendente p) => p.Dialogo.Global || (p.Dialogo.Opcional && !caixaPerdida);
        var canceladas = _fila.Where(p => !Fica(p)).ToList();
        _fila.RemoveAll(p => !Fica(p));
        if (_aberto is { } aberto && !_nativoAberto && (!Fica(aberto) || caixaPerdida))
        {
            _aberto = null;
            emitir(EventoFechar, new JsonObject { ["id"] = aberto.Id });
            if (aberto.Dialogo.Global) _fila.Insert(0, aberto);
            else canceladas.Insert(0, aberto);
        }
        foreach (var p in canceladas) p.Resposta.TrySetResult(null);
        if (_fila.Count > 0) adiar(Proximo);
    }

    /// <summary>
    /// A resposta da página. De um diálogo que já não é o aberto, é ignorada. Do aberto e inválida (botão que não é dele, texto acima do teto), vale como cancelar: a página já fechou a caixa,
    /// e deixá-la pendente prenderia a fila. Falso nos dois casos.
    /// </summary>
    public bool Responder(string id, string? botao, string? texto)
    {
        if (_aberto is not { } p || _nativoAberto || p.Id != id) return false;
        bool valida = (botao == null || p.Dialogo.Botoes.Any(b => b.Id == botao)) && (texto == null || texto.Length <= (p.Dialogo.Campo?.Maximo ?? 0));
        _aberto = null;
        p.Confirmado = true; // respondeu: apareceu, mesmo sem o dialogo.aberto
        p.Resposta.TrySetResult(valida && botao != null ? new RespostaDoDialogo(botao, texto) : null);
        adiar(Proximo);
        return valida;
    }

    /// <summary>Uma pergunta que deixou de valer (ex.: a conta saiu), mesmo <see cref="DialogoWeb.Global"/>: vira "cancelou". Um MessageBox já aberto segue com a pessoa.</summary>
    public void Cancelar(DialogoWeb dialogo)
    {
        var canceladas = _fila.Where(p => ReferenceEquals(p.Dialogo, dialogo)).ToList();
        _fila.RemoveAll(p => ReferenceEquals(p.Dialogo, dialogo));
        if (_aberto is { } aberto && !_nativoAberto && ReferenceEquals(aberto.Dialogo, dialogo))
        {
            _aberto = null;
            emitir(EventoFechar, new JsonObject { ["id"] = aberto.Id });
            canceladas.Add(aberto);
        }
        foreach (var p in canceladas) p.Resposta.TrySetResult(null);
        CancelarEncaminhadas(p => ReferenceEquals(p.Dialogo, dialogo));
        if (_fila.Count > 0) adiar(Proximo);
    }

    /// <summary>A janela está fechando: tudo vira "cancelou", inclusive o que é global. Um MessageBox já aberto segue com a pessoa.</summary>
    public void CancelarTudo()
    {
        var naPagina = _nativoAberto ? null : _aberto;
        if (naPagina != null) _aberto = null;
        var resto = _fila.ToArray();
        _fila.Clear();
        if (naPagina != null) emitir(EventoFechar, new JsonObject { ["id"] = naPagina.Id }); // página ainda de pé: tira a caixa que ficou
        naPagina?.Resposta.TrySetResult(null);
        foreach (var p in resto) p.Resposta.TrySetResult(null);
        CancelarEncaminhadas(_ => true);
    }
}

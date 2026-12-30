using System.Text.Json;
using System.Text.Json.Nodes;

namespace Streemu.Ui.Web;

/// <summary>
/// De onde a ponte lê e para onde manda as Configurações (F6): quem monta é a <c>MainForm</c> (<c>MainForm.ConfigWeb.cs</c>), com o mesmo estado e o mesmo código de gravar da tela WinForms, para as duas
/// interfaces terem uma regra só. Chamado na thread da tela.
/// </summary>
/// <param name="Valores">Os valores de agora, por chave (<c>bool</c>, <c>int</c> ou <c>string</c>). A ponte só deixa sair as chaves de <see cref="ConfigDaPonte.Chaves"/>.</param>
/// <param name="Bloqueadas">As chaves que não valem para esta conta agora, com o motivo (ex.: <c>animacoesLeves</c> sem a liberação das insígnias).</param>
/// <param name="Definir">Grava uma chave editável (<see cref="ConfigDaPonte.Editaveis"/>; o valor já vem validado, no tipo da chave) pelo mesmo código da tela WinForms e devolve o valor que ficou.</param>
/// <param name="AbrirNoApp">Abre o Perfil na tela WinForms de Configurações (nome, avatar e conta ainda não estão na web). Pode adiar o trabalho para depois da resposta.</param>
/// <param name="AbrirTela">Leva a pessoa a outra tela da casca (<see cref="ConfigDaPonte.Telas"/>). Pode adiar o trabalho para depois da resposta.</param>
/// <param name="Categoria">A página mostrou a aba (<c>UiSinais.PaginasWeb</c>, já validada) e, se veio, em <c>ms</c> ms (0 a 60000, inteiro; nulo = a página só disse a aba, sem tempo): vai à telemetria. Fonte nula = ninguém escuta.</param>
/// <param name="ProcurarAtualizacao">Pede ao app que procure atualização como o botão da tela WinForms (<c>atualizacao.procurar</c>). Deve só enfileirar na janela e voltar: o resultado aparece nos avisos do app, não na resposta. Nulo = o comando não existe.</param>
/// <param name="CategoriaPedida">A aba que o app quer à vista agora (ex.: o sinal do diagnóstico na barra pede <c>diagnostico</c>), ler não o esquece (quem esquece é o app, quando a página confirma a aba em <c>config.categoria</c>). Entra no <c>config.obter</c> como <c>irPara</c>. Nulo = ninguém pede.</param>
internal sealed record FonteDeConfig(
    Func<IReadOnlyDictionary<string, object>> Valores,
    Func<IReadOnlyDictionary<string, string>> Bloqueadas,
    Func<string, object, object> Definir,
    Action<string> AbrirTela,
    Action<string, int?>? Categoria = null,
    Func<string?>? CategoriaPedida = null,
    Action? ProcurarAtualizacao = null);

/// <summary>As listas fechadas das Configurações na ponte (docs/CONTRATO-INTERFACE.md, 3.8): nenhuma chave do <c>AppState</c> sai ou entra fora delas.</summary>
internal static class ConfigDaPonte
{
    /// <summary>Tudo o que <c>config.obter</c> pode devolver. Só o necessário para a tela desenhar as categorias; nunca segredo, endereço ou id (a ponte ainda filtra a saída).</summary>
    public static readonly IReadOnlyList<string> Chaves =
    [
        "dicasDeUso", "animacoesLeves", "avisosDesligados",
        "liveBadgeHidden", "openMyLiveOnStart", "somNaLiveDesligado", "ofertaFpsSobreOJogoDesligada", "fpsSegueCapturaDesligado",
        "decodificarNaPlaca", "canalAtualizacao", "iniciarComWindows",
        "soQuandoMarcarSerie", // F9: "Só enviar a série da live quando eu marcar" (Diagnóstico)
        "interfaceAntiga", "interfaceAntigaErro", // spec 053: a opção "Interface antiga" (ausente = sem opção neste PC ou para esta conta) e o texto da última troca que não aconteceu
        "seloEstilo", "seloTamanho", "seloOpacidade", "seloPiscar", "seloCanto", "seloEspectadores", "seloModoFotos", "seloCentroNoUltrawide", // o selo "AO VIVO" (a última só existe com monitor largo)
        "reacoesPermitidas", "reacoesNaMinhaTela", "reacoesDosOutros", "reacoesCanto", "reacoesTamanho", // spec 041
        "encoder", "latencia", "escala", "tema",
    ];

    /// <summary>As chaves de ligado/desligado que <c>config.definir</c> aceita.</summary>
    public static readonly IReadOnlyList<string> Booleanas =
    [
        "dicasDeUso", "animacoesLeves", "avisosDesligados", "soQuandoMarcarSerie", "interfaceAntiga",
        "liveBadgeHidden", "openMyLiveOnStart", "somNaLiveDesligado", "ofertaFpsSobreOJogoDesligada", "fpsSegueCapturaDesligado",
        "decodificarNaPlaca", "iniciarComWindows", "seloPiscar", "seloEspectadores", "seloCentroNoUltrawide",
        "reacoesPermitidas", "reacoesNaMinhaTela", "reacoesDosOutros",
    ];

    /// <summary>As chaves de escolha e os valores de cada uma, na ordem do controle da tela WinForms (a posição é o índice dele).</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Opcoes = new Dictionary<string, IReadOnlyList<string>>
    {
        ["seloEstilo"] = ["bolinha", "pilula"],
        ["seloTamanho"] = ["pequeno", "medio", "grande"],
        ["seloCanto"] = ["cimaEsquerda", "cimaDireita", "baixoEsquerda", "baixoDireita"],
        ["seloModoFotos"] = ["sempre", "mudanca"],
        ["reacoesCanto"] = ["esquerdaCima", "esquerdaMeio", "esquerdaBaixo", "direitaCima", "direitaMeio", "direitaBaixo"], // a ordem do LugarDasReacoes
        ["reacoesTamanho"] = ["pequeno", "medio", "grande"],
        ["canalAtualizacao"] = ["nightly", "stable"],
        ["encoder"] = ["auto", "nvenc", "amf", "qsv", "x264", "mf"],
        ["latencia"] = ["auto", "80", "120", "200", "400"],
        ["escala"] = ["80", "90", "100", "110", "125", "150", "175"], // em %, os degraus do Ctrl +/- (MainForm.Escala.cs)
        ["tema"] = ["escuro", "claro", "automatico"],
    };

    /// <summary>As chaves de número inteiro e o intervalo de cada uma.</summary>
    public static readonly IReadOnlyDictionary<string, (int Minimo, int Maximo)> Numeros = new Dictionary<string, (int, int)> { ["seloOpacidade"] = (30, 100) };

    /// <summary>O que <c>config.definir</c> aceita: <see cref="Booleanas"/>, <see cref="Opcoes"/> e <see cref="Numeros"/>. Só <c>interfaceAntigaErro</c> é leitura.</summary>
    public static IEnumerable<string> Editaveis => Booleanas.Concat(Opcoes.Keys).Concat(Numeros.Keys);

    /// <summary>O valor no tipo da chave (<c>bool</c>, <c>string</c> da lista ou <c>int</c> no intervalo), ou nulo se não serve.</summary>
    public static object? Valor(string chave, System.Text.Json.JsonElement json)
    {
        if (Booleanas.Contains(chave)) return json.ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False ? json.GetBoolean() : null;
        if (Opcoes.TryGetValue(chave, out var lista)) return json.ValueKind == System.Text.Json.JsonValueKind.String && json.GetString() is { } t && lista.Contains(t) ? t : null;
        if (Numeros.TryGetValue(chave, out var faixa)) return json.ValueKind == System.Text.Json.JsonValueKind.Number && json.TryGetInt32(out int n) && n >= faixa.Minimo && n <= faixa.Maximo ? n : null;
        return null;
    }

    /// <summary>As telas que o comando <c>tela.abrir</c> sabe abrir (só as que já vivem na casca).</summary>
    public static readonly IReadOnlyList<string> Telas = ["novidades", "apoiar"]; // apoiar: a tela WinForms do Apoiar, aberta pelo botão de Sistema (o coração saiu da barra nova em 2026-12-13)
}

internal sealed partial class Ponte
{
    /// <summary>Os dois eventos novos da F6. <c>config.mudou</c>: o estado das opções mudou (pela página ou por outra parte do app); os dados são os mesmos do <c>config.obter</c>.
    /// <c>tela.aberta</c>: a pessoa entrou numa tela da casca (<c>{ tela }</c>); a página mostra a tela certa. Os dois são PROPOSTA ao dono do Motor (spec 045 D7).</summary>
    public const string EventoConfigMudou = "config.mudou", EventoTelaAberta = "tela.aberta";

    /// <summary>
    /// <c>tela.fechada</c> (PROPOSTA): o app saiu da casca para uma tela WinForms. Sem dados; a volta é um <c>tela.aberta</c>. A página solta o que pesa (o fichário: ambiência, laço de quadros, motores
    /// das cartas, imagens), porque o <c>visibilityState</c> não muda com o host escondido e, sem o aviso, a página não sabe que ninguém a olha.
    /// </summary>
    public const string EventoTelaFechada = "tela.fechada";

    /// <summary>O evento <c>tela.fechada</c>.</summary>
    public string? EventoDeTelaFechada() => Evento(EventoTelaFechada, new JsonObject());

    /// <summary>Quem diz a tela da casca que está à vista agora (nulo = nenhuma). Entra no <c>app.iniciar</c>: a página pode abrir depois de a pessoa já ter trocado de tela e não perde o evento <c>tela.aberta</c> que já passou.</summary>
    internal Func<string?>? TelaAtual { get; set; }

    /// <summary>F7b: de quem é o fichário à vista (id de conta; nulo = a própria). Entra no <c>app.iniciar</c> como <c>telaId</c>.</summary>
    internal Func<string?>? TelaIdAtual { get; set; }

    /// <summary>Os dados de <c>config.obter</c> e do evento <c>config.mudou</c>: <c>{ valores: { chave: valor }, bloqueadas: { chave: motivo } }</c>.</summary>
    JsonObject MontarConfig()
    {
        var fonte = _config!;
        var valores = new JsonObject();
        var lidos = fonte.Valores();
        foreach (var chave in ConfigDaPonte.Chaves) // a ordem e o conjunto são os da lista fechada, não os da fonte
        {
            if (!lidos.TryGetValue(chave, out var valor)) continue;
            if (valor is bool b) valores[chave] = b;
            else if (valor is int n) valores[chave] = n;
            else if (valor is string s) valores[chave] = s;
        }
        var bloqueadas = new JsonObject();
        foreach (var (chave, motivo) in fonte.Bloqueadas())
            if (ConfigDaPonte.Chaves.Contains(chave)) bloqueadas[chave] = motivo;
        return new JsonObject { ["valores"] = valores, ["bloqueadas"] = bloqueadas };
    }

    /// <summary>O evento <c>config.mudou</c> com o estado de agora, ou nulo se a tela de Configurações não está ligada.</summary>
    public string? EventoDeConfig() => _config == null ? null : Evento(EventoConfigMudou, MontarConfig());

    /// <summary>O evento <c>tela.aberta</c> com o nome da tela.</summary>
    public string? EventoDeTela(string tela, string? id = null, string? atelie = null)
    {
        var dados = new JsonObject { ["tela"] = tela };
        if (id != null && IdDeConta().IsMatch(id)) dados["id"] = id; // F7b: a pessoa do fichário (ausente = a própria)
        if (atelie == "nome" && tela == "fichario" && id == null) dados["atelie"] = atelie; // "Editar perfil": o próprio fichário já abre no Ateliê, nessa aba
        return Evento(EventoTelaAberta, dados);
    }

    /// <summary>
    /// CONTRATO 3.8, <c>config.obter</c>: <c>{}</c> → <c>{ valores, bloqueadas, irPara? }</c>. <c>irPara</c> (F9, só aqui, nunca no <c>config.mudou</c>) é a aba que o app quer à vista, dita até a página confirmar
    /// (o sinal do diagnóstico na barra abre a web direto no Diagnóstico); só de <see cref="Streemu.Telemetria.UiSinais.PaginasWeb"/>.
    /// </summary>
    string ConfigObter(string id)
    {
        var dados = MontarConfig();
        if (_config!.CategoriaPedida?.Invoke() is { } aba && Streemu.Telemetria.UiSinais.PaginasWeb.Contains(aba)) dados["irPara"] = aba;
        return Ok(id, dados);
    }

    /// <summary>
    /// CONTRATO 3.8, <c>config.definir</c>: <c>{ chave, valor }</c> → <c>{ valor }</c>. Só <see cref="ConfigDaPonte.Editaveis"/>, cada uma no seu tipo (<see cref="ConfigDaPonte.Valor"/>). Chave fora da lista, só de leitura
    /// ou bloqueada agora = <c>chave_desconhecida</c> (nada muda); valor fora do tipo ou da lista = <c>valor_invalido</c> (nada muda).
    /// </summary>
    string ConfigDefinir(string id, JsonElement dados)
    {
        if (dados.ValueKind != JsonValueKind.Object || !dados.TryGetProperty("chave", out var chaveJson) || chaveJson.ValueKind != JsonValueKind.String
            || chaveJson.GetString() is not { Length: > 0 and <= TetoDoTipo } chave || !dados.TryGetProperty("valor", out var valorJson))
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido de mudar uma opção veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.");
        if (!ConfigDaPonte.Editaveis.Contains(chave))
            return Recusar(id, Motivo.ChaveDesconhecida, "Esta opção ainda não muda por aqui. Mude pela tela do app e a página acompanha.");
        var fonte = _config!;
        if (fonte.Bloqueadas().TryGetValue(chave, out var motivoDoBloqueio))
            return Recusar(id, Motivo.ChaveDesconhecida, motivoDoBloqueio); // o motivo já é uma frase que diz o que fazer
        if (ConfigDaPonte.Valor(chave, valorJson) is not { } valor)
            return Recusar(id, Motivo.ValorInvalido, "Esse valor não vale para essa opção. Reabra o Streemu; se continuar, avise o grupo.");
        object ficou = fonte.Definir(chave, valor);
        JsonNode? no = ficou switch { bool b => JsonValue.Create(b), int n => JsonValue.Create(n), _ => JsonValue.Create(ficou.ToString()) };
        return Ok(id, new JsonObject { ["valor"] = no });
    }

    /// <summary>
    /// PROPOSTA (plano 048, Configurações), <c>config.categoria</c>: <c>{ pagina, ms? }</c> → <c>{}</c>. A página avisa qual aba mostrou e, só na troca de aba, quanto levou (do clique à pintura): é só para a telemetria.
    /// <c>pagina</c> só das abas de <see cref="Streemu.Telemetria.UiSinais.PaginasWeb"/>; <c>ms</c> é opcional (ausente = só a página) e, se vier, número finito de 0 a 60000. Só vale com as Configurações à vista na casca. Nada do que veio é ecoado.
    /// </summary>
    string ConfigCategoria(string id, JsonElement dados)
    {
        int? tempo = null;
        if (dados.ValueKind != JsonValueKind.Object
            || !dados.TryGetProperty("pagina", out var p) || p.ValueKind != JsonValueKind.String || p.GetString() is not { } pagina || !Streemu.Telemetria.UiSinais.PaginasWeb.Contains(pagina))
            return Recusar(id, Motivo.RequisicaoInvalida, "O aviso da categoria aberta veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.");
        if (dados.TryGetProperty("ms", out var m))
        {
            if (m.ValueKind != JsonValueKind.Number || !m.TryGetDouble(out double ms) || !double.IsFinite(ms) || ms < 0 || ms > 60_000)
                return Recusar(id, Motivo.RequisicaoInvalida, "O aviso da categoria aberta veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.");
            tempo = (int)Math.Round(ms);
        }
        // Corrida normal ao trocar de tela (o aviso chega depois de a pessoa sair das Configurações): mesmo código ao chamador, mas sem contar nem logar, para não ocupar os 5 primeiros logs de erro real.
        if (TelaAtual?.Invoke() != "configuracoes")
            return Recusar(id, Motivo.RequisicaoInvalida, "O aviso da categoria aberta veio com as Configurações fora da vista. Reabra o Streemu; se continuar, avise o grupo.", contar: false);
        try { _config!.Categoria?.Invoke(pagina, tempo); }
        catch { /* telemetria nunca derruba a interface nem a ponte */ }
        return Ok(id, new JsonObject());
    }

    /// <summary>
    /// CONTRATO 3.5, <c>atualizacao.procurar</c>: <c>{}</c> → <c>{ resultado: "procurando" }</c>. A resposta sai logo (aceite): quem procura e avisa o resultado é o app, com os mesmos avisos do botão
    /// da tela WinForms (<c>CheckUpdateNowAsync</c>); a página não espera a internet nem o diálogo.
    /// </summary>
    string AtualizacaoProcurar(string id)
    {
        _config!.ProcurarAtualizacao!();
        return Ok(id, new JsonObject { ["resultado"] = "procurando" });
    }

    /// <summary>PROPOSTA (F6a), <c>tela.abrir</c>: <c>{ tela }</c> → <c>{}</c>. Leva a pessoa a outra tela da casca (hoje só <c>novidades</c>, o botão de Sistema). Tela fora da lista é recusada.</summary>
    string TelaAbrir(string id, JsonElement dados)
    {
        if (dados.ValueKind != JsonValueKind.Object || !dados.TryGetProperty("tela", out var t) || t.ValueKind != JsonValueKind.String || t.GetString() is not { } tela
            || !ConfigDaPonte.Telas.Contains(tela))
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido de abrir a tela veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.");
        _config!.AbrirTela(tela);
        return Ok(id, new JsonObject());
    }
}

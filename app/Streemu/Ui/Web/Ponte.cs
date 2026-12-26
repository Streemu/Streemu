using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Streemu.Ui.Web;

/// <summary>
/// A ponte entre a página da casca e o app (spec 048, seção 5; docs/CONTRATO-INTERFACE.md, seções 1, 2 e 4): recebe o comando da página, valida e devolve a resposta; monta os eventos.
/// Regra pura (sem WebView2): quem liga ao navegador é a <see cref="CascaWeb"/>, que entrega aqui o que o <c>WebMessageReceived</c> trouxe e posta o que sair daqui.
/// <para>Lista fechada (a <c>config.categoria</c>, só telemetria, está em <c>Ponte.Config.cs</c>): o comando <c>app.iniciar</c> e o evento <c>app.tema</c> (F3) e, desde a F5, <c>novidades.obter</c>, <c>novidades.vistas</c> (veja <c>Ponte.Novidades.cs</c>; só valem com a fonte da tela ligada) e o evento <c>novidades.aberta</c>, e, desde a F6, <c>config.obter</c>, <c>config.definir</c>, <c>tela.abrir</c> e <c>atualizacao.procurar</c> (veja <c>Ponte.Config.cs</c>; só valem com a fonte das Configurações ligada) e os eventos <c>config.mudou</c> e <c>tela.aberta</c>. Qualquer outro <c>tipo</c> vira <c>comando_desconhecido</c>.</para>
/// <para>O que se descarta (sem resposta, só contado e registrado no log com o motivo, nunca o conteúdo): origem errada, mensagem de mais de 1 MiB, JSON inválido, mensagem sem <c>id</c> de texto.
/// O que tem <c>id</c> e está errado recebe um erro com <c>frase</c> (versão maior, tipo fora da lista, campo inválido). Tudo o que sai passa por <see cref="TemDadoSensivel"/>: IP inteiro,
/// <c>sa1.</c>/<c>st1.</c>, Bearer e JWT nunca vão à página (a página é conteúdo web: o contrato, seção 2, regra 3).</para>
/// </summary>
internal sealed partial class Ponte
{
    /// <summary>A versão do contrato que o app fala (<c>v</c> do envelope). Comando de versão maior recebe <c>versao_nao_suportada</c>.</summary>
    public const int VersaoDoContrato = 1;
    /// <summary>O teto de uma mensagem, em bytes UTF-8 (o mesmo da sala, CONTRATO seção 1).</summary>
    public const int TetoDeBytes = 1024 * 1024;

    const int TetoDoId = 128;
    const int TetoDoTipo = 64;

    /// <summary>Os motivos que a ponte conta e registra. Lista fechada: o log nunca leva o conteúdo da mensagem.</summary>
    public static class Motivo
    {
        // descartados (sem resposta)
        public const string OrigemErrada = "origem_errada";
        public const string GrandeDemais = "grande_demais";
        public const string JsonInvalido = "json_invalido";
        public const string FormaInvalida = "forma_invalida";
        // recusados (com resposta de erro; os códigos do CONTRATO, seção 1)
        public const string RequisicaoInvalida = "requisicao_invalida";
        public const string VersaoNaoSuportada = "versao_nao_suportada";
        public const string ComandoDesconhecido = "comando_desconhecido";
        public const string DadoRecusado = "dado_recusado";
        public const string EventoDesconhecido = "evento_desconhecido";
        // das Configurações (F6; CONTRATO 3.8)
        public const string ChaveDesconhecida = "chave_desconhecida";
        public const string ValorInvalido = "valor_invalido";
        // das ações dos módulos (Ponte.Modulos.cs)
        public const string Falhou = "falhou";
        public const string Demorou = "demorou";
        public const string ForaDaTela = "fora_da_tela";
    }

    /// <summary>As capacidades da primeira versão do contrato (seção 4). No app todas valem; no navegador a 045 devolve falso com o motivo em <c>bloqueadas</c>.</summary>
    public static readonly IReadOnlyList<string> Capacidades =
    [
        "transmitir", "audioDoJogo", "encoderDeHardware", "cinema", "arquivos", "bandeja", "atalhosGlobais", "iniciarComOWindows", "atualizacaoAutomatica",
        "avatarDoDiscord", "telemetriaDeHardware", "continuarAssistindoSemAba", "presetsAvancados",
    ];

    static readonly HashSet<string> Comandos = new(StringComparer.Ordinal)
    {
        "app.iniciar", "novidades.obter", "novidades.vistas",
        "config.obter", "config.definir", "config.categoria", "tela.abrir", "atualizacao.procurar", // F6 (Ponte.Config.cs): só valem com a fonte das Configurações ligada
        "diag.obter", "diag.definirModo", "diag.acao", // F9 (Ponte.Diagnostico.cs): só valem com a fonte do Diagnóstico ligada
        "conta.visual.obter", "conta.visual.escolher", "conta.destaque.definir", "fichario.visual.definir", "sala.membros", "perfil.fichario", "perfil.molduras", "fichario.ordem", "insignia.carta", "conta.insignia.vista", "fichario.dicas.vistas", "atelie.acao", // F7, F7b, T2 e o Ateliê (spec 057) (Ponte.Perfil.cs): só valem com a fonte do Perfil ligada
        "barra.obter", "barra.ir", "barra.recolher", "barra.hover", "barra.pronta", "sala.assistir", "sala.convidar", "arquivo.enviar", // F8b (Ponte.Barra.cs): só valem com a fonte da barra ligada (a segunda WebView2)
        "app.erroDaPagina", // erro de JavaScript que a página relata (telemetria erro_web; Ponte.Modulos.cs)
        "tela.ir", "dialogo.responder", "dialogo.aberto", // Ponte.Modulos.cs; os comandos dos módulos das telas não entram aqui: são os registrados
    };
    static readonly HashSet<string> Eventos = new(StringComparer.Ordinal) { "app.tema", EventoNovidadesAberta, EventoConfigMudou, EventoTelaAberta, EventoTelaFechada, EventoDiagMudou, EventoPerfilMudou, EventoBarraMudou,
        DialogosDaCasca.EventoAbrir, DialogosDaCasca.EventoFechar, DialogosDaCasca.EventoAviso };

    /// <summary>
    /// A pessoa voltou à tela Novidades com a página já de pé (F5): a página pergunta <c>novidades.obter</c> de novo para refletir o que foi marcado ao sair. Existe porque o <c>visibilityState</c> da
    /// WebView2 não muda com o host escondido (medido: segue <c>visible</c>), então a página não tem como saber sozinha. Sem dados.
    /// </summary>
    public const string EventoNovidadesAberta = "novidades.aberta";

    // As mesmas regras da Telemetria/Higiene.cs (IPv4 inteiro, sa1./st1., Bearer e JWT), copiadas de propósito: aqui só se DETECTA (a resposta é trocada por um erro, nunca reescrita) e a
    // Higiene.cs é da telemetria. O caso web-ponte-filtro-igual-a-higiene confere que as duas concordam, para uma não andar sem a outra.
    [GeneratedRegex(@"(?<![\d.])((?:25[0-5]|2[0-4]\d|1?\d?\d)\.(?:25[0-5]|2[0-4]\d|1?\d?\d))\.(?:25[0-5]|2[0-4]\d|1?\d?\d)\.(?:25[0-5]|2[0-4]\d|1?\d?\d)(?![\d.]|\.x)")]
    private static partial Regex Ipv4();
    [GeneratedRegex(@"\b(?:sa1|st1)\.[A-Za-z0-9_.-]+")] private static partial Regex TokensDaConta();
    [GeneratedRegex(@"Bearer\s+[A-Za-z0-9._~+/=-]+", RegexOptions.IgnoreCase)] private static partial Regex Bearer();
    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]*")] private static partial Regex Jwt();

    readonly string _origem;
    readonly Func<bool> _paginaDaCascaEntregue;
    readonly Func<string> _tema;
    readonly string _versaoApp;
    readonly Action<string> _log;
    readonly FonteDeNovidades? _novidades;
    readonly FonteDeConfig? _config;
    readonly ConcurrentDictionary<string, int> _contadores = new(StringComparer.Ordinal);

    /// <summary>De qual navegador é esta ponte, para o <c>erro_web</c>: <c>casca</c>, <c>barra</c> ou <c>janela</c> (menus e faixa do palco).</summary>
    public string Superficie { get; init; } = "casca";
    /// <summary>O <c>app.iniciar</c> foi atendido (a casca mede a abertura por aqui).</summary>
    public Action? Iniciada { get; set; }

    /// <param name="origem">A origem da página da casca (<c>https://interface.streemu.invalid</c>).</param>
    /// <param name="paginaDaCascaEntregue">
    /// A casca já entregou a página dela? A página entregue por <c>NavigateToString</c> se apresenta como <c>about:blank</c> (a mesma regra do <see cref="ServidorDeRecursos.AceitaOrigemDaMensagem"/>
    /// e da insígnia interativa); navegar para o endereço de mentira em vez disso custaria uns 2 s medidos (um processo de renderização novo). Então o <c>about:blank</c> só vale enquanto a página
    /// entregue é a da casca; antes disso, ou depois de a casca cair, vira <c>origem_errada</c>.
    /// </param>
    /// <param name="tema">O tema de agora: <c>claro</c> ou <c>escuro</c>.</param>
    /// <param name="versaoApp">A versão do app (<c>Program.Version</c>).</param>
    /// <param name="log">Onde registrar (o log do app).</param>
    public Ponte(string origem, Func<bool> paginaDaCascaEntregue, Func<string> tema, string versaoApp, Action<string> log)
        : this(origem, paginaDaCascaEntregue, tema, versaoApp, log, null) { }

    /// <param name="novidades">De onde a tela Novidades lê as versões e as vistas e para onde manda marcar (F5). Nulo = a tela não está ligada e <c>novidades.*</c> são comandos desconhecidos.</param>
    /// <param name="config">De onde as Configurações lêem e para onde gravam (F6). Nulo = a tela não está ligada e <c>config.*</c> e <c>tela.abrir</c> são comandos desconhecidos; <c>atualizacao.procurar</c> também o é sem a ação <c>ProcurarAtualizacao</c> da fonte.</param>
    public Ponte(string origem, Func<bool> paginaDaCascaEntregue, Func<string> tema, string versaoApp, Action<string> log, FonteDeNovidades? novidades, FonteDeConfig? config = null)
    {
        _origem = origem; _paginaDaCascaEntregue = paginaDaCascaEntregue; _tema = tema; _versaoApp = versaoApp; _log = log; _novidades = novidades; _config = config;
    }

    /// <summary>Quantas mensagens foram descartadas ou recusadas por motivo (<see cref="Motivo"/>). Para os testes e o log; não vai à telemetria.</summary>
    public IReadOnlyDictionary<string, int> Contadores => new Dictionary<string, int>(_contadores);

    public int Contagem(string motivo) => _contadores.TryGetValue(motivo, out int n) ? n : 0;

    /// <summary>Há IP inteiro, token da conta (<c>sa1.</c>, <c>st1.</c>), Bearer ou JWT no texto? Detecta; não reescreve.</summary>
    public static bool TemDadoSensivel(string texto) => Ipv4().IsMatch(texto) || TokensDaConta().IsMatch(texto) || Bearer().IsMatch(texto) || Jwt().IsMatch(texto);

    // ------------------------------------------------------------------ entrada

    /// <summary>
    /// Uma mensagem da página. Devolve a resposta (JSON de uma linha) ou nulo se a mensagem foi descartada. Nunca lança.
    /// </summary>
    /// <param name="origem">De onde a mensagem veio (<c>e.Source</c> do <c>WebMessageReceived</c>).</param>
    /// <param name="json">O que a página postou, como JSON (<c>e.WebMessageAsJson</c>).</param>
    public string? Receber(string origem, string json)
    {
        _emTratamento = null;
        try
        {
            if (!OrigemValida(origem)) return Descartar(Motivo.OrigemErrada);
            if (json == null || Encoding.UTF8.GetByteCount(json) > TetoDeBytes) return Descartar(Motivo.GrandeDemais);
            JsonDocument doc;
            try { doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 }); }
            catch (JsonException) { return Descartar(Motivo.JsonInvalido); }
            using (doc)
            {
                var resposta = Tratar(doc.RootElement);
                _emTratamento = null; // o que chegar depois (ação assíncrona) não é deste comando
                return resposta;
            }
        }
        catch (Exception e)
        {
            if (_emTratamento is { } pedido) Telemetria.ErroWeb.DaPonte(Superficie, pedido, "falhou", e.GetType().Name); // um comando fixo lançou: a tela fica sem resposta
            _log($"Interface web: a ponte tropeçou numa mensagem ({e.GetType().Name}); descartada.");
            return null;
        }
    }

    bool OrigemValida(string? origem) =>
        origem != null && (origem == _origem || origem.StartsWith(_origem + "/", StringComparison.Ordinal) || (origem == "about:blank" && _paginaDaCascaEntregue()));

    string? Tratar(JsonElement raiz)
    {
        if (raiz.ValueKind != JsonValueKind.Object) return Descartar(Motivo.FormaInvalida);
        // sem um id de texto não há a quem responder: descarta (o id também não pode carregar IP nem token, porque a resposta o repete)
        if (!raiz.TryGetProperty("id", out var idJson) || idJson.ValueKind != JsonValueKind.String) return Descartar(Motivo.FormaInvalida);
        string id = idJson.GetString()!;
        if (id.Length == 0 || id.Length > TetoDoId || TemDadoSensivel(id)) return Descartar(Motivo.FormaInvalida);

        if (!raiz.TryGetProperty("v", out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int versao) || versao < 1)
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido da tela veio sem a versão do contrato. Reabra o Streemu; se continuar, avise o grupo.");
        if (!raiz.TryGetProperty("tipo", out var tipoJson) || tipoJson.ValueKind != JsonValueKind.String || tipoJson.GetString() is not { Length: > 0 and <= TetoDoTipo } tipo)
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido da tela veio sem o tipo. Reabra o Streemu; se continuar, avise o grupo.");
        if (versao > VersaoDoContrato)
            return Recusar(id, Motivo.VersaoNaoSuportada, "A tela é de uma versão mais nova que o app. Atualize o Streemu e abra de novo.");
        JsonElement dados = default;
        bool temDados = raiz.TryGetProperty("dados", out dados);
        if (AcharAcaoDeModulo(tipo, out var modulo, out var acao))
            return temDados && dados.ValueKind != JsonValueKind.Object
                ? Recusar(id, Motivo.RequisicaoInvalida, "Os dados do pedido da tela vieram fora do formato. Reabra o Streemu; se continuar, avise o grupo.", acao: tipo)
                : TratarModulo(id, tipo, modulo, acao, dados);
        if (!Comandos.Contains(tipo) || (tipo.StartsWith("novidades.", StringComparison.Ordinal) && _novidades == null)
            || (tipo == "tela.ir" && IrParaTela == null) || (tipo == "dialogo.responder" && ResponderDialogo == null) || (tipo == "dialogo.aberto" && DialogoAberto == null)
            || ((tipo.StartsWith("config.", StringComparison.Ordinal) || tipo == "tela.abrir") && _config == null)
            || (tipo == "atualizacao.procurar" && _config?.ProcurarAtualizacao == null)
            || (tipo.StartsWith("diag.", StringComparison.Ordinal) && Diagnostico == null)
            || (ComandoDaBarra(tipo) && Barra == null)
            || (!ComandoDaBarra(tipo) && (tipo.StartsWith("conta.", StringComparison.Ordinal) || tipo.StartsWith("sala.", StringComparison.Ordinal) || tipo.StartsWith("perfil.", StringComparison.Ordinal) || tipo.StartsWith("fichario.", StringComparison.Ordinal) || tipo.StartsWith("insignia.", StringComparison.Ordinal) || tipo.StartsWith("atelie.", StringComparison.Ordinal)) && Perfil == null))
            return Recusar(id, Motivo.ComandoDesconhecido, "O app não conhece esse pedido da tela. Atualize o Streemu; se continuar, avise o grupo.");
        if (temDados && dados.ValueKind != JsonValueKind.Object)
            return Recusar(id, Motivo.RequisicaoInvalida, "Os dados do pedido da tela vieram fora do formato. Reabra o Streemu; se continuar, avise o grupo.");

        _emTratamento = tipo; // a partir daqui o tipo é um da lista fechada
        return tipo switch
        {
            "app.erroDaPagina" => ErroDaPagina(id, dados),
            "app.iniciar" => Iniciar(id, dados),
            "novidades.obter" => NovidadesObter(id),
            "novidades.vistas" => NovidadesVistas(id, dados),
            "config.obter" => ConfigObter(id),
            "config.definir" => ConfigDefinir(id, dados),
            "config.categoria" => ConfigCategoria(id, dados),
            "tela.abrir" => TelaAbrir(id, dados),
            "atualizacao.procurar" => AtualizacaoProcurar(id),
            "diag.obter" => DiagObter(id),
            "diag.definirModo" => DiagDefinirModo(id, dados),
            "diag.acao" => DiagAcao(id, dados),
            "conta.visual.obter" => VisualObter(id),
            "conta.visual.escolher" => VisualEscolher(id, dados),
            "conta.destaque.definir" => DestaqueDefinir(id, dados),
            "fichario.visual.definir" => FicharioVisualDefinir(id, dados),
            "sala.membros" => SalaMembros(id),
            "perfil.fichario" => PerfilFichario(id, dados),
            "perfil.molduras" => PerfilMolduras(id),
            "fichario.ordem" => FicharioOrdem(id, dados),
            "insignia.carta" => InsigniaCarta(id, dados),
            "conta.insignia.vista" => InsigniaVista(id, dados),
            "fichario.dicas.vistas" => FicharioDicasVistas(id, dados),
            "atelie.acao" => AtelieAcao(id, dados),
            "barra.obter" => BarraObter(id),
            "barra.ir" => BarraIr(id, dados),
            "barra.recolher" => BarraRecolher(id, dados),
            "barra.hover" => BarraHover(id, dados),
            "barra.pronta" => BarraPronta(id),
            "sala.assistir" or "sala.convidar" or "arquivo.enviar" => BarraSobrePessoa(id, tipo, dados),
            "tela.ir" => TelaIr(id, dados),
            "dialogo.responder" => DialogoResponder(id, dados),
            "dialogo.aberto" => DialogoAbriu(id, dados),
            _ => Recusar(id, Motivo.ComandoDesconhecido, "O app não conhece esse pedido da tela. Atualize o Streemu; se continuar, avise o grupo."), // a lista fechada e o switch andam juntos
        };
    }

    // ------------------------------------------------------------------ comandos

    string? _emTratamento; // o comando conhecido que está sendo atendido (thread da tela)

    /// <summary>A página relata um erro dela. Nada do texto é confiado: o que não passa na regra vira "outro" ou não vai (<see cref="Telemetria.ErroWeb"/>).</summary>
    string ErroDaPagina(string id, JsonElement dados)
    {
        if (dados.ValueKind != JsonValueKind.Object)
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido da tela veio incompleto. Reabra o Streemu; se continuar, avise o grupo.");
        Telemetria.ErroWeb.DaPagina(Superficie, Texto(dados, "tipo"), Texto(dados, "onde"), Texto(dados, "contexto"));
        return Ok(id, new JsonObject());

        static string? Texto(JsonElement o, string nome) => o.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    string Iniciar(string id, JsonElement dados)
    {
        // CONTRATO 3.1: { interface: "app"|"web", versaoUi }. No app a interface é sempre "app": uma página que diz "web" está na ponte errada
        if (dados.ValueKind != JsonValueKind.Object
            || !dados.TryGetProperty("interface", out var interf) || interf.ValueKind != JsonValueKind.String
            || !dados.TryGetProperty("versaoUi", out var versaoUi) || versaoUi.ValueKind != JsonValueKind.String || versaoUi.GetString() is not { Length: > 0 and <= 64 })
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido de início da tela veio incompleto. Reabra o Streemu; se continuar, avise o grupo.");
        if (interf.GetString() != "app")
            return Recusar(id, Motivo.RequisicaoInvalida, "Esta tela diz que roda no navegador, mas quem responde é o app. Reabra o Streemu; se continuar, avise o grupo.");

        var capacidades = new JsonObject();
        foreach (var c in Capacidades) capacidades[c] = true;
        var saida = new JsonObject
        {
            ["versaoApp"] = _versaoApp,
            ["versaoContrato"] = VersaoDoContrato,
            ["capacidades"] = capacidades,
            ["bloqueadas"] = new JsonObject(),
            ["tema"] = _tema(),
        };
        if (Perfil?.DicasVistas is { } dicasVistas) saida["dicasVistas"] = new JsonArray(dicasVistas().Select(d => (JsonNode?)JsonValue.Create(d)).ToArray()); // as dicas da primeira vez já vistas neste PC (a página não tem localStorage)
        if (TelaIdAtual?.Invoke() is { } telaId && IdDeConta().IsMatch(telaId)) saida["telaId"] = telaId; // F7b: de quem é o fichário à vista (ausente = a própria)
        if (TelaAtual?.Invoke() is { Length: > 0 } tela) saida["tela"] = tela; // F6: a tela da casca à vista (a página pode abrir depois do aviso; o evento tela.aberta cobre as trocas)
        Iniciada?.Invoke();
        return Ok(id, saida);
    }

    // ------------------------------------------------------------------ saída

    /// <summary>O evento <c>app.tema</c> com o tema de agora.</summary>
    public string? EventoDeTema() => Evento("app.tema", new JsonObject { ["nome"] = _tema() });

    /// <summary>
    /// Um evento para a página (JSON de uma linha), ou nulo se o tipo não está na lista fechada ou os dados levam IP inteiro ou token (o evento é suprimido e o motivo vai ao log:
    /// um evento sem dono não tem a quem responder com erro).
    /// </summary>
    public string? Evento(string tipo, JsonObject dados)
    {
        if (!Eventos.Contains(tipo) && !EhEventoDeModulo(tipo)) { Contar(Motivo.EventoDesconhecido); return null; }
        string json = new JsonObject { ["v"] = VersaoDoContrato, ["tipo"] = tipo, ["dados"] = dados }.ToJsonString();
        if (TemDadoSensivel(json))
        {
            Contar(Motivo.DadoRecusado);
            Telemetria.ErroWeb.DaPonte(Superficie, tipo, Motivo.DadoRecusado);
            return null;
        }
        return json;
    }

    string Ok(string re, JsonNode dados, string? acao = null)
    {
        string json = new JsonObject { ["v"] = VersaoDoContrato, ["re"] = re, ["ok"] = true, ["dados"] = dados }.ToJsonString();
        // o filtro da saída: a resposta que levaria IP inteiro ou token é trocada por um erro (e nunca sai)
        return TemDadoSensivel(json)
            ? Recusar(re, Motivo.DadoRecusado, "O app não enviou a resposta porque ela levava um dado que não pode sair do PC (endereço ou chave). Reabra o Streemu; se continuar, avise o grupo.", acao: acao)
            : json;
    }

    /// <param name="defeito">Falso quando a recusa é uma regra do módulo (<see cref="RecusaDaPonte"/> sem <see cref="RecusaDaPonte.DefeitoDeContrato"/>). Com <paramref name="contar"/> falso (recusa normal de uso) também não vai à telemetria.</param>
    string Recusar(string re, string codigo, string frase, bool contar = true, bool defeito = true, string? acao = null)
    {
        if (contar) Contar(codigo);
        // defeito de contrato entre a página e o app: a página não relata estes códigos, então é o app quem conta
        if (contar && defeito && codigo is Motivo.ComandoDesconhecido or Motivo.RequisicaoInvalida or Motivo.DadoRecusado)
            Telemetria.ErroWeb.DaPonte(Superficie, acao ?? _emTratamento ?? "outra", codigo);
        return new JsonObject
        {
            ["v"] = VersaoDoContrato, ["re"] = re, ["ok"] = false,
            ["erro"] = new JsonObject { ["codigo"] = codigo, ["frase"] = frase },
        }.ToJsonString();
    }

    string? Descartar(string motivo) { Contar(motivo); return null; }

    /// <summary>Conta e registra, sem o conteúdo da mensagem. Uma página em laço não pode encher o log: as 5 primeiras de cada motivo e depois uma a cada 100.</summary>
    void Contar(string motivo)
    {
        int n = _contadores.AddOrUpdate(motivo, 1, (_, atual) => atual + 1);
        if (n <= 5 || n % 100 == 0) _log($"Interface web: mensagem da página recusada pela ponte ({motivo}, {n}ª vez).");
    }
}

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Streemu.Ui.Web;

/// <summary>Um envio do histórico de séries da live (spec 018, 6.1) como a página o vê: só o que a lista mostra. <c>Id</c> é opaco (nunca o id do servidor nem um caminho) e <c>Motivo</c> é da lista <see cref="DiagnosticoDaPonte.Motivos"/>.</summary>
internal sealed record EnvioParaAPagina(string Id, DateTime QuandoUtc, string Motivo, bool Anonimo, int Arquivos, int Kb);

/// <summary>
/// O estado do diagnóstico como a página o vê (<c>diag.obter</c>): tudo em lista fechada ou número. <c>Modo</c>, <c>Estado</c> e <c>Motivo</c> de cada envio são os das listas de <see cref="DiagnosticoDaPonte"/>;
/// a ponte confere de novo na saída. Nenhum texto livre, caminho, nome ou endereço.
/// </summary>
internal sealed record DiagnosticoParaAPagina(string Modo, string Estado, DateTime? UltimoOkUtc, bool SoQuandoMarcar, string? Atalho, IReadOnlyList<EnvioParaAPagina> Historico);

/// <summary>
/// De onde a ponte lê e para onde manda o Diagnóstico das Configurações (F9): quem monta é a <c>MainForm</c> (<c>MainForm.DiagnosticoWeb.cs</c>), com o mesmo estado e os mesmos métodos da página WinForms. Chamado na thread da tela.
/// </summary>
/// <param name="Obter">O estado de agora.</param>
/// <param name="DefinirModo">Grava o modo (<see cref="DiagnosticoDaPonte.Modos"/>, já validado) pelo mesmo caminho dos interruptores do WinForms e devolve o modo que ficou.</param>
/// <param name="Acao">Abre a janela ou faz a ação de um botão (<see cref="DiagnosticoDaPonte.Acoes"/>, já validada). Devolve verdadeiro se fez (copiar roda na hora) ou deixou na fila (as janelas abrem depois da resposta); falso se descartou (já há um pedido esperando a vez) ou falhou.</param>
internal sealed record FonteDeDiagnostico(Func<DiagnosticoParaAPagina> Obter, Func<string, string> DefinirModo, Func<string, bool> Acao);

/// <summary>As listas fechadas do Diagnóstico na ponte (docs/CONTRATO-INTERFACE.md, 3.8): nada fora delas sai ou entra.</summary>
internal static class DiagnosticoDaPonte
{
    /// <summary>Os três estados da spec 018 (<c>Envio.ModoEnvio</c>: Completo, Anonimo, Desligado).</summary>
    public static readonly IReadOnlyList<string> Modos = ["ligado", "anonimo", "desligado"];

    /// <summary>O resumo: <c>preparando</c> (ainda sem confirmação do servidor, ou esperando a faixa, a conta ou a próxima abertura), <c>ok</c> (em dia), <c>erro</c> (falhando) e <c>desligado</c>.</summary>
    public static readonly IReadOnlyList<string> Estados = ["preparando", "ok", "erro", "desligado"];

    /// <summary>Por que a série subiu (<c>Telemetria.Disparo</c>); o que não é nenhum deles (envio antigo, motivo vazio) vira <c>outro</c>.</summary>
    public static readonly IReadOnlyList<string> Motivos = ["marcou", "falhaGrave", "problemaNaLive", "pedidoDeAmigo", "outro"];

    /// <summary>Os botões da página que abrem janela ou agem no PC: os mesmos da tela WinForms.</summary>
    public static readonly IReadOnlyList<string> Acoes = ["marcar", "copiarRelatorio", "abrirPastaLogs"];

    /// <summary>O histórico guarda 30 dias; a página recebe no máximo isto (o mais novo primeiro).</summary>
    public const int TetoDoHistorico = 30;

    /// <summary>"Marcar problema" com o diagnóstico Desligado: o padrão é não enviar, e sem nada para mandar só existe o Fechar.</summary>
    public static DialogoWeb PerguntaDaMarcacaoDesligada(string texto, bool temItens)
    {
        var botoes = new List<BotaoDoDialogo> { new("nao", temItens ? "Não enviar" : "Fechar") };
        if (temItens) botoes.Add(new("enviar", "Enviar só isto"));
        return new DialogoWeb("Problema marcado", texto, botoes, Padrao: "nao");
    }
}

internal sealed partial class Ponte
{
    /// <summary>O evento novo da F9. <c>diag.mudou</c>: o modo, o resumo, o interruptor da série ou o histórico mudaram; os dados são os do <c>diag.obter</c>. PROPOSTA ao dono do Motor (spec 045 D7).</summary>
    public const string EventoDiagMudou = "diag.mudou";

    /// <summary>De onde o Diagnóstico lê e para onde grava (F9). Nulo = a categoria não está ligada e <c>diag.*</c> são comandos desconhecidos.</summary>
    internal FonteDeDiagnostico? Diagnostico { get; init; }

    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,32}$")] private static partial Regex IdOpaco();

    /// <summary>Os dados do <c>diag.obter</c> e do evento <c>diag.mudou</c>, conferidos contra as listas fechadas (valor fora delas vira o mais seguro: <c>desligado</c>, <c>outro</c>).</summary>
    JsonObject MontarDiagnostico(DiagnosticoParaAPagina? montado = null)
    {
        var d = montado ?? Diagnostico!.Obter();
        var historico = new JsonArray();
        foreach (var e in d.Historico.Take(DiagnosticoDaPonte.TetoDoHistorico))
        {
            if (!IdOpaco().IsMatch(e.Id)) continue; // um id que não é opaco (caminho, nome) nunca sai
            historico.Add(new JsonObject
            {
                ["id"] = e.Id,
                ["quandoUtc"] = DataIso(e.QuandoUtc),
                ["motivo"] = DiagnosticoDaPonte.Motivos.Contains(e.Motivo) ? e.Motivo : "outro",
                ["anonimo"] = e.Anonimo,
                ["arquivos"] = Math.Max(0, e.Arquivos),
                ["kb"] = Math.Max(0, e.Kb),
            });
        }
        var saida = new JsonObject
        {
            ["modo"] = DiagnosticoDaPonte.Modos.Contains(d.Modo) ? d.Modo : "desligado",
            ["estado"] = DiagnosticoDaPonte.Estados.Contains(d.Estado) ? d.Estado : "preparando",
            ["ultimoOkUtc"] = d.UltimoOkUtc is { } ok ? DataIso(ok) : null,
            ["soQuandoMarcar"] = d.SoQuandoMarcar,
            ["historico"] = historico,
        };
        // o atalho só vai se for texto de tecla (ex.: "Ctrl+Alt+B"): letras, números e "+"; qualquer outra coisa não sai
        if (d.Atalho is { Length: > 0 and <= 24 } atalho && atalho.All(c => char.IsAsciiLetterOrDigit(c) || c == '+')) saida["atalho"] = atalho;
        return saida;
    }

    static string DataIso(DateTime quando) => quando.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>O evento <c>diag.mudou</c> com o estado de agora (ou com o <paramref name="montado"/>, que quem chama já leu: evita ler o disco duas vezes), ou nulo se a categoria não está ligada.</summary>
    public string? EventoDeDiagnostico(DiagnosticoParaAPagina? montado = null) => Diagnostico == null ? null : Evento(EventoDiagMudou, MontarDiagnostico(montado));

    /// <summary>CONTRATO 3.8, <c>diag.obter</c>: <c>{}</c> → <c>{ modo, estado, ultimoOkUtc, soQuandoMarcar, atalho?, historico }</c>.</summary>
    string DiagObter(string id) => Ok(id, MontarDiagnostico());

    /// <summary>
    /// PROPOSTA (F9), <c>diag.definirModo</c>: <c>{ modo }</c> → <c>{ modo }</c>. <c>modo</c> só de <see cref="DiagnosticoDaPonte.Modos"/>; fora da lista, ou que não é texto, é <c>valor_invalido</c> (nada muda);
    /// sem o campo, <c>requisicao_invalida</c>. Só com as Configurações à vista na casca (a mesma regra do <c>config.categoria</c>).
    /// </summary>
    string DiagDefinirModo(string id, JsonElement dados)
    {
        if (dados.ValueKind != JsonValueKind.Object || !dados.TryGetProperty("modo", out var m))
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido de mudar o diagnóstico veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.");
        if (m.ValueKind != JsonValueKind.String || m.GetString() is not { } modo || !DiagnosticoDaPonte.Modos.Contains(modo))
            return Recusar(id, Motivo.ValorInvalido, "O estado do diagnóstico tem que ser ligado, anônimo ou desligado. Reabra o Streemu; se continuar, avise o grupo.");
        if (TelaAtual?.Invoke() != "configuracoes")
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido de mudar o diagnóstico veio com as Configurações fora da vista. Reabra o Streemu; se continuar, avise o grupo.", contar: false);
        return Ok(id, new JsonObject { ["modo"] = Diagnostico!.DefinirModo(modo) });
    }

    /// <summary>
    /// PROPOSTA (F9), <c>diag.acao</c>: <c>{ acao }</c> → <c>{}</c>. <c>acao</c> só de <see cref="DiagnosticoDaPonte.Acoes"/> (os botões da página WinForms); fora da lista é <c>requisicao_invalida</c>.
    /// Só com as Configurações à vista na casca. A janela abre depois da resposta; copiar o relatório roda antes dela. Se a fonte diz que não fez (descartada com um pedido na fila, ou a cópia falhou) a resposta é <c>requisicao_invalida</c> com a frase do motivo.
    /// </summary>
    string DiagAcao(string id, JsonElement dados)
    {
        if (dados.ValueKind != JsonValueKind.Object || !dados.TryGetProperty("acao", out var a) || a.ValueKind != JsonValueKind.String || a.GetString() is not { } acao || !DiagnosticoDaPonte.Acoes.Contains(acao))
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido do botão do diagnóstico veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.");
        if (TelaAtual?.Invoke() != "configuracoes")
            return Recusar(id, Motivo.RequisicaoInvalida, "O pedido do botão do diagnóstico veio com as Configurações fora da vista. Reabra o Streemu; se continuar, avise o grupo.", contar: false);
        // ok só quando a ação foi feita (copiar) ou ficou na fila da janela (as que abrem janela); senão a página não pode dizer "copiado" nem fingir que abriu
        if (!Diagnostico!.Acao(acao))
            return Recusar(id, Motivo.RequisicaoInvalida, acao == "copiarRelatorio"
                ? "Não consegui copiar o relatório. Feche o programa que está usando a área de transferência e tente de novo."
                : "O app não conseguiu fazer isso agora. Espere um instante e clique de novo; se continuar, reabra o Streemu.", contar: false);
        return Ok(id, new JsonObject());
    }
}

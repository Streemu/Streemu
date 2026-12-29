using System.Text.Json.Nodes;
using Streemu.Net;

namespace Streemu.Telemetria;

/// <summary>
/// O que a telemetria diz sobre quem está na interface nova ou na antiga (spec 053; TELEMETRIA.md). Listas fechadas, sem texto livre nem dado pessoal; saem pela mesma <c>SessaoLocal.Evento</c>
/// (ou no bloco <c>web</c> do <c>telemetria_custo</c>) dos outros, então diagnóstico desligado e modo anônimo valem igual. Só observa: nada aqui muda decisão.
/// </summary>
public static class InterfaceNovaEventos
{
    /// <summary>Alguém escolheu (convite ou Configurações), ou o app escolheu por uma instalação nova.</summary>
    public const string TipoEscolha = "interface_escolha";
    /// <summary>A casca das telas voltou numa nova tentativa da mesma sessão.</summary>
    public const string TipoRecuperada = "interface_web_recuperada";

    /// <summary><c>acao</c>: <c>aceitou</c>/<c>recusou</c> no convite, <c>ligou</c>/<c>desligou</c> em Sistema; <c>origem</c>; <c>gravou</c> = o servidor confirmou;
    /// <c>de_novo</c> (só no convite, só quando verdadeiro) = a conta já tinha recusado ou desligado antes desta rodada (spec 053, 4.11).</summary>
    public static JsonObject Escolha(bool nova, bool peloConvite, bool gravou, bool jaTinhaEscolhido = false)
    {
        var o = new JsonObject
        {
            ["acao"] = peloConvite ? nova ? "aceitou" : "recusou" : nova ? "ligou" : "desligou",
            ["origem"] = peloConvite ? "convite" : "sistema",
            ["gravou"] = gravou,
        };
        if (peloConvite && jaTinhaEscolhido) o["de_novo"] = true;
        return o;
    }

    /// <summary>Instalação nova: o app aceitou por quem nunca escolheu (spec 053, 4.12).</summary>
    public static JsonObject PorPadrao(bool gravou) => new() { ["acao"] = "padrao", ["origem"] = "instalacao", ["gravou"] = gravou };

    /// <summary><c>como</c>: <c>automatica</c> ou <c>botao</c>; <c>tentativa</c>: qual da sessão deu certo; <c>ms</c>: do começo dela até a casca voltar.</summary>
    public static JsonObject Recuperada(bool peloBotao, int tentativa, double ms) => new()
    {
        ["como"] = peloBotao ? "botao" : "automatica",
        ["tentativa"] = Math.Clamp(tentativa, 1, 99),
        ["ms"] = (int)Math.Clamp(ms, 0, 3_600_000),
    };

    /// <summary>
    /// Por que este PC está na interface antiga (campo <c>motivo_antiga</c>), o primeiro que valer: <c>variavel</c> (STREEMU_UI=winforms), <c>pc_desistiu</c>, <c>recusou_antes</c> (recusou numa rodada anterior e o convite novo está pendente; 4.11), <c>nao_quis</c> (a conta escolheu e não
    /// aceita; vale mesmo sem o WebView2), <c>sem_runtime</c>, <c>falhou</c> (não abriu ou caiu nesta sessão), <c>abrindo</c> (ligada e a casca ainda não de pé), <c>nao_respondeu</c> (convite
    /// pendente), <c>sem_convite</c> (o servidor respondeu) ou <c>sem_resposta</c> (conta não lida ou sem conta). Com <c>STREEMU_UI=web</c> a desistência do PC e a escolha da conta não contam.
    /// </summary>
    public static string MotivoDaAntiga(string? variavel, bool pcDesistiu, MotivoDoFallbackWeb? falha, bool ligada, bool semRuntime, InterfaceNovaDaConta conta, bool servidorRespondeu)
    {
        string? v = variavel?.Trim().ToLowerInvariant();
        if (v == "winforms") return "variavel";
        if (v != "web")
        {
            if (pcDesistiu) return "pc_desistiu";
            if (conta is { Escolheu: true, Aceita: false }) return conta.Convite ? "recusou_antes" : "nao_quis";
        }
        bool quer = v == "web" || ligada || conta.Aceita;
        if (falha == MotivoDoFallbackWeb.RuntimeAusente || semRuntime && (quer || conta.Convite)) return "sem_runtime";
        if (falha != null) return "falhou";
        if (quer) return "abrindo";
        if (conta.Convite) return "nao_respondeu";
        return servidorRespondeu ? "sem_convite" : "sem_resposta";
    }
}

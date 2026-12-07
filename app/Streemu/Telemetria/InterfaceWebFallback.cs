using System.Text.Json.Nodes;

namespace Streemu.Telemetria;

/// <summary>Por que a interface web (casca WebView2, spec 048) voltou para o WinForms. Lista fechada, sem texto livre: motivo novo só entra aqui, com o mesmo código na doc (TELEMETRIA.md). Nenhum painel ou relay conhece o tipo ainda (o evento é lido nos eventos da sessão).</summary>
public enum MotivoDoFallbackWeb
{
    /// <summary>O runtime da WebView2 não existe neste PC.</summary>
    RuntimeAusente,
    /// <summary>A criação do ambiente ou do navegador lançou exceção.</summary>
    CriarFalhou,
    /// <summary>A criação passou de 10 s.</summary>
    CriarDemorou,
    /// <summary>O processo do navegador (ou o do renderizador, pela segunda vez) caiu com a página aberta.</summary>
    ProcessoCaiu,
}

/// <summary>
/// O evento <c>interface_web_fallback</c> (spec 048, 3.2): a interface web não abriu ou caiu e o app ficou na interface de sempre. Só observa: nada aqui muda decisão.
/// Dois campos, os dois fechados: <c>motivo</c> (código da lista) e <c>quedas</c> (inteiro: quantas quedas de processo a sessão já teve). Nada de texto da exceção, do caminho
/// do runtime nem da versão (a versão do runtime já está no perfil). Sai pela mesma <c>SessaoLocal.Evento</c> dos outros eventos, então diagnóstico desligado e modo anônimo valem igual.
/// </summary>
public static class InterfaceWebFallback
{
    public const string Tipo = "interface_web_fallback";

    /// <summary>O código do motivo, exatamente o da doc: <c>runtime_ausente</c>, <c>criar_falhou</c>, <c>criar_demorou</c>, <c>processo_caiu</c>.</summary>
    public static string Codigo(MotivoDoFallbackWeb motivo) => motivo switch
    {
        MotivoDoFallbackWeb.RuntimeAusente => "runtime_ausente",
        MotivoDoFallbackWeb.CriarFalhou => "criar_falhou",
        MotivoDoFallbackWeb.CriarDemorou => "criar_demorou",
        MotivoDoFallbackWeb.ProcessoCaiu => "processo_caiu",
        _ => throw new ArgumentOutOfRangeException(nameof(motivo)),
    };

    /// <summary>Os campos do evento (sem os que a sessão acrescenta: tipo, eid, hora).</summary>
    public static JsonObject Evento(MotivoDoFallbackWeb motivo, int quedas) =>
        new() { ["motivo"] = Codigo(motivo), ["quedas"] = Math.Clamp(quedas, 0, 99) };
}

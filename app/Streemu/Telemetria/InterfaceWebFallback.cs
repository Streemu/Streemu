using System.Text.Json.Nodes;

namespace Streemu.Telemetria;

/// <summary>Por que a interface web (casca WebView2, spec 048) voltou para o WinForms. Lista fechada, sem texto livre: motivo novo só entra aqui, com o mesmo código na doc (TELEMETRIA.md). Nenhum painel ou relay conhece o tipo ainda (o evento é lido nos eventos da sessão).</summary>
public enum MotivoDoFallbackWeb
{
    /// <summary>O runtime da WebView2 não existe neste PC.</summary>
    RuntimeAusente,
    /// <summary>A criação do ambiente ou do navegador lançou exceção.</summary>
    CriarFalhou,
    /// <summary>A criação passou do prazo (10 s; 20 s na abertura depois de uma atualização e na tentativa nova).</summary>
    CriarDemorou,
    /// <summary>O processo do navegador (ou o do renderizador, pela segunda vez) caiu com a página aberta.</summary>
    ProcessoCaiu,
    /// <summary>A página da barra carregou e nunca avisou que desenhou (<c>barra.pronta</c>). Só a barra.</summary>
    SemPronta,
}

/// <summary>Qual das duas WebView2 do app caiu (spec 048, F8b): a da casca das telas ou a da barra lateral. Lista fechada: sem isto, a falha da barra e a das telas cairiam juntas no mesmo evento.</summary>
public enum SuperficieWeb
{
    /// <summary>A casca das telas (Novidades, Configurações).</summary>
    Casca,
    /// <summary>A barra lateral.</summary>
    Barra,
}

/// <summary>
/// O evento <c>interface_web_fallback</c> (spec 048, 3.2): a interface web não abriu ou caiu e o app ficou na interface de sempre. Só observa: nada aqui muda decisão.
/// Três campos (mais <c>pc_desistiu</c>, <c>true</c>, só quando esta falha fechou as 3 seguidas do PC; spec 053), todos fechados: <c>motivo</c> (código da lista), <c>quedas</c> (inteiro: quantas quedas de processo a sessão daquela superfície já teve) e <c>superficie</c> (<c>casca</c> ou <c>barra</c>).
/// Nada de texto da exceção, do caminho do runtime nem da versão (a versão do runtime já está no perfil). Sai pela mesma <c>SessaoLocal.Evento</c> dos outros eventos, então diagnóstico desligado e modo
/// anônimo valem igual, e o texto passa pela <c>Higiene</c> no envio como o de todo evento.
/// </summary>
public static class InterfaceWebFallback
{
    public const string Tipo = "interface_web_fallback";

    /// <summary>O código do motivo, exatamente o da doc: <c>runtime_ausente</c>, <c>criar_falhou</c>, <c>criar_demorou</c>, <c>processo_caiu</c>, <c>sem_pronta</c>.</summary>
    public static string Codigo(MotivoDoFallbackWeb motivo) => motivo switch
    {
        MotivoDoFallbackWeb.RuntimeAusente => "runtime_ausente",
        MotivoDoFallbackWeb.CriarFalhou => "criar_falhou",
        MotivoDoFallbackWeb.CriarDemorou => "criar_demorou",
        MotivoDoFallbackWeb.ProcessoCaiu => "processo_caiu",
        MotivoDoFallbackWeb.SemPronta => "sem_pronta",
        _ => throw new ArgumentOutOfRangeException(nameof(motivo)),
    };

    /// <summary>O código da superfície, exatamente o da doc: <c>casca</c> ou <c>barra</c>.</summary>
    public static string Codigo(SuperficieWeb superficie) => superficie switch
    {
        SuperficieWeb.Casca => "casca",
        SuperficieWeb.Barra => "barra",
        _ => throw new ArgumentOutOfRangeException(nameof(superficie)),
    };

    /// <summary>Os campos do evento (sem os que a sessão acrescenta: tipo, eid, hora).</summary>
    public static JsonObject Evento(MotivoDoFallbackWeb motivo, int quedas, SuperficieWeb superficie = SuperficieWeb.Casca, bool pcDesistiu = false)
    {
        var e = new JsonObject { ["motivo"] = Codigo(motivo), ["quedas"] = Math.Clamp(quedas, 0, 99), ["superficie"] = Codigo(superficie) };
        if (pcDesistiu) e["pc_desistiu"] = true; // spec 053, 4.5: esta falha fechou 3 seguidas e o PC voltou para a WinForms; só vai quando é verdade (ausente = não)
        return e;
    }
}

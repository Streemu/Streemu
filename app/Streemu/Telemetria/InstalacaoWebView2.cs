using System.Text.Json.Nodes;
using Streemu.Ui.Web;

namespace Streemu.Telemetria;

/// <summary>O que aconteceu com a oferta de instalar o WebView2 (spec 053, 4.10). Lista fechada.</summary>
internal enum AcaoWebView2 { Oferecido, Aceito, Instalado, Falhou, Recusado, Cancelado }

/// <summary>De onde o cartão veio: o convite ou a opção de Sistema. Lista fechada.</summary>
internal enum OrigemWebView2 { Convite, Sistema }

/// <summary>
/// O evento <c>webview2_instalacao</c> (docs/TELEMETRIA.md): <c>acao</c>, <c>origem</c>, <c>motivo</c> (só em <c>falhou</c>, códigos de <see cref="InstaladorDoWebView2.Codigo"/>) e
/// <c>duracao_s</c> (só em <c>instalado</c> e <c>falhou</c>). Mais dois booleanos, só quando verdadeiros (spec 053, 4.14): <c>orfa</c> (arquivos sumidos com o registro dizendo que há runtime; em
/// <c>oferecido</c>, <c>instalado</c> e <c>falhou</c>) e <c>conserto</c> (o instalador rodou com administrador; em <c>instalado</c> e <c>falhou</c>). Nada mais: sem caminho, versão nem texto de erro. Sai pela <c>SessaoLocal.Evento</c>, como os outros.
/// </summary>
internal static class InstalacaoWebView2
{
    public const string Tipo = "webview2_instalacao";

    public static string Codigo(AcaoWebView2 acao) => acao switch
    {
        AcaoWebView2.Oferecido => "oferecido",
        AcaoWebView2.Aceito => "aceito",
        AcaoWebView2.Instalado => "instalado",
        AcaoWebView2.Falhou => "falhou",
        AcaoWebView2.Recusado => "recusado",
        AcaoWebView2.Cancelado => "cancelado",
        _ => throw new ArgumentOutOfRangeException(nameof(acao)),
    };

    public static string Codigo(OrigemWebView2 origem) => origem switch
    {
        OrigemWebView2.Convite => "convite",
        OrigemWebView2.Sistema => "sistema",
        _ => throw new ArgumentOutOfRangeException(nameof(origem)),
    };

    public static JsonObject Evento(AcaoWebView2 acao, OrigemWebView2 origem, ResultadoDaInstalacao? motivo = null, TimeSpan? duracao = null, bool orfa = false, bool conserto = false)
    {
        var e = new JsonObject { ["acao"] = Codigo(acao), ["origem"] = Codigo(origem) };
        if (acao == AcaoWebView2.Falhou && motivo is { } m) e["motivo"] = InstaladorDoWebView2.Codigo(m);
        if (acao is AcaoWebView2.Instalado or AcaoWebView2.Falhou && duracao is { } d) e["duracao_s"] = (int)Math.Clamp(d.TotalSeconds, 0, 3600);
        if (orfa && acao is AcaoWebView2.Oferecido or AcaoWebView2.Instalado or AcaoWebView2.Falhou) e["orfa"] = true;
        if (conserto && acao is AcaoWebView2.Instalado or AcaoWebView2.Falhou) e["conserto"] = true;
        return e;
    }
}

/// <summary>O envio do evento na sessão do app: "oferecido" no máximo uma vez por origem, e falha de telemetria nunca chega à pessoa.</summary>
internal sealed class RegistroWebView2(Action<string, JsonObject> enviar)
{
    readonly HashSet<OrigemWebView2> _oferecidas = new();

    public void Registrar(AcaoWebView2 acao, OrigemWebView2 origem, ResultadoDaInstalacao? motivo = null, TimeSpan? duracao = null, bool orfa = false, bool conserto = false)
    {
        try
        {
            if (acao == AcaoWebView2.Oferecido && !_oferecidas.Add(origem)) return;
            enviar(InstalacaoWebView2.Tipo, InstalacaoWebView2.Evento(acao, origem, motivo, duracao, orfa, conserto));
        }
        catch (Exception) { /* a telemetria não atrapalha a instalação */ }
    }
}

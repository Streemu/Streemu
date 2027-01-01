using System.Text.Json.Nodes;
using Streemu.Net;

namespace Streemu.Ui.Web;

/// <summary>O que a janela (MainForm.OutrasVersoesWeb.cs) dá ao cartão "outras versões" do Início (spec 063, 4): a página só vê o que falta, nunca o token.</summary>
internal sealed class FonteDasOutrasVersoes
{
    /// <summary>O que falta para a conta deste PC conhecer; vazio = não mostrar (inclusive enquanto o app segura o cartão).</summary>
    public required Func<IReadOnlyList<string>> Faltam { get; init; }
    /// <summary>A página perguntou o estado: vale consultar o servidor, se ainda falta nesta abertura.</summary>
    public required Action Conferir { get; init; }
    public required Action Mostrou { get; init; }
    /// <summary>"ver" ou "fechou".</summary>
    public required Action<string> Responder { get; init; }
}

/// <summary>O módulo <c>outrasversoes</c> (docs/CONTRATO-INTERFACE.md, "Outras versões"). Nenhuma ação leva dado.</summary>
internal static class OutrasVersoesDaPonte
{
    public const string Nome = "outrasversoes";

    public static JsonObject Estado(IReadOnlyList<string> faltam) => new() { ["faltam"] = new JsonArray([.. faltam.Select(v => (JsonNode)v)]) };

    public static ModuloDaPonte Modulo(FonteDasOutrasVersoes fonte) =>
        // global: a consulta chega quando chegar, e o estado só viaja quando muda
        new ModuloDaPonte(Nome, () => { fonte.Conferir(); return Estado(fonte.Faltam()); }, global: true)
            .Acao("mostrou", _ => { fonte.Mostrou(); return null; })
            .Acao(OutrasVersoes.AcaoVer, _ => { fonte.Responder(OutrasVersoes.AcaoVer); return null; })
            .Acao(OutrasVersoes.AcaoFechou, _ => { fonte.Responder(OutrasVersoes.AcaoFechou); return null; });
}

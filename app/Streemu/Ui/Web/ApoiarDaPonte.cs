using System.Text.Json.Nodes;

namespace Streemu.Ui.Web;

/// <summary>O que a janela (MainForm.ApoiarWeb.cs) dá à tela Apoiar da casca: a mesma regra da <see cref="ApoiarTela"/> (só abre o site; nada de pagamento no app).</summary>
internal sealed class FonteDoApoiar
{
    /// <summary>O último "Apoiar no site" não conseguiu abrir o navegador.</summary>
    public required Func<bool> Falhou { get; init; }
    public required Action Abrir { get; init; }
    /// <summary>Copia o endereço curto; falso = o Windows não deixou.</summary>
    public required Func<bool> Copiar { get; init; }
    /// <summary>A arte do tema ("claro" ou "escuro") como <c>data:</c>.</summary>
    public required Func<string, Task<string?>> Arte { get; init; }
}

/// <summary>O módulo <c>apoiar</c> (docs/CONTRATO-INTERFACE.md, "Fatia F").</summary>
internal static class ApoiarDaPonte
{
    public const string Nome = "apoiar";
    public const string FraseCopiaFalhou = "Não deu para copiar. Anote o endereço: " + ApoiarLayout.EnderecoCurto;

    public static JsonObject Estado(bool falhou) => new()
    {
        ["recado"] = ApoiarLayout.Recado,
        ["assinatura"] = ApoiarLayout.Assinatura,
        ["botao"] = ApoiarLayout.TextoBotao,
        ["copiar"] = ApoiarLayout.TextoCopiar,
        ["endereco"] = ApoiarLayout.EnderecoCurto,
        ["aviso"] = falhou ? ApoiarLayout.TextoAviso : null,
    };

    public static ModuloDaPonte Modulo(FonteDoApoiar fonte) =>
        new ModuloDaPonte(Nome, () => Estado(fonte.Falhou()))
            .Acao("abrir", _ => { fonte.Abrir(); return new JsonObject { ["ok"] = !fonte.Falhou() }; })
            .Acao("copiar", _ => fonte.Copiar() ? null : throw new RecusaDaPonte(Ponte.Motivo.Falhou, FraseCopiaFalhou))
            .AcaoAsync("arte", async (dados, _) =>
            {
                string tema = dados.UmDe("tema", "claro", "escuro");
                return new JsonObject { ["tema"] = tema, ["url"] = await fonte.Arte(tema) };
            });
}

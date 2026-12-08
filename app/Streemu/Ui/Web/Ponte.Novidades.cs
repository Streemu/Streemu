using System.Text.Json;
using System.Text.Json.Nodes;
using Streemu.Util;

namespace Streemu.Ui.Web;

/// <summary>
/// De onde a ponte lê a tela Novidades (F5): as versões do texto embutido, as chaves que a pessoa já viu (nulo = primeira vez) e para onde mandar marcar. Quem monta é a <c>MainForm</c>, com o mesmo
/// estado e o mesmo selo da tela WinForms: as duas interfaces enxergam as mesmas vistas. Chamado na thread da tela.
/// </summary>
internal sealed record FonteDeNovidades(Func<IReadOnlyList<VersaoNovidade>> Versoes, Func<IReadOnlyList<string>?> Vistas, Action<IReadOnlyList<string>> MarcarVistas);

internal sealed partial class Ponte
{
    /// <summary>Uma chave de item tem 12 hex (<see cref="Novidades.Chave"/>); o teto de tamanho é folgado, só para recusar entrada absurda sem olhar o conteúdo.</summary>
    const int TetoDaChave = 64;

    /// <summary>CONTRATO 3.5, <c>novidades.obter</c>: <c>{ versaoInstalada, versoes: [{ rotulo, data, resumo, obrigatoria, itens: [{ grupo, titulo, detalhe, chave }] }], vistas: string[] | null }</c>.</summary>
    string NovidadesObter(string id)
    {
        var fonte = _novidades!;
        var versoes = new JsonArray();
        foreach (var v in fonte.Versoes())
        {
            var itens = new JsonArray();
            foreach (var i in v.Itens)
                itens.Add(new JsonObject { ["grupo"] = i.Grupo, ["titulo"] = i.Titulo, ["detalhe"] = i.Detalhe, ["chave"] = i.Chave });
            versoes.Add(new JsonObject
            {
                ["rotulo"] = v.NaoLancado ? "Não lançado" : v.Versao,
                ["data"] = v.Data is { } d ? d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : null,
                ["resumo"] = v.Resumo,
                ["obrigatoria"] = v.Obrigatoria,
                ["itens"] = itens,
            });
        }
        JsonArray? vistas = null; // nulo = primeira vez (a página não mostra nada como novo); no JSON sai o literal null
        if (fonte.Vistas() is { } lista)
        {
            vistas = new JsonArray();
            foreach (var k in lista) vistas.Add(k);
        }
        return Ok(id, new JsonObject { ["versaoInstalada"] = _versaoApp, ["versoes"] = versoes, ["vistas"] = vistas });
    }

    /// <summary>
    /// CONTRATO 3.5, <c>novidades.vistas</c>: <c>{ chaves: string[] }</c> → <c>{}</c>. Marca as chaves como vistas (para quem lê fora da janela do app; a casca do app marca ao SAIR da tela, pela mesma regra do
    /// WinForms). Recusa, sem marcar nada, lista com mais de <see cref="Novidades.TetoDeVistas"/> chaves, chave que não é texto, vazia, grande demais ou que não existe nas versões.
    /// </summary>
    string NovidadesVistas(string id, JsonElement dados)
    {
        const string frase = "O pedido de marcar novidades como vistas veio fora do formato. Reabra o Streemu; se continuar, avise o grupo.";
        if (dados.ValueKind != JsonValueKind.Object || !dados.TryGetProperty("chaves", out var chaves) || chaves.ValueKind != JsonValueKind.Array || chaves.GetArrayLength() > Novidades.TetoDeVistas)
            return Recusar(id, Motivo.RequisicaoInvalida, frase);
        var fonte = _novidades!;
        var existentes = new HashSet<string>(fonte.Versoes().SelectMany(v => v.Itens.Select(i => i.Chave)), StringComparer.Ordinal);
        var pedidas = new List<string>();
        foreach (var c in chaves.EnumerateArray())
        {
            if (c.ValueKind != JsonValueKind.String || c.GetString() is not { Length: > 0 and <= TetoDaChave } chave || !existentes.Contains(chave))
                return Recusar(id, Motivo.RequisicaoInvalida, frase);
            pedidas.Add(chave);
        }
        fonte.MarcarVistas(pedidas);
        return Ok(id, new JsonObject());
    }
}

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Streemu.Telemetria;
using Streemu.Util;

namespace Streemu.Ui.Web;

/// <summary>
/// O módulo <c>detalhes</c> do Diagnóstico (CONTRATO 3.8): os textos que a tela WinForms mostrava em janelas e o registro ao vivo. Tudo o que é linha de log passa por <see cref="Linha"/> antes de ir à página.
/// </summary>
internal static partial class DetalhesDaPonte
{
    public const int TetoDeLinhas = 200;
    public const int TetoDaLinha = 400;
    const int TetoDoTexto = 60_000;

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")] private static partial Regex Email();

    /// <summary>
    /// A linha como pode sair: a mesma limpeza da telemetria (IP, token, convite, caminho, nome do PC), sem e-mail, com teto de tamanho. Se ainda assim parecer segredo, a linha é omitida
    /// (senão o filtro de saída da ponte recusaria o estado inteiro).
    /// </summary>
    public static string Linha(string linha)
    {
        string limpa = Email().Replace(Higiene.Limpar(linha), "<e-mail>");
        if (limpa.Length > TetoDaLinha) limpa = limpa[..TetoDaLinha] + "...";
        return Ponte.TemDadoSensivel(limpa) ? "(linha omitida: tinha dado que não sai do app)" : limpa;
    }

    public static JsonObject Texto(string titulo, string texto)
    {
        texto = texto.Replace("\r\n", "\n").TrimEnd();
        if (texto.Length > TetoDoTexto) texto = texto[..TetoDoTexto] + "\n...";
        return new JsonObject { ["titulo"] = titulo, ["texto"] = texto };
    }

    /// <summary>O id opaco de um envio, como o <c>diag.obter</c> o mandou.</summary>
    public static string Id(LeitorDeDados d)
    {
        string id = d.Texto("id", 32);
        return IdDoEnvio().IsMatch(id) ? id : throw LeitorDeDados.ForaDoFormato();
    }

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{1,32}\z")] private static partial Regex IdDoEnvio();

    /// <summary><c>{ registro: null }</c> com o "Detalhes técnicos" fechado; aberto, <c>{ registro: { tecnico, linhas } }</c>.</summary>
    public static JsonObject Estado(RegistroDaCasca registro, string tecnico) => new()
    {
        ["registro"] = !registro.Aberto ? null : new JsonObject
        {
            ["tecnico"] = Linha(tecnico),
            ["linhas"] = new JsonArray(registro.Linhas().Select(l => (JsonNode?)l).ToArray()),
        },
    };
}

/// <summary>
/// O registro ao vivo da casca: com o "Detalhes técnicos" aberto, guarda as últimas <see cref="DetalhesDaPonte.TetoDeLinhas"/> linhas do <see cref="Log"/>. A limpeza de cada linha só acontece quando a tela
/// pede (e uma vez), para o log não pagar por isto em quem não está olhando.
/// </summary>
internal sealed class RegistroDaCasca
{
    sealed class Item(string crua) { public string Crua = crua; public string? Limpa; }

    readonly object _trava = new();
    readonly Queue<Item> _fila = new();

    public bool Aberto { get; private set; }

    public void Abrir()
    {
        lock (_trava)
        {
            if (Aberto) return;
            Aberto = true;
            foreach (var l in Log.Tail(DetalhesDaPonte.TetoDeLinhas)) _fila.Enqueue(new(l));
            Log.Line += Receber;
        }
    }

    public void Fechar()
    {
        lock (_trava)
        {
            if (!Aberto) return;
            Aberto = false;
            Log.Line -= Receber;
            _fila.Clear();
        }
    }

    /// <summary>Qualquer thread (o <see cref="Log.Line"/> vem de quem escreveu).</summary>
    public void Receber(string linha)
    {
        lock (_trava)
        {
            if (!Aberto) return;
            _fila.Enqueue(new(linha));
            while (_fila.Count > DetalhesDaPonte.TetoDeLinhas) _fila.Dequeue();
        }
    }

    public IReadOnlyList<string> Linhas()
    {
        Item[] itens;
        lock (_trava) itens = _fila.ToArray();
        return itens.Select(i => i.Limpa ??= DetalhesDaPonte.Linha(i.Crua)).ToArray();
    }
}

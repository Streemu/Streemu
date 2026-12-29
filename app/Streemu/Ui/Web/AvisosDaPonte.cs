using System.Text.Json.Nodes;
using Streemu.Telemetria;

namespace Streemu.Ui.Web;

/// <summary>Uma linha da atividade do grupo na central de avisos.</summary>
/// <param name="Grupo">Só com mais de um grupo.</param>
/// <param name="Novo">Chegou depois da última vez que a pessoa olhou.</param>
/// <param name="EmotesDe">Linha que leva a algum lugar: o grupo cujo painel de emotes o "Ver" abre.</param>
internal sealed record LinhaNaCentral(string Texto, string Quando, string Tipo, string? Grupo, bool Novo, string? EmotesDe = null);

/// <summary>A faixa "Nova versão" como a casca a desenha (o mesmo texto e botão da faixa de sempre).</summary>
internal sealed record FaixaDeAtualizacaoNaPagina(string Texto, string Notas, string Botao, bool Ocupado);

/// <summary>A faixa do diagnóstico (ou a do uso por conta) como a casca a desenha.</summary>
internal sealed record FaixaDeDiagnosticoNaPagina(string Texto, string Detalhe, bool Desligar, bool SaibaMais);

internal sealed record EstadoDosAvisos(
    bool Aberta, string? Sobre, bool Silenciado, string TextoDoSilencio, IReadOnlyList<string> Prazos,
    IReadOnlyList<LinhaNaCentral> Atividades, string Vazio, bool TemaClaro,
    FaixaDeAtualizacaoNaPagina? Atualizacao, FaixaDeDiagnosticoNaPagina? Diagnostico);

/// <summary>
/// O que a janela (MainForm.AvisosWeb.cs) dá à central de avisos e às faixas da casca. O que abre diálogo ou troca de tela é adiado pela janela (ação síncrona nunca faz isso na hora).
/// </summary>
internal sealed class FonteDosAvisos
{
    public required Func<EstadoDosAvisos> Ler { get; init; }
    /// <summary>Silencia pelo prazo de índice dado (a mesma ordem de <c>Silencio.Prazos</c>).</summary>
    public required Action<int> Silenciar { get; init; }
    public required Action Ligar { get; init; }
    public required Action AlternarTema { get; init; }
    public required Action Fechar { get; init; }
    public required Action Atualizar { get; init; }
    public required Action FaixaOk { get; init; }
    public required Action FaixaDesligar { get; init; }
    public required Action FaixaSaibaMais { get; init; }
    public required Action FaixaPolitica { get; init; }
    /// <summary>"Ver" numa linha de emote: leva à tela Grupos (a página é que abre o painel do grupo).</summary>
    public Action? VerEmotes { get; init; }
}

/// <summary>
/// O módulo <c>avisos</c> (docs/CONTRATO-INTERFACE.md, "Fatia F"): a central do sino e as faixas do topo. Global: as faixas valem em qualquer tela da casca.
/// </summary>
internal static class AvisosDaPonte
{
    public const string Nome = "avisos";
    public const string FraseSemFaixa = "Esse aviso já foi fechado.";
    public const string FraseSemAtualizacao = "Não há versão nova para instalar agora.";

    /// <summary>A central só abre sobre uma tela da casca (<paramref name="telaNaCasca"/>): no palco ou no Cinema fica o menu de avisos, sem trocar de tela.</summary>
    public static bool AbreNaCasca(bool cascaPronta, string? telaNaCasca) => cascaPronta && telaNaCasca != null;

    /// <summary>Aviso ou pergunta que vai para a página: o texto pode trazer a mensagem de uma exceção, com caminho (nome do usuário do Windows), IP ou token. O log e o diálogo do Windows seguem inteiros.</summary>
    public static string TextoParaAPagina(string texto) => Higiene.Limpar(texto);

    /// <summary>Quantas linhas da atividade cabem no submenu do sino.</summary>
    public const int LinhasNoMenuDoSino = 8;

    /// <summary>
    /// O menu do sino no palco e no Cinema com a interface só web (mesmos itens do menu de sempre): a Atividade recente vira submenu de linhas só para ler (texto, grupo quando há mais de um, e quando), no lugar do painel
    /// <c>AtividadesPopup</c>.
    /// </summary>
    public static IReadOnlyList<ItemDeMenu> MenuDoSino(IReadOnlyList<(string Texto, string Quando, string? Grupo)> atividades, string vazio, bool novidade, bool silenciado, Action ligar,
        IReadOnlyList<(string Texto, Action Fazer)> prazos, bool temaClaro, Action alternarTema)
    {
        var linhas = atividades.Take(LinhasNoMenuDoSino).Select((a, i) => new ItemDeMenu("atividade" + i, string.IsNullOrEmpty(a.Grupo) ? $"{a.Texto} · {a.Quando}" : $"{a.Texto} · {a.Grupo} · {a.Quando}", Desligado: true)).ToList();
        if (linhas.Count == 0) linhas.Add(new ItemDeMenu("atividade-vazia", vazio, Desligado: true));
        var itens = new List<ItemDeMenu>
        {
            new("atividade", novidade ? "Atividade recente do grupo (novidade)" : "Atividade recente do grupo", Filhos: linhas),
            ItemDeMenu.Divisoria,
        };
        if (silenciado) { itens.Add(new("ligar", "Ligar as notificações", ligar)); itens.Add(ItemDeMenu.Divisoria); }
        itens.Add(new("silenciar-titulo", "Silenciar por", Desligado: true));
        itens.AddRange(prazos.Select((p, i) => new ItemDeMenu("prazo" + i, p.Texto, p.Fazer)));
        itens.Add(ItemDeMenu.Divisoria);
        itens.Add(new("tema", temaClaro ? "Trocar para o tema escuro" : "Trocar para o tema claro", alternarTema));
        return itens;
    }

    public static JsonObject Estado(EstadoDosAvisos e) => new()
    {
        ["aberta"] = e.Aberta,
        ["sobre"] = e.Sobre,
        ["silencio"] = new JsonObject
        {
            ["ativo"] = e.Silenciado,
            ["texto"] = e.TextoDoSilencio,
            ["prazos"] = new JsonArray(e.Prazos.Select(p => (JsonNode?)JsonValue.Create(p)).ToArray()),
        },
        ["atividades"] = new JsonArray(e.Atividades.Select(a => (JsonNode?)new JsonObject
        {
            ["texto"] = a.Texto, ["quando"] = a.Quando, ["tipo"] = a.Tipo, ["grupo"] = string.IsNullOrEmpty(a.Grupo) ? null : a.Grupo, ["novo"] = a.Novo,
            ["emotesDe"] = a.EmotesDe,
        }).ToArray()),
        ["vazio"] = e.Vazio,
        ["temaClaro"] = e.TemaClaro,
        ["atualizacao"] = e.Atualizacao is { } u
            ? new JsonObject { ["texto"] = u.Texto, ["notas"] = u.Notas, ["botao"] = u.Botao, ["ocupado"] = u.Ocupado }
            : null,
        ["diagnostico"] = e.Diagnostico is { } d
            ? new JsonObject { ["texto"] = d.Texto, ["detalhe"] = d.Detalhe, ["desligar"] = d.Desligar, ["saibaMais"] = d.SaibaMais }
            : null,
    };

    public static ModuloDaPonte Modulo(FonteDosAvisos fonte)
    {
        JsonObject? Diagnostico(Action fazer, Func<FaixaDeDiagnosticoNaPagina, bool>? permitido = null)
        {
            if (fonte.Ler().Diagnostico is not { } faixa || permitido?.Invoke(faixa) == false) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, FraseSemFaixa);
            fazer();
            return null;
        }
        return new ModuloDaPonte(Nome, () => Estado(fonte.Ler()), global: true)
            .Acao("silenciar", dados => { fonte.Silenciar(dados.Inteiro("prazo", 0, fonte.Ler().Prazos.Count - 1)); return null; })
            .Acao("ligar", _ => { fonte.Ligar(); return null; })
            .Acao("tema", _ => { fonte.AlternarTema(); return null; })
            .Acao("fechar", _ => { fonte.Fechar(); return null; })
            .Acao("verEmotes", _ => { fonte.VerEmotes?.Invoke(); return null; })
            .Acao("atualizar", _ =>
            {
                if (fonte.Ler().Atualizacao is not { Ocupado: false }) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, FraseSemAtualizacao);
                fonte.Atualizar();
                return null;
            })
            .Acao("faixa.ok", _ => Diagnostico(fonte.FaixaOk))
            .Acao("faixa.desligar", _ => Diagnostico(fonte.FaixaDesligar, f => f.Desligar))
            .Acao("faixa.saibaMais", _ => Diagnostico(fonte.FaixaSaibaMais, f => f.SaibaMais))
            .Acao("faixa.politica", _ => Diagnostico(fonte.FaixaPolitica));
    }
}

/// <summary>O mesmo aviso repetido em poucos segundos vira um só (evita chuva de avisos flutuantes).</summary>
internal sealed class RepetidosDeAviso(TimeSpan janela)
{
    readonly Dictionary<string, long> _quando = new(StringComparer.Ordinal);

    /// <summary>Falso se o mesmo texto saiu há menos de <c>janela</c>.</summary>
    public bool Deixar(string texto, long agoraMs)
    {
        foreach (var velho in _quando.Where(p => agoraMs - p.Value >= janela.TotalMilliseconds).Select(p => p.Key).ToList()) _quando.Remove(velho);
        if (_quando.ContainsKey(texto)) return false;
        _quando[texto] = agoraMs;
        return true;
    }
}

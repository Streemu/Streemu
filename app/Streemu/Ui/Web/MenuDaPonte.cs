using System.Text.Json.Nodes;
using Streemu.Net;

namespace Streemu.Ui.Web;

/// <summary>
/// Um item de menu do app. O MESMO modelo desenha o <see cref="ContextMenuStrip"/> da interface de sempre e o menu da página (spec 048): as regras de o que aparece ficam num lugar só.
/// O <see cref="Id"/> é uma chave estável (não a posição): na hora de executar o app remonta o menu e procura a chave, então uma escolha que deixou de valer (a live acabou) não vira outra ação.
/// </summary>
internal sealed record ItemDeMenu(string Id, string Rotulo, Action? Fazer = null, bool Marcado = false, bool Desligado = false, bool Separador = false, IReadOnlyList<ItemDeMenu>? Filhos = null)
{
    public static ItemDeMenu Divisoria { get; } = new("", "", Separador: true);
}

/// <summary>De que lado do item clicado o menu abre.</summary>
internal enum LadoDoMenu { Direita, Abaixo, Acima }

/// <summary>O que o app faz com o que a janela da página manda. Tudo já validado pelo módulo.</summary>
internal sealed record FonteDaJanela(
    Func<JsonObject> Estado, Action Pronta, Action<int, int, int> Medido, Action<int, string> Escolher, Action<int> Fechar,
    Action<int, CategoriaDenuncia, string?, bool> Enviar);

/// <summary>
/// A parte pura da janela de página (menu do amigo, seletor de grupo, pergunta por cima do palco e a caixa de denúncia): o estado que a página desenha, o módulo <c>menu</c> com as ações
/// dele (CONTRATO-INTERFACE, "Janela de página") e a conta de onde o menu nasce na tela. Nada daqui abre janela.
/// </summary>
internal static class MenuDaPonte
{
    public const string Modulo = "menu";
    const int MaximoDoLado = 4000;

    /// <summary>A folga entre o item clicado e o menu, como no menu de sempre.</summary>
    const int Folga = 4;

    public static JsonObject Vazio(int seq) => new() { ["seq"] = seq, ["tipo"] = "nada" };

    public static JsonObject DeDialogo(int seq) => new() { ["seq"] = seq, ["tipo"] = "dialogo" };

    public static JsonObject DeMenu(int seq, string? titulo, IReadOnlyList<ItemDeMenu> itens) => new()
    {
        ["seq"] = seq, ["tipo"] = "menu", ["titulo"] = titulo, ["itens"] = Itens(itens),
    };

    /// <summary>O menu de emotes da Mumu (spec 060): a página tem a grade; daqui só vai se eles podem se mexer. A escolha volta como em qualquer menu, com o id do emote.</summary>
    /// <param name="grupos">Os grupos que o menu mostra (numa live, os em comum); nulo = todos.</param>
    public static JsonObject DeEmotes(int seq, bool animar, IReadOnlyList<string>? grupos = null) =>
        new() { ["seq"] = seq, ["tipo"] = "emotes", ["animar"] = animar, ["grupos"] = grupos == null ? null : new JsonArray([.. grupos.Select(g => (JsonNode)JsonValue.Create(g)!)]) };

    static JsonArray Itens(IReadOnlyList<ItemDeMenu> itens) => new(itens.Select(i =>
    {
        if (i.Separador) return (JsonNode?)new JsonObject { ["separador"] = true };
        var o = new JsonObject { ["id"] = i.Id, ["rotulo"] = i.Rotulo, ["marcado"] = i.Marcado, ["desligado"] = i.Desligado };
        if (i.Filhos is { Count: > 0 } filhos) o["filhos"] = Itens(filhos);
        return o;
    }).ToArray());

    /// <summary>A caixa de denúncia: os textos e as categorias são os da janela de sempre (<see cref="Denuncia"/>); <c>imagem</c> diz se a categoria aceita anexar a tela.</summary>
    public static JsonObject DeDenuncia(int seq, string apelido, bool podeCapturar) => new()
    {
        ["seq"] = seq, ["tipo"] = "denuncia",
        ["titulo"] = $"Denunciar a live de {apelido}",
        ["texto"] = "Qual é o problema? Quem transmite não fica sabendo que foi você.",
        ["podeCapturar"] = podeCapturar,
        ["textoMax"] = Denuncia.TextoMax,
        ["categorias"] = new JsonArray(Denuncia.Categorias.Select(c => (JsonNode?)new JsonObject
        {
            ["codigo"] = c.Codigo, ["rotulo"] = c.Rotulo, ["imagem"] = Denuncia.PodeAnexarImagem(c.Categoria),
        }).ToArray()),
    };

    /// <summary>O item de id <paramref name="id"/>, se ele ainda existe, pode ser escolhido e não é só o título de um submenu.</summary>
    public static ItemDeMenu? Achar(IReadOnlyList<ItemDeMenu> itens, string id)
    {
        foreach (var i in itens)
        {
            if (i.Separador) continue;
            if (i.Filhos is { Count: > 0 } filhos)
            {
                if (Achar(filhos, id) is { } achado) return achado;
                continue;
            }
            if (i.Id == id) return i.Desligado || i.Fazer == null ? null : i;
        }
        return null;
    }

    /// <summary>O canto do menu: ao lado (embaixo, ou em cima) do item clicado; sem espaço, do outro lado; sempre dentro da área de trabalho.</summary>
    public static Point Posicionar(Rectangle ancora, Size tamanho, Rectangle area, LadoDoMenu lado)
    {
        int x, y;
        if (lado == LadoDoMenu.Direita)
        {
            x = ancora.Right + Folga;
            if (x + tamanho.Width > area.Right && ancora.Left - Folga - tamanho.Width >= area.Left) x = ancora.Left - Folga - tamanho.Width;
            y = ancora.Top;
        }
        else if (lado == LadoDoMenu.Acima)
        {
            x = ancora.Left;
            y = ancora.Top - Folga - tamanho.Height;
            if (y < area.Top && ancora.Bottom + Folga + tamanho.Height <= area.Bottom) y = ancora.Bottom + Folga;
        }
        else
        {
            x = ancora.Left;
            y = ancora.Bottom + Folga;
            if (y + tamanho.Height > area.Bottom && ancora.Top - Folga - tamanho.Height >= area.Top) y = ancora.Top - Folga - tamanho.Height;
        }
        return Dentro(new Point(x, y), tamanho, area);
    }

    public static Point Dentro(Point canto, Size tamanho, Rectangle area) => new(
        Math.Clamp(canto.X, area.Left, Math.Max(area.Left, area.Right - tamanho.Width)),
        Math.Clamp(canto.Y, area.Top, Math.Max(area.Top, area.Bottom - tamanho.Height)));

    /// <summary>O módulo da janela. É <c>global</c>: ele não é uma tela, então não depende de a casca estar à vista. O envio da denúncia tem nome neutro (nada dela vai a log).</summary>
    public static ModuloDaPonte Criar(FonteDaJanela f)
    {
        static int Seq(LeitorDeDados d) => d.Inteiro("seq", 0, int.MaxValue);
        return new ModuloDaPonte(Modulo, f.Estado, global: true)
            .Acao("pronta", _ => { f.Pronta(); return null; })
            .Acao("medido", d => { f.Medido(Seq(d), d.Inteiro("largura", 1, MaximoDoLado), d.Inteiro("altura", 1, MaximoDoLado)); return null; })
            .Acao("escolher", d => { f.Escolher(Seq(d), d.Texto("item", 64)); return null; })
            .Acao("fechar", d => { f.Fechar(Seq(d)); return null; })
            .Acao("enviar", d =>
            {
                int seq = Seq(d);
                string codigo = d.UmDe("categoria", [.. Denuncia.Categorias.Select(c => c.Codigo)]);
                var categoria = Denuncia.Categorias.First(c => c.Codigo == codigo).Categoria;
                f.Enviar(seq, categoria, d.TextoOpcional("texto", Denuncia.TextoMax), d.Booleano("anexar"));
                return null;
            });
    }
}

using System.Text.Json.Nodes;

namespace Streemu.Ui.Web;

/// <summary>Os textos das perguntas da tela Grupos, os mesmos nas duas interfaces.</summary>
internal static class TextosDosGrupos
{
    public const string TituloSair = "Sair do grupo", TituloRenomear = "Renomear o grupo", RotuloNovoNome = "Novo nome do grupo (até 40 letras):";
    public const string TituloTrocar = "Trocar o convite", ConfirmaTrocar = "O convite antigo deixa de valer agora. Quem ainda não entrou precisa do novo. Trocar?";
    public const string TituloRemover = "Remover do grupo";
    public const string SemNome = "Dê um nome ao grupo (até 40 letras).", SemConvite = "Cole o código ou o link do convite.";
    public const string SumiuGrupo = "Esse grupo mudou. Abra a tela Grupos de novo e tente outra vez.";

    public static string ConfirmaRemover(string apelido) => $"Remover {(apelido.Length > 0 ? apelido : "esta pessoa")} do grupo? Ela é avisada e só volta com um convite novo.";
}

/// <summary>Uma pessoa de um grupo como a tela mostra: o nome na tela (com o apelido local) e o nome real quando houver apelido.</summary>
internal sealed record PessoaDoGrupo(
    string Id, string Nome, string? NomeReal, bool Dono, bool Eu, string? Cor = null, int? Nivel = null, int? NivelConta = null,
    string? Insignia = null, string? InsigniaNome = null, string? InsigniaArte = null, string? Avatar = null);

/// <summary>Um grupo da tela. <see cref="Papel"/> e <see cref="Pessoas"/> nulos = os detalhes ainda não chegaram.</summary>
internal sealed record GrupoDaPagina(string Id, string Nome, string? Papel, IReadOnlyList<PessoaDoGrupo>? Pessoas);

/// <summary>A confirmação ou o erro do último pedido (a linha no alto da tela). <see cref="Seq"/> diz que é um aviso novo mesmo com o mesmo texto.</summary>
internal sealed record AvisoDosGrupos(string Texto, bool Erro, int Seq);

/// <summary><see cref="Arte"/>: a Mumu pequena em <c>data:</c> para a tela sem grupo nenhum.</summary>
internal sealed record EstadoDosGrupos(bool Carregando, bool Ocupado, AvisoDosGrupos? Aviso, IReadOnlyList<GrupoDaPagina> Grupos, string? Arte = null);

/// <summary>O que a janela faz. As ações que perguntam conferem o estado de novo depois da resposta; o resultado aparece no <see cref="EstadoDosGrupos.Aviso"/>.</summary>
internal sealed record FonteDosGrupos(
    Func<EstadoDosGrupos> Obter, Action<string> Erro,
    Func<string, Task> Criar, Func<string, Task> Entrar, Func<string, Task> Copiar,
    Func<string, Task> Renomear, Func<string, Task> Trocar, Func<string, Task> Sair, Func<string, string, Task> Remover);

/// <summary>A tela Grupos na ponte (CONTRATO-INTERFACE, "Tela Grupos"): o estado e as ações, com cada campo da página conferido aqui. Sem janela nem rede.</summary>
internal static class GruposDaPonte
{
    public const string Modulo = "grupos";
    public const int LimiteDoNome = 40, LimiteDoConvite = 200;
    const int TetoDaResposta = 900_000;

    public static JsonObject Montar(EstadoDosGrupos e)
    {
        var avatares = new JsonObject();
        var artes = new JsonObject();
        var saida = new JsonObject
        {
            ["carregando"] = e.Carregando,
            ["ocupado"] = e.Ocupado,
            ["aviso"] = e.Aviso is { } a ? new JsonObject { ["texto"] = a.Texto, ["erro"] = a.Erro, ["seq"] = a.Seq } : null,
            ["vazio"] = GruposView.TextoVazio,
            ["arte"] = e.Grupos.Count == 0 ? e.Arte : null,
            ["limiteNome"] = LimiteDoNome,
            ["limiteConvite"] = LimiteDoConvite,
            ["grupos"] = new JsonArray(e.Grupos.Select(g => (JsonNode?)Grupo(g, avatares, artes)).ToArray()),
            ["avatares"] = avatares,
            ["artes"] = artes,
        };
        // as imagens vão uma vez por pessoa e por insígnia; se mesmo assim passar do teto, saem (a página mostra a inicial)
        if (artes.Count > 0 && saida.ToJsonString().Length > TetoDaResposta) artes.Clear();
        if (avatares.Count > 0 && saida.ToJsonString().Length > TetoDaResposta) avatares.Clear();
        return saida;
    }

    static JsonObject Grupo(GrupoDaPagina g, JsonObject avatares, JsonObject artes) => new()
    {
        ["id"] = g.Id,
        ["nome"] = g.Nome.Length > 0 ? g.Nome : "(sem nome)",
        ["dono"] = g.Papel == "dono",
        ["detalhe"] = GruposView.Detalhe(g.Papel, g.Pessoas?.Count),
        ["pessoas"] = g.Pessoas is { } pessoas ? new JsonArray(pessoas.Select(p => (JsonNode?)Pessoa(p, avatares, artes)).ToArray()) : null,
    };

    static JsonObject Pessoa(PessoaDoGrupo p, JsonObject avatares, JsonObject artes)
    {
        if (p.Avatar != null) avatares[p.Id] = p.Avatar;
        if (p.Insignia != null && p.InsigniaArte != null) artes[p.Insignia] = p.InsigniaArte;
        return new JsonObject
        {
            ["id"] = p.Id, ["apelido"] = p.Nome.Length > 0 ? p.Nome : "(sem apelido)", ["real"] = p.NomeReal, ["dono"] = p.Dono, ["eu"] = p.Eu,
            ["cor"] = p.Cor, ["nivel"] = p.Nivel is { } n ? Math.Clamp(n, 0, 99) : null, ["nivelConta"] = p.NivelConta is { } c ? Math.Clamp(c, 0, 9999) : null,
            ["insignia"] = p.Insignia, ["insigniaNome"] = p.InsigniaNome,
        };
    }

    public static ModuloDaPonte Criar(FonteDosGrupos f)
    {
        var modulo = new ModuloDaPonte(Modulo, () => Montar(f.Obter()));

        // o resultado (deu certo ou não) é o aviso que a ação deixou
        async Task<JsonObject?> Rodar(Func<Task> fazer)
        {
            var antes = f.Obter();
            if (antes.Ocupado) throw new RecusaDaPonte("ocupado", "Espere o pedido anterior terminar e tente de novo.");
            int seq = antes.Aviso?.Seq ?? 0;
            await fazer();
            var aviso = f.Obter().Aviso;
            return new JsonObject { ["ok"] = !(aviso is { Erro: true } && aviso.Seq != seq) };
        }

        string GrupoDoPedido(LeitorDeDados d, bool soDono)
        {
            string id = d.Texto("grupo", 64);
            var g = f.Obter().Grupos.FirstOrDefault(x => x.Id == id);
            if (g == null || soDono && g.Papel != "dono") throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, TextosDosGrupos.SumiuGrupo);
            return id;
        }

        Task<JsonObject?> ComTexto(string texto, string frase, Func<string, Task> fazer)
        {
            if (texto.Length > 0) return Rodar(() => fazer(texto));
            f.Erro(frase);
            return Task.FromResult<JsonObject?>(new JsonObject { ["ok"] = false });
        }

        return modulo
            .AcaoAsync("criar", (d, _) => ComTexto((d.TextoOpcional("nome", LimiteDoNome) ?? "").Trim(), TextosDosGrupos.SemNome, f.Criar))
            .AcaoAsync("entrar", (d, _) => ComTexto((d.TextoOpcional("convite", LimiteDoConvite) ?? "").Trim(), TextosDosGrupos.SemConvite, f.Entrar))
            .AcaoAsync("copiar", (d, _) => { string id = GrupoDoPedido(d, false); return Rodar(() => f.Copiar(id)); })
            // o prazo das ações não conta enquanto a pergunta espera a pessoa (Ponte.Modulos.cs)
            .AcaoAsync("renomear", (d, _) => { string id = GrupoDoPedido(d, true); return Rodar(() => f.Renomear(id)); })
            .AcaoAsync("trocar", (d, _) => { string id = GrupoDoPedido(d, true); return Rodar(() => f.Trocar(id)); })
            .AcaoAsync("sair", (d, _) => { string id = GrupoDoPedido(d, false); return Rodar(() => f.Sair(id)); })
            .AcaoAsync("remover", (d, _) =>
            {
                string id = GrupoDoPedido(d, true), pessoa = d.Texto("pessoa", 64);
                var alvo = f.Obter().Grupos.First(g => g.Id == id).Pessoas?.FirstOrDefault(p => p.Id == pessoa);
                if (alvo == null || alvo.Dono || alvo.Eu) throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, TextosDosGrupos.SumiuGrupo);
                return Rodar(() => f.Remover(id, pessoa));
            });
    }
}

using System.Text.Json.Nodes;
using Streemu.Net;

namespace Streemu.Ui.Web;

/// <summary>O que a janela empresta ao módulo dos emotes do grupo.</summary>
/// <param name="Nome">(grupo, conta) → como a pessoa aparece para mim; nulo = não sei quem é.</param>
/// <param name="Animar">Falso com "Animações leves" ou com o Windows pedindo menos movimento.</param>
/// <param name="Saiu">(grupo, conta) → os detalhes do grupo chegaram e a pessoa não está neles. Sem saber quem é e sem isto, o nome é omitido.</param>
internal sealed record FonteDosEmotesDoGrupo(
    Func<EmotesDosGrupos?> Listas, Func<IContaDosEmotes?> Conta, Func<ServicoDeEmotes> Servico,
    Func<string, string, string?> Nome, Func<bool> AoVivo, Func<bool> Animar, Func<JsonObject, Task> Denunciar, Func<string, string, bool> Saiu);

/// <summary>
/// O módulo <c>emotesgrupo</c> (spec 061, E6; CONTRATO-INTERFACE): as listas por grupo, para a linha no cartão e o painel, e as ações (adicionar, renomear, remover, permissões,
/// removidos, visto e denúncia). Toda ação responde <c>{ok}</c> ou <c>{ok:false, erro, texto}</c>: a página mostra a frase junto do que a pessoa fez, sem perder nada.
/// A imagem chega em partes (<c>parte</c>) porque as quatro juntas passam do teto de uma mensagem da ponte. Sem janela nem rede própria.
/// </summary>
internal static class EmotesDoGrupoDaPonte
{
    public const string Modulo = "emotesgrupo";
    const int TetoDaParte = 720_000, TetoDasImagens = 700_000;
    static readonly TimeSpan PrazoDoEnvio = TimeSpan.FromSeconds(150);

    public static JsonObject Montar(IReadOnlyList<EmotesDeUmGrupo> grupos, Func<string, string, string?> nome, Func<Emote, bool> pronto, bool aoVivo, bool animar = true,
        Func<string, string, bool>? saiu = null)
    {
        var saida = new JsonObject();
        foreach (var g in grupos)
        {
            var o = new JsonObject
            {
                ["situacao"] = g.Situacao switch { SituacaoDosEmotes.Pronta => "pronta", SituacaoDosEmotes.SemRecurso => "sem", SituacaoDosEmotes.Falha => "falha", _ => "carregando" },
                ["nome"] = g.Nome,
            };
            if (g.Lista is { } l)
            {
                string? Quem(string conta) => nome(g.Grupo, conta) ?? (saiu?.Invoke(g.Grupo, conta) == true ? "alguém que saiu do grupo" : null);
                o["limite"] = l.Limite;
                o["dono"] = l.Dono;
                o["podeAdicionar"] = l.PodeAdicionar;
                o["todos"] = l.Todos;
                o["impedidos"] = new JsonArray([.. l.Impedidos.Select(c => (JsonNode)new JsonObject { ["id"] = c, ["nome"] = Quem(c) })]);
                o["emotes"] = new JsonArray([.. l.Emotes.Select(e => (JsonNode)new JsonObject
                {
                    ["id"] = e.Id, ["nome"] = e.Nome, ["estado"] = e.Emote.Estado == EstadoDoEmote.Ativo ? "ativo" : "bloqueado",
                    ["quadros"] = e.Emote.Animado ? e.Emote.Quadros : null, ["ms"] = e.Emote.Animado ? e.Emote.Ms : null,
                    ["pronto"] = pronto(e.Emote), ["meu"] = e.Meu, ["novo"] = e.Novo, ["porId"] = e.Conta, ["por"] = e.Conta is { } c ? Quem(c) : null,
                })]);
            }
            saida[g.Grupo] = o;
        }
        return new JsonObject
        {
            ["grupos"] = saida,
            ["aoVivo"] = aoVivo,
            ["animar"] = animar,
            ["categorias"] = new JsonArray([.. Denuncia.Categorias.Select(c => (JsonNode)new JsonObject { ["codigo"] = c.Codigo, ["rotulo"] = c.Rotulo })]),
        };
    }

    public static ModuloDaPonte Criar(FonteDosEmotesDoGrupo f)
    {
        var partes = new PartesDoEnvio();

        var modulo = new ModuloDaPonte(Modulo, () => Montar(f.Listas()?.Estado ?? [], f.Nome, e => f.Servico().Pronto(e, ParteDoEmote.P), f.AoVivo(), f.Animar(), f.Saiu));

        (EmotesDosGrupos Listas, ListaDoGrupo Lista) Grupo(LeitorDeDados d, bool soDono = false)
        {
            string id = d.Texto("grupo", 64);
            var listas = f.Listas();
            if (listas?.Achar(id)?.Lista is not { } lista || soDono && !lista.Dono)
                throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "Os emotes deste grupo mudaram. Abra de novo e tente outra vez.");
            return (listas, lista);
        }
        IContaDosEmotes Conta() => f.Conta() ?? throw new RecusaDaPonte(Ponte.Motivo.ValorInvalido, "Entre na sua conta primeiro.");
        static string Envio(LeitorDeDados d) => d.Texto("envio", 40) is { Length: > 0 } envio ? envio : throw LeitorDeDados.ForaDoFormato();
        static string IdDoEmote(LeitorDeDados d) => d.Texto("id", 32) is var id && RegrasDeEmotes.IdValido(id) ? id : throw LeitorDeDados.ForaDoFormato();
        static JsonObject Resposta(ResultadoEmote r) => r.Ok ? new JsonObject { ["ok"] = true } : new JsonObject { ["ok"] = false, ["erro"] = r.Erro, ["texto"] = r.Texto };
        static JsonObject Falha(string erro) => new() { ["ok"] = false, ["erro"] = erro, ["texto"] = RegrasDoGrupoDeEmotes.Frase(erro) };

        // a tela responde ao clique e o servidor confirma: recusado ou sem rede, volta o que era, e a releitura traz o que houver de novo
        async Task<JsonObject?> Mudar(EmotesDosGrupos listas, string grupo, Func<ListaDoGrupo, ListaDoGrupo> naHora, Func<Task<ResultadoEmote>> pedir)
        {
            var terminou = listas.Trocar(grupo, naHora);
            bool aceito = false;
            ResultadoEmote r;
            try { aceito = (r = await pedir()).Ok; }
            finally { terminou(aceito); }
            var relida = listas.LerAsync(grupo);
            if (!r.Ok) await relida; // recusado: a tela já volta certa com a resposta
            return Resposta(r);
        }

        return modulo
            .Acao("abrir", d =>
            {
                var listas = f.Listas();
                string id = d.Texto("grupo", 64);
                if (listas?.Achar(id)?.Lista is { } lista)
                    foreach (var e in lista.Emotes) f.Servico().Querer(e.Emote, ParteDoEmote.P);
                _ = listas?.LerAsync(id);
                return new JsonObject();
            })
            .AcaoAsync("parte", (d, _) =>
            {
                var (_, lista) = Grupo(d);
                string envio = Envio(d), parte = d.UmDe("parte", "g", "p", "ga", "pa");
                string texto = d.Texto("dados", TetoDaParte);
                byte[] bytes;
                try { bytes = Convert.FromBase64String(texto); }
                catch (FormatException) { throw LeitorDeDados.ForaDoFormato(); }
                partes.Guardar(envio, lista.Grupo, parte, bytes);
                return Task.FromResult<JsonObject?>(new JsonObject { ["ok"] = true });
            })
            .AcaoAsync("enviar", async (d, _) =>
            {
                var (listas, lista) = Grupo(d);
                string envio = Envio(d), nome = d.Texto("nome", 40);
                int quadros = d.Inteiro("quadros", 1, RegrasDeEmotes.MaximoDeQuadros), ms = d.Inteiro("ms", 0, RegrasDeEmotes.MsMaximo);
                if (partes.Achar(envio, lista.Grupo) is not { } deste || !deste.TryGetValue("g", out var g) || !deste.TryGetValue("p", out var p)) return Falha("emote_formato");
                var ga = deste.GetValueOrDefault("ga");
                var pa = deste.GetValueOrDefault("pa");
                if (RegrasDoGrupoDeEmotes.ConferirEnvio(nome, quadros, ms, g, p, ga, pa) is { } erro) return Falha(erro);
                var r = await Conta().EnviarEmoteAsync(lista.Grupo, nome, ms, g, p, ga, pa);
                if (!r.Ok) return Resposta(r);
                string? id = r.Corpo?["id"] is JsonValue v && v.TryGetValue(out string? s) && RegrasDeEmotes.IdValido(s) ? s : null;
                if (id != null)
                {
                    f.Servico().Semear(id, ParteDoEmote.P, p, 0);
                    if (pa != null) f.Servico().Semear(id, ParteDoEmote.Pa, pa, quadros);
                }
                partes.Esquecer(envio);
                await listas.LerAsync(lista.Grupo); // a grade volta já com o novo
                return new JsonObject { ["ok"] = true, ["id"] = id };
            }, PrazoDoEnvio)
            .AcaoAsync("renomear", (d, _) =>
            {
                var (listas, lista) = Grupo(d);
                string id = IdDoEmote(d), nome = d.Texto("nome", 40);
                if (!RegrasDeEmotes.NomeValido(nome)) return Task.FromResult<JsonObject?>(Falha("emote_nome_invalido"));
                var conta = Conta();
                return Mudar(listas, lista.Grupo,
                    l => l with { Emotes = [.. l.Emotes.Select(e => e.Id == id ? e with { Emote = e.Emote with { Nome = nome } } : e)] },
                    () => conta.RenomearEmoteAsync(lista.Grupo, id, nome));
            })
            .AcaoAsync("remover", (d, _) =>
            {
                var (listas, lista) = Grupo(d);
                string id = IdDoEmote(d);
                var conta = Conta();
                return Mudar(listas, lista.Grupo, l => l with { Emotes = [.. l.Emotes.Where(e => e.Id != id)] }, () => conta.RemoverEmoteAsync(lista.Grupo, id));
            })
            .AcaoAsync("permitir", (d, _) =>
            {
                var (listas, lista) = Grupo(d, soDono: true);
                bool todos = d.Booleano("todos");
                var conta = Conta();
                return Mudar(listas, lista.Grupo, l => l with { Todos = todos }, () => conta.PermissaoDosEmotesAsync(lista.Grupo, todos));
            })
            .AcaoAsync("impedir", (d, _) =>
            {
                var (listas, lista) = Grupo(d, soDono: true);
                string pessoa = d.Id("conta");
                bool impedir = d.Booleano("impedir");
                var conta = Conta();
                return Mudar(listas, lista.Grupo,
                    l => l with { Impedidos = impedir ? [.. l.Impedidos.Where(c => c != pessoa), pessoa] : [.. l.Impedidos.Where(c => c != pessoa)] },
                    () => conta.PermitirAdicionarAsync(lista.Grupo, pessoa, !impedir));
            })
            .AcaoAsync("visto", async (d, _) =>
            {
                var (listas, lista) = Grupo(d, soDono: true);
                if (lista.Novos == 0) return new JsonObject { ["ok"] = true };
                var conta = Conta();
                // só os que a pessoa viu: um que chegue enquanto o pedido está no ar continua novo
                var vistos = lista.Emotes.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
                var terminou = listas.Trocar(lista.Grupo, l => l with { Emotes = [.. l.Emotes.Select(e => vistos.Contains(e.Id) ? e with { Novo = false } : e)] });
                bool aceito = false;
                ResultadoEmote r;
                try { aceito = (r = await conta.MarcarEmotesVistosAsync(lista.Grupo, lista.Versao)).Ok; }
                finally { terminou(aceito); }
                return Resposta(r);
            })
            .AcaoAsync("removidos", async (d, _) =>
            {
                var (_, lista) = Grupo(d, soDono: true);
                var conta = Conta();
                if (await conta.EmotesRemovidosAsync(lista.Grupo) is not { } removidos) return Falha("");
                var itens = new JsonArray();
                int usado = 0;
                foreach (var e in removidos.Take(50))
                {
                    string? imagem = null;
                    if (usado < TetoDasImagens && await conta.ImagemRemovidaAsync(lista.Grupo, e.Id) is { } bytes)
                    {
                        imagem = "data:image/png;base64," + Convert.ToBase64String(bytes);
                        usado += imagem.Length;
                        if (usado > TetoDasImagens) imagem = null;
                    }
                    itens.Add(new JsonObject { ["id"] = e.Id, ["nome"] = e.Nome, ["por"] = e.Conta is { } c ? f.Nome(lista.Grupo, c) : null, ["imagem"] = imagem });
                }
                return new JsonObject { ["ok"] = true, ["emotes"] = itens };
            })
            .AcaoAsync("liberar", async (d, _) =>
            {
                var (_, lista) = Grupo(d, soDono: true);
                return Resposta(await Conta().LiberarEmoteAsync(lista.Grupo, IdDoEmote(d)));
            })
            .AcaoAsync("denunciar", (d, fim) =>
            {
                var (_, lista) = Grupo(d);
                var corpo = Denuncia.MontarCorpoDeEmote(lista.Grupo, IdDoEmote(d), d.Texto("categoria", 40), d.TextoOpcional("texto", Denuncia.TextoMax))
                    ?? throw LeitorDeDados.ForaDoFormato();
                _ = f.Denunciar(corpo); // como a da live: o mesmo agradecimento, qualquer que seja a resposta, e nada no log
                return Task.FromResult<JsonObject?>(new JsonObject { ["ok"] = true });
            });
    }
}

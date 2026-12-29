using System.Net;
using System.Text.Json.Nodes;
using Streemu.Ui.Web;

namespace Streemu.Net;

/// <summary>O que a rota pública diz de um link da live (<c>GET /link-live/&lt;código&gt;</c>). <see cref="Estado"/>: <c>ao_vivo</c>, <c>voltando</c> ou <c>cheio</c>. Nome, jogo e grupo já vêm limpos e curtos.</summary>
public sealed record LinkDaLivePublico(string Estado, string Nome, string Jogo, string Grupo);

/// <summary>Resposta de entrar, criar ou cancelar o link. <see cref="Texto"/> é em português, diz a próxima ação e nunca leva código, link nem token. <see cref="Dono"/> e <see cref="Sala"/> só ao entrar (sala nula = a live está voltando); <see cref="Link"/> só ao criar e nunca vai para log.</summary>
public sealed record ResultadoLinkDaLive(bool Ok, string? Erro = null, string? Texto = null, string? GrupoId = null, string? GrupoNome = null, string? Dono = null, string? Sala = null, string? Link = null);

/// <summary>
/// As regras puras do link da live no app (spec 059, F3): o grupo de um código, quando o botão de copiar aparece e as frases. Sem tela e sem rede, para os testes.
/// </summary>
public static class LinkDaLive
{
    /// <summary>O convite do grupo antigo (id <c>grupo</c>) começa por este prefixo, como no relay (<c>PREFIXO_ANTIGO</c> do sala.js).</summary>
    const string PrefixoAntigo = "STREEMU2";

    public const string Acabou = "Esta live já acabou. Peça um link novo a quem te mandou.";
    public const string Parou = "A live parou agora há pouco. Se ela voltar, aparece na lista do grupo.";
    public const string Cheio = "Este grupo está cheio. Peça ao dono para abrir espaço e clique no link de novo.";
    public const string Proprio = "Esse é o link da sua própria live.";

    public const string SoNoArEPublica = "O link só existe com a sua live no ar e pública.";
    public const string EsperouDemais = "O link da live esperou demais. Clique nele de novo para assistir.";
    public static readonly string AindaVale = $"O link da live ainda vale por 10 minutos. Para cancelar, clique com o botão direito no ícone do {Util.UiBrand.Name}, perto do relógio.";

    /// <summary>Quanto um link recebido espera a pessoa entrar na conta ou responder, como na interface web.</summary>
    public static readonly TimeSpan ValidadeDaEspera = TimeSpan.FromMinutes(30);
    /// <summary>Quanto o link vale no servidor depois que a live para (<c>relay/link-live.js</c>; spec 059, seção 4).</summary>
    public static readonly TimeSpan ValidadeDepoisDaLive = TimeSpan.FromMinutes(10);

    public static bool EsperaVale(long chegou, long agora) => agora - chegou < ValidadeDaEspera.TotalMilliseconds;

    /// <summary>O link de quem transmite ainda pode valer? <paramref name="parou"/> nulo = a live está no ar.</summary>
    public static bool ValeDepoisDaLive(long? parou, long agora) => parou is not { } p || agora - p < ValidadeDepoisDaLive.TotalMilliseconds;

    /// <summary>
    /// A live do link na sala: pelo id que o servidor devolveu ou, se quem transmite recomeçou enquanto a pessoa entrava, pela que ele tem no ar agora
    /// (o id muda a cada transmissão; o link é preso à pessoa).
    /// </summary>
    public static Member? Achar(ISala sala, string live, string? dono) =>
        sala.FindByStream(live) ?? (dono != null && sala.Find(dono) is { Live: not null } m ? m : null);

    /// <summary>O grupo de um código já normalizado (20 letras), como o <c>grupoDoConvite</c> do relay.</summary>
    public static string GrupoDoCodigo(string codigo) => codigo[..8] == PrefixoAntigo ? "grupo" : codigo[..8];

    /// <summary>O botão de copiar: o servidor ligou o link, a conta atende o navegador (senão o link não abriria), há grupo e a live está no ar e é pública.</summary>
    public static bool PodeCopiar(bool servidorLigou, bool atendeNavegador, bool aoVivo, bool privada, bool temGrupo) =>
        servidorLigou && atendeNavegador && aoVivo && !privada && temGrupo;

    /// <summary>Nome, jogo e grupo vêm da rede: tamanho limitado, sem quebra de linha nem caractere de controle.</summary>
    internal static string DaRede(string? texto, int maximo, string reserva)
    {
        var limpo = TransmitirDaPonte.LimparTexto(texto, maximo);
        return limpo.Length > 0 ? limpo : reserva;
    }

    /// <summary>A pergunta antes de entrar por um link: diz quem transmite, o que o grupo passa a ver e o que quem transmite pode ver.</summary>
    public static (string Texto, string Sim) Pergunta(LinkDaLivePublico l)
    {
        const string Aviso = "Entrando, as pessoas do grupo passam a ver seu nome, sua foto e quando você está online e ao vivo, e quem transmite pode ver o seu endereço IP. Só aceite se você conhece quem mandou.";
        if (l.Estado == "voltando") // nada de prometer que abre sozinha: não há o que assistir agora
            return ($"A live de {l.Nome} no grupo \"{l.Grupo}\" parou agora há pouco.\n\n{Aviso}\n\nEntrar no grupo {l.Grupo}?", "Entrar no grupo");
        string jogo = l.Jogo.Length > 0 ? $" ({l.Jogo})" : "";
        return ($"{l.Nome} está ao vivo{jogo} no grupo \"{l.Grupo}\".\n\n{Aviso}\n\nEntrar no grupo {l.Grupo} e assistir?", "Entrar e assistir");
    }

    public static string Copiado(string grupo) => $"Link copiado. Quem abrir entra no grupo {grupo} e assiste.";

    /// <summary>Frase de uma recusa de quem abre o link.</summary>
    public static string FraseDeAbrir(string? erro, string? textoServidor) => erro switch
    {
        "link_invalido" or "nao_encontrado" => Acabou, // nao_encontrado: o link está desligado no servidor; para quem abre, é um link que não vale
        "ritmo" => "Muitos pedidos em pouco tempo. Tente de novo em um minuto.",
        "muitas_tentativas" => "Muitos links errados em pouco tempo. Espere uns 10 minutos e tente de novo.",
        "grupo_cheio" => Cheio,
        _ => Conta.FraseDeGrupo(erro, textoServidor is { Length: > 200 } ? textoServidor[..200] : textoServidor),
    };

    /// <summary>Frase de uma recusa de quem transmite (copiar ou cancelar).</summary>
    public static string FraseDeCriar(string? erro, string? textoServidor) => erro switch
    {
        "sem_live" => "O servidor ainda não vê sua live neste grupo. Espere alguns segundos e copie o link de novo.",
        "navegador_desligado" => "Sua conta ainda não atende o navegador, então o link não abriria. Mande o convite do grupo (tela Grupos).",
        "nao_encontrado" => "O link da live está desligado no servidor agora. Mande o convite do grupo (tela Grupos).",
        "ritmo" => "Muitos pedidos em pouco tempo. Tente de novo em um minuto.",
        _ => Conta.FraseDeGrupo(erro, textoServidor is { Length: > 200 } ? textoServidor[..200] : textoServidor),
    };
}

/// <summary>As rotas do link da live (spec 059, F1) vistas pelo app.</summary>
public sealed partial class Conta
{
    volatile bool _linkDaLive;

    /// <summary>O <c>GET /conta/config</c> trouxe <c>link_live: true</c>: o relay está com o link ligado.</summary>
    public bool LinkDaLiveLigado => _linkDaLive;

    static string? TextoDoCampo(JsonObject? j, string chave) => j?[chave] is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    /// <summary>A lista de grupos como o servidor a vê agora. A guardada pode estar velha (saiu do grupo em outro aparelho), e quem abre um link não pode entrar sem ser perguntado.</summary>
    public async Task<EstadoSessao> RelerGruposAsync() => TemConta ? await RenovarAsync() : EstadoSessao.SemConta;

    /// <summary>O que o link mostra a quem vai abrir (rota pública, sem token). Nulo = veja o texto.</summary>
    public async Task<(LinkDaLivePublico? Info, string? Texto)> VerLinkDaLiveAsync(string codigo)
    {
        var r = await ChamarAsync(HttpMethod.Get, "/link-live/" + Uri.EscapeDataString(codigo), null, null);
        if (r.SemRede) return (null, TextoSemRede);
        if (r.Status == HttpStatusCode.TooManyRequests) return (null, LinkDaLive.FraseDeAbrir("ritmo", null));
        if (r.Status == HttpStatusCode.NotFound) return (null, LinkDaLive.Acabou);
        string? estado = TextoDoCampo(r.Json, "estado");
        if (r.Status != HttpStatusCode.OK || estado is not ("ao_vivo" or "voltando" or "cheio"))
            return (null, "O servidor não respondeu como esperado. Espere um pouco e clique no link de novo.");
        return (new LinkDaLivePublico(estado, LinkDaLive.DaRede(TextoDoCampo(r.Json, "nome"), 24, "Alguém"), LinkDaLive.DaRede(TextoDoCampo(r.Json, "jogo"), 60, ""),
            LinkDaLive.DaRede(TextoDoCampo(r.Json, "grupo"), 40, "do link")), null);
    }

    /// <summary>Entra no grupo do link (idempotente para quem já é membro) e atualiza a lista local de grupos.</summary>
    public async Task<ResultadoLinkDaLive> EntrarPeloLinkAsync(string codigo)
    {
        var (r, texto) = await GrupoChamarAsync(HttpMethod.Post, "/link-live/entrar", new JsonObject { ["codigo"] = codigo });
        if (r == null) return new(false, "sem_conta", texto);
        if (r.Status != HttpStatusCode.OK || TextoDoCampo(r.Json, "id") is not { Length: > 0 } id)
        {
            var erro = TextoDoCampo(r.Json, "erro") ?? "erro";
            return new(false, erro, LinkDaLive.FraseDeAbrir(erro, TextoDoCampo(r.Json, "texto")));
        }
        await AtualizarGruposAsync();
        return new(true, GrupoId: id, GrupoNome: LinkDaLive.DaRede(TextoDoCampo(r.Json, "nome"), 40, "do link"), Dono: TextoDoCampo(r.Json, "conta"), Sala: TextoDoCampo(r.Json, "sala"));
    }

    /// <summary>Cria (ou devolve o que já vale) o link da minha live neste grupo.</summary>
    public async Task<ResultadoLinkDaLive> CriarLinkDaLiveAsync(string grupoId)
    {
        var (r, texto) = await GrupoChamarAsync(HttpMethod.Post, "/grupos/" + Uri.EscapeDataString(grupoId) + "/link-live", new JsonObject());
        if (r == null) return new(false, "sem_conta", texto);
        var link = TextoDoCampo(r.Json, "link");
        if (r.Status != HttpStatusCode.OK || link == null || !Uri.TryCreate(link, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return FalhaDoLink(r);
        return new(true, GrupoId: grupoId, Link: u.AbsoluteUri);
    }

    public async Task<ResultadoLinkDaLive> CancelarLinkDaLiveAsync(string grupoId)
    {
        var (r, texto) = await GrupoChamarAsync(HttpMethod.Post, "/grupos/" + Uri.EscapeDataString(grupoId) + "/link-live/cancelar", new JsonObject());
        if (r == null) return new(false, "sem_conta", texto);
        return r.Status == HttpStatusCode.OK ? new(true, GrupoId: grupoId) : FalhaDoLink(r);
    }

    ResultadoLinkDaLive FalhaDoLink(ChamadaResultado r)
    {
        var erro = TextoDoCampo(r.Json, "erro") ?? "erro";
        if (erro == "nao_encontrado") _linkDaLive = false; // o freio foi puxado: o botão some sem esperar a próxima leitura da configuração
        return new(false, erro, LinkDaLive.FraseDeCriar(erro, TextoDoCampo(r.Json, "texto")));
    }
}

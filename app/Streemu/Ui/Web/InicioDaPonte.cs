using System.Text.Json.Nodes;

namespace Streemu.Ui.Web;

/// <summary>Uma pessoa como a Início a mostra. <paramref name="Cor"/>: o nome da cor do nome (spec 042), nunca um valor de cor.</summary>
internal sealed record PessoaNoInicio(string Id, string Nome, string? Cor, string? Avatar);

/// <summary>A live de um amigo. <paramref name="Pessoas"/>: quem assiste, só quando o app sabe (estou assistindo); a sala só leva a contagem. <paramref name="Miniatura"/>: a versão (hash), nunca os bytes.</summary>
internal sealed record LiveNoInicio(PessoaNoInicio Quem, string Jogo, string Qualidade, long DesdeUnixMs, int Assistindo, bool Vendo, bool Abrindo, string? Miniatura, IReadOnlyList<PessoaNoInicio> Pessoas, bool PodeDesistir = false);

/// <summary>A minha live no ar. <paramref name="Stream"/> não vai à página: serve para o Encerrar saber se a live ainda é a mesma depois da pergunta. <paramref name="LinkDaLive"/>: dá para copiar o link agora (spec 059).</summary>
internal sealed record MinhaLiveNoInicio(string Stream, string Jogo, string Qualidade, long DesdeUnixMs, int Assistindo, bool PreviaAberta, bool Privada, bool LinkDaLive = false);

/// <summary>Um convite para stream privada. O código do convite nunca chega aqui.</summary>
internal sealed record ConviteNoInicio(string Id, string Nome, bool Conectando);

/// <summary>A sala: <paramref name="SemGrupo"/> = a conta não está em grupo nenhum; <paramref name="Status"/> é a frase que a própria sala dá.</summary>
internal sealed record SalaNoInicio(bool Ligada, bool SemGrupo, string Status);

/// <param name="Linha">A linha de status do app (a mesma da tela de sempre). <paramref name="Atencao"/>: ela está em cor de aviso.</param>
internal sealed record DadosDoInicio(SalaNoInicio Sala, IReadOnlyList<LiveNoInicio> Lives, MinhaLiveNoInicio? Minha, IReadOnlyList<ConviteNoInicio> Convites,
    string Linha, bool Atencao, int NoPalco, int MaximoNoPalco, bool Leve, long AgoraUnixMs);

/// <summary>O que a Início lê e faz. O que abre janela (player, palco) é adiado por quem implementa: a ação síncrona nunca troca de tela.</summary>
/// <param name="Miniatura">A miniatura mais recente de um amigo ao vivo (hash e JPEG), ou nulo.</param>
/// <param name="CopiarLink">Copia o link da minha live (spec 059); leva o retângulo do botão, em px CSS da página, onde o menu de grupos se apoia.</param>
/// <param name="Encerrar">Para a própria live pelo caminho de sempre, que pergunta quando há gente assistindo.</param>
internal sealed record FonteDoInicio(
    Func<DadosDoInicio> Ler,
    Func<string, (string Versao, byte[] Jpeg)?> Miniatura,
    Func<string, Task> Assistir,
    Action<string> Parar,
    Action AssistirTodos,
    Action<string> Aceitar,
    Action<string> Recusar,
    Action Previa,
    Action<Rectangle> CopiarLink,
    Action Encerrar,
    Action CliqueIgnorado);

/// <summary>
/// O módulo <c>inicio</c> (CONTRATO-INTERFACE, "Início"): o JSON do estado e as ações, sem tocar em controles. As regras de "ainda dá para fazer isso?" ficam aqui, sobre o estado de agora,
/// porque a página pode estar um segundo atrasada.
/// </summary>
internal static class InicioDaPonte
{
    public const string Nome = "inicio";
    /// <summary>Teto da miniatura que viaja: a mesma do protocolo (spec 006, 12 KB).</summary>
    public const int TetoDaMiniatura = 12 * 1024;

    const string FraseLiveAcabou = "Essa transmissão não está mais no ar. Espere a pessoa começar de novo.";
    const string FraseConviteAcabou = "Esse convite não vale mais. Peça outro a quem convidou você.";
    const string FraseSemMinhaLive = "Você não está transmitindo agora. Abra Transmitir para começar.";
    const string FraseSemDuas = "Não há duas transmissões para abrir agora. Escolha uma na lista.";

    /// <summary>Linhas de status que os cartões e os convites já contam (ou que são só ruído nesta tela).</summary>
    static readonly string[] LinhasQueATelaJaMostra = ["Na sala do grupo como", "Assistindo ", "Transmitindo ", "Preparando a conexão com", "Conectando com"];

    public static string FrasePalcoCheio(int maximo) => $"Já são {maximo} streams na janela. Feche uma para abrir outra.";

    /// <summary>
    /// Como a live de um amigo está para mim. Ligação sem player ainda é "abrindo" (o "aceito" e o NAT levam segundos), e é a única hora em que dá para desistir:
    /// antes de a ligação existir não há o que fechar.
    /// </summary>
    public static (bool Vendo, bool Abrindo, bool PodeDesistir) Abertura(bool temLigacao, bool temPlayer, bool pedindo) =>
        (temLigacao && temPlayer, temLigacao ? !temPlayer : pedindo, temLigacao && !temPlayer);

    /// <summary>"Assistir todos juntos": quem abrir agora, pulando o que já está aberto ou sendo aberto, sem passar das vagas do palco (o que está abrindo já ocupa a dele).</summary>
    public static IReadOnlyList<string> QuemAbrirJuntos(IReadOnlyList<(string Id, bool TemLigacao, bool TemPlayer, bool Pedindo)> lives, int noPalco, int maximo)
    {
        int abrindo = lives.Count(l => Abertura(l.TemLigacao, l.TemPlayer, l.Pedindo).Abrindo);
        return lives.Where(l => !l.TemLigacao && !l.Pedindo).Select(l => l.Id).Take(Math.Max(0, maximo - noPalco - abrindo)).ToList();
    }

    /// <summary>Vale a pena pedir miniaturas aos amigos? Na Início da casca, só com alguém ao vivo; nos cartões de sempre, quando eles estão à vista.</summary>
    public static bool QuerMiniaturas(bool inicioDaCascaAVista, Func<bool> haLiveDeAmigo, bool cartoesDeSempreAVista) =>
        cartoesDeSempreAVista || (inicioDaCascaAVista && haLiveDeAmigo());

    /// <summary>Há quanto tempo está no ar, como a legenda do player: "agora", "12 min", "1 h 05 min".</summary>
    public static string TempoNoAr(long desdeUnixMs, long agoraUnixMs)
    {
        var passou = TimeSpan.FromMilliseconds(Math.Max(0, agoraUnixMs - desdeUnixMs));
        return passou.TotalMinutes < 1 ? "agora" : passou.TotalHours < 1 ? $"{(int)passou.TotalMinutes} min" : $"{(int)passou.TotalHours} h {passou.Minutes:00} min";
    }

    public static bool PodeAssistirTodos(DadosDoInicio d) => d.Lives.Count(l => !l.Vendo && !l.Abrindo) >= 2 && d.NoPalco + 2 <= d.MaximoNoPalco;

    /// <summary>
    /// A linha de status que ainda diz algo nesta tela: "Na sala do grupo como..." é só ruído, "Assistindo X" e "Transmitindo Y" já estão nos cartões e, sem sala, a frase dela já aparece no aviso da sala.
    /// </summary>
    static string? Aviso(DadosDoInicio d)
    {
        string t = d.Linha.Trim();
        if (t.Length == 0 || LinhasQueATelaJaMostra.Any(inicio => t.StartsWith(inicio, StringComparison.Ordinal))) return null;
        // sem grupo, só a frase de "sem grupo" repete o aviso da sala: "Você foi removido do grupo X" tem de aparecer
        if (d.Sala.SemGrupo ? t.StartsWith("Você ainda não está em nenhum grupo", StringComparison.Ordinal) : !d.Sala.Ligada && t == d.Sala.Status) return null;
        return Seguro(t, "Algo não deu certo com a conexão. Tente de novo; se continuar, reabra o Streemu.");
    }

    /// <summary>Texto que veio de fora (nome, jogo, erro): o que parecer IP ou token sairia na ponte como tela vazia, então vira a reserva.</summary>
    static string Seguro(string texto, string reserva) => Ponte.TemDadoSensivel(texto) ? reserva : texto;

    static JsonObject Pessoa(PessoaNoInicio p) => new()
    {
        ["id"] = p.Id, ["nome"] = Seguro(p.Nome, "Amigo"), ["cor"] = p.Cor, ["avatar"] = p.Avatar,
    };

    public static JsonObject Estado(DadosDoInicio d)
    {
        var sala = d.Sala;
        string situacao = sala.SemGrupo ? "semGrupo" : sala.Ligada ? "ligada" : "fora";
        string frase = sala.SemGrupo ? "Você ainda não está em nenhum grupo. Crie um ou entre com o convite de um amigo."
            : sala.Ligada ? ""
            : Seguro(sala.Status, "Sem sala do grupo agora. Ela volta sozinha quando der.");
        var lives = new JsonArray();
        foreach (var l in d.Lives)
        {
            var o = Pessoa(l.Quem);
            o["jogo"] = Seguro(l.Jogo, "Jogo");
            o["qualidade"] = Seguro(l.Qualidade, "");
            o["tempo"] = TempoNoAr(l.DesdeUnixMs, d.AgoraUnixMs);
            o["assistindo"] = l.Assistindo;
            o["vendo"] = l.Vendo;
            o["abrindo"] = l.Abrindo;
            o["podeDesistir"] = l.PodeDesistir;
            o["miniatura"] = l.Miniatura;
            o["pessoas"] = new JsonArray(l.Pessoas.Select(p => (JsonNode?)Pessoa(p)).ToArray());
            lives.Add(o);
        }
        var aviso = Aviso(d);
        JsonObject? minha = d.Minha is { } m ? new JsonObject
        {
            ["jogo"] = Seguro(m.Jogo, "Jogo"), ["qualidade"] = Seguro(m.Qualidade, ""), ["tempo"] = TempoNoAr(m.DesdeUnixMs, d.AgoraUnixMs),
            ["assistindo"] = m.Assistindo, ["previa"] = m.PreviaAberta, ["privada"] = m.Privada, ["linkDaLive"] = m.LinkDaLive,
        } : null;
        return new JsonObject
        {
            ["sala"] = new JsonObject { ["situacao"] = situacao, ["frase"] = frase },
            ["aviso"] = aviso == null ? null : new JsonObject { ["texto"] = aviso, ["atencao"] = d.Atencao },
            ["lives"] = lives,
            ["minha"] = minha,
            ["convites"] = new JsonArray(d.Convites.Select(c => (JsonNode?)new JsonObject { ["id"] = c.Id, ["nome"] = Seguro(c.Nome, "Um amigo"), ["conectando"] = c.Conectando }).ToArray()),
            ["assistirTodos"] = PodeAssistirTodos(d),
            ["palcoCheio"] = d.NoPalco >= d.MaximoNoPalco,
            ["leve"] = d.Leve,
        };
    }

    static RecusaDaPonte Recusa(string frase) => new(Ponte.Motivo.DadoRecusado, frase);

    public static ModuloDaPonte Modulo(FonteDoInicio f)
    {
        LiveNoInicio Live(LeitorDeDados dados)
        {
            string id = dados.Texto("id", 64);
            return f.Ler().Lives.FirstOrDefault(l => l.Quem.Id == id) ?? throw Recusa(FraseLiveAcabou);
        }
        ConviteNoInicio Convite(LeitorDeDados dados, DadosDoInicio agora)
        {
            string id = dados.Texto("id", 64);
            return agora.Convites.FirstOrDefault(c => c.Id == id) ?? throw Recusa(FraseConviteAcabou);
        }

        return new ModuloDaPonte(Nome, () => Estado(f.Ler()))
            // a miniatura vem à parte, por pedido, para o estado (que viaja a cada mudança) não carregar os bytes
            .Acao("miniatura", dados =>
            {
                var live = Live(dados);
                if (f.Miniatura(live.Quem.Id) is not { } m || m.Jpeg.Length is 0 or > TetoDaMiniatura) return new JsonObject { ["versao"] = null };
                return new JsonObject { ["versao"] = m.Versao, ["dados"] = "data:image/jpeg;base64," + Convert.ToBase64String(m.Jpeg) };
            })
            .AcaoAsync("assistir", async (dados, _) =>
            {
                var live = Live(dados);
                if (live.Vendo || live.Abrindo) return null; // segundo clique antes de a tela mostrar "Assistindo": abrir de novo ou fechar seria pior que nada
                var d = f.Ler();
                if (d.NoPalco >= d.MaximoNoPalco) throw Recusa(FrasePalcoCheio(d.MaximoNoPalco));
                await f.Assistir(live.Quem.Id);
                return null;
            })
            .Acao("parar", dados =>
            {
                var live = Live(dados);
                if (live.Vendo || live.PodeDesistir) f.Parar(live.Quem.Id); // já fechou por outro caminho: nada a fazer
                return null;
            })
            .Acao("assistirTodos", _ =>
            {
                if (!PodeAssistirTodos(f.Ler())) throw Recusa(FraseSemDuas);
                f.AssistirTodos();
                return null;
            })
            .Acao("aceitar", dados =>
            {
                var d = f.Ler();
                var convite = Convite(dados, d);
                if (convite.Conectando) return null;
                if (d.NoPalco >= d.MaximoNoPalco) throw Recusa(FrasePalcoCheio(d.MaximoNoPalco));
                f.Aceitar(convite.Id);
                return null;
            })
            .Acao("recusar", dados =>
            {
                f.Recusar(Convite(dados, f.Ler()).Id);
                return null;
            })
            .Acao("previa", _ =>
            {
                if (f.Ler().Minha == null) throw Recusa(FraseSemMinhaLive);
                f.Previa();
                return null;
            })
            .Acao("copiarLink", dados =>
            {
                var ancora = PalcoDaPonte.LerAncora(dados);
                if (f.Ler().Minha is not { LinkDaLive: true }) throw Recusa(Net.LinkDaLive.SoNoArEPublica);
                f.CopiarLink(ancora);
                return null;
            })
            .Acao("encerrar", _ =>
            {
                if (f.Ler().Minha == null) throw Recusa(FraseSemMinhaLive);
                f.Encerrar(); // a pergunta a quem tem gente assistindo é do app (a mesma da barra e da bandeja)
                return null;
            })
            .Acao("cliqueIgnorado", _ =>
            {
                f.CliqueIgnorado();
                return null;
            });
    }
}

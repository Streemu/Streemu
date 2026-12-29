using System.Collections.Concurrent;
using System.Drawing.Imaging;
using System.Text.Json.Nodes;
using Streemu.Ui.Multistream;
using Streemu.Ui.Web;

// Casos do módulo da Início (spec 048; app/Streemu/Ui/Web/InicioDaPonte.cs): o JSON do estado, cada ação (válida, inválida e no estado errado), o que nunca vai à página e a arte do vazio.
// Regra pura: nenhum caso abre navegador, janela nem rede.
static class CasosDoInicio
{
    const string Origem = "https://interface.streemu.invalid";
    const long Agora = 1_800_000_000_000;

    static void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }

    /// <summary>A fonte dos casos: o estado que o caso montou e o que o módulo mandou fazer.</summary>
    sealed class Fonte
    {
        public DadosDoInicio Dados = Exemplo();
        public readonly List<string> Feito = [];
        public (string Versao, byte[] Jpeg)? Miniatura = ("abc123", [0xFF, 0xD8, 1, 2, 3]);

        public FonteDoInicio Ligar() => new(
            () => Dados,
            id => Miniatura,
            id => { Feito.Add("assistir " + id); return Task.CompletedTask; },
            id => Feito.Add("parar " + id),
            () => Feito.Add("todos"),
            id => Feito.Add("aceitar " + id),
            id => Feito.Add("recusar " + id),
            () => Feito.Add("previa"),
            r => Feito.Add($"link {r.X},{r.Y},{r.Width},{r.Height}"),
            () => Feito.Add("encerrar"),
            () => Feito.Add("cliqueIgnorado"));
    }

    static LiveNoInicio Live(string id, string nome, bool vendo = false, bool abrindo = false, string jogo = "Peak", bool podeDesistir = false) =>
        new(new PessoaNoInicio(id, nome, "lilas", null), jogo, "1080p 60 FPS", Agora - 12 * 60_000, 2, vendo, abrindo, "abc123", [], podeDesistir);

    static DadosDoInicio Exemplo() => new(
        new SalaNoInicio(true, false, "Na sala do grupo."),
        [Live("c-aaaaaaaaaaaa", "Bia", vendo: true), Live("c-bbbbbbbbbbbb", "Duda"), Live("c-cccccccccccc", "Rafa")],
        new MinhaLiveNoInicio("STREAM-SECRETO", "Hollow Knight", "1080p 60 FPS", Agora - 65 * 60_000, 3, false, false),
        [new ConviteNoInicio("c-dddddddddddd", "Léo", false), new ConviteNoInicio("c-eeeeeeeeeeee", "Nina", true)],
        "Na sala do grupo como Ana.", false, 1, 4, false, Agora);

    static (Ponte Ponte, Fonte Fonte, BlockingCollection<string> Saidas) Nova()
    {
        var fonte = new Fonte();
        var saidas = new BlockingCollection<string>();
        var ponte = new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { });
        ponte.Registrar(InicioDaPonte.Modulo(fonte.Ligar()));
        ponte.Enviar = saidas.Add;
        return (ponte, fonte, saidas);
    }

    /// <summary>Uma ação e a resposta dela, venha na hora ou depois.</summary>
    static JsonObject Pedir((Ponte Ponte, Fonte Fonte, BlockingCollection<string> Saidas) p, string acao, string dados = "{}")
    {
        string? r = p.Ponte.Receber(Origem + "/", $"{{\"v\":1,\"id\":\"c1\",\"tipo\":\"inicio.{acao}\",\"dados\":{dados}}}");
        if (r == null && !p.Saidas.TryTake(out r, TimeSpan.FromSeconds(10))) throw new Exception($"inicio.{acao} não respondeu");
        return (JsonObject)JsonNode.Parse(r!)!;
    }

    static string Id(string id) => $"{{\"id\":\"{id}\"}}";
    static bool Ok(JsonObject r) => (bool)r["ok"]!;
    static string Codigo(JsonObject r) => (string?)r["erro"]?["codigo"] ?? "";

    public static void Registrar(Action<string, Action> registrar)
    {
        // as assíncronas respondem sem bomba de mensagens (o mesmo cuidado dos casos da ponte)
        void Caso(string nome, Action corpo) => registrar(nome, () =>
        {
            var antes = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            try { corpo(); }
            finally { SynchronizationContext.SetSynchronizationContext(antes); }
        });

        Caso("web-inicio-estado", () =>
        {
            var p = Nova();
            var r = Pedir(p, "obter");
            Exige(Ok(r), "o estado deveria sair: " + r.ToJsonString());
            var d = r["dados"]!;
            var lives = (JsonArray)d["lives"]!;
            Exige(lives.Count == 3 && (string)lives[0]!["nome"]! == "Bia" && (string)lives[0]!["cor"]! == "lilas", "as lives na ordem que o app mandou, com o nome da cor");
            Exige((string)lives[0]!["tempo"]! == "12 min" && (bool)lives[0]!["vendo"]! && (string)lives[0]!["miniatura"]! == "abc123", "tempo, vendo e a versão da miniatura: " + lives[0]!.ToJsonString());
            Exige((string)d["minha"]!["tempo"]! == "1 h 05 min" && (int)d["minha"]!["assistindo"]! == 3, "a minha live: " + d["minha"]!.ToJsonString());
            Exige(((JsonArray)d["convites"]!).Count == 2 && (bool)d["convites"]![1]!["conectando"]!, "os convites");
            Exige((string)d["sala"]!["situacao"]! == "ligada" && d["aviso"] == null, "\"Na sala do grupo como\" não é aviso");
            Exige((bool)d["assistirTodos"]! && !(bool)d["palcoCheio"]!, "duas lives fora do palco e há vaga: assistir todos");
            string json = d.ToJsonString();
            Exige(!json.Contains("STREAM-SECRETO") && !json.Contains("data:image/jpeg"), "o id da minha live e os bytes da miniatura não viajam no estado");
        });

        Caso("web-inicio-tempo-e-textos", () =>
        {
            Exige(InicioDaPonte.TempoNoAr(Agora - 20_000, Agora) == "agora" && InicioDaPonte.TempoNoAr(Agora + 5000, Agora) == "agora", "menos de um minuto e relógio adiantado");
            Exige(InicioDaPonte.TempoNoAr(Agora - 59 * 60_000, Agora) == "59 min" && InicioDaPonte.TempoNoAr(Agora - 3 * 3_600_000, Agora) == "3 h 00 min", "minutos e horas");
        });

        Caso("web-inicio-sala-e-aviso", () =>
        {
            var semGrupo = InicioDaPonte.Estado(Exemplo() with { Sala = new(false, true, "Você ainda não está em nenhum grupo."), Linha = "Você ainda não está em nenhum grupo. Crie um." });
            Exige((string)semGrupo["sala"]!["situacao"]! == "semGrupo" && semGrupo["aviso"] == null, "sem grupo: a frase da sala basta");
            var fora = InicioDaPonte.Estado(Exemplo() with { Sala = new(false, false, "Reconectando à sala do grupo..."), Linha = "Reconectando à sala do grupo..." });
            Exige((string)fora["sala"]!["situacao"]! == "fora" && (string)fora["sala"]!["frase"]! == "Reconectando à sala do grupo..." && fora["aviso"] == null, "fora: a frase da sala, sem repetir no aviso");
            var erro = InicioDaPonte.Estado(Exemplo() with { Linha = "Não deu para preparar a conexão com Bia: sem rede", Atencao = true });
            Exige(((string)erro["aviso"]!["texto"]!).StartsWith("Não deu") && (bool)erro["aviso"]!["atencao"]!, "o motivo de uma falha aparece");
            foreach (var ruido in new[] { "", "Assistindo Bia.", "Transmitindo Peak." })
                Exige(InicioDaPonte.Estado(Exemplo() with { Linha = ruido })["aviso"] == null, $"\"{ruido}\" já está nos cartões");
            foreach (var ruido in new[] { "Preparando a conexão com Bia...", "Conectando com Bia..." })
                Exige(InicioDaPonte.Estado(Exemplo() with { Linha = ruido })["aviso"] == null, $"\"{ruido}\": o cartão já diz \"Abrindo…\"");
            var removido = InicioDaPonte.Estado(Exemplo() with { Sala = new(false, true, "Entrando na sala do grupo..."), Linha = "Você foi removido do grupo Casa." });
            Exige((string?)removido["aviso"]?["texto"] == "Você foi removido do grupo Casa.", "sem grupo, o motivo de ter ficado sem ele aparece: " + removido.ToJsonString());
            Exige(!(bool)InicioDaPonte.Estado(Exemplo() with { NoPalco = 3 })["assistirTodos"]!, "com uma vaga só não há \"todos juntos\"");
            Exige((bool)InicioDaPonte.Estado(Exemplo() with { NoPalco = 4 })["palcoCheio"]!, "palco cheio");
        });

        Caso("web-inicio-sem-dado-sensivel", () =>
        {
            var p = Nova();
            p.Fonte.Dados = Exemplo() with
            {
                Lives = [Live("c-aaaaaaaaaaaa", "203.0.113.25", jogo: "Jogo 198.51.100.7")],
                Linha = "Não deu para conectar em 203.0.113.25: Bearer abc.def", Atencao = true,
                Convites = [new("c-dddddddddddd", "st1.segredo", false)],
            };
            var r = Pedir(p, "obter");
            Exige(Ok(r), "um IP num nome, jogo ou erro não pode apagar a tela inteira: " + r.ToJsonString());
            string json = r.ToJsonString();
            Exige(!json.Contains("203.0.113") && !json.Contains("198.51.100.7") && !json.Contains("st1.") && !json.Contains("Bearer"), "nada de IP nem token: " + json);
        });

        Caso("web-inicio-acoes", () =>
        {
            var p = Nova();
            Exige(Ok(Pedir(p, "assistir", Id("c-bbbbbbbbbbbb"))), "assistir");
            Exige(Ok(Pedir(p, "parar", Id("c-aaaaaaaaaaaa"))), "parar o que estou vendo");
            Exige(Ok(Pedir(p, "assistirTodos")), "assistir todos");
            Exige(Ok(Pedir(p, "aceitar", Id("c-dddddddddddd"))) && Ok(Pedir(p, "recusar", Id("c-dddddddddddd"))), "convite");
            Exige(Ok(Pedir(p, "previa")) && Ok(Pedir(p, "encerrar")) && Ok(Pedir(p, "cliqueIgnorado")), "prévia, parar a minha e o clique cedo demais");
            var m = Pedir(p, "miniatura", Id("c-aaaaaaaaaaaa"));
            Exige((string)m["dados"]!["versao"]! == "abc123" && ((string)m["dados"]!["dados"]!).StartsWith("data:image/jpeg;base64,"), "a miniatura vem à parte: " + m.ToJsonString());
            string feito = string.Join("|", p.Fonte.Feito);
            Exige(feito == "assistir c-bbbbbbbbbbbb|parar c-aaaaaaaaaaaa|todos|aceitar c-dddddddddddd|recusar c-dddddddddddd|previa|encerrar|cliqueIgnorado", "cada ação chama o app uma vez: " + feito);
        });

        Caso("web-inicio-link-da-live", () =>
        {
            const string botao = "{\"x\":10,\"y\":20,\"largura\":150,\"altura\":36}";
            var p = Nova();
            Exige(!(bool)InicioDaPonte.Estado(p.Fonte.Dados)["minha"]!["linkDaLive"]! && !Ok(Pedir(p, "copiarLink", botao)), "sem o app dizer que vale, não há botão nem cópia");
            p.Fonte.Dados = Exemplo() with { Minha = null };
            Exige(!Ok(Pedir(p, "copiarLink", botao)), "sem live própria");
            p.Fonte.Dados = Exemplo() with { Minha = Exemplo().Minha! with { LinkDaLive = true } };
            Exige((bool)InicioDaPonte.Estado(p.Fonte.Dados)["minha"]!["linkDaLive"]!, "vale: o botão aparece");
            Exige(!Ok(Pedir(p, "copiarLink")), "sem o lugar do botão o menu não teria onde se apoiar");
            Exige(p.Fonte.Feito.Count == 0, "recusa não chama o app: " + string.Join("|", p.Fonte.Feito));
            Exige(Ok(Pedir(p, "copiarLink", botao)) && p.Fonte.Feito.Single() == "link 10,20,150,36", "copia uma vez, com o lugar do botão");
        });

        Caso("web-inicio-acoes-invalidas", () =>
        {
            var p = Nova();
            foreach (var acao in new[] { "assistir", "parar", "aceitar", "recusar", "miniatura" })
            {
                foreach (var ruim in new[] { "{}", "{\"id\":7}", "{\"id\":\"\"}", "{\"id\":\"" + new string('a', 65) + "\"}" })
                    Exige(Codigo(Pedir(p, acao, ruim)) == Ponte.Motivo.RequisicaoInvalida, $"{acao} {ruim} está fora do formato");
                Exige(Codigo(Pedir(p, acao, Id("c-zzzzzzzzzzzz"))) == Ponte.Motivo.DadoRecusado, $"{acao} de quem não está na tela é recusado");
            }
            p.Fonte.Dados = Exemplo() with { NoPalco = 4, Minha = null, Lives = [Live("c-bbbbbbbbbbbb", "Duda")] };
            var cheio = Pedir(p, "assistir", Id("c-bbbbbbbbbbbb"));
            Exige(Codigo(cheio) == Ponte.Motivo.DadoRecusado && ((string)cheio["erro"]!["frase"]!).Contains("4 streams"), "palco cheio diz o motivo e a saída: " + cheio.ToJsonString());
            Exige(Codigo(Pedir(p, "aceitar", Id("c-dddddddddddd"))) == Ponte.Motivo.DadoRecusado, "convite com o palco cheio");
            foreach (var acao in new[] { "previa", "encerrar", "assistirTodos" })
                Exige(Codigo(Pedir(p, acao)) == Ponte.Motivo.DadoRecusado, $"{acao} no estado errado é recusado");
            Exige(p.Fonte.Feito.Count == 0, "nada chegou ao app: " + string.Join("|", p.Fonte.Feito));
        });

        Caso("web-inicio-segundo-clique-nao-faz-nada", () =>
        {
            var p = Nova();
            p.Fonte.Dados = Exemplo() with { Lives = [Live("c-aaaaaaaaaaaa", "Bia", vendo: true), Live("c-bbbbbbbbbbbb", "Duda", abrindo: true), Live("c-cccccccccccc", "Rafa")] };
            Exige(Ok(Pedir(p, "assistir", Id("c-aaaaaaaaaaaa"))) && Ok(Pedir(p, "assistir", Id("c-bbbbbbbbbbbb"))), "já vendo ou abrindo");
            Exige(Ok(Pedir(p, "parar", Id("c-cccccccccccc"))), "parar o que não estou vendo");
            Exige(Ok(Pedir(p, "aceitar", Id("c-eeeeeeeeeeee"))), "convite já conectando");
            Exige(p.Fonte.Feito.Count == 0, "nada é feito duas vezes: " + string.Join("|", p.Fonte.Feito));
        });

        Caso("web-inicio-miniatura-com-teto", () =>
        {
            var p = Nova();
            p.Fonte.Miniatura = ("abc123", new byte[InicioDaPonte.TetoDaMiniatura + 1]);
            var grande = Pedir(p, "miniatura", Id("c-aaaaaaaaaaaa"));
            Exige(Ok(grande) && grande["dados"]!["versao"] == null && grande["dados"]!["dados"] == null, "acima do teto não viaja");
            p.Fonte.Miniatura = null;
            Exige(Pedir(p, "miniatura", Id("c-aaaaaaaaaaaa"))["dados"]!["versao"] == null, "sem miniatura ainda");
        });

        Caso("web-inicio-desistir-da-abertura", () =>
        {
            Exige(InicioDaPonte.Abertura(false, false, false) == (false, false, false), "nada em curso");
            Exige(InicioDaPonte.Abertura(false, false, true) == (false, true, false), "pedido sendo preparado: abrindo, sem o que fechar ainda");
            Exige(InicioDaPonte.Abertura(true, false, false) == (false, true, true), "ligação sem player ainda é abrindo, e dá para desistir");
            Exige(InicioDaPonte.Abertura(true, true, false) == (true, false, false), "com player, estou vendo");

            var p = Nova();
            p.Fonte.Dados = Exemplo() with { Lives = [Live("c-bbbbbbbbbbbb", "Duda", abrindo: true, podeDesistir: true)] };
            Exige((bool)Pedir(p, "obter")["dados"]!["lives"]![0]!["podeDesistir"]!, "a página sabe que dá para desistir");
            Exige(Ok(Pedir(p, "assistir", Id("c-bbbbbbbbbbbb"))) && Ok(Pedir(p, "parar", Id("c-bbbbbbbbbbbb"))), "assistir de novo e desistir");
            Exige(string.Join("|", p.Fonte.Feito) == "parar c-bbbbbbbbbbbb", "só o desistir chega ao app: " + string.Join("|", p.Fonte.Feito));
        });

        Caso("web-inicio-assistir-todos-pula-quem-esta-abrindo", () =>
        {
            (string, bool, bool, bool) Fechada(string id) => (id, false, false, false);
            var lives = new[] { ("vendo", true, true, false), ("ligando", true, false, false), ("pedindo", false, false, true), Fechada("a"), Fechada("b") };
            Exige(string.Join(",", InicioDaPonte.QuemAbrirJuntos(lives, noPalco: 1, maximo: 4)) == "a", "uma vaga: as duas que estão abrindo já ocupam as delas");
            Exige(string.Join(",", InicioDaPonte.QuemAbrirJuntos(lives, noPalco: 1, maximo: 8)) == "a,b", "com vaga, só as fechadas, na ordem");
            Exige(InicioDaPonte.QuemAbrirJuntos(lives, noPalco: 4, maximo: 4).Count == 0, "palco cheio não abre ninguém");
        });

        Caso("web-inicio-quando-pedir-miniaturas", () =>
        {
            Exige(InicioDaPonte.QuerMiniaturas(true, () => true, false), "Início da casca à vista com alguém ao vivo");
            Exige(!InicioDaPonte.QuerMiniaturas(true, () => false, false), "sem ninguém ao vivo não há o que pedir");
            Exige(!InicioDaPonte.QuerMiniaturas(false, () => true, false), "fora da vista não pede");
            Exige(InicioDaPonte.QuerMiniaturas(false, () => false, true), "os cartões de sempre à vista seguem como eram");
        });

        Caso("web-inicio-arte-e-miniatura-guardada", () =>
        {
            foreach (var caminho in ArtesDaCasca.CaminhosDaArte)
            {
                var png = ArtesDaCasca.Ler(caminho);
                int teto = caminho == "arte/entrada-mumu.png" ? 200_000 : 60_000; // cada arte no tamanho em que aparece
                Exige(png is { Length: > 1000 } && png.Length < teto && png[1] == (byte)'P', $"{caminho} deveria vir do exe, já reduzida");
                Exige(ServidorDeRecursos.CacheDe(caminho) == "max-age=3600", $"{caminho} pode ficar no cache");
            }
            Exige(ServidorDeRecursos.CacheDe("dist/principal.js") == "no-store", "o pacote nunca fica no cache");
            Exige(ArtesDaCasca.Ler("arte/mumu-dormindo.png") == null && ArtesDaCasca.Ler("arte/../x.png") == null, "lista fechada");

            using var bitmap = new Bitmap(32, 18);
            using var memoria = new MemoryStream();
            bitmap.Save(memoria, ImageFormat.Jpeg);
            byte[] jpeg = memoria.ToArray();
            using var miniaturas = new LiveThumbnails();
            Exige(miniaturas.Jpeg("s1") == null && miniaturas.Apply(ThumbnailMessage.Image("s1", jpeg)), "a miniatura boa entra");
            var guardada = miniaturas.Jpeg("s1");
            Exige(guardada is { } g && g.Jpeg.SequenceEqual(jpeg) && g.Versao.Length == 16, "o JPEG como chegou e o hash");
        });
    }
}

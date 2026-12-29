using System.Text.Json;
using System.Text.Json.Nodes;
using Streemu.Ui.Web;

// O palco das lives na casca (módulo "palco"; Ui/Web/PalcoDaPonte.cs): o JSON que sai e a validação do que a página pede. Nenhum caso abre janela, player nem rede.
static class CasosDoPalco
{
    static void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }

    static readonly string[] Vivas = ["p1", "p2", "p3", "p4", "p5"];

    const string Chave = "f0123456789abcdef-1a2b";

    static LiveNoPalco Live(string id, string nome = "Bruno", string? frase = null) => new(id, nome, "Minecraft", DateTimeOffset.FromUnixTimeSeconds(1000), Chave, false,
        EstadoDaPeca.Tocando, frase, new(NivelDaLive.Alerta, "Sua conexão oscilou."), 80, false, [new("Lia", Chave)], 16d / 9, true, true, false);

    static JsonElement Json(string texto) => JsonDocument.Parse(texto).RootElement.Clone();

    static string Peca(string id, double x, double y, double w, double h, string pequena = "false") =>
        FormattableString.Invariant($"{{\"id\":\"{id}\",\"x\":{x},\"y\":{y},\"w\":{w},\"h\":{h},\"pequena\":{pequena}}}");

    static JsonElement Layout(string pecas, string palco = "{\"w\":1000,\"h\":600}", string preset = "grade", string n = "3") =>
        Json($"{{\"n\":{n},\"preset\":\"{preset}\",\"palco\":{palco},\"pecas\":[{pecas}]}}");

    static void Recusa(Action fazer, string oque)
    {
        try { fazer(); }
        catch (RecusaDaPonte) { return; }
        throw new Exception($"deveria recusar: {oque}");
    }

    public static void Registrar(Action<string, Action> caso)
    {
        caso("palco web: o JSON segue o contrato e uma referência a live que sumiu vira nulo", () =>
        {
            var j = PalcoDaPonte.Montar(new([Live("p1"), Live("p2")], "p2", true, "Ctrl+Alt+M", new(7, "p1", TipoDeGesto.ArrastoFim, 3, 4, "p2")));
            var l = j["lives"]![0]!;
            Exige(string.Join(",", l.AsObject().Select(c => c.Key)) == "id,nome,jogo,desde,foto,previa,estado,frase,qualidade,volume,mudo,quem,proporcao,podeDenunciar,podeConsertar,pequena,cor,anunciada,reacoes,reagirNovo,linkDaLive", l.ToJsonString());
            // o botão de copiar o link (spec 059) só vale na própria prévia, mesmo que a live de outro venha marcada por engano
            var links = PalcoDaPonte.Montar(new([Live("p1") with { Previa = true, LinkDaLive = true }, Live("p2") with { LinkDaLive = true }, Live("p3") with { Previa = true }], null, false, null, null))["lives"]!;
            Exige((bool?)links[0]!["linkDaLive"] == true && (bool?)links[1]!["linkDaLive"] == false && (bool?)links[2]!["linkDaLive"] == false, "link só na prévia: " + links.ToJsonString());
            var novas = PalcoDaPonte.Montar(new([Live("p1") with { Reacoes = true, ReagirNovo = true }, Live("p2") with { ReagirNovo = true }], null, false, null, null))["lives"]!;
            Exige((bool?)novas[0]!["reagirNovo"] == true && (bool?)novas[1]!["reagirNovo"] == false, "sem reações não há novidade: " + novas.ToJsonString());
            Exige(l["cor"] == null && l["anunciada"] == null && j["aviso"] == null, j.ToJsonString());
            var com = PalcoDaPonte.Montar(new([Live("p1") with { Cor = "lilas", Anunciada = "1080p 60 FPS" }, Live("p2") with { Cor = "#ff0000" }], null, false, null, null, "Bruno parou de transmitir."));
            Exige((string?)com["lives"]![0]!["cor"] == "lilas" && (string?)com["lives"]![0]!["anunciada"] == "1080p 60 FPS" && com["lives"]![1]!["cor"] == null
                && (string?)com["aviso"] == "Bruno parou de transmitir.", com.ToJsonString());
            Exige((string?)l["estado"] == "tocando" && (string?)l["qualidade"]!["nivel"] == "alerta" && (long?)l["desde"] == 1_000_000 && (int?)l["volume"] == 80, l.ToJsonString());
            Exige((string?)j["telaCheia"] == "p2" && (bool?)j["somSegueFoco"] == true && (string?)j["gesto"]!["tipo"] == "arrastoFim" && (string?)j["gesto"]!["alvo"] == "p2", j.ToJsonString());
            var torto = PalcoDaPonte.Montar(new([Live("p1") with { Volume = 900, Proporcao = double.NaN }], "p9", false, null, new(1, "p9", TipoDeGesto.Clique, 0, 0)));
            Exige(torto["telaCheia"] == null && torto["gesto"] == null && (int?)torto["lives"]![0]!["volume"] == 100, torto.ToJsonString());
            Exige(Math.Abs((double)torto["lives"]![0]!["proporcao"]! - 16d / 9) < 1e-9 && torto.ToJsonString().Length > 0, "proporção inválida vira 16:9");
        });

        caso("palco web: nada sensível vaza e o id é só o número da sessão", () =>
        {
            var j = PalcoDaPonte.Montar(new([Live("p1", "alguem@exemplo.com", @"Falhou em C:\Videos\de-fulano\clipe.mkv (203.0.113.7:4455)"), Live("c-abc123def456"), Live("203.0.113.9"), Live("p1")],
                null, false, null, new(1, "p1", TipoDeGesto.ArrastoFim, 0, 0, "203.0.113.9"))).ToJsonString();
            Exige(!j.Contains("fulano") && !j.Contains("203.0.113") && !j.Contains("alguem@") && !j.Contains("c-abc123def456"), j);
            Exige(JsonNode.Parse(j)!["lives"]!.AsArray().Count == 1, "só a live de id opaco, uma vez");
            Exige(!j.Contains("4455"), "a porta não sobra depois do IP: " + j);
            foreach (var foto in new[] { "c-abc123def456", "203.0.113.7:4455", "data:image/png;base64,AAAA", @"C:\Videos\de-fulano\a.png", "fulano", "" })
            {
                var x = PalcoDaPonte.Montar(new([Live("p1") with { Foto = foto, Quem = [new("Lia", foto)] }], null, false, null, null));
                Exige(x["lives"]![0]!["foto"] == null && x["lives"]![0]!["quem"]![0]!["foto"] == null, $"foto fora do formato: {foto}");
            }
            var boa = PalcoDaPonte.Montar(new([Live("p1")], null, false, null, null))["lives"]![0]!;
            Exige((string?)boa["foto"] == Chave && (string?)boa["quem"]![0]!["foto"] == Chave, boa.ToJsonString());
            var numero = new PalcoDaPonte.NumeradorDoPalco();
            object a = new(), b = new();
            Exige(numero.Id(a) == "p1" && numero.Id(b) == "p2" && numero.Id(a) == "p1" && PalcoDaPonte.EhId(numero.Id(b)) && !PalcoDaPonte.EhId("c-1"), "um id por live");
        });

        caso("palco web: o layout em px físicos a 100, 125, 150 e 200%", () =>
        {
            foreach (var (escala, esperado) in new (double, Rectangle)[]
            {
                (1.0, Rectangle.FromLTRB(8, 56, 488, 326)), (1.25, Rectangle.FromLTRB(10, 70, 610, 408)),
                (1.5, Rectangle.FromLTRB(12, 84, 732, 489)), (2.0, Rectangle.FromLTRB(16, 112, 976, 652)),
            })
            {
                var r = PalcoDaPonte.LerLayout(Layout(Peca("p1", 8, 56, 480, 270, "true")), escala, new Size((int)(1000 * escala), (int)(600 * escala)), Vivas);
                Exige(r.N == 3 && r.Preset == "grade" && r.Pecas.Single() is { Id: "p1", Pequena: true } p && p.Onde == esperado, $"{escala}: {r.Pecas.Single().Onde}");
            }
            // valores que a página alinhou a 125% voltam exatos em pixels
            var area = new Size(1250, 750);
            var frac = PalcoDaPonte.LerLayout(Layout(Peca("p1", 0, 26.4, 500.8, 281.6) + "," + Peca("p2", 507.2, 26.4, 492.8, 281.6)), 1.25, area, Vivas);
            Exige(frac.Pecas[0].Onde == Rectangle.FromLTRB(0, 33, 626, 385) && frac.Pecas[1].Onde.Left == 634 && frac.Pecas[1].Onde.Right == 1250, $"{frac.Pecas[0].Onde} {frac.Pecas[1].Onde}");
            Exige(PalcoDaPonte.LerLayout(Layout(""), 1.25, area, Vivas).Pecas.Count == 0, "lista vazia esconde tudo");
        });

        caso("palco web: página atrasada num redimensionamento é recusada; até 2 px é arredondamento", () =>
        {
            var tudo = Layout(Peca("p1", 0, 0, 1000, 600));
            foreach (var (largura, altura) in new (int, int)[] { (1000, 600), (998, 599), (1002, 602) })
            {
                var onde = PalcoDaPonte.LerLayout(tudo, 1, new Size(largura, altura), Vivas).Pecas.Single().Onde;
                Exige(onde == Rectangle.FromLTRB(0, 0, Math.Min(largura, 1000), Math.Min(altura, 600)), $"{largura}x{altura}: {onde}");
            }
            foreach (var (largura, altura) in new (int, int)[] { (997, 600), (1003, 600), (1000, 500), (1600, 900) })
                Recusa(() => PalcoDaPonte.LerLayout(tudo, 1, new Size(largura, altura), Vivas), $"área {largura}x{altura}");
            // a 150%, o innerWidth inteiro (669 para 1003 px) passa
            Exige(PalcoDaPonte.LerLayout(Layout("", "{\"w\":669,\"h\":400}"), 1.5, new Size(1003, 600), Vivas).Pecas.Count == 0, "arredondamento do innerWidth");
            // a 350% um pixel CSS são 3,5 físicos: a folga acompanha a escala
            Exige(PalcoDaPonte.LerLayout(Layout("", "{\"w\":286,\"h\":172}"), 3.5, new Size(1004, 600), Vivas).Pecas.Count == 0, "arredondamento a 350%");
            Exige(!PalcoDaPonte.PaginaAtrasada(Layout("", "{\"w\":\"x\",\"h\":400}"), 1, new Size(1000, 600)), "medida que não é número");
            Recusa(() => PalcoDaPonte.LerLayout(Layout("", "{\"w\":285,\"h\":172}"), 3.5, new Size(1004, 600), Vivas), "mais de 1 px CSS a 350%");
        });

        caso("palco web: layout torto é recusado inteiro", () =>
        {
            var area = new Size(1000, 600);
            var boa = Peca("p1", 0, 0, 400, 225);
            foreach (var (oque, dados) in new (string, JsonElement)[]
            {
                ("x negativo", Layout(boa + "," + Peca("p2", -1, 0, 100, 100))),
                ("y negativo", Layout(Peca("p1", 0, -0.5, 100, 100))),
                ("largura zero", Layout(Peca("p1", 0, 0, 0, 100))),
                ("altura negativa", Layout(Peca("p1", 0, 0, 100, -5))),
                ("fora da página", Layout(Peca("p1", 800, 0, 400, 225))),
                ("gigante", Layout(Peca("p1", 0, 0, 1e12, 225))),
                ("infinito", Layout("{\"id\":\"p1\",\"x\":0,\"y\":0,\"w\":1e999,\"h\":10,\"pequena\":false}")),
                ("nulo (NaN vira null no JSON)", Layout("{\"id\":\"p1\",\"x\":null,\"y\":0,\"w\":10,\"h\":10,\"pequena\":false}")),
                ("texto no número", Layout("{\"id\":\"p1\",\"x\":\"0\",\"y\":0,\"w\":10,\"h\":10,\"pequena\":false}")),
                ("sem pequena", Layout("{\"id\":\"p1\",\"x\":0,\"y\":0,\"w\":10,\"h\":10}")),
                ("cinco peças", Layout(string.Join(",", Vivas.Select(id => Peca(id, 0, 0, 100, 60))))),
                ("id desconhecido", Layout(boa + "," + Peca("p9", 0, 300, 100, 60))),
                ("id repetido", Layout(boa + "," + boa)),
                ("preset fora da lista", Layout(boa, preset: "auto")),
                ("n zero", Layout(boa, n: "0")),
                ("sem palco", Layout(boa, palco: "null")),
                ("palco zerado", Layout(boa, palco: "{\"w\":0,\"h\":600}")),
                ("pecas que não é lista", Json("{\"n\":1,\"preset\":\"grade\",\"palco\":{\"w\":10,\"h\":10},\"pecas\":{}}")),
                ("peça que não é objeto", Layout("3")),
                ("dados que não são objeto", Json("[]")),
            })
                Recusa(() => PalcoDaPonte.LerLayout(dados, 1, area, Vivas), oque);
            Recusa(() => PalcoDaPonte.LerLayout(Layout(boa), double.NaN, area, Vivas), "escala NaN");
            Recusa(() => PalcoDaPonte.LerLayout(Layout(boa), 1, Size.Empty, Vivas), "área vazia");
        });

        caso("palco web: ações válidas passam; id que sumiu, volume fora da faixa e tecla fora da lista são recusados", () =>
        {
            static LeitorDeDados D(string texto) => new(Json(texto));
            Exige(PalcoDaPonte.LerId(D("{\"id\":\"p2\"}"), Vivas) == "p2", "id");
            Exige(PalcoDaPonte.LerVolume(D("{\"id\":\"p1\",\"valor\":0}"), Vivas) == ("p1", 0) && PalcoDaPonte.LerVolume(D("{\"id\":\"p1\",\"valor\":100}"), Vivas) == ("p1", 100), "volume");
            Exige(PalcoDaPonte.LerTecla(D("{\"id\":\"p1\",\"tecla\":\"esc\"}"), Vivas) == ("p1", "esc"), "tecla");
            Exige(PalcoDaPonte.LerChaveDeImagem(D("{\"chave\":\"f1\"}")) == "f1", "imagem");
            foreach (var torto in new[] { "{}", "{\"id\":7}", "{\"id\":\"p9\"}", "{\"id\":\"\"}" })
                Recusa(() => PalcoDaPonte.LerId(D(torto), Vivas), torto);
            foreach (var torto in new[] { "{\"id\":\"p1\",\"valor\":101}", "{\"id\":\"p1\",\"valor\":-1}", "{\"id\":\"p1\",\"valor\":50.5}", "{\"id\":\"p1\"}" })
                Recusa(() => PalcoDaPonte.LerVolume(D(torto), Vivas), torto);
            Recusa(() => PalcoDaPonte.LerTecla(D("{\"id\":\"p1\",\"tecla\":\"f4\"}"), Vivas), "tecla fora da lista");
            Recusa(() => PalcoDaPonte.LerChaveDeImagem(D("{}")), "sem chave");
        });
    }
}

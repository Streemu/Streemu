using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Streemu.Net;
using Streemu.Ui;
using Streemu.Ui.Web;

// A tela Grupos e a janela de página na ponte (spec 048; app/Streemu/Ui/Web/GruposDaPonte.cs e MenuDaPonte.cs): montagem do JSON, cada ação (válida, inválida, estado errado), a conta de
// onde o menu nasce e a escolha remontada. Regra pura: nada abre janela, navegador nem rede; a denúncia é só o pedido da página num dublê (nada é enviado).
static class CasosDeGruposEMenus
{
    const string Origem = "https://interface.streemu.invalid";

    static void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }

    static string Cmd(string tipo, string dados) => $"{{\"v\":1,\"id\":\"c1\",\"tipo\":\"{tipo}\",\"dados\":{dados}}}";

    static JsonObject Resp(string? json) => (JsonObject)JsonNode.Parse(json ?? throw new Exception("esperava uma resposta, veio nulo"))!;

    static (Ponte Ponte, BlockingCollection<string> Saidas) Com(ModuloDaPonte modulo)
    {
        var saidas = new BlockingCollection<string>();
        var ponte = new Ponte(Origem, () => true, () => "escuro", "0.6.0", _ => { });
        ponte.Registrar(modulo);
        ponte.Enviar = saidas.Add;
        return (ponte, saidas);
    }

    static EstadoDosGrupos Exemplo(bool ocupado = false) => new(false, ocupado, null,
    [
        new("g1", "Noite de jogo", "dono",
        [
            new("eu", "Mimi", null, true, true, Avatar: "data:image/png;base64,AAAA"),
            new("p2", "Teteu", "Mateus", false, false, Cor: "lilas", Nivel: 3, NivelConta: 4, Insignia: "x", InsigniaNome: "X", InsigniaArte: "data:image/png;base64,BBBB"),
        ]),
        new("g2", "", "membro", [new("p3", "", null, true, false)]),
        new("g3", "Sem detalhes", null, null),
    ]);

    static string Resultado(Ponte ponte, BlockingCollection<string> saidas, string tipo, string dados)
    {
        var agora = ponte.Receber(Origem + "/", Cmd(tipo, dados));
        if (agora != null) return agora;
        return saidas.TryTake(out var depois, TimeSpan.FromSeconds(10)) ? depois : throw new Exception("a resposta assíncrona não saiu");
    }

    public static void Registrar(Action<string, Action> caso)
    {
        caso("web-grupos-montagem", () =>
        {
            var json = GruposDaPonte.Montar(Exemplo());
            var grupos = (JsonArray)json["grupos"]!;
            Exige(grupos.Count == 3 && (bool)grupos[0]!["dono"]! && !(bool)grupos[1]!["dono"]!, "os grupos e o papel");
            Exige((string)grupos[0]!["detalhe"]! == "2 pessoas · você é o dono" && (string)grupos[1]!["detalhe"]! == "1 pessoa · você é membro" && (string)grupos[2]!["detalhe"]! == "carregando...", "o detalhe é o da tela de sempre");
            Exige((string)grupos[1]!["nome"]! == "(sem nome)" && (string)grupos[1]!["pessoas"]![0]!["apelido"]! == "(sem apelido)", "nomes vazios");
            Exige(grupos[2]!["pessoas"] == null, "sem detalhes não há lista");
            var teteu = grupos[0]!["pessoas"]![1]!;
            Exige((string)teteu["real"]! == "Mateus" && (string)teteu["insignia"]! == "x" && (int)teteu["nivelConta"]! == 4, "apelido local, insígnia e nível");
            Exige((string)json["avatares"]!["eu"]! == "data:image/png;base64,AAAA" && (string)json["artes"]!["x"]! == "data:image/png;base64,BBBB", "as imagens vão nos mapas, uma vez");
            Exige(json["arte"] == null && (string)json["vazio"]! == GruposView.TextoVazio, "a Mumu só sem grupo, com a frase da tela de sempre");
            Exige((string)GruposDaPonte.Montar(new(false, false, null, [], "data:image/png;base64,CCCC"))["arte"]! == "data:image/png;base64,CCCC", "sem grupo a arte vai");
            var grande = GruposDaPonte.Montar(new(false, false, null, [new("g", "G", "dono", [new("a", "A", null, true, true, Avatar: "data:image/png;base64," + new string('A', 950_000))])]));
            Exige(((JsonObject)grande["avatares"]!).Count == 0, "acima do teto as imagens saem e o estado ainda vai");
        });

        caso("web-grupos-acoes", () =>
        {
            var antes = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            try
            {
                var pedidos = new List<string>();
                var estado = Exemplo();
                Task Feito(string o) { pedidos.Add(o); return Task.CompletedTask; }
                var modulo = GruposDaPonte.Criar(new FonteDosGrupos(
                    () => estado, frase => { pedidos.Add("erro:" + frase); estado = estado with { Aviso = new(frase, true, (estado.Aviso?.Seq ?? 0) + 1) }; },
                    n => Feito("criar:" + n), t => Feito("entrar:" + t), id => Feito("copiar:" + id), id => Feito("renomear:" + id),
                    id => Feito("trocar:" + id), id => Feito("sair:" + id), (id, p) => Feito($"remover:{id}:{p}")));
                var (ponte, saidas) = Com(modulo);
                string Pedir(string acao, string dados) => Resultado(ponte, saidas, "grupos." + acao, dados);
                void Ok(string acao, string dados, string esperado)
                {
                    var r = Resp(Pedir(acao, dados));
                    Exige((bool)r["ok"]! && (bool)r["dados"]!["ok"]! && pedidos[^1] == esperado, $"{acao}: {r.ToJsonString()} / {pedidos.LastOrDefault()}");
                }
                void Recusado(string acao, string dados, string codigo)
                {
                    int quantos = pedidos.Count;
                    var r = Resp(Pedir(acao, dados));
                    Exige(!(bool)r["ok"]! && (string)r["erro"]!["codigo"]! == codigo && pedidos.Count == quantos, $"{acao} deveria ser recusado ({codigo}): {r.ToJsonString()}");
                }

                Ok("criar", "{\"nome\":\"  Novo  \"}", "criar:Novo");
                Ok("entrar", "{\"convite\":\"abc\"}", "entrar:abc");
                Ok("copiar", "{\"grupo\":\"g2\"}", "copiar:g2");
                Ok("renomear", "{\"grupo\":\"g1\"}", "renomear:g1");
                Ok("trocar", "{\"grupo\":\"g1\"}", "trocar:g1");
                Ok("sair", "{\"grupo\":\"g2\"}", "sair:g2");
                Ok("remover", "{\"grupo\":\"g1\",\"pessoa\":\"p2\"}", "remover:g1:p2");

                var vazio = Resp(Pedir("criar", "{\"nome\":\"   \"}"));
                Exige((bool)vazio["ok"]! && !(bool)vazio["dados"]!["ok"]! && pedidos[^1] == "erro:" + TextosDosGrupos.SemNome, $"nome em branco vira o aviso: {vazio.ToJsonString()}");
                Resp(Pedir("entrar", "{}"));
                Exige(pedidos[^1] == "erro:" + TextosDosGrupos.SemConvite, "convite em branco vira o aviso");

                Recusado("criar", $"{{\"nome\":\"{new string('a', 41)}\"}}", "requisicao_invalida");
                Recusado("copiar", "{\"grupo\":\"nao-existe\"}", "valor_invalido");
                Recusado("renomear", "{\"grupo\":\"g2\"}", "valor_invalido"); // não sou o dono
                Recusado("trocar", "{\"grupo\":\"g3\"}", "valor_invalido"); // ainda sem detalhes: não sei se sou o dono
                Recusado("remover", "{\"grupo\":\"g1\",\"pessoa\":\"eu\"}", "valor_invalido");
                Recusado("remover", "{\"grupo\":\"g1\",\"pessoa\":\"fulano\"}", "valor_invalido");
                Recusado("remover", "{\"grupo\":\"g2\",\"pessoa\":\"p3\"}", "valor_invalido");
                estado = Exemplo(ocupado: true);
                Recusado("copiar", "{\"grupo\":\"g1\"}", "ocupado");

                ponte.NaTela = _ => false;
                estado = Exemplo();
                Recusado("copiar", "{\"grupo\":\"g1\"}", "fora_da_tela");
            }
            finally { SynchronizationContext.SetSynchronizationContext(antes); }
        });

        caso("web-menu-estado-e-escolha", () =>
        {
            int feitos = 0;
            IReadOnlyList<ItemDeMenu> itens =
            [
                new("assistir", "Assistir", () => feitos++),
                new("desligado", "Desligado", () => feitos++, Desligado: true),
                ItemDeMenu.Divisoria,
                new("acompanhar", "Continuar assistindo", Filhos: [new("acompanhar.5", "5 minutos", () => feitos++, Marcado: true)]),
                new("rotulo", "Só texto"),
            ];
            var json = MenuDaPonte.DeMenu(7, "Lia", itens);
            var lista = (JsonArray)json["itens"]!;
            Exige((int)json["seq"]! == 7 && (string)json["tipo"]! == "menu" && lista.Count == 5 && (bool)lista[2]!["separador"]! && (bool)lista[3]!["filhos"]![0]!["marcado"]!, $"o JSON do menu: {json.ToJsonString()}");
            Exige(MenuDaPonte.Achar(itens, "assistir") != null && MenuDaPonte.Achar(itens, "acompanhar.5") != null, "as folhas são achadas, também no submenu");
            foreach (var fora in new[] { "desligado", "acompanhar", "rotulo", "", "sumiu" }) Exige(MenuDaPonte.Achar(itens, fora) == null, $"\"{fora}\" não se escolhe");
            MenuDaPonte.Achar(itens, "assistir")!.Fazer!();
            Exige(feitos == 1, "a ação é a do item");
        });

        caso("web-menu-posicao", () =>
        {
            var area = new Rectangle(0, 0, 1920, 1040);
            var tamanho = new Size(250, 300);
            Exige(MenuDaPonte.Posicionar(new Rectangle(0, 100, 260, 40), tamanho, area, LadoDoMenu.Direita) == new Point(264, 100), "à direita da linha, com a folga");
            Exige(MenuDaPonte.Posicionar(new Rectangle(1800, 100, 100, 40), tamanho, area, LadoDoMenu.Direita) == new Point(1546, 100), "sem espaço, do outro lado");
            Exige(MenuDaPonte.Posicionar(new Rectangle(100, 1000, 100, 30), tamanho, area, LadoDoMenu.Abaixo) == new Point(100, 696), "sem espaço embaixo, sobe");
            Exige(MenuDaPonte.Posicionar(new Rectangle(0, 1000, 260, 40), tamanho, area, LadoDoMenu.Direita) == new Point(264, 740), "nunca passa da área de trabalho");
            Exige(MenuDaPonte.Posicionar(new Rectangle(100, 1000, 32, 32), tamanho, area, LadoDoMenu.Acima) == new Point(100, 1000 - 4 - tamanho.Height), "acima do botão da barra");
            Exige(MenuDaPonte.Posicionar(new Rectangle(100, 20, 32, 32), tamanho, area, LadoDoMenu.Acima) == new Point(100, 56), "sem espaço em cima, desce");
            Exige(MenuDaPonte.Dentro(new Point(-50, -50), new Size(3000, 2000), area) == new Point(0, 0), "maior que a tela começa no canto");
        });

        caso("web-menu-modulo", () =>
        {
            var pedidos = new List<string>();
            var modulo = MenuDaPonte.Criar(new FonteDaJanela(
                () => MenuDaPonte.Vazio(1), () => pedidos.Add("pronta"), (s, l, a) => pedidos.Add($"medido:{s}:{l}x{a}"), (s, i) => pedidos.Add($"escolher:{s}:{i}"), s => pedidos.Add($"fechar:{s}"),
                (s, c, t, anexar) => pedidos.Add($"enviar:{s}:{c}:{t}:{anexar}")));
            modulo.ConferirRota(null); // global: não é uma tela
            var (ponte, saidas) = Com(modulo);
            ponte.NaTela = _ => false; // a janela não depende de a casca estar à vista
            void Vai(string acao, string dados) => Exige((bool)Resp(Resultado(ponte, saidas, "menu." + acao, dados))["ok"]!, $"menu.{acao} vale");
            void Nao(string acao, string dados) => Exige(!(bool)Resp(Resultado(ponte, saidas, "menu." + acao, dados))["ok"]!, $"menu.{acao} {dados} deveria ser recusado");
            Vai("pronta", "{}");
            Vai("medido", "{\"seq\":2,\"largura\":240,\"altura\":180}");
            Vai("escolher", "{\"seq\":2,\"item\":\"assistir\"}");
            Vai("fechar", "{\"seq\":2}");
            Vai("enviar", "{\"seq\":3,\"categoria\":\"odio\",\"texto\":\"teste\",\"anexar\":true}");
            Exige(pedidos.SequenceEqual(["pronta", "medido:2:240x180", "escolher:2:assistir", "fechar:2", $"enviar:3:{CategoriaDenuncia.Odio}:teste:True"]), string.Join(" | ", pedidos));
            Nao("medido", "{\"seq\":2,\"largura\":0,\"altura\":180}");
            Nao("medido", "{\"seq\":2,\"largura\":99999,\"altura\":180}");
            Nao("escolher", $"{{\"seq\":2,\"item\":\"{new string('a', 65)}\"}}");
            Nao("enviar", "{\"seq\":3,\"categoria\":\"inventada\",\"anexar\":false}");
            Nao("enviar", $"{{\"seq\":3,\"categoria\":\"odio\",\"texto\":\"{new string('a', 501)}\",\"anexar\":false}}");
            Nao("enviar", "{\"seq\":3,\"categoria\":\"odio\"}");
            Exige(pedidos.Count == 5, "o recusado não chega ao app");

            var caixa = MenuDaPonte.DeDenuncia(4, "Lia", true);
            var categorias = (JsonArray)caixa["categorias"]!;
            Exige((int)caixa["textoMax"]! == 500 && categorias.Count == 5 && !(bool)categorias.First(c => (string)c!["codigo"]! == "abuso_infantil")!["imagem"]!, "Segurança de menores não anexa imagem");
        });
    }
}

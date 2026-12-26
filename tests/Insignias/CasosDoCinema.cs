using System.Text.Json.Nodes;
using Streemu.Filme;
using Streemu.Ui.Web;

// O Cinema na casca (spec 048, módulo "cinema"; Ui/Web/CinemaDaPonte.cs e Filme/CinemaMotor.cs): a conta do buraco do vídeo, o JSON que sai e o motor sem janela. Nenhum caso abre mpv, arquivo nem rede.
static class CasosDoCinema
{
    static void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }

    static JsonObject Anuncio(string de, bool stream) => new() { ["de"] = de, ["filme"] = "v1:100:abc", ["nome"] = "Filme", ["anfitriao"] = "Bruno", ["estado"] = "rolando", ["stream"] = stream };

    static FilmeLigacao Ligacao(List<JsonObject> anuncios) => new("Eu", () => null, () => anuncios.FirstOrDefault(), _ => { }, _ => Task.FromResult<string?>("sem rede no teste"),
        () => { }, _ => { }, () => null, () => 0, () => null, () => null, () => anuncios);

    public static void Registrar(Action<string, Action> caso)
    {
        caso("cinema web: o buraco em px da janela a 100, 125, 150 e 200%", () =>
        {
            var cliente = new Size(2000, 1200);
            foreach (var (fator, esperado) in new (double, Rectangle)[]
            {
                (1.0, Rectangle.FromLTRB(10, 60, 650, 420)), (1.25, Rectangle.FromLTRB(12, 75, 813, 525)),
                (1.5, Rectangle.FromLTRB(15, 90, 975, 630)), (2.0, Rectangle.FromLTRB(20, 120, 1300, 840)),
            })
                Exige(CinemaDaPonte.Converter(10, 60, 640, 360, fator, cliente) == esperado, $"{fator}: {CinemaDaPonte.Converter(10, 60, 640, 360, fator, cliente)}");
            Exige(CinemaDaPonte.Converter(-50, 10, 5000, 5000, 1, new Size(800, 600)) == Rectangle.FromLTRB(0, 10, 800, 600), "prende na área da casca");
            Exige(CinemaDaPonte.Converter(0, 0, 150, 100, 1, cliente) == null, "menor que o mínimo não vale");
            Exige(CinemaDaPonte.Converter(900, 0, 640, 360, 1, new Size(800, 600)) == null && CinemaDaPonte.Converter(0, 0, 0, 360, 1, cliente) == null, "fora da área ou zerada");
        });

        caso("cinema web: sem medida o vídeo fica no último lugar por 2 s e depois ocupa a área toda", () =>
        {
            var cliente = new Size(800, 600);
            var boa = new Rectangle(10, 60, 640, 360);
            var tudo = new Rectangle(0, 0, 800, 600);
            Exige(CinemaDaPonte.Onde(true, boa, boa, TimeSpan.Zero, cliente) == tudo, "tela cheia");
            Exige(CinemaDaPonte.Onde(false, boa, null, TimeSpan.Zero, cliente) == boa, "com medida");
            Exige(CinemaDaPonte.Onde(false, null, boa, TimeSpan.FromSeconds(1), cliente) == boa, "recarregando: fica");
            Exige(CinemaDaPonte.Onde(false, null, null, TimeSpan.FromSeconds(1), cliente) == null, "nunca houve medida: escondido até 2 s");
            Exige(CinemaDaPonte.Onde(false, null, boa, TimeSpan.FromSeconds(2.1), cliente) == tudo && CinemaDaPonte.Onde(false, null, null, TimeSpan.FromSeconds(3), cliente) == tudo, "depois de 2 s: tudo");
        });

        caso("cinema web: o JSON não leva caminho nem IP e a identidade muda com o anfitrião e a sessão", () =>
        {
            var estado = new EstadoDoCinema("sessao", @"Falhou em C:\Videos\de-fulano\clipe.mkv (203.0.113.7)", null, true, [], null,
                new("s1", "arquivo", "Filme", "Eu", true, @"lendo D:\pasta-de-fulano\clipe.mkv", [new("Lia", null, "pronto", "ok")], new(["Ep 1"], 0, true, "Eu", false), new(false, true, true, true), null, false));
            string j = CinemaDaPonte.Montar(estado).ToJsonString();
            Exige(!j.Contains("fulano") && !j.Contains("203.0.113.7") && j.Contains("clipe.mkv"), j);
            Exige(CinemaDaPonte.IdDoAnuncio(Anuncio("c-1", true)) != CinemaDaPonte.IdDoAnuncio(Anuncio("c-2", true)), "dois anfitriões, o mesmo arquivo");
            var numero = new CinemaDaPonte.NumeradorDeSessao();
            object a = new(), b = new();
            Exige(numero.Id(null) == null && numero.Id(a) == "s1" && numero.Id(a) == "s1" && numero.Id(b) == "s2", "a sessão nova tem outro id");
        });

        caso("cinema web: o motor sem janela monta a entrada e o clique duplo em assistir pede uma vez só", () =>
        {
            var anuncios = new List<JsonObject> { Anuncio("c-1", true) };
            using var motor = new CinemaMotor(Ligacao(anuncios), teste: true);
            int pedidos = 0, redesenhos = 0;
            motor.AssistirStreamPedido += _ => pedidos++;
            motor.Redesenhar += () => redesenhos++;
            motor.SelecionarCinema(anuncios[0]);
            Exige(!motor.ListaCinema && motor.Navegando && motor.Entrada is { Tipo: "entrada", Opcoes.Count: 3, AssistirHabilitado: true } && redesenhos > 0, "entrada");
            motor.AssistirSemBaixar(); motor.AssistirSemBaixar();
            Exige(pedidos == 1 && motor.Ocupado, $"pedidos {pedidos}");
            motor.StreamAbrindo = false;
            motor.Voltar();
            Exige(motor.ListaCinema && motor.Entrada == null, "voltar à lista");
            motor.Criar();
            Exige(motor.Entrada is { Tipo: "criar", PrincipalHabilitado: true }, "criar");
            motor.AVista = () => false;
            int antes = redesenhos;
            motor.Atualizar();
            Exige(redesenhos == antes && !motor.Relogio.Enabled, "fora de vista não redesenha nem gasta relógio");
        });

        caso("cinema web: com o foco no vídeo da transmissão só o Esc em tela cheia vai ao motor", () =>
        {
            Exige(CinemaDaPonte.TeclaVaiAoMotor(false, false, false) && CinemaDaPonte.TeclaVaiAoMotor(false, true, true), "no arquivo, todas");
            Exige(CinemaDaPonte.TeclaVaiAoMotor(true, true, true), "Esc em tela cheia");
            Exige(!CinemaDaPonte.TeclaVaiAoMotor(true, false, true) && !CinemaDaPonte.TeclaVaiAoMotor(true, true, false) && !CinemaDaPonte.TeclaVaiAoMotor(true, false, false), "o resto é da transmissão");
            using var motor = new CinemaMotor(Ligacao([]), teste: true);
            int pedidos = 0;
            motor.TelaCheiaPedida += () => pedidos++;
            motor.EmTelaCheia = true;
            Exige(motor.Tecla(Keys.Escape) && pedidos == 1, $"Esc pede a tela cheia uma vez ({pedidos})");
        });

        caso("cinema web: o anfitrião vai pelo nome, nunca pelo id", () =>
        {
            Exige(CinemaDaPonte.NomeDoAnfitriao("Bia", "Bruno") == "Bia" && CinemaDaPonte.NomeDoAnfitriao(null, "Bruno") == "Bruno", "sala, depois anúncio");
            Exige(CinemaDaPonte.NomeDoAnfitriao("", null) == "o anfitrião", "sem nome");
        });

        caso("cinema web: o prazo sem medida conta de quando o vídeo precisa do buraco", () =>
        {
            var t0 = new DateTime(2026, 1, 1);
            var espera = new CinemaDaPonte.EsperaDoBuraco();
            Exige(!espera.Precisar(false, false, t0), "na lista não conta");
            var sessao = t0.AddSeconds(30);
            Exige(espera.Precisar(true, false, sessao) && espera.Ha(sessao) == TimeSpan.Zero, "começa na sessão");
            Exige(!espera.Precisar(true, false, sessao.AddSeconds(1)) && espera.Ha(sessao.AddSeconds(1)) == TimeSpan.FromSeconds(1), "não recomeça");
            espera.Perdeu(sessao.AddSeconds(10));
            Exige(espera.Ha(sessao.AddSeconds(11)) == TimeSpan.FromSeconds(1), "página recarregando: conta da perda");
            espera.Precisar(false, false, sessao.AddSeconds(20));
            Exige(!espera.Precisar(true, true, sessao.AddSeconds(21)), "com medida não há o que esperar");
        });

        caso("cinema web: as imagens do estado anterior ainda valem e nulo não é guardado", () =>
        {
            var imagens = new CinemaDaPonte.ImagensDoCinema();
            void Estado(params (string Chave, Func<string?> Fazer)[] itens)
            {
                imagens.Comecar();
                foreach (var (chave, fazer) in itens) imagens.Anunciar(chave, fazer);
                imagens.Terminar();
            }
            string? capa = null;
            Estado(("capa", () => capa));
            Exige(imagens.Obter("capa") == null, "ainda sem imagem");
            capa = "data:capa";
            Exige(imagens.Obter("capa") == "data:capa", "o nulo ficou guardado");
            Estado(("foto", () => "data:foto"));
            Estado(("outra", () => "data:outra"));
            Exige(imagens.Obter("foto") == "data:foto", "chave do estado anterior");
            Estado(("outra", () => "data:outra"));
            Estado(("x", () => "data:x"));
            Estado(("x", () => "data:x"));
            Exige(imagens.Obter("outra") == "data:outra" && imagens.Obter("nunca") == null, "o mesmo estado repetido não derruba o anterior");
        });

        caso("cinema web: trocar o palco de vista mantém o mesmo HWND", () =>
        {
            using var motor = new CinemaMotor(Ligacao([]), teste: true);
            using var vista = new Panel();
            using var casca = new Panel();
            _ = vista.Handle; _ = casca.Handle;
            motor.PalcoEm(vista);
            IntPtr palco = motor.Palco.Handle, video = motor.Palco.Video.Handle;
            motor.PalcoEm(casca);
            Exige(motor.Palco.Parent == casca && motor.Palco.Handle == palco && motor.Palco.Video.Handle == video, "a ida recriou o HWND");
            motor.PalcoEm(vista);
            Exige(motor.Palco.Parent == vista && motor.Palco.Video.Handle == video, "a volta recriou o HWND");
            motor.PalcoEm(casca);
            motor.PalcoEm(vista); // como o descarte da casca: o palco sai antes
            casca.Dispose();
            Exige(!motor.Palco.IsDisposed && motor.Palco.Video.Handle == video, "descartar a casca levou o vídeo");
        });
    }
}

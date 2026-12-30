using System.Buffers.Binary;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Streemu.Net;
using Streemu.Ui;
using Streemu.Ui.Insignias;
using Streemu.Ui.Insignias.Pacotes;
using Streemu.Util;

// Testes da insígnia (spec 042, T7): leitura tolerante do vis, faixa da moldura, cor do nome por tema, bitmaps embutidos e o desenho da insígnia no fim da linha.
// Sem janela (o Control dono nunca é mostrado), rede nem estado salvo. Cada caso imprime "OK    insignias-nome" ou "FALHA insignias-nome : motivo".

// dotnet run --project tests/Insignias -- --gerar-pacote-teste <pasta>: monta o pacote de teste da Mumu brilhante (ver tests/Insignias/PacotesDeTeste.cs), não roda os casos.
if (args.Length > 0 && args[0] == "--gerar-pacote-teste") return PacotesDeTeste.Gerar(args);

int falhas = 0;
void Caso(string nome, Action f)
{
    try { f(); Console.WriteLine("OK    insignias-" + nome); }
    catch (Exception e) { falhas++; Console.WriteLine($"FALHA insignias-{nome} : {e.Message}"); }
}
void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }
VisualPublico? P(string json) => VisualPublico.Parse(JsonNode.Parse(json));
var mumu = new VisualPublico("mumu-convencida", "lilas", null, null);

Caso("parse-nulo-e-nao-objeto", () =>
{
    Exige(VisualPublico.Parse(null) == null, "nulo deveria dar nulo");
    Exige(P("5") == null && P("\"x\"") == null && P("[1,2]") == null, "número, texto e lista deveriam dar nulo");
    Exige(P("{}") == null, "{} deveria dar nulo");
});
Caso("parse-campos-ruins-nao-lancam", () =>
{
    Exige(P("{\"ins\":5}") == null, "ins numérico deveria dar nulo");
    Exige(P("{\"ins\":\"coisa-nova\"}") == null, "ins desconhecido deveria dar nulo");
    var soCor = P("{\"ins\":\"coisa-nova\",\"cor\":\"lilas\"}");
    Exige(soCor is { Insignia: null, Cor: "lilas" }, $"ins desconhecido com cor boa deveria manter só a cor, veio {soCor}");
    var corRuim = P("{\"ins\":\"mumu-convencida\",\"cor\":\"verde-neon\"}");
    Exige(corRuim is { Insignia: "mumu-convencida", Cor: null }, $"cor desconhecida deveria virar nula, veio {corRuim}");
    var nvTexto = P("{\"ins\":\"mumu-convencida\",\"nv\":\"sete\"}");
    Exige(nvTexto is { Nivel: null }, $"nv em texto deveria virar nulo, veio {nvTexto}");
    var molNeg = P("{\"ins\":\"mumu-convencida\",\"nv\":3,\"mol\":-1}");
    Exige(molNeg is { Moldura: null, Nivel: 3 }, $"mol negativo deveria virar nulo, veio {molNeg}");
    Exige(P("{\"nv\":5,\"mol\":2}") == null, "nível e moldura sem insígnia nem cor não desenham nada");
});
Caso("parse-completo", () =>
{
    var v = P("{\"ins\":\"mumu-convencida\",\"nv\":7,\"mol\":5,\"cor\":\"lilas\"}");
    Exige(v is { Insignia: "mumu-convencida", Cor: "lilas", Nivel: 7, Moldura: 5 }, $"vis completo deveria dar os quatro campos, veio {v}");
});
Caso("faixa-do-nivel", () =>
{
    Exige(VisualPublico.FaixaDoNivel(0) == null && VisualPublico.FaixaDoNivel(-1) == null, "0 e -1 não têm moldura");
    var esperados = new (int, string, int)[] { (1, "cobre", 1), (4, "cobre", 4), (5, "prata", 1), (12, "ouro", 4), (16, "ametista", 4), (17, "lendario", 1), (25, "lendario", 1) };
    foreach (var (nivel, faixa, n) in esperados)
    {
        var f = VisualPublico.FaixaDoNivel(nivel);
        Exige(f is { } x && x.Faixa == faixa && x.N == n, $"nível {nivel}: esperado ({faixa},{n}), veio {f}");
    }
});
Caso("moldura-zero-vence-nivel", () =>
{
    var semMoldura = new VisualPublico("mumu-convencida", null, 9, 0);
    Exige(semMoldura.NivelDaMoldura == 0 && semMoldura.FaixaDaMoldura == null, "mol = 0 deveria vencer nv e tirar a moldura");
    var pelaMoldura = new VisualPublico("mumu-convencida", null, 9, 2);
    Exige(pelaMoldura.NivelDaMoldura == 2 && pelaMoldura.FaixaDaMoldura is { Faixa: "cobre", N: 2 }, "mol = 2 deveria vencer nv = 9");
    var pelaNivel = new VisualPublico("mumu-convencida", null, 9, null);
    Exige(pelaNivel.NivelDaMoldura == 9 && pelaNivel.FaixaDaMoldura is { Faixa: "ouro", N: 1 }, "sem mol, vale o nv");
});
Caso("do-teste", () =>
{
    var v = VisualPublico.DoTeste("mumu-convencida,lilas,7");
    Exige(v is { Insignia: "mumu-convencida", Cor: "lilas", Nivel: 7 }, $"esperado nível 7, veio {v}");
    Exige(VisualPublico.DoTeste("") == null && VisualPublico.DoTeste(null) == null && VisualPublico.DoTeste("  ") == null, "vazio deveria dar nulo");
});
Caso("cor-do-nome", () =>
{
    var clara = CatalogoDeInsignias.CorDoNome("lilas", light: true);
    var escura = CatalogoDeInsignias.CorDoNome("lilas", light: false);
    Exige(clara != null && escura != null && clara != escura, $"lilás deveria ter variante clara e escura diferentes ({clara} / {escura})");
    Exige(CatalogoDeInsignias.CorDoNome("verde-neon", light: true) == null && CatalogoDeInsignias.CorDoNome(null, light: false) == null, "id desconhecido ou nulo deveria dar nulo");
});

// o lado do quadrado composto, calculado aqui de forma independente (conceito Gatinho: quadrado de 36 dp para arte de 28 dp, igual em todas as faixas)
int Quadrado(string? faixa, int arte) => faixa == null ? arte : (int)Math.Round(arte * 36.0 / 28.0);
// nível -> faixa da moldura: 0 sem moldura, 1 cobre, 5 prata, 9 ouro, 13 ametista, 17 lendário
var niveisPorFaixa = new (int Nivel, string? Faixa)[] { (0, null), (1, "cobre"), (5, "prata"), (9, "ouro"), (13, "ametista"), (17, "lendario") };
VisualPublico Com(int nivel) => new("mumu-convencida", "lilas", nivel == 0 ? null : nivel, nivel == 0 ? 0 : null);

Caso("imagem-arte-fixa-e-quadrado-por-faixa", () =>
{
    foreach (int arte in new[] { 28, 42, 56 })
        foreach (var (nivel, faixa) in niveisPorFaixa)
        {
            var img = CatalogoDeInsignias.Imagem(Com(nivel), arte);
            Exige(img != null, $"sem bitmap para arte {arte} px e faixa {faixa ?? "nenhuma"} (PNG embutido faltando?)");
            int q = Quadrado(faixa, arte);
            Exige(img!.Width == q && img.Height == q, $"arte {arte} px, faixa {faixa ?? "nenhuma"}: esperado quadrado {q}x{q}, veio {img.Width}x{img.Height}");
            Exige(CatalogoDeInsignias.Lado(faixa, arte) == q, $"Lado({faixa}, {arte}) deveria ser {q}");
        }
    Exige(CatalogoDeInsignias.LadoMaximo(28) == Quadrado("ouro", 28), "o slot tem a largura do maior quadrado");
    Exige(CatalogoDeInsignias.Imagem(new VisualPublico("coisa-nova", null, null, null), 28) == null, "insígnia desconhecida deveria dar nulo");
    Exige(CatalogoDeInsignias.Imagem(null, 28) == null, "sem vis deveria dar nulo");
});
Caso("arte-identica-com-e-sem-moldura", () =>
{
    // o miolo da moldura é transparente e a arte é sempre desenhada no mesmo tamanho: o centro do bitmap composto tem de ser pixel a pixel o da arte sem moldura
    const int arte = 28;
    var sem = CatalogoDeInsignias.Imagem(Com(0), arte)!;
    Exige(sem.GetPixel(arte / 2, arte / 2).A > 0, "o centro da arte sem moldura deveria ser opaco");
    foreach (var (nivel, faixa) in niveisPorFaixa.Where(n => n.Faixa != null))
    {
        var img = CatalogoDeInsignias.Imagem(Com(nivel), arte)!;
        int folga = (img.Width - arte) / 2;
        for (int dx = -arte / 4; dx <= arte / 4; dx += arte / 4)
            for (int dy = -arte / 4; dy <= arte / 4; dy += arte / 4)
            {
                var a = sem.GetPixel(arte / 2 + dx, arte / 2 + dy);
                var b = img.GetPixel(folga + arte / 2 + dx, folga + arte / 2 + dy);
                // folga de 10: o lendário tem um brilho que tinge de leve a borda do miolo (R 87 x 89, G 40 x 44); cobrir ou encolher a arte daria diferenças muito maiores
                Exige(Math.Abs(a.A - b.A) <= 2 && Math.Abs(a.R - b.R) <= 10 && Math.Abs(a.G - b.G) <= 10 && Math.Abs(a.B - b.B) <= 10,
                    $"{faixa}: o ponto ({dx},{dy}) do centro difere da arte sem moldura ({a} x {b}): a moldura cobriu ou encolheu a arte");
            }
        bool temMolduraPorFora = false;
        for (int y = 0; y < img.Height && !temMolduraPorFora; y++)
            for (int x = 0; x < folga && !temMolduraPorFora; x++) temMolduraPorFora = img.GetPixel(x, y).A > 0;
        Exige(temMolduraPorFora, $"{faixa}: a moldura deveria aparecer por fora da arte, na faixa de {folga} px das bordas");
    }
});

// um dono qualquer só para a escala (UiScale.Dp); nunca é mostrado nem tem janela criada
using var dono = new Control();
using var fonte = new Font("Segoe UI", 10f);
int arteDoDono = UiScale.Dp(dono, NomeDePessoa.ArteDp);

Caso("slot-fixo-por-insignia", () =>
{
    int esperado = Quadrado("ouro", arteDoDono);
    foreach (var (nivel, faixa) in niveisPorFaixa)
        Exige(NomeDePessoa.LarguraDoSlot(dono, Com(nivel)) == esperado, $"faixa {faixa ?? "nenhuma"}: o slot deveria ter {esperado} px, qualquer que seja a moldura");
    Exige(NomeDePessoa.LarguraDoSlot(dono, null) == 0 && NomeDePessoa.Reserva(dono, null) == 0, "sem vis não há slot");
    Exige(NomeDePessoa.LarguraDoSlot(dono, new VisualPublico(null, "lilas", null, null)) == 0, "só a cor do nome não reserva slot");
    Exige(NomeDePessoa.Reserva(dono, mumu) > NomeDePessoa.LarguraDoSlot(dono, mumu), "a reserva inclui a folga até o texto");
});
Caso("slot-segue-a-escala-do-host", () =>
{
    // telas que medem a linha e a fonte só pelo DPI (LogicalToDeviceUnits) passam segueEscala: false; barra e seletor seguem a escala do usuário (Ctrl +/-)
    double antes = UiScale.User;
    try
    {
        UiScale.User = 1;
        int base100 = NomeDePessoa.LarguraDoSlot(dono, mumu), semEscala100 = NomeDePessoa.LarguraDoSlot(dono, mumu, segueEscala: false);
        Exige(base100 == semEscala100, $"com a escala do usuário em 1 os dois slots deveriam ser iguais ({base100} x {semEscala100})");
        UiScale.User = 1.5;
        int com = NomeDePessoa.LarguraDoSlot(dono, mumu), sem = NomeDePessoa.LarguraDoSlot(dono, mumu, segueEscala: false);
        Exige(sem == base100, $"o slot sem a escala do usuário deveria continuar com {base100} px a 150%, veio {sem}");
        Exige(com > base100 * 1.3 && com < base100 * 1.7, $"o slot com a escala do usuário deveria ser ~1,5x ({base100} -> {com})");
        Exige(NomeDePessoa.Reserva(dono, mumu, segueEscala: false) < NomeDePessoa.Reserva(dono, mumu), "a reserva sem a escala do usuário deveria ser menor que a com ela a 150%");
        using var bmp = new Bitmap(200, 80);
        using var gb = Graphics.FromImage(bmp);
        var slot = new Rectangle(10, 5, sem, 70);
        var r = NomeDePessoa.DrawInsignia(gb, slot, mumu, offline: false, dono, segueEscala: false);
        Exige(!r.IsEmpty && r.Width <= sem + 1 && r.Height <= sem + 1, $"a insígnia sem a escala do usuário deveria caber no slot de {sem} px, veio {r}");
    }
    finally { UiScale.User = antes; }
});
Caso("previa-do-nome-so-aparece-com-nome-e-visual", () =>
{
    Exige(PreviaDoNome.DeveAparecer("Bia", mumu), "nome com insígnia deveria mostrar a prévia");
    Exige(PreviaDoNome.DeveAparecer("Bia", new VisualPublico(null, "lilas", null, null)), "só a cor do nome também mostra a prévia");
    Exige(PreviaDoNome.DeveAparecer("Bia", new VisualPublico(null, CatalogoDeInsignias.RosaDegrade, null, null)), "o degradê também mostra a prévia");
    Exige(!PreviaDoNome.DeveAparecer("Bia", null), "sem visual a prévia some");
    Exige(!PreviaDoNome.DeveAparecer("Bia", new VisualPublico("coisa-nova", "verde-neon", null, null)), "insígnia e cor que o app não conhece não mostram nada");
    Exige(!PreviaDoNome.DeveAparecer("", mumu) && !PreviaDoNome.DeveAparecer("   ", mumu) && !PreviaDoNome.DeveAparecer(null, mumu), "sem nome digitado a prévia some");
});
Caso("previa-do-nome-nasce-sem-erro-de-handle", () =>
{
    // O construtor de Control lê DefaultSize antes dos campos da prévia; se isso criar o handle, o OnHandleCreated roda sem o _visual e o WinForms entrega o
    // NullReferenceException a Application.ThreadException (no app, "ERRO (UI)" no log ao abrir). Sem janela: o handle de um controle sem pai não mostra nada.
    var erros = new List<Exception>();
    ThreadExceptionEventHandler anota = (_, e) => erros.Add(e.Exception);
    Application.ThreadException += anota;
    try
    {
        int chamadas = 0;
        using var previa = new PreviaDoNome(() => "Bia", () => { chamadas++; return mumu; });
        _ = previa.Handle; // garante o handle mesmo que o construtor não o tenha pedido
        Exige(erros.Count == 0, $"criar a prévia não deveria lançar, mas lançou: {string.Join(" | ", erros.Select(e => e.GetType().Name + ": " + e.Message))}");
        Exige(previa.Visible, "com nome e insígnia a prévia deveria aparecer");
        int esperado = Math.Max(NomeDePessoa.LarguraDoSlot(previa, mumu, segueEscala: false), 1) + 2;
        Exige(previa.Height > esperado, $"a altura {previa.Height} deveria acomodar a insígnia ({esperado} + margens)");
        Exige(chamadas > 0, "a prévia deveria ter lido o visual");
    }
    finally { Application.ThreadException -= anota; }
});
Caso("arte-na-mesma-coluna-em-qualquer-moldura", () =>
{
    using var bmp = new Bitmap(200, 80);
    using var g = Graphics.FromImage(bmp);
    var slot = new Rectangle(100, 5, NomeDePessoa.LarguraDoSlot(dono, mumu), 70);
    foreach (var (nivel, faixa) in niveisPorFaixa)
    {
        var r = NomeDePessoa.DrawInsignia(g, slot, Com(nivel), offline: false, dono);
        Exige(slot.Contains(r), $"faixa {faixa ?? "nenhuma"}: a insígnia {r} deveria caber no slot {slot}");
        int folga = (r.Width - arteDoDono) / 2;
        var arte = new Rectangle(r.X + folga, r.Y + folga, arteDoDono, arteDoDono);
        Exige(arte.X == slot.X + (slot.Width - arteDoDono) / 2 && arte.Y == slot.Y + (slot.Height - arteDoDono) / 2, $"faixa {faixa ?? "nenhuma"}: a arte {arte} deveria estar centrada no slot {slot}");
    }
    Exige(NomeDePessoa.DrawInsignia(g, slot, null, offline: false, dono) == Rectangle.Empty, "sem vis não há retângulo de insígnia");
});
Caso("nome-cortado-antes-do-slot", () =>
{
    using var bmp = new Bitmap(300, 70);
    using var g = Graphics.FromImage(bmp);
    g.Clear(Color.White);
    int largura = NomeDePessoa.LarguraDoSlot(dono, mumu), folga = UiScale.Dp(dono, NomeDePessoa.FolgaDp);
    var slot = new Rectangle(bmp.Width - 10 - largura, 0, largura, bmp.Height);
    var area = new Rectangle(10, 20, slot.Left - folga - 10, 30);
    NomeDePessoa.Draw(g, area, "Um nome muito mais comprido do que cabe nesta area estreita", mumu, fonte, offline: false, corPadrao: Color.Black);
    var insignia = NomeDePessoa.DrawInsignia(g, slot, mumu, offline: false, dono);
    Exige(!insignia.IsEmpty, "a insígnia sumiu em vez de o nome ser cortado");
    Exige(insignia.Left >= area.Right + folga - 1, $"a insígnia {insignia} deveria ficar depois da área do nome {area} mais a folga");
    // nenhum pixel do texto passa da área do nome: a faixa entre ela e o slot continua branca
    for (int x = area.Right; x < slot.Left; x++)
        for (int y = 0; y < bmp.Height; y++)
            Exige(bmp.GetPixel(x, y).ToArgb() == Color.White.ToArgb(), $"o nome passou da sua área: pixel ({x},{y}) = {bmp.GetPixel(x, y)}");
    bool temTexto = false;
    for (int x = area.X; x < area.Right && !temTexto; x++) for (int y = area.Y; y < area.Bottom && !temTexto; y++) temTexto = bmp.GetPixel(x, y).ToArgb() != Color.White.ToArgb();
    Exige(temTexto, "o nome deveria ter sido escrito na sua área");
});
Caso("offline-esmaece-a-insignia", () =>
{
    using var bmp = new Bitmap(200, 80);
    using var g = Graphics.FromImage(bmp);
    var slot = new Rectangle(10, 5, NomeDePessoa.LarguraDoSlot(dono, mumu), 70);
    g.Clear(Color.White);
    NomeDePessoa.DrawInsignia(g, slot, mumu, offline: false, dono);
    var vivo = bmp.GetPixel(slot.X + slot.Width / 2, slot.Y + slot.Height / 2);
    g.Clear(Color.White);
    NomeDePessoa.DrawInsignia(g, slot, mumu, offline: true, dono);
    var apagado = bmp.GetPixel(slot.X + slot.Width / 2, slot.Y + slot.Height / 2);
    Exige(apagado.R + apagado.G + apagado.B > vivo.R + vivo.G + vivo.B, $"offline deveria ficar mais claro (mais perto do fundo branco): {vivo} x {apagado}");
});
Caso("draw-sem-vis-escreve-so-o-texto", () =>
{
    using var bmp = new Bitmap(120, 40);
    using var g = Graphics.FromImage(bmp);
    g.Clear(Color.White);
    NomeDePessoa.Draw(g, new Rectangle(5, 5, 100, 30), "Bia", null, fonte, offline: false, corPadrao: Color.Black);
    bool temTexto = false;
    for (int x = 0; x < bmp.Width && !temTexto; x++) for (int y = 0; y < bmp.Height && !temTexto; y++) temTexto = bmp.GetPixel(x, y).ToArgb() != Color.White.ToArgb();
    Exige(temTexto, "o nome deveria ter sido escrito");
});

// leva 2: cor do nome no mpv, nome da insígnia para a dica e a área da dica
Caso("mpv-cn-so-com-cor-conhecida", () =>
{
    var pessoa = new Streemu.Filme.MpvUi.Pessoa("Bia", null, null);
    var sem = Streemu.Filme.MpvUi.PessoaJson(pessoa);
    Exige(!sem.ContainsKey("cn"), "sem vis não deveria ter cn (o script usa a cor do tema)");
    Exige(!Streemu.Filme.MpvUi.PessoaJson(pessoa, new VisualPublico("mumu-convencida", null, 7, null)).ContainsKey("cn"), "vis sem cor não deveria ter cn");
    var com = Streemu.Filme.MpvUi.PessoaJson(pessoa, mumu);
    var cor = CatalogoDeInsignias.CorDoNome("lilas") ?? throw new Exception("lilás deveria existir");
    string esperado = $"{cor.B:X2}{cor.G:X2}{cor.R:X2}";
    Exige(com["cn"]?.GetValue<string>() == esperado, $"cn deveria ser {esperado} (BGR), veio {com["cn"]}");
    Exige(com["n"]?.GetValue<string>() == "Bia" && com["c"] != null, "os campos de sempre deveriam continuar");
});
Caso("nome-da-insignia", () =>
{
    Exige(CatalogoDeInsignias.Nome("mumu-convencida") == "Mumu convencida", $"nome inesperado: {CatalogoDeInsignias.Nome("mumu-convencida")}");
    Exige(CatalogoDeInsignias.Nome("coisa-nova") == "" && CatalogoDeInsignias.Nome(null) == "", "id desconhecido ou nulo deveria dar nome vazio");
});
Caso("mumu-brilhante-no-catalogo", () =>
{
    Exige(CatalogoDeInsignias.Conhece("mumu-shiny") && CatalogoDeInsignias.Nome("mumu-shiny") == "Mumu brilhante", "a Mumu brilhante deveria estar no catálogo");
    Exige(CatalogoDeInsignias.Frase("mumu-shiny") == "Rara até entre as estrelas!", $"frase inesperada: {CatalogoDeInsignias.Frase("mumu-shiny")}");
    Exige(CatalogoDeInsignias.Raridade("mumu-shiny") == CatalogoDeInsignias.RaridadeDaInsignia.Unica, "a Mumu brilhante é de raridade única");
    Exige(CatalogoDeInsignias.Raridade("mumu-convencida") == CatalogoDeInsignias.RaridadeDaInsignia.Rara, "a Mumu convencida é rara desde 2026-12-02");
    Exige(CatalogoDeInsignias.Raridade("coisa-nova") == null && CatalogoDeInsignias.Raridade(null) == null, "sem insígnia, sem raridade");
    Exige(CatalogoDeInsignias.ArquivoDaArteInteira("mumu-shiny") == null, "a insígnia da Mumu brilhante não vem do site");
    var visual = new VisualPublico("mumu-shiny", null, null, null);
    foreach (int lado in new[] { 16, 28, 56 }) Exige(CatalogoDeInsignias.Imagem(visual, lado) != null, $"o rosto de {lado} px deveria existir");
    using var gdi = UiBrand.LoadArt(CatalogoDeInsignias.ArteInteiraEmbutida("mumu-shiny")!);
    Exige(gdi.Width > 0 && gdi.Width == gdi.Height, "o cartão simples usa a arte quadrada embutida");
});
Caso("insignia-lista-nome-frase-e-raridade-vem-da-fonte", () =>
{
    var original = FonteDeInsignias.Atual;
    try
    {
        FonteDeInsignias.Atual = new FonteFalsaDoCatalogo();
        Exige(CatalogoDeInsignias.Conhece("coisa-nova") && !CatalogoDeInsignias.Conhece("mumu-shiny") && !CatalogoDeInsignias.Conhece("mumu-convencida"), "só vale o que a fonte lista");
        Exige(CatalogoDeInsignias.Nome("coisa-nova") == "Coisa nova" && CatalogoDeInsignias.Frase("coisa-nova") == "Frase da coisa nova.", "nome e frase vêm da fonte");
        Exige(CatalogoDeInsignias.Nome("mumu-shiny") == "" && CatalogoDeInsignias.Raridade("mumu-shiny") == null, "o que a fonte não lista não tem nome nem raridade");
        Exige(CatalogoDeInsignias.Raridade("coisa-nova") == CatalogoDeInsignias.RaridadeDaInsignia.Rara, "a raridade vem da fonte");
        Exige(CatalogoDeInsignias.Raridade("so-cartao") == null && CatalogoDeInsignias.Insignia("so-cartao") == null, "raridade nula = sem insígnia grande");
        var dados = CatalogoDeInsignias.Insignia("coisa-nova") ?? throw new Exception("a insígnia da fonte deveria abrir");
        Exige(dados.Raridade == CatalogoDeInsignias.RaridadeDaInsignia.Rara && dados.ManifestoJson == "{\"id\":\"coisa-nova\"}", "raridade e manifesto da fonte");
        Exige(CatalogoDeInsignias.InsigniasConhecidas.SequenceEqual(new[] { "so-cartao", "coisa-nova" }), "a lista segue a ordem da fonte");
    }
    finally { FonteDeInsignias.Atual = original; }
    Exige(CatalogoDeInsignias.Conhece("mumu-shiny") && CatalogoDeInsignias.Raridade("mumu-shiny") == CatalogoDeInsignias.RaridadeDaInsignia.Unica, "a fonte embutida volta como reserva");
});
Caso("insignia-manifesto-e-camadas-embutidas", () =>
{
    var insignia = CatalogoDeInsignias.Insignia("mumu-shiny") ?? throw new Exception("a insígnia da Mumu brilhante deveria abrir");
    Exige(insignia.Id == "mumu-shiny" && insignia.Raridade == CatalogoDeInsignias.RaridadeDaInsignia.Unica, "id e raridade da insígnia");
    var m = JsonNode.Parse(insignia.ManifestoJson)!.AsObject();
    Exige(m["id"]?.GetValue<string>() == "mumu-shiny" && m["raridade"]?.GetValue<string>() == "única", "o manifesto diz a mesma raridade do catálogo (com acento)");
    var arquivos = m["camadas"]!.AsArray().Select(c => c!["arquivo"]!.GetValue<string>()).Append(m["insignia"]!.GetValue<string>()).Append(m["mascaras"]!["foil"]!.GetValue<string>());
    foreach (var arquivo in arquivos) Exige(InsigniasEmbutidas.LerRecurso($"mumu-shiny/{arquivo}") is { Length: > 0 }, $"a camada {arquivo} deveria estar dentro do exe");
    // a única tem foil próprio por textura (spec 042, 14.2): a imagem que o manifesto cita também vai dentro do exe
    Exige(m["foil"]?["tipo"]?.GetValue<string>() == "textura", "a Mumu brilhante tem foil de textura");
    var texturaDoFoil = m["foil"]!["arquivo"]!.GetValue<string>();
    Exige(InsigniasEmbutidas.LerRecurso($"mumu-shiny/{texturaDoFoil}") is { Length: > 0 }, $"a textura do foil {texturaDoFoil} deveria estar dentro do exe");
    foreach (var arquivo in new[] { "pagina.html", "pagina.js", "pagina.css", "motor-insignia.js", "motor-insignia.css", "motor-costura.js", "motor-costura.css" }) Exige(InsigniasEmbutidas.LerRecurso($"motor/{arquivo}") is { Length: > 0 }, $"motor/{arquivo} deveria estar dentro do exe");
    var conv = CatalogoDeInsignias.Insignia("mumu-convencida") ?? throw new Exception("a carta da Mumu convencida deveria abrir");
    var mc = JsonNode.Parse(conv.ManifestoJson)!.AsObject();
    Exige(conv.Raridade == CatalogoDeInsignias.RaridadeDaInsignia.Rara && mc["id"]?.GetValue<string>() == "mumu-convencida" && mc["raridade"]?.GetValue<string>() == "rara", "a Mumu convencida: carta rara, manifesto igual ao catálogo");
    foreach (var arquivo in mc["camadas"]!.AsArray().Select(c => c!["arquivo"]!.GetValue<string>()).Append(mc["insignia"]!.GetValue<string>()))
        Exige(InsigniasEmbutidas.LerRecurso($"mumu-convencida/{arquivo}") is { Length: > 0 }, $"a camada {arquivo} da Mumu convencida deveria estar dentro do exe");
    Exige(CatalogoDeInsignias.ArquivoDaArteInteira("mumu-convencida") == "mumu-convencida-2.png", "a arte nova da Mumu convencida é arquivo novo no site");
    Exige(CatalogoDeInsignias.Insignia(null) == null && CatalogoDeInsignias.Insignia("coisa-nova") == null, "sem insígnia, nulo");
});
Caso("insignia-pagina-entregue-com-endereco-completo", () =>
{
    // a página sai por NavigateToString (sem endereço próprio): cada link e script relativo vira o endereço de mentira, e a política de conteúdo cita o mesmo endereço no lugar de 'self'
    var html = InsigniaInterativa.PaginaComEndereco();
    const string origem = "https://insignia.streemu.invalid";
    foreach (var arquivo in new[] { "motor-insignia.css", "pagina.css", "motor-insignia.js", "motor-costura.js", "pagina.js" })
        Exige(html.Contains($"=\"{origem}/motor/{arquivo}\""), $"{arquivo} deveria sair com o endereço completo");
    Exige(!html.Contains("'self'"), "a política de conteúdo não pode mais citar 'self' (a página não tem origem própria)");
    Exige(html.Contains($"script-src {origem};") && html.Contains($"img-src {origem} data:"), "a política de conteúdo deveria liberar só o endereço de mentira");
    Exige(html.Contains("connect-src 'none'") && html.Contains("default-src 'none'"), "a política de conteúdo continua sem rede");
});
Caso("insignia-recurso-recusa-caminho-ruim", () =>
{
    foreach (var ruim in new[] { "", "../x", "mumu-shiny/../motor/pagina.js", "/motor/pagina.js", "C:/x", "Motor/pagina.js", "motor//pagina.js", "motor\\pagina.js", "motor/nao-existe.js", new string('a', 200) })
        Exige(InsigniasEmbutidas.LerRecurso(ruim) == null, $"o caminho \"{ruim}\" deveria ser recusado");
    Exige(InsigniasEmbutidas.TipoDe("a/b.webp") == "image/webp" && InsigniasEmbutidas.TipoDe("a.js").StartsWith("text/javascript") && InsigniasEmbutidas.TipoDe("a.xyz") == "application/octet-stream", "tipos de conteúdo");
});
CasosDaWeb.Registrar(Caso); // Ui/Web/ (spec 048, F1): ambiente único, servidor de recursos e política de suspensão
CasosDaPonte.Registrar(Caso); // Ui/Web/Ponte.cs (spec 048, F3): a ponte da página com o app e o pacote da interface web embutido no exe
CasosDoInicio.Registrar(Caso); // Ui/Web/InicioDaPonte.cs: o módulo da Início (estado e ações)
CasosDosArquivos.Registrar(Caso); // Ui/Web/ArquivosDaPonte.cs (spec 048, fatia E): a tela Arquivos na casca
CasosDoTransmitirWeb.Registrar(Caso); // Ui/Web/TransmitirDaPonte.cs: o JSON, o rascunho e as fontes da tela Transmitir
CasosDeGruposEMenus.Registrar(Caso); // Ui/Web/GruposDaPonte.cs e MenuDaPonte.cs (spec 048)
CasosDoCinema.Registrar(Caso); // Ui/Web/CinemaDaPonte.cs e Filme/CinemaMotor.cs (spec 048)
CasosDoPalco.Registrar(Caso); // Ui/Web/PalcoDaPonte.cs: o palco das lives (CONTRATO 3.22)
CasosDosEmotes.Registrar(Caso); // Ui/Reacoes: os emotes da Mumu no cartão e a lista igual à da página (spec 041, 4.1)
CasosDoIsolamento.Registrar(Caso); // interface só web: regras puras e a trava de janela WinForms nova (spec 048)
CasosDoWebView2.Registrar(Caso); // instalar o WebView2 sem sair do app (spec 053, 4.10), tudo simulado
CasosDoWebView2.RegistrarAFalta(Caso); // confirmar a falta antes de abrir o cartão sozinho, e os tetos de espera
Caso("dica-acha-so-dentro-da-area", () =>
{
    using var dica = new DicaDeInsignia();
    dica.Registrar("a", new Rectangle(10, 10, 30, 30), mumu);
    Exige(dica.NomeEm("a", new Point(20, 20)) == "Mumu convencida", "dentro da área deveria dar o nome da insígnia");
    Exige(dica.NomeEm("a", new Point(50, 20)) == null, "fora da área não deveria dar nome");
    Exige(dica.NomeEm("b", new Point(20, 20)) == null && dica.NomeEm(null, new Point(20, 20)) == null, "outra pessoa ou ninguém não deveria dar nome");
    dica.Registrar("a", Rectangle.Empty, mumu);
    Exige(dica.NomeEm("a", new Point(20, 20)) == null, "área vazia deveria esquecer a pessoa");
    dica.Registrar("c", new Rectangle(0, 0, 30, 30), new VisualPublico(null, "lilas", null, null));
    Exige(dica.NomeEm("c", new Point(5, 5)) == null, "só a cor, sem insígnia, não tem dica");
    dica.Registrar("a", new Rectangle(10, 10, 30, 30), mumu);
    dica.Esquecer();
    Exige(dica.NomeEm("a", new Point(20, 20)) == null, "Esquecer deveria limpar tudo");
});
Caso("roster-entry-carrega-o-visual", () =>
{
    var a = new RosterEntry("Bia", false, false, null, "u1", mumu);
    var b = new RosterEntry("Bia", false, false, null, "u1");
    Exige(a.Visual == mumu && b.Visual == null, "o visual deveria ir junto e ficar nulo por padrão");
    Exige(!a.Equals(b), "com e sem vis são entradas diferentes (a lista precisa repintar)");
});

// leva 3: cores do nome em degradê (esquerda para a direita), com contraste WCAG mínimo em todo o degradê
double Lum(Color c) { static double Lin(int v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); } return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B); }
double Contraste(Color a, Color b) { double x = Lum(a), y = Lum(b); if (x < y) (x, y) = (y, x); return (x + 0.05) / (y + 0.05); }
Color Sobre(Color frente, Color fundo) => Color.FromArgb((int)Math.Round((frente.R * frente.A + fundo.R * (255 - frente.A)) / 255.0), (int)Math.Round((frente.G * frente.A + fundo.G * (255 - frente.A)) / 255.0), (int)Math.Round((frente.B * frente.A + fundo.B * (255 - frente.A)) / 255.0));
Color Entre(Color a, Color b, double t) => Color.FromArgb((int)Math.Round(a.R + (b.R - a.R) * t), (int)Math.Round(a.G + (b.G - a.G) * t), (int)Math.Round(a.B + (b.B - a.B) * t));
// os fundos onde o nome aparece: os de sempre (4,5:1) e os de linha em destaque (3:1); o palco do vídeo é preto nos dois temas e usa a variante escura
(Color Cor, string Nome)[] FundosDeSempre(ThemePalette p, bool palco) => palco ? [(Color.Black, "palco")] : [(p.Surface, "Surface"), (p.SurfaceRaised, "SurfaceRaised"), (p.SurfaceInput, "SurfaceInput"), (p.Backdrop, "Backdrop")];
(Color Cor, string Nome)[] FundosDeDestaque(ThemePalette p) =>
    [(p.CardSelected, "CardSelected"), (p.NeutralHover, "NeutralHover"), (Sobre(p.OptionSelection, p.SurfaceRaised), "OptionSelection"), (Sobre(p.Selection, p.Surface), "Selection"), (Sobre(p.SelectionSoft, p.Surface), "SelectionSoft")];
double PiorContraste(Color esq, Color dir, (Color Cor, string Nome)[] fundos, out string onde)
{
    double pior = 99; onde = "";
    foreach (var (fundo, nome) in fundos)
        for (int i = 0; i <= 10; i++) { double c = Contraste(Entre(esq, dir, i / 10.0), fundo); if (c < pior) { pior = c; onde = nome; } }
    return pior;
}
// cromo (preto-branco): degradê vertical de 5 paradas (céu até 0,50, corte seco, faixa escura de 0,51 a 1), medido pela regra única do catálogo (Ponto) em 1001 alturas, nas duas
// cores (`preto-branco` = cromo líquido e `cromo-gelo`) e nos dois temas. Sem contorno: o que separa a letra do fundo é só o preenchimento. A regra é por trecho da altura (exceções documentadas no catálogo):
// escuro: 4,5:1 em tudo, menos o começo da faixa escura (0,50 a 0,58), que fica perto de 3,7:1 e só pede 3,5; claro: o céu (0 a 0,50) é cinza médio e só pede 3:1 nas pontas
// contra os fundos de sempre, e a faixa escura de baixo (o corpo das letras) mantém 4,5:1. Os pisos dos fundos de destaque são os valores medidos, arredondados para baixo.
var amostrasDoCromo = Enumerable.Range(0, 1001).Select(i => i / 1000f).ToArray();
void ExigeCromo(string id, string onde, (Color Cor, string Nome)[] fundos, bool claro, params (float De, float Ate, double Piso)[] regras)
{
    foreach (var r in regras)
    {
        double pior = 99; string ondePior = "";
        foreach (float t in amostrasDoCromo.Where(t => t >= r.De && t <= r.Ate))
        {
            var p = CatalogoDeInsignias.Ponto(id, t, claro) ?? throw new Exception($"{id}: o cromo deveria ter ponto em t = {t}");
            foreach (var (fundo, nome) in fundos) { double v = Contraste(p, fundo); if (v < pior) { pior = v; ondePior = $"{nome}, t={t:0.00}"; } }
        }
        Console.WriteLine($"      contraste {id,-14} {onde,-17} {r.De:0.00}-{r.Ate:0.00}: {pior:0.00} ({ondePior}), piso {r.Piso}");
        Exige(pior >= r.Piso, $"{id} {onde}: {pior:0.00} em {ondePior} no trecho {r.De:0.00}-{r.Ate:0.00} (piso {r.Piso})");
    }
}
float Horizonte = CatalogoDeInsignias.HorizonteDoCromo;
void ExigeCromoNosFundos(string id, ThemePalette paleta, bool claro, string tema)
{
    if (claro)
    {
        ExigeCromo(id, $"{tema} de sempre", FundosDeSempre(paleta, palco: false), claro, (0f, Horizonte + 0.01f, 3.0), (Horizonte + 0.011f, 1f, 4.5));
        ExigeCromo(id, $"{tema} destaque", FundosDeDestaque(paleta), claro, (0f, Horizonte + 0.01f, 2.4), (Horizonte + 0.011f, 1f, 3.0));
    }
    else
    {
        ExigeCromo(id, $"{tema} de sempre", FundosDeSempre(paleta, palco: false), claro, (0f, Horizonte, 4.5), (Horizonte + 0.001f, 0.58f, 3.5), (0.581f, 1f, 4.5));
        ExigeCromo(id, $"{tema} destaque", FundosDeDestaque(paleta), claro, (0f, Horizonte, 3.0), (Horizonte + 0.001f, 0.70f, 1.8), (0.701f, 1f, 3.0));
    }
}
Caso("degrade-contraste-minimo-por-id-e-tema", () =>
{
    foreach (var id in CatalogoDeInsignias.CoresConhecidas)
        foreach (var claro in new[] { true, false })
        {
            var paleta = claro ? ThemePalette.Light : ThemePalette.Dark;
            string tema = claro ? "claro" : "escuro";
            if (CatalogoDeInsignias.EhCromo(id))
            {
                ExigeCromoNosFundos(id, paleta, claro, tema);
                continue;
            }
            Color esq = CatalogoDeInsignias.Degrade(id, claro)?.Esquerda ?? CatalogoDeInsignias.CorDoNome(id, claro)!.Value, dir = CatalogoDeInsignias.Degrade(id, claro)?.Direita ?? esq;
            double sempre = PiorContraste(esq, dir, FundosDeSempre(paleta, palco: false), out var ondeS), destaque = PiorContraste(esq, dir, FundosDeDestaque(paleta), out var ondeD);
            Console.WriteLine($"      contraste {id,-16} {(claro ? "claro " : "escuro")} fundos de sempre {sempre:0.00} ({ondeS}), destaque {destaque:0.00} ({ondeD})");
            Exige(sempre >= 4.5, $"{id} no tema {tema}: {sempre:0.00} em {ondeS} (alvo 4,5)");
            Exige(destaque >= 3.0, $"{id} no tema {tema}: {destaque:0.00} em {ondeD} (mínimo 3)");
        }
    // o palco (legenda do vídeo) é preto nos dois temas e forçado para a variante escura
    foreach (var id in CatalogoDeInsignias.CoresConhecidas)
    {
        if (CatalogoDeInsignias.EhCromo(id))
        {
            ExigeCromo(id, "palco", FundosDeSempre(ThemePalette.Dark, palco: true), false, (0f, 1f, 4.5));
            continue;
        }
        Color esq = CatalogoDeInsignias.Degrade(id, false)?.Esquerda ?? CatalogoDeInsignias.CorDoNome(id, false)!.Value, dir = CatalogoDeInsignias.Degrade(id, false)?.Direita ?? esq;
        double p = PiorContraste(esq, dir, FundosDeSempre(ThemePalette.Dark, palco: true), out _);
        Exige(p >= 4.5, $"{id} no palco: {p:0.00} (alvo 4,5)");
    }
});
// o brilho do pixel de tinta mais forte de cada linha (o mais longe do fundo): imune ao antialias das bordas, que mistura a cor da letra com o fundo
double BrilhoDaLinha(Bitmap bmp, int y, Color fundo)
{
    double melhor = 0, brilho = Lum(fundo);
    for (int x = 0; x < bmp.Width; x++)
    {
        var c = bmp.GetPixel(x, y);
        double d = Math.Abs(Lum(c) - Lum(fundo));
        if (d > melhor) { melhor = d; brilho = Lum(c); }
    }
    return brilho;
}
Caso("cromo-vertical-sem-contorno", () =>
{
    Exige(CatalogoDeInsignias.EhCromo("preto-branco") && CatalogoDeInsignias.EhCromo("cromo-gelo") && !CatalogoDeInsignias.EhCromo("roxo-degrade") && !CatalogoDeInsignias.EhCromo("lilas") && !CatalogoDeInsignias.EhCromo(null), "só o preto-branco e o cromo-gelo são cromo");
    Exige(CatalogoDeInsignias.Ponto("roxo-degrade", 0.3f, true) != null && CatalogoDeInsignias.Ponto("lilas", 0.3f, true) == null && CatalogoDeInsignias.ParadasDoCromo("roxo-degrade", true) == null, "degradê horizontal não é cromo; cor sólida não tem ponto");
    foreach (var cromo in new[] { "preto-branco", "cromo-gelo" })
    foreach (bool claro in new[] { true, false })
        {
            string onde = $"{cromo}, {(claro ? "claro" : "escuro")}";
            var p = CatalogoDeInsignias.ParadasDoCromo(cromo, claro) ?? throw new Exception($"{onde}: sem paradas");
            Exige(p.Count == 5 && p[0].Posicao == 0f && p[^1].Posicao == 1f, $"{onde}: o cromo tem 5 paradas, do topo (0) à base (1)");
            for (int i = 1; i < p.Count; i++) Exige(p[i].Posicao > p[i - 1].Posicao, $"{onde}: as posições deveriam crescer ({p[i - 1].Posicao} -> {p[i].Posicao})");
            int h = p.Select((x, i) => (x, i)).OrderBy(q => Lum(q.x.Cor)).First().i;
            Exige(p[1].Posicao == CatalogoDeInsignias.HorizonteDoCromo && p[2].Posicao > p[1].Posicao && p[2].Posicao - p[1].Posicao <= 0.011f && h == 2, $"{onde}: a faixa escura deveria começar logo depois do horizonte (em {CatalogoDeInsignias.HorizonteDoCromo}), um corte seco; a parada mais escura veio em {p[h].Posicao}");
            Exige(Contraste(p[1].Cor, p[2].Cor) >= 2.5, $"{onde}: o corte do horizonte deveria ser visível ({Contraste(p[1].Cor, p[2].Cor):0.00}:1 entre o céu e a faixa escura)");
            foreach (var q in p) Exige(CatalogoDeInsignias.Ponto(cromo, q.Posicao, claro)!.Value.ToArgb() == q.Cor.ToArgb(), $"{onde}: o Ponto em {q.Posicao} deveria ser a parada ({q.Cor})");
            // linear entre duas paradas: o meio do trecho é a média das duas cores
            var meio = CatalogoDeInsignias.Ponto(cromo, (p[2].Posicao + p[3].Posicao) / 2, claro)!.Value;
            var media = Entre(p[2].Cor, p[3].Cor, 0.5);
            Exige(Math.Abs(meio.R - media.R) <= 1 && Math.Abs(meio.G - media.G) <= 1 && Math.Abs(meio.B - media.B) <= 1, $"{onde}: entre duas paradas o cromo deveria ser linear ({meio} x {media})");
            // o mpv não tem o efeito de metal, então não vale a exceção do céu claro: terra no claro, céu no escuro, e 4,5:1 contra o painel do tema (MpvUi.Tema usa SurfaceRaised)
            var paletaMpv = claro ? ThemePalette.Light : ThemePalette.Dark;
            Exige(CatalogoDeInsignias.CorDoNome(cromo, claro) is { } s && s.ToArgb() == p[claro ? 3 : 1].Cor.ToArgb(), $"{onde}: a sólida do mpv deveria ser a terra no claro e o céu no escuro");
            Exige(Contraste(CatalogoDeInsignias.CorDoNome(cromo, claro)!.Value, paletaMpv.SurfaceRaised) >= 4.5, $"{onde}: a sólida do mpv deveria ter 4,5:1 no painel ({Contraste(CatalogoDeInsignias.CorDoNome(cromo, claro)!.Value, paletaMpv.SurfaceRaised):0.00})");
        }
    // pintado (as duas cores): no escuro sobre preto e no claro sobre branco, o nome tem uma faixa escura do meio (o horizonte) e fica mais claro em cima,
    // sem variar da esquerda para a direita (o degradê é só vertical)
    // o gelo é mais azulado que o líquido (mesmo desenho, outro tom)
    foreach (bool claro in new[] { true, false })
        Exige(CatalogoDeInsignias.Ponto("cromo-gelo", 0.75f, claro)!.Value is var gc && CatalogoDeInsignias.Ponto("preto-branco", 0.75f, claro)!.Value is var lc && (gc.B - gc.R) > (lc.B - lc.R) + 10, $"{(claro ? "claro" : "escuro")}: o cromo gelo deveria ser mais azul que o líquido");
    foreach (var cromo in new[] { "preto-branco", "cromo-gelo" })
    foreach (bool claro in new[] { true, false })
    {
        string tema = $"{cromo}, {(claro ? "claro" : "escuro")}";
        var bg = claro ? Color.White : Color.Black;
        using var bmp = PintarNoCinza(new VisualPublico(null, cromo, null, null), claro, fundo: bg);
        int y0 = bmp.Height, y1 = -1;
        for (int y = 0; y < bmp.Height; y++) for (int x = 0; x < bmp.Width; x++) { var c = bmp.GetPixel(x, y); if (Math.Abs(c.R - bg.R) + Math.Abs(c.G - bg.G) + Math.Abs(c.B - bg.B) > 200) { y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); break; } }
        Exige(y1 > y0 + 20, $"{tema}: o nome deveria ter tinta");
        var (tinta, vermelho, _) = Contar(bmp, null);
        Exige(tinta > 0 && vermelho == 0, $"{tema}: o nome deveria sair no cromo, não na cor padrão");
        var brilhos = Enumerable.Range(y0, y1 - y0 + 1).Select(y => (y, b: BrilhoDaLinha(bmp, y, bg))).ToArray();
        var horizonte = brilhos.OrderBy(q => q.b).First(); // a linha de menor brilho (o horizonte é a faixa mais escura) nos dois temas
        double posicao = (horizonte.y - y0) / (double)(y1 - y0);
        Exige(posicao > 0.25 && posicao < 0.8, $"{tema}: a faixa escura deveria ficar no meio das letras (em {posicao:0.00} da altura da tinta)");
        double topo = brilhos.Where(q => q.y < y0 + (y1 - y0) * 0.1).Average(q => q.b);
        Exige(topo > horizonte.b + (claro ? 0.02 : 0.15), $"{tema}: o topo deveria ser mais claro que o horizonte (brilho {topo:0.000} x {horizonte.b:0.000})");
        // sem variação horizontal: a mesma linha do horizonte tem o mesmo brilho no começo e no fim do nome
        int tx0 = bmp.Width, tx1 = -1;
        for (int y = y0; y <= y1; y++) for (int x = 0; x < bmp.Width; x++) { var c = bmp.GetPixel(x, y); if (Math.Abs(c.R - bg.R) + Math.Abs(c.G - bg.G) + Math.Abs(c.B - bg.B) > 200) { tx0 = Math.Min(tx0, x); tx1 = Math.Max(tx1, x); } }
        double Faixa(int de, int ate) { double m = 0, bgl = Lum(bg), b = bgl; for (int x = de; x < ate; x++) { double d = Math.Abs(Lum(bmp.GetPixel(x, horizonte.y)) - bgl); if (d > m) { m = d; b = Lum(bmp.GetPixel(x, horizonte.y)); } } return b; }
        int terco = (tx1 - tx0) / 3;
        double esq = Faixa(tx0, tx0 + terco), dir = Faixa(tx1 - terco, tx1 + 1);
        Exige(Math.Abs(esq - dir) < 0.12, $"{tema}: na linha do horizonte as pontas deveriam ter o mesmo brilho ({esq:0.000} x {dir:0.000})");
    }
});
Caso("degrade-ids-e-cor-solida-para-o-mpv", () =>
{
    foreach (var id in new[] { "roxo-degrade", "rosa-degrade", "dourado-degrade", "preto-branco", "cromo-gelo" })
    {
        Exige(CatalogoDeInsignias.ConheceCor(id), $"{id} deveria ser conhecida");
        var d = CatalogoDeInsignias.Degrade(id, true);
        Exige(d != null && d.Value.Esquerda != d.Value.Direita, $"{id} deveria ter duas paradas diferentes");
        // a sólida do mpv é a parada da esquerda; no cromo (vertical) é o céu no escuro e a terra no claro (4,5:1 no painel)
        Color Solida(bool claro) => CatalogoDeInsignias.ParadasDoCromo(id, claro) is { } p ? p[claro ? 3 : 1].Cor :CatalogoDeInsignias.Degrade(id, claro)!.Value.Esquerda;
        Exige(CatalogoDeInsignias.CorDoNome(id, true) == Solida(true) && CatalogoDeInsignias.CorDoNome(id, false) == Solida(false), $"{id}: a cor sólida (mpv) deveria ser a parada esperada de cada tema");
        Exige(P($"{{\"ins\":\"mumu-convencida\",\"cor\":\"{id}\"}}") is { Cor: var c } && c == id, $"{id} deveria passar pelo Parse");
        var cn = Streemu.Filme.MpvUi.PessoaJson(new Streemu.Filme.MpvUi.Pessoa("Bia", null, null), new VisualPublico(null, id, null, null));
        Exige(cn.ContainsKey("cn"), $"{id} deveria mandar cn ao mpv");
    }
    Exige(CatalogoDeInsignias.Degrade("lilas", true) == null, "o lilás continua sólido");
    Exige(VisualPublico.DoTeste("mumu-convencida,rosa-degrade,5") is { Cor: "rosa-degrade", Nivel: 5 }, "STREEMU_TEST_INSIGNIA deveria aceitar os ids novos");
});

// o degradê não muda a geometria: o texto cai no mesmo lugar e com o mesmo corte que o sólido (o TextRenderer decide os dois)
Rectangle Tinta(Bitmap bmp)
{
    int x0 = bmp.Width, y0 = bmp.Height, x1 = -1, y1 = -1;
    for (int y = 0; y < bmp.Height; y++)
        for (int x = 0; x < bmp.Width; x++)
        {
            var c = bmp.GetPixel(x, y);
            if (255 * 3 - (c.R + c.G + c.B) < 150) continue; // só o que é texto de verdade, não o chuvisco do antialias
            if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y;
        }
    return x1 < 0 ? Rectangle.Empty : Rectangle.FromLTRB(x0, y0, x1 + 1, y1 + 1);
}
Bitmap Pintar(string nome, int largura, VisualPublico? vis, bool offline = false)
{
    var bmp = new Bitmap(largura, 40);
    using var g = Graphics.FromImage(bmp);
    g.Clear(Color.White);
    NomeDePessoa.Draw(g, new Rectangle(4, 2, largura - 8, 36), nome, vis, fonte, offline, corPadrao: Color.Black, flags: NomeDePessoa.Padrao | TextFormatFlags.VerticalCenter, fundo: Color.White, temaClaro: true);
    return bmp;
}
Caso("degrade-mesma-geometria-do-solido", () =>
{
    foreach (var id in new[] { "roxo-degrade", "preto-branco", "cromo-gelo" })
        foreach (var (nome, largura) in new[] { ("Amigo 3", 200), ("NomeMuitoLongoDeTesteParaCortarNaLinha", 140) })
        {
            var degrade = new VisualPublico(null, id, null, null);
            const int fh = 0;
            using var s = Pintar(nome, largura, null);
            using var d = Pintar(nome, largura, degrade);
            Rectangle a = Tinta(s), b = Tinta(d);
            Exige(!a.IsEmpty && !b.IsEmpty, "os dois deveriam ter texto");
            Exige(Math.Abs(a.Left - b.Left) <= 2 + fh && Math.Abs(a.Right - b.Right) <= 2 + fh && Math.Abs(a.Top - b.Top) <= 1 + fh && Math.Abs(a.Bottom - b.Bottom) <= 1 + fh,
                $"{id}, '{nome}': o degradê deveria ocupar o mesmo lugar do sólido, com até {2 + fh} px de folga na horizontal e {1 + fh} na vertical ({a} x {b})");
            Exige(b.Right <= largura - 4 + fh, $"{id}, '{nome}': o degradê não pode passar da área mais o contorno ({b})");
        }
});
Caso("degrade-varia-da-esquerda-para-a-direita", () =>
{
    // no tema claro o roxo vai de um azul-violeta (R baixo, esquerda) a um magenta (R alto, direita): o vermelho do traço cresce da esquerda para a direita
    using var d = Pintar("Amigo mais um nome", 260, new VisualPublico(null, "roxo-degrade", null, null));
    var tinta = Tinta(d);
    int Mais(int de, int ate) { int menor = 255; for (int x = de; x < ate; x++) for (int y = tinta.Top; y < tinta.Bottom; y++) menor = Math.Min(menor, d.GetPixel(x, y).R); return menor; }
    int terco = tinta.Width / 3;
    int esq = Mais(tinta.Left, tinta.Left + terco), dir = Mais(tinta.Right - terco, tinta.Right);
    Exige(dir > esq + 25, $"a ponta direita deveria ter bem mais vermelho que a esquerda (menor R: {esq} x {dir})");
    var esperadoEsq = CatalogoDeInsignias.Degrade("roxo-degrade", true)!.Value.Esquerda.R; var esperadoDir = CatalogoDeInsignias.Degrade("roxo-degrade", true)!.Value.Direita.R;
    Exige(esq <= esperadoEsq + 40 && dir >= esperadoDir - 40 && dir <= esperadoDir + 40, $"as pontas deveriam ficar perto das paradas ({esq} ~ {esperadoEsq}; {dir} ~ {esperadoDir})");
});
Caso("degrade-offline-esmaece", () =>
{
    int Soma(Bitmap b) { long t = 0; for (int x = 0; x < b.Width; x++) for (int y = 0; y < b.Height; y++) { var c = b.GetPixel(x, y); t += 765 - (c.R + c.G + c.B); } return (int)(t / 1000); }
    foreach (var id in new[] { "rosa-degrade", "preto-branco", "cromo-gelo" })
    {
        var v = new VisualPublico(null, id, null, null);
        using var vivo = Pintar("Amigo 3", 200, v);
        using var apagado = Pintar("Amigo 3", 200, v, offline: true);
        Exige(Soma(apagado) < Soma(vivo) * 0.8, $"{id}: offline deveria ter bem menos tinta que online ({Soma(apagado)} x {Soma(vivo)})");
    }
});

// leva 4: independência entre insígnia e cor, escalas, offline, variante do tema e o aceite 1 (estado local nunca vira insígnia)
// fundo cinza médio e corPadrao vermelho: nenhuma cor do catálogo (nem a variante clara nem a escura) se confunde com elas, e o texto aparece nos dois temas
Bitmap PintarNoCinza(VisualPublico? vis, bool? temaClaro, bool offline = false, Color? fundo = null)
{
    var bg = fundo ?? Color.FromArgb(128, 128, 128);
    using var grande = new Font("Segoe UI", 28f, FontStyle.Bold);
    var bmp = new Bitmap(360, 80);
    using var g = Graphics.FromImage(bmp);
    g.Clear(bg);
    NomeDePessoa.Draw(g, new Rectangle(4, 4, 352, 72), "MMMM", vis, grande, offline, corPadrao: Color.Red, flags: NomeDePessoa.Padrao | TextFormatFlags.VerticalCenter, fundo: bg, temaClaro: temaClaro);
    return bmp;
}
// (tinta, quantos pixels de tinta são o vermelho da corPadrao, quantos são a cor esperada)
(int Tinta, int Vermelho, int Esperada) Contar(Bitmap bmp, Color? esperada, Color? fundo = null)
{
    var bg = fundo ?? Color.FromArgb(128, 128, 128);
    int tinta = 0, vermelho = 0, esp = 0;
    bool Perto(Color a, Color b) => Math.Abs(a.R - b.R) <= 12 && Math.Abs(a.G - b.G) <= 12 && Math.Abs(a.B - b.B) <= 12;
    for (int y = 0; y < bmp.Height; y++)
        for (int x = 0; x < bmp.Width; x++)
        {
            var c = bmp.GetPixel(x, y);
            if (Math.Abs(c.R - bg.R) + Math.Abs(c.G - bg.G) + Math.Abs(c.B - bg.B) < 100) continue;
            tinta++;
            if (Perto(c, Color.Red)) vermelho++;
            if (esperada is { } e && Perto(c, e)) esp++;
        }
    return (tinta, vermelho, esp);
}
// por dentro das letras grandes o pixel é a cor pura (as franjas do ClearType são só a borda): se mais de 1/3 da tinta é a cor, o nome saiu nela
bool SaiuNa(Bitmap bmp, Color cor) { var (t, _, e) = Contar(bmp, cor); return t > 0 && e * 3 > t; }
bool SaiuNoPadrao(Bitmap bmp) { var (t, v, _) = Contar(bmp, null); return t > 0 && v * 3 > t; }

Caso("quatro-combinacoes-de-insignia-e-cor", () =>
{
    // insígnia e cor são independentes: (a) nada, (b) só insígnia, (c) só cor, (d) as duas
    var combos = new (string Nome, VisualPublico? Vis, bool Slot, bool Cor)[]
    {
        ("sem vis", null, false, false),
        ("só insígnia", new VisualPublico("mumu-convencida", null, null, null), true, false),
        ("só cor", new VisualPublico(null, "lilas", null, null), false, true),
        ("insígnia e cor", new VisualPublico("mumu-convencida", "lilas", null, null), true, true),
    };
    using var bmpSlot = new Bitmap(200, 80);
    using var gs = Graphics.FromImage(bmpSlot);
    foreach (var (nome, vis, slotEsperado, corEsperada) in combos)
        foreach (bool claro in new[] { true, false })
        {
            int largura = NomeDePessoa.LarguraDoSlot(dono, vis), reserva = NomeDePessoa.Reserva(dono, vis);
            Exige((largura > 0) == slotEsperado && (reserva > 0) == slotEsperado, $"{nome}: o slot ({largura}) e a reserva ({reserva}) deveriam existir só com insígnia");
            gs.Clear(Color.Transparent);
            var r = NomeDePessoa.DrawInsignia(gs, new Rectangle(10, 5, Math.Max(largura, 1), 70), vis, offline: false, dono);
            Exige(r.IsEmpty != slotEsperado, $"{nome}: DrawInsignia deveria {(slotEsperado ? "desenhar" : "não desenhar")}, devolveu {r}");
            using var bmp = PintarNoCinza(vis, claro);
            if (corEsperada)
            {
                var esperada = CatalogoDeInsignias.CorDoNome("lilas", claro)!.Value;
                Exige(SaiuNa(bmp, esperada), $"{nome} ({(claro ? "claro" : "escuro")}): o nome deveria sair no lilás {esperada}");
                Exige(!SaiuNoPadrao(bmp), $"{nome}: com cor, o nome não deveria sair na cor padrão");
            }
            else Exige(SaiuNoPadrao(bmp), $"{nome} ({(claro ? "claro" : "escuro")}): sem cor, o nome deveria sair na cor padrão da tela");
        }
});
Caso("quatro-combinacoes-com-degrade", () =>
{
    foreach (var id in new[] { "roxo-degrade", "rosa-degrade", "dourado-degrade", "preto-branco", "cromo-gelo" })
        foreach (bool insignia in new[] { false, true })
            foreach (bool claro in new[] { true, false })
            {
                var vis = new VisualPublico(insignia ? "mumu-convencida" : null, id, null, null);
                Exige((NomeDePessoa.LarguraDoSlot(dono, vis) > 0) == insignia, $"{id}: o slot deveria depender só da insígnia (insígnia = {insignia})");
                using (var bmpSlot = new Bitmap(100, 80))
                using (var gSlot = Graphics.FromImage(bmpSlot))
                    Exige(!NomeDePessoa.DrawInsignia(gSlot, new Rectangle(0, 0, 60, 70), vis, false, dono).IsEmpty == insignia, $"{id}: a insígnia só deveria ser desenhada quando há insígnia");
                using var bmp = PintarNoCinza(vis, claro);
                var (tinta, vermelho, _) = Contar(bmp, null);
                Exige(tinta > 0, $"{id}: o nome em degradê deveria ter sido escrito");
                Exige(vermelho == 0, $"{id} ({(claro ? "claro" : "escuro")}, insígnia = {insignia}): o degradê não deveria sair na cor padrão ({vermelho} px vermelhos)");
            }
});
Caso("cromo-no-palco-sai-na-variante-escura", () =>
{
    // o palco (legenda do vídeo) é preto e força a variante escura, mesmo com o app no tema claro: o cromo não pode sair na cor padrão nem escuro sobre o preto
    // liga o tema claro de verdade (o processo de teste começa escuro) e restaura no fim
    bool antes = Theme.IsLight;
    try
    {
        Theme.Use(light: true);
        foreach (var id in new[] { "preto-branco", "cromo-gelo" })
        {
            using var bmp = PintarNoCinza(new VisualPublico(null, id, null, null), temaClaro: false, fundo: Color.Black);
            var (tinta, vermelho, _) = Contar(bmp, null, Color.Black);
            Exige(tinta > 0 && vermelho == 0, $"{id} no palco: o nome deveria ter sido escrito no cromo ({vermelho} px vermelhos de {tinta})");
            double maior = 0;
            for (int y = 0; y < bmp.Height; y++) for (int x = 0; x < bmp.Width; x++) maior = Math.Max(maior, Lum(bmp.GetPixel(x, y)));
            Exige(maior > 0.6, $"{id} no palco: o céu do cromo escuro deveria aparecer claro sobre o preto (maior brilho {maior:0.00})");
        }
    }
    finally { Theme.Use(antes); }
});
Caso("bitmap-por-escala", () =>
{
    // 100, 125, 150 e 200%: 28 dp viram 28, 35, 42 e 56 px reais. O PNG-fonte escolhido (menor que cobre o alvo) é privado do catálogo; aqui vale o lado do bitmap que sai dele
    foreach (int arte in new[] { 28, 35, 42, 56 })
        foreach (var (nivel, faixa) in niveisPorFaixa)
        {
            var img = CatalogoDeInsignias.Imagem(Com(nivel), arte);
            Exige(img != null, $"sem bitmap para arte {arte} px e faixa {faixa ?? "nenhuma"}");
            int q = Quadrado(faixa, arte);
            Exige(img!.Width == q && img.Height == q, $"arte {arte} px, faixa {faixa ?? "nenhuma"}: esperado {q}x{q}, veio {img.Width}x{img.Height}");
            Exige(img.GetPixel(img.Width / 2, img.Height / 2).A > 0, $"arte {arte} px, faixa {faixa ?? "nenhuma"}: o centro deveria ter a arte");
        }
});
Caso("offline-nome-solido-mesma-geometria", () =>
{
    var branco = Color.White;
    var lilas = new VisualPublico(null, "lilas", null, null);
    Rectangle Caixa(Bitmap b) { int x0 = b.Width, y0 = b.Height, x1 = -1, y1 = -1; for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++) { var c = b.GetPixel(x, y); if (765 - (c.R + c.G + c.B) < 60) continue; x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); } return x1 < 0 ? Rectangle.Empty : Rectangle.FromLTRB(x0, y0, x1 + 1, y1 + 1); }
    long Tin(Bitmap b) { long t = 0; for (int x = 0; x < b.Width; x++) for (int y = 0; y < b.Height; y++) { var c = b.GetPixel(x, y); t += 765 - (c.R + c.G + c.B); } return t; }
    using var comCorOff = Pintar("Amigo 3", 200, lilas, offline: true);
    using var semCorOff = Pintar("Amigo 3", 200, null, offline: true);
    using var comCorOn = Pintar("Amigo 3", 200, lilas);
    using var semCorOn = Pintar("Amigo 3", 200, null);
    bool Mesma(Rectangle x, Rectangle y) => Math.Abs(x.Left - y.Left) <= 1 && Math.Abs(x.Right - y.Right) <= 1 && Math.Abs(x.Top - y.Top) <= 1 && Math.Abs(x.Bottom - y.Bottom) <= 1;
    Rectangle a = Caixa(comCorOff), b = Caixa(semCorOff), aOn = Caixa(comCorOn), bOn = Caixa(semCorOn);
    Exige(!a.IsEmpty && !b.IsEmpty && !aOn.IsEmpty && !bOn.IsEmpty, "os quatro deveriam ter texto");
    Exige(Mesma(a, b), $"offline com e sem cor deveria ocupar a mesma caixa ({a} x {b})");
    // aceite 7: esmaecer muda só a tinta, nunca o lugar nem o tamanho do nome
    Exige(Mesma(a, aOn) && Mesma(b, bOn), $"offline deveria ocupar a mesma caixa que online (com cor {a} x {aOn}; sem cor {b} x {bOn})");
    // o nome com cor sai esmaecido na direção do fundo: com o fundo branco, a soma dos canais de cada pixel sobe
    long on = 0, off = 0;
    for (int x = 0; x < comCorOn.Width; x++) for (int y = 0; y < comCorOn.Height; y++) { var c = comCorOn.GetPixel(x, y); on += c.R + c.G + c.B; var d = comCorOff.GetPixel(x, y); off += d.R + d.G + d.B; }
    Exige(off > on, $"offline deveria ficar mais perto do fundo branco que online (soma {off} x {on})");
    Exige(Tin(comCorOff) < Tin(comCorOn) * 0.9, $"offline deveria ter menos tinta que online ({Tin(comCorOff)} x {Tin(comCorOn)})");
});
Caso("variante-do-tema", () =>
{
    // temaClaro nulo segue o Theme de agora: trocamos o tema global (sem janela, o Changed não tem ouvinte aqui) e restauramos no fim
    bool antes = Theme.IsLight;
    try
    {
        foreach (var id in new[] { "lilas", "rosa-degrade", "preto-branco" })
        {
            var vis = new VisualPublico(null, id, null, null);
            Theme.Use(light: true);
            using var claro = PintarNoCinza(vis, null);
            Theme.Use(light: false);
            using var escuro = PintarNoCinza(vis, null);
            using var forcadoClaro = PintarNoCinza(vis, true);
            using var forcadoEscuro = PintarNoCinza(vis, false);
            bool Igual(Bitmap x, Bitmap y) { for (int i = 0; i < x.Width; i++) for (int j = 0; j < x.Height; j++) if (x.GetPixel(i, j) != y.GetPixel(i, j)) return false; return true; }
            Exige(!Igual(claro, escuro), $"{id}: o nome deveria mudar de cor entre o tema claro e o escuro");
            Exige(Igual(escuro, forcadoEscuro), $"{id}: com o tema escuro, temaClaro nulo deveria desenhar como temaClaro = false");
            Exige(Igual(claro, forcadoClaro), $"{id}: com o tema claro, temaClaro nulo deveria desenhar como temaClaro = true");
        }
    }
    finally { Theme.Use(antes); }
});
Caso("estado-local-nao-vira-insignia", () =>
{
    // aceite 1: o visual só nasce do JSON do servidor (Parse) ou da variável de teste (DoTeste); nada do estado salvo no PC pode carregá-lo.
    // A checagem é pelo tipo: um vis guardado como texto ou JsonNode no estado e lido com Parse passaria daqui; isso fica para a revisão do PR.
    var montagem = typeof(AppState).Assembly;
    var vistos = new HashSet<Type>();
    var fila = new Queue<Type>();
    fila.Enqueue(typeof(AppState));
    bool EhVisual(Type t) => t == typeof(VisualPublico);
    IEnumerable<Type> Componentes(Type t)
    {
        if (t.HasElementType) foreach (var e in Componentes(t.GetElementType()!)) yield return e;
        if (t.IsGenericType) foreach (var arg in t.GetGenericArguments()) foreach (var e in Componentes(arg)) yield return e;
        yield return Nullable.GetUnderlyingType(t) ?? t;
    }
    while (fila.Count > 0)
    {
        var tipo = fila.Dequeue();
        if (!vistos.Add(tipo)) continue;
        var membros = tipo.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).Select(f => (f.Name, f.FieldType))
            .Concat(tipo.GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).Select(p => (p.Name, p.PropertyType)));
        foreach (var (nome, t) in membros)
            foreach (var c in Componentes(t))
            {
                Exige(!EhVisual(c), $"{tipo.Name}.{nome} ({t}) guarda um VisualPublico: o estado local não pode carregar insígnia");
                if (c.Assembly == montagem && !c.IsEnum && !c.IsPrimitive && !vistos.Contains(c)) fila.Enqueue(c);
            }
    }
    foreach (var m in typeof(VisualPublico).GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public))
        Exige(!m.GetParameters().Any(p => p.ParameterType == typeof(AppState)), $"VisualPublico.{m.Name} não pode receber o AppState");
    Exige(vistos.Count > 1, "a varredura deveria ter passado por mais de um tipo");
});

// ---------------------------------------------------------------- arte inteira (spec 042, 8.1; plano T13): download, cache e recusas, com uma rede de mentira

const string Arquivo = "mumu-convencida-2.png";
string Pedido = ArteInteira.EnderecoBase + Arquivo;

byte[] PngValido(int lado = 64)
{
    using var bmp = new Bitmap(lado, lado);
    using (var g = Graphics.FromImage(bmp)) g.Clear(Color.MediumPurple);
    using var ms = new MemoryStream();
    bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
    return ms.ToArray();
}
byte[] Aleatorio(int n) { var b = new byte[n]; new Random(7).NextBytes(b); return b; }
Task<HttpResponseMessage> Ok(byte[] corpo) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(corpo) });

// roda um caso com a rede de mentira, uma pasta de cache só dele (apagada no fim) e os ganchos de volta ao normal depois
void ComRede(RedeFalsa rede, Action<string> corpo, TimeSpan? limite = null)
{
    string pasta = Path.Combine(Path.GetTempPath(), "streemu-teste-arte-" + Guid.NewGuid().ToString("N"));
    ArteInteira.HandlerDeTeste = rede; ArteInteira.PastaDoCacheDeTeste = pasta;
    if (limite != null) ArteInteira.TempoLimite = limite.Value;
    try { corpo(pasta); }
    finally
    {
        ArteInteira.HandlerDeTeste = null; ArteInteira.PastaDoCacheDeTeste = null; ArteInteira.TempoLimite = TimeSpan.FromSeconds(10);
        try { Directory.Delete(pasta, true); } catch (DirectoryNotFoundException) { }
    }
}
// em outra thread: criar um Control nos casos de cima instala o contexto do WinForms nesta, e esperar aqui o await que volta para ela travaria (na tela real o await roda no laço de mensagens)
Bitmap? Obter(string? id = "mumu-convencida", CancellationToken ct = default) => Task.Run(() => ArteInteira.ObterAsync(id, ct)).GetAwaiter().GetResult();
string[] NoCache(string pasta) => Directory.Exists(pasta) ? Directory.GetFiles(pasta).Select(f => Path.GetFileName(f)).ToArray() : [];
void SemRetorno(string que, RedeFalsa rede, TimeSpan? limite = null) => ComRede(rede, pasta =>
{
    using var arte = Obter();
    Exige(arte == null, $"{que}: deveria devolver nulo");
    Exige(rede.Pedidos.Count == 1, $"{que}: deveria ter feito 1 pedido, fez {rede.Pedidos.Count}");
    Exige(NoCache(pasta).Length == 0, $"{que}: não pode deixar nada no cache (nem temporário), tem: {string.Join(", ", NoCache(pasta))}");
}, limite);

Caso("arte-baixa-e-guarda-e-depois-abre-do-cache", () =>
{
    var rede = new RedeFalsa((_, _) => Ok(PngValido(64)));
    ComRede(rede, pasta =>
    {
        using (var arte = Obter()) Exige(arte is { Width: 64, Height: 64 }, "o primeiro pedido deveria devolver a imagem de 64x64");
        Exige(rede.Pedidos.Count == 1, $"o primeiro pedido deveria ir à rede uma vez, foi {rede.Pedidos.Count}");
        Exige(NoCache(pasta).SequenceEqual([Arquivo]), $"deveria haver só {Arquivo} no cache, há: {string.Join(", ", NoCache(pasta))}");
        using (var arte2 = Obter()) Exige(arte2 is { Width: 64 }, "o segundo pedido deveria devolver a imagem do cache");
        Exige(rede.Pedidos.Count == 1, $"o segundo pedido não pode ir à rede (foram {rede.Pedidos.Count})");
    });
});
Caso("arte-pedido-e-sempre-o-endereco-embutido-sem-nada-a-mais", () =>
{
    var rede = new RedeFalsa((_, _) => Ok(PngValido()));
    ComRede(rede, _ =>
    {
        using var arte = Obter();
        var r = rede.Pedidos.Single();
        Exige(r.Method == HttpMethod.Get, $"deveria ser GET, foi {r.Method}");
        Exige(r.RequestUri!.AbsoluteUri == Pedido, $"o endereço deveria ser {Pedido}, foi {r.RequestUri}");
        Exige(r.RequestUri.Query.Length == 0 && r.RequestUri.Fragment.Length == 0, "o endereço não pode ter parâmetro nem fragmento");
        Exige(ArteInteira.EnderecoBase == "https://www.streemu.com.br/insignias/", "o endereço-base embutido mudou");
        Exige(r.Headers.Authorization == null && !r.Headers.Contains("Cookie") && !r.Headers.Contains("Authorization"), "o pedido não pode levar conta, token nem cookie");
        Exige(r.Content == null, "o GET não leva corpo");
    });
});
Caso("arte-id-fora-do-catalogo-nao-faz-pedido", () =>
{
    var rede = new RedeFalsa((_, _) => Ok(PngValido()));
    ComRede(rede, pasta =>
    {
        foreach (var id in new string?[] { null, "", "coisa-nova", "../x", "https://exemplo.com/a.png", "MUMU-CONVENCIDA", "mumu-convencida-2.png" })
            Exige(Obter(id) == null, $"id '{id}' deveria devolver nulo");
        Exige(rede.Pedidos.Count == 0, $"id fora do catálogo nunca faz pedido (fez {rede.Pedidos.Count})");
        Exige(NoCache(pasta).Length == 0, "id fora do catálogo não pode criar nada no cache");
    });
});
Caso("arte-recusa-o-que-nao-e-png", () =>
{
    SemRetorno("texto", new RedeFalsa((_, _) => Ok("<html>nao e imagem</html>"u8.ToArray())));
    using var jpg = new MemoryStream();
    using (var bmp = new Bitmap(32, 32)) bmp.Save(jpg, System.Drawing.Imaging.ImageFormat.Jpeg);
    SemRetorno("jpeg", new RedeFalsa((_, _) => Ok(jpg.ToArray())));
    SemRetorno("vazio", new RedeFalsa((_, _) => Ok([])));
});
Caso("arte-recusa-acima-de-2mb", () =>
{
    var enorme = PngValido().Concat(Aleatorio(2 * 1024 * 1024 + 1)).ToArray();
    SemRetorno("com tamanho declarado", new RedeFalsa((_, _) => Ok(enorme)));
    // sem Content-Length: o app lê só até o teto e desiste, em vez de baixar tudo
    SemRetorno("sem tamanho declarado", new RedeFalsa((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new FluxoSemTamanho(enorme)) })));
});
Caso("arte-recusa-png-que-nao-decodifica-ou-cortado", () =>
{
    var estragado = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.Concat(Aleatorio(300)).Concat("IEND"u8.ToArray()).Concat(new byte[4]).ToArray();
    SemRetorno("miolo estragado", new RedeFalsa((_, _) => Ok(estragado)));
    var valido = PngValido();
    SemRetorno("cortado", new RedeFalsa((_, _) => Ok(valido.Take(valido.Length / 2).ToArray())));
});
Caso("arte-recusa-lado-acima-de-2048", () =>
{
    SemRetorno("3000 px", new RedeFalsa((_, _) => Ok(PngValido(3000))));
});
Caso("arte-aceita-2048-de-lado", () =>
{
    ComRede(new RedeFalsa((_, _) => Ok(PngValido(2048))), _ => { using var arte = Obter(); Exige(arte is { Width: 2048 }, "2048 px é o teto e deveria passar"); });
});
Caso("arte-recusa-404-erro-do-servidor-e-redirecionamento", () =>
{
    SemRetorno("404", new RedeFalsa((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound))));
    SemRetorno("500", new RedeFalsa((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError))));
    // redirecionamento não é seguido: um 3xx não pode levar o app a outro domínio
    SemRetorno("redirecionamento", new RedeFalsa((_, _) =>
    {
        var r = new HttpResponseMessage(HttpStatusCode.Redirect);
        r.Headers.Location = new Uri("https://outro.exemplo/arte.png");
        return Task.FromResult(r);
    }));
});
Caso("arte-sem-rede-devolve-nulo-sem-excecao", () =>
{
    SemRetorno("falha de rede", new RedeFalsa((_, _) => throw new HttpRequestException("sem conexão")));
});
Caso("arte-tempo-esgotado-devolve-nulo", () =>
{
    var rede = new RedeFalsa(async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return new HttpResponseMessage(HttpStatusCode.OK); });
    var relogio = System.Diagnostics.Stopwatch.StartNew();
    SemRetorno("tempo esgotado", rede, TimeSpan.FromMilliseconds(300));
    Exige(relogio.Elapsed < TimeSpan.FromSeconds(5), $"o gancho de tempo deveria encurtar a espera (levou {relogio.Elapsed.TotalSeconds:0.0} s)");
});
Caso("arte-pedido-cancelado-devolve-nulo", () =>
{
    var rede = new RedeFalsa(async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return new HttpResponseMessage(HttpStatusCode.OK); });
    ComRede(rede, pasta =>
    {
        using var cancelar = new CancellationTokenSource(200);
        Exige(Obter(ct: cancelar.Token) == null, "pedido cancelado deveria devolver nulo, sem exceção");
        Thread.Sleep(800); // o download compartilhado segue até o tempo limite (quem desistiu não o derruba); espera acabar para não contaminar o caso seguinte
    }, TimeSpan.FromMilliseconds(400));
});
Caso("arte-cache-estragado-e-baixado-de-novo", () =>
{
    var rede = new RedeFalsa((_, _) => Ok(PngValido(48)));
    ComRede(rede, pasta =>
    {
        Directory.CreateDirectory(pasta);
        File.WriteAllBytes(Path.Combine(pasta, Arquivo), Aleatorio(500)); // arquivo estragado no cache
        using var arte = Obter();
        Exige(arte is { Width: 48 }, "o arquivo estragado deveria ser tratado como ausente e baixado de novo");
        Exige(rede.Pedidos.Count == 1, "deveria ter ido à rede uma vez");
        using var outra = Obter();
        Exige(outra is { Width: 48 } && rede.Pedidos.Count == 1, "depois de refeito, o cache vale de novo");
    });
});
Caso("arte-versao-nova-apaga-a-antiga", () =>
{
    var rede = new RedeFalsa((_, _) => Ok(PngValido()));
    ComRede(rede, pasta =>
    {
        Directory.CreateDirectory(pasta);
        File.WriteAllBytes(Path.Combine(pasta, "mumu-convencida-1.png"), PngValido(16));
        File.WriteAllBytes(Path.Combine(pasta, "mumu-convencida-7.png"), PngValido(16));
        File.WriteAllBytes(Path.Combine(pasta, "mumu-convencida-extra.png"), PngValido(16)); // não é versão numerada: fica
        File.WriteAllBytes(Path.Combine(pasta, "outra-insignia-0.png"), PngValido(16)); // de outra insígnia: fica
        using var arte = Obter();
        var restam = NoCache(pasta).OrderBy(x => x).ToArray();
        Exige(restam.SequenceEqual([Arquivo, "mumu-convencida-extra.png", "outra-insignia-0.png"]), $"só as versões numeradas antigas somem; restaram: {string.Join(", ", restam)}");
    });
});
Caso("arte-pedidos-ao-mesmo-tempo-baixam-uma-vez-so", () =>
{
    var rede = new RedeFalsa(async (_, ct) => { await Task.Delay(300, ct); return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(PngValido()) }; });
    ComRede(rede, pasta =>
    {
        var tarefas = Enumerable.Range(0, 4).Select(_ => Task.Run(() => ArteInteira.ObterAsync("mumu-convencida"))).ToArray();
        Task.WaitAll(tarefas);
        var imagens = tarefas.Select(t => t.Result).ToArray();
        try
        {
            Exige(imagens.All(i => i != null), "todos os pedidos deveriam receber a imagem");
            Exige(imagens.Distinct().Count() == imagens.Length, "cada chamador é dono do seu próprio bitmap (nenhum compartilhado)");
            Exige(rede.Pedidos.Count == 1, $"pedidos simultâneos da mesma insígnia deveriam fazer 1 download, fizeram {rede.Pedidos.Count}");
            Exige(NoCache(pasta).SequenceEqual([Arquivo]), $"o cache deveria ter só {Arquivo}, tem: {string.Join(", ", NoCache(pasta))}");
        }
        finally { foreach (var i in imagens) i?.Dispose(); }
    });
});

// ---------------------------------------------------------------- o menu "Insígnia e cor" do Perfil (spec 042, 4.3 e 8): regras puras, sem janela nem rede

EstadoDoVisual Estado(string[] itens, string? ins = null, string? cor = null, bool esconder = false) => new(itens, ins, cor, esconder);
string[] Ids(IEnumerable<OpcaoDeVisual> o) => o.Select(x => x.Id ?? "(nenhuma)").ToArray();
var tudo = new[] { "mumu-convencida", "lilas", "roxo-degrade", "rosa-degrade", "dourado-degrade", "preto-branco" };

Caso("menu-so-aparece-o-que-a-conta-tem", () =>
{
    var e = Estado(["mumu-convencida", "rosa-degrade", "lilas"]);
    Exige(Ids(EscolhaDeVisual.OpcoesDeInsignia(e)).SequenceEqual(["(nenhuma)", "mumu-convencida"]), $"insígnias: {string.Join(",", Ids(EscolhaDeVisual.OpcoesDeInsignia(e)))}");
    Exige(Ids(EscolhaDeVisual.OpcoesDeCor(e)).SequenceEqual(["(nenhuma)", "lilas", "rosa-degrade"]), $"cores: {string.Join(",", Ids(EscolhaDeVisual.OpcoesDeCor(e)))}");
    var semCor = Estado(["mumu-convencida"]);
    Exige(EscolhaDeVisual.OpcoesDeCor(semCor).Count == 0 && EscolhaDeVisual.OpcoesDeInsignia(semCor).Count == 2, "sem cor nenhuma a fileira de cor some inteira");
    var semInsignia = Estado(["lilas"]);
    Exige(EscolhaDeVisual.OpcoesDeInsignia(semInsignia).Count == 0 && EscolhaDeVisual.OpcoesDeCor(semInsignia).Count == 2, "sem insígnia nenhuma a fileira de insígnia some inteira");
});

Caso("menu-id-desconhecido-some-e-a-ordem-e-a-do-catalogo", () =>
{
    var e = Estado(["preto-branco", "coisa-nova", "dourado-degrade", "insignia-do-futuro", "lilas", "roxo-degrade"]);
    Exige(Ids(EscolhaDeVisual.OpcoesDeInsignia(e)).Length == 0, "insígnia que o app não conhece não vira opção");
    Exige(Ids(EscolhaDeVisual.OpcoesDeCor(e)).SequenceEqual(["(nenhuma)", "lilas", "roxo-degrade", "dourado-degrade", "preto-branco"]), $"ordem do catálogo, não a do servidor: {string.Join(",", Ids(EscolhaDeVisual.OpcoesDeCor(e)))}");
    var textos = EscolhaDeVisual.OpcoesDeCor(e).Select(o => o.Texto).ToArray();
    Exige(textos[0] == "Sem cor" && textos.All(t => t.Length > 0), "a primeira é 'Sem cor' e todas têm texto");
    Exige(EscolhaDeVisual.OpcoesDeInsignia(Estado(["mumu-convencida"]))[0].Texto == "Nenhuma", "a primeira fileira começa em 'Nenhuma'");
});

Caso("menu-conta-sem-nada-so-a-nota", () =>
{
    var vazia = Estado([]);
    Exige(EscolhaDeVisual.SemNada(vazia) && EscolhaDeVisual.OpcoesDeInsignia(vazia).Count == 0 && EscolhaDeVisual.OpcoesDeCor(vazia).Count == 0, "0 itens: sem fileiras");
    Exige(EscolhaDeVisual.SemNada(Estado(["coisa-nova"])), "só itens que o app não conhece também é vazio");
    Exige(!EscolhaDeVisual.SemNada(Estado(["lilas"])), "uma cor já basta para o menu existir");
    Exige(EscolhaDeVisual.NotaSemNada.Contains("ainda não tem") && !EscolhaDeVisual.NotaSemNada.Contains("R$") && !EscolhaDeVisual.NotaSemNada.Contains("http"), "a nota explica sem preço nem link");
    Exige(EscolhaDeVisual.Rascunho(vazia, null, null) == null, "sem nada, não há visual");
});

Caso("menu-marcacao-esconder-e-insignia-que-a-conta-nao-tem-mais", () =>
{
    var e = Estado(tudo, "mumu-convencida", "rosa-degrade");
    Exige(EscolhaDeVisual.InsigniaMarcada(e) == "mumu-convencida" && EscolhaDeVisual.CorMarcada(e) == "rosa-degrade", "marca o que está escolhido");
    Exige(EscolhaDeVisual.InsigniaMarcada(e with { Esconder = true }) == null, "esconder = true marca 'Nenhuma' mesmo com a insígnia guardada");
    Exige(EscolhaDeVisual.InsigniaMarcada(e with { Insignia = null }) == null, "insígnia nula marca 'Nenhuma'");
    Exige(EscolhaDeVisual.InsigniaMarcada(Estado(["lilas"], "mumu-convencida")) == null, "insígnia que a conta não tem mais cai em 'Nenhuma'");
    Exige(EscolhaDeVisual.InsigniaMarcada(Estado(["mumu-convencida"], "coisa-nova")) == null, "id desconhecido cai em 'Nenhuma'");
    Exige(EscolhaDeVisual.CorMarcada(Estado(["lilas"], null, "rosa-degrade")) == null && EscolhaDeVisual.CorMarcada(e with { Cor = null }) == null, "cor que a conta não tem, ou nula, cai em 'Sem cor'");
});

Caso("menu-rascunho-e-o-visual-da-previa", () =>
{
    var r = EscolhaDeVisual.Rascunho(Estado(tudo, "mumu-convencida", "dourado-degrade"), 7, 5);
    Exige(r is { Insignia: "mumu-convencida", Cor: "dourado-degrade", Nivel: 7, Moldura: 5 }, $"insígnia e cor marcadas, com o nível e a moldura que a sala já difunde, veio {r}");
    var escondida = EscolhaDeVisual.Rascunho(Estado(tudo, "mumu-convencida", "lilas", esconder: true), 7, 5);
    Exige(escondida is { Insignia: null, Cor: "lilas", Nivel: null, Moldura: null }, $"escondida: só a cor, sem moldura, veio {escondida}");
    Exige(EscolhaDeVisual.Rascunho(Estado(tudo, "mumu-convencida", null, esconder: true), 7, 5) == null, "escondida e sem cor: nada a desenhar");
    var soInsignia = EscolhaDeVisual.Rascunho(Estado(["mumu-convencida"], "mumu-convencida"), null, null);
    Exige(soInsignia is { Insignia: "mumu-convencida", Cor: null }, "só a insígnia");
});

Caso("menu-corpo-do-post-de-cada-escolha", () =>
{
    var base0 = Estado(tudo, "mumu-convencida", "lilas");
    var nenhuma = EscolhaDeVisual.CorpoDoPost(base0, EscolhaDeVisual.ComInsignia(base0, null));
    Exige(nenhuma is { } a && a.Count == 1 && a["esconder"]!.GetValue<bool>(), $"'Nenhuma' manda só esconder:true, veio {nenhuma}");
    var escondido = EscolhaDeVisual.ComInsignia(base0, null);
    Exige(escondido.Insignia == "mumu-convencida" && escondido.Esconder, "'Nenhuma' guarda a insígnia");
    var volta = EscolhaDeVisual.CorpoDoPost(escondido, EscolhaDeVisual.ComInsignia(escondido, "mumu-convencida"));
    Exige(volta is { } b && b["insignia"]!.GetValue<string>() == "mumu-convencida" && !b["esconder"]!.GetValue<bool>() && b.Count == 2, $"escolher a insígnia manda insignia + esconder:false, veio {volta}");
    var semCor = EscolhaDeVisual.CorpoDoPost(base0, EscolhaDeVisual.ComCor(base0, null));
    Exige(semCor is { } c && c.Count == 1 && c.ContainsKey("cor") && c["cor"] == null, $"'Sem cor' manda cor:null, veio {semCor}");
    var cor = EscolhaDeVisual.CorpoDoPost(base0, EscolhaDeVisual.ComCor(base0, "rosa-degrade"));
    Exige(cor is { } d && d.Count == 1 && d["cor"]!.GetValue<string>() == "rosa-degrade", $"uma cor manda cor:id, veio {cor}");
    Exige(EscolhaDeVisual.CorpoDoPost(base0, base0) == null, "nada mudou: nada a mandar");
});

Caso("menu-cliques-seguidos-viram-um-corpo-so-com-a-ultima-escolha", () =>
{
    var servidor = Estado(tudo, "mumu-convencida", "lilas");
    var desejado = EscolhaDeVisual.ComCor(EscolhaDeVisual.ComCor(EscolhaDeVisual.ComCor(servidor, "roxo-degrade"), "rosa-degrade"), "preto-branco");
    var corpo = EscolhaDeVisual.CorpoDoPost(servidor, desejado);
    Exige(corpo is { } x && x.Count == 1 && x["cor"]!.GetValue<string>() == "preto-branco", $"só a última cor vai, veio {corpo}");
    var voltouAoInicio = EscolhaDeVisual.ComCor(EscolhaDeVisual.ComCor(servidor, "rosa-degrade"), "lilas");
    Exige(EscolhaDeVisual.CorpoDoPost(servidor, voltouAoInicio) == null, "clicou e desfez antes de enviar: nada vai");
    var duas = EscolhaDeVisual.ComInsignia(EscolhaDeVisual.ComCor(servidor, "dourado-degrade"), null);
    var corpo2 = EscolhaDeVisual.CorpoDoPost(servidor, duas);
    Exige(corpo2 is { } y && y.Count == 2 && y["esconder"]!.GetValue<bool>() && y["cor"]!.GetValue<string>() == "dourado-degrade", $"as duas fileiras vão num pedido só, veio {corpo2}");
});

Caso("menu-resposta-do-servidor-vale", () =>
{
    var antes = Estado(tudo, "mumu-convencida", "lilas");
    var depois = EscolhaDeVisual.ComRespostaDoServidor(antes, new ResultadoVisual(FalhaDoVisual.Nenhuma, null, null, "mumu-convencida", "rosa-degrade", true));
    Exige(depois.Insignia == "mumu-convencida" && depois.Cor == "rosa-degrade" && depois.Esconder && depois.Itens == antes.Itens, "a lista de itens continua e o resto é o que o servidor guardou");
});

Caso("menu-sala-mudou-o-meu-visual-quando-reler", () =>
{
    VisualPublico V(string? ins, string? cor, int? nivel = null, int? moldura = null) => new(ins, cor, nivel, moldura);
    // o que muda o menu: insígnia ou cor; nível e moldura andam sozinhos
    Exige(!EscolhaDeVisual.MudouInsigniaOuCor(null, null), "nulo e nulo: igual");
    Exige(!EscolhaDeVisual.MudouInsigniaOuCor(V("mumu-convencida", "lilas", 3, 1), V("mumu-convencida", "lilas", 4, 2)), "só nível e moldura: não muda o menu");
    Exige(EscolhaDeVisual.MudouInsigniaOuCor(null, V(null, "lilas")), "ganhou uma cor");
    Exige(EscolhaDeVisual.MudouInsigniaOuCor(V("mumu-convencida", "lilas"), null), "perdeu tudo");
    Exige(EscolhaDeVisual.MudouInsigniaOuCor(V("mumu-convencida", "lilas"), V("mumu-convencida", "rosa-degrade")), "trocou a cor");
    Exige(EscolhaDeVisual.MudouInsigniaOuCor(V("mumu-convencida", "lilas"), V(null, "lilas")), "perdeu a insígnia");
    // o eco da minha escolha: a sala já diz o que o servidor confirmou, então não relê
    var confirmado = Estado(tudo, "mumu-convencida", "rosa-degrade");
    Exige(EscolhaDeVisual.SalaJaDiz(confirmado, V("mumu-convencida", "rosa-degrade", 7, 5)), "eco da escolha confirmada");
    Exige(EscolhaDeVisual.SalaJaDiz(Estado(tudo, "mumu-convencida", "rosa-degrade", esconder: true), V(null, "rosa-degrade")), "escondida: a sala difunde só a cor");
    Exige(EscolhaDeVisual.SalaJaDiz(Estado(tudo), null), "sem escolha nenhuma e a sala sem vis: em dia");
    // mudança vinda de fora: a sala diz outra coisa que o menu ainda não sabe
    Exige(!EscolhaDeVisual.SalaJaDiz(confirmado, V("mumu-convencida", "dourado-degrade")), "a moderação trocou a cor: relê");
    Exige(!EscolhaDeVisual.SalaJaDiz(confirmado, null), "a moderação retirou tudo: relê");
    Exige(!EscolhaDeVisual.SalaJaDiz(Estado(["lilas"], null, "lilas"), V("mumu-convencida", "lilas")), "a sala mostra insígnia que a lista do menu não tem: relê");
    Exige(!EscolhaDeVisual.SalaJaDiz(null, V(null, "lilas")), "sem leitura ainda: relê");
});

Caso("grupos-visual-da-sala-sobrepoe-o-do-servidor-e-so-refaz-se-mudou", () =>
{
    VisualPublico V(string? cor) => new(null, cor, null, null);
    var membros = new List<MembroInfo> { new("dono", "Eu", "dono"), new("a", "Ana", "membro", V("lilas")), new("b", "Bia", "membro"), new("c", "Caio", "membro", V("rosa-degrade")) };
    var linha = new GrupoLinha("g1", "Grupo", "dono", membros);
    var sala = new Dictionary<string, VisualPublico?> { ["a"] = V("dourado-degrade"), ["b"] = V("lilas"), ["c"] = null }; // c: a sala conhece e já não tem visual; d: não conhece
    (bool, VisualPublico?) DaSala(string id) => sala.TryGetValue(id, out var v) ? (true, v) : (false, null);
    var com = linha.ComVisualDaSala(DaSala);
    Exige(com.Membros![1].Visual == V("dourado-degrade"), "a sala troca a cor do servidor");
    Exige(com.Membros![2].Visual == V("lilas"), "a sala dá visual a quem o servidor não deu");
    Exige(com.Membros![3].Visual == null, "a sala conhece e diz sem visual: some, não fica o velho");
    Exige(com.Membros![0].Visual == null && com.Membros![0].Apelido == "Eu", "quem a sala não conhece fica como o servidor disse");
    Exige(ReferenceEquals(linha.ComVisualDaSala(_ => (false, null)), linha), "sala sem ninguém conhecido: a mesma linha");
    Exige(linha.ComVisualDaSala(DaSala).Membros!.SequenceEqual(com.Membros!), "sobrepor duas vezes dá o mesmo");
    Exige(new GrupoLinha("g2", "Sem detalhes", null, null).ComVisualDaSala(DaSala).Membros == null, "grupo sem detalhes carregados passa direto");
    // a decisão de refazer os cartões
    Exige(GrupoLinha.Iguais([com], [linha.ComVisualDaSala(DaSala)]), "mesmos membros e visuais: não refaz");
    sala["a"] = V("preto-branco");
    Exige(!GrupoLinha.Iguais([com], [linha.ComVisualDaSala(DaSala)]), "o visual de um membro mudou: refaz");
    Exige(!GrupoLinha.Iguais([com], [com with { Nome = "Outro" }]) && !GrupoLinha.Iguais([com], []), "nome ou quantidade de grupos mudou: refaz");
    Exige(!GrupoLinha.Iguais([new GrupoLinha("g", "G", null, null)], [new GrupoLinha("g", "G", "dono", membros)]), "detalhes que chegaram: refaz");
});

Caso("menu-nome-de-toda-cor-do-catalogo", () =>
{
    var nomes = CatalogoDeInsignias.CoresConhecidas.Select(CatalogoDeInsignias.NomeDaCor).ToArray();
    Exige(nomes.All(n => n.Length > 0), $"toda cor tem nome: {string.Join(",", nomes)}");
    Exige(nomes.Distinct().Count() == nomes.Length, "os nomes não se repetem");
    Exige(CatalogoDeInsignias.NomeDaCor("lilas") == "Lilás" && CatalogoDeInsignias.NomeDaCor("roxo-degrade") == "Roxo" && CatalogoDeInsignias.NomeDaCor("rosa-degrade") == "Rosa"
        && CatalogoDeInsignias.NomeDaCor("dourado-degrade") == "Dourado" && CatalogoDeInsignias.NomeDaCor("preto-branco") == "Cromo" && CatalogoDeInsignias.NomeDaCor("cromo-gelo") == "Cromo gelo", "os nomes combinados");
    Exige(CatalogoDeInsignias.NomeDaCor("verde-neon") == "" && CatalogoDeInsignias.NomeDaCor(null) == "", "cor desconhecida ou nula: vazio");
    Exige(CatalogoDeInsignias.InsigniasConhecidas.Count > 0 && CatalogoDeInsignias.InsigniasConhecidas.All(i => CatalogoDeInsignias.Nome(i).Length > 0), "toda insígnia conhecida tem nome");
});

Caso("menu-seletor-monta-e-escolhe-sem-janela", () =>
{
    using var sel = new SeletorDeVisual("Cor do nome", cor: true);
    var opcoes = EscolhaDeVisual.OpcoesDeCor(Estado(tudo));
    sel.Definir(opcoes, "rosa-degrade");
    Exige(sel.Marcada == "rosa-degrade", "marcada pelo id");
    sel.FitWidth(200);
    Exige(sel.Height > 0 && sel.Width == 200, $"quebra de linha: largura {sel.Width}, altura {sel.Height}");
    var estreito = sel.Height;
    sel.FitWidth(2000);
    Exige(sel.Height < estreito, "numa página larga cabe em menos linhas");
    var avisos = new List<string?>();
    sel.Escolheu += id => avisos.Add(id);
    sel.Marcar("lilas");
    Exige(sel.Marcada == "lilas" && avisos.Count == 0, "Marcar não dispara Escolheu");
    sel.Definir(opcoes, null);
    Exige(sel.Marcada == null, "sem marcada = 'Sem cor'");
    var lista = sel.AccessibilityObject;
    Exige(lista.GetChildCount() == opcoes.Count && lista.GetChild(0)!.Name == "Cor do nome: Sem cor, selecionada" && lista.GetChild(1)!.Name == "Cor do nome: Lilás", $"nomes falados: {lista.GetChild(0)!.Name} / {lista.GetChild(1)!.Name}");
    Exige(lista.GetChild(0)!.Role == AccessibleRole.RadioButton && sel.AccessibleRole == AccessibleRole.List, "lista de botões de opção");
    lista.GetChild(2)!.DoDefaultAction();
    Exige(avisos.SequenceEqual(["roxo-degrade"]) && sel.Marcada == "roxo-degrade", $"a ação padrão escolhe e avisa, veio {string.Join(",", avisos)}");
});

// ---- revelação de insígnia nova (spec 042, seção 14): ordem, lista "novas" do servidor, modo leve, texto do indicador e o que a página recebe

Caso("revelacao-ordem-da-mais-comum-a-melhor", () =>
{
    // sem raridade definida (qualquer id sem insígnia) vale comum; a única vem por último; entre iguais fica a ordem de chegada. A Mumu convencida é rara desde 2026-12-02
    var ordem = RevelacaoDeInsignias.Ordenar(["mumu-shiny", "id-sem-insignia", "mumu-convencida"]);
    Exige(ordem.SequenceEqual(["id-sem-insignia", "mumu-convencida", "mumu-shiny"]), $"ordem errada: {string.Join(",", ordem)}");
    Exige(RevelacaoDeInsignias.Posicao("mumu-shiny") == 4 && RevelacaoDeInsignias.Posicao("mumu-convencida") == 2 && RevelacaoDeInsignias.Posicao("id-sem-insignia") == 0, "única é a última posição; rara no meio; sem insígnia, a primeira");
    Exige(RevelacaoDeInsignias.Raridades.SequenceEqual(["comum", "incomum", "rara", "ultrarara", "unica"]), "o vocabulário é o do motor de insígnias");
    Exige(RevelacaoDeInsignias.Ordenar([]).Count == 0, "lista vazia continua vazia");
});

Caso("revelacao-novas-ausente-vazia-e-id-desconhecido", () =>
{
    Exige(Conta.NovasDoJson(null) == null, "campo ausente: nulo (nada novo)");
    Exige(Conta.NovasDoJson(JsonNode.Parse("\"texto\"")) == null && Conta.NovasDoJson(JsonNode.Parse("{}")) == null, "o que não é lista: nulo");
    Exige(Conta.NovasDoJson(JsonNode.Parse("[]"))!.Count == 0, "lista vazia: vazia");
    var lidas = Conta.NovasDoJson(JsonNode.Parse("[\"mumu-shiny\",\"id-do-futuro\",\"mumu-shiny\",5,\"\",null]"));
    Exige(lidas != null && lidas.SequenceEqual(["mumu-shiny", "id-do-futuro"]), $"só textos, sem repetir: {string.Join(",", lidas ?? [])}");
    Exige(RevelacaoDeInsignias.NovasConhecidas(lidas).SequenceEqual(["mumu-shiny"]), "o id que o app não conhece é ignorado");
    Exige(RevelacaoDeInsignias.NovasConhecidas(null).Count == 0, "sem lista: nenhuma nova");
    var muitas = Conta.NovasDoJson(new JsonArray(Enumerable.Range(0, 200).Select(i => (JsonNode?)JsonValue.Create("id-" + i)).ToArray()));
    Exige(muitas!.Count == 64, "teto de 64 ids");
});

Caso("revelacao-modo-leve-respeita-a-opcao", () =>
{
    Exige(!new AppState().AnimacoesLeves, "a opção nasce desligada");
    Exige(!RevelacaoDeInsignias.Leve(false, false) && RevelacaoDeInsignias.Leve(true, false) && RevelacaoDeInsignias.Leve(false, true) && RevelacaoDeInsignias.Leve(true, true), "insígnia interativa: automático OU opção");
    // a revelação NÃO usa o automático (live, assistindo, jogo em tela cheia): a animação toca sempre; só a opção a encurta
    Exige(!RevelacaoDeInsignias.LeveNaRevelacao(false) && RevelacaoDeInsignias.LeveNaRevelacao(true), "revelação: só a opção");
});

Caso("revelacao-texto-do-indicador", () =>
{
    Exige(RevelacaoDeInsignias.TextoDasNovas(0) == "" && RevelacaoDeInsignias.TextoDasNovas(-1) == "", "nenhuma: sem texto");
    Exige(RevelacaoDeInsignias.TextoDasNovas(1) == "1 insígnia nova" && RevelacaoDeInsignias.TextoDasNovas(3) == "3 insígnias novas", "singular e plural");
    Exige(!RevelacaoDeInsignias.TextoDasNovas(2).Contains("insignia", StringComparison.OrdinalIgnoreCase), "a interface nunca diz 'insígnia nova' (spec 042, 15.2)");
    Exige(RevelacaoDeInsignias.TituloDaRevelacao(1) == "Insígnia nova" && RevelacaoDeInsignias.TituloDaRevelacao(2) == "Insígnias novas", "título da janela: singular e plural");
});

Caso("revelacao-insignia-nova-nao-e-oferecida-ate-virar", () =>
{
    // o filtro único (spec 042, 15.1): possuídas menos novas, mantendo a ordem; a em uso fica
    Exige(RevelacaoDeInsignias.Escolhiveis(["a", "b", "c"], ["b"]).SequenceEqual(["a", "c"]), "tira só as novas e mantém a ordem");
    Exige(RevelacaoDeInsignias.Escolhiveis(["a", "b"], null).SequenceEqual(["a", "b"]) && RevelacaoDeInsignias.Escolhiveis(["a", "b"], []).Count == 2, "sem novas: tudo");
    Exige(RevelacaoDeInsignias.Escolhiveis(["a", "b"], ["b"], emUso: "b").SequenceEqual(["a", "b"]), "a em uso continua, mesmo nova");
    Exige(RevelacaoDeInsignias.Escolhiveis(["a"], ["x"]).SequenceEqual(["a"]), "nova que a conta não tem não tira nada");

    var e = Estado(["mumu-convencida", "mumu-shiny", "rosa-degrade"]);
    string[] novas = ["mumu-shiny"];
    Exige(Ids(EscolhaDeVisual.OpcoesDeInsignia(e)).SequenceEqual(["(nenhuma)", "mumu-convencida", "mumu-shiny"]), "sem a lista de novas o menu é o de sempre");
    Exige(Ids(EscolhaDeVisual.OpcoesDeInsignia(e, novas)).SequenceEqual(["(nenhuma)", "mumu-convencida"]), $"a nova sai da lista do Perfil: {string.Join(",", Ids(EscolhaDeVisual.OpcoesDeInsignia(e, novas)))}");
    Exige(Ids(EscolhaDeVisual.OpcoesDeInsignia(e, [])).Contains("mumu-shiny"), "ao virar (some de novas) ela entra na lista");
    // só insígnias novas e nenhuma cor: o menu ainda não tem o que oferecer
    var soNovas = Estado(["mumu-convencida", "mumu-shiny"]);
    Exige(EscolhaDeVisual.SemNada(soNovas, ["mumu-convencida", "mumu-shiny"]) && EscolhaDeVisual.OpcoesDeInsignia(soNovas, ["mumu-convencida", "mumu-shiny"]).Count == 0, "só novas: a fileira some");
    Exige(!EscolhaDeVisual.SemNada(soNovas), "revelada, a conta tem o que mostrar");
    // a em uso, mesmo nova, não some da fileira nem da marcação (o caso estranho)
    var emUso = Estado(["mumu-convencida", "mumu-shiny"], "mumu-shiny");
    Exige(Ids(EscolhaDeVisual.OpcoesDeInsignia(emUso, novas)).SequenceEqual(["(nenhuma)", "mumu-convencida", "mumu-shiny"]) && EscolhaDeVisual.InsigniaMarcada(emUso) == "mumu-shiny", "em uso, continua visível e marcada");
    // escondida ("Nenhuma"): a guardada não está em uso, então sai se for nova
    Exige(Ids(EscolhaDeVisual.OpcoesDeInsignia(emUso with { Esconder = true }, novas)).SequenceEqual(["(nenhuma)", "mumu-convencida"]), "escondida e nova: fora da lista");
    // a prévia e a barra desenham a marcada: uma nova que ninguém escolheu não chega a elas
    Exige(EscolhaDeVisual.Rascunho(Estado(["mumu-shiny", "rosa-degrade"], null, "rosa-degrade"), 3, 1) is { Insignia: null, Cor: "rosa-degrade" }, "sem escolha, a prévia não mostra insígnia");
});

Caso("revelacao-ids-da-vista-vindos-da-pagina", () =>
{
    IReadOnlyList<string> Ids(string json) { using var d = System.Text.Json.JsonDocument.Parse(json); return RevelacaoDeInsignias.IdsDaVista(d.RootElement); }
    Exige(Ids("{\"tipo\":\"vista\",\"ids\":[\"mumu-shiny\",\"coisa\",3,\"mumu-shiny\"]}").SequenceEqual(["mumu-shiny"]), "só id conhecido, sem repetir");
    Exige(Ids("{\"tipo\":\"vista\"}").Count == 0 && Ids("{\"ids\":\"mumu-shiny\"}").Count == 0, "sem lista: nada");
});

Caso("revelacao-monta-as-insignias-e-a-mensagem-da-pagina", () =>
{
    var pasta = Path.Combine(Path.GetTempPath(), "streemu-teste-revelacao-" + Environment.ProcessId);
    ArteInteira.PastaDoCacheDeTeste = pasta;
    ArteInteira.HandlerDeTeste = new RedeFalsa((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));
    try
    {
        var itens = Task.Run(() => RevelacaoDeInsignias.MontarAsync(["mumu-convencida", "mumu-shiny", "id-do-futuro"])).GetAwaiter().GetResult(); // em outra thread: ver o comentário de Obter()
        Exige(itens.Count == 2, $"id desconhecido some: {itens.Count} itens");
        var rara = itens[0];
        Exige(rara.Id == "mumu-convencida" && rara.Raridade == "rara" && rara.Base == "/mumu-convencida/" && rara.Manifesto is JsonObject, "a Mumu convencida (rara desde 2026-12-02): o manifesto embutido e a raridade dela");
        var insignia = itens[1];
        Exige(insignia.Id == "mumu-shiny" && insignia.Raridade == "unica" && insignia.Base == "/mumu-shiny/" && insignia.Manifesto is JsonObject, "com insígnia: o manifesto embutido e a raridade dela");
        var msg = JsonNode.Parse(RevelacaoDeInsignias.Mensagem(itens, leve: true, Color.FromArgb(0x1e, 0x1b, 0x2e)))!;
        Exige(msg["tipo"]!.GetValue<string>() == "revelacao" && msg["leve"]!.GetValue<bool>() && msg["fundo"]!.GetValue<string>() == "#1e1b2e" && msg["itens"]!.AsArray().Count == 2, $"mensagem: {msg.ToJsonString()[..Math.Min(120, msg.ToJsonString().Length)]}");
        Exige(msg["itens"]![1]!["raridade"]!.GetValue<string>() == "unica", "a ordem que o app deu é a que a página recebe");
    }
    finally { ArteInteira.HandlerDeTeste = null; ArteInteira.PastaDoCacheDeTeste = null; try { if (Directory.Exists(pasta)) Directory.Delete(pasta, true); } catch (IOException) { } }
});

// ---------------------------------------------------------------- o fichário (spec 042, 15.3; spec 043, passo 3)

Caso("fichario-catalogo-ordem-e-ids", () =>
{
    var e = CatalogoDoFichario.Entradas;
    Exige(e.Select(x => x.Id).Distinct().Count() == e.Count, "id repetido no catálogo do fichário");
    Exige(e.Select(x => x.Id).All(id => !string.IsNullOrWhiteSpace(id)), "id vazio");
    var insignias = e.Where(x => x.Tipo == TipoDeEntrada.Insignia).Select(x => x.Id).ToList();
    Exige(insignias.All(CatalogoDeInsignias.Conhece), "toda entrada de insígnia é uma insígnia que o app conhece");
    Exige(CatalogoDeInsignias.InsigniasConhecidas.All(insignias.Contains), "toda insígnia conhecida tem o seu lugar no fichário");
    Exige(insignias.Select(RevelacaoDeInsignias.Posicao).SequenceEqual(insignias.Select(RevelacaoDeInsignias.Posicao).OrderBy(x => x)), "as insígnias vão da mais comum para a mais rara");
    Exige(insignias.IndexOf(CatalogoDeInsignias.MumuConvencida) < insignias.IndexOf(CatalogoDeInsignias.MumuBrilhante), "a convencida (comum) vem antes da brilhante (única)");
    Exige(e.Where(x => x.Tipo != TipoDeEntrada.Insignia).All(x => !CatalogoDeInsignias.Conhece(x.Id)), "vaga de conquista ou especial nunca usa id de insígnia");
    Exige(e.Count > CatalogoDoFichario.BolsosPorPagina, "o catálogo enche mais de uma página (a paginação se vê)");
    Exige(CatalogoDoFichario.BolsosPorPagina == 9, "3 x 3 bolsos por página");
});

Caso("fichario-lugares-nome-e-raridade-vem-da-fonte", () =>
{
    var antiga = FonteDeInsignias.Atual;
    try
    {
        FonteDeInsignias.Atual = new FonteFalsaDoCatalogo();
        var insignias = CatalogoDoFichario.Entradas.Where(x => x.Tipo == TipoDeEntrada.Insignia).Select(x => x.Id).ToList();
        Exige(insignias.SequenceEqual(new[] { "so-cartao", "coisa-nova" }), $"os lugares de insígnia são os da fonte, do mais comum ao mais raro: {string.Join(",", insignias)}");
        var bolsos = FicharioDeInsignias.Bolsos(["coisa-nova"], null, null);
        Exige(bolsos[0].Estado == EstadoDoBolso.Especial && bolsos[1] is { Estado: EstadoDoBolso.Coletada, Nome: "Coisa nova", Raridade: "rara" }, "nome e raridade do bolso vêm da fonte");
    }
    finally { FonteDeInsignias.Atual = antiga; }
});

Caso("fichario-legado-nao-conta-a-secreta-que-falta", () =>
{
    var antiga = FonteDeInsignias.Atual;
    try
    {
        FonteDeInsignias.Atual = new FonteComSecretaDoCatalogo();
        var semSecreta = FicharioDeInsignias.Bolsos([], null, null);
        var comSecreta = FicharioDeInsignias.Bolsos(["so-secreta"], null, null);
        Exige(comSecreta.Count == semSecreta.Count + 1, $"a secreta só ocupa um bolso para quem a tem ({semSecreta.Count} sem, {comSecreta.Count} com)");
        Exige(comSecreta.Count(b => b.Estado == EstadoDoBolso.Especial) == semSecreta.Count(b => b.Estado == EstadoDoBolso.Especial) && comSecreta.Count(b => b.Estado == EstadoDoBolso.Coletada) == 1, "a secreta que falta não vira bolso Especial; a comum que falta continua");
        Exige(comSecreta.Any(b => b is { Estado: EstadoDoBolso.Coletada, Id: "so-secreta" }), "quem tem a secreta a vê guardada");
    }
    finally { FonteDeInsignias.Atual = antiga; }
});

Caso("fichario-secreta-no-meio-nao-desloca-o-indice-do-clique", () =>
{
    var antiga = FonteDeInsignias.Atual;
    try
    {
        FonteDeInsignias.Atual = new FonteComSecretaNoMeioDoCatalogo();
        var bolsos = FicharioDeInsignias.Bolsos(["no-fim"], ["no-fim"], null);
        var i = bolsos.ToList().FindIndex(b => b.Estado == EstadoDoBolso.Nova);
        Exige(i >= 0, "a insígnia nova tem bolso");
        var alvos = FicharioDeInsignias.NovasParaVirar(["no-fim"], ["no-fim"], null, i);
        Exige(alvos.Count == 1 && alvos[0].Id == "no-fim" && alvos[0].Posicao == i, $"o clique no bolso {i} vira a insígnia certa, não a secreta que ficou no meio do catálogo ({string.Join(",", alvos.Select(a => a.Id))})");
        var todas = FicharioDeInsignias.NovasParaVirar(["no-fim"], ["no-fim"], null, -1);
        Exige(todas.Count == 1 && todas[0].Id == "no-fim" && todas[0].Posicao == i, "\"virar todas\" também aponta o mesmo bolso");
        // quem tem a secreta a vê no lugar dela, e o índice continua batendo
        var com = FicharioDeInsignias.Bolsos(["no-fim", "no-meio-secreta"], ["no-fim"], null);
        var j = com.ToList().FindIndex(b => b.Estado == EstadoDoBolso.Nova);
        var alvosCom = FicharioDeInsignias.NovasParaVirar(["no-fim", "no-meio-secreta"], ["no-fim"], null, j);
        Exige(alvosCom.Count == 1 && alvosCom[0].Id == "no-fim" && j == i + 1, "com a secreta possuída o bolso da nova anda um lugar e o clique ainda acerta");
    }
    finally { FonteDeInsignias.Atual = antiga; }
});

Caso("fichario-conquista-tem-dica", () =>
{
    foreach (var x in CatalogoDoFichario.Entradas)
    {
        if (x.Tipo == TipoDeEntrada.Conquista) Exige(!string.IsNullOrWhiteSpace(x.Dica) && x.Dica!.Length <= 80, $"a conquista {x.Id} precisa de uma dica curta");
        else Exige(x.Dica == null, $"só a conquista tem dica ({x.Id})");
    }
    Exige(CatalogoDoFichario.Entradas.Any(x => x.Tipo == TipoDeEntrada.Conquista) && CatalogoDoFichario.Entradas.Any(x => x.Tipo == TipoDeEntrada.Especial), "o catálogo tem vagas de conquista e especiais");
    Exige(FicharioDeInsignias.Bolsos([], null, null).Where(b => b.Estado == EstadoDoBolso.Faltando).All(b => !string.IsNullOrWhiteSpace(b.Dica)), "todo bolso que falta leva a dica");
});

Caso("fichario-estados-dos-bolsos", () =>
{
    string conv = CatalogoDeInsignias.MumuConvencida, shiny = CatalogoDeInsignias.MumuBrilhante;
    var vazio = FicharioDeInsignias.Bolsos([], null, null);
    Exige(vazio.Count == CatalogoDoFichario.Entradas.Count && vazio.All(b => b.Estado != EstadoDoBolso.Coletada && b.Estado != EstadoDoBolso.Nova), "sem nada: nenhum bolso guardado nem novo");
    Exige(vazio[0].Estado == EstadoDoBolso.Especial && vazio[0].Id == null && vazio[0].Nome == null, "insígnia que a conta não tem aparece como especial, sem nome");
    var tudo = FicharioDeInsignias.Bolsos([conv, shiny], null, conv);
    Exige(tudo[0] is { Estado: EstadoDoBolso.Coletada, Id: "mumu-convencida", EmUso: true } && tudo[1] is { Estado: EstadoDoBolso.Coletada, Id: "mumu-shiny", EmUso: false }, "as duas guardadas, a convencida em uso");
    Exige(tudo[1].Raridade == "unica" && tudo[0].Raridade == "rara", "a raridade vem do catálogo (a Mumu convencida é rara desde a spec 042)");
    var comNova = FicharioDeInsignias.Bolsos([conv, shiny], [shiny], conv);
    Exige(comNova[1].Estado == EstadoDoBolso.Nova, "a insígnia nova ainda não virada fica de costas");
    var coletadas = comNova.Where(b => b.Estado == EstadoDoBolso.Coletada).Select(b => b.Id).ToList();
    Exige(coletadas.SequenceEqual(RevelacaoDeInsignias.Escolhiveis([conv, shiny], [shiny]).Where(CatalogoDeInsignias.Conhece)), "coletada = o mesmo filtro único do app (possuída menos nova)");
    Exige(FicharioDeInsignias.Bolsos([conv, shiny], [shiny], shiny)[1] is { Estado: EstadoDoBolso.Coletada, EmUso: true }, "a que está em uso nunca some, mesmo se o servidor ainda a chama de nova (mesma regra do Perfil)");
    Exige(FicharioDeInsignias.Bolsos(["id-que-o-app-nao-conhece"], null, null).All(b => b.Estado != EstadoDoBolso.Coletada), "id desconhecido não vira bolso");
    Exige(FicharioDeInsignias.Contador(comNova) == "1 de 11" && FicharioDeInsignias.Contador(tudo) == "2 de 11", "contador: guardadas de total, sem contar a nova");
});

Caso("fichario-sem-spoiler-da-insignia-nova", () =>
{
    string conv = CatalogoDeInsignias.MumuConvencida, shiny = CatalogoDeInsignias.MumuBrilhante;
    var bolsos = FicharioDeInsignias.Bolsos([conv, shiny], [shiny], conv);
    var tema = FicharioDeInsignias.Tema(Color.Black, Color.Black, Color.Black, Color.White, Color.Gray, Color.Purple, Color.White);
    // o JSON escapa acento (ú): lê de volta com texto puro, senão "Única" passaria batido na busca
    static string Legivel(string j) => JsonNode.Parse(j)!.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    var json = Legivel(FicharioDeInsignias.Mensagem(bolsos, leve: false, tema));
    foreach (var proibido in new[] { "mumu-shiny", "shiny", "brilhante", "Brilhante", "unica", "Única", "manifest" })
        Exige(!json.Contains(proibido), $"a mensagem do fichário não pode conter \"{proibido}\" enquanto a insígnia nova não virou");
    Exige(json.Contains("manhã"), "a busca vê o texto com acento (o JSON escapa)");
    var msg = JsonNode.Parse(json)!;
    var nova = msg["bolsos"]![1]!.AsObject();
    Exige(nova.Count == 1 && nova["estado"]!.GetValue<string>() == "nova", $"o bolso novo leva só o estado, veio {nova.ToJsonString()}");
    Exige(msg["novas"]!.GetValue<int>() == 1 && msg["coletadas"]!.GetValue<int>() == 1 && msg["contador"]!.GetValue<string>() == "1 de 11" && msg["total"]!.GetValue<int>() == 11, "contagens da mensagem");
    Exige(msg["bolsos"]![0]!["id"]!.GetValue<string>() == conv && msg["bolsos"]![0]!["emUso"]!.GetValue<bool>(), "a coletada leva id e se está em uso");
    Exige(msg["tipo"]!.GetValue<string>() == "fichario" && msg["porPagina"]!.GetValue<int>() == 9 && !msg["leve"]!.GetValue<bool>(), "cabeçalho da mensagem");
    // depois de virar, o mesmo bolso passa a entregar a insígnia
    var virada = Legivel(FicharioDeInsignias.Mensagem(FicharioDeInsignias.Bolsos([conv, shiny], [], conv), false, tema));
    Exige(virada.Contains("mumu-shiny") && virada.Contains("Mumu brilhante"), "virada a insígnia, o bolso mostra id e nome");
    // as vagas que faltam e as especiais também não entregam nenhuma insígnia
    var vazio = Legivel(FicharioDeInsignias.Mensagem(FicharioDeInsignias.Bolsos([], null, null), false, tema));
    Exige(!vazio.Contains("mumu-"), "sem nenhuma insígnia a mensagem não cita nenhum id de insígnia");
    Exige(vazio.Contains(CatalogoDoFichario.TextoEspecial) && vazio.Contains("Transmita por 3 horas seguidas"), "especial e dica de conquista aparecem");
});

Caso("fichario-texto-da-barra-e-miniaturas", () =>
{
    Exige(FicharioDeInsignias.TextoDoItem(0) == "Insígnias" && FicharioDeInsignias.TextoDoItem(1) == "Insígnias · 1 nova" && FicharioDeInsignias.TextoDoItem(3) == "Insígnias · 3 novas", "texto do item da barra: insígnia(s) nova(s), nunca insígnia");
    var shiny = FicharioDeInsignias.Miniatura(CatalogoDeInsignias.MumuBrilhante)!;
    Exige(!shiny["solo"]!.GetValue<bool>() && shiny["urls"]!.AsArray().Count > 0 && shiny["urls"]!.AsArray().All(u => u!.GetValue<string>().StartsWith("/mumu-shiny/")), "a miniatura com insígnia empilha as camadas dela");
    var arqsShiny = shiny["urls"]!.AsArray().Select(u => u!.GetValue<string>()).ToArray();
    Exige(arqsShiny.Any(u => u.EndsWith("/fundo.webp")) && arqsShiny.Any(u => u.EndsWith("/mumu.webp")), "a miniatura da Mumu brilhante é a primeira fase: o fundo e a Mumu de mãos fechadas");
    Exige(!arqsShiny.Any(u => u.EndsWith("/mumu-b.webp") || u.EndsWith("/mini-buraco.webp") || u.EndsWith("/fundo-leve.webp")), "a miniatura não leva a segunda fase (estado B), o mini-buraco nem a imagem estática da lente");
    var conv = FicharioDeInsignias.Miniatura(CatalogoDeInsignias.MumuConvencida)!;
    Exige(!conv["solo"]!.GetValue<bool>() && conv["urls"]!.AsArray().Count > 0 && conv["urls"]!.AsArray().All(u => u!.GetValue<string>().StartsWith("/mumu-convencida/")), "a convencida, rara com camadas desde a spec 042, também empilha as dela; o rosto pequeno só serve a quem não tem camadas (teste da fonte falsa abaixo)");
    Exige(FicharioDeInsignias.Miniatura("nao-existe") == null, "id desconhecido: sem miniatura");
});

Caso("fichario-fonte-de-insignias", () =>
{
    var fonte = FonteDeInsignias.Atual;
    Exige(fonte is FonteEmbutidaDeInsignias, "a fonte de hoje é a embutida (o passo 2 da spec 043 troca)");
    Exige(fonte.Manifesto(CatalogoDeInsignias.MumuBrilhante) is { Length: > 0 } json && JsonNode.Parse(json)?["camadas"] is JsonArray, "manifesto embutido da Mumu brilhante");
    Exige(fonte.Manifesto("nao-existe") == null, "id desconhecido: sem manifesto");
    Exige(fonte.Arquivo(CatalogoDeInsignias.MumuConvencida, FonteEmbutidaDeInsignias.NomeDaMiniatura) is { Length: > 0 }, "miniatura da convencida");
    Exige(fonte.Arquivo("nao-existe", "arquivo.png") == null && fonte.Arquivo(CatalogoDeInsignias.MumuBrilhante, "../x.png") == null, "o que não existe, ou tenta sair da pasta, vem nulo");
    var antiga = FonteDeInsignias.Atual;
    try
    {
        FonteDeInsignias.Atual = new FonteFalsa();
        Exige(FicharioDeInsignias.Miniatura(CatalogoDeInsignias.MumuConvencida)!["urls"]![0]!.GetValue<string>() == "/mumu-convencida/miniatura.png", "o fichário pede os bytes pela interface, não pelo recurso");
        FonteDeInsignias.Atual = new FonteComLuzApagada();
        Exige(FicharioDeInsignias.Miniatura("com-luz")!["urls"]!.AsArray().Select(u => u!.GetValue<string>()).SequenceEqual(["/com-luz/fundo.webp", "/com-luz/laco.webp"]), "a camada que só acende com a luz apagada (\"aceso\") fica fora da miniatura, salvo se o manifesto diz naParada");
        FonteDeInsignias.Atual = new FonteDaMaga();
        var camadasDaMaga = FicharioDeInsignias.Miniatura("mumu-maga")!["urls"]!.AsArray().Select(u => u!.GetValue<string>()).ToArray();
        Exige(camadasDaMaga.SequenceEqual(new[] { "fundo", "livros", "particulas-longe", "mumu", "lacos", "miolo", "anel", "fios", "particulas-perto" }.Select(n => $"/mumu-maga/{n}.webp")), "a imagem parada da Maga leva as 9 camadas na ordem do manifesto, com miolo e laços: " + string.Join(",", camadasDaMaga));
        // a regra da primeira fase, pelo manifesto (sem caso por id): camada com estado "b" (qualquer caixa) e a imagem estática da lente (lente.leve) ficam fora, o resto segue na ordem
        FonteDeInsignias.Atual = new FonteDeDuasFases();
        Exige(FicharioDeInsignias.Miniatura("duas-fases")!["urls"]!.AsArray().Select(u => u!.GetValue<string>()).SequenceEqual(["/duas-fases/fundo.webp", "/duas-fases/mao-a.webp"]), "a miniatura leva só a primeira fase: fora o estado \"b\" (também \"B\"), a imagem estática da lente e a camada que só acende");
    }
    finally { FonteDeInsignias.Atual = antiga; }
});

Caso("fichario-revelacao-so-entrega-o-que-e-novo", () =>
{
    string conv = CatalogoDeInsignias.MumuConvencida, shiny = CatalogoDeInsignias.MumuBrilhante;
    var uma = FicharioDeInsignias.NovasParaVirar([conv, shiny], [shiny], conv, 1);
    Exige(uma.Count == 1 && uma[0] == (1, shiny), "o bolso novo pedido devolve a insígnia dele");
    Exige(FicharioDeInsignias.NovasParaVirar([conv, shiny], [shiny], conv, 0).Count == 0, "bolso de uma guardada: nada sai (clique forjado)");
    Exige(FicharioDeInsignias.NovasParaVirar([conv, shiny], [shiny], conv, 2).Count == 0, "bolso que falta: nada sai");
    Exige(FicharioDeInsignias.NovasParaVirar([conv, shiny], [shiny], conv, 99).Count == 0 && FicharioDeInsignias.NovasParaVirar([conv, shiny], [shiny], conv, -5).Count == 1, "fora do catálogo: nada; negativo é \"todas\" e só traz as novas");
    Exige(FicharioDeInsignias.NovasParaVirar([conv, shiny], [], conv, 1).Count == 0 && FicharioDeInsignias.NovasParaVirar([conv, shiny], null, conv, -1).Count == 0, "já vista (ou sem novas): nada sai");
    Exige(FicharioDeInsignias.NovasParaVirar([conv, shiny], [shiny], shiny, 1).Count == 0, "a que está em uso nunca é nova (mesma regra dos bolsos)");
    Exige(FicharioDeInsignias.NovasParaVirar([], [shiny], null, 1).Count == 0, "nova que a conta nem possui não sai");
    Exige(FicharioDeInsignias.NovasParaVirar(["id-que-o-app-nao-conhece"], ["id-que-o-app-nao-conhece"], null, -1).Count == 0, "id desconhecido não sai");
    var todas = FicharioDeInsignias.NovasParaVirar([shiny, conv], [shiny, conv], null, -1);
    Exige(todas.Select(t => t.Id).SequenceEqual([conv, shiny]) && todas.Select(t => t.Posicao).SequenceEqual([0, 1]), "várias novas: uma de cada vez, da mais comum para a melhor, com o bolso de cada uma");
    Exige(todas.Select(t => RevelacaoDeInsignias.Posicao(t.Id)).SequenceEqual(todas.Select(t => RevelacaoDeInsignias.Posicao(t.Id)).Order()), "a ordem segue a raridade da janela de revelação");
});

Caso("fichario-revelacao-mensagem-e-vista", () =>
{
    string conv = CatalogoDeInsignias.MumuConvencida, shiny = CatalogoDeInsignias.MumuBrilhante;
    var item = new ItemDaRevelacao(shiny, "Mumu brilhante", "Rara até entre as estrelas!", "unica", "/mumu-shiny/", null);
    var msg = JsonNode.Parse(FicharioDeInsignias.MensagemDaRevelacao([(1, item)], leve: true))!;
    Exige(msg["tipo"]!.GetValue<string>() == "revelar" && msg["leve"]!.GetValue<bool>(), "tipo e leve da resposta");
    Exige(msg["itens"]!.AsArray().Count == 1 && msg["itens"]![0]!["posicao"]!.GetValue<int>() == 1 && msg["itens"]![0]!["item"]!["id"]!.GetValue<string>() == shiny, "a resposta traz o lugar e a insígnia (primeira vez que a página fica sabendo)");
    Exige(JsonNode.Parse(FicharioDeInsignias.MensagemDaRevelacao([], false))!["itens"]!.AsArray().Count == 0, "pedido recusado: lista vazia");
    var tema = FicharioDeInsignias.Tema(Color.Black, Color.Black, Color.Black, Color.White, Color.Gray, Color.Purple, Color.White);
    var bolsos = FicharioDeInsignias.Bolsos([conv, shiny], [shiny], conv);
    Exige(JsonNode.Parse(FicharioDeInsignias.Mensagem(bolsos, false, tema, leveRevelacao: true))!["leveRevelacao"]!.GetValue<bool>() && !JsonNode.Parse(FicharioDeInsignias.Mensagem(bolsos, false, tema))!["leveRevelacao"]!.GetValue<bool>(), "a mensagem do fichário diz se a revelação é leve");

    var entregues = new HashSet<string> { shiny };
    Exige(FicharioDeInsignias.VistasConfirmadas([shiny], entregues, [shiny]).SequenceEqual([shiny]), "entregue e ainda nova: vira vista");
    Exige(FicharioDeInsignias.VistasConfirmadas([shiny, shiny], entregues, [shiny]).Count == 1, "sem repetir");
    Exige(FicharioDeInsignias.VistasConfirmadas([shiny], new HashSet<string>(), [shiny]).Count == 0, "o que o app não entregou, a página não marca como visto");
    Exige(FicharioDeInsignias.VistasConfirmadas([shiny], entregues, []).Count == 0, "o que já não é novo não é marcado de novo");
    Exige(FicharioDeInsignias.VistasConfirmadas([conv, "x"], entregues, [conv, "x"]).Count == 0, "id inventado ou de outra insígnia não passa");

    Exige(FicharioDeInsignias.PodeUsar(conv, bolsos, new HashSet<string>()), "guardada: pode usar");
    Exige(!FicharioDeInsignias.PodeUsar(shiny, bolsos, new HashSet<string>()), "nova que ainda não virou: não pode usar");
    Exige(FicharioDeInsignias.PodeUsar(shiny, bolsos, entregues), "nova que a página acabou de virar: pode usar");
    Exige(!FicharioDeInsignias.PodeUsar("x", bolsos, entregues), "id inventado: não");
});

Caso("fichario-revelacao-motor-embutido", () =>
{
    var fonte = typeof(InsigniaInterativa).Assembly;
    var nomes = fonte.GetManifestResourceNames();
    foreach (var arq in new[] { "revelacao-insignia.js", "revelacao-insignia.css" })
        Exige(nomes.Any(n => n.EndsWith(arq, StringComparison.OrdinalIgnoreCase)), $"{arq} vai embutido no app (as duas páginas usam o mesmo núcleo)");
});

Caso("fichario-ligado-so-com-a-chave", () =>
{
    var antes = Environment.GetEnvironmentVariable(FicharioDeInsignias.VariavelDeTeste);
    try
    {
        Environment.SetEnvironmentVariable(FicharioDeInsignias.VariavelDeTeste, null);
        Exige(!FicharioDeInsignias.Ligado, "sem a variável o fichário fica desligado");
        Environment.SetEnvironmentVariable(FicharioDeInsignias.VariavelDeTeste, "0");
        Exige(!FicharioDeInsignias.Ligado, "só o valor 1 liga");
    }
    finally { Environment.SetEnvironmentVariable(FicharioDeInsignias.VariavelDeTeste, antes); }
});
// ---- pacotes de insígnias baixados (spec 043, passo 2): catálogo assinado, formato do .pack, cache, fonte e baixador. Sem rede de verdade, sem janela e com pasta temporária.

string PastaTemporaria() { var p = Path.Combine(Path.GetTempPath(), "streemu-pacotes-teste-" + Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(p); return p; }
void ComPasta(Action<string> f) { var p = PastaTemporaria(); try { f(p); } finally { try { Directory.Delete(p, true); } catch { /* o Windows às vezes demora a soltar */ } } }
byte[] Marcado(int n, byte b) { var x = new byte[n]; Array.Fill(x, b); return x; }
byte[] PacoteMumu(byte marca) => PacotesDeTeste.MontarPacote(("manifest.json", Encoding.UTF8.GetBytes("{\"id\":\"mumu-shiny\",\"marca\":" + marca + "}")), ("fundo.webp", Marcado(50, marca)), ("mumu.webp", Marcado(30, marca)));
// em outra thread, pelo mesmo motivo do Obter(): um Control criado nos casos de cima instala o contexto do WinForms na thread principal e o await que volta para ela travaria
T EsperaNoPool<T>(Func<Task<T>> f) => Espera(Task.Run(f));
T Espera<T>(Task<T> t) { if (!t.Wait(TimeSpan.FromSeconds(20))) throw new Exception("tempo esgotado"); return t.Result; }
EntradaDoCatalogo Entr(string id, byte[] pacote) => new(id, CatalogoDeInsignias.RaridadeDaInsignia.Rara, "Nome " + id, "Frase " + id, false, false, null, PacoteDeInsignia.Sha256(pacote), pacote.Length, null);

Caso("pacotes-catalogo-assinado-valido", () =>
{
    var (privada, publica) = PacotesDeTeste.NovoPar();
    using var chave = CatalogoAssinado.ChaveDe(publica) ?? throw new Exception("a chave pública de teste deveria abrir");
    var pacote = PacoteMumu(1);
    var entradas = new[]
    {
        PacotesDeTeste.Entrada("mumu-shiny", "única", pacote, acesso: "bilhete"),
        PacotesDeTeste.Entrada("coisa-livre", "rara", null),
        PacotesDeTeste.Entrada("coisa-nova", "mitica", null), // raridade que este app não conhece
    };
    var cat = CatalogoAssinado.Ler(PacotesDeTeste.Assinar(PacotesDeTeste.Carga(42, entradas), privada), chave, out var motivo) ?? throw new Exception("catálogo válido recusado: " + motivo);
    Exige(cat.Versao == 42 && cat.Insignias.Count == 3, $"versão e quantidade: {cat.Versao}/{cat.Insignias.Count}");
    var m = cat.Insignias[0];
    Exige(m.Id == "mumu-shiny" && m.Raridade == CatalogoDeInsignias.RaridadeDaInsignia.Unica && m.ExigeBilhete && m.PacoteSha == PacoteDeInsignia.Sha256(pacote) && m.PacoteTamanho == pacote.Length, "campos da primeira entrada");
    Exige(!cat.Insignias[1].ExigeBilhete && cat.Insignias[1].Raridade == CatalogoDeInsignias.RaridadeDaInsignia.Rara, "livre e rara");
    Exige(cat.Insignias[2].Raridade == null, "raridade desconhecida vira nula, sem derrubar o catálogo");
});
Caso("pacotes-catalogo-carga-adulterada", () =>
{
    var (privada, publica) = PacotesDeTeste.NovoPar();
    using var chave = CatalogoAssinado.ChaveDe(publica)!;
    var envelope = PacotesDeTeste.Assinar(PacotesDeTeste.Carga(1, PacotesDeTeste.Entrada("a-b", "comum", null, nome: "Nome original")), privada);
    var adulterado = envelope.Replace("Nome original", "Nome trocado!");
    Exige(adulterado != envelope, "o teste deveria ter mexido na carga");
    Exige(CatalogoAssinado.Ler(adulterado, chave, out var motivo) == null && motivo!.Contains("assinatura"), $"carga adulterada deveria ser recusada pela assinatura, veio: {motivo}");
});
Caso("pacotes-catalogo-assinatura-adulterada-ou-chave-errada", () =>
{
    var (privada, publica) = PacotesDeTeste.NovoPar();
    using var chave = CatalogoAssinado.ChaveDe(publica)!;
    var envelope = PacotesDeTeste.Assinar(PacotesDeTeste.Carga(1, PacotesDeTeste.Entrada("a-b", "comum", null)), privada);
    var no = JsonNode.Parse(envelope)!.AsObject();
    var assinatura = no["assinatura"]!.GetValue<string>();
    no["assinatura"] = (assinatura[0] == 'A' ? 'B' : 'A') + assinatura[1..];
    Exige(CatalogoAssinado.Ler(no.ToJsonString(), chave, out _) == null, "assinatura adulterada deveria ser recusada");
    no["assinatura"] = "curta";
    Exige(CatalogoAssinado.Ler(no.ToJsonString(), chave, out _) == null, "assinatura de tamanho errado deveria ser recusada");
    var (_, outraPublica) = PacotesDeTeste.NovoPar();
    using var outra = CatalogoAssinado.ChaveDe(outraPublica)!;
    Exige(CatalogoAssinado.Ler(envelope, outra, out _) == null, "chave de outro par deveria recusar");
    Exige(CatalogoAssinado.ChaveDe("") == null && CatalogoAssinado.ChaveDe("isto não é base64") == null && CatalogoAssinado.ChaveDe(null) == null, "chave vazia ou torta = sem catálogo");
    foreach (var torto in new[] { "", "{", "[]", "{\"formato\":1}", "{\"formato\":1,\"assinatura\":5,\"carga\":{}}" })
        Exige(CatalogoAssinado.Ler(torto, chave, out _) == null, $"envelope torto \"{torto}\" deveria dar nulo sem lançar");
});
Caso("pacotes-catalogo-formato-futuro-e-ignorado", () =>
{
    var (privada, publica) = PacotesDeTeste.NovoPar();
    using var chave = CatalogoAssinado.ChaveDe(publica)!;
    var envelope = JsonNode.Parse(PacotesDeTeste.Assinar(PacotesDeTeste.Carga(1, PacotesDeTeste.Entrada("a-b", "comum", null)), privada))!.AsObject();
    envelope["formato"] = 2;
    Exige(CatalogoAssinado.Ler(envelope.ToJsonString(), chave, out _) == null, "formato de envelope desconhecido: ignorado");
    var cargaFutura = new JsonObject { ["formato"] = 2, ["versao"] = 9, ["insignias"] = new JsonArray() }.ToJsonString();
    Exige(CatalogoAssinado.Ler(PacotesDeTeste.Assinar(cargaFutura, privada), chave, out _) == null, "formato de carga desconhecido: ignorado");
});
Caso("pacotes-raridade-unica-com-e-sem-acento", () =>
{
    Exige(CatalogoAssinado.ParaRaridade("única") == CatalogoDeInsignias.RaridadeDaInsignia.Unica && CatalogoAssinado.ParaRaridade("unica") == CatalogoDeInsignias.RaridadeDaInsignia.Unica, "única e unica");
    Exige(CatalogoAssinado.ParaRaridade("ultrarara") == CatalogoDeInsignias.RaridadeDaInsignia.Ultrarara && CatalogoAssinado.ParaRaridade("comum") == CatalogoDeInsignias.RaridadeDaInsignia.Comum && CatalogoAssinado.ParaRaridade("incomum") == CatalogoDeInsignias.RaridadeDaInsignia.Incomum, "as outras");
    Exige(CatalogoAssinado.ParaRaridade("lendaria") == null && CatalogoAssinado.ParaRaridade("") == null && CatalogoAssinado.ParaRaridade(null) == null, "desconhecida = nula");
});
Caso("pacotes-catalogo-pacote-grande-demais-e-pulado", () =>
{
    var (privada, publica) = PacotesDeTeste.NovoPar();
    using var chave = CatalogoAssinado.ChaveDe(publica)!;
    var grande = PacotesDeTeste.Entrada("grande", "rara", null);
    grande["pacote"]!["tamanho"] = PacoteDeInsignia.Limite + 1;
    var cat = CatalogoAssinado.Ler(PacotesDeTeste.Assinar(PacotesDeTeste.Carga(1, grande, PacotesDeTeste.Entrada("ok-ok", "rara", null)), privada), chave, out _)!;
    Exige(cat.Insignias.Select(i => i.Id).SequenceEqual(["ok-ok"]), "a entrada com pacote acima de 4 MB não entra");
});
Caso("pacotes-pacote-leitura-de-arquivo", () =>
{
    var bytes = PacoteMumu(7);
    var pacote = PacoteDeInsignia.Ler(bytes, out var motivo) ?? throw new Exception("pacote bom recusado: " + motivo);
    Exige(pacote.Nomes.OrderBy(n => n).SequenceEqual(["fundo.webp", "manifest.json", "mumu.webp"]), "nomes do índice");
    Exige(pacote.Arquivo("fundo.webp")!.SequenceEqual(Marcado(50, 7)) && pacote.Arquivo("mumu.webp")!.SequenceEqual(Marcado(30, 7)), "bytes de cada arquivo");
    Exige(Encoding.UTF8.GetString(pacote.Arquivo("manifest.json")!).Contains("mumu-shiny"), "manifesto");
    var copia = pacote.Arquivo("fundo.webp")!; copia[0] = 99;
    Exige(pacote.Arquivo("fundo.webp")![0] == 7, "quem lê recebe uma cópia: o pacote em memória não muda");
    Exige(pacote.Arquivo("nao-existe.webp") == null && pacote.Arquivo("../fundo.webp") == null, "arquivo ausente ou nome torto = nulo");
});
Caso("pacotes-pacote-torto-nunca-abre", () =>
{
    var bom = PacoteMumu(1);
    Exige(PacoteDeInsignia.Ler(null, out _) == null && PacoteDeInsignia.Ler([], out _) == null && PacoteDeInsignia.Ler(Marcado(20, 0), out _) == null, "vazio e torto");
    var marca = (byte[])bom.Clone(); marca[0] = (byte)'X';
    Exige(PacoteDeInsignia.Ler(marca, out _) == null, "marca errada");
    var indice = (byte[])bom.Clone(); BinaryPrimitives.WriteUInt32LittleEndian(indice.AsSpan(4), uint.MaxValue);
    Exige(PacoteDeInsignia.Ler(indice, out _) == null, "índice fora dos limites");
    var fora = PacotesDeTeste.MontarPacote(("a.webp", Marcado(10, 1)));
    var texto = Encoding.UTF8.GetString(fora, 8, (int)BinaryPrimitives.ReadUInt32LittleEndian(fora.AsSpan(4)));
    var torto = Encoding.UTF8.GetBytes(texto.Replace("\"tam\":10", "\"tam\":99")); // mesmo tamanho de texto: o índice continua do tamanho declarado
    var bytesTortos = fora.ToArray(); torto.CopyTo(bytesTortos, 8);
    Exige(PacoteDeInsignia.Ler(bytesTortos, out _) == null, "arquivo que sai da área de dados");
    var nomeRuim = PacotesDeTeste.MontarPacote(("aaaaaa", Marcado(5, 1)));
    var textoRuim = Encoding.UTF8.GetString(nomeRuim, 8, (int)BinaryPrimitives.ReadUInt32LittleEndian(nomeRuim.AsSpan(4))).Replace("aaaaaa", "../x.w");
    var bytesRuins = nomeRuim.ToArray(); Encoding.UTF8.GetBytes(textoRuim).CopyTo(bytesRuins, 8);
    Exige(PacoteDeInsignia.Ler(bytesRuins, out _) == null, "nome com .. no índice");
});
Caso("pacotes-pacote-maior-que-4mb-recusado", () =>
{
    var grande = new byte[PacoteDeInsignia.Limite + 1];
    Encoding.ASCII.GetBytes("SMP1").CopyTo(grande, 0);
    Exige(PacoteDeInsignia.Ler(grande, out var motivo) == null && motivo!.Contains("4 MB"), $"pacote maior que 4 MB: {motivo}");
    ComPasta(pasta =>
    {
        var cache = new CacheDePacotes(pasta);
        Exige(!cache.Gravar(PacoteDeInsignia.Sha256(grande), grande), "o cache recusa gravar maior que 4 MB, mesmo com o hash certo");
        Exige(cache.Hashes().Count == 0, "nada ficou no disco");
    });
});
Caso("pacotes-nome-de-arquivo-so-minusculas-numeros-ponto-hifen-sublinhado", () =>
{
    foreach (var bom in new[] { "fundo.webp", "foil-estrelas.webp", "a_b.png", "manifest.json", "0.png" }) Exige(PacoteDeInsignia.NomeValido(bom), $"\"{bom}\" deveria valer");
    foreach (var ruim in new[] { "", "..", "a..b", "../a", "a/b", "a\\b", "A.webp", "fundo webp", ".oculto", "-x", "a:b", "é.png", new string('a', 65) }) Exige(!PacoteDeInsignia.NomeValido(ruim), $"\"{ruim}\" deveria ser recusado");
});
Caso("pacotes-cache-grava-le-e-confere-o-hash-de-novo", () => ComPasta(pasta =>
{
    var cache = new CacheDePacotes(pasta);
    var bytes = PacoteMumu(3); var sha = PacoteDeInsignia.Sha256(bytes);
    Exige(!cache.Gravar(new string('0', 64), bytes), "hash que não é o dos bytes: recusado");
    Exige(!cache.Gravar("../fora", bytes), "nome de hash torto: recusado");
    Exige(cache.Gravar(sha, bytes) && cache.Tem(sha) && cache.Ler(sha)!.SequenceEqual(bytes), "grava e lê");
    var caminho = Path.Combine(pasta, sha + ".pack");
    var estragado = (byte[])bytes.Clone(); estragado[^1] ^= 1; // um byte trocado
    File.WriteAllBytes(caminho, estragado);
    Exige(cache.Ler(sha) == null, "arquivo com um byte trocado não passa na releitura do hash");
    Exige(!File.Exists(caminho) && !cache.Tem(sha), "o arquivo estragado é apagado (o baixador busca de novo)");
}));
Caso("pacotes-cache-cheio-despeja-o-menos-usado", () => ComPasta(pasta =>
{
    var cache = new CacheDePacotes(pasta, limiteTotal: 250);
    var a = Marcado(100, 1); var b = Marcado(100, 2); var c = Marcado(100, 3); var d = Marcado(100, 4);
    string sa = PacoteDeInsignia.Sha256(a), sb = PacoteDeInsignia.Sha256(b), sc = PacoteDeInsignia.Sha256(c), sd = PacoteDeInsignia.Sha256(d);
    Exige(cache.Gravar(sa, a) && cache.Gravar(sb, b), "dois cabem");
    File.SetLastWriteTimeUtc(Path.Combine(pasta, sa + ".pack"), DateTime.UtcNow.AddHours(-3));
    File.SetLastWriteTimeUtc(Path.Combine(pasta, sb + ".pack"), DateTime.UtcNow.AddHours(-2));
    Exige(cache.Gravar(sc, c), "o terceiro entra");
    Exige(!cache.Tem(sa) && cache.Tem(sb) && cache.Tem(sc), "saiu o mais antigo (a), ficaram b e c");
    File.SetLastWriteTimeUtc(Path.Combine(pasta, sb + ".pack"), DateTime.UtcNow.AddHours(-2));
    File.SetLastWriteTimeUtc(Path.Combine(pasta, sc + ".pack"), DateTime.UtcNow.AddHours(-4)); // c é o mais antigo, mas está em uso
    Exige(cache.Gravar(sd, d, protegidos: [sc]) && cache.Tem(sc) && !cache.Tem(sb) && cache.Tem(sd), "o protegido (em uso) fica, mesmo o mais antigo; saiu b");
}));
Caso("pacotes-catalogo-versao-menor-recusada-igual-e-maior-aceitas", () => ComPasta(pasta =>
{
    var (privada, publica) = PacotesDeTeste.NovoPar();
    string Env(long v) => PacotesDeTeste.Assinar(PacotesDeTeste.Carga(v, PacotesDeTeste.Entrada("a-b", "comum", null, nome: "Versão " + v)), privada);
    var cache = new CacheDePacotes(pasta);
    var fonte = new FonteDePacotesDeInsignias(new FonteEmbutidaDeInsignias(), cache, CatalogoAssinado.ChaveDe(publica));
    Exige(fonte.AplicarCatalogo(Env(10)) && fonte.CatalogoAtual!.Versao == 10, "a primeira vale");
    Exige(!fonte.AplicarCatalogo(Env(9)) && fonte.CatalogoAtual!.Versao == 10, "versão menor (replay de catálogo antigo) é recusada e o último aceito segue");
    Exige(fonte.AplicarCatalogo(Env(10)), "versão igual é o mesmo catálogo: aceita");
    Exige(fonte.AplicarCatalogo(Env(11)) && fonte.CatalogoAtual!.Versao == 11, "versão maior vale");
    // a maior versão fica em disco à parte: apagar a cópia do catálogo e reabrir o app não deixa o replay passar
    File.Delete(Path.Combine(pasta, "catalogo.json"));
    var depois = new FonteDePacotesDeInsignias(new FonteEmbutidaDeInsignias(), new CacheDePacotes(pasta), CatalogoAssinado.ChaveDe(publica));
    Exige(!depois.AplicarCatalogo(Env(10)) && depois.CatalogoAtual == null, "depois de reabrir, a 10 continua recusada");
    Exige(depois.AplicarCatalogo(Env(11)), "e a 11 volta a valer");
}));
Caso("pacotes-fonte-sem-chave-ou-sem-catalogo-e-tudo-embutido", () => ComPasta(pasta =>
{
    var embutida = new FonteEmbutidaDeInsignias();
    var semChave = new FonteDePacotesDeInsignias(embutida, new CacheDePacotes(pasta), null);
    Exige(!semChave.AplicarCatalogo("{}") && semChave.CatalogoAtual == null && !semChave.TemChave, "sem chave nada vale");
    Exige(semChave.Catalogo().Select(i => i.Id).SequenceEqual(embutida.Catalogo().Select(i => i.Id)), "a lista é a embutida");
    Exige(semChave.Arquivo("mumu-shiny", "fundo.webp") is { Length: > 0 } && semChave.Manifesto("mumu-shiny") == embutida.Manifesto("mumu-shiny"), "arte e manifesto embutidos");
    var (_, publica) = PacotesDeTeste.NovoPar();
    var semCatalogo = new FonteDePacotesDeInsignias(embutida, new CacheDePacotes(pasta), CatalogoAssinado.ChaveDe(publica));
    semCatalogo.CarregarDoCache();
    Exige(semCatalogo.CatalogoAtual == null && semCatalogo.Arquivo("mumu-shiny", "fundo.webp") is { Length: > 0 }, "chave mas sem catálogo no cache: tudo embutido");
}));
Caso("pacotes-fonte-usa-o-pacote-e-cai-na-embutida-sem-ele", () => ComPasta(pasta =>
{
    var (privada, publica) = PacotesDeTeste.NovoPar();
    var embutida = new FonteEmbutidaDeInsignias();
    var cache = new CacheDePacotes(pasta);
    var pacote = PacoteMumu(9);
    var carga = PacotesDeTeste.Carga(5,
        PacotesDeTeste.Entrada("mumu-shiny", "única", pacote),
        PacotesDeTeste.Entrada("mumu-convencida", "comum", null), // no catálogo, mas sem pacote no cache
        PacotesDeTeste.Entrada("so-no-catalogo", "rara", null));
    var fonte = new FonteDePacotesDeInsignias(embutida, cache, CatalogoAssinado.ChaveDe(publica));
    Exige(fonte.AplicarCatalogo(PacotesDeTeste.Assinar(carga, privada)), "catálogo aplicado");
    var embutidoFundo = embutida.Arquivo("mumu-shiny", "fundo.webp")!;
    Exige(fonte.Arquivo("mumu-shiny", "fundo.webp")!.SequenceEqual(embutidoFundo), "sem o pacote no cache, a arte é a embutida");
    Exige(fonte.ImpressaoDaArte() == "", "sem pacote aberto a impressão da arte é vazia");
    Exige(!fonte.CarregarPacote(PacoteDeInsignia.Sha256(pacote)), "pacote que não está no cache: falso");
    cache.Gravar(PacoteDeInsignia.Sha256(pacote), pacote);
    Exige(fonte.CarregarPacote(PacoteDeInsignia.Sha256(pacote)) && fonte.TemNaMemoria(PacoteDeInsignia.Sha256(pacote)), "pacote do cache carrega");
    Exige(fonte.Arquivo("mumu-shiny", "fundo.webp")!.SequenceEqual(Marcado(50, 9)), "agora a arte vem do pacote");
    Exige(fonte.ImpressaoDaArte().Contains("mumu-shiny=" + PacoteDeInsignia.Sha256(pacote)) && !fonte.ImpressaoDaArte().Contains("mumu-convencida"), "a impressão da arte (o que faz a página reler) tem o hash do pacote aberto e só dos que têm pacote");
    Exige(fonte.Manifesto("mumu-shiny")!.Contains("\"marca\":9"), "o manifesto também");
    Exige(fonte.Arquivo("mumu-shiny", "nao-existe.webp") == null, "arquivo que o pacote não tem: nulo (não mistura com a arte velha)");
    Exige(fonte.Arquivo("mumu-convencida", "arte.png") == null ? embutida.Arquivo("mumu-convencida", "arte.png") == null : fonte.Arquivo("mumu-convencida", "arte.png")!.SequenceEqual(embutida.Arquivo("mumu-convencida", "arte.png")!), "insígnia sem pacote válido continua na embutida");
    var lista = fonte.Catalogo();
    Exige(lista.First(i => i.Id == "mumu-shiny").Raridade == CatalogoDeInsignias.RaridadeDaInsignia.Unica, "a raridade do catálogo vale para a que tem pacote");
    Exige(lista.First(i => i.Id == "mumu-convencida").Raridade == CatalogoDeInsignias.RaridadeDaInsignia.Rara, "sem pacote, vale a da reserva (rara, desde a carta em camadas)");
    Exige(lista.Any(i => i.Id == "so-no-catalogo" && i.Raridade == null), "insígnia só do catálogo entra sem insígnia grande até o pacote chegar");
}));
Caso("pacotes-fonte-abre-do-cache-sem-rede-e-recusa-pacote-estragado", () => ComPasta(pasta =>
{
    var (privada, publica) = PacotesDeTeste.NovoPar();
    var cache = new CacheDePacotes(pasta);
    var pacote = PacoteMumu(4); var sha = PacoteDeInsignia.Sha256(pacote);
    cache.Gravar(sha, pacote);
    cache.GravarCatalogo(PacotesDeTeste.Assinar(PacotesDeTeste.Carga(5, PacotesDeTeste.Entrada("mumu-shiny", "única", pacote)), privada));
    var fonte = new FonteDePacotesDeInsignias(new FonteEmbutidaDeInsignias(), new CacheDePacotes(pasta), CatalogoAssinado.ChaveDe(publica));
    fonte.CarregarDoCache();
    Exige(fonte.Arquivo("mumu-shiny", "fundo.webp")!.SequenceEqual(Marcado(50, 4)), "reaberto sem rede, o app lê o catálogo e o pacote do cache");
    // o disco estraga o pacote: a releitura do hash não passa, o pacote não entra na memória e a arte volta a ser a embutida
    var bytes = File.ReadAllBytes(Path.Combine(pasta, sha + ".pack")); bytes[^1] ^= 1; File.WriteAllBytes(Path.Combine(pasta, sha + ".pack"), bytes);
    var estragada = new FonteDePacotesDeInsignias(new FonteEmbutidaDeInsignias(), new CacheDePacotes(pasta), CatalogoAssinado.ChaveDe(publica));
    estragada.CarregarDoCache();
    Exige(estragada.CatalogoAtual != null && !estragada.TemNaMemoria(sha), "pacote com hash errado não entra na memória");
    Exige(estragada.Arquivo("mumu-shiny", "fundo.webp") is { } f && !f.SequenceEqual(Marcado(50, 4)), "e a arte é a embutida");
    Exige(!File.Exists(Path.Combine(pasta, sha + ".pack")), "o arquivo estragado foi apagado do cache");
}));
Caso("pacotes-fonte-recusa-nome-de-arquivo-invalido", () => ComPasta(pasta =>
{
    var (privada, publica) = PacotesDeTeste.NovoPar();
    var cache = new CacheDePacotes(pasta);
    var pacote = PacoteMumu(2); cache.Gravar(PacoteDeInsignia.Sha256(pacote), pacote);
    var fonte = new FonteDePacotesDeInsignias(new FonteEmbutidaDeInsignias(), cache, CatalogoAssinado.ChaveDe(publica));
    fonte.AplicarCatalogo(PacotesDeTeste.Assinar(PacotesDeTeste.Carga(1, PacotesDeTeste.Entrada("mumu-shiny", "única", pacote)), privada));
    fonte.CarregarPacote(PacoteDeInsignia.Sha256(pacote));
    foreach (var ruim in new[] { "", "../manifest.json", "..", "a/../b", "FUNDO.WEBP", "fundo.webp ", "C:fundo.webp", "motor/pagina.js", new string('a', 80) })
        Exige(fonte.Arquivo("mumu-shiny", ruim) == null && fonte.Arquivo("mumu-convencida", ruim) == null, $"o nome \"{ruim}\" deveria ser recusado");
    Exige(fonte.Arquivo("mumu-shiny", "fundo.webp") != null, "o nome bom passa");
}));

// o baixador, com um transporte de mentira
Caso("pacotes-baixador-baixa-confere-e-guarda", () => ComPasta(pasta =>
{
    var pacote = PacoteMumu(5);
    var entrada = Entr("mumu-shiny", pacote);
    var transporte = new TransporteFalso { Pacotes = { [entrada.PacoteSha] = pacote } };
    var cache = new CacheDePacotes(pasta);
    var baixados = new List<string>();
    using var b = new BaixadorDePacotes(transporte, cache, () => false, e => baixados.Add(e.Id), espera: _ => TimeSpan.Zero, pausa: TimeSpan.FromMilliseconds(10));
    b.Pedir(entrada, "bilhete-x"); b.Pedir(entrada, "bilhete-x"); // o mesmo pacote duas vezes: um download só
    Espera(b.Terminar().ContinueWith(_ => 0));
    Exige(cache.Tem(entrada.PacoteSha) && baixados.SequenceEqual(["mumu-shiny"]), $"deveria estar no cache e avisar uma vez ({baixados.Count})");
    Exige(transporte.Chamadas == 1 && transporte.UltimoBilhete == "bilhete-x", "uma chamada, com o bilhete");
    b.Pedir(entrada, null); Espera(b.Terminar().ContinueWith(_ => 0));
    Exige(transporte.Chamadas == 1, "pacote que já está no cache não baixa de novo");
}));
Caso("pacotes-baixador-hash-errado-e-tres-tentativas", () => ComPasta(pasta =>
{
    var bom = PacoteMumu(5); var entrada = Entr("mumu-shiny", bom);
    var transporte = new TransporteFalso { Pacotes = { [entrada.PacoteSha] = PacoteMumu(6) } }; // o servidor manda outra coisa
    var cache = new CacheDePacotes(pasta);
    using var b = new BaixadorDePacotes(transporte, cache, () => false, _ => throw new Exception("não deveria avisar"), espera: _ => TimeSpan.Zero, pausa: TimeSpan.FromMilliseconds(10));
    b.Pedir(entrada, null); Espera(b.Terminar().ContinueWith(_ => 0));
    Exige(!cache.Tem(entrada.PacoteSha) && transporte.Chamadas == BaixadorDePacotes.Tentativas, $"hash errado nunca entra no cache e tenta {BaixadorDePacotes.Tentativas} vezes (foram {transporte.Chamadas})");
}));
Caso("pacotes-baixador-espera-a-live-menos-a-insignia-nova", () => ComPasta(pasta =>
{
    var p1 = PacoteMumu(1); var p2 = PacoteMumu(2);
    var e1 = Entr("antiga-a", p1); var e2 = Entr("nova-b", p2);
    var transporte = new TransporteFalso { Pacotes = { [e1.PacoteSha] = p1, [e2.PacoteSha] = p2 } };
    var cache = new CacheDePacotes(pasta);
    bool ocupado = true;
    using var b = new BaixadorDePacotes(transporte, cache, () => Volatile.Read(ref ocupado), _ => { }, espera: _ => TimeSpan.Zero, pausa: TimeSpan.FromMilliseconds(10));
    b.MarcarNova("nova-b");
    b.Pedir(e1, null); b.Pedir(e2, null);
    SpinWait.SpinUntil(() => cache.Tem(e2.PacoteSha), TimeSpan.FromSeconds(10));
    Exige(cache.Tem(e2.PacoteSha) && transporte.UltimoDevagar, "a insígnia nova baixa durante a live, devagar");
    Thread.Sleep(150);
    Exige(!cache.Tem(e1.PacoteSha), "a outra espera a live acabar");
    Volatile.Write(ref ocupado, false);
    SpinWait.SpinUntil(() => cache.Tem(e1.PacoteSha), TimeSpan.FromSeconds(10));
    Exige(cache.Tem(e1.PacoteSha), "acabou a live: baixa");
}));
Caso("pacotes-transporte-http-bilhete-e-teto-de-4mb", () =>
{
    string? auth = null;
    var rede = new RedeFalsa((req, _) =>
    {
        auth = req.Headers.Authorization?.ToString();
        var grande = req.RequestUri!.AbsolutePath.Contains(new string('9', 64)); // pacote "grande": 5 MB sem Content-Length
        HttpContent corpo = grande ? new StreamContent(new FluxoSemTamanho(new byte[5 * 1024 * 1024])) : new ByteArrayContent(Marcado(100, 1));
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = corpo });
    });
    using var t = new TransporteHttp("https://exemplo.invalido", rede);
    var ok = EsperaNoPool(() => t.PacoteAsync(new string('1', 64), "sb1.x.y.1.z", false, () => true, CancellationToken.None)).Bytes;
    Exige(ok is { Length: 100 } && auth == "Bearer sb1.x.y.1.z", $"baixa e manda o bilhete ({auth})");
    Exige(EsperaNoPool(() => t.PacoteAsync(new string('9', 64), null, false, () => true, CancellationToken.None)) is { Bytes: null, Repetir: false }, "corpo acima de 4 MB é cortado e recusado (sem repetir), mesmo sem Content-Length");
    Exige(rede.Pedidos.All(p => p.RequestUri!.Host == "exemplo.invalido" && p.RequestUri.AbsolutePath.StartsWith("/pacotes/")), "o endereço é montado pelo app");
    var parou = EsperaNoPool(() => t.PacoteAsync(new string('1', 64), null, false, () => false, CancellationToken.None));
    Exige(parou.Bytes == null && parou.Repetir, "a live começou no meio: abortado");
});
Caso("pacotes-transporte-http-so-rede-e-5xx-repetem", () =>
{
    int status = 200;
    var rede = new RedeFalsa((_, _) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status) { Content = new ByteArrayContent(Marcado(10, 1)) }));
    using var t = new TransporteHttp("https://exemplo.invalido", rede);
    foreach (var (codigo, repete) in new[] { (403, false), (404, false), (429, false), (500, true), (503, true) })
    {
        status = codigo;
        var r = EsperaNoPool(() => t.PacoteAsync(new string('1', 64), null, false, () => true, CancellationToken.None));
        Exige(r.Bytes == null && r.Repetir == repete, $"HTTP {codigo}: repetir deveria ser {repete}");
    }
});
Caso("pacotes-baixador-403-nao-repete-e-5xx-repete", () => ComPasta(pasta =>
{
    var pacote = PacoteMumu(5); var entrada = Entr("mumu-shiny", pacote);
    foreach (var (resp, esperadas) in new[] { (RespostaDoPacote.Desistir, 1), (RespostaDoPacote.Tentar, BaixadorDePacotes.Tentativas) })
    {
        var transporte = new TransporteFalso { Responde = _ => resp };
        using var b = new BaixadorDePacotes(transporte, new CacheDePacotes(pasta), () => false, _ => { }, espera: _ => TimeSpan.Zero, pausa: TimeSpan.FromMilliseconds(10));
        b.Pedir(entrada, "bilhete"); Espera(b.Terminar().ContinueWith(_ => 0));
        Exige(transporte.Chamadas == esperadas, $"{(resp.Repetir ? "falha de rede/5xx" : "403/404/429")}: {esperadas} chamada(s), foram {transporte.Chamadas}");
    }
}));
Caso("pacotes-baixador-bilhete-novo-troca-o-da-fila", () => ComPasta(pasta =>
{
    var pacote = PacoteMumu(5); var entrada = Entr("mumu-shiny", pacote);
    var transporte = new TransporteFalso { Pacotes = { [entrada.PacoteSha] = pacote } };
    bool ocupado = true;
    using var b = new BaixadorDePacotes(transporte, new CacheDePacotes(pasta), () => Volatile.Read(ref ocupado), _ => { }, espera: _ => TimeSpan.Zero, pausa: TimeSpan.FromMilliseconds(10));
    b.Pedir(entrada, "velho"); b.Pedir(entrada, "fresco"); // o pedido já está na fila (a live segura): o bilhete novo toma o lugar do velho
    Volatile.Write(ref ocupado, false);
    SpinWait.SpinUntil(() => transporte.Chamadas > 0, TimeSpan.FromSeconds(10));
    Exige(transporte.UltimoBilhete == "fresco", $"baixou com o bilhete {transporte.UltimoBilhete}");
}));
Caso("pacotes-baixador-descarta-bilhete-vencido-na-fila", () => ComPasta(pasta =>
{
    var pacote = PacoteMumu(5); var entrada = Entr("mumu-shiny", pacote) with { ExigeBilhete = true }; // só pacote de bilhete leva bilhete que vence
    var transporte = new TransporteFalso { Pacotes = { [entrada.PacoteSha] = pacote } };
    bool ocupado = true; var relogio = DateTime.UtcNow;
    using var b = new BaixadorDePacotes(transporte, new CacheDePacotes(pasta), () => Volatile.Read(ref ocupado), _ => { }, espera: _ => TimeSpan.Zero, pausa: TimeSpan.FromMilliseconds(10), agora: () => relogio);
    b.Pedir(entrada, "velho");
    relogio += BaixadorDePacotes.ValidadeDoBilhete + TimeSpan.FromMinutes(1); // a live durou mais que o bilhete
    Thread.Sleep(200); // a fila é conferida a cada pausa, ainda durante a live: o pedido vencido sai antes de a live acabar
    Volatile.Write(ref ocupado, false);
    Thread.Sleep(300);
    Exige(transporte.Chamadas == 0, "bilhete vencido não vai ao servidor (ia tomar 403)");
    b.Pedir(entrada, "fresco");
    SpinWait.SpinUntil(() => transporte.Chamadas > 0, TimeSpan.FromSeconds(10));
    Exige(transporte.UltimoBilhete == "fresco", "o pedido com bilhete fresco entra de novo");
}));
Caso("pacotes-fonte-nao-recarrega-a-cada-arquivo-pedido", () => ComPasta(pasta =>
{
    var pacote = PacoteMumu(5); var (privada, publica) = PacotesDeTeste.NovoPar();
    var recargas = 0;
    var fonte = new FonteDePacotesDeInsignias(new FonteEmbutidaDeInsignias(), new CacheDePacotes(pasta), CatalogoAssinado.ChaveDe(publica), _ => Interlocked.Increment(ref recargas));
    fonte.AplicarCatalogo(PacotesDeTeste.Assinar(PacotesDeTeste.Carga(1, PacotesDeTeste.Entrada("mumu-shiny", "única", pacote)), privada));
    for (int i = 0; i < 20; i++) fonte.Arquivo("mumu-shiny", "fundo.webp"); // a página pede vários arquivos de um pacote que ainda não está no cache
    Exige(recargas == 1, $"uma recarga só dentro do intervalo, foram {recargas}");
}));

// ---- o catálogo REAL publicado em 2026-12-02 (versão 1796243594), gravado como veio do Worker: público, não é segredo. Pega o que o teste com chave própria não pega: a chave embutida,
// o texto com acento e o caminho do download.
byte[] CatalogoReal() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", "catalogo-1796243594.json"));
Caso("pacotes-catalogo-real-confere-com-a-chave-embutida", () =>
{
    using var chave = CatalogoAssinado.ChaveDe(PacotesDeInsignias.ChavePublica) ?? throw new Exception("a chave embutida deveria abrir");
    var cat = CatalogoAssinado.Ler(Encoding.UTF8.GetString(CatalogoReal()), chave, out var motivo) ?? throw new Exception("catálogo real recusado: " + motivo);
    Exige(cat.Versao == 1796243594 && cat.Insignias.Any(e => e.Id == "mumu-convencida"), $"versão e entradas: {cat.Versao}/{cat.Insignias.Count}");
});
Caso("pacotes-catalogo-real-pelo-download-http", () => ComPasta(pasta =>
{
    var corpo = CatalogoReal();
    var rede = new RedeFalsa((_, _) =>
    {
        var resp = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(corpo) };
        resp.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        resp.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"9e4d3cd035f494f37f3d541bef08ef26\"");
        return Task.FromResult(resp);
    });
    using var t = new TransporteHttp("https://exemplo.invalido", rede);
    var r = EsperaNoPool(() => t.CatalogoAsync(null, CancellationToken.None));
    Exige(r.Texto != null && r.Etag == "\"9e4d3cd035f494f37f3d541bef08ef26\"", $"o download devolveu texto e ETag ({r.Texto?.Length})");
    Exige(r.Texto == Encoding.UTF8.GetString(corpo), "o texto baixado é idêntico ao do arquivo");
    using var chave = CatalogoAssinado.ChaveDe(PacotesDeInsignias.ChavePublica);
    var fonte = new FonteDePacotesDeInsignias(new FonteEmbutidaDeInsignias(), new CacheDePacotes(pasta), chave);
    Exige(fonte.AplicarCatalogo(r.Texto), "a fonte deveria aceitar o catálogo real baixado");
    Exige(fonte.CatalogoAtual?.Versao == 1796243594, "versão em uso");
}));

Caso("pacotes-cache-de-outra-chave-e-descartado-e-a-rede-vale", () => ComPasta(pasta =>
{
    // o que aconteceu em campo: sobrou no cache um catálogo assinado por uma chave de TESTE (--gerar-pacote-teste); o app com a chave embutida o recusava a cada abertura ("assinatura não confere")
    var (privadaDeTeste, _) = PacotesDeTeste.NovoPar();
    var cache = new CacheDePacotes(pasta);
    cache.GravarCatalogo(PacotesDeTeste.Assinar(PacotesDeTeste.Carga(1796000000, PacotesDeTeste.Entrada("mumu-shiny", "única", null)), privadaDeTeste));
    using var chave = CatalogoAssinado.ChaveDe(PacotesDeInsignias.ChavePublica);
    var fonte = new FonteDePacotesDeInsignias(new FonteEmbutidaDeInsignias(), cache, chave);
    fonte.CarregarDoCache();
    Exige(fonte.CatalogoAtual == null, "o catálogo de outra chave não vale");
    Exige(cache.LerCatalogo() == null, "a cópia que a chave não confere sai do disco");
    Exige(fonte.AplicarCatalogo(Encoding.UTF8.GetString(CatalogoReal())) && fonte.CatalogoAtual?.Versao == 1796243594, "o catálogo real da rede vale em seguida");
    Exige(cache.LerCatalogo() != null, "e fica guardado para abrir sem rede");
}));

// ---- quando o app lê a posse da conta e o que ele pede (2026-12-02: a primeira leitura saiu antes do login e a seguinte só 15 min depois, sem nada baixado)
var t0 = new DateTime(2026, 12, 2, 21, 0, 0, DateTimeKind.Utc);
var oito = TimeSpan.FromSeconds(8); var quinze = TimeSpan.FromMinutes(15);
Caso("pacotes-compasso-primeira-leitura-espera-a-abertura", () =>
{
    var c = new CompassoDeLeituras();
    Exige(!c.Devida(t0, false, oito, quinze), "o primeiro tique só marca");
    Exige(!c.Devida(t0 + TimeSpan.FromSeconds(7), false, oito, quinze), "antes dos 8 s não lê");
    Exige(c.Devida(t0 + TimeSpan.FromSeconds(9), false, oito, quinze), "depois dos 8 s lê");
    Exige(!c.Devida(t0 + TimeSpan.FromSeconds(10), false, oito, quinze), "e só uma vez");
});
Caso("pacotes-compasso-sem-conta-tenta-de-novo-em-30s-e-nao-em-15-min", () =>
{
    var c = new CompassoDeLeituras();
    c.Devida(t0, false, oito, quinze);
    var lida = t0 + TimeSpan.FromSeconds(9);
    Exige(c.Devida(lida, false, oito, quinze), "primeira leitura");
    c.Antecipar(lida + CompassoDeLeituras.SemConta); // a leitura voltou sem posse (ainda sem login)
    Exige(!c.Devida(lida + TimeSpan.FromSeconds(29), false, oito, quinze), "antes dos 30 s não");
    Exige(c.Devida(lida + TimeSpan.FromSeconds(31), false, oito, quinze), "aos 30 s lê de novo, sem esperar os 15 min");
    c.Antecipar(lida + TimeSpan.FromMinutes(60));
    Exige(!c.Devida(lida + TimeSpan.FromMinutes(5), false, oito, quinze), "Antecipar nunca adia");
});
Caso("pacotes-compasso-login-pede-releitura-sem-martelar-o-servidor", () =>
{
    var c = new CompassoDeLeituras();
    c.Pedir(t0); // antes da primeira leitura: não faz nada, ela já vem
    c.Devida(t0, false, oito, quinze);
    Exige(!c.Devida(t0 + TimeSpan.FromSeconds(2), false, oito, quinze), "o pedido antes da primeira leitura não a antecipou");
    var lida = t0 + TimeSpan.FromSeconds(9);
    Exige(c.Devida(lida, false, oito, quinze), "primeira leitura");
    c.Pedir(lida + TimeSpan.FromSeconds(5)); // o login chegou logo depois da leitura
    Exige(!c.Devida(lida + TimeSpan.FromSeconds(10), false, oito, quinze), "dentro do mínimo entre leituras espera");
    Exige(c.Devida(lida + CompassoDeLeituras.MinimoEntreLeituras + TimeSpan.FromSeconds(1), false, oito, quinze), "passado o mínimo, lê com a conta");
    c.Pedir(lida + TimeSpan.FromMinutes(5)); // o Perfil leu muito depois: lê já no tique seguinte
    Exige(c.Devida(lida + TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1), false, oito, quinze), "pedido depois do mínimo lê logo");
});
Caso("leve-da-casca-web-so-manual-e-som-calado-na-live", () =>
{
    Exige(RevelacaoDeInsignias.LeveDaCascaWeb(true, true), "com a opção ligada o leve vale");
    Exige(!RevelacaoDeInsignias.LeveDaCascaWeb(true, false), "sem a opção nada liga o leve (nem live, nem PC fraco)");
    Exige(!RevelacaoDeInsignias.LeveDaCascaWeb(false, true), "sem as insígnias ligadas a opção não vale");
    Exige(RevelacaoDeInsignias.SomDaCascaWeb(true, false), "fora da live o som que o app permite toca");
    Exige(!RevelacaoDeInsignias.SomDaCascaWeb(true, true), "na live o som do fichário web cala (segurança do áudio)");
    Exige(!RevelacaoDeInsignias.SomDaCascaWeb(false, false), "o app não permitindo, cala");
});
Caso("pacotes-compasso-nao-le-na-live-e-le-ao-acabar", () =>
{
    var c = new CompassoDeLeituras();
    c.Devida(t0, false, oito, quinze);
    Exige(!c.Devida(t0 + TimeSpan.FromMinutes(20), true, oito, quinze), "ocupado: nem o catálogo é lido");
    c.Pedir(t0 + TimeSpan.FromMinutes(20));
    Exige(!c.Devida(t0 + TimeSpan.FromMinutes(21), true, oito, quinze), "o pedido também espera a live");
    Exige(c.Devida(t0 + TimeSpan.FromMinutes(22), false, oito, quinze), "a live acabou: lê na hora");
    Exige(!c.Devida(t0 + TimeSpan.FromMinutes(22), false, oito, quinze, emCurso: true), "uma releitura em andamento não dispara outra");
});
Caso("pacotes-plano-so-o-que-a-conta-tem-e-com-bilhete", () =>
{
    var a = PacoteMumu(1); var b = PacoteMumu(2);
    var shiny = Entr("mumu-shiny", a) with { ExigeBilhete = true }; var livre = Entr("mumu-convencida", b);
    var cat = new CatalogoDePacotes(1, [livre, shiny]);
    var semConta = PacotesDeInsignias.Planejar(cat, new PosseDePacotes([], null, new Dictionary<string, string>()), false);
    Exige(semConta.Pedir.Count == 0 && semConta.SemBilhete.Count == 0, "conta sem itens não baixa nada");
    var semBilhete = PacotesDeInsignias.Planejar(cat, new PosseDePacotes(["mumu-shiny"], "mumu-shiny", new Dictionary<string, string>()), false);
    Exige(semBilhete.Pedir.Count == 0 && semBilhete.SemBilhete.SequenceEqual(["mumu-shiny"]), "tem o item e o servidor não mandou bilhete: avisa e não pede");
    var completo = PacotesDeInsignias.Planejar(cat, new PosseDePacotes(["mumu-convencida", "mumu-shiny"], "mumu-shiny", new Dictionary<string, string> { ["mumu-shiny"] = "bil" }), false);
    Exige(completo.Pedir.Select(p => (p.Entrada.Id, p.Bilhete)).SequenceEqual([("mumu-shiny", "bil"), ("mumu-convencida", (string?)null)]), "a em uso primeiro, e só a de bilhete leva bilhete");
    var deTeste = PacotesDeInsignias.Planejar(cat, null, true);
    Exige(deTeste.Pedir.Count == 2 && deTeste.SemBilhete.Count == 0, "a pasta de teste baixa tudo, sem conta nem bilhete");
});

return falhas == 0 ? 0 : 1;

// Tipos do teste da arte inteira (top-level statements: os tipos vão no fim do arquivo).

// uma rede de mentira que guarda os pedidos que recebeu
sealed class RedeFalsa(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responde) : HttpMessageHandler
{
    public readonly List<HttpRequestMessage> Pedidos = new();
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (Pedidos) Pedidos.Add(request);
        return responde(request, cancellationToken);
    }
}

// um corpo que não diz o tamanho (como um servidor que manda em pedaços): o app tem de parar de ler ao passar do teto
sealed class FluxoSemTamanho(byte[] dados) : Stream
{
    int _pos;
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => _pos; set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) { int n = Math.Min(count, dados.Length - _pos); Array.Copy(dados, _pos, buffer, offset, n); _pos += n; return n; }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>Uma fonte falsa de insígnias para provar que o catálogo só pergunta à fonte.</summary>
sealed class FonteFalsaDoCatalogo : IFonteDeInsignias
{
    public IReadOnlyList<InsigniaDoCatalogo> Catalogo() =>
    [
        new("so-cartao", "Só cartão", "Frase do só cartão.", null),
        new("coisa-nova", "Coisa nova", "Frase da coisa nova.", CatalogoDeInsignias.RaridadeDaInsignia.Rara),
    ];
    public string? Manifesto(string id) => id == "coisa-nova" ? "{\"id\":\"coisa-nova\"}" : null;
    public byte[]? Arquivo(string id, string nome) => null;
}

// um catálogo com uma insígnia comum e uma secreta
sealed class FonteComSecretaDoCatalogo : IFonteDeInsignias
{
    public IReadOnlyList<InsigniaDoCatalogo> Catalogo() =>
    [
        new("so-cartao", "Só cartão", "Frase.", null),
        new("so-secreta", "Só secreta", "Frase.", CatalogoDeInsignias.RaridadeDaInsignia.Rara, null, Secreta: true),
    ];
    public string? Manifesto(string id) => null;
    public byte[]? Arquivo(string id, string nome) => null;
}

// um catálogo com a secreta NO MEIO (entre uma comum e uma ultrarara), para provar que o índice dos bolsos e o do clique andam juntos
sealed class FonteComSecretaNoMeioDoCatalogo : IFonteDeInsignias
{
    public IReadOnlyList<InsigniaDoCatalogo> Catalogo() =>
    [
        new("no-comeco", "No começo", "Frase.", null),
        new("no-meio-secreta", "No meio", "Frase.", CatalogoDeInsignias.RaridadeDaInsignia.Rara, null, Secreta: true),
        new("no-fim", "No fim", "Frase.", CatalogoDeInsignias.RaridadeDaInsignia.Ultrarara),
    ];
    public string? Manifesto(string id) => null;
    public byte[]? Arquivo(string id, string nome) => null;
}

// uma carta do motor Costura com uma camada que só aparece no escuro
sealed class FonteComLuzApagada : IFonteDeInsignias
{
    public IReadOnlyList<InsigniaDoCatalogo> Catalogo() => [new("com-luz", "Com luz", "Frase.", CatalogoDeInsignias.RaridadeDaInsignia.Ultrarara)];
    public string? Manifesto(string id) => id == "com-luz" ? "{\"id\":\"com-luz\",\"camadas\":[{\"arquivo\":\"fundo.webp\"},{\"arquivo\":\"olhos.webp\",\"aceso\":true},{\"arquivo\":\"laco.webp\",\"aceso\":true,\"naParada\":true}]}" : null;
    public byte[]? Arquivo(string id, string nome) => null;
}

// o manifesto de verdade da Mumu Maga (insignias-pacotes/proximas/mumu-maga, ligado ao teste pelo csproj): a imagem parada do fichário tem de levar miolo e laços
sealed class FonteDaMaga : IFonteDeInsignias
{
    public IReadOnlyList<InsigniaDoCatalogo> Catalogo() => [new("mumu-maga", "Mumu Maga", "Frase.", CatalogoDeInsignias.RaridadeDaInsignia.Ultrarara)];
    public string? Manifesto(string id) => id == "mumu-maga" ? File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "mumu-maga-manifest.json")) : null;
    public byte[]? Arquivo(string id, string nome) => null;
}

// uma carta de duas fases: o manifesto traz camada do estado B (em duas caixas), a imagem estática da lente e uma camada só de luz apagada
sealed class FonteDeDuasFases : IFonteDeInsignias
{
    public IReadOnlyList<InsigniaDoCatalogo> Catalogo() => [new("duas-fases", "Duas fases", "Frase.", CatalogoDeInsignias.RaridadeDaInsignia.Ultrarara)];
    public string? Manifesto(string id) => id == "duas-fases" ? "{\"id\":\"duas-fases\",\"camadas\":[{\"arquivo\":\"fundo.webp\"},{\"arquivo\":\"mao-a.webp\",\"estado\":\"a\"},{\"arquivo\":\"mao-b.webp\",\"estado\":\"b\"},{\"arquivo\":\"brilho-b.webp\",\"estado\":\"B\"},{\"arquivo\":\"fundo-leve.webp\"},{\"arquivo\":\"olhos.webp\",\"aceso\":true}],\"lente\":{\"leve\":\"fundo-leve.webp\"}}" : null;
    public byte[]? Arquivo(string id, string nome) => null;
}

// uma fonte de insígnias de mentira: a lista é a embutida, mas só tem a miniatura da convencida
sealed class FonteFalsa : IFonteDeInsignias
{
    public IReadOnlyList<InsigniaDoCatalogo> Catalogo() => new FonteEmbutidaDeInsignias().Catalogo();
    public string? Manifesto(string id) => null;
    public byte[]? Arquivo(string id, string nome) => id == "mumu-convencida" && nome == "miniatura.png" ? [1, 2, 3] : null;
}

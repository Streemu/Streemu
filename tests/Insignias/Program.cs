using System.Net;
using System.Text.Json.Nodes;
using Streemu.Net;
using Streemu.Ui;
using Streemu.Ui.Insignias;
using Streemu.Util;

// Testes da insígnia (spec 042, T7): leitura tolerante do vis, faixa da moldura, cor do nome por tema, bitmaps embutidos e o desenho da insígnia no fim da linha.
// Sem janela (o Control dono nunca é mostrado), rede nem estado salvo. Cada caso imprime "OK    insignias-nome" ou "FALHA insignias-nome : motivo".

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
    Exige(CatalogoDeInsignias.Frase("mumu-shiny") == "Rara até entre as estrelas.", $"frase inesperada: {CatalogoDeInsignias.Frase("mumu-shiny")}");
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
        FonteDeInsignias.Atual = new FonteFalsa();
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
    foreach (var arquivo in new[] { "pagina.html", "pagina.js", "pagina.css", "motor-insignia.js", "motor-insignia.css" }) Exige(InsigniasEmbutidas.LerRecurso($"motor/{arquivo}") is { Length: > 0 }, $"motor/{arquivo} deveria estar dentro do exe");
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
    foreach (var arquivo in new[] { "motor-insignia.css", "pagina.css", "motor-insignia.js", "pagina.js" })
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
// blackwork: amostrado pela regra única do catálogo (Ponto) em 1001 pontos. Num ponto, o que separa a letra do fundo é o melhor entre o preenchimento e o contorno (o contorno
// envolve a letra inteira); e o contorno tem de separar do preenchimento, senão o traço some.
// Exceção do meio (escolha de 2026-12-01, por um degradê suave em vez do corte seco): em volta do meio a letra e o contorno viram o mesmo cinza. Ali só se exige 3:1
// contra os fundos de sempre e o palco, e um piso medido nos de destaque (o NeutralHover escuro chega a ~1,9 bem no meio; aceito). A faixa é fixa: se a regra cheia passar a
// falhar fora dela (o cinza do meio crescer), o teste falha.
const float ExcecaoDe = 0.35f, ExcecaoAte = 0.57f;
const double PisoNoMeioDestaque = 1.85;
var amostrasDoBlackwork = Enumerable.Range(0, 1001).Select(i => i / 1000f).ToArray();
bool NoMeio(float t) => t >= ExcecaoDe && t <= ExcecaoAte;
// pior valor de max(preenchimento, contorno) x fundo e de preenchimento x contorno, fora e dentro da faixa do meio, e a faixa de t onde a regra cheia falha
(double Fora, string OndeFora, double Dentro, string OndeDentro, double InternoFora, float? FalhaDe, float? FalhaAte) PiorBlackwork(string id, bool claro, (Color Cor, string Nome)[] fundos, double alvo)
{
    double fora = 99, dentro = 99, internoFora = 99; string ondeF = "", ondeD = ""; float? de = null, ate = null;
    foreach (float t in amostrasDoBlackwork)
    {
        var (p, c) = CatalogoDeInsignias.Ponto(id, t, claro)!.Value;
        var contorno = c ?? throw new Exception($"{id}: o blackwork deveria ter contorno em t = {t}");
        double interno = Contraste(p, contorno);
        bool falha = interno < 4.5;
        foreach (var (fundo, nome) in fundos)
        {
            double v = Math.Max(Contraste(p, fundo), Contraste(contorno, fundo));
            if (v < alvo) falha = true;
            if (NoMeio(t)) { if (v < dentro) { dentro = v; ondeD = $"{nome}, t={t:0.00}"; } }
            else if (v < fora) { fora = v; ondeF = $"{nome}, t={t:0.00}"; }
        }
        if (!NoMeio(t)) internoFora = Math.Min(internoFora, interno);
        if (falha) { de ??= t; ate = t; }
    }
    return (fora, ondeF, dentro, ondeD, internoFora, de, ate);
}
void ExigeBlackwork(string id, string onde, (Color Cor, string Nome)[] fundos, bool claro, double alvo, double pisoNoMeio)
{
    var r = PiorBlackwork(id, claro, fundos, alvo);
    string faixa = r.FalhaDe == null ? "nenhuma" : $"t {r.FalhaDe:0.000}-{r.FalhaAte:0.000}";
    Console.WriteLine($"      contraste {id,-16} {onde,-17} fora do meio {r.Fora:0.00} ({r.OndeFora}), preenchimento x contorno {r.InternoFora:0.00}; no meio {r.Dentro:0.00} ({r.OndeDentro}); regra cheia falha em {faixa}");
    Exige(r.Fora >= alvo, $"{id} {onde}: {r.Fora:0.00} em {r.OndeFora} fora da faixa do meio (alvo {alvo})");
    Exige(r.InternoFora >= 4.5, $"{id} {onde}: o contorno some no preenchimento fora da faixa do meio ({r.InternoFora:0.00}, alvo 4,5)");
    Exige(r.Dentro >= pisoNoMeio, $"{id} {onde}: {r.Dentro:0.00} em {r.OndeDentro} no meio (piso {pisoNoMeio})");
    Exige(r.FalhaDe == null || (r.FalhaDe >= ExcecaoDe && r.FalhaAte <= ExcecaoAte), $"{id} {onde}: a regra cheia falha em {faixa}, fora da exceção do meio (t {ExcecaoDe}-{ExcecaoAte})");
}
Caso("degrade-contraste-minimo-por-id-e-tema", () =>
{
    foreach (var id in CatalogoDeInsignias.CoresConhecidas)
        foreach (var claro in new[] { true, false })
        {
            var paleta = claro ? ThemePalette.Light : ThemePalette.Dark;
            string tema = claro ? "claro" : "escuro";
            if (CatalogoDeInsignias.Blackwork(id))
            {
                ExigeBlackwork(id, $"{tema} de sempre", FundosDeSempre(paleta, palco: false), claro, 4.5, 3.0);
                ExigeBlackwork(id, $"{tema} destaque", FundosDeDestaque(paleta), claro, 3.0, PisoNoMeioDestaque);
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
        if (CatalogoDeInsignias.Blackwork(id))
        {
            ExigeBlackwork(id, "palco", FundosDeSempre(ThemePalette.Dark, palco: true), false, 4.5, 3.0);
            continue;
        }
        Color esq = CatalogoDeInsignias.Degrade(id, false)?.Esquerda ?? CatalogoDeInsignias.CorDoNome(id, false)!.Value, dir = CatalogoDeInsignias.Degrade(id, false)?.Direita ?? esq;
        double p = PiorContraste(esq, dir, FundosDeSempre(ThemePalette.Dark, palco: true), out _);
        Exige(p >= 4.5, $"{id} no palco: {p:0.00} (alvo 4,5)");
    }
});
Caso("blackwork-contorno-inverso", () =>
{
    // analítico: preenchimento linear entre preto e branco puros; contorno no inverso da ponta do seu lado fora da troca e seguindo a curva dentro dela; só o preto-branco é blackwork
    Exige(CatalogoDeInsignias.Blackwork("preto-branco") && !CatalogoDeInsignias.Blackwork("roxo-degrade") && !CatalogoDeInsignias.Blackwork("lilas") && !CatalogoDeInsignias.Blackwork(null), "só o preto-branco é blackwork");
    Exige(CatalogoDeInsignias.Ponto("roxo-degrade", 0.3f, true) is { Contorno: null } && CatalogoDeInsignias.Ponto("lilas", 0.3f, true) == null, "degradê contínuo não tem contorno; cor sólida não tem ponto");
    float trocaDe = CatalogoDeInsignias.MeioDoBlackwork - CatalogoDeInsignias.TrocaDoBlackwork / 2, trocaAte = CatalogoDeInsignias.MeioDoBlackwork + CatalogoDeInsignias.TrocaDoBlackwork / 2;
    Exige(Math.Abs(trocaDe - 0.41f) < 1e-4 && Math.Abs(trocaAte - 0.59f) < 1e-4, $"a troca do contorno deveria ir de 0,41 a 0,59 (veio {trocaDe}-{trocaAte})");
    foreach (bool claro in new[] { true, false })
    {
        string tema = claro ? "claro" : "escuro";
        Color esq = claro ? Color.FromArgb(0, 0, 0) : Color.FromArgb(255, 255, 255), dir = Color.FromArgb(255 - esq.R, 255 - esq.G, 255 - esq.B);
        int anterior = -1;
        for (int i = 0; i <= 200; i++)
        {
            float t = i / 200f;
            var (p, c) = CatalogoDeInsignias.Ponto("preto-branco", t, claro)!.Value;
            var linear = Entre(esq, dir, t);
            Exige(Math.Abs(p.R - linear.R) <= 1 && p.R == p.G && p.G == p.B, $"{tema}, t = {t}: preenchimento {p}, esperado o degradê linear {linear}");
            var k = c ?? throw new Exception($"{tema}, t = {t}: sem contorno");
            Exige(k.R == k.G && k.G == k.B, $"{tema}, t = {t}: o contorno deveria ser cinza puro ({k})");
            if (t < trocaDe) Exige(k.ToArgb() == CatalogoDeInsignias.Inverso(esq).ToArgb(), $"{tema}, t = {t}: antes da troca o contorno é o inverso da ponta esquerda ({k})");
            else if (t > trocaAte) Exige(k.ToArgb() == CatalogoDeInsignias.Inverso(dir).ToArgb(), $"{tema}, t = {t}: depois da troca o contorno é o inverso da ponta direita ({k})");
            int nivel = claro ? 255 - k.R : k.R; // anda sempre na mesma direção: do inverso da esquerda ao da direita, sem voltar
            Exige(nivel >= anterior, $"{tema}, t = {t}: o contorno voltou na troca ({nivel} < {anterior})");
            anterior = nivel;
            // contorno e preenchimento andam em sentidos opostos: o contorno é sempre o lado contrário do preenchimento, exceto no cinza do meio
            if (!NoMeio(t)) Exige(Contraste(p, k) >= 4.5, $"{tema}, t = {t}: fora do meio preenchimento e contorno deveriam separar ({Contraste(p, k):0.00})");
        }
        Exige(CatalogoDeInsignias.CorDoNome("preto-branco", claro)!.Value.ToArgb() == esq.ToArgb(), $"{tema}: a sólida do mpv deveria ser a parada da esquerda ({esq})");
    }
    // pintado: num fundo cinza médio, a borda de fora de cada letra é o contorno (claro à esquerda no tema claro, escuro à direita) e logo por dentro vem o preenchimento oposto
    var bg = Color.FromArgb(128, 128, 128);
    foreach (bool claro in new[] { true, false })
    {
        using var bmp = PintarNoCinza(new VisualPublico(null, "preto-branco", null, null), claro);
        var (tinta, vermelho, _) = Contar(bmp, null);
        Exige(tinta > 0 && vermelho == 0, $"{(claro ? "claro" : "escuro")}: o nome deveria sair em preto e branco, não na cor padrão");
        int x0 = bmp.Width, x1 = -1, y0 = bmp.Height, y1 = -1;
        for (int y = 0; y < bmp.Height; y++) for (int x = 0; x < bmp.Width; x++) { var c = bmp.GetPixel(x, y); if (Math.Abs(c.R - bg.R) + Math.Abs(c.G - bg.G) + Math.Abs(c.B - bg.B) < 100) continue; x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
        int Sinal(Color c) { int d = c.R + c.G + c.B - 3 * 128; return d > 150 ? 1 : d < -150 ? -1 : 0; } // +1 claro, -1 escuro, 0 perto do fundo ou franja
        // percorre linhas do meio a partir da borda de fora: o primeiro pixel firme é o contorno e, alguns px para dentro, aparece o preenchimento oposto
        int contornoEsperadoEsq = claro ? 1 : -1, achadosEsq = 0, achadosDir = 0, linhas = 0;
        for (int y = y0 + (y1 - y0) / 4; y <= y1 - (y1 - y0) / 4; y += 2)
        {
            linhas++;
            int primeiro = 0, xp = -1; // 0 = ainda não achou
            for (int x = x0; x < x0 + (x1 - x0) / 4 && primeiro == 0; x++) { int s = Sinal(bmp.GetPixel(x, y)); if (s != 0) { primeiro = s; xp = x; } }
            if (primeiro == contornoEsperadoEsq) for (int x = xp; x < xp + 12; x++) if (Sinal(bmp.GetPixel(x, y)) == -primeiro) { achadosEsq++; break; }
            primeiro = 0;
            for (int x = x1; x > x1 - (x1 - x0) / 4 && primeiro == 0; x--) { int s = Sinal(bmp.GetPixel(x, y)); if (s != 0) { primeiro = s; xp = x; } }
            if (primeiro == -contornoEsperadoEsq) for (int x = xp; x > xp - 12; x--) if (Sinal(bmp.GetPixel(x, y)) == -primeiro) { achadosDir++; break; }
        }
        Exige(achadosEsq * 2 > linhas && achadosDir * 2 > linhas, $"{(claro ? "claro" : "escuro")}: contorno inverso por fora do preenchimento em {achadosEsq}/{linhas} linhas à esquerda e {achadosDir}/{linhas} à direita");
    }
});
Caso("degrade-ids-e-cor-solida-para-o-mpv", () =>
{
    foreach (var id in new[] { "roxo-degrade", "rosa-degrade", "dourado-degrade", "preto-branco" })
    {
        Exige(CatalogoDeInsignias.ConheceCor(id), $"{id} deveria ser conhecida");
        var d = CatalogoDeInsignias.Degrade(id, true);
        Exige(d != null && d.Value.Esquerda != d.Value.Direita, $"{id} deveria ter duas paradas diferentes");
        Exige(CatalogoDeInsignias.CorDoNome(id, true) == d!.Value.Esquerda && CatalogoDeInsignias.CorDoNome(id, false) == CatalogoDeInsignias.Degrade(id, false)!.Value.Esquerda, $"{id}: a cor sólida (mpv) deveria ser a parada da esquerda de cada tema");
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
    // o blackwork tem o contorno por fora da letra: a tinta pode crescer até a espessura dele (1/18 do em, arredondada para cima) mais 1 px de antialias, e só nele
    int folgaDoContorno = (int)Math.Ceiling(Math.Max(0.6, fonte.SizeInPoints * 96 / 72.0 / 18)) + 1;
    foreach (var id in new[] { "roxo-degrade", "preto-branco" })
        foreach (var (nome, largura) in new[] { ("Amigo 3", 200), ("NomeMuitoLongoDeTesteParaCortarNaLinha", 140) })
        {
            var degrade = new VisualPublico(null, id, null, null);
            int fh = CatalogoDeInsignias.Blackwork(id) ? folgaDoContorno : 0;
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
    var v = new VisualPublico(null, "rosa-degrade", null, null);
    using var vivo = Pintar("Amigo 3", 200, v);
    using var apagado = Pintar("Amigo 3", 200, v, offline: true);
    int Soma(Bitmap b) { long t = 0; for (int x = 0; x < b.Width; x++) for (int y = 0; y < b.Height; y++) { var c = b.GetPixel(x, y); t += 765 - (c.R + c.G + c.B); } return (int)(t / 1000); }
    Exige(Soma(apagado) < Soma(vivo) * 0.8, $"offline deveria ter bem menos tinta que online ({Soma(apagado)} x {Soma(vivo)})");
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
    foreach (var id in new[] { "roxo-degrade", "rosa-degrade", "dourado-degrade", "preto-branco" })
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
        && CatalogoDeInsignias.NomeDaCor("dourado-degrade") == "Dourado" && CatalogoDeInsignias.NomeDaCor("preto-branco") == "Preto e branco", "os nomes combinados");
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
sealed class FonteFalsa : IFonteDeInsignias
{
    public IReadOnlyList<InsigniaDoCatalogo> Catalogo() =>
    [
        new("so-cartao", "Só cartão", "Frase do só cartão.", null),
        new("coisa-nova", "Coisa nova", "Frase da coisa nova.", CatalogoDeInsignias.RaridadeDaInsignia.Rara),
    ];
    public string? Manifesto(string id) => id == "coisa-nova" ? "{\"id\":\"coisa-nova\"}" : null;
    public byte[]? Arquivo(string id, string nome) => null;
}

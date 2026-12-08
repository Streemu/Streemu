using Streemu.Ui;

// Testes de "quem está assistindo" no selo (spec 040): conta da pilha, tamanho por monitor e o tempo de entrada e saída. Sem janela, rede nem estado salvo;
// relógio de mentira. Cada caso imprime "OK    quemassiste-nome" ou "FALHA quemassiste-nome : motivo".

int falhas = 0;
void Caso(string nome, Action f)
{
    try { f(); Console.WriteLine("OK    quemassiste-" + nome); }
    catch (Exception e) { falhas++; Console.WriteLine($"FALHA quemassiste-{nome} : {e.Message}"); }
}
void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }
BadgeViewer V(string nome) => new(nome.ToLowerInvariant(), nome, null);
var t0 = new DateTime(2026, 11, 30, 20, 0, 0, DateTimeKind.Utc);

Caso("pilha-cabe-ate-5", () =>
{
    foreach (int n in new[] { 0, 1, 3, 5 }) { var s = LiveViewersLayout.Fit(n); Exige(s.Photos == n && s.Extra == 0, $"{n} pessoas: esperado {n} fotos e sem +K, veio {s.Photos} e +{s.Extra}"); }
});
Caso("pilha-6-ou-mais-vira-4-e-mais-K", () =>
{
    foreach (var (n, extra) in new[] { (6, 2), (8, 4), (16, 12) }) { var s = LiveViewersLayout.Fit(n); Exige(s.Photos == 4 && s.Extra == extra, $"{n} pessoas: esperado 4 fotos e +{extra}, veio {s.Photos} e +{s.Extra}"); }
});
Caso("largura-nao-cresce-depois-de-5-espacos", () =>
{
    Exige(LiveViewersLayout.DarkPartWidthDp(LiveViewersLayout.Fit(0)) == 0, "sem ninguém a parte escura não aparece");
    Exige(LiveViewersLayout.DarkPartWidthDp(LiveViewersLayout.Fit(6)) == LiveViewersLayout.DarkPartWidthDp(LiveViewersLayout.Fit(16)), "6 e 16 pessoas pedem a mesma largura");
});
Caso("foto-por-monitor", () =>
{
    var casos = new[] { (1.0, 1080, 24), (1.0, 1440, 32), (1.0, 2160, 48), (1.5, 2160, 48), (2.0, 2160, 48), (2.0, 1080, 48) };
    foreach (var (escala, altura, esperado) in casos)
        Exige(LiveViewersLayout.PhotoPx(escala, altura) == esperado, $"escala {escala} em {altura}p: esperado {esperado} px, veio {LiveViewersLayout.PhotoPx(escala, altura)}");
});
Caso("monitor-invalido", () =>
{
    foreach (int altura in new[] { 0, -1 })
    {
        bool lancou = false;
        try { LiveViewersLayout.PhotoPx(1.0, altura); } catch (ArgumentOutOfRangeException) { lancou = true; }
        Exige(lancou, $"PhotoPx com altura {altura} tem que lançar (contrato)");
    }
    Exige(!LiveViewersLayout.MonitorValido(new Rectangle(0, 0, 1920, 0)), "altura 0 não monta quadro");
    Exige(!LiveViewersLayout.MonitorValido(new Rectangle(0, 0, 0, 1080)), "largura 0 não monta quadro");
    Exige(LiveViewersLayout.MonitorValido(new Rectangle(0, 0, 1920, 1080)), "monitor normal monta quadro");
});
Caso("monitor-largo", () =>
{
    Exige(!LiveViewersLayout.IsWide(new Rectangle(0, 0, 1920, 1080)), "16:9 não é largo");
    Exige(LiveViewersLayout.IsWide(new Rectangle(0, 0, 3440, 1440)) && LiveViewersLayout.IsWide(new Rectangle(0, 0, 5120, 1440)), "21:9 e 32:9 são largos");
    var area = LiveViewersLayout.CentralArea(new Rectangle(0, 0, 5120, 1440));
    Exige(area.Width == 2560 && area.Left == 1280, $"32:9: esperado faixa de 2560 px a partir de 1280, veio {area}");
});
Caso("quem-ja-estava-nao-entra", () =>
{
    var tl = new ViewersTimeline();
    tl.Update(new[] { V("Bia") }, t0);
    Exige(tl.Announcement(t0) == null && !tl.Shown(t0)[0].Ring, "quem já estava ao abrir o selo não ganha aviso nem anel");
});
Caso("entrada-avisa-e-ganha-anel", () =>
{
    var tl = new ViewersTimeline();
    tl.Update(Array.Empty<BadgeViewer>(), t0);
    tl.Update(new[] { V("Bia") }, t0.AddSeconds(1));
    var a = tl.Announcement(t0.AddSeconds(2));
    Exige(a is { Name: "Bia", Others: 0, Open: 1 }, $"esperado aviso de Bia aberto, veio {a}");
    Exige(tl.Shown(t0.AddSeconds(2))[0].Ring && !tl.Shown(t0.AddSeconds(6)).Single().Ring, "o anel dura 4 s");
    Exige(tl.Announcement(t0.AddSeconds(6)) == null, "o aviso some depois de ~3,9 s");
});
Caso("tres-entradas-em-4s-viram-um-aviso", () =>
{
    var tl = new ViewersTimeline();
    tl.Update(Array.Empty<BadgeViewer>(), t0);
    tl.Update(new[] { V("Bia") }, t0.AddSeconds(1));
    tl.Update(new[] { V("Caio"), V("Bia") }, t0.AddSeconds(2));
    tl.Update(new[] { V("Re"), V("Caio"), V("Bia") }, t0.AddSeconds(3));
    var a = tl.Announcement(t0.AddSeconds(4));
    Exige(a is { Name: "Re", Others: 2 }, $"esperado 'Re e mais 2', veio {a}");
});
Caso("saida-espera-10s-e-volta-sem-piscar", () =>
{
    var tl = new ViewersTimeline();
    tl.Update(new[] { V("Bia") }, t0);
    tl.Update(Array.Empty<BadgeViewer>(), t0.AddSeconds(1));
    Exige(tl.Shown(t0.AddSeconds(9)).Count == 1 && tl.Shown(t0.AddSeconds(9))[0].Scale == 1, "em 8 s de queda a foto continua inteira");
    tl.Update(new[] { V("Bia") }, t0.AddSeconds(9));
    Exige(tl.Announcement(t0.AddSeconds(9)) == null && tl.Shown(t0.AddSeconds(30)).Count == 1, "quem volta antes de 10 s não é anunciado de novo nem some");
});
Caso("saida-some-depois-da-tolerancia", () =>
{
    var tl = new ViewersTimeline();
    tl.Update(new[] { V("Bia") }, t0);
    tl.Update(Array.Empty<BadgeViewer>(), t0.AddSeconds(1));
    Exige(tl.Shown(t0.AddSeconds(11.1))[0].Scale is > 0 and < 1, "depois de 10 s a foto encolhe");
    tl.Update(Array.Empty<BadgeViewer>(), t0.AddSeconds(12));
    Exige(tl.Shown(t0.AddSeconds(12)).Count == 0 && tl.RecentChange(t0.AddSeconds(12)), "a foto sai e a mudança ainda conta por 10 s");
});
Caso("nome-longo-corta-por-grafema", () =>
{
    Exige(LiveBadgeViewersView.ShortName("Maria Eduarda Silva") == "Maria Eduarda …", $"veio '{LiveBadgeViewersView.ShortName("Maria Eduarda Silva")}'");
    Exige(LiveBadgeViewersView.ShortName("Bia") == "Bia", "nome curto fica igual");
});

Console.WriteLine(falhas == 0 ? "quemassiste: tudo certo" : $"quemassiste: {falhas} falha(s)");
return falhas == 0 ? 0 : 1;

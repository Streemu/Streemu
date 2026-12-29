using System.Text.Json.Nodes;
using Streemu.Net;
using Streemu.Ui.ReacoesNaTela;

// Reações na live (spec 041): limpeza do texto, formato das mensagens, limites, repasse do host e a fila do que está à vista. Regra pura: sem janela nem rede.
// Saída: uma linha OK/FALHA por caso; o código de saída é 0 só sem falha.

int falhas = 0;
void Caso(string nome, Action corpo)
{
    try { corpo(); Console.WriteLine("OK    reacoes-" + nome); }
    catch (Exception e) { Console.WriteLine($"FALHA reacoes-{nome}: {e.Message}"); falhas++; }
}
static void Igual<T>(T veio, T esperado, string que = "") { if (!Equals(veio, esperado)) throw new Exception($"{que}: veio '{veio}', esperava '{esperado}'"); }
static void Sim(bool ok, string que) { if (!ok) throw new Exception(que); }

CasosDoCatalogo.Registrar(Caso);
CasosDosEmotesDoGrupo.Registrar(Caso);

Caso("texto-limpo", () =>
{
    Igual(Reacoes.Limpar("  boa\r\n\tessa  foi  "), "boa essa foi", "uma linha, espaços juntos");
    Igual(Reacoes.Limpar("ação é ótimo"), "ação é ótimo", "acento pronto");
    Igual(Reacoes.Limpar("a\u0301"), "a\u0301", "acento combinante");
    Igual(Reacoes.Limpar("\u202Eoãçat\u202C \u2066x\u2069"), "oãçat x", "marcas de direção");
    Igual(Reacoes.Limpar("z" + new string('\u0336', 40)), "z\u0336\u0336\u0336", "pilha de acentos");
    foreach (string vazio in new[] { "", "   ", "\u200B\u200D", "\u3164\u2800", "\uFE0F", "\u0301", "\uE000", "\uD83D" }) Igual(Reacoes.Limpar(vazio), "", $"sem nada à vista ({string.Join(' ', vazio.Select(c => ((int)c).ToString("X4")))})");
    Igual(Reacoes.Limpar(null), "", "nulo");
});

Caso("emoji-inteiro", () =>
{
    foreach (string e in new[] { "👍", "👍🏽", "❤️", "👨‍👩‍👧‍👦", "🇧🇷", "🏴󠁧󠁢󠁥󠁮󠁧󠁿", "1️⃣", "🏳️‍🌈", "❤️‍🔥" }) { Igual(Reacoes.Limpar(e), e, "passa inteiro"); Sim(Reacoes.SoEmoji(e), $"{e} é só emoji"); }
    Sim(Reacoes.SoEmoji("🔥 🔥🔥"), "vários com espaço");
    Sim(Reacoes.SoEmoji("⚡") && Reacoes.SoEmoji("❤"), "os que já nascem coloridos");
    foreach (string t in new[] { "", "oi 🔥", "123", "#", "©", "🔥🔥🔥🔥🔥🔥🔥" }) Sim(!Reacoes.SoEmoji(t), $"'{t}' não é reação grande");
});

Caso("corte-no-caractere", () =>
{
    Igual(Reacoes.Limpar(new string('a', 500)).Length, Reacoes.MaximoDeTexto, "teto");
    string familia = "👨‍👩‍👧‍👦"; // 11 unidades
    string r = Reacoes.Limpar(string.Concat(Enumerable.Repeat(familia, 30)));
    Igual(r, string.Concat(Enumerable.Repeat(familia, 140 / familia.Length)), "não parte a família no meio");
    Igual(Reacoes.LimparNome(new string('n', 80)).Length, Reacoes.MaximoDeNome, "nome");
    Sim(Reacoes.Limpar(new string('x', 5_000_000)).Length == 140, "texto enorme não trava");
});

Caso("emotes", () =>
{
    static string Partes(string t) => string.Join('|', Reacoes.Partir(t).Select(p => p.Emote == null ? p.Texto : $"<{p.Emote}>"));
    Igual(Partes(""), "", "vazio");
    Igual(Partes("oi :smug: tudo"), "oi |<smug>| tudo", "no meio da frase");
    Igual(Partes(":smug::jam:"), "<smug>|<jam>", "colados");
    Igual(Partes("a:smug:b"), "a|<smug>|b");
    Igual(Partes(":smug:jam:"), "<smug>|jam:", "os dois-pontos do meio são de um código só");
    foreach (string t in new[] { ":Smug:", ": smug :", ":smu:", ":smug", "smug:", "::", ":" }) Igual(Partes(t), t, "continua texto");
    foreach (string t in new[] { "x :wajaja:: :nada: 🔥:nerd:", ":::yesyes:::" }) Igual(string.Concat(Reacoes.Partir(t).Select(p => p.Texto)), t, "juntar devolve o original");
    foreach (string id in Reacoes.Emotes) Igual(Partes($":{id}:"), $"<{id}>");
    Igual(Reacoes.Emotes.Distinct().Count(), Reacoes.Emotes.Count, "sem emote repetido");
    Sim(Reacoes.Animados.All(a => Reacoes.Emotes.Contains(a.Key) && a.Value.Quadros is > 1 and < 40 && a.Value.Ms >= 33), "animados da lista, e não mais rápidos que o relógio da janela");

    foreach (string t in new[] { ":smug:", ":smug: :jam::nerd:", "🔥 :smug:", ":jam::jam::jam::jam::jam::jam:" }) Sim(Reacoes.SoEmoji(t), $"'{t}' é reação grande");
    foreach (string t in new[] { "oi :smug:", ":Smug:", ":smug::smug::smug::smug::smug::smug::smug:", "🔥🔥🔥:jam::jam::jam::jam:" }) Sim(!Reacoes.SoEmoji(t), $"'{t}' não é reação grande");
    Sim(PilhaDeReacoes.DuracaoMs(":smug:") == PilhaDeReacoes.DuracaoMs("🔥"), "dura como um emoji");

    // o corte em 140 tira o código partido inteiro, e só ele
    Igual(Reacoes.Limpar(new string('a', 136) + ":smug:"), new string('a', 136));
    Igual(Reacoes.Limpar(new string('a', 134) + ":smug:"), new string('a', 134) + ":smug:", "cabe justo");
    Igual(Reacoes.Limpar(new string('a', 135) + ":smug: fim"), new string('a', 135), "falta só o último dois-pontos");
    Igual(Reacoes.Limpar(new string('a', 134) + " :smug:"), new string('a', 134), "o espaço que sobra sai");
    Igual(Reacoes.Limpar(new string('a', 136) + ":nada:"), new string('a', 136) + ":nad", "código desconhecido é texto comum");

    var p = new PilhaDeReacoes(3); var c = new ConversaDeReacoes(); var m = new MensagemDeReacao("ana", "Ana", ":smug:");
    p.Acrescentar(m, 0); c.Acrescentar(m, 0);
    Sim(!p.Acrescentar(m, 100) && p.Itens[0].Vezes == 2, "emote repetido vira x2");
    c.Acrescentar(m, 100);
    Sim(c.Linhas.Single().Vezes == 2, "também na conversa");
});

Caso("mensagens", () =>
{
    JsonObject IdaEVolta(JsonObject o) => (JsonObject)JsonNode.Parse(o.ToJsonString())!;
    Igual(Reacoes.Tipo(IdaEVolta(Reacoes.MontarOla())), Reacoes.Ola);
    Igual(Reacoes.LerEstado(IdaEVolta(Reacoes.MontarEstado(true))), true);
    Igual(Reacoes.LerReacao(IdaEVolta(Reacoes.MontarReacao("🔥 boa"))), "🔥 boa");
    Igual(Reacoes.LerReacaoDe(IdaEVolta(Reacoes.MontarReacaoDe("c-1", "Bia", "oi"))), ("c-1", "Bia", "oi"));
    // o que vem de outro PC pode ser qualquer coisa: nunca lança
    foreach (string torto in new[] { "{}", "{\"type\":7}", "{\"type\":null}", "{\"type\":\"selo\"}", "{\"tipo\":\"reacao\"}" }) Igual(Reacoes.Tipo((JsonObject)JsonNode.Parse(torto)!), null, torto);
    foreach (string torto in new[] { "{\"texto\":7}", "{\"texto\":{}}", "{}", "{\"texto\":\"  \"}" }) Igual(Reacoes.LerReacao((JsonObject)JsonNode.Parse(torto)!), "", torto);
    foreach (string torto in new[] { "{\"texto\":\"oi\"}", "{\"de\":\"\",\"nome\":\"a\",\"texto\":\"oi\"}", $"{{\"de\":\"{new string('x', 65)}\",\"texto\":\"oi\"}}", "{\"de\":\"c\",\"nome\":\"a\"}" }) Sim(Reacoes.LerReacaoDe((JsonObject)JsonNode.Parse(torto)!) == null, torto);
    Igual(Reacoes.LerReacaoDe((JsonObject)JsonNode.Parse("{\"de\":\"c\",\"nome\":[],\"texto\":\"oi\"}")!)!.Value.Nome, "?", "nome torto");
    Igual(Reacoes.LerEstado((JsonObject)JsonNode.Parse("{\"pode\":\"sim\"}")!), null, "estado torto");
    Sim(System.Text.Encoding.UTF8.GetByteCount(Reacoes.MontarReacaoDe(new string('c', 64), new string('ç', 32), new string('ç', 140)).ToJsonString()) < 1300, "cabe num pacote");
});

Caso("limite-de-quem-manda", () =>
{
    var b = BaldeDeReacoes.DeQuemManda();
    Igual(Enumerable.Range(0, 10).Count(_ => b.Tirar(1000)), 5, "cinco seguidas");
    Sim(!b.Tirar(1000 + 1000), "ainda não");
    Sim(b.Tirar(1000 + 1600), "depois de 1,5 s, mais uma");
    Igual(Enumerable.Range(0, 10).Count(_ => b.Tirar(1_000_000)), 5, "parado, enche só até a rajada");
});

Caso("host-nao-perde-o-que-o-app-deixou-sair", () =>
{
    // o app de quem manda mostra a mensagem como enviada: o host não pode descartar o que passou no limite de lá, nem com a rede juntando as chegadas
    var manda = BaldeDeReacoes.DeQuemManda(); var recebe = BaldeDeReacoes.DeQuemRecebe();
    for (long t = 0; t < 300_000; t += 100)
        if (manda.Tirar(t)) Sim(recebe.Tirar(t / 400 * 400 + 400), $"descartou uma legítima em {t} ms");
});

Caso("porta-da-rede", () =>
{
    var host = new PortaDeReacoes(souOHost: true); var viewer = new PortaDeReacoes(souOHost: false);
    Igual(host.Deixar(Reacoes.MontarReacao("a"), 0), Reacoes.Reacao);
    Igual(host.Deixar(Reacoes.MontarReacaoDe("c", "a", "b"), 0), null, "espectador não fala em nome de outro");
    Igual(host.Deixar(Reacoes.MontarEstado(false), 0), null, "espectador não muda o estado");
    Igual(viewer.Deixar(Reacoes.MontarReacao("a"), 0), null, "sentido errado");
    Igual(viewer.Deixar(Reacoes.MontarEstado(true), 0), Reacoes.Estado);
    Sim(Enumerable.Range(0, 1000).Count(_ => host.Deixar(Reacoes.MontarReacao("a"), 10) != null) <= 8, "inundação não chega à tela");
    Igual(host.Deixar(Reacoes.MontarOla(), 10), Reacoes.Ola, "a inundação de texto não cala o ola");
});

Caso("repasse-e-silencio", () =>
{
    var h = new HostDeReacoes();
    h.Chegou("s1"); h.Chegou("s2"); h.Chegou("s3");
    Igual(string.Join(',', h.Destinos("s2").Order()), "s1,s3", "todos menos quem mandou");
    Igual(h.Destinos(null).Count, 3, "a do host vai para todos");
    h.Saiu("s3");
    Igual(h.Destinos("s2").Count, 1, "quem saiu não recebe");
    Sim(h.Aceitar("ana", "oi", 0), "aceita");
    h.Silenciar("ana");
    Sim(!h.Aceitar("ana", "oi", 10_000) && h.Aceitar("bia", "oi", 10_000), "só a silenciada é descartada");
    h.Dessilenciar("ana");
    Sim(h.Aceitar("ana", "oi", 20_000), "volta a ouvir");
    Sim(!h.Aceitar("ana", "", 30_000), "vazia não conta");
    int aceitas = 0;
    for (int p = 0; p < 16; p++) for (int i = 0; i < 8; i++) if (h.Aceitar("p" + p, "x", 60_000)) aceitas++;
    Sim(aceitas <= 10, $"teto da live: passaram {aceitas}");
    h.Silenciar("ana"); h.Zerar();
    Sim(h.Aceitar("ana", "oi", 60_000) && h.Aceitas == 1 && h.Recusadas == 0, "live nova começa do zero");
    Igual(h.Destinos(null).Count, 2, "as ligações continuam");
});

Caso("fila-a-vista", () =>
{
    var p = new PilhaDeReacoes(3);
    Igual(p.Avancar(0), null, "vazia: sem relógio");
    var fogo = new MensagemDeReacao("ana", "Ana", "🔥");
    Sim(p.Acrescentar(fogo, 1000), "entra");
    Igual(p.Avancar(1050), 0, "entrando: quadros");
    Igual(p.Avancar(1000 + PilhaDeReacoes.EntradaMs), 4000 - PilhaDeReacoes.EntradaMs, "parada: dorme até sair");
    Sim(!p.Acrescentar(fogo, 2000) && p.Itens[0].Vezes == 2, "repetida vira x2");
    Sim(p.Acrescentar(fogo with { De = "bia" }, 2000), "a mesma de outra pessoa é outra");
    Igual(p.Avancar(6000), 0, "saindo: quadros");
    Igual(p.Avancar(6000 + PilhaDeReacoes.SaidaMs), null, "acabou");
    for (int i = 0; i < 6; i++) p.Acrescentar(new("ana", "Ana", "msg " + i), 10_000);
    p.Avancar(10_000 + PilhaDeReacoes.SaidaMs);
    Igual(string.Join(',', p.Itens.Select(i => i.Mensagem.Texto)), "msg 3,msg 4,msg 5", "as mais antigas dão lugar");
    p.Maximo = 1;
    p.Avancar(10_300); p.Avancar(10_300 + PilhaDeReacoes.SaidaMs);
    Igual(p.Itens.Single().Mensagem.Texto, "msg 5", "a peça encolheu");
    Sim(PilhaDeReacoes.DuracaoMs(new string('a', 140)) == 10_000 && PilhaDeReacoes.DuracaoMs("🔥") < PilhaDeReacoes.DuracaoMs("oi"), "duração pelo tamanho");
});

Caso("conversa", () =>
{
    var c = new ConversaDeReacoes();
    c.Acrescentar(new("ana", "Ana", "🔥"), 0); c.Acrescentar(new("ana", "Ana", "🔥"), 1000);
    Sim(c.Linhas.Count == 1 && c.Linhas[0].Vezes == 2, "junta a última");
    c.Acrescentar(new("bia", "Bia", "oi"), 1100); c.Acrescentar(new("ana", "Ana", "🔥"), 1200);
    Igual(c.Linhas.Count, 3, "não junta por cima da fala de outro");
    for (int i = 0; i < 80; i++) c.Acrescentar(new("ana", "Ana", "m" + i), 100_000 + i);
    Sim(c.Linhas.Count == ConversaDeReacoes.Maximo && c.Achar(1) == null && c.Achar(c.Linhas[0].N) != null, "só as últimas, com o número estável");
});

return falhas == 0 ? 0 : 1;

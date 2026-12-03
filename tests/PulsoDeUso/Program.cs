using System.Text.Json.Nodes;
using Streemu.Net;

// Pulso de uso por conta (spec 042, 7.7; plano 043, fatia 5): a montagem de {t:"uso", m:[{min, r, com}]} pelo PulsoDeUso (Net/PulsoDeUso.cs). Regra pura: sem janela, rede nem
// relógio próprio (cada passo recebe a hora). Confere o que o relay lê em relay/uso.js (`normalizarPulso`): nomes dos recursos, ids de conta, no máximo 5 entradas, minuto entre
// agora - 6 min e agora, e o ritmo mínimo de 30 s entre dois pulsos. Saída: uma linha OK/FALHA por caso; o código de saída é 0 só sem falha.

var linhas = new List<string>();
int falhas = 0;
void Caso(string nome, Func<string?> corpo)
{
    string? erro;
    try { erro = corpo(); } catch (Exception e) { erro = e.Message; }
    if (erro == null) linhas.Add("OK    pulso-uso-" + nome); else { linhas.Add($"FALHA pulso-uso-{nome}: {erro}"); falhas++; }
}

// 2026-12-01 15:00:00 UTC: segundo 0 de um minuto, para as contas de minuto ficarem fáceis de ler
var T0 = new DateTime(2026, 12, 1, 15, 0, 0, DateTimeKind.Utc);
long Min(DateTime t) => new DateTimeOffset(t).ToUnixTimeMilliseconds() / 60000;
const string A = "c-aaaaaaaaaaaa", B = "c-bbbbbbbbbbbb", C = "c-cccccccccccc";
IReadOnlyCollection<string> Com(params string[] ids) => ids;

UsoAgora Transmitindo(params string[] com) => new(Transmite: com);
UsoAgora Assistindo(params string[] com) => new(Assiste: com);
var Nada = default(UsoAgora);

// roda segundo a segundo de `de` até `ate` (inclusive) com o mesmo uso; devolve as mensagens que saíram, com a hora
List<(DateTime Hora, JsonObject Msg)> Roda(PulsoDeUso p, DateTime de, DateTime ate, UsoAgora uso, bool pronto = true)
{
    var saiu = new List<(DateTime, JsonObject)>();
    for (var t = de; t <= ate; t = t.AddSeconds(1))
        if (p.Passo(t, pronto, uso) is { } m) saiu.Add((t, m));
    return saiu;
}

JsonArray Entradas(JsonObject m) => m["m"]!.AsArray();
long MinDe(JsonNode e) => e["min"]!.GetValue<long>();
string[] Recursos(JsonNode e) => e["r"]!.AsArray().Select(x => x!.GetValue<string>()).ToArray();
string[] ComDe(JsonNode e) => e["com"]!.AsArray().Select(x => x!.GetValue<string>()).ToArray();
string? Igual(string quem, object? obtido, object? esperado) => Equals(obtido, esperado) ? null : $"{quem}: veio {obtido}, esperava {esperado}";

// ---------------------------------------------------------------- o formato

Caso("sem-uso-nao-manda-nada", () =>
{
    var p = new PulsoDeUso();
    var saiu = Roda(p, T0, T0.AddMinutes(12), Nada);
    return saiu.Count == 0 && p.Pendentes == 0 ? null : $"saiu {saiu.Count}, pendentes {p.Pendentes}";
});

Caso("a-cada-5-minutos-cinco-entradas-com-os-nomes-do-relay", () =>
{
    var p = new PulsoDeUso();
    var saiu = Roda(p, T0, T0.AddMinutes(5).AddSeconds(30), Transmitindo(A, B));
    if (saiu.Count != 1) return $"esperava 1 mensagem em 5 min e 30 s, saíram {saiu.Count}";
    var (hora, m) = saiu[0];
    if (hora != T0.AddMinutes(5)) return $"saiu às {hora:HH:mm:ss}, esperava 15:05:00 (5 minutos fechados)";
    if (m["t"]?.GetValue<string>() != "uso") return "t deveria ser \"uso\"";
    var e = Entradas(m);
    if (e.Count != 5) return $"esperava 5 entradas, vieram {e.Count}";
    for (int i = 0; i < 5; i++)
    {
        if (MinDe(e[i]!) != Min(T0) + i) return $"entrada {i}: min {MinDe(e[i]!)}, esperava {Min(T0) + i}";
        if (!Recursos(e[i]!).SequenceEqual(new[] { "transmite" })) return $"entrada {i}: r = {string.Join(",", Recursos(e[i]!))}";
        if (!ComDe(e[i]!).SequenceEqual(new[] { A, B })) return $"entrada {i}: com = {string.Join(",", ComDe(e[i]!))}";
    }
    return null;
});

Caso("cada-recurso-tem-o-nome-que-o-relay-le", () =>
{
    var p = new PulsoDeUso();
    var uso = new UsoAgora(Com(A), Com(B), Com(C), Com(A));
    var m = p.Encerrar(T0.AddSeconds(30), true, uso);
    if (m == null) return "Encerrar com recursos deveria mandar";
    var r = Recursos(Entradas(m)[0]!);
    return r.SequenceEqual(new[] { "transmite", "assiste", "filme", "arquivo" }) ? null : "r = " + string.Join(",", r);
});

Caso("dois-recursos-no-mesmo-minuto-sao-um-minuto-com-a-uniao", () =>
{
    var p = new PulsoDeUso();
    // transmite com A e, no mesmo minuto, assiste com A e B: um minuto só, r com os dois, com = A e B sem repetir
    for (int s = 0; s < 40; s++) p.Passo(T0.AddSeconds(s), true, Transmitindo(A));
    for (int s = 40; s < 60; s++) p.Passo(T0.AddSeconds(s), true, new UsoAgora(Com(A), Com(A, B)));
    var m = p.Encerrar(T0.AddSeconds(59), true, Nada);
    if (m == null) return "esperava a mensagem";
    var e = Entradas(m);
    if (e.Count != 1) return $"esperava 1 entrada, vieram {e.Count}";
    if (!Recursos(e[0]!).SequenceEqual(new[] { "transmite", "assiste" })) return "r = " + string.Join(",", Recursos(e[0]!));
    return ComDe(e[0]!).SequenceEqual(new[] { A, B }) ? null : "com = " + string.Join(",", ComDe(e[0]!));
});

Caso("com-so-aceita-id-de-conta-e-no-maximo-16", () =>
{
    var p = new PulsoDeUso();
    var ids = new List<string> { "amigo-1", "c-curto", "C-AAAAAAAAAAAA", "", "c-aaaaaaaaaaaa'--" };
    for (int i = 0; i < 20; i++) ids.Add("c-" + new string((char)('a' + i), 12));
    var m = p.Encerrar(T0.AddSeconds(30), true, Transmitindo(ids.ToArray()));
    if (m == null) return "esperava a mensagem";
    var com = ComDe(Entradas(m)[0]!);
    if (com.Length != 16) return $"esperava 16 contas, vieram {com.Length}";
    return com.All(GroupRoom.ContaValida) ? null : "saiu id fora do formato: " + string.Join(",", com.Where(c => !GroupRoom.ContaValida(c)));
});

Caso("transmitir-sem-plateia-manda-com-vazio", () =>
{
    var p = new PulsoDeUso();
    var m = p.Encerrar(T0.AddSeconds(30), true, Transmitindo());
    if (m == null) return "live sem plateia ainda é uso e deveria sair";
    return ComDe(Entradas(m)[0]!).Length == 0 ? null : "com deveria ser vazio";
});

// ---------------------------------------------------------------- virada de bloco e parada

Caso("virada-de-bloco-sem-repetir-minuto-e-com-o-relogio-do-relay", () =>
{
    var p = new PulsoDeUso();
    var saiu = Roda(p, T0, T0.AddMinutes(12).AddSeconds(30), Assistindo(A));
    // continua em uso: sai em 15:05:00 (min 0 a 4) e 15:10:00 (min 5 a 9); o 15:10 e o 15:11 ainda estão em curso, depois de 12:30 também (15:12 em curso)
    if (saiu.Count != 2) return $"esperava 2 mensagens, saíram {saiu.Count}: " + string.Join(", ", saiu.Select(s => s.Hora.ToString("HH:mm:ss")));
    var minutos = saiu.SelectMany(s => Entradas(s.Msg).Select(e => MinDe(e!))).ToList();
    if (minutos.Count != minutos.Distinct().Count()) return "minuto repetido entre mensagens";
    if (!minutos.SequenceEqual(Enumerable.Range(0, 10).Select(i => Min(T0) + i))) return "minutos fora de ordem ou faltando: " + string.Join(",", minutos.Select(x => x - Min(T0)));
    // o que a sala confere: início do minuto entre agora - 6 min e agora
    foreach (var (hora, msg) in saiu)
        foreach (var e in Entradas(msg))
        {
            var inicio = DateTimeOffset.FromUnixTimeMilliseconds(MinDe(e!) * 60000).UtcDateTime;
            if (inicio > hora || inicio < hora.AddMinutes(-6)) return $"minuto {inicio:HH:mm} fora da janela do relay em {hora:HH:mm:ss}";
        }
    return null;
});

Caso("ao-parar-manda-o-que-acumulou-inclusive-o-minuto-em-curso", () =>
{
    var p = new PulsoDeUso();
    var saiu = Roda(p, T0, T0.AddMinutes(2).AddSeconds(29), Transmitindo(A)); // 15:00:00 a 15:02:29: em uso
    if (saiu.Count != 0) return "não deveria ter saído nada antes de parar";
    var m = p.Passo(T0.AddMinutes(2).AddSeconds(30), true, Nada); // parou
    if (m == null) return "ao parar deveria sair a mensagem";
    var minutos = Entradas(m).Select(e => MinDe(e!) - Min(T0)).ToList();
    return minutos.SequenceEqual(new long[] { 0, 1, 2 }) ? null : "minutos: " + string.Join(",", minutos);
});

Caso("depois-de-parar-nao-manda-de-novo", () =>
{
    var p = new PulsoDeUso();
    Roda(p, T0, T0.AddMinutes(1).AddSeconds(30), Transmitindo(A));
    var saiu = Roda(p, T0.AddMinutes(1).AddSeconds(31), T0.AddMinutes(8), Nada);
    return saiu.Count == 1 && p.Pendentes == 0 ? null : $"saíram {saiu.Count}, pendentes {p.Pendentes}";
});

Caso("minuto-em-curso-com-menos-de-10-s-espera", () =>
{
    var p = new PulsoDeUso();
    Roda(p, T0, T0.AddSeconds(4), Transmitindo(A)); // 5 s de uso
    if (p.Passo(T0.AddSeconds(5), true, Nada) != null) return "com 5 s do minuto o relógio do servidor pode ainda estar no minuto anterior: não deveria sair";
    var m = p.Passo(T0.AddSeconds(10), true, Nada);
    return m != null && Entradas(m).Count == 1 ? null : "aos 10 s deveria sair o minuto";
});

Caso("ritmo-minimo-de-30-s-da-sala-e-respeitado", () =>
{
    var p = new PulsoDeUso();
    Roda(p, T0, T0.AddMinutes(5), Transmitindo(A)); // sai 15:05:00 (minutos 0 a 4), e o minuto 5 já foi marcado
    // para às 15:05:20: o minuto 15:05 está marcado e a sala descartaria um pulso a menos de 30 s do anterior
    if (p.Passo(T0.AddMinutes(5).AddSeconds(20), true, Nada) != null) return "saiu antes de 31 s do envio anterior";
    var m = p.Passo(T0.AddMinutes(5).AddSeconds(31), true, Nada);
    if (m == null) return "depois de 31 s deveria sair o que sobrou";
    return Entradas(m).Count == 1 && MinDe(Entradas(m)[0]!) == Min(T0) + 5 ? null : "o minuto que sobrou era o 15:05";
});

Caso("encerrar-ao-fechar-manda-mesmo-em-uso-e-sem-esperar-o-ritmo", () =>
{
    var p = new PulsoDeUso();
    Roda(p, T0, T0.AddMinutes(5), Transmitindo(A));
    var m = p.Encerrar(T0.AddMinutes(5).AddSeconds(15), true, Transmitindo(A));
    if (m == null) return "Encerrar deveria mandar o minuto em curso";
    return Entradas(m).Count == 1 && MinDe(Entradas(m)[0]!) == Min(T0) + 5 ? null : "entradas: " + Entradas(m).Count;
});

Caso("encerrar-sem-nada-nao-manda", () =>
{
    var p = new PulsoDeUso();
    return p.Encerrar(T0, true, Nada) == null ? null : "não havia uso";
});

// ---------------------------------------------------------------- sem sala: perdeu, perdeu

Caso("sem-sala-conectada-o-que-havia-se-perde", () =>
{
    var p = new PulsoDeUso();
    Roda(p, T0, T0.AddMinutes(3), Transmitindo(A));
    if (p.Pendentes == 0) return "deveria ter minutos pendentes antes de perder a sala";
    p.Passo(T0.AddMinutes(3).AddSeconds(1), false, Transmitindo(A)); // sala caiu
    if (p.Pendentes != 0) return $"sobraram {p.Pendentes} minutos depois de perder a sala";
    // a sala volta, o uso parou: não há nada para mandar
    return p.Passo(T0.AddMinutes(3).AddSeconds(5), true, Nada) == null ? null : "mandou bloco que já tinha se perdido";
});

Caso("sem-sala-nada-e-guardado", () =>
{
    var p = new PulsoDeUso();
    Roda(p, T0, T0.AddMinutes(8), Transmitindo(A), pronto: false);
    return p.Pendentes == 0 && p.Encerrar(T0.AddMinutes(8), false, Transmitindo(A)) == null ? null : "guardou ou mandou sem sala";
});

Caso("minuto-velho-demais-nao-sai", () =>
{
    var p = new PulsoDeUso();
    Roda(p, T0, T0.AddSeconds(20), Transmitindo(A)); // minuto 15:00 marcado
    // 8 minutos depois (o app ficou sem passo: PC dormiu): a sala recusaria o minuto, então nem sai
    var m = p.Passo(T0.AddMinutes(8), true, Nada);
    return m == null && p.Pendentes == 0 ? null : "mandou ou guardou minuto com mais de 6 min";
});

// ---------------------------------------------------------------- só 5 entradas e só dados do contrato

Caso("no-maximo-5-entradas-e-so-as-chaves-do-contrato", () =>
{
    var p = new PulsoDeUso();
    var saiu = Roda(p, T0, T0.AddMinutes(30), Transmitindo(A));
    if (saiu.Count == 0) return "deveria ter saído";
    foreach (var (_, m) in saiu)
    {
        if (Entradas(m).Count > 5) return $"mensagem com {Entradas(m).Count} entradas";
        if (m.Select(k => k.Key).Order().SequenceEqual(new[] { "m", "t" }) is false) return "chaves da mensagem: " + string.Join(",", m.Select(k => k.Key));
        foreach (var e in Entradas(m))
            if (e!.AsObject().Select(k => k.Key).Order().SequenceEqual(new[] { "com", "min", "r" }) is false) return "chaves da entrada: " + string.Join(",", e.AsObject().Select(k => k.Key));
    }
    return null;
});

linhas.ForEach(Console.WriteLine);
return falhas == 0 ? 0 : 1;

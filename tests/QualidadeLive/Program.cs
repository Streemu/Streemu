using Streemu.Media;

// Aviso de qualidade da live (Windows): o avaliador espelhado do Android (Media/AvaliadorDeQualidade.cs), a conta dos RCV-DROPPED do SRT e a montagem da amostra
// (Media/QualidadeDaLive.cs). Regra pura: sem janela, player nem rede. Os 30 primeiros casos são os do app Android (testes/Qualidade), com o avaliador completo:
// se um limite mudar de um lado só, este teste acusa. Saída: uma linha OK/FALHA por caso; o código de saída é 0 só sem falha.

var linhas = new List<string>();
int falhas = 0;
void Caso(string nome, Func<string?> corpo)
{
    string? erro;
    try { erro = corpo(); } catch (Exception e) { erro = e.Message; }
    if (erro == null) linhas.Add("OK    qualidade-live-" + nome); else { linhas.Add($"FALHA qualidade-live-{nome}: {erro}"); falhas++; }
}

// ---------------------------------------------------------------- o avaliador (casos do Android, avaliador completo)

// amostra boa de uma live de 60 quadros/s
AmostraDeQualidade Boa() => new(true, true, true, 1_000_000, 1000, 0, 0, 0, 40, 60, 60, 60, 0, false, "none");
// um avaliador já fora dos 4 s iniciais
AvaliadorDeQualidade Pronto(bool somenteRede = false)
{
    var a = new AvaliadorDeQualidade(somenteRede);
    for (int i = 0; i < 3; i++) a.Avaliar(Boa());
    return a;
}
string? Espera(ResultadoDaQualidade r, NivelDaQualidade n, CausaDaQualidade c) => r.Nivel == n && r.Causa == c ? null : $"veio {r.Nivel}/{r.Causa}, esperava {n}/{c}";

var redeRuim = Boa() with { SrtDescartados = 10 };
var redeAlerta = Boa() with { SrtPerdidos = 30 };
var aparelho = Boa() with { MostradosPorS = 40 };
var transmissor = Boa() with { EntreguesPorS = 30, MostradosPorS = 30 };
var semBytes = Boa() with { BytesNoIntervalo = 0 };

Caso("ignora os primeiros 4 s", () =>
{
    var a = new AvaliadorDeQualidade();
    var r = a.Avaliar(redeRuim); r = a.Avaliar(redeRuim);
    return Espera(r, NivelDaQualidade.Bom, CausaDaQualidade.Nenhuma);
});
Caso("Ruim aparece na primeira amostra", () => Espera(Pronto().Avaliar(redeRuim), NivelDaQualidade.Ruim, CausaDaQualidade.Rede));
Caso("Reconectando aparece na primeira amostra", () => Espera(Pronto().Avaliar(semBytes), NivelDaQualidade.Ruim, CausaDaQualidade.Reconectando));
Caso("tunel caido e reconectando", () => Espera(Pronto().Avaliar(Boa() with { Conectado = false }), NivelDaQualidade.Ruim, CausaDaQualidade.Reconectando));
Caso("SRT sem ligacao e reconectando", () => Espera(Pronto().Avaliar(Boa() with { SrtAberto = false }), NivelDaQualidade.Ruim, CausaDaQualidade.Reconectando));
Caso("Alerta so com 2 amostras ruins seguidas", () =>
{
    var a = Pronto();
    var r = a.Avaliar(redeAlerta);
    if (r.Nivel != NivelDaQualidade.Bom) return "mostrou com 1 amostra";
    return Espera(a.Avaliar(redeAlerta), NivelDaQualidade.Alerta, CausaDaQualidade.Rede);
});
Caso("uma amostra ruim isolada nao pisca (Alerta)", () =>
{
    var a = Pronto();
    a.Avaliar(redeAlerta); a.Avaliar(Boa());
    var r = a.Avaliar(redeAlerta);
    return Espera(r, NivelDaQualidade.Bom, CausaDaQualidade.Nenhuma);
});
Caso("Alerta sobe para Ruim na hora", () =>
{
    var a = Pronto();
    a.Avaliar(redeAlerta); a.Avaliar(redeAlerta);
    return Espera(a.Avaliar(redeRuim), NivelDaQualidade.Ruim, CausaDaQualidade.Rede);
});
Caso("some com 2 amostras boas", () =>
{
    var a = Pronto();
    a.Avaliar(redeAlerta); a.Avaliar(redeAlerta);   // Alerta, 0 s na tela
    var r = a.Avaliar(Boa());
    if (r.Nivel == NivelDaQualidade.Bom) return "sumiu com 1 boa";
    return Espera(a.Avaliar(Boa()), NivelDaQualidade.Bom, CausaDaQualidade.Nenhuma);
});
Caso("minimo de 3 s: Ruim nao vira Alerta antes disso", () =>
{
    var a = Pronto();
    a.Avaliar(redeRuim);                               // Ruim, 0 s
    var r = a.Avaliar(redeAlerta);                     // 2 s na tela: segura
    if (r.Nivel != NivelDaQualidade.Ruim) return "desceu antes de 3 s";
    return Espera(a.Avaliar(redeAlerta), NivelDaQualidade.Alerta, CausaDaQualidade.Rede);   // 4 s: desce com 1 amostra de Alerta
});
Caso("minimo de 3 s: nao some antes disso", () =>
{
    var a = Pronto();
    a.Avaliar(redeRuim);
    var r = a.Avaliar(Boa());                          // 2 s: ainda segura
    if (r.Nivel != NivelDaQualidade.Ruim) return "sumiu antes de 3 s";
    return Espera(a.Avaliar(Boa()), NivelDaQualidade.Bom, CausaDaQualidade.Nenhuma);
});
Caso("rede ganha de aparelho e transmissor", () => Espera(Pronto().Avaliar(redeRuim with { MostradosPorS = 20, EntreguesPorS = 20 }), NivelDaQualidade.Ruim, CausaDaQualidade.Rede));
Caso("reconectando ganha de rede", () => Espera(Pronto().Avaliar(semBytes with { SrtDescartados = 10 }), NivelDaQualidade.Ruim, CausaDaQualidade.Reconectando));
Caso("rede em alerta: buraco e RTT alto", () =>
{
    var a = Pronto(); a.Avaliar(Boa() with { BuracosNoIntervalo = 1 });
    var r = a.Avaliar(Boa() with { RttMs = 300 });
    return Espera(r, NivelDaQualidade.Alerta, CausaDaQualidade.Rede);
});
Caso("3 buracos no intervalo e rede ruim", () => Espera(Pronto().Avaliar(Boa() with { BuracosNoIntervalo = 3 }), NivelDaQualidade.Ruim, CausaDaQualidade.Rede));
Caso("aparelho: chega mas nao mostra (alerta)", () => { var a = Pronto(); a.Avaliar(aparelho); return Espera(a.Avaliar(aparelho), NivelDaQualidade.Alerta, CausaDaQualidade.Aparelho); });
Caso("aparelho: mostra menos de 50% (ruim)", () => Espera(Pronto().Avaliar(Boa() with { MostradosPorS = 20 }), NivelDaQualidade.Ruim, CausaDaQualidade.Aparelho));
Caso("aparelho: fila cheia e ruim", () => Espera(Pronto().Avaliar(Boa() with { FilaCheiaAumentou = true }), NivelDaQualidade.Ruim, CausaDaQualidade.Aparelho));
Caso("aparelho: termico severo ruim, moderado alerta", () =>
{
    if (Espera(Pronto().Avaliar(Boa() with { Termico = "severe" }), NivelDaQualidade.Ruim, CausaDaQualidade.Aparelho) is { } e) return e;
    var a = Pronto(); a.Avaliar(Boa() with { Termico = "moderate" });
    return Espera(a.Avaliar(Boa() with { Termico = "moderate" }), NivelDaQualidade.Alerta, CausaDaQualidade.Aparelho);
});
Caso("aparelho: erros de buffer UDP e alerta", () => { var a = Pronto(); a.Avaliar(Boa() with { RcvbufErrosNoIntervalo = 3 }); return Espera(a.Avaliar(Boa() with { RcvbufErrosNoIntervalo = 3 }), NivelDaQualidade.Alerta, CausaDaQualidade.Aparelho); });
Caso("transmissor: poucos quadros chegando", () => { var a = Pronto(); a.Avaliar(transmissor); return Espera(a.Avaliar(transmissor), NivelDaQualidade.Alerta, CausaDaQualidade.Transmissor); });
Caso("transmissor: taxa esperada pelo p90 quando a live nao diz", () =>
{
    var a = new AvaliadorDeQualidade();
    var sem = Boa() with { FpsDaLive = 0, EntreguesPorS = 30, MostradosPorS = 30 };
    for (int i = 0; i < 10; i++) a.Avaliar(sem);   // sempre 30: e o normal dessa live, nao alerta
    return Espera(a.Avaliar(sem), NivelDaQualidade.Bom, CausaDaQualidade.Nenhuma);
});
Caso("troca de causa respeita 3 s", () =>
{
    var a = Pronto();
    a.Avaliar(redeRuim);                               // Ruim/Rede, 0 s
    var r = a.Avaliar(semBytes);                       // Reconectando, mesmo nivel: segura
    if (r.Causa != CausaDaQualidade.Rede) return "trocou antes de 3 s";
    return Espera(a.Avaliar(semBytes), NivelDaQualidade.Ruim, CausaDaQualidade.Reconectando);
});
Caso("Reiniciar zera e volta a ignorar 4 s", () =>
{
    var a = Pronto(); a.Avaliar(redeRuim); a.Reiniciar();
    return Espera(a.Avaliar(redeRuim), NivelDaQualidade.Bom, CausaDaQualidade.Nenhuma);
});

// episodios: recolher, voltar, verde
ResultadoDaQualidade Repete(AvaliadorDeQualidade a, AmostraDeQualidade x, int vezes)
{
    ResultadoDaQualidade r = default;
    for (int i = 0; i < vezes; i++) r = a.Avaliar(x);
    return r;
}
string? EstadoEh(ResultadoDaQualidade r, EstadoDoAviso e) => r.Estado == e ? null : $"estado {r.Estado}, esperava {e}";

Caso("recolhe aos 30 s do mesmo estado", () =>
{
    var a = Pronto(); Repete(a, redeRuim, 15);
    if (EstadoEh(a.Atual, EstadoDoAviso.Ruim) is { } e) return "antes de 30 s: " + e;
    return EstadoEh(a.Avaliar(redeRuim), EstadoDoAviso.Recolhido);
});
Caso("recolhido reaparece ao piorar (Alerta para Ruim)", () =>
{
    var a = Pronto(); Repete(a, redeAlerta, 18);
    if (EstadoEh(a.Atual, EstadoDoAviso.Recolhido) is { } e) return e;
    return EstadoEh(a.Avaliar(redeRuim), EstadoDoAviso.Ruim);
});
Caso("recolhido reaparece se a causa vira Reconectando", () =>
{
    var a = Pronto(); Repete(a, redeRuim, 16);
    return EstadoEh(a.Avaliar(semBytes), EstadoDoAviso.Ruim);
});
Caso("recolhido nao reaparece ao melhorar (Ruim para Alerta)", () =>
{
    var a = Pronto(); Repete(a, redeRuim, 16);
    return EstadoEh(Repete(a, redeAlerta, 3), EstadoDoAviso.Recolhido);
});
Caso("oscilacao dentro de 60 s e o mesmo episodio (continua recolhido)", () =>
{
    var a = Pronto(); Repete(a, redeRuim, 16);
    Repete(a, Boa(), 2);                               // volta a Bom
    if (a.Atual.Nivel != NivelDaQualidade.Bom) return "nao voltou a Bom";
    return EstadoEh(Repete(a, redeRuim, 2), EstadoDoAviso.Recolhido);
});
Caso("problema depois de 60 s e episodio novo (aparece)", () =>
{
    var a = Pronto(); Repete(a, redeRuim, 16);
    Repete(a, Boa(), 33);                              // 66 s bons
    return EstadoEh(a.Avaliar(redeRuim), EstadoDoAviso.Ruim);
});
Caso("verde so depois de episodio de 8 s e 3 amostras boas", () =>
{
    var a = Pronto(); Repete(a, redeRuim, 6);          // ~10 s de problema
    Repete(a, Boa(), 2);
    if (EstadoEh(a.Atual, EstadoDoAviso.Bom) is { } e) return "com 2 boas: " + e;
    var r = a.Avaliar(Boa());
    if (EstadoEh(r, EstadoDoAviso.Normalizado) is { } e2) return e2;
    if (r.Frase != "Tudo certo de novo") return "frase " + r.Frase;
    if (EstadoEh(a.Avaliar(Boa()), EstadoDoAviso.Normalizado) is { } e3) return "sumiu antes de 3 s: " + e3;
    return EstadoEh(a.Avaliar(Boa()), EstadoDoAviso.Bom);
});
Caso("problema curto (menos de 8 s) nao ganha verde", () =>
{
    var a = Pronto(); Repete(a, redeRuim, 2);
    for (int i = 0; i < 6; i++) if (a.Avaliar(Boa()).Estado == EstadoDoAviso.Normalizado) return "mostrou o verde";
    return null;
});
Caso("episodio recolhido tambem ganha verde ao normalizar", () =>
{
    var a = Pronto(); Repete(a, redeRuim, 16);
    return EstadoEh(Repete(a, Boa(), 3), EstadoDoAviso.Normalizado);
});
Caso("problema durante o verde troca direto, sem passar por Bom", () =>
{
    var a = Pronto(); Repete(a, redeRuim, 6); Repete(a, Boa(), 3);
    if (a.Atual.Estado != EstadoDoAviso.Normalizado) return "nao chegou no verde";
    return EstadoEh(a.Avaliar(redeRuim), EstadoDoAviso.Ruim);
});

// ---------------------------------------------------------------- o avaliador só com Rede e Reconectando (o que o Windows usa)

Caso("so-rede: aparelho e transmissor nao avisam", () =>
{
    var a = Pronto(somenteRede: true);
    foreach (var x in new[] { aparelho, aparelho, transmissor, transmissor, Boa() with { FilaCheiaAumentou = true }, Boa() with { Termico = "severe" }, Boa() with { RcvbufErrosNoIntervalo = 5 } })
        if (a.Avaliar(x).Estado != EstadoDoAviso.Bom) return "avisou por causa de aparelho ou transmissor";
    return null;
});
Caso("so-rede: sem taxa de quadros nao da falso alarme (o que o Windows manda)", () =>
{
    var a = new AvaliadorDeQualidade(somenteRede: true);
    var semFps = Boa() with { EntreguesPorS = 0, MostradosPorS = 0, FpsDaLive = 0, Termico = "" };
    for (int i = 0; i < 20; i++) if (a.Avaliar(semFps).Estado != EstadoDoAviso.Bom) return "avisou sem motivo";
    return null;
});
Caso("so-rede: rede e reconectando valem igual", () =>
{
    if (Espera(Pronto(true).Avaliar(redeRuim), NivelDaQualidade.Ruim, CausaDaQualidade.Rede) is { } e1) return e1;
    if (Espera(Pronto(true).Avaliar(semBytes), NivelDaQualidade.Ruim, CausaDaQualidade.Reconectando) is { } e2) return e2;
    var a = Pronto(true); a.Avaliar(redeAlerta);
    return Espera(a.Avaliar(redeAlerta), NivelDaQualidade.Alerta, CausaDaQualidade.Rede);
});
Caso("frases iguais as do Android", () =>
{
    var a = Pronto(true);
    if (a.Avaliar(semBytes).Frase != "Reconectando com quem transmite…") return "reconectando: " + a.Atual.Frase;
    var b = Pronto(true);
    if (b.Avaliar(redeRuim).Frase != "Rede instável: partes da imagem chegam atrasadas") return "rede ruim: " + b.Atual.Frase;
    var c = Pronto(true); c.Avaliar(redeAlerta);
    return c.Avaliar(redeAlerta).Frase == "Rede oscilando" ? null : "alerta: " + c.Atual.Frase;
});

// ---------------------------------------------------------------- a conta dos RCV-DROPPED do SRT

Caso("srt: RCV-DROPPED simples conta os pacotes", () =>
    SrtDescartes.Contar("22:33:21.677 [ffplay] 22:33:21.676000/!W:SRT.br: @259076239: RCV-DROPPED 2 packet(s). Packet seqno %1570470452 delayed for 0.645 ms ") == 2 ? null : "esperava 2");
Caso("srt: sem a marca de data do log tambem conta", () =>
    SrtDescartes.Contar("[warning] SRT.br: @1: RCV-DROPPED 564 packet(s). Packet seqno %1943982992 delayed for 1013.743 ms") == 564 ? null : "esperava 564");
Caso("srt: ++SUPPRESSED não entra na conta (são linhas antigas, de antes desta janela)", () =>
{
    long n = SrtDescartes.Contar("!W:SRT.br: @1000238203: RCV-DROPPED 4 packet(s). Packet seqno %356023486 delayed for 55.510 ms ++SUPPRESSED: 8");
    return n == 4 ? null : $"esperava 4, veio {n}";
});
Caso("srt: linha de 2026-11-30 com 148 suprimidas não deixa o aviso vermelho", () =>
{
    long n = SrtDescartes.Contar("15:12:06.081000/!W:SRT.br: @802715454: RCV-DROPPED 5 packet(s). Packet seqno %412468189 delayed for 49.822 ms ++SUPPRESSED: 148");
    if (n != 5) return $"esperava 5, veio {n}";
    // 5 numa janela de ~4400 pacotes recebidos fica abaixo de 0,5%
    var r = Pronto().Avaliar(Boa() with { SrtRecebidos = 4400, SrtDescartados = n });
    return r.Nivel == NivelDaQualidade.Ruim ? "ficou Ruim com 5 descartes em 4400" : null;
});
Caso("srt: outras linhas e ruido valem zero", () =>
{
    foreach (var l in new[] { "", "   ", "Packet corrupt", "RCV-DROPPED", "RCV-DROPPED packets", "++SUPPRESSED: 9", "[mpv-live] Exiting... (End of file)", "RCV-DROPPED 99999999999999999999 packet(s)" })
        if (SrtDescartes.Contar(l) != 0) return $"contou em \"{l}\"";
    return SrtDescartes.Contar(null) == 0 ? null : "null contou";
});

// ---------------------------------------------------------------- a montagem da amostra (QualidadeDaLive)

(QualidadeDaLive Q, List<string> Log, List<ResultadoDaQualidade> Mudancas) NovaQ(string rotulo = "abc")
{
    var log = new List<string>();
    var mudancas = new List<ResultadoDaQualidade>();
    var q = new QualidadeDaLive(log.Add, rotulo);
    q.Mudou += mudancas.Add;
    return (q, log, mudancas);
}
// baseline + 3 amostras boas (os 4 primeiros segundos são ignorados)
void Aquece(QualidadeDaLive q, Live l) { for (int i = 0; i < 4; i++) q.Passo(l.Boa(), 2); }

Caso("amostra: a primeira leitura so marca o ponto de partida", () =>
{
    var (q, log, m) = NovaQ(); var l = new Live();
    q.Passo(l.Ler() with { Rede = l.Ler().Rede with { PacotesPerdidos = 500 } }, 2);
    return log.Count == 0 && m.Count == 0 && q.Atual.Estado == EstadoDoAviso.Bom ? null : "avaliou na primeira leitura";
});
Caso("amostra: perda de 3% em 2 amostras e Alerta de rede (amarelo)", () =>
{
    var (q, log, _) = NovaQ(); var l = new Live(); Aquece(q, l);
    q.Passo(l.Com(perdidos: 31), 2);
    if (q.Atual.Estado != EstadoDoAviso.Bom) return "avisou com 1 amostra";
    q.Passo(l.Com(perdidos: 31), 2);
    if (q.Atual.Estado != EstadoDoAviso.Alerta || q.Atual.Causa != CausaDaQualidade.Rede) return $"veio {q.Atual.Estado}/{q.Atual.Causa}";
    return q.Atual.Frase == "Rede oscilando" && log.Count == 1 ? null : $"frase \"{q.Atual.Frase}\", {log.Count} linha(s) no log";
});
Caso("amostra: perda de 1,5% (abaixo de 2%) nao avisa", () =>
{
    var (q, log, _) = NovaQ(); var l = new Live(); Aquece(q, l);
    for (int i = 0; i < 6; i++) q.Passo(l.Com(perdidos: 15), 2);
    return q.Atual.Estado == EstadoDoAviso.Bom && log.Count == 0 ? null : $"avisou: {q.Atual.Estado}";
});
Caso("amostra: descartes do SRT acima de 0,5% dos recebidos e Ruim na hora (vermelho)", () =>
{
    var (q, _, _) = NovaQ(); var l = new Live(); Aquece(q, l);
    q.Passo(l.Com(descartados: 4), 2);   // 0,4%
    if (q.Atual.Estado != EstadoDoAviso.Bom) return "avisou com 0,4%";
    q.Passo(l.Com(descartados: 6), 2);   // 0,6%
    return q.Atual.Estado == EstadoDoAviso.Ruim && q.Atual.Causa == CausaDaQualidade.Rede && q.Atual.Frase.StartsWith("Rede instável") ? null : $"veio {q.Atual.Estado}/{q.Atual.Causa}";
});
Caso("amostra: tunel Lost e Reconectando na hora", () =>
{
    var (q, _, _) = NovaQ(); var l = new Live(); Aquece(q, l);
    l.Conectado = false;
    q.Passo(l.Boa(), 2);
    return q.Atual.Estado == EstadoDoAviso.Ruim && q.Atual.Causa == CausaDaQualidade.Reconectando && q.Atual.Frase == "Reconectando com quem transmite…" ? null : $"veio {q.Atual.Estado}/{q.Atual.Causa}";
});
Caso("amostra: sem bytes no intervalo e Reconectando", () =>
{
    var (q, _, _) = NovaQ(); var l = new Live(); Aquece(q, l);
    q.Passo(l.Ler(), 2);   // nada novo chegou
    return q.Atual.Causa == CausaDaQualidade.Reconectando ? null : $"veio {q.Atual.Estado}/{q.Atual.Causa}";
});
Caso("amostra: os 4 primeiros segundos de uma ligacao sao ignorados", () =>
{
    var (q, log, _) = NovaQ(); var l = new Live();
    q.Passo(l.Boa(), 2);                 // ponto de partida
    q.Passo(l.Com(descartados: 50), 2);  // 2 s
    q.Passo(l.Com(descartados: 50), 2);  // 4 s
    if (q.Atual.Estado != EstadoDoAviso.Bom || log.Count != 0) return "avisou dentro dos 4 s";
    q.Passo(l.Com(descartados: 50), 2);
    return q.Atual.Estado == EstadoDoAviso.Ruim ? null : "nao avisou depois dos 4 s";
});
Caso("amostra: sem video ainda, nada e avaliado", () =>
{
    var (q, log, _) = NovaQ(); var l = new Live { Video = false };
    for (int i = 0; i < 10; i++) { l.Conectado = false; q.Passo(l.Boa(), 2); }
    return q.Atual.Estado == EstadoDoAviso.Bom && log.Count == 0 ? null : "avaliou sem vídeo";
});
Caso("amostra: player reaberto (video some) zera e volta a ignorar 4 s", () =>
{
    var (q, log, m) = NovaQ(); var l = new Live(); Aquece(q, l);
    q.Passo(l.Com(descartados: 50), 2);
    if (q.Atual.Estado != EstadoDoAviso.Ruim) return "nao chegou em Ruim";
    l.Video = false; q.Passo(l.Boa(), 2);   // o player reabriu: a imagem sumiu
    if (q.Atual.Estado != EstadoDoAviso.Bom || m[^1].Estado != EstadoDoAviso.Bom) return "o aviso ficou depois do player reabrir";
    l.Video = true;
    q.Passo(l.Boa(), 2);                    // volta a ter imagem: ponto de partida
    q.Passo(l.Com(descartados: 50), 2); q.Passo(l.Com(descartados: 50), 2);   // 4 s ignorados de novo
    if (q.Atual.Estado != EstadoDoAviso.Bom) return "avisou dentro dos 4 s depois de reabrir";
    q.Passo(l.Com(descartados: 50), 2);
    return q.Atual.Estado == EstadoDoAviso.Ruim ? null : "nao voltou a medir";
});
Caso("amostra: player fechado (nao ativo) zera", () =>
{
    var (q, _, _) = NovaQ(); var l = new Live(); Aquece(q, l);
    q.Passo(l.Com(descartados: 50), 2);
    l.PlayerAtivo = false; q.Passo(l.Boa(), 2);
    return q.Atual.Estado == EstadoDoAviso.Bom ? null : "ficou o aviso";
});
Caso("amostra: totais que voltam atras (tunel novo) reiniciam, sem avaliar a diferenca negativa", () =>
{
    var (q, _, _) = NovaQ(); var l = new Live(); Aquece(q, l);
    q.Passo(l.Com(descartados: 50), 2);
    var novo = new Live();   // contadores de volta a zero
    q.Passo(novo.Boa(), 2);
    return q.Atual.Estado == EstadoDoAviso.Bom ? null : $"veio {q.Atual.Estado}";
});
Caso("amostra: RTT desconhecido (-1) nao e alerta", () =>
{
    var (q, _, _) = NovaQ(); var l = new Live { Rtt = -1 }; Aquece(q, l);
    for (int i = 0; i < 4; i++) q.Passo(l.Boa(), 2);
    return q.Atual.Estado == EstadoDoAviso.Bom ? null : "avisou com RTT -1";
});
Caso("amostra: RTT acima de 250 ms e Rede oscilando", () =>
{
    var (q, _, _) = NovaQ(); var l = new Live { Rtt = 300 }; Aquece(q, l);
    q.Passo(l.Boa(), 2); q.Passo(l.Boa(), 2);
    return q.Atual.Estado == EstadoDoAviso.Alerta && q.Atual.Causa == CausaDaQualidade.Rede ? null : $"veio {q.Atual.Estado}";
});
Caso("amostra: verde Tudo certo de novo depois de episodio de 8 s ou mais", () =>
{
    var (q, log, _) = NovaQ(); var l = new Live(); Aquece(q, l);
    for (int i = 0; i < 6; i++) q.Passo(l.Com(descartados: 50), 2);
    for (int i = 0; i < 3; i++) q.Passo(l.Boa(), 2);
    return q.Atual.Estado == EstadoDoAviso.Normalizado && q.Atual.Frase == "Tudo certo de novo" && log.Any(x => x.Contains("Tudo certo de novo")) ? null : $"veio {q.Atual.Estado}";
});
Caso("amostra: duas lives, cada uma com o seu avaliador, nao se misturam", () =>
{
    var (a, _, _) = NovaQ("a"); var (b, _, _) = NovaQ("b");
    var la = new Live(); var lb = new Live();
    Aquece(a, la); Aquece(b, lb);
    a.Passo(la.Com(descartados: 50), 2);
    b.Passo(lb.Boa(), 2);
    return a.Atual.Estado == EstadoDoAviso.Ruim && b.Atual.Estado == EstadoDoAviso.Bom ? null : $"a={a.Atual.Estado}, b={b.Atual.Estado}";
});

// o log: uma linha so quando o estado exibido muda; sem IP nem nome
Caso("log: uma linha por mudanca, nunca uma por amostra", () =>
{
    var (q, log, m) = NovaQ(); var l = new Live(); Aquece(q, l);
    for (int i = 0; i < 4; i++) q.Passo(l.Com(descartados: 50), 2);   // Ruim, mantido por 8 s
    if (log.Count != 1 || m.Count != 1) return $"{log.Count} linha(s) e {m.Count} mudança(s) com Ruim mantido";
    return null;
});
Caso("log: o recolhimento e o fim do problema tambem registram, e so uma vez cada", () =>
{
    var (q, log, _) = NovaQ(); var l = new Live(); Aquece(q, l);
    for (int i = 0; i < 20; i++) q.Passo(l.Com(descartados: 50), 2);   // Ruim por 40 s: recolhe aos 30 s
    int apos = log.Count;
    for (int i = 0; i < 3; i++) q.Passo(l.Com(descartados: 50), 2);   // continua recolhido: nada novo
    if (log.Count != apos) return "registrou de novo estando recolhido";
    return log.Count == 2 && log[1].Contains("recolhido") ? null : $"{log.Count} linha(s): {string.Join(" | ", log)}";
});
Caso("log: formato da linha de Ruim", () =>
{
    var (q, log, _) = NovaQ("sessao-1"); var l = new Live(); Aquece(q, l);
    q.Passo(l.Com(perdidos: 32, descartados: 12), 2);
    string esperado = "Aviso de qualidade: Ruim (Rede): Rede instável: partes da imagem chegam atrasadas (perda 3,1%, descartados 12, ligação sessao-1)";
    return log.Count == 1 && log[0] == esperado ? null : $"veio \"{log.FirstOrDefault()}\"";
});
Caso("log: reconectando", () =>
{
    var (q, log, _) = NovaQ(); var l = new Live(); Aquece(q, l);
    l.Conectado = false; q.Passo(l.Boa(), 2);
    return log.Count == 1 && log[0].StartsWith("Aviso de qualidade: Ruim (Reconectando): Reconectando com quem transmite…") ? null : $"veio \"{log.FirstOrDefault()}\"";
});
Caso("log: sem IP nem nome de pessoa", () =>
{
    var (q, log, _) = NovaQ("sessao-1"); var l = new Live(); Aquece(q, l);
    for (int i = 0; i < 8; i++) q.Passo(l.Com(perdidos: 40, descartados: 9), 2);
    l.Conectado = false; q.Passo(l.Boa(), 2);
    foreach (var linha in log)
        if (System.Text.RegularExpressions.Regex.IsMatch(linha, @"\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}|:\d{4,5}\b")) return "tem IP ou porta: " + linha;
    return log.Count >= 2 ? null : "sem linhas";
});

// ---------------------------------------------------------------- a vigia do player (PlayerTravado / PlayerDesistiu): causa Aparelho mesmo com somenteRede

Caso("player travado: Ruim/Aparelho com a frase de recuperar, mesmo com somenteRede (e sem rede ruim)", () =>
{
    var a = Pronto(somenteRede: true);
    var r = a.Avaliar(Boa() with { PlayerTravado = true });
    if (r.Nivel != NivelDaQualidade.Ruim || r.Causa != CausaDaQualidade.Aparelho || r.Estado != EstadoDoAviso.Ruim) return $"veio {r.Nivel}/{r.Causa}/{r.Estado}";
    return r.Frase == "A imagem travou no seu PC; recuperando…" ? null : "frase: " + r.Frase;
});
Caso("player travado: a vigia que desistiu muda a frase para fechar e abrir a live", () =>
{
    var a = Pronto(somenteRede: true);
    a.Avaliar(Boa() with { PlayerTravado = true });
    var r = a.Avaliar(Boa() with { PlayerDesistiu = true });
    return r.Causa == CausaDaQualidade.Aparelho && r.Frase == "A imagem travou no seu PC. Feche e abra a live de novo." ? null : $"veio {r.Causa}: {r.Frase}";
});
Caso("player travado: rede ruim continua sendo Rede (a causa mais antiga na ordem)", () =>
{
    var a = Pronto(somenteRede: true);
    var r = a.Avaliar(redeRuim with { PlayerTravado = true });
    return r.Causa == CausaDaQualidade.Rede ? null : "veio " + r.Causa;
});
Caso("player travado: voltou ao normal, volta a Bom e fecha o episodio", () =>
{
    var a = Pronto(somenteRede: true);
    for (int i = 0; i < 4; i++) a.Avaliar(Boa() with { PlayerTravado = true });
    ResultadoDaQualidade r = default;
    for (int i = 0; i < 4; i++) r = a.Avaliar(Boa());
    return r.Nivel == NivelDaQualidade.Bom && r.Causa == CausaDaQualidade.Nenhuma ? null : $"veio {r.Nivel}/{r.Causa}";
});
Caso("player travado: sem a entrada o Windows (somenteRede) continua sem causa de aparelho", () =>
{
    var a = Pronto(somenteRede: true);
    var r = a.Avaliar(aparelho);
    return r.Nivel == NivelDaQualidade.Bom ? null : $"veio {r.Nivel}/{r.Causa}";
});
Caso("player travado: o Aparelho do Android mantem a frase do celular", () =>
{
    var a = Pronto();
    a.Avaliar(aparelho);
    var r = a.Avaliar(aparelho);   // Alerta pede 2 amostras seguidas
    return r.Causa == CausaDaQualidade.Aparelho && r.Frase == "O celular não está dando conta (decodificação/temperatura)" ? null : $"veio {r.Causa}: {r.Frase}";
});
Caso("player travado: nos primeiros 4 s depois do primeiro quadro nao avisa", () =>
{
    var a = new AvaliadorDeQualidade(somenteRede: true);
    var r = a.Avaliar(Boa() with { PlayerTravado = true });
    return r.Nivel == NivelDaQualidade.Bom ? null : "avisou dentro dos 4 s";
});
Caso("player travado: nao recolhe enquanto a vigia esta travada ou desistida (mesmo depois de 30 s), e a troca de frase mantem o aviso", () =>
{
    var a = Pronto(somenteRede: true);
    ResultadoDaQualidade r = default;
    for (int i = 0; i < 20; i++) r = a.Avaliar(Boa() with { PlayerTravado = true });   // 40 s recuperando
    if (r.Estado != EstadoDoAviso.Ruim) return "recolheu recuperando: " + r.Estado;
    for (int i = 0; i < 20; i++) r = a.Avaliar(Boa() with { PlayerDesistiu = true });   // mais 40 s com a frase de fechar e abrir
    return r.Estado == EstadoDoAviso.Ruim && r.Frase.Contains("Feche e abra") ? null : $"{r.Estado}: {r.Frase}";
});
Caso("player travado: sem a vigia, o mesmo estado ainda recolhe aos 30 s (caso do Android intacto)", () =>
{
    var a = Pronto(somenteRede: true);
    ResultadoDaQualidade r = default;
    for (int i = 0; i < 20; i++) r = a.Avaliar(redeRuim);
    return r.Estado == EstadoDoAviso.Recolhido ? null : "veio " + r.Estado;
});
Caso("amostra: a vigia (leitura PlayerTravado) leva a Ruim/Aparelho, loga uma vez por frase e a volta ao normal limpa", () =>
{
    var (q, log, m) = NovaQ(); var l = new Live(); Aquece(q, l);
    l.PlayerTravado = true; q.Passo(l.Boa(), 2);
    if (q.Atual.Estado != EstadoDoAviso.Ruim || q.Atual.Causa != CausaDaQualidade.Aparelho) return $"veio {q.Atual.Estado}/{q.Atual.Causa}";
    q.Passo(l.Boa(), 2);   // o mesmo estado: nada novo no log
    if (log.Count != 1 || !log[0].StartsWith("Aviso de qualidade: Ruim (Aparelho): A imagem travou no seu PC; recuperando…")) return $"{log.Count} linha(s): {string.Join(" | ", log)}";
    l.PlayerTravado = false; l.PlayerDesistiu = true; q.Passo(l.Boa(), 2);   // a vigia desistiu: outra frase, mesma causa
    if (log.Count != 2 || !log[1].Contains("Feche e abra a live de novo") || m.Count != 2) return $"desistiu: {log.Count} linha(s): {string.Join(" | ", log)}";
    l.PlayerDesistiu = false;
    for (int i = 0; i < 4; i++) q.Passo(l.Boa(), 2);
    return q.Atual.Estado is EstadoDoAviso.Bom or EstadoDoAviso.Normalizado ? null : "ficou " + q.Atual.Estado;
});

linhas.ForEach(Console.WriteLine);
Console.WriteLine(falhas == 0 ? "Todos passaram." : $"{falhas} falha(s).");
return falhas == 0 ? 0 : 1;

// uma live fictícia: totais que só crescem, como os do túnel e do player
sealed class Live
{
    public long Bytes, Recebidos, Perdidos, Descartados;
    public bool Conectado = true, PlayerAtivo = true, Video = true, PlayerTravado, PlayerDesistiu;
    public double Rtt = 40;
    public LeituraDeQualidade Boa() { Bytes += 1_000_000; Recebidos += 1000; return Ler(); }
    public LeituraDeQualidade Com(long perdidos = 0, long descartados = 0) { Bytes += 1_000_000; Recebidos += 1000; Perdidos += perdidos; Descartados += descartados; return Ler(); }
    public LeituraDeQualidade Ler() => new(new LeituraDeRede(Conectado, Bytes, Recebidos, Perdidos, Rtt), PlayerAtivo, Video, Descartados, PlayerTravado, PlayerDesistiu);
}

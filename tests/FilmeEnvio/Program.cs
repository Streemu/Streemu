using Streemu.Filme;

// Quando o envio do filme abre uma época nova (spec 011): a RegraDeEpoca, simulada no tempo em passos de 400 ms (o mesmo ritmo do Seguir do anfitrião).
// Caso de campo de 2026-12-05 e 06: um filme teve 110 épocas em 14 min sem ninguém pular, e cada época derrubava o SRT de todos os espectadores.
// Os três laços do campo (A, B e C) são reproduzidos aqui e provados com a regra nova; os mesmos cenários contra a regra ANTIGA (copiada abaixo) têm que mostrar o laço,
// senão o teste não pegaria o bug. Cada caso imprime "OK    filme-envio-nome" ou "FALHA filme-envio-nome : motivo". Sem janela, sem rede, sem ffmpeg, sem mpv.

int falhas = 0;
void Caso(string nome, Action f)
{
    try { f(); Console.WriteLine("OK    filme-envio-" + nome); }
    catch (Exception e) { falhas++; Console.WriteLine($"FALHA filme-envio-{nome} : {e.Message}"); }
}
void Exige(bool ok, string msg) { if (!ok) throw new Exception(msg); }
string Tempos(IEnumerable<Abertura> l) => string.Join(", ", l.Take(14).Select(a => $"{a.T:0.0}s"));

Func<EstadoDeEpoca, DecisaoDeEpoca> nova = e => RegraDeEpoca.Decidir(e);
Func<EstadoDeEpoca, DecisaoDeEpoca> antiga = RegraAntiga.Decidir;

// ------------------------------------------------------------------ o freio

Caso("intervalo-3-6-12-24", () =>
{
    double[] esperado = [3, 6, 12, 24, 24, 24, 24];
    for (int k = 0; k < esperado.Length; k++)
        Exige(RegraDeEpoca.IntervaloMinimoS(k) == esperado[k], $"depois de {k} reaberturas seguidas o intervalo deveria ser {esperado[k]} s e é {RegraDeEpoca.IntervaloMinimoS(k)}");
    Exige(RegraDeEpoca.IntervaloMinimoS(-5) == 3 && RegraDeEpoca.IntervaloMinimoS(1000) == 24, "fora da faixa o intervalo fica entre 3 e 24 s");
});

Caso("contagem-zera-com-pulo-e-epoca-longa", () =>
{
    Exige(RegraDeEpoca.ProximaContagem(0, false, 4) == 1 && RegraDeEpoca.ProximaContagem(3, false, 10) == 4, "reabertura sem pulo soma uma");
    Exige(RegraDeEpoca.ProximaContagem(3, true, 1) == 0, "pulo real zera");
    Exige(RegraDeEpoca.ProximaContagem(3, false, 30.5) == 0, "trocar uma época que viveu mais de 30 s zera");
    Exige(RegraDeEpoca.ProximaContagem(3, false, 30) == 4, "30 s exatos ainda não é época longa");
});

// ------------------------------------------------------------------ laço A: a época começa no quadro-chave anterior ao ponto e o envio a reabria antes de alcançá-lo

Caso("laco-a-tocando-nao-reabre", () =>
{
    foreach (double inicio in new[] { 488.0, 484.3, 481.0, 300.0, 3.063, 1234.5 })
    {
        var s = new Sim(nova) { Vel = 3 };
        s.Entrar(); s.Posicionar(inicio, tocando: true);
        s.Rodar(120);
        Exige(s.Epocas == 1, $"tocando de {inicio} s a regra reabriu {s.Epocas - 1} vez(es) sem ninguém pular: {Tempos(s.Aberturas.Skip(1))}");
        Exige(s.PtsMax > s.Pos, $"o envio deveria ter alcançado a posição ({s.PtsMax:0.#} contra {s.Pos:0.#})");
    }
});

Caso("laco-a-pausado-nao-reabre", () =>
{
    var s = new Sim(nova) { Vel = 3 };
    s.Entrar(); s.Posicionar(3.063, tocando: false);
    s.Rodar(60);
    Exige(s.Epocas == 1, $"pausado em 3,063 s a regra reabriu {s.Epocas - 1} vez(es): {Tempos(s.Aberturas.Skip(1))}");
});

Caso("laco-a-regra-antiga-reabre", () =>
{
    // o mesmo cenário contra a regra antiga: tem que mostrar o laço (senão o teste acima não provaria nada)
    // o quadro-chave anterior fica 5,2 s atrás do ponto (o maior atraso possível é ~10 s): a época sai dele, o envio ainda não alcançou e a regra antiga reabria a cada passada
    var s = new Sim(antiga) { Vel = 3 };
    s.Entrar(); s.Posicionar(484.3, tocando: true);
    s.Rodar(25);
    Exige(s.Epocas - 1 >= 4, $"a regra antiga deveria reabrir várias vezes sem ninguém pular (no campo: 110 épocas em 14 min) e reabriu {s.Epocas - 1}: {Tempos(s.Aberturas)}");
    Exige(s.Aberturas.Skip(1).All(a => !a.Pulo), "nenhuma dessas reaberturas foi por pulo (ninguém pulou)");
    Console.WriteLine($"      (regra antiga, ponto 5,2 s à frente do quadro-chave: {s.Epocas - 1} reaberturas em 25 s, em {Tempos(s.Aberturas.Skip(1))})");
});

Caso("fonte-que-anda-devagar-nao-reabre-mas-a-que-parou-sim", () =>
{
    // a fonte lê a 0,6x (menos que o filme anda): atrasa, mas avança: não reabre (reabrir recomeça do mesmo quadro-chave e joga fora o que já foi mandado)
    var devagar = new Sim(nova) { Vel = 0.6 };
    devagar.Entrar(); devagar.Posicionar(100, tocando: true);
    devagar.Rodar(40);
    Exige(devagar.Epocas == 1, $"fonte lenta que ainda anda reabriu {devagar.Epocas - 1} vez(es)");
    // a fonte parou de avançar de vez (pipe travado): passado o tempo de abertura, reabre, e com o freio
    var parada = new Sim(nova) { Vel = 0 };
    parada.Entrar(); parada.Posicionar(100, tocando: true);
    parada.Rodar(120);
    Exige(parada.Epocas >= 2, "a fonte parada tinha que ser reaberta alguma vez");
    ConferirFreio(parada, "fonte parada");
});

// ------------------------------------------------------------------ laço B: a saída dormia 5 s por reabertura de troca de época

Caso("laco-b-troca-de-epoca-nao-conta", () =>
{
    int rapidas = 0;
    for (int i = 0; i < 40; i++)
    {
        var (r, espera) = RegraDeEpoca.DepoisDaSaida(rapidas, mesmaEpoca: false, viveuS: 1.0);
        Exige(r == 0 && espera == 100, $"a troca de época #{i} contou como saída rápida (rápidas={r}, espera={espera} ms)");
        rapidas = r;
    }
});

Caso("laco-b-epocas-do-laco-a-antigo-faziam-dormir", () =>
{
    // as épocas do laço A (regra antiga) derrubam o SRT em menos de 3 s, uma depois da outra: a saída ANTIGA contava todas e dormia 5 s; a nova não dorme nunca
    var s = new Sim(antiga) { Vel = 1.4, PrimeiroS = 1.5 };
    s.Entrar(); s.Posicionar(480, tocando: true);
    s.Rodar(30);
    int antigaRapidas = 0, antigaDormiu = 0, novaRapidas = 0, novaDormiu = 0;
    for (int i = 1; i < s.Aberturas.Count; i++)
    {
        double viveu = s.Aberturas[i].T - s.Aberturas[i - 1].T;
        antigaRapidas = viveu < 3 ? antigaRapidas + 1 : 0;
        if (antigaRapidas >= 5) antigaDormiu++;
        var (r, espera) = RegraDeEpoca.DepoisDaSaida(novaRapidas, mesmaEpoca: false, viveu);
        novaRapidas = r; if (espera >= 5000) novaDormiu++;
    }
    Exige(antigaDormiu >= 1, "a saída antiga deveria dormir 5 s com tantas épocas rápidas seguidas");
    Exige(novaDormiu == 0, $"a saída nova dormiu {novaDormiu} vez(es) por troca de época");
});

Caso("laco-b-queda-sozinha-na-mesma-epoca-ainda-freia", () =>
{
    // o SRT cai sozinho (ffmpeg morrendo ao abrir) 5 vezes seguidas na mesma época: aqui a espera de 5 s continua valendo
    int rapidas = 0, espera = 100;
    for (int i = 0; i < 4; i++) { (rapidas, espera) = RegraDeEpoca.DepoisDaSaida(rapidas, true, 0.5); Exige(espera == 100, $"dormiu cedo demais (queda #{i + 1})"); }
    (rapidas, espera) = RegraDeEpoca.DepoisDaSaida(rapidas, true, 0.5);
    Exige(espera == 5000, "a quinta queda rápida seguida na mesma época deveria esperar 5 s");
    (rapidas, espera) = RegraDeEpoca.DepoisDaSaida(rapidas, true, 20);
    Exige(rapidas == 0 && espera == 100, "um SRT que viveu 20 s zera a conta");
    (rapidas, espera) = RegraDeEpoca.DepoisDaSaida(4, false, 0.5);
    Exige(rapidas == 0 && espera == 100, "a troca de época no meio da conta também a zera");
});

// ------------------------------------------------------------------ laço C: o primeiro quadro-chave da época não contou como início do espectador

Caso("laco-c-pausado-para-em-2", () =>
{
    var s = new Sim(nova) { Vel = 2.4, PerdeOPrimeiro = true };
    s.Entrar(); s.Posicionar(3.1, tocando: false);
    s.Rodar(300);
    Exige(s.Epocas - 1 == 2, $"a Sessão parada no mesmo ponto só reabre 2 vezes seguidas (foram {s.Epocas - 1}): {Tempos(s.Aberturas.Skip(1))}");
    ConferirFreio(s, "laço C pausado");
    Console.WriteLine($"      (regra nova no laço C pausado: {s.Epocas - 1} reaberturas em 300 s, em {Tempos(s.Aberturas.Skip(1))}; a antiga: 57)");
    // espectador novo, pulo e voltar a tocar levantam o limite
    int antes = s.Epocas;
    s.Entrar(); s.Rodar(60);
    Exige(s.Epocas - antes == 2, $"o espectador novo devolve mais 2 tentativas (vieram {s.Epocas - antes})");
});

Caso("laco-c-tocando-resolve", () =>
{
    // parado, o limite de 2 segura o laço; ao voltar a tocar o ponto sai do quadro-chave perdido e a época deixa de ser reaberta
    var s = new Sim(nova) { Vel = 2.4, PerdeOPrimeiro = true };
    s.Entrar(); s.Posicionar(3.1, tocando: false);
    s.Rodar(120);
    Exige(s.Epocas - 1 == 2, "pré-condição: 2 reaberturas paradas");
    s.Posicionar(s.Pos, tocando: true);
    s.Rodar(200);
    int fim = s.Epocas;
    s.Rodar(100);
    Exige(s.Epocas == fim, $"depois de voltar a tocar a regra ainda reabria ({s.Epocas - fim} vezes nos últimos 100 s): {Tempos(s.Aberturas.Skip(fim - 3))}");
    Exige(s.PtsMax > s.Pos, "o envio deveria estar à frente da posição");
    ConferirFreio(s, "laço C tocando");
});

Caso("laco-c-regra-antiga-reabre-para-sempre", () =>
{
    var s = new Sim(antiga) { Vel = 2.4, PerdeOPrimeiro = true };
    s.Entrar(); s.Posicionar(3.1, tocando: false);
    s.Rodar(300);
    Exige(s.Epocas - 1 >= 40, $"a regra antiga deveria reabrir a cada ~5 s (cerca de 60 em 300 s) e reabriu {s.Epocas - 1}");
    Console.WriteLine($"      (regra antiga no laço C: {s.Epocas - 1} reaberturas em 300 s; a nova: veja o caso anterior)");
});

// ------------------------------------------------------------------ o que NÃO pode mudar

Caso("pulo-real-abre-na-hora-e-zera-o-freio", () =>
{
    var s = new Sim(nova) { Vel = 2.4, PerdeOPrimeiro = true };
    s.Entrar(); s.Posicionar(3.1, tocando: false);
    s.Rodar(60);
    s.Pular(20); s.Passo();   // uma época recém-aberta (idade 0)
    s.Seguidas = 4;           // e o freio no alto
    // o anfitrião pula para bem além do que foi mandado
    int antes = s.Epocas;
    s.Pular(900);
    s.Passo();
    Exige(s.Epocas == antes + 1, $"o pulo real não abriu uma época no mesmo passo de 400 ms (épocas {antes} -> {s.Epocas})");
    Exige(s.Aberturas[^1].Pulo, "a época do pulo deveria ser marcada como de pulo");
    Exige(s.Seguidas == 0, $"o pulo real deveria zerar o freio (seguidas={s.Seguidas})");
    // e um pulo logo em seguida também abre na hora, com a época nova recém-aberta
    s.Pular(40); s.Passo();
    Exige(s.Epocas == antes + 2, "o segundo pulo, com a época de 0,4 s, também deveria abrir na hora");
});

Caso("pulo-dentro-do-que-ja-foi-mandado-nao-abre", () =>
{
    var s = new Sim(nova) { Vel = 3 };
    s.Entrar(); s.Posicionar(100, tocando: true);
    s.Rodar(30); // o envio está ~30 s à frente
    int antes = s.Epocas;
    s.Pular(s.Pos + 8); s.Passo(); // para frente, até o último quadro-chave mandado
    s.Pular(s.Pos - 5); s.Passo(); // para trás, dentro do que o espectador guardou
    Exige(s.Epocas == antes, "pular para um ponto que quem assiste já tem não pode abrir época");
});

Caso("espectador-que-entra-no-meio-abre-uma-epoca", () =>
{
    // (velocidade do envio, idade da época quando o espectador entra, épocas esperadas). Cedo demais (1 s) o trecho guardado ainda começa no quadro-chave da época e nada precisa abrir;
    // com o envio já à frente (20 e 60 s), ou depressa o bastante para passar do 2º quadro-chave antes de 3 s, o espectador novo anexa à frente da posição e precisa de UMA época.
    foreach (var (vel, idadeAoEntrar, esperadas) in new[] { (3.0, 1.0, 0), (3.0, 20.0, 1), (3.0, 60.0, 1), (10.0, 2.4, 1) })
    {
        var s = new Sim(nova) { Vel = vel };
        s.Entrar(); s.Posicionar(100, tocando: true);
        s.Rodar(idadeAoEntrar);
        int antes = s.Epocas;
        s.Entrar(); // o segundo espectador anexa no último quadro-chave
        s.Rodar(90);
        Exige(s.Epocas - antes == esperadas, $"vel {vel}, época de {idadeAoEntrar} s ao entrar: esperava {esperadas} época(s) e vieram {s.Epocas - antes}: {Tempos(s.Aberturas.Skip(antes))}");
        if (esperadas > 0) Exige(s.Aberturas[^1].Idade + 1e-9 >= 3, $"a época só podia ser trocada com 3 s de vida e tinha {s.Aberturas[^1].Idade:0.0}");
    }
});

Caso("espectador-que-entra-no-meio-com-o-freio-alto-ainda-abre", () =>
{
    // o freio estava no teto por causa de um laço; entra espectador novo: o Adicionar zera a conta e a época sai com 3 s de vida, não com 24
    var e = new EstadoDeEpoca(Pos: 100, PuloPendente: false, FonteAberta: true, FonteParou: false, EpocaInicio: 90, IdadeS: 5, SemAvancoS: 0,
        PtsMax: 130, PtsChave: 125, InicioDeTodos: 125, MaiorPos: 100, FimDoArquivo: false, Seguidas: 4);
    Exige(!RegraDeEpoca.Decidir(e).Abrir, "com o freio no teto e a época de 5 s, o ponto antes do que o espectador tem espera");
    Exige(RegraDeEpoca.Decidir(e with { Seguidas = 0 }).Abrir, "com a conta zerada (espectador novo) a mesma época de 5 s é trocada");
});

Caso("ffmpeg-parou-respeita-o-freio", () =>
{
    // o envio não consegue nem abrir o ffmpeg (FonteAberta falso, FonteParou verdadeiro): antes era uma tentativa a cada 400 ms
    var s = new Sim(nova) { FalhaAoAbrir = true };
    s.Entrar(); s.Posicionar(10, tocando: true);
    s.Rodar(100);
    Exige(s.Epocas >= 3, $"deveria tentar de novo algumas vezes (foram {s.Epocas})");
    Exige(s.Epocas <= 8, $"em 100 s a regra tentou abrir {s.Epocas} vezes (esperado cerca de 6 com 3, 6, 12 e 24 s)");
    ConferirFreio(s, "ffmpeg que não abre");
    var antigaSim = new Sim(antiga) { FalhaAoAbrir = true };
    antigaSim.Entrar(); antigaSim.Posicionar(10, tocando: true);
    antigaSim.Rodar(100);
    Exige(antigaSim.Epocas >= 20, $"a regra antiga tentava a cada 3 s ou menos ({antigaSim.Epocas} em 100 s)");
});

Caso("primeira-epoca-e-livre", () =>
{
    var d = RegraDeEpoca.Decidir(new EstadoDeEpoca(0, false, false, false, 0, 0, 0, double.NaN, double.NaN, double.NaN, 0, false, 3));
    Exige(d.Abrir && d.Livre && !d.Pulo, "a primeira época (ninguém assistia) abre na hora, mesmo com o freio no alto");
});

Caso("pulo-no-estado-puro-ignora-a-idade", () =>
{
    // época de 0,4 s, freio no teto, pulo para 60 s além do último quadro-chave mandado
    var e = new EstadoDeEpoca(Pos: 160, PuloPendente: true, FonteAberta: true, FonteParou: false, EpocaInicio: 100, IdadeS: 0.4, SemAvancoS: 0.4,
        PtsMax: 110, PtsChave: 105, InicioDeTodos: 99, MaiorPos: 101, FimDoArquivo: false, Seguidas: 4);
    var d = RegraDeEpoca.Decidir(e);
    Exige(d.Abrir && d.Pulo, "pulo real além do que foi mandado abre na hora");
    d = RegraDeEpoca.Decidir(e with { PuloPendente = false });
    Exige(!d.Abrir, "o mesmo ponto SEM pulo (a Sessão apenas chegou lá) com a época de 0,4 s: ela ainda está abrindo, não reabre");
    d = RegraDeEpoca.Decidir(e with { PuloPendente = false, IdadeS = 12, SemAvancoS = 5 });
    Exige(!d.Abrir && d.Segurou != null, "sem pulo, a fonte parada há 5 s mas com o freio no teto (24 s) e a época de 12 s: o freio segura e informa");
    Exige(!d.Segurou!.Contains("pulo"), "o texto do que não foi pulo não pode falar em pulo: " + d.Segurou);
    d = RegraDeEpoca.Decidir(e with { PuloPendente = false, IdadeS = 30, SemAvancoS = 30 });
    Exige(d.Abrir && !d.Pulo && !d.Motivo.Contains("pulo"), "sem pulo, com a época de 30 s e a fonte parada, abre e não chama de pulo: " + d.Motivo);
});

Caso("fim-do-arquivo-tudo-guardado", () =>
{
    var e = new EstadoDeEpoca(Pos: 5000, PuloPendente: true, FonteAberta: true, FonteParou: false, EpocaInicio: 4900, IdadeS: 60, SemAvancoS: 60,
        PtsMax: 5010, PtsChave: 5005, InicioDeTodos: 4900, MaiorPos: 4990, FimDoArquivo: true, Seguidas: 0);
    Exige(!RegraDeEpoca.Decidir(e).Abrir, "com o arquivo lido até o fim, qualquer ponto até o fim está guardado");
});

// ------------------------------------------------------------------ ritmo

Caso("ritmo-sobe-para-4-so-alcancando", () =>
{
    // alcançando = o maior entre o calmo de antes (0,7 x upload / fluxo, entre 1,1 e 2) e min(4, 0,5 x upload / fluxo): a parte que ACELERA nunca passa de metade do upload suposto (o calmo vai a 70% e tem piso de 1,1)
    Exige(Math.Abs(RegraDeEpoca.Ritmo(30, 10, 1, adiantadoS: 1.0) - 2.0) < 1e-9, "alcançando, com 10 Mbps de fluxo e 30 de upload: calmo 2 (cap), rápido 1,5: fica 2");
    Exige(Math.Abs(RegraDeEpoca.Ritmo(30, 6, 1, adiantadoS: 1.0) - 2.5) < 1e-9, "alcançando, 6 Mbps e 1 espectador: 0,5 x 30 / 6 = 2,5x (não 3,4x)");
    Exige(Math.Abs(RegraDeEpoca.Ritmo(30, 6, 2, adiantadoS: 1.0) - 1.75) < 1e-9, "alcançando, 6 Mbps e 2 espectadores: calmo 1,75, rápido 1,25: fica 1,75");
    Exige(RegraDeEpoca.Ritmo(30, 1.5, 1, adiantadoS: 0.0) == 4.0, "filme leve alcançando vai a 4x");
    Exige(RegraDeEpoca.Ritmo(30, 10, 1, adiantadoS: 2.5) == 2.0, "já adiantado, o teto continua 2");
    Exige(RegraDeEpoca.Ritmo(30, 6, 1, double.NaN) > 2.0, "sem nada mandado (NaN) ainda está alcançando");
    Exige(RegraDeEpoca.Ritmo(100, 6, 1, 0.5) == 4.0 && RegraDeEpoca.Ritmo(100, 6, 1, 5) == 2.0, "o teto é 4 alcançando e 2 depois");
    for (double up = 5; up <= 200; up += 5) foreach (double fl in new[] { 1.0, 3, 6, 12, 25 }) foreach (int n in new[] { 1, 2, 5 })
        if (RegraDeEpoca.Ritmo(up, fl, n, 0.5) * fl * n > up * 0.5 + 1e-9 && RegraDeEpoca.Ritmo(up, fl, n, 0.5) > 1.1 + 1e-9 && RegraDeEpoca.Ritmo(up, fl, n, 0.5) > RegraDeEpoca.Ritmo(up, fl, n, 5) + 1e-9)
            throw new Exception($"a aceleração passou de metade do upload (upload {up}, fluxo {fl}, n {n})");
    Exige(RegraDeEpoca.Ritmo(30, 20, 3, 0.5) == 1.1, "upload curto: piso 1,1");
    Exige(RegraDeEpoca.Ritmo(30, 0, 1, 0.5) == 1.1, "fluxo desconhecido: 1,1");
});

// ------------------------------------------------------------------ quem assiste: o fluxo parou de chegar

Caso("fluxo-parado-pede-recarga", () =>
{
    var v = new VigiaDoFluxo();
    bool pediu = false; double quando = 0;
    // o SRT caiu: o mpv guardou até 130 s, o ponto de agora é 131 e nada mais chega
    for (double t = 0; t < 30 && !pediu; t += 0.25)
        if (v.Parou(t, tocando: true, pontoChegou: false, fimGuardadoS: 130, alvoS: 131 + t, duracaoS: 7200, anfitriaoCaiu: false)) { pediu = true; quando = t; }
    Exige(pediu, "o fluxo parou de chegar e ninguém pediu para reabrir");
    Exige(quando >= 5 && quando <= 5.5, $"deveria pedir com 5 s sem o fim crescer e pediu com {quando:0.0} s");
});

Caso("fluxo-lento-nao-pede", () =>
{
    var v = new VigiaDoFluxo();
    double fim = 130;
    for (double t = 0; t < 120; t += 0.25)
    {
        if (Math.Abs(t % 2) < 0.01) fim += 0.4; // chega pouco, mas chega
        Exige(!v.Parou(t, true, false, fim, 131 + t, 7200, false), $"pediu recarga com o fluxo lento mas vivo (t={t:0.##} s)");
    }
});

Caso("fluxo-chegando-com-a-faixa-parada-nao-pede", () =>
{
    // medido com o mpv real: a faixa procurável só cresce com o quadro-chave seguinte e fica parada 7 a 10 s com o fluxo chegando; o que chegou (cache-end) cresce o tempo todo.
    // O StreamTela passa o cache-end ao vigia: com ele, 10 s de faixa parada não pedem nada; com o fim da faixa (a entrada antiga), pediria.
    var comCacheEnd = new VigiaDoFluxo(); var comFaixa = new VigiaDoFluxo();
    bool pediuCom = false, pediuFaixa = false;
    for (double t = 0; t < 10; t += 0.25)
    {
        pediuCom |= comCacheEnd.Parou(t, true, false, 120.5 + t * 1.2, 131 + t, 7200, false);
        pediuFaixa |= comFaixa.Parou(t, true, false, 111.4, 131 + t, 7200, false);
    }
    Exige(!pediuCom, "com o cache-end crescendo a faixa parada não deveria pedir recarga");
    Exige(pediuFaixa, "o teste não pegaria o problema: com o fim da faixa parado o vigia deveria pedir");
});

Caso("fluxo-parado-nao-pede-fora-de-hora", () =>
{
    double duracao = 7200;
    bool Pede(bool tocando, bool chegou, double fim, double alvo, bool caiu)
    {
        var v = new VigiaDoFluxo();
        for (double t = 0; t < 20; t += 0.25) if (v.Parou(t, tocando, chegou, fim, alvo, duracao, caiu)) return true;
        return false;
    }
    Exige(Pede(true, false, 130, 131, false), "controle: o caso básico pede");
    Exige(!Pede(false, false, 130, 131, false), "pausado não pede");
    Exige(!Pede(true, true, 130, 131, false), "com o ponto de agora guardado não pede");
    Exige(!Pede(true, false, 130, 131, true), "com o anfitrião caído não pede");
    Exige(!Pede(true, false, 7198, 7197, false), "a menos de 5 s do fim do filme não pede (o fluxo acabou de propósito)");
    Exige(!Pede(true, false, 7196, 7000, false), "o fim guardado já é o fim do filme: não pede");
    Exige(Pede(true, false, double.NaN, 131, false), "sem nenhuma faixa guardada e sem posição, o fluxo parado também pede");
});

Caso("fluxo-parado-sem-duracao-conhecida-pede", () =>
{
    var v = new VigiaDoFluxo();
    bool pediu = false;
    for (double t = 0; t < 20 && !pediu; t += 0.25) pediu = v.Parou(t, true, false, 130, 131, 0, false);
    Exige(pediu, "sem a duração do filme o pedido continua valendo");
});

Caso("fluxo-pede-de-novo-so-depois-de-mais-5-s", () =>
{
    var v = new VigiaDoFluxo();
    var pedidos = new List<double>();
    for (double t = 0; t < 40; t += 0.25) if (v.Parou(t, true, false, 130, 131, 7200, false)) pedidos.Add(t);
    Exige(pedidos.Count >= 5, $"o fluxo seguiu parado e deveria pedir de tempos em tempos (pediu {pedidos.Count})");
    for (int i = 1; i < pedidos.Count; i++) Exige(pedidos[i] - pedidos[i - 1] >= 5 - 1e-9, $"dois pedidos com {pedidos[i] - pedidos[i - 1]:0.0} s de distância");
    // ponto chegou no meio: a contagem recomeça
    var w = new VigiaDoFluxo();
    for (double t = 0; t < 4.5; t += 0.25) Exige(!w.Parou(t, true, false, 130, 131, 7200, false), "ainda não deu 5 s");
    w.Parou(4.75, true, true, 130, 131, 7200, false); // o ponto chegou: zera
    for (double t = 5; t < 9.5; t += 0.25) Exige(!w.Parou(t, true, false, 130, 131, 7200, false), "a contagem deveria ter recomeçado do zero");
});

// ------------------------------------------------------------------ quem assiste: o SRT caiu na queda de rede e a ligação voltou (reconecta no ouvinte da mesma época)

// Roda a regra de 0,5 em 0,5 s: o fluxo morre em morreEm (eof), a ligação cai em [foraDe, foraAte); devolve os instantes em que mandou reconectar.
// Cada reconexão "abre" o fluxo de novo: com fluxoRevive o eof some (o ouvinte novo atendeu); sem ele o eof continua (o anfitrião não atendeu).
List<double> Reconexoes(double ate, double morreEm, double foraDe, double foraAte, bool fluxoRevive, bool tocando = true, double duracao = 7200, double fim = 150, bool caiu = false, ReconexaoDoFluxo? regra = null)
{
    var r = regra ?? new ReconexaoDoFluxo();
    var l = new List<double>(); double reviveu = double.NaN;
    for (double t = 0; t < ate; t += 0.5)
    {
        bool eof = t >= morreEm && (double.IsNaN(reviveu) || !fluxoRevive);
        bool viva = !(t >= foraDe && t < foraAte);
        if (r.Reconectar(t, tocando, eof, !eof, viva, fim, duracao, caiu)) { l.Add(t); reviveu = t; }
    }
    return l;
}

Caso("reconexao-do-fluxo-espera-a-ligacao-voltar", () =>
{
    // medido no sandbox: o SRT cai uns 5 s depois do corte; a rede volta em 13 s. Não reconecta com a ligação fora; reconecta logo depois de ela voltar (1,5 s de pacotes chegando)
    var l = Reconexoes(40, morreEm: 5, foraDe: 0, foraAte: 13, fluxoRevive: true);
    Exige(l.Count == 1, $"deveria reconectar uma vez e reconectou {l.Count}");
    Exige(l[0] >= 13 + ReconexaoDoFluxo.LigacaoVoltouS - 1e-9 && l[0] <= 13 + ReconexaoDoFluxo.LigacaoVoltouS + 0.6, $"reconectou em {l[0]:0.0} s (a ligação voltou em 13 s)");
    // com a ligação fora o tempo todo nada acontece (a rede de segurança é o pedido de época, não esta regra)
    Exige(Reconexoes(60, 5, 0, 1000, true).Count == 0, "reconectou com a ligação fora");
    // ligação que pisca: precisa ficar de volta por LigacaoVoltouS inteiros
    var r = new ReconexaoDoFluxo(); bool algum = false;
    for (double t = 0; t < 30; t += 0.5) algum |= r.Reconectar(t, true, true, false, ((int)(t * 2)) % 2 == 0, 150, 7200, false);
    Exige(!algum, "reconectou com a ligação piscando a cada 0,5 s");
});

Caso("reconexao-do-fluxo-so-com-o-fluxo-morto", () =>
{
    // fluxo vivo (saudável): pausado, cheio e segurado de propósito pelo anfitrião não dão eof, e o mpv não é tocado
    var r = new ReconexaoDoFluxo(); bool algum = false;
    for (double t = 0; t < 120; t += 0.5) algum |= r.Reconectar(t, true, false, true, true, 150, 7200, false);
    Exige(!algum, "reconectou com o fluxo saudável");
    // sem leitura (nem morto nem saudável: mpv abrindo o fluxo) também não
    algum = false;
    for (double t = 0; t < 120; t += 0.5) algum |= r.Reconectar(t, true, false, false, true, 150, 7200, false);
    Exige(!algum, "reconectou sem saber se o fluxo morreu");
    // com tudo certo para reconectar, cada guarda sozinha impede
    Exige(Reconexoes(40, 5, 0, 0, true).Count == 1, "controle: o caso básico reconecta");
    Exige(Reconexoes(40, 5, 0, 0, true, tocando: false).Count == 0, "pausado: o guardado segue na tela, reconectar só o jogaria fora");
    Exige(Reconexoes(40, 5, 0, 0, true, caiu: true).Count == 0, "anfitrião caído: não reconecta");
    Exige(Reconexoes(40, 5, 0, 0, true, duracao: 7200, fim: 7197).Count == 0, "perto do fim do filme o fluxo acaba de propósito");
    Exige(Reconexoes(40, 5, 0, 0, true, duracao: 0, fim: 150).Count == 1, "sem a duração do filme a regra ainda vale");
    Exige(Reconexoes(40, 5, 0, 0, true, fim: double.NaN).Count == 1, "sem fim guardado a regra ainda vale");
});

Caso("reconexao-do-fluxo-aguarda-a-troca-de-epoca-do-anfitriao", () =>
{
    // a troca de época mata o ffmpeg do anfitrião um instante antes da época nova chegar: o eof de menos de MorreuS não vale
    var r = new ReconexaoDoFluxo(); bool algum = false;
    for (double t = 0; t < 1.4; t += 0.25) algum |= r.Reconectar(t, true, true, false, true, 150, 7200, false);
    Exige(!algum, "reconectou com o eof de 1 s");
    for (double t = 1.5; t < 3; t += 0.25) r.Reconectar(t, true, false, true, true, 150, 7200, false); // o fluxo voltou (época nova): a contagem zera
    for (double t = 3; t < 4.4; t += 0.25) algum |= r.Reconectar(t, true, true, false, true, 150, 7200, false);
    Exige(!algum, "o eof recomeçou do zero e já valeu com 1,2 s");
    // época nova: tentativas e contagens recomeçam
    var s = new ReconexaoDoFluxo();
    Reconexoes(200, 5, 0, 0, false, regra: s);
    Exige(s.Tentativas == ReconexaoDoFluxo.MaxTentativas, "controle: gastou as tentativas");
    s.Zerar();
    Exige(s.Tentativas == 0, "a época nova deveria zerar as tentativas");
    Exige(Reconexoes(20, 5, 0, 0, false, regra: s).Count >= 1, "depois de zerar deveria poder reconectar");
});

Caso("reconexao-do-fluxo-nao-faz-laco", () =>
{
    // o anfitrião nunca atende (app antigo, ouvinte que não abre): três tentativas, com espera crescente, e depois silêncio (o VigiaDoFluxo e o pedido de época seguem de rede de segurança)
    var gasta = new ReconexaoDoFluxo();
    Exige(gasta.PodeTentar, "sem tentativa gasta ainda pode tentar (o vigia espera a reconexão)");
    var l = Reconexoes(600, morreEm: 5, foraDe: 0, foraAte: 0, fluxoRevive: false, regra: gasta);
    Exige(!gasta.PodeTentar, "gastas as tentativas o vigia do fluxo volta a valer (pedido de época)");
    Exige(l.Count == ReconexaoDoFluxo.MaxTentativas, $"deveria parar em {ReconexaoDoFluxo.MaxTentativas} tentativas e fez {l.Count}");
    for (int i = 1; i < l.Count; i++) Exige(l[i] - l[i - 1] >= ReconexaoDoFluxo.EsperaS(i) - 1e-9, $"tentativas {i} e {i + 1} com {l[i] - l[i - 1]:0.0} s de distância (mínimo {ReconexaoDoFluxo.EsperaS(i)})");
    Exige(l[0] <= 5 + ReconexaoDoFluxo.MorreuS + 0.6, $"a primeira deveria ser logo (foi em {l[0]:0.0} s)");
});

Caso("reconexao-do-fluxo-nova-queda-tem-tentativas-novas", () =>
{
    // depois de uma reconexão que deu certo e 10 s de fluxo vivo, a queda seguinte (live longa, vária quedas na mesma época) recomeça a conta; com menos que isso, não
    var r = new ReconexaoDoFluxo(); int n = 0;
    void Anda(double de, double ate, bool morto) { for (double t = de; t < ate; t += 0.5) if (r.Reconectar(t, true, morto, !morto, true, 150, 7200, false)) n++; }
    Anda(0, 3, true); Exige(n == 1, "primeira queda: uma reconexão");
    Anda(3, 9, false); // vivo por 6 s só
    Anda(9, 40, true); Exige(r.Tentativas >= 2, "com 6 s de fluxo vivo a conta não zera");
    var s = new ReconexaoDoFluxo(); n = 0; r = s;
    Anda(0, 3, true); Anda(3, 3 + ReconexaoDoFluxo.SaudavelS + 1, false);
    Exige(s.Tentativas == 0, $"{ReconexaoDoFluxo.SaudavelS} s de fluxo vivo deveriam zerar as tentativas");
    n = 0; Anda(30, 33, true); Exige(n == 1, "a queda seguinte reconecta de novo");
    // queda sem fim: por mais quedas que haja, nunca passa de MaxTentativas por queda
    var q = new ReconexaoDoFluxo(); int total = 0;
    for (int k = 0; k < 3; k++)
    {
        double b = k * 200;
        for (double t = b; t < b + 100; t += 0.5) if (q.Reconectar(t, true, true, false, true, 150, 7200, false)) total++;
        for (double t = b + 100; t < b + 130; t += 0.5) q.Reconectar(t, true, false, true, true, 150, 7200, false);
    }
    Exige(total == 3 * ReconexaoDoFluxo.MaxTentativas, $"três quedas sem atendimento deveriam gastar {3 * ReconexaoDoFluxo.MaxTentativas} tentativas e gastaram {total}");
});

Caso("ligacao-viva-exige-leituras-seguidas-crescendo", () =>
{
    // um pacote isolado não basta
    var l = new LigacaoViva(); bool viva = false; long b = 1000;
    for (double t = 0; t < 10; t += 0.2) { if (Math.Abs(t - 4) < 0.01) b += 60; viva |= l.Amostrar(t, b); }
    Exige(!viva, "um pacote isolado deu a ligação por viva");
    // ligação saudável (um ping por segundo): viva depois de 3 leituras espaçadas, e não antes
    l = new LigacaoViva(); b = 1000; double quando = double.NaN;
    for (double t = 0; t < 10 && double.IsNaN(quando); t += 0.2) { b += 12; if (l.Amostrar(t, b)) quando = t; }
    Exige(!double.IsNaN(quando) && quando >= (LigacaoViva.LeiturasMin) * LigacaoViva.EspacoS - 0.01 && quando <= (LigacaoViva.LeiturasMin + 1) * LigacaoViva.EspacoS, $"ligação saudável ficou viva em {quando:0.0} s");
    // oscila: duas leituras crescendo e uma parada, e assim por diante: nunca chega a 3 seguidas
    l = new LigacaoViva(); b = 1000; viva = false; l.Amostrar(0, b);
    for (int k = 1; k <= 60; k++) { if (k % 3 != 0) b += 5; viva |= l.Amostrar(k, b); }
    Exige(!viva, "a ligação que oscila (2 leituras crescendo, 1 parada) deu por viva");
    // depois de viva, uma leitura sem crescer já a apaga
    l = new LigacaoViva(); b = 0; l.Amostrar(0, b);
    for (int k = 1; k <= 5; k++) { b += 12; l.Amostrar(k, b); }
    Exige(l.Amostrar(5.5, b), "ainda viva entre duas leituras");
    Exige(!l.Amostrar(6, b), "sem pacote novo na leitura seguinte já não é viva");
});

Caso("espera-do-ponto-so-pede-epoca-com-o-fim-parado-ou-no-teto", () =>
{
    // depois de uma reconexão (ou com a pré-carga dela): espera estendida
    Exige(!EsperaDoPonto.Desistir(8, 8, true), "antes dos 12 s nunca desiste");
    Exige(!EsperaDoPonto.Desistir(20, 1, true), "20 s com o fim guardado crescendo não pede época (medido: 7 Mbps, ponto fora da faixa até o quadro-chave seguinte)");
    Exige(EsperaDoPonto.Desistir(15, 4, true), "fim guardado parado há mais de 3 s depois de 12 s pede");
    Exige(!EsperaDoPonto.Desistir(15, 2.9, true), "parado há menos que isso, não");
    Exige(EsperaDoPonto.Desistir(31, 0, true), "o teto de 30 s vale mesmo crescendo");
    Exige(!EsperaDoPonto.Desistir(29, 0.1, true), "perto do teto, crescendo, ainda espera");
    // fora de reconexão: comportamento de antes, pede aos 12 s mesmo com o fim crescendo
    Exige(!EsperaDoPonto.Desistir(12, 0, false), "até 12 s ainda espera");
    Exige(EsperaDoPonto.Desistir(12.5, 0, false), "passou de 12 s pede época");
    Exige(EsperaDoPonto.Desistir(20, 0.1, false), "20 s com o fim crescendo pede, como na main");
});

Caso("ponto-logo-depois-do-procuravel-comeca-um-pouco-atras", () =>
{
    // caso de 2026-12-23: Sessão em 110,1 s, procurável até 109,9 s e o quadro-chave de 110 s já chegando; antes ficava parado até o de 120 s
    Exige(Math.Abs(EsperaDoPonto.ComecarAtras(110.1, 109.9, 111) - 109.85) < 1e-9, "começa no fim do que dá para procurar");
    Exige(!double.IsNaN(EsperaDoPonto.ComecarAtras(112.9, 109.9, 113)), "até 3 s atrás");
    Exige(double.IsNaN(EsperaDoPonto.ComecarAtras(113, 109.9, 114)), "mais atrás que isso espera: seria repetir filme já visto");
    // fluxo recém-aberto (corte de 34 s medido em 2026-12-23: parou em 108 s, a Sessão em 120,5 s, o envio começa em 110 s)
    Exige(EsperaDoPonto.ComecarAtras(120.5, double.NaN, 111.2, 110, 108) == 110, "sem faixa procurável, começa onde o fluxo abriu");
    Exige(EsperaDoPonto.ComecarAtras(120.5, 110, 111.2, 110, 108) == 110, "faixa que ainda é só o primeiro quadro-chave: a posição do mpv");
    Exige(Math.Abs(EsperaDoPonto.ComecarAtras(124, 119.9, 121.5, 110, 108) - 119.85) < 1e-9, "com dois lugares, o mais perto do ponto");
    Exige(double.IsNaN(EsperaDoPonto.ComecarAtras(120.5, double.NaN, 110.6, 110, 108)), "menos de 1 s de filme chegado: espera");
    Exige(double.IsNaN(EsperaDoPonto.ComecarAtras(123, double.NaN, 112, 110, 108)), "mais de 12 s atrás: espera");
    Exige(double.IsNaN(EsperaDoPonto.ComecarAtras(98, double.NaN, 92, 90, 97)), "queda curta: não repete 7 s já vistos");
    Exige(EsperaDoPonto.ComecarAtras(98, 95.05, 97, 90, 97) == 95, "queda curta: até 3 s, como antes");
    Exige(EsperaDoPonto.ComecarAtras(98, double.NaN, 92, 90, double.NaN) == 90, "abertura: nada visto");
    Exige(EsperaDoPonto.ComecarAtras(98, double.NaN, 92, 90, 300) == 90, "pulo para trás: o que foi visto lá na frente não conta");
    Exige(double.IsNaN(EsperaDoPonto.ComecarAtras(98, 99, 101, 90, double.NaN)), "o ponto já dá para procurar");
    Exige(double.IsNaN(EsperaDoPonto.ComecarAtras(98, double.NaN, double.NaN, 90, double.NaN)) && double.IsNaN(EsperaDoPonto.ComecarAtras(98, double.NaN, 101, double.NaN, double.NaN)), "sem leitura do mpv, espera");
    Exige(double.IsNaN(EsperaDoPonto.ComecarAtras(110.1, 109.9, 110.2)), "sem 1 s de filme depois dali a imagem pararia de novo");
    Exige(double.IsNaN(EsperaDoPonto.ComecarAtras(109.5, 109.9, 112)), "o ponto já dá para procurar");
    Exige(double.IsNaN(EsperaDoPonto.ComecarAtras(110.1, double.NaN, 112)) && double.IsNaN(EsperaDoPonto.ComecarAtras(110.1, 109.9, double.NaN)), "sem leitura do mpv, espera");
});

Caso("reconexao-por-tras-so-com-guardado-de-sobra", () =>
{
    Exige(ReconexaoDoFluxo.ComPreCarga(15) && ReconexaoDoFluxo.ComPreCarga(ReconexaoDoFluxo.SobraMinS), "com guardado de sobra abre por trás");
    Exige(!ReconexaoDoFluxo.ComPreCarga(0.5) && !ReconexaoDoFluxo.ComPreCarga(0) && !ReconexaoDoFluxo.ComPreCarga(-3) && !ReconexaoDoFluxo.ComPreCarga(double.NaN), "sem sobra (corte de 34 s) troca na hora");
    Exige(!ReconexaoDoFluxo.HoraDeTrocar(12, false), "com 12 s guardados segue vendo o guardado");
    Exige(ReconexaoDoFluxo.HoraDeTrocar(ReconexaoDoFluxo.TrocaComSobraS, false) && ReconexaoDoFluxo.HoraDeTrocar(0.2, false), "o guardado quase acabou: troca");
    Exige(ReconexaoDoFluxo.HoraDeTrocar(30, true), "o mpv já trocou sozinho no fim do guardado: segue");
    Exige(ReconexaoDoFluxo.HoraDeTrocar(double.NaN, false), "sem leitura troca (não fica com a entrada pendente para sempre)");
    Exige(ReconexaoDoFluxo.HoraDeTrocar(4.8, false, posicaoParada: true), "posição parada (mpv pausado esperando dados de entrada morta): troca já, a sobra nunca vai gastar");
    Exige(!ReconexaoDoFluxo.HoraDeTrocar(4.8, false, posicaoParada: false), "andando com sobra, não troca");
});

// ------------------------------------------------------------------ pedido de recarga de quem assiste (guardado no anfitrião, reavaliado a cada passada, sem temporizador)

EstadoDeEpoca Est(double idade = 10, double ptsMax = 100, double pos = 110, double semAvanco = 0.4, int seguidas = 0, bool tocando = true, bool pulo = false, int noMesmoPonto = 0, double epocaInicio = 109.9, double alcancou = 10)
    => new(pos, pulo, true, false, epocaInicio, idade, semAvanco, ptsMax, ptsMax - 3, 80, pos, false, seguidas, tocando, noMesmoPonto, alcancou);
PedidoDeRecarga Pedido(EstadoDeEpoca e, bool assiste = true, double idadeDoPedido = 1, int epocaPedido = 1, int epocaAtual = 1) => RegraDeEpoca.DecidirPedido(e, epocaPedido, epocaAtual, assiste, idadeDoPedido);

// A regra do commit 6d9ee138: "alcançou" era PtsMax >= Pos + 2 (o carimbo de qualquer quadro), sem o quadro-chave seguinte entregue. Só para provar que o teste pega o bug.
PedidoDeRecarga PedidoDe6d9ee138(EstadoDeEpoca e, int epocaDoPedido, int epocaAtual, bool assiste, double idadeDoPedidoS)
{
    if (epocaDoPedido != epocaAtual || !assiste) return PedidoDeRecarga.Desistir;
    if (e.Tocando && idadeDoPedidoS > RegraDeEpoca.PedidoVenceS) return PedidoDeRecarga.Desistir;
    if (e.IdadeS < RegraDeEpoca.PedidoCedoDemaisS) return PedidoDeRecarga.Desistir;
    bool alcancando = e.IdadeS < 120 && (double.IsNaN(e.PtsMax) ? e.IdadeS < RegraDeEpoca.AberturaMaxS : e.SemAvancoS < RegraDeEpoca.SemAvancoMaxS && e.PtsMax < e.Pos + RegraDeEpoca.AlcanceAteS);
    if (alcancando) return PedidoDeRecarga.Desistir;
    return e.PuloPendente || e.IdadeS < RegraDeEpoca.IntervaloMinimoS(e.Seguidas) ? PedidoDeRecarga.Esperar : PedidoDeRecarga.Abrir;
}

Caso("pedido-enquanto-a-epoca-alcanca-desiste", () =>
{
    // "alcançou" = o último QUADRO-CHAVE mandado ficou 2 s à frente da Sessão, visto uma vez na época (trinco), e mais 2 s para a rede entregar o seguinte
    Exige(Pedido(Est(idade: 10, ptsMax: 140, semAvanco: 0.4, alcancou: double.NaN)) == PedidoDeRecarga.Desistir, "ainda não alcançou, com a fonte avançando: desiste (não guarda), mesmo com o carimbo de quadro 30 s à frente");
    Exige(Pedido(Est(idade: 10, ptsMax: 140, alcancou: 1.5)) == PedidoDeRecarga.Desistir, "alcançou há 1,5 s: a rede ainda entrega o quadro-chave seguinte: desiste");
    Exige(Pedido(Est(idade: 10, ptsMax: 140, alcancou: 2.5)) == PedidoDeRecarga.Abrir, "alcançou há 2,5 s: abre");
    Exige(Pedido(Est(idade: 8, ptsMax: double.NaN, semAvanco: 2, alcancou: double.NaN)) == PedidoDeRecarga.Desistir, "nada mandado ainda e a época tem menos de 10 s: desiste");
    Exige(Pedido(Est(idade: 10.5, ptsMax: double.NaN, semAvanco: 10.5, alcancou: double.NaN)) == PedidoDeRecarga.Abrir, "nada mandado em 10 s: abre");
    Exige(Pedido(Est(idade: 10, ptsMax: 100, semAvanco: 3.5, alcancou: double.NaN)) == PedidoDeRecarga.Abrir, "a fonte não avança há 3,5 s e nunca alcançou (GOP maior que a leitura adiantada, ou pausada no teto): libera");
    Exige(Pedido(Est(idade: 181, ptsMax: 100, semAvanco: 0.4, alcancou: double.NaN)) == PedidoDeRecarga.Abrir, "passou o teto de 180 s de idade: abre");
    Exige(Pedido(Est(idade: 121, ptsMax: 100, semAvanco: 0.4, alcancou: double.NaN)) == PedidoDeRecarga.Desistir, "121 s ainda está dentro do teto de 180 s");
    // um pedido que ficaria guardado por causa do freio também é descartado se, ao ser reavaliado, a época estiver alcançando
    Exige(Pedido(Est(idade: 5, ptsMax: 100, seguidas: 2, alcancou: double.NaN)) == PedidoDeRecarga.Desistir, "alcançando e com o freio: desiste, não espera");
    Exige(Pedido(Est(idade: 5, ptsMax: 140, seguidas: 2, alcancou: 10)) == PedidoDeRecarga.Esperar, "o freio sozinho (já alcançou): espera");
    // o trinco: a posição e o fim do arquivo
    Exige(RegraDeEpoca.Alcancou(112.1, 110, false) && !RegraDeEpoca.Alcancou(111.9, 110, false), "alcançou = último quadro-chave 2 s à frente da posição");
    Exige(RegraDeEpoca.Alcancou(double.NaN, 5000, true) && !RegraDeEpoca.Alcancou(double.NaN, 5, false), "fim do arquivo conta como alcançado; sem quadro-chave ainda, não");
});

Caso("pedido-com-gop-maior-que-a-leitura-adiantada-nao-prende", () =>
{
    // quadro-chave a cada 60 s e a leitura para em Pos + 30: o último quadro-chave nunca fica 2 s à frente. Pausado, a fonte para de avançar e o pedido é liberado
    var s = new Sim(nova) { Vel = 20, Gop = 60 };
    s.Entrar(); s.Posicionar(85, tocando: false);
    s.Rodar(14);
    int antes = s.Epocas;
    s.Pedir();
    Exige(s.Epocas == antes + 1, $"a fonte parada há mais de 3 s (no teto de Pos + 30) libera o pedido, mesmo sem o trinco (épocas {antes} -> {s.Epocas})");
});

Caso("espectador-que-pede-sozinho-nao-reinicia-a-epoca-que-alcanca", () =>
{
    // varre a posição dentro do intervalo de quadro-chave (20 pontos), o ritmo (1,1 a 2,0) e o GOP (5 e 10,4 s). O espectador simulado só tem a imagem quando o último quadro-chave mandado passa de
    // Pos + 0,4 (+ ~0,4 s de rede) e pede a cada 4 s a partir dos 12 s enquanto não a tem. A regra nova não reabre nada e a imagem aparece no mesmo tempo de quem não pede.
    int combos = 0, falhasDaRegraAnterior = 0;
    foreach (double gop in new[] { 5.0, 10.4 })
        for (int k = 0; k < 20; k++)
            for (int v = 11; v <= 20; v++)
            {
                double vel = v / 10.0, ini = 0.7 + Math.Floor(100 / gop) * gop + (k + 0.5) * gop / 20;
                var base0 = new Sim(nova) { Vel = vel, Gop = gop };
                base0.Entrar(); base0.Posicionar(ini, tocando: true); base0.Rodar(150);
                var s = new Sim(nova) { Vel = vel, Gop = gop, AutoPedir = true };
                s.Entrar(); s.Posicionar(ini, tocando: true); s.Rodar(150);
                string quem = $"gop {gop}, ponto {ini:0.0}, vel {vel}";
                Exige(base0.Epocas == 1, $"{quem}: pré-condição: sem pedidos a regra reabriu {base0.Epocas - 1} vez(es)");
                Exige(s.Epocas == 1, $"{quem}: o pedido do espectador reabriu a época {s.Epocas - 1} vez(es): {Tempos(s.Aberturas.Skip(1))}");
                Exige(double.IsNaN(s.ImagemEm) == double.IsNaN(base0.ImagemEm) && (double.IsNaN(s.ImagemEm) || Math.Abs(s.ImagemEm - base0.ImagemEm) < 0.5), $"{quem}: a imagem deveria aparecer em {base0.ImagemEm:0.0} s e apareceu em {s.ImagemEm:0.0} s");
                combos++;
                var antes = new Sim(nova, PedidoDe6d9ee138) { Vel = vel, Gop = gop, AutoPedir = true };
                antes.Entrar(); antes.Posicionar(ini, tocando: true); antes.Rodar(150);
                if (antes.Epocas > 1) falhasDaRegraAnterior++;
            }
    Exige(falhasDaRegraAnterior > 0, "o teste não pegaria o bug: a regra do commit 6d9ee138 (PtsMax + 2) nunca reabriu");
    Console.WriteLine($"      ({combos} combinações de ponto, ritmo e GOP: regra nova 0 reaberturas e a mesma imagem; a regra do commit 6d9ee138 reabriu em {falhasDaRegraAnterior})");
});

Caso("pedido-com-a-epoca-de-1s-e-descartado", () =>
{
    Exige(Pedido(Est(idade: 1, ptsMax: 140)) == PedidoDeRecarga.Desistir, "época com 1 s: o pedido é de antes de o espectador receber a época nova");
    Exige(Pedido(Est(idade: 1.6, ptsMax: 140)) == PedidoDeRecarga.Esperar, "com 1,6 s já vale (e espera o freio de 3 s)");
    var s = new Sim(nova) { Vel = 20 };
    s.Entrar(); s.Posicionar(100, tocando: true);
    s.Rodar(2.2);
    s.Pular(300); s.Passo();                        // época nova (idade 0)
    s.Rodar(0.4);                                   // época nova de ~0,4 s
    s.Pedir();
    Exige(!s.PedidoPendente && s.Epocas == 2, "o pedido com a época de menos de 1,5 s não fica guardado");
    s.Rodar(12);
    Exige(s.Epocas == 2, "e não abre época depois");
});

Caso("pedido-respeita-o-intervalo-do-freio-sem-temporizador", () =>
{
    Exige(Pedido(Est(idade: 2, ptsMax: 140)) == PedidoDeRecarga.Esperar, "época de 2 s: espera os 3 s");
    Exige(Pedido(Est(idade: 3.2, ptsMax: 140)) == PedidoDeRecarga.Abrir, "época de 3,2 s: abre");
    Exige(Pedido(Est(idade: 5, ptsMax: 140, seguidas: 1)) == PedidoDeRecarga.Esperar, "depois de 1 reabertura seguida o intervalo é 6 s");
    Exige(Pedido(Est(idade: 5, ptsMax: 140, seguidas: 0)) == PedidoDeRecarga.Abrir, "espectador novo zera o freio e o pedido que já estava guardado vale na hora");
    Exige(Pedido(Est(idade: 20, ptsMax: 140, pulo: true)) == PedidoDeRecarga.Esperar, "com pulo pendente a época dele já vem: espera");
    // na simulação: um pedido guardado cedo abre quando a época completa o intervalo, sem nenhum novo pedido
    var s = new Sim(nova) { Vel = 20 };
    s.Entrar(); s.Posicionar(100, tocando: true);
    s.Rodar(6); s.Seguidas = 2;                          // o freio pede 12 s de época
    s.Pedir();
    s.Rodar(4);
    Exige(s.Epocas == 1 && s.PedidoPendente, "o pedido deveria esperar o intervalo de 12 s");
    s.Pedir();                                           // quem assiste repete (o pedido guarda a hora do último)
    s.Rodar(2.4);
    Exige(s.Epocas == 2, $"completado o intervalo, a passada do Seguir deveria abrir a época sem pedido novo (épocas {s.Epocas})");
    // o freio ainda mais alto e ninguém repete: o pedido vence antes do intervalo e some
    var t = new Sim(nova) { Vel = 20 };
    t.Entrar(); t.Posicionar(100, tocando: true);
    t.Rodar(6); t.Seguidas = 3;                          // 24 s
    t.Pedir(); t.Rodar(8);
    Exige(t.Epocas == 1 && !t.PedidoPendente, "o pedido sem repetição por mais de 7 s desiste");
});

Caso("pedido-vencido-de-quem-saiu-e-de-epoca-velha-desiste", () =>
{
    var e = Est(idade: 10, ptsMax: 140);
    Exige(Pedido(e, idadeDoPedido: 7.5) == PedidoDeRecarga.Desistir, "tocando, o último pedido tem mais de 7 s: desiste");
    Exige(Pedido(e, idadeDoPedido: 6.5) == PedidoDeRecarga.Abrir, "6,5 s ainda vale");
    Exige(Pedido(e, assiste: false) == PedidoDeRecarga.Desistir, "quem pediu saiu: desiste");
    Exige(Pedido(e, epocaPedido: 3, epocaAtual: 4) == PedidoDeRecarga.Desistir, "a época mudou: o pedido some");
    Exige(Pedido(Est(idade: 10, ptsMax: 140, tocando: false), idadeDoPedido: 90) == PedidoDeRecarga.Abrir, "pausado, o pedido não vence por tempo");
    var s = new Sim(nova) { Vel = 20 };
    s.Entrar(); s.Posicionar(100, tocando: true);
    s.Rodar(20); s.Seguidas = 0;
    s.PedinteSai(); s.Pedir(); s.Passo();
    Exige(s.Epocas == 1 && !s.PedidoPendente, "o pedido de quem saiu não abre época");
});

Caso("pedido-pausado-nao-vence", () =>
{
    var s = new Sim(nova) { Vel = 20 };
    s.Entrar(); s.Posicionar(100, tocando: false);
    s.Rodar(6); s.Seguidas = 3;                // o freio pede 24 s de época
    s.Pedir();
    s.Rodar(12);                               // o espectador não repete e a Sessão está parada
    Exige(s.Epocas == 1 && s.PedidoPendente, "pausado, o pedido não vence por tempo");
    var t = new Sim(nova) { Vel = 20 };        // o mesmo, tocando: sem repetir por mais de 7 s, o pedido some
    t.Entrar(); t.Posicionar(100, tocando: true);
    t.Rodar(6); t.Seguidas = 3;
    t.Pedir(); t.Rodar(8);
    Exige(t.Epocas == 1 && !t.PedidoPendente, "tocando, o pedido sem repetição vence em 7 s");
});

Caso("dois-pedintes-um-que-sai-nao-apaga-o-do-outro", () =>
{
    var s = new Sim(nova) { Vel = 20 };
    s.Entrar(); s.Posicionar(100, tocando: true);
    s.Rodar(6); s.Seguidas = 2;                // 12 s de época
    s.Pedir("a"); s.Pedir("b");
    Exige(s.PedidosGuardados == 2, "os dois pedidos ficam guardados (cada espectador o seu)");
    s.PedinteSai("a");
    s.Passo();
    Exige(s.PedidosGuardados == 1, "o de quem saiu some e o do outro fica");
    s.Rodar(3.6); s.Pedir("b");                // b repete
    s.Rodar(3.2);
    Exige(s.Epocas == 2, $"o pedido de b deveria abrir a época no intervalo (épocas {s.Epocas})");
    // só quem saiu pediu: nada abre
    var t = new Sim(nova) { Vel = 20 };
    t.Entrar(); t.Posicionar(100, tocando: true);
    t.Rodar(6); t.Seguidas = 2;
    t.Pedir("a"); t.PedinteSai("a"); t.Rodar(12);
    Exige(t.Epocas == 1, "o pedido de quem saiu não abre época");
});

Caso("pulo-atendido-sem-epoca-limpa-os-pedidos-guardados", () =>
{
    foreach (bool tocando in new[] { false, true })
    {
        var s = new Sim(nova) { Vel = 20 };
        s.Entrar(); s.Posicionar(100, tocando: tocando);
        s.Rodar(6); s.Seguidas = 3;              // 24 s de época
        s.Pedir("a");
        Exige(s.PedidoPendente, "pré-condição: o pedido ficou guardado esperando o freio");
        s.Pular(s.Pos + 3); s.Passo();           // pulo dentro do que já foi mandado: nenhuma época nova
        Exige(s.Epocas == 1 && !s.PedidoPendente, $"o pulo atendido sem época deveria limpar o pedido guardado (tocando={tocando})");
        s.Rodar(30);
        Exige(s.Epocas == 1, $"sem o pedido (que o freio de 24 s abriria) nada reabre (tocando={tocando})");
    }
});

// ------------------------------------------------------------------ laço C parado, e pulo com o ffmpeg parado

Caso("parado-no-mesmo-ponto-so-reabre-2-vezes", () =>
{
    var antes = Est(idade: 5, ptsMax: 140, pos: 100, tocando: false, noMesmoPonto: 2, epocaInicio: 100) with { InicioDeTodos = 130 };
    var d = RegraDeEpoca.Decidir(antes);
    Exige(!d.Abrir && d.Segurou != null, "parado no mesmo ponto pela terceira vez: não reabre (e diz por quê)");
    Exige(RegraDeEpoca.Decidir(antes with { NoMesmoPonto = 1 }).Abrir, "com 1 reabertura no mesmo ponto ainda reabre");
    Exige(RegraDeEpoca.Decidir(antes with { Tocando = true }).Abrir, "voltou a tocar: reabre");
    Exige(RegraDeEpoca.Decidir(antes with { EpocaInicio = 90, Pos = 100 }).Abrir, "num ponto diferente do da época (pulo para perto, p. ex.): reabre");
    Exige(RegraDeEpoca.Decidir(antes with { PuloPendente = true }).Abrir, "pulo real: abre");
    Exige(Pedido(antes with { IdadeS = 30 }) == PedidoDeRecarga.Desistir, "o pedido também desiste no mesmo ponto parado");
    // a conta
    Exige(RegraDeEpoca.ProximoNoMesmoPonto(1, false, false, false, false, 100.2, 100) == 2, "sem pulo, parado, perto do ponto anterior: soma");
    Exige(RegraDeEpoca.ProximoNoMesmoPonto(2, false, true, false, false, 100, 100) == 0, "pulo zera");
    Exige(RegraDeEpoca.ProximoNoMesmoPonto(2, true, false, false, false, 100, 100) == 0, "tocando zera");
    Exige(RegraDeEpoca.ProximoNoMesmoPonto(2, false, false, false, false, 105, 100) == 0, "outro ponto zera");
    Exige(RegraDeEpoca.ProximoNoMesmoPonto(2, false, false, false, true, 100, 100) == 2, "o ffmpeg que parou não conta nem zera");
    // o ffmpeg que parou não é limitado por isso
    var parou = antes with { FonteParou = true, IdadeS = 5, NoMesmoPonto = 2 };
    Exige(RegraDeEpoca.Decidir(parou).Abrir, "ffmpeg parado reabre mesmo parado no mesmo ponto (com o freio)");
});

Caso("pulo-com-ffmpeg-parado-abre-na-hora-e-zera", () =>
{
    var e = Est(idade: 0.4, ptsMax: 100, pos: 500, pulo: true, seguidas: 4) with { FonteParou = true };
    var d = RegraDeEpoca.Decidir(e);
    Exige(d.Abrir && d.Pulo, "pulo real com o ffmpeg parado abre na hora e conta como pulo");
    Exige(RegraDeEpoca.ProximaContagem(4, d.Pulo, 0.4) == 0, "e zera o freio");
    Exige(!RegraDeEpoca.Decidir(e with { PuloPendente = false }).Abrir, "sem o pulo, o ffmpeg parado com a época de 0,4 s respeita o freio");
    var s = new Sim(nova) { FalhaAoAbrir = true };
    s.Entrar(); s.Posicionar(10, tocando: true);
    s.Rodar(30); s.Seguidas = 3;
    int antes = s.Epocas;
    s.Pular(500); s.Passo();
    Exige(s.Epocas == antes + 1 && s.Aberturas[^1].Pulo && s.Seguidas == 0, "o pulo com ffmpeg que não abre abriu na hora, como pulo, e zerou o freio");
});

// ------------------------------------------------------------------ a volta de quem caiu (FilaVencida.cs)

FilaVencida.Rodar(Caso);

// ------------------------------------------------------------------ fechar o envio do arquivo no meio de uma leitura lenta (FecharNoMeio.cs)

FecharNoMeio.Rodar(Caso);

Console.WriteLine(falhas == 0 ? "OK    filme-envio (todos os casos)" : $"FALHA filme-envio : {falhas} caso(s)");
return falhas == 0 ? 0 : 1;

// ------------------------------------------------------------------ apoio

// toda reabertura sem pulo respeita o intervalo mínimo da conta daquele momento
void ConferirFreio(Sim s, string onde)
{
    foreach (var a in s.Aberturas.Skip(1))
    {
        if (a.Pulo || a.Livre) continue;
        double minimo = RegraDeEpoca.IntervaloMinimoS(a.SeguidasAntes);
        Exige(a.Idade + 1e-6 >= minimo || a.Idade > RegraDeEpoca.EpocaLongaS, $"{onde}: reabriu em {a.T:0.0} s com a época de {a.Idade:0.0} s e o intervalo mínimo era {minimo:0} s (seguidas={a.SeguidasAntes})");
    }
}

record Abertura(double T, double Idade, int SeguidasAntes, bool Pulo, bool Livre, string Motivo);

/// <summary>
/// A regra de ANTES (EnvioStream.Seguir + TemGuardadoLocked, até 2026-12-18), só para provar que os cenários acima pegam o bug: sem idade da época, sem freio, sem "ainda anda".
/// </summary>
static class RegraAntiga
{
    public static DecisaoDeEpoca Decidir(EstadoDeEpoca e)
    {
        if (!e.FonteAberta) return new(true, "alguém começou a assistir", false, true, null); // antes: _fonte == null abria a cada passada, inclusive com o ffmpeg que não abre
        if (e.FonteParou && e.IdadeS > 3) return new(true, "o ffmpeg do envio parou", false, false, null);
        if (double.IsNaN(e.PtsMax))
        {
            if (Math.Abs(e.Pos - e.EpocaInicio) < 2) return DecisaoDeEpoca.Nada;
            return new(true, "pulo antes de a época anterior mandar algo", false, false, null);
        }
        double inicio = double.IsNaN(e.InicioDeTodos) ? e.EpocaInicio - 10 : e.InicioDeTodos;
        double atras = Math.Max(inicio, e.MaiorPos - 40);
        if (e.Pos < atras - 0.2) return new(true, "pulo antes do que quem assiste tem guardado", false, false, null);
        double frente = e.FimDoArquivo ? double.MaxValue : e.PuloPendente ? e.PtsChave : e.PtsMax + 2;
        if (e.Pos > frente) return new(true, "pulo além do que já foi mandado", false, false, null);
        return DecisaoDeEpoca.Nada;
    }
}

/// <summary>
/// O anfitrião e um espectador simulados em passos de 400 ms (o ritmo do Seguir): a Sessão (posição, tocando, pulos), o arquivo (quadro-chave a cada <see cref="Gop"/> s, o primeiro em
/// <see cref="Off"/>), a época (começa no quadro-chave anterior ao ponto, como o -ss com -c copy; manda a <see cref="Vel"/> s de filme por s, até 30 s à frente da posição) e os pedidos de recarga
/// (um por espectador, guardados só se esperam o freio ou um pulo pendente, reavaliados a cada passada, como no EnvioStream).
/// </summary>
sealed class Sim(Func<EstadoDeEpoca, DecisaoDeEpoca> regra, Func<EstadoDeEpoca, int, int, bool, double, PedidoDeRecarga>? regraDoPedido = null)
{
    public double Gop = 10.4, Off = 0.7;
    /// <summary>S de filme mandados por s de relógio.</summary>
    public double Vel = 3;
    /// <summary>Espera até o primeiro quadro chegar a quem assiste, e até o SRT do espectador reconectar depois de uma época nova.</summary>
    public double PrimeiroS = 0.5, ReconectaS = 1.0;
    /// <summary>Laço C: o primeiro quadro-chave da época não conta como início do espectador (só o seguinte).</summary>
    public bool PerdeOPrimeiro;
    /// <summary>O ffmpeg do envio nunca chega a abrir.</summary>
    public bool FalhaAoAbrir;
    /// <summary>
    /// O espectador pede sozinho (a cada <see cref="AutoPedirACadaS"/>, a partir de <see cref="AutoPedirDesdeS"/>) enquanto ainda não tem a imagem. Como no mpv real, a imagem só aparece quando o último
    /// QUADRO-CHAVE mandado passou de Pos + 0,4 (a faixa procurável só cresce com o quadro-chave seguinte) mais <see cref="RedeS"/> de rede; <see cref="ImagemEm"/> é quando isso acontece.
    /// </summary>
    public bool AutoPedir; public double AutoPedirDesdeS = 12, AutoPedirACadaS = 4;
    public double ImagemEm = double.NaN;
    /// <summary>Atraso da rede entre o envio e o espectador ter o quadro-chave.</summary>
    public double RedeS = 0.4;
    double _alcancouEm = double.NaN;
    public int Pedidos;

    readonly Func<EstadoDeEpoca, int, int, bool, double, PedidoDeRecarga> _pedidoRegra = regraDoPedido ?? ((e, ep, at, assiste, idade) => RegraDeEpoca.DecidirPedido(e, ep, at, assiste, idade));
    public double T;
    public int NoMesmoPonto;
    readonly Dictionary<string, (int Epoca, double Em)> _pedidos = new();
    readonly HashSet<string> _saiu = new();
    public int PedidosGuardados => _pedidos.Count;
    public bool PedidoPendente => _pedidos.Count > 0;
    double _posBase, _tBase; bool _tocando;
    public double Pos => _tocando ? _posBase + (T - _tBase) : _posBase;
    bool _aberta, _parou, _puloPendente;
    double _t0, _kf0, _epocaInicio, _maiorPos, _tAvanco, _ultimoAuto = double.NegativeInfinity;
    public double PtsMax = double.NaN;
    public int Epocas, Seguidas;
    public List<Abertura> Aberturas { get; } = new();
    readonly List<Viewer> _vs = new();

    sealed class Viewer { public double Inicio = double.NaN, AttachEm; public bool Meio; }

    public void Posicionar(double pos, bool tocando) { _posBase = pos; _tBase = T; _tocando = tocando; }
    public void Pular(double pos) { _posBase = pos; _tBase = T; _puloPendente = true; }
    /// <summary>Um espectador novo (Adicionar): o freio recomeça e o SRT dele anexa no último quadro-chave da época, se houver época.</summary>
    public void Entrar() { Seguidas = NoMesmoPonto = 0; _vs.Add(new Viewer { AttachEm = T + 0.3, Meio = _aberta }); }

    /// <summary>Quem assiste (<paramref name="sid"/>) pede a recarga: como o Recarregar do EnvioStream, avalia já; só fica guardado o que espera.</summary>
    public void Pedir(string sid = "a")
    {
        if (!_aberta) return;
        _pedidos[sid] = (Epocas, T);
        Pedidos++;
        AvaliarPedidos();
    }
    /// <summary>Quem pediu saiu da sala.</summary>
    public void PedinteSai(string sid = "a") { _saiu.Add(sid); }

    public void Rodar(double s) { double fim = T + s; while (T < fim - 1e-9) Passo(); }

    double PtsChave => double.IsNaN(PtsMax) ? double.NaN : _kf0 + Math.Floor((PtsMax - _kf0) / Gop + 1e-9) * Gop;

    EstadoDeEpoca Estado()
    {
        double inicioDeTodos = double.NaN;
        foreach (var v in _vs) if (!double.IsNaN(v.Inicio) && (double.IsNaN(inicioDeTodos) || v.Inicio > inicioDeTodos)) inicioDeTodos = v.Inicio;
        // o trinco do EnvioStream (copiado aqui: o Sim não exercita o EnvioStream)
        if (double.IsNaN(_alcancouEm) && _aberta && !_parou && RegraDeEpoca.Alcancou(PtsChave, Pos, false)) _alcancouEm = T;
        return new EstadoDeEpoca(Pos, _puloPendente, _aberta && !_parou, _parou, _epocaInicio, _aberta ? T - _t0 : 0, _aberta ? T - _tAvanco : 0,
            PtsMax, PtsChave, inicioDeTodos, _maiorPos, false, Seguidas, _tocando, NoMesmoPonto, double.IsNaN(_alcancouEm) ? double.NaN : T - _alcancouEm);
    }

    void AvaliarPedidos()
    {
        if (_pedidos.Count == 0) return;
        var e = Estado();
        bool abrir = false;
        foreach (var sid in _pedidos.Keys.ToList())
        {
            var (ep, em) = _pedidos[sid];
            var p = _pedidoRegra(e, ep, Epocas, !_saiu.Contains(sid), T - em);
            if (p == PedidoDeRecarga.Desistir) _pedidos.Remove(sid);
            else if (p == PedidoDeRecarga.Abrir) abrir = true;
        }
        if (abrir) Abrir(new DecisaoDeEpoca(true, "pedido de recarga", false, false, null));
    }

    public void Passo()
    {
        T += 0.4;
        if (_aberta && !_parou)
        {
            double dt = T - _t0;
            if (dt > PrimeiroS)
            {
                double alvo = Math.Min(_kf0 + Vel * (dt - PrimeiroS), Pos + 30);
                if (double.IsNaN(PtsMax) || alvo > PtsMax + 1e-9) { PtsMax = double.IsNaN(PtsMax) ? Math.Max(alvo, _kf0) : Math.Max(PtsMax, alvo); _tAvanco = T; }
            }
        }
        _maiorPos = Math.Max(_maiorPos, Pos);
        if (_tocando) NoMesmoPonto = 0;
        if (double.IsNaN(ImagemEm) && !double.IsNaN(PtsMax) && PtsChave >= Pos + 0.4) ImagemEm = T + RedeS;
        // os SRTs dos espectadores conectam e a primeira imagem dá o "início" de cada um
        foreach (var v in _vs)
        {
            if (T < v.AttachEm || !double.IsNaN(v.Inicio) || double.IsNaN(PtsMax)) continue;
            if (v.Meio) v.Inicio = PtsChave;                                  // Anexar: o trecho guardado desde o último quadro-chave
            else if (!PerdeOPrimeiro) v.Inicio = _kf0;                        // o primeiro quadro-chave da época
            else if (PtsChave >= _kf0 + Gop - 1e-9) v.Inicio = _kf0 + Gop;    // laço C: só o seguinte contou
        }
        if (_vs.Count == 0) return;
        // o espectador que pede sozinho
        if (AutoPedir && T >= AutoPedirDesdeS && T - _ultimoAuto >= AutoPedirACadaS - 1e-9 && (double.IsNaN(ImagemEm) || T < ImagemEm)) { _ultimoAuto = T; Pedir("auto"); }
        var d = regra(Estado());
        if (!d.Abrir)
        {
            bool pulouSemEpoca = _puloPendente;
            _puloPendente = false;
            if (pulouSemEpoca) _pedidos.Clear();   // pulo atendido sem época nova: os pedidos guardados eram de antes dele
            else AvaliarPedidos();
            return;
        }
        Abrir(d);
    }

    void Abrir(DecisaoDeEpoca d)
    {
        double idade = _aberta ? T - _t0 : 0;
        Aberturas.Add(new Abertura(T, idade, Seguidas, d.Pulo, d.Livre, d.Motivo));
        Seguidas = d.Livre ? 0 : RegraDeEpoca.ProximaContagem(Seguidas, d.Pulo, idade);
        NoMesmoPonto = RegraDeEpoca.ProximoNoMesmoPonto(NoMesmoPonto, _tocando, d.Pulo, d.Livre, d.Parou, Pos, _epocaInicio);
        _pedidos.Clear(); _saiu.Clear();
        Epocas++; _aberta = true; _parou = FalhaAoAbrir; _puloPendente = false;
        _t0 = T; _epocaInicio = _maiorPos = Pos; _tAvanco = T; PtsMax = double.NaN; _alcancouEm = double.NaN;
        _kf0 = Off + Math.Floor((Pos - Off) / Gop) * Gop;
        foreach (var v in _vs) { v.Inicio = double.NaN; v.AttachEm = T + ReconectaS; v.Meio = false; }
    }
}

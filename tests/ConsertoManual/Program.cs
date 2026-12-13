using Streemu.Media;

// Botão de conserto do player (Media/ConsertoManual.cs, spec 049): intervalo de 10 s, ressincronizar e medir (sem contar os 3 s de silêncio do mpv),
// reabrir se não melhorou, "não voltou" quando a imagem que chega continua ruim, limites compartilhados com a vigia e os prazos sem amostra.
// Regra pura: o relógio é o das amostras. Saída: uma linha OK/FALHA por caso; o código de saída é 0 só sem falha.

var linhas = new List<string>();
int falhas = 0;
void Caso(string nome, Func<string?> corpo)
{
    string? erro;
    try { erro = corpo(); } catch (Exception e) { erro = e.ToString(); }
    if (erro == null) linhas.Add("OK    conserto-manual-" + nome); else { linhas.Add($"FALHA conserto-manual-{nome}: {erro}"); falhas++; }
}

const double Travado = 81, Normal = 30;   // descartes/s a 90 FPS em 60 Hz (limiar 69/s): a série de campo de 2026-12-08

// ---------------------------------------------------------------- o clique e o intervalo

Caso("cedo demais: o segundo clique dentro de 10 s nao faz nada, registra uma vez, e o de depois dos 10 s age", () =>
{
    var s = new Sim();
    s.Roda(20, _ => Normal);
    s.Clica();
    s.Roda(8, i => Normal);   // conclui "voltou" em ~6 s
    if (s.C.Ativo) return "ainda ativo: " + s.Resumo;
    var c1 = s.Clica();       // ~8 s depois do primeiro clique
    var c2 = s.Clica();
    if (c1.Acao != AcaoDoConserto.Concluir || c1.Resultado != ResultadoDoConserto.CedoDemais || !c1.Registrar) return $"1o cedo: {c1}";
    if (c2.Resultado != ResultadoDoConserto.CedoDemais || c2.Registrar) return $"2o cedo registrou de novo: {c2}";
    if (s.C.Texto(s.Ms) != "Espere um pouco para tentar de novo") return "texto: " + s.C.Texto(s.Ms);
    s.Roda(3, _ => Normal);
    var c3 = s.Clica();
    return c3.Acao == AcaoDoConserto.Ressincronizar ? null : $"aos 11 s: {c3.Acao} {c3.Resultado}";
});

Caso("cedo demais: clicar com o player no meio de uma reabertura nao gasta o intervalo", () =>
{
    var s = new Sim();
    s.Roda(5, _ => Normal);
    var c = s.Clica(ocupado: true);
    if (c.Resultado != ResultadoDoConserto.CedoDemais || s.C.Ativo) return "ocupado: " + c;
    var d = s.Clica();
    return d.Acao == AcaoDoConserto.Ressincronizar ? null : "depois: " + d.Acao;
});

Caso("cedo demais com o conserto girando: o recusado nao para nem apaga o conserto, mostra o aviso por 3 s e o resultado final o substitui", () =>
{
    var s = new Sim();
    s.Roda(10, _ => Travado);
    s.Clica();
    s.Roda(1, _ => 0);
    var c = s.Clica();
    if (c.Resultado != ResultadoDoConserto.CedoDemais || !s.C.Ativo) return $"recusado: {c.Resultado}, ativo {s.C.Ativo}";
    if (s.C.Texto(s.Ms) != "Consertando…") return "o texto do conserto sumiu: " + s.C.Texto(s.Ms);
    if (s.C.Ultimo(s.Ms) is not { Resultado: ResultadoDoConserto.CedoDemais }) return "o barra nao soube do recusado";
    for (int i = 0; i < 12 && s.C.Ativo; i++) s.Roda(1, k => i < 2 ? 0 : Normal);
    var fim = s.Decisoes.LastOrDefault(x => x.D.Acao == AcaoDoConserto.Concluir && x.D.Resultado != ResultadoDoConserto.CedoDemais);
    if (fim.D.Resultado != ResultadoDoConserto.Voltou) return "o conserto nao seguiu ate o fim: " + s.Resumo;
    return s.C.Ultimo(s.Ms) is { Resultado: ResultadoDoConserto.Voltou } ? null : "o resultado final nao substituiu o aviso";
});

Caso("cedo demais de poucos segundos atras nao vale para o conserto que comeca agora", () =>
{
    var s = new Sim();
    s.Roda(20, _ => Normal);
    s.Clica();
    s.Roda(8, _ => Normal);
    s.Clica();           // recusado
    s.Roda(2, _ => Normal);
    var c = s.Clica();   // ~10 s depois do primeiro: aceito
    if (c.Acao != AcaoDoConserto.Ressincronizar) return "nao aceitou: " + c.Acao;
    return s.C.Ultimo(s.Ms) == null ? null : "o aviso velho seguiu valendo: " + s.C.Ultimo(s.Ms);
});

// ---------------------------------------------------------------- ressincronizar

Caso("travado: o clique ressincroniza e, com o descarte normal depois dos 3 s de silencio, diz voltou (etapa ressincronizou) em ~6 s", () =>
{
    var s = new Sim();
    s.Roda(10, _ => Travado);
    var c = s.Clica();
    if (c.Acao != AcaoDoConserto.Ressincronizar || !s.C.Ativo || s.C.Texto(s.Ms) != "Consertando…") return $"clique: {c.Acao}, ativo {s.C.Ativo}, texto {s.C.Texto(s.Ms)}";
    long t0 = s.Ms;
    s.Roda(12, i => i <= 3 ? 0 : Normal);   // drop-buffers: ~3 s sem quadros, depois o normal
    var fim = s.Decisoes.LastOrDefault(x => x.D.Acao == AcaoDoConserto.Concluir);
    if (fim.D.Resultado != ResultadoDoConserto.Voltou || fim.D.Etapa != "ressincronizou") return "resultado: " + s.Resumo;
    double dt = (fim.Ms - t0) / 1000.0;
    if (dt < 5.5 || dt > 7) return $"concluiu {dt} s depois do clique";
    if (fim.D.DescartesAntes < 75 || fim.D.FpsAntes != 90) return $"antes: {fim.D.DescartesAntes}/s {fim.D.FpsAntes} FPS";
    if (fim.D.DescartesDepois is < 25 or > 35 || fim.D.FpsDepois != 90) return $"depois: {fim.D.DescartesDepois}/s {fim.D.FpsDepois} FPS";
    return fim.D.Registrar && fim.D.Ms == fim.Ms - t0 ? null : $"ms {fim.D.Ms}, registrar {fim.D.Registrar}";
});

Caso("os 3 s de silencio do mpv depois do drop-buffers nao contam: descarte 0 e depois travado de novo nao e voltou", () =>
{
    var s = new Sim();
    s.Roda(10, _ => Travado);
    s.Clica();
    s.Roda(8, i => i <= 3 ? 0 : Travado);
    var primeira = s.Decisoes.Skip(1).FirstOrDefault();
    return primeira.D.Acao == AcaoDoConserto.Reabrir && primeira.D.Resultado == null ? null : "decisoes: " + s.Resumo;
});

Caso("imagem boa: clicar nao piora (descarte normal -> voltou, sem reabrir)", () =>
{
    var s = new Sim();
    s.Roda(20, _ => Normal);
    s.Clica();
    s.Roda(10, i => i <= 3 ? 0 : Normal);
    return s.Decisoes.Count == 2 && s.Decisoes[1].D.Resultado == ResultadoDoConserto.Voltou ? null : s.Resumo;
});

Caso("fps abaixo da metade do anunciado e imagem que nao chega, mesmo com descarte baixo: nao conta como voltou", () =>
{
    var s = new Sim { Fps = 20 };
    s.Roda(10, _ => 0);
    s.Clica();
    s.Roda(8, _ => 0);
    return s.Decisoes.Skip(1).FirstOrDefault().D.Acao == AcaoDoConserto.Reabrir ? null : "decisoes: " + s.Resumo;
});

Caso("contador do mpv que zera no meio da medida nao vira voltou", () =>
{
    var s = new Sim();
    s.Roda(10, _ => Travado);
    s.Clica();
    s.Roda(2, _ => 0);
    s.ZeraContador();
    s.Roda(8, _ => Travado);   // o contador caiu para 0 e voltou a subir travado
    return s.Decisoes.Any(x => x.D.Resultado == ResultadoDoConserto.Voltou) ? "disse voltou: " + s.Resumo : null;
});

// ---------------------------------------------------------------- reabrir

Caso("nao melhorou: reabre; reaberto e normal, diz voltou (etapa reabriu) e some o 'consertando' depois de 3 s", () =>
{
    var s = new Sim();
    s.Roda(10, _ => Travado);
    s.Clica();
    s.Roda(8, i => i <= 3 ? 0 : Travado);
    if (s.Decisoes.Count != 2 || s.Decisoes[1].D.Acao != AcaoDoConserto.Reabrir) return "nao reabriu: " + s.Resumo;
    // o player reabre: contador novo; so ha amostras quando a imagem volta (2 s depois)
    s.Passos(2);
    s.C.PlayerAberto(s.Ms);
    s.ZeraContador();
    s.Passos(2);
    s.Roda(7, _ => Normal);
    var fim = s.Decisoes.Last();
    if (fim.D.Resultado != ResultadoDoConserto.ReabriuVoltou || fim.D.Etapa != "reabriu") return "fim: " + s.Resumo;
    if (s.C.Texto(fim.Ms) != "Voltou") return "texto: " + s.C.Texto(fim.Ms);
    return s.C.Texto(fim.Ms + 3_000) == null && s.C.Texto(fim.Ms + 2_900) == "Voltou" ? null : "o texto nao sumiu aos 3 s";
});

Caso("reaberto e a imagem que chega continua ruim: nao voltou (parece ser no PC de quem transmite)", () =>
{
    var s = new Sim();
    s.Roda(10, _ => Travado);
    s.Clica();
    s.Roda(8, i => i <= 3 ? 0 : Travado);
    s.C.PlayerAberto(s.Ms);
    s.ZeraContador();
    s.Roda(10, _ => Travado);
    var fim = s.Decisoes.Last();
    return fim.D.Resultado == ResultadoDoConserto.NaoVoltou && fim.D.Etapa == "reabriu" && s.C.Texto(fim.Ms) == "Parece ser no PC de quem transmite" ? null : "fim: " + s.Resumo;
});

Caso("sem IPC (ffplay): reabre direto, sem ressincronizar", () =>
{
    var s = new Sim();
    s.Roda(10, _ => Travado);
    var c = s.Clica(ipc: false);
    return c.Acao == AcaoDoConserto.Reabrir && c.Etapa == "reabriu" ? null : "acao: " + c.Acao;
});

Caso("a ressincronizacao que nao saiu (pipe do mpv) vai direto para a reabertura", () =>
{
    var s = new Sim();
    s.Roda(10, _ => Travado);
    s.Clica();
    s.Anota(s.C.RessincronizacaoFalhou(s.Ms + 300));
    return s.Decisoes.Count == 2 && s.Decisoes[1].D.Acao == AcaoDoConserto.Reabrir ? null : s.Resumo;
});

// ---------------------------------------------------------------- limites

Caso("sem reabertura disponivel: ressincroniza, nao melhorou e termina em limite (etapa ressincronizou)", () =>
{
    var s = new Sim { PodeReabrir = false };
    s.Roda(10, _ => Travado);
    s.Clica();
    s.Roda(8, i => i <= 3 ? 0 : Travado);
    var fim = s.Decisoes.Last();
    return fim.D.Resultado == ResultadoDoConserto.Limite && fim.D.Etapa == "ressincronizou" && s.C.Texto(fim.Ms) == "Muitas tentativas; espere um pouco" ? null : s.Resumo;
});

Caso("sem IPC e sem reabertura disponivel: limite na hora, sem etapa", () =>
{
    var s = new Sim { PodeReabrir = false };
    var c = s.Clica(ipc: false);
    return c.Resultado == ResultadoDoConserto.Limite && c.Etapa == null && c.Registrar && !s.C.Ativo ? null : c.ToString();
});

Caso("vigia: a reabertura manual entra nos limites (3 em 10 min, 6 por hora) e reinicia a graca dela", () =>
{
    var v = new VigiaDoPlayer { RessincronizarDisponivel = false };
    long t = 0;
    for (int i = 0; i < 3; i++)
    {
        if (!v.PodeReabrirManual(t)) return $"negou a {i + 1}a reabertura";
        v.ReaberturaManual(t);
        v.PlayerAberto(t);
        t += 60_000;
    }
    if (v.PodeReabrirManual(t)) return "deixou a 4a reabertura em 10 min";
    if (!v.PodeReabrirManual(t + 8 * 60_000)) return "nao liberou depois dos 10 min";
    // 6 por hora: 3 + 3 espacadas
    long u = t + 8 * 60_000;
    for (int i = 0; i < 3; i++) { v.ReaberturaManual(u); v.PlayerAberto(u); u += 11 * 60_000; }
    return v.PodeReabrirManual(u) ? "deixou a 7a em 1 h" : null;
});

Caso("vigia: depois da reabertura manual a graca de 15 s segura a vigia mesmo com a imagem travada", () =>
{
    var v = new VigiaDoPlayer { RessincronizarDisponivel = false };
    long t = 100_000, d = 0;
    v.ReaberturaManual(t);
    v.PlayerAberto(t);
    for (int i = 1; i <= 14; i++) { t += 1000; d += 81; var r = v.Observar(new AmostraDaVigia(t, d, 90, 60, FpsAnunciado: 90)); if (r.Acao != AcaoDaVigia.Nada) return $"agiu na graca, {i} s: {r.Acao}"; }
    return null;
});

Caso("vigia: com um episodio em curso a reabertura manual conta nas 2 do episodio", () =>
{
    var v = new VigiaDoPlayer { RessincronizarDisponivel = false };
    long t = 0, d = 0;
    // detecta (reabre direto: sem IPC)
    DecisaoDaVigia r = default;
    for (int i = 1; i <= 40 && r.Acao != AcaoDaVigia.Reabrir; i++) { t += 1000; d += 81; r = v.Observar(new AmostraDaVigia(t, d, 90, 60, FpsAnunciado: 90)); }
    if (r.Acao != AcaoDaVigia.Reabrir) return "nao detectou";
    v.PlayerAberto(t);                                    // 1a reabertura (a da vigia)
    if (!v.PodeReabrirManual(t)) return "negou a 2a";
    v.ReaberturaManual(t); v.PlayerAberto(t);             // 2a (a manual)
    return v.PodeReabrirManual(t) ? "deixou a 3a no mesmo episodio" : null;
});

Caso("vigia: reabertura manual em Desistiu nao volta a vigia para Travado nem soma desistencia ou dobra a espera quando falha", () =>
{
    var v = new VigiaDoPlayer { RessincronizarDisponivel = false };
    long t = 0, d = 0; int desistiu = 0;
    DecisaoDaVigia r = default;
    for (int i = 1; i <= 200 && desistiu == 0; i++)
    {
        t += 1000; d += 81;
        r = v.Observar(new AmostraDaVigia(t, d, 90, 60, FpsAnunciado: 90));
        if (r.Acao == AcaoDaVigia.Reabrir) { v.PlayerAberto(t); d = 0; }
        if (r.Acao == AcaoDaVigia.Desistiu) desistiu++;
    }
    if (desistiu != 1 || v.Estado != EstadoDaVigia.Desistiu) return "nao chegou a desistir: " + v.Estado;
    v.ReaberturaManual(t);                    // o botao reabre em Desistiu
    if (v.Estado != EstadoDaVigia.Desistiu) return "a reabertura manual tirou a vigia de Desistiu: " + v.Estado;
    v.PlayerAberto(t); d = 0;
    for (int i = 1; i <= 90; i++)                // a reabertura manual falha: a imagem segue travada
    {
        t += 1000; d += 81;
        r = v.Observar(new AmostraDaVigia(t, d, 90, 60, FpsAnunciado: 90));
        if (r.Acao is AcaoDaVigia.Desistiu or AcaoDaVigia.Reabrir) return $"a vigia agiu ({r.Acao}) {i} s depois da reabertura manual em Desistiu (somou desistencia ou dobrou a espera)";
    }
    return v.Estado == EstadoDaVigia.Desistiu ? null : "estado " + v.Estado;
});

Caso("vigia: reabertura cedida ao conserto nao atribui a recuperacao a uma reabertura que nao houve (resolveu sozinho)", () =>
{
    var v = new VigiaDoPlayer { RessincronizarDisponivel = false };
    long t = 0, d = 0;
    DecisaoDaVigia r = default;
    for (int i = 1; i <= 40 && r.Acao != AcaoDaVigia.Reabrir; i++) { t += 1000; d += 81; r = v.Observar(new AmostraDaVigia(t, d, 90, 60, FpsAnunciado: 90)); }
    if (r.Acao != AcaoDaVigia.Reabrir) return "nao detectou";
    v.ReaberturaCedida(t);                       // o conserto manual estava agindo: o app nao reabriu
    DecisaoDaVigia rec = default;
    for (int i = 1; i <= 40 && rec.Acao != AcaoDaVigia.Recuperou; i++) { t += 1000; d += 30; rec = v.Observar(new AmostraDaVigia(t, d, 90, 60, FpsAnunciado: 90)); }
    if (rec.Acao != AcaoDaVigia.Recuperou) return "nao recuperou";
    return rec.Resolveu == "sozinho" ? null : $"resolveu: {rec.Resolveu} (nenhuma reabertura aconteceu)";
});

Caso("vigia: desistiu (2 reaberturas gastas no episodio) mas as janelas de 10 min e 1 h livres: o botao pode reabrir", () =>
{
    var v = new VigiaDoPlayer { RessincronizarDisponivel = false };
    long t = 0, d = 0;
    DecisaoDaVigia r = default;
    for (int i = 1; i <= 200 && r.Acao != AcaoDaVigia.Desistiu; i++)
    {
        t += 1000; d += 81;
        r = v.Observar(new AmostraDaVigia(t, d, 90, 60, FpsAnunciado: 90));
        if (r.Acao == AcaoDaVigia.Reabrir) { v.PlayerAberto(t); d = 0; }
    }
    if (r.Acao != AcaoDaVigia.Desistiu || v.Estado != EstadoDaVigia.Desistiu) return "nao chegou a desistir: " + v.Estado;
    if (!v.PodeReabrirManual(t)) return "negou em Desistiu com as janelas livres (travamento longo: o botao so dizia 'muitas tentativas')";
    // as janelas de tempo continuam valendo: com 3 reaberturas nos ultimos 10 min nao pode
    v.ReaberturaManual(t);
    return v.PodeReabrirManual(t) ? "deixou a 4a reabertura em 10 min" : null;
});

// ---------------------------------------------------------------- janela fora (minimizada, escondida)

Caso("janela fora durante a ressincronizacao: termina em interrompido, sem culpa nem reabertura, e os prazos nao andam depois", () =>
{
    var s = new Sim();
    s.Roda(10, _ => Travado);
    s.Clica();
    s.Roda(2, _ => 0);
    var f = s.C.JanelaFora(s.Ms);
    if (f.Acao != AcaoDoConserto.Concluir || f.Resultado != ResultadoDoConserto.Interrompido || !f.Registrar || f.Etapa != "ressincronizou") return "decisao: " + f;
    if (s.C.Ativo) return "ainda ativo";
    if (s.C.Texto(s.Ms) == "Parece ser no PC de quem transmite") return "culpou o PC de quem transmite";
    s.Passos(40);
    if (s.Decisoes.Count != 1) return "agiu depois de interrompido: " + s.Resumo;
    var de = s.C.JanelaFora(s.Ms);
    return de.Acao == AcaoDoConserto.Nada ? null : "janela fora sem conserto devolveu " + de.Acao;
});

Caso("janela fora na reabertura: interrompido (etapa reabriu), nunca nao_voltou pelo prazo de 25 s", () =>
{
    var s = new Sim();
    s.Roda(10, _ => Travado);
    s.Clica(ipc: false);
    s.Passos(3);
    var f = s.C.JanelaFora(s.Ms);
    if (f.Resultado != ResultadoDoConserto.Interrompido || f.Etapa != "reabriu") return "decisao: " + f;
    s.Passos(30);
    return s.Decisoes.All(x => x.D.Resultado != ResultadoDoConserto.NaoVoltou) ? null : "culpou o transmissor: " + s.Resumo;
});

Caso("interrompido nao some o intervalo: o clique logo depois ainda e cedo demais", () =>
{
    var s = new Sim();
    s.Roda(5, _ => Normal);
    s.Clica();
    s.C.JanelaFora(s.Ms + 1000);
    s.Ms += 2000;
    var c = s.Clica();
    return c.Resultado == ResultadoDoConserto.CedoDemais ? null : "acao: " + c.Acao;
});

Caso("reabertura recusada com a janela fora: interrompido com a etapa que de fato aconteceu (nada, ou ressincronizou), nunca reabriu", () =>
{
    var s = new Sim();
    s.Roda(10, _ => Travado);
    s.Clica(ipc: false);                         // sem IPC: pede reabrir direto, e o app recusa (janela escondida)
    var f = s.C.ReaberturaRecusada(s.Ms);
    if (f.Resultado != ResultadoDoConserto.Interrompido || f.Etapa != null || !f.Registrar || s.C.Ativo) return "sem IPC: " + f;
    var t = new Sim();
    t.Roda(10, _ => Travado);
    t.Clica();
    t.Roda(13, _ => Travado);                    // a ressincronizacao nao melhorou: o conserto pede reabrir
    if (!t.Decisoes.Any(x => x.D.Acao == AcaoDoConserto.Reabrir)) return "nao pediu reabrir: " + t.Resumo;
    var g = t.C.ReaberturaRecusada(t.Ms);        // o app recusa
    if (g.Resultado != ResultadoDoConserto.Interrompido || g.Etapa != "ressincronizou" || t.C.Ativo) return "depois da ressincronizacao: " + g;
    // fora do conserto nao faz nada
    return t.C.ReaberturaRecusada(t.Ms).Acao == AcaoDoConserto.Nada ? null : "agiu sem conserto";
});

// ---------------------------------------------------------------- a medida da reabertura conta da primeira amostra

Caso("reaberto: a medida conta da primeira amostra depois da abertura, nao do Launch (o fps ainda subindo nao vira nao_voltou)", () =>
{
    var s = new Sim();
    s.Roda(10, _ => Travado);
    s.Clica(ipc: false);
    s.Passos(1);
    s.C.PlayerAberto(s.Ms);
    s.ZeraContador();
    s.Passos(8);                                  // o video so aparece (as amostras so chegam) 8 s depois do Launch
    s.Roda(8, i => i <= 3 ? 300 : Normal);       // a imagem ainda assenta nos primeiros 3 s
    var fim = s.Decisoes.Last();
    return fim.D.Resultado == ResultadoDoConserto.ReabriuVoltou ? null : "fim: " + s.Resumo;
});

// ---------------------------------------------------------------- prazos sem amostra

Caso("sem amostras: a ressincronizacao sem medida reabre em 12 s e a reabertura sem imagem diz nao voltou em 25 s", () =>
{
    var s = new Sim();
    s.Roda(10, _ => Travado);
    s.Clica();
    s.Passos(11);
    if (s.Decisoes.Count != 1) return "antes dos 12 s: " + s.Resumo;
    s.Passos(2);
    if (s.Decisoes.Count != 2 || s.Decisoes[1].D.Acao != AcaoDoConserto.Reabrir) return "aos 13 s: " + s.Resumo;
    s.Passos(23);
    if (s.Decisoes.Count != 2) return "antes dos 25 s: " + s.Resumo;
    s.Passos(3);
    return s.Decisoes.Last().D.Resultado == ResultadoDoConserto.NaoVoltou ? null : "aos 26 s: " + s.Resumo;
});

Caso("sem fps conhecido: depois da ressincronizacao conta como nao melhorou; depois da reabertura, como voltou", () =>
{
    var s = new Sim { Fps = 0, Anunciado = 0 };
    s.Roda(10, _ => 0);
    s.Clica();
    s.Roda(8, _ => 0);
    if (s.Decisoes.Skip(1).FirstOrDefault().D.Acao != AcaoDoConserto.Reabrir) return "ressinc: " + s.Resumo;
    s.C.PlayerAberto(s.Ms);
    s.Roda(8, _ => 0);
    return s.Decisoes.Last().D.Resultado == ResultadoDoConserto.ReabriuVoltou ? null : "reaberto: " + s.Resumo;
});

Caso("Reiniciar (live nova) zera o intervalo", () =>
{
    var s = new Sim();
    s.Roda(5, _ => Normal);
    s.Clica();
    s.C.Reiniciar();
    var c = s.Clica();
    return c.Acao == AcaoDoConserto.Ressincronizar ? null : "acao: " + c.Acao;
});

// ---------------------------------------------------------------- codigos e textos

Caso("codigos da telemetria e textos da barra", () =>
{
    string[] cod = [.. Enum.GetValues<ResultadoDoConserto>().Select(ConsertoManual.Codigo)];
    if (string.Join(",", cod) != "voltou,reabriu_voltou,nao_voltou,cedo_demais,limite,interrompido") return string.Join(",", cod);
    if (ConsertoManual.Mensagem(ResultadoDoConserto.Interrompido).Contains("transmite")) return "interrompido culpa quem transmite";
    return ConsertoManual.Mensagem(ResultadoDoConserto.ReabriuVoltou) == "Voltou" ? null : "mensagem";
});

// ---------------------------------------------------------------- fase B (spec 049, seção 4): a decisão do host e a espera do espectador

var semNumero = new NumerosDoHost(false, false, false);

Caso("host: numero que confirma (relogio perdido, imagem suspeita ou trancos) pede a reabertura com um espectador so", () =>
{
    foreach (var n in new[] { new NumerosDoHost(true, false, false), new NumerosDoHost(false, true, false), new NumerosDoHost(false, false, true) })
    {
        var r = new PedidosDosEspectadores().Receber("ana", 1000, true, n);
        if (!r.Aceito || r.Decisao != DecisaoDoPedido.Confirmado) return $"{n}: {r}";
    }
    return null;
});

Caso("host: sem numero e com um espectador so, nao reabre (sem_sinal)", () =>
{
    var r = new PedidosDosEspectadores().Receber("ana", 1000, true, semNumero);
    return r is { Aceito: true, Decisao: DecisaoDoPedido.SemSinal, PedidosNaJanela: 1 } ? null : r.ToString();
});

Caso("host: dois espectadores diferentes em ate 10 s reabrem mesmo sem numero; o primeiro ja tinha ouvido sem_sinal", () =>
{
    var p = new PedidosDosEspectadores();
    var a = p.Receber("ana", 0, true, semNumero);
    var b = p.Receber("bia", 9_999, true, semNumero);
    if (a.Decisao != DecisaoDoPedido.SemSinal) return "a: " + a;
    return b is { Aceito: true, Decisao: DecisaoDoPedido.DoisEspectadores, PedidosNaJanela: 2 } ? null : "b: " + b;
});

Caso("host: a janela de 10 s expira (o segundo pedido 10 s depois nao soma)", () =>
{
    var p = new PedidosDosEspectadores();
    p.Receber("ana", 0, true, semNumero);
    var b = p.Receber("bia", 10_000, true, semNumero);
    return b is { Aceito: true, Decisao: DecisaoDoPedido.SemSinal, PedidosNaJanela: 1 } ? null : b.ToString();
});

Caso("host: um espectador repetindo nao conta duas vezes: dentro de 10 s e ignorado sem resposta, e depois dos 10 s ainda e um so", () =>
{
    var p = new PedidosDosEspectadores();
    p.Receber("ana", 0, true, semNumero);
    var repetido = p.Receber("ana", 4_000, true, semNumero);
    if (repetido.Aceito) return "repetido dentro de 10 s foi aceito: " + repetido;
    var depois = p.Receber("ana", 10_500, true, semNumero);
    if (depois is not { Aceito: true, Decisao: DecisaoDoPedido.SemSinal, PedidosNaJanela: 1 }) return "depois: " + depois;
    // o ignorado nao renova o prazo dele nem faz companhia para outro: bia em 11 s ve so a ana dos 10,5 s (1 outro) e entao reabre
    var bia = p.Receber("bia", 11_000, true, semNumero);
    return bia.Decisao == DecisaoDoPedido.DoisEspectadores ? null : "bia: " + bia;
});

Caso("host: live fora do ar ignora o pedido e nao o guarda para o proximo", () =>
{
    var p = new PedidosDosEspectadores();
    if (p.Receber("ana", 0, false, new NumerosDoHost(true, true, true)).Aceito) return "aceitou com a live fora do ar";
    var b = p.Receber("bia", 1_000, true, semNumero);
    return b is { Aceito: true, Decisao: DecisaoDoPedido.SemSinal, PedidosNaJanela: 1 } ? null : b.ToString();
});

Caso("host: a acao da resposta (reabrindo, esperando, sem_sinal_no_host) e os codigos da telemetria", () =>
{
    if (PedidosDosEspectadores.AcaoDaResposta(DecisaoDoPedido.SemSinal, reabreAgora: true, pedidoGuardado: true) != AcaoDoHost.SemSinalNoHost) return "sem sinal";
    if (PedidosDosEspectadores.AcaoDaResposta(DecisaoDoPedido.Confirmado, true, false) != AcaoDoHost.Reabrindo) return "reabrindo";
    if (PedidosDosEspectadores.AcaoDaResposta(DecisaoDoPedido.DoisEspectadores, false, true) != AcaoDoHost.Esperando) return "esperando (a espera de 30/60 s segura)";
    if (PedidosDosEspectadores.AcaoDaResposta(DecisaoDoPedido.Confirmado, false, false) != AcaoDoHost.SemSinalNoHost) return "pedido que a imagem boa ja apagou nao promete reabertura";
    string cod = string.Join(",", Enum.GetValues<AcaoDoHost>().Select(PedidosDosEspectadores.Codigo)) + "|" + string.Join(",", Enum.GetValues<DecisaoDoPedido>().Select(PedidosDosEspectadores.Codigo));
    return cod == "reabrindo,esperando,sem_sinal_no_host|confirmado,dois_espectadores,sem_sinal" ? null : cod;
});

Caso("host: so aceita o codigo conhecido do conserto_host (app antigo ou modificado manda valor estranho)", () =>
{
    foreach (var c in new[] { "reabrindo", "esperando", "sem_sinal_no_host" }) if (PedidosDosEspectadores.LerAcao(c) is null) return c;
    foreach (var c in new[] { null, "", "REABRINDO", "outra", "reabrindo " }) if (PedidosDosEspectadores.LerAcao(c) is not null) return $"aceitou \"{c}\"";
    return null;
});

Caso("espectador: resposta reabrindo gira em Warn ate a imagem voltar ou 15 s, e a imagem nova vira o visto", () =>
{
    var e = new EsperaDaRespostaDoHost();
    e.Iniciar(0);
    if (e.Responder(AcaoDoHost.Reabrindo, 1_000) != "reabrindo") return "resposta nao aceita";
    var v = e.Visao(2_000);
    if (v.Visual != VisualDoHost.Girando || v.Frase != "Quem transmite está reabrindo a captura") return v.ToString();
    if (e.Visao(15_999).Visual != VisualDoHost.Girando || e.Visao(16_000).Visual != VisualDoHost.Nada) return "o giro nao tem teto de 15 s";
    e.ImagemNova(5_000);
    var voltou = e.Visao(5_100);
    return voltou.Visual == VisualDoHost.Voltou && voltou.DesdeMs == 100 ? null : voltou.ToString();
});

// Achado da revisao: o nao_voltou tambem ocorre com fps normal e descartes/s altos; "voltou" depois da resposta do host usa a MESMA medida do conserto (descartes/s e fps)
Caso("espectador: reabrindo com fps normal e descartes altos nao vira visto; so a medida boa (descartes abaixo do limiar) depois da resposta vira", () =>
{
    var e = new EsperaDaRespostaDoHost();
    e.Iniciar(0); e.Responder(AcaoDoHost.Reabrindo, 1_000);
    long desc = 0;
    for (long ms = 1_000; ms <= 11_000; ms += 1_000) { desc += (long)Travado; e.Observar(new AmostraDaVigia(ms, desc, 90, 60, FpsAnunciado: 90)); }
    if (e.Visao(11_000).Visual != VisualDoHost.Girando) return "virou visto com descartes altos e fps normal: " + e.Visao(11_000);
    for (long ms = 12_000; ms <= 12_000; ms += 1_000) { desc += (long)Normal; e.Observar(new AmostraDaVigia(ms, desc, 90, 60, FpsAnunciado: 90)); }
    return e.Visao(12_000).Visual == VisualDoHost.Voltou ? null : "nao virou visto com a medida boa: " + e.Visao(12_000);
});

Caso("espectador: esperando nunca vira visto por amostra boa (o host ainda nao reabriu); fps baixo tambem nao vale", () =>
{
    var e = new EsperaDaRespostaDoHost();
    e.Iniciar(0); e.Responder(AcaoDoHost.Esperando, 1_000);
    long desc = 0;
    for (long ms = 1_000; ms <= 12_000; ms += 1_000) { desc += (long)Normal; e.Observar(new AmostraDaVigia(ms, desc, 90, 60, FpsAnunciado: 90)); }
    if (e.Visao(12_000).Visual != VisualDoHost.AmbarParado) return "esperando virou " + e.Visao(12_000).Visual;
    var r = new EsperaDaRespostaDoHost();
    r.Iniciar(0); r.Responder(AcaoDoHost.Reabrindo, 1_000);
    desc = 0;
    for (long ms = 1_000; ms <= 12_000; ms += 1_000) { desc += (long)Normal; r.Observar(new AmostraDaVigia(ms, desc, 20, 60, FpsAnunciado: 90)); }
    return r.Visao(12_000).Visual == VisualDoHost.Girando ? null : "fps baixo virou " + r.Visao(12_000).Visual;
});

Caso("espectador: esperando deixa a chave amber parada; sem_sinal_no_host so muda a dica por 3 s", () =>
{
    var e = new EsperaDaRespostaDoHost();
    e.Iniciar(0); e.Responder(AcaoDoHost.Esperando, 500);
    var v = e.Visao(1_000);
    if (v.Visual != VisualDoHost.AmbarParado || v.Frase != "Quem transmite vai reabrir a captura em instantes") return v.ToString();
    var s = new EsperaDaRespostaDoHost();
    s.Iniciar(0); s.Responder(AcaoDoHost.SemSinalNoHost, 500);
    var w = s.Visao(1_000);
    if (w.Visual != VisualDoHost.Nada || w.Frase != "O PC de quem transmite não viu problema; tente de novo em instantes") return w.ToString();
    return s.Visao(3_600).Frase == null ? null : "a dica do sem sinal passou de 3 s";
});

Caso("espectador: sem resposta em 5 s fecha como sem_resposta, uma vez so, e resposta tardia ou sem pedido nao vale", () =>
{
    var e = new EsperaDaRespostaDoHost();
    if (e.Responder(AcaoDoHost.Reabrindo, 100) != null) return "resposta sem pedido foi aceita";
    e.Iniciar(1_000);
    if (e.Passo(5_999) != null) return "fechou antes dos 5 s";
    if (e.Passo(6_000) != "sem_resposta") return "nao fechou aos 5 s";
    if (e.Passo(7_000) != null || e.Encerrar() != null) return "fechou duas vezes";
    if (e.Responder(AcaoDoHost.Reabrindo, 6_500) != null) return "resposta tardia foi aceita";
    return e.Visao(6_500).Visual == VisualDoHost.Nada ? null : "resposta tardia mudou o icone";
});

Caso("espectador: o player que fecha antes dos 5 s grava sem_resposta na hora, uma vez so; depois da resposta nao grava de novo", () =>
{
    var e = new EsperaDaRespostaDoHost();
    e.Iniciar(0);
    if (e.Encerrar() != "sem_resposta" || e.Encerrar() != null) return "encerrar";
    var f = new EsperaDaRespostaDoHost();
    f.Iniciar(0); f.Responder(AcaoDoHost.Esperando, 1_000);
    return f.Encerrar() == null && f.Passo(9_000) == null ? null : "gravou depois da resposta";
});

foreach (var l in linhas) Console.WriteLine(l);
Console.WriteLine(falhas == 0 ? $"conserto-manual: {linhas.Count} casos OK" : $"conserto-manual: {falhas} falha(s) em {linhas.Count} casos");
return falhas == 0 ? 0 : 1;

// Uma simulação: amostras de 1 s com a taxa de descartes dada pela função do instante (s desde 0). Guarda as decisões que não são "nada".
sealed class Sim
{
    public readonly ConsertoManual C;
    public readonly List<(long Ms, DecisaoDoConserto D)> Decisoes = new();
    public long Ms;
    long _descartes;
    public int Fps = 90, Anunciado = 90;
    public bool PodeReabrir = true;
    public Sim(Func<long, bool>? pode = null) { C = new ConsertoManual(pode ?? (_ => PodeReabrir)); }

    public void Anota(DecisaoDoConserto d) { if (d.Acao != AcaoDoConserto.Nada) Decisoes.Add((Ms, d)); }

    /// <summary>Anda <paramref name="segundos"/>, uma amostra por segundo, com <paramref name="taxa"/> descartes/s (função do tempo relativo ao começo desta chamada).</summary>
    public void Roda(int segundos, Func<int, double> taxa, bool reinicia = false)
    {
        for (int i = 1; i <= segundos; i++)
        {
            Ms += 1000;
            _descartes += (long)taxa(i);
            Anota(C.Observar(new AmostraDaVigia(Ms, _descartes, Fps, 60, FpsAnunciado: Anunciado)));
        }
    }
    public void Passos(int segundos) { for (int i = 0; i < segundos; i++) { Ms += 1000; Anota(C.Passo(Ms)); } }
    public DecisaoDoConserto Clica(bool ipc = true, bool ocupado = false) { var d = C.Clicar(Ms, ipc, ocupado); Anota(d); return d; }
    public void ZeraContador() => _descartes = 0;
    public string Resumo => string.Join(" | ", Decisoes.Select(x => $"{x.Ms / 1000}s {x.D.Acao} {x.D.Resultado} {x.D.Etapa}"));
}


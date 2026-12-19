// Testes do zoom e dos sons da carta em ênfase, sem navegador: a conta da vista (âncora no cursor, limites de 2x, arraste preso), a histerese da imagem nítida, o limitador e a preferência dos sons.
// A tela com DOM (voo, entrada, zoom de verdade, sons no WebAudio) é conferida por `node conferir-enfase.mjs`. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import { CHAVE_SFX, criarLimitador, panDaPosicao, gravarPreferencia, lerPreferencia, podeTocar, somDeApresentar, somMudo, VOLUME_SFX } from "../src/fichario-sfx";
import {
  capaAFrente, faceDoFichario, giroDoFichario, inclinacaoDoFichario,
  zoomQueCabe, alternarZoom, ancorar, assentou, caixaComTransbordo, deslocamentoDoTransbordo, giroDaMao, GIRO_MAX, limitar, naBorda, passouDoLimite, prender, pinca, pincaQuerCheia, PINCA_ABRE, PINCA_FECHA, querNitida, suavizar, VISTA_AJUSTADA, ZOOM_MAX, zoomDaRoda, zoomLimitado, zoomNitido, zoomSemCobrirCanto, zoomUtil,
} from "../src/fichario-zoom-modelo";

const BASE = { w: 400, h: 560 };

test("o zoom nunca passa de 2x nem desce de 1x", () => {
  assert.equal(ZOOM_MAX, 2);
  assert.equal(zoomLimitado(5), 2);
  assert.equal(zoomLimitado(0.3), 1);
  assert.equal(zoomLimitado(Number.NaN), 1);
  assert.equal(zoomDaRoda(1.9, -2000), 2);
  assert.equal(zoomDaRoda(1.05, 2000), 1);
});

test("a roda para cima amplia e para baixo reduz, em passos suaves", () => {
  assert.ok(zoomDaRoda(1, -100) > 1 && zoomDaRoda(1, -100) < 1.4);
  assert.ok(zoomDaRoda(1.6, 100) < 1.6);
  assert.equal(zoomDaRoda(1.5, Number.NaN), 1.5);
});

test("ampliar ancora o ponto sob o cursor: ele não anda na tela", () => {
  const px = 120, py = -90;
  const v = ancorar(VISTA_AJUSTADA, 2, px, py, BASE);
  // o ponto da carta que estava em (px, py) fica em (v.x + (px - 0) * s ...): na tela continua em (px, py)
  assert.ok(Math.abs(v.x + (px - v.x) - px) < 1e-9);
  assert.equal(v.s, 2);
  assert.equal(v.x, px - (px - 0) * 2);
  assert.equal(v.y, py - (py - 0) * 2);
});

test("o deslocamento fica preso: a carta ampliada nunca vai além da própria borda", () => {
  const p = prender({ s: 2, x: 9999, y: -9999 }, BASE);
  assert.equal(p.x, BASE.w / 2);
  assert.equal(p.y, -BASE.h / 2);
  const ajustada = prender({ s: 1, x: 40, y: 40 }, BASE);
  assert.deepEqual(ajustada, { s: 1, x: 0, y: 0 });
  assert.deepEqual(prender({ s: 1.5, x: Number.NaN, y: 3 }, BASE), { s: 1.5, x: 0, y: 3 });
});

test("ancorar perto da borda não passa dos limites", () => {
  const v = ancorar(VISTA_AJUSTADA, 2, BASE.w / 2, BASE.h / 2, BASE); // o canto: pediria x = -w/2... e fica no limite
  assert.ok(Math.abs(v.x) <= BASE.w / 2 && Math.abs(v.y) <= BASE.h / 2);
});

test("a suavização anda para o alvo sem passar, e assenta", () => {
  let a = 1; const alvo = 2;
  for (let i = 0; i < 40; i++) { const n = suavizar(a, alvo, 16, 70); assert.ok(n >= a && n <= alvo); a = n; }
  assert.ok(assentou({ s: a, x: 0, y: 0 }, { s: alvo, x: 0, y: 0 }) || a > 1.97);
  assert.equal(suavizar(1, 2, 16, 0), 2);
  assert.ok(assentou({ s: 2.001, x: 0.1, y: 0 }, { s: 2, x: 0, y: 0 }));
  assert.ok(!assentou({ s: 1.5, x: 0, y: 0 }, { s: 2, x: 0, y: 0 }));
});

test("o duplo clique alterna entre o ajuste e 2x", () => {
  assert.equal(alternarZoom(1), 2);
  assert.equal(alternarZoom(2), 1);
  assert.equal(alternarZoom(1.1), 2);
  assert.equal(alternarZoom(1.5), 1);
});

test("a imagem nítida entra acima de ~1,3x e só sai abaixo de ~1,15x (sem vai e vem)", () => {
  assert.equal(querNitida(1.29, false), false);
  assert.equal(querNitida(1.31, false), true);
  assert.equal(querNitida(1.2, true), true);
  assert.equal(querNitida(1.14, true), false);
  assert.equal(querNitida(1, true), false);
});

test("a pinça dá a distância e o ponto médio dos dois dedos", () => {
  const p = pinca({ x: 0, y: 0 }, { x: 30, y: 40 });
  assert.equal(p.d, 50);
  assert.equal(p.mx, 15);
  assert.equal(p.my, 20);
  assert.equal(limitar(5, 1, 3), 3);
});

test("o limitador não deixa repetir o mesmo som em menos de 90 ms nem mais de 4 em 900 ms", () => {
  const p = criarLimitador();
  assert.equal(p("pegar", 0), true);
  assert.equal(p("pegar", 50), false);
  assert.equal(p("guardar", 60), true);
  assert.equal(p("moldura", 200), true);
  assert.equal(p("pegar", 300), true);
  assert.equal(p("guardar", 500), false, "o quinto numa janela de 900 ms é cortado");
  assert.equal(p("guardar", 1300), true, "passada a janela, volta");
});

test("a preferência de som vale ligada, a menos que a pessoa a tenha desligado", () => {
  const guardado = new Map<string, string>();
  const armazem = { getItem: (k: string) => guardado.get(k) ?? null, setItem: (k: string, v: string) => { guardado.set(k, v); } };
  assert.equal(lerPreferencia(armazem), true);
  gravarPreferencia(armazem, false);
  assert.equal(guardado.get(CHAVE_SFX), "0");
  assert.equal(lerPreferencia(armazem), false);
  gravarPreferencia(armazem, true);
  assert.equal(lerPreferencia(armazem), true);
  assert.equal(lerPreferencia(null), true);
  assert.equal(lerPreferencia({ getItem: () => { throw new Error("bloqueado"); } }), true);
});

test("o som só toca ligado, fora do modo leve e com a página à vista", () => {
  assert.equal(podeTocar(true, false, false), true);
  assert.equal(podeTocar(false, false, false), false);
  assert.equal(podeTocar(true, true, false), false);
  assert.equal(podeTocar(true, false, true), false);
});

test("o volume dos efeitos é do tamanho de um efeito de interface: audível (o 0,07 antigo dava pico de 0,013) e com pico de ~0,1, abaixo do teto de 0,22 da revelação", () => {
  assert.ok(VOLUME_SFX >= 0.3 && VOLUME_SFX <= 0.6); // o pico real (~0,09 a 0,12) é medido no conferir-fichario, com o bus montado
});

test("a apresentação da carta ganha um som por raridade: comum e incomum iguais, e a única é a mais rica", () => {
  assert.equal(somDeApresentar("comum"), "apresentarComum");
  assert.equal(somDeApresentar("incomum"), "apresentarComum");
  assert.equal(somDeApresentar("rara"), "apresentarRara");
  assert.equal(somDeApresentar("ultrarara"), "apresentarUltra");
  assert.equal(somDeApresentar("unica"), "apresentarUnica");
  assert.equal(somDeApresentar("qualquer"), "apresentarComum");
});

test("o teto do zoom respeita a arte: arte / carta em pixels físicos, nunca abaixo de 1 e sem piso que estique", () => {
  assert.ok(Math.abs(zoomNitido(1000, 400, 1) - 2.5) < 1e-9, "arte de 1000 px numa carta de 400: 2,5x ainda é nítido");
  assert.ok(Math.abs(zoomNitido(1000, 500, 1) - 2) < 1e-9, "carta maior: 1000 / 500 = 2");
  assert.ok(Math.abs(zoomNitido(1000, 400, 2) - 1.25) < 1e-9, "tela de alta densidade: 1000 / 800 = 1,25, sem subir a um piso");
  assert.equal(zoomNitido(1000, 400, 3), 1, "a carta já enche a arte: nada de ampliar");
  assert.equal(zoomNitido(300, 400, 1), 1, "arte pequena: o ajuste");
  assert.equal(zoomNitido(0, 400, 1), Number.POSITIVE_INFINITY, "sem medida da arte não limita");
  assert.equal(zoomNitido(1000, 0, 1), Number.POSITIVE_INFINITY);
  assert.ok(Math.abs(zoomNitido(1000, 400, 0) - 2.5) < 1e-9, "dpr inválido vale 1");
  // as contas do zoom respeitam o teto da carta, não só os 2x de antes
  assert.equal(zoomLimitado(5, 2.6), 2.6);
  assert.equal(zoomLimitado(5), ZOOM_MAX, "sem teto passado vale o de sempre");
  assert.ok(Math.abs(zoomDaRoda(2.5, -240, 2.6) - 2.6) < 1e-9);
  assert.equal(ancorar(VISTA_AJUSTADA, 9, 0, 0, BASE, 1.5).s, 1.5);
  assert.equal(prender({ s: 3, x: 0, y: 0 }, BASE, 2.6).s, 2.6);
  assert.equal(alternarZoom(1, 1.5), 1.5, "o duplo clique não passa do teto da carta");
  assert.equal(alternarZoom(1.8, 1.5), 1);
  assert.equal(zoomUtil(2.6), 2);
  assert.equal(zoomUtil(1.5), 1.5);
});

test("a inspeção pelas bordas: pega só na faixa externa (20%), gira até ±40° e amortece, e vira ao verso acima de 70% da largura", () => {
  const base = { w: 300, h: 420, cx: 500, cy: 400 };
  assert.equal(naBorda(500, 400, base), false, "o centro é do zoom, não da inspeção");
  assert.equal(naBorda(500 - 140, 400, base), true, "perto da borda esquerda (dentro dos 20%)");
  assert.equal(naBorda(500 + 80, 400, base), false, "a 53% do centro à borda: ainda dentro do miolo");
  assert.equal(naBorda(500, 400 - 205, base), true, "borda de cima");
  assert.equal(naBorda(500 - 200, 400, base), false, "fora da carta não pega");
  assert.equal(naBorda(500, 400, { ...base, w: 0 }), false);
  const g0 = giroDaMao(0, 0, base);
  assert.deepEqual([g0.rx, g0.ry], [0, 0]);
  const g = giroDaMao(60, -80, base);
  assert.ok(g.ry > 0 && g.rx > 0, "arrastar para a direita e para cima: sinais certos");
  const forte = giroDaMao(5000, -5000, base);
  assert.ok(Math.abs(forte.ry) <= GIRO_MAX && Math.abs(forte.rx) <= GIRO_MAX, "nunca passa de ±40° nos dois eixos");
  assert.ok(Math.abs(forte.ry) > GIRO_MAX * 0.99, "e chega perto do teto");
  assert.deepEqual([giroDaMao(NaN, 10, base).ry, giroDaMao(10, 10, { w: 0, h: 0 }).rx], [0, 0], "entrada inválida não gira");
  assert.equal(passouDoLimite(200, 300), false);
  assert.equal(passouDoLimite(-220, 300), true, "acima de 70% da largura, para os dois lados");
  assert.equal(passouDoLimite(300, 0), false);
});

test("os sons ficam mudos com o app em modo leve, sem o app ter dito como está, sem permissão de som (sino, teste automático) e com movimento reduzido", () => {
  const ok = { leve: false, som: true, sabido: true, transmitindo: false, foco: false };
  assert.equal(somMudo(ok, false), false);
  assert.equal(somMudo({ ...ok, leve: true }, false), true);
  assert.equal(somMudo({ ...ok, som: false }, false), true, "o sino calado ou o teste automático");
  assert.equal(somMudo({ ...ok, sabido: false }, false), true, "antes de o app dizer");
  assert.equal(somMudo(ok, true), true);
  assert.equal(podeTocar(true, somMudo(ok, false), false), true);
});

test("o fichário fechado: um arrasto largo vira ao verso, solta na face mais perto e a capa só está à frente de -90 a 90", () => {
  assert.equal(giroDoFichario(0, 300), 0);
  assert.equal(giroDoFichario(300, 300), 180);
  assert.equal(giroDoFichario(-150, 300), -90);
  assert.equal(giroDoFichario(10, 0), 0);
  assert.equal(faceDoFichario(100), 180);
  assert.equal(faceDoFichario(40), 0);
  assert.equal(faceDoFichario(-100), -180);
  assert.equal(capaAFrente(0), true);
  assert.equal(capaAFrente(80), true);
  assert.equal(capaAFrente(100), false);
  assert.equal(capaAFrente(180), false);
  assert.equal(capaAFrente(-179), false);
  assert.equal(capaAFrente(360), true);
  assert.ok(Math.abs(inclinacaoDoFichario(10_000, 400)) <= 70);
  assert.equal(inclinacaoDoFichario(0, 400), 0);
  assert.ok(inclinacaoDoFichario(100, 400) < 0, "arrastar para baixo inclina o alto para a frente (rx negativo)");
});

test("o pan dos sons segue a posição e fica sempre sutil (±0,35)", () => {
  assert.equal(panDaPosicao(0.5), 0);
  assert.ok(panDaPosicao(0) <= -0.34 && panDaPosicao(0) >= -0.35);
  assert.ok(panDaPosicao(1) >= 0.34 && panDaPosicao(1) <= 0.35);
  assert.equal(panDaPosicao(9), 0.35);
  assert.equal(panDaPosicao(Number.NaN), 0);
});

test("a carta inteira cabe: o zoom nunca passa do quadro livre e mantém a proporção", () => {
  assert.equal(zoomQueCabe(300, 420, 600, 600), 600 / 420, "o lado que sobra menos manda (altura)");
  assert.equal(zoomQueCabe(300, 420, 450, 900), 1.5, "a largura manda");
  assert.equal(zoomQueCabe(300, 420, 280, 400), 1, "nunca menos que o ajuste");
  assert.equal(zoomQueCabe(0, 420, 600, 600), 1);
  assert.equal(zoomQueCabe(300, 420, Number.NaN, 600), 1);
});

test("a carta inteira cabe com o que a arte põe para fora: as orelhas pedem lugar em cima e a carta desce", () => {
  const orelhas = { t: 0.12, b: 0, l: 0, r: 0 };
  assert.deepEqual(caixaComTransbordo(400, 560, orelhas), { w: 400, h: 560 * 1.12 });
  assert.ok(Math.abs(zoomQueCabe(400, 560, 1000, 800, orelhas) - 800 / (560 * 1.12)) < 1e-9, "a altura com as orelhas manda");
  assert.ok(zoomQueCabe(400, 560, 1000, 800, orelhas) < zoomQueCabe(400, 560, 1000, 800), "com orelhas o zoom é menor que sem");
  assert.equal(zoomQueCabe(400, 560, 1000, 600, orelhas), 1, "se nem as orelhas cabem, fica o ajuste");
  const d = deslocamentoDoTransbordo(400, 560, 1.5, orelhas);
  assert.equal(d.x, 0);
  assert.ok(Math.abs(d.y - 1.5 * 560 * 0.12 / 2) < 1e-9, "a carta desce metade do que as orelhas sobem, no zoom");
  assert.deepEqual(deslocamentoDoTransbordo(400, 560, 2), { x: 0, y: 0 }, "sem transbordo não anda");
});

test("o botão de sair no canto: a carta só passa dele se sobra espaço de um dos lados", () => {
  assert.equal(zoomSemCobrirCanto(400, 560, 1100, 780, 56), Math.max((550 - 56) / 200, (390 - 56) / 280), "tela larga: a largura sobra, então vale o maior dos dois limites");
  assert.ok(zoomSemCobrirCanto(400, 560, 1100, 780, 56) > 2, "numa tela larga nunca é o limite do zoom");
  const quase = zoomSemCobrirCanto(500, 700, 600, 840, 56); // a janela é quase 5:7: a carta encosta nos quatro lados
  assert.ok(quase < 1.1, "janela 5:7: o canto não deixa passar muito do ajuste: " + quase);
  assert.equal(zoomSemCobrirCanto(0, 560, 1100, 780, 56), 1);
  assert.equal(zoomSemCobrirCanto(400, 560, 1100, 780, 1000), 1, "nunca menos que o ajuste");
});

test("a pinça tem histerese: só troca de lado depois de abrir ou fechar de verdade", () => {
  assert.equal(pincaQuerCheia(1, false), false);
  assert.equal(pincaQuerCheia(1 + (PINCA_ABRE - 1) / 2, false), false, "uma tremida para fora não amplia");
  assert.equal(pincaQuerCheia(PINCA_ABRE, false), true, "abrir o bastante amplia");
  assert.equal(pincaQuerCheia(1, true), true, "ampliada, os dedos parados ficam ampliados");
  assert.equal(pincaQuerCheia(1 - (1 - PINCA_FECHA) / 2, true), true, "uma tremida para dentro não sai");
  assert.equal(pincaQuerCheia(PINCA_FECHA - 0.01, true), false, "fechar o bastante volta ao ajuste");
  // a tremida de ±8% em volta do ponto de partida nunca troca, de nenhum dos dois lados
  for (const cheia of [false, true]) for (const r of [0.92, 0.96, 1, 1.04, 1.08]) assert.equal(pincaQuerCheia(r, cheia), cheia, `r=${r} cheia=${cheia}`);
  assert.equal(pincaQuerCheia(Number.NaN, true), true);
  assert.equal(pincaQuerCheia(0, false), false);
});

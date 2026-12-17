import assert from "node:assert/strict";
import test from "node:test";
import { ALTURA, CAMINHO, COMPRIMENTO, LARGURA, LIMIAR, aberturasEm, assentou, passoDaMola, pontoDoTrilho, recorteDaMeia } from "../src/fichario-ziper";

const dist = (a: { x: number; y: number }, b: { x: number; y: number }): number => Math.hypot(a.x - b.x, a.y - b.y);

test("o trilho do zíper começa junto da lombada, em cima, e termina junto dela, embaixo, pela superfície das três bordas", () => {
  const ini = pontoDoTrilho(0), fim = pontoDoTrilho(COMPRIMENTO);
  assert.ok(ini.x < LARGURA * 0.15 && ini.y === 0 && ini.angulo === 0, JSON.stringify(ini));
  assert.ok(fim.x < LARGURA * 0.15 && fim.y === ALTURA && fim.angulo === 180, JSON.stringify(fim));
  assert.ok(CAMINHO.startsWith("M60 0 H696"), CAMINHO);
  assert.ok(pontoDoTrilho(300).y === 0 && pontoDoTrilho(COMPRIMENTO / 2).x === LARGURA && pontoDoTrilho(COMPRIMENTO - 300).y === ALTURA);
});

test("o trilho é contínuo: o ponto anda no máximo o que o parâmetro anda, sem salto nas quinas, e o ângulo só cresce", () => {
  let antes = pontoDoTrilho(0), ang = 0;
  for (let s = 1; s <= COMPRIMENTO; s += 1) {
    const p = pontoDoTrilho(s);
    assert.ok(dist(antes, p) <= 1.01, `salto em ${s}: ${dist(antes, p)}`);
    assert.ok(p.angulo >= ang - 1e-9, `o ângulo voltou em ${s}`);
    ang = p.angulo; antes = p;
  }
  assert.equal(pontoDoTrilho(-5).x, pontoDoTrilho(0).x, "antes do começo fica no começo");
  assert.equal(pontoDoTrilho(COMPRIMENTO + 50).x, pontoDoTrilho(COMPRIMENTO).x, "depois do fim fica no fim");
});

test("a faixa se abre atrás do puxador, na ordem em cima, lateral, embaixo, sem voltar atrás", () => {
  assert.deepEqual(aberturasEm(0), { topo: 0, lado: 0, base: 0 });
  assert.deepEqual(aberturasEm(COMPRIMENTO), { topo: 1, lado: 1, base: 1 });
  let a = aberturasEm(0);
  for (let s = 1; s <= COMPRIMENTO; s += 1) {
    const b = aberturasEm(s);
    assert.ok(b.topo >= a.topo - 1e-9 && b.lado >= a.lado - 1e-9 && b.base >= a.base - 1e-9, `voltou em ${s}`);
    assert.ok(b.lado === 0 || b.topo > 0.95, `a lateral só abre com o topo quase todo aberto (s=${s})`);
    assert.ok(b.base === 0 || b.lado > 0.95, `a base só abre com a lateral quase toda aberta (s=${s})`);
    a = b;
  }
  const meio = aberturasEm(COMPRIMENTO / 2);
  assert.ok(meio.topo === 1 && meio.lado > 0.4 && meio.lado < 0.6 && meio.base === 0, JSON.stringify(meio));
});

test("o recorte da meia faixa: borda fechada sem recorte, aberta recolhida junto da capa, e cada face põe os eixos do seu jeito", () => {
  assert.equal(recorteDaMeia("topo", "frente", 0), "");
  const meio = recorteDaMeia("topo", "frente", 0.5);
  assert.ok(meio.startsWith("polygon(") && meio.includes("50.00% 0.00%"), meio); // a ponta do V no meio do trilho, junto dos dentes (em cima, na meia da frente do topo)
  // aberta por inteiro: só a tira junto da capa (frente embaixo no topo, em cima na base; esquerda na lateral)
  assert.equal(recorteDaMeia("topo", "frente", 1), "polygon(0.00% 100.00%, 100.00% 100.00%, 100.00% 82.00%, 0.00% 82.00%)");
  assert.equal(recorteDaMeia("topo", "tras", 1), "polygon(0.00% 0.00%, 100.00% 0.00%, 100.00% 18.00%, 0.00% 18.00%)");
  assert.equal(recorteDaMeia("base", "frente", 1), "polygon(100.00% 0.00%, 0.00% 0.00%, 0.00% 18.00%, 100.00% 18.00%)");
  assert.equal(recorteDaMeia("lado", "frente", 1), "polygon(0.00% 0.00%, 0.00% 100.00%, 18.00% 100.00%, 18.00% 0.00%)");
  assert.equal(recorteDaMeia("lado", "tras", 1), "polygon(100.00% 0.00%, 100.00% 100.00%, 82.00% 100.00%, 82.00% 0.00%)");
  // no meio o recorte tem 6 pontos (o V), e a ponta do V fica no puxador
  assert.equal(meio.split(",").length, 6);
});

test("a mola do puxador segue o alvo com um pouco de atraso, sem passar muito, e assenta", () => {
  let s = 0, v = 0, maior = 0, passos = 0;
  for (; passos < 600 && !assentou(s, v, 80); passos++) { const n = passoDaMola(s, v, 80, 1 / 60); s = n.s; v = n.v; maior = Math.max(maior, s); }
  assert.ok(passos > 5 && passos < 120, `assentou em ${passos} quadros`);
  assert.ok(maior < 80 * 1.2, `passou ${maior}`);
  assert.ok(LIMIAR > 40 && LIMIAR < 200, "o limiar é curto");
  // quadro longo (aba escondida) não explode: o passo é limitado
  const n = passoDaMola(0, 0, 80, 5);
  assert.ok(Number.isFinite(n.s) && Math.abs(n.s) < 200);
});

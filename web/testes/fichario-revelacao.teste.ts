import assert from "node:assert/strict";
import test from "node:test";
import { acabou, aoFechar, assentar, copiasDepoisDe, deCostas, idsDoVirarTodas, iniciarSessao, lugarDoBolso, montarFila, nomeDoSelo, ordenarFila, podeVirarTodas, proximaDeCostas, proximoBolsoLivre, reabrirSessao, textoDoSelo, virar, type CartaNova } from "../src/fichario-revelacao-modelo";
import { bolsosDoFichario, folhasDaVista } from "../src/fichario-modelo";
import type { InsigniaDoPerfil } from "../src/contrato";

const ins = (id: string): InsigniaDoPerfil => ({ id, nome: id, raridade: "comum", arte: null, nivel: 1, moldura: null });
const ids = (n: number): string[] => Array.from({ length: n }, (_, k) => `a${k}`);

test("o próximo bolso livre coincide com o bolso que bolsosDoFichario/folhasDaVista desenham", () => {
  for (const folhas of [1, 2] as const) {
    for (const antes of [0, 1, 8, 9, 10, 17, 18, 19, 40]) {
      const lista = bolsosDoFichario([...ids(antes), "nova"].map(ins), []);
      const l = proximoBolsoLivre(antes, folhas);
      const f = folhasDaVista(lista, l.vista, folhas);
      assert.equal(f[l.folha]![l.posicao]!.id, "nova", `antes=${antes} folhas=${folhas}`);
    }
  }
  assert.deepEqual(lugarDoBolso(9, 1), { indice: 9, vista: 1, folha: 0, posicao: 0 });
  assert.deepEqual(lugarDoBolso(9, 2), { indice: 9, vista: 0, folha: 1, posicao: 0 });
  assert.deepEqual(lugarDoBolso(18, 2), { indice: 18, vista: 1, folha: 0, posicao: 0 });
  assert.deepEqual(lugarDoBolso(-3, 1), { indice: 0, vista: 0, folha: 0, posicao: 0 });
});

test("a fila vai da mais comum para a melhor, e a de nível vem antes da do sorteio na mesma raridade", () => {
  const novas: CartaNova[] = [
    { id: "ultra", raridade: "ultrarara" },
    { id: "sorteio-comum", raridade: "comum", origem: "sorteio" },
    { id: "rara", raridade: "rara", origem: "nivel" },
    { id: "nivel-comum", raridade: "comum", origem: "nivel" },
    { id: "inc", raridade: "incomum" },
    { id: "sem-origem-comum", raridade: "comum" },
  ];
  const copia = JSON.stringify(novas);
  assert.deepEqual(ordenarFila(novas).map((c) => c.id), ["nivel-comum", "sorteio-comum", "sem-origem-comum", "inc", "rara", "ultra"]);
  assert.equal(JSON.stringify(novas), copia, "não muda a entrada");
});

test("cada carta nova assenta no bolso seguinte; a repetida usa o bolso que já existe e não gasta um novo", () => {
  const fila = montarFila([{ id: "n1", raridade: "comum", origem: "nivel" }, { id: "a2", raridade: "rara" }, { id: "n3", raridade: "ultrarara" }], ids(9), 1);
  assert.deepEqual(fila.map((p) => [p.id, p.repetida, p.lugar.vista, p.lugar.posicao]), [["n1", false, 1, 0], ["a2", true, 0, 2], ["n3", false, 1, 1]]);
  const dupla = montarFila([{ id: "x", raridade: "comum" }, { id: "x", raridade: "rara" }], [], 2);
  assert.deepEqual(dupla.map((p) => [p.repetida, p.lugar.indice]), [[false, 0], [true, 0]], "a segunda do mesmo id na fila é repetida");
  assert.equal(copiasDepoisDe(1, 1), 2);
  assert.equal(copiasDepoisDe(0, 0), 1);
});

test("o Virar todas só existe com 3 ou mais de costas", () => {
  assert.deepEqual([0, 1, 2, 3, 7].map(podeVirarTodas), [false, false, false, true, true]);
  const f = (n: number) => iniciarSessao(montarFila(Array.from({ length: n }, (_, k) => ({ id: `n${k}`, raridade: "comum" as const })), [], 1));
  assert.deepEqual(idsDoVirarTodas(f(2)), []);
  assert.deepEqual(idsDoVirarTodas(f(3)), ["n0", "n1", "n2"]);
  assert.deepEqual(idsDoVirarTodas(virar(f(4), "n0")), ["n1", "n2", "n3"]);
  assert.deepEqual(idsDoVirarTodas(virar(virar(f(4), "n0"), "n1")), [], "restando 2, o botão some");
});

test("o estado: começa de costas, vira uma vez, e a fila anda para a próxima de costas", () => {
  let s = iniciarSessao(montarFila([{ id: "a", raridade: "comum" }, { id: "b", raridade: "rara" }], [], 1));
  assert.equal(s.estados.a, "deCostas");
  assert.equal(proximaDeCostas(s)?.id, "a");
  s = assentar(s, "a");
  assert.deepEqual(s.entrou, ["a"]);
  const v = virar(s, "a");
  assert.equal(v.estados.a, "virada");
  assert.equal(virar(v, "a"), v, "virar de novo não muda");
  assert.equal(virar(s, "fora"), s);
  assert.equal(proximaDeCostas(v, "a")?.id, "b");
  assert.equal(proximaDeCostas(virar(v, "b"), "a"), null);
  assert.ok(!acabou(v) && acabou(virar(v, "b")));
});

test("fechar no meio: as que faltam seguem de costas e reabrem sem repetir a entrada animada", () => {
  let s = iniciarSessao(montarFila([{ id: "a", raridade: "comum" }, { id: "b", raridade: "incomum" }, { id: "c", raridade: "rara" }], [], 1));
  s = virar(assentar(assentar(s, "a"), "b"), "a");
  const { restantes, semEntradaAnimada } = aoFechar(s);
  assert.deepEqual(restantes.map((p) => p.id), ["b", "c"]);
  assert.equal(semEntradaAnimada, true);
  const r = reabrirSessao(restantes);
  assert.deepEqual(deCostas(r).map((p) => p.id), ["b", "c"]);
  assert.deepEqual(r.entrou, ["b", "c"], "já contam como entradas: aparecem de costas no bolso");
  assert.equal(assentar(r, "b"), r);
  assert.equal(r.estados.b, "deCostas");
});

test("o selo: nada, 1 a 9, 9+ e o nome para o leitor de tela", () => {
  assert.deepEqual([0, -2, NaN].map(textoDoSelo), [null, null, null]);
  assert.deepEqual([1, 5, 9, 10, 99].map(textoDoSelo), ["1", "5", "9", "9+", "9+"]);
  assert.equal(nomeDoSelo(0), "Insígnias");
  assert.equal(nomeDoSelo(1), "Insígnias, 1 nova");
  assert.equal(nomeDoSelo(12), "Insígnias, 12 novas");
});

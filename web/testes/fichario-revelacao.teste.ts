import assert from "node:assert/strict";
import test from "node:test";
import { acabou, anuncioDaVirada, assentar, copiasDepoisDe, deCostas, iniciarSessao, insigniaDaNova, itemDaRevelacao, listaComRevelacao, papelNaTela, retomarSessao, revelacaoAbreSozinha, revelacaoEhLeve, revelacaoPodeSoar, temposDaCarta, TEMPOS_DA_REVELACAO, lugarDoBolso, montarFila, nomeDoSelo, ordenarFila, proximaDeCostas, proximoBolsoLivre, textoDoSelo, virar, type CartaNova } from "../src/fichario-revelacao-modelo";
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

test("fechar no meio: as que faltam seguem de costas; a virada que ainda voa espera o bolso vazio e só assenta no fim do voo", () => {
  let s = iniciarSessao(montarFila([{ id: "a", raridade: "comum" }, { id: "b", raridade: "incomum" }, { id: "c", raridade: "rara" }], [], 1));
  s = virar(s, "a");
  assert.deepEqual(deCostas(s).map((p) => p.id), ["b", "c"], "as que faltam seguem novas");
  assert.equal(papelNaTela(s, "a"), "reservado", "virada e no ar: o bolso espera vazio");
  assert.equal(papelNaTela(s, "b"), "costas", "de costas: o verso que reabre a revelação");
  s = assentar(s, "a");
  assert.equal(papelNaTela(s, "a"), null, "assentou: é um bolso comum");
  assert.equal(assentar(s, "a"), s, "assentar duas vezes não muda");
  assert.equal(papelNaTela(s, "zzz"), null);
});

test("o selo: nada, 1 a 9, 9+ e o nome para o leitor de tela", () => {
  assert.deepEqual([0, -2, NaN].map(textoDoSelo), [null, null, null]);
  assert.deepEqual([1, 5, 9, 10, 99].map(textoDoSelo), ["1", "5", "9", "9+", "9+"]);
  assert.equal(nomeDoSelo(0), "Insígnias");
  assert.equal(nomeDoSelo(1), "Insígnias, 1 nova");
  assert.equal(nomeDoSelo(12), "Insígnias, 12 novas");
});

test("a ponte descreve a nova: insigniaDaNova só devolve carta com nome e raridade conhecidos", () => {
  const i = insigniaDaNova({ id: "x", origem: "nivel", nome: "Nuvem", raridade: "rara", arte: "data:a", nivel: 3, carta: { camadas: ["a.png"], solo: false } });
  assert.equal(i?.nome, "Nuvem");
  assert.equal(i?.raridade, "rara");
  assert.deepEqual(i?.carta, { camadas: ["a.png"], solo: false });
  assert.equal(insigniaDaNova({ id: "x", origem: "nivel" }), null, "app antigo: sem nome nem raridade");
  assert.equal(insigniaDaNova({ id: "x", origem: "nivel", nome: "N", raridade: "lendaria" as never }), null, "raridade fora da lista");
});

test("a lista da revelação põe as novas de bolso próprio no fim, na ordem da fila, e não mexe na repetida", () => {
  const base = ["a", "b", "rep"].map(ins);
  const detalhes = new Map([["n1", ins("n1")], ["n2", ins("n2")]]);
  const fila = montarFila([{ id: "n2", raridade: "rara" }, { id: "rep", raridade: "comum" }, { id: "n1", raridade: "comum", origem: "nivel" }], base.map((i) => i.id), 1);
  const s = iniciarSessao(fila);
  assert.deepEqual(listaComRevelacao(base, s, detalhes).map((i) => i.id), ["a", "b", "rep", "n1", "n2"]);
  assert.deepEqual(listaComRevelacao(base, null, detalhes).map((i) => i.id), ["a", "b", "rep"]);
  // depois de o app listar a que virou, ela não duplica nem muda de lugar
  assert.deepEqual(listaComRevelacao([...base, ins("n2"), ins("n1")], s, detalhes).map((i) => i.id), ["a", "b", "rep", "n1", "n2"]);
});

test("ler de novo no meio: o que já assentou não volta a ser reservado", () => {
  const fila = montarFila([{ id: "n1", raridade: "comum" }, { id: "n2", raridade: "rara" }], ids(9), 1);
  const s = retomarSessao(fila, new Set(["n1"]));
  assert.deepEqual(s.entrou, ["n1"]);
  assert.equal(papelNaTela(s, "n2"), "costas");
  assert.equal(proximaDeCostas(virar(s, "n1"))?.id, "n2");
});

test("o item da revelação: o do app quando tem manifesto; senão a frente simples com a arte; sem arte, só o nome", () => {
  const i: InsigniaDoPerfil = { ...ins("x"), nome: "Nuvem", raridade: "rara", arte: "data:image/png;base64,AAAA" };
  const com = itemDaRevelacao({ id: "x", origem: "nivel", revelacao: { frase: "Oi", base: "/insignia/x/", manifest: { id: "x" } } }, i);
  assert.deepEqual([com.frase, com.base, com.manifest], ["Oi", "/insignia/x/", { id: "x" }]);
  const simples = itemDaRevelacao({ id: "x", origem: "sorteio" }, i);
  assert.equal(simples.base, "");
  assert.deepEqual((simples.manifest as { camadas: { arquivo: string }[] }).camadas.map((c) => c.arquivo), ["data:image/png;base64,AAAA"]);
  assert.equal(itemDaRevelacao({ id: "x", origem: "sorteio" }, { ...i, arte: null }).manifest, null);
  assert.equal(itemDaRevelacao({ id: "x", origem: "sorteio" }, { ...i, arte: "/insignia/x/a.png" }).manifest, null, "só arte data: vira frente simples");
});

test("os tempos do voo ficam num lugar só: a repetida voa em ~60% e o voo é curto", () => {
  const t = temposDaCarta(false), r = temposDaCarta(true);
  assert.ok(t.voo >= 400 && t.voo <= 650, "o voo não é lento");
  assert.ok(r.voo < t.voo && r.voo >= t.voo * 0.5);
  assert.equal(t.fusao, TEMPOS_DA_REVELACAO.fusao);
  assert.equal(anuncioDaVirada("Nuvem", "unica"), "Nova insígnia: Nuvem, única");
});

test("na própria live a revelação não abre sozinha e não soa; o clique no verso ainda a abre", () => {
  assert.equal(revelacaoAbreSozinha(false, false), true, "fora da live abre sozinha");
  assert.equal(revelacaoAbreSozinha(true, false), false, "transmitindo: só pelo clique");
  assert.equal(revelacaoAbreSozinha(false, true), false, "assistindo ou em tela cheia (foco): só pelo clique");
  assert.equal(revelacaoPodeSoar(true, false), true);
  assert.equal(revelacaoPodeSoar(true, true), false, "transmitindo: sem música na transmissão");
  assert.equal(revelacaoPodeSoar(false, false), false, "som calado pelo app ou pelo botão");
});

test("a revelação é leve se a pessoa escolheu o leve ou se está transmitindo", () => {
  assert.equal(revelacaoEhLeve(false, false), false);
  assert.equal(revelacaoEhLeve(true, false), true, "escolha da pessoa");
  assert.equal(revelacaoEhLeve(false, true), true, "na própria live");
  assert.equal(revelacaoEhLeve(true, true), true);
});

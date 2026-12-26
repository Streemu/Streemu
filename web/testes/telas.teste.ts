// A troca de telas da casca (web/src/telas/troca.ts): o que se mantém montado e o que se desmonta. Sem navegador. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import type { ContextoDaTela, TelaWeb } from "../src/telas/tipos";
import { criarTrocaDeTelas, instanciaSegura, type TelaMontada } from "../src/telas/troca";

function tela(nome: string, politica: "manter" | "desmontar", passos: string[]): TelaMontada {
  const elemento = { hidden: true } as unknown as HTMLElement;
  return {
    nome, politica,
    instancia: {
      elemento,
      abrir: (id) => { passos.push(`${nome}:abrir${id === undefined ? "" : ` ${id}`}`); },
      sair: () => { passos.push(`${nome}:sair`); },
      desmontar: () => { passos.push(`${nome}:desmontar`); },
    },
  };
}

function montar() {
  const passos: string[] = [];
  const telas = [tela("manter", "manter", passos), tela("pesada", "desmontar", passos)];
  const troca = criarTrocaDeTelas(telas);
  const aVista = (): string[] => telas.filter((t) => !t.instancia.elemento.hidden).map((t) => t.nome);
  const tirar = (): string[] => passos.splice(0, passos.length);
  return { troca, aVista, tirar };
}

test("manter não é desmontada; desmontar é solta a cada saída", async () => {
  const { troca, aVista, tirar } = montar();
  assert.equal(await troca.abrir("pesada", "c-1"), true);
  assert.deepEqual(tirar(), ["pesada:abrir c-1"]);
  assert.deepEqual(aVista(), ["pesada"]);
  await troca.abrir("pesada", "c-2"); // outro id na mesma tela: não desmonta
  assert.deepEqual(tirar(), ["pesada:abrir c-2"]);
  await troca.abrir("manter");
  assert.deepEqual(tirar(), ["pesada:sair", "pesada:desmontar", "manter:abrir"]);
  assert.deepEqual(aVista(), ["manter"]);
});

test("nome desconhecido não muda nada", async () => {
  const { troca, aVista, tirar } = montar();
  await troca.abrir("manter");
  tirar();
  assert.equal(await troca.abrir("teste"), false);
  assert.deepEqual(tirar(), []);
  assert.deepEqual(aVista(), ["manter"]);
});

test("saiuDeVista solta sem esconder; esconder também esconde", async () => {
  const { troca, aVista, tirar } = montar();
  await troca.abrir("manter");
  tirar();
  troca.saiuDeVista();
  assert.deepEqual(tirar(), ["manter:sair", "pesada:desmontar"]);
  assert.deepEqual(aVista(), ["manter"]);
  troca.esconder();
  assert.deepEqual(aVista(), []);
});

test("trocar ou sair de vista avisa para cancelar as perguntas; reabrir a mesma tela não", async () => {
  const passos: string[] = [];
  let deixou = 0;
  const troca = criarTrocaDeTelas([tela("a", "manter", passos), tela("b", "manter", passos)], { aoDeixar: () => { deixou++; } });
  await troca.abrir("a");
  await troca.abrir("a");
  assert.equal(deixou, 0);
  await troca.abrir("b");
  assert.equal(deixou, 1);
  troca.saiuDeVista();
  assert.equal(deixou, 2);
});

test("tela com defeito mostra a falha no próprio lugar, não derruba as outras e é montada de novo", async () => {
  interface No { hidden: boolean; replaceWith(novo: No): void; readonly nome: string }
  const trocas: string[] = [];
  const no = (nome: string): No => ({ nome, hidden: true, replaceWith(novo) { trocas.push(`${nome}>${novo.nome}`); } });
  const como = (x: No): HTMLElement => x as unknown as HTMLElement;
  const falhas: string[] = [];
  const falhou = (elemento: HTMLElement, e: unknown): void => { falhas.push(`${(elemento as unknown as No).nome}: ${(e as Error).message}`); };
  let criacoes = 0, aberturas = 0;
  const ruim: TelaWeb = {
    nome: "ruim", politica: "manter",
    criar() {
      const n = ++criacoes;
      if (n === 1) throw new Error("criar");
      return { elemento: como(no(`e${n}`)), abrir: async () => { if (++aberturas === 1) throw new Error("abrir"); } };
    },
  };
  const ctx = {} as ContextoDaTela;
  const passos: string[] = [];
  const segura = instanciaSegura(ruim, ctx, () => como(no("reserva")), falhou);
  const troca = criarTrocaDeTelas([tela("boa", "manter", passos), { nome: "ruim", politica: "manter", instancia: segura }]);
  assert.deepEqual(falhas, ["reserva: criar"]);
  await troca.abrir("boa");
  assert.equal(await troca.abrir("ruim"), true); // cria (agora dá) e a abertura lança
  assert.deepEqual(falhas, ["reserva: criar", "e2: abrir"]);
  assert.equal(segura.elemento.hidden, false);
  await troca.abrir("boa");
  await troca.abrir("ruim"); // monta do zero
  assert.equal(criacoes, 3);
  assert.equal(aberturas, 2);
  assert.deepEqual(trocas, ["reserva>e2", "e2>e3"]);
  assert.equal(segura.elemento.hidden, false);
  assert.equal(falhas.length, 2);
});

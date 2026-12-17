// Testes dos gestos novos do fichário, sem navegador: o estado das dicas ("já vista"), a ordem por cena, mouse x toque, o limiar clique x arrasto, a zona de borda do livro aberto e o giro do aberto.
// A tela com DOM (dica aparecendo e sumindo, giro de verdade, voo da carta) é conferida por `conferir-fichario.mjs` e `conferir-enfase.mjs`. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import {
  CHAVE_DICAS, dicasPendentes, giroDoAberto, GIRO_ABERTO_X, GIRO_ABERTO_Y, gravarVistas, lerVistas, LIMIAR_DO_ARRASTO, naBordaDoLivro, TODAS_AS_DICAS, varianteDoPonteiro, viraArrasto, type DicaId,
} from "../src/fichario-gestos-modelo";

const memoria = (inicial?: string): Pick<Storage, "getItem" | "setItem"> & { valor: string | null } => {
  const m = { valor: inicial ?? null, getItem: () => m.valor, setItem: (_k: string, v: string) => { m.valor = v; } };
  return m;
};

test("sem nada gravado nenhuma dica foi vista e as da cena vêm na ordem", () => {
  assert.equal(lerVistas(memoria()).size, 0);
  assert.deepEqual(dicasPendentes("fechado", new Set(), "mouse"), ["fechado-girar", "fechado-zoom", "fechado-abrir"]);
  assert.deepEqual(dicasPendentes("enfase", new Set(), "mouse"), ["enfase-inclinar", "enfase-virar", "enfase-lupa", "enfase-guardar"]);
});

test("a dica vista não volta: grava, lê de novo e a cena pula a vista", () => {
  const m = memoria();
  gravarVistas(m, new Set<DicaId>(["fechado-girar", "aberto-tirar"]));
  const lidas = lerVistas(m);
  assert.ok(lidas.has("fechado-girar") && lidas.has("aberto-tirar") && lidas.size === 2);
  assert.deepEqual(dicasPendentes("fechado", lidas, "mouse"), ["fechado-zoom", "fechado-abrir"]);
  assert.deepEqual(dicasPendentes("aberto", lidas, "mouse"), ["aberto-girar"]);
  assert.deepEqual(dicasPendentes("aberto", new Set(TODAS_AS_DICAS), "mouse"), []);
  assert.equal(CHAVE_DICAS, "streemu.dicasFichario");
});

test("armazém bloqueado, conteúdo inválido e ids desconhecidos nunca quebram (só voltam a mostrar)", () => {
  assert.equal(lerVistas(null).size, 0);
  assert.equal(lerVistas(memoria("{invalido")).size, 0);
  assert.equal(lerVistas(memoria('{"a":1}')).size, 0);
  assert.deepEqual([...lerVistas(memoria('["fechado-girar","nao-existe",3]'))], ["fechado-girar"]);
  gravarVistas({ setItem: () => { throw new Error("bloqueado"); } }, new Set()); // não lança
  gravarVistas(null, new Set()); // nem sem armazém
});

test("no toque o que só o mouse faz não aparece (o dedo vira a página)", () => {
  assert.deepEqual(dicasPendentes("aberto", new Set(), "toque"), ["aberto-tirar"]);
  assert.deepEqual(dicasPendentes("aberto", new Set(), "mouse"), ["aberto-tirar", "aberto-girar"]);
});

test("mouse ou toque: o último ponteiro manda; antes dele, o aparelho", () => {
  assert.equal(varianteDoPonteiro(null, false), "mouse");
  assert.equal(varianteDoPonteiro(null, true), "toque");
  assert.equal(varianteDoPonteiro("touch", false), "toque");
  assert.equal(varianteDoPonteiro("mouse", true), "mouse");
  assert.equal(varianteDoPonteiro("pen", true), "mouse");
});

test("o limiar separa clique de arrasto", () => {
  assert.equal(LIMIAR_DO_ARRASTO, 6);
  assert.equal(viraArrasto(0, 0), false);
  assert.equal(viraArrasto(3, 4), false); // 5 px
  assert.equal(viraArrasto(6, 0), true);
  assert.equal(viraArrasto(-4, -5), true);
  assert.equal(viraArrasto(Number.NaN, 20), false);
});

test("a zona de borda do livro aberto: o couro em volta e o halo por fora, nunca o miolo", () => {
  const r = { left: 100, top: 50, right: 700, bottom: 650 };
  assert.equal(naBordaDoLivro(400, 350, r), false); // o meio é das cartas
  assert.equal(naBordaDoLivro(120, 350, r), false); // 20 px por dentro: já é folha
  assert.equal(naBordaDoLivro(108, 350, r), true); // o couro
  assert.equal(naBordaDoLivro(400, 56, r), true);
  assert.equal(naBordaDoLivro(92, 350, r), true); // o halo por fora
  assert.equal(naBordaDoLivro(70, 350, r), false); // longe demais
  assert.equal(naBordaDoLivro(400, 672, r), false);
  assert.equal(naBordaDoLivro(Number.NaN, 350, r), false);
  assert.equal(naBordaDoLivro(100, 100, { left: 5, top: 5, right: 5, bottom: 5 }), false);
});

test("o giro do aberto: passa de 90 graus em Y (mostra a capa por fora), amortece e nunca passa do teto", () => {
  assert.deepEqual(giroDoAberto(0, 0, 800, 600), { rx: 0, ry: 0 });
  const g = giroDoAberto(520, 0, 800, 600);
  assert.ok(g.ry > 90 && g.ry < GIRO_ABERTO_Y, String(g.ry));
  assert.ok(giroDoAberto(5000, 5000, 800, 600).ry <= GIRO_ABERTO_Y);
  assert.ok(Math.abs(giroDoAberto(0, -5000, 800, 600).rx) <= GIRO_ABERTO_X + 1e-9);
  assert.ok(giroDoAberto(-300, 0, 800, 600).ry < 0);
  assert.ok(giroDoAberto(0, 200, 800, 600).rx < 0); // arrastar para baixo inclina o alto para a frente
  assert.deepEqual(giroDoAberto(10, 10, 0, 0), { rx: 0, ry: 0 });
});

test("o livro aberto em 3D: tamanhos proporcionais, ampliação da placa e leve sem espessura", async () => {
  const { fundoDaPilha, medidasDoLivro3d, PERSPECTIVA_DO_ABERTO } = await import("../src/fichario-livro3d");
  const m = medidasDoLivro3d(500, false);
  assert.ok(m.pilha >= 10 && m.pilha <= 30 && m.capa >= 4 && m.capa <= 11, JSON.stringify(m));
  assert.ok(m.pilha > m.capa, "o bloco de folhas é mais grosso que uma capa");
  // a placa recuada de `pilha` px, vista com a perspectiva do livro, volta ao tamanho do livro parado
  assert.ok(Math.abs(m.escala * PERSPECTIVA_DO_ABERTO / (PERSPECTIVA_DO_ABERTO + m.pilha) - 1) < 1e-12);
  assert.ok(medidasDoLivro3d(300, false).pilha < m.pilha, "folha menor, bloco mais fino");
  assert.equal(medidasDoLivro3d(5000, false).pilha, 30, "teto");
  assert.equal(medidasDoLivro3d(Number.NaN, false).pilha, medidasDoLivro3d(400, false).pilha, "medida inválida cai no padrão");
  const leve = medidasDoLivro3d(500, true);
  assert.ok(leve.pilha <= 2 && leve.capa <= 2, "o modo leve só tem as capas finas");
  // as paredes do bloco usam o mesmo fundo (as linhas das folhas na mesma profundidade): a lista de folhas é fixa
  assert.equal(fundoDaPilha("to bottom", m.folhas), fundoDaPilha("to bottom", m.folhas));
  assert.ok(fundoDaPilha("to bottom", m.folhas) !== fundoDaPilha("to right", m.folhas));
});

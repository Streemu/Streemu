// Testes do XP e do nível da própria conta (barra do cabeçalho e cartão "Seu nível"): textos curtos, largura da barra e plano da animação, sem navegador.
// O desenho com DOM é conferido no navegador (`?tela=casca`). Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import type { XpDaConta } from "../src/contrato";
import { DURACAO_DO_XP, dicaCompletaDoXp, dicaDaPilula, dicaDoXp, faltamXp, percentualDoXp, planoDoXp, quadrosDaSubida, rotuloDaPilula, textoDoXp } from "../src/nivel-modelo";

const xp = (parte: Partial<XpDaConta> = {}): XpDaConta => ({ nivel: 7, atual: 28, proximo: 45, total: 238, fracao: 28 / 45, texto: "Nível 7 · 28/45 XP", ...parte });

test("os textos são curtos: a linha do cartão só tem 'X / Y XP'; o resto vai na dica", () => {
  assert.equal(textoDoXp(xp()), "28 / 45 XP");
  assert.equal(dicaDoXp(xp()), "Nível 7 · 28/45 XP. Faltam 17 XP");
  assert.equal(dicaCompletaDoXp(xp()), "Nível 7 · 28/45 XP. Faltam 17 XP. Total: 238 XP");
  assert.equal(rotuloDaPilula(xp()), "Nv 8: ganha insígnia");
  assert.equal(dicaDaPilula(xp()), "No nível 8: sorteio de uma insígnia (a repetida soma uma cópia)");
});

test("nunca promete zero: faltam pelo menos 1 XP (com zero o nível já teria subido)", () => {
  assert.equal(faltamXp({ atual: 44, proximo: 45 }), 1);
  assert.equal(faltamXp({ atual: 45, proximo: 45 }), 1);
  assert.equal(faltamXp({ atual: 0, proximo: 15 }), 15);
});

test("a largura da barra vem da fração do app, de 0 a menos de 100 (a barra só fecha quando o nível sobe)", () => {
  assert.equal(percentualDoXp({ fracao: 0.6222 }), 62.2);
  assert.equal(percentualDoXp({ fracao: 0 }), 0);
  assert.equal(percentualDoXp({ fracao: 1 }), 99.9);
  assert.equal(percentualDoXp({ fracao: -3 }), 0);
  assert.equal(percentualDoXp({ fracao: Number.NaN }), 0);
});

test("plano da animação: primeira leitura, XP para baixo e outro custo só mostram; XP que sobe enche; nível que sobe faz a volta", () => {
  assert.equal(planoDoXp(null, xp(), false), "direto");
  assert.equal(planoDoXp(xp(), null, false), "direto");
  assert.equal(planoDoXp(xp(), xp(), false), "nenhum");
  assert.equal(planoDoXp(xp(), xp({ atual: 40, fracao: 40 / 45 }), false), "enche");
  assert.equal(planoDoXp(xp(), xp({ atual: 10, fracao: 10 / 45 }), false), "direto");
  assert.equal(planoDoXp(xp(), xp({ proximo: 50 }), false), "direto");
  assert.equal(planoDoXp(xp(), xp({ nivel: 8, atual: 3, proximo: 50, fracao: 0.06 }), false), "sobe");
  assert.equal(planoDoXp(xp({ nivel: 8 }), xp({ nivel: 7 }), false), "direto");
});

test("com movimento reduzido nada anima: vai direto ao valor (mas 'nenhum' segue nenhum)", () => {
  assert.equal(planoDoXp(xp(), xp({ atual: 40 }), true), "direto");
  assert.equal(planoDoXp(xp(), xp({ nivel: 8, atual: 3, proximo: 50 }), true), "direto");
  assert.equal(planoDoXp(xp(), xp(), true), "nenhum");
});

test("a subida de nível é uma animação só: vai ao fim, volta a 0 de uma vez e anda até a fração nova; as durações são as da spec", () => {
  assert.deepEqual(DURACAO_DO_XP, { encher: 400, fimDoNivel: 220, depoisDoNivel: 260, brilho: 520 });
  const q = quadrosDaSubida(62.2, 6.7);
  assert.deepEqual(q.map((x) => x.largura), ["62.2%", "100%", "0%", "6.7%"]);
  assert.equal(q[0]!.offset, 0);
  assert.equal(q[3]!.offset, 1);
  assert.ok(Math.abs(q[1]!.offset - 220 / 480) < 1e-9);
  assert.ok(q[2]!.offset > q[1]!.offset && q[2]!.offset - q[1]!.offset < 0.001, "a volta a 0 é instantânea");
});

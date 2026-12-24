import test from "node:test";
import assert from "node:assert/strict";
import { ALTURA, CARTA, LARGURA, arteDoBolso, classeDoBolso, ceuDaEstelar, pontoNoAnel, pontosDoProgresso, sorteador } from "../src/enfeites-bolso.js";
import { NOMES, valorDe } from "../src/enfeites-catalogo.js";
import { CENAS, FUNDO_DO_HORIZONTE, TINTAS, planoDoNome } from "../src/enfeites-nome.js";

const doLugar = (lugar: string): string[] => Object.keys(NOMES).filter((id) => id.startsWith(`${lugar}-`)).map(valorDe);

const canal = (v: number): number => { const c = v / 255; return c <= .03928 ? c / 12.92 : ((c + .055) / 1.055) ** 2.4; };
const lum = (hex: string): number => { const n = parseInt(hex.slice(1), 16); return .2126 * canal((n >> 16) & 255) + .7152 * canal((n >> 8) & 255) + .0722 * canal(n & 255); };
const contraste = (a: string, b: string): number => { const [x, y] = [lum(a), lum(b)].sort((p, q) => q - p) as [number, number]; return (x + .05) / (y + .05); };

// os fundos do app onde há nome (tokens.css)
const FUNDOS = { escuro: ["#2A1438", "#372146", "#2A2640", "#1E1B2E", "#3E3249"], claro: ["#E5D6EF", "#DAC4E8", "#F4F3F8", "#E5E4ED", "#F0E8EF"] };
// a cor de nome "lilas" dos tokens, que os efeitos usam como texto
const LILAS = { escuro: "#B896FF", claro: "#7640D6" };

test("o texto parado dos efeitos passa em AA sobre os fundos claro e escuro", () => {
  for (const tema of ["escuro", "claro"] as const) {
    for (const fundo of FUNDOS[tema]) {
      for (const grupo of ["ouro", "aurora", "encanto"] as const) for (const cor of TINTAS[tema][grupo]) assert.ok(contraste(cor, fundo) >= 4.5, `${tema} ${grupo} ${cor} sobre ${fundo}: ${contraste(cor, fundo).toFixed(2)}`);
    }
    assert.ok(contraste(TINTAS[tema].horizonte[0], FUNDO_DO_HORIZONTE) >= 7, "horizonte na cápsula");
  }
  assert.ok(contraste(LILAS.escuro, "#2A1438") >= 4.5);
});

test("o que vem de fora só vira classe quando o catálogo conhece", () => {
  assert.deepEqual(planoDoNome(undefined), { fonte: "padrao", efeito: "nenhum", cor: null, tamanho: "lista" });
  assert.deepEqual(planoDoNome({ fonte: "conto", efeito: "ouro" }, { corClasse: "lilas", tamanho: "cartao" }), { fonte: "conto", efeito: "ouro", cor: "lilas", tamanho: "cartao" });
  assert.deepEqual(planoDoNome({ fonte: "x\" onload=", efeito: "__proto__" }, { corClasse: "vermelho" }), { fonte: "padrao", efeito: "nenhum", cor: null, tamanho: "lista" });
});

test("cada placa do catálogo tem cena; nenhuma não tem", () => {
  assert.deepEqual(Object.keys(CENAS).sort(), doLugar("placa").filter((v) => v !== "nenhuma").sort());
});

test("cada bolso do catálogo tem classe; liso e estranho não", () => {
  for (const v of doLugar("bolso")) assert.equal(classeDoBolso(v), v === "liso" ? null : `bolso-${v}`);
  assert.equal(classeDoBolso("zzz"), null);
  assert.equal(classeDoBolso(undefined), null);
});

test("os desenhos dos bolsos são data: de SVG, sempre os mesmos", () => {
  for (const v of ["bolinhas", "costurado", "glitter", "folhas", "perola", "vitral", "constelacao", "neon", "prisma", "horizonte"]) {
    const a = arteDoBolso(v).borda ?? "";
    assert.ok(a.startsWith("url(\"data:image/svg+xml,"), v);
    assert.equal(arteDoBolso(v).borda, a);
  }
  assert.deepEqual(arteDoBolso("liso"), {});
  assert.equal(ceuDaEstelar(), ceuDaEstelar());
});

test("os pontos soltos ficam no anel, nunca em cima da carta", () => {
  const r = sorteador(3);
  for (let i = 0; i < 2000; i++) {
    const p = pontoNoAnel(r, 6.5);
    const naCarta = p.x > CARTA.x && p.x < CARTA.x + CARTA.w && p.y > CARTA.y && p.y < CARTA.y + CARTA.h;
    assert.ok(!naCarta && p.x >= 0 && p.x <= LARGURA && p.y >= 0 && p.y <= ALTURA, `${p.x},${p.y}`);
  }
});

test("um ponto por passo desde o degrau anterior", () => {
  assert.deepEqual(pontosDoProgresso(5, 8, 4), { cheios: 1, total: 4, completo: false });
  assert.deepEqual(pontosDoProgresso(1, 4), { cheios: 1, total: 4, completo: false });
  assert.deepEqual(pontosDoProgresso(99, 8, 4), { cheios: 4, total: 4, completo: false });
  assert.deepEqual(pontosDoProgresso(2, 8, 4), { cheios: 0, total: 4, completo: false });
  assert.deepEqual(pontosDoProgresso(14, null), { cheios: 0, total: 0, completo: true });
  assert.equal(pontosDoProgresso(0, 40).total, 14);
});

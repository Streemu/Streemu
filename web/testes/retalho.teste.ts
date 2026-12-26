import assert from "node:assert/strict";
import test from "node:test";
import { CORES } from "../src/fichario-visual-modelo";
import { contraste, coresDoRetalho, ICONE_DO_RETALHO, retalhoNaPrimeiraTela } from "../src/retalho";

test("toda cor de capa do catálogo dá contraste 3:1 com o ícone e vira o retalho", () => {
  for (const c of CORES) {
    assert.ok(contraste(c.base, ICONE_DO_RETALHO) >= 3, c.id);
    assert.deepEqual(coresDoRetalho(c), { cor: c.base, linha: c.claro });
  }
});

test("sem capa escolhida, ou clara demais para o ícone, fica o retalho padrão", () => {
  assert.equal(coresDoRetalho(undefined), null);
  assert.equal(coresDoRetalho({ base: "#E8D9C4", claro: "#FFFFFF" }), null);
});

test("o contraste segue o WCAG", () => {
  assert.equal(Math.round(contraste("#000000", "#FFFFFF")), 21);
  assert.equal(contraste("#777777", "#777777"), 1);
});

test("o perfil é lido uma vez, na folga e fora do palco", async () => {
  let leituras = 0;
  const folgas: (() => void)[] = [];
  const abriu = retalhoNaPrimeiraTela({ perfilObter: () => { leituras++; return Promise.reject(new Error("sem app")); }, aoMudarPerfil: () => () => {} }, (fazer) => { folgas.push(fazer); });
  abriu("palco");
  assert.equal(folgas.length, 0);
  abriu("inicio");
  abriu("palco"); // abriu antes da folga: não lê
  folgas.shift()!();
  assert.equal(leituras, 0);
  abriu("grupos");
  folgas.shift()!();
  abriu("inicio");
  assert.equal(folgas.length, 0);
  assert.equal(leituras, 1);
  await Promise.resolve(); // a falha fica calada
});

test("com a conta ainda sendo lida, espera um aviso do próprio perfil, lê de novo e solta o ouvinte", async () => {
  const folgas: (() => void)[] = [], ouvintes = new Set<(quem: "eu" | "sala" | "leve") => void>();
  let leituras = 0;
  const motor = {
    perfilObter: () => { leituras++; return Promise.resolve({ comConta: true, carregando: leituras === 1, visual: null }); },
    aoMudarPerfil: (aoMudar: (quem: "eu" | "sala" | "leve") => void) => { ouvintes.add(aoMudar); return () => { ouvintes.delete(aoMudar); }; },
  } as unknown as Parameters<typeof retalhoNaPrimeiraTela>[0];
  const avisar = (quem: "eu" | "sala"): void => { for (const o of [...ouvintes]) o(quem); };
  const assentar = (): Promise<void> => new Promise((fim) => { setTimeout(fim, 0); });
  const abriu = retalhoNaPrimeiraTela(motor, (fazer) => { folgas.push(fazer); });
  abriu("inicio");
  folgas.shift()!();
  await assentar();
  avisar("sala");
  assert.equal(folgas.length, 0);
  abriu("palco");
  avisar("eu"); // com o palco aberto só anota: lê na próxima tela
  assert.equal(folgas.length, 0);
  assert.equal(ouvintes.size, 0);
  abriu("inicio");
  folgas.shift()!();
  await assentar();
  assert.equal(leituras, 2);
  assert.equal(ouvintes.size, 0);
  abriu("grupos");
  assert.equal(folgas.length, 0);
});

test("sem conta na abertura, o login é visto pelo aviso do perfil (um ouvinte por vez, nunca no palco)", async () => {
  const folgas: (() => void)[] = [], ouvintes = new Set<(quem: "eu" | "sala" | "leve") => void>();
  let leituras = 0, comConta = false;
  const motor = {
    perfilObter: () => { leituras++; return Promise.resolve({ comConta, carregando: false, visual: null }); },
    aoMudarPerfil: (aoMudar: (quem: "eu" | "sala" | "leve") => void) => { ouvintes.add(aoMudar); return () => { ouvintes.delete(aoMudar); }; },
  } as unknown as Parameters<typeof retalhoNaPrimeiraTela>[0];
  const assentar = (): Promise<void> => new Promise((fim) => { setTimeout(fim, 0); });
  const abriu = retalhoNaPrimeiraTela(motor, (fazer) => { folgas.push(fazer); });
  abriu("inicio");
  folgas.shift()!();
  await assentar();
  assert.equal(ouvintes.size, 1);
  comConta = true;
  for (const o of [...ouvintes]) o("eu");
  folgas.shift()!();
  await assentar();
  assert.equal(leituras, 2);
  assert.equal(ouvintes.size, 0);
  assert.equal(folgas.length, 0);
});

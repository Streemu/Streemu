import assert from "node:assert/strict";
import test from "node:test";
import { readFileSync } from "node:fs";
import { TODAS_AS_DICAS } from "../src/fichario-gestos-modelo";
import { DICA_DA_NOVIDADE } from "../src/fichario-botoes-modelo";
import { armazemDoGuia, CHAVE_DO_GUIA, GUIA_NAS_DICAS, EXEMPLOS, QUADROS, cartaDoGuia, exemploDeInsignia, guiaAberto, guiaFoiVisto, marcarGuiaVisto } from "../src/atelie-guia";
import { NOMES } from "../src/enfeites-catalogo";

test("o guia tem quatro quadros curtos, sem números nem palavras de fora", () => {
  assert.deepEqual(QUADROS.map((q) => [q.titulo, q.frase]), [
    ["Subiu de nível?", "Às vezes vem um embrulho com um enfeite novo."],
    ["Veio repetida?", "A sua fica mais especial."],
    ["Junte retalhos", "Eles costuram enfeites ou dão um empurrão numa insígnia."],
    ["Deixe com a sua cara", "Provar é de graça."],
  ]);
  const texto = QUADROS.map((q) => `${q.titulo} ${q.frase}`).join(" ");
  assert.ok(!/\d|%|\bcartas?\b|\balt\b|\bskin\b/i.test(texto), texto);
});

test("nenhum exemplo nem texto entrega o que é secreto", () => {
  const exemplos = [`pingente-${EXEMPLOS.embrulho}`, `pingente-${EXEMPLOS.pingente}`, ...EXEMPLOS.capas.map((v) => `capa-${v}`), ...EXEMPLOS.efeitos.map((v) => `efeito-${v}`)];
  for (const id of exemplos) assert.ok(Object.prototype.hasOwnProperty.call(NOMES, id), id);
  for (const id of exemplos) assert.ok(!id.endsWith("-horizonte"), id);
  assert.ok(!/horizonte|shiny|brilhante/i.test(JSON.stringify([QUADROS, EXEMPLOS])));
  assert.equal(cartaDoGuia({ id: "mumu-shiny", arte: "data:x", url: "data:y" }), null);
  assert.equal(cartaDoGuia(null), null);
  const comum = { id: "gato-cozy", arte: null, url: null };
  assert.equal(cartaDoGuia(comum), comum);
  const tem = [{ id: "mumu-shiny" }, { id: "gato-cozy" }, { id: "mumu-convencida" }];
  assert.equal(exemploDeInsignia(tem, "mumu-convencida")?.id, "mumu-convencida");
  assert.equal(exemploDeInsignia(tem, "mumu-shiny")?.id, "gato-cozy"); // a secreta em uso: outra da pessoa
  assert.equal(exemploDeInsignia([{ id: "mumu-shiny" }], "mumu-shiny"), null);
});

test("no app o visto do guia vai com as dicas vistas, e o ponto não volta na abertura seguinte", () => {
  const guardadas = new Set<string>(["fechado-girar"]);
  const motor = { dicasVistas: () => [...guardadas], dicasMarcar: (ids: readonly string[]) => { for (const i of ids) guardadas.add(i); } };
  assert.equal(guiaFoiVisto(armazemDoGuia(motor)), false);
  marcarGuiaVisto(armazemDoGuia(motor));
  assert.deepEqual([...guardadas], ["fechado-girar", GUIA_NAS_DICAS]);
  assert.equal(guiaFoiVisto(armazemDoGuia(motor)), true, "outra tela, a mesma lista do app");
});

// a lista do app também traz o id que apaga o selo NOVO da barra lateral (a página do fichário o manda num pedido só dele)
test("o app aceita os mesmos ids que a página manda: um id a mais aqui faria o pedido inteiro ser recusado e a dica voltaria", () => {
  const cs = readFileSync("../app/Streemu/Ui/Web/Ponte.Perfil.cs", "utf8");
  const lista = /string\[\] DicasConhecidas =\s*\[([\s\S]*?)\];/.exec(cs)![1]!.replace(/\/\/.*$/gm, "");
  assert.deepEqual([...lista.matchAll(/"([^"]+)"/g)].map((m) => m[1]).sort(), [...TODAS_AS_DICAS, GUIA_NAS_DICAS, DICA_DA_NOVIDADE].sort());
});

test("o ponto do ? some depois da primeira vez e o armazém bloqueado não quebra", () => {
  const m = new Map<string, string>();
  const armazem = { getItem: (k: string) => m.get(k) ?? null, setItem: (k: string, v: string) => void m.set(k, v) };
  assert.equal(guiaFoiVisto(armazem), false);
  marcarGuiaVisto(armazem);
  assert.equal(m.has(CHAVE_DO_GUIA), true);
  assert.equal(guiaFoiVisto(armazem), true);
  const bloqueado = { getItem: (): string => { throw new Error("bloqueado"); }, setItem: (): void => { throw new Error("bloqueado"); } };
  assert.equal(guiaFoiVisto(bloqueado), false);
  marcarGuiaVisto(bloqueado);
  assert.equal(guiaFoiVisto(null), false);
  assert.equal(guiaAberto(), false);
});

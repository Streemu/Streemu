import assert from "node:assert/strict";
import test from "node:test";
import { atalhoDe, avisoDoAtelie, DICA_DA_NOVIDADE, type TeclaDoAtalho } from "../src/fichario-botoes-modelo";

const tecla = (key: string, extra: Partial<TeclaDoAtalho> = {}): TeclaDoAtalho => ({ key, ctrlKey: false, altKey: false, metaKey: false, repeat: false, defaultPrevented: false, ...extra });
const livre = { campo: false, coberta: false };

test("cada cena tem as suas letras, sem diferença de maiúscula", () => {
  assert.equal(atalhoDe("fechado", tecla("z"), livre), "zoom");
  assert.equal(atalhoDe("fechado", tecla("Z"), livre), "zoom");
  assert.equal(atalhoDe("fechado", tecla("s"), livre), "som");
  assert.equal(atalhoDe("aberto", tecla("l"), livre), "leve");
  assert.equal(atalhoDe("aberto", tecla("z"), livre), null); // aberto não tem "ver de perto"
  assert.deepEqual(["u", "d", "m", "z", "s", "l"].map((k) => atalhoDe("insignia", tecla(k), livre)), ["usar", "destacar", "moldura", "zoom", "som", "leve"]);
});

test("outra tecla não é atalho: ela continua abrindo o fichário fechado", () => {
  for (const k of ["a", "u", "Enter", " ", "Tab", "Escape", "ArrowLeft"]) assert.equal(atalhoDe("fechado", tecla(k), livre), null, k);
});

test("o atalho não vale com modificador, tecla segurada, campo de texto ou camada por cima", () => {
  for (const extra of [{ ctrlKey: true }, { altKey: true }, { metaKey: true }, { repeat: true }, { defaultPrevented: true }]) assert.equal(atalhoDe("insignia", tecla("u", extra), livre), null, JSON.stringify(extra));
  assert.equal(atalhoDe("insignia", tecla("u"), { campo: true, coberta: false }), null);
  assert.equal(atalhoDe("insignia", tecla("u"), { campo: false, coberta: true }), null);
});

test("a novidade do Ateliê: aura até o guia ser visto; parada no modo leve, movimento reduzido ou live", () => {
  assert.equal(avisoDoAtelie(false, false), "aura");
  assert.equal(avisoDoAtelie(false, true), "parada");
  assert.equal(avisoDoAtelie(true, false), "nenhum");
  assert.equal(avisoDoAtelie(true, true), "nenhum");
  assert.equal(DICA_DA_NOVIDADE, "atelie-novidade");
});

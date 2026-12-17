// A conta do buraco negro da Mumu brilhante, sem navegador: onde o ponteiro o sente e o quanto cada som o puxa.
// O som em si (síntese, nível, respiração, silêncio) é conferido por `node conferir-buraco-negro.mjs`. Roda com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import { BURACO_NEGRO_NA_CARTA, forcaDaPuxada, proximidadeDoBuracoNegro } from "../src/buraco-negro-modelo";

const CARTA = { cx: 500, cy: 400, w: 300, h: 420 };
const NO_BURACO = { x: CARTA.cx + (BURACO_NEGRO_NA_CARTA.x - 0.5) * CARTA.w, y: CARTA.cy + (BURACO_NEGRO_NA_CARTA.y - 0.5) * CARTA.h };

test("em cima do buraco negro a proximidade é 1; longe (ou fora da carta) é 0", () => {
  assert.equal(proximidadeDoBuracoNegro(NO_BURACO.x, NO_BURACO.y, CARTA), 1);
  assert.equal(proximidadeDoBuracoNegro(NO_BURACO.x + CARTA.w, NO_BURACO.y, CARTA), 0);
  assert.equal(proximidadeDoBuracoNegro(0, 0, CARTA), 0);
});

test("a proximidade cresce sem degrau ao se aproximar", () => {
  let antes = 0;
  for (let d = 200; d >= 0; d -= 10) {
    const p = proximidadeDoBuracoNegro(NO_BURACO.x + d, NO_BURACO.y, CARTA);
    assert.ok(p >= antes, `d=${d}: ${p} < ${antes}`);
    assert.ok(p - antes < 0.2, `d=${d}: salto de ${p - antes}`);
    antes = p;
  }
});

test("a carta ampliada ou deslocada leva o buraco junto (a conta é pela caixa na tela)", () => {
  const grande = { cx: 300, cy: 250, w: 600, h: 840 };
  const bx = grande.cx, by = grande.cy + 0.02 * grande.h;
  assert.equal(proximidadeDoBuracoNegro(bx, by, grande), 1);
  assert.ok(proximidadeDoBuracoNegro(bx + 100, by, grande) > proximidadeDoBuracoNegro(bx + 100, by, { ...grande, w: 300, h: 420 }));
});

test("entrada inválida não quebra: proximidade 0", () => {
  assert.equal(proximidadeDoBuracoNegro(Number.NaN, 3, CARTA), 0);
  assert.equal(proximidadeDoBuracoNegro(3, 3, { cx: 0, cy: 0, w: 0, h: 0 }), 0);
});

test("só os sons da carta puxam o buraco negro; a apresentação da única, por inteiro", () => {
  assert.equal(forcaDaPuxada("apresentarUnica"), 1);
  assert.ok(forcaDaPuxada("pegar") > forcaDaPuxada("moldura"));
  assert.equal(forcaDaPuxada("abrir"), 0);
  assert.equal(forcaDaPuxada("apresentarComum"), 0);
});

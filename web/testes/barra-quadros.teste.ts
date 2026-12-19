// A regra dos dois quadros da barra no app (F8b): escondida não resolve; visível resolve com 2 quadros; visível sem quadros resolve pelo prazo. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import { aguardarDoisQuadros, type AmbienteDeQuadros } from "../src/barra-quadros";

function falso(visivelInicial: boolean) {
  const e = { visivel: visivelInicial, quadros: [] as (() => void)[], prazos: [] as { cb: () => void; ms: number; ativo: boolean }[], ouvintes: [] as (() => void)[] };
  const amb: AmbienteDeQuadros = {
    visivel: () => e.visivel,
    aoMudarVisibilidade: (cb) => { e.ouvintes.push(cb); return () => { e.ouvintes = e.ouvintes.filter((x) => x !== cb); }; },
    quadro: (cb) => { e.quadros.push(cb); },
    prazo: (cb, ms) => { const p = { cb, ms, ativo: true }; e.prazos.push(p); return () => { p.ativo = false; }; },
  };
  const rodarQuadro = (): void => { const q = e.quadros.shift(); q?.(); };
  const tornarVisivel = (): void => { e.visivel = true; [...e.ouvintes].forEach((o) => o()); };
  const disparaPrazo = (): void => e.prazos.filter((p) => p.ativo).forEach((p) => p.cb());
  return { e, amb, rodarQuadro, tornarVisivel, disparaPrazo };
}

const solta = async (): Promise<void> => { await Promise.resolve(); await Promise.resolve(); };

test("escondida: nem o prazo nem quadro resolvem; ao ficar visível, só depois de dois quadros", async () => {
  const f = falso(false);
  let ok = false;
  void aguardarDoisQuadros(f.amb).then(() => { ok = true; });
  assert.equal(f.e.prazos.length, 0);
  assert.equal(f.e.quadros.length, 0);
  f.disparaPrazo();
  await solta();
  assert.equal(ok, false);
  f.tornarVisivel();
  f.rodarQuadro();
  await solta();
  assert.equal(ok, false);
  f.rodarQuadro();
  await solta();
  assert.equal(ok, true);
  assert.equal(f.e.ouvintes.length, 0);
});

test("visível: resolve depois de dois quadros e solta o prazo", async () => {
  const f = falso(true);
  let ok = false;
  void aguardarDoisQuadros(f.amb).then(() => { ok = true; });
  f.rodarQuadro();
  await solta();
  assert.equal(ok, false);
  f.rodarQuadro();
  await solta();
  assert.equal(ok, true);
  assert.equal(f.e.prazos.every((p) => !p.ativo), true);
});

test("visível e escondida de novo antes dos quadros: o prazo não resolve; volta visível e resolve com dois quadros", async () => {
  const f = falso(true);
  let ok = false;
  void aguardarDoisQuadros(f.amb).then(() => { ok = true; });
  f.e.visivel = false; // minimizou antes de pintar: os quadros pendentes não vêm
  f.e.quadros.length = 0;
  f.disparaPrazo();
  await solta();
  assert.equal(ok, false);
  f.tornarVisivel();
  f.rodarQuadro();
  await solta();
  assert.equal(ok, false);
  f.rodarQuadro();
  await solta();
  assert.equal(ok, true);
  assert.equal(f.e.ouvintes.length, 0);
});

test("visível sem quadro nenhum: o prazo de segurança resolve", async () => {
  const f = falso(true);
  let ok = false;
  void aguardarDoisQuadros(f.amb, 400).then(() => { ok = true; });
  assert.equal(f.e.prazos[0]?.ms, 400);
  f.disparaPrazo();
  await solta();
  assert.equal(ok, true);
});

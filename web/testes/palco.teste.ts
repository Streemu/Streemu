// O palco das lives: o layout (presets, tamanhos, pixels do aparelho, nada sobreposto) e o estado local (ordem, foco, fixar, preset por número de lives). Puro. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import { ASPECTO, BARRA, MARGEM_JANELINHA, MAX_PECAS, calcularLayout, paraMensagem, presetAutomatico, presetsValidos } from "../src/telas/palco-layout";
import type { PecaLayout, PresetOuAuto, ResultadoLayout, Tamanho } from "../src/telas/palco-layout";
import { clicarNaPeca, entrarLive, escolherPreset, estadoInicial, fixar, focar, layoutDoEstado, presetEfetivo, sairLive, sincronizar, soltar, trocar, visiveis } from "../src/telas/palco-estado";
import type { EstadoDoPalco } from "../src/telas/palco-estado";

const PALCO = { w: 1600, h: 900 };
const IDS = ["a", "b", "c", "d", "e", "f"];

function lay(n: number, preset: PresetOuAuto = "auto", foco: string | null = null, palco: Tamanho = PALCO, dpr = 1, proporcoes?: Record<string, number>): ResultadoLayout {
  return calcularLayout({ ids: IDS.slice(0, n), preset, foco, ...(proporcoes ? { proporcoes } : {}) }, palco, dpr);
}
function peca(r: ResultadoLayout, id: string): PecaLayout {
  const p = r.pecas.find((x) => x.id === id);
  assert.ok(p, `peça ${id} ausente`);
  return p!;
}
/** O vídeo e a barra embaixo dele. */
const bloco = (p: PecaLayout) => ({ x: p.x, y: p.y, w: p.w, h: p.h + p.barra });
function cabe(p: PecaLayout, palco: Tamanho): boolean {
  const b = bloco(p), folga = 1.01;
  return b.x >= -folga && b.y >= -folga && b.x + b.w <= palco.w + folga && b.y + b.h <= palco.h + folga;
}
function sobrepoe(a: PecaLayout, b: PecaLayout): boolean {
  const x = bloco(a), y = bloco(b), f = 0.51;
  return x.x < y.x + y.w - f && y.x < x.x + x.w - f && x.y < y.y + y.h - f && y.y < x.y + x.h - f;
}
function estadoCom(...ids: string[]): EstadoDoPalco { return ids.reduce(entrarLive, estadoInicial()); }

test("palco: regras automáticas por número de lives", () => {
  assert.deepEqual([0, 1, 2, 3, 4, 5].map(presetAutomatico), ["cheio", "cheio", "lado", "foco", "grade", "grade"]);
  assert.deepEqual([lay(1), lay(2), lay(3), lay(4)].map((r) => r.preset), ["cheio", "lado", "foco", "grade"]);
  assert.deepEqual(presetsValidos(1), ["cheio"]);
  assert.ok(presetsValidos(2).includes("lado") && !presetsValidos(3).includes("lado"));
  assert.equal(lay(3, "cheio").preset, "foco", "preset que não serve volta ao automático");
  assert.equal(lay(4, "lado").preset, "grade");
});

test("palco: sem lives, área inválida ou sem área não desenha nada", () => {
  assert.equal(lay(0).pecas.length, 0);
  for (const p of [{ w: 0, h: 900 }, { w: Number.NaN, h: 900 }, { w: 1600, h: -5 }, { w: Infinity, h: 900 }]) assert.equal(lay(2, "auto", null, p).pecas.length, 0);
});

test("palco: 1 a 4 lives, de 700 a 5120 px, em 1/1,25/1,5/2: dentro da área, sem sobrepor e em pixels do aparelho", () => {
  const tamanhos: Tamanho[] = [{ w: 700, h: 500 }, { w: 1100, h: 700 }, { w: 1920, h: 980 }, { w: 2560, h: 1010 }, { w: 3440, h: 1340 }, { w: 5120, h: 1340 }, { w: 700, h: 1200 }, { w: 3440, h: 600 }];
  for (const palco of tamanhos) for (const dpr of [1, 1.25, 1.5, 2]) for (let n = 1; n <= 4; n++) for (const preset of ["auto", ...presetsValidos(n)] as PresetOuAuto[]) {
    const r = lay(n, preset, "b", palco, dpr);
    const onde = `${n} lives, ${preset}, ${palco.w}x${palco.h} a ${dpr}`;
    assert.equal(r.pecas.length, n, onde);
    for (const p of r.pecas) {
      assert.ok(p.w > 0 && p.h > 0, `${onde}: ${p.id} sem área`);
      assert.ok(cabe(p, palco), `${onde}: ${p.id} fora (${p.x},${p.y} ${p.w}x${p.h})`);
      assert.ok(Math.abs(p.w / p.h - ASPECTO) < 0.05, `${onde}: proporção ${p.w / p.h}`);
      for (const v of [p.x, p.y, p.x + p.w, p.y + p.h]) assert.ok(Math.abs(v * dpr - Math.round(v * dpr)) < 1e-6, `${onde}: ${v} fora do pixel`);
    }
    if (r.preset !== "janelinha") for (let i = 0; i < r.pecas.length; i++) for (let j = i + 1; j < r.pecas.length; j++) assert.ok(!sobrepoe(r.pecas[i]!, r.pecas[j]!), `${onde}: ${i} sobre ${j}`);
  }
});

test("palco: em 21:9 e 32:9 duas lives ficam lado a lado sem vão no meio", () => {
  for (const palco of [{ w: 3440, h: 900 }, { w: 5120, h: 1000 }]) {
    const r = lay(2, "lado", null, palco);
    const a = peca(r, "a"), b = peca(r, "b");
    assert.equal(a.y, b.y);
    assert.ok(b.x - (a.x + a.w) <= 7, `vão de ${b.x - (a.x + a.w)} px`);
    assert.ok(Math.abs((a.x + b.x + b.w) / 2 - palco.w / 2) <= 1, "o par fica centralizado");
  }
});

test("palco: no Foco em 21:9 e 32:9 a faixa vai ao lado e encosta no vídeo grande", () => {
  for (const palco of [{ w: 3440, h: 1200 }, { w: 5120, h: 1200 }, { w: 2400, h: 500 }]) {
    const r = lay(3, "foco", "a", palco);
    const g = peca(r, "a"), o = peca(r, "b"), p = peca(r, "c");
    assert.ok(o.x >= g.x + g.w, "à direita");
    assert.ok(o.x - (g.x + g.w) <= 40, `vão de ${o.x - (g.x + g.w)} px`);
    assert.ok(o.w < g.w && !sobrepoe(o, p));
  }
});

test("palco: Grade 2x2 do mesmo tamanho; com 3, a última linha fica centralizada", () => {
  const quatro = lay(4).pecas;
  assert.equal(new Set(quatro.map((p) => p.x)).size, 2);
  assert.equal(new Set(quatro.map((p) => p.y)).size, 2);
  const c = peca(lay(3, "grade"), "c");
  assert.ok(c.y > peca(lay(3, "grade"), "a").y);
  assert.ok(Math.abs(c.x + c.w / 2 - PALCO.w / 2) < 2);
});

test("palco: respeita a proporção de cada vídeo e trata a inválida como 16:9", () => {
  const r = lay(4, "grade", null, PALCO, 1, { a: 21 / 9, b: 4 / 3, c: 0, d: Number.NaN });
  for (const [id, asp] of [["a", 21 / 9], ["b", 4 / 3], ["c", ASPECTO], ["d", ASPECTO]] as const) {
    const p = peca(r, id);
    assert.ok(Math.abs(p.w / p.h - asp) < 0.02, `${id}: ${p.w}x${p.h}`);
  }
});

test("palco: no máximo 4 peças; o resto vai para os excedentes", () => {
  const r = lay(6);
  assert.equal(MAX_PECAS, 4);
  assert.equal(r.pecas.length, 4);
  assert.deepEqual(r.excedentes, ["e", "f"]);
});

test("palco: Janelinha prende as miniaturas sem barra no canto do VÍDEO em foco, por cima e dentro dele", () => {
  const palco = { w: 1000, h: 1000 };
  const r = lay(2, "janelinha", "a", palco);
  const g = peca(r, "a"), m = peca(r, "b");
  assert.equal(g.barra, BARRA);
  assert.equal(m.barra, 0);
  assert.ok(m.z > g.z);
  assert.ok(g.y > 100 && g.y + g.h < palco.h - 100, "letterbox: o canto do palco não é o do vídeo");
  assert.ok(Math.abs(m.x + m.w - (g.x + g.w - MARGEM_JANELINHA)) <= 1);
  assert.ok(Math.abs(m.y + m.h - (g.y + g.h - MARGEM_JANELINHA)) <= 1);
  const quatro = lay(4, "janelinha", "a", { w: 800, h: 600 });
  const grande = peca(quatro, "a");
  const minis = ["b", "c", "d"].map((id) => peca(quatro, id));
  for (const x of minis) assert.ok(x.x >= grande.x && x.x + x.w <= grande.x + grande.w && x.y >= grande.y && x.y + x.h <= grande.y + grande.h);
  for (let i = 0; i < 3; i++) for (let j = i + 1; j < 3; j++) assert.ok(!sobrepoe(minis[i]!, minis[j]!));
});

test("palco: em tela cheia só a peça dela, sem barra, ocupando o que dá", () => {
  const e = estadoCom("a", "b", "c");
  const r = layoutDoEstado(e, { w: 1920, h: 1080 }, 1, undefined, "b");
  assert.deepEqual(r.pecas.map((p) => [p.id, p.x, p.y, p.w, p.h, p.barra]), [["b", 0, 0, 1920, 1080, 0]]);
});

test("palco: a mensagem é relativa à página, alinhada, na ordem de empilhamento e sem quem não tem vídeo", () => {
  const r = lay(3, "janelinha", "c", { w: 1000, h: 700 });
  const pagina = { w: 1200, h: 800 };
  const m = paraMensagem(r, { x: 100.4, y: 50.2 }, pagina, 1.25, (id) => id !== "a");
  assert.equal(m.preset, "janelinha");
  assert.deepEqual(m.palco, pagina);
  assert.deepEqual(m.pecas.map((p) => p.id), ["c", "b"], "a grande primeiro, a que não toca de fora");
  assert.deepEqual(Object.keys(m.pecas[0]!).sort(), ["h", "id", "pequena", "w", "x", "y"]);
  for (const p of m.pecas) {
    for (const v of [p.x, p.y, p.x + p.w, p.y + p.h]) assert.ok(Math.abs(v * 1.25 - Math.round(v * 1.25)) < 1e-6);
    assert.ok(p.x >= 0 && p.y >= 0 && p.x + p.w <= pagina.w && p.y + p.h <= pagina.h);
  }
  assert.equal(paraMensagem(r, { x: 0, y: 0 }, pagina, 1, () => false).pecas.length, 0);
});

test("palco: a primeira live recebe o foco; live nova não rouba o foco e vira aviso", () => {
  let e = estadoCom("a");
  assert.equal(e.foco, "a");
  e = entrarLive(e, "b");
  assert.equal(e.foco, "a");
  assert.equal(e.entrouAgora, "b");
  assert.equal(entrarLive(e, "b"), e);
  const primeiraLeva = sincronizar(estadoInicial(), ["a", "b"]);
  assert.equal(primeiraLeva.entrouAgora, null, "o que já estava no ar ao abrir não é novidade");
  assert.equal(sincronizar(primeiraLeva, ["a", "b"]), primeiraLeva);
  assert.equal(sincronizar(primeiraLeva, ["a", "b", "c"]).entrouAgora, "c");
});

test("palco: quem cai some, o foco passa adiante e sincronizar mantém a ordem montada", () => {
  let e = trocar(estadoCom("a", "b", "c"), "a", "c");
  assert.deepEqual(e.ids, ["c", "b", "a"]);
  e = sincronizar(e, ["a", "b", "c"]);
  assert.deepEqual(e.ids, ["c", "b", "a"], "a ordem que o app manda não desfaz a da pessoa");
  e = sincronizar(e, ["a", "c"]);
  assert.equal(presetEfetivo(e), "lado");
  e = sairLive(sairLive(e, "a"), "c");
  assert.equal(e.foco, null);
  assert.equal(layoutDoEstado(e, PALCO, 1).pecas.length, 0);
});

test("palco: trocar com a do foco passa o foco; fixar resiste a live nova e cai quando a pessoa foca outra", () => {
  let e = trocar(estadoCom("a", "b", "c"), "a", "b");
  assert.equal(e.foco, "b");
  assert.equal(trocar(e, "a", "a"), e);
  assert.equal(trocar(e, "a", "zzz"), e);
  e = fixar(estadoCom("a", "b"), "b");
  e = sairLive(entrarLive(e, "c"), "a");
  assert.equal(e.foco, "b");
  e = sairLive(e, "b");
  assert.equal(e.fixada, null);
  assert.equal(e.foco, "c");
  e = fixar(estadoCom("a", "b", "c"), "a");
  assert.equal(focar(e, "c").fixada, null);
  assert.equal(soltar(e).fixada, null);
});

test("palco: mais de 4 lives mostram 4, sempre com o foco e a fixada", () => {
  let e = estadoCom("a", "b", "c", "d", "e", "f");
  assert.deepEqual(visiveis(e), ["a", "b", "c", "d"]);
  e = fixar(e, "f");
  assert.deepEqual(visiveis(e), ["a", "b", "c", "f"]);
  e = focar(e, "e");
  assert.deepEqual(visiveis(e), ["a", "b", "c", "e"]);
});

test("palco: o preset é lembrado por número de lives e o clique foca e desfaz", () => {
  let e = escolherPreset(estadoCom("a", "b", "c"), "janelinha");
  e = entrarLive(e, "d");
  assert.equal(presetEfetivo(e), "grade");
  assert.equal(presetEfetivo(sairLive(e, "d")), "janelinha");
  assert.equal(presetEfetivo(escolherPreset(e, null)), "grade");
  e = clicarNaPeca(e, "c");
  assert.equal(presetEfetivo(e), "foco");
  assert.equal(e.foco, "c");
  assert.equal(presetEfetivo(clicarNaPeca(e, "c")), "grade");
  assert.equal(clicarNaPeca(estadoCom("a"), "a").presets[1], undefined);
});

test("palco: a fixada continua grande quando entra ou sai live, até a pessoa pedir outra disposição", () => {
  let e = escolherPreset(fixar(estadoCom("a", "b", "c"), "b"), "foco");
  e = entrarLive(e, "d");
  assert.equal(presetEfetivo(e), "foco");
  assert.equal(presetEfetivo(sairLive(sairLive(e, "c"), "d")), "foco");
  assert.equal(presetEfetivo(escolherPreset(e, "janelinha")), "janelinha");
  assert.equal(escolherPreset(e, "janelinha").fixada, "b");
  assert.equal(escolherPreset(e, "grade").fixada, null);
  assert.equal(escolherPreset(e, null).fixada, null);
  assert.equal(presetEfetivo(clicarNaPeca(e, "b")), "grade", "clicar na grande desfaz, inclusive a fixação");
});

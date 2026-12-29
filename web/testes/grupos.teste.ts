// A tela Grupos (web/src/telas/grupos.ts) sem navegador: quando um cartão se refaz, o menu do dono, o prazo das perguntas e o módulo de mentira. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import { criarModulo } from "../src/modulo";
import { criarCanalFalso } from "../src/modulos-falsos/canal";
import { gruposDeExemplo, gruposFalsos } from "../src/modulos-falsos/grupos";
import { classeDaGrade, marcaDoCartao, MENU_DO_DONO, telaGrupos, type EstadoDosGrupos } from "../src/telas/grupos";

test("o cartão só se refaz quando o grupo, as imagens dele ou as molduras mudam (ocupado não: o foco fica)", () => {
  const e = gruposDeExemplo();
  const g = e.grupos[0]!;
  const marca = marcaDoCartao(g, e, 0);
  assert.equal(marcaDoCartao(g, { ...e, avatares: { "outra-pessoa": "data:image/png;base64,AA" } }, 0), marca);
  assert.ok(marcaDoCartao(g, { ...e, avatares: { a: "data:image/png;base64,AA" } }, 0) !== marca);
  assert.equal(marcaDoCartao(g, { ...e, ocupado: true } as EstadoDosGrupos, 0), marca);
  assert.ok(marcaDoCartao(g, e, 17) !== marca);
  assert.ok(marcaDoCartao({ ...g, nome: "Outro nome" }, e, 0) !== marca);
});

test("o menu do cartão é o do dono, com sair em destaque de perigo", () => {
  assert.deepEqual(MENU_DO_DONO.map((i) => i.id), ["renomear", "trocar", "sair"]);
  assert.equal(MENU_DO_DONO.at(-1)?.perigo, true);
});

test("módulo de mentira: campo vazio avisa o erro, criar e sair mudam a lista", async () => {
  const m = criarModulo<EstadoDosGrupos>(criarCanalFalso({ grupos: gruposFalsos }), "grupos");
  const vistos: EstadoDosGrupos[] = [];
  m.aoMudar((e) => vistos.push(e));
  await m.obter();
  assert.deepEqual(await m.acao("criar", { nome: "  " }), { ok: false });
  assert.equal(vistos.at(-1)?.aviso?.erro, true);
  assert.deepEqual(await m.acao("criar", { nome: "Novo" }), { ok: true });
  assert.equal(vistos.at(-1)?.grupos.length, 3);
  await m.acao("sair", { grupo: "g2" });
  assert.equal(vistos.at(-1)?.grupos.length, 2);
  await assert.rejects(m.acao("copiar", { grupo: "nao-existe" }));
});

test("com um ou dois grupos os cartões são largos; com mais, a grade de sempre", () => {
  assert.equal(classeDaGrade(1), "pg-grade grupos-poucos");
  assert.equal(classeDaGrade(2), "pg-grade grupos-poucos grupos-dois");
  assert.equal(classeDaGrade(3), "pg-grade");
});

// DOM mínimo: só o que a tela usa
class No {
  children: No[] = [];
  parent: No | null = null;
  className = "";
  textContent = "";
  dataset: Record<string, string> = {};
  style = { setProperty: (): void => undefined };
  atributos = new Map<string, string>();
  ouvintes: Record<string, (ev: unknown) => void> = {};
  hidden = false;
  value = "";
  readOnly = false;
  classList = { toggle: (): void => undefined, add: (): void => undefined };
  constructor(readonly tag: string) {}
  append(...nos: (No | string)[]): void { for (const n of nos) if (n instanceof No) { n.remove(); n.parent = this; this.children.push(n); } }
  replaceChildren(...nos: No[]): void { for (const c of [...this.children]) c.remove(); this.append(...nos); }
  insertBefore(no: No, antes: No | null): void { no.remove(); no.parent = this; const i = antes === null ? this.children.length : this.children.indexOf(antes); this.children.splice(i < 0 ? this.children.length : i, 0, no); }
  replaceWith(no: No): void { const p = this.parent; if (p === null) return; p.insertBefore(no, this); this.remove(); }
  remove(): void { if (this.parent !== null) this.parent.children.splice(this.parent.children.indexOf(this), 1); this.parent = null; }
  get firstChild(): No | null { return this.children[0] ?? null; }
  get nextSibling(): No | null { return this.parent?.children[this.parent.children.indexOf(this) + 1] ?? null; }
  setAttribute(k: string, v: string): void { this.atributos.set(k, v); }
  getAttribute(k: string): string | null { return this.atributos.get(k) ?? null; }
  addEventListener(tipo: string, f: (ev: unknown) => void): void { this.ouvintes[tipo] = f; }
  todos(): No[] { return this.children.flatMap((c) => [c, ...c.todos()]); }
  querySelectorAll(tag: string): No[] { return this.todos().filter((n) => n.tag === tag); }
  querySelector(): No | null { return null; }
}

async function telaNoDomFalso(obter: () => Promise<EstadoDosGrupos>) {
  const g = globalThis as unknown as Record<string, unknown>;
  g["document"] = { activeElement: null, body: null, createElement: (tag: string) => new No(tag), createElementNS: (_: string, tag: string) => new No(tag) };
  const pedidos: string[] = [];
  let aoMudar: (e: EstadoDosGrupos) => void = () => undefined;
  const grupos = { obter, aoMudar: (f: (e: EstadoDosGrupos) => void) => { aoMudar = f; }, acao: async (nome: string) => { pedidos.push(nome); return { ok: true }; } };
  const semModulo = { obter: () => Promise.reject(new Error("sem módulo")), aoMudar: () => undefined, acao: async () => ({ ok: false }) }; // o `emotesgrupo` tem os testes dele
  const motor = { modulo: (nome: string) => (nome === "grupos" ? grupos : semModulo) };
  const tela = telaGrupos.criar({ motor } as never);
  const raiz = tela.elemento as unknown as No;
  const um = (classe: string) => raiz.todos().filter((n) => n.className.split(" ").includes(classe));
  return { tela, raiz, um, pedidos, mudar: (e: EstadoDosGrupos) => aoMudar(e), limpar: () => { delete g["document"]; } };
}

const espera = () => new Promise((r) => setTimeout(r, 5));

test("depois de um erro na releitura, tentar de novo traz os cartões", async () => {
  let falhar = false;
  const d = await telaNoDomFalso(async () => { if (falhar) throw new Error("x"); return gruposDeExemplo(); });
  try {
    d.tela.abrir?.(undefined as never);
    await espera();
    assert.equal(d.um("grupos-cartao").length, 2);
    falhar = true;
    d.tela.abrir?.(undefined as never);
    await espera();
    assert.equal(d.um("grupos-cartao").length, 0);
    falhar = false;
    d.um("pg-erro")[0]!.querySelectorAll("button")[0]!.ouvintes["click"]!({});
    await espera();
    assert.equal(d.um("grupos-cartao").length, 2);
  } finally { d.limpar(); }
});

test("ocupado marca aria-disabled, guarda o clique e não refaz o cartão", async () => {
  const d = await telaNoDomFalso(async () => gruposDeExemplo());
  try {
    d.tela.abrir?.(undefined as never);
    await espera();
    const cartao = d.um("grupos-cartao")[0]!;
    const copiar = cartao.querySelectorAll("button")[0]!;
    d.mudar({ ...gruposDeExemplo(), ocupado: true });
    assert.equal(d.um("grupos-cartao")[0], cartao);
    assert.equal(copiar.getAttribute("aria-disabled"), "true");
    copiar.ouvintes["click"]!({});
    assert.deepEqual(d.pedidos, []);
    d.mudar(gruposDeExemplo());
    assert.equal(copiar.getAttribute("aria-disabled"), "false");
    copiar.ouvintes["click"]!({});
    assert.deepEqual(d.pedidos, ["copiar"]);
  } finally { d.limpar(); }
});

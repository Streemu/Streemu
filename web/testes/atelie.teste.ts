import assert from "node:assert/strict";
import test from "node:test";

// @ts-expect-error módulo JS puro do relay (sem tipos): a paridade é contra ele mesmo, sem cópia
import { DEGRAUS as DEGRAUS_DO_RELAY, ENFEITES } from "../../relay/enfeites.js";
import { NOMES } from "../src/enfeites-catalogo";
import { TIPOS, resolverVisual, visualConhecido } from "../src/fichario-visual-modelo";
import { DEGRAUS, REGRAS_DOS_ENFEITES, criarPerfilFalso } from "../src/perfil-falso";
import { criarArmazemDoPerfil } from "../src/perfil-estado";
import type { MotorDePerfil } from "../src/contrato";

const comBusca = (busca: string): MotorDePerfil => {
  (globalThis as { location?: unknown }).location = { search: busca };
  try { return criarPerfilFalso(); } finally { delete (globalThis as { location?: unknown }).location; }
};

test("o motor de mentira conhece os mesmos enfeites (id e como se ganha) e a mesma escada do relay e da página", () => {
  const relay = (ENFEITES as { id: string; raridade: string; ganho: string }[]).map((e) => [e.id, e.raridade, e.ganho]);
  assert.ok(relay.length > 50);
  assert.deepEqual(DEGRAUS, DEGRAUS_DO_RELAY);
  assert.deepEqual(REGRAS_DOS_ENFEITES.map((r) => [...r]), relay);
  assert.deepEqual(REGRAS_DOS_ENFEITES.map((r) => r[0]).sort(), Object.keys(NOMES).sort());
});

test("o fichário conhece as capas, o bolso, o puxador e a fonte", () => {
  assert.equal(TIPOS.filter((t) => t.liberado).map((t) => t.id).join(), "couro,tecido,fosco");
  assert.ok(TIPOS.some((t) => t.id === "vitral"));
  assert.deepEqual(visualConhecido({ tipo: "vitral", bolso: "neon", pingente: "../x", fonte: "conto" }), { tipo: "vitral", bolso: "neon", fonte: "conto" });
  const r = resolverVisual(undefined);
  assert.deepEqual([r.tipo, r.bolso, r.pingente, r.fonte], ["couro", "liso", "metal", "padrao"]);
});

test("a conta de mentira: saldo, um degrau de cada, novos só com embrulho=1, relay antigo e tudo", async () => {
  const motor = comBusca("");
  const atelie = (await motor.perfilObter()).atelie!;
  assert.equal(atelie.retalhos, 185);
  assert.deepEqual(atelie.novos, []);
  assert.deepEqual([...new Set(Object.values(atelie.cartas).map((c) => c.liberado))].sort(), [0, 1, 2, 3]);
  assert.equal((await comBusca("?embrulho=1").perfilObter()).atelie!.novos.length, 2);
  const antigo = comBusca("?atelie=nada");
  assert.equal((await antigo.perfilObter()).atelie, undefined);
  assert.equal(antigo.atelieFazer, undefined);
  assert.ok((await antigo.salaMembros()).every((p) => p.estilo === undefined));
  await assert.rejects(antigo.ficharioVisualDefinir({ tipo: "vitral" }));
  const tudo = (await comBusca("?atelie=tudo").perfilObter()).atelie!;
  assert.equal(tudo.retalhos, 999);
  assert.ok(tudo.catalogo.every((i) => i.tem));
  const vestido = await comBusca("?capa=vitral&bolso=neon&pingente=lua&fonte=conto&nome=Texto").perfilObter();
  assert.deepEqual(vestido.visual, { tipo: "vitral", bolso: "neon", pingente: "lua", fonte: "conto", nome: "Texto" });
});

test("as ações seguem a regra do servidor", async () => {
  const motor = comBusca("?embrulho=1");
  const fazer = motor.atelieFazer!.bind(motor);
  await assert.rejects(fazer({ acao: "costurar", item: "capa-grimorio" }), (e) => String(e).includes("Faltam 215 retalhos"));
  await assert.rejects(fazer({ acao: "costurar", item: "capa-vitral" }), (e) => String(e).includes("já tem"));
  await assert.rejects(fazer({ acao: "costurar", item: "capa-relicario" }));
  const depois = await fazer({ acao: "costurar", item: "capa-cortica" });
  assert.equal(depois.retalhos, 145);
  assert.ok(depois.catalogo.find((i) => i.id === "capa-cortica")!.tem);
  await assert.rejects(fazer({ acao: "acabamento", insignia: "cafe-quente", valor: 2 }));
  const reforcada = await fazer({ acao: "reforcar", insignia: "lua-pipoca" });
  assert.equal(reforcada.retalhos, 85);
  assert.equal(reforcada.cartas["lua-pipoca"]!.passo, 9);
  assert.equal((await fazer({ acao: "vistos", itens: ["capa-bosque"] })).novos.length, 1);
  await assert.rejects(fazer({ acao: "nome", fonte: "rabisco", efeito: null, placa: null }));
  assert.deepEqual((await fazer({ acao: "nome", fonte: "conto", efeito: "ouro", placa: null })).nome, { fonte: "conto", efeito: "ouro" });
  assert.deepEqual((await motor.perfilObter()).eu.estilo, { fonte: "conto", efeito: "ouro" });
});

test("o armazém adianta acabamento e nome e volta no erro", async () => {
  const base = comBusca("");
  let falhar = false;
  const motor: MotorDePerfil = { ...base, atelieFazer: async (a) => { if (falhar) throw new Error("não deu"); return base.atelieFazer!(a); } };
  const armazem = criarArmazemDoPerfil(motor);
  await armazem.recarregar();
  assert.ok(armazem.podeAtelie());
  assert.equal(await armazem.atelie({ acao: "acabamento", insignia: "nuvem-fofa", valor: 0 }), true);
  assert.equal(armazem.estado().proprio!.atelie!.cartas["nuvem-fofa"]!.emUso, 0);
  falhar = true;
  const pedido = armazem.atelie({ acao: "nome", fonte: "conto", efeito: null, placa: null });
  assert.deepEqual(armazem.estado().proprio!.eu.estilo, { fonte: "conto" });
  assert.equal(await pedido, false);
  assert.equal(armazem.estado().proprio!.eu.estilo, undefined);
  assert.ok(armazem.estado().erro !== "");
});

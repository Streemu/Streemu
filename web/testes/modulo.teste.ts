// O armazém de um módulo (web/src/modulo.ts) e o app de mentira dos módulos. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import { criarModulo, criarModulos, PRAZO_DA_ACAO_MS, type CanalDeModulo } from "../src/modulo";
import { criarCanalFalso, type ModuloFalso } from "../src/modulos-falsos/canal";
import { ErroDaPonte, criarPonte, type Transporte } from "../src/ponte";

interface Pedido { tipo: string; dados: object; prazo: number | undefined; resolver: (x: unknown) => void; rejeitar: (e: Error) => void }

function canalDeTeste() {
  const pedidos: Pedido[] = [];
  const ouvintes = new Map<string, (dados: unknown) => void>();
  const canal: CanalDeModulo = {
    chamarModulo: (tipo, dados, prazo) => new Promise((resolver, rejeitar) => { pedidos.push({ tipo, dados, prazo, resolver, rejeitar }); }),
    aoEventoDeModulo: (tipo, ouvinte) => { ouvintes.set(tipo, ouvinte); return () => { ouvintes.delete(tipo); }; },
  };
  return { canal, pedidos, evento: (tipo: string, dados: unknown) => ouvintes.get(tipo)?.(dados) };
}

test("obter em voo é compartilhado; o seguinte pergunta de novo", async () => {
  const t = canalDeTeste();
  const m = criarModulo<{ n: number }>(t.canal, "arquivos");
  const a = m.obter(), b = m.obter();
  assert.equal(t.pedidos.length, 1);
  assert.equal(t.pedidos[0]!.tipo, "arquivos.obter");
  t.pedidos[0]!.resolver({ n: 1 });
  assert.deepEqual(await a, { n: 1 });
  assert.deepEqual(await b, { n: 1 });
  assert.deepEqual(m.estado, { n: 1 });
  void m.obter();
  assert.equal(t.pedidos.length, 2);
});

test("a resposta do obter vale sempre, mesmo com um mudou que chegou antes dela", async () => {
  const t = canalDeTeste();
  const m = criarModulo<{ n: number }>(t.canal, "arquivos");
  const vistos: number[] = [];
  m.aoMudar((e) => vistos.push(e.n));
  const pedido = m.obter();
  t.evento("arquivos.mudou", { n: 2 });
  t.pedidos[0]!.resolver({ n: 3 });
  assert.deepEqual(await pedido, { n: 3 });
  assert.deepEqual(m.estado, { n: 3 });
  assert.deepEqual(vistos, [2, 3]);
});

test("obter que falha rejeita com a frase e não fica preso", async () => {
  const t = canalDeTeste();
  const m = criarModulo(t.canal, "arquivos");
  const a = m.obter();
  t.pedidos[0]!.rejeitar(new ErroDaPonte("falhou", "Não deu. Tente de novo."));
  await assert.rejects(a, (e) => e instanceof ErroDaPonte && e.codigo === "falhou");
  void m.obter();
  assert.equal(t.pedidos.length, 2);
});

test("a página só desiste depois do app (teto, ou um prazo maior); o mesmo nome devolve o mesmo armazém", () => {
  const t = canalDeTeste();
  const modulo = criarModulos(t.canal);
  void modulo("grupos").acao("entrar", { convite: "x" });
  void modulo("grupos").acao("sair", {}, { prazoMs: 5000 });
  void modulo("grupos").acao("sair", {}, { prazoMs: PRAZO_DA_ACAO_MS * 2 });
  assert.equal(t.pedidos[0]!.tipo, "grupos.entrar");
  assert.equal(t.pedidos[0]!.prazo, PRAZO_DA_ACAO_MS);
  assert.equal(t.pedidos[1]!.prazo, PRAZO_DA_ACAO_MS); // menor que o teto: ignorado
  assert.equal(t.pedidos[2]!.prazo, PRAZO_DA_ACAO_MS * 2);
  assert.ok(modulo("grupos") === modulo("grupos"));
});

test("a ponte aceita prazo por chamada", async () => {
  const transporte: Transporte = { enviar() {}, aoReceber: () => () => {} };
  const ponte = criarPonte(transporte, { prazoMs: 60_000 });
  await assert.rejects(ponte.chamarModulo("arquivos.obter", {}, 5), (e) => e instanceof ErroDaPonte && e.codigo === "sem_resposta");
  await assert.rejects(ponte.chamar("barra.pronta", {}, { prazoMs: 5 }), (e) => e instanceof ErroDaPonte && e.codigo === "sem_resposta");
  ponte.encerrar();
});

test("app de mentira: a ação muda o estado e sai o mudou; o que não existe é recusado", async () => {
  const falso: ModuloFalso<{ itens: string[] }> = { estado: () => ({ itens: [] }), acoes: { somar: (e) => { e.itens.push("a"); }, nada: () => ({ ok: true }) } };
  const m = criarModulos(criarCanalFalso({ demo: falso }))<{ itens: string[] }>("demo");
  let avisos = 0;
  m.aoMudar(() => avisos++);
  assert.deepEqual(await m.obter(), { itens: [] });
  assert.deepEqual(await m.acao("nada"), { ok: true });
  assert.equal(avisos, 1);
  await m.acao("somar");
  assert.equal(avisos, 2);
  assert.deepEqual(m.estado, { itens: ["a"] });
  await assert.rejects(m.acao("apagar"), (e) => e instanceof ErroDaPonte && e.codigo === "comando_desconhecido");
});

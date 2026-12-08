// Testes da ponte (web/src/ponte.ts) com um transporte falso: sem navegador, sem app. Rodam com `npm test` (esbuild + node --test).
import assert from "node:assert/strict";
import test from "node:test";
import { TETO_BYTES, VERSAO_CONTRATO } from "../src/envelope";
import { criarMotorPonte } from "../src/motor-ponte";
import { ErroDaPonte, criarPonte } from "../src/ponte";
import type { Transporte } from "../src/ponte";

interface TransporteFalso extends Transporte {
  readonly enviadas: Array<Record<string, unknown>>;
  /** Simula o motor mandando uma mensagem à página. */
  chegou(mensagem: unknown): void;
  ouvintes(): number;
}

function transporteFalso(): TransporteFalso {
  const enviadas: Array<Record<string, unknown>> = [];
  const ouvintes = new Set<(mensagem: unknown) => void>();
  return {
    enviadas,
    enviar(mensagem) { enviadas.push(mensagem as Record<string, unknown>); },
    aoReceber(ouvinte) { ouvintes.add(ouvinte); return () => { ouvintes.delete(ouvinte); }; },
    chegou(mensagem) { for (const o of [...ouvintes]) o(mensagem); },
    ouvintes: () => ouvintes.size,
  };
}

const DADOS_INICIAR = { interface: "app", versaoUi: "teste" } as const;
const SAIDA_INICIAR = { versaoApp: "0.6.0", versaoContrato: 1, capacidades: { transmitir: true }, bloqueadas: {}, tema: "escuro" } as const;

test("chamar manda o envelope com v, id, tipo e dados, e a resposta ok resolve pelo re", async () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  const promessa = ponte.chamar("app.iniciar", DADOS_INICIAR);
  assert.equal(t.enviadas.length, 1);
  const enviada = t.enviadas[0]!;
  assert.equal(enviada["v"], VERSAO_CONTRATO);
  assert.equal(enviada["tipo"], "app.iniciar");
  assert.deepEqual(enviada["dados"], DADOS_INICIAR);
  assert.equal(typeof enviada["id"], "string");
  t.chegou({ v: 1, re: enviada["id"], ok: true, dados: SAIDA_INICIAR });
  assert.deepEqual(await promessa, SAIDA_INICIAR);
  ponte.encerrar();
});

test("cada comando leva um id diferente e as respostas fora de ordem acham o pedido certo", async () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  const a = ponte.chamar("novidades.vistas", { chaves: ["a"] });
  const b = ponte.chamar("novidades.vistas", { chaves: ["b"] });
  const [ida, idb] = [t.enviadas[0]!["id"], t.enviadas[1]!["id"]];
  assert.ok(ida !== idb, "os ids têm que ser únicos");
  t.chegou({ v: 1, re: idb, ok: false, erro: { codigo: "so_dono", frase: "Só o dono faz isso." } });
  t.chegou({ v: 1, re: ida, ok: true, dados: {} });
  assert.deepEqual(await a, {});
  await assert.rejects(b, (e) => e instanceof ErroDaPonte && e.codigo === "so_dono");
  ponte.encerrar();
});

test("ok:false rejeita com ErroDaPonte, com o código e a frase do motor", async () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  const promessa = ponte.chamar("app.iniciar", DADOS_INICIAR);
  t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: false, erro: { codigo: "comando_desconhecido", frase: "O app não conhece esse pedido da tela. Atualize o Streemu." } });
  await assert.rejects(promessa, (e) => e instanceof ErroDaPonte && e.codigo === "comando_desconhecido" && e.frase.startsWith("O app não conhece"));
  ponte.encerrar();
});

test("resposta com ok:false e sem erro bem formado vira resposta_invalida", async () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  const promessa = ponte.chamar("app.iniciar", DADOS_INICIAR);
  t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: false, erro: "quebrou" });
  await assert.rejects(promessa, (e) => e instanceof ErroDaPonte && e.codigo === "resposta_invalida");
  ponte.encerrar();
});

test("sem resposta no prazo rejeita com sem_resposta, e a resposta tardia é ignorada", async () => {
  const t = transporteFalso();
  const ponte = criarPonte(t, { prazoMs: 20 });
  const promessa = ponte.chamar("app.iniciar", DADOS_INICIAR);
  await assert.rejects(promessa, (e) => e instanceof ErroDaPonte && e.codigo === "sem_resposta");
  t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: true, dados: SAIDA_INICIAR }); // tardia: não pode lançar
  ponte.encerrar();
});

test("resposta a um pedido que ninguém fez é ignorada", async () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  t.chegou({ v: 1, re: "c999-nada", ok: true, dados: {} });
  const promessa = ponte.chamar("app.iniciar", DADOS_INICIAR);
  t.chegou({ v: 1, re: "c999-nada", ok: true, dados: {} }); // continua sem dono: o pedido de verdade segue esperando
  t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: true, dados: SAIDA_INICIAR });
  assert.deepEqual(await promessa, SAIDA_INICIAR);
  ponte.encerrar();
});

test("mensagem malformada é ignorada e não derruba a ponte", async () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  const promessa = ponte.chamar("app.iniciar", DADOS_INICIAR);
  for (const quebrada of [null, undefined, 42, "texto", [], [1, 2], {}, { v: "1" }, { v: 1 }, { v: 1, re: 7, ok: true }, { v: 1, tipo: 5 }]) t.chegou(quebrada);
  t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: true, dados: SAIDA_INICIAR });
  assert.deepEqual(await promessa, SAIDA_INICIAR);
  ponte.encerrar();
});

test("evento tipado chega a quem escuta, e quem para de escutar não recebe mais", () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  const vistos: string[] = [];
  const parar = ponte.aoEvento("app.tema", (dados) => vistos.push(dados.nome));
  t.chegou({ v: 1, tipo: "app.tema", dados: { nome: "claro" } });
  t.chegou({ v: 1, tipo: "outro.evento", dados: { nome: "x" } }); // sem ouvinte: ignorado
  assert.deepEqual(vistos, ["claro"]);
  parar();
  t.chegou({ v: 1, tipo: "app.tema", dados: { nome: "escuro" } });
  assert.deepEqual(vistos, ["claro"]);
  ponte.encerrar();
});

test("um ouvinte que lança não cala os outros", () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  const vistos: string[] = [];
  ponte.aoEvento("app.tema", () => { throw new Error("defeito"); });
  ponte.aoEvento("app.tema", (dados) => vistos.push(dados.nome));
  t.chegou({ v: 1, tipo: "app.tema", dados: { nome: "claro" } });
  assert.deepEqual(vistos, ["claro"]);
  ponte.encerrar();
});

test("recusa enviar mais de 1 MiB, contado em bytes UTF-8", async () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  // 600 mil letras de 2 bytes: menos de 1 M de caracteres, mais de 1 MiB de bytes
  const grande = "é".repeat(600_000);
  assert.ok(grande.length < TETO_BYTES);
  await assert.rejects(ponte.chamar("novidades.vistas", { chaves: [grande] }), (e) => e instanceof ErroDaPonte && e.codigo === "mensagem_grande_demais");
  assert.equal(t.enviadas.length, 0, "nada pode ter saído");
  const cabe = ponte.chamar("novidades.vistas", { chaves: ["a".repeat(1000)] });
  assert.equal(t.enviadas.length, 1);
  t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: true, dados: {} });
  await cabe;
  ponte.encerrar();
});

test("transporte que falha ao enviar rejeita com transporte_falhou", async () => {
  const t = transporteFalso();
  t.enviar = () => { throw new Error("canal fechado"); };
  const ponte = criarPonte(t);
  await assert.rejects(ponte.chamar("app.iniciar", DADOS_INICIAR), (e) => e instanceof ErroDaPonte && e.codigo === "transporte_falhou");
  ponte.encerrar();
});

test("encerrar rejeita o que espera e solta o transporte", async () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  const promessa = ponte.chamar("app.iniciar", DADOS_INICIAR);
  assert.equal(t.ouvintes(), 1);
  ponte.encerrar();
  assert.equal(t.ouvintes(), 0);
  await assert.rejects(promessa, (e) => e instanceof ErroDaPonte && e.codigo === "ponte_encerrada");
});

test("chamar depois de encerrar rejeita na hora com ponte_encerrada, sem enviar", async () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  ponte.encerrar();
  await assert.rejects(ponte.chamar("app.iniciar", DADOS_INICIAR), (e) => e instanceof ErroDaPonte && e.codigo === "ponte_encerrada");
  assert.equal(t.enviadas.length, 0, "nada pode ter saído");
});

test("dados que o JSON.stringify não aceita viram promessa rejeitada, não exceção síncrona", async () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  const circular: Record<string, unknown> = {};
  circular["si"] = circular;
  // se `chamar` lançasse de forma síncrona, o teste falharia aqui, antes do `await`
  const promessa = ponte.chamar("novidades.vistas", { chaves: circular as unknown as string[] });
  await assert.rejects(promessa,(e) => e instanceof ErroDaPonte && e.codigo === "dados_invalidos");
  assert.equal(t.enviadas.length, 0, "nada pode ter saído");
  ponte.encerrar();
});

test("o motor da ponte recusa definirTema (a troca de tema pela ponte é da F5) e tema() devolve escuro", () => {
  const ponte = criarPonte(transporteFalso());
  const motor = criarMotorPonte(ponte);
  assert.equal(motor.tema(), "escuro");
  let erro: unknown = null;
  try { motor.definirTema("claro"); } catch (e) { erro = e; }
  assert.ok(erro instanceof Error && /F5/.test(erro.message), "definirTema tem de lançar e dizer que é da F5");
  ponte.encerrar();
});

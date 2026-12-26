// Os erros da página que vão à telemetria (web/src/erros.ts). Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import type { ErroDaPagina } from "../src/envelope";
import { criarRelator, ligarRelatorDeErros, ondeDe, relatar, TETO_DE_RELATOS } from "../src/erros";
import { ErroDaPonte, criarPonte } from "../src/ponte";

function caixa(falha = false) {
  const enviados: ErroDaPagina[] = [];
  const enviar = (d: ErroDaPagina): Promise<unknown> => { enviados.push(d); return falha ? Promise.reject(new Error("sem app")) : Promise.resolve({}); };
  return { enviados, enviar };
}

const erroEm = (nome: string, linha: number): Error => {
  const e = new Error("segredo de C:\\Users\\ana");
  e.name = nome;
  e.stack = `${nome}: segredo\n    at abrir (https://interface.streemu.invalid/dist/principal.js:1:${linha})`;
  return e;
};

test("onde é só arquivo:linha:coluna", () => {
  assert.equal(ondeDe("at f (https://x.invalid/dist/principal.js:12:34)"), "principal.js:12:34");
  assert.equal(ondeDe("https://x.invalid/dist/principal.js?t=1:12:34"), undefined);
  assert.equal(ondeDe("about:blank:1:2"), undefined);
});

test("vai só o nome e o lugar, nunca a mensagem", () => {
  const c = caixa();
  criarRelator(c.enviar)(erroEm("TypeError", 7), "tela");
  assert.deepEqual(c.enviados, [{ tipo: "TypeError", onde: "principal.js:1:7", contexto: "tela" }]);
  criarRelator(c.enviar)({ name: "Ana da Silva", stack: 5 }, "ouvinte");
  assert.deepEqual(c.enviados[1], { tipo: "outro", contexto: "ouvinte" });
});

test("o mesmo erro vai uma vez e há um teto", () => {
  const c = caixa();
  const r = criarRelator(c.enviar);
  r(erroEm("TypeError", 1), "tela");
  r(erroEm("TypeError", 1), "tela");
  assert.equal(c.enviados.length, 1);
  for (let i = 2; i < 60; i++) r(erroEm("TypeError", i), "tela");
  assert.equal(c.enviados.length, TETO_DE_RELATOS);
});

test("da ponte só vão os códigos que nascem na página, um de cada", () => {
  const c = caixa();
  const r = criarRelator(c.enviar);
  r(new ErroDaPonte("falhou", "O app não conseguiu."), "promessa");
  r(new ErroDaPonte("ponte_encerrada", "Fim."), "promessa");
  assert.equal(c.enviados.length, 0);
  r(new ErroDaPonte("dados_invalidos", "x"), "promessa");
  r(new ErroDaPonte("dados_invalidos", "x"), "tela"); // o mesmo código não repete
  assert.deepEqual(c.enviados, [{ tipo: "dados_invalidos", contexto: "promessa" }]);
});

test("nome que não é de classe de erro vira outro", () => {
  const c = caixa();
  criarRelator(c.enviar)({ name: "Maria" }, "tela");
  assert.deepEqual(c.enviados, [{ tipo: "outro", contexto: "tela" }]);
});

test("a ponte avisa o que nasce na página e o ouvinte que lança", async () => {
  const falhas: string[] = [];
  const ouvintes: unknown[] = [];
  let receber: (m: unknown) => void = () => {};
  const ponte = criarPonte(
    { enviar: () => {}, aoReceber: (o) => { receber = o; return () => {}; } },
    { prazoMs: 1, aoFalharPedido: (e) => falhas.push(e.codigo), aoFalharOuvinte: (e) => ouvintes.push(e) },
  );
  let segundo = 0;
  ponte.aoEvento("app.tema", () => { throw new TypeError("x"); });
  ponte.aoEvento("app.tema", () => { segundo++; });
  receber({ v: 1, tipo: "app.tema", dados: { nome: "claro" } });
  assert.equal(segundo, 1);
  assert.equal(ouvintes.length, 1);
  await ponte.chamarModulo("demo.obter", {}).catch(() => {});
  assert.deepEqual(falhas, ["sem_resposta"]);
  ponte.encerrar();
});

test("falha ao relatar é engolida e não relata a si mesma", async () => {
  const c = caixa(true);
  const r = criarRelator(c.enviar);
  r(erroEm("TypeError", 1), "tela");
  await new Promise((ok) => setTimeout(ok, 0));
  assert.equal(c.enviados.length, 1);
  const quebrado = criarRelator(() => { throw new Error("transporte"); });
  quebrado(erroEm("TypeError", 1), "tela"); // não lança
});

test("a window: erro, rejeição, ruído do navegador e o relatar dos catches", () => {
  const ouvintes = new Map<string, (e: never) => void>();
  const c = caixa();
  ligarRelatorDeErros({ chamar: (_tipo, dados) => c.enviar(dados) }, { addEventListener: (tipo, ouvinte) => { ouvintes.set(tipo, ouvinte); } });
  const disparar = (tipo: string, e: unknown): void => ouvintes.get(tipo)!(e as never);
  disparar("error", { message: "boom de ana", error: erroEm("RangeError", 2), filename: "https://x.invalid/dist/principal.js", lineno: 3, colno: 4 });
  disparar("error", { message: "ResizeObserver loop completed with undelivered notifications.", error: null });
  disparar("error", {}); // falha de recurso não tem mensagem
  disparar("unhandledrejection", { reason: new ErroDaPonte("sem_resposta", "x") });
  disparar("unhandledrejection", { reason: "texto solto" });
  relatar(erroEm("TypeError", 9), "ouvinte");
  assert.deepEqual(c.enviados, [
    { tipo: "RangeError", onde: "principal.js:3:4", contexto: "inesperado" },
    { tipo: "sem_resposta", contexto: "promessa" },
    { tipo: "outro", contexto: "promessa" },
    { tipo: "TypeError", onde: "principal.js:1:9", contexto: "ouvinte" },
  ]);
});

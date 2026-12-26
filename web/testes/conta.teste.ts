// Entrada e conta no Perfil: a lógica das casas do código e do nome, e os módulos de mentira no mesmo canal que a tela usa.

import assert from "node:assert/strict";
import test from "node:test";
import { criarModulos } from "../src/modulo";
import { criarCanalFalso } from "../src/modulos-falsos/canal";
import { MODULOS_FALSOS } from "../src/modulos-falsos/registro";
import { ErroDaPonte } from "../src/ponte";
import { inicialDoNome, podeSalvarNome, problemaDoNome, semModulo, textoDoCampo, type EstadoDaMinhaConta } from "../src/perfil-conta-modelo";
import { apagar, codigoDe, completo, deveEnviarSozinho, digitar, escrever, vazias, type EstadoDaEntrada } from "../src/telas/entrada-modelo";

const esperando: EstadoDaEntrada = { passo: 2, ocupado: false, dica: null, temEndereco: false };

test("código: digitar avança, colar em qualquer casa preenche tudo e o que não é dígito é ignorado", () => {
  const um = escrever(vazias(), 0, "4");
  assert.deepEqual([um.digitos[0], um.foco], ["4", 1]);
  const colado = escrever(um.digitos, 3, "405 618");
  assert.equal(codigoDe(colado.digitos), "405618");
  assert.equal(colado.foco, 5);
  assert.equal(completo(colado.digitos), true);
  assert.equal(codigoDe(escrever(vazias(), 2, "a").digitos), "");
});

test("código: digitar por cima de uma casa cheia troca só ela; colar e preencher sozinho continuam", () => {
  const cheio = escrever(vazias(), 0, "123456").digitos;
  assert.equal(codigoDe(digitar(cheio, 5, "67").digitos), "123457");
  assert.equal(codigoDe(digitar(cheio, 5, "76").digitos), "123457");
  const meio = digitar(cheio, 2, "39");
  assert.deepEqual([codigoDe(meio.digitos), meio.foco], ["129456", 3]);
  assert.equal(codigoDe(digitar(cheio, 2, "33").digitos), "123456");
  assert.deepEqual([codigoDe(digitar(cheio, 2, "3a").digitos), digitar(cheio, 2, "3a").foco], ["123456", 2]);
  assert.equal(codigoDe(digitar(vazias(), 0, "405618").digitos), "405618");
  assert.equal(codigoDe(digitar(cheio, 3, "405618").digitos), "405618");
  assert.equal(codigoDe(digitar(cheio, 1, "8").digitos), "183456");
  assert.equal(codigoDe(escrever(cheio, 0, "17").digitos), "173456"); // colar 2 dígitos continua se espalhando
});

test("código: backspace apaga a casa e, na vazia, volta à anterior", () => {
  const cheio = escrever(vazias(), 0, "12").digitos;
  const vazia = apagar(cheio, 2);
  assert.deepEqual([codigoDe(vazia.digitos), vazia.foco], ["1", 1]);
  assert.deepEqual([codigoDe(apagar(cheio, 1).digitos), apagar(cheio, 1).foco], ["1", 1]);
});

test("código: envia sozinho só completo, no passo 2, livre e diferente do que já foi", () => {
  const d = escrever(vazias(), 0, "405618").digitos;
  assert.equal(deveEnviarSozinho(d, esperando, ""), true);
  assert.equal(deveEnviarSozinho(d, esperando, "405618"), false);
  assert.equal(deveEnviarSozinho(d, { ...esperando, passo: 1 }, ""), false);
  assert.equal(deveEnviarSozinho(d, { ...esperando, ocupado: true }, ""), false);
  assert.equal(deveEnviarSozinho(escrever(vazias(), 0, "40561").digitos, esperando, ""), false);
});

test("nome: vazio e comprido não salvam, igual ao atual não tem o que salvar, e quem digita não perde o texto", () => {
  const estado = { temConta: true, nome: "Ana", nomeMaximo: 24 };
  assert.equal(problemaDoNome("   ", 24) === null, false);
  assert.equal(problemaDoNome("x".repeat(25), 24) === null, false);
  assert.equal(podeSalvarNome("Ana ", estado, false), false);
  assert.equal(podeSalvarNome("Bia", estado, false), true);
  assert.equal(podeSalvarNome("Bia", estado, true), false);
  assert.equal(podeSalvarNome("Bia", { ...estado, temConta: false }, false), false);
  assert.equal(textoDoCampo("Bi", "Ana", "Carla"), "Bi"); // o rascunho fica, com ou sem foco
  assert.equal(textoDoCampo("Bi", "Ana", "Ana"), "Bi");
  assert.equal(textoDoCampo("Ana", "Ana", "Carla"), "Carla");
  assert.equal(textoDoCampo("Carla ", "Ana", "Carla"), "Carla"); // era o que o app salvou
  assert.equal(textoDoCampo("Bi", "Ana", "Carla", false), "Carla"); // outra conta: o rascunho sai
  assert.equal(textoDoCampo("", null, "Ana"), "Ana");
  assert.equal(inicialDoNome(" émerson"), "É");
});

test("conta: a seção só some quando o motor não tem o módulo", () => {
  assert.equal(semModulo(new ErroDaPonte("indisponivel", "x")), true);
  assert.equal(semModulo(new ErroDaPonte("comando_desconhecido", "x")), true);
  assert.equal(semModulo(new ErroDaPonte("valor_invalido", "x")), false);
  assert.equal(semModulo(new Error("x")), false);
});

test("módulos de mentira: a tela abre o passo do código, salva o nome e recebe o aviso", async () => {
  const modulo = criarModulos(criarCanalFalso(MODULOS_FALSOS));
  const entrada = modulo<EstadoDaEntrada>("entrada");
  assert.equal((await entrada.obter()).passo, 1);
  const avisos: number[] = [];
  entrada.aoMudar((e) => avisos.push(e.passo));
  await entrada.acao("entrar");
  assert.deepEqual(avisos, [2]);

  const conta = modulo<EstadoDaMinhaConta>("minhaconta");
  assert.equal((await conta.obter()).temConta, true);
  let nome = "";
  conta.aoMudar((e) => { nome = e.nome; });
  await conta.acao("salvarNome", { nome: "  Bia " });
  assert.equal(nome, "Bia");
  await assert.rejects(conta.acao("salvarNome", { nome: "" }), (e) => /pelo menos uma letra/.test((e as Error).message));
});

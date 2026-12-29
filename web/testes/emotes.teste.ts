// O catálogo de emotes na página (spec 061): quem resolve um código, o que o menu mostra, a busca e as setas. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import { criarModulo } from "../src/modulo";
import { criarCanalFalso } from "../src/modulos-falsos/canal";
import { emotesDeExemplo, emotesFalso } from "../src/modulos-falsos/emotes";
import {
  acharEmote, buscarNoMenu, catalogo, definirCatalogo, emoteDoBotao, ligarCatalogo, proximoNoMenu, RESERVA, secoesDoMenu, urlDoEmote, type EmoteDaPagina, type EstadoDosEmotes,
} from "../src/telas/emotes-modelo";
import { limitarTexto, partirEmEmotes } from "../src/telas/reacoes-modelo";

const e = (nome: string, id: string, extra: Partial<EmoteDaPagina> = {}): EmoteDaPagina => ({ nome, id: id.padStart(32, "0"), estado: "ativo", pronto: true, animado: false, ...extra });
const estado = (globais: EmoteDaPagina[], ...grupos: EmoteDaPagina[][]): EstadoDosEmotes => ({ globais, grupos: grupos.map((emotes, i) => ({ id: `g${i}`, nome: `Grupo ${i}`, emotes })) });

test("emotes: o global manda, o bloqueado mostra o código e o retirado só vale nas mensagens", () => {
  const em = estado([e("a_a", "1"), e("bloq", "2", { estado: "bloqueado" }), e("velho", "3", { estado: "retirado" })], [e("bloq", "4"), e("a_a", "5")]);
  assert.equal(acharEmote("a_a", "5".padStart(32, "0"), em)?.id, "1".padStart(32, "0"), "o id da mensagem não tira o global");
  assert.equal(acharEmote("bloq", undefined, em), null, "bloqueado global: nem o do grupo toma o lugar");
  assert.equal(acharEmote("velho", undefined, em)?.id, "3".padStart(32, "0"));
  assert.deepEqual(secoesDoMenu(em).map((s) => s.emotes.map((x) => x.nome)), [["a_a"]], "nome global não se repete no grupo; retirado e bloqueado fora do menu");
});

test("emotes: dois grupos com o mesmo nome e imagens diferentes não são nenhum, salvo com o id da mensagem", () => {
  const um = e("festa", "a"), outro = e("festa", "b"), igual = e("bolo", "c");
  const em = estado([e("smug", "1")], [um, igual], [outro, igual]);
  assert.equal(acharEmote("festa", undefined, em), null);
  assert.equal(acharEmote("festa", outro.id, em)?.id, outro.id);
  assert.equal(acharEmote("festa", "9".repeat(32), em), null, "id que ninguém tem");
  assert.equal(acharEmote("bolo", undefined, em)?.id, igual.id, "a mesma imagem nos dois vale");
  assert.deepEqual(secoesDoMenu(em).flatMap((s) => s.emotes.map((x) => x.nome)), ["smug", "bolo", "bolo"], "o conflito sai dos dois menus");
});

test("emotes: sem grupo o menu é a lista de sempre; com grupos há seções e a busca", () => {
  const sem = secoesDoMenu(emotesDeExemplo(0));
  assert.equal(sem.length, 1);
  assert.equal(sem[0]!.emotes.length, RESERVA.globais.length);
  const tres = secoesDoMenu(emotesDeExemplo(3));
  assert.deepEqual(tres.map((s) => s.nome), ["Mumu", "Boteco", "Madrugada Ranked", "Filme de sexta"]);
  assert.deepEqual(buscarNoMenu(tres, "pipo").map((s) => [s.nome, s.emotes.map((x) => x.nome)]), [["Filme de sexta", ["pipoca"]]]);
  assert.deepEqual(buscarNoMenu(tres, ":SMUG:").map((s) => s.nome), ["Mumu"]);
  assert.deepEqual(buscarNoMenu(tres, "nada disso"), []);
});

test("emotes: as setas andam como sempre numa seção só e atravessam as seções", () => {
  assert.equal(proximoNoMenu([21], 7, 0, "ArrowDown"), 7);
  assert.equal(proximoNoMenu([10], 7, 4, "ArrowDown"), 4, "sem item embaixo, fica");
  assert.equal(proximoNoMenu([10], 7, 9, "ArrowRight"), 0);
  assert.equal(proximoNoMenu([10, 8], 7, 2, "ArrowDown"), 9, "linha de baixo, mesma coluna");
  assert.equal(proximoNoMenu([10, 8], 7, 9, "ArrowDown"), 12, "entra na outra seção na coluna em que estava");
  assert.equal(proximoNoMenu([10, 2], 7, 9, "ArrowDown"), 11, "linha curta: cai no último");
  assert.equal(proximoNoMenu([10, 8], 7, 12, "ArrowUp"), 9);
  assert.equal(proximoNoMenu([10, 8], 7, 0, "ArrowUp"), 0);
  assert.equal(proximoNoMenu([10, 8], 7, 3, "Enter"), null);
});

test("emotes: o módulo troca o catálogo e o texto passa a ser lido por ele", async () => {
  try {
    await ligarCatalogo(criarModulo(criarCanalFalso({ emotes: { estado: () => estado([e("novo", "1")]) } }), "emotes"));
    assert.deepEqual(partirEmEmotes(":novo: :smug: 10:30:45").map((p) => p.emote), ["novo", null], "o que saiu do catálogo vira texto");
    assert.equal(limitarTexto("a".repeat(137) + ":novo:"), "a".repeat(137));
    assert.equal(emoteDoBotao()?.nome, "novo", "sem o smug, o primeiro do menu");
    assert.equal(urlDoEmote(catalogo().globais[0]!), `/emotes/${"1".padStart(32, "0")}/p`);
    definirCatalogo({ globais: null } as unknown as EstadoDosEmotes);
    assert.equal(catalogo().globais[0]!.nome, "novo", "resposta torta não apaga o que valia");
  } finally { definirCatalogo(RESERVA); }
  assert.equal(urlDoEmote(RESERVA.globais[0]!, true), "/arte/emote-smug-anim-pequeno.png");
  assert.equal(emotesFalso.estado().grupos.length, 0);
});

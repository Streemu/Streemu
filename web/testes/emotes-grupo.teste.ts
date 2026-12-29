// Os emotes do grupo na página (spec 061, E6): o que o cartão mostra, o nome que serve, o menu de cada emote, o módulo de mentira e o conversor igual ao do painel. Rodam com `npm test`.
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
import { criarModulo } from "../src/modulo";
import { criarCanalFalso } from "../src/modulos-falsos/canal";
import { emotesDoGrupoDeExemplo, emotesDoGrupoFalso } from "../src/modulos-falsos/emotesgrupo";
import {
  cheio, daPagina, enviarEmote, erroDoNome, itensDoMenu, linhaDoCartao, nomesEmUso, outroGrupoComONome, vidaDaFonte, type EstadoDosEmotesDoGrupo, type Resposta,
} from "../src/telas/emotes-grupo-modelo";
import { painelPedido, pedidoAtendido, pedirPainelDosEmotes, aoPedirPainel, PRAZO_DO_PEDIDO_MS } from "../src/telas/emotes-grupo-pedido";
import { RESERVA, type EstadoDosEmotes } from "../src/telas/emotes-modelo";

const imagem = { g: new Uint8Array([1]), p: new Uint8Array([2]), quadros: 1, ms: 0 };
const de = (cena: Parameters<typeof emotesDoGrupoDeExemplo>[0]) => emotesDoGrupoDeExemplo(cena).grupos;

test("emotes do grupo: o cartão não mostra nada sem o recurso, e diz o que dá para fazer quando está vazio", () => {
  assert.deepEqual(linhaDoCartao(undefined), { tipo: "nada" });
  assert.deepEqual(linhaDoCartao(de("sem")["g1"]), { tipo: "nada" });
  assert.deepEqual(linhaDoCartao({ situacao: "carregando", nome: "x" }), { tipo: "nada" });
  assert.deepEqual(linhaDoCartao(de("erro")["g1"]), { tipo: "falha" });
  assert.deepEqual(linhaDoCartao(de("vazio")["g1"]), { tipo: "vazio", adicionar: true });
  assert.deepEqual(linhaDoCartao(de("vazio")["g2"]), { tipo: "vazio", adicionar: false });
});

// a falha é o app que diz (só num grupo que já respondeu); lista ausente sozinha não é falha
test("emotes do grupo: sem a situação de falha, grupo sem lista não mostra nada", () => {
  assert.deepEqual(linhaDoCartao({ situacao: "pronta", nome: "x" }), { tipo: "nada" });
  assert.deepEqual(linhaDoCartao({ situacao: "falha", nome: "x" }), { tipo: "falha" });
});

test("emotes do grupo: cinco miniaturas, das mais novas, a contagem e o ponto só para o dono", () => {
  const meu = linhaDoCartao(de("normal")["g1"]), outro = linhaDoCartao(de("normal")["g2"]);
  if (meu.tipo !== "emotes" || outro.tipo !== "emotes") throw new Error("os dois cartões têm emotes");
  assert.equal(meu.miniaturas.length, 5);
  assert.equal(meu.miniaturas[0]!.id, de("normal")["g1"]!.emotes!.at(-1)!.id);
  assert.deepEqual([meu.quantos, meu.limite, meu.novos], [11, 50, 2], "o bloqueado não ocupa vaga");
  assert.equal(outro.novos, 0);
  assert.equal(cheio(de("cheio")["g1"]!), true);
  assert.equal(cheio(de("normal")["g1"]!), false);
  const g = de("cheio")["g1"]!;
  assert.equal(g.emotes!.length, 51);
  const linha = linhaDoCartao(g);
  assert.equal(linha.tipo === "emotes" && linha.quantos, 50);
  assert.equal(cheio({ ...g, emotes: g.emotes!.filter((e) => e.estado !== "ativo" || e.nome !== g.emotes![0]!.nome) }), false, "49 ativos e um bloqueado");
});

test("emotes do grupo: sem saber quem enviou, o menu não inventa que a pessoa saiu", () => {
  const dono = de("normal")["g1"]!;
  const semNome = { ...dono.emotes![1]!, por: null };
  assert.deepEqual(itensDoMenu(dono, semNome).filter((i) => i.separador !== true).map((i) => i.rotulo), ["Renomear", "Remover", "Impedir de adicionar", "Denunciar"]);
});

test("emotes do grupo: o nome vale pelas regras, sem repetir o da Mumu nem o do grupo", () => {
  const g = de("normal")["g1"]!;
  const em: EstadoDosEmotes = { globais: RESERVA.globais, grupos: [{ id: "g2", nome: "Família", emotes: [{ nome: "novidade", id: "9".repeat(32), estado: "ativo", pronto: true, animado: false }] }] };
  assert.equal(erroDoNome("dancinha", g, undefined, em), null);
  assert.ok(/nome/i.test(erroDoNome("", g, undefined, em)!));
  assert.ok(erroDoNome("A", g, undefined, em) !== null);
  assert.ok(erroDoNome("1abc", g, undefined, em) !== null);
  assert.ok(erroDoNome("festa", g, undefined, em) !== null, "já existe no grupo");
  assert.equal(erroDoNome("festa", g, g.emotes![0]!.id, em), null, "renomear para o próprio nome");
  assert.ok(/Mumu/.test(erroDoNome(RESERVA.globais[0]!.nome, g, undefined, em)!));
  assert.ok(nomesEmUso(g, undefined, em).has("bolo"));
  assert.equal(outroGrupoComONome("novidade", "g1", em), "Família");
  assert.equal(outroGrupoComONome("novidade", "g2", em), null);
});

test("emotes do grupo: o menu é o da pessoa (dono, autor ou nenhum dos dois)", () => {
  const rotulos = (itens: ReturnType<typeof itensDoMenu>) => itens.filter((i) => i.separador !== true).map((i) => i.id ?? i.rotulo);
  const dono = de("normal")["g1"]!, outro = de("normal")["g2"]!;
  const [meu, doTeteu] = dono.emotes!;
  assert.deepEqual(rotulos(itensDoMenu(dono, meu!)), ["renomear", "remover"]);
  assert.deepEqual(rotulos(itensDoMenu(dono, doTeteu!)), ["renomear", "remover", "Adicionado por Teteu", "impedir", "denunciar"]);
  const doImpedido = dono.emotes!.find((e) => e.porId === "c")!;
  assert.deepEqual(rotulos(itensDoMenu(dono, doImpedido)).includes("permitir"), true);
  assert.deepEqual(rotulos(itensDoMenu(outro, outro.emotes!.find((e) => !e.meu)!)), ["denunciar"]);
  assert.deepEqual(rotulos(itensDoMenu(outro, outro.emotes!.find((e) => e.meu)!)), ["renomear", "remover"]);
});

test("emotes do grupo: só o que está pronto e ativo se anima", () => {
  const e = de("normal")["g1"]!.emotes![0]!;
  assert.equal(daPagina({ ...e, quadros: 4, ms: 100 }).animado, true);
  assert.equal(daPagina({ ...e, quadros: 4, ms: 100, pronto: false }).animado, false);
  assert.equal(daPagina({ ...e, estado: "bloqueado" }).pronto, false);
});

test("emotes do grupo: o módulo de mentira muda a lista como o app", async () => {
  const m = criarModulo<EstadoDosEmotesDoGrupo>(criarCanalFalso({ emotesgrupo: emotesDoGrupoFalso }), "emotesgrupo");
  const vistos: EstadoDosEmotesDoGrupo[] = [];
  m.aoMudar((e) => vistos.push(e));
  const antes = (await m.obter()).grupos["g1"]!.emotes!.length;
  assert.deepEqual(await enviarEmote((acao, d) => m.acao<Resposta>(acao, d), "g1", "repetido", imagem), { ok: false, erro: "emote_nome_usado", texto: "Já existe um emote com esse nome. Escolha outro." });
  await enviarEmote((acao, d) => m.acao<Resposta>(acao, d), "g1", "dancinha", imagem);
  assert.equal(vistos.at(-1)!.grupos["g1"]!.emotes!.length, antes + 1);
  const id = vistos.at(-1)!.grupos["g1"]!.emotes![0]!.id;
  await m.acao("remover", { grupo: "g1", id });
  assert.equal(vistos.at(-1)!.grupos["g1"]!.emotes!.length, antes);
  await m.acao("permitir", { grupo: "g1", todos: false });
  assert.equal(vistos.at(-1)!.grupos["g1"]!.todos, false);
});

// fechar o painel no meio e começar outro envio: o fim do primeiro não limpa nem mistura as partes do segundo
test("emotes do grupo: dois envios ao mesmo tempo, cada um com as suas partes", async () => {
  const m = criarModulo<EstadoDosEmotesDoGrupo>(criarCanalFalso({ emotesgrupo: emotesDoGrupoFalso }), "emotesgrupo");
  const antes = (await m.obter()).grupos["g1"]!.emotes!.length;
  const feitos: { acao: string; envio: string }[] = [];
  let solta = (): void => {};
  const trava = new Promise<void>((ok) => { solta = ok; });
  const pedir = (segurar: boolean) => async (acao: string, d: object): Promise<Resposta> => {
    if (segurar && acao === "enviar") await trava; // as partes do primeiro já chegaram; o pedido dele fica para depois do segundo inteiro
    feitos.push({ acao, envio: String((d as { envio?: unknown }).envio) });
    return m.acao<Resposta>(acao, d);
  };
  const primeiro = enviarEmote(pedir(true), "g1", "um", imagem);
  const segundo = await enviarEmote(pedir(false), "g1", "dois", imagem);
  solta();
  assert.equal(segundo.ok, true);
  assert.equal((await primeiro).ok, true);
  assert.ok(feitos[0]!.envio !== "undefined" && new Set(feitos.map((f) => f.envio)).size === 2, "um id por envio");
  assert.equal((await m.obter()).grupos["g1"]!.emotes!.length, antes + 2);
});

test("emotes do grupo: os quadros da imagem são fechados quando a fonte sai, nunca no meio de uma conversão", async () => {
  let fechados = 0;
  const quadros = [{ close: () => { fechados++; } }, { close: () => { fechados++; } }];
  const vida = vidaDaFonte(quadros);
  let solta = (): void => {};
  const conversao = vida.usar(() => new Promise<void>((ok) => { solta = ok; }));
  vida.largar();
  assert.equal(fechados, 0, "a conversão ainda os usa");
  solta();
  await conversao;
  assert.equal(fechados, 2);
  vida.largar();
  assert.equal(fechados, 2, "uma vez só");
  const parada = vidaDaFonte(quadros);
  await parada.usar(async () => {});
  assert.equal(fechados, 2, "fonte que ainda vale fica aberta");
  parada.largar();
  assert.equal(fechados, 4);
});

test("emotes do grupo: o Ver da central espera a tela Grupos, e vence", () => {
  let avisado = 0;
  const parar = aoPedirPainel(() => { avisado++; });
  pedirPainelDosEmotes("g1", 1000);
  assert.equal(avisado, 1);
  assert.equal(painelPedido(1001), "g1");
  assert.equal(painelPedido(1000 + PRAZO_DO_PEDIDO_MS), null);
  pedidoAtendido();
  assert.equal(painelPedido(1001), null);
  parar();
});

// o npm test roda de dentro de web/; o painel vem por outro PR e, quando os dois estiverem no repositório, o conversor tem de ser o mesmo
test("emotes do grupo: o conversor é igual ao do painel", () => {
  const ler = (p: string): string => readFileSync(p, "utf8").replace(/\r\n/g, "\n");
  let painel: string;
  try { painel = ler("../painel/public/emotes-conversor.js"); } catch { return; } // ainda sem o painel neste branch
  assert.equal(ler("src/emotes-conversor.js"), painel);
});

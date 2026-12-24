// Testes do fichário de cartas (T1/T2) sem navegador: a paginação por largura (9 ou 18 bolsos), a ordem e o que entra (verso, especial anônima, secreta fora), as molduras que a pessoa pode pôr, o teclado
// e a escada de tamanhos da carta. A tela com DOM é conferida pela prova no navegador e pelas fotos. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import type { InsigniaDoPerfil, InsigniaQueFalta } from "../src/contrato";
import { enderecoDaCamada } from "../src/carta-imagem";
import {
  LARGURA_PARA_DUAS_FOLHAS, POR_FOLHA, TAMANHOS_DA_CARTA, andarDeVista, bolsosDoFichario, bolsosPorVista, destinoDoFoco, filtrarFaltando, folhasDaVista, folhasPorVista, larguraDoBolso, molduraLiberadas, ordenarObtidas,
  largurasSoltaveis, tamanhoDaCarta, teclaDeVista, totalDeVistas, vistaDoItem, vistaValida,
} from "../src/fichario-modelo";

const carta = (id: string, nivel = 1): InsigniaDoPerfil => ({ id, nome: id, raridade: "comum", arte: null, nivel, moldura: null });
const lista = (n: number): InsigniaDoPerfil[] => Array.from({ length: n }, (_, k) => carta(`i${k + 1}`));

test("largura estreita = uma folha (9 bolsos); larga = duas (18), com a lombada no meio", () => {
  assert.equal(folhasPorVista(LARGURA_PARA_DUAS_FOLHAS - 1), 1);
  assert.equal(bolsosPorVista(LARGURA_PARA_DUAS_FOLHAS - 1), 9);
  assert.equal(folhasPorVista(LARGURA_PARA_DUAS_FOLHAS), 2);
  assert.equal(bolsosPorVista(1400), 18);
  assert.equal(folhasPorVista(Number.NaN), 1, "medida inválida não abre duas folhas");
  assert.equal(folhasPorVista(0), 1);
});

test("a largura do bolso ainda fechado: limitada pela altura ou pela largura, nunca negativa", () => {
  assert.ok(Math.abs(larguraDoBolso(1600, 828) - 169.6) < 0.1, "a altura manda: 800 x 0,75 x 0,848 / 3");
  assert.ok(Math.abs(larguraDoBolso(764, 5000) - 169.6) < 0.1, "a largura manda, uma folha");
  assert.ok(Math.abs(larguraDoBolso(1364, 5000) - 169.6) < 0.1, "a largura manda, duas folhas");
  assert.equal(larguraDoBolso(0, 0), 0);
});

test("quantas vistas: 9 por folha, 18 por par; o fichário vazio ainda tem uma", () => {
  assert.equal(totalDeVistas(0, 1), 1);
  assert.equal(totalDeVistas(9, 1), 1);
  assert.equal(totalDeVistas(10, 1), 2);
  assert.equal(totalDeVistas(18, 2), 1);
  assert.equal(totalDeVistas(19, 2), 2);
  assert.equal(totalDeVistas(27, 1), 3);
  assert.equal(totalDeVistas(27, 2), 2);
});

test("as folhas da vista cortam de 9 em 9, na ordem, sempre com o número de folhas pedido", () => {
  const itens = lista(20).map((i) => i.id);
  assert.deepEqual(folhasDaVista(itens, 0, 1), [itens.slice(0, 9)]);
  assert.deepEqual(folhasDaVista(itens, 1, 1), [itens.slice(9, 18)]);
  assert.deepEqual(folhasDaVista(itens, 2, 1), [itens.slice(18, 20)]);
  assert.deepEqual(folhasDaVista(itens, 0, 2), [itens.slice(0, 9), itens.slice(9, 18)]);
  assert.deepEqual(folhasDaVista(itens, 1, 2), [itens.slice(18, 20), []], "a segunda folha da última vista vem vazia");
});

test("a vista de um item e o limite das vistas (a lista que encolhe não deixa a vista além do fim)", () => {
  assert.equal(vistaDoItem(0, 1), 0);
  assert.equal(vistaDoItem(8, 1), 0);
  assert.equal(vistaDoItem(9, 1), 1);
  assert.equal(vistaDoItem(17, 2), 0);
  assert.equal(vistaDoItem(18, 2), 1);
  assert.equal(vistaValida(5, 2), 1);
  assert.equal(vistaValida(-3, 2), 0);
  assert.equal(andarDeVista(0, -1, 3), 0);
  assert.equal(andarDeVista(1, 1, 3), 2);
  assert.equal(andarDeVista(2, 1, 3), 2);
});

test("ao alargar a janela a carta continua à vista: o primeiro bolso visível decide a nova vista", () => {
  // na vista 3 de uma folha o primeiro bolso é o 27; com duas folhas ele está na vista 1 (18 a 35)
  assert.equal(vistaDoItem(3 * POR_FOLHA, 2), 1);
  // e ao estreitar, da vista 1 de duas folhas (primeiro bolso 18) para uma folha: a vista 2
  assert.equal(vistaDoItem(1 * 2 * POR_FOLHA, 1), 2);
});

test("todas lado a lado, sem divisão: primeiro as da conta na ordem do fichário, depois o verso do que falta", () => {
  const obtidas = ordenarObtidas(lista(4), ["i3", "i1"]);
  const faltando: InsigniaQueFalta[] = [{ id: "f1", nome: "Falta 1", dica: null }, { id: "especial-1", dica: null }];
  const b = bolsosDoFichario(obtidas, faltando);
  assert.deepEqual(b.map((x) => `${x.tipo}:${x.id}`), ["obtida:i3", "obtida:i1", "obtida:i2", "obtida:i4", "falta:f1", "falta:especial-1"]);
});

test("a especial que falta fica anônima (sem nome) e a secreta não obtida não entra, mesmo que o app a mande", () => {
  const f = filtrarFaltando([{ id: "especial-1", dica: null }, { id: "segredo", nome: "Segredo", dica: "x", secreta: true }, { id: "i1", nome: "Já tenho", dica: null }, { id: "f2", nome: "F2", dica: null }], lista(2));
  const b = bolsosDoFichario(lista(2), f);
  assert.deepEqual(b.filter((x) => x.tipo === "falta").map((x) => x.id), ["especial-1", "f2"]);
  const especial = b.find((x) => x.id === "especial-1");
  assert.equal(especial?.tipo === "falta" ? especial.falta.nome : "tem nome", undefined);
});

test("o fichário de um amigo não tem verso: só o que ele tem", () => {
  assert.equal(bolsosDoFichario(lista(3), []).every((x) => x.tipo === "obtida"), true);
});

test("a ordem do fichário continua valendo na paginação: a que a pessoa pôs na frente aparece na primeira folha", () => {
  const todas = lista(12);
  const ordem = ["i12", ...todas.slice(0, 11).map((i) => i.id)];
  const b = bolsosDoFichario(ordenarObtidas(todas, ordem), []);
  const [primeira, segunda] = folhasDaVista(b, 0, 2);
  assert.equal(primeira?.[0]?.id, "i12");
  assert.equal(primeira?.length, 9);
  assert.equal(segunda?.length, 3);
});

test("molduras: só as já alcançadas (1 até o nível); nunca as futuras", () => {
  assert.deepEqual(molduraLiberadas(0), []);
  assert.deepEqual(molduraLiberadas(3), [1, 2, 3]);
  assert.equal(molduraLiberadas(12).length, 12);
  assert.equal(molduraLiberadas(40).length, 17, "o teto é o nível 17");
  assert.deepEqual(molduraLiberadas(Number.NaN), []);
  assert.deepEqual(molduraLiberadas(-4), []);
  assert.deepEqual(molduraLiberadas(2.9), [1, 2]);
});

test("teclado: setas andam na grade 3x3, Home e End vão às pontas, e o foco nunca sai da vista", () => {
  assert.equal(destinoDoFoco("ArrowRight", 0, 9), 1);
  assert.equal(destinoDoFoco("ArrowLeft", 4, 9), 3);
  assert.equal(destinoDoFoco("ArrowDown", 1, 9), 4);
  assert.equal(destinoDoFoco("ArrowUp", 4, 9), 1);
  assert.equal(destinoDoFoco("ArrowDown", 8, 9), 8);
  assert.equal(destinoDoFoco("ArrowUp", 0, 9), 0);
  assert.equal(destinoDoFoco("Home", 5, 18), 0);
  assert.equal(destinoDoFoco("End", 5, 18), 17);
  assert.equal(destinoDoFoco("a", 5, 9), null);
  assert.equal(destinoDoFoco("ArrowRight", 0, 0), null);
});

test("teclado: a seta lateral na ponta e PageUp/PageDown passam de página", () => {
  assert.equal(teclaDeVista("ArrowRight", "fim"), 1);
  assert.equal(teclaDeVista("ArrowLeft", "inicio"), -1);
  assert.equal(teclaDeVista("ArrowRight", "meio"), 0);
  assert.equal(teclaDeVista("ArrowLeft", "fim"), 0);
  assert.equal(teclaDeVista("PageDown", "meio"), 1);
  assert.equal(teclaDeVista("PageUp", "meio"), -1);
  assert.equal(teclaDeVista("ArrowDown", "fim"), 0);
});

test("a carta é assada no menor tamanho da escada que cobre o que a tela mostra, com a densidade", () => {
  assert.equal(tamanhoDaCarta(100, 1), TAMANHOS_DA_CARTA[0]);
  assert.equal(tamanhoDaCarta(100, 1.5), 192);
  assert.equal(tamanhoDaCarta(140, 1.25), 192);
  assert.equal(tamanhoDaCarta(200, 1), 256);
  assert.equal(tamanhoDaCarta(900, 2), 384, "acima da escada vale o maior");
  assert.equal(tamanhoDaCarta(0, 1), 128);
});

test("trocar de carta na ênfase não cancela a imagem que a grade usa (GRANDE no degrau de 384 da grade)", () => {
  assert.deepEqual(largurasSoltaveis(256, 384, 1024), [384, 1024]);
  assert.deepEqual(largurasSoltaveis(384, 384, 1024), [1024], "tela 200% ou janela grande: a grande é a da grade");
  assert.deepEqual(largurasSoltaveis(384, 384, 384), [], "tudo coincide com a grade: nada a cancelar");
  assert.deepEqual(largurasSoltaveis(256, 384, 384), [384], "nítida igual à grande: cancela uma vez só");
});

test("a camada só é pedida em /insignia/<id>/<arquivo> comum ou como imagem em data:", () => {
  assert.equal(enderecoDaCamada("mumu-shiny", "fundo.webp"), "/insignia/mumu-shiny/fundo.webp");
  assert.equal(enderecoDaCamada("mumu-shiny", "../x.webp"), null);
  assert.equal(enderecoDaCamada("MUMU", "fundo.webp"), null);
  assert.equal(enderecoDaCamada("mumu-shiny", "https://fora.example/a.png"), null);
  assert.equal(enderecoDaCamada("mumu-shiny", "data:text/html;base64,AAA"), null);
  assert.ok(enderecoDaCamada("mumu-shiny", "data:image/png;base64,AAA")?.startsWith("data:image/png"));
});

test("fila de imagens: o pedido urgente de um que estava na fila como baixa vira normal e sai antes dos outros", async () => {
  // sem DOM o assar falha na hora (a imagem sai nula): o que se confere é a ORDEM em que a fila atende
  (globalThis as unknown as { window: unknown }).window = { requestIdleCallback: (f: () => void) => { setTimeout(f, 0); return 0; } };
  const { criarFabricaDeCartas } = await import("../src/carta-imagem");
  const fabrica = criarFabricaDeCartas(() => undefined);
  const ordem: string[] = [];
  const pedido = (id: string) => ({ id, camadas: [], solo: true, arte: null, largura: 64 });
  const espera = (id: string, prio: boolean | "baixa" = false) => fabrica.obter(pedido(id), prio).then(() => { ordem.push(id); });
  fabrica.pedir(pedido("ocupa")); // já começa a ser assado: a fila fica atrás dele
  const todas = [espera("ocupa")];
  fabrica.pedir(pedido("palpite"), "baixa");
  todas.push(espera("palpite", "baixa"));
  fabrica.pedir(pedido("palpite"), true); // o aperto no bolso: é o primeiro da fila e deixa de ser baixa
  fabrica.pedir(pedido("miniatura"));
  todas.push(espera("miniatura"));
  fabrica.pedir(pedido("fundo"), "baixa");
  todas.push(espera("fundo", "baixa"));
  fabrica.pedir(pedido("outra"));
  todas.push(espera("outra"));
  await Promise.all(todas);
  assert.deepEqual(ordem, ["ocupa", "palpite", "miniatura", "outra", "fundo"]);
});

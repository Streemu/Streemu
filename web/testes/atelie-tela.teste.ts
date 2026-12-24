import assert from "node:assert/strict";
import test from "node:test";
import "./atelie-guia.teste"; // entra no `npm test` por aqui
import {
  ABAS, acaoDaPeca, acaoDoNome, caminhoDaPeca, comPeca, contadorDoNome, desfazerDe, destinoNaGrade, estadoDaPeca, fraseDosFaltantes, mesmaVestimenta, novidades, pecasDoLugar, planoDoConjunto, planosDosConjuntos, valorEmUso,
  ficharioNaAba, fraseDeComoGanhar, levarAProva, temAPeca, type Vestimenta,
} from "../src/atelie-modelo";
import { CONJUNTOS, type ItemDoCatalogo } from "../src/enfeites-catalogo";
import { contadorDaFila, embrulhoAbreSozinho, ESTADO_INICIAL, fagulhas, filaDeEmbrulhos, proximo, temposDoEmbrulho, tocar } from "../src/embrulho-modelo";

const item = (id: string, extra: Partial<ItemDoCatalogo> = {}): ItemDoCatalogo => ({ id, raridade: "comum", ganho: "sorteio", preco: 40, tem: false, ...extra });
const CATALOGO: ItemDoCatalogo[] = [
  item("capa-couro", { ganho: "livre", preco: null, tem: true }), item("capa-vitral", { raridade: "rara", preco: 180 }), item("capa-matelasse", { ganho: "nivel:6", preco: null }),
  item("bolso-liso", { ganho: "livre", preco: null, tem: true }), item("bolso-vitral", { raridade: "rara", preco: 180, tem: true }), item("bolso-horizonte", { raridade: "unica", preco: null }),
  item("pingente-vitral", { ganho: "insignia:mumu-guardia", raridade: "rara", preco: null }), item("placa-vitral", { raridade: "rara", preco: 180 }),
  item("fonte-padrao", { ganho: "livre", preco: null, tem: true }), item("efeito-estelar", { ganho: "acabamentos:3", preco: null }),
];
const VAZIA: Vestimenta = { visual: {}, nome: {} };
const nome = (id: string): string | null => (id === "mumu-guardia" ? "Mumu guardiã" : null);

test("as abas cobrem os lugares e a secreta que a pessoa não tem não aparece", () => {
  assert.deepEqual(ABAS.flatMap((a) => a.lugares), ["capa", "bolso", "pingente", "fonte", "efeito", "placa"]);
  assert.deepEqual(pecasDoLugar(CATALOGO, "bolso").map((p) => p.valor), ["liso", "vitral"]);
  assert.deepEqual(pecasDoLugar([...CATALOGO, item("bolso-horizonte", { raridade: "unica", tem: true })], "bolso").length >= 2, true);
  assert.deepEqual(pecasDoLugar(CATALOGO, "capa").map((p) => p.valor), ["couro", "matelasse", "vitral"]); // a ordem é a da tela (NOMES)
});

test("o valor em uso cai no padrão quando ausente ou desconhecido, e comPeca não mexe no original", () => {
  assert.equal(valorEmUso("capa", VAZIA), "couro");
  assert.equal(valorEmUso("placa", { visual: {}, nome: { placa: "zzz" } }), "nenhuma");
  const v = comPeca(VAZIA, "capa", "vitral");
  assert.equal(v.visual.tipo, "vitral");
  assert.deepEqual(VAZIA.visual, {});
  assert.deepEqual(comPeca(v, "capa", "couro").visual, {});
  assert.deepEqual(comPeca(VAZIA, "efeito", "neon").nome, { efeito: "neon" });
  assert.equal(comPeca(VAZIA, "capa", "<x>"), VAZIA);
  assert.ok(mesmaVestimenta(VAZIA, { visual: {}, nome: { fonte: "padrao" } }));
});

test("o caminho diz como ganhar em poucas palavras e só nomeia insígnia conhecida", () => {
  const c = (ganho: string, preco: number | null = null) => caminhoDaPeca({ tem: false, ganho, preco }, nome);
  assert.deepEqual(c("nivel:8"), { texto: "Nível 8", retalho: false });
  assert.deepEqual(c("acabamentos:2"), { texto: "2 especiais", retalho: false });
  assert.deepEqual(c("acabamentos:1"), { texto: "1 especial", retalho: false });
  assert.deepEqual(c("insignia:mumu-guardia"), { texto: "Com a Mumu guardiã", retalho: false });
  assert.deepEqual(c("insignia:mumu-secreta"), { texto: "Com uma insígnia", retalho: false });
  assert.deepEqual(c("sorteio", 80), { texto: "80", retalho: true });
  assert.equal(caminhoDaPeca({ tem: true, ganho: "nivel:1", preco: null }, nome), null);
});

test("o botão do pé: usar, em uso, costurar, faltam ou só o caminho", () => {
  const peca = (lugar: "capa" | "bolso", valor: string) => pecasDoLugar(CATALOGO, lugar).find((p) => p.valor === valor)!;
  assert.deepEqual(acaoDaPeca(peca("bolso", "vitral"), VAZIA, 0, nome), { tipo: "usar" });
  assert.deepEqual(acaoDaPeca(peca("capa", "couro"), VAZIA, 0, nome), { tipo: "emUso" });
  assert.deepEqual(acaoDaPeca(peca("capa", "vitral"), VAZIA, 200, nome), { tipo: "costurar", preco: 180 });
  assert.deepEqual(acaoDaPeca(peca("capa", "vitral"), VAZIA, 145, nome), { tipo: "faltam", quanto: 35, preco: 180 });
  assert.equal(fraseDosFaltantes(35), "Faltam 35 retalhos");
  assert.equal(fraseDosFaltantes(1), "Falta 1 retalho");
  assert.deepEqual(acaoDaPeca(peca("capa", "matelasse"), VAZIA, 999, nome), { tipo: "caminho", caminho: { texto: "Nível 6", retalho: false } });
  assert.equal(estadoDaPeca(peca("capa", "couro"), VAZIA), "uso");
  assert.equal(estadoDaPeca(peca("bolso", "vitral"), VAZIA), "tem");
  assert.equal(estadoDaPeca(peca("capa", "vitral"), VAZIA), "falta");
});

test("vestir um conjunto põe só o que a pessoa tem e conta X de Y", () => {
  const vitral = CONJUNTOS.find((c) => c.id === "vitral")!;
  const p = planoDoConjunto(vitral, CATALOGO, VAZIA);
  assert.equal(p.total, 4);
  assert.equal(p.tem, 1);
  assert.deepEqual(p.alvo.visual, { bolso: "vitral" });
  assert.ok(p.muda);
  assert.equal(planoDoConjunto(vitral, CATALOGO, p.alvo).muda, false);
  assert.ok(planosDosConjuntos(CATALOGO, VAZIA).every((x) => x.total > 0));
});

test("desfazer guarda só o que mudou e o nome vai ao relay com null no padrão", () => {
  assert.equal(desfazerDe(VAZIA, VAZIA), null);
  assert.deepEqual(desfazerDe(VAZIA, comPeca(VAZIA, "bolso", "vitral")), { visual: {}, nome: null });
  assert.deepEqual(desfazerDe(VAZIA, comPeca(VAZIA, "efeito", "neon")), { visual: null, nome: {} });
  assert.deepEqual(acaoDoNome({ efeito: "neon" }), { acao: "nome", fonte: null, efeito: "neon", placa: null });
});

test("novidades por aba, contador perto do fim e setas na grade", () => {
  const n = novidades({ novos: ["placa-vitral", "capa-vitral", "desconhecido"] });
  assert.deepEqual([...n.porAba].sort(), ["capa", "nome"]);
  assert.equal(contadorDoNome("abc", 24), null);
  assert.equal(contadorDoNome("abcdefghijklmnopqr", 24), "18/24");
  assert.equal(destinoNaGrade("ArrowRight", 4, 5, 3), 0);
  assert.equal(destinoNaGrade("ArrowDown", 1, 5, 3), 4);
  assert.equal(destinoNaGrade("ArrowDown", 4, 5, 3), 4);
  assert.equal(destinoNaGrade("End", 0, 5, 3), 4);
  assert.equal(destinoNaGrade("a", 0, 5, 3), null);
});

test("a fila do embrulho ignora o desconhecido e o repetido e anda um por vez", () => {
  const fila = filaDeEmbrulhos(["capa-vitral", "capa-vitral", "xx-yy", "bolso-neon", "placa-vitral"], CATALOGO);
  assert.deepEqual(fila.map((e) => e.id), ["capa-vitral", "placa-vitral"]);
  assert.equal(fila[0]!.nome, "Vitral");
  assert.equal(contadorDaFila(0, 2), "1 de 2");
  assert.equal(contadorDaFila(0, 1), null);
  assert.equal(tocar(ESTADO_INICIAL).fase, "abrindo");
  assert.equal(tocar(tocar(ESTADO_INICIAL)).fase, "aberto");
  assert.deepEqual(proximo({ indice: 0, fase: "aberto" }, 2), { indice: 1, fase: "fechado" });
  assert.equal(proximo({ indice: 1, fase: "aberto" }, 2), null);
});

test("os tempos cabem em 1,4 s, a ultrarara é a mais rica, o leve é um fade e a live não abre sozinha", () => {
  for (const r of ["comum", "incomum", "rara", "ultrarara", "unica"] as const) {
    const t = temposDoEmbrulho(r, false);
    assert.ok(t.total <= 1400, r);
    assert.ok(t.atrasoDoPano + t.pano <= t.total, r);
  }
  assert.ok(temposDoEmbrulho("comum", false).total < temposDoEmbrulho("ultrarara", false).total);
  assert.equal(temposDoEmbrulho("comum", false).fagulhas, 0);
  assert.equal(temposDoEmbrulho("ultrarara", false).som, "apresentarUltra");
  assert.equal(temposDoEmbrulho("ultrarara", true).pano, 0);
  assert.equal(fagulhas(16).length, 16);
  assert.equal(fagulhas(99).length, 24);
  assert.equal(embrulhoAbreSozinho(true, false), false);
  assert.equal(embrulhoAbreSozinho(false, true), false);
  assert.equal(embrulhoAbreSozinho(false, false), true);
});

test("a aba diz se o fichário fica aberto, e a peça sem preço diz como chega", () => {
  assert.deepEqual(ABAS.map((a) => ficharioNaAba(a.id)), [false, true, false, null, false]);
  assert.equal(fraseDeComoGanhar("nivel:8", nome), "Chega no nível 8");
  assert.equal(fraseDeComoGanhar("acabamentos:2", nome), "Libere 2 especiais");
  assert.equal(fraseDeComoGanhar("insignia:mumu-guardia", nome), "Vem com a Mumu guardiã");
  assert.equal(fraseDeComoGanhar("insignia:x", nome), "Vem com uma insígnia");
  assert.equal(fraseDeComoGanhar("sorteio", nome), "Pode vir num embrulho");
});

test("usar grava tudo o que está em prova e a pessoa tem; o que não tem volta ao em uso", () => {
  const atual: Vestimenta = { visual: { nome: "Meu", cor: "menta" }, nome: {} };
  let prova = comPeca(atual, "bolso", "vitral"); // tem
  prova = comPeca(prova, "capa", "vitral"); // não tem
  prova = comPeca(prova, "placa", "vitral"); // não tem
  prova = comPeca(prova, "fonte", "padrao"); // nada muda
  const grava = levarAProva(prova, atual, atual, (lugar, valor) => temAPeca(CATALOGO, lugar, valor));
  assert.deepEqual(grava, comPeca(atual, "bolso", "vitral"));
  // sem filtro (a prova continua depois de gravar outra coisa): o resto acompanha a base
  const base: Vestimenta = { visual: { nome: "Outro" }, nome: {} };
  assert.deepEqual(levarAProva(prova, atual, base), comPeca(comPeca(comPeca(base, "bolso", "vitral"), "capa", "vitral"), "placa", "vitral"));
  // tirar uma peça (voltar ao padrão) também é prova, e o padrão é de todo mundo
  const vestido = comPeca(atual, "bolso", "vitral");
  assert.deepEqual(levarAProva(comPeca(vestido, "bolso", "liso"), vestido, vestido, (l, v) => temAPeca([], l, v)), atual);
});

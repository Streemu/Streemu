// O palco das lives: gestos, volume, envio por quadro, teclas, textos e o app de mentira. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import { criarModulo } from "../src/modulo";
import { criarCanalFalso } from "../src/modulos-falsos/canal";
import { criarPalcoFalso, liveDeExemplo, palcoDeExemplo, type PalcoFalso } from "../src/modulos-falsos/palco";
import {
  ESPERA_DO_VOLUME_MS, SUMIR_DEPOIS_MS, criarEnviadorDeLayout, criarEnvioPorQuadro, criarVolumeLocal, faltaParaSumir, limitarVolume, liveDosControles,
  DICA_DO_LINK, mostraLinkDaLive, novoGesto, teclaDoPalco, temVideo, tempoNoAr, textoNoLugar, type GestoDoPalco,
} from "../src/telas/palco-modelo";

const gesto = (n: number, tipo: GestoDoPalco["tipo"], extra: Partial<GestoDoPalco> = {}): GestoDoPalco => ({ n, id: "p1", tipo, x: 0, y: 0, alvo: null, ...extra });

test("palco: o gesto que já estava lá ao montar é ignorado e cada n vale uma vez", () => {
  const primeiro = novoGesto(null, gesto(7, "clique"));
  assert.equal(primeiro.gesto, null);
  assert.equal(primeiro.n, 7);
  assert.equal(novoGesto(7, gesto(7, "clique")).gesto, null);
  assert.equal(novoGesto(7, gesto(6, "clique")).gesto, null);
  assert.equal(novoGesto(7, gesto(8, "clique")).gesto?.n, 8);
  assert.equal(novoGesto(null, null).n, 0);
  assert.equal(novoGesto(novoGesto(null, null).n, gesto(1, "clique")).gesto?.n, 1, "o primeiro depois de montar sem gesto vale");
});

test("palco: o volume escolhido não volta para trás com o estado antigo", () => {
  const v = criarVolumeLocal();
  assert.equal(v.mostrar("p1", 80, 0), 80);
  assert.equal(v.mexer("p1", 30, 0, true), 30);
  assert.equal(v.mostrar("p1", 80, 10_000), 30, "arrastando, vale o da mão");
  v.soltar("p1", 10_000);
  assert.equal(v.mostrar("p1", 80, 10_100), 30, "o estado antigo ainda está chegando");
  assert.equal(v.mostrar("p1", 30, 10_200), 30, "o app confirmou");
  assert.equal(v.mostrar("p1", 55, 10_300), 55, "depois disso, vale o app");
  v.mexer("p1", 40, 20_000);
  assert.equal(v.mostrar("p1", 90, 20_000 + ESPERA_DO_VOLUME_MS), 90, "sem confirmação, o app vence");
  v.mexer("p1", 20, 30_000);
  v.recusado("p1", 25);
  assert.equal(v.mostrar("p1", 90, 30_001), 20, "a recusa de um valor velho não derruba o novo");
  v.recusado("p1", 20);
  assert.equal(v.mostrar("p1", 90, 30_002), 90, "recusado: volta o do app na hora");
  assert.equal(limitarVolume(130), 100);
  assert.equal(limitarVolume(-3), 0);
  assert.equal(limitarVolume(Number.NaN), 0);
});

test("palco: no máximo um envio por chave por quadro, com o último valor", () => {
  const quadros: (() => void)[] = [];
  const saiu: [string, number][] = [];
  const envio = criarEnvioPorQuadro<number>((f) => quadros.push(f), (k, v) => saiu.push([k, v]));
  envio.pedir("p1", 10); envio.pedir("p1", 20); envio.pedir("p2", 5); envio.pedir("p1", 30);
  assert.equal(quadros.length, 1);
  quadros.shift()!();
  assert.deepEqual(saiu, [["p1", 30], ["p2", 5]]);
  envio.pedir("p1", 40);
  quadros.shift()!();
  assert.equal(saiu.length, 3);
});

test("palco: o layout só sai quando muda, numerado; falha e reabertura mandam de novo", async () => {
  const mandados: { n: number; pecas: number[] }[] = [];
  let falhar = false;
  const e = criarEnviadorDeLayout<{ pecas: number[] }>((m) => { mandados.push(m); return falhar ? Promise.reject(new Error("x")) : Promise.resolve(); }, () => () => {}, () => false);
  assert.equal(e.mandar({ pecas: [1] }), true);
  assert.equal(e.mandar({ pecas: [1] }), false);
  assert.equal(e.mandar({ pecas: [] }), true);
  assert.deepEqual(mandados.map((m) => m.n), [1, 2]);
  e.esquecer();
  assert.equal(e.mandar({ pecas: [] }), true);
  falhar = true;
  e.mandar({ pecas: [2] });
  await new Promise((ok) => setTimeout(ok, 0));
  assert.equal(e.mandar({ pecas: [2] }), true, "o que falhou vai de novo");
});

test("palco: teclas na peça (Esc, F, M, setas); no controle deslizante as setas são dele", () => {
  assert.deepEqual(teclaDoPalco("Escape", "deslizante", false), { tipo: "sair" });
  assert.deepEqual(teclaDoPalco("F", "peca", false), { tipo: "telaCheia" });
  assert.deepEqual(teclaDoPalco("m", "peca", false), { tipo: "mudo" });
  assert.deepEqual(teclaDoPalco("ArrowUp", "peca", false), { tipo: "volume", passos: 1 });
  assert.deepEqual(teclaDoPalco("ArrowLeft", "peca", false), { tipo: "volume", passos: -1 });
  assert.equal(teclaDoPalco("ArrowUp", "deslizante", false), null);
  assert.equal(teclaDoPalco("m", "texto", false), null);
  assert.equal(teclaDoPalco("f", "peca", true), null);
  assert.equal(teclaDoPalco("a", "peca", false), null);
});

test("palco: textos no lugar do vídeo e há quanto tempo está no ar", () => {
  const l = liveDeExemplo(0, "abrindo", 0);
  assert.equal(textoNoLugar(l), "Abrindo a live de Bruno…");
  assert.equal(textoNoLugar({ ...l, previa: true }), "Abrindo sua prévia…");
  assert.equal(textoNoLugar({ ...l, estado: "falhou", frase: "O código é antigo: peça o atual." }), "O código é antigo: peça o atual.");
  assert.ok(textoNoLugar({ ...l, estado: "falhou" }).includes("feche e abra de novo"));
  assert.equal(textoNoLugar({ ...l, estado: "pausada" }), "Bruno pausou a live.");
  assert.equal(textoNoLugar({ ...l, pequena: true }), "Na janela pequena");
  assert.equal(temVideo(liveDeExemplo(0)), true);
  assert.equal(temVideo(l), false);
  assert.equal(temVideo({ ...liveDeExemplo(0), pequena: true }), false);
  assert.equal(tempoNoAr(null, 0), "");
  assert.equal(tempoNoAr(0, 20_000), "agora há pouco");
  assert.equal(tempoNoAr(0, 12 * 60_000), "12 min");
  assert.equal(tempoNoAr(0, 65 * 60_000), "1 h 05");
});

test("palco: a faixa solta some em 2,5 s, mas não com foco de teclado nem controle em uso", () => {
  const base = { ultimoMovimento: 1000, agora: 1000, focoDeTeclado: false, emUso: false };
  assert.equal(faltaParaSumir(base), SUMIR_DEPOIS_MS);
  assert.equal(faltaParaSumir({ ...base, agora: 1000 + SUMIR_DEPOIS_MS }), 0);
  assert.equal(faltaParaSumir({ ...base, agora: 9999, focoDeTeclado: true }), null);
  assert.equal(faltaParaSumir({ ...base, agora: 9999, emUso: true }), null);
  const e = palcoDeExemplo("2");
  assert.equal(liveDosControles(e, "cheia"), null);
  assert.equal(liveDosControles(e, "pequena"), null);
  // tela cheia e janela pequena ao mesmo tempo: cada faixa fica com a sua
  const duas = { ...e, telaCheia: "p1", lives: [e.lives[0]!, { ...e.lives[1]!, pequena: true }] };
  assert.equal(liveDosControles(duas, "cheia")?.id, "p1");
  assert.equal(liveDosControles(duas, "pequena")?.id, "p2");
});

test("palco de mentira: os casos da prova e as ações", async () => {
  assert.equal(palcoDeExemplo("0").lives.length, 0);
  assert.equal(palcoDeExemplo("4").lives.length, 4);
  assert.equal(palcoDeExemplo("muitas").lives.length, 6);
  assert.equal(palcoDeExemplo("abrindo").lives[1]!.estado, "abrindo");
  assert.equal(palcoDeExemplo("falhou").lives[1]!.estado, "falhou");
  assert.equal(palcoDeExemplo("99").lives.length, 4);
  const palco = criarModulo<PalcoFalso>(criarCanalFalso({ palco: criarPalcoFalso(() => palcoDeExemplo("2")) }), "palco");
  await palco.obter();
  await palco.acao("volume", { id: "p1", valor: 40 });
  assert.equal(palco.estado?.lives[0]?.volume, 40);
  await palco.acao("mudo", { id: "p1" });
  assert.equal(palco.estado?.lives[0]?.mudo, true);
  await palco.acao("telaCheia", { id: "p2" });
  assert.equal(palco.estado?.telaCheia, "p2");
  await palco.acao("tecla", { id: "p2", tecla: "esc" });
  assert.equal(palco.estado?.telaCheia, null);
  await palco.acao("parar", { id: "p2" });
  assert.equal(palco.estado?.lives.length, 1);
  await assert.rejects(palco.acao("mudo", { id: "p9" }));
});

test("palco: o link da live só aparece na própria prévia, com o app dizendo que vale e com quem atenda", () => {
  const minha = palcoDeExemplo("previa").lives[1]!;
  assert.equal(mostraLinkDaLive(minha, true), true);
  assert.equal(mostraLinkDaLive(minha, false), false, "a faixa solta não tem os botões");
  assert.equal(mostraLinkDaLive({ ...minha, linkDaLive: false }, true), false, "privada, sem navegador ou fora do ar: some");
  assert.equal(mostraLinkDaLive({ ...liveDeExemplo(0), linkDaLive: true }, true), false, "nunca na live de outra pessoa");
  assert.ok(DICA_DO_LINK.includes("grupo separado"));
});

test("palco: o app de mentira só aceita copiar o link de quem o mostra", async () => {
  const palco = criarModulo<PalcoFalso>(criarCanalFalso({ palco: criarPalcoFalso(() => palcoDeExemplo("previa")) }), "palco");
  await palco.obter();
  await palco.acao("copiarLink", { id: "p2", x: 1, y: 2, largura: 3, altura: 4 });
  await assert.rejects(palco.acao("copiarLink", { id: "p1", x: 1, y: 2, largura: 3, altura: 4 }));
  await assert.rejects(palco.acao("copiarLink", { id: "p9", x: 1, y: 2, largura: 3, altura: 4 }));
});

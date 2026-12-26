// Gesto, estado e layout juntos (telas/palco-regras.ts), sem DOM e com relógio de mentira. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import { liveDeExemplo } from "../src/modulos-falsos/palco";
import { clicarNaPeca, entrarLive, escolherPreset, estadoInicial, fixar, focoMostrado, layoutDoEstado, presetEfetivo, tirarDoPalco, trocar, visiveis, type EstadoDoPalco } from "../src/telas/palco-estado";
import { ESPERAS_DO_LAYOUT, criarEnviadorDeLayout, textoCurto, type Agendar, type GestoDoPalco, type LiveDoPalco, type TipoDeGesto } from "../src/telas/palco-modelo";
import { ESPERA_DO_CLIQUE_MS, alvoDaTecla, aplicarGesto, chipsDoTopo, criarCliqueAdiado, vizinha } from "../src/telas/palco-regras";

function relogio() {
  let agora = 0;
  const fila: { em: number; fazer: () => void }[] = [];
  const agendar: Agendar = (ms, fazer) => {
    const item = { em: agora + ms, fazer };
    fila.push(item);
    return () => { const i = fila.indexOf(item); if (i >= 0) fila.splice(i, 1); };
  };
  return {
    agendar,
    passar(ms: number): void {
      agora += ms;
      for (const item of fila.filter((x) => x.em <= agora)) { fila.splice(fila.indexOf(item), 1); item.fazer(); }
    },
  };
}

const com = (...ids: string[]): EstadoDoPalco => ids.reduce(entrarLive, estadoInicial());

/** O palco de mentira: estado local, clique adiado e o que o gesto pede ao app. */
function cena(inicial: EstadoDoPalco, telaCheia: string | null = null, lives: LiveDoPalco[] = inicial.ids.map((id, i) => ({ ...liveDeExemplo(i), id }))) {
  const r = relogio();
  const c = { e: inicial, marcada: null as string | null, cheias: [] as string[], tempo: r, clique: undefined as never as ReturnType<typeof criarCliqueAdiado>, gesto(_tipo: TipoDeGesto, _id: string, _alvo?: string): void {} };
  c.clique = criarCliqueAdiado(r.agendar, (id) => { c.e = clicarNaPeca(c.e, id); }, (id) => { c.marcada = id; });
  c.gesto = (tipo, id, alvo) => {
    const g: GestoDoPalco = { n: 1, id, tipo, x: 0, y: 0, alvo: alvo ?? null };
    aplicarGesto(g, lives, telaCheia, c.clique, { telaCheia: (x) => c.cheias.push(x), trocar: (a, b) => { c.e = trocar(c.e, a, b); } });
  };
  return c;
}

test("palco: o clique marca na hora e só muda a disposição depois do prazo; o segundo vídeo vence", () => {
  const c = cena(com("a", "b", "c", "d"));
  c.gesto("clique", "b");
  assert.equal(c.marcada, "b");
  assert.equal(presetEfetivo(c.e), "grade", "ainda não mexeu");
  c.tempo.passar(100);
  c.gesto("clique", "c");
  assert.equal(c.marcada, "c");
  c.tempo.passar(ESPERA_DO_CLIQUE_MS);
  assert.equal(c.marcada, null);
  assert.equal(presetEfetivo(c.e), "foco");
  assert.equal(c.e.foco, "c");
});

test("palco: o duplo clique cancela a mudança, vai para tela cheia e não solta a fixada", () => {
  const c = cena(escolherPreset(fixar(com("a", "b", "c"), "b"), "foco"));
  const antes = c.e;
  c.gesto("clique", "b");
  c.gesto("duploClique", "b");
  c.gesto("clique", "b"); // o sobe-botão atrasado do segundo clique
  c.tempo.passar(1000);
  assert.equal(c.e, antes);
  assert.equal(c.e.fixada, "b");
  assert.deepEqual(c.cheias, ["b"]);
  c.gesto("clique", "b");
  c.tempo.passar(ESPERA_DO_CLIQUE_MS);
  assert.equal(c.e.fixada, null, "depois do prazo, o clique volta a valer");
});

test("palco: arrasto, cancelamento e tela cheia derrubam o clique pendente", () => {
  for (const derrubar of [(c: ReturnType<typeof cena>) => c.gesto("arrastoComeco", "b"), (c: ReturnType<typeof cena>) => c.clique.cancelar()]) {
    const c = cena(com("a", "b"));
    c.gesto("clique", "b");
    assert.equal(c.clique.pendente(), "b");
    derrubar(c);
    c.tempo.passar(1000);
    assert.equal(presetEfetivo(c.e), "lado");
    assert.equal(c.marcada, null);
  }
  const cheia = cena(com("a", "b"), "a");
  cheia.gesto("clique", "a");
  cheia.gesto("arrastoFim", "a", "b");
  cheia.tempo.passar(1000);
  assert.equal(cheia.clique.pendente(), null);
  assert.deepEqual(cheia.e.ids, ["a", "b"], "em tela cheia o arrasto não troca");
  const solto = cena(com("a", "b"));
  solto.gesto("arrastoFim", "a", "b");
  assert.deepEqual(solto.e.ids, ["b", "a"]);
});

test("palco: na Janelinha a miniatura vira a grande e continua na Janelinha; clicar na grande não muda nada", () => {
  const c = cena(escolherPreset(com("a", "b", "c"), "janelinha"));
  const antes = c.e;
  c.gesto("clique", "a");
  c.tempo.passar(ESPERA_DO_CLIQUE_MS);
  assert.equal(c.e, antes);
  c.gesto("clique", "c");
  c.tempo.passar(ESPERA_DO_CLIQUE_MS);
  assert.equal(presetEfetivo(c.e), "janelinha");
  assert.equal(c.e.foco, "c");
});

test("palco: Janelinha com a grande sem vídeo usa o Foco até o vídeo voltar", () => {
  const e = escolherPreset(com("a", "b", "c"), "janelinha");
  const layout = (tocando: boolean) => layoutDoEstado(e, { w: 1200, h: 700 }, 1, undefined, null, (id) => tocando || id !== "a");
  assert.equal(layout(false).preset, "foco");
  assert.ok(layout(false).pecas.every((p) => p.barra > 0), "ninguém por cima de ninguém");
  assert.equal(layout(true).preset, "janelinha");
  assert.equal(presetEfetivo(e), "janelinha", "a escolha fica");
});

test("palco: a live na janela pequena não ocupa célula quando há outra; sozinha, fica o quadro dela", () => {
  let e = tirarDoPalco(com("a", "b", "c"), ["a"]);
  assert.deepEqual(visiveis(e), ["b", "c"]);
  assert.equal(presetEfetivo(e), "lado", "o automático conta só as do palco");
  assert.equal(focoMostrado(e), "b");
  assert.equal(e.foco, "a", "o foco volta quando ela voltar");
  assert.deepEqual(layoutDoEstado(e, { w: 1200, h: 700 }, 1).pecas.map((p) => p.id), ["b", "c"]);
  assert.equal(focoMostrado(tirarDoPalco(e, [])), "a");
  e = tirarDoPalco(com("a"), ["a"]);
  assert.deepEqual(visiveis(e), ["a"]);
  const lives = [{ ...liveDeExemplo(0), id: "a", pequena: true }, { ...liveDeExemplo(1), id: "b" }];
  assert.deepEqual(chipsDoTopo(lives, ["b"], []), [{ id: "a", tipo: "trazer", texto: "Bruno · na janela pequena" }]);
  assert.deepEqual(chipsDoTopo([lives[0]!], ["a"], []), [], "sozinha tem o botão no quadro");
  assert.deepEqual(chipsDoTopo([{ ...lives[1]!, estado: "pausada" }], ["b"], ["b"]), [{ id: "b", tipo: "destacar", texto: "Lia · pausada" }]);
});

test("palco: F e M sem peça focada valem para a única ou a em destaque; as setas pedem peça ou uma live só", () => {
  const s = { pecaFocada: null, telaCheia: null, noPalco: ["a", "b"], foco: "b" };
  assert.equal(alvoDaTecla("telaCheia", s), "b");
  assert.equal(alvoDaTecla("mudo", s), "b");
  assert.equal(alvoDaTecla("volume", s), null);
  assert.equal(alvoDaTecla("volume", { ...s, noPalco: ["a"], foco: "a" }), "a");
  assert.equal(alvoDaTecla("volume", { ...s, pecaFocada: "a" }), "a");
  assert.equal(alvoDaTecla("mudo", { ...s, pecaFocada: "a" }), "a");
  assert.equal(alvoDaTecla("sair", { ...s, pecaFocada: "a" }), null);
  assert.equal(alvoDaTecla("sair", { ...s, telaCheia: "a" }), "a");
});

test("palco: Ctrl+setas acha a vizinha pela posição", () => {
  const pecas = layoutDoEstado(com("a", "b", "c", "d"), { w: 1600, h: 900 }, 1).pecas;
  assert.equal(vizinha(pecas, "a", "ArrowRight"), "b");
  assert.equal(vizinha(pecas, "a", "ArrowDown"), "c");
  assert.equal(vizinha(pecas, "d", "ArrowUp"), "b");
  assert.equal(vizinha(pecas, "a", "ArrowLeft"), null);
});

test("palco: layout recusado tenta de novo em 100, 300 e 900 ms, só se ainda for o atual e a tela estiver à vista", async () => {
  const esperar = () => new Promise((ok) => setTimeout(ok, 0));
  const r = relogio();
  let aVista = true;
  const mandados: { n: number; v: number }[] = [];
  const e = criarEnviadorDeLayout<{ v: number }>((m) => { mandados.push(m); return Promise.reject(new Error("x")); }, r.agendar, () => aVista);
  e.mandar({ v: 1 });
  for (const ms of ESPERAS_DO_LAYOUT) {
    await esperar();
    assert.equal(e.mandar({ v: 1 }), false, "com a nova tentativa marcada não duplica");
    r.passar(ms);
  }
  await esperar();
  r.passar(5000);
  assert.deepEqual(mandados.map((m) => m.n), [1, 2, 3, 4]);
  assert.equal(e.mandar({ v: 1 }), true, "desistiu: o próximo pedido vai");
  await esperar();
  e.mandar({ v: 2 }); // um pedido novo derruba a tentativa do velho
  await esperar();
  r.passar(ESPERAS_DO_LAYOUT[0]!);
  assert.deepEqual(mandados.slice(4).map((m) => m.v), [1, 2, 2]);
  await esperar();
  aVista = false;
  r.passar(5000);
  assert.equal(mandados.length, 7);
});

test("palco: a frase curta da peça pequena", () => {
  assert.equal(textoCurto({ ...liveDeExemplo(0), estado: "falhou", frase: "Uma frase muito comprida do app." }), "A imagem não chegou.");
  assert.equal(textoCurto({ ...liveDeExemplo(0), pequena: true }), "Na janela pequena");
});

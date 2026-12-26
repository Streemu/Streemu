// O Cinema: as regras da página (modelo) e o app de mentira dele. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import { criarModulo } from "../src/modulo";
import { criarCanalFalso } from "../src/modulos-falsos/canal";
import { criarCinemaFalso, listaDeExemplo, sessaoDeExemplo, type CinemaFalso } from "../src/modulos-falsos/cinema";
import { telaCinema } from "../src/telas/cinema";
import { SEM_AREA, TENTATIVAS_DE_IMAGEM, criarImagens, destinoDoSolto, medirArea, mesmaArea, painelDepoisDaFila, quantasPessoas, teclaDoCinema, textoDoProgresso, type EstadoDoCinema } from "../src/telas/cinema-modelo";

test("cinema: o buraco vai em px inteiros; fora da tela ou sem tamanho é sem área", () => {
  assert.deepEqual(medirArea({ left: 10.4, top: 60.6, width: 640.2, height: 359.8 }), { x: 10, y: 61, largura: 640, altura: 360 });
  assert.deepEqual(medirArea({ left: 0, top: 0, width: 0, height: 100 }), SEM_AREA);
  assert.deepEqual(medirArea(null), SEM_AREA);
  assert.ok(mesmaArea(SEM_AREA, { x: 0, y: 0, largura: 0, altura: 0 }));
});

test("cinema: as teclas do player saem só quando o foco não é do controle", () => {
  assert.equal(teclaDoCinema(" ", "fora", false), "espaco");
  assert.equal(teclaDoCinema(" ", "controle", false), null);
  assert.equal(teclaDoCinema("ArrowLeft", "fora", false), "esquerda");
  assert.equal(teclaDoCinema("ArrowRight", "controle", false), null);
  assert.equal(teclaDoCinema("Escape", "controle", false), "esc");
  assert.equal(teclaDoCinema("F", "fora", false), "f");
  assert.equal(teclaDoCinema("l", "texto", false), null);
  assert.equal(teclaDoCinema("f", "fora", true), null);
  assert.equal(teclaDoCinema("a", "fora", false), null);
});

test("cinema: onde um arquivo arrastado vale", () => {
  const lista = listaDeExemplo();
  assert.deepEqual(destinoDoSolto(lista), { id: "criar", criar: true });
  assert.equal(destinoDoSolto({ ...lista, participando: true }), null);
  assert.deepEqual(destinoDoSolto({ ...lista, vista: "sessao", sessao: sessaoDeExemplo(true) }), { id: "s1", criar: false });
  assert.equal(destinoDoSolto({ ...lista, vista: "sessao", sessao: sessaoDeExemplo(false) }), null);
});

test("cinema: progresso e gente em texto", () => {
  assert.equal(textoDoProgresso({ pct: 42, mbs: 3, falta: "faltam 2 min" }), "42% · 3,0 MB/s · faltam 2 min");
  assert.equal(textoDoProgresso({ pct: 0, mbs: 0.4, falta: "" }), "0% · 0,4 MB/s");
  assert.equal(quantasPessoas(null), "");
  assert.equal(quantasPessoas(1), "1 pessoa junto");
  assert.equal(quantasPessoas(3), "3 pessoas juntas");
});

test("cinema de mentira: entrar, assistir, mexer na fila e sair", async () => {
  const cinema = criarModulo<CinemaFalso>(criarCanalFalso({ cinema: criarCinemaFalso() }), "cinema");
  assert.equal((await cinema.obter()).vista, "lista");
  await assert.rejects(cinema.acao("entrar", { id: "an-9999" }));
  await cinema.acao("entrar", { id: "an-0001" });
  assert.equal(cinema.estado?.entrada?.opcoes.length, 3);
  await cinema.acao("assistir", { id: "an-0001" });
  assert.equal(cinema.estado?.vista, "sessao");
  await cinema.acao("sair", { sessao: "s1" });
  await cinema.acao("criar");
  await cinema.acao("escolher", { id: "criar" });
  await cinema.acao("fila.mover", { indice: 2, para: 0 });
  assert.deepEqual(cinema.estado?.sessao?.fila.itens, ["Episódio 03", "Episódio 01", "Episódio 02"]);
});

test("cinema: cada toque na fila alterna o painel, nos dois sentidos; o primeiro estado não", () => {
  const v = (aberta: boolean, sessao = "s1") => ({ sessao, aberta });
  assert.equal(painelDepoisDaFila(true, null, v(true)), true);
  assert.equal(painelDepoisDaFila(true, v(false), v(true)), false);
  assert.equal(painelDepoisDaFila(false, v(true), v(false)), true);
  assert.equal(painelDepoisDaFila(false, v(false), v(false)), false); // o botão "Painel" fechou: o estado repetido não reabre
  assert.equal(painelDepoisDaFila(false, v(false), v(true)), true); // e o toque seguinte aparece
  assert.equal(painelDepoisDaFila(true, v(true), v(false, "s2")), true);
});

test("cinema: imagem nula não fica guardada, mas a chave desiste depois de algumas tentativas", async () => {
  let pedidos = 0;
  let resposta: string | null = null;
  const imagem = criarImagens(async () => { pedidos++; return resposta; });
  assert.equal(await imagem("a"), null);
  resposta = "data:x";
  assert.equal(await imagem("a"), "data:x");
  assert.equal(await imagem("a"), "data:x");
  assert.equal(pedidos, 2);
  resposta = null;
  for (let i = 0; i < TENTATIVAS_DE_IMAGEM + 3; i++) await imagem("b");
  assert.equal(pedidos, 2 + TENTATIVAS_DE_IMAGEM);
});

// DOM mínimo para a tela: só o que o Cinema usa
class No {
  children: No[] = [];
  parent: No | null = null;
  className = "";
  textContent = "";
  dataset: Record<string, string> = {};
  style = { setProperty: (): void => undefined };
  ouvintes: Record<string, (ev: unknown) => void> = {};
  hidden = false;
  disabled = false;
  classList = { toggle: (): void => undefined, add: (): void => undefined, remove: (): void => undefined };
  constructor(readonly tag: string) {}
  append(...nos: (No | string)[]): void { for (const n of nos) if (n instanceof No) { n.remove(); n.parent = this; this.children.push(n); } }
  replaceChildren(...nos: No[]): void { for (const c of [...this.children]) c.remove(); this.append(...nos); }
  insertBefore(no: No, antes: No | null): void { no.remove(); no.parent = this; const i = antes === null ? this.children.length : this.children.indexOf(antes); this.children.splice(i < 0 ? this.children.length : i, 0, no); }
  remove(): void { if (this.parent !== null) this.parent.children.splice(this.parent.children.indexOf(this), 1); this.parent = null; }
  get lastElementChild(): No | null { return this.children.at(-1) ?? null; }
  setAttribute(): void { /* sem uso no teste */ }
  contains(): boolean { return false; }
  addEventListener(tipo: string, f: (ev: unknown) => void): void { this.ouvintes[tipo] = f; }
  todos(): No[] { return this.children.flatMap((c) => [c, ...c.todos()]); }
  querySelector(seletor: string): No | null { return this.todos().find((n) => n.className.split(" ").includes(seletor.slice(1))) ?? null; }
}

async function cinemaNoDomFalso() {
  const g = globalThis as unknown as Record<string, unknown>;
  const nada = (): void => undefined;
  g["document"] = { activeElement: null, createElement: (tag: string) => new No(tag), createElementNS: (_: string, tag: string) => new No(tag), addEventListener: nada, removeEventListener: nada };
  g["window"] = { addEventListener: nada, removeEventListener: nada };
  g["ResizeObserver"] = class { observe(): void { /* nada */ } };
  g["requestAnimationFrame"] = () => 1;
  g["cancelAnimationFrame"] = nada;
  const falso = { falhar: true, mudar: (_: EstadoDoCinema): void => undefined };
  const motor = {
    modulo: () => ({
      obter: async () => { if (falso.falhar) throw new Error("x"); return listaDeExemplo(); },
      aoMudar: (f: (e: EstadoDoCinema) => void) => { falso.mudar = f; },
      acao: async () => ({ imagem: null }),
    }),
  };
  const tela = telaCinema.criar({ motor } as never);
  const raiz = tela.elemento as unknown as No;
  const erros = () => raiz.todos().filter((n) => n.className.split(" ").includes("pg-erro"));
  const limpar = (): void => { for (const k of ["document", "window", "ResizeObserver", "requestAnimationFrame", "cancelAnimationFrame"]) delete g[k]; };
  return { tela, raiz, erros, falso, limpar };
}

const espera = () => new Promise((r) => setTimeout(r, 5));

test("cinema: o erro de abertura não fica junto do conteúdo nem dobra ao sair e voltar", async () => {
  const d = await cinemaNoDomFalso();
  try {
    await d.tela.abrir?.(undefined as never);
    assert.equal(d.erros().length, 1);
    d.tela.sair?.();
    await d.tela.abrir?.(undefined as never);
    assert.equal(d.erros().length, 1, "o erro dobrou");
    d.falso.mudar(listaDeExemplo()); // o app mandou o estado: a tela desenha e o erro sai
    assert.equal(d.erros().length, 0, "o erro ficou junto do conteúdo");

    await d.tela.abrir?.(undefined as never);
    assert.equal(d.erros().length, 1);
    d.falso.falhar = false;
    const recusa = d.raiz.todos().find((n) => n.className === "cn-recusa")!;
    d.erros()[0]!.todos().find((n) => n.tag === "button")!.ouvintes["click"]!({});
    await espera();
    assert.equal(d.erros().length, 0);
    assert.ok(d.raiz.todos().includes(recusa), "o Tentar de novo tirou outra coisa além do erro");
  } finally { d.limpar(); }
});

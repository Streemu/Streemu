// A Início sem DOM (web/src/telas/inicio-modelo.ts) e o app de mentira dela. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import { criarModulo } from "../src/modulo";
import { criarCanalFalso } from "../src/modulos-falsos/canal";
import type { Motor } from "../src/contrato";
import { inicioFalso, liveDeExemplo } from "../src/modulos-falsos/inicio";
import { preparoDeExemplo } from "../src/modulos-falsos/transmitir";
import { telaInicio } from "../src/telas/inicio";
import type { ContextoDaTela } from "../src/telas/tipos";
import {
  acaoDaLive, assinaturaDoLayout, chaveDosRostos, cliqueCedoDemais, inicialDe, miniaturasAPedir, mostraPainel, ordenarEstavel, textoDeApoio, textoDeAssistindo, vazioDoInicio,
  type EstadoDoInicio,
} from "../src/telas/inicio-modelo";
import { ErroDaPonte } from "../src/ponte";

const sala = { situacao: "ligada", frase: "" } as const;
const base: EstadoDoInicio = { sala, aviso: null, lives: [], minha: null, convites: [], assistirTodos: false, palcoCheio: false, leve: false };

test("os cartões não mudam de lugar: quem chega entra no fim e quem sai some", () => {
  const ids = (l: readonly { id: string }[]) => l.map((x) => x.id);
  const primeiro = ordenarEstavel([], [{ id: "b" }, { id: "d" }]);
  assert.deepEqual(ids(primeiro), ["b", "d"]); // a ordem do app
  const comOutro = ordenarEstavel(ids(primeiro), [{ id: "a" }, { id: "b" }, { id: "d" }]);
  assert.deepEqual(ids(comOutro), ["b", "d", "a"]);
  assert.deepEqual(ids(ordenarEstavel(ids(comOutro), [{ id: "a" }, { id: "d" }])), ["d", "a"]);
});

test("a ação do cartão segue o estado: voltar, abrindo, palco cheio, assistir", () => {
  assert.equal(acaoDaLive({ vendo: true, abrindo: false, podeDesistir: false }, true), "voltar");
  assert.equal(acaoDaLive({ vendo: false, abrindo: true, podeDesistir: false }, false), "abrindo");
  assert.equal(acaoDaLive({ vendo: false, abrindo: false, podeDesistir: false }, true), "cheio");
  assert.equal(acaoDaLive({ vendo: false, abrindo: false, podeDesistir: false }, false), "assistir");
  assert.equal(acaoDaLive({ vendo: false, abrindo: true, podeDesistir: true }, false), "desistir");
});

test("o painel Transmitir: só com 1000 px, sem a própria live e com grupo", () => {
  const minha = { jogo: "J", qualidade: "Q", tempo: "agora", assistindo: 0, previa: false, privada: false };
  assert.equal(mostraPainel(true, 999, base), false);
  assert.equal(mostraPainel(true, 1000, base), true);
  assert.equal(mostraPainel(false, 2400, base), false); // no navegador não dá para transmitir
  const comLive: EstadoDoInicio = { ...base, lives: [liveDeExemplo("c-a", "Bia")] };
  assert.equal(mostraPainel(true, 2400, comLive), true);
  assert.equal(mostraPainel(true, 1600, { ...base, minha }), false); // a coluna é a "Sua transmissão"
  assert.equal(mostraPainel(true, 1600, { ...base, sala: { situacao: "semGrupo", frase: "x" } }), false);
  assert.equal(mostraPainel(true, 1600, { ...base, sala: { situacao: "fora", frase: "x" } }), true); // reconectando: preparar continua valendo
});

test("textos curtos", () => {
  assert.equal(textoDeAssistindo(0), "Ninguém assistindo");
  assert.equal(textoDeAssistindo(1), "1 assistindo");
  assert.equal(textoDeAssistindo(4), "4 assistindo");
  assert.equal(textoDeApoio(0), null);
  assert.equal(textoDeApoio(2), "2 ao vivo agora");
  assert.equal(inicialDe("  érica "), "É");
  assert.equal(inicialDe(""), "?");
});

test("o vazio: Mumu só com a sala ligada e sem ninguém; a sala fora explica sozinha", () => {
  assert.equal(vazioDoInicio(base), "mumu");
  assert.equal(vazioDoInicio({ ...base, minha: { jogo: "J", qualidade: "Q", tempo: "agora", assistindo: 0, previa: false, privada: false } }), "so");
  assert.equal(vazioDoInicio({ ...base, sala: { situacao: "fora", frase: "Entrando..." } }), "nada");
  assert.equal(vazioDoInicio({ ...base, sala: { situacao: "semGrupo", frase: "x" } }), "semGrupo");
  // com a minha live ou live de amigo, o aviso da sala continua como era: nada some
  assert.equal(vazioDoInicio({ ...base, sala: { situacao: "semGrupo", frase: "x" }, minha: { jogo: "J", qualidade: "Q", tempo: "agora", assistindo: 0, previa: false, privada: false } }), "nada");
  assert.equal(vazioDoInicio({ ...base, sala: { situacao: "semGrupo", frase: "x" }, lives: [liveDeExemplo("a", "A")] }), null);
  assert.equal(vazioDoInicio({ ...base, lives: [liveDeExemplo("a", "A")] }), null);
});

test("miniatura só é pedida quando a versão muda e não está a caminho", () => {
  const lives = [{ id: "a", miniatura: "v1" }, { id: "b", miniatura: null }, { id: "c", miniatura: "v2" }, { id: "d", miniatura: "v3" }];
  assert.deepEqual(miniaturasAPedir(lives, new Map([["c", "v2"]]), new Set(["d"])), ["a"]);
  assert.deepEqual(miniaturasAPedir(lives, new Map([["a", "v0"]]), new Set()), ["a", "c", "d"]);
});

test("o que empurra os cartões muda a assinatura; o tempo no ar não", () => {
  const com = { ...base, lives: [liveDeExemplo("a", "A")] };
  assert.ok(assinaturaDoLayout(base) !== assinaturaDoLayout({ ...base, convites: [{ id: "x", nome: "X", conectando: false }] }));
  assert.ok(assinaturaDoLayout(base) !== assinaturaDoLayout(com));
  assert.equal(assinaturaDoLayout(com), assinaturaDoLayout({ ...com, lives: [liveDeExemplo("a", "A", { tempo: "13 min" })] }));
  assert.equal(cliqueCedoDemais(1000, 1500), true);
  assert.equal(cliqueCedoDemais(1000, 2500), false); // 1500 ms, como na tela de sempre
});

test("o app de mentira: assistir, aceitar, encerrar e a recusa de uma live que acabou", async () => {
  const modulo = criarModulo<EstadoDoInicio>(criarCanalFalso({ inicio: inicioFalso }), "inicio");
  const vistos: EstadoDoInicio[] = [];
  modulo.aoMudar((e) => vistos.push(e));
  const primeiro = await modulo.obter();
  assert.equal(primeiro.lives.length, 2);
  await modulo.acao("assistir", { id: "c-dddddddddddd" });
  assert.equal(vistos.at(-1)!.lives[1]!.vendo, true);
  await modulo.acao("aceitar", { id: "c-eeeeeeeeeeee" });
  assert.equal(vistos.at(-1)!.convites[0]!.conectando, true);
  await modulo.acao("encerrar");
  assert.equal(vistos.at(-1)!.minha, null);
  const miniatura = await modulo.acao<{ versao: string; dados: string }>("miniatura", { id: "c-aaaaaaaaaaaa" });
  assert.ok(miniatura.dados.startsWith("data:image/jpeg;base64,"));
  await assert.rejects(modulo.acao("assistir", { id: "c-zzzzzzzzzzzz" }), (e: unknown) => e instanceof ErroDaPonte && e.codigo === "dado_recusado");
});

test("a chave dos rostos muda com o nome e com a foto", () => {
  const rosto = (nome: string, avatar: string | null) => chaveDosRostos([{ id: "c-1", nome, cor: null, avatar }]);
  assert.equal(rosto("Bia", "data:image/png;base64,AAAA=="), rosto("Bia", "data:image/png;base64,AAAA=="));
  assert.ok(rosto("Bia", null) !== rosto("Duda", null));
  assert.ok(rosto("Bia", "data:image/png;base64,AAAA==") !== rosto("Bia", "data:image/png;base64,AAAB=="));
});

// ---------------------------------------------------------------- a tela com um DOM mínimo: só o que a Início usa

class No {
  children: No[] = [];
  pai: No | null = null;
  className = "";
  hidden = false;
  title = "";
  src = "";
  tabIndex = 0;
  clientWidth = 0;
  value = "";
  dataset: Record<string, string> = {};
  style = { setProperty: (): void => {} };
  private texto = "";
  private readonly atributos = new Map<string, string>();
  private readonly ouvintes = new Map<string, ((e: { buttons: number }) => void)[]>();
  constructor(readonly tag: string) {}
  get textContent(): string { return this.texto + this.children.map((c) => c.textContent).join(""); }
  set textContent(v: string) { this.replaceChildren(); this.texto = v; }
  get classList() {
    const classes = (): string[] => this.className.split(" ").filter(Boolean);
    return {
      add: (c: string): void => { this.className = [...new Set([...classes(), c])].join(" "); },
      toggle: (c: string, ligar: boolean): void => { this.className = [...classes().filter((x) => x !== c), ...(ligar ? [c] : [])].join(" "); },
    };
  }
  setAttribute(n: string, v: string): void { this.atributos.set(n, v); }
  getAttribute(n: string): string | null { return this.atributos.get(n) ?? null; }
  removeAttribute(n: string): void { this.atributos.delete(n); }
  private adotar(filho: No): No { filho.remove(); filho.pai = this; return filho; }
  append(...filhos: No[]): void { for (const f of filhos) this.children.push(this.adotar(f)); }
  replaceChildren(...filhos: No[]): void { for (const f of this.children) f.pai = null; this.children = []; this.texto = ""; this.append(...filhos); }
  insertBefore(novo: No, antesDe: No | null): void {
    this.adotar(novo);
    const i = antesDe === null ? -1 : this.children.indexOf(antesDe);
    this.children.splice(i < 0 ? this.children.length : i, 0, novo);
  }
  replaceWith(novo: No): void { this.pai?.insertBefore(novo, this); this.remove(); }
  remove(): void { if (this.pai !== null) this.pai.children = this.pai.children.filter((c) => c !== this); this.pai = null; }
  contains(no: unknown): boolean { return no === this || this.children.some((c) => c.contains(no)); }
  todos(): No[] { return this.children.flatMap((c) => [c, ...c.todos()]); }
  querySelector(classe: string): No | null { return this.todos().find((n) => `.${n.className}`.split(" ")[0] === classe) ?? null; }
  querySelectorAll(tag: string): No[] { return this.todos().filter((n) => n.tag === tag); }
  addEventListener(tipo: string, fazer: (e: { buttons: number }) => void): void { this.ouvintes.set(tipo, [...(this.ouvintes.get(tipo) ?? []), fazer]); }
  disparar(tipo: string, buttons = 0): void { for (const f of this.ouvintes.get(tipo) ?? []) f({ buttons }); }
  click(): void { for (const f of this.ouvintes.get("click") ?? []) f({ buttons: 0 }); }
  focus(): void {}
}

test("recusar um convite e clicar de novo não para a minha transmissão", async () => {
  let agora = 10_000;
  const relogio = performance.now;
  performance.now = () => agora;
  const corpo = new No("body");
  (globalThis as unknown as Record<string, unknown>)["document"] = {
    activeElement: null, body: corpo, createElement: (tag: string) => new No(tag), createElementNS: (_: string, tag: string) => new No(tag),
  };

  const pedidos: string[] = [];
  let ouvir: (e: EstadoDoInicio) => void = () => {};
  const minha = { jogo: "J", qualidade: "Q", tempo: "agora", assistindo: 2, previa: false, privada: false };
  const comConvite: EstadoDoInicio = { ...base, minha, convites: [{ id: "c-1", nome: "Lia", conectando: false }] };
  const motor = {
    modulo: (nome: string) => nome === "pedidosarquivo" ? { obter: () => Promise.resolve({ pedidos: [] }), acao: () => Promise.resolve({}), aoMudar: () => () => {} } : ({
      obter: () => Promise.resolve(comConvite).then((e) => { ouvir(e); return e; }),
      acao: (nome: string) => { pedidos.push(nome); return Promise.resolve({}); },
      aoMudar: (f: (e: EstadoDoInicio) => void) => { ouvir = f; return () => {}; },
    }),
    temApp: () => true, irParaTela: (tela: string) => { pedidos.push(`ir ${tela}`); return Promise.resolve(); },
  } as unknown as Motor;
  const tela = telaInicio.criar({ motor } as ContextoDaTela);
  tela.abrir();
  await new Promise<void>((r) => setTimeout(r, 0));

  const raiz = tela.elemento as unknown as No;
  const botao = (texto: string): No => raiz.querySelectorAll("button").find((b) => b.textContent === texto)!;
  const lado = raiz.todos().find((n) => n.className === "ini-lado")!;
  assert.deepEqual(lado.children.map((c) => c.className), ["ini-minha", "ini-convites", "ini-pedidos"]); // a minha antes: convite que sai não a empurra

  agora += 5000;
  botao("Recusar").click();
  ouvir({ ...comConvite, convites: [] });
  agora += 200; // o segundo clique do mesmo gesto
  botao("Parar transmissão").click();
  botao("Parar transmissão").click();
  botao("Ver sua prévia").click();
  botao("Ajustar").click();
  assert.deepEqual(pedidos, ["recusar", "cliqueIgnorado"]);
  assert.ok(corpo.textContent.includes("Clique de novo")); // o clique ignorado é explicado

  agora += 1500;
  botao("Parar transmissão").click();
  assert.equal(pedidos.at(-1), "encerrar");
  assert.equal(botao("Parar transmissão").getAttribute("aria-disabled"), "true"); // em trabalho, sem perder o foco
  performance.now = relogio;
  delete (globalThis as unknown as Record<string, unknown>)["document"];
});

test("o painel Transmitir: convite que chega não trava o Começar; o que aparece onde estava a minha live, sim", async () => {
  let agora = 10_000;
  const relogio = performance.now;
  performance.now = () => agora;
  (globalThis as unknown as Record<string, unknown>)["document"] = {
    activeElement: null, body: new No("body"), createElement: (tag: string) => new No(tag), createElementNS: (_: string, tag: string) => new No(tag),
  };
  const pedidos: string[] = [];
  let ouvir: (e: EstadoDoInicio) => void = () => {};
  const minha = { jogo: "J", qualidade: "Q", tempo: "agora", assistindo: 0, previa: false, privada: false };
  const preparo = preparoDeExemplo();
  let fonteDoPedido: string | undefined;
  let ouvirTransmitir: (e: typeof preparo) => void = () => {};
  const motor = {
    modulo: (nome: string) => nome === "pedidosarquivo" ? { obter: () => Promise.resolve({ pedidos: [] }), acao: () => Promise.resolve({}), aoMudar: () => () => {} }
      : nome === "transmitir" ? { estado: preparo, obter: () => Promise.resolve(preparo), acao: (a: string, d: { aberto?: boolean; fonte?: string }) => { if (a === "comecar") fonteDoPedido = d.fonte; pedidos.push(a === "painel" ? `painel ${d.aberto}` : a); return Promise.resolve({ id: "", versao: 0, imagem: null }); }, aoMudar: (f: (e: typeof preparo) => void) => { ouvirTransmitir = f; return () => {}; } }
      : { obter: () => Promise.resolve(base).then((e) => { ouvir(e); return e; }), acao: (a: string) => { pedidos.push(a); return Promise.resolve({}); }, aoMudar: (f: (e: EstadoDoInicio) => void) => { ouvir = f; return () => {}; } },
    temApp: () => true, irParaTela: () => Promise.resolve(),
  } as unknown as Motor;
  const tela = telaInicio.criar({ motor } as ContextoDaTela);
  const raiz = tela.elemento as unknown as No;
  raiz.clientWidth = 1200;
  const comecar = (): No => raiz.querySelectorAll("button").find((b) => b.className.includes("tx-comecar"))!;
  const vezes = (): number => pedidos.filter((p) => p === "comecar").length;
  const respirar = (): Promise<void> => new Promise((r) => setTimeout(r, 0));
  tela.abrir();
  await respirar();
  assert.ok(pedidos.includes("painel true"));

  agora += 5000;
  ouvir({ ...base, convites: [{ id: "c-1", nome: "Lia", conectando: false }] });
  agora += 200;
  comecar().click();
  assert.equal(vezes(), 1);

  ouvir({ ...base, minha }); // a live começou: o painel sai
  assert.equal(comecar(), undefined);
  assert.ok(pedidos.includes("painel false"));
  agora += 60_000;
  ouvir(base); // "Parar transmissão" deu lugar ao painel: o segundo clique do mesmo gesto não começa outra live
  await respirar();
  agora += 200;
  comecar().click();
  assert.equal(vezes(), 1);
  agora += 1500;
  comecar().click();
  assert.equal(vezes(), 2);
  // vale a fonte que estava à vista no aperto do mouse; pelo teclado, a de agora
  const mudarPara = (selecionada: string, depois = 5000): void => { agora += 5000; ouvirTransmitir({ ...preparo, fontes: { ...preparo.fontes!, selecionada } }); agora += depois; };
  const [a, b] = preparo.fontes!.itens;
  mudarPara(a!.id);
  comecar().disparar("pointerdown");
  mudarPara(b!.id);
  comecar().click();
  assert.equal(fonteDoPedido, a!.id);
  mudarPara(a!.id);
  comecar().disparar("pointerdown");
  comecar().disparar("pointerleave"); // no toque ele vem antes do click, com o dedo já solto
  mudarPara(b!.id);
  comecar().click();
  assert.equal(fonteDoPedido, a!.id);
  mudarPara(a!.id);
  comecar().disparar("pointerdown");
  comecar().disparar("pointerleave", 1); // arrastou para fora
  mudarPara(b!.id);
  comecar().click();
  assert.equal(fonteDoPedido, b!.id);
  // o app trocou a marcada agora há pouco: a pessoa ainda não viu, e o pedido leva a anterior
  mudarPara(b!.id);
  mudarPara(a!.id, 100);
  comecar().disparar("pointerdown");
  comecar().click();
  assert.equal(fonteDoPedido, b!.id);
  tela.sair!();
  performance.now = relogio;
  delete (globalThis as unknown as Record<string, unknown>)["document"];
});

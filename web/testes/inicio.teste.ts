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
  acaoDaLive, assinaturaDoLayout, chaveDosRostos, cliqueCedoDemais, inicialDe, miniaturasAPedir, mostraPainel, ordenarEstavel, outroAlvoAqui, textoDeApoio, textoDeAssistindo, vazioDoInicio,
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
  const minha = { jogo: "J", qualidade: "Q", tempo: "agora", assistindo: 0, previa: false, privada: false, linkDaLive: false };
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
  assert.equal(vazioDoInicio({ ...base, minha: { jogo: "J", qualidade: "Q", tempo: "agora", assistindo: 0, previa: false, privada: false, linkDaLive: false } }), "so");
  assert.equal(vazioDoInicio({ ...base, sala: { situacao: "fora", frase: "Entrando..." } }), "nada");
  assert.equal(vazioDoInicio({ ...base, sala: { situacao: "semGrupo", frase: "x" } }), "semGrupo");
  // com a minha live ou live de amigo, o aviso da sala continua como era: nada some
  assert.equal(vazioDoInicio({ ...base, sala: { situacao: "semGrupo", frase: "x" }, minha: { jogo: "J", qualidade: "Q", tempo: "agora", assistindo: 0, previa: false, privada: false, linkDaLive: false } }), "nada");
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
  assert.equal(cliqueCedoDemais(1000, 1399), true);
  assert.equal(cliqueCedoDemais(1000, 1400), false); // só o tempo de um clique duplo
});

test("o clique só é de outro se havia outro alvo naquele ponto, no tempo de um clique duplo", () => {
  const parar = { alvo: "parar", left: 0, top: 0, right: 100, bottom: 40, ate: 1000 };
  assert.equal(outroAlvoAqui([parar], "assistir", 50, 20, 1200), parar);
  assert.equal(outroAlvoAqui([parar], "parar", 50, 20, 1200), null); // o mesmo botão
  assert.equal(outroAlvoAqui([parar], "assistir", 50, 40, 1200), null); // ao lado
  assert.equal(outroAlvoAqui([parar], "assistir", 50, 20, 1400), null); // já é outro clique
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

// o cartão das outras versões (outras-versoes.teste.ts): aqui ele não tem o que mostrar
const semCartao = { obter: () => Promise.resolve({ faltam: [] }), acao: () => Promise.resolve({}), aoMudar: () => () => {} };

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
  private naCaptura: { tipo: string; fazer: (e: unknown) => void }[] = [];
  /** Onde o teste diz que cada nó está; sem isso, nenhum ocupa lugar. */
  static medir: (no: No) => { left: number; top: number; right: number; bottom: number } | null = () => null;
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
  querySelectorAll(seletor: string): No[] { return this.todos().filter((n) => n.casa(seletor)); }
  private casa(seletor: string): boolean { return seletor.split(", ").some((s) => s.startsWith(".") ? this.className.split(" ").includes(s.slice(1)) : this.tag === s); }
  closest(seletor: string): No | null { return this.casa(seletor) ? this : this.pai?.closest(seletor) ?? null; }
  getBoundingClientRect() {
    const r = No.medir(this) ?? { left: 0, top: 0, right: 0, bottom: 0 };
    return { ...r, x: r.left, y: r.top, width: r.right - r.left, height: r.bottom - r.top };
  }
  /** Um clique de mouse no meio do nó, com a captura dos pais antes; `click()` é o da própria página. */
  clicarComMouse(): void {
    const { left, top, right, bottom } = this.getBoundingClientRect();
    this.soltarClique({ detail: 1, isTrusted: true, target: this, clientX: (left + right) / 2, clientY: (top + bottom) / 2 });
  }
  private soltarClique(e: { detail: number; isTrusted: boolean; target: No; clientX: number; clientY: number }): void {
    const caminho: No[] = [];
    for (let no: No | null = this; no !== null; no = no.pai) caminho.unshift(no);
    for (const tipo of e.isTrusted ? ["pointerdown", "click"] : ["click"]) for (const no of caminho) for (const o of no.naCaptura) if (o.tipo === tipo) o.fazer({ ...e, timeStamp: performance.now() });
    for (const f of this.ouvintes.get("click") ?? []) f({ buttons: 0 });
  }
  addEventListener(tipo: string, fazer: (e: { buttons: number }) => void, captura = false): void { if (captura) { this.naCaptura.push({ tipo, fazer: fazer as (e: unknown) => void }); return; } this.ouvintes.set(tipo, [...(this.ouvintes.get(tipo) ?? []), fazer]); }
  disparar(tipo: string, buttons = 0): void { for (const f of this.ouvintes.get(tipo) ?? []) f({ buttons }); }
  click(): void { this.soltarClique({ detail: 0, isTrusted: false, target: this, clientX: 0, clientY: 0 }); }
  /** Enter com o foco no nó. */
  teclar(): void { this.soltarClique({ detail: 0, isTrusted: true, target: this, clientX: 0, clientY: 0 }); }
  /** O último nó que recebeu o foco. */
  static focado: No | null = null;
  focus(): void { No.focado = this; }
}

test("o clique só é ignorado onde havia outro botão; o que ficou parado ou apareceu no vazio responde na hora", async () => {
  let agora = 10_000;
  const relogio = performance.now;
  performance.now = () => agora;
  const corpo = new No("body");
  (globalThis as unknown as Record<string, unknown>)["document"] = {
    activeElement: null, body: corpo, createElement: (tag: string) => new No(tag), createElementNS: (_: string, tag: string) => new No(tag),
  };

  const pedidos: string[] = [];
  let ultimosDados: unknown = null;
  let ouvir: (e: EstadoDoInicio) => void = () => {};
  const minha = { jogo: "J", qualidade: "Q", tempo: "agora", assistindo: 2, previa: false, privada: false, linkDaLive: false };
  const comConvite: EstadoDoInicio = { ...base, minha, convites: [{ id: "c-1", nome: "Lia", conectando: false }, { id: "c-2", nome: "Bia", conectando: false }] };
  const motor = {
    modulo: (nome: string) => nome === "outrasversoes" ? semCartao : nome === "pedidosarquivo" ? { obter: () => Promise.resolve({ pedidos: [] }), acao: () => Promise.resolve({}), aoMudar: () => () => {} } : ({
      obter: () => Promise.resolve(comConvite).then((e) => { ouvir(e); return e; }),
      acao: (nome: string, dados?: unknown) => { pedidos.push(nome); ultimosDados = dados; return Promise.resolve({}); },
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

  // uma coluna só, 40 px por botão ou imagem à vista
  const aVista = (): No[] => raiz.todos().filter((n) => (n.tag === "button" || n.className === "ini-tela") && !n.hidden);
  No.medir = (no) => { const i = aVista().indexOf(no); return i < 0 ? null : { left: 0, top: i * 40, right: 100, bottom: i * 40 + 40 }; };

  agora += 5000;
  botao("Recusar").clicarComMouse();
  ouvir({ ...comConvite, convites: comConvite.convites.slice(1) });
  agora += 200; // o segundo clique do mesmo gesto cai no convite que subiu
  botao("Recusar").clicarComMouse();
  botao("Recusar").clicarComMouse();
  assert.deepEqual(pedidos, ["recusar", "cliqueIgnorado"]);
  assert.equal(corpo.textContent, ""); // nenhum aviso na tela

  // a minha transmissão não saiu do lugar: para no primeiro clique
  botao("Parar transmissão").clicarComMouse();
  assert.equal(pedidos.at(-1), "encerrar");
  assert.equal(botao("Parar transmissão").getAttribute("aria-disabled"), "true"); // em trabalho, sem perder o foco

  // a live que acabou de aparecer onde não havia nada abre no primeiro clique, no botão e na imagem
  agora += 5000;
  ouvir(base);
  agora += 5000;
  const comLive = { ...base, lives: [liveDeExemplo("a", "A")] };
  const mumu = botao("Transmitir");
  mumu.hidden = true; // longe do cartão
  ouvir(comLive);
  agora += 100;
  botao("Assistir").clicarComMouse();
  assert.equal(pedidos.at(-1), "assistir");
  await new Promise<void>((r) => setTimeout(r, 0));
  raiz.todos().find((n) => n.className === "ini-tela")!.clicarComMouse();
  assert.equal(pedidos.filter((p) => p === "assistir").length, 2);

  // a minha live entra em cima e empurra a do amigo: o clique que cai onde ela estava era para ela
  await new Promise<void>((r) => setTimeout(r, 0));
  agora += 5000;
  ouvir({ ...comLive, minha });
  agora += 200;
  const antes = pedidos.length;
  botao("Ver sua prévia").clicarComMouse(); // onde estava a imagem da live
  assert.deepEqual(pedidos.slice(antes), ["cliqueIgnorado"]);
  // meio segundo depois da mudança, qualquer botão responde
  agora += 250;
  botao("Ver sua prévia").clicarComMouse();
  assert.deepEqual(pedidos.slice(antes), ["cliqueIgnorado", "previa"]);

  // o link da live: o botão só existe quando o app diz que vale, leva onde está para o menu de grupos, e a chegada dele é mudança de lugar (guarda do clique)
  assert.equal(botao("Copiar link da live"), undefined);
  assert.ok(assinaturaDoLayout({ ...comLive, minha }) !== assinaturaDoLayout({ ...comLive, minha: { ...minha, linkDaLive: true } }));
  await new Promise<void>((r) => setTimeout(r, 0));
  agora += 5000;
  ouvir({ ...comLive, minha: { ...minha, linkDaLive: true } });
  agora += 5000;
  const lugar = aVista().indexOf(botao("Copiar link da live")) * 40;
  botao("Copiar link da live").clicarComMouse();
  assert.equal(pedidos.pop(), "copiarLink");
  assert.deepEqual(ultimosDados, { x: 0, y: lugar, largura: 100, altura: 40 });
  // pelo teclado, com o botão rolado para fora da vista: o app recusaria a posição negativa
  await new Promise<void>((r) => setTimeout(r, 0));
  const medir = No.medir;
  No.medir = (no) => { const r = medir(no); return r === null ? null : { ...r, top: r.top - 900, bottom: r.bottom - 900 }; };
  botao("Copiar link da live").teclar();
  No.medir = medir;
  assert.equal(pedidos.pop(), "copiarLink");
  assert.deepEqual(ultimosDados, { x: 0, y: 0, largura: 100, altura: 40 });
  await new Promise<void>((r) => setTimeout(r, 0));
  // o botão do link sai do meio: o foco fica no mesmo botão, e nunca cai em "Parar transmissão"
  const documento = (globalThis as unknown as { document: { activeElement: No | null } }).document;
  documento.activeElement = botao("Ajustar");
  ouvir({ ...comLive, minha });
  assert.equal(No.focado?.textContent, "Ajustar");
  assert.equal(botao("Copiar link da live"), undefined);
  ouvir({ ...comLive, minha: { ...minha, linkDaLive: true } });
  documento.activeElement = botao("Copiar link da live");
  ouvir({ ...comLive, minha });
  assert.equal(No.focado?.textContent, "Ver sua prévia");
  documento.activeElement = null;

  // pelo teclado também: o segundo Enter não fecha a prévia que o primeiro abriu
  await new Promise<void>((r) => setTimeout(r, 0));
  agora += 5000;
  botao("Ver sua prévia").teclar();
  ouvir({ ...comLive, minha: { ...minha, previa: true } });
  agora += 200;
  botao("Fechar sua prévia").teclar();
  assert.deepEqual(pedidos.slice(antes).filter((p) => p !== "miniatura"), ["cliqueIgnorado", "previa", "previa", "cliqueIgnorado"]);

  // voltando à tela, o desenho velho que ficou à vista por um instante não conta
  agora += 5000;
  tela.sair!();
  tela.abrir();
  agora += 50;
  ouvir({ ...comLive, lives: [liveDeExemplo("b", "B")] });
  agora += 700;
  botao("Assistir").clicarComMouse();
  assert.equal(pedidos.at(-1), "assistir");
  await new Promise<void>((r) => setTimeout(r, 0));

  // a janela voltou do jogo: outra live no lugar da que acabou abre no primeiro clique
  agora += 60_000;
  ouvir({ ...comLive, lives: [liveDeExemplo("c", "C")] });
  agora += 200;
  const vezes = pedidos.filter((p) => p === "assistir").length;
  botao("Assistir").clicarComMouse();
  assert.equal(pedidos.filter((p) => p === "assistir").length, vezes + 1);
  // com a pessoa na página, não: ela mirava a outra
  ouvir({ ...comLive, lives: [liveDeExemplo("d", "D")] });
  agora += 200;
  botao("Assistir").clicarComMouse();
  assert.equal(pedidos.filter((p) => p === "assistir").length, vezes + 1);

  // aceitou um convite, ele acabou e o seguinte subiu: o clique repetido não aceita o da outra pessoa
  agora += 5000;
  const [lia, bia] = comConvite.convites;
  ouvir({ ...base, convites: [lia!, bia!] });
  agora += 5000;
  botao("Aceitar").clicarComMouse();
  ouvir({ ...base, convites: [{ ...lia!, conectando: true }, bia!] });
  agora += 2000;
  ouvir({ ...base, convites: [bia!] });
  agora += 200;
  assert.equal(raiz.querySelectorAll("button").filter((b) => b.textContent === "Aceitar").length, 1); // só o da Bia
  botao("Aceitar").clicarComMouse();
  assert.equal(pedidos.filter((p) => p === "aceitar").length, 1);
  await new Promise<void>((r) => setTimeout(r, 0)); // a resposta do `obter` da volta ainda desenha
  No.medir = () => null;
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
  const minha = { jogo: "J", qualidade: "Q", tempo: "agora", assistindo: 0, previa: false, privada: false, linkDaLive: false };
  const preparo = preparoDeExemplo();
  let fonteDoPedido: string | undefined;
  let ouvirTransmitir: (e: typeof preparo) => void = () => {};
  const motor = {
    modulo: (nome: string) => nome === "outrasversoes" ? semCartao : nome === "pedidosarquivo" ? { obter: () => Promise.resolve({ pedidos: [] }), acao: () => Promise.resolve({}), aoMudar: () => () => {} }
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
  agora += 200;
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

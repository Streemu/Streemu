// A fila de perguntas (web/src/dialogo.ts), sem navegador: o desenho é de mentira. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import type { PedidoDeDialogo } from "../src/contrato";
import { botaoPrincipal, criarFilaDeDialogos, ligarDialogosDoApp, perguntar, type RespostaDeDialogo } from "../src/dialogo";
import { criarPonte, type Transporte } from "../src/ponte";

const PEDIDO: PedidoDeDialogo = { titulo: "Sair", texto: "Sair do grupo?", botoes: [{ id: "nao", rotulo: "Ficar" }, { id: "sair", rotulo: "Sair", tipo: "perigo" }] };

function desenhoDeTeste() {
  const abertas: { pedido: PedidoDeDialogo; responder: (r: RespostaDeDialogo) => void; tirada: boolean }[] = [];
  const fila = criarFilaDeDialogos((pedido, responder) => {
    const caixa = { pedido, responder, tirada: false };
    abertas.push(caixa);
    return () => { caixa.tirada = true; };
  });
  return { fila, abertas };
}

test("uma caixa por vez, em ordem; clique dobrado não responde a seguinte", async () => {
  const d = desenhoDeTeste();
  const a = d.fila.perguntar(PEDIDO);
  const b = d.fila.perguntar({ ...PEDIDO, titulo: "Outra" });
  assert.equal(d.abertas.length, 1);
  d.abertas[0]!.responder({ botao: "sair" });
  d.abertas[0]!.responder({ botao: "nao" });
  assert.deepEqual(await a, { botao: "sair" });
  assert.equal(d.abertas[0]!.tirada, true);
  assert.equal(d.abertas.length, 2);
  assert.equal(d.abertas[1]!.tirada, false);
  d.abertas[1]!.responder({ botao: null });
  assert.deepEqual(await b, { botao: null });
});

test("cancelar tira a aberta ou a que está na fila", async () => {
  const d = desenhoDeTeste();
  const a = d.fila.perguntar(PEDIDO, "d1");
  const b = d.fila.perguntar(PEDIDO, "d2");
  d.fila.cancelar("d2");
  assert.deepEqual(await b, { botao: null });
  d.fila.cancelar("d1");
  assert.deepEqual(await a, { botao: null });
  assert.equal(d.abertas.length, 1);
  assert.equal(d.abertas[0]!.tirada, true);
});

test("o principal é o padrão pedido, senão o primeiro que não é neutro", () => {
  assert.equal(botaoPrincipal(PEDIDO).id, "sair");
  assert.equal(botaoPrincipal({ ...PEDIDO, padrao: "nao" }).id, "nao");
});

test("os eventos do app abrem, fecham e avisam; a resposta volta em dialogo.responder", async () => {
  const enviadas: Record<string, unknown>[] = [];
  let receber: (m: unknown) => void = () => {};
  const transporte: Transporte = { enviar: (m) => { enviadas.push(m as Record<string, unknown>); }, aoReceber: (o) => { receber = o; return () => {}; } };
  const ponte = criarPonte(transporte);
  const d = desenhoDeTeste();
  const avisos: string[] = [];
  const parar = ligarDialogosDoApp(ponte, d.fila, (texto) => { avisos.push(texto); });
  receber({ v: 1, tipo: "aviso.mostrar", dados: { texto: "Salvo.", tipo: "sucesso" } });
  assert.deepEqual(avisos, ["Salvo."]);
  receber({ v: 1, tipo: "dialogo.abrir", dados: { ...PEDIDO, id: "d7" } });
  d.abertas[0]!.responder({ botao: null });
  await Promise.resolve();
  assert.equal(enviadas[0]!["tipo"], "dialogo.aberto"); // "chegou", antes da resposta
  assert.deepEqual(enviadas[0]!["dados"], { id: "d7" });
  assert.equal(enviadas[1]!["tipo"], "dialogo.responder");
  assert.deepEqual(enviadas[1]!["dados"], { id: "d7" });
  receber({ v: 1, tipo: "dialogo.abrir", dados: { ...PEDIDO, id: "d8" } });
  receber({ v: 1, tipo: "dialogo.fechar", dados: { id: "d8" } });
  assert.equal(d.abertas[1]!.tirada, true);
  parar();
  ponte.encerrar();
});

/** DOM mínimo: só o que o desenho do diálogo toca. `longo` faz o texto não caber. */
async function comDom(longo: boolean, pedido: PedidoDeDialogo, corpo: (d: {
  caixa: NoDeTeste; texto: NoDeTeste; focaveis: NoDeTeste[]; foco: () => NoDeTeste | null; tecla: (key: string, shiftKey?: boolean) => void; campo: NoDeTeste | undefined; resposta: Promise<RespostaDeDialogo>;
}) => void | Promise<void>): Promise<void> {
  type Fn = (e: unknown) => void;
  const g = globalThis as unknown as Record<string, unknown>;
  const nos: NoDeTeste[] = [];
  class No implements NoDeTeste {
    className = ""; textContent = ""; value = ""; inert = false; isConnected = true;
    atributos: Record<string, string> = {}; filhos: No[] = []; ouvintes: Record<string, Fn> = {}; tag: string;
    constructor(tag: string) { this.tag = tag; nos.push(this); }
    get id(): string { return this.atributos["id"] ?? ""; }
    get scrollHeight(): number { return longo && this.className === "dlg-texto" ? 900 : 40; }
    get clientHeight(): number { return 40; }
    setAttribute(chave: string, valor: string): void { this.atributos[chave] = valor; }
    append(...filhos: No[]): void { this.filhos.push(...filhos); }
    addEventListener(tipo: string, f: Fn): void { this.ouvintes[tipo] = f; }
    querySelectorAll(): No[] { return this.filhos.flatMap((f) => [...(f.tag === "input" || f.tag === "button" || f.atributos["tabindex"] === "0" ? [f] : []), ...f.querySelectorAll()]); }
    focus(): void { documento.activeElement = this; }
    select(): void { /* sem efeito */ }
    remove(): void { /* sem efeito */ }
  }
  const documento = { activeElement: null as No | null, body: null as unknown as No, createElement: (tag: string) => new No(tag), getElementById: () => null };
  g["document"] = documento;
  try {
    documento.body = new No("body");
    const resposta = perguntar(pedido);
    const caixa = nos.find((n) => n.className === "dlg")!;
    const fundo = nos.find((n) => n.className === "dlg-fundo")!;
    const tecla = (key: string, shiftKey = false): void => fundo.ouvintes["keydown"]!({ key, shiftKey, target: documento.activeElement, preventDefault: () => undefined, stopPropagation: () => undefined });
    try {
      await corpo({
      caixa, texto: nos.find((n) => n.className === "dlg-texto")!, focaveis: caixa.querySelectorAll!(), foco: () => documento.activeElement, tecla,
      campo: nos.find((n) => n.tag === "input"), resposta,
      });
    } finally {
      tecla("Escape"); // a fila é do módulo: uma caixa aberta prenderia o teste seguinte
      await resposta;
    }
  } finally {
    delete g["document"];
  }
}

interface NoDeTeste {
  readonly tag: string;
  className: string;
  readonly ouvintes: Record<string, (e: unknown) => void>;
  value: string;
  readonly atributos: Record<string, string>;
  focus(): void;
  querySelectorAll?(): NoDeTeste[];
}

test("clicar no texto foca a caixa (tabindex -1) e o Tab e o Esc seguem valendo", async () => {
  await comDom(false, PEDIDO, async (d) => {
    assert.equal(d.caixa.atributos["tabindex"], "-1");
    assert.equal(d.texto.atributos["tabindex"], undefined);
    d.caixa.focus(); // o que o navegador faz no clique no texto
    d.tecla("Tab");
    assert.equal(d.foco(), d.focaveis[0]);
    d.caixa.focus();
    d.tecla("Tab", true);
    assert.equal(d.foco(), d.focaveis[d.focaveis.length - 1]);
    d.caixa.focus();
    d.tecla("Escape");
    assert.deepEqual(await d.resposta, { botao: null });
  });
});

test("texto longo entra no teclado, mas a caixa abre com o foco no botão, fora da área que rola", async () => {
  await comDom(true, PEDIDO, (d) => {
    assert.equal(d.texto.atributos["tabindex"], "0");
    assert.equal(d.foco()?.tag, "button");
    d.tecla("Tab", true); // do botão seguro volta ao texto
    assert.equal(d.foco(), d.texto);
  });
});

test("a pergunta com prazo some sozinha só com o campo vazio", async () => {
  const pedido: PedidoDeDialogo = { titulo: "Problema marcado", texto: "O que houve?", botoes: [{ id: "enviar", rotulo: "Enviar", tipo: "primario" }], campo: { maximo: 500 }, expiraSemTexto: 0.02 };
  const passar = (): Promise<void> => new Promise((r) => setTimeout(r, 80));
  await comDom(false, pedido, async (d) => { await passar(); assert.deepEqual(await d.resposta, { botao: null }); });
  await comDom(false, pedido, async (d) => {
    d.campo!.value = "travou";
    let respondeu = false;
    void d.resposta.then(() => { respondeu = true; });
    await passar();
    assert.equal(respondeu, false);
  });
});

test("a tela que sai cancela só as perguntas dela; as do app ficam", async () => {
  const d = desenhoDeTeste();
  const doApp = d.fila.perguntar(PEDIDO, "d1");
  const daTela = d.fila.perguntar(PEDIDO);
  const outraDoApp = d.fila.perguntar(PEDIDO, "d2");
  d.fila.cancelarLocais();
  assert.deepEqual(await daTela, { botao: null });
  assert.equal(d.abertas[0]!.tirada, false);
  d.abertas[0]!.responder({ botao: "sair" });
  assert.deepEqual(await doApp, { botao: "sair" });
  d.abertas[1]!.responder({ botao: "nao" });
  assert.deepEqual(await outraDoApp, { botao: "nao" });
  const aberta = d.fila.perguntar(PEDIDO);
  d.fila.cancelarLocais();
  assert.deepEqual(await aberta, { botao: null });
});

test("uma caixa que não desenha vale como cancelar e a fila anda", async () => {
  let vez = 0;
  let responder: (r: RespostaDeDialogo) => void = () => {};
  const fila = criarFilaDeDialogos((_pedido, r) => {
    if (++vez === 1) throw new Error("desenho quebrado");
    responder = r;
    return () => {};
  });
  const a = fila.perguntar(PEDIDO);
  const b = fila.perguntar(PEDIDO);
  assert.deepEqual(await a, { botao: null });
  responder({ botao: "sair" });
  assert.deepEqual(await b, { botao: "sair" });
});

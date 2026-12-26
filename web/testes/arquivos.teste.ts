// A tela Arquivos sem navegador: as regras puras (telas/arquivos-modelo.ts), a lista por chave que não mexe em quem está no lugar, e as ações com o app de mentira. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import { criarModulo } from "../src/modulo";
import { criarCanalFalso } from "../src/modulos-falsos/canal";
import { MODULOS_DE_ARQUIVOS } from "../src/modulos-falsos/arquivos";
import { ErroDaPonte } from "../src/ponte";
import { listaComTrava, listaPorChave, type Peca } from "../src/telas/arquivos-linhas";
import { ESPERA_DO_HISTORICO_MS, TRAVA_DE_CLIQUE_MS, assinaturaDasAcoes, criarEsperaDoHistorico, filtrarAmigos, fracaoDaBarra, mandarSoltos, mudouDeLugar, type Amigo, type EstadoDeArquivos, type EstadoDoHistorico, type EstadoDosPedidos } from "../src/telas/arquivos-modelo";

const amigo = (apelido: string): Amigo => ({ id: `c-${apelido}`, apelido, letra: apelido.slice(0, 1), foto: null, corDoNome: null, insignia: null });

test("a busca de amigo ignora acentos e maiúsculas; vazia mostra todos", () => {
  const todos = [amigo("Ígor"), amigo("Lia"), amigo("Bia")];
  assert.deepEqual(filtrarAmigos(todos, "  ").map((a) => a.apelido), ["Ígor", "Lia", "Bia"]);
  assert.deepEqual(filtrarAmigos(todos, "igor").map((a) => a.apelido), ["Ígor"]);
  assert.deepEqual(filtrarAmigos(todos, "IA").map((a) => a.apelido), ["Lia", "Bia"]);
  assert.deepEqual(filtrarAmigos(todos, "zz"), []);
});

test("a barra fica entre 0 e 1", () => {
  assert.equal(fracaoDaBarra(-5), 0);
  assert.equal(fracaoDaBarra(42), 0.42);
  assert.equal(fracaoDaBarra(300), 1);
});

test("os botões só são refeitos quando mudam", () => {
  const um = [{ texto: "Cancelar", principal: false, codigo: "cancelar" }];
  assert.equal(assinaturaDasAcoes(um), assinaturaDasAcoes([...um]));
  assert.ok(assinaturaDasAcoes(um) !== assinaturaDasAcoes([{ ...um[0]!, texto: "Cancelar pedido" }]));
});

test("arquivos soltos vão com os objetos ao app; sem o recurso, não manda nada", () => {
  const enviados: unknown[][] = [];
  const app = { postMessageWithAdditionalObjects: (m: unknown, o: ArrayLike<unknown>) => { enviados.push([m, o]); } };
  const soltos = [{ name: "a.txt" }];
  assert.equal(mandarSoltos(app, soltos), true);
  assert.deepEqual(enviados, [["arquivos.soltos", soltos]]);
  assert.equal(mandarSoltos(app, []), false);
  assert.equal(mandarSoltos(undefined, soltos), false);
  assert.equal(mandarSoltos({ postMessage: () => {} }, soltos), false);
});

// ---- a lista por chave, com um "DOM" mínimo

class Filho {
  pai: Pai | null = null;
  constructor(readonly id: string) {}
  get nextElementSibling(): Filho | null { return this.pai?.filhos[this.pai.filhos.indexOf(this) + 1] ?? null; }
  remove(): void { if (this.pai) this.pai.filhos.splice(this.pai.filhos.indexOf(this), 1); this.pai = null; }
}
class Pai {
  filhos: Filho[] = [];
  movidos: string[] = [];
  get firstElementChild(): Filho | null { return this.filhos[0] ?? null; }
  insertBefore(novo: Filho, antes: Filho | null): void {
    novo.remove();
    novo.pai = this;
    this.filhos.splice(antes === null ? this.filhos.length : this.filhos.indexOf(antes), 0, novo);
    this.movidos.push(novo.id);
  }
}

test("a lista por chave atualiza quem fica, tira quem saiu e não move quem está no lugar", () => {
  const pai = new Pai();
  const criados: string[] = [];
  const vistos = new Map<string, number>();
  const acertar = listaPorChave<{ id: string; n: number }>(pai as unknown as HTMLElement, (i) => i.id, (i): Peca<{ id: string; n: number }> => {
    criados.push(i.id);
    return { no: new Filho(i.id) as unknown as HTMLElement, atualizar: (x) => { vistos.set(x.id, x.n); } };
  });
  acertar([{ id: "a", n: 1 }, { id: "b", n: 1 }]);
  pai.movidos.length = 0;
  acertar([{ id: "a", n: 2 }, { id: "b", n: 1 }]); // progresso: nada é movido nem recriado
  assert.deepEqual(pai.movidos, []);
  assert.equal(vistos.get("a"), 2);
  acertar([{ id: "c", n: 1 }, { id: "b", n: 1 }]);
  assert.deepEqual(pai.filhos.map((f) => f.id), ["c", "b"]);
  assert.deepEqual(criados, ["a", "b", "c"]);
});

// ---- clique duplo e linha nova debaixo do ponteiro

test("a lista se rearranja quando alguém sai ou troca de posição, não quando entra no fim", () => {
  assert.equal(mudouDeLugar([], ["a"]), false);
  assert.equal(mudouDeLugar(["a"], ["a", "b"]), false);
  assert.equal(mudouDeLugar(["a", "b"], ["b"]), true);
  assert.equal(mudouDeLugar(["a", "b"], ["a"]), true);
  assert.equal(mudouDeLugar(["a", "b"], ["b", "a"]), true);
});

test("depois de um pedido sair, o segundo clique não atinge o do outro amigo por 1,5 s", () => {
  let agora = 0;
  let clicar: (e: { preventDefault(): void; stopPropagation(): void }) => void = () => {};
  const pai = new Pai() as Pai & { addEventListener: (t: string, f: typeof clicar) => void };
  pai.addEventListener = (_t, f) => { clicar = f; };
  const acertar = listaComTrava<string>(pai as unknown as HTMLElement, (i) => i, (i): Peca<string> => ({ no: new Filho(i) as unknown as HTMLElement, atualizar: () => {} }), () => agora);
  const ignorou = (): boolean => { let sim = false; clicar({ preventDefault: () => { sim = true; }, stopPropagation: () => {} }); return sim; };
  acertar(["lia", "bia"]);
  assert.equal(ignorou(), false);
  agora = 100;
  acertar(["bia"]); // o da Lia saiu: o da Bia subiu para o lugar
  assert.equal(ignorou(), true);
  agora = 100 + TRAVA_DE_CLIQUE_MS - 1;
  acertar(["bia"]); // o progresso não renova a trava
  assert.equal(ignorou(), true);
  agora = 100 + TRAVA_DE_CLIQUE_MS;
  assert.equal(ignorou(), false);
});

test("linha nova do histórico espera o ponteiro sair, até o teto", () => {
  const linha = (id: string) => ({ id, letra: "L", titulo: id, apoio: "", selo: null, tom: null, pct: null, acoes: [] });
  const estado = (...ids: string[]): EstadoDoHistorico => ({ recebidos: ids.map(linha), enviados: [] });
  const vistos: string[][] = [];
  let ocupada = false;
  let vencer: (() => void) | null = null;
  let prazo = 0;
  const espera = criarEsperaDoHistorico((e) => vistos.push(e.recebidos.map((i) => i.id)), {
    ocupada: () => ocupada,
    prazo: (fim, ms) => { vencer = fim; prazo = ms; return () => { vencer = null; }; },
  });
  espera.receber(estado("a"));
  ocupada = true;
  espera.receber(estado("a")); // nada novo: aplica na hora
  espera.receber(estado("b", "a"));
  assert.deepEqual(vistos, [["a"], ["a"]]);
  espera.liberar(); // ainda na lista (o foco andou dentro dela)
  assert.equal(vistos.length, 2);
  ocupada = false;
  espera.liberar();
  assert.deepEqual(vistos.at(-1), ["b", "a"]);

  ocupada = true;
  espera.receber(estado("c", "b", "a"));
  assert.equal(prazo, ESPERA_DO_HISTORICO_MS);
  (vencer as unknown as () => void)(); // parada em cima: entra assim mesmo
  assert.deepEqual(vistos.at(-1), ["c", "b", "a"]);
  espera.receber(estado("b")); // limpar ou tirar não espera
  assert.deepEqual(vistos.at(-1), ["b"]);
});

// ---- as ações com o app de mentira

const canal = () => criarCanalFalso(MODULOS_DE_ARQUIVOS);
const frase = (esperada: RegExp) => (e: unknown): boolean => e instanceof ErroDaPonte && esperada.test(e.frase);

test("escolher o amigo libera o envio e enviar limpa os escolhidos", async () => {
  const c = canal();
  const modulo = criarModulo<EstadoDeArquivos>(c, "arquivos");
  const inicial = await modulo.obter();
  assert.equal(inicial.podeEnviar, false);
  assert.equal(inicial.rodape, "2 arquivos · Escolha para quem enviar");
  await assert.rejects(modulo.acao("enviar"), (e: unknown) => e instanceof ErroDaPonte);
  await modulo.acao("amigo", { id: "c-amigo0" });
  assert.equal(modulo.estado?.podeEnviar, true);
  await modulo.acao("enviar");
  assert.deepEqual(modulo.estado?.escolhidos, []);
  assert.equal(modulo.estado?.andamento[0]?.pedido, "pedidoNovo0001");
});

test("tirar um arquivo que já saiu e responder um pedido que mudou dão a frase", async () => {
  const modulo = criarModulo<EstadoDeArquivos>(canal(), "arquivos");
  await modulo.obter();
  await assert.rejects(modulo.acao("tirar", { id: "nao-ha" }), frase(/saiu da lista/));
  await assert.rejects(modulo.acao("pedido", { pedido: "pedidoEmCurso01", codigo: "aceitar" }), frase(/mudou/));
  await modulo.acao("pedido", { pedido: "pedidoEsperando", codigo: "recusar" });
  assert.equal(modulo.estado?.andamento.find((a) => a.pedido === "pedidoEsperando")?.selo, "Cancelado");
});

test("limpar o histórico esvazia as duas listas, e o pedido aceito na Início some", async () => {
  const c = canal();
  const historico = criarModulo<EstadoDoHistorico>(c, "arquivoshistorico");
  await historico.obter();
  await historico.acao("limpar");
  assert.deepEqual(historico.estado, { recebidos: [], enviados: [] });

  const pedidos = criarModulo<EstadoDosPedidos>(c, "pedidosarquivo");
  const antes = await pedidos.obter();
  await pedidos.acao("pedido", { pedido: antes.pedidos[0]!.pedido, codigo: "aceitar" });
  assert.deepEqual(pedidos.estado?.pedidos, []);
});

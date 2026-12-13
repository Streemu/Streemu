// Testes do Perfil (F7) sem navegador: o modelo das faixas e das molduras, o armazém (leituras que se cruzam, falha da escolha), os comandos do motor da ponte (envelope e eventos) e o motor falso, com a regra de
// escolha do app (só a insígnia da conta, moldura só até o nível alcançado). A tela com DOM é conferida pelo --ponte-check do app e pelas fotos. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import { categoriaPorId } from "../src/config-modelo";
import type { EscolhaDoPerfil, MotorDePerfil, PessoaDoPerfil, RespostaPerfilProprio } from "../src/contrato";
import { criarMotorFalso } from "../src/motor-falso";
import { criarMotorPonte } from "../src/motor-ponte";
import { criarArmazemDoPerfil } from "../src/perfil-estado";
import { criarPerfilFalso, faixaDoNivel as faixaFalsa } from "../src/perfil-falso";
import {
  FAIXAS, NIVEL_MAXIMO, cliqueNoCartao, vizinhoNoGrupo, amigosEmOrdem, contagemDeInsignias, faixaDoNivel, frasePorcentoDoNivel, inicialDe, legendaDasFaixas, molduraMostrada, nivelDaConta, nivelPorExtenso, opcaoAtual, opcoesDeMoldura,
  rotuloDoNivel, todosOsNiveis,
} from "../src/perfil-modelo";
import { dataSegura } from "../src/perfil-pecas";
import { ErroDaPonte, criarPonte } from "../src/ponte";
import type { Transporte } from "../src/ponte";

interface TransporteFalso extends Transporte {
  readonly enviadas: Array<Record<string, unknown>>;
  chegou(mensagem: unknown): void;
}

function transporteFalso(): TransporteFalso {
  const enviadas: Array<Record<string, unknown>> = [];
  const ouvintes = new Set<(mensagem: unknown) => void>();
  return {
    enviadas,
    enviar(mensagem) { enviadas.push(mensagem as Record<string, unknown>); },
    aoReceber(ouvinte) { ouvintes.add(ouvinte); return () => { ouvintes.delete(ouvinte); }; },
    chegou(mensagem) { for (const o of [...ouvintes]) o(mensagem); },
  };
}

const pessoa = (parte: Partial<PessoaDoPerfil> = {}): PessoaDoPerfil => ({ id: "c-aaaaaaaaaaaa", apelido: "Mimi", avatar: null, insignia: null, cor: null, nivel: null, nivelConta: null, online: true, eu: false, ...parte });

// ---------------------------------------------------------------- o modelo

test("as faixas fecham: Cobre 1-4, Prata 5-8, Ouro 9-12, Ametista 13-16 e Lendário 17, e nenhum nível fica sem faixa", () => {
  assert.deepEqual(FAIXAS.map((f) => [f.id, f.de, f.ate]), [["cobre", 1, 4], ["prata", 5, 8], ["ouro", 9, 12], ["ametista", 13, 16], ["lendario", 17, 17]]);
  assert.equal(todosOsNiveis().length, NIVEL_MAXIMO);
  for (const n of todosOsNiveis()) {
    const f = faixaDoNivel(n)!;
    assert.ok(n >= f.de && n <= f.ate, `o nível ${n} caiu na faixa ${f.nome}`);
    assert.equal(faixaFalsa(n), FAIXAS.indexOf(f), `o motor falso e o modelo discordam no nível ${n}`);
  }
  assert.equal(faixaDoNivel(0), null);
  assert.equal(faixaDoNivel(-3), null);
  assert.equal(faixaDoNivel(Number.NaN), null);
  assert.equal(faixaDoNivel(30)?.id, "lendario", "acima de 17 segue Lendário");
});

test("o rótulo do nível é a faixa e o número dentro dela; sem moldura e o Lendário não levam número", () => {
  assert.equal(rotuloDoNivel(0), "Sem moldura");
  assert.equal(rotuloDoNivel(1), "Cobre 1");
  assert.equal(rotuloDoNivel(4), "Cobre 4");
  assert.equal(rotuloDoNivel(5), "Prata 1");
  assert.equal(rotuloDoNivel(11), "Ouro 3");
  assert.equal(rotuloDoNivel(16), "Ametista 4");
  assert.equal(rotuloDoNivel(17), "Lendário");
  assert.equal(nivelPorExtenso(7), "Nível 7 · Prata");
  assert.equal(nivelPorExtenso(0), "Nível 0");
  assert.equal(legendaDasFaixas(), "Cobre 1-4 · Prata 5-8 · Ouro 9-12 · Ametista 13-16 · Lendário 17");
});

test("a moldura mostrada é a escolhida (nunca acima do alcançado); acompanhando, é o próprio nível", () => {
  assert.equal(molduraMostrada({ nivel: 7, moldura: null }), 7);
  assert.equal(molduraMostrada({ nivel: 7, moldura: 3 }), 3);
  assert.equal(molduraMostrada({ nivel: 7, moldura: 0 }), 0);
  assert.equal(molduraMostrada({ nivel: 7, moldura: 12 }), 7, "o servidor confere, mas a página também não passa do alcançado");
  assert.equal(molduraMostrada({ nivel: 0, moldura: null }), 0);
});

test("as molduras de uma insígnia: as alcançadas valem, as futuras ficam apagadas e a escolhida é a marcada", () => {
  const ops = opcoesDeMoldura({ nivel: 6, moldura: 3 });
  assert.equal(ops.length, 17);
  assert.deepEqual(ops.filter((o) => o.estado === "futura").map((o) => o.nivel), [7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17]);
  assert.deepEqual(ops.filter((o) => o.estado === "escolhida").map((o) => o.nivel), [3]);
  assert.equal(ops[0]!.rotulo, "Cobre 1");
  // acompanhando, nenhuma é "escolhida" (a marcada é a opção "Acompanhar o nível")
  assert.equal(opcoesDeMoldura({ nivel: 6, moldura: null }).filter((o) => o.estado === "escolhida").length, 0);
  assert.equal(opcaoAtual({ nivel: 6, moldura: null }), "acompanha");
  assert.equal(opcaoAtual({ nivel: 6, moldura: 0 }), "nenhuma");
  assert.equal(opcaoAtual({ nivel: 6, moldura: 4 }), 4);
  assert.equal(opcoesDeMoldura({ nivel: 0, moldura: null }).every((o) => o.estado === "futura"), true, "sem nível nenhuma moldura vale ainda");
});

test("os textos curtos: contagem de insígnias, nível da conta, inicial do avatar e a frase da barra de XP", () => {
  assert.equal(contagemDeInsignias(0), "Nenhuma insígnia ainda");
  assert.equal(contagemDeInsignias(1), "1 insígnia");
  assert.equal(contagemDeInsignias(12), "12 insígnias");
  assert.equal(nivelDaConta(11), "Nível 11");
  assert.equal(nivelDaConta(null), null);
  assert.equal(nivelDaConta(0), null, "sem nível a página não inventa");
  assert.equal(inicialDe("  ágata"), "Á");
  assert.equal(inicialDe(""), "?");
  assert.equal(frasePorcentoDoNivel(0.42, 7), "42% do caminho para o nível 8");
  assert.equal(frasePorcentoDoNivel(2, 7), "100% do caminho para o nível 8", "fração fora de 0 a 1 é cortada");
  assert.equal(frasePorcentoDoNivel(Number.NaN, null), "0% do caminho para o nível 1");
});

test("os amigos vêm online primeiro, cada grupo em ordem de nome, e sem a própria pessoa", () => {
  const lista = [pessoa({ id: "c-1", apelido: "Zé", online: false }), pessoa({ id: "c-2", apelido: "ana", online: true }), pessoa({ id: "c-3", apelido: "Bia", online: true }), pessoa({ id: "c-4", apelido: "eu", eu: true }), pessoa({ id: "c-5", apelido: "Ágata", online: false })];
  assert.deepEqual(amigosEmOrdem(lista).map((p) => p.apelido), ["ana", "Bia", "Ágata", "Zé"]);
});

test("só vira imagem o que o app manda em data: (PNG ou o SVG do motor falso); endereço e texto nunca", () => {
  assert.equal(dataSegura("data:image/png;base64,AAAA"), "data:image/png;base64,AAAA");
  assert.ok(dataSegura("data:image/svg+xml;utf8,%3Csvg%3E"));
  for (const ruim of ["https://servidor/arte.png", "http://x/a.png", "javascript:alert(1)", "data:text/html,<b>x</b>", "data:image/gif;base64,AAAA", "", null, undefined]) assert.equal(dataSegura(ruim), null, String(ruim));
});

test("a categoria Perfil tem tela própria e mantém a frase de que ainda não chegou para o motor que não tem Perfil", () => {
  const c = categoriaPorId("perfil")!;
  assert.equal(c.telaPropria, "perfil");
  assert.ok(c.aindaNaoChegou && c.aindaNaoChegou.length > 20);
});

// ---------------------------------------------------------------- o motor falso (a regra do app)

test("o motor falso tem Perfil rico: eu, amigos online e offline, insígnias de todas as faixas e 17 molduras", async () => {
  const p = criarMotorFalso(null).perfil!;
  assert.ok(p, "o motor falso tem perfil");
  const eu = await p.perfilObter();
  assert.equal(eu.comConta, true);
  assert.equal(eu.eu.eu, true);
  assert.equal(eu.eu.nivelConta, 7);
  assert.ok(eu.fracaoConta > 0 && eu.fracaoConta < 1);
  assert.equal(eu.total, eu.insignias.length);
  const faixas = new Set(eu.insignias.map((i) => faixaDoNivel(i.nivel)?.id ?? "nenhuma"));
  assert.deepEqual([...faixas].sort(), ["ametista", "cobre", "lendario", "nenhuma", "prata", "ouro"].sort(), "as provas precisam ver todas as faixas e uma insígnia sem moldura");
  const membros = await p.salaMembros();
  assert.equal(membros[0]!.eu, true, "a própria pessoa vem primeiro");
  assert.ok(membros.some((m) => m.online) && membros.some((m) => !m.online));
  const molduras = await p.perfilMolduras();
  assert.equal(Object.keys(molduras).length, 17);
  assert.ok(Object.values(molduras).every((m) => dataSegura(m) !== null));
});

test("escolher no motor falso: insígnia só da conta, moldura só até o nível alcançado, nula acompanha, e avisa a página", async () => {
  const p = criarPerfilFalso({ insignia: "mumu-convencida", molduras: {} });
  const avisos: string[] = [];
  p.aoMudarPerfil((quem) => avisos.push(quem));
  let r = await p.perfilEscolher({ insignia: "mumu-shiny" });
  assert.equal(r.eu.insignia, "mumu-shiny");
  assert.equal(r.eu.nivel, 12, "sem moldura escolhida acompanha o nível alcançado (12)");
  r = await p.perfilEscolher({ molduraDe: "mumu-shiny", moldura: 5 });
  assert.equal(r.eu.nivel, 5);
  assert.equal(r.insignias.find((i) => i.id === "mumu-shiny")!.moldura, 5);
  r = await p.perfilEscolher({ molduraDe: "mumu-shiny", moldura: 0 });
  assert.equal(r.eu.nivel, null, "sem moldura");
  r = await p.perfilEscolher({ molduraDe: "mumu-shiny", moldura: null });
  assert.equal(r.eu.nivel, 12, "acompanhar o nível");
  r = await p.perfilEscolher({ insignia: null });
  assert.equal(r.eu.insignia, null);
  assert.deepEqual(avisos, ["eu", "eu", "eu", "eu", "eu"]);
  await assert.rejects(p.perfilEscolher({ molduraDe: "mumu-shiny", moldura: 13 }), (e: unknown) => e instanceof ErroDaPonte && e.codigo === "valor_invalido" && e.frase.includes("ainda não foi alcançada"));
  await assert.rejects(p.perfilEscolher({ insignia: "insignia-que-nao-tenho" }), (e: unknown) => e instanceof ErroDaPonte && e.codigo === "valor_invalido");
  const antes = await p.perfilObter();
  assert.equal(antes.eu.insignia, null, "a escolha recusada não mudou nada");
});

test("o fichário de um amigo traz o nível de cada insígnia; id que não é da sala volta com a frase", async () => {
  const p = criarPerfilFalso();
  const f = await p.perfilFichario("c-dddddddddddd");
  assert.equal(f.carregando, false);
  assert.equal(f.nivelConta, 16);
  assert.deepEqual(f.insignias.map((i) => [i.id, i.nivel]), [["nuvem-fofa", 16], ["cafe-quente", 6], ["gato-cozy", 17], ["estrela-cadente", 10], ["lua-pipoca", 8]]);
  assert.equal(f.emUso, "nuvem-fofa");
  const vazio = await p.perfilFichario("c-zzzzzzzzzzzz");
  assert.ok(vazio.erro && vazio.insignias.length === 0);
});

// ---------------------------------------------------------------- o armazém

interface MotorControlado {
  readonly motor: MotorDePerfil;
  /** Responde a leitura de número `n` do perfil (cada `perfilObter` fica esperando até aqui). */
  soltar(n: number, r: RespostaPerfilProprio): void;
  avisar(quem: "eu" | "sala" | "fichario", id?: string): void;
  falhar(v: boolean): void;
  readonly escolhas: EscolhaDoPerfil[];
}

function motorControlado(): MotorControlado {
  const ouvintes = new Set<(quem: "eu" | "sala" | "fichario", id?: string) => void>();
  const pendentes: Array<(r: RespostaPerfilProprio) => void> = [];
  const escolhas: EscolhaDoPerfil[] = [];
  let falha = false;
  const escolhido: RespostaPerfilProprio = { comConta: true, carregando: false, eu: pessoa({ apelido: "escolhido", eu: true, nivelConta: 9 }), fracaoConta: 0.5, total: 0, insignias: [] };
  const motor: MotorDePerfil = {
    perfilObter: () => new Promise((resolver) => { pendentes.push(resolver); }),
    async perfilEscolher(e) {
      escolhas.push(e);
      if (falha) throw new ErroDaPonte("valor_invalido", "Essa moldura ainda não foi alcançada nessa insígnia. Escolha uma já alcançada.");
      return escolhido;
    },
    async salaMembros() { return []; },
    async perfilFichario(id) { return { id, carregando: false, insignias: [], emUso: null, nivelConta: null }; },
    async perfilMolduras() { return {}; },
    aoMudarPerfil(aoMudar) { ouvintes.add(aoMudar); return () => { ouvintes.delete(aoMudar); }; },
  };
  return {
    motor, escolhas,
    soltar: (n, r) => { pendentes[n]!(r); },
    avisar: (quem, id) => { for (const o of [...ouvintes]) o(quem, id); },
    falhar: (v) => { falha = v; },
  };
}

test("leitura que saiu antes de um estado mais novo não desenha por cima", async () => {
  const c = motorControlado();
  const a = criarArmazemDoPerfil(c.motor);
  const velha = pessoa({ apelido: "velha", eu: true });
  const nova = pessoa({ apelido: "nova", eu: true });
  const mk = (eu: PessoaDoPerfil): RespostaPerfilProprio => ({ comConta: true, carregando: false, eu, fracaoConta: 0, total: 0, insignias: [] });
  c.avisar("eu"); // leitura 0 sai
  c.avisar("eu"); // leitura 1 sai (mais nova)
  c.soltar(1, mk(nova));
  await new Promise((r) => setTimeout(r, 0));
  assert.equal(a.estado().proprio?.eu.apelido, "nova");
  c.soltar(0, mk(velha)); // a velha volta depois
  await new Promise((r) => setTimeout(r, 0));
  assert.equal(a.estado().proprio?.eu.apelido, "nova", "a leitura velha não vence");
  a.encerrar();
});

test("a escolha que o app recusa mostra a frase dele e relê o que ele tem; a que vale troca o perfil e limpa o erro", async () => {
  const c = motorControlado();
  const a = criarArmazemDoPerfil(c.motor);
  const mudancas: number[] = [];
  a.aoMudar(() => mudancas.push(1));
  c.falhar(true);
  const p = a.escolher({ molduraDe: "mumu-shiny", moldura: 15 });
  await new Promise((r) => setTimeout(r, 0));
  const mk = (nome: string): RespostaPerfilProprio => ({ comConta: true, carregando: false, eu: pessoa({ apelido: nome, eu: true }), fracaoConta: 0, total: 0, insignias: [] });
  c.soltar(0, mk("do app")); // a releitura depois da recusa
  assert.equal(await p, false);
  assert.ok(a.estado().erro.includes("ainda não foi alcançada"), "a frase do app chega à página");
  assert.equal(a.estado().proprio?.eu.apelido, "do app", "volta ao que o app tem");
  c.falhar(false);
  assert.equal(await a.escolher({ insignia: "mumu-shiny" }), true);
  assert.equal(a.estado().erro, "");
  assert.equal(a.estado().proprio?.eu.apelido, "escolhido");
  assert.ok(mudancas.length >= 2);
  assert.deepEqual(c.escolhas.map((e) => e.molduraDe ?? e.insignia), ["mumu-shiny", "mumu-shiny"]);
  a.encerrar();
});

test("o aviso de fichário chega só a quem escutou, com o id", () => {
  const c = motorControlado();
  const a = criarArmazemDoPerfil(c.motor);
  const chegou: string[] = [];
  const parar = a.aoFichario((id) => chegou.push(id));
  c.avisar("fichario", "c-bbbbbbbbbbbb");
  c.avisar("fichario"); // sem id: ignorado
  parar();
  c.avisar("fichario", "c-cccccccccccc");
  assert.deepEqual(chegou, ["c-bbbbbbbbbbbb"]);
  a.encerrar();
});

// ---------------------------------------------------------------- o motor da ponte

test("os comandos do Perfil saem no envelope certo e a resposta volta tipada; molduras ruins são descartadas", async () => {
  const t = transporteFalso();
  const motor = criarMotorPonte(criarPonte(t));
  const perfil = motor.perfil!;
  const responder = (n: number, dados: unknown): void => { const m = t.enviadas[n]!; t.chegou({ v: 1, re: m["id"], ok: true, dados }); };
  const obter = perfil.perfilObter();
  assert.equal(t.enviadas[0]!["tipo"], "conta.visual.obter");
  responder(0, { comConta: true, carregando: false, eu: pessoa({ eu: true }), fracaoConta: 0.3, total: 0, insignias: [] });
  assert.equal((await obter).fracaoConta, 0.3);

  const escolher = perfil.perfilEscolher({ molduraDe: "mumu-shiny", moldura: null });
  assert.equal(t.enviadas[1]!["tipo"], "conta.visual.escolher");
  assert.deepEqual(t.enviadas[1]!["dados"], { molduraDe: "mumu-shiny", moldura: null });
  responder(1, { comConta: true, carregando: false, eu: pessoa({ eu: true }), fracaoConta: 0, total: 0, insignias: [] });
  await escolher;

  const membros = perfil.salaMembros();
  assert.equal(t.enviadas[2]!["tipo"], "sala.membros");
  responder(2, { membros: [pessoa()] });
  assert.equal((await membros).length, 1);

  const ficha = perfil.perfilFichario("c-bbbbbbbbbbbb");
  assert.equal(t.enviadas[3]!["tipo"], "perfil.fichario");
  assert.deepEqual(t.enviadas[3]!["dados"], { id: "c-bbbbbbbbbbbb" });
  responder(3, { id: "c-bbbbbbbbbbbb", carregando: true, insignias: [], emUso: null, nivelConta: null });
  assert.equal((await ficha).carregando, true);

  const molduras = perfil.perfilMolduras();
  assert.equal(t.enviadas[4]!["tipo"], "perfil.molduras");
  responder(4, { molduras: { "1": "data:image/png;base64,AAAA", "2": "https://servidor/m2.png", "x": "data:image/png;base64,BBBB" } });
  const lidas = await molduras;
  assert.equal(lidas[1], "data:image/png;base64,AAAA");
  assert.equal(lidas[2], undefined, "endereço de fora nunca vira moldura");
});

test("a recusa do app chega como ErroDaPonte com a frase, e o perfil.mudou só chama o ouvinte com quem válido", async () => {
  const t = transporteFalso();
  const perfil = criarMotorPonte(criarPonte(t)).perfil!;
  const quem: string[] = [];
  perfil.aoMudarPerfil((q, id) => quem.push(`${q}:${id ?? ""}`));
  t.chegou({ v: 1, tipo: "perfil.mudou", dados: { quem: "eu" } });
  t.chegou({ v: 1, tipo: "perfil.mudou", dados: { quem: "sala" } });
  t.chegou({ v: 1, tipo: "perfil.mudou", dados: { quem: "fichario", id: "c-bbbbbbbbbbbb" } });
  t.chegou({ v: 1, tipo: "perfil.mudou", dados: { quem: "outro" } });
  assert.deepEqual(quem, ["eu:", "sala:", "fichario:c-bbbbbbbbbbbb"]);
  const escolher = perfil.perfilEscolher({ insignia: "nao-tenho" });
  t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: false, erro: { codigo: "valor_invalido", frase: "Essa insígnia não está na sua conta. Escolha outra." } });
  await assert.rejects(escolher, (e: unknown) => e instanceof ErroDaPonte && e.codigo === "valor_invalido" && e.frase.startsWith("Essa insígnia"));
});

// ---------------------------------------------------------------- âncora do cartão e setas do grupo (a parte pura; o DOM é conferido pelas fotos e pelo --ponte-check)

test("o clique com o cartão aberto compara pela pessoa: a mesma fecha, outra troca; sem cartão abre", () => {
  assert.equal(cliqueNoCartao(null, "c-bbbbbbbbbbbb"), "abrir");
  assert.equal(cliqueNoCartao("c-bbbbbbbbbbbb", "c-bbbbbbbbbbbb"), "fechar", "o botão foi recriado pelo desenho, mas é a mesma pessoa");
  assert.equal(cliqueNoCartao("c-bbbbbbbbbbbb", "c-cccccccccccc"), "abrir");
});

test("as setas do grupo dão a volta nas pontas e não partem de lugar nenhum", () => {
  assert.equal(vizinhoNoGrupo(5, 4, 1), 0);
  assert.equal(vizinhoNoGrupo(5, 0, -1), 4);
  assert.equal(vizinhoNoGrupo(5, 2, 1), 3);
  assert.equal(vizinhoNoGrupo(0, 0, 1), -1);
  assert.equal(vizinhoNoGrupo(5, -1, 1), -1);
});

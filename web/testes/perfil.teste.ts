// Testes do Perfil (F7) sem navegador: o modelo das faixas e das molduras, o armazém (leituras que se cruzam, falha da escolha), os comandos do motor da ponte (envelope e eventos) e o motor falso, com a regra de
// escolha do app (só a insígnia da conta, moldura só até o nível alcançado). A tela com DOM é conferida pelo --ponte-check do app e pelas fotos. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import { categoriaPorId } from "../src/config-modelo";
import type { EscolhaDoPerfil, MotorDePerfil, PessoaDoPerfil, RespostaPerfilProprio } from "../src/contrato";
import { criarMotorFalso } from "../src/motor-falso";
import { criarMotorPonte } from "../src/motor-ponte";
import { CORES, COR_DO_TEMA, TIPOS, comCampo, escaparComoJson, mesmoVisual, normalizarNome, resolverVisual, tiposDisponiveis, visualConhecido } from "../src/fichario-visual-modelo";
import { criarArmazemDoPerfil } from "../src/perfil-estado";
import { criarPerfilFalso, faixaDoNivel as faixaFalsa, novasDaProva } from "../src/perfil-falso";
import {
  FAIXAS, NIVEL_MAXIMO, cliqueNoCartao, vizinhoNoGrupo, amigosEmOrdem, contagemDeInsignias, faixaDoNivel, frasePorcentoDoNivel, inicialDe, legendaDasFaixas, molduraMostrada, nivelDaConta, nivelPorExtenso, opcaoAtual, opcoesDeMoldura,
  rotuloDoNivel, temNivelDaConta, todosOsNiveis, cartaoEscolhe,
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
  // sem nível (nulo: sem a chave das insígnias) a tela esconde o bloco do nível; nível 0 e XP em números contam como nível
  assert.equal(temNivelDaConta(null, null), false);
  assert.equal(temNivelDaConta(null, undefined), false);
  assert.equal(temNivelDaConta(0, null), true);
  assert.equal(temNivelDaConta(null, { nivel: 3, atual: 1, proximo: 40, total: 100, fracao: 0.02, texto: "x" }), true);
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
  assert.equal(eu.eu.nivelConta, 9);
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
    async ficharioOrdenar(ordem) { return { id: "eu", carregando: false, eu: true, insignias: [], emUso: null, nivelConta: null, ordem }; },
    async insigniasVistas() { return []; },
    async perfilDestacar() { return { id: "eu", carregando: false, eu: true, insignias: [], emUso: null, nivelConta: null }; },
    async ficharioVisualDefinir() { return { id: "eu", carregando: false, eu: true, insignias: [], emUso: null, nivelConta: null }; },
    async perfilMolduras() { return {}; },
    async perfilCarta() { return null; },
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

// ---------------------------------------------------------------- o destaque (spec 042, 7.8)

import { DESTAQUE_MAX, destaqueTrocado, escolhidasDoDestaque, insigniasEmDestaque, passoDoDestaque } from "../src/perfil-modelo";
import type { InsigniaDoPerfil } from "../src/contrato";

const carta = (id: string, nivel: number): InsigniaDoPerfil => ({ id, nome: id, raridade: "comum", arte: null, nivel, moldura: null });
const MINHAS = [carta("a", 2), carta("b", 9), carta("c", 5), carta("d", 9), carta("e", 1)];

test("o destaque mostra a escolha na ordem dela; sem escolha, as 3 de maior nível (empate pela ordem da lista)", () => {
  assert.equal(DESTAQUE_MAX, 3);
  assert.deepEqual(insigniasEmDestaque(MINHAS, ["e", "a"]).map((i) => i.id), ["e", "a"], "a ordem escolhida vale, mesmo de nível baixo");
  assert.deepEqual(insigniasEmDestaque(MINHAS, undefined).map((i) => i.id), ["b", "d", "c"], "sem escolha: maior nível, empate pela lista");
  assert.deepEqual(insigniasEmDestaque(MINHAS, []).map((i) => i.id), ["b", "d", "c"], "vazio é sem escolha");
  assert.deepEqual(insigniasEmDestaque(MINHAS, ["x", "c", "c", "y"]).map((i) => i.id), ["c"], "id que a pessoa não tem some e não repete");
  assert.deepEqual(insigniasEmDestaque(MINHAS, ["x"]).map((i) => i.id), ["b", "d", "c"], "só ids que não valem: cai nas 3 de maior nível");
  assert.deepEqual(insigniasEmDestaque(MINHAS, ["a", "b", "c", "d"]).map((i) => i.id), ["a", "b", "c"], "o teto é 3");
  assert.deepEqual(insigniasEmDestaque([], ["a"]), []);
  assert.deepEqual(escolhidasDoDestaque(MINHAS, ["x", "a", "a", "b"]), ["a", "b"], "o que está ESCOLHIDO nunca inclui as 3 de maior nível");
  assert.deepEqual(escolhidasDoDestaque(MINHAS, undefined), []);
});

test("o botão Destaque: tira se já está, põe se cabe e, com as 3 cheias, pede qual sai (a nova ocupa o lugar dela)", () => {
  assert.deepEqual(passoDoDestaque(["a", "b"], "a"), { acao: "tirar", lista: ["b"] });
  assert.deepEqual(passoDoDestaque(["a"], "c"), { acao: "por", lista: ["a", "c"] });
  assert.deepEqual(passoDoDestaque([], "c"), { acao: "por", lista: ["c"] });
  assert.deepEqual(passoDoDestaque(["a", "b", "c"], "d"), { acao: "trocar", lista: ["a", "b", "c"] });
  assert.deepEqual(passoDoDestaque(["a", "b", "c"], "c"), { acao: "tirar", lista: ["a", "b"] });
  assert.deepEqual(destaqueTrocado(["a", "b", "c"], "b", "d"), ["a", "d", "c"]);
  assert.deepEqual(destaqueTrocado(["a", "b", "c"], "x", "d"), ["a", "b", "c"], "quem sai tem que estar nele");
  assert.deepEqual(destaqueTrocado(["a", "b", "c"], "b", "c"), ["a", "b", "c"], "a que entra não pode já estar");
});

test("o armazém: destacar vale na hora, o app confirma; recusa volta ao que o app tem com a frase", async () => {
  const falso = criarPerfilFalso();
  const armazem = criarArmazemDoPerfil(falso);
  await armazem.recarregar();
  assert.equal(armazem.estado().proprio!.destaque, undefined, "sem escolha o campo nem vem");
  const vistas: Array<readonly string[] | undefined> = [];
  armazem.aoMudar(() => vistas.push(armazem.estado().proprio?.destaque));
  const pedido = armazem.destacar(["mumu-shiny", "gato-cozy"]);
  assert.deepEqual(armazem.estado().proprio!.destaque, ["mumu-shiny", "gato-cozy"], "já vale na tela antes da resposta");
  assert.equal(await pedido, true);
  assert.deepEqual((await falso.perfilObter()).destaque, ["mumu-shiny", "gato-cozy"], "e o app guardou");
  assert.deepEqual((await falso.perfilFichario("c-aaaaaaaaaaaa")).destaque, ["mumu-shiny", "gato-cozy"]);
  assert.equal(await armazem.destacar([]), true);
  assert.equal(armazem.estado().proprio!.destaque, undefined, "lista vazia limpa: a chave some");
  // recusa: id que a conta não tem
  assert.equal(await armazem.destacar(["nao-tenho-esta"]), false);
  assert.equal(armazem.estado().erro, "Essa insígnia não está na sua conta. Escolha outra.");
  assert.equal(armazem.estado().proprio!.destaque, undefined, "voltou ao que o app tem");
  assert.ok(vistas.length >= 3);
});

test("o amigo do motor falso pode ter destaque escolhido; o que não escolheu não traz o campo", async () => {
  const p = criarPerfilFalso();
  assert.deepEqual((await p.perfilFichario("c-bbbbbbbbbbbb")).destaque, ["estrela-cadente", "mumu-shiny"]);
  assert.equal((await p.perfilFichario("c-dddddddddddd")).destaque, undefined);
});

test("conta.insignia.vista sai no envelope com os ids, devolve o que ainda é novo e a recusa vira ErroDaPonte; o evento novas chega ao ouvinte (spec 054)", async () => {
  const t = transporteFalso();
  const perfil = criarMotorPonte(criarPonte(t)).perfil!;
  const quem: string[] = [];
  perfil.aoMudarPerfil((q) => quem.push(q));
  t.chegou({ v: 1, tipo: "perfil.mudou", dados: { quem: "novas" } });
  assert.deepEqual(quem, ["novas"]);
  const ok = perfil.insigniasVistas(["nuvem-fofa", "lua-pipoca"]);
  assert.equal(t.enviadas[0]!["tipo"], "conta.insignia.vista");
  assert.deepEqual(t.enviadas[0]!["dados"], { ids: ["nuvem-fofa", "lua-pipoca"] });
  t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: true, dados: { novas: [{ id: "estrela-cadente", origem: "sorteio" }] } });
  assert.deepEqual(await ok, [{ id: "estrela-cadente", origem: "sorteio" }]);
  const recusada = perfil.insigniasVistas(["x"]);
  t.chegou({ v: 1, re: t.enviadas[1]!["id"], ok: false, erro: { codigo: "valor_invalido", frase: "Ainda estou lendo a sua conta. Tente de novo em um instante." } });
  await assert.rejects(recusada, (e: unknown) => e instanceof ErroDaPonte && e.codigo === "valor_invalido");
});

test("o motor falso: ?novas=N escolhe as cartas da prova e marcar como vista tira só as que eram novas e avisa", async () => {
  assert.deepEqual(novasDaProva(null), []);
  assert.deepEqual(novasDaProva("1").map((n) => n.id), ["estrela-cadente"]);
  assert.deepEqual(novasDaProva("3").map((n) => [n.id, n.origem]), [["nuvem-fofa", "nivel"], ["lua-pipoca", "nivel"], ["mumu-convencida", "sorteio"]], "3 = nível 5, nível 10 e o sorteio (repetida)");
  assert.deepEqual(novasDaProva("abc"), []);
  const globo = globalThis as { location?: { search: string } };
  const antes = globo.location;
  globo.location = { search: "?novas=3" };
  try {
    const p = criarPerfilFalso();
    const avisos: string[] = [];
    p.aoMudarPerfil((q) => avisos.push(q));
    assert.equal((await p.perfilObter()).novas?.length, 3);
    assert.equal((await p.perfilFichario("c-aaaaaaaaaaaa")).novas?.length, 3);
    assert.equal((await p.perfilFichario("c-bbbbbbbbbbbb")).novas, undefined, "amigo nunca tem novas");
    avisos.length = 0;
    assert.deepEqual((await p.insigniasVistas(["nuvem-fofa", "nao-era-nova"])).map((n) => n.id), ["lua-pipoca", "mumu-convencida"]);
    assert.ok(avisos.includes("novas"));
    avisos.length = 0;
    await p.insigniasVistas(["nuvem-fofa"]);
    assert.ok(!avisos.includes("novas"), "marcar de novo não faz nada nem avisa");
    await p.insigniasVistas(["lua-pipoca", "mumu-convencida"]);
    assert.equal((await p.perfilObter()).novas, undefined, "sem novas a chave some");
  } finally {
    if (antes === undefined) delete globo.location; else globo.location = antes;
  }
});

test("conta.destaque.definir sai no envelope com a lista e a resposta volta tipada; a recusa do app vira ErroDaPonte", async () => {
  const t = transporteFalso();
  const perfil = criarMotorPonte(criarPonte(t)).perfil!;
  const ok = perfil.perfilDestacar(["mumu-shiny"]);
  assert.equal(t.enviadas[0]!["tipo"], "conta.destaque.definir");
  assert.deepEqual(t.enviadas[0]!["dados"], { insignias: ["mumu-shiny"] });
  t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: true, dados: { id: "c-aaaaaaaaaaaa", carregando: false, insignias: [], emUso: null, nivelConta: null, eu: true, destaque: ["mumu-shiny"] } });
  assert.deepEqual((await ok).destaque, ["mumu-shiny"]);
  const recusada = perfil.perfilDestacar(["x"]);
  t.chegou({ v: 1, re: t.enviadas[1]!["id"], ok: false, erro: { codigo: "valor_invalido", frase: "Essa insígnia não está na sua conta. Escolha outra." } });
  await assert.rejects(recusada, (e: unknown) => e instanceof ErroDaPonte && e.codigo === "valor_invalido");
});

test("fichario.visual.definir sai no envelope com tipo, cor e nome (nulo = padrão) e a resposta volta tipada; a recusa vira ErroDaPonte", async () => {
  const t = transporteFalso();
  const perfil = criarMotorPonte(criarPonte(t)).perfil!;
  const ok = perfil.ficharioVisualDefinir({ tipo: "tecido", nome: "Meus tesouros" });
  assert.equal(t.enviadas[0]!["tipo"], "fichario.visual.definir");
  assert.deepEqual(t.enviadas[0]!["dados"], { tipo: "tecido", cor: null, nome: "Meus tesouros", bolso: null, pingente: null, fonte: null }, "campo ausente vai como null");
  t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: true, dados: { id: "c-aaaaaaaaaaaa", carregando: false, insignias: [], emUso: null, nivelConta: null, eu: true, visual: { tipo: "tecido", nome: "Meus tesouros" } } });
  assert.deepEqual((await ok).visual, { tipo: "tecido", nome: "Meus tesouros" });
  const limpa = perfil.ficharioVisualDefinir({});
  assert.deepEqual(t.enviadas[1]!["dados"], { tipo: null, cor: null, nome: null, bolso: null, pingente: null, fonte: null }, "vazio limpa");
  t.chegou({ v: 1, re: t.enviadas[1]!["id"], ok: true, dados: { id: "c-aaaaaaaaaaaa", carregando: false, insignias: [], emUso: null, nivelConta: null, eu: true } });
  assert.equal((await limpa).visual, undefined);
  const recusada = perfil.ficharioVisualDefinir({ cor: "menta" });
  t.chegou({ v: 1, re: t.enviadas[2]!["id"], ok: false, erro: { codigo: "valor_invalido", frase: "Esse tipo de fichário ainda não é seu. Escolha outro." } });
  await assert.rejects(recusada, (e: unknown) => e instanceof ErroDaPonte && e.codigo === "valor_invalido");
});

test("o armazém: personalizar vale na hora, o app confirma; recusa volta ao que o app tem com a frase; o amigo vem com o visual dele", async () => {
  const falso = criarPerfilFalso();
  const armazem = criarArmazemDoPerfil(falso);
  await armazem.recarregar();
  assert.equal(armazem.estado().proprio!.visual, undefined, "sem escolha o campo nem vem");
  const pedido = armazem.personalizar({ tipo: "fosco", cor: "noite", nome: "  Meu   cantinho " });
  assert.deepEqual(armazem.estado().proprio!.visual, { tipo: "fosco", cor: "noite", nome: "Meu cantinho" }, "já vale na tela antes da resposta, com o nome normalizado");
  assert.equal(await pedido, true);
  assert.deepEqual((await falso.perfilObter()).visual, { tipo: "fosco", cor: "noite", nome: "Meu cantinho" }, "e o app guardou");
  assert.deepEqual((await falso.perfilFichario("c-aaaaaaaaaaaa")).visual, { tipo: "fosco", cor: "noite", nome: "Meu cantinho" });
  assert.equal(await armazem.personalizar({}), true);
  assert.equal(armazem.estado().proprio!.visual, undefined, "vazio limpa: a chave some");
  // recusa: nome fora da regra (o motor falso faz o que o app e o relay fazem)
  assert.equal(await armazem.personalizar({ nome: "x".repeat(25) }), false);
  assert.ok(/até 24 caracteres/.test(armazem.estado().erro));
  assert.equal(armazem.estado().proprio!.visual, undefined, "voltou ao que o app tem");
  // o amigo de exemplo
  assert.deepEqual((await falso.perfilFichario("c-bbbbbbbbbbbb")).visual, { tipo: "tecido", cor: "lavanda", nome: "Cantinho da Lia" });
  assert.deepEqual((await falso.perfilFichario("c-dddddddddddd")).visual, { tipo: "vitral", bolso: "vitral", pingente: "lua" });
  assert.equal((await falso.perfilFichario("c-eeeeeeeeeeee")).visual, undefined);
});

test("o modelo do fichário personalizado: tipos e cores com ids únicos e valores hex; padrão couro + cor do tema; tipos ganhos só para quem os tem", () => {
  assert.deepEqual(TIPOS.filter((t) => t.liberado).map((t) => t.id), ["couro", "tecido", "fosco"]);
  assert.ok(TIPOS.some((t) => t.id === "vitral" && !t.liberado), "as capas do Ateliê entram bloqueadas");
  assert.deepEqual(CORES.map((c) => c.id), ["ameixa", "lavanda", "menta", "pessego", "areia", "noite", "rosa", "musgo"]);
  assert.equal(new Set(CORES.map((c) => c.id)).size, CORES.length);
  for (const c of CORES) { assert.ok(/^#[0-9A-F]{6}$/.test(c.base) && /^#[0-9A-F]{6}$/.test(c.claro) && c.nome !== ""); }
  assert.deepEqual(resolverVisual(undefined), { tipo: "couro", bolso: "liso", pingente: "metal", fonte: "padrao", corId: null, cor: COR_DO_TEMA, nome: null }, "ausente = couro, a cor do tema, sem nome");
  assert.deepEqual(resolverVisual({ cor: "menta" }), { tipo: "couro", bolso: "liso", pingente: "metal", fonte: "padrao", corId: "menta", cor: CORES.find((c) => c.id === "menta")!, nome: null });
  assert.equal(resolverVisual({ tipo: "fosco", nome: "Oi" }).nome, "Oi");
  // o que o app de uma versão futura mandar e esta página não conhece vira padrão
  assert.equal(resolverVisual({ tipo: "ouro", cor: "verde" } as never).tipo, "couro");
  assert.equal(visualConhecido({ tipo: "ouro", cor: "verde", nome: "a\nb" }), undefined);
  assert.deepEqual(visualConhecido({ tipo: "tecido", cor: "x", nome: " Oi  você " }), { tipo: "tecido", nome: "Oi você" });
  assert.equal(visualConhecido(null), undefined);
  // hoje todo tipo é liberado; um tipo futuro não liberado só aparece para quem o possui
  assert.deepEqual(tiposDisponiveis().map((t) => t.id), ["couro", "tecido", "fosco"]);
  assert.ok(mesmoVisual({ cor: "rosa" }, { cor: "rosa" }) && !mesmoVisual({ cor: "rosa" }, {}) && mesmoVisual(null, {}));
  assert.deepEqual(comCampo({ tipo: "tecido", cor: "rosa" }, "cor", undefined), { tipo: "tecido" });
  assert.deepEqual(comCampo(null, "nome", "x"), { nome: "x" });
});

test("o nome do fichário: espaços colapsados, vazio é sem nome, 24 por caractere, sem controle nem quebra de linha", () => {
  assert.deepEqual(normalizarNome("  a   b "), { ok: true, nome: "a b" });
  for (const vazio of ["", "   ", null, undefined]) assert.deepEqual(normalizarNome(vazio), { ok: true, nome: null });
  assert.equal(normalizarNome("x".repeat(24)).ok, true);
  assert.equal(normalizarNome("x".repeat(25)).ok, false);
  assert.equal(normalizarNome("🌸".repeat(24)).ok, true, "conta por caractere (emoji vale 1)");
  assert.equal(normalizarNome("🌸".repeat(25)).ok, false);
  for (const ruim of ["a\nb", "a\tb", "a\u2028b", "a\u2029b", "a\u0000b", "\u00a0"]) assert.equal(normalizarNome(ruim).ok, false, JSON.stringify(ruim));
  // invisíveis e de direção (lista fechada) fora, igual ao app e ao relay; U+FEFF não vira "só espaços" aparado em silêncio
  for (const cf of ["a\u202Eb", "a\u200Bb", "\uFEFF", "\uFEFFa", " \uFEFF ", "\u00ADa", "\u2066a"]) assert.equal(normalizarNome(cf).ok, false, JSON.stringify(cf));
  // o ZWJ e as tags ficam: bandeira do arco-íris, pessoa com computador e bandeira da Inglaterra passam (a contagem é por ponto de código)
  for (const emoji of ["\u{1F3F3}\uFE0F\u200D\u{1F308}", "\u{1F469}\u200D\u{1F4BB}", "\u{1F3F4}\u{E0067}\u{E0062}\u{E0065}\u{E006E}\u{E0067}\u{E007F}"]) assert.equal(normalizarNome(emoji).ok, true, emoji);
  // cara de IP ou chave: o filtro de saída da ponte derrubaria a resposta inteira
  for (const parece of ["203.0.113.4", "Bearer x", "bearer abc.def", "sa1.abc", "st1.abc", "eyJhbGci.eyJzdWIi.abc", "\uFF11.\uFF12.\uFF13.\uFF14"]) assert.equal(normalizarNome(parece).ok, false, parece);
  for (const normal of ["Coleção da Zé", "Fichário 1.2", "Zé & Cia", "v1.2.3", "Sala 300.1.2.3"]) assert.equal(normalizarNome(normal).ok, true, normal);
  // a forma escapada que a ponte serializa (o codificador padrão do app): o acento e o emoji viram escapes e o ponto passa a ter cara de IP
  for (const escapado of ["Café.1.2.3", "\u{1F338}.1.2.3", "ã.1.2.3"]) assert.equal(normalizarNome(escapado).ok, false, escapado);
  const B = String.fromCharCode(92);
  assert.equal(escaparComoJson("Café+<"), "Caf" + B + "u00E9" + B + "u002B" + B + "u003C", "hexa maiúsculo, um escape por unidade UTF-16");
  assert.equal(escaparComoJson(">&'`"), B + "u003E" + B + "u0026" + B + "u0027" + B + "u0060", "os caracteres que o codificador do app escapa mesmo sendo ASCII");
  assert.equal(escaparComoJson("a.1-Z"), "a.1-Z", "o ASCII comum passa como está");
  assert.equal(escaparComoJson("\u{1F338}"), String.fromCharCode(92) + "uD83C" + String.fromCharCode(92) + "uDF38", "o emoji vira o par substituto");
  assert.deepEqual(visualConhecido({ cor: "menta", nome: "203.0.113.4" }), { cor: "menta" }, "nome com cara de IP some, o resto fica");
  const r = normalizarNome("<b onerror=alert(1)>");
  assert.deepEqual(r, { ok: true, nome: "<b onerror=alert(1)>" }, "é texto: quem desenha só usa textContent");
});

test("o modo leve do app chega pelo perfil.mudou (quem: leve) só com o valor, vai ao armazém sem ler nada e a carta traz o de agora", async () => {
  const t = transporteFalso();
  const perfil = criarMotorPonte(criarPonte(t)).perfil!;
  const vistos: string[] = [];
  perfil.aoMudarPerfil((q, id, leve) => vistos.push(`${q}:${id ?? ""}:${String(leve)}`));
  t.chegou({ v: 1, tipo: "perfil.mudou", dados: { quem: "leve", leve: true } });
  t.chegou({ v: 1, tipo: "perfil.mudou", dados: { quem: "leve" } }); // sem o valor não vale
  t.chegou({ v: 1, tipo: "perfil.mudou", dados: { quem: "leve", leve: "sim" } });
  assert.deepEqual(vistos, ["leve::true"]);
  const carta = perfil.perfilCarta("mumu-shiny");
  t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: true, dados: { carta: { id: "mumu-shiny", nome: "M", frase: "f", raridade: "unica", base: "/insignia/mumu-shiny/", manifest: {} }, leve: true } });
  assert.equal((await carta)?.leve, true);
  const sem = perfil.perfilCarta("x");
  t.chegou({ v: 1, re: t.enviadas[1]!["id"], ok: true, dados: { carta: null, leve: true } });
  assert.equal(await sem, null);
  // a resposta da carta também avisa o modo leve, mesmo com a carta nula (os sons não ficam mudos à toa)
  assert.deepEqual(vistos, ["leve::true", "leve::true", "leve::true"]);
});

test("o armazém repassa o modo leve a quem escutou, sem reler o perfil, e para ao cancelar", async () => {
  let ouvinte: ((q: string, id?: string, leve?: boolean) => void) | null = null;
  let lidas = 0;
  const motor = {
    perfilObter: async () => { lidas++; return { comConta: true, carregando: false, eu: pessoa({ eu: true }), fracaoConta: 0, total: 0, insignias: [] } as RespostaPerfilProprio; },
    salaMembros: async () => [], perfilMolduras: async () => ({}),
    aoMudarPerfil: (f: (q: string, id?: string, leve?: boolean) => void) => { ouvinte = f; return () => { ouvinte = null; }; },
  } as unknown as MotorDePerfil;
  const armazem = criarArmazemDoPerfil(motor);
  const leves: boolean[] = [];
  const parar = armazem.aoModoLeve((l) => leves.push(l));
  ouvinte!("leve", undefined, true);
  ouvinte!("leve", undefined, false);
  parar();
  ouvinte!("leve", undefined, true);
  assert.deepEqual(leves, [true, false]);
  assert.equal(lidas, 0, "o modo leve não dispara leitura");
  armazem.encerrar();
});

test("o cartão da própria pessoa só escolhe com insígnia liberada: conta sem nenhuma, outra pessoa e o modo só-ver ficam sem botão", () => {
  assert.equal(cartaoEscolhe(true, false, 3), true);
  assert.equal(cartaoEscolhe(true, false, 0), false, "interface web sem insígnias liberadas: nada de foto-botão nem Destaque");
  assert.equal(cartaoEscolhe(false, false, 3), false);
  assert.equal(cartaoEscolhe(true, true, 3), false);
});

test("o som do app (sino, teste automático) vai junto do modo leve: no aviso, na carta e já na abertura do fichário, e o armazém guarda para a tela que nasce depois", async () => {
  const t = transporteFalso();
  const perfil = criarMotorPonte(criarPonte(t)).perfil!;
  const vistos: string[] = [];
  perfil.aoMudarPerfil((q, id, leve, som) => vistos.push(`${q}:${id ?? ""}:${String(leve)}:${String(som)}`));
  t.chegou({ v: 1, tipo: "perfil.mudou", dados: { quem: "leve", leve: false, som: true } });
  t.chegou({ v: 1, tipo: "perfil.mudou", dados: { quem: "leve", leve: false } }); // sem som: o campo não vem
  t.chegou({ v: 1, tipo: "perfil.mudou", dados: { quem: "leve", leve: false, som: "sim" } }); // fora do formato: ignorado
  assert.deepEqual(vistos, ["leve::false:true", "leve::false:undefined", "leve::false:undefined"]);
  vistos.length = 0;
  const ficha = perfil.perfilFichario("c-aaaaaaaaaaaa");
  t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: true, dados: { id: "c-aaaaaaaaaaaa", carregando: false, insignias: [], emUso: null, nivelConta: null, leve: true, som: false } });
  assert.equal((await ficha).som, false);
  assert.deepEqual(vistos, ["leve::true:false"], "ler o fichário já avisa o modo e o som");
  const carta = perfil.perfilCarta("mumu-shiny");
  t.chegou({ v: 1, re: t.enviadas[1]!["id"], ok: true, dados: { carta: { id: "mumu-shiny", nome: "M", frase: "f", raridade: "unica", base: "/insignia/mumu-shiny/", manifest: {} }, leve: false, som: true } });
  const item = await carta;
  assert.equal(item?.som, true);
  assert.equal(item?.leve, false);
});

test("o armazém guarda o modo leve e o som que o app disse (a tela do fichário nasce sabendo) e só diz 'sabido' depois do primeiro aviso", () => {
  let ouvinte: ((q: string, id?: string, leve?: boolean, som?: boolean, transmitindo?: boolean, foco?: boolean) => void) | null = null;
  const motor = { perfilObter: async () => ({}), salaMembros: async () => [], perfilMolduras: async () => ({}), aoMudarPerfil: (f: typeof ouvinte) => { ouvinte = f; return () => { ouvinte = null; }; } } as unknown as MotorDePerfil;
  const armazem = criarArmazemDoPerfil(motor);
  assert.deepEqual(armazem.modoDoApp(), { leve: false, som: false, sabido: false, transmitindo: false, foco: false });
  ouvinte!("leve", undefined, false, true);
  assert.deepEqual(armazem.modoDoApp(), { leve: false, som: true, sabido: true, transmitindo: false, foco: false });
  ouvinte!("leve", undefined, true); // um aviso sem som mantém o que já se sabia
  assert.deepEqual(armazem.modoDoApp(), { leve: true, som: true, sabido: true, transmitindo: false, foco: false });
  ouvinte!("leve", undefined, false, false);
  assert.deepEqual(armazem.modoDoApp(), { leve: false, som: false, sabido: true, transmitindo: false, foco: false });
  ouvinte!("leve", undefined, false, false, false, true); // assistindo/Cinema/tela cheia: o foco vem separado do som
  assert.deepEqual(armazem.modoDoApp(), { leve: false, som: false, sabido: true, transmitindo: false, foco: true });
  ouvinte!("leve", undefined, false, false); // aviso sem foco mantém o que já se sabia
  assert.equal(armazem.modoDoApp().foco, true);
  ouvinte!("leve", undefined, false, true, false, false); // saiu do foco; o som ligou
  assert.deepEqual(armazem.modoDoApp(), { leve: false, som: true, sabido: true, transmitindo: false, foco: false });
  armazem.encerrar();
});

test("modo leve: clique duplo aplica só a última resposta, e a falha avisa com o motivo", async () => {
  const base = criarPerfilFalso();
  const resp: Array<(v: boolean) => void> = [];
  let falhar = false;
  const motor = { ...base, leveDefinir: (leve: boolean) => (falhar ? Promise.reject(new ErroDaPonte("erro_interno", "O app não respondeu. Tente de novo.")) : new Promise<boolean>((ok) => { resp.push(() => ok(leve)); })) } as unknown as MotorDePerfil;
  const a = criarArmazemDoPerfil(motor);
  const p1 = a.definirLeve(true); // liga
  const p2 = a.definirLeve(false); // desliga logo em seguida
  assert.equal(a.modoDoApp().leve, false);
  resp[1]!(false);
  resp[0]!(true); // a resposta velha chega depois: não pode ligar de novo
  await p1; await p2;
  assert.equal(a.modoDoApp().leve, false, "a resposta velha não reaplica o valor");
  falhar = true;
  const avisos: string[] = [];
  a.aoFalharOLeve((m) => avisos.push(m));
  await a.definirLeve(true);
  assert.equal(a.modoDoApp().leve, false, "falhou: volta ao que estava");
  assert.equal(avisos.length, 1);
  assert.ok(/Não consegui guardar o modo leve/.test(avisos[0]!));
  a.encerrar();
});

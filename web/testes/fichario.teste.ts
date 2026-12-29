// Testes do fichário (F2) sem navegador: o modelo puro (ordem salva, mover, textos de data, cópias e dica, filtro das que faltam), o comando `fichario.ordem` e o `tela.aberta` com id na ponte, e o
// fichário do motor falso (as cópias, a data e a ordem só da própria pessoa). A tela com DOM é conferida pela prova no navegador (`?tela=casca`) e pelas fotos. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import type { InsigniaQueFalta } from "../src/contrato";
import {
  TEXTO_SEM_DATA, TEXTO_SEM_DICA, dicaDaFalta, filtrarFaltando, fraseDoEstojoVazio, frasePosicao, nomeDaFalta, rotuloDeRaridadeDaFalta, requisitoDaFalta, idsDe, mesmaOrdem, moverJunto, moverPara, moverPasso, ordenarObtidas, resumoDoFichario, rotuloDoSlot, temDica, textoCopias, textoDesde, textoDica,
} from "../src/fichario-modelo";
import { criarMotorPonte } from "../src/motor-ponte";
import { criarPerfilFalso } from "../src/perfil-falso";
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

const ins = (id: string) => ({ id });
const falta = (id: string, dica: string | null = null, extra: object = {}): InsigniaQueFalta => ({ id, nome: id.toUpperCase(), raridade: "comum", dica, ...extra });

// ---------------------------------------------------------------- a ordem

test("a ordem salva manda; o que ela não cita vai ao fim na ordem do app; id que a conta não tem ou repetido some", () => {
  const obtidas = [ins("a"), ins("b"), ins("c"), ins("d"), ins("e")];
  assert.deepEqual(idsDe(ordenarObtidas(obtidas, ["c", "a"])), ["c", "a", "b", "d", "e"]);
  assert.deepEqual(idsDe(ordenarObtidas(obtidas, ["z", "e", "e", "b"])), ["e", "b", "a", "c", "d"], "z não é da conta e o segundo e é repetido");
  assert.deepEqual(idsDe(ordenarObtidas(obtidas, [])), ["a", "b", "c", "d", "e"]);
  assert.deepEqual(idsDe(ordenarObtidas(obtidas, undefined)), ["a", "b", "c", "d", "e"]);
  assert.deepEqual(idsDe(ordenarObtidas(obtidas, null)), ["a", "b", "c", "d", "e"]);
  assert.deepEqual(idsDe(ordenarObtidas([], ["a"])), []);
  assert.deepEqual(idsDe(ordenarObtidas([ins("a"), ins("a")], undefined)), ["a"], "a mesma insígnia mandada duas vezes aparece uma só");
});

test("mover tira o item de onde está e o põe na posição pedida; as pontas e o que não existe não quebram", () => {
  const ids = ["a", "b", "c", "d"];
  assert.deepEqual(moverPara(ids, "a", 2), ["b", "c", "a", "d"]);
  assert.deepEqual(moverPara(ids, "d", 0), ["d", "a", "b", "c"]);
  assert.deepEqual(moverPara(ids, "b", 99), ["a", "c", "d", "b"], "além do fim vale o fim");
  assert.deepEqual(moverPara(ids, "b", -5), ["b", "a", "c", "d"], "antes do começo vale o começo");
  assert.deepEqual(moverPara(ids, "z", 1), ids);
  assert.deepEqual(moverJunto(ids, "a", "c", true), moverPara(ids, "a", 2), "para a frente: depois da vizinha, o mesmo que soltar no bolso dela");
  assert.deepEqual(moverJunto(ids, "d", "b", false), moverPara(ids, "d", 1), "para trás: antes da vizinha");
  assert.deepEqual(moverJunto(["c", "m", "s", "x"], "c", "x", true), ["m", "s", "x", "c"], "uma insígnia que chegou no meio do arrasto não muda onde a carta cai");
  assert.deepEqual(moverJunto(ids, "a", "z", true), ids, "vizinha que saiu da lista: nada muda");
  assert.deepEqual(moverJunto(ids, "a", "a", true), ids);
  assert.deepEqual(moverPasso(ids, "b", 1), ["a", "c", "b", "d"]);
  assert.deepEqual(moverPasso(ids, "b", -1), ["b", "a", "c", "d"]);
  assert.deepEqual(moverPasso(ids, "a", -1), ids, "no começo, um passo para antes não muda");
  assert.deepEqual(moverPasso(ids, "d", 1), ids, "no fim, um passo para depois não muda");
  assert.deepEqual(ids, ["a", "b", "c", "d"], "a lista original nunca é mexida");
  assert.ok(mesmaOrdem(["a", "b"], ["a", "b"]));
  assert.ok(!mesmaOrdem(["a", "b"], ["b", "a"]));
  assert.ok(!mesmaOrdem(["a"], ["a", "b"]));
});

test("o que o leitor de tela ouve diz o lugar da insígnia", () => {
  assert.equal(frasePosicao("Gato cozy", 3, 12), "Gato cozy, posição 3 de 12");
  const r = rotuloDoSlot("Gato cozy", "Nível 17 · Lendário", 1, 7, true, true);
  assert.ok(/em uso/.test(r));
  assert.ok(/1 de 7/.test(r));
  assert.ok(/Alt e setas/.test(r));
  assert.ok(!/Alt/.test(rotuloDoSlot("Gato cozy", "Nível 17 · Lendário", 1, 7, false, false)), "o fichário de um amigo não se reordena");
  assert.ok(/, no destaque,/.test(rotuloDoSlot("Gato cozy", "Nível 17 · Lendário", 1, 7, false, false, true)), "o selo de destaque, só ícone na tela, é lido");
  assert.ok(!/destaque/.test(r));
});

// ---------------------------------------------------------------- os textos

test("a data vem por extenso em pt-BR; sem dado ou inválida, o texto neutro", () => {
  assert.equal(textoDesde("2026-12-03T15:20:00Z", "utc"), "3 de dezembro de 2026");
  assert.equal(textoDesde("2026-01-31", "utc"), "31 de janeiro de 2026");
  assert.equal(textoDesde("2026-03-09T00:00:00Z", "utc"), "9 de março de 2026");
  assert.equal(textoDesde(null), TEXTO_SEM_DATA);
  assert.equal(textoDesde(undefined), TEXTO_SEM_DATA);
  assert.equal(textoDesde(""), TEXTO_SEM_DATA);
  assert.equal(textoDesde("ontem"), TEXTO_SEM_DATA);
  assert.ok(/^\d{1,2} de (novembro|dezembro) de 2026$/.test(textoDesde("2026-12-03T15:20:00Z")), "no fuso da pessoa o dia pode cair no vizinho, nunca em outro mês fora desse par");
});

test("cópias: singular e plural; sem número ou menor que 1, a linha não aparece", () => {
  assert.equal(textoCopias(1), "1 cópia");
  assert.equal(textoCopias(3), "3 cópias");
  assert.equal(textoCopias(2.9), "2 cópias");
  assert.equal(textoCopias(0), null);
  assert.equal(textoCopias(-1), null);
  assert.equal(textoCopias(undefined), null);
  assert.equal(textoCopias(null), null);
  assert.equal(textoCopias(Number.NaN), null);
});

test("a dica é o texto do catálogo ou a frase neutra; texto em branco vale como sem texto", () => {
  assert.equal(textoDica("  Assista a 5 lives.  "), "Assista a 5 lives.");
  assert.equal(textoDica(null), TEXTO_SEM_DICA);
  assert.equal(textoDica(undefined), TEXTO_SEM_DICA);
  assert.equal(textoDica("   "), TEXTO_SEM_DICA);
  assert.ok(temDica("x"));
  assert.ok(!temDica(""));
  assert.ok(!temDica(null));
});

test("o resumo do topo diz quantas tem e quantas faltam", () => {
  assert.equal(resumoDoFichario(0, null), "Nenhuma insígnia ainda");
  assert.equal(resumoDoFichario(1, null), "1 insígnia");
  assert.equal(resumoDoFichario(12, 0), "12 insígnias");
  assert.equal(resumoDoFichario(12, 1), "12 insígnias · falta 1");
  assert.equal(resumoDoFichario(12, 5), "12 insígnias · faltam 5");
});

// ---------------------------------------------------------------- as que faltam

test("as que faltam: fica de fora a que a conta já tem, a repetida, a sem id e a secreta (a página não depende de o app filtrar)", () => {
  const f = filtrarFaltando([falta("a"), falta("b", "dica b"), falta("b"), falta("c", null, { secreta: true }), falta(""), falta("d")], [ins("a")]);
  assert.deepEqual(f.map((x) => x.id), ["b", "d"]);
  assert.equal(f[0]!.dica, "dica b");
  assert.deepEqual(filtrarFaltando(undefined, []), []);
  assert.deepEqual(filtrarFaltando(null, [ins("a")]), []);
  const so = filtrarFaltando([{ id: "x", nome: "X", raridade: "rara", dica: undefined as unknown as null }], []);
  assert.equal(so[0]!.dica, null, "dica ausente vira nula");
});

test("a especial que falta chega sem nome nem raridade: o bolso se chama Especial e diz 'Dada em ocasiões especiais' (sem dica)", () => {
  const lista = filtrarFaltando([{ id: "especial-1", dica: null }, { id: "especial-2", dica: "Quando o grupo comemora." }, { id: "x", nome: "X", raridade: "rara", dica: null }], []);
  assert.equal(lista.length, 3);
  const anonima = lista[0]!, comDica = lista[1]!, comum = lista[2]!;
  assert.equal(anonima.nome, undefined, "sem nome");
  assert.equal(anonima.raridade, undefined, "sem raridade");
  assert.equal(nomeDaFalta(anonima), "Especial");
  assert.equal(dicaDaFalta(anonima), "Dada em ocasiões especiais");
  assert.equal(dicaDaFalta(comDica), "Quando o grupo comemora.", "com dica, vale a dica");
  assert.equal(rotuloDeRaridadeDaFalta(anonima), "Ainda não tem");
  assert.equal(nomeDaFalta(comum), "X");
  assert.equal(dicaDaFalta(comum), TEXTO_SEM_DICA, "a comum sem dica segue com a frase neutra");
  assert.equal(rotuloDeRaridadeDaFalta(comum), "Ainda não tem · Rara");
});

test("a especial que falta com dica mostra o requisito no bolso fechado, sem nome (decisão de 2026-12-17)", () => {
  assert.equal(requisitoDaFalta({ dica: "Chegue ao nível 5 da conta." }), "Chegue ao nível 5 da conta.");
  assert.equal(requisitoDaFalta({ dica: "Vem no sorteio a cada nível da conta." }), "Vem no sorteio a cada nível da conta.");
  assert.equal(requisitoDaFalta({ dica: null }), null, "sem dica, fica o bolso Especial");
  assert.equal(requisitoDaFalta({ dica: "   " }), null, "dica em branco conta como sem dica");
  assert.equal(requisitoDaFalta({ nome: "X", dica: "Faça tal coisa." }), null, "com nome, o bolso segue com o nome");
});

test("lista vazia enquanto o app ainda lê diz 'Lendo...', não 'sem insígnias'", () => {
  assert.equal(fraseDoEstojoVazio(true, true), "Lendo o seu fichário...");
  assert.equal(fraseDoEstojoVazio(false, true), "Lendo o fichário...");
  assert.equal(fraseDoEstojoVazio(true, false), "Quando a conta receber a primeira insígnia ela aparece aqui.");
  assert.equal(fraseDoEstojoVazio(false, false), "Ainda sem insígnias.");
});

// ---------------------------------------------------------------- a ponte

test("fichario.ordem sai no envelope e a resposta volta tipada; a recusa do app vira ErroDaPonte", async () => {
  const t = transporteFalso();
  const perfil = criarMotorPonte(criarPonte(t)).perfil!;
  const ok = perfil.ficharioOrdenar(["b", "a"]);
  assert.equal(t.enviadas[0]!["tipo"], "fichario.ordem");
  assert.deepEqual(t.enviadas[0]!["dados"], { ordem: ["b", "a"] });
  t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: true, dados: { id: "c-aaaaaaaaaaaa", carregando: false, eu: true, insignias: [], emUso: null, nivelConta: 3, ordem: ["b", "a"], faltando: [] } });
  const r = await ok;
  assert.equal(r.eu, true);
  assert.deepEqual(r.ordem, ["b", "a"]);

  const recusada = perfil.ficharioOrdenar(["zzz"]);
  t.chegou({ v: 1, re: t.enviadas[1]!["id"], ok: false, erro: { codigo: "valor_invalido", frase: "Essa ordem tem uma insígnia que não é da sua conta. Abra o fichário de novo." } });
  await assert.rejects(recusada, (e: unknown) => e instanceof ErroDaPonte && e.codigo === "valor_invalido");
});

test("tela.aberta entrega o id da pessoa (o fichário de um amigo); sem id, a própria", () => {
  const t = transporteFalso();
  const motor = criarMotorPonte(criarPonte(t));
  const vistas: string[] = [];
  motor.aoAbrirTela((tela, id, atelie) => vistas.push(`${tela}:${id ?? ""}${atelie === undefined ? "" : `:${atelie}`}`));
  t.chegou({ v: 1, tipo: "tela.aberta", dados: { tela: "fichario", id: "c-bbbbbbbbbbbb" } });
  t.chegou({ v: 1, tipo: "tela.aberta", dados: { tela: "fichario" } });
  t.chegou({ v: 1, tipo: "tela.aberta", dados: { tela: "novidades", id: 7 } });
  t.chegou({ v: 1, tipo: "tela.aberta", dados: { tela: "fichario", atelie: "nome" } }); // "Editar perfil"
  t.chegou({ v: 1, tipo: "tela.aberta", dados: { tela: "fichario", atelie: "outra" } });
  assert.deepEqual(vistas, ["fichario:c-bbbbbbbbbbbb", "fichario:", "novidades:", "fichario::nome", "fichario:"]);
});

test("tela.fechada (o app foi para uma tela WinForms) chega só ao aoFecharTela; o tela.aberta não o dispara e cancelar para de ouvir", () => {
  const t = transporteFalso();
  const motor = criarMotorPonte(criarPonte(t));
  const vistos: string[] = [];
  motor.aoAbrirTela((tela) => vistos.push(`abriu:${tela}`));
  const parar = motor.aoFecharTela(() => vistos.push("fechou"));
  t.chegou({ v: 1, tipo: "tela.aberta", dados: { tela: "fichario" } });
  t.chegou({ v: 1, tipo: "tela.fechada", dados: {} });
  t.chegou({ v: 1, tipo: "tela.fechada" }); // sem dados: vale igual
  parar();
  t.chegou({ v: 1, tipo: "tela.fechada", dados: {} });
  assert.deepEqual(vistos, ["abriu:fichario", "fechou", "fechou"]);
});

// ---------------------------------------------------------------- o motor falso

test("o fichário próprio do motor falso traz cópias, data, dica, ordem e as que faltam; o de um amigo não traz cópias nem data", async () => {
  const p = criarPerfilFalso();
  const meu = await p.perfilFichario("c-aaaaaaaaaaaa");
  assert.equal(meu.eu, true);
  assert.ok(meu.insignias.some((i) => i.copias === 3), "uma com 3 cópias");
  assert.ok(meu.insignias.some((i) => i.desde === null), "uma sem data");
  assert.ok(meu.insignias.some((i) => i.dica === null), "uma sem dica");
  assert.ok(meu.faltando!.some((f) => f.dica === null) && meu.faltando!.some((f) => f.dica !== null), "faltando com e sem dica");
  assert.ok(meu.ordem!.length > 0 && meu.ordem!.length < meu.insignias.length, "a ordem salva é parcial: o resto vai ao fim");
  const amigo = await p.perfilFichario("c-dddddddddddd");
  assert.equal(amigo.eu, undefined);
  assert.equal(amigo.faltando, undefined);
  assert.ok(amigo.insignias.every((i) => i.copias === undefined && i.desde === undefined));
});

test("o motor falso guarda a ordem e recusa id que não é da conta ou repetido", async () => {
  const p = criarPerfilFalso();
  const antes = (await p.perfilFichario("c-aaaaaaaaaaaa")).insignias.map((i) => i.id);
  const nova = [...antes].reverse();
  const r = await p.ficharioOrdenar(nova);
  assert.deepEqual(r.ordem, nova);
  assert.deepEqual((await p.perfilFichario("c-aaaaaaaaaaaa")).ordem, nova);
  await assert.rejects(p.ficharioOrdenar(["nao-tenho"]), (e: unknown) => e instanceof ErroDaPonte);
  await assert.rejects(p.ficharioOrdenar([antes[0]!, antes[0]!]), (e: unknown) => e instanceof ErroDaPonte);
});

test("o motor falso avisa perfil.mudou (fichario, id próprio) quando a ordem muda", async () => {
  const p = criarPerfilFalso();
  const avisos: string[] = [];
  const ids = (await p.perfilFichario("c-aaaaaaaaaaaa")).insignias.map((i) => i.id); // ler o fichário já avisa o modo leve (como pela ponte): o que se confere é o aviso da ordem
  p.aoMudarPerfil((q, id) => avisos.push(`${q}:${id ?? ""}`));
  await p.ficharioOrdenar(ids);
  assert.deepEqual(avisos, ["fichario:c-aaaaaaaaaaaa"]);
});

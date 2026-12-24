// O Ateliê (spec 057, seções 4.2 e 7): o que a tela decide, sem DOM (testável em Node). Agrupa as peças por lugar, diz o estado e o caminho de cada uma, o botão do pé, o plano de vestir um conjunto e o desfazer.
// O servidor manda posse, raridade e preço (`atelie`); o nome vem de `enfeites-catalogo.ts`. A página nunca inventa posse: peça fora do catálogo do servidor não aparece.

import { CONJUNTOS, NOMES, PADRAO, lugarDe, valorConhecido, valorDe, type AtelieDoPerfil, type ConjuntoDeEnfeites, type EstiloDoNome, type ItemDoCatalogo, type LugarDeEnfeite } from "./enfeites-catalogo";

export type AbaDoAtelie = "capa" | "bolso" | "pingente" | "nome" | "conjuntos";
export interface Aba { readonly id: AbaDoAtelie; readonly nome: string; readonly lugares: readonly LugarDeEnfeite[] }
export const ABAS: readonly Aba[] = [
  { id: "capa", nome: "Capa", lugares: ["capa"] },
  { id: "bolso", nome: "Bolsos", lugares: ["bolso"] },
  { id: "pingente", nome: "Pingente", lugares: ["pingente"] },
  { id: "nome", nome: "Nome", lugares: ["fonte", "efeito", "placa"] },
  { id: "conjuntos", nome: "Conjuntos", lugares: [] },
];
export const TITULO_DO_LUGAR: Readonly<Record<LugarDeEnfeite, string>> = { capa: "Capa", bolso: "Bolso", pingente: "Pingente", fonte: "Fonte", efeito: "Efeito", placa: "Placa" };

/** O visual do fichário como o Ateliê o enxerga. `tipo` é a capa, `fonte` é a fonte da etiqueta (a do nome de pessoa mora no estilo). */
export interface VisualDoAtelie { readonly tipo?: string; readonly cor?: string; readonly nome?: string; readonly bolso?: string; readonly pingente?: string; readonly fonte?: string }

/** As capas que aceitam as 8 cores (as demais são peças prontas, spec 057, 5). */
export const CAPAS_COM_COR: readonly string[] = ["couro", "tecido", "fosco"];

export interface Vestimenta { readonly visual: VisualDoAtelie; readonly nome: EstiloDoNome }

/** O valor em uso no lugar; sem escolha, o padrão. */
export function valorEmUso(lugar: LugarDeEnfeite, v: Vestimenta): string {
  const bruto = lugar === "capa" ? v.visual.tipo : lugar === "bolso" ? v.visual.bolso : lugar === "pingente" ? v.visual.pingente : lugar === "fonte" ? v.nome.fonte : lugar === "efeito" ? v.nome.efeito : v.nome.placa;
  return valorConhecido(lugar, bruto) ? bruto : PADRAO[lugar];
}

function sem<T extends object>(o: T, chave: keyof T): T {
  const { [chave]: _fora, ...resto } = o;
  return resto as T;
}

/** A vestimenta com a peça posta; o padrão tira o campo (é como se apaga a escolha). Não muda o original. */
export function comPeca(v: Vestimenta, lugar: LugarDeEnfeite, valor: string): Vestimenta {
  if (!valorConhecido(lugar, valor)) return v;
  const padrao = valor === PADRAO[lugar];
  if (lugar === "capa" || lugar === "bolso" || lugar === "pingente") {
    const chave = lugar === "capa" ? "tipo" : lugar;
    return { visual: padrao ? sem(v.visual, chave) : { ...v.visual, [chave]: valor }, nome: v.nome };
  }
  return { visual: v.visual, nome: padrao ? sem(v.nome, lugar) : { ...v.nome, [lugar]: valor } };
}

export const mesmoVisualDoAtelie = (a: VisualDoAtelie, b: VisualDoAtelie): boolean =>
  (["tipo", "cor", "nome", "bolso", "pingente", "fonte"] as const).every((k) => (a[k] ?? null) === (b[k] ?? null));
export const mesmoEstilo = (a: EstiloDoNome, b: EstiloDoNome): boolean => (["fonte", "efeito", "placa"] as const).every((k) => (a[k] ?? PADRAO[k]) === (b[k] ?? PADRAO[k]));
export const mesmaVestimenta = (a: Vestimenta, b: Vestimenta): boolean => mesmoVisualDoAtelie(a.visual, b.visual) && mesmoEstilo(a.nome, b.nome);

export interface Peca extends ItemDoCatalogo { readonly lugar: LugarDeEnfeite; readonly valor: string; readonly nome: string }

/** As peças de um lugar, na ordem do catálogo da web. Secreta que a pessoa não tem não aparece (o servidor não a manda; a tela não dá pista mesmo se mandar). */
export function pecasDoLugar(catalogo: readonly ItemDoCatalogo[], lugar: LugarDeEnfeite): Peca[] {
  const porId = new Map(catalogo.map((c) => [c.id, c] as const));
  const saida: Peca[] = [];
  for (const id of Object.keys(NOMES)) {
    if (lugarDe(id) !== lugar) continue;
    const item = porId.get(id);
    if (item === undefined || (item.raridade === "unica" && !item.tem)) continue;
    saida.push({ ...item, lugar, valor: valorDe(id), nome: NOMES[id]! });
  }
  return saida;
}

export type EstadoDaPeca = "uso" | "tem" | "falta";
export const estadoDaPeca = (p: Peca, v: Vestimenta): EstadoDaPeca => (!p.tem ? "falta" : valorEmUso(p.lugar, v) === p.valor ? "uso" : "tem");

/** O que falta, em poucas palavras. `retalho`: o número vem com o ícone de retalho. `nomeDaInsignia` devolve o nome só de insígnia que a pessoa já conhece. */
export interface Caminho { readonly texto: string; readonly retalho: boolean }
export function caminhoDaPeca(p: Pick<ItemDoCatalogo, "tem" | "ganho" | "preco">, nomeDaInsignia: (id: string) => string | null): Caminho | null {
  if (p.tem) return null;
  const sep = p.ganho.indexOf(":");
  const tipo = sep < 0 ? p.ganho : p.ganho.slice(0, sep), alvo = sep < 0 ? "" : p.ganho.slice(sep + 1);
  if (tipo === "nivel") return { texto: `Nível ${alvo}`, retalho: false };
  if (tipo === "acabamentos") return { texto: alvo === "1" ? "1 especial" : `${alvo} especiais`, retalho: false };
  if (tipo === "insignia") { const n = nomeDaInsignia(alvo); return { texto: n === null || n === "" ? "Com uma insígnia" : `Com a ${n}`, retalho: false }; }
  if (p.preco !== null) return { texto: String(p.preco), retalho: true };
  return { texto: "No embrulho", retalho: false };
}

export type AcaoDaBarra =
  | { readonly tipo: "usar" }
  | { readonly tipo: "emUso" }
  | { readonly tipo: "costurar"; readonly preco: number }
  | { readonly tipo: "faltam"; readonly quanto: number; readonly preco: number }
  | { readonly tipo: "caminho"; readonly caminho: Caminho };

/** O único botão do pé: usar o que tem, costurar o que dá, dizer quanto falta, ou o caminho do que não se costura. */
export function acaoDaPeca(p: Peca, v: Vestimenta, retalhos: number, nomeDaInsignia: (id: string) => string | null): AcaoDaBarra {
  if (p.tem) return valorEmUso(p.lugar, v) === p.valor ? { tipo: "emUso" } : { tipo: "usar" };
  if (p.preco !== null) return retalhos >= p.preco ? { tipo: "costurar", preco: p.preco } : { tipo: "faltam", quanto: p.preco - retalhos, preco: p.preco };
  return { tipo: "caminho", caminho: caminhoDaPeca(p, nomeDaInsignia)! };
}

export const fraseDosRetalhos = (n: number): string => (n === 1 ? "1 retalho" : `${n} retalhos`);
export const fraseDosFaltantes = (n: number): string => (n === 1 ? "Falta 1 retalho" : `Faltam ${n} retalhos`);
export const DICA_DOS_RETALHOS = "Retalhos vêm de insígnias repetidas e de cada nível novo.";

export interface PecaDoConjunto { readonly lugar: LugarDeEnfeite; readonly valor: string; readonly nome: string; readonly raridade: ItemDoCatalogo["raridade"]; readonly tem: boolean }
export interface PlanoDeConjunto {
  readonly conjunto: ConjuntoDeEnfeites;
  readonly pecas: readonly PecaDoConjunto[];
  readonly tem: number;
  readonly total: number;
  /** A vestimenta com tudo o que a pessoa já tem posto. */
  readonly alvo: Vestimenta;
  /** Há algo para pôr? */
  readonly muda: boolean;
}

/** Vestir conjunto põe só o que a pessoa já tem; o resto fica como está. */
export function planoDoConjunto(c: ConjuntoDeEnfeites, catalogo: readonly ItemDoCatalogo[], v: Vestimenta): PlanoDeConjunto {
  const pecas: PecaDoConjunto[] = [];
  let alvo = v;
  for (const lugar of ["capa", "bolso", "pingente", "fonte", "efeito", "placa"] as const) {
    const valor = c.pecas[lugar];
    if (valor === undefined) continue;
    const item = catalogo.find((x) => x.id === `${lugar}-${valor}`);
    if (item === undefined) continue;
    pecas.push({ lugar, valor, nome: NOMES[item.id]!, raridade: item.raridade, tem: item.tem });
    if (item.tem) alvo = comPeca(alvo, lugar, valor);
  }
  return { conjunto: c, pecas, tem: pecas.filter((p) => p.tem).length, total: pecas.length, alvo, muda: !mesmaVestimenta(alvo, v) };
}
export const planosDosConjuntos = (catalogo: readonly ItemDoCatalogo[], v: Vestimenta): PlanoDeConjunto[] => CONJUNTOS.map((c) => planoDoConjunto(c, catalogo, v)).filter((p) => p.total > 0);

/**
 * Põe sobre `base` as peças que `prova` mostra diferente de `atual` (o que não está em prova fica como está em `base`). `leva` decide quais vão: as outras ficam com o que `base` já tem.
 * É a conta do "Usar"/"Costurar" (vai tudo o que está em prova e a pessoa tem) e da prova que continua depois de gravar outra coisa (vai toda).
 */
export function levarAProva(prova: Vestimenta, atual: Vestimenta, base: Vestimenta = atual, leva: (lugar: LugarDeEnfeite, valor: string) => boolean = () => true): Vestimenta {
  let saida = base;
  for (const lugar of ["capa", "bolso", "pingente", "fonte", "efeito", "placa"] as const) {
    const valor = valorEmUso(lugar, prova);
    if (valor !== valorEmUso(lugar, atual) && leva(lugar, valor)) saida = comPeca(saida, lugar, valor);
  }
  return saida;
}

/** A pessoa já tem a peça? (o padrão de cada lugar é de todo mundo) */
export const temAPeca = (catalogo: readonly ItemDoCatalogo[], lugar: LugarDeEnfeite, valor: string): boolean => valor === PADRAO[lugar] || catalogo.some((x) => x.id === `${lugar}-${valor}` && x.tem);

/** O que desfazer depois de uma mudança gravada: só o que mudou volta (o resto pode ter mudado de outro jeito no meio). */
export interface Desfazer { readonly visual: VisualDoAtelie | null; readonly nome: EstiloDoNome | null }
export function desfazerDe(antes: Vestimenta, depois: Vestimenta): Desfazer | null {
  const visual = mesmoVisualDoAtelie(antes.visual, depois.visual) ? null : antes.visual;
  const nome = mesmoEstilo(antes.nome, depois.nome) ? null : antes.nome;
  return visual === null && nome === null ? null : { visual, nome };
}

/** A ação de estilo do nome como o relay quer: o padrão é `null`. */
export const acaoDoNome = (n: EstiloDoNome): { readonly acao: "nome"; readonly fonte: string | null; readonly efeito: string | null; readonly placa: string | null } =>
  ({ acao: "nome", fonte: n.fonte ?? null, efeito: n.efeito ?? null, placa: n.placa ?? null });

export interface Novidades { readonly porAba: ReadonlySet<AbaDoAtelie>; readonly ids: ReadonlySet<string> }
export function novidades(a: Pick<AtelieDoPerfil, "novos">): Novidades {
  const ids = new Set(a.novos);
  const porAba = new Set<AbaDoAtelie>();
  for (const id of ids) { const l = lugarDe(id); const aba = ABAS.find((x) => l !== null && x.lugares.includes(l)); if (aba !== undefined) porAba.add(aba.id); }
  return { porAba, ids };
}

/** O contador do nome do fichário só aparece perto do fim. */
export function contadorDoNome(texto: string, maximo: number): string | null {
  const n = [...texto].length;
  return n >= maximo - 6 ? `${n}/${maximo}` : null;
}

/** O próximo da grade com as setas: esquerda/direita andam um, cima/baixo andam uma fileira (`colunas`); Home e End vão às pontas. Nulo = a tecla não é da grade. */
export function destinoNaGrade(tecla: string, atual: number, total: number, colunas: number): number | null {
  if (total <= 0) return null;
  const c = Math.max(1, Math.trunc(colunas));
  if (tecla === "Home") return 0;
  if (tecla === "End") return total - 1;
  const passo = tecla === "ArrowRight" ? 1 : tecla === "ArrowLeft" ? -1 : tecla === "ArrowDown" ? c : tecla === "ArrowUp" ? -c : 0;
  if (passo === 0) return null;
  const n = atual + passo;
  if (Math.abs(passo) === 1) return (n + total) % total;
  return n < 0 || n >= total ? atual : n;
}

/** O que o fichário mostra em cada aba: fechado para a capa (e o pingente) se ver, aberto para os bolsos; nulo = tanto faz. */
export function ficharioNaAba(aba: AbaDoAtelie): boolean | null {
  return aba === "bolso" ? true : aba === "nome" ? null : false;
}

/** Como a peça que não se compra chega, em uma frase curta (o rodapé da peça escolhida). */
export function fraseDeComoGanhar(ganho: string, nomeDaInsignia: (id: string) => string | null): string {
  const doisPontos = ganho.indexOf(":");
  const tipo = doisPontos < 0 ? ganho : ganho.slice(0, doisPontos), alvo = doisPontos < 0 ? "" : ganho.slice(doisPontos + 1);
  if (tipo === "nivel") return `Chega no nível ${alvo}`;
  if (tipo === "acabamentos") return alvo === "1" ? "Libere 1 especial" : `Libere ${alvo} especiais`;
  if (tipo === "insignia") { const nome = nomeDaInsignia(alvo); return nome === null ? "Vem com uma insígnia" : `Vem com a ${nome}`; }
  return "Pode vir num embrulho";
}

// Spec 054, fatia 1: o modelo puro da revelação de carta nova no fichário (sem DOM, sem ponte). Calcula o próximo bolso livre, a fila, o estado de cada carta e o selo.
// A tela (fatias 3 e 4) só desenha o que este arquivo decide; a geometria dos bolsos é a de `fichario-modelo.ts`.
import type { InsigniaDoPerfil } from "./contrato";
import { POR_FOLHA, vistaDoItem } from "./fichario-modelo";

export type Raridade = InsigniaDoPerfil["raridade"];
/** De onde veio a carta: `nivel` (5, 10, 20...) vem antes do `sorteio` do mesmo nível (decisão 5). O contrato ainda não diz a origem; sem ela vale `sorteio`. */
export type OrigemDaCarta = "nivel" | "sorteio";

/** Uma carta nova como o modelo a recebe. */
export interface CartaNova {
  readonly id: string;
  readonly raridade: Raridade;
  readonly origem?: OrigemDaCarta;
}

/** Quantas cartas na fila liberam o "Virar todas" (decisão 2). */
export const MINIMO_PARA_VIRAR_TODAS = 3;
/** O selo da barra não passa de "9+". */
export const TETO_DO_SELO = 9;

const PESO_DA_RARIDADE: Readonly<Record<Raridade, number>> = { comum: 0, incomum: 1, rara: 2, ultrarara: 3, unica: 4 };

/** Onde fica um bolso: o índice na lista do fichário, a vista, a folha dentro da vista (0 ou 1) e a posição na folha (0 a 8). */
export interface LugarDoBolso {
  readonly indice: number;
  readonly vista: number;
  readonly folha: number;
  readonly posicao: number;
}

/** O lugar do bolso de índice `indice` (a mesma conta de `folhasDaVista`: 9 bolsos por folha, `folhas` folhas por vista). */
export function lugarDoBolso(indice: number, folhas: 1 | 2): LugarDoBolso {
  const i = Math.max(0, Math.trunc(Number.isFinite(indice) ? indice : 0));
  const naVista = i % (folhas * POR_FOLHA);
  return { indice: i, vista: vistaDoItem(i, folhas), folha: Math.floor(naVista / POR_FOLHA), posicao: naVista % POR_FOLHA };
}

/** O próximo bolso livre: o primeiro depois das cartas que a conta já tinha (as obtidas vêm antes dos versos de "falta" em `bolsosDoFichario`). */
export const proximoBolsoLivre = (jaTinha: number, folhas: 1 | 2): LugarDoBolso => lugarDoBolso(jaTinha, folhas);

/** A fila: da mais comum para a melhor; na mesma raridade, as de nível antes das do sorteio; empate mantém a ordem de chegada. Não muda a lista de entrada. */
export function ordenarFila(novas: readonly CartaNova[]): CartaNova[] {
  return novas
    .map((c, k) => ({ c, k }))
    .sort((a, b) => PESO_DA_RARIDADE[a.c.raridade] - PESO_DA_RARIDADE[b.c.raridade] || pesoDeOrigem(a.c) - pesoDeOrigem(b.c) || a.k - b.k)
    .map((x) => x.c);
}
const pesoDeOrigem = (c: CartaNova): number => (c.origem === "nivel" ? 0 : 1);

/** Um passo da fila já com o lugar onde a carta assenta. `repetida`: já existe um bolso dela (não ocupa bolso novo; no fim soma +1 nele). */
export interface PassoDaFila {
  readonly id: string;
  readonly raridade: Raridade;
  readonly repetida: boolean;
  readonly lugar: LugarDoBolso;
}

/**
 * Monta a fila de revelação. `idsQueJaTinha`: as obtidas de antes, na ordem do fichário (sem as novas); a primeira carta nova não repetida assenta no bolso seguinte a elas, a próxima no outro, e assim por diante.
 * Carta cujo id já está em `idsQueJaTinha`, ou já apareceu antes na fila, é repetida: usa o bolso que já existe e não gasta bolso novo.
 */
export function montarFila(novas: readonly CartaNova[], idsQueJaTinha: readonly string[], folhas: 1 | 2): PassoDaFila[] {
  const bolso = new Map<string, number>();
  idsQueJaTinha.forEach((id, k) => { if (!bolso.has(id)) bolso.set(id, k); });
  let proximo = bolso.size;
  return ordenarFila(novas).map((c) => {
    const existente = bolso.get(c.id);
    if (existente !== undefined) return { id: c.id, raridade: c.raridade, repetida: true, lugar: lugarDoBolso(existente, folhas) };
    bolso.set(c.id, proximo);
    return { id: c.id, raridade: c.raridade, repetida: false, lugar: lugarDoBolso(proximo++, folhas) };
  });
}

/** Quantas cópias o bolso mostra ("x2") depois que a repetida se funde nele: as que tinha mais uma por repetida virada. */
export const copiasDepoisDe = (copiasAntes: number, repetidasViradas: number): number => Math.max(1, Math.trunc(copiasAntes)) + Math.max(0, Math.trunc(repetidasViradas));

/** "Virar todas" só aparece com 3 ou mais cartas ainda de costas na fila. */
export const podeVirarTodas = (deCostas: number): boolean => deCostas >= MINIMO_PARA_VIRAR_TODAS;

// ---------------------------------------------------------------- o estado da sessão de revelação

export type EstadoDaCarta = "deCostas" | "virada";

export interface SessaoDeRevelacao {
  readonly fila: readonly PassoDaFila[];
  readonly estados: Readonly<Record<string, EstadoDaCarta>>;
  /** Cartas que já entraram animadas nesta sessão (assentaram). Reabrir depois de fechar no meio não repete a entrada. */
  readonly entrou: readonly string[];
}

export const iniciarSessao = (fila: readonly PassoDaFila[]): SessaoDeRevelacao => ({ fila, estados: Object.fromEntries(fila.map((p) => [p.id, "deCostas" as const])), entrou: [] });

/** A carta assentou (a entrada animada aconteceu). */
export const assentar = (s: SessaoDeRevelacao, id: string): SessaoDeRevelacao => (s.entrou.includes(id) || !(id in s.estados) ? s : { ...s, entrou: [...s.entrou, id] });

/** A carta virou (é aqui, e só aqui, que o app manda a "vista"; a spec 7). Virar uma já virada não muda nada. */
export const virar = (s: SessaoDeRevelacao, id: string): SessaoDeRevelacao => (s.estados[id] !== "deCostas" ? s : { ...s, estados: { ...s.estados, [id]: "virada" }, entrou: s.entrou.includes(id) ? s.entrou : [...s.entrou, id] });

/** As cartas de costas, na ordem da fila. */
export const deCostas = (s: SessaoDeRevelacao): PassoDaFila[] => s.fila.filter((p) => s.estados[p.id] === "deCostas");

/** A próxima de costas depois de `id` (ou a primeira de costas, sem `id`); nulo quando acabou. */
export function proximaDeCostas(s: SessaoDeRevelacao, depoisDe?: string): PassoDaFila | null {
  const de = depoisDe === undefined ? -1 : s.fila.findIndex((p) => p.id === depoisDe);
  return s.fila.slice(de + 1).find((p) => s.estados[p.id] === "deCostas") ?? null;
}

/** Os ids a marcar como vistos, na ordem, quando a pessoa toca em "Virar todas" (um por vez, como a spec 7 manda). Vazio se o botão não estaria à vista. */
export const idsDoVirarTodas = (s: SessaoDeRevelacao): string[] => (podeVirarTodas(deCostas(s).length) ? deCostas(s).map((p) => p.id) : []);

export const acabou = (s: SessaoDeRevelacao): boolean => deCostas(s).length === 0;

/** Fechou no meio: as que faltam seguem novas (de costas no bolso). Devolve a fila que a próxima abertura recebe e o que ela deve fazer com cada uma: nenhuma repete a entrada animada. */
export function aoFechar(s: SessaoDeRevelacao): { readonly restantes: readonly PassoDaFila[]; readonly semEntradaAnimada: true } {
  return { restantes: deCostas(s), semEntradaAnimada: true };
}

/** Reabre com as cartas ainda novas: todas de costas, todas já marcadas como "entraram" (aparecem no bolso sem a animação de assentar). */
export function reabrirSessao(restantes: readonly PassoDaFila[]): SessaoDeRevelacao {
  const s = iniciarSessao(restantes);
  return { ...s, entrou: restantes.map((p) => p.id) };
}

// ---------------------------------------------------------------- o selo

/** O número do selo da barra: 0 = sem selo (volta o NOVO da Mumu), 1 a 9, e "9+" acima disso. */
export function textoDoSelo(novas: number): string | null {
  const n = Math.trunc(Number.isFinite(novas) ? novas : 0);
  if (n <= 0) return null;
  return n > TETO_DO_SELO ? `${TETO_DO_SELO}+` : String(n);
}

/** O nome do selo para o leitor de tela (spec 8): "Insígnias, 3 novas". */
export function nomeDoSelo(novas: number): string {
  const n = Math.max(0, Math.trunc(Number.isFinite(novas) ? novas : 0));
  return n === 0 ? "Insígnias" : `Insígnias, ${n} ${n === 1 ? "nova" : "novas"}`;
}

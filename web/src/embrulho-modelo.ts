// O embrulho (spec 057, seções 4.1 e 7): o enfeite novo chega num pacotinho de pano. Modelo puro (sem DOM): a fila, as fases e os tempos por raridade. A tela só desenha o que sai daqui.

import { NOMES, lugarDe, valorDe, type ItemDoCatalogo, type LugarDeEnfeite, type RaridadeDeEnfeite } from "./enfeites-catalogo";
import { revelacaoAbreSozinha } from "./fichario-revelacao-modelo";
import type { Som } from "./fichario-sfx";

export interface Embrulho { readonly id: string; readonly lugar: LugarDeEnfeite; readonly valor: string; readonly nome: string; readonly raridade: RaridadeDeEnfeite }

/** A fila, na ordem em que o servidor manda (do mais antigo ao mais novo); id que a página não conhece ou que não está no catálogo fica de fora. */
export function filaDeEmbrulhos(novos: readonly string[], catalogo: readonly ItemDoCatalogo[]): Embrulho[] {
  const porId = new Map(catalogo.map((c) => [c.id, c] as const));
  const vistos = new Set<string>();
  const saida: Embrulho[] = [];
  for (const id of novos) {
    const item = porId.get(id), lugar = lugarDe(id);
    if (vistos.has(id) || item === undefined || lugar === null || !Object.prototype.hasOwnProperty.call(NOMES, id)) continue;
    vistos.add(id);
    saida.push({ id, lugar, valor: valorDe(id), nome: NOMES[id]!, raridade: item.raridade });
  }
  return saida;
}

export type FaseDoEmbrulho = "fechado" | "abrindo" | "aberto";
export interface EstadoDaFila { readonly indice: number; readonly fase: FaseDoEmbrulho }
export const ESTADO_INICIAL: EstadoDaFila = { indice: 0, fase: "fechado" };

/** Clique no pacote: fechado começa a abrir; abrindo pula para aberto; aberto fica. */
export function tocar(e: EstadoDaFila): EstadoDaFila {
  return e.fase === "fechado" ? { ...e, fase: "abrindo" } : e.fase === "abrindo" ? { ...e, fase: "aberto" } : e;
}
/** Usar ou guardar: o próximo embrulho, fechado; `null` = acabou. */
export function proximo(e: EstadoDaFila, total: number): EstadoDaFila | null {
  return e.indice + 1 >= total ? null : { indice: e.indice + 1, fase: "fechado" };
}
export const contadorDaFila = (indice: number, total: number): string | null => (total > 1 ? `${indice + 1} de ${total}` : null);

/** Cores de raridade do fichário (fichario.css), para a fita e o brilho. */
export const COR_DA_RARIDADE: Readonly<Record<RaridadeDeEnfeite, string>> = { comum: "#d8dde6", incomum: "#7fe39a", rara: "#6fb6ff", ultrarara: "#d58bff", unica: "#7dffd6" };

export interface TemposDoEmbrulho {
  /** O laço solta. */
  readonly laco: number;
  /** As quatro pontas do pano abrem (começa no fim do laço, com sobreposição). */
  readonly pano: number;
  readonly atrasoDoPano: number;
  /** A peça sobe. */
  readonly sobe: number;
  readonly atrasoDaSubida: number;
  readonly fagulhas: number;
  readonly som: Som;
  /** O fim de tudo (≤ 1400). */
  readonly total: number;
}

/** Comum é curto; ultrarara ganha fagulhas e um acorde. Leve ou movimento reduzido: só um fade curto. */
export function temposDoEmbrulho(raridade: RaridadeDeEnfeite, leve: boolean): TemposDoEmbrulho {
  const som: Som = raridade === "unica" ? "apresentarUnica" : raridade === "ultrarara" ? "apresentarUltra" : raridade === "rara" ? "apresentarRara" : "apresentarComum";
  if (leve) return { laco: 0, pano: 0, atrasoDoPano: 0, sobe: 180, atrasoDaSubida: 0, fagulhas: 0, som, total: 180 };
  const rico = raridade === "ultrarara" || raridade === "unica";
  const atrasoDoPano = rico ? 300 : 220, pano = rico ? 440 : 360, atrasoDaSubida = atrasoDoPano + 180, sobe = rico ? 560 : 420;
  const fagulhas = raridade === "comum" ? 0 : raridade === "incomum" ? 4 : raridade === "rara" ? 8 : 16;
  return { laco: atrasoDoPano + 60, pano, atrasoDoPano, sobe, atrasoDaSubida, fagulhas, som, total: Math.min(1400, atrasoDaSubida + sobe + (rico ? 220 : 80)) };
}

/** Posições das fagulhas (determinísticas: nada de sorteio): ângulo e distância em volta da peça. */
export function fagulhas(n: number): { readonly angulo: number; readonly distancia: number; readonly atraso: number; readonly lado: number }[] {
  return Array.from({ length: Math.max(0, Math.min(24, Math.trunc(n))) }, (_, k) => ({
    angulo: (k * 137.508) % 360,
    distancia: 70 + ((k * 53) % 60),
    atraso: (k * 37) % 220,
    lado: 3 + ((k * 11) % 5),
  }));
}

/** Nunca abre sozinho durante a transmissão (a mesma regra da revelação de insígnia, spec 054). */
export const embrulhoAbreSozinho = (transmitindo: boolean, foco: boolean): boolean => revelacaoAbreSozinha(transmitindo, foco);

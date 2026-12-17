// O XP e o nível da própria conta, sem DOM (testável em Node): os textos curtos, a largura da barra e o plano da animação (spec 042, 7.2.2). A tela (nivel-xp.ts) só desenha o que sai daqui.
// Pouco texto de propósito: o número do nível e a barra falam sozinhos; o detalhe em números vai na dica (title) e no leitor de tela.

import type { XpDaConta } from "./contrato";

/** As durações da animação, em ms: as mesmas da spec 042, 7.2.2 (a barra de XP nasce só na casca web, sem equivalente no WinForms). */
export const DURACAO_DO_XP = { encher: 400, fimDoNivel: 220, depoisDoNivel: 260, brilho: 520 } as const;

/** A largura da barra, de 0 a 100: a fração que o app mandou (sempre abaixo de 1: a barra só fecha quando o nível sobe). */
export function percentualDoXp(xp: Pick<XpDaConta, "fracao">): number {
  return Math.round(Math.max(0, Math.min(0.999, Number.isFinite(xp.fracao) ? xp.fracao : 0)) * 1000) / 10;
}

/** Quantos XP faltam para o próximo nível; nunca zero (com zero o nível já teria subido). */
export function faltamXp(xp: Pick<XpDaConta, "atual" | "proximo">): number {
  return Math.max(1, xp.proximo - xp.atual);
}

/** A linha curta do cartão: "28 / 45 XP". */
export function textoDoXp(xp: Pick<XpDaConta, "atual" | "proximo">): string {
  return `${xp.atual} / ${xp.proximo} XP`;
}

/** A dica do cabeçalho da barra e o texto do leitor de tela: "Nível 7 · 28/72 XP. Faltam 44 XP". */
export function dicaDoXp(xp: XpDaConta): string {
  return `Nível ${xp.nivel} · ${xp.atual}/${xp.proximo} XP. Faltam ${faltamXp(xp)} XP`;
}

/** A dica do cartão "Seu nível": a de cima mais o total acumulado (o total só aparece aqui, para não poluir a tela). */
export function dicaCompletaDoXp(xp: XpDaConta): string {
  return `${dicaDoXp(xp)}. Total: ${xp.total} XP`;
}

/** A pílula da recompensa, curta: "Nv 8: ganha insígnia". Toda subida de nível da conta sorteia uma insígnia (spec 044, seção 4, "100% de chance"). A frase inteira vai na dica (`dicaDaPilula`). */
export function rotuloDaPilula(xp: Pick<XpDaConta, "nivel">): string {
  return `Nv ${xp.nivel + 1}: ganha insígnia`;
}

/** O sorteio é garantido a cada nível; a repetida soma uma cópia (spec 044, seções 4 e 6), por isso a dica não diz "nova". */
export function dicaDaPilula(xp: Pick<XpDaConta, "nivel">): string {
  return `No nível ${xp.nivel + 1}: sorteio de uma insígnia (a repetida soma uma cópia)`;
}

/**
 * O que animar quando a leitura muda de `antes` para `depois`.
 * `nenhum`: nada mudou. `direto`: só mostra (primeira leitura, XP para baixo, outro custo de nível, conta que some, movimento reduzido).
 * `enche`: o XP subiu dentro do nível. `sobe`: o nível subiu (enche até o fim, volta ao começo e anda até a fração nova, com brilho).
 */
export type PlanoDoXp = "nenhum" | "direto" | "enche" | "sobe";

export function planoDoXp(antes: XpDaConta | null, depois: XpDaConta | null, reduzirMovimento: boolean): PlanoDoXp {
  if (depois === null || antes === null) return "direto";
  if (depois.nivel < antes.nivel || (depois.nivel === antes.nivel && (depois.atual < antes.atual || depois.proximo !== antes.proximo))) return "direto";
  if (depois.nivel === antes.nivel && depois.atual === antes.atual) return "nenhum";
  return reduzirMovimento ? "direto" : depois.nivel === antes.nivel ? "enche" : "sobe";
}

/**
 * Os quadros-chave da subida de nível numa animação só (largura em %): vai até o fim em `fimDoNivel` ms, volta a 0 e anda até `destino` em `depoisDoNivel` ms.
 * Os dois quadros do meio ficam tão juntos que a volta a 0 é instantânea.
 */
export function quadrosDaSubida(de: number, destino: number): { readonly largura: string; readonly offset: number }[] {
  const total = DURACAO_DO_XP.fimDoNivel + DURACAO_DO_XP.depoisDoNivel;
  const meio = DURACAO_DO_XP.fimDoNivel / total;
  return [
    { largura: `${de}%`, offset: 0 },
    { largura: "100%", offset: meio },
    { largura: "0%", offset: meio + 0.0001 },
    { largura: `${destino}%`, offset: 1 },
  ];
}

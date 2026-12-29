// "Ver" na central do sino (spec 061): o pedido de abrir o painel dos emotes de um grupo espera a tela Grupos aparecer. Sem DOM.

/** Se a tela não apareceu neste prazo (o app recusou a troca), o painel não abre sozinho mais tarde. */
export const PRAZO_DO_PEDIDO_MS = 10_000;

let pedido: { readonly grupo: string; readonly ate: number } | null = null;
const ouvintes = new Set<() => void>();

export function pedirPainelDosEmotes(grupo: string, agora = Date.now()): void {
  pedido = { grupo, ate: agora + PRAZO_DO_PEDIDO_MS };
  for (const ouvinte of [...ouvintes]) ouvinte();
}

export const painelPedido = (agora = Date.now()): string | null => (pedido !== null && agora < pedido.ate ? pedido.grupo : null);

export function pedidoAtendido(): void { pedido = null; }

export function aoPedirPainel(ouvinte: () => void): () => void {
  ouvintes.add(ouvinte);
  return () => { ouvintes.delete(ouvinte); };
}

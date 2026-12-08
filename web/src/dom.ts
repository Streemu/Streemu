// Helper mínimo para montar elementos sem innerHTML: o texto vem do motor e nunca é interpretado como HTML.

export function el<K extends keyof HTMLElementTagNameMap>(
  tag: K,
  classe: string,
  texto?: string,
  filhos: readonly Node[] = [],
): HTMLElementTagNameMap[K] {
  const no = document.createElement(tag);
  no.className = classe;
  if (texto !== undefined) no.textContent = texto;
  no.append(...filhos);
  return no;
}

/** Põe atributos (role, aria-*, type...) num nó já criado e o devolve. Valores são sempre texto, nunca HTML. */
export function com<T extends Element>(no: T, atributos: Readonly<Record<string, string>>): T {
  for (const [chave, valor] of Object.entries(atributos)) no.setAttribute(chave, valor);
  return no;
}

const MESES =["janeiro", "fevereiro", "março", "abril", "maio", "junho", "julho", "agosto", "setembro", "outubro", "novembro", "dezembro"] as const;

/** "2026-12-01" → "1 de dezembro de 2026". Entrada fora do formato volta como veio. */
export function dataPorExtenso(iso: string): string {
  const partes = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso);
  if (!partes) return iso;
  const mes = MESES[Number(partes[2]) - 1];
  return mes ? `${Number(partes[3])} de ${mes} de ${partes[1]}` : iso;
}

/** Id do cartão de uma versão: "Não lançado" → "versao-Não-lançado". Único lugar que o calcula. */
export function idDaVersao(rotulo: string): string {
  return `versao-${rotulo.replace(/\s+/g, "-")}`;
}

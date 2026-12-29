// O modelo da tela do fichário (F2 do fichário web; spec 043, 044, 050): só funções puras, testadas em Node. A ordem salva, o mover de um item, os textos do detalhe (data, cópias, "como se obtém") e o filtro
// das que faltam. Nada aqui conhece DOM nem motor. O app manda os fatos; a página só os ordena e os diz em frases curtas.

import type { InsigniaDoPerfil, InsigniaQueFalta } from "./contrato";

const MESES = ["janeiro", "fevereiro", "março", "abril", "maio", "junho", "julho", "agosto", "setembro", "outubro", "novembro", "dezembro"] as const;

export const TEXTO_SEM_DATA = "data ainda não disponível";
export const TEXTO_SEM_DICA = "Ainda não contamos como se ganha esta.";

/**
 * As obtidas na ordem que a pessoa salvou. O que a ordem não cita (insígnia nova) vai ao fim, na ordem em que o app mandou (a do catálogo); id citado que a conta não tem, ou repetido, é ignorado.
 * Sem ordem salva, vale a do app.
 */
export function ordenarObtidas<T extends Pick<InsigniaDoPerfil, "id">>(obtidas: readonly T[], ordem: readonly string[] | undefined | null): T[] {
  const porId = new Map<string, T>();
  for (const i of obtidas) if (!porId.has(i.id)) porId.set(i.id, i);
  const saida: T[] = [];
  for (const id of ordem ?? []) {
    const i = porId.get(id);
    if (i !== undefined) { saida.push(i); porId.delete(id); }
  }
  for (const i of porId.values()) saida.push(i);
  return saida;
}

/** Os ids de uma lista, para mandar ao app. */
export const idsDe = (lista: readonly Pick<InsigniaDoPerfil, "id">[]): string[] => lista.map((i) => i.id);

/** Tira `id` de onde está e o põe junto de `vizinha`, antes ou depois dela. Se uma das duas não está na lista, devolve uma cópia sem mudar. */
export function moverJunto(ids: readonly string[], id: string, vizinha: string, depois: boolean): string[] {
  if (id === vizinha || !ids.includes(id) || !ids.includes(vizinha)) return [...ids];
  const copia = ids.filter((i) => i !== id);
  copia.splice(copia.indexOf(vizinha) + (depois ? 1 : 0), 0, id);
  return copia;
}

/** Tira `id` de onde está e o põe na posição `para` (0 a n-1) da lista que sobra. Fora da lista ou posição igual: devolve uma cópia sem mudar. */
export function moverPara(ids: readonly string[], id: string, para: number): string[] {
  const de = ids.indexOf(id);
  const copia = [...ids];
  if (de < 0) return copia;
  const alvo = Math.max(0, Math.min(Math.trunc(para), ids.length - 1));
  copia.splice(de, 1);
  copia.splice(alvo, 0, id);
  return copia;
}

/** Um passo para antes (-1) ou para depois (+1). Nas pontas não muda. */
export function moverPasso(ids: readonly string[], id: string, passo: number): string[] {
  const de = ids.indexOf(id);
  return de < 0 ? [...ids] : moverPara(ids, id, de + passo);
}

export const mesmaOrdem = (a: readonly string[], b: readonly string[]): boolean => a.length === b.length && a.every((v, k) => v === b[k]);

/** "Mimi, posição 3 de 12": o que o leitor de tela diz depois de mover. */
export function frasePosicao(nome: string, posicao: number, total: number): string {
  return `${nome}, posição ${posicao} de ${total}`;
}

/** O selo de uso e o de destaque são só ícone na tela: aqui o leitor de tela os lê no botão da insígnia. */
export function rotuloDoSlot(nome: string, nivelExtenso: string, posicao: number, total: number, emUso: boolean, reordena: boolean, noDestaque = false): string {
  return `${nome}, ${nivelExtenso}${emUso ? ", em uso" : ""}${noDestaque ? ", no destaque" : ""}, ${posicao} de ${total}.${reordena ? " Alt e setas movem a insígnia." : ""}`;
}

/** "3 de dezembro de 2026" (a linha "Tem desde" já diz o resto; no fuso da pessoa; `utc` só para o teste). ISO que não é data, ou ausente: o texto neutro. */
export function textoDesde(iso: string | null | undefined, fuso: "local" | "utc" = "local"): string {
  if (typeof iso !== "string" || iso.trim() === "") return TEXTO_SEM_DATA;
  const t = Date.parse(iso);
  if (Number.isNaN(t)) return TEXTO_SEM_DATA;
  const d = new Date(t);
  const dia = fuso === "utc" ? d.getUTCDate() : d.getDate();
  const mes = fuso === "utc" ? d.getUTCMonth() : d.getMonth();
  const ano = fuso === "utc" ? d.getUTCFullYear() : d.getFullYear();
  return `${dia} de ${MESES[mes]} de ${ano}`;
}

/** "1 cópia" / "3 cópias"; sem número (o app não disse) ou menor que 1: nulo, e a tela não mostra a linha. */
export function textoCopias(n: number | undefined | null): string | null {
  if (typeof n !== "number" || !Number.isFinite(n) || n < 1) return null;
  const c = Math.trunc(n);
  return c === 1 ? "1 cópia" : `${c} cópias`;
}

/** O "como se obtém": o texto do catálogo, ou a frase neutra. Nunca inventa. */
export function textoDica(dica: string | null | undefined): string {
  return typeof dica === "string" && dica.trim() !== "" ? dica.trim() : TEXTO_SEM_DICA;
}

export const temDica = (dica: string | null | undefined): boolean => typeof dica === "string" && dica.trim() !== "";

/**
 * As que faltam, para o verso neutro. Fica de fora: a que a conta já tem (a lista de obtidas manda), a repetida, a sem id e a que o app marcou como secreta (o app já não manda secreta, mas a página
 * nunca depende disso: uma secreta não obtida não aparece, nem o nome).
 */
export function filtrarFaltando(faltando: readonly (InsigniaQueFalta & { readonly secreta?: boolean })[] | undefined | null, obtidas: readonly Pick<InsigniaDoPerfil, "id">[]): InsigniaQueFalta[] {
  const tenho = new Set(obtidas.map((i) => i.id));
  const vistos = new Set<string>();
  const saida: InsigniaQueFalta[] = [];
  for (const f of faltando ?? []) {
    if (typeof f.id !== "string" || f.id === "" || f.secreta === true || tenho.has(f.id) || vistos.has(f.id)) continue;
    vistos.add(f.id);
    saida.push({ id: f.id, ...(typeof f.nome === "string" && f.nome !== "" ? { nome: f.nome } : {}), ...(f.raridade !== undefined ? { raridade: f.raridade } : {}), dica: f.dica ?? null });
  }
  return saida;
}

export const NOME_DA_ESPECIAL = "Especial";
export const TEXTO_DA_ESPECIAL = "Dada em ocasiões especiais";

/** O nome do bolso de uma que falta: o do app, ou "Especial" quando o app não o entrega (insígnia especial: sem nome nem raridade). */
export const nomeDaFalta = (f: Pick<InsigniaQueFalta, "nome">): string => (f.nome !== undefined && f.nome !== "" ? f.nome : NOME_DA_ESPECIAL);

/** O "como se obtém" de uma que falta: a dica do catálogo; sem dica, a especial diz "Dada em ocasiões especiais" e as outras a frase neutra. */
export const dicaDaFalta = (f: Pick<InsigniaQueFalta, "nome" | "dica">): string => (temDica(f.dica) ? textoDica(f.dica) : ehEspecial(f) ? TEXTO_DA_ESPECIAL : TEXTO_SEM_DICA);

/** O requisito que o bolso fechado mostra no lugar de "Especial" e "Ainda não tem": só na especial (sem nome) que tem dica; senão `null` e o bolso fica como sempre. Decisão de 2026-12-17: não mostrar o nome, mostrar o requisito. */
export const requisitoDaFalta = (f: Pick<InsigniaQueFalta, "nome" | "dica">): string | null => (ehEspecial(f) && temDica(f.dica) ? textoDica(f.dica) : null);

/** Sem nome = o app não entregou o nome: é a especial que falta. */
export const ehEspecial = (f: Pick<InsigniaQueFalta, "nome">): boolean => typeof f.nome !== "string" || f.nome === "";

/** A segunda linha do detalhe de uma que falta: "Ainda não tem · Rara"; sem raridade (especial), só "Ainda não tem". */
export const rotuloDeRaridadeDaFalta = (f: Pick<InsigniaQueFalta, "raridade">): string => (f.raridade === undefined ? "Ainda não tem" : `Ainda não tem · ${RARIDADES[f.raridade]}`);

/** A frase de quando a lista de insígnias está vazia: enquanto o app ainda lê, "Lendo..." (não "sem insígnias", que ainda não é verdade); depois, a frase de vazio. */
export function fraseDoEstojoVazio(eu: boolean, lendo: boolean): string {
  if (lendo) return eu ? "Lendo o seu fichário..." : "Lendo o fichário...";
  return eu ? "Quando a conta receber a primeira insígnia ela aparece aqui." : "Ainda sem insígnias.";
}

// ---------------------------------------------------------------- o fichário de cartas (T1/T2): folhas de 9 bolsos, uma ou duas por vez

/** Bolsos de uma folha (3 x 3), como no fichário de sempre. */
export const POR_FOLHA = 9;
export const COLUNAS = 3;
/** A largura útil (px CSS) a partir da qual o fichário abre em duas folhas lado a lado, com a lombada no meio. */
export const LARGURA_PARA_DUAS_FOLHAS = 880;

/** Quantas folhas cabem: uma (estreito) ou duas (largo, fichário aberto). */
export const folhasPorVista = (larguraUtil: number): 1 | 2 => (Number.isFinite(larguraUtil) && larguraUtil >= LARGURA_PARA_DUAS_FOLHAS ? 2 : 1);

/** A largura (px CSS) do bolso do fichário aberto numa área deste tamanho, para preparar as imagens com ele ainda fechado. É a conta de `.fich-livro` (--altura), `.fich-folha` (--razao) e `.fich-grade` no fichario.css: mudou lá, muda aqui. */
export function larguraDoBolso(largura: number, altura: number): number {
  const n = folhasPorVista(largura);
  const folha = Math.min((altura - 28) * 0.75, (largura - 102 - 28 - 34) / n);
  return Math.max(0, (folha * (1 - 2 * 0.046 - 2 * 0.03)) / 3);
}

/** Bolsos por vista: 9 ou 18. */
export const bolsosPorVista = (larguraUtil: number): number => folhasPorVista(larguraUtil) * POR_FOLHA;

/** Quantas vistas (páginas ou pares de folhas) tem a lista; no mínimo uma (o fichário vazio ainda tem a folha). */
export const totalDeVistas = (total: number, folhas: 1 | 2): number => Math.max(1, Math.ceil(Math.max(0, total) / (folhas * POR_FOLHA)));

/** A vista onde está o item de posição `indice`. */
export const vistaDoItem = (indice: number, folhas: 1 | 2): number => Math.max(0, Math.floor(Math.max(0, indice) / (folhas * POR_FOLHA)));

/** Os itens de cada folha da vista `vista`: uma lista de até 9 por folha, sempre `folhas` folhas (a última pode vir vazia). */
export function folhasDaVista<T>(itens: readonly T[], vista: number, folhas: 1 | 2): T[][] {
  const porVista = folhas * POR_FOLHA;
  const ini = Math.max(0, vista) * porVista;
  return Array.from({ length: folhas }, (_, f) => itens.slice(ini + f * POR_FOLHA, ini + (f + 1) * POR_FOLHA));
}

/** Anda `passo` vistas sem passar das pontas. */
export const andarDeVista = (atual: number, passo: number, total: number): number => Math.max(0, Math.min(total - 1, Math.trunc(atual) + Math.trunc(passo)));

/** A vista não pode ficar além do fim quando a lista encolhe ou a janela alarga (duas folhas por vez). */
export const vistaValida = (vista: number, total: number): number => Math.max(0, Math.min(total - 1, Math.trunc(vista)));

/** Um bolso do fichário: a carta que a conta tem ou o verso do que falta (a especial que falta é anônima; a secreta não obtida nem chega aqui). */
export type Bolso =
  | { readonly tipo: "obtida"; readonly id: string; readonly insignia: InsigniaDoPerfil }
  | { readonly tipo: "falta"; readonly id: string; readonly falta: InsigniaQueFalta };

/** Todas lado a lado e sem divisão: as obtidas na ordem do fichário, depois o verso das que faltam (só a própria pessoa tem a lista; o fichário de um amigo é só o que ele tem). */
export function bolsosDoFichario(obtidas: readonly InsigniaDoPerfil[], faltando: readonly InsigniaQueFalta[]): Bolso[] {
  return [
    ...obtidas.map((insignia): Bolso => ({ tipo: "obtida", id: insignia.id, insignia })),
    ...faltando.map((falta): Bolso => ({ tipo: "falta", id: falta.id, falta })),
  ];
}

/** Os níveis de moldura que a pessoa pode pôr nesta insígnia: só os já alcançados (1 até o nível), nunca os futuros. */
export function molduraLiberadas(nivelAlcancado: number, maximo = 17): number[] {
  const n = Math.max(0, Math.min(maximo, Math.trunc(Number.isFinite(nivelAlcancado) ? nivelAlcancado : 0)));
  return Array.from({ length: n }, (_, k) => k + 1);
}

/** A largura (px do arquivo) em que a carta é assada: o menor tamanho da escada que cobre o que a tela mostra (px CSS vezes a densidade), para a mesma imagem servir a vários tamanhos de janela. */
export const TAMANHOS_DA_CARTA = [128, 192, 256, 384] as const;
export function tamanhoDaCarta(largura: number, densidade = 1): number {
  const alvo = Math.max(1, largura) * Math.max(1, Math.min(3, densidade));
  return TAMANHOS_DA_CARTA.find((t) => t >= alvo) ?? TAMANHOS_DA_CARTA[TAMANHOS_DA_CARTA.length - 1]!;
}

/**
 * As larguras que a ênfase pode tirar da fila ao trocar de carta: a grande e a nítida, SALVO as que coincidem com o degrau da grade (a mesma chave de pedido: telas 200% ou janela grande
 * assam a grade em 384) ou entre si. Cancelar essas apagaria a imagem que a grade da mesma carta ainda espera.
 */
export function largurasSoltaveis(grade: number, grande: number, nitida: number): number[] {
  const l: number[] = [];
  if (grande !== grade) l.push(grande);
  if (nitida !== grade && nitida !== grande) l.push(nitida);
  return l;
}

/** O bolso para onde uma tecla leva o foco dentro da vista (índice na lista dos bolsos visíveis); nulo = a tecla não anda pelas cartas. PageUp e PageDown (vista anterior e próxima) são da tela, não daqui. */
export function destinoDoFoco(tecla: string, de: number, visiveis: number): number | null {
  if (visiveis <= 0) return null;
  const alvo = tecla === "ArrowRight" ? de + 1 : tecla === "ArrowLeft" ? de - 1 : tecla === "ArrowDown" ? de + COLUNAS : tecla === "ArrowUp" ? de - COLUNAS : tecla === "Home" ? 0 : tecla === "End" ? visiveis - 1 : null;
  return alvo === null ? null : Math.max(0, Math.min(visiveis - 1, alvo));
}

/** O que cada tecla faz fora das cartas: setas laterais passam de folha quando o foco já está na ponta; PageUp e PageDown sempre. `ponta` diz se o foco já está na primeira ou na última carta da vista. */
export function teclaDeVista(tecla: string, ponta: "inicio" | "fim" | "meio"): -1 | 1 | 0 {
  if (tecla === "PageUp") return -1;
  if (tecla === "PageDown") return 1;
  if (tecla === "ArrowLeft" && ponta === "inicio") return -1;
  if (tecla === "ArrowRight" && ponta === "fim") return 1;
  return 0;
}

export const RARIDADES: Readonly<Record<InsigniaDoPerfil["raridade"], string>> = { comum: "Comum", incomum: "Incomum", rara: "Rara", ultrarara: "Ultrarara", unica: "Única" };

/** O resumo do topo: "12 insígnias · faltam 5" (só a própria sabe o que falta). */
export function resumoDoFichario(obtidas: number, faltam: number | null): string {
  const tenho = obtidas <= 0 ? "Nenhuma insígnia ainda" : obtidas === 1 ? "1 insígnia" : `${obtidas} insígnias`;
  if (faltam === null || faltam <= 0) return tenho;
  return `${tenho} · ${faltam === 1 ? "falta 1" : `faltam ${faltam}`}`;
}

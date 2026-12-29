// O catálogo de emotes da página (spec 061): o que vale agora, quem resolve um código `:nome:` e o que o menu mostra. Sem DOM. No app vem pronto do módulo `emotes` (Ui/Web/EmotesDaPonte.cs);
// sem ele (navegador, app sem resposta) vale a lista que veio na página. As regras são as do app (`Net/CatalogoDeEmotes.cs`).

import { RESERVA_GERADA } from "../emotes-reserva.gerado";
import type { Modulo } from "../modulo";

export interface EmoteDaPagina {
  readonly nome: string;
  readonly id: string;
  readonly estado: "ativo" | "retirado" | "bloqueado";
  readonly quadros?: number;
  readonly ms?: number;
  /** A imagem parada já está no app (senão a mensagem mostra o código e o menu, um quadrado). */
  readonly pronto: boolean;
  /** A tira dos quadros também. */
  readonly animado: boolean;
  /** Sem app: o nome da arte que veio com a página (`/arte/emote-<arte>-pequeno.png`). */
  readonly arte?: string;
}

export interface GrupoDeEmotes {
  readonly id: string;
  readonly nome: string;
  readonly emotes: readonly EmoteDaPagina[];
}

/** O estado do módulo `emotes`. */
export interface EstadoDosEmotes {
  readonly globais: readonly EmoteDaPagina[];
  readonly grupos: readonly GrupoDeEmotes[];
}

/** Acima disto o menu ganha o campo de busca. */
export const MENU_COM_BUSCA = 30;
/** Quantos se mexem de uma vez no menu; o resto, sob o mouse ou o foco. */
export const ANDANDO_NO_MENU = 21;
/** Na conversa o emote se mexe por este tempo depois que a mensagem chega. */
export const ANIMAR_NA_CHEGADA_MS = 5_000;

export const RESERVA: EstadoDosEmotes = {
  globais: RESERVA_GERADA.map((e) => ({ ...e, pronto: true, animado: e.quadros !== undefined, arte: e.nome })),
  grupos: [],
};

let atual: EstadoDosEmotes = RESERVA;
const ouvintes = new Set<() => void>();

export const catalogo = (): EstadoDosEmotes => atual;

export function definirCatalogo(novo: EstadoDosEmotes): void {
  if (!Array.isArray(novo?.globais) || !Array.isArray(novo.grupos)) return; // resposta torta: fica o que já valia
  atual = novo;
  for (const ouvinte of [...ouvintes]) ouvinte();
}

export function aoMudarCatalogo(ouvinte: () => void): () => void {
  ouvintes.add(ouvinte);
  return () => { ouvintes.delete(ouvinte); };
}

let modulo: Modulo<EstadoDosEmotes> | null = null;

/** Liga a página ao módulo `emotes` do app. Sem ele (motor sem módulos, app antigo) a lista da página continua valendo. */
export async function ligarCatalogo(novo: Modulo<EstadoDosEmotes>): Promise<void> {
  modulo = novo;
  novo.aoMudar(definirCatalogo);
  try { definirCatalogo(await novo.obter()); } catch { /* sem o módulo */ }
}

/** O menu vai aparecer: o app busca na frente o que ainda falta. */
export function pedirImagensDoMenu(): void {
  void modulo?.acao("menu").catch(() => {});
}

/**
 * O emote de um código, ou nulo (mostra o texto). Global primeiro, mesmo bloqueado (aí nenhum grupo toma o lugar); entre grupos, o id que veio na mensagem decide, e sem ele dois emotes
 * diferentes com o mesmo nome não são nenhum.
 */
export function acharEmote(nome: string, id?: string, em: EstadoDosEmotes = atual): EmoteDaPagina | null {
  const global = em.globais.find((e) => e.nome === nome);
  if (global !== undefined) return global.estado === "bloqueado" ? null : global;
  const candidatos = em.grupos.flatMap((g) => g.emotes.filter((e) => e.nome === nome));
  if (id !== undefined) {
    const certo = candidatos.find((e) => e.id === id);
    return certo !== undefined && certo.estado !== "bloqueado" ? certo : null;
  }
  const livres = candidatos.filter((e) => e.estado !== "bloqueado");
  return livres.length > 0 && livres.every((e) => e.id === livres[0]!.id) ? livres[0]! : null;
}

export interface SecaoDoMenu {
  /** Vazio nos globais. */
  readonly id: string;
  readonly nome: string;
  readonly emotes: readonly EmoteDaPagina[];
}

export const NOME_DOS_GLOBAIS = "Mumu";

/** O catálogo de uma live: os globais e só os grupos em comum com quem transmite (spec 061, 4.1). Sem a lista, tudo. */
export const catalogoDaLive = (em: EstadoDosEmotes, grupos?: readonly string[] | null): EstadoDosEmotes =>
  grupos === undefined || grupos === null ? em : { globais: em.globais, grupos: em.grupos.filter((g) => grupos.includes(g.id)) };

/** As seções do menu: os globais e uma por grupo que tenha o que escolher (nome repetido entre grupos com imagens diferentes fica de fora). */
export function secoesDoMenu(em: EstadoDosEmotes = atual): SecaoDoMenu[] {
  const ativos = (emotes: readonly EmoteDaPagina[]): EmoteDaPagina[] => emotes.filter((e) => e.estado === "ativo");
  const grupos = em.grupos.map((g) => ({
    id: g.id,
    nome: g.nome,
    emotes: ativos(g.emotes).filter((e) => !em.globais.some((x) => x.nome === e.nome) && acharEmote(e.nome, undefined, em)?.id === e.id),
  })).filter((s) => s.emotes.length > 0);
  return [{ id: "", nome: NOME_DOS_GLOBAIS, emotes: ativos(em.globais) }, ...grupos];
}

export const buscarNoMenu = (secoes: readonly SecaoDoMenu[], busca: string): SecaoDoMenu[] => {
  const q = busca.trim().replace(/:/g, "").toLowerCase();
  return q === "" ? [...secoes] : secoes.map((s) => ({ ...s, emotes: s.emotes.filter((e) => e.nome.includes(q)) })).filter((s) => s.emotes.length > 0);
};

/**
 * As setas na grade do menu com seções: `secoes` é quantos itens cada uma mostra. Para cima e para baixo anda uma linha, na mesma coluna; numa seção só, onde não há item abaixo fica parado, como
 * sempre; entrando em outra seção, cai no último da linha se ela for mais curta. Nulo = tecla que não é de andar.
 */
export function proximoNoMenu(secoes: readonly number[], colunas: number, indice: number, tecla: string): number | null {
  const total = secoes.reduce((a, b) => a + b, 0);
  if (total <= 0) return null;
  const passo = Math.max(1, colunas);
  if (tecla === "ArrowRight") return (indice + 1) % total;
  if (tecla === "ArrowLeft") return (indice - 1 + total) % total;
  if (tecla === "Home") return 0;
  if (tecla === "End") return total - 1;
  if (tecla !== "ArrowUp" && tecla !== "ArrowDown") return null;
  const linhas: { inicio: number; tamanho: number; secao: number }[] = [];
  let inicio = 0;
  secoes.forEach((n, secao) => {
    for (let i = 0; i < n; i += passo) linhas.push({ inicio: inicio + i, tamanho: Math.min(passo, n - i), secao });
    inicio += n;
  });
  const atualLinha = linhas.findIndex((l) => indice < l.inicio + l.tamanho);
  const destino = linhas[atualLinha + (tecla === "ArrowDown" ? 1 : -1)];
  if (destino === undefined) return indice;
  const coluna = indice - linhas[atualLinha]!.inicio;
  if (coluna < destino.tamanho) return destino.inicio + coluna;
  return destino.secao === linhas[atualLinha]!.secao ? indice : destino.inicio + destino.tamanho - 1;
}

/** Quantas voltas da animação cobrem o tempo pedido, sempre inteiras (ela para no primeiro quadro). */
export const voltasPara = (quadros: number, msDoQuadro: number, ms: number): number => (quadros > 1 && msDoQuadro > 0 ? Math.max(1, Math.ceil(ms / (quadros * msDoQuadro))) : 0);

/** O endereço da imagem: a rota do app (e do site) ou, sem app, a arte que veio com a página. */
export const urlDoEmote = (e: EmoteDaPagina, animada = false): string =>
  e.arte !== undefined ? `/arte/emote-${e.arte}${animada ? "-anim" : ""}-pequeno.png` : `/emotes/${e.id}/${animada ? "pa" : "p"}`;

/** A cara do botão que abre o menu: o `smug` se houver, senão o primeiro do menu com imagem. */
export function emoteDoBotao(em: EstadoDosEmotes = atual): EmoteDaPagina | null {
  const prontos = secoesDoMenu(em).flatMap((s) => s.emotes).filter((e) => e.pronto);
  return prontos.find((e) => e.nome === "smug") ?? prontos[0] ?? null;
}

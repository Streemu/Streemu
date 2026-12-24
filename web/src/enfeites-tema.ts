// O tema de cada capa do fichário (spec 057, seção 5): as cores do objeto inteiro (capa, lombada, forro, miolo, bolso, costura, ferragem), o material do grão, o tom dos sons, onde fica o emblema,
// onde entra a etiqueta do nome e o que se move. Só dados e regras, sem DOM (testável em Node). `resolverTema` é a porta de entrada do `visual`: só valores conhecidos viram classe.

import { conjuntoCompleto, PADRAO, valorConhecido, type RaridadeDeEnfeite } from "./enfeites-catalogo";
import { corPorId, normalizarNome } from "./fichario-visual-modelo";

/** As cores do objeto, nos mesmos papéis dos tokens `--barra-*` (a tela só troca as variáveis do nó vestido). */
export interface Paleta {
  /** O tom claro do material (topo do degradê da capa e da lombada). */
  readonly claro: string;
  /** O tom escuro do material (base). */
  readonly base: string;
  /** O miolo e as folhas. */
  readonly miolo: string;
  /** As linhas e a borda das peças. */
  readonly linha: string;
  /** O realce (folha, seleção). */
  readonly realce: string;
  /** A linha da costura e o destaque do zíper. */
  readonly costura: string;
  /** As argolas e as ferragens. */
  readonly metal: string;
}

export interface Ponto { readonly x: number; readonly y: number; readonly rx: number; readonly ry: number }
/** Onde a etiqueta do nome mora, em % da capa (centro e largura). */
export interface LugarDaEtiqueta { readonly x: number; readonly y: number; readonly w: number; readonly estilo: "tecido" | "papel" | "latao" | "vidro" | "neon" | "prata" | "ouro" }

export type CapaDeArte = "jeans" | "cortica" | "matelasse" | "biblioteca" | "vitral" | "bosque" | "fliperama" | "grimorio" | "aurora" | "relicario" | "horizonte";
export type Material = "couro" | "tecido" | "fosco";

export interface TemaDeCapa {
  readonly id: string;
  readonly raridade: RaridadeDeEnfeite;
  /** A arte pronta (`/enfeites/capa-<id>.webp`); nulo = couro, tecido e fosco, desenhados por código. */
  readonly arte: CapaDeArte | null;
  readonly material: Material;
  readonly paleta: Paleta | null;
  /** O emblema (centro e raios em % da arte): o alvo da vida e da abertura. */
  readonly emblema: Ponto;
  readonly etiqueta: LugarDaEtiqueta;
  /** Fator de altura dos sons de couro e de abrir (1 = o de hoje). */
  readonly tom: number;
}

const BRILHO_COURO: Ponto = { x: 50, y: 50, rx: 24.5, ry: 17.6 };
const ETIQUETA_COURO: LugarDaEtiqueta = { x: 50, y: 82, w: 54, estilo: "tecido" };

const P = (claro: string, base: string, miolo: string, linha: string, realce: string, costura: string, metal: string): Paleta => ({ claro, base, miolo, linha, realce, costura, metal });

export const TEMAS: Readonly<Record<string, TemaDeCapa>> = {
  couro: { id: "couro", raridade: "comum", arte: null, material: "couro", paleta: null, emblema: BRILHO_COURO, etiqueta: ETIQUETA_COURO, tom: 1 },
  tecido: { id: "tecido", raridade: "comum", arte: null, material: "tecido", paleta: null, emblema: BRILHO_COURO, etiqueta: ETIQUETA_COURO, tom: 1.08 },
  fosco: { id: "fosco", raridade: "comum", arte: null, material: "fosco", paleta: null, emblema: BRILHO_COURO, etiqueta: ETIQUETA_COURO, tom: 0.94 },
  jeans: { id: "jeans", raridade: "comum", arte: "jeans", material: "tecido", paleta: P("#59408A", "#2C1A4A", "#35245A", "#6C519E", "#8D70C0", "#BFA3E4", "#C9A263"), emblema: { x: 50, y: 50, rx: 29, ry: 22 }, etiqueta: { x: 49.5, y: 85.5, w: 38, estilo: "tecido" }, tom: 1.08 },
  cortica: { id: "cortica", raridade: "incomum", arte: "cortica", material: "fosco", paleta: P("#6E4A93", "#3D2558", "#4A2F4D", "#85659F", "#A686C4", "#D7A6BE", "#C9A263"), emblema: { x: 50, y: 50, rx: 26, ry: 19 }, etiqueta: { x: 50, y: 86, w: 36, estilo: "papel" }, tom: 1.12 },
  matelasse: { id: "matelasse", raridade: "incomum", arte: "matelasse", material: "couro", paleta: P("#6D2D66", "#3A1337", "#431A43", "#8A4A82", "#B06AA6", "#E7A8C2", "#D99AB5"), emblema: { x: 50, y: 48, rx: 27, ry: 17 }, etiqueta: { x: 50, y: 82, w: 46, estilo: "tecido" }, tom: 0.9 },
  biblioteca: { id: "biblioteca", raridade: "incomum", arte: "biblioteca", material: "tecido", paleta: P("#4A2260", "#240C36", "#2E1442", "#8A6D46", "#7C4F98", "#D8B46C", "#D2A85C"), emblema: { x: 52, y: 59, rx: 7.5, ry: 5.4 }, etiqueta: { x: 51.8, y: 42.4, w: 31, estilo: "latao" }, tom: 0.86 },
  vitral: { id: "vitral", raridade: "rara", arte: "vitral", material: "fosco", paleta: P("#56305F", "#2A1233", "#34193F", "#7A5484", "#9E6FAE", "#C9A3E0", "#8E8AA6"), emblema: { x: 50, y: 49.2, rx: 33.5, ry: 24.1 }, etiqueta: { x: 50, y: 83, w: 50, estilo: "vidro" }, tom: 1.18 },
  bosque: { id: "bosque", raridade: "rara", arte: "bosque", material: "tecido", paleta: P("#3D2250", "#26102A", "#1F2F33", "#3F6B64", "#5C9489", "#8EC4B4", "#8FB0A4"), emblema: { x: 49.5, y: 45, rx: 23, ry: 17 }, etiqueta: { x: 50, y: 88, w: 40, estilo: "tecido" }, tom: 0.95 },
  fliperama: { id: "fliperama", raridade: "rara", arte: "fliperama", material: "fosco", paleta: P("#4F3067", "#27143A", "#2D1A42", "#7E5AA8", "#A372C8", "#7FF3F0", "#B9A9E0"), emblema: { x: 50, y: 33.8, rx: 27, ry: 18 }, etiqueta: { x: 50, y: 90.5, w: 56, estilo: "neon" }, tom: 1.25 },
  grimorio: { id: "grimorio", raridade: "ultrarara", arte: "grimorio", material: "couro", paleta: P("#3B2756", "#190D29", "#231337", "#6C5C8C", "#8C76B4", "#C7BEE0", "#C4BCDA"), emblema: { x: 50, y: 50.4, rx: 33, ry: 23.8 }, etiqueta: { x: 50, y: 84.5, w: 46, estilo: "prata" }, tom: 0.84 },
  aurora: { id: "aurora", raridade: "ultrarara", arte: "aurora", material: "fosco", paleta: P("#35215C", "#150A2C", "#1D1040", "#5E6FA8", "#7E8FC8", "#8FE4CC", "#C9D4EC"), emblema: { x: 50, y: 50, rx: 25, ry: 20 }, etiqueta: { x: 50, y: 83, w: 46, estilo: "vidro" }, tom: 1.12 },
  relicario: { id: "relicario", raridade: "ultrarara", arte: "relicario", material: "couro", paleta: P("#5A2A66", "#2E1035", "#3A1A40", "#B08E4A", "#8F5A94", "#E6C472", "#E0BC66"), emblema: { x: 50, y: 49.7, rx: 13.6, ry: 12.8 }, etiqueta: { x: 50, y: 82.5, w: 42, estilo: "ouro" }, tom: 0.92 },
  horizonte: { id: "horizonte", raridade: "unica", arte: "horizonte", material: "fosco", paleta: P("#261A3A", "#0D0716", "#130B22", "#4C4A6E", "#5E5890", "#9BE8D0", "#7E86A8"), emblema: { x: 50, y: 49, rx: 31, ry: 12 }, etiqueta: { x: 50, y: 81, w: 46, estilo: "prata" }, tom: 0.76 },
};

/** A paleta de couro, tecido e fosco a partir da cor escolhida (a base da cor, escurecida no fundo). */
export function paletaDaCor(cor: { readonly base: string; readonly claro: string }): Paleta {
  return { claro: cor.base, base: escurecer(cor.base, 0.55), miolo: escurecer(cor.base, 0.66), linha: cor.claro, realce: cor.claro, costura: clarear(cor.claro, 0.35), metal: "#B9B2CF" };
}

const mistura = (hex: string, alvo: number, t: number): string => "#" + [1, 3, 5].map((i) => Math.round(parseInt(hex.slice(i, i + 2), 16) * (1 - t) + alvo * t).toString(16).padStart(2, "0")).join("");
export const escurecer = (hex: string, t: number): string => mistura(hex, 0, t);
export const clarear = (hex: string, t: number): string => mistura(hex, 255, t);

/** O que a tela precisa para desenhar o `visual` de alguém, já validado. */
export interface Vestido {
  readonly tema: TemaDeCapa;
  /** A paleta a aplicar (nulo = as cores do tema do app, o fichário de hoje). */
  readonly paleta: Paleta | null;
  readonly nome: string | null;
  readonly fonte: string;
  readonly bolso: string;
  readonly pingente: string;
  /** Capa, bolso e pingente do mesmo conjunto (o brilho a mais). */
  readonly conjunto: boolean;
}

/**
 * O `visual` que chega de fora (app, amigo, prova do Ateliê) resolvido. Devolve `null` quando nada muda em relação ao fichário de hoje (sem visual, ou só o padrão): a tela não toca em nada.
 */
export function resolverTema(bruto: unknown): Vestido | null {
  if (typeof bruto !== "object" || bruto === null) return null;
  const o = bruto as Record<string, unknown>;
  const capa = valorConhecido("capa", o["tipo"]) ? o["tipo"] : PADRAO.capa;
  const bolso = valorConhecido("bolso", o["bolso"]) ? o["bolso"] : PADRAO.bolso;
  const pingente = valorConhecido("pingente", o["pingente"]) ? o["pingente"] : PADRAO.pingente;
  const fonte = valorConhecido("fonte", o["fonte"]) ? o["fonte"] : PADRAO.fonte;
  const n = typeof o["nome"] === "string" ? normalizarNome(o["nome"]) : undefined;
  const nome = n !== undefined && n.ok ? n.nome : null;
  const tema = TEMAS[capa] ?? TEMAS["couro"]!;
  const cor = tema.arte === null ? corPorId(typeof o["cor"] === "string" ? o["cor"] : null) : undefined; // as capas prontas têm a cor delas
  const paleta = tema.paleta ?? (cor === undefined ? null : paletaDaCor(cor));
  if (capa === PADRAO.capa && paleta === null && nome === null && bolso === PADRAO.bolso && pingente === PADRAO.pingente) return null;
  return { tema, paleta, nome, fonte, bolso, pingente, conjunto: conjuntoCompleto({ capa, bolso, pingente }) !== null };
}

/** A variável CSS de cada papel da paleta (as mesmas que o CSS do fichário já usa). */
export function variaveisDaPaleta(p: Paleta): ReadonlyArray<readonly [string, string]> {
  return Object.entries({
    "--barra-ativo": p.claro, "--barra-fundo": p.base, "--barra-fundo-hover": p.miolo, "--barra-linha": p.linha + "88", "--barra-realce": p.realce,
    "--barra-texto": "#F7EDF8", "--barra-texto-suave": "#C8B6D8", "--accent": p.costura, "--ev-metal": p.metal, "--ev-claro": p.claro, "--ev-base": p.base,
  });
}
export const VARIAVEIS_DA_PALETA: readonly string[] = variaveisDaPaleta(TEMAS["jeans"]!.paleta!).map(([k]) => k);

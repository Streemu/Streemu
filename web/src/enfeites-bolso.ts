// Os bolsos do fichário (spec 057, 5) e o bolso premium das cartas com acabamento (spec 055, 6). O enfeite vive na BORDA do bolso e no vão até a carta, nunca sobre a arte. Aqui: a classe no contêiner,
// os desenhos (SVG em `data:`, gerados por funções puras, na caixa do próprio bolso: nada se distorce) e as duas peças da carta.
import "./enfeites-bolso.css";
import { valorConhecido } from "./enfeites-catalogo.js";

/** A caixa dos desenhos: o bolso (100 de largura, 135,2 de altura; a carta ocupa 88 x 123,2 a partir de 6) com 3,2 de respiro por fora. A carta, nesta caixa, vai de 9,2 a 97,2 e de 9,2 a 132,4. */
export const LARGURA = 106.4;
export const ALTURA = 141.6;
export const CARTA = { x: 9.2, y: 9.2, w: 88, h: 123.2 } as const;

/** A classe do contêiner para o valor, ou null no liso e no que não se conhece. */
export function classeDoBolso(valor: unknown): string | null {
  return valorConhecido("bolso", valor) && valor !== "liso" ? `bolso-${valor}` : null;
}

const svg = (corpo: string): string => `url("data:image/svg+xml,${encodeURIComponent(`<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 ${LARGURA} ${ALTURA}' preserveAspectRatio='none'>${corpo}</svg>`)}")`;

/** Acaso de semente fixa: o mesmo glitter e as mesmas estrelas sempre. */
export function sorteador(semente: number): () => number {
  let s = semente >>> 0;
  return () => { s = (Math.imul(s, 1664525) + 1013904223) >>> 0; return s / 4294967296; };
}

/** Um ponto no anel (entre a borda da caixa e a carta): escolhe o lado pelo comprimento. */
export function pontoNoAnel(r: () => number, faixa: number): { x: number; y: number } {
  const u = r() * 2 * (LARGURA + ALTURA), v = 1.6 + r() * faixa;
  if (u < LARGURA) return { x: u, y: v };
  if (u < 2 * LARGURA) return { x: u - LARGURA, y: ALTURA - v };
  if (u < 2 * LARGURA + ALTURA) return { x: v, y: u - 2 * LARGURA };
  return { x: LARGURA - v, y: u - 2 * LARGURA - ALTURA };
}

const n = (v: number): string => (Math.round(v * 100) / 100).toString();
const caixa = (m: number, rx: number, resto: string): string => `<rect x='${n(m)}' y='${n(m)}' width='${n(LARGURA - 2 * m)}' height='${n(ALTURA - 2 * m)}' rx='${rx}' fill='none' ${resto}/>`;
const FAGULHA = "M0 -1 C.12 -.32 .32 -.12 1 0 C.32 .12 .12 .32 0 1 C-.12 .32 -.32 .12 -1 0 C-.32 -.12 -.12 -.32 0 -1Z";
const faisca = (x: number, y: number, r: number, cor: string, o = 1): string => `<path d='${FAGULHA}' transform='translate(${n(x)} ${n(y)}) scale(${n(r)})' fill='${cor}' opacity='${o}'/>`;

function glitter(): string {
  const r = sorteador(7);
  const cores = ["#FFE8A3", "#FFFFFF", "#E9B7FF", "#FFC2D1", "#B9F3E6"];
  let c = "";
  for (let i = 0; i < 170; i++) {
    const p = pontoNoAnel(r, 6.5), cor = cores[Math.floor(r() * cores.length)]!;
    c += r() < .16 ? faisca(p.x, p.y, 1.6 + r() * 2.2, cor) : `<rect x='${n(p.x)}' y='${n(p.y)}' width='${n(.6 + r() * 1.3)}' height='${n(.6 + r() * 1.3)}' transform='rotate(45 ${n(p.x)} ${n(p.y)})' fill='${cor}' opacity='${n(.55 + r() * .45)}'/>`;
  }
  return c;
}

/** Uma fronde de samambaia do canto (0,0), crescendo para +x e +y. */
function fronde(): string {
  let c = "<path d='M2 30 C3 14 14 3 30 2' fill='none' stroke='#2F7A5E' stroke-width='1.3' stroke-linecap='round'/>";
  const pts: [number, number, number][] = [[2.6, 25, -75], [3.4, 20, -65], [5, 15.5, -52], [8, 11, -42], [12, 7.2, -30], [17, 4.6, -20], [23, 2.8, -8]];
  pts.forEach(([x, y, a], i) => {
    const t = 1 - i * .06;
    c += `<g transform='translate(${x} ${y}) rotate(${a}) scale(${n(t)})'><path d='M0 0 C2 -4.6 6 -5 8 -3 C6 0 2 1.4 0 0Z' fill='#4F9C77'/><path d='M0 0 C1.4 3.4 4.4 5.6 7.2 4.4 C6 1.6 3 -.2 0 0Z' fill='#3A8562'/><path d='M.6 0 L6 -2.6' stroke='#B8E5CB' stroke-width='.4' fill='none'/></g>`;
  });
  return c;
}

/** Caco de vidro no canto (0,0). */
function canto(): string {
  return "<path d='M0 0H26L20 8H8Z' fill='#6C54C9'/><path d='M0 0V26L8 20V8Z' fill='#2F8FA8'/><path d='M0 0L8 8H20L26 0Z' fill='#8F59BD' opacity='.85'/><path d='M8 8L20 8L14 14Z' fill='#E7A53B'/><path d='M8 8L8 20L14 14Z' fill='#C9588A'/>"
    + "<path d='M0 0H26L20 8H8L8 20L0 26ZM8 8L14 14L20 8M14 14L8 20M0 0L8 8' fill='none' stroke='#1A0320' stroke-width='1.1' stroke-linejoin='round'/><path d='M3 3.4L13 3.4' stroke='#fff' stroke-width='.9' opacity='.6'/>";
}

const nosCantos = (peca: string): string =>
  `<g>${peca}</g><g transform='translate(${LARGURA} 0) scale(-1 1)'>${peca}</g><g transform='translate(0 ${ALTURA}) scale(1 -1)'>${peca}</g><g transform='translate(${LARGURA} ${ALTURA}) scale(-1 -1)'>${peca}</g>`;

function constelacao(): string {
  const grupos: [number, number][][] = [
    [[4, 36], [6.6, 22], [3.4, 11], [13, 4], [30, 6.2], [46, 3.4]],
    [[62, 5.6], [78, 3], [96, 6], [102.4, 20], [99.4, 36]],
    [[102, 96], [104, 112], [99.4, 128], [101, 136.4], [84, 138.4], [68, 135.4]],
    [[40, 138], [24, 135.4], [8, 137], [3.6, 124], [6, 108], [3.2, 90]],
  ];
  let c = "";
  for (const g of grupos) {
    c += `<path d='M${g.map(([x, y]) => `${x} ${y}`).join("L")}' fill='none' stroke='#C9C3EE' stroke-width='.55' opacity='.8'/>`;
    g.forEach(([x, y], i) => { c += i % 3 === 0 ? faisca(x, y, 3.6, "#F4F2FF") : `<circle cx='${x}' cy='${y}' r='1.25' fill='#F4F2FF'/>`; });
  }
  const r = sorteador(11);
  for (let i = 0; i < 26; i++) { const p = pontoNoAnel(r, 6); c += `<circle cx='${n(p.x)}' cy='${n(p.y)}' r='${n(.3 + r() * .5)}' fill='#DAD6F5' opacity='.8'/>`; }
  return c;
}

/** Pérolas soltas nos cantos e no meio dos lados. */
function perolas(): string {
  const bolinha = (x: number, y: number, r: number): string => `<circle cx='${x}' cy='${y}' r='${r}' fill='#FDF6FA' stroke='#8A5F91' stroke-width='.75'/><circle cx='${n(x - r * .32)}' cy='${n(y - r * .36)}' r='${n(r * .34)}' fill='#fff'/>`;
  let c = "";
  for (const [x, y] of [[6.2, 6.2], [LARGURA - 6.2, 6.2], [6.2, ALTURA - 6.2], [LARGURA - 6.2, ALTURA - 6.2]] as const) {
    c += bolinha(x, y, 3.4) + bolinha(x + (x < 50 ? 6.4 : -6.4), y + (y < 50 ? -1.4 : 1.4), 1.9) + bolinha(x + (x < 50 ? -1.4 : 1.4), y + (y < 50 ? 6.4 : -6.4), 1.9);
  }
  for (const y of [ALTURA / 2]) c += bolinha(3.8, y, 2.2) + bolinha(LARGURA - 3.8, y, 2.2);
  return c;
}

export interface ArteDoBolso { readonly borda?: string; readonly tecido?: string }

/** Os desenhos de cada valor: `borda` vai por cima, só no anel; `tecido` é o fundo do bolso. Valor sem desenho (liso, só CSS) volta vazio. */
export function arteDoBolso(valor: unknown): ArteDoBolso {
  if (classeDoBolso(valor) === null) return {};
  switch (valor) {
    case "bolinhas": return { borda: svg(nosCantos("<circle cx='7' cy='7' r='3' fill='#EFA8AE'/><circle cx='16' cy='4.6' r='1.5' fill='#C09CD0'/><circle cx='4.6' cy='16' r='1.5' fill='#C09CD0'/>")) };
    case "costurado": return { borda: svg(caixa(3.6, 6.5, "stroke='#1A0320' stroke-width='2.4' stroke-dasharray='5 3.4' opacity='.45' transform='translate(.5 .7)'") + caixa(3.6, 6.5, "stroke='#EFA8AE' stroke-width='1.7' stroke-dasharray='5 3.4' stroke-linecap='round'")
      + nosCantos("<circle cx='7.4' cy='7.4' r='2.4' fill='#C09CD0' stroke='#4C255F' stroke-width='.6'/><circle cx='6.6' cy='7.4' r='.45' fill='#4C255F'/><circle cx='8.2' cy='7.4' r='.45' fill='#4C255F'/>")) };
    case "glitter": return { borda: svg(glitter()) };
    case "folhas": return { borda: svg(`<g>${fronde()}</g><g transform='translate(${LARGURA} ${ALTURA}) scale(-1 -1)'>${fronde()}</g><g transform='translate(${LARGURA} 0) scale(-.55 .55)'>${fronde()}</g><g transform='translate(0 ${ALTURA}) scale(.55 -.55)'>${fronde()}</g>`) };
    case "perola": return { borda: svg(caixa(2.2, 8, "stroke='#E9D3E3' stroke-width='.9'") + perolas()) };
    case "vitral": return { borda: svg(caixa(2, 6, "stroke='#1A0320' stroke-width='1.6' opacity='.7'") + nosCantos(`<g transform='scale(.74)'>${canto()}</g>`)
      + "<path d='M53.2 1.4L59 5.4L53.2 9L47.4 5.4Z M53.2 140.2L59 136.2L53.2 132.6L47.4 136.2Z' fill='#EFA8AE' stroke='#1A0320' stroke-width='.9'/><path d='M1.6 70.8L5.6 64.4L9 70.8L5.6 77.2Z M104.8 70.8L100.8 64.4L97.4 70.8L100.8 77.2Z' fill='#E7A53B' stroke='#1A0320' stroke-width='.9'/>") };
    case "constelacao": return { borda: svg(constelacao()) };
    case "neon": {
      const tubo = (d: string, cor: string): string => `<path d='${d}' fill='none' stroke='${cor}' stroke-width='6' opacity='.18' stroke-linecap='round'/><path d='${d}' fill='none' stroke='${cor}' stroke-width='3' opacity='.45' stroke-linecap='round'/><path d='${d}' fill='none' stroke='${cor}' stroke-width='1.3' stroke-linecap='round'/><path d='${d}' fill='none' stroke='#fff' stroke-width='.45' opacity='.8' stroke-linecap='round'/>`;
      return { borda: svg(tubo("M4 98V12Q4 4 12 4H72", "#FF4FD8") + tubo(`M${LARGURA - 4} 44V${ALTURA - 12}Q${LARGURA - 4} ${ALTURA - 4} ${LARGURA - 12} ${ALTURA - 4}H34`, "#3FE8FF")) };
    }
    case "prisma": return { borda: svg(nosCantos(faisca(8, 8, 5, "#FFFFFF") + faisca(15, 4.6, 2, "#FFFFFF", .9))) };
    case "horizonte": return { borda: svg(`<defs><linearGradient id='g' x1='0' y1='0' x2='1' y2='1'><stop offset='0' stop-color='#8FF5D2'/><stop offset='.28' stop-color='#fff'/><stop offset='.55' stop-color='#1A0320'/><stop offset='1' stop-color='#5ED6C0'/></linearGradient></defs>`
      + caixa(3.4, 7, "stroke='url(#g)' stroke-width='4.4' opacity='.25'") + caixa(3.4, 7, "stroke='url(#g)' stroke-width='1.2'") + faisca(19, 3.4, 4.2, "#F4FFFB") + faisca(LARGURA - 5, ALTURA - 26, 2.6, "#F4FFFB")) };
    default: return {};
  }
}

/** Veste o fichário: a classe do bolso no contêiner (as antigas saem) e os desenhos em variáveis. Liso ou desconhecido = sem nada. */
export function aplicarBolso(raiz: HTMLElement, valor: string): void {
  for (const c of [...raiz.classList]) if (c === "tem-bolso" || c.startsWith("bolso-")) raiz.classList.remove(c);
  raiz.style.removeProperty("--enf-borda");
  const classe = classeDoBolso(valor);
  if (classe === null) return;
  raiz.classList.add("tem-bolso", classe);
  const { borda } = arteDoBolso(valor);
  if (borda !== undefined) raiz.style.setProperty("--enf-borda", borda);
}

/** A carta Especial (1), Prisma (2) ou Estelar (3) ganha um bolso um degrau acima, por cima do bolso escolhido; 0 tira. */
export function bolsoDoAcabamento(li: HTMLElement, nivel: 0 | 1 | 2 | 3): void {
  li.querySelector(":scope > .bpre")?.remove();
  if (nivel !== 1 && nivel !== 2 && nivel !== 3) return;
  const peca = document.createElement("span");
  peca.className = `bpre bpre-${nivel}`;
  peca.setAttribute("aria-hidden", "true");
  if (nivel === 3) peca.style.setProperty("--bpre-ceu", ceuDaEstelar());
  li.append(peca);
}

/** O noturno da Estelar: pontos de luz no anel. */
export function ceuDaEstelar(): string {
  const r = sorteador(23);
  let c = "";
  for (let i = 0; i < 60; i++) { const p = pontoNoAnel(r, 6); c += r() < .12 ? faisca(p.x, p.y, 2.4 + r() * 1.6, "#FFF6C9") : `<circle cx='${n(p.x)}' cy='${n(p.y)}' r='${n(.3 + r() * .7)}' fill='#FFFFFF' opacity='${n(.5 + r() * .5)}'/>`; }
  return svg(c);
}

export interface PontosDoProgresso { readonly cheios: number; readonly total: number; readonly completo: boolean }

/** Os pontos da barrinha: um por passo entre o degrau anterior e o próximo, cheios os dados. `proximo` nulo = escada completa. */
export function pontosDoProgresso(passo: number, proximo: number | null, anterior = 0): PontosDoProgresso {
  if (proximo === null) return { cheios: 0, total: 0, completo: true };
  const base = anterior >= 0 && anterior < proximo ? anterior : 0;
  const total = Math.min(14, Math.max(1, Math.trunc(proximo - base)));
  return { cheios: Math.min(total, Math.max(0, Math.trunc(passo - base))), total, completo: false };
}

/** A barrinha de pespontos do pé do bolso. */
export function progressoDoAcabamento(passo: number, proximo: number | null, anterior = 0): HTMLElement {
  const p = pontosDoProgresso(passo, proximo, anterior);
  const no = document.createElement("span");
  no.className = `bprog${p.completo ? " completo" : ""}`;
  no.setAttribute("role", "img");
  no.setAttribute("aria-label", p.completo ? "Acabamentos completos" : `${p.cheios} de ${p.total} para o próximo acabamento`);
  if (p.completo) return no;
  for (let i = 0; i < p.total; i++) { const d = document.createElement("i"); if (i < p.cheios) d.className = "cheio"; no.append(d); }
  return no;
}

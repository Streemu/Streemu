// O couro do fichário (capa, verso, paredes, faixa e a capa que voa): um LADRILHO nítido de material, gerado uma vez em canvas e repetido (nunca uma folha esticada).
// Esticar uma imagem só sobre a capa e ampliar no zoom borrava tudo; o ladrilho tem alta frequência (grão bem definido, com borda), é sem emenda (cada traço é desenhado também deslocado de uma largura para os lados)
// e vai com tamanho fixo em px de tela (`TAMANHO_DO_LADRILHO`), então 1 px do ladrilho vale 1/DENSIDADE px de tela e o grão continua definido até DENSIDADE x de zoom (ou de pixel do aparelho).
// Só alfa (claro e escuro), por cima de qualquer cor do tema; entra como o fundo das peças de grão (`.fich-grao`, `.fich-faixa-grao`) numa folha de estilo construída (a página só aceita estilo pelo CSSOM e imagem `data:`).
// Sem blur, sem manchas largas esticadas e sem ruído branco por pixel: couro = grão de bolinhas com bisel (luz em cima, fresta embaixo), tecido = trama de fios com relevo, fosco = grão fino e seco.
// A codificação (WebP) é assíncrona e fora da thread principal (OffscreenCanvas.convertToBlob e FileReader), e o canvas é zerado depois. Sem canvas ou folha construída fica o couro liso (só os degradês do CSS). Parado, nada roda.

import type { IdDeTipoDeFichario } from "./contrato";

/** Um gerador pseudoaleatório pequeno com semente (mulberry32): o couro é o mesmo toda vez. */
function semente(s: number): () => number {
  let a = s >>> 0;
  return () => { a = (a + 0x6d2b79f5) >>> 0; let t = a; t = Math.imul(t ^ (t >>> 15), t | 1); t ^= t + Math.imul(t ^ (t >>> 7), t | 61); return ((t ^ (t >>> 14)) >>> 0) / 4294967296; };
}

type Ctx = CanvasRenderingContext2D | OffscreenCanvasRenderingContext2D;
type Tela = { c: HTMLCanvasElement | OffscreenCanvas; x: Ctx };

function tela(w: number, h: number): Tela | null {
  const c = typeof OffscreenCanvas === "function" ? new OffscreenCanvas(w, h) : document.createElement("canvas");
  c.width = w; c.height = h;
  const x = c.getContext("2d");
  return x === null ? null : { c, x };
}

/** O ladrilho tem `lado` px de imagem e aparece com este tamanho em px de tela (CSS): a densidade é lado / TAMANHO_DO_LADRILHO. */
export const TAMANHO_DO_LADRILHO = 256;
const LADO_PADRAO = 1024, LADO_FRACO = 512, LADO_MINIMO = 512, LADO_TETO = 2048;

/** Desenha `f` também deslocada de uma largura/altura para os lados: o ladrilho repete sem emenda. */
function enrolado(lado: number, f: (dx: number, dy: number) => void): void {
  for (const dx of [-lado, 0, lado]) for (const dy of [-lado, 0, lado]) f(dx, dy);
}

const FATIA_MS = 6; // cabe num quadro de 60 Hz com folga
/** Devolve a vez à página quando a fatia de tempo acaba: o desenho inteiro de uma vez prendia a thread principal ~130 ms (~0,5 s num PC fraco), bem quando a pessoa clica na capa. */
function criarRespiro(): () => Promise<void> | null {
  let desde = performance.now();
  return () => performance.now() - desde < FATIA_MS ? null : new Promise<void>((ok) => { window.setTimeout(() => { desde = performance.now(); ok(); }, 0); });
}
type Respiro = ReturnType<typeof criarRespiro>;

/** O couro: grão de couro curtido, uma grade de células irregulares (cada uma com um desvio ao acaso) que cobre tudo sem montes nem buracos; cada célula é um gomo com o bisel de uma luz no alto à esquerda e a fresta fina e definida entre os gomos. */
async function couro(x: Ctx, lado: number, r: () => number, respiro: Respiro): Promise<void> {
  const k = lado / 1024; // tudo escala com o ladrilho
  const n = 76, c = lado / n; // 76 x 76 gomos por ladrilho (cerca de 3,4 px de tela cada, no tamanho padrão): grão miúdo e denso
  for (let i = 0; i < n; i++) for (let j = 0; j < n; j++) {
    if (j % 8 === 0) { const vez = respiro(); if (vez !== null) await vez; }
    const cx = (i + 0.5 + (r() - 0.5) * 0.5) * c + (j % 2) * c * 0.25, cy = (j + 0.5 + (r() - 0.5) * 0.5) * c;
    const raio = c * (0.56 + r() * 0.16), forte = 0.65 + r() * 0.35;
    enrolado(lado, (dx, dy) => {
      const gx = cx + dx, gy = cy + dy;
      if (gx < -raio || gy < -raio || gx > lado + raio || gy > lado + raio) return;
      const g = x.createRadialGradient(gx - raio * 0.3, gy - raio * 0.35, raio * 0.05, gx, gy, raio);
      g.addColorStop(0, `rgba(255, 255, 255, ${(0.1 * forte).toFixed(3)})`); g.addColorStop(0.6, "rgba(255, 255, 255, 0)"); g.addColorStop(0.85, `rgba(0, 0, 0, ${(0.07 * forte).toFixed(3)})`); g.addColorStop(1, `rgba(0, 0, 0, ${(0.2 * forte).toFixed(3)})`);
      x.fillStyle = g; x.beginPath(); x.arc(gx, gy, raio, 0, Math.PI * 2); x.fill();
      x.strokeStyle = `rgba(0, 0, 0, ${(0.13 * forte).toFixed(3)})`; x.lineWidth = Math.max(1, 1.1 * k); // a fresta definida
      x.beginPath(); x.arc(gx, gy, raio, 0, Math.PI * 2); x.stroke();
    });
  }
}

/** O tecido: fios horizontais e verticais que se cruzam (por cima e por baixo, alternando), cada fio com luz no meio e sombra nas beiras; as beiras são nítidas. */
async function tecido(x: Ctx, lado: number, r: () => number, respiro: Respiro): Promise<void> {
  const fios = 64, passo = lado / fios, fio = passo * 0.82;
  for (let i = 0; i < fios; i++) for (let j = 0; j < fios; j++) {
    if (j % 16 === 0) { const vez = respiro(); if (vez !== null) await vez; }
    const porCima = (i + j) % 2 === 0; // o fio de cima neste cruzamento: horizontal ou vertical
    const forte = 0.75 + r() * 0.25;
    const px = j * passo, py = i * passo;
    const g = porCima ? x.createLinearGradient(px, py, px, py + passo) : x.createLinearGradient(px, py, px + passo, py);
    g.addColorStop(0, `rgba(0, 0, 0, ${(0.28 * forte).toFixed(3)})`); g.addColorStop(0.3, `rgba(255, 255, 255, ${(0.1 * forte).toFixed(3)})`); g.addColorStop(0.5, `rgba(255, 255, 255, ${(0.16 * forte).toFixed(3)})`); g.addColorStop(0.75, "rgba(0, 0, 0, 0)"); g.addColorStop(1, `rgba(0, 0, 0, ${(0.26 * forte).toFixed(3)})`);
    x.fillStyle = g;
    if (porCima) x.fillRect(px, py + (passo - fio) / 2, passo, fio); else x.fillRect(px + (passo - fio) / 2, py, fio, passo);
  }
}

/** O fosco: um grão fino e seco (pontinhos definidos, claros e escuros, de alfa baixo e sem ficar branco): quase liso, com uma poeira que pega a luz. */
async function fosco(x: Ctx, lado: number, r: () => number, respiro: Respiro): Promise<void> {
  const k = lado / 1024, n = Math.round(16000 * k * k);
  for (let i = 0; i < n; i++) {
    if (i % 64 === 0) { const vez = respiro(); if (vez !== null) await vez; }
    const px = Math.floor(r() * lado), py = Math.floor(r() * lado), claro = r() > 0.55, t = (1 + (r() > 0.8 ? 1 : 0)) * Math.max(1, Math.round(k * 1.5));
    x.fillStyle = claro ? `rgba(255, 255, 255, ${(0.05 + r() * 0.07).toFixed(3)})` : `rgba(0, 0, 0, ${(0.06 + r() * 0.1).toFixed(3)})`;
    enrolado(lado, (dx, dy) => { if (px + dx > -t && py + dy > -t && px + dx < lado && py + dy < lado) x.fillRect(px + dx, py + dy, t, t); });
  }
}

/** A imagem `data:` (WebP com alfa; PNG se o navegador não souber) sem travar a thread principal: `convertToBlob` (OffscreenCanvas) ou `toBlob`, e `FileReader` para virar `data:`. Vazio se algo falhar. */
async function codificar(c: HTMLCanvasElement | OffscreenCanvas): Promise<string> {
  const blob = c instanceof OffscreenCanvas ? await c.convertToBlob({ type: "image/webp", quality: 0.95 }) : await new Promise<Blob | null>((ok) => c.toBlob(ok, "image/webp", 0.95));
  if (blob === null || blob.size < 64) return "";
  return await new Promise<string>((ok) => { const f = new FileReader(); f.onload = () => ok(typeof f.result === "string" ? f.result : ""); f.onerror = () => ok(""); f.readAsDataURL(blob); });
}

/** Os materiais do fichário (os mesmos ids do tipo que a pessoa escolhe: `IdDeTipoDeFichario`). */
export type TipoDeMaterial = IdDeTipoDeFichario;

/** O que a tela de personalização troca: o tipo, a cor (CSS; dá um tom leve ao ladrilho), a semente (outro desenho do mesmo material) e o lado do ladrilho em px (512 a 2048; padrão 1024). A cor de fundo em si vem das variáveis do tema; o ladrilho é só alfa por cima dela. */
export interface ParametrosDoMaterial { readonly tipo: TipoDeMaterial; readonly cor?: string; readonly semente?: number; readonly lado?: number }

/** Desenha UM ladrilho de material (quadrado, sem emenda) e devolve a imagem `data:`. Vazio se algo falhar. */
export async function gerarMaterial(p: ParametrosDoMaterial): Promise<string> {
  const lado = Math.min(LADO_TETO, Math.max(LADO_MINIMO, Math.round(p.lado ?? LADO_PADRAO)));
  const t = tela(lado, lado);
  if (t === null) return "";
  const r = semente(p.semente ?? 37), respiro = criarRespiro();
  if (p.tipo === "couro") await couro(t.x, lado, r, respiro);
  else if (p.tipo === "tecido") await tecido(t.x, lado, r, respiro);
  else await fosco(t.x, lado, r, respiro);
  if (p.cor !== undefined) { t.x.globalAlpha = 0.06; t.x.fillStyle = p.cor; t.x.fillRect(0, 0, lado, lado); t.x.globalAlpha = 1; } // um tom leve da cor escolhida, para o material acompanhar
  const url = await codificar(t.c);
  t.c.width = 0; t.c.height = 0; // zera o canvas: a memória volta já
  return url;
}

/**
 * A folha de estilo do grão. A imagem (um `data:` de MBs) vai ESCRITA na regra, nunca numa variável: um `var()` com ela refaz o texto inteiro em cada peça que a usa, e o fichário fechado tem mais de 30
 * (a página parava ~0,6 s ao fechar). Em variável fica só o tamanho, que a capa em voo troca (`--couro-tam`).
 */
function instalarGrao(seletor: string, url: string): void {
  const folha = new CSSStyleSheet();
  folha.replaceSync(`${seletor} { background-image: url(${url}); background-size: var(--couro-tam, ${TAMANHO_DO_LADRILHO}px ${TAMANHO_DO_LADRILHO}px); }`);
  document.adoptedStyleSheets = [...document.adoptedStyleSheets, folha];
}

const materiaisProntos = new Set<string>();
/** O ladrilho de tecido ou de fosco (spec 057): só para quem veste uma capa desse material; uma regra por material, nas peças com a classe `ev-m-<tipo>`. */
export async function prepararMaterial(tipo: TipoDeMaterial): Promise<void> {
  if (tipo === "couro" || materiaisProntos.has(tipo) || typeof CSSStyleSheet === "undefined" || !("adoptedStyleSheets" in document)) return;
  materiaisProntos.add(tipo);
  try {
    const url = await gerarMaterial({ tipo, lado: LADO_FRACO });
    if (url === "") return;
    try { const img = new Image(); img.src = url; await img.decode(); } catch { /* sem decode(): instala assim mesmo */ }
    instalarGrao(`.ev-m-${tipo} :is(.fich-grao, .fich-faixa-grao)`, url); // mais forte que o couro e mais fraca que a capa com arte (`.ev-arte`), que não tem grão
  } catch (e) { materiaisProntos.delete(tipo); console.warn("material indisponível:", e); }
}

/** O PC é fraco? Poucos núcleos ou pouca memória: o ladrilho de 512 px basta (a metade da densidade) e custa um quarto. */
function pcFraco(): boolean {
  const n = navigator as Navigator & { deviceMemory?: number };
  return (n.hardwareConcurrency ?? 8) <= 4 || (n.deviceMemory ?? 8) <= 4;
}

let pronto = false;
let preparando = false;
let falhou = false;
let agendado = false;

/** Gera o ladrilho e instala a regra (uma vez; custa algumas dezenas de ms). 1024 px, ou 512 px num PC fraco ou se o maior falhar. Em tela de dpr alto sobe a 2048 (o grão continua definido). A falha fica marcada e vai ao console, sem tentar de novo. */
export async function prepararCouro(): Promise<void> {
  if (pronto || preparando || falhou) return;
  preparando = true;
  try {
    if (typeof CSSStyleSheet === "undefined" || !("adoptedStyleSheets" in document)) { falhou = true; return; }
    const dpr = window.devicePixelRatio || 1;
    const lado = pcFraco() ? LADO_FRACO : dpr >= 1.75 ? 2048 : LADO_PADRAO;
    let url = "";
    for (const l of lado > LADO_PADRAO ? [lado, LADO_PADRAO, LADO_FRACO] : lado === LADO_PADRAO ? [lado, LADO_FRACO] : [lado]) {
      try { url = await gerarMaterial({ tipo: "couro", lado: l }); } catch { url = ""; }
      if (url !== "") break;
    }
    if (url === "") { falhou = true; return; }
    // decodifica ANTES de instalar: sem isso a imagem decodifica no primeiro quadro que a usa (soluço de ~1 s sem GPU, ao chegar a textura no meio de um clique)
    try { const img = new Image(); img.src = url; await img.decode(); } catch { /* sem decode(): instala assim mesmo */ }
    instalarGrao(".fich-grao, .fich-faixa-grao", url);
    pronto = true;
  } catch (e) {
    falhou = true;
    console.warn("couro indisponível, fica o couro liso:", e);
  } finally { preparando = false; }
}

/**
 * Pede o couro para quando o navegador estiver ocioso de verdade (ao montar o fichário), nunca no meio do gesto: gerar a textura custa dezenas de ms e, no quadro do gesto, vira soluço.
 * Sem `requestIdleCallback`, um `setTimeout` curto. Devolve a função que cancela o pedido (a tela que desmontou não deixa callback na fila).
 */
export function agendarCouro(): () => void {
  if (pronto || falhou || agendado) return () => {};
  agendado = true;
  const rodar = (): void => { agendado = false; void prepararCouro(); };
  if (typeof window.requestIdleCallback === "function") {
    const id = window.requestIdleCallback(rodar);
    return () => { if (agendado) { window.cancelIdleCallback(id); agendado = false; } };
  }
  const id = window.setTimeout(rodar, 200);
  return () => { if (agendado) { window.clearTimeout(id); agendado = false; } };
}

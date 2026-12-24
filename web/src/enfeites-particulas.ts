// A vida das capas raras e acima (spec 057, seção 5): camadas pequenas sobre a arte, animadas só por CSS (transform e opacity; nenhum quadro de JS), com no máximo 24 partículas; a pausa (aba escondida, fora de
// vista, 20 s sem ponteiro) é uma classe no nó da tela; a abertura especial das ultrararas e da única é uma camada de WAAPI que se apaga sozinha em até 900 ms.
// Os dados (onde cada partícula mora, em % da arte 864 x 1200) não tocam no DOM: o teste conta e confere.

export const TETO_DE_PARTICULAS = 24;
export const DURACAO_DA_ABERTURA = 900;
/** Sem ponteiro sobre a tela por este tempo, tudo para. */
export const OCIO_MS = 20_000;

/** Uma partícula: posição (%), tamanho (% da largura), atraso e duração (s). */
export interface Particula { readonly x: number; readonly y: number; readonly t: number; readonly atraso: number; readonly dur: number; readonly classe: string }

const px = (x: number, y: number): [number, number] => [(x / 864) * 100, (y / 1200) * 100];
const P = (x: number, y: number, t: number, atraso: number, dur: number, classe: string): Particula => ({ x, y, t, atraso, dur, classe });
const daArte = (x: number, y: number, t: number, atraso: number, dur: number, classe: string): Particula => P(...px(x, y), t, atraso, dur, classe);

/** Uma sequência fixa (a mesma capa sempre mexe do mesmo jeito). */
function sorte(semente: number): () => number {
  let s = semente;
  return () => { s = (s * 48271) % 2147483647; return s / 2147483647; };
}
function chuva(n: number, semente: number, classe: string, x: [number, number], y: [number, number], t: [number, number], dur: [number, number]): Particula[] {
  const r = sorte(semente);
  return Array.from({ length: n }, () => {
    const d = dur[0] + r() * (dur[1] - dur[0]);
    return P(x[0] + r() * (x[1] - x[0]), y[0] + r() * (y[1] - y[0]), t[0] + r() * (t[1] - t[0]), -r() * d, d, classe);
  });
}

export const PARTICULAS: Readonly<Record<string, readonly Particula[]>> = {
  bosque: ([[103, 380], [230, 372], [616, 328], [193, 547], [250, 698], [772, 631], [745, 808], [529, 975], [486, 832], [651, 690], [676, 790], [798, 932], [412, 1025], [275, 997]] as const)
    .map(([x, y], i) => daArte(x, y, 2.4, -(i * 0.83) % 7, 3.6 + (i % 5) * 0.7, "ev-vl")),
  grimorio: chuva(14, 41, "ev-fagulha", [14, 86], [62, 96], [0.8, 1.9], [3.4, 6]),
  aurora: chuva(18, 17, "ev-neve", [3, 97], [-4, 40], [0.7, 1.7], [7, 12]),
  relicario: chuva(16, 29, "ev-poeira", [10, 90], [30, 95], [0.7, 1.7], [4.5, 8]),
  horizonte: [
    ...chuva(14, 53, "ev-orbita", [0, 100], [0, 100], [0.7, 1.5], [9, 17]),
    ...chuva(8, 67, "ev-espiral", [0, 100], [0, 100], [0.6, 1.3], [4, 7]),
  ],
};

/** Que capa tem vida própria (rara para cima). */
export const temVida = (capa: string): boolean => ["vitral", "bosque", "fliperama", "grimorio", "aurora", "relicario", "horizonte"].includes(capa);
export const temAberturaEspecial = (capa: string): boolean => ["grimorio", "aurora", "relicario", "horizonte"].includes(capa);

function caixa(classe: string, estilo: Readonly<Record<string, string>> = {}): HTMLElement {
  const n = document.createElement("span");
  n.className = classe;
  for (const [k, v] of Object.entries(estilo)) n.style.setProperty(k, v);
  return n;
}

const ponto = (p: Particula): HTMLElement => caixa(`ev-part ${p.classe}`, { left: `${p.x.toFixed(2)}%`, top: `${p.y.toFixed(2)}%`, width: `${p.t.toFixed(2)}%`, "animation-delay": `${p.atraso.toFixed(2)}s`, "animation-duration": `${p.dur.toFixed(2)}s` });

/** Um recorte da própria arte (círculo ou elipse, em px da arte 864 x 1200), que pode girar em volta do próprio centro. */
function recorte(arte: string, cx: number, cy: number, rx: number, ry: number, classe: string): HTMLImageElement {
  const img = document.createElement("img");
  img.className = `ev-recorte ${classe}`; img.alt = ""; img.draggable = false; img.decoding = "async"; img.src = arte;
  const [x, y] = px(cx, cy);
  img.style.clipPath = `ellipse(${((rx / 864) * 100).toFixed(2)}% ${((ry / 1200) * 100).toFixed(2)}% at ${x.toFixed(2)}% ${y.toFixed(2)}%)`;
  img.style.transformOrigin = `${x.toFixed(2)}% ${y.toFixed(2)}%`;
  return img;
}

/** O quadro (% da arte) como estilo. */
const zona = (x0: number, y0: number, x1: number, y1: number): Record<string, string> => ({ left: `${((x0 / 864) * 100).toFixed(2)}%`, top: `${((y0 / 1200) * 100).toFixed(2)}%`, width: `${(((x1 - x0) / 864) * 100).toFixed(2)}%`, height: `${(((y1 - y0) / 1200) * 100).toFixed(2)}%` });

/** A camada de vida de uma capa. `mexe` = falso (modo leve): só o que é parte do desenho parado (nada de partículas nem recortes animados). `null` = a capa não tem vida. */
export function vidaDaCapa(capa: string, arte: string, mexe: boolean): HTMLElement | null {
  if (!temVida(capa) || !mexe) return null;
  const v = caixa(`ev-vida ev-vida-${capa}`);
  v.setAttribute("aria-hidden", "true");
  const partes: HTMLElement[] = [];
  if (capa === "vitral") {
    const passe = caixa("ev-passe", zona(142, 300, 722, 880));
    passe.append(caixa("ev-faixa-de-luz"));
    partes.push(passe, caixa("ev-luz ev-miolo-vitral", zona(342, 470, 522, 650)));
  } else if (capa === "bosque") {
    partes.push(
      recorte(arte, 145, 815, 76, 52, "ev-chapeu"), recorte(arte, 735, 830, 76, 52, "ev-chapeu ev-chapeu-b"),
      caixa("ev-luz ev-gelha", zona(70, 815, 225, 930)), caixa("ev-luz ev-gelha ev-gelha-b", zona(655, 825, 815, 940)),
      caixa("ev-luz ev-gelha ev-gelha-p", zona(185, 915, 265, 985)), caixa("ev-luz ev-gelha ev-gelha-p ev-gelha-b", zona(635, 955, 710, 1020)),
    );
  } else if (capa === "fliperama") {
    partes.push(
      caixa("ev-pisca", zona(313, 386, 388, 452)), caixa("ev-pisca ev-pisca-b", zona(476, 386, 551, 452)),
      caixa("ev-tubo", zona(34, 34, 830, 1166)), caixa("ev-botao-aceso", zona(553, 934, 637, 996)),
    );
  } else if (capa === "grimorio") {
    partes.push(
      recorte(arte, 432, 605, 281, 281, "ev-selo"), recorte(arte, 432, 605, 112, 112, "ev-selo ev-selo-dentro"),
      recorte(arte, 432, 591, 66, 72, "ev-gema"), caixa("ev-luz ev-brilho-da-gema", zona(352, 510, 512, 672)),
    );
  } else if (capa === "aurora") {
    partes.push(caixa("ev-faixa ev-faixa-1"), caixa("ev-faixa ev-faixa-2"), caixa("ev-faixa ev-faixa-3"));
  } else if (capa === "relicario") {
    const perola = caixa("ev-perola", zona(316, 447, 548, 745));
    perola.append(caixa("ev-faixa-de-luz"));
    partes.push(perola, caixa("ev-luz ev-halo-perola", zona(300, 440, 564, 752)));
  } else if (capa === "horizonte") {
    const disco = caixa("ev-disco", zona(122, 350, 742, 830));
    const orbita = PARTICULAS["horizonte"]!.filter((p) => p.classe === "ev-orbita").map((p, i) => {
      const a = caixa("ev-braco", { "animation-duration": `${p.dur.toFixed(2)}s`, "animation-delay": `${p.atraso.toFixed(2)}s`, "--giro": `${(i * 26) % 360}deg` });
      const pt = caixa("ev-part ev-orbita", { width: `${p.t.toFixed(2)}%`, left: `${(62 + (p.x % 34)).toFixed(1)}%` });
      a.append(pt);
      return a;
    });
    disco.append(...orbita);
    partes.push(disco, caixa("ev-luz ev-borda-da-luz", zona(316, 467, 548, 700)));
  }
  v.append(...partes);
  if (capa !== "horizonte") v.append(...(PARTICULAS[capa] ?? []).map(ponto));
  else v.append(...PARTICULAS["horizonte"]!.filter((p) => p.classe === "ev-espiral").map((p, i) => caixa("ev-part ev-espiral", { width: `${p.t.toFixed(2)}%`, "--giro": `${(i * 47) % 360}deg`, "animation-duration": `${p.dur.toFixed(2)}s`, "animation-delay": `${p.atraso.toFixed(2)}s` })));
  return v;
}

/** Quantas partículas em movimento a camada pode ter (para o teto). */
export const particulasDaCapa = (capa: string): number => (PARTICULAS[capa] ?? []).length;

/**
 * Pausa a vida da tela: põe `ev-parado` no nó quando a aba some, quando a tela sai de vista ou depois de 20 s sem ponteiro, e tira quando volta. Um `setTimeout` só, rearmado no máximo a cada 500 ms;
 * nada roda em repouso. Devolve quem desliga os ouvintes.
 */
export function pausarAVida(raiz: HTMLElement): () => void {
  let escondida = document.hidden, fora = false, ociosa = false, espera = 0, ultimo = 0;
  const pintar = (): void => { raiz.classList.toggle("ev-parado", escondida || fora || ociosa); };
  const armar = (): void => { window.clearTimeout(espera); espera = window.setTimeout(() => { ociosa = true; pintar(); }, OCIO_MS); };
  const gesto = (): void => {
    const agora = performance.now();
    if (!ociosa && agora - ultimo < 500) return;
    ultimo = agora; ociosa = false; pintar(); armar();
  };
  const vis = (): void => { escondida = document.hidden; pintar(); };
  for (const e of ["pointermove", "pointerdown", "wheel", "keydown"] as const) raiz.addEventListener(e, gesto, { passive: true });
  document.addEventListener("visibilitychange", vis);
  const olho = typeof IntersectionObserver === "function" ? new IntersectionObserver((es) => { fora = !(es[es.length - 1]?.isIntersecting ?? true); pintar(); }) : null;
  olho?.observe(raiz);
  armar(); pintar();
  return () => {
    window.clearTimeout(espera); olho?.disconnect(); document.removeEventListener("visibilitychange", vis);
    for (const e of ["pointermove", "pointerdown", "wheel", "keydown"] as const) raiz.removeEventListener(e, gesto);
  };
}

export interface AberturaEspecial { cancelar(): void }

/** A abertura especial: uma camada sobre o retângulo do livro, só com WAAPI, que se apaga sozinha. Corre junto do zíper e da capa; um clique a corta. */
export function efeitoDeAbertura(raiz: HTMLElement, alvo: DOMRect, capa: string): AberturaEspecial | null {
  if (!temAberturaEspecial(capa) || alvo.width <= 0) return null;
  const base = raiz.getBoundingClientRect();
  const c = caixa(`ev-abre ev-abre-${capa}`, { left: `${alvo.left - base.left}px`, top: `${alvo.top - base.top}px`, width: `${alvo.width}px`, height: `${alvo.height}px` });
  c.setAttribute("aria-hidden", "true");
  const anims: Animation[] = [];
  const W = alvo.width, H = alvo.height, D = DURACAO_DA_ABERTURA;
  const r = sorte(71);
  const novo = (classe: string, x: number, y: number, tam: number): HTMLElement => { const n = caixa(classe, { left: `${x}px`, top: `${y}px`, width: `${tam}px`, height: `${tam}px`, margin: `${-tam / 2}px 0 0 ${-tam / 2}px` }); c.append(n); return n; };
  const anima = (n: Element, quadros: Keyframe[], o: KeyframeAnimationOptions): void => { anims.push(n.animate(quadros, { fill: "both", easing: "ease-out", ...o })); };
  if (capa === "grimorio") {
    for (let i = 0; i < 2; i++) anima(novo("ev-anel-magico", W / 2, H / 2, Math.min(W, H) * 0.72), [{ transform: "scale(.25) rotate(0deg)", opacity: 0 }, { opacity: 0.9, offset: 0.25 }, { transform: `scale(${1.05 + i * 0.2}) rotate(${i === 0 ? 80 : -80}deg)`, opacity: 0 }], { duration: D - i * 120, delay: i * 120 });
    for (let i = 0; i < 16; i++) { const y = H * (0.08 + (i / 16) * 0.86); anima(novo("ev-fagulha-abre", W / 2, y, 3 + r() * 4), [{ transform: "translate(0,0) scale(.4)", opacity: 0 }, { opacity: 1, offset: 0.2 }, { transform: `translate(${(r() - 0.5) * W * 0.5}px, ${-(30 + r() * 80)}px) scale(1)`, opacity: 0 }], { duration: 560 + r() * 240, delay: r() * 120 }); }
  } else if (capa === "aurora") {
    for (let i = 0; i < 2; i++) { const n = caixa(`ev-varredura ev-varredura-${i}`); c.append(n); anima(n, [{ transform: `translateX(${-60 - i * 20}%) skewX(-14deg)`, opacity: 0 }, { opacity: 0.9, offset: 0.3 }, { transform: "translateX(140%) skewX(-14deg)", opacity: 0 }], { duration: D - i * 140, delay: i * 140, easing: "cubic-bezier(.4,0,.3,1)" }); }
  } else if (capa === "relicario") {
    for (let i = 0; i < 22; i++) { const a = (i / 22) * Math.PI * 2 + r(), d = 40 + r() * Math.min(W, H) * 0.36; anima(novo("ev-ouro-abre", W / 2, H / 2, 3 + r() * 6), [{ transform: "translate(0,0) scale(.3)", opacity: 0 }, { opacity: 1, offset: 0.18 }, { transform: `translate(${Math.cos(a) * d}px, ${Math.sin(a) * d * 0.8 + 18}px) scale(1)`, opacity: 0 }], { duration: 620 + r() * 260, delay: r() * 60 }); }
  } else { // horizonte: puxa a luz para o centro e a devolve
    for (let i = 0; i < 18; i++) { const a = (i / 18) * Math.PI * 2, d = Math.min(W, H) * (0.34 + r() * 0.14); anima(novo("ev-luz-puxada", W / 2, H / 2, 3 + r() * 4), [{ transform: `translate(${Math.cos(a) * d}px, ${Math.sin(a) * d * 0.55}px) rotate(0deg)`, opacity: 0 }, { opacity: 1, offset: 0.2 }, { transform: "translate(0,0)", opacity: 1, offset: 0.52, easing: "cubic-bezier(.5,0,1,.6)" }, { transform: `translate(${Math.cos(a + 0.8) * d * 1.15}px, ${Math.sin(a + 0.8) * d * 0.65}px)`, opacity: 0 }], { duration: D, easing: "ease-in" }); }
    anima(novo("ev-anel-de-luz", W / 2, H / 2, Math.min(W, H) * 0.7), [{ transform: "scale(1.3, .62)", opacity: 0 }, { transform: "scale(.16, .08)", opacity: 0.95, offset: 0.5 }, { transform: "scale(1.45, .7)", opacity: 0 }], { duration: D, easing: "cubic-bezier(.6,0,.4,1)" });
  }
  raiz.append(c);
  let vivo = true, fim = 0;
  const cancelar = (): void => { if (!vivo) return; vivo = false; window.clearTimeout(fim); for (const a of anims) a.cancel(); c.remove(); };
  fim = window.setTimeout(cancelar, D + 40);
  return { cancelar };
}

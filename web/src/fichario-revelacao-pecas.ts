// Spec 054, fatia 3: as peças de DOM e as animações do que é da casca na revelação de carta nova: o verso estático que fica no bolso quando a revelação fecha no meio, o voo da carta virada até o bolso (com o "tuc" ao
// assentar), o "+1" da repetida e o assento em lote do "Virar todas". A virada, a música e o efeito por raridade são da revelação de sempre (spec 042, 14), numa página hospedada (`fichario-revelacao-overlay.ts`).
// Tudo é transform/opacity (WAAPI), sem laço e sem filtro; os tempos vêm de `TEMPOS_DA_REVELACAO` (um lugar só). Leve e movimento reduzido: só um cruzamento curto, sem voo.

import { el } from "./dom";
import { icone } from "./icones";
import { temposDaCarta, TEMPOS_DA_REVELACAO, type Raridade } from "./fichario-revelacao-modelo";

/** Um retângulo em px, relativo à camada da revelação. */
export interface Retangulo { readonly x: number; readonly y: number; readonly w: number; readonly h: number }

/** O verso da carta nova que espera no bolso (a revelação fechou no meio): um botão que a reabre. O verso não mostra a cor da raridade (spoiler). */
export function versoDaNova(id: string, raridade: Raridade): HTMLButtonElement {
  const verso = el("span", "fich-face fich-verso", undefined, [el("span", "fich-verso-marca", undefined, [icone("insignias")])]);
  const b = el("button", "fich-carta fich-rev", undefined, [verso]);
  b.type = "button";
  b.dataset["rev"] = id;
  b.dataset["slot"] = id;
  b.dataset["foco"] = `slot-${id}`;
  b.dataset["raridade"] = raridade;
  b.setAttribute("aria-label", "Insígnia nova, virar");
  return b;
}

/** Uma execução em curso: `fim` resolve quando tudo acabou (ou foi pulado); `pular` leva tudo ao estado final na hora. */
export interface Execucao { readonly fim: Promise<void>; pular(): void }

function executar(anims: readonly Animation[], aoFim?: () => void): Execucao {
  let acabou = false;
  const fim = Promise.allSettled(anims.map((a) => a.finished)).then(() => { if (!acabou) { acabou = true; aoFim?.(); } });
  return { fim, pular() { for (const a of anims) { try { a.finish(); } catch { /* já acabou */ } } } };
}

/** Easing com leve overshoot: a carta passa um pouco do bolso e assenta (o "tuc" suave). */
const ASSENTO = "cubic-bezier(.2, .9, .28, 1.22)";

/** A carta de voo: a face da carta (já com a imagem parada) no tamanho de onde ela sai; fica na camada, por cima da revelação. Não é interativa. */
export function cartaDeVoo(face: HTMLElement, de: Retangulo, raridade: Raridade): HTMLElement {
  const b = el("div", "fich-carta fich-voo", undefined, [face]);
  b.dataset["raridade"] = raridade;
  b.setAttribute("aria-hidden", "true");
  Object.assign(b.style, { left: `${de.x.toFixed(1)}px`, top: `${de.y.toFixed(1)}px`, width: `${de.w.toFixed(1)}px`, height: `${de.h.toFixed(1)}px` });
  return b;
}

/**
 * A carta virada vai do centro ao bolso: encolhe e anda até `para` e assenta com um leve "tuc" (a carta nasce no tamanho de saída e só encolhe, para ficar nítida). Repetida: o voo é mais curto e, no fim, a carta se funde
 * no bolso que já existe com um "+1" que sobe e some (`mais`, na camada). Leve e movimento reduzido: sem voo, a carta só some em cruzamento (o bolso aparece no lugar).
 */
export function voarParaOBolso(voo: HTMLElement, de: Retangulo, para: Retangulo, repetida: boolean, leve: boolean, camada: HTMLElement): Execucao {
  const t = temposDaCarta(repetida);
  const anims: Animation[] = [];
  const limpar: HTMLElement[] = [voo];
  if (leve) {
    anims.push(voo.animate([{ opacity: 1 }, { opacity: 0 }], { duration: TEMPOS_DA_REVELACAO.fade, easing: "ease-in-out", fill: "forwards" }));
    return executar(anims, () => { for (const n of limpar) n.remove(); });
  }
  voo.style.transformOrigin = "0 0";
  const fim = `translate(${(para.x - de.x).toFixed(1)}px, ${(para.y - de.y).toFixed(1)}px) scale(${(para.w / Math.max(1, de.w)).toFixed(4)})`;
  anims.push(voo.animate([{ transform: "none" }, { transform: fim }], { duration: t.voo, easing: ASSENTO, fill: "forwards" }));
  if (repetida) {
    const mais = el("span", "fich-rev-mais", "+1");
    mais.setAttribute("aria-hidden", "true");
    mais.style.left = `${(para.x + para.w / 2).toFixed(1)}px`;
    mais.style.top = `${(para.y + para.h * 0.4).toFixed(1)}px`;
    camada.append(mais);
    limpar.push(mais);
    const inicio = t.voo + t.pausa;
    anims.push(voo.animate([{ opacity: 1 }, { opacity: 0 }], { duration: t.fusao, delay: inicio, easing: "ease-in", fill: "forwards" }));
    anims.push(mais.animate([
      { opacity: 0, transform: "translate(-50%, 30%)" },
      { opacity: 1, transform: "translate(-50%, -25%)", offset: 0.3 },
      { opacity: 1, transform: "translate(-50%, -60%)", offset: 0.7 },
      { opacity: 0, transform: "translate(-50%, -90%)" },
    ], { duration: t.mais, delay: inicio, easing: "ease-out", fill: "both" }));
  }
  return executar(anims, () => { for (const n of limpar) n.remove(); });
}

/** "Virar todas": as cartas da folha à vista assentam uma depois da outra, rápido (a página da revelação já mostrou todas viradas). As de outras folhas só aparecem. */
export function animarLote(nos: readonly HTMLElement[], leve: boolean): Execucao {
  const t = TEMPOS_DA_REVELACAO;
  const anims = nos.map((n, k) => n.animate(leve
    ? [{ opacity: 0 }, { opacity: 1 }]
    : [{ transform: "scale(.9)", opacity: 0 }, { transform: "none", opacity: 1 }],
  { duration: leve ? t.fade : t.lote, delay: k * t.lotePasso, easing: "ease-out", fill: "backwards" }));
  return executar(anims);
}

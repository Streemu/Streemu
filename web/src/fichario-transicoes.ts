// As transições dos menus do fichário (o painel da carta em ênfase, o leque de molduras, os botões): entrada e saída com as MESMAS curvas do resto do fichário, num módulo só, para a tela chamar com um gancho pequeno.
// Tudo por WAAPI com `fill: backwards` (nada fica preso no DOM) e só transform, opacity e clip-path (nada refaz layout). Modo leve ou movimento reduzido: sem movimento, no máximo um fade curto (ou nada).

export const ASSENTA = "cubic-bezier(.22, .8, .25, 1)"; // entra e assenta
export const SAI = "cubic-bezier(.4, 0, .7, .2)"; // rápido no começo, some sem arrastar
export const MOLA = "cubic-bezier(.34, 1.56, .64, 1)"; // passa um pouco do ponto e assenta

/** Quem decide se há movimento: o modo leve da pessoa ou o "reduzir movimento" do Windows. */
export type Leve = () => boolean;
export const reduzido = (): boolean => typeof matchMedia === "function" && matchMedia("(prefers-reduced-motion: reduce)").matches;

/** O que o painel era antes de se refazer: o retângulo (para o FLIP) e uma cópia do leque que ia sair (para a saída). */
export interface AntesDoPainel { readonly caixa: DOMRect; readonly leque: HTMLElement | null; readonly lequeTopo: number }

/** Mede o painel ANTES de ele se refazer (um gancho de duas linhas na tela). */
export function medirPainel(painel: HTMLElement): AntesDoPainel {
  const leque = painel.querySelector<HTMLElement>(".enf-leque:not(.enf-leque-fantasma)");
  return { caixa: painel.getBoundingClientRect(), leque: leque === null ? null : (leque.cloneNode(true) as HTMLElement), lequeTopo: leque === null ? 0 : leque.offsetTop };
}

/**
 * DEPOIS de o painel se refazer: o FLIP. Se a caixa mudou de lugar ou de altura, o painel parte do retângulo antigo e assenta no novo (translateY e, ao crescer, um recorte que se abre; nunca esticando o texto).
 * O leque que entrou abre em LEQUE (cada opção parte girada em torno de um ponto abaixo e se abre, com mola); o que saiu fica como um fantasma que some em 120 ms. Com `ativo` falso (carta ainda não revelada) não anima.
 */
export function painelRefeito(painel: HTMLElement, antes: AntesDoPainel, leve: Leve): void {
  if (leve() || reduzido()) return;
  const depois = painel.getBoundingClientRect();
  const dy = antes.caixa.top - depois.top;
  const cresceu = depois.height - antes.caixa.height;
  if (Math.abs(dy) > 0.5 || Math.abs(cresceu) > 0.5) {
    const de: Keyframe = { transform: `translateY(${dy.toFixed(1)}px)` }, ate: Keyframe = { transform: "none" };
    if (cresceu > 0.5) { de["clipPath"] = `inset(-40px -40px ${(cresceu - 40).toFixed(1)}px -40px round 14px)`; ate["clipPath"] = "inset(-40px -40px -40px -40px round 14px)"; } // só ao crescer; a folga negativa deixa a sombra do painel inteira
    painel.animate([de, ate], { duration: 240, easing: ASSENTA, fill: "backwards" });
  }
  const leque = painel.querySelector<HTMLElement>(".enf-leque:not(.enf-leque-fantasma)");
  if (leque !== null && antes.leque === null) {
    const filhos = [...leque.children] as HTMLElement[];
    const meio = (filhos.length - 1) / 2;
    filhos.forEach((f, i) => {
      const a = Math.max(-8, Math.min(8, i - meio)) * 6; // graus: as opções partem abertas em leque e se juntam
      f.animate([
        { opacity: 0, transform: `translateY(10px) rotate(${a}deg) scale(.88)`, transformOrigin: "50% 160%" },
        { opacity: 1, transform: "none", transformOrigin: "50% 160%" },
      ], { duration: 300, delay: 40 + Math.min(i, 8) * 28, easing: MOLA, fill: "backwards" });
    });
  } else if (leque === null && antes.leque !== null) {
    const fantasma = antes.leque;
    fantasma.setAttribute("aria-hidden", "true"); fantasma.inert = true; fantasma.classList.add("enf-leque-fantasma");
    for (const f of [fantasma, ...fantasma.querySelectorAll<HTMLElement>("*")]) for (const a of ["data-foco", "aria-checked", "role", "id", "title", "aria-label"]) f.removeAttribute(a); // o fantasma é só imagem: nada que as buscas, o foco ou o leitor de tela achem
    fantasma.style.cssText = `position:absolute;left:12px;right:12px;top:${antes.lequeTopo}px;pointer-events:none`;
    painel.append(fantasma);
    const a = fantasma.animate([{ opacity: 1, transform: "none" }, { opacity: 0, transform: "translateY(-6px) scale(.97)" }], { duration: 120, easing: SAI, fill: "forwards" });
    const tirar = (): void => fantasma.remove();
    a.addEventListener("finish", tirar); a.addEventListener("cancel", tirar);
  }
}

// As dicas animadas da primeira vez do fichário (sem texto, só a da roda traz "Role para ampliar" com as setas de rolar): uma mãozinha (cursor no mouse, dedo no toque) faz o gesto uma vez, deixa um rastro e some; some também assim que a pessoa faz o gesto.
// Uma dica por vez, depois de uma espera curta (nada pula na cara), cada uma UMA vez só (a lista das vistas fica neste PC, `streemu.dicasFichario`). No modo leve e com "reduzir movimento": a mesma marca parada com um fade curto.
// Pesa nada: só WAAPI em transform e opacity de uns poucos nós, nenhum rAF, nenhuma variável CSS escrita; o que sobra no DOM some quando a dica acaba. As contas (ordem, vistas, mouse ou toque) vêm de `fichario-gestos-modelo`.

import { com, el } from "./dom";
import {
  dicasPendentes, DURACAO_DA_DICA, DURACAO_DA_DICA_LEVE, ESPERA_DA_DICA, gravarVistas, INTERVALO_ENTRE_DICAS, lerVistas, PAUSA_APOS_USO, varianteDoPonteiro,
  type CenaDeDica, type DicaId, type Variante,
} from "./fichario-gestos-modelo";

/** O que a dica faz e onde (px relativos ao elemento que a hospeda). */
export type AlvoDeDica =
  | { readonly tipo: "arrastar"; readonly de: Ponto; readonly para: Ponto }
  | { readonly tipo: "roda" | "clique" | "pulso" | "pinca"; readonly de: Ponto };
export interface Ponto { readonly x: number; readonly y: number }

export interface OpcoesDeDicas {
  /** O modo leve (a escolha da pessoa) ou o movimento reduzido: só a marca parada com fade. */
  leve(): boolean;
  /** A tela está quieta (sem abertura, fechamento nem gesto em curso)? Senão a dica espera um pouco mais. */
  pronto(): boolean;
  /** Onde e como a dica faz o gesto agora; nulo = a dica não se aplica (o alvo não está na tela). */
  alvo(id: DicaId, variante: Variante): AlvoDeDica | null;
  /** O armazém das vistas (ausente = nenhuma lembrada: a dica só reaparece, nunca quebra). */
  armazem?: Pick<Storage, "getItem" | "setItem"> | null;
}

export interface Dicas {
  /** Em que cena a tela está (nulo = nenhuma). Trocar de cena corta a dica em curso e reinicia a fila da nova. */
  cena(c: CenaDeDica | null): void;
  /** A pessoa fez o gesto: a dica some (se é a que está na tela), nunca mais aparece e a próxima vem. */
  fez(id: DicaId): void;
  /** A tela acabou uma transição (abertura, fechamento, entrada...): se a dica estava esperando a tela ficar quieta, volta a tentar. Sem timer em laço: quem espera só acorda por evento. */
  quieto(): void;
  /** O último tipo de ponteiro que a pessoa usou ("mouse", "touch", "pen"): decide a variante. */
  ponteiro(tipo: string): void;
  /** Alguma dica na tela agora? (a prova de navegador usa) */
  readonly visivel: boolean;
  desmontar(): void;
}

const SVG_NS = "http://www.w3.org/2000/svg";
function svg(caixa: number, partes: readonly [string, Record<string, string>][]): SVGElement {
  const s = document.createElementNS(SVG_NS, "svg");
  s.setAttribute("viewBox", `0 0 ${caixa} ${caixa}`); s.setAttribute("aria-hidden", "true");
  for (const [tag, attrs] of partes) { const p = document.createElementNS(SVG_NS, tag); for (const [k, v] of Object.entries(attrs)) p.setAttribute(k, v); s.append(p); }
  return s;
}
/** A seta do mouse (arrastar, clicar), a mão do toque (um dedo: círculo com anel) e o mouse com a roda. */
const cursorDoMouse = (): SVGElement => svg(24, [["path", { d: "M6 3 L6 19.5 L10.4 15.6 L13.4 21.5 L16 20.2 L13 14.4 L18.8 14.2 Z", fill: "currentColor", stroke: "var(--barra-fundo, #1b1530)", "stroke-width": "1.4", "stroke-linejoin": "round" }]]);
const dedo = (): SVGElement => svg(24, [["circle", { cx: "12", cy: "12", r: "9.4", fill: "currentColor", opacity: ".28" }], ["circle", { cx: "12", cy: "12", r: "5.2", fill: "currentColor", opacity: ".9" }]]);
/** As setas para cima e para baixo da rolagem: o gesto é ROLAR a roda, não clicar nela. */
const setasDeRolar = (): SVGElement => svg(24, [
  ["path", { d: "M6 9.5 L12 3.5 L18 9.5", stroke: "currentColor", "stroke-width": "2.4", "stroke-linecap": "round", "stroke-linejoin": "round", fill: "none" }],
  ["path", { d: "M6 14.5 L12 20.5 L18 14.5", stroke: "currentColor", "stroke-width": "2.4", "stroke-linecap": "round", "stroke-linejoin": "round", fill: "none" }],
]);
const mouseComRoda = (): SVGElement => svg(24, [
  ["rect", { x: "6.5", y: "2.5", width: "11", height: "19", rx: "5.5", fill: "var(--barra-fundo, #1b1530)", stroke: "currentColor", "stroke-width": "1.6" }],
  ["path", { d: "M12 6.5 V10", class: "roda-bolinha", stroke: "var(--accent, #b79cff)", "stroke-width": "2.6", "stroke-linecap": "round", fill: "none" }],
]);

export function criarDicas(host: HTMLElement, o: OpcoesDeDicas): Dicas {
  const armazem = o.armazem !== undefined ? o.armazem : (() => { try { return typeof localStorage === "undefined" ? null : localStorage; } catch { return null; } })();
  const vistas = lerVistas(armazem);
  const grosso = (): boolean => typeof matchMedia === "function" && matchMedia("(pointer: coarse)").matches;
  let ultimo: string | null = null;
  const variante = (): Variante => varianteDoPonteiro(ultimo, grosso());

  let cenaAtual: CenaDeDica | null = null;
  let fila: DicaId[] = [];
  let espera = 0;
  /** A dica da vez achou a tela ocupada: fica parada até um evento (`retomar`) em vez de consultar de tempos em tempos. */
  let aguardando = false;
  let atual: { readonly id: string; readonly raiz: HTMLElement; anims: Animation[]; fim: number } | null = null;

  function lembrar(id: DicaId): void {
    if (vistas.has(id)) return;
    vistas.add(id);
    gravarVistas(armazem, vistas);
  }

  function limpar(): void {
    const a = atual;
    if (a === null) return;
    atual = null;
    window.clearTimeout(a.fim);
    for (const x of a.anims) { try { x.cancel(); } catch { /* já acabou */ } }
    a.raiz.remove();
  }

  function agendar(ms: number): void {
    window.clearTimeout(espera);
    if (fila.length === 0 || cenaAtual === null) return;
    espera = window.setTimeout(mostrar, ms);
  }

  /** Some com um fade curto e passa a vez para a próxima da fila. */
  function esconder(rapido: boolean): void {
    const a = atual;
    if (a === null) return;
    window.clearTimeout(a.fim);
    atual = null;
    const f = a.raiz.animate([{ opacity: Number(getComputedStyle(a.raiz).opacity) || 1 }, { opacity: 0 }], { duration: rapido ? 120 : 220, easing: "ease-out", fill: "forwards" });
    const fora = (): void => { for (const x of a.anims) { try { x.cancel(); } catch { /* já acabou */ } } a.raiz.remove(); };
    f.onfinish = fora; f.oncancel = fora;
    agendar(INTERVALO_ENTRE_DICAS);
  }

  /** Um evento que pode ter deixado a tela quieta (soltou o dedo, voltou à aba, o fichário entrou na tela, a tela avisou): tenta uma vez, logo, só se havia dica esperando. */
  function retomar(): void {
    if (!aguardando) return;
    aguardando = false;
    agendar(120);
  }
  /**
   * A pessoa mexeu no que a dica ensinava (ou em qualquer coisa): a dica na tela some na hora e já está contada como vista; a próxima da fila só vem depois de uma pausa sem mexer
   * (`PAUSA_APOS_USO`): quem está usando a tela não precisa de mão nenhuma na cara. O mouse só conta depois de andar um tanto: um tremor ou o ponteiro parado onde a dica nasceu não a derruba.
   */
  let origemDoMouse: { x: number; y: number } | null = null;
  /** Quando a pessoa mexeu em algo pela última vez: a próxima dica só vem depois de uma pausa (`PAUSA_APOS_USO`), nunca no meio do movimento. */
  let ultimoUso = -Infinity;
  const aoInteragir = (e: Event): void => {
    ultimoUso = performance.now();
    if (atual === null) { origemDoMouse = null; return; }
    if (e.type === "pointermove") {
      const p = e as PointerEvent;
      if (origemDoMouse === null) { origemDoMouse = { x: p.clientX, y: p.clientY }; return; }
      if (Math.hypot(p.clientX - origemDoMouse.x, p.clientY - origemDoMouse.y) < 14) return;
    }
    origemDoMouse = null;
    esconder(true);
  };
  const eventosDeUso = ["pointermove", "pointerdown", "wheel", "keydown"] as const;
  for (const n of eventosDeUso) window.addEventListener(n, aoInteragir, { capture: true, passive: true });
  const aoVoltarAAba = (): void => { if (!document.hidden) retomar(); };
  const eventosDeFim = ["pointerup", "pointercancel", "keyup"] as const; // a tecla solta também: o Esc fecha a camada que estava por cima
  for (const n of eventosDeFim) window.addEventListener(n, retomar, true);
  document.addEventListener("visibilitychange", aoVoltarAAba);
  const vigia = typeof IntersectionObserver === "function" ? new IntersectionObserver((es) => { if (es.some((x) => x.isIntersecting)) retomar(); }) : null;
  vigia?.observe(host);

  function mostrar(): void {
    if (cenaAtual === null || fila.length === 0 || atual !== null) return;
    if (!o.pronto()) { aguardando = true; return; }
    const faltaDePausa = PAUSA_APOS_USO - (performance.now() - ultimoUso);
    if (faltaDePausa > 0) { agendar(faltaDePausa + 30); return; } // a pessoa acabou de mexer: espera ela parar (só enquanto ela mexe; parou, a dica vem)
    aguardando = false;
    const id = fila[0]!;
    const v = variante();
    const alvo = o.alvo(id, v);
    if (alvo === null) { fila.shift(); agendar(0); return; } // não se aplica agora (sem o alvo na tela): vem a próxima, e esta volta na próxima vez
    fila.shift();
    lembrar(id);
    const leve = o.leve();
    const raiz = com(el("div", `fich-dica fich-dica-${alvo.tipo}${v === "toque" ? " toque" : ""}`), { "aria-hidden": "true" });
    raiz.dataset["dica"] = id;
    raiz.style.transform = `translate(${alvo.de.x.toFixed(1)}px, ${alvo.de.y.toFixed(1)}px)`;
    const mao = el("span", "fich-dica-mao", undefined, [alvo.tipo === "roda" && v === "mouse" ? mouseComRoda() : v === "toque" ? dedo() : cursorDoMouse()]);
    const filhos: HTMLElement[] = [];
    const anims: Animation[] = [];
    const dur = leve ? DURACAO_DA_DICA_LEVE : DURACAO_DA_DICA;
    const aneis = (): HTMLElement => el("span", "fich-dica-anel");
    if (alvo.tipo === "arrastar") {
      const dx = alvo.para.x - alvo.de.x, dy = alvo.para.y - alvo.de.y;
      const comp = Math.hypot(dx, dy), ang = Math.atan2(dy, dx) * 180 / Math.PI;
      const rastro = el("span", "fich-dica-rastro");
      rastro.style.width = `${comp.toFixed(1)}px`;
      const base = `rotate(${ang.toFixed(2)}deg)`;
      filhos.push(rastro, mao);
      if (leve) {
        rastro.style.transform = `${base} scaleX(1)`; rastro.style.opacity = ".7";
        mao.style.transform = `translate(${dx.toFixed(1)}px, ${dy.toFixed(1)}px)`;
      } else {
        const volta = 2; // o gesto se repete uma vez: aprende-se vendo duas
        const um = dur / volta;
        anims.push(
          rastro.animate([
            { transform: `${base} scaleX(0)`, opacity: 0, offset: 0 },
            { transform: `${base} scaleX(0)`, opacity: 0.8, offset: 0.14, easing: "cubic-bezier(.45, 0, .25, 1)" },
            { transform: `${base} scaleX(1)`, opacity: 0.8, offset: 0.68 },
            { transform: `${base} scaleX(1)`, opacity: 0, offset: 1 },
          ], { duration: um, iterations: volta, fill: "both" }),
          mao.animate([
            { transform: "translate(0px, 0px) scale(1)", opacity: 0, offset: 0 },
            { transform: "translate(0px, 0px) scale(.88)", opacity: 1, offset: 0.14, easing: "cubic-bezier(.45, 0, .25, 1)" },
            { transform: `translate(${dx.toFixed(1)}px, ${dy.toFixed(1)}px) scale(.88)`, opacity: 1, offset: 0.68 },
            { transform: `translate(${dx.toFixed(1)}px, ${dy.toFixed(1)}px) scale(1)`, opacity: 0, offset: 1 },
          ], { duration: um, iterations: volta, fill: "both" }),
        );
      }
    } else if (alvo.tipo === "pinca") {
      const a = el("span", "fich-dica-mao"), b = el("span", "fich-dica-mao");
      a.append(dedo()); b.append(dedo());
      filhos.push(a, b);
      if (leve) { a.style.transform = "translate(-26px, -26px)"; b.style.transform = "translate(26px, 26px)"; }
      else {
        const volta = 2, um = dur / volta;
        for (const [no, s] of [[a, -1], [b, 1]] as const) {
          anims.push(no.animate([
            { transform: `translate(${s * 8}px, ${s * 8}px) scale(.9)`, opacity: 0, offset: 0 },
            { transform: `translate(${s * 8}px, ${s * 8}px) scale(.9)`, opacity: 1, offset: 0.16, easing: "cubic-bezier(.4, 0, .2, 1)" },
            { transform: `translate(${s * 34}px, ${s * 34}px) scale(.9)`, opacity: 1, offset: 0.7 },
            { transform: `translate(${s * 34}px, ${s * 34}px) scale(1)`, opacity: 0, offset: 1 },
          ], { duration: um, iterations: volta, fill: "both" }));
        }
      }
    } else {
      // clique, pulso (um anel que se abre sobre o botão) e roda (o mouse que rola, com o anel do zoom): o gesto é no próprio lugar
      const anel = aneis();
      filhos.push(anel, ...(alvo.tipo === "pulso" ? [] : [mao]));
      if (alvo.tipo === "roda" && v === "mouse") {
        // o mouse da roda ganha as setas de rolar e o texto curto: o gesto é rolar, não clicar
        const rotulo = el("span", "fich-dica-rotulo", undefined, [setasDeRolar(), el("span", "fich-dica-rotulo-texto", "Role para ampliar")]);
        filhos.push(rotulo);
        const bolinha = mao.querySelector(".roda-bolinha");
        if (!leve && bolinha !== null) anims.push(bolinha.animate([{ transform: "translateY(-1.4px)" }, { transform: "translateY(2.6px)" }, { transform: "translateY(-1.4px)" }], { duration: 520, iterations: Infinity, easing: "ease-in-out" }));
        if (!leve) anims.push(rotulo.animate([{ opacity: 0, transform: "translateX(-4px)" }, { opacity: 1, transform: "none" }], { duration: 220, fill: "both", easing: "ease-out" }));
      }
      if (leve) { anel.style.opacity = ".6"; anel.style.transform = "scale(1)"; }
      else {
        const volta = alvo.tipo === "pulso" ? 3 : 2, um = dur / volta;
        anims.push(anel.animate([
          { transform: "scale(.35)", opacity: 0, offset: 0 },
          { transform: "scale(.5)", opacity: 0.85, offset: 0.2, easing: "cubic-bezier(.2, .7, .3, 1)" },
          { transform: "scale(1.5)", opacity: 0, offset: 0.85 },
          { transform: "scale(1.5)", opacity: 0, offset: 1 },
        ], { duration: um, iterations: volta, fill: "both" }));
        if (alvo.tipo !== "pulso") {
          anims.push(mao.animate(alvo.tipo === "roda"
            ? [{ transform: "translateY(4px)", opacity: 0, offset: 0 }, { transform: "translateY(0px)", opacity: 1, offset: 0.2 }, { transform: "translateY(-5px)", opacity: 1, offset: 0.6, easing: "ease-in-out" }, { transform: "translateY(-5px)", opacity: 0, offset: 1 }]
            : [{ transform: "translate(0px, 0px) scale(1)", opacity: 0, offset: 0 }, { transform: "translate(0px, 0px) scale(1)", opacity: 1, offset: 0.16 }, { transform: "translate(0px, 0px) scale(.84)", opacity: 1, offset: 0.34, easing: "ease-out" }, { transform: "translate(0px, 0px) scale(1)", opacity: 1, offset: 0.52 }, { transform: "translate(0px, 0px) scale(1)", opacity: 0, offset: 1 }],
          { duration: um, iterations: volta, fill: "both" }));
        }
      }
    }
    raiz.append(...filhos);
    if (leve) for (const m of raiz.querySelectorAll<HTMLElement>(".fich-dica-mao")) m.style.opacity = "1"; // parada: a mão já está onde o gesto termina
    host.append(raiz);
    if (leve) anims.push(raiz.animate([{ opacity: 0 }, { opacity: 1, offset: 0.2 }, { opacity: 1, offset: 0.8 }, { opacity: 0 }], { duration: dur, fill: "both" }));
    else anims.push(raiz.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 160, fill: "both" })); // a mão entra com um fade; o resto é de cada peça
    atual = { id, raiz, anims, fim: window.setTimeout(() => { if (atual?.raiz === raiz) esconder(false); }, dur + 40) };
  }

  return {
    cena(c) {
      if (c === cenaAtual) { retomar(); return; } // o redesenho da mesma cena também é sinal de que algo assentou
      cenaAtual = c;
      for (const id of lerVistas(armazem)) vistas.add(id); // outra tela do fichário pode ter mostrado alguma desde então
      aguardando = false;
      window.clearTimeout(espera);
      limpar();
      fila = c === null ? [] : dicasPendentes(c, vistas, variante());
      if (c !== null) agendar(ESPERA_DA_DICA[c]);
    },
    fez(id) {
      const jaVista = vistas.has(id);
      lembrar(id);
      fila = fila.filter((x) => x !== id);
      if (atual?.id === id) esconder(true);
      else if (!jaVista && fila.length === 0) window.clearTimeout(espera);
    },
    quieto() { retomar(); },
    ponteiro(tipo) { ultimo = tipo; },
    get visivel() { return atual !== null; },
    desmontar() {
      window.clearTimeout(espera); aguardando = false; limpar(); cenaAtual = null; fila = [];
      for (const n of eventosDeFim) window.removeEventListener(n, retomar, true);
      for (const n of eventosDeUso) window.removeEventListener(n, aoInteragir, true);
      document.removeEventListener("visibilitychange", aoVoltarAAba);
      vigia?.disconnect();
    },
  };
}

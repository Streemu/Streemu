/**
 * A arte da capa do fichário (direção D1): na frente um medalhão de couro escuro, afundado, com costura circular e a
 * patinha da Mumu gravada, mais duas cantoneiras na borda que abre; no verso só um selo pequeno da patinha. A mesma
 * arte aparece no objeto fechado, na capa plana que voa, na capa de couro que gira e no couro de fora do aberto, para a
 * troca entre eles seguir invisível. O material é uma classe (`couro` hoje; latão e tecido entram como outra classe no
 * lugar, só com o que muda no CSS). O nome do fichário mora no `title`/aria de quem monta, nunca como texto na capa.
 */
import { el } from "./dom";

/** A patinha da Mumu (uma almofada e quatro dedos) para gravar na capa e na etiqueta da lombada; a cor e o relevo vêm do CSS. */
export function patinha(): SVGSVGElement {
  const ns = "http://www.w3.org/2000/svg", svg = document.createElementNS(ns, "svg");
  svg.setAttribute("viewBox", "0 0 40 40"); svg.setAttribute("aria-hidden", "true");
  const forma = (tag: string, attrs: Record<string, string>) => { const n = document.createElementNS(ns, tag); for (const [k, v] of Object.entries(attrs)) n.setAttribute(k, v); svg.append(n); };
  forma("ellipse", { cx: "20", cy: "27", rx: "9", ry: "7.5" });
  for (const [cx, cy] of [[9, 16], [16, 10], [24, 10], [31, 16]] as const) forma("circle", { cx: String(cx), cy: String(cy), r: "4" });
  return svg;
}

/** A frente: o medalhão no meio e as duas cantoneiras na borda que abre (a da direita, longe da lombada). `cantoneiras: false` só onde não se sabe qual borda abre. */
export function arteDaFrente(material = "couro", cantoneiras = true): HTMLElement {
  const filhos: Node[] = [];
  if (cantoneiras) filhos.push(el("i", `fich-cant a ${material}`), el("i", `fich-cant b ${material}`));
  filhos.push(el("span", `fich-medalhao ${material}`, undefined, [el("i", "fich-costura-redonda"), patinha()]));
  return el("div", "fich-arte frente", undefined, filhos);
}

/** O verso: couro liso e um selo pequeno da patinha em baixo-relevo no rodapé, como o selo de fábrica. */
export function arteDoVerso(material = "couro"): HTMLElement {
  return el("div", "fich-arte verso", undefined, [el("span", `fich-selo-fabrica ${material}`, undefined, [patinha()])]);
}

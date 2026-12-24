// Os pingentes do puxador do zíper (spec 057, seção 5): doze enfeites vetoriais próprios, desenhados numa caixa de 64 x 64 centrada em zero. O zíper os pendura por um elinho; o Ateliê usa `desenhoDoPingente`.
// Só formas e cores fixas (nada vem de fora); os degradês têm id próprio por desenho.

const NS = "http://www.w3.org/2000/svg";
const CONTORNO = "#1A0320";

export const PINGENTES = ["metal", "patinha", "pipoca", "estrela", "coracao", "cogumelo", "lanterna", "guizo", "vitral", "controle", "lua", "cristal"] as const;
export type Pingente = (typeof PINGENTES)[number];
export const pingenteConhecido = (v: unknown): v is Pingente => typeof v === "string" && (PINGENTES as readonly string[]).includes(v);

let serie = 0;

function no(tag: string, attrs: Record<string, string | number>, filhos: readonly SVGElement[] = []): SVGElement {
  const n = document.createElementNS(NS, tag);
  for (const [k, v] of Object.entries(attrs)) n.setAttribute(k, String(v));
  n.append(...filhos);
  return n;
}

/** Um degradê vertical (ou inclinado) com id próprio; devolve o `url(#…)`. */
function grad(g: SVGElement, cores: readonly string[], x2 = 0.3, y2 = 1): string {
  const id = `ev-pg${++serie}`;
  g.append(no("defs", {}, [no("linearGradient", { id, x1: 0, y1: 0, x2, y2 }, cores.map((c, i) => no("stop", { offset: i / Math.max(1, cores.length - 1), "stop-color": c })))]));
  return `url(#${id})`;
}
const forma = (tag: string, attrs: Record<string, string | number>): SVGElement => no(tag, { stroke: CONTORNO, "stroke-width": 2.2, "stroke-linejoin": "round", ...attrs });
const brilho = (cx: number, cy: number, rx: number, ry: number, o = 0.55): SVGElement => no("ellipse", { cx, cy, rx, ry, fill: "#fff", opacity: o, transform: `rotate(-30 ${cx} ${cy})` });
const d = (path: string, fill: string, extra: Record<string, string | number> = {}): SVGElement => forma("path", { d: path, fill, ...extra });

const ESTRELA = "M0 -26 L7.2 -9.4 L25 -8 L11.4 3.6 L15.6 21 L0 11.6 L-15.6 21 L-11.4 3.6 L-25 -8 L-7.2 -9.4 Z";
const CORACAO = "M0 23 C-25 8 -27 -8 -18 -17 C-10 -25 -2 -20 0 -12 C2 -20 10 -25 18 -17 C27 -8 25 8 0 23 Z";

const DESENHOS: Readonly<Record<Pingente, (g: SVGElement) => void>> = {
  metal(g) {
    const m = grad(g, ["#FBF9FF", "#B9B2CF", "#6F6788"], 1, 1);
    g.append(d("M0 -27 C16 -27 24 -14 24 4 C24 18 14 26 0 26 C-14 26 -24 18 -24 4 C-24 -14 -16 -27 0 -27 Z", m), no("circle", { cx: 0, cy: 4, r: 8, fill: "#2B1438", stroke: CONTORNO, "stroke-width": 1.5 }), brilho(-10, -10, 4, 10));
  },
  patinha(g) {
    const c = grad(g, ["#F3DFF6", "#B98FD6"]);
    g.append(forma("ellipse", { cx: 0, cy: 10, rx: 17, ry: 14, fill: c }), ...[[-18, -6], [-7, -19], [7, -19], [18, -6]].map(([x, y]) => forma("ellipse", { cx: x!, cy: y!, rx: 6.6, ry: 8, fill: c })), brilho(-6, 4, 5, 3));
  },
  pipoca(g) {
    const c = grad(g, ["#FFF7E2", "#F2CF8C"]);
    g.append(
      d("M-15 0 L15 0 L11 27 L-11 27 Z", "#EFA8AE"), d("M-5 0 L-3 27 M5 0 L3 27", "none", { stroke: "#FFF5F6", "stroke-width": 4 }), d("M-15 0 L-11 27 L11 27 L15 0 Z", "none"),
      ...[[-13, -4, 10], [2, -13, 12], [14, -3, 9], [-3, 0, 9], [-12, -15, 8], [11, -16, 7]].map(([x, y, r]) => forma("circle", { cx: x!, cy: y!, r: r!, fill: c })), brilho(-2, -18, 4, 2.5),
    );
  },
  estrela(g) {
    const c = grad(g, ["#FFF0B8", "#F0B84A"]);
    g.append(d(ESTRELA, c), no("path", { d: ESTRELA, fill: "none", stroke: "#fff", "stroke-width": 1.4, opacity: 0.5, transform: "scale(.62)", "stroke-dasharray": "3 3" }), brilho(-7, -5, 3, 6));
  },
  coracao(g) {
    const c = grad(g, ["#FFC9CF", "#D9627F"]);
    g.append(d(CORACAO, c), brilho(-11, -9, 4, 7), no("path", { d: "M-7 7 L0 12 L7 7", fill: "none", stroke: "#fff", "stroke-width": 1.6, opacity: 0.55, "stroke-dasharray": "3 3" }));
  },
  cogumelo(g) {
    const chapeu = grad(g, ["#C99BE8", "#6E3A9E"]);
    g.append(d("M-8 0 C-9 12 -10 22 -12 25 C-4 29 4 29 12 25 C10 22 9 12 8 0 Z", "#F5E6D8"), d("M-27 3 C-25 -18 -13 -27 0 -27 C13 -27 25 -18 27 3 C16 9 -16 9 -27 3 Z", chapeu), ...[[-13, -9, 4.4], [3, -16, 5], [14, -5, 3.4]].map(([x, y, r]) => no("circle", { cx: x!, cy: y!, r: r!, fill: "#F7EDF8" })), brilho(-12, -17, 4, 3));
  },
  lanterna(g) {
    const vidro = grad(g, ["#FFF2B0", "#FFB54A", "#E8793A"]);
    g.append(d("M-15 -10 L15 -10 L13 17 L-13 17 Z", vidro), d("M-4 -10 L-3 17 M4 -10 L3 17", "none", { stroke: "#5A3A2C", "stroke-width": 1.6 }), d("M-18 -10 C-14 -18 -8 -20 0 -20 C8 -20 14 -18 18 -10 Z", "#6E4A8E"), d("M-15 17 L15 17 L12 25 L-12 25 Z", "#6E4A8E"), forma("circle", { cx: 0, cy: -23, r: 4.5, fill: "none" }), brilho(-8, 0, 2.6, 8, 0.6));
  },
  guizo(g) {
    const c = grad(g, ["#FFEFB4", "#D9A23C", "#8E5E1C"], 0.6, 1);
    g.append(forma("circle", { cx: 0, cy: 2, r: 22, fill: c }), forma("rect", { x: -6, y: -27, width: 12, height: 9, rx: 3, fill: c }), d("M-22 4 C-8 11 8 11 22 4", "none"), d("M-8 17 L8 17", "none", { "stroke-width": 4.5, "stroke-linecap": "round" }), forma("circle", { cx: 0, cy: 17, r: 4, fill: "#2B1438" }), brilho(-9, -7, 5, 9));
  },
  vitral(g) {
    const cores = ["#7FD6C8", "#F0B45A", "#EF8FB0", "#9A5CD8", "#7FD6C8", "#F0B45A", "#EF8FB0", "#9A5CD8"];
    const R = 25;
    const pt = (i: number, r: number): string => { const a = (Math.PI / 4) * i - Math.PI / 2; return `${(Math.cos(a) * r).toFixed(2)} ${(Math.sin(a) * r).toFixed(2)}`; };
    g.append(...cores.map((c, i) => forma("path", { d: `M0 0 L${pt(i, R)} A${R} ${R} 0 0 1 ${pt(i + 1, R)} Z`, fill: c, "stroke-width": 2 })), forma("circle", { cx: 0, cy: 0, r: 9, fill: "#D9B8F2" }), brilho(-9, -10, 4, 7, 0.6));
  },
  controle(g) {
    const c = grad(g, ["#A98AD6", "#4C2F78"]);
    g.append(d("M-13 -13 L13 -13 C24 -13 30 2 28 14 C26 24 17 23 12 15 L8 10 L-8 10 L-12 15 C-17 23 -26 24 -28 14 C-30 2 -24 -13 -13 -13 Z", c), no("path", { d: "M-15 -5 V5 M-20 0 H-10", stroke: "#F7EDF8", "stroke-width": 3.4, "stroke-linecap": "round" }), no("circle", { cx: 13, cy: -3, r: 3.6, fill: "#7FF3F0" }), no("circle", { cx: 19, cy: 4, r: 3.6, fill: "#FF8AD8" }), brilho(-6, -8, 7, 2.4, 0.5));
  },
  lua(g) {
    const c = grad(g, ["#FFF6D8", "#C9B8EC"]);
    g.append(d("M9 -25 C-9 -24 -22 -11 -22 3 C-22 18 -9 27 5 25 C14 24 21 18 24 11 C11 16 -4 9 -4 -5 C-4 -15 2 -22 9 -25 Z", c), d("M15 -14 L17 -9 L22 -7 L17 -5 L15 0 L13 -5 L8 -7 L13 -9 Z", "#FFE79A", { "stroke-width": 1.4 }), brilho(-14, -6, 3, 8));
  },
  cristal(g) {
    const c = grad(g, ["#EBDCFF", "#9B5BE0", "#5B2B9E"], 0.4, 1);
    g.append(d("M0 -28 L15 -13 L13 14 L0 28 L-13 14 L-15 -13 Z", c), d("M-15 -13 L0 -8 L15 -13 M0 -8 L0 28 M0 -28 L0 -8", "none", { stroke: "#F7EDF8", "stroke-width": 1.3, opacity: 0.6 }), no("path", { d: "M-10 -12 L-2 -9 L-2 16 L-10 9 Z", fill: "#fff", opacity: 0.28 }), brilho(-6, -17, 2.4, 6));
  },
};

/** O desenho (só as formas) dentro de um `<g>`, centrado em zero na caixa de 64 x 64. Valor desconhecido cai no metal. */
export function grupoDoPingente(valor: string): SVGElement {
  const g = no("g", { class: `ev-pingente ev-pg-${pingenteConhecido(valor) ? valor : "metal"}` });
  DESENHOS[pingenteConhecido(valor) ? valor : "metal"](g);
  return g;
}

/** O pingente como `<svg>` solto, para a prateleira do Ateliê. */
export function desenhoDoPingente(valor: string): SVGSVGElement {
  const svg = no("svg", { viewBox: "-32 -32 64 64", class: "ev-pingente-solto", "aria-hidden": "true" }) as SVGSVGElement;
  svg.append(grupoDoPingente(valor));
  return svg;
}

// O nome enfeitado e a placa atrás dele (spec 057, 6). O nome de verdade é UM só nó de texto (leitor de tela e seleção leem uma vez); o que é decoração vive em camadas aria-hidden cujo texto sai de
// `content: attr(data-t)` (não se seleciona nem se copia). O desenho está no enfeites-nome.css; aqui só a montagem. A placa é SVG montado por DOM (a cor vem do tema por variável, sem innerHTML).
import "./enfeites-nome.css";
import { valorConhecido, type EstiloDoNome } from "./enfeites-catalogo.js";

export type TamanhoDoNome = "lista" | "cartao" | "grande";
export interface OpcoesDoNome { readonly corClasse?: string; readonly vivo?: boolean; readonly tamanho?: TamanhoDoNome }

/** As cores de nome da 042 (as mesmas do componentes.css). Fora daqui a cor é ignorada. */
export const CORES_DE_NOME: readonly string[] = ["lilas", "roxo-degrade", "rosa-degrade", "dourado-degrade", "preto-branco", "cromo-gelo"];

/** As tintas próprias dos efeitos, por tema; o CSS as lê como variáveis (uma fonte só, e o teste confere o contraste AA). */
export const TINTAS = {
  escuro: { ouro: ["#FFF1B8", "#F2C45A", "#FFE08A"], aurora: ["#8FF5D2", "#9FC7FF", "#E3A8FF"], encanto: ["#F6E3FF", "#D9B3FF"], horizonte: ["#E9FFF6"] },
  claro: { ouro: ["#6B4200", "#724800", "#5E3900"], aurora: ["#00604A", "#1F4FB0", "#7A1F9E"], encanto: ["#5B1F8C", "#4B2FA0"], horizonte: ["#E9FFF6"] },
} as const;
/** O fundo da cápsula do Horizonte: o texto claro dele nunca depende do tema. */
export const FUNDO_DO_HORIZONTE = "#06040C";

export interface PlanoDoNome { readonly fonte: string; readonly efeito: string; readonly cor: string | null; readonly tamanho: TamanhoDoNome }

/** As tintas como variáveis (`-e` escuro, `-c` claro). Nomes por extenso: o tests/WebTokens confere que toda variável usada no CSS existe. */
const VARIAVEIS_DAS_TINTAS: Readonly<Record<string, string>> = {
  "--nm-ouro1-e": TINTAS.escuro.ouro[0], "--nm-ouro2-e": TINTAS.escuro.ouro[1], "--nm-ouro3-e": TINTAS.escuro.ouro[2], "--nm-aurora1-e": TINTAS.escuro.aurora[0], "--nm-aurora2-e": TINTAS.escuro.aurora[1], "--nm-aurora3-e": TINTAS.escuro.aurora[2], "--nm-encanto1-e": TINTAS.escuro.encanto[0], "--nm-encanto2-e": TINTAS.escuro.encanto[1], "--nm-horizonte1-e": TINTAS.escuro.horizonte[0],
  "--nm-ouro1-c": TINTAS.claro.ouro[0], "--nm-ouro2-c": TINTAS.claro.ouro[1], "--nm-ouro3-c": TINTAS.claro.ouro[2], "--nm-aurora1-c": TINTAS.claro.aurora[0], "--nm-aurora2-c": TINTAS.claro.aurora[1], "--nm-aurora3-c": TINTAS.claro.aurora[2], "--nm-encanto1-c": TINTAS.claro.encanto[0], "--nm-encanto2-c": TINTAS.claro.encanto[1],
};

/** O que de fora vira classe: só o que o catálogo conhece. */
export function planoDoNome(estilo: EstiloDoNome | undefined, opcoes: OpcoesDoNome = {}): PlanoDoNome {
  const f = estilo?.fonte, e = estilo?.efeito;
  return {
    fonte: valorConhecido("fonte", f) ? f : "padrao",
    efeito: valorConhecido("efeito", e) ? e : "nenhum",
    cor: opcoes.corClasse !== undefined && CORES_DE_NOME.includes(opcoes.corClasse) ? opcoes.corClasse : null,
    tamanho: opcoes.tamanho ?? "lista",
  };
}

const span = (classe: string): HTMLSpanElement => { const n = document.createElement("span"); n.className = classe; return n; };
const escondido = (classe: string): HTMLSpanElement => { const n = span(classe); n.setAttribute("aria-hidden", "true"); return n; };

/** Uma cópia decorativa do nome (o texto entra por `content: attr(data-t)`). */
function copia(classe: string, nome: string): HTMLSpanElement {
  const n = escondido(`nm-copia ${classe}`);
  const t = span("nm-t");
  t.dataset["t"] = nome;
  n.append(t);
  return n;
}

const SVG = "http://www.w3.org/2000/svg";
function s(tag: string, atributos: Readonly<Record<string, string | number>>): SVGElement {
  const n = document.createElementNS(SVG, tag);
  for (const [k, v] of Object.entries(atributos)) n.setAttribute(k, String(v));
  return n;
}

/** Estrela de 4 pontas centrada em (0,0), raio 10. */
const FAGULHA = "M0 -10 C1.2 -3.2 3.2 -1.2 10 0 C3.2 1.2 1.2 3.2 0 10 C-1.2 3.2 -3.2 1.2 -10 0 C-3.2 -1.2 -1.2 -3.2 0 -10Z";
function fagulha(classe: string): SVGElement {
  const g = s("svg", { viewBox: "-10 -10 20 20", class: classe, "aria-hidden": "true" });
  g.append(s("path", { d: FAGULHA }));
  return g;
}

/** Meio anel do Horizonte (a metade de trás passa por trás das letras, a da frente por cima). */
function meioAnel(frente: boolean): SVGElement {
  const g = s("svg", { viewBox: "0 0 100 40", preserveAspectRatio: "none", class: `nm-anel ${frente ? "nm-anel-frente" : "nm-anel-tras"}`, "aria-hidden": "true" });
  const d = frente ? "M2 20 A48 15 0 0 0 98 20" : "M2 20 A48 15 0 0 1 98 20";
  g.append(s("path", { d, class: "nm-anel-halo" }), s("path", { d, class: "nm-anel-fio" }));
  return g;
}

function ponto(nome: string): HTMLSpanElement {
  const n = escondido(`nm-ponto ${nome}`);
  return n;
}

/**
 * O nome pronto para qualquer lugar onde há um nome: mesma altura de linha da fonte padrão (a fonte maior transborda dentro da linha, nunca a empurra), reticências na falta de largura. Anima só com o
 * ponteiro/foco no pai `.anima-nome` ou com `vivo` (o cartão).
 */
export function nomeEnfeitado(nome: string, estilo: EstiloDoNome | undefined, opcoes: OpcoesDoNome = {}): HTMLElement {
  const p = planoDoNome(estilo, opcoes);
  const raiz = span(`nm${opcoes.vivo === true ? " nm-vivo" : ""}`);
  raiz.dataset["fonte"] = p.fonte;
  raiz.dataset["efeito"] = p.efeito;
  raiz.dataset["tamanho"] = p.tamanho;
  if (p.cor !== null) raiz.dataset["cor"] = p.cor;
  for (const [k, v] of Object.entries(VARIAVEIS_DAS_TINTAS)) raiz.style.setProperty(k, v);
  raiz.style.setProperty("--nm-horizonte-fundo", FUNDO_DO_HORIZONTE);

  const corpo = span("nm-corpo");
  const texto = span("nm-texto");
  texto.textContent = nome;
  const atras: Node[] = [];
  const frente: Node[] = [];
  switch (p.efeito) {
    case "contorno": atras.push(copia("nm-aro", nome), copia("nm-aro2", nome), copia("nm-miolo", nome)); break;
    case "pop": atras.push(copia("nm-sombra", nome)); break;
    case "costura": frente.push(escondido("nm-pesponto"), escondido("nm-pesponto nm-pesponto2")); break;
    case "ouro": atras.push(copia("nm-base", nome)); frente.push(copia("nm-brilho", nome), copia("nm-brilho nm-brilho2", nome)); break;
    case "neon": atras.push(copia("nm-luz", nome), copia("nm-luz nm-luz2", nome)); break;
    case "aurora": atras.push(copia("nm-luz", nome), copia("nm-luz nm-luz2", nome)); break;
    case "encanto": {
      atras.push(copia("nm-luz", nome));
      const f = escondido("nm-fagulhas");
      f.append(fagulha("nm-f1"), fagulha("nm-f2"), fagulha("nm-f3"));
      frente.push(f);
      break;
    }
    case "estelar": {
      const f = escondido("nm-estrelas");
      f.append(fagulha("nm-e1"), fagulha("nm-e2"), fagulha("nm-e3"), fagulha("nm-e4"));
      frente.push(f);
      break;
    }
    case "horizonte": {
      const t = escondido("nm-aneis-tras"); t.append(meioAnel(false));
      const f = escondido("nm-aneis-frente"); f.append(meioAnel(true));
      atras.push(t); frente.push(f);
      break;
    }
    default: break;
  }
  // em cima de cor do nome, um fio no tom do fundo separa as letras da sombra ou do brilho (as letras nunca recebem efeito por cima)
  if (p.cor !== null && ["pop", "ouro", "neon", "aurora"].includes(p.efeito)) atras.push(copia("nm-miolo nm-fio", nome));
  corpo.append(...atras, texto, ...frente);
  if (p.efeito === "aovivo") {
    const barras = escondido("nm-barras");
    barras.append(span("nm-barra"), span("nm-barra"), span("nm-barra"));
    raiz.append(ponto("nm-ponto-vivo"), corpo, barras);
  } else raiz.append(corpo);
  if (opcoes.vivo === true) vigiarVista(raiz);
  return raiz;
}

let vigia: IntersectionObserver | null = null;
/** Animação contínua (o cartão) para fora de vista. */
function vigiarVista(no: Element): void {
  if (typeof IntersectionObserver === "undefined") return;
  vigia ??= new IntersectionObserver((es) => { for (const e of es) e.target.toggleAttribute("data-fora", !e.isIntersecting); });
  vigia.observe(no);
}

// ------------------------------------------------------------------ a placa

/** [tag, classe, atributos]: a cena de cada placa, numa caixa de 220x48 ancorada à direita. `vida` é a camada que se mexe. */
type Traco = readonly [string, string, Readonly<Record<string, string | number>>];
interface Cena { readonly fundo: readonly Traco[]; readonly vida: readonly Traco[] }

const t = (tag: string, classe: string, atributos: Readonly<Record<string, string | number>>): Traco => [tag, classe, atributos];
const estrela = (classe: string, x: number, y: number, r: number): Traco => t("path", classe, { d: FAGULHA, transform: `translate(${x} ${y}) scale(${r / 10})` });
const bola = (classe: string, cx: number, cy: number, r: number): Traco => t("circle", classe, { cx, cy, r });
const d = (classe: string, caminho: string, extra: Readonly<Record<string, string | number>> = {}): Traco => t("path", classe, { d: caminho, ...extra });
const ret = (classe: string, x: number, y: number, width: number, height: number, rx = 0): Traco => t("rect", classe, { x, y, width, height, rx });

function xadrez(): Traco[] {
  const l: Traco[] = [];
  for (let c = 0; c < 10; c++) for (let r = 0; r < 4; r++) if ((c + r) % 2 === 0) l.push(ret((c + r) % 4 === 0 ? "a" : "b", 112 + c * 12, r * 12, 12, 12));
  for (let c = 1; c < 10; c += 2) l.push(ret("c", 112 + c * 12, 0, 12, 48));
  for (let r = 1; r < 4; r += 2) l.push(ret("c", 112, r * 12, 120, 12));
  return l;
}
function bolinhas(): Traco[] {
  const l: Traco[] = [];
  for (let i = 0; i < 6; i++) for (let j = 0; j < 3; j++) {
    const x = 120 + i * 19 + (j % 2) * 9.5, y = 8 + j * 16;
    l.push(bola((i + j) % 3 === 0 ? "a" : (i + j) % 3 === 1 ? "b" : "c", x, y, 3.2 + ((i * 7 + j * 3) % 3)));
  }
  return l;
}

export const CENAS: Readonly<Record<string, Cena>> = {
  xadrez: { fundo: [...xadrez(), d("linha", "M112 5H220M112 43H220")], vida: [] },
  bolinhas: { fundo: bolinhas(), vida: [bola("d", 150, 14, 2.4), bola("d", 196, 34, 2.4), bola("d", 182, 8, 1.8)] },
  cozinha: {
    fundo: [
      d("a", "M150 48V36H220V48Z"), d("b", "M150 36H220", { "stroke-width": 1.5 }),
      d("b", "M170 36V48M192 36V48M214 36V48"),
      // panela
      ret("c", 166, 20, 34, 17, 6), ret("d", 162, 18, 42, 4, 2), d("linha", "M160 26H166M200 26H206"), ret("c", 179, 13, 8, 5, 2),
      // caneca
      ret("e", 204, 22, 11, 14, 3), d("linha", "M215 25c6 0 6 8 0 8"),
      // fogo baixo
      d("f", "M172 37c0-4 3-4 4-6c1 2 4 3 4 6zM184 37c0-3 2-3 3-5c1 2 3 2 3 5z"),
    ],
    vida: [d("vapor", "M175 13c-4-4 4-5 0-10"), d("vapor", "M184 11c-4-4 4-5 0-9"), d("vapor", "M208 20c-3-3 3-4 0-8")],
  },
  noite: {
    fundo: [
      d("a", "M196 8a11 11 0 1 0 8 19a9 9 0 0 1-8-19z"),
      d("b", "M110 48c8-9 18-4 24-8c5-9 20-8 24 0c8-4 18 2 18 8z"),
      estrela("c", 150, 12, 4), estrela("c", 168, 24, 2.8), bola("c", 132, 20, 1), bola("c", 216, 40, 1), bola("c", 180, 7, 1),
    ],
    vida: [estrela("c", 138, 9, 3.4), estrela("c", 214, 16, 3), bola("c", 160, 34, 1.3)],
  },
  bosque: {
    fundo: [
      d("a", "M106 48C130 30 150 40 166 36C182 30 200 24 220 30V48Z"),
      d("b", "M168 40l9-24l9 24zM184 42l11-32l11 32zM204 42l8-22l8 22z"),
      d("c", "M172 30l5-13l5 13zM190 26l5-16l5 16z"),
      // cogumelos
      ret("d", 143, 39, 4, 8, 2), d("e", "M136 41c1-8 17-8 18 0z"), bola("f", 141, 37, 1.2), bola("f", 148, 36, 1.2),
      ret("d", 160, 42, 3, 6, 1), d("e", "M155 43c1-6 12-6 13 0z"),
    ],
    vida: [bola("g", 126, 24, 1.8), bola("g", 156, 16, 1.4), bola("g", 200, 8, 1.6), bola("g", 180, 34, 1.2)],
  },
  fogueira: {
    fundo: [
      d("a", "M120 48C150 36 186 38 220 44V48Z"),
      d("tenda", "M192 44l14-26l14 26z"), d("b", "M206 18l-3 26h6z"),
      d("lenha", "M146 45l30-7M146 38l30 7"),
      d("f1", "M161 41c-12 0-13-13-6-20c0 6 4 6 4 3c0-8 3-13 9-18c-1 8 7 11 7 21c0 8-6 14-14 14z"),
      d("f2", "M161 41c-6 0-7-7-3-11c0 3 2 3 3 1c1-4 2-6 5-9c0 5 4 7 4 11c0 5-4 8-9 8z"),
    ],
    vida: [bola("g", 152, 12, 1.5), bola("g", 172, 6, 1.2), bola("g", 180, 18, 1), bola("g", 142, 24, 1), estrela("g", 186, 8, 2.6)],
  },
  vitral: {
    fundo: [
      d("a", "M140 48V22L158 6L176 22V48Z"), d("b", "M176 48V16L194 0L212 16V48Z"), d("c", "M212 48V22L220 14V48Z"),
      d("d", "M140 48L158 26L176 48Z"), d("e", "M176 30L194 16L212 30L194 48Z"), d("f", "M140 22L158 26L158 6Z"), d("g", "M118 48V34L129 22L140 34V48Z"),
      d("chumbo", "M118 48V34L129 22L140 34V48M140 48V22L158 6L176 22V48M176 48V16L194 0L212 16V48M212 48V22L220 14M140 48L158 26L176 48M158 6V26M176 30L194 16L212 30L194 48L176 30M140 22L158 26M194 0V16M129 22V48"),
    ],
    vida: [estrela("luz", 158, 16, 6), estrela("luz", 194, 28, 5), estrela("luz", 129, 34, 3.5)],
  },
  fliperama: {
    fundo: [
      d("a", "M104 30H220V48H104Z"),
      d("grade", "M104 30H220M104 36H220M104 43H220M160 30L128 48M168 30L152 48M176 30L176 48M184 30L200 48M192 30L224 48M152 30L104 48"),
      d("b", "M162 30a16 16 0 0 1 32 0z"), d("c", "M164 26H192M167 22H189"),
      // invasor de 8 bits
      d("d", "M200 6h4v4h8V6h4v4h4v8h-4v4h-4v-4h-8v4h-4v-4h-4v-8h4z"), d("e", "M204 12h3v3h-3zM213 12h3v3h-3z"),
    ],
    vida: [estrela("f", 136, 12, 3.4), bola("f", 152, 22, 1.2), ret("f", 186, 6, 3, 3), estrela("f", 118, 20, 2.6)],
  },
  aurora: {
    fundo: [
      d("a", "M98 48C128 6 150 36 178 16C196 3 208 12 220 4V26C206 34 194 26 180 36C154 52 132 24 116 48Z"),
      d("b", "M130 48C150 22 170 44 190 28C202 19 212 24 220 20V36C208 44 198 40 188 48Z"),
      d("c", "M112 48C138 36 152 48 172 40C190 32 204 40 220 34V48Z"),
      estrela("luz", 142, 10, 3), bola("luz", 200, 8, 1), bola("luz", 122, 22, 0.9), bola("luz", 214, 14, 0.9),
    ],
    vida: [d("d", "M116 40C140 8 160 34 184 18C200 8 212 16 220 12"), estrela("luz", 170, 8, 4), estrela("luz", 206, 40, 2.6)],
  },
};

/** A placa (camada absoluta atrás da linha; o pai é `.com-placa`), ou null para nenhuma. */
export function placaDoNome(valor: unknown, opcoes: { readonly vivo?: boolean } = {}): HTMLElement | null {
  if (!valorConhecido("placa", valor) || valor === "nenhuma") return null;
  const cena = CENAS[valor];
  if (cena === undefined) return null;
  const raiz = document.createElement("div");
  raiz.className = `nm-placa${opcoes.vivo === true ? " nm-vivo" : ""}`;
  raiz.dataset["placa"] = valor;
  raiz.setAttribute("aria-hidden", "true");
  const camada = (classe: string, lista: readonly Traco[]): SVGElement => {
    const g = s("svg", { viewBox: "0 0 220 48", preserveAspectRatio: "xMaxYMid slice", class: classe });
    for (const [tag, cls, a] of lista) { const n = s(tag, a); n.setAttribute("class", `p-${cls}`); g.append(n); }
    return g;
  };
  const arte = document.createElement("div");
  arte.className = "nm-placa-arte";
  arte.append(camada("nm-placa-fundo", cena.fundo));
  if (cena.vida.length > 0) arte.append(camada("nm-placa-vida", cena.vida));
  raiz.append(arte);
  if (opcoes.vivo === true) vigiarVista(raiz);
  return raiz;
}

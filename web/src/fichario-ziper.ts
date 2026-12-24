// O zíper do fichário fechado (parte B do retorno visual), como nos fichários de TCG de verdade: fechado, as três bordas que abrem (em cima, na lateral oposta à lombada e embaixo) são cobertas por uma FAIXA de tecido,
// uma parede escura entre a capa da frente e a de trás que esconde as folhas. O trilho corre no MEIO da faixa (dentes finos nas duas metades, que se encaixam), contínuo nas quinas porque as três faces de borda
// compartilham a mesma profundidade. O puxador fica no começo do trilho, no canto de cima junto da lombada, preso à faixa: uma folha de SVG no plano do meio do objeto (a lingueta sai um pouco da borda de cima e
// pode ser pega). Arrastá-lo para o lado, além de um limiar curto, o faz correr sozinho pelo resto do trilho; atrás dele a faixa se abre em duas metades (uma presa em cada capa) e o miolo de folhas aparece; só então
// a capa abre. Soltar antes do limiar devolve o puxador com mola; fechar faz o caminho de volta, mais rápido. Só rAF enquanto há gesto, mola ou corrida; parado, nada roda.

import { grupoDoPingente, pingenteConhecido } from "./enfeites-pingente";

const NS = "http://www.w3.org/2000/svg";

/** O objeto em unidades: 720 x 1000 (a proporção é fixa, 0,72). O trilho corre pela superfície das bordas (y = 0 em cima, x = 720 na lateral, y = 1000 embaixo) e vira as quinas num raio de 24, só para o puxador não dar um tranco. */
export const LARGURA = 720;
export const ALTURA = 1000;
const X0 = 60, R = 24;
const TOPO = LARGURA - R - X0, LADO = ALTURA - 2 * R, ARCO = (Math.PI / 2) * R;
/** O trilho do puxador: borda de cima, quina, a lateral, quina e a borda de baixo, de volta até junto da lombada. */
export const CAMINHO = `M${X0} 0 H${LARGURA - R} A${R} ${R} 0 0 1 ${LARGURA} ${R} V${ALTURA - R} A${R} ${R} 0 0 1 ${LARGURA - R} ${ALTURA} H${X0}`;
export const COMPRIMENTO = 2 * TOPO + LADO + 2 * ARCO;
/** Quanto o puxador precisa ser arrastado (em unidades, ~45 px com o objeto de 500 px) para correr sozinho. */
export const LIMIAR = 90;

export interface PontoDoTrilho { readonly x: number; readonly y: number; readonly angulo: number }

/** Onde está o ponto `s` (0 a COMPRIMENTO) do trilho e para onde ele aponta (graus; 0 = para a direita, na borda de cima). Analítico: nenhuma medida no DOM. */
export function pontoDoTrilho(s: number): PontoDoTrilho {
  let r = Math.min(COMPRIMENTO, Math.max(0, s));
  if (r <= TOPO) return { x: X0 + r, y: 0, angulo: 0 };
  r -= TOPO;
  if (r <= ARCO) { const t = r / R; return { x: LARGURA - R + R * Math.sin(t), y: R - R * Math.cos(t), angulo: (t * 180) / Math.PI }; }
  r -= ARCO;
  if (r <= LADO) return { x: LARGURA, y: R + r, angulo: 90 };
  r -= LADO;
  if (r <= ARCO) { const t = r / R; return { x: LARGURA - R + R * Math.cos(t), y: ALTURA - R + R * Math.sin(t), angulo: 90 + (t * 180) / Math.PI }; }
  r -= ARCO;
  return { x: LARGURA - R - r, y: ALTURA, angulo: 180 };
}

export interface Aberturas { readonly topo: number; readonly lado: number; readonly base: number }
const entre01 = (n: number): number => Math.min(1, Math.max(0, n));

/** Quanto de cada borda o puxador já abriu (0 a 1): a faixa se abre atrás dele, na ordem em cima, lateral, embaixo. */
export function aberturasEm(s: number): Aberturas {
  const p = pontoDoTrilho(s);
  const noTopo = s <= TOPO + ARCO, aposLado = s > TOPO + ARCO + LADO;
  return {
    topo: noTopo ? entre01((p.x - X0) / (LARGURA - X0)) : 1,
    lado: s <= TOPO ? 0 : aposLado ? 1 : entre01(p.y / ALTURA),
    base: aposLado ? entre01((LARGURA - p.x) / (LARGURA - X0)) : 0,
  };
}

/**
 * Quanto da faixa de cada FACETA das quinas de fora (as duas quinas arredondadas do lado oposto à lombada: duas facetas por quina, 0 e 1 em cima, 2 e 3 embaixo) já se abriu (0 a 1): o puxador abre cada uma
 * enquanto passa pelo arco do trilho (a primeira faceta na primeira metade do arco, a segunda na outra).
 */
export function quinasEm(s: number, n = 2): readonly number[] {
  const sup = entre01((s - TOPO) / ARCO), inf = entre01((s - TOPO - ARCO - LADO) / ARCO);
  const r: number[] = [];
  for (let k = 0; k < n; k++) r.push(entre01(sup * n - k)); // as de cima: da mais perto do topo para a mais perto da lateral
  for (let k = 0; k < n; k++) r.push(entre01(inf * n - k)); // as de baixo: da mais perto da lateral para a mais perto da base
  return r;
}

export type FaceDaFaixa = "topo" | "lado" | "base";
export type MeiaDaFaixa = "frente" | "tras";
/** Quanto da meia faixa fica presa à capa depois de aberta (% da profundidade da metade) e o comprimento (% do trilho) da abertura em V atrás do puxador. */
const RESTO = 18, VEE = 14;

/**
 * O recorte (clip-path) de uma metade da faixa para a abertura `a` (0 a 1) da borda: à frente do puxador a metade inteira; atrás dele ela se recolhe para junto da capa (o miolo aparece), com uma borda diagonal (o V da
 * abertura) que acompanha o puxador. Coordenadas locais: u ao longo do trilho (0 no começo), d na profundidade (0 junto da capa, 100 no meio, onde estão os dentes); cada face põe esses eixos do seu jeito.
 * Vazio = sem recorte (borda ainda fechada).
 */
export function recorteDaMeia(face: FaceDaFaixa, meia: MeiaDaFaixa, a: number): string {
  if (a <= 0.0005) return "";
  const p = a * 100;
  const pts: Array<[number, number]> = p >= 99.9
    ? [[0, 0], [100, 0], [100, RESTO], [0, RESTO]]
    : [[0, 0], [100, 0], [100, 100], [p, 100], [Math.max(0, p - VEE), RESTO], [0, RESTO]];
  const mapa = ([u, d]: [number, number]): [number, number] => {
    if (face === "topo") return [u, meia === "frente" ? 100 - d : d]; // a frente fica embaixo na face de cima
    if (face === "lado") return [meia === "frente" ? d : 100 - d, u]; // na lateral a frente fica à esquerda e o trilho desce
    return [100 - u, meia === "frente" ? d : 100 - d]; // embaixo o trilho volta (da direita para a esquerda) e a frente fica em cima
  };
  return `polygon(${pts.map((q) => mapa(q).map((n) => `${n.toFixed(2)}%`).join(" ")).join(", ")})`;
}

/** A mola do puxador seguindo o ponteiro (ou voltando): um passo de `dt` s. Devolve a posição e a velocidade novas. Sub-amortecida de leve (ζ ≈ 0,75): segue com um pouco de atraso, sem colar seco. */
export function passoDaMola(s: number, v: number, alvo: number, dt: number): { s: number; v: number } {
  const K = 260, B = 24;
  const h = Math.min(dt, 1 / 30);
  const nv = v + (K * (alvo - s) - B * v) * h;
  return { s: s + nv * h, v: nv };
}

export const assentou = (s: number, v: number, alvo: number): boolean => Math.abs(s - alvo) < 0.25 && Math.abs(v) < 1;
const suave = (u: number): number => (u < 0.5 ? 4 * u * u * u : 1 - ((-2 * u + 2) ** 3) / 2);

export interface OpcoesDoZiper {
  /** Modo leve ou movimento reduzido: sem corrida nem mola, o zíper vai direto ao fim (e a volta, ao começo). */
  leve(): boolean;
  /** Passou do limiar (ou um toque no puxador): a tela abre o fichário, e a abertura chama `correr`. */
  aoAbrir(): void;
  /** O gesto começou (acorda o áudio no pointerdown de verdade). */
  aoPegar(): void;
  tocar(som: "ziper" | "ziperSobe"): void;
  /** O puxador assentou depois de um gesto que não abriu (a mola acabou): a tela refaz o desenho que adiou enquanto ele estava na mão. */
  aoAssentar?(): void;
  /** Já começa aberto (o fichário acabou de fechar e o zíper vai subir). */
  aberto?: boolean;
  /** O enfeite pendurado no puxador (spec 057); `metal` ou ausente = o de sempre. */
  pingente?: string;
}

export interface Ziper {
  /** A folha do puxador (vai dentro do objeto, no plano do meio). */
  readonly elemento: HTMLElement;
  /** As metades da faixa de tecido (`data-faixa` = face, `data-meia` = frente ou tras; `data-quina` 0 a 3 nas facetas das quinas arredondadas): o zíper as recorta atrás do puxador. */
  usarFaixas(nos: Iterable<HTMLElement>): void;
  /** Troca o pingente sem refazer o zíper. */
  pingente(valor: string): void;
  /** Onde o puxador está agora, em unidades do trilho (0 = no canto de cima). */
  readonly posicao: number;
  /** O puxador chegou ao fim do trilho e está parado. */
  noFim(): boolean;
  /** O gesto de arrastar está em curso? A tela não deixa o fichário girar enquanto isso. */
  readonly pegado: boolean;
  /** Corrida sozinha em andamento. */
  readonly correndo: boolean;
  /** Pegado ou correndo: a tela não refaz o objeto (o zíper dela sumiria no meio do gesto). */
  readonly ocupado: boolean;
  /** Um segundo clique, toque ou tecla durante a corrida: leva o puxador direto ao fim e chama o que esperava (a abertura), na hora. */
  pular(): void;
  /** Corre sozinho até o fim e chama `aoFim`. Já no fim (ou leve): chama na hora. */
  correr(aoFim: () => void): void;
  /** Volta sozinho ao canto de cima (o fichário fechou), mais rápido que a descida. */
  subir(): void;
  desmontar(): void;
}

let contadorDeZiperes = 0;
const criar = (tag: string, classe: string, attrs: Record<string, string> = {}): SVGElement => {
  const n = document.createElementNS(NS, tag);
  if (classe !== "") n.setAttribute("class", classe);
  for (const [k, v] of Object.entries(attrs)) n.setAttribute(k, v);
  return n;
};

export function criarZiper(o: OpcoesDoZiper): Ziper {
  const folha = document.createElement("div");
  folha.className = "fich-ziper";
  const svg = criar("svg", "zp", { viewBox: `0 0 ${LARGURA} ${ALTURA}`, preserveAspectRatio: "none", "aria-hidden": "true" }) as SVGSVGElement;
  // o puxador, desenhado com a tangente para a direita e o lado de fora para cima (`pontoDoTrilho` o gira): a lingueta esmaltada (cor de destaque) com aro metálico chanfrado, brilho e furo com sombra de dentro,
  // e o carrinho de metal escovado que abraça o trilho. Os degradês moram num <defs> próprio (ids únicos por zíper: vários objetos podem existir ao mesmo tempo).
  const uid = `zp${++contadorDeZiperes}`;
  const defs = criar("defs", "");
  const grad = (id: string, x2: string, y2: string, paradas: Array<[string, string]>): void => {
    const g = criar("linearGradient", "", { id: `${uid}-${id}`, x1: "0", y1: "0", x2, y2 });
    for (const [off, cor] of paradas) g.append(criar("stop", "", { offset: off, "stop-color": cor }));
    defs.append(g);
  };
  grad("metal", "1", "1", [["0", "#fbf9ff"], ["0.35", "#b9b2cf"], ["0.62", "#eae6f6"], ["1", "#6f6788"]]);
  grad("esmalte", "0.25", "1", [["0", "color-mix(in srgb, var(--accent, #7C62DC) 55%, white)"], ["0.5", "var(--accent, #7C62DC)"], ["1", "color-mix(in srgb, var(--accent, #7C62DC) 55%, black)"]]);
  grad("carrinho", "0", "1", [["0", "#e9e5f5"], ["0.45", "#a59dbd"], ["1", "#5d5575"]]);
  svg.append(defs);
  const puxador = criar("g", "zp-puxador");
  const corpo = criar("g", "zp-corpo");
  corpo.append(
    criar("rect", "zp-carrinho", { x: "-27", y: "-19", width: "54", height: "38", rx: "11", fill: `url(#${uid}-carrinho)` }),
    criar("rect", "zp-brilho-carrinho", { x: "-22", y: "-15", width: "44", height: "9", rx: "4.5", fill: "rgba(255,255,255,.5)" }),
    criar("rect", "zp-lingueta", { x: "-13", y: "-84", width: "26", height: "76", rx: "13", fill: `url(#${uid}-metal)` }),
    criar("rect", "zp-esmalte", { x: "-9.5", y: "-80.5", width: "19", height: "69", rx: "9.5", fill: `url(#${uid}-esmalte)` }),
    criar("rect", "zp-brilho", { x: "-6", y: "-77", width: "5", height: "40", rx: "2.5", fill: "rgba(255,255,255,.55)" }),
    criar("circle", "zp-aro", { cx: "0", cy: "-62", r: "8.2", fill: `url(#${uid}-metal)` }),
    criar("circle", "zp-furo", { cx: "0", cy: "-62", r: "6" }),
    criar("path", "zp-sombra-furo", { d: "M-5.4 -64.4 A6 6 0 0 1 5.4 -64.4", fill: "none", stroke: "rgba(0,0,0,.55)", "stroke-width": "2.2", "stroke-linecap": "round" }),
  );
  puxador.append(criar("rect", "zp-alcance", { x: "-40", y: "-96", width: "80", height: "80", fill: "transparent" }), corpo);
  // o pingente pende da ponta da lingueta por um elinho; gira em torno dela: fica para trás quando o puxador corre e volta balançando (transição CSS com mola, sem rAF a mais)
  const PIVO = -80, PESO = -40; // PESO: para onde o elo leva o enfeite (x), na lingueta deitada para trás
  const pendura = criar("g", "ev-pendura");
  corpo.append(pendura);
  let comPingente = false;
  const trocarPingente = (valor: string): void => {
    pendura.replaceChildren();
    comPingente = pingenteConhecido(valor) && valor !== "metal";
    if (!comPingente) return;
    const enfeite = criar("g", "", { transform: `translate(${PESO} -62) scale(1.15)` });
    enfeite.append(grupoDoPingente(valor), criar("circle", "", { cx: "0", cy: "0", r: "32", fill: "transparent" }));
    pendura.append(
      criar("path", "ev-elo", { d: `M0 ${PIVO} Q${PESO * 0.55} ${PIVO - 12} ${PESO} -92`, fill: "none" }),
      enfeite,
      criar("circle", "ev-argolinha", { cx: "0", cy: String(PIVO), r: "6", fill: "none" }),
    );
  };
  trocarPingente(o.pingente ?? "metal");
  let atraso = 0;
  /** O giro do pingente: compensa a curva do trilho (ele pesa para baixo) e fica para trás do puxador. */
  const balancar = (angulo: number): void => {
    if (comPingente) pendura.style.transform = `rotate(${(atraso - angulo * 0.72).toFixed(1)}deg)`;
  };
  svg.append(puxador);
  folha.append(svg);

  let faixas: Array<{ no: HTMLElement; face: FaceDaFaixa; meia: MeiaDaFaixa; quina: number; ultimo: string }> = [];
  let porQuina = 2; // facetas por quina arredondada (a tela monta 2 no modo leve e mais no normal): vem dos `data-quina` das faixas
  let s = o.aberto === true ? COMPRIMENTO : 0, v = 0, alvo = s;
  let modo: "parado" | "arrasto" | "mola" | "corrida" = "parado";
  let quadro = 0, t0 = 0, de = 0, dur = 0, aoFim: (() => void) | null = null, ultimo = 0;
  let desmontado = false, arrastou = false;
  let x0 = 0, y0 = 0, s0 = 0, escala = 1;

  const pintar = (): void => {
    const p = pontoDoTrilho(s);
    puxador.setAttribute("transform", `translate(${p.x.toFixed(2)} ${p.y.toFixed(2)}) rotate(${p.angulo.toFixed(2)})`);
    balancar(p.angulo);
    if (faixas.length === 0) return;
    const ab = aberturasEm(s), qs = quinasEm(s, porQuina);
    for (const f of faixas) {
      const r = recorteDaMeia(f.face, f.meia, f.quina >= 0 ? (qs[f.quina] ?? 0) : ab[f.face]);
      if (r !== f.ultimo) { f.ultimo = r; f.no.style.clipPath = r; }
    }
  };
  pintar();

  const parar = (): void => { if (quadro !== 0) { window.cancelAnimationFrame(quadro); quadro = 0; } };
  function passo(agora: number): void {
    quadro = 0;
    if (desmontado || !svg.isConnected) { modo = "parado"; return; }
    const dt = ultimo === 0 ? 1 / 60 : (agora - ultimo) / 1000;
    ultimo = agora;
    const antes = s;
    const solto = (): void => { if (atraso !== 0) { atraso = 0; balancar(pontoDoTrilho(s).angulo); } };
    if (modo === "corrida") {
      const u = Math.min(1, (agora - t0) / dur);
      s = de + (alvo - de) * suave(u);
      atraso = u >= 1 ? 0 : Math.max(-32, Math.min(32, ((s - antes) / Math.max(dt, 0.001)) * -0.02));
      pintar();
      if (u >= 1) { modo = "parado"; ultimo = 0; const f = aoFim; aoFim = null; f?.(); o.aoAssentar?.(); return; } // o fim da corrida (abrindo, subindo ou barrada pela geração) também libera o redesenho que ficou adiado
    } else if (modo === "arrasto" || modo === "mola") {
      const n = passoDaMola(s, v, alvo, dt);
      s = n.s; v = n.v;
      atraso = Math.max(-32, Math.min(32, v * -0.02));
      if (modo === "mola" && assentou(s, v, alvo)) { s = alvo; v = 0; atraso = 0; pintar(); modo = "parado"; ultimo = 0; o.aoAssentar?.(); return; }
      pintar();
    } else { solto(); ultimo = 0; return; }
    quadro = window.requestAnimationFrame(passo);
  }
  const pedir = (): void => { if (quadro === 0 && !desmontado) quadro = window.requestAnimationFrame(passo); };

  const voltar = (): void => { alvo = 0; modo = "mola"; ultimo = 0; pedir(); };
  const levantar = (sim: boolean): void => { puxador.classList.toggle("pegado", sim); };

  const abrirPeloGesto = (): void => {
    o.aoAbrir(); // a tela chama `correr` (se pode abrir); se não pôde, o puxador volta
    if (modo !== "corrida" && s < COMPRIMENTO - 0.5) voltar();
  };

  puxador.addEventListener("pointerdown", (e) => {
    e.stopPropagation(); // o giro do objeto não pode começar com o puxador na mão
    if (e.button !== 0 || modo === "corrida" || desmontado) return;
    e.preventDefault();
    o.aoPegar();
    arrastou = false;
    parar(); modo = "arrasto"; ultimo = 0; v = 0;
    x0 = e.clientX; y0 = e.clientY; s0 = s; alvo = s;
    const r = svg.getBoundingClientRect();
    escala = r.width > 0 ? r.width / LARGURA : 1;
    try { puxador.setPointerCapture(e.pointerId); } catch { /* sem captura o gesto acaba no pointerup da janela */ }
    levantar(true);
    pedir();
  });
  puxador.addEventListener("pointermove", (e) => {
    if (modo !== "arrasto") return;
    e.stopPropagation();
    alvo = Math.max(0, s0 + (e.clientX - x0) / escala);
    if (Math.hypot(e.clientX - x0, e.clientY - y0) > 4) arrastou = true; // pela distância do ponteiro, para o lado que for: puxar para a esquerda e soltar não vira o clique que abre
    if (alvo >= LIMIAR) { levantar(false); abrirPeloGesto(); }
  });
  const soltar = (e: Event): void => {
    e.stopPropagation();
    if (modo !== "arrasto") return;
    levantar(false);
    voltar();
  };
  puxador.addEventListener("pointerup", soltar);
  puxador.addEventListener("pointercancel", soltar);
  puxador.addEventListener("lostpointercapture", soltar);
  puxador.addEventListener("dragstart", (e) => e.preventDefault());
  // o clique que fecha o arrasto não abre o fichário (o click do objeto abriria): quem decide é o limiar; um toque sem arrastar no puxador abre
  puxador.addEventListener("click", (e) => { e.stopPropagation(); if (!arrastou) abrirPeloGesto(); arrastou = false; });

  const ir = (fim: number, ms: number, aoTerminar: (() => void) | null): void => {
    parar(); levantar(false);
    de = s; alvo = fim; dur = Math.max(1, ms); t0 = performance.now(); aoFim = aoTerminar; modo = "corrida"; ultimo = 0; v = 0;
    pedir();
  };

  return {
    elemento: folha,
    usarFaixas(nos) {
      faixas = [...nos].map((no) => ({ no, face: (no.dataset["faixa"] ?? "topo") as FaceDaFaixa, meia: (no.dataset["meia"] ?? "frente") as MeiaDaFaixa, quina: no.dataset["quina"] === undefined ? -1 : Number(no.dataset["quina"]), ultimo: "\u0000" }));
      porQuina = Math.max(1, (Math.max(-1, ...faixas.map((f) => f.quina)) + 1) / 2);
      pintar();
    },
    pingente(valor) { trocarPingente(valor); balancar(pontoDoTrilho(s).angulo); },
    get posicao() { return s; },
    get pegado() { return modo === "arrasto"; },
    get correndo() { return modo === "corrida" && !desmontado; },
    get ocupado() { return (modo === "arrasto" || modo === "corrida") && !desmontado; },
    pular() {
      if (modo !== "corrida" || desmontado) return;
      parar(); modo = "parado"; ultimo = 0; s = alvo; atraso = 0; pintar();
      const f = aoFim; aoFim = null; f?.(); o.aoAssentar?.();
    },
    noFim: () => modo !== "corrida" && s >= COMPRIMENTO - 0.5,
    correr(f) {
      if (desmontado) return;
      if (s >= COMPRIMENTO - 0.5 && modo !== "corrida") { f(); return; }
      if (o.leve()) { parar(); modo = "parado"; s = COMPRIMENTO; alvo = s; pintar(); f(); return; }
      o.tocar("ziper");
      ir(COMPRIMENTO, Math.max(220, 780 * (1 - s / COMPRIMENTO)), f); // proporcional ao trilho que falta (do começo, ~0,8 s)
    },
    subir() {
      if (desmontado) return;
      if (o.leve()) { parar(); modo = "parado"; s = 0; alvo = 0; pintar(); return; }
      o.tocar("ziperSobe");
      ir(0, Math.max(150, 380 * (s / COMPRIMENTO)), null);
    },
    desmontar() { desmontado = true; parar(); aoFim = null; }, // o objeto saiu (outro fichário, ou a tela): quem esperava a corrida NÃO continua (a abertura ficaria pendente e abriria o fichário errado); a tela confere a geração
  };
}

// O fichário ABERTO como objeto 3D enquanto está inclinado: as duas capas com espessura (couro por fora, forro por dentro), a dobra da lombada com as argolas de pé, e um bloco de folhas com espessura embaixo de cada folha à vista.
// Tudo isto SÓ existe enquanto o livro está inclinado: `montarLivro3d` cria os nós ao começar o giro e `desmontar` os tira ao assentar (parado, o custo é zero: nem nó, nem camada). Nada aqui anima; o giro é o do livro.
//
// A geometria (px do livro, o plano das folhas é z = 0 e a câmera está em +z):
//  - as folhas ficam onde sempre estiveram (z = 0, intactas: parado não muda um pixel);
//  - o bloco de folhas desce de z = 0 a z = -S (quatro paredes por folha, com as linhas das folhas na mesma profundidade em todas, então as quinas casam);
//  - a capa de dentro fica em z = -S e a de fora em z = -S - T, com as quatro paredes de couro entre elas. A placa inteira é ampliada por (P + S) / P: o plano recuado, visto com a perspectiva do livro (P), cai no mesmo retângulo
//    de quando o livro está parado, então ligar e desligar o 3D não dá salto de escala;
//  - as argolas são arcos de pé (no plano x-z) sobre a dobra, a cada ~64 px da lombada.
// Na janela estreita (uma folha) a capa da frente está dobrada para trás: a placa é duas vezes mais grossa e, por trás, mostra o forro dela.
// Modo leve e "reduzir movimento": só as duas capas finas (o couro por fora e o plano de dentro), sem paredes nem argolas.
//
// A mesma construção serve à abertura e ao fechamento: com `capa`, a placa que abre ganha a mesma espessura e gira presa na lombada (eixo no meio do bloco de folhas) da frente, por cima da folha da direita, até ficar embaixo da
// folha da esquerda, onde é a capa esquerda do aberto (no estreito, dobrada para trás). A tela monta isto com o livro em perspectiva parada e o desmonta no fim: de frente, o livro com o 3D e sem ele são o mesmo quadro.

import { el } from "./dom";
import { arteDaFrente, arteDoVerso } from "./fichario-capa";

/** A perspectiva do livro inclinado (a mesma de `cssAberto`, na tela). */
export const PERSPECTIVA_DO_ABERTO = 2600;

export interface Medidas3d {
  /** A altura do bloco de folhas, em px. */
  readonly pilha: number;
  /** A espessura de uma capa, em px. */
  readonly capa: number;
  /** O quanto a placa de capas é ampliada para cair no mesmo retângulo do livro parado. */
  readonly escala: number;
  /** As folhas do bloco: quantas linhas na altura da pilha (poucas, para as linhas nunca virarem borrão). */
  readonly folhas: number;
}

/** Os tamanhos do objeto a partir da altura da folha (px). Proporcional ao fechado: ele tem 11% da altura de espessura, aqui cada metade tem ~4,6% de folhas e cada capa ~1,4%. */
export function medidasDoLivro3d(alturaDaFolha: number, leve: boolean): Medidas3d {
  const a = Number.isFinite(alturaDaFolha) && alturaDaFolha > 0 ? alturaDaFolha : 400;
  const pilha = leve ? 2 : Math.round(Math.min(30, Math.max(10, a * 0.046)));
  const capa = leve ? 2 : Math.round(Math.min(11, Math.max(4, a * 0.014)));
  return { pilha, capa, escala: (PERSPECTIVA_DO_ABERTO + pilha) / PERSPECTIVA_DO_ABERTO, folhas: Math.max(5, Math.round(pilha / 2.4)) };
}

/** As folhas do bloco (largura e tom, em % da pilha), sempre a mesma sequência: o bloco é o mesmo objeto toda vez. Os tons seguem o fundo do maço do objeto fechado. */
function folhasDaPilha(n: number): { x: number; w: number; tom: number }[] {
  let semente = 11;
  const quase = (): number => { semente = (semente * 48271) % 2147483647; return semente / 2147483647; };
  const pesos = Array.from({ length: n }, () => 0.9 + quase() * 0.2);
  const soma = pesos.reduce((a, b) => a + b, 0);
  let x = 0;
  return pesos.map((p) => { const w = (p / soma) * 100; const f = { x, w, tom: Math.round(18 + quase() * 7) }; x += w; return f; });
}

/** O fundo do bloco para uma direção de profundidade (`dir` aponta da capa de dentro para a folha de cima): folhas de tom próprio com uma linha fina entre elas e a sombra junto da capa. */
export function fundoDaPilha(dir: string, n: number): string {
  const ps: string[] = [];
  for (const f of folhasDaPilha(n)) {
    const linha = Math.min(0.9, f.w * 0.3);
    const fim = f.x + f.w - linha;
    ps.push(`color-mix(in srgb, var(--barra-texto) ${f.tom}%, var(--barra-fundo)) ${f.x.toFixed(2)}% ${fim.toFixed(2)}%`, `rgba(8, 3, 16, .55) ${fim.toFixed(2)}% ${(f.x + f.w).toFixed(2)}%`);
  }
  return `linear-gradient(${dir}, rgba(6, 2, 12, .5), rgba(6, 2, 12, .12) 14%, transparent 30%), linear-gradient(${dir}, ${ps.join(", ")})`;
}

/** A capa que abre e fecha: a mesma placa de couro com espessura, presa na lombada, que gira da frente (por cima da folha da direita) até ficar sob a folha da esquerda como a capa esquerda do aberto (ou dobrada para trás, no estreito). */
export interface CapaGiratoria {
  readonly no: HTMLElement;
  /** O `transform` da capa com `p` de 0 (fechada, sobre a folha da direita) a 1 (aberta, assentada embaixo): sempre a mesma lista de funções, para o WAAPI interpolar função a função. */
  pose(p: number): string;
  /** A folha da esquerda e as paredes do bloco dela: somem enquanto a capa passa por cima e voltam depois que ela assenta (nada atravessa o bloco). Vazio no estreito. */
  readonly esquerda: readonly HTMLElement[];
  readonly largo: boolean;
}

export interface Livro3d {
  /** Tira todos os nós (e o que mais o 3D pôs no livro). Seguro de chamar de novo. */
  desmontar(): void;
  /** Só com `capa` nas opções. */
  readonly capa: CapaGiratoria | null;
  /** O giro de agora do livro (graus): as argolas de pé só aparecem quando ele está de fato inclinado (de frente são uma linha de 1 px de lado, e a dobra já desenha o anel achatado). */
  angulos(rx: number, ry: number): void;
}

export interface OpcoesDoLivro3d {
  readonly leve: boolean;
  /** O nome do fichário, gravado na capa da frente (vista por trás, no largo). */
  readonly nome: string;
  /** Monta também a capa que gira (abertura e fechamento do fichário). */
  readonly capa?: boolean;
  /** A frente vestida (spec 057); ausente = a arte de sempre. */
  readonly frente?: () => HTMLElement;
}

/** O grão do couro num filho estático (ver .fich-grao no CSS). */
const grao = (): HTMLElement => el("i", "fich-grao");
const no = (classe: string, estilo = "", filhos: readonly Node[] = []): HTMLElement => {
  const n = el("div", classe, undefined, filhos);
  if (estilo !== "") n.style.cssText = estilo;
  return n;
};

/**
 * Monta o objeto 3D dentro do livro (`.fich-livro`) e devolve quem o desmonta. O livro tem de estar com `inclinado` e com o `transform` de perspectiva já aplicado no mesmo quadro (a ampliação da placa só se
 * cancela com a perspectiva). Mede o livro e as folhas uma vez, aqui; nada é medido por quadro.
 */
export function montarLivro3d(livro: HTMLElement, opcoes: OpcoesDoLivro3d): Livro3d {
  const frente = opcoes.frente ?? arteDaFrente;
  const folhasNo = [...livro.querySelectorAll<HTMLElement>(":scope > .fich-folha")];
  const lombada = livro.querySelector<HTMLElement>(":scope > .fich-lombada");
  const largo = folhasNo.length >= 2;
  const W = livro.clientWidth, H = livro.clientHeight; // a caixa de padding: onde os filhos absolutos se medem
  const alturaFolha = folhasNo[0]?.offsetHeight ?? H;
  const m = medidasDoLivro3d(alturaFolha, opcoes.leve);
  const { pilha: S, capa: T } = m;
  const espessura = largo ? T : T * 2; // estreito: a capa da frente dobrada para trás dobra a espessura
  const raiz = el("div", "l3");
  raiz.setAttribute("aria-hidden", "true");
  if (opcoes.leve) raiz.classList.add("l3-leve");
  raiz.style.setProperty("--l3-s", `${S}px`);
  raiz.style.setProperty("--l3-t", `${espessura}px`);

  // ---- as capas: a placa fica 1 px além da caixa de padding (a borda do livro) e é ampliada pela escala; o centro dela é o do livro
  const Wb = W + 2, Hb = H + 2;
  const placa = no("l3-placa", `left:-1px;top:-1px;width:${Wb}px;height:${Hb}px;transform:scale(${m.escala.toFixed(5)})`);
  const dobra = lombada === null ? null : no("l3-dobra", `left:${lombada.offsetLeft}px;top:${lombada.offsetTop}px;width:${lombada.offsetWidth}px;height:${lombada.offsetHeight}px`);
  const dentro = no("l3-dentro", `transform:translateZ(${-S}px)`, dobra === null ? [] : [dobra]);
  const fora = no("l3-fora", `transform:translateZ(${-S - espessura}px) rotateY(180deg)`, [grao()]);
  // por fora, visto de trás: o lado esquerdo do plano (girado 180°) é a capa de trás do livro (o selo do verso); o direito, a da frente (medalhão e cantoneiras, a mesma arte do fechado). Estreito: o forro da capa da frente dobrada (o selo)
  if (largo) fora.append(no("l3-meia de-tras", "", [arteDoVerso()]), no("l3-meia de-frente", "", [frente()]));
  else fora.append(no("l3-forro", "", [arteDoVerso()]));
  placa.append(dentro, fora);
  if (!opcoes.leve) {
    const z = `translateZ(${-S - espessura}px)`;
    placa.append(
      no("l3-parede cima", `left:0;top:0;width:${Wb}px;height:${espessura}px;transform-origin:0 0;transform:${z} rotateX(90deg)`),
      no("l3-parede baixo", `left:0;top:${Hb - espessura}px;width:${Wb}px;height:${espessura}px;transform-origin:0 100%;transform:${z} rotateX(-90deg)`),
      no("l3-parede esq", `left:0;top:0;width:${espessura}px;height:${Hb}px;transform-origin:0 0;transform:${z} rotateY(-90deg)`),
      no("l3-parede dir", `left:${Wb - espessura}px;top:0;width:${espessura}px;height:${Hb}px;transform-origin:100% 0;transform:${z} rotateY(90deg)`),
    );
  }
  raiz.append(placa);

  const esquerda: HTMLElement[] = [];
  // ---- o bloco de folhas embaixo de cada folha à vista: quatro paredes que descem de z = 0 até a capa de dentro, com as linhas das folhas na mesma profundidade em todas
  if (!opcoes.leve) {
    const z = `translateZ(${-S}px)`;
    for (const [indice, f] of folhasNo.entries()) {
      const x = f.offsetLeft, y = f.offsetTop, w = f.offsetWidth, h = f.offsetHeight;
      const parede = (lado: string, estilo: string, dir: string): HTMLElement => { const p = no(`l3-pilha ${lado}`, estilo); p.style.backgroundImage = fundoDaPilha(dir, m.folhas); if (largo && indice === 0) esquerda.push(p); return p; };
      raiz.append(
        parede("cima", `left:${x}px;top:${y}px;width:${w}px;height:${S}px;transform-origin:0 0;transform:${z} rotateX(90deg)`, "to bottom"),
        parede("baixo", `left:${x}px;top:${y + h - S}px;width:${w}px;height:${S}px;transform-origin:0 100%;transform:${z} rotateX(-90deg)`, "to top"),
        parede("esq", `left:${x}px;top:${y}px;width:${S}px;height:${h}px;transform-origin:0 0;transform:${z} rotateY(-90deg)`, "to right"),
        parede("dir", `left:${x + w - S}px;top:${y}px;width:${S}px;height:${h}px;transform-origin:100% 0;transform:${z} rotateY(90deg)`, "to left"),
      );
    }
  }

  // ---- as argolas: arcos de pé (no plano x-z) sobre a dobra, de z = -S até um pouco acima das folhas
  const aneis: HTMLElement[] = [];
  if (!opcoes.leve && lombada !== null) {
    const cx = lombada.offsetLeft + lombada.offsetWidth / 2;
    const largura = Math.min(lombada.offsetWidth * 0.86, 40);
    const altura = Math.round(S * 1.55);
    const n = Math.max(3, Math.min(9, Math.round(lombada.offsetHeight / 96)));
    for (let i = 0; i < n; i++) {
      const y = lombada.offsetTop + (lombada.offsetHeight * (i + 0.5)) / n;
      const anel = no("l3-anel", `left:${(cx - largura / 2).toFixed(1)}px;top:${(y - 1.5).toFixed(1)}px;width:${largura.toFixed(1)}px;height:${altura}px;transform:translateZ(${-S}px) rotateX(90deg)`);
      aneis.push(anel); raiz.append(anel);
    }
  }

  // ---- a capa que gira: a placa de couro (face de fora igual à da capa que voa, forro e quatro paredes) do tamanho da folha da direita, presa na lombada; o eixo passa pelo meio do bloco de folhas (z = -S / 2), então ela
  // sai de cima da folha (z de 0 a T) e chega embaixo (z de -S - T a -S), no volume da capa de dentro. Vai dentro de um grupo reduzido pela perspectiva da face de fora (z = T): fechada, cai no mesmo retângulo da capa que voa.
  let capa: CapaGiratoria | null = null;
  const alvo = folhasNo[folhasNo.length - 1];
  if (opcoes.capa === true && !opcoes.leve && alvo !== undefined) {
    const fx = alvo.offsetLeft, fy = alvo.offsetTop, fw = alvo.offsetWidth, fh = alvo.offsetHeight;
    const h = lombada === null ? fx : lombada.offsetLeft + lombada.offsetWidth / 2; // o eixo: o meio da lombada
    const desloca = largo ? 0 : 2 * fx + fw - 2 * h; // estreito: depois de girar 180° ela aterrissa ao lado de fora; este deslocamento a leva para trás do livro (dobrada)
    const k = (PERSPECTIVA_DO_ABERTO - T) / PERSPECTIVA_DO_ABERTO;
    const comp = no("l3-capa-comp", `transform:scale(${k.toFixed(5)})`);
    const placaGira = no("l3-capa", `left:${fx}px;top:${fy}px;width:${fw}px;height:${fh}px;transform-origin:${(h - fx).toFixed(1)}px 50% ${(-S / 2).toFixed(1)}px`);
    const fora3 = no("l3-capa-fora", `transform:translateZ(${T}px)`, [grao(), frente()]);
    fora3.setAttribute("aria-hidden", "true");
    placaGira.append(
      no("l3-capa-forro", "transform:rotateY(180deg)"), fora3,
      no("l3-parede cima", `left:0;top:0;width:${fw}px;height:${T}px;transform-origin:0 0;transform:rotateX(90deg)`),
      no("l3-parede baixo", `left:0;top:${fh - T}px;width:${fw}px;height:${T}px;transform-origin:0 100%;transform:rotateX(-90deg)`),
      no("l3-parede esq", `left:0;top:0;width:${T}px;height:${fh}px;transform-origin:0 0;transform:rotateY(-90deg)`),
      no("l3-parede dir", `left:${fw - T}px;top:0;width:${T}px;height:${fh}px;transform-origin:100% 0;transform:rotateY(90deg)`),
    );
    comp.append(placaGira);
    raiz.append(comp);
    const pose = (p: number): string => (largo ? `rotateY(${(-180 * p).toFixed(2)}deg)` : `translateX(${(desloca * p).toFixed(2)}px) rotateY(${(-180 * p).toFixed(2)}deg)`);
    placaGira.style.transform = pose(0);
    capa = { no: placaGira, pose, esquerda: largo && folhasNo[0] !== undefined ? [folhasNo[0], ...esquerda] : [], largo };
  }

  livro.append(raiz);
  livro.classList.add("com-3d");
  if (opcoes.leve) livro.classList.add("com-3d-leve");
  let vivo = true;
  return {
    capa,
    angulos(rx, ry) {
      if (!vivo) return;
      const o = Math.min(1, (Math.abs(rx) + Math.abs(ry)) / 14).toFixed(2);
      for (const a of aneis) if (a.style.opacity !== o) a.style.opacity = o;
    },
    desmontar() {
      if (!vivo) return;
      vivo = false;
      raiz.remove();
      livro.classList.remove("com-3d", "com-3d-leve");
    },
  };
}


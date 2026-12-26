// Motor de layout do palco das lives na casca (CONTRATO-INTERFACE 3.22). Puro: sem DOM, sem ponte, sem relógio.
// A página manda no layout e o app só desenha o vídeo (Ui/Web/PalcoDaPonte.cs valida e converte). Aqui tudo está em px CSS, com a origem no canto do palco.
// Cada peça recebe uma célula; o vídeo usa a proporção real e a barra de controles fica EMBAIXO, fora do vídeo (a janela nativa fica por cima da página: o que se sobrepuser a ela some).

export const MAX_PECAS = 4;
export const GAP = 6;
/** Altura da barra embaixo de cada peça: os alvos de 32 px mais o respiro. */
export const BARRA = 40;
export const ASPECTO = 16 / 9;
/** Distância das miniaturas da Janelinha até a borda do VÍDEO em foco (não do palco). */
export const MARGEM_JANELINHA = 12;
const FAIXA_DO_FOCO = 0.25;
const MINIATURA_MIN = 160;
const MINIATURA_FRACAO = 0.26;
/** Peça "pequena" (o app troca o `scale` do mpv para bilinear): vídeo de até 1000 px de largura no aparelho. */
const LIMITE_PEQUENA_PX = 1000;

export type Preset = "cheio" | "lado" | "foco" | "grade" | "janelinha";
export type PresetOuAuto = Preset | "auto";

export interface Retangulo { readonly x: number; readonly y: number; readonly w: number; readonly h: number }
export interface Tamanho { readonly w: number; readonly h: number }

export interface EntradaLayout {
  /** Lives na ordem do palco. Passam só as `MAX_PECAS` primeiras (o resto vai em `excedentes`). */
  readonly ids: readonly string[];
  readonly preset: PresetOuAuto;
  /** Peça grande do Foco e da Janelinha; fora da lista cai na primeira. */
  readonly foco: string | null;
  /** Largura/altura do vídeo de cada live; sem dado (ou inválido) vale 16:9. */
  readonly proporcoes?: Readonly<Record<string, number>>;
  /** 0 = sem barra (tela cheia: os controles são a janela por cima). */
  readonly barra?: number;
}

export interface PecaLayout {
  readonly id: string;
  /** Retângulo do vídeo (o que o mpv pinta), já alinhado aos pixels do aparelho. */
  readonly x: number;
  readonly y: number;
  readonly w: number;
  readonly h: number;
  /** Altura da barra desta peça, logo abaixo do vídeo (0 na tela cheia e nas miniaturas da Janelinha). */
  readonly barra: number;
  /** Ordem de empilhamento; só a Janelinha tem peças sobrepostas (a pequena fica por cima). */
  readonly z: number;
  readonly pequena: boolean;
}

export interface ResultadoLayout {
  readonly preset: Preset;
  readonly foco: string | null;
  readonly pecas: readonly PecaLayout[];
  /** Lives além do máximo: ficam fora do palco (a página avisa). */
  readonly excedentes: readonly string[];
}

export function presetAutomatico(n: number): Preset {
  return n <= 1 ? "cheio" : n === 2 ? "lado" : n === 3 ? "foco" : "grade";
}

/** Presets que fazem sentido para `n` peças (a barra do topo só oferece estes). Com 0 ou 1 live só existe o Cheio. */
export function presetsValidos(n: number): readonly Preset[] {
  if (n <= 1) return ["cheio"];
  if (n === 2) return ["lado", "foco", "grade", "janelinha"];
  return ["foco", "grade", "janelinha"];
}

function aspectoDe(id: string, proporcoes: Readonly<Record<string, number>> | undefined): number {
  const v = proporcoes?.[id];
  // proporção absurda (vídeo corrompido, 0, NaN) volta ao 16:9 em vez de estragar o layout inteiro
  return typeof v === "number" && Number.isFinite(v) && v >= 0.2 && v <= 6 ? v : ASPECTO;
}

export function alinhar(v: number, dpr: number): number { return Math.round(v * dpr) / dpr; }

/** Maior vídeo de proporção `asp` que cabe na célula `cw x ch` com a barra embaixo. */
export function tamanhoDoVideo(cw: number, ch: number, asp: number, barra: number): Tamanho {
  let w = cw;
  let h = w / asp;
  if (h + barra > ch) { h = ch - barra; w = h * asp; }
  if (!(w > 0) || !(h > 0)) return { w: 0, h: 0 };
  return { w, h };
}

/** Centraliza o bloco vídeo + barra na célula e alinha as bordas do vídeo aos pixels do aparelho. */
function encaixar(cel: Retangulo, asp: number, barra: number, dpr: number): Retangulo {
  const t = tamanhoDoVideo(cel.w, cel.h, asp, barra);
  if (t.w <= 0) return { x: cel.x, y: cel.y, w: 0, h: 0 };
  const x = cel.x + (cel.w - t.w) / 2;
  const y = cel.y + (cel.h - (t.h + barra)) / 2;
  const l = alinhar(x, dpr);
  const t0 = alinhar(y, dpr);
  return { x: l, y: t0, w: alinhar(x + t.w, dpr) - l, h: alinhar(y + t.h, dpr) - t0 };
}

const soma = (valores: readonly number[]): number => valores.reduce((a, b) => a + b, 0);

/**
 * Lado a lado e Grade: acha a divisão em colunas com a maior área de vídeo e depois junta os vídeos (sem a sobra de cada célula entre eles), centralizando o conjunto.
 * Sem isso, em 21:9 e 32:9 duas lives ficavam com um vão no meio.
 */
function celulasDaGrade(asps: readonly number[], W: number, H: number, barra: number): Retangulo[] {
  const n = asps.length;
  let melhor: { c: number; r: number; cw: number; ch: number; a: number } | null = null;
  for (let c = 1; c <= n; c++) {
    const r = Math.ceil(n / c);
    const cw = (W - (c - 1) * GAP) / c;
    const ch = (H - (r - 1) * GAP) / r;
    let a = 0;
    for (const asp of asps) { const t = tamanhoDoVideo(cw, ch, asp, barra); a += t.w * t.h; }
    if (!melhor || a > melhor.a + 1e-6) melhor = { c, r, cw, ch, a };
  }
  if (!melhor) return [];
  const m = melhor;
  const linhas = Array.from({ length: m.r }, (_, i) => asps.slice(i * m.c, (i + 1) * m.c).map((asp) => tamanhoDoVideo(m.cw, m.ch, asp, barra)));
  const alturas = linhas.map((l) => Math.max(...l.map((t) => t.h)) + barra);
  let y = (H - (soma(alturas) + GAP * (m.r - 1))) / 2;
  const cels: Retangulo[] = [];
  linhas.forEach((linha, i) => {
    let x = (W - (soma(linha.map((t) => t.w)) + GAP * (linha.length - 1))) / 2;
    for (const t of linha) { cels.push({ x, y, w: t.w, h: alturas[i]! }); x += t.w + GAP; }
    y += alturas[i]! + GAP;
  });
  return cels;
}

/** Foco: uma grande e as outras numa faixa (embaixo ou ao lado, o que der o maior vídeo grande), com a faixa encostada no vídeo grande. */
function celulasDoFoco(asps: readonly number[], W: number, H: number, aspFoco: number, barra: number): { principal: Retangulo; outras: Retangulo[] } {
  const m = asps.length;
  const tb = H * FAIXA_DO_FOCO;
  const tr = W * FAIXA_DO_FOCO;
  const ab = tamanhoDoVideo(W, H - tb - GAP, aspFoco, barra);
  const ar = tamanhoDoVideo(W - tr - GAP, H, aspFoco, barra);
  if (ab.w * ab.h >= ar.w * ar.h) {
    const cw = (W - (m - 1) * GAP) / m;
    const tam = asps.map((a) => tamanhoDoVideo(cw, tb, a, barra));
    const altura = Math.max(0, ...tam.map((t) => t.h)) + barra;
    const y = (H - (ab.h + barra + GAP + altura)) / 2;
    let x = (W - (soma(tam.map((t) => t.w)) + GAP * (m - 1))) / 2;
    const outras = tam.map((t) => { const c = { x, y: y + ab.h + barra + GAP, w: t.w, h: altura }; x += t.w + GAP; return c; });
    return { principal: { x: (W - ab.w) / 2, y, w: ab.w, h: ab.h + barra }, outras };
  }
  const ch = (H - (m - 1) * GAP) / m;
  const tam = asps.map((a) => tamanhoDoVideo(tr, ch, a, barra));
  const largura = Math.max(0, ...tam.map((t) => t.w));
  const x = (W - (ar.w + GAP + largura)) / 2;
  let y = (H - (soma(tam.map((t) => t.h + barra)) + GAP * (m - 1))) / 2;
  const outras = tam.map((t) => { const c = { x: x + ar.w + GAP, y, w: largura, h: t.h + barra }; y += t.h + barra + GAP; return c; });
  return { principal: { x, y: (H - (ar.h + barra)) / 2, w: ar.w, h: ar.h + barra }, outras };
}

function montar(id: string, cel: Retangulo, asp: number, barra: number, dpr: number, z: number): PecaLayout {
  const v = encaixar(cel, asp, barra, dpr);
  return { id, x: v.x, y: v.y, w: v.w, h: v.h, barra, z, pequena: v.w * dpr <= LIMITE_PEQUENA_PX };
}

/**
 * Calcula o palco. `palco` é a área livre da página em px CSS; `dpr` o `devicePixelRatio` (só alinha as bordas).
 * Palco vazio, inválido ou sem peça devolve lista vazia; mais de `MAX_PECAS` lives: as primeiras ficam, as outras vão em `excedentes`.
 */
export function calcularLayout(entrada: EntradaLayout, palco: Tamanho, dpr: number): ResultadoLayout {
  const W = palco.w;
  const H = palco.h;
  const ids = entrada.ids.slice(0, MAX_PECAS);
  const excedentes = entrada.ids.slice(MAX_PECAS);
  const n = ids.length;
  const barra = entrada.barra ?? BARRA;
  const d = Number.isFinite(dpr) && dpr > 0 ? dpr : 1;
  const primeiro = ids[0];
  if (primeiro === undefined || !Number.isFinite(W) || !Number.isFinite(H) || !(W > 0) || !(H > 0)) {
    return { preset: "cheio", foco: null, pecas: [], excedentes };
  }

  const pedido = entrada.preset === "auto" ? presetAutomatico(n) : entrada.preset;
  // preset que não serve para este número de lives (Cheio com 3, Lado a lado com 4) volta ao automático
  const preset: Preset = presetsValidos(n).includes(pedido) ? pedido : presetAutomatico(n);
  const foco = entrada.foco !== null && ids.includes(entrada.foco) ? entrada.foco : primeiro;
  const asp = (id: string): number => aspectoDe(id, entrada.proporcoes);
  const pecas: PecaLayout[] = [];
  const inteiro: Retangulo = { x: 0, y: 0, w: W, h: H };

  if (preset === "cheio") {
    pecas.push(montar(primeiro, inteiro, asp(primeiro), barra, d, 0));
  } else if (preset === "lado" || preset === "grade") {
    const cels = celulasDaGrade(ids.map(asp), W, H, barra);
    ids.forEach((id, i) => { const c = cels[i]; if (c) pecas.push(montar(id, c, asp(id), barra, d, i)); });
  } else if (preset === "foco") {
    const outras = ids.filter((x) => x !== foco);
    const f = celulasDoFoco(outras.map(asp), W, H, asp(foco), barra);
    pecas.push(montar(foco, f.principal, asp(foco), barra, d, 0));
    outras.forEach((id, j) => { const c = f.outras[j]; if (c) pecas.push(montar(id, c, asp(id), barra, d, j + 1)); });
  } else {
    // Janelinha: a grande ocupa o palco; as miniaturas ficam presas ao canto de BAIXO À DIREITA do VÍDEO em foco (a área real, com a proporção),
    // não ao do palco. Elas não têm barra: ela ficaria por baixo do vídeo grande, que é uma janela nativa por cima da página.
    const grande = montar(foco, inteiro, asp(foco), barra, d, 0);
    pecas.push(grande);
    const resto = ids.filter((x) => x !== foco);
    const k = resto.length;
    if (grande.w > 0 && k > 0) {
      const mg = MARGEM_JANELINHA;
      const largura = Math.max(0, Math.min(Math.max(MINIATURA_MIN, grande.w * MINIATURA_FRACAO), (grande.w - mg * (k + 1)) / k));
      let direita = grande.x + grande.w - mg;
      const fundo = grande.y + grande.h - mg;
      resto.forEach((id, j) => {
        const a = asp(id);
        // a miniatura também tem que caber na altura do vídeo em foco
        const w = Math.min(largura, Math.max(0, (grande.h - 2 * mg) * a));
        const cel: Retangulo = { x: direita - w, y: fundo - w / a, w, h: w / a };
        direita -= w + mg;
        if (w > 0) pecas.push(montar(id, cel, a, 0, d, j + 1));
      });
    }
  }
  return { preset, foco, pecas, excedentes };
}

export interface PecaDaMensagem { readonly id: string; readonly x: number; readonly y: number; readonly w: number; readonly h: number; readonly pequena: boolean }

/** `palco.layout` sem o `n` (quem envia numera). `palco` é a página inteira e as peças são relativas a ela: o app não sabe onde o palco começa. */
export interface MensagemDeLayout {
  readonly preset: Preset;
  readonly palco: Tamanho;
  readonly pecas: readonly PecaDaMensagem[];
}

/** A lista vai na ordem de empilhamento (a primeira é a de baixo). `comVideo` diz quem tem vídeo agora: as outras mostram a página no lugar. */
export function paraMensagem(r: ResultadoLayout, origem: { readonly x: number; readonly y: number }, pagina: Tamanho, dpr: number, comVideo: (id: string) => boolean): MensagemDeLayout {
  const d = Number.isFinite(dpr) && dpr > 0 ? dpr : 1;
  const pecas = [...r.pecas].sort((a, b) => a.z - b.z).filter((p) => p.w > 0 && p.h > 0 && comVideo(p.id)).map((p) => {
    const x = Math.max(0, alinhar(origem.x + p.x, d));
    const y = Math.max(0, alinhar(origem.y + p.y, d));
    const w = Math.min(pagina.w, alinhar(origem.x + p.x + p.w, d)) - x;
    const h = Math.min(pagina.h, alinhar(origem.y + p.y + p.h, d)) - y;
    return { id: p.id, x, y, w, h, pequena: p.pequena };
  }).filter((p) => p.w > 0 && p.h > 0);
  return { preset: r.preset, palco: { w: pagina.w, h: pagina.h }, pecas };
}

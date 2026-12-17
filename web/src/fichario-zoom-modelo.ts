// A conta do zoom da carta em ênfase, sem DOM (testável em Node): onde a carta fica ao ampliar para o ponto do cursor, até onde se pode arrastar, a suavização por quadro e quando a reserva (sem motor) troca para a imagem nítida.
// A tela só aplica o que sai daqui. O teto do zoom é o menor entre o que cabe na tela (a carta inteira, com o que a arte põe para fora da moldura) e o que a arte aguenta sem esticar (`zoomNitido`); sem o teto (`max` omitido) vale `ZOOM_MAX`.
// Também a conta da inspeção pelas bordas (`naBorda`, `giroDaMao`): onde a mão pega a carta e quanto ela gira.

export const ZOOM_MIN = 1;
export const ZOOM_MAX = 2;
/** O teto do zoom enquanto a tela ainda não mediu a carta. */
export const ZOOM_TETO = 2.6;
/** O zoom do duplo clique e do botão (limitado pelo teto da carta). */
export const ZOOM_DUPLO = 2;
/** Abaixo disto ampliar não mostra nada que se veja: o zoom some (botão, roda, duplo clique, pinça e a dica dele). */
export const ZOOM_MIN_UTIL = 1.05;
/** Acima disto (e assentado) a carta viva dá lugar à imagem parada de alta resolução; abaixo de `ZOOM_VOLTA` o motor vivo volta (a folga evita o vai e vem na borda). */
export const ZOOM_NITIDO = 1.3;
export const ZOOM_VOLTA = 1.15;
/** A largura (px) da imagem nítida: a arte do pacote não tem mais pixels que isto. */
export const LARGURA_NITIDA = 1000;

/** Onde a carta está: o zoom e o deslocamento (px) do centro dela em relação ao centro que ela tem ajustada. */
export interface Vista { readonly s: number; readonly x: number; readonly y: number }

export const VISTA_AJUSTADA: Vista = { s: 1, x: 0, y: 0 };

export const limitar = (v: number, min: number, max: number): number => Math.max(min, Math.min(max, v));

export function zoomLimitado(s: number, max: number = ZOOM_MAX): number {
  return Number.isFinite(s) ? limitar(s, ZOOM_MIN, Math.max(ZOOM_MIN, max)) : ZOOM_MIN;
}

/**
 * O maior zoom em que a arte ainda não estica: `largura da arte / largura da carta em pixels FÍSICOS`, nunca abaixo de 1 (o ajuste). `larguraDaArte` (px da arte do pacote) e `larguraNaTela` (px CSS da carta ajustada) vêm de fora;
 * `dpr` é o `devicePixelRatio`. Sem medida, não limita.
 */
export function zoomNitido(larguraDaArte: number, larguraNaTela: number, dpr: number): number {
  if (!(larguraDaArte > 0) || !(larguraNaTela > 0)) return Number.POSITIVE_INFINITY;
  return Math.max(1, larguraDaArte / (larguraNaTela * (dpr > 0 ? dpr : 1)));
}

/** O que a arte põe para fora da moldura da carta (as orelhas, o cabelo solto), em fração do tamanho da carta de cada lado. */
export interface Transbordo { readonly t: number; readonly b: number; readonly l: number; readonly r: number }
export const SEM_TRANSBORDO: Transbordo = { t: 0, b: 0, l: 0, r: 0 };

/** A caixa da carta mais o que ela põe para fora (px, no zoom 1). */
export const caixaComTransbordo = (cartaW: number, cartaH: number, f: Transbordo = SEM_TRANSBORDO): { readonly w: number; readonly h: number } => ({ w: cartaW * (1 + f.l + f.r), h: cartaH * (1 + f.t + f.b) });

/** Quanto a carta anda (px, no zoom `s`) para que a caixa com o transbordo, e não só a moldura, fique no centro da tela: com orelhas em cima a carta desce. */
export const deslocamentoDoTransbordo = (cartaW: number, cartaH: number, s: number, f: Transbordo = SEM_TRANSBORDO): { readonly x: number; readonly y: number } => ({ x: 0 - s * cartaW * (f.r - f.l) / 2, y: 0 - s * cartaH * (f.b - f.t) / 2 });

/**
 * O maior zoom em que a carta INTEIRA ainda cabe no espaço livre: "contain", sempre com a proporção da carta. Nunca menos que 1 (o ajuste). `fora` (opcional) soma o que a arte põe para fora da moldura (as orelhas): quem
 * chama decide se o conta ou se amplia só pelo corpo e deixa isso passar da borda, cortado só enquanto ampliada.
 */
export function zoomQueCabe(cartaW: number, cartaH: number, quadroW: number, quadroH: number, fora: Transbordo = SEM_TRANSBORDO): number {
  if (!(cartaW > 0) || !(cartaH > 0) || !(quadroW > 0) || !(quadroH > 0)) return 1;
  const c = caixaComTransbordo(cartaW, cartaH, fora);
  return Math.max(1, Math.min(quadroW / c.w, quadroH / c.h));
}

/**
 * O maior zoom em que a caixa da carta (centrada na tela de `telaW` x `telaH`) ainda deixa livre o canto de cima à esquerda, um quadrado de `canto` px onde mora o botão de sair: só passa de um lado se o outro sobra.
 * `caixaW` e `caixaH` são a caixa no zoom 1 (com a folga da inclinação). Nunca menos que 1.
 */
export function zoomSemCobrirCanto(caixaW: number, caixaH: number, telaW: number, telaH: number, canto: number): number {
  if (!(caixaW > 0) || !(caixaH > 0) || !(telaW > 0) || !(telaH > 0)) return 1;
  return Math.max(1, (telaW / 2 - canto) / (caixaW / 2), (telaH / 2 - canto) / (caixaH / 2));
}

/** O zoom "útil" do duplo clique no centro: o duplo normal, sem passar do teto da carta. */
export const zoomUtil = (max: number): number => Math.min(ZOOM_DUPLO, Math.max(ZOOM_MIN, max));

/** O novo zoom por um passo da roda (`deltaY` em px; a roda manda ±100, o trackpad passos pequenos). */
export function zoomDaRoda(s: number, deltaY: number, max: number = ZOOM_MAX): number {
  const passo = limitar(Number.isFinite(deltaY) ? deltaY : 0, -240, 240);
  return zoomLimitado(s * Math.exp(-passo * 0.0022), max);
}

/**
 * Muda o zoom para `s2` mantendo parado o ponto (`px`, `py`, em px a partir do centro da carta ajustada) que está sob o cursor ou entre os dedos:
 * a carta cresce para fora desse ponto, não do centro. O deslocamento sai preso aos limites.
 */
export function ancorar(v: Vista, s2: number, px: number, py: number, base: { readonly w: number; readonly h: number }, max: number = ZOOM_MAX): Vista {
  const s = zoomLimitado(s2, max);
  const k = v.s > 0 ? s / v.s : 1;
  return prender({ s, x: px - (px - v.x) * k, y: py - (py - v.y) * k }, base, max);
}

/** A carta ampliada nunca deixa a borda dela entrar mais que o próprio tamanho: o deslocamento máximo é metade do que ela cresceu. Ajustada, fica no centro. */
export function prender(v: Vista, base: { readonly w: number; readonly h: number }, max: number = ZOOM_MAX): Vista {
  const s = zoomLimitado(v.s, max);
  const mx = Math.max(0, base.w * (s - 1) / 2), my = Math.max(0, base.h * (s - 1) / 2);
  return { s, x: limitar(Number.isFinite(v.x) ? v.x : 0, -mx, mx), y: limitar(Number.isFinite(v.y) ? v.y : 0, -my, my) };
}

/** Um passo da suavização exponencial (independente do tempo do quadro): anda de `atual` para `alvo` com constante de tempo `tau` ms. */
export function suavizar(atual: number, alvo: number, dt: number, tau: number): number {
  if (tau <= 0) return alvo;
  return atual + (alvo - atual) * (1 - Math.exp(-Math.max(0, dt) / tau));
}

/** A pinça pede a tela cheia? `razao` é a distância dos dedos agora sobre a de quando o gesto começou (ou de quando trocou por último); `cheia` é onde a carta está. Com histerese: para entrar na tela cheia é preciso abrir `PINCA_ABRE` e para sair, fechar `PINCA_FECHA`, então a tremida dos dedos não faz a carta piscar entre as duas. */
export const PINCA_ABRE = 1.15;
export const PINCA_FECHA = 0.87;
export function pincaQuerCheia(razao: number, cheia: boolean): boolean {
  if (!Number.isFinite(razao) || razao <= 0) return cheia;
  return cheia ? razao > PINCA_FECHA : razao >= PINCA_ABRE;
}

/** Já chegou (perto o bastante para parar o laço de quadros)? */
export function assentou(a: Vista, b: Vista): boolean {
  return Math.abs(a.s - b.s) < 0.005 && Math.abs(a.x - b.x) < 0.5 && Math.abs(a.y - b.y) < 0.5;
}

/** Alterna entre ajustada e `ZOOM_DUPLO` (o duplo clique): perto de 1 amplia, ampliada volta ao ajuste. */
export function alternarZoom(s: number, max: number = ZOOM_MAX): number {
  return s > 1.15 ? ZOOM_MIN : Math.min(ZOOM_DUPLO, Math.max(ZOOM_MIN, max));
}

/** A imagem nítida deve aparecer? `jaNitida` dá a histerese: entra acima de `ZOOM_NITIDO`, só sai abaixo de `ZOOM_VOLTA`. */
export function querNitida(s: number, jaNitida: boolean): boolean {
  return jaNitida ? s > ZOOM_VOLTA : s > ZOOM_NITIDO;
}

/** A faixa externa da carta onde a mão a pega para inspecionar (a fração de cada lado). */
export const FAIXA_DA_BORDA = 0.2;
/** Até onde a inspeção inclina a carta (graus, nos dois eixos) e quanto da largura é preciso arrastar para virá-la ao verso. */
export const GIRO_MAX = 40;
export const VIRAR_ACIMA = 0.7;

/** O ponto (px da tela) está na faixa externa da carta ajustada (`base`: tamanho e centro dela)? Fora da carta, não. */
export function naBorda(x: number, y: number, base: { readonly w: number; readonly h: number; readonly cx: number; readonly cy: number }, faixa: number = FAIXA_DA_BORDA): boolean {
  if (!(base.w > 0) || !(base.h > 0)) return false;
  const u = (x - base.cx) / base.w + 0.5, v = (y - base.cy) / base.h + 0.5;
  if (u < 0 || u > 1 || v < 0 || v > 1) return false;
  return u < faixa || u > 1 - faixa || v < faixa || v > 1 - faixa;
}

/**
 * Quanto a carta gira quando a mão que a segura pela borda andou `dx` e `dy` (px): sobe de graça no começo e amortece até `GIRO_MAX` (a carta nunca passa dos ±40°). `rx` gira em torno do eixo horizontal
 * (arrastar para cima inclina o alto para trás) e `ry` em torno do vertical (arrastar para a direita leva a direita para trás), como se a mão empurrasse o lado que segura.
 */
export function giroDaMao(dx: number, dy: number, base: { readonly w: number; readonly h: number }): { readonly rx: number; readonly ry: number } {
  const f = (d: number, lado: number): number => (lado > 0 && Number.isFinite(d) ? GIRO_MAX * Math.tanh(d / (lado * 0.45)) : 0);
  return { rx: 0 - f(dy, base.h), ry: f(dx, base.w) };
}

/** A mão andou o bastante na horizontal para virar a carta ao verso (ou de volta)? */
export const passouDoLimite = (dx: number, largura: number): boolean => largura > 0 && Math.abs(dx) / largura > VIRAR_ACIMA;

/** Distância e ponto médio de dois dedos (a pinça). */
export function pinca(a: { x: number; y: number }, b: { x: number; y: number }): { d: number; mx: number; my: number } {
  return { d: Math.hypot(a.x - b.x, a.y - b.y), mx: (a.x + b.x) / 2, my: (a.y + b.y) / 2 };
}

// ---------------------------------------------------------------- o fichário fechado (objeto 3D que se gira antes de abrir)

/** Quanto o fichário fechado gira em Y quando a mão andou `dx` px: arrastar a largura inteira dá meia volta (180°), então um arrasto largo mostra o verso. */
export const giroDoFichario = (dx: number, largura: number): number => (largura > 0 && Number.isFinite(dx) ? (dx / largura) * 180 : 0);

/** Quanto o fichário fechado pode inclinar em X: o bastante para ver o topo e a base (a mão não o vira de ponta-cabeça). */
export const INCLINACAO_MAX_FICHARIO = 70;
/** O teto do zoom do fichário fechado: o objeto é CSS puro (cada face se refaz na escala), então sobe mais que a carta; a tela de alta densidade tem menos folga. */
export const ZOOM_FICHARIO = 4;
export const zoomMaximoDoFichario = (dpr: number): number => (dpr >= 2.5 ? 3 : ZOOM_FICHARIO);

/** Inclinação em X do fichário fechado (até ±`INCLINACAO_MAX_FICHARIO`, amortecida) para um arrasto vertical de `dy` px. */
export const inclinacaoDoFichario = (dy: number, altura: number): number => (altura > 0 && Number.isFinite(dy) ? 0 - INCLINACAO_MAX_FICHARIO * Math.tanh(dy / (altura * 0.8)) : 0);

/** A face em que o fichário assenta ao soltar: a capa (0°) ou o verso (180°), a mais perto do ângulo de agora (aceita ângulos fora de ±360°). */
export const faceDoFichario = (ry: number): number => (Number.isFinite(ry) ? Math.round(ry / 180) * 180 : 0);

/** A capa está à frente (vista de frente, entre -90° e 90° módulo 360)? */
export const capaAFrente = (ry: number): boolean => { const m = ((ry % 360) + 540) % 360 - 180; return Math.abs(m) <= 90; };

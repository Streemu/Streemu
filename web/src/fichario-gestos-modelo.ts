// A conta dos gestos novos do fichário, sem DOM (testável em Node): as dicas animadas da primeira vez (qual vem, o que já foi visto, mouse ou toque), a zona de borda do fichário ABERTO onde a mão o pega
// para inclinar, o limiar que separa clique de arrasto, e o giro do aberto. A tela só aplica o que sai daqui.

// ---------------------------------------------------------------- as dicas da primeira vez

export type CenaDeDica = "fechado" | "aberto" | "enfase";
export type DicaId =
  | "fechado-girar" | "fechado-zoom" | "fechado-abrir"
  | "aberto-tirar" | "aberto-girar"
  | "enfase-inclinar" | "enfase-virar" | "enfase-lupa" | "enfase-guardar";
export type Variante = "mouse" | "toque";

/** A ordem de cada cena: uma dica por vez, na ordem em que a pessoa costuma precisar. */
export const DICAS_DA_CENA: Readonly<Record<CenaDeDica, readonly DicaId[]>> = {
  fechado: ["fechado-girar", "fechado-zoom", "fechado-abrir"],
  aberto: ["aberto-tirar", "aberto-girar"],
  enfase: ["enfase-inclinar", "enfase-virar", "enfase-lupa", "enfase-guardar"],
};
export const TODAS_AS_DICAS: readonly DicaId[] = [...DICAS_DA_CENA.fechado, ...DICAS_DA_CENA.aberto, ...DICAS_DA_CENA.enfase];

/** Este PC: a lista das dicas já vistas (junto de `streemu.sfxCarta`, a outra preferência da tela). */
export const CHAVE_DICAS = "streemu.dicasFichario";

/** Lê as dicas já vistas; armazém ausente, bloqueado ou com conteúdo inválido = nenhuma vista (a dica só volta a aparecer, nunca quebra). */
export function lerVistas(armazem: Pick<Storage, "getItem"> | null): Set<DicaId> {
  try {
    const v: unknown = JSON.parse(armazem?.getItem(CHAVE_DICAS) ?? "[]");
    return new Set(Array.isArray(v) ? v.filter((x): x is DicaId => (TODAS_AS_DICAS as readonly unknown[]).includes(x)) : []);
  } catch { return new Set(); }
}
export function gravarVistas(armazem: Pick<Storage, "setItem"> | null, vistas: ReadonlySet<DicaId>): void {
  try { armazem?.setItem(CHAVE_DICAS, JSON.stringify([...vistas])); } catch { /* armazém bloqueado: vale só nesta sessão */ }
}

/** As dicas que a cena ainda tem a mostrar, na ordem. No toque, o que só o mouse faz (inclinar o aberto pela borda) não entra: o dedo vira a página. */
export function dicasPendentes(cena: CenaDeDica, vistas: ReadonlySet<DicaId>, variante: Variante): DicaId[] {
  return DICAS_DA_CENA[cena].filter((d) => !vistas.has(d) && !(variante === "toque" && d === "aberto-girar"));
}

/** O que decide se a dica pode aparecer agora (nunca na cara de quem está noutra coisa). */
export interface ContextoDeDica {
  /** A revelação de insígnia nova está aberta por cima do fichário. */
  readonly revelacaoAberta: boolean;
  /** Uma carta está voando da revelação ao bolso. */
  readonly cartaVoando: boolean;
  /** Modo leve (escolha da pessoa) ou movimento reduzido do Windows. */
  readonly leve: boolean;
  /** O app já disse como está (`sabido`) e disse que está noutra atividade (`foco`: assistindo, Cinema, jogo em tela cheia). O som desligado não conta. */
  readonly appSabido: boolean;
  readonly appPedeSilencio: boolean;
  /** A live própria está no ar (o app diz): o tutorial não aparece em quem transmite. */
  readonly transmitindo: boolean;
}
/** Sem revelação, sem voo, sem modo leve/movimento reduzido e sem o app pedindo silêncio. Antes de o app dizer (`appSabido` falso) vale o resto (o navegador nunca diz). */
/** O app pede sossego à dica? Só quando já disse como está E está noutra atividade (assistindo, Cinema, jogo em tela cheia): o som desligado (sino) sozinho não cala a dica. */
export const appPedeSilencio = (modo: { readonly sabido: boolean; readonly foco: boolean }): boolean => modo.sabido && modo.foco;

export const dicaPermitida = (c: ContextoDeDica): boolean => !c.revelacaoAberta && !c.cartaVoando && !c.leve && !c.transmitindo && !(c.appSabido && c.appPedeSilencio);

/** Mouse ou toque: o último ponteiro que a pessoa usou manda; antes de qualquer gesto, o que o aparelho diz (`(pointer: coarse)`). */
export function varianteDoPonteiro(ultimo: string | null, grosso: boolean): Variante {
  if (ultimo === "touch") return "toque";
  if (ultimo === "mouse" || ultimo === "pen") return "mouse";
  return grosso ? "toque" : "mouse";
}

/** Os tempos das dicas (ms): a espera antes da primeira da cena, o intervalo entre uma e a próxima, quanto cada uma fica e a versão estática (modo leve). */
export const ESPERA_DA_DICA: Readonly<Record<CenaDeDica, number>> = { fechado: 1600, aberto: 1800, enfase: 1500 };
export const INTERVALO_ENTRE_DICAS = 700;
/** A dica só nasce depois de a pessoa ficar este tempo sem mexer o mouse, clicar, rolar ou digitar (ms): ela não surge no meio do uso. */
export const PAUSA_APOS_USO = 900;
export const DURACAO_DA_DICA = 3400;
export const DURACAO_DA_DICA_LEVE = 1600;

// ---------------------------------------------------------------- clique x arrasto

/** Quanto o ponteiro precisa andar para a pressão virar arrasto (abaixo disso é um clique). */
export const LIMIAR_DO_ARRASTO = 6;
export const viraArrasto = (dx: number, dy: number, limiar: number = LIMIAR_DO_ARRASTO): boolean => Number.isFinite(dx) && Number.isFinite(dy) && Math.hypot(dx, dy) >= limiar;

// ---------------------------------------------------------------- o fichário aberto inclinável pelas bordas

/** A faixa (px) da borda do livro aberto: a que fica por dentro (o couro em volta das folhas, 14 px) e o halo por fora, onde a mão também pega. O meio é das cartas. */
export const FAIXA_DO_LIVRO = 16;
export const HALO_DO_LIVRO = 18;

export interface Caixa { readonly left: number; readonly top: number; readonly right: number; readonly bottom: number }

/** O ponto (px da tela) está na borda externa do livro aberto (faixa por dentro ou halo por fora)? O miolo não é: ali a mão é das cartas. */
export function naBordaDoLivro(x: number, y: number, r: Caixa, faixa: number = FAIXA_DO_LIVRO, halo: number = HALO_DO_LIVRO): boolean {
  if (!(r.right > r.left) || !(r.bottom > r.top) || !Number.isFinite(x) || !Number.isFinite(y)) return false;
  const fora = x >= r.left - halo && x <= r.right + halo && y >= r.top - halo && y <= r.bottom + halo;
  if (!fora) return false;
  const dentro = x > r.left + faixa && x < r.right - faixa && y > r.top + faixa && y < r.bottom - faixa;
  return !dentro;
}

/** Até onde o aberto gira: em Y passa de 90° (mostra a capa por fora e o verso), em X só o bastante para ver o topo e a base. Amortecido: nunca passa do teto. */
export const GIRO_ABERTO_Y = 125;
export const GIRO_ABERTO_X = 38;
export function giroDoAberto(dx: number, dy: number, largura: number, altura: number): { readonly rx: number; readonly ry: number } {
  const f = (d: number, lado: number, teto: number): number => (lado > 0 && Number.isFinite(d) ? teto * Math.tanh(d / (lado * 0.6)) : 0);
  return { rx: 0 - f(dy, altura, GIRO_ABERTO_X), ry: f(dx, largura, GIRO_ABERTO_Y) };
}

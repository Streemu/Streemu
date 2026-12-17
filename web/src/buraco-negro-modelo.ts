// O buraco negro da Mumu brilhante, o lado das contas (o som mora em `app/Streemu/Insignias/motor/revelacao-som.js`; aqui só o que é puro e testável no Node):
// onde ele está na carta, quão perto o ponteiro está dele e o quanto cada som da carta o "puxa".

/** O centro do disco na carta (fração da largura e da altura da carta): é onde a Mumu o segura. */
export const BURACO_NEGRO_NA_CARTA = { x: 0.5, y: 0.52 } as const;

/** Raio (em larguras da carta) até onde o ponteiro já o sente, e raio em que ele já está "em cima". */
const ALCANCE = 0.5, EM_CIMA = 0.04;

/**
 * Quão perto o ponteiro está do buraco negro, de 0 (longe, ou fora da carta) a 1 (em cima): uma curva suave (smoothstep) entre o alcance e o centro,
 * para o som aproximar-se sem degrau. `caixa` é a carta na tela (centro e tamanho, já com o zoom).
 */
export function proximidadeDoBuracoNegro(x: number, y: number, caixa: { readonly cx: number; readonly cy: number; readonly w: number; readonly h: number }): number {
  if (!(caixa.w > 0) || !Number.isFinite(x) || !Number.isFinite(y)) return 0;
  const bx = caixa.cx + (BURACO_NEGRO_NA_CARTA.x - 0.5) * caixa.w, by = caixa.cy + (BURACO_NEGRO_NA_CARTA.y - 0.5) * caixa.h;
  const d = Math.hypot(x - bx, y - by) / caixa.w;
  const u = Math.max(0, Math.min(1, (ALCANCE - d) / (ALCANCE - EM_CIMA)));
  return u * u * (3 - 2 * u);
}

/** O quanto cada som da carta puxa o buraco negro (0 a 1): o de apresentar a única é a puxada inteira; pegar e guardar, a maior parte; o resto da carta não o mexe. */
export function forcaDaPuxada(som: string): number {
  switch (som) {
    case "apresentarUnica": return 1;
    case "pegar": case "guardar": return 0.7;
    case "moldura": return 0.35;
    default: return 0;
  }
}

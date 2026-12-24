// As decisões puras dos botões do fichário: os atalhos de uma letra (mostrados só na dica) e o aviso de novidade do Ateliê. Sem DOM, para o teste no Node.

export type Atalho = "zoom" | "som" | "leve" | "usar" | "destacar" | "moldura";
/** Onde a pessoa está: o fichário fechado, o aberto ou a insígnia ampliada. */
export type CenaDoAtalho = "fechado" | "aberto" | "insignia";

const LETRAS: Readonly<Record<CenaDoAtalho, Readonly<Record<string, Atalho>>>> = {
  fechado: { z: "zoom", s: "som", l: "leve" },
  aberto: { s: "som", l: "leve" },
  insignia: { u: "usar", d: "destacar", m: "moldura", z: "zoom", s: "som", l: "leve" },
};

export interface TeclaDoAtalho {
  readonly key: string;
  readonly ctrlKey: boolean;
  readonly altKey: boolean;
  readonly metaKey: boolean;
  readonly repeat: boolean;
  readonly defaultPrevented: boolean;
}

/** Qual atalho a tecla pede; nulo com Ctrl, Alt ou Meta, tecla segurada, já tratada, num campo de texto ou com uma camada por cima (Ateliê, embrulho, guia, revelação). */
export function atalhoDe(cena: CenaDoAtalho, e: TeclaDoAtalho, onde: { readonly campo: boolean; readonly coberta: boolean }): Atalho | null {
  if (e.ctrlKey || e.altKey || e.metaKey || e.repeat || e.defaultPrevented || onde.campo || onde.coberta || e.key.length !== 1) return null;
  return LETRAS[cena][e.key.toLowerCase()] ?? null;
}

/** O id que apaga o selo NOVO da barra lateral (o app o guarda junto das dicas vistas). */
export const DICA_DA_NOVIDADE = "atelie-novidade";

/** Como o botão do Ateliê avisa a novidade: nada (o guia já foi visto), a aura pulsando ou o anel parado (modo leve, movimento reduzido ou transmitindo). */
export function avisoDoAtelie(guiaVisto: boolean, parado: boolean): "nenhum" | "aura" | "parada" {
  return guiaVisto ? "nenhum" : parado ? "parada" : "aura";
}

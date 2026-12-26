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

/** Qual atalho a tecla pede; nulo com Ctrl, Alt ou Meta, tecla segurada, já tratada, num campo de texto ou com uma camada por cima (Ateliê, embrulho, guia, revelação, pergunta, central de avisos). */
export function atalhoDe(cena: CenaDoAtalho, e: TeclaDoAtalho, onde: { readonly campo: boolean; readonly coberta: boolean }): Atalho | null {
  if (e.ctrlKey || e.altKey || e.metaKey || e.repeat || e.defaultPrevented || onde.campo || onde.coberta || e.key.length !== 1) return null;
  return LETRAS[cena][e.key.toLowerCase()] ?? null;
}

/** O id que apaga o selo NOVO da barra lateral (o app o guarda junto das dicas vistas). */
export const DICA_DA_NOVIDADE = "atelie-novidade";

/** A pergunta (dialogo.ts) e a central do sino (avisos-central.ts): camadas do app por cima do fichário, onde as letras não podem agir por trás. */
export const SELETOR_DE_CAMADA_DO_APP = ".dlg-fundo, .central:not([hidden])";
export const cobertoPeloApp = (doc: { querySelector(seletor: string): unknown }): boolean => doc.querySelector(SELETOR_DE_CAMADA_DO_APP) !== null;

/** A aura para (vira anel) no modo leve e enquanto o PC faz outra coisa pesada: transmitindo ou assistindo (foco). */
export const auraParada = (leve: boolean, modo: { readonly transmitindo: boolean; readonly foco: boolean }): boolean => leve || modo.transmitindo || modo.foco;

/** Como o botão do Ateliê avisa a novidade: nada (o guia já foi visto), a aura pulsando ou o anel parado (modo leve, movimento reduzido, transmitindo ou assistindo). */
export function avisoDoAtelie(guiaVisto: boolean, parado: boolean): "nenhum" | "aura" | "parada" {
  return guiaVisto ? "nenhum" : parado ? "parada" : "aura";
}

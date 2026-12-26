// A tela Mumu (módulo `mumu`; CONTRATO-INTERFACE, "Fatia F"): o formato do estado e as regras do formulário, sem DOM.

export interface RecadoDaTela {
  readonly id: string;
  readonly titulo: string;
  readonly texto: string;
  readonly data: string | null;
  readonly dataExtenso: string | null;
  readonly novo: boolean;
}

export interface EstadoDaMumu {
  readonly titulo: string;
  readonly padrao: string;
  readonly recados: readonly RecadoDaTela[];
  /** "quarto" (dormindo) ou o nome da pose. */
  readonly arte: string;
  readonly textoFeedback: string;
  readonly textoMax: number;
  readonly textoRedes: string;
  readonly enviando: boolean;
}

export interface Formulario {
  readonly texto: string;
  readonly enviando: boolean;
}

/** Há envio a caminho: o desta página ou o que o app ainda está fazendo (a página pode ter recarregado no meio). */
export const haEnvio = (daPagina: boolean, doApp: boolean): boolean => daPagina || doApp;
export const podeEnviar = (f: Formulario): boolean => !f.enviando && f.texto.trim() !== "";
export const contador = (texto: string, maximo: number): string => `${texto.length}/${maximo}`;
export const rotuloDoEnvio = (enviando: boolean): string => (enviando ? "Enviando..." : "Enviar");

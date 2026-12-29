// Tipos do conversor copiado do painel (`emotes-conversor.js`, igual byte a byte a painel/public). Só o que a tela usa.

export const FRASES: Readonly<Record<string, string>>;
export class ErroDeImagem extends Error { readonly codigo: string; constructor(codigo: string); }
export function sugerirNome(arquivo: string): string;
export function validarNome(nome: string, usados?: Iterable<string>): string | null;

export interface Partes {
  readonly g: Uint8Array;
  readonly p: Uint8Array;
  readonly ga?: Uint8Array;
  readonly pa?: Uint8Array;
  /** 1 quando parado. */
  readonly quadros: number;
  /** 0 quando parado. */
  readonly ms: number;
  readonly cores: number;
}
export interface Fonte { readonly largura: number; readonly altura: number; readonly quadros: ImageBitmap[]; readonly ms: number; readonly semAnimacao: boolean }
export function decodificar(arquivo: Blob): Promise<Fonte>;
export function converter(fonte: Pick<Fonte, "quadros" | "ms">, opcoes?: { ajuste?: "caber" | "preencher" }): Promise<Partes & { readonly recorte: { readonly x: number; readonly y: number; readonly largura: number; readonly altura: number } }>;

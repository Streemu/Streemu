// O código de 6 dígitos da entrada, sem DOM (testável em Node): uma casa por dígito, colar em qualquer uma preenche, digitar avança e completar envia.
// O estado da tela vem do módulo `entrada` do app (Ui/Web/ContaDaPonte.cs). O código só existe nas casas e no pedido `entrada.codigo`: nada o guarda.

export const CASAS = 6;

export interface EstadoDaEntrada {
  /** 1 = esperando a pessoa começar; 2 = navegador pedido, esperando o código. */
  readonly passo: 1 | 2;
  readonly ocupado: boolean;
  readonly dica: { readonly texto: string; readonly erro: boolean } | null;
  /** O navegador não abriu: a página pede `entrada.copiarEndereco` (o endereço não vem para cá). */
  readonly temEndereco: boolean;
}

export interface Casas {
  /** Sempre `CASAS` itens: "" ou um dígito. */
  readonly digitos: readonly string[];
  /** A casa que passa a ter o foco. */
  readonly foco: number;
}

export const vazias = (): string[] => Array.from({ length: CASAS }, () => "");

const soDigitos = (texto: string): string => texto.replace(/[^0-9]/g, "");

const limitar = (i: number): number => Math.max(0, Math.min(CASAS - 1, i));

/** Entrou texto na casa `indice` (digitado ou colado): os dígitos se espalham dali para a frente. Um código inteiro colado começa na primeira casa. */
export function escrever(digitos: readonly string[], indice: number, texto: string): Casas {
  const novos = [...digitos];
  const chegou = soDigitos(texto);
  if (chegou === "") { novos[limitar(indice)] = ""; return { digitos: novos, foco: limitar(indice) }; }
  let i = chegou.length >= CASAS ? 0 : limitar(indice);
  for (const d of chegou.slice(0, CASAS)) {
    if (i >= CASAS) break;
    novos[i++] = d;
  }
  return { digitos: novos, foco: limitar(i) };
}

/** O evento `input` de uma casa (digitar ou preenchimento automático; colar passa por `escrever`). Numa casa cheia, um dígito digitado por cima chega como o antigo e o novo juntos: vale o novo, só nela. */
export function digitar(digitos: readonly string[], indice: number, texto: string): Casas {
  const i = limitar(indice);
  const antes = digitos[i] ?? "";
  const chegou = [...texto];
  if (antes === "" || chegou.length !== 2 || !chegou.includes(antes)) return escrever(digitos, i, texto);
  chegou.splice(chegou.indexOf(antes), 1);
  return soDigitos(chegou[0]!) === "" ? { digitos: [...digitos], foco: i } : escrever(digitos, i, chegou[0]!);
}

/** Backspace numa casa: apaga a dela; vazia, apaga a anterior e volta. */
export function apagar(digitos: readonly string[], indice: number): Casas {
  const novos = [...digitos];
  const i = limitar(indice);
  if (novos[i] !== "") { novos[i] = ""; return { digitos: novos, foco: i }; }
  const anterior = limitar(i - 1);
  novos[anterior] = "";
  return { digitos: novos, foco: anterior };
}

export const codigoDe = (digitos: readonly string[]): string => digitos.join("");

export const completo = (digitos: readonly string[]): boolean => digitos.length === CASAS && digitos.every((d) => d !== "");

/** Envio automático: só com o código completo, esperando o código, sem pedido no ar e se não é o mesmo que já foi (o app recusou: mude um dígito ou aperte Entrar). */
export function deveEnviarSozinho(digitos: readonly string[], estado: EstadoDaEntrada, ultimoEnviado: string): boolean {
  return estado.passo === 2 && !estado.ocupado && completo(digitos) && codigoDe(digitos) !== ultimoEnviado;
}

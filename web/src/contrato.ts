// Tipos do contrato da interface (docs/CONTRATO-INTERFACE.md, seções 1 e 3.5).
// A tela só conhece este arquivo e a interface Motor: o mesmo código roda sobre o motor nativo
// (WebView2) e o motor web.

export interface ItemNovidade {
  readonly grupo: string;
  readonly titulo: string;
  readonly detalhe: string;
  readonly chave: string;
}

export interface VersaoNovidades {
  /** "0.5.1" ou "Não lançado" */
  readonly rotulo: string;
  readonly data: string | null;
  readonly resumo: string;
  readonly obrigatoria: boolean;
  readonly itens: readonly ItemNovidade[];
}

export interface RespostaNovidades {
  readonly versaoInstalada: string;
  readonly versoes: readonly VersaoNovidades[];
  readonly vistas: readonly string[] | null;
}

/** Fronteira única entre a tela e o resto do produto. */
export interface Motor {
  novidadesObter(): Promise<RespostaNovidades>;
  novidadesVistas(chaves: readonly string[]): Promise<void>;
}

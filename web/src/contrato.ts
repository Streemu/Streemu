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

/** Tema da interface: "auto" segue o sistema (`prefers-color-scheme`), como o modo Automático do Android. O app do PC só usa "escuro" e "claro". */
export type ModoDeTema = "escuro" | "claro" | "auto";

/** Fronteira única entre a tela e o resto do produto. */
export interface Motor {
  novidadesObter(): Promise<RespostaNovidades>;
  novidadesVistas(chaves: readonly string[]): Promise<void>;
  /** Tema de agora. Na F4 só o motor falso o implementa de verdade; o evento `app.tema` existe desde a F3 (CONTRATO 3.1); ligá-lo à página é da F5. */
  tema(): ModoDeTema;
  definirTema(modo: ModoDeTema): void;
  /** Chama `aoMudar` a cada troca de tema (sem recarregar a página); devolve a função que cancela. */
  aoMudarTema(aoMudar: (modo: ModoDeTema) => void): () => void;
}

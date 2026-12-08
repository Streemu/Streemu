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
  /** O "Procurar atualização" funciona neste motor? Na casca do app ainda não há comando de atualização na ponte: a tela desabilita o botão e diz o motivo (CONTRATO: "a tela desabilita, com o motivo"). */
  podeProcurarAtualizacao(): boolean;
  /** Chama `aoAbrir` quando a pessoa volta à tela Novidades com a página já de pé (o app marcou o que ela viu ao sair): a tela pergunta `novidadesObter` de novo. Só o motor da ponte dispara; devolve a função que cancela. */
  aoAbrirNovidades(aoAbrir: () => void): () => void;
  /** Tema de agora. O motor falso o guarda; o motor da ponte o segue pelo evento `app.tema` (F5), sempre `claro` ou `escuro` (o app resolve o `auto`). */
  tema(): ModoDeTema;
  definirTema(modo: ModoDeTema): void;
  /** Chama `aoMudar` a cada troca de tema (sem recarregar a página); devolve a função que cancela. */
  aoMudarTema(aoMudar: (modo: ModoDeTema) => void): () => void;
}

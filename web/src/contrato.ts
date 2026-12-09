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

// ---- Configurações (F6; docs/CONTRATO-INTERFACE.md, 3.8). PROPOSTA ao dono do Motor (spec 045 D7): lista fechada de chaves, nenhuma do AppState fora dela.

/** As chaves que `config.obter` devolve. Booleanas, menos `canalAtualizacao` ("nightly" ou "stable"). */
export type ChaveDeConfig =
  | "dicasDeUso" | "animacoesLeves" | "avisosDesligados"
  | "liveBadgeHidden" | "openMyLiveOnStart" | "somNaLiveDesligado" | "ofertaFpsSobreOJogoDesligada" | "fpsSegueCapturaDesligado"
  | "decodificarNaPlaca" | "canalAtualizacao" | "iniciarComWindows";

/** As que a página já edita (F6b). O resto é só leitura até a fatia que o liberar. */
export type ChaveEditavel = "dicasDeUso" | "animacoesLeves" | "avisosDesligados";

/** As categorias da 047, seção 4 (o `firewall` é o botão de Sistema, que na tela WinForms mora na página Conexão). */
export type CategoriaDeConfig = "perfil" | "aparencia" | "live" | "assistir" | "avisos" | "sistema" | "firewall" | "diagnostico";
/** As sete abas das Configurações (a `CategoriaDeConfig` sem o `firewall`, que é o botão de Sistema). */
export type AbaDeConfig = Exclude<CategoriaDeConfig, "firewall">;

/** As telas que o app deixa a página abrir (`tela.abrir`). */
export type NomeDeTela = "novidades";

export interface RespostaConfig {
  readonly valores: Readonly<Partial<Record<ChaveDeConfig, boolean | string>>>;
  /** Chave que não vale para esta conta agora, com o motivo (ex.: `animacoesLeves` sem a liberação das insígnias). */
  readonly bloqueadas: Readonly<Partial<Record<ChaveDeConfig, string>>>;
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
  /** PROPOSTA (F6). Os valores das opções e as que estão bloqueadas nesta conta. */
  configObter(): Promise<RespostaConfig>;
  /** PROPOSTA (F6b). Grava uma opção editável pelo mesmo código da tela do app e devolve o valor que ficou. Rejeita com `ErroDaPonte` (`chave_desconhecida`, `valor_invalido`) se o app recusar. */
  configDefinir(chave: ChaveEditavel, valor: boolean): Promise<boolean>;
  /** PROPOSTA (F6a). Chama `aoMudar` quando o estado das opções muda (pela página ou por fora dela); devolve a função que cancela. */
  aoMudarConfig(aoMudar: (r: RespostaConfig) => void): () => void;
  /** PROPOSTA (F6a). O motor sabe abrir uma categoria na tela do app? Só o motor da ponte (o navegador não tem "tela do app"): senão a página não mostra o botão. */
  podeAbrirNoApp(): boolean;
  /** PROPOSTA (F6a). Abre a categoria na tela WinForms de Configurações. */
  configAbrirNoApp(categoria: CategoriaDeConfig): Promise<void>;
  /** PROPOSTA (plano 048). Avisa o app da aba que a página mostrou e, só na troca de aba, do tempo que levou (`ms`, clique até a pintura), para a telemetria. Quem chama ignora a falha: não pode quebrar a página. */
  configCategoria(pagina: AbaDeConfig, ms?: number): Promise<void>;
  /** PROPOSTA (F6a). Leva a pessoa a outra tela da casca. */
  abrirTela(tela: NomeDeTela): Promise<void>;
  /** PROPOSTA (F6a), generaliza o `aoAbrirNovidades`: chama `aoAbrir` quando o app entra numa tela da casca (`tela.aberta`). Só o motor da ponte dispara. */
  aoAbrirTela(aoAbrir: (tela: string) => void): () => void;
  /** Tema de agora. O motor falso o guarda; o motor da ponte o segue pelo evento `app.tema` (F5), sempre `claro` ou `escuro` (o app resolve o `auto`). */
  tema(): ModoDeTema;
  definirTema(modo: ModoDeTema): void;
  /** Chama `aoMudar` a cada troca de tema (sem recarregar a página); devolve a função que cancela. */
  aoMudarTema(aoMudar: (modo: ModoDeTema) => void): () => void;
}

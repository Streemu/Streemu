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
  | "decodificarNaPlaca" | "canalAtualizacao" | "iniciarComWindows"
  | "soQuandoMarcarSerie";

/** As que a página já edita (F6b, e o interruptor da série da live do Diagnóstico na F9). O resto é só leitura até a fatia que o liberar. */
export type ChaveEditavel = "dicasDeUso" | "animacoesLeves" | "avisosDesligados" | "soQuandoMarcarSerie";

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
  /** F9: a aba que o app quer à vista (o sinal do diagnóstico na barra abre direto no Diagnóstico). Vem só no `config.obter`, uma vez; nunca no `config.mudou`. */
  readonly irPara?: AbaDeConfig;
}

// ---- Diagnóstico (F9; docs/CONTRATO-INTERFACE.md, 3.8). PROPOSTA ao dono do Motor (spec 045 D7): tudo em lista fechada ou número, nunca texto livre, caminho, nome ou endereço.

/** Os três estados da spec 018. */
export type ModoDoDiagnostico = "ligado" | "anonimo" | "desligado";
/** O resumo: ainda sem confirmação do servidor (ou esperando a faixa, a conta ou a próxima abertura), em dia, falhando, ou desligado. */
export type EstadoDoDiagnostico = "preparando" | "ok" | "erro" | "desligado";
/** Por que a série da live subiu; o que o app não reconhece vira `outro`. */
export type MotivoDoEnvio = "marcou" | "falhaGrave" | "problemaNaLive" | "pedidoDeAmigo" | "outro";
/** Os botões do Diagnóstico que abrem janela ou agem no PC. */
export type AcaoDoDiagnostico = "marcar" | "verEnviado" | "sobre" | "copiarRelatorio" | "abrirPastaLogs";

export interface EnvioDoHistorico {
  /** Opaco: serve só para distinguir um envio de outro. */
  readonly id: string;
  /** ISO em UTC (`2026-12-08T13:05:00Z`); a página mostra no fuso da pessoa. */
  readonly quandoUtc: string;
  readonly motivo: MotivoDoEnvio;
  readonly anonimo: boolean;
  readonly arquivos: number;
  readonly kb: number;
}

export interface RespostaDiagnostico {
  readonly modo: ModoDoDiagnostico;
  readonly estado: EstadoDoDiagnostico;
  /** O último contato em que o servidor confirmou o envio (ISO em UTC), ou nulo. */
  readonly ultimoOkUtc: string | null;
  /** "Só enviar a série da live quando eu marcar". */
  readonly soQuandoMarcar: boolean;
  /** O atalho de "Marcar problema" (ex.: `Ctrl+Alt+B`), quando o app o diz. */
  readonly atalho?: string;
  /** Os últimos envios da série da live (30 dias; no máximo 30), o mais novo primeiro. */
  readonly historico: readonly EnvioDoHistorico[];
}

// ---- Perfil (F7; docs/CONTRATO-INTERFACE.md, 3.9). PROPOSTA ao dono do Motor (spec 045 D7): a arte chega como `data:` PNG pequeno, nunca como endereço; bilhete de insígnia nunca vai à página.

/** Uma pessoa da sala (ou a própria). `nivel` é o da moldura que ela mostra (nulo = sem moldura); `nivelConta`, o da conta (nulo = o servidor não disse). `cor` é o id da cor do nome (`lilas`, `roxo-degrade`...). */
export interface PessoaDoPerfil {
  readonly id: string;
  readonly apelido: string;
  /** PNG em `data:`; nulo = sem avatar (a página mostra a inicial). */
  readonly avatar: string | null;
  readonly insignia: string | null;
  readonly cor: string | null;
  readonly nivel: number | null;
  readonly nivelConta: number | null;
  readonly online: boolean;
  readonly eu: boolean;
}

/** `nivel`: moldura alcançada (0 = nenhuma ainda). `moldura`: a que a pessoa escolheu mostrar (0 = nenhuma; nulo = acompanha o nível). */
export interface InsigniaDoPerfil {
  readonly id: string;
  readonly nome: string;
  readonly raridade: "comum" | "incomum" | "rara" | "ultrarara" | "unica";
  /** PNG em `data:`; nulo = sem arte (a página mostra um ícone). */
  readonly arte: string | null;
  readonly nivel: number;
  readonly moldura: number | null;
}

export interface RespostaPerfilProprio {
  readonly comConta: boolean;
  /** A primeira leitura da conta ainda não voltou: o `perfil.mudou` (`quem: "eu"`) avisa quando chegar. */
  readonly carregando: boolean;
  readonly eu: PessoaDoPerfil;
  /** O quanto falta para o próximo nível da conta (de 0 a 1). Só a própria pessoa tem. */
  readonly fracaoConta: number;
  readonly total: number;
  readonly insignias: readonly InsigniaDoPerfil[];
  /** "Salvando...", "Salvo..." ou a frase de uma falha (`notaDeErro`). */
  readonly nota?: string;
  readonly notaDeErro?: boolean;
}

export interface RespostaFichario {
  readonly id: string;
  readonly carregando: boolean;
  readonly erro?: string;
  readonly insignias: readonly InsigniaDoPerfil[];
  readonly emUso: string | null;
  readonly nivelConta: number | null;
}

/** O que a pessoa escolhe: a insígnia em uso (`null` = "Nenhuma") e/ou a moldura de uma insígnia (`moldura`: 0 = sem moldura, `null` = acompanhar o nível). */
export interface EscolhaDoPerfil {
  readonly insignia?: string | null;
  readonly molduraDe?: string;
  readonly moldura?: number | null;
}

/** O que mudou: `eu` (releia o perfil), `sala` (releia os membros) ou `fichario` (releia o de `id`). */
export type QuemMudou = "eu" | "sala" | "fichario";

/** O Perfil sobre o motor. Só o motor da ponte e o falso o têm (o navegador usa `perfil-web.ts`, que não passa por aqui); a tela do Perfil não aparece sem ele. */
export interface MotorDePerfil {
  perfilObter(): Promise<RespostaPerfilProprio>;
  /** Pede ao app para usar a insígnia e/ou a moldura. Rejeita com `ErroDaPonte` (`valor_invalido`) se a conta não as tem. Devolve o perfil como ficou. */
  perfilEscolher(escolha: EscolhaDoPerfil): Promise<RespostaPerfilProprio>;
  /** Quem está no grupo: a própria pessoa primeiro, depois quem está online e quem está offline. */
  salaMembros(): Promise<readonly PessoaDoPerfil[]>;
  perfilFichario(id: string): Promise<RespostaFichario>;
  /** As molduras de 1 a 17 (quadrado de 72 px; a arte da insígnia ocupa 28/36 dele), como `data:` PNG. Imutáveis: peça uma vez. */
  perfilMolduras(): Promise<Readonly<Record<number, string>>>;
  aoMudarPerfil(aoMudar: (quem: QuemMudou, id?: string) => void): () => void;
}

/** Tema da interface: "auto" segue o sistema (`prefers-color-scheme`), como o modo Automático do Android. O app do PC só usa "escuro" e "claro". */
export type ModoDeTema = "escuro" | "claro" | "auto";

/** Fronteira única entre a tela e o resto do produto. */
export interface Motor {
  /** F7 (PROPOSTA): o Perfil (cartão, fichário, molduras). Ausente no motor do navegador; sem ele a categoria Perfil mostra só a frase de que o Perfil ainda não está nesta tela. */
  readonly perfil?: MotorDePerfil;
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
  /** PROPOSTA (F9). O estado do Diagnóstico: modo, resumo, interruptor da série e histórico. */
  diagObter(): Promise<RespostaDiagnostico>;
  /** PROPOSTA (F9). Muda o modo pelo mesmo caminho dos interruptores do app e devolve o modo que ficou. Rejeita com `ErroDaPonte` (`valor_invalido`) se o app recusar. */
  diagDefinirModo(modo: ModoDoDiagnostico): Promise<ModoDoDiagnostico>;
  /** PROPOSTA (F9). Abre a mesma janela do botão do app (ou faz a ação: copiar o relatório, abrir a pasta de logs). */
  diagAcao(acao: AcaoDoDiagnostico): Promise<void>;
  /** PROPOSTA (F9). Chama `aoMudar` quando o modo, o resumo, o interruptor da série ou o histórico mudam; devolve a função que cancela. */
  aoMudarDiag(aoMudar: (r: RespostaDiagnostico) => void): () => void;
  /** PROPOSTA (F6a), generaliza o `aoAbrirNovidades`: chama `aoAbrir` quando o app entra numa tela da casca (`tela.aberta`). Só o motor da ponte dispara. */
  aoAbrirTela(aoAbrir: (tela: string) => void): () => void;
  /** Tema de agora. O motor falso o guarda; o motor da ponte o segue pelo evento `app.tema` (F5), sempre `claro` ou `escuro` (o app resolve o `auto`). */
  tema(): ModoDeTema;
  definirTema(modo: ModoDeTema): void;
  /** Chama `aoMudar` a cada troca de tema (sem recarregar a página); devolve a função que cancela. */
  aoMudarTema(aoMudar: (modo: ModoDeTema) => void): () => void;
}

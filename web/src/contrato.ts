// Tipos do contrato da interface (docs/CONTRATO-INTERFACE.md, seções 1 e 3.5).
// A tela só conhece este arquivo e a interface Motor: o mesmo código roda sobre o motor nativo
// (WebView2) e o motor web.

import type { AcaoDoAtelie, AtelieDoPerfil, EstiloDoNome } from "./enfeites-catalogo";
import type { Modulo } from "./modulo";

export type { AcaoDoAtelie, AtelieDoPerfil, EstiloDoNome };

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

/** As chaves que `config.obter` devolve: ligado/desligado, uma opção de uma lista (texto) ou um número (`seloOpacidade`). */
export type ChaveDeConfig =
  | "dicasDeUso" | "animacoesLeves" | "avisosDesligados"
  | "liveBadgeHidden" | "openMyLiveOnStart" | "somNaLiveDesligado" | "ofertaFpsSobreOJogoDesligada" | "fpsSegueCapturaDesligado"
  | "seloEstilo" | "seloTamanho" | "seloOpacidade" | "seloPiscar" | "seloCanto" | "seloEspectadores" | "seloModoFotos" | "seloCentroNoUltrawide" // o selo "AO VIVO"; a última só existe com monitor largo
  | "decodificarNaPlaca" | "canalAtualizacao" | "iniciarComWindows" | "encoder" | "latencia" | "escala" | "tema"
  | "soQuandoMarcarSerie"
  | "reacoesPermitidas" | "reacoesNaMinhaTela" | "reacoesDosOutros" | "reacoesCanto" | "reacoesTamanho" // spec 041
  | "interfaceAntiga" | "interfaceAntigaErro"; // spec 053: a opção "Interface antiga" (ausente = sem opção neste PC ou para esta conta) e o texto da troca que não aconteceu

/** As que a página muda (`config.definir`): todas, menos o texto de erro da troca de interface. */
export type ChaveEditavel = Exclude<ChaveDeConfig, "interfaceAntigaErro">;
export type ValorDeConfig = boolean | string | number;

/** As sete abas das Configurações. */
export type AbaDeConfig = "perfil" | "aparencia" | "live" | "assistir" | "avisos" | "sistema" | "diagnostico";

/** As telas que o app deixa a página abrir (`tela.abrir`). */
export type NomeDeTela = "novidades" | "apoiar";

export interface RespostaConfig {
  readonly valores: Readonly<Partial<Record<ChaveDeConfig, ValorDeConfig>>>;
  /** Chave que não vale para esta conta agora, com o motivo (ex.: `animacoesLeves` sem a liberação das insígnias). */
  readonly bloqueadas: Readonly<Partial<Record<ChaveDeConfig, string>>>;
  /** F9: a aba que o app quer à vista (o sinal do diagnóstico na barra abre direto no Diagnóstico). Vem só no `config.obter`, até a página confirmar com `config.categoria`; nunca no `config.mudou`. */
  readonly irPara?: AbaDeConfig;
}

// ---- Diagnóstico (F9; docs/CONTRATO-INTERFACE.md, 3.8). PROPOSTA ao dono do Motor (spec 045 D7): tudo em lista fechada ou número, nunca texto livre, caminho, nome ou endereço.

/** Os três estados da spec 018. */
export type ModoDoDiagnostico = "ligado" | "anonimo" | "desligado";
/** O resumo: ainda sem confirmação do servidor (ou esperando a faixa, a conta ou a próxima abertura), em dia, falhando, ou desligado. */
export type EstadoDoDiagnostico = "preparando" | "ok" | "erro" | "desligado";
/** Por que a série da live subiu; o que o app não reconhece vira `outro`. */
export type MotivoDoEnvio = "marcou" | "falhaGrave" | "problemaNaLive" | "pedidoDeAmigo" | "outro";
/** Os botões do Diagnóstico que agem no PC (`diag.acao`). Ver envios, sobre e detalhes são do módulo `detalhes`. */
export type AcaoDoDiagnostico = "marcar" | "copiarRelatorio" | "abrirPastaLogs";

/** O estado do módulo `ajustes` (Configurações): o Firewall do Windows. */
export interface EstadoDosAjustes {
  readonly firewall: { readonly estado: "verificando" | "bloqueado" | "liberado" | "semRegra" | "desconhecido"; readonly frase: string; readonly ocupado: boolean };
}

/** O estado do módulo `detalhes` (Diagnóstico): nulo com os "Detalhes técnicos" fechados. */
export interface EstadoDosDetalhes {
  readonly registro: { readonly tecnico: string; readonly linhas: readonly string[] } | null;
}

/** Um texto que o app mostrava em janela (o que sobe, um envio, o sobre). */
export interface TextoDoApp {
  readonly titulo: string;
  readonly texto: string;
}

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
  /** F8b: está transmitindo agora (a barra lateral mostra o chip "Assistir"). Ausente vale falso (o motor do navegador não o manda). */
  readonly aoVivo?: boolean;
  /** F8b: a pessoa já está aberta no palco (o chip vira "Assistindo" e clicar a fecha). Ausente vale falso. */
  readonly assistindo?: boolean;
  /** Barra lateral: o nome da insígnia equipada e a arte pequena (`data:` PNG); a moldura é a de `nivel`. A arte o app manda uma vez por id (`insigniaArtes` de `sala.membros`) e o motor a põe aqui. Ausentes = sem insígnia. */
  readonly insigniaNome?: string;
  readonly insigniaArte?: string | null;
  /** O nome enfeitado (spec 057): fonte, efeito e placa; ausente = padrão. */
  readonly estilo?: EstiloDoNome;
}

// ---- Barra lateral no app (F8b; docs/CONTRATO-INTERFACE.md, 3.11). PROPOSTA ao dono do Motor: a segunda WebView2 do app mostra só a barra; o app decide e a página desenha.

/** Para onde a barra pode levar (lista fechada do `barra.ir`). */
export type DestinoDoApp =
  | "inicio" | "transmitir" | "assistindo" | "cinema" | "arquivos" | "mumu" | "grupos" | "configuracoes"
  | "encerrarLive" | "minhaLive" | "copiarLink" | "atualizar" | "marcarProblema" | "avisos" | "filtroGrupo" | "menuAmigo" | "fichario";

/** A vista que está à frente (marca o item da barra); nulo quando a tela não é um item da barra. */
export type VistaDaBarra = "inicio" | "transmitir" | "assistindo" | "cinema" | "arquivos" | "mumu" | "grupos" | "configuracoes";

export interface EstadoDaBarra {
  readonly vista: VistaDaBarra | null;
  /** Largura de trilho (64) em vez de 236, sem contar o hover. */
  readonly recolhida: boolean;
  /** A barra está aberta POR CIMA do conteúdo (hover do mouse ou cartão aberto). */
  readonly hover: boolean;
  /** O app aceita abrir por cima agora? Falso com vídeo na tela, em menu aberto ou janela minimizada: o cartão cai no menu do amigo. */
  readonly hoverPermitido: boolean;
  /** O app deu à janelinha da barra o espaço do cartão de perfil (vale enquanto o `barra.hover` aberto vale). Quando volta a falso (menu aberto, vídeo...), a página fecha o cartão. */
  readonly cartao: boolean;
  /** A própria live no ar: o item Transmitir vira "Sua transmissão". Nulo = sem live. */
  readonly suaTransmissao: { readonly jogo: string; readonly espectadores: number; readonly minhaLiveAberta: boolean; /** O link da live pode ser copiado agora (spec 059). */ readonly linkDaLive?: boolean; /** A última cópia deu certo? Vale por alguns segundos; nulo = nada a dizer. */ readonly linkCopiado?: boolean | null } | null;
  /** Quantas lives estão abertas no palco (o item "Assistindo (N)" só existe com N > 0). */
  readonly assistindo: number;
  readonly itens: { readonly cinema: boolean; readonly arquivos: boolean; readonly mumu: boolean; readonly grupos: boolean };
  /** O texto do item Cinema quando o app o muda (filme em andamento); nulo = "Cinema". */
  readonly rotuloCinema: string | null;
  /** `mumu`: o item "Insígnias" leva o selo `NOVO` (a Mumu virou fichário, ou o Ateliê chegou à conta e a pessoa ainda não entrou em Insígnias: `atelie-novidade`). `insignias` (spec 054): quantas insígnias novas a conta tem (0 = nenhuma); o item "Insígnias" mostra o número (até "9+") no lugar do `NOVO` da Mumu e o avatar do rodapé ganha um pontinho. */
  readonly selos: { readonly arquivos: number; readonly mumu: boolean; readonly insignias: number };
  /** O texto do seletor de grupo ("Todos os grupos" ou o nome); nulo = só um grupo, sem seletor. */
  readonly filtroGrupo: string | null;
  /** O sino de silenciar e a Atividade recente juntos: `silenciado`, o texto curto e o ponto de atividade nova. */
  readonly avisos: { readonly silenciado: boolean; readonly texto: string; readonly atividadeNova: boolean };
  /** Há versão nova (o botão Atualizar só existe então). */
  readonly atualizacao: boolean;
  /** O ponto da engrenagem: vermelho (falha no Diagnóstico), roxo (novidade não vista) ou nenhum. */
  readonly engrenagem: "falha" | "novidade" | null;
  /** O que o botão de convidar do cartão faz: `iniciar` (abre a Transmitir com a pessoa marcada), `enviar` (convida para a live privada no ar) ou nulo (live pública: não há o que convidar). */
  readonly convite: "iniciar" | "enviar" | null;
}

/** O retângulo da peça clicada em px CSS (o app converte para a tela e posiciona o menu nativo). */
export interface RetanguloCss { readonly x: number; readonly y: number; readonly largura: number; readonly altura: number }

/** A barra sobre o motor. Só o motor da ponte e o falso a têm; sem ela a barra usa o estado de sempre (todos os itens, sem live). */
export interface MotorDaBarra {
  barraObter(): Promise<EstadoDaBarra>;
  /** Chama `aoMudar` com o estado novo quando algo da barra muda (só quando muda de fato). */
  aoMudarBarra(aoMudar: (e: EstadoDaBarra) => void): () => void;
  /** Vai para o destino; `retangulo` vale para `avisos` e `filtroGrupo` (menus) e, opcional, para `menuAmigo` (a linha do amigo), `id` para `menuAmigo` e `fichario` (a pessoa; ausente = a própria), `categoria` para `configuracoes`, `atelie` para `fichario` sem `id` (abre já no Ateliê, nessa aba). */
  barraIr(destino: DestinoDoApp, extra?: { readonly retangulo?: RetanguloCss; readonly id?: string; readonly categoria?: "perfil"; readonly atelie?: "nome" }): Promise<void>;
  barraRecolher(recolhida: boolean): Promise<void>;
  /**
   * Pede ao app para abrir a barra por cima do conteúdo (cartão aberto). Devolve se o app aceitou. `retangulo` (só com `aberta: true`, px CSS) diz onde o cartão está: o app deixa à vista, dentro da janelinha
   * larga, só a barra e o cartão, e a tela de baixo aparece no resto. Repetido quando o cartão muda de tamanho.
   */
  barraHover(aberta: boolean, retangulo?: RetanguloCss): Promise<boolean>;
  /** A página desenhou a barra pela primeira vez: o app mostra o navegador no lugar da barra de sempre. */
  barraPronta(): Promise<void>;
  /** `abrir`: a intenção da pessoa (true = abrir a live, false = fechar). O app recusa o que não bate com o estado dele. */
  salaAssistir(id: string, abrir: boolean): Promise<void>;
  salaConvidar(id: string): Promise<void>;
  arquivoEnviar(id: string): Promise<void>;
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
  /** Fichário (F2): quantas cópias a pessoa tem. Só a própria; ausente = o app não disse. */
  readonly copias?: number;
  /** Fichário: a primeira vez que a conta a obteve (ISO). Só a própria; nulo/ausente = ainda sem a data. */
  readonly desde?: string | null;
  /** Fichário: o texto de como se obtém (do catálogo); nulo/ausente = sem texto. */
  readonly dica?: string | null;
  /**
   * Fichário de cartas: as imagens da carta, empilhadas de baixo para cima (nomes de arquivo; a página as pede em `/insignia/<id>/<arquivo>`, servidas da memória do app). `solo` = uma arte pequena do rosto
   * (a carta sem camadas), mostrada inteira em vez de cortada. Ausente = o app não disse: a página usa só a `arte`.
   */
  readonly carta?: { readonly camadas: readonly string[]; readonly solo: boolean };
}

/**
 * Uma insígnia do catálogo que a conta ainda não tem e que não é secreta (sem arte: a página mostra um verso neutro). A insígnia `especial` que falta vem SEM `nome` e SEM `raridade`
 * (a regra do fichário de sempre): com `dica`, o bolso fechado mostra só o requisito (decisão de 2026-12-17: não mostrar o nome, mostrar o requisito); sem `dica`, um bolso "Especial" anônimo. O `id` dela é opaco (`especial-1`, `especial-2`... na ordem em que cada uma aparece pela primeira vez, sem reaproveitar número na sessão do app), nunca o id real: serve
 * só para a lista (chave do bolso, abrir o detalhe) e não é aceito em nenhum comando.
 */
export interface InsigniaQueFalta {
  readonly id: string;
  readonly nome?: string;
  readonly raridade?: InsigniaDoPerfil["raridade"];
  readonly dica: string | null;
}

/**
 * O XP da própria conta, em minutos (1 XP = 1 minuto de uso). Só vem com as insígnias da 0.7.0 ligadas e o servidor novo; sem ele a página mostra só o nível. Amigo nunca tem: só o nível (`nivelConta`).
 * `fracao` (0 a 1, sempre abaixo de 1) e `texto` ("Nível 7 · 28/72 XP") já vêm prontos do app.
 */
export interface XpDaConta {
  readonly nivel: number;
  readonly atual: number;
  readonly proximo: number;
  readonly total: number;
  readonly fracao: number;
  readonly texto: string;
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
  /** O modo leve do app e se ele deixa tocar som, já na primeira leitura (o fichário desenha a abertura no modo certo). Ausentes = a página só segue o movimento reduzido do Windows e fica sem som. */
  readonly leve?: boolean;
  readonly som?: boolean;
  /** O app está transmitindo (live própria): nenhuma dica de gesto nem tutorial na cara de quem está ao vivo. Ausente = o app não diz. */
  readonly transmitindo?: boolean;
  /** O app está noutra atividade que pede sossego (assistindo uma live, Cinema, jogo em tela cheia): a dica de gesto cala. Separado de `som`, que também cai com o sino desligado. Ausente = o app não diz. */
  readonly foco?: boolean;
  /** O XP da própria conta (ver `XpDaConta`); ausente = sem número (chave desligada, servidor antigo ou ainda lendo). */
  readonly xp?: XpDaConta;
  /** O destaque da própria pessoa (spec 042, 7.8): até 3 ids de insígnia na ordem escolhida. Ausente = ela não escolheu (a página mostra as 3 de maior nível). */
  readonly destaque?: readonly string[];
  /** O fichário personalizado da própria pessoa (spec 042, 7.9); ausente = sem escolha. */
  readonly visual?: VisualDoFichario;
  /** As insígnias novas da própria conta (spec 054), ainda fora de `insignias` (spoiler: entram na lista quando viram). Ausente = nenhuma (ou sem a chave das insígnias). */
  readonly novas?: readonly NovaDoPerfil[];
  /** O Ateliê (spec 057): retalhos, catálogo, enfeites novos, acabamentos e nome. Ausente = servidor antigo ou conta sem a interface nova: a tela não mostra a entrada. */
  readonly atelie?: AtelieDoPerfil;
}

/** Os materiais de sempre (os que aceitam as 8 cores) e os ids de cor do fichário personalizado (spec 042, 7.9); as listas, os nomes e os valores de cor estão em `fichario-visual-modelo.ts`, e as demais capas em `enfeites-catalogo.ts`. */
export type IdDeTipoDeFichario = "couro" | "tecido" | "fosco";
export type IdDeCorDeFichario = "ameixa" | "lavanda" | "menta" | "pessego" | "areia" | "noite" | "rosa" | "musgo";

/** O fichário personalizado (spec 042, 7.9 e 057): cada campo ausente é o padrão (couro, a cor do tema, sem nome, bolso liso, puxador de metal, fonte padrão). `tipo` é o valor de qualquer capa do catálogo; `fonte`, a da etiqueta. `nome`: até 24 caracteres; vai à tela só como texto. */
export interface VisualDoFichario {
  readonly tipo?: string;
  readonly cor?: IdDeCorDeFichario;
  readonly nome?: string;
  readonly bolso?: string;
  readonly pingente?: string;
  readonly fonte?: string;
}

export interface RespostaFichario {
  readonly id: string;
  readonly carregando: boolean;
  readonly erro?: string;
  readonly insignias: readonly InsigniaDoPerfil[];
  readonly emUso: string | null;
  readonly nivelConta: number | null;
  /** F2: este é o fichário da própria pessoa (tem cópias, data, ordem e as que faltam). Ausente = de um amigo. */
  readonly eu?: boolean;
  /** F2: as do catálogo que a conta não tem e não são secretas. Só a própria. */
  readonly faltando?: readonly InsigniaQueFalta[];
  /** F2: a ordem salva das obtidas (ids). Só a própria; as que não estão nela vão ao fim. */
  readonly ordem?: readonly string[];
  /** O destaque da pessoa (spec 042, 7.8): até 3 ids na ordem que ela escolheu. Ausente = sem escolha (ou app/relay sem o recurso): a página mostra as 3 de maior nível. */
  readonly destaque?: readonly string[];
  /** O fichário personalizado da pessoa (spec 042, 7.9): tipo, cor e nome que ela escolheu. Ausente = sem escolha (ou app/relay sem o recurso): couro, a cor do tema, sem nome. */
  readonly visual?: VisualDoFichario;
  /** Só do fichário próprio (spec 054): as insígnias novas, ainda fora de `insignias`. Ausente = nenhuma. */
  readonly novas?: readonly NovaDoPerfil[];
  /** Só do fichário próprio (spec 057): o Ateliê. */
  readonly atelie?: AtelieDoPerfil;
  /** O acabamento de cada carta (1 Especial, 2 Prisma, 3 Estelar): no próprio, o que está em uso; no de um amigo, o que ele mostra. Ausente = tudo original. */
  readonly acabamentos?: Readonly<Record<string, number>>;
  /** O modo leve do app e se ele deixa tocar som, no instante da resposta: o fichário nasce no modo certo (o voo da 1ª carta e o som dela), antes de qualquer aviso. Ausentes = a página só segue o movimento reduzido do Windows e fica sem som. */
  readonly leve?: boolean;
  readonly som?: boolean;
  /** O app está transmitindo (live própria): nenhuma dica de gesto nem tutorial na cara de quem está ao vivo. Ausente = o app não diz. */
  readonly transmitindo?: boolean;
  /** O app está noutra atividade que pede sossego (assistindo uma live, Cinema, jogo em tela cheia): a dica de gesto cala. Separado de `som`, que também cai com o sino desligado. Ausente = o app não diz. */
  readonly foco?: boolean;
}

/** O que o motor da carta (Costura) monta na carta em ênfase: o item da insígnia interativa. `base`: onde estão as camadas (`/insignia/<id>/`, servidas da memória do app); `manifest` é o JSON do motor, opaco para a página. */
export interface ItemDaCarta {
  readonly id: string;
  readonly nome: string;
  readonly frase: string;
  readonly raridade: string;
  readonly base: string;
  readonly manifest: Readonly<Record<string, unknown>>;
  /** O modo leve do app quando a carta foi pedida (sem foil, efeitos animados nem partículas); depois dele, o aviso `perfil.mudou` com `quem: "leve"`. Ausente = a página só segue o movimento reduzido do Windows. */
  readonly leve?: boolean;
  /** O app deixa a página tocar som (não é teste automático e o sino não está calado). Ausente = a página fica muda: tocar sem saber seria pior que não tocar. */
  readonly som?: boolean;
  /** O app está transmitindo (live própria): nenhuma dica de gesto nem tutorial na cara de quem está ao vivo. Ausente = o app não diz. */
  readonly transmitindo?: boolean;
  /** O app está noutra atividade que pede sossego (assistindo uma live, Cinema, jogo em tela cheia): a dica de gesto cala. Separado de `som`, que também cai com o sino desligado. Ausente = o app não diz. */
  readonly foco?: boolean;
}

/** O que a pessoa escolhe: a insígnia em uso (`null` = "Nenhuma") e/ou a moldura de uma insígnia (`moldura`: 0 = sem moldura, `null` = acompanhar o nível). */
export interface EscolhaDoPerfil {
  readonly insignia?: string | null;
  readonly molduraDe?: string;
  readonly moldura?: number | null;
}

/** O que mudou: `eu` (releia o perfil), `sala` (releia os membros) ou `fichario` (releia o de `id`). */
/** `leve` não pede leitura: carrega o modo leve das cartas, que a carta em ênfase segue. Só a pessoa o liga (o botão do fichário ou "Animações leves"): nada o liga sozinho. `som` falso cala os sons (sino, teste, live no ar, assistindo, Cinema, jogo em tela cheia). */
export type QuemMudou = "eu" | "sala" | "fichario" | "leve" | "novas";

/** Uma insígnia nova (recebida e ainda não virada; spec 054). `origem`: `nivel` (carta de nível) vem antes do `sorteio` na fila de revelação; o servidor não diz, o app deriva pelo id. */
export interface NovaDoPerfil {
  readonly id: string;
  readonly origem: "nivel" | "sorteio";
  /** O que a revelação precisa para virar a carta (fatia 3): só das novas da própria conta (nunca de carta que a conta não tem). Ausentes = o app é antigo: a carta fica sem revelação, só o aviso. */
  readonly nome?: string;
  readonly raridade?: InsigniaDoPerfil["raridade"];
  readonly arte?: string | null;
  readonly nivel?: number;
  readonly carta?: { readonly camadas: readonly string[]; readonly solo: boolean };
  /** O que a revelação de sempre (`/motor/revelacao.html`, num iframe do fichário) precisa para virar a carta: a frase, a `base` das camadas (`/insignia/<id>/`) e o manifesto do motor (opaco para a página). Ausente = a carta não tem insígnia interativa: a página monta uma frente simples com a `arte`. */
  readonly revelacao?: { readonly frase: string; readonly base: string; readonly manifest: Readonly<Record<string, unknown>> };
}

/** O Perfil sobre o motor. Só o motor da ponte e o falso o têm (o navegador usa `perfil-web.ts`, que não passa por aqui); a tela do Perfil não aparece sem ele. */
export interface MotorDePerfil {
  perfilObter(): Promise<RespostaPerfilProprio>;
  /** Pede ao app para usar a insígnia e/ou a moldura. Rejeita com `ErroDaPonte` (`valor_invalido`) se a conta não as tem. Devolve o perfil como ficou. */
  perfilEscolher(escolha: EscolhaDoPerfil): Promise<RespostaPerfilProprio>;
  /** Quem está no grupo: a própria pessoa primeiro, depois quem está online e quem está offline. */
  salaMembros(): Promise<readonly PessoaDoPerfil[]>;
  perfilFichario(id: string): Promise<RespostaFichario>;
  /** F2: grava a ordem das insígnias obtidas (no PC e, quando o servidor tem o campo, na conta) e devolve o fichário próprio como ficou. Rejeita com `ErroDaPonte` se o app recusar. */
  ficharioOrdenar(ordem: readonly string[]): Promise<RespostaFichario>;
  /** Spec 042, 7.8: grava o destaque (até 3 ids da conta, na ordem; lista vazia limpa) e devolve o fichário próprio como ficou. Rejeita com `ErroDaPonte` se o app ou o servidor recusar. */
  perfilDestacar(insignias: readonly string[]): Promise<RespostaFichario>;
  /** Spec 054: a pessoa virou estas cartas no fichário (só ids que eram novos). O app tira do aviso na hora e avisa o servidor em segundo plano; devolve o que ainda é novo. Rejeita com `ErroDaPonte` se o app recusar. */
  insigniasVistas(ids: readonly string[]): Promise<readonly NovaDoPerfil[]>;
  /** Spec 042, 7.9: grava o fichário personalizado (tipo, cor e nome; o pedido TROCA tudo, campo ausente = padrão, vazio limpa) e devolve o fichário próprio como ficou. Rejeita com `ErroDaPonte` se o app ou o servidor recusar. */
  ficharioVisualDefinir(visual: VisualDoFichario): Promise<RespostaFichario>;
  /** T2: o que o motor da carta precisa para montar a carta em ênfase; nulo = a carta não tem insígnia interativa (a página fica com a imagem parada). `dono` (opcional): o id da conta do fichário à vista, quando não é a própria; uma secreta que ELE tem abre de verdade (o app confere no fichário dele lido do relay). */
  perfilCarta(id: string, dono?: string): Promise<ItemDaCarta | null>;
  /** As molduras de 1 a 17 (quadrado de 72 px; a arte da insígnia ocupa 28/36 dele), como `data:` PNG. Imutáveis: peça uma vez. */
  perfilMolduras(): Promise<Readonly<Record<number, string>>>;
  aoMudarPerfil(aoMudar: (quem: QuemMudou, id?: string, leve?: boolean, som?: boolean, transmitindo?: boolean, foco?: boolean) => void): () => void;
  /** Spec 057: costurar, reforçar, escolher acabamento ou nome e marcar enfeites vistos. Devolve o Ateliê como ficou; rejeita com `ErroDaPonte` (a frase do servidor). Ausente = sem o Ateliê. */
  atelieFazer?(acao: AcaoDoAtelie): Promise<AtelieDoPerfil>;
  /** O botão "leve" do fichário: o app grava a opção "Animações leves" (neste PC, dura para sempre) e devolve o valor que ficou. Ausente = sem o botão. */
  leveDefinir?(leve: boolean): Promise<boolean>;
  /** As dicas da primeira vez do fichário já vistas neste PC (o app as guarda: a página da casca não tem `localStorage`). Ausente = o navegador, que usa o `localStorage`. */
  dicasVistas?(): readonly string[];
  /** Marca estas dicas como vistas (só soma; segue em segundo plano, a falha nunca chega à tela). */
  dicasMarcar?(ids: readonly string[]): void;
}

/** Tema da interface: "auto" segue o sistema (`prefers-color-scheme`), como o modo Automático do Android. O app do PC só usa "escuro" e "claro". */
export type ModoDeTema = "escuro" | "claro" | "auto";

/** Fronteira única entre a tela e o resto do produto. */
/** As telas do app (`tela.ir`, `tela.aberta`); os mesmos nomes de `Ui/Web/RotasDaCasca.cs`. */
export type Rota = "inicio" | "transmitir" | "palco" | "cinema" | "arquivos" | "grupos" | "mumu" | "apoiar" | "novidades" | "configuracoes" | "fichario";

export type TipoDeAviso = "info" | "sucesso" | "atencao" | "erro";

export interface BotaoDoDialogo {
  readonly id: string;
  readonly rotulo: string;
  readonly tipo?: "primario" | "neutro" | "perigo";
}

export interface PedidoDeDialogo {
  readonly titulo: string;
  readonly texto: string;
  /** De 1 a 3, na ordem em que aparecem. */
  readonly botoes: readonly BotaoDoDialogo[];
  /** O botão do Enter (e o que confirma o campo). Ausente = o primeiro primário ou de perigo. */
  readonly padrao?: string;
  /** O foco começa num botão que não é o principal (um Enter por engano não aceita), como já acontece com o principal de perigo. */
  readonly focoNoSeguro?: boolean;
  readonly campo?: { readonly maximo: number; readonly valor?: string; readonly rotulo?: string };
  /** Segundos até a pergunta se fechar sozinha, só com o campo vazio. Ausente = fica até a resposta. */
  readonly expiraSemTexto?: number;
}

export interface Motor {
  /** O armazém de um módulo do app (`modulo.ts`): o mesmo a cada chamada. */
  modulo<T>(nome: string): Modulo<T>;
  /** Vai a uma tela do app (`tela.ir`). `id`: a pessoa ou o item que a tela mostra, quando ela o aceita. */
  irParaTela(tela: Rota, id?: string): Promise<void>;
  /** F7 (PROPOSTA): o Perfil (cartão, fichário, molduras). Ausente no motor do navegador; sem ele a categoria Perfil mostra só a frase de que o Perfil ainda não está nesta tela. */
  readonly perfil?: MotorDePerfil;
  /** F8b (PROPOSTA): a barra lateral no app. Ausente no motor do navegador. */
  readonly barra?: MotorDaBarra;
  novidadesObter(): Promise<RespostaNovidades>;
  novidadesVistas(chaves: readonly string[]): Promise<void>;
  /** O "Procurar atualização" funciona neste motor? Só o da ponte (o app tem `atualizacao.procurar`) e o de prova; no navegador a página já é a versão do site: Sistema não mostra o botão e as Novidades o desabilitam com o motivo. */
  podeProcurarAtualizacao(): boolean;
  /** Pede ao app que procure atualização (CONTRATO 3.5). Resolve quando o app aceita; o resultado ("já está na mais nova", "tem versão nova") aparece nos avisos do app. Rejeita com `ErroDaPonte` se o app recusar. */
  procurarAtualizacao(): Promise<void>;
  /** Chama `aoAbrir` quando a pessoa volta à tela Novidades com a página já de pé (o app marcou o que ela viu ao sair): a tela pergunta `novidadesObter` de novo. Só o motor da ponte dispara; devolve a função que cancela. */
  aoAbrirNovidades(aoAbrir: () => void): () => void;
  /** PROPOSTA (F6). Os valores das opções e as que estão bloqueadas nesta conta. */
  configObter(): Promise<RespostaConfig>;
  /** PROPOSTA (F6b). Grava uma opção editável pelo mesmo código da tela do app e devolve o valor que ficou. Rejeita com `ErroDaPonte` (`chave_desconhecida`, `valor_invalido`) se o app recusar. */
  configDefinir<V extends ValorDeConfig>(chave: ChaveEditavel, valor: V): Promise<V>;
  /** PROPOSTA (F6a). Chama `aoMudar` quando o estado das opções muda (pela página ou por fora dela); devolve a função que cancela. */
  aoMudarConfig(aoMudar: (r: RespostaConfig) => void): () => void;
  /** Há o app do PC por trás? Sem ele (navegador) somem o Diagnóstico e o que só o PC faz (Firewall, selo de exemplo). */
  temApp(): boolean;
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
  /** PROPOSTA (F6a), generaliza o `aoAbrirNovidades`: chama `aoAbrir` quando o app entra numa tela da casca (`tela.aberta`). Só o motor da ponte dispara. `id` (F2): a pessoa de quem a tela mostra algo (o `fichario`; ausente = a própria). `atelie`: o "Editar perfil" do cartão, que abre o próprio fichário com o Ateliê nessa aba. */
  aoAbrirTela(aoAbrir: (tela: string, id?: string, atelie?: "nome") => void): () => void;
  /** PROPOSTA: chama `aoFechar` quando o app sai da casca para uma tela WinForms (`tela.fechada`): a página solta o que pesa (o fichário). Só o motor da ponte dispara. */
  aoFecharTela(aoFechar: () => void): () => void;
  /** Tema de agora. O motor falso o guarda; o motor da ponte o segue pelo evento `app.tema` (F5), sempre `claro` ou `escuro` (o app resolve o `auto`). */
  tema(): ModoDeTema;
  definirTema(modo: ModoDeTema): void;
  /** Chama `aoMudar` a cada troca de tema (sem recarregar a página); devolve a função que cancela. */
  aoMudarTema(aoMudar: (modo: ModoDeTema) => void): () => void;
}

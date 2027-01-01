// O que a tela de Configurações mostra, sem DOM (testável em Node): as sete categorias da 047, seção 4, as opções de cada uma e o que cada controle mostra a partir do que o app respondeu.
// Uma opção por cartão, controle à direita, pouco texto: o que não se explica sozinho vira `dica` (tooltip). Tudo muda pela página.

import type { ChaveDeConfig, ChaveEditavel, NomeDeTela, RespostaConfig } from "./contrato";
import type { NomeDeIcone } from "./icones";
import type { LinhaDeAparelho, VersaoDoStreemu } from "./outros-aparelhos-modelo";

/** As sete categorias da 047, seção 4, na ordem da tela. */
export type IdDaCategoria = "perfil" | "aparencia" | "live" | "assistir" | "avisos" | "sistema" | "diagnostico";

/** As chaves que o app deixa a página mudar. Tem de ser a mesma lista do app (`ConfigDaPonte.Editaveis`): as de ligado/desligado, as de escolha e a de número. */
export const EDITAVEIS: readonly ChaveEditavel[] = [
  "dicasDeUso", "animacoesLeves", "avisosDesligados", "soQuandoMarcarSerie", "interfaceAntiga",
  "liveBadgeHidden", "openMyLiveOnStart", "somNaLiveDesligado", "ofertaFpsSobreOJogoDesligada", "fpsSegueCapturaDesligado",
  "decodificarNaPlaca", "iniciarComWindows", "seloPiscar", "seloEspectadores", "seloCentroNoUltrawide",
  "seloEstilo", "seloTamanho", "seloCanto", "seloModoFotos", "canalAtualizacao", "encoder", "latencia", "escala", "tema", "seloOpacidade",
  "reacoesPermitidas", "reacoesNaMinhaTela", "reacoesDosOutros", "reacoesCanto", "reacoesTamanho",
];

export function ehEditavel(chave: ChaveDeConfig): chave is ChaveEditavel {
  return (EDITAVEIS as readonly string[]).includes(chave);
}

export interface Escolha {
  readonly valor: string;
  readonly rotulo: string;
}

export type AcaoDoBotao = { readonly tela: NomeDeTela } | { readonly procurarAtualizacao: true } | { readonly verSelo: true } | { readonly verReacoes: true };

export type Controle =
  /** `invertido`: a chave diz "desligado" e a tela mostra "ligado" (ex.: `avisosDesligados`). */
  | { readonly tipo: "interruptor"; readonly chave: ChaveEditavel; readonly invertido: boolean }
  /** Uma opção de uma lista: botões lado a lado, ou caixa de escolha com `lista` (muitas ou de rótulo longo). */
  | { readonly tipo: "escolha"; readonly chave: ChaveEditavel; readonly opcoes: readonly Escolha[]; readonly lista?: true }
  /** Um número num controle deslizante, em %. */
  | { readonly tipo: "faixa"; readonly chave: ChaveEditavel; readonly min: number; readonly max: number; readonly passo: number }
  /** A versão instalada (vem do `app.iniciar`, não de `config.obter`). */
  | { readonly tipo: "versao" }
  | { readonly tipo: "botao"; readonly rotulo: string; readonly acao: AcaoDoBotao }
  /** A maquete do selo "AO VIVO" desenhada com as escolhas de agora; só existe onde o selo existe. */
  | { readonly tipo: "previaSelo"; readonly chave: "seloEstilo" }
  /** O Firewall do Windows: o estado vem do módulo `ajustes`. */
  | { readonly tipo: "firewall" }
  /** Uma outra versão do Streemu (spec 063, seção 3): a linha só existe se `linhasDeOutrosAparelhos` a incluir para este aparelho, que também diz o botão. */
  | { readonly tipo: "aparelho"; readonly versao: VersaoDoStreemu };

export interface OpcaoDeConfig {
  readonly id: string;
  readonly rotulo: string;
  /** O que a opção faz, quando o rótulo não basta: vira tooltip (e texto para o leitor de tela). */
  readonly dica?: string;
  readonly controle: Controle;
  /** O título da seção dentro da categoria; opções seguidas com o mesmo grupo ficam juntas. */
  readonly grupo?: string;
  /** A opção só existe quando o app manda o valor; bloqueada (ex.: spec 053 na live), fica à vista, desabilitada, com o motivo. */
  readonly soComValor?: boolean;
  /** Depois de mudar, o app reinicia: a tela diz isso em vez de esperar o aviso de volta. */
  readonly reinicia?: boolean;
  /** Desabilitada quando outra opção a torna sem efeito (ex.: fotos com o sinal desligado). */
  readonly ativaSe?: (r: RespostaConfig) => boolean;
}

/** O que a opção que reinicia o app mostra enquanto ele fecha (spec 053, seção 5). */
export const TEXTO_REINICIANDO = "O app vai reiniciar...";

export interface CategoriaDaTela {
  readonly id: IdDaCategoria;
  readonly rotulo: string;
  readonly icone: NomeDeIcone;
  readonly opcoes: readonly OpcaoDeConfig[];
  /** A categoria que o motor não tem (o Perfil no motor do navegador, que não tem `perfil`): só a frase. */
  readonly aindaNaoChegou?: string;
  /** A categoria tem tela própria (F9: o Diagnóstico, em `diag-tela.ts`; F7: o Perfil, em `perfil-tela.ts`, quando o motor tem `perfil`) em vez da lista de opções. */
  readonly telaPropria?: "diagnostico" | "perfil";
}

const SINAL = "Sinal de ao vivo", SUA_LIVE = "Sua live", DESEMPENHO = "Desempenho";
export const APARELHOS = "Em outros aparelhos";
const REACOES = "Reações", STREEMU = "Streemu", JANELA = "Janela", REDE = "Rede e vídeo";

const comSinal = (r: RespostaConfig): boolean => r.valores.liveBadgeHidden !== true;
const escolhas = (...pares: readonly (readonly [string, string])[]): readonly Escolha[] => pares.map(([valor, rotulo]) => ({ valor, rotulo }));

export const CATEGORIAS: readonly CategoriaDaTela[] = [
  {
    id: "perfil", rotulo: "Perfil", icone: "pessoa", opcoes: [], telaPropria: "perfil",
    aindaNaoChegou: "O Perfil mostra a sua conta e só funciona dentro do app do PC.",
  },
  {
    id: "aparencia", rotulo: "Aparência", icone: "olho",
    opcoes: [
      {
        id: "dicas", rotulo: "Mostrar dicas de uso", controle: { tipo: "interruptor", chave: "dicasDeUso", invertido: false },
        dica: "Mostra avisos discretos que explicam um botão na primeira vez. Cada um some sozinho depois que você usa o botão.",
      },
      {
        id: "animacoes", rotulo: "Animações leves", controle: { tipo: "interruptor", chave: "animacoesLeves", invertido: false },
        dica: "A insígnia nova vira na hora, sem espera nem efeitos, e as insígnias ficam mais simples. Só o som da revelação continua. Desligado, a animação completa toca sempre, até durante uma live.",
      },
    ],
  },
  {
    id: "live", rotulo: "Live", icone: "transmitir",
    opcoes: [
      {
        id: "sinal", grupo: SINAL, rotulo: "Sinal sobre a tela", controle: { tipo: "interruptor", chave: "liveBadgeHidden", invertido: true },
        dica: "Aparece só para você: não vai para a transmissão. Com o jogo em tela cheia exclusiva o Windows não deixa nada por cima dele; ele aparece sobre jogo em janela ou sem bordas.",
      },
      { id: "selo-previa", grupo: SINAL, rotulo: "Prévia", controle: { tipo: "previaSelo", chave: "seloEstilo" } },
      {
        id: "selo-estilo", grupo: SINAL, rotulo: "Estilo",
        controle: { tipo: "escolha", chave: "seloEstilo", opcoes: escolhas(["bolinha", "Bolinha"], ["pilula", "Pílula com texto"]) },
      },
      {
        id: "selo-tamanho", grupo: SINAL, rotulo: "Tamanho",
        controle: { tipo: "escolha", chave: "seloTamanho", opcoes: escolhas(["pequeno", "Pequeno"], ["medio", "Médio"], ["grande", "Grande"]) },
      },
      { id: "selo-opacidade", grupo: SINAL, rotulo: "Opacidade", controle: { tipo: "faixa", chave: "seloOpacidade", min: 30, max: 100, passo: 5 } },
      {
        id: "selo-canto", grupo: SINAL, rotulo: "Lugar",
        controle: {
          tipo: "escolha", chave: "seloCanto", lista: true,
          opcoes: escolhas(["cimaEsquerda", "Cima, à esquerda"], ["cimaDireita", "Cima, à direita"], ["baixoEsquerda", "Baixo, à esquerda"], ["baixoDireita", "Baixo, à direita"]),
        },
      },
      { id: "selo-piscar", grupo: SINAL, rotulo: "Piscar", dica: "Pisca a cada segundo.", controle: { tipo: "interruptor", chave: "seloPiscar", invertido: false } },
      {
        id: "selo-espectadores", grupo: SINAL, rotulo: "Quem está assistindo", dica: "Mostra foto e nome de quem assiste junto do sinal.",
        controle: { tipo: "interruptor", chave: "seloEspectadores", invertido: false }, ativaSe: comSinal,
      },
      {
        id: "selo-fotos", grupo: SINAL, rotulo: "Mostrar as fotos",
        controle: { tipo: "escolha", chave: "seloModoFotos", opcoes: escolhas(["sempre", "Sempre"], ["mudanca", "Quando alguém entra ou sai"]) },
        ativaSe: (r) => comSinal(r) && r.valores.seloEspectadores === true,
      },
      {
        id: "selo-centro", grupo: SINAL, rotulo: "Perto do centro", dica: "Em monitor largo, o sinal fica na faixa central, e não na ponta.",
        controle: { tipo: "interruptor", chave: "seloCentroNoUltrawide", invertido: false }, soComValor: true,
      },
      {
        id: "selo-ver", grupo: SINAL, rotulo: "Ver como fica", dica: "Mostra o sinal de verdade sobre a tela por 5 segundos.",
        controle: { tipo: "botao", rotulo: "Mostrar na tela", acao: { verSelo: true } },
      },
      {
        id: "minha-live", grupo: SUA_LIVE, rotulo: "Abrir a minha live ao começar", controle: { tipo: "interruptor", chave: "openMyLiveOnStart", invertido: false },
        dica: "Abre a sua live na janela de streams quando você começa a transmitir. Usa o vídeo que já está sendo enviado.",
      },
      {
        id: "som", grupo: SUA_LIVE, rotulo: "Som nos espectadores (entra e sai)", controle: { tipo: "interruptor", chave: "somNaLiveDesligado", invertido: true },
        dica: "Toca um som nos espectadores quando alguém entra ou sai da sua live. O som toca no Streemu de quem assiste (quem acabou de entrar não o ouve) e o sino de silenciar dele o cala. Quem está numa versão antiga não ouve.",
      },
      {
        id: "reacoes", grupo: REACOES, rotulo: "Permitir reações", controle: { tipo: "interruptor", chave: "reacoesPermitidas", invertido: false },
        dica: "Quem assiste pode mandar texto e emoji na sua live.",
      },
      {
        id: "reacoes-tela", grupo: REACOES, rotulo: "Mostrar na minha tela", controle: { tipo: "interruptor", chave: "reacoesNaMinhaTela", invertido: false },
        dica: "Só você vê, não vai para a transmissão. Em tela cheia exclusiva o Windows não deixa nada por cima.",
        ativaSe: (r) => r.valores.reacoesPermitidas !== false,
      },
      {
        id: "reacoes-canto", grupo: REACOES, rotulo: "Lugar",
        controle: {
          tipo: "escolha", chave: "reacoesCanto", lista: true,
          opcoes: escolhas(["esquerdaCima", "Esquerda, em cima"], ["esquerdaMeio", "Esquerda, no meio"], ["esquerdaBaixo", "Esquerda, embaixo"], ["direitaCima", "Direita, em cima"], ["direitaMeio", "Direita, no meio"], ["direitaBaixo", "Direita, embaixo"]),
        },
        ativaSe: (r) => r.valores.reacoesPermitidas !== false && r.valores.reacoesNaMinhaTela !== false,
      },
      {
        id: "reacoes-tamanho", grupo: REACOES, rotulo: "Tamanho",
        controle: { tipo: "escolha", chave: "reacoesTamanho", opcoes: escolhas(["pequeno", "Pequeno"], ["medio", "Médio"], ["grande", "Grande"]) },
      },
      {
        id: "reacoes-ver", grupo: REACOES, rotulo: "Ver como fica", dica: "Mostra uma mensagem de exemplo por 5 segundos.",
        controle: { tipo: "botao", rotulo: "Mostrar na tela", acao: { verReacoes: true } },
      },
      {
        id: "fps", grupo: DESEMPENHO, rotulo: "Aviso de FPS baixo por cima do jogo", controle: { tipo: "interruptor", chave: "ofertaFpsSobreOJogoDesligada", invertido: true },
        dica: "Avisa por cima do jogo quando a live fica abaixo de 60 FPS.",
      },
      {
        id: "fps-segue", grupo: DESEMPENHO, rotulo: "Baixar o FPS se o PC não acompanha", controle: { tipo: "interruptor", chave: "fpsSegueCapturaDesligado", invertido: true },
        dica: "Se, por cerca de um minuto, a captura entrega bem menos quadros novos que o FPS da live e o encoder também falha, a live desce um degrau (90 para 60, 120 para 90). Quem assiste vê alguns segundos parado uma vez. Jogo parado ou cutscene não contam. Nunca fica abaixo de 60 sozinho. Vale na hora, também na live que está no ar.",
      },
    ],
  },
  {
    id: "assistir", rotulo: "Assistir", icone: "monitor",
    opcoes: [
      {
        id: "placa", rotulo: "Decodificar na placa de vídeo", controle: { tipo: "interruptor", chave: "decodificarNaPlaca", invertido: false },
        dica: "Deixa a imagem mais fluida. Desligue se a imagem ficar preta. Vale para a próxima live que você abrir.",
      },
      {
        id: "reacoes-outros", rotulo: "Reações sobre o vídeo", controle: { tipo: "interruptor", chave: "reacoesDosOutros", invertido: false },
        dica: "Mostra as mensagens da live sobre o vídeo que você assiste.",
      },
    ],
  },
  {
    id: "avisos", rotulo: "Avisos", icone: "sino",
    opcoes: [
      {
        id: "avisos-amigos", rotulo: "Avisos de amigos", controle: { tipo: "interruptor", chave: "avisosDesligados", invertido: true },
        dica: "Um aviso curto quando alguém liga uma live ou abre um filme. Vários avisos juntos viram um só. O sino da navegação silencia os avisos por um período; para um amigo só, use o menu do avatar dele.",
      },
    ],
  },
  {
    id: "sistema", rotulo: "Sistema", icone: "ajustes",
    opcoes: [
      { id: "versao", grupo: STREEMU, rotulo: "Versão instalada", controle: { tipo: "versao" } },
      { id: "atualizacao", grupo: STREEMU, rotulo: "Atualização", controle: { tipo: "botao", rotulo: "Procurar atualização", acao: { procurarAtualizacao: true } } }, // só com motor que procura (o app); no navegador some
      {
        id: "canal", grupo: STREEMU, rotulo: "Canal de atualização",
        controle: { tipo: "escolha", chave: "canalAtualizacao", opcoes: escolhas(["nightly", "Nightly"], ["stable", "Stable"]) },
        dica: "Stable recebe as versões compiladas no repositório público, que qualquer pessoa pode conferir. Nightly recebe as versões de teste primeiro. Por enquanto os dois recebem as mesmas atualizações.",
      },
      { id: "novidades", grupo: STREEMU, rotulo: "Novidades", controle: { tipo: "botao", rotulo: "Ver novidades", acao: { tela: "novidades" } } },
      { id: "apoiar", grupo: STREEMU, rotulo: "Apoiar o Streemu", dica: "Abre a tela do Apoiar. O apoio é anônimo e não pede conta.", controle: { tipo: "botao", rotulo: "Apoiar", acao: { tela: "apoiar" } } },
      { id: "aparelho-android", grupo: APARELHOS, rotulo: "Android", controle: { tipo: "aparelho", versao: "android" } },
      { id: "aparelho-windows", grupo: APARELHOS, rotulo: "Windows", controle: { tipo: "aparelho", versao: "windows" } },
      { id: "aparelho-web", grupo: APARELHOS, rotulo: "Navegador", controle: { tipo: "aparelho", versao: "web" } },
      {
        id: "tema", grupo: JANELA, rotulo: "Tema", dica: "Automático segue o modo dos aplicativos do Windows.",
        controle: { tipo: "escolha", chave: "tema", opcoes: escolhas(["escuro", "Escuro"], ["claro", "Claro"], ["automatico", "Automático"]) }, soComValor: true,
      },
      {
        id: "escala", grupo: JANELA, rotulo: "Escala da interface", dica: "Ctrl + e Ctrl - também mudam; Ctrl 0 volta ao normal.",
        controle: { tipo: "escolha", chave: "escala", lista: true, opcoes: escolhas(...["80", "90", "100", "110", "125", "150", "175"].map((n) => [n, `${n}%`] as const)) }, soComValor: true,
      },
      {
        id: "inicio", grupo: JANELA, rotulo: "Iniciar com o Windows", controle: { tipo: "interruptor", chave: "iniciarComWindows", invertido: false }, soComValor: true,
        dica: "O Streemu abre escondido na bandeja quando você entra no Windows.",
      },
      {
        id: "interface-antiga", grupo: JANELA, rotulo: "Interface antiga", controle: { tipo: "interruptor", chave: "interfaceAntiga", invertido: false }, soComValor: true, reinicia: true,
        dica: "Reinicia o app.",
      },
      {
        id: "firewall", grupo: REDE, rotulo: "Firewall do Windows", controle: { tipo: "firewall" },
        dica: "A sala do grupo conecta sozinha. Se os amigos não conseguem chegar até você, libere o app no Firewall do Windows.",
      },
      {
        id: "encoder", grupo: REDE, rotulo: "Encoder", dica: "Deixe em Automático, a menos que a live não comece. Vale para a próxima live e volta ao padrão quando o app abre.",
        controle: {
          tipo: "escolha", chave: "encoder", lista: true,
          opcoes: escolhas(["auto", "Automático"], ["nvenc", "NVIDIA (NVENC)"], ["amf", "AMD (AMF)"], ["qsv", "Intel (QSV)"], ["x264", "CPU (x264)"], ["mf", "Windows (Media Foundation)"]),
        },
        soComValor: true,
      },
      {
        id: "latencia", grupo: REDE, rotulo: "Latência SRT", dica: "Vale para a próxima live que você transmitir ou assistir e volta ao padrão quando o app abre.",
        controle: { tipo: "escolha", chave: "latencia", lista: true, opcoes: escolhas(["auto", "Automática"], ["80", "80 ms"], ["120", "120 ms"], ["200", "200 ms"], ["400", "400 ms"]) },
        soComValor: true,
      },
    ],
  },
  {
    id: "diagnostico", rotulo: "Diagnóstico", icone: "atividade", opcoes: [], telaPropria: "diagnostico",
  },
];

export function categoriaPorId(id: string): CategoriaDaTela | undefined {
  return CATEGORIAS.find((c) => c.id === id);
}

/** Sem app (navegador) estas ficariam vazias ou só tratam do PC: o Perfil (sem `motor.perfil`), a Live, o Assistir (placa de vídeo) e o Diagnóstico. */
const SO_DO_PC: readonly IdDaCategoria[] = ["perfil", "live", "assistir", "diagnostico"];

/** As categorias que este motor mostra (plano 045). */
export function categoriasVisiveis(temApp: boolean): readonly CategoriaDaTela[] {
  return temApp ? CATEGORIAS : CATEGORIAS.filter((c) => !SO_DO_PC.includes(c.id));
}

/** O cartão só existe para pedir algo ao app (procurar atualização, Firewall, selo de exemplo) e este motor não tem como: ele nem aparece (um botão morto só confunde). */
export function semUsoAqui(o: OpcaoDeConfig, motor: { temApp(): boolean; podeProcurarAtualizacao(): boolean }, aparelhos: readonly LinhaDeAparelho[] = []): boolean {
  if (o.controle.tipo === "aparelho") { const versao = o.controle.versao; return !aparelhos.some((l) => l.versao === versao); }
  if (o.controle.tipo === "firewall" || o.controle.tipo === "versao") return !motor.temApp(); // o navegador não tem versão instalada
  if (o.controle.tipo !== "botao") return false;
  if ("procurarAtualizacao" in o.controle.acao) return !motor.podeProcurarAtualizacao();
  if ("tela" in o.controle.acao) return o.controle.acao.tela === "apoiar" && !motor.temApp(); // a tela Apoiar é do app
  return !motor.temApp(); // o selo e as reações de exemplo são do app
}

/** A opção vale para este PC e esta conta? A bloqueada some (ex.: "Animações leves" sem a liberação das insígnias); a `soComValor` segue o valor, bloqueada ou não. */
export function opcoesDaCategoria(categoria: CategoriaDaTela, r: RespostaConfig): readonly OpcaoDeConfig[] {
  return categoria.opcoes.filter((o) => {
    if (!("chave" in o.controle)) return true;
    if (o.soComValor) return r.valores[o.controle.chave] !== undefined;
    return r.bloqueadas[o.controle.chave] === undefined; // o motor web bloqueia o que só existe no app (T13 do plano 045)
  });
}

/** Seções na ordem das opções: as seguidas com o mesmo `grupo` juntas. */
export function emGrupos(opcoes: readonly OpcaoDeConfig[]): readonly { readonly titulo?: string; readonly opcoes: readonly OpcaoDeConfig[] }[] {
  const grupos: { titulo?: string; opcoes: OpcaoDeConfig[] }[] = [];
  for (const o of opcoes) {
    const ultimo = grupos[grupos.length - 1];
    if (ultimo !== undefined && ultimo.titulo === o.grupo) ultimo.opcoes.push(o);
    else grupos.push(o.grupo === undefined ? { opcoes: [o] } : { titulo: o.grupo, opcoes: [o] });
  }
  return grupos;
}

/** O motivo de a opção estar à vista mas desabilitada agora (spec 053: a interface nova na live; encoder e latência ao vivo), ou nada. */
export function motivoDoBloqueio(o: OpcaoDeConfig, r: RespostaConfig): string | undefined {
  return o.soComValor && "chave" in o.controle ? r.bloqueadas[o.controle.chave] : undefined;
}

/** O interruptor está ligado, como a pessoa lê (a chave "desligado" é invertida). Chave ausente da resposta conta como falsa na chave. */
export function interruptorLigado(o: OpcaoDeConfig & { readonly controle: { readonly tipo: "interruptor" } }, r: RespostaConfig): boolean {
  const c = o.controle;
  const valor = r.valores[c.chave] === true;
  return c.invertido ? !valor : valor;
}

/** O valor que vai ao app para o interruptor ficar como a pessoa quer: a chave invertida manda o contrário do que se vê. */
export function valorParaEnviar(o: OpcaoDeConfig & { readonly controle: { readonly tipo: "interruptor" } }, ligado: boolean): boolean {
  return o.controle.invertido ? !ligado : ligado;
}

/** O selo "AO VIVO" como as escolhas de agora o desenham (os mesmos campos do selo real, `Ui/LiveBadge.cs`). */
export interface PreviaDoSelo {
  readonly ligado: boolean;
  readonly estilo: "bolinha" | "pilula";
  readonly tamanho: "pequeno" | "medio" | "grande";
  /** 0,30 a 1. */
  readonly opacidade: number;
  readonly piscar: boolean;
  readonly canto: "cimaEsquerda" | "cimaDireita" | "baixoEsquerda" | "baixoDireita";
  readonly fotos: boolean;
  readonly centro: boolean;
}

function uma<T extends string>(valor: unknown, lista: readonly T[], padrao: T): T {
  return (lista as readonly unknown[]).includes(valor) ? (valor as T) : padrao;
}

export function previaDoSelo(r: RespostaConfig): PreviaDoSelo {
  const v = r.valores;
  const opacidade = typeof v.seloOpacidade === "number" ? Math.min(100, Math.max(30, v.seloOpacidade)) : 75;
  return {
    ligado: comSinal(r),
    estilo: uma(v.seloEstilo, ["bolinha", "pilula"], "bolinha"),
    tamanho: uma(v.seloTamanho, ["pequeno", "medio", "grande"], "medio"),
    opacidade: opacidade / 100,
    piscar: v.seloPiscar === true,
    canto: uma(v.seloCanto, ["cimaEsquerda", "cimaDireita", "baixoEsquerda", "baixoDireita"], "cimaDireita"),
    fotos: v.seloEspectadores === true,
    centro: v.seloCentroNoUltrawide === true,
  };
}

/**
 * Um estado que chega do app (aviso ou leitura) com trocas ainda a caminho: as chaves pendentes ficam com o valor otimista da tela, senão o aviso da primeira troca desfaz a segunda.
 * Quem chama tira a chave da conta antes de aplicar a última resposta (ou a falha): aí vale o que o app disse.
 */
export function comPendentes(lido: RespostaConfig, atual: RespostaConfig | null, pendentes: ReadonlyMap<ChaveEditavel, number>): RespostaConfig {
  if (atual === null) return lido;
  const valores: Record<string, unknown> = { ...lido.valores };
  for (const [chave, quantas] of pendentes) if (quantas > 0 && atual.valores[chave] !== undefined) valores[chave] = atual.valores[chave];
  return { ...lido, valores: valores as RespostaConfig["valores"] };
}

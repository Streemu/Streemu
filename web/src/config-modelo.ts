// O que a tela de Configurações mostra, sem DOM (testável em Node): as sete categorias da 047, seção 4, as opções de cada uma e o que cada controle mostra a partir do que o app respondeu.
// Uma opção por cartão, controle à direita, sem notas: o que não se explica sozinho vira `dica` (tooltip). As opções que a web ainda não edita aparecem só leitura, com a frase de que se muda pela tela do app.

import type { CategoriaDeConfig, ChaveDeConfig, ChaveEditavel, NomeDeTela, RespostaConfig } from "./contrato";
import type { NomeDeIcone } from "./icones";

/** As sete categorias da 047, seção 4, na ordem da tela. */
export type IdDaCategoria = "perfil" | "aparencia" | "live" | "assistir" | "avisos" | "sistema" | "diagnostico";

/** As chaves que o app deixa a página mudar (F6b). Tem de ser a mesma lista do app (`ConfigDaPonte.Editaveis`); o teste confere o que a tela faz com cada uma. */
export const EDITAVEIS: readonly ChaveEditavel[] = ["dicasDeUso", "animacoesLeves", "avisosDesligados", "soQuandoMarcarSerie", "interfaceNova"];

export function ehEditavel(chave: ChaveDeConfig): chave is ChaveEditavel {
  return (EDITAVEIS as readonly string[]).includes(chave);
}

export type Controle =
  /** `invertido`: a chave diz "desligado" e a tela mostra "ligado" (ex.: `avisosDesligados`). */
  | { readonly tipo: "interruptor"; readonly chave: ChaveDeConfig; readonly invertido: boolean }
  /** Um valor em texto, só leitura (o canal de atualização). */
  | { readonly tipo: "valor"; readonly chave: "canalAtualizacao" }
  /** A versão instalada (vem do `app.iniciar`, não de `config.obter`). */
  | { readonly tipo: "versao" }
  | { readonly tipo: "botao"; readonly rotulo: string; readonly acao: { readonly tela: NomeDeTela } | { readonly abrirNoApp: CategoriaDeConfig } | { readonly procurarAtualizacao: true } };

export interface OpcaoDeConfig {
  readonly id: string;
  readonly rotulo: string;
  /** O que a opção faz, quando o rótulo não basta: vira tooltip (e texto para o leitor de tela). */
  readonly dica?: string;
  readonly controle: Controle;
  /** Spec 053: a opção só existe quando o app manda o valor (a interface nova: conta convidada e PC com WebView2); bloqueada, fica à vista, desabilitada, com o motivo no lugar da dica. */
  readonly soComValor?: boolean;
  /** Depois de mudar, o app reinicia: a tela diz isso em vez de esperar o aviso de volta. */
  readonly reinicia?: boolean;
}

/** O que a opção que reinicia o app mostra enquanto ele fecha (spec 053, seção 5). */
export const TEXTO_REINICIANDO = "O app vai reiniciar...";

export interface CategoriaDaTela {
  readonly id: IdDaCategoria;
  readonly rotulo: string;
  readonly icone: NomeDeIcone;
  readonly opcoes: readonly OpcaoDeConfig[];
  /** A categoria que o motor não tem (o Perfil no motor do navegador, que não tem `perfil`): só a frase e o botão para a tela do app. */
  readonly aindaNaoChegou?: string;
  /** A categoria tem tela própria (F9: o Diagnóstico, em `diag-tela.ts`; F7: o Perfil, em `perfil-tela.ts`, quando o motor tem `perfil`) em vez da lista de opções. */
  readonly telaPropria?: "diagnostico" | "perfil";
  /** O que o botão "Abrir no app" da categoria abre. */
  readonly abrirNoApp: CategoriaDeConfig;
}

export const FRASE_SO_LEITURA = "Mude pela tela do app por enquanto.";

export const CATEGORIAS: readonly CategoriaDaTela[] = [
  {
    id: "perfil", rotulo: "Perfil", icone: "pessoa", opcoes: [], abrirNoApp: "perfil", telaPropria: "perfil",
    aindaNaoChegou: "O Perfil ainda não está nesta tela. Abra pela tela do app por enquanto.",
  },
  {
    id: "aparencia", rotulo: "Aparência", icone: "olho", abrirNoApp: "aparencia",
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
    id: "live", rotulo: "Live", icone: "transmitir", abrirNoApp: "live",
    opcoes: [
      {
        id: "sinal", rotulo: "Sinal de ao vivo sobre a tela", controle: { tipo: "interruptor", chave: "liveBadgeHidden", invertido: true },
        dica: "Mostra um sinal de \"ao vivo\" sobre a tela enquanto você transmite.",
      },
      {
        id: "minha-live", rotulo: "Abrir a minha live ao começar", controle: { tipo: "interruptor", chave: "openMyLiveOnStart", invertido: false },
        dica: "Abre a sua live na janela de streams quando você começa a transmitir.",
      },
      {
        id: "som", rotulo: "Som nos espectadores (entra e sai)", controle: { tipo: "interruptor", chave: "somNaLiveDesligado", invertido: true },
        dica: "Toca um som nos espectadores quando alguém entra ou sai da sua live. O som toca no Streemu de quem assiste (quem acabou de entrar não o ouve) e o sino de silenciar dele o cala. Quem está numa versão antiga não ouve.",
      },
      {
        id: "fps", rotulo: "Aviso de FPS baixo por cima do jogo", controle: { tipo: "interruptor", chave: "ofertaFpsSobreOJogoDesligada", invertido: true },
        dica: "Avisa por cima do jogo quando a live fica abaixo de 60 FPS.",
      },
      {
        id: "fps-segue", rotulo: "Baixar o FPS se o PC não acompanha", controle: { tipo: "interruptor", chave: "fpsSegueCapturaDesligado", invertido: true },
        dica: "Se, por cerca de um minuto, a captura entrega bem menos quadros novos que o FPS da live e o encoder também falha, a live desce um degrau (90 para 60, 120 para 90). Quem assiste vê alguns segundos parado uma vez. Jogo parado ou cutscene não contam. Nunca fica abaixo de 60 sozinho. Para mudar, use Transmitir > Avançados.",
      },
    ],
  },
  {
    id: "assistir", rotulo: "Assistir", icone: "monitor", abrirNoApp: "assistir",
    opcoes: [
      {
        id: "placa", rotulo: "Decodificar na placa de vídeo", controle: { tipo: "interruptor", chave: "decodificarNaPlaca", invertido: false },
        dica: "Deixa a imagem mais fluida. Desligue se a imagem ficar preta.",
      },
    ],
  },
  {
    id: "avisos", rotulo: "Avisos", icone: "sino", abrirNoApp: "avisos",
    opcoes: [
      {
        id: "avisos-amigos", rotulo: "Avisos de amigos", controle: { tipo: "interruptor", chave: "avisosDesligados", invertido: true },
        dica: "Um aviso curto quando alguém liga uma live ou abre um filme. Vários avisos juntos viram um só. O sino da navegação silencia os avisos por um período; para um amigo só, use o menu do avatar dele.",
      },
    ],
  },
  {
    id: "sistema", rotulo: "Sistema", icone: "ajustes", abrirNoApp: "sistema",
    opcoes: [
      { id: "versao", rotulo: "Versão instalada", controle: { tipo: "versao" } },
      { id: "atualizacao", rotulo: "Atualização", controle: { tipo: "botao", rotulo: "Procurar atualização", acao: { procurarAtualizacao: true } } }, // só com motor que procura (o app); no navegador some
      { id: "novidades", rotulo: "Novidades", controle: { tipo: "botao", rotulo: "Ver novidades", acao: { tela: "novidades" } } },
      { id: "apoiar", rotulo: "Apoiar o Streemu", dica: "Abre a tela do Apoiar. O apoio é anônimo e não pede conta.", controle: { tipo: "botao", rotulo: "Apoiar", acao: { tela: "apoiar" } } },
      {
        id: "canal", rotulo: "Canal de atualização", controle: { tipo: "valor", chave: "canalAtualizacao" },
        dica: "Stable recebe as versões compiladas no repositório público, que qualquer pessoa pode conferir. Nightly recebe as versões de teste primeiro. Por enquanto os dois recebem as mesmas atualizações.",
      },
      {
        id: "inicio", rotulo: "Iniciar com o Windows", controle: { tipo: "interruptor", chave: "iniciarComWindows", invertido: false },
        dica: "O Streemu abre escondido na bandeja quando você entra no Windows.",
      },
      {
        id: "interface-nova", rotulo: "Interface nova (beta)", controle: { tipo: "interruptor", chave: "interfaceNova", invertido: false }, soComValor: true, reinicia: true,
        dica: "Reinicia o app.",
      },
      {
        id: "firewall", rotulo: "Firewall", controle: { tipo: "botao", rotulo: "Abrir no app", acao: { abrirNoApp: "firewall" } },
        dica: "A sala do grupo conecta sozinha. Se os amigos não conseguem chegar até você, libere o app no Firewall do Windows.",
      },
    ],
  },
  {
    id: "diagnostico", rotulo: "Diagnóstico", icone: "atividade", opcoes: [], abrirNoApp: "diagnostico", telaPropria: "diagnostico",
  },
];

export function categoriaPorId(id: string): CategoriaDaTela | undefined {
  return CATEGORIAS.find((c) => c.id === id);
}

/** As categorias que este motor mostra. Sem app (navegador) o Diagnóstico some: ele é do PC (plano 045). */
export function categoriasVisiveis(temApp: boolean): readonly CategoriaDaTela[] {
  return temApp ? CATEGORIAS : CATEGORIAS.filter((c) => c.telaPropria !== "diagnostico");
}

/** O cartão só existe para pedir algo ao app (abrir uma tela dele ou procurar atualização) e este motor não tem app: no navegador ele nem aparece (um botão morto só confunde). */
export function soAbreNoApp(o: OpcaoDeConfig, motor: { podeAbrirNoApp(): boolean; podeProcurarAtualizacao(): boolean }): boolean {
  if (o.controle.tipo !== "botao") return false;
  if ("procurarAtualizacao" in o.controle.acao) return !motor.podeProcurarAtualizacao();
  return "abrirNoApp" in o.controle.acao && !motor.podeAbrirNoApp();
}

/** A opção vale para esta conta agora? A bloqueada some da tela, como a tela do app esconde o cartão (ex.: "Animações leves" sem a liberação das insígnias). */
export function opcoesDaCategoria(categoria: CategoriaDaTela, r: RespostaConfig): readonly OpcaoDeConfig[] {
  return categoria.opcoes.filter((o) => {
    if (!("chave" in o.controle)) return true;
    if (o.soComValor) return r.valores[o.controle.chave] !== undefined; // spec 053: some sem o valor; bloqueada (live) fica à vista, desabilitada
    return r.bloqueadas[o.controle.chave] === undefined; // interruptor e valor: o motor web bloqueia o que só existe no app (T13 do plano 045)
  });
}

/** O motivo de a opção estar à vista mas desabilitada agora (spec 053: a interface nova durante a live), ou nada. */
export function motivoDoBloqueio(o: OpcaoDeConfig, r: RespostaConfig): string | undefined {
  return o.soComValor && "chave" in o.controle ? r.bloqueadas[o.controle.chave] : undefined;
}

/** A opção muda pela página? Só o interruptor de uma chave editável. Todo o resto aparece desabilitado (ou é botão). */
export function opcaoEditavel(o: OpcaoDeConfig): boolean {
  return o.controle.tipo === "interruptor" && ehEditavel(o.controle.chave);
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

/** O texto do canal de atualização como a tela do app o escreve ("Nightly" e "Stable"). */
export function rotuloDoCanal(valor: boolean | string | undefined): string {
  return valor === "stable" ? "Stable" : "Nightly";
}

/** A categoria tem alguma opção só leitura (interruptor ou valor que a web ainda não edita)? Então a frase "mude pela tela do app" aparece. */
export function temSoLeitura(categoria: CategoriaDaTela, r: RespostaConfig): boolean {
  return opcoesDaCategoria(categoria, r).some((o) => (o.controle.tipo === "interruptor" && !ehEditavel(o.controle.chave)) || o.controle.tipo === "valor");
}

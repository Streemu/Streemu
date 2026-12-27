// As reações na live (spec 041): os tipos do módulo `reacoes` e as regras puras do campo e da conversa, sem DOM (testáveis em Node). Quem limita, limpa e conta de verdade é o app.

export interface MensagemDaConversa {
  readonly n: number;
  readonly nome: string;
  /** Cor do nome em hex, ou nulo. */
  readonly cor: string | null;
  readonly texto: string;
  /** Epoch em ms. */
  readonly quando: number;
  readonly eu: boolean;
  /** A mesma pessoa mandando o mesmo texto em seguida: ×2, ×3. */
  readonly vezes: number;
  readonly silenciado: boolean;
}

/** O estado do módulo `reacoes` (a conversa da própria live). */
export interface EstadoDasReacoes {
  readonly aoVivo: boolean;
  readonly permitidas: boolean;
  readonly naMinhaTela: boolean;
  /** Por que as mensagens não aparecem sobre o jogo, ou nulo. */
  readonly foraDaTela: string | null;
  /** Espectadores cujo app sabe reagir. */
  readonly podem: number;
  readonly mensagens: readonly MensagemDaConversa[];
  readonly silenciados: readonly { readonly id: string; readonly nome: string }[];
}

/** Em unidades UTF-16, como o app (`Net/Reacoes.cs`). */
export const MAXIMO_DO_TEXTO = 140;
export const EMOJIS_RAPIDOS: readonly string[] = ["👍", "😂", "😮", "❤️", "🔥", "👏"];
export const DICA_DOS_EMOJIS = "Win + . abre todos os emojis";

/** Uma linha só e no máximo `maximo` unidades, sem partir um emoji composto (bandeira, família, tom de pele) ao meio. */
export function limitarTexto(texto: string, maximo = MAXIMO_DO_TEXTO): string {
  const linha = texto.replace(/[\r\n\u2028\u2029]+/g, " ");
  if (linha.length <= maximo) return linha;
  let saida = "";
  for (const { segment } of new Intl.Segmenter("pt-BR", { granularity: "grapheme" }).segment(linha)) {
    if (saida.length + segment.length > maximo) break;
    saida += segment;
  }
  return saida;
}

/** O que vai ao app; vazio = não há o que mandar. */
export const textoParaEnviar = (texto: string): string => limitarTexto(texto).trim();

const LARGURA_SEM_EMOJIS = 260; // campo com um mínimo útil, enviar, olho, fechar e os respiros
const LARGURA_DO_EMOJI = 34;

/** Quantos emojis de um clique cabem numa barra desta largura (px CSS) sem transbordar. */
export function quantosEmojis(largura: number): number {
  const cabem = Math.floor((largura - LARGURA_SEM_EMOJIS) / LARGURA_DO_EMOJI);
  return Number.isFinite(cabem) ? Math.min(EMOJIS_RAPIDOS.length, Math.max(0, cabem)) : 0;
}

/**
 * O que um estado novo do palco faz com o campo: só outra live o fecha e apaga. Quando a live para de aceitar (a ligação oscilou, o host desligou) o campo aberto fica: fechá-lo no meio da escrita
 * jogaria as letras seguintes nos atalhos da live (F tela cheia, M mudo). Quem recusa o envio, com o motivo, é o app.
 */
export const campoNoEstadoNovo = (anterior: string | null, atual: string): "manter" | "limpar" => (anterior !== null && anterior !== atual ? "limpar" : "manter");

/** Em tela cheia e na janela pequena o campo mora na faixa solta: o palco pede ao app (`compor`) em vez de abrir na própria barra. */
export function ondeReagir(live: { readonly id: string; readonly reacoes: boolean; readonly pequena: boolean } | undefined, telaCheia: string | null): "barra" | "compor" | null {
  if (live === undefined || !live.reacoes) return null;
  return live.pequena || telaCheia === live.id ? "compor" : "barra";
}

/** A lista rola sozinha só para quem já estava no fim (quem subiu para reler fica onde está). */
export const estaNoFim = (topo: number, altura: number, total: number): boolean => total - topo - altura <= 8;

export function fraseDeConversaVazia(e: Pick<EstadoDasReacoes, "podem">): string {
  return e.podem === 0 ? "Ninguém assistindo pode reagir agora." : "Ninguém mandou nada ainda.";
}

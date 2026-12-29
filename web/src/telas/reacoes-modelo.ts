// As reações na live (spec 041): os tipos do módulo `reacoes` e as regras puras do campo e da conversa, sem DOM (testáveis em Node). Quem limita, limpa e conta de verdade é o app.

import { acharEmote } from "./emotes-modelo";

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
  /** Os ids dos emotes de grupo desta mensagem (spec 061, 6.6): nome e id. */
  readonly emotes?: Readonly<Record<string, string>> | null;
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
  /** Os emotes podem se mexer (a pessoa não pediu menos animação no app nem no Windows). */
  readonly animarEmotes: boolean;
  readonly mensagens: readonly MensagemDaConversa[];
  readonly silenciados: readonly { readonly id: string; readonly nome: string }[];
}

/** Em unidades UTF-16, como o app (`Net/Reacoes.cs`). */
export const MAXIMO_DO_TEXTO = 140;
export const EMOJIS_RAPIDOS: readonly string[] = ["👍", "😂", "😮", "❤️", "🔥", "👏"];
export const DICA_DOS_EMOJIS = "Win + . abre todos os emojis";

export const codigoDoEmote = (nome: string): string => `:${nome}:`;

export interface PedacoDeReacao { readonly texto: string; readonly emote: string | null }

/** A mensagem em pedaços, como o app (`Partir`): juntar os `texto` devolve o original. Só o código de um emote do catálogo (`emotes-modelo`) vira emote. */
export function partirEmEmotes(texto: string, ids?: Readonly<Record<string, string>> | null): PedacoDeReacao[] {
  const pedacos: PedacoDeReacao[] = [];
  const codigo = /:([a-z][a-z0-9_]{1,19}):/g;
  let solto = 0;
  for (let m = codigo.exec(texto); m !== null; m = codigo.exec(texto)) {
    const nome = m[1]!;
    if (acharEmote(nome, ids?.[nome]) === null) { codigo.lastIndex = m.index + 1; continue; } // o ":" do fim pode abrir o próximo
    if (m.index > solto) pedacos.push({ texto: texto.slice(solto, m.index), emote: null });
    pedacos.push({ texto: m[0], emote: nome });
    solto = codigo.lastIndex;
  }
  if (solto < texto.length) pedacos.push({ texto: texto.slice(solto), emote: null });
  return pedacos;
}

/** Uma linha só e no máximo `maximo` unidades, sem partir um emoji composto (bandeira, família, tom de pele) nem o código de um emote ao meio. */
export function limitarTexto(texto: string, maximo = MAXIMO_DO_TEXTO): string {
  const linha = texto.replace(/[\r\n\u2028\u2029]+/g, " ");
  if (linha.length <= maximo) return linha;
  let saida = "";
  for (const { segment } of new Intl.Segmenter("pt-BR", { granularity: "grapheme" }).segment(linha)) {
    if (saida.length + segment.length > maximo) break;
    saida += segment;
  }
  let inicio = 0;
  for (const p of partirEmEmotes(linha)) {
    if (p.emote !== null && inicio < saida.length && inicio + p.texto.length > saida.length) return linha.slice(0, inicio);
    inicio += p.texto.length;
  }
  return saida;
}

/** O que vai ao app; vazio = não há o que mandar. */
export const textoParaEnviar = (texto: string): string => limitarTexto(texto).trim();

/** O código no lugar do cursor (ou da seleção), com espaço onde faltar em volta. Nulo = não cabe inteiro, e nada muda. */
export function inserirEmote(texto: string, inicio: number, fim: number, id: string): { texto: string; cursor: number } | null {
  const antes = texto.slice(0, inicio), depois = texto.slice(fim);
  const novo = (antes !== "" && !/\s$/.test(antes) ? " " : "") + codigoDoEmote(id) + (depois !== "" && !/^\s/.test(depois) ? " " : "");
  const saida = antes + novo + depois;
  return saida.length > MAXIMO_DO_TEXTO ? null : { texto: saida, cursor: antes.length + novo.length };
}

const LARGURA_SEM_EMOJIS = 260; // campo com um mínimo útil, enviar, olho, fechar e os respiros
const LARGURA_DO_EMOJI = 34;
const LARGURA_DO_BOTAO_DOS_EMOTES = 36;

/** Numa barra estreita demais até para o botão dos emotes, ele some. */
export const cabeOBotaoDosEmotes = (largura: number): boolean => largura >= LARGURA_SEM_EMOJIS + LARGURA_DO_BOTAO_DOS_EMOTES;

/** Quantos emojis de um clique cabem numa barra desta largura (px CSS) sem transbordar, contando o botão dos emotes. */
export function quantosEmojis(largura: number): number {
  const cabem = Math.floor((largura - LARGURA_SEM_EMOJIS - LARGURA_DO_BOTAO_DOS_EMOTES) / LARGURA_DO_EMOJI);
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

/** Redesenha a lista sem soltá-la do fim: a conta é de antes (a imagem que chega faz a linha crescer). Quem subiu para reler fica onde está. */
export function semSoltarDoFim(lista: { scrollTop: number; readonly clientHeight: number; readonly scrollHeight: number }, refazer: () => void): void {
  const noFim = estaNoFim(lista.scrollTop, lista.clientHeight, lista.scrollHeight);
  refazer();
  if (noFim) lista.scrollTop = lista.scrollHeight;
}

export function fraseDeConversaVazia(e: Pick<EstadoDasReacoes, "podem">): string {
  return e.podem === 0 ? "Ninguém assistindo pode reagir agora." : "Ninguém mandou nada ainda.";
}

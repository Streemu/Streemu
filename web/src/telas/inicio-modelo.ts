// A Início sem DOM: o estado que o app manda (CONTRATO-INTERFACE, "Início") e as decisões da tela, para os testes rodarem no Node.

export interface PessoaNoInicio {
  readonly id: string;
  readonly nome: string;
  /** Nome da cor do nome (spec 042), ou nulo. */
  readonly cor: string | null;
  /** PNG pequeno em `data:`, ou nulo. */
  readonly avatar: string | null;
}

export interface LiveNoInicio extends PessoaNoInicio {
  readonly jogo: string;
  readonly qualidade: string;
  /** Há quanto tempo está no ar, já escrito pelo app ("agora", "12 min"). */
  readonly tempo: string;
  readonly assistindo: number;
  readonly vendo: boolean;
  readonly abrindo: boolean;
  /** Já há ligação, mas o player ainda não abriu: dá para desistir. */
  readonly podeDesistir: boolean;
  /** Versão da miniatura; os bytes vêm por `inicio.miniatura`. */
  readonly miniatura: string | null;
  /** Quem assiste, quando o app sabe (só das lives que estou vendo). */
  readonly pessoas: readonly PessoaNoInicio[];
}

export interface MinhaLive {
  readonly jogo: string;
  readonly qualidade: string;
  readonly tempo: string;
  readonly assistindo: number;
  readonly previa: boolean;
  readonly privada: boolean;
  /** Dá para copiar o link da live agora (spec 059). Quem decide é o app. */
  readonly linkDaLive: boolean;
  /** A live pelo navegador: a prévia dela fica na tela Transmitir, sem o botão daqui. */
  readonly semPrevia?: boolean;
}

export interface Convite {
  readonly id: string;
  readonly nome: string;
  readonly conectando: boolean;
}

export interface EstadoDoInicio {
  /** `apoio` falso (só o navegador manda, com outra aba aberta) esconde o "Se demorar, confira a sua internet". */
  readonly sala: { readonly situacao: "ligada" | "fora" | "semGrupo"; readonly frase: string; readonly apoio?: boolean };
  readonly aviso: { readonly texto: string; readonly atencao: boolean } | null;
  readonly lives: readonly LiveNoInicio[];
  readonly minha: MinhaLive | null;
  /** Este navegador transmite (o app sempre transmite, e não manda). */
  readonly podeTransmitir?: boolean;
  readonly convites: readonly Convite[];
  readonly assistirTodos: boolean;
  readonly palcoCheio: boolean;
  /** "Animações leves" ligada. */
  readonly leve: boolean;
}

export interface Miniatura {
  readonly versao: string | null;
  readonly dados?: string;
}

/**
 * A ordem dos cartões enquanto a tela está aberta: quem já estava fica onde estava e quem chega entra no fim, para o cartão não sair de baixo do mouse.
 * `anterior` vazio (primeira vez, ou voltando à tela) usa a ordem do app (por apelido).
 */
export function ordenarEstavel<T extends { readonly id: string }>(anterior: readonly string[], lives: readonly T[]): T[] {
  const porId = new Map(lives.map((l) => [l.id, l]));
  const mantidas = anterior.flatMap((id) => porId.get(id) ?? []);
  const ja = new Set(mantidas.map((l) => l.id));
  return [...mantidas, ...lives.filter((l) => !ja.has(l.id))];
}

export type AcaoDaLive = "assistir" | "voltar" | "abrindo" | "desistir" | "cheio";

export function acaoDaLive(live: Pick<LiveNoInicio, "vendo" | "abrindo" | "podeDesistir">, palcoCheio: boolean): AcaoDaLive {
  if (live.vendo) return "voltar";
  if (live.abrindo) return live.podeDesistir ? "desistir" : "abrindo";
  return palcoCheio ? "cheio" : "assistir";
}

export const textoDeAssistindo = (n: number): string => (n <= 0 ? "Ninguém assistindo" : n === 1 ? "1 assistindo" : `${n} assistindo`);

export const textoDeApoio = (lives: number): string | null => (lives <= 0 ? null : lives === 1 ? "1 ao vivo agora" : `${lives} ao vivo agora`);

/** O que ocupa o lugar dos cartões quando não há live de amigo. `semGrupo`: o vazio com a Mumu e "Abrir Grupos". `nada`: o aviso da sala já explica (fora do ar, ou sem grupo com a minha live). */
export function vazioDoInicio(e: Pick<EstadoDoInicio, "sala" | "lives" | "minha">): "mumu" | "so" | "semGrupo" | "nada" | null {
  if (e.lives.length > 0) return null;
  if (e.sala.situacao === "semGrupo" && e.minha === null) return "semGrupo";
  if (e.sala.situacao !== "ligada") return "nada";
  return e.minha === null ? "mumu" : "so";
}

/** A largura da área (px) a partir da qual o Início leva a preparação da transmissão à direita: a mesma regra da tela antiga (400 das lives + 600). */
export const LARGURA_DO_PAINEL = 1000;

/** O painel "Transmitir" só existe no app (o navegador não transmite), com espaço, com grupo e sem a própria live no ar (aí a coluna é a "Sua transmissão"). */
export const mostraPainel = (temApp: boolean, largura: number, e: Pick<EstadoDoInicio, "sala" | "minha">): boolean =>
  temApp && largura >= LARGURA_DO_PAINEL && e.minha === null && e.sala.situacao !== "semGrupo";

/** Miniaturas a pedir: as que mudaram de versão e não estão a caminho. */
export function miniaturasAPedir(lives: readonly Pick<LiveNoInicio, "id" | "miniatura">[], tenho: ReadonlyMap<string, string>, pedindo: ReadonlySet<string>): string[] {
  return lives.filter((l) => l.miniatura !== null && tenho.get(l.id) !== l.miniatura && !pedindo.has(l.id)).map((l) => l.id);
}

/**
 * O tempo de um clique duplo: só ele pode cair no que acabou de entrar debaixo do mouse. Curto de propósito e sem aviso na tela: a pessoa clica e acontece
 * (decisão de 2026-12-27; eram 1500 ms, com um "Clique de novo").
 */
export const PRAZO_DE_ACOMODACAO_MS = 400;
export const cliqueCedoDemais = (mudouEm: number, agora: number): boolean => agora - mudouEm < PRAZO_DE_ACOMODACAO_MS;

/** Onde um botão (ou a imagem de uma live) estava até a tela mudar. `alvo` diz quem era: o mesmo alvo, noutro lugar ou refeito, não conta como outro. */
export interface LugarAntigo {
  readonly alvo: unknown;
  readonly left: number;
  readonly top: number;
  readonly right: number;
  readonly bottom: number;
  /** Até quando ele esteve ali. */
  readonly ate: number;
}

/**
 * O que estava há pouco debaixo deste clique, se era OUTRO alvo: aí o clique era para ele. Só a tela ter mudado não basta: um botão que ficou parado, ou que apareceu onde não havia
 * nada, tem de responder na hora (relato de 2026-12-26: Assistir e Parar transmissão pediam um segundo clique).
 */
export function outroAlvoAqui(lugares: readonly LugarAntigo[], alvo: unknown, x: number, y: number, agora: number): LugarAntigo | null {
  // do mais novo para o mais velho: o que ela via por último
  return [...lugares].reverse().find((l) => l.alvo !== alvo && cliqueCedoDemais(l.ate, agora) && x >= l.left && x < l.right && y >= l.top && y < l.bottom) ?? null;
}

/** O que, se mudar, empurra os cartões de lugar: é a hora de anotar onde cada botão estava. */
export const assinaturaDoLayout = (e: Pick<EstadoDoInicio, "convites" | "aviso" | "lives" | "minha" | "sala">): string =>
  [e.sala.situacao, e.aviso === null ? "" : "aviso", e.minha === null ? "" : `minha:${e.minha.previa}:${e.minha.linkDaLive}`, ...e.convites.map((c) => `c:${c.id}`), ...e.lives.map((l) => l.id).sort()].join("|");

/** Muda quando muda quem assiste, o nome de alguém ou a foto (o fim de todo PNG é igual, por isso o resumo é do texto inteiro). */
export const chaveDosRostos = (pessoas: readonly PessoaNoInicio[]): string => pessoas.map((p) => `${p.id}:${p.nome}:${resumo(p.avatar ?? "")}`).join(",");

function resumo(texto: string): string {
  let h = 0x811c9dc5;
  for (let i = 0; i < texto.length; i++) h = Math.imul(h ^ texto.charCodeAt(i), 0x01000193);
  return `${texto.length}.${(h >>> 0).toString(36)}`;
}

export const inicialDe = (nome: string): string => (Array.from(nome.trim())[0] ?? "?").toLocaleUpperCase("pt-BR");

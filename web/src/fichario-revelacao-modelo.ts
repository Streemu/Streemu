// Spec 054, fatia 1: o modelo puro da revelação de carta nova no fichário (sem DOM, sem ponte). Calcula o próximo bolso livre, a fila, o estado de cada carta e o selo.
// A tela (fatias 3 e 4) só desenha o que este arquivo decide; a geometria dos bolsos é a de `fichario-modelo.ts`.
import type { InsigniaDoPerfil, NovaDoPerfil } from "./contrato";
import { POR_FOLHA, vistaDoItem } from "./fichario-modelo";

export type Raridade = InsigniaDoPerfil["raridade"];
/** De onde veio a carta: `nivel` (5, 10, 20...) vem antes do `sorteio` do mesmo nível (decisão 5). O contrato ainda não diz a origem; sem ela vale `sorteio`. */
export type OrigemDaCarta = "nivel" | "sorteio";

/** Uma carta nova como o modelo a recebe. */
export interface CartaNova {
  readonly id: string;
  readonly raridade: Raridade;
  readonly origem?: OrigemDaCarta;
}

/** O selo da barra não passa de "9+". */
export const TETO_DO_SELO = 9;

const PESO_DA_RARIDADE: Readonly<Record<Raridade, number>> = { comum: 0, incomum: 1, rara: 2, ultrarara: 3, unica: 4 };

/** Onde fica um bolso: o índice na lista do fichário, a vista, a folha dentro da vista (0 ou 1) e a posição na folha (0 a 8). */
export interface LugarDoBolso {
  readonly indice: number;
  readonly vista: number;
  readonly folha: number;
  readonly posicao: number;
}

/** O lugar do bolso de índice `indice` (a mesma conta de `folhasDaVista`: 9 bolsos por folha, `folhas` folhas por vista). */
export function lugarDoBolso(indice: number, folhas: 1 | 2): LugarDoBolso {
  const i = Math.max(0, Math.trunc(Number.isFinite(indice) ? indice : 0));
  const naVista = i % (folhas * POR_FOLHA);
  return { indice: i, vista: vistaDoItem(i, folhas), folha: Math.floor(naVista / POR_FOLHA), posicao: naVista % POR_FOLHA };
}

/** O próximo bolso livre: o primeiro depois das cartas que a conta já tinha (as obtidas vêm antes dos versos de "falta" em `bolsosDoFichario`). */
export const proximoBolsoLivre = (jaTinha: number, folhas: 1 | 2): LugarDoBolso => lugarDoBolso(jaTinha, folhas);

/** A fila: da mais comum para a melhor; na mesma raridade, as de nível antes das do sorteio; empate mantém a ordem de chegada. Não muda a lista de entrada. */
export function ordenarFila(novas: readonly CartaNova[]): CartaNova[] {
  return novas
    .map((c, k) => ({ c, k }))
    .sort((a, b) => PESO_DA_RARIDADE[a.c.raridade] - PESO_DA_RARIDADE[b.c.raridade] || pesoDeOrigem(a.c) - pesoDeOrigem(b.c) || a.k - b.k)
    .map((x) => x.c);
}
const pesoDeOrigem = (c: CartaNova): number => (c.origem === "nivel" ? 0 : 1);

/** Um passo da fila já com o lugar onde a carta assenta. `repetida`: já existe um bolso dela (não ocupa bolso novo; no fim soma +1 nele). */
export interface PassoDaFila {
  readonly id: string;
  readonly raridade: Raridade;
  readonly repetida: boolean;
  readonly lugar: LugarDoBolso;
}

/**
 * Monta a fila de revelação. `idsQueJaTinha`: as obtidas de antes, na ordem do fichário (sem as novas); a primeira carta nova não repetida assenta no bolso seguinte a elas, a próxima no outro, e assim por diante.
 * Carta cujo id já está em `idsQueJaTinha`, ou já apareceu antes na fila, é repetida: usa o bolso que já existe e não gasta bolso novo.
 */
export function montarFila(novas: readonly CartaNova[], idsQueJaTinha: readonly string[], folhas: 1 | 2): PassoDaFila[] {
  const bolso = new Map<string, number>();
  idsQueJaTinha.forEach((id, k) => { if (!bolso.has(id)) bolso.set(id, k); });
  let proximo = bolso.size;
  return ordenarFila(novas).map((c) => {
    const existente = bolso.get(c.id);
    if (existente !== undefined) return { id: c.id, raridade: c.raridade, repetida: true, lugar: lugarDoBolso(existente, folhas) };
    bolso.set(c.id, proximo);
    return { id: c.id, raridade: c.raridade, repetida: false, lugar: lugarDoBolso(proximo++, folhas) };
  });
}

/** Quantas cópias o bolso mostra ("x2") depois que a repetida se funde nele: as que tinha mais uma por repetida virada. */
export const copiasDepoisDe = (copiasAntes: number, repetidasViradas: number): number => Math.max(1, Math.trunc(copiasAntes)) + Math.max(0, Math.trunc(repetidasViradas));

// ---------------------------------------------------------------- o estado da sessão de revelação

export type EstadoDaCarta = "deCostas" | "virada";

export interface SessaoDeRevelacao {
  readonly fila: readonly PassoDaFila[];
  readonly estados: Readonly<Record<string, EstadoDaCarta>>;
  /** Cartas que já assentaram no bolso (o voo acabou). Uma carta virada que ainda não assentou está no ar: o bolso espera vazio. */
  readonly entrou: readonly string[];
}

export const iniciarSessao = (fila: readonly PassoDaFila[]): SessaoDeRevelacao => ({ fila, estados: Object.fromEntries(fila.map((p) => [p.id, "deCostas" as const])), entrou: [] });

/** A carta assentou no bolso (o voo acabou, ou a pessoa fechou a revelação e ela entrou direto). */
export const assentar = (s: SessaoDeRevelacao, id: string): SessaoDeRevelacao => (s.entrou.includes(id) || !(id in s.estados) ? s : { ...s, entrou: [...s.entrou, id] });

/** A carta virou (é aqui, e só aqui, que o app manda a "vista"; a spec 7). Virar uma já virada não muda nada. Ela só assenta no bolso depois do voo (`assentar`). */
export const virar = (s: SessaoDeRevelacao, id: string): SessaoDeRevelacao => (s.estados[id] !== "deCostas" ? s : { ...s, estados: { ...s.estados, [id]: "virada" } });

/** As cartas de costas, na ordem da fila. */
export const deCostas = (s: SessaoDeRevelacao): PassoDaFila[] => s.fila.filter((p) => s.estados[p.id] === "deCostas");

/** A próxima de costas depois de `id` (ou a primeira de costas, sem `id`); nulo quando acabou. */
export function proximaDeCostas(s: SessaoDeRevelacao, depoisDe?: string): PassoDaFila | null {
  const de = depoisDe === undefined ? -1 : s.fila.findIndex((p) => p.id === depoisDe);
  return s.fila.slice(de + 1).find((p) => s.estados[p.id] === "deCostas") ?? null;
}

export const acabou = (s: SessaoDeRevelacao): boolean => deCostas(s).length === 0;

// ---------------------------------------------------------------- o selo

/** O número do selo da barra: 0 = sem selo (volta o NOVO da Mumu), 1 a 9, e "9+" acima disso. */
export function textoDoSelo(novas: number): string | null {
  const n = Math.trunc(Number.isFinite(novas) ? novas : 0);
  if (n <= 0) return null;
  return n > TETO_DO_SELO ? `${TETO_DO_SELO}+` : String(n);
}

/** O nome do selo para o leitor de tela (spec 8): "Insígnias, 3 novas". */
export function nomeDoSelo(novas: number): string {
  const n = Math.max(0, Math.trunc(Number.isFinite(novas) ? novas : 0));
  return n === 0 ? "Insígnias" : `Insígnias, ${n} ${n === 1 ? "nova" : "novas"}`;
}

// ---------------------------------------------------------------- a ligação com a tela (fatia 3)

/**
 * Os tempos do que é da casca, em ms, num lugar só (ajustar depois de ver no app): o voo da carta virada até o bolso e o assento. A virada, a música e o efeito por raridade são da revelação de sempre
 * (spec 042, 14), que a casca só hospeda. Tudo roda em transform/opacity (WAAPI). Modo leve e movimento reduzido: só `fade` (cruzamento de ~150 ms), sem voo.
 */
export const TEMPOS_DA_REVELACAO = {
  /** O voo da carta do centro até o bolso (passa um pouco do alvo e assenta: o "tuc"). */
  voo: 520,
  /** A repetida usa este fator do voo. */
  fatorDaRepetida: 0.6,
  /** A pausa entre o voo e a repetida se fundir no bolso, e quanto a fusão (com o "+1") dura. */
  pausaDaFusao: 60,
  fusao: 260,
  mais: 620,
  fade: 150,
  /** "Virar todas": as cartas da folha assentam em `lote`, uma depois da outra a cada `lotePasso`. */
  lote: 240,
  lotePasso: 70,
} as const;

export interface TemposDaCarta { readonly voo: number; readonly pausa: number; readonly fusao: number; readonly mais: number }

/** Os tempos de uma carta: a repetida tem o voo mais curto (spec 6.4, decisão 3). */
export function temposDaCarta(repetida: boolean): TemposDaCarta {
  const t = TEMPOS_DA_REVELACAO;
  return { voo: Math.round(t.voo * (repetida ? t.fatorDaRepetida : 1)), pausa: t.pausaDaFusao, fusao: t.fusao, mais: t.mais };
}

/** O nome da raridade para o leitor de tela. */
export const nomeDaRaridade = (r: Raridade): string => (r === "unica" ? "única" : r);

/** O que o leitor de tela ouve quando a carta vira (spec 8). */
export const anuncioDaVirada = (nome: string, r: Raridade): string => `Nova insígnia: ${nome}, ${nomeDaRaridade(r)}`;

const RARIDADES: readonly string[] = ["comum", "incomum", "rara", "ultrarara", "unica"];

/** A insígnia que a ponte descreve numa nova (nome, raridade e camadas só vêm para as da própria conta). Nulo = o app não disse o bastante: a carta fica sem revelação (o aviso de sempre). */
export function insigniaDaNova(n: NovaDoPerfil): InsigniaDoPerfil | null {
  if (typeof n.nome !== "string" || n.nome === "" || typeof n.raridade !== "string" || !RARIDADES.includes(n.raridade)) return null;
  return { id: n.id, nome: n.nome, raridade: n.raridade, arte: n.arte ?? null, nivel: n.nivel ?? 0, moldura: null, copias: 1, ...(n.carta === undefined ? {} : { carta: n.carta }) };
}

/** A lista do fichário durante a revelação: as novas de bolso próprio saem de onde estavam e ficam no fim, na ordem da fila, para o bolso não mudar de lugar entre uma leitura e outra. A repetida não muda nada (o bolso dela já existe). */
export function listaComRevelacao(obtidas: readonly InsigniaDoPerfil[], s: SessaoDeRevelacao | null, detalhes: ReadonlyMap<string, InsigniaDoPerfil>): InsigniaDoPerfil[] {
  if (s === null) return [...obtidas];
  const novos = s.fila.filter((p) => !p.repetida).map((p) => p.id);
  const fora = new Set(novos);
  const extra = novos.map((id) => obtidas.find((i) => i.id === id) ?? detalhes.get(id)).filter((i): i is InsigniaDoPerfil => i !== undefined);
  return [...obtidas.filter((i) => !fora.has(i.id)), ...extra];
}

/** A sessão ao ler de novo: as cartas que já assentaram no bolso nesta sessão do app (`jaEntraram`) não voltam a ser reservadas se o app ainda as lista como novas. */
export function retomarSessao(fila: readonly PassoDaFila[], jaEntraram: ReadonlySet<string>): SessaoDeRevelacao {
  const s = iniciarSessao(fila);
  return { ...s, entrou: fila.filter((p) => jaEntraram.has(p.id)).map((p) => p.id) };
}

/**
 * Como a carta nova aparece no bolso agora: `costas` (ainda não virada: o verso, que reabre a revelação), `reservado` (virada e a caminho do bolso: ele espera vazio) ou nulo (já assentou: é um bolso comum).
 * A tela troca `costas` por `reservado` enquanto a revelação está aberta (o verso mora nela, não no bolso).
 */
export type PapelNaTela = "reservado" | "costas";

export function papelNaTela(s: SessaoDeRevelacao, id: string): PapelNaTela | null {
  const estado = s.estados[id];
  if (estado === undefined) return null;
  if (estado === "deCostas") return "costas";
  return s.entrou.includes(id) ? null : "reservado";
}

/** O item que a página da revelação de sempre (`/motor/revelacao.html`) recebe. `manifest` nulo = só o nome. */
export interface ItemDaRevelacao {
  readonly id: string;
  readonly nome: string;
  readonly frase: string;
  readonly raridade: Raridade;
  readonly base: string;
  readonly manifest: Readonly<Record<string, unknown>> | null;
}

/**
 * O item da revelação de uma nova: o do app (manifesto do motor e `base` das camadas) quando ela tem insígnia interativa; senão uma frente simples com a arte pequena (como o app faz na janela do WinForms para a que não tem).
 * Sem arte `data:` o manifesto é nulo e a página mostra só o nome.
 */
export function itemDaRevelacao(n: NovaDoPerfil, i: InsigniaDoPerfil): ItemDaRevelacao {
  if (n.revelacao !== undefined) return { id: i.id, nome: i.nome, frase: n.revelacao.frase, raridade: i.raridade, base: n.revelacao.base, manifest: n.revelacao.manifest };
  const arte = i.arte;
  const manifest = typeof arte === "string" && arte.startsWith("data:") ? { id: i.id, nome: i.nome, frase: "", raridade: "comum", tamanho: [1000, 1400], rosto: [0.5, 0.4], camadas: [{ nome: "arte", arquivo: arte, profundidade: 0 }], insignia: arte } : null;
  return { id: i.id, nome: i.nome, frase: "", raridade: i.raridade, base: "", manifest };
}

/** A revelação abre sozinha quando o fichário abre com insígnia nova? Não durante a live, transmitindo ou assistindo (`foco`: assistindo, Cinema, jogo em tela cheia; o susto de uma música e uma carta por cima do que a pessoa mostra): lá só o clique no verso do bolso a abre. */
export const revelacaoAbreSozinha = (transmitindo: boolean, foco: boolean): boolean => !transmitindo && !foco;

/** A revelação pode soar? Só com o som liberado pelo app e pelo botão do fichário, e nunca na própria live (o som do app entra na transmissão): o clique no verso a abre calada. */
export const revelacaoPodeSoar = (somLiberado: boolean, transmitindo: boolean): boolean => somLiberado && !transmitindo;

/** A revelação roda no modo leve? Quando a pessoa escolheu o modo leve OU está transmitindo: na própria live a carta voa sem efeito pesado (a revelação, não o fichário inteiro). */
export const revelacaoEhLeve = (leveEscolhido: boolean, transmitindo: boolean): boolean => leveEscolhido || transmitindo;

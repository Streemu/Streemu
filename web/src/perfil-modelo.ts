// O que o Perfil mostra, sem DOM (testável em Node): as faixas e os níveis das molduras (a mesma regra de `VisualPublico.FaixaDoNivel`, Net/VisualPublico.cs, e da spec 042, 7.5), as opções de moldura de cada insígnia,
// os textos curtos e a ordem das listas. A tela só desenha o que sai daqui.

import type { InsigniaDoPerfil, PessoaDoPerfil } from "./contrato";

/** O nível mais alto de moldura (o Lendário, um só). */
export const NIVEL_MAXIMO = 17;

export interface Faixa {
  readonly id: "cobre" | "prata" | "ouro" | "ametista" | "lendario";
  readonly nome: string;
  /** O primeiro e o último nível da faixa (o Lendário é só o 17). */
  readonly de: number;
  readonly ate: number;
}

/** As cinco faixas: Cobre 1-4, Prata 5-8, Ouro 9-12, Ametista 13-16 e Lendário 17. */
export const FAIXAS: readonly Faixa[] = [
  { id: "cobre", nome: "Cobre", de: 1, ate: 4 },
  { id: "prata", nome: "Prata", de: 5, ate: 8 },
  { id: "ouro", nome: "Ouro", de: 9, ate: 12 },
  { id: "ametista", nome: "Ametista", de: 13, ate: 16 },
  { id: "lendario", nome: "Lendário", de: 17, ate: 17 },
];

/** A faixa do nível (acima de 17 segue Lendário), ou nulo sem moldura (nível 0 ou menos). */
export function faixaDoNivel(nivel: number): Faixa | null {
  if (!Number.isFinite(nivel) || nivel <= 0) return null;
  return FAIXAS[Math.min(Math.floor((Math.trunc(nivel) - 1) / 4), FAIXAS.length - 1)] ?? null;
}

/** "Cobre 2", "Ouro 4", "Lendário"; sem moldura, "Sem moldura". É o que aparece embaixo de cada insígnia. */
export function rotuloDoNivel(nivel: number): string {
  const faixa = faixaDoNivel(nivel);
  if (faixa === null) return "Sem moldura";
  return faixa.id === "lendario" ? faixa.nome : `${faixa.nome} ${Math.trunc(nivel) - faixa.de + 1}`;
}

/** "Nível 7 · Ouro" para o cartão da insígnia (a faixa vem do nível). */
export function nivelPorExtenso(nivel: number): string {
  const faixa = faixaDoNivel(nivel);
  return faixa === null ? "Nível 0" : `Nível ${Math.trunc(nivel)} · ${faixa.nome}`;
}

/** As faixas como o texto da legenda: "Cobre 1-4 · Prata 5-8 · Ouro 9-12 · Ametista 13-16 · Lendário 17". */
export function legendaDasFaixas(): string {
  return FAIXAS.map((f) => (f.de === f.ate ? `${f.nome} ${f.de}` : `${f.nome} ${f.de}-${f.ate}`)).join(" · ");
}

/** O nível da moldura que a insígnia mostra: a escolhida (nunca acima do alcançado) ou, acompanhando, o próprio nível. 0 = sem moldura. */
export function molduraMostrada(i: Pick<InsigniaDoPerfil, "nivel" | "moldura">): number {
  const alcancado = Math.max(0, Math.trunc(i.nivel));
  return i.moldura === null ? alcancado : Math.max(0, Math.min(Math.trunc(i.moldura), alcancado));
}

export type EstadoDaMoldura = "escolhida" | "alcancada" | "futura";

export interface OpcaoDeMoldura {
  readonly nivel: number;
  readonly rotulo: string;
  readonly estado: EstadoDaMoldura;
}

/**
 * As molduras de 1 a 17 de uma insígnia: as já alcançadas valem, as futuras ficam apagadas (mostram o que vem pela frente), e a que está sendo mostrada (escolhida, ou o próprio nível se acompanha) é a marcada.
 * "Sem moldura" (0) e "Acompanhar o nível" (nulo) não estão aqui: a tela os põe antes (veja `opcaoAtual`).
 */
export function opcoesDeMoldura(i: Pick<InsigniaDoPerfil, "nivel" | "moldura">): readonly OpcaoDeMoldura[] {
  const mostrada = molduraMostrada(i);
  const alcancado = Math.max(0, Math.trunc(i.nivel));
  return Array.from({ length: NIVEL_MAXIMO }, (_, k) => {
    const nivel = k + 1;
    const estado: EstadoDaMoldura = nivel > alcancado ? "futura" : nivel === mostrada && i.moldura !== null ? "escolhida" : "alcancada";
    return { nivel, rotulo: rotuloDoNivel(nivel), estado };
  });
}

/** Qual das opções fixas está marcada: "acompanha" (a moldura sobe sozinha), "nenhuma" (0) ou o nível escolhido. */
export type OpcaoAtual = "acompanha" | "nenhuma" | number;

export function opcaoAtual(i: Pick<InsigniaDoPerfil, "nivel" | "moldura">): OpcaoAtual {
  if (i.moldura === null) return "acompanha";
  const m = molduraMostrada(i);
  return m === 0 ? "nenhuma" : m;
}

/** "1 insígnia" / "7 insígnias" / "Nenhuma insígnia ainda". */
export function contagemDeInsignias(n: number): string {
  if (n <= 0) return "Nenhuma insígnia ainda";
  return n === 1 ? "1 insígnia" : `${n} insígnias`;
}

/** "Nível 7"; sem nível (o servidor não disse ou a conta é nova), nulo: o cartão não inventa. */
export function nivelDaConta(nivelConta: number | null): string | null {
  return nivelConta !== null && nivelConta > 0 ? `Nível ${nivelConta}` : null;
}

/** A letra do avatar sem imagem: a primeira letra do nome, em maiúscula (o `?` quando não há nome). */
export function inicialDe(apelido: string): string {
  const primeira = [...apelido.trim()][0];
  return primeira === undefined ? "?" : primeira.toLocaleUpperCase("pt-BR");
}

/** A frase da barra de XP: só para a própria pessoa. */
export function frasePorcentoDoNivel(fracao: number, nivelConta: number | null): string {
  const pct = Math.round(Math.max(0, Math.min(1, Number.isFinite(fracao) ? fracao : 0)) * 100);
  return nivelConta !== null && nivelConta > 0 ? `${pct}% do caminho para o nível ${nivelConta + 1}` : `${pct}% do caminho para o nível 1`;
}

/** A lista de amigos: quem está online primeiro, depois quem está offline, cada grupo em ordem de nome; a própria pessoa não entra (ela tem o cartão grande). */
export function amigosEmOrdem(membros: readonly PessoaDoPerfil[]): readonly PessoaDoPerfil[] {
  return membros.filter((p) => !p.eu).sort((a, b) => Number(b.online) - Number(a.online) || a.apelido.localeCompare(b.apelido, "pt-BR", { sensitivity: "base" }));
}

/** A insígnia em uso entre as da lista, ou nulo. */
export function insigniaEmUso(insignias: readonly InsigniaDoPerfil[], id: string | null): InsigniaDoPerfil | null {
  return id === null ? null : insignias.find((i) => i.id === id) ?? null;
}

/** Os níveis de moldura de 1 a 17 como a prova de que as faixas fecham: usada pelo teste. */
export function todosOsNiveis(): readonly number[] {
  return Array.from({ length: NIVEL_MAXIMO }, (_, k) => k + 1);
}

/** O clique numa âncora com o cartão aberto: o mesmo id fecha, outro troca. Compara pela PESSOA, não pelo elemento (a tela recria os botões a cada desenho). */
export function cliqueNoCartao(abertoDe: string | null, id: string): "abrir" | "fechar" {
  return abertoDe === id ? "fechar" : "abrir";
}

/** A posição vizinha numa lista circular (as setas de um radiogroup dão a volta nas pontas); -1 se não há de onde partir. */
export function vizinhoNoGrupo(total: number, de: number, passo: number): number {
  if (total <= 0 || de < 0 || de >= total) return -1;
  return (((de + passo) % total) + total) % total;
}

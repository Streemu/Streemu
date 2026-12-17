// O que o Perfil mostra, sem DOM (testável em Node): as faixas e os níveis das molduras (a mesma regra de `VisualPublico.FaixaDoNivel`, Net/VisualPublico.cs, e da spec 042, 7.5), as opções de moldura de cada insígnia,
// os textos curtos e a ordem das listas. A tela só desenha o que sai daqui.

import type { InsigniaDoPerfil, PessoaDoPerfil, XpDaConta } from "./contrato";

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

/**
 * A própria conta tem nível para mostrar? Sem a chave das insígnias da 0.7.0 o app manda `nivelConta` nulo (e `fracaoConta` 0): não há nível nem barra, e a tela não inventa "nível 1, 0%".
 * Nível 0 é nível de verdade (conta nova, ainda sem minuto): tem barra. Com o XP em números o nível vem dentro dele.
 */
export function temNivelDaConta(nivelConta: number | null, xp: XpDaConta | null | undefined): boolean {
  return nivelConta !== null || (xp ?? null) !== null;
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

/** Quantas insígnias cabem no destaque (a mesma do relay e do app). */
export const DESTAQUE_MAX = 3;

/**
 * As insígnias do destaque de uma pessoa, na ordem que ela escolheu (spec 042, 7.8): só as que existem em `lista` (id que a pessoa já não tem some), sem repetir, até 3. Sem escolha
 * (`escolhidas` ausente ou vazio, ou nenhuma que ainda valha), as 3 de maior nível, e em empate a ordem da lista.
 */
export function insigniasEmDestaque(lista: readonly InsigniaDoPerfil[], escolhidas: readonly string[] | undefined): readonly InsigniaDoPerfil[] {
  const porId = new Map(lista.map((i) => [i.id, i] as const));
  const dele: InsigniaDoPerfil[] = [];
  for (const id of escolhidas ?? []) { const i = porId.get(id); if (i !== undefined && !dele.includes(i) && dele.length < DESTAQUE_MAX) dele.push(i); }
  if (dele.length > 0) return dele;
  return lista.map((i, k) => ({ i, k })).sort((a, b) => b.i.nivel - a.i.nivel || a.k - b.k).slice(0, DESTAQUE_MAX).map((x) => x.i);
}

/** A lista de ids que a pessoa tem ESCOLHIDA (vazia = nenhuma): o destaque só vale com escolha de verdade, nunca o das 3 de maior nível. */
export function escolhidasDoDestaque(lista: readonly InsigniaDoPerfil[], escolhidas: readonly string[] | undefined): readonly string[] {
  const tem = new Set(lista.map((i) => i.id));
  return [...new Set(escolhidas ?? [])].filter((id) => tem.has(id)).slice(0, DESTAQUE_MAX);
}

/** O que o botão "Destaque" de uma carta faz: tira (já está), põe (cabe) ou, com as 3 cheias, pede qual sai. */
export type PassoDoDestaque = { readonly acao: "tirar" | "por"; readonly lista: readonly string[] } | { readonly acao: "trocar"; readonly lista: readonly string[] };

export function passoDoDestaque(escolhidas: readonly string[], id: string): PassoDoDestaque {
  if (escolhidas.includes(id)) return { acao: "tirar", lista: escolhidas.filter((x) => x !== id) };
  if (escolhidas.length < DESTAQUE_MAX) return { acao: "por", lista: [...escolhidas, id] };
  return { acao: "trocar", lista: escolhidas };
}

/** Com as 3 cheias, a carta nova entra no lugar de `sai` (a mesma posição: a ordem que a pessoa deu se mantém). */
export function destaqueTrocado(escolhidas: readonly string[], sai: string, entra: string): readonly string[] {
  return escolhidas.includes(sai) && !escolhidas.includes(entra) ? escolhidas.map((x) => (x === sai ? entra : x)) : escolhidas;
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

/** O retângulo da âncora, como o `getBoundingClientRect` o dá. */
export interface Retangulo { readonly left: number; readonly right: number; readonly top: number; readonly bottom: number }

/**
 * Onde o cartão flutuante nasce (047 §5): ao lado da âncora, x = borda direita + margem; sobe se não couber embaixo; sem véu. Só cai por cima do que está ao lado (abaixo da âncora, ou acima se não couber)
 * quando não cabe nem à direita nem à esquerda. Sempre dentro da janela.
 */
export function lugarDoCartao(ancora: Retangulo, larg: number, alt: number, vw: number, vh: number, margem = 8): { readonly x: number; readonly y: number } {
  let x: number;
  let y = ancora.top;
  if (ancora.right + margem + larg <= vw - margem) x = ancora.right + margem;
  else if (ancora.left - margem - larg >= margem) x = ancora.left - margem - larg;
  else {
    x = Math.max(margem, Math.min(ancora.left, vw - larg - margem));
    y = ancora.bottom + margem + alt <= vh - margem ? ancora.bottom + margem : ancora.top - margem - alt;
  }
  if (y + alt > vh - margem) y = vh - alt - margem;
  return { x: Math.round(x), y: Math.round(Math.max(margem, y)) };
}

/** O clique fora do cartão o fecha, MENOS quando cai na própria âncora dele (ela trata o clique: fecha ou troca). Âncora de outro cartão (a mesma pessoa em outra região) não vale: o clique a fecha, e o outro abre. */
export function cliqueFechaOCartao(dentroDoCartao: boolean, naPropriaAncora: boolean): boolean {
  return !dentroDoCartao && !naPropriaAncora;
}

/** A tela se redesenhou: se a âncora nova não existe (a pessoa foi para o grupo recolhido), o cartão fecha em vez de ficar preso a um elemento fora da tela. */
export function destinoDaAncora(achouNova: boolean): "trocar" | "fechar" {
  return achouNova ? "trocar" : "fechar";
}

/** O cartão da própria pessoa só escolhe (usar a insígnia, moldura da foto) quando há insígnia liberada: conta com a interface web mas sem as insígnias (chave desligada, ou nenhuma ainda) fica como era, sem botão que leva a beco sem saída. */
export function cartaoEscolhe(eu: boolean, soVer: boolean, totalDeInsignias: number): boolean {
  return eu && !soVer && totalDeInsignias > 0;
}

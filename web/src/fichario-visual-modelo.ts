// O fichário personalizado (spec 042, 7.9, e Ateliê, spec 057): capa (tipo), cor, nome, bolso, puxador e fonte que a pessoa escolhe para o fichário e que os amigos veem. Só dados e regras, sem DOM (testável em Node); a tela e os materiais visuais usam daqui.
// Os ids de tipo e de cor são os do relay (`FICHARIO_TIPOS` e `FICHARIO_CORES` em relay/insignias.js) e os do app (`VisualDoFichario` em app/Streemu/Net/ContaFicharioVisual.cs); o servidor só valida o id, os valores de cor ficam aqui.
// Ausente = padrão: couro e a cor do tema (a do fichário de hoje), sem nome. O nome nunca vira HTML: quem desenha usa só `textContent`.

import type { IdDeCorDeFichario, VisualDoFichario } from "./contrato";
import { NOMES, PADRAO, valorConhecido, valorDe } from "./enfeites-catalogo";

export const NOME_MAXIMO = 24;

/** Uma capa de fichário (o `tipo`). `liberado`: todos podem usar (couro, tecido e fosco); as outras só aparecem para quem as possui (`tiposDisponiveis`; a posse vem em `atelie`). */
export interface TipoDeFichario {
  readonly id: string;
  readonly nome: string;
  readonly liberado: boolean;
}

const LIVRES: readonly string[] = ["couro", "tecido", "fosco"];

/** Todas as capas do catálogo, na ordem dele. */
export const TIPOS: readonly TipoDeFichario[] = Object.entries(NOMES)
  .filter(([id]) => id.startsWith("capa-"))
  .map(([id, nome]) => ({ id: valorDe(id), nome, liberado: LIVRES.includes(valorDe(id)) }));

/** Uma cor da paleta: `base` é o tom da capa e `claro`, o do relevo e do filete (hex). A paleta é a mesma família da Mumu (ameixa, lilás, rosa), com tons que ficam bem no escuro. */
export interface CorDeFichario {
  readonly id: IdDeCorDeFichario;
  readonly nome: string;
  readonly base: string;
  readonly claro: string;
}

export const CORES: readonly CorDeFichario[] = [
  { id: "ameixa", nome: "Ameixa", base: "#4A1F45", claro: "#7D4A78" },
  { id: "lavanda", nome: "Lavanda", base: "#5B4B8A", claro: "#9A8AD0" },
  { id: "menta", nome: "Menta", base: "#2F6B5E", claro: "#6FB8A2" },
  { id: "pessego", nome: "Pêssego", base: "#9A5A4A", claro: "#E8A98F" },
  { id: "areia", nome: "Areia", base: "#8A7458", claro: "#CDB892" },
  { id: "noite", nome: "Noite", base: "#1F2747", claro: "#4F5F9A" },
  { id: "rosa", nome: "Rosa", base: "#8E3F6C", claro: "#E58BB5" },
  { id: "musgo", nome: "Musgo", base: "#4A5A32", claro: "#94A872" },
];

/** A cor de quem não escolheu: a do tema do app (o fichário de hoje). Vai como variável CSS, não como hex. */
export const COR_DO_TEMA = { base: "var(--barra-fundo)", claro: "var(--barra-realce)" } as const;

export const TIPO_PADRAO: string = PADRAO.capa;

/** O visual já resolvido para desenhar: sempre com tipo e cor (padrão onde faltou) e o nome (`null` = sem nome). */
export interface VisualResolvido {
  readonly tipo: string;
  readonly bolso: string;
  readonly pingente: string;
  /** A fonte da etiqueta com o nome. */
  readonly fonte: string;
  /** `null` = a cor do tema. */
  readonly corId: IdDeCorDeFichario | null;
  readonly cor: { readonly base: string; readonly claro: string };
  readonly nome: string | null;
}

export const tipoPorId = (id: string | undefined | null): TipoDeFichario | undefined => TIPOS.find((t) => t.id === id);
export const corPorId = (id: string | undefined | null): CorDeFichario | undefined => CORES.find((c) => c.id === id);

/**
 * Os tipos que a pessoa pode escolher: os liberados para todos mais os que ela possui. `possuidos` é o ponto de extensão (hoje o app não manda nenhum: todo tipo é liberado); id que não existe na lista é ignorado.
 */
export function tiposDisponiveis(possuidos: readonly string[] = []): readonly TipoDeFichario[] {
  return TIPOS.filter((t) => t.liberado || possuidos.includes(t.id));
}

export type ResultadoDoNome = { readonly ok: true; readonly nome: string | null } | { readonly ok: false; readonly motivo: string };

/** Controle (inclui tab e quebra de linha) e separadores de linha e de parágrafo: as mesmas regras do nome da conta (`relay/nome.js`). */
const PROIBIDOS = /[\p{Cc}\p{Zl}\p{Zp}]/u;

/** Os invisíveis e os de direção (lista fechada, a mesma do app e do relay). O ZWJ (U+200D) e as tags (U+E0020 a U+E007F) ficam de fora de propósito: sem eles não passam os emoji compostos. */
const INVISIVEIS = /[\u00AD\u061C\u180E\u200B\u200C\u200E\u200F\u202A-\u202E\u2060-\u2064\u2066-\u2069\uFEFF]/u;

// IP inteiro, token da conta, Bearer ou JWT: as mesmas quatro regras do filtro de saída da ponte do app (`Ponte.TemDadoSensivel`) e do relay (`temCaraDeDadoSensivel`).
// Nome assim faria o app recusar a resposta inteira do fichário.
const IPV4 = /(?<![\p{Nd}.])((?:25[0-5]|2[0-4]\p{Nd}|1?\p{Nd}?\p{Nd})\.(?:25[0-5]|2[0-4]\p{Nd}|1?\p{Nd}?\p{Nd}))\.(?:25[0-5]|2[0-4]\p{Nd}|1?\p{Nd}?\p{Nd})\.(?:25[0-5]|2[0-4]\p{Nd}|1?\p{Nd}?\p{Nd})(?![\p{Nd}.]|\.x)/u;
const TOKEN_DA_CONTA = /\b(?:sa1|st1)\.[A-Za-z0-9_.-]+/;
const BEARER = /Bearer\s+[A-Za-z0-9._~+/=-]+/i;
const JWT = /\beyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]*/;
/**
 * O nome como o app o serializa para a ponte (o codificador padrão do System.Text.Json): o que não é ASCII simples, e `<`, `>`, `&`, `'`, `+` e a crase, viram `\uXXXX` em hexa MAIÚSCULO (um par por unidade UTF-16), de modo
 * que "Café.1.2.3" vira "Caf\u00E9" seguido de ".1.2.3", e o escape termina em dígito: o conjunto passa a ter cara de IP. O app confere as duas formas; a web também, para dar o motivo na hora. O relay só confere o texto cru.
 * Difere do codificador do app só em `"`, `\` e nos controles curtos (`\n`, `\t`...), que ele escreve com `\` e uma letra; isso não muda o filtro, porque controle o nome já recusa e aspas e barra não formam octeto de IP nem chave.
 */
export const escaparComoJson = (texto: string): string => {
  const B = String.fromCharCode(92); // a barra invertida
  let r = "";
  for (let i = 0; i < texto.length; i++) {
    const c = texto.charCodeAt(i);
    const ch = texto[i] as string;
    r += c < 0x20 || c > 0x7e || "<>&'+`".includes(ch) ? B + "u" + c.toString(16).toUpperCase().padStart(4, "0") : ch;
  }
  return r;
};

export const temCaraDeDadoSensivel = (texto: string): boolean => IPV4.test(texto) || TOKEN_DA_CONTA.test(texto) || BEARER.test(texto) || JWT.test(texto);

/**
 * Normaliza o que a pessoa digitou: espaços colapsados e aparado; vazio ou só espaços = sem nome (`nome: null`). Recusa controle, invisíveis e de direção (lista fechada), quebra de linha, cara de IP ou chave e mais de 24 caracteres (contados por caractere, não por byte),
 * com a frase do motivo. O app e o servidor conferem de novo; esta é a que dá a resposta na hora.
 */
export function normalizarNome(texto: string | null | undefined): ResultadoDoNome {
  if (texto === null || texto === undefined) return { ok: true, nome: null };
  if (PROIBIDOS.test(texto) || INVISIVEIS.test(texto)) return { ok: false, motivo: "O nome do fichário não pode ter quebra de linha nem caracteres de controle ou invisíveis." };
  if (/^ *$/.test(texto)) return { ok: true, nome: null };
  const n = texto.replace(/\s+/g, " ").trim();
  if (n === "") return { ok: false, motivo: "O nome do fichário não pode ser só espaços." };
  if ([...n].length > NOME_MAXIMO) return { ok: false, motivo: `O nome do fichário pode ter até ${NOME_MAXIMO} caracteres.` };
  if (temCaraDeDadoSensivel(n) || temCaraDeDadoSensivel(escaparComoJson(n))) return { ok: false, motivo: "O nome do fichário não pode parecer um endereço IP nem uma chave. Escolha outro nome." };
  return { ok: true, nome: n };
}

/** O visual que a página aceita de fora (resposta do app, de qualquer versão): só ids que conhece e nome dentro da regra; o resto some. Nada válido = `undefined` (padrão). */
export function visualConhecido(bruto: unknown): VisualDoFichario | undefined {
  if (typeof bruto !== "object" || bruto === null) return undefined;
  const o = bruto as Record<string, unknown>;
  const tipo = typeof o["tipo"] === "string" ? tipoPorId(o["tipo"])?.id : undefined;
  const enfeite = (lugar: "bolso" | "pingente" | "fonte"): string | undefined => { const v = o[lugar]; return valorConhecido(lugar, v) ? v : undefined; };
  const bolso = enfeite("bolso"), pingente = enfeite("pingente"), fonte = enfeite("fonte");
  const cor = typeof o["cor"] === "string" ? corPorId(o["cor"])?.id : undefined;
  const nome = typeof o["nome"] === "string" ? normalizarNome(o["nome"]) : undefined;
  const v: VisualDoFichario = { ...(tipo === undefined ? {} : { tipo }), ...(cor === undefined ? {} : { cor }), ...(nome !== undefined && nome.ok && nome.nome !== null ? { nome: nome.nome } : {}), ...(bolso === undefined ? {} : { bolso }), ...(pingente === undefined ? {} : { pingente }), ...(fonte === undefined ? {} : { fonte }) };
  return Object.keys(v).length === 0 ? undefined : v;
}

/** O visual pronto para desenhar, com o padrão (couro, cor do tema, sem nome, bolso liso, puxador de metal, fonte padrão) onde a pessoa não escolheu. */
export function resolverVisual(visual: VisualDoFichario | null | undefined): VisualResolvido {
  const v = visualConhecido(visual);
  const cor = corPorId(v?.cor);
  return { tipo: v?.tipo ?? TIPO_PADRAO, bolso: v?.bolso ?? PADRAO.bolso, pingente: v?.pingente ?? PADRAO.pingente, fonte: v?.fonte ?? PADRAO.fonte, corId: cor?.id ?? null, cor: cor ?? COR_DO_TEMA, nome: v?.nome ?? null };
}

/** Dois visuais são o mesmo? (campo ausente e padrão explícito contam como diferentes: o que vale é o que a pessoa escolheu). */
export const mesmoVisual = (a: VisualDoFichario | null | undefined, b: VisualDoFichario | null | undefined): boolean =>
  (["tipo", "cor", "nome", "bolso", "pingente", "fonte"] as const).every((c) => (a?.[c] ?? null) === (b?.[c] ?? null));

/** O visual "limpo" (volta ao padrão): é o que se manda para apagar a escolha. */
export const VISUAL_PADRAO: VisualDoFichario = {};

/** Muda um campo e devolve o visual novo; `undefined` tira o campo (volta ao padrão dele). */
export function comCampo<K extends keyof VisualDoFichario>(visual: VisualDoFichario | null | undefined, campo: K, valor: VisualDoFichario[K] | undefined): VisualDoFichario {
  const { [campo]: _antigo, ...resto } = visual ?? {};
  return valor === undefined ? resto : { ...resto, [campo]: valor };
}

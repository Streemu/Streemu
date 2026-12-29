// Os emotes do grupo na página (spec 061, 4.3; plano 061, 3.3): o estado do módulo `emotesgrupo`, o que o cartão do grupo mostra e o que o menu de cada emote oferece. Sem DOM.

import { validarNome, type Partes } from "../emotes-conversor.js";
import type { ItemDoMenu } from "../menu";
import { catalogo, type EmoteDaPagina, type EstadoDosEmotes } from "./emotes-modelo";

export interface EmoteDoGrupo {
  readonly id: string;
  readonly nome: string;
  readonly estado: "ativo" | "bloqueado";
  readonly quadros: number | null;
  readonly ms: number | null;
  /** A imagem pequena já está no app. */
  readonly pronto: boolean;
  readonly meu: boolean;
  /** Entrou desde que o dono olhou (só o dono). */
  readonly novo: boolean;
  /** Só o dono sabe quem enviou. */
  readonly porId: string | null;
  readonly por: string | null;
  /** Só na prova do navegador: a arte que veio com a página. */
  readonly arte?: string;
}

/** Nome nulo: o app não sabe quem é (os detalhes do grupo não chegaram). */
export interface Pessoa { readonly id: string; readonly nome: string | null }

export interface GrupoComEmotes {
  /** "sem" = o servidor não tem o recurso neste grupo; "carregando" também quando nunca deu para ler (nada aparece nos dois); "falha" = já deu a lista nesta conta e agora não. */
  readonly situacao: "carregando" | "pronta" | "sem" | "falha";
  readonly nome: string;
  readonly limite?: number;
  readonly dono?: boolean;
  readonly podeAdicionar?: boolean;
  /** Qualquer pessoa adiciona (falso = "Só eu adiciono emotes"). */
  readonly todos?: boolean;
  readonly impedidos?: readonly Pessoa[];
  readonly emotes?: readonly EmoteDoGrupo[];
}

export interface EstadoDosEmotesDoGrupo {
  readonly grupos: Readonly<Record<string, GrupoComEmotes>>;
  /** Estou transmitindo: preparar uma imagem pode pesar no jogo. */
  readonly aoVivo: boolean;
  /** Falso com "Animações leves": os emotes ficam parados. */
  readonly animar: boolean;
  readonly categorias: readonly { readonly codigo: string; readonly rotulo: string }[];
}

export interface Removido { readonly id: string; readonly nome: string; readonly por: string | null; readonly imagem: string | null }

export const LIMITE_PADRAO = 50;
export const MINIATURAS = 5;
export const DONO_CUIDA = "O dono do grupo cuida dos emotes por aqui.";
export const QUEM_VE = "Quem está no grupo vê este emote.";

/** O que a linha do cartão do grupo mostra. */
export type LinhaDoCartao =
  | { readonly tipo: "nada" }
  | { readonly tipo: "falha" }
  | { readonly tipo: "vazio"; readonly adicionar: boolean }
  | { readonly tipo: "emotes"; readonly miniaturas: readonly EmoteDoGrupo[]; readonly quantos: number; readonly limite: number; readonly novos: number };

export function linhaDoCartao(g: GrupoComEmotes | undefined): LinhaDoCartao {
  if (g === undefined || g.situacao === "sem" || g.situacao === "carregando") return { tipo: "nada" };
  if (g.emotes === undefined) return g.situacao === "falha" ? { tipo: "falha" } : { tipo: "nada" };
  if (g.emotes.length === 0) return { tipo: "vazio", adicionar: g.podeAdicionar === true };
  return {
    tipo: "emotes",
    // as mais novas primeiro: é o que o dono quer ver
    miniaturas: [...g.emotes].reverse().slice(0, MINIATURAS),
    quantos: ativos(g),
    limite: g.limite ?? LIMITE_PADRAO,
    novos: g.dono === true ? g.emotes.filter((e) => e.novo).length : 0,
  };
}

/** Os que ocupam vaga: o servidor não conta os bloqueados. */
export const ativos = (g: GrupoComEmotes): number => (g.emotes ?? []).filter((e) => e.estado === "ativo").length;

export const cheio = (g: GrupoComEmotes): boolean => ativos(g) >= (g.limite ?? LIMITE_PADRAO);

/** O emote como as peças de imagem o entendem (reacoes-emotes.ts). */
export const daPagina = (e: EmoteDoGrupo): EmoteDaPagina => ({
  nome: e.nome, id: e.id, estado: e.estado, pronto: e.pronto && e.estado === "ativo", animado: e.quadros !== null && e.pronto,
  ...(e.quadros !== null && e.ms !== null ? { quadros: e.quadros, ms: e.ms } : {}),
  ...(e.arte !== undefined ? { arte: e.arte } : {}),
});

/** Nomes que o emote não pode ter: os da Mumu e os deste grupo (menos o que está sendo renomeado). */
export function nomesEmUso(g: GrupoComEmotes, menosId?: string, em: EstadoDosEmotes = catalogo()): Set<string> {
  return new Set([...em.globais.map((e) => e.nome), ...(g.emotes ?? []).filter((e) => e.id !== menosId).map((e) => e.nome)]);
}

/** A frase do nome digitado, ou nulo quando serve. */
export function erroDoNome(nome: string, g: GrupoComEmotes, menosId?: string, em: EstadoDosEmotes = catalogo()): string | null {
  const frase = validarNome(nome, nomesEmUso(g, menosId, em));
  if (frase === null) return null;
  return em.globais.some((e) => e.nome === nome) ? "A Mumu já usa esse nome. Escolha outro." : frase;
}

/** O outro grupo meu que já tem esse código (com dois iguais, nenhum dos dois aparece no menu), ou nulo. */
export const outroGrupoComONome = (nome: string, grupo: string, em: EstadoDosEmotes = catalogo()): string | null =>
  em.grupos.find((g) => g.id !== grupo && g.emotes.some((e) => e.nome === nome && e.estado === "ativo"))?.nome ?? null;

/** O menu de um emote (plano 061, 3.3): renomear e remover para o dono ou o autor; o dono vê quem enviou e pode impedir; os outros denunciam. */
export function itensDoMenu(g: GrupoComEmotes, e: EmoteDoGrupo): ItemDoMenu[] {
  const itens: ItemDoMenu[] = [];
  const dono = g.dono === true;
  if (dono || e.meu) itens.push({ id: "renomear", rotulo: "Renomear" }, { id: "remover", rotulo: "Remover", perigo: true });
  if (dono && !e.meu && e.porId !== null) {
    const impedido = (g.impedidos ?? []).some((p) => p.id === e.porId);
    const quem = e.por === null ? "" : `${e.por} `; // sem saber quem é, o menu não inventa
    itens.push({ separador: true }, ...(e.por === null ? [] : [{ rotulo: `Adicionado por ${e.por}`, desligado: true }]),
      impedido ? { id: "permitir", rotulo: `Voltar a deixar ${quem}adicionar` } : { id: "impedir", rotulo: `Impedir ${quem}de adicionar` });
  }
  if (!e.meu) itens.push(...(itens.length > 0 ? [{ separador: true }] : []), { id: "denunciar", rotulo: "Denunciar" });
  return itens;
}

// ---- o envio e a imagem aberta

export interface Resposta { readonly ok?: boolean; readonly erro?: string; readonly texto?: string; readonly id?: string | null }

export function base64(bytes: Uint8Array): string {
  let s = "";
  for (let i = 0; i < bytes.length; i += 0x8000) s += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  return btoa(s);
}

/** Cada envio tem o seu id: um painel fechado no meio segue enviando sem misturar as partes com o próximo. */
export const novoEnvio = (): string => `${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 10)}`;

/** A imagem não cabe numa mensagem só: vai em partes e depois o pedido de enviar. */
export async function enviarEmote(pedir: (acao: string, dados: object) => Promise<Resposta>, grupo: string, nome: string,
  partes: Pick<Partes, "g" | "p" | "ga" | "pa" | "quadros" | "ms">, envio = novoEnvio()): Promise<Resposta> {
  const lista: [string, Uint8Array][] = [["g", partes.g], ["p", partes.p]];
  if (partes.ga !== undefined && partes.pa !== undefined) lista.push(["ga", partes.ga], ["pa", partes.pa]);
  for (const [parte, bytes] of lista) {
    const r = await pedir("parte", { grupo, envio, parte, dados: base64(bytes) });
    if (r.ok !== true) return r;
  }
  return pedir("enviar", { grupo, envio, nome, quadros: partes.quadros, ms: partes.ms });
}

/**
 * Os quadros decodificados de uma imagem aberta (`ImageBitmap`) ocupam memória até alguém fechar. `largar` fecha quando a fonte deixa de valer (trocada, fluxo terminado, painel fechado),
 * nunca no meio de uma conversão que os usa (`usar`).
 */
export function vidaDaFonte(quadros: readonly { close(): void }[]) {
  let usos = 0, largada = false, fechada = false;
  const fechar = (): void => {
    if (!largada || usos > 0 || fechada) return;
    fechada = true;
    for (const q of quadros) q.close();
  };
  return {
    async usar<T>(trabalho: () => Promise<T>): Promise<T> {
      usos++;
      try { return await trabalho(); }
      finally { usos--; fechar(); }
    },
    largar(): void { largada = true; fechar(); },
  };
}

// O lado da tela de um módulo do app (CONTRATO-INTERFACE, "Módulos"): `<nome>.obter`, `<nome>.<ação>` e o evento `<nome>.mudou`, com o último estado guardado.

import { relatar } from "./erros";
import { ErroDaPonte } from "./ponte";
import type { Ponte } from "./ponte";

/**
 * Só rede de segurança. Quem recusa por demora é o app, no prazo da ação (que pausa enquanto uma pergunta espera a pessoa): a página não pode desistir antes dele.
 * Um `prazoMs` menor que este é ignorado.
 */
export const PRAZO_DA_ACAO_MS = 30 * 60_000;

export interface OpcoesDaAcao {
  readonly prazoMs?: number;
}

export interface Modulo<T> {
  /** O último estado recebido; `undefined` antes do primeiro. */
  readonly estado: T | undefined;
  /** Pergunta o estado. Chamadas enquanto uma está em voo dividem a mesma resposta. */
  obter(): Promise<T>;
  /** Uma ação do módulo. O estado novo não vem na resposta: vem no `aoMudar`. Rejeita com `ErroDaPonte` (mostre a `frase`). */
  acao<S = Record<string, never>>(nome: string, dados?: object, opcoes?: OpcoesDaAcao): Promise<S>;
  /** Avisa a cada estado novo (resposta do `obter` ou `mudou`). Não chama na inscrição. Devolve a função que cancela. */
  aoMudar(aoMudar: (estado: T) => void): () => void;
}

/** O que carrega os pedidos de um módulo: a ponte do app, ou o canal de mentira da prova. */
export type CanalDeModulo = Pick<Ponte, "chamarModulo" | "aoEventoDeModulo">;

export function criarModulo<T>(canal: CanalDeModulo, nome: string): Modulo<T> {
  let estado: T | undefined;
  let emVoo: Promise<T> | null = null;
  const ouvintes = new Set<(estado: T) => void>();
  const guardar = (novo: T): void => {
    estado = novo;
    for (const ouvinte of [...ouvintes]) {
      try { ouvinte(novo); } catch (e) { console.warn(`[${nome}] um ouvinte do estado falhou`, e); relatar(e, "ouvinte"); } // um com defeito não cala os outros
    }
  };
  canal.aoEventoDeModulo(`${nome}.mudou`, (dados) => guardar(dados as T));
  return {
    get estado() { return estado; },
    obter() {
      if (emVoo !== null) return emVoo;
      // a resposta vale sempre: as mensagens chegam na ordem em que o app as mandou, e um `mudou` que chegou antes dela foi montado antes dela
      const pedido = canal.chamarModulo(`${nome}.obter`, {}).then((resposta) => {
        guardar(resposta as T);
        return resposta as T;
      }).finally(() => { emVoo = null; });
      emVoo = pedido;
      return pedido;
    },
    acao<S>(acao: string, dados: object = {}, opcoes: OpcoesDaAcao = {}) {
      return canal.chamarModulo(`${nome}.${acao}`, dados, Math.max(opcoes.prazoMs ?? 0, PRAZO_DA_ACAO_MS)) as Promise<S>;
    },
    aoMudar(aoMudar) {
      ouvintes.add(aoMudar);
      return () => { ouvintes.delete(aoMudar); };
    },
  };
}

/** Um módulo por nome: quem pedir de novo recebe o mesmo armazém. */
export function criarModulos(canal: CanalDeModulo): <T>(nome: string) => Modulo<T> {
  const feitos = new Map<string, Modulo<unknown>>();
  return <T>(nome: string) => {
    let modulo = feitos.get(nome);
    if (modulo === undefined) feitos.set(nome, (modulo = criarModulo<unknown>(canal, nome)));
    return modulo as Modulo<T>;
  };
}

/** Para o motor que não tem os módulos (o navegador): tudo recusa com a frase. */
export const CANAL_SEM_MODULOS: CanalDeModulo = {
  chamarModulo: () => Promise.reject(new ErroDaPonte("indisponivel", "Esta tela só existe no app do Streemu por enquanto. Abra pelo app do PC.")),
  aoEventoDeModulo: () => () => {},
};

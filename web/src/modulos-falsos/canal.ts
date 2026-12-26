// O app de mentira dos módulos, para a prova no navegador e os testes: estado em memória; uma ação o altera e, se mudou, sai o `mudou`, como no app.

import type { CanalDeModulo } from "../modulo";
import { ErroDaPonte } from "../ponte";

export interface ModuloFalso<T = unknown> {
  /** O estado de exemplo, um objeto novo a cada chamada (é lido uma vez por motor). */
  estado(): T;
  /** Cada ação altera o `estado` no lugar e devolve a resposta. Lance `ErroDaPonte` para simular uma recusa. */
  readonly acoes?: Readonly<Record<string, (estado: T, dados: Readonly<Record<string, unknown>>) => unknown>>;
}

export function criarCanalFalso(definicoes: Readonly<Record<string, ModuloFalso<any>>>): CanalDeModulo {
  const estados = new Map<string, unknown>();
  const ouvintes = new Map<string, Set<(dados: unknown) => void>>();
  const estadoDe = (nome: string, def: ModuloFalso): unknown => {
    if (!estados.has(nome)) estados.set(nome, def.estado());
    return estados.get(nome);
  };
  return {
    async chamarModulo(tipo, dados) {
      const ponto = tipo.indexOf(".");
      const nome = tipo.slice(0, ponto), acao = tipo.slice(ponto + 1);
      const def = definicoes[nome];
      const fazer = def?.acoes?.[acao];
      if (def === undefined || (acao !== "obter" && fazer === undefined)) {
        throw new ErroDaPonte("comando_desconhecido", "O app não conhece esse pedido da tela. Atualize o Streemu.");
      }
      const estado = estadoDe(nome, def);
      if (fazer === undefined) return structuredClone(estado);
      const antes = JSON.stringify(estado);
      const saida = await fazer(estado, dados as Readonly<Record<string, unknown>>);
      if (JSON.stringify(estado) !== antes) for (const o of [...(ouvintes.get(`${nome}.mudou`) ?? [])]) o(structuredClone(estado));
      return saida ?? {};
    },
    aoEventoDeModulo(tipo, ouvinte) {
      const lista = ouvintes.get(tipo) ?? new Set<(dados: unknown) => void>();
      lista.add(ouvinte);
      ouvintes.set(tipo, lista);
      return () => { lista.delete(ouvinte); };
    },
  };
}

// O canal dos módulos no navegador: no app quem atende `<modulo>.<ação>` é o C#, pela ponte; aqui são funções desta pasta, e o `<modulo>.mudou` sai por `emitir`.
// Toda falha vira `ErroDaPonte` com frase do navegador: sem isso a tela cairia na frase de reserva dela, que manda reabrir o app.

import { CANAL_SEM_MODULOS, type CanalDeModulo } from "../modulo";
import { ErroDaPonte } from "../ponte";
import { ErroDeSessao } from "../sessao-web";

type Dados = Readonly<Record<string, unknown>>;
export type AcaoWeb = (dados: Dados) => unknown;

export interface ModuloWeb {
  obter(): object | Promise<object>;
  readonly acoes: Readonly<Record<string, AcaoWeb>>;
}

export interface CanalWeb extends CanalDeModulo {
  registrar(nome: string, modulo: ModuloWeb): void;
  /** Manda o `<nome>.mudou` a quem escuta. */
  emitir(nome: string, estado: object): void;
}

export const FRASE_SO_NO_APP = "Isto só funciona no app do PC.";
export const FRASE_FALHA_DA_PAGINA = "Algo não deu certo nesta página. Recarregue e tente de novo.";

export function erroDaPagina(e: unknown): ErroDaPonte {
  if (e instanceof ErroDaPonte) return e;
  if (e instanceof ErroDeSessao) return new ErroDaPonte(e.codigo, e.frase);
  return new ErroDaPonte("falha_no_navegador", FRASE_FALHA_DA_PAGINA);
}

export function criarCanalWeb(): CanalWeb {
  const modulos = new Map<string, ModuloWeb>();
  const ouvintes = new Map<string, Set<(dados: unknown) => void>>();

  function atender(modulo: ModuloWeb, acao: string, dados: Dados): unknown {
    if (acao === "obter") return modulo.obter();
    const fazer = Object.hasOwn(modulo.acoes, acao) ? modulo.acoes[acao] : undefined;
    if (fazer === undefined) throw new ErroDaPonte("indisponivel", FRASE_SO_NO_APP);
    return fazer(dados);
  }

  return {
    registrar: (nome, modulo) => { modulos.set(nome, modulo); },
    emitir(nome, estado) {
      for (const ouvinte of [...(ouvintes.get(`${nome}.mudou`) ?? [])]) {
        try { ouvinte(estado); } catch (e) { console.warn(`[${nome}] um ouvinte do estado falhou`, e); }
      }
    },
    chamarModulo(tipo, dados, prazoMs) {
      const [nome = "", acao = ""] = tipo.split(".");
      const modulo = modulos.get(nome);
      if (modulo === undefined) return CANAL_SEM_MODULOS.chamarModulo(tipo, dados, prazoMs);
      // a ação começa dentro do clique (sem `await` antes): copiar para a área de transferência exige o gesto recente
      try {
        return Promise.resolve(atender(modulo, acao, dados as Dados)).then((r) => r ?? {}, (e: unknown) => { throw erroDaPagina(e); });
      } catch (e) {
        return Promise.reject(erroDaPagina(e));
      }
    },
    aoEventoDeModulo(tipo, ouvinte) {
      const lista = ouvintes.get(tipo) ?? new Set<(dados: unknown) => void>();
      lista.add(ouvinte);
      ouvintes.set(tipo, lista);
      return () => { lista.delete(ouvinte); };
    },
  };
}

// O módulo `outrasversoes` no navegador (CONTRATO-INTERFACE, "Outras versões"): o cartão do Início, pelas rotas fechadas de /web/api (o Worker do site diz `de=web`).

import type { Armazem } from "../armazem-web";
import { criarRegraDasOutrasVersoes } from "../outras-versoes-regra";
import { chamarWeb, type Buscar } from "../sessao-web";
import type { CanalWeb, ModuloWeb } from "./canal";
import type { ContaESalas } from "./conta-e-salas";

export const ROTA_DAS_OUTRAS_VERSOES = "/web/api/conta/outras-versoes";
/** Passou disto, é como se o servidor não tivesse respondido. */
export const PRAZO_DA_CONSULTA_MS = 10_000;
const TIQUE_MS = 60_000;

export interface DependenciasDasOutrasVersoes {
  readonly buscar: Buscar;
  readonly armazem: Armazem;
  readonly salas: Pick<ContaESalas, "carregar" | "situacao" | "aoMudar">;
  readonly canal: Pick<CanalWeb, "emitir">;
  readonly agora: () => number;
  readonly agendar: (acao: () => void, ms: number) => () => void;
}

export interface OutrasVersoesWeb extends ModuloWeb {
  /** A aba foi para o segundo plano ou voltou. */
  visibilidade(aVista: boolean): void;
  /** A casca trocou de tela: o Início está à vista? */
  naInicio(sim: boolean): void;
}

export function criarOutrasVersoesWeb(deps: DependenciasDasOutrasVersoes): OutrasVersoesWeb {
  const { salas, agendar } = deps;
  const conta = (): string | null => (salas.situacao.tipo === "logada" ? salas.situacao.conta : null);
  let pedido = false; // só depois de a Início perguntar: antes disso nada vai ao servidor
  let inicioAVista = true, abaAVista = true; // consulta só com os dois, como no app

  const comPrazo = <T>(p: Promise<T>): Promise<T | null> => new Promise((ok, falhou) => {
    const soltar = agendar(() => ok(null), PRAZO_DA_CONSULTA_MS);
    p.then((v) => { soltar(); ok(v); }, (e: unknown) => { soltar(); falhou(e); });
  });

  const estado = (): { faltam: readonly string[] } => ({ faltam: regra.faltam(conta()) });
  const regra = criarRegraDasOutrasVersoes({
    guarda: deps.armazem,
    agora: deps.agora,
    mudou: () => deps.canal.emitir("outrasversoes", estado()),
    async consultar() {
      const r = (await comPrazo(chamarWeb(deps.buscar, "GET", ROTA_DAS_OUTRAS_VERSOES))) as { mostrar?: unknown; faltam?: unknown } | null;
      if (r === null || r.mostrar !== true || !Array.isArray(r.faltam)) return null;
      return r.faltam.filter((v): v is string => v === "windows" || v === "android"); // o navegador é a versão em uso
    },
    async responder(c, acao) {
      if (c !== conta()) return false; // a resposta de uma conta nunca vai com a sessão de outra
      // o cookie é o mesmo em todas as abas: outra aba pode ter trocado de conta sem esta saber
      const sessao = (await chamarWeb(deps.buscar, "GET", "/web/estado")) as { logada?: unknown; conta?: unknown };
      if (sessao.logada !== true || sessao.conta !== c) return false;
      const r = (await chamarWeb(deps.buscar, "POST", ROTA_DAS_OUTRAS_VERSOES, { acao })) as { ok?: unknown };
      return r.ok === true;
    },
  });

  const conferir = (): void => { if (pedido && inicioAVista && abaAVista) void regra.conferir(conta()); };
  salas.aoMudar(conferir); // trocar de conta é consultar de novo, sem nada da anterior
  const relogio = (): void => { agendar(() => { if (regra.tique()) conferir(); relogio(); }, TIQUE_MS); };

  return {
    async obter() {
      await salas.carregar();
      if (!pedido) { pedido = true; relogio(); }
      conferir();
      return estado();
    },
    acoes: {
      mostrou: () => { void regra.mostrou(conta()); },
      ver: () => { void regra.responder(conta(), "ver"); },
      fechou: () => { void regra.responder(conta(), "fechou"); },
    },
    visibilidade(aVista) {
      abaAVista = aVista;
      if (!aVista) { regra.saiuDaFrente(); return; }
      regra.voltouParaFrente();
      conferir(); // o que ficou por consultar com a aba escondida
    },
    naInicio(sim) {
      inicioAVista = sim;
      conferir();
    },
  };
}

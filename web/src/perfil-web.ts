// A conta no navegador (plano 045, C1): nome, insígnia e cor, e as sessões, pelas rotas fechadas do Worker do site (site/web-api.js e web-sessao.js). Sem tela.
// Toda falha vira `ErroDeSessao` com o `texto` do relay, que já diz o que fazer. Os grupos da conta ficam em `grupos-web.ts`.

import { chamarWeb, type Buscar } from "./sessao-web";

/** O que a conta tem e usa (contrato `conta.visual.obter`). Os campos que o relay acrescentar passam adiante. */
export interface VisualDaConta {
  readonly itens: readonly unknown[];
  readonly novas: readonly string[];
  readonly insignia?: string | null;
  readonly cor?: string | null;
  readonly esconder?: boolean;
  readonly [campo: string]: unknown;
}

export interface EscolhaDeVisual { readonly insignia?: string | null; readonly cor?: string | null; readonly esconder?: boolean }

export interface SessaoDaConta {
  readonly dispositivo: string;
  readonly tipo: "app" | "web";
  readonly criado: number;
  readonly ultimo_uso: number;
  /** A deste navegador. */
  readonly atual: boolean;
}

export interface PerfilWeb {
  /** Até 24 caracteres; o relay limita as trocas por dia (`muitas_trocas`). */
  trocarNome(nome: string): Promise<{ readonly nome: string }>;
  verVisual(): Promise<VisualDaConta>;
  /** Só entre o que a conta já tem (`item_indisponivel` se não). Devolve o visual já atualizado. */
  escolherVisual(escolha: EscolhaDeVisual): Promise<VisualDaConta>;
  marcarVistas(ids: readonly string[]): Promise<void>;
  sessoes(): Promise<readonly SessaoDaConta[]>;
  /** Encerra uma sessão da própria conta; se for a deste navegador, o Worker apaga o cookie. */
  revogarSessao(dispositivo: string): Promise<void>;
  /** Devolve a página que termina o fluxo (pede um login recente); quem chama abre o endereço. */
  sairDeTodos(): Promise<{ readonly url: string }>;
}

// `bilhetes` são credenciais de download das artes (contrato 5): ficam fora da página, mesmo que o Worker as repasse.
const FORA_DA_PAGINA: readonly string[] = ["bilhetes", "bilhetes_expiram_em"];

function semCredenciais(visual: VisualDaConta): VisualDaConta {
  return Object.fromEntries(Object.entries(visual).filter(([campo]) => !FORA_DA_PAGINA.includes(campo))) as VisualDaConta;
}

/** Ex.: `await criarPerfilWeb((u, i) => fetch(u, i)).trocarNome("Bruno")` → `{ nome: "Bruno" }`. */
export function criarPerfilWeb(buscar: Buscar): PerfilWeb {
  const ler = async <T>(caminho: string): Promise<T> => (await chamarWeb(buscar, "GET", caminho)) as T;
  const mandar = async <T>(caminho: string, corpo: object): Promise<T> => (await chamarWeb(buscar, "POST", caminho, corpo)) as T;
  return {
    trocarNome: (nome) => mandar("/web/api/conta/nome", { nome }),
    verVisual: async () => semCredenciais(await ler<VisualDaConta>("/web/api/conta/insignia")),
    escolherVisual: async (escolha) => semCredenciais(await mandar<VisualDaConta>("/web/api/conta/insignia", escolha)),
    async marcarVistas(ids) { await mandar("/web/api/conta/insignia/vista", { itens: ids }); },
    async sessoes() { return (await ler<{ sessoes: SessaoDaConta[] }>("/web/sessoes")).sessoes; },
    async revogarSessao(dispositivo) { await mandar("/web/sessoes/revogar", { dispositivo }); },
    sairDeTodos: () => mandar("/web/sair-de-todos", {}),
  };
}

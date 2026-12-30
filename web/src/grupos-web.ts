// Os grupos da conta no navegador (plano 045, B3), pelas rotas fechadas de /web/api (site/web-api.js; relay/grupos.js). Sem tela.
// A lista dos meus grupos vem da sessão (`SessaoWeb.estado().grupos`): o relay não tem rota própria para ela.

import { chamarWeb, type Buscar } from "./sessao-web";

export interface GrupoCriado { readonly id: string; readonly nome: string; readonly convite: string }
export interface GrupoDetalhado extends GrupoCriado {
  readonly papel: "dono" | "membro";
  readonly membros: readonly { readonly id: string; readonly apelido: string; readonly papel?: string; readonly vis?: unknown }[];
}

/** O grupo, a conta de quem transmite e a live atual (`sala` nula: parou há pouco). */
export interface EntradaPeloLink { readonly id: string; readonly nome: string; readonly conta: string; readonly sala: string | null }

/** Toda falha vira `ErroDeSessao` com o `texto` do relay, que já diz o que fazer. */
export interface GruposWeb {
  obter(id: string): Promise<GrupoDetalhado>;
  criar(nome: string, apelido: string): Promise<GrupoCriado>;
  entrar(convite: string, apelido: string): Promise<{ readonly id: string; readonly nome: string }>;
  sair(id: string): Promise<{ readonly acabou: boolean }>;
  /** O link da minha live neste grupo (spec 059): a sala já tem de estar vendo a live. */
  criarLinkDaLive(id: string): Promise<{ readonly link: string }>;
  /** Entra no grupo pelo link da live (spec 059) e devolve a live de quem o criou. */
  entrarPeloLink(codigo: string): Promise<EntradaPeloLink>;
  /** Só o dono. */
  renomear(id: string, nome: string): Promise<{ readonly nome: string }>;
  /** Só o dono: o convite anterior deixa de valer. */
  novoConvite(id: string): Promise<{ readonly convite: string }>;
  /** Só o dono. */
  remover(id: string, conta: string): Promise<void>;
}

/** Ex.: `criarGruposWeb((u, i) => fetch(u, i)).obter("ABCDEFGH")`. */
export function criarGruposWeb(buscar: Buscar): GruposWeb {
  const ler = async <T>(caminho: string): Promise<T> => (await chamarWeb(buscar, "GET", `/web/api${caminho}`)) as T;
  const mandar = async <T>(caminho: string, corpo: object): Promise<T> => (await chamarWeb(buscar, "POST", `/web/api${caminho}`, corpo)) as T;
  const doGrupo = (id: string, acao = ""): string => `/grupos/${encodeURIComponent(id)}${acao}`;
  return {
    obter: (id) => ler(doGrupo(id)),
    criar: (nome, apelido) => mandar("/grupos", { nome, apelido }),
    entrar: (convite, apelido) => mandar("/grupos/entrar", { convite, apelido }),
    criarLinkDaLive: (id) => mandar(doGrupo(id, "/link-live"), {}),
    entrarPeloLink: (codigo) => mandar("/link-live/entrar", { codigo }),
    sair: (id) => mandar(doGrupo(id, "/sair"), {}),
    renomear: (id, nome) => mandar(doGrupo(id, "/nome"), { nome }),
    novoConvite: (id) => mandar(doGrupo(id, "/convite"), {}),
    async remover(id, conta) { await mandar(doGrupo(id, "/remover"), { conta }); },
  };
}

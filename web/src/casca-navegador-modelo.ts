// As decisões da casca do navegador, sem DOM (testáveis em Node): qual tela abrir, o que o endereço pede e a live do link.

export type TelaDoNavegador = "inicio" | "palco" | "transmitir" | "grupos" | "perfil" | "novidades" | "configuracoes";

export const TELAS_DO_NAVEGADOR: readonly TelaDoNavegador[] = ["inicio", "palco", "transmitir", "grupos", "perfil", "novidades", "configuracoes"];

export const ehTelaDoNavegador = (nome: string): nome is TelaDoNavegador => (TELAS_DO_NAVEGADOR as readonly string[]).includes(nome);

/** A tela do fragmento (`#grupos`), ou nulo. `#convite=` e `#live=` não são telas. */
export function telaDoEndereco(fragmento: string): TelaDoNavegador | null {
  const nome = fragmento.replace(/^#/, "");
  return ehTelaDoNavegador(nome) ? nome : null;
}

/** A barra desenha a foto pequena: o estado do Perfil traz a grande (`/g`). Outro endereço fica como veio. */
export function fotoDaBarra(avatar: string | null): string | null {
  return avatar?.replace(/^(\/fotos\/[0-9a-f]{32}\/)g$/, "$1m") ?? null;
}

export type PrimeiroPasso =
  | { readonly tipo: "entrada" }
  | { readonly tipo: "tela"; readonly tela: TelaDoNavegador; readonly convite: string; readonly live: string };

/**
 * O que fazer ao abrir a página. `logada` falso só quando o servidor disse isso (sem rede a Início abre e mostra o erro dela).
 * `live` é a do link "Abrir no navegador" (`#live=ID`): o palco abre e procura essa live nos grupos da conta (`abrirLiveDoLink`).
 */
export function primeiroPasso({ logada, live, convite, fragmento }: { readonly logada: boolean; readonly live: string; readonly convite: string; readonly fragmento: string }): PrimeiroPasso {
  if (!logada) return { tipo: "entrada" };
  if (live) return { tipo: "tela", tela: "palco", convite, live };
  return { tipo: "tela", tela: convite ? "grupos" : (telaDoEndereco(fragmento) ?? "inicio"), convite, live: "" };
}

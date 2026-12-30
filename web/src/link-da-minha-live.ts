// "Copiar link" de quem transmite pelo navegador (spec 059), como o app faz em MainForm.LinkDaLive.cs. Sem DOM. O link é uma credencial: nunca vai a log.

import type { PedidoDeDialogo, TipoDeAviso } from "./contrato";
import type { RespostaDeDialogo } from "./dialogo";
import { ErroDeSessao } from "./sessao-web";

export interface GrupoDoLink { readonly id: string; readonly nome: string }

export interface DependenciasDoLinkDaLive {
  readonly grupos: () => readonly GrupoDoLink[];
  readonly noAr: () => boolean;
  readonly criar: (grupo: string) => Promise<{ readonly link: string }>;
  readonly escolher: (grupos: readonly GrupoDoLink[]) => Promise<string | null>;
  readonly copiar: (texto: string) => Promise<void>;
  readonly perguntar: (pedido: PedidoDeDialogo) => Promise<RespostaDeDialogo>;
  readonly avisar: (texto: string, tipo: TipoDeAviso) => void;
}

const FRASES: Readonly<Record<string, string>> = {
  sem_live: "O servidor ainda não vê sua live neste grupo. Espere alguns segundos e copie o link de novo.",
  navegador_desligado: "Sua conta ainda não atende o navegador, então o link não abriria. Mande o convite do grupo (tela Grupos).",
  nao_encontrado: "O link da live está desligado no servidor agora. Mande o convite do grupo (tela Grupos).",
  ritmo: "Muitos pedidos em pouco tempo. Tente de novo em um minuto.",
};

/** Com um grupo só, copia direto; com vários, pergunta qual (a live está em todos, e o link entra em um). */
export async function copiarLinkDaMinhaLive(deps: DependenciasDoLinkDaLive): Promise<void> {
  const grupos = deps.grupos();
  if (!deps.noAr() || grupos.length === 0) return;
  const id = grupos.length === 1 ? grupos[0]!.id : await deps.escolher(grupos);
  const grupo = grupos.find((g) => g.id === id);
  if (!grupo || !deps.noAr()) return;
  let link: string;
  try { ({ link } = await deps.criar(grupo.id)); }
  catch (e) {
    deps.avisar(e instanceof ErroDeSessao ? (FRASES[e.codigo] ?? e.frase) : "Não consegui criar o link. Tente de novo.", "erro");
    return;
  }
  if (!deps.noAr()) return; // a live acabou enquanto o servidor respondia
  try {
    await deps.copiar(link);
    deps.avisar(`Link copiado. Quem abrir entra no grupo ${grupo.nome || "(sem nome)"} e assiste.`, "sucesso");
  } catch {
    // alguns navegadores só copiam dentro do clique: o link vai num campo, já selecionado
    await deps.perguntar({ titulo: "Link da live", texto: "Copie o link abaixo.", campo: { maximo: 300, valor: link }, botoes: [{ id: "fechar", rotulo: "Fechar" }] });
  }
}

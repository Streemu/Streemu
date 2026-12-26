// O nome, o avatar e a conta no Perfil, sem DOM (testável em Node). O estado vem do módulo `minhaconta` (app/Streemu/Ui/Web/ContaDaPonte.cs); a página só desenha e pede.

import { ErroDaPonte } from "./ponte";

export interface EstadoDaMinhaConta {
  readonly temConta: boolean;
  /** Muda quando a conta entra, sai ou é trocada (nunca o id dela): o rascunho do nome é da conta em que foi escrito. */
  readonly geracao: number;
  readonly nome: string;
  readonly nomeMaximo: number;
  /** `data:image/png` (no máximo 256 px de lado) ou nulo (vale a inicial do nome). */
  readonly avatar: string | null;
  readonly temAvatar: boolean;
  /** O envio da foto da conta (spec 058): a frase ("Enviando a foto..." ou o motivo) e se dá para tentar de novo; nulo ou ausente = nada a dizer. */
  readonly foto?: { readonly texto: string; readonly tentar: boolean } | null;
  readonly usarDiscord: boolean;
  readonly participarDiscord: boolean;
  readonly situacao: string;
  readonly podeVincular: boolean;
  /** Só o navegador manda: sem os cartões do Discord e de excluir, e sair é "Sair". */
  readonly navegador?: boolean;
  /** Só o navegador manda: há um envio ou remoção da foto em curso, e os botões dela esperam. */
  readonly ocupada?: boolean;
  /** O servidor não guarda foto: os botões dela somem. */
  readonly semFoto?: boolean;
  /** Ação esperando o navegador; nulo = nenhuma. */
  readonly espera: string | null;
  readonly aviso: { readonly texto: string; readonly erro: boolean } | null;
  /** O navegador não abriu: `minhaconta.copiarEndereco` leva o endereço à área de transferência. */
  readonly temEndereco: boolean;
  readonly textos: { readonly sairDestePc: string; readonly vincular: string; readonly sairDeTodos: string; readonly excluir: string };
}

/** Os botões da foto desabilitados. `ocupada` ausente (o app) deixa escolher e tentar como a tela os deixou. */
export function botoesDaFoto(e: Pick<EstadoDaMinhaConta, "temAvatar" | "ocupada">): { readonly remover: boolean; readonly escolherETentar: boolean | null } {
  return { remover: !e.temAvatar || e.ocupada === true, escolherETentar: e.ocupada ?? null };
}

/** O motivo de o nome digitado não poder ser salvo, ou nulo (pode). Igual ao atual não é erro: só não há o que salvar. */
export function problemaDoNome(digitado: string, maximo: number): string | null {
  const nome = digitado.trim();
  if (nome === "") return "Escreva um nome com pelo menos uma letra.";
  if (nome.length > maximo) return `O nome tem no máximo ${maximo} letras. Encurte e salve de novo.`;
  return null;
}

export function podeSalvarNome(digitado: string, estado: Pick<EstadoDaMinhaConta, "temConta" | "nome" | "nomeMaximo">, salvando: boolean): boolean {
  return estado.temConta && !salvando && problemaDoNome(digitado, estado.nomeMaximo) === null && digitado.trim() !== estado.nome;
}

/**
 * O que o campo do nome mostra quando chega um estado novo. Um rascunho (diferente do nome salvo) fica, com ou sem foco: escolher a imagem não pode apagar o nome digitado.
 * Sai quando é o que o app já salvou ou quando a conta muda (o Esc e o salvar são da tela).
 */
export function textoDoCampo(digitado: string, nomeAnterior: string | null, nomeNovo: string, mesmaConta = true): string {
  if (nomeAnterior === null || !mesmaConta) return nomeNovo;
  return digitado !== nomeAnterior && digitado.trim() !== nomeNovo ? digitado : nomeNovo;
}

/** O motor não tem o módulo (navegador puro): a seção some. Qualquer outro erro é passageiro e não apaga a conta da tela. */
export const semModulo = (erro: unknown): boolean => erro instanceof ErroDaPonte && (erro.codigo === "indisponivel" || erro.codigo === "comando_desconhecido");

export const inicialDoNome = (nome: string): string => (Array.from(nome.trim())[0] ?? "?").toLocaleUpperCase("pt-BR");

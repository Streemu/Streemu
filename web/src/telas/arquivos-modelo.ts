// O que a tela Arquivos recebe dos módulos do app (Ui/Web/ArquivosDaPonte.cs) e as regras puras que ela usa. Sem DOM, para os testes rodarem sem navegador.

export interface AcaoDeArquivo {
  readonly texto: string;
  readonly principal: boolean;
  readonly codigo: string;
}

export interface LinhaDeArquivo {
  readonly letra: string;
  readonly titulo: string;
  readonly apoio: string;
  readonly selo: string | null;
  readonly tom: "ok" | "atencao" | "neutro" | null;
  readonly pct: number | null;
  readonly acoes: readonly AcaoDeArquivo[];
}

export interface Andamento extends LinhaDeArquivo {
  readonly pedido: string;
}

export interface ItemDoHistorico extends LinhaDeArquivo {
  readonly id: string;
}

export interface Escolhido {
  readonly id: string;
  readonly nome: string;
  readonly tamanho: string;
  readonly tipo: "programa" | "arquivo";
}

/** Módulo `arquivos`. Com `ligado: false` só há essa chave. */
export interface EstadoDeArquivos {
  readonly ligado: boolean;
  readonly amigo: string | null;
  readonly escolhidos: readonly Escolhido[];
  readonly maximo: number;
  readonly rodape: string;
  readonly podeEnviar: boolean;
  readonly aviso: string | null;
  readonly andamento: readonly Andamento[];
  readonly pasta: string;
}

export interface Amigo {
  readonly id: string;
  readonly apelido: string;
  readonly letra: string;
  readonly foto: string | null;
  readonly corDoNome: string | null;
  readonly insignia: string | null;
}

/** Módulo `arquivosamigos`: só quem está online. */
export interface EstadoDosAmigos {
  readonly amigos: readonly Amigo[];
}

/** Módulo `arquivoshistorico`. */
export interface EstadoDoHistorico {
  readonly recebidos: readonly ItemDoHistorico[];
  readonly enviados: readonly ItemDoHistorico[];
}

export interface PedidoDeArquivo {
  readonly pedido: string;
  readonly letra: string;
  readonly alerta: boolean;
  readonly titulo: string;
  readonly apoio: string;
  readonly arquivos: readonly { readonly nome: string; readonly tamanho: string }[];
  readonly pasta: string | null;
  readonly acoes: readonly AcaoDeArquivo[];
}

/** Módulo `pedidosarquivo` (global): o que espera uma resposta minha. */
export interface EstadoDosPedidos {
  readonly pedidos: readonly PedidoDeArquivo[];
}

/** A busca de amigo aparece a partir de tantos online; com menos, a lista já cabe na vista. */
export const AMIGOS_PARA_BUSCAR = 6;

/** Quantos arquivos o cartão de um pedido lista antes do "e mais N". */
export const ARQUIVOS_NO_CARTAO = 4;

const simples = (texto: string): string => texto.normalize("NFD").replace(/\p{Diacritic}/gu, "").toLowerCase();

/** Por nome, sem diferenciar maiúsculas nem acentos; busca vazia = todos. */
export function filtrarAmigos(amigos: readonly Amigo[], busca: string): readonly Amigo[] {
  const procurado = simples(busca.trim());
  return procurado === "" ? amigos : amigos.filter((a) => simples(a.apelido).includes(procurado));
}

/** O tanto da barra (0 a 1) para uma porcentagem. */
export function fracaoDaBarra(pct: number): number {
  return Math.min(100, Math.max(0, pct)) / 100;
}

/** Muda quando os botões mudam: só então são refeitos (o progresso não tira o foco deles). */
export function assinaturaDasAcoes(acoes: readonly AcaoDeArquivo[]): string {
  return acoes.map((a) => `${a.codigo}|${a.texto}|${a.principal ? 1 : 0}`).join(";");
}

interface WebviewComObjetos {
  postMessageWithAdditionalObjects?: (mensagem: unknown, objetos: ArrayLike<unknown>) => void;
}

/**
 * Entrega ao app os arquivos soltos na página (os caminhos ficam lá; a página nunca os vê). Depois peça `arquivos.soltar`, que os usa. Fora do app, ou num WebView2 antigo, não manda nada e o
 * `soltar` responde a frase com o caminho alternativo. Devolve se mandou.
 */
export function mandarSoltos(webview: unknown, arquivos: ArrayLike<unknown>): boolean {
  const app = webview as WebviewComObjetos | undefined;
  if (typeof app?.postMessageWithAdditionalObjects !== "function" || arquivos.length === 0) return false;
  app.postMessageWithAdditionalObjects("arquivos.soltos", arquivos);
  return true;
}

/** Depois que uma linha com botões sai ou troca de lugar, os cliques na lista não valem por este tempo (o tempo de um clique duplo, como na Início). */
export const TRAVA_DE_CLIQUE_MS = 400;

/** Alguma chave saiu ou quem ficou mudou de posição: o que está debaixo do ponteiro já é outro. Entrar no fim não muda nada. */
export function mudouDeLugar(antes: readonly string[], depois: readonly string[]): boolean {
  return antes.some((chave, i) => depois.indexOf(chave) !== i);
}

/** Liga a trava quando a lista se rearranja; `travada()` diz se o clique de agora deve ser ignorado (um clique duplo não atinge o pedido de outra pessoa). */
export function criarTravaDeClique(agora: () => number): { anotar(chaves: readonly string[]): void; travada(): boolean } {
  let anteriores: readonly string[] = [];
  let ate = 0;
  return {
    anotar(chaves) {
      if (mudouDeLugar(anteriores, chaves)) ate = agora() + TRAVA_DE_CLIQUE_MS;
      anteriores = chaves;
    },
    travada: () => agora() < ate,
  };
}

/** O tempo que uma linha nova do histórico espera enquanto a pessoa está com o mouse ou o foco na lista. */
export const ESPERA_DO_HISTORICO_MS = 5000;

export interface AmbienteDaEspera {
  /** O ponteiro ou o foco está na lista. */
  ocupada(): boolean;
  /** Chama `fim` depois de `ms`; devolve o cancelamento. */
  prazo(fim: () => void, ms: number): () => void;
}

/**
 * Segura o estado do histórico que traz linha nova (ela entra no topo e empurraria o botão debaixo do ponteiro) até a pessoa sair da lista ou passar o teto. Sem linha nova, aplica na hora.
 * `liberar` é chamado quando o ponteiro ou o foco sai.
 */
export function criarEsperaDoHistorico(aplicar: (estado: EstadoDoHistorico) => void, amb: AmbienteDaEspera): { receber(estado: EstadoDoHistorico): void; liberar(): void } {
  const chaves = (e: EstadoDoHistorico): string[] => [...e.recebidos, ...e.enviados].map((i) => i.id);
  let aplicadas = new Set<string>();
  let pendente: EstadoDoHistorico | null = null;
  let cancelar: (() => void) | null = null;
  const agora = (estado: EstadoDoHistorico): void => {
    cancelar?.();
    cancelar = null;
    pendente = null;
    aplicadas = new Set(chaves(estado));
    aplicar(estado);
  };
  return {
    receber(estado) {
      if (!amb.ocupada() || chaves(estado).every((c) => aplicadas.has(c))) { agora(estado); return; }
      pendente = estado;
      cancelar ??= amb.prazo(() => { if (pendente !== null) agora(pendente); }, ESPERA_DO_HISTORICO_MS);
    },
    liberar() {
      if (pendente !== null && !amb.ocupada()) agora(pendente);
    },
  };
}

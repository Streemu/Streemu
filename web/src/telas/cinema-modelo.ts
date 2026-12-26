// O Cinema na casca (módulo `cinema`): os tipos do estado que o app manda (Ui/Web/CinemaDaPonte.cs) e as regras puras da página.

export interface PessoaDoCinema { readonly nome: string; readonly papel: string | null; readonly estado: string | null; readonly tom: string; readonly foto: string | null }

export interface CartaoDoCinema {
  readonly id: string; readonly nome: string; readonly anfitriao: string; readonly estado: string; readonly pessoas: number | null;
  readonly quem: readonly PessoaDoCinema[]; readonly capa: string | null;
}

export interface OpcaoDoCinema {
  readonly codigo: "principal" | "assistir" | "tenho"; readonly titulo: string; readonly detalhe: string; readonly rotulo: string; readonly primario: boolean; readonly habilitado: boolean;
}

export interface EntradaDoCinema {
  readonly id: string; readonly tipo: "criar" | "entrada" | "baixando" | "encerrada"; readonly titulo: string; readonly subtitulo: string; readonly estado: string;
  readonly pergunta: string; readonly rodape: string; readonly capa: string | null; readonly opcoes: readonly OpcaoDoCinema[];
  readonly progresso: { readonly pct: number; readonly mbs: number; readonly falta: string } | null;
}

export interface SessaoDoCinema {
  readonly id: string; readonly tipo: "arquivo" | "transmissao"; readonly titulo: string; readonly dono: string; readonly anfitriao: boolean; readonly linha: string;
  readonly pessoas: readonly PessoaDoCinema[];
  readonly fila: { readonly itens: readonly string[]; readonly atual: number; readonly minha: boolean; readonly dono: string; readonly aberta: boolean };
  readonly opcoes: { readonly todos: boolean; readonly transmitir: boolean; readonly esperar: boolean; readonly esperarVisivel: boolean } | null;
  readonly controles: { readonly tocando: boolean; readonly podeControlar: boolean; readonly aguardando: boolean; readonly tempo: string } | null;
  readonly telaCheia: boolean;
}

export interface EstadoDoCinema {
  readonly vista: "lista" | "entrada" | "sessao"; readonly aviso: string | null; readonly semRede: string | null; readonly participando: boolean;
  readonly sessoes: readonly CartaoDoCinema[]; readonly entrada: EntradaDoCinema | null; readonly sessao: SessaoDoCinema | null;
}

export interface Area { readonly x: number; readonly y: number; readonly largura: number; readonly altura: number }

export const SEM_AREA: Area = { x: 0, y: 0, largura: 0, altura: 0 };

/** O retângulo do buraco em px CSS inteiros. Fora do documento ou sem tamanho = sem área (o app decide o que fazer). */
export function medirArea(r: { left: number; top: number; width: number; height: number } | null): Area {
  if (r === null || r.width < 1 || r.height < 1) return SEM_AREA;
  return { x: Math.round(r.left), y: Math.round(r.top), largura: Math.round(r.width), altura: Math.round(r.height) };
}

export const mesmaArea = (a: Area, b: Area): boolean => a.x === b.x && a.y === b.y && a.largura === b.largura && a.altura === b.altura;

export type TeclaDoCinema = "espaco" | "esquerda" | "direita" | "esc" | "l" | "f";

/**
 * A tecla da página que vai para o player (o mpv não recebe teclado). Num campo de texto, nada vai; num botão, caixa ou item de lista, espaço e setas são dele (só Esc, L e F vão).
 */
export function teclaDoCinema(tecla: string, foco: "texto" | "controle" | "fora", comModificador: boolean): TeclaDoCinema | null {
  if (comModificador || foco === "texto") return null;
  switch (tecla) {
    case "Escape": return "esc";
    case "l": case "L": return "l";
    case "f": case "F": return "f";
    case " ": return foco === "fora" ? "espaco" : null;
    case "ArrowLeft": return foco === "fora" ? "esquerda" : null;
    case "ArrowRight": return foco === "fora" ? "direita" : null;
    default: return null;
  }
}

/** Onde um arquivo arrastado vale agora: a entrada escolhida, a minha sessão (vai para a fila) ou a lista (vira "criar"). Nulo = aqui não. */
export function destinoDoSolto(e: EstadoDoCinema): { readonly id: string; readonly criar: boolean } | null {
  if (e.vista === "lista") return e.semRede === null && !e.participando ? { id: "criar", criar: true } : null;
  if (e.vista === "entrada") return e.entrada === null || e.entrada.tipo === "baixando" || e.entrada.tipo === "encerrada" ? null : { id: e.entrada.id, criar: false };
  return e.sessao !== null && e.sessao.tipo === "arquivo" && e.sessao.anfitriao ? { id: e.sessao.id, criar: false } : null;
}

export function textoDoProgresso(p: NonNullable<EntradaDoCinema["progresso"]>): string {
  return [`${p.pct}%`, `${p.mbs.toLocaleString("pt-BR", { minimumFractionDigits: 1, maximumFractionDigits: 1 })} MB/s`, p.falta].filter((t) => t !== "").join(" · ");
}

export const quantasPessoas = (n: number | null): string => (n === null || n <= 0 ? "" : n === 1 ? "1 pessoa junto" : `${n} pessoas juntas`);

export interface FilaVista { readonly sessao: string; readonly aberta: boolean }

/**
 * O painel lateral depois de um estado: cada mudança de `fila.aberta` (tecla L, botão Fila do mpv) alterna o painel, então o primeiro toque sempre aparece, mesmo depois do botão "Painel".
 * O primeiro estado de uma sessão não alterna.
 */
export const painelDepoisDaFila = (aberto: boolean, antes: FilaVista | null, agora: FilaVista): boolean =>
  antes !== null && antes.sessao === agora.sessao && antes.aberta !== agora.aberta ? !aberto : aberto;

export const TENTATIVAS_DE_IMAGEM = 3;

/**
 * As imagens por chave, pedidas uma vez. Resposta nula ou erro não fica guardado (a chave pode valer daqui a pouco), mas depois de `TENTATIVAS_DE_IMAGEM` sem imagem a chave desiste, para não pedir em laço.
 */
export function criarImagens(pedir: (chave: string) => Promise<string | null>, teto = 200): (chave: string) => Promise<string | null> {
  const pedidos = new Map<string, Promise<string | null>>();
  const falhas = new Map<string, number>();
  return (chave) => {
    let pedido = pedidos.get(chave);
    if (pedido !== undefined) return pedido;
    if (pedidos.size >= teto || falhas.size >= teto) { pedidos.clear(); falhas.clear(); }
    const nada = (): null => {
      const vezes = (falhas.get(chave) ?? 0) + 1;
      falhas.set(chave, vezes);
      if (vezes < TENTATIVAS_DE_IMAGEM) pedidos.delete(chave);
      return null;
    };
    pedido = pedir(chave).then((url) => url ?? nada(), nada);
    pedidos.set(chave, pedido);
    return pedido;
  };
}

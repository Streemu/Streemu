// As regras de interação do palco (CONTRATO-INTERFACE 3.22): o que um gesto, um clique ou uma tecla fazem. Puras, sem DOM nem relógio próprio (quem chama agenda).
import type { Agendar, GestoDoPalco, LiveDoPalco, TeclaDoPalco } from "./palco-modelo";
import type { PecaLayout } from "./palco-layout";

export const ESPERA_DO_CLIQUE_MS = 250;

/**
 * O clique no vídeo marca a peça na hora e só muda a disposição depois de um prazo: mudar já tiraria o vídeo de baixo do mouse antes do segundo clique, e o duplo clique nunca chegaria.
 * Um clique noutra peça antes do prazo vale para a outra.
 */
export function criarCliqueAdiado(agendar: Agendar, aplicar: (id: string) => void, marcar: (id: string | null) => void) {
  let pendente: { readonly id: string; readonly cancelar: () => void } | null = null;
  // o sobe-botão do segundo clique pode chegar depois do duplo clique: não vale como clique novo
  let ignorada: string | null = null;
  let esquecer: (() => void) | null = null;
  const cancelar = (): void => {
    if (pendente === null) return;
    pendente.cancelar();
    pendente = null;
    marcar(null);
  };
  return {
    clique(id: string): void {
      if (id === ignorada) return;
      cancelar();
      marcar(id);
      pendente = { id, cancelar: agendar(ESPERA_DO_CLIQUE_MS, () => { pendente = null; marcar(null); aplicar(id); }) };
    },
    duplo(id: string): void {
      cancelar();
      esquecer?.();
      ignorada = id;
      esquecer = agendar(ESPERA_DO_CLIQUE_MS, () => { ignorada = null; });
    },
    cancelar,
    pendente: (): string | null => pendente?.id ?? null,
  };
}

export type CliqueAdiado = ReturnType<typeof criarCliqueAdiado>;

export interface EfeitosDoGesto {
  telaCheia(id: string): void;
  trocar(id: string, alvo: string): void;
}

export function aplicarGesto(g: GestoDoPalco, lives: readonly LiveDoPalco[], telaCheia: string | null, clique: CliqueAdiado, efeitos: EfeitosDoGesto): void {
  const l = lives.find((x) => x.id === g.id);
  if (l === undefined) return;
  // em tela cheia ou na janela pequena o clique e o arrasto no vídeo não mexem na disposição do palco, que ninguém está vendo ali
  const solto = telaCheia !== null || l.pequena;
  switch (g.tipo) {
    case "clique": if (!solto) clique.clique(g.id); break;
    case "duploClique": clique.duplo(g.id); efeitos.telaCheia(g.id); break;
    case "arrastoComeco": clique.cancelar(); break;
    case "arrastoFim": clique.cancelar(); if (!solto && g.alvo !== null && g.alvo !== g.id) efeitos.trocar(g.id, g.alvo); break;
    default: break; // menu e movimento não mudam o palco
  }
}

export interface SituacaoDaTecla {
  readonly pecaFocada: string | null;
  readonly telaCheia: string | null;
  readonly noPalco: readonly string[];
  readonly foco: string | null;
}

/** Em que live a tecla vale. Sem peça focada: F e M vão para a única ou para a em destaque; as setas de volume, só para a única. */
export function alvoDaTecla(tipo: TeclaDoPalco["tipo"], s: SituacaoDaTecla): string | null {
  if (s.telaCheia !== null) return s.telaCheia;
  if (tipo === "sair") return null;
  if (s.pecaFocada !== null) return s.pecaFocada;
  if (s.noPalco.length === 1) return s.noPalco[0]!;
  return tipo === "volume" ? null : s.foco;
}

export type Direcao = "ArrowLeft" | "ArrowRight" | "ArrowUp" | "ArrowDown";

/** A peça vizinha na direção da seta (para trocar de lugar pelo teclado); o desalinhamento pesa o dobro da distância. */
export function vizinha(pecas: readonly PecaLayout[], id: string, direcao: Direcao): string | null {
  const centro = (p: PecaLayout) => ({ x: p.x + p.w / 2, y: p.y + p.h / 2 });
  const de = pecas.find((p) => p.id === id);
  if (de === undefined) return null;
  const a = centro(de);
  const horizontal = direcao === "ArrowLeft" || direcao === "ArrowRight";
  const sentido = direcao === "ArrowLeft" || direcao === "ArrowUp" ? -1 : 1;
  let melhor: { id: string; custo: number } | null = null;
  for (const p of pecas) {
    if (p.id === id) continue;
    const b = centro(p);
    const avanco = (horizontal ? b.x - a.x : b.y - a.y) * sentido;
    if (avanco <= 1) continue;
    const custo = avanco + 2 * Math.abs(horizontal ? b.y - a.y : b.x - a.x);
    if (melhor === null || custo < melhor.custo) melhor = { id: p.id, custo };
  }
  return melhor?.id ?? null;
}

export interface ChipDoTopo {
  readonly id: string;
  /** `destacar` = miniatura da Janelinha; `trazer` = está na janela pequena. */
  readonly tipo: "destacar" | "trazer";
  readonly texto: string;
}

const SITUACAO: Readonly<Record<LiveDoPalco["estado"], string>> = { abrindo: "abrindo", tocando: "", pausada: "pausada", consertando: "consertando", falhou: "falhou" };

/** Os chips do topo: o que o palco não mostra por si (a miniatura sem vídeo fica escondida atrás da grande; a da janela pequena não tem célula). */
export function chipsDoTopo(lives: readonly LiveDoPalco[], noPalco: readonly string[], miniaturas: readonly string[]): readonly ChipDoTopo[] {
  const chips: ChipDoTopo[] = [];
  for (const l of lives) {
    if (l.pequena && !noPalco.includes(l.id)) chips.push({ id: l.id, tipo: "trazer", texto: `${l.nome} · na janela pequena` });
    else if (miniaturas.includes(l.id)) chips.push({ id: l.id, tipo: "destacar", texto: [l.nome, SITUACAO[l.estado]].filter((x) => x !== "").join(" · ") });
  }
  return chips;
}

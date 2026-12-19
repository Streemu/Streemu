// A regra de "a barra já foi desenhada" (plano 048, F8b), sem DOM: o que a página usa para só avisar `barra.pronta` depois de dois quadros de verdade. Com a janela escondida (entrada do Windows com `--inicio`, bandeja)
// o navegador não pinta; avisar pronta nessa hora dava a barra web como ativa sem nenhum quadro e apagava a barra de sempre (campo de 2026-12-19: janela restaurada sem barra nenhuma). Por isso a página escondida ESPERA
// ficar visível; o prazo de segurança só vale com a página visível (um rAF que não vem).

export interface AmbienteDeQuadros {
  /** `document.visibilityState === "visible"` no momento. */
  visivel: () => boolean;
  /** Registra o aviso de que a visibilidade mudou; devolve como desfazer. */
  aoMudarVisibilidade: (cb: () => void) => () => void;
  quadro: (cb: () => void) => void;
  prazo: (cb: () => void, ms: number) => () => void;
}

export const PRAZO_DOS_QUADROS_MS = 400;

export function aguardarDoisQuadros(amb: AmbienteDeQuadros, prazoMs: number = PRAZO_DOS_QUADROS_MS): Promise<void> {
  return new Promise((fim) => {
    let pronto = false;
    let soltarPrazo: () => void = () => undefined;
    let soltarVisibilidade: () => void = () => undefined;
    const terminar = (): void => {
      if (pronto) return;
      pronto = true;
      soltarPrazo();
      soltarVisibilidade();
      fim();
    };
    let contando = false;
    // o prazo só vale com a página ainda visível: escondida de novo no meio da contagem (abriu e minimizou em menos de 400 ms), a contagem para e recomeça quando ela voltar
    const aoVencerPrazo = (): void => {
      if (amb.visivel()) { terminar(); return; }
      contando = false;
    };
    const comecar = (): void => {
      if (pronto || contando || !amb.visivel()) return;
      contando = true;
      soltarPrazo();
      soltarPrazo = amb.prazo(aoVencerPrazo, prazoMs);
      amb.quadro(() => amb.quadro(terminar)); // quadro só vem com a página visível: dois deles são dois desenhos de verdade
    };
    soltarVisibilidade = amb.aoMudarVisibilidade(comecar);
    comecar();
  });
}

/** O ambiente de verdade (navegador). */
export function ambienteDoNavegador(): AmbienteDeQuadros {
  return {
    visivel: () => document.visibilityState === "visible",
    aoMudarVisibilidade: (cb) => { document.addEventListener("visibilitychange", cb); return () => document.removeEventListener("visibilitychange", cb); },
    quadro: (cb) => { requestAnimationFrame(() => cb()); },
    prazo: (cb, ms) => { const t = setTimeout(cb, ms); return () => clearTimeout(t); },
  };
}

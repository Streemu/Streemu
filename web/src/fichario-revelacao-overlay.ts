// Spec 054, fatia 3: a revelação de sempre (spec 042, 14) por cima do fichário da casca. É a MESMA página da janela do WinForms (`/motor/revelacao.html`, servida da memória pelo app: lista fechada em
// `Ui/Web/ArtesDaCasca.cs`) num iframe do host falso (outra origem que a casca; postMessage pela origem do quadro): cartas de costas, uma por vez, clique vira, música e efeito por raridade, "Virar todas" e modo leve são dela. Esta camada só a hospeda: manda os itens (na ordem
// do modelo), o modo leve e se pode soar; ouve `vista` (a carta virou), `voar` (a carta virada vai sair: a tela a leva ao bolso) e `fechar`. A página fala por postMessage com a origem do quadro (nada de ponte do app).
// Falhou ao carregar (6 s sem resposta): some sem janela de erro e as cartas seguem novas, de costas nos bolsos.

import { el } from "./dom";
import type { ItemDaRevelacao } from "./fichario-revelacao-modelo";

/** O pedido de voo da página: o retângulo da carta virada, em px da janela do iframe. */
export interface VooPedido { readonly id: string; readonly x: number; readonly y: number; readonly w: number; readonly h: number }

export interface OpcoesDoOverlay {
  readonly itens: readonly ItemDaRevelacao[];
  readonly leve: boolean;
  readonly som: boolean;
  /** A carta (ou, no "Virar todas", as cartas) virou: a tela marca como vista. */
  aoVista(ids: readonly string[]): void;
  /** A carta virada vai sair: `retangulo` é o dela em px da janela (somar o do iframe é com `deslocamento`); a tela deve criar a carta de voo e chamar `seguir`. */
  aoVoar(pedido: VooPedido): void;
  /** A página fechou (botão, Esc, fim) ou o overlay foi desfeito. */
  aoFechar(): void;
  /** Não carregou a tempo ou caiu: o overlay já saiu. */
  aoFalhar(): void;
}

export interface OverlayDeRevelacao {
  readonly elemento: HTMLElement;
  /** O canto do iframe na janela: o retângulo da página mais isto dá o retângulo na janela. */
  deslocamento(): { readonly x: number; readonly y: number };
  /** A carta de voo está no lugar: a página pode seguir para a próxima. */
  seguir(): void;
  /** Pode soar agora? (modo leve, live, botão de som): a página só toca com `true`. */
  definirSom(ligado: boolean): void;
  /** Esc com o foco fora da página, ou a tela pedindo para sair: a página entrega a carta virada e fecha. */
  pedirFechar(): void;
  /** Tira o overlay sem avisar a página. */
  destruir(): void;
}

const ESPERA_DA_PAGINA = 6000;
const ESPERA_DO_FECHAR = 1000;

const esquemaDe = (pai: HTMLElement): "dark" | "light" => { const e = typeof getComputedStyle === "function" ? getComputedStyle(pai).colorScheme : ""; return e.includes("light") && !e.includes("dark") ? "light" : "dark"; };

/** Monta o overlay dentro de `pai` (a tela do fichário) e o devolve. A página só começa a trabalhar depois de avisar que carregou (`iniciada`). */
export function abrirRevelacaoNaCasca(pai: HTMLElement, o: OpcoesDoOverlay): OverlayDeRevelacao {
  const quadro = el("iframe", "fich-rev-quadro");
  quadro.setAttribute("title", o.itens.length === 1 ? "Insígnia nova" : "Insígnias novas");
  quadro.setAttribute("allow", "autoplay");
  quadro.src = `/motor/revelacao.html?casca=1&esquema=${esquemaDe(pai)}`;
  const veu = el("div", "fich-rev-veu");
  veu.setAttribute("aria-hidden", "true");
  const raiz = el("div", "fich-rev-overlay", undefined, [veu, quadro]);
  raiz.setAttribute("role", "dialog");
  raiz.setAttribute("aria-modal", "true");
  raiz.setAttribute("aria-label", o.itens.length === 1 ? "Insígnia nova" : "Insígnias novas");
  raiz.dataset["estado"] = "carregando";
  pai.append(raiz);

  let vivo = true;
  let iniciada = false;
  const ids = new Set(o.itens.map((i) => i.id));
  // No app a casca vem por NavigateToString (origem opaca "null") e a página do motor, de um host falso: `location.origin` não serve. A origem certa é a do próprio quadro.
  const origemDoQuadro = ((): string => { try { return new URL(quadro.src, document.baseURI).origin; } catch { return location.origin; } })();
  const enviar = (msg: Record<string, unknown>): void => { try { quadro.contentWindow?.postMessage(msg, origemDoQuadro); } catch { /* o quadro já saiu */ } };
  const destruir = (): void => {
    if (!vivo) return;
    vivo = false;
    window.clearTimeout(espera);
    window.removeEventListener("message", ouvir);
    raiz.remove();
  };
  const espera = window.setTimeout(() => { if (vivo && !iniciada) { destruir(); o.aoFalhar(); } }, ESPERA_DA_PAGINA);

  function ouvir(e: MessageEvent): void {
    if (!vivo || e.source !== quadro.contentWindow || e.origin !== origemDoQuadro) return;
    const d = e.data as { tipo?: unknown; ids?: unknown; id?: unknown; x?: unknown; y?: unknown; w?: unknown; h?: unknown } | null;
    if (d === null || typeof d !== "object" || typeof d.tipo !== "string") return;
    switch (d.tipo) {
      case "iniciada":
        if (iniciada) return;
        iniciada = true;
        window.clearTimeout(espera);
        enviar({ tipo: "revelacao", itens: o.itens, leve: o.leve, som: o.som, fundo: "#000000" });
        raiz.dataset["estado"] = "pronto";
        quadro.focus({ preventScroll: true });
        break;
      case "vista": {
        const lista = Array.isArray(d.ids) ? d.ids.filter((x): x is string => typeof x === "string" && ids.has(x)) : [];
        if (lista.length > 0) o.aoVista(lista);
        break;
      }
      case "voar":
        if (typeof d.id === "string" && ids.has(d.id) && [d.x, d.y, d.w, d.h].every((n) => typeof n === "number" && Number.isFinite(n))) o.aoVoar({ id: d.id, x: d.x as number, y: d.y as number, w: d.w as number, h: d.h as number });
        else enviar({ tipo: "seguir" }); // pedido torto: a página não fica esperando
        break;
      case "fechar":
        destruir();
        o.aoFechar();
        break;
      case "erro":
        break; // só vai ao log no app; aqui a página segue
      default:
        break;
    }
  }
  window.addEventListener("message", ouvir);

  return {
    elemento: raiz,
    deslocamento() { const r = quadro.getBoundingClientRect(); return { x: r.left, y: r.top }; },
    seguir() { enviar({ tipo: "seguir" }); },
    definirSom(ligado) { enviar({ tipo: "som", ligado }); },
    pedirFechar() {
      if (!vivo) return;
      if (!iniciada) { destruir(); o.aoFechar(); return; }
      enviar({ tipo: "fechar" });
      // a página pode ter travado depois de iniciada: sem resposta em ~1 s o overlay sai por conta própria (senão ficaria preso por cima do fichário)
      window.setTimeout(() => { if (vivo) { destruir(); o.aoFechar(); } }, ESPERA_DO_FECHAR);
    },
    destruir,
  };
}

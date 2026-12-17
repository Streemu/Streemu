// O XP e o nível da própria conta na tela (spec 042, 7.2.2): a barra que enche e sobe de nível com uma animação curta, e o cartão "Seu nível" do Perfil (número grande, barra, "X / Y XP" e a pílula
// da recompensa). Só a própria pessoa tem isso (o app só manda o `xp` dela; amigo tem só o nível). Os textos e o plano da animação saem de nivel-modelo.ts (sem DOM, testado).
// Leve de propósito: a animação é uma só por mudança (Web Animations API sobre `width`, e `transform`/`opacity` no brilho), sem laço, sem timer e sem medir layout; com "reduzir movimento" vai direto ao valor.

import type { XpDaConta } from "./contrato";
import { com, el } from "./dom";
import { DURACAO_DO_XP, dicaCompletaDoXp, dicaDaPilula, dicaDoXp, percentualDoXp, planoDoXp, quadrosDaSubida, rotuloDaPilula, textoDoXp } from "./nivel-modelo";

/** O que cada lugar da tela mostrou por último: a barra é recriada a cada redesenho, e é a comparação com a leitura anterior que decide se há o que animar. */
const ultimoXp = new Map<string, XpDaConta>();

const reduzirMovimento = (): boolean => typeof matchMedia === "function" && matchMedia("(prefers-reduced-motion: reduce)").matches;

/**
 * Põe a largura do preenchimento `cheio` e, se o XP subiu desde a última vez que `chave` mostrou, anima até lá. Sem `xp` (servidor antigo, chave desligada) usa `fracaoSemXp` (de 0 a 1) como sempre foi.
 * O valor final é sempre posto direto no estilo: a animação só pinta o caminho, então quem não anima (ou falha) vê o certo.
 */
export function pintarXp(cheio: HTMLElement, chave: string, xp: XpDaConta | null, fracaoSemXp: number): void {
  if (xp === null) {
    ultimoXp.delete(chave);
    cheio.style.width = `${Math.round(Math.max(0, Math.min(1, Number.isFinite(fracaoSemXp) ? fracaoSemXp : 0)) * 100)}%`;
    return;
  }
  const antes = ultimoXp.get(chave) ?? null;
  ultimoXp.set(chave, xp);
  const destino = percentualDoXp(xp);
  cheio.style.width = `${destino}%`;
  const plano = planoDoXp(antes, xp, reduzirMovimento());
  if (antes === null || typeof cheio.animate !== "function" || (plano !== "enche" && plano !== "sobe")) return;
  const de = percentualDoXp(antes);
  if (plano === "enche") {
    cheio.animate([{ width: `${de}%` }, { width: `${destino}%` }], { duration: DURACAO_DO_XP.encher, easing: "ease-out" });
    return;
  }
  const total = DURACAO_DO_XP.fimDoNivel + DURACAO_DO_XP.depoisDoNivel;
  cheio.animate(quadrosDaSubida(de, destino).map((q) => ({ width: q.largura, offset: q.offset })), { duration: total, easing: "linear" });
  // o brilho passa pela barra inteira (o trilho, não o preenchimento, que na volta ao começo está quase vazio) depois da volta: um bloco claro que anda por `transform` e some por `opacity`
  const trilho = cheio.parentElement;
  if (trilho === null) return;
  const brilho = el("span", "xp-brilho");
  trilho.append(brilho);
  const passada = brilho.animate(
    [{ transform: "translateX(-100%)", opacity: 0 }, { transform: "translateX(0)", opacity: 0.85, offset: 0.4 }, { transform: "translateX(100%)", opacity: 0 }],
    { duration: DURACAO_DO_XP.brilho, delay: DURACAO_DO_XP.fimDoNivel, easing: "ease-in-out", fill: "backwards" },
  );
  passada.onfinish = () => brilho.remove();
  passada.oncancel = () => brilho.remove();
}

/** A barra do cartão: o trilho com o preenchimento animado; `role=progressbar` com o texto completo para o leitor de tela. */
function barraDoNivel(xp: XpDaConta, chave: string, classe: string): HTMLElement {
  const cheio = el("span", "nivel-cheio");
  const barra = com(el("div", classe, undefined, [cheio]), {
    role: "progressbar", "aria-label": "Progresso do nível da conta", "aria-valuemin": "0", "aria-valuemax": "100",
    "aria-valuenow": String(Math.round(percentualDoXp(xp))), "aria-valuetext": dicaDoXp(xp),
  });
  pintarXp(cheio, chave, xp, 0);
  return barra;
}

/**
 * O cartão "Seu nível" do Perfil: o número do nível grande, a barra e "X / Y XP", com a pílula da recompensa; o detalhe (quanto falta e o total) fica na dica.
 * Sem rótulo "Seu nível" na tela: o número e a barra já dizem (o nome vai só no `aria-label`).
 */
export function cartaoDeNivel(xp: XpDaConta, chave: string): HTMLElement {
  const numero = el("div", "nivel-numero", undefined, [el("span", "nivel-nv", "Nv"), el("span", "nivel-n", String(xp.nivel))]);
  const pilula = com(el("span", "nivel-pilula", rotuloDaPilula(xp)), { title: dicaDaPilula(xp) });
  const linha = el("div", "nivel-linha", undefined, [el("span", "nivel-xp", textoDoXp(xp)), pilula]);
  return com(el("section", "nivel-cartao", undefined, [numero, el("div", "nivel-meio", undefined, [barraDoNivel(xp, chave, "nivel-barra"), linha])]), { "aria-label": "Seu nível", title: dicaCompletaDoXp(xp) });
}

/** A versão pequena (o cartão que abre ao clicar no avatar): a barra e "X / Y XP", sem número grande nem pílula (o nível já está no topo do cartão). */
export function barraCompactaDoNivel(xp: XpDaConta, chave: string): HTMLElement {
  return com(el("div", "cartao-xp", undefined, [barraDoNivel(xp, chave, "cartao-xp-barra nivel-barra"), el("span", "t-apoio", textoDoXp(xp))]), { title: dicaCompletaDoXp(xp) });
}

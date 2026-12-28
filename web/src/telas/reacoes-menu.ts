// O menu de emotes da Mumu (spec 060, 5.1): uma grade com todos se mexendo. O mesmo desenho na janelinha do app por cima do vídeo (`menu-janela.ts`) e suspenso na "Conversa da live".
// Teclado: setas, Home/End, Enter/Espaço; Esc e Tab fecham. Quem abre decide o que fazer com a escolha.

import "./reacoes-menu.css";
import { com, el } from "../dom";
import { animarEmote, imagemDoEmote, pararEmote, ROTULO_DOS_EMOTES } from "./reacoes-emotes";
import { codigoDoEmote, EMOTES } from "./reacoes-modelo";
import { proximoNaGrade } from "./transmitir.modelo";

export interface MenuDeEmotes {
  readonly elemento: HTMLElement;
  focar(): void;
  /** Todos se mexem (ou param). Parar é obrigatório ao fechar: fora de vista nada pode gastar. */
  animar(ligado: boolean): void;
}

export function criarMenuDeEmotes(acoes: { aoEscolher(id: string): void; aoFechar(): void }): MenuDeEmotes {
  const botoes = EMOTES.map((id) => {
    const b = com(el("button", "emt-item", undefined, [imagemDoEmote(id)]), { type: "button", tabindex: "-1", "aria-label": codigoDoEmote(id), "data-emote": id });
    b.addEventListener("click", () => acoes.aoEscolher(id));
    return b;
  });
  const imagens = botoes.map((b) => b.querySelector("img")!);
  const grade = el("div", "emt-grade", undefined, botoes);
  const pe = com(el("div", "emt-pe", ROTULO_DOS_EMOTES), { "aria-hidden": "true" });
  const elemento = com(el("div", "emt", undefined, [grade, pe]), { role: "dialog", "aria-label": ROTULO_DOS_EMOTES, tabindex: "-1" });

  const dizer = (alvo: EventTarget | null): void => {
    const id = alvo instanceof Element ? alvo.closest<HTMLElement>(".emt-item")?.dataset["emote"] : undefined;
    pe.textContent = id === undefined ? ROTULO_DOS_EMOTES : codigoDoEmote(id);
    pe.classList.toggle("codigo", id !== undefined);
  };
  grade.addEventListener("pointerover", (e) => dizer(e.target));
  grade.addEventListener("pointerleave", () => dizer(document.activeElement));
  grade.addEventListener("focusin", (e) => dizer(e.target));
  elemento.addEventListener("mousedown", (e) => e.preventDefault()); // o clique não tira o cursor do campo de quem abriu
  elemento.addEventListener("keydown", (e) => {
    if (e.key === "Escape" || e.key === "Tab") { e.preventDefault(); e.stopPropagation(); acoes.aoFechar(); return; }
    const colunas = Math.max(1, botoes.filter((b) => b.offsetTop === botoes[0]!.offsetTop).length);
    const atual = botoes.indexOf(document.activeElement as HTMLButtonElement);
    const vai = proximoNaGrade(Math.max(0, atual), e.key, botoes.length, colunas);
    if (vai === null) return;
    e.preventDefault();
    e.stopPropagation();
    botoes[atual < 0 && e.key !== "End" ? 0 : vai]!.focus(); // sem nenhum escolhido, a seta entra no primeiro
  });

  return {
    elemento,
    focar: () => elemento.focus({ preventScroll: true }),
    animar: (ligado) => imagens.forEach((i) => (ligado ? animarEmote(i) : pararEmote(i))),
  };
}

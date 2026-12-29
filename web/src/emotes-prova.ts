// Só na prova no navegador (`?tela=emotes`): o menu de emotes do jeito que a janelinha do app o mostra, para olhar e fotografar (spec 061).

import "./menu.css";
import { el } from "./dom";
import { criarMenuDeEmotes } from "./telas/reacoes-menu";

export function montarProvaDoMenu(raiz: HTMLElement): void {
  const menu = criarMenuDeEmotes({ aoEscolher: () => {}, aoFechar: () => {} });
  raiz.replaceChildren(el("div", "janela", undefined, [menu.elemento]));
  menu.focar();
  menu.animar(true);
}

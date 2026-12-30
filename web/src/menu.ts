// O menu do app desenhado pela página: o mesmo componente na janela de página (menu do amigo e seletor de grupo, `menu-janela.ts`) e suspenso dentro de uma tela (o "Mais" do cartão de grupo).
// Teclado: setas, Home/End, letra, Enter/Espaço, → abre o submenu, ← fecha, Esc fecha (o submenu primeiro) e Tab fecha. O submenu abre dentro do próprio menu (a janela só mede de novo).

import "./menu.css";
import { com, el } from "./dom";
import { icone } from "./icones";

export interface ItemDoMenu {
  readonly id?: string;
  readonly rotulo?: string;
  readonly marcado?: boolean;
  readonly desligado?: boolean;
  /** Ação que tira algo (ex.: sair do grupo): texto na cor de perigo. */
  readonly perigo?: boolean;
  readonly separador?: boolean;
  readonly filhos?: readonly ItemDoMenu[];
}

export interface OpcoesDoMenu {
  readonly titulo?: string | null;
  readonly itens: readonly ItemDoMenu[];
  aoEscolher(id: string): void;
  aoFechar(): void;
}

export interface MenuDesenhado {
  readonly elemento: HTMLElement;
  /** Põe o foco no primeiro item que se pode escolher (ou no marcado). */
  focar(): void;
}

/** A próxima posição andando `passo`, dando a volta. Sem item, -1. */
export function mover(total: number, atual: number, passo: number): number {
  if (total <= 0) return -1;
  return atual < 0 ? (passo > 0 ? 0 : total - 1) : (((atual + passo) % total) + total) % total;
}

const semAcento = (texto: string): string => texto.normalize("NFD").replace(/[\u0300-\u036f]/g, "").toLocaleLowerCase("pt-BR");

/** O próximo item (depois do atual, dando a volta) cujo rótulo começa com a letra; -1 se nenhum. */
export function pelaLetra(rotulos: readonly string[], atual: number, letra: string): number {
  const alvo = semAcento(letra);
  for (let passo = 1; passo <= rotulos.length; passo++) {
    const i = mover(rotulos.length, atual, passo);
    if (semAcento(rotulos[i] ?? "").startsWith(alvo)) return i;
  }
  return -1;
}

export function desenharMenu({ titulo, itens, aoEscolher, aoFechar }: OpcoesDoMenu): MenuDesenhado {
  const menu = com(el("div", "menu"), { role: "menu", "aria-label": titulo ?? "Menu" });
  if (titulo !== undefined && titulo !== null && titulo !== "") menu.append(com(el("div", "menu-titulo", titulo), { "aria-hidden": "true" }));
  const paiDe = new Map<HTMLElement, HTMLElement>(); // item de submenu → o item que o abre
  const filhosDe = new Map<HTMLElement, HTMLElement>(); // item que abre → o grupo dos filhos

  const abrirFilhos = (pai: HTMLElement, aberto: boolean): void => {
    const grupo = filhosDe.get(pai);
    if (grupo === undefined) return;
    grupo.hidden = !aberto;
    pai.setAttribute("aria-expanded", String(aberto));
    pai.classList.toggle("aberto", aberto);
  };

  const montar = (lista: readonly ItemDoMenu[], onde: HTMLElement, pai: HTMLElement | null): void => {
    // num grupo com algum marcado, todos são de escolha (o leitor de tela diz qual está marcado)
    const deEscolha = lista.some((i) => i.marcado === true);
    for (const item of lista) {
      if (item.separador === true) { onde.append(com(el("div", "menu-separador"), { role: "separator" })); continue; }
      const temFilhos = item.filhos !== undefined && item.filhos.length > 0;
      const marcado = item.marcado === true;
      const botao = com(el("button", "menu-item"), { type: "button", tabindex: "-1", role: deEscolha && !temFilhos ? "menuitemradio" : "menuitem" });
      if (deEscolha && !temFilhos) botao.setAttribute("aria-checked", String(marcado));
      if (item.desligado === true) botao.setAttribute("aria-disabled", "true");
      if (item.perigo === true) botao.classList.add("perigo");
      botao.append(el("span", "menu-marca", undefined, marcado ? [icone("ok", 16)] : []), el("span", "menu-rotulo", item.rotulo ?? ""));
      if (pai !== null) paiDe.set(botao, pai);
      onde.append(botao);
      if (temFilhos) {
        const grupo = com(el("div", "menu-filhos"), { role: "group", "aria-label": item.rotulo ?? "" });
        botao.setAttribute("aria-haspopup", "menu");
        botao.append(el("span", "menu-seta", undefined, [icone("setaDireita", 14)]));
        filhosDe.set(botao, grupo);
        onde.append(grupo);
        montar(item.filhos ?? [], grupo, botao);
        abrirFilhos(botao, false);
        botao.addEventListener("click", () => abrirFilhos(botao, botao.getAttribute("aria-expanded") !== "true"));
      } else {
        botao.addEventListener("click", () => { if (item.desligado !== true && item.id !== undefined) aoEscolher(item.id); });
      }
      botao.addEventListener("mouseenter", () => botao.focus({ preventScroll: true }));
    }
  };
  montar(itens, menu, null);

  const visiveis = (): HTMLElement[] => [...menu.querySelectorAll<HTMLElement>(".menu-item")].filter((b) => b.closest("[hidden]") === null);
  menu.addEventListener("keydown", (e) => {
    const lista = visiveis();
    const atual = lista.indexOf(document.activeElement as HTMLElement);
    const foco = atual >= 0 ? lista[atual]! : null;
    const ir = (i: number): void => { if (i >= 0) lista[i]?.focus(); };
    let tratada = true;
    if (e.key === "ArrowDown") ir(mover(lista.length, atual, 1));
    else if (e.key === "ArrowUp") ir(mover(lista.length, atual, -1));
    else if (e.key === "Home") ir(0);
    else if (e.key === "End") ir(lista.length - 1);
    else if (e.key === "ArrowRight") {
      if (foco !== null && filhosDe.has(foco)) { abrirFilhos(foco, true); filhosDe.get(foco)?.querySelector<HTMLElement>(".menu-item")?.focus(); }
    } else if (e.key === "ArrowLeft" || e.key === "Escape") {
      const pai = foco === null ? undefined : paiDe.get(foco) ?? (foco.getAttribute("aria-expanded") === "true" ? foco : undefined);
      if (pai !== undefined) { abrirFilhos(pai, false); pai.focus(); }
      else if (e.key === "Escape") aoFechar();
    } else if (e.key === "Tab") aoFechar();
    else if (e.key.length === 1 && !e.ctrlKey && !e.altKey && !e.metaKey && e.key !== " ") ir(pelaLetra(lista.map((b) => b.querySelector(".menu-rotulo")?.textContent ?? ""), atual, e.key));
    else tratada = false;
    if (tratada) { e.preventDefault(); e.stopPropagation(); }
  });

  return {
    elemento: menu,
    focar() {
      const lista = visiveis();
      (lista.find((b) => b.getAttribute("aria-checked") === "true") ?? lista.find((b) => b.getAttribute("aria-disabled") !== "true") ?? lista[0])?.focus({ preventScroll: true });
    },
  };
}

/** Um menu preso a um botão da tela. Fecha com Esc, clique fora ou escolha, e o foco volta ao botão. Devolve como fechá-lo. */
export function abrirMenuSuspenso(ancora: HTMLElement, o: Omit<OpcoesDoMenu, "aoFechar"> & { readonly aoDesistir?: () => void }): () => void {
  let fechado = false;
  const fechar = (devolverFoco: boolean): void => {
    if (fechado) return;
    fechado = true;
    document.removeEventListener("pointerdown", fora, true);
    ancora.setAttribute("aria-expanded", "false");
    caixa.remove();
    if (devolverFoco && ancora.isConnected) ancora.focus();
  };
  // `aoDesistir`: fechou sem escolher (Esc ou clique fora); quem fecha pela função devolvida já sabe
  const desistir = (devolverFoco: boolean): void => { const aberto = !fechado; fechar(devolverFoco); if (aberto) o.aoDesistir?.(); };
  const menu = desenharMenu({ ...o, aoEscolher: (id) => { fechar(true); o.aoEscolher(id); }, aoFechar: () => desistir(true) });
  const caixa = el("div", "menu-suspenso", undefined, [menu.elemento]);
  const fora = (e: Event): void => { if (!caixa.contains(e.target as Node) && !ancora.contains(e.target as Node)) desistir(false); };
  ancora.after(caixa);
  ancora.setAttribute("aria-expanded", "true");
  document.addEventListener("pointerdown", fora, true);
  menu.focar();
  return () => fechar(false);
}

// O que os dois campos de reagir (a barra da live e a conversa) e o menu têm em comum sobre os emotes (spec 041, 4.1; spec 061). A imagem entra por nó de DOM, nunca por HTML.
// Os endereços são absolutos: no app a página não tem endereço próprio e o <base> que o app põe leva ao servidor dele (ServidorDeRecursos); no navegador é a raiz do site.

import { com, el } from "../dom";
import { acharEmote, emoteDoBotao, urlDoEmote, voltasPara, type EmoteDaPagina } from "./emotes-modelo";
import { codigoDoEmote, inserirEmote, partirEmEmotes, textoParaEnviar } from "./reacoes-modelo";

export const ROTULO_DOS_EMOTES = "Emotes da Mumu";

export function imagemDoEmote(e: EmoteDaPagina): HTMLImageElement {
  const img = com(el("img", "emote"), { src: urlDoEmote(e), "data-emote": e.nome, alt: codigoDoEmote(e.nome), draggable: "false", decoding: "async" });
  if (e.animado && e.quadros !== undefined && e.ms !== undefined) Object.assign(img.dataset, { anim: urlDoEmote(e, true), quadros: String(e.quadros), ms: String(e.ms) });
  return img;
}

/** O texto com as imagens no lugar dos códigos. Quem ainda não tem imagem fica como código e troca quando ela chegar. */
export function escreverComEmotes(no: HTMLElement, texto: string, ids?: Readonly<Record<string, string>> | null): void {
  no.replaceChildren(...partirEmEmotes(texto, ids).map((p) => {
    const e = p.emote === null ? null : acharEmote(p.emote, ids?.[p.emote]);
    if (e === null || !e.pronto) return document.createTextNode(p.texto);
    const img = imagemDoEmote(e);
    img.addEventListener("error", () => img.replaceWith(p.texto), { once: true }); // bloqueado entre um estado e outro: volta o código
    return img;
  }));
}

/** Põe no botão que abre o menu a cara de um emote que exista; chame de novo quando o catálogo mudar. */
export function vestirBotaoDosEmotes(botao: HTMLElement): void {
  const e = emoteDoBotao(), antes = botao.querySelector<HTMLImageElement>("img.emote");
  if (e !== null && antes?.getAttribute("src") === urlDoEmote(e) && (antes.dataset["anim"] !== undefined) === e.animado) return;
  if (antes !== null) pararEmote(antes);
  botao.replaceChildren(e === null ? el("span", "emt-vazio") : imagemDoEmote(e));
}

// a tira (spec 060) entra no lugar da imagem parada: com `object-fit: cover` a altura cabe inteira e a posição escolhe o quadro
const andando = new WeakMap<HTMLImageElement, { parar(): void }>();

/** Mexe o emote por `ms` (ou até `pararEmote`) e volta ao parado. Não faz nada se ele não se mexe ou se o Windows pede menos movimento. */
export function animarEmote(img: HTMLImageElement, ms = Infinity): void {
  const anim = img.dataset["anim"], quadros = Number(img.dataset["quadros"]), doQuadro = Number(img.dataset["ms"]);
  if (anim === undefined || andando.has(img) || matchMedia("(prefers-reduced-motion: reduce)").matches) return;
  const parada = img.src;
  let animacao: Animation | null = null;
  const estado = {
    parar(): void {
      if (andando.get(img) !== estado) return;
      andando.delete(img);
      animacao?.cancel();
      img.classList.remove("andando");
      img.src = parada;
    },
  };
  andando.set(img, estado);
  const carregar = (): Promise<HTMLImageElement> => {
    const tira = new Image();
    tira.src = anim;
    return tira.decode().then(() => tira);
  };
  // a que o app só tem no disco responde 404 na primeira vez e logo em seguida vem
  carregar().catch(() => new Promise<void>((ok) => setTimeout(ok, 300)).then(carregar)).then((tira) => { // só troca com a tira pronta: sem piscar
    if (andando.get(img) !== estado) return;
    if (!img.isConnected) { estado.parar(); return; }
    img.src = tira.src;
    img.classList.add("andando");
    animacao = img.animate([{ objectPosition: "0 0" }, { objectPosition: "100% 0" }],
      { duration: quadros * doQuadro, iterations: ms === Infinity ? Infinity : voltasPara(quadros, doQuadro, ms), easing: `steps(${quadros}, jump-none)` });
    animacao.onfinish = () => estado.parar();
  }).catch(() => estado.parar());
}

export const pararEmote = (img: HTMLImageElement): void => andando.get(img)?.parar();

/** O emote se mexe enquanto o mouse ou o foco do teclado está em `alvo`. `pode` é perguntado na hora. */
export function animarComOMouse(alvo: HTMLElement, img: () => HTMLImageElement | null, pode: () => boolean): void {
  const comecar = (): void => { const i = img(); if (i !== null && pode()) animarEmote(i); };
  const parar = (): void => { const i = img(); if (i !== null) pararEmote(i); };
  alvo.addEventListener("pointerenter", comecar);
  alvo.addEventListener("pointerleave", parar);
  alvo.addEventListener("focus", () => { if (alvo.matches(":focus-visible")) comecar(); });
  alvo.addEventListener("blur", parar);
}

/** O clique num emote: com o campo vazio manda o código na hora, como os emojis; com texto, ele entra onde está o cursor. */
export function escolherEmote(campo: HTMLInputElement, id: string, mandar: (texto: string) => void): void {
  if (textoParaEnviar(campo.value) === "") { mandar(codigoDoEmote(id)); return; }
  const novo = inserirEmote(campo.value, campo.selectionStart ?? campo.value.length, campo.selectionEnd ?? campo.value.length, id);
  if (novo === null) return;
  campo.value = novo.texto;
  campo.setSelectionRange(novo.cursor, novo.cursor);
}

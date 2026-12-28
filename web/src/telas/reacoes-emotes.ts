// O que os dois campos de reagir (a barra da live e a conversa) têm em comum sobre os emotes da Mumu (spec 041, 4.1). A imagem entra por nó de DOM, nunca por HTML.
// `/arte/...`: no app a página não tem endereço próprio e o <base> que o app põe leva ao servidor dele (ServidorDeRecursos); no navegador é a raiz do site.

import { com, el } from "../dom";
import { ANIMADOS, codigoDoEmote, inserirEmote, partirEmEmotes, textoParaEnviar, voltasPara } from "./reacoes-modelo";

export const ROTULO_DOS_EMOTES = "Emotes da Mumu";

export const imagemDoEmote = (id: string): HTMLImageElement =>
  com(el("img", "emote"), { src: `/arte/emote-${id}-pequeno.png`, "data-emote": id, alt: codigoDoEmote(id), draggable: "false", decoding: "async" });

export function escreverComEmotes(no: HTMLElement, texto: string): void {
  no.replaceChildren(...partirEmEmotes(texto).map((p) => (p.emote === null ? document.createTextNode(p.texto) : imagemDoEmote(p.emote))));
}

// a tira (spec 060) entra no lugar da imagem parada: com `object-fit: cover` a altura cabe inteira e a posição escolhe o quadro
const andando = new WeakMap<HTMLImageElement, { parar(): void }>();

/** Mexe o emote por `ms` (ou até `pararEmote`) e volta ao parado. Não faz nada se ele não se mexe ou se o Windows pede menos movimento. */
export function animarEmote(img: HTMLImageElement, ms = Infinity): void {
  const id = img.dataset["emote"] ?? "", animado = ANIMADOS[id];
  if (animado === undefined || andando.has(img) || matchMedia("(prefers-reduced-motion: reduce)").matches) return;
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
  const tira = new Image();
  tira.src = `/arte/emote-${id}-anim-pequeno.png`;
  tira.decode().then(() => { // só troca com a tira pronta: sem piscar
    if (andando.get(img) !== estado) return;
    if (!img.isConnected) { estado.parar(); return; }
    img.src = tira.src;
    img.classList.add("andando");
    animacao = img.animate([{ objectPosition: "0 0" }, { objectPosition: "100% 0" }],
      { duration: animado[0] * animado[1], iterations: ms === Infinity ? Infinity : voltasPara(id, ms), easing: `steps(${animado[0]}, jump-none)` });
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

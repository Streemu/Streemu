// As peças da carta no fichário (plano 048, F7b): a carta da conta (imagem parada + moldura do nível como medalhão + nome e nível discretos) e o verso do que falta. Só DOM e CSS: nenhuma animação contínua.
// A imagem parada vem da `carta-imagem.ts` (as camadas da carta assadas uma vez); enquanto ela não sai, ou se não saiu, a carta mostra o rosto pequeno inteiro sobre o fundo da raridade.
// A moldura de nível não aparece sobre a carta: ela é um ícone no painel da ênfase.

import type { InsigniaDoPerfil, InsigniaQueFalta } from "./contrato";
import { el } from "./dom";
import { nomeDaFalta, requisitoDaFalta } from "./fichario-modelo";
import { icone } from "./icones";
import { dataSegura } from "./perfil-pecas";

/** O rosto pequeno, inteiro, sobre o fundo escuro (a reserva enquanto a carta não saiu e para quem não tem camadas). */
export function rostoDaCarta(arte: string | null): HTMLElement {
  const r = el("span", "fich-rosto");
  const src = dataSegura(arte);
  if (src === null) r.append(icone("insignias"));
  else {
    const img = el("img", "fich-rosto-img");
    img.src = src; img.alt = ""; img.draggable = false;
    r.append(img);
  }
  return r;
}

/** A face da carta: a imagem parada (`url`) por cima do rosto de reserva. `url` nulo = só o rosto. A imagem leva `data-carta` para a tela trocá-la quando a assada chegar, sem redesenhar a grade. */
export function faceDaCarta(i: Pick<InsigniaDoPerfil, "id" | "arte">, url: string | null): HTMLElement {
  const face = el("span", "fich-face", undefined, [rostoDaCarta(i.arte)]);
  const img = el("img", "fich-face-img");
  img.alt = ""; img.draggable = false; img.decoding = "async";
  img.dataset["carta"] = i.id;
  if (url !== null) { img.src = url; face.classList.add("pronta"); }
  face.append(img);
  return face;
}

/** O rótulo discreto da carta: o nome e o nível, numa faixa de baixo. */
export function rotuloDaCarta(i: Pick<InsigniaDoPerfil, "nome" | "nivel">): HTMLElement {
  const n = Math.trunc(i.nivel);
  return el("span", "fich-rotulo", undefined, [el("span", "fich-nome", i.nome), el("span", "fich-nivel", n > 0 ? `Nível ${n}` : "")]);
}

/** O verso da carta que falta (a especial não tem nome: "Especial"): a Mumu só como marca, sem cor de raridade nem arte. */
/** `aberta`: na carta aberta o requisito já está em "Como se obtém"; o verso fica só com a marca para não repeti-lo (nem na tela, nem no leitor de tela). */
export function versoDaCarta(f: InsigniaQueFalta, aberta = false): HTMLElement {
  const requisito = requisitoDaFalta(f);
  const marca = el("span", "fich-verso-marca", undefined, [icone("insignias")]);
  if (requisito !== null) return el("span", "fich-face fich-verso", undefined, aberta ? [marca] : [marca, el("span", "fich-rotulo", undefined, [el("span", "fich-requisito", requisito)])]);
  return el("span", "fich-face fich-verso", undefined, [marca, el("span", "fich-rotulo", undefined, [el("span", "fich-nome", nomeDaFalta(f)), el("span", "fich-nivel", "Ainda não tem")])]);
}

// O `visual` vestido no fichário (spec 057, seção 5): as classes e variáveis do nó (capa, lombada, miolo, forro), a frente da capa (arte pronta ou o medalhão de sempre), a etiqueta do nome e a vida.
// O verso, a lombada e o miolo vêm só das variáveis; sem `visual` nada disso entra e o fichário é o de hoje.

import "./enfeites-capa.css";
import { el } from "./dom";
import { nomeEnfeitado } from "./enfeites-nome";
import { vidaDaCapa } from "./enfeites-particulas";
import { VARIAVEIS_DA_PALETA, variaveisDaPaleta, type Vestido } from "./enfeites-tema";
import { arteDaFrente } from "./fichario-capa";

export const enderecoDaCapa = (arte: string): string => `/enfeites/capa-${arte}.webp`;

/** Veste (ou despe) um nó do fichário: o objeto, a capa que voa e o livro. Idempotente: troca o que havia. */
export function vestirNo(no: HTMLElement, v: Vestido | null): void {
  for (const c of [...no.classList]) if (c === "ev" || /^ev-(capa|m|r)-/.test(c) || c === "ev-conjunto" || c === "ev-arte") no.classList.remove(c);
  for (const k of VARIAVEIS_DA_PALETA) no.style.removeProperty(k);
  no.style.removeProperty("--ev-arte-url");
  if (v === null) return;
  no.classList.add("ev", `ev-capa-${v.tema.id}`, `ev-m-${v.tema.material}`, `ev-r-${v.tema.raridade}`);
  if (v.tema.arte !== null) { no.classList.add("ev-arte"); no.style.setProperty("--ev-arte-url", `url("${enderecoDaCapa(v.tema.arte)}")`); }
  if (v.conjunto) no.classList.add("ev-conjunto");
  if (v.paleta !== null) for (const [k, valor] of variaveisDaPaleta(v.paleta)) no.style.setProperty(k, valor);
}

/** Largura média de uma letra, em corpos, de cada fonte de `enfeites-nome.css` (já com o tamanho que ela usa). */
const LARGURA_DA_LETRA: Readonly<Record<string, number>> = { padrao: 0.58, livro: 0.64, caderno: 0.7, carta: 0.68, gibi: 0.64, terminal: 0.6, cartaz: 0.66, conto: 0.58 };

/** A etiqueta do nome, no material do tema, no lugar que a capa reserva (na biblioteca, dentro do porta-cartão de latão). Texto só por `textContent` (dentro de `nomeEnfeitado`). */
export function etiquetaDoNome(v: Vestido): HTMLElement | null {
  if (v.nome === null) return null;
  const e = v.tema.etiqueta;
  const n = el("span", `ev-etiqueta ev-etq-${e.estilo}`);
  n.style.left = `${e.x}%`; n.style.top = `${e.y}%`; n.style.width = `${e.w}%`;
  n.style.setProperty("--ev-larg", (Math.max(9, [...v.nome].length) * (LARGURA_DA_LETRA[v.fonte] ?? 0.58)).toFixed(2)); // o corpo da letra encolhe com o nome e com a fonte, para ele caber inteiro
  n.append(nomeEnfeitado(v.nome, { fonte: v.fonte }));
  return n;
}

/**
 * A frente da capa: a mesma peça no objeto, na capa que voa e na que gira. `vivo` liga a vida (só o objeto parado; o voo e o giro são peças paradas); sem `visual`, a arte de sempre, igual.
 */
export function frenteDaCapa(v: Vestido | null, opcoes: { readonly vivo?: boolean } = {}): HTMLElement {
  if (v === null) return arteDaFrente();
  const etiqueta = etiquetaDoNome(v);
  if (v.tema.arte === null) {
    const f = arteDaFrente();
    if (etiqueta !== null) f.append(etiqueta);
    return f;
  }
  const arte = enderecoDaCapa(v.tema.arte);
  const img = el("img", "ev-arte-img");
  img.alt = ""; img.draggable = false; img.decoding = "async"; img.src = arte;
  const f = el("div", "fich-arte frente ev-pronta", undefined, [img]);
  const vida = vidaDaCapa(v.tema.id, arte, opcoes.vivo === true);
  if (vida !== null) f.append(vida);
  if (etiqueta !== null) f.append(etiqueta);
  return f;
}

/** Troca a frente de um nó (objeto ou capa) cruzando a antiga com a nova em 200 ms; o nó em si não é refeito. */
export function trocarFrente(antiga: Element | null, nova: HTMLElement, suave: boolean): void {
  if (antiga === null) return;
  if (!suave) { antiga.replaceWith(nova); return; }
  antiga.after(nova);
  const a = nova.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 200, easing: "ease-out" });
  antiga.classList.add("ev-saindo");
  void a.finished.catch(() => undefined).then(() => antiga.remove());
}

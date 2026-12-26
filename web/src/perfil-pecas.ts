// As peças pequenas do Perfil (spec 048, F7): avatar e insígnia com a moldura por cima. A moldura é o quadrado inteiro (72 px no app) e a arte ocupa 28/36 dele, como no WinForms (CatalogoDeInsignias.Lado):
// o anel e os enfeites ficam por fora da arte e nunca a cobrem. Sem moldura a caixa tem o mesmo tamanho, para a arte de todas as linhas ficar na mesma coluna. Nenhum texto do app vira HTML.

import type { InsigniaDoPerfil, PessoaDoPerfil } from "./contrato";
import { el } from "./dom";
import { icone } from "./icones";
import { inicialDe, molduraMostrada } from "./perfil-modelo";

export type Molduras = Readonly<Record<number, string>>;

/** Só aceita o que o app manda: PNG em `data:` (o motor falso também usa SVG em `data:`). Qualquer outra coisa (endereço, texto) vira sem imagem: a página nunca baixa nada. */
export function dataSegura(origem: string | null | undefined): string | null {
  return typeof origem === "string" && /^data:image\/(png|svg\+xml)[;,]/.test(origem) ? origem : null;
}

/** A foto do servidor no navegador (spec 058): só o caminho da própria origem, nunca um endereço de fora. No app o avatar segue vindo em `data:`. */
export function avatarSeguro(origem: string | null | undefined): string | null {
  return typeof origem === "string" && /^\/fotos\/[0-9a-f]{32}\/[gm]$/.test(origem) ? origem : dataSegura(origem);
}

/** Se a imagem não carregar, entra a reserva (a inicial) no lugar: nunca o ícone de imagem quebrada. */
export function comReserva(imagem: HTMLImageElement, reserva: () => HTMLElement): HTMLImageElement {
  imagem.addEventListener("error", () => imagem.replaceWith(reserva()));
  return imagem;
}

/** A foto que não carregou dá lugar à inicial e perde o `src`: o próximo desenho tenta de novo (tirar o atributo não dispara outro `error`). */
export function semImagem(imagem: { hidden: boolean; removeAttribute(nome: string): void }, inicial: { hidden: boolean }): void {
  imagem.hidden = true;
  inicial.hidden = false;
  imagem.removeAttribute("src");
}

function caixa(lado: number, classe: string): HTMLSpanElement {
  const c = el("span", `moldurado ${classe}`);
  c.style.setProperty("--lado", `${lado}px`);
  return c;
}

function porMoldura(c: HTMLElement, nivel: number | null, molduras: Molduras): void {
  const arte = nivel !== null && nivel > 0 ? dataSegura(molduras[nivel]) : null;
  if (arte === null) return;
  const m = el("img", "moldurado-moldura");
  m.src = arte;
  m.alt = "";
  m.setAttribute("aria-hidden", "true");
  m.draggable = false;
  c.append(m);
}

/** O avatar da pessoa (a inicial se não há imagem) com a moldura que ela mostra. `lado` é o quadrado inteiro da moldura. */
export function avatarComMoldura(p: Pick<PessoaDoPerfil, "apelido" | "avatar" | "nivel">, molduras: Molduras, lado: number): HTMLElement {
  const c = caixa(lado, "moldurado-avatar");
  const miolo = el("span", "moldurado-miolo avatar");
  const imagem = avatarSeguro(p.avatar);
  const inicial = (): HTMLElement => el("span", "moldurado-inicial", inicialDe(p.apelido));
  if (imagem !== null) {
    const i = el("img", "moldurado-imagem");
    i.src = imagem;
    i.alt = "";
    i.draggable = false;
    miolo.append(comReserva(i, inicial));
  } else miolo.append(inicial());
  c.append(miolo);
  porMoldura(c, p.nivel, molduras);
  return c;
}

/** A arte da insígnia (um ícone se não há arte) com a moldura que ela mostra agora (a escolhida, ou o próprio nível). */
export function insigniaComMoldura(i: Pick<InsigniaDoPerfil, "arte" | "nivel" | "moldura">, molduras: Molduras, lado: number, nivelFixo?: number): HTMLElement {
  const c = caixa(lado, "moldurado-insignia");
  const miolo = el("span", "moldurado-miolo");
  const arte = dataSegura(i.arte);
  if (arte !== null) {
    const img = el("img", "moldurado-imagem");
    img.src = arte;
    img.alt = "";
    img.draggable = false;
    miolo.append(img);
  } else miolo.append(icone("insignias"));
  c.append(miolo);
  porMoldura(c, nivelFixo ?? molduraMostrada(i), molduras);
  return c;
}

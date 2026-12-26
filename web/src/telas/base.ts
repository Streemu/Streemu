// O andaime visual das telas novas: página com cabeçalho e área rolável, coluna lateral nas telas largas, seções, cartões, grade, estado vazio, esqueleto e erro. O desenho está em base.css.

import "./base.css";
import { com, el } from "../dom";
import { icone as desenhoDoIcone, type NomeDeIcone } from "../icones";
import { ErroDaPonte } from "../ponte";

export interface OpcoesDaPagina {
  readonly titulo: string;
  /** O ícone do retalho ao lado do título: o mesmo que leva à tela na barra lateral. */
  readonly icone: NomeDeIcone;
  readonly apoio?: string;
  /** Botões à direita do título. */
  readonly acoes?: readonly HTMLElement[];
  /** Coluna à direita a partir de 1180 px de largura; abaixo disso vai para o fim da página. */
  readonly comLateral?: boolean;
}

export interface Pagina {
  /** Use como `elemento` da tela. */
  readonly elemento: HTMLElement;
  /** A coluna principal: ponha aqui as seções (`replaceChildren`). */
  readonly corpo: HTMLElement;
  /** Só existe na página com `comLateral`. */
  readonly lateral: HTMLElement | null;
  readonly apoio: HTMLElement;
  /** A área rolável, para o que fica abaixo das colunas (`rodapeComMumu`). */
  readonly area: HTMLElement;
}

/** O retalho com o ícone e, ao lado, o título (e o apoio). As telas sem `criarPagina` (Novidades, Configurações) usam esta peça no cabeçalho delas. */
export function marcaDaTela(icone: NomeDeIcone, titulos: readonly Node[]): HTMLElement {
  const retalho = com(el("span", "pg-retalho", undefined, [desenhoDoIcone(icone)]), { "aria-hidden": "true" });
  return el("div", "pg-marca", undefined, [retalho, el("div", "pg-titulos", undefined, titulos)]);
}

export function criarPagina({ titulo, icone, apoio, acoes = [], comLateral = false }: OpcoesDaPagina): Pagina {
  const textoDeApoio = el("p", "pg-apoio", apoio ?? "");
  textoDeApoio.hidden = apoio === undefined;
  const cabecalho = el("header", "pg-cabecalho", undefined, [el("div", "pg-linha", undefined, [
    marcaDaTela(icone, [el("h1", "pg-titulo", titulo), textoDeApoio]),
    el("div", "pg-acoes", undefined, acoes),
  ])]);
  const corpo = el("div", "pg-principal");
  const lateral = comLateral ? el("aside", "pg-lateral") : null;
  const colunas = el("div", comLateral ? "pg-colunas com-lateral" : "pg-colunas", undefined, lateral === null ? [corpo] : [corpo, lateral]);
  const area = com(el("div", "pg-area", undefined, [colunas]), { tabindex: "0", role: "region", "aria-label": titulo }); // rolável pelo teclado
  return { elemento: el("div", "pg", undefined, [cabecalho, area]), corpo, lateral, apoio: textoDeApoio, area };
}

export function botao(texto: string, aoClicar: () => void, tipo: "neutro" | "primario" | "suave" | "perigo" = "neutro"): HTMLButtonElement {
  const no = com(el("button", tipo === "neutro" ? "botao grande" : `botao grande ${tipo}`, texto), { type: "button" });
  no.addEventListener("click", aoClicar);
  return no;
}

export function secao(titulo: string, filhos: readonly Node[], acoes: readonly HTMLElement[] = []): HTMLElement {
  const topo = el("div", "pg-secao-topo", undefined, [el("h2", "t-secao", titulo), ...acoes]);
  return el("section", "pg-secao", undefined, [topo, ...filhos]);
}

export function cartao(filhos: readonly Node[], classe = ""): HTMLElement {
  return el("div", classe === "" ? "pg-cartao" : `pg-cartao ${classe}`, undefined, filhos);
}

/** Grade que ganha colunas com a largura. `minimo`: a menor largura de cada item, em px. */
export function grade(filhos: readonly Node[], minimo = 260): HTMLElement {
  const no = el("div", "pg-grade", undefined, filhos);
  no.style.setProperty("--pg-minimo", `${minimo}px`);
  return no;
}

export interface EstadoVazio {
  readonly frase: string;
  readonly ilustracao?: Node;
  readonly botao?: { readonly texto: string; aoClicar(): void };
}

export function estadoVazio({ frase, ilustracao, botao: acao }: EstadoVazio): HTMLElement {
  const no = el("div", "pg-vazio");
  if (ilustracao !== undefined) no.append(el("div", "pg-almofada", undefined, [ilustracao]));
  no.append(el("p", "pg-vazio-frase", frase));
  if (acao !== undefined) no.append(botao(acao.texto, () => acao.aoClicar(), "primario"));
  return no;
}

/** A Mumu dorminhoca do app, uma imagem por tema (o CSS de quem usa mostra a certa pela classe). */
export function mumuDorminhoca(classe: string): HTMLElement {
  const imagem = (tema: "so-escuro" | "so-claro", arte: string): HTMLImageElement => com(el("img", tema), { src: arte, alt: "", width: "300", height: "300", decoding: "async" });
  return el("div", classe, undefined, [imagem("so-escuro", "/arte/mumu-inicio.png"), imagem("so-claro", "/arte/mumu-inicio-claro.png")]);
}

/**
 * A Mumu espiando do pé de uma tela curta: ponha no fim de `pagina.area`. Ela só se desenha se sobrarem 200 px e não pega clique. Quem usa garante no máximo uma Mumu por tela e nenhuma com live na tela.
 */
export function rodapeComMumu(): HTMLElement {
  return com(el("div", "pg-rodape-mumu", undefined, [mumuDorminhoca("")]), { "aria-hidden": "true" });
}

/** Blocos parados no lugar do conteúdo enquanto ele chega (sem brilho andando: nada de laço de animação). */
export function esqueleto(cartoes = 3): HTMLElement {
  const blocos = Array.from({ length: cartoes }, () => com(el("div", "pg-esqueleto-bloco"), { "aria-hidden": "true" }));
  return com(el("div", "pg-grade pg-esqueleto", undefined, [el("span", "somente-leitor", "Carregando"), ...blocos]), { "aria-busy": "true" });
}

function fraseDoErro(erro: unknown): string {
  return erro instanceof ErroDaPonte ? erro.frase : "Não consegui falar com o app. Saia e volte para esta tela; se continuar, reabra o Streemu.";
}

/** `telaInteira`: o erro é tudo o que a tela mostra, e então a Mumu vem junto (no palco, num bloco ou peça pequena, não). Quem usa garante no máximo uma Mumu por tela. */
export function erroComTentar(erro: unknown, aoTentar: () => void, { telaInteira = false }: { readonly telaInteira?: boolean } = {}): HTMLElement {
  const no = estadoVazio({ frase: fraseDoErro(erro), botao: { texto: "Tentar de novo", aoClicar: aoTentar }, ...(telaInteira ? { ilustracao: mumuDorminhoca("pg-mumu pg-mumu-menor") } : {}) });
  no.className = "pg-vazio pg-erro";
  return com(no, { role: "alert" });
}

/** A tela inteira não abriu: troca o conteúdo pela frase. */
export function mostrarFalha(raiz: HTMLElement, titulo: string, erro: unknown): void {
  raiz.replaceChildren(com(el("p", "pagina-apoio", `Não deu para abrir ${titulo}. ${fraseDoErro(erro)}`), { role: "alert" }));
}

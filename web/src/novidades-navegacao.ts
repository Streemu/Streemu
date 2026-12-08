import type { VersaoNovidades } from "./contrato";
import { el } from "./dom";

const MESES_CURTOS = ["jan", "fev", "mar", "abr", "mai", "jun", "jul", "ago", "set", "out", "nov", "dez"] as const;

/** "2026-11-25" → "25 nov" (formato do índice do app). */
function dataCurta(iso: string): string {
  return `${Number(iso.slice(8))} ${MESES_CURTOS[Number(iso.slice(5, 7)) - 1] ?? ""}`;
}

export type AoEscolher = (rotulo: string) => void;

function botaoIndice(v: VersaoNovidades, instalada: string, novas: ReadonlySet<string>, escolher: AoEscolher): HTMLElement {
  const nome = v.rotulo === "Não lançado" ? "Agora" : v.rotulo;
  const filhos: Node[] = [el("span", v.rotulo === "Não lançado" ? "indice-numero semibold" : "indice-numero mono", nome)];
  if (v.data) filhos.push(el("span", "indice-data", dataCurta(v.data)));
  if (v.itens.some((i) => novas.has(i.chave))) filhos.push(el("span", "indice-ponto"));
  if (v.rotulo === instalada) filhos.push(el("span", "indice-voce", "você"));
  const botao = el("button", "indice-linha", undefined, filhos);
  botao.type = "button";
  botao.dataset["rotulo"] = v.rotulo;
  botao.addEventListener("click", () => escolher(v.rotulo));
  return botao;
}

export function montarIndice(versoes: readonly VersaoNovidades[], instalada: string, novas: ReadonlySet<string>, escolher: AoEscolher): HTMLElement {
  const linhas = versoes.map((v) => botaoIndice(v, instalada, novas, escolher));
  return el("nav", "indice", undefined, [el("div", "indice-legenda", "VERSÕES"), ...linhas]);
}

export function montarPilulas(versoes: readonly VersaoNovidades[], escolher: AoEscolher): HTMLElement {
  const pilulas = versoes.map((v) => {
    const p = el("button", "pilula", v.rotulo === "Não lançado" ? "Agora" : v.rotulo);
    p.type = "button";
    p.dataset["rotulo"] = v.rotulo;
    p.addEventListener("click", () => escolher(v.rotulo));
    return p;
  });
  // O menu "Mais" ainda não abre nesta prova (T7): só reserva o espaço, como no app.
  const mais = el("button", "pilula mais", "Mais ▾");
  const faixa = el("div", "pilulas", undefined, [...pilulas, mais]);
  new ResizeObserver(() => esconderPilulasQueNaoCabem(faixa)).observe(faixa);
  return faixa;
}

/** Mostra só as pílulas que cabem em uma linha com o "Mais"; as outras ficam escondidas (o app as põe no menu). */
function esconderPilulasQueNaoCabem(faixa: HTMLElement): void {
  const todas = [...faixa.querySelectorAll<HTMLElement>(".pilula:not(.mais)")];
  for (const p of todas) p.hidden = false;
  const primeiraLinha = faixa.getBoundingClientRect().top;
  const mais = faixa.querySelector<HTMLElement>(".mais");
  const cabe = (): boolean => mais !== null && mais.getBoundingClientRect().top - primeiraLinha < 16;
  for (let n = todas.length - 1; n > 0 && !cabe(); n--) todas[n]!.hidden = true;
}

export function marcarEscolhida(raiz: ParentNode, rotulo: string): void {
  for (const b of raiz.querySelectorAll<HTMLElement>("[data-rotulo]")) {
    b.classList.toggle("selecionada", b.dataset["rotulo"] === rotulo);
  }
}

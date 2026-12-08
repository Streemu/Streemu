import type { Motor, RespostaNovidades } from "./contrato";
import { el, idDaVersao } from "./dom";
import { cartaoDaVersao } from "./novidades-leitura";
import { marcarEscolhida, montarIndice, montarPilulas } from "./novidades-navegacao";

const TITULO = "Novidades";
const APOIO = "O que mudou em cada versão do Streemu. Tudo aqui já está no seu app.";

function cartaoSuaVersao(instalada: string): HTMLElement {
  const botao = el("button", "botao", "Procurar atualização");
  botao.type = "button";
  return el("aside", "cartao-sua-versao", undefined, [
    el("div", "legenda", "SUA VERSÃO"),
    el("div", "sua-versao-rotulo mono", instalada),
    botao,
  ]);
}

function faixaVersao(instalada: string): HTMLElement {
  const botao = el("button", "botao", "Procurar atualização");
  botao.type = "button";
  return el("div", "faixa", undefined, [el("span", "faixa-texto", `Versão ${instalada}`), botao]);
}

function chavesNovas(r: RespostaNovidades): Set<string> {
  const vistas = new Set(r.vistas ?? []);
  // vistas === null é a primeira abertura: o motor ainda não registrou nada, então nada é "novo".
  if (r.vistas === null) return new Set();
  return new Set(r.versoes.flatMap((v) => v.itens.map((i) => i.chave)).filter((c) => !vistas.has(c)));
}

/** O app destaca com borda o primeiro cartão que for "Não lançado" ou a versão instalada (NovidadesLeitura.cs:233). */
function rotuloDoCartaoAtual(r: RespostaNovidades): string | undefined {
  return r.versoes.find((v) => v.rotulo === "Não lançado" || v.rotulo === r.versaoInstalada)?.rotulo;
}

function escolherVersao(raiz: HTMLElement, rotulo: string): void {
  marcarEscolhida(raiz, rotulo);
  document.getElementById(idDaVersao(rotulo))?.scrollIntoView({ block: "start" });
}

function montarCorpo(r: RespostaNovidades, raiz: HTMLElement): HTMLElement {
  const novas = chavesNovas(r);
  const ctx = { versaoInstalada: r.versaoInstalada, novas, rotuloAtual: rotuloDoCartaoAtual(r) };
  const escolher = (rotulo: string): void => escolherVersao(raiz, rotulo);
  const leitura = el("main", "leitura", undefined, r.versoes.map((v) => cartaoDaVersao(v, ctx)));
  leitura.tabIndex = 0;
  const lateral = el("div", "lateral", undefined, [cartaoSuaVersao(r.versaoInstalada)]);
  return el("div", "area", undefined, [
    montarPilulas(r.versoes, escolher),
    montarIndice(r.versoes, r.versaoInstalada, novas, escolher),
    el("div", "coluna-leitura", undefined, [faixaVersao(r.versaoInstalada), leitura]),
    lateral,
  ]);
}

export async function montarNovidades(raiz: HTMLElement, motor: Motor): Promise<void> {
  const resposta = await motor.novidadesObter();
  const cabecalho = el("header", "pagina-cabecalho", undefined, [
    el("h1", "pagina-titulo", TITULO),
    el("p", "pagina-apoio", APOIO),
  ]);
  raiz.replaceChildren(cabecalho, montarCorpo(resposta, raiz));
  marcarEscolhida(raiz, resposta.versoes[0]?.rotulo ?? "");
  const todas = resposta.versoes.flatMap((v) => v.itens.map((i) => i.chave));
  await motor.novidadesVistas(todas);
}

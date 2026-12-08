import type { ItemNovidade, VersaoNovidades } from "./contrato";
import { dataPorExtenso, el, idDaVersao } from "./dom";

export interface ContextoLeitura {
  readonly versaoInstalada: string;
  readonly novas: ReadonlySet<string>;
  readonly rotuloAtual: string | undefined;
}

function chip(texto: string, variante: string): HTMLElement {
  return el("span", `chip chip-${variante}`, texto);
}

function chipsDaVersao(v: VersaoNovidades, ctx: ContextoLeitura): HTMLElement[] {
  const chips: HTMLElement[] = [];
  const novas = v.itens.filter((i) => ctx.novas.has(i.chave)).length;
  if (v.rotulo === ctx.versaoInstalada) chips.push(chip("Sua versão", "ok"));
  if (v.rotulo === "Não lançado") chips.push(chip("Nesta versão do app", "suave"));
  if (v.obrigatoria) chips.push(chip("Atualização obrigatória", "aviso"));
  if (novas > 0) chips.push(chip(novas === 1 ? "1 novidade" : `${novas} novidades`, "novo"));
  return chips;
}

function cabecalho(v: VersaoNovidades, ctx: ContextoLeitura): HTMLElement {
  const mono = v.rotulo !== "Não lançado";
  // O app mostra "Chegou nas últimas atualizações" no cartão da seção ainda sem número.
  const titulo = el("h2", mono ? "versao-titulo mono" : "versao-titulo", mono ? v.rotulo : "Chegou nas últimas atualizações");
  const filhos: Node[] = [titulo];
  if (v.data) filhos.push(el("div", "versao-data", dataPorExtenso(v.data)));
  const chips = chipsDaVersao(v, ctx);
  if (chips.length > 0) filhos.push(el("div", "chips", undefined, chips));
  if (v.resumo) filhos.push(el("p", "versao-resumo", v.resumo));
  return el("header", "versao-cabecalho", undefined, filhos);
}

function itemDe(i: ItemNovidade, nova: boolean): HTMLElement {
  const filhos: Node[] = [el("div", "item-titulo", i.titulo)];
  if (i.detalhe) filhos.push(el("div", "item-detalhe", i.detalhe.charAt(0).toUpperCase() + i.detalhe.slice(1)));
  if (nova) filhos.unshift(el("span", "ponto-novo"));
  return el("div", nova ? "item nova" : "item", undefined, filhos);
}

function grupos(v: VersaoNovidades, ctx: ContextoLeitura): HTMLElement[] {
  const nomes = [...new Set(v.itens.map((i) => i.grupo))];
  return nomes.map((nome) =>
    el("section", "grupo", undefined, [
      el("h3", "grupo-rotulo", nome.toLocaleUpperCase("pt-BR")),
      ...v.itens.filter((i) => i.grupo === nome).map((i) => itemDe(i, ctx.novas.has(i.chave))),
    ]),
  );
}

export function cartaoDaVersao(v: VersaoNovidades, ctx: ContextoLeitura): HTMLElement {
  const cartao = el("article", v.rotulo === ctx.rotuloAtual ? "cartao-versao atual" : "cartao-versao", undefined, [
    cabecalho(v, ctx),
    ...grupos(v, ctx),
  ]);
  cartao.id = idDaVersao(v.rotulo);
  return cartao;
}

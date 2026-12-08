import type { Motor } from "./contrato";
import { com, el } from "./dom";
import { icone, type NomeDeIcone } from "./icones";
import { secaoBotoes, secaoCampos, secaoCartoes, secaoCores, secaoIcones, secaoPessoas, secaoPilulasEChips, secaoTema, secaoTipografia, setasNoGrupo } from "./vitrine-secoes";

// Vitrine do sistema de design (spec 048, F4): a moldura (topo, navegação, conteúdo) com todos os componentes dentro, para fotografar nos dois temas e em
// largura de celular. Abas e rótulos seguem o Android (MainActivity.Navegacao.cs:113-118); o arranjo (barra lateral, trilho, abas embaixo) é só CSS (moldura.css).

const ABAS: readonly (readonly [id: string, rotulo: string, icone: NomeDeIcone])[] = [
  ["inicio", "Início", "inicio"], ["grupos", "Grupos", "grupos"], ["cinema", "Cinema", "cinema"], ["arquivos", "Arquivos", "pasta"], ["mais", "Mais", "mais"],
];

function navegacao(conteudo: HTMLElement): { nav: HTMLElement; escolher: (id: string) => void } {
  const nav = com(el("nav", "moldura-nav"), { "aria-label": "Principal" });
  const itens = ABAS.map(([id, rotulo, nomeIcone]) => {
    const item = com(el("button", "nav-item", undefined, [el("span", "nav-pilula", undefined, [icone(nomeIcone)]), el("span", "nav-rotulo", rotulo)]), { type: "button", "data-aba": id });
    item.addEventListener("click", () => {
      // tocar na aba atual sobe ao topo (Android, MainActivity.Navegacao.cs); outra aba só passa a ser a atual
      if (item.getAttribute("aria-current") === "page") conteudo.scrollTo({ top: 0 });
      else escolher(id);
    });
    return item;
  });
  function escolher(id: string): void {
    for (const i of itens) { if (i.dataset["aba"] === id) i.setAttribute("aria-current", "page"); else i.removeAttribute("aria-current"); }
  }
  escolher("inicio");
  nav.append(...itens);
  setasNoGrupo(nav, ".nav-item");
  return { nav, escolher };
}

function ponteiroEmJs(): string {
  const toque = matchMedia("(pointer: coarse)").matches ? "coarse" : "fine";
  const pairar = matchMedia("(hover: none)").matches ? "none" : "hover";
  return `matchMedia: pointer ${toque}, hover ${pairar}`;
}

function cabecalho(): HTMLElement {
  const diag = el("p", "t-apoio", undefined, [
    document.createTextNode("Faixa "),
    el("strong", "diag-faixa"), el("span", "diag-altura"), el("span", "diag-ponteiro"), el("span", "diag-arranjo"),
  ]);
  const js = com(el("p", "t-apoio", ponteiroEmJs()), { "data-diag": "ponteiro-js" });
  return el("header", "", undefined, [
    el("h1", "t-titulo", "Vitrine do Streemu"),
    el("p", "t-apoio", "Todos os componentes do sistema de design, nos dois temas. Nada aqui entra no app ainda."),
    diag, js,
  ]);
}

export function montarVitrine(raiz: HTMLElement, motor: Motor): void {
  const conteudo = com(el("main", "moldura-conteudo"), { id: "principal", tabindex: "-1" });
  const { nav, escolher } = navegacao(conteudo);
  const avatar = com(el("button", "avatar-botao", undefined, [el("span", "avatar", "V")]), { type: "button", "aria-label": "Mais: perfil e configurações" });
  avatar.addEventListener("click", () => escolher("mais"));
  const topo = com(el("div", "moldura-topo", undefined, [el("span", "marca", "Streemu"), el("div", "moldura-topo-fim", undefined, [avatar])]), { role: "banner" });
  const pular = com(el("a", "pular", "Pular para o conteúdo"), { href: "#principal" });
  pular.addEventListener("click", (e) => { e.preventDefault(); conteudo.focus(); });
  conteudo.append(
    cabecalho(), secaoTema(motor), secaoCores(), secaoTipografia(), secaoBotoes(), secaoCampos(),
    secaoPilulasEChips(), secaoCartoes(), secaoPessoas(), secaoIcones(),
  );
  raiz.replaceChildren(el("div", "moldura", undefined, [pular, topo, nav, conteudo]));
  document.title = "Vitrine do Streemu";
  // ?ancora=pessoas rola até a seção (só para as fotos de uma tela de cada seção)
  const ancora = new URLSearchParams(location.search).get("ancora");
  if (ancora) requestAnimationFrame(() => document.getElementById(`t-${ancora}`)?.scrollIntoView({ block: "start" }));
}

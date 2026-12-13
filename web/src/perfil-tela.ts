// A categoria Perfil das Configurações (spec 048, F7; spec 042/043/044): o cartão grande da própria pessoa, a lista de amigos da sala e o fichário grande. Clicar em mim ou num amigo abre o cartão flutuante
// (cartao-perfil.ts) ao lado do que foi clicado. A página só mostra e pede: o app grava (`conta.visual.escolher`) e avisa de volta (`perfil.mudou`). Nenhum texto do app vira HTML (`el` usa `textContent`).

import { abrirCartaoDePerfil, type CartaoAberto } from "./cartao-perfil";
import type { InsigniaDoPerfil, MotorDePerfil, PessoaDoPerfil, RespostaFichario } from "./contrato";
import { com, el } from "./dom";
import { icone } from "./icones";
import { criarDetalheDaInsignia } from "./perfil-detalhe";
import { criarArmazemDoPerfil, frase, type ArmazemDoPerfil } from "./perfil-estado";
import { amigosEmOrdem, cliqueNoCartao, contagemDeInsignias, frasePorcentoDoNivel, insigniaEmUso, legendaDasFaixas, nivelDaConta, nivelPorExtenso, rotuloDoNivel } from "./perfil-modelo";
import { avatarComMoldura, insigniaComMoldura } from "./perfil-pecas";

export interface TelaDePerfil {
  /** O que o painel das Configurações mostra na categoria. */
  readonly elemento: HTMLElement;
  /** A categoria ficou à vista: lê na primeira vez (as seguintes se atualizam pelos avisos do app). */
  mostrar(): void;
  /** Lê tudo de novo (voltou às Configurações). */
  recarregar(): Promise<void>;
  /** Fecha o cartão aberto (saiu da categoria). */
  fecharCartao(): void;
  /** O armazém (para as provas). */
  readonly armazem: ArmazemDoPerfil;
}

type Vista = { readonly tipo: "perfil" } | { readonly tipo: "fichario"; readonly id: string; readonly pessoa: PessoaDoPerfil };

function nomeNaCor(p: Pick<PessoaDoPerfil, "apelido" | "cor">, classe: string): HTMLElement {
  const n = el("span", `nome ${classe}`, p.apelido);
  if (p.cor !== null) n.dataset["cor"] = p.cor;
  return n;
}

export function criarTelaDePerfil(motor: MotorDePerfil): TelaDePerfil {
  const armazem = criarArmazemDoPerfil(motor);
  const raiz = el("div", "perfil-tela");
  let vista: Vista = { tipo: "perfil" };
  let cartao: CartaoAberto | null = null;
  let ficha: RespostaFichario | null = null;
  let erroDaFicha = "";
  let selecionadaNoFichario: string | null = null;
  let pediuAFicha = "";
  let leu = false;

  /** O desenho recria os botões: o cartão aberto passa à âncora nova (a mesma pessoa), senão posicionaria por um retângulo zerado. */
  function religarAncora(): void {
    if (cartao === null) return;
    if (vista.tipo !== "perfil") { fecharCartao(); return; }
    const nova = raiz.querySelector<HTMLElement>(`[data-abre-cartao="${CSS.escape(cartao.pessoaId)}"]`);
    if (nova !== null) cartao.trocarAncora(nova);
  }

  function fecharCartao(): void { cartao?.fechar(); cartao = null; }

  /** Cada âncora (o cartão grande, cada amigo) abre o cartão dela; clicar de novo na mesma âncora fecha. */
  function abrirParaAncora(ancora: HTMLElement, id: string): void {
    if (cliqueNoCartao(cartao?.pessoaId ?? null, id) === "fechar") { fecharCartao(); return; } // o elemento muda a cada desenho; quem vale é a pessoa
    fecharCartao();
    cartao = abrirCartaoDePerfil({ armazem, ancora, pessoaId: id, aoVerFichario: (p) => { cartao = null; abrirFichario(p); }, aoFechar: () => { cartao = null; } });
  }

  function abrirFichario(pessoa: PessoaDoPerfil): void {
    vista = { tipo: "fichario", id: pessoa.id, pessoa };
    ficha = null; erroDaFicha = ""; selecionadaNoFichario = null; pediuAFicha = "";
    desenhar();
  }

  function voltar(): void { vista = { tipo: "perfil" }; desenhar(); }

  // ---------------------------------------------------------------- o perfil e a lista

  function cartaoGrande(): HTMLElement {
    const proprio = armazem.estado().proprio;
    const molduras = armazem.estado().molduras;
    if (proprio === null) return el("section", "perfil-eu", undefined, [el("p", "t-apoio", armazem.estado().erro !== "" ? "" : "Lendo o seu perfil...")]);
    const eu = proprio.eu;
    const insignia = insigniaEmUso(proprio.insignias, eu.insignia);
    const nivel = nivelDaConta(eu.nivelConta);
    const botao = com(el("button", "perfil-eu-botao", undefined, [avatarComMoldura(eu, molduras, 96)]), { type: "button", "aria-label": `Abrir o seu cartão, ${eu.apelido}`, "aria-haspopup": "dialog", "data-abre-cartao": eu.id || "eu", "data-foco": "eu" });
    botao.addEventListener("click", () => abrirParaAncora(botao, eu.id || "eu"));
    const linhas: Node[] = [
      nomeNaCor(eu, "perfil-eu-nome"),
      ...(nivel !== null ? [el("span", "cartao-nivel", nivel)] : []),
      el("span", "t-apoio", insignia ? `${insignia.nome} · ${rotuloDoNivel(insignia.nivel)}` : "Sem insígnia em uso"),
      el("span", "t-apoio", contagemDeInsignias(proprio.total)),
    ];
    const pct = Math.round(Math.max(0, Math.min(1, proprio.fracaoConta)) * 100);
    const barra = com(el("div", "cartao-xp-barra", undefined, [el("span", "cartao-xp-cheio")]), { role: "progressbar", "aria-label": "Progresso do nível da conta", "aria-valuemin": "0", "aria-valuemax": "100", "aria-valuenow": String(pct) });
    (barra.firstElementChild as HTMLElement).style.width = `${pct}%`;
    const acoes = el("div", "perfil-eu-acoes");
    const ver = com(el("button", "botao", "Ver meu fichário"), { type: "button", "data-foco": "meu-fichario" });
    ver.addEventListener("click", () => { fecharCartao(); abrirFichario(eu); });
    acoes.append(ver);
    return el("section", "perfil-eu", undefined, [
      botao,
      el("div", "perfil-eu-texto", undefined, [...linhas, barra, el("span", "t-apoio", frasePorcentoDoNivel(proprio.fracaoConta, eu.nivelConta)), acoes]),
    ]);
  }

  function linhaDeAmigo(p: PessoaDoPerfil): HTMLElement {
    const molduras = armazem.estado().molduras;
    const nivel = nivelDaConta(p.nivelConta);
    const b = com(el("button", "perfil-amigo"), { type: "button", "aria-haspopup": "dialog", "data-abre-cartao": p.id, "data-foco": `amigo-${p.id}`, "aria-label": `${p.apelido}, ${p.online ? "online" : "offline"}${nivel !== null ? `, ${nivel}` : ""}. Abrir o cartão.` });
    b.classList.toggle("offline", !p.online);
    b.append(
      avatarComMoldura(p, molduras, 48),
      el("span", "perfil-amigo-texto", undefined, [nomeNaCor(p, "perfil-amigo-nome"), el("span", "t-apoio", p.online ? "online" : "offline")]),
      el("span", "perfil-amigo-nivel", nivel ?? ""),
    );
    b.addEventListener("click", () => abrirParaAncora(b, p.id));
    return b;
  }

  function listaDeAmigos(): HTMLElement {
    const amigos = amigosEmOrdem(armazem.estado().membros);
    const filhos: Node[] = [el("h3", "t-secao", "Amigos")];
    if (amigos.length === 0) filhos.push(el("p", "t-apoio", leu ? "Ninguém do grupo por aqui ainda. Quem entrar na sala aparece nesta lista." : "Lendo o grupo..."));
    else {
      const ul = com(el("ul", "perfil-amigos"), { "aria-label": "Amigos do grupo" });
      for (const p of amigos) ul.append(el("li", "perfil-amigos-item", undefined, [linhaDeAmigo(p)]));
      filhos.push(ul);
    }
    return el("section", "perfil-lista", undefined, filhos);
  }

  // ---------------------------------------------------------------- o fichário grande

  async function lerFicha(id: string): Promise<void> {
    pediuAFicha = id;
    try { const lida = await armazem.fichario(id); if (vista.tipo === "fichario" && vista.id === id) { ficha = lida; erroDaFicha = ""; } }
    catch (e) { if (vista.tipo === "fichario" && vista.id === id) { ficha = null; erroDaFicha = frase(e); } }
    if (vista.tipo === "fichario" && vista.id === id) desenhar();
  }

  function fichario(v: Extract<Vista, { tipo: "fichario" }>): HTMLElement {
    const molduras = armazem.estado().molduras;
    const proprio = armazem.estado().proprio;
    const eu = v.pessoa.eu === true;
    const lista: readonly InsigniaDoPerfil[] = eu ? proprio?.insignias ?? [] : ficha?.insignias ?? [];
    const emUsoId = eu ? proprio?.eu.insignia ?? null : ficha?.emUso ?? v.pessoa.insignia;
    if (pediuAFicha !== v.id && !eu) void lerFicha(v.id);

    const voltarBotao = com(el("button", "botao", undefined, [icone("voltar"), el("span", "", "Voltar ao perfil")]), { type: "button", "data-foco": "voltar" });
    voltarBotao.classList.add("com-icone");
    voltarBotao.addEventListener("click", voltar);
    const filhos: Node[] = [
      el("div", "fichario-topo", undefined, [
        voltarBotao,
        el("h3", "t-secao fichario-titulo", eu ? "Meu fichário" : `Fichário de ${v.pessoa.apelido}`),
        el("span", "t-apoio", eu || ficha !== null ? contagemDeInsignias(eu ? (proprio?.total ?? lista.length) : lista.length) : ""),
      ]),
      el("p", "t-apoio", `Cada insígnia mostra o nível da moldura dela. ${legendaDasFaixas()}.`),
    ];
    if (!eu && (ficha === null || ficha.carregando) && erroDaFicha === "") filhos.push(el("p", "t-apoio", "Abrindo o fichário..."));
    else if (!eu && (erroDaFicha !== "" || ficha?.erro !== undefined)) filhos.push(com(el("p", "erro-texto", erroDaFicha || ficha?.erro || ""), { role: "alert" }));
    else if (lista.length === 0) filhos.push(el("p", "t-apoio", eu ? "Quando a conta receber a primeira insígnia ela aparece aqui." : "Ainda sem insígnias."));
    else {
      const grade = com(el("ul", "fichario-grade"), { "aria-label": "Insígnias" });
      for (const i of lista) {
        const emUso = i.id === emUsoId;
        const conteudo: Node[] = [insigniaComMoldura(i, molduras, 96), el("span", "fichario-nome", i.nome), el("span", "t-apoio", nivelPorExtenso(i.nivel))];
        if (emUso) conteudo.push(el("span", "chip chip-suave", "Em uso"));
        const li = el("li", "fichario-item");
        if (eu) {
          const b = com(el("button", "fichario-carta", undefined, conteudo), { type: "button", "aria-pressed": String(selecionadaNoFichario === i.id), "aria-label": `${i.nome}, ${nivelPorExtenso(i.nivel)}${emUso ? ", em uso" : ""}. Escolher a moldura.`, "data-foco": `carta-${i.id}` });
          b.classList.toggle("selecionada", selecionadaNoFichario === i.id);
          b.addEventListener("click", () => { selecionadaNoFichario = selecionadaNoFichario === i.id ? null : i.id; desenhar(); });
          li.append(b);
        } else li.append(com(el("div", "fichario-carta so-ver", undefined, conteudo), { role: "img", "aria-label": `${i.nome}, ${nivelPorExtenso(i.nivel)}${emUso ? ", em uso" : ""}` }));
        grade.append(li);
      }
      filhos.push(grade);
      const aberta = eu ? lista.find((i) => i.id === selecionadaNoFichario) : undefined;
      if (aberta !== undefined) filhos.push(criarDetalheDaInsignia(aberta, aberta.id === emUsoId, molduras, { escolher: (e) => armazem.escolher(e) }));
      if (eu && proprio?.nota !== undefined) filhos.push(com(el("p", proprio.notaDeErro === true ? "erro-texto" : "t-apoio", proprio.nota), { role: proprio.notaDeErro === true ? "alert" : "status" }));
      if (eu && armazem.estado().erro !== "") filhos.push(com(el("p", "erro-texto", armazem.estado().erro), { role: "alert" }));
    }
    return el("section", "fichario", undefined, filhos);
  }

  // ---------------------------------------------------------------- tela

  function desenhar(): void {
    const foco = (document.activeElement as HTMLElement | null)?.dataset["foco"];
    const dentro = raiz.contains(document.activeElement);
    const estado = armazem.estado();
    if (vista.tipo === "fichario") raiz.replaceChildren(fichario(vista));
    else {
      const filhos: Node[] = [cartaoGrande(), listaDeAmigos()];
      if (estado.erro !== "") filhos.unshift(com(el("p", "erro-texto", estado.erro), { role: "alert" }));
      raiz.replaceChildren(...filhos);
    }
    if (dentro && foco !== undefined) raiz.querySelector<HTMLElement>(`[data-foco="${CSS.escape(foco)}"]`)?.focus();
    religarAncora();
  }

  armazem.aoMudar(() => desenhar());
  armazem.aoFichario((id) => { if (vista.tipo === "fichario" && vista.id === id) void lerFicha(id); });
  desenhar();

  async function recarregar(): Promise<void> {
    await armazem.recarregar();
    leu = true;
    desenhar();
  }

  return {
    elemento: raiz,
    mostrar() { if (!armazem.estado().leu) void recarregar(); },
    recarregar,
    fecharCartao,
    armazem,
  };
}

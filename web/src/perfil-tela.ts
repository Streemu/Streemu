// A categoria Perfil das Configurações (spec 048, F7; spec 042/043/044): o cartão grande da própria pessoa, a lista de amigos da sala e o fichário grande. Clicar em mim ou num amigo abre o cartão flutuante
// (cartao-perfil.ts) ao lado do que foi clicado. A página só mostra e pede: o app grava (`conta.visual.escolher`) e avisa de volta (`perfil.mudou`). Nenhum texto do app vira HTML (`el` usa `textContent`).
// Antes do cartão vêm nome e avatar, e depois da lista o Discord e a conta (perfil-conta.ts, módulo `minhaconta`).

import type { AbaDoAtelie } from "./atelie-modelo";
import { abrirCartaoDePerfil, nomeNaCor, vestirLinha, type CartaoAberto } from "./cartao-perfil";
import type { MotorDePerfil, PessoaDoPerfil } from "./contrato";
import { com, el } from "./dom";
import { criarTelaDoFichario, type TelaDoFichario } from "./fichario-tela";
import type { Modulo } from "./modulo";
import { cartaoDeNivel } from "./nivel-xp";
import { criarContaDoPerfil } from "./perfil-conta";
import type { EstadoDaMinhaConta } from "./perfil-conta-modelo";
import { criarArmazemDoPerfil, type ArmazemDoPerfil } from "./perfil-estado";
import { amigosEmOrdem, cliqueNoCartao, contagemDeInsignias, frasePorcentoDoNivel, insigniaEmUso, nivelDaConta, rotuloDoNivel, temNivelDaConta } from "./perfil-modelo";
import { avatarComMoldura } from "./perfil-pecas";

export interface TelaDePerfil {
  /** O que o painel das Configurações mostra na categoria. */
  readonly elemento: HTMLElement;
  /** A categoria ficou à vista: lê na primeira vez (as seguintes se atualizam pelos avisos do app). */
  mostrar(): void;
  /** Lê tudo de novo (voltou às Configurações). */
  recarregar(): Promise<void>;
  /** Fecha o cartão aberto (saiu da categoria). */
  fecharCartao(): void;
  /** Solta os ouvintes do armazém (a tela saiu de vez; o armazém pode ser de outro). */
  desmontar(): void;
  /** O armazém (para as provas). */
  readonly armazem: ArmazemDoPerfil;
}

type Vista = { readonly tipo: "perfil" } | { readonly tipo: "fichario"; readonly tela: TelaDoFichario };

/** O armazém que já existe (uma fonte só da lista, a da barra lateral da casca). O fichário grande é a tela própria (`fichario-tela.ts`), embutida aqui quando se abre pelas Configurações. */
export interface OpcoesDaTelaDePerfil {
  readonly armazem?: ArmazemDoPerfil;
  /** Nome, avatar e conta; sem ele a categoria mostra só o cartão e os amigos. */
  readonly conta?: Modulo<EstadoDaMinhaConta>;
}

export function criarTelaDePerfil(motor: MotorDePerfil, opcoes: OpcoesDaTelaDePerfil = {}): TelaDePerfil {
  const armazem = opcoes.armazem ?? criarArmazemDoPerfil(motor);
  const raiz = el("div", "perfil-tela");
  // o que se redesenha fica no miolo: nome e conta são montados uma vez, senão um aviso tiraria o foco do campo
  const miolo = el("div", "perfil-miolo");
  const conta = opcoes.conta === undefined ? null : criarContaDoPerfil(opcoes.conta);
  const partes: readonly HTMLElement[] = conta === null ? [miolo] : [conta.topo, miolo, conta.rodape];
  raiz.append(...partes);
  let vista: Vista = { tipo: "perfil" };
  let cartao: CartaoAberto | null = null;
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
    cartao = abrirCartaoDePerfil({ armazem, ancora, pessoaId: id, aoVerFichario: (p, atelie) => { cartao = null; abrirFichario(p, atelie); }, aoFechar: () => { cartao = null; } });
  }

  function soltarFichario(): void { if (vista.tipo === "fichario") vista.tela.desmontar(); }

  /** O fichário grande dentro da categoria: a mesma tela do app, com "Voltar" para o perfil. Ela se desenha e se atualiza sozinha. */
  function abrirFichario(pessoa: PessoaDoPerfil, atelie?: AbaDoAtelie): void {
    soltarFichario();
    const tela = criarTelaDoFichario(motor, { armazem, aoVoltar: voltar });
    vista = { tipo: "fichario", tela };
    raiz.replaceChildren(tela.elemento);
    void tela.abrir(pessoa.eu ? null : pessoa.id, atelie);
    if (atelie === undefined) tela.elemento.querySelector<HTMLElement>('[data-foco="voltar"]')?.focus();
  }

  function voltar(): void {
    soltarFichario();
    vista = { tipo: "perfil" };
    raiz.replaceChildren(...partes);
    desenhar();
  }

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
    const xp = proprio.xp ?? null; // com o XP em números o cartão "Seu nível" já mostra o nível grande: sem o selo "Nível N" repetido nem a frase de porcentagem
    const linhas: Node[] = [
      nomeNaCor(eu, "perfil-eu-nome", "grande"),
      ...(nivel !== null && xp === null ? [el("span", "cartao-nivel", nivel)] : []),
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
    const secao = el("section", "perfil-eu", undefined, [
      botao,
      el("div", "perfil-eu-texto", undefined, [...linhas, ...(xp !== null ? [cartaoDeNivel(xp, "perfil")] : temNivelDaConta(eu.nivelConta, xp) ? [barra, el("span", "t-apoio", frasePorcentoDoNivel(proprio.fracaoConta, eu.nivelConta))] : []), acoes]),
    ]);
    vestirLinha(secao, eu, true);
    return secao;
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
    vestirLinha(b, p);
    const placa = b.querySelector<HTMLElement>(".nm-placa");
    if (placa !== null) b.style.setProperty("--pl-base", "transparent"); // o véu atrás do nome é na cor da barra: aqui a linha é larga e a cena fica longe do nome
    if (placa !== null) placa.style.right = "88px"; // a cena da placa fica antes do "Nível N", sem disputar com ele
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

  // ---------------------------------------------------------------- tela

  function desenhar(): void {
    if (vista.tipo === "fichario") return; // o fichário se desenha e se atualiza sozinho (fichario-tela.ts)
    const foco = (document.activeElement as HTMLElement | null)?.dataset["foco"];
    const dentro = raiz.contains(document.activeElement);
    const estado = armazem.estado();
    const filhos: Node[] = [cartaoGrande(), listaDeAmigos()];
    if (estado.erro !== "") filhos.unshift(com(el("p", "erro-texto", estado.erro), { role: "alert" }));
    miolo.replaceChildren(...filhos);
    conta?.definirCor(estado.proprio?.eu.cor ?? null);
    if (dentro && foco !== undefined) miolo.querySelector<HTMLElement>(`[data-foco="${CSS.escape(foco)}"]`)?.focus();
    religarAncora();
  }

  const soltarMudar = armazem.aoMudar(() => desenhar());
  desenhar();

  async function recarregar(): Promise<void> {
    await armazem.recarregar();
    leu = true;
    desenhar();
  }

  return {
    elemento: raiz,
    mostrar() { conta?.mostrar(); if (!armazem.estado().leu) void recarregar(); },
    recarregar() { conta?.mostrar(); return recarregar(); },
    fecharCartao,
    desmontar() { fecharCartao(); soltarMudar(); soltarFichario(); conta?.desmontar(); },
       armazem,
  };
}

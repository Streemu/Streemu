// O cartão flutuante do perfil (spec 048, F7), como o do Discord: abre ancorado no avatar ou na linha clicada, mostra a pessoa (avatar com moldura, nome na cor, insígnia em uso, "Nível N"), a barra de XP
// SÓ na própria pessoa e o "Destaque": até 3 insígnias (as que a pessoa escolheu no fichário; sem escolha, as 3 de maior nível) com a moldura valendo. No cartão da própria pessoa clicar numa insígnia a passa a usar e clicar
// na foto abre a escolha da moldura dela (a da insígnia em uso: só as já liberadas, "Sem moldura" e "Acompanhar o nível"); no do amigo só se vê. O resto das insígnias mora no fichário ("Ver fichário").
// Acessível: role=dialog com nome, o foco entra nele e volta ao que abriu, Tab não sai dele, Esc e o clique fora fecham. A página decide o lugar (ao lado da âncora, sempre dentro da janela).

import type { InsigniaDoPerfil, PessoaDoPerfil, RespostaFichario } from "./contrato";
import { com, el } from "./dom";
import { barraCompactaDoNivel } from "./nivel-xp";
import { cartaoEscolhe, cliqueFechaOCartao, contagemDeInsignias, frasePorcentoDoNivel, insigniaEmUso, insigniasEmDestaque, lugarDoCartao, nivelDaConta, opcaoAtual, rotuloDoNivel, temNivelDaConta } from "./perfil-modelo";
import { ligarSetasDoGrupo } from "./perfil-detalhe";
import { molduraLiberadas } from "./fichario-modelo";
import { icone } from "./icones";
import { avatarComMoldura, insigniaComMoldura } from "./perfil-pecas";
import { frase, type ArmazemDoPerfil } from "./perfil-estado";
import type { AbaDoAtelie } from "./atelie-modelo";
import { nomeEnfeitado, placaDoNome, type TamanhoDoNome } from "./enfeites-nome";

export interface OpcoesDoCartao {
  readonly armazem: ArmazemDoPerfil;
  /** O elemento clicado: o cartão nasce ao lado dele e o foco volta a ele ao fechar. */
  readonly ancora: HTMLElement;
  readonly pessoaId: string;
  /** "Ver fichário": quem chama abre a grade grande (o cartão fecha antes). Com `atelie` ("Editar perfil", só na própria pessoa), o fichário já abre com o Ateliê nessa aba. */
  readonly aoVerFichario: (pessoa: PessoaDoPerfil, atelie?: AbaDoAtelie) => void;
  readonly aoFechar?: () => void;
  /** F8b: botões extras do cartão de um amigo (os do antigo menu da foto: convidar, enviar arquivo). Chamado a cada desenho; vazio = nenhum. Nunca para a própria pessoa. */
  readonly acoes?: (pessoa: PessoaDoPerfil) => readonly { readonly id: string; readonly rotulo: string }[];
  /** O botão extra foi clicado (o cartão já fechou). */
  readonly aoAcao?: (id: string, pessoa: PessoaDoPerfil) => void;
  /** Só ver: o cartão da própria pessoa não escolhe insígnia nem moldura. Hoje ninguém o liga (a barra e o Perfil escolhem); fica para quem precisar de um cartão de leitura. */
  readonly soVer?: boolean;
  /** Só o visual: o cartão aberto pela barra leva as cores da barra (classe `cartao-da-barra`); o do Perfil das Configurações segue o tema comum. */
  readonly daBarra?: boolean;
  /** O cartão acabou de ser posto (ou reposto): onde ele está na janela. A barra do app repassa o retângulo para a tela de baixo ficar à vista em volta do cartão (`barra.hover`). */
  readonly aoPosicionar?: (retangulo: DOMRect) => void;
}

export interface CartaoAberto {
  /** O elemento de onde o cartão nasceu (o atual: a tela se redesenha e entrega o novo por `trocarAncora`). */
  readonly ancora: HTMLElement;
  /** De quem é o cartão: o toggle da tela compara por ele, não pelo elemento (que muda a cada desenho). */
  readonly pessoaId: string;
  /** A tela recriou os botões: o cartão passa a se posicionar e a devolver o foco no elemento novo. */
  trocarAncora(nova: HTMLElement): void;
  fechar(): void;
}

const FOCAVEIS = 'button:not([disabled]), [href], input:not([disabled]), select:not([disabled]), [tabindex]:not([tabindex="-1"])';
const MARGEM = 8;

/** Põe o cartão ao lado da âncora (à direita; à esquerda se não couber; por cima só se não couber nenhum lado) e o mantém inteiro dentro da janela (`lugarDoCartao`). */
export function posicionar(cartao: HTMLElement, ancora: HTMLElement): void {
  const a = ancora.getBoundingClientRect();
  // Cartão da barra: o lado direito é o da BARRA, não o da âncora. A âncora do rodapé (a foto da própria pessoa, a insígnia) é um botão pequeno à esquerda da barra aberta, e o cartão nascia por cima do
  // resto dela (XP, ajustes, insígnia: campo de 2026-12-16, "barra cortada"); a linha de um amigo já vai até a borda, por isso ali nada muda.
  const barra = cartao.classList.contains("cartao-da-barra") ? ancora.closest(".barra")?.getBoundingClientRect() : undefined;
  const ref = barra !== undefined && barra.right > a.right ? { top: a.top, bottom: a.bottom, left: a.left, right: barra.right } : a;
  const larg = cartao.offsetWidth, alt = cartao.offsetHeight, vw = document.documentElement.clientWidth, vh = document.documentElement.clientHeight;
  let { x, y } = lugarDoCartao(ref, larg, alt, vw, vh, MARGEM);
  // Cartão da barra que não cabe à direita dela: o lado esquerdo de lugarDoCartao cairia SOBRE a barra (a âncora fica dentro dela). Encosta o cartão na borda direita da janela, a posição que menos cobre a barra.
  if (barra !== undefined && barra.right + MARGEM + larg > vw - MARGEM) {
    x = Math.max(MARGEM, vw - larg - MARGEM);
    y = Math.max(MARGEM, Math.min(a.top, vh - alt - MARGEM));
  }
  cartao.style.left = `${x}px`;
  cartao.style.top = `${y}px`;
}

/** Só um cartão fica aberto na página (a barra e a categoria Perfil abrem os seus): abrir um fecha o anterior, para haver um só role=dialog. */
let cartaoAberto: { fechar(): void } | null = null;

/**
 * O nome como os amigos o veem, em todo lugar onde há um nome: sem enfeite, o de sempre (cor do nome); com fonte, efeito ou placa (spec 057, 6), o enfeitado. A classe `barra-amigo-apelido` não vai no
 * enfeitado: o corte dela por overflow apagaria o brilho (ele já leva reticências por conta própria).
 */
export function nomeNaCor(p: Pick<PessoaDoPerfil, "apelido" | "cor" | "estilo">, classe = "", tamanho: TamanhoDoNome = "lista"): HTMLElement {
  if (p.estilo === undefined) {
    const n = el("span", `nome ${classe}`.trim(), p.apelido);
    if (p.cor !== null) n.dataset["cor"] = p.cor;
    return n;
  }
  const n = nomeEnfeitado(p.apelido, p.estilo, { ...(p.cor === null ? {} : { corClasse: p.cor }), tamanho, vivo: tamanho !== "lista" });
  if (classe !== "" && classe !== "barra-amigo-apelido") {
    if (classe !== "perfil-amigo-nome") n.classList.add(classe); // a classe desta linha corta por overflow e apagaria o brilho num retângulo; as reticências o nome enfeitado já tem
    n.style.alignSelf = "flex-start"; // em coluna o nome esticaria até a largura toda, e o halo da placa com ele
  }
  return n;
}

/** A linha (ou o cartão) que veste o nome: anima com o ponteiro e o foco nela e, com placa, a leva atrás. */
export function vestirLinha(linha: HTMLElement, p: Pick<PessoaDoPerfil, "estilo">, vivo = false): void {
  if (p.estilo === undefined) return;
  linha.classList.add("anima-nome");
  const placa = placaDoNome(p.estilo.placa, { vivo });
  if (placa === null) return;
  linha.classList.add("com-placa");
  linha.prepend(placa);
}

/** Abre o cartão. Devolve como fechá-lo. Chame `fechar` ao trocar de tela. */
export function abrirCartaoDePerfil(o: OpcoesDoCartao): CartaoAberto {
  const { armazem, pessoaId } = o;
  let ancora = o.ancora;
  const cartao = com(el("div", o.daBarra === true ? "cartao-perfil cartao-da-barra" : "cartao-perfil"), { role: "dialog", "aria-modal": "false", tabindex: "-1" });
  let fechado = false;
  let molduraAberta = false;
  let ficha: RespostaFichario | null = null;
  let erroDaFicha = "";
  let ocupado = false;
  const poeNoLugar = (): void => { posicionar(cartao, ancora); o.aoPosicionar?.(cartao.getBoundingClientRect()); };
  const reposicionar = (): void => { if (!fechado) poeNoLugar(); };

  const estado = () => armazem.estado();
  const ehEu = (): boolean => estado().proprio?.eu.id === pessoaId && estado().proprio?.eu.eu === true;
  const pessoa = (): PessoaDoPerfil | null => (ehEu() ? estado().proprio?.eu ?? null : estado().membros.find((m) => m.id === pessoaId) ?? null);

  async function lerFicha(): Promise<void> {
    try { ficha = await armazem.fichario(pessoaId); erroDaFicha = ""; }
    catch (e) { ficha = null; erroDaFicha = frase(e); }
    desenhar();
  }

  const escolher = async (e: Parameters<ArmazemDoPerfil["escolher"]>[0]): Promise<boolean> => {
    if (ocupado) return false;
    ocupado = true;
    try { return await armazem.escolher(e); } finally { ocupado = false; }
  };

  function insignias(): readonly InsigniaDoPerfil[] {
    if (ehEu()) return estado().proprio?.insignias ?? [];
    return ficha?.insignias ?? [];
  }

  function desenhar(): void {
    if (fechado) return;
    const p = pessoa();
    if (p === null) { fechar(); return; } // a pessoa saiu da lista
    const moldurasDe = estado().molduras;
    const foco = (document.activeElement as HTMLElement | null)?.dataset["foco"];
    const eu = ehEu();
    const proprio = estado().proprio;
    const lista = insignias();
    const emUsoId = eu ? p.insignia : (ficha?.emUso ?? p.insignia);
    const emUso = insigniaEmUso(lista, emUsoId);

    cartao.setAttribute("aria-label", `Perfil de ${p.apelido}`);
    const nivel = nivelDaConta(p.nivelConta ?? ficha?.nivelConta ?? null);
    const insigniaDoTopo: Node[] = emUso
      ? [insigniaComMoldura(emUso, moldurasDe, 28), el("span", "cartao-insignia-nome", `${emUso.nome} · ${rotuloDoNivel(emUso.nivel)}`)]
      : [el("span", "t-apoio", "Sem insígnia em uso")];
    // a presença (padrão dos apps de conversa): bolinha no canto do avatar e uma palavra sob o nome. Só no cartão de outra pessoa: o da própria nunca diz que a pessoa está "online"
    const presenca = eu ? null : p.aoVivo === true ? "ao-vivo" : p.online ? "online" : "offline";
    const avatarDoTopo = avatarComMoldura(p, moldurasDe, 72);
    const podeEscolher = cartaoEscolhe(eu, o.soVer === true, lista.length);
    // a foto da própria pessoa é um botão: abre a escolha da moldura (a da insígnia em uso)
    const avatarNo: Node = podeEscolher
      ? com(el("button", "cartao-avatar-botao", undefined, [avatarDoTopo, el("span", "cartao-avatar-moldura", undefined, [icone("janela", 12)])]), {
        type: "button", title: "Moldura da foto", "aria-label": "Moldura da foto", "aria-expanded": String(molduraAberta), "data-foco": "avatar-moldura",
      })
      : presenca === null ? avatarDoTopo : el("span", "cartao-avatar", undefined, [avatarDoTopo, com(el("span", `cartao-presenca ${presenca}`), { "aria-hidden": "true" })]);
    if (podeEscolher) (avatarNo as HTMLElement).addEventListener("click", () => { molduraAberta = !molduraAberta; desenhar(); });
    const topo = el("header", "cartao-topo", undefined, [
      avatarNo,
      el("div", "cartao-id", undefined, [
        nomeNaCor(p, "cartao-nome", "cartao"),
        ...(presenca !== null ? [el("span", `cartao-estado ${presenca}`, presenca === "ao-vivo" ? "Ao vivo" : presenca === "online" ? "Online" : "Offline")] : []),
        ...(nivel !== null ? [el("span", "cartao-nivel", nivel)] : []),
        el("div", "cartao-insignia", undefined, insigniaDoTopo),
      ]),
    ]);

    vestirLinha(topo, p, true);
    if (topo.classList.contains("com-placa")) { // a placa vai até as bordas do cartão (o padding dele é 16 px), como uma faixa; no meio do cartão ela terminava num canto reto
      topo.style.margin = "-16px -16px 0";
      topo.style.padding = "16px";
      topo.style.borderRadius = "11px 11px 0 0";
    }
    const filhos: Node[] = [topo];
    if (eu && proprio?.xp) filhos.push(barraCompactaDoNivel(proprio.xp, "cartao")); // com o XP em números: a barra e "X / Y XP" (o nível já está no topo)
    else if (eu && proprio !== null && temNivelDaConta(p.nivelConta, null)) { // a barra de XP é só de quem está vendo o próprio perfil
      const pct = Math.round(Math.max(0, Math.min(1, proprio.fracaoConta)) * 100);
      const barra = com(el("div", "cartao-xp-barra", undefined, [el("span", "cartao-xp-cheio")]), { role: "progressbar", "aria-label": "Progresso do nível da conta", "aria-valuemin": "0", "aria-valuemax": "100", "aria-valuenow": String(pct) });
      (barra.firstElementChild as HTMLElement).style.width = `${pct}%`;
      filhos.push(el("div", "cartao-xp", undefined, [barra, el("span", "t-apoio", frasePorcentoDoNivel(proprio.fracaoConta, p.nivelConta))]));
    }

    if (podeEscolher && molduraAberta) filhos.push(seletorDeMoldura(p, emUso, moldurasDe));

    const carregando = !eu && ficha === null && erroDaFicha === "";
    filhos.push(el("h3", "cartao-secao", eu && lista.length === 0 ? contagemDeInsignias(proprio?.total ?? 0) : "Destaque"));
    if (carregando || (!eu && ficha?.carregando === true)) filhos.push(el("p", "t-apoio", "Abrindo o fichário..."));
    else if (!eu && (erroDaFicha !== "" || ficha?.erro !== undefined)) filhos.push(com(el("p", "erro-texto", erroDaFicha || ficha?.erro || ""), { role: "alert" }));
    else if (lista.length === 0) filhos.push(el("p", "t-apoio", eu ? "Suas insígnias aparecem aqui quando a conta receber a primeira." : "Ainda sem insígnias."));
    else {
      const grade = com(el("ul", "grade-insignias grade-destaque"), { "aria-label": "Insígnias em destaque" });
      for (const i of insigniasEmDestaque(lista, eu ? proprio?.destaque : ficha?.destaque)) {
        const marcada = i.id === emUsoId;
        const rotulo = `${i.nome}, ${rotuloDoNivel(i.nivel)}${marcada ? ", em uso" : ""}`;
        const conteudo = [insigniaComMoldura(i, moldurasDe, 52), el("span", "tile-rotulo", rotuloDoNivel(i.nivel))];
        const tile = el("li", "tile-item");
        if (podeEscolher) {
          // um clique usa a insígnia (a que já está em uso fica marcada e não faz nada)
          const b = com(el("button", "tile-insignia", undefined, conteudo), { type: "button", title: marcada ? "Em uso" : "Usar " + i.nome, "aria-label": marcada ? rotulo : `Usar ${i.nome}`, "aria-pressed": String(marcada), "data-foco": `tile-${i.id}` });
          b.classList.toggle("em-uso", marcada);
          b.addEventListener("click", () => { if (!marcada) void escolher({ insignia: i.id }); });
          tile.append(b);
        } else {
          const d = com(el("div", "tile-insignia so-ver", undefined, conteudo), { title: i.nome, role: "img", "aria-label": rotulo });
          d.classList.toggle("em-uso", marcada);
          tile.append(d);
        }
        grade.append(tile);
      }
      filhos.push(grade);
    }

    if (eu && proprio?.nota !== undefined) filhos.push(com(el("p", proprio.notaDeErro === true ? "erro-texto" : "t-apoio cartao-nota", proprio.nota), { role: proprio.notaDeErro === true ? "alert" : "status" }));
    if (eu && estado().erro !== "") filhos.push(com(el("p", "erro-texto", estado().erro), { role: "alert" }));
    const ver = com(el("button", "botao cartao-fichario", "Ver fichário"), { type: "button", "data-foco": "ver-fichario" });
    ver.addEventListener("click", () => { fechar(); o.aoVerFichario(p); });
    const botoesDoFichario = [ver];
    if (eu && o.armazem.podeAtelie()) { // sem o Ateliê (servidor antigo, navegador) não há onde editar
      const editar = com(el("button", "botao cartao-fichario", "Editar perfil"), { type: "button", "data-foco": "editar-perfil" });
      editar.addEventListener("click", () => { fechar(); o.aoVerFichario(p, "nome"); });
      botoesDoFichario.unshift(editar);
    }
    const extras = !eu && o.acoes !== undefined ? o.acoes(p) : [];
    const botoesExtras = extras.map((a) => {
      const b = com(el("button", "botao cartao-acao", a.rotulo), { type: "button", "data-foco": `acao-${a.id}` });
      b.addEventListener("click", () => { fechar(); o.aoAcao?.(a.id, p); });
      return b;
    });
    filhos.push(el("footer", "cartao-pe", undefined, [...botoesExtras, el("div", "cartao-pe-linha", undefined, botoesDoFichario)]));

    cartao.replaceChildren(...filhos);
    poeNoLugar();
    if (foco !== undefined) cartao.querySelector<HTMLElement>(`[data-foco="${CSS.escape(foco)}"]`)?.focus();
  }

  /** A escolha da moldura da foto: a moldura é a da insígnia em uso. Só as já liberadas (mais "Sem moldura" e "Acompanhar o nível"); o app confirma e o cartão se refaz. */
  function seletorDeMoldura(p: PessoaDoPerfil, emUso: InsigniaDoPerfil | null, moldurasDe: Parameters<typeof avatarComMoldura>[1]): HTMLElement {
    if (emUso === null) return el("p", "t-apoio cartao-molduras-vazio", "Use uma insígnia para ter moldura na foto.");
    const atual = opcaoAtual(emUso);
    const grupo = com(el("div", "cartao-molduras"), { role: "radiogroup", "aria-label": "Moldura da foto" });
    const opcao = (rotulo: string, miniatura: HTMLElement, moldura: number | null, marcada: boolean, foco: string): HTMLButtonElement => {
      const b = com(el("button", `cartao-moldura-opcao${marcada ? " marcada" : ""}`, undefined, [miniatura]), { type: "button", role: "radio", "aria-checked": String(marcada), "aria-label": rotulo, title: rotulo, "data-foco": foco });
      b.addEventListener("click", () => { if (!marcada) void escolher({ molduraDe: emUso.id, moldura }); });
      return b;
    };
    const fixa = (icon: "atualizar" | "falha"): HTMLElement => el("span", "cartao-moldura-icone", undefined, [icone(icon, 18)]);
    grupo.append(
      opcao("Acompanhar o nível", fixa("atualizar"), null, atual === "acompanha", "cmol-acompanha"),
      opcao("Sem moldura", fixa("falha"), 0, atual === "nenhuma", "cmol-0"),
    );
    for (const n of molduraLiberadas(emUso.nivel)) grupo.append(opcao(rotuloDoNivel(n), avatarComMoldura({ apelido: p.apelido, avatar: p.avatar, nivel: n }, moldurasDe, 44), n, typeof atual === "number" && atual === n, `cmol-${n}`));
    ligarSetasDoGrupo(grupo);
    return el("section", "cartao-moldura-painel", undefined, [grupo]);
  }

  const aoTeclar = (e: KeyboardEvent): void => {
    if (e.key === "Escape") { e.preventDefault(); e.stopPropagation(); fechar(); return; }
    if (e.key !== "Tab" || !cartao.contains(document.activeElement) && document.activeElement !== cartao) return;
    const foca = [...cartao.querySelectorAll<HTMLElement>(FOCAVEIS)];
    if (foca.length === 0) { e.preventDefault(); return; }
    const primeiro = foca[0]!, ultimo = foca[foca.length - 1]!;
    if (e.shiftKey && (document.activeElement === primeiro || document.activeElement === cartao)) { e.preventDefault(); ultimo.focus(); }
    else if (!e.shiftKey && document.activeElement === ultimo) { e.preventDefault(); primeiro.focus(); }
  };
  const aoClicarFora = (e: PointerEvent): void => {
    const alvo = e.target as Node | null;
    if (alvo === null || cartao.contains(alvo)) return;
    // a própria âncora trata o clique (fecha ou troca de pessoa); a de OUTRO cartão (a mesma pessoa na barra e no Perfil) não: este fecha e o outro abre
    const dono = (alvo as Element).closest?.("[data-abre-cartao]") ?? null;
    const propria = dono !== null && (dono === ancora || (dono.getAttribute("data-abre-cartao") === pessoaId && ancora.parentElement?.contains(dono) === true));
    if (cliqueFechaOCartao(false, propria)) fechar();
  };
  const sair = [
    armazem.aoMudar(() => desenhar()),
    armazem.aoFichario((id) => { if (id === pessoaId && !ehEu()) void lerFicha(); }),
  ];

  function fechar(): void {
    if (fechado) return;
    fechado = true;
    for (const s of sair) s();
    document.removeEventListener("keydown", aoTeclar, true);
    document.removeEventListener("pointerdown", aoClicarFora, true);
    window.removeEventListener("resize", reposicionar);
    cartao.remove();
    if (cartaoAberto === este) cartaoAberto = null;
    if (ancora.isConnected) ancora.focus();
    o.aoFechar?.();
  }
  const este = { fechar };
  cartaoAberto?.fechar();
  cartaoAberto = este;
  document.body.append(cartao);
  document.addEventListener("keydown", aoTeclar, true);
  document.addEventListener("pointerdown", aoClicarFora, true);
  window.addEventListener("resize", reposicionar);
  desenhar();
  cartao.focus();
  if (!ehEu()) void lerFicha();
  return {
    get ancora() { return ancora; },
    pessoaId,
    trocarAncora(nova) { if (fechado || nova === ancora) return; ancora = nova; poeNoLugar(); },
    fechar,
  };
}

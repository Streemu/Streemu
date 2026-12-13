// O cartão flutuante do perfil (spec 048, F7), como o do Discord: abre ancorado no avatar ou na linha clicada, mostra a pessoa (avatar com moldura, nome na cor, insígnia em uso, "Nível N"), a barra de XP
// SÓ na própria pessoa, quantas insígnias ela tem e a grade delas com o nível de cada uma. No cartão da própria pessoa clicar numa insígnia abre o painel de moldura (perfil-detalhe.ts); no do amigo só se vê.
// Acessível: role=dialog com nome, o foco entra nele e volta ao que abriu, Tab não sai dele, Esc e o clique fora fecham. A página decide o lugar (ao lado da âncora, sempre dentro da janela).

import type { InsigniaDoPerfil, PessoaDoPerfil, RespostaFichario } from "./contrato";
import { com, el } from "./dom";
import { contagemDeInsignias, frasePorcentoDoNivel, insigniaEmUso, nivelDaConta, rotuloDoNivel } from "./perfil-modelo";
import { criarDetalheDaInsignia } from "./perfil-detalhe";
import { avatarComMoldura, insigniaComMoldura } from "./perfil-pecas";
import { frase, type ArmazemDoPerfil } from "./perfil-estado";

export interface OpcoesDoCartao {
  readonly armazem: ArmazemDoPerfil;
  /** O elemento clicado: o cartão nasce ao lado dele e o foco volta a ele ao fechar. */
  readonly ancora: HTMLElement;
  readonly pessoaId: string;
  /** "Ver fichário": quem chama abre a grade grande (o cartão fecha antes). */
  readonly aoVerFichario: (pessoa: PessoaDoPerfil) => void;
  readonly aoFechar?: () => void;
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

/** Põe o cartão ao lado da âncora (à direita; à esquerda se não couber) e o mantém inteiro dentro da janela. */
export function posicionar(cartao: HTMLElement, ancora: HTMLElement): void {
  const r = ancora.getBoundingClientRect();
  const larg = cartao.offsetWidth, alt = cartao.offsetHeight;
  const vw = document.documentElement.clientWidth, vh = document.documentElement.clientHeight;
  let x = r.right + MARGEM;
  if (x + larg > vw - MARGEM) x = r.left - larg - MARGEM;
  if (x < MARGEM) x = Math.max(MARGEM, Math.min(r.left, vw - larg - MARGEM));
  let y = r.top;
  if (y + alt > vh - MARGEM) y = vh - alt - MARGEM;
  cartao.style.left = `${Math.round(x)}px`;
  cartao.style.top = `${Math.round(Math.max(MARGEM, y))}px`;
}

function nomeNaCor(p: Pick<PessoaDoPerfil, "apelido" | "cor">, classe = ""): HTMLElement {
  const n = el("span", `nome ${classe}`.trim(), p.apelido);
  if (p.cor !== null) n.dataset["cor"] = p.cor;
  return n;
}

/** Abre o cartão. Devolve como fechá-lo. Chame `fechar` ao trocar de tela. */
export function abrirCartaoDePerfil(o: OpcoesDoCartao): CartaoAberto {
  const { armazem, pessoaId } = o;
  let ancora = o.ancora;
  const cartao = com(el("div", "cartao-perfil"), { role: "dialog", "aria-modal": "false", tabindex: "-1" });
  let fechado = false;
  let selecionada: string | null = null;
  let ficha: RespostaFichario | null = null;
  let erroDaFicha = "";
  let ocupado = false;
  const reposicionar = (): void => { if (!fechado) posicionar(cartao, ancora); };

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
    const topo = el("header", "cartao-topo", undefined, [
      avatarComMoldura(p, moldurasDe, 72),
      el("div", "cartao-id", undefined, [
        nomeNaCor(p, "cartao-nome"),
        ...(nivel !== null ? [el("span", "cartao-nivel", nivel)] : []),
        el("div", "cartao-insignia", undefined, insigniaDoTopo),
      ]),
    ]);

    const filhos: Node[] = [topo];
    if (eu && proprio !== null) { // a barra de XP é só de quem está vendo o próprio perfil
      const pct = Math.round(Math.max(0, Math.min(1, proprio.fracaoConta)) * 100);
      const barra = com(el("div", "cartao-xp-barra", undefined, [el("span", "cartao-xp-cheio")]), { role: "progressbar", "aria-label": "Progresso do nível da conta", "aria-valuemin": "0", "aria-valuemax": "100", "aria-valuenow": String(pct) });
      (barra.firstElementChild as HTMLElement).style.width = `${pct}%`;
      filhos.push(el("div", "cartao-xp", undefined, [barra, el("span", "t-apoio", frasePorcentoDoNivel(proprio.fracaoConta, p.nivelConta))]));
    }

    const carregando = !eu && ficha === null && erroDaFicha === "";
    const total = eu ? (proprio?.total ?? lista.length) : lista.length;
    filhos.push(el("h3", "cartao-secao", carregando ? "Insígnias" : contagemDeInsignias(total)));
    if (carregando || (!eu && ficha?.carregando === true)) filhos.push(el("p", "t-apoio", "Abrindo o fichário..."));
    else if (!eu && (erroDaFicha !== "" || ficha?.erro !== undefined)) filhos.push(com(el("p", "erro-texto", erroDaFicha || ficha?.erro || ""), { role: "alert" }));
    else if (lista.length === 0) filhos.push(el("p", "t-apoio", eu ? "Suas insígnias aparecem aqui quando a conta receber a primeira." : "Ainda sem insígnias."));
    else {
      const grade = com(el("ul", "grade-insignias"), { "aria-label": "Insígnias" });
      for (const i of lista) {
        const marcada = i.id === emUsoId;
        const rotulo = `${i.nome}, ${rotuloDoNivel(i.nivel)}${marcada ? ", em uso" : ""}`;
        const conteudo = [insigniaComMoldura(i, moldurasDe, 52), el("span", "tile-rotulo", rotuloDoNivel(i.nivel))];
        const tile = el("li", "tile-item");
        if (eu) {
          const b = com(el("button", "tile-insignia", undefined, conteudo), { type: "button", title: i.nome, "aria-label": rotulo, "aria-pressed": String(selecionada === i.id), "data-foco": `tile-${i.id}` });
          b.classList.toggle("em-uso", marcada);
          b.classList.toggle("selecionada", selecionada === i.id);
          b.addEventListener("click", () => { selecionada = selecionada === i.id ? null : i.id; desenhar(); });
          tile.append(b);
        } else {
          const d = com(el("div", "tile-insignia so-ver", undefined, conteudo), { title: i.nome, role: "img", "aria-label": rotulo });
          d.classList.toggle("em-uso", marcada);
          tile.append(d);
        }
        grade.append(tile);
      }
      filhos.push(grade);
      const aberta = eu ? lista.find((i) => i.id === selecionada) : undefined;
      if (aberta !== undefined) filhos.push(criarDetalheDaInsignia(aberta, aberta.id === emUsoId, moldurasDe, { escolher }));
    }

    if (eu && proprio?.nota !== undefined) filhos.push(com(el("p", proprio.notaDeErro === true ? "erro-texto" : "t-apoio cartao-nota", proprio.nota), { role: proprio.notaDeErro === true ? "alert" : "status" }));
    if (eu && estado().erro !== "") filhos.push(com(el("p", "erro-texto", estado().erro), { role: "alert" }));
    const ver = com(el("button", "botao cartao-fichario", "Ver fichário"), { type: "button", "data-foco": "ver-fichario" });
    ver.addEventListener("click", () => { fechar(); o.aoVerFichario(p); });
    filhos.push(el("footer", "cartao-pe", undefined, [ver]));

    cartao.replaceChildren(...filhos);
    posicionar(cartao, ancora);
    if (foco !== undefined) cartao.querySelector<HTMLElement>(`[data-foco="${CSS.escape(foco)}"]`)?.focus();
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
    if ((alvo as Element).closest?.("[data-abre-cartao]")) return; // quem abre o cartão trata o próprio clique (trocar de pessoa ou fechar)
    fechar();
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
    if (ancora.isConnected) ancora.focus();
    o.aoFechar?.();
  }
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
    trocarAncora(nova) { if (fechado || nova === ancora) return; ancora = nova; posicionar(cartao, ancora); },
    fechar,
  };
}

// O guia do Ateliê (spec 057, 7): quatro quadros de relance, aberto só pelo "?" (nunca sozinho, sem passos). Cada miniatura é desenhada pelos componentes de verdade, para o guia nunca ficar desatualizado.
// Sem rAF: o movimento é CSS (transform e opacity) e um só temporizador lento troca as peças, só com o guia aberto e a página à vista. Modo leve e "reduzir movimento": tudo parado numa pose que ainda conta a ideia.
// Segredo: nada do que a pessoa ainda não descobriu (a insígnia secreta vira a reserva sem rosto; nenhuma peça do conjunto secreto entra).
import { amostraDaPeca, iconeDeRetalho, nomeDaPessoa, type CartaDeAmostra, type DadosDaAmostra } from "./atelie-tela";
import { com, el } from "./dom";
import { pecasDoPacote } from "./embrulho-tela";
import { bolsoDoAcabamento } from "./enfeites-bolso";
import { frenteDaCapa } from "./enfeites-capa";
import { ACABAMENTOS } from "./enfeites-catalogo";
import { desenhoDoPingente } from "./enfeites-pingente";
import { resolverTema } from "./enfeites-tema";
import { icone } from "./icones";
import "./atelie-guia.css";

export const QUADROS = [
  { id: "embrulho", titulo: "Subiu de nível?", frase: "Às vezes vem um embrulho com um enfeite novo." },
  { id: "repetida", titulo: "Veio repetida?", frase: "A sua fica mais especial." },
  { id: "retalhos", titulo: "Junte retalhos", frase: "Eles costuram enfeites ou dão um empurrão numa insígnia." },
  { id: "cara", titulo: "Deixe com a sua cara", frase: "Provar é de graça." },
] as const;
export type QuadroDoGuia = (typeof QUADROS)[number]["id"];

/** As peças de exemplo: só das que saem para qualquer um, nenhuma do conjunto secreto. */
export const EXEMPLOS = { embrulho: "estrela", pingente: "coracao", capas: ["jeans", "vitral", "bosque"], efeitos: ["ouro", "neon", "aurora"] } as const;

const INSIGNIA_SECRETA = "mumu-shiny";
/** A insígnia de amostra: a secreta não aparece (fica a reserva, como quando não há insígnia). */
export const cartaDoGuia = (carta: CartaDeAmostra | null): CartaDeAmostra | null => (carta?.id === INSIGNIA_SECRETA ? null : carta);
/** Qual das insígnias da pessoa serve de exemplo: a preferida ou a primeira que ela tiver, nunca a secreta. */
export const exemploDeInsignia = <T extends { readonly id: string }>(obtidas: readonly T[], preferida: string | null): T | null => {
  const servem = obtidas.filter((i) => i.id !== INSIGNIA_SECRETA);
  return servem.find((i) => i.id === preferida) ?? servem[0] ?? null;
};

export const CHAVE_DO_GUIA = "streemu.guiaDoAtelie";
/** No app não há `localStorage` (a página da casca é `about:blank`): o visto do guia vai na mesma lista das dicas da primeira vez, que o app guarda. */
export const GUIA_NAS_DICAS = "guia-atelie";
export type ArmazemDoGuia = Pick<Storage, "getItem" | "setItem">;
/** Onde o visto mora: no app, a lista de dicas dele; no navegador, o `localStorage`. */
export function armazemDoGuia(motor: { dicasVistas?(): readonly string[]; dicasMarcar?(ids: readonly string[]): void }): ArmazemDoGuia | null {
  if (motor.dicasVistas === undefined || motor.dicasMarcar === undefined) return armazemDoPc();
  return {
    getItem: (chave) => (chave === CHAVE_DO_GUIA && motor.dicasVistas?.().includes(GUIA_NAS_DICAS) === true ? "visto" : null),
    setItem: (chave) => { if (chave === CHAVE_DO_GUIA) motor.dicasMarcar?.([GUIA_NAS_DICAS]); },
  };
}
const armazemDoPc = (): ArmazemDoGuia | null => { try { return typeof localStorage === "undefined" ? null : localStorage; } catch { return null; } };
/** Sem armazém (ou bloqueado) o ponto só reaparece; nunca quebra. */
export function guiaFoiVisto(armazem: ArmazemDoGuia | null): boolean {
  try { return armazem?.getItem(CHAVE_DO_GUIA) === "visto"; } catch { return false; }
}
export function marcarGuiaVisto(armazem: ArmazemDoGuia | null): void {
  try { armazem?.setItem(CHAVE_DO_GUIA, "visto"); } catch { /* vale só nesta sessão */ }
}

/** O "?" dos dois lugares que abrem o guia, no traço dos ícones do app. */
export function botaoDoGuia(classe: string, foco: string): HTMLButtonElement {
  const SVG = "http://www.w3.org/2000/svg";
  const s = document.createElementNS(SVG, "svg");
  for (const [k, v] of Object.entries({ viewBox: "0 0 24 24", fill: "none", stroke: "currentColor", "stroke-width": "2", "stroke-linecap": "round", "stroke-linejoin": "round", "aria-hidden": "true" })) s.setAttribute(k, v);
  const traco = document.createElementNS(SVG, "path"); traco.setAttribute("d", "M8.5 8.5 C8.5 6.4 10.1 5 12 5 C14 5 15.5 6.4 15.5 8.3 C15.5 11.3 12 11.2 12 14.5");
  const pingo = document.createElementNS(SVG, "circle");
  for (const [k, v] of Object.entries({ cx: "12", cy: "19", r: "1.3", fill: "currentColor", stroke: "none" })) pingo.setAttribute(k, v);
  s.append(traco, pingo);
  return com(el("button", `gui-ajuda ${classe}`, undefined, [s]), { type: "button", "aria-label": "Como funciona o Ateliê", title: "Como funciona", "data-foco": foco });
}

export interface OpcoesDoGuia {
  /** Onde o guia se pendura (o fichário): some junto com a tela. */
  readonly onde: HTMLElement;
  /** Quem o abriu (o Ateliê ou a carta em destaque): fechando o dono, o guia vai junto. */
  readonly dono: Element;
  /** O "?" para onde o foco volta (procurado na hora: o painel pode ter sido refeito). */
  voltar(): HTMLElement | null;
  readonly dados: DadosDaAmostra;
  /** Onde fica guardado que a pessoa já o abriu (`armazemDoGuia`). */
  readonly armazem: ArmazemDoGuia | null;
  /** A imagem inteira da insígnia de amostra, quando sair (com o fichário fechado ela ainda não foi feita): entra no lugar da reserva. */
  readonly imagem?: Promise<string | null>;
  leve(): boolean;
}

const TROCA_MS = 1900;
let aberto: { readonly dono: Element; fechar(devolverOFoco: boolean): void } | null = null;
export const guiaAberto = (): boolean => aberto !== null;
/** Fecha o guia (só o do dono dado, se dado), sem devolver o foco: quem fecha é que está saindo. */
export function fecharGuiaDoAtelie(dono?: Element): void {
  if (aberto !== null && (dono === undefined || aberto.dono === dono)) aberto.fechar(false);
}

/** Uma pilha de peças que se revezam (a visível tem `ativo`); paradas, ficam lado a lado. */
function revezam(classe: string, pecas: readonly HTMLElement[]): HTMLElement {
  pecas[0]?.classList.add("ativo");
  return el("span", `gui-reveza ${classe}`, undefined, pecas);
}

function miniatura(id: QuadroDoGuia, d: DadosDaAmostra): HTMLElement {
  const vitrine = com(el("span", `gui-mini gui-mini-${id}`), { "aria-hidden": "true" });
  if (id === "embrulho") {
    const pacote = el("span", "emb-pacote", undefined, pecasDoPacote("pingente", amostraDaPeca("pingente", EXEMPLOS.embrulho, d)));
    vitrine.append(pacote);
  } else if (id === "repetida") {
    const carta = cartaDoGuia(d.carta);
    vitrine.append(revezam("gui-acabamentos", ACABAMENTOS.map((nome, n) => {
      const amostra = amostraDaPeca("bolso", "liso", { ...d, carta });
      const bolso = amostra.querySelector<HTMLElement>(".fich-bolso");
      if (bolso !== null) bolsoDoAcabamento(bolso, n as 0 | 1 | 2 | 3);
      return el("span", "gui-item", undefined, [amostra, el("span", "gui-nome-acab", nome)]);
    })));
  } else if (id === "retalhos") {
    vitrine.append(el("span", "gui-costura", undefined, [iconeDeRetalho()]), icone("setaDireita"), el("span", "gui-pingente", undefined, [desenhoDoPingente(EXEMPLOS.pingente)]));
  } else {
    vitrine.append(
      revezam("gui-capas", EXEMPLOS.capas.map((capa) => el("span", "gui-item gui-capa", undefined, [frenteDaCapa(resolverTema({ tipo: capa }))]))),
      revezam("gui-nomes", EXEMPLOS.efeitos.map((efeito) => el("span", "gui-item gui-nome", undefined, [nomeDaPessoa(d.pessoa, { efeito }, "cartao")]))),
    );
  }
  return vitrine;
}

/** Abre o guia (um só por vez). */
export function abrirGuiaDoAtelie(o: OpcoesDoGuia): void {
  fecharGuiaDoAtelie();
  marcarGuiaVisto(o.armazem);
  const parado = o.leve() || (typeof matchMedia === "function" && matchMedia("(prefers-reduced-motion: reduce)").matches);

  const fechar = com(el("button", "gui-fechar", undefined, [icone("falha")]), { type: "button", "aria-label": "Fechar (Esc)", title: "Fechar" });
  const titulo = com(el("h3", "gui-titulo", "Como funciona"), { id: "gui-titulo" });
  const quadros = QUADROS.map((q) => el("section", "gui-quadro", undefined, [miniatura(q.id, o.dados), el("h4", "gui-nome-quadro", q.titulo), el("p", "gui-frase", q.frase)]));
  const painel = el("div", "gui-painel", undefined, [el("header", "gui-topo", undefined, [titulo, fechar]), el("div", "gui-grade", undefined, quadros)]);
  const raiz = com(el("div", `gui${parado ? " gui-parado leve" : ""}`, undefined, [painel]), { role: "dialog", "aria-modal": "true", "aria-labelledby": "gui-titulo" });

  // um temporizador para todas as trocas, parado junto com a página escondida
  let timer = 0, vez = 0;
  const pilhas = [...raiz.querySelectorAll<HTMLElement>(".gui-reveza")];
  const trocar = (): void => {
    vez++;
    for (const p of pilhas) [...p.children].forEach((c, k) => c.classList.toggle("ativo", k === vez % p.children.length));
    acender();
  };
  // só o nome à vista anima: os outros ficam parados
  const acender = (): void => { for (const n of raiz.querySelectorAll<HTMLElement>(".gui-nomes > .gui-item")) n.querySelector(".nm")?.classList.toggle("nm-vivo", !parado && n.classList.contains("ativo")); };
  const ligar = (): void => {
    window.clearInterval(timer); timer = 0;
    raiz.classList.toggle("gui-pausado", document.hidden);
    if (!parado && !document.hidden) timer = window.setInterval(trocar, TROCA_MS);
  };

  const sair = (devolverOFoco: boolean): void => {
    if (aberto?.fechar !== sair) return;
    aberto = null;
    window.clearInterval(timer);
    document.removeEventListener("visibilitychange", ligar);
    window.removeEventListener("keydown", teclas, true);
    raiz.remove();
    if (devolverOFoco) o.voltar()?.focus();
  };
  // o teclado é do guia: nada passa para a carta, o fichário ou o Ateliê por baixo (que ainda perguntam `guiaAberto` no Esc deles, por terem entrado antes na janela)
  const teclas = (e: KeyboardEvent): void => {
    if (!raiz.isConnected || raiz.getClientRects().length === 0) { sair(false); return; } // a tela saiu de vista: o teclado volta a quem está nela
    e.stopImmediatePropagation();
    if (e.key !== "Escape" && !raiz.contains(document.activeElement)) { e.preventDefault(); fechar.focus(); return; } // o foco escapou para um botão atrás: a tecla não pode acioná-lo sem a pessoa ver
    if (e.key === "Escape") { e.preventDefault(); sair(true); }
    else if (e.key === "Tab") { e.preventDefault(); fechar.focus(); } // o fechar é o único foco
    else if (e.key.startsWith("Arrow") && painel.scrollHeight <= painel.clientHeight) e.preventDefault();
  };
  for (const ev of ["click", "pointerdown", "pointerup", "wheel"] as const) raiz.addEventListener(ev, (e) => e.stopPropagation(), { passive: true });
  raiz.addEventListener("click", (e) => { if (e.target === raiz) sair(true); });
  fechar.addEventListener("click", () => sair(true));
  window.addEventListener("keydown", teclas, true);
  document.addEventListener("visibilitychange", ligar);

  aberto = { dono: o.dono, fechar: sair };
  o.onde.append(raiz);
  acender();
  ligar();
  fechar.focus();
  void o.imagem?.then((url) => {
    if (url === null || aberto?.fechar !== sair) return;
    for (const img of raiz.querySelectorAll<HTMLImageElement>(".gui-acabamentos .fich-face-img")) { img.src = url; img.parentElement?.classList.add("pronta"); }
  });
}

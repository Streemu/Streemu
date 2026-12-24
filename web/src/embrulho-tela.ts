// O embrulho na tela (spec 057, 7): um pacotinho de pano amarrado com fita na cor da raridade, com a patinha no lacre. Um clique solta o laço, o pano abre em quatro pontas e a peça sobe. Só transform e opacity
// (WAAPI); parado, só o balanço leve em CSS. Nunca abre sozinho durante a transmissão (a mesma regra da revelação de insígnia).
import "./embrulho.css";
import { com, el } from "./dom";
import { amostraDaPeca, dadosDoArmazem, type DadosDaAmostra, type LigacaoDoAtelie } from "./atelie-tela";
import type { ArmazemDoPerfil } from "./perfil-estado";
import { TITULO_DO_LUGAR, acaoDoNome, comPeca } from "./atelie-modelo";
import { sons } from "./fichario-sfx";
import { patinha } from "./fichario-capa";
import { COR_DA_RARIDADE, ESTADO_INICIAL, contadorDaFila, embrulhoAbreSozinho, filaDeEmbrulhos, fagulhas, proximo, temposDoEmbrulho, tocar as avancar, type Embrulho, type EstadoDaFila } from "./embrulho-modelo";

export interface OpcoesDoEmbrulho {
  /** A fila (`filaDeEmbrulhos`), do mais antigo ao mais novo. */
  readonly fila: readonly Embrulho[];
  /** A pessoa pediu (clicou)? Sem pedido, na live ou com o app pedindo sossego, não abre. */
  readonly pedido?: boolean;
  readonly transmitindo: boolean;
  readonly foco: boolean;
  readonly dados: () => DadosDaAmostra;
  leve(): boolean;
  mudo(): boolean;
  /** Marca como vistos (ao abrir cada pacote). */
  vistos(ids: readonly string[]): void;
  /** Pôr em uso. Nulo = deu certo; texto = o motivo da falha. */
  usar(embrulho: Embrulho): Promise<string | null>;
  /** Fechou (fim da fila ou Esc: os que faltam continuam como novos). */
  aoFechar(): void;
}

export interface EmbrulhosAbertos { readonly elemento: HTMLElement; fechar(): void }

const SVG_NS = "http://www.w3.org/2000/svg";
/** O laço: duas voltas, o nó e duas pontas, na cor da fita. */
function laco(): SVGSVGElement {
  const s = document.createElementNS(SVG_NS, "svg");
  s.setAttribute("viewBox", "-60 -34 120 68"); s.setAttribute("aria-hidden", "true"); s.classList.add("emb-laco");
  const parte = (classe: string, d: string): void => { const p = document.createElementNS(SVG_NS, "path"); p.setAttribute("d", d); p.setAttribute("class", classe); s.append(p); };
  parte("volta esq", "M-4 0C-18 -26 -50 -26 -50 -8C-50 8 -20 12 -4 2Z");
  parte("volta dir", "M4 0C18 -26 50 -26 50 -8C50 8 20 12 4 2Z");
  parte("ponta esq", "M-3 3C-14 14 -20 24 -30 30L-18 32L-12 26L-8 32C-6 22 -2 12 2 6Z");
  parte("ponta dir", "M3 3C14 14 20 24 30 30L18 32L12 26L8 32C6 22 2 12 -2 6Z");
  parte("no", "M-9 -7H9C12 -7 13 -3 12 1C10 9 -10 9 -12 1C-13 -3 -12 -7 -9 -7Z");
  return s;
}

/** O pacotinho desenhado, na ordem de pintura (brilho, pano, fita, lacre e a peça); o guia do Ateliê o reaproveita. */
export function pecasDoPacote(lugar: string, amostra: Node): HTMLElement[] {
  return [
    el("span", "emb-brilho"),
    el("span", "emb-pano", undefined, ["cima", "direita", "baixo", "esquerda"].map((l) => el("i", `emb-ponta ${l}`))),
    el("span", "emb-fita", undefined, [el("i", "emb-faixa v"), el("i", "emb-faixa h"), laco()]),
    el("span", "emb-lacre", undefined, [patinha()]),
    el("span", `emb-peca lugar-${lugar}`, undefined, [amostra]),
  ];
}

export function abrirEmbrulhos(opcoes: OpcoesDoEmbrulho): EmbrulhosAbertos | null {
  if (opcoes.fila.length === 0 || (opcoes.pedido !== true && !embrulhoAbreSozinho(opcoes.transmitindo, opcoes.foco))) return null;
  const fila = opcoes.fila;
  let estado: EstadoDaFila = ESTADO_INICIAL;
  let animacoes: Animation[] = [];
  let ocupado = false;
  let encerrado = false;
  const antes = document.activeElement instanceof HTMLElement ? document.activeElement : null;

  const raiz = com(el("div", "emb"), { role: "dialog", "aria-modal": "true", "aria-label": "Enfeite novo" });
  const contador = el("p", "emb-contador");
  const palco = el("div", "emb-palco");
  const texto = com(el("div", "emb-texto"), { "aria-live": "polite", "aria-atomic": "true" });
  const acoes = el("div", "emb-acoes");
  const erro = com(el("p", "emb-erro"), { role: "alert" });
  raiz.append(contador, palco, texto, erro, acoes);

  const atual = (): Embrulho => fila[estado.indice]!;

  function pararAnimacoes(concluir: boolean): void {
    for (const a of animacoes) { try { if (concluir) a.finish(); else a.cancel(); } catch { /* já acabou */ } }
    animacoes = [];
  }

  function montar(): void {
    pararAnimacoes(false);
    const e = atual();
    raiz.style.setProperty("--emb-r", COR_DA_RARIDADE[e.raridade]);
    raiz.dataset["raridade"] = e.raridade;
    raiz.dataset["fase"] = estado.fase;
    contador.textContent = contadorDaFila(estado.indice, fila.length) ?? "";
    erro.textContent = ""; texto.replaceChildren(); acoes.replaceChildren();

    const pacote = com(el("button", "emb-pacote"), { type: "button", "aria-label": "Abrir o embrulho" });
    pacote.append(...pecasDoPacote(e.lugar, amostraDaPeca(e.lugar, e.valor, opcoes.dados())));
    for (const f of fagulhas(temposDoEmbrulho(e.raridade, opcoes.leve()).fagulhas)) {
      const i = el("i", "emb-fagulha");
      i.style.setProperty("--x", `${(Math.cos((f.angulo * Math.PI) / 180) * f.distancia).toFixed(1)}px`);
      i.style.setProperty("--y", `${(Math.sin((f.angulo * Math.PI) / 180) * f.distancia).toFixed(1)}px`);
      i.style.setProperty("--atraso", `${f.atraso}ms`);
      i.style.width = i.style.height = `${f.lado}px`;
      pacote.append(i);
    }
    pacote.addEventListener("click", abrir);
    palco.replaceChildren(pacote);
    pacote.focus();
  }

  function mostrarAcoes(): void {
    const e = atual();
    estado = { ...estado, fase: "aberto" };
    pararAnimacoes(true); // o texto e os botões nunca aparecem com o pano no meio do caminho
    raiz.dataset["fase"] = "aberto";
    const pacote = palco.querySelector<HTMLElement>(".emb-pacote");
    pacote?.setAttribute("aria-label", `${e.nome}, ${TITULO_DO_LUGAR[e.lugar]}`);
    pacote?.setAttribute("tabindex", "-1");
    texto.replaceChildren(el("strong", "emb-nome", e.nome), el("span", "emb-lugar", TITULO_DO_LUGAR[e.lugar]));
    const usar = com(el("button", "botao primario emb-usar", "Usar"), { type: "button" });
    const guardar = com(el("button", "botao emb-guardar", "Guardar"), { type: "button" });
    usar.addEventListener("click", () => {
      if (ocupado) return;
      ocupado = true; usar.disabled = guardar.disabled = true;
      void opcoes.usar(atual()).then((falha) => {
        ocupado = false;
        if (encerrado) return;
        if (falha !== null) { erro.textContent = falha; usar.disabled = guardar.disabled = false; return; }
        seguir();
      });
    });
    guardar.addEventListener("click", seguir);
    acoes.replaceChildren(usar, guardar);
    usar.focus();
  }

  function abrir(): void {
    if (estado.fase === "aberto") return;
    if (estado.fase === "abrindo") { pararAnimacoes(true); mostrarAcoes(); return; } // o segundo clique pula
    const e = atual();
    const t = temposDoEmbrulho(e.raridade, opcoes.leve());
    estado = avancar(estado);
    raiz.dataset["fase"] = "abrindo";
    opcoes.vistos([e.id]);
    sons.tocar(t.som, opcoes.mudo());
    const q = (s: string): HTMLElement[] => [...palco.querySelectorAll<HTMLElement>(s)];
    const animar = (no: Element, quadros: Keyframe[], opc: KeyframeAnimationOptions): void => { animacoes.push(no.animate(quadros, { fill: "forwards", ...opc })); };
    if (t.pano === 0) {
      for (const n of q(".emb-pano, .emb-fita, .emb-lacre")) animar(n, [{ opacity: 1 }, { opacity: 0 }], { duration: t.sobe });
      for (const n of q(".emb-peca")) animar(n, [{ opacity: 0, transform: "none" }, { opacity: 1, transform: "none" }], { duration: t.sobe });
    } else {
      for (const n of q(".emb-laco .esq")) animar(n, [{ transform: "none", opacity: 1 }, { transform: "translate(-26px, 14px) rotate(-38deg) scale(.5)", opacity: 0 }], { duration: t.laco, easing: "cubic-bezier(.4, 0, .6, 1)" });
      for (const n of q(".emb-laco .dir")) animar(n, [{ transform: "none", opacity: 1 }, { transform: "translate(26px, 14px) rotate(38deg) scale(.5)", opacity: 0 }], { duration: t.laco, easing: "cubic-bezier(.4, 0, .6, 1)" });
      for (const n of q(".emb-laco .no, .emb-lacre")) animar(n, [{ transform: "none", opacity: 1 }, { transform: "scale(.2) rotate(40deg)", opacity: 0 }], { duration: t.laco, easing: "ease-in" });
      for (const n of q(".emb-faixa.v")) animar(n, [{ transform: "none", opacity: 1 }, { transform: "scaleY(1.25) scaleX(.2)", opacity: 0 }], { duration: t.laco, delay: t.laco * 0.35 });
      for (const n of q(".emb-faixa.h")) animar(n, [{ transform: "none", opacity: 1 }, { transform: "scaleX(1.25) scaleY(.2)", opacity: 0 }], { duration: t.laco, delay: t.laco * 0.35 });
      const giro: Readonly<Record<string, string>> = { cima: "perspective(500px) rotateX(125deg)", baixo: "perspective(500px) rotateX(-125deg)", esquerda: "perspective(500px) rotateY(-125deg)", direita: "perspective(500px) rotateY(125deg)" };
      q(".emb-ponta").forEach((n, k) => { const lado = n.classList[1]!; animar(n, [{ transform: "perspective(500px) rotateX(0deg)", opacity: 1 }, { opacity: 1, offset: 0.45 }, { transform: giro[lado]!, opacity: 0 }], { duration: t.pano, delay: t.atrasoDoPano + k * 30, easing: "cubic-bezier(.4, 0, .2, 1)" }); });
      for (const n of q(".emb-peca")) animar(n, [{ opacity: 0, transform: "translateY(26px) scale(.55)" }, { opacity: 1, transform: "translateY(-10px) scale(1.06)", offset: 0.7 }, { opacity: 1, transform: "none" }], { duration: t.sobe, delay: t.atrasoDaSubida, easing: "cubic-bezier(.3, .7, .3, 1)" });
      for (const n of q(".emb-brilho")) animar(n, [{ opacity: 0, transform: "scale(.4)" }, { opacity: 1, transform: "scale(1.15)", offset: 0.6 }, { opacity: 0.55, transform: "scale(1)" }], { duration: t.sobe, delay: t.atrasoDaSubida, easing: "ease-out" });
      for (const n of q(".emb-fagulha")) animar(n, [{ opacity: 0, transform: "translate(0, 0) scale(.3)" }, { opacity: 1, offset: 0.3 }, { opacity: 0, transform: "translate(var(--x), var(--y)) scale(1) rotate(160deg)" }], { duration: 700, delay: t.atrasoDaSubida + parseFloat(n.style.getPropertyValue("--atraso")), easing: "cubic-bezier(.2, .7, .3, 1)" });
    }
    const agora = estado.indice;
    const fim = animacoes.reduce((m, a) => (a.effect === null ? m : Math.max(m, Number(a.effect.getComputedTiming().endTime ?? 0))), 0);
    // um temporizador só, para a abertura que não foi pulada; parado, nada roda
    window.setTimeout(() => { if (!encerrado && estado.indice === agora && estado.fase === "abrindo") mostrarAcoes(); }, Math.min(t.total, fim));
  }

  function seguir(): void {
    const p = proximo(estado, fila.length);
    if (p === null) { fechar(); return; }
    estado = p;
    montar();
  }

  const teclas = (e: KeyboardEvent): void => {
    if (!raiz.isConnected) return;
    if (e.key === "Escape") { e.preventDefault(); e.stopPropagation(); fechar(); return; }
    if (e.key === "Tab") { // o foco não sai do diálogo
      const focaveis = [...raiz.querySelectorAll<HTMLElement>("button:not([disabled]):not([tabindex='-1'])")];
      if (focaveis.length === 0) return;
      const k = focaveis.indexOf(document.activeElement as HTMLElement);
      e.preventDefault();
      focaveis[(k + (e.shiftKey ? -1 : 1) + focaveis.length) % focaveis.length]!.focus();
    }
    if (["ArrowLeft", "ArrowRight", "ArrowUp", "ArrowDown", "PageUp", "PageDown"].includes(e.key)) e.stopPropagation();
  };
  window.addEventListener("keydown", teclas, true);
  for (const ev of ["wheel", "pointerdown", "click"] as const) raiz.addEventListener(ev, (e) => e.stopPropagation(), { passive: true });

  function fechar(): void {
    if (encerrado) return;
    encerrado = true;
    pararAnimacoes(false);
    window.removeEventListener("keydown", teclas, true);
    raiz.remove();
    antes?.focus();
    opcoes.aoFechar();
  }

  queueMicrotask(() => { if (!encerrado) montar(); }); // quem chama põe o elemento na tela antes: o foco precisa do nó conectado
  return { elemento: raiz, fechar };
}


export interface LigacaoDoEmbrulho extends Pick<LigacaoDoAtelie, "mudo" | "leve" | "carta" | "nomeDaInsignia"> {
  /** A pessoa clicou para abrir (vale mesmo na live). */
  readonly pedido?: boolean;
  aoFechar(): void;
}

/** Os embrulhos do perfil próprio, ligados ao armazém (vistos e Usar vão ao relay por ele). Nulo = não há o que abrir, ou a live pede sossego. */
export function embrulhosDoArmazem(armazem: ArmazemDoPerfil, l: LigacaoDoEmbrulho): EmbrulhosAbertos | null {
  const inicial = dadosDoArmazem(armazem, l);
  if (inicial === null || !armazem.podeAtelie()) return null;
  const modo = armazem.modoDoApp();
  return abrirEmbrulhos({
    fila: filaDeEmbrulhos(inicial.atelie.novos, inicial.atelie.catalogo),
    ...(l.pedido === undefined ? {} : { pedido: l.pedido }),
    transmitindo: modo.transmitindo, foco: modo.foco,
    dados: () => { const d = dadosDoArmazem(armazem, l) ?? inicial; return { pessoa: d.pessoa, carta: d.carta, cor: d.visual.cor }; },
    leve: l.leve, mudo: l.mudo,
    vistos: (itens) => { void armazem.atelie({ acao: "vistos", itens }); },
    usar: async (e) => {
      const d = dadosDoArmazem(armazem, l) ?? inicial;
      const alvo = comPeca({ visual: d.visual, nome: d.atelie.nome }, e.lugar, e.valor);
      const ok = e.lugar === "fonte" || e.lugar === "efeito" || e.lugar === "placa" ? await armazem.atelie(acaoDoNome(alvo.nome)) : await armazem.personalizar(alvo.visual as Parameters<ArmazemDoPerfil["personalizar"]>[0]);
      return ok ? null : (armazem.estado().erro || "Não consegui agora. Tente de novo.");
    },
    aoFechar: l.aoFechar,
  });
}

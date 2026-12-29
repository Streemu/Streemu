// A barra de controles de uma peça (CONTRATO-INTERFACE 3.22): a mesma embaixo de cada vídeo no palco e na faixa solta da tela cheia e da janela pequena (`palco-controles`).
// Nenhum menu nem lista da página: o que cairia sobre o vídeo não apareceria (o de emotes é uma janelinha do app). Quando a barra é estreita, o "Mais" troca o conteúdo da própria linha.

import { com, el } from "../dom";
import { icone } from "../icones";
import { ErroDaPonte } from "../ponte";
import type { Modulo } from "../modulo";
import {
  COPIAR_LINK_DA_LIVE, DICA_DO_LINK, NOMES_DA_QUALIDADE, PASSO_DO_VOLUME, assistindo, criarEnvioPorQuadro, criarVolumeLocal, limitarVolume, mostraLinkDaLive, tempoNoAr,
  type EstadoDoPalcoWeb, type LiveDoPalco, type PessoaNoPalco,
} from "./palco-modelo";
import { criarImagens } from "./cinema-modelo";
import { inicialDe } from "./transmitir.modelo";
import { criarCampoDeReagir } from "./palco-reagir";
import { campoNoEstadoNovo } from "./reacoes-modelo";

export const escrever = (no: HTMLElement, texto: string): void => { if (no.textContent !== texto) no.textContent = texto; };
export const atributo = (no: Element, nome: string, valor: string): void => { if (no.getAttribute(nome) !== valor) no.setAttribute(nome, valor); };

// ---------------------------------------------------------------- pedidos (os mesmos no palco e na faixa)

/** Um pouco mais que o prazo do app: quem desiste primeiro é ele, fechando o menu. */
const PRAZO_DO_MENU_MS = 330_000;

export interface Comandos {
  /** Falso = o app recusou (a frase já foi mostrada). */
  agir(acao: string, dados?: object): Promise<boolean>;
  mudo(id: string): void;
  volume(id: string, valor: number, arrastando?: boolean): number;
  soltarVolume(id: string): void;
  /** O volume a mostrar: o que a pessoa acabou de escolher, até o app confirmar. */
  volumeDe(live: LiveDoPalco): number;
  /** Nulo = foi; senão a frase da recusa, que fica junto do campo (e não no topo, como as outras). */
  reagir(id: string, texto: string): Promise<string | null>;
  /** O menu de emotes, por cima do vídeo (uma janelinha do app). Nulo = fechou sem escolher. */
  emotes(id: string, ancora: DOMRect): Promise<string | null>;
  /** O campo de reagir abriu: o botão deixa de ser novidade. */
  abriuReagir(id: string): void;
}

export function criarComandos(armazem: Modulo<EstadoDoPalcoWeb>, falhou: (frase: string, id: string | null) => void): Comandos {
  const locais = criarVolumeLocal();
  const agir = async (acao: string, dados: object = {}): Promise<boolean> => {
    falhou("", null);
    try {
      await armazem.acao(acao, dados);
      return true;
    } catch (e) {
      const { id, valor } = dados as { id?: string; valor?: number };
      if (acao === "volume" && id !== undefined && valor !== undefined) locais.recusado(id, valor);
      falhou(e instanceof ErroDaPonte ? e.frase : "Não consegui falar com o app. Tente de novo.", id ?? null);
      return false;
    }
  };
  const volumes = criarEnvioPorQuadro<number>((f) => requestAnimationFrame(f), (id, valor) => void agir("volume", { id, valor }));
  return {
    agir,
    mudo: (id) => void agir("mudo", { id }),
    async reagir(id, texto) {
      try { await armazem.acao("reagir", { id, texto }); return null; }
      catch (e) { return e instanceof ErroDaPonte ? e.frase : "Não consegui falar com o app. Tente de novo."; }
    },
    async emotes(id, a) {
      const dados = { id, x: Math.round(a.x), y: Math.round(a.y), largura: Math.round(a.width), altura: Math.round(a.height) };
      try { return (await armazem.acao<{ emote: string | null }>("emotes", dados, { prazoMs: PRAZO_DO_MENU_MS })).emote; }
      catch { return null; }
    },
    // sem frase se falhar: a novidade só fica à vista mais um pouco
    abriuReagir: (id) => void armazem.acao("abriuReagir", { id }).catch(() => {}),
    volume(id, valor, arrastando = false) {
      const v = locais.mexer(id, valor, performance.now(), arrastando);
      volumes.pedir(id, v);
      return v;
    },
    soltarVolume: (id) => locais.soltar(id, performance.now()),
    volumeDe: (l) => locais.mostrar(l.id, l.volume, performance.now()),
  };
}

// ---------------------------------------------------------------- imagens

export interface Fotos {
  /** O avatar com a inicial até a foto da chave chegar. */
  avatar(pessoa: PessoaNoPalco): HTMLElement;
}

export function criarFotos(armazem: Modulo<EstadoDoPalcoWeb>): Fotos {
  const imagem = criarImagens((chave) => armazem.acao<{ imagem: string | null }>("imagem", { chave }).then((r) => r.imagem));
  return {
    avatar(p) {
      const no = com(el("span", "pl-avatar", inicialDe(p.nome)), { "aria-hidden": "true" });
      if (p.foto !== null) void imagem(p.foto).then((url) => { if (url !== null) no.replaceChildren(com(el("img", ""), { src: url, alt: "" })); });
      return no;
    },
  };
}

// ---------------------------------------------------------------- ícones que só o palco usa (mesmo traço de icones.ts)

const DESENHOS = {
  cheia: ["M4 9 V4 H9", "M15 4 H20 V9", "M20 15 V20 H15", "M9 20 H4 V15"],
  sairCheia: ["M9 4 V9 H4", "M20 9 H15 V4", "M15 20 V15 H20", "M4 15 H9 V20"],
  pequena: ["M3 5 H21 V19 H3 Z", "M12 12 H18 V16 H12 Z"],
  focar: ["M3 4 H16 V20 H3 Z", "M19 4 H21 V9 H19 Z", "M19 12 H21 V20 H19 Z"],
  fixar: ["M9 4 H15 L14 11 L17 14 H7 L10 11 Z", "M12 14 V21"],
} as const;

function desenho(nome: keyof typeof DESENHOS): SVGSVGElement {
  const svg = icone("janela"); // o mesmo SVG (traço, cor, acessibilidade), só com outros caminhos
  svg.replaceChildren(...DESENHOS[nome].map((d) => {
    const p = document.createElementNS("http://www.w3.org/2000/svg", "path");
    p.setAttribute("d", d);
    return p;
  }));
  return svg;
}

// Dica sem `title`: o balão nativo abre numa janela própria, em cima do vídeo. A nossa aparece no texto da própria barra.
function comDica(no: HTMLElement, texto: string): void {
  atributo(no, "aria-label", texto);
  no.dataset["dica"] = texto;
}

function botaoDeIcone(classe: string, rotulo: string, figura: Node, aoClicar: () => void): HTMLButtonElement {
  const b = com(el("button", `pl-btn ${classe}`, undefined, [figura]), { type: "button" });
  comDica(b, rotulo);
  b.addEventListener("click", aoClicar);
  return b;
}

// ---------------------------------------------------------------- a barra

export interface ContextoDaBarra {
  /** Só a grande do Foco e da Janelinha. */
  readonly focado: boolean;
  readonly fixado: boolean;
  /** Com uma live só (ou na faixa solta) não há o que focar nem fixar. */
  readonly podeFocar: boolean;
  readonly telaCheia: boolean;
  readonly atalhoPequena: string | null;
  /** As mensagens sobre os vídeos estão à vista (o olho do campo de reagir). */
  readonly mostrarReacoes: boolean;
  readonly animarEmotes: boolean;
}

export interface AcoesDaBarra {
  focar(id: string): void;
  fixar(id: string): void;
  /** O botão Reagir: quem hospeda a barra decide se o campo abre aqui (`barra.reagir`) ou na faixa solta. */
  reagir(id: string): void;
  /** O campo fechou (Esc ou X). Sem isto, o foco volta ao botão Reagir. */
  fechouOCampo?(): void;
  /** Copiar o link da minha live, ou o menu dele (`opcoes`). `botao` é onde o menu do app se apoia. Sem isto (faixa solta), os botões não aparecem. */
  link?(id: string, botao: DOMRect, opcoes: boolean): void;
}

export interface Barra {
  readonly elemento: HTMLElement;
  atualizar(live: LiveDoPalco, ctx: ContextoDaBarra): void;
  /** Redesenha o volume (a roda no vídeo e o arrasto mudam sem estado novo). */
  volume(): void;
  /** Uma frase no lugar do nome, até o mouse ou o foco mexer. */
  avisar(frase: string): void;
  /** Abre o campo de reagir (ou volta o foco a ele), se a live aceita. */
  reagir(): void;
}

const DICA_DE_REAGIR = "Reagir (R)";
const DICA_DE_REAGIR_NOVO = "Reagir (R): mande um emoji ou uma mensagem";

export function criarBarra(comandos: Comandos, fotos: Fotos, acoes: AcoesDaBarra): Barra {
  let atual: LiveDoPalco | null = null;
  let contexto: ContextoDaBarra = { focado: false, fixado: false, podeFocar: false, telaCheia: false, atalhoPequena: null, mostrarReacoes: true, animarEmotes: true };
  let sobre: HTMLElement | null = null;
  const id = (): string => atual?.id ?? "";

  const mudo = botaoDeIcone("pl-mudo", "Silenciar", icone("som"), () => comandos.mudo(id()));
  const deslizante = com(el("input", "pl-vol"), { type: "range", min: "0", max: "100", step: "1", "aria-label": "Volume" });
  const aoVolume = (arrastando: boolean): void => { comandos.volume(id(), Number(deslizante.value), arrastando); volume(); };
  deslizante.addEventListener("input", () => aoVolume(true));
  deslizante.addEventListener("change", () => { aoVolume(false); comandos.soltarVolume(id()); });
  // o controle anda de 1 em 1 (mostra 83 como 83); as setas andam o passo do palco
  deslizante.addEventListener("keydown", (e) => {
    const sentido = e.key === "ArrowUp" || e.key === "ArrowRight" ? 1 : e.key === "ArrowDown" || e.key === "ArrowLeft" ? -1 : 0;
    if (sentido === 0 || e.ctrlKey || e.metaKey || e.altKey || atual === null) return;
    e.preventDefault();
    comandos.volume(atual.id, comandos.volumeDe(atual) + sentido * PASSO_DO_VOLUME);
    volume();
  });

  const nome = el("span", "pl-nome nome");
  const jogo = el("span", "pl-jogo");
  const tempo = el("span", "pl-tempo");
  const anunciada = el("span", "pl-anunciada");
  const frase = com(el("span", "pl-frase"), { "aria-hidden": "true" });
  const info = el("div", "pl-info", undefined, [nome, jogo, tempo, anunciada, frase]);

  const ponto = com(el("span", "pl-ponto"), { "aria-hidden": "true" });
  const nivel = el("span", "pl-nivel");
  const qualidade = com(el("button", "pl-btn pl-qual", undefined, [ponto, nivel]), { type: "button" });
  qualidade.addEventListener("click", () => mostrarDica(qualidade));

  const quem = com(el("button", "pl-quem"), { type: "button" });
  quem.addEventListener("click", () => mostrarDica(quem));

  const focar = botaoDeIcone("pl-focar", "Destacar esta live", desenho("focar"), () => acoes.focar(id()));
  const fixar = botaoDeIcone("pl-fixar", "Fixar em destaque", desenho("fixar"), () => acoes.fixar(id()));
  const pequena = botaoDeIcone("pl-pequena", "Janela pequena", desenho("pequena"), () => void comandos.agir("pequena", { id: id() }));
  const consertar = botaoDeIcone("pl-consertar", "Travou? Tentar consertar", icone("atualizar"), () => void comandos.agir("consertar", { id: id() }));
  const denunciar = botaoDeIcone("pl-denunciar", "Denunciar esta live", icone("problema"), () => void comandos.agir("denunciar", { id: id() }));
  const parar = botaoDeIcone("pl-parar", "Parar de assistir", icone("falha"), () => void comandos.agir("parar", { id: id() }));
  const extra = el("div", "pl-extra", undefined, [focar, fixar, pequena, consertar, denunciar]);

  const copiarLink = com(el("button", "pl-btn pl-link-copiar", undefined, [el("span", "pl-link-longo", COPIAR_LINK_DA_LIVE), el("span", "pl-link-curto", "Copiar link")]), { type: "button" });
  comDica(copiarLink, DICA_DO_LINK);
  atributo(copiarLink, "aria-label", `${COPIAR_LINK_DA_LIVE}. ${DICA_DO_LINK}`);
  copiarLink.addEventListener("click", () => acoes.link?.(id(), copiarLink.getBoundingClientRect(), false));
  const opcoesDoLink = botaoDeIcone("pl-link-opcoes", "Opções do link: cancelar", icone("mais"), () => acoes.link?.(id(), opcoesDoLink.getBoundingClientRect(), true));
  opcoesDoLink.setAttribute("aria-haspopup", "menu");
  const link = el("div", "pl-link", undefined, [copiarLink, opcoesDoLink]);
  link.hidden = true;

  const cheia = botaoDeIcone("pl-cheia", "Tela cheia (F)", desenho("cheia"), () => void comandos.agir("telaCheia", { id: id() }));
  const mais = botaoDeIcone("pl-mais", "Mais controles", icone("mais"), () => {
    const aberta = elemento.classList.toggle("aberta");
    atributo(mais, "aria-expanded", String(aberta));
  });
  mais.setAttribute("aria-expanded", "false");

  const botaoReagir = botaoDeIcone("pl-btn-reagir", DICA_DE_REAGIR, icone("reagir"), () => acoes.reagir(id()));
  botaoReagir.setAttribute("aria-expanded", "false");
  botaoReagir.hidden = true;
  const campo = criarCampoDeReagir({
    enviar: (texto) => comandos.reagir(id(), texto),
    mostrarReacoes: (ligado) => void comandos.agir("mostrarReacoes", { ligado }),
    escolherEmote: (ancora) => comandos.emotes(id(), ancora),
    fechou: () => { fecharCampo(); if (acoes.fechouOCampo) acoes.fechouOCampo(); else botaoReagir.focus(); },
  });

  const elemento = com(el("div", "pl-barra", undefined, [mudo, deslizante, info, qualidade, quem, extra, link, botaoReagir, cheia, mais, parar, campo.elemento]), { role: "group" });
  if (typeof ResizeObserver !== "undefined") new ResizeObserver(() => { if (campo.aberto()) campo.ajustar(elemento.clientWidth); }).observe(elemento);

  function fecharCampo(limpar = false): void {
    campo.fechar(limpar);
    elemento.classList.remove("reagindo");
    botaoReagir.setAttribute("aria-expanded", "false");
  }

  function reagir(): void {
    if (atual?.reacoes !== true) return;
    elemento.classList.remove("aberta");
    mais.setAttribute("aria-expanded", "false");
    elemento.classList.add("reagindo");
    botaoReagir.setAttribute("aria-expanded", "true");
    campo.abrir();
    if (atual.reagirNovo) comandos.abriuReagir(atual.id);
    campo.ajustar(elemento.clientWidth);
  }

  let fraseDoApp: string | null = null;

  function mostrarDica(alvo: Element | null): void {
    sobre = alvo?.closest<HTMLElement>("[data-dica]") ?? null;
    const texto = sobre?.dataset["dica"] ?? "";
    info.classList.toggle("com-frase", texto !== "");
    escrever(frase, texto);
  }
  elemento.addEventListener("pointerover", (e) => mostrarDica(e.target as Element));
  elemento.addEventListener("pointerleave", () => mostrarDica(null));
  elemento.addEventListener("focusin", (e) => mostrarDica(e.target as Element));
  elemento.addEventListener("focusout", () => mostrarDica(null));

  function volume(): void {
    if (atual === null) return;
    const v = limitarVolume(comandos.volumeDe(atual));
    if (document.activeElement !== deslizante || deslizante.value !== String(v)) deslizante.value = String(v);
    atributo(deslizante, "aria-valuetext", atual.mudo ? "mudo" : `${v}%`);
    deslizante.dataset["dica"] = atual.mudo ? "Mudo" : `Volume ${v}%`;
    if (sobre === deslizante) mostrarDica(deslizante);
    elemento.classList.toggle("muda", atual.mudo);
  }

  function atualizar(live: LiveDoPalco, ctx: ContextoDaBarra): void {
    const mudouMudo = atual === null || atual.mudo !== live.mudo;
    const mudouDeSaida = contexto.telaCheia !== ctx.telaCheia;
    const noCampo = campoNoEstadoNovo(atual?.id ?? null, live.id);
    if (noCampo === "limpar") fecharCampo(true);
    atual = live;
    contexto = ctx;
    botaoReagir.hidden = !live.reacoes;
    elemento.classList.toggle("com-reagir", live.reacoes);
    botaoReagir.classList.toggle("novo", live.reagirNovo);
    comDica(botaoReagir, live.reagirNovo ? DICA_DE_REAGIR_NOVO : DICA_DE_REAGIR);
    campo.mensagensAVista(ctx.mostrarReacoes);
    campo.animarEmotes(ctx.animarEmotes);
    atributo(elemento, "aria-label", live.previa ? "Controles da sua prévia" : `Controles da live de ${live.nome}`);
    if (mudouMudo) {
      mudo.replaceChildren(icone(live.mudo ? "semSom" : "som"));
      const rotulo = live.mudo ? "Ativar o som (M)" : "Silenciar (M)";
      comDica(mudo, rotulo);
    }
    mudo.hidden = deslizante.hidden = live.previa; // a prévia não tem som
    link.hidden = !mostraLinkDaLive(live, acoes.link !== undefined);
    volume();
    escrever(nome, live.previa ? "Sua prévia" : live.nome);
    if (live.cor === null || live.previa) delete nome.dataset["cor"];
    else atributo(nome, "data-cor", live.cor);
    escrever(anunciada, live.anunciada ?? "");
    escrever(jogo, live.jogo);
    escrever(tempo, tempoNoAr(live.desde, Date.now()));
    if (sobre !== null) mostrarDica(sobre);

    qualidade.hidden = live.qualidade === null;
    if (live.qualidade !== null) {
      atributo(qualidade, "data-nivel", live.qualidade.nivel);
      escrever(nivel, NOMES_DA_QUALIDADE[live.qualidade.nivel]);
      comDica(qualidade, live.qualidade.frase);
      atributo(qualidade, "aria-label", `Qualidade: ${NOMES_DA_QUALIDADE[live.qualidade.nivel]}. ${live.qualidade.frase}`);
    }

    const chave = JSON.stringify(live.quem);
    if (quem.dataset["chave"] !== chave) {
      quem.dataset["chave"] = chave;
      const resto = live.quem.length - 3;
      quem.replaceChildren(...live.quem.slice(0, 3).map((p) => fotos.avatar(p)), ...(resto > 0 ? [el("span", "pl-resto", `+${resto}`)] : []));
      comDica(quem, assistindo(live.quem));
      quem.hidden = live.quem.length === 0;
    }

    focar.hidden = fixar.hidden = !ctx.podeFocar;
    atributo(focar, "aria-pressed", String(ctx.focado));
    atributo(fixar, "aria-pressed", String(ctx.fixado));
    const rotuloFixar = ctx.fixado ? "Soltar o destaque fixo" : "Fixar em destaque";
    comDica(fixar, rotuloFixar);
    const atalho = ctx.atalhoPequena === null ? "" : ` (${ctx.atalhoPequena})`;
    const rotuloPequena = `${live.pequena ? "Voltar ao tamanho normal" : "Janela pequena"}${atalho}`;
    comDica(pequena, rotuloPequena);
    consertar.hidden = !live.podeConsertar;
    denunciar.hidden = !live.podeDenunciar;
    const rotuloParar = live.previa ? "Fechar a prévia" : "Parar de assistir";
    comDica(parar, rotuloParar);
    // com o vídeo à vista a frase do app (o resultado do conserto) não tem "lugar do vídeo" onde aparecer: vai na barra
    const doApp = live.estado === "tocando" ? live.frase : null;
    if (doApp !== null && doApp !== fraseDoApp) avisar(doApp);
    // a frase do app acabou e ainda é ela que está na tela: nome, jogo e tempo voltam sozinhos
    else if (doApp === null && fraseDoApp !== null && sobre === null && frase.textContent === fraseDoApp) mostrarDica(null);
    fraseDoApp = doApp;
    if (mudouDeSaida) {
      cheia.replaceChildren(desenho(ctx.telaCheia ? "sairCheia" : "cheia"));
      const rotulo = ctx.telaCheia ? "Sair da tela cheia (Esc)" : "Tela cheia (F)";
      comDica(cheia, rotulo);
    }
  }

  function avisar(texto: string): void {
    sobre = null;
    info.classList.add("com-frase");
    escrever(frase, texto);
  }

  return { elemento, atualizar, volume, avisar, reagir };
}

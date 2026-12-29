// O campo de reagir na própria linha da barra (spec 041): o menu de emotes da Mumu, emojis de um clique, texto, enviar, mostrar/esconder as mensagens e fechar. Nada da página abre
// sobre o vídeo: o menu é uma janelinha do app (`palco.emotes`).
// Os nós são criados uma vez e nunca refeitos: a barra se redesenha a cada estado do palco, e o texto digitado e o foco ficam.

import { com, el } from "../dom";
import { icone } from "../icones";
import { aoMudarCatalogo } from "./emotes-modelo";
import { animarComOMouse, escolherEmote, ROTULO_DOS_EMOTES, vestirBotaoDosEmotes } from "./reacoes-emotes";
import { cabeOBotaoDosEmotes, DICA_DOS_EMOJIS, EMOJIS_RAPIDOS, limitarTexto, quantosEmojis, textoParaEnviar } from "./reacoes-modelo";

export interface PedidosDoCampo {
  /** Nulo = foi; senão a frase da recusa (o texto continua no campo). */
  enviar(texto: string): Promise<string | null>;
  mostrarReacoes(ligado: boolean): void;
  /** Abre o menu de emotes junto do botão. Nulo = fechou sem escolher. */
  escolherEmote(ancora: DOMRect): Promise<string | null>;
  /** O Esc e o X: a barra volta ao normal. */
  fechou(): void;
}

export interface CampoDeReagir {
  readonly elemento: HTMLElement;
  abrir(): void;
  aberto(): boolean;
  /** `limpar`: a barra passou a ser de outra live. */
  fechar(limpar?: boolean): void;
  mensagensAVista(ligado: boolean): void;
  /** Os emotes se mexem sob o mouse. */
  animarEmotes(ligado: boolean): void;
  ajustar(largura: number): void;
}

export function criarCampoDeReagir(pedidos: PedidosDoCampo): CampoDeReagir {
  const campo = com(el("input", "pl-reagir-campo"), {
    type: "text", placeholder: "Mensagem", "aria-label": "Mensagem para a live", "aria-description": DICA_DOS_EMOJIS, autocomplete: "off", enterkeyhint: "send",
  }) as HTMLInputElement;
  const dica = com(el("span", "pl-reagir-dica", DICA_DOS_EMOJIS), { "aria-hidden": "true" });
  const erro = com(el("span", "pl-reagir-erro"), { role: "alert" });
  let mandando = false;
  let prazoDoErro = 0;
  let visiveis = true;
  let animar = false;

  // o clique num botão não tira o foco do campo: a pessoa segue escrevendo (e a faixa solta não some no meio)
  function botao(classe: string, rotulo: string, filho: Node, aoClicar: () => void): HTMLButtonElement {
    const b = com(el("button", `pl-btn ${classe}`, undefined, [filho]), { type: "button", "aria-label": rotulo, "data-dica": rotulo });
    b.addEventListener("mousedown", (e) => e.preventDefault());
    b.addEventListener("click", aoClicar);
    animarComOMouse(b, () => b.querySelector<HTMLImageElement>("img.emote"), () => animar);
    return b;
  }

  async function mandar(texto: string): Promise<boolean> {
    erro.textContent = "";
    const frase = await pedidos.enviar(texto);
    if (frase !== null) {
      erro.textContent = frase;
      // na barra estreita a recusa toma o lugar dos emojis: quem só clica neles não teria como trazê-los de volta
      clearTimeout(prazoDoErro);
      prazoDoErro = window.setTimeout(() => { erro.textContent = ""; }, 4000);
    }
    return frase === null;
  }

  async function enviarDoCampo(): Promise<void> {
    const escrito = campo.value;
    const texto = textoParaEnviar(escrito);
    if (texto === "" || mandando) return; // um Enter repetido não manda duas vezes
    mandando = true;
    try {
      // só apaga o que foi mandado: o que a pessoa escreveu enquanto o app respondia fica
      if (await mandar(texto) && campo.value === escrito) campo.value = "";
    } finally { mandando = false; }
  }

  const emojis = EMOJIS_RAPIDOS.map((e) => botao("pl-emoji", e, el("span", "", e), () => void mandar(e)));
  const abrirEmotes = com(botao("pl-emotes", ROTULO_DOS_EMOTES, el("span", "emt-vazio"), () => {
    erro.textContent = "";
    void pedidos.escolherEmote(abrirEmotes.getBoundingClientRect()).then((id) => {
      if (id === null || elemento.hidden) return; // a barra passou a ser de outra live enquanto o menu estava aberto
      campo.focus();
      escolherEmote(campo, id, (texto) => void mandar(texto));
    });
  }), { "aria-haspopup": "dialog" });
  vestirBotaoDosEmotes(abrirEmotes);
  aoMudarCatalogo(() => vestirBotaoDosEmotes(abrirEmotes)); // o campo vive o tempo da página
  const faixa = el("div", "pl-emojis", undefined, emojis);
  const enviar = botao("pl-enviar", "Enviar", icone("mandar"), () => void enviarDoCampo());
  const olho = botao("pl-olho", "Esconder as mensagens dos vídeos", icone("olho"), () => {
    mensagensAVista(!visiveis);
    pedidos.mostrarReacoes(visiveis);
  });
  const fechar = botao("pl-fechar-reagir", "Fechar (Esc)", icone("falha"), () => pedidos.fechou());

  const elemento = com(el("div", "pl-reagir", undefined, [abrirEmotes, faixa, campo, enviar, erro, dica, olho, fechar]), { role: "group", "aria-label": "Reagir" });
  elemento.hidden = true;

  campo.addEventListener("input", (e) => {
    erro.textContent = "";
    if ((e as InputEvent).isComposing) return; // acento ou emoji sendo composto: cortar aqui quebraria a composição
    const curto = limitarTexto(campo.value);
    if (curto !== campo.value) campo.value = curto;
  });
  // as teclas do palco (M, F, R, setas, espaço, Esc) não agem na live enquanto o foco está aqui
  elemento.addEventListener("keydown", (e) => {
    e.stopPropagation();
    if (e.key === "Escape") { e.preventDefault(); pedidos.fechou(); }
    else if (e.key === "Enter" && e.target === campo && !e.isComposing) { e.preventDefault(); void enviarDoCampo(); }
  });
  function mostrarDica(alvo: EventTarget | null): void {
    const sobre = alvo instanceof Element ? alvo.closest<HTMLElement>(".pl-emotes, .pl-enviar, .pl-olho, .pl-fechar-reagir") : null;
    dica.textContent = sobre?.dataset["dica"] ?? DICA_DOS_EMOJIS;
  }
  elemento.addEventListener("pointerover", (e) => mostrarDica(e.target));
  elemento.addEventListener("focusin", (e) => mostrarDica(e.target));

  function ajustar(largura: number): void {
    const n = quantosEmojis(largura);
    abrirEmotes.hidden = !cabeOBotaoDosEmotes(largura);
    emojis.forEach((b, i) => { b.hidden = i >= n; });
  }

  function mensagensAVista(ligado: boolean): void {
    visiveis = ligado;
    const rotulo = ligado ? "Esconder as mensagens dos vídeos" : "Mostrar as mensagens dos vídeos";
    if (olho.dataset["dica"] === rotulo) return;
    olho.dataset["dica"] = rotulo;
    olho.setAttribute("aria-label", rotulo);
    olho.replaceChildren(icone(ligado ? "olho" : "olhoCortado"));
  }

  return {
    elemento,
    abrir() {
      elemento.hidden = false;
      campo.focus();
    },
    aberto: () => !elemento.hidden,
    fechar(limpar = false) {
      elemento.hidden = true;
      erro.textContent = "";
      if (limpar) campo.value = "";
    },
    mensagensAVista,
    animarEmotes(ligado) { animar = ligado; },
    ajustar,
  };
}

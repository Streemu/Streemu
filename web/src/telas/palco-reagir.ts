// O campo de reagir na própria linha da barra (spec 041): emojis de um clique, texto, enviar, mostrar/esconder as mensagens e fechar. Nada abre sobre o vídeo.
// Os nós são criados uma vez e nunca refeitos: a barra se redesenha a cada estado do palco, e o texto digitado e o foco ficam.

import { com, el } from "../dom";
import { icone } from "../icones";
import { DICA_DOS_EMOJIS, EMOJIS_RAPIDOS, limitarTexto, quantosEmojis, textoParaEnviar } from "./reacoes-modelo";

export interface PedidosDoCampo {
  /** Nulo = foi; senão a frase da recusa (o texto continua no campo). */
  enviar(texto: string): Promise<string | null>;
  mostrarReacoes(ligado: boolean): void;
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
  ajustar(largura: number): void;
}

export function criarCampoDeReagir(pedidos: PedidosDoCampo): CampoDeReagir {
  const campo = com(el("input", "pl-reagir-campo"), {
    type: "text", placeholder: "Mande uma mensagem", "aria-label": "Mensagem para a live", "aria-description": DICA_DOS_EMOJIS, autocomplete: "off", enterkeyhint: "send",
  }) as HTMLInputElement;
  const dica = com(el("span", "pl-reagir-dica", DICA_DOS_EMOJIS), { "aria-hidden": "true" });
  const erro = com(el("span", "pl-reagir-erro"), { role: "alert" });
  let mandando = false;
  let visiveis = true;

  // o clique num botão não tira o foco do campo: a pessoa segue escrevendo (e a faixa solta não some no meio)
  function botao(classe: string, rotulo: string, filho: Node, aoClicar: () => void): HTMLButtonElement {
    const b = com(el("button", `pl-btn ${classe}`, undefined, [filho]), { type: "button", "aria-label": rotulo, "data-dica": rotulo });
    b.addEventListener("mousedown", (e) => e.preventDefault());
    b.addEventListener("click", aoClicar);
    return b;
  }

  async function mandar(texto: string): Promise<boolean> {
    erro.textContent = "";
    const frase = await pedidos.enviar(texto);
    if (frase !== null) erro.textContent = frase;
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
  const enviar = botao("pl-enviar", "Enviar", icone("mandar"), () => void enviarDoCampo());
  const olho = botao("pl-olho", "Esconder as mensagens dos vídeos", icone("olho"), () => {
    mensagensAVista(!visiveis);
    pedidos.mostrarReacoes(visiveis);
  });
  const fechar = botao("pl-fechar-reagir", "Fechar (Esc)", icone("falha"), () => pedidos.fechou());

  const elemento = com(el("div", "pl-reagir", undefined, [el("div", "pl-emojis", undefined, emojis), campo, enviar, erro, dica, olho, fechar]), { role: "group", "aria-label": "Reagir" });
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
  const mostrarDica = (alvo: EventTarget | null): void => {
    dica.textContent = (alvo instanceof Element ? alvo.closest<HTMLElement>(".pl-enviar, .pl-olho, .pl-fechar-reagir")?.dataset["dica"] : undefined) ?? DICA_DOS_EMOJIS;
  };
  elemento.addEventListener("pointerover", (e) => mostrarDica(e.target));
  elemento.addEventListener("focusin", (e) => mostrarDica(e.target));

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
    ajustar(largura) {
      const n = quantosEmojis(largura);
      emojis.forEach((b, i) => { b.hidden = i >= n; });
    },
  };
}

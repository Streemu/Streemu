// "Conversa da live" em Sua transmissão (spec 041, módulo `reacoes`): o que chegou, o campo para responder, silenciar e os dois interruptores. A página só mostra e pede.
// Todo texto de pessoa entra por `textContent`. A lista é por chave (`n`): um estado novo não recria o que já está na tela nem tira a rolagem de quem subiu para reler.

import "./reacoes-conversa.css";
import { com, el } from "../dom";
import type { Modulo } from "../modulo";
import { ErroDaPonte } from "../ponte";
import { cartao } from "./base";
import { ANIMAR_NA_CHEGADA_MS, aoMudarCatalogo, pedirImagensDoMenu } from "./emotes-modelo";
import { criarMenuDeEmotes } from "./reacoes-menu";
import { animarComOMouse, animarEmote, escolherEmote, escreverComEmotes, pararEmote, ROTULO_DOS_EMOTES, vestirBotaoDosEmotes } from "./reacoes-emotes";
import {
  DICA_DOS_EMOJIS, fraseDeConversaVazia, limitarTexto, partirEmEmotes, semSoltarDoFim, textoParaEnviar, type EstadoDasReacoes, type MensagemDaConversa,
} from "./reacoes-modelo";

export interface Conversa {
  readonly elemento: HTMLElement;
  abrir(): Promise<void>;
  desmontar(): void;
}

interface Linha { readonly no: HTMLElement; readonly nome: HTMLElement; readonly texto: HTMLElement; readonly vezes: HTMLElement; readonly calar: HTMLButtonElement; escrito: string | null; quando: number }

export function criarConversa(armazem: Modulo<EstadoDasReacoes>): Conversa {
  const linhas = new Map<number, Linha>();
  const lista = com(el("div", "rc-lista"), { role: "log", "aria-label": "Mensagens da live", tabindex: "0" });
  const vazio = el("p", "t-apoio rc-vazio", "");
  const fora = el("p", "t-nota rc-fora", "");
  const erro = com(el("p", "rc-erro"), { role: "alert" });
  const campo = com(el("input", "campo rc-campo"), { type: "text", "aria-label": "Responder na live", "aria-description": DICA_DOS_EMOJIS, autocomplete: "off", enterkeyhint: "send" }) as HTMLInputElement;
  const enviar = com(el("button", "botao", "Enviar"), { type: "button" });
  let animar = false;
  const emotesDe = (no: HTMLElement): NodeListOf<HTMLImageElement> => no.querySelectorAll<HTMLImageElement>("img.emote");
  const emotes = criarMenuDeEmotes({
    aoEscolher: (id) => {
      mostrarEmotes(false);
      campo.focus();
      erro.hidden = true;
      escolherEmote(campo, id, (texto) => void agir("enviar", { texto }));
    },
    aoFechar: () => { mostrarEmotes(false); campo.focus(); },
  });
  emotes.elemento.classList.add("emt-suspenso");
  emotes.elemento.hidden = true;
  const trocar = com(el("button", "rc-trocar"), { type: "button", "aria-label": ROTULO_DOS_EMOTES, title: ROTULO_DOS_EMOTES, "aria-haspopup": "dialog", "aria-expanded": "false" });
  vestirBotaoDosEmotes(trocar);
  trocar.addEventListener("mousedown", (e) => e.preventDefault()); // o clique não tira o foco do campo
  trocar.addEventListener("click", () => mostrarEmotes(emotes.elemento.hidden));
  animarComOMouse(trocar, () => trocar.querySelector("img"), () => animar);
  const cliqueFora = (e: Event): void => { if (!(e.target instanceof Node && (emotes.elemento.contains(e.target) || trocar.contains(e.target)))) mostrarEmotes(false); };
  const fecharEmotes = (): void => mostrarEmotes(false);
  function mostrarEmotes(aberto: boolean): void {
    if (emotes.elemento.hidden !== aberto) return;
    emotes.elemento.hidden = !aberto;
    trocar.setAttribute("aria-expanded", String(aberto));
    emotes.animar(aberto && animar);
    if (aberto) {
      pedirImagensDoMenu();
      document.addEventListener("pointerdown", cliqueFora, true);
      window.addEventListener("blur", fecharEmotes); // voltou ao jogo: nada fica se mexendo atrás dele
      emotes.focar();
    } else {
      document.removeEventListener("pointerdown", cliqueFora, true);
      window.removeEventListener("blur", fecharEmotes);
    }
  }
  const silenciados = com(el("div", "rc-silenciados"), { role: "group", "aria-label": "Silenciados nesta live" });

  const interruptor = (rotulo: string, acao: "permitir" | "mostrar") => {
    const chave = com(el("button", "interruptor"), { type: "button", role: "switch", "aria-checked": "false", "aria-label": rotulo });
    chave.addEventListener("click", () => {
      const ligado = chave.getAttribute("aria-checked") !== "true";
      chave.setAttribute("aria-checked", String(ligado)); // responde no clique; o app confirma no estado
      void agir(acao, { ligado });
    });
    return { chave, linha: el("div", "linha-opcao", undefined, [el("span", "", rotulo), chave]) };
  };
  const permitir = interruptor("Permitir reações", "permitir");
  const mostrar = interruptor("Mostrar na minha tela", "mostrar");

  const elemento = cartao([el("h2", "t-secao", "Conversa da live"), lista, vazio, el("div", "rc-responder", undefined, [campo, trocar, enviar, emotes.elemento]), erro, silenciados, permitir.linha, mostrar.linha, fora], "rc");
  elemento.hidden = true; // só com a live no ar e o app respondendo
  erro.hidden = true;

  async function agir(acao: string, dados: object): Promise<boolean> {
    erro.hidden = true;
    try {
      await armazem.acao(acao, dados);
      return true;
    } catch (e) {
      erro.textContent = e instanceof ErroDaPonte ? e.frase : "Não consegui falar com o app. Tente de novo.";
      erro.hidden = false;
      if (armazem.estado !== undefined) desenhar(armazem.estado); // desfaz o interruptor adiantado
      return false;
    }
  }

  let mandando = false;
  async function responder(): Promise<void> {
    const escrito = campo.value;
    const texto = textoParaEnviar(escrito);
    if (texto === "" || mandando) return;
    mandando = true;
    try {
      if (await agir("enviar", { texto }) && campo.value === escrito) campo.value = "";
    } finally { mandando = false; }
  }
  enviar.addEventListener("click", () => { void responder(); campo.focus(); });
  campo.addEventListener("keydown", (e) => { if (e.key === "Enter" && !e.isComposing) { e.preventDefault(); void responder(); } });
  campo.addEventListener("input", (e) => {
    erro.hidden = true;
    if ((e as InputEvent).isComposing) return;
    const curto = limitarTexto(campo.value);
    if (curto !== campo.value) campo.value = curto;
  });

  function criarLinha(n: number): Linha {
    const nome = el("strong", "rc-nome", "");
    const texto = el("span", "rc-texto", "");
    const vezes = el("span", "rc-vezes", "");
    const calar = com(el("button", "rc-calar", "Silenciar"), { type: "button", title: "Só nesta live" });
    calar.addEventListener("click", () => {
      campo.focus(); // o botão some: o foco não cai no corpo da página
      void agir("silenciar", { n });
    });
    const no = el("div", "rc-msg", undefined, [el("p", "rc-fala", undefined, [nome, texto, vezes]), calar]);
    no.addEventListener("pointerenter", () => { if (animar) emotesDe(texto).forEach((i) => { pararEmote(i); animarEmote(i); }); });
    no.addEventListener("pointerleave", () => emotesDe(texto).forEach(pararEmote));
    return { no, nome, texto, vezes, calar, escrito: null, quando: 0 };
  }

  const escrever = (no: HTMLElement, t: string): void => { if (no.textContent !== t) no.textContent = t; };

  function desenharLinha(l: Linha, m: MensagemDaConversa): void {
    escrever(l.nome, m.eu ? "Você" : m.nome);
    if (m.cor === null) l.nome.style.removeProperty("--rc-cor");
    else l.nome.style.setProperty("--rc-cor", m.cor);
    if (l.escrito !== m.texto) {
      l.escrito = m.texto;
      emotesDe(l.texto).forEach(pararEmote);
      escreverComEmotes(l.texto, m.texto, m.emotes);
      // grandes só com as imagens: quem ainda mostra o código fica no tamanho do texto
      l.texto.classList.toggle("so-emotes", emotesDe(l.texto).length === partirEmEmotes(m.texto, m.emotes).filter((p) => p.emote !== null).length
        && partirEmEmotes(m.texto, m.emotes).every((p) => p.emote !== null || p.texto.trim() === ""));
    }
    // chegou agora (ou repetiu): os emotes dela se mexem um pouco. Quem abre a tela com a conversa pronta não vê tudo dançar
    if (l.quando !== m.quando) {
      l.quando = m.quando;
      // a conta é feita na hora de desenhar: com a janela coberta o navegador segura o quadro, e as que passaram não dançam todas na volta
      if (animar) requestAnimationFrame(() => {
        const resta = m.quando + ANIMAR_NA_CHEGADA_MS - Date.now();
        if (resta > 0) emotesDe(l.texto).forEach((i) => animarEmote(i, resta));
      });
    }
    escrever(l.vezes, m.vezes > 1 ? `×${m.vezes}` : "");
    l.calar.hidden = m.eu || m.silenciado;
    l.calar.setAttribute("aria-label", `Silenciar ${m.nome}`);
    l.no.classList.toggle("calada", m.silenciado);
  }

  let silenciadosMostrados = "";
  function desenhar(e: EstadoDasReacoes): void {
    elemento.hidden = !e.aoVivo;
    if (animar && !e.animarEmotes) emotesDe(elemento).forEach(pararEmote);
    if (!animar && e.animarEmotes && !emotes.elemento.hidden) emotes.animar(true);
    animar = e.animarEmotes;
    semSoltarDoFim(lista, () => {
      const presentes = new Set(e.mensagens.map((m) => m.n));
      for (const [n, l] of linhas) if (!presentes.has(n)) { emotesDe(l.texto).forEach(pararEmote); l.no.remove(); linhas.delete(n); }
      [...e.mensagens].sort((a, b) => a.n - b.n).forEach((m, i) => {
        let l = linhas.get(m.n);
        if (l === undefined) linhas.set(m.n, (l = criarLinha(m.n)));
        desenharLinha(l, m);
        if (lista.children[i] !== l.no) lista.insertBefore(l.no, lista.children[i] ?? null);
      });
      lista.hidden = e.mensagens.length === 0;
    });
    vazio.hidden = e.mensagens.length > 0;
    escrever(vazio, fraseDeConversaVazia(e));

    campo.disabled = enviar.disabled = trocar.disabled = !e.permitidas;
    if (!e.permitidas || !e.aoVivo) mostrarEmotes(false);
    campo.placeholder = e.permitidas ? "Responder" : "Reações desligadas";
    permitir.chave.setAttribute("aria-checked", String(e.permitidas));
    mostrar.chave.setAttribute("aria-checked", String(e.naMinhaTela));
    fora.hidden = e.foraDaTela === null;
    escrever(fora, e.foraDaTela ?? "");

    const chave = JSON.stringify(e.silenciados);
    silenciados.hidden = e.silenciados.length === 0;
    if (chave !== silenciadosMostrados) {
      silenciadosMostrados = chave;
      silenciados.replaceChildren(...e.silenciados.map((s) => {
        const voltar = com(el("button", "rc-calar", "Voltar a ouvir"), { type: "button", "aria-label": `Voltar a ouvir ${s.nome}` });
        voltar.addEventListener("click", () => { campo.focus(); void agir("dessilenciar", { id: s.id }); });
        return el("span", "rc-silenciado", undefined, [el("span", "", s.nome), voltar]);
      }));
    }
  }

  // catálogo novo ou imagem que chegou: o menu, o botão e as mensagens que ainda mostravam o código se atualizam sem reabrir
  function trocarCatalogo(): void {
    emotes.atualizar();
    vestirBotaoDosEmotes(trocar);
    for (const l of linhas.values()) l.escrito = null;
    if (armazem.estado !== undefined) desenhar(armazem.estado);
  }

  let soltar: (() => void) | null = null;
  let soltarCatalogo: (() => void) | null = null;
  return {
    elemento,
    async abrir() {
      soltar ??= armazem.aoMudar(desenhar);
      soltarCatalogo ??= aoMudarCatalogo(trocarCatalogo);
      trocarCatalogo();
      try {
        desenhar(await armazem.obter());
        lista.scrollTop = lista.scrollHeight; // a primeira leitura pode ter desenhado antes de a lista ter altura
      } catch { elemento.hidden = true; /* sem o módulo (app desligou as reações): o cartão não existe */ }
    },
    desmontar() {
      mostrarEmotes(false);
      soltar?.();
      soltarCatalogo?.();
      soltar = soltarCatalogo = null;
    },
  };
}

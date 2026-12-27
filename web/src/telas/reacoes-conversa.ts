// "Conversa da live" em Sua transmissão (spec 041, módulo `reacoes`): o que chegou, o campo para responder, silenciar e os dois interruptores. A página só mostra e pede.
// Todo texto de pessoa entra por `textContent`. A lista é por chave (`n`): um estado novo não recria o que já está na tela nem tira a rolagem de quem subiu para reler.

import "./reacoes-conversa.css";
import { com, el } from "../dom";
import type { Modulo } from "../modulo";
import { ErroDaPonte } from "../ponte";
import { cartao } from "./base";
import { DICA_DOS_EMOJIS, estaNoFim, fraseDeConversaVazia, limitarTexto, textoParaEnviar, type EstadoDasReacoes, type MensagemDaConversa } from "./reacoes-modelo";

export interface Conversa {
  readonly elemento: HTMLElement;
  abrir(): Promise<void>;
  desmontar(): void;
}

interface Linha { readonly no: HTMLElement; readonly nome: HTMLElement; readonly texto: HTMLElement; readonly vezes: HTMLElement; readonly calar: HTMLButtonElement }

export function criarConversa(armazem: Modulo<EstadoDasReacoes>): Conversa {
  const linhas = new Map<number, Linha>();
  const lista = com(el("div", "rc-lista"), { role: "log", "aria-label": "Mensagens da live", tabindex: "0" });
  const vazio = el("p", "t-apoio rc-vazio", "");
  const fora = el("p", "t-nota rc-fora", "");
  const erro = com(el("p", "rc-erro"), { role: "alert" });
  const campo = com(el("input", "campo rc-campo"), { type: "text", "aria-label": "Responder na live", "aria-description": DICA_DOS_EMOJIS, autocomplete: "off", enterkeyhint: "send" }) as HTMLInputElement;
  const enviar = com(el("button", "botao", "Enviar"), { type: "button" });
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

  const elemento = cartao([el("h2", "t-secao", "Conversa da live"), lista, vazio, el("div", "rc-responder", undefined, [campo, enviar]), erro, silenciados, permitir.linha, mostrar.linha, fora], "rc");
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
    return { no: el("div", "rc-msg", undefined, [el("p", "rc-fala", undefined, [nome, texto, vezes]), calar]), nome, texto, vezes, calar };
  }

  const escrever = (no: HTMLElement, t: string): void => { if (no.textContent !== t) no.textContent = t; };

  function desenharLinha(l: Linha, m: MensagemDaConversa): void {
    escrever(l.nome, m.eu ? "Você" : m.nome);
    if (m.cor === null) l.nome.style.removeProperty("--rc-cor");
    else l.nome.style.setProperty("--rc-cor", m.cor);
    escrever(l.texto, m.texto);
    escrever(l.vezes, m.vezes > 1 ? `×${m.vezes}` : "");
    l.calar.hidden = m.eu || m.silenciado;
    l.calar.setAttribute("aria-label", `Silenciar ${m.nome}`);
    l.no.classList.toggle("calada", m.silenciado);
  }

  let silenciadosMostrados = "";
  function desenhar(e: EstadoDasReacoes): void {
    const noFim = linhas.size === 0 || estaNoFim(lista.scrollTop, lista.clientHeight, lista.scrollHeight);
    elemento.hidden = !e.aoVivo;
    const presentes = new Set(e.mensagens.map((m) => m.n));
    for (const [n, l] of linhas) if (!presentes.has(n)) { l.no.remove(); linhas.delete(n); }
    let mudou = false;
    [...e.mensagens].sort((a, b) => a.n - b.n).forEach((m, i) => {
      let l = linhas.get(m.n);
      if (l === undefined) { linhas.set(m.n, (l = criarLinha(m.n))); mudou = true; }
      desenharLinha(l, m);
      if (lista.children[i] !== l.no) lista.insertBefore(l.no, lista.children[i] ?? null);
    });
    lista.hidden = e.mensagens.length === 0;
    vazio.hidden = e.mensagens.length > 0;
    escrever(vazio, fraseDeConversaVazia(e));
    if (mudou && noFim) lista.scrollTop = lista.scrollHeight;

    campo.disabled = enviar.disabled = !e.permitidas;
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

  let soltar: (() => void) | null = null;
  return {
    elemento,
    async abrir() {
      soltar ??= armazem.aoMudar(desenhar);
      try {
        desenhar(await armazem.obter());
        lista.scrollTop = lista.scrollHeight; // a primeira leitura pode ter desenhado antes de a lista ter altura
      } catch { elemento.hidden = true; /* sem o módulo (app desligou as reações): o cartão não existe */ }
    },
    desmontar() {
      soltar?.();
      soltar = null;
    },
  };
}

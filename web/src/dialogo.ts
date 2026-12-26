// Perguntas e avisos da página: `perguntar` (um por vez, em fila) e `avisar` (toast). O app usa os mesmos pelos eventos `dialogo.abrir`, `dialogo.fechar` e `aviso.mostrar`.

import "./dialogo.css";
import type { BotaoDoDialogo, PedidoDeDialogo, TipoDeAviso } from "./contrato";
import { com, el } from "./dom";
import { relatar } from "./erros";
import type { Ponte } from "./ponte";

export interface RespostaDeDialogo {
  /** O id do botão; `null` = cancelou (Esc, ou a pergunta deixou de valer). */
  readonly botao: string | null;
  readonly texto?: string;
}

/** Desenha a caixa e devolve como tirá-la. `responder` é chamado no máximo uma vez com efeito. */
export type DesenharDialogo = (pedido: PedidoDeDialogo, responder: (resposta: RespostaDeDialogo) => void) => () => void;

export interface FilaDeDialogos {
  perguntar(pedido: PedidoDeDialogo, chave?: string): Promise<RespostaDeDialogo>;
  /** Tira a pergunta da tela (ou da fila) como cancelada. */
  cancelar(chave: string): void;
  /** Cancela as perguntas sem chave (as que a própria página fez): a tela que as fez saiu. As do app têm chave e quem as cancela é ele. */
  cancelarLocais(): void;
}

export function botaoPrincipal(pedido: PedidoDeDialogo): BotaoDoDialogo {
  return pedido.botoes.find((b) => b.id === pedido.padrao) ?? pedido.botoes.find((b) => (b.tipo ?? "neutro") !== "neutro") ?? pedido.botoes[0]!;
}

export function criarFilaDeDialogos(desenhar: DesenharDialogo): FilaDeDialogos {
  interface Item { readonly pedido: PedidoDeDialogo; readonly chave: string | undefined; readonly resolver: (r: RespostaDeDialogo) => void }
  const fila: Item[] = [];
  let aberto: { item: Item; tirar: () => void } | null = null;
  const proximo = (): void => {
    if (aberto !== null) return;
    const item = fila.shift();
    if (item === undefined) return;
    const meu = { item, tirar: () => {} };
    aberto = meu;
    try { meu.tirar = desenhar(item.pedido, (resposta) => fechar(meu, resposta)); }
    catch (e) { // uma caixa que não desenha não pode prender a fila: vale como cancelar
      console.warn("[dialogo] não deu para desenhar a pergunta", e);
      relatar(e, "tela");
      fechar(meu, { botao: null });
    }
  };
  const fechar = (qual: { item: Item; tirar: () => void }, resposta: RespostaDeDialogo): void => {
    if (aberto !== qual) return; // clique dobrado, ou já cancelado
    aberto = null;
    qual.tirar();
    qual.item.resolver(resposta);
    proximo();
  };
  return {
    perguntar(pedido, chave) {
      return new Promise((resolver) => {
        fila.push({ pedido, chave, resolver });
        proximo();
      });
    },
    cancelar(chave) {
      const i = fila.findIndex((x) => x.chave === chave);
      if (i >= 0) fila.splice(i, 1)[0]!.resolver({ botao: null });
      else if (aberto !== null && aberto.item.chave === chave) fechar(aberto, { botao: null });
    },
    cancelarLocais() {
      for (const item of fila.filter((x) => x.chave === undefined)) fila.splice(fila.indexOf(item), 1)[0]!.resolver({ botao: null });
      if (aberto !== null && aberto.item.chave === undefined) fechar(aberto, { botao: null });
    },
  };
}

let serie = 0;

const desenharNaPagina: DesenharDialogo = (pedido, responder) => {
  const quemAbriu = document.activeElement as HTMLElement | null;
  const raiz = document.getElementById("raiz");
  const n = ++serie;
  const perigoso = pedido.botoes.some((b) => b.tipo === "perigo");
  const principal = botaoPrincipal(pedido);
  const titulo = com(el("h2", "dlg-titulo", pedido.titulo), { id: `dlg-titulo-${n}` });
  const texto = com(el("p", "dlg-texto", pedido.texto), { id: `dlg-texto-${n}` });
  const caixa = com(el("div", "dlg", undefined, [titulo, texto]), {
    tabindex: "-1", // clicar no texto foca a caixa: sem isso o foco vai ao body e o Esc e o Tab se perdem
    role: perigoso ? "alertdialog" : "dialog", "aria-modal": "true", "aria-labelledby": titulo.id, "aria-describedby": texto.id,
  });
  let campo: HTMLInputElement | null = null;
  if (pedido.campo !== undefined) {
    campo = com(el("input", "campo dlg-campo"), { type: "text", maxlength: String(pedido.campo.maximo), "aria-label": pedido.campo.rotulo ?? pedido.titulo });
    campo.value = pedido.campo.valor ?? "";
    if (pedido.campo.rotulo !== undefined) caixa.append(el("span", "rotulo", pedido.campo.rotulo));
    caixa.append(campo);
  }
  const responderCom = (botao: string | null): void => responder(campo === null || botao === null ? { botao } : { botao, texto: campo.value });
  const botoes = pedido.botoes.map((b) => {
    const classe = b.tipo === "perigo" ? "botao grande perigo" : b.tipo === "primario" ? "botao grande primario" : "botao grande";
    const no = com(el("button", classe, b.rotulo), { type: "button", "data-botao": b.id });
    no.addEventListener("click", () => responderCom(b.id));
    return no;
  });
  caixa.append(el("div", "dlg-botoes", undefined, botoes));
  const fundo = el("div", "dlg-fundo", undefined, [caixa]);
  fundo.addEventListener("mousedown", (e) => { if (e.target === fundo) e.preventDefault(); }); // clicar fora não tira o foco da pergunta
  fundo.addEventListener("keydown", (e) => {
    e.stopPropagation(); // os atalhos das telas (window) não valem com a pergunta aberta
    if (e.key === "Escape") { e.preventDefault(); responderCom(null); return; }
    if (e.key === "Enter" && e.target === campo) { e.preventDefault(); responderCom(principal.id); return; }
    if (e.key !== "Tab") return;
    const focaveis = [...caixa.querySelectorAll<HTMLElement>("[tabindex='0'], input, button")];
    const i = focaveis.indexOf(document.activeElement as HTMLElement);
    const seguinte = focaveis[i < 0 ? (e.shiftKey ? focaveis.length - 1 : 0) : (i + (e.shiftKey ? -1 : 1) + focaveis.length) % focaveis.length]; // i < 0: o foco está na própria caixa
    e.preventDefault();
    seguinte?.focus();
  });
  document.body.append(fundo);
  // texto longo: só ele rola (dialogo.css), e precisa entrar na ordem do teclado. A caixa abre no começo, porque o foco vai a um botão fora da área que rola.
  if (texto.scrollHeight > texto.clientHeight) texto.setAttribute("tabindex", "0");
  const some = pedido.expiraSemTexto === undefined ? undefined : setTimeout(() => { if ((campo?.value ?? "").trim() === "") responderCom(null); }, pedido.expiraSemTexto * 1000);
  if (raiz !== null) raiz.inert = true; // o resto da página não recebe clique, foco nem leitor de tela
  // o Enter não pode apagar nada sem querer: com botão de perigo como principal, o foco começa no que não destrói
  const cuidado = principal.tipo === "perigo" || pedido.focoNoSeguro === true;
  const indiceSeguro = pedido.botoes.findIndex((b) => b.tipo !== "perigo" && b.id !== principal.id);
  const inicial = cuidado && indiceSeguro >= 0 ? botoes[indiceSeguro] : botoes[pedido.botoes.indexOf(principal)];
  (campo ?? inicial)?.focus();
  campo?.select();
  return () => {
    clearTimeout(some);
    fundo.remove();
    if (raiz !== null) raiz.inert = false;
    if (quemAbriu?.isConnected) quemAbriu.focus();
  };
};

const fila = criarFilaDeDialogos(desenharNaPagina);

export function perguntar(pedido: PedidoDeDialogo): Promise<RespostaDeDialogo> {
  return fila.perguntar(pedido);
}

export function cancelarPerguntasLocais(): void {
  fila.cancelarLocais();
}

let pilha: HTMLElement | null = null;

export function avisar(texto: string, tipo: TipoDeAviso = "info"): void {
  if (pilha === null || !pilha.isConnected) {
    pilha = com(el("div", "avisos-flutuantes"), { role: "status", "aria-live": "polite" }); // existe antes do texto: o leitor de tela só anuncia o que muda dentro dela
    document.body.append(pilha);
  }
  const item = el("div", `aviso-flutuante ${tipo}`, texto);
  pilha.append(item);
  while (pilha.childElementCount > 3) pilha.firstElementChild?.remove();
  setTimeout(() => item.remove(), tipo === "erro" ? 8000 : 5000);
}

/** Liga os pedidos do app às caixas da página. Devolve a função que desliga. */
export function ligarDialogosDoApp(ponte: Ponte, naFila: FilaDeDialogos = fila, avisarNaPagina: typeof avisar = avisar): () => void {
  const parar = [
    ponte.aoEvento("dialogo.abrir", (pedido) => {
      // "chegou": sem isto o app leva a pergunta para o diálogo do Windows
      void ponte.chamar("dialogo.aberto", { id: pedido.id }).catch((e) => console.warn("[dialogo] o app não soube que a pergunta chegou", e));
      void naFila.perguntar(pedido, pedido.id).then((r) =>
        ponte.chamar("dialogo.responder", { id: pedido.id, ...(r.botao === null ? {} : { botao: r.botao }), ...(r.texto === undefined ? {} : { texto: r.texto }) })
          .catch((e) => console.warn("[dialogo] a resposta não chegou ao app", e)));
    }),
    ponte.aoEvento("dialogo.fechar", (d) => naFila.cancelar(d.id)),
    ponte.aoEvento("aviso.mostrar", (d) => avisarNaPagina(d.texto, d.tipo)),
  ];
  return () => { for (const p of parar) p(); };
}

// As peças de DOM da tela Arquivos, usadas também pelos pedidos na Início: lista atualizada por chave, linha com barra de progresso e botões, e o cartão de um pedido.

import { avisar } from "../dialogo";
import { com, el } from "../dom";
import { ErroDaPonte } from "../ponte";
import { botao } from "./base";
import { ARQUIVOS_NO_CARTAO, assinaturaDasAcoes, criarTravaDeClique, fracaoDaBarra } from "./arquivos-modelo";
import type { AcaoDeArquivo, LinhaDeArquivo, PedidoDeArquivo } from "./arquivos-modelo";

export interface Peca<T> {
  readonly no: HTMLElement;
  atualizar(item: T): void;
}

/** Acerta os filhos de `lista` com `itens` pela chave: quem fica é só atualizado (mantém foco e rolagem), quem saiu some e quem chegou nasce. */
export function listaPorChave<T>(lista: HTMLElement, chave: (item: T) => string, criar: (item: T) => Peca<T>): (itens: readonly T[]) => void {
  const pecas = new Map<string, Peca<T>>();
  return (itens) => {
    const vivas = new Set(itens.map(chave));
    for (const [id, peca] of pecas) if (!vivas.has(id)) { peca.no.remove(); pecas.delete(id); }
    let anterior: Element | null = null;
    for (const item of itens) {
      const id = chave(item);
      let peca = pecas.get(id);
      if (peca === undefined) pecas.set(id, (peca = criar(item)));
      peca.atualizar(item);
      const esperado: Element | null = anterior === null ? lista.firstElementChild : anterior.nextElementSibling;
      if (peca.no !== esperado) lista.insertBefore(peca.no, esperado); // só mexe quem está fora do lugar: mover tira o foco
      anterior = peca.no;
    }
  };
}

/** A lista por chave com a trava de clique: depois de uma remoção ou reordenação, os botões dela não respondem por um instante. */
export function listaComTrava<T>(lista: HTMLElement, chave: (item: T) => string, criar: (item: T) => Peca<T>, agora: () => number = () => performance.now()): (itens: readonly T[]) => void {
  const acertar = listaPorChave(lista, chave, criar);
  const trava = criarTravaDeClique(agora);
  // na captura: o clique nem chega ao botão
  lista.addEventListener("click", (e) => { if (trava.travada()) { e.preventDefault(); e.stopPropagation(); } }, true);
  return (itens) => {
    trava.anotar(itens.map(chave));
    acertar(itens);
  };
}

export function escrever(no: HTMLElement, texto: string): void {
  if (no.textContent !== texto) no.textContent = texto;
}

/** Mostra a frase do app no aviso flutuante; o que não veio da ponte é falha da própria página. */
export function falhou(erro: unknown): void {
  avisar(erro instanceof ErroDaPonte ? erro.frase : "Não consegui fazer isso agora. Tente de novo; se continuar, reabra o Streemu.", "erro");
}

/** Os botões de uma linha ou de um cartão: enquanto a ação corre, todos ficam desligados. */
export function botoesDeArquivo(aoEscolher: (codigo: string) => Promise<unknown>): Peca<readonly AcaoDeArquivo[]> {
  const no = el("div", "arq-linha-acoes");
  let assinatura = "";
  let ocupada = false;
  const ligar = (ligados: boolean): void => { for (const b of no.querySelectorAll("button")) b.disabled = !ligados; };
  return {
    no,
    atualizar(acoes) {
      const nova = assinaturaDasAcoes(acoes);
      if (nova === assinatura) return;
      assinatura = nova;
      no.replaceChildren(...acoes.map((a) => botao(a.texto, () => {
        if (ocupada) return;
        ocupada = true;
        ligar(false);
        aoEscolher(a.codigo).catch(falhou).finally(() => { ocupada = false; ligar(true); });
      }, a.principal ? "primario" : "neutro")));
      if (ocupada) ligar(false);
    },
  };
}

const avatarDeLetra = (): HTMLElement => com(el("span", "avatar"), { "aria-hidden": "true" });

export function linhaDeArquivo(aoEscolher: (codigo: string) => Promise<unknown>): Peca<LinhaDeArquivo> {
  const avatar = avatarDeLetra();
  const titulo = el("p", "arq-titulo");
  const apoio = el("p", "arq-apoio");
  const cheia = el("div", "arq-barra-cheia");
  const barra = com(el("div", "arq-barra", undefined, [cheia]), { role: "progressbar", "aria-valuemin": "0", "aria-valuemax": "100", "aria-label": "Progresso" });
  const selo = el("span", "selo arq-selo");
  const botoes = botoesDeArquivo(aoEscolher);
  const no = el("li", "arq-linha", undefined, [avatar, el("div", "arq-linha-texto", undefined, [titulo, apoio, barra]), selo, botoes.no]);
  return {
    no,
    atualizar(l) {
      escrever(avatar, l.letra);
      escrever(titulo, l.titulo);
      escrever(apoio, l.apoio);
      apoio.hidden = l.apoio === "";
      barra.hidden = l.pct === null;
      if (l.pct !== null) {
        cheia.style.transform = `scaleX(${fracaoDaBarra(l.pct)})`;
        barra.setAttribute("aria-valuenow", String(l.pct));
      }
      selo.hidden = l.selo === null;
      escrever(selo, l.selo ?? "");
      selo.dataset["tom"] = l.tom ?? "";
      botoes.atualizar(l.acoes);
    },
  };
}

export interface AcoesDoCartao {
  agir(pedido: string, codigo: string): Promise<unknown>;
  trocarPasta(): Promise<unknown>;
}

/** O cartão de um pedido que espera por mim (aceitar, mandar de novo ou confirmar o relay). */
export function cartaoDePedido(acoes: AcoesDoCartao): Peca<PedidoDeArquivo> {
  const avatar = avatarDeLetra();
  const titulo = el("h3", "arq-titulo");
  const apoio = el("p", "arq-apoio");
  const arquivos = el("ul", "arq-nomes");
  const pasta = el("span", "arq-apoio");
  const trocar = botao("Alterar pasta", () => {
    trocar.disabled = true;
    acoes.trocarPasta().catch(falhou).finally(() => { trocar.disabled = false; });
  });
  const linhaDaPasta = el("div", "arq-pasta", undefined, [pasta, trocar]);
  let id = "";
  const botoes = botoesDeArquivo((codigo) => acoes.agir(id, codigo));
  const no = el("li", "arq-cartao", undefined, [el("div", "arq-cartao-topo", undefined, [avatar, el("div", "arq-linha-texto", undefined, [titulo, apoio])]), arquivos, linhaDaPasta, botoes.no]);
  let nomes = "";
  return {
    no,
    atualizar(p) {
      id = p.pedido;
      no.classList.toggle("alerta", p.alerta);
      escrever(avatar, p.letra);
      escrever(titulo, p.titulo);
      escrever(apoio, p.apoio);
      const agora = JSON.stringify(p.arquivos);
      if (agora !== nomes) {
        nomes = agora;
        const resto = p.arquivos.length - ARQUIVOS_NO_CARTAO;
        arquivos.replaceChildren(
          ...p.arquivos.slice(0, ARQUIVOS_NO_CARTAO).map((a) => el("li", "arq-nome", undefined, [el("span", "arq-nome-texto", a.nome), el("span", "arq-apoio", a.tamanho)])),
          ...(resto > 0 ? [el("li", "arq-apoio", `e mais ${resto} arquivo${resto > 1 ? "s" : ""}`)] : []),
        );
      }
      arquivos.hidden = p.arquivos.length === 0;
      linhaDaPasta.hidden = p.pasta === null;
      escrever(pasta, p.pasta === null ? "" : `Salvar em ${p.pasta}`);
      botoes.atualizar(p.acoes);
    },
  };
}

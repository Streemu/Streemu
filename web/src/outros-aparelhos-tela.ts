// As linhas de "Em outros aparelhos" (spec 063, seção 3) com DOM; o que aparece em cada aparelho é decidido em outros-aparelhos-modelo.ts.

import { com, el } from "./dom";
import { icone } from "./icones";
import type { NomeDeIcone } from "./icones";
import { CAMINHO_DE_BAIXAR, LINK_DO_ANDROID, LINK_DO_SITE, ROTULOS, VERSOES, nomeDoBotao } from "./outros-aparelhos-modelo";
import type { LinhaDeAparelho, VersaoDoStreemu } from "./outros-aparelhos-modelo";
import { QR_CAMINHO, QR_LADO } from "./qr-android.gerado";

const ICONE: Readonly<Record<VersaoDoStreemu, NomeDeIcone>> = { android: "celular", windows: "monitor", web: "globo" };
const SVG_NS = "http://www.w3.org/2000/svg";
const VOLTA_MS = 2000;

/** O que a linha pede a quem a monta: a tela não sabe se há app. */
export interface PedidosDeAparelho {
  /** Só no app: ele abre o endereço que ele mesmo escolhe. Recusa vira a frase no erro da tela. */
  abrirNavegador(): void;
  /** No app quem escreve na área de transferência é ele (a WebView2 pode não deixar a página); no navegador, a própria página. Lança se não der. */
  copiarLinkDoAndroid(): Promise<void>;
}

function svg(tag: string, atributos: Readonly<Record<string, string>>): SVGElement {
  const no = document.createElementNS(SVG_NS, tag);
  for (const [chave, valor] of Object.entries(atributos)) no.setAttribute(chave, valor);
  return no;
}

function desenharQr(): SVGElement {
  const no = svg("svg", { viewBox: `0 0 ${QR_LADO} ${QR_LADO}`, "shape-rendering": "crispEdges", role: "img", "aria-label": "QR code para baixar o Streemu no Android" });
  // preto no branco nos dois temas: com as cores do tema a câmera não lê
  no.append(svg("rect", { width: String(QR_LADO), height: String(QR_LADO), fill: "#fff" }), svg("path", { d: QR_CAMINHO, fill: "#1a1026" }));
  return no;
}

function botao(texto: string, nome: string, opcao: string): HTMLButtonElement {
  return com(el("button", "botao", texto), { type: "button", "aria-label": nome, "data-opcao": opcao });
}

export function criarLinhaDeAparelho({ versao, acao }: LinhaDeAparelho, pedidos: PedidosDeAparelho): HTMLElement {
  const { nome, frase } = VERSOES[versao];
  const id = `aparelho-${versao}`;
  const aviso = com(el("span", "somente-leitor"), { role: "status" }); // a troca do rótulo do botão não é lida sozinha
  const falha = com(el("span", "config-estado t-apoio"), { role: "alert" });
  falha.hidden = true;
  const falhar = (texto: string): void => { falha.textContent = texto; falha.hidden = texto === ""; };
  const no = el("div", "config-cartao config-cartao-aparelho", undefined, [
    el("span", "aparelho-icone", undefined, [icone(ICONE[versao], 22)]),
    el("span", "config-rotulo", undefined, [el("span", "", nome), el("small", "aparelho-frase", frase)]),
  ]);

  let volta: ReturnType<typeof setTimeout> | undefined;
  /** O botão diz "Copiado" por um instante e volta ao que era. */
  const copiado = (b: HTMLButtonElement, texto: string, rotulo: string): void => {
    b.textContent = "Copiado";
    b.setAttribute("aria-label", "Copiado");
    aviso.textContent = "Link copiado.";
    clearTimeout(volta);
    volta = setTimeout(() => { b.textContent = texto; b.setAttribute("aria-label", rotulo); aviso.textContent = ""; }, VOLTA_MS);
  };

  if (acao === "baixar") {
    // `target=_blank`: no mesmo separador o clique dispararia o `beforeunload` de quem está com a live no ar
    no.append(com(el("a", "botao aparelho-baixar", ROTULOS.baixar), { href: CAMINHO_DE_BAIXAR[versao]!, target: "_blank", rel: "noopener", "aria-label": nomeDoBotao(versao, acao), "data-opcao": id }));
  } else if (acao === "abrir") {
    const b = botao(ROTULOS.abrir, nomeDoBotao(versao, acao), id);
    b.addEventListener("click", () => pedidos.abrirNavegador());
    no.append(b);
  } else if (acao === "enviar") {
    const rotulo = nomeDoBotao(versao, acao);
    const b = botao(ROTULOS.enviar, rotulo, id);
    const copiar = async (): Promise<void> => {
      try { await navigator.clipboard.writeText(LINK_DO_SITE); copiado(b, ROTULOS.enviar, rotulo); }
      catch { falhar(`Não deu para copiar. Anote o endereço e abra no computador: ${LINK_DO_SITE}`); }
    };
    let compartilhando = false; // o segundo toque com a folha abrindo seria recusado pelo navegador e não pode virar cópia por cima dela
    b.addEventListener("click", () => {
      if (compartilhando) return;
      falhar("");
      if (typeof navigator.share !== "function") { void copiar(); return; }
      compartilhando = true;
      // dentro do executor: a chamada continua no gesto do clique, e uma exceção na hora vira recusa (o botão não fica preso)
      new Promise<void>((ok) => ok(navigator.share({ title: "Streemu", url: LINK_DO_SITE })))
        .catch((e: unknown) => {
          const motivo = (e as { name?: string } | null)?.name;
          // cancelar a folha (AbortError) não é erro, e InvalidStateError diz que já há uma folha aberta
          if (motivo !== "AbortError" && motivo !== "InvalidStateError") return copiar();
          return undefined;
        })
        .finally(() => { compartilhando = false; });
    });
    no.append(b);
  } else {
    const nomeFechado = nomeDoBotao(versao, acao);
    const mostrar = botao(ROTULOS.qr, nomeFechado, id);
    const copiar = botao("Copiar link", `Copiar link do ${nome}`, `${id}-copiar`);
    const painel = el("div", "aparelho-qr", undefined, [desenharQr(), el("div", "", undefined, [el("p", "", "Aponte a câmera do celular."), copiar])]);
    painel.id = `${id}-qr`;
    painel.hidden = true;
    mostrar.setAttribute("aria-expanded", "false");
    mostrar.setAttribute("aria-controls", painel.id);
    mostrar.addEventListener("click", () => {
      painel.hidden = !painel.hidden;
      mostrar.textContent = painel.hidden ? ROTULOS.qr : "Esconder";
      mostrar.setAttribute("aria-label", painel.hidden ? nomeFechado : `Esconder o QR code do ${nome}`);
      mostrar.setAttribute("aria-expanded", String(!painel.hidden));
    });
    copiar.addEventListener("click", () => {
      falhar("");
      pedidos.copiarLinkDoAndroid().then(
        () => copiado(copiar, "Copiar link", `Copiar link do ${nome}`),
        () => falhar(`Não deu para copiar. Anote o endereço: ${LINK_DO_ANDROID}`),
      );
    });
    no.append(mostrar, painel);
  }
  no.append(falha, aviso);
  return no;
}

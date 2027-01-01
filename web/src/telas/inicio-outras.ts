// O cartão "outras versões" no fim do Início (spec 063, 4): depois das lives ou da Mumu, dentro da página, sem cobrir nada. A regra de quando é do módulo `outrasversoes`.

import type { Aparelho } from "../captura-web";
import type { Motor } from "../contrato";
import { pedirOutrosAparelhos, desistirDeOutrosAparelhos } from "../destino-outros-aparelhos";
import { com, el } from "../dom";
import { icone } from "../icones";
import type { Modulo } from "../modulo";
import {
  APOIO_DO_CARTAO, lugarDoCartao, seguraOCartao, tituloDoCartao, versoesDoCartao, type EstadoDasOutrasVersoes,
} from "../outras-versoes-modelo";
import type { EstadoDoInicio } from "./inicio-modelo";

export interface CartaoDasOutrasVersoes {
  readonly no: HTMLElement;
  /** A tela voltou à vista: pergunta ao módulo (ele mesmo só vai ao servidor uma vez por abertura). */
  abrir(): void;
  /** O estado do Início, ou se há um pedido de arquivo na tela, mudou. */
  ajustar(inicio: EstadoDoInicio | null, comPedido: boolean): void;
}

export interface DependenciasDoCartao {
  readonly motor: Motor;
  /** O clique vale? (a guarda de quando a tela acabou de se mexer) */
  readonly podeClicar: () => boolean;
  /** Chamado antes de o cartão entrar ou sair. */
  readonly antesDeMexer: () => void;
  /** Onde o foco vai quando o cartão que o tinha some. */
  readonly focoDepois: () => void;
}

export function criarCartaoDasOutrasVersoes({ motor, podeClicar, antesDeMexer, focoDepois }: DependenciasDoCartao): CartaoDasOutrasVersoes {
  const lugar = lugarDoCartao(motor.temApp(), navigator as Aparelho);
  const titulo = el("p", "ini-outras-titulo");
  const ver = com(el("button", "botao", "Ver como"), { type: "button" });
  const fechar = com(el("button", "ini-outras-x", undefined, [icone("falha", 16)]), { type: "button", "aria-label": "Fechar o aviso sobre as outras versões", title: "Fechar" });
  const desenho = com(el("span", "ini-outras-icone", undefined, [icone(lugar === "computador" || lugar === "iphone" ? "monitor" : "celular", 24)]), { "aria-hidden": "true" });
  const textos = el("div", "ini-outras-textos", undefined, [titulo, el("p", "ini-outras-apoio", APOIO_DO_CARTAO)]);
  const cartao = com(el("aside", "ini-outras pg-cartao", undefined, [desenho, textos, ver, fechar]), { "aria-label": "Outras versões do Streemu" });
  // o lugar fica sempre na página; o cartão só entra quando há o que mostrar (sem ele, nada ocupa espaço nem entra na guarda de clique)
  const no = el("div", "ini-outras-lugar");
  let naPagina = false;

  let modulo: Modulo<EstadoDasOutrasVersoes> | null = null;
  let faltam: readonly string[] = [];
  let respondido = false; // some no clique, antes de o módulo confirmar
  let inicio: EstadoDoInicio | null = null;
  let comPedido = false;
  let naVista = false;

  // "mostrou" só com o cartão de fato à vista: a tela escondida, rolada para fora ou a aba em segundo plano não contam
  const avisarQueApareceu = (): void => {
    if (naPagina && naVista && document.visibilityState !== "hidden") void modulo?.acao("mostrou").catch(() => {});
  };
  const vigia = typeof IntersectionObserver === "undefined" ? null : new IntersectionObserver((entradas) => {
    naVista = entradas.at(-1)!.intersectionRatio >= 0.5;
    avisarQueApareceu();
  }, { threshold: [0, 0.5] });
  if (vigia !== null) document.addEventListener("visibilitychange", avisarQueApareceu);

  function desenhar(): void {
    const versoes = versoesDoCartao(lugar, faltam);
    const mostra = !respondido && versoes.length > 0 && inicio !== null && !comPedido && !seguraOCartao(inicio);
    if (mostra) {
      const texto = tituloDoCartao(lugar, versoes);
      if (titulo.textContent !== texto) titulo.textContent = texto;
    }
    if (naPagina === mostra) return;
    antesDeMexer();
    const tinhaFoco = no.contains(document.activeElement);
    naPagina = mostra;
    naVista = false;
    if (mostra) {
      no.replaceChildren(cartao);
      // o observador só avisa quando a proporção muda entre dois quadros: se o cartão saiu e voltou sem quadro no meio, só observar de novo traz o aviso
      vigia?.unobserve(cartao);
      vigia?.observe(cartao);
      return;
    }
    no.replaceChildren();
    if (tinhaFoco) focoDepois();
  }

  const receber = (e: EstadoDasOutrasVersoes): void => {
    faltam = e.faltam;
    if (faltam.length === 0) respondido = false; // o módulo já sabe da resposta: outra conta pode mostrar de novo
    desenhar();
  };

  function responder(acao: "ver" | "fechou"): void {
    respondido = true;
    desenhar();
    void modulo?.acao(acao).catch(() => {});
  }
  ver.addEventListener("click", () => {
    if (!podeClicar()) return;
    responder("ver");
    pedirOutrosAparelhos();
    motor.irParaTela("configuracoes").catch(desistirDeOutrosAparelhos);
  });
  fechar.addEventListener("click", () => { if (podeClicar()) responder("fechou"); });

  return {
    no,
    abrir() {
      if (modulo === null) {
        modulo = motor.modulo<EstadoDasOutrasVersoes>("outrasversoes");
        modulo.aoMudar(receber);
      }
      void modulo.obter().catch(() => {}); // sem resposta: silêncio, e a Início não espera
    },
    ajustar(e, pedido) {
      inicio = e;
      comPedido = pedido;
      desenhar();
    },
  };
}

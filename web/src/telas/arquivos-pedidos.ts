// Os pedidos de arquivo que esperam por mim, para qualquer tela (a Início os põe no topo): `montarPedidosDeArquivo(contêiner, motor)`. Usa o módulo global `pedidosarquivo`, que vale com a
// tela Arquivos fora da vista.

import "./arquivos.css";
import type { Motor } from "../contrato";
import { el } from "../dom";
import type { EstadoDosPedidos, PedidoDeArquivo } from "./arquivos-modelo";
import { cartaoDePedido, listaComTrava } from "./arquivos-linhas";

export interface PedidosNaTela {
  /** Pergunta o estado de novo: chame a cada volta à tela (o `mudou` não sai com a página escondida). */
  atualizar(): void;
  /** Desliga os ouvintes e esvazia o contêiner. */
  desmontar(): void;
}

/** Monta os cartões no `conteiner` (que fica escondido enquanto não há pedido). `antesDeMudarDeLugar`: um pedido chegou, saiu ou trocou de ordem, e o que está em volta vai se mexer. */
export function montarPedidosDeArquivo(conteiner: HTMLElement, motor: Motor, antesDeMudarDeLugar?: () => void): PedidosNaTela {
  const modulo = motor.modulo<EstadoDosPedidos>("pedidosarquivo");
  const lista = el("ul", "arq-pedidos");
  conteiner.append(lista);
  conteiner.hidden = true;
  const acertar = listaComTrava<PedidoDeArquivo>(lista, (p) => p.pedido, () => cartaoDePedido({
    agir: (pedido, codigo) => modulo.acao("pedido", { pedido, codigo }),
    trocarPasta: () => modulo.acao("trocarPasta"),
  }));
  let chaves = "";
  const desenhar = (estado: EstadoDosPedidos): void => {
    const agora = estado.pedidos.map((p) => p.pedido).join("|");
    if (agora !== chaves) { chaves = agora; antesDeMudarDeLugar?.(); }
    acertar(estado.pedidos);
    conteiner.hidden = estado.pedidos.length === 0;
  };
  const parar = modulo.aoMudar(desenhar);
  // o motor sem os módulos (navegador) recusa: a Início segue sem os cartões
  const atualizar = (): void => { modulo.obter().then(desenhar, () => undefined); };
  atualizar();
  return { atualizar, desmontar: () => { parar(); lista.remove(); conteiner.hidden = true; } };
}

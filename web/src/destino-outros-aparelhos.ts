// O "Ver como" do cartão (spec 063, 4) abre as Configurações já em "Em outros aparelhos": o pedido fica aqui até a tela das Configurações o pegar.

// O app pode descartar o `tela.ir` sem avisar (outra troca em curso): o pedido vence, para não rolar a próxima ida às Configurações.
export const PEDIDO_VALE_MS = 5_000;

let pedidoEm: number | null = null;

export const pedirOutrosAparelhos = (agora = Date.now()): void => { pedidoEm = agora; };
export const desistirDeOutrosAparelhos = (): void => { pedidoEm = null; };

/** Devolve se havia um pedido ainda valendo e o esquece. */
export function consumirPedidoDeOutrosAparelhos(agora = Date.now()): boolean {
  const havia = pedidoEm !== null && agora - pedidoEm <= PEDIDO_VALE_MS;
  pedidoEm = null;
  return havia;
}

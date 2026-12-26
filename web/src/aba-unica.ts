// Contrato 5.7: uma conexão com a sala por navegador, senão duas abas se derrubam (fecho 4000). Toda aba usa a mesma trava do Web Locks; a segunda espera a vez.

export const TRAVA_DA_SALA = "streemu-sala";

/** O pedaço do `navigator.locks` usado aqui; o teste põe um falso no lugar. */
export interface Travas {
  request(nome: string, opcoes: { readonly ifAvailable?: boolean }, fazer: (trava: unknown) => Promise<void> | undefined): Promise<unknown>;
  request(nome: string, fazer: () => Promise<void>): Promise<unknown>;
}

/**
 * Chama `comecar` quando esta aba tem a vez; com outra aba na frente, chama `aoEsperar` e entra sozinha quando ela fechar. Sem Web Locks, começa direto.
 * Devolve a função que solta a vez. Ex.: `naVez(navigator.locks, abrirSalas, avisarOutraAba)`.
 */
export function naVez(travas: Travas | undefined, comecar: () => void, aoEsperar: () => void): () => void {
  if (!travas) { comecar(); return () => {}; }
  let soltar: () => void = () => {};
  let solta = false;
  const segurar = (): Promise<void> => {
    if (solta) return Promise.resolve();
    comecar();
    return new Promise<void>((resolver) => { soltar = resolver; });
  };
  void travas.request(TRAVA_DA_SALA, { ifAvailable: true }, (trava) => {
    if (trava) return segurar();
    aoEsperar();
    void travas.request(TRAVA_DA_SALA, segurar);
    return undefined;
  });
  return () => { solta = true; soltar(); };
}

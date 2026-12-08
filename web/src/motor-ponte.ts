// PROPOSTA ao dono do Motor (spec 045 D7): o Motor da tela Novidades sobre a ponte, ou seja, o mesmo código de tela falando com o app.
// A interface `Motor` (contrato.ts) ganhou o tema na F4 (`tema`, `definirTema`, `aoMudarTema`), que este motor ainda não liga ao app: veja abaixo.
// O app só responde a `novidades.obter` e `novidades.vistas` na F5 do plano 048; até lá devolve
// `comando_desconhecido`. Quem liga isto à tela (trocar o motor falso por este em principal.ts) é a F5, não esta fatia.

import type { ModoDeTema, Motor } from "./contrato";
import type { Ponte } from "./ponte";

export function criarMotorPonte(ponte: Ponte): Motor {
  return {
    // Provisório até a F5 ligar o evento `app.tema` (claro/escuro, sem "auto"): hoje o app não informa o tema de verdade, então vale o padrão escuro.
    tema: (): ModoDeTema => "escuro",
    definirTema(_modo: ModoDeTema): void {
      // Recusa em vez de trocar só a página: o WinForms e o tema salvo não mudariam, e o "auto" nem existe no envelope.
      throw new Error("A troca de tema pela ponte chega na F5 (plano 048); por enquanto o app define o tema.");
    },
    aoMudarTema(_aoMudar: (modo: ModoDeTema) => void): () => void {
      return () => {};
    },
    novidadesObter: () => ponte.chamar("novidades.obter", {}),
    async novidadesVistas(chaves) {
      await ponte.chamar("novidades.vistas", { chaves });
    },
  };
}

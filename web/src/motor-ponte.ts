// PROPOSTA ao dono do Motor (spec 045 D7): o Motor da tela Novidades sobre a ponte, ou seja, o mesmo código de tela falando com o app.
// A interface `Motor` (contrato.ts) não muda. O app só responde a `novidades.obter` e `novidades.vistas` na F5 do plano 048; até lá devolve
// `comando_desconhecido`. Quem liga isto à tela (trocar o motor falso por este em principal.ts) é a F5, não esta fatia.

import type { Motor } from "./contrato";
import type { Ponte } from "./ponte";

export function criarMotorPonte(ponte: Ponte): Motor {
  return {
    novidadesObter: () => ponte.chamar("novidades.obter", {}),
    async novidadesVistas(chaves) {
      await ponte.chamar("novidades.vistas", { chaves });
    },
  };
}

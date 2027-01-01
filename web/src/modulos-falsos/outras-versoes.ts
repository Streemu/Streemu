// O módulo `outrasversoes` de mentira, para a prova no navegador: `?outras=android,web` (padrão: as duas do app) ou `?outras=nenhuma`.

import type { EstadoDasOutrasVersoes } from "../outras-versoes-modelo";
import type { ModuloFalso } from "./canal";

type Mutavel = { -readonly [K in keyof EstadoDasOutrasVersoes]: EstadoDasOutrasVersoes[K] };

function faltamDaUrl(): string[] {
  const pedido = new URLSearchParams(globalThis.location?.search ?? "").get("outras");
  return pedido === null ? ["android", "web"] : pedido.split(",").filter((v) => v === "windows" || v === "android" || v === "web");
}

export const outrasVersoesFalso: ModuloFalso<Mutavel> = {
  estado: () => ({ faltam: faltamDaUrl() }),
  acoes: {
    mostrou: () => ({}),
    ver: (e) => { e.faltam = []; },
    fechou: (e) => { e.faltam = []; },
  },
};

// A tela Apoiar de mentira. ?apoiar=falha simula o navegador que não abre.

import type { EstadoDoApoiar } from "../telas/apoiar";
import { arteDeMentira } from "./arte-de-mentira";
import type { ModuloFalso } from "./canal";

const falha = (): boolean => typeof location !== "undefined" && new URLSearchParams(location.search).get("apoiar") === "falha";

export const apoiarFalso: ModuloFalso<{ -readonly [K in keyof EstadoDoApoiar]: EstadoDoApoiar[K] } & { copiados: number }> = {
  estado: () => ({
    recado: "Oi! O Streemu é feito por dois amigos, nas horas livres, e não tem anúncio. Se ele deixou suas jogatinas e sessões de filme melhores, você pode dar uma força para mantê-lo no ar.",
    assinatura: "— Mumu e Streemu",
    botao: "Apoiar no site",
    copiar: "Copiar link",
    endereco: "streemu.com.br/apoie",
    aviso: null,
    copiados: 0,
  }),
  acoes: {
    abrir: (estado) => {
      estado.aviso = falha() ? "Não deu para abrir o navegador. Copie o endereço: streemu.com.br/apoie" : null;
      return { ok: estado.aviso === null };
    },
    copiar: (estado) => { estado.copiados++; },
    arte: (_, dados) => ({ tema: dados["tema"], url: arteDeMentira(720, 614) }),
  },
};

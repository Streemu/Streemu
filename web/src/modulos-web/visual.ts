// O `vis` de uma pessoa (spec 042) vem do relay sem validação nesta ponta: só passa o que o navegador sabe desenhar. Não há arte de insígnia aqui; a foto (spec 058) vira só o endereço dela.

import { CORES_DE_NOME } from "../enfeites-nome";

/** `NC_MAX` de relay/insignias.js; a tela do app ainda corta em 9999. */
const NIVEL_DA_CONTA_MAXIMO = 100_000;

const ID_DA_FOTO = /^[0-9a-f]{32}$/;

/** O endereço da foto da conta (spec 058), na mesma origem (o site repassa `/fotos/` ao relay, sem cookie nem Authorization): `m` nas listas, `g` no perfil. Id que não é 32 hexadecimais não vira endereço. */
export function urlDaFoto(id: unknown, tamanho: "m" | "g" = "m"): string | null {
  return typeof id === "string" && ID_DA_FOTO.test(id) ? `/fotos/${id}/${tamanho}` : null;
}

/** A foto pequena do que a sala sabe de alguém: `undefined` quando nenhum retrato tem a pessoa (a sala está reconectando). */
export function fotoVista(visto: { readonly vis: unknown } | undefined): string | null | undefined {
  return visto === undefined ? undefined : visualSeguro(visto.vis).foto;
}

/** Sem retrato vale a última foto conhecida; `null` é "sem foto" e apaga. */
export const manterFoto = (ultima: string | null, nova: string | null | undefined): string | null => (nova === undefined ? ultima : nova);

export interface VisualSeguro { readonly cor: string | null; readonly nivelConta: number | null; readonly foto: string | null }

export function visualSeguro(vis: unknown): VisualSeguro {
  const v = typeof vis === "object" && vis !== null ? (vis as Record<string, unknown>) : {};
  const cor = v["cor"], nc = v["nc"];
  return {
    cor: typeof cor === "string" && CORES_DE_NOME.includes(cor) ? cor : null,
    foto: urlDaFoto(v["foto"]),
    nivelConta: typeof nc === "number" && Number.isInteger(nc) && nc >= 1 && nc <= NIVEL_DA_CONTA_MAXIMO ? Math.min(nc, 9999) : null,
  };
}

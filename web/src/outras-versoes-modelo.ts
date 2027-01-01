// O cartão "outras versões" do Início (spec 063, 4), o que a tela decide sem DOM: o que este aparelho oferece, o título e quando segurar.

import type { Aparelho } from "./captura-web";
import { ehAndroid, ehIphoneOuIpad, type VersaoDoStreemu } from "./outros-aparelhos-modelo";
import type { EstadoDoInicio } from "./telas/inicio-modelo";

export interface EstadoDasOutrasVersoes {
  /** As versões em que a conta ainda não entrou; vazio = não mostrar. */
  readonly faltam: readonly string[];
}

export type LugarDoCartao = "app" | "computador" | "android" | "iphone";

export const APOIO_DO_CARTAO = "A mesma conta e os mesmos amigos.";

export function lugarDoCartao(temApp: boolean, aparelho: Aparelho & { readonly userAgentData?: { readonly platform?: string } }): LugarDoCartao {
  if (temApp) return "app";
  if (ehIphoneOuIpad(aparelho)) return "iphone";
  return ehAndroid(aparelho) ? "android" : "computador";
}

/** A ordem em que o título fala delas; o que não serve no lugar (a própria versão, Android no iPhone) fica de fora. */
const OFERTAS: Readonly<Record<LugarDoCartao, readonly VersaoDoStreemu[]>> = {
  app: ["android", "web"], computador: ["windows", "android"], android: ["android", "windows"], iphone: ["windows"],
};

export function versoesDoCartao(lugar: LugarDoCartao, faltam: readonly string[]): readonly VersaoDoStreemu[] {
  return OFERTAS[lugar].filter((v) => faltam.includes(v));
}

/** Ex.: no app, faltando só o navegador → "O Streemu também está no navegador". `versoes` não pode vir vazio. */
export function tituloDoCartao(lugar: LugarDoCartao, versoes: readonly VersaoDoStreemu[]): string {
  if (lugar === "app") {
    const onde = versoes.map((v) => (v === "web" ? "no navegador" : "no celular")).join(" e ");
    return `O Streemu também está ${onde}`;
  }
  const para = versoes.map((v) => (v === "windows" ? "Windows" : "Android")).join(" e ");
  return `O Streemu também tem app para ${para}`;
}

/**
 * Transmitindo ou assistindo o cartão espera (num filme, quem segura é o app). Um convite, pedido ou aviso de atenção na tela também: um chamado de cada vez.
 * Com a sala fora do ar (reconectando, outra aba) as lives não vêm, mas a pessoa pode estar assistindo: espera. Sem grupo não há o que esperar.
 */
export function seguraOCartao(e: EstadoDoInicio): boolean {
  return e.sala.situacao === "fora" || e.aviso?.atencao === true || e.minha !== null || e.convites.length > 0 || e.lives.some((l) => l.vendo || l.abrindo);
}

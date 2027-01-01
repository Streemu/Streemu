// "Em outros aparelhos" (spec 063, seção 3), sem DOM: as versões que a pessoa NÃO está usando e o que dá para fazer com cada uma neste aparelho.

import type { Aparelho } from "./captura-web";

export type VersaoDoStreemu = "android" | "windows" | "web";
export type AcaoDoAparelho = "qr" | "abrir" | "baixar" | "enviar";

export interface LinhaDeAparelho {
  readonly versao: VersaoDoStreemu;
  readonly acao: AcaoDoAparelho;
}

export const VERSOES: Readonly<Record<VersaoDoStreemu, { readonly nome: string; readonly frase: string }>> = {
  android: { nome: "Android", frase: "Assista e transmita do celular." },
  windows: { nome: "Windows", frase: "O app completo, no computador." },
  web: { nome: "Navegador", frase: "Sem instalar nada." },
};

/** O visual do botão e o nome para o leitor de tela, que leva a versão: há um "Baixar" em mais de uma linha conforme o aparelho. */
export const ROTULOS: Readonly<Record<AcaoDoAparelho, string>> = { qr: "Mostrar QR code", abrir: "Abrir", baixar: "Baixar", enviar: "Enviar link" };

export function nomeDoBotao(versao: VersaoDoStreemu, acao: AcaoDoAparelho): string {
  const nome = VERSOES[versao].nome;
  return { qr: `${ROTULOS.qr} para ${nome}`, abrir: `${ROTULOS.abrir} no ${nome}`, baixar: `${ROTULOS.baixar} para ${nome}`, enviar: `${ROTULOS.enviar} do ${nome}` }[acao];
}

/** O endereço que vira QR e que se copia: fixo, por isso a imagem vai pronta no pacote (qr-android.gerado.ts). */
export const LINK_DO_ANDROID = "https://www.streemu.com.br/baixar/android";
/** Para o Windows vai o site, e não o instalador: o link pode ser aberto no próprio celular. */
export const LINK_DO_SITE = "https://www.streemu.com.br/";
/** Relativo: quem baixa está no próprio site. */
export const CAMINHO_DE_BAIXAR: Readonly<Partial<Record<VersaoDoStreemu, string>>> = { android: "/baixar/android", windows: "/baixar/instalador" };

const qr: LinhaDeAparelho = { versao: "android", acao: "qr" };

/** O iPad se anuncia como Mac, mas tem vários toques. */
export const ehIphoneOuIpad = ({ userAgent, maxTouchPoints = 0 }: Aparelho): boolean => /iPhone|iPad|iPod/i.test(userAgent) || (/Macintosh/.test(userAgent) && maxTouchPoints > 1);
/** O tablet que pede o "site para computador" se anuncia como Linux; a plataforma, quando o navegador a diz, ainda é Android. */
export const ehAndroid = ({ userAgent, userAgentData }: Aparelho & { readonly userAgentData?: { readonly platform?: string } }): boolean => /Android/i.test(userAgent) || userAgentData?.platform === "Android";

/** @param temApp a página está dentro do app do Windows. */
export function linhasDeOutrosAparelhos(temApp: boolean, aparelho: Aparelho & { readonly userAgentData?: { readonly platform?: string } }): readonly LinhaDeAparelho[] {
  if (temApp) return [qr, { versao: "web", acao: "abrir" }];
  // o Streemu não tem versão para iPhone nem iPad, então só o Windows
  if (ehIphoneOuIpad(aparelho)) return [{ versao: "windows", acao: "enviar" }];
  if (ehAndroid(aparelho)) return [{ versao: "android", acao: "baixar" }, { versao: "windows", acao: "enviar" }];
  return [qr, { versao: "windows", acao: /Windows/.test(aparelho.userAgent) ? "baixar" : "enviar" }];
}

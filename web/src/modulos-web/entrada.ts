// O módulo `entrada` no navegador: só o passo 1 (o login é a página /entrar, que volta para /app). Sem código de 6 dígitos e sem endereço para copiar.

import type { EstadoDaEntrada } from "../telas/entrada-modelo";
import type { ModuloWeb } from "./canal";

export const URL_DO_LOGIN = "/entrar?destino=web&volta=/app";
export const DICA_DA_ENTRADA = "Se o login do Google não abrir, abra este endereço no Safari ou no Chrome.";

export function criarEntradaWeb(navegar: (url: string) => void): ModuloWeb {
  const estado: EstadoDaEntrada = { passo: 1, ocupado: false, dica: { texto: DICA_DA_ENTRADA, erro: false }, temEndereco: false };
  return {
    obter: () => estado,
    acoes: {
      entrar: () => navegar(URL_DO_LOGIN),
      privacidade: () => navegar("/privacidade"),
    },
  };
}

// As Configurações na casca: montadas na primeira visita; depois se refazem sozinhas por `tela.aberta`.

import { montarConfiguracoes } from "../config-tela";
import { el } from "../dom";
import { mostrarFalha } from "./base";
import type { TelaWeb } from "./tipos";

export const telaConfiguracoes: TelaWeb = {
  nome: "configuracoes",
  politica: "manter",
  criar({ motor, versaoApp, armazemDoPerfil }) {
    const elemento = el("div", "config-pagina");
    let montada = false;
    return {
      elemento,
      async abrir() {
        if (montada) return;
        montada = true;
        try { await montarConfiguracoes(elemento, motor, versaoApp, armazemDoPerfil); } catch (e) { montada = false; mostrarFalha(elemento, "as Configurações", e); }
      },
    };
  },
};

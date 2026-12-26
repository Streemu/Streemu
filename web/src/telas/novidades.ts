// As Novidades na casca: montadas na primeira visita; depois se refazem sozinhas por `novidades.aberta`.

import { el } from "../dom";
import { montarNovidades } from "../novidades-tela";
import { mostrarFalha } from "./base";
import type { TelaWeb } from "./tipos";

export const telaNovidades: TelaWeb = {
  nome: "novidades",
  politica: "manter",
  criar({ motor }) {
    const elemento = el("div", "pagina");
    let montada = false;
    return {
      elemento,
      async abrir() {
        if (montada) return;
        montada = true;
        try { await montarNovidades(elemento, motor); } catch (e) { montada = false; mostrarFalha(elemento, "as Novidades", e); }
      },
    };
  },
};

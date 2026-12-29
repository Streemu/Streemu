// O fichário na casca. É desmontado a cada saída: escondido com `hidden` ele seguia vivo (ambiência tocando nas outras telas, laço de quadros, motor da carta em ênfase, imagens grandes,
// atalhos na `window`). O armazém do perfil fica: ele guarda o modo leve e o som que o app já disse, e um novo deixaria o fichário mudo até o próximo aviso.

import { com, el } from "../dom";
import { criarTelaDoFichario, type TelaDoFichario } from "../fichario-tela";
import { criarArmazemDoPerfil, type ArmazemDoPerfil } from "../perfil-estado";
import type { TelaWeb } from "./tipos";

export const telaFichario: TelaWeb = {
  nome: "fichario",
  politica: "desmontar",
  criar({ motor, armazemDoPerfil, aoVoltarDoFichario }) {
    const elemento = el("div", "fich-pagina");
    let armazem: ArmazemDoPerfil | null = armazemDoPerfil ?? null;
    let montada: TelaDoFichario | null = null;
    return {
      elemento,
      async abrir(id, atelie) {
        if (motor.perfil === undefined) { elemento.replaceChildren(el("p", "pagina-apoio", "O fichário ainda não está nesta tela. Use o app por enquanto.")); return; }
        armazem ??= criarArmazemDoPerfil(motor.perfil);
        if (montada === null) {
          montada = criarTelaDoFichario(motor.perfil, { armazem, ...(aoVoltarDoFichario === undefined ? {} : { aoVoltar: aoVoltarDoFichario }) });
          elemento.replaceChildren(com(montada.elemento, { "aria-label": "Fichário" }));
        }
        const tela = montada;
        await tela.abrir(id ?? null, atelie);
        if (atelie === undefined && montada === tela) tela.elemento.querySelector<HTMLElement>('[data-foco="voltar"]')?.focus(); // saiu durante a leitura: a tela já foi desmontada e o foco não pode ir para ela
      },
      desmontar() {
        const tela = montada;
        montada = null;
        try { tela?.desmontar(); } finally { elemento.replaceChildren(); }
      },
    };
  },
};

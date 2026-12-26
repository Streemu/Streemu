// O Perfil do navegador: o mesmo cartão de nome, foto e conta das Configurações do app (perfil-conta.ts), em uma tela própria.

import { el } from "../dom";
import { criarContaDoPerfil, type ContaDoPerfil } from "../perfil-conta";
import type { EstadoDaMinhaConta } from "../perfil-conta-modelo";
import { criarPagina } from "./base";
import type { TelaWeb } from "./tipos";

export const telaPerfilWeb: TelaWeb = {
  nome: "perfil",
  politica: "manter",
  criar({ motor }) {
    const pagina = criarPagina({ titulo: "Perfil", icone: "pessoa" });
    let conta: ContaDoPerfil | null = null;
    return {
      elemento: pagina.elemento,
      abrir() {
        if (conta === null) {
          conta = criarContaDoPerfil(motor.modulo<EstadoDaMinhaConta>("minhaconta"));
          pagina.corpo.append(el("div", "perfil-tela", undefined, [conta.topo, conta.rodape]));
        }
        conta.mostrar();
      },
    };
  },
};

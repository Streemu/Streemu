// O módulo `entrada` de mentira (prova no navegador e testes): nada de navegador nem servidor. O código 000000 é recusado, para ver o estado de erro.

import type { EstadoDaEntrada } from "../telas/entrada-modelo";
import { ErroDaPonte } from "../ponte";
import type { ModuloFalso } from "./canal";

type Estado = { -readonly [K in keyof EstadoDaEntrada]: EstadoDaEntrada[K] };

export const entradaFalsa: ModuloFalso<Estado> = {
  estado: () => ({ passo: 1, ocupado: false, dica: null, temEndereco: false }),
  acoes: {
    entrar(e) {
      e.passo = 2;
      e.dica = { texto: "O navegador abriu: entre ou crie a conta por lá e digite aqui o código de 6 dígitos.", erro: false };
    },
    codigo(e, dados) {
      const codigo = dados["codigo"];
      if (typeof codigo !== "string" || codigo === "") throw new ErroDaPonte("requisicao_invalida", "O pedido da tela veio fora do formato.");
      e.dica = codigo === "000000"
        ? { texto: "O servidor não aceitou o código. Tente de novo.", erro: true }
        : { texto: "Prova: o app entraria na conta agora.", erro: false };
    },
    privacidade: () => ({}),
    copiarEndereco: () => ({}),
  },
};

import type { EstadoDosAjustes } from "../contrato";
import type { ModuloFalso } from "./canal";

type Mutavel = { firewall: { estado: EstadoDosAjustes["firewall"]["estado"]; frase: string; ocupado: boolean } };

/** O módulo `ajustes` de mentira: o Firewall começa sem permissão e "Liberar agora" o libera. */
export const ajustesFalso: ModuloFalso<Mutavel> = {
  estado: () => ({ firewall: { estado: "semRegra", frase: "Ainda sem permissão nesta rede. Libere se os amigos não chegarem até você.", ocupado: false } }),
  acoes: {
    verSelo: () => ({}),
    verReacoes: () => ({}),
    conferirFirewall: () => ({}),
    abrirNavegador: () => ({}),
    copiarLinkAndroid: () => ({}),
    firewall: (e) => { e.firewall = { estado: "liberado", frase: "Liberado: os amigos conseguem chegar até você.", ocupado: false }; },
  },
};

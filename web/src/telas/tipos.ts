// O contrato de uma tela da casca. Cada tela vive em `telas/<nome>.ts` (que importa o próprio `<nome>.css`) e entra em `telas/registro.ts` em uma linha.

import type { AbaDoAtelie } from "../atelie-modelo";
import type { Motor } from "../contrato";
import type { ArmazemDoPerfil } from "../perfil-estado";

export interface ContextoDaTela {
  readonly motor: Motor;
  readonly versaoApp: string;
  readonly armazemDoPerfil?: ArmazemDoPerfil;
  /** Só a casca de prova do navegador o dá: com ele o fichário mostra "Voltar". */
  readonly aoVoltarDoFichario?: () => void;
}

export interface InstanciaDaTela {
  /** O contêiner da tela. Entra na página uma vez, escondido, e fica: quem mostra e esconde é a troca de telas. */
  readonly elemento: HTMLElement;
  /** A tela passou a estar à vista (ou o app pediu outro `id`). Monte aqui, na primeira vez e depois de `desmontar`; atualize o estado nas outras. `atelie`: o fichário já abre com o Ateliê nessa aba. */
  abrir(id?: string, atelie?: AbaDoAtelie): void | Promise<void>;
  /** Saiu de vista (outra tela, ou o app foi para o WinForms). */
  sair?(): void;
  /** Só com `politica: "desmontar"`: solta som, laços, imagens e ouvintes e esvazia o `elemento`. Tem de ser seguro chamar de novo. */
  desmontar?(): void;
}

export interface TelaWeb {
  /** O mesmo nome da rota no app (`Ui/Web/RotasDaCasca.cs`). */
  readonly nome: string;
  /** `manter`: fica montada escondida (leve). `desmontar`: é solta a cada saída (som, animação, imagem grande). */
  readonly politica: "manter" | "desmontar";
  /** Chamado uma vez, ao abrir a casca: tem de ser barato (o trabalho é do `abrir`). */
  criar(ctx: ContextoDaTela): InstanciaDaTela;
}

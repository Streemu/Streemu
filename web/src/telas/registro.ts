// As telas que a página tem, na ordem em que entram no documento. Tela nova: `telas/<nome>.ts` e uma linha aqui.

import { telaArquivos } from "./arquivos";
import { telaApoiar } from "./apoiar";
import { telaCinema } from "./cinema";
import { telaConfiguracoes } from "./configuracoes";
import { telaEntrada } from "./entrada";
import { telaFichario } from "./fichario";
import { telaGrupos } from "./grupos";
import { telaInicio } from "./inicio";
import { telaMumu } from "./mumu";
import { telaNovidades } from "./novidades";
import { telaPalco } from "./palco";
import { telaTransmitir } from "./transmitir";
import type { TelaWeb } from "./tipos";

export const TELAS: readonly TelaWeb[] = [
  telaNovidades,
  telaConfiguracoes,
  telaFichario,
  telaInicio,
  telaArquivos,
  telaTransmitir,
  telaGrupos,
  telaEntrada,
  telaMumu,
  telaApoiar,
  telaCinema,
  telaPalco,
];

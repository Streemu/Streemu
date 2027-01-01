// Os módulos de mentira das telas (prova no navegador). Tela nova: o arquivo `modulos-falsos/<nome>.ts` exporta um `ModuloFalso` e entra aqui em uma linha.

import { ajustesFalso } from "./ajustes";
import { MODULOS_DE_ARQUIVOS } from "./arquivos";
import type { ModuloFalso } from "./canal";
import { cinemaFalso } from "./cinema";
import { gruposFalsos } from "./grupos";
import { transmitirFalso } from "./transmitir";
import { detalhesFalso } from "./detalhes";
import { inicioFalso } from "./inicio";
import { outrasVersoesFalso } from "./outras-versoes";
import { entradaFalsa } from "./entrada";
import { minhaContaFalsa } from "./minhaconta";
import { apoiarFalso } from "./apoiar";
import { avisosFalso } from "./avisos";
import { mumuFalso } from "./mumu";
import { palcoFalso } from "./palco";
import { reacoesFalso } from "./reacoes";
import { emotesFalso } from "./emotes";
import { emotesDoGrupoFalso } from "./emotesgrupo";

export const MODULOS_FALSOS: Readonly<Record<string, ModuloFalso<any>>> = {
  ajustes: ajustesFalso,
  detalhes: detalhesFalso,
  inicio: inicioFalso,
  outrasversoes: outrasVersoesFalso,
  ...MODULOS_DE_ARQUIVOS,
  transmitir: transmitirFalso,
  grupos: gruposFalsos,
  entrada: entradaFalsa,
  minhaconta: minhaContaFalsa,
  apoiar: apoiarFalso,
  avisos: avisosFalso,
  mumu: mumuFalso,
  cinema: cinemaFalso,
  palco: palcoFalso,
  reacoes: reacoesFalso,
  emotes: emotesFalso,
  emotesgrupo: emotesDoGrupoFalso,
};

// As telas da casca na mesma página: cada uma é criada escondida e a troca mostra uma por vez (telas/registro.ts diz quais; telas/troca.ts, as regras). A casca da barra lateral (F8a) as usa
// no elemento da direita, e o app, direto na raiz.

import { montarAvisos } from "./avisos-central";
import type { Motor } from "./contrato";
import type { ArmazemDoPerfil } from "./perfil-estado";
import { cancelarPerguntasLocais } from "./dialogo";
import { el } from "./dom";
import { relatar } from "./erros";
import { mostrarFalha } from "./telas/base";
import { TELAS } from "./telas/registro";
import type { TelaWeb } from "./telas/tipos";
import { criarTrocaDeTelas, instanciaSegura, type TelasDaCasca } from "./telas/troca";

export type { TelasDaCasca } from "./telas/troca";
export { mostrarFalha } from "./telas/base";

export interface OpcoesDasTelasDaCasca {
  /** Com ele o fichário mostra "Voltar" (a casca de prova do navegador); no app a barra lateral é o caminho. */
  readonly aoVoltarDoFichario?: () => void;
  /** Telas que entram no lugar das de mesmo nome do registro (o navegador troca o palco do mpv pelo dele). */
  readonly trocadas?: readonly TelaWeb[];
  /** Telas que só este hospedeiro tem (o Perfil do navegador). */
  readonly extras?: readonly TelaWeb[];
}

export function montarTelasDaCasca(raiz: HTMLElement, motor: Motor, versaoApp: string, armazemDoPerfil?: ArmazemDoPerfil, opcoes: OpcoesDasTelasDaCasca = {}): TelasDaCasca {
  const ctx = {
    motor, versaoApp,
    ...(armazemDoPerfil === undefined ? {} : { armazemDoPerfil }),
    ...(opcoes.aoVoltarDoFichario === undefined ? {} : { aoVoltarDoFichario: opcoes.aoVoltarDoFichario }),
  };
  const falhou = (elemento: HTMLElement, e: unknown): void => { console.warn("[casca] uma tela falhou", e); relatar(e, "tela"); mostrarFalha(elemento, "esta tela", e); };
  const trocadas = new Map((opcoes.trocadas ?? []).map((t) => [t.nome, t]));
  const montadas = [...TELAS.map((t) => trocadas.get(t.nome) ?? t), ...(opcoes.extras ?? [])].map((t) => ({ nome: t.nome, politica: t.politica, instancia: instanciaSegura(t, ctx, () => el("div", "pagina"), falhou) }));
  const avisos = montarAvisos(raiz, motor); // as faixas do topo, a central do sino e, embaixo, o corpo onde as telas entram
  for (const { instancia } of montadas) { instancia.elemento.hidden = true; avisos.corpo.append(instancia.elemento); }
  const troca = criarTrocaDeTelas(montadas, { aoDeixar: cancelarPerguntasLocais });
  return {
    async abrir(nome, id, atelie) {
      const abriu = troca.abrir(nome, id, atelie);
      if (TELAS.some((t) => t.nome === nome)) avisos.controle.telaAberta(nome);
      return abriu;
    },
    esconder() { troca.esconder(); avisos.controle.saiu(); },
    saiuDeVista() { troca.saiuDeVista(); avisos.controle.saiu(); },
  };
}

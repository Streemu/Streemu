// Junta os módulos que o navegador atende (`entrada`, `grupos`, `inicio`) sobre a sessão, as rotas de grupos e a sala. Os outros módulos do app recusam (canal.ts).

import type { Armazem } from "../armazem-web";
import { criarGrade, type Grade } from "../assistir-grade";
import type { EventosDoPar, ParDeMidia } from "../assistir-web";
import type { PedidoDeDialogo, TipoDeAviso } from "../contrato";
import type { RespostaDeDialogo } from "../dialogo";
import { criarGruposWeb } from "../grupos-web";
import { criarEntradaPeloLink, type TelaDoLink } from "../link-da-live";
import { preferenciasWeb } from "../preferencias-web";
import type { SocketDaSala } from "../sala-web";
import { criarSessaoWeb, type Buscar } from "../sessao-web";
import { criarCanalWeb, type CanalWeb } from "./canal";
import { criarContaESalas, type ContaESalas } from "./conta-e-salas";
import { criarEntradaWeb } from "./entrada";
import { criarGruposDoNavegador, type GruposDoNavegador } from "./grupos";
import { criarInicioWeb } from "./inicio";
import { criarMinhaContaWeb } from "./minhaconta";
import type { AbrirImagem } from "../foto-web";

export interface DependenciasDoNavegador {
  readonly buscar: Buscar;
  readonly origem: string;
  readonly abrirSocket: (url: string) => SocketDaSala;
  readonly agendar: (acao: () => void, ms: number) => () => void;
  readonly agora: () => number;
  readonly navegar: (url: string) => void;
  /** A conexão de mídia de verdade (par-web.ts); os testes põem uma falsa. */
  readonly abrirPar: (eventos: EventosDoPar) => Promise<ParDeMidia>;
  readonly novaSessao: () => string;
  readonly irAoPalco: () => void;
  readonly semSuporte: () => string | null;
  readonly copiar: (texto: string) => Promise<void>;
  readonly perguntar: (pedido: PedidoDeDialogo) => Promise<RespostaDeDialogo>;
  readonly avisar: (texto: string, tipo: TipoDeAviso) => void;
  readonly armazem: Armazem;
  /** A foto do perfil: abrir a imagem e escolher o arquivo (canvas-web.ts). */
  readonly abrirImagem: AbrirImagem;
  readonly escolherArquivo: () => Promise<Blob | null>;
}

export interface ModulosDoNavegador {
  readonly canal: CanalWeb;
  readonly salas: ContaESalas;
  readonly grupos: GruposDoNavegador;
  /** As lives abertas neste navegador. */
  readonly grade: Grade;
  /** Usa o código do link da live guardado nesta aba, se houver e a conta estiver carregada (spec 059). */
  entrarPeloLink(abrirTela: (tela: TelaDoLink) => void): Promise<void>;
  /** A opção local "Animações leves" mudou: a Início redesenha. */
  mudouAConfig(): void;
}

export function criarModulosDoNavegador(deps: DependenciasDoNavegador): ModulosDoNavegador {
  const canal = criarCanalWeb();
  const sessao = criarSessaoWeb(deps.buscar);
  const salas = criarContaESalas({ sessao, origem: deps.origem, abrirSocket: deps.abrirSocket, agendar: deps.agendar });
  const preferencias = (conta: string) => preferenciasWeb(deps.armazem, conta);
  const api = criarGruposWeb(deps.buscar);
  const grupos = criarGruposDoNavegador({
    salas, api, canal, origem: deps.origem, copiar: deps.copiar, perguntar: deps.perguntar, avisar: deps.avisar,
    agora: deps.agora, agendar: deps.agendar, preferencias,
  });
  const grade = criarGrade({ salas, abrirPar: deps.abrirPar, agendar: deps.agendar, novaSessao: deps.novaSessao });
  salas.aoSinal(grade);
  const entrarPeloLink = criarEntradaPeloLink({ salas, grade, entrar: (codigo) => api.entrarPeloLink(codigo), agendar: deps.agendar, perguntar: deps.perguntar, avisar: deps.avisar });
  // a sessão acabou: nada de vídeo continuando atrás da Entrada
  salas.aoMudar(() => { if (salas.situacao.tipo === "deslogada") grade.pararTodas(); });
  const inicio = criarInicioWeb({
    salas, canal, grade, irAoPalco: deps.irAoPalco, semSuporte: deps.semSuporte, agora: deps.agora, agendar: deps.agendar, preferencias,
    leve: () => deps.armazem.ler("streemu.config.animacoesLeves") === "1",
  });
  canal.registrar("entrada", criarEntradaWeb(deps.navegar));
  canal.registrar("grupos", grupos);
  canal.registrar("inicio", inicio);
  canal.registrar("minhaconta", criarMinhaContaWeb({ buscar: deps.buscar, salas, canal, abrirImagem: deps.abrirImagem, escolherArquivo: deps.escolherArquivo, navegar: deps.navegar }));
  return { canal, salas, grupos, grade, entrarPeloLink, mudouAConfig: () => inicio.atualizar() };
}

// Junta os módulos que o navegador atende (`entrada`, `grupos`, `inicio`) sobre a sessão, as rotas de grupos e a sala. Os outros módulos do app recusam (canal.ts).

import type { Armazem } from "../armazem-web";
import type { Captura, Qualidade } from "../captura-web";
import { criarGrade, type Grade } from "../assistir-grade";
import type { EventosDoPar, ParDeMidia } from "../assistir-web";
import type { PedidoDeDialogo, TipoDeAviso } from "../contrato";
import type { RespostaDeDialogo } from "../dialogo";
import { criarGruposWeb } from "../grupos-web";
import { criarEntradaPeloLink, type TelaDoLink } from "../link-da-live";
import { copiarLinkDaMinhaLive, type GrupoDoLink } from "../link-da-minha-live";
import { preferenciasWeb } from "../preferencias-web";
import type { SocketDaSala } from "../sala-web";
import { criarSessaoWeb, type Buscar } from "../sessao-web";
import { criarAnfitriao, type Anfitriao, type EventosDoAnfitriao, type ParDoAnfitriao } from "../transmitir-web";
import { criarCanalWeb, type CanalWeb } from "./canal";
import { criarContaESalas, type ContaESalas } from "./conta-e-salas";
import { criarEntradaWeb } from "./entrada";
import { criarGruposDoNavegador, type GruposDoNavegador } from "./grupos";
import { criarInicioWeb } from "./inicio";
import { criarMinhaContaWeb } from "./minhaconta";
import { criarOutrasVersoesWeb } from "./outras-versoes";
import { ligarUsoWeb, type UsoWeb } from "./uso";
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
  /** Transmitir: o seletor do navegador (captura-web.ts), a conexão com cada espectador (par-web.ts) e o id da live. */
  readonly capturar: (qualidade: Qualidade) => Promise<Captura | null>;
  readonly abrirParAnfitriao: (eventos: EventosDoAnfitriao) => Promise<ParDoAnfitriao>;
  readonly novaSala: () => string;
  /** Só no computador, com um navegador que captura a tela. */
  readonly podeTransmitir: () => boolean;
  /** Com vários grupos, o menu "Link para qual grupo?"; `null` = fechou sem escolher. */
  readonly escolherGrupo: (grupos: readonly GrupoDoLink[]) => Promise<string | null>;
}

export interface ModulosDoNavegador {
  readonly canal: CanalWeb;
  readonly salas: ContaESalas;
  readonly grupos: GruposDoNavegador;
  /** As lives abertas neste navegador. */
  readonly grade: Grade;
  /** A minha transmissão por este navegador. */
  readonly anfitriao: Anfitriao;
  /** O pulso de uso desta página (uso.ts). */
  readonly uso: UsoWeb;
  /** "Copiar link" da minha live. */
  copiarLinkDaLive(): Promise<void>;
  /** Usa o código do link da live guardado nesta aba, se houver e a conta estiver carregada (spec 059). */
  entrarPeloLink(abrirTela: (tela: TelaDoLink) => void): Promise<void>;
  /** A opção local "Animações leves" mudou: a Início redesenha. */
  mudouAConfig(): void;
  /** A página foi para o segundo plano ou voltou: depois de meia hora, é como abri-la de novo (o cartão das outras versões). */
  visibilidade(aVista: boolean): void;
  /** A casca trocou de tela (o cartão das outras versões só consulta com o Início à vista). */
  telaAtual(nome: string): void;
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
  const anfitriao = criarAnfitriao({ salas, capturar: deps.capturar, abrirPar: deps.abrirParAnfitriao, novaSala: deps.novaSala, agora: deps.agora, agendar: deps.agendar });
  salas.aoSinal(anfitriao);
  const uso = ligarUsoWeb({ salas, grade, anfitriao, agora: deps.agora, agendar: deps.agendar });
  const copiarLinkDaLive = (): Promise<void> => copiarLinkDaMinhaLive({
    grupos: () => (salas.situacao.tipo === "logada" ? salas.situacao.grupos : []),
    noAr: () => anfitriao.estado.tipo === "noAr",
    criar: (id) => api.criarLinkDaLive(id), escolher: deps.escolherGrupo, copiar: deps.copiar, perguntar: deps.perguntar, avisar: deps.avisar,
  });
  // a sessão acabou: nada de vídeo continuando atrás da Entrada, nem captura ligada. Sem grupo nenhum, não há para quem transmitir
  salas.aoMudar(() => {
    const s = salas.situacao;
    if (s.tipo === "deslogada") grade.pararTodas();
    if (s.tipo === "deslogada" || (s.tipo === "logada" && s.grupos.length === 0 && anfitriao.estado.tipo === "noAr")) anfitriao.encerrar();
  });
  const inicio = criarInicioWeb({
    salas, canal, grade, irAoPalco: deps.irAoPalco, semSuporte: deps.semSuporte, agora: deps.agora, agendar: deps.agendar, preferencias,
    leve: () => deps.armazem.ler("streemu.config.animacoesLeves") === "1",
    anfitriao, podeTransmitir: deps.podeTransmitir, copiarLinkDaLive,
  });
  const outrasVersoes = criarOutrasVersoesWeb({ buscar: deps.buscar, armazem: deps.armazem, salas, canal, agora: deps.agora, agendar: deps.agendar });
  canal.registrar("outrasversoes", outrasVersoes);
  canal.registrar("entrada", criarEntradaWeb(deps.navegar));
  canal.registrar("grupos", grupos);
  canal.registrar("inicio", inicio);
  canal.registrar("minhaconta", criarMinhaContaWeb({ buscar: deps.buscar, salas, canal, abrirImagem: deps.abrirImagem, escolherArquivo: deps.escolherArquivo, navegar: deps.navegar }));
  return { canal, salas, grupos, grade, anfitriao, uso, copiarLinkDaLive, entrarPeloLink, mudouAConfig: () => inicio.atualizar(), visibilidade: outrasVersoes.visibilidade, telaAtual: (nome) => outrasVersoes.naInicio(nome === "inicio") };
}

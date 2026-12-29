// A central do sino e as faixas do topo (módulo `avisos`; CONTRATO-INTERFACE, "Fatia F"): o formato do estado e as regras de quando a central aparece. Sem DOM, para os testes.

import type { Modulo } from "./modulo";
import type { NomeDeIcone } from "./icones";

export interface LinhaDaAtividade {
  readonly texto: string;
  readonly quando: string;
  readonly tipo: string;
  /** Só com mais de um grupo. */
  readonly grupo: string | null;
  readonly novo: boolean;
  /** Linha que leva a algum lugar: o grupo cujo painel de emotes o "Ver" abre (spec 061). */
  readonly emotesDe?: string | null;
}

export interface FaixaDeAtualizacao {
  readonly texto: string;
  /** O que mudou nesta versão. */
  readonly notas: string;
  readonly botao: string;
  readonly ocupado: boolean;
}

export interface FaixaDeDiagnostico {
  readonly texto: string;
  readonly detalhe: string;
  readonly desligar: boolean;
  readonly saibaMais: boolean;
}

export interface EstadoDosAvisos {
  readonly aberta: boolean;
  /** A tela sobre a qual a central foi aberta. */
  readonly sobre: string | null;
  readonly silencio: { readonly ativo: boolean; readonly texto: string; readonly prazos: readonly string[] };
  readonly atividades: readonly LinhaDaAtividade[];
  readonly vazio: string;
  readonly temaClaro: boolean;
  readonly atualizacao: FaixaDeAtualizacao | null;
  readonly diagnostico: FaixaDeDiagnostico | null;
}

export function iconeDaAtividade(tipo: string): NomeDeIcone {
  switch (tipo) {
    case "live": case "live_fim": return "transmitir";
    case "filme": return "cinema";
    case "assistindo": return "olho";
    case "emote": return "reagir"; // "Fulano adicionou :festa:" (spec 061), só para o dono do grupo
    default: return "grupos";
  }
}

export interface VistaDosAvisos {
  readonly estado: EstadoDosAvisos | undefined;
  /** A central está à vista (o app a abriu sobre a tela de agora e a pessoa não a fechou). */
  readonly central: boolean;
}

export interface ControleDosAvisos {
  iniciar(): void;
  /** A tela da casca à vista agora. */
  telaAberta(nome: string): void;
  /** A casca saiu da vista (palco ou outra tela do app). */
  saiu(): void;
  /** A pessoa fechou a central (botão, Esc ou clique fora). */
  fechar(): void;
  agir(acao: string, dados?: object): void;
}

/** A regra da central: aparece só sobre a tela em que foi aberta; trocar de tela a fecha. */
export function criarControleDosAvisos(modulo: Modulo<EstadoDosAvisos>, desenhar: (vista: VistaDosAvisos) => void, falhou: (erro: unknown) => void): ControleDosAvisos {
  let estado: EstadoDosAvisos | undefined;
  let tela: string | null = null;
  let fechando = false;
  const visivel = (): boolean => estado !== undefined && estado.aberta && !fechando && tela !== null && estado.sobre === tela;
  const redesenhar = (): void => desenhar({ estado, central: visivel() });
  modulo.aoMudar((novo) => {
    estado = novo;
    if (!novo.aberta) fechando = false;
    redesenhar();
  });
  const agir = (acao: string, dados: object = {}): Promise<unknown> => modulo.acao(acao, dados);
  const fecharNoApp = (): void => {
    fechando = true;
    redesenhar();
    void agir("fechar").catch((e) => { fechando = false; redesenhar(); falhou(e); });
  };
  return {
    iniciar() { void modulo.obter().catch(() => { /* motor sem módulos (site): sem central nem faixas */ }); },
    telaAberta(nome) {
      tela = nome;
      if (estado?.aberta && estado.sobre !== nome) fecharNoApp();
      else redesenhar();
    },
    saiu() {
      tela = null;
      if (estado?.aberta) fecharNoApp();
      else redesenhar();
    },
    fechar() { fecharNoApp(); },
    agir(acao, dados) { void agir(acao, dados).catch(falhou); },
  };
}

// O envelope da ponte entre a interface e o app (docs/CONTRATO-INTERFACE.md, seção 1; spec 048, seção 5).
// Uma mensagem por vez, em JSON, com no máximo 1 MiB. O app valida de novo tudo o que recebe (CONTRATO, seção 2, regra 7):
// estes tipos só ajudam quem escreve a tela; não são prova de nada.

import type {
  AbaDeConfig, AcaoDoDiagnostico, CategoriaDeConfig, ChaveEditavel, EscolhaDoPerfil, ModoDoDiagnostico, NomeDeTela, PessoaDoPerfil, QuemMudou,
  RespostaConfig, RespostaDiagnostico, RespostaFichario, RespostaNovidades, RespostaPerfilProprio,
} from "./contrato";

/** A versão do contrato que esta interface fala (`v` do envelope). O motor recusa versão maior com `versao_nao_suportada`. */
export const VERSAO_CONTRATO = 1;

/** O teto de uma mensagem, em bytes UTF-8 (o mesmo da sala, CONTRATO seção 1). */
export const TETO_BYTES = 1024 * 1024;

/** UI → motor. `id` é uma string única por pedido; a resposta o repete em `re`. */
export interface Comando<T extends string = string, D = unknown> {
  readonly v: number;
  readonly id: string;
  readonly tipo: T;
  readonly dados: D;
}

/** O erro de uma resposta: `codigo` é fixo (a tela decide pelo código); `frase` é texto em pt-BR para mostrar, com o motivo e a próxima ação. */
export interface Erro {
  readonly codigo: string;
  readonly frase: string;
}

/** Motor → UI, resposta a um comando. */
export type Resposta<D = unknown> =
  | { readonly v: number; readonly re: string; readonly ok: true; readonly dados: D }
  | { readonly v: number; readonly re: string; readonly ok: false; readonly erro: Erro };

/** Motor → UI, um fato (sem pedido). */
export interface Evento<T extends string = string, D = unknown> {
  readonly v: number;
  readonly tipo: T;
  readonly dados: D;
}

export type NomeDoTema = "claro" | "escuro";

export interface IniciarEntrada {
  readonly interface: "app" | "web";
  readonly versaoUi: string;
}

export interface IniciarSaida {
  readonly versaoApp: string;
  readonly versaoContrato: number;
  /** As chaves da seção 4 do contrato (`transmitir`, `audioDoJogo`...). No app todas valem. */
  readonly capacidades: Readonly<Record<string, boolean>>;
  /** Quando uma capacidade é falsa, o motivo para mostrar (vazio no app). */
  readonly bloqueadas: Readonly<Record<string, string>>;
  readonly tema: NomeDoTema;
  /** A tela da casca que está à vista agora (F6, PROPOSTA ao dono do Motor): a página abre nela, sem depender de um `tela.aberta` que já passou. Ausente quando nenhuma. */
  readonly tela?: string;
}

/**
 * Os comandos que existem, com a entrada e a saída de cada um: a lista fechada do contrato (seção 2, regra 1).
 * `app.iniciar` está implementado no app (F3); `novidades.obter` e `novidades.vistas` também (F5, `Ui/Web/Ponte.Novidades.cs`), a PROPOSTA ao dono do Motor
 * (docs/CONTRATO-INTERFACE.md, 3.5). `novidades.vistas` é para quem lê fora da janela do app: no app quem marca é o C#, ao SAIR da tela.
 */
export interface Comandos {
  "app.iniciar": { entrada: IniciarEntrada; saida: IniciarSaida };
  "novidades.obter": { entrada: Record<string, never>; saida: RespostaNovidades };
  "novidades.vistas": { entrada: { readonly chaves: readonly string[] }; saida: Record<string, never> };
  /** F6 (`Ui/Web/Ponte.Config.cs`, CONTRATO 3.8): `config.obter` e `config.definir` (na F6b só `dicasDeUso`, `animacoesLeves` e `avisosDesligados`, booleanos). */
  "config.obter": { entrada: Record<string, never>; saida: RespostaConfig };
  "config.definir": { entrada: { readonly chave: ChaveEditavel; readonly valor: boolean }; saida: { readonly valor: boolean } };
  /** PROPOSTA (F6a): abre a categoria na tela WinForms de Configurações (enquanto a web não a tem inteira). */
  "config.abrirNoApp": { entrada: { readonly categoria: CategoriaDeConfig }; saida: Record<string, never> };
  /** PROPOSTA (plano 048): a página avisa a aba das Configurações que mostrou, só para a telemetria. `ms` é opcional (só na troca de aba: clique até a pintura; de 0 a 60000). O app recusa fora das Configurações. */
  "config.categoria": { entrada: { readonly pagina: AbaDeConfig; readonly ms?: number }; saida: Record<string, never> };
  /** PROPOSTA (F6a): leva a pessoa a outra tela da casca (hoje só `novidades`). */
  "tela.abrir": { entrada: { readonly tela: NomeDeTela }; saida: Record<string, never> };
  /** F9 (`Ui/Web/Ponte.Diagnostico.cs`, CONTRATO 3.8): o Diagnóstico das Configurações. Tudo em lista fechada ou número. */
  "diag.obter": { entrada: Record<string, never>; saida: RespostaDiagnostico };
  "diag.definirModo": { entrada: { readonly modo: ModoDoDiagnostico }; saida: { readonly modo: ModoDoDiagnostico } };
  "diag.acao": { entrada: { readonly acao: AcaoDoDiagnostico }; saida: Record<string, never> };
  /** F7 (`Ui/Web/Ponte.Perfil.cs`, CONTRATO 3.9): o Perfil. A arte vai como `data:` PNG pequeno (nunca endereço nem bilhete). */
  "conta.visual.obter": { entrada: Record<string, never>; saida: RespostaPerfilProprio };
  "conta.visual.escolher": { entrada: EscolhaDoPerfil; saida: RespostaPerfilProprio };
  "sala.membros": { entrada: Record<string, never>; saida: { readonly membros: readonly PessoaDoPerfil[] } };
  "perfil.fichario": { entrada: { readonly id: string }; saida: RespostaFichario };
  "perfil.molduras": { entrada: Record<string, never>; saida: { readonly molduras: Readonly<Record<string, string>> } };
}

/** Os eventos que existem, com os dados de cada um. */
export interface Eventos {
  "app.tema": { readonly nome: NomeDoTema };
  /** A pessoa voltou à tela Novidades com a página já de pé (F5): pergunte `novidades.obter` de novo. Sem dados. */
  "novidades.aberta": Record<string, never>;
  /** F6 (PROPOSTA): as opções mudaram (pela página, pela tela WinForms ou por outra parte do app); os dados são os do `config.obter`. */
  "config.mudou": RespostaConfig;
  /** F6 (PROPOSTA): a pessoa entrou numa tela da casca; a página mostra a tela certa. O `novidades.aberta` segue valendo (compatibilidade da F5). */
  "tela.aberta": { readonly tela: string };
  /** F9 (PROPOSTA): o modo, o resumo, o interruptor da série ou o histórico do diagnóstico mudaram; os dados são os do `diag.obter`. */
  "diag.mudou": RespostaDiagnostico;
  /** F7 (PROPOSTA): algo do Perfil mudou (`quem`: `eu`, `sala` ou `fichario` com o `id`); a página pergunta de novo o que corresponde. */
  "perfil.mudou": { readonly quem: QuemMudou; readonly id?: string };
}

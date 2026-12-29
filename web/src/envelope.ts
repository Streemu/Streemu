// O envelope da ponte entre a interface e o app (docs/CONTRATO-INTERFACE.md, seção 1; spec 048, seção 5).
// Uma mensagem por vez, em JSON, com no máximo 1 MiB. O app valida de novo tudo o que recebe (CONTRATO, seção 2, regra 7):
// estes tipos só ajudam quem escreve a tela; não são prova de nada.

import type {
  AbaDeConfig, AcaoDoAtelie, AcaoDoDiagnostico, AtelieDoPerfil, ChaveEditavel, DestinoDoApp, EscolhaDoPerfil, EstadoDaBarra, IdDeCorDeFichario, ItemDaCarta, ModoDoDiagnostico, NomeDeTela, NovaDoPerfil, PessoaDoPerfil, QuemMudou, RetanguloCss, ValorDeConfig,
  RespostaConfig, RespostaDiagnostico, RespostaFichario, RespostaNovidades, RespostaPerfilProprio, PedidoDeDialogo, Rota, TipoDeAviso,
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
  /** F2 (PROPOSTA): a pessoa da tela à vista (o `fichario`); ausente = a própria. */
  readonly telaId?: string;
  /** As dicas da primeira vez do fichário que a pessoa já viu neste PC (ausente = o app não guarda: valem as do navegador). */
  readonly dicasVistas?: readonly string[];
}

/** O que a página relata de um erro dela. O app confere tudo de novo. */
export interface ErroDaPagina {
  readonly tipo: string;
  /** `arquivo.js:linha:coluna`, sem caminho nem endereço. */
  readonly onde?: string;
  readonly contexto: "inesperado" | "promessa" | "tela" | "ouvinte";
}

/**
 * Os comandos que existem, com a entrada e a saída de cada um: a lista fechada do contrato (seção 2, regra 1).
 * `app.iniciar` está implementado no app (F3); `novidades.obter` e `novidades.vistas` também (F5, `Ui/Web/Ponte.Novidades.cs`), a PROPOSTA ao dono do Motor
 * (docs/CONTRATO-INTERFACE.md, 3.5). `novidades.vistas` é para quem lê fora da janela do app: no app quem marca é o C#, ao SAIR da tela.
 */
export interface Comandos {
  "app.iniciar": { entrada: IniciarEntrada; saida: IniciarSaida };
  /** Um erro de JavaScript da própria página (`erros.ts`), para a telemetria `erro_web`. Só o nome do erro e arquivo:linha:coluna; nunca mensagem nem pilha. */
  "app.erroDaPagina": { entrada: ErroDaPagina; saida: Record<string, never> };
  "novidades.obter": { entrada: Record<string, never>; saida: RespostaNovidades };
  "novidades.vistas": { entrada: { readonly chaves: readonly string[] }; saida: Record<string, never> };
  /** F6 (`Ui/Web/Ponte.Config.cs`, CONTRATO 3.8): `config.obter` e `config.definir` (na F6b só `dicasDeUso`, `animacoesLeves` e `avisosDesligados`, booleanos). */
  "config.obter": { entrada: Record<string, never>; saida: RespostaConfig };
  "config.definir": { entrada: { readonly chave: ChaveEditavel; readonly valor: ValorDeConfig }; saida: { readonly valor: ValorDeConfig } };
  /** PROPOSTA (F6a): abre a categoria na tela WinForms de Configurações (enquanto a web não a tem inteira). */
  /** PROPOSTA (plano 048): a página avisa a aba das Configurações que mostrou, só para a telemetria. `ms` é opcional (só na troca de aba: clique até a pintura; de 0 a 60000). O app recusa fora das Configurações. */
  "config.categoria": { entrada: { readonly pagina: AbaDeConfig; readonly ms?: number }; saida: Record<string, never> };
  /** PROPOSTA (F6a): leva a pessoa a outra tela da casca (hoje só `novidades`). */
  "tela.abrir": { entrada: { readonly tela: NomeDeTela }; saida: Record<string, never> };
  /** Vai a uma tela qualquer do app, pelos mesmos métodos da barra lateral. */
  "tela.ir": { entrada: { readonly tela: Rota; readonly id?: string }; saida: Record<string, never> };
  /** A página recebeu um `dialogo.abrir` (a resposta vem depois, no `dialogo.responder`). */
  "dialogo.aberto": { entrada: { readonly id: string }; saida: Record<string, never> };
  /** A resposta de um `dialogo.abrir`; sem `botao` = cancelou. */
  "dialogo.responder": { entrada: { readonly id: string; readonly botao?: string; readonly texto?: string }; saida: Record<string, never> };
  /** CONTRATO 3.5: "Procurar atualização". O app aceita na hora e mostra o resultado nos próprios avisos (o mesmo do botão da tela WinForms). */
  "atualizacao.procurar": { entrada: Record<string, never>; saida: { readonly resultado: "procurando" } };
  /** F9 (`Ui/Web/Ponte.Diagnostico.cs`, CONTRATO 3.8): o Diagnóstico das Configurações. Tudo em lista fechada ou número. */
  "diag.obter": { entrada: Record<string, never>; saida: RespostaDiagnostico };
  "diag.definirModo": { entrada: { readonly modo: ModoDoDiagnostico }; saida: { readonly modo: ModoDoDiagnostico } };
  "diag.acao": { entrada: { readonly acao: AcaoDoDiagnostico }; saida: Record<string, never> };
  /** F7 (`Ui/Web/Ponte.Perfil.cs`, CONTRATO 3.9): o Perfil. A arte vai como `data:` PNG pequeno (nunca endereço nem bilhete). */
  "conta.visual.obter": { entrada: Record<string, never>; saida: RespostaPerfilProprio };
  "conta.visual.escolher": { entrada: EscolhaDoPerfil; saida: RespostaPerfilProprio };
  /** Spec 042, 7.8 (PROPOSTA): grava o destaque (até 3 insígnias da conta) e devolve o fichário próprio. */
  /** Spec 054 (PROPOSTA): a pessoa virou estas cartas no fichário; devolve o que ainda é novo. O app só aceita com o fichário ou as Configurações à vista. */
  "conta.insignia.vista": { entrada: { readonly ids: readonly string[] }; saida: { readonly novas: readonly NovaDoPerfil[] } };
  /** As dicas da primeira vez do fichário que a pessoa viu (só soma); devolve todas as guardadas neste PC. */
  "fichario.dicas.vistas": { entrada: { readonly ids: readonly string[] }; saida: { readonly vistas: readonly string[] } };
  "conta.destaque.definir": { entrada: { readonly insignias: readonly string[] }; saida: RespostaFichario };
  /** Spec 042, 7.9 e 057 (PROPOSTA): grava o fichário personalizado (`null` = padrão; tudo nulo limpa) e devolve o fichário próprio. */
  "fichario.visual.definir": { entrada: { readonly tipo: string | null; readonly cor: IdDeCorDeFichario | null; readonly nome: string | null; readonly bolso: string | null; readonly pingente: string | null; readonly fonte: string | null }; saida: RespostaFichario };
  /** Spec 057: as ações do Ateliê (`Ui/Web/Ponte.Perfil.cs`). A resposta só sai depois do servidor. */
  "atelie.acao": { entrada: AcaoDoAtelie; saida: { readonly atelie: AtelieDoPerfil } };
  "sala.membros": { entrada: Record<string, never>; saida: { readonly membros: readonly PessoaDoPerfil[]; readonly insigniaArtes?: Readonly<Record<string, string>> } };
  "perfil.fichario": { entrada: { readonly id: string }; saida: RespostaFichario };
  /** F2 (PROPOSTA): grava a ordem das insígnias obtidas e devolve o fichário próprio. */
  "fichario.ordem": { entrada: { readonly ordem: readonly string[] }; saida: RespostaFichario };
  /** T2 (PROPOSTA): o item que o motor da carta monta na carta em ênfase (`carta: null` = sem insígnia interativa). */
  "insignia.carta": { entrada: { readonly id: string; readonly dono?: string }; saida: { readonly carta: ItemDaCarta | null; readonly leve?: boolean; readonly som?: boolean; readonly transmitindo?: boolean; readonly foco?: boolean } };
  "perfil.molduras": { entrada: Record<string, never>; saida: { readonly molduras: Readonly<Record<string, string>> } };
  /** F8b (`Ui/Web/Ponte.Barra.cs`, CONTRATO 3.11): a barra lateral no app. */
  "barra.obter": { entrada: Record<string, never>; saida: EstadoDaBarra };
  "barra.ir": { entrada: { readonly destino: DestinoDoApp; readonly retangulo?: RetanguloCss; readonly id?: string; readonly categoria?: "perfil" }; saida: Record<string, never> };
  "barra.recolher": { entrada: { readonly recolhida: boolean }; saida: { readonly recolhida: boolean } };
  "barra.hover": { entrada: { readonly aberta: boolean; readonly retangulo?: RetanguloCss }; saida: { readonly aberta: boolean } };
  "barra.pronta": { entrada: Record<string, never>; saida: Record<string, never> };
  "sala.assistir": { entrada: { readonly id: string; readonly abrir: boolean }; saida: Record<string, never> };
  "sala.convidar": { entrada: { readonly id: string }; saida: Record<string, never> };
  "arquivo.enviar": { entrada: { readonly id: string }; saida: Record<string, never> };
}

/** Os eventos que existem, com os dados de cada um. */
export interface Eventos {
  "app.tema": { readonly nome: NomeDoTema };
  /** A pessoa voltou à tela Novidades com a página já de pé (F5): pergunte `novidades.obter` de novo. Sem dados. */
  "novidades.aberta": Record<string, never>;
  /** F6 (PROPOSTA): as opções mudaram (pela página, pela tela WinForms ou por outra parte do app); os dados são os do `config.obter`. */
  "config.mudou": RespostaConfig;
  /** F6 (PROPOSTA): a pessoa entrou numa tela da casca; a página mostra a tela certa. O `novidades.aberta` segue valendo (compatibilidade da F5). */
  "tela.aberta": { readonly tela: string; readonly id?: string; readonly atelie?: "nome" };
  /** PROPOSTA: o app saiu da casca para uma tela WinForms (a página fica escondida e é suspensa em 5 s); a página solta o que pesa. Sem dados. A volta é um `tela.aberta`. */
  "tela.fechada": Record<string, never>;
  /** F9 (PROPOSTA): o modo, o resumo, o interruptor da série ou o histórico do diagnóstico mudaram; os dados são os do `diag.obter`. */
  "diag.mudou": RespostaDiagnostico;
  /** F7 (PROPOSTA): algo do Perfil mudou (`quem`: `eu`, `sala` ou `fichario` com o `id`); a página pergunta de novo o que corresponde. */
  "perfil.mudou": { readonly quem: QuemMudou; readonly id?: string; readonly leve?: boolean; readonly som?: boolean; readonly transmitindo?: boolean; readonly foco?: boolean };
  /** F8b (PROPOSTA): algo da barra mudou; os dados são os do `barra.obter` (só sai quando o estado muda de fato). */
  "barra.mudou": EstadoDaBarra;
  /** O app faz uma pergunta na página; responda com `dialogo.responder`. */
  "dialogo.abrir": PedidoDeDialogo & { readonly id: string };
  /** A pergunta deixou de valer (a pessoa saiu da tela): feche sem responder. */
  "dialogo.fechar": { readonly id: string };
  /** Um aviso curto do app (toast). */
  "aviso.mostrar": { readonly texto: string; readonly tipo: TipoDeAviso };
}

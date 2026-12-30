// O Motor do navegador (plano 045, T12; CONTRATO 3.5 e 3.8, coluna "Web"). O mesmo código de tela do app, falando com o `localStorage` em vez da ponte.
// O que só existe no app do PC (live, canal de atualização, Iniciar com o Windows...) vem em `bloqueadas`, e a tela o esconde (config-modelo.ts: opcoesDaCategoria).

import { CANAL_SEM_MODULOS, criarModulos, type CanalDeModulo } from "./modulo";
import type { Armazem } from "./armazem-web";
import type { ChaveDeConfig, ChaveEditavel, ModoDeTema, Motor, RespostaConfig, RespostaNovidades, ValorDeConfig, VersaoNovidades } from "./contrato";

/** O que o navegador também guarda; o resto é do app do PC. */
type ChaveLocal = Extract<ChaveEditavel, "dicasDeUso" | "animacoesLeves" | "avisosDesligados">;

/** As únicas chaves de configuração que o navegador guarda (CONTRATO 3.8, coluna "Navegador"). */
const CHAVES_LOCAIS: readonly ChaveLocal[] = ["dicasDeUso", "animacoesLeves", "avisosDesligados"];
const PADRAO_LOCAL: Readonly<Record<ChaveLocal, boolean>> = { dicasDeUso: true, animacoesLeves: false, avisosDesligados: false };
const SO_NO_APP: readonly ChaveDeConfig[] = [
  "liveBadgeHidden", "openMyLiveOnStart", "somNaLiveDesligado", "ofertaFpsSobreOJogoDesligada", "fpsSegueCapturaDesligado",
  "seloEstilo", "seloTamanho", "seloOpacidade", "seloPiscar", "seloCanto", "seloEspectadores", "seloModoFotos", "seloCentroNoUltrawide",
  "decodificarNaPlaca", "canalAtualizacao", "iniciarComWindows", "encoder", "latencia", "escala", "tema", "soQuandoMarcarSerie", "interfaceAntiga",
  "reacoesPermitidas", "reacoesNaMinhaTela", "reacoesDosOutros", "reacoesCanto", "reacoesTamanho", // o tema do navegador é o dele (motor.definirTema)
];
const MOTIVO_SO_NO_APP = "Só no app do PC";
const ehLocal = (chave: ChaveEditavel): chave is ChaveLocal => (CHAVES_LOCAIS as readonly string[]).includes(chave);

/** O Diagnóstico é do PC e a aba nem aparece no navegador (config-modelo.ts: categoriasVisiveis); quem chamar mesmo assim recebe a recusa, nunca um estado inventado. */
async function recusarDiagnostico(pedido: string): Promise<never> {
  throw new Error(`Diagnóstico pedido ao navegador: "${pedido}". Ele só existe no app do PC.`);
}
const CHAVE_TEMA = "streemu.tema", CHAVE_VISTAS = "streemu.novidades.vistas", PREFIXO_CONFIG = "streemu.config.";

export interface FontesDoMotorWeb {
  readonly armazem: Armazem;
  /** O texto das Novidades já em pedaços (a mesma estrutura do `novidades.obter`). */
  readonly versoes: readonly VersaoNovidades[];
  /** Quem atende os módulos (modulos-web/). Sem ele tudo recusa: é o caso das provas locais com `?motor=web`. */
  readonly canal?: CanalDeModulo;
}

function lerLista(armazem: Armazem, chave: string): string[] | null {
  const bruto = armazem.ler(chave);
  if (bruto === null) return null;
  try {
    const lista: unknown = JSON.parse(bruto);
    return Array.isArray(lista) ? lista.filter((x): x is string => typeof x === "string") : null;
  } catch { return null; }
}

function modoGuardado(armazem: Armazem): ModoDeTema {
  const v = armazem.ler(CHAVE_TEMA);
  return v === "claro" || v === "escuro" ? v : "auto";
}

/** A versão "instalada" no navegador é a última lançada: não há instalação, e a tela das Novidades precisa de um rótulo para marcar "Sua versão". */
function ultimaLancada(versoes: readonly VersaoNovidades[]): string {
  return versoes.find((v) => /^\d/.test(v.rotulo))?.rotulo ?? "";
}

function configLocal(armazem: Armazem): RespostaConfig {
  const valores: Partial<Record<ChaveDeConfig, ValorDeConfig>> = {};
  for (const c of CHAVES_LOCAIS) valores[c] = armazem.ler(PREFIXO_CONFIG + c) === null ? PADRAO_LOCAL[c] : armazem.ler(PREFIXO_CONFIG + c) === "1";
  const bloqueadas: Partial<Record<ChaveDeConfig, string>> = {};
  for (const c of SO_NO_APP) bloqueadas[c] = MOTIVO_SO_NO_APP;
  return { valores, bloqueadas };
}

function notificar<T>(ouvintes: ReadonlySet<(x: T) => void>, valor: T): void {
  for (const aoMudar of [...ouvintes]) {
    try { aoMudar(valor); } catch { /* um ouvinte com defeito não pode calar os outros */ }
  }
}

function ouvinte<T>(conjunto: Set<(x: T) => void>, aoMudar: (x: T) => void): () => void {
  conjunto.add(aoMudar);
  return () => { conjunto.delete(aoMudar); };
}

/** O motor do navegador. Ex.: `criarMotorWeb({ armazem: armazemDoNavegador(), versoes })`. */
export function criarMotorWeb({ armazem, versoes, canal = CANAL_SEM_MODULOS }: FontesDoMotorWeb): Motor {
  const temas = new Set<(modo: ModoDeTema) => void>();
  const configs = new Set<(r: RespostaConfig) => void>();
  const telas = new Set<(tela: string) => void>();
  return {
    modulo: criarModulos(canal),
    async irParaTela(tela): Promise<void> { notificar(telas, tela); },
    async novidadesObter(): Promise<RespostaNovidades> {
      return { versaoInstalada: ultimaLancada(versoes), versoes, vistas: lerLista(armazem, CHAVE_VISTAS) };
    },
    async novidadesVistas(chaves: readonly string[]): Promise<void> {
      const juntas = new Set([...(lerLista(armazem, CHAVE_VISTAS) ?? []), ...chaves]);
      armazem.gravar(CHAVE_VISTAS, JSON.stringify([...juntas]));
    },
    podeProcurarAtualizacao: () => false, // não há app para atualizar: o navegador já carrega a versão do site
    async procurarAtualizacao(): Promise<void> { throw new Error("No navegador não há app para atualizar: a página já é a versão do site."); },
    aoAbrirNovidades: () => () => {},     // não há "voltar à tela com a página de pé": quem navega é a própria página
    async configObter(): Promise<RespostaConfig> { return configLocal(armazem); },
    async configDefinir<V extends ValorDeConfig>(chave: ChaveEditavel, valor: V): Promise<V> {
      if (!ehLocal(chave)) throw new Error(`Chave "${chave}" só muda no app do PC; o navegador aceita ${CHAVES_LOCAIS.join(", ")}.`);
      armazem.gravar(PREFIXO_CONFIG + chave, valor ? "1" : "0");
      notificar(configs, configLocal(armazem));
      return valor;
    },
    aoMudarConfig: (aoMudar) => ouvinte(configs, aoMudar),
    async configCategoria(): Promise<void> {}, // telemetria da troca de aba é do app (config.categoria); no navegador a política de telemetria ainda está aberta (spec 018)
    temApp: () => false, // não existe a tela WinForms de Configurações
    diagObter: () => recusarDiagnostico("diag.obter"),
    diagDefinirModo: (modo) => recusarDiagnostico(`diag.definirModo ${modo}`),
    diagAcao: (acao) => recusarDiagnostico(`diag.acao ${acao}`),
    aoMudarDiag: () => () => {},
    async abrirTela(tela): Promise<void> { notificar(telas, tela); },
    aoAbrirTela: (aoAbrir) => ouvinte(telas, aoAbrir),
    aoFecharTela: () => () => {}, // no navegador não há tela WinForms: nunca sai da casca
    tema: () => modoGuardado(armazem),
    definirTema(modo: ModoDeTema): void {
      if (modo === modoGuardado(armazem)) return;
      armazem.gravar(CHAVE_TEMA, modo);
      notificar(temas, modo);
    },
    aoMudarTema: (aoMudar) => ouvinte(temas, aoMudar),
  };
}

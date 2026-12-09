import type { ChaveEditavel, ModoDeTema, Motor, RespostaConfig, RespostaNovidades, VersaoNovidades } from "./contrato";
import gerado from "./novidades.gerado.json";

// Motor de mentira da prova T7: lê o NOVIDADES.md real (convertido por gerar-novidades.mjs) e guarda as vistas, o tema e as Configurações em memória.
const VERSOES = gerado as unknown as readonly VersaoNovidades[];
const VERSAO_INSTALADA = "0.6.0";

/** O que o app de hoje mostra num PC de teste (os padrões do AppState): para as fotos e os testes no navegador. */
export const CONFIG_PADRAO: RespostaConfig = {
  valores: {
    dicasDeUso: true, animacoesLeves: false, avisosDesligados: false,
    liveBadgeHidden: false, openMyLiveOnStart: false, somNaLiveDesligado: false, ofertaFpsSobreOJogoDesligada: false, fpsSegueCapturaDesligado: false,
    decodificarNaPlaca: true, canalAtualizacao: "nightly", iniciarComWindows: false,
  },
  bloqueadas: {},
};

function vistasDe(modo: string | null): readonly string[] | null {
  if (modo === "nenhuma") return [];
  if (modo !== "pares") return null;
  return VERSOES.flatMap((v) => v.itens.map((i) => i.chave)).filter((_, n) => n % 2 === 0);
}

export function criarMotorFalso(modoVistas: string | null, temaInicial: ModoDeTema = "escuro", configInicial: RespostaConfig = CONFIG_PADRAO): Motor {
  let vistas = vistasDe(modoVistas);
  let tema = temaInicial;
  let config = configInicial;
  const ouvintes = new Set<(modo: ModoDeTema) => void>();
  const ouvintesConfig = new Set<(r: RespostaConfig) => void>();
  const ouvintesTela = new Set<(tela: string) => void>();
  return {
    async novidadesObter(): Promise<RespostaNovidades> {
      return { versaoInstalada: VERSAO_INSTALADA, versoes: VERSOES, vistas };
    },
    async novidadesVistas(chaves: readonly string[]): Promise<void> {
      vistas = [...(vistas ?? []), ...chaves];
    },
    podeProcurarAtualizacao: () => true, // a página de prova só mostra o desenho: o botão fica como o do app
    aoAbrirNovidades: () => () => {}, // a página de prova nunca "volta": não há outra tela
    async configObter(): Promise<RespostaConfig> {
      return config;
    },
    async configDefinir(chave: ChaveEditavel, valor: boolean): Promise<boolean> {
      config = { ...config, valores: { ...config.valores, [chave]: valor } };
      for (const aoMudar of [...ouvintesConfig]) aoMudar(config);
      return valor;
    },
    aoMudarConfig(aoMudar): () => void {
      ouvintesConfig.add(aoMudar);
      return () => { ouvintesConfig.delete(aoMudar); };
    },
    podeAbrirNoApp: () => true, // a página de prova mostra o botão como o do app; clicar não abre nada
    async configAbrirNoApp(): Promise<void> {},
    async configCategoria(): Promise<void> {},
    async abrirTela(tela): Promise<void> {
      for (const aoAbrir of [...ouvintesTela]) aoAbrir(tela); // no navegador de prova o botão "Novidades" leva à tela, como no app
    },
    aoAbrirTela(aoAbrir): () => void {
      ouvintesTela.add(aoAbrir);
      return () => { ouvintesTela.delete(aoAbrir); };
    },
    tema: () => tema,
    definirTema(modo: ModoDeTema): void {
      if (modo === tema) return;
      tema = modo;
      for (const aoMudar of ouvintes) aoMudar(modo);
    },
    aoMudarTema(aoMudar: (modo: ModoDeTema) => void): () => void {
      ouvintes.add(aoMudar);
      return () => ouvintes.delete(aoMudar);
    },
  };
}

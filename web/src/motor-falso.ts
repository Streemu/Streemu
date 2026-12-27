import { criarModulos } from "./modulo";
import { criarCanalFalso } from "./modulos-falsos/canal";
import { MODULOS_FALSOS } from "./modulos-falsos/registro";
import type { AcaoDoDiagnostico, ChaveEditavel, ModoDeTema, ModoDoDiagnostico, Motor, MotorDaBarra, RespostaConfig, RespostaDiagnostico, RespostaNovidades, ValorDeConfig, VersaoNovidades } from "./contrato";
import gerado from "./novidades.gerado.json";
import { criarPerfilFalso } from "./perfil-falso";

// Motor de mentira da prova T7: lê o NOVIDADES.md real (convertido por gerar-novidades.mjs) e guarda as vistas, o tema e as Configurações em memória.
const VERSOES = gerado as unknown as readonly VersaoNovidades[];
const VERSAO_INSTALADA = "0.6.0";

/** O que o app de hoje mostra num PC de teste (os padrões do AppState): para as fotos e os testes no navegador. */
export const CONFIG_PADRAO: RespostaConfig = {
  valores: {
    dicasDeUso: true, animacoesLeves: false, avisosDesligados: false,
    liveBadgeHidden: false, openMyLiveOnStart: false, somNaLiveDesligado: false, ofertaFpsSobreOJogoDesligada: false, fpsSegueCapturaDesligado: false,
    seloEstilo: "bolinha", seloTamanho: "medio", seloOpacidade: 75, seloPiscar: false, seloCanto: "cimaDireita", seloEspectadores: true, seloModoFotos: "sempre", seloCentroNoUltrawide: false,
    decodificarNaPlaca: true, canalAtualizacao: "nightly", iniciarComWindows: false, soQuandoMarcarSerie: false, encoder: "auto", latencia: "auto", escala: "100", tema: "escuro",
    reacoesPermitidas: true, reacoesNaMinhaTela: true, reacoesDosOutros: true, reacoesCanto: "esquerdaMeio", reacoesTamanho: "medio",
  },
  bloqueadas: {},
};

/** O Diagnóstico de um PC de teste (dados fictícios, só para as fotos e os testes no navegador): em dia, identificado e com três envios no histórico. */
export const DIAGNOSTICO_PADRAO: RespostaDiagnostico = {
  modo: "ligado", estado: "ok", ultimoOkUtc: "2026-12-08T13:05:00Z", soQuandoMarcar: false, atalho: "Ctrl+Alt+B",
  historico: [
    { id: "a1b2c3d4e5f6", quandoUtc: "2026-12-08T01:40:00Z", motivo: "marcou", anonimo: false, arquivos: 3, kb: 842 },
    { id: "b2c3d4e5f6a1", quandoUtc: "2026-12-06T23:10:00Z", motivo: "problemaNaLive", anonimo: false, arquivos: 2, kb: 1536 },
    { id: "c3d4e5f6a1b2", quandoUtc: "2026-12-02T20:30:00Z", motivo: "pedidoDeAmigo", anonimo: true, arquivos: 2, kb: 96 },
  ],
};

function vistasDe(modo: string | null): readonly string[] | null {
  if (modo === "nenhuma") return [];
  if (modo !== "pares") return null;
  return VERSOES.flatMap((v) => v.itens.map((i) => i.chave)).filter((_, n) => n % 2 === 0);
}

export function criarMotorFalso(modoVistas: string | null, temaInicial: ModoDeTema = "escuro", configInicial: RespostaConfig = CONFIG_PADRAO, diagInicial: RespostaDiagnostico = DIAGNOSTICO_PADRAO, barra?: MotorDaBarra): Motor {
  let vistas = vistasDe(modoVistas);
  let tema = temaInicial;
  let config = configInicial;
  let diag = diagInicial;
  const ouvintes = new Set<(modo: ModoDeTema) => void>();
  const ouvintesConfig = new Set<(r: RespostaConfig) => void>();
  const ouvintesTela = new Set<(tela: string, id?: string) => void>();
  const ouvintesDiag = new Set<(r: RespostaDiagnostico) => void>();
  const avisarDiag = (): void => { for (const aoMudar of [...ouvintesDiag]) aoMudar(diag); };
  return {
    modulo: criarModulos(criarCanalFalso(MODULOS_FALSOS)),
    async irParaTela(tela, id): Promise<void> {
      for (const aoAbrir of [...ouvintesTela]) aoAbrir(tela, id);
    },
    perfil: criarPerfilFalso(), // F7: dados fictícios ricos (perfil-falso.ts)
    ...(barra === undefined ? {} : { barra }), // F8b: a barra de mentira (barra-falsa.ts), só quando a página de prova a pede
    async novidadesObter(): Promise<RespostaNovidades> {
      return { versaoInstalada: VERSAO_INSTALADA, versoes: VERSOES, vistas };
    },
    async novidadesVistas(chaves: readonly string[]): Promise<void> {
      vistas = [...(vistas ?? []), ...chaves];
    },
    podeProcurarAtualizacao: () => true, // a página de prova só mostra o desenho: o botão fica como o do app
    async procurarAtualizacao(): Promise<void> {}, // a página de prova não procura nada
    aoAbrirNovidades: () => () => {}, // a página de prova nunca "volta": não há outra tela
    async configObter(): Promise<RespostaConfig> {
      return config;
    },
    async configDefinir<V extends ValorDeConfig>(chave: ChaveEditavel, valor: V): Promise<V> {
      config = { ...config, valores: { ...config.valores, [chave]: valor } };
      for (const aoMudar of [...ouvintesConfig]) aoMudar(config);
      if (chave === "soQuandoMarcarSerie") { diag = { ...diag, soQuandoMarcar: valor === true }; avisarDiag(); } // o app tem uma fonte só: a opção e o Diagnóstico andam juntos
      if (chave === "tema" && valor !== "automatico") this.definirTema(valor === "claro" ? "claro" : "escuro"); // o app troca o tema da página por `app.tema`
      return valor;
    },
    aoMudarConfig(aoMudar): () => void {
      ouvintesConfig.add(aoMudar);
      return () => { ouvintesConfig.delete(aoMudar); };
    },
    temApp: () => true, // a página de prova mostra o que o app mostra
    async configCategoria(): Promise<void> {},
    async abrirTela(tela): Promise<void> {
      for (const aoAbrir of [...ouvintesTela]) aoAbrir(tela); // no navegador de prova o botão "Novidades" leva à tela, como no app
    },
    async diagObter(): Promise<RespostaDiagnostico> {
      return diag;
    },
    async diagDefinirModo(modo: ModoDoDiagnostico): Promise<ModoDoDiagnostico> {
      if (modo !== diag.modo) {
        diag = { ...diag, modo, estado: modo === "desligado" ? "desligado" : "preparando" }; // como o app: o modo novo só tem confirmação do servidor depois
        avisarDiag();
      }
      return modo;
    },
    async diagAcao(_acao: AcaoDoDiagnostico): Promise<void> {}, // a página de prova mostra os botões como os do app; clicar não abre nada
    aoMudarDiag(aoMudar): () => void {
      ouvintesDiag.add(aoMudar);
      return () => { ouvintesDiag.delete(aoMudar); };
    },
    aoAbrirTela(aoAbrir): () => void {
      ouvintesTela.add(aoAbrir);
      return () => { ouvintesTela.delete(aoAbrir); };
    },
    aoFecharTela: () => () => {}, // na prova não há tela WinForms para onde sair: a casca do navegador troca de tela pelo `abrir`/`esconder`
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

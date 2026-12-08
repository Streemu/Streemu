import type { ModoDeTema, Motor, RespostaNovidades, VersaoNovidades } from "./contrato";
import gerado from "./novidades.gerado.json";

// Motor de mentira da prova T7: lê o NOVIDADES.md real (convertido por gerar-novidades.mjs) e guarda as vistas e o tema em memória.
const VERSOES = gerado as unknown as readonly VersaoNovidades[];
const VERSAO_INSTALADA = "0.6.0";

function vistasDe(modo: string | null): readonly string[] | null {
  if (modo === "nenhuma") return [];
  if (modo !== "pares") return null;
  return VERSOES.flatMap((v) => v.itens.map((i) => i.chave)).filter((_, n) => n % 2 === 0);
}

export function criarMotorFalso(modoVistas: string | null, temaInicial: ModoDeTema = "escuro"): Motor {
  let vistas = vistasDe(modoVistas);
  let tema = temaInicial;
  const ouvintes = new Set<(modo: ModoDeTema) => void>();
  return {
    async novidadesObter(): Promise<RespostaNovidades> {
      return { versaoInstalada: VERSAO_INSTALADA, versoes: VERSOES, vistas };
    },
    async novidadesVistas(chaves: readonly string[]): Promise<void> {
      vistas = [...(vistas ?? []), ...chaves];
    },
    podeProcurarAtualizacao: () => true, // a página de prova só mostra o desenho: o botão fica como o do app
    aoAbrirNovidades: () => () => {}, // a página de prova nunca "volta": não há outra tela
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

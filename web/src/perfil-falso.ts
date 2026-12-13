// O Perfil do motor de mentira (spec 048, F7): dados fictícios e ricos para as provas e as fotos no navegador, sem app. Arte de mentira em SVG `data:` (o app manda PNG; a página trata os dois do mesmo jeito).
// A regra de escolha é a do app: só insígnia da conta, moldura só até o nível alcançado, e a que a pessoa escolhe fica até ela trocar.

import type { EscolhaDoPerfil, InsigniaDoPerfil, MotorDePerfil, PessoaDoPerfil, QuemMudou, RespostaFichario, RespostaPerfilProprio } from "./contrato";
import { ErroDaPonte } from "./ponte";

const CORES_DA_FAIXA = ["#b87333", "#c4ccd6", "#e6b422", "#a463d6", "#ff6fb5"] as const;

/** A faixa (0 a 4) do nível da moldura (1-4 cobre, 5-8 prata, 9-12 ouro, 13-16 ametista, 17 lendário). */
export function faixaDoNivel(nivel: number): number {
  return Math.min(Math.floor((nivel - 1) / 4), 4);
}

function svg(corpo: string): string {
  return `data:image/svg+xml;utf8,${encodeURIComponent(`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 72 72">${corpo}</svg>`)}`;
}

/** A arte de mentira de uma insígnia: um rosto de gato com o tom do id. */
function arteFalsa(id: string, tom: number): string {
  return svg(
    `<rect width="72" height="72" rx="14" fill="hsl(${tom} 55% 42%)"/><path d="M14 30 L20 10 L32 22 Z M58 30 L52 10 L40 22 Z" fill="hsl(${tom} 55% 30%)"/>` +
    `<ellipse cx="36" cy="40" rx="22" ry="19" fill="hsl(${tom} 60% 62%)"/><circle cx="28" cy="38" r="3" fill="#1b1424"/><circle cx="44" cy="38" r="3" fill="#1b1424"/>` +
    `<path d="M32 47 Q36 51 40 47" stroke="#1b1424" stroke-width="2" fill="none" stroke-linecap="round"/><title>${id}</title>`,
  );
}

/** A moldura de mentira do nível: o anel da faixa com um enfeite a mais por nível dentro da faixa (a de verdade é o PNG do app). */
export function molduraFalsa(nivel: number): string {
  const faixa = faixaDoNivel(nivel);
  const cor = CORES_DA_FAIXA[faixa] ?? "#b87333";
  const n = faixa === 4 ? 4 : ((nivel - 1) % 4) + 1;
  const pontas = Array.from({ length: n }, (_, i) => {
    const a = (-90 + (i - (n - 1) / 2) * 24) * Math.PI / 180;
    return `<circle cx="${(36 + 33 * Math.cos(a)).toFixed(1)}" cy="${(36 + 33 * Math.sin(a)).toFixed(1)}" r="3" fill="${cor}"/>`;
  }).join("");
  return svg(`<circle cx="36" cy="36" r="30.5" fill="none" stroke="${cor}" stroke-width="3"/>${pontas}`);
}

interface Dono { id: string; nivel: number; nome: string; raridade: InsigniaDoPerfil["raridade"]; tom: number }

const CATALOGO: readonly Dono[] = [
  { id: "mumu-convencida", nivel: 7, nome: "Mumu convencida", raridade: "rara", tom: 330 },
  { id: "mumu-shiny", nivel: 12, nome: "Mumu brilhante", raridade: "unica", tom: 48 },
  { id: "gato-cozy", nivel: 17, nome: "Gato cozy", raridade: "comum", tom: 20 },
  { id: "lua-pipoca", nivel: 3, nome: "Lua de pipoca", raridade: "incomum", tom: 210 },
  { id: "cafe-quente", nivel: 0, nome: "Café quente", raridade: "comum", tom: 28 },
  { id: "estrela-cadente", nivel: 14, nome: "Estrela cadente", raridade: "ultrarara", tom: 270 },
  { id: "nuvem-fofa", nivel: 5, nome: "Nuvem fofa", raridade: "comum", tom: 190 },
];

function insigniaDe(d: Dono, moldura: number | null): InsigniaDoPerfil {
  return { id: d.id, nome: d.nome, raridade: d.raridade, arte: arteFalsa(d.id, d.tom), nivel: d.nivel, moldura };
}

const AMIGOS: readonly { id: string; apelido: string; online: boolean; insignia: string | null; cor: string | null; nivelConta: number; ids: readonly string[]; niveis: readonly number[] }[] = [
  { id: "c-bbbbbbbbbbbb", apelido: "Lia", online: true, insignia: "mumu-shiny", cor: "roxo-degrade", nivelConta: 11, ids: ["mumu-shiny", "estrela-cadente", "gato-cozy"], niveis: [9, 13, 4] },
  { id: "c-cccccccccccc", apelido: "Teo", online: true, insignia: "mumu-convencida", cor: "lilas", nivelConta: 4, ids: ["mumu-convencida", "lua-pipoca"], niveis: [2, 1] },
  { id: "c-dddddddddddd", apelido: "Duda", online: true, insignia: "nuvem-fofa", cor: "dourado-degrade", nivelConta: 16, ids: ["nuvem-fofa", "cafe-quente", "gato-cozy", "estrela-cadente", "lua-pipoca"], niveis: [16, 6, 17, 10, 8] },
  { id: "c-eeeeeeeeeeee", apelido: "Caio", online: false, insignia: "cafe-quente", cor: "preto-branco", nivelConta: 2, ids: ["cafe-quente"], niveis: [1] },
  { id: "c-ffffffffffff", apelido: "Nina", online: false, insignia: null, cor: null, nivelConta: 9, ids: ["lua-pipoca", "nuvem-fofa"], niveis: [5, 3] },
];

const EU = "c-aaaaaaaaaaaa";

/** O Perfil de mentira. `escolhaInicial`: a insígnia e as molduras escolhidas de saída (para as fotos). */
export function criarPerfilFalso(escolhaInicial: { insignia?: string | null; molduras?: Readonly<Record<string, number>> } = {}): MotorDePerfil {
  let emUso: string | null = escolhaInicial.insignia === undefined ? "mumu-convencida" : escolhaInicial.insignia;
  const molduras = new Map<string, number>(Object.entries(escolhaInicial.molduras ?? { "mumu-shiny": 8 }));
  const ouvintes = new Set<(quem: QuemMudou, id?: string) => void>();
  const avisar = (quem: QuemMudou, id?: string): void => { for (const aoMudar of [...ouvintes]) aoMudar(quem, id); };
  const dono = (id: string): Dono | undefined => CATALOGO.find((d) => d.id === id);
  const nivelMostrado = (id: string): number => { const d = dono(id); if (!d) return 0; const m = molduras.get(id); return m === undefined ? d.nivel : Math.min(m, d.nivel); };

  const eu = (): PessoaDoPerfil => ({
    id: EU, apelido: "Mimi", avatar: null, insignia: emUso, cor: "rosa-degrade", nivel: emUso && nivelMostrado(emUso) > 0 ? nivelMostrado(emUso) : null, nivelConta: 7, online: true, eu: true,
  });
  const proprio = (nota?: string): RespostaPerfilProprio => ({
    comConta: true, carregando: false, eu: eu(), fracaoConta: 0.42, total: CATALOGO.length,
    insignias: CATALOGO.map((d) => insigniaDe(d, molduras.get(d.id) ?? null)),
    ...(nota === undefined ? {} : { nota, notaDeErro: false }),
  });
  const amigo = (a: (typeof AMIGOS)[number]): PessoaDoPerfil => {
    const n = a.insignia ? (a.niveis[a.ids.indexOf(a.insignia)] ?? 0) : 0;
    return { id: a.id, apelido: a.apelido, avatar: null, insignia: a.insignia, cor: a.cor, nivel: n > 0 ? n : null, nivelConta: a.nivelConta, online: a.online, eu: false };
  };

  return {
    async perfilObter() { return proprio(); },
    async perfilEscolher(e: EscolhaDoPerfil) {
      if (e.insignia !== undefined) {
        if (e.insignia !== null && !dono(e.insignia)) throw new ErroDaPonte("valor_invalido", "Essa insígnia não está na sua conta. Escolha outra.");
        emUso = e.insignia;
      }
      if (e.molduraDe !== undefined) {
        const d = dono(e.molduraDe);
        if (!d) throw new ErroDaPonte("valor_invalido", "Essa insígnia não está na sua conta. Escolha outra.");
        if (e.moldura === null || e.moldura === undefined) molduras.delete(d.id);
        else if (e.moldura > d.nivel) throw new ErroDaPonte("valor_invalido", "Essa moldura ainda não foi alcançada nessa insígnia. Escolha uma já alcançada.");
        else molduras.set(d.id, e.moldura);
      }
      avisar("eu");
      return proprio("Salvo. Seus amigos já veem assim.");
    },
    async salaMembros() { return [eu(), ...AMIGOS.map(amigo)]; },
    async perfilFichario(id): Promise<RespostaFichario> {
      if (id === EU) { const p = proprio(); return { id, carregando: false, insignias: p.insignias, emUso, nivelConta: 7 }; }
      const a = AMIGOS.find((x) => x.id === id);
      if (!a) return { id, carregando: false, erro: "O fichário dessa pessoa não está disponível agora.", insignias: [], emUso: null, nivelConta: null };
      return {
        id, carregando: false, emUso: a.insignia, nivelConta: a.nivelConta,
        insignias: a.ids.map((i, k) => { const d = dono(i); return d ? { ...insigniaDe(d, null), nivel: a.niveis[k] ?? 0 } : null; }).filter((x): x is InsigniaDoPerfil => x !== null),
      };
    },
    async perfilMolduras() { return Object.fromEntries(Array.from({ length: 17 }, (_, i) => [i + 1, molduraFalsa(i + 1)])); },
    aoMudarPerfil(aoMudar) { ouvintes.add(aoMudar); return () => { ouvintes.delete(aoMudar); }; },
  };
}

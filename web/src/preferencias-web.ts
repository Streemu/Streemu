// Escolhas de quem assiste no navegador (plano 045, C2): as mesmas regras do app (`AppState`, `ApelidosLocais`, specs 012, 013 e 038).
// Ficam só neste navegador, uma chave por conta, para quem entrar depois não ver os apelidos de outra pessoa. Nunca vão ao servidor nem a log.

import type { Armazem } from "./armazem-web";

export interface Som { readonly volume: number; readonly mudo: boolean }
export interface Silencio { readonly indefinido: boolean; readonly ateUnixMs: number }

export interface PreferenciasWeb {
  /** Volume (0 a 100) e mudo com que a live deste amigo abre. */
  som(amigo: string): Som;
  /** `volume` ausente: só o mudo mudou. Como no app, o volume escolhido vale para o amigo e vira o padrão. */
  guardarSom(amigo: string, mudanca: { readonly volume?: number; readonly mudo: boolean }): void;
  nome(amigo: string, apelidoReal: string): string;
  /** `null` ou vazio tira o apelido. Devolve a frase do problema, ou `null` se valeu. */
  definirApelido(amigo: string, apelido: string | null, meuNome: string): string | null;
  silenciado(amigo: string): boolean;
  silenciar(amigo: string, silenciar: boolean): void;
  silencioAtivo(agoraUnixMs: number): boolean;
  definirSilencio(silencio: Silencio): void;
  /** Minutos de espera (0 = até voltar, -1 = prazo padrão), ou `null` se não é acompanhado. */
  acompanhado(amigo: string): number | null;
  acompanhar(amigo: string, minutos: number | null): void;
}

interface Guardado {
  volume: number;
  mudo: boolean;
  volumePorAmigo: Record<string, number>;
  apelidos: Record<string, string>;
  silenciados: string[];
  silencio: Silencio;
  acompanhados: Record<string, number>;
}

const LIMITE_APELIDO = 24;
const PRAZOS = [5, 10, 20, 0, -1];
const PALAVRAS_DOS_AVISOS = ["amigo", "live", "sala", "grupo", "filme", "você", "voce", "streemu", "arquivo", "conta"];

const ehObjeto = (v: unknown): v is Record<string, unknown> => typeof v === "object" && v !== null && !Array.isArray(v);
const ehVolume = (v: unknown): v is number => typeof v === "number" && Number.isInteger(v) && v >= 0 && v <= 100;
const ehPrazo = (v: unknown): v is number => typeof v === "number" && PRAZOS.includes(v);
const ehApelido = (v: unknown): v is string => typeof v === "string" && v.length > 0 && v.length <= LIMITE_APELIDO;
const mesmoTexto = (a: string, b: string): boolean => a.trim().localeCompare(b.trim(), "pt-BR", { sensitivity: "accent" }) === 0;

/** Só as entradas do tipo esperado; sem protótipo, para um id como `__proto__` ser uma chave comum. */
function mapaDe<T>(v: unknown, vale: (x: unknown) => x is T): Record<string, T> {
  const mapa = Object.create(null) as Record<string, T>;
  for (const [chave, valor] of Object.entries(ehObjeto(v) ? v : {})) if (vale(valor)) mapa[chave] = valor;
  return mapa;
}

function silencioDe(v: unknown): Silencio {
  const s = ehObjeto(v) ? v : {};
  const ate = typeof s["ateUnixMs"] === "number" && s["ateUnixMs"] > 0 ? s["ateUnixMs"] : 0;
  return { indefinido: s["indefinido"] === true, ateUnixMs: ate };
}

function objetoDe(texto: string | null): Record<string, unknown> {
  try {
    const v: unknown = JSON.parse(texto ?? "{}");
    return ehObjeto(v) ? v : {};
  } catch { return {}; } // estragado ou editado à mão: volta ao padrão
}

function ler(armazem: Armazem, chave: string): Guardado {
  const g = objetoDe(armazem.ler(chave));
  return {
    volume: ehVolume(g["volume"]) ? g["volume"] : 100,
    mudo: g["mudo"] === true,
    volumePorAmigo: mapaDe(g["volumePorAmigo"], ehVolume),
    apelidos: mapaDe(g["apelidos"], ehApelido),
    silenciados: Array.isArray(g["silenciados"]) ? g["silenciados"].filter((x): x is string => typeof x === "string") : [],
    silencio: silencioDe(g["silencio"]),
    acompanhados: mapaDe(g["acompanhados"], ehPrazo),
  };
}

function problemaDoApelido(apelidos: Record<string, string>, amigo: string, limpo: string, meuNome: string): string | null {
  if (limpo.length < 2) return "O apelido precisa de pelo menos 2 letras.";
  if (mesmoTexto(limpo, meuNome)) return "Esse é o seu nome no grupo. Escolha outro apelido.";
  const emUso = Object.entries(apelidos).some(([id, a]) => id !== amigo && mesmoTexto(a, limpo));
  if (emUso) return "Você já usa esse apelido para outro amigo. Escolha outro.";
  return PALAVRAS_DOS_AVISOS.some((p) => mesmoTexto(p, limpo)) ? "Essa palavra o Streemu usa nos avisos. Escolha outro apelido." : null;
}

/** Abre as preferências da conta. Ex.: `preferenciasWeb(armazemDoNavegador(), "c-abc").som("c-amigo")` → `{ volume: 100, mudo: false }`. */
export function preferenciasWeb(armazem: Armazem, conta: string): PreferenciasWeb {
  const chave = `streemu.preferencias.v1:${conta}`;
  const atual = (): Guardado => ler(armazem, chave); // relê sempre: outra aba pode ter gravado
  const mudar = (como: (g: Guardado) => void): void => {
    const g = atual();
    como(g);
    armazem.gravar(chave, JSON.stringify(g));
  };
  return { ...somEm(atual, mudar), ...apelidosEm(atual, mudar), ...avisosEm(atual, mudar) };
}

type Atual = () => Guardado;
type Mudar = (como: (g: Guardado) => void) => void;

function somEm(atual: Atual, mudar: Mudar): Pick<PreferenciasWeb, "som" | "guardarSom"> {
  return {
    som: (amigo) => {
      const g = atual();
      return { volume: g.volumePorAmigo[amigo] ?? g.volume, mudo: g.mudo };
    },
    guardarSom: (amigo, { volume, mudo }) => mudar((g) => {
      g.mudo = mudo;
      if (ehVolume(volume)) g.volume = g.volumePorAmigo[amigo] = volume;
    }),
  };
}

function apelidosEm(atual: Atual, mudar: Mudar): Pick<PreferenciasWeb, "nome" | "definirApelido"> {
  return {
    nome: (amigo, apelidoReal) => atual().apelidos[amigo] ?? apelidoReal,
    definirApelido: (amigo, apelido, meuNome) => {
      const limpo = (apelido ?? "").trim().slice(0, LIMITE_APELIDO).trimEnd();
      const problema = limpo ? problemaDoApelido(atual().apelidos, amigo, limpo, meuNome) : null;
      if (!problema) mudar((g) => { if (limpo) g.apelidos[amigo] = limpo; else delete g.apelidos[amigo]; });
      return problema;
    },
  };
}

type Avisos = Pick<PreferenciasWeb, "silenciado" | "silenciar" | "silencioAtivo" | "definirSilencio" | "acompanhado" | "acompanhar">;

function avisosEm(atual: Atual, mudar: Mudar): Avisos {
  return {
    silenciado: (amigo) => atual().silenciados.includes(amigo),
    silenciar: (amigo, silenciar) => mudar((g) => { g.silenciados = [...g.silenciados.filter((id) => id !== amigo), ...(silenciar ? [amigo] : [])]; }),
    silencioAtivo: (agora) => {
      const s = atual().silencio;
      return s.indefinido || s.ateUnixMs > agora;
    },
    definirSilencio: (silencio) => mudar((g) => { g.silencio = silencioDe(silencio); }),
    acompanhado: (amigo) => atual().acompanhados[amigo] ?? null,
    acompanhar: (amigo, minutos) => mudar((g) => { if (ehPrazo(minutos)) g.acompanhados[amigo] = minutos; else delete g.acompanhados[amigo]; }),
  };
}

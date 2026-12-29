// A Início de mentira, para a prova no navegador e os testes: duas lives, a minha no ar e um convite. As ações mudam o estado como o app mudaria.

import { ErroDaPonte } from "../ponte";
import type { EstadoDoInicio, LiveNoInicio, PessoaNoInicio } from "../telas/inicio-modelo";
import type { ModuloFalso } from "./canal";

type Mutavel<T> = { -readonly [K in keyof T]: T[K] };

const pessoa = (id: string, nome: string, cor: string | null = null): PessoaNoInicio => ({ id, nome, cor, avatar: null });

export const liveDeExemplo = (id: string, nome: string, extra: Partial<LiveNoInicio> = {}): LiveNoInicio => ({
  ...pessoa(id, nome), jogo: "Deep Rock Galactic", qualidade: "1080p 60 FPS", tempo: "12 min", assistindo: 1, vendo: false, abrindo: false, podeDesistir: false, miniatura: "v1", pessoas: [], ...extra,
});

/** Um JPEG 32x18 (degradê ameixa): a miniatura da prova. */
const JPEG = "data:image/jpeg;base64,/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDABQODxIPDRQSEBIXFRQYHjIhHhwcHj0sLiQySUBMS0dARkVQWnNiUFVtVkVGZIhlbXd7gYKBTmCNl4x9lnN+gXz/2wBDARUXFx4aHjshITt8U0ZTfHx8fHx8fHx8fHx8fHx8fHx8fHx8fHx8fHx8fHx8fHx8fHx8fHx8fHx8fHx8fHx8fHz/wAARCAASACADASIAAhEBAxEB/8QAFwABAQEBAAAAAAAAAAAAAAAAAAQDBf/EABUQAQEAAAAAAAAAAAAAAAAAAAAT/8QAFwEBAQEBAAAAAAAAAAAAAAAAAAQCA//EABYRAQEBAAAAAAAAAAAAAAAAAAAREv/aAAwDAQACEQMRAD8A4kyayZNXFGEcyayZMhhuA27AAP/Z";

export function estadoDeExemplo(): EstadoDoInicio {
  return {
    sala: { situacao: "ligada", frase: "" },
    aviso: null,
    lives: [
      liveDeExemplo("c-aaaaaaaaaaaa", "Bia", { cor: "roxo-degrade", vendo: true, assistindo: 2, pessoas: [pessoa("c-bbbbbbbbbbbb", "Você"), pessoa("c-cccccccccccc", "Duda")] }),
      liveDeExemplo("c-dddddddddddd", "Rafa", { jogo: "Peak", tempo: "1 h 05 min", assistindo: 0 }),
    ],
    minha: { jogo: "Hollow Knight", qualidade: "1080p 60 FPS", tempo: "4 min", assistindo: 3, previa: false, privada: false, linkDaLive: true },
    convites: [{ id: "c-eeeeeeeeeeee", nome: "Léo", conectando: false }],
    assistirTodos: false,
    palcoCheio: false,
    leve: false,
  };
}

const live = (e: EstadoDoInicio, id: unknown): Mutavel<LiveNoInicio> => {
  const achada = e.lives.find((l) => l.id === id);
  if (achada === undefined) throw new ErroDaPonte("dado_recusado", "Essa transmissão não está mais no ar. Espere a pessoa começar de novo.");
  return achada as Mutavel<LiveNoInicio>;
};

/** Só na prova do navegador: `?inicio=uma|duas|vazio|convite|convite-duas|muitas|semgrupo|semimagem|fora` troca o estado de exemplo. */
function daUrl(): EstadoDoInicio {
  const base = estadoDeExemplo();
  const qual = new URLSearchParams(globalThis.location?.search ?? "").get("inicio");
  const limpo: EstadoDoInicio = { ...base, minha: null, convites: [], lives: [] };
  if (qual === "uma") return { ...limpo, lives: [base.lives[0]!] };
  if (qual === "vazio") return limpo;
  if (qual === "semimagem") return { ...base, lives: base.lives.map((l) => ({ ...l, miniatura: null })) };
  if (qual === "convite") return { ...limpo, convites: base.convites };
  if (qual === "duas") return { ...limpo, lives: base.lives };
  if (qual === "convite-duas") return { ...limpo, convites: base.convites, lives: base.lives };
  if (qual === "muitas") return { ...limpo, lives: Array.from({ length: 9 }, (_, i) => liveDeExemplo(`c-${String(i).padStart(12, "0")}`, `Amigo ${i + 1}`)), assistirTodos: true };
  if (qual === "semgrupo") return { ...limpo, sala: { situacao: "semGrupo", frase: "Você ainda não está em nenhum grupo. Crie um ou entre com o convite de um amigo." } };
  if (qual === "fora") return { ...limpo, sala: { situacao: "fora", frase: "Reconectando à sala do grupo..." }, aviso: { texto: "Sem sala do grupo: não consegui renovar sua sessão. Tento de novo sozinho.", atencao: true } };
  return base;
}

export const inicioFalso: ModuloFalso<EstadoDoInicio> = {
  estado: daUrl,
  acoes: {
    miniatura: (e, d) => ({ versao: live(e, d["id"]).miniatura, dados: JPEG }),
    assistir: (e, d) => { live(e, d["id"]).vendo = true; },
    parar: (e, d) => { live(e, d["id"]).vendo = false; },
    assistirTodos: (e) => { for (const l of e.lives as Mutavel<LiveNoInicio>[]) l.vendo = true; (e as Mutavel<EstadoDoInicio>).assistirTodos = false; },
    aceitar: (e, d) => { (e as Mutavel<EstadoDoInicio>).convites = e.convites.map((c) => (c.id === d["id"] ? { ...c, conectando: true } : c)); },
    recusar: (e, d) => { (e as Mutavel<EstadoDoInicio>).convites = e.convites.filter((c) => c.id !== d["id"]); },
    previa: (e) => { if (e.minha !== null) (e as Mutavel<EstadoDoInicio>).minha = { ...e.minha, previa: !e.minha.previa }; },
    copiarLink: (e) => { if (e.minha?.linkDaLive !== true) throw new ErroDaPonte("valor_invalido", "O link só existe com a sua live no ar e pública."); },
    encerrar: (e) => { (e as Mutavel<EstadoDoInicio>).minha = null; },
    cliqueIgnorado: () => {},
  },
};

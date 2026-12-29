// O catálogo de emotes de mentira (prova no navegador e testes). `?grupos=1` ou `3` acrescenta grupos inventados (com a arte da Mumu no lugar da deles); sem o parâmetro, só os globais, como hoje.
// `?faltando=1` deixa as duas primeiras imagens de cada grupo "a caminho".

import { RESERVA, type EmoteDaPagina, type EstadoDosEmotes, type GrupoDeEmotes } from "../telas/emotes-modelo";
import type { ModuloFalso } from "./canal";

const GRUPOS: readonly (readonly [string, readonly string[]])[] = [
  ["Boteco", ["boteco", "cerveja", "brinde", "saideira", "garcom", "porcao", "fiado", "ressaca"]],
  ["Madrugada Ranked", ["clutch", "lag", "gg_ez", "rage_quit", "carregado", "smurf", "ace", "tilt", "noob", "respawn", "camper", "lootbox"]],
  ["Filme de sexta", ["pipoca", "susto", "choro", "final_triste", "spoiler", "pausa", "legenda", "sono", "plot_twist", "de_novo", "credito", "cobertor"]],
];

export function emotesDeExemplo(grupos = 0, faltando = false): EstadoDosEmotes {
  const arte = RESERVA.globais;
  const extras: GrupoDeEmotes[] = GRUPOS.slice(0, grupos).map(([nome, nomes], g) => ({
    id: `grupo-${g + 1}`,
    nome,
    emotes: nomes.map((n, i): EmoteDaPagina => ({ ...arte[(i * 3 + g * 7 + 2) % arte.length]!, nome: n, id: `${g}${i}`.padStart(32, "f"), ...(faltando && i < 2 ? { pronto: false, animado: false } : {}) })),
  }));
  return { globais: arte, grupos: extras };
}

export const emotesFalso: ModuloFalso<EstadoDosEmotes> = {
  estado: () => {
    const q = new URLSearchParams(typeof location === "undefined" ? "" : location.search);
    return emotesDeExemplo(Number(q.get("grupos") ?? 0), q.get("faltando") === "1");
  },
  acoes: { menu: () => ({}) },
};

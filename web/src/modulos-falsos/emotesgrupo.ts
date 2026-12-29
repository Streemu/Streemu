// O módulo `emotesgrupo` de mentira (prova no navegador, spec 061). `?emotes=` escolhe a cena dos dois grupos de `modulos-falsos/grupos.ts` (g1 é meu, g2 não):
// normal (12 no meu, nenhum no outro), vazio, cheio, soeu, impedido, sem (servidor sem o recurso) e erro. `?aovivo=1` liga o aviso de quem transmite e `?leve=1` deixa tudo parado.

import { ErroDaPonte } from "../ponte";
import type { EmoteDoGrupo, EstadoDosEmotesDoGrupo, GrupoComEmotes, Removido } from "../telas/emotes-grupo-modelo";
import { RESERVA, urlDoEmote } from "../telas/emotes-modelo";
import type { ModuloFalso } from "./canal";

type Mutavel<T> = { -readonly [K in keyof T]: T[K] };
export type CenaDosEmotes = "normal" | "vazio" | "cheio" | "soeu" | "impedido" | "sem" | "erro";

const NOMES = ["festa", "bolo", "pipoca", "gg_wp", "cafezinho", "sono", "brabo", "palmas", "susto", "abraco", "foco", "lenda", "queijo", "pastel", "sofa", "cuscuz", "tchau", "ola", "rage", "boia", "pix", "caiu", "lag", "clutch"];
const PESSOAS: Readonly<Record<string, string>> = { a: "Você", b: "Teteu", c: "Um nome bem comprido que não cabe na linha" };

function emotes(quantos: number, meuDono: boolean, novos = 0): EmoteDoGrupo[] {
  return Array.from({ length: quantos }, (_, i) => {
    const arte = RESERVA.globais[i % RESERVA.globais.length]!;
    const porId = i % 3 === 0 ? "a" : i % 3 === 1 ? "b" : "c";
    return {
      id: (i + 1).toString(16).padStart(32, "0"),
      nome: i < NOMES.length ? NOMES[i]! : `${NOMES[i % NOMES.length]}_${Math.floor(i / NOMES.length) + 1}`,
      estado: i === 2 && quantos > 5 ? "bloqueado" : "ativo",
      quadros: arte.quadros ?? null, ms: arte.ms ?? null, pronto: true, meu: porId === "a", novo: meuDono && i >= quantos - novos,
      porId: meuDono ? porId : null, por: meuDono ? PESSOAS[porId]! : null,
      ...(arte.arte === undefined ? {} : { arte: arte.arte }),
    } satisfies EmoteDoGrupo;
  });
}

const grupo = (nome: string, dono: boolean, lista: EmoteDoGrupo[], extra: Partial<GrupoComEmotes> = {}): GrupoComEmotes =>
  ({ situacao: "pronta", nome, limite: 50, dono, podeAdicionar: true, todos: true, impedidos: [], emotes: lista, ...extra });

export function emotesDoGrupoDeExemplo(cena: CenaDosEmotes = "normal"): Mutavel<EstadoDosEmotesDoGrupo> {
  const base = { aoVivo: false, animar: true, categorias: [
    { codigo: "abuso_infantil", rotulo: "Exploração ou abuso infantil" }, { codigo: "odio", rotulo: "Discurso de ódio" }, { codigo: "golpe", rotulo: "Golpe ou fraude" },
    { codigo: "assedio", rotulo: "Assédio" }, { codigo: "outro", rotulo: "Outro" },
  ] };
  const meu = "Noite de jogo", outro = "Família";
  const grupos: Record<CenaDosEmotes, () => Record<string, GrupoComEmotes>> = {
    normal: () => ({ g1: grupo(meu, true, emotes(12, true, 2), { impedidos: [{ id: "c", nome: PESSOAS["c"]! }] }), g2: grupo(outro, false, emotes(4, false)) }),
    vazio: () => ({ g1: grupo(meu, true, []), g2: grupo(outro, false, [], { podeAdicionar: false, todos: false }) }),
    cheio: () => ({ g1: grupo(meu, true, emotes(51, true)), g2: grupo(outro, false, emotes(51, false)) }), // 50 ativos e um bloqueado, que não ocupa vaga
    soeu: () => ({ g1: grupo(meu, true, emotes(6, true), { todos: false }), g2: grupo(outro, false, emotes(6, false), { podeAdicionar: false, todos: false }) }),
    impedido: () => ({ g1: grupo(meu, true, emotes(3, true)), g2: grupo(outro, false, emotes(3, false), { podeAdicionar: false }) }),
    sem: () => ({ g1: { situacao: "sem", nome: meu }, g2: { situacao: "sem", nome: outro } }),
    erro: () => ({ g1: { situacao: "falha", nome: meu }, g2: { situacao: "falha", nome: outro } }),
  };
  return { ...base, grupos: grupos[cena]() };
}

/** As partes que chegaram, por envio, como no app: o fim de um não limpa as do outro. */
const envios = new Map<string, Set<string>>();

const TIRADOS: Removido[] = [{ id: "f".repeat(32), nome: "eca", por: "Teteu", imagem: urlDoEmote(RESERVA.globais[3]!) }];

function trocar(e: Mutavel<EstadoDosEmotesDoGrupo>, id: unknown, mudar: (g: GrupoComEmotes) => GrupoComEmotes): { ok: true } {
  const g = e.grupos[String(id)];
  if (g === undefined) throw new ErroDaPonte("valor_invalido", "Os emotes deste grupo mudaram. Abra de novo e tente outra vez.");
  e.grupos = { ...e.grupos, [String(id)]: mudar(g) };
  return { ok: true };
}

/** A prova não guarda os bytes: o enviado aparece com a arte de um da casa. */
export const emotesDoGrupoFalso: ModuloFalso<Mutavel<EstadoDosEmotesDoGrupo>> = {
  estado: () => {
    const q = new URLSearchParams(globalThis.location?.search ?? "");
    const e = emotesDoGrupoDeExemplo((q.get("emotes") as CenaDosEmotes | null) ?? "normal");
    return { ...e, aoVivo: q.get("aovivo") === "1", animar: q.get("leve") !== "1" };
  },
  acoes: {
    abrir: () => ({ ok: true }),
    parte: (_e, d) => {
      const envio = `${String(d["grupo"])}/${String(d["envio"])}`;
      envios.set(envio, (envios.get(envio) ?? new Set()).add(String(d["parte"])));
      return { ok: true };
    },
    enviar: (e, d) => {
      const nome = String(d["nome"]), envio = `${String(d["grupo"])}/${String(d["envio"])}`;
      const chegou = envios.get(envio);
      if (chegou === undefined || !chegou.has("g") || !chegou.has("p")) return { ok: false, erro: "emote_formato", texto: "O servidor não aceitou a imagem. Escolha outra." };
      envios.delete(envio);
      const id = `e${Date.now().toString(16)}`.padStart(32, "0");
      // para ver os erros na tela: estes nomes o "servidor" recusa
      if (nome === "repetido") return { ok: false, erro: "emote_nome_usado", texto: "Já existe um emote com esse nome. Escolha outro." };
      if (nome === "falha") return { ok: false, erro: "", texto: "Sem falar com o servidor. Confira a internet e tente de novo." };
      trocar(e, d["grupo"], (g) => ({ ...g, emotes: [...(g.emotes ?? []), { ...emotes(1, g.dono === true)[0]!, id, nome, meu: true, porId: g.dono ? "a" : null, por: g.dono ? "Você" : null }] }));
      return { ok: true, id };
    },
    renomear: (e, d) => trocar(e, d["grupo"], (g) => ({ ...g, emotes: (g.emotes ?? []).map((x) => x.id === d["id"] ? { ...x, nome: String(d["nome"]) } : x) })),
    remover: (e, d) => trocar(e, d["grupo"], (g) => ({ ...g, emotes: (g.emotes ?? []).filter((x) => x.id !== d["id"]) })),
    permitir: (e, d) => trocar(e, d["grupo"], (g) => ({ ...g, todos: d["todos"] === true })),
    impedir: (e, d) => trocar(e, d["grupo"], (g) => {
      const resto = (g.impedidos ?? []).filter((p) => p.id !== d["conta"]);
      return { ...g, impedidos: d["impedir"] === true ? [...resto, { id: String(d["conta"]), nome: PESSOAS[String(d["conta"])] ?? "alguém" }] : resto };
    }),
    visto: (e, d) => trocar(e, d["grupo"], (g) => ({ ...g, emotes: (g.emotes ?? []).map((x) => ({ ...x, novo: false })) })),
    removidos: () => ({ ok: true, emotes: TIRADOS }),
    liberar: () => ({ ok: true }),
    denunciar: () => ({ ok: true }),
  },
};

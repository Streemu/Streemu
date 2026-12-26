// O módulo `grupos` de mentira (prova no navegador): dois grupos, um que é meu, e as mesmas recusas do app nos campos vazios.

import { ErroDaPonte } from "../ponte";
import type { EstadoDosGrupos, Grupo, PessoaDoGrupo } from "../telas/grupos";
import { arteDeMentira } from "./arte-de-mentira";
import type { ModuloFalso } from "./canal";

type Mutavel<T> = { -readonly [K in keyof T]: T[K] };

const pessoa = (parte: Partial<PessoaDoGrupo> & Pick<PessoaDoGrupo, "id" | "apelido">): PessoaDoGrupo =>
  ({ real: null, dono: false, eu: false, cor: null, nivel: null, nivelConta: null, insignia: null, insigniaNome: null, ...parte });

export function gruposDeExemplo(): EstadoDosGrupos {
  return {
    carregando: false, ocupado: false, aviso: null, limiteNome: 40, limiteConvite: 200,
    vazio: "Você ainda não tem grupo. Crie um ou cole o convite de um amigo.",
    grupos: [
      {
        id: "g1", nome: "Noite de jogo", dono: true, detalhe: "3 pessoas · você é o dono",
        pessoas: [
          pessoa({ id: "a", apelido: "Mimi", dono: true, eu: true, cor: "lilas", nivelConta: 7 }),
          pessoa({ id: "b", apelido: "Teteu", real: "Mateus", nivelConta: 3 }),
          pessoa({ id: "c", apelido: "Um nome bem comprido que não cabe na linha", cor: "dourado-degrade" }),
        ],
      },
      { id: "g2", nome: "Família", dono: false, detalhe: "carregando...", pessoas: null },
    ],
    avatares: {}, artes: {},
  };
}

function avisar(e: Mutavel<EstadoDosGrupos>, texto: string, erro = false): { ok: boolean } {
  e.aviso = { texto, erro, seq: (e.aviso?.seq ?? 0) + 1 };
  return { ok: !erro };
}

const grupoDe = (e: EstadoDosGrupos, id: unknown): Grupo => {
  const g = e.grupos.find((x) => x.id === id);
  if (g === undefined) throw new ErroDaPonte("valor_invalido", "Esse grupo mudou. Abra a tela Grupos de novo e tente outra vez.");
  return g;
};

/** `?grupos=vazio` abre sem grupo nenhum; `erro` recusa a leitura (aparece o "Tentar de novo"). */
function estadoDaProva(): EstadoDosGrupos {
  const pedido = new URLSearchParams(globalThis.location?.search ?? "").get("grupos");
  if (pedido === "erro") throw new ErroDaPonte("falhou", "Não deu para ler os seus grupos. Confira a internet e tente de novo.");
  const e = gruposDeExemplo();
  return pedido === "vazio" ? { ...e, grupos: [], arte: arteDeMentira(280, 280) } : e;
}

export const gruposFalsos: ModuloFalso<Mutavel<EstadoDosGrupos>> = {
  estado: estadoDaProva,
  acoes: {
    criar: (e, d) => {
      const nome = String(d["nome"] ?? "").trim();
      if (nome === "") return avisar(e, "Dê um nome ao grupo (até 40 letras).", true);
      e.grupos = [...e.grupos, { id: `g${e.grupos.length + 1}`, nome, dono: true, detalhe: "1 pessoa · você é o dono", pessoas: [pessoa({ id: "a", apelido: "Mimi", dono: true, eu: true })] }];
      return avisar(e, `Grupo "${nome}" criado.`);
    },
    entrar: (e, d) => String(d["convite"] ?? "").trim() === "" ? avisar(e, "Cole o código ou o link do convite.", true) : avisar(e, "Você entrou no grupo."),
    copiar: (e, d) => avisar(e, `Convite de "${grupoDe(e, d["grupo"]).nome}" copiado. Mande para o amigo.`),
    renomear: (e, d) => avisar(e, `Grupo "${grupoDe(e, d["grupo"]).nome}" renomeado.`),
    trocar: (e, d) => { grupoDe(e, d["grupo"]); return avisar(e, "Convite trocado."); },
    sair: (e, d) => {
      const g = grupoDe(e, d["grupo"]);
      e.grupos = e.grupos.filter((x) => x.id !== g.id);
      return avisar(e, `Você saiu do grupo "${g.nome}".`);
    },
    remover: (e, d) => {
      const g = grupoDe(e, d["grupo"]);
      e.grupos = e.grupos.map((x) => x.id === g.id ? { ...x, pessoas: (x.pessoas ?? []).filter((p) => p.id !== d["pessoa"]) } : x);
      return avisar(e, "Pessoa removida.");
    },
  },
};

// O Cinema de mentira (prova no navegador e testes): lista, entrada e sessão, sem vídeo nenhum (o "buraco" fica vazio).

import { ErroDaPonte } from "../ponte";
import type { EstadoDoCinema, PessoaDoCinema, SessaoDoCinema } from "../telas/cinema-modelo";
import type { ModuloFalso } from "./canal";

type Mutavel<T> = { -readonly [K in keyof T]: T[K] extends readonly (infer U)[] ? U[] : T[K] };
export type CinemaFalso = Mutavel<EstadoDoCinema>;

const pessoa = (nome: string, papel: string | null = null, estado: string | null = null, tom = ""): PessoaDoCinema => ({ nome, papel, estado, tom, foto: null });

export function listaDeExemplo(): CinemaFalso {
  return {
    vista: "lista", aviso: null, semRede: null, participando: false, entrada: null, sessao: null,
    sessoes: [
      { id: "an-0001", nome: "A Viagem de Chihiro", anfitriao: "Bruno", estado: "Em reprodução", pessoas: 2, quem: [pessoa("Bruno"), pessoa("Lia")], capa: null },
      { id: "an-0002", nome: "Episódio 03", anfitriao: "Ana", estado: "Aguardando", pessoas: null, quem: [pessoa("Ana")], capa: null },
    ],
  };
}

export function sessaoDeExemplo(anfitriao = true): SessaoDoCinema {
  return {
    id: "s1", tipo: "arquivo", titulo: "Episódio 01", dono: anfitriao ? "Você" : "Bruno", anfitriao, linha: anfitriao ? "Você é o anfitrião · começa quando todos estiverem prontos" : "Com Bruno",
    pessoas: [pessoa("Você", anfitriao ? "anfitrião" : null, "pronto", "ok"), pessoa("Lia", null, "baixando 40%")],
    fila: { itens: ["Episódio 01", "Episódio 02", "Episódio 03"], atual: 0, minha: anfitriao, dono: anfitriao ? "Você" : "Bruno", aberta: false },
    opcoes: anfitriao ? { todos: false, transmitir: true, esperar: true, esperarVisivel: true } : null,
    controles: null, telaCheia: false,
  };
}

function entrar(e: CinemaFalso, id: string): void {
  const c = e.sessoes.find((s) => s.id === id);
  if (c === undefined) throw new ErroDaPonte("valor_invalido", "Essa sessão mudou ou acabou. Volte ao Cinema e escolha de novo.");
  e.vista = "entrada";
  e.entrada = {
    id, tipo: "entrada", titulo: c.nome, subtitulo: `Com ${c.anfitriao}`, estado: c.estado, pergunta: "Como você quer assistir?", rodape: "", capa: null, progresso: null,
    opcoes: [
      { codigo: "assistir", titulo: "Assistir sem baixar", detalhe: `Pela transmissão de ${c.anfitriao}; a qualidade pode ser reduzida.`, rotulo: "Assistir agora", primario: true, habilitado: true },
      { codigo: "principal", titulo: "Baixar e assistir", detalhe: "Baixe o arquivo original (2,1 GB) e entre após a conferência.", rotulo: "Baixar e assistir", primario: false, habilitado: true },
      { codigo: "tenho", titulo: "Já tenho o arquivo", detalhe: "Escolha seu arquivo para conferir se corresponde ao da sessão.", rotulo: "Escolher arquivo", primario: false, habilitado: true },
    ],
  };
}

function abrir(e: CinemaFalso, anfitriao: boolean): void { e.vista = "sessao"; e.entrada = null; e.participando = true; e.sessao = sessaoDeExemplo(anfitriao); }

export function criarCinemaFalso(estado: () => CinemaFalso = listaDeExemplo): ModuloFalso<CinemaFalso> {
  return {
    estado,
    acoes: {
      entrar: (e, d) => entrar(e, String(d["id"])),
      criar: (e) => {
        e.vista = "entrada";
        e.entrada = {
          id: "criar", tipo: "criar", titulo: "Assistir um filme com o grupo", subtitulo: "", estado: "", pergunta: "Escolha o filme", rodape: "O arquivo vai direto do seu PC para o dos amigos.",
          capa: null, progresso: null,
          opcoes: [{ codigo: "principal", titulo: "Um filme do seu PC", detalhe: "O grupo fica sabendo e quem quiser entra.", rotulo: "Escolher arquivo", primario: true, habilitado: true }],
        };
      },
      voltar: (e) => { e.vista = "lista"; e.entrada = null; },
      retomar: (e) => { if (e.sessao !== null) e.vista = "sessao"; },
      escolher: (e, d) => abrir(e, d["id"] === "criar"),
      baixar: (e) => abrir(e, false),
      assistir: (e) => abrir(e, false),
      parar: () => {},
      soltar: (e, d) => abrir(e, d["id"] === "criar"),
      area: () => {},
      imagem: () => ({ imagem: null }),
      sair: (e) => { e.vista = "lista"; e.sessao = null; e.participando = false; },
      telaCheia: () => {},
      tecla: () => {},
      "fila.remover": (e, d) => {
        const s = e.sessao;
        if (s !== null) e.sessao = { ...s, fila: { ...s.fila, itens: s.fila.itens.filter((_, i) => i !== Number(d["indice"])) } };
      },
      "fila.mover": (e, d) => {
        const s = e.sessao;
        if (s === null) return;
        const itens = [...s.fila.itens];
        itens.splice(Number(d["para"]), 0, ...itens.splice(Number(d["indice"]), 1));
        e.sessao = { ...s, fila: { ...s.fila, itens } };
      },
    },
  };
}

/** Só na prova do navegador: `?cinema=calmo` (uma sessão, nada tocando) e `?cinema=vazio`. */
function daUrl(): CinemaFalso {
  const base = listaDeExemplo();
  const qual = new URLSearchParams(globalThis.location?.search ?? "").get("cinema");
  if (qual === "calmo") return { ...base, sessoes: base.sessoes.slice(1) };
  if (qual === "vazio") return { ...base, sessoes: [] };
  return base;
}

export const cinemaFalso = criarCinemaFalso(daUrl);

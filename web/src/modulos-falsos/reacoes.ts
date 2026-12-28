// A conversa da live de mentira (prova no navegador e testes). `?reacoes=vazia`, `ninguem`, `fora` ou `desligadas` trocam o estado; sem o parâmetro vem uma conversa com tudo o que a tela mostra.

import { ErroDaPonte } from "../ponte";
import type { EstadoDasReacoes, MensagemDaConversa } from "../telas/reacoes-modelo";
import type { ModuloFalso } from "./canal";

type Mutavel<T> = { -readonly [K in keyof T]: T[K] extends readonly (infer U)[] ? U[] : T[K] };
export type ReacoesFalso = Mutavel<EstadoDasReacoes>;

export function conversaDeExemplo(caso: string | null = null, agora = Date.now()): ReacoesFalso {
  const msg = (n: number, nome: string, texto: string, extra: Partial<MensagemDaConversa> = {}): MensagemDaConversa =>
    ({ n, nome, cor: null, texto, quando: agora - (10 - n) * 4_000, eu: false, vezes: 1, silenciado: false, ...extra });
  const base: ReacoesFalso = {
    aoVivo: true, permitidas: true, naMinhaTela: true, foraDaTela: null, podem: 2, animarEmotes: true,
    mensagens: [
      msg(1, "Ana", "boa noite! que mapa é esse?", { cor: "#C09CD0" }),
      msg(2, "Você", "o novo, abriu hoje", { eu: true }),
      msg(3, "Bruno", "🔥", { cor: "#E8A24C", vezes: 3 }),
      msg(4, "Ana", "olha atrás de você, tem um bicho enorme vindo pela esquerda e acho que não vai dar tempo de correr até a porta", { cor: "#C09CD0" }),
      msg(5, "Caio", "spoiler: ele morre no final", { silenciado: true }),
      msg(6, "Bruno", ":smug:", { cor: "#E8A24C" }),
      msg(7, "Ana", "que jogada :gigachad: não acredito", { cor: "#C09CD0" }),
      msg(8, "Caio", ":neko: :rave: :serio:", { quando: agora }),
    ],
    silenciados: [{ id: "c-amigo0000002", nome: "Caio" }],
  };
  if (caso === "vazia" || caso === "ninguem") return { ...base, mensagens: [], silenciados: [], podem: caso === "ninguem" ? 0 : 2 };
  if (caso === "fora") return { ...base, foraDaTela: "Jogo em tela cheia exclusiva: as mensagens ficam guardadas aqui." };
  if (caso === "desligadas") return { ...base, permitidas: false };
  return base;
}

export function criarReacoesFalso(inicio: () => ReacoesFalso = () => conversaDeExemplo(typeof location === "undefined" ? null : new URLSearchParams(location.search).get("reacoes"))): ModuloFalso<ReacoesFalso> {
  return {
    estado: inicio,
    acoes: {
      enviar(e, d) {
        const texto = String(d["texto"]);
        const ultima = e.mensagens[e.mensagens.length - 1];
        if (!e.permitidas) throw new ErroDaPonte("valor_invalido", "As reações estão desligadas.");
        if (ultima?.eu === true && ultima.texto === texto) e.mensagens[e.mensagens.length - 1] = { ...ultima, vezes: ultima.vezes + 1 };
        else e.mensagens.push({ n: (ultima?.n ?? 0) + 1, nome: "Você", cor: null, texto, quando: Date.now(), eu: true, vezes: 1, silenciado: false });
      },
      permitir(e, d) { e.permitidas = d["ligado"] === true; },
      mostrar(e, d) { e.naMinhaTela = d["ligado"] === true; },
      silenciar(e, d) {
        const m = e.mensagens.find((x) => x.n === d["n"]);
        if (m === undefined || m.eu) throw new ErroDaPonte("valor_invalido", "Essa mensagem já saiu da conversa.");
        e.mensagens = e.mensagens.map((x) => (x.nome === m.nome ? { ...x, silenciado: true } : x));
        if (!e.silenciados.some((s) => s.nome === m.nome)) e.silenciados.push({ id: `s-${m.n}`, nome: m.nome });
      },
      dessilenciar(e, d) {
        const s = e.silenciados.find((x) => x.id === d["id"]);
        if (s === undefined) return;
        e.silenciados = e.silenciados.filter((x) => x !== s);
        e.mensagens = e.mensagens.map((x) => (x.nome === s.nome ? { ...x, silenciado: false } : x));
      },
    },
  };
}

export const reacoesFalso = criarReacoesFalso();

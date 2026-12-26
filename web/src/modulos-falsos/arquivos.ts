// Os módulos de mentira da tela Arquivos (navegador de prova e testes): os quatro do app (Ui/Web/ArquivosDaPonte.cs) com um envio em andamento, um pedido esperando e um histórico curto.

import { ErroDaPonte } from "../ponte";
import type { EstadoDeArquivos, EstadoDoHistorico, EstadoDosAmigos, EstadoDosPedidos } from "../telas/arquivos-modelo";
import type { ModuloFalso } from "./canal";

type Mudavel<T> = { -readonly [K in keyof T]: T[K] extends readonly (infer U)[] ? U[] : T[K] };

const acao = (texto: string, codigo: string, principal = false) => ({ texto, codigo, principal });

let serie = 0;
const fakeFile = (nome: string, tamanho: string, tipo: "arquivo" | "programa" = "arquivo") => ({ id: `f${++serie}`, nome, tamanho, tipo });

function rodape(e: Mudavel<EstadoDeArquivos>): void {
  const n = e.escolhidos.length;
  const falta = e.amigo === null && n === 0 ? "Escolha um amigo e os arquivos" : e.amigo === null ? "Escolha para quem enviar" : n === 0 ? "Escolha os arquivos" : null;
  e.rodape = [n > 0 ? `${n} arquivo${n > 1 ? "s" : ""}` : "", falta ?? ""].filter((t) => t !== "").join(" · ");
  e.podeEnviar = falta === null;
}

const texto = (dados: Readonly<Record<string, unknown>>, chave: string): string => String(dados[chave] ?? "");

function acrescentar(e: Mudavel<EstadoDeArquivos>, nome: string, tamanho: string): void {
  if (e.escolhidos.length >= e.maximo) { e.aviso = `Vão no máximo ${e.maximo} arquivos por vez: 1 ficou de fora. Mande o resto em outro envio.`; return; }
  if (e.escolhidos.some((a) => a.nome === nome)) { e.aviso = "Um arquivo já estava na lista."; return; }
  e.escolhidos = [...e.escolhidos, fakeFile(nome, tamanho)];
  e.aviso = null;
}

/** `?arquivos=semamigos`, `desligado` ou `erro` abrem esses estados na prova. */
const pedidoDaProva = (): string | null => new URLSearchParams(globalThis.location?.search ?? "").get("arquivos");

const arquivos: ModuloFalso<Mudavel<EstadoDeArquivos>> = {
  estado: () => {
    if (pedidoDaProva() === "erro") throw new ErroDaPonte("falhou", "Não deu para abrir o envio de arquivos. Tente de novo.");
    const e: Mudavel<EstadoDeArquivos> = {
      ligado: true, amigo: null, escolhidos: [fakeFile("fase-final.zip", "1,2 GB"), fakeFile("mumu.png", "840 KB")], maximo: 20, rodape: "", podeEnviar: false, aviso: null, pasta: "Streemu",
      andamento: [
        { pedido: "pedidoEmCurso01", letra: "L", titulo: "gameplay.mp4 para Lia", apoio: "arquivo 1 de 2 · 42% · 18,4 MB/s · faltam 2 min", selo: null, tom: null, pct: 42, acoes: [acao("Cancelar", "cancelar")] },
        { pedido: "pedidoEsperando", letra: "B", titulo: "mapa.zip de Bia", apoio: "312,0 MB · expira em 9 min", selo: null, tom: null, pct: null, acoes: [acao("Aceitar", "aceitar", true), acao("Recusar", "recusar")] },
        { pedido: "pedidoTerminado", letra: "R", titulo: "captura.png de Rafa", apoio: "2,4 MB · na pasta de recebidos", selo: "Conferido ✓", tom: "ok", pct: null, acoes: [acao("Abrir", "abrir"), acao("Mostrar na pasta", "pasta")] },
      ],
    };
    if (pedidoDaProva() === "desligado") e.ligado = false;
    if (pedidoDaProva() === "semamigos") e.andamento = [];
    rodape(e);
    return e;
  },
  acoes: {
    amigo: (e, d) => { e.amigo = texto(d, "id"); rodape(e); },
    escolher: (e) => { acrescentar(e, `documento-${e.escolhidos.length + 1}.pdf`, "3,1 MB"); rodape(e); },
    soltar: (e) => { acrescentar(e, `solto-${e.escolhidos.length + 1}.txt`, "12 KB"); rodape(e); },
    tirar: (e, d) => {
      if (!e.escolhidos.some((a) => a.id === d["id"])) throw new ErroDaPonte("nao_existe", "Esse arquivo já saiu da lista.");
      e.escolhidos = e.escolhidos.filter((a) => a.id !== d["id"]);
      e.aviso = null;
      rodape(e);
    },
    enviar: (e) => {
      if (!e.podeEnviar) throw new ErroDaPonte("falta", "Escolha um amigo e os arquivos.");
      e.andamento = [{ pedido: "pedidoNovo0001", letra: "?", titulo: `${e.escolhidos.length} arquivos`, apoio: "Esperando aceitar · expira em 10 min", selo: null, tom: null, pct: null, acoes: [acao("Cancelar pedido", "cancelar")] }, ...e.andamento];
      e.escolhidos = [];
      e.aviso = null;
      rodape(e);
    },
    pedido: (e, d) => {
      const linha = e.andamento.find((a) => a.pedido === d["pedido"]);
      if (linha === undefined || !linha.acoes.some((a) => a.codigo === d["codigo"])) throw new ErroDaPonte("mudou_o_pedido", "Esse pedido mudou. Olhe a lista de novo.");
      if (d["codigo"] === "aceitar") e.andamento = e.andamento.map((a) => (a === linha ? { ...a, apoio: "Conectando com o amigo...", acoes: [acao("Cancelar", "cancelar")] } : a));
      else if (d["codigo"] === "recusar" || d["codigo"] === "cancelar") e.andamento = e.andamento.map((a) => (a === linha ? { ...a, selo: "Cancelado", tom: "neutro", pct: null, acoes: [] } : a));
    },
    trocarPasta: (e) => { e.pasta = "Arquivos do grupo"; },
  },
};

const amigos: ModuloFalso<EstadoDosAmigos> = {
  estado: () => ({
    amigos: (pedidoDaProva() === "semamigos" ? [] : ["Lia", "Bia", "Rafa", "Caio", "Duda", "Nanda", "Teo"]).map((apelido, i) => ({
      id: `c-amigo${i}`, apelido, letra: apelido.slice(0, 1), foto: null, corDoNome: i === 0 ? "lilas" : i === 2 ? "dourado-degrade" : null, insignia: null,
    })),
  }),
};

const historico: ModuloFalso<Mudavel<EstadoDoHistorico>> = {
  estado: () => ({
    recebidos: [
      { id: "h1", letra: "R", titulo: "captura.png", apoio: "De Rafa · hoje, 14:32 · 2,4 MB", selo: "Conferido ✓", tom: "ok", pct: null, acoes: [acao("Abrir", "abrir"), acao("Mostrar na pasta", "pasta"), acao("Pedir de novo", "de-novo")] },
      { id: "h2", letra: "L", titulo: "replay.zip", apoio: "De Lia · ontem, 23:40 · 640,0 MB", selo: "Parou", tom: "atencao", pct: null, acoes: [acao("Pedir de novo", "de-novo")] },
    ],
    enviados: [{ id: "h3", letra: "B", titulo: "fotos.zip", apoio: "Para Bia · 15/11, 21:10 · 88,0 MB", selo: "Recusado", tom: "neutro", pct: null, acoes: [acao("Mostrar na pasta", "pasta")] }],
  }),
  acoes: {
    acao: (e, d) => {
      const item = [...e.recebidos, ...e.enviados].find((i) => i.id === d["id"]);
      if (item === undefined || !item.acoes.some((a) => a.codigo === d["codigo"])) throw new ErroDaPonte("mudou_o_historico", "Essa linha do histórico mudou. Olhe a lista de novo.");
    },
    limpar: (e) => { e.recebidos = []; e.enviados = []; },
  },
};

const pedidos: ModuloFalso<Mudavel<EstadoDosPedidos>> = {
  estado: () => ({
    pedidos: [{ pedido: "pedidoEsperando", letra: "B", alerta: false, titulo: "Bia quer te mandar mapa.zip", apoio: "312,0 MB · expira em 9 min", arquivos: [{ nome: "mapa.zip", tamanho: "312,0 MB" }], pasta: "Streemu", acoes: [acao("Aceitar", "aceitar", true), acao("Recusar", "recusar")] }],
  }),
  acoes: {
    pedido: (e, d) => {
      if (!e.pedidos.some((p) => p.pedido === d["pedido"])) throw new ErroDaPonte("mudou_o_pedido", "Esse pedido mudou. Olhe a lista de novo.");
      e.pedidos = e.pedidos.filter((p) => p.pedido !== d["pedido"]);
    },
    trocarPasta: (e) => { e.pedidos = e.pedidos.map((p) => ({ ...p, pasta: "Arquivos do grupo" })); },
  },
};

export const MODULOS_DE_ARQUIVOS: Readonly<Record<string, ModuloFalso<any>>> = {
  arquivos,
  arquivosamigos: amigos,
  arquivoshistorico: historico,
  pedidosarquivo: pedidos,
};

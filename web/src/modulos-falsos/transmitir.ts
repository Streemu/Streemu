// O Transmitir de mentira (prova no navegador e testes): as mesmas chaves do app (Ui/Web/TransmitirDaPonte.cs). `?transmitir=ao-vivo` abre em "Sua transmissão", `falha`, `vazio` e `muitas` (janelas demais) mostram esses estados.

import type { ModuloFalso } from "./canal";
import { ErroDaPonte } from "../ponte";
import type { EstadoDoTransmitir } from "../telas/transmitir.modelo";

type Mutavel<T> = T extends readonly (infer U)[] ? Mutavel<U>[] : T extends object ? { -readonly [K in keyof T]: Mutavel<T[K]> } : T;
export type EstadoFalso = Mutavel<EstadoDoTransmitir>;

const PESSOAS = ["Ana", "Bruno", "Carla", "Duda", "Eli", "Fabi", "Gil", "Helô"].map((nome, i) => ({ id: `c-amigo000000${i}`.slice(0, 14), nome }));

export function preparoDeExemplo(): EstadoFalso {
  return {
    modo: "preparar", titulo: "Transmitir", coluna: false, ocupado: false, progresso: "", falha: null, botao: "Começar a transmitir", pedidoDeConvidados: 0, sugestao: null, live: null,
    podeComecar: true,
    fontes: {
      carregando: false, geracao: 1, vazio: "Nenhuma tela ou janela encontrada. Abra o jogo e ele aparece aqui.", selecionada: "f3",
      itens: [
        { id: "f1", tipo: "tela", nome: "Tela 1 (principal)" },
        { id: "f2", tipo: "tela", nome: "Tela 2" },
        { id: "f3", tipo: "janela", nome: "Valorant" },
        { id: "f4", tipo: "janela", nome: "Stardew Valley" },
        { id: "f5", tipo: "janela", nome: "Um documento com um título comprido que não cabe no cartão - Editor de texto" },
        { id: "f6", tipo: "janela", nome: "Spotify" },
      ],
    },
    opcoes: {
      altura: 1080, alturas: [{ valor: 720, rotulo: "720p" }, { valor: 1080, rotulo: "1080p" }, { valor: 1440, rotulo: "1440p" }, { valor: 0, rotulo: "Original" }],
      fps: 60, quadros: [{ valor: 30, beta: false }, { valor: 60, beta: false }, { valor: 90, beta: true }, { valor: 120, beta: true }],
      som: 1, sons: [{ valor: 1, rotulo: "PC sem Discord" }, { valor: 0, rotulo: "Só o app escolhido" }, { valor: 2, rotulo: "Sem som" }],
    },
    privacidade: {
      privada: false, maximo: 5, frase: "A sala é de 6 pessoas contando você: no máximo 5 convidados.",
      vazio: "Nenhum amigo online agora. Dá para convidar depois, com a live no ar.", amigos: PESSOAS.map((p) => ({ ...p, marcado: false })),
    },
    avancados: [
      { id: "ofertaNoJogo", rotulo: "Avisar por cima do jogo quando a live ficar abaixo de 60 FPS", nota: "Desligado, o aviso de 30 FPS aparece só na janela do Streemu.", ligado: true },
      { id: "fpsSegueCaptura", rotulo: "Baixar o FPS sozinho quando o PC não acompanha", nota: "Se a captura e o encoder não acompanharem por cerca de um minuto, a live desce um degrau.", ligado: true },
    ],
  };
}

export function noArDeExemplo(privada = true): EstadoFalso {
  return {
    modo: "minhaLive", titulo: "Sua transmissão", coluna: false, ocupado: false, progresso: "", falha: null, botao: "Começar a transmitir", pedidoDeConvidados: 0, sugestao: null,
    live: {
      jogo: "Valorant", qualidade: "1080p 60 FPS", assistindo: 2, resumo: "2 pessoas assistindo", previaAberta: false, previa: "Ver sua prévia", privada, linkDaLive: !privada,
      quem: [{ ...PESSOAS[0]!, foto: imagemDeExemplo("ana") }, { ...PESSOAS[1]!, foto: null }], fonte: { id: "atual", tipo: "janela", nome: "Valorant" }, versao: 1,
      convidados: privada ? {
        pessoas: PESSOAS.map((p, i) => ({ ...p, convidada: i < 2 })), resumo: "3 de 6 na sala (contando você).", vazio: "Ninguém online agora.",
      } : null,
    },
  };
}

const imagemDeExemplo = (id: string): string => {
  const tom = 250 + (id.length * 37 + id.charCodeAt(id.length - 1) * 11) % 90;
  const svg = `<svg xmlns='http://www.w3.org/2000/svg' width='320' height='180'><rect width='320' height='180' fill='hsl(${tom} 40% 22%)'/><circle cx='230' cy='60' r='34' fill='hsl(${tom} 55% 55%)'/><rect y='130' width='320' height='50' fill='hsl(${tom} 35% 32%)'/></svg>`;
  return `data:image/svg+xml,${encodeURIComponent(svg)}`;
};

function trocar(e: EstadoFalso, novo: EstadoFalso): void {
  for (const chave of Object.keys(e)) delete (e as unknown as Record<string, unknown>)[chave];
  Object.assign(e, novo);
}

const recusar = (frase: string): never => { throw new ErroDaPonte("valor_invalido", frase); };

export function criarTransmitirFalso(inicio: () => EstadoFalso = preparoDeExemplo): ModuloFalso<EstadoFalso> {
  return {
    estado: inicio,
    acoes: {
      selecionar(e, d) {
        if (!e.fontes?.itens.some((f) => f.id === d["id"])) recusar("Essa tela ou janela fechou. Escolha outra.");
        e.fontes!.selecionada = String(d["id"]);
        e.podeComecar = true;
      },
      miniatura: (_e, d) => ({ id: d["id"], versao: d["versao"], imagem: imagemDeExemplo(String(d["id"])) }),
      qualidade(e, d) { e.opcoes!.altura = Number(d["altura"]); },
      fps(e, d) { e.opcoes!.fps = Number(d["fps"]); },
      som(e, d) { e.opcoes!.som = Number(d["som"]); },
      privada(e, d) { e.privacidade!.privada = d["ligada"] === true; },
      convidado(e, d) {
        const amigos = e.privacidade!.amigos, amigo = amigos.find((a) => a.id === d["id"]);
        if (amigo === undefined) return;
        if (d["marcado"] === true && amigos.filter((a) => a.marcado).length >= e.privacidade!.maximo) recusar(e.privacidade!.frase);
        amigo.marcado = d["marcado"] === true;
      },
      avancado(e, d) { const a = e.avancados!.find((x) => x.id === d["opcao"]); if (a) a.ligado = d["ligado"] === true; },
      comecar(e, d) {
        if (d["modo"] !== e.modo) recusar("A tela mudou. Confira as opções e toque de novo.");
        trocar(e, noArDeExemplo(e.privacidade?.privada === true));
      },
      voltar() {},
      painel() {}, // o painel do Início só avisa o app que está à vista
      trocar(e) {
        const preparo = preparoDeExemplo();
        trocar(e, { ...preparo, modo: "trocar", titulo: "Trocar o que transmitir", botao: "Aplicar alteração", privacidade: null });
      },
      previa(e) {
        const live = e.live!;
        live.previaAberta = !live.previaAberta;
        live.previa = live.previaAberta ? "Fechar sua prévia" : "Ver sua prévia";
      },
      copiarLink(e) { if (e.live?.linkDaLive !== true) throw new ErroDaPonte("valor_invalido", "O link só existe com a sua live no ar e pública."); },
      encerrar(e) { trocar(e, preparoDeExemplo()); },
      convidar(e, d) { const p = e.live!.convidados!.pessoas.find((x) => x.id === d["id"]); if (p) p.convidada = true; },
      remover(e, d) { const p = e.live!.convidados!.pessoas.find((x) => x.id === d["id"]); if (p) p.convidada = false; },
      sugestao(e) { e.sugestao = null; },
    },
  };
}

function estadoDaProva(): EstadoFalso {
  const pedido = typeof location === "undefined" ? null : new URLSearchParams(location.search).get("transmitir");
  if (pedido === "ao-vivo") {
    const e = noArDeExemplo();
    e.sugestao = { titulo: "Sua live está abaixo de 60 FPS", texto: "Chegam ~38 quadros por segundo. Em 30 FPS a imagem fica mais estável e o PC trabalha menos.", aceitar: "Usar 30 FPS", recusar: "Agora não" };
    return e;
  }
  const e = preparoDeExemplo();
  if (pedido === "falha") { e.falha = "Não deu para transmitir: a janela escolhida fechou. Abra o jogo e selecione a janela novamente."; e.botao = "Tentar novamente"; }
  if (pedido === "vazio") { e.fontes!.itens = []; e.fontes!.selecionada = null; e.podeComecar = false; }
  if (pedido === "convidados") e.privacidade!.privada = true;
  if (pedido === "muitas") e.fontes!.itens.push(...Array.from({ length: 24 }, (_, i) => ({ id: `f${i + 7}`, tipo: "janela" as const, nome: `Janela ${i + 7}` })));
  return e;
}

export const transmitirFalso: ModuloFalso<EstadoFalso> = criarTransmitirFalso(estadoDaProva);

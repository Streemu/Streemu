// Cliente da sala do grupo no navegador (plano 045, B3; docs/PROTOCOLO-SALA.md). Sem tela: quem desenha é a página que usa.
// A conexão vai ao Worker do site (/web/sala/<grupo>), que troca o cookie pelo Authorization. A página não vê credencial nenhuma.

import type { MensagemDeUso } from "./pulso-de-uso";

export interface LiveDeMembro { readonly sala: string; readonly jogo: string; readonly qualidade: string; readonly desde: number; readonly assistindo: number }
/** `proto` é a versão da sinalização do navegador que o app daquela conta atende; sem ele, o app não atende quem assiste pelo navegador. */
export interface MembroDaSala { readonly id: string; readonly apelido: string; readonly versao: string; readonly ao_vivo: LiveDeMembro | null; readonly proto?: number; readonly vis?: unknown }
export interface RetratoDaSala {
  readonly grupo: { readonly id: string; readonly nome: string };
  readonly membros: readonly MembroDaSala[];
  readonly ausentes: readonly { readonly id: string; readonly apelido: string; readonly vis?: unknown }[];
}

/** `reconectando.abriu` é falso quando a conexão nem chegou a abrir: o navegador não diz o motivo, então a página deve conferir a sessão (`/web/estado`). */
export type EstadoDaSala =
  | { readonly tipo: "conectada" }
  | { readonly tipo: "reconectando"; readonly abriu: boolean; readonly esperaMs: number }
  | { readonly tipo: "outra_aba" | "removido" | "sessao" | "saiu" | "parada" };

/** O pedaço do `WebSocket` que a sala usa; o teste põe um falso no lugar. */
export interface SocketDaSala {
  send(texto: string): void;
  close(): void;
  onopen: ((e: unknown) => void) | null;
  onmessage: ((e: { data: unknown }) => void) | null;
  onclose: ((e: { code: number }) => void) | null;
}

export interface OuvintesDaSala {
  aoMudarEstado(estado: EstadoDaSala): void;
  aoReceberMembros(retrato: RetratoDaSala): void;
  /** Mensagem de outro membro (o `msg.tipo` é combinado entre os clientes, não com o relay). */
  /** `cx` identifica a conexão que mandou: devolva-o no `enviar` para a resposta voltar só a ela. */
  aoReceberDe(de: string, apelido: string, msg: Record<string, unknown>, cx: string): void;
  /** O destino do último `enviar` não está conectado. Com `cx`, só aquela conexão saiu; a conta pode seguir na sala. */
  aoNaoEntregar(para: string, cx?: string): void;
  /** A moderação encerrou a live dessa conta: quem assiste fecha o player. */
  aoEncerrarLive(conta: string): void;
  /** A moderação mandou parar a MINHA live (`encerrar_live`). */
  aoEncerrarMinhaLive?(): void;
}

/** A minha live pelo navegador. `proto` é a versão das mensagens `web_*` que a página atende, mandada no `ola` só enquanto transmite. */
export interface AnuncioDeLive { readonly proto: number; readonly live: LiveDeMembro }

export interface OpcoesDaSala {
  readonly abrirSocket: () => SocketDaSala;
  readonly apelido: string;
  readonly ouvintes: OuvintesDaSala;
  readonly agendar: (acao: () => void, ms: number) => () => void;
}

export interface SalaWeb {
  /** `false` quando não há conexão aberta: nada é guardado para depois. */
  enviar(para: string, msg: Record<string, unknown>, cx?: string): boolean;
  /** O pulso de uso da conta (pulso-de-uso.ts). `false` sem conexão aberta: nada é guardado. */
  enviarUso(mensagem: MensagemDeUso): boolean;
  /** Registra que abri a live de `alvo`; com `privada` (o id da transmissão), o aviso que o grupo não vê. */
  avisarQueAssiste(alvo: string, privada?: string): boolean;
  /** Põe, atualiza ou tira (`null`) a minha live. Fica guardada: a sala repete sozinha quando conecta ou reconecta. */
  anunciar(anuncio: AnuncioDeLive | null): void;
  parar(): void;
}

const PING_MS = 25_000;
const ESPERA_MINIMA_MS = 2_000;
const ESPERA_MAXIMA_MS = 60_000;
// uma conexão que não abre nem fecha (barrada pela CSP não avisa o fecho; um proxy pode só segurar) deixaria a sala parada para sempre
export const PRAZO_PARA_ABRIR_MS = 20_000;
// Fechos em que reconectar é errado (PROTOCOLO-SALA 6 e CONTRATO 5.7: no navegador o 4000 é outra aba, e insistir derrubaria as duas sem parar).
const FECHOS_FINAIS: Readonly<Record<number, "outra_aba" | "removido" | "sessao" | "saiu">> = { 4000: "outra_aba", 4003: "removido", 4004: "sessao", 4005: "saiu" };

/** Endereço da sala a partir da origem da página. Ex.: `urlDaSala("https://www.streemu.com.br", "ABCDEFGH")` → `wss://www.streemu.com.br/web/sala/ABCDEFGH`. */
export function urlDaSala(origem: string, grupo: string): string {
  return `${origem.replace(/^http/, "ws")}/web/sala/${encodeURIComponent(grupo)}`;
}

function lerObjeto(dado: unknown): Record<string, unknown> | null {
  if (typeof dado !== "string") return null;
  try {
    const j: unknown = JSON.parse(dado);
    return j !== null && typeof j === "object" && !Array.isArray(j) ? (j as Record<string, unknown>) : null;
  } catch { return null; } // o "pong" é texto puro e cai aqui
}

function entregar(ouvintes: OuvintesDaSala, m: Record<string, unknown>): void {
  if (m.t === "membros" && Array.isArray(m.membros)) ouvintes.aoReceberMembros(m as unknown as RetratoDaSala);
  else if (m.t === "de" && typeof m.de === "string" && m.msg && typeof m.msg === "object") ouvintes.aoReceberDe(m.de, String(m.apelido ?? ""), m.msg as Record<string, unknown>, String(m.cx ?? ""));
  else if (m.t === "erro" && m.motivo === "offline" && typeof m.para === "string") ouvintes.aoNaoEntregar(m.para);
  else if (m.t === "erro" && m.motivo === "conexao" && typeof m.para === "string") ouvintes.aoNaoEntregar(m.para, String(m.cx ?? ""));
  else if (m.t === "live_encerrada" && typeof m.conta === "string") ouvintes.aoEncerrarLive(m.conta);
  else if (m.t === "encerrar_live") ouvintes.aoEncerrarMinhaLive?.();
}

/** Abre a sala e a mantém aberta até `parar()` ou um fecho final. Ex.: `criarSalaWeb({ abrirSocket: () => new WebSocket(url), apelido, ouvintes, agendar })`. */
export function criarSalaWeb({ abrirSocket, apelido, ouvintes, agendar }: OpcoesDaSala): SalaWeb {
  let socket: SocketDaSala | null = null;
  let aberta = false, parada = false, espera = ESPERA_MINIMA_MS;
  let cancelar: () => void = () => {};
  let cancelarAbertura: () => void = () => {};
  let anuncio: AnuncioDeLive | null = null;

  const bater = (): void => { cancelar = agendar(() => { socket?.send("ping"); bater(); }, PING_MS); };

  function aoAbrir(): void {
    cancelarAbertura();
    aberta = true;
    espera = ESPERA_MINIMA_MS;
    dizerOla();
    if (anuncio) dizerEstado(); // o relay zera a live no `ola`: quem reconecta transmitindo tem de dizer de novo
    bater();
    ouvintes.aoMudarEstado({ tipo: "conectada" });
  }

  function aoFechar(codigo: number): void {
    const abriu = aberta;
    aberta = false;
    cancelar();
    cancelarAbertura();
    if (parada) return;
    const final = FECHOS_FINAIS[codigo];
    if (final) { parada = true; ouvintes.aoMudarEstado({ tipo: final }); return; }
    const esperaMs = espera;
    espera = Math.min(espera * 2, ESPERA_MAXIMA_MS);
    cancelar = agendar(conectar, esperaMs);
    ouvintes.aoMudarEstado({ tipo: "reconectando", abriu, esperaMs });
  }

  function conectar(): void {
    const novo = (socket = abrirSocket());
    novo.onopen = aoAbrir;
    novo.onmessage = (e) => { const m = lerObjeto(e.data); if (m) entregar(ouvintes, m); };
    novo.onclose = (e) => aoFechar(e.code);
    cancelarAbertura = agendar(() => {
      novo.onopen = novo.onmessage = novo.onclose = null; // o que ainda vier dela não vale
      novo.close();
      aoFechar(1006);
    }, PRAZO_PARA_ABRIR_MS);
  }

  function mandar(objeto: Record<string, unknown>): boolean {
    if (!aberta || !socket) return false;
    socket.send(JSON.stringify(objeto));
    return true;
  }

  // repetir o `ola` na mesma conexão é o jeito de pôr e tirar o `proto`: o relay mantém o `cx`, por onde a sinalização em curso segue
  const dizerOla = (): boolean => mandar({ t: "ola", apelido, versao: "web", ...(anuncio ? { proto: anuncio.proto } : {}) });
  const dizerEstado = (): boolean => mandar({ t: "estado", ao_vivo: anuncio?.live ?? null });

  conectar();
  return {
    enviar: (para, msg, cx) => mandar({ t: "para", para, ...(cx ? { cx } : {}), msg }),
    enviarUso: (mensagem) => mandar(mensagem),
    avisarQueAssiste: (alvo, privada) => mandar(privada ? { t: "assistindo_privada", alvo, id: privada } : { t: "atividade", tipo: "assistindo", alvo }),
    anunciar(novo) {
      const antes = anuncio;
      anuncio = novo;
      if (novo) {
        if (!antes) dizerOla();
        dizerEstado();
      } else if (antes) {
        dizerEstado();
        dizerOla();
      }
    },
    parar() {
      if (parada) return;
      parada = true;
      aberta = false;
      cancelar();
      cancelarAbertura();
      socket?.close();
      ouvintes.aoMudarEstado({ tipo: "parada" });
    },
  };
}

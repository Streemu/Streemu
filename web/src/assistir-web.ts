// Assistir uma live pelo navegador (plano 045, B5; docs/PROTOCOLO-SALA.md, seção 5). Sem tela: a página desenha o estado.
// O navegador oferta, o app de quem transmite responde, e os candidatos ICE vão um a um nos dois sentidos pela sala.

import { SemH264 } from "./player-modelo";
import type { RetratoDaSala, SalaWeb } from "./sala-web";

/** Versão das mensagens `web_*`; o app anuncia a dele em `ola.proto`. */
export const PROTO_WEB = 1;
const ESPERA_RESPOSTA_MS = 15_000;
const ESPERA_CONEXAO_MS = 20_000;
// quem reconecta na sala aparece sem live entre o `ola` e o `estado`: só depois disto "sem live" vale
export const FOLGA_SEM_LIVE_MS = 10_000;

export interface CandidatoIce { readonly candidato: string; readonly sdpMid: string | null; readonly linha: number }
export interface EventosDoPar { aoCandidato(c: CandidatoIce): void; aoConectar(midia: MediaStream): void; aoFalhar(): void }

/** A conexão de mídia que o espectador usa; a de verdade está em `par-web.ts`. */
export interface ParDeMidia {
  /** Motivo de o TURN não ter vindo, para explicar uma falha de conexão. */
  readonly avisoDaRede?: string | undefined;
  ofertar(): Promise<string>;
  /** Bytes de vídeo recebidos até agora (é por eles que se vê a imagem congelada), ou nulo se ainda não dá para saber. */
  medir?(): Promise<number | null>;
  aceitar(sdp: string): Promise<void>;
  candidato(c: CandidatoIce): Promise<void>;
  fechar(): void;
}

/** Com `codigoConvite` a live é privada (o código veio no `convite_privada`). */
export interface LiveAlvo { readonly conta: string; readonly apelido: string; readonly sala: string; readonly proto?: number | undefined; readonly codigoConvite?: string | undefined }

/**
 * Por que acabou. `falha`: rede, conexão ou silêncio; vale tentar de novo sozinho. `parou`: a pessoa saiu do ar; vale esperar ela voltar.
 * `recusa`: o app (ou a página) disse não. `moderacao`: a live foi encerrada pelo servidor.
 */
export type FimDaLive = "falha" | "parou" | "recusa" | "moderacao";

export type EstadoDeAssistir =
  | { readonly tipo: "pedindo" | "conectando" | "parado" }
  | { readonly tipo: "assistindo"; readonly midia: MediaStream }
  | { readonly tipo: "encerrado"; readonly motivo: string; readonly fim: FimDaLive };

export interface OpcoesDeAssistir {
  readonly alvo: LiveAlvo;
  readonly sessao: string;
  readonly sala: Pick<SalaWeb, "enviar" | "avisarQueAssiste">;
  readonly abrirPar: (eventos: EventosDoPar) => Promise<ParDeMidia>;
  readonly aoMudar: (estado: EstadoDeAssistir) => void;
  /** A live aparece no ar em alguma sala da conta: o retrato de UM grupo sem ela não a encerra. */
  readonly noAr?: () => boolean;
  readonly agendar: (acao: () => void, ms: number) => () => void;
}

/** Quem usa repassa o que chega da sala; ao sair da sala (removido, sessão encerrada), chama `parar`. */
export interface Assistir {
  receberDe(de: string, msg: Record<string, unknown>, cx: string): void;
  naoEntregue(para: string, cx?: string): void;
  liveEncerrada(conta: string): void;
  /** Cada lista nova da sala: é por ela que se vê o anfitrião parar de transmitir. */
  membros(retrato: RetratoDaSala): void;
  parar(): void;
}

/** Por que não dá para assistir a esta live pelo navegador, ou nulo. A Início do navegador usa a mesma frase. */
export function recusaPrevia({ apelido, proto }: Pick<LiveAlvo, "apelido" | "proto">): string | null {
  if (!proto) return `O Streemu de ${apelido} ainda não transmite para o navegador. Peça para atualizar o app.`;
  return proto > PROTO_WEB ? "Esta página está desatualizada. Recarregue e tente de novo." : null;
}

export function lerCandidato(msg: Record<string, unknown>): CandidatoIce | null {
  if (typeof msg.candidato !== "string" || typeof msg.linha !== "number") return null;
  return { candidato: msg.candidato, sdpMid: typeof msg.sdpMid === "string" ? msg.sdpMid : null, linha: msg.linha };
}

class Espectador implements Assistir {
  private par: ParDeMidia | null = null;
  private cxAnfitriao = "";
  private acabou = false;
  private ofertou = false;
  private respondido = false;
  private aceito = false;
  private assistindo = false;
  private meus: CandidatoIce[] = [];
  private dele: CandidatoIce[] = [];
  private cancelarPrazo: () => void = () => {};
  private cancelarFimDaLive: (() => void) | null = null;

  constructor(private readonly o: OpcoesDeAssistir) {}

  comecar(): void {
    const recusa = recusaPrevia(this.o.alvo);
    if (recusa) return this.encerrar(recusa, false, "recusa");
    this.o.aoMudar({ tipo: "pedindo" });
    this.prazo(ESPERA_RESPOSTA_MS, `${this.o.alvo.apelido} não respondeu. Tente de novo; se repetir, peça para atualizar o Streemu.`);
    this.ofertar().catch((e: unknown) => this.encerrar(e instanceof SemH264 ? e.message : "Este navegador não conseguiu preparar o vídeo. Atualize o navegador ou use o app.", false, "recusa"));
  }

  private async ofertar(): Promise<void> {
    const par = await this.o.abrirPar({ aoCandidato: (c) => this.candidatoMeu(c), aoConectar: (m) => this.conectou(m), aoFalhar: () => this.falhou() });
    if (this.acabou) return par.fechar();
    this.par = par;
    const sdp = await par.ofertar();
    if (this.acabou) return;
    const { sala, codigoConvite } = this.o.alvo;
    const foi = this.enviar({ tipo: "web_oferta", versao: PROTO_WEB, sala, sdp, ...(codigoConvite ? { codigo_convite: codigoConvite } : {}) });
    if (!foi) return this.encerrar("Sem conexão com a sala. Espere reconectar e tente de novo.", false, "falha");
    this.ofertou = true;
    for (const c of this.meus.splice(0)) this.candidatoMeu(c);
  }

  private enviar(msg: Record<string, unknown>): boolean {
    return this.o.sala.enviar(this.o.alvo.conta, { ...msg, sessao: this.o.sessao }, this.cxAnfitriao || undefined);
  }

  // o anfitrião não conhece a sessão antes da oferta: candidato que sair antes espera por ela
  private candidatoMeu(c: CandidatoIce): void {
    if (this.acabou) return;
    if (!this.ofertou) { this.meus.push(c); return; }
    this.enviar({ tipo: "web_candidato", candidato: c.candidato, sdpMid: c.sdpMid, linha: c.linha });
  }

  receberDe(de: string, msg: Record<string, unknown>, cx: string): void {
    if (this.acabou || de !== this.o.alvo.conta || msg.sessao !== this.o.sessao) return;
    // com o vídeo no ar, a sala do anfitrião pode ter reconectado (cx novo): o fim da mesma conta e sessão vale
    const fim = msg.tipo === "web_parar" || msg.tipo === "web_recusado";
    if (this.cxAnfitriao && cx !== this.cxAnfitriao && !(fim && this.assistindo)) return;
    const { apelido } = this.o.alvo;
    if (msg.tipo === "web_resposta" && typeof msg.sdp === "string") this.respondeu(msg.sdp, cx);
    else if (msg.tipo === "web_candidato") this.candidatoDele(lerCandidato(msg));
    else if (msg.tipo === "web_recusado") this.encerrar(typeof msg.motivo === "string" && msg.motivo ? msg.motivo : `${apelido} recusou o pedido.`, false, "recusa");
    // `live_acabou`: a live terminou de vez (o navegador manda), e não há o que reconectar; sem ele, foi só esta ligação
    else if (msg.tipo === "web_parar" && msg.live_acabou === true) this.encerrar(`${apelido} parou de transmitir.`, false, "parou");
    else if (msg.tipo === "web_parar") this.encerrar(`${apelido} encerrou a transmissão para você.`, false, "falha");
  }

  private respondeu(sdp: string, cx: string): void {
    if (this.respondido) return;
    this.respondido = true;
    this.cxAnfitriao = cx;
    this.o.aoMudar({ tipo: "conectando" });
    this.prazo(ESPERA_CONEXAO_MS, this.semConexao());
    this.aceitar(sdp).catch(() => this.encerrar(`A resposta de ${this.o.alvo.apelido} não serviu neste navegador. Atualize o navegador ou use o app.`, true, "recusa"));
  }

  private async aceitar(sdp: string): Promise<void> {
    await this.par?.aceitar(sdp);
    this.aceito = true;
    for (const c of this.dele.splice(0)) this.candidatoDele(c);
  }

  private candidatoDele(c: CandidatoIce | null): void {
    if (!c) return;
    if (!this.aceito) { this.dele.push(c); return; }
    this.par?.candidato(c).catch(() => {}); // um candidato ruim não derruba os outros
  }

  private conectou(midia: MediaStream): void {
    if (this.acabou) return;
    this.cancelarPrazo();
    const { conta, sala, codigoConvite } = this.o.alvo;
    // uma vez por ligação, como o app: é o que registra quem assistiu e deixa denunciar a live (spec 029, 6.2)
    if (!this.assistindo) this.o.sala.avisarQueAssiste(conta, codigoConvite ? sala : undefined);
    this.assistindo = true;
    this.o.aoMudar({ tipo: "assistindo", midia });
  }

  private semConexao(): string {
    const aviso = this.par?.avisoDaRede;
    return `Não deu para conectar com ${this.o.alvo.apelido}: a rede de um dos dois pode estar bloqueando. Tente de novo ou use o app.${aviso ? ` (${aviso})` : ""}`;
  }

  private falhou(): void {
    this.encerrar(this.assistindo ? `A conexão com ${this.o.alvo.apelido} caiu.` : this.semConexao(), true, "falha");
  }

  // com o vídeo no ar, a sala do anfitrião cair (o relay reiniciando) não é motivo para fechar: a mídia não passa por ela
  naoEntregue(para: string, cx?: string): void {
    if (this.assistindo || para !== this.o.alvo.conta || (cx && cx !== this.cxAnfitriao)) return;
    this.encerrar(`${this.o.alvo.apelido} saiu da sala. Tente de novo quando voltar.`, false, "falha");
  }

  liveEncerrada(conta: string): void {
    if (conta === this.o.alvo.conta) this.encerrar(`A transmissão de ${this.o.alvo.apelido} foi encerrada.`, false, "moderacao");
  }

  // a privada nunca aparece com live na lista; e anfitrião fora da lista é a sala dele caída, não o fim do vídeo
  membros(retrato: RetratoDaSala): void {
    const { conta, sala, codigoConvite, apelido } = this.o.alvo;
    const dono = retrato.membros.find((m) => m.id === conta);
    if (this.acabou || codigoConvite || !dono) return;
    if (dono.ao_vivo?.sala === sala || this.o.noAr?.()) {
      this.cancelarFimDaLive?.();
      this.cancelarFimDaLive = null;
      return;
    }
    this.cancelarFimDaLive ??= this.o.agendar(() => {
      this.cancelarFimDaLive = null;
      if (!this.o.noAr?.()) this.encerrar(`${apelido} parou de transmitir.`, true, "parou");
    }, FOLGA_SEM_LIVE_MS);
  }

  parar(): void {
    if (this.acabou) return;
    this.fechar(true);
    this.o.aoMudar({ tipo: "parado" });
  }

  private prazo(ms: number, motivo: string): void {
    this.cancelarPrazo();
    this.cancelarPrazo = this.o.agendar(() => this.encerrar(motivo, true, "falha"), ms);
  }

  private encerrar(motivo: string, avisar: boolean, fim: FimDaLive): void {
    if (this.acabou) return;
    this.fechar(avisar);
    this.o.aoMudar({ tipo: "encerrado", motivo, fim });
  }

  private fechar(avisar: boolean): void {
    this.acabou = true;
    this.cancelarPrazo();
    this.cancelarFimDaLive?.();
    if (avisar && this.ofertou) this.enviar({ tipo: "web_parar" });
    this.par?.fechar();
  }
}

/** Pede para assistir e acompanha até `parar()` ou um fim. Ex.: `assistirWeb({ alvo, sessao: crypto.randomUUID(), sala, abrirPar, aoMudar, agendar })`. */
export function assistirWeb(opcoes: OpcoesDeAssistir): Assistir {
  const espectador = new Espectador(opcoes);
  espectador.comecar();
  return espectador;
}

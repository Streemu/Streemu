// Transmitir a tela pelo navegador (spec 045, P3; docs/PROTOCOLO-SALA.md, seção 5). Sem DOM: a tela desenha o estado.
// Quem assiste oferta; esta página responde e prende as faixas da captura. As regras de quem entra e sai são as do app (MainForm.Navegador.cs).

import { PROTO_WEB, lerCandidato, type CandidatoIce } from "./assistir-web";
import { CapturaNegadaPeloSistema, type Captura, type OQueMostra, type Qualidade } from "./captura-web";
import type { ContaESalas, SinalDaSala } from "./modulos-web/conta-e-salas";
import type { RetratoDaSala, SalaWeb } from "./sala-web";

/** Cada espectador é um codificador à parte neste PC: 4 a 1080p60 já custam cerca de 2,2 núcleos (medido no plano 045, P1). */
export const MAXIMO_DE_ESPECTADORES = 4;
export const PRAZO_PARA_LIGAR_MS = 30_000;
/** A sala de quem assiste cai e volta (troca de rede, relay reiniciando) sem o vídeo parar: só depois disto a vaga é solta. */
export const FOLGA_SEM_SALA_MS = 20_000;
// o par da sessão substituída só fecha depois: fechando já, a queda chegaria antes da recusa e a página antiga reconectaria, derrubando a nova
export const ESPERA_DA_RECUSA_MS = 2_000;
/** O aviso do fim vai pela sala e a ligação é direta: fechando as duas juntas, o app via a queda antes do aviso e dizia "a conexão caiu". */
export const ESPERA_DO_FIM_MS = 1_000;
const SESSAO_VALIDA = /^[A-Za-z0-9_-]{1,64}$/;

export const FRASE_OUTRO_NAVEGADOR = "Você abriu esta live em outro navegador.";
export const FRASE_JA_AO_VIVO = "Você já está ao vivo em outro aparelho.";
export const FRASE_SEM_CONEXAO = "Sem conexão com a sala. Espere reconectar e tente de novo.";
export const FRASE_PAROU_DE_COMPARTILHAR = "Você parou de compartilhar, então a live acabou.";
export const FRASE_ENCERRADA = "Sua live foi encerrada.";
export const FRASE_NAO_CAPTUROU = "O navegador não conseguiu capturar. Tente de novo e escolha outra tela, janela ou aba.";
export const FRASE_CAPTURA_BLOQUEADA = "O computador bloqueou a captura. Libere a gravação de tela para o navegador nos ajustes do sistema e abra o navegador de novo.";
const FRASE_SEM_CONTA = "Entre na sua conta para transmitir.";

export interface FonteDeMidia { readonly video: MediaStreamTrack; readonly audio: MediaStreamTrack | null; readonly qualidade: Qualidade }
export interface EventosDoAnfitriao { aoCandidato(c: CandidatoIce): void; aoConectar(): void; aoFalhar(): void }

/** A conexão de mídia com um espectador; a de verdade está em `par-web.ts`. */
export interface ParDoAnfitriao {
  /** Aplica a oferta, prende as faixas e devolve a resposta. */
  responder(oferta: string, fonte: FonteDeMidia): Promise<string>;
  candidato(c: CandidatoIce): Promise<void>;
  /** Outra fonte nos mesmos remetentes, sem renegociar. */
  trocar(fonte: FonteDeMidia): Promise<void>;
  fechar(): void;
  /** `getStats` desta ligação, só para a telemetria. */
  estatisticas?(): Promise<RTCStatsReport>;
}

export interface Espectador { readonly conta: string; readonly nome: string }

export type EstadoDeTransmitir =
  | { readonly tipo: "parada" }
  | {
    readonly tipo: "noAr"; readonly mostra: OQueMostra; readonly comSom: boolean; readonly desde: number; readonly qualidade: Qualidade;
    readonly previa: MediaStream; readonly espectadores: readonly Espectador[];
  }
  | { readonly tipo: "encerrada"; readonly motivo: string };

export interface DependenciasDeTransmitir {
  readonly salas: Pick<ContaESalas, "situacao" | "situacaoDaSala" | "temSalaLigada" | "liveDe" | "anunciar" | "membros">;
  /** Abre o seletor do navegador (captura-web.ts); `null` = fechou sem escolher. */
  readonly capturar: (qualidade: Qualidade) => Promise<Captura | null>;
  readonly abrirPar: (eventos: EventosDoAnfitriao) => Promise<ParDoAnfitriao>;
  /** O id de 10 caracteres da live. */
  readonly novaSala: () => string;
  readonly agora: () => number;
  readonly agendar: (acao: () => void, ms: number) => () => void;
}

export interface Anfitriao extends SinalDaSala {
  readonly estado: EstadoDeTransmitir;
  /** O seletor do navegador está aberto. */
  readonly escolhendo: boolean;
  /** Chame direto do clique: o navegador só abre o seletor assim. */
  transmitir(qualidade: Qualidade): Promise<void>;
  /** Devolve o motivo quando a troca não deu; a live segue com a fonte de antes. */
  trocar(): Promise<string | null>;
  encerrar(): void;
  encerrarMinhaLive(): void;
  aoMudar(ouvinte: () => void): () => void;
  /** Retrato para a telemetria (telemetria-web.ts): a live no ar e um leitor de estatísticas por espectador ligado, sem conta nem nome. Nulo fora do ar. */
  medir(): MedidaDaLive | null;
}

export interface MedidaDaLive {
  readonly sala: string;
  readonly desde: number;
  readonly qualidade: Qualidade;
  readonly mostra: OQueMostra;
  /** `numero` é a ordem de chegada nesta live. */
  readonly pares: readonly { readonly numero: number; estatisticas(): Promise<RTCStatsReport> }[];
}

interface Sessao {
  readonly numero: number;
  readonly conta: string;
  readonly sid: string;
  readonly cx: string;
  /** A sala por onde o pedido chegou: a resposta e o fim vão por ela. */
  readonly sala: SalaWeb;
  par: ParDoAnfitriao | null;
  respondida: boolean;
  ligado: boolean;
  readonly meus: CandidatoIce[];
  readonly dele: CandidatoIce[];
  prazo: () => void;
  ausente: (() => void) | null;
}

type MaisDoFim = { readonly motivo?: string; readonly live_acabou?: true };

interface Live { readonly sala: string; readonly desde: number; readonly qualidade: Qualidade; captura: Captura }

class AnfitriaoWeb implements Anfitriao {
  estado: EstadoDeTransmitir = { tipo: "parada" };
  escolhendo = false;
  private live: Live | null = null;
  private anunciado = "";
  private numeros = 0;
  /** Cada fim muda a geração: o que estava esperando o seletor é jogado fora. */
  private geracao = 0;
  /** As lives que esta página já abriu: um retrato atrasado com uma delas não é "outro aparelho". */
  private readonly minhas = new Set<string>();
  private readonly sessoes = new Map<string, Sessao>();
  private readonly ouvintes = new Set<() => void>();

  constructor(private readonly deps: DependenciasDeTransmitir) {}

  aoMudar(ouvinte: () => void): () => void {
    this.ouvintes.add(ouvinte);
    return () => { this.ouvintes.delete(ouvinte); };
  }

  async transmitir(qualidade: Qualidade): Promise<void> {
    if (this.live || this.escolhendo) return;
    const antes = this.impedimento();
    if (antes) return this.mudar({ tipo: "encerrada", motivo: antes });
    const geracao = this.geracao;
    const captura = await this.escolher(qualidade);
    if (!captura) return;
    if ("recusa" in captura) return this.mudar({ tipo: "encerrada", motivo: captura.recusa });
    if (geracao !== this.geracao) return captura.parar();
    const depois = this.impedimento(); // o seletor pode ficar aberto por minutos
    if (depois) { captura.parar(); return this.mudar({ tipo: "encerrada", motivo: depois }); }
    const sala = this.deps.novaSala();
    this.minhas.add(sala);
    this.numeros = 0;
    this.live = { sala, desde: this.deps.agora(), qualidade, captura };
    this.vigiar(captura);
    this.publicar();
  }

  async trocar(): Promise<string | null> {
    const live = this.live;
    if (!live || this.escolhendo) return null;
    const nova = await this.escolher(live.qualidade);
    if (!nova) return null;
    if ("recusa" in nova) return nova.recusa;
    if (this.live !== live) { nova.parar(); return null; }
    const velha = live.captura;
    live.captura = nova;
    this.vigiar(nova);
    if (this.live !== live) { velha.parar(); return null; } // a fonte nova já chegou encerrada: o fim da live só parou ela
    const fonte = this.fonte(live);
    await Promise.all([...this.sessoes.values()].filter((s) => s.respondida).map((s) => s.par!.trocar(fonte).catch(() => {
      this.soltar(s, "web_parar"); // quem não trocou ficaria com a imagem parada: sai e pede de novo
    })));
    velha.parar();
    this.publicar();
    return null;
  }

  medir(): MedidaDaLive | null {
    const live = this.live;
    if (!live) return null;
    const pares = [...this.sessoes.values()].flatMap((s) => {
      const par = s.par;
      return s.ligado && par?.estatisticas ? [{ numero: s.numero, estatisticas: () => par.estatisticas!() }] : [];
    });
    return { sala: live.sala, desde: live.desde, qualidade: live.qualidade, mostra: live.captura.mostra, pares };
  }

  encerrar(): void {
    this.terminar({ tipo: "parada" });
  }

  encerrarMinhaLive(): void {
    if (this.live) this.terminar({ tipo: "encerrada", motivo: FRASE_ENCERRADA });
  }

  receberDe(de: string, msg: Record<string, unknown>, cx: string, sala: SalaWeb): void {
    if (msg.tipo === "web_oferta") this.oferta(de, msg, cx, sala);
    else if (msg.tipo === "web_candidato") this.candidato(de, msg, cx);
    else if (msg.tipo === "web_parar") this.parou(de, msg, cx);
    else if (msg.tipo === "quero_assistir") this.appAntigo(de, msg, cx, sala);
  }

  naoEntregue(para: string, cx?: string): void {
    const s = this.sessoes.get(para);
    // com o vídeo no ar, uma mensagem perdida na sala não fecha nada: quem saiu de vez é visto pela lista
    if (s && !s.ligado && (!cx || cx === s.cx) && this.soltar(s, null)) this.publicar();
  }

  liveEncerrada(): void {} // a live de outra pessoa: assunto de quem assiste

  membros(_retrato?: RetratoDaSala): void {
    if (!this.sessoes.size || !this.deps.salas.temSalaLigada()) return;
    const presentes = new Set(this.deps.salas.membros().map((m) => m.id));
    let saiu = false;
    for (const s of [...this.sessoes.values()]) {
      if (presentes.has(s.conta)) { s.ausente?.(); s.ausente = null; continue; }
      if (!s.ligado) saiu = this.soltar(s, null) || saiu;
      else s.ausente ??= this.deps.agendar(() => { s.ausente = null; if (this.soltar(s, null)) this.publicar(); }, FOLGA_SEM_SALA_MS);
    }
    if (saiu) this.publicar();
  }

  perdeuOGrupo(contas: ReadonlySet<string>): void {
    let saiu = false;
    for (const s of [...this.sessoes.values()]) if (contas.has(s.conta)) saiu = this.soltar(s, "web_parar") || saiu;
    if (saiu) this.publicar();
  }

  private mudar(estado: EstadoDeTransmitir): void {
    this.estado = estado;
    this.avisar();
  }

  private avisar(): void {
    for (const ouvinte of [...this.ouvintes]) {
      try { ouvinte(); } catch (e) { console.warn("[transmitir] um ouvinte falhou", e); }
    }
  }

  private meuNome(): string {
    const s = this.deps.salas.situacao;
    return s.tipo === "logada" && s.nome ? s.nome : "Quem transmite";
  }

  /** Por que não dá para entrar no ar agora, ou nulo. Sem `await`: roda antes do seletor, dentro do clique. */
  private impedimento(): string | null {
    const eu = this.deps.salas.situacao;
    if (eu.tipo !== "logada") return FRASE_SEM_CONTA;
    const sala = this.deps.salas.situacaoDaSala();
    if (sala.situacao !== "ligada") return sala.situacao === "semGrupo" || sala.apoio === false ? sala.frase : FRASE_SEM_CONEXAO;
    const noAr = this.deps.salas.liveDe(eu.conta);
    return typeof noAr === "string" && !this.minhas.has(noAr) ? FRASE_JA_AO_VIVO : null;
  }

  private async escolher(qualidade: Qualidade): Promise<Captura | null | { readonly recusa: string }> {
    const pedido = this.deps.capturar(qualidade); // antes de avisar a tela: nada entre o clique e o seletor
    this.escolhendo = true;
    this.avisar();
    try { return await pedido; }
    catch (e) { return { recusa: e instanceof CapturaNegadaPeloSistema ? FRASE_CAPTURA_BLOQUEADA : FRASE_NAO_CAPTUROU }; }
    finally { this.escolhendo = false; this.avisar(); }
  }

  private vigiar(captura: Captura): void {
    captura.aoAcabar(() => { if (this.live?.captura === captura) this.terminar({ tipo: "encerrada", motivo: FRASE_PAROU_DE_COMPARTILHAR }); });
  }

  private fonte({ captura, qualidade }: Live): FonteDeMidia {
    return { video: captura.video, audio: captura.audio, qualidade };
  }

  /** Conta às salas o que mudou na live e redesenha a tela. */
  private publicar(): void {
    const live = this.live;
    if (!live) return;
    const ligados = [...this.sessoes.values()].filter((s) => s.ligado);
    const anuncio = {
      proto: PROTO_WEB,
      live: { sala: live.sala, jogo: live.captura.mostra, qualidade: `${live.qualidade.altura}p ${live.qualidade.fps} FPS`, desde: live.desde, assistindo: ligados.length },
    };
    const chave = JSON.stringify(anuncio);
    if (chave !== this.anunciado) {
      this.anunciado = chave;
      this.deps.salas.anunciar(anuncio);
    }
    const nomes = new Map(this.deps.salas.membros().map((m) => [m.id, m.apelido]));
    this.mudar({
      tipo: "noAr", mostra: live.captura.mostra, comSom: live.captura.audio !== null, desde: live.desde, qualidade: live.qualidade,
      previa: live.captura.previa, espectadores: ligados.map((s) => ({ conta: s.conta, nome: nomes.get(s.conta) ?? "amigo" })),
    });
  }

  private terminar(final: EstadoDeTransmitir): void {
    this.geracao += 1;
    const live = this.live;
    if (live) {
      // antes de tirar a live: o aviso sai com a sala ainda de pé. `live_acabou` separa o fim de verdade da queda de UM espectador, que tenta de novo
      for (const s of [...this.sessoes.values()]) this.soltar(s, "web_parar", ESPERA_DO_FIM_MS, { live_acabou: true });
      this.live = null;
      this.anunciado = "";
      this.deps.salas.anunciar(null);
      live.captura.parar();
    }
    this.mudar(final);
  }

  private recusa(de: string, msg: Record<string, unknown>, live: Live): string | null {
    const eu = this.meuNome();
    if (msg.versao !== PROTO_WEB) return `A página de ${eu} não fala com a versão da sua. Recarreguem a página e tentem de novo.`;
    if (msg.sala !== live.sala) return `Essa transmissão do ${eu} acabou, mas tem outra no ar: clique em Assistir de novo.`;
    const deOutros = [...this.sessoes.keys()].filter((conta) => conta !== de).length;
    // a frase não diz "pelo navegador": aqui o app também conta, e a página de quem assiste não deve oferecer o app como saída
    return deOutros >= MAXIMO_DE_ESPECTADORES ? `${eu} já tem o máximo de ${MAXIMO_DE_ESPECTADORES} pessoas assistindo. Tente quando alguém sair.` : null;
  }

  /**
   * Só responde por uma live que foi DESTA página. A mesma conta pode transmitir pelo app em outro aparelho, no ar ou não: o pedido daquela live
   * pode chegar aqui, e uma recusa derrubaria quem a assiste. Na dúvida, silêncio.
   */
  private minha(msg: Record<string, unknown>): boolean {
    return typeof msg.sala === "string" && this.minhas.has(msg.sala);
  }

  private oferta(de: string, msg: Record<string, unknown>, cx: string, sala: SalaWeb): void {
    const { sessao: sid, sdp } = msg;
    if (typeof sid !== "string" || !SESSAO_VALIDA.test(sid) || !cx || typeof sdp !== "string" || !this.minha(msg)) return;
    const live = this.live;
    const motivo = live ? this.recusa(de, msg, live) : `${this.meuNome()} já parou de transmitir.`;
    if (motivo !== null) { sala.enviar(de, { tipo: "web_recusado", sessao: sid, motivo }, cx); return; }
    if (!live) return;
    // uma sessão por conta; a nova vale. Mesma conexão: é a própria página reconectando. Outra: a velha é avisada com recusa, que não a faz insistir
    const velha = this.sessoes.get(de);
    if (velha) {
      const outraPagina = velha.cx !== cx;
      if (outraPagina) this.avisarFim(velha, "web_recusado", { motivo: FRASE_OUTRO_NAVEGADOR });
      this.soltar(velha, null, outraPagina ? ESPERA_DA_RECUSA_MS : 0);
    }
    const s: Sessao = { numero: ++this.numeros, conta: de, sid, cx, sala, par: null, respondida: false, ligado: false, meus: [], dele: [], prazo: () => {}, ausente: null };
    this.sessoes.set(de, s); // já conta na lotação e guarda os candidatos, que chegam colados na oferta
    s.prazo = this.deps.agendar(() => { if (this.soltar(s, "web_parar")) this.publicar(); }, PRAZO_PARA_LIGAR_MS);
    void this.negociar(s, sdp, live);
    this.publicar();
  }

  private vale(s: Sessao): boolean { return this.sessoes.get(s.conta) === s; }

  private async negociar(s: Sessao, oferta: string, live: Live): Promise<void> {
    try {
      const par = await this.deps.abrirPar({
        aoCandidato: (c) => this.candidatoMeu(s, c),
        aoConectar: () => this.ligou(s),
        aoFalhar: () => { if (this.soltar(s, "web_parar")) this.publicar(); },
      });
      if (!this.vale(s)) return par.fechar();
      s.par = par;
      const fonte = this.fonte(live);
      const sdp = await par.responder(oferta, fonte);
      if (!this.vale(s)) return;
      s.sala.enviar(s.conta, { tipo: "web_resposta", sessao: s.sid, versao: PROTO_WEB, sdp }, s.cx);
      s.respondida = true;
      for (const c of s.meus.splice(0)) this.candidatoMeu(s, c);
      for (const c of s.dele.splice(0)) par.candidato(c).catch(() => {});
      if (fonte.video !== live.captura.video) await par.trocar(this.fonte(live)); // trocaram de fonte durante a negociação
    } catch {
      // nada de log do erro: a mensagem do navegador pode trazer trecho do SDP (e IP)
      if (!this.soltar(s, null)) return;
      s.sala.enviar(s.conta, { tipo: "web_recusado", sessao: s.sid, motivo: `${this.meuNome()} não conseguiu preparar a conexão com o navegador. Tente de novo; se continuar, use o app.` }, s.cx);
      this.publicar();
    }
  }

  private candidatoMeu(s: Sessao, c: CandidatoIce): void {
    if (!this.vale(s)) return;
    if (!s.respondida) { s.meus.push(c); return; } // quem assiste espera a resposta antes dos candidatos
    s.sala.enviar(s.conta, { tipo: "web_candidato", sessao: s.sid, candidato: c.candidato, sdpMid: c.sdpMid, linha: c.linha }, s.cx);
  }

  private candidato(de: string, msg: Record<string, unknown>, cx: string): void {
    const s = this.sessoes.get(de);
    const c = lerCandidato(msg);
    if (!s || msg.sessao !== s.sid || (cx && cx !== s.cx) || !c) return;
    if (!s.respondida) s.dele.push(c);
    else s.par!.candidato(c).catch(() => {}); // um candidato ruim não derruba os outros
  }

  private ligou(s: Sessao): void {
    if (!this.vale(s)) return;
    s.prazo();
    s.ligado = true;
    this.publicar();
  }

  private parou(de: string, msg: Record<string, unknown>, cx: string): void {
    const s = this.sessoes.get(de);
    // com o vídeo ligado, a sala de quem assiste pode ter reconectado (cx novo): o pedido da mesma conta e sessão vale
    if (s && msg.sessao === s.sid && (s.ligado || !cx || cx === s.cx) && this.soltar(s, null)) this.publicar();
  }

  /** App do Windows ou Android que ainda pede a live pelo jeito antigo: ganha uma frase em vez de silêncio. */
  private appAntigo(de: string, msg: Record<string, unknown>, cx: string, sala: SalaWeb): void {
    const sid = msg.sessao;
    if (typeof sid !== "string" || !sid || sid.length > 64 || !this.minha(msg)) return;
    const motivo = this.live ? `${this.meuNome()} está transmitindo pelo navegador. Para assistir, entre em streemu.com.br/app.` : `${this.meuNome()} já parou de transmitir.`;
    sala.enviar(de, { tipo: "recusado", sessao: sid, motivo }, cx || undefined);
  }

  /** O fim vai à conexão do pedido e, com o vídeo ligado, também à conta: a sala dela pode ter caído e voltado com outro `cx`. */
  private avisarFim(s: Sessao, tipo: "web_parar" | "web_recusado", mais: MaisDoFim = {}): void {
    const corpo = { tipo, sessao: s.sid, ...mais };
    s.sala.enviar(s.conta, corpo, s.cx);
    if (s.ligado) s.sala.enviar(s.conta, corpo);
  }

  /** Fecha a sessão e solta a vaga; falso se ela já não valia. Quem chama publica depois. */
  private soltar(s: Sessao, aviso: "web_parar" | null, demora = 0, mais: MaisDoFim = {}): boolean {
    if (!this.vale(s)) return false;
    this.sessoes.delete(s.conta);
    s.prazo();
    s.ausente?.();
    if (aviso) this.avisarFim(s, aviso, mais);
    const par = s.par;
    if (par && demora) this.deps.agendar(() => par.fechar(), demora);
    else par?.fechar();
    return true;
  }
}

export function criarAnfitriao(deps: DependenciasDeTransmitir): Anfitriao {
  return new AnfitriaoWeb(deps);
}

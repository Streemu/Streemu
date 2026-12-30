// As lives que este navegador está vendo (spec 045): até 4 ao mesmo tempo, cada uma com o seu `Assistir`, sobre as salas que a casca já mantém. Sem DOM: a tela desenha o que `pecas()` diz.

import { FOLGA_SEM_LIVE_MS, assistirWeb, type Assistir, type EstadoDeAssistir, type EventosDoPar, type LiveAlvo, type ParDeMidia } from "./assistir-web";
import type { RetratoDaSala, SalaWeb } from "./sala-web";

export const MAXIMO_DE_LIVES = 4;
/** Espera antes de cada nova tentativa; acabada a lista, a grade desiste e oferece "Tentar de novo" (~1 min e meio no total). */
export const ESPERAS_DE_RECONEXAO_MS: readonly number[] = [1_000, 2_000, 4_000, 8_000, 15_000, 30_000, 30_000];
const PASSO_DO_VIGIA_MS = 2_000;
/** Com a conexão de pé, tanto tempo sem chegar um byte de vídeo é imagem congelada: o app manda quadros o tempo todo, até com a tela parada. */
export const CONGELADO_MS = 8_000;
/** Ligado há este tempo, a próxima queda recomeça a contar do zero. */
const ESTAVEL_MS = 20_000;
/** Quem parou de transmitir e volta dentro deste prazo é aberto de novo sozinho. */
const ESPERA_VOLTAR_MS = 60_000;
/** Reconectando sem a minha sala: depois disto a peça desiste (com "Tentar de novo"). */
export const PRAZO_SEM_SALA_MS = 120_000;
/** A minha sala está ligada e a pessoa não está em nenhuma (fechou o app, perdeu a internet): depois disto a peça desiste. */
export const PRAZO_AUSENTE_MS = 60_000;

export interface AlvoDaGrade extends LiveAlvo { readonly jogo: string }

export type FaseDaPeca = "pedindo" | "conectando" | "assistindo" | "reconectando" | "encerrada";

export interface PecaDaGrade {
  readonly conta: string;
  readonly apelido: string;
  readonly jogo: string;
  readonly sala: string;
  readonly fase: FaseDaPeca;
  /** O que dizer por cima do vídeo ("" com o vídeo no ar). */
  readonly frase: string;
  readonly midia: MediaStream | null;
  readonly podeTentar: boolean;
}

/** O que a grade precisa das salas da conta (conta-e-salas.ts). */
export interface SalasDaGrade {
  /** A sala do grupo em que essa pessoa aparece ao vivo (ou, sem isso, qualquer uma em que ela está). */
  salaDe(conta: string): Pick<SalaWeb, "enviar" | "avisarQueAssiste"> | null;
  /** O id da live pública dessa pessoa agora; `null` se ela está na sala sem live; `undefined` se nenhuma sala ligada a vê. */
  liveDe(conta: string): string | null | undefined;
  /** Alguma sala minha está ligada: sem a pessoa nela, é ela que saiu, não a minha conexão. */
  temSalaLigada(): boolean;
  /** Quem está ao vivo por essa conta é um navegador (o app diz a versão dele). */
  peloNavegador(conta: string): boolean;
}

export interface DependenciasDaGrade {
  readonly salas: SalasDaGrade;
  readonly abrirPar: (eventos: EventosDoPar) => Promise<ParDeMidia>;
  readonly agendar: (acao: () => void, ms: number) => () => void;
  readonly novaSessao: () => string;
}

export type RespostaDeAssistir = "ok" | "ja" | "cheio" | "sem_sala";

export interface Grade {
  pecas(): readonly PecaDaGrade[];
  quantas(): number;
  aoMudar(ouvinte: () => void): () => void;
  assistir(alvo: AlvoDaGrade): RespostaDeAssistir;
  parar(conta: string): void;
  pararTodas(): void;
  /** A rede voltou (ou o aparelho acordou): quem está esperando para reconectar tenta agora. */
  agora(): void;
  /** O botão "Tentar de novo" de uma peça que desistiu. */
  tentar(conta: string): void;
  // o que chega das salas
  receberDe(de: string, msg: Record<string, unknown>, cx: string): void;
  naoEntregue(para: string, cx?: string): void;
  liveEncerrada(conta: string): void;
  membros(retrato: RetratoDaSala): void;
  /** Essas contas já não estão em nenhum grupo meu: para as lives delas, sem insistir. */
  perdeuOGrupo(contas: ReadonlySet<string>): void;
}

interface Peca {
  alvo: AlvoDaGrade;
  fase: FaseDaPeca;
  frase: string;
  midia: MediaStream | null;
  assistir: Assistir | null;
  podeTentar: boolean;
  /** Saiu do ar há pouco: se voltar, abre sozinho. */
  voltando: boolean;
  /** Quem transmite é um navegador: fica guardado ao ligar, porque a pessoa pode sumir da sala com o vídeo no ar. */
  doNavegador: boolean;
  /** Quantas tentativas seguidas já falharam. */
  tentativas: number;
  cancelar: () => void;
  /** A folga de quem aparece sem live (o mesmo prazo do `Espectador.membros`), com a espera de reconectar em curso. */
  cancelarFolga: (() => void) | null;
  /** Há quanto tempo reconectando sem sala: a minha caída ou a pessoa fora dela. */
  semSalaMs: number;
  ausenteMs: number;
  par: ParDeMidia | null;
  bytes: number;
  /** Quanto tempo sem byte novo, e há quanto tempo está ligada (em passos do vigia). */
  parado: number;
  ligado: number;
}

const fraseDaFase = (tipo: "pedindo" | "conectando"): string => (tipo === "pedindo" ? "Pedindo para assistir…" : "Conectando…");

export function criarGrade(deps: DependenciasDaGrade): Grade {
  const pecas = new Map<string, Peca>();
  const ouvintes = new Set<() => void>();
  const avisar = (): void => {
    for (const o of [...ouvintes]) {
      try { o(); } catch (e) { console.warn("[grade] um ouvinte falhou", e); }
    }
  };

  const esquecer = (p: Peca): void => { p.cancelar(); p.cancelar = () => {}; p.cancelarFolga?.(); p.cancelarFolga = null; p.par = null; };

  function encerrar(p: Peca, frase: string, podeTentar: boolean): void {
    p.fase = "encerrada"; p.frase = frase; p.midia = null; p.podeTentar = podeTentar;
  }

  /** A pessoa saiu do ar: fica a frase e, por um tempo, a espera de ela voltar. */
  function parou(p: Peca, frase: string): void {
    encerrar(p, frase, false);
    p.voltando = true;
    p.cancelar = deps.agendar(() => { p.voltando = false; }, ESPERA_VOLTAR_MS);
  }

  function falhou(p: Peca, motivo: string): void {
    const live = p.alvo.codigoConvite ? undefined : deps.salas.liveDe(p.alvo.conta);
    if (live === null) { emEspera(p); return esperarALive(p); } // sem gastar tentativa: ela pode só estar reconectando
    const espera = ESPERAS_DE_RECONEXAO_MS[p.tentativas];
    if (espera === undefined) return encerrar(p, motivo, true);
    p.tentativas += 1;
    emEspera(p);
    p.cancelar = deps.agendar(() => reconectar(p), espera);
  }

  function emEspera(p: Peca): void {
    p.fase = "reconectando"; p.frase = `Reconectando com ${p.alvo.apelido}…`; p.midia = null; p.podeTentar = false;
  }

  /** Entre o `ola` e o `estado` quem reconecta aparece sem live: só depois da folga vale dizer que parou. */
  function esperarALive(p: Peca): void {
    p.cancelarFolga ??= deps.agendar(() => {
      p.cancelarFolga = null;
      if (pecas.get(p.alvo.conta) !== p || p.fase !== "reconectando" || p.assistir) return;
      if (deps.salas.liveDe(p.alvo.conta) !== null) return reconectar(p);
      p.cancelar();
      parou(p, `${p.alvo.apelido} parou de transmitir.`);
      avisar();
    }, FOLGA_SEM_LIVE_MS);
  }

  function reconectar(p: Peca): void {
    if (pecas.get(p.alvo.conta) !== p || p.fase !== "reconectando" || p.assistir) return; // já há uma tentativa no ar
    p.cancelar();
    // sem sala não há como pedir: espera sem gastar tentativa, mas não para sempre
    if (!deps.salas.salaDe(p.alvo.conta)) return semSala(p);
    p.semSalaMs = 0; p.ausenteMs = 0;
    const live = p.alvo.codigoConvite ? undefined : deps.salas.liveDe(p.alvo.conta);
    if (live === null) return esperarALive(p);
    if (typeof live === "string") p.alvo = { ...p.alvo, sala: live };
    ligar(p, true);
  }

  function semSala(p: Peca): void {
    const ausente = deps.salas.temSalaLigada();
    if (ausente) { p.ausenteMs += PASSO_DO_VIGIA_MS; p.semSalaMs = 0; }
    else { p.semSalaMs += PASSO_DO_VIGIA_MS; p.ausenteMs = 0; }
    if (p.ausenteMs <= PRAZO_AUSENTE_MS && p.semSalaMs <= PRAZO_SEM_SALA_MS) { p.cancelar = deps.agendar(() => reconectar(p), PASSO_DO_VIGIA_MS); return; }
    p.semSalaMs = 0; p.ausenteMs = 0;
    esquecer(p);
    encerrar(p, ausente ? `${p.alvo.apelido} saiu da sala.` : "Sem conexão com a sala há um tempo.", true);
    avisar();
  }

  function mudou(p: Peca, quem: () => Assistir | null, estado: EstadoDeAssistir): void {
    // a resposta de uma ligação velha (que já foi trocada ou fechada) não mexe na peça
    if (pecas.get(p.alvo.conta) !== p || p.assistir !== quem()) return;
    if (estado.tipo === "parado") return;
    if (estado.tipo === "assistindo") {
      p.fase = "assistindo"; p.frase = ""; p.midia = estado.midia; p.podeTentar = false; p.bytes = 0; p.parado = 0; p.ligado = 0;
      p.doNavegador = !p.alvo.codigoConvite && deps.salas.peloNavegador(p.alvo.conta); // a privada é sempre do app
      vigiar();
    } else if (estado.tipo === "encerrado") {
      p.assistir = null;
      esquecer(p);
      if (estado.fim === "falha") falhou(p, estado.motivo);
      else if (estado.fim === "parou") parou(p, estado.motivo);
      else encerrar(p, estado.motivo, estado.fim === "recusa");
    } else if (p.tentativas === 0) { p.fase = estado.tipo; p.frase = fraseDaFase(estado.tipo); }
    else if (estado.tipo === "conectando") p.fase = "conectando"; // reconectando: a frase continua a mesma
    avisar();
  }

  function ligar(p: Peca, denovo = false): void {
    esquecer(p);
    p.voltando = false;
    const sala = deps.salas.salaDe(p.alvo.conta);
    if (!sala) {
      encerrar(p, deps.salas.temSalaLigada() ? `${p.alvo.apelido} saiu da sala. Tente quando voltar.` : "Sem conexão com a sala. Espere reconectar e tente de novo.", true);
      avisar();
      return;
    }
    p.fase = denovo ? "reconectando" : "pedindo"; p.frase = denovo ? `Reconectando com ${p.alvo.apelido}…` : fraseDaFase("pedindo"); p.midia = null; p.podeTentar = false;
    // `assistirWeb` pode avisar antes de voltar (recusa prévia): quem chegou primeiro é esta ligação
    let esta: Assistir | null = null;
    let inicial: EstadoDeAssistir | null = null;
    esta = assistirWeb({
      alvo: p.alvo, sessao: deps.novaSessao(), sala, agendar: deps.agendar,
      noAr: () => deps.salas.liveDe(p.alvo.conta) === p.alvo.sala,
      abrirPar: async (eventos) => {
        const par = await deps.abrirPar(eventos);
        if (p.assistir === esta) p.par = par;
        return par;
      },
      aoMudar: (estado) => { if (esta === null) inicial = estado; else mudou(p, () => esta, estado); },
    });
    p.assistir = esta;
    if (inicial) mudou(p, () => esta, inicial);
    avisar();
  }

  function fechar(p: Peca): void {
    const antiga = p.assistir;
    p.assistir = null;
    p.voltando = false;
    esquecer(p);
    antiga?.parar();
  }

  // ------------------------------------------------------------------ o vigia da imagem congelada

  let vigiando = false;
  function vigiar(): void {
    if (vigiando) return;
    vigiando = true;
    deps.agendar(() => {
      vigiando = false;
      const ligadas = [...pecas.values()].filter((p) => p.fase === "assistindo");
      if (ligadas.length === 0) return;
      for (const p of ligadas) void conferir(p);
      vigiar();
    }, PASSO_DO_VIGIA_MS);
  }

  async function conferir(p: Peca): Promise<void> {
    const par = p.par;
    // par sem `medir` não é vigiado; `null` (nenhum vídeo chegou ainda) conta como nenhum byte novo, senão a tela preta ficaria para sempre
    const bytes = par?.medir ? await par.medir().catch(() => null) : undefined;
    if (pecas.get(p.alvo.conta) !== p || p.par !== par || p.fase !== "assistindo") return;
    p.ligado += PASSO_DO_VIGIA_MS;
    if (p.ligado >= ESTAVEL_MS) p.tentativas = 0;
    // O navegador de quem transmite pode passar minutos sem quadro novo (a janela mostrada foi minimizada) com a ligação viva: derrubar aí tiraria quem
    // assiste por nada. A ligação que cai de verdade é vista pelo ICE (`aoFalhar`). A live do app manda sem parar, e o vigia dela fica como está.
    if (bytes === undefined) return;
    if (p.doNavegador) {
      // quem ENTRA com a fonte já parada pode não receber quadro nenhum: a tela preta diz o motivo provável, sem derrubar
      const frase = !bytes && p.ligado >= CONGELADO_MS ? `Sem imagem de ${p.alvo.apelido} por enquanto: a janela mostrada pode estar minimizada.` : "";
      if (p.frase !== frase) { p.frase = frase; avisar(); }
      return;
    }
    const chegou = bytes !== null && bytes > p.bytes;
    p.parado = chegou ? 0 : p.parado + PASSO_DO_VIGIA_MS;
    if (bytes !== null) p.bytes = bytes;
    if (p.parado < CONGELADO_MS) return;
    fechar(p); // manda o `web_parar`: quem transmite solta a ligação parada antes da nova oferta
    falhou(p, `A imagem de ${p.alvo.apelido} parou de chegar.`);
    avisar();
  }

  function parar(conta: string): void {
    const p = pecas.get(conta);
    if (!p) return;
    pecas.delete(conta);
    fechar(p);
    avisar();
  }

  const cada = (fazer: (a: Assistir) => void): void => { for (const p of [...pecas.values()]) if (p.assistir) fazer(p.assistir); };

  return {
    pecas: () => [...pecas.values()].map((p) => ({
      conta: p.alvo.conta, apelido: p.alvo.apelido, jogo: p.alvo.jogo, sala: p.alvo.sala, fase: p.fase, frase: p.frase, midia: p.midia, podeTentar: p.podeTentar,
    })),
    quantas: () => pecas.size,
    aoMudar(ouvinte) { ouvintes.add(ouvinte); return () => { ouvintes.delete(ouvinte); }; },
    assistir(alvo) {
      const ja = pecas.get(alvo.conta);
      // a mesma live já aberta ou abrindo: não pede de novo (contaria dobrado no app)
      if (ja && ja.alvo.sala === alvo.sala && ja.fase !== "encerrada") return "ja";
      if (!ja && pecas.size >= MAXIMO_DE_LIVES) return "cheio";
      if (!deps.salas.salaDe(alvo.conta)) return "sem_sala";
      if (ja) fechar(ja);
      const p: Peca = {
        alvo, fase: "pedindo", frase: "", midia: null, assistir: null, podeTentar: false, voltando: false, doNavegador: false,
        tentativas: 0, cancelar: () => {}, cancelarFolga: null, semSalaMs: 0, ausenteMs: 0, par: null, bytes: 0, parado: 0, ligado: 0,
      };
      pecas.set(alvo.conta, p);
      ligar(p);
      return "ok";
    },
    parar,
    pararTodas() { for (const conta of [...pecas.keys()]) parar(conta); },
    tentar(conta) {
      const p = pecas.get(conta);
      if (!p || p.fase !== "encerrada") return;
      fechar(p);
      p.tentativas = 0;
      const live = p.alvo.codigoConvite ? undefined : deps.salas.liveDe(conta);
      if (typeof live === "string") p.alvo = { ...p.alvo, sala: live };
      ligar(p);
    },
    agora() { for (const p of [...pecas.values()]) if (p.fase === "reconectando") reconectar(p); },
    receberDe: (de, msg, cx) => cada((a) => a.receberDe(de, msg, cx)),
    naoEntregue: (para, cx) => cada((a) => a.naoEntregue(para, cx)),
    liveEncerrada: (conta) => cada((a) => a.liveEncerrada(conta)),
    perdeuOGrupo(contas) {
      let mudei = false;
      for (const p of pecas.values()) {
        if (!contas.has(p.alvo.conta)) continue;
        fechar(p);
        encerrar(p, `Você não está mais em nenhum grupo com ${p.alvo.apelido}.`, false);
        mudei = true;
      }
      if (mudei) avisar();
    },
    membros(retrato) {
      cada((a) => a.membros(retrato));
      for (const p of [...pecas.values()]) {
        const live = retrato.membros.find((m) => m.id === p.alvo.conta)?.ao_vivo;
        if (!live || p.alvo.codigoConvite) continue;
        if (live.sala === p.alvo.sala) {
          // a mesma live voltou: acaba a folga; a que foi dada como parada há pouco é aberta de novo (a recusa do app tira o `voltando`, então não entra em laço)
          if (p.fase === "reconectando" && p.cancelarFolga) { p.cancelarFolga(); p.cancelarFolga = null; reconectar(p); continue; }
          if (p.fase !== "encerrada" || !p.voltando) continue;
        } else if (p.fase === "encerrada" && !p.voltando) continue; // encerrou e começou de novo: segue a live nova, se a pessoa ainda espera
        fechar(p);
        p.alvo = { ...p.alvo, sala: live.sala, jogo: live.jogo || p.alvo.jogo };
        p.tentativas = 0;
        ligar(p);
      }
    },
  };
}

/** Quanto a live do link "Abrir no navegador" é procurada antes de a página dizer que não achou (as salas ainda podem estar conectando). */
export const PRAZO_DO_LINK_MS = 20_000;
export const FRASE_LINK_SEM_LIVE = "Essa transmissão já acabou ou não é de nenhum dos seus grupos.";

export interface OpcoesDoLink {
  /** As salas da conta: as linhas de gente e o aviso de que mudaram. */
  readonly salas: { membros(): readonly { id: string; apelido: string; proto?: number; ao_vivo?: { sala: string; jogo: string } | null }[]; aoMudar(ouvinte: () => void): () => void };
  readonly grade: Pick<Grade, "assistir">;
  /** O id da live do link. */
  readonly live: string;
  /** A conta de quem transmite, quando o link é o da live (spec 059): vale a live que ela tiver agora, porque recomeçar muda o id e o link segue valendo. */
  readonly dono?: string;
  readonly eu: string;
  readonly agendar: (acao: () => void, ms: number) => () => void;
  readonly naoAchou: () => void;
  readonly prazoMs?: number;
  /** Esta aba tem a vez das salas? Sem ela não há o que procurar, e o prazo só começa a contar quando ela chegar. */
  readonly temAVez?: () => boolean;
}

/** Espera a live do link aparecer em alguma sala e a abre. Devolve como desistir da espera. */
export function abrirLiveDoLink({ salas, grade, live, dono, eu, agendar, naoAchou, prazoMs = PRAZO_DO_LINK_MS, temAVez = () => true }: OpcoesDoLink): () => void {
  let acabou = false;
  let soltar = (): void => {};
  let cancelar: (() => void) | null = null;
  const parar = (): void => { acabou = true; soltar(); cancelar?.(); };
  const procurar = (): void => {
    if (acabou) return;
    if (cancelar === null && temAVez()) cancelar = agendar(() => { parar(); naoAchou(); }, prazoMs);
    const m = salas.membros().find((x) => x.id !== eu && (dono === undefined ? x.ao_vivo?.sala === live : x.id === dono));
    if (!m?.ao_vivo) return;
    parar();
    grade.assistir({ conta: m.id, apelido: m.apelido, sala: m.ao_vivo.sala, proto: m.proto, jogo: m.ao_vivo.jogo });
  };
  soltar = salas.aoMudar(procurar);
  procurar();
  return parar;
}

// A conexão WebRTC de verdade de quem assiste (plano 045, B5) e de quem transmite (P3). É o único arquivo que usa o `RTCPeerConnection`.

import type { EventosDoPar, ParDeMidia } from "./assistir-web";
import type { Qualidade } from "./captura-web";
import { SemH264, ofertaSemH264 } from "./player-modelo";
import { chamarWeb, type Buscar } from "./sessao-web";
import type { EventosDoAnfitriao, FonteDeMidia, ParDoAnfitriao } from "./transmitir-web";

/** "disconnected" costuma voltar sozinho (troca de Wi-Fi); depois disto, sem voltar, a ligação é refeita. */
const FOLGA_DESCONECTADO_MS = 5_000;

// os mesmos servidores STUN que o app usa (Net/Tunnel.cs)
const STUN: RTCIceServer = { urls: ["stun:stun.cloudflare.com:3478", "stun:stun.l.google.com:19302"] };

export interface ServidoresIce { readonly lista: RTCIceServer[]; readonly aviso?: string | undefined }

/** STUN sempre; o TURN vem do relay com senha curta. Sem ele (cota, pausa), segue só com STUN e guarda o motivo. Ex.: `await servidoresIce(fetch)`. */
export async function servidoresIce(buscar: Buscar): Promise<ServidoresIce> {
  try {
    const t = (await chamarWeb(buscar, "GET", "/web/api/turn")) as { username: string; credential: string; urls: string[] };
    return { lista: [STUN, { urls: t.urls, username: t.username, credential: t.credential }] };
  } catch (e) {
    return { lista: [STUN], aviso: e instanceof Error ? e.message : undefined };
  }
}

/** A primeira conexão de um navegador prende a página por 1 a 3 s montando o WebRTC (medido em 2026-12-24): paga-se depois de carregar, e não no clique em Assistir. */
export function aquecerWebRtc(): void {
  try { new RTCPeerConnection().close(); } catch { /* sem WebRTC: a frase sai no clique */ }
}

function ligarEventos(pc: RTCPeerConnection, eventos: EventosDoPar): void {
  const midia = new MediaStream();
  pc.ontrack = (e) => midia.addTrack(e.track);
  pc.onicecandidate = ({ candidate: c }) => {
    if (c?.candidate) eventos.aoCandidato({ candidato: c.candidate, sdpMid: c.sdpMid, linha: c.sdpMLineIndex ?? 0 });
  };
  let desistir = 0;
  pc.onconnectionstatechange = () => {
    clearTimeout(desistir);
    if (pc.connectionState === "connected") eventos.aoConectar(midia);
    else if (pc.connectionState === "failed") eventos.aoFalhar();
    else if (pc.connectionState === "disconnected") desistir = setTimeout(() => eventos.aoFalhar(), FOLGA_DESCONECTADO_MS) as unknown as number;
  };
}

/** Só recebe: um vídeo e um áudio. Ex.: `criarParWeb(await servidoresIce(fetch), eventos)`. */
export function criarParWeb(servidores: ServidoresIce, eventos: EventosDoPar): ParDeMidia {
  const pc = new RTCPeerConnection({ iceServers: servidores.lista });
  pc.addTransceiver("video", { direction: "recvonly" });
  pc.addTransceiver("audio", { direction: "recvonly" });
  ligarEventos(pc, eventos);
  return {
    avisoDaRede: servidores.aviso,
    async ofertar() {
      await pc.setLocalDescription();
      const sdp = pc.localDescription?.sdp ?? "";
      if (ofertaSemH264(sdp)) throw new SemH264();
      return sdp;
    },
    aceitar: (sdp) => pc.setRemoteDescription({ type: "answer", sdp }),
    candidato: (c) => pc.addIceCandidate({ candidate: c.candidato, sdpMid: c.sdpMid, sdpMLineIndex: c.linha }),
    async medir() {
      for (const s of (await pc.getStats()).values()) if (s.type === "inbound-rtp" && s.kind === "video") return Number(s.bytesReceived);
      return null;
    },
    fechar: () => { pc.onconnectionstatechange = null; pc.close(); },
  };
}

/** O teto do vídeo para cada espectador, em kbps. */
export function tetoDeVideo({ altura, fps }: Qualidade): number {
  if (altura >= 1080) return fps >= 60 ? 8_000 : 5_000;
  return fps >= 60 ? 4_000 : 2_500;
}
const SOM_BPS = 128_000;

export type PreferenciaDeImagem = "maintain-resolution" | "maintain-framerate";
const LER_ENVIO_MS = 2_000;

/**
 * O que o Chrome sacrifica quando a banda aperta. Só com "maintain-framerate", uma rajada curta de perda encolhia a imagem e ela levava de 20 a 50 s para
 * voltar, mesmo com a banda já de volta (live real e bancada, 2026-12-30). Só com "maintain-resolution", uma subida de 1 Mbps caía para 15 quadros por
 * segundo. Por isso: segura o tamanho, e só passa a segurar os quadros quando o alvo do codificador fica baixo por 3 leituras (~6 s).
 * Se quem limita é o processador, a banda não diz nada (o alvo segue alto): também passa a segurar os quadros, e fica assim até o fim da ligação,
 * porque voltar ao tamanho cheio traria a sobrecarga de novo.
 */
export class RitmoDaImagem {
  modo: PreferenciaDeImagem = "maintain-resolution";
  private seguidas = 0;
  private pcFraco = false;

  /** Uma leitura do codificador: o alvo e se o limite é o processador. Devolve verdadeiro se o modo mudou. Ex.: `ritmo.ler(900, 8_000, false)`. */
  ler(alvoKbps: number, tetoKbps: number, limiteNoProcessador = false): boolean {
    if (this.pcFraco || !(alvoKbps > 0)) return false; // sem quadro ainda: não diz nada da banda
    const segurandoTamanho = this.modo === "maintain-resolution";
    const contra = segurandoTamanho ? limiteNoProcessador || alvoKbps < tetoKbps * 0.375 : alvoKbps > tetoKbps * 0.45;
    this.seguidas = contra ? this.seguidas + 1 : 0;
    if (this.seguidas < (segurandoTamanho ? 3 : 2)) return false;
    this.seguidas = 0;
    this.pcFraco = segurandoTamanho && limiteNoProcessador;
    this.modo = segurandoTamanho ? "maintain-framerate" : "maintain-resolution";
    return true;
  }
}

/**
 * A oferta de quem assiste manda no jeito de o Chrome codificar. O Chrome manda no PRIMEIRO codec da oferta que conhece, qualquer que seja a
 * ordem da resposta (medido em 2026-12-30: só `setCodecPreferences` saía VP8): o H264 com `packetization-mode=1` vai para a frente. Com
 * um espectador que não devolve `transport-cc`, ele fica preso no início baixo dele: o `x-google-start-bitrate` começa na metade do teto.
 * No Opus, o padrão é voz em mono; o som de um jogo pede estéreo.
 */
export function ajustarOferta(sdp: string, inicioKbps: number): string {
  const linhas = sdp.split(/\r?\n/);
  const extras = new Map<string, string>();
  for (const linha of linhas) {
    const m = /^a=rtpmap:(\d+) (H264|opus)\//i.exec(linha);
    if (m) extras.set(m[1]!, m[2]!.toLowerCase() === "opus" ? `stereo=1;sprop-stereo=1;maxaveragebitrate=${SOM_BPS}` : `x-google-start-bitrate=${inicioKbps}`);
  }
  const comParametros = new Set(linhas.flatMap((l) => /^a=fmtp:(\d+) /.exec(l)?.[1] ?? []));
  const h264 = new Set(linhas.flatMap((l) => /^a=fmtp:(\d+) .*packetization-mode=1/.exec(l)?.[1] ?? []).filter((n) => extras.get(n)?.startsWith("x-google")));
  return linhas.flatMap((linha) => {
    if (linha.startsWith("m=video ")) {
      const campos = linha.split(" "), tipos = campos.slice(3);
      return [[...campos.slice(0, 3), ...tipos.filter((n) => h264.has(n)), ...tipos.filter((n) => !h264.has(n))].join(" ")];
    }
    const fmtp = /^a=fmtp:(\d+) (.*)$/.exec(linha);
    if (fmtp) {
      const extra = extras.get(fmtp[1]!);
      return extra ? [`${linha};${extra}`] : [linha];
    }
    const mapa = /^a=rtpmap:(\d+) /.exec(linha);
    const extra = mapa ? extras.get(mapa[1]!) : undefined;
    return extra && !comParametros.has(mapa![1]!) ? [linha, `a=fmtp:${mapa![1]} ${extra}`] : [linha];
  }).join("\r\n");
}

/** H264 com `packetization-mode=1` primeiro: é o que todo espectador decodifica e o que mais PCs codificam na placa de vídeo. */
function preferirH264(transceptor: RTCRtpTransceiver): void {
  const codecs = RTCRtpReceiver.getCapabilities?.("video")?.codecs ?? [];
  const peso = (c: { mimeType: string; sdpFmtpLine?: string | undefined }): number => (c.mimeType.toLowerCase() !== "video/h264" ? 2 : c.sdpFmtpLine?.includes("packetization-mode=1") ? 0 : 1);
  try { transceptor.setCodecPreferences?.([...codecs].sort((a, b) => peso(a) - peso(b))); }
  catch { /* sem a preferência, vale a ordem da oferta */ }
}

type Ajuste = (p: RTCRtpSendParameters & { degradationPreference?: string }, e: RTCRtpEncodingParameters) => void;
const filas = new WeakMap<RTCRtpSender, Promise<void>>();

/** Um ajuste por vez em cada remetente: com dois ao mesmo tempo o navegador pode recusar um, e o limite novo ou o modo se perderia. */
function regular(remetente: RTCRtpSender, ajustar: Ajuste): Promise<void> {
  const vez = (filas.get(remetente) ?? Promise.resolve()).then(() => regularAgora(remetente, ajustar));
  filas.set(remetente, vez.catch(() => {}));
  return vez;
}

async function regularAgora(remetente: RTCRtpSender, ajustar: Ajuste): Promise<void> {
  const parametros = remetente.getParameters();
  const codificacao = parametros.encodings?.[0];
  if (!codificacao) return;
  ajustar(parametros, codificacao);
  await remetente.setParameters(parametros).catch(() => {}); // navegador que não aceita um dos limites segue com os dele
}

/** Só manda, para UM espectador: o navegador dele oferta e este responde. Ex.: `criarParAnfitriaoWeb(await servidoresIce(fetch), eventos)`. */
export function criarParAnfitriaoWeb(servidores: ServidoresIce, eventos: EventosDoAnfitriao): ParDoAnfitriao {
  const pc = new RTCPeerConnection({ iceServers: servidores.lista });
  ligarEventos(pc, { aoCandidato: (c) => eventos.aoCandidato(c), aoConectar: () => eventos.aoConectar(), aoFalhar: () => eventos.aoFalhar() });
  let video: RTCRtpSender | null = null, audio: RTCRtpSender | null = null;
  // O vídeo só entra no remetente com a ligação fechada (ICE e DTLS). Antes disso o Chrome cria o codificador com 300 kbps de partida, joga fora os
  // primeiros quadros por "grandes demais" e encolhe a captura; numa aba ela passa a alternar entre dois tamanhos e a imagem não volta mais (medido em
  // 2026-12-30: 666x342 por 90 s para o app do Windows, que fecha o DTLS 230 ms depois do primeiro quadro).
  let guardado: MediaStreamTrack | null = null;
  const ritmo = new RitmoDaImagem();
  let teto = 0, leitura = 0;

  async function lerEnvio(): Promise<void> {
    if (!video) return;
    for (const s of (await video.getStats()).values()) {
      if (s.type !== "outbound-rtp") continue;
      const semAlvo = s.targetBitrate === undefined && Number(s.framesEncoded ?? 0) > 0; // navegador que não informa: não dá para saber da banda, fica como era antes
      if (!ritmo.ler(semAlvo ? teto : Number(s.targetBitrate ?? 0) / 1_000, teto, semAlvo || s.qualityLimitationReason === "cpu")) continue;
      await regular(video, (p) => { p.degradationPreference = ritmo.modo; });
    }
  }

  async function ligarVideo(): Promise<void> {
    if (!video || !guardado || pc.connectionState !== "connected") return;
    const faixa = guardado;
    guardado = null;
    await video.replaceTrack(faixa);
    if (!leitura && pc.connectionState === "connected") leitura = setInterval(() => { void lerEnvio().catch(() => {}); }, LER_ENVIO_MS) as unknown as number;
  }
  pc.addEventListener("connectionstatechange", () => { void ligarVideo().catch(() => {}); }); // a fonte pode ter acabado no meio: a troca ou o fim resolvem

  async function limites(fonte: FonteDeMidia): Promise<void> {
    const altura = fonte.video.getSettings().height ?? 0;
    teto = tetoDeVideo(fonte.qualidade);
    if (video) {
      await regular(video, (p, e) => {
        p.degradationPreference = ritmo.modo;
        e.maxBitrate = teto * 1_000;
        e.maxFramerate = fonte.qualidade.fps;
        e.scaleResolutionDownBy = Math.max(1, altura / fonte.qualidade.altura);
      });
    }
    if (audio) await regular(audio, (_p, e) => { e.maxBitrate = SOM_BPS; });
  }

  return {
    async responder(oferta, fonte) {
      await pc.setRemoteDescription({ type: "offer", sdp: ajustarOferta(oferta, tetoDeVideo(fonte.qualidade) / 2) });
      const fluxo = new MediaStream(); // o mesmo nos dois: é o que mantém som e imagem em sincronia
      const usados = new Set<string>();
      for (const t of pc.getTransceivers()) {
        const tipo = t.receiver.track.kind;
        // um vídeo e um som por espectador: cada linha a mais na oferta abriria outro codificador e furaria o teto de espectadores
        if (usados.has(tipo)) { t.direction = "inactive"; continue; }
        usados.add(tipo);
        // o remetente de áudio é preparado mesmo sem som: trocar para uma aba com som não pede renegociação
        t.direction = "sendonly";
        t.sender.setStreams?.(fluxo);
        if (tipo === "video") { video = t.sender; preferirH264(t); guardado = fonte.video; }
        else { audio = t.sender; await t.sender.replaceTrack(fonte.audio); }
      }
      await pc.setLocalDescription();
      await limites(fonte);
      await ligarVideo();
      return pc.localDescription?.sdp ?? "";
    },
    candidato: (c) => pc.addIceCandidate({ candidate: c.candidato, sdpMid: c.sdpMid, sdpMLineIndex: c.linha }),
    async trocar(fonte) {
      if (guardado) guardado = fonte.video; // ainda ligando: entra a nova quando fechar
      else await video?.replaceTrack(fonte.video);
      await audio?.replaceTrack(fonte.audio);
      await limites(fonte);
    },
    estatisticas: () => pc.getStats(),
    fechar: () => { clearInterval(leitura); pc.onconnectionstatechange = null; pc.close(); },
  };
}

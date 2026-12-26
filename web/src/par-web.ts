// A conexão WebRTC de verdade do espectador (plano 045, B5). É o único arquivo que usa o `RTCPeerConnection`.

import type { EventosDoPar, ParDeMidia } from "./assistir-web";
import { SemH264, ofertaSemH264 } from "./player-modelo";
import { chamarWeb, type Buscar } from "./sessao-web";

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

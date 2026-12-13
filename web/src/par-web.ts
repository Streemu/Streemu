// A conexão WebRTC de verdade do espectador (plano 045, B5). É o único arquivo que usa o `RTCPeerConnection`.

import type { EventosDoPar, ParDeMidia } from "./assistir-web";
import { chamarWeb, type Buscar } from "./sessao-web";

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

function ligarEventos(pc: RTCPeerConnection, eventos: EventosDoPar): void {
  const midia = new MediaStream();
  pc.ontrack = (e) => midia.addTrack(e.track);
  pc.onicecandidate = ({ candidate: c }) => {
    if (c?.candidate) eventos.aoCandidato({ candidato: c.candidate, sdpMid: c.sdpMid, linha: c.sdpMLineIndex ?? 0 });
  };
  // "disconnected" é passageiro (troca de Wi-Fi) e costuma voltar sozinho: só "failed" é o fim
  pc.onconnectionstatechange = () => {
    if (pc.connectionState === "connected") eventos.aoConectar(midia);
    else if (pc.connectionState === "failed") eventos.aoFalhar();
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
      return pc.localDescription?.sdp ?? "";
    },
    aceitar: (sdp) => pc.setRemoteDescription({ type: "answer", sdp }),
    candidato: (c) => pc.addIceCandidate({ candidate: c.candidato, sdpMid: c.sdpMid, sdpMLineIndex: c.linha }),
    fechar: () => pc.close(),
  };
}

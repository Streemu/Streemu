// As decisões do player do navegador que não precisam de DOM (testáveis em Node): autoplay barrado, navegador sem suporte e o atalho de teclado.

/** O pedaço do `<video>` que o autoplay usa. */
export interface VideoQueToca { muted: boolean; play(): Promise<void> }

/**
 * Toca respeitando o mudo que a pessoa escolheu. `barrado`: o navegador não deixou tocar com som sem um gesto, então toca mudo (a tela mostra "Ativar som").
 * `parado`: nem mudo tocou, e a tela mostra "Tocar". Ex.: `await tocar(video, false)`.
 */
export async function tocar(video: VideoQueToca, mudo: boolean): Promise<"tocando" | "barrado" | "parado"> {
  video.muted = mudo;
  try { await video.play(); return "tocando"; }
  catch {
    video.muted = true;
    try { await video.play(); return mudo ? "tocando" : "barrado"; }
    catch { return "parado"; }
  }
}

export const FRASE_SEM_WEBRTC = "Este navegador não toca lives. Atualize o Chrome, o Edge, o Firefox ou o Safari, ou assista pelo app do Streemu.";
export const FRASE_SEM_H264 = "Este navegador não tem o vídeo H.264 das lives. Use o Chrome, o Edge ou o Safari, ou assista pelo app do Streemu.";

/** O que a página olha do navegador antes de pedir uma live. */
export interface Capacidades { readonly RTCPeerConnection?: unknown }

/** A frase do que fazer, ou nulo se dá para pedir. Roda dentro do clique: nada de perguntar os codecs aqui. */
export function semSuporte(navegador: Capacidades): string | null {
  return typeof navegador.RTCPeerConnection === "function" ? null : FRASE_SEM_WEBRTC;
}

// Os codecs saem da própria oferta: `RTCRtpReceiver.getCapabilities` enumera os decodificadores na thread da página e travava o clique por 1 a 2 s (medido em 2026-12-24).
export class SemH264 extends Error {
  constructor() { super(FRASE_SEM_H264); }
}

/** Na recusa por vagas do navegador (o app só a distingue pela frase, MainForm.Navegador.cs), quem está num computador pode assistir pelo app. */
export function ofereceBaixarOApp(frase: string, agente: string, toques: number): boolean {
  const celular = /Android|iPhone|iPad|iPod|Mobi/i.test(agente) || (/Macintosh/.test(agente) && toques > 1); // o iPad se anuncia como Mac
  return !celular && /máximo de \d+ pessoas assistindo pelo navegador/.test(frase);
}

/** A oferta pede vídeo e não lista H.264: este navegador não toca as lives. */
export const ofertaSemH264 = (sdp: string): boolean => /^m=video /m.test(sdp) && !/^a=rtpmap:\d+ H264\//im.test(sdp);

export type Atalho = "telaCheia" | "mudo" | "sair";

/** F, M e Esc, só sem Ctrl, Alt ou Cmd (esses são do navegador). */
export function atalhoDe(e: { readonly key: string; readonly ctrlKey: boolean; readonly altKey: boolean; readonly metaKey: boolean }): Atalho | null {
  if (e.ctrlKey || e.altKey || e.metaKey) return null;
  if (e.key === "f" || e.key === "F") return "telaCheia";
  if (e.key === "m" || e.key === "M") return "mudo";
  return e.key === "Escape" ? "sair" : null;
}

/** O som de uma peça enquanto ela existe: a preferência vale na primeira abertura; depois, só o que a pessoa escolheu NESTA peça (o mudo do navegador barrando o autoplay não conta). */
export function somDaPeca(preferencia: () => { readonly volume: number; readonly mudo: boolean }) {
  let atual: { volume: number; mudo: boolean } | null = null;
  const ler = (): { volume: number; mudo: boolean } => (atual ??= { ...preferencia() });
  return {
    atual: (): { readonly volume: number; readonly mudo: boolean } => ler(),
    escolher(mudanca: { readonly mudo: boolean; readonly volume?: number }): void {
      const som = ler();
      som.mudo = mudanca.mudo;
      if (mudanca.volume !== undefined) som.volume = mudanca.volume;
    },
  };
}

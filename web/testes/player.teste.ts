import assert from "node:assert/strict";
import test from "node:test";

import { atalhoDe, FRASE_SEM_WEBRTC, ofertaSemH264, semSuporte, tocar } from "../src/player-modelo";

/** Um `<video>` que só deixa tocar mudo (autoplay sem gesto) ou nem isso. */
const video = (deixa: "tudo" | "mudo" | "nada") => ({
  muted: false,
  async play(): Promise<void> { if (deixa === "nada" || (deixa === "mudo" && !this.muted)) throw new Error("NotAllowedError"); },
});

test("autoplay: com som quando dá; barrado toca mudo; parado quando nem mudo; quem já escolheu mudo não vê aviso", async () => {
  const livre = video("tudo"), barrado = video("mudo"), parado = video("nada"), mudo = video("mudo");
  assert.equal(await tocar(livre, false), "tocando");
  assert.equal(livre.muted, false);
  assert.equal(await tocar(barrado, false), "barrado");
  assert.equal(barrado.muted, true);
  assert.equal(await tocar(parado, false), "parado");
  assert.equal(await tocar(mudo, true), "tocando");
});

test("suporte: sem WebRTC há frase; o H.264 se confere na própria oferta", () => {
  assert.equal(semSuporte({}), FRASE_SEM_WEBRTC);
  assert.equal(semSuporte({ RTCPeerConnection: class {} }), null);
  const oferta = (codec: string) => `v=0\r\nm=video 9 UDP/TLS/RTP/SAVPF 96\r\na=rtpmap:96 ${codec}/90000\r\n`;
  assert.equal(ofertaSemH264(oferta("VP8")), true);
  assert.equal(ofertaSemH264(oferta("H264")), false);
  assert.equal(ofertaSemH264("v=0 prova"), false); // sem seção de vídeo não dá para saber: segue
});

test("atalhos: F, M e Esc, sem Ctrl, Alt ou Cmd", () => {
  const tecla = (key: string, extra: object = {}) => atalhoDe({ key, ctrlKey: false, altKey: false, metaKey: false, ...extra });
  assert.deepEqual([tecla("f"), tecla("M"), tecla("Escape"), tecla("x"), tecla("f", { ctrlKey: true })], ["telaCheia", "mudo", "sair", null, null]);
});

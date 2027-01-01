// A telemetria de quem transmite pelo navegador (spec 045, 5), sem DOM: o anfitrião de verdade, um `getStats` de mentira cheio do que NÃO pode sair, e o
// que de fato é pedido ao Worker do site.
import assert from "node:assert/strict";
import test from "node:test";

import { PROTO_WEB } from "../src/assistir-web";
import { armazemEmMemoria } from "../src/armazem-web";
import type { Captura } from "../src/captura-web";
import type { AnuncioDeLive, SalaWeb } from "../src/sala-web";
import { TELEMETRIA_DO_NAVEGADOR, descreverAparelho, ligarTelemetriaDoNavegador } from "../src/telemetria-web";
import { criarAnfitriao, type EventosDoAnfitriao } from "../src/transmitir-web";

const assentar = async (): Promise<void> => { for (let i = 0; i < 8; i++) await new Promise((r) => setTimeout(r, 0)); };
const IP = "203.0.113.77";
const UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.7339.80 Safari/537.36 Edg/140.0.3485.54";

function relatorio(bytes: number, hora: number, perdidos: number): RTCStatsReport {
  const itens = [
    { id: "o", type: "outbound-rtp", kind: "video", frameWidth: 1280, frameHeight: 720, framesPerSecond: 59, targetBitrate: 6_000_000, qualityLimitationReason: "bandwidth", encoderImplementation: "OpenH264", bytesSent: bytes, timestamp: hora },
    { id: "r", type: "remote-inbound-rtp", kind: "video", roundTripTime: 0.034, packetsLost: perdidos },
    { id: "t", type: "transport", selectedCandidatePairId: "p" },
    { id: "p", type: "candidate-pair", localCandidateId: "l", remoteCandidateId: "x", nominated: true, state: "succeeded" },
    { id: "l", type: "local-candidate", candidateType: "relay", address: IP, url: "turn:exemplo.invalido" },
    { id: "x", type: "remote-candidate", candidateType: "host", address: IP },
  ];
  return new Map(itens.map((i) => [i.id, i])) as unknown as RTCStatsReport;
}

interface Pedido { readonly url: string; readonly inicio: RequestInit; readonly corpo: Record<string, unknown> }

function montar(opcoes: { ligada?: boolean; falha?: "rejeita" | "lanca"; semEstatisticas?: boolean } = {}) {
  const pedidos: Pedido[] = [], anuncios: (AnuncioDeLive | null)[] = [];
  const agendados: { acao: () => void; ms: number; vivo: boolean }[] = [];
  const armazem = armazemEmMemoria();
  let agora = 1_000_000, leituras = 0;
  let eventos: EventosDoAnfitriao | null = null;
  const sala: SalaWeb = { enviar: () => true, enviarUso: () => true, avisarQueAssiste: () => true, anunciar: () => {}, parar: () => {} };
  const captura: Captura = {
    mostra: "uma janela", video: { id: "v" } as unknown as MediaStreamTrack, audio: null, previa: { id: "p" } as unknown as MediaStream,
    aoAcabar() {}, parar() {},
  };
  const agendar = (acao: () => void, ms: number) => { const item = { acao, ms, vivo: true }; agendados.push(item); return () => { item.vivo = false; }; };
  const anfitriao = criarAnfitriao({
    salas: {
      situacao: { tipo: "logada", conta: "c-eu", nome: "Ana", grupos: [] },
      situacaoDaSala: () => ({ situacao: "ligada", frase: "" }),
      temSalaLigada: () => true,
      liveDe: () => null,
      anunciar: (a) => { anuncios.push(a); },
      membros: () => [{ id: "c-bia", apelido: "Bia Sobrenome", versao: "web", ao_vivo: null }],
    },
    capturar: async () => captura,
    abrirPar: async (e) => {
      eventos = e;
      return {
        async responder() { return "resposta"; }, async candidato() {}, async trocar() {}, fechar() {},
        async estatisticas() {
          if (opcoes.semEstatisticas) throw new Error("fechada " + IP);
          leituras += 1;
          return relatorio(leituras * 7_500_000, leituras * 10_000, leituras * 3);
        },
      };
    },
    novaSala: () => "AbCdEfGhJk",
    agora: () => agora,
    agendar: () => () => {},
  });
  ligarTelemetriaDoNavegador({
    anfitriao, armazem, agora: () => agora, agendar, aparelho: { userAgent: UA },
    ...(opcoes.ligada === undefined ? {} : { ligada: opcoes.ligada }),
    buscar: (url, inicio) => {
      pedidos.push({ url, inicio, corpo: JSON.parse(String(inicio.body)) as Record<string, unknown> });
      if (opcoes.falha === "lanca") throw new Error("sem rede");
      return opcoes.falha === "rejeita" ? Promise.reject(new Error("sem rede")) : Promise.resolve(new Response("{}"));
    },
  });
  /** Passa 10 s: roda a coleta que está armada. */
  const coletar = async (): Promise<void> => {
    agora += 10_000;
    for (const a of agendados.filter((x) => x.vivo)) { a.vivo = false; a.acao(); }
    await assentar();
  };
  const entrar = async (): Promise<void> => { await anfitriao.transmitir({ altura: 1080, fps: 60 }); await assentar(); };
  const assistir = async (): Promise<void> => {
    anfitriao.receberDe("c-bia", { tipo: "web_oferta", versao: PROTO_WEB, sala: "AbCdEfGhJk", sessao: "s-c-bia", sdp: "oferta" }, "cx", sala);
    await assentar();
    eventos!.aoConectar();
  };
  return { anfitriao, pedidos, anuncios, armazem, entrar, assistir, coletar, armadas: () => agendados.filter((x) => x.vivo).length };
}

test("desligada pela constante: não escuta, não guarda id e não pede nada", async () => {
  assert.equal(TELEMETRIA_DO_NAVEGADOR, false);
  const m = montar();
  await m.entrar();
  m.anfitriao.encerrar();
  assert.equal(m.pedidos.length, 0);
  assert.equal(m.armazem.ler("streemu.telemetria.instalacao"), null);
  assert.equal(m.armadas(), 0);
});

test("ligada: live na hora com o id anunciado na sala, batida a cada 60 s com o envio resumido e fim com keepalive", async () => {
  const m = montar({ ligada: true });
  await m.entrar();
  assert.equal(m.pedidos.length, 1, "o começo sai na hora: live curta e sem ninguém também aparece");
  const primeiro = m.pedidos[0]!;
  assert.equal(primeiro.url, "/web/api/telemetria/navegador");
  assert.equal(primeiro.inicio.keepalive, true);
  assert.equal(primeiro.inicio.credentials, "same-origin");
  assert.equal((primeiro.inicio.headers as Record<string, string>)["x-streemu-web"], "1");
  assert.equal(primeiro.corpo["transmissao"], m.anuncios[0]!.live.sala, "o mesmo id que quem assiste recebe");
  assert.deepEqual(
    [primeiro.corpo["evento"], primeiro.corpo["qualidade"], primeiro.corpo["fonte"], primeiro.corpo["navegador"], primeiro.corpo["sistema"], primeiro.corpo["amostras"]],
    ["live", "1080p 60 FPS", "janela", { nome: "Edge", versao: 140 }, { nome: "Windows" }, []],
  );
  assert.ok(/^[0-9a-f]{16}$/.test(String(primeiro.corpo["pc"])));
  assert.equal(primeiro.corpo["pc"], m.armazem.ler("streemu.telemetria.instalacao"));

  await m.assistir();
  for (let i = 0; i < 5; i++) await m.coletar();
  assert.equal(m.pedidos.length, 1);
  await m.coletar();
  assert.equal(m.pedidos.length, 2);
  const batida = m.pedidos[1]!.corpo;
  assert.equal(batida["haMs"], 60_000);
  assert.deepEqual(batida["amostras"], [{ par: 1, n: 6, largura: 1280, altura: 720, alturaMin: 720, fps: 59, kbps: 6000, alvoKbps: 6000, limite: "bandwidth", rttMs: 34, perdidos: 18, encoder: "OpenH264", rota: "relay" }]);

  await m.coletar();
  m.anfitriao.encerrar();
  assert.equal(m.pedidos.length, 3);
  assert.equal(m.pedidos[2]!.corpo["evento"], "live_fim");
  assert.equal((m.pedidos[2]!.corpo["amostras"] as unknown[]).length, 1, "o resto da janela vai junto do fim");
  assert.equal(m.pedidos[2]!.inicio.keepalive, true);
  assert.equal(m.armadas(), 0, "nada fica armado depois do fim");

  const tudo = m.pedidos.map((p) => String(p.inicio.body)).join("\n");
  for (const proibido of [IP, "turn:", "Bia", "Sobrenome", "c-bia", "Mozilla", "AppleWebKit", "7339", "uma janela"]) assert.ok(!tudo.includes(proibido), proibido);
});

test("ligada: rede fora ou getStats quebrado não vira erro, não repete o pedido e a live segue", async () => {
  for (const opcoes of [{ falha: "rejeita" as const }, { falha: "lanca" as const }, { semEstatisticas: true }]) {
    const m = montar({ ligada: true, ...opcoes });
    await m.entrar();
    await m.assistir();
    for (let i = 0; i < 6; i++) await m.coletar();
    assert.equal(m.anfitriao.estado.tipo, "noAr");
    assert.equal(m.pedidos.length, 2, "um por minuto, sem tentar de novo");
    m.anfitriao.encerrar();
    assert.equal(m.anfitriao.estado.tipo, "parada");
    assert.equal(m.pedidos.length, 3);
  }
});

test("aparelho: só família e versão principal; versão congelada do sistema não é inventada", () => {
  assert.deepEqual(descreverAparelho({ userAgent: "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.2 Safari/605.1.15" }),
    { navegador: { nome: "Safari", versao: 18 }, sistema: { nome: "macOS" } });
  assert.deepEqual(descreverAparelho({ userAgent: "Mozilla/5.0 (X11; Linux x86_64; rv:133.0) Gecko/20100101 Firefox/133.0" }),
    { navegador: { nome: "Firefox", versao: 133 }, sistema: { nome: "Linux" } });
  assert.deepEqual(descreverAparelho({ userAgent: "algo estranho" }), { navegador: { nome: "outro" }, sistema: { nome: "outro" } });
});

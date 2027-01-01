// A telemetria mínima de quem transmite pelo navegador (spec 045, seção 5; docs/TELEMETRIA.md): a live (começo, batida a cada 60 s e fim) e um resumo do
// envio por espectador, para o painel saber quem transmitiu e para investigar queda de imagem. Nunca vai endereço de rede, candidato, título, URL, nome de
// quem assiste nem o user agent: do aparelho, só a família e a versão principal do navegador e do sistema. O relay limpa tudo de novo por lista fechada.
// Falha aqui não vira aviso para a pessoa, não atrasa a live e não é tentada de novo.

import type { Armazem } from "./armazem-web";
import type { Buscar } from "./sessao-web";
import type { Anfitriao, MedidaDaLive } from "./transmitir-web";

/**
 * DESLIGADA. A política de privacidade publicada (site/public/privacidade.html) diz que a página não envia diagnóstico, e a página não tem a escolha de
 * desligar que a camada Diagnóstico exige (spec 018). Só mude para `true` no mesmo PR que atualiza a política e põe essa escolha na página.
 */
export const TELEMETRIA_DO_NAVEGADOR: boolean = false;

const ROTA = "/web/api/telemetria/navegador";
const CHAVE_DA_INSTALACAO = "streemu.telemetria.instalacao";
const COLETA_MS = 10_000;
const COLETAS_POR_ENVIO = 6;
const AMOSTRAS_MAX = 8;

export interface DescricaoDoAparelho {
  readonly userAgent: string;
  readonly maxTouchPoints?: number;
  readonly userAgentData?: { readonly brands?: readonly { readonly brand: string; readonly version: string }[] };
}

export interface DependenciasDaTelemetria {
  readonly anfitriao: Pick<Anfitriao, "medir" | "aoMudar">;
  readonly buscar: Buscar;
  readonly armazem: Armazem;
  readonly aparelho: DescricaoDoAparelho;
  readonly agora: () => number;
  readonly agendar: (acao: () => void, ms: number) => () => void;
  /** Só os testes passam: sem isto vale a constante. */
  readonly ligada?: boolean;
}

interface Programa { readonly nome: string; readonly versao?: number }

const programa = (nome: string, versao?: string): Programa => {
  const n = Number.parseInt(versao ?? "", 10);
  return n >= 1 && n <= 999 ? { nome, versao: n } : { nome };
};

/** Família e versão principal, e nada mais. Ex.: `{ navegador: { nome: "Chrome", versao: 140 }, sistema: { nome: "Windows" } }`. */
export function descreverAparelho(a: DescricaoDoAparelho): { navegador: Programa; sistema: Programa } {
  const ua = a.userAgent;
  const achar = (re: RegExp): string | undefined => re.exec(ua)?.[1];
  const marca = (re: RegExp): string | undefined => a.userAgentData?.brands?.find((b) => re.test(b.brand))?.version;
  let navegador: Programa = { nome: "outro" };
  for (const [nome, versao] of [
    ["Edge", marca(/^Microsoft Edge$/) ?? achar(/\bEdg(?:A|iOS)?\/(\d+)/)],
    ["Opera", marca(/^Opera/) ?? achar(/\bOPR\/(\d+)/)],
    ["Samsung Internet", achar(/\bSamsungBrowser\/(\d+)/)],
    ["Firefox", achar(/\b(?:Firefox|FxiOS)\/(\d+)/)],
    ["Chrome", marca(/^Google Chrome$/) ?? achar(/\b(?:Chrome|CriOS)\/(\d+)/)],
    ["Safari", achar(/\bVersion\/(\d+)[\d.]* .*Safari/)],
  ] as const) {
    if (versao === undefined) continue;
    navegador = programa(nome, versao);
    break;
  }
  // o Windows e o macOS congelam a versão no user agent: não dizemos uma que pode estar errada
  let sistema: Programa = { nome: "outro" };
  if (/Android/.test(ua)) sistema = programa("Android", achar(/Android (\d+)/));
  else if (/iPhone|iPad|iPod/.test(ua) || (/Macintosh/.test(ua) && (a.maxTouchPoints ?? 0) > 1)) sistema = programa("iOS", achar(/ OS (\d+)_/));
  else if (/CrOS/.test(ua)) sistema = { nome: "ChromeOS" };
  else if (/Windows/.test(ua)) sistema = { nome: "Windows" };
  else if (/Mac OS X/.test(ua)) sistema = { nome: "macOS" };
  else if (/Linux/.test(ua)) sistema = { nome: "Linux" };
  return { navegador, sistema };
}

/** O nome do codificador que o navegador informa, reduzido à família (o relay só aceita estas). */
function familiaDoCodificador(nome: string): string {
  for (const [re, familia] of [
    [/libvpx/i, "libvpx"], [/libaom/i, "libaom"], [/openh264/i, "OpenH264"], [/ffmpeg/i, "FFmpeg"], [/mediafoundation/i, "MediaFoundation"], [/d3d12/i, "D3D12"], [/vaapi/i, "VAAPI"],
    [/videotoolbox/i, "VideoToolbox"], [/nvenc|nvidia/i, "NVENC"], [/\bamf\b|\bamd\b/i, "AMF"], [/quicksync|qsv/i, "QuickSync"],
    [/mediacodec/i, "MediaCodec"], [/v4l2/i, "V4L2"], [/external/i, "externo"],
  ] as const) if (re.test(nome)) return familia;
  return "outro";
}

interface Contagem { soma: number; n: number }

interface DoEspectador {
  n: number;
  largura?: number;
  altura?: number;
  alturaMin?: number;
  fps: Contagem;
  kbps: Contagem;
  alvo: Contagem;
  limites: Record<string, number>;
  rttMs?: number;
  perdidos: number;
  encoder?: string;
  rota?: "direto" | "relay";
}

interface Anterior { bytes: number; hora: number; perdidos: number }

interface NoAr {
  readonly medida: MedidaDaLive;
  readonly janela: Map<number, DoEspectador>;
  readonly anteriores: Map<number, Anterior>;
  fonte: string;
  coletas: number;
  cancelar: () => void;
}

const vazio = (): DoEspectador => ({ n: 0, fps: { soma: 0, n: 0 }, kbps: { soma: 0, n: 0 }, alvo: { soma: 0, n: 0 }, limites: {}, perdidos: 0 });
const somar = (c: Contagem, v: unknown): void => { if (typeof v === "number" && Number.isFinite(v)) { c.soma += v; c.n += 1; } };
const media = (c: Contagem): number | undefined => (c.n ? Math.round(c.soma / c.n) : undefined);
const FONTES: Readonly<Record<string, string>> = { "a tela": "tela", "uma janela": "janela", "uma aba": "aba" };

type Item = Readonly<Record<string, unknown>>;

/** Junta uma leitura do `getStats` de um espectador à janela atual. Dos candidatos, só o tipo (direto ou relay) é lido. */
function acumular(l: NoAr, numero: number, relatorio: RTCStatsReport): void {
  const itens = new Map<string, Item>();
  relatorio.forEach((v: Item) => { itens.set(String(v["id"]), v); });
  const todos = [...itens.values()];
  const envio = todos.find((v) => v["type"] === "outbound-rtp" && v["kind"] === "video");
  if (!envio) return;
  const e = l.janela.get(numero) ?? vazio();
  l.janela.set(numero, e);
  e.n += 1;
  if (typeof envio["frameWidth"] === "number" && typeof envio["frameHeight"] === "number") {
    e.largura = envio["frameWidth"];
    e.altura = envio["frameHeight"];
    e.alturaMin = Math.min(e.alturaMin ?? e.altura, e.altura);
  }
  somar(e.fps, envio["framesPerSecond"]);
  if (typeof envio["targetBitrate"] === "number") somar(e.alvo, envio["targetBitrate"] / 1000);
  const limite = envio["qualityLimitationReason"];
  if (typeof limite === "string") e.limites[limite] = (e.limites[limite] ?? 0) + 1;
  if (typeof envio["encoderImplementation"] === "string") e.encoder = familiaDoCodificador(envio["encoderImplementation"]);
  const volta = todos.find((v) => v["type"] === "remote-inbound-rtp" && v["kind"] === "video");
  if (typeof volta?.["roundTripTime"] === "number") e.rttMs = Math.max(e.rttMs ?? 0, Math.round(volta["roundTripTime"] * 1000));
  const antes = l.anteriores.get(numero);
  const bytes = Number(envio["bytesSent"]), hora = Number(envio["timestamp"]);
  const perdidos = typeof volta?.["packetsLost"] === "number" ? volta["packetsLost"] : antes?.perdidos ?? 0;
  e.perdidos += Math.max(0, perdidos - (antes?.perdidos ?? 0));
  if (antes && hora > antes.hora && bytes >= antes.bytes) somar(e.kbps, ((bytes - antes.bytes) * 8) / (hora - antes.hora));
  l.anteriores.set(numero, { bytes, hora, perdidos });
  const transporte = todos.find((v) => v["type"] === "transport");
  const par = itens.get(String(transporte?.["selectedCandidatePairId"])) ?? todos.find((v) => v["type"] === "candidate-pair" && v["nominated"] === true && v["state"] === "succeeded");
  if (par) {
    const tipo = (id: unknown): unknown => itens.get(String(id))?.["candidateType"];
    e.rota = tipo(par["localCandidateId"]) === "relay" || tipo(par["remoteCandidateId"]) === "relay" ? "relay" : "direto";
  }
}

/** A janela vira uma amostra por espectador (o número é a ordem de chegada nesta live, não diz quem é) e recomeça. */
function fechar(l: NoAr): object[] {
  const amostras = [...l.janela].slice(0, AMOSTRAS_MAX).map(([par, e]) => {
    const apertos = Object.entries(e.limites).filter(([motivo]) => motivo !== "none").sort((a, b) => b[1] - a[1]);
    const amostra = {
      par, n: Math.min(e.n, 60), largura: e.largura, altura: e.altura, alturaMin: e.alturaMin, fps: media(e.fps), kbps: media(e.kbps), alvoKbps: media(e.alvo),
      limite: apertos[0]?.[0] ?? (e.limites["none"] ? "none" : undefined), rttMs: e.rttMs, perdidos: e.perdidos, encoder: e.encoder, rota: e.rota,
    };
    return Object.fromEntries(Object.entries(amostra).filter(([, v]) => v !== undefined));
  });
  l.janela.clear();
  return amostras;
}

const sortear = (): string => Array.from(crypto.getRandomValues(new Uint8Array(8)), (b) => b.toString(16).padStart(2, "0")).join("");

/** Passa a mandar a telemetria das lives desta página. Desligada (ver `TELEMETRIA_DO_NAVEGADOR`), não escuta, não guarda nada e não pede nada. */
export function ligarTelemetriaDoNavegador(deps: DependenciasDaTelemetria): void {
  if (!(deps.ligada ?? TELEMETRIA_DO_NAVEGADOR)) return;
  const sessao = sortear();
  let noAr: NoAr | null = null;

  /** O id desta instalação é sorteado e fica no navegador: não sai de nada do aparelho. */
  const instalacao = (): string => {
    const guardado = deps.armazem.ler(CHAVE_DA_INSTALACAO);
    if (guardado && /^[0-9a-f]{16}$/.test(guardado)) return guardado;
    const novo = sortear();
    deps.armazem.gravar(CHAVE_DA_INSTALACAO, novo);
    return novo;
  };

  const enviar = (evento: "live" | "live_fim", l: NoAr): void => {
    try {
      const { sala, desde, qualidade } = l.medida;
      const corpo = {
        v: 1, pc: instalacao(), sessao, transmissao: sala, evento, haMs: Math.max(0, Math.round(deps.agora() - desde)),
        qualidade: `${qualidade.altura}p ${qualidade.fps} FPS`, fonte: l.fonte, ...descreverAparelho(deps.aparelho), amostras: fechar(l),
      };
      // `keepalive`: o pedido do fim sai mesmo com a página fechando. O cookie da sessão vai junto, e é o Worker do site que o troca pelo acesso
      void deps.buscar(ROTA, { method: "POST", headers: { "x-streemu-web": "1", "content-type": "application/json" }, credentials: "same-origin", keepalive: true, body: JSON.stringify(corpo) })
        .catch(() => {});
    } catch { /* telemetria nunca vira erro para a pessoa */ }
  };

  const armar = (l: NoAr): void => {
    l.cancelar = deps.agendar(() => { void coletar(l).catch(() => {}); }, COLETA_MS);
  };

  const coletar = async (l: NoAr): Promise<void> => {
    if (noAr !== l) return;
    armar(l);
    const pares = deps.anfitriao.medir()?.pares ?? [];
    await Promise.all(pares.map(async (p) => {
      try {
        const relatorio = await p.estatisticas();
        if (noAr === l) acumular(l, p.numero, relatorio);
      } catch { /* a ligação fechou no meio */ }
    }));
    if (noAr !== l) return;
    l.coletas += 1;
    if (l.coletas % COLETAS_POR_ENVIO === 0) enviar("live", l);
  };

  const mudou = (): void => {
    const medida = deps.anfitriao.medir();
    if (noAr && noAr.medida.sala !== medida?.sala) {
      const acabou = noAr;
      noAr = null;
      acabou.cancelar();
      enviar("live_fim", acabou);
    }
    if (!medida) return;
    const fonte = FONTES[medida.mostra] ?? "tela";
    if (noAr) { noAr.fonte = fonte; return; }
    noAr = { medida, janela: new Map(), anteriores: new Map(), fonte, coletas: 0, cancelar: () => {} };
    enviar("live", noAr);
    armar(noAr);
  };

  deps.anfitriao.aoMudar(mudou);
}

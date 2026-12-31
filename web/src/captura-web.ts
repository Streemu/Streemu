// A captura de quem transmite pelo navegador (spec 045, P3). O `getDisplayMedia` entra injetado: o teste põe um falso no lugar.
// Regra de privacidade (D13): som só de ABA. Tela ou janela com som levariam a call do Discord para dentro da live.

export interface Qualidade { readonly altura: 720 | 1080; readonly fps: 30 | 60 }
export const QUALIDADE_PADRAO: Qualidade = { altura: 1080, fps: 60 };

/** Vai no `jogo` da live: o navegador não diz o nome do que foi escolhido. */
export type OQueMostra = "a tela" | "uma janela" | "uma aba";

export interface Captura {
  readonly mostra: OQueMostra;
  readonly video: MediaStreamTrack;
  readonly audio: MediaStreamTrack | null;
  /** Para a prévia muda de quem transmite. */
  readonly previa: MediaStream;
  /** O vídeo acabou sem ser por `parar()`: a pessoa parou no aviso do navegador, ou fechou a aba ou a janela mostrada. */
  aoAcabar(acao: () => void): void;
  parar(): void;
}

export type PedirTela = (opcoes: DisplayMediaStreamOptions) => Promise<MediaStream>;

/** Quem negou foi o sistema, não a pessoa (no Mac, navegador sem a permissão de gravar a tela): pede outra frase. */
export class CapturaNegadaPeloSistema extends Error {}

export function opcoesDaCaptura({ altura, fps }: Qualidade): DisplayMediaStreamOptions {
  const largura = (altura * 16) / 9;
  return {
    video: { frameRate: { ideal: fps }, width: { ideal: largura, max: largura }, height: { ideal: altura, max: altura } },
    // o som de um jogo ou vídeo não é voz: os três tratamentos de microfone o estragariam
    audio: { echoCancellation: false, noiseSuppression: false, autoGainControl: false },
    // o que o navegador já esconde do seletor: som do sistema, esta própria aba e a troca de fonte por fora da nossa regra
    ...({ systemAudio: "exclude", windowAudio: "exclude", selfBrowserSurface: "exclude", surfaceSwitching: "exclude", monitorTypeSurfaces: "include" } as object),
  };
}

const NOMES: Readonly<Record<string, OQueMostra>> = { browser: "uma aba", window: "uma janela", monitor: "a tela" };

/** Abre o seletor do navegador. Chame direto do clique, sem `await` antes. `null` = a pessoa fechou o seletor. */
export async function capturarTela(pedir: PedirTela, qualidade: Qualidade): Promise<Captura | null> {
  let midia: MediaStream;
  try { midia = await pedir(opcoesDaCaptura(qualidade)); }
  catch (e) {
    const erro = e as { name?: string; message?: string } | null;
    if (erro?.name !== "NotAllowedError") throw e;
    // os dois casos vêm com o mesmo nome; o Chrome e o Edge só dizem "by system" na mensagem
    if (/system/i.test(erro.message ?? "")) throw new CapturaNegadaPeloSistema();
    return null;
  }
  const video = midia.getVideoTracks()[0];
  const parar = (): void => { for (const faixa of midia.getTracks()) faixa.stop(); };
  if (!video) { parar(); throw new Error("captura sem vídeo"); }
  const superficie = (video.getSettings() as { displaySurface?: string }).displaySurface;
  // D13: só o "browser" exato leva som; qualquer outra resposta, inclusive nenhuma, tira o áudio antes de alguém poder usá-lo
  if (superficie !== "browser") {
    for (const faixa of midia.getAudioTracks()) { faixa.stop(); midia.removeTrack(faixa); }
  }
  video.contentHint = "motion";
  return {
    mostra: NOMES[superficie ?? ""] ?? "a tela",
    video,
    audio: midia.getAudioTracks()[0] ?? null,
    previa: midia,
    aoAcabar(acao) {
      if (video.readyState === "ended") acao();
      else video.addEventListener("ended", () => acao(), { once: true });
    },
    parar,
  };
}

/** O que o navegador diz de si: `navigator`. */
export interface Aparelho {
  readonly userAgent: string;
  readonly maxTouchPoints?: number;
  readonly userAgentData?: { readonly mobile?: boolean };
  readonly mediaDevices?: { readonly getDisplayMedia?: unknown };
}

/** Transmitir é só no computador: no celular o navegador não captura a tela (o iPad se apresenta como Mac, mas tem vários toques). */
export function podeCapturarTela({ userAgent, maxTouchPoints = 0, userAgentData, mediaDevices }: Aparelho): boolean {
  const celular = userAgentData?.mobile === true || /Android|iPhone|iPad|iPod|Mobile/i.test(userAgent) || (/Macintosh/.test(userAgent) && maxTouchPoints > 1);
  return !celular && typeof mediaDevices?.getDisplayMedia === "function";
}

const CHAVE_ALTURA = "streemu.transmitir.altura", CHAVE_FPS = "streemu.transmitir.fps";

export function lerQualidade(armazem: { ler(chave: string): string | null }): Qualidade {
  return { altura: armazem.ler(CHAVE_ALTURA) === "720" ? 720 : 1080, fps: armazem.ler(CHAVE_FPS) === "30" ? 30 : 60 };
}

export function guardarQualidade(armazem: { gravar(chave: string, valor: string): void }, { altura, fps }: Qualidade): void {
  armazem.gravar(CHAVE_ALTURA, String(altura));
  armazem.gravar(CHAVE_FPS, String(fps));
}

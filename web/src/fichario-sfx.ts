// Os sons do fichário e da carta em ênfase (plano 048, F7b, beta): couro e argola ao abrir o fichário, papel ao virar a página, sleeve ao pegar e guardar a carta, um sino pequeno na moldura. Tudo sintetizado na hora pelo WebAudio: nenhum arquivo, nenhuma licença de terceiros.
// DIREÇÃO SONORA (decisão do responsável): aveludado e delicado, sem transiente duro, grave bem suave, nada estridente, gênero neutro. Todos os sons moram na MESMA sala (um bus só) e têm o mesmo nível percebido:
//   voz -> (pan sutil) -> entrada -> passa-altas 90 Hz (nada de sub nem boom) -> passa-baixas 6,5 kHz (nada estridente) -> compressor suave -> mestre baixo -> saída
//   voz -> envio -> reverb curto e escuro (ConvolverNode com resposta gerada: ruído com passa-baixas que decai em ~0,6 s) -> passa-altas, como a voz seca.
// Ataques de 8 a 25 ms (rampa linear, sem clique), timbres de senoide e triângulo filtrados, ruído ROSA para o atrito do papel e da sleeve e ruído MARROM (passa-baixas) para o couro.
// TEXTURA (abrir, fechar, pegar, guardar): além do atrito contínuo há GRÃOS (`graos`): dezenas de rajadas de ruído de 3 a 20 ms, cada uma num passa-faixa que desliza, com a densidade de um gesto (o ranger do couro, as folhas que assentam, a carta raspando no plástico); o `pegar` e o `guardar` acompanham o voo da carta (~420 e ~400 ms).
// Variação leve a cada toque (altura ±5%, duração ±8%, pan ±0,05) e um limitador que não deixa repetir em rajada. A posição da carta ou da página dá o pan (-1 esquerda, 1 direita, bem sutil: ±0,35 no máximo).
// Calados quando: a pessoa desligou (botão de som do fichário ou da carta, guardado neste PC), o app está em modo leve (minha live no ar, assistindo, Cinema, jogo em tela cheia, "Animações leves"), o app não deixa tocar (sino calado, teste automático: o `som` que ele manda) ou o Windows pediu menos movimento.
// Por que calar na live: o som que o Streemu toca pode entrar no áudio da transmissão (captura "PC todo", Media/AudioPump.cs; o AppAudioSubtractor tira o do app, mas não de forma perfeita).
// O contexto de áudio só nasce no primeiro som (depois de um clique, como o navegador exige) (ou no gesto que o anuncia: `aquecer`) e fecha 8 s depois do último uso: parado, não gasta nada.

export type Som = "pegar" | "guardar" | "moldura" | "abrir" | "pagina" | "couro" | "fechar" | "ziper" | "ziperSobe" | "apresentarComum" | "apresentarRara" | "apresentarUltra" | "apresentarUnica";

/** Todos os sons, na ordem em que a página de prova os mostra. */
export const TODOS_OS_SONS: readonly Som[] = ["abrir", "fechar", "couro", "pagina", "pegar", "guardar", "moldura", "ziper", "ziperSobe", "apresentarComum", "apresentarRara", "apresentarUltra", "apresentarUnica"];

/** O som de apresentar a carta na ênfase para cada raridade: comum e incomum discretos; rara com um brilho; ultrarara com glides e shimmer; a única (a Mumu brilhante) com o mais rico. */
export function somDeApresentar(raridade: string): Som {
  return raridade === "unica" ? "apresentarUnica" : raridade === "ultrarara" ? "apresentarUltra" : raridade === "rara" ? "apresentarRara" : "apresentarComum";
}

export const CHAVE_SFX = "streemu.sfxCarta";
/**
 * Antes 0,07: com o nível dos sons igualado (RMS ~0,003 na saída, pico ~0,013, uns -50 dBFS) eles saíam ~25 dB abaixo da revelação (teto 0,22) e ninguém os ouvia nem com o volume do Windows alto. Agora o pico fica em ~0,09 (-21 dBFS)
 * e o RMS em ~0,02 (-34 dBFS): presente, ainda delicado e abaixo do teto de 0,22 da revelação (revelacao-som.js).
 */
export const VOLUME_SFX = 0.5;

/** O limitador: o mesmo som não repete antes de `minimo` ms e no máximo `teto` sons entram numa janela de `janela` ms. Sem relógio próprio: a hora vem de fora (testável). */
export function criarLimitador(minimo = 90, teto = 4, janela = 900): (som: string, agora: number) => boolean {
  const ultimo = new Map<string, number>();
  let recentes: number[] = [];
  return (som, agora) => {
    const u = ultimo.get(som);
    if (u !== undefined && agora - u < minimo) return false;
    recentes = recentes.filter((t) => agora - t < janela);
    if (recentes.length >= teto) return false;
    ultimo.set(som, agora);
    recentes.push(agora);
    return true;
  };
}

/** A preferência: ligada, salvo se a pessoa a desligou. O armazém é injetável (teste, navegador sem storage). */
export function lerPreferencia(armazem: Pick<Storage, "getItem"> | null): boolean {
  try { return armazem?.getItem(CHAVE_SFX) !== "0"; } catch { return true; }
}
export function gravarPreferencia(armazem: Pick<Storage, "setItem"> | null, ligado: boolean): void {
  try { armazem?.setItem(CHAVE_SFX, ligado ? "1" : "0"); } catch { /* armazém bloqueado: vale só nesta sessão */ }
}

/** Toca? Só ligado, fora do modo leve (o `leve` de quem chama já junta o que o app disse: modo leve, ainda sem saber, sem permissão de som) e com a página à vista. */
export function podeTocar(ligado: boolean, leve: boolean, escondida: boolean): boolean {
  return ligado && !leve && !escondida;
}

/** Os sons ficam mudos quando o app está em modo leve, quando ele ainda não disse como está (tocar sem saber seria pior que não tocar), quando ele não deixa tocar (sino, teste automático) ou com movimento reduzido. */
export function somMudo(modo: { readonly leve: boolean; readonly som: boolean; readonly sabido: boolean }, movimentoReduzido: boolean): boolean {
  return modo.leve || !modo.sabido || !modo.som || movimentoReduzido;
}

/** O pan sutil que a posição dá ao som: `x` é a posição horizontal (0 = borda esquerda da área, 1 = borda direita); o resultado fica em ±0,35. */
export function panDaPosicao(x: number): number {
  return Number.isFinite(x) ? Math.max(-0.35, Math.min(0.35, (x - 0.5) * 0.7)) : 0;
}

function armazemLocal(): Storage | null { try { return typeof localStorage === "undefined" ? null : localStorage; } catch { return null; } }

interface ContextoDeSom { ctx: BaseAudioContext; entrada: AudioNode; envio: AudioNode; rosa: AudioBuffer; marrom: AudioBuffer }

let contexto: (ContextoDeSom & { ctx: AudioContext }) | null = null;
let ligado = lerPreferencia(armazemLocal());
const permite = criarLimitador();
let suspender = 0;
/** Quanto o contexto fica ligado sem som (ms): cobre o vai e vem entre abrir, pegar e guardar sem refazer o áudio, e parado ainda não gasta nada. */
export const OCIOSO_DO_CONTEXTO = 8000;
function agendarFechamento(c: ContextoDeSom & { ctx: AudioContext }, ms = OCIOSO_DO_CONTEXTO): void {
  window.clearTimeout(suspender);
  suspender = window.setTimeout(() => { if (ambiencia !== null) return; /* a ambiência mantém o áudio de pé enquanto o fichário está aberto */ if (contexto === c) contexto = null; void c.ctx.close().catch(() => { /* já fechado */ }); }, ms);
}
let ambiencia: Ambiencia | null = null;
let pedidoDeAmbiencia: { quer: boolean; baixo: boolean; leve: boolean | (() => boolean); calma: boolean } = { quer: false, baixo: false, leve: true, calma: false };
const leveDoPedido = (): boolean => (typeof pedidoDeAmbiencia.leve === "function" ? pedidoDeAmbiencia.leve() : pedidoDeAmbiencia.leve);
let ouvindoVisibilidade = false;
/** Com a página escondida o app (`PoliticaDeSuspensao`) tenta suspender o WebView2 aos 5 s: o áudio tem que estar fechado antes, não 8 s depois. */
const FECHAR_ESCONDIDA = 1500;

/** O ruído rosa (−3 dB por oitava, o "sopro" macio do papel) e o marrom (−6 dB por oitava, o grave aveludado do couro), 0,8 s cada, normalizados para o mesmo pico. */
function criarRuidos(ctx: BaseAudioContext): { rosa: AudioBuffer; marrom: AudioBuffer } {
  const n = Math.floor(ctx.sampleRate * 0.8);
  const rosa = ctx.createBuffer(1, n, ctx.sampleRate), marrom = ctx.createBuffer(1, n, ctx.sampleRate);
  const r = rosa.getChannelData(0), m = marrom.getChannelData(0);
  let b0 = 0, b1 = 0, b2 = 0, b3 = 0, b4 = 0, b5 = 0, b6 = 0, ultimo = 0;
  for (let i = 0; i < n; i++) {
    const branco = Math.random() * 2 - 1;
    b0 = 0.99886 * b0 + branco * 0.0555179; b1 = 0.99332 * b1 + branco * 0.0750759; b2 = 0.969 * b2 + branco * 0.153852;
    b3 = 0.8665 * b3 + branco * 0.3104856; b4 = 0.55 * b4 + branco * 0.5329522; b5 = -0.7616 * b5 - branco * 0.016898;
    r[i] = (b0 + b1 + b2 + b3 + b4 + b5 + b6 + branco * 0.5362) * 0.11; b6 = branco * 0.115926;
    ultimo = (ultimo + 0.02 * branco) / 1.02; m[i] = ultimo * 3.5;
  }
  return { rosa, marrom };
}

/** A resposta ao impulso da "sala": ruído com passa-baixas que decai em ~0,6 s e entra devagar (sem eco seco), um canal diferente para cada lado. */
function criarSala(ctx: BaseAudioContext): AudioBuffer {
  const n = Math.floor(ctx.sampleRate * 0.6);
  const ir = ctx.createBuffer(2, n, ctx.sampleRate);
  for (let c = 0; c < 2; c++) {
    const d = ir.getChannelData(c);
    let lp = 0;
    for (let i = 0; i < n; i++) {
      const t = i / ctx.sampleRate;
      lp += ((Math.random() * 2 - 1) - lp) * 0.2; // escurece: o brilho do reverb some rápido
      d[i] = lp * Math.exp(-t / 0.14) * (1 - Math.exp(-t / 0.006));
    }
  }
  return ir;
}

/** O bus que todos os sons dividem (a "mesma sala"): mesma tonalidade, mesmo reverb, mesmo teto de nível. */
function montarBus(ctx: BaseAudioContext, destino: AudioNode): ContextoDeSom {
  const entrada = ctx.createGain();
  const altas = ctx.createBiquadFilter(); altas.type = "highpass"; altas.frequency.value = 90; altas.Q.value = 0.7; // sem sub: nada de boom
  const baixas = ctx.createBiquadFilter(); baixas.type = "lowpass"; baixas.frequency.value = 6500; baixas.Q.value = 0.5; // nada estridente
  const compressor = ctx.createDynamicsCompressor();
  compressor.threshold.value = -26; compressor.knee.value = 24; compressor.ratio.value = 3; compressor.attack.value = 0.012; compressor.release.value = 0.3;
  const mestre = ctx.createGain(); mestre.gain.value = VOLUME_SFX;
  entrada.connect(altas); altas.connect(baixas); baixas.connect(compressor); compressor.connect(mestre); mestre.connect(destino);
  const envio = ctx.createGain();
  const sala = ctx.createConvolver(); sala.buffer = criarSala(ctx);
  const escura = ctx.createBiquadFilter(); escura.type = "lowpass"; escura.frequency.value = 2200; escura.Q.value = 0.4;
  envio.connect(sala); sala.connect(escura); escura.connect(altas);
  return { ctx, entrada, envio, ...criarRuidos(ctx) };
}

function criarContexto(): (ContextoDeSom & { ctx: AudioContext }) | null {
  if (contexto !== null) return contexto;
  const w = window as unknown as { AudioContext?: typeof AudioContext; webkitAudioContext?: typeof AudioContext };
  const C = w.AudioContext ?? w.webkitAudioContext;
  if (C === undefined) return null;
  try {
    const ctx = new C({ latencyHint: "interactive" });
    contexto = { ...montarBus(ctx, ctx.destination), ctx };
    return contexto;
  } catch { return null; }
}

/** O que toda voz tem: quando entra, quanto dura, o nível (já normalizado entre as vozes), o ataque (8 a 25 ms), quanto vai para o reverb e o pan. */
interface Voz { t: number; dur: number; ganho: number; ataque: number; envio: number; pan: number }

/** Liga `origem` ao bus com o envelope macio (rampa linear de entrada, queda exponencial) e o pan. */
function ligarVoz(c: ContextoDeSom, origem: AudioNode, v: Voz): void {
  const g = c.ctx.createGain();
  g.gain.setValueAtTime(0, v.t);
  g.gain.linearRampToValueAtTime(v.ganho, v.t + v.ataque);
  g.gain.exponentialRampToValueAtTime(0.0001, v.t + v.dur);
  const pan = c.ctx.createStereoPanner(); pan.pan.value = v.pan;
  origem.connect(g); g.connect(pan); pan.connect(c.entrada);
  if (v.envio > 0) { const e = c.ctx.createGain(); e.gain.value = v.envio; pan.connect(e); e.connect(c.envio); }
}

/** Ruído (rosa ou marrom) filtrado que varre de `de` a `ate` Hz: o atrito do papel, da sleeve e do couro. */
function atrito(c: ContextoDeSom, v: Voz, fonte: "rosa" | "marrom", filtro: BiquadFilterType, de: number, ate: number, q: number): void {
  const s = c.ctx.createBufferSource();
  s.buffer = fonte === "rosa" ? c.rosa : c.marrom;
  const f = c.ctx.createBiquadFilter(); f.type = filtro; f.Q.value = q;
  f.frequency.setValueAtTime(de, v.t);
  f.frequency.exponentialRampToValueAtTime(Math.max(60, ate), v.t + v.dur);
  s.connect(f);
  ligarVoz(c, f, v);
  s.start(v.t, Math.random() * 0.2, v.dur + 0.05);
}

/**
 * Grãos: `n` rajadas de ruído de ~3 a 20 ms espalhadas por `v.dur`, cada uma num passa-faixa (Q `q`) que desliza de `de` a `ate` Hz (com um desvio por grão, para não soar como filtro varrido).
 * `forma(u)` (0..1, u = quanto do gesto já passou) dá o volume e a densidade ao longo dele: é a "textura" do atrito (couro, plástico, folhas). Os grãos somam num ganho só (o envelope é deles, não da voz).
 */
function graos(c: ContextoDeSom, v: Voz, fonte: "rosa" | "marrom", de: number, ate: number, q: number, n: number, forma: (u: number) => number, curto = 1): void {
  const mix = c.ctx.createGain();
  const buf = fonte === "rosa" ? c.rosa : c.marrom;
  for (let i = 0; i < n; i++) {
    const u = (i + Math.random() * 0.8) / n;
    const amp = forma(u) * (0.45 + Math.random() * 0.55);
    if (amp < 0.03) continue;
    const t = v.t + u * v.dur;
    const s = c.ctx.createBufferSource(); s.buffer = buf;
    const f = c.ctx.createBiquadFilter(); f.type = "bandpass"; f.Q.value = q;
    f.frequency.value = Math.max(80, de * Math.pow(ate / de, u) * (0.85 + Math.random() * 0.3));
    const g = c.ctx.createGain();
    g.gain.setValueAtTime(0, t);
    g.gain.linearRampToValueAtTime(amp, t + 0.003);
    g.gain.exponentialRampToValueAtTime(0.0001, t + (0.006 + Math.random() * 0.014) * curto);
    s.connect(f); f.connect(g); g.connect(mix);
    s.start(t, Math.random() * 0.5, 0.04 * curto);
  }
  const pan = c.ctx.createStereoPanner(); pan.pan.value = v.pan;
  const saida = c.ctx.createGain(); saida.gain.value = v.ganho;
  mix.connect(saida); saida.connect(pan); pan.connect(c.entrada);
  if (v.envio > 0) { const e = c.ctx.createGain(); e.gain.value = v.envio; pan.connect(e); e.connect(c.envio); }
}
/** Formas de gesto para os grãos: sobe e desce (um arrasto), começa forte e cai (algo que assenta) e sobe até o fim. */
const arco = (u: number): number => Math.sin(Math.PI * Math.min(1, Math.max(0, u))) ** 0.8;
const assenta = (u: number): number => (1 - Math.min(1, Math.max(0, u))) ** 1.6;

/** Uma nota macia (senoide ou triângulo, com um segundo oscilador desafinado ±6 cents: o "chorus" que tira o ar de beep) que desliza de `de` a `ate` Hz. */
function nota(c: ContextoDeSom, v: Voz, tipo: "sine" | "triangle", de: number, ate: number, corte = 2400): void {
  const f = c.ctx.createBiquadFilter(); f.type = "lowpass"; f.frequency.value = corte; f.Q.value = 0.5;
  for (const cents of [-6, 6]) {
    const o = c.ctx.createOscillator(); o.type = tipo; o.detune.value = cents;
    o.frequency.setValueAtTime(de, v.t);
    o.frequency.exponentialRampToValueAtTime(Math.max(90, ate), v.t + v.dur);
    const m = c.ctx.createGain(); m.gain.value = 0.5;
    o.connect(m); m.connect(f);
    o.start(v.t); o.stop(v.t + v.dur + 0.05);
  }
  ligarVoz(c, f, v);
}

let tomDoTema = 1;
/** A capa vestida muda de leve a altura dos sons de couro e de abrir (spec 057): jeans mais seco, biblioteca e horizonte mais graves. */
export function definirTom(t: number): void { tomDoTema = Number.isFinite(t) ? Math.max(0.6, Math.min(1.5, t)) : 1; }

/** O ajuste de nível de cada som (medido com `renderizarSom` na página de prova: RMS dos trechos com som no bus, alvo ~0,0030; o couro, que é gesto contínuo, um pouco abaixo): todos soam igual de alto. */
const NIVEL: Readonly<Record<Som, number>> = { abrir: 0.62, fechar: 0.62, couro: 1.55, pagina: 1.8, pegar: 1.5, guardar: 0.7, moldura: 1.05, ziper: 3.8, ziperSobe: 4.0, apresentarComum: 0.72, apresentarRara: 0.75, apresentarUltra: 0.65, apresentarUnica: 0.4 };

/**
 * Receitas (níveis já igualados: ruído ~0,5 e notas ~0,25 de pico por voz, o compressor do bus junta tudo no mesmo nível percebido).
 * `p` = altura (±5%), `k` = duração (±8%), `pan` = onde a carta ou a página está.
 */
function sintetizar(c: ContextoDeSom, som: Som, pan: number, t0 = 0): void {
  const t = t0 + 0.005;
  const p = (0.95 + Math.random() * 0.1) * (som === "abrir" || som === "fechar" || som === "couro" ? tomDoTema : 1), k = 0.92 + Math.random() * 0.16;
  const pn = Math.max(-0.4, Math.min(0.4, pan + (Math.random() - 0.5) * 0.1));
  const v = (extra: Partial<Voz> & Pick<Voz, "dur" | "ganho">): Voz => ({ t, ataque: 0.02, envio: 0.25, pan: pn, ...extra, dur: extra.dur * k, ganho: extra.ganho * NIVEL[som] });
  switch (som) {
    case "pegar": // a carta raspa no plástico do bolso enquanto sai (o voo dura ~420 ms): grãos finos de ruído rosa numa banda que sobe 650 -> 2600 Hz, com o fio contínuo por baixo (o plástico cedendo) e uma notinha triangular que sobe de leve
      graos(c, v({ dur: 0.31, ganho: 0.62, envio: 0.22 }), "rosa", 650 * p, 2600 * p, 1.6, 44, arco);
      atrito(c, v({ t: t + 0.02, dur: 0.3, ganho: 0.24, ataque: 0.05 }), "rosa", "bandpass", 700 * p, 1900 * p, 0.7);
      nota(c, v({ t: t + 0.06, dur: 0.24, ganho: 0.1, ataque: 0.02, envio: 0.35 }), "triangle", 392 * p, 466 * p, 1800);
      break;
    case "guardar": // o inverso, em sincronia com a volta (~400 ms): a banda dos grãos desce 2500 -> 650 Hz enquanto a carta desliza para dentro e ela assenta no fim, bem macia (senoide 190 -> 150 Hz, ataque de 15 ms, e uns grãos graves do plástico acomodando)
      graos(c, v({ dur: 0.29, ganho: 0.58, envio: 0.22 }), "rosa", 2500 * p, 650 * p, 1.6, 40, arco);
      atrito(c, v({ t: t + 0.02, dur: 0.27, ganho: 0.2, ataque: 0.05 }), "rosa", "bandpass", 1700 * p, 600 * p, 0.7);
      nota(c, v({ t: t + 0.04, dur: 0.22, ganho: 0.08, ataque: 0.02, envio: 0.35 }), "triangle", 466 * p, 330 * p, 1800);
      graos(c, v({ t: t + 0.27, dur: 0.1, ganho: 0.4, envio: 0.3 }), "marrom", 420 * p, 260 * p, 1.2, 7, assenta, 1.6);
      nota(c, v({ t: t + 0.28, dur: 0.22, ganho: 0.2, ataque: 0.015, envio: 0.3 }), "sine", 190 * p, 150 * p, 900);
      break;
    case "abrir": // o fichário abre como um livro de couro: o sopro da capa (ruído marrom em passa-baixas 300 -> 950 Hz) com o ranger fino do couro (grãos graves), o estalo macio das argolas (dois pares de grãos curtos e um tilintar de senoide, com reverb) e as folhas assentando (grãos de papel que caem) sobre o miolo (senoide 150 -> 120 Hz)
      atrito(c, v({ dur: 0.38, ganho: 0.46, ataque: 0.03, envio: 0.3 }), "marrom", "lowpass", 300 * p, 950 * p, 0.6);
      graos(c, v({ t: t + 0.01, dur: 0.3, ganho: 0.42, envio: 0.25 }), "marrom", 170 * p, 460 * p, 3, 16, arco);
      graos(c, v({ t: t + 0.13, dur: 0.02, ganho: 0.5, envio: 0.45, pan: pn - 0.15 }), "rosa", 1500 * p, 1900 * p, 4, 3, () => 1, 0.9);
      graos(c, v({ t: t + 0.2, dur: 0.02, ganho: 0.45, envio: 0.45, pan: pn + 0.15 }), "rosa", 1900 * p, 2400 * p, 4, 3, () => 1, 0.9);
      nota(c, v({ t: t + 0.13, dur: 0.14, ganho: 0.06, ataque: 0.01, envio: 0.5, pan: pn - 0.15 }), "sine", 1400 * p, 1380 * p, 2600);
      nota(c, v({ t: t + 0.2, dur: 0.14, ganho: 0.05, ataque: 0.01, envio: 0.5, pan: pn + 0.15 }), "sine", 1750 * p, 1720 * p, 2800);
      graos(c, v({ t: t + 0.27, dur: 0.3, ganho: 0.34, envio: 0.3 }), "rosa", 2000 * p, 900 * p, 1.2, 20, assenta, 1.3);
      nota(c, v({ t: t + 0.27, dur: 0.26, ganho: 0.22, ataque: 0.02, envio: 0.3 }), "sine", 150 * p, 120 * p, 700);
      break;
    case "fechar": // o inverso, na mesma linha macia: as folhas se juntam (grãos de papel), o couro fecha (ruído marrom 950 -> 300 Hz com o ranger), as argolas se encontram e o miolo assenta (senoide 170 -> 115 Hz)
      graos(c, v({ dur: 0.14, ganho: 0.3, envio: 0.25 }), "rosa", 900 * p, 2000 * p, 1.2, 10, arco);
      atrito(c, v({ t: t + 0.03, dur: 0.32, ganho: 0.46, ataque: 0.03, envio: 0.3 }), "marrom", "lowpass", 950 * p, 300 * p, 0.6);
      graos(c, v({ t: t + 0.04, dur: 0.28, ganho: 0.4, envio: 0.25 }), "marrom", 460 * p, 170 * p, 3, 14, arco);
      graos(c, v({ t: t + 0.12, dur: 0.02, ganho: 0.45, envio: 0.45, pan: pn + 0.15 }), "rosa", 2400 * p, 1900 * p, 4, 3, () => 1, 0.9);
      graos(c, v({ t: t + 0.19, dur: 0.02, ganho: 0.5, envio: 0.45, pan: pn - 0.15 }), "rosa", 1900 * p, 1500 * p, 4, 3, () => 1, 0.9);
      nota(c, v({ t: t + 0.12, dur: 0.14, ganho: 0.05, ataque: 0.01, envio: 0.5, pan: pn + 0.15 }), "sine", 1750 * p, 1720 * p, 2800);
      nota(c, v({ t: t + 0.19, dur: 0.14, ganho: 0.06, ataque: 0.01, envio: 0.5, pan: pn - 0.15 }), "sine", 1400 * p, 1380 * p, 2600);
      nota(c, v({ t: t + 0.24, dur: 0.28, ganho: 0.22, ataque: 0.02, envio: 0.3 }), "sine", 170 * p, 115 * p, 700);
      break;
    case "couro": // o fichário fechado gira na mão: couro curto (ruído marrom 220 -> 560 Hz, ataque de 18 ms) com um fiozinho de ruído rosa 950 -> 700 Hz por cima
      atrito(c, v({ dur: 0.2, ganho: 0.45, ataque: 0.018, envio: 0.2 }), "marrom", "lowpass", 220 * p, 560 * p, 0.6);
      atrito(c, v({ t: t + 0.02, dur: 0.14, ganho: 0.08, ataque: 0.02, envio: 0.2 }), "rosa", "bandpass", 950 * p, 700 * p, 0.8);
      break;
    case "pagina": // o papel vira: o sweep filtrado de ruído rosa (1100 -> 3200 Hz, 280 ms) e, por baixo, o ar da folha (ruído marrom 350 -> 800 Hz) que dá corpo; nada acima de ~5 kHz
      atrito(c, v({ dur: 0.28, ganho: 0.42, ataque: 0.024, envio: 0.28 }), "rosa", "bandpass", 1100 * p, 3200 * p, 0.6);
      atrito(c, v({ t: t + 0.02, dur: 0.26, ganho: 0.3, ataque: 0.025, envio: 0.25 }), "marrom", "lowpass", 350 * p, 800 * p, 0.5);
      break;
    case "ziper": // o zíper desce (~0,7 s) deslizando em tecido liso ("ssssui"): um fio de ruído rosa numa banda estreita e alta que sobe 1200 -> 2200 Hz (Q alto: limpo, sem grão grave) e entra e sai devagar, e por cima os dentes, uma série bem rápida e abafada de grãos curtos na mesma banda, sem estalo
      atrito(c, v({ dur: 0.68, ganho: 0.3, ataque: 0.09, envio: 0.2 }), "rosa", "bandpass", 1200 * p, 2200 * p, 2.2);
      graos(c, v({ dur: 0.64, ganho: 0.1, envio: 0.15 }), "rosa", 1600 * p, 2500 * p, 2.5, 64, arco, 0.8);
      break;
    case "ziperSobe": // o zíper volta ao canto de cima (~0,4 s): o mesmo deslizar no sentido contrário, 1700 -> 1000 Hz, mais curto e com os dentes mais ralos
      atrito(c, v({ dur: 0.4, ganho: 0.28, ataque: 0.06, envio: 0.2 }), "rosa", "bandpass", 1700 * p, 1000 * p, 2.0);
      graos(c, v({ dur: 0.37, ganho: 0.03, envio: 0.15 }), "rosa", 1900 * p, 1200 * p, 2.5, 36, arco, 0.9);
      break;
    // A APRESENTAÇÃO da carta (ênfase, quando ela pousa e a arte completa aparece): não é o atrito do `pegar` (o voo), é um respiro de "olha só": a carta assenta (senoide grave macia, ataque de 30 ms, sem corpo de batida) e o ar em volta abre.
    // A raridade só acrescenta camadas, na mesma sala: brilho (rara), glides e shimmer (ultrarara) e o mais rico (a única).
    case "apresentarComum": // discreta: o ar da carta assentando (ruído rosa em banda 700 -> 1300 Hz) e um corpo grave que desce de leve (230 -> 190 Hz)
      atrito(c, v({ dur: 0.34, ganho: 0.22, ataque: 0.07, envio: 0.3 }), "rosa", "bandpass", 700 * p, 1300 * p, 0.7);
      nota(c, v({ t: t + 0.02, dur: 0.46, ganho: 0.2, ataque: 0.035, envio: 0.35 }), "sine", 230 * p, 190 * p, 800);
      nota(c, v({ t: t + 0.07, dur: 0.4, ganho: 0.045, ataque: 0.03, envio: 0.45 }), "triangle", 587 * p, 580 * p, 1500);
      break;
    case "apresentarRara": // a comum, mais um par de sininhos que deslizam para cima (triângulo 587 -> 622, senoide 880 -> 932) e uma poeirinha de grãos agudos que assentam
      atrito(c, v({ dur: 0.36, ganho: 0.22, ataque: 0.07, envio: 0.3 }), "rosa", "bandpass", 700 * p, 1400 * p, 0.7);
      nota(c, v({ t: t + 0.02, dur: 0.5, ganho: 0.2, ataque: 0.035, envio: 0.35 }), "sine", 240 * p, 190 * p, 800);
      nota(c, v({ t: t + 0.08, dur: 0.62, ganho: 0.075, ataque: 0.02, envio: 0.55 }), "triangle", 587 * p, 622 * p, 2200);
      nota(c, v({ t: t + 0.18, dur: 0.64, ganho: 0.055, ataque: 0.02, envio: 0.6 }), "sine", 880 * p, 932 * p, 2600);
      graos(c, v({ t: t + 0.12, dur: 0.5, ganho: 0.2, envio: 0.5 }), "rosa", 3200 * p, 2000 * p, 3, 16, assenta, 0.8);
      break;
    case "apresentarUltra": // um acorde macio que sobe (senoides em 262, 330 e 392 Hz, ataque de 120 ms), dois glides de sino por cima (392 -> 523 e 659 -> 784 Hz) e o shimmer: grãos de ruído rosa numa banda que sobe de 2400 a 4400 Hz, bem curtos
      atrito(c, v({ dur: 0.5, ganho: 0.2, ataque: 0.09, envio: 0.3 }), "rosa", "bandpass", 700 * p, 1500 * p, 0.7);
      nota(c, v({ t: t + 0.02, dur: 0.8, ganho: 0.2, ataque: 0.05, envio: 0.4 }), "sine", 150 * p, 130 * p, 700);
      for (const f of [262, 330, 392]) nota(c, v({ t: t + 0.04, dur: 1.15, ganho: 0.055, ataque: 0.13, envio: 0.55 }), "sine", f * p, f * p * 1.004, 1600);
      nota(c, v({ t: t + 0.08, dur: 0.55, ganho: 0.075, ataque: 0.02, envio: 0.55 }), "sine", 392 * p, 523 * p, 2200);
      nota(c, v({ t: t + 0.22, dur: 0.7, ganho: 0.06, ataque: 0.02, envio: 0.6 }), "triangle", 659 * p, 784 * p, 2400);
      graos(c, v({ t: t + 0.1, dur: 0.85, ganho: 0.22, envio: 0.55 }), "rosa", 2400 * p, 4400 * p, 3, 30, arco, 0.7);
      break;
    case "apresentarUnica": // a mais rica, para a Mumu brilhante: a da ultrarara com uma terceira voz que sobe mais (988 -> 1319 Hz), um segundo shimmer que cai (4800 -> 2200 Hz) e um fundo grave que respira (98 -> 131 Hz, ataque de 180 ms)
      atrito(c, v({ dur: 0.55, ganho: 0.2, ataque: 0.1, envio: 0.3 }), "rosa", "bandpass", 700 * p, 1600 * p, 0.7);
      nota(c, v({ t: t + 0.02, dur: 1.2, ganho: 0.22, ataque: 0.18, envio: 0.4 }), "sine", 98 * p, 131 * p, 600);
      for (const f of [262, 330, 392, 523]) nota(c, v({ t: t + 0.04, dur: 1.4, ganho: 0.05, ataque: 0.16, envio: 0.6 }), "sine", f * p, f * p * 1.004, 1800);
      nota(c, v({ t: t + 0.08, dur: 0.6, ganho: 0.07, ataque: 0.02, envio: 0.55 }), "sine", 392 * p, 523 * p, 2200);
      nota(c, v({ t: t + 0.22, dur: 0.75, ganho: 0.06, ataque: 0.02, envio: 0.6 }), "triangle", 659 * p, 784 * p, 2400);
      nota(c, v({ t: t + 0.4, dur: 0.9, ganho: 0.045, ataque: 0.03, envio: 0.65 }), "sine", 988 * p, 1319 * p, 2800);
      graos(c, v({ t: t + 0.1, dur: 0.9, ganho: 0.22, envio: 0.55 }), "rosa", 2400 * p, 4600 * p, 3, 32, arco, 0.7);
      graos(c, v({ t: t + 0.45, dur: 0.9, ganho: 0.18, envio: 0.6 }), "rosa", 4800 * p, 2200 * p, 3, 26, arco, 0.7);
      break;
    case "moldura": // a moldura encaixa: dois sininhos de senoide + triângulo suave (784 e 1175 Hz, ataque de 12 ms, ~350 ms de cauda) e bastante reverb escuro
      nota(c, v({ dur: 0.36, ganho: 0.22, ataque: 0.012, envio: 0.55 }), "sine", 784 * p, 780 * p, 3000);
      nota(c, v({ t: t + 0.08, dur: 0.4, ganho: 0.16, ataque: 0.012, envio: 0.6 }), "triangle", 1175 * p, 1168 * p, 2400);
      break;
  }
}

/**
 * Renderiza um som sozinho, sem tocar (OfflineAudioContext): a prova mede o pico, o nível e o brilho de cada um para conferir que todos têm o mesmo nível percebido e nada estridente.
 * Só a página de prova usa isto; o app nunca.
 */
export async function renderizarSom(som: Som, pan = 0): Promise<Float32Array> {
  const taxa = 44100;
  const off = new OfflineAudioContext(2, Math.floor(taxa * 2.2), taxa);
  const bus = montarBus(off, off.destination);
  sintetizar(bus, som, pan);
  const buf = await off.startRendering();
  const e = buf.getChannelData(0), d = buf.getChannelData(1);
  const mono = new Float32Array(e.length);
  for (let i = 0; i < mono.length; i++) mono[i] = ((e[i] ?? 0) + (d[i] ?? 0)) / 2;
  return mono;
}

// ---------------------------------------------------------------- a ambiência: a "sala" em que o fichário aberto fica

/** O nível da ambiência no bus (antes do mestre): ~15 dB abaixo do nível dos sons (medido com `renderizarAmbiencia`); na ênfase ela cede (`BAIXO`) para a carta ser a protagonista. */
const NIVEL_AMBIENCIA = 0.034, BAIXO_AMBIENCIA = 0.45;
const ENTRA_AMBIENCIA = 2.4, SAI_AMBIENCIA = 1.1;

/**
 * O ruído marrom de 6 s com a emenda do laço cruzada (os últimos 0,6 s se fundem com os primeiros): sem pulsação perceptível, e o laço não estala. Gerado a 44,1 kHz qualquer que seja o contexto (o navegador reamostra, e o
 * tom de 380 Hz não muda). São ~290 mil amostras: na hora da ambiência isso era um tranco na thread da UI, então `prepararRuidoLongo` o gera em pedaços nos ociosos enquanto a abertura roda; sem ele pronto, gera na hora.
 */
const TAXA_DO_RUIDO = 44100, SEG_DO_RUIDO = 6;
let ruidoPronto: Float32Array | null = null, preparandoRuido = false;
function gerarPedacoDeRuido(bruto: Float32Array, de: number, ate: number, ultimo: number): number {
  for (let i = de; i < ate; i++) { ultimo = (ultimo + 0.02 * (Math.random() * 2 - 1)) / 1.02; bruto[i] = ultimo * 3.5; }
  return ultimo;
}
function emendarRuido(bruto: Float32Array, n: number, x: number): Float32Array {
  const d = new Float32Array(n);
  for (let i = 0; i < n; i++) d[i] = i < x ? bruto[i]! * (i / x) + bruto[n + i]! * (1 - i / x) : bruto[i]!;
  return d;
}
function prepararRuidoLongo(): void {
  if (ruidoPronto !== null || preparandoRuido) return;
  preparandoRuido = true;
  const n = Math.floor(TAXA_DO_RUIDO * SEG_DO_RUIDO), x = Math.floor(TAXA_DO_RUIDO * 0.6), bruto = new Float32Array(n + x);
  let i = 0, ultimo = 0;
  const agendar = (f: () => void): void => { if (typeof requestIdleCallback === "function") requestIdleCallback(f, { timeout: 250 }); else window.setTimeout(f, 0); };
  const passo = (): void => {
    if (ruidoPronto !== null) return; // alguém precisou antes e gerou na hora
    const fim = Math.min(bruto.length, i + 20000);
    ultimo = gerarPedacoDeRuido(bruto, i, fim, ultimo); i = fim;
    if (i < bruto.length) { agendar(passo); return; }
    ruidoPronto = emendarRuido(bruto, n, x);
  };
  agendar(passo);
}
function ruidoLongo(ctx: BaseAudioContext): AudioBuffer {
  let d = ruidoPronto;
  if (d === null) {
    const n = Math.floor(TAXA_DO_RUIDO * SEG_DO_RUIDO), x = Math.floor(TAXA_DO_RUIDO * 0.6), bruto = new Float32Array(n + x);
    gerarPedacoDeRuido(bruto, 0, bruto.length, 0);
    d = ruidoPronto = emendarRuido(bruto, n, x);
  }
  const buf = ctx.createBuffer(1, d.length, TAXA_DO_RUIDO);
  buf.copyToChannel(d as Float32Array<ArrayBuffer>, 0);
  return buf;
}

interface Ambiencia { readonly saida: GainNode; readonly fontes: AudioScheduledSourceNode[]; nivel: number }

/**
 * A cama sonora: tom de sala (ruído marrom em passa-baixas de 380 Hz que respira devagar, ~16 s) e um pad muito suave de quatro senoides (F, A, C e E: um Fmaj7 aberto, sem melodia) cada uma com a sua respiração lenta
 * (períodos de 13, 17, 23 e 29 s: nunca se alinham, então não há laço perceptível) por um passa-baixas de 650 Hz que também deriva. Entra no MESMO bus dos outros sons (mesma sala, mesmo compressor: cada som a abaixa um pouco).
 */
function montarAmbiencia(c: ContextoDeSom, t: number, nivel: number): Ambiencia {
  const { ctx } = c;
  const fontes: AudioScheduledSourceNode[] = [];
  const saida = ctx.createGain(); saida.gain.setValueAtTime(0, t); saida.gain.setTargetAtTime(nivel, t, ENTRA_AMBIENCIA / 3);
  const pan = ctx.createStereoPanner(); pan.pan.value = 0;
  saida.connect(pan); pan.connect(c.entrada);
  const envio = ctx.createGain(); envio.gain.value = 0.18; pan.connect(envio); envio.connect(c.envio);
  const lfo = (freq: number, fase: number, profundidade: number, alvo: AudioParam): void => {
    const o = ctx.createOscillator(); o.type = "sine"; o.frequency.value = freq;
    const g = ctx.createGain(); g.gain.value = profundidade;
    o.connect(g); g.connect(alvo); o.start(t + fase); fontes.push(o);
  };
  // o tom da sala
  const ruido = ctx.createBufferSource(); ruido.buffer = ruidoLongo(ctx); ruido.loop = true;
  const sala = ctx.createBiquadFilter(); sala.type = "lowpass"; sala.frequency.value = 380; sala.Q.value = 0.5;
  const respiro = ctx.createGain(); respiro.gain.value = 0.55;
  ruido.connect(sala); sala.connect(respiro); respiro.connect(saida);
  lfo(0.062, 0, 0.22, respiro.gain);
  ruido.start(t, Math.random() * 3); fontes.push(ruido);
  // o pad
  const brando = ctx.createBiquadFilter(); brando.type = "lowpass"; brando.frequency.value = 650; brando.Q.value = 0.4;
  lfo(0.031, 3, 120, brando.frequency);
  const pad = ctx.createGain(); pad.gain.value = 0.2;
  brando.connect(pad); pad.connect(saida);
  [[174.61, 0.077], [220, 0.058], [261.63, 0.043], [329.63, 0.034]].forEach(([f, periodo], k) => {
    for (const cents of [-5, 5]) {
      const o = ctx.createOscillator(); o.type = "sine"; o.frequency.value = f!; o.detune.value = cents;
      const g = ctx.createGain(); g.gain.value = 0.3;
      o.connect(g); g.connect(brando);
      lfo(periodo!, k * 1.7, 0.22, g.gain); // cada voz respira no seu passo
      o.start(t); fontes.push(o);
    }
  });
  return { saida, fontes, nivel };
}

/** A ambiência já em regime, sem tocar (OfflineAudioContext): a prova mede o nível dela (o fade de entrada, 2,4 s, fica de fora). */
export async function renderizarAmbiencia(): Promise<Float32Array> {
  const taxa = 44100;
  const off = new OfflineAudioContext(2, Math.floor(taxa * 9), taxa);
  const bus = montarBus(off, off.destination);
  montarAmbiencia(bus, 0, NIVEL_AMBIENCIA);
  const buf = await off.startRendering();
  const e = buf.getChannelData(0), d = buf.getChannelData(1), ini = Math.floor(taxa * 5);
  const mono = new Float32Array(e.length - ini);
  for (let i = 0; i < mono.length; i++) mono[i] = ((e[ini + i] ?? 0) + (d[ini + i] ?? 0)) / 2;
  return mono;
}

export interface ControleDeSom {
  /** A ambiência do fichário aberto: `quer` liga (com fade) ou desliga (com fade), `baixo` a abaixa (a carta em ênfase) e `leve` cala como os outros sons (modo leve, sem permissão, movimento reduzido). Idempotente: a tela pode chamar a cada desenho. */
  ambiente(quer: boolean, baixo: boolean, leve: boolean | (() => boolean), calma?: boolean): void;
  /** Toca o som, se ligado, fora do modo leve e sem rajada. `pan` (opcional, de -0,35 a 0,35: veja `panDaPosicao`) põe o som do lado da carta ou da página. */
  tocar(som: Som, leve: boolean, pan?: number): void;
  readonly ligado: boolean;
  definir(ligar: boolean): void;
  /** Toca o som sem olhar a preferência, o modo leve nem o limitador: só a página de prova dos sons usa. */
  provar(som: Som, pan?: number): void;
  /** Prepara o áudio (contexto, ruídos e sala) sem tocar nada, para o primeiro som sair na hora. Nada acontece se o som está desligado, em modo leve (`leve`) ou com a página escondida. */
  aquecer(leve: boolean): void;
  /** O app mandou calar o som (a live começou): a ambiência some em 0,25 s, sem o fade longo de sempre, e nada novo agenda. O próximo `ambiente` decide se volta. */
  calarJa(): void;
  /** A carta fechou: fecha o contexto (o próximo som cria outro). */
  encerrar(): void;
}

/** Desliga a ambiência com fade (`rapido`: 0,25 s, ao sair da tela) e solta os osciladores depois dele; o contexto volta a fechar sozinho 8 s depois. */
function pararAmbiencia(rapido = false): void {
  const a = ambiencia;
  if (a === null) return;
  ambiencia = null;
  const c = contexto;
  const dur = rapido ? 0.25 : SAI_AMBIENCIA;
  if (c !== null) {
    try { const t = c.ctx.currentTime; a.saida.gain.cancelScheduledValues(t); a.saida.gain.setValueAtTime(a.saida.gain.value, t); a.saida.gain.setTargetAtTime(0, t, dur / 4); } catch { /* contexto já fechado */ }
  }
  window.setTimeout(() => {
    for (const f of a.fontes) { try { f.stop(); } catch { /* já parou ou o contexto fechou */ } }
    try { a.saida.disconnect(); } catch { /* idem */ }
    if (contexto !== null && ambiencia === null) agendarFechamento(contexto, document.hidden ? FECHAR_ESCONDIDA : OCIOSO_DO_CONTEXTO);
  }, dur * 1000 + 150);
}

const ATRASO_DA_AMBIENCIA = 900;
let esperaDaAmbiencia = 0;
const deveTocarAmbiencia = (): boolean => pedidoDeAmbiencia.quer && podeTocar(ligado, leveDoPedido(), typeof document !== "undefined" && document.hidden);
const CALMA_AMBIENCIA = 0.12; // a carta tem um som próprio tocando (a abertura, o ambiente da única): a cama do fichário quase some, para não somar duas camas
const nivelDaAmbiencia = (): number => (pedidoDeAmbiencia.calma ? NIVEL_AMBIENCIA * CALMA_AMBIENCIA : pedidoDeAmbiencia.baixo ? NIVEL_AMBIENCIA * BAIXO_AMBIENCIA : NIVEL_AMBIENCIA);
const repetirPedido = (): void => sons.ambiente(pedidoDeAmbiencia.quer, pedidoDeAmbiencia.baixo, pedidoDeAmbiencia.leve, pedidoDeAmbiencia.calma);
/** A página escondeu: cala a ambiência (repetirPedido) e fecha o contexto logo, em vez de esperar os 8 s ociosos (o app tenta suspender o WebView2 aos 5 s). */
function aoMudarAVisibilidade(): void {
  repetirPedido();
  if (typeof document !== "undefined" && document.hidden && contexto !== null && ambiencia === null) agendarFechamento(contexto, FECHAR_ESCONDIDA);
}
function iniciarAmbiencia(): void {
  if (ambiencia !== null || !deveTocarAmbiencia()) return;
  const c = criarContexto();
  if (c === null) return;
  window.clearTimeout(suspender);
  if (c.ctx.state !== "running") void c.ctx.resume().catch(() => { /* sem gesto: o próximo aquecer tenta de novo */ });
  try { ambiencia = montarAmbiencia(c, c.ctx.currentTime, nivelDaAmbiencia()); } catch { ambiencia = null; /* sem ambiência é melhor que erro */ }
}

export const sons: ControleDeSom = {
  ambiente(quer, baixo, leve, calma = false) {
    pedidoDeAmbiencia = { quer, baixo, leve, calma };
    if (!ouvindoVisibilidade && typeof document !== "undefined") { // a página escondida cala a ambiência e ela volta quando a página volta
      ouvindoVisibilidade = true;
      document.addEventListener("visibilitychange", aoMudarAVisibilidade);
    }
    if (ambiencia !== null && contexto === null) ambiencia = null; // o contexto fechou por fora
    if (!deveTocarAmbiencia()) { window.clearTimeout(esperaDaAmbiencia); esperaDaAmbiencia = 0; pararAmbiencia(); return; }
    const nivel = nivelDaAmbiencia();
    if (ambiencia !== null) {
      if (ambiencia.nivel !== nivel && contexto !== null) { ambiencia.nivel = nivel; ambiencia.saida.gain.setTargetAtTime(nivel, contexto.ctx.currentTime, 0.5); }
      return;
    }
    // criar o áudio custa (o contexto, a sala e o ruído): só depois da abertura (a capa e as folhas não esperam por isso); a ambiência entra devagar de qualquer jeito
    if (esperaDaAmbiencia === 0) prepararRuidoLongo();
    if (esperaDaAmbiencia === 0) esperaDaAmbiencia = window.setTimeout(() => { esperaDaAmbiencia = 0; iniciarAmbiencia(); }, ATRASO_DA_AMBIENCIA);
  },
  tocar(som, leve, pan = 0) {
    if (!podeTocar(ligado, leve, typeof document !== "undefined" && document.hidden)) return;
    if (!permite(som, performance.now())) return;
    sons.provar(som, pan);
  },
  provar(som, pan = 0) {
    const c = criarContexto();
    if (c === null) return;
    window.clearTimeout(suspender);
    const tocarAgora = (): void => { try { sintetizar(c, som, pan, c.ctx.currentTime); } catch { /* sem som é melhor que erro */ } };
    if (c.ctx.state === "running") tocarAgora();
    else void c.ctx.resume().then(tocarAgora, () => { /* o navegador recusou (sem gesto): fica mudo */ });
    agendarFechamento(c);
  },
  aquecer(leve) {
    // o primeiro som custava ~400 ms (criar o contexto, os ruídos e a sala, e retomar): feito antes, no gesto que o anuncia (apertar no objeto fechado, no bolso, na carta; o hover não acorda o áudio), sem tocar nada
    if (!podeTocar(ligado, leve, typeof document !== "undefined" && document.hidden)) return;
    const c = criarContexto();
    if (c === null) return;
    if (c.ctx.state !== "running") void c.ctx.resume().catch(() => { /* sem gesto: o som de verdade tenta de novo */ });
    agendarFechamento(c);
    if (ambiencia === null && pedidoDeAmbiencia.quer) repetirPedido(); // o fichário abriu sem gesto (o navegador não deixou): no primeiro gesto a ambiência entra
  },
  calarJa() { window.clearTimeout(esperaDaAmbiencia); esperaDaAmbiencia = 0; pararAmbiencia(true); },
  get ligado() { return ligado; },
  definir(ligar) { ligado = ligar; gravarPreferencia(armazemLocal(), ligar); repetirPedido(); },
  encerrar() {
    window.clearTimeout(suspender);
    if (ouvindoVisibilidade && typeof document !== "undefined") { document.removeEventListener("visibilitychange", aoMudarAVisibilidade); ouvindoVisibilidade = false; }
    pedidoDeAmbiencia = { quer: false, baixo: false, leve: true, calma: false };
    window.clearTimeout(esperaDaAmbiencia); esperaDaAmbiencia = 0;
    if (ambiencia !== null && contexto !== null) { // sair da tela: a ambiência some em 0,25 s (sem corte) e só então o áudio fecha
      const c = contexto; pararAmbiencia(true); contexto = null;
      window.setTimeout(() => { void c.ctx.close().catch(() => { /* já fechado */ }); }, 450);
      return;
    }
    if (contexto !== null) { const c = contexto; contexto = null; void c.ctx.close().catch(() => { /* já fechado */ }); }
  },
};

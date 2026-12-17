// A página de prova dos sons (só no servidor de prova: `?tela=fichario&sons=1`; o app nunca a monta): um botão para cada som do fichário e da carta, para ouvir cada um isolado, com o pan.
// `window.__sons` entrega a medição (OfflineAudioContext, sem tocar) que o conferir-fichario usa para checar o nível, o pico e o brilho de cada som.
import { proximidadeDoBuracoNegro } from "./buraco-negro-modelo";
import { carregarSom } from "./carta-motor";
import { el } from "./dom";
import { renderizarAmbiencia, renderizarSom, sons, TODOS_OS_SONS, type Som } from "./fichario-sfx";

export interface MedidaDoSom { readonly pico: number; readonly rms: number; readonly brilho: number; readonly sub: number }

/** Pico, nível (RMS dos trechos com som), parte da energia acima de ~6 kHz (brilho) e abaixo de ~80 Hz (sub), por diferenças de primeira ordem (barato e suficiente para a prova). */
export function medir(amostras: Float32Array, taxa = 44100): MedidaDoSom {
  let pico = 0, soma = 0, n = 0, alta = 0, baixa = 0, total = 0, lp80 = 0;
  const a80 = 1 - Math.exp((-2 * Math.PI * 80) / taxa);
  let ant = 0;
  for (const x of amostras) {
    const ax = Math.abs(x);
    if (ax > pico) pico = ax;
    if (ax > 0.0005) { soma += x * x; n++; }
    const diff = x - ant; ant = x; // realça o agudo (acima de ~6 kHz pesa quase tudo)
    alta += diff * diff; total += x * x;
    lp80 += (x - lp80) * a80; baixa += lp80 * lp80;
  }
  return { pico, rms: n > 0 ? Math.sqrt(soma / n) : 0, brilho: total > 0 ? alta / (total * 4) : 0, sub: total > 0 ? baixa / total : 0 };
}

const media = (e: Float32Array, d: Float32Array): Float32Array => { const m = new Float32Array(e.length); for (let i = 0; i < m.length; i++) m[i] = ((e[i] ?? 0) + (d[i] ?? 0)) / 2; return m; };
/** RMS (dos trechos com som) e pico de `[de, ate)` segundos. */
const trecho = (x: Float32Array, taxa: number, de: number, ate: number): MedidaDoSom => medir(x.subarray(Math.floor(de * taxa), Math.floor(ate * taxa)), taxa);
/** RMS simples (todas as amostras, sem o corte dos trechos mudos de `medir`) de `[de, ate)` segundos. */
function rmsPlano(x: Float32Array, taxa: number, de: number, ate: number): number {
  let s = 0; const a = Math.floor(de * taxa), b = Math.floor(ate * taxa);
  for (let i = a; i < b; i++) s += (x[i] ?? 0) ** 2;
  return Math.sqrt(s / Math.max(1, b - a));
}
/** Energia acima de ~`fc` Hz (passa-altas de uma polo) de `[de, ate)` segundos: onde o grão de luz mora e o hum não. */
function energiaAcima(x: Float32Array, taxa: number, fc: number, de: number, ate: number): number {
  const k = Math.exp((-2 * Math.PI * fc) / taxa); let lp = 0, s = 0;
  for (let i = Math.floor(de * taxa); i < Math.floor(ate * taxa); i++) { const v = x[i] ?? 0; lp = k * lp + (1 - k) * v; s += (v - lp) ** 2; }
  return s;
}
/** Largura estéreo: energia do lado (E - D) sobre a energia total, no trecho. */
function largura(e: Float32Array, d: Float32Array, taxa: number, de: number, ate: number): number {
  let lado = 0, tudo = 0;
  for (let i = Math.floor(de * taxa); i < Math.floor(ate * taxa); i++) { const a = e[i] ?? 0, b = d[i] ?? 0; lado += (a - b) * (a - b); tudo += a * a + b * b; }
  return tudo > 0 ? lado / (2 * tudo) : 0;
}

/**
 * A medição offline do buraco negro da Mumu brilhante (sem tocar): a cama sozinha, a cama com o buraco, o buraco sozinho, o ponteiro em cima dele, uma sucção e o silêncio sem nada ligado.
 * Os níveis são os da saída (já com o mixer da revelação, teto 0,22). Os trechos de regime ignoram os primeiros 10 s (a entrada, de 4 a 5 s, e a primeira nuvem).
 */
async function medirBuracoNegro(): Promise<unknown> {
  const s = await carregarSom();
  if (s === null || s.renderizarParaProva === undefined) return null;
  const seg = 40, taxa = 44100, r = s.renderizarParaProva.bind(s);
  const cama = await r(seg, { buraco: false });
  const junto = await r(seg, {});
  const buraco = await r(seg, { cama: false });
  const nada = await r(6, { cama: false, buraco: false });
  const perto = await r(seg, { cama: false, perto: [[0, 0], [20, 0], [21, 1]] }); // longe até 20 s, em cima depois
  const instantes = [10, 18, 26, 34], puxada = await r(seg, { cama: false, puxar: instantes.map((i): [number, number] => [i, 1]) }); // quatro sucções: o pulso da poeira (0,15 Hz) varia o nível, a média tira isso
  const grao = await r(seg, { cama: false, graos: [20] });
  const m = (x: { esq: Float32Array; dir: Float32Array }, de: number, ate: number): MedidaDoSom => trecho(media(x.esq, x.dir), taxa, de, ate);
  const regime = (x: { esq: Float32Array; dir: Float32Array }): MedidaDoSom => m(x, 12, seg);
  const monoPuxada = media(puxada.esq, puxada.dir), pm = (de: number, ate: number): number => rmsPlano(monoPuxada, taxa, de, ate);
  const monoGrao = media(grao.esq, grao.dir);
  const c = regime(cama), j = regime(junto), b = regime(buraco);
  const dB = (a: number, ref: number): number => 20 * Math.log10(Math.max(a, 1e-9) / Math.max(ref, 1e-9));
  const picoDe = (x: { esq: Float32Array; dir: Float32Array }): number => { let p = 0; for (const a of [x.esq, x.dir]) for (const v of a) if (Math.abs(v) > p) p = Math.abs(v); return p; };
  // a respiração: o nível do buraco segue a cama (a prova usa uma curva senoidal de ~19 s; compara o RMS no pico e no vale dela)
  const janela = (x: { esq: Float32Array; dir: Float32Array }, de: number): number => m(x, de, de + 2).rms;
  return {
    taxa,
    cama: c, junto: j, buraco: b,
    buracoSobCamaDb: dB(b.rms, c.rms), somaSobreCamaDb: dB(j.rms, c.rms),
    picoCama: picoDe(cama), picoJunto: picoDe(junto), picoBuraco: picoDe(buraco),
    silencio: picoDe(nada),
    respiracao: { vale: janela(buraco, 13.1), pico: janela(buraco, 22.6) },
    pertoLonge: m(perto, 14, 19.5), pertoEmCima: m(perto, 24, 30),
    larguraLonge: largura(perto.esq, perto.dir, taxa, 14, 19.5), larguraEmCima: largura(perto.esq, perto.dir, taxa, 24, 30),
    puxada: {
      durante: instantes.reduce((a, i) => a + pm(i + 0.05, i + 0.45) / pm(i - 1.5, i - 0.05), 0) / instantes.length,
      depois: instantes.reduce((a, i) => a + pm(i + 3, i + 4) / pm(i + 0.05, i + 0.45), 0) / instantes.length,
    },
    graoAntes: energiaAcima(monoGrao, taxa, 1100, 18, 19.5), grao: energiaAcima(monoGrao, taxa, 1100, 20.02, 20.6),
  };
}

/**
 * Ouvir o buraco negro da Mumu brilhante ao vivo, com a cama dela ("nuvens passando"): liga, mexe o mouse sobre o alvo (no meio dele fica o buraco: quanto mais perto, mais o som se aproxima;
 * parado o mouse, volta devagar), "Puxar" imita outro som da carta tocando, "Grão agora" não espera os 20 a 45 s. O som sai do mesmo `revelacao-som.js` do app (teto 0,22, mesmo mixer).
 */
function blocoDoBuracoNegro(): HTMLElement {
  const bloco = el("section", "buraco-negro-prova", undefined, [el("h2", "", "Buraco negro da Mumu brilhante (cama + buraco, ao vivo)")]);
  bloco.style.cssText = "margin-top:28px";
  const linha = el("div", "linha-de-som"); linha.style.cssText = "display:flex;gap:8px;align-items:center;margin:8px 0";
  const alvo = el("div", "alvo-buraco-negro", "mexa o mouse aqui"); // o buraco fica no centro (0,5; 0,52)
  alvo.style.cssText = "width:300px;height:420px;border:1px solid #888;border-radius:10px;position:relative;display:flex;align-items:center;justify-content:center;opacity:.8;margin:10px 0";
  const botao = (rotulo: string, aoClicar: (s: Awaited<ReturnType<typeof carregarSom>>) => void): void => {
    const b = el("button", "botao", rotulo) as HTMLButtonElement; b.type = "button"; b.dataset["bn"] = rotulo;
    b.addEventListener("click", () => { void carregarSom().then((s) => { if (s !== null) aoClicar(s); }); });
    linha.append(b);
  };
  botao("Ligar cama + buraco", (s) => { s?.ambiente(0.2); s?.buracoNegro?.(0.2); });
  botao("Puxar", (s) => s?.buracoNegroPuxa?.(1));
  botao("Grão agora", (s) => s?.buracoNegroGrao?.());
  botao("Parar", (s) => s?.parar());
  alvo.addEventListener("pointermove", (e) => {
    const r = alvo.getBoundingClientRect();
    void carregarSom().then((s) => s?.buracoNegroPerto?.(proximidadeDoBuracoNegro(e.clientX, e.clientY, { cx: r.left + r.width / 2, cy: r.top + r.height / 2, w: r.width, h: r.height })));
  });
  bloco.append(linha, alvo);
  return bloco;
}

export function montarProvaDeSons(raiz: HTMLElement): void {
  raiz.replaceChildren();
  const pagina = el("main", "prova-de-sons", undefined, [el("h1", "", "Sons do fichário e da carta")]);
  pagina.style.cssText = "display:block;max-width:900px;margin:32px auto;padding:0 24px"; // a classe `pagina` da casca é grade: aqui as linhas de som se sobrepunham
  pagina.append(el("p", "t-apoio", "Cada botão toca o som sozinho (sem olhar a preferência nem o modo leve). Os da direita e da esquerda mostram o pan sutil."));
  for (const som of TODOS_OS_SONS) {
    const linha = el("div", "linha-de-som");
    linha.style.cssText = "display:flex;gap:8px;align-items:center;margin:8px 0";
    linha.append(el("strong", "", som));
    for (const [rotulo, pan] of [["esquerda", -0.3], ["centro", 0], ["direita", 0.3]] as const) {
      const b = el("button", "botao", rotulo) as HTMLButtonElement;
      b.type = "button"; b.dataset["som"] = som; b.dataset["pan"] = String(pan);
      b.addEventListener("click", () => sons.provar(som, pan));
      linha.append(b);
    }
    pagina.append(linha);
  }
  pagina.append(blocoDoBuracoNegro());
  raiz.append(pagina);
  (window as unknown as { __sons: unknown }).__sons = {
    medirBuracoNegro,
    medir: async (som: Som): Promise<MedidaDoSom> => medir(await renderizarSom(som)),
    /** O som renderizado como PCM de 16 bits (base64, 44,1 kHz, mono), para a prova gravar um WAV e alguém poder ouvir. */
    renderizar: async (som: Som): Promise<string> => {
      const x = await renderizarSom(som);
      const bytes = new Uint8Array(x.length * 2);
      const v = new DataView(bytes.buffer);
      x.forEach((a, i) => v.setInt16(i * 2, Math.max(-1, Math.min(1, a * 3)) * 32767, true)); // o bus é baixo de propósito (mestre 0,5): o WAV leva ganho para dar para ouvir
      let s = "";
      for (let i = 0; i < bytes.length; i += 8192) s += String.fromCharCode(...bytes.subarray(i, i + 8192));
      return btoa(s);
    },
    /** A ambiência em regime (sem o fade de entrada): fica bem abaixo dos sons, sem pico e sem brilho. */
    medirAmbiencia: async (): Promise<MedidaDoSom> => medir(await renderizarAmbiencia()),
    todos: TODOS_OS_SONS,
  };
}

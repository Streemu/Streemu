// Conversor de imagem dos emotes (spec 061, 6.1; plano 061, 3.5). Módulo ES sem dependência: o painel usa, e o app (web/) leva uma cópia igual, conferida byte a byte.
// Duas metades: a pura (bytes, tempo, nomes, PNG com paleta), que roda e é testada no Node, e a que desenha em canvas (`decodificar` e `converter`), só no navegador.
// O original nunca sai do aparelho: daqui saem só os PNG finais.

export const LADO = 192;
export const LADO_PEQUENO = 96;
/** Teto de cada parte, em bytes (spec 6.1). */
export const TETOS = Object.freeze({ g: 96 * 1024, p: 32 * 1024, ga: 512 * 1024, pa: 160 * 1024 });
export const LIMITES = Object.freeze({ bytes: 25 * 1024 * 1024, pixels: 50_000_000, quadros: 30, msMin: 33, msMax: 200, duracaoMax: 6000 });
export const NOME_VALIDO = /^[a-z][a-z0-9_]{1,19}$/;
export const FRASES = Object.freeze({
  formato: "Use uma imagem PNG, JPEG, GIF ou WebP.",
  grande: "Arquivo grande demais. Use um de até 25 MB.",
  pixels: "Imagem grande demais. Reduza para até 7000 × 7000 pixels.",
  longa: "Esta animação é longa demais. Tente uma com até 3 segundos.",
  nao_abre: "Não foi possível abrir esta imagem. Salve de novo ou use outra.",
  nao_cabe: "Esta imagem não cabe no limite. Tente uma mais simples ou mais curta.",
  vazia: "Esta imagem é toda transparente. Use uma com um desenho visível.",
});

/** Erro que a tela mostra como veio; `codigo` é uma chave de `FRASES`. */
export class ErroDeImagem extends Error {
  /** @param {keyof typeof FRASES} codigo */
  constructor(codigo) {
    super(FRASES[codigo]);
    this.name = "ErroDeImagem";
    this.codigo = codigo;
  }
}

/** @typedef {"g"|"p"|"ga"|"pa"} Parte */
/** @typedef {"caber"|"preencher"} Ajuste */
/** @typedef {{g: Uint8Array, p: Uint8Array, ga?: Uint8Array, pa?: Uint8Array, quadros: number, ms: number, cores: number}} Partes  `quadros` é 1 e `ms` é 0 quando parado. */
/** @typedef {{x: number, y: number, largura: number, altura: number}} Caixa */

const limitar = (n, min, max) => Math.min(max, Math.max(min, n));
const ceder = () => new Promise((ok) => setTimeout(ok, 0)); // devolve a vez à tela entre os passos pesados

// ------------------------------------------------------------------ nome

/** Nome sugerido a partir do arquivo: minúsculo, sem acento, no formato de `NOME_VALIDO`. @param {string} arquivo */
export function sugerirNome(arquivo) {
  const base = String(arquivo).replace(/^.*[\\/]/, "").replace(/\.[a-z0-9]{1,5}$/i, "")
    .replace(/^emote-/i, "").replace(/(-anim)?(-pequeno)?$/i, "");
  const limpo = base.normalize("NFD").replace(/\p{M}/gu, "").toLowerCase()
    .replace(/[^a-z0-9_]+/g, "_").replace(/_+/g, "_").replace(/^[^a-z]+/, "").slice(0, 20).replace(/_+$/, "");
  return NOME_VALIDO.test(limpo) ? limpo : "emote";
}

/** A frase do erro, ou null quando o nome serve. @param {string} nome @param {Iterable<string>} [usados] */
export function validarNome(nome, usados) {
  if (!nome) return "Dê um nome ao emote.";
  if (/^[^a-z]/.test(nome)) return "Comece com uma letra minúscula.";
  if (/[^a-z0-9_]/.test(nome)) return "Use só letras minúsculas sem acento, números e _.";
  if (nome.length < 2 || nome.length > 20) return "Use de 2 a 20 caracteres.";
  if (usados && new Set(usados).has(nome)) return "Já existe um emote com esse nome.";
  return null;
}

// ------------------------------------------------------------------ cabeçalhos (antes de decodificar)

const ascii = (b, i, n) => String.fromCharCode(...b.subarray(i, i + n));
const u16le = (b, i) => b[i] | (b[i + 1] << 8);
const u24le = (b, i) => b[i] | (b[i + 1] << 8) | (b[i + 2] << 16);
const u16be = (b, i) => (b[i] << 8) | b[i + 1];
const u32be = (b, i) => ((b[i] << 24) | (b[i + 1] << 16) | (b[i + 2] << 8) | b[i + 3]) >>> 0;
const ASSINATURA_PNG = [137, 80, 78, 71, 13, 10, 26, 10];

/**
 * Cabeçalho de um PNG: medidas, profundidade, tipo de cor, se é APNG e se há bytes depois do fim. Null quando não é um PNG inteiro.
 * @param {Uint8Array} b
 */
export function lerCabecalhoPng(b) {
  if (b.length < 45 || ASSINATURA_PNG.some((v, i) => b[i] !== v) || u32be(b, 8) !== 13 || ascii(b, 12, 4) !== "IHDR") return null;
  const cabecalho = { largura: u32be(b, 16), altura: u32be(b, 20), bits: b[24], cor: b[25], animado: false, sobra: 0 };
  for (let i = 8; i + 12 <= b.length;) {
    const tamanho = u32be(b, i), tipo = ascii(b, i + 4, 4);
    if (i + 12 + tamanho > b.length) return null;
    if (tipo === "acTL") cabecalho.animado = true;
    i += 12 + tamanho;
    if (tipo === "IEND") { cabecalho.sobra = b.length - i; return cabecalho; }
  }
  return null;
}

/** Tem mais de um quadro? Anda pelos blocos do GIF sem decodificar nada. */
function gifAnimado(b) {
  let i = 13 + (b[10] & 0x80 ? 3 * (2 << (b[10] & 7)) : 0), quadros = 0;
  const pularSubblocos = () => { while (i < b.length && b[i] !== 0) i += b[i] + 1; i++; };
  while (i < b.length) {
    if (b[i] === 0x21) { i += 2; pularSubblocos(); }
    else if (b[i] === 0x2c) {
      if (++quadros > 1) return true;
      const flags = b[i + 9];
      i += 10 + (flags & 0x80 ? 3 * (2 << (flags & 7)) : 0) + 1;
      pularSubblocos();
    } else break;
  }
  return false;
}

/**
 * Tipo, medidas e se é animado, só pelos bytes. Null para o que não é PNG, JPEG, GIF ou WebP.
 * @param {Uint8Array} b
 * @returns {{tipo: "png"|"jpeg"|"gif"|"webp", largura: number, altura: number, animado: boolean} | null}
 */
export function lerCabecalhoImagem(b) {
  if (b.length < 16) return null;
  const png = lerCabecalhoPng(b);
  if (png) return { tipo: "png", largura: png.largura, altura: png.altura, animado: png.animado };
  if (ascii(b, 0, 6) === "GIF87a" || ascii(b, 0, 6) === "GIF89a") return { tipo: "gif", largura: u16le(b, 6), altura: u16le(b, 8), animado: gifAnimado(b) };
  if (ascii(b, 0, 4) === "RIFF" && ascii(b, 8, 4) === "WEBP" && b.length >= 30) {
    const forma = ascii(b, 12, 4);
    if (forma === "VP8X") return { tipo: "webp", largura: u24le(b, 24) + 1, altura: u24le(b, 27) + 1, animado: Boolean(b[20] & 2) };
    if (forma === "VP8 ") return { tipo: "webp", largura: u16le(b, 26) & 0x3fff, altura: u16le(b, 28) & 0x3fff, animado: false };
    if (forma === "VP8L") return { tipo: "webp", largura: 1 + (((b[22] & 0x3f) << 8) | b[21]), altura: 1 + (((b[24] & 0x0f) << 10) | (b[23] << 2) | (b[22] >> 6)), animado: false };
    return null;
  }
  if (b[0] === 0xff && b[1] === 0xd8) {
    for (let i = 2; i + 9 < b.length;) {
      if (b[i] !== 0xff) return null;
      const marca = b[i + 1];
      if (marca === 0xff) { i++; continue; }
      // SOF0..SOF15, menos DHT (c4), JPG (c8) e DAC (cc)
      if (marca >= 0xc0 && marca <= 0xcf && marca !== 0xc4 && marca !== 0xc8 && marca !== 0xcc) return { tipo: "jpeg", largura: u16be(b, i + 7), altura: u16be(b, i + 5), animado: false };
      i += marca >= 0xd0 && marca <= 0xd9 ? 2 : 2 + u16be(b, i + 2);
    }
  }
  return null;
}

/**
 * Confere uma parte já pronta (a tira da casa, que sobe sem conversão): PNG, medidas exatas, sem APNG, sem sobra e dentro do teto.
 * @param {Uint8Array} bytes @param {Parte} parte @param {string} [nome] nome do arquivo para a frase
 * @returns {{texto: string | null, quadros: number}} `quadros` só vale para `ga` e `pa`.
 */
export function conferirParte(bytes, parte, nome = parte) {
  const lado = parte === "g" || parte === "ga" ? LADO : LADO_PEQUENO;
  const tira = parte === "ga" || parte === "pa";
  const c = lerCabecalhoPng(bytes);
  const falha = (texto) => ({ texto: `${nome}: ${texto}`, quadros: 0 });
  if (!c) return falha("não é um PNG inteiro.");
  if (c.animado) return falha("é um PNG animado. Use a tira com os quadros lado a lado.");
  if (c.sobra) return falha("tem dados depois do fim do PNG.");
  const quadros = c.largura / lado;
  if (c.altura !== lado || (tira ? !Number.isInteger(quadros) || quadros < 2 || quadros > LIMITES.quadros : c.largura !== lado)) {
    return falha(tira ? `a tira precisa ter ${lado} px de altura e de 2 a 30 quadros de ${lado} px (veio ${c.largura} × ${c.altura}).` : `precisa ser ${lado} × ${lado} (veio ${c.largura} × ${c.altura}).`);
  }
  if (bytes.length > TETOS[parte]) return falha(`passa de ${TETOS[parte] / 1024} KB.`);
  return { texto: null, quadros: tira ? quadros : 1 };
}

// ------------------------------------------------------------------ tempo

/**
 * Reamostra o tempo em quadros iguais, sem mudar a velocidade: `ms` entre 33 e 200 e no máximo 30 quadros.
 * @param {number[]} duracoes duração de cada quadro de origem, em ms
 * @returns {{quadros: number, ms: number, indices: number[]}} `indices`: qual quadro de origem entra em cada quadro de saída.
 * @throws {ErroDeImagem} `longa` acima de 6 s.
 */
export function planejarTempo(duracoes) {
  if (duracoes.length < 2) return { quadros: 1, ms: 0, indices: [0] };
  const d = duracoes.map((x) => (x > 10 ? x : 100)); // 0 a 10 ms vale 100 ms, como os navegadores tocam o GIF
  const total = d.reduce((a, b) => a + b, 0);
  if (total > LIMITES.duracaoMax) throw new ErroDeImagem("longa");
  const medio = limitar(Math.round(total / d.length), LIMITES.msMin, LIMITES.msMax);
  const quadros = limitar(Math.round(total / medio), 2, LIMITES.quadros);
  const ms = limitar(Math.round(total / quadros), LIMITES.msMin, LIMITES.msMax);
  const indices = [];
  for (let k = 0, i = 0, fim = d[0]; k < quadros; k++) {
    const meio = ((k + 0.5) * total) / quadros;
    while (meio >= fim && i < d.length - 1) fim += d[++i];
    indices.push(i);
  }
  return { quadros, ms, indices };
}

// ------------------------------------------------------------------ geometria e quadros

/**
 * De onde cortar e onde desenhar para caber num quadrado: `caber` mostra tudo com margem transparente; `preencher` corta no centro.
 * @param {number} largura @param {number} altura @param {number} lado @param {Ajuste} [ajuste]
 */
export function enquadrar(largura, altura, lado, ajuste = "caber") {
  if (ajuste === "preencher") {
    const menor = Math.min(largura, altura);
    return { sx: (largura - menor) / 2, sy: (altura - menor) / 2, sw: menor, sh: menor, dx: 0, dy: 0, dw: lado, dh: lado };
  }
  const escala = lado / Math.max(largura, altura);
  const dw = Math.max(1, Math.round(largura * escala)), dh = Math.max(1, Math.round(altura * escala));
  return { sx: 0, sy: 0, sw: largura, sh: altura, dx: Math.floor((lado - dw) / 2), dy: Math.floor((lado - dh) / 2), dw, dh };
}

/**
 * A caixa do que se vê em TODOS os quadros juntos: uma só para a animação inteira, para nada tremer. Alfa até `vazio` não conta.
 * @param {Iterable<ArrayLike<number>>} quadros RGBA @param {number} largura @param {number} altura @param {number} [vazio]
 * @returns {Caixa | null} null quando é tudo transparente.
 */
export function caixaVisivel(quadros, largura, altura, vazio = 8) {
  let x0 = largura, y0 = altura, x1 = -1, y1 = -1;
  for (const q of quadros) {
    for (let y = 0; y < altura; y++) {
      for (let x = 0; x < largura; x++) {
        if (q[(y * largura + x) * 4 + 3] <= vazio) continue;
        if (x < x0) x0 = x;
        if (x > x1) x1 = x;
        if (y < y0) y0 = y;
        if (y > y1) y1 = y;
      }
    }
  }
  return x1 < 0 ? null : { x: x0, y: y0, largura: x1 - x0 + 1, altura: y1 - y0 + 1 };
}

/**
 * O recorte que vai para o quadrado: a caixa visível com uma folga de 4% do maior lado. A folga pode passar da imagem (o que passa é transparente),
 * para o desenho ficar centrado; sem borda para aparar (foto inteira), a imagem fica como veio, sem margem inventada.
 * @param {Caixa} caixa @param {number} largura @param {number} altura @param {number} [folga]
 * @returns {Caixa}
 */
export function recortar(caixa, largura, altura, folga = 0.04) {
  if (caixa.largura === largura && caixa.altura === altura) return caixa;
  const m = Math.round(Math.max(caixa.largura, caixa.altura) * folga);
  return { x: caixa.x - m, y: caixa.y - m, largura: caixa.largura + 2 * m, altura: caixa.altura + 2 * m };
}

/** O primeiro quadro com conteúdo visível (um GIF que começa vazio não pode virar um parado em branco). @param {ArrayLike<number>[]} quadros RGBA */
export function quadroVisivel(quadros) {
  const i = quadros.findIndex((q) => {
    let vistos = 0;
    for (let a = 3; a < q.length; a += 4) if (q[a] > 24) vistos++;
    return vistos > q.length / 4 / 200;
  });
  return Math.max(0, i);
}

/** Quadros quadrados de lado `lado`, lado a lado. */
export function juntarTira(quadros, lado) {
  const largura = lado * quadros.length;
  const dados = new Uint8Array(largura * lado * 4);
  quadros.forEach((q, n) => {
    for (let y = 0; y < lado; y++) dados.set(q.subarray(y * lado * 4, (y + 1) * lado * 4), (y * largura + n * lado) * 4);
  });
  return dados;
}

// ------------------------------------------------------------------ paleta (até 256 cores com alfa, sem pontilhado)

/** Corte mediano seguido de k-means, com a cor multiplicada pelo alfa (o que é quase transparente pesa pouco). Cores dentro do limite ficam exatas. */
function quantizar(rgba, maximo) {
  const pixels = rgba.length / 4;
  const chaves = new Uint32Array(pixels);
  let contagem = new Map();
  for (let i = 0, j = 0; i < pixels; i++, j += 4) {
    const chave = rgba[j + 3] === 0 ? 0 : (rgba[j] | (rgba[j + 1] << 8) | (rgba[j + 2] << 16) | (rgba[j + 3] << 24)) >>> 0;
    chaves[i] = chave;
    contagem.set(chave, (contagem.get(chave) || 0) + 1);
  }
  // foto tem centenas de milhares de cores: agrupa pelos 5 bits altos antes (imperceptível com 256 de paleta) para não travar
  const balde = contagem.size > 32768 ? (c) => (c === 0 ? 0 : (c & 0xf8f8f8f8) >>> 0) : (c) => c;
  const somas = new Map(); // balde -> [r, g, b, a, peso]
  for (const [chave, peso] of contagem) {
    if (chave === 0) continue;
    const a = chave >>> 24, m = a / 255, b = balde(chave);
    let s = somas.get(b);
    if (!s) somas.set(b, (s = [0, 0, 0, 0, 0]));
    s[0] += (chave & 255) * m * peso; s[1] += ((chave >>> 8) & 255) * m * peso; s[2] += ((chave >>> 16) & 255) * m * peso; s[3] += a * peso; s[4] += peso;
  }
  const cores = [...somas.entries()].map(([b, s]) => ({ b, c: [s[0] / s[4], s[1] / s[4], s[2] / s[4], s[3] / s[4]], w: s[4] }));
  const transparente = contagem.has(0);
  const vagas = Math.max(1, maximo - (transparente ? 1 : 0));
  contagem = null;

  let centros;
  if (cores.length <= vagas) centros = cores.map((x) => x.c.slice());
  else {
    const medir = (itens) => {
      const media = [0, 0, 0, 0];
      let peso = 0;
      for (const x of itens) { peso += x.w; for (let k = 0; k < 4; k++) media[k] += x.c[k] * x.w; }
      for (let k = 0; k < 4; k++) media[k] /= peso;
      const variancia = [0, 0, 0, 0];
      for (const x of itens) for (let k = 0; k < 4; k++) variancia[k] += (x.c[k] - media[k]) ** 2 * x.w;
      const canal = variancia.indexOf(Math.max(...variancia));
      return { itens, media, peso, canal, erro: itens.length > 1 ? variancia.reduce((a, v) => a + v, 0) : 0 };
    };
    const caixas = [medir(cores)];
    while (caixas.length < vagas) {
      let pior = 0;
      for (let i = 1; i < caixas.length; i++) if (caixas[i].erro > caixas[pior].erro) pior = i;
      const { itens, canal, peso, erro } = caixas[pior];
      if (!erro) break;
      itens.sort((x, y) => x.c[canal] - y.c[canal]);
      let corte = 0;
      for (let soma = 0; corte < itens.length - 1; corte++) { soma += itens[corte].w; if (soma >= peso / 2) break; }
      corte = limitar(corte + 1, 1, itens.length - 1);
      caixas.splice(pior, 1, medir(itens.slice(0, corte)), medir(itens.slice(corte)));
    }
    centros = caixas.map((c) => c.media);
  }

  const maisPerto = (c) => {
    let melhor = 0, distancia = Infinity;
    for (let i = 0; i < centros.length; i++) {
      const p = centros[i];
      const d = (c[0] - p[0]) ** 2 + (c[1] - p[1]) ** 2 + (c[2] - p[2]) ** 2 + 1.5 * (c[3] - p[3]) ** 2;
      if (d < distancia) { distancia = d; melhor = i; }
    }
    return melhor;
  };
  if (cores.length > vagas) {
    for (let volta = 0; volta < 4; volta++) {
      const novo = centros.map(() => [0, 0, 0, 0, 0]);
      for (const x of cores) { const s = novo[maisPerto(x.c)]; for (let k = 0; k < 4; k++) s[k] += x.c[k] * x.w; s[4] += x.w; }
      centros = centros.map((c, i) => (novo[i][4] ? [0, 1, 2, 3].map((k) => novo[i][k] / novo[i][4]) : c));
    }
  }

  // paleta de volta em cor direta; as entradas com alfa vêm primeiro para o tRNS ficar curto
  const entradas = centros.map((c, i) => {
    let a = Math.round(c[3]);
    if (a >= 250) a = 255; // o que era opaco continua opaco
    const rgb = a ? [0, 1, 2].map((k) => Math.min(255, Math.round((c[k] * 255) / c[3]))) : [0, 0, 0];
    return { origem: i, cor: [...rgb, a] };
  });
  if (transparente) entradas.push({ origem: -1, cor: [0, 0, 0, 0] });
  entradas.sort((x, y) => x.cor[3] - y.cor[3]);
  const posicao = new Map(entradas.map((e, i) => [e.origem, i]));
  const porBalde = new Map(cores.map((x) => [x.b, posicao.get(maisPerto(x.c))]));
  const indices = new Uint8Array(pixels);
  for (let i = 0; i < pixels; i++) indices[i] = chaves[i] === 0 ? posicao.get(-1) : porBalde.get(balde(chaves[i]));
  return { paleta: entradas.map((e) => e.cor), indices };
}

// ------------------------------------------------------------------ PNG

const CRC = new Uint32Array(256).map((_, n) => {
  let c = n;
  for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
  return c >>> 0;
});

function bloco(tipo, dados) {
  const saida = new Uint8Array(12 + dados.length);
  const visao = new DataView(saida.buffer);
  visao.setUint32(0, dados.length);
  for (let i = 0; i < 4; i++) saida[4 + i] = tipo.charCodeAt(i);
  saida.set(dados, 8);
  let c = 0xffffffff;
  for (let i = 4; i < 8 + dados.length; i++) c = CRC[(c ^ saida[i]) & 255] ^ (c >>> 8);
  visao.setUint32(8 + dados.length, (c ^ 0xffffffff) >>> 0);
  return saida;
}

/** zlib, o formato do IDAT. */
async function comprimir(dados) {
  const fluxo = new Blob([dados]).stream().pipeThrough(new CompressionStream("deflate"));
  return new Uint8Array(await new Response(fluxo).arrayBuffer());
}

/** Linhas com o filtro na frente. `escolher`: em cada linha, o filtro de menor soma absoluta; senão, nenhum (quase sempre o melhor para paleta). */
function filtrar(indices, largura, altura, escolher) {
  const saida = new Uint8Array((largura + 1) * altura);
  const tentativa = new Uint8Array(largura);
  for (let y = 0; y < altura; y++) {
    const inicio = y * (largura + 1);
    let melhor = Infinity;
    for (let filtro = 0; filtro <= (escolher ? 4 : 0); filtro++) {
      let soma = 0;
      for (let x = 0; x < largura; x++) {
        const a = x ? indices[y * largura + x - 1] : 0;
        const b = y ? indices[(y - 1) * largura + x] : 0;
        const c = x && y ? indices[(y - 1) * largura + x - 1] : 0;
        let previsto = 0;
        if (filtro === 1) previsto = a;
        else if (filtro === 2) previsto = b;
        else if (filtro === 3) previsto = (a + b) >> 1;
        else if (filtro === 4) {
          const p = a + b - c, pa = Math.abs(p - a), pb = Math.abs(p - b), pc = Math.abs(p - c);
          previsto = pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
        }
        const v = (indices[y * largura + x] - previsto) & 255;
        tentativa[x] = v;
        soma += v < 128 ? v : 256 - v;
      }
      if (soma < melhor) { melhor = soma; saida[inicio] = filtro; saida.set(tentativa, inicio + 1); }
    }
  }
  return saida;
}

/**
 * PNG com paleta (tipo de cor 3, 8 bits). Uma paleta para a imagem inteira: numa tira, os quadros não piscam.
 * @param {Uint8Array | Uint8ClampedArray} rgba @param {number} largura @param {number} altura @param {{cores?: number}} [opcoes]
 * @returns {Promise<Uint8Array>}
 */
export async function codificarPng(rgba, largura, altura, { cores = 256 } = {}) {
  const { paleta, indices } = quantizar(rgba, limitar(cores, 2, 256));
  const ihdr = new Uint8Array(13);
  const visao = new DataView(ihdr.buffer);
  visao.setUint32(0, largura);
  visao.setUint32(4, altura);
  ihdr.set([8, 3, 0, 0, 0], 8);
  const comAlfa = paleta.filter((c) => c[3] < 255).length;
  const [semFiltro, comFiltro] = await Promise.all([comprimir(filtrar(indices, largura, altura, false)), comprimir(filtrar(indices, largura, altura, true))]);
  const blocos = [Uint8Array.from(ASSINATURA_PNG), bloco("IHDR", ihdr), bloco("PLTE", Uint8Array.from(paleta.flatMap((c) => c.slice(0, 3)))),
    ...(comAlfa ? [bloco("tRNS", Uint8Array.from(paleta.slice(0, comAlfa).map((c) => c[3])))] : []),
    bloco("IDAT", comFiltro.length < semFiltro.length ? comFiltro : semFiltro), bloco("IEND", new Uint8Array(0))];
  const saida = new Uint8Array(blocos.reduce((n, b) => n + b.length, 0));
  let posicao = 0;
  for (const b of blocos) { saida.set(b, posicao); posicao += b.length; }
  return saida;
}

const ESCADA_DE_CORES = [256, 128, 64, 32, 16];

async function codificarNoTeto(rgba, largura, altura, teto) {
  for (const cores of ESCADA_DE_CORES) {
    const png = await codificarPng(rgba, largura, altura, { cores });
    if (png.length <= teto) return { png, cores };
  }
  throw new ErroDeImagem("nao_cabe");
}

/**
 * Das imagens já no tamanho (RGBA) aos PNG finais. Quando passa do teto: primeiro menos quadros (na mesma velocidade), depois menos cores.
 * @param {{grandes: Uint8ClampedArray[], pequenos: Uint8ClampedArray[], ms: number}} entrada um item = parado
 * @returns {Promise<Partes>}
 */
export async function montarPartes({ grandes, pequenos, ms }) {
  const n = grandes.length;
  const parado = quadroVisivel(pequenos);
  const g = await codificarNoTeto(grandes[parado], LADO, LADO, TETOS.g);
  const p = await codificarNoTeto(pequenos[parado], LADO_PEQUENO, LADO_PEQUENO, TETOS.p);
  if (n < 2) return { g: g.png, p: p.png, quadros: 1, ms: 0, cores: g.cores };
  const duracao = n * ms;
  const minimo = Math.max(2, Math.ceil(duracao / LIMITES.msMax), Math.ceil(n / 2));
  const contagens = [...new Set([n, Math.round(n * 0.75), Math.round(n * 0.6), minimo])].filter((q) => q >= minimo && q <= n).sort((a, b) => b - a);
  const degraus = [...contagens.map((q) => [q, 256]), ...ESCADA_DE_CORES.slice(1).map((c) => [contagens.at(-1), c])];
  for (const [quadros, cores] of degraus) {
    await ceder();
    const escolher = (lista) => Array.from({ length: quadros }, (_, k) => lista[Math.floor(((k + 0.5) * n) / quadros)]);
    const ga = await codificarPng(juntarTira(escolher(grandes), LADO), LADO * quadros, LADO, { cores });
    if (ga.length > TETOS.ga) continue;
    const pa = await codificarPng(juntarTira(escolher(pequenos), LADO_PEQUENO), LADO_PEQUENO * quadros, LADO_PEQUENO, { cores });
    if (pa.length > TETOS.pa) continue;
    return { g: g.png, p: p.png, ga, pa, quadros, ms: quadros === n ? ms : limitar(Math.round(duracao / quadros), LIMITES.msMin, LIMITES.msMax), cores };
  }
  throw new ErroDeImagem("nao_cabe");
}

// ------------------------------------------------------------------ navegador: decodificar e desenhar

/** Guarda cada quadro já reduzido (menor lado até 768 px, maior até 1536): 30 fotos grandes travariam a aba, e a sobra é o que se perde ao aparar a borda. */
function reduzir(imagem, largura, altura) {
  const escala = Math.min(1, 768 / Math.min(largura, altura), 1536 / Math.max(largura, altura));
  return createImageBitmap(imagem, { resizeWidth: Math.max(1, Math.round(largura * escala)), resizeHeight: Math.max(1, Math.round(altura * escala)), resizeQuality: "high" });
}

async function quadrosAnimados(dados, tipo) {
  const abrir = async () => {
    const d = new ImageDecoder({ data: dados, type: tipo, preferAnimation: true });
    await d.tracks.ready;
    await d.completed;
    return d;
  };
  // duas passadas: a primeira só mede o tempo; a segunda desenha os quadros que ficam
  let decodificador = await abrir();
  const total = decodificador.tracks.selectedTrack.frameCount;
  const duracoes = [];
  for (let i = 0, soma = 0; i < total; i++) {
    const { image } = await decodificador.decode({ frameIndex: i });
    const ms = (image.duration ?? 0) / 1000;
    image.close();
    duracoes.push(ms);
    soma += ms > 10 ? ms : 100;
    if (i > 0 && soma > LIMITES.duracaoMax) { decodificador.close(); throw new ErroDeImagem("longa"); }
  }
  decodificador.close();
  const plano = planejarTempo(duracoes);
  decodificador = await abrir();
  const prontos = new Map();
  for (let i = 0; i <= plano.indices.at(-1); i++) {
    const { image } = await decodificador.decode({ frameIndex: i });
    if (plano.indices.includes(i)) prontos.set(i, await reduzir(image, image.displayWidth, image.displayHeight));
    image.close();
  }
  decodificador.close();
  return { quadros: plano.indices.map((i) => prontos.get(i)), ms: plano.ms };
}

/**
 * Abre uma imagem comum, já com o tempo reamostrado. Sem `ImageDecoder`, fica só o primeiro quadro e `semAnimacao` avisa.
 * @param {Blob} arquivo
 * @returns {Promise<{largura: number, altura: number, quadros: ImageBitmap[], ms: number, semAnimacao: boolean}>}
 * @throws {ErroDeImagem}
 */
export async function decodificar(arquivo) {
  if (arquivo.size > LIMITES.bytes) throw new ErroDeImagem("grande");
  const dados = new Uint8Array(await arquivo.arrayBuffer());
  const c = lerCabecalhoImagem(dados);
  if (!c || !c.largura || !c.altura) throw new ErroDeImagem("formato");
  if (c.largura * c.altura > LIMITES.pixels) throw new ErroDeImagem("pixels");
  const tipo = `image/${c.tipo}`;
  try {
    if (c.animado && typeof ImageDecoder === "function" && await ImageDecoder.isTypeSupported(tipo)) {
      return { largura: c.largura, altura: c.altura, semAnimacao: false, ...await quadrosAnimados(dados, tipo) };
    }
    const inteira = await createImageBitmap(new Blob([dados], { type: tipo }));
    const quadro = await reduzir(inteira, inteira.width, inteira.height);
    const saida = { largura: inteira.width, altura: inteira.height, quadros: [quadro], ms: 0, semAnimacao: c.animado };
    inteira.close();
    return saida;
  } catch (e) {
    throw e instanceof ErroDeImagem ? e : new ErroDeImagem("nao_abre");
  }
}

function tela(largura, altura = largura) {
  if (typeof OffscreenCanvas === "function") return new OffscreenCanvas(largura, altura);
  const c = document.createElement("canvas");
  c.width = largura;
  c.height = altura;
  return c;
}

/** O RGBA de cada quadro, um de cada vez (guardar os 30 juntos pesaria à toa). */
function* pixelsDe(quadros) {
  const { width, height } = quadros[0];
  const contexto = tela(width, height).getContext("2d", { willReadFrequently: true });
  for (const quadro of quadros) {
    contexto.clearRect(0, 0, width, height);
    contexto.drawImage(quadro, 0, 0);
    yield contexto.getImageData(0, 0, width, height).data;
  }
}

/** Desenha o `recorte` de um quadro no quadrado de lado `lado` e devolve o RGBA. */
async function desenhar(imagem, lado, ajuste, recorte) {
  const e = enquadrar(recorte.largura, recorte.altura, lado, ajuste);
  // o navegador reduz com qualidade no createImageBitmap; desenhar direto de uma imagem grande serrilha
  const reduzida = await createImageBitmap(imagem, Math.round(recorte.x + e.sx), Math.round(recorte.y + e.sy), Math.max(1, Math.round(e.sw)), Math.max(1, Math.round(e.sh)),
    { resizeWidth: e.dw, resizeHeight: e.dh, resizeQuality: "high" });
  const contexto = tela(lado).getContext("2d", { willReadFrequently: true });
  contexto.drawImage(reduzida, e.dx, e.dy);
  reduzida.close();
  return contexto.getImageData(0, 0, lado, lado).data;
}

/**
 * Converte o que `decodificar` abriu nas partes prontas para enviar, sem a borda transparente.
 * @param {{quadros: ImageBitmap[], ms: number}} fonte @param {{ajuste?: Ajuste}} [opcoes]
 * @returns {Promise<Partes & {recorte: Caixa}>} `recorte` diz o formato do que sobrou (se não é quadrado, caber e preencher diferem).
 * @throws {ErroDeImagem} `vazia` quando não há nada visível.
 */
export async function converter(fonte, { ajuste = "caber" } = {}) {
  const { width, height } = fonte.quadros[0];
  const visivel = caixaVisivel(pixelsDe(fonte.quadros), width, height);
  if (!visivel) throw new ErroDeImagem("vazia");
  const recorte = recortar(visivel, width, height);
  const grandes = [], pequenos = [];
  for (const quadro of fonte.quadros) {
    grandes.push(await desenhar(quadro, LADO, ajuste, recorte));
    pequenos.push(await desenhar(quadro, LADO_PEQUENO, ajuste, recorte));
  }
  return { ...await montarPartes({ grandes, pequenos, ms: fonte.ms }), recorte };
}

// Reduz no navegador a foto escolhida para os tetos do servidor (spec 058, seções 2 e 4), com as mesmas regras do app (Ui/Avatars/FotoDePerfil.cs): recorte central, orientação aplicada,
// 512 px (JPEG, ou PNG com PNG) e a miniatura de 128 px; o GIF animado dentro dos tetos vai como está. Sem DOM: quem abre e desenha a imagem é injetado (`canvas-web.ts` no navegador).

export const ENTRADA_MAX_BYTES = 25 * 1024 * 1024, ENTRADA_MAX_PIXELS = 50_000_000;
export const LADO_GRANDE = 512, LADO_MINI = 128, LADO_GIF = 1024, QUADROS_GIF = 600;
export const PARADA_MAX_BYTES = 1024 * 1024, GIF_MAX_BYTES = 5 * 1024 * 1024, MINI_MAX_BYTES = 48 * 1024;

export const FRASE_FORMATO = "Não reconheci esse arquivo como imagem. Use JPEG, PNG, BMP, GIF ou WebP.";
export const FRASE_DANIFICADA = "Essa imagem está danificada ou incompleta. Salve de novo ou escolha outra.";
export const FRASE_VAZIA = "O arquivo está vazio. Escolha outra imagem.";
export const AVISO_GIF_PARADO = "O GIF passa do limite para ir animado: a foto vai parada.";

export type Formato = "jpeg" | "png" | "gif" | "webp" | "bmp";

export function formatoDe(b: Uint8Array): Formato | null {
  const comeca = (...bytes: number[]): boolean => bytes.every((x, i) => b[i] === x);
  if (comeca(0xff, 0xd8, 0xff)) return "jpeg";
  if (comeca(0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a)) return "png";
  if (comeca(0x47, 0x49, 0x46, 0x38) && (b[4] === 0x37 || b[4] === 0x39) && b[5] === 0x61) return "gif";
  if (comeca(0x52, 0x49, 0x46, 0x46) && b[8] === 0x57 && b[9] === 0x45 && b[10] === 0x42 && b[11] === 0x50) return "webp";
  if (comeca(0x42, 0x4d)) return "bmp";
  return null;
}

export interface Gif { readonly largura: number; readonly altura: number; readonly quadros: number; readonly inteiro: boolean }

/** Lê a estrutura do GIF sem decodificar. `inteiro`: termina no marcador de fim, sem sobra, e nenhum quadro passa da tela declarada (o servidor recusa o resto). */
export function lerGif(b: Uint8Array): Gif {
  const u16 = (i: number): number => (b[i] ?? 0) | ((b[i + 1] ?? 0) << 8);
  const largura = u16(6), altura = u16(8);
  let quadros = 0, cabe = true;
  const tabela = (marca: number): number => ((marca & 0x80) !== 0 ? 3 * (2 << (marca & 7)) : 0);
  let i = 13 + tabela(b[10] ?? 0);
  const pularBlocos = (): void => {
    while (i < b.length && b[i] !== 0) i += b[i]! + 1;
    i += 1;
  };
  while (i < b.length) {
    const tipo = b[i];
    if (tipo === 0x3b) return { largura, altura, quadros, inteiro: cabe && i === b.length - 1 };
    if (tipo === 0x21) { i += 2; pularBlocos(); continue; }
    if (tipo !== 0x2c) break;
    if (u16(i + 1) + u16(i + 5) > largura || u16(i + 3) + u16(i + 7) > altura) cabe = false;
    i += 10 + tabela(b[i + 9] ?? 0) + 1; // o byte a mais é o tamanho mínimo do código LZW
    pularBlocos();
    quadros += 1;
  }
  return { largura, altura, quadros, inteiro: false };
}

/** A largura e a altura pelo cabeçalho, para recusar o gigante ANTES de decodificar; `null` se o cabeçalho não diz (vale a conferência depois de abrir). */
export function dimensoesDe(b: Uint8Array, formato: Formato): readonly [number, number] | null {
  const byte = (i: number): number => b[i] ?? 0;
  const le = (i: number, n: number): number => { let v = 0; for (let k = n - 1; k >= 0; k--) v = v * 256 + byte(i + k); return v; };
  const be = (i: number, n: number): number => { let v = 0; for (let k = 0; k < n; k++) v = v * 256 + byte(i + k); return v; };
  const par = (l: number, a: number): readonly [number, number] | null => (l > 0 && a > 0 ? [l, a] : null);
  switch (formato) {
    case "png": return b.length < 24 ? null : par(be(16, 4), be(20, 4));
    case "gif": return par(le(6, 2), le(8, 2));
    case "bmp": // o cabeçalho antigo (12 bytes) tem 16 bits; os outros, 32 com sinal (altura negativa: de cima para baixo)
      if (le(14, 4) === 12) return par(le(18, 2), le(20, 2));
      return b.length < 26 ? null : par(Math.abs(le(18, 4) | 0), Math.abs(le(22, 4) | 0));
    case "jpeg": {
      let i = 2;
      while (i + 9 < b.length && byte(i) === 0xff) {
        const marca = byte(i + 1);
        if (marca === 0xff) { i += 1; continue; }
        if (marca === 0x01 || (marca >= 0xd0 && marca <= 0xd8)) { i += 2; continue; }
        if (marca >= 0xc0 && marca <= 0xcf && marca !== 0xc4 && marca !== 0xc8 && marca !== 0xcc) return par(be(i + 7, 2), be(i + 5, 2));
        if (marca === 0xda || marca === 0xd9) return null;
        i += 2 + be(i + 2, 2);
      }
      return null;
    }
    case "webp": {
      if (b.length < 30) return null;
      const bloco = String.fromCharCode(byte(12), byte(13), byte(14), byte(15));
      if (bloco === "VP8X") return par(le(24, 3) + 1, le(27, 3) + 1);
      if (bloco === "VP8 ") return par(le(26, 2) & 0x3fff, le(28, 2) & 0x3fff);
      if (bloco !== "VP8L") return null;
      const v = le(21, 4);
      return par((v & 0x3fff) + 1, (Math.floor(v / 0x4000) & 0x3fff) + 1);
    }
  }
}

export interface Recorte { readonly x: number; readonly y: number; readonly lado: number; readonly saida: number }

/** O quadrado do centro, levado a no máximo `alvo` px: nunca amplia. */
export function recorteCentral(largura: number, altura: number, alvo: number): Recorte {
  const lado = Math.min(largura, altura);
  return { x: Math.floor((largura - lado) / 2), y: Math.floor((altura - lado) / 2), lado, saida: Math.min(lado, alvo) };
}

export interface ImagemAberta {
  /** Já com a orientação do EXIF aplicada. */
  readonly largura: number;
  readonly altura: number;
  /** O recorte desenhado em `saida` px; o JPEG ganha fundo (transparência viraria preto). */
  desenhar(recorte: Recorte, tipo: "image/jpeg" | "image/png", qualidade: number): Promise<Blob>;
  fechar(): void;
}
/** Abre a imagem (de GIF e WebP animados, o primeiro quadro); rejeita se não der para decodificar. */
export type AbrirImagem = (arquivo: Blob) => Promise<ImagemAberta>;

export type FotoPreparada =
  | { readonly grande: Blob; readonly mini: Blob; readonly aviso: string | null }
  | { readonly erro: string };

const megas = (bytes: number): string => `${Math.ceil(bytes / (1024 * 1024))} MB`;

async function atéCaber(img: ImagemAberta, alvo: number, teto: number, png: boolean): Promise<Blob | null> {
  const tentativas: ReadonlyArray<readonly [number, "image/jpeg" | "image/png", number]> = [
    ...(png ? [[alvo, "image/png", 1] as const] : []),
    [alvo, "image/jpeg", 0.9], [alvo, "image/jpeg", 0.75], [alvo, "image/jpeg", 0.55], [Math.floor(alvo / 2), "image/jpeg", 0.75],
  ];
  for (const [lado, tipo, qualidade] of tentativas) {
    const blob = await img.desenhar(recorteCentral(img.largura, img.altura, lado), tipo, qualidade);
    if (blob.size > 0 && blob.size <= teto) return blob;
  }
  return null;
}

export async function prepararFoto(arquivo: Blob, abrir: AbrirImagem): Promise<FotoPreparada> {
  if (arquivo.size === 0) return { erro: FRASE_VAZIA };
  if (arquivo.size > ENTRADA_MAX_BYTES) return { erro: `A foto tem ${megas(arquivo.size)}; o máximo é 25 MB. Escolha uma menor.` };
  const bytes = new Uint8Array(await arquivo.arrayBuffer());
  const formato = formatoDe(bytes);
  if (formato === null) return { erro: FRASE_FORMATO };
  const gigante = (l: number, a: number): FotoPreparada | null => (l * a > ENTRADA_MAX_PIXELS ? { erro: `A imagem tem ${l}x${a} pixels; o máximo é 50 milhões. Reduza e tente de novo.` } : null);
  const declarado = dimensoesDe(bytes, formato), recusada = declarado && gigante(declarado[0], declarado[1]);
  if (recusada) return recusada;
  const gif = formato === "gif" ? lerGif(bytes) : null;
  let img: ImagemAberta;
  try { img = await abrir(arquivo); }
  catch { return { erro: FRASE_DANIFICADA }; }
  try {
    const grandeDemais = gigante(img.largura, img.altura);
    if (grandeDemais) return grandeDemais;
    const png = formato === "png";
    const mini = await atéCaber(img, LADO_MINI, MINI_MAX_BYTES, png);
    if (mini === null) return { erro: FRASE_DANIFICADA };
    const animado = gif !== null && gif.quadros > 1;
    if (animado && gif.inteiro && gif.quadros <= QUADROS_GIF && gif.largura <= LADO_GIF && gif.altura <= LADO_GIF && arquivo.size <= GIF_MAX_BYTES) return { grande: arquivo, mini, aviso: null };
    const grande = await atéCaber(img, LADO_GRANDE, PARADA_MAX_BYTES, png);
    if (grande === null) return { erro: FRASE_DANIFICADA };
    return { grande, mini, aviso: animado ? AVISO_GIF_PARADO : null };
  } catch {
    return { erro: FRASE_DANIFICADA };
  } finally {
    img.fechar();
  }
}

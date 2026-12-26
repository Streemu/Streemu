import assert from "node:assert/strict";
import test from "node:test";

import {
  AVISO_GIF_PARADO, ENTRADA_MAX_BYTES, FRASE_DANIFICADA, FRASE_FORMATO, FRASE_VAZIA, dimensoesDe, formatoDe, lerGif, prepararFoto, recorteCentral, type AbrirImagem, type Formato,
} from "../src/foto-web";
import { fotoDaBarra } from "../src/casca-navegador-modelo";
import { fotoVista, manterFoto, urlDaFoto, visualSeguro } from "../src/modulos-web/visual";
import { avatarSeguro, semImagem } from "../src/perfil-pecas";

const ID = "0123456789abcdef0123456789abcdef";
const JPEG = new Uint8Array([0xff, 0xd8, 0xff, 0xe0, 0, 0]);
const PNG = new Uint8Array([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0]);

/** Um GIF mínimo com `quadros` quadros 1x1 numa tela `lado` x `lado`. */
function gif(quadros: number, lado = 2, sobra = 0): Uint8Array {
  const b = [0x47, 0x49, 0x46, 0x38, 0x39, 0x61, lado & 255, lado >> 8, lado & 255, lado >> 8, 0, 0, 0];
  for (let i = 0; i < quadros; i++) b.push(0x21, 0xf9, 4, 0, 0, 0, 0, 0, 0x2c, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x44, 1, 0);
  b.push(0x3b);
  for (let i = 0; i < sobra; i++) b.push(0);
  return new Uint8Array(b);
}

/** Abre qualquer coisa como uma imagem `largura` x `altura`; o tamanho de cada desenho vem de `peso`. */
function abridor(largura = 1600, altura = 900, peso = (_tipo: string, saida: number) => saida * 10): { abrir: AbrirImagem; desenhos: string[] } {
  const desenhos: string[] = [];
  return {
    desenhos,
    abrir: async () => ({
      largura, altura,
      desenhar: async (r, tipo, qualidade) => { desenhos.push(`${tipo} ${r.x},${r.y},${r.lado}>${r.saida} q${qualidade}`); return new Blob([new Uint8Array(peso(tipo, r.saida))], { type: tipo }); },
      fechar: () => {},
    }),
  };
}

const pronta = async (arquivo: Blob, abrir: AbrirImagem) => {
  const r = await prepararFoto(arquivo, abrir);
  if ("erro" in r) throw new Error(r.erro);
  return r;
};

test("foto: o recorte é o quadrado do centro e nunca amplia", () => {
  assert.deepEqual(recorteCentral(1600, 900, 512), { x: 350, y: 0, lado: 900, saida: 512 });
  assert.deepEqual(recorteCentral(100, 300, 128), { x: 0, y: 100, lado: 100, saida: 100 });
});

test("foto: o formato sai dos bytes e o GIF é lido sem decodificar", () => {
  assert.deepEqual([formatoDe(JPEG), formatoDe(PNG), formatoDe(gif(1)), formatoDe(new Uint8Array([1, 2, 3]))], ["jpeg", "png", "gif", null]);
  assert.deepEqual(lerGif(gif(3, 40)), { largura: 40, altura: 40, quadros: 3, inteiro: true });
  assert.equal(lerGif(gif(2, 2, 4)).inteiro, false); // bytes depois do fim: o servidor recusa
});

test("foto: parada vira 512 e 128; PNG continua PNG; o que não cabe baixa a qualidade", async () => {
  const jpeg = abridor();
  await pronta(new Blob([JPEG]), jpeg.abrir);
  assert.deepEqual(jpeg.desenhos, ["image/jpeg 350,0,900>128 q0.9", "image/jpeg 350,0,900>512 q0.9"]);
  const png = abridor();
  await pronta(new Blob([PNG]), png.abrir);
  assert.deepEqual(png.desenhos.map((d) => d.split(" ")[0]), ["image/png", "image/png"]);
  const pesada = abridor(1600, 900, (tipo, saida) => (tipo === "image/png" ? 2_000_000 : saida));
  const r = await pronta(new Blob([PNG]), pesada.abrir);
  assert.deepEqual([r.grande.type, r.mini.type], ["image/jpeg", "image/jpeg"]);
});

test("foto: GIF animado dentro dos tetos vai como está; fora deles vai parado, com aviso", async () => {
  const pequeno = new Blob([gif(3)]);
  const r = await pronta(pequeno, abridor(2, 2).abrir);
  assert.equal(r.grande, pequeno);
  assert.equal(r.aviso, null);
  const largo = await pronta(new Blob([gif(3, 2000)]), abridor(2000, 2000).abrir);
  assert.deepEqual([largo.grande.type, largo.aviso], ["image/jpeg", AVISO_GIF_PARADO]);
  const parado = await pronta(new Blob([gif(1)]), abridor(2, 2).abrir);
  assert.deepEqual([parado.grande.type, parado.aviso], ["image/jpeg", null]);
});

test("foto: entrada recusada com o motivo", async () => {
  const erro = async (arquivo: Blob, abrir: AbrirImagem = abridor().abrir): Promise<string> => {
    const r = await prepararFoto(arquivo, abrir);
    if (!("erro" in r)) throw new Error("devia recusar");
    return r.erro;
  };
  assert.equal(await erro(new Blob([])), FRASE_VAZIA);
  assert.equal(await erro(new Blob(["texto qualquer"])), FRASE_FORMATO);
  assert.ok((await erro(new Blob([new Uint8Array(ENTRADA_MAX_BYTES + 1)]))).includes("o máximo é 25 MB"));
  assert.ok((await erro(new Blob([JPEG]), abridor(9000, 9000).abrir)).includes("50 milhões"));
  assert.equal(await erro(new Blob([JPEG]), async () => { throw new Error("corrompida"); }), FRASE_DANIFICADA);
});

test("foto: só o id de 32 hexadecimais vira endereço, na própria origem", () => {
  assert.deepEqual([urlDaFoto(ID), urlDaFoto(ID, "g")], [`/fotos/${ID}/m`, `/fotos/${ID}/g`]);
  for (const ruim of [undefined, "", ID.slice(1), ID.toUpperCase(), `${ID}/../x`, "https://outro/x", 7]) assert.equal(urlDaFoto(ruim), null);
  assert.equal(visualSeguro({ foto: ID }).foto, `/fotos/${ID}/m`);
  assert.equal(avatarSeguro(`/fotos/${ID}/g`), `/fotos/${ID}/g`);
  assert.equal(avatarSeguro("data:image/png;base64,AA"), "data:image/png;base64,AA");
  for (const ruim of [`https://www.streemu.com.br/fotos/${ID}/m`, `//outro/fotos/${ID}/m`, "/fotos/x/m", null]) assert.equal(avatarSeguro(ruim), null);
});

test("foto: o gigante é recusado pelo cabeçalho, sem decodificar (PNG, GIF, BMP, JPEG, WebP)", async () => {
  const bytes = (tamanho: number, partes: Record<number, number[]>): Uint8Array<ArrayBuffer> => {
    const b = new Uint8Array(tamanho);
    for (const [onde, valores] of Object.entries(partes)) b.set(valores, Number(onde));
    return b;
  };
  const texto = (t: string): number[] => [...t].map((c) => c.charCodeAt(0));
  const gigantes = {
    png: bytes(24, { 0: [...PNG.slice(0, 8)], 16: [0, 0, 0x23, 0x28, 0, 0, 0x23, 0x28] }),
    gif: bytes(13, { 0: texto("GIF89a"), 6: [0x28, 0x23, 0x28, 0x23] }),
    bmp: bytes(54, { 0: texto("BM"), 14: [40], 18: [0x28, 0x23], 22: [0xd8, 0xdc, 0xff, 0xff] }),
    jpeg: bytes(30, { 0: [0xff, 0xd8, 0xff, 0xe0, 0, 4, 0, 0, 0xff, 0xc2, 0, 17, 8, 0x23, 0x28, 0x23, 0x28] }),
    webp: bytes(30, { 0: texto("RIFF"), 8: texto("WEBPVP8X"), 24: [0x27, 0x23, 0, 0x27, 0x23] }),
  };
  for (const [formato, b] of Object.entries(gigantes)) {
    assert.equal(formatoDe(b), formato);
    assert.deepEqual(dimensoesDe(b, formato as Formato), [9000, 9000], formato);
    let abriu = false;
    const r = await prepararFoto(new Blob([b]), async () => { abriu = true; throw new Error("não devia"); });
    assert.ok("erro" in r && r.erro.includes("9000x9000"), formato);
    assert.equal(abriu, false, formato);
  }
  assert.equal(dimensoesDe(JPEG, "jpeg"), null); // sem o cabeçalho vale a conferência depois de abrir
});

test("foto: a que não carrega perde o src, a barra pede a pequena e o palco segura a última", () => {
  const imagem = { hidden: false, src: "/fotos/x", removeAttribute(nome: string) { if (nome === "src") this.src = ""; } }, inicial = { hidden: true };
  semImagem(imagem, inicial);
  assert.deepEqual([imagem.hidden, imagem.src, inicial.hidden], [true, "", false]);
  assert.equal(fotoDaBarra(`/fotos/${ID}/g`), `/fotos/${ID}/m`);
  assert.deepEqual([fotoDaBarra(null), fotoDaBarra("data:image/png;base64,g")], [null, "data:image/png;base64,g"]);
  assert.equal(fotoVista(undefined), undefined);
  assert.equal(fotoVista({ vis: {} }), null);
  const ultima = manterFoto(null, fotoVista({ vis: { foto: ID } }));
  assert.equal(manterFoto(ultima, fotoVista(undefined)), `/fotos/${ID}/m`);
  assert.equal(manterFoto(ultima, fotoVista({ vis: {} })), null);
});

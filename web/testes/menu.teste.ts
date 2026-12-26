// O menu da página (web/src/menu.ts) e a janela de página (web/src/menu-janela.ts) sem navegador: o teclado e a regra da caixa de denúncia. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import { mover, pelaLetra } from "../src/menu";
import { regraDaDenuncia } from "../src/menu-janela";

test("setas dão a volta; sem item não há para onde ir", () => {
  assert.equal(mover(3, -1, 1), 0);
  assert.equal(mover(3, -1, -1), 2);
  assert.equal(mover(3, 2, 1), 0);
  assert.equal(mover(3, 0, -1), 2);
  assert.equal(mover(0, -1, 1), -1);
});

test("letra pula para o próximo item que começa com ela, sem ligar para acento nem maiúscula", () => {
  const rotulos = ["Assistir", "Apelido", "Silenciar", "Última live"];
  assert.equal(pelaLetra(rotulos, -1, "a"), 0);
  assert.equal(pelaLetra(rotulos, 0, "A"), 1);
  assert.equal(pelaLetra(rotulos, 1, "a"), 0); // dá a volta
  assert.equal(pelaLetra(rotulos, 0, "u"), 3);
  assert.equal(pelaLetra(rotulos, 0, "z"), -1);
});

const categorias = [{ codigo: "abuso_infantil", rotulo: "Segurança de menores", imagem: false }, { codigo: "odio", rotulo: "Ódio", imagem: true }];

test("denúncia: sem categoria não envia; a categoria que não aceita imagem a esconde", () => {
  assert.deepEqual(regraDaDenuncia(categorias, null, true), { podeEnviar: false, mostraImagem: true });
  assert.deepEqual(regraDaDenuncia(categorias, "abuso_infantil", true), { podeEnviar: true, mostraImagem: false });
  assert.deepEqual(regraDaDenuncia(categorias, "odio", true), { podeEnviar: true, mostraImagem: true });
  assert.deepEqual(regraDaDenuncia(categorias, "odio", false), { podeEnviar: true, mostraImagem: false });
  assert.deepEqual(regraDaDenuncia(categorias, "inventada", true), { podeEnviar: false, mostraImagem: true });
});

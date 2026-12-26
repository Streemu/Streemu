// As regras do formulário da Mumu e as telas Mumu e Apoiar de mentira (o mesmo caminho que a página usa). Nada aqui manda feedback de verdade.
import assert from "node:assert/strict";
import test from "node:test";
import { criarModulo } from "../src/modulo";
import { apoiarFalso } from "../src/modulos-falsos/apoiar";
import { criarCanalFalso } from "../src/modulos-falsos/canal";
import { mumuFalso } from "../src/modulos-falsos/mumu";
import type { EstadoDoApoiar } from "../src/telas/apoiar";
import { contador, haEnvio, podeEnviar, rotuloDoEnvio, type EstadoDaMumu } from "../src/telas/mumu-modelo";

test("só envia com texto e sem outro envio a caminho", () => {
  assert.equal(podeEnviar({ texto: "", enviando: false }), false);
  assert.equal(podeEnviar({ texto: "  \n ", enviando: false }), false);
  assert.equal(podeEnviar({ texto: "oi", enviando: true }), false);
  assert.equal(podeEnviar({ texto: "oi", enviando: false }), true);
  assert.equal(contador("abc", 1000), "3/1000");
  assert.equal(rotuloDoEnvio(true), "Enviando...");
});

test("o envio do app prende o botão e, acabando, solta; o desta página não é apagado por um estado velho", () => {
  assert.equal(haEnvio(false, true), true);
  assert.equal(haEnvio(false, false), false);
  assert.equal(haEnvio(true, false), true);
});

test("o módulo da Mumu entrega recados, a frase do envio e a arte por nome", async () => {
  const m = criarModulo<EstadoDaMumu>(criarCanalFalso({ mumu: mumuFalso }), "mumu");
  const estado = await m.obter();
  assert.equal(estado.recados[0]!.novo, true);
  assert.equal(estado.textoMax, 1000);
  const r = await m.acao<{ ok: boolean; frase: string }>("feedback.enviar", { texto: "teste", comNome: false });
  assert.equal(r.ok, true);
  assert.ok(r.frase.length > 0);
  const arte = await m.acao<{ url: string }>("arte", { nome: estado.arte });
  assert.ok(arte.url.startsWith("data:image/"));
});

test("o Apoiar só mostra o aviso e o copiar quando o app diz", async () => {
  const m = criarModulo<EstadoDoApoiar>(criarCanalFalso({ apoiar: apoiarFalso }), "apoiar");
  assert.equal((await m.obter()).aviso, null);
  const r = await m.acao<{ ok: boolean }>("abrir");
  assert.equal(r.ok, true);
  await m.acao("copiar");
  assert.equal((await m.obter()).endereco, "streemu.com.br/apoie");
});

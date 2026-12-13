import assert from "node:assert/strict";
import test from "node:test";
import { codigoDeConvite, conviteDoFragmento } from "../src/entrada-convite";

test("o convite do fragmento é normalizado", () => {
  assert.equal(conviteDoFragmento("#convite=abcd-efgh-jkmn-pqrs"), "ABCDEFGHJKMNPQRS");
  assert.equal(conviteDoFragmento("#convite=ABCDEFGHJKMNPQRS"), "ABCDEFGHJKMNPQRS");
});

test("fragmento sem convite válido não guarda nada", () => {
  for (const ruim of ["", "#convite=", "#convite=curto", "#convite=ABCDEFGHJKMNPQRSX", "#convite=ABCDEFGHJKMNPQ0S", "#outro=ABCDEFGHJKMNPQRS", "#convite=ABCDEFGHJKMNPQRS&x=1", "#convite=%E0%A4%A"]) {
    assert.equal(conviteDoFragmento(ruim), "", ruim);
  }
});

test("o campo aceita o código solto ou o link do convite, e nada além", () => {
  assert.equal(codigoDeConvite(" abcd-efgh-jkmn-pqrs "), "ABCDEFGHJKMNPQRS");
  assert.equal(codigoDeConvite("https://www.streemu.com.br/g/ABCD-EFGH-JKMN-PQRS?x=1#sem-app"), "ABCDEFGHJKMNPQRS");
  for (const ruim of ["", "oi", "https://www.streemu.com.br/g/", "https://www.streemu.com.br/g/curto", "ABCDEFGHJKMNPQ0S"]) assert.equal(codigoDeConvite(ruim), "", ruim);
});

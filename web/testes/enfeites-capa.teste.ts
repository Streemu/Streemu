import assert from "node:assert/strict";
import test from "node:test";
import { NOMES, PADRAO, valorDe } from "../src/enfeites-catalogo";
import { PARTICULAS, TETO_DE_PARTICULAS, temAberturaEspecial } from "../src/enfeites-particulas";
import { PINGENTES, pingenteConhecido } from "../src/enfeites-pingente";
import { TEMAS, resolverTema } from "../src/enfeites-tema";

const doLugar = (lugar: string): string[] => Object.keys(NOMES).filter((id) => id.startsWith(`${lugar}-`)).map(valorDe);

test("toda capa do catálogo tem tema e não há tema sem capa", () => {
  assert.equal(Object.keys(TEMAS).sort().join(), doLugar("capa").sort().join());
});

test("sem visual de verdade o fichário é o de sempre (null)", () => {
  for (const v of [undefined, null, 7, "vitral", {}, { tipo: PADRAO.capa }, { tipo: "nao-existe" }, { bolso: PADRAO.bolso, pingente: PADRAO.pingente }])
    assert.equal(resolverTema(v), null, JSON.stringify(v));
});

test("valor desconhecido cai no padrão e a cor só vale nas capas desenhadas por código", () => {
  const v = resolverTema({ tipo: "vitral", bolso: "<x>", pingente: "nada", fonte: "nada", cor: "rosa" });
  assert.ok(v !== null);
  if (v === null) return;
  assert.equal(v.tema.id, "vitral");
  assert.equal(v.bolso, PADRAO.bolso);
  assert.equal(v.pingente, PADRAO.pingente);
  assert.equal(v.paleta === TEMAS["vitral"]!.paleta, true);
  const couro = resolverTema({ tipo: "couro", cor: "rosa" });
  assert.ok(couro?.paleta);
});

test("as partículas ficam no teto de cada capa", () => {
  assert.equal(TETO_DE_PARTICULAS, 24);
  for (const [capa, lista] of Object.entries(PARTICULAS)) assert.ok(lista.length <= TETO_DE_PARTICULAS, `${capa}: ${lista.length}`);
});

test("os pingentes são os do catálogo", () => {
  assert.equal([...PINGENTES].sort().join(), doLugar("pingente").sort().join());
  assert.equal(pingenteConhecido("lua"), true);
  assert.equal(pingenteConhecido("x"), false);
});

test("a abertura especial é só das ultrararas e da única", () => {
  for (const t of Object.values(TEMAS)) assert.equal(temAberturaEspecial(t.id), t.raridade === "ultrarara" || t.raridade === "unica", t.id);
});

// A tela Transmitir: as regras da página (modelo) e o app de mentira dela. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import { criarModulo } from "../src/modulo";
import { criarCanalFalso } from "../src/modulos-falsos/canal";
import { criarTransmitirFalso, noArDeExemplo, preparoDeExemplo, type EstadoFalso } from "../src/modulos-falsos/transmitir";
import { criarCarregador, filtrarPessoas, inicialDe, proximoNaGrade, type Miniatura } from "../src/telas/transmitir.modelo";

test("a busca ignora acento e caixa e, vazia, devolve todos", () => {
  const gente = [{ id: "1", nome: "Helô" }, { id: "2", nome: "Ana" }];
  assert.deepEqual(filtrarPessoas(gente, " helo "), [gente[0]]);
  assert.equal(filtrarPessoas(gente, "").length, 2);
  assert.equal(filtrarPessoas(gente, "zz").length, 0);
});

test("a inicial do avatar não parte um emoji e tem reserva", () => {
  assert.equal(inicialDe(" ana"), "A");
  assert.equal(inicialDe("🦊 raposa"), "🦊");
  assert.equal(inicialDe("  "), "?");
});

test("setas na grade dão a volta de lado, respeitam as colunas na vertical e ignoram outras teclas", () => {
  assert.equal(proximoNaGrade(0, "ArrowLeft", 5, 3), 4);
  assert.equal(proximoNaGrade(4, "ArrowRight", 5, 3), 0);
  assert.equal(proximoNaGrade(1, "ArrowDown", 5, 3), 4);
  assert.equal(proximoNaGrade(3, "ArrowDown", 5, 3), 3);
  assert.equal(proximoNaGrade(4, "ArrowUp", 5, 3), 1);
  assert.equal(proximoNaGrade(2, "End", 5, 3), 4);
  assert.equal(proximoNaGrade(2, "a", 5, 3), null);
  assert.equal(proximoNaGrade(0, "ArrowRight", 0, 3), null);
});

function carregadorDeTeste() {
  const pedidos: { id: string; versao: number; resolver(m: Miniatura): void; recusar(): void }[] = [];
  const aplicadas: [string, string | null][] = [];
  const carregador = criarCarregador(
    (id, versao) => new Promise((resolver, rejeitar) => { pedidos.push({ id, versao, resolver, recusar: () => rejeitar(new Error("fechou")) }); }),
    (id, imagem) => aplicadas.push([id, imagem]),
  );
  return { carregador, pedidos, aplicadas };
}
const passar = () => new Promise((r) => setTimeout(r, 0));

test("miniatura só de quem está à vista, uma por vez, e de novo só quando a versão sobe", async () => {
  const t = carregadorDeTeste();
  t.carregador.querer("f1", 1);
  assert.equal(t.pedidos.length, 0, "fora da vista não se captura");
  t.carregador.visivel("f1", true);
  t.carregador.querer("f1", 1);
  assert.equal(t.pedidos.length, 1);
  t.carregador.querer("f1", 2); // chegou a versão nova com o pedido em voo
  assert.equal(t.pedidos.length, 1);
  t.pedidos[0]!.resolver({ id: "f1", versao: 1, imagem: "a" });
  await passar();
  assert.deepEqual(t.aplicadas, [["f1", "a"]]);
  assert.equal(t.pedidos.length, 2);
  assert.equal(t.pedidos[1]!.versao, 2);
  t.pedidos[1]!.resolver({ id: "f1", versao: 2, imagem: "b" });
  await passar();
  t.carregador.querer("f1", 2);
  assert.equal(t.pedidos.length, 2);
  t.carregador.visivel("f1", false);
  t.carregador.querer("f1", 3);
  assert.equal(t.pedidos.length, 2);
});

test("recusa não fica repetindo, e a resposta de quem saiu é descartada", async () => {
  const t = carregadorDeTeste();
  t.carregador.visivel("f1", true);
  t.carregador.querer("f1", 1);
  t.pedidos[0]!.recusar();
  await passar();
  assert.equal(t.pedidos.length, 1);
  t.carregador.visivel("f2", true);
  t.carregador.querer("f2", 1);
  t.carregador.limpar();
  t.pedidos[1]!.resolver({ id: "f2", versao: 1, imagem: "x" });
  await passar();
  assert.deepEqual(t.aplicadas, []);
});

test("o app de mentira segue as regras do limite e da troca de modo", async () => {
  const modulo = criarModulo<EstadoFalso>(criarCanalFalso({ transmitir: criarTransmitirFalso() }), "transmitir");
  await modulo.obter();
  for (const amigo of modulo.estado!.privacidade!.amigos.slice(0, 5)) await modulo.acao("convidado", { id: amigo.id, marcado: true });
  const sexto = modulo.estado!.privacidade!.amigos[5]!.id;
  await assert.rejects(modulo.acao("convidado", { id: sexto, marcado: true }), (e) => String((e as Error).message).includes("no máximo 5 convidados"));
  await modulo.acao("privada", { ligada: true });
  await assert.rejects(modulo.acao("comecar", { modo: "trocar" }), (e) => String((e as Error).message).includes("A tela mudou"));
  await modulo.acao("comecar", { modo: "preparar" });
  assert.equal(modulo.estado!.modo, "minhaLive");
  assert.ok(modulo.estado!.live!.convidados);
  await modulo.acao("trocar");
  assert.equal(modulo.estado!.modo, "trocar");
  assert.equal(modulo.estado!.privacidade, null);
  await assert.rejects(modulo.acao("selecionar", { id: "f99" }), (e) => String((e as Error).message).includes("fechou"));
});

test("o link da live só é copiado com a live pública", async () => {
  const comLive = async (privada: boolean) => {
    const m = criarModulo<EstadoFalso>(criarCanalFalso({ transmitir: { ...criarTransmitirFalso(), estado: () => noArDeExemplo(privada) } }), "transmitir");
    await m.obter();
    return m;
  };
  await (await comLive(false)).acao("copiarLink", { x: 1, y: 2, largura: 3, altura: 4 });
  await assert.rejects((await comLive(true)).acao("copiarLink", { x: 1, y: 2, largura: 3, altura: 4 }));
});

test("os exemplos cobrem os dois lados da tela", () => {
  assert.equal(preparoDeExemplo().fontes!.itens.length, 6);
  assert.equal(noArDeExemplo(false).live!.convidados, null);
});

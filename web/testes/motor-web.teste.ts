import assert from "node:assert/strict";
import test from "node:test";
import { armazemEmMemoria } from "../src/armazem-web";
import type { VersaoNovidades } from "../src/contrato";
import { CATEGORIAS, categoriasVisiveis, opcoesDaCategoria, semUsoAqui } from "../src/config-modelo";
import { criarMotorWeb } from "../src/motor-web";
import { ErroDeSessao, criarSessaoWeb } from "../src/sessao-web";

const VERSOES: readonly VersaoNovidades[] = [
  { rotulo: "Não lançado", data: null, resumo: "", obrigatoria: false, itens: [{ grupo: "g", titulo: "a", detalhe: "", chave: "k1" }] },
  { rotulo: "0.7.0", data: "2026-12-01", resumo: "", obrigatoria: false, itens: [{ grupo: "g", titulo: "b", detalhe: "", chave: "k2" }] },
];

test("motor web: a versão é a última lançada e as vistas persistem sem repetir", async () => {
  const armazem = armazemEmMemoria();
  const m = criarMotorWeb({ armazem, versoes: VERSOES });
  assert.equal((await m.novidadesObter()).versaoInstalada, "0.7.0");
  assert.equal((await m.novidadesObter()).vistas, null);
  await m.novidadesVistas(["k1"]); await m.novidadesVistas(["k1", "k2"]);
  assert.deepEqual((await criarMotorWeb({ armazem, versoes: VERSOES }).novidadesObter()).vistas, ["k1", "k2"]);
});

test("motor web: só as três opções locais valem; o resto vem bloqueado e a tela o esconde", async () => {
  const m = criarMotorWeb({ armazem: armazemEmMemoria(), versoes: VERSOES });
  const r = await m.configObter();
  assert.deepEqual(Object.keys(r.valores).sort(), ["animacoesLeves", "avisosDesligados", "dicasDeUso"]);
  assert.equal(r.bloqueadas.canalAtualizacao, "Só no app do PC");
  let avisos = 0; m.aoMudarConfig(() => { avisos++; });
  assert.equal(await m.configDefinir("avisosDesligados", true), true);
  assert.equal((await m.configObter()).valores.avisosDesligados, true);
  assert.equal(avisos, 1);
  assert.equal(m.temApp(), false);
  assert.equal(m.podeProcurarAtualizacao(), false);
  assert.equal(opcoesDaCategoria({ opcoes: [{ controle: { tipo: "escolha", chave: "canalAtualizacao" } }] } as never, r).length, 0);
});

test("motor web: toda chave das telas é local ou bloqueada (chave nova do app não vaza para o navegador)", async () => {
  const r = await criarMotorWeb({ armazem: armazemEmMemoria(), versoes: VERSOES }).configObter();
  for (const o of CATEGORIAS.flatMap((c) => c.opcoes)) {
    if (!("chave" in o.controle)) continue;
    assert.ok(r.valores[o.controle.chave] !== undefined || r.bloqueadas[o.controle.chave] !== undefined, o.controle.chave);
  }
});

test("motor web: só as categorias com algo para mostrar no navegador aparecem", async () => {
  const web = criarMotorWeb({ armazem: armazemEmMemoria(), versoes: VERSOES });
  const r = await web.configObter();
  const visiveis = categoriasVisiveis(false);
  assert.deepEqual(visiveis.map((c) => c.id), ["aparencia", "avisos", "sistema"]);
  for (const c of visiveis) assert.ok(opcoesDaCategoria(c, r).some((o) => !semUsoAqui(o, web)), `${c.id} vazia`);
});

test("motor web: o Diagnóstico não existe no navegador", async () => {
  const m = criarMotorWeb({ armazem: armazemEmMemoria(), versoes: VERSOES });
  assert.equal(categoriasVisiveis(m.temApp()).some((c) => c.id === "diagnostico"), false);
  assert.equal(categoriasVisiveis(true).length, CATEGORIAS.length);
  await assert.rejects(m.diagObter());
  await assert.rejects(m.configDefinir("soQuandoMarcarSerie", true));
});

test("motor web: o tema é local, começa em auto e avisa só quando muda", () => {
  const m = criarMotorWeb({ armazem: armazemEmMemoria(), versoes: VERSOES });
  const vistos: string[] = []; m.aoMudarTema((t) => vistos.push(t));
  assert.equal(m.tema(), "auto");
  m.definirTema("claro"); m.definirTema("claro"); m.definirTema("auto");
  assert.deepEqual(vistos, ["claro", "auto"]);
});

test("motor web: abrirTela avisa quem escuta (navegação interna)", async () => {
  const m = criarMotorWeb({ armazem: armazemEmMemoria(), versoes: VERSOES });
  const telas: string[] = []; m.aoAbrirTela((t) => telas.push(t));
  await m.abrirTela("novidades");
  assert.deepEqual(telas, ["novidades"]);
});

const resposta = (status: number, corpo: object): Response => new Response(JSON.stringify(corpo), { status });

test("sessão web: manda X-Streemu-Web, entende deslogada e explica a falha do Worker", async () => {
  const pedidos: { url: string; cab: Record<string, string>; corpo?: string }[] = [];
  let proxima: Response | Error = resposta(200, { logada: false });
  const s = criarSessaoWeb(async (url, i) => { pedidos.push({ url, cab: i.headers as Record<string, string>, corpo: i.body as string | undefined }); if (proxima instanceof Error) throw proxima; return proxima; });
  assert.deepEqual(await s.estado(), { logada: false });
  assert.equal(pedidos[0]?.cab["x-streemu-web"], "1");
  proxima = resposta(200, { conta: "c-1", nome: "Ana", grupos: [] });
  assert.equal((await s.entrar("tok", "Ana")).logada, true);
  assert.deepEqual(JSON.parse(pedidos[1]?.corpo ?? "{}"), { token: "tok", nome: "Ana" });
  proxima = resposta(403, { erro: "origem", texto: "Recarregue a página." });
  await assert.rejects(s.sair(), (e: unknown) => e instanceof ErroDeSessao && e.codigo === "origem" && e.status === 403);
  proxima = new Error("rede");
  await assert.rejects(s.estado(), (e: unknown) => e instanceof ErroDeSessao && e.codigo === "servidor_indisponivel");
});

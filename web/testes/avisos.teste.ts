// A central do sino (avisos-modelo.ts) sobre o app de mentira: quando aparece, quando fecha e o que volta para o app.
import assert from "node:assert/strict";
import test from "node:test";
import { criarControleDosAvisos, iconeDaAtividade, type EstadoDosAvisos, type VistaDosAvisos } from "../src/avisos-modelo";
import { criarModulo } from "../src/modulo";
import { criarCanalFalso, type ModuloFalso } from "../src/modulos-falsos/canal";
import { avisosFalso } from "../src/modulos-falsos/avisos";

const aberta = (sobre: string): ModuloFalso<EstadoDosAvisos & { fechou: unknown[] }> => ({
  estado: () => ({ ...avisosFalso.estado(), aberta: true, sobre, fechou: [] }),
  acoes: {
    ...(avisosFalso.acoes as ModuloFalso<EstadoDosAvisos & { fechou: unknown[] }>["acoes"]),
    fechar: (e, d) => { e.fechou.push(d); (e as { aberta: boolean }).aberta = false; },
  },
});

const depois = (): Promise<void> => new Promise((r) => setTimeout(r, 0));

function montar(sobre: string) {
  const modulo = criarModulo<EstadoDosAvisos & { fechou: unknown[] }>(criarCanalFalso({ avisos: aberta(sobre) }), "avisos");
  const vistas: VistaDosAvisos[] = [];
  const falhas: unknown[] = [];
  const controle = criarControleDosAvisos(modulo, (v) => vistas.push(v), (e) => falhas.push(e));
  return { modulo, controle, falhas, central: () => vistas.at(-1)?.central === true };
}

test("a central só aparece sobre a tela em que o app a abriu", async () => {
  const t = montar("mumu");
  t.controle.telaAberta("mumu");
  t.controle.iniciar();
  await depois();
  assert.equal(t.central(), true);
});

test("fechar pela pessoa esconde na hora e só fecha, sem pedir troca de tela", async () => {
  const t = montar("mumu");
  t.controle.telaAberta("mumu");
  t.controle.iniciar();
  await depois();
  t.controle.fechar();
  assert.equal(t.central(), false);
  await depois();
  assert.deepEqual(t.modulo.estado?.fechou, [{}]);
});

test("trocar de tela ou sair da casca fecha", async () => {
  for (const sair of ["trocar", "sair"]) {
    const t = montar("mumu");
    t.controle.telaAberta("mumu");
    t.controle.iniciar();
    await depois();
    if (sair === "trocar") t.controle.telaAberta("apoiar"); else t.controle.saiu();
    assert.equal(t.central(), false);
    await depois();
    assert.deepEqual(t.modulo.estado?.fechou, [{}]);
  }
});

test("silenciar, ligar, tema e faixas vão ao app; uma recusa vira aviso", async () => {
  const t = montar("mumu");
  t.controle.telaAberta("mumu");
  t.controle.iniciar();
  await depois();
  t.controle.agir("silenciar", { prazo: 1 });
  await depois();
  assert.equal(t.modulo.estado?.silencio.ativo, true);
  t.controle.agir("ligar");
  await depois();
  assert.equal(t.modulo.estado?.silencio.ativo, false);
  t.controle.agir("nao.existe");
  await depois();
  assert.equal(t.falhas.length, 1);
});

test("cada tipo de atividade tem um ícone", () => {
  assert.equal(iconeDaAtividade("live"), "transmitir");
  assert.equal(iconeDaAtividade("filme"), "cinema");
  assert.equal(iconeDaAtividade("assistindo"), "olho");
  assert.equal(iconeDaAtividade("entrou"), "grupos");
});

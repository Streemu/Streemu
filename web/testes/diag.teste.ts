// Testes do Diagnóstico das Configurações (F9) sem navegador: os textos e o modelo (resumo, escolhas, linha do histórico), os comandos do motor da ponte (envelope e evento) e o motor falso.
// A tela com DOM de verdade é conferida pelo --ponte-check do app (página real) e pelas fotos; aqui só o que roda em Node. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import { categoriaPorId } from "../src/config-modelo";
import type { EnvioDoHistorico, RespostaDiagnostico } from "../src/contrato";
import {
  ACOES, AVISO_DO_ANONIMO, FRASE_DE_PRIVACIDADE, LINHA_DA_IA, MODOS, OPCOES_DE_MODO, linhaDoEnvio, modoVizinho, motivoEmTexto, resumoDe, rotuloDeMarcar, tamanhoEmTexto,
} from "../src/diag-modelo";
import { criarMotorFalso, DIAGNOSTICO_PADRAO } from "../src/motor-falso";
import { criarMotorPonte } from "../src/motor-ponte";
import { ErroDaPonte, criarPonte } from "../src/ponte";
import type { Transporte } from "../src/ponte";

interface TransporteFalso extends Transporte {
  readonly enviadas: Array<Record<string, unknown>>;
  chegou(mensagem: unknown): void;
}

function transporteFalso(): TransporteFalso {
  const enviadas: Array<Record<string, unknown>> = [];
  const ouvintes = new Set<(mensagem: unknown) => void>();
  return {
    enviadas,
    enviar(mensagem) { enviadas.push(mensagem as Record<string, unknown>); },
    aoReceber(ouvinte) { ouvintes.add(ouvinte); return () => { ouvintes.delete(ouvinte); }; },
    chegou(mensagem) { for (const o of [...ouvintes]) o(mensagem); },
  };
}

const RESPOSTA: RespostaDiagnostico = {
  modo: "anonimo", estado: "ok", ultimoOkUtc: "2026-12-08T13:05:00Z", soQuandoMarcar: true, atalho: "Ctrl+Alt+B",
  historico: [{ id: "a1b2c3d4e5f6", quandoUtc: "2026-12-08T01:40:00Z", motivo: "marcou", anonimo: true, arquivos: 3, kb: 842 }],
};

// ---------------------------------------------------------------- o modelo

test("a categoria Diagnóstico tem tela própria e deixa de ser só a frase de que ainda não chegou", () => {
  const c = categoriaPorId("diagnostico")!;
  assert.equal(c.telaPropria, "diagnostico");
  assert.equal(c.aindaNaoChegou, undefined);
  assert.equal(c.abrirNoApp, "diagnostico");
});

test("os textos obrigatórios da spec 018 estão na tela: a frase de privacidade, o aviso do anônimo e a linha da IA", () => {
  assert.ok(FRASE_DE_PRIVACIDADE.includes("sem IP ou senhas") && FRASE_DE_PRIVACIDADE.includes("Desligado, nenhum log nem dado do PC sai"));
  assert.ok(AVISO_DO_ANONIMO.includes("Anônimo não é anonimato completo"));
  assert.ok(LINHA_DA_IA.includes("ferramentas de IA") && LINHA_DA_IA.includes("sem o seu nome"));
});

test("as três escolhas são as da 018, na ordem, cada uma com a dica", () => {
  assert.deepEqual(MODOS, ["ligado", "anonimo", "desligado"]);
  assert.deepEqual(OPCOES_DE_MODO.map((o) => o.modo), [...MODOS]);
  assert.deepEqual(OPCOES_DE_MODO.map((o) => o.rotulo), ["Enviar diagnóstico", "Enviar diagnóstico anônimo", "Não enviar"]);
  assert.ok(OPCOES_DE_MODO.every((o) => o.dica.length > 20));
  assert.deepEqual([...ACOES], ["marcar", "verEnviado", "sobre", "copiarRelatorio", "abrirPastaLogs"]);
});

test("a seta passa de uma escolha à vizinha e dá a volta nas pontas", () => {
  assert.equal(modoVizinho("ligado", 1), "anonimo");
  assert.equal(modoVizinho("desligado", 1), "ligado");
  assert.equal(modoVizinho("ligado", -1), "desligado");
  assert.equal(modoVizinho("anonimo", -1), "ligado");
});

test("o resumo diz o estado com os títulos do app e a hora do último contato só quando está em dia", () => {
  assert.deepEqual(resumoDe({ estado: "preparando", ultimoOkUtc: null }), { tom: "neutro", titulo: "Preparando diagnóstico", detalhe: "Ainda sem confirmação do servidor. Se você acabou de mudar a escolha, ela vale a partir da próxima abertura." });
  assert.ok(!resumoDe({ estado: "preparando", ultimoOkUtc: null }).detalhe.includes("primeiro envio"), "preparando não afirma o que o app não sabe");
  const ok = resumoDe({ estado: "ok", ultimoOkUtc: "2026-12-08T13:05:00Z" }, () => "10:05");
  assert.equal(ok.tom, "ok");
  assert.equal(ok.titulo, "Diagnóstico em dia");
  assert.ok(ok.detalhe.startsWith("Envio confirmado pelo servidor.") && ok.detalhe.includes("10:05"));
  assert.equal(resumoDe({ estado: "ok", ultimoOkUtc: null }).detalhe, "Envio confirmado pelo servidor.");
  assert.equal(resumoDe({ estado: "erro", ultimoOkUtc: null }).tom, "erro");
  assert.equal(resumoDe({ estado: "desligado", ultimoOkUtc: "2026-12-08T13:05:00Z" }).titulo, "Diagnóstico desligado");
});

test("o histórico se escreve como a lista do app: data, motivo em português, (anônimo), arquivos e tamanho", () => {
  assert.equal(motivoEmTexto("marcou"), "você marcou um problema");
  assert.equal(motivoEmTexto("falhaGrave"), "falha grave do app");
  assert.equal(motivoEmTexto("problemaNaLive"), "problema que durou na live");
  assert.equal(motivoEmTexto("pedidoDeAmigo"), "um amigo da live marcou um problema");
  assert.equal(motivoEmTexto("outro"), "envio da série da live");
  assert.equal(motivoEmTexto("qualquer" as never), "envio da série da live", "motivo que a página não conhece não vira texto do app");
  assert.equal(tamanhoEmTexto(842), "842 KB");
  assert.equal(tamanhoEmTexto(1536), "1,5 MB");
  assert.equal(tamanhoEmTexto(1024), "1 MB");
  const e: EnvioDoHistorico = { id: "x", quandoUtc: "2026-12-08T01:40:00Z", motivo: "marcou", anonimo: true, arquivos: 3, kb: 842 };
  // a data sai no fuso de quem olha: confere o desenho, não a hora
  assert.ok(/^\d{2}\/\d{2} \d{2}:\d{2} · você marcou um problema \(anônimo\) · 3 arquivo\(s\), 842 KB$/.test(linhaDoEnvio(e)), linhaDoEnvio(e));
  assert.ok(/^\d{2}\/\d{2} \d{2}:\d{2} · você marcou um problema · 3 arquivo\(s\), 842 KB$/.test(linhaDoEnvio({ ...e, anonimo: false })));
  assert.ok(linhaDoEnvio({ ...e, quandoUtc: "sem-data" }).startsWith(" · "), "data fora do formato não vira texto estranho");
});

test("o botão de marcar leva o atalho que o app disse, e só ele", () => {
  assert.equal(rotuloDeMarcar("Ctrl+Alt+B"), "Marcar problema (Ctrl+Alt+B)");
  assert.equal(rotuloDeMarcar(undefined), "Marcar problema");
});

// ---------------------------------------------------------------- o motor da ponte

test("diagObter pede diag.obter com {} e devolve o que o app respondeu", async () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  const motor = criarMotorPonte(ponte);
  const promessa = motor.diagObter();
  assert.equal(t.enviadas[0]!["tipo"], "diag.obter");
  assert.deepEqual(t.enviadas[0]!["dados"], {});
  t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: true, dados: RESPOSTA });
  assert.deepEqual(await promessa, RESPOSTA);
  ponte.encerrar();
});

test("diagDefinirModo manda o modo e devolve o que ficou; recusa vira ErroDaPonte", async () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  const motor = criarMotorPonte(ponte);
  const a = motor.diagDefinirModo("desligado");
  assert.equal(t.enviadas[0]!["tipo"], "diag.definirModo");
  assert.deepEqual(t.enviadas[0]!["dados"], { modo: "desligado" });
  t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: true, dados: { modo: "desligado" } });
  assert.equal(await a, "desligado");
  const b = motor.diagDefinirModo("anonimo");
  t.chegou({ v: 1, re: t.enviadas[1]!["id"], ok: false, erro: { codigo: "valor_invalido", frase: "O estado do diagnóstico tem que ser ligado, anônimo ou desligado." } });
  await assert.rejects(b, (e) => e instanceof ErroDaPonte && e.codigo === "valor_invalido");
  ponte.encerrar();
});

test("diagAcao manda a ação da lista, e o interruptor da série vai por config.definir", async () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  const motor = criarMotorPonte(ponte);
  const a = motor.diagAcao("copiarRelatorio");
  assert.equal(t.enviadas[0]!["tipo"], "diag.acao");
  assert.deepEqual(t.enviadas[0]!["dados"], { acao: "copiarRelatorio" });
  t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: true, dados: {} });
  await a;
  // o app recusa quando a ação não deu certo (ex.: a área de transferência presa): a página recebe o erro e não afirma "copiado"
  const falha = motor.diagAcao("copiarRelatorio");
  t.chegou({ v: 1, re: t.enviadas[1]!["id"], ok: false, erro: { codigo: "requisicao_invalida", frase: "Não consegui copiar o relatório. Feche o programa que está usando a área de transferência e tente de novo." } });
  await assert.rejects(falha, (e) => e instanceof ErroDaPonte && e.frase.startsWith("Não consegui copiar"));
  const b = motor.configDefinir("soQuandoMarcarSerie", true);
  assert.equal(t.enviadas[2]!["tipo"], "config.definir");
  assert.deepEqual(t.enviadas[2]!["dados"], { chave: "soQuandoMarcarSerie", valor: true });
  t.chegou({ v: 1, re: t.enviadas[2]!["id"], ok: true, dados: { valor: true } });
  assert.equal(await b, true);
  ponte.encerrar();
});

test("diag.mudou chega a quem escuta e para de chegar depois de cancelar", () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  const motor = criarMotorPonte(ponte);
  const vistas: RespostaDiagnostico[] = [];
  const parar = motor.aoMudarDiag((r) => vistas.push(r));
  t.chegou({ v: 1, tipo: "diag.mudou", dados: RESPOSTA });
  assert.deepEqual(vistas, [RESPOSTA]);
  parar();
  t.chegou({ v: 1, tipo: "diag.mudou", dados: RESPOSTA });
  assert.equal(vistas.length, 1);
  ponte.encerrar();
});

// ---------------------------------------------------------------- o motor falso

test("o motor falso guarda o modo, avisa quem escuta e a opção da série e o Diagnóstico andam juntos", async () => {
  const motor = criarMotorFalso(null);
  assert.deepEqual(await motor.diagObter(), DIAGNOSTICO_PADRAO);
  const vistas: RespostaDiagnostico[] = [];
  motor.aoMudarDiag((r) => vistas.push(r));
  assert.equal(await motor.diagDefinirModo("desligado"), "desligado");
  assert.equal(vistas.length, 1);
  assert.equal((await motor.diagObter()).estado, "desligado");
  assert.equal(await motor.diagDefinirModo("desligado"), "desligado");
  assert.equal(vistas.length, 1, "o mesmo modo não avisa de novo");
  assert.equal(await motor.diagDefinirModo("anonimo"), "anonimo");
  assert.equal((await motor.diagObter()).estado, "preparando", "trocar o modo devolve preparando, como o app");
  assert.equal(vistas.length, 2);
  await motor.diagDefinirModo("desligado");
  assert.equal(vistas.length, 3);
  assert.equal(await motor.configDefinir("soQuandoMarcarSerie", true), true);
  assert.equal((await motor.diagObter()).soQuandoMarcar, true);
  assert.equal(vistas.length, 4);
  assert.equal(DIAGNOSTICO_PADRAO.modo, "ligado", "o padrão não pode ser mexido por uma instância");
  assert.equal(DIAGNOSTICO_PADRAO.soQuandoMarcar, false);
  await motor.diagAcao("marcar"); // no navegador de prova não há app: aceita sem efeito
});

test("o histórico fictício do motor falso não leva caminho, nome nem endereço", () => {
  const texto = JSON.stringify(DIAGNOSTICO_PADRAO);
  assert.ok(!/[A-Za-z]:\\|\/Users\/|\d+\.\d+\.\d+\.\d+/.test(texto));
  assert.ok(DIAGNOSTICO_PADRAO.historico.every((e) => /^[A-Za-z0-9_-]{1,32}$/.test(e.id)));
});

// As reações na live (spec 041): regras puras, a tecla R, os pedidos do campo e da conversa (com o app de mentira) e as chaves de configuração. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import { CATEGORIAS, EDITAVEIS, semUsoAqui } from "../src/config-modelo";
import { criarModulo } from "../src/modulo";
import { criarCanalFalso } from "../src/modulos-falsos/canal";
import { criarPalcoFalso, palcoDeExemplo, type PalcoFalso } from "../src/modulos-falsos/palco";
import { conversaDeExemplo, criarReacoesFalso, type ReacoesFalso } from "../src/modulos-falsos/reacoes";
import { armazemEmMemoria } from "../src/armazem-web";
import { criarMotorFalso, CONFIG_PADRAO } from "../src/motor-falso";
import { criarMotorWeb } from "../src/motor-web";
import { ErroDaPonte } from "../src/ponte";
import { criarComandos } from "../src/telas/palco-barra";
import { teclaDoPalco, type EstadoDoPalcoWeb } from "../src/telas/palco-modelo";
import { alvoDaTecla } from "../src/telas/palco-regras";
import {
  EMOJIS_RAPIDOS, MAXIMO_DO_TEXTO, campoNoEstadoNovo, estaNoFim, fraseDeConversaVazia, limitarTexto, ondeReagir, quantosEmojis, textoParaEnviar,
} from "../src/telas/reacoes-modelo";

test("reações: o texto vai até 140 unidades sem partir um emoji composto", () => {
  assert.equal(limitarTexto("oi"), "oi");
  assert.equal(limitarTexto("a".repeat(200)).length, MAXIMO_DO_TEXTO);
  const familia = "👨‍👩‍👧"; // 8 unidades UTF-16
  assert.equal(limitarTexto("a".repeat(135) + familia), "a".repeat(135), "não cabe inteiro: sai inteiro");
  assert.equal(limitarTexto("a".repeat(132) + familia), "a".repeat(132) + familia);
  assert.equal(limitarTexto("a".repeat(137) + "🇧🇷"), "a".repeat(137));
  assert.equal(limitarTexto("uma\r\nduas\ntrês"), "uma duas três", "uma linha só");
  assert.equal(textoParaEnviar("   "), "");
  assert.equal(textoParaEnviar("  oi  "), "oi");
});

test("reações: os emojis de um clique diminuem com a barra e nunca passam dos seis", () => {
  assert.equal(quantosEmojis(704), EMOJIS_RAPIDOS.length, "a faixa solta leva todos");
  assert.ok(quantosEmojis(400) > 0 && quantosEmojis(400) < 6);
  assert.equal(quantosEmojis(250), 0);
  assert.equal(quantosEmojis(Number.NaN), 0);
});

test("reações: estado novo do palco mantém o que foi digitado; só outra live apaga", () => {
  assert.equal(campoNoEstadoNovo(null, "p1"), "manter");
  assert.equal(campoNoEstadoNovo("p1", "p1"), "manter", "também quando a live para de aceitar: as letras não podem virar atalho");
  assert.equal(campoNoEstadoNovo("p1", "p2"), "limpar");
});

test("reações: em tela cheia e na janela pequena o campo é o da faixa", () => {
  const live = { id: "p1", reacoes: true, pequena: false };
  assert.equal(ondeReagir(live, null), "barra");
  assert.equal(ondeReagir(live, "p1"), "compor");
  assert.equal(ondeReagir({ ...live, pequena: true }, null), "compor");
  assert.equal(ondeReagir({ ...live, reacoes: false }, null), null);
  assert.equal(ondeReagir(undefined, null), null);
});

test("reações: R reage na live em foco; digitando ou com Ctrl/Alt/Win não", () => {
  assert.deepEqual(teclaDoPalco("r", "peca", false), { tipo: "reagir" });
  assert.deepEqual(teclaDoPalco("R", "deslizante", false), { tipo: "reagir" });
  assert.equal(teclaDoPalco("r", "texto", false), null);
  assert.equal(teclaDoPalco("r", "peca", true), null);
  const s = { pecaFocada: null, telaCheia: null, noPalco: ["p1", "p2"], foco: "p2" };
  assert.equal(alvoDaTecla("reagir", s), "p2");
  assert.equal(alvoDaTecla("reagir", { ...s, pecaFocada: "p1" }), "p1");
});

test("reações: a recusa devolve a frase e o que foi aceito não devolve nada; compor vira gesto", async () => {
  const falso = criarPalcoFalso(() => { const e = palcoDeExemplo("2"); e.lives[0] = { ...e.lives[0]!, reagirNovo: true }; return e; });
  const armazem = criarModulo<EstadoDoPalcoWeb>(criarCanalFalso({ palco: falso }), "palco");
  let noTopo = "";
  const comandos = criarComandos(armazem, (frase) => { noTopo += frase; });
  assert.equal(await comandos.reagir("p1", "oi"), null);
  assert.equal(await comandos.reagir("p2", "oi"), "Espere um instante.", "a segunda live não aceita");
  assert.equal(noTopo, "", "a frase fica junto do campo, não no topo");
  // a aura do botão some quando o campo abre
  const novidade = async (): Promise<boolean> => (await armazem.obter() as unknown as PalcoFalso).lives[0]!.reagirNovo;
  assert.equal(await novidade(), true);
  comandos.abriuReagir("p1");
  await new Promise((r) => setTimeout(r, 0));
  assert.equal(await novidade(), false);
  await armazem.acao("compor", { id: "p1" });
  await armazem.acao("mostrarReacoes", { ligado: false });
  const estado = await armazem.obter() as unknown as PalcoFalso;
  assert.equal(estado.gesto?.tipo, "reagir");
  assert.equal(estado.gesto?.id, "p1");
  assert.equal(estado.mostrarReacoes, false);
});

test("reações: a conversa envia, silencia, volta a ouvir e liga e desliga", async () => {
  const falso = criarReacoesFalso(() => conversaDeExemplo());
  const armazem = criarModulo<ReacoesFalso>(criarCanalFalso({ reacoes: falso }), "reacoes");
  await armazem.obter();
  await armazem.acao("enviar", { texto: "oi" });
  await armazem.acao("enviar", { texto: "oi" });
  assert.equal(armazem.estado?.mensagens.at(-1)?.vezes, 2);
  await armazem.acao("silenciar", { n: 1 });
  assert.ok(armazem.estado?.silenciados.some((s) => s.nome === "Ana"));
  await armazem.acao("dessilenciar", { id: armazem.estado!.silenciados.find((s) => s.nome === "Ana")!.id });
  assert.ok(!armazem.estado?.silenciados.some((s) => s.nome === "Ana"));
  await armazem.acao("permitir", { ligado: false });
  await armazem.acao("mostrar", { ligado: false });
  assert.equal(armazem.estado?.permitidas, false);
  assert.equal(armazem.estado?.naMinhaTela, false);
  await assert.rejects(armazem.acao("enviar", { texto: "x" }), (e) => e instanceof ErroDaPonte);
});

test("reações: a lista só rola sozinha no fim, e o vazio diz o motivo", () => {
  assert.equal(estaNoFim(100, 200, 300), true);
  assert.equal(estaNoFim(0, 200, 300), false);
  assert.equal(fraseDeConversaVazia({ podem: 0 }), "Ninguém assistindo pode reagir agora.");
  assert.equal(fraseDeConversaVazia({ podem: 2 }), "Ninguém mandou nada ainda.");
});

test("reações: as cinco chaves estão nas listas, no padrão de prova e fora do navegador", async () => {
  const chaves = ["reacoesPermitidas", "reacoesNaMinhaTela", "reacoesDosOutros", "reacoesCanto", "reacoesTamanho"] as const;
  const web = await criarMotorWeb({ armazem: armazemEmMemoria(), versoes: [] }).configObter();
  for (const c of chaves) {
    assert.ok(EDITAVEIS.includes(c), `${c} fora das editáveis`);
    assert.ok(CONFIG_PADRAO.valores[c] !== undefined, `${c} sem padrão de prova`);
    assert.ok(web.bloqueadas[c] !== undefined, `${c} devia ser só do app`);
  }
  assert.equal(CONFIG_PADRAO.valores.reacoesCanto, "esquerdaMeio");
  const ver = CATEGORIAS.flatMap((c) => c.opcoes).find((o) => o.id === "reacoes-ver")!;
  assert.equal(semUsoAqui(ver, { temApp: () => false, podeProcurarAtualizacao: () => false }), true);
  assert.equal(semUsoAqui(ver, criarMotorFalso(null)), false);
});

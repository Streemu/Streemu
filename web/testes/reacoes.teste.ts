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
  EMOJIS_RAPIDOS, MAXIMO_DO_TEXTO, cabeOBotaoDosEmotes, campoNoEstadoNovo, codigoDoEmote, estaNoFim, fraseDeConversaVazia, inserirEmote, limitarTexto, ondeReagir, partirEmEmotes,
  quantosEmojis, semSoltarDoFim, textoParaEnviar,
} from "../src/telas/reacoes-modelo";
import { ANIMAR_NA_CHEGADA_MS, RESERVA, voltasPara } from "../src/telas/emotes-modelo";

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

test("reações: só o código exato vira emote, e juntar os pedaços devolve o texto", () => {
  const partes = (t: string): string => partirEmEmotes(t).map((p) => (p.emote === null ? p.texto : `<${p.emote}>`)).join("|");
  assert.equal(partes(""), "");
  assert.equal(partes("oi :smug: tudo"), "oi |<smug>| tudo");
  assert.equal(partes(":smug::jam:"), "<smug>|<jam>");
  assert.equal(partes("a:smug:b"), "a|<smug>|b");
  assert.equal(partes(":smug:jam:"), "<smug>|jam:");
  for (const t of [":Smug:", ": smug :", ":smu:", ":smug", "::"]) assert.equal(partes(t), t, "continua texto");
  for (const e of RESERVA.globais) assert.equal(partes(codigoDoEmote(e.nome)), `<${e.nome}>`);
  assert.equal(partes("às 10:30:45"), "às 10:30:45", "horário não é emote");
  const torto = "x :wajaja:: :nada: 🔥:nerd:";
  assert.equal(partirEmEmotes(torto).map((p) => p.texto).join(""), torto);
});

test("reações: a animação de um emote dá voltas inteiras e cobre o tempo pedido", () => {
  for (const { nome, quadros, ms } of RESERVA.globais) {
    if (quadros === undefined || ms === undefined) continue;
    const v = voltasPara(quadros, ms, ANIMAR_NA_CHEGADA_MS);
    assert.ok(Number.isInteger(v) && v * quadros * ms >= ANIMAR_NA_CHEGADA_MS && (v - 1) * quadros * ms < ANIMAR_NA_CHEGADA_MS, `${nome}: ${v}`);
  }
  assert.equal(voltasPara(6, 45, 1), 1);
  assert.equal(voltasPara(0, 0, 5_000), 0, "o que não se mexe");
});

test("reações: o corte em 140 tira o código partido inteiro", () => {
  assert.equal(limitarTexto("a".repeat(136) + ":smug:"), "a".repeat(136));
  assert.equal(limitarTexto("a".repeat(134) + ":smug:"), "a".repeat(134) + ":smug:", "cabe justo");
  assert.equal(limitarTexto("a".repeat(135) + ":smug: fim"), "a".repeat(135));
  assert.equal(limitarTexto("a".repeat(136) + ":nada:"), "a".repeat(136) + ":nad", "código desconhecido é texto comum");
});

test("reações: o emote entra no cursor com espaço em volta, ou não entra", () => {
  assert.deepEqual(inserirEmote("oi", 2, 2, "jam"), { texto: "oi :jam:", cursor: 8 });
  assert.deepEqual(inserirEmote("oi", 0, 0, "jam"), { texto: ":jam: oi", cursor: 6 });
  assert.deepEqual(inserirEmote("oi tudo", 3, 3, "jam"), { texto: "oi :jam: tudo", cursor: 9 });
  assert.deepEqual(inserirEmote("boa XX demais", 4, 6, "jam"), { texto: "boa :jam: demais", cursor: 9 }, "troca a seleção");
  assert.equal(inserirEmote("a".repeat(134), 134, 134, "jam")?.texto.length, MAXIMO_DO_TEXTO);
  assert.equal(inserirEmote("a".repeat(135), 135, 135, "jam"), null);
});

test("reações: os emojis de um clique diminuem com a barra e nunca passam dos seis", () => {
  assert.equal(quantosEmojis(704), EMOJIS_RAPIDOS.length, "a faixa solta leva todos");
  assert.ok(quantosEmojis(400) > 0 && quantosEmojis(400) < 6);
  assert.equal(quantosEmojis(250), 0);
  assert.equal(quantosEmojis(Number.NaN), 0);
  assert.equal(cabeOBotaoDosEmotes(296), true);
  assert.equal(cabeOBotaoDosEmotes(295), false, "nem o botão cabe");
  assert.equal(quantosEmojis(329), 0, "o botão conta na largura");
  assert.equal(quantosEmojis(330), 1);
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

test("reações: a conversa que estava no fim continua no fim quando as linhas crescem", () => {
  const lista = { scrollTop: 200, clientHeight: 100, scrollHeight: 300 };
  semSoltarDoFim(lista, () => { lista.scrollHeight = 340; }); // a imagem chegou e a linha cresceu, sem mensagem nova
  assert.equal(lista.scrollTop, 340);
  lista.scrollTop = 40; // subiu para reler
  semSoltarDoFim(lista, () => { lista.scrollHeight = 380; });
  assert.equal(lista.scrollTop, 40);
});

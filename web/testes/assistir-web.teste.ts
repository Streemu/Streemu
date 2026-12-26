import assert from "node:assert/strict";
import test from "node:test";
import { assistirWeb, type CandidatoIce, type EstadoDeAssistir, type EventosDoPar, type LiveAlvo, type ParDeMidia } from "../src/assistir-web";

const MIDIA = {} as MediaStream;
const c = (n: number): CandidatoIce => ({ candidato: `candidate:${n}`, sdpMid: "0", linha: 0 });
/** Deixa as promessas já resolvidas andarem. */
const assentar = (): Promise<void> => new Promise((ok) => setTimeout(ok, 0));

function montar(alvo: Partial<LiveAlvo> = {}, par: Partial<ParDeMidia> = {}) {
  const enviados: { para: string; msg: Record<string, unknown>; cx: string | undefined }[] = [];
  const avisos: unknown[][] = [], estados: EstadoDeAssistir[] = [], feito: string[] = [];
  const agendados: { acao: () => void; ms: number; vivo: boolean }[] = [];
  let eventos!: EventosDoPar;
  const falso: ParDeMidia = {
    ofertar: async () => { eventos.aoCandidato(c(1)); return "oferta"; },
    aceitar: async (sdp) => { feito.push(`aceitar ${sdp}`); },
    candidato: async (x) => { feito.push(x.candidato); },
    fechar: () => { feito.push("fechar"); },
    ...par,
  };
  const assistir = assistirWeb({
    alvo: { conta: "c-a", apelido: "Ana", sala: "sala1", proto: 1, ...alvo },
    sessao: "s1",
    sala: { enviar: (para, msg, cx) => { enviados.push({ para, msg, cx }); return true; }, avisarQueAssiste: (...a) => { avisos.push(a); return true; } },
    abrirPar: async (e) => { eventos = e; return falso; },
    aoMudar: (e) => estados.push(e),
    agendar: (acao, ms) => { const item = { acao, ms, vivo: true }; agendados.push(item); return () => { item.vivo = false; }; },
  });
  const receber = (msg: Record<string, unknown>, cx = "CX1", de = "c-a"): void => assistir.receberDe(de, { sessao: "s1", ...msg }, cx);
  const vencer = (): number => { const item = agendados.filter((a) => a.vivo).at(-1)!; item.vivo = false; item.acao(); return item.ms; };
  const motivo = (): string => { const e = estados.at(-1)!; return e.tipo === "encerrado" ? e.motivo : ""; };
  return { assistir, enviados, avisos, estados, feito, agendados, receber, vencer, motivo, eventos: () => eventos, tipos: () => estados.map((e) => e.tipo) };
}

test("assistir: oferta antes dos candidatos, resposta com cx, mídia e aviso uma vez só", async () => {
  const m = montar();
  await assentar();
  assert.deepEqual(m.enviados.map((e) => [e.msg.tipo, e.cx]), [["web_oferta", undefined], ["web_candidato", undefined]]);
  assert.deepEqual(m.enviados[0]!.msg, { tipo: "web_oferta", versao: 1, sala: "sala1", sdp: "oferta", sessao: "s1" });
  m.receber({ tipo: "web_candidato", candidato: "candidate:7", sdpMid: "0", linha: 0 }); // chegou antes da resposta
  m.receber({ tipo: "web_resposta", sdp: "resposta" });
  await assentar();
  assert.deepEqual(m.feito, ["aceitar resposta", "candidate:7"]);
  m.eventos().aoCandidato(c(2));
  assert.equal(m.enviados.at(-1)!.cx, "CX1");
  m.eventos().aoConectar(MIDIA);
  m.eventos().aoConectar(MIDIA); // voltou de um "disconnected"
  assert.deepEqual(m.tipos(), ["pedindo", "conectando", "assistindo", "assistindo"]);
  assert.deepEqual(m.avisos, [["c-a", undefined]]);
  assert.equal(m.agendados.some((a) => a.vivo), false);
  m.assistir.parar();
  assert.deepEqual([m.enviados.at(-1)!.msg.tipo, m.enviados.at(-1)!.cx, m.feito.at(-1), m.tipos().at(-1)], ["web_parar", "CX1", "fechar", "parado"]);
});

test("assistir: a privada leva o convite e o aviso escondido", async () => {
  const m = montar({ codigoConvite: "abc" });
  await assentar();
  assert.equal(m.enviados[0]!.msg.codigo_convite, "abc");
  m.receber({ tipo: "web_resposta", sdp: "r" });
  m.eventos().aoConectar(MIDIA);
  assert.deepEqual(m.avisos, [["c-a", "sala1"]]);
});

test("assistir: app sem suporte ou página velha nem pedem", () => {
  for (const [proto, trecho] of [[undefined, "atualizar o app"], [2, "desatualizada"]] as const) {
    const m = montar({ proto });
    assert.ok(m.motivo().includes(trecho), m.motivo());
    assert.equal(m.enviados.length, 0);
  }
});

test("assistir: recusa, parada do anfitrião e live encerrada mostram o motivo e fecham o par", async () => {
  const casos = [
    [(m: ReturnType<typeof montar>) => m.receber({ tipo: "web_recusado", motivo: "Ana já parou de transmitir." }), "já parou"],
    [(m: ReturnType<typeof montar>) => m.receber({ tipo: "web_parar" }), "encerrou"],
    [(m: ReturnType<typeof montar>) => m.assistir.liveEncerrada("c-a"), "foi encerrada"],
    [(m: ReturnType<typeof montar>) => m.assistir.naoEntregue("c-a"), "saiu da sala"],
  ] as const;
  for (const [fim, trecho] of casos) {
    const m = montar();
    await assentar();
    fim(m);
    assert.ok(m.motivo().includes(trecho), `${trecho}: ${m.motivo()}`);
    assert.equal(m.feito.at(-1), "fechar");
    assert.ok(m.enviados.at(-1)!.msg.tipo !== "web_parar");
  }
});

test("assistir: ignora outra conta, outra sessão, outra conexão e a sala que cai com o vídeo no ar", async () => {
  const m = montar();
  await assentar();
  m.receber({ tipo: "web_parar" }, "CX1", "c-outra");
  m.receber({ tipo: "web_parar", sessao: "velha" });
  m.receber({ tipo: "web_resposta", sdp: "r" });
  m.receber({ tipo: "web_parar" }, "CX2");
  m.assistir.liveEncerrada("c-outra");
  m.assistir.naoEntregue("c-a", "CX2");
  m.eventos().aoConectar(MIDIA);
  m.assistir.naoEntregue("c-a", "CX1");
  m.receber({ tipo: "web_resposta", sdp: "outra" }, "CX2");
  m.receber({ tipo: "web_parar" }, "CX2", "c-outra");
  m.receber({ tipo: "web_parar", sessao: "velha" }, "CX2");
  assert.deepEqual(m.tipos(), ["pedindo", "conectando", "assistindo"]);
});

test("assistir: com o vídeo no ar, o fim vale mesmo se a sala do anfitrião voltou com outra conexão", async () => {
  for (const [msg, trecho] of [[{ tipo: "web_parar" }, "encerrou"], [{ tipo: "web_recusado", motivo: "Você abriu esta live em outro navegador." }, "outro navegador"]] as const) {
    const m = montar();
    await assentar();
    m.receber({ tipo: "web_resposta", sdp: "r" });
    m.eventos().aoConectar(MIDIA);
    m.receber(msg, "CX2");
    assert.ok(m.motivo().includes(trecho), m.motivo());
    assert.equal(m.feito.at(-1), "fechar");
  }
});

test("assistir: live pública que sai da lista encerra depois da folga; privada e anfitrião ausente não", async () => {
  const lista = (sala: string | null, id = "c-a") => ({ grupo: { id: "g", nome: "G" }, ausentes: [], membros: [{ id, apelido: "Ana", versao: "1", ao_vivo: sala ? { sala, jogo: "", qualidade: "", desde: 0, assistindo: 0 } : null }] });
  const m = montar();
  await assentar();
  m.receber({ tipo: "web_resposta", sdp: "r" });
  m.eventos().aoConectar(MIDIA);
  m.assistir.membros(lista(null, "c-outra"));
  m.assistir.membros(lista(null)); // reconectando: o `estado` vem logo depois
  m.assistir.membros(lista("sala1"));
  assert.equal(m.agendados.some((a) => a.vivo), false);
  m.assistir.membros(lista("sala2"));
  assert.equal(m.vencer(), 10_000);
  assert.ok(m.motivo().includes("parou de transmitir"), m.motivo());

  const privada = montar({ codigoConvite: "abc" });
  await assentar();
  privada.receber({ tipo: "web_resposta", sdp: "r" });
  privada.eventos().aoConectar(MIDIA);
  privada.assistir.membros(lista(null));
  assert.equal(privada.agendados.some((a) => a.vivo), false);
});

test("assistir: sem resposta e sem conexão estouram o prazo; a falha leva o motivo do TURN", async () => {
  const m = montar();
  await assentar();
  assert.equal(m.vencer(), 15_000);
  assert.ok(m.motivo().includes("não respondeu"));
  assert.equal(m.enviados.at(-1)!.msg.tipo, "web_parar");

  const n = montar({}, { avisoDaRede: "O limite do grupo acabou." });
  await assentar();
  n.receber({ tipo: "web_resposta", sdp: "r" });
  assert.equal(n.vencer(), 20_000);
  assert.ok(n.motivo().includes("O limite do grupo acabou."), n.motivo());

  const caiu = montar();
  await assentar();
  caiu.receber({ tipo: "web_resposta", sdp: "r" });
  caiu.eventos().aoConectar(MIDIA);
  caiu.eventos().aoFalhar();
  assert.ok(caiu.motivo().includes("caiu"));
});

test("assistir: navegador que não oferta explica, e parar antes do par pronto fecha sem mandar nada", async () => {
  const m = montar({}, { ofertar: async () => { throw new Error("sem H.264"); } });
  await assentar();
  assert.ok(m.motivo().includes("navegador"));

  const n = montar();
  n.assistir.parar();
  await assentar();
  assert.deepEqual([n.enviados.length, n.feito.at(-1), n.tipos().at(-1)], [0, "fechar", "parado"]);
});

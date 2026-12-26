import assert from "node:assert/strict";
import test from "node:test";
import { criarGruposWeb } from "../src/grupos-web";
import { PRAZO_PARA_ABRIR_MS, criarSalaWeb, urlDaSala, type EstadoDaSala, type SocketDaSala } from "../src/sala-web";

class SocketFalso implements SocketDaSala {
  readonly enviados: string[] = [];
  fechado = false;
  onopen: SocketDaSala["onopen"] = null;
  onmessage: SocketDaSala["onmessage"] = null;
  onclose: SocketDaSala["onclose"] = null;
  send(texto: string): void { this.enviados.push(texto); }
  close(): void { this.fechado = true; }
  receber(objeto: unknown): void { this.onmessage?.({ data: typeof objeto === "string" ? objeto : JSON.stringify(objeto) }); }
}

function montar() {
  const sockets: SocketFalso[] = [], estados: EstadoDaSala[] = [], recebidos: unknown[][] = [];
  const agendados: { acao: () => void; ms: number; vivo: boolean }[] = [];
  const cxs: string[] = [];
  const sala = criarSalaWeb({
    apelido: "Ana",
    abrirSocket: () => { const s = new SocketFalso(); sockets.push(s); return s; },
    agendar: (acao, ms) => { const item = { acao, ms, vivo: true }; agendados.push(item); return () => { item.vivo = false; }; },
    ouvintes: {
      aoMudarEstado: (e) => estados.push(e),
      aoReceberMembros: (r) => recebidos.push(["membros", r.membros.length]),
      aoReceberDe: (de, apelido, msg, cx) => { recebidos.push(["de", de, apelido, msg.tipo]); if (cx) cxs.push(cx); },
      aoNaoEntregar: (para, cx) => { recebidos.push(["offline", para]); if (cx) cxs.push(cx); },
      aoEncerrarLive: (conta) => recebidos.push(["encerrada", conta]),
    },
  });
  const disparar = (): number => { const item = agendados.filter((a) => a.vivo).at(-1)!; item.vivo = false; item.acao(); return item.ms; };
  return { sala, sockets, estados, recebidos, cxs, agendados, disparar, socket: () => sockets.at(-1)! };
}

test("sala web: manda o ola ao abrir, pinga a cada 25 s e entrega membros, de e offline", () => {
  const m = montar();
  assert.equal(m.sala.enviar("c-x", { tipo: "quero_assistir" }), false);
  m.socket().onopen?.({});
  assert.deepEqual(JSON.parse(m.socket().enviados[0]!), { t: "ola", apelido: "Ana", versao: "web" });
  assert.equal(m.disparar(), 25_000);
  assert.equal(m.socket().enviados.at(-1), "ping");
  assert.equal(m.sala.enviar("c-x", { tipo: "quero_assistir" }), true);
  m.socket().receber("pong");
  m.socket().receber({ t: "membros", membros: [{ id: "c-x" }], ausentes: [], grupo: { id: "g", nome: "G" } });
  m.socket().receber({ t: "de", de: "c-x", apelido: "Bia", msg: { tipo: "aceito" } });
  m.socket().receber({ t: "erro", motivo: "offline", para: "c-y" });
  m.socket().receber({ t: "tipo_novo" });
  assert.deepEqual(m.recebidos, [["membros", 1], ["de", "c-x", "Bia", "aceito"], ["offline", "c-y"]]);
});

test("sala web: o cx do de volta no enviar, e a conexão que saiu não vira conta offline", () => {
  const m = montar();
  m.socket().onopen?.({});
  m.sala.enviar("c-x", { tipo: "web_candidato" }, "ABC");
  assert.deepEqual(JSON.parse(m.socket().enviados.at(-1)!), { t: "para", para: "c-x", cx: "ABC", msg: { tipo: "web_candidato" } });
  m.socket().receber({ t: "de", de: "c-x", apelido: "Bia", cx: "ABC", msg: { tipo: "web_resposta" } });
  m.socket().receber({ t: "erro", motivo: "conexao", para: "c-x", cx: "ABC" });
  assert.deepEqual(m.recebidos, [["de", "c-x", "Bia", "web_resposta"], ["offline", "c-x"]]);
  assert.deepEqual(m.cxs, ["ABC", "ABC"]);
});

test("sala web: avisa que assiste (na sala e na privada) e entrega a live encerrada", () => {
  const m = montar();
  assert.equal(m.sala.avisarQueAssiste("c-x"), false);
  m.socket().onopen?.({});
  m.sala.avisarQueAssiste("c-x");
  m.sala.avisarQueAssiste("c-x", "sala1");
  assert.deepEqual(m.socket().enviados.slice(1).map((t) => JSON.parse(t)), [{ t: "atividade", tipo: "assistindo", alvo: "c-x" }, { t: "assistindo_privada", alvo: "c-x", id: "sala1" }]);
  m.socket().receber({ t: "live_encerrada", conta: "c-x" });
  assert.deepEqual(m.recebidos, [["encerrada", "c-x"]]);
});

test("sala web: queda reconecta de 2 s dobrando até 60 s e volta a 2 s depois de abrir", () => {
  const m = montar();
  const esperas: number[] = [];
  for (let i = 0; i < 7; i++) { m.socket().onclose?.({ code: 1006 }); esperas.push(m.disparar()); }
  assert.deepEqual(esperas, [2000, 4000, 8000, 16000, 32000, 60000, 60000]);
  assert.deepEqual(m.estados[0], { tipo: "reconectando", abriu: false, esperaMs: 2000 });
  m.socket().onopen?.({});
  m.socket().onclose?.({ code: 1001 });
  assert.deepEqual(m.estados.at(-1), { tipo: "reconectando", abriu: true, esperaMs: 2000 });
});

test("sala web: 4000 a 4005 não reconectam; parar também não", () => {
  for (const [codigo, tipo] of [[4000, "outra_aba"], [4003, "removido"], [4004, "sessao"], [4005, "saiu"]] as const) {
    const m = montar();
    m.socket().onopen?.({});
    m.socket().onclose?.({ code: codigo });
    assert.deepEqual(m.estados.at(-1), { tipo });
    assert.equal(m.agendados.some((a) => a.vivo), false, `${codigo} deixou algo agendado`);
  }
  const m = montar();
  m.sala.parar();
  m.socket().onclose?.({ code: 1000 });
  assert.equal(m.socket().fechado, true);
  assert.deepEqual(m.estados, [{ tipo: "parada" }]);
  assert.equal(m.sockets.length, 1);
});

test("sala web: conexão que não abre nem avisa o fecho é largada no prazo e tentada de novo", () => {
  const m = montar();
  const presa = m.socket();
  assert.equal(m.disparar(), PRAZO_PARA_ABRIR_MS);
  assert.equal(presa.fechado, true);
  assert.equal(presa.onclose, null); // o fecho atrasado dela não agenda uma segunda volta
  assert.deepEqual(m.estados, [{ tipo: "reconectando", abriu: false, esperaMs: 2000 }]);
  assert.equal(m.disparar(), 2000);
  assert.equal(m.sockets.length, 2);
});

test("sala web: o endereço sai da origem da página", () => {
  assert.equal(urlDaSala("https://www.streemu.com.br", "ABCDEFGH"), "wss://www.streemu.com.br/web/sala/ABCDEFGH");
  assert.equal(urlDaSala("http://127.0.0.1:8787", "grupo"), "ws://127.0.0.1:8787/web/sala/grupo");
});

test("grupos web: cada operação usa a rota fechada do /web/api, com o corpo que o relay lê", async () => {
  const pedidos: string[] = [];
  const g = criarGruposWeb(async (url, i) => { pedidos.push(`${i.method} ${url} ${i.body ?? ""}`.trim()); return new Response("{}"); });
  await g.obter("ABCDEFGH"); await g.criar("Time", "Ana"); await g.entrar("ABCD-EFGH", "Ana"); await g.sair("ABCDEFGH");
  await g.renomear("ABCDEFGH", "Novo"); await g.novoConvite("ABCDEFGH"); await g.remover("ABCDEFGH", "c-aaaaaaaaaaaa");
  assert.deepEqual(pedidos, [
    "GET /web/api/grupos/ABCDEFGH",
    'POST /web/api/grupos {"nome":"Time","apelido":"Ana"}',
    'POST /web/api/grupos/entrar {"convite":"ABCD-EFGH","apelido":"Ana"}',
    "POST /web/api/grupos/ABCDEFGH/sair {}",
    'POST /web/api/grupos/ABCDEFGH/nome {"nome":"Novo"}',
    "POST /web/api/grupos/ABCDEFGH/convite {}",
    'POST /web/api/grupos/ABCDEFGH/remover {"conta":"c-aaaaaaaaaaaa"}',
  ]);
});

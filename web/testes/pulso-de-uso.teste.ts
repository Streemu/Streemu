// O pulso de uso do navegador (spec 063, F2): a regra (pulso-de-uso.ts) e a ligação dela (modulos-web/uso.ts), com o relógio de mentira e sem DOM.
import assert from "node:assert/strict";
import test from "node:test";

// @ts-expect-error módulo JS puro do relay (sem tipos): o teste passa a mensagem pela validação de verdade
import { normalizarPulso } from "../../relay/uso.js";
import type { PecaDaGrade } from "../src/assistir-grade";
import { ligarUsoWeb, PASSO_DO_USO_MS } from "../src/modulos-web/uso";
import { criarPulsoDeUso, type MensagemDeUso, type PulsoDeUso, type UsoAgora } from "../src/pulso-de-uso";
import type { EstadoDeTransmitir } from "../src/transmitir-web";

const A = "c-aaaaaaaaaaaa", B = "c-bbbbbbbbbbbb";
const MIN0 = 30_000_000;
/** O instante `min` minutos e `seg` segundos depois do começo do teste. */
const t = (min: number, seg = 0): number => (MIN0 + min) * 60_000 + seg * 1000;

const NADA: UsoAgora = { transmite: null, assiste: null };
const ASSISTE: UsoAgora = { transmite: null, assiste: [A] };
const TRANSMITE_SO: UsoAgora = { transmite: [], assiste: null };

/** Passos de `passoS` em `passoS` segundos de `de` até `ate` (inclusive); devolve as mensagens. */
function rodar(pulso: PulsoDeUso, de: number, ate: number, uso: UsoAgora, passoS = 5): MensagemDeUso[] {
  const mensagens: MensagemDeUso[] = [];
  for (let ms = de; ms <= ate; ms += passoS * 1000) {
    const m = pulso.passo(ms, true, uso);
    if (m) mensagens.push(m);
  }
  return mensagens;
}
const minutos = (m: MensagemDeUso | null | undefined): number[] => (m?.m ?? []).map((e) => e.min - MIN0);

test("sai com 5 minutos fechados, no formato que a sala lê", () => {
  const p = criarPulsoDeUso();
  assert.deepEqual(rodar(p, t(0, 30), t(4, 55), ASSISTE), []);
  const m = p.passo(t(5, 0), true, ASSISTE)!;
  assert.equal(m.t, "uso");
  assert.deepEqual(minutos(m), [0, 1, 2, 3, 4]);
  assert.deepEqual(m.m[0], { min: MIN0, r: ["assiste"], com: [A] });
  const seguintes = rodar(p, t(5, 5), t(10, 0), ASSISTE);
  assert.equal(seguintes.length, 1);
  assert.deepEqual(minutos(seguintes[0]), [5, 6, 7, 8, 9]);
});

test("parar antes dos 5 minutos manda o que há, com o minuto em curso só depois de 10 s dele", () => {
  const p = criarPulsoDeUso();
  rodar(p, t(0), t(2, 20), TRANSMITE_SO);
  const m = p.passo(t(2, 25), true, NADA)!;
  assert.deepEqual(minutos(m), [0, 1, 2]);
  assert.deepEqual(m.m[2], { min: MIN0 + 2, r: ["transmite"], com: [] });
  assert.equal(p.passo(t(2, 30), true, NADA), null);

  const q = criarPulsoDeUso();
  rodar(q, t(0), t(2, 0), TRANSMITE_SO);
  assert.deepEqual(minutos(q.passo(t(2, 3), true, NADA)), [0, 1]);
  assert.equal(q.passo(t(2, 20), true, NADA), null, "o ritmo segura o resto");
  assert.deepEqual(minutos(q.passo(t(2, 40), true, NADA)), [2]);
});

test("aba em segundo plano: um passo por minuto (ou pouco mais) conta todos os minutos", () => {
  const p = criarPulsoDeUso();
  // passos a cada 61 s caem em 0:59, 2:00...: o minuto 1 não tem passo dentro dele
  assert.equal(p.passo(t(0, 59), true, ASSISTE), null);
  assert.equal(p.passo(t(2, 0), true, ASSISTE), null);
  assert.equal(p.passo(t(3, 0), true, ASSISTE), null);
  // com o passo atrasado o bloco vai com 4: esperar o 5º deixaria o 1º velho demais para a sala
  assert.deepEqual(minutos(p.passo(t(4, 0), true, ASSISTE)), [0, 1, 2, 3]);
  assert.deepEqual(rodar(p, t(5, 0), t(8, 0), ASSISTE, 60).map(minutos), [[4, 5, 6, 7]]);
});

test("a validação do relay aceita todos os minutos usados, com o temporizador em dia ou atrasado, e o ritmo não recusa", () => {
  const ADIANTADO_MS = 4_000; // o relógio do servidor à frente do aparelho
  for (const passoS of [5, 60]) {
    for (const fase of [30, 59]) {
      const caso = `passo de ${passoS} s, fase :${fase}`;
      const p = criarPulsoDeUso();
      const aceitos: number[] = [];
      let ultimoEnvio = -Infinity;
      const passar = (ms: number, uso: UsoAgora): void => {
        const m = p.passo(ms, true, uso);
        if (!m) return;
        assert.ok(ms - ultimoEnvio >= 30_000, `${caso}: a sala descarta o segundo pulso em menos de 30 s`);
        ultimoEnvio = ms;
        const lidos: { min: number }[] = normalizarPulso(m, "c-eueueueueueu", ms + ADIANTADO_MS);
        aceitos.push(...lidos.map((e) => e.min - MIN0));
      };
      let ms = t(0, fase);
      for (; ms <= t(23, fase); ms += passoS * 1000) passar(ms, ASSISTE);
      passar(ms, NADA);
      const ultimoUsado = Math.floor(ms / 60_000) - MIN0; // o passo que vê a parada ainda conta o minuto dele
      passar(ms + 60_000, NADA); // o que o ritmo ou a folga de 10 s seguraram
      assert.deepEqual(aceitos, Array.from({ length: ultimoUsado + 1 }, (_, i) => i), caso);
    }
  }
});

test("o que parou entre dois passos conta até a hora em que a parada foi vista", () => {
  const p = criarPulsoDeUso();
  p.passo(t(0, 50), true, ASSISTE);
  assert.deepEqual(minutos(p.passo(t(2, 15), true, NADA)), [0, 1, 2]);
});

test("computador dormindo não conta", () => {
  const p = criarPulsoDeUso();
  rodar(p, t(0), t(1, 30), ASSISTE);
  // dormiu 2 h com a live aberta: o que ficou para trás já passou da janela da sala, e nada do buraco entra
  assert.equal(p.passo(t(121, 30), true, ASSISTE), null);
  assert.deepEqual(minutos(p.passo(t(122, 0), true, NADA)), [121]);

  const q = criarPulsoDeUso();
  rodar(q, t(0), t(0, 30), ASSISTE);
  q.passo(t(3, 30), true, ASSISTE);
  assert.deepEqual(minutos(q.passo(t(3, 45), true, NADA)), [0, 3], "cochilo de 3 min: os minutos 1 e 2 ficam de fora");
});

test("sala caída apaga o que havia, e a volta não preenche o buraco (como no app)", () => {
  const p = criarPulsoDeUso();
  rodar(p, t(0), t(3, 0), ASSISTE);
  assert.equal(p.passo(t(3, 5), false, ASSISTE), null);
  assert.equal(p.passo(t(3, 40), true, ASSISTE), null);
  assert.deepEqual(minutos(p.passo(t(4, 0), true, NADA)), [3]);
});

test("sem recurso em uso nada sai, nunca", () => {
  const p = criarPulsoDeUso();
  assert.deepEqual(rodar(p, t(0), t(30), NADA), []);
  assert.equal(p.encerrar(t(31), true, NADA), null);
});

test("dois recursos no mesmo minuto são um minuto só; as contas se juntam, sem repetir, sem id torto e no máximo 16", () => {
  const p = criarPulsoDeUso();
  const muitas = Array.from({ length: 30 }, (_, i) => `c-${String(i).padStart(12, "0")}`);
  p.passo(t(0, 1), true, { transmite: [A, "torto", "c-CURTA"], assiste: null });
  p.passo(t(0, 2), true, { transmite: [A], assiste: [B, A] });
  const m = p.passo(t(0, 20), true, NADA)!;
  assert.deepEqual(m.m, [{ min: MIN0, r: ["transmite", "assiste"], com: [A, B] }]);
  p.passo(t(1), true, { transmite: muitas, assiste: null });
  assert.equal(p.passo(t(1, 40), true, NADA)!.m[0]!.com.length, 16);
});

test("encerrar manda o que há, mesmo em uso e sem esperar o ritmo, e o desmonte depois não conta de novo", () => {
  const p = criarPulsoDeUso();
  rodar(p, t(0), t(5, 0), ASSISTE); // o bloco saiu em 5:00
  assert.deepEqual(minutos(p.encerrar(t(5, 20), true, ASSISTE)), [5]);
  assert.equal(p.passo(t(5, 21), true, NADA), null);

  const q = criarPulsoDeUso();
  q.passo(t(0, 20), true, ASSISTE);
  assert.equal(q.encerrar(t(0, 30), false, ASSISTE), null, "sem sala não há o que mandar");
});

// ---------------------------------------------------------------- a ligação às lives e às salas

function montar() {
  const agendados: { acao: () => void; ms: number }[] = [];
  const ouvintes = new Set<() => void>();
  const aoMudar = (o: () => void): (() => void) => { ouvintes.add(o); return () => { ouvintes.delete(o); }; };
  const cena = {
    agora: t(0, 5),
    logada: true,
    sala: "ligada" as "ligada" | "fora",
    pecas: [] as Pick<PecaDaGrade, "conta" | "fase">[],
    minha: { tipo: "parada" } as EstadoDeTransmitir,
  };
  const enviadas: MensagemDeUso[] = [];
  const uso = ligarUsoWeb({
    salas: {
      get situacao() { return cena.logada ? { tipo: "logada" as const, conta: "c-eueueueueueu", nome: "Ana", grupos: [] } : { tipo: "deslogada" as const }; },
      situacaoDaSala: () => ({ situacao: cena.sala, frase: "" }),
      enviarUso: (m) => { enviadas.push(m); return true; },
      aoMudar,
    },
    grade: { pecas: () => cena.pecas as PecaDaGrade[], aoMudar },
    anfitriao: { get estado() { return cena.minha; }, aoMudar },
    agora: () => cena.agora,
    agendar: (acao, ms) => { agendados.push({ acao, ms }); return () => {}; },
  });
  /** Anda o relógio rodando o temporizador a cada vez. */
  const andar = (segundos: number): void => {
    for (let s = 0; s < segundos; s += PASSO_DO_USO_MS / 1000) {
      cena.agora += PASSO_DO_USO_MS;
      assert.equal(agendados.length, 1, "um temporizador só");
      agendados.shift()!.acao();
    }
  };
  const mudou = (): void => { for (const o of ouvintes) o(); };
  return { cena, enviadas, uso, andar, mudou };
}

const noAr = (...contas: string[]): EstadoDeTransmitir => ({
  tipo: "noAr", mostra: "uma aba", comSom: true, desde: 0, qualidade: { altura: 720, fps: 30 }, previa: {} as MediaStream,
  espectadores: contas.map((conta) => ({ conta, nome: "amigo" })),
});

test("assistindo: só a peça com vídeo no ar conta, com quem transmite no com", () => {
  const m = montar();
  m.cena.pecas = [{ conta: B, fase: "conectando" }, { conta: A, fase: "encerrada" }];
  m.andar(600);
  assert.equal(m.enviadas.length, 0);
  m.cena.pecas = [{ conta: A, fase: "assistindo" }, { conta: B, fase: "reconectando" }];
  m.mudou();
  m.andar(360);
  assert.equal(m.enviadas.length, 1);
  assert.equal(m.enviadas[0]!.m.length, 5);
  assert.deepEqual(m.enviadas[0]!.m[0]!.com, [A]);
  assert.deepEqual(m.enviadas[0]!.m[0]!.r, ["assiste"]);
});

test("transmitindo: quem está ligado vai no com, e o fim da live manda na hora", () => {
  const m = montar();
  m.cena.minha = noAr(B);
  m.mudou();
  m.andar(70);
  m.cena.minha = { tipo: "parada" };
  m.mudou();
  assert.equal(m.enviadas.length, 1);
  assert.equal(m.enviadas[0]!.m.length, 2);
  assert.deepEqual(m.enviadas[0]!.m[0], { min: MIN0, r: ["transmite"], com: [B] });
});

test("sem conta ou sem sala nada sai; encerrar manda antes de a página fechar", () => {
  const m = montar();
  m.cena.minha = noAr();
  m.cena.sala = "fora";
  m.andar(400);
  m.cena.logada = false;
  m.cena.sala = "ligada";
  m.andar(400);
  m.uso.encerrar();
  assert.equal(m.enviadas.length, 0);
  m.cena.logada = true;
  m.andar(20);
  m.uso.encerrar();
  assert.equal(m.enviadas.length, 1);
});

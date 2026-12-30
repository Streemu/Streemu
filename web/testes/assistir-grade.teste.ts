import assert from "node:assert/strict";
import test from "node:test";
import { CONGELADO_MS, ESPERAS_DE_RECONEXAO_MS, MAXIMO_DE_LIVES, PRAZO_DO_LINK_MS, abrirLiveDoLink, criarGrade, type AlvoDaGrade } from "../src/assistir-grade";
import type { EventosDoPar } from "../src/assistir-web";
import { somDaPeca } from "../src/player-modelo";

const assentar = (): Promise<void> => new Promise((ok) => setTimeout(ok, 0));

/** Grade com sala, par e relógio de mentira. `passar(ms)` roda os prazos na ordem. */
function montar() {
  let agora = 0;
  let prazos: { quando: number; acao: () => void }[] = [];
  const enviados: { para: string; msg: Record<string, unknown> }[] = [];
  const pares: { eventos: EventosDoPar; fechado: boolean }[] = [];
  const lives = new Map<string, string | null>(); // conta -> sala no ar
  const navegadores = new Set<string>(); // quem transmite pelo navegador
  const rede = { sala: true, ligada: false, bytes: 1_000, andando: true, semVideo: false };
  let n = 0;
  const grade = criarGrade({
    salas: {
      salaDe: () => (rede.sala ? { enviar: (para, msg) => { enviados.push({ para, msg }); return true; }, avisarQueAssiste: () => true } : null),
      liveDe: (conta) => (lives.has(conta) ? lives.get(conta) : undefined),
      temSalaLigada: () => rede.ligada,
      peloNavegador: (conta) => navegadores.has(conta),
    },
    abrirPar: async (eventos) => {
      const par = { eventos, fechado: false };
      pares.push(par);
      return {
        ofertar: async () => "oferta", aceitar: async () => {}, candidato: async () => {}, fechar: () => { par.fechado = true; },
        medir: async () => (rede.semVideo ? null : rede.andando ? (rede.bytes += 500) : rede.bytes),
      };
    },
    agendar: (acao, ms) => { const p = { quando: agora + ms, acao }; prazos.push(p); return () => { prazos = prazos.filter((x) => x !== p); }; },
    novaSessao: () => `s${++n}`,
  });
  const passar = async (ms: number): Promise<void> => {
    const fim = agora + ms;
    for (;;) {
      await assentar();
      const p = prazos.filter((x) => x.quando <= fim).sort((a, b) => a.quando - b.quando)[0];
      if (!p) break;
      prazos = prazos.filter((x) => x !== p);
      agora = p.quando;
      p.acao();
    }
    agora = fim;
    await assentar();
  };
  const alvo = (conta: string): AlvoDaGrade => { lives.set(conta, "sala1"); return { conta, apelido: conta.toUpperCase(), sala: "sala1", proto: 1, jogo: "Jogo" }; };
  const sessaoAtual = (conta: string): string => String(enviados.filter((e) => e.para === conta && e.msg.tipo === "web_oferta").at(-1)!.msg.sessao);
  /** O app responde e a ligação sobe. */
  const ligar = async (conta: string): Promise<void> => {
    await assentar();
    grade.receberDe(conta, { tipo: "web_resposta", sessao: sessaoAtual(conta), sdp: "r" }, "CX1");
    pares.at(-1)!.eventos.aoConectar({} as MediaStream);
    await assentar();
  };
  const peca = (conta: string) => grade.pecas().find((p) => p.conta === conta)!;
  const ofertas = (): number => enviados.filter((e) => e.msg.tipo === "web_oferta").length;
  return { grade, enviados, pares, lives, navegadores, rede, passar, alvo, ligar, peca, ofertas };
}

test("grade: até 4 lives, a quinta não entra e pedir a mesma não repete", async () => {
  const m = montar();
  for (const c of ["a", "b", "c", "d"]) assert.equal(m.grade.assistir(m.alvo(c)), "ok");
  assert.equal(MAXIMO_DE_LIVES, 4);
  assert.equal(m.grade.assistir(m.alvo("e")), "cheio");
  assert.equal(m.grade.assistir(m.alvo("a")), "ja");
  await assentar();
  assert.equal(m.ofertas(), 4);
  m.grade.parar("a");
  assert.equal(m.grade.assistir(m.alvo("e")), "ok");
  await assentar();
  m.grade.pararTodas();
  assert.equal(m.grade.quantas(), 0);
  assert.ok(m.pares.every((p) => p.fechado));
});

test("grade: queda reconecta sozinha, com espera crescente, e desiste com \"Tentar de novo\"", async () => {
  const m = montar();
  m.grade.assistir(m.alvo("a"));
  await m.ligar("a");
  assert.equal(m.peca("a").fase, "assistindo");
  m.pares.at(-1)!.eventos.aoFalhar();
  assert.equal(m.peca("a").fase, "reconectando");
  assert.ok(m.peca("a").frase.includes("Reconectando"));
  assert.equal(m.pares.at(-1)!.fechado, true);
  // o app não responde: cada tentativa vence o prazo de resposta (15 s) e a espera cresce
  for (const [i, espera] of ESPERAS_DE_RECONEXAO_MS.entries()) {
    await m.passar(espera - 1);
    assert.equal(m.ofertas(), 1 + i);
    await m.passar(1);
    assert.equal(m.ofertas(), 2 + i);
    await m.passar(15_000);
  }
  assert.equal(m.peca("a").fase, "encerrada");
  assert.equal(m.peca("a").podeTentar, true);
  m.grade.tentar("a");
  await m.ligar("a");
  assert.equal(m.peca("a").fase, "assistindo");
});

test("grade: ligada por um tempo, a queda seguinte recomeça a contagem de tentativas", async () => {
  const m = montar();
  m.grade.assistir(m.alvo("a"));
  await m.ligar("a");
  m.pares.at(-1)!.eventos.aoFalhar();
  await m.passar(1_000);
  await m.ligar("a");
  await m.passar(25_000);
  m.pares.at(-1)!.eventos.aoFalhar();
  await m.passar(ESPERAS_DE_RECONEXAO_MS[0]!);
  assert.equal(m.ofertas(), 3);
});

test("grade: imagem congelada com a conexão de pé refaz a ligação e solta a antiga", async () => {
  const m = montar();
  m.grade.assistir(m.alvo("a"));
  await m.ligar("a");
  await m.passar(30_000);
  assert.equal(m.peca("a").fase, "assistindo"); // bytes chegando
  m.rede.andando = false;
  await m.passar(CONGELADO_MS);
  assert.equal(m.peca("a").fase, "reconectando");
  assert.equal(m.enviados.at(-1)!.msg.tipo, "web_parar");
});

test("grade: live de navegador sem byte novo (janela minimizada) não cai; a queda da ligação continua valendo", async () => {
  const m = montar();
  m.navegadores.add("a");
  m.grade.assistir(m.alvo("a"));
  await m.ligar("a");
  await m.passar(30_000);
  m.rede.andando = false;
  await m.passar(10 * 60_000);
  assert.deepEqual([m.peca("a").fase, m.peca("a").frase, m.ofertas(), m.pares[0]!.fechado], ["assistindo", "", 1, false]);
  assert.ok(m.enviados.every((e) => e.msg.tipo !== "web_parar"));
  m.pares.at(-1)!.eventos.aoFalhar();
  assert.equal(m.peca("a").fase, "reconectando");
});

test("grade: quem entra com a fonte do navegador parada fica esperando, com o motivo na tela, que some quando a imagem chega", async () => {
  const m = montar();
  m.navegadores.add("a");
  m.rede.semVideo = true;
  m.grade.assistir(m.alvo("a"));
  await m.ligar("a");
  await m.passar(CONGELADO_MS - 1);
  assert.equal(m.peca("a").frase, "");
  await m.passar(120_000);
  assert.equal(m.peca("a").fase, "assistindo");
  assert.ok(m.peca("a").frase.includes("minimizada"));
  assert.equal(m.ofertas(), 1);
  m.rede.semVideo = false;
  await m.passar(4_000);
  assert.deepEqual([m.peca("a").fase, m.peca("a").frase], ["assistindo", ""]);
});

test("grade: o navegador diz que a live acabou: para na hora, sem reconectar, e a volta abre sozinha", async () => {
  const m = montar();
  m.grade.assistir(m.alvo("a"));
  await m.ligar("a");
  const sid = m.enviados.find((e) => e.msg.tipo === "web_oferta")!.msg.sessao;
  m.grade.receberDe("a", { tipo: "web_parar", sessao: sid, live_acabou: true }, "CX1");
  assert.deepEqual([m.peca("a").fase, m.peca("a").frase], ["encerrada", "A parou de transmitir."]);
  await m.passar(20_000); // o retrato ainda não mudou: nada de tentar a live que acabou
  assert.equal(m.ofertas(), 1);
  m.grade.membros(retratoDe(null));
  m.grade.membros(retratoDe("sala2"));
  await assentar();
  assert.equal(m.ofertas(), 2);
});

test("grade: web_parar sem o campo é a queda deste espectador: reconecta", async () => {
  const m = montar();
  m.grade.assistir(m.alvo("a"));
  await m.ligar("a");
  m.grade.receberDe("a", { tipo: "web_parar", sessao: m.enviados.find((e) => e.msg.tipo === "web_oferta")!.msg.sessao }, "CX1");
  assert.equal(m.peca("a").fase, "reconectando");
  await m.passar(2_000);
  assert.equal(m.ofertas(), 2);
});

test("grade: a rede voltou, reconecta na hora; sem a minha sala, espera sem gastar tentativa", async () => {
  const m = montar();
  m.grade.assistir(m.alvo("a"));
  await m.ligar("a");
  m.pares.at(-1)!.eventos.aoFalhar();
  m.grade.agora();
  await assentar();
  assert.equal(m.ofertas(), 2);
  m.pares.at(-1)!.eventos.aoFalhar();
  m.rede.sala = false;
  await m.passar(100_000);
  assert.equal(m.peca("a").fase, "reconectando");
  assert.equal(m.ofertas(), 2);
  m.rede.sala = true;
  await m.passar(2_000);
  assert.equal(m.ofertas(), 3);
});

test("grade: parou de transmitir não insiste; voltando logo, abre a live nova sozinha", async () => {
  const m = montar();
  m.grade.assistir(m.alvo("a"));
  await m.ligar("a");
  m.lives.set("a", null);
  m.pares.at(-1)!.eventos.aoFalhar();
  await m.passar(10_000);
  assert.equal(m.peca("a").fase, "encerrada");
  assert.ok(m.peca("a").frase.includes("parou de transmitir"));
  await m.passar(10_000);
  assert.equal(m.ofertas(), 1);
  const retrato = (sala: string) => ({ grupo: { id: "g", nome: "G" }, ausentes: [], membros: [{ id: "a", apelido: "A", versao: "1", ao_vivo: { sala, jogo: "Outro", qualidade: "", desde: 0, assistindo: 0 } }] });
  m.lives.set("a", "sala2");
  m.grade.membros(retrato("sala2"));
  await assentar();
  assert.equal(m.ofertas(), 2);
  assert.equal(m.peca("a").sala, "sala2");
  assert.equal(m.peca("a").jogo, "Outro");
});

test("grade: moderação e recusa não tentam sozinhas", async () => {
  const m = montar();
  m.grade.assistir(m.alvo("a"));
  await m.ligar("a");
  m.grade.liveEncerrada("a");
  await m.passar(60_000);
  assert.equal(m.ofertas(), 1);
  assert.equal(m.peca("a").podeTentar, false);
});

test("grade: a sala cair com o vídeo no ar não mexe na live", async () => {
  const m = montar();
  m.grade.assistir(m.alvo("a"));
  await m.ligar("a");
  m.rede.sala = false;
  m.grade.naoEntregue("a", "CX1");
  await m.passar(60_000);
  assert.equal(m.peca("a").fase, "assistindo");
});

test("link #live=: abre quando a live aparece em alguma sala; sem ela, diz no fim do prazo", async () => {
  const m = montar();
  let gente: { id: string; apelido: string; proto?: number; ao_vivo?: { sala: string; jogo: string } | null }[] = [];
  let ouvinte = (): void => {};
  let naoAchou = 0;
  const prazos: { ms: number; vivo: boolean; acao: () => void }[] = [];
  const procurar = (live: string): void => {
    abrirLiveDoLink({
      salas: { membros: () => gente, aoMudar: (o) => { ouvinte = o; return () => { ouvinte = () => {}; }; } },
      grade: m.grade, live, eu: "eu", naoAchou: () => { naoAchou += 1; },
      agendar: (acao, ms) => { const p = { ms, vivo: true, acao }; prazos.push(p); return () => { p.vivo = false; }; },
    });
  };
  procurar("sala1");
  assert.equal(m.grade.quantas(), 0);
  gente = [{ id: "eu", apelido: "Eu", ao_vivo: { sala: "sala1", jogo: "" } }];
  ouvinte();
  assert.equal(m.grade.quantas(), 0); // a minha própria live não
  gente = [{ id: "a", apelido: "Ana", proto: 1, ao_vivo: { sala: "sala1", jogo: "Jogo" } }];
  ouvinte();
  assert.equal(m.grade.quantas(), 1);
  assert.equal(prazos[0]!.ms, PRAZO_DO_LINK_MS);
  assert.equal(prazos[0]!.vivo, false);
  procurar("outra");
  prazos[1]!.acao();
  assert.equal(naoAchou, 1);
});

const retratoDe = (sala: string | null) => ({ grupo: { id: "g", nome: "G" }, ausentes: [], membros: [{ id: "a", apelido: "A", versao: "1", ao_vivo: sala === null ? null : { sala, jogo: "Jogo", qualidade: "", desde: 0, assistindo: 0 } }] });

test("grade: quem transmite oscilando (sem live por um instante) não é dado como parado; a mesma live volta", async () => {
  const m = montar();
  m.grade.assistir(m.alvo("a"));
  await m.ligar("a");
  m.lives.set("a", null);
  m.pares.at(-1)!.eventos.aoFalhar();
  assert.equal(m.peca("a").fase, "reconectando");
  await m.passar(4_000);
  m.lives.set("a", "sala1");
  m.grade.membros(retratoDe("sala1"));
  await assentar();
  assert.equal(m.ofertas(), 2);
  await m.ligar("a");
  assert.equal(m.peca("a").fase, "assistindo");
  // parou de verdade (folga vencida) e voltou com o MESMO id: reabre uma vez, sem laço
  m.lives.set("a", null);
  m.pares.at(-1)!.eventos.aoFalhar();
  await m.passar(10_000);
  assert.equal(m.peca("a").fase, "encerrada");
  m.lives.set("a", "sala1");
  m.grade.membros(retratoDe("sala1"));
  await assentar();
  assert.equal(m.ofertas(), 3);
  m.grade.receberDe("a", { tipo: "web_recusado", sessao: "s3", motivo: "A já parou de transmitir." }, "CX1");
  m.grade.membros(retratoDe("sala1"));
  await assentar();
  assert.equal(m.ofertas(), 3);
});

test("grade: a live no ar em outro grupo não é encerrada pelo retrato de um grupo só", async () => {
  const m = montar();
  m.grade.assistir(m.alvo("a"));
  await m.ligar("a");
  m.grade.membros(retratoDe(null)); // o outro grupo ainda a mostra ao vivo (liveDe segue "sala1")
  await m.passar(30_000);
  assert.equal(m.peca("a").fase, "assistindo");
  m.lives.set("a", null);
  m.grade.membros(retratoDe(null));
  await m.passar(5_000);
  m.lives.set("a", "sala1"); // apareceu em outro grupo antes de a folga vencer, sem retrato novo do primeiro
  await m.passar(30_000);
  assert.equal(m.peca("a").fase, "assistindo");
});

test("grade: a pessoa fora da sala (a minha ligada) acaba com \"Tentar de novo\"; a minha sala fora espera mais", async () => {
  const m = montar();
  m.grade.assistir(m.alvo("a"));
  await m.ligar("a");
  m.pares.at(-1)!.eventos.aoFalhar();
  m.rede.sala = false;
  m.rede.ligada = true;
  await m.passar(70_000);
  assert.deepEqual([m.peca("a").fase, m.peca("a").frase, m.peca("a").podeTentar], ["encerrada", "A saiu da sala.", true]);
  m.grade.tentar("a");
  assert.equal(m.peca("a").frase, "A saiu da sala. Tente quando voltar.");
  m.rede.ligada = false;
  m.rede.sala = true;
  m.grade.tentar("a");
  await m.ligar("a");
  m.pares.at(-1)!.eventos.aoFalhar();
  m.rede.sala = false;
  await m.passar(130_000);
  assert.deepEqual([m.peca("a").fase, m.peca("a").frase], ["encerrada", "Sem conexão com a sala há um tempo."]);
});

test("grade: conectou e o vídeo nunca chegou (medir nulo) também é refeito", async () => {
  const m = montar();
  m.rede.semVideo = true;
  m.grade.assistir(m.alvo("a"));
  await m.ligar("a");
  await m.passar(CONGELADO_MS);
  assert.equal(m.peca("a").fase, "reconectando");
});

test("grade: fora de todos os grupos da pessoa, a live para com o motivo e não reconecta", async () => {
  const m = montar();
  m.grade.assistir(m.alvo("a"));
  await m.ligar("a");
  m.grade.perdeuOGrupo(new Set(["a"]));
  assert.deepEqual([m.peca("a").fase, m.peca("a").podeTentar, m.peca("a").frase], ["encerrada", false, "Você não está mais em nenhum grupo com A."]);
  m.grade.membros(retratoDe("sala1"));
  await m.passar(120_000);
  assert.equal(m.ofertas(), 1);
  assert.equal(m.pares.at(-1)!.fechado, true);
});

test("som da peça: a preferência vale na abertura; depois só a escolha feita nela", () => {
  const preferencia = { volume: 80, mudo: false };
  const ana = somDaPeca(() => preferencia), bia = somDaPeca(() => preferencia);
  assert.deepEqual([ana.atual(), bia.atual()], [{ volume: 80, mudo: false }, { volume: 80, mudo: false }]);
  ana.escolher({ mudo: true });
  preferencia.mudo = true; // o silêncio de ana vira o padrão guardado
  assert.equal(bia.atual().mudo, false);
  bia.escolher({ mudo: false, volume: 40 });
  assert.deepEqual([ana.atual(), bia.atual()], [{ volume: 80, mudo: true }, { volume: 40, mudo: false }]);
});

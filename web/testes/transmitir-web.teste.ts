// Transmitir pelo navegador (spec 045, P3), sem DOM: o anfitrião, a captura, o que a sala manda, o ajuste da oferta e o link da live.
import assert from "node:assert/strict";
import test from "node:test";

import { PROTO_WEB } from "../src/assistir-web";
import { CapturaNegadaPeloSistema, capturarTela, guardarQualidade, lerQualidade, opcoesDaCaptura, podeCapturarTela, type Captura, type OQueMostra, type Qualidade } from "../src/captura-web";
import { armazemEmMemoria } from "../src/armazem-web";
import type { PedidoDeDialogo } from "../src/contrato";
import { copiarLinkDaMinhaLive } from "../src/link-da-minha-live";
import { RitmoDaImagem, ajustarOferta, criarParAnfitriaoWeb, tetoDeVideo } from "../src/par-web";
import { ofereceBaixarOApp } from "../src/player-modelo";
import { criarSalaWeb, type AnuncioDeLive, type MembroDaSala, type SalaWeb, type SocketDaSala } from "../src/sala-web";
import { ErroDeSessao } from "../src/sessao-web";
import {
  ESPERA_DA_RECUSA_MS, ESPERA_DO_FIM_MS, FOLGA_SEM_SALA_MS, FRASE_CAPTURA_BLOQUEADA, FRASE_ENCERRADA, FRASE_JA_AO_VIVO, FRASE_NAO_CAPTUROU, FRASE_OUTRO_NAVEGADOR, FRASE_PAROU_DE_COMPARTILHAR, FRASE_SEM_CONEXAO,
  MAXIMO_DE_ESPECTADORES, PRAZO_PARA_LIGAR_MS, criarAnfitriao, type EventosDoAnfitriao, type FonteDeMidia, type ParDoAnfitriao,
} from "../src/transmitir-web";

const Q: Qualidade = { altura: 1080, fps: 60 };
const assentar = async (): Promise<void> => { for (let i = 0; i < 5; i++) await new Promise((r) => setTimeout(r, 0)); };

interface CapturaFalsa extends Captura { parada: boolean; acabar(): void }
function captura(nome: string, mostra: OQueMostra = "uma aba", comSom = true): CapturaFalsa {
  let fim = (): void => {};
  const c: CapturaFalsa = {
    mostra, video: { id: `v-${nome}` } as unknown as MediaStreamTrack, audio: comSom ? ({ id: `a-${nome}` } as unknown as MediaStreamTrack) : null,
    previa: { id: nome } as unknown as MediaStream, parada: false,
    aoAcabar(acao) { fim = acao; }, acabar: () => fim(), parar() { c.parada = true; },
  };
  return c;
}

interface ParFalso extends ParDoAnfitriao { readonly eventos: EventosDoAnfitriao; fechado: boolean; fontes: FonteDeMidia[]; candidatos: string[] }
interface Enviado { readonly para: string; readonly msg: Record<string, unknown>; readonly cx: string | undefined }

function montar() {
  const enviados: Enviado[] = [], anuncios: (AnuncioDeLive | null)[] = [], pares: ParFalso[] = [];
  const agendados: { acao: () => void; ms: number; vivo: boolean }[] = [];
  const sala: SalaWeb = {
    enviar: (para, msg, cx) => { enviados.push({ para, msg, cx }); return true; },
    enviarUso: () => true, avisarQueAssiste: () => true, anunciar: () => {}, parar: () => {},
  };
  const membro = (id: string, apelido: string): MembroDaSala => ({ id, apelido, versao: "web", ao_vivo: null });
  const cena = {
    membros: ["bia", "caio", "duda", "edu", "fabi"].map((n) => membro(`c-${n}`, n[0]!.toUpperCase() + n.slice(1))),
    liveDeMim: null as string | null,
    ligada: true,
    proxima: null as (() => Promise<Captura | null>) | null,
    pedidas: [] as Qualidade[],
    capturas: [] as CapturaFalsa[],
    responder: async (): Promise<void> => {},
    abrirPar: async (): Promise<void> => {},
  };
  let ids = 0;
  const anfitriao = criarAnfitriao({
    salas: {
      situacao: { tipo: "logada", conta: "c-eu", nome: "Ana", grupos: [{ id: "G", nome: "Turma" }] },
      situacaoDaSala: () => (cena.ligada ? { situacao: "ligada", frase: "" } : { situacao: "fora", frase: "Reconectando" }),
      temSalaLigada: () => cena.ligada,
      liveDe: () => cena.liveDeMim,
      anunciar: (a) => { anuncios.push(a); },
      membros: () => cena.membros,
    },
    capturar: (q) => {
      cena.pedidas.push(q);
      if (cena.proxima) return cena.proxima();
      const c = captura(`c${cena.capturas.length + 1}`);
      cena.capturas.push(c);
      return Promise.resolve(c);
    },
    abrirPar: async (eventos) => {
      await cena.abrirPar();
      const par: ParFalso = {
        eventos, fechado: false, fontes: [], candidatos: [],
        async responder(oferta, fonte) { await cena.responder(); par.fontes.push(fonte); return `resposta a ${oferta}`; },
        async candidato(c) { par.candidatos.push(c.candidato); },
        async trocar(fonte) { par.fontes.push(fonte); },
        fechar() { par.fechado = true; },
      };
      pares.push(par);
      return par;
    },
    novaSala: () => `LIVE00000${++ids}`,
    agora: () => 1_000,
    agendar: (acao, ms) => { const item = { acao, ms, vivo: true }; agendados.push(item); return () => { item.vivo = false; }; },
  });
  const passar = (ms: number): void => { for (const a of agendados.filter((x) => x.vivo && x.ms === ms)) { a.vivo = false; a.acao(); } };
  const pedir = async (conta: string, extra: Record<string, unknown> = {}, cx = `cx-${conta}`): Promise<void> => {
    anfitriao.receberDe(conta, { tipo: "web_oferta", versao: PROTO_WEB, sala: "LIVE000001", sessao: `s-${conta}`, sdp: "oferta", ...extra }, cx, sala);
    await assentar();
  };
  const do_ = (tipo: string): Enviado[] => enviados.filter((e) => e.msg.tipo === tipo);
  const estado = () => anfitriao.estado;
  const noAr = () => { const e = anfitriao.estado; assert.equal(e.tipo, "noAr"); return e as Extract<typeof e, { tipo: "noAr" }>; };
  return { anfitriao, sala, cena, enviados, anuncios, pares, agendados, passar, pedir, do: do_, estado, noAr };
}

test("entrar no ar: anuncia a live com o proto e o que mostra, no formato do app", async () => {
  const m = montar();
  await m.anfitriao.transmitir(Q);
  assert.deepEqual(m.anuncios, [{ proto: PROTO_WEB, live: { sala: "LIVE000001", jogo: "uma aba", qualidade: "1080p 60 FPS", desde: 1_000, assistindo: 0 } }]);
  assert.equal(m.noAr().comSom, true);
  assert.deepEqual(m.noAr().espectadores, []);
  await m.anfitriao.transmitir(Q); // já no ar: não abre o seletor de novo
  assert.equal(m.cena.pedidas.length, 1);
});

test("pedido do navegador: responde pela mesma sala com o cx; os candidatos esperam a resposta nos dois sentidos", async () => {
  const m = montar();
  await m.anfitriao.transmitir(Q);
  let soltar = (): void => {};
  m.cena.responder = () => new Promise<void>((r) => { soltar = r; });
  await m.pedir("c-bia");
  m.pares[0]!.eventos.aoCandidato({ candidato: "meu", sdpMid: "0", linha: 0 });
  m.anfitriao.receberDe("c-bia", { tipo: "web_candidato", sessao: "s-c-bia", candidato: "dela", sdpMid: "0", linha: 0 }, "cx-c-bia", m.sala);
  assert.deepEqual(m.enviados, []);
  assert.deepEqual(m.pares[0]!.candidatos, []);
  soltar();
  await assentar();
  assert.deepEqual(m.enviados.map((e) => [e.para, e.msg.tipo, e.cx]), [["c-bia", "web_resposta", "cx-c-bia"], ["c-bia", "web_candidato", "cx-c-bia"]]);
  assert.deepEqual([m.enviados[0]!.msg.sessao, m.enviados[0]!.msg.versao, m.enviados[0]!.msg.sdp], ["s-c-bia", PROTO_WEB, "resposta a oferta"]);
  assert.deepEqual(m.pares[0]!.candidatos, ["dela"]);
  // outra conexão da mesma conta não mete candidato na sessão
  m.anfitriao.receberDe("c-bia", { tipo: "web_candidato", sessao: "s-c-bia", candidato: "intruso", sdpMid: "0", linha: 0 }, "outro-cx", m.sala);
  assert.deepEqual(m.pares[0]!.candidatos, ["dela"]);
  assert.equal(m.noAr().espectadores.length, 0); // ainda não ligou
  m.pares[0]!.eventos.aoConectar();
  assert.deepEqual(m.noAr().espectadores, [{ conta: "c-bia", nome: "Bia" }]);
  assert.equal(m.anuncios.at(-1)!.live.assistindo, 1);
});

test("recusas: pedido incompleto é ignorado; versão, live errada e live que acabou ganham motivo", async () => {
  const m = montar();
  await m.pedir("c-bia", { sala: "LIVE000001" }); // fora do ar e nunca transmitiu aqui: pode ser outro aparelho
  assert.deepEqual(m.enviados, []);
  await m.anfitriao.transmitir(Q);
  for (const ruim of [{ sessao: "com espaço" }, { sessao: "x".repeat(65) }, { sessao: 5 }, { sdp: undefined }]) await m.pedir("c-bia", ruim);
  await m.pedir("c-bia", {}, "");
  assert.deepEqual(m.enviados, []);
  await m.pedir("c-bia", { versao: 2 });
  m.anfitriao.encerrar();
  await m.anfitriao.transmitir(Q); // outra live desta página: a anterior ainda é reconhecida como minha
  await m.pedir("c-bia", { sala: "LIVE000001" });
  m.anfitriao.encerrar();
  await m.pedir("c-bia", { sala: "LIVE000001" });
  assert.deepEqual(m.do("web_recusado").map((e) => e.msg.motivo), [
    "A página de Ana não fala com a versão da sua. Recarreguem a página e tentem de novo.",
    "Essa transmissão do Ana acabou, mas tem outra no ar: clique em Assistir de novo.",
    "Ana já parou de transmitir.",
  ]);
  assert.equal(m.pares.length, 0);
});

test("sala de outro aparelho: no ar ou não, a página não responde pedido de live que não é dela", async () => {
  const m = montar();
  const pedirOsDois = async (): Promise<void> => {
    await m.pedir("c-bia", { sala: "DOAPP12345" });
    await m.pedir("c-bia", { sala: undefined });
    for (const sala of ["DOAPP12345", undefined]) m.anfitriao.receberDe("c-bia", { tipo: "quero_assistir", sessao: "abc", sala }, "cx1", m.sala);
  };
  await m.anfitriao.transmitir(Q);
  await pedirOsDois();
  m.anfitriao.encerrar();
  await pedirOsDois();
  assert.deepEqual(m.enviados, []);
  assert.equal(m.pares.length, 0);
});

test("lotação: quatro espectadores; o quinto ganha a recusa, sem oferta de baixar o app", async () => {
  const m = montar();
  await m.anfitriao.transmitir(Q);
  for (const c of ["c-bia", "c-caio", "c-duda", "c-edu"]) await m.pedir(c);
  await m.pedir("c-fabi");
  assert.equal(m.pares.length, MAXIMO_DE_ESPECTADORES);
  const motivo = String(m.do("web_recusado")[0]!.msg.motivo);
  assert.equal(motivo, "Ana já tem o máximo de 4 pessoas assistindo. Tente quando alguém sair.");
  assert.equal(ofereceBaixarOApp(motivo, "Mozilla/5.0 (Windows NT 10.0)", 0), false);
  await m.pedir("c-bia", { sessao: "s-nova" }); // quem já está dentro não conta contra si
  assert.equal(m.pares.length, 5);
});

test("uma sessão por conta: de outra conexão, a antiga é avisada e fecha depois; da mesma, só troca", async () => {
  const m = montar();
  await m.anfitriao.transmitir(Q);
  await m.pedir("c-bia");
  m.pares[0]!.eventos.aoConectar();
  m.enviados.length = 0;
  await m.pedir("c-bia", { sessao: "s2" }, "cx-novo");
  assert.deepEqual(m.do("web_recusado").map((e) => [e.msg.sessao, e.msg.motivo, e.cx]), [["s-c-bia", FRASE_OUTRO_NAVEGADOR, "cx-c-bia"], ["s-c-bia", FRASE_OUTRO_NAVEGADOR, undefined]]);
  assert.equal(m.pares[0]!.fechado, false);
  m.passar(ESPERA_DA_RECUSA_MS);
  assert.equal(m.pares[0]!.fechado, true);
  assert.equal(m.anuncios.at(-1)!.live.assistindo, 0);
  m.enviados.length = 0;
  await m.pedir("c-bia", { sessao: "s3" }, "cx-novo");
  assert.equal(m.pares[1]!.fechado, true);
  assert.deepEqual(m.enviados.map((e) => e.msg.tipo), ["web_resposta"]);
});

test("quem não liga em 30 s perde a vaga; quem ligou fica", async () => {
  const m = montar();
  await m.anfitriao.transmitir(Q);
  await m.pedir("c-bia");
  await m.pedir("c-caio");
  m.pares[0]!.eventos.aoConectar();
  m.passar(PRAZO_PARA_LIGAR_MS);
  assert.equal(m.pares[0]!.fechado, false);
  assert.equal(m.pares[1]!.fechado, true);
  assert.deepEqual(m.do("web_parar").map((e) => [e.para, e.cx]), [["c-caio", "cx-c-caio"]]);
  assert.equal(m.do("web_parar")[0]!.msg.live_acabou, undefined); // a live segue no ar
});

test("sala: não entregue só derruba quem não ligou; fora da lista, quem ligou tem 20 s de folga", async () => {
  const m = montar();
  await m.anfitriao.transmitir(Q);
  await m.pedir("c-bia");
  await m.pedir("c-caio");
  await m.pedir("c-duda");
  m.pares[0]!.eventos.aoConectar();
  m.anfitriao.naoEntregue("c-bia", "cx-c-bia");
  m.anfitriao.naoEntregue("c-caio", "outro");
  assert.equal(m.pares[1]!.fechado, false);
  m.anfitriao.naoEntregue("c-caio", "cx-c-caio");
  assert.deepEqual(m.pares.map((p) => p.fechado), [false, true, false]);
  const todos = m.cena.membros;
  m.cena.membros = todos.filter((x) => x.id !== "c-bia" && x.id !== "c-duda");
  m.anfitriao.membros({} as never);
  assert.deepEqual(m.pares.map((p) => p.fechado), [false, true, true]); // duda não tinha ligado
  m.cena.membros = todos;
  m.anfitriao.membros({} as never); // voltou antes da folga
  m.passar(FOLGA_SEM_SALA_MS);
  assert.equal(m.pares[0]!.fechado, false);
  m.cena.ligada = false;
  m.cena.membros = [];
  m.anfitriao.membros({} as never); // a minha sala reconectando: a lista vazia não diz nada
  m.passar(FOLGA_SEM_SALA_MS);
  assert.equal(m.pares[0]!.fechado, false);
  m.cena.ligada = true;
  m.anfitriao.membros({} as never);
  m.passar(FOLGA_SEM_SALA_MS);
  assert.equal(m.pares[0]!.fechado, true);
  assert.equal(m.anuncios.at(-1)!.live.assistindo, 0);
});

test("web_parar e perder o grupo soltam a vaga; com o vídeo ligado vale de outro cx", async () => {
  const m = montar();
  await m.anfitriao.transmitir(Q);
  await m.pedir("c-bia");
  await m.pedir("c-caio");
  m.anfitriao.receberDe("c-bia", { tipo: "web_parar", sessao: "s-c-bia" }, "cx-novo", m.sala);
  assert.equal(m.pares[0]!.fechado, false); // ainda não ligou: só a conexão do pedido
  m.pares[0]!.eventos.aoConectar();
  m.anfitriao.receberDe("c-bia", { tipo: "web_parar", sessao: "errada" }, "cx-c-bia", m.sala);
  assert.equal(m.pares[0]!.fechado, false);
  m.anfitriao.receberDe("c-bia", { tipo: "web_parar", sessao: "s-c-bia" }, "cx-novo", m.sala);
  assert.equal(m.pares[0]!.fechado, true);
  assert.equal(m.do("web_parar").length, 0); // quem pediu para parar não precisa de aviso
  m.anfitriao.perdeuOGrupo(new Set(["c-caio"]));
  assert.equal(m.pares[1]!.fechado, true);
  assert.deepEqual(m.do("web_parar").map((e) => e.para), ["c-caio"]);
});

test("encerrar: avisa cada um (com cx e, se ligou, também sem), tira a live e para a captura", async () => {
  const m = montar();
  await m.anfitriao.transmitir(Q);
  await m.pedir("c-bia");
  await m.pedir("c-caio");
  m.pares[0]!.eventos.aoConectar();
  m.anfitriao.encerrar();
  assert.deepEqual(m.do("web_parar").map((e) => [e.para, e.cx]), [["c-bia", "cx-c-bia"], ["c-bia", undefined], ["c-caio", "cx-c-caio"]]);
  assert.ok(m.do("web_parar").every((e) => e.msg.live_acabou === true)); // o fim de verdade: quem assiste não fica reconectando
  assert.equal(m.anuncios.at(-1), null);
  assert.equal(m.cena.capturas[0]!.parada, true);
  assert.ok(m.pares.every((p) => !p.fechado), "o aviso chega antes de a ligação cair");
  m.passar(ESPERA_DO_FIM_MS);
  assert.ok(m.pares.every((p) => p.fechado));
  assert.equal(m.estado().tipo, "parada");
});

test("o navegador parou de compartilhar e a moderação encerraram a live, cada um com a sua frase", async () => {
  const m = montar();
  await m.anfitriao.transmitir(Q);
  m.cena.capturas[0]!.acabar();
  assert.deepEqual(m.estado(), { tipo: "encerrada", motivo: FRASE_PAROU_DE_COMPARTILHAR });
  assert.equal(m.anuncios.at(-1), null);
  m.anfitriao.encerrarMinhaLive(); // fora do ar: nada muda
  assert.deepEqual(m.estado(), { tipo: "encerrada", motivo: FRASE_PAROU_DE_COMPARTILHAR });
  await m.anfitriao.transmitir(Q);
  m.anfitriao.encerrarMinhaLive();
  assert.deepEqual(m.estado(), { tipo: "encerrada", motivo: FRASE_ENCERRADA });
});

test("não entra no ar: outro aparelho, sala fora, seletor fechado, erro da captura e saída durante o seletor", async () => {
  const m = montar();
  m.cena.liveDeMim = "DOAPP12345";
  await m.anfitriao.transmitir(Q);
  assert.deepEqual(m.estado(), { tipo: "encerrada", motivo: FRASE_JA_AO_VIVO });
  assert.equal(m.cena.pedidas.length, 0); // nem abre o seletor
  m.cena.liveDeMim = null;
  m.cena.ligada = false;
  await m.anfitriao.transmitir(Q);
  assert.deepEqual(m.estado(), { tipo: "encerrada", motivo: FRASE_SEM_CONEXAO });
  m.cena.ligada = true;
  m.anfitriao.encerrar();
  m.cena.proxima = () => Promise.resolve(null);
  await m.anfitriao.transmitir(Q);
  assert.equal(m.estado().tipo, "parada");
  m.cena.proxima = () => Promise.reject(new Error("NotReadableError"));
  await m.anfitriao.transmitir(Q);
  assert.deepEqual(m.estado(), { tipo: "encerrada", motivo: FRASE_NAO_CAPTUROU });
  const tardia = captura("tardia");
  let entregar = (): void => {};
  m.cena.proxima = () => new Promise((r) => { entregar = () => r(tardia); });
  const pedido = m.anfitriao.transmitir(Q);
  assert.equal(m.anfitriao.escolhendo, true);
  m.anfitriao.encerrar(); // saiu da conta com o seletor aberto
  entregar();
  await pedido;
  assert.equal(tardia.parada, true);
  assert.equal(m.estado().tipo, "parada");
  assert.deepEqual(m.anuncios, []);
});

test("um retrato atrasado com a minha própria live não é outro aparelho", async () => {
  const m = montar();
  await m.anfitriao.transmitir(Q);
  m.anfitriao.encerrar();
  m.cena.liveDeMim = "LIVE000001";
  await m.anfitriao.transmitir(Q);
  assert.equal(m.estado().tipo, "noAr");
});

test("trocar: a fonte nova vai aos mesmos remetentes, a antiga para e a live muda de nome", async () => {
  const m = montar();
  await m.anfitriao.transmitir(Q);
  await m.pedir("c-bia");
  m.cena.proxima = () => Promise.resolve(null);
  assert.equal(await m.anfitriao.trocar(), null);
  assert.equal(m.cena.capturas[0]!.parada, false);
  m.cena.proxima = () => Promise.reject(new Error("x"));
  assert.equal(await m.anfitriao.trocar(), FRASE_NAO_CAPTUROU);
  assert.equal(m.noAr().mostra, "uma aba");
  const tela = captura("tela", "a tela", false);
  m.cena.proxima = () => Promise.resolve(tela);
  await m.anfitriao.trocar();
  assert.equal(m.pares[0]!.fontes.at(-1)!.video, tela.video);
  assert.equal(m.pares[0]!.fontes.at(-1)!.audio, null);
  assert.equal(m.cena.capturas[0]!.parada, true);
  assert.equal(m.pares[0]!.fechado, false);
  assert.deepEqual([m.noAr().mostra, m.noAr().comSom, m.anuncios.at(-1)!.live.jogo, m.anuncios.at(-1)!.live.sala], ["a tela", false, "a tela", "LIVE000001"]);
  m.cena.capturas[0]!.acabar(); // o fim da fonte antiga não derruba a live
  assert.equal(m.estado().tipo, "noAr");
  tela.acabar();
  assert.equal(m.estado().tipo, "encerrada");
});

test("trocar: a fonte nova que já chega encerrada acaba a live e a antiga também para", async () => {
  const m = montar();
  await m.anfitriao.transmitir(Q);
  const morta = captura("morta");
  morta.aoAcabar = (acao) => acao();
  m.cena.proxima = () => Promise.resolve(morta);
  assert.equal(await m.anfitriao.trocar(), null);
  assert.deepEqual(m.estado(), { tipo: "encerrada", motivo: FRASE_PAROU_DE_COMPARTILHAR });
  assert.deepEqual([m.cena.capturas[0]!.parada, morta.parada], [true, true]);
});

test("captura negada pelo sistema: diz o que fazer, ao entrar no ar e ao trocar; fechar o seletor segue calado", async () => {
  const negada = (mensagem: string) => async (): Promise<MediaStream> => { throw Object.assign(new Error(mensagem), { name: "NotAllowedError" }); };
  assert.ok((await capturarTela(negada("Permission denied by system"), Q).catch((e: unknown) => e)) instanceof CapturaNegadaPeloSistema);
  assert.equal(await capturarTela(negada("Permission denied by user"), Q), null);
  assert.equal(await capturarTela(negada("Permission denied"), Q), null);
  const m = montar();
  m.cena.proxima = () => Promise.reject(new CapturaNegadaPeloSistema());
  await m.anfitriao.transmitir(Q);
  assert.deepEqual(m.estado(), { tipo: "encerrada", motivo: FRASE_CAPTURA_BLOQUEADA });
  m.cena.proxima = null;
  await m.anfitriao.transmitir(Q);
  m.cena.proxima = () => Promise.reject(new CapturaNegadaPeloSistema());
  assert.equal(await m.anfitriao.trocar(), FRASE_CAPTURA_BLOQUEADA);
  assert.equal(m.estado().tipo, "noAr");
});

test("par do anfitrião: oferta com várias linhas de vídeo e de som abre um remetente de cada", async () => {
  const linha = (kind: string) => ({
    direction: "recvonly", receiver: { track: { kind } }, faixas: [] as unknown[], setCodecPreferences: () => {},
    sender: { setStreams: () => {}, replaceTrack: async function (this: unknown, _f: unknown) {}, getParameters: () => ({ encodings: [{}] }), setParameters: async () => {} },
  });
  const linhas = [linha("audio"), linha("video"), linha("video"), linha("audio"), linha("video")];
  for (const l of linhas) l.sender.replaceTrack = async (f: unknown) => { l.faixas.push(f); };
  const g = globalThis as unknown as Record<string, unknown>;
  const antes = [g.RTCPeerConnection, g.MediaStream, g.RTCRtpReceiver];
  let ligar = (): void => {};
  g.RTCPeerConnection = class {
    localDescription = { sdp: "resposta" };
    connectionState = "new";
    getTransceivers() { return linhas; }
    async setRemoteDescription() {}
    async setLocalDescription() {}
    close() {}
    addEventListener(tipo: string, ouvir: () => void) { if (tipo === "connectionstatechange") ligar = () => { this.connectionState = "connected"; ouvir(); }; }
  };
  g.MediaStream = class {};
  g.RTCRtpReceiver = { getCapabilities: () => ({ codecs: [] }) };
  try {
    const par = criarParAnfitriaoWeb({ lista: [] } as unknown as Parameters<typeof criarParAnfitriaoWeb>[0], { aoCandidato() {}, aoConectar() {}, aoFalhar() {} });
    const fonte = { video: { id: "v", getSettings: () => ({ height: 1080 }) }, audio: { id: "a" }, qualidade: Q } as unknown as FonteDeMidia;
    assert.equal(await par.responder("v=0", fonte), "resposta");
    assert.deepEqual(linhas.map((l) => [l.direction, l.faixas.length]), [["sendonly", 1], ["sendonly", 0], ["inactive", 0], ["inactive", 0], ["inactive", 0]]);
    // o vídeo só entra com a ligação fechada (antes, o Chrome começa a codificar com 300 kbps e encolhe a captura); trocada a fonte no meio, entra a nova
    await par.trocar({ ...fonte, video: { id: "v2", getSettings: () => ({ height: 1080 }) } } as unknown as FonteDeMidia);
    assert.equal(linhas[1]!.faixas.length, 0);
    ligar();
    await assentar();
    ligar();
    assert.deepEqual(linhas[1]!.faixas.map((f) => (f as { id: string }).id), ["v2"]);
    par.fechar(); // sem isto a leitura do envio, a cada 2 s, segura o processo do teste
  } finally {
    [g.RTCPeerConnection, g.MediaStream, g.RTCRtpReceiver] = antes;
  }
});

test("trocar de fonte durante a negociação: o par recebe a nova depois de responder", async () => {
  const m = montar();
  await m.anfitriao.transmitir(Q);
  let soltar = (): void => {};
  m.cena.responder = () => new Promise<void>((r) => { soltar = r; });
  await m.pedir("c-bia");
  await m.anfitriao.trocar();
  soltar();
  await assentar();
  assert.equal(m.pares[0]!.fontes.at(-1)!.video, m.cena.capturas[1]!.video);
});

test("o par que não se prepara vira recusa e libera a vaga; a falha da ligação avisa", async () => {
  const m = montar();
  await m.anfitriao.transmitir(Q);
  m.cena.abrirPar = async () => { throw new Error("v=0 com IP"); };
  await m.pedir("c-bia");
  assert.ok(String(m.do("web_recusado")[0]!.msg.motivo).startsWith("Ana não conseguiu preparar a conexão com o navegador."));
  m.cena.abrirPar = async () => {};
  await m.pedir("c-caio");
  m.pares[0]!.eventos.aoFalhar();
  assert.equal(m.pares[0]!.fechado, true);
  assert.equal(m.do("web_parar")[0]!.para, "c-caio");
});

test("app antigo (quero_assistir): responde que a live é pelo navegador; fora do ar e sem ser daqui, calado", async () => {
  const m = montar();
  const pedir = (sala = "LIVE000001") => m.anfitriao.receberDe("c-bia", { tipo: "quero_assistir", sessao: "abc", sala }, "cx1", m.sala);
  pedir("DOAPP12345");
  assert.deepEqual(m.enviados, []);
  await m.anfitriao.transmitir(Q);
  pedir();
  assert.deepEqual(m.enviados, [{ para: "c-bia", cx: "cx1", msg: { tipo: "recusado", sessao: "abc", motivo: "Ana está transmitindo pelo navegador. Para assistir, entre em streemu.com.br/app." } }]);
});

// ---------------------------------------------------------------- captura

function midia(superficie: string | undefined, comSom = true) {
  const parados: string[] = [];
  const faixa = (kind: string) => ({
    kind, readyState: "live", contentHint: "", getSettings: () => (superficie === undefined ? {} : { displaySurface: superficie }),
    addEventListener: () => {}, stop: () => { parados.push(kind); },
  });
  let faixas = [faixa("video"), ...(comSom ? [faixa("audio")] : [])];
  const fluxo = {
    getTracks: () => [...faixas], getVideoTracks: () => faixas.filter((f) => f.kind === "video"), getAudioTracks: () => faixas.filter((f) => f.kind === "audio"),
    removeTrack: (f: unknown) => { faixas = faixas.filter((x) => x !== f); },
  } as unknown as MediaStream;
  return { fluxo, parados, restam: () => faixas.map((f) => f.kind) };
}

test("D13: som só de aba; janela, tela ou sem resposta do navegador perdem o áudio antes de qualquer uso", async () => {
  const aba = midia("browser");
  const c = (await capturarTela(async () => aba.fluxo, Q))!;
  assert.deepEqual([c.mostra, c.audio !== null, c.video.contentHint, aba.parados], ["uma aba", true, "motion", []]);
  for (const [superficie, mostra] of [["window", "uma janela"], ["monitor", "a tela"], [undefined, "a tela"], ["outra", "a tela"]] as const) {
    const m = midia(superficie);
    const x = (await capturarTela(async () => m.fluxo, Q))!;
    assert.deepEqual([x.mostra, x.audio, m.parados, m.restam()], [mostra, null, ["audio"], ["video"]], String(superficie));
  }
});

test("captura: o pedido ao navegador, o seletor fechado e os erros", async () => {
  const o = opcoesDaCaptura({ altura: 720, fps: 30 }) as Record<string, unknown>;
  assert.deepEqual(o.video, { frameRate: { ideal: 30 }, width: { ideal: 1280, max: 1280 }, height: { ideal: 720, max: 720 } });
  assert.deepEqual(o.audio, { echoCancellation: false, noiseSuppression: false, autoGainControl: false });
  assert.deepEqual([o.systemAudio, o.windowAudio, o.selfBrowserSurface, o.surfaceSwitching, o.monitorTypeSurfaces], ["exclude", "exclude", "exclude", "exclude", "include"]);
  const falha = (nome: string) => async (): Promise<MediaStream> => { throw Object.assign(new Error("x"), { name: nome }); };
  assert.equal(await capturarTela(falha("NotAllowedError"), Q), null);
  await assert.rejects(capturarTela(falha("NotReadableError"), Q));
});

test("qualidade lembrada no armazém e quem pode transmitir", () => {
  const a = armazemEmMemoria();
  assert.deepEqual(lerQualidade(a), { altura: 1080, fps: 60 });
  guardarQualidade(a, { altura: 720, fps: 30 });
  assert.deepEqual(lerQualidade(a), { altura: 720, fps: 30 });
  const mediaDevices = { getDisplayMedia: () => {} };
  const pc = { userAgent: "Mozilla/5.0 (Windows NT 10.0; Win64; x64)", mediaDevices };
  assert.equal(podeCapturarTela(pc), true);
  assert.equal(podeCapturarTela({ ...pc, mediaDevices: {} }), false);
  assert.equal(podeCapturarTela({ ...pc, userAgentData: { mobile: true } }), false);
  assert.equal(podeCapturarTela({ ...pc, userAgent: "Mozilla/5.0 (Linux; Android 14) Mobile" }), false);
  assert.equal(podeCapturarTela({ ...pc, userAgent: "Mozilla/5.0 (Macintosh)", maxTouchPoints: 5 }), false);
  assert.equal(podeCapturarTela({ ...pc, userAgent: "Mozilla/5.0 (Macintosh)" }), true);
});

test("oferta: o H264 vai para a frente e começa na metade do teto; o Opus vem em estéreo", () => {
  assert.deepEqual([tetoDeVideo({ altura: 720, fps: 30 }), tetoDeVideo({ altura: 720, fps: 60 }), tetoDeVideo({ altura: 1080, fps: 30 }), tetoDeVideo(Q)], [2500, 4000, 5000, 8000]);
  const oferta = ["v=0", "m=audio 9 X 111", "a=rtpmap:111 opus/48000/2", "a=fmtp:111 minptime=10;useinbandfec=1", "m=video 9 X 96 102 104",
    "a=rtpmap:96 VP8/90000", "a=rtpmap:102 H264/90000", "a=fmtp:102 packetization-mode=1", "a=rtpmap:104 H264/90000", ""].join("\r\n");
  assert.equal(ajustarOferta(oferta, 4000), ["v=0", "m=audio 9 X 111", "a=rtpmap:111 opus/48000/2", "a=fmtp:111 minptime=10;useinbandfec=1;stereo=1;sprop-stereo=1;maxaveragebitrate=128000",
    "m=video 9 X 102 96 104", "a=rtpmap:96 VP8/90000", "a=rtpmap:102 H264/90000", "a=fmtp:102 packetization-mode=1;x-google-start-bitrate=4000", "a=rtpmap:104 H264/90000",
    "a=fmtp:104 x-google-start-bitrate=4000", ""].join("\r\n"));
});

// ---------------------------------------------------------------- sala e link

class Socket implements SocketDaSala {
  readonly enviados: Record<string, unknown>[] = [];
  onopen: SocketDaSala["onopen"] = null;
  onmessage: SocketDaSala["onmessage"] = null;
  onclose: SocketDaSala["onclose"] = null;
  send(texto: string): void { if (texto !== "ping") this.enviados.push(JSON.parse(texto) as Record<string, unknown>); }
  close(): void {}
}

test("sala: o proto só vai no ola enquanto transmite, a reconexão repete a live e encerrar_live chega a quem transmite", () => {
  const sockets: Socket[] = [], esperas: (() => void)[] = [];
  let pedidos = 0;
  const nada = (): void => {};
  const sala = criarSalaWeb({
    apelido: "Ana", abrirSocket: () => { const s = new Socket(); sockets.push(s); return s; }, agendar: (acao) => { esperas.push(acao); return nada; },
    ouvintes: { aoMudarEstado: nada, aoReceberMembros: nada, aoReceberDe: nada, aoNaoEntregar: nada, aoEncerrarLive: nada, aoEncerrarMinhaLive: () => { pedidos++; } },
  });
  const live = { sala: "LIVE000001", jogo: "uma aba", qualidade: "720p 30 FPS", desde: 5, assistindo: 0 };
  const ola = { t: "ola", apelido: "Ana", versao: "web" }, olaLive = { ...ola, proto: 1 }, estado = { t: "estado", ao_vivo: live };
  sockets[0]!.onopen!({});
  sala.anunciar(null); // nunca transmitiu: nada a dizer
  sala.anunciar({ proto: 1, live });
  sala.anunciar({ proto: 1, live: { ...live, assistindo: 1 } });
  assert.deepEqual(sockets[0]!.enviados, [ola, olaLive, estado, { t: "estado", ao_vivo: { ...live, assistindo: 1 } }]);
  sockets[0]!.onclose!({ code: 1006 });
  esperas.at(-1)!();
  sockets[1]!.onopen!({});
  assert.deepEqual(sockets[1]!.enviados, [olaLive, { t: "estado", ao_vivo: { ...live, assistindo: 1 } }]);
  sockets[1]!.onmessage!({ data: JSON.stringify({ t: "encerrar_live" }) });
  assert.equal(pedidos, 1);
  sockets[1]!.enviados.length = 0;
  sala.anunciar(null);
  assert.deepEqual(sockets[1]!.enviados, [{ t: "estado", ao_vivo: null }, ola]);
});

function cenaDoLink(grupos = [{ id: "A", nome: "Turma" }]) {
  const criados: string[] = [], copiados: string[] = [], avisos: string[] = [], perguntas: PedidoDeDialogo[] = [];
  const cena = { noAr: true, escolha: "A" as string | null, erro: null as Error | null, semCopia: false };
  const copiar = () => copiarLinkDaMinhaLive({
    grupos: () => grupos, noAr: () => cena.noAr,
    criar: async (id) => { criados.push(id); if (cena.erro) throw cena.erro; return { link: `https://x/l/${id}` }; },
    escolher: async () => cena.escolha,
    copiar: async (t) => { if (cena.semCopia) throw new Error("sem gesto"); copiados.push(t); },
    perguntar: async (p) => { perguntas.push(p); return { botao: null }; },
    avisar: (t) => { avisos.push(t); },
  });
  return { cena, copiar, criados, copiados, avisos, perguntas };
}

test("copiar link: um grupo direto; vários perguntam qual; fora do ar não faz nada", async () => {
  const um = cenaDoLink();
  um.cena.escolha = null;
  await um.copiar();
  assert.deepEqual([um.criados, um.copiados], [["A"], ["https://x/l/A"]]);
  assert.equal(um.avisos[0], "Link copiado. Quem abrir entra no grupo Turma e assiste.");
  const dois = cenaDoLink([{ id: "A", nome: "Turma" }, { id: "B", nome: "" }]);
  dois.cena.escolha = null;
  await dois.copiar();
  assert.deepEqual(dois.criados, []);
  dois.cena.escolha = "B";
  await dois.copiar();
  assert.deepEqual([dois.criados, dois.avisos], [["B"], ["Link copiado. Quem abrir entra no grupo (sem nome) e assiste."]]);
  dois.cena.noAr = false;
  await dois.copiar();
  assert.deepEqual(dois.criados, ["B"]);
});

test("copiar link: recusa do servidor vira frase, e sem área de transferência o link vai num campo", async () => {
  const m = cenaDoLink();
  m.cena.erro = new ErroDeSessao("sem_live", "texto do servidor", 409);
  await m.copiar();
  m.cena.erro = new ErroDeSessao("outra", "Frase do servidor.", 500);
  await m.copiar();
  assert.deepEqual(m.avisos, ["O servidor ainda não vê sua live neste grupo. Espere alguns segundos e copie o link de novo.", "Frase do servidor."]);
  m.cena.erro = null;
  m.cena.semCopia = true;
  await m.copiar();
  assert.equal(m.perguntas[0]!.campo!.valor, "https://x/l/A");
});

test("a imagem segura o tamanho; com a subida apertada por ~6 s passa a segurar os quadros, e volta quando a banda volta", () => {
  const r = new RitmoDaImagem();
  assert.equal(r.modo, "maintain-resolution");
  assert.deepEqual([900, 900, 3_200, 900, 900].map((k) => r.ler(k, 8_000)), [false, false, false, false, false], "queda curta não muda nada");
  assert.equal(r.ler(900, 8_000), true);
  assert.equal(r.modo, "maintain-framerate");
  assert.deepEqual([3_300, 3_700, 3_300, 3_700].map((k) => r.ler(k, 8_000)), [false, false, false, false], "perto do limite não fica trocando");
  assert.equal(r.ler(3_700, 8_000), true);
  assert.equal(r.modo, "maintain-resolution");
  assert.deepEqual([0, 0, 0, Number.NaN].map((k) => r.ler(k, 8_000)), [false, false, false, false], "sem quadro ainda não conta como banda ruim");
  assert.equal([1_600, 1_600, 1_600].some((k) => r.ler(k, 4_000)), false, "o limite acompanha o teto da qualidade");
  const fraco = new RitmoDaImagem();
  assert.deepEqual([8_000, 8_000, 8_000].map((k) => fraco.ler(k, 8_000, true)), [false, false, true], "processador no limite: segura os quadros mesmo com banda");
  assert.equal(fraco.modo, "maintain-framerate");
  assert.equal([8_000, 8_000, 8_000].some((k) => fraco.ler(k, 8_000, false)), false, "não volta ao tamanho que sobrecarregou");
});

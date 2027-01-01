// Os módulos que o navegador atende (web/src/modulos-web/) e as decisões da casca dele, sem DOM: servidor, sala, relógio e perguntas de mentira.
import assert from "node:assert/strict";
import test from "node:test";
import { readFileSync } from "node:fs";

import { naVez, type Travas } from "../src/aba-unica";
import { armazemEmMemoria } from "../src/armazem-web";
import { primeiroPasso, telaDoEndereco } from "../src/casca-navegador-modelo";
import type { PedidoDeDialogo } from "../src/contrato";
import { CHAVE_DO_LINK_DA_LIVE, VALIDADE_DO_LINK_DA_LIVE_MS, guardarConviteDoEndereco, guardarLiveDoEndereco, linkDaLivePendente, livePendente } from "../src/entrada-convite";
import { ESPERA_DA_LIVE_PARADA_MS, PRAZO_DA_SALA_NOVA_MS, TEXTOS_DO_LINK, type TelaDoLink } from "../src/link-da-live";
import { ofereceBaixarOApp } from "../src/player-modelo";
import { botoesDaFoto, type EstadoDaMinhaConta } from "../src/perfil-conta-modelo";
import type { RespostaDeDialogo } from "../src/dialogo";
import { FRASE_FALHA_DA_PAGINA, FRASE_SO_NO_APP } from "../src/modulos-web/canal";
import { FRASE_ENTRANDO, FRASE_OUTRA_ABA, FRASE_RECONECTANDO, FRASE_SEM_GRUPO } from "../src/modulos-web/conta-e-salas";
import { DICA_DA_ENTRADA, URL_DO_LOGIN } from "../src/modulos-web/entrada";
import { confirmaRemover, detalheDoGrupo, TEXTOS } from "../src/modulos-web/grupos";
import { FRASE_LIVE_ACABOU, tempoNoAr } from "../src/modulos-web/inicio";
import { FRASE_ENVIANDO, FRASE_OCUPADO } from "../src/modulos-web/minhaconta";
import { criarModulosDoNavegador } from "../src/modulos-web/navegador";
import { PASSO_DO_USO_MS } from "../src/modulos-web/uso";
import { visualSeguro } from "../src/modulos-web/visual";
import { criarMotorWeb } from "../src/motor-web";
import { ErroDaPonte } from "../src/ponte";
import type { SocketDaSala } from "../src/sala-web";
const FRASE_REDE = "Não consegui falar com o servidor. Confira a conexão e tente de novo.";
import type { EstadoDaEntrada } from "../src/telas/entrada-modelo";
import type { EstadoDosGrupos } from "../src/telas/grupos";
import type { EstadoDoInicio } from "../src/telas/inicio-modelo";

const ORIGEM = "https://www.streemu.com.br";
const CONVITE = "ABCD-EFGH-JKMN-PQRS";
const AGORA = 10_000_000;
const FOTO = "0123456789abcdef0123456789abcdef";

class SocketFalso implements SocketDaSala {
  readonly enviados: string[] = [];
  fechado = false;
  onopen: SocketDaSala["onopen"] = null;
  onmessage: SocketDaSala["onmessage"] = null;
  onclose: SocketDaSala["onclose"] = null;
  constructor(readonly url: string) {}
  send(texto: string): void { this.enviados.push(texto); }
  close(): void { this.fechado = true; }
  abrir(): void { this.onopen?.({}); }
  membros(...membros: object[]): void { this.onmessage?.({ data: JSON.stringify({ t: "membros", grupo: { id: "g", nome: "G" }, membros, ausentes: [] }) }); }
  cair(codigo = 1006): void { this.onclose?.({ code: codigo }); }
}

const membro = (id: string, apelido: string, extra: object = {}) => ({ id, apelido, versao: "1", ao_vivo: null, ...extra });
const live = (sala = "SALA123456") => ({ sala, jogo: "Jogo X", qualidade: "1080p60", desde: AGORA - 65 * 60_000, assistindo: 2 });

interface GrupoFalso { id: string; nome: string; papel: "dono" | "membro"; membros: { id: string; apelido: string; papel: string; vis?: unknown }[] }
const grupoFalso = (id: string, nome: string, papel: "dono" | "membro" = "dono"): GrupoFalso => ({
  id, nome, papel,
  membros: [{ id: "c-eu", apelido: "Ana", papel }, { id: "c-zeca", apelido: "Zeca", papel: "membro" }, { id: "c-bia", apelido: "Bia", papel: papel === "dono" ? "membro" : "dono" }],
});

function montar(opcoes: { grupos?: GrupoFalso[]; logada?: boolean } = {}) {
  const servidor = {
    logada: opcoes.logada ?? true, semRede: false, quebrados: new Set<string>(),
    grupos: opcoes.grupos ?? [grupoFalso("GRUPOAAA", "Turma"), grupoFalso("GRUPOBBB", "Outra", "membro")],
    pedidos: [] as string[],
    foto: null as string | null, fotoInicial: false, erroDaFoto: null as [number, string] | null,
    conta: "c-eu", nome: "Ana",
    /** O que o relay responde ao link da live: a live atual (nula = parou), quem o criou ou a recusa [status, código, frase]. */
    salaDoLink: "SALA123456" as string | null, donoDoLink: "c-dono", erroDoLink: null as [number, string, string] | null, codigosDeLink: [] as string[],
    /** Segura a resposta já montada (leitura velha, envio demorado) ou a recusa jogando um erro. */
    segurar: null as ((url: string) => Promise<void> | void) | null,
  };
  const resposta = (status: number, corpo: object): Response => new Response(JSON.stringify(corpo), { status });
  const buscar = async (url: string, i: RequestInit): Promise<Response> => {
    const r = await atender(url, i);
    await servidor.segurar?.(url);
    return r;
  };
  const atender = async (url: string, i: RequestInit): Promise<Response> => {
    const corpo = typeof i.body === "string" ? (JSON.parse(i.body) as Record<string, string>) : {};
    servidor.pedidos.push(`${i.method} ${url}`);
    if (servidor.semRede) throw new TypeError("sem rede");
    if (url === "/web/estado") {
      return resposta(200, servidor.logada ? { logada: true, conta: servidor.conta, nome: servidor.nome, grupos: servidor.grupos.map((g) => ({ id: g.id, nome: g.nome })) } : { logada: false });
    }
    if (url === "/web/sair") { servidor.logada = false; return resposta(200, {}); }
    if (!servidor.logada) return resposta(401, { erro: "sem_sessao" });
    if (url === "/web/api/conta") return resposta(200, { conta: servidor.conta, nome: servidor.nome, foto: servidor.foto });
    if (url === "/web/api/conta/nome") { servidor.nome = corpo["nome"]!; return resposta(200, { nome: servidor.nome }); }
    if (url === "/web/api/conta/foto") {
      servidor.fotoInicial ||= "x-streemu-foto-inicial" in (i.headers as Record<string, string>);
      if (servidor.erroDaFoto) return resposta(servidor.erroDaFoto[0], { erro: "recusada", texto: servidor.erroDaFoto[1] });
      servidor.foto = FOTO;
      return resposta(200, { foto: FOTO, animada: false });
    }
    if (url === "/web/api/conta/foto/remover") { servidor.foto = null; return resposta(200, { foto: null }); }
    if (url === "/web/api/grupos") { const g = grupoFalso("GRUPONOVO", corpo["nome"]!); servidor.grupos.push(g); return resposta(200, { id: g.id, nome: g.nome, convite: CONVITE }); }
    if (url === "/web/api/link-live/entrar") {
      servidor.codigosDeLink.push(corpo["codigo"]!);
      if (servidor.erroDoLink) return resposta(servidor.erroDoLink[0], { erro: servidor.erroDoLink[1], texto: servidor.erroDoLink[2] });
      if (!servidor.grupos.some((g) => g.id === "GRUPOLINK")) servidor.grupos.push(grupoFalso("GRUPOLINK", "Os de sempre", "membro"));
      return resposta(200, { id: "GRUPOLINK", nome: "Os de sempre", conta: servidor.donoDoLink, sala: servidor.salaDoLink });
    }
    if (url === "/web/api/grupos/entrar") { const g = grupoFalso("GRUPOENTR", "Dos amigos", "membro"); servidor.grupos.push(g); return resposta(200, { id: g.id, nome: g.nome }); }
    const [, id = "", acao = ""] = /^\/web\/api\/grupos\/([A-Z]+)(?:\/(\w+))?$/.exec(url) ?? [];
    const g = servidor.grupos.find((x) => x.id === id);
    if (!g || servidor.quebrados.has(id)) return resposta(500, { erro: "interno" });
    if (acao === "") return resposta(200, { ...g, convite: CONVITE });
    if (acao === "sair") { servidor.grupos = servidor.grupos.filter((x) => x !== g); return resposta(200, { acabou: false }); }
    if (acao === "nome") { g.nome = corpo["nome"]!; return resposta(200, { nome: g.nome }); }
    if (acao === "convite") return resposta(200, { convite: "ZZZZ-ZZZZ-ZZZZ-ZZZZ" });
    if (acao === "remover") { g.membros = g.membros.filter((m) => m.id !== corpo["conta"]); return resposta(200, {}); }
    return resposta(404, {});
  };

  const sockets: SocketFalso[] = [], copiados: string[] = [], navegacoes: string[] = [], avisos: string[] = [];
  const perguntas: PedidoDeDialogo[] = [];
  const idasAoPalco: number[] = [];
  let sessoes = 0;
  const agendados: { acao: () => void; ms: number; vivo: boolean }[] = [];
  const cenario = {
    semSuporte: null as string | null,
    arquivo: null as Blob | null,
    responder: (p: PedidoDeDialogo): RespostaDeDialogo | Promise<RespostaDeDialogo> => ({ botao: p.botoes.at(-1)!.id }),
    copiar: async (texto: string): Promise<void> => { copiados.push(texto); },
    podeTransmitir: false,
    /** O relógio da página (o pulso de uso). */
    agora: AGORA,
    /** O grupo escolhido no menu "Link para qual grupo?". */
    grupoDoLink: "GRUPOBBB" as string | null,
  };
  let capturaParada = false;
  const armazem = armazemEmMemoria();
  const modulos = criarModulosDoNavegador({
    buscar, origem: ORIGEM, armazem,
    abrirSocket: (url) => { const s = new SocketFalso(url); sockets.push(s); return s; },
    agendar: (acao, ms) => { const item = { acao, ms, vivo: true }; agendados.push(item); return () => { item.vivo = false; }; },
    agora: () => cenario.agora,
    abrirPar: async () => ({ ofertar: async () => "v=0 oferta", aceitar: async () => {}, candidato: async () => {}, fechar: () => {} }),
    novaSessao: () => `s${++sessoes}`,
    capturar: async () => ({
      mostra: "uma aba", video: {} as MediaStreamTrack, audio: null, previa: {} as MediaStream,
      aoAcabar: () => {}, parar: () => { capturaParada = true; },
    }),
    abrirParAnfitriao: async () => ({ responder: async () => "v=0 resposta", candidato: async () => {}, trocar: async () => {}, fechar: () => {} }),
    novaSala: () => "MINHALIVE1",
    podeTransmitir: () => cenario.podeTransmitir,
    escolherGrupo: async () => cenario.grupoDoLink,
    irAoPalco: () => idasAoPalco.push(1),
    semSuporte: () => cenario.semSuporte,
    navegar: (url) => navegacoes.push(url),
    copiar: (texto) => cenario.copiar(texto),
    perguntar: async (p) => { perguntas.push(p); return cenario.responder(p); },
    avisar: (texto) => avisos.push(texto),
    abrirImagem: async () => ({ largura: 800, altura: 600, desenhar: async (r, tipo) => new Blob([`${tipo} ${r.saida}`], { type: tipo }), fechar: () => {} }),
    escolherArquivo: async () => cenario.arquivo,
  });
  const motor = criarMotorWeb({ armazem, versoes: [], canal: modulos.canal });
  const inicio = motor.modulo<EstadoDoInicio>("inicio"), grupos = motor.modulo<EstadoDosGrupos>("grupos");
  let ultimoInicio: EstadoDoInicio | undefined, ultimoGrupos: EstadoDosGrupos | undefined;
  inicio.aoMudar((e) => { ultimoInicio = e; });
  grupos.aoMudar((e) => { ultimoGrupos = e; });
  /** Espera as promessas e roda o que foi agendado "para já" (a leitura dos detalhes dos grupos). */
  const assentar = async (): Promise<void> => {
    for (let volta = 0; volta < 6; volta++) {
      await new Promise<void>((r) => setTimeout(r, 0));
      for (const item of agendados.filter((a) => a.vivo && a.ms === 0)) { item.vivo = false; item.acao(); }
    }
  };
  /** Lê a conta, abre as salas e deixa os detalhes dos grupos carregados. */
  const ligar = async (): Promise<void> => {
    modulos.salas.ativar();
    await grupos.obter();
    await assentar();
  };
  return {
    servidor, sockets, copiados, navegacoes, idasAoPalco, avisos, perguntas, agendados, cenario, armazem, modulos, motor, inicio, grupos, assentar, ligar,
    capturaParada: () => capturaParada,
    inicioAtual: () => ultimoInicio!, gruposAtual: () => ultimoGrupos!,
  };
}

const recusa = (codigo: string, frase?: string) => (e: unknown): boolean => e instanceof ErroDaPonte && e.codigo === codigo && (frase === undefined || e.frase === frase);

// ---------------------------------------------------------------- canal e entrada

test("canal: módulo ou ação que o navegador não atende recusa, e toda falha vira frase do navegador", async () => {
  const m = montar();
  await assert.rejects(m.motor.modulo("cinema").obter(), recusa("indisponivel", "Esta tela só existe no app do Streemu por enquanto. Abra pelo app do PC."));
  await assert.rejects(m.inicio.acao("previa"), recusa("indisponivel", FRASE_SO_NO_APP));
  await assert.rejects(m.inicio.acao("toString"), recusa("indisponivel", FRASE_SO_NO_APP));
  m.servidor.semRede = true;
  await assert.rejects(m.inicio.obter(), recusa("servidor_indisponivel", FRASE_REDE));
  m.servidor.semRede = false;
  assert.equal((await m.inicio.obter()).sala.situacao, "fora"); // a falha de rede não fica guardada
  m.modulos.canal.registrar("quebrado", { obter: () => { throw new Error("defeito"); }, acoes: {} });
  await assert.rejects(m.motor.modulo("quebrado").obter(), recusa("falha_no_navegador", FRASE_FALHA_DA_PAGINA));
});

test("o motor web sem canal continua recusando tudo (as provas locais com ?motor=web)", async () => {
  const motor = criarMotorWeb({ armazem: armazemEmMemoria(), versoes: [] });
  await assert.rejects(motor.modulo("inicio").obter(), recusa("indisponivel"));
  assert.equal(motor.temApp(), false);
});

test("entrada: passo 1 sem código nem endereço, o login volta para /app", async () => {
  const m = montar({ logada: false });
  const entrada = m.motor.modulo<EstadoDaEntrada>("entrada");
  assert.deepEqual(await entrada.obter(), { passo: 1, ocupado: false, dica: { texto: DICA_DA_ENTRADA, erro: false }, temEndereco: false });
  await entrada.acao("entrar");
  await entrada.acao("privacidade");
  assert.deepEqual(m.navegacoes, [URL_DO_LOGIN, "/privacidade"]);
  assert.equal(URL_DO_LOGIN, "/entrar?destino=web&volta=/app");
  await assert.rejects(entrada.acao("copiarEndereco"), recusa("indisponivel"));
});

// ---------------------------------------------------------------- conta e salas

test("uma sala por grupo, com o nome da conta; a mesma pessoa em dois grupos aparece uma vez, valendo a que está ao vivo", async () => {
  const m = montar();
  await m.ligar();
  assert.deepEqual(m.sockets.map((s) => s.url), ["wss://www.streemu.com.br/web/sala/GRUPOAAA", "wss://www.streemu.com.br/web/sala/GRUPOBBB"]);
  const [a, b] = [m.sockets[0]!, m.sockets[1]!];
  assert.equal(m.modulos.salas.situacaoDaSala().frase, FRASE_ENTRANDO);
  a.abrir(); b.abrir();
  assert.deepEqual(JSON.parse(a.enviados[0]!), { t: "ola", apelido: "Ana", versao: "web" });
  a.membros(membro("c-eu", "Ana", { ao_vivo: live("MINHA12345") }), membro("c-bia", "Bia"));
  b.membros(membro("c-bia", "Bia", { ao_vivo: live(), proto: 1 }), membro("c-zeca", "Zeca"));
  const e = m.inicioAtual();
  assert.deepEqual(e.sala, { situacao: "ligada", frase: "" });
  assert.deepEqual(e.lives.map((l) => [l.id, l.nome, l.tempo, l.jogo, l.miniatura, l.pessoas]), [["c-bia", "Bia", "1 h 05 min", "Jogo X", null, []]]);
  assert.deepEqual([e.minha, e.convites, e.assistirTodos, e.palcoCheio], [null, [], false, false]);
});

test("um grupo fora do ar não esconde as lives do outro; todos fora dizem que está reconectando", async () => {
  const m = montar();
  await m.ligar();
  const [a, b] = [m.sockets[0]!, m.sockets[1]!];
  a.abrir(); b.abrir();
  b.membros(membro("c-bia", "Bia", { ao_vivo: live(), proto: 1 }));
  a.cair();
  assert.equal(m.inicioAtual().sala.situacao, "ligada");
  assert.equal(m.inicioAtual().lives.length, 1);
  b.cair();
  assert.deepEqual(m.inicioAtual().sala, { situacao: "fora", frase: FRASE_RECONECTANDO });
  assert.equal(m.inicioAtual().lives.length, 0); // o retrato velho não fica na tela
});

test("sessão vencida: o fecho 4004 e a conexão que não abre fecham tudo", async () => {
  const m = montar();
  await m.ligar();
  m.sockets[0]!.cair(4004);
  assert.equal(m.modulos.salas.situacao.tipo, "deslogada");
  assert.equal(m.sockets[1]!.fechado, true);

  const n = montar();
  await n.ligar();
  n.servidor.logada = false;
  n.sockets[0]!.cair(1006); // nem abriu: o navegador não diz o motivo
  await n.assentar();
  assert.equal(n.modulos.salas.situacao.tipo, "deslogada");
});

test("removido de um grupo: ele some, a tela avisa e a sala não reabre mesmo com o índice atrasado", async () => {
  const m = montar();
  await m.ligar();
  m.sockets[0]!.abrir();
  m.sockets[0]!.cair(4003);
  await m.assentar();
  assert.deepEqual(m.inicioAtual().aviso, { texto: "Você foi removido do grupo Turma.", atencao: true });
  assert.deepEqual(m.gruposAtual().grupos.map((g) => g.id), ["GRUPOBBB"]);
  assert.equal(m.sockets.length, 2);
});

test("saí do grupo ou a pessoa saiu dele: a live dela para só sem outro grupo em comum; sala reconectando não para", async () => {
  const m = montar();
  await m.ligar();
  const [a, b] = [m.sockets[0]!, m.sockets[1]!];
  a.abrir(); b.abrir();
  const bia = membro("c-bia", "Bia", { ao_vivo: live(), proto: 1 });
  a.membros(bia);
  b.membros(bia);
  await m.inicio.acao("assistir", { id: "c-bia" });
  await m.assentar();
  const peca = () => m.modulos.grade.pecas()[0]!;
  a.membros(); // ela saiu do grupo A; segue no B
  assert.equal(peca().fase, "pedindo");
  b.cair(); // só reconectando: o retrato some, ela não saiu
  assert.equal(peca().fase, "pedindo");
  a.cair(4003); // fui removido do A: o B ainda a tem
  await m.assentar();
  assert.equal(peca().fase, "pedindo");
});

test("removido do único grupo em comum: a live para sem reconectar", async () => {
  const m = montar();
  await m.ligar();
  const a = m.sockets[0]!;
  a.abrir();
  a.membros(membro("c-bia", "Bia", { ao_vivo: live(), proto: 1 }));
  await m.inicio.acao("assistir", { id: "c-bia" });
  await m.assentar();
  a.cair(4003);
  await m.assentar();
  assert.deepEqual([m.modulos.grade.pecas()[0]!.fase, m.modulos.grade.pecas()[0]!.frase], ["encerrada", "Você não está mais em nenhum grupo com Bia."]);
});

test("com outra aba aberta a Início diz isso, sem a frase da internet; sem grupo, convida a criar", async () => {
  const m = montar();
  assert.deepEqual((await m.inicio.obter()).sala, { situacao: "fora", frase: FRASE_OUTRA_ABA, apoio: false });
  assert.equal(m.sockets.length, 0);
  m.modulos.salas.ativar(); // a outra fechou
  assert.equal(m.sockets.length, 2);
  m.modulos.salas.encerrar();
  assert.ok(m.sockets.every((s) => s.fechado));

  const n = montar({ grupos: [] });
  assert.deepEqual((await n.inicio.obter()).sala, { situacao: "semGrupo", frase: FRASE_SEM_GRUPO });
});

test("a trava da aba: a segunda espera e entra sozinha quando a primeira solta", async () => {
  let ocupada = false;
  const fila: (() => void)[] = [];
  const travas = {
    request(_nome: string, a: unknown, b?: unknown): Promise<unknown> {
      const fazer = (typeof a === "function" ? a : b) as (t: unknown) => Promise<void> | undefined;
      const rodar = (): void => { ocupada = true; void fazer({})?.then(() => { ocupada = false; fila.shift()?.(); }); };
      if (!ocupada) rodar();
      else if (typeof a === "function") fila.push(rodar);
      else void fazer(null);
      return Promise.resolve();
    },
  } as Travas;
  const feito: string[] = [];
  const soltarUm = naVez(travas, () => feito.push("um"), () => feito.push("um espera"));
  naVez(travas, () => feito.push("dois"), () => feito.push("dois espera"));
  assert.deepEqual(feito, ["um", "dois espera"]);
  soltarUm();
  await new Promise<void>((r) => setTimeout(r, 0));
  assert.deepEqual(feito, ["um", "dois espera", "dois"]);
  naVez(undefined, () => feito.push("sem Web Locks"), () => {});
  assert.equal(feito.at(-1), "sem Web Locks");
});

// ---------------------------------------------------------------- início

test("assistir abre o palco sem recarregar e manda a oferta pela sala do grupo; sem proto, proto novo e live que acabou recusam", async () => {
  const m = montar();
  await m.ligar();
  m.sockets[0]!.abrir();
  m.sockets[0]!.membros(
    membro("c-bia", "Bia", { ao_vivo: live(), proto: 1 }), membro("c-zeca", "Zeca", { ao_vivo: live() }), membro("c-gui", "Rui", { ao_vivo: live(), proto: 2 }),
  );
  await m.inicio.acao("assistir", { id: "c-bia" });
  await m.assentar();
  const oferta = m.sockets[0]!.enviados.map((t) => JSON.parse(t) as { t: string; para?: string; msg?: Record<string, unknown> }).find((x) => x.msg?.["tipo"] === "web_oferta")!;
  assert.deepEqual([oferta.para, oferta.msg!["sala"], oferta.msg!["sessao"]], ["c-bia", "SALA123456", "s1"]);
  assert.deepEqual([m.idasAoPalco.length, m.navegacoes.length, m.modulos.grade.quantas()], [1, 0, 1]);
  assert.deepEqual([m.inicioAtual().lives[0]!.abrindo, m.inicioAtual().lives[0]!.podeDesistir], [true, true]);
  await assert.rejects(m.inicio.acao("assistir", { id: "c-zeca" }), recusa("sem_navegador", "O Streemu de Zeca ainda não transmite para o navegador. Peça para atualizar o app."));
  await assert.rejects(m.inicio.acao("assistir", { id: "c-gui" }), recusa("pagina_velha", "Esta página está desatualizada. Recarregue e tente de novo."));
  await assert.rejects(m.inicio.acao("assistir", { id: "c-ninguem" }), recusa("dado_recusado", FRASE_LIVE_ACABOU));
  await m.inicio.acao("parar", { id: "c-bia" });
  assert.deepEqual([m.modulos.grade.quantas(), m.inicioAtual().lives[0]!.abrindo], [0, false]);
  assert.ok(m.sockets[0]!.enviados.some((t) => t.includes('"web_parar"')), "quem transmite fica sabendo que parei");
});

test("navegador sem WebRTC ou H.264: a frase diz o que fazer e nada é pedido", async () => {
  const m = montar();
  m.cenario.semSuporte = "Este navegador não toca lives.";
  await m.ligar();
  m.sockets[0]!.abrir();
  m.sockets[0]!.membros(membro("c-bia", "Bia", { ao_vivo: live(), proto: 1 }));
  await assert.rejects(m.inicio.acao("assistir", { id: "c-bia" }), recusa("sem_navegador", "Este navegador não toca lives."));
  assert.equal(m.modulos.grade.quantas(), 0);
});

test("tempo no ar como no app, e o relógio de um minuto só existe com alguém ao vivo", async () => {
  assert.deepEqual([0, 59_999, 60_000, 59 * 60_000, 60 * 60_000, 125 * 60_000].map((t) => tempoNoAr(AGORA - t, AGORA)), ["agora", "agora", "1 min", "59 min", "1 h 00 min", "2 h 05 min"]);
  const m = montar();
  await m.ligar();
  m.sockets[0]!.abrir();
  const relogios = () => m.agendados.filter((a) => a.vivo && a.ms === 60_000).length;
  assert.equal(relogios(), 0);
  m.sockets[0]!.membros(membro("c-bia", "Bia", { ao_vivo: live() }));
  m.sockets[0]!.membros(membro("c-bia", "Bia", { ao_vivo: live() }));
  assert.equal(relogios(), 1);
});

test("animações leves vêm da opção local", async () => {
  const m = montar();
  assert.equal((await m.inicio.obter()).leve, false);
  m.armazem.gravar("streemu.config.animacoesLeves", "1");
  m.modulos.mudouAConfig();
  assert.equal(m.inicioAtual().leve, true);
});

// ---------------------------------------------------------------- grupos

test("grupos: dono primeiro e depois o nome, textos do app; um grupo com defeito não derruba o outro", async () => {
  const m = montar();
  m.servidor.quebrados.add("GRUPOBBB");
  await m.ligar();
  const e = m.gruposAtual();
  assert.equal(e.carregando, false);
  assert.deepEqual(e.grupos.map((g) => [g.detalhe, g.dono, g.pessoas?.map((p) => p.apelido) ?? null]), [["3 pessoas · você é o dono", true, ["Ana", "Bia", "Zeca"]], ["carregando...", false, null]]);
  assert.equal(e.vazio, TEXTOS.vazio);
  assert.equal(detalheDoGrupo("membro", 1), "1 pessoa · você é membro");
});

test("o visual que vem do relay: só cor conhecida e nível inteiro na faixa; insígnia nunca", () => {
  assert.deepEqual(visualSeguro({ cor: "lilas", nc: 12, ins: "x" }), { cor: "lilas", nivelConta: 12, foto: null });
  assert.deepEqual(visualSeguro({ cor: "url(x)", nc: 1.5 }), { cor: null, nivelConta: null, foto: null });
  for (const ruim of [null, "texto", 3, { nc: 0 }, { nc: -1 }, { nc: 100_001 }]) assert.deepEqual(visualSeguro(ruim), { cor: null, nivelConta: null, foto: null });
  assert.equal(visualSeguro({ foto: FOTO }).foto, `/fotos/${FOTO}/m`);
  for (const ruim of ["../x", FOTO.slice(1), FOTO.toUpperCase(), 7]) assert.equal(visualSeguro({ foto: ruim }).foto, null);
});

test("criar e entrar: validam como o app, copiam o link e atualizam lista e salas", async () => {
  const m = montar();
  await m.ligar();
  assert.deepEqual(await m.grupos.acao("criar", { nome: "   " }), { ok: false });
  assert.equal(m.gruposAtual().aviso?.texto, TEXTOS.semNome);
  assert.deepEqual(await m.grupos.acao("entrar", { convite: "nada disso" }), { ok: false });
  assert.equal(m.gruposAtual().aviso?.texto, TEXTOS.conviteErrado);
  assert.ok(!m.servidor.pedidos.some((p) => p.startsWith("POST")));

  assert.deepEqual(await m.grupos.acao("criar", { nome: " Novo " }), { ok: true });
  assert.equal(m.gruposAtual().aviso?.texto, "Grupo \"Novo\" criado. O link do convite foi copiado: mande a quem você quer no grupo.");
  assert.deepEqual(m.copiados, [`${ORIGEM}/g/ABCDEFGHJKMNPQRS`]);
  assert.equal(m.sockets.at(-1)!.url, "wss://www.streemu.com.br/web/sala/GRUPONOVO");
  assert.deepEqual(await m.grupos.acao("entrar", { convite: `${ORIGEM}/g/abcd-efgh-jkmn-pqrs` }), { ok: true });
  assert.equal(m.gruposAtual().aviso?.texto, "Você entrou no grupo \"Dos amigos\".");
});

test("copiar usa o convite já carregado dentro do clique; se o navegador negar, mostra o link", async () => {
  const m = montar();
  await m.ligar();
  const antes = m.servidor.pedidos.length;
  const pedido = m.grupos.acao("copiar", { grupo: "GRUPOAAA" });
  assert.equal(m.copiados.length, 1, "a cópia sai no mesmo passo do clique, sem rede no meio");
  await pedido;
  assert.equal(m.servidor.pedidos.length, antes);
  assert.equal(m.gruposAtual().aviso?.texto, TEXTOS.linkCopiado);
  m.cenario.copiar = () => Promise.reject(new Error("negado"));
  await m.grupos.acao("copiar", { grupo: "GRUPOAAA" });
  assert.deepEqual(m.gruposAtual().aviso, { texto: `O navegador não deixou copiar. Copie este link: ${ORIGEM}/g/ABCDEFGHJKMNPQRS`, erro: true, seq: 2 });
});

test("pergunta cancelada não faz nada", async () => {
  const m = montar();
  await m.ligar();
  const antes = m.servidor.pedidos.filter((p) => p.startsWith("POST")).length;
  m.cenario.responder = () => ({ botao: null });
  for (const [acao, dados] of [["renomear", {}], ["trocar", {}], ["sair", {}], ["remover", { pessoa: "c-zeca" }]] as const) {
    assert.deepEqual(await m.grupos.acao(acao, { grupo: "GRUPOAAA", ...dados }), { ok: true });
  }
  assert.equal(m.servidor.pedidos.filter((p) => p.startsWith("POST")).length, antes);
  assert.equal(m.perguntas.at(-1)!.texto, confirmaRemover("Zeca"));
});

test("renomear, trocar, remover e sair com a resposta sim", async () => {
  const m = montar();
  await m.ligar();
  m.cenario.responder = (p) => (p.campo ? { botao: "salvar", texto: " Turma nova " } : { botao: "sim" });
  await m.grupos.acao("renomear", { grupo: "GRUPOAAA" });
  assert.equal(m.gruposAtual().aviso?.texto, "Grupo renomeado para \"Turma nova\".");
  await m.assentar();
  await m.grupos.acao("trocar", { grupo: "GRUPOAAA" });
  assert.equal(m.copiados.at(-1), `${ORIGEM}/g/ZZZZZZZZZZZZZZZZ`);
  await m.assentar();
  await m.grupos.acao("remover", { grupo: "GRUPOAAA", pessoa: "c-zeca" });
  assert.equal(m.gruposAtual().aviso?.texto, "Pessoa removida do grupo.");
  await m.grupos.acao("sair", { grupo: "GRUPOBBB" });
  assert.equal(m.gruposAtual().aviso?.texto, "Você saiu do grupo \"Outra\".");
  assert.deepEqual(m.gruposAtual().grupos.map((g) => g.id), ["GRUPOAAA"]);
  assert.equal(m.sockets[1]!.fechado, true);
});

test("perder a posse durante a pergunta não muda nada; quem não é dono nem chega a perguntar", async () => {
  const m = montar();
  await m.ligar();
  m.cenario.responder = () => { m.servidor.grupos[0]!.papel = "membro"; return { botao: "sim" }; };
  assert.deepEqual(await m.grupos.acao("remover", { grupo: "GRUPOAAA", pessoa: "c-zeca" }), { ok: false });
  assert.equal(m.gruposAtual().aviso?.texto, TEXTOS.sumiuGrupo);
  assert.ok(!m.servidor.pedidos.some((p) => p.endsWith("/remover")));
  await assert.rejects(m.grupos.acao("trocar", { grupo: "GRUPOBBB" }), recusa("valor_invalido", TEXTOS.sumiuGrupo));
  await assert.rejects(m.grupos.acao("sair", { grupo: "NAOEXISTE" }), recusa("valor_invalido"));
});

test("clique duplo: o segundo pedido é recusado enquanto o primeiro está aberto", async () => {
  const m = montar();
  await m.ligar();
  let responder: (r: RespostaDeDialogo) => void = () => {};
  m.cenario.responder = () => new Promise<RespostaDeDialogo>((r) => { responder = r; });
  const primeiro = m.grupos.acao("sair", { grupo: "GRUPOAAA" });
  await assert.rejects(m.grupos.acao("sair", { grupo: "GRUPOAAA" }), recusa("ocupado", TEXTOS.ocupado));
  responder({ botao: null });
  await primeiro;
  assert.equal(m.perguntas.length, 1);
});

test("convite pendente: pergunta antes, com o foco no botão seguro; só entra no sim", async () => {
  const m = montar();
  await m.ligar();
  m.cenario.responder = () => ({ botao: "nao" });
  assert.equal(await m.modulos.grupos.perguntarConvite("ABCDEFGHJKMNPQRS"), false);
  assert.equal(m.perguntas[0]!.focoNoSeguro, true);
  assert.deepEqual(m.avisos, [TEXTOS.conviteRecusado]);
  assert.ok(!m.servidor.pedidos.includes("POST /web/api/grupos/entrar"));
  m.cenario.responder = () => ({ botao: "entrar" });
  assert.equal(await m.modulos.grupos.perguntarConvite("ABCDEFGHJKMNPQRS"), true);
  assert.equal(m.avisos.at(-1), "Você entrou no grupo \"Dos amigos\".");
});

// ---------------------------------------------------------------- casca

test("primeiro passo da casca: entrada, live pendente, convite e tela do endereço", () => {
  const nada = { logada: true, live: "", convite: "", fragmento: "" };
  assert.deepEqual(primeiroPasso({ ...nada, logada: false, live: "SALA123456" }), { tipo: "entrada" });
  assert.deepEqual(primeiroPasso({ ...nada, live: "SALA123456" }), { tipo: "tela", tela: "palco", convite: "", live: "SALA123456" });
  assert.deepEqual(primeiroPasso(nada), { tipo: "tela", tela: "inicio", convite: "", live: "" });
  assert.deepEqual(primeiroPasso({ ...nada, convite: "ABCDEFGHJKMNPQRS" }), { tipo: "tela", tela: "grupos", convite: "ABCDEFGHJKMNPQRS", live: "" });
  assert.deepEqual(primeiroPasso({ ...nada, fragmento: "#novidades" }), { tipo: "tela", tela: "novidades", convite: "", live: "" });
  assert.equal(telaDoEndereco("#palco"), "palco");
  assert.equal(telaDoEndereco("#transmitir"), "transmitir");
  for (const ruim of ["#cinema", "#live=abc", "#convite=x", ""]) assert.equal(telaDoEndereco(ruim), null);
});

test("perfil no navegador: lê a foto da conta, envia a escolhida pela rota do site e remove; nunca manda sozinho", async () => {
  const m = montar();
  await m.ligar();
  const conta = m.motor.modulo<EstadoDaMinhaConta>("minhaconta");
  const antes = await conta.obter();
  assert.deepEqual([antes.navegador, antes.nome, antes.avatar, antes.temAvatar, antes.semFoto], [true, "Ana", null, false, false]);
  assert.equal(m.servidor.pedidos.filter((p) => p.includes("/conta/foto")).length, 0);
  m.cenario.arquivo = new Blob([new Uint8Array([0xff, 0xd8, 0xff, 0xe0])]);
  await conta.acao("escolherAvatar");
  await m.assentar();
  assert.deepEqual([conta.estado!.avatar, conta.estado!.temAvatar, conta.estado!.foto], [`/fotos/${FOTO}/g`, true, null]);
  await conta.acao("removerAvatar");
  await m.assentar();
  assert.deepEqual([conta.estado!.avatar, conta.estado!.temAvatar], [null, false]);
  assert.deepEqual(m.servidor.pedidos.filter((p) => p.includes("/conta/foto")), ["POST /web/api/conta/foto", "POST /web/api/conta/foto/remover"]);
  assert.equal(m.servidor.fotoInicial, false);
});

test("perfil no navegador: recusa do servidor vira a frase dele; falha passageira deixa tentar de novo", async () => {
  const m = montar();
  await m.ligar();
  const conta = m.motor.modulo<EstadoDaMinhaConta>("minhaconta");
  await conta.obter();
  m.cenario.arquivo = new Blob([new Uint8Array([0xff, 0xd8, 0xff, 0xe0])]);
  m.servidor.erroDaFoto = [429, "Foram muitas fotos nesta hora. Espere."];
  await conta.acao("escolherAvatar");
  await m.assentar();
  assert.deepEqual(conta.estado!.foto, { texto: "Foram muitas fotos nesta hora. Espere.", tentar: false });
  m.servidor.erroDaFoto = [503, "As fotos não estão disponíveis agora."];
  await conta.acao("escolherAvatar");
  await m.assentar();
  assert.equal(conta.estado!.foto!.tentar, true);
  m.servidor.erroDaFoto = null;
  await conta.acao("tentarFoto");
  await m.assentar();
  assert.deepEqual([conta.estado!.foto, conta.estado!.temAvatar], [null, true]);
});

test("foto no navegador: a da sala aparece na Início e nos Grupos e some quando é removida", async () => {
  const m = montar();
  await m.ligar();
  const a = m.sockets[0]!;
  a.abrir();
  const bia = (vis: object) => membro("c-bia", "Bia", { ao_vivo: live(), proto: 1, vis });
  a.membros(bia({ foto: FOTO }));
  await m.grupos.obter();
  await m.assentar();
  await m.inicio.obter();
  assert.equal(m.inicio.estado!.lives[0]!.avatar, `/fotos/${FOTO}/m`);
  assert.equal(m.grupos.estado!.avatares["c-bia"], `/fotos/${FOTO}/m`);
  a.membros(bia({}));
  await m.assentar();
  assert.equal(m.inicio.estado!.lives[0]!.avatar, null);
  assert.equal(m.grupos.estado!.avatares["c-bia"], undefined);
});

/** Uma resposta presa até `soltar`. */
function trava() {
  let soltar = (): void => {};
  const presa = new Promise<void>((r) => { soltar = r; });
  return { presa, soltar };
}
const JPEG_MINIMO = () => new Blob([new Uint8Array([0xff, 0xd8, 0xff, 0xe0])]);
const OUTRA = "f".repeat(32);

async function perfil() {
  const m = montar();
  await m.ligar();
  const conta = m.motor.modulo<EstadoDaMinhaConta>("minhaconta");
  conta.aoMudar(() => {});
  await conta.obter();
  m.cenario.arquivo = JPEG_MINIMO();
  const daFoto = () => m.servidor.pedidos.filter((p) => p.includes("/conta/foto"));
  return { m, conta, daFoto };
}

test("perfil no navegador: uma operação da foto por vez; a segunda é recusada e a tela fica sabendo", async () => {
  const { m, conta, daFoto } = await perfil();
  const t = trava();
  m.servidor.segurar = (url) => (url === "/web/api/conta/foto" ? t.presa : undefined);
  const primeira = conta.acao("escolherAvatar");
  await m.assentar();
  assert.equal(conta.estado!.ocupada, true);
  assert.deepEqual(botoesDaFoto(conta.estado!), { remover: true, escolherETentar: true });
  for (const acao of ["removerAvatar", "escolherAvatar"]) assert.deepEqual(await conta.acao(acao), { aviso: FRASE_OCUPADO, erro: true });
  assert.equal(conta.estado!.foto!.texto, FRASE_ENVIANDO); // a recusa não apaga o "Enviando" da primeira
  t.soltar();
  await primeira;
  await m.assentar();
  assert.deepEqual([conta.estado!.ocupada, conta.estado!.temAvatar, daFoto()], [false, true, ["POST /web/api/conta/foto"]]);
  // o app não manda `ocupada`: escolher e tentar ficam como a tela os deixou
  assert.deepEqual(botoesDaFoto({ temAvatar: true }), { remover: false, escolherETentar: null });
});

test("perfil no navegador: a foto escolhida para uma conta não vai para outra", async () => {
  for (const nova of [{ conta: "c-outra", logada: true }, { conta: "c-eu", logada: false }]) {
    const { m, conta, daFoto } = await perfil();
    const t = trava();
    m.cenario.arquivo = null;
    const escolha = t.presa.then(() => JPEG_MINIMO());
    Object.defineProperty(m.cenario, "arquivo", { get: () => escolha });
    const acao = conta.acao("escolherAvatar");
    await m.assentar();
    Object.assign(m.servidor, nova);
    await m.modulos.salas.recarregar();
    t.soltar();
    assert.deepEqual(await acao, {});
    assert.deepEqual(daFoto(), []);
  }
});

test("perfil no navegador: a leitura da foto que falhou é tentada no próximo aviso da sala", async () => {
  const { m, conta } = await perfil();
  const a = m.sockets[0]!;
  a.abrir();
  const eu = () => a.membros(membro("c-eu", "Ana", { vis: { foto: FOTO } }));
  m.servidor.foto = FOTO;
  m.servidor.segurar = (url) => { if (url === "/web/api/conta") throw new TypeError("sem rede"); };
  eu();
  await m.assentar();
  assert.equal(conta.estado!.temAvatar, false);
  m.servidor.segurar = null;
  eu();
  await m.assentar();
  assert.equal(conta.estado!.avatar, `/fotos/${FOTO}/g`);
});

test("perfil no navegador: a troca que chega com a primeira leitura a caminho não se perde", async () => {
  const m = montar();
  await m.ligar();
  const a = m.sockets[0]!;
  a.abrir();
  const conta = m.motor.modulo<EstadoDaMinhaConta>("minhaconta");
  const t = trava();
  m.servidor.foto = OUTRA;
  m.servidor.segurar = (url) => (url === "/web/api/conta" ? t.presa : undefined);
  const lendo = conta.obter();
  await m.assentar();
  m.servidor.foto = FOTO;
  m.servidor.segurar = null;
  a.membros(membro("c-eu", "Ana", { vis: { foto: FOTO } }));
  t.soltar();
  assert.equal((await lendo).avatar, `/fotos/${FOTO}/g`);
});

test("perfil no navegador: o nome aceito é salvo mesmo se as salas não recarregarem", async () => {
  const { m, conta } = await perfil();
  m.servidor.segurar = (url) => { if (url === "/web/estado") throw new TypeError("sem rede"); };
  assert.deepEqual(await conta.acao("salvarNome", { nome: "Ana Nova" }), { ok: true, texto: "Nome salvo." });
  await m.assentar();
  assert.equal(conta.estado!.nome, "Ana Nova");
});

// ---------------------------------------------------------------- link da live (spec 059)

const CODIGO_DO_LINK = "ABCDEFGHJKMNPQRSTUVW";
const cliqueHa = (ms: number): string => `${CODIGO_DO_LINK}:${Date.now() - ms}`;

function abaNova(guardado: Record<string, string> = {}): Map<string, string> {
  const aba = new Map(Object.entries(guardado));
  Object.defineProperty(globalThis, "sessionStorage", {
    configurable: true,
    value: { getItem: (c: string) => aba.get(c) ?? null, setItem: (c: string, v: string) => { aba.set(c, v); }, removeItem: (c: string) => { aba.delete(c); } },
  });
  return aba;
}

/** Aba com o código que a página /l/ guardou, conta carregada e salas abertas. */
async function comLink() {
  const aba = abaNova({ [CHAVE_DO_LINK_DA_LIVE]: cliqueHa(0) });
  const m = montar();
  await m.ligar();
  const telas: TelaDoLink[] = [];
  const usar = async (): Promise<void> => { await m.modulos.entrarPeloLink((t) => { telas.push(t); }); await m.assentar(); };
  return { ...m, aba, telas, usar };
}

test("link da live: entra no grupo, abre a sala dele e a live no palco; o código é apagado", async () => {
  const m = await comLink();
  await m.usar();
  assert.deepEqual(m.servidor.codigosDeLink, [CODIGO_DO_LINK]);
  assert.equal(m.aba.size, 0);
  assert.deepEqual(m.perguntas, []); // o clique na página do link já foi o aceite
  assert.deepEqual(m.avisos, ['Você entrou no grupo "Os de sempre".']);
  const nova = m.sockets.at(-1)!;
  assert.equal(nova.url, "wss://www.streemu.com.br/web/sala/GRUPOLINK");
  assert.ok(m.agendados.some((a) => a.vivo && a.ms === PRAZO_DA_SALA_NOVA_MS));
  assert.equal(m.modulos.grade.quantas(), 0);
  nova.abrir();
  nova.membros(membro("c-eu", "Ana"), membro("c-dono", "Dono", { ao_vivo: live("OUTRA12345"), proto: 1 })); // recomeçou a live nesse meio tempo: o link segue a pessoa
  await m.assentar();
  assert.deepEqual(m.telas, ["palco"]);
  assert.deepEqual(m.modulos.grade.pecas().map((p) => [p.conta, p.sala]), [["c-dono", "OUTRA12345"]]);
  await m.usar(); // nada pendente: não pede de novo
  assert.equal(m.servidor.codigosDeLink.length, 1);
});

/** A sala do grupo do link conecta e conta quem está nela. */
async function salaDoGrupo(m: Awaited<ReturnType<typeof comLink>>, dono: Record<string, unknown> = {}): Promise<void> {
  const socket = m.sockets.filter((s) => s.url.endsWith("/web/sala/GRUPOLINK")).at(-1)!;
  if (socket.enviados.length === 0) socket.abrir(); // o ola sai ao abrir
  socket.membros(membro("c-eu", "Ana"), membro("c-dono", "Dono", { proto: 1, ...dono }), membro("c-bia", "Bia", { ao_vivo: live("BIA1234567"), proto: 1 }));
  await m.assentar();
}

/** Link de uma live que parou há pouco; a caixa responde com `botao`. */
async function parada(botao: string | null) {
  const m = await comLink();
  m.servidor.salaDoLink = null;
  m.cenario.responder = () => ({ botao });
  await m.usar();
  return m;
}

const esperasDaLive = (m: Awaited<ReturnType<typeof comLink>>) => m.agendados.filter((a) => a.vivo && a.ms === ESPERA_DA_LIVE_PARADA_MS).length;

test("link da live: sala nula avisa que parou, espera sem pedir nada à rede e abre quando o dono volta", async () => {
  const m = await parada("esperar");
  assert.deepEqual(m.perguntas.map((p) => [p.texto, p.botoes.map((b) => b.rotulo)]), [[TEXTOS_DO_LINK.parou, ["Desistir", "Esperar"]]]);
  assert.equal(m.aba.size, 0);
  await salaDoGrupo(m);
  assert.equal(esperasDaLive(m), 1);
  assert.deepEqual(m.telas, []);
  const pedidos = m.servidor.codigosDeLink.length;
  await salaDoGrupo(m, { ao_vivo: live("VOLTOU1234") });
  assert.deepEqual(m.telas, ["palco"]);
  assert.deepEqual(m.modulos.grade.pecas().map((p) => [p.conta, p.sala]), [["c-dono", "VOLTOU1234"]]);
  assert.equal(esperasDaLive(m), 0);
  assert.equal(m.servidor.codigosDeLink.length, pedidos);
});

test("link da live: desistir, abrir outra live ou sair da conta acabam a espera; passados 10 minutos, avisa", async () => {
  const desiste = await parada("desistir");
  await salaDoGrupo(desiste, { ao_vivo: live("VOLTOU1234") });
  assert.deepEqual(desiste.telas, []);
  assert.equal(esperasDaLive(desiste), 0);

  const outra = await parada(null); // Esc fecha a caixa e a espera segue
  await salaDoGrupo(outra);
  assert.equal(esperasDaLive(outra), 1);
  assert.equal(outra.modulos.grade.assistir({ conta: "c-bia", apelido: "Bia", sala: "BIA1234567", proto: 1, jogo: "" }), "ok");
  assert.equal(esperasDaLive(outra), 0);
  await salaDoGrupo(outra, { ao_vivo: live("VOLTOU1234") });
  assert.deepEqual(outra.modulos.grade.pecas().map((p) => p.conta), ["c-bia"]);
  assert.deepEqual(outra.telas, []);

  const saiu = await parada("esperar");
  await salaDoGrupo(saiu);
  await saiu.modulos.salas.sair();
  assert.equal(esperasDaLive(saiu), 0);

  const venceu = await parada("esperar");
  await salaDoGrupo(venceu);
  const prazo = venceu.agendados.find((a) => a.vivo && a.ms === ESPERA_DA_LIVE_PARADA_MS)!;
  prazo.acao();
  assert.equal(venceu.avisos.at(-1), TEXTOS_DO_LINK.naoAchou);
  await salaDoGrupo(venceu, { ao_vivo: live("VOLTOU1234") });
  assert.deepEqual(venceu.telas, []);
});

test("link da live: com o Streemu em outra aba, o prazo só conta depois que esta tem a vez", async () => {
  abaNova({ [CHAVE_DO_LINK_DA_LIVE]: cliqueHa(0) });
  const m = montar();
  await m.modulos.salas.carregar(); // sem `ativar`: outra aba segura a trava
  const telas: TelaDoLink[] = [];
  await m.modulos.entrarPeloLink((t) => { telas.push(t); });
  await m.assentar();
  const prazos = () => m.agendados.filter((a) => a.vivo && a.ms === PRAZO_DA_SALA_NOVA_MS).length;
  assert.equal(prazos(), 0);
  assert.equal(m.avisos.at(-1), FRASE_OUTRA_ABA);
  m.modulos.salas.ativar(); // a outra fechou
  await m.assentar();
  assert.equal(prazos(), 1);
  const socket = m.sockets.filter((s) => s.url.endsWith("/web/sala/GRUPOLINK")).at(-1)!;
  socket.abrir();
  socket.membros(membro("c-eu", "Ana"), membro("c-dono", "Dono", { ao_vivo: live("SALA123456"), proto: 1 }));
  await m.assentar();
  assert.deepEqual(telas, ["palco"]);
  assert.equal(prazos(), 0);
});

test("link da live: o código guardado vale 30 minutos; velho, sem hora ou inválido é apagado", () => {
  for (const [guardado, vale] of [
    [cliqueHa(0), true], [cliqueHa(VALIDADE_DO_LINK_DA_LIVE_MS - 5_000), true], [cliqueHa(VALIDADE_DO_LINK_DA_LIVE_MS + 5_000), false],
    [cliqueHa(-3_600_000), false], [CODIGO_DO_LINK, false], [`${CODIGO_DO_LINK}:`, false], [`${CODIGO_DO_LINK}:agora`, false], ["curto:1", false],
  ] as const) {
    const aba = abaNova({ [CHAVE_DO_LINK_DA_LIVE]: guardado });
    assert.equal(linkDaLivePendente(), vale ? CODIGO_DO_LINK : "", guardado);
    assert.equal(aba.size, vale ? 1 : 0, guardado);
  }
});

test("recusa por vagas do navegador: no computador oferece baixar o app; a de 16 no total e o celular não", () => {
  // as frases são as do app: se ele mudar uma, o botão some sem ninguém ver
  const app = readFileSync("../app/Streemu/MainForm.Navegador.cs", "utf8");
  assert.ok(app.includes("já tem o máximo de {MaxEspectadoresWeb} pessoas assistindo pelo navegador."));
  const pc = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/126.0 Safari/537.36", celular = "Mozilla/5.0 (Linux; Android 14) Mobile Safari/537.36";
  const vagas = "Dono já tem o máximo de 5 pessoas assistindo pelo navegador. Tente quando alguém sair.";
  assert.equal(ofereceBaixarOApp(vagas, pc, 0), true);
  assert.equal(ofereceBaixarOApp(vagas, celular, 5), false);
  assert.equal(ofereceBaixarOApp(vagas, "Mozilla/5.0 (Macintosh) Safari/605", 5), false);
  assert.equal(ofereceBaixarOApp("Dono já tem o máximo de 16 pessoas assistindo. Tente quando alguém sair.", pc, 0), false);
});

test("link da live: o próprio link não abre nada", async () => {
  const meu = await comLink();
  meu.servidor.donoDoLink = "c-eu";
  await meu.usar();
  assert.equal(meu.avisos.at(-1), TEXTOS_DO_LINK.propria);
  assert.deepEqual(meu.telas, []);
});

test("link da live: recusa definitiva mostra a frase do relay e apaga o código", async () => {
  const casos: [[number, string, string], string, TelaDoLink[]][] = [
    [[409, "grupo_cheio", "Este grupo já tem 50 pessoas."], "Este grupo já tem 50 pessoas.", []],
    [[409, "muitos_grupos", "Você já está em 10 grupos."], "Você já está em 10 grupos.", ["grupos"]],
    [[404, "link_invalido", "texto do relay"], TEXTOS_DO_LINK.acabou, []],
    [[404, "nao_encontrado", "Não encontrado."], TEXTOS_DO_LINK.acabou, []],
  ];
  for (const [erro, frase, telas] of casos) {
    const m = await comLink();
    m.servidor.erroDoLink = erro;
    await m.usar();
    assert.deepEqual(m.perguntas.map((p) => p.texto), [frase]);
    assert.deepEqual(m.telas, telas);
    assert.equal(m.aba.size, 0, erro[1]);
  }
});

test("link da live: falha passageira oferece tentar de novo; desistir apaga o código", async () => {
  const m = await comLink();
  m.servidor.erroDoLink = [503, "servidor_indisponivel", "Indisponível."];
  m.cenario.responder = () => { m.servidor.erroDoLink = null; return { botao: "tentar" }; };
  await m.usar();
  assert.equal(m.servidor.codigosDeLink.length, 2);
  assert.equal(m.aba.size, 0);
  const desiste = await comLink();
  desiste.servidor.erroDoLink = [429, "muitas_tentativas", "Espere uns minutos."];
  desiste.cenario.responder = () => ({ botao: null }); // Esc
  await desiste.usar();
  assert.equal(desiste.servidor.codigosDeLink.length, 1);
  assert.equal(desiste.aba.size, 0);
});

test("link da live: sessão vencida ou conta não carregada guardam o código para depois do login", async () => {
  const vencida = await comLink();
  vencida.servidor.erroDoLink = [401, "conta_invalida", "Entre de novo."];
  await vencida.usar();
  assert.equal(linkDaLivePendente(), CODIGO_DO_LINK);
  assert.deepEqual(vencida.perguntas, []);
  abaNova({ [CHAVE_DO_LINK_DA_LIVE]: cliqueHa(0) });
  const semConta = montar({ logada: false });
  await semConta.modulos.salas.carregar();
  await semConta.modulos.entrarPeloLink(() => {});
  assert.deepEqual(semConta.servidor.codigosDeLink, []);
  assert.equal(linkDaLivePendente(), CODIGO_DO_LINK);
});

test("link da live: o código NUNCA é aceito pelo endereço da interface web", async () => {
  for (const [hash, search] of [
    ["#linklive=" + CODIGO_DO_LINK, ""], ["#link=" + CODIGO_DO_LINK, ""], ["#l=" + CODIGO_DO_LINK, ""], ["#live=" + CODIGO_DO_LINK, ""], ["#convite=" + CODIGO_DO_LINK, ""],
    ["#" + CHAVE_DO_LINK_DA_LIVE + "=" + CODIGO_DO_LINK, ""], ["", "?codigo=" + CODIGO_DO_LINK], ["", "?" + CHAVE_DO_LINK_DA_LIVE + "=" + CODIGO_DO_LINK],
  ] as const) {
    const aba = abaNova();
    Object.defineProperty(globalThis, "location", { configurable: true, value: { hash, search, pathname: "/app/assistir" } });
    Object.defineProperty(globalThis, "history", { configurable: true, value: { replaceState: () => {} } });
    guardarConviteDoEndereco();
    guardarLiveDoEndereco();
    assert.equal(aba.get(CHAVE_DO_LINK_DA_LIVE) ?? "", "", hash + search);
    assert.equal(linkDaLivePendente(), "");
    const m = montar();
    await m.ligar();
    await m.modulos.entrarPeloLink(() => {});
    assert.deepEqual(m.servidor.codigosDeLink, [], hash + search);
  }
  abaNova({ [CHAVE_DO_LINK_DA_LIVE]: "curto" });
  assert.equal(linkDaLivePendente(), "");
  assert.equal(livePendente(), "");
});

// ---------------------------------------------------------------- transmitir

test("transmitir: a live vai a todas as salas (e à do grupo em que entro depois), aparece na Início e sai quando a sessão acaba", async () => {
  const m = montar({ grupos: [grupoFalso("GRUPOAAA", "Turma"), grupoFalso("GRUPOBBB", "Outra", "membro")] });
  m.cenario.podeTransmitir = true;
  await m.ligar();
  const eu = membro("c-eu", "Ana");
  for (const s of m.sockets) { s.abrir(); s.membros(eu); }
  assert.equal(m.inicioAtual().podeTransmitir, true);
  assert.equal(m.inicioAtual().minha, null);
  await m.modulos.anfitriao.transmitir({ altura: 720, fps: 30 });
  const lives = (s: SocketFalso) => s.enviados.map((x) => JSON.parse(x) as { t: string; proto?: number; ao_vivo?: { sala: string; jogo: string; qualidade: string } | null }).filter((x) => x.t === "estado");
  for (const s of m.sockets) assert.deepEqual(lives(s).map((x) => [x.ao_vivo?.sala, x.ao_vivo?.jogo, x.ao_vivo?.qualidade]), [["MINHALIVE1", "uma aba", "720p 30 FPS"]]);
  const minha = m.inicioAtual().minha!;
  assert.deepEqual([minha.jogo, minha.qualidade, minha.assistindo, minha.linkDaLive, minha.semPrevia], ["Uma aba", "720p 30 FPS", 0, true, true]);

  m.servidor.grupos.push(grupoFalso("GRUPONOVO", "Novo"));
  await m.modulos.salas.recarregar();
  const nova = m.sockets.at(-1)!;
  nova.abrir();
  assert.equal((JSON.parse(nova.enviados[0]!) as { proto?: number }).proto, 1);
  assert.equal(lives(nova).at(-1)!.ao_vivo!.sala, "MINHALIVE1");

  m.servidor.logada = false;
  await m.modulos.salas.recarregar();
  assert.equal(m.modulos.anfitriao.estado.tipo, "parada");
  assert.equal(m.capturaParada(), true);
});

test("transmitir: \"Parar transmissão\" e \"Copiar link\" da Início", async () => {
  const m = montar();
  await m.ligar();
  for (const s of m.sockets) { s.abrir(); s.membros(membro("c-eu", "Ana")); }
  await m.modulos.anfitriao.transmitir({ altura: 1080, fps: 60 });
  await assert.rejects(m.inicio.acao("previa"), recusa("indisponivel", FRASE_SO_NO_APP));
  await m.inicio.acao("copiarLink");
  await m.assentar();
  assert.ok(m.servidor.pedidos.includes("POST /web/api/grupos/GRUPOBBB/link-live"));
  await m.inicio.acao("encerrar");
  assert.equal(m.modulos.anfitriao.estado.tipo, "parada");
  assert.equal(m.capturaParada(), true);
  assert.equal(m.inicioAtual().minha, null);
});

// ---------------------------------------------------------------- pulso de uso (spec 063, F2)

const usosEm = (s: SocketFalso) => s.enviados.filter((x) => x.startsWith('{"t":"uso"')).map((x) => JSON.parse(x) as { m: { min: number; r: string[]; com: string[] }[] });

/** Anda o relógio da página e roda o temporizador do uso a cada passo. */
function andarNoUso(m: ReturnType<typeof montar>, segundos: number): void {
  for (let s = 0; s < segundos; s += 5) {
    m.cenario.agora += 5_000;
    for (const item of m.agendados.filter((a) => a.vivo && a.ms === PASSO_DO_USO_MS)) { item.vivo = false; item.acao(); }
  }
}

test("uso: o bloco sai por UMA sala; caindo essa, o seguinte vai pela outra; ao sair da conta vai o que resta", async () => {
  const m = montar();
  m.cenario.podeTransmitir = true;
  await m.ligar();
  for (const s of m.sockets) { s.abrir(); s.membros(membro("c-eu", "Ana")); }
  const [primeira, segunda] = m.sockets as [SocketFalso, SocketFalso];
  await m.modulos.anfitriao.transmitir({ altura: 720, fps: 30 });
  andarNoUso(m, 330);
  assert.equal(usosEm(primeira).length, 1);
  assert.equal(usosEm(segunda).length, 0);
  assert.equal(usosEm(primeira)[0]!.m.length, 5);
  assert.deepEqual(usosEm(primeira)[0]!.m[0]!.r, ["transmite"]);

  primeira.cair();
  andarNoUso(m, 300);
  assert.equal(usosEm(primeira).length, 1);
  assert.equal(usosEm(segunda).length, 1);

  andarNoUso(m, 60);
  m.modulos.uso.encerrar();
  assert.equal(usosEm(segunda).length, 2);
});

test("uso: perder a vez das salas (4000) com a live no ar não manda mais nada; só a conta aberta também não", async () => {
  const semAVez = montar();
  semAVez.cenario.podeTransmitir = true;
  await semAVez.ligar();
  for (const s of semAVez.sockets) { s.abrir(); s.membros(membro("c-eu", "Ana")); }
  await semAVez.modulos.anfitriao.transmitir({ altura: 720, fps: 30 });
  // conta as tentativas, e não só o que chega ao socket: o socket fechado recusaria de qualquer jeito
  let tentativas = 0;
  Object.assign(semAVez.modulos.salas, { enviarUso: () => { tentativas++; return false; } });
  andarNoUso(semAVez, 120);
  for (const s of semAVez.sockets) s.cair(4000); // outra aba ficou com a vez
  assert.equal(semAVez.modulos.anfitriao.estado.tipo, "noAr");
  andarNoUso(semAVez, 400);
  semAVez.modulos.uso.encerrar();
  assert.equal(tentativas, 0);

  const parada = montar();
  await parada.ligar();
  for (const s of parada.sockets) { s.abrir(); s.membros(membro("c-eu", "Ana")); }
  andarNoUso(parada, 400);
  parada.modulos.uso.encerrar();
  assert.deepEqual(parada.sockets.flatMap(usosEm), []);
});

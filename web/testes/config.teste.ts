// Testes da tela de Configurações (F6) sem navegador: o modelo (categorias, opções, o que cada controle mostra), os métodos de config do motor da ponte (envelope e eventos) e do motor falso.
// A tela com DOM de verdade é conferida pelo --ponte-check do app (página real) e pelas fotos; aqui só o que roda em Node. Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import { CATEGORIAS, EDITAVEIS, FRASE_SO_LEITURA, TEXTO_REINICIANDO, categoriaPorId, ehEditavel, interruptorLigado, motivoDoBloqueio, opcaoEditavel, opcoesDaCategoria, rotuloDoCanal, soAbreNoApp, temSoLeitura, valorParaEnviar } from "../src/config-modelo";
import { CONVITE } from "../src/convite-interface-prova";
import type { OpcaoDeConfig } from "../src/config-modelo";
import type { RespostaConfig } from "../src/contrato";
import { armazemEmMemoria } from "../src/armazem-web";
import { criarMotorFalso, CONFIG_PADRAO } from "../src/motor-falso";
import { criarMotorWeb } from "../src/motor-web";
import { criarMotorPonte, iniciarMotorPonte } from "../src/motor-ponte";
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

const RESPOSTA: RespostaConfig = {
  valores: { dicasDeUso: true, animacoesLeves: false, avisosDesligados: false, liveBadgeHidden: true, canalAtualizacao: "stable", decodificarNaPlaca: true },
  bloqueadas: {},
};

function interruptor(id: string): OpcaoDeConfig & { readonly controle: { readonly tipo: "interruptor" } } {
  for (const c of CATEGORIAS) for (const o of c.opcoes) if (o.id === id && o.controle.tipo === "interruptor") return o as never;
  throw new Error(`sem a opção ${id}`);
}

// ---------------------------------------------------------------- o modelo

test("as categorias são as sete da 047, na ordem, sem Conexão, e cada id de opção é único", () => {
  assert.deepEqual(CATEGORIAS.map((c) => c.rotulo), ["Perfil", "Aparência", "Live", "Assistir", "Avisos", "Sistema", "Diagnóstico"]);
  assert.ok(!CATEGORIAS.some((c) => c.rotulo === "Conexão"), "a categoria Conexão deixa de existir");
  const ids = CATEGORIAS.flatMap((c) => c.opcoes.map((o) => o.id));
  assert.equal(new Set(ids).size, ids.length, "ids de opção repetidos");
  assert.equal(categoriaPorId("sistema")?.rotulo, "Sistema");
  assert.equal(categoriaPorId("conexao"), undefined);
});

test("Firewall e Novidades moram em Sistema; só o Perfil tem a frase e o botão para o app (o Diagnóstico chegou na F9, com tela própria)", () => {
  const sistema = categoriaPorId("sistema")!;
  assert.ok(sistema.opcoes.some((o) => o.id === "firewall"), "Firewall em Sistema");
  assert.ok(sistema.opcoes.some((o) => o.id === "novidades" && o.controle.tipo === "botao" && "tela" in o.controle.acao && o.controle.acao.tela === "novidades"), "o botão das Novidades leva à tela Novidades");
  const perfil = categoriaPorId("perfil")!;
  assert.equal(perfil.opcoes.length, 0);
  assert.ok(perfil.aindaNaoChegou && perfil.aindaNaoChegou.length > 20, "perfil sem a frase de que ainda não chegou");
  const diag = categoriaPorId("diagnostico")!;
  assert.equal(diag.opcoes.length, 0, "o Diagnóstico não usa a lista de opções");
  assert.equal(diag.aindaNaoChegou, undefined);
  assert.equal(diag.telaPropria, "diagnostico");
});

test("só as três opções da F6b e o interruptor da série da live (F9) são editáveis; o resto é só leitura", () => {
  assert.deepEqual([...EDITAVEIS].sort(), ["animacoesLeves", "avisosDesligados", "dicasDeUso", "interfaceNova", "soQuandoMarcarSerie"]);
  const editaveis = CATEGORIAS.flatMap((c) => c.opcoes).filter(opcaoEditavel).map((o) => (o.controle.tipo === "interruptor" ? o.controle.chave : ""));
  assert.deepEqual(editaveis.sort(), ["animacoesLeves", "avisosDesligados", "dicasDeUso", "interfaceNova"]);
  assert.equal(ehEditavel("soQuandoMarcarSerie"), true);
  assert.equal(ehEditavel("liveBadgeHidden"), false);
  assert.equal(ehEditavel("canalAtualizacao"), false);
});

test("a chave invertida mostra o contrário e manda o contrário (avisosDesligados)", () => {
  const avisos = interruptor("avisos-amigos");
  assert.equal(interruptorLigado(avisos, { valores: { avisosDesligados: false }, bloqueadas: {} }), true, "avisos não desligados = interruptor ligado");
  assert.equal(interruptorLigado(avisos, { valores: { avisosDesligados: true }, bloqueadas: {} }), false);
  assert.equal(valorParaEnviar(avisos, false), true, "desligar o interruptor manda avisosDesligados = true");
  assert.equal(valorParaEnviar(avisos, true), false);
  const dicas = interruptor("dicas");
  assert.equal(interruptorLigado(dicas, RESPOSTA), true);
  assert.equal(valorParaEnviar(dicas, false), false, "a chave direta manda o que se vê");
  assert.equal(interruptorLigado(interruptor("sinal"), RESPOSTA), false, "liveBadgeHidden = true é sinal desligado");
});

test("a opção bloqueada some da categoria (Animações leves sem a liberação das insígnias)", () => {
  const aparencia = categoriaPorId("aparencia")!;
  assert.deepEqual(opcoesDaCategoria(aparencia, RESPOSTA).map((o) => o.id), ["dicas", "animacoes"]);
  const bloqueada: RespostaConfig = { valores: RESPOSTA.valores, bloqueadas: { animacoesLeves: "Disponível só para quem recebeu a liberação das insígnias." } };
  assert.deepEqual(opcoesDaCategoria(aparencia, bloqueada).map((o) => o.id), ["dicas"]);
});

test("Interface nova (beta) em Sistema: some sem o valor do app, aparece com convite e fica à vista, desabilitada, na live (spec 053)", () => {
  const sistema = categoriaPorId("sistema")!;
  const ids = (r: RespostaConfig): string[] => opcoesDaCategoria(sistema, r).map((o) => o.id);
  assert.ok(!ids(RESPOSTA).includes("interface-nova"), "sem convite ou sem WebView2 o app não manda o valor: a opção some");
  const convidada: RespostaConfig = { valores: { ...RESPOSTA.valores, interfaceNova: false }, bloqueadas: {} };
  assert.ok(ids(convidada).includes("interface-nova"));
  const opcao = interruptor("interface-nova");
  assert.equal(interruptorLigado(opcao, convidada), false);
  assert.equal(motivoDoBloqueio(opcao, convidada), undefined);
  assert.equal(opcao.rotulo, "Interface nova (beta)");
  assert.equal(opcao.dica, "Reinicia o app.");
  assert.equal(opcao.reinicia, true);
  const naLive: RespostaConfig = { valores: { ...RESPOSTA.valores, interfaceNova: true }, bloqueadas: { interfaceNova: "Disponível quando a live acabar." } };
  assert.ok(ids(naLive).includes("interface-nova"), "bloqueada não some");
  assert.equal(motivoDoBloqueio(opcao, naLive), "Disponível quando a live acabar.");
  assert.equal(motivoDoBloqueio(interruptor("dicas"), naLive), undefined, "as outras opções seguem a regra de sempre");
  assert.equal(TEXTO_REINICIANDO, "O app vai reiniciar...");
  assert.deepEqual(CONVITE, { titulo: "Interface nova", texto: "Visual novo, fichário de insígnias e nível. Dá para voltar quando quiser.", aceitar: "Quero testar", recusar: "Agora não", reiniciando: TEXTO_REINICIANDO },
    "a maquete do convite usa os textos da spec (os mesmos de ConviteInterfaceNova.cs)");
});

test("a frase de só leitura aparece nas categorias que têm opção só leitura e não em Aparência nem Avisos", () => {
  const por = (id: string): boolean => temSoLeitura(categoriaPorId(id)!, RESPOSTA);
  assert.deepEqual({ aparencia: por("aparencia"), live: por("live"), assistir: por("assistir"), avisos: por("avisos"), sistema: por("sistema") },
    { aparencia: false, live: true, assistir: true, avisos: false, sistema: true });
  assert.equal(FRASE_SO_LEITURA, "Mude pela tela do app por enquanto.");
});

test("o canal de atualização aparece como a tela do app o escreve", () => {
  assert.equal(rotuloDoCanal("stable"), "Stable");
  assert.equal(rotuloDoCanal("nightly"), "Nightly");
  assert.equal(rotuloDoCanal(undefined), "Nightly");
});

test("as opções não levam nota: o que precisa de explicação é dica e só aparece como tooltip", () => {
  for (const o of CATEGORIAS.flatMap((c) => c.opcoes)) {
    assert.ok(o.rotulo.length > 0 && o.rotulo.length <= 40, `rótulo de ${o.id} tem que ser curto (uma linha no cartão): "${o.rotulo}"`);
    assert.ok(!("nota" in o), `${o.id} não pode ter nota`);
  }
});

// ---------------------------------------------------------------- o motor da ponte

test("configObter pede config.obter com {} e devolve o que o app respondeu", async () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  const motor = criarMotorPonte(ponte);
  const promessa = motor.configObter();
  assert.equal(t.enviadas[0]!["tipo"], "config.obter");
  assert.deepEqual(t.enviadas[0]!["dados"], {});
  t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: true, dados: RESPOSTA });
  assert.deepEqual(await promessa, RESPOSTA);
  ponte.encerrar();
});

test("configObter traz o irPara que o app pediu (o sinal do diagnóstico abre direto no Diagnóstico)", async () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  const motor = criarMotorPonte(ponte);
  const promessa = motor.configObter();
  t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: true, dados: { ...RESPOSTA, irPara: "diagnostico" } });
  assert.equal((await promessa).irPara, "diagnostico");
  ponte.encerrar();
});

test("configDefinir manda chave e valor e devolve o valor que o app guardou", async () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  const motor = criarMotorPonte(ponte);
  const promessa = motor.configDefinir("avisosDesligados", true);
  assert.equal(t.enviadas[0]!["tipo"], "config.definir");
  assert.deepEqual(t.enviadas[0]!["dados"], { chave: "avisosDesligados", valor: true });
  t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: true, dados: { valor: true } });
  assert.equal(await promessa, true);
  ponte.encerrar();
});

test("configDefinir rejeita com ErroDaPonte quando o app recusa a chave ou o valor", async () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  const motor = criarMotorPonte(ponte);
  const a = motor.configDefinir("dicasDeUso", true);
  t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: false, erro: { codigo: "valor_invalido", frase: "O valor dessa opção tem que ser ligado ou desligado." } });
  await assert.rejects(a, (e) => e instanceof ErroDaPonte && e.codigo === "valor_invalido");
  ponte.encerrar();
});

test("config.mudou, tela.aberta e as ações de abrir chegam e saem no envelope certo", async () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  const motor = criarMotorPonte(ponte);
  const mudancas: RespostaConfig[] = [];
  const telas: string[] = [];
  const pararConfig = motor.aoMudarConfig((r) => mudancas.push(r));
  const pararTela = motor.aoAbrirTela((tela) => telas.push(tela));
  t.chegou({ v: 1, tipo: "config.mudou", dados: RESPOSTA });
  t.chegou({ v: 1, tipo: "tela.aberta", dados: { tela: "configuracoes" } });
  t.chegou({ v: 1, tipo: "tela.aberta", dados: { tela: 7 } }); // fora do formato: ignorado
  assert.deepEqual(mudancas, [RESPOSTA]);
  assert.deepEqual(telas, ["configuracoes"]);
  pararConfig(); pararTela();
  t.chegou({ v: 1, tipo: "config.mudou", dados: RESPOSTA });
  assert.equal(mudancas.length, 1, "depois de cancelar não chega mais");

  const aberta = motor.configAbrirNoApp("firewall");
  assert.equal(t.enviadas[0]!["tipo"], "config.abrirNoApp");
  assert.deepEqual(t.enviadas[0]!["dados"], { categoria: "firewall" });
  t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: true, dados: {} });
  await aberta;
  const tela = motor.abrirTela("novidades");
  assert.equal(t.enviadas[1]!["tipo"], "tela.abrir");
  assert.deepEqual(t.enviadas[1]!["dados"], { tela: "novidades" });
  t.chegou({ v: 1, re: t.enviadas[1]!["id"], ok: true, dados: {} });
  await tela;
  // a troca de aba (e a abertura) vai como config.categoria { pagina, ms }
  const categoria = motor.configCategoria("avisos", 12);
  assert.equal(t.enviadas[2]!["tipo"], "config.categoria");
  assert.deepEqual(t.enviadas[2]!["dados"], { pagina: "avisos", ms: 12 });
  t.chegou({ v: 1, re: t.enviadas[2]!["id"], ok: true, dados: {} });
  await categoria;
  const recusada = motor.configCategoria("live", 5);
  t.chegou({ v: 1, re: t.enviadas[3]!["id"], ok: false, erro: { codigo: "requisicao_invalida", frase: "Reabra o Streemu." } });
  await assert.rejects(recusada, (e) => e instanceof ErroDaPonte && e.codigo === "requisicao_invalida");
  // a abertura (e a volta às Configurações) manda só a página, sem ms
  const semMs = motor.configCategoria("perfil");
  assert.deepEqual(t.enviadas[4]!["dados"], { pagina: "perfil" });
  t.chegou({ v: 1, re: t.enviadas[4]!["id"], ok: true, dados: {} });
  await semMs;
  assert.equal(motor.podeAbrirNoApp(), true);
  ponte.encerrar();
});

test("um ouvinte de tela.aberta que registra outro no mesmo evento não faz o novo rodar agora (a engrenagem não duplica config.obter nem config.categoria)", async () => {
  const t = transporteFalso();
  const ponte = criarPonte(t);
  const motor = criarMotorPonte(ponte);
  // como principal.ts: o ouvinte da casca "monta" as Configurações, que registra o seu ouvinte de tela.aberta e pede config.obter
  let montagens = 0;
  let obter = 0;
  let categoria = 0;
  motor.aoAbrirTela((tela) => {
    if (tela !== "configuracoes") return;
    montagens++;
    motor.aoAbrirTela((t2) => { if (t2 === "configuracoes") { obter++; categoria++; } }); // o ouvinte da tela volta a ler e a avisar a aba quando a pessoa volta
    void motor.configObter().catch(() => {});
  });
  t.chegou({ v: 1, tipo: "tela.aberta", dados: { tela: "configuracoes" } });
  assert.equal(montagens, 1);
  assert.equal(obter, 0, "o ouvinte novo só vale para o próximo evento");
  assert.equal(categoria, 0);
  assert.equal(t.enviadas.filter((m) => m["tipo"] === "config.obter").length, 1, "um só config.obter");
  t.chegou({ v: 1, tipo: "tela.aberta", dados: { tela: "configuracoes" } });
  assert.equal(obter, 1, "no evento seguinte (volta às Configurações) o ouvinte novo roda");
  ponte.encerrar();
});

test("iniciarMotorPonte devolve a tela que o app disse estar à vista (ou nulo)", async () => {
  for (const [dados, esperada] of [[{ tela: "configuracoes" }, "configuracoes"], [{}, null], [{ tela: 3 }, null]] as const) {
    const t = transporteFalso();
    const ponte = criarPonte(t);
    const promessa = iniciarMotorPonte(ponte, "teste");
    t.chegou({ v: 1, re: t.enviadas[0]!["id"], ok: true, dados: { versaoApp: "0.6.0", versaoContrato: 1, capacidades: {}, bloqueadas: {}, tema: "escuro", ...dados } });
    assert.equal((await promessa).tela, esperada);
    ponte.encerrar();
  }
});

// ---------------------------------------------------------------- o motor falso (fotos e navegador)

test("o motor falso guarda a opção, avisa quem escuta e devolve o valor", async () => {
  const motor = criarMotorFalso(null);
  assert.deepEqual(await motor.configObter(), CONFIG_PADRAO);
  const vistas: RespostaConfig[] = [];
  motor.aoMudarConfig((r) => vistas.push(r));
  assert.equal(await motor.configDefinir("dicasDeUso", false), false);
  assert.equal(vistas.length, 1);
  assert.equal((await motor.configObter()).valores.dicasDeUso, false);
  assert.equal(CONFIG_PADRAO.valores.dicasDeUso, true, "o padrão não pode ser mexido por uma instância");
});

test("o motor falso leva ao 'Ver novidades' como o app: abrirTela avisa quem escuta aoAbrirTela", async () => {
  const motor = criarMotorFalso(null);
  const telas: string[] = [];
  motor.aoAbrirTela((t) => telas.push(t));
  await motor.abrirTela("novidades");
  assert.deepEqual(telas, ["novidades"]);
  await motor.configCategoria("sistema", 3); // no navegador de prova não há app: aceita sem efeito
});

test("a opção Atualização de Sistema some com o motor web e aparece com o da ponte e o falso", () => {
  const opcao = categoriaPorId("sistema")!.opcoes.find((o) => o.id === "atualizacao")!;
  const web = criarMotorWeb({ armazem: armazemEmMemoria(), versoes: [] });
  assert.equal(soAbreNoApp(opcao, web), true);
  const ponte = criarPonte(transporteFalso());
  assert.equal(soAbreNoApp(opcao, criarMotorPonte(ponte)), false);
  assert.equal(soAbreNoApp(opcao, criarMotorFalso(null)), false);
  ponte.encerrar();
});

// O cartão "outras versões" (spec 063, 4): títulos por aparelho, quando segurar, a regra (abertura, "mostrou", resposta pendente, troca de conta), o módulo do navegador e o cartão na tela.
import assert from "node:assert/strict";
import test from "node:test";
import { armazemEmMemoria } from "../src/armazem-web";
import { consumirPedidoDeOutrosAparelhos, PEDIDO_VALE_MS, pedirOutrosAparelhos } from "../src/destino-outros-aparelhos";
import { criarOutrasVersoesWeb, PRAZO_DA_CONSULTA_MS, ROTA_DAS_OUTRAS_VERSOES } from "../src/modulos-web/outras-versoes";
import { lugarDoCartao, seguraOCartao, tituloDoCartao, versoesDoCartao, type EstadoDasOutrasVersoes, type LugarDoCartao } from "../src/outras-versoes-modelo";
import { criarRegraDasOutrasVersoes, diaDeBrasilia, FUNDO_QUE_REABRE_MS } from "../src/outras-versoes-regra";
import type { EstadoDoInicio } from "../src/telas/inicio-modelo";
import { criarCartaoDasOutrasVersoes } from "../src/telas/inicio-outras";

const APARELHOS = {
  windows: { userAgent: "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/140.0 Safari/537.36" },
  celular: { userAgent: "Mozilla/5.0 (Linux; Android 10; K) Chrome/140.0 Mobile Safari/537.36", maxTouchPoints: 5 },
  iphone: { userAgent: "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) Mobile/15E148 Safari/604.1", maxTouchPoints: 5 },
  ipad: { userAgent: "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) Safari/605.1.15", maxTouchPoints: 5 },
} as const;

const titulo = (lugar: LugarDoCartao, faltam: string[]): string | null => {
  const v = versoesDoCartao(lugar, faltam);
  return v.length === 0 ? null : tituloDoCartao(lugar, v);
};

test("o título fala só do que falta e do que serve no aparelho", () => {
  assert.equal(lugarDoCartao(true, APARELHOS.windows), "app");
  assert.equal(lugarDoCartao(false, APARELHOS.windows), "computador");
  assert.equal(lugarDoCartao(false, APARELHOS.celular), "android");
  assert.equal(lugarDoCartao(false, APARELHOS.iphone), "iphone");
  assert.equal(lugarDoCartao(false, APARELHOS.ipad), "iphone");
  assert.equal(titulo("app", ["android", "web"]), "O Streemu também está no celular e no navegador");
  assert.equal(titulo("app", ["android"]), "O Streemu também está no celular");
  assert.equal(titulo("app", ["web"]), "O Streemu também está no navegador");
  assert.equal(titulo("computador", ["windows", "android"]), "O Streemu também tem app para Windows e Android");
  assert.equal(titulo("computador", ["windows"]), "O Streemu também tem app para Windows");
  assert.equal(titulo("android", ["windows", "android"]), "O Streemu também tem app para Android e Windows");
  assert.equal(titulo("iphone", ["windows", "android"]), "O Streemu também tem app para Windows");
  assert.equal(titulo("iphone", ["android"]), null, "no iPhone, só com o Android faltando, não há cartão");
  assert.equal(titulo("app", ["windows"]), null);
});

const inicio = (extra: Partial<EstadoDoInicio> = {}): EstadoDoInicio => ({
  sala: { situacao: "ligada", frase: "" }, aviso: null, lives: [], minha: null, convites: [], assistirTodos: false, palcoCheio: false, leve: false, ...extra,
});
const live = (extra: object) => ({ id: "c-1", vendo: false, abrindo: false, ...extra }) as unknown as EstadoDoInicio["lives"][number];

test("transmitindo, assistindo ou com convite na tela, o cartão espera", () => {
  assert.equal(seguraOCartao(inicio()), false);
  assert.equal(seguraOCartao(inicio({ lives: [live({})] })), false, "uma live no ar que não estou vendo não segura");
  assert.equal(seguraOCartao(inicio({ lives: [live({ vendo: true })] })), true);
  assert.equal(seguraOCartao(inicio({ lives: [live({ abrindo: true })] })), true);
  assert.equal(seguraOCartao(inicio({ minha: {} as EstadoDoInicio["minha"] })), true);
  assert.equal(seguraOCartao(inicio({ convites: [{ id: "c-2", nome: "Léo", conectando: false }] })), true);
});

test("com a sala fora do ar ou um aviso de atenção o cartão espera; sem grupo, não", () => {
  assert.equal(seguraOCartao(inicio({ sala: { situacao: "fora", frase: "Reconectando à sala do grupo..." } })), true, "reconectando: a pessoa pode estar assistindo");
  assert.equal(seguraOCartao(inicio({ sala: { situacao: "semGrupo", frase: "Você ainda não está em nenhum grupo." } })), false);
  assert.equal(seguraOCartao(inicio({ aviso: { texto: "Você foi removido do grupo Casa.", atencao: true } })), true);
  assert.equal(seguraOCartao(inicio({ aviso: { texto: "Na sala.", atencao: false } })), false);
});

test("o pedido de \"Ver como\" vence se a troca de tela for descartada", () => {
  pedirOutrosAparelhos(1000);
  assert.equal(consumirPedidoDeOutrosAparelhos(1000 + PEDIDO_VALE_MS), true);
  pedirOutrosAparelhos(1000);
  assert.equal(consumirPedidoDeOutrosAparelhos(1001 + PEDIDO_VALE_MS), false);
  assert.equal(consumirPedidoDeOutrosAparelhos(1000), false, "vencido, é esquecido");
});

// ---------------------------------------------------------------- a regra

const T0 = Date.UTC(2027, 0, 10, 15, 0); // 12:00 de 2027-01-10 em Brasília
const A = "c-aaaaaaaaaaaa", B = "c-bbbbbbbbbbbb";
const assentar = (): Promise<void> => new Promise((ok) => { setTimeout(ok, 0); });

function cenaDaRegra() {
  const cena = {
    agora: T0, guarda: armazemEmMemoria(), consultas: [] as string[], enviados: [] as string[], mudancas: 0,
    faltam: ["android", "web"] as readonly string[] | null, semRede: false,
  };
  const nova = () => criarRegraDasOutrasVersoes({
    guarda: cena.guarda, agora: () => cena.agora, mudou: () => { cena.mudancas += 1; },
    consultar: async (c) => { cena.consultas.push(c); if (cena.semRede) throw new Error("sem rede"); return cena.faltam; },
    responder: async (c, acao) => { cena.enviados.push(`${c}:${acao}`); if (cena.semRede) throw new Error("sem rede"); return true; },
  });
  return { cena, nova };
}

test("consulta uma vez por abertura e por conta; mostrou uma vez por dia", async () => {
  const { cena, nova } = cenaDaRegra();
  const r = nova();
  assert.deepEqual(r.faltam(A), []);
  await r.conferir(A); await r.conferir(A);
  assert.deepEqual(cena.consultas, [A]);
  assert.deepEqual(r.faltam(A), ["android", "web"]);
  await r.mostrou(A); await r.mostrou(A);
  assert.deepEqual(cena.enviados, [`${A}:mostrou`]);
  const outraAbertura = nova();
  await outraAbertura.conferir(A); await outraAbertura.mostrou(A);
  assert.equal(cena.enviados.length, 1, "no mesmo dia, nem reabrindo");
});

test("virar o dia de Brasília ou voltar depois de 30 min é abertura nova", async () => {
  const { cena, nova } = cenaDaRegra();
  const r = nova();
  await r.conferir(A); await r.mostrou(A);
  assert.equal(r.tique(), false);
  r.saiuDaFrente(); cena.agora += FUNDO_QUE_REABRE_MS - 1;
  assert.equal(r.voltouParaFrente(), false, "voltou logo: a mesma abertura");
  r.saiuDaFrente(); cena.agora += FUNDO_QUE_REABRE_MS;
  assert.equal(r.voltouParaFrente(), true);
  assert.deepEqual(r.faltam(A), [], "some até consultar de novo");
  await r.conferir(A);
  assert.equal(cena.consultas.length, 2);
  cena.agora = Date.UTC(2027, 0, 11, 2, 59); // 23:59 do mesmo dia em Brasília
  assert.equal(r.tique(), false);
  cena.agora = Date.UTC(2027, 0, 11, 3, 0);
  assert.equal(diaDeBrasilia(cena.agora), "2027-01-11");
  assert.deepEqual(r.faltam(A), [], "a resposta de ontem não vale");
  assert.equal(r.tique(), true);
  await r.conferir(A); await r.mostrou(A);
  assert.deepEqual(cena.enviados, [`${A}:mostrou`, `${A}:mostrou`]);
});

test("a resposta some na hora, fica pendente por conta e não mostra de novo enquanto não chegar", async () => {
  const { cena, nova } = cenaDaRegra();
  const r = nova();
  await r.conferir(A);
  cena.semRede = true;
  await r.responder(A, "fechou");
  assert.deepEqual(r.faltam(A), []);
  assert.deepEqual(cena.enviados, [`${A}:fechou`]);
  const segunda = nova();
  await segunda.conferir(A);
  assert.deepEqual(cena.enviados, [`${A}:fechou`, `${A}:fechou`], "reenvia na abertura seguinte");
  assert.equal(cena.consultas.length, 1, "com resposta pendente nem consulta");
  assert.deepEqual(segunda.faltam(A), []);
  cena.semRede = false;
  const terceira = nova();
  await terceira.conferir(A);
  assert.equal(cena.enviados.length, 3);
  assert.deepEqual(terceira.faltam(A), [], "nesta abertura continua sem aparecer");
  const quarta = nova();
  await quarta.conferir(A);
  assert.equal(cena.enviados.length, 3, "confirmada, não vai de novo");
  assert.equal(cena.consultas.length, 2);
});

test("trocar de conta não leva nada da anterior", async () => {
  const { cena, nova } = cenaDaRegra();
  const r = nova();
  await r.conferir(A);
  cena.semRede = true;
  await r.responder(A, "ver");
  cena.semRede = false;
  await r.conferir(B);
  assert.deepEqual(r.faltam(B), ["android", "web"], "a resposta de A não esconde o cartão de B");
  assert.deepEqual(r.faltam(A), []);
  await r.responder(A, "fechou");
  assert.deepEqual(cena.enviados, [`${A}:ver`], "um clique num cartão velho, da conta que saiu, não vale");
  assert.deepEqual(r.faltam(B), ["android", "web"]);
  await r.conferir(null);
  assert.deepEqual(r.faltam(B), []);
});

test("sem resposta é silêncio, e resposta velha é descartada", async () => {
  const { cena, nova } = cenaDaRegra();
  cena.semRede = true;
  const r = nova();
  await r.conferir(A);
  assert.deepEqual(r.faltam(A), []);
  cena.semRede = false;
  await r.conferir(A);
  assert.equal(cena.consultas.length, 1, "uma vez por abertura, mesmo que falhe");
  cena.faltam = null; // 404, mostrar falso ou resposta estranha
  const sem = nova();
  await sem.conferir(B);
  assert.deepEqual(sem.faltam(B), []);
  await sem.mostrou(B);
  assert.equal(cena.enviados.length, 0);
});

// ---------------------------------------------------------------- o módulo do navegador

function cenaDoModulo(resposta: (url: string, inicio: RequestInit) => Promise<Response>) {
  const pedidos: string[] = [];
  const emitidos: object[] = [];
  const agendados: { acao: () => void; ms: number; solto: boolean }[] = [];
  let conta = A;
  let sessao: string | null = null; // a conta do cookie; nula = a mesma que a página conhece
  let agora = T0;
  const salas = {
    async carregar() { return salas.situacao; },
    get situacao() { return { tipo: "logada" as const, conta, nome: "Ana", grupos: [] }; },
    aoMudar: () => () => {},
  };
  const modulo = criarOutrasVersoesWeb({
    buscar: (url, inicio) => { pedidos.push(`${inicio.method} ${url}${inicio.body ? ` ${String(inicio.body)}` : ""}`); return url === "/web/estado" ? json({ logada: true, conta: sessao ?? conta }) : resposta(url, inicio); },
    armazem: armazemEmMemoria(), salas, canal: { emitir: (_n, e) => { emitidos.push(e); } }, agora: () => agora,
    agendar: (acao, ms) => { const t = { acao, ms, solto: false }; agendados.push(t); return () => { t.solto = true; }; },
  });
  return { modulo, pedidos, emitidos, agendados, trocar: (c: string) => { conta = c; }, cookie: (c: string) => { sessao = c; }, passar: (ms: number) => { agora += ms; } };
}
const json = (corpo: unknown, status = 200): Promise<Response> => Promise.resolve(new Response(JSON.stringify(corpo), { status }));

test("o módulo do navegador fala com /web/api e não mostra a própria versão", async () => {
  const c = cenaDoModulo((_u, i) => (i.method === "GET" ? json({ mostrar: true, faltam: ["windows", "android", "web", "x", 5] }) : json({ ok: true })));
  assert.deepEqual(await c.modulo.obter(), { faltam: [] }, "a Início não espera o servidor");
  await assentar();
  assert.deepEqual(c.emitidos, [{ faltam: ["windows", "android"] }]);
  assert.deepEqual(await c.modulo.obter(), { faltam: ["windows", "android"] });
  c.modulo.acoes["mostrou"]!({}); await assentar();
  c.modulo.acoes["ver"]!({}); await assentar();
  assert.deepEqual(c.emitidos.at(-1), { faltam: [] });
  assert.deepEqual(c.pedidos, [
    `GET ${ROTA_DAS_OUTRAS_VERSOES}`, "GET /web/estado", `POST ${ROTA_DAS_OUTRAS_VERSOES} {"acao":"mostrou"}`, "GET /web/estado", `POST ${ROTA_DAS_OUTRAS_VERSOES} {"acao":"ver"}`,
  ]);
});

test("se outra aba trocou de conta, a resposta não vai com a sessão dela", async () => {
  const c = cenaDoModulo((_u, i) => (i.method === "GET" ? json({ mostrar: true, faltam: ["android"] }) : json({ ok: true })));
  await c.modulo.obter(); await assentar();
  c.cookie(B);
  c.modulo.acoes["mostrou"]!({}); c.modulo.acoes["fechou"]!({});
  await assentar();
  assert.deepEqual(c.pedidos.filter((p) => p.startsWith("POST")), []);
  assert.deepEqual(await c.modulo.obter(), { faltam: [] }, "some na tela mesmo assim; fica pendente para a conta do cartão");
});

test("o navegador só consulta com o Início à vista e a aba visível", async () => {
  const c = cenaDoModulo(() => json({ mostrar: true, faltam: ["android"] }));
  c.modulo.visibilidade(false);
  await c.modulo.obter(); await assentar();
  assert.equal(c.pedidos.length, 0, "aba em segundo plano");
  c.modulo.naInicio(false);
  c.modulo.visibilidade(true); await assentar();
  assert.equal(c.pedidos.length, 0, "noutra tela");
  c.modulo.naInicio(true); await assentar();
  assert.equal(c.pedidos.length, 1);
  assert.deepEqual(c.emitidos, [{ faltam: ["android"] }]);
});

test("404, mostrar falso e demora são silêncio", async () => {
  for (const resposta of [() => json({ erro: "nao_encontrado" }, 404), () => json({ mostrar: false, faltam: ["android"] }), () => json({}), () => Promise.reject(new Error("rede"))]) {
    const c = cenaDoModulo(resposta);
    await c.modulo.obter(); await assentar();
    assert.deepEqual(await c.modulo.obter(), { faltam: [] });
    assert.equal(c.emitidos.length, 0);
    assert.equal(c.pedidos.length, 1);
  }
  let soltar: (r: Response) => void = () => {};
  const c = cenaDoModulo(() => new Promise<Response>((ok) => { soltar = ok; }));
  await c.modulo.obter(); await assentar();
  c.agendados.find((t) => t.ms === PRAZO_DA_CONSULTA_MS)!.acao();
  await assentar();
  soltar(new Response(JSON.stringify({ mostrar: true, faltam: ["android"] })));
  await assentar();
  assert.deepEqual(await c.modulo.obter(), { faltam: [] }, "a resposta que passou do prazo não conta");
});

test("voltar depois de 30 min em segundo plano consulta de novo", async () => {
  const c = cenaDoModulo(() => json({ mostrar: true, faltam: ["android"] }));
  await c.modulo.obter(); await assentar();
  c.modulo.visibilidade(false); c.passar(FUNDO_QUE_REABRE_MS); c.modulo.visibilidade(true);
  await assentar();
  assert.equal(c.pedidos.length, 2);
});

// ---------------------------------------------------------------- o cartão com DOM (de mentira)

class No {
  className = ""; textContent = ""; hidden = false;
  readonly atributos: Record<string, string> = {};
  readonly filhos: No[] = [];
  readonly classList = { add: (): void => {} };
  private readonly ouvintes: Record<string, () => void> = {};
  constructor(readonly tag: string) {}
  setAttribute(chave: string, valor: string): void { this.atributos[chave] = valor; }
  append(...filhos: No[]): void { this.filhos.push(...filhos); }
  addEventListener(tipo: string, f: () => void): void { this.ouvintes[tipo] = f; }
  replaceChildren(...filhos: No[]): void { this.filhos.length = 0; this.filhos.push(...filhos); }
  contains(): boolean { return false; }
  clicar(): void { this.ouvintes["click"]!(); }
  todos(): No[] { return [this, ...this.filhos.flatMap((f) => f.todos())]; }
}

async function comCartao(temApp: boolean, userAgent: string, corpo: (c: {
  cartao: ReturnType<typeof criarCartaoDasOutrasVersoes>; no: No; chamadas: string[]; telas: string[];
  emitir(e: EstadoDasOutrasVersoes): void; aVista(razao: number): void; pagina(estado: "visible" | "hidden"): void; observacoes(): number;
}) => void | Promise<void>): Promise<void> {
  const g = globalThis as unknown as Record<string, unknown>;
  const nomes = ["document", "navigator", "IntersectionObserver"];
  const antes = nomes.map((n) => [n, Object.getOwnPropertyDescriptor(g, n)] as const);
  let observar: (e: { intersectionRatio: number }[]) => void = () => {};
  let observacoes = 0;
  let aoTrocar: () => void = () => {};
  const documento = {
    createElement: (tag: string) => new No(tag), createElementNS: (_: string, tag: string) => new No(tag),
    visibilityState: "visible", activeElement: null, addEventListener: (_: string, f: () => void) => { aoTrocar = f; },
  };
  const valores: Record<string, unknown> = {
    document: documento, navigator: { userAgent, maxTouchPoints: 5 },
    IntersectionObserver: class { constructor(f: typeof observar) { observar = f; } observe(): void { observacoes += 1; } unobserve(): void {} },
  };
  for (const n of nomes) Object.defineProperty(g, n, { configurable: true, value: valores[n] });
  try {
    const chamadas: string[] = [], telas: string[] = [];
    let ouvinte: (e: EstadoDasOutrasVersoes) => void = () => {};
    const motor = {
      temApp: () => temApp,
      irParaTela: async (t: string) => { telas.push(t); },
      modulo: () => ({
        estado: undefined, obter: async () => { chamadas.push("obter"); return { faltam: [] }; },
        acao: async (a: string) => { chamadas.push(a); return {}; }, aoMudar: (f: typeof ouvinte) => { ouvinte = f; return () => {}; },
      }),
    };
    const cartao = criarCartaoDasOutrasVersoes({ motor: motor as never, podeClicar: () => true, antesDeMexer: () => {}, focoDepois: () => {} });
    await corpo({
      cartao, no: cartao.no as unknown as No, chamadas, telas,
      emitir: (e) => ouvinte(e),
      aVista: (razao) => observar([{ intersectionRatio: razao }]),
      pagina: (estado) => { documento.visibilityState = estado; aoTrocar(); },
      observacoes: () => observacoes,
    });
  } finally {
    for (const [n, d] of antes) if (d === undefined) delete g[n]; else Object.defineProperty(g, n, d);
  }
}

const textos = (no: No): string[] => no.todos().map((n) => n.textContent).filter((t) => t !== "");
/** O cartão está na página? (o lugar dele fica sempre) */
const aparece = (lugar: No): boolean => lugar.filhos.length > 0;

test("o cartão aparece com o Início pronto, e \"mostrou\" só com ele à vista", async () => {
  await comCartao(true, APARELHOS.windows.userAgent, (c) => {
    c.cartao.abrir();
    c.emitir({ faltam: ["android", "web"] });
    assert.equal(aparece(c.no), false, "sem saber se há live, espera");
    c.cartao.ajustar(inicio(), false);
    assert.equal(aparece(c.no), true);
    assert.ok(textos(c.no).includes("O Streemu também está no celular e no navegador"));
    assert.ok(textos(c.no).includes("A mesma conta e os mesmos amigos."));
    assert.deepEqual(c.chamadas, ["obter"]);
    c.aVista(0);
    c.pagina("hidden"); c.aVista(1);
    assert.deepEqual(c.chamadas, ["obter"], "rolado para fora ou com a página escondida não conta");
    c.pagina("visible");
    assert.deepEqual(c.chamadas, ["obter", "mostrou"]);
    c.cartao.ajustar(inicio({ lives: [live({ vendo: true })] }), false);
    assert.equal(aparece(c.no), false);
    c.cartao.ajustar(inicio(), true);
    assert.equal(aparece(c.no), false, "com um pedido de arquivo na tela");
    c.cartao.ajustar(inicio(), false);
    assert.equal(aparece(c.no), true);
  });
});

test("o cartão que sai e volta é observado de novo, e não conta com a aba escondida", async () => {
  await comCartao(true, APARELHOS.windows.userAgent, (c) => {
    c.cartao.abrir(); c.emitir({ faltam: ["android"] }); c.cartao.ajustar(inicio(), false);
    assert.equal(c.observacoes(), 1);
    c.aVista(1);
    c.cartao.ajustar(inicio(), true); c.cartao.ajustar(inicio(), false); // saiu e voltou sem um quadro no meio
    assert.equal(c.observacoes(), 2, "sem observar de novo, o aviso não viria");
    c.pagina("hidden"); c.pagina("visible");
    assert.deepEqual(c.chamadas, ["obter", "mostrou"], "antes do novo aviso do observador não se sabe se está à vista");
    c.pagina("hidden"); c.aVista(1);
    assert.deepEqual(c.chamadas, ["obter", "mostrou"]);
    c.pagina("visible");
    assert.deepEqual(c.chamadas, ["obter", "mostrou", "mostrou"]);
  });
});

test("\"Ver como\" some na hora, responde e leva a Em outros aparelhos; o ✕ tem nome", async () => {
  await comCartao(false, APARELHOS.windows.userAgent, (c) => {
    c.cartao.abrir(); c.emitir({ faltam: ["windows", "android"] }); c.cartao.ajustar(inicio(), false);
    const ver = c.no.todos().find((n) => n.textContent === "Ver como")!;
    const x = c.no.todos().find((n) => n.tag === "button" && n !== ver)!;
    assert.equal(x.atributos["aria-label"], "Fechar o aviso sobre as outras versões");
    ver.clicar();
    assert.equal(aparece(c.no), false);
    assert.deepEqual(c.chamadas, ["obter", "ver"]);
    assert.deepEqual(c.telas, ["configuracoes"]);
    assert.equal(consumirPedidoDeOutrosAparelhos(), true);
    assert.equal(consumirPedidoDeOutrosAparelhos(), false);
    c.cartao.ajustar(inicio(), false);
    assert.equal(aparece(c.no), false, "não volta antes de o módulo confirmar");
    c.emitir({ faltam: [] });
    c.emitir({ faltam: ["android"] }); // outra conta
    assert.equal(aparece(c.no), true);
    x.clicar();
    assert.equal(aparece(c.no), false);
    assert.equal(c.chamadas.at(-1), "fechou");
  });
});

test("no iPhone, só com o Android faltando, não mostra nem gasta um dia", async () => {
  await comCartao(false, APARELHOS.iphone.userAgent, (c) => {
    c.cartao.abrir(); c.emitir({ faltam: ["android"] }); c.cartao.ajustar(inicio(), false); c.aVista(1);
    assert.equal(aparece(c.no), false);
    assert.deepEqual(c.chamadas, ["obter"]);
  });
});

// "Em outros aparelhos" (spec 063, seção 3): as linhas por aparelho, o encaixe nas Configurações e o QR do download do Android.
import assert from "node:assert/strict";
import test from "node:test";
import { readFileSync } from "node:fs";
import { categoriaPorId, emGrupos, opcoesDaCategoria, semUsoAqui } from "../src/config-modelo";
import { LINK_DO_ANDROID, LINK_DO_SITE, linhasDeOutrosAparelhos, nomeDoBotao } from "../src/outros-aparelhos-modelo";
import type { LinhaDeAparelho } from "../src/outros-aparelhos-modelo";
import { criarLinhaDeAparelho } from "../src/outros-aparelhos-tela";
import { QR_CAMINHO, QR_LADO } from "../src/qr-android.gerado";

const NAVEGADORES = {
  windows: { userAgent: "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/140.0 Safari/537.36", maxTouchPoints: 10 },
  mac: { userAgent: "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 Safari/605.1.15", maxTouchPoints: 0 },
  linux: { userAgent: "Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 Chrome/140.0 Safari/537.36" },
  celular: { userAgent: "Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 Chrome/140.0 Mobile Safari/537.36", maxTouchPoints: 5 },
  tabletComoComputador: { userAgent: "Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 Chrome/140.0 Safari/537.36", maxTouchPoints: 5, userAgentData: { platform: "Android" } },
  iphone: { userAgent: "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 Mobile/15E148 Safari/604.1", maxTouchPoints: 5 },
  ipad: { userAgent: "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 Safari/605.1.15", maxTouchPoints: 5 },
} as const;

const linhas = (temApp: boolean, aparelho: keyof typeof NAVEGADORES): string[] =>
  linhasDeOutrosAparelhos(temApp, NAVEGADORES[aparelho]).map((l) => `${l.versao}:${l.acao}`);

test("cada aparelho vê só as versões que não está usando (spec 063, seção 3)", () => {
  assert.deepEqual(linhas(true, "windows"), ["android:qr", "web:abrir"]);
  assert.deepEqual(linhas(false, "windows"), ["android:qr", "windows:baixar"]);
  assert.deepEqual(linhas(false, "mac"), ["android:qr", "windows:enviar"]);
  assert.deepEqual(linhas(false, "linux"), ["android:qr", "windows:enviar"]);
  assert.deepEqual(linhas(false, "celular"), ["android:baixar", "windows:enviar"]);
  assert.deepEqual(linhas(false, "tabletComoComputador"), ["android:baixar", "windows:enviar"]);
  assert.deepEqual(linhas(false, "iphone"), ["windows:enviar"]);
  assert.deepEqual(linhas(false, "ipad"), ["windows:enviar"]);
});

test("o grupo vem em Sistema logo depois do Streemu, só com as linhas do aparelho", () => {
  const sistema = categoriaPorId("sistema")!;
  const motor = { temApp: () => false, podeProcurarAtualizacao: () => false };
  const lista = opcoesDaCategoria(sistema, { valores: {}, bloqueadas: {} }).filter((o) => !semUsoAqui(o, motor, linhasDeOutrosAparelhos(false, NAVEGADORES.iphone)));
  assert.deepEqual(emGrupos(lista).map((g) => g.titulo).slice(0, 2), ["Streemu", "Em outros aparelhos"]);
  assert.deepEqual(lista.filter((o) => o.grupo === "Em outros aparelhos").map((o) => o.id), ["aparelho-windows"]);
});

test("o nome acessível do botão inclui a versão", () => {
  assert.equal(nomeDoBotao("windows", "baixar"), "Baixar para Windows");
  assert.equal(nomeDoBotao("web", "abrir"), "Abrir no Navegador");
});

/** Decodificador mínimo, só para QR versão 3 com correção M (um bloco de 44 dados + 26 de correção) em modo byte. Confere também o Reed-Solomon: a câmera toleraria erro, o gerador não pode ter nenhum. */
function decodificar(caminho: string, lado: number): string {
  const borda = 4, N = lado - borda * 2;
  assert.equal(N, 29, "versão 3");
  const M = Array.from({ length: N }, () => Array<number>(N).fill(0));
  const celulas = [...caminho.matchAll(/M(\d+) (\d+)h1v1h-1z/g)];
  assert.equal(celulas.map((c) => c[0]).join(""), caminho, "caminho só de módulos");
  for (const [, x, y] of celulas) M[Number(y) - borda]![Number(x) - borda] = 1;

  // módulos fixos: sem eles a câmera nem acha o código, e os dados abaixo continuariam decodificando
  const escuro = (i: number, j: number): number => M[i]![j]!;
  for (const [a, b] of [[0, 0], [0, N - 7], [N - 7, 0]] as const) {
    for (let i = -1; i <= 7; i++) for (let j = -1; j <= 7; j++) {
      if (a + i < 0 || a + i >= N || b + j < 0 || b + j >= N) continue;
      const anel = Math.max(Math.abs(i - 3), Math.abs(j - 3)); // 4 é o separador e 2 é o anel claro
      assert.equal(escuro(a + i, b + j), anel === 2 || anel === 4 ? 0 : 1, `localizador ${a},${b} em ${i},${j}`);
    }
  }
  for (let i = -2; i <= 2; i++) for (let j = -2; j <= 2; j++) assert.equal(escuro(22 + i, 22 + j), Math.max(Math.abs(i), Math.abs(j)) === 1 ? 0 : 1, `alinhamento em ${i},${j}`);
  for (let i = 8; i < N - 8; i++) {
    assert.equal(escuro(6, i), i % 2 === 0 ? 1 : 0, `sincronismo na linha, ${i}`);
    assert.equal(escuro(i, 6), i % 2 === 0 ? 1 : 0, `sincronismo na coluna, ${i}`);
  }
  assert.equal(escuro(N - 8, 8), 1, "módulo escuro");

  // formato: 15 bits junto do localizador de cima à esquerda
  const posicoes: [number, number][] = [[0, 8], [1, 8], [2, 8], [3, 8], [4, 8], [5, 8], [7, 8], [8, 8], [8, 7], [8, 5], [8, 4], [8, 3], [8, 2], [8, 1], [8, 0]];
  const formato = posicoes.reduce((v, [i, j], bit) => v | (M[i]![j]! << bit), 0) ^ 0x5412;
  let resto = formato;
  for (let i = 14; i >= 10; i--) if ((resto >> i) & 1) resto ^= 0x537 << (i - 10);
  assert.equal(resto, 0, "formato com BCH válido");
  const segunda = Array.from({ length: 15 }, (_, bit) => (bit < 8 ? escuro(8, N - 1 - bit) : escuro(N - 15 + bit, 8)) << bit).reduce((v, b) => v | b, 0) ^ 0x5412;
  assert.equal(segunda, formato, "a segunda cópia do formato repete a primeira");
  assert.equal(formato >> 13, 0, "correção M");
  const mascara = [
    (i: number, j: number) => (i + j) % 2, (i: number) => i % 2, (_: number, j: number) => j % 3, (i: number, j: number) => (i + j) % 3,
    (i: number, j: number) => (Math.floor(i / 2) + Math.floor(j / 3)) % 2, (i: number, j: number) => ((i * j) % 2) + ((i * j) % 3),
    (i: number, j: number) => (((i * j) % 2) + ((i * j) % 3)) % 2, (i: number, j: number) => (((i + j) % 2) + ((i * j) % 3)) % 2,
  ][(formato >> 10) & 7]!;

  // módulos de função: localizadores com formato, linhas de sincronismo e o padrão de alinhamento (20 a 24)
  const reservado = (i: number, j: number): boolean =>
    (i < 9 && j < 9) || (i < 9 && j >= N - 8) || (i >= N - 8 && j < 9) || i === 6 || j === 6 || (i >= 20 && i <= 24 && j >= 20 && j <= 24);
  const bits: number[] = [];
  let sobe = true;
  for (let c = N - 1; c > 0; c -= 2) {
    if (c === 6) c--;
    for (let p = 0; p < N; p++) {
      const i = sobe ? N - 1 - p : p;
      for (const j of [c, c - 1]) if (!reservado(i, j)) bits.push(M[i]![j]! ^ (mascara(i, j) === 0 ? 1 : 0));
    }
    sobe = !sobe;
  }
  const bytes = Array.from({ length: 70 }, (_, k) => bits.slice(k * 8, k * 8 + 8).reduce((v, b) => (v << 1) | b, 0));

  let alfa = 1;
  for (let s = 0; s < 26; s++) {
    let soma = 0;
    for (const b of bytes) {
      let produto = 0; // soma * alfa em GF(256)
      for (let x = soma, y = alfa; y > 0; y >>= 1, x = (x << 1) ^ (x & 0x80 ? 0x11d : 0)) if (y & 1) produto ^= x;
      soma = produto ^ b;
    }
    assert.equal(soma, 0, `síndrome ${s} do Reed-Solomon`);
    alfa = (alfa << 1) ^ (alfa & 0x80 ? 0x11d : 0);
  }

  const dados = bytes.slice(0, 44).map((b) => b.toString(2).padStart(8, "0")).join("");
  assert.equal(dados.slice(0, 4), "0100", "modo byte");
  const n = parseInt(dados.slice(4, 12), 2);
  return new TextDecoder().decode(Uint8Array.from({ length: n }, (_, k) => parseInt(dados.slice(12 + k * 8, 20 + k * 8), 2)));
}

test("o QR do pacote contém o endereço de baixar o Android", () => {
  assert.equal(decodificar(QR_CAMINHO, QR_LADO), LINK_DO_ANDROID);
});

// ---------------------------------------------------------------- a linha com DOM (de mentira): o que o clique faz

type Ouvinte = () => void;

/** DOM mínimo: só o que o desenho da linha toca. */
class No {
  className = ""; textContent = ""; hidden = false; id = "";
  readonly atributos: Record<string, string> = {};
  readonly filhos: No[] = [];
  private readonly ouvintes: Record<string, Ouvinte> = {};
  readonly classList = { add: (): void => {} };
  constructor(readonly tag: string) {}
  setAttribute(chave: string, valor: string): void { this.atributos[chave] = valor; }
  append(...filhos: No[]): void { this.filhos.push(...filhos); }
  addEventListener(tipo: string, f: Ouvinte): void { this.ouvintes[tipo] = f; }
  clicar(): void { this.ouvintes["click"]!(); }
  todos(): No[] { return [this, ...this.filhos.flatMap((f) => f.todos())]; }
}

interface Cena {
  readonly no: No;
  botao(texto: string): No;
  falha(): No;
  readonly copiados: string[];
  /** Roda os temporizadores que a linha agendou. */
  passarTempo(): void;
  /** Deixa as promessas pendentes andarem. */
  assentar(): Promise<void>;
}

async function comLinha(linha: LinhaDeAparelho, navegador: { share?: (dados: unknown) => Promise<void> }, corpo: (c: Cena) => void | Promise<void>): Promise<void> {
  const g = globalThis as unknown as Record<string, unknown>;
  const copiados: string[] = [];
  const agendados: Ouvinte[] = [];
  const antes = { document: Object.getOwnPropertyDescriptor(g, "document"), navigator: Object.getOwnPropertyDescriptor(g, "navigator") };
  const relogio = globalThis.setTimeout;
  Object.defineProperty(g, "document", { configurable: true, value: { createElement: (tag: string) => new No(tag), createElementNS: (_: string, tag: string) => new No(tag) } });
  Object.defineProperty(g, "navigator", { configurable: true, value: { ...navegador, clipboard: { writeText: async (t: string) => { copiados.push(t); } } } });
  g["setTimeout"] = (f: Ouvinte): number => agendados.push(f);
  try {
    const no = criarLinhaDeAparelho(linha, { abrirNavegador: () => {}, copiarLinkDoAndroid: async () => { copiados.push(LINK_DO_ANDROID); } }) as unknown as No;
    await corpo({
      no, copiados,
      botao: (texto) => { const achado = no.todos().find((n) => (n.tag === "button" || n.tag === "a") && n.textContent === texto); assert.ok(achado, `sem o botão ${texto}`); return achado!; },
      falha: () => no.todos().find((n) => n.atributos["role"] === "alert")!,
      passarTempo: () => { for (const f of agendados.splice(0)) f(); },
      assentar: () => new Promise<void>((ok) => { relogio(ok, 0); }),
    });
  } finally {
    g["setTimeout"] = relogio;
    for (const [nome, d] of Object.entries(antes)) if (d === undefined) delete g[nome]; else Object.defineProperty(g, nome, d);
  }
}

const recusa = (name: string): Promise<void> => Promise.reject(Object.assign(new Error(name), { name }));

test("o QR abre e esconde na própria linha, com aria-expanded", async () => {
  await comLinha({ versao: "android", acao: "qr" }, {}, (c) => {
    const b = c.botao("Mostrar QR code");
    const painel = c.no.todos().find((n) => n.id === b.atributos["aria-controls"])!;
    assert.equal(b.atributos["aria-expanded"], "false");
    assert.equal(painel.hidden, true);
    b.clicar();
    assert.equal(b.atributos["aria-expanded"], "true");
    assert.equal(painel.hidden, false);
    assert.equal(b.textContent, "Esconder");
    b.clicar();
    assert.equal(b.atributos["aria-expanded"], "false");
    assert.equal(painel.hidden, true);
    assert.equal(b.textContent, "Mostrar QR code");
  });
});

test("\"Copiado\" volta ao rótulo depois de um instante", async () => {
  await comLinha({ versao: "android", acao: "qr" }, {}, async (c) => {
    const b = c.botao("Copiar link");
    b.clicar();
    await c.assentar();
    assert.deepEqual(c.copiados, [LINK_DO_ANDROID]);
    assert.equal(b.textContent, "Copiado");
    c.passarTempo();
    assert.equal(b.textContent, "Copiar link");
    assert.equal(b.atributos["aria-label"], "Copiar link do Android");
  });
});

test("cancelar o compartilhar não copia nem mostra erro, e o botão continua valendo", async () => {
  for (const motivo of ["AbortError", "InvalidStateError"]) {
    let vezes = 0;
    await comLinha({ versao: "windows", acao: "enviar" }, { share: () => { vezes++; return recusa(motivo); } }, async (c) => {
      c.botao("Enviar link").clicar();
      await c.assentar();
      assert.deepEqual(c.copiados, [], motivo);
      assert.equal(c.falha().hidden, true, motivo);
      c.botao("Enviar link").clicar();
      await c.assentar();
      assert.equal(vezes, 2, motivo);
    });
  }
});

test("o toque duplo chama o compartilhar uma vez só", async () => {
  let vezes = 0;
  let fechar: () => void = () => {};
  await comLinha({ versao: "windows", acao: "enviar" }, { share: () => { vezes++; return new Promise<void>((ok) => { fechar = ok; }); } }, async (c) => {
    const b = c.botao("Enviar link");
    b.clicar();
    b.clicar();
    await c.assentar();
    assert.equal(vezes, 1);
    fechar();
    await c.assentar();
    b.clicar();
    assert.equal(vezes, 2, "fechada a folha, o botão volta a compartilhar");
    assert.deepEqual(c.copiados, []);
  });
});

test("compartilhar que falha por outro motivo copia o link", async () => {
  for (const share of [() => recusa("NotAllowedError"), (): Promise<void> => { throw new TypeError("na hora"); }]) {
    await comLinha({ versao: "windows", acao: "enviar" }, { share }, async (c) => {
      const b = c.botao("Enviar link");
      b.clicar();
      await c.assentar();
      assert.deepEqual(c.copiados, [LINK_DO_SITE]);
      assert.equal(b.textContent, "Copiado");
      c.passarTempo();
      assert.equal(b.textContent, "Enviar link");
    });
  }
});

test("\"Baixar\" abre fora da página, para não derrubar uma live no ar", async () => {
  await comLinha({ versao: "windows", acao: "baixar" }, {}, (c) => {
    const a = c.botao("Baixar");
    assert.equal(a.tag, "a");
    assert.equal(a.atributos["href"], "/baixar/instalador");
    assert.equal(a.atributos["target"], "_blank");
    assert.equal(a.atributos["rel"], "noopener");
  });
});

test("o app copia o mesmo endereço que está no QR", () => {
  const cs = readFileSync("../app/Streemu/Util/UiBrand.cs", "utf8");
  assert.equal(/UrlBaixarAndroid = "([^"]+)"/.exec(cs)?.[1], LINK_DO_ANDROID);
});

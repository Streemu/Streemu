// A página de prova dos enfeites (nomes, placas, bolsos): só para olhar e capturar; não entra no app. Compilada à parte (_local/atelie/prova-v1).
import "./tokens.css";
import "./componentes.css";
import "./fichario.css";
import "./barra.css";
import { aplicarBolso, bolsoDoAcabamento, progressoDoAcabamento } from "./enfeites-bolso.js";
import { NOMES, valorDe } from "./enfeites-catalogo.js";
import { CORES_DE_NOME, nomeEnfeitado, placaDoNome } from "./enfeites-nome.js";

const div = (classe: string, texto?: string): HTMLDivElement => { const n = document.createElement("div"); n.className = classe; if (texto !== undefined) n.textContent = texto; return n; };
const dosLugar = (lugar: string): string[] => Object.keys(NOMES).filter((id) => id.startsWith(`${lugar}-`)).map(valorDe);
const CORES: (string | undefined)[] = [undefined, ...CORES_DE_NOME];
const CARTAS: readonly (readonly [string, readonly string[], string])[] = [
  ["mumu-streamer", ["miniatura.webp"], "rara"], ["mumu-acampamento", ["miniatura.webp"], "incomum"], ["mumu-gruta", ["miniatura.webp"], "incomum"], ["mumu-guardia", ["miniatura.webp"], "rara"],
  ["mumu-maga", ["miniatura.webp"], "ultrarara"], ["mumu-peak", ["miniatura.webp"], "rara"], ["mumu-aprendiz", ["miniatura.webp"], "comum"], ["mumu-pipoca", ["miniatura.webp"], "comum"], ["mumu-miojo", ["miniatura.webp"], "comum"],
];

function secao(titulo: string, ...filhos: Node[]): HTMLElement {
  const s = div("p-secao");
  s.append(div("p-titulo", titulo), ...filhos);
  return s;
}

function fontes(): HTMLElement {
  const g = div("p-grade");
  for (const f of dosLugar("fonte")) {
    const c = div("p-celula anima-nome");
    c.append(div("p-leg", NOMES[`fonte-${f}`]), nomeEnfeitado("Lia do Cantinho", { fonte: f }, { tamanho: "cartao" }), nomeEnfeitado("Lia do Cantinho", { fonte: f }), nomeEnfeitado("Lia do Cantinho", { fonte: f }, { corClasse: "roxo-degrade" }));
    g.append(c);
  }
  return secao("Fontes (cartão, lista, lista com cor)", g);
}

function efeitos(): HTMLElement {
  const g = div("p-tabela");
  g.style.setProperty("--colunas", String(CORES.length + 1));
  g.append(div("p-leg", ""), ...CORES.map((c) => div("p-leg", c ?? "sem cor")));
  for (const e of dosLugar("efeito")) {
    g.append(div("p-leg", NOMES[`efeito-${e}`]));
    for (const c of CORES) { const cel = div("p-celula anima-nome"); cel.append(nomeEnfeitado("Mumu", { efeito: e }, { corClasse: c, tamanho: new URLSearchParams(location.search).get("tam") === "lista" ? "lista" : "cartao" })); g.append(cel); }
  }
  return secao("Efeitos x cores", g);
}

function grandes(): HTMLElement {
  const g = div("p-grade");
  const combos: [string, string, string | undefined][] = [["contorno", "gibi", "roxo-degrade"], ["pop", "cartaz", undefined], ["costura", "caderno", undefined], ["ouro", "livro", undefined], ["neon", "terminal", "roxo-degrade"], ["aurora", "conto", undefined], ["aovivo", "padrao", undefined], ["estelar", "carta", "dourado-degrade"], ["encanto", "conto", undefined], ["horizonte", "padrao", undefined]];
  for (const [efeito, fonte, cor] of combos) { const c = div("p-celula p-grande"); c.append(div("p-leg", `${efeito} + ${fonte}`), nomeEnfeitado("Mimi", { efeito, fonte }, { corClasse: cor, tamanho: "grande", vivo: true })); g.append(c); }
  return secao("Grande (cartão, vivo)", g);
}

function linhaDeAmigo(nome: string, estilo: { fonte?: string; efeito?: string }, placa: string, cor: string | undefined, largura: number, altura: number, offline = false): HTMLElement {
  const item = div("barra-amigo-item p-amigo");
  item.style.width = `${largura}px`;
  const b = document.createElement("button");
  b.className = `barra-amigo com-placa anima-nome${offline ? " offline" : ""}`;
  b.style.minHeight = `${altura}px`;
  const p = placaDoNome(placa);
  if (p !== null) b.append(p);
  const avatar = div("avatar", nome.slice(0, 1));
  const texto = div("barra-amigo-texto");
  const linha = div("barra-amigo-nome");
  linha.append(nomeEnfeitado(nome, estilo, { corClasse: cor }));
  const meta = div("barra-amigo-meta");
  meta.append(div("barra-amigo-estado online t-apoio", offline ? "Offline" : "Online"));
  texto.append(linha, meta);
  b.append(avatar, texto);
  item.append(b);
  return item;
}

function placas(): HTMLElement {
  const g = div("p-grade p-placas");
  const exemplos: [string, { fonte?: string; efeito?: string }, string | undefined][] = [["Lia", {}, undefined], ["Teo Conversa Fiada", { fonte: "livro" }, "lilas"], ["Caio", { fonte: "gibi", efeito: "contorno" }, "roxo-degrade"]];
  for (const placa of dosLugar("placa")) {
    const c = div("p-celula");
    c.append(div("p-leg", NOMES[`placa-${placa}`]));
    exemplos.forEach(([nome, est, cor], i) => c.append(linhaDeAmigo(nome, est, placa, cor, [240, 300, 420][i]!, [44, 36, 48][i]!)));
    g.append(c);
  }
  const off = div("p-celula");
  off.append(div("p-leg", "offline, nome comprido"), linhaDeAmigo("Fabiana com um apelido bem comprido mesmo", { efeito: "ouro" }, "noite", undefined, 260, 44, true), linhaDeAmigo("Fabiana com um apelido bem comprido mesmo", { fonte: "cartaz", efeito: "neon" }, "fliperama", "rosa-degrade", 240, 44));
  g.append(off);
  return secao("Placas em linha de amigo (240, 300, 420 px)", g);
}

function folha(bolso: string, i: number, acabamentos = false): HTMLElement {
  const fich = div("fich p-fich");
  aplicarBolso(fich, bolso);
  const livro = div("fich-livro");
  livro.dataset["folhas"] = "1";
  const f = div("fich-folha");
  f.style.setProperty("--altura", "520px");
  const ul = document.createElement("ul");
  ul.className = "fich-grade";
  for (let k = 0; k < 9; k++) {
    const li = document.createElement("li");
    li.className = "fich-bolso";
    const carta = CARTAS[(k + i) % CARTAS.length]!;
    if (k === 7 || (acabamentos && k === 8)) li.classList.add("vazio");
    else if (k === 5 && !acabamentos) {
      const b = document.createElement("button"); b.className = "fich-carta fich-falta";
      const v = div("fich-face fich-verso"); v.append(div("fich-verso-marca")); b.append(v); li.append(b);
    } else {
      const b = document.createElement("button"); b.className = "fich-carta"; b.dataset["raridade"] = carta[2];
      const face = div("fich-face pronta");
      for (const a of carta[1]) { const img = document.createElement("img"); img.className = "fich-face-img"; img.src = `/insignia/${carta[0]}/${a}`; img.alt = ""; face.append(img); }
      b.append(face); li.append(b);
      if (acabamentos) {
        const n = ((k % 3) + 1) as 1 | 2 | 3;
        bolsoDoAcabamento(li, n);
        li.append(progressoDoAcabamento(k === 6 ? 14 : k + 2, k === 6 ? null : n === 1 ? 8 : n === 2 ? 10 : 14, n === 1 ? 4 : n === 2 ? 6 : 8));
      }
    }
    ul.append(li);
  }
  f.append(ul);
  livro.append(div("fich-lombada"), f);
  fich.append(div("p-leg", `${NOMES[`bolso-${bolso}`]}${acabamentos ? " + acabamentos" : ""}`), livro);
  return fich;
}

function bolsos(): HTMLElement {
  const g = div("p-folhas");
  dosLugar("bolso").forEach((b, i) => g.append(folha(b, i)));
  g.append(folha("liso", 1, true), folha("costurado", 2, true), folha("constelacao", 3, true));
  return secao("Bolsos (3x3) e acabamentos", g);
}

export function montarProvaDeEnfeites(raiz: HTMLElement): void {
  raiz.className = "p-raiz";
  const q = new URLSearchParams(location.search);
  const so = q.get("so");
  const partes: Record<string, () => HTMLElement> = { fontes, grandes, efeitos, placas, bolsos };
  for (const [k, f] of Object.entries(partes)) if (so === null || so === k) raiz.append(f());
  if (q.get("leve") === "1") document.body.classList.add("leve");
}

const alvo = document.getElementById("raiz");
if (alvo !== null) {
  const q = new URLSearchParams(location.search);
  document.documentElement.dataset["tema"] = q.get("tema") === "claro" ? "claro" : "escuro";
  montarProvaDeEnfeites(alvo);
}

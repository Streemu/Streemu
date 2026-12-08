import { com, el } from "./dom";
import type { ModoDeTema, Motor } from "./contrato";
import { ICONES, icone, type NomeDeIcone } from "./icones";

// As seções da vitrine (spec 048, F4): todos os componentes do sistema de design, para conferir nos dois temas, nos celulares e no teclado.

const botao = (classe: string, texto: string): HTMLButtonElement => com(el("button", classe, texto), { type: "button" });

/** Teclado do grupo de botões irmãos (setas, Home, End): move o foco, e `aoMover` decide se também escolhe (radio) ou não (menu). */
export function setasNoGrupo(grupo: HTMLElement, seletor: string, aoMover?: (no: HTMLElement) => void): void {
  grupo.addEventListener("keydown", (e) => {
    const itens = [...grupo.querySelectorAll<HTMLElement>(seletor)];
    const atual = itens.indexOf(document.activeElement as HTMLElement);
    if (atual < 0) return;
    const proximo = { ArrowRight: atual + 1, ArrowDown: atual + 1, ArrowLeft: atual - 1, ArrowUp: atual - 1, Home: 0, End: itens.length - 1 }[e.key];
    if (proximo === undefined) return;
    e.preventDefault();
    const alvo = itens[(proximo + itens.length) % itens.length];
    if (!alvo) return;
    alvo.focus();
    aoMover?.(alvo);
  });
}

/** Grupo de opções exclusivas (role="radiogroup"): só a escolhida entra na ordem do Tab; setas escolhem e movem o foco. */
function segmentos<T extends string>(rotulo: string, opcoes: readonly (readonly [T, string])[], atual: T, aoEscolher: (v: T) => void): HTMLElement {
  const grupo = com(el("div", "segmentos"), { role: "radiogroup", "aria-label": rotulo });
  const botoes = opcoes.map(([valor, texto]) => {
    const b = com(botao("segmento", texto), { role: "radio", "data-valor": valor });
    b.addEventListener("click", () => escolher(valor));
    return b;
  });
  function escolher(valor: T): void {
    aoEscolher(valor); // primeiro a troca: se o motor recusar (a ponte não troca o tema), a marca não muda e o erro aparece
    for (const b of botoes) {
      const marcado = b.dataset["valor"] === valor;
      b.setAttribute("aria-checked", String(marcado));
      b.tabIndex = marcado ? 0 : -1;
    }
  }
  grupo.append(...botoes);
  for (const b of botoes) { const marcado = b.dataset["valor"] === atual; b.setAttribute("aria-checked", String(marcado)); b.tabIndex = marcado ? 0 : -1; }
  setasNoGrupo(grupo, ".segmento", (no) => no.click());
  return grupo;
}

function secao(id: string, titulo: string, ...filhos: Node[]): HTMLElement {
  const t = com(el("h2", "t-secao", titulo), { id: `t-${id}` });
  return com(el("section", "", undefined, [t, ...filhos]), { "aria-labelledby": `t-${id}` });
}

const linha = (...filhos: Node[]): HTMLElement => el("div", "linha-componentes", undefined, filhos);

export function secaoTema(motor: Motor): HTMLElement {
  const grupo = segmentos<ModoDeTema>("Tema", [["escuro", "Escuro"], ["claro", "Claro"], ["auto", "Automático"]], motor.tema(), (v) => motor.definirTema(v));
  motor.aoMudarTema((modo) => {
    for (const b of grupo.querySelectorAll<HTMLElement>(".segmento")) {
      const marcado = b.dataset["valor"] === modo;
      b.setAttribute("aria-checked", String(marcado));
      b.tabIndex = marcado ? 0 : -1;
    }
  });
  return secao("tema", "Tema", linha(grupo), el("p", "t-apoio", "A troca é imediata e sem recarregar. Automático segue o sistema (prefers-color-scheme), como o modo Automático do Android."));
}

const TOKENS_DE_COR = [
  "surface", "surface-raised", "surface-input", "title-bar", "backdrop", "border", "text", "text-muted", "accent", "accent-hover", "accent-muted", "accent-soft",
  "neutral", "ok", "warn", "error", "card-border", "card-selected", "card-selected-border", "warn-surface", "warn-border", "selection", "success-surface",
] as const;

export function secaoCores(): HTMLElement {
  const lista = com(el("ul", "amostras"), { "aria-label": "Cores do tema" });
  for (const nome of TOKENS_DE_COR) {
    const cor = el("div", "amostra-cor");
    cor.style.background = `var(--${nome})`;
    lista.append(com(el("li", "amostra", undefined, [cor, el("span", "", nome), el("code", "", `--${nome}`)]), {}));
  }
  return secao("cores", "Cores", lista);
}

export function secaoTipografia(): HTMLElement {
  const amostra = (classe: string, texto: string, estilo: string): HTMLElement => { const p = el("p", classe, texto); p.style.cssText = estilo; return p; };
  return secao("tipografia", "Tipografia",
    el("div", "pilha", undefined, [
      amostra("", "Título da página", "margin:0;font-size:var(--tipo-page-title);font-weight:700"),
      amostra("", "Título de cartão", "margin:0;font-size:var(--tipo-card-title);font-family:var(--font-semibold);font-weight:600"),
      amostra("t-corpo", "Texto do corpo: frases curtas que dizem o que fazer.", "margin:0"),
      amostra("t-apoio", "Legenda e estado, em tom de apoio.", "margin:0"),
      amostra("t-mono", "ABCD-1234 · código de pareamento (largura fixa)", "margin:0"),
    ]));
}

export function secaoBotoes(): HTMLElement {
  const comIcone = com(botao("botao grande primario com-icone", ""), {});
  comIcone.append(icone("transmitir"), document.createTextNode("Transmitir"));
  const desativado = botao("botao grande", "Indisponível");
  desativado.disabled = true;
  const iconeSo = com(botao("botao grande com-icone", ""), { "aria-label": "Configurações" });
  iconeSo.append(icone("ajustes"));
  return secao("botoes", "Botões", linha(
    botao("botao grande primario", "Principal"), botao("botao grande", "Neutro"), botao("botao grande suave", "Suave"),
    botao("botao grande perigo", "Parar live"), botao("botao grande sucesso", "Pronto"), comIcone, iconeSo, desativado,
  ));
}

export function secaoCampos(): HTMLElement {
  const campo = com(el("input", "campo"), { id: "c-apelido", type: "text", placeholder: "Como o grupo te chama", autocomplete: "off" });
  const erroTxt = com(el("div", "erro-texto", "Esse apelido já está em uso; escolha outro."), { id: "c-erro" });
  const campoErro = com(el("input", "campo"), { id: "c-codigo", type: "text", value: "AB-12", "aria-invalid": "true", "aria-describedby": "c-erro" });
  const interruptor = com(el("button", "interruptor"), { type: "button", role: "switch", "aria-checked": "true", "aria-labelledby": "c-sw-rotulo" });
  interruptor.addEventListener("click", () => interruptor.setAttribute("aria-checked", String(interruptor.getAttribute("aria-checked") !== "true")));
  const rotulo = (para: string, texto: string): HTMLElement => com(el("label", "rotulo", texto), { for: para });
  return secao("campos", "Campos e opções", el("div", "pilha", undefined, [
    el("div", "", undefined, [rotulo("c-apelido", "Apelido"), campo]),
    el("div", "", undefined, [rotulo("c-codigo", "Código do amigo"), campoErro, erroTxt]),
    el("div", "linha-opcao", undefined, [com(el("span", "", "Abrir o Streemu com o Windows"), { id: "c-sw-rotulo" }), interruptor]),
    el("div", "", undefined, [com(el("span", "rotulo", "Qualidade"), { id: "c-q" }), segmentos("Qualidade", [["a", "Automática"], ["b", "720p"], ["c", "1080p"]], "a", () => undefined)]),
  ]));
}

export function secaoPilulasEChips(): HTMLElement {
  const pilulas = el("div", "pilulas");
  pilulas.style.margin = "0";
  ["0.6.0", "0.5.1", "0.5.0"].forEach((v, n) => {
    const p = com(botao("pilula" + (n === 0 ? " selecionada" : ""), v), { "aria-pressed": String(n === 0) });
    p.addEventListener("click", () => { for (const o of pilulas.children) o.setAttribute("aria-pressed", String(o === p)), o.classList.toggle("selecionada", o === p); });
    pilulas.append(p);
  });
  const chips = el("div", "chips", undefined, [
    el("span", "chip chip-ok", "Funcionando"), el("span", "chip chip-suave", "Opcional"), el("span", "chip chip-aviso", "Atenção"), el("span", "chip chip-novo", "Novo"),
  ]);
  chips.style.margin = "0";
  return secao("pilulas", "Pílulas, chips e selos", el("div", "pilha", undefined, [
    pilulas, chips,
    linha(el("span", "selo ao-vivo", "AO VIVO"), el("span", "selo nivel", "Nv 12"), el("span", "selo", "Novo")),
  ]));
}

function estado(classe: string, nome: NomeDeIcone, texto: string): HTMLElement {
  return el("div", `estado ${classe}`, undefined, [icone(nome), el("span", "", texto)]);
}

function cartaoLive(titulo: string, quem: string, cor: string): HTMLElement {
  const palco = el("div", "cartao-live-palco", undefined, [el("span", "selo ao-vivo", "AO VIVO"), el("span", "t-apoio", "1080p · 60 fps")]);
  const nome = com(el("span", "nome", quem), { "data-cor": cor });
  return com(el("article", "cartao-live", undefined, [palco, el("div", "cartao-live-detalhes", undefined, [el("div", "semibold", titulo), nome])]), { "aria-label": `${titulo}, de ${quem}` });
}

export function secaoCartoes(): HTMLElement {
  const selecionado = el("div", "cartao selecionado", undefined, [el("div", "semibold", "Cartão escolhido"), el("div", "t-apoio", "Borda e fundo de seleção (CardSelected).")]);
  return secao("cartoes", "Cartões, avisos e estados", el("div", "pilha", undefined, [
    el("div", "grade-cartoes", undefined, [
      el("div", "cartao", undefined, [el("div", "semibold", "Cartão comum"), el("div", "t-apoio", "Fundo elevado com borda sutil.")]),
      selecionado,
      cartaoLive("Campeonato da sexta", "Ana", "roxo-degrade"),
      cartaoLive("Só um jogo rápido", "Beto", "preto-branco"),
    ]),
    el("div", "aviso-ambar", "Sua internet está oscilando: a live pode travar. Tente o cabo de rede."),
    el("div", "pilha", undefined, [
      estado("ok", "ok", "Tudo certo com a sua conexão"), estado("aviso", "aviso", "Porta fechada: o amigo pode demorar a entrar"),
      estado("erro", "falha", "Não achei o Streemu do amigo; confira o código"), estado("pendente", "pendente", "Procurando..."),
    ]),
  ]));
}

const PESSOAS: readonly { nome: string; cor: string; nivel: number; insignia: boolean; offline?: boolean }[] = [
  { nome: "Ana", cor: "lilas", nivel: 12, insignia: true },
  { nome: "Beto", cor: "roxo-degrade", nivel: 7, insignia: true },
  { nome: "Cris", cor: "rosa-degrade", nivel: 31, insignia: true },
  { nome: "Duda", cor: "dourado-degrade", nivel: 4, insignia: false },
  { nome: "Eli", cor: "preto-branco", nivel: 18, insignia: true, offline: true },
  { nome: "Fabi com um apelido bem comprido para cortar no fim", cor: "cromo-gelo", nivel: 9, insignia: true },
];

export function secaoPessoas(): HTMLElement {
  const lista = com(el("ul", "pilha"), { "aria-label": "Amigos" });
  lista.style.cssText = "list-style:none;margin:0;padding:0;gap:2px;max-width:420px";
  for (const p of PESSOAS) {
    const slot = el("span", "slot");
    if (p.insignia) slot.append(el("span", "insignia", undefined, [icone("insignias")]));
    const texto = el("span", "linha-pessoa-texto", undefined, [com(el("span", "nome", p.nome), { "data-cor": p.cor }), el("span", "t-apoio", p.offline ? "Offline" : "Online")]);
    const item = el("li", "linha-pessoa" + (p.offline ? " offline" : ""), undefined, [el("span", "avatar", p.nome.slice(0, 1)), texto, el("span", "selo nivel", `Nv ${p.nivel}`), slot]);
    lista.append(item);
  }
  const todas = el("div", "linha-componentes");
  for (const c of ["lilas", "roxo-degrade", "rosa-degrade", "dourado-degrade", "preto-branco", "cromo-gelo"]) todas.append(com(el("span", "nome", c), { "data-cor": c }));
  return secao("pessoas", "Pessoas: nome, cor, nível e insígnia", lista, el("p", "t-apoio", "O slot da insígnia fica no fim da linha, com largura fixa; o marcador é só o lugar da arte."), todas);
}

export function secaoIcones(): HTMLElement {
  const lista = com(el("ul", "grade-icones"), { "aria-label": "Ícones" });
  for (const nome of Object.keys(ICONES) as NomeDeIcone[]) lista.append(el("li", "", undefined, [icone(nome), el("span", "", nome)]));
  return secao("icones", "Ícones (traço 1,6 · grade 24)", lista);
}

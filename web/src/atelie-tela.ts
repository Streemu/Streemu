// A tela do Ateliê (spec 057, 7): o painel ao lado do fichário. O fichário fica à vista e é vestido ao vivo; aqui só se prova, usa e costura. Nenhum prêmio é pedido pela página (o servidor confere saldo e posse),
// e quem hospeda (fichario-tela.ts) entrega os dados e grava. Painel pensado como guarda-roupa: peças de verdade em grade, um botão no pé, sair sem usar desfaz a prova.
import "./atelie.css";
import "./fichario.css";
import { com, el } from "./dom";
import { CONJUNTOS, NOMES, PADRAO, type AcaoDoAtelie, type AtelieDoPerfil, type EstiloDoNome, type LugarDeEnfeite } from "./enfeites-catalogo";
import { aplicarBolso } from "./enfeites-bolso";
import { nomeEnfeitado, placaDoNome } from "./enfeites-nome";
import { desenhoDoPingente } from "./enfeites-pingente";
import { faceDaCarta } from "./fichario-carta";
import { patinha } from "./fichario-capa";
import type { ArmazemDoPerfil } from "./perfil-estado";
import { sons, type Som } from "./fichario-sfx";
import { icone } from "./icones";
import { CORES, NOME_MAXIMO, corPorId, normalizarNome } from "./fichario-visual-modelo";
import {
  ABAS, CAPAS_COM_COR, DICA_DOS_RETALHOS, TITULO_DO_LUGAR, acaoDaPeca, acaoDoNome, caminhoDaPeca, comPeca, contadorDoNome, desfazerDe, destinoNaGrade, estadoDaPeca, fraseDosFaltantes, fraseDosRetalhos, fraseDeComoGanhar,
  levarAProva, mesmaVestimenta, planoDoConjunto, temAPeca, novidades, pecasDoLugar, planosDosConjuntos, valorEmUso, type AbaDoAtelie, type Desfazer, type Peca, type PlanoDeConjunto, type Vestimenta, type VisualDoAtelie,
} from "./atelie-modelo";
import { botaoDoGuia, fecharGuiaDoAtelie, guiaAberto } from "./atelie-guia";

export interface PessoaNoAtelie {
  readonly apelido: string;
  /** A classe da cor de nome (spec 042), se houver. */
  readonly corClasse?: string;
  /** Avatar e insígnia em `data:`; nulo = a inicial, sem insígnia. */
  readonly avatar: string | null;
  readonly insignia: string | null;
}

export interface CartaDeAmostra { readonly id: string; readonly arte: string | null; readonly url: string | null }

export interface DadosDoAtelie {
  readonly atelie: AtelieDoPerfil;
  readonly visual: VisualDoAtelie;
  readonly pessoa: PessoaNoAtelie;
  /** Uma insígnia da pessoa para as amostras de bolso; nulo = bolso com o rosto padrão. */
  readonly carta: CartaDeAmostra | null;
  /** O nome de uma insígnia só se a pessoa já a conhece (senão nulo: "Com uma insígnia"). */
  readonly nomeDaInsignia: (id: string) => string | null;
}

export interface OpcoesDoAtelie {
  /** A aba em que ele abre; ausente = a Capa. */
  readonly aba?: AbaDoAtelie;
  /** A pessoa já abriu o guia neste PC? (o ponto no "?" some de vez) */
  guiaVisto?(): boolean;
  /** O "?" do guia; ausente = sem o botão. */
  guia?(de: { readonly dono: Element; voltar(): HTMLElement | null }): void;
  /** A aba da vez (também na abertura): o fichário fecha para mostrar a capa e o pingente, e abre para mostrar os bolsos. */
  aoMudarDeAba?(aba: AbaDoAtelie): void;
  dados(): DadosDoAtelie;
  /** Manda a ação ao relay (costurar, nome, vistos). Nulo = deu certo; texto = o motivo da falha. */
  agir(acao: AcaoDoAtelie): Promise<string | null>;
  /** Grava o visual do fichário. Nulo = deu certo; texto = o motivo da falha. */
  definirVisual(visual: VisualDoAtelie): Promise<string | null>;
  /** Veste o fichário à vista: `provar` = só mostrando (não gravado). */
  vestir(visual: VisualDoAtelie, provar: boolean): void;
  /** Os sons estão mudos (modo leve, live, som desligado)? */
  mudo(): boolean;
  /** O modo leve ou o movimento reduzido: sem pesponto animado. */
  leve(): boolean;
  aoFechar(): void;
}

export interface Atelie {
  readonly elemento: HTMLElement;
  /** Lê os dados de novo e redesenha (o perfil mudou). */
  atualizar(): void;
  /** Desfaz a prova e tira os ouvintes. */
  desmontar(): void;
}

const SVG_NS = "http://www.w3.org/2000/svg";
/** Os retalhos: três pedacinhos de tecido costurados. */
export function iconeDeRetalho(): SVGSVGElement {
  const s = document.createElementNS(SVG_NS, "svg");
  s.setAttribute("viewBox", "0 0 24 24"); s.setAttribute("aria-hidden", "true"); s.classList.add("atl-retalho");
  const no = (tag: string, a: Record<string, string>): void => { const n = document.createElementNS(SVG_NS, tag); for (const [k, v] of Object.entries(a)) n.setAttribute(k, v); s.append(n); };
  no("rect", { x: "2.5", y: "3", width: "10", height: "10", rx: "2", fill: "#8F59BD", transform: "rotate(-9 7.5 8)" });
  no("rect", { x: "11.5", y: "5", width: "10", height: "10", rx: "2", fill: "#EFA8AE", transform: "rotate(8 16.5 10)" });
  no("rect", { x: "6.5", y: "11", width: "10.5", height: "10", rx: "2", fill: "#C09CD0" });
  no("rect", { x: "8.2", y: "12.7", width: "7.1", height: "6.6", rx: "1", fill: "none", stroke: "#4C255F", "stroke-width": "1.1", "stroke-dasharray": "2 1.6" });
  return s;
}

const PONTOS_DO_PESPONTO = 28;
/** O pesponto que fecha a volta da amostra: pontos que acendem um a um (só opacidade). */
function pesponto(alvo: HTMLElement, passou = 0): void {
  const volta = el("span", "atl-pesponto");
  volta.setAttribute("aria-hidden", "true");
  for (let k = 0; k < PONTOS_DO_PESPONTO; k++) {
    const u = k / PONTOS_DO_PESPONTO; // 0..1 em volta do retângulo: topo, direita, base, esquerda
    const ponto = el("i", u < 0.25 || (u >= 0.5 && u < 0.75) ? "h" : "v");
    const [x, y] = u < 0.25 ? [u * 4, 0] : u < 0.5 ? [1, (u - 0.25) * 4] : u < 0.75 ? [1 - (u - 0.5) * 4, 1] : [0, 1 - (u - 0.75) * 4];
    ponto.style.left = `${(x * 100).toFixed(1)}%`; ponto.style.top = `${(y * 100).toFixed(1)}%`;
    ponto.style.animationDelay = `${Math.round((k / PONTOS_DO_PESPONTO) * 640 - passou)}ms`;
    volta.append(ponto);
  }
  alvo.append(volta);
  window.setTimeout(() => volta.remove(), 1100 - passou);
}

/** O nome da pessoa vestido (a cor de nome dela é a da conta). */
export function nomeDaPessoa(p: PessoaNoAtelie, estilo: EstiloDoNome, tamanho: "lista" | "cartao" | "grande", vivo = false): HTMLElement {
  return nomeEnfeitado(p.apelido, estilo, { ...(p.corClasse === undefined ? {} : { corClasse: p.corClasse }), tamanho, vivo });
}

export interface DadosDaAmostra { readonly pessoa: PessoaNoAtelie; readonly carta: CartaDeAmostra | null; readonly cor?: string | undefined }

/** A peça como ela é de verdade, pequena: a capa, o bolso com uma insígnia da pessoa, o pingente, ou o nome dela na fonte, efeito ou placa. */
export function amostraDaPeca(lugar: LugarDeEnfeite, valor: string, d: DadosDaAmostra): HTMLElement {
  if (lugar === "capa") {
    const a = el("span", "atl-amostra atl-capa");
    if (CAPAS_COM_COR.includes(valor)) {
      a.classList.add("lisa", `mat-${valor}`);
      const cor = corPorId(d.cor);
      if (cor !== undefined) { a.style.setProperty("--c", cor.base); a.style.setProperty("--c2", cor.claro); }
      a.append(el("span", "atl-patinha", undefined, [patinha()]));
    } else {
      const img = el("img", "atl-arte");
      img.alt = ""; img.draggable = false; img.src = `/enfeites/capa-${valor}.webp`;
      a.append(img);
    }
    return a;
  }
  if (lugar === "bolso") {
    const a = el("span", "atl-amostra atl-bolso");
    const folhinha = el("span", "atl-folhinha");
    const bolso = el("span", "fich-bolso");
    bolso.append(faceDaCarta({ id: d.carta?.id ?? "", arte: d.carta?.arte ?? null }, d.carta?.url ?? null));
    folhinha.append(bolso);
    aplicarBolso(folhinha, valor);
    a.append(folhinha);
    return a;
  }
  if (lugar === "pingente") {
    const a = el("span", "atl-amostra atl-pingente");
    a.append(el("span", "atl-cordao"), desenhoDoPingente(valor));
    return a;
  }
  const a = el("span", `atl-amostra atl-nome atl-nome-${lugar}`);
  if (lugar === "placa") {
    a.classList.add("com-placa");
    const placa = placaDoNome(valor);
    if (placa !== null) a.append(placa);
    a.append(nomeDaPessoa(d.pessoa, {}, "lista"));
  } else a.append(nomeDaPessoa(d.pessoa, { [lugar]: valor }, "cartao"));
  return a;
}

export function criarAtelie(opcoes: OpcoesDoAtelie): Atelie {
  let dados = opcoes.dados();
  let atual: Vestimenta = { visual: dados.visual, nome: dados.atelie.nome };
  let prova: Vestimenta = atual;
  let aba: AbaDoAtelie = opcoes.aba ?? "capa";
  let costurando: { id: string; desde: number } | null = null;
  let selecionada: { lugar: LugarDeEnfeite; valor: string } | null = null;
  let confirmando = false;
  let ocupado = false;
  let fila: Promise<void> = Promise.resolve(), naFila = 0; // uma gravação por vez: o clique que chega durante outra espera a vez, não se perde
  let apertando = false, redesenharDepois = false; // com o botão do mouse apertado o painel não se refaz (o alvo sumiria e o clique se perderia)
  let costurandoAgora = false; // o segundo "Confirmar" não paga de novo
  let desfazer: Desfazer | null = null;
  let recado = "";
  let recadoDeErro = false;
  let encerrado = false;
  let rascunhoDoNome: string | null = null;

  const raiz = com(el("aside", "atl"), { "aria-label": "Ateliê" });
  const topo = el("header", "atl-topo");
  const abas = com(el("div", "atl-abas"), { role: "tablist", "aria-label": "Partes do fichário e do nome" });
  const corpo = com(el("div", "atl-corpo"), { role: "tabpanel", id: "atl-corpo" });
  const pe = el("footer", "atl-pe");
  const anuncio = com(el("p", "atl-anuncio"), { "aria-live": "polite", "aria-atomic": "true" });
  const saldoTexto = com(el("span", "atl-saldo-n"), { "aria-live": "polite", "aria-atomic": "true" });
  raiz.append(topo, abas, corpo, pe, anuncio);

  const tocar = (s: Som): void => sons.tocar(s, opcoes.mudo());
  const anunciar = (t: string): void => { anuncio.textContent = ""; anuncio.textContent = t; };
  /** O visual em prova, com o nome que está sendo digitado (se vale). */
  const comRascunho = (v: VisualDoAtelie): VisualDoAtelie => {
    if (rascunhoDoNome === null) return v;
    const r = normalizarNome(rascunhoDoNome);
    if (!r.ok) return v;
    return r.nome === null ? (({ nome: _n, ...resto }) => resto)(v) : { ...v, nome: r.nome };
  };
  const vestirProva = (): void => { const v = comRascunho(prova.visual); opcoes.vestir(v, v !== prova.visual || !mesmaVestimenta(prova, atual)); };
  const catalogo = () => dados.atelie.catalogo;
  const lugaresDaAba = (): readonly LugarDeEnfeite[] => ABAS.find((a) => a.id === aba)!.lugares;
  const pecaDe = (lugar: LugarDeEnfeite, valor: string): Peca | undefined => pecasDoLugar(catalogo(), lugar).find((p) => p.valor === valor);

  /** A peça do botão do pé: a escolhida, ou a que está em uso no primeiro lugar da aba. */
  function pecaDoPe(): Peca | undefined {
    if (selecionada !== null && lugaresDaAba().includes(selecionada.lugar)) return pecaDe(selecionada.lugar, selecionada.valor);
    const lugar = lugaresDaAba()[0];
    return lugar === undefined ? undefined : pecaDe(lugar, valorEmUso(lugar, atual));
  }

  function desfazerProva(): void {
    prova = atual; selecionada = null; confirmando = false;
    vestirProva();
  }

  function provar(lugar: LugarDeEnfeite, valor: string): void {
    selecionada = { lugar, valor };
    confirmando = false; desfazer = null; recado = "";
    prova = comPeca(prova, lugar, valor);
    vestirProva();
    desenhar();
  }

  /** Grava o que mudou entre `antes` e `alvo`: o visual no fichário, o estilo no nome. Nulo = deu certo. */
  async function gravar(alvo: Vestimenta, antes: Vestimenta): Promise<string | null> {
    const d = desfazerDe(antes, alvo);
    if (d === null) return null;
    if (d.visual !== null) { const e = await opcoes.definirVisual(alvo.visual); if (e !== null) return e; }
    if (d.nome !== null) { const e = await opcoes.agir(acaoDoNome(alvo.nome)); if (e !== null) return e; }
    return null;
  }

  function reler(): void {
    dados = opcoes.dados();
    const novo: Vestimenta = { visual: dados.visual, nome: dados.atelie.nome };
    prova = levarAProva(prova, atual, novo); // só o que está em prova continua; o resto acompanha o que veio
    atual = novo;
  }

  /** `manterProva`: a gravação não é da prova (cor, nome, letra): o que está em prova continua em prova. */
  async function aplicar(alvo: Vestimenta, mensagem: string, manterProva = false): Promise<boolean> {
    const antes = atual;
    const e = await gravar(alvo, antes);
    if (encerrado) return false;
    if (e !== null) { recado = e; recadoDeErro = true; anunciar(e); desfazerProva(); return false; }
    reler();
    const provada = manterProva ? levarAProva(prova, antes, alvo) : alvo;
    atual = alvo; // o que se mostra é o que foi aceito, mesmo antes de a próxima leitura chegar
    prova = provada; desfazer = desfazerDe(antes, alvo) ?? desfazer; // o segundo clique no mesmo botão não grava nada e não apaga o Desfazer
    vestirProva();
    recado = mensagem; recadoDeErro = false; anunciar(mensagem);
    return true;
  }

  /** Põe a gravação na fila (cada uma calcula o que mandar na sua vez, sobre o que a anterior deixou). */
  function naVez(acao: () => Promise<unknown>): Promise<void> {
    naFila++; ocupado = true;
    fila = fila.then(async () => { if (!encerrado) await acao(); }).catch(() => undefined).then(() => {
      naFila--; ocupado = naFila > 0;
      if (!encerrado) desenhar();
    });
    return fila;
  }

  /** O que vai junto com a peça do botão: tudo o que estava em prova no clique e a pessoa tem (o que não tem volta ao que estava em uso). */
  function comAProva(p: Peca): () => Vestimenta {
    const provada = prova, antes = atual;
    return () => comPeca(levarAProva(provada, antes, atual, (lugar, valor) => temAPeca(catalogo(), lugar, valor)), p.lugar, p.valor);
  }

  function usar(p: Peca): void {
    const alvo = comAProva(p);
    void naVez(() => aplicar(alvo(), `${p.nome} em uso.`));
  }

  function costurar(p: Peca): void {
    if (costurandoAgora) return;
    if (!confirmando) { confirmando = true; desenhar(); pe.querySelector<HTMLElement>("[data-foco='pe-acao']")?.focus(); return; }
    costurandoAgora = true; confirmando = false;
    const alvo = comAProva(p);
    let costurou = false;
    void naVez(async () => {
      const e = await opcoes.agir({ acao: "costurar", item: p.id });
      if (encerrado) return;
      if (e !== null) { recado = e; recadoDeErro = true; anunciar(e); return; }
      reler();
      tocar("moldura");
      await aplicar(alvo(), `${p.nome} costurado e em uso.`);
      costurou = true;
    }).then(() => {
      costurandoAgora = false;
      if (!encerrado && costurou && !opcoes.leve()) { costurando = { id: p.id, desde: performance.now() }; darOPesponto(); }
    });
    desenhar();
  }

  /** A grade é refeita a cada aviso do armazém: o pesponto em andamento volta de onde estava. */
  function darOPesponto(): void {
    if (costurando === null) return;
    const passou = performance.now() - costurando.desde;
    if (passou >= 1000) { costurando = null; return; }
    const amostra = corpo.querySelector<HTMLElement>(`[data-peca="${CSS.escape(costurando.id)}"] .atl-amostra`);
    if (amostra !== null) pesponto(amostra, passou);
  }

  let desfazendo = false; // um Desfazer por vez
  function desfazerUltima(): void {
    const d = desfazer;
    if (d === null || desfazendo) return;
    desfazendo = true;
    void naVez(async () => { if (await aplicar({ visual: d.visual ?? atual.visual, nome: d.nome ?? atual.nome }, "Voltou como estava.")) desfazer = null; }).then(() => { desfazendo = false; });
  }

  // ---------------------------------------------------------------- as amostras (de verdade): as mesmas do embrulho (amostraDaPeca)

  const amostraDe = (lugar: LugarDeEnfeite, valor: string): HTMLElement => amostraDaPeca(lugar, valor, { pessoa: dados.pessoa, carta: dados.carta, cor: prova.visual.cor });
  const nomeNaAmostra = (estilo: EstiloDoNome, tamanho: "lista" | "cartao" | "grande", vivo = false): HTMLElement => nomeDaPessoa(dados.pessoa, estilo, tamanho, vivo);
  const amostra = (p: Peca): HTMLElement => amostraDe(p.lugar, p.valor);

  // ---------------------------------------------------------------- a grade

  function linhaDaPeca(p: Peca, estado: ReturnType<typeof estadoDaPeca>): HTMLElement {
    const l = el("span", "atl-caminho");
    if (estado === "uso") { l.classList.add("uso"); l.append(icone("ok"), el("span", "", "Em uso")); return l; }
    const c = caminhoDaPeca(p, dados.nomeDaInsignia);
    if (c !== null) { if (c.retalho) l.append(iconeDeRetalho()); l.append(el("span", "", c.texto)); }
    return l;
  }

  function grade(lugar: LugarDeEnfeite, idDoTitulo: string): HTMLElement {
    const pecas = pecasDoLugar(catalogo(), lugar);
    const novos = novidades(dados.atelie).ids;
    const marcada = prova === atual && selecionada?.lugar !== lugar ? valorEmUso(lugar, atual) : valorEmUso(lugar, prova);
    const g = com(el("div", `atl-grade lugar-${lugar}`), { role: "radiogroup", "aria-labelledby": idDoTitulo });
    for (const p of pecas) {
      const estado = estadoDaPeca(p, atual);
      const marcado = p.valor === marcada;
      const novo = novos.has(p.id);
      const caminho = caminhoDaPeca(p, dados.nomeDaInsignia);
      const rotulo = [p.nome, p.raridade === "comum" ? "" : p.raridade, estado === "uso" ? "em uso" : caminho === null ? "" : caminho.retalho ? fraseDosRetalhos(Number(caminho.texto)) : caminho.texto, novo ? "novo" : ""].filter((x) => x !== "").join(", ");
      const b = com(el("button", `atl-peca anima-nome est-${estado}`), {
        type: "button", role: "radio", "aria-checked": String(marcado), "aria-label": rotulo, "data-peca": p.id, "data-foco": p.id, "data-raridade": p.raridade,
      });
      b.tabIndex = marcado ? 0 : -1;
      b.append(amostra(p), el("span", "atl-pe-peca", undefined, [el("span", "atl-rotulo", p.nome), linhaDaPeca(p, estado)]));
      if (novo) b.append(el("span", "atl-novo", "Novo"));
      b.addEventListener("click", () => provar(lugar, p.valor));
      b.addEventListener("keydown", (e) => {
        const itens = [...g.querySelectorAll<HTMLButtonElement>("[role=radio]")];
        const k = itens.indexOf(b);
        const colunas = itens.filter((n) => n.offsetTop === itens[0]!.offsetTop).length;
        const dest = destinoNaGrade(e.key, k, itens.length, colunas);
        if (dest === null) return;
        e.preventDefault(); e.stopPropagation();
        const alvo = pecas[dest]!;
        provar(lugar, alvo.valor);
        corpo.querySelector<HTMLElement>(`[data-foco="${alvo.id}"]`)?.focus();
      });
      g.append(b);
    }
    if (pecas.length > 0 && !pecas.some((p) => p.valor === marcada)) g.querySelector<HTMLElement>("[role=radio]")!.tabIndex = 0;
    return g;
  }

  function secao(titulo: string, ...filhos: Node[]): HTMLElement {
    return el("section", "atl-secao", undefined, [el("h4", "atl-subtitulo", titulo), ...filhos]);
  }

  // ---------------------------------------------------------------- a aba Capa: cor, nome e letra da etiqueta

  /** `mudar` recebe o visual gravado NA VEZ dele: a cor clicada enquanto o nome grava não apaga o nome. */
  function gravarVisual(mudar: (v: VisualDoAtelie) => VisualDoAtelie, mensagem: string): Promise<void> {
    return naVez(() => aplicar({ visual: mudar(atual.visual), nome: atual.nome }, mensagem, true));
  }

  function cores(): HTMLElement {
    const g = com(el("div", "atl-cores"), { role: "radiogroup", "aria-label": "Cor da capa" });
    const todas: { id: string | undefined; nome: string; base: string; claro: string }[] = [{ id: undefined, nome: "Do tema", base: "var(--barra-fundo)", claro: "var(--barra-realce)" }, ...CORES];
    todas.forEach((c) => {
      const marcado = (atual.visual.cor ?? undefined) === c.id;
      const b = com(el("button", "atl-cor"), { type: "button", role: "radio", "aria-checked": String(marcado), "aria-label": c.nome, title: c.nome, "data-foco": `cor-${c.id ?? "tema"}` });
      b.style.setProperty("--c", c.base); b.style.setProperty("--c2", c.claro);
      b.tabIndex = marcado ? 0 : -1;
      const escolher = (): void => {
        void gravarVisual((de) => (c.id === undefined ? (({ cor: _c, ...resto }) => resto)(de) : { ...de, cor: c.id }), `Cor ${c.nome.toLowerCase()}.`);
      };
      b.addEventListener("click", escolher);
      b.addEventListener("keydown", (e) => {
        const itens = [...g.querySelectorAll<HTMLButtonElement>("[role=radio]")];
        const dest = destinoNaGrade(e.key, itens.indexOf(b), itens.length, itens.length);
        if (dest === null) return;
        e.preventDefault(); e.stopPropagation();
        itens[dest]!.click();
      });
      g.append(b);
    });
    return g;
  }

  // O campo é um nó só a vida toda do painel: redesenhar não o recria (o cursor fica) e só grava Enter ou a pessoa sair dele (o `change` de um campo removido gravava o nome pela metade).
  let campoDoNome: { readonly secao: HTMLElement; readonly entrada: HTMLInputElement; conferir(): ReturnType<typeof normalizarNome> } | null = null;
  function criarCampoDoNome(): NonNullable<typeof campoDoNome> {
    const id = "atl-nome-fichario";
    const entrada = com(el("input", "atl-entrada"), { type: "text", id, maxlength: "48", autocomplete: "off", spellcheck: "false", placeholder: "Sem nome", "data-foco": "nome-fichario" });
    const contador = el("span", "atl-contador");
    const erro = com(el("p", "atl-erro"), { role: "alert" });
    const conferir = (): ReturnType<typeof normalizarNome> => {
      const r = normalizarNome(entrada.value);
      erro.textContent = r.ok ? "" : r.motivo;
      entrada.setAttribute("aria-invalid", String(!r.ok));
      contador.textContent = contadorDoNome(entrada.value, NOME_MAXIMO) ?? "";
      return r;
    };
    const salvar = (): void => {
      if (rascunhoDoNome === null) return;
      const r = conferir();
      if (!r.ok) return;
      const escrito = entrada.value;
      const soltar = (): void => { if (rascunhoDoNome === escrito) rascunhoDoNome = null; }; // o que se digitou depois continua rascunho
      if (naFila === 0 && (r.nome ?? "") === (atual.visual.nome ?? "")) { soltar(); return; }
      void naVez(async () => {
        if ((r.nome ?? "") !== (atual.visual.nome ?? "")) await aplicar({ visual: r.nome === null ? (({ nome: _n, ...resto }) => resto)(atual.visual) : { ...atual.visual, nome: r.nome }, nome: atual.nome }, r.nome === null ? "Fichário sem nome." : "Nome na capa.", true);
        soltar();
        if (!encerrado) vestirProva();
      });
    };
    entrada.addEventListener("input", () => { rascunhoDoNome = entrada.value; if (conferir().ok) vestirProva(); });
    // depois da microtarefa dá para saber se o campo saiu do foco porque foi removido; com o foco ainda nele, foi a janela que perdeu o foco
    entrada.addEventListener("blur", () => queueMicrotask(() => { if (!encerrado && entrada.isConnected && document.activeElement !== entrada) salvar(); }));
    entrada.addEventListener("keydown", (e) => { if (e.key === "Enter") { e.preventDefault(); salvar(); } });
    const caixa = el("div", "atl-campo", undefined, [entrada, contador]);
    const rotulo = com(el("label", "atl-subtitulo", "Nome na capa"), { for: id });
    return { secao: el("section", "atl-secao", undefined, [rotulo, caixa, erro]), entrada, conferir };
  }
  function nomeDoFichario(): HTMLElement {
    const c = (campoDoNome ??= criarCampoDoNome());
    if (rascunhoDoNome === null && c.entrada.value !== (atual.visual.nome ?? "")) c.entrada.value = atual.visual.nome ?? "";
    c.conferir();
    return c.secao;
  }

  /** Põe o conteúdo da aba sem tirar do lugar o campo do nome (tirar um campo focado o desfoca). */
  function reporNoCorpo(filhos: readonly Node[]): void {
    const fixo = campoDoNome?.secao;
    const k = fixo === undefined ? -1 : filhos.indexOf(fixo);
    if (fixo === undefined || k < 0 || fixo.parentNode !== corpo) { corpo.replaceChildren(...filhos); return; }
    for (const n of [...corpo.childNodes]) if (n !== fixo) n.remove();
    fixo.before(...filhos.slice(0, k));
    fixo.after(...filhos.slice(k + 1));
  }

  function letraDaEtiqueta(): HTMLElement | null {
    const fontes = pecasDoLugar(catalogo(), "fonte").filter((p) => p.tem);
    if (fontes.length < 2) return null;
    const emUso = atual.visual.fonte ?? PADRAO.fonte;
    const g = com(el("div", "atl-fichas"), { role: "radiogroup", "aria-label": "Letra da etiqueta" });
    for (const f of fontes) {
      const marcado = f.valor === emUso;
      const b = com(el("button", "atl-ficha"), { type: "button", role: "radio", "aria-checked": String(marcado), "aria-label": `Letra ${f.nome}`, "data-foco": `etiqueta-${f.valor}` });
      b.append(nomeEnfeitado(f.nome, { fonte: f.valor }, { tamanho: "lista" }));
      b.tabIndex = marcado ? 0 : -1;
      b.addEventListener("click", () => {
        void gravarVisual((de) => (f.valor === PADRAO.fonte ? (({ fonte: _f, ...resto }) => resto)(de) : { ...de, fonte: f.valor }), `Letra ${f.nome}.`);
      });
      b.addEventListener("keydown", (e) => {
        const itens = [...g.querySelectorAll<HTMLButtonElement>("[role=radio]")];
        const dest = destinoNaGrade(e.key, itens.indexOf(b), itens.length, itens.length);
        if (dest === null) return;
        e.preventDefault(); e.stopPropagation();
        itens[dest]!.click();
      });
      g.append(b);
    }
    return secao("Letra da etiqueta", g);
  }

  // ---------------------------------------------------------------- a aba Nome

  function previaDoNome(): HTMLElement {
    const p = dados.pessoa;
    const estilo = prova.nome;
    const avatar = (): HTMLElement => {
      if (p.avatar !== null && p.avatar.startsWith("data:")) { const i = el("img", "atl-avatar"); i.alt = ""; i.src = p.avatar; return i; }
      return el("span", "atl-avatar inicial", [...p.apelido][0] ?? "?");
    };
    const insignia = (): HTMLElement | null => { if (p.insignia === null || !p.insignia.startsWith("data:")) return null; const i = el("img", "atl-insignia"); i.alt = ""; i.src = p.insignia; return i; };
    const comPlacaEm = (no: HTMLElement, vivo: boolean): HTMLElement => { const placa = placaDoNome(estilo.placa ?? PADRAO.placa, { vivo }); if (placa !== null) { no.classList.add("com-placa"); no.prepend(placa); } return no; };
    const linha = comPlacaEm(el("div", "atl-linha anima-nome", undefined, [avatar(), nomeNaAmostra(estilo, "lista"), ...[insignia()].filter((x): x is HTMLElement => x !== null)]), false);
    const cartao = comPlacaEm(el("div", "atl-cartao", undefined, [avatar(), nomeNaAmostra(estilo, "grande", true), ...[insignia()].filter((x): x is HTMLElement => x !== null)]), true);
    return com(el("div", "atl-previa", undefined, [linha, cartao, el("p", "atl-legenda", "É assim que os amigos veem")]), { "aria-label": "Prévia do seu nome", role: "img" });
  }

  // ---------------------------------------------------------------- a aba Conjuntos

  function cartaoDoConjunto(plano: PlanoDeConjunto): HTMLElement {
    const c = plano.conjunto;
    const capa = c.pecas.capa;
    const miniaturas = el("span", "atl-conj-pecas");
    for (const p of plano.pecas) {
      const m = el("span", `atl-conj-peca${p.tem ? "" : " falta"}`, undefined, [amostraDe(p.lugar, p.valor)]);
      m.title = `${TITULO_DO_LUGAR[p.lugar]}: ${NOMES[`${p.lugar}-${p.valor}`]}${p.tem ? "" : " (falta)"}`;
      miniaturas.append(m);
    }
    const provarTudo = com(el("button", "atl-conj-provar"), { type: "button", "aria-label": `Provar ${c.nome}`, "data-foco": `provar-${c.id}` });
    if (capa !== undefined) { const img = el("img", "atl-conj-capa"); img.alt = ""; img.loading = "lazy"; img.src = `/enfeites/capa-${capa}.webp`; provarTudo.append(img); }
    provarTudo.addEventListener("click", () => {
      let v = atual;
      for (const p of plano.pecas) v = comPeca(v, p.lugar, p.valor);
      prova = v; selecionada = null; desfazer = null; vestirProva(); desenhar();
    });
    const vestir = com(el("button", "botao primario atl-conj-vestir", "Vestir"), { type: "button", "data-foco": `vestir-${c.id}` });
    vestir.disabled = plano.tem === 0 || !plano.muda || ocupado;
    if (plano.tem === 0) vestir.title = "Você ainda não tem nenhuma peça deste conjunto.";
    vestir.addEventListener("click", () => {
      void naVez(() => aplicar(planoDoConjunto(c, catalogo(), atual).alvo, `Conjunto ${c.nome} vestido.`)); // o plano é o da vez, sobre o que já foi gravado
    });
    const completo = plano.tem === plano.total;
    return el("article", `atl-conj${completo ? " completo" : ""}`, undefined, [
      provarTudo,
      el("div", "atl-conj-meio", undefined, [el("div", "atl-conj-titulo", undefined, [el("h4", "atl-subtitulo", c.nome), el("span", "atl-conj-conta", `${plano.tem} de ${plano.total}`)]), miniaturas]),
      vestir,
    ]);
  }

  // ---------------------------------------------------------------- o pé

  function desenharPe(): void {
    const filhos: Node[] = [];
    const p = aba === "conjuntos" ? undefined : pecaDoPe();
    const info = el("div", "atl-pe-info");
    if (desfazer !== null && recado !== "") {
      const d = com(el("button", "atl-desfazer", "Desfazer"), { type: "button", "data-foco": "desfazer" });
      d.addEventListener("click", () => desfazerUltima());
      info.append(el("span", "atl-recado", recado), d);
    } else if (recado !== "") info.append(el("span", recadoDeErro ? "atl-recado erro" : "atl-recado", recado));
    const a = p === undefined ? undefined : acaoDaPeca(p, atual, dados.atelie.retalhos, dados.nomeDaInsignia);
    // a peça que não se compra não tem botão: o rodapé diz como ela chega
    if (p !== undefined && recado === "") info.append(el("strong", "atl-pe-nome", p.nome), a?.tipo === "caminho" ? el("span", "atl-pe-como", fraseDeComoGanhar(p.ganho, dados.nomeDaInsignia)) : el("span", "atl-pe-lugar", TITULO_DO_LUGAR[p.lugar]));
    filhos.push(info);
    if (p !== undefined && a !== undefined && a.tipo !== "caminho") {
      const b = com(el("button", "botao primario atl-acao"), { type: "button", "data-foco": "pe-acao" });
      if (a.tipo === "usar") { b.textContent = "Usar"; b.addEventListener("click", () => usar(p)); }
      else if (a.tipo === "emUso") { b.textContent = "Em uso"; b.disabled = true; }
      else if (a.tipo === "costurar") {
        if (confirmando) { b.textContent = "Confirmar"; b.classList.add("confirmar"); b.setAttribute("aria-label", `Confirmar: costurar ${p.nome} por ${fraseDosRetalhos(a.preco)}`); }
        else { b.append(el("span", "", "Costurar ·"), el("span", "atl-preco", String(a.preco)), iconeDeRetalho()); b.setAttribute("aria-label", `Costurar ${p.nome} por ${fraseDosRetalhos(a.preco)}`); }
        b.addEventListener("click", () => costurar(p));
      } else { b.textContent = fraseDosFaltantes(a.quanto); b.disabled = true; b.title = `Custa ${fraseDosRetalhos(a.preco)}. ${DICA_DOS_RETALHOS}`; }
      if (ocupado) b.disabled = true;
      filhos.push(b);
    }
    pe.replaceChildren(...filhos);
    pe.hidden = p === undefined && recado === "";
  }

  // ---------------------------------------------------------------- o desenho

  const fechar = com(el("button", "botao atl-fechar", undefined, [icone("falha")]), { type: "button", "aria-label": "Fechar o Ateliê (Esc)", title: "Fechar", "data-foco": "atl-fechar" });
  fechar.addEventListener("click", () => sair());
  const saldo = com(el("span", "atl-saldo", undefined, [iconeDeRetalho(), saldoTexto]), { title: DICA_DOS_RETALHOS });
  const ajuda = botaoDoGuia("atl-ajuda", "atl-ajuda");
  ajuda.addEventListener("click", () => {
    opcoes.guia?.({ dono: raiz, voltar: () => ajuda });
    ajuda.removeAttribute("data-novo");
  });
  topo.append(el("h3", "atl-titulo", "Ateliê"), ...(opcoes.guia === undefined ? [] : [ajuda]), saldo, fechar);

  function sair(): void { desfazerProva(); opcoes.aoFechar(); }

  function desenharAbas(): void {
    const nov = novidades(dados.atelie).porAba;
    abas.replaceChildren(...ABAS.map((a) => {
      const on = a.id === aba;
      const ic = a.id === "capa" ? icone("fecharLivro") : a.id === "bolso" ? icone("insignias") : a.id === "pingente" ? icone("coracao") : a.id === "nome" ? icone("pessoa") : icone("estrela");
      const b = com(el("button", "atl-aba", undefined, [ic, el("span", "", a.nome)]), { type: "button", role: "tab", "aria-selected": String(on), "aria-controls": "atl-corpo", "data-foco": `aba-${a.id}`, ...(nov.has(a.id) ? { "data-novo": "1", "aria-label": `${a.nome}, novidade` } : {}) });
      b.tabIndex = on ? 0 : -1;
      b.addEventListener("click", () => trocarDeAba(a.id));
      b.addEventListener("keydown", (e) => {
        const dest = destinoNaGrade(e.key, ABAS.findIndex((x) => x.id === a.id), ABAS.length, ABAS.length);
        if (dest === null) return;
        e.preventDefault(); e.stopPropagation();
        trocarDeAba(ABAS[dest]!.id);
        abas.querySelector<HTMLElement>(`[data-foco="aba-${ABAS[dest]!.id}"]`)?.focus();
      });
      return b;
    }));
  }

  function trocarDeAba(nova: AbaDoAtelie): void {
    if (aba === nova) return;
    aba = nova; confirmando = false; recado = ""; desfazer = null; selecionada = null;
    corpo.scrollTop = 0;
    desenhar();
    // o painel responde neste quadro; o fichário se mexe depois de ele pintar
    requestAnimationFrame(() => window.setTimeout(() => { if (!encerrado && aba === nova) opcoes.aoMudarDeAba?.(nova); }, 0));
  }

  function desenhar(): void {
    if (encerrado) return;
    if (apertando) { redesenharDepois = true; return; }
    const foco = (document.activeElement as HTMLElement | null)?.dataset["foco"];
    const dentro = raiz.contains(document.activeElement);
    const rolagem = corpo.scrollTop;
    saldoTexto.textContent = String(dados.atelie.retalhos);
    ajuda.toggleAttribute("data-novo", opcoes.guiaVisto?.() === false);
    saldo.setAttribute("aria-label", fraseDosRetalhos(dados.atelie.retalhos));
    desenharAbas();
    const filhos: Node[] = [];
    if (aba === "conjuntos") {
      const planos = planosDosConjuntos(catalogo(), atual);
      filhos.push(el("div", "atl-conjuntos", undefined, planos.map(cartaoDoConjunto)));
      if (planos.length === 0) filhos.push(el("p", "atl-vazio", `Ainda não há conjuntos (${CONJUNTOS.length}).`));
    } else {
      if (aba === "nome") filhos.push(previaDoNome());
      for (const lugar of lugaresDaAba()) {
        const id = `atl-t-${lugar}`;
        const titulo = com(el("h4", "atl-subtitulo", TITULO_DO_LUGAR[lugar]), { id });
        if (lugaresDaAba().length === 1) titulo.classList.add("so-leitor");
        filhos.push(el("section", "atl-secao", undefined, [titulo, grade(lugar, id)]));
        if (lugar === "capa") {
          if (CAPAS_COM_COR.includes(valorEmUso("capa", prova))) filhos.push(secao("Cor", cores()));
          filhos.push(nomeDoFichario());
          const letra = letraDaEtiqueta();
          if (letra !== null) filhos.push(letra);
        }
      }
    }
    reporNoCorpo(filhos);
    corpo.setAttribute("aria-label", ABAS.find((a) => a.id === aba)!.nome);
    corpo.scrollTop = rolagem;
    darOPesponto();
    desenharPe();
    if (dentro && foco !== undefined) raiz.querySelector<HTMLElement>(`[data-foco="${CSS.escape(foco)}"]`)?.focus();
  }

  // Esc: a confirmação, depois a prova, depois a tela. Setas e roda não viram a página do fichário por baixo.
  const esc = (e: KeyboardEvent): void => {
    if (e.key !== "Escape" || e.defaultPrevented || guiaAberto() || !raiz.isConnected || raiz.getClientRects().length === 0) return; // com o guia na frente o Esc é dele
    e.preventDefault(); e.stopPropagation();
    const campo = campoDoNome?.entrada;
    if (campo !== undefined && document.activeElement === campo && rascunhoDoNome !== null && rascunhoDoNome !== (atual.visual.nome ?? "")) { // o primeiro Esc descarta o que se digitou
      rascunhoDoNome = null; campo.value = atual.visual.nome ?? ""; campoDoNome!.conferir(); vestirProva(); return;
    }
    if (confirmando) { confirmando = false; desenhar(); return; }
    if (!mesmaVestimenta(prova, atual)) { desfazerProva(); recado = ""; desenhar(); return; }
    sair();
  };
  window.addEventListener("keydown", esc, true);
  // o aperto segura o redesenho; o clique o solta antes de o botão responder, e sem clique (soltou fora) o fim do gesto o faz
  const soltar = (): void => { apertando = false; if (redesenharDepois) { redesenharDepois = false; desenhar(); } };
  const soltarDepois = (): void => { window.setTimeout(soltar, 0); };
  raiz.addEventListener("pointerdown", () => { apertando = true; }, true);
  raiz.addEventListener("click", () => { apertando = false; }, true);
  window.addEventListener("pointerup", soltarDepois, true);
  window.addEventListener("pointercancel", soltarDepois, true);
  raiz.addEventListener("keydown", (e) => { if (["ArrowLeft", "ArrowRight", "ArrowUp", "ArrowDown", "PageUp", "PageDown", "Home", "End"].includes(e.key)) e.stopPropagation(); });
  raiz.addEventListener("wheel", (e) => e.stopPropagation(), { passive: true });

  desenhar();

  return {
    elemento: raiz,
    atualizar() { if (encerrado) return; reler(); vestirProva(); desenhar(); },
    desmontar() { if (encerrado) return; fecharGuiaDoAtelie(raiz); desfazerProva(); encerrado = true; window.removeEventListener("keydown", esc, true); window.removeEventListener("pointerup", soltarDepois, true); window.removeEventListener("pointercancel", soltarDepois, true); raiz.remove(); },
  };
}

/** O que o fichário sabe e o armazém não: a amostra (a carta assada, se já houver), os nomes conhecidos e a saída. */
export interface LigacaoDoAtelie {
  /** A aba em que ele abre; ausente = a Capa. */
  readonly aba?: AbaDoAtelie;
  vestir(visual: VisualDoAtelie, provar: boolean): void;
  mudo(): boolean;
  leve(): boolean;
  aoFechar(): void;
  /** A carta de amostra do bolso; ausente = a da insígnia em uso (só o rosto). */
  carta?(): CartaDeAmostra | null;
  /** O "?": abre o guia por cima de tudo (quem faz as imagens das insígnias é o fichário). */
  guia?(de: { readonly dono: Element; voltar(): HTMLElement | null }): void;
  guiaVisto?(): boolean;
  aoMudarDeAba?(aba: AbaDoAtelie): void;
  /** Nome de insígnia que a pessoa já conhece além das que tem (as que faltam e já têm nome no fichário). */
  nomeDaInsignia?(id: string): string | null;
}

/** A imagem parada que o fichário já assou desta carta, se está à vista (senão o rosto pequeno). */
const imagemAssada = (id: string): string | null => (typeof document === "undefined" ? null : (document.querySelector<HTMLImageElement>(`img[data-carta="${CSS.escape(id)}"][src]`)?.src ?? null));

/** Os dados do perfil próprio no formato do Ateliê; nulo = sem Ateliê (servidor antigo ou conta sem a chave). */
export function dadosDoArmazem(armazem: ArmazemDoPerfil, l: Pick<LigacaoDoAtelie, "carta" | "nomeDaInsignia">): DadosDoAtelie | null {
  const p = armazem.estado().proprio;
  if (p === null || p.atelie === undefined) return null;
  const emUso = p.insignias.find((i) => i.id === p.eu.insignia);
  const amostra = emUso ?? p.insignias[0];
  return {
    atelie: p.atelie,
    visual: p.visual ?? {},
    pessoa: { apelido: p.eu.apelido, avatar: p.eu.avatar, insignia: emUso?.arte ?? null, ...(p.eu.cor === null ? {} : { corClasse: p.eu.cor }) },
    carta: l.carta?.() ?? (amostra === undefined ? null : { id: amostra.id, arte: amostra.arte, url: imagemAssada(amostra.id) }),
    nomeDaInsignia: (id) => p.insignias.find((i) => i.id === id)?.nome ?? l.nomeDaInsignia?.(id) ?? null,
  };
}

/** O Ateliê ligado ao armazém do perfil (uma fonte só). Nulo se esta conta não tem o Ateliê: quem chama nem mostra a entrada. */
export function atelieDoArmazem(armazem: ArmazemDoPerfil, l: LigacaoDoAtelie): Atelie | null {
  let ultimos = dadosDoArmazem(armazem, l);
  if (ultimos === null || !armazem.podeAtelie()) return null;
  const falha = (ok: boolean): string | null => (ok ? null : (armazem.estado().erro || "Não consegui agora. Tente de novo."));
  let soltar = (): void => {};
  const atelie = criarAtelie({
    dados: () => (ultimos = dadosDoArmazem(armazem, l) ?? ultimos!),
    agir: (acao) => armazem.atelie(acao).then(falha),
    definirVisual: (v) => armazem.personalizar(v as Parameters<ArmazemDoPerfil["personalizar"]>[0]).then(falha),
    ...(l.aba === undefined ? {} : { aba: l.aba }), vestir: l.vestir, ...(l.aoMudarDeAba === undefined ? {} : { aoMudarDeAba: l.aoMudarDeAba }), ...(l.guia === undefined ? {} : { guia: l.guia }), ...(l.guiaVisto === undefined ? {} : { guiaVisto: l.guiaVisto }), mudo: l.mudo, leve: l.leve,
    aoFechar: () => { soltar(); l.aoFechar(); },
  });
  soltar = armazem.aoMudar(() => atelie.atualizar());
  l.aoMudarDeAba?.(l.aba ?? "capa");
  return { elemento: atelie.elemento, atualizar: atelie.atualizar, desmontar: () => { soltar(); atelie.desmontar(); } };
}

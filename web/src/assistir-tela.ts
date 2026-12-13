// Desenho da página de assistir (plano 045, B5b). Não decide nada: quem manda é `assistir-principal.ts`.
// Nomes e textos vêm de outras pessoas e entram sempre como texto (`el`), nunca como HTML.

import { com, el } from "./dom";

export interface LiveNaLista { readonly conta: string; readonly apelido: string; readonly sala: string; readonly detalhe: string; readonly proto?: number | undefined }
export interface BotaoDaTela { readonly rotulo: string; readonly aoClicar: () => void }
/** `aoMudar` só avisa o que a pessoa mexeu; `volume` vem ausente quando só o mudo mudou. */
export interface SomDoPalco { readonly volume: number; readonly mudo: boolean; readonly aoMudar: (mudanca: { readonly volume?: number; readonly mudo: boolean }) => void }
export interface PalcoNaTela { readonly titulo: string; readonly situacao: string; readonly midia: MediaStream | null; readonly botao: BotaoDaTela; readonly som: SomDoPalco }
export interface ConviteNaTela { readonly preenchido: string; readonly aoEnviar: (texto: string) => void }
export interface GrupoNaTela { readonly id: string; readonly nome: string }

export interface TelaDeAssistir {
  /** Texto vazio esconde o aviso. */
  aviso(texto: string, botao?: BotaoDaTela): void;
  grupos(grupos: readonly GrupoNaTela[], atual: string, aoEscolher: (id: string) => void): void;
  /** `null` esconde a lista (fora da sala). */
  lives(lives: readonly LiveNaLista[] | null, aoAssistir: (live: LiveNaLista) => void): void;
  /** `null` fecha o vídeo. */
  palco(palco: PalcoNaTela | null): void;
  /** O campo para colar um convite; `null` o esconde. */
  convite(convite: ConviteNaTela | null): void;
  /** O botão de sair da conta; `null` o esconde (ainda sem sessão). */
  sair(aoClicar: (() => void) | null): void;
}

function botao(b: BotaoDaTela, classe = "botao"): HTMLButtonElement {
  const no = com(el("button", classe, b.rotulo), { type: "button" });
  no.addEventListener("click", b.aoClicar);
  return no;
}

function linhaDaLive(live: LiveNaLista, aoAssistir: (live: LiveNaLista) => void): HTMLElement {
  const quem = el("div", "assistir-quem", undefined, [el("strong", "t-corpo", live.apelido), el("span", "t-apoio", live.detalhe)]);
  const assistir = botao({ rotulo: "Assistir", aoClicar: () => aoAssistir(live) }, "botao grande primario");
  com(assistir, { "aria-label": `Assistir ${live.apelido}` });
  return el("li", "cartao assistir-linha", undefined, [quem, assistir]);
}

function desenharAviso(area: HTMLElement, texto: string, acao?: BotaoDaTela): void {
  area.hidden = texto === "";
  area.replaceChildren(el("span", "t-corpo", texto), ...(acao ? [botao(acao)] : []));
}

function desenharGrupos(area: HTMLElement, grupos: readonly GrupoNaTela[], atual: string, aoEscolher: (id: string) => void): void {
  area.hidden = grupos.length < 2;
  area.replaceChildren(...grupos.map((g) => {
    const no = botao({ rotulo: g.nome || g.id, aoClicar: () => aoEscolher(g.id) }, "segmento");
    return com(no, { role: "radio", "aria-checked": String(g.id === atual) });
  }));
}

function criarDesenhoDoConvite(area: HTMLElement): TelaDeAssistir["convite"] {
  const campo = com(el("input", "campo"), { type: "text", id: "convite", autocomplete: "off", spellcheck: "false", autocapitalize: "characters" });
  const rotulo = com(el("label", "t-apoio", "Código ou link do convite"), { for: "convite" });
  const enviar = com(el("button", "botao grande primario", "Entrar no grupo"), { type: "submit" });
  const form = el("form", "assistir-convite", undefined, [rotulo, campo, enviar]);
  area.append(form);
  let aoEnviar: (texto: string) => void = () => {};
  form.addEventListener("submit", (ev) => { ev.preventDefault(); aoEnviar(campo.value); });
  return (c) => {
    area.hidden = c === null;
    if (!c) return;
    aoEnviar = c.aoEnviar;
    if (campo.value === "") campo.value = c.preenchido;
  };
}

// a lista chega a cada mudança na sala: só redesenha quando as lives mudam, para o foco do teclado não pular
function criarDesenhoDeLives(area: HTMLElement): TelaDeAssistir["lives"] {
  let anterior = "";
  return (lives, aoAssistir) => {
    area.hidden = lives === null;
    const chave = JSON.stringify(lives);
    if (chave === anterior) return;
    anterior = chave;
    if (!lives?.length) return area.replaceChildren(el("li", "t-apoio", "Ninguém está transmitindo agora."));
    area.replaceChildren(...lives.map((l) => linhaDaLive(l, aoAssistir)));
  };
}

// Aplica o som guardado só quando a live começa, para não desfazer o ajuste feito no meio dela. O `volumechange` também dispara para o que a própria
// página aplica; comparar com o último valor evita gravar isso como escolha da pessoa (e o volume de um amigo virar o padrão de todos).
function criarControleDeSom(video: HTMLVideoElement): (som: SomDoPalco) => void {
  let dono: SomDoPalco | null = null, volume = 100, mudo = false;
  const lido = (): number => Math.round(video.volume * 100);
  video.addEventListener("volumechange", () => {
    if (!dono || (lido() === volume && video.muted === mudo)) return;
    const novo = lido() === volume ? {} : { volume: lido() };
    volume = lido();
    mudo = video.muted;
    dono.aoMudar({ ...novo, mudo });
  });
  return (som) => {
    dono = som;
    video.volume = som.volume / 100;
    video.muted = som.mudo;
    volume = lido(); // há navegador que não deixa mudar o volume (iPhone): vale o que ficou
    mudo = video.muted;
  };
}

function criarDesenhoDoPalco(area: HTMLElement): TelaDeAssistir["palco"] {
  const titulo = el("h2", "t-secao"), situacao = com(el("p", "t-apoio"), { role: "status" }), acoes = el("div", "assistir-linha");
  const video = com(el("video", "assistir-video"), { controls: "", autoplay: "", playsinline: "" });
  area.append(titulo, video, el("div", "assistir-linha", undefined, [situacao, acoes]));
  const aplicarSom = criarControleDeSom(video);
  return (p) => {
    area.hidden = p === null;
    if (video.srcObject !== (p?.midia ?? null)) {
      video.srcObject = p?.midia ?? null;
      if (p?.midia) aplicarSom(p.som);
      // o navegador pode segurar o som até um clique; os controles do vídeo resolvem
      if (p?.midia) video.play().catch(() => { situacao.textContent = "Aperte play no vídeo para começar."; });
    }
    if (!p) return;
    titulo.textContent = p.titulo;
    situacao.textContent = p.situacao;
    video.hidden = p.midia === null;
    acoes.replaceChildren(botao(p.botao));
  };
}

/** Monta a página dentro de `raiz`. Ex.: `montarTelaDeAssistir(document.getElementById("assistir")!)`. */
export function montarTelaDeAssistir(raiz: HTMLElement): TelaDeAssistir {
  const aviso = com(el("div", "aviso-ambar assistir-linha"), { role: "status", hidden: "" });
  const grupos = com(el("div", "segmentos"), { role: "radiogroup", "aria-label": "Grupo", hidden: "" });
  const palco = com(el("section", "assistir-palco"), { hidden: "" });
  const lista = com(el("ul", "assistir-lista"), { hidden: "" });
  const convite = com(el("section", "assistir-palco"), { hidden: "" });
  const sair = com(el("button", "botao", "Sair"), { type: "button", hidden: "" });
  raiz.replaceChildren(el("div", "assistir-linha", undefined, [el("h1", "t-titulo", "Assistir"), sair]), aviso, convite, grupos, palco, lista);
  let aoSair: () => void = () => {};
  sair.addEventListener("click", () => aoSair());
  return {
    convite: criarDesenhoDoConvite(convite),
    sair: (aoClicar) => { sair.hidden = aoClicar === null; aoSair = aoClicar ?? (() => {}); },
    aviso: (texto, acao) => desenharAviso(aviso, texto, acao),
    grupos: (lista, atual, aoEscolher) => desenharGrupos(grupos, lista, atual, aoEscolher),
    lives: criarDesenhoDeLives(lista),
    palco: criarDesenhoDoPalco(palco),
  };
}

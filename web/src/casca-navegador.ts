// A casca do navegador: a barra lateral (com a cara da do app: barra.css) e, ao lado, as mesmas telas do app. Sem a sessão, só a Entrada.
// Dos itens da barra do app ficam os que existem no navegador; no celular ela vira o trilho só com os ícones. A lista de amigos e o cartão do perfil da barra do app não estão aqui.

import "./barra.css";
import "./casca-navegador.css";
import { naVez, type Travas } from "./aba-unica";
import { armazemDoNavegador } from "./armazem-web";
import { capturarTela, podeCapturarTela, type Aparelho } from "./captura-web";
import { abrirImagemDoNavegador, escolherImagem } from "./canvas-web";
import { ehTelaDoNavegador, fotoDaBarra, primeiroPasso, telaDoEndereco, type TelaDoNavegador } from "./casca-navegador-modelo";
import type { Motor, VersaoNovidades } from "./contrato";
import { avisar, perguntar } from "./dialogo";
import { com, el } from "./dom";
import { FRASE_LINK_SEM_LIVE, abrirLiveDoLink } from "./assistir-grade";
import { convitePendente, esquecerConvitePendente, esquecerLinkDaLive, esquecerLivePendente, guardarConviteDoEndereco, guardarLiveDoEndereco, linkDaLivePendente, livePendente } from "./entrada-convite";
import { icone, type NomeDeIcone } from "./icones";
import { FRASE_SO_NO_APP } from "./modulos-web/canal";
import { abrirMenuSuspenso } from "./menu";
import { criarModulosDoNavegador, type ModulosDoNavegador } from "./modulos-web/navegador";
import { fotoVista } from "./modulos-web/visual";
import { criarMotorWeb } from "./motor-web";
import { aquecerWebRtc, criarParAnfitriaoWeb, criarParWeb, servidoresIce } from "./par-web";
import { semSuporte, type Capacidades } from "./player-modelo";
import { preferenciasWeb } from "./preferencias-web";
import { criarTelaDoPalcoWeb } from "./telas/palco-web";
import { criarTelaDeTransmitirWeb } from "./telas/transmitir-web";
import type { SocketDaSala } from "./sala-web";
import { ErroDeSessao } from "./sessao-web";
import { montarTelasDaCasca, type TelasDaCasca } from "./telas-casca";
import { ligarTelemetriaDoNavegador, type DescricaoDoAparelho } from "./telemetria-web";
import type { EstadoDaMinhaConta } from "./perfil-conta-modelo";
import { avatarComMoldura } from "./perfil-pecas";
import { telaPerfilWeb } from "./telas/perfil-web";

const ITENS: readonly { readonly tela: TelaDoNavegador; readonly rotulo: string; readonly icone: NomeDeIcone }[] = [
  { tela: "inicio", rotulo: "Início", icone: "inicio" },
  { tela: "palco", rotulo: "Assistindo", icone: "olho" },
  { tela: "transmitir", rotulo: "Transmitir", icone: "transmitir" },
  { tela: "grupos", rotulo: "Grupos", icone: "grupos" },
  { tela: "perfil", rotulo: "Perfil", icone: "pessoa" },
  { tela: "novidades", rotulo: "Novidades", icone: "novidades" },
  { tela: "configuracoes", rotulo: "Configurações", icone: "engrenagem" },
];

interface Casca {
  readonly modulos: ModulosDoNavegador;
  readonly telas: TelasDaCasca;
  readonly barra: HTMLElement;
  readonly botoes: ReadonlyMap<TelaDoNavegador, HTMLElement>;
}

function itemDaBarra(rotulo: string, nome: NomeDeIcone, aoClicar: () => void): HTMLButtonElement {
  // o nome acessível e a dica valem no trilho do celular, onde o rótulo some
  const botao = com(el("button", "barra-item", undefined, [icone(nome, 22), el("span", "barra-rotulo", rotulo)]), { type: "button", "aria-label": rotulo, title: rotulo });
  botao.addEventListener("click", aoClicar);
  return botao;
}

interface BarraDoNavegador {
  readonly barra: HTMLElement;
  readonly botoes: Map<TelaDoNavegador, HTMLElement>;
  /** O meu nome e a minha foto, no pé. */
  eu(nome: string, foto: string | null): void;
}

function montarBarra(aoIr: (tela: TelaDoNavegador) => void, aoSair: () => void): BarraDoNavegador {
  const botoes = new Map<TelaDoNavegador, HTMLElement>(ITENS.map((i) => [i.tela, itemDaBarra(i.rotulo, i.icone, () => aoIr(i.tela))]));
  const logo = el("span", "barra-logo", undefined, [com(el("span", "barra-logo-img"), { role: "img", "aria-label": "Streemu" })]);
  const eu = com(el("button", "barra-eu"), { type: "button" });
  eu.addEventListener("click", () => aoIr("perfil"));
  const nav = com(el("nav", "barra-itens"), { "aria-label": "Telas" });
  nav.append(...botoes.values(), itemDaBarra("Sair", "linkExterno", aoSair));
  const barra = el("div", "casca-trilho", undefined, [
    com(el("aside", "barra", undefined, [el("div", "barra-topo", undefined, [logo]), nav, el("div", "barra-rodape", undefined, [eu])]), { "aria-label": "Barra lateral" }),
  ]);
  barra.hidden = true;
  const estreita = window.matchMedia("(max-width: 640px), (max-height: 500px) and (pointer: coarse)"); // celular em pé e deitado: a barra aberta tomaria um terço da tela
  const acertar = (): void => { barra.dataset["estado"] = estreita.matches ? "recolhida" : "aberta"; };
  estreita.addEventListener("change", acertar);
  acertar();
  let desenhado = "";
  return {
    barra,
    botoes,
    eu(nome, avatar) {
      const foto = fotoDaBarra(avatar), marca = `${nome}\n${foto ?? ""}`;
      if (marca === desenhado) return; // refazer o <img> a cada aviso faria a foto piscar
      desenhado = marca;
      eu.setAttribute("aria-label", nome === "" ? "Abrir o meu perfil" : `${nome}, abrir o meu perfil`);
      eu.title = nome;
      eu.replaceChildren(
        el("span", "barra-eu-avatar", undefined, [avatarComMoldura({ apelido: nome, avatar: foto, nivel: null }, {}, 36)]),
        el("span", "barra-eu-texto", undefined, [el("span", "barra-amigo-nome", nome)]),
      );
    },
  };
}

/** Mostra a tela e marca o item. `historico`: "novo" cria uma volta no navegador, "atual" só acerta o endereço, "nenhum" é a própria volta. */
async function mostrar(c: Casca, tela: TelaDoNavegador, historico: "novo" | "atual" | "nenhum"): Promise<void> {
  if (c.modulos.salas.situacao.tipo === "deslogada") return;
  if (historico === "novo" && telaDoEndereco(location.hash) !== tela) history.pushState(null, "", `#${tela}`);
  else if (historico !== "nenhum") history.replaceState(null, "", `#${tela}`);
  c.barra.hidden = false;
  for (const [nome, botao] of c.botoes) {
    if (nome === tela) botao.setAttribute("aria-current", "page");
    else botao.removeAttribute("aria-current");
  }
  c.modulos.telaAtual(tela);
  await c.telas.abrir(tela);
}

async function mostrarEntrada(c: Casca): Promise<void> {
  c.barra.hidden = true;
  history.replaceState(null, "", location.pathname + location.search);
  c.modulos.telaAtual("entrada");
  await c.telas.abrir("entrada");
}

async function perguntarConvite(c: Casca, codigo: string): Promise<void> {
  if (!codigo) return;
  esquecerConvitePendente(); // sim ou não, a pergunta é uma só
  try { await c.modulos.grupos.perguntarConvite(codigo); }
  catch { avisar("Não deu para tratar o convite. Cole o link em Grupos.", "erro"); }
}

async function comecar(c: Casca): Promise<void> {
  let logada = true;
  try { logada = (await c.modulos.salas.carregar()).tipo !== "deslogada"; }
  catch (e) { if (!(e instanceof ErroDeSessao)) throw e; } // sem rede: a Início mostra o erro e o "Tentar"
  const passo = primeiroPasso({ logada, live: livePendente(), convite: convitePendente(), fragmento: location.hash });
  if (passo.tipo === "entrada") return mostrarEntrada(c);
  await mostrar(c, passo.tela, "atual");
  await usarLinkDaLive(c);
  const situacao = c.modulos.salas.situacao;
  // o link "Abrir no navegador": sem a conta carregada (sem rede) a live fica guardada para a próxima vez
  if (passo.live && situacao.tipo === "logada") {
    esquecerLivePendente();
    abrirLiveDoLink({
      salas: c.modulos.salas, grade: c.modulos.grade, live: passo.live, eu: situacao.conta,
      agendar: (acao, ms) => { const id = window.setTimeout(acao, ms); return () => window.clearTimeout(id); },
      naoAchou: () => avisar(FRASE_LINK_SEM_LIVE, "info"),
    });
  }
  // sem a conta carregada (sem rede) o convite fica guardado para a próxima vez
  if (c.modulos.salas.situacao.tipo === "logada") await perguntarConvite(c, passo.convite);
}

/** O link da live (spec 059) guardado nesta aba pela página /l/. Sem rede a conta não carrega: espera ela chegar. */
async function usarLinkDaLive(c: Casca): Promise<void> {
  const usar = (): Promise<void> => c.modulos.entrarPeloLink((tela) => { void mostrar(c, tela, "atual"); });
  if (!linkDaLivePendente()) return;
  if (c.modulos.salas.situacao.tipo === "logada") return usar();
  const soltar = c.modulos.salas.aoMudar(() => { if (c.modulos.salas.situacao.tipo === "logada") { soltar(); void usar(); } });
}

function ligarEnderecos(c: Casca): void {
  // `#convite=` e `#live=` digitados também disparam popstate: esses são do hashchange
  window.addEventListener("popstate", () => { if (!location.hash.includes("=")) void mostrar(c, telaDoEndereco(location.hash) ?? "inicio", "nenhum"); });
  // um convite ou uma live colados no endereço com a página aberta
  window.addEventListener("hashchange", () => {
    guardarConviteDoEndereco();
    guardarLiveDoEndereco();
    if (c.modulos.salas.situacao.tipo === "logada" && (livePendente() || convitePendente())) void comecar(c);
  });
}

/** O menu "Link para qual grupo?", no botão "Copiar link" que está à vista (o da Início ou o da tela Transmitir). */
function escolherGrupo(grupos: readonly { readonly id: string; readonly nome: string }[]): Promise<string | null> {
  const ancora = [...document.querySelectorAll<HTMLElement>("[data-alvo='minha:link']")].find((b) => b.offsetParent !== null);
  if (!ancora) return Promise.resolve(null);
  return new Promise((resolver) => {
    abrirMenuSuspenso(ancora, { titulo: "Link para qual grupo?", itens: grupos.map((g) => ({ id: g.id, rotulo: g.nome || "(sem nome)" })), aoEscolher: resolver, aoDesistir: () => resolver(null) });
    // preso à janela, como nos emotes do grupo: o botão pode estar num cartão sem posição própria
    const caixa = ancora.nextElementSibling as HTMLElement;
    const a = ancora.getBoundingClientRect(), m = caixa.getBoundingClientRect();
    Object.assign(caixa.style, { position: "fixed", right: "auto", left: `${Math.max(8, Math.min(a.left, innerWidth - m.width - 8))}px`, top: `${a.bottom + 4 + m.height > innerHeight ? Math.max(8, a.top - m.height - 4) : a.bottom + 4}px` });
  });
}

/** O id de uma live, como o do app: 10 letras e números. */
function idDeLive(): string {
  const letras = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghjkmnpqrstuvwxyz23456789";
  return Array.from(crypto.getRandomValues(new Uint8Array(10)), (n) => letras[n % letras.length]).join("");
}

async function sairDaConta(c: Casca): Promise<void> {
  esquecerLinkDaLive(); // sair é desistir: o código não pode valer para a próxima conta desta aba
  c.modulos.uso.encerrar(); // antes de parar a live e sair: o último bloco de uso ainda sabe o que estava em uso e tem sala
  c.modulos.anfitriao.encerrar(); // antes: o aviso a quem assiste ainda precisa da sala
  try { await c.modulos.salas.sair(); }
  catch (e) { avisar(e instanceof ErroDeSessao ? e.frase : "Não consegui sair. Tente de novo.", "erro"); }
}

export async function montarCascaDoNavegador(raiz: HTMLElement, versoes: readonly VersaoNovidades[], versaoApp: string): Promise<void> {
  guardarConviteDoEndereco(); // antes de qualquer coisa: o código não pode ficar na barra de endereço
  guardarLiveDoEndereco();
  const armazem = armazemDoNavegador();
  let irAoPalco = (): void => {};
  const modulos = criarModulosDoNavegador({
    buscar: (url, inicio) => fetch(url, inicio),
    abrirPar: async (eventos) => criarParWeb(await servidoresIce((url, inicio) => fetch(url, inicio)), eventos),
    novaSessao: () => crypto.randomUUID(),
    irAoPalco: () => irAoPalco(),
    semSuporte: () => semSuporte(globalThis as unknown as Capacidades),
    origem: location.origin,
    abrirSocket: (url) => new WebSocket(url) as unknown as SocketDaSala,
    agendar: (acao, ms) => { const id = window.setTimeout(acao, ms); return () => window.clearTimeout(id); },
    agora: () => Date.now(),
    navegar: (url) => location.assign(url),
    copiar: (texto) => navigator.clipboard.writeText(texto),
    perguntar, avisar, armazem, abrirImagem: abrirImagemDoNavegador, escolherArquivo: escolherImagem,
    capturar: (qualidade) => capturarTela((opcoes) => navigator.mediaDevices.getDisplayMedia(opcoes), qualidade),
    abrirParAnfitriao: async (eventos) => criarParAnfitriaoWeb(await servidoresIce((url, inicio) => fetch(url, inicio)), eventos),
    novaSala: idDeLive,
    podeTransmitir: () => podeCapturarTela(navigator as unknown as Aparelho),
    escolherGrupo,
  });
  const motor: Motor = criarMotorWeb({ armazem, versoes, canal: modulos.canal });
  document.documentElement.dataset["tema"] = motor.tema();
  motor.aoMudarTema((modo) => { document.documentElement.dataset["tema"] = modo; });
  motor.aoMudarConfig(() => modulos.mudouAConfig());

  const area = el("main", "casca-conteudo");
  let casca: Casca | null = null;
  const { barra, botoes, eu } = montarBarra((tela) => { if (casca) void mostrar(casca, tela, "novo"); }, () => { if (casca) void sairDaConta(casca); });
  raiz.classList.add("casca-navegador");
  raiz.replaceChildren(el("div", "casca", undefined, [barra, area]));
  const minhaConta = motor.modulo<EstadoDaMinhaConta>("minhaconta");
  minhaConta.aoMudar((e) => eu(e.nome, e.avatar));
  const meuNome = (): void => {
    const s = modulos.salas.situacao;
    if (s.tipo !== "logada") return;
    if (!aquecido) { aquecido = true; setTimeout(aquecerWebRtc, 500); } // a tela se desenha antes
    if (minhaConta.estado === undefined) eu(s.nome, null);
    // a foto não vem da sessão: pergunta uma vez por conta, e as trocas chegam pelo aviso do módulo
    if (perguntada !== s.conta) { perguntada = s.conta; minhaConta.obter().catch(() => { perguntada = ""; }); }
  };
  let perguntada = "", aquecido = false;
  modulos.salas.aoMudar(meuNome);
  const conta = (): string => (modulos.salas.situacao.tipo === "logada" ? modulos.salas.situacao.conta : "");
  const palco = criarTelaDoPalcoWeb({
    grade: modulos.grade, preferencias: () => preferenciasWeb(armazem, conta()),
    verLives: () => { if (casca) void mostrar(casca, "inicio", "novo"); },
    fotoDe: (quem) => fotoVista(modulos.salas.visDe(quem)),
    aoMudarAsFotos: (ouvinte) => { modulos.salas.aoMudar(ouvinte); },
  });
  const transmitir = criarTelaDeTransmitirWeb({
    anfitriao: modulos.anfitriao, armazem, avisar,
    podeTransmitir: podeCapturarTela(navigator as unknown as Aparelho),
    copiarLink: () => { void modulos.copiarLinkDaLive(); },
    fotoDe: (quem) => fotoVista(modulos.salas.visDe(quem)),
  });
  const montada: Casca = (casca = { modulos, telas: montarTelasDaCasca(area, motor, versaoApp, undefined, { trocadas: [palco, transmitir], extras: [telaPerfilWeb] }), barra, botoes });
  irAoPalco = () => { void mostrar(montada, "palco", "novo"); };
  // "Assistindo (N)": a volta à live de qualquer tela
  const assistindo = botoes.get("palco")!;
  const contar = (): void => {
    const n = modulos.grade.quantas();
    assistindo.hidden = n === 0;
    const rotulo = `Assistindo (${n})`;
    assistindo.querySelector(".barra-rotulo")!.textContent = rotulo;
    assistindo.setAttribute("aria-label", rotulo);
    assistindo.title = rotulo;
  };
  modulos.grade.aoMudar(contar);
  contar();
  const item = botoes.get("transmitir")!;
  modulos.anfitriao.aoMudar(() => {
    const rotulo = modulos.anfitriao.estado.tipo === "noAr" ? "Transmitindo" : "Transmitir";
    item.querySelector(".barra-rotulo")!.textContent = rotulo;
    item.setAttribute("aria-label", rotulo);
    item.title = rotulo;
  });

  motor.aoAbrirTela((nome) => {
    if (ehTelaDoNavegador(nome)) void mostrar(montada, nome, "novo");
    else avisar(FRASE_SO_NO_APP, "info"); // palco, transmitir, cinema...: nunca uma tela quebrada
  });
  modulos.salas.aoMudar(() => { if (modulos.salas.situacao.tipo === "deslogada" && !barra.hidden) void mostrarEntrada(montada); });
  ligarEnderecos(montada);
  // a rede voltou ou o aparelho acordou: reconecta agora, sem esperar o prazo
  window.addEventListener("online", () => modulos.grade.agora());
  document.addEventListener("visibilitychange", () => {
    modulos.visibilidade(document.visibilityState === "visible");
    if (document.visibilityState === "visible") modulos.grade.agora();
  });
  if (document.visibilityState !== "visible") modulos.visibilidade(false); // a página pode nascer numa aba em segundo plano

  const soltar = naVez(navigator.locks as unknown as Travas | undefined, () => modulos.salas.ativar(), () => {});
  // fechar ou recarregar com a live no ar derruba quem assiste: o navegador pergunta antes
  window.addEventListener("beforeunload", (e) => { if (modulos.anfitriao.estado.tipo === "noAr") { e.preventDefault(); e.returnValue = ""; } });
  // desligada por uma constante (telemetria-web.ts). Registrada antes do `pagehide`: o `encerrar` de lá avisa na hora e o fim da live sai com `keepalive`
  ligarTelemetriaDoNavegador({
    anfitriao: modulos.anfitriao, buscar: (url, inicio) => fetch(url, inicio), armazem, aparelho: navigator as unknown as DescricaoDoAparelho,
    agora: () => Date.now(), agendar: (acao, ms) => { const id = window.setTimeout(acao, ms); return () => window.clearTimeout(id); },
  });
  window.addEventListener("pagehide", () => { modulos.uso.encerrar(); modulos.anfitriao.encerrar(); modulos.grade.pararTodas(); modulos.salas.encerrar(); soltar(); }); // o uso, o `web_parar` e o fim da live saem antes de a sala fechar
  window.addEventListener("pageshow", (e) => { if (e.persisted) location.reload(); });

  await comecar(montada);
}

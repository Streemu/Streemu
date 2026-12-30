// Transmitir pelo navegador (spec 045, P3). A tela do app (transmitir.ts) lista janelas; aqui quem lista é o seletor do próprio navegador.
// Quem captura, atende e encerra é o anfitrião (transmitir-web.ts): a tela só desenha o estado dele.

import "./transmitir-web.css";
import type { Armazem } from "../armazem-web";
import { guardarQualidade, lerQualidade, type Qualidade } from "../captura-web";
import type { TipoDeAviso } from "../contrato";
import { com, el } from "../dom";
import { avatarComMoldura } from "../perfil-pecas";
import type { Anfitriao, EstadoDeTransmitir } from "../transmitir-web";
import { botao, cartao, criarPagina, estadoVazio, mumuDorminhoca } from "./base";
import type { TelaWeb } from "./tipos";
import { segmentado } from "./transmitir";

export interface DependenciasDaTelaDeTransmitir {
  readonly anfitriao: Anfitriao;
  readonly armazem: Armazem;
  /** Falso no celular e no navegador sem captura de tela. */
  readonly podeTransmitir: boolean;
  readonly copiarLink: () => void;
  readonly avisar: (texto: string, tipo: TipoDeAviso) => void;
  readonly fotoDe: (conta: string) => string | null | undefined;
}

const FRASE_SO_NO_COMPUTADOR = "Transmitir é só pelo computador.";
const FRASE_SEM_SOM = "Sem som: só abas do navegador levam som.";

function quantos(n: number): string {
  return n === 0 ? "Ninguém assistindo" : n === 1 ? "1 pessoa assistindo" : `${n} pessoas assistindo`;
}

function montar(deps: DependenciasDaTelaDeTransmitir): { elemento: HTMLElement; abrir(): void; sair(): void } {
  const pagina = criarPagina({ titulo: "Transmitir", icone: "transmitir" });
  pagina.elemento.classList.add("tx", "tx-web");
  if (!deps.podeTransmitir) {
    pagina.corpo.append(estadoVazio({ frase: FRASE_SO_NO_COMPUTADOR, ilustracao: mumuDorminhoca("pg-mumu pg-mumu-menor") }));
    return { elemento: pagina.elemento, abrir: () => {}, sair: () => {} };
  }

  let qualidade: Qualidade = lerQualidade(deps.armazem);
  const escolher = (nova: Qualidade): void => { qualidade = nova; guardarQualidade(deps.armazem, nova); };
  const resolucao = segmentado("Qualidade", (altura) => escolher({ ...qualidade, altura: altura === 720 ? 720 : 1080 }));
  const quadros = segmentado("FPS", (fps) => escolher({ ...qualidade, fps: fps === 30 ? 30 : 60 }));
  resolucao.desenhar([{ valor: 720, rotulo: "720p" }, { valor: 1080, rotulo: "1080p" }], qualidade.altura);
  quadros.desenhar([{ valor: 30, rotulo: "30" }, { valor: 60, rotulo: "60" }], qualidade.fps);
  const motivo = com(el("p", "tx-recusa"), { role: "alert" });
  // direto no clique, sem `await` antes: o navegador só abre o seletor assim
  const comecar = botao("Transmitir", () => { void deps.anfitriao.transmitir(qualidade); }, "primario");
  comecar.classList.add("tx-comecar");
  const preparar = cartao([resolucao.elemento, quadros.elemento, motivo, comecar], "tx-opcoes tx-web-preparar");

  const video = com(el("video", "tx-web-previa"), { autoplay: "", playsinline: "", "aria-label": "Prévia da sua transmissão" });
  video.muted = true; // o som da aba já toca nela: aqui só faria eco
  const titulo = el("h2", "tx-jogo", "");
  const detalhe = el("p", "t-apoio", "");
  const semSom = el("p", "t-apoio", FRASE_SEM_SOM);
  const resumo = com(el("p", "tx-resumo"), { "aria-live": "polite" });
  const quem = com(el("ul", "tx-quem"), { "aria-label": "Quem está assistindo" });
  const trocar = botao("Trocar", () => { void deps.anfitriao.trocar().then((erro) => { if (erro) deps.avisar(erro, "erro"); }); }, "suave");
  const copiar = botao("Copiar link", deps.copiarLink);
  copiar.dataset["alvo"] = "minha:link"; // o menu de vários grupos abre neste botão
  const encerrar = botao("Encerrar", () => deps.anfitriao.encerrar(), "perigo");
  const noAr = cartao([
    el("div", "tx-quadro tx-quadro-no-ar", undefined, [video]),
    el("div", "tx-no-ar-texto", undefined, [el("span", "selo ao-vivo", "AO VIVO"), titulo, detalhe, semSom, resumo, quem, el("div", "tx-botoes", undefined, [trocar, copiar, encerrar])]),
  ], "tx-no-ar");
  pagina.corpo.append(preparar, noAr);

  let visivel = false, desenhados = "";
  const mostrarPrevia = (e: EstadoDeTransmitir): void => {
    // fora de vista não vale decodificar a prévia
    const midia = visivel && e.tipo === "noAr" ? e.previa : null;
    if (video.srcObject === midia) return;
    video.srcObject = midia;
    if (midia) void video.play().catch(() => {});
  };

  function desenhar(): void {
    const e = deps.anfitriao.estado, ocupado = deps.anfitriao.escolhendo;
    comecar.disabled = trocar.disabled = ocupado;
    preparar.hidden = e.tipo === "noAr";
    noAr.hidden = e.tipo !== "noAr";
    motivo.hidden = e.tipo !== "encerrada";
    motivo.textContent = e.tipo === "encerrada" ? e.motivo : "";
    mostrarPrevia(e);
    if (e.tipo !== "noAr") return;
    titulo.textContent = `Mostrando ${e.mostra}`;
    detalhe.textContent = `${e.qualidade.altura}p ${e.qualidade.fps} FPS · ${e.comSom ? "com som" : "sem som"}`;
    semSom.hidden = e.comSom;
    resumo.textContent = quantos(e.espectadores.length);
    quem.hidden = e.espectadores.length === 0;
    const chave = JSON.stringify(e.espectadores.map((x) => [x.conta, x.nome, deps.fotoDe(x.conta) ?? ""]));
    if (chave === desenhados) return; // refazer o <img> a cada aviso faria a foto piscar
    desenhados = chave;
    quem.replaceChildren(...e.espectadores.map((x) => el("li", "tx-espectador", undefined, [
      avatarComMoldura({ apelido: x.nome, avatar: deps.fotoDe(x.conta) ?? null, nivel: null }, {}, 28), el("span", "tx-pessoa-nome", x.nome),
    ])));
  }

  deps.anfitriao.aoMudar(desenhar);
  desenhar();
  return {
    elemento: pagina.elemento,
    abrir() { visivel = true; desenhar(); },
    sair() { visivel = false; mostrarPrevia(deps.anfitriao.estado); },
  };
}

export function criarTelaDeTransmitirWeb(deps: DependenciasDaTelaDeTransmitir): TelaWeb {
  return { nome: "transmitir", politica: "manter", criar: () => montar(deps) };
}

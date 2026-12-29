// O palco no navegador (spec 045): até 4 lives em <video>, com nome, jogo, volume por amigo, tela cheia, janela flutuante e parar. Quem pede e reconecta é a grade (assistir-grade.ts).
// O palco do app (palco.ts) é outro: lá o vídeo é uma janela do mpv por cima da página.

import "./palco-web.css";
import type { Grade, PecaDaGrade } from "../assistir-grade";
import { com, el } from "../dom";
import { icone, type NomeDeIcone } from "../icones";
import { manterFoto } from "../modulos-web/visual";
import { avatarComMoldura } from "../perfil-pecas";
import { atalhoDe, ofereceBaixarOApp, somDaPeca, tocar } from "../player-modelo";
import type { PreferenciasWeb } from "../preferencias-web";
import { botao, estadoVazio, mumuDorminhoca } from "./base";
import type { TelaWeb } from "./tipos";

const SUMIR_CONTROLES_MS = 3_000;

export interface DependenciasDoPalcoWeb {
  readonly grade: Grade;
  readonly preferencias: () => Pick<PreferenciasWeb, "som" | "guardarSom">;
  readonly verLives: () => void;
  /** A foto (spec 058) de quem está transmitindo, `null` (vale a inicial) ou `undefined` (não se sabe agora); e o aviso de que ela pode ter mudado. */
  readonly fotoDe: (conta: string) => string | null | undefined;
  readonly aoMudarAsFotos: (ouvinte: () => void) => void;
}

interface PecaNaTela {
  readonly no: HTMLElement;
  atualizar(p: PecaDaGrade): void;
  acertarFoto(): void;
  telaCheia(): void;
  mudo(): void;
  tocando(): boolean;
  soltar(): void;
}

type VideoDoIphone = HTMLVideoElement & { webkitEnterFullscreen?: () => void };

/** No iPhone o volume é o do aparelho: escrever `volume` não muda nada, então o controle não aparece. */
function volumeMudavel(): boolean {
  const v = document.createElement("video");
  v.volume = 0.5;
  return v.volume === 0.5;
}

function botaoDeIcone(nome: NomeDeIcone, rotulo: string, aoClicar: () => void): HTMLButtonElement {
  const no = com(el("button", "pw-btn", undefined, [icone(nome, 22)]), { type: "button", "aria-label": rotulo, title: rotulo });
  no.addEventListener("click", (e) => { e.stopPropagation(); aoClicar(); });
  return no;
}

function trocarIcone(no: HTMLButtonElement, nome: NomeDeIcone, rotulo: string): void {
  if (no.title === rotulo) return;
  no.title = rotulo;
  no.setAttribute("aria-label", rotulo);
  no.replaceChildren(icone(nome, 22));
}

function criarPeca(deps: DependenciasDoPalcoWeb, conta: string, aoDestacar: () => void): PecaNaTela {
  const video = com(el("video", "pw-video"), { autoplay: "", playsinline: "" }) as VideoDoIphone;
  const nome = el("strong", "pw-nome"), jogo = el("span", "pw-jogo");
  const frase = com(el("p", "pw-frase"), { role: "status" });
  const ativarSom = botao("Ativar som", () => { video.muted = false; guardarSom(); void video.play().catch(() => {}); desenharSom(); }, "primario");
  const tocarAgora = botao("Tocar", () => { void video.play().then(() => { tocarAgora.hidden = true; }, () => {}); }, "primario");
  const tentar = botao("Tentar de novo", () => deps.grade.tentar(conta), "primario");
  const fechar = botao("Fechar", () => deps.grade.parar(conta));
  // em outra aba: ir embora fecharia as lives que já estão tocando
  const baixar = botao("Baixar o app", () => { window.open("/baixar/instalador", "_blank", "noopener"); });
  ativarSom.hidden = tocarAgora.hidden = tentar.hidden = baixar.hidden = fechar.hidden = true;
  const centro = el("div", "pw-centro", undefined, [frase, el("div", "pw-botoes", undefined, [ativarSom, tocarAgora, tentar, baixar, fechar])]);

  const mudo = botaoDeIcone("som", "Silenciar (M)", () => alternarMudo());
  const volume = com(el("input", "pw-volume"), { type: "range", min: "0", max: "100", step: "5", "aria-label": "Volume" }) as HTMLInputElement;
  volume.hidden = !volumeMudavel();
  const flutuar = botaoDeIcone("janela", "Janela flutuante", () => {
    if (document.pictureInPictureElement === video) void document.exitPictureInPicture().catch(() => {});
    else void video.requestPictureInPicture().catch(() => {});
  });
  flutuar.hidden = !document.pictureInPictureEnabled || typeof video.requestPictureInPicture !== "function";
  const cheia = botaoDeIcone("telaCheia", "Tela cheia (F)", () => telaCheia());
  const parar = botaoDeIcone("falha", "Parar de assistir", () => deps.grade.parar(conta));
  const retrato = el("span", "pw-retrato");
  let visto: string | undefined, ultima: string | null = null, apelido = "";
  const acertarFoto = (): void => {
    const foto = (ultima = manterFoto(ultima, deps.fotoDe(conta))), marca = `${apelido} ${foto ?? ""}`;
    if (marca === visto) return; // trocar o <img> a cada aviso da sala faria a foto piscar
    visto = marca;
    retrato.replaceChildren(avatarComMoldura({ apelido, avatar: foto, nivel: null }, {}, 32));
  };
  const barra = el("div", "pw-barra", undefined, [retrato, el("div", "pw-quem", undefined, [nome, jogo]), mudo, volume, flutuar, cheia, parar]);
  barra.addEventListener("click", (e) => e.stopPropagation());
  const no = com(el("article", "pw-peca", undefined, [video, centro, barra]), { tabindex: "0", "data-conta": conta });

  let midia: MediaStream | null = null;
  let esconder = 0;
  const desenharSom = (): void => {
    const calado = video.muted || (!volume.hidden && video.volume === 0);
    trocarIcone(mudo, calado ? "semSom" : "som", calado ? "Ligar o som (M)" : "Silenciar (M)");
    volume.value = String(video.muted ? 0 : Math.round(video.volume * 100));
    if (!video.muted) ativarSom.hidden = true;
  };
  const somDesta = somDaPeca(() => deps.preferencias().som(conta));
  const guardarSom = (comVolume = false): void => {
    const escolha = { mudo: video.muted, ...(comVolume ? { volume: Math.round(video.volume * 100) } : {}) };
    somDesta.escolher(escolha);
    deps.preferencias().guardarSom(conta, escolha);
  };
  function alternarMudo(): void {
    video.muted = !video.muted;
    guardarSom();
    if (!video.muted) void video.play().catch(() => {});
    desenharSom();
  }
  volume.addEventListener("input", () => {
    video.volume = Number(volume.value) / 100;
    video.muted = false;
    guardarSom(true);
    desenharSom();
  });
  function telaCheia(): void {
    if (document.fullscreenElement === no) void document.exitFullscreen().catch(() => {});
    else if (typeof no.requestFullscreen === "function") void no.requestFullscreen().catch(() => {});
    else video.webkitEnterFullscreen?.(); // iPhone: só o vídeo vai à tela cheia
  }

  // os controles somem sem movimento e voltam com mouse, toque ou teclado; com o foco neles (teclado) ficam
  function acordar(): void {
    window.clearTimeout(esconder);
    no.classList.remove("ocioso");
    esconder = window.setTimeout(() => {
      if (midia !== null && !barra.matches(":focus-within")) no.classList.add("ocioso");
    }, SUMIR_CONTROLES_MS);
  }
  for (const evento of ["pointermove", "pointerdown", "keydown", "focusin"]) no.addEventListener(evento, acordar);
  // o primeiro toque com os controles escondidos só os traz de volta
  let estavaOcioso = false;
  no.addEventListener("pointerdown", () => { estavaOcioso = no.classList.contains("ocioso"); }, { capture: true });
  no.addEventListener("click", () => { if (!estavaOcioso) aoDestacar(); });
  video.addEventListener("dblclick", telaCheia);
  video.addEventListener("volumechange", desenharSom);

  return {
    no,
    atualizar(p) {
      nome.textContent = p.apelido;
      apelido = p.apelido;
      acertarFoto();
      jogo.textContent = p.jogo;
      no.setAttribute("aria-label", `Live de ${p.apelido}`);
      frase.textContent = p.frase;
      tentar.hidden = !p.podeTentar;
      baixar.hidden = !p.podeTentar || !ofereceBaixarOApp(p.frase, navigator.userAgent, navigator.maxTouchPoints);
      fechar.hidden = p.fase !== "encerrada";
      if (p.midia === midia) return;
      midia = p.midia;
      video.srcObject = midia;
      ativarSom.hidden = tocarAgora.hidden = true;
      if (midia === null) { no.classList.remove("ocioso"); return; }
      const som = somDesta.atual();
      video.volume = som.volume / 100;
      void tocar(video, som.mudo).then((como) => {
        if (p.midia !== midia) return;
        ativarSom.hidden = como !== "barrado";
        tocarAgora.hidden = como !== "parado";
        desenharSom();
      });
      acordar();
    },
    telaCheia,
    acertarFoto,
    mudo: alternarMudo,
    tocando: () => midia !== null,
    soltar() {
      window.clearTimeout(esconder);
      video.srcObject = null;
      if (document.fullscreenElement === no) void document.exitFullscreen().catch(() => {});
      if (document.pictureInPictureElement === video) void document.exitPictureInPicture().catch(() => {});
    },
  };
}

interface Trava { release(): Promise<void> }
type ComTrava = Navigator & { wakeLock?: { request(tipo: "screen"): Promise<Trava> } };

/** Mantém a tela do aparelho acesa enquanto `quero()`; o navegador solta sozinho quando a aba some, e por isso `acertar` roda de novo na volta. */
function telaAcesa(quero: () => boolean): () => void {
  let trava: Trava | null = null, pedindo = false;
  const acertar = (): void => {
    const deve = quero() && document.visibilityState === "visible";
    if (!deve) { void trava?.release().catch(() => {}); trava = null; return; }
    if (trava || pedindo) return;
    pedindo = true;
    void (navigator as ComTrava).wakeLock?.request("screen").then((t) => {
      trava = t;
      (t as unknown as EventTarget).addEventListener("release", () => { if (trava === t) trava = null; });
    }, () => {}).finally(() => { pedindo = false; });
    if (!(navigator as ComTrava).wakeLock) pedindo = false;
  };
  document.addEventListener("visibilitychange", acertar);
  return acertar;
}

export function criarTelaDoPalcoWeb(deps: DependenciasDoPalcoWeb): TelaWeb {
  return {
    nome: "palco",
    politica: "manter", // trocar de tela não interrompe a live
    criar() {
      const grade = el("div", "pw-grade");
      const vazio = estadoVazio({ frase: "Nenhuma live aberta.", ilustracao: mumuDorminhoca("pw-mumu"), botao: { texto: "Ver quem está ao vivo", aoClicar: deps.verLives } });
      const elemento = el("div", "pw", undefined, [vazio, grade]);
      const pecas = new Map<string, PecaNaTela>();
      let destaque = "";
      let visivel = false;
      const acesa = telaAcesa(() => (visivel || document.fullscreenElement !== null) && [...pecas.values()].some((p) => p.tocando()));

      function marcarDestaque(): void {
        if (!pecas.has(destaque) || pecas.size < 2) destaque = "";
        grade.classList.toggle("com-destaque", destaque !== "");
        for (const [conta, peca] of pecas) peca.no.classList.toggle("destaque", conta === destaque);
      }

      function desenhar(): void {
        const agora = deps.grade.pecas();
        for (const [conta, peca] of pecas) {
          if (agora.some((p) => p.conta === conta)) continue;
          peca.soltar();
          peca.no.remove();
          pecas.delete(conta);
        }
        for (const p of agora) {
          let peca = pecas.get(p.conta);
          if (!peca) {
            peca = criarPeca(deps, p.conta, () => { destaque = destaque === p.conta ? "" : p.conta; marcarDestaque(); });
            pecas.set(p.conta, peca);
            grade.append(peca.no);
          }
          peca.atualizar(p);
        }
        grade.dataset["quantas"] = String(pecas.size);
        grade.hidden = pecas.size === 0;
        vazio.hidden = pecas.size !== 0;
        marcarDestaque();
        acesa();
      }

      /** A peça do atalho: a que tem o foco, a destacada ou a primeira. */
      const escolhida = (): PecaNaTela | undefined =>
        [...pecas.values()].find((p) => p.no.contains(document.activeElement) || document.fullscreenElement === p.no) ?? pecas.get(destaque) ?? pecas.values().next().value;

      window.addEventListener("keydown", (e) => {
        if (!visivel || (e.target instanceof HTMLInputElement && e.target.type !== "range")) return;
        const atalho = atalhoDe(e);
        if (atalho === "telaCheia") escolhida()?.telaCheia();
        else if (atalho === "mudo") escolhida()?.mudo();
        else if (atalho === "sair" && destaque !== "" && document.fullscreenElement === null) { destaque = ""; marcarDestaque(); }
        else return;
        e.preventDefault();
      });
      document.addEventListener("fullscreenchange", () => acesa());
      deps.grade.aoMudar(desenhar);
      deps.aoMudarAsFotos(() => { for (const peca of pecas.values()) peca.acertarFoto(); });
      desenhar();

      return {
        elemento,
        abrir() { visivel = true; acesa(); },
        sair() { visivel = false; acesa(); },
      };
    },
  };
}

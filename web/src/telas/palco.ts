// O palco das lives na casca (módulo `palco`, CONTRATO-INTERFACE 3.22). O vídeo é uma janela nativa POR CIMA da página: nada de HTML sobre ele. A página decide onde cada peça fica (`palco.layout`),
// desenha a barra embaixo de cada uma e mostra no lugar do vídeo o que o vídeo não pode dizer (abrindo, falhou, janela pequena). Os gestos sobre o vídeo chegam pelo estado (`gesto`).

import "./palco.css";
import { com, el } from "../dom";
import type { Modulo } from "../modulo";
import { botao, erroComTentar, esqueleto, estadoVazio, mumuDorminhoca } from "./base";
import { calcularLayout, paraMensagem, presetsValidos, type Preset, type ResultadoLayout } from "./palco-layout";
import {
  clicarNaPeca, escolherPreset, estadoInicial, fixar, focar, focoMostrado, layoutDoEstado, limparAviso, presetDoPalco, presetEfetivo, sincronizar, soltar, tirarDoPalco, trocar, visiveis,
  type EstadoDoPalco,
} from "./palco-estado";
import {
  PASSO_DO_VOLUME, criarEnviadorDeLayout, novoGesto, teclaDoPalco, temVideo, textoCurto, textoNoLugar,
  type Agendar, type EstadoDoPalcoWeb, type LiveDoPalco,
} from "./palco-modelo";
import { alvoDaTecla, aplicarGesto, chipsDoTopo, criarCliqueAdiado, vizinha, type Direcao } from "./palco-regras";
import { atributo, criarBarra, criarComandos, criarFotos, escrever, type Barra } from "./palco-barra";
import type { Motor } from "../contrato";
import { ondeReagir } from "./reacoes-modelo";
import type { TelaWeb } from "./tipos";

interface Vista { abrir(): Promise<void>; sair(): void }

export const telaPalco: TelaWeb = {
  nome: "palco",
  politica: "manter",
  criar({ motor }) {
    const elemento = el("div", "pl-raiz");
    let vista: Vista | null = null;
    return {
      elemento,
      async abrir() {
        vista ??= montar(elemento, motor);
        await vista.abrir();
      },
      sair() { vista?.sair(); },
    };
  },
};

const NOMES_DOS_PRESETS: Readonly<Record<Preset, string>> = { cheio: "Cheio", lado: "Lado a lado", foco: "Foco", grade: "Grade", janelinha: "Janelinha" };

interface Peca {
  readonly elemento: HTMLElement;
  readonly video: HTMLElement;
  readonly barra: Barra;
}

function montar(raiz: HTMLElement, motor: Motor): Vista {
  const armazem: Modulo<EstadoDoPalcoWeb> = motor.modulo<EstadoDoPalcoWeb>("palco");
  let aVista = false;
  let local: EstadoDoPalco = estadoInicial();
  let ultimoGesto: number | null = null;
  let quadro = 0;
  let relogio = 0;
  let apagarAviso = 0;
  let reagirAoDesenhar: string | null = null; // o campo só abre depois que a barra daquela live recebeu o estado
  let posicoes: ResultadoLayout = { preset: "cheio", foco: null, pecas: [], excedentes: [] };
  let painelDeErro: HTMLElement | null = null;
  const tirarPainelDeErro = (): void => { painelDeErro?.remove(); painelDeErro = null; };
  const agendar: Agendar = (ms, fazer) => { const t = window.setTimeout(fazer, ms); return () => clearTimeout(t); };
  const layout = criarEnviadorDeLayout((m) => armazem.acao("layout", m), agendar, () => aVista);
  const clique = criarCliqueAdiado(agendar, (id) => mudar(clicarNaPeca(local, id)), (id) => {
    for (const [outra, peca] of pecas) peca.elemento.classList.toggle("marcada", outra === id);
  });
  const recusa = com(el("p", "pl-recusa"), { role: "alert" });
  const comandos = criarComandos(armazem, (frase, id) => {
    escrever(recusa, frase);
    if (id === null) return;
    // o topo só tem uma linha: a frase vai também para a barra de quem pediu, e o volume volta ao do app
    pecas.get(id)?.barra.avisar(frase);
    pecas.get(id)?.barra.volume();
  });
  const fotos = criarFotos(armazem);

  // ---------------------------------------------------------------- barra do topo (fora do palco, nunca sobre o vídeo)

  const presets = com(el("div", "pl-presets segmentos"), { role: "radiogroup", "aria-label": "Disposição das lives" });
  const somSegue = com(el("button", "interruptor"), { type: "button", role: "switch", "aria-checked": "false", "aria-label": "O som segue o foco" });
  somSegue.addEventListener("click", () => {
    const ligado = somSegue.getAttribute("aria-checked") !== "true";
    somSegue.setAttribute("aria-checked", String(ligado)); // responde no clique; o app confirma no estado
    void comandos.agir("somSegueFoco", { ligado }).then((ok) => { if (!ok) atributo(somSegue, "aria-checked", String(armazem.estado?.somSegueFoco === true)); });
  });
  const linhaDoSom = el("label", "pl-som", undefined, [somSegue, el("span", "", "O som segue o foco")]);
  const chips = com(el("div", "pl-chips"), { "aria-label": "Outras lives", role: "group" });
  const aviso = com(el("p", "pl-aviso"), { role: "status" });
  const topo = el("header", "pl-topo", undefined, [el("h1", "somente-leitor", "Lives"), presets, chips, linhaDoSom, aviso, recusa]);

  // ---------------------------------------------------------------- palco

  const palco = el("div", "pl-palco");
  const vazio = estadoVazio({
    frase: "Nenhuma live aberta. Quem está ao vivo aparece na Início.",
    ilustracao: mumuDorminhoca("pl-mumu"),
    botao: { texto: "Ir para a Início", aoClicar: () => void motor.irParaTela("inicio") },
  });
  const carregando = esqueleto(2);
  raiz.append(topo, palco, carregando);
  palco.append(vazio);
  vazio.hidden = true;
  const pecas = new Map<string, Peca>();

  const lives = (): readonly LiveDoPalco[] => armazem.estado?.lives ?? [];
  const liveDe = (id: string): LiveDoPalco | undefined => lives().find((l) => l.id === id);
  const comVideo = (id: string): boolean => liveDe(id)?.estado === "tocando";
  const acompanhar = (): void => { local = tirarDoPalco(sincronizar(local, lives().map((l) => l.id)), lives().filter((l) => l.pequena).map((l) => l.id)); };
  const telaCheia = (): string | null => {
    const id = armazem.estado?.telaCheia ?? null;
    return id !== null && liveDe(id) !== undefined ? id : null;
  };

  function mudar(novo: EstadoDoPalco): void {
    if (novo === local) return;
    local = novo;
    desenhar();
  }

  const acoesDaBarra = {
    focar: (id: string) => { clique.cancelar(); mudar(clicarNaPeca(local, id)); },
    fixar: (id: string) => { clique.cancelar(); mudar(local.fixada === id ? soltar(local) : escolherPreset(fixar(local, id), "foco")); },
    link: (id: string, a: DOMRect, opcoes: boolean) => {
      // o app abre o menu (ou copia) e responde pelo aviso do palco; o vídeo está por cima, então nada de lista na página
      void comandos.agir(opcoes ? "opcoesDoLink" : "copiarLink", { id, x: Math.round(a.x), y: Math.round(a.y), largura: Math.round(a.width), altura: Math.round(a.height) });
    },
    reagir: (id: string) => {
      const onde = ondeReagir(liveDe(id), telaCheia());
      if (onde === "compor") void comandos.agir("compor", { id });
      else if (onde === "barra") pecas.get(id)?.barra.reagir();
    },
  };

  function volumePorPassos(id: string, passos: number): void {
    const l = liveDe(id);
    if (l === undefined || l.previa) return;
    comandos.volume(id, comandos.volumeDe(l) + passos * PASSO_DO_VOLUME);
    pecas.get(id)?.barra.volume();
  }

  function criarPeca(id: string): Peca {
    const video = el("div", "pl-video");
    const barra = criarBarra(comandos, fotos, acoesDaBarra);
    const elemento = com(el("section", "pl-peca", undefined, [video, barra.elemento]), { tabindex: "0" });
    // Gestos sobre o vídeo chegam pelo app. Isto só vale onde a página está à vista (no lugar do vídeo): o mesmo comportamento.
    video.addEventListener("click", (e) => { if (!(e.target as Element).closest("button") && telaCheia() === null) clique.clique(id); });
    video.addEventListener("dblclick", (e) => { if (!(e.target as Element).closest("button")) { clique.duplo(id); void comandos.agir("telaCheia", { id }); } });
    atributo(elemento, "aria-keyshortcuts", "Control+ArrowLeft Control+ArrowRight Control+ArrowUp Control+ArrowDown");
    elemento.dataset["id"] = id;
    return { elemento, video, barra };
  }

  // ---------------------------------------------------------------- no lugar do vídeo

  function lugarDoVideo(peca: Peca, l: LiveDoPalco, comMumu: boolean): void {
    const chave = temVideo(l) ? "" : JSON.stringify([l.estado, l.pequena, textoNoLugar(l), l.podeConsertar, l.previa, comMumu]);
    if (peca.video.dataset["chave"] === chave) return;
    peca.video.dataset["chave"] = chave;
    if (chave === "") { peca.video.replaceChildren(); return; }
    const botoes: HTMLElement[] = [];
    if (l.pequena) botoes.push(botao("Trazer de volta", () => void comandos.agir("pequena", { id: l.id }), "primario"));
    else if (l.estado === "falhou") {
      if (l.podeConsertar) botoes.push(botao("Tentar consertar", () => void comandos.agir("consertar", { id: l.id }), "primario"));
      botoes.push(botao(l.previa ? "Fechar a prévia" : "Parar de assistir", () => void comandos.agir("parar", { id: l.id })));
    }
    peca.video.replaceChildren(el("div", "pl-lugar", undefined, [
      ...(comMumu ? [com(el("img", "pl-mumu-pequena so-escuro"), { src: "/arte/mumu-inicio.png", alt: "", decoding: "async" }), com(el("img", "pl-mumu-pequena so-claro"), { src: "/arte/mumu-inicio-claro.png", alt: "", decoding: "async" })] : []),
      com(el("p", "pl-frase-grande", undefined, [el("span", "pl-longa", textoNoLugar(l)), el("span", "pl-curta", textoCurto(l))]), { role: "status" }),
      el("div", "pl-botoes", undefined, botoes),
    ]));
  }

  // ---------------------------------------------------------------- desenho

  function desenharTopo(cheia: string | null): void {
    const n = visiveis(local).length;
    topo.hidden = cheia !== null || lives().length === 0;
    const validos = presetsValidos(n);
    const chave = validos.length > 1 ? String(n) : "";
    if (presets.dataset["chave"] !== chave) {
      presets.dataset["chave"] = chave;
      presets.replaceChildren(...(chave === "" ? [] : [null, ...validos].map((p) => {
        const b = com(el("button", "segmento", p === null ? "Auto" : NOMES_DOS_PRESETS[p]), { type: "button", role: "radio", "data-preset": p ?? "" });
        b.addEventListener("click", () => mudar(escolherPreset(local, p)));
        return b;
      })));
    }
    presets.hidden = chave === "";
    const escolhido = local.fixada !== null && n >= 2 ? presetEfetivo(local) : local.presets[n] ?? "";
    for (const b of presets.children) atributo(b, "aria-checked", String((b as HTMLElement).dataset["preset"] === escolhido));
    // setas entre os segmentos (radiogroup): só o marcado entra na ordem do Tab
    for (const b of presets.children) (b as HTMLElement).tabIndex = (b as HTMLElement).dataset["preset"] === escolhido ? 0 : -1;

    linhaDoSom.hidden = lives().length < 2;
    atributo(somSegue, "aria-checked", String(armazem.estado?.somSegueFoco === true));

    const noPalco = visiveis(local);
    // Janelinha: as miniaturas são só vídeo (sem barra), então o destaque delas passa pelos chips
    const miniaturas = cheia === null && noPalco.length > 1 && presetDoPalco(local, comVideo) === "janelinha" ? noPalco.filter((id) => id !== focoMostrado(local)) : [];
    desenharChips(cheia === null ? chipsDoTopo(lives(), noPalco, miniaturas) : []);

    const entrou = local.entrouAgora === null ? undefined : liveDe(local.entrouAgora);
    const foraDoPalco = lives().filter((l) => !l.pequena).length - visiveis(local).filter((id) => liveDe(id)?.pequena !== true).length;
    escrever(aviso, armazem.estado?.aviso ?? (entrou !== undefined ? `${entrou.nome} entrou ao vivo.` : foraDoPalco > 0 ? `Mais ${foraDoPalco} ao vivo fora do palco: feche uma para abrir outra.` : ""));
  }

  // por chave: um chip que já existe não é recriado, e o foco do teclado fica nele
  const chipsPorChave = new Map<string, HTMLButtonElement>();
  function desenharChips(lista: ReturnType<typeof chipsDoTopo>): void {
    const usadas = new Set<string>();
    lista.forEach((c, i) => {
      const chave = `${c.tipo}:${c.id}`;
      usadas.add(chave);
      let b = chipsPorChave.get(chave);
      if (b === undefined) {
        b = com(el("button", "pl-chip"), { type: "button", "data-id": c.id });
        b.addEventListener("click", () => {
          if (c.tipo === "trazer") void comandos.agir("pequena", { id: c.id });
          else mudar(focar(local, c.id));
        });
        chipsPorChave.set(chave, b);
      }
      escrever(b, c.texto);
      atributo(b, "aria-label", c.tipo === "trazer" ? `Trazer de volta: ${c.texto}` : `Destacar: ${c.texto}`);
      if (chips.children[i] !== b) chips.insertBefore(b, chips.children[i] ?? null);
    });
    for (const [chave, b] of chipsPorChave) if (!usadas.has(chave)) { b.remove(); chipsPorChave.delete(chave); }
  }

  /** Guarda onde o teclado estava; o devolvido repõe o foco se o elemento sumiu ou se escondeu (senão ele cairia no corpo da página). */
  function guardarFoco(): () => void {
    const antes = document.activeElement;
    if (!(antes instanceof HTMLElement) || !raiz.contains(antes)) return () => {};
    const id = antes.closest<HTMLElement>("[data-id]")?.dataset["id"] ?? null;
    const lugar = id === null ? 0 : Math.max(0, visiveis(local).indexOf(id));
    return () => {
      if (antes.isConnected && antes.closest("[hidden]") === null) return;
      const aVistaAgora = [...pecas.values()].filter((p) => !p.elemento.hidden).map((p) => p.elemento);
      const mesma = id === null ? undefined : aVistaAgora.find((p) => p.dataset["id"] === id);
      const alvo = mesma ?? aVistaAgora[Math.min(lugar, aVistaAgora.length - 1)] ?? raiz.querySelector<HTMLElement>(".pl-topo:not([hidden]) button:not([hidden]), .pg-vazio:not([hidden]) button");
      alvo?.focus();
    };
  }

  presets.addEventListener("keydown", (e) => {
    const passo = e.key === "ArrowRight" || e.key === "ArrowDown" ? 1 : e.key === "ArrowLeft" || e.key === "ArrowUp" ? -1 : 0;
    const itens = [...presets.children] as HTMLButtonElement[];
    const i = itens.indexOf(document.activeElement as HTMLButtonElement);
    if (passo === 0 || i < 0) return;
    e.preventDefault();
    const alvo = itens[(i + passo + itens.length) % itens.length]!;
    alvo.focus();
    alvo.click();
  });

  /** Posiciona as peças no tamanho de agora e pede o envio do layout. */
  function posicionar(): void {
    const cheia = telaCheia();
    // o topo e a margem mudam o tamanho do palco: resolvem antes de medir, senão sai um layout errado por um quadro
    raiz.classList.toggle("cheia", cheia !== null);
    desenharTopo(cheia);
    const proporcoes = Object.fromEntries(lives().map((l) => [l.id, l.proporcao]));
    posicoes = local.ids.length === 0 ? calcularLayout({ ids: [], preset: "auto", foco: null }, { w: 0, h: 0 }, 1)
      : layoutDoEstado(local, { w: palco.clientWidth, h: palco.clientHeight }, window.devicePixelRatio, proporcoes, cheia, comVideo);
    const porId = new Map(posicoes.pecas.map((p) => [p.id, p]));
    const janelinha = posicoes.preset === "janelinha";
    for (const [id, peca] of pecas) {
      const p = porId.get(id);
      peca.elemento.hidden = p === undefined;
      if (p === undefined) continue;
      const s = peca.elemento.style;
      s.left = `${p.x}px`; s.top = `${p.y}px`; s.width = `${p.w}px`; s.height = `${p.h + p.barra}px`;
      peca.video.style.height = `${p.h}px`;
      peca.barra.elemento.hidden = p.barra === 0;
      peca.elemento.style.zIndex = String(p.z);
      // a miniatura fica escondida atrás do vídeo dela: fora do Tab (os chips do topo fazem o papel)
      peca.elemento.tabIndex = janelinha && p.z > 0 ? -1 : 0;
    }
    pedirEnvio();
  }

  function enviarLayout(): void {
    quadro = 0;
    if (!aVista) return;
    const origem = palco.getBoundingClientRect();
    const m = paraMensagem(posicoes, { x: origem.left, y: origem.top }, { w: window.innerWidth, h: window.innerHeight }, window.devicePixelRatio, (id) => {
      const l = liveDe(id);
      return l !== undefined && temVideo(l);
    });
    layout.mandar(m);
  }
  function pedirEnvio(): void { if (aVista && quadro === 0) quadro = requestAnimationFrame(enviarLayout); }

  function desenhar(): void {
    const estado = armazem.estado;
    if (estado === undefined) return;
    const devolverFoco = guardarFoco();
    carregando.hidden = true;
    tirarPainelDeErro();
    acompanhar();
    vazio.hidden = estado.lives.length > 0;
    const pendente = clique.pendente();
    if (telaCheia() !== null || (pendente !== null && liveDe(pendente) === undefined)) clique.cancelar();

    for (const [id, peca] of pecas) if (!local.ids.includes(id)) { peca.elemento.remove(); pecas.delete(id); }
    let mumu = true; // uma Mumu por tela
    for (const l of estado.lives) {
      let peca = pecas.get(l.id);
      if (peca === undefined) { peca = criarPeca(l.id); pecas.set(l.id, peca); palco.append(peca.elemento); }
      atributo(peca.elemento, "aria-label", l.previa ? "Sua prévia" : `Live de ${l.nome}`);
      peca.elemento.classList.toggle("focada", l.id === focoMostrado(local));
      const falta = !temVideo(l) && !l.pequena && l.estado !== "pausada";
      lugarDoVideo(peca, l, mumu && falta);
      if (falta) mumu = false;
    }
    posicionar();
    for (const l of estado.lives) {
      pecas.get(l.id)?.barra.atualizar(l, {
        focado: focoMostrado(local) === l.id && (posicoes.preset === "foco" || posicoes.preset === "janelinha"),
        fixado: local.fixada === l.id,
        podeFocar: visiveis(local).length > 1,
        telaCheia: telaCheia() === l.id,
        atalhoPequena: estado.atalhoPequena,
        mostrarReacoes: estado.mostrarReacoes,
        animarEmotes: estado.animarEmotes,
      });
    }
    devolverFoco();
    if (reagirAoDesenhar !== null) { pecas.get(reagirAoDesenhar)?.barra.reagir(); reagirAoDesenhar = null; }

    if (local.entrouAgora !== null && apagarAviso === 0) apagarAviso = window.setTimeout(() => { apagarAviso = 0; local = limparAviso(local); if (aVista) desenharTopo(telaCheia()); }, 6000);
  }

  // ---------------------------------------------------------------- gestos, teclado e tamanho

  function tratarGesto(): void {
    const n = novoGesto(ultimoGesto, armazem.estado?.gesto ?? null);
    ultimoGesto = n.n;
    if (n.gesto === null) return;
    // em tela cheia e na janela pequena quem atende é a faixa solta (pedir `compor` daqui devolveria o mesmo gesto, sem fim)
    if (n.gesto.tipo === "reagir") {
      if (ondeReagir(liveDe(n.gesto.id), telaCheia()) === "barra") reagirAoDesenhar = n.gesto.id;
      return;
    }
    aplicarGesto(n.gesto, lives(), telaCheia(), clique, {
      telaCheia: (id) => void comandos.agir("telaCheia", { id }),
      trocar: (id, alvo) => { local = trocar(local, id, alvo); },
    });
  }

  armazem.aoMudar(() => {
    if (!aVista) return;
    acompanhar();
    tratarGesto();
    desenhar();
  });

  function aoTeclar(e: KeyboardEvent): void {
    if (e.defaultPrevented) return;
    const alvo = e.target instanceof Element ? e.target : null;
    if (alvo?.closest('dialog, [role="dialog"], [role="alertdialog"]')) return; // a pergunta aberta é dona do teclado
    const peca = alvo?.closest<HTMLElement>(".pl-peca")?.dataset["id"] ?? null;
    const cheia = telaCheia();
    const foco = alvo?.matches('input[type="range"]') ? "deslizante" : alvo?.matches('input[type="text"], textarea') ? "texto" : "peca";

    // trocar de lugar pelo teclado (pelo mouse é arrastando o vídeo)
    if (e.ctrlKey && !e.altKey && !e.metaKey && e.key.startsWith("Arrow") && peca !== null && cheia === null && foco === "peca") {
      e.preventDefault();
      const outra = vizinha(posicoes.pecas, peca, e.key as Direcao);
      if (outra !== null) { clique.cancelar(); mudar(trocar(local, peca, outra)); }
      return;
    }

    const t = teclaDoPalco(e.key, foco, e.ctrlKey || e.metaKey || e.altKey);
    if (t === null) return;
    const id = alvoDaTecla(t.tipo, { pecaFocada: peca, telaCheia: cheia, noPalco: visiveis(local), foco: focoMostrado(local) });
    if (id === null) return;
    e.preventDefault();
    if (t.tipo === "sair") void comandos.agir("tecla", { id, tecla: "esc" });
    else if (t.tipo === "telaCheia") void comandos.agir("telaCheia", { id });
    else if (t.tipo === "reagir") { if (!e.repeat) acoesDaBarra.reagir(id); }
    else if (t.tipo === "mudo") { if (liveDe(id)?.previa !== true) comandos.mudo(id); }
    else volumePorPassos(id, t.passos);
  }

  const observador = new ResizeObserver(() => { if (aVista && armazem.estado !== undefined) posicionar(); });
  observador.observe(palco);

  return {
    async abrir() {
      aVista = true;
      tirarPainelDeErro();
      layout.esquecer(); // o app esquece o layout ao recarregar e ao trocar de tela
      ultimoGesto = null; // o que já aconteceu no vídeo não se repete
      document.addEventListener("keydown", aoTeclar);
      window.addEventListener("resize", pedirEnvio);
      clearInterval(relogio); // abrir de novo sem ter saído não deixa dois relógios
      relogio = window.setInterval(() => { if (armazem.estado !== undefined) desenhar(); }, 30_000); // só o "há X min"
      try {
        await armazem.obter();
        ultimoGesto = novoGesto(null, armazem.estado?.gesto ?? null).n;
        desenhar();
      } catch (e) {
        carregando.hidden = true;
        tirarPainelDeErro();
        painelDeErro = erroComTentar(e, () => void this.abrir());
        raiz.append(painelDeErro);
      }
    },
    sair() {
      aVista = false;
      clique.cancelar();
      document.removeEventListener("keydown", aoTeclar);
      window.removeEventListener("resize", pedirEnvio);
      clearInterval(relogio);
      clearTimeout(apagarAviso);
      apagarAviso = 0;
      if (quadro !== 0) { cancelAnimationFrame(quadro); quadro = 0; }
      escrever(recusa, "");
      // nada de vídeo à vista fora do palco: a lista vazia sai na hora (sem esperar o quadro, a página já não está na tela)
      layout.esquecer();
      layout.mandar(paraMensagem({ ...posicoes, pecas: [] }, { x: 0, y: 0 }, { w: window.innerWidth, h: window.innerHeight }, window.devicePixelRatio, () => false));
    },
  };
}

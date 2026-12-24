// A carta em ênfase (plano 048, F7b, beta): clicar (ou Enter) numa carta do fichário a tira do bolso (voo curto até o centro, o bolso fica com a marca vazia) e, só ESSA carta, roda o motor Costura de verdade
// (entrada, foil, relevo, inclinação, lente). O motor é carregado na primeira vez e destruído ao fechar. À direita (embaixo, se a janela é estreita) um painel slim: nome, raridade, nível, moldura e marcos já liberados,
// "Tem desde" e cópias. As ações ficam em fila embaixo da carta (ícone e rótulo; o atalho de uma letra só na dica).
// INSPEÇÃO: apertar e arrastar na faixa externa da carta (~20%) a gira em 3D como se a mão a segurasse pela borda (até ±40°, o motor vivo acompanha o holo e a paralaxe); soltar volta com uma mola de ~350 ms; arrastar além de 70% da largura
// vira a carta ao verso (e de volta). É a única forma de virar: o clique nunca vira (o do motor é barrado). ZOOM: roda, pinça, botão, duplo clique no centro, Esc e um clique na carta ampliada (que sai do zoom). O zoom é a TELA CHEIA: a carta cresce até caber inteira na tela toda, com o que a arte põe para fora da moldura (as orelhas), sem passar do que a arte aguenta sem esticar (`zoomNitido`),
// e nunca cobre o botão de sair (no canto de cima à esquerda). Ampliada, a carta aparece inteira e centrada e segue viva, inclinando e brilhando com o mouse; a inspeção pelas bordas vale também ampliada (a carta gira em torno do centro dela). A imagem parada de alta resolução fica só de reserva, quando não há motor.
// Sons curtos e sintetizados (mudos quando o app manda: modo leve, sino, teste automático). Quem manda é o app: aqui só se mostra e se pede (as ações voltam pela tela).
// Nada roda com a carta fechada: quadros só durante um gesto de zoom ou uma animação, e todos os ouvintes saem pelo mesmo `AbortController`. A moldura vem da arte (`perfilMolduras`), nunca do CSS. Nenhum texto do app vira HTML.

import { forcaDaPuxada, proximidadeDoBuracoNegro } from "./buraco-negro-modelo";
import { ambienteDaCarta, buracoNegroPerto, buracoNegroPuxa, carregarAbertura, carregarMotor, criarNucleoDaAbertura, itemDaAbertura, montarAbertura, montarCarta, quandoMostrando, silenciarAbertura, somDaAberturaAcabou, somDaAberturaComeca, type NucleoDaRevelacao } from "./carta-motor";
import type { InsigniaDoPerfil, InsigniaQueFalta, ItemDaCarta } from "./contrato";
import { com, el } from "./dom";
import type { Atalho } from "./fichario-botoes-modelo";
import { rostoDaCarta, versoDaCarta } from "./fichario-carta";
import { dicaDaFalta, molduraLiberadas, nomeDaFalta, requisitoDaFalta, RARIDADES, textoCopias, textoDesde } from "./fichario-modelo";
import { panDaPosicao, somDeApresentar, sons, type Som } from "./fichario-sfx";
import { medirPainel, painelRefeito } from "./fichario-transicoes";
import { alternarZoom, ancorar, assentou, caixaComTransbordo, deslocamentoDoTransbordo, giroDaMao, LARGURA_NITIDA, naBorda, passouDoLimite, pinca, pincaQuerCheia, querNitida, SEM_TRANSBORDO, suavizar, VISTA_AJUSTADA, ZOOM_MIN_UTIL, ZOOM_NITIDO, zoomDaRoda, zoomNitido, zoomQueCabe, zoomSemCobrirCanto, zoomUtil, ZOOM_TETO, type Transbordo, type Vista } from "./fichario-zoom-modelo";
import type { DicaId } from "./fichario-gestos-modelo";
import { icone, type NomeDeIcone } from "./icones";
import { ligarSetasDoGrupo } from "./perfil-detalhe";
import { opcaoAtual, rotuloDoNivel } from "./perfil-modelo";
import { dataSegura, insigniaComMoldura, type Molduras } from "./perfil-pecas";
import { progressoDoAcabamento } from "./enfeites-bolso";
import { ACABAMENTOS } from "./enfeites-catalogo";
import { botaoDoGuia, fecharGuiaDoAtelie, guiaAberto } from "./atelie-guia";

export interface DadosDaEnfase {
  readonly insignia: InsigniaDoPerfil;
  /** É a própria pessoa: só ela usa, escolhe a moldura e move; o fichário de um amigo é só para ver. */
  readonly eu: boolean;
  readonly emUso: boolean;
  readonly posicao: number;
  readonly total: number;
  readonly molduras: Molduras;
  /**
   * O "★ Destaque" (spec 042, 7.8): ausente = o botão fica escondido (carta de amigo). `ativo`: esta carta está no destaque; `cheio`: já há 3 e esta não é uma delas, então o botão pergunta qual sai
   * (`atuais`: as 3 de agora). `alternar` põe ou tira esta carta; `trocar` põe esta no lugar de uma das 3.
   */
  readonly destaque?: { readonly ativo: boolean; readonly cheio: boolean; readonly atuais: readonly InsigniaDoPerfil[]; alternar(): void; trocar(sai: string): void };
  /** A escada de acabamentos da carta (spec 057): ausente = sem o Ateliê, carta de amigo ou carta sem escada. */
  readonly acabamento?: {
    /** O maior liberado (0 = original) e o que está em uso. */
    readonly liberado: number;
    readonly emUso: number;
    readonly passo: number;
    /** O passo do próximo; nulo = escada completa. */
    readonly proximo: number | null;
    /** O preço de +1 passo, em retalhos; nulo = completa. */
    readonly custo: number | null;
    readonly saldo: number;
    /** Nulo = deu certo; texto = o motivo da falha. */
    escolher(valor: number): Promise<string | null>;
    reforcar(): Promise<string | null>;
    /** O "?" do guia do Ateliê (quem sabe quem é a pessoa é a tela); ausente = sem o botão. */
    guia?(de: { readonly dono: Element; voltar(): HTMLElement | null }): void;
  };
}

export interface AcoesDaEnfase {
  usar(usar: boolean): void;
  /** `null` = acompanhar o nível; 0 = sem moldura; n = a moldura de nível n (só as liberadas). */
  moldura(escolha: number | null): void;
  /** O item do motor da carta; nulo = sem insígnia interativa. */
  carta(id: string): Promise<ItemDaCarta | null>;
  /** A imagem parada COMPLETA da carta (a grande ou a nítida), se já saiu; nunca a miniatura da grade esticada. */
  imagem(i: InsigniaDoPerfil): string | null;
  /** O item do motor, se a tela já o tem de antes (o bolso foi tocado): `undefined` = ainda não se sabe; `null` = a carta não tem insígnia interativa. Evita um voo sem saber o que mostrar. */
  itemPronto?(id: string): ItemDaCarta | null | undefined;
  /** A carta de verdade do bolso (o motor montado parado, com moldura, selos e arte): a ênfase a empresta para o voo (borda, selos e arte se movem juntos desde o primeiro quadro) e a devolve ao fechar. Ausente = o voo de sempre. */
  bolso?: { pegar(id: string): HTMLElement | null; devolver(id: string, no: HTMLElement): void };
  /** A imagem parada em alta resolução (para o zoom nítido); nulo = não deu, fica o motor vivo ampliado. */
  nitida(i: InsigniaDoPerfil): Promise<string | null>;
  /** Solta a imagem de alta resolução (a carta fechou). */
  liberarNitida(i: InsigniaDoPerfil): void;
  /** Fechou (Esc, fora, botão): a tela devolve o foco à carta. */
  aoFechar(): void;
  /** A carta assentou um passo (pousou, a entrada do motor acabou, a abertura foi desfeita): a tela avisa as dicas, que esperam a carta ficar parada por evento, sem consultar de tempos em tempos. Ausente = ninguém espera. */
  assentou?(): void;
  /** O modo leve das cartas: só a pessoa o liga (o botão da folha ou "Animações leves"). */
  leve(): boolean;
  /** O botão da folha: liga ou desliga o modo leve (o app lembra). Ausente = sem o botão. */
  alternarLeve?(): void;
  /** A escolha da pessoa (o botão); `leve()` também vale com o movimento reduzido do Windows. */
  leveLigado?(): boolean;
  /** Os sons ficam mudos? Sim com o app em modo leve, enquanto ele não disse como está (tocar numa live seria pior que não tocar), com o sino calado ou teste automático (`som` falso) e com movimento reduzido. */
  mudo(): boolean;
  /** A carta tem som próprio tocando (a abertura reprisada, ou o ambiente da carta única): a tela abaixa a ambiência do fichário para não somar duas camas. */
  somProprio?(tocando: boolean): void;
  /** A pessoa fez um dos gestos que as dicas da primeira vez ensinam (inclinar, virar, ampliar, guardar): a dica correspondente some. */
  gesto?(id: DicaId): void;
}

export interface Enfase {
  readonly elemento: HTMLElement;
  readonly id: string;
  atualizar(d: DadosDaEnfase): void;
  /** A imagem completa acabou de sair (a fila da tela terminou uma): entra com um fade curto se a carta ainda a espera. */
  repintar(): void;
  /** O modo leve mudou (o app avisou ou o Windows pediu menos movimento): o motor e a abertura passam para o modo novo na hora, sem remontar. */
  definirLeve(): void;
  /** Um aviso curto (a opção não ficou gravada, por exemplo) na própria carta, onde a pessoa está olhando; some sozinho. */
  aviso(texto: string): void;
  /** Devolve a carta ao bolso (voo de volta) e se desfaz; o motor some. */
  fechar(): void;
  /** A carta já pousou e a entrada do motor acabou: só então os gestos de inspeção valem (a dica da primeira vez espera por isto). */
  parada(): boolean;
  /** Um atalho de uma letra: faz o mesmo que o botão; falso = não se aplica agora. */
  atalho(a: Atalho): boolean;
  /** Esta carta vira ao ser arrastada até o fim (sem o motor ela é só imagem). */
  vira(): boolean;
  /** Se desfaz já, sem animação (a tela saiu). */
  destruir(): void;
}

const VOO_MS = 800; // tirar do bolso: em dois tempos (a carta desliza para fora do plástico, devagar o bastante para ser vista, e depois cresce e viaja até a ênfase)
const SAI_DO_BOLSO = 0.4; // a fração do voo em que a carta já saiu do plástico (o primeiro tempo): ~320 ms
const VOLTA_MS = 600; // guardar
const VOO_DA_FALTA_MS = 420; // o verso da que falta: um deslizar só
const ASSENTA_MS = 200;
/** A abertura que o motor já usa para cada raridade (o preset de motor-costura.js); igual a ela, o campo `abertura` do manifesto não conta como entrada própria. Mantenha igual ao preset. */
const ABERTURA_DA_RARIDADE: Readonly<Record<string, string>> = { comum: "linha", incomum: "linha", rara: "linha", ultrarara: "luz", unica: "constelacao" };
// A coreografia da abertura (a mesma família de curvas do resto do fichário): a carta voa e ASSENTA; só então o painel, as ações e o canto entram, um depois do outro, nunca durante o voo.
const ASSENTA = "cubic-bezier(.22, .8, .25, 1)";
const MOLA_DO_POUSO = "cubic-bezier(.3, 1.25, .5, 1)"; // o respiro de 1,2% quando ela pousa
const SAI = "cubic-bezier(.4, 0, .7, .2)"; // guardar: rápido no começo, some sem arrastar
const ARTE_ENTRA_EM = 0.7; // a fração do voo em que a arte (já decodificada) entra com a moldura, juntas
const ESPERA_MAX_DA_ARTE_MS = 1200; // depois de pousar, o painel espera a carta ficar visível por no máximo isto
const PAINEL_ENTRA_MS = 120, ACOES_ENTRAM_MS = 180, CANTO_ENTRA_MS = 260, CASCATA_MS = 40;

/** Ícone e rótulo de um botão da família (botoes.css); só troca os nós quando mudam, para não cortar a transição. */
function vestirBotao(b: HTMLElement, icon: NomeDeIcone, texto: string): void {
  if (b.dataset["veste"] === `${icon}|${texto}`) return;
  b.dataset["veste"] = `${icon}|${texto}`;
  b.replaceChildren(icone(icon), el("span", "bt-rotulo", texto));
}

function botao(papel: "primario" | "secundario", icon: NomeDeIcone, texto: string, foco: string, classe: string): HTMLButtonElement {
  const b = com(el("button", `bt bt-${papel} enf-botao ${classe}`), { type: "button", "data-foco": foco, "aria-label": texto, title: texto });
  vestirBotao(b, icon, texto);
  return b;
}

/** Os botões do canto (som, leve e o X): os utilitários na bandeja, a mesma do fichário. Sem `texto`, só o ícone. */
function botaoDoCanto(icon: NomeDeIcone, texto: string, rotulo: string, foco: string, classe: string): HTMLButtonElement {
  const b = com(el("button", `bt bt-util fich-ico ${classe}${texto === "" ? " bt-so-icone" : ""}`, undefined, [icone(icon), ...(texto === "" ? [] : [el("span", "bt-rotulo", texto)])]), { type: "button", "data-foco": foco, "aria-label": rotulo, title: rotulo });
  return b;
}

function rotular(b: HTMLElement, texto: string): void {
  b.setAttribute("aria-label", texto);
  b.title = texto;
}

/** Abre a carta de uma insígnia que a conta tem. `origem`: o bolso de onde ela sai (e para onde volta). */
export function abrirEnfase(origem: () => HTMLElement | null, dados: DadosDaEnfase, acoes: AcoesDaEnfase): Enfase {
  let d = dados;
  let fechada = false;
  let pousada = false;
  let revelada = false; // o painel, as ações e o canto já entraram (a carta assentou: pousou e está visível com a moldura)
  let tDoVoo = 0; // o instante em que o voo de ida começou (a arte entra com ~70% dele)
  let pulso: Animation | null = null; // a forma da carta respira se a arte demorar
  let animsDaRevelacao: Animation[] = [];
  let motorDaCarta: ReturnType<typeof montarCarta> = null;
  let item: ItemDaCarta | null = null;
  let emprestada: HTMLElement | null = null; // a carta do bolso que voa conosco (devolvida em `terminar`)
  let itemChegou = false;
  let pedidoDoItem: Promise<ItemDaCarta | null> | null = null; // a MESMA promessa para quem pede de novo antes da resposta chegar (o modo leve monta o motor no mesmo instante: sem isto ele via o item ainda nulo e ficava sem motor)
  let abertura: { nucleo: NucleoDaRevelacao; area: HTMLElement; passou: boolean } | null = null;
  let trocaPendente = false; // o acabamento mudou durante a abertura: a carta só monta de novo quando ela terminar ou for cortada
  let semMotor = false; // o motor não montou (falha de carga, carta sem insígnia interativa): só então o zoom usa a imagem nítida
  let entrando = false; // a entrada do motor está tocando (um clique a pula)
  let moldurasAbertas = false, trocandoAberto = false;
  let nivelLocal: number | null | undefined; // a moldura que a pessoa acabou de clicar, até o app confirmar
  let observador: ResizeObserver | null = null;
  let voando: Animation[] = [];
  const fim = new AbortController();
  const ouve = { signal: fim.signal };
  const temporizadores = new Set<number>();
  const depois = (f: () => void, ms: number): number => { const t = window.setTimeout(() => { temporizadores.delete(t); f(); }, ms); temporizadores.add(t); return t; };

  const raiz = com(el("div", "enf aguarda"), { role: "dialog", "aria-modal": "true", "aria-label": `Insígnia ${d.insignia.nome}`, tabindex: "-1" }); // tabindex -1: clicar na carta (que não recebe foco) deixa o foco na ênfase, e Esc continua valendo
  const veu = el("div", "enf-veu");
  const palco = el("div", "enf-palco");
  const voo = el("div", "enf-voo");
  const sombra = el("div", "enf-sombra");
  const giro = el("div", "enf-giro"); // a inspeção inclina ESTE nível (3D); o zoom mexe na carta dentro dele: os dois nunca brigam pelo mesmo transform
  const carta = el("div", `enf-carta`);
  carta.dataset["raridade"] = d.insignia.raridade;
  const img = el("img", "enf-img");
  img.alt = ""; img.draggable = false;
  const imgNitida = el("img", "enf-img-nitida");
  imgNitida.alt = ""; imgNitida.draggable = false;
  const rosto = rostoDaCarta(d.insignia.arte);
  rosto.classList.add("enf-rosto");
  const hospedeiro = el("div", "enf-motor");
  carta.append(rosto, img, hospedeiro, imgNitida);
  giro.append(carta);
  voo.append(sombra, giro);

  const fechar = botaoDoCanto("falha", "", "Guardar (Esc)", "fechar-enfase", "enf-fechar");
  const sairDoZoom = botaoDoCanto("lupaMenos", "", "Voltar ao normal (Esc)", "enf-sair-zoom", "enf-sair-zoom"); // só existe na tela cheia do zoom, discreto no canto
  sairDoZoom.hidden = true;
  const centro = el("div", "enf-centro"); // o quadro da carta: depois que ela pousa, a inclinação e as orelhas são cortadas um pouco além da borda dele, nunca por cima dos botões (o zoom de tela cheia não é cortado aqui)
  const cantoNo = el("div", "enf-canto bandeja", undefined, [el("span", "fio"), fechar]);
  const acoesNo = el("div", "enf-acoes");
  const painel = com(el("aside", "enf-painel"), { "aria-label": "Sobre a insígnia" });
  const avisoNo = com(el("p", "enf-aviso"), { role: "alert" });
  let esperaDoAviso = 0;
  function avisar(texto: string): void { avisoNo.textContent = texto; avisoNo.hidden = false; window.clearTimeout(esperaDoAviso); esperaDoAviso = window.setTimeout(() => { avisoNo.hidden = true; }, 7000); }
  avisoNo.hidden = true;
  centro.append(voo);
  const colunaNo = el("div", "enf-coluna", undefined, [avisoNo, painel]); // largo: a coluna da direita; estreito: embaixo das ações
  palco.append(centro, acoesNo, colunaNo, cantoNo, sairDoZoom); // a ordem do Tab: a carta, as ações (embaixo dela), o painel e, por último, o canto (som, leve e o X)
  raiz.append(veu, palco);

  const leveAgora = (): boolean => acoes.leve();
  const tocarSom = (som: Som, pan?: number): void => { sons.tocar(som, acoes.mudo(), pan); buracoNegroPuxa(forcaDaPuxada(som)); }; // o buraco negro da Mumu brilhante (se o ambiente dela toca) puxa o som de leve
  /** O pan sutil da posição do bolso na janela (a carta sai e volta do lado onde está). */
  const panDoBolso = (): number | undefined => { const b = origem(); if (b === null || !b.isConnected || window.innerWidth <= 0) return undefined; const r = b.getBoundingClientRect(); return panDaPosicao((r.left + r.width / 2) / window.innerWidth); };

  // ---------------------------------------------------------------- imagem parada e o ícone da moldura (no painel, nunca sobre a carta)

  /** A carta tem entrada própria (a Mumu brilhante: o buraco negro e o momento contínuo)? Então nenhuma imagem parada aparece antes dela: o motor já abre tocando a entrada. */
  // só o campo `abertura` é uma entrada própria. O `momento` (a luz que apaga ao inclinar, a lente) é comportamento da carta já aberta: contá-lo aqui fazia a Peak e a streamer rodarem a entrada do motor POR CIMA da carta do bolso (com a GPU o aquecimento acaba no meio do voo): a carta sumia, vinha vazia e piscava, e sem a emprestada nenhuma imagem parada era permitida
  const temEntradaPropria = (): boolean => { if (item === null) return false; const a = item.manifest["abertura"]; return typeof a === "string" && a !== ABERTURA_DA_RARIDADE[d.insignia.raridade]; }; // escrever no manifesto a abertura que a raridade já traz (a Maga: "luz") não é entrada própria; só a que difere do preset
  /**
   * A imagem parada só entra se for a carta COMPLETA e se a carta não tem entrada própria. Antes de saber (o item ainda não chegou) só a forma da carta aparece; nunca a miniatura da grade nem o rosto de 72 px esticados.
   * Sem motor (não montou, ou a carta não tem insígnia interativa) a imagem é o que há para mostrar.
   */
  function imagemPermitida(): boolean {
    if (semMotor) return true;
    if (!itemChegou) return false;
    return item === null || !temEntradaPropria();
  }

  let imagemMostrada: string | null = null;
  let vezDaImagem = 0;
  function pintarImagem(): void {
    const url = acoes.imagem(d.insignia);
    const quer = url !== null && imagemPermitida() ? url : null;
    if (quer === imagemMostrada) return;
    if (quer === null) {
      if (imagemMostrada !== null && !semMotor) return; // já aparece: não some por um intervalo da fila
      carta.classList.toggle("so-rosto", semMotor && url === null); // sem motor e sem imagem alguma: o rosto pequeno é o que existe
      tentarRevelar();
      return;
    }
    const vez = ++vezDaImagem;
    img.src = quer;
    // só entra decodificada, e a imagem parada JÁ É a carta completa (arte e moldura): ela e a moldura entram juntas num fade de 180 ms, com ~70% do voo (ou já, se o voo passou disso). Até lá o voo mostra só a forma da carta.
    const mostrar = (): void => {
      if (fechada || vez !== vezDaImagem) return;
      const primeira = !carta.classList.contains("com-imagem");
      carta.classList.add("com-imagem");
      if (!primeira) return; // a completa trocou a anterior: sem novo fade
      pulso?.cancel(); pulso = null;
      carta.classList.add("forma-fica"); // a forma só sai de baixo quando a arte termina de entrar
      const a = img.animate([{ opacity: 0 }, { opacity: 1 }], { duration: leveAgora() ? 120 : 180, easing: ASSENTA });
      a.onfinish = a.oncancel = () => carta.classList.remove("forma-fica");
      tentarRevelar();
    };
    void img.decode().catch(() => undefined).then(() => {
      if (fechada || vez !== vezDaImagem) return;
      imagemMostrada = quer;
      carta.classList.remove("so-rosto");
      const falta = !pousada && tDoVoo > 0 && !leveAgora() ? ARTE_ENTRA_EM * VOO_MS - (performance.now() - tDoVoo) : 0;
      if (falta > 0 && !carta.classList.contains("com-imagem")) depois(mostrar, falta);
      else mostrar();
    });
  }

  // ---------------------------------------------------------------- o assentar: o painel só entra com a carta pousada E visível com a moldura

  /** A carta já aparece inteira (a imagem parada, que é a carta completa com a moldura, ou o motor) ou não há o que esperar (sem motor e sem imagem alguma). */
  const cartaVisivel = (): boolean => carta.classList.contains("com-imagem") || carta.classList.contains("com-bolso") || carta.classList.contains("motor-pronto") || (semMotor && carta.classList.contains("so-rosto"));

  function tentarRevelar(): void {
    if (!revelada && !fechada && pousada && cartaVisivel()) revelar();
  }

  /**
   * Pousou e a carta está visível: o painel desliza (+120 ms), os botões entram em cascata (+180 ms), o canto (+260 ms) e só então o foco e o aviso às dicas. O modo leve (e o movimento reduzido): sem voo, tudo junto num fade de 130 ms depois da carta.
   * Tudo por WAAPI com `fill: backwards` (o estado de espera é a classe `aguarda`, que sai aqui): nada fica preso no DOM depois.
   */
  function revelar(): void {
    if (revelada || fechada) return;
    revelada = true;
    sincronizarSomProprio(); // a carta única: o ambiente dela sobe com a carta à mostra
    tocarSom(somDeApresentar(d.insignia.raridade), panDoBolso()); // a apresentação: a carta inteira (arte e moldura) acabou de aparecer; o `pegar` já foi no voo, 300 a 400 ms antes
    pulso?.cancel(); pulso = null;
    raiz.classList.remove("aguarda");
    let fimMs: number;
    if (leveAgora()) {
      for (const n of [painel, acoesNo, cantoNo]) animsDaRevelacao.push(n.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 130, easing: "ease-out", fill: "backwards" }));
      fimMs = 130;
    } else {
      const largo = raiz.getBoundingClientRect().width >= 860; // a coluna fica à direita: o painel vem de lado; no estreito, de baixo
      animsDaRevelacao.push(painel.animate([{ opacity: 0, transform: largo ? "translateX(12px)" : "translateY(8px)" }, { opacity: 1, transform: "none" }], { duration: 240, delay: PAINEL_ENTRA_MS, easing: ASSENTA, fill: "backwards" }));
      [...acoesNo.children].filter((b) => !(b as HTMLElement).hidden).forEach((b, i) => {
        animsDaRevelacao.push(b.animate([{ opacity: 0, transform: "translateY(6px) scale(.96)" }, { opacity: 1, transform: "none" }], { duration: 200, delay: ACOES_ENTRAM_MS + i * CASCATA_MS, easing: ASSENTA, fill: "backwards" }));
      });
      animsDaRevelacao.push(cantoNo.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 180, delay: CANTO_ENTRA_MS, easing: ASSENTA, fill: "backwards" }));
      fimMs = CANTO_ENTRA_MS + 180;
    }
    depois(() => {
      animsDaRevelacao = [];
      if (fechada) return;
      // só agora o foco vai para o X (antes ficava na própria ênfase, onde o Esc já vale), salvo se a pessoa já foi para outro botão
      if (document.activeElement === raiz || document.activeElement === document.body) fechar.focus({ preventScroll: true });
      acoes.assentou?.(); // as dicas esperam a carta parada por evento: agora ela está
    }, fimMs);
  }

  function nivelMostrado(): number {
    if (nivelLocal !== undefined) return nivelLocal === null ? Math.max(0, Math.trunc(d.insignia.nivel)) : nivelLocal;
    const m = d.insignia.moldura;
    const alc = Math.max(0, Math.trunc(d.insignia.nivel));
    return m === null ? alc : Math.max(0, Math.min(Math.trunc(m), alc));
  }

  /**
   * A moldura de nível NÃO fica sobre a carta (nem selo, nem borda: nada estraga a arte): é um ícone pequeno (o avatar da insígnia com a borda do nível) no painel, junto de "Moldura".
   * O nó é o mesmo a vida toda da carta (o painel se refaz, ele é posto de novo na linha); trocar de moldura cruza um fade curto dentro dele.
   */
  const selo = el("span", "enf-moldura-selo");
  let moldaDe = -1;
  function pintarMoldura(animar = false): void {
    const n = nivelMostrado();
    if (n === moldaDe) return;
    moldaDe = n;
    const velhos = [...selo.children] as HTMLElement[];
    const novo = n > 0 ? insigniaComMoldura(d.insignia, d.molduras, 40, n) : null; // 40 = o lado do .enf-moldura-icone: com 56 o miolo (--lado) passava da caixa de 40 px e o ícone saía maior e deslocado
    if (novo !== null) { novo.classList.add("enf-moldura-icone"); selo.append(novo); }
    selo.hidden = n <= 0 && velhos.length === 0;
    if (animar && !leveAgora()) {
      novo?.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 220, easing: "ease-out" });
      for (const v of velhos) { const a = v.animate([{ opacity: 1 }, { opacity: 0 }], { duration: 220, fill: "forwards" }); a.onfinish = () => { v.remove(); selo.hidden = selo.childElementCount === 0; }; }
    } else { for (const v of velhos) v.remove(); selo.hidden = selo.childElementCount === 0; }
  }

  // ---------------------------------------------------------------- o motor

  function pedirItem(): Promise<ItemDaCarta | null> {
    pedidoDoItem ??= lerItem();
    return pedidoDoItem;
  }

  async function lerItem(): Promise<ItemDaCarta | null> {
    try { item = await acoes.carta(d.insignia.id); } catch { item = null; }
    itemChegou = true;
    if (!fechada) { atualizarAcoes(); pintarImagem(); } // sem insígnia interativa não há abertura para rever; e agora se sabe se a imagem parada pode aparecer
    return item;
  }

  function terminarEntrada(): void {
    entrando = false;
    carta.classList.remove("entrando");
    acoes.assentou?.();
  }

  /** Monta o motor e toca a entrada. `entrada` falso (voltar de "Rever a abertura", ou pular) mostra a carta já pronta. */
  let montando = false; // a carta com entrada própria monta o motor já no voo; a aterrissagem não pode montá-lo de novo
  async function montarMotor(entrada = true): Promise<void> {
    if (fechada || motorDaCarta !== null || abertura !== null || montando) return;
    montando = true;
    let pronto = false, it: ItemDaCarta | null = null;
    try { [pronto, it] = await Promise.all([carregarMotor(), pedirItem()]); } finally { montando = false; }
    if (fechada || abertura !== null || motorDaCarta !== null) return;
    if (!pronto || it === null) { semMotor = true; pintarImagem(); return; }
    // o motor mede a largura da carta (offsetWidth: o voo, que é só transform, não a muda): ela já está no tamanho final
    const motor = montarCarta(hospedeiro, it, leveAgora());
    if (motor === null) { semMotor = true; pintarImagem(); return; }
    semMotor = false;
    motorDaCarta = motor;
    carta.classList.add("com-motor");
    if (typeof motor.abrir === "function") {
      if (entrada) { entrando = true; carta.classList.add("entrando"); }
      // a imagem parada só sai de baixo quando o motor aparece (ele fica escondido enquanto aquece); a entrada em seguida. Sem entrada (pular), o abrir({ pular }) mostra a carta pronta e já libera a fila dos foils (antes eles esperavam 3 s)
      const tocou = motor.abrir(entrada ? undefined : { pular: true }).catch(() => undefined);
      // o motor só aparece depois do relevo e do tecido prontos (ele os prepara escondido, com a imagem parada, que já é a carta completa com a moldura, por baixo): a troca é um cruzamento de 160 ms, sem a moldura chegar depois da arte
      void quandoMostrando(hospedeiro).then(async () => {
        if (fechada || motorDaCarta !== motor) return;
        if (emprestada !== null) {
          // a carta do bolso só sai depois de a viva ter pintado de verdade: o motor aparece (palco visível, relevo, tecido e imagens prontos) e passam dois quadros inteiros; se ele não ficou pronto, a do bolso continua
          for (let n = 0; n < 100 && !fechada && motorDaCarta === motor && !motorAparece(hospedeiro); n++) await new Promise<void>((ok) => window.setTimeout(ok, 100)); // motor lento: a do bolso espera (até 10 s) e continua se ele nunca ficar pronto
          if (!motorAparece(hospedeiro)) return;
          await doisQuadros();
          if (fechada || motorDaCarta !== motor || !motorAparece(hospedeiro)) return;
        }
        carta.classList.add("motor-pronto"); tentarRevelar();
        if (!entrada) carta.classList.add("bolso-sai"); // sem entrada própria a carta viva já é a carta inteira: a do bolso sai na hora
      });
      await tocou;
      if (!entrada && emprestada !== null && !fechada && motorDaCarta === motor) terminarEntrada();
      if (entrada && !fechada && motorDaCarta === motor) {
        terminarEntrada();
        // com a entrada própria (o buraco negro) a carta do bolso fica por baixo, dando a moldura e os selos, até a entrada acabar e a viva ter a moldura inteira
        if (emprestada !== null) { await doisQuadros(); if (!fechada && motorDaCarta === motor) carta.classList.add("bolso-sai"); }
      }
    } else {
      depois(() => { if (!fechada && motorDaCarta !== null) { carta.classList.add("motor-pronto"); tentarRevelar(); } }, 420);
    }
  }

  /** O motor vivo já está à mostra (o palco não está mais escondido). */
  function motorAparece(host: HTMLElement): boolean {
    const casa = host.firstElementChild as (HTMLElement & { shadowRoot: ShadowRoot | null }) | null;
    const palco = casa?.shadowRoot === null || casa?.shadowRoot === undefined ? null : [...casa.shadowRoot.children].find((n): n is HTMLElement => n instanceof HTMLDivElement) ?? null;
    return palco !== null && palco.isConnected && palco.style.visibility !== "hidden";
  }
  const doisQuadros = (): Promise<void> => new Promise((ok) => requestAnimationFrame(() => requestAnimationFrame(() => requestAnimationFrame(() => ok()))));

  function soltarMotor(): void {
    if (motorDaCarta !== null) { try { motorDaCarta.destruir(); } catch { /* já destruída */ } motorDaCarta = null; }
    hospedeiro.replaceChildren();
    carta.classList.remove("com-motor", "motor-pronto");
    entrando = false;
    carta.classList.remove("entrando");
  }

  /** Um clique durante a entrada (~3,5 s) a pula: o motor sobe de novo já parado na carta pronta (só neste caso o motor é montado outra vez). */
  function pularEntrada(): void {
    if (!entrando || motorDaCarta === null) return;
    soltarMotor();
    void montarMotor(false);
  }

  // ---------------------------------------------------------------- "Rever a abertura"

  /**
   * O som próprio da carta (o mesmo `revelacao-som.js` de quando ela é ganha, sem nada novo): o ambiente da carta única enquanto ela está à mostra (sobe e sai com fade) e, no rever, a música da raridade e o
   * som da revelação presos à animação. Mudo como os outros sons (botão, modo leve/sem permissão/movimento reduzido, página escondida); com som próprio tocando, a ambiência do fichário abaixa. Idempotente.
   */
  const podeSoar = (): boolean => !acoes.mudo() && sons.ligado && !document.hidden;
  function sincronizarSomProprio(): void {
    const soa = !fechada && podeSoar();
    const emAbertura = abertura !== null;
    const unica = d.insignia.raridade === "unica";
    ambienteDaCarta(soa && revelada && !emAbertura && unica); // durante o rever a abertura traz o ambiente dela (o mesmo): nunca dois
    if (emAbertura && !soa) silenciarAbertura();
    acoes.somProprio?.(soa && revelada && (emAbertura || unica));
  }
  document.addEventListener("visibilitychange", sincronizarSomProprio, ouve);

  async function reverAbertura(): Promise<void> {
    if (abertura !== null) { voltarDaAbertura(); return; }
    const [pronto, it] = await Promise.all([carregarAbertura(), pedirItem()]);
    if (fechada || !pronto || it === null || abertura !== null) return;
    soltarMotor();
    esconderNitida();
    const area = el("div", "enf-abertura");
    carta.append(area);
    carta.classList.add("em-abertura");
    const { verso, frente } = montarAbertura(area);
    somDaAberturaComeca(); // o ambiente da carta cede a vez à abertura
    const terminou = (): void => {
      if (abertura !== null) abertura.passou = true;
      atualizarAcoes();
      if (trocaPendente) depois(() => { if (trocaPendente && abertura !== null) voltarDaAbertura(); }, 900); // um instante para ver o fim
    };
    const nucleo = criarNucleoDaAbertura(verso, frente, terminou, terminou, podeSoar);
    if (nucleo === null) { somDaAberturaAcabou(); area.remove(); carta.classList.remove("em-abertura"); sincronizarSomProprio(); void montarMotor(false); return; }
    abertura = { nucleo, area, passou: false };
    nucleo.definirLeve(leveAgora());
    nucleo.apresentar(itemDaAbertura(it));
    sincronizarSomProprio();
    atualizarAcoes();
    await Promise.race([nucleo.pronta(), new Promise((ok) => depois(() => ok(undefined), 6000))]);
    if (fechada || abertura === null || abertura.nucleo !== nucleo) return;
    nucleo.clicar();
  }

  function pararAbertura(): void {
    const a = abertura;
    if (a === null) return;
    abertura = null;
    acoes.assentou?.();
    try { a.nucleo.parar(); a.nucleo.destruirInsignia(); a.nucleo.zerar(); } catch { /* já parada */ }
    a.area.remove();
    carta.classList.remove("em-abertura");
    somDaAberturaAcabou(); // corta a música e o ambiente da abertura que ainda estavam agendados
    sincronizarSomProprio(); // a única volta ao ambiente dela; as outras, à ambiência do fichário
  }

  function voltarDaAbertura(): void {
    if (abertura === null) return;
    pararAbertura();
    atualizarAcoes();
    if (trocaPendente) trocarAcabamento(); else void montarMotor(false);
  }

  // ---------------------------------------------------------------- zoom

  let vista: Vista = VISTA_AJUSTADA; // o que está na tela
  let alvo: Vista = VISTA_AJUSTADA; // para onde a roda e os botões levam
  let quadro = 0, ultimoQuadro = 0, esperaAssentar = 0;
  let nitidaAgora = false, nitidaPedida = 0;

  /** O tamanho da carta ajustada e o centro dela na tela: o voo nunca leva a transformação do zoom (ela é da carta), então a medida vale mesmo ampliada. */
  let baseMedida: { w: number; h: number; cx: number; cy: number } | null = null;
  let telaCache: { cx: number; cy: number } | null = null;
  /** O centro da tela (a ênfase toda): para onde a carta vai ao ampliar. Guardado junto da medida da carta. */
  function telaMedida(): { cx: number; cy: number } {
    if (telaCache === null) { const r = raiz.getBoundingClientRect(); telaCache = { cx: r.left + r.width / 2, cy: r.top + r.height / 2 }; }
    return telaCache;
  }
  /** Guardada: medir a cada movimento do mouse forçaria o layout da página (com o motor mexendo em variáveis a cada quadro, custava tarefas longas). Some quando a janela ou o painel mudam. */
  function medidaBase(): { w: number; h: number; cx: number; cy: number } {
    if (baseMedida === null) { const r = voo.getBoundingClientRect(); baseMedida = { w: r.width, h: r.height, cx: r.left + r.width / 2, cy: r.top + r.height / 2 }; }
    return baseMedida;
  }

  function aplicarVista(): void {
    const parada = vista.s === 1 && vista.x === 0 && vista.y === 0;
    carta.style.transform = parada ? "" : `translate(${vista.x.toFixed(2)}px, ${vista.y.toFixed(2)}px) scale(${vista.s.toFixed(4)})`;
    const amp = alvo.s > 1.01;
    if (amp !== raiz.classList.contains("ampliada")) { // só quando muda: mexer em atributo a cada quadro invalidaria o estilo da página inteira
      raiz.classList.toggle("ampliada", amp);
      ampliar.setAttribute("aria-pressed", String(amp));
      vestirBotao(ampliar, amp ? "lupaMenos" : "lupa", amp ? "Voltar" : "Ampliar");
      rotular(ampliar, amp ? "Voltar ao normal (Esc)" : "Ampliar a insígnia (Z)");
      // tela cheia: a coluna (ações e painel) e o canto saem do caminho; só fica o controle discreto para sair, e o foco vai para ele (o botão que tinha o foco sumiu)
      acoesNo.inert = amp; colunaNo.inert = amp; cantoNo.inert = amp; sairDoZoom.hidden = !amp;
      const eraNosControles = acoesNo.contains(document.activeElement) || colunaNo.contains(document.activeElement) || cantoNo.contains(document.activeElement) || document.activeElement === sairDoZoom;
      if (eraNosControles || document.activeElement === document.body) (amp ? sairDoZoom : ampliar.hidden ? fechar : ampliar).focus({ preventScroll: true }); // sem zoom possível o botão de ampliar está escondido: o foco vai para o X, nunca para o corpo da página
    }
    const pleno = alvo.s > 1.01 || vista.s > 1.005; // sem o corte do quadro enquanto a carta ainda cresce ou encolhe
    if (pleno !== raiz.classList.contains("zoom-pleno")) raiz.classList.toggle("zoom-pleno", pleno);
  }

  function andarComOLaco(t: number): void {
    quadro = 0;
    const dt = Math.min(48, t - ultimoQuadro);
    ultimoQuadro = t;
    const proximo: Vista = { s: suavizar(vista.s, alvo.s, dt, 60), x: suavizar(vista.x, alvo.x, dt, 60), y: suavizar(vista.y, alvo.y, dt, 60) };
    if (assentou(proximo, alvo)) { vista = alvo; aplicarVista(); agendarAssentar(); return; }
    vista = proximo;
    aplicarVista();
    quadro = requestAnimationFrame(andarComOLaco);
  }

  /** Muda o alvo do zoom. Sem animação (modo leve) vai direto; com ela, o laço de quadros anda só até chegar e para. */
  function irPara(pedido: Vista, direto = false): void {
    // o zoom é tudo ou nada: pedir mais que o ajuste leva a carta à tela cheia (a carta inteira, no centro da tela; as orelhas só se couberem); pedir menos do que já está volta ao ajuste (roda ou pinça para dentro)
    const cheia = pedido.s > 1.01 && teto() > 1.01 && (alvo.s <= 1.01 || pedido.s >= alvo.s - 0.001);
    const b = medidaBase(), t = telaMedida();
    const s = teto(), desloca = deslocamentoDoTransbordo(b.w, b.h, s, { ...tetoForaUsado, b: 0 }); // com orelhas em cima a carta desce, para a caixa com elas ficar no centro; a folga de baixo do motor só entra na conta do teto, não anda a carta
    const novo: Vista = cheia ? { s, x: t.cx - b.cx + desloca.x, y: t.cy - b.cy + desloca.y } : { s: 1, x: 0, y: 0 };
    alvo = novo;
    // enquanto a vista anda, a carta vai numa camada própria (o navegador só move e escala a imagem pronta em vez de repintar o motor inteiro a cada quadro: eram dezenas de tarefas longas sem GPU); assentando, o will-change sai e ela se repinta uma vez, nítida, no tamanho final
    if (carta.style.willChange === "") carta.style.willChange = "transform";
    window.clearTimeout(esperaAssentar);
    if (direto || leveAgora()) {
      vista = alvo;
      if (quadro !== 0) { cancelAnimationFrame(quadro); quadro = 0; }
      aplicarVista();
      agendarAssentar();
      return;
    }
    if (quadro === 0) { ultimoQuadro = performance.now(); quadro = requestAnimationFrame(andarComOLaco); }
  }

  function agendarAssentar(): void {
    window.clearTimeout(esperaAssentar);
    esperaAssentar = window.setTimeout(assentarGesto, ASSENTA_MS);
  }

  /** O gesto assentou. Com o motor vivo nada muda (a carta ampliada segue inclinando e brilhando); sem motor, a imagem parada de alta resolução entra no lugar da pequena e sai ao ajustar. */
  function assentarGesto(): void {
    if (fechada) return;
    carta.style.willChange = "";
    if (alvo.s <= 1.01) acoes.assentou?.(); // saiu do zoom: a dica que esperava pode vir
    const quer = semMotor && motorDaCarta === null && nitidoEm(vista.s, nitidaAgora) && abertura === null;
    if (quer && !nitidaAgora) void mostrarNitida();
    else if (!quer && nitidaAgora && !nitidoEm(vista.s, true)) esconderNitida();
  }

  async function mostrarNitida(): Promise<void> {
    const vez = ++nitidaPedida;
    let url: string | null = null;
    try { url = await acoes.nitida(d.insignia); } catch { url = null; }
    if (fechada || vez !== nitidaPedida || url === null || !nitidoEm(vista.s, true) || abertura !== null) return;
    if (imgNitida.src !== url) imgNitida.src = url;
    try { await imgNitida.decode(); } catch { /* o navegador mostra quando carregar */ }
    if (fechada || vez !== nitidaPedida || !nitidoEm(vista.s, true)) return;
    nitidaAgora = true;
    carta.classList.add("nitida");
  }

  function esconderNitida(): void {
    nitidaPedida++;
    if (!nitidaAgora && !carta.classList.contains("nitida")) return;
    nitidaAgora = false;
    carta.classList.remove("nitida");
  }

  const ampliar = botao("secundario", "lupa", "Ampliar", "enf-ampliar", "enf-ampliar");
  ampliar.setAttribute("aria-pressed", "false");

  // ---- o zoom é o modo tela cheia: a carta cresce até caber INTEIRA na tela toda (mesma proporção), com uma folga para a inclinação do motor e uma margem; o teto também respeita a arte (`zoomNitido`) e o botão de sair, e abaixo de `ZOOM_MIN_UTIL` o zoom some. Mede de novo só quando a medida da carta ou a janela muda.
  const MARGEM_DA_TELA = 16, FOLGA_DA_INCLINACAO = 1.06, ZOOM_DA_TELA_MAX = 4; // a quina que vem para perto da câmera cresce uns 5%: sem a folga a carta inclinada passaria da tela
  const ZOOM_COM_FORA_MIN = 0.95;
  const CANTO_DO_SAIR = 56; // o botão de sair (36 px a 10 px das bordas) e um respiro: a carta ampliada nunca chega a este quadrado do canto de cima à esquerda
  const BAIXO_DO_MOTOR = 0.025; // o motor desce a carta 2,5% (translateY) ao abrir: a borda de baixo também vai um pouco além
  const ORELHAS = 0.15; // as orelhas da moldura sobem 11,6% da altura da carta (158 de 1400 em motor-costura.js) e a sombra delas anda ao inclinar: 15% com folga
  let tetoDe: object | null = null, tetoFora: Transbordo | null = null, tetoForaUsado: Transbordo = SEM_TRANSBORDO, tetoZ = ZOOM_TETO;
  let foraDe: { readonly motor: object; readonly fora: Transbordo } | null = null;
  /** O que a arte desta carta põe para fora da moldura. Só o motor sabe (as orelhas são do desenho da moldura): sem motor, a imagem parada é a carta e nada passa dela. */
  function transbordo(): Transbordo {
    if (motorDaCarta === null) return SEM_TRANSBORDO;
    if (foraDe === null || foraDe.motor !== motorDaCarta) {
      const dentro = (hospedeiro.firstElementChild as (Element & { shadowRoot: ShadowRoot | null }) | null)?.shadowRoot ?? null;
      foraDe = { motor: motorDaCarta, fora: { t: dentro?.querySelector(".ors") != null ? ORELHAS : 0, b: BAIXO_DO_MOTOR, l: 0, r: 0 } }; // o motor desce toda carta 2,5%; só as de orelhas sobem além do topo
    }
    return foraDe.fora;
  }
  /** O maior zoom em que a carta inteira cabe na tela (o palco todo, sem a coluna nem os botões, que saem do caminho ao ampliar), sem cobrir o botão de sair e sem passar do que a arte aguenta sem esticar. Conta o que ela põe para fora da moldura (orelhas, a descida do motor) só quando isso custa pouco (`ZOOM_COM_FORA_MIN` do corpo); senão é o corpo, e o que passa da borda fica cortado só enquanto ampliada. */
  function teto(): number {
    const b = medidaBase(), fora = transbordo();
    if (tetoDe !== b || tetoFora !== fora) {
      tetoDe = b; tetoFora = fora;
      const q = raiz.getBoundingClientRect();
      const conta = (f: Transbordo): number => {
        const caixa = caixaComTransbordo(b.w * FOLGA_DA_INCLINACAO, b.h * FOLGA_DA_INCLINACAO, f);
        return Math.min(zoomQueCabe(b.w, b.h, (q.width - 2 * MARGEM_DA_TELA) / FOLGA_DA_INCLINACAO, (q.height - 2 * MARGEM_DA_TELA) / FOLGA_DA_INCLINACAO, f), zoomSemCobrirCanto(caixa.w, caixa.h, q.width, q.height, CANTO_DO_SAIR));
      };
      // o zoom conta o que a arte põe para fora só quando isso quase não custa (a conta com ele fica a ZOOM_COM_FORA_MIN do corpo e ainda amplia de forma útil); senão amplia pelo corpo da carta e as orelhas podem passar da borda da tela, só enquanto ampliada.
      // A regra é relativa (não um limiar solto) para uma janela maior nunca ampliar menos que uma menor
      const corpo = conta(SEM_TRANSBORDO), comFora = conta(fora);
      tetoForaUsado = fora !== SEM_TRANSBORDO && comFora > ZOOM_MIN_UTIL && comFora >= corpo * ZOOM_COM_FORA_MIN ? fora : SEM_TRANSBORDO;
      tetoZ = Math.max(1, Math.min(ZOOM_DA_TELA_MAX, conta(tetoForaUsado), zoomNitido(LARGURA_NITIDA, b.w, window.devicePixelRatio || 1)));
    }
    return tetoZ;
  }

  let zoomPossivel = true;
  /** O zoom só existe se ampliar mostra algo (teto acima de `ZOOM_MIN_UTIL`): senão o botão, a roda, o duplo clique, a pinça e a dica dele saem. */
  function atualizarZoomPossivel(): void {
    const p = teto() > ZOOM_MIN_UTIL;
    zoomPossivel = p;
    if (ampliar.hidden === p) { ampliar.hidden = !p; if (!p && document.activeElement === ampliar) fechar.focus({ preventScroll: true }); }
    raiz.classList.toggle("sem-zoom", !p);
  }

  /** A janela mudou com a carta ampliada: a tela cheia de antes não serve mais. Mede de novo e leva a carta ao tamanho e ao centro da tela de agora (ou ao ajuste, se a tela já não deixa ampliar). */
  function reencaixar(): void {
    baseMedida = null; telaCache = null; tetoDe = null;
    if (!pousada || fechada) return;
    atualizarZoomPossivel();
    if (alvo.s <= 1.01) return;
    if (!zoomPossivel) { irPara(VISTA_AJUSTADA, true); esconderNitidaSeAjustou(); return; }
    irPara({ s: ZOOM_DA_TELA_MAX + 1, x: 0, y: 0 }, true);
    if (alvo.s <= 1.01) esconderNitidaSeAjustou();
  }

  /** A imagem nítida (a reserva sem motor) entra ao ampliar: o teto de "a carta inteira cabe" pode ficar abaixo do limiar de `ZOOM_NITIDO`, e ampliar é justamente ver a arte em alta resolução. */
  const nitidoEm = (s: number, ja: boolean): boolean => (teto() < ZOOM_NITIDO ? (ja ? s > 1.005 : s > 1.02) : querNitida(s, ja));

  /** Zoom para `s` em torno de um ponto da tela (nulo = o centro da carta). */
  function zoomEm(s: number, x: number | null, y: number | null): void {
    if (!pousada) return;
    if (s > 1.01 && !zoomPossivel) return;
    const b = medidaBase();
    if (b.w <= 0) return;
    if (inspecao !== null) fimDaInspecao(); // a inspeção termina antes de o zoom mudar (a caixa da carta muda)
    const px = x === null ? 0 : x - b.cx, py = y === null ? 0 : y - b.cy;
    irPara(ancorar(alvo, s, px, py, b, teto()));
    if (s > 1.01) acoes.gesto?.("enfase-lupa");
    if (s <= 1) esconderNitidaSeAjustou();
  }
  function esconderNitidaSeAjustou(): void { if (nitidaAgora) esconderNitida(); } // o ajuste volta ao vivo na hora, sem esperar o gesto assentar

  ampliar.addEventListener("click", () => zoomEm(alternarZoom(alvo.s, teto()), null, null), ouve);
  sairDoZoom.addEventListener("click", () => zoomEm(1, null, null), ouve);
  // duplo clique: ampliada, volta ao ajuste (em qualquer ponto); ajustada, só no CENTRO amplia ao zoom útil, ancorado no cursor (nas bordas o gesto é da inspeção)
  // (no voo, não na carta: com a captura do ponteiro o navegador entrega o clique e o duplo clique ao elemento que capturou)
  voo.addEventListener("dblclick", (e) => {
    if (entrando || !pousada) return;
    if (alvo.s > 1.01) { zoomEm(1, null, null); return; }
    if (saiuPorClique) { saiuPorClique = false; return; } // o duplo clique cujo primeiro clique acabou de sair do zoom não amplia de novo
    if (naBorda(e.clientX, e.clientY, medidaBase())) return;
    zoomEm(zoomUtil(teto()), e.clientX, e.clientY);
  }, ouve);

  palco.addEventListener("wheel", (e) => {
    if (e.target instanceof HTMLElement && e.target.closest(".enf-painel, .enf-acoes") !== null) return;
    e.preventDefault();
    zoomEm(zoomDaRoda(alvo.s, e.deltaMode === 1 ? e.deltaY * 33 : e.deltaY, teto()), e.clientX, e.clientY);
  }, { passive: false, signal: fim.signal });

  // ---- ponteiros: Pointer Events para mouse, toque e caneta. Sempre com captura (soltar fora da carta não deixa gesto preso); aplicam direto no evento ou no quadro seguinte, sem laço próprio.
  const ponteiros = new Map<number, { x: number; y: number }>();
  let arrastou = false;
  let inicioDoGesto = { x: 0, y: 0 }; // onde o dedo ou o mouse apertou: arrastar por mais de 4 px não é clique (não sai do zoom)
  let pincaRef = 0; // a distância dos dedos de que a pinça parte (zerada quando os dois dedos não estão mais na carta)
  let saiuPorClique = false; // o clique que tirou a carta do zoom: o duplo clique que vem junto (o `dblclick` seguinte) não a amplia de novo; o próximo primeiro clique zera

  // inspeção pelas bordas: a mão segura a carta na faixa externa e a gira; o giro vai num quadro só por vez (os eventos de ponteiro vêm em rajada)
  interface Inspecao { readonly id: number; readonly x0: number; readonly y0: number; moveu: boolean; virou: boolean }
  let inspecao: Inspecao | null = null;
  let giroAnim: Animation | null = null;
  let giroQuadro = 0;
  let giroAtual = { rx: 0, ry: 0 };
  let giroPendente: { rx: number; ry: number; nx: number; ny: number } | null = null;
  let naBordaAgora = false;
  const PERSPECTIVA = "perspective(900px)";
  const MOLA = "cubic-bezier(.34, 1.56, .64, 1)"; // passa um pouco do ponto e assenta: a carta volta como uma mola macia
  const MOLA_MS = 350;
  const entre = (v: number): number => Math.max(-1, Math.min(1, v));

  function aplicarGiro(): void {
    giroQuadro = 0;
    const g = giroPendente;
    if (g === null) return;
    giroPendente = null;
    giro.style.transform = `${PERSPECTIVA} rotateX(${g.rx.toFixed(2)}deg) rotateY(${g.ry.toFixed(2)}deg)`;
    motorDaCarta?.inclinar?.(g.nx, g.ny); // o holo e a paralaxe do motor seguem a mão, como seguiriam o mouse
  }

  /** A carta como a mão a vê para o gesto de inspeção: a caixa dela agora (ampliada, a caixa cresce e anda para o centro da tela). */
  function baseDoGesto(): { w: number; h: number; cx: number; cy: number } {
    const b = medidaBase();
    return alvo.s <= 1.01 ? b : { w: b.w * alvo.s, h: b.h * alvo.s, cx: b.cx + alvo.x, cy: b.cy + alvo.y };
  }

  function cancelarGiroEmCurso(): void {
    giro.style.transformOrigin = "";
    if (giroQuadro !== 0) { cancelAnimationFrame(giroQuadro); giroQuadro = 0; }
    giroPendente = null;
    if (giroAnim !== null) { giroAnim.cancel(); giroAnim = null; }
  }

  /** A mão soltou (ou o gesto acabou por outro motivo): a carta volta ao lugar com a mola e o motor volta ao centro. */
  function fimDaInspecao(): void {
    if (inspecao === null) return;
    inspecao = null;
    voo.classList.remove("inspecionando");
    if (giroQuadro !== 0) { cancelAnimationFrame(giroQuadro); giroQuadro = 0; }
    giroPendente = null;
    const { rx, ry } = giroAtual;
    giroAtual = { rx: 0, ry: 0 };
    motorDaCarta?.solta?.();
    if (Math.abs(rx) < 0.05 && Math.abs(ry) < 0.05) { giro.style.transform = ""; giro.style.transformOrigin = ""; return; }
    const de = `${PERSPECTIVA} rotateX(${rx.toFixed(2)}deg) rotateY(${ry.toFixed(2)}deg)`;
    giro.style.transform = "";
    if (leveAgora()) { giro.style.transformOrigin = ""; return; } // modo leve: volta direto, sem mola
    giroAnim = giro.animate([{ transform: de }, { transform: `${PERSPECTIVA} rotateX(0deg) rotateY(0deg)` }], { duration: MOLA_MS, easing: MOLA });
    const a = giroAnim;
    a.onfinish = a.oncancel = () => { if (giroAnim === a) { giroAnim = null; giro.style.transformOrigin = ""; } };
  }

  function moverInspecao(e: PointerEvent, ins: Inspecao): void {
    const dx = e.clientX - ins.x0, dy = e.clientY - ins.y0;
    if (!ins.moveu && Math.hypot(dx, dy) < 3) return;
    if (!ins.moveu) acoes.gesto?.("enfase-inclinar");
    ins.moveu = true; arrastou = true;
    if (ins.virou) return; // já virou neste gesto: a carta voltou ao lugar e a mão só termina de soltar
    const b = baseDoGesto();
    if (motorDaCarta?.virar !== undefined && passouDoLimite(dx, b.w)) {
      ins.virou = true; acoes.gesto?.("enfase-virar");
      try { motorDaCarta.virar(); } catch { /* o motor já saiu */ }
      tocarSom("moldura");
      fimDaInspecao(); // volta com a mola enquanto o motor vira (inspecao = null: os próximos movimentos não fazem nada)
      return;
    }
    const g = giroDaMao(dx, dy, b);
    giroAtual = g;
    giroPendente = { rx: g.rx, ry: g.ry, nx: entre((e.clientX - b.cx) / (b.w / 2)), ny: entre((e.clientY - b.cy) / (b.h / 2)) };
    if (giroQuadro === 0) giroQuadro = requestAnimationFrame(aplicarGiro);
  }

  voo.addEventListener("pointerdown", (e) => {
    sons.aquecer(acoes.mudo()); // o som de guardar vem depois: o áudio já está de pé (e o fechamento adiado)
    if (e.button > 0 || !pousada) return;
    ponteiros.set(e.pointerId, { x: e.clientX, y: e.clientY });
    arrastou = false;
    if (ponteiros.size === 1) inicioDoGesto = { x: e.clientX, y: e.clientY };
    try { voo.setPointerCapture(e.pointerId); } catch { /* ponteiro já solto */ }
    if (ponteiros.size > 1) { pincaRef = 0; fimDaInspecao(); return; } // o segundo dedo é pinça
    if (entrando || abertura !== null) return;
    if (!naBorda(e.clientX, e.clientY, baseDoGesto())) return; // ampliada também: a borda é a da carta ampliada
    cancelarGiroEmCurso();
    if (alvo.s > 1.01) { const m = medidaBase(); giro.style.transformOrigin = `${(m.w / 2 + alvo.x).toFixed(1)}px ${(m.h / 2 + alvo.y).toFixed(1)}px`; } // a carta ampliada gira em torno do centro dela, que não é o da caixa de 1x
    inspecao = { id: e.pointerId, x0: e.clientX, y0: e.clientY, moveu: false, virou: false };
    voo.classList.add("inspecionando");
  }, ouve);

  /** O cursor vira "mão aberta" na faixa da borda (só quando muda: nada de mexer em classe a cada movimento). */
  function dicaDaBorda(e: PointerEvent): void {
    const dentro = e.pointerType === "mouse" && pousada && !entrando && abertura === null && naBorda(e.clientX, e.clientY, baseDoGesto());
    if (dentro !== naBordaAgora) { naBordaAgora = dentro; voo.classList.toggle("borda", dentro); }
  }
  voo.addEventListener("pointerleave", () => { if (naBordaAgora) { naBordaAgora = false; voo.classList.remove("borda"); } }, ouve);

  voo.addEventListener("pointermove", (e) => {
    if (e.pointerType === "mouse" && d.insignia.raridade === "unica") buracoNegroPerto(proximidadeDoBuracoNegro(e.clientX, e.clientY, baseDoGesto())); // o som do buraco negro se aproxima com o mouse (sem ambiente da carta, não faz nada)
    const antes = ponteiros.get(e.pointerId);
    if (antes === undefined) { dicaDaBorda(e); return; } // o mouse solto sobre a carta ampliada é só do motor (inclinação e holo): a vista não anda, então nada aqui pede quadro nem camada
    if (inspecao !== null && inspecao.id === e.pointerId) { ponteiros.set(e.pointerId, { x: e.clientX, y: e.clientY }); moverInspecao(e, inspecao); return; }
    const agora = { x: e.clientX, y: e.clientY };
    const b = baseDoGesto();
    if (ponteiros.size === 2) {
      const [a0, b0] = [...ponteiros.values()];
      const p0 = pinca(a0!, b0!);
      ponteiros.set(e.pointerId, agora);
      const [a1, b1] = [...ponteiros.values()];
      const p1 = pinca(a1!, b1!);
      if (p0.d <= 0 || !zoomPossivel) return; // sem zoom possível a pinça não faz nada: nem marca a dica, nem conta como arrasto
      if (pincaRef <= 0) pincaRef = p0.d;
      acoes.gesto?.("enfase-lupa");
      arrastou = true;
      // o zoom é tudo ou nada, então a pinça só decide o lado: a tremida dos dedos não pode trocar de lado a cada movimento (histerese). Trocou: a distância de agora vira a referência, e voltar pede abrir ou fechar de novo
      const cheiaAgora = alvo.s > 1.01, quer = pincaQuerCheia(p1.d / pincaRef, cheiaAgora);
      if (quer !== cheiaAgora) { pincaRef = p1.d; zoomEm(quer ? teto() : 1, null, null); if (!quer) esconderNitidaSeAjustou(); }
      return;
    }
    ponteiros.set(e.pointerId, agora);
    if (Math.hypot(agora.x - inicioDoGesto.x, agora.y - inicioDoGesto.y) >= 4) arrastou = true;
    if (e.pointerType !== "mouse" && inspecao === null && Math.hypot(agora.x - antes.x, agora.y - antes.y) >= 1) { // o dedo que mexe na carta (a captura do voo tira os eventos do motor, em 1x também): chega ao motor como o mouse chegaria, e a Mumu brilhante vai à pose 2
      motorDaCarta?.inclinar?.(entre((agora.x - b.cx) / (b.w / 2)), entre((agora.y - b.cy) / (b.h / 2)));
    }
  }, ouve);
  const soltar = (e: PointerEvent): void => {
    ponteiros.delete(e.pointerId);
    if (ponteiros.size < 2) pincaRef = 0;
    if (inspecao !== null && inspecao.id === e.pointerId) fimDaInspecao();
    if (ponteiros.size === 0) window.setTimeout(() => { arrastou = false; }, 0);
    if (ponteiros.size === 0 && e.pointerType !== "mouse" && inspecao === null) motorDaCarta?.solta?.(); // o dedo saiu: o motor volta ao centro e a energia da lente começa a cair
  };
  voo.addEventListener("pointerup", soltar, ouve);
  voo.addEventListener("pointercancel", soltar, ouve);
  voo.addEventListener("lostpointercapture", soltar, ouve); // perdeu a captura por qualquer motivo: nada fica preso
  // O clique não chega ao motor (o dele virava a carta, e ampliada o clique simples também virava): virar é a inspeção pela borda ou a tecla V. A pose da Mumu brilhante não depende de clique: vem do movimento (o motor a decide). Um arrasto não conta como clique (nem pula a entrada).
  voo.addEventListener("click", (e) => {
    e.stopPropagation(); e.preventDefault();
    if (e.detail <= 1) saiuPorClique = false;
    if (arrastou) return;
    if (entrando) pularEntrada();
    else if (alvo.s > 1.01) { saiuPorClique = true; zoomEm(1, null, null); } // ampliada, um clique na carta sai do zoom (como o Esc)
  }, { capture: true, signal: fim.signal });

  // ---------------------------------------------------------------- as ações

  const usar = botao("primario", "cracha", "Usar no nome", "enf-usar", "enf-usar");
  usar.addEventListener("click", () => acoes.usar(!d.emUso), ouve);
  const rever = com(el("button", "bt bt-util enf-rever"), { type: "button", "data-foco": "enf-rever" }); // raro: fica discreto no fim do painel
  vestirBotao(rever, "atualizar", "Rever a entrada");
  rever.addEventListener("click", () => void reverAbertura(), ouve);
  const moldura = botao("secundario", "moldura", "Moldura", "enf-moldura", "enf-moldura");
  moldura.addEventListener("click", () => { moldurasAbertas = !moldurasAbertas; if (moldurasAbertas) trocandoAberto = false; desenharPainel(); }, ouve);
  const destaque = botao("secundario", "estrela", "Destacar", "enf-destaque", "enf-destaque");
  destaque.hidden = true; // a fatia do perfil o liga (DadosDaEnfase.destaque)
  destaque.addEventListener("click", () => {
    const x = d.destaque;
    if (x === undefined) return;
    if (x.ativo || !x.cheio) { trocandoAberto = false; x.alternar(); desenharPainel(); return; }
    trocandoAberto = !trocandoAberto; // com as 3 cheias: mostra qual sai
    if (trocandoAberto) moldurasAbertas = false;
    desenharPainel();
  }, ouve);
  const somBtn = botaoDoCanto("som", "Som", "Som da insígnia", "enf-som", "enf-som");
  somBtn.addEventListener("click", () => { sons.definir(!sons.ligado); pintarSom(); sincronizarSomProprio(); if (sons.ligado) tocarSom("moldura"); }, ouve);
  function pintarSom(): void {
    somBtn.replaceChildren(icone(sons.ligado ? "som" : "semSom"), el("span", "bt-rotulo", "Som"));
    somBtn.setAttribute("aria-pressed", String(sons.ligado));
    somBtn.setAttribute("aria-label", sons.ligado ? "Som da insígnia: ligado" : "Som da insígnia: desligado");
    somBtn.title = `${somBtn.getAttribute("aria-label")} (S)`;
  }
  const leveBtn = botaoDoCanto("leve", "Leve", "Modo leve", "enf-leve", "enf-leve");
  leveBtn.hidden = acoes.alternarLeve === undefined;
  leveBtn.addEventListener("click", () => acoes.alternarLeve?.(), ouve);
  function pintarLeve(): void { const l = (acoes.leveLigado ?? acoes.leve)(); // o botão mostra a escolha da pessoa, não o movimento reduzido do Windows
    raiz.classList.toggle("enf-leve", leveAgora()); // leve (ou movimento reduzido): a tela cheia do zoom troca sem transição
    leveBtn.setAttribute("aria-pressed", String(l)); leveBtn.setAttribute("aria-label", l ? "Modo leve: ligado" : "Modo leve: desligado"); leveBtn.title = "Menos efeitos nas insígnias, para PC mais simples (L)"; }
  pintarLeve();
  acoesNo.append(usar, destaque, moldura, ampliar);
  cantoNo.prepend(somBtn, leveBtn);
  pintarSom();

  function atualizarAcoes(): void {
    usar.hidden = !d.eu;
    moldura.hidden = !d.eu;
    usar.setAttribute("aria-pressed", String(d.emUso));
    vestirBotao(usar, "cracha", d.emUso ? "No seu nome" : "Usar no nome");
    rotular(usar, d.emUso ? "No seu nome. Clique para tirar (U)" : "Usar no nome: a insígnia aparece ao lado do seu nome (U)");
    usar.classList.toggle("ativo", d.emUso);
    rever.hidden = !d.eu || (itemChegou && item === null && abertura === null); // só no SEU fichário: a abertura é de quem tem a insígnia; no de um amigo o botão não existe
    const rv = abertura !== null ? (abertura.passou ? "Voltar à insígnia" : "Pular a entrada") : "Rever a entrada";
    vestirBotao(rever, "atualizar", rv); rotular(rever, rv);
    moldura.setAttribute("aria-expanded", String(moldurasAbertas));
    rotular(moldura, "Moldura da insígnia (M)");
    moldura.classList.toggle("ativo", moldurasAbertas);
    destaque.hidden = d.destaque === undefined;
    if (d.destaque !== undefined) {
      destaque.setAttribute("aria-pressed", String(d.destaque.ativo));
      destaque.setAttribute("aria-expanded", String(trocandoAberto));
      vestirBotao(destaque, "estrela", d.destaque.ativo ? "No destaque" : "Destacar");
      rotular(destaque, d.destaque.ativo ? "No destaque. Clique para tirar (D)" : d.destaque.cheio ? "Destacar: seu destaque está cheio, escolha qual sai (D)" : "Destacar: até 3, os amigos veem no seu cartão (D)");
    }
  }

  // ---------------------------------------------------------------- o painel: informações, marcos e, se pedido, o leque de molduras

  function linha(rotulo: string, valor: string, neutra = false): HTMLElement {
    return el("div", "fich-info-linha", undefined, [el("dt", "", rotulo), el("dd", neutra ? "fich-neutro" : "", valor)]);
  }

  function leque(): HTMLElement {
    const i = d.insignia;
    const atual = nivelLocal !== undefined ? (nivelLocal === null ? "acompanha" : nivelLocal === 0 ? "nenhuma" : nivelLocal) : opcaoAtual(i);
    const grupo = com(el("div", "enf-leque"), { role: "radiogroup", "aria-label": "Moldura da insígnia" });
    const opcao = (rotulo: string, icon: NomeDeIcone | null, nivel: number | null, marcada: boolean, foco: string, miniatura?: HTMLElement): HTMLButtonElement => {
      const b = com(el("button", `enf-opcao${marcada ? " marcada" : ""}`, undefined, [miniatura ?? el("span", "enf-opcao-icone", undefined, icon === null ? [] : [icone(icon)]), el("span", "enf-opcao-rotulo", rotulo)]), {
        type: "button", role: "radio", "aria-checked": String(marcada), "data-foco": foco, title: rotulo,
      });
      b.addEventListener("click", () => {
        if (marcada) return;
        nivelLocal = nivel; // na hora: a carta já mostra; o app confirma e a tela chama atualizar
        pintarMoldura(true);
        tocarSom("moldura");
        acoes.moldura(nivel);
        desenharPainel();
        raiz.querySelector<HTMLElement>(`[data-foco="${CSS.escape(foco)}"]`)?.focus();
      });
      return b;
    };
    grupo.append(
      opcao("Acompanhar o nível", "atualizar", null, atual === "acompanha", "enf-mol-acompanha"),
      opcao("Sem moldura", "falha", 0, atual === "nenhuma", "enf-mol-0"),
    );
    for (const n of molduraLiberadas(i.nivel)) grupo.append(opcao(rotuloDoNivel(n), null, n, typeof atual === "number" && atual === n, `enf-mol-${n}`, insigniaComMoldura(i, d.molduras, 40, n)));
    ligarSetasDoGrupo(grupo);
    return grupo;
  }

  /** Com as 3 do destaque cheias: as 3 como opções, e a que for clicada sai para esta carta entrar no lugar dela. */
  function quemSai(): HTMLElement {
    const grupo = com(el("div", "enf-leque"), { role: "group", "aria-label": "Qual sai do destaque" });
    for (const i of d.destaque?.atuais ?? []) {
      const b = com(el("button", "enf-opcao", undefined, [insigniaComMoldura(i, d.molduras, 40), el("span", "enf-opcao-rotulo", i.nome)]), { type: "button", title: "Tirar " + i.nome, "aria-label": "Tirar " + i.nome + " do destaque", "data-foco": "enf-sai-" + i.id });
      b.addEventListener("click", () => { trocandoAberto = false; d.destaque?.trocar(i.id); desenharPainel(); });
      grupo.append(b);
    }
    return grupo;
  }

  /** Os marcos de moldura já liberados (1 até o nível da insígnia): nunca os que ainda faltam. */
  function marcos(): HTMLElement | null {
    const lista = molduraLiberadas(d.insignia.nivel);
    if (lista.length === 0) return null;
    const atual = nivelMostrado();
    const fila = com(el("div", "enf-marcos"), { role: "list", "aria-label": "Molduras já liberadas" });
    for (const n of lista) {
      const m = el("span", `enf-marco${n === atual ? " atual" : ""}`, undefined, [insigniaComMoldura(d.insignia, d.molduras, 26, n)]);
      m.setAttribute("role", "listitem"); m.title = rotuloDoNivel(n);
      fila.append(m);
    }
    return fila;
  }

  // ---------------------------------------------------------------- o acabamento (spec 057): as bolinhas de tecido dos liberados e a barrinha do próximo
  let confirmando = 0; // o "Reforçar" pede dois toques no próprio botão
  let erroDoAcabamento = "", reforcando = false, vezDoAcabamento = 0; // a recusa aparece aqui, onde a pessoa está olhando (o fichário atrás está borrado)
  /** Manda a ação e mostra o motivo se não deu; a próxima ação limpa a frase. */
  function agirNoAcabamento(acao: () => Promise<string | null>, ehReforco: boolean): void {
    const vez = ++vezDoAcabamento;
    const doReforco = ehReforco && document.activeElement instanceof HTMLElement && document.activeElement.dataset["foco"] === "enf-reforcar";
    erroDoAcabamento = "";
    if (ehReforco) reforcando = true;
    const resposta = acao();
    desenharPainel();
    void resposta.then((erro) => {
      if (ehReforco) reforcando = false;
      if (fechada) return;
      if (vez === vezDoAcabamento) erroDoAcabamento = erro ?? "";
      desenharPainel();
      if (doReforco && !guiaAberto()) painel.querySelector<HTMLElement>('[data-foco="enf-reforcar"]:not(:disabled)')?.focus(); // desabilitado, o foco tinha saído dele
      if (erro !== null) painel.querySelector<HTMLElement>(".enf-acabamento .erro-texto")?.scrollIntoView({ block: "nearest" });
    });
  }
  function acabamentos(): HTMLElement | null {
    const a = d.acabamento;
    if (a === undefined) return null;
    const filhos: Node[] = [];
    if (a.liberado > 0) {
      const grupo = com(el("div", "enf-acab-bolinhas"), { role: "radiogroup", "aria-label": "Acabamento" });
      for (let n = 0; n <= Math.min(a.liberado, ACABAMENTOS.length - 1); n++) {
        const nome = ACABAMENTOS[n]!, marcada = n === a.emUso;
        const b = com(el("button", `enf-acab enf-acab-${n}${marcada ? " marcada" : ""}`), { type: "button", role: "radio", "aria-checked": String(marcada), "aria-label": nome, title: nome, "data-foco": `enf-acab-${n}` });
        b.addEventListener("click", () => { if (marcada) return; tocarSom("moldura"); agirNoAcabamento(() => a.escolher(n), false); });
        grupo.append(b);
      }
      ligarSetasDoGrupo(grupo);
      filhos.push(el("div", "enf-acab-linha", undefined, [el("span", "enf-acab-titulo", "Acabamento"), grupo, el("span", "enf-acab-nome", ACABAMENTOS[a.emUso] ?? "")]));
    }
    if (a.proximo !== null && a.custo !== null) {
      const falta = a.custo - a.saldo;
      const reforcar = com(el("button", "botao enf-reforcar", confirmando !== 0 ? `Confirmar · ${a.custo} retalhos` : `Reforçar · ${a.custo} retalhos`), { type: "button", "data-foco": "enf-reforcar", ...(falta > 0 ? { title: `Faltam ${falta} retalhos` } : {}) });
      reforcar.disabled = falta > 0 || reforcando;
      reforcar.addEventListener("click", () => {
        if (reforcando) return;
        if (confirmando !== 0) { window.clearTimeout(confirmando); confirmando = 0; agirNoAcabamento(() => a.reforcar(), true); return; }
        erroDoAcabamento = "";
        confirmando = window.setTimeout(() => { confirmando = 0; if (!fechada) desenharPainel(); }, 3500);
        desenharPainel();
      });
      filhos.push(el("div", "enf-acab-proximo", undefined, [el("span", "enf-acab-titulo", `Próximo: ${ACABAMENTOS[a.liberado + 1] ?? ""}`), progressoDoAcabamento(a.passo, a.proximo), reforcar]));
    }
    const abrirGuia = a.guia, primeira = filhos[0];
    if (abrirGuia !== undefined && primeira !== undefined) {
      const ajuda = botaoDoGuia("enf-ajuda", "enf-guia");
      ajuda.addEventListener("click", () => abrirGuia({ dono: raiz, voltar: () => painel.querySelector<HTMLElement>('[data-foco="enf-guia"]') }));
      const titulo = (primeira as HTMLElement).firstElementChild!; // ao lado do título, para não quebrar a linha das bolinhas
      const cabeca = el("span", "enf-acab-cabeca");
      titulo.before(cabeca);
      cabeca.append(titulo, ajuda);
    }
    if (erroDoAcabamento !== "") filhos.push(com(el("p", "erro-texto", erroDoAcabamento), { role: "alert" }));
    return filhos.length === 0 ? null : el("div", "enf-acabamento", undefined, filhos);
  }

  function desenharPainel(): void {
    if (d.destaque === undefined || d.destaque.ativo || !d.destaque.cheio) trocandoAberto = false;
    if (!d.eu) moldurasAbertas = false;
    atualizarAcoes();
    baseMedida = null; // o painel pode mudar de altura e, no estreito, empurrar a carta
    const i = d.insignia;
    const nivel = Math.max(0, Math.trunc(i.nivel));
    const dl = el("dl", "fich-info enf-info");
    pintarMoldura();
    dl.append(el("div", "fich-info-linha", undefined, [el("dt", "", "Moldura"), el("dd", "enf-moldura-dd", undefined, [selo, el("span", nivelMostrado() > 0 ? "" : "fich-neutro", nivelMostrado() > 0 ? rotuloDoNivel(nivelMostrado()) : "Sem moldura")])]));
    const m = marcos();
    const filhos: Node[] = [
      el("h2", "enf-nome", i.nome),
      el("div", "enf-etiquetas", undefined, [com(el("span", "enf-raridade", RARIDADES[i.raridade]), { "data-raridade": i.raridade }), ...(nivel > 0 ? [el("span", "enf-nivel", `Nível ${nivel}`)] : [])]),
      dl,
    ];
    if (m !== null) filhos.push(m);
    const acab = acabamentos();
    if (acab !== null) filhos.push(acab);
    if (d.eu) {
      const extra = el("dl", "fich-info enf-info");
      extra.append(linha("Tem desde", textoDesde(i.desde), typeof i.desde !== "string" || i.desde === ""));
      const c = textoCopias(i.copias);
      if (c !== null) extra.append(linha("Cópias", c));
      filhos.push(extra);
    }
    if (trocandoAberto) filhos.push(quemSai());
    else if (moldurasAbertas) filhos.push(leque());
    filhos.push(rever); // o último do painel
    const foco = document.activeElement instanceof HTMLElement && painel.contains(document.activeElement) ? document.activeElement.dataset["foco"] : undefined;
    const antes = revelada && !leveAgora() ? medirPainel(painel) : null;
    painel.replaceChildren(...filhos);
    if (foco !== undefined) painel.querySelector<HTMLElement>(`[data-foco="${CSS.escape(foco)}"]`)?.focus();
    // o botão que tinha o foco saiu do painel (ex.: a que sai do destaque): o foco volta ao botão que abriu o painel, para o teclado (Esc, Tab) continuar dentro da carta
    if (foco !== undefined && !raiz.contains(document.activeElement)) (!destaque.hidden && !moldurasAbertas ? destaque : moldura).focus();
    painel.querySelector<HTMLElement>('[aria-checked="true"]')?.scrollIntoView({ block: "nearest" });
    if (i.dica !== undefined && i.dica !== null && i.dica.trim() !== "") painel.querySelector<HTMLElement>(".enf-nome")!.title = i.dica.trim(); // "como se obtém", só na dica
    if (antes !== null) painelRefeito(painel, antes, leveAgora); // o FLIP do painel e o leque abrindo (fichario-transicoes.ts); por último: o scrollIntoView acima mede o painel parado, não a meio da animação
  }

  // ---------------------------------------------------------------- voo (só transform e opacity, WAAPI)

  /**
   * Do bolso para o centro (~800 ms, em dois tempos) ou de volta (~600 ms), começando no mesmo quadro do clique (só transform e opacity, WAAPI). A carta desliza PARA FORA do bolso (sobe um pouco, já inclinada), faz o arco até o centro e assenta (um respiro
   * de 3% além do ponto, sem quique); o plástico do bolso "cede" (um brilho e um leve achatamento) enquanto ela passa. Guardar é o inverso e termina assentando no mesmo bolso de onde saiu.
   */
  /** Onde o bolso VAI estar: na volta o fichário atrás ainda cresce de 98% ao tamanho dele (`.em-foco` saindo), e mirar o bolso de agora fazia a carta pousar alguns px fora. A escala é em torno do centro. */
  function bolsoAssentado(bolso: HTMLElement): { readonly left: number; readonly top: number; readonly width: number; readonly height: number } {
    const r = bolso.getBoundingClientRect(), atras = bolso.closest<HTMLElement>(".fich-conteudo"), a = atras?.getBoundingClientRect();
    const s = a !== undefined && atras!.offsetWidth > 0 ? a.width / atras!.offsetWidth : 1;
    if (a === undefined || s <= 0 || Math.abs(s - 1) < 0.0005) return r;
    const cx = a.left + a.width / 2, cy = a.top + a.height / 2;
    return { left: cx + (r.left - cx) / s, top: cy + (r.top - cy) / s, width: r.width / s, height: r.height / s };
  }

  function voar(bolso: HTMLElement, volta: boolean, aoFim: () => void): void {
    const de = volta ? bolsoAssentado(bolso) : bolso.getBoundingClientRect(), para = voo.getBoundingClientRect();
    const dx = de.left + de.width / 2 - (para.left + para.width / 2), dy = de.top + de.height / 2 - (para.top + para.height / 2);
    const k = para.width > 0 ? de.width / para.width : 1;
    const sobe = de.height * 0.2; // quanto ela sai do bolso antes de partir
    const pose = (x: number, y: number, s: number, r: number, g: number): string => `perspective(1100px) translate(${x.toFixed(1)}px, ${y.toFixed(1)}px) scale(${s.toFixed(4)}) rotate(${r}deg) rotateY(${g}deg)`; // sempre a mesma lista de funções: a interpolação é função a função
    const noBolso = pose(dx, dy, k, 0, 0), saindo = pose(dx, dy - sobe, k * 1.05, -1, -6), arco = pose(dx * 0.2, dy * 0.2 - 16, k + (1 - k) * 0.8, -1.2, -9), centro = pose(0, 0, 1, 0, 0);
    const dur = volta ? VOLTA_MS : VOO_MS;
    const quadros: Keyframe[] = volta
      ? [{ transform: centro, offset: 0, easing: "cubic-bezier(.4, 0, .3, 1)" }, { transform: pose(dx * 0.2, dy * 0.2 - 16, k + (1 - k) * 0.8, 1.2, 9), offset: 0.38, easing: "cubic-bezier(.3, 0, .35, 1)" }, { transform: pose(dx, dy - sobe, k * 1.05, 1, 5), offset: 0.76, easing: "cubic-bezier(.3, .8, .4, 1)" }, { transform: noBolso, offset: 1 }]
      // 1o tempo (0 a 40%): desliza para fora do plástico, suave e sem pressa; 2o tempo: cresce e viaja pelo arco e chega ao centro sem quique, com a velocidade já baixa para a entrada da carta seguir sem emenda
      : [{ transform: noBolso, offset: 0, easing: "cubic-bezier(.35, 0, .3, 1)" }, { transform: saindo, offset: SAI_DO_BOLSO, easing: "cubic-bezier(.4, 0, .4, 1)" }, { transform: arco, offset: 0.76, easing: "cubic-bezier(.25, .8, .3, 1)" }, { transform: centro, offset: 1 }];
    const opcoes: KeyframeAnimationOptions = { duration: dur, fill: volta ? "forwards" : "none" };
    const sombras: Keyframe[] = volta ? [{ opacity: 1, transform: "scale(1)" }, { opacity: 0, transform: "scale(.88)" }] : [{ opacity: 0, transform: "scale(.88)" }, { opacity: 1, transform: "scale(1)" }];
    const a = voo.animate(quadros, opcoes);
    voando = [a, sombra.animate(sombras, { duration: dur, easing: "cubic-bezier(.22, .8, .25, 1)", fill: opcoes.fill ?? "none" }), ...plasticoCedendo(bolso, volta, dur)];
    let acabou = false;
    const terminar = (): void => { if (acabou) return; acabou = true; aoFim(); };
    a.onfinish = terminar;
    a.oncancel = () => { acabou = true; };
    depois(terminar, dur + 220);
  }

  /** O plástico do bolso cedendo: uma película clara do tamanho do bolso que brilha e se achata um instante (opacity e transform de UM nó, que some sozinho); ao sair no começo, ao guardar quando a carta assenta. */
  function plasticoCedendo(bolso: HTMLElement, volta: boolean, dur: number): Animation[] {
    const base = raiz.getBoundingClientRect();
    const sleeve = bolso.parentElement ?? bolso; // o bolso de verdade (a moldura de plástico), não só a carta dentro dele
    const caixa = sleeve.getBoundingClientRect();
    if (base.width <= 0 || caixa.width <= 0) return [];
    const p = el("span", "enf-plastico");
    p.style.cssText = `left:${(caixa.left - base.left).toFixed(1)}px;top:${(caixa.top - base.top).toFixed(1)}px;width:${caixa.width.toFixed(1)}px;height:${caixa.height.toFixed(1)}px;border-radius:${getComputedStyle(sleeve).borderTopLeftRadius}`;
    raiz.append(p);
    const a = p.animate([
      { opacity: 0, transform: "scale(1, 1)", offset: 0 },
      { opacity: 0.95, transform: "scale(1.045, .96)", offset: 0.32, easing: "ease-out" },
      { opacity: 0, transform: "scale(1, 1)", offset: 1 },
    ], { duration: Math.round(dur * 0.7), delay: volta ? Math.round(dur * 0.55) : 0, easing: "ease-out", fill: "both" });
    const fora = (): void => p.remove();
    a.onfinish = fora; a.oncancel = fora;
    return [a];
  }

  function pousar(): void {
    pousada = true;
    baseMedida = null; telaCache = null; tetoDe = null; atualizarZoomPossivel();
    raiz.classList.add("pousou");
    if (!leveAgora()) giro.animate([{ scale: 1 }, { scale: 1.012 }, { scale: 1 }], { duration: 180, easing: MOLA_DO_POUSO }); // o respiro do pouso (a propriedade `scale` não briga com o transform da inspeção)
    // o painel espera a carta ficar visível com a moldura; a arte demorou? a forma respira (no máximo 2 vezes) e, depois de 1,2 s, o painel entra de qualquer jeito
    if (!cartaVisivel() && !leveAgora()) pulso = carta.animate([{ opacity: 1 }, { opacity: 0.85 }, { opacity: 1 }], { duration: 900, iterations: 2, easing: "ease-in-out" });
    depois(revelar, ESPERA_MAX_DA_ARTE_MS);
    tentarRevelar();
    void montarMotor(emprestada === null || temEntradaPropria()); // com a carta do bolso à vista o motor vivo não toca entrada nenhuma e entra por cima, no mesmo lugar; a ultrarara (entrada própria) toca a dela
  }

  function entrar(): void {
    if (fechada) return;
    const bolso = origem();
    raiz.classList.add("aberta");
    void carregarMotor(); // em paralelo ao voo: o script do motor, o item e a imagem chegam enquanto a carta anda
    if (bolso === null || leveAgora()) { pousar(); return; }
    tDoVoo = performance.now();
    void pedirItem().then(() => {
      if (fechada) return;
      tocarSom("pegar", panDoBolso()); // espera o app dizer se está em modo leve (a resposta vem com a carta)
      if (temEntradaPropria() && !pousada) void montarMotor(); // com a carta do bolso por baixo: a entrada (o buraco negro) toca por cima dela, que só sai quando o motor vivo já pintou // a Mumu brilhante já toca a entrada (o buraco negro) enquanto voa: nenhuma imagem parada vem antes dela
    });
    voar(bolso, false, pousar);
  }

  function terminar(): void {
    fim.abort();
    if (emprestada !== null) { const b = emprestada; emprestada = null; acoes.bolso?.devolver(d.insignia.id, b); }
    for (const t of temporizadores) window.clearTimeout(t);
    temporizadores.clear();
    window.clearTimeout(esperaAssentar);
    if (quadro !== 0) { cancelAnimationFrame(quadro); quadro = 0; }
    observador?.disconnect(); observador = null;
    for (const a of voando) a.cancel();
    voando = [];
    pulso?.cancel(); pulso = null;
    for (const a of animsDaRevelacao) a.cancel();
    animsDaRevelacao = [];
    cancelarGiroEmCurso(); inspecao = null;
    img.removeAttribute("src"); imgNitida.removeAttribute("src");
    acoes.liberarNitida(d.insignia); // a imagem de alta resolução não fica na memória
    origem()?.classList.remove("voltando");
    raiz.remove();
  }

  function sair(): void {
    if (fechada) return;
    fechada = true;
    fecharGuiaDoAtelie(raiz);
    acoes.gesto?.("enfase-guardar");
    pararAbertura();
    sincronizarSomProprio(); // guardar: o ambiente da carta sai com fade
    pulso?.cancel(); pulso = null;
    for (const a of animsDaRevelacao) a.cancel();
    animsDaRevelacao = [];
    const leve = leveAgora();
    const bolso = origem();
    const suave = !leve && pousada; // com a carta pousada e sem o modo leve, guardar é uma sequência (e não um corte)
    if (suave) raiz.classList.add("volta-suave"); // o zoom e a inclinação voltam em 160 ms (transição de CSS: o inline some e a classe cuida da curva)
    const mexida = suave && (carta.style.transform !== "" || giro.style.transform !== "" || giroAnim !== null);
    cancelarGiroEmCurso(); inspecao = null; giroAtual = { rx: 0, ry: 0 }; giro.style.transform = ""; voo.classList.remove("inspecionando", "borda");
    nitidaPedida++; nitidaAgora = false; carta.classList.remove("nitida");
    if (quadro !== 0) { cancelAnimationFrame(quadro); quadro = 0; }
    vista = alvo = VISTA_AJUSTADA; aplicarVista();
    raiz.classList.remove("aberta", "pousou");
    raiz.classList.add("saindo");
    // o motor sai por um cruzamento de 100 ms com a imagem parada (a carta completa, com a moldura), ANTES do voo de volta: o que voa é a imagem, nunca o motor sumindo no meio do caminho
    let espera = mexida ? 160 : 0;
    if (motorDaCarta !== null && suave) { espera = Math.max(espera, 100); void trocarPelaImagem(); } else soltarMotor();
    // sem motor vivo (rever a entrada, ou guardar antes de o motor assentar) nada mais tira o `bolso-sai`: a carta do bolso ficava escondida e sumia no voo de volta
    if (emprestada !== null && motorDaCarta === null) carta.classList.remove("bolso-sai", "motor-pronto");
    if (bolso === null || !bolso.isConnected || !suave) { depois(terminar, leve ? 140 : 200); return; }
    bolso.classList.add("voltando"); // o bolso continua vazio até a carta chegar
    raiz.classList.add("voltando-ao-bolso");
    depois(() => {
      if (!bolso.isConnected) { terminar(); return; }
      tocarSom("guardar", panDoBolso());
      voar(bolso, true, terminar);
    }, espera);
  }

  /** O motor cruza (100 ms) para a imagem parada completa e só então é solto; sem imagem pronta (ou a que decodificar logo), cai no corte de antes. */
  async function trocarPelaImagem(): Promise<void> {
    if (emprestada !== null) {
      // a carta do bolso (a que voa de volta) estava escondida por baixo do motor vivo (`bolso-sai`) e a imagem parada fica fora (`com-bolso .enf-img`): sem isto a carta sumia no voo de volta e o bolso chegava vazio.
      // Ela volta a aparecer por baixo e o motor vivo cruza (100 ms) para ela, que é a carta inteira
      carta.classList.remove("bolso-sai", "motor-pronto");
      raiz.classList.add("troca-motor");
      depois(soltarMotor, 100);
      return;
    }
    let pronta = carta.classList.contains("com-imagem");
    if (!pronta) {
      const url = acoes.imagem(d.insignia);
      if (url !== null) {
        img.src = url;
        pronta = await Promise.race([img.decode().then(() => true, () => false), new Promise<boolean>((ok) => window.setTimeout(() => ok(false), 120))]);
      }
    }
    if (!pronta || !raiz.isConnected) { soltarMotor(); return; }
    carta.classList.add("com-imagem");
    raiz.classList.add("troca-motor");
    carta.classList.remove("motor-pronto");
    depois(soltarMotor, 100);
  }

  // ---------------------------------------------------------------- teclado e foco

  // clique fora: ampliada, só volta ao ajuste (como o Esc); ajustada, fecha a carta
  const foraDaCarta = (): void => { if (alvo.s > 1.01) { irPara(VISTA_AJUSTADA); esconderNitidaSeAjustou(); } else acoes.aoFechar(); };
  veu.addEventListener("click", foraDaCarta, ouve);
  palco.addEventListener("click", (e) => { if (e.target === palco || e.target === centro || e.target === acoesNo || e.target === colunaNo) foraDaCarta(); }, ouve);
  fechar.addEventListener("click", () => acoes.aoFechar(), ouve);
  raiz.addEventListener("keydown", (e) => {
    if (e.key === "Escape") {
      e.preventDefault(); e.stopPropagation();
      if (inspecao !== null) fimDaInspecao();
      else if (abertura !== null) voltarDaAbertura();
      else if (alvo.s > 1.01) { irPara(VISTA_AJUSTADA); esconderNitidaSeAjustou(); }
      else acoes.aoFechar();
      return;
    }
    if ((e.key === "+" || e.key === "=") && !e.ctrlKey && !e.altKey) { e.preventDefault(); zoomEm(alvo.s * 1.25, null, null); return; }
    if ((e.key === "-" || e.key === "_") && !e.ctrlKey && !e.altKey) { e.preventDefault(); zoomEm(alvo.s / 1.25, null, null); return; }
    if (e.key === "0" && !e.ctrlKey && !e.altKey) { e.preventDefault(); irPara(VISTA_AJUSTADA); esconderNitidaSeAjustou(); return; }
    // virar sem mouse: V (o clique nunca vira; no mouse e no toque é a inspeção pela borda)
    if ((e.key === "v" || e.key === "V") && !e.ctrlKey && !e.altKey && !e.metaKey && abertura === null && !entrando) { e.preventDefault(); try { motorDaCarta?.virar?.(); } catch { /* o motor já saiu */ } return; }
    if (e.key === "Tab") {
      if (!revelada) { e.preventDefault(); return; } // os botões ainda não entraram: o foco fica na própria carta
      // o foco não sai da carta enquanto ela está aberta: a grade atrás está inerte
      // só entra o que o teclado alcança de verdade: botão inerte (a coluna e o canto na tela cheia) ou invisível não conta, senão o foco cairia num botão que não responde
      const foc = [...raiz.querySelectorAll<HTMLElement>("button:not([hidden]):not(:disabled), [tabindex='0']")].filter((n) => n.closest("[inert]") === null && getComputedStyle(n).visibility !== "hidden" && (n.offsetParent !== null || n === document.activeElement));
      const primeiro = foc[0], ultimo = foc[foc.length - 1];
      if (primeiro === undefined || ultimo === undefined) return;
      if (e.shiftKey && document.activeElement === primeiro) { e.preventDefault(); ultimo.focus(); }
      else if (!e.shiftKey && document.activeElement === ultimo) { e.preventDefault(); primeiro.focus(); }
    }
  }, ouve);

  // ---------------------------------------------------------------- vida

  function atualizar(novo: DadosDaEnfase): void {
    if (fechada) return;
    const mudouMoldura = novo.insignia.moldura !== d.insignia.moldura || novo.insignia.nivel !== d.insignia.nivel;
    const mudouAcabamento = (novo.acabamento?.emUso ?? 0) !== (d.acabamento?.emUso ?? 0);
    d = novo;
    if (mudouAcabamento) trocarAcabamento();
    if (mudouMoldura) nivelLocal = undefined; // o app respondeu: vale o que ele diz
    pintarImagem();
    pintarMoldura(true);
    desenharPainel();
  }

  /** Outro acabamento: a carta monta de novo com o item novo (a do bolso volta e é refeita por lá), com um cruzamento curto. */
  let velho: { readonly no: HTMLElement; readonly motor: { destruir(): void } | null } | null = null; // a carta de antes, por cima, até a nova pintar
  function largarVelho(): void {
    if (velho === null) return;
    const v = velho; velho = null;
    try { v.motor?.destruir(); } catch { /* já destruída */ }
    v.no.remove();
  }

  function trocarAcabamento(): void {
    if (fechada) return;
    if (abertura !== null) { trocaPendente = true; if (abertura.passou) voltarDaAbertura(); return; }
    trocaPendente = false;
    if (velho === null && motorDaCarta !== null) { // a de agora sai do lugar sem morrer: sem isto a arte sem moldura aparece por um instante
      const no = el("div", "enf-motor enf-velho");
      no.append(...hospedeiro.childNodes);
      hospedeiro.after(no);
      velho = { no, motor: motorDaCarta };
      motorDaCarta = null;
    }
    soltarMotor();
    if (emprestada !== null) { acoes.bolso?.devolver(d.insignia.id, emprestada); emprestada = null; carta.classList.remove("com-bolso", "bolso-sai"); }
    pedidoDoItem = null;
    pintarImagem();
    const desta = velho;
    void montarMotor(false).then(async () => {
      for (let n = 0; n < 60 && !fechada && !motorAparece(hospedeiro); n++) await new Promise<void>((ok) => window.setTimeout(ok, 50));
      await doisQuadros();
      if (fechada || velho !== desta || desta === null) return;
      if (leveAgora()) { largarVelho(); return; }
      const a = desta.no.animate([{ opacity: 1 }, { opacity: 0 }], { duration: 220, easing: "ease-out", fill: "forwards" });
      a.onfinish = a.oncancel = () => { if (velho === desta) largarVelho(); };
    });
  }

  function definirLeve(): void {
    if (fechada) return;
    const leveJa = leveAgora();
    pintarLeve();
    try { motorDaCarta?.definirLeve(leveJa); abertura?.nucleo.definirLeve(leveJa); } catch { /* o motor já saiu */ }
    sincronizarSomProprio(); // modo leve (ou o app calou os sons): o ambiente e a abertura calam
  }

  const sabido = acoes.itemPronto?.(d.insignia.id); // o bolso foi tocado antes: já se sabe se há entrada própria, e a imagem do primeiro quadro do voo é a certa
  if (sabido !== undefined) { item = sabido; itemChegou = true; pedidoDoItem = Promise.resolve(sabido); }
  // a carta do bolso (já com moldura) voa como a carta, inclusive as ultrararas com entrada própria: a carta inteira já está à vista desde o primeiro quadro e a entrada delas (o buraco negro) toca POR CIMA dela
  if (item !== null) {
    const b = acoes.bolso?.pegar(d.insignia.id) ?? null;
    if (b !== null) { emprestada = b; carta.insertBefore(b, hospedeiro); carta.classList.add("com-bolso"); }
  }
  desenharPainel();
  pintarImagem();
  if (typeof ResizeObserver !== "undefined") { observador = new ResizeObserver(reencaixar); observador.observe(carta); observador.observe(palco); }
  depois(() => { raiz.focus({ preventScroll: true }); }, 0); // o X (escondido até a carta assentar) só recebe o foco depois; o Esc já vale aqui
  // a tela põe a ênfase na página logo depois de criá-la, no mesmo clique: a microtarefa roda antes do quadro, então o voo começa no quadro do clique
  queueMicrotask(entrar);
  void pedirItem(); // o item sai do app enquanto a carta voa

  /** Os atalhos de uma letra (só na dica); quem escuta a janela é a tela, que já barrou modificador, repetição, campo de texto e camada por cima. Com a tela cheia do zoom as ações estão guardadas: só Z, S e L. */
  function atalho(a: Atalho): boolean {
    if (fechada || !revelada) return false;
    if (a === "zoom") { if (ampliar.hidden) return false; zoomEm(alternarZoom(alvo.s, teto()), null, null); return true; }
    const b = a === "usar" ? usar : a === "destacar" ? destaque : a === "moldura" ? moldura : a === "som" ? somBtn : leveBtn;
    if (b.hidden || (alvo.s > 1.01 && a !== "som" && a !== "leve")) return false;
    b.click();
    return true;
  }

  return {
    elemento: raiz, get id() { return d.insignia.id; }, atalho, atualizar, repintar: pintarImagem, definirLeve, aviso: avisar, fechar: sair, vira: () => motorDaCarta?.virar !== undefined, parada: () => pousada && revelada && alvo.s <= 1.01 && !entrando && abertura === null && !fechada,
    destruir() {
      fecharGuiaDoAtelie(raiz);
      if (fechada && !raiz.isConnected) return;
      fechada = true;
      pararAbertura(); largarVelho(); soltarMotor();
      sincronizarSomProprio();
      terminar();
    },
  };
}

/** A carta que a conta ainda não tem: o verso grande e a dica. Sem motor, sem ações; Esc ou clique fora fecham. */
export function abrirEnfaseDaFalta(origem: () => HTMLElement | null, falta: InsigniaQueFalta, aoFechar: () => void, leve: () => boolean): Enfase {
  let fechada = false;
  const raiz = com(el("div", "enf enf-falta"), { role: "dialog", "aria-modal": "true", "aria-label": requisitoDaFalta(falta) !== null ? "Insígnia que ainda não tem" : `${nomeDaFalta(falta)}, ainda não tem` });
  const veu = el("div", "enf-veu");
  const palco = el("div", "enf-palco");
  const voo = el("div", "enf-voo");
  const carta = el("div", "enf-carta enf-carta-verso", undefined, [versoDaCarta(falta, true)]);
  voo.append(carta);
  const fechar = botaoDoCanto("falha", "", "Guardar (Esc)", "fechar-enfase", "enf-fechar");
  const centro = el("div", "enf-centro", undefined, [voo]);
  palco.append(centro, el("div", "enf-coluna", undefined, [el("aside", "enf-painel", undefined, [el("dl", "fich-info enf-info", undefined, [el("div", "fich-info-linha", undefined, [el("dt", "", "Como se obtém"), el("dd", "", dicaDaFalta(falta))])])])]), el("div", "enf-canto bandeja", undefined, [fechar]));
  raiz.append(veu, palco);
  const sair = (): void => {
    if (fechada) return;
    fechada = true;
    raiz.classList.remove("aberta", "pousou"); raiz.classList.add("saindo");
    window.setTimeout(() => raiz.remove(), leve() ? 0 : 200);
  };
  veu.addEventListener("click", aoFechar);
  palco.addEventListener("click", (e) => { if (e.target === palco || e.target === centro || (e.target instanceof Element && e.target.classList.contains("enf-coluna"))) aoFechar(); });
  fechar.addEventListener("click", aoFechar);
  raiz.addEventListener("keydown", (e) => { if (e.key === "Escape") { e.preventDefault(); e.stopPropagation(); aoFechar(); } else if (e.key === "Tab") { e.preventDefault(); fechar.focus(); } });
  requestAnimationFrame(() => {
    raiz.classList.add("aberta", "pousou");
    const bolso = origem();
    if (bolso !== null && !leve()) {
      const de = bolso.getBoundingClientRect(), para = voo.getBoundingClientRect();
      const dx = de.left + de.width / 2 - (para.left + para.width / 2), dy = de.top + de.height / 2 - (para.top + para.height / 2);
      voo.animate([{ transform: `translate(${dx}px, ${dy}px) scale(${para.width > 0 ? de.width / para.width : 1})` }, { transform: "none" }], { duration: VOO_DA_FALTA_MS, easing: "cubic-bezier(.22, .8, .25, 1)" });
    }
    fechar.focus();
  });
  return { vira: () => false, elemento: raiz, id: falta.id, atualizar() { /* a que falta não muda enquanto a carta está aberta */ }, repintar() { /* só o verso */ }, definirLeve() { /* só o verso parado */ }, atalho: () => false, aviso() { /* a que falta não tem botões */ }, fechar: sair, parada: () => !fechada, destruir() { fechada = true; raiz.remove(); } };
}

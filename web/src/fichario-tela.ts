// A tela do fichário (F2 do fichário web; spec 043/044/048/050): um fichário de cartas. Folhas de 9 bolsos (3 x 3) em ordem, as que a conta tem como carta inteira e as que faltam como verso, sem divisão;
// em tela larga o fichário abre em duas folhas com a lombada no meio, em tela estreita é uma folha só. Setas, bolinhas, roda, teclas e o dedo de lado passam de página (a folha gira na lombada); as cartas ficam no maior tamanho que couber,
// sem rolagem. Ao entrar, o fichário aparece fechado (capa), abre e as cartas assentam em cascata (só na primeira vez da sessão; depois só as cartas; clique ou tecla pulam; modo leve é um fade). Sons sintetizados (mudos quando o app manda). A própria pessoa também reordena (arrastar; no teclado, Alt + setas) e escolhe a moldura; o fichário de um amigo é só para ver. A página só mostra e pede: o app guarda a ordem
// (`ficharioOrdenar`) e avisa (`perfil.mudou`). A moldura NUNCA sai do CSS desta tela: vem da arte (`perfilMolduras`). Nenhum texto do app vira HTML.

import { criarFabricaDeCartas, type FabricaDeCartas } from "./carta-imagem";
import { criarBolsosDeMotor, type BolsosDeMotor } from "./fichario-bolso-motor";
import type { InsigniaDoPerfil, InsigniaQueFalta, ItemDaCarta, MotorDePerfil, RespostaFichario } from "./contrato";
import { com, el } from "./dom";
import { ancorar, capaAFrente, faceDoFichario, giroDoFichario, inclinacaoDoFichario, LARGURA_NITIDA, pinca, prender, VISTA_AJUSTADA, ZOOM_VOLTA, zoomDaRoda, zoomMaximoDoFichario, type Vista } from "./fichario-zoom-modelo";
import { definirTom, somDeApresentar, somMudo, sons, type Som } from "./fichario-sfx";
import { acabou, anuncioDaVirada, assentar, deCostas, insigniaDaNova, TEMPOS_DA_REVELACAO, itemDaRevelacao, listaComRevelacao, montarFila, papelNaTela, proximaDeCostas, retomarSessao, revelacaoAbreSozinha, revelacaoEhLeve, revelacaoPodeSoar, virar, type CartaNova, type ItemDaRevelacao, type SessaoDeRevelacao } from "./fichario-revelacao-modelo";
import { animarLote, cartaDeVoo, versoDaNova, voarParaOBolso, type Retangulo } from "./fichario-revelacao-pecas";
import { abrirRevelacaoNaCasca, type OverlayDeRevelacao, type VooPedido } from "./fichario-revelacao-overlay";
import { cortarSomDaCartaJa } from "./carta-motor";
import { criarDicas, type AlvoDeDica } from "./fichario-dicas";
import { agendarCouro, prepararMaterial, TAMANHO_DO_LADRILHO } from "./fichario-couro";
import { criarZiper, type Ziper } from "./fichario-ziper";
import { montarLivro3d, PERSPECTIVA_DO_ABERTO, type Livro3d } from "./fichario-livro3d";
import { arteDoVerso, patinha } from "./fichario-capa";
import { aplicarBolso, bolsoDoAcabamento, progressoDoAcabamento } from "./enfeites-bolso";
import type { AtelieDoPerfil } from "./enfeites-catalogo";
import { atalhoDe, auraParada, avisoDoAtelie, cobertoPeloApp, DICA_DA_NOVIDADE, type CenaDoAtalho } from "./fichario-botoes-modelo";
import { atelieDoArmazem, dadosDoArmazem, type Atelie } from "./atelie-tela";
import { abrirGuiaDoAtelie, armazemDoGuia, exemploDeInsignia, fecharGuiaDoAtelie, guiaAberto, guiaFoiVisto } from "./atelie-guia";
import { embrulhosDoArmazem, type EmbrulhosAbertos } from "./embrulho-tela";
import { ficharioNaAba, type AbaDoAtelie } from "./atelie-modelo";
import { frenteDaCapa, trocarFrente, vestirNo } from "./enfeites-capa";
import { efeitoDeAbertura, pausarAVida, type AberturaEspecial } from "./enfeites-particulas";
import { resolverTema, type Vestido } from "./enfeites-tema";
import { appPedeSilencio, CHAVE_DICAS, dicaPermitida, giroDoAberto, naBordaDoLivro, viraArrasto, type CenaDeDica, type DicaId, type Variante } from "./fichario-gestos-modelo";
import { abrirEnfase, abrirEnfaseDaFalta, type AcoesDaEnfase, type DadosDaEnfase, type Enfase } from "./fichario-enfase";
import { faceDaCarta, rotuloDaCarta, versoDaCarta } from "./fichario-carta";
import {
  bolsosDoFichario, dicaDaFalta, destinoDoFoco, filtrarFaltando, folhasDaVista, folhasPorVista, larguraDoBolso, fraseDoEstojoVazio, frasePosicao, idsDe, mesmaOrdem, moverJunto, moverPara, moverPasso, nomeDaFalta, requisitoDaFalta,
  largurasSoltaveis, ordenarObtidas, rotuloDoSlot, resumoDoFichario, tamanhoDaCarta, teclaDeVista, totalDeVistas, vistaDoItem, vistaValida, POR_FOLHA, type Bolso,
} from "./fichario-modelo";
import { icone } from "./icones";
import { criarArmazemDoPerfil, frase, type ArmazemDoPerfil } from "./perfil-estado";
import { DESTAQUE_MAX, destaqueTrocado, escolhidasDoDestaque, nivelPorExtenso, passoDoDestaque } from "./perfil-modelo";

export interface TelaDoFichario {
  readonly elemento: HTMLElement;
  /** Mostra o fichário de `id` (nulo ou ausente = o da própria pessoa) e o lê de novo. Com `aba` (só no próprio), já entra com o Ateliê nela. */
  abrir(id?: string | null, aba?: AbaDoAtelie): Promise<void>;
  /** Solta os ouvintes (a tela saiu de vez). */
  desmontar(): void;
  readonly armazem: ArmazemDoPerfil;
  /**
   * Veste o fichário com outro `visual` sem remontar a tela (o Ateliê chama, com o fichário fechado ou aberto). `provar` = só na tela (experimentar sem gravar); sem `provar` = o que foi escolhido (vale até o app confirmar).
   * `null` volta ao salvo. A troca cruza em menos de 250 ms.
   */
  vestir(visual: object | null, opcoes?: { readonly provar?: boolean }): void;
}

export interface OpcoesDoFichario {
  /** O armazém que já existe (uma fonte só do perfil); sem ele a tela cria o seu. */
  readonly armazem?: ArmazemDoPerfil;
  /** Com ele a tela mostra "Voltar"; no app a barra lateral é o caminho e não há botão. */
  readonly aoVoltar?: () => void;
}

/** Quanto o ponteiro precisa andar para a pressão virar arrasto (abaixo disso é um clique). */
const DISTANCIA_DO_ARRASTO = 6;
/** No toque a reordenação começa com a pressão longa: segurar a carta parada por este tempo (e sem andar mais que a folga) a levanta do plástico. */
const PRESSAO_LONGA_MS = 450;
const FOLGA_DA_PRESSAO = 8;

interface Modelo {
  readonly eu: boolean;
  readonly obtidas: readonly InsigniaDoPerfil[];
  readonly faltando: readonly InsigniaQueFalta[];
  readonly emUso: string | null;
}

type Selecao = { readonly tipo: "obtida" | "falta"; readonly id: string };

interface Arrasto {
  readonly id: string;
  readonly ponteiro: number;
  readonly x0: number;
  readonly y0: number;
  readonly no: HTMLElement;
  ativo: boolean;
  /** Veio do dedo: só começa depois da pressão longa. */
  readonly toque: boolean;
  /** O temporizador da pressão longa (0 = nenhum). */
  espera: number;
  de: number;
  alvo: number;
  caixas: { readonly li: HTMLElement; readonly r: DOMRect }[];
}

function desmarcarAberto(chave: string): void {
  if (!abertos.delete(chave)) return;
  try { sessionStorage.setItem(CHAVE_ABERTOS, JSON.stringify([...abertos])); } catch { /* sem storage: vale só até a página recarregar */ }
}
/** Os fichários que já abriram (com a capa) nesta sessão do app: "eu" ou o id da conta do amigo. Reabrir um deles é só as cartas, sem o objeto fechado. Fora da tela: a tela é recriada junto com a página. */
const CHAVE_ABERTOS = "streemu.fichariosAbertos";
function lerAbertos(): Set<string> {
  try { const v: unknown = JSON.parse(sessionStorage.getItem(CHAVE_ABERTOS) ?? "[]"); return new Set(Array.isArray(v) ? v.filter((x): x is string => typeof x === "string").slice(0, 200) : []); } catch { return new Set(); }
}
const abertos = lerAbertos();
let placaAquecida = false; // a placa de vídeo já compilou os efeitos do livro nesta execução (ver `aquecerAPlaca`)
const espiaram = new Set<string>(); // os fichários cujas cartas Estelar já espiaram nesta sessão
function marcarAberto(chave: string): void {
  abertos.add(chave);
  try { sessionStorage.setItem(CHAVE_ABERTOS, JSON.stringify([...abertos])); } catch { /* sem storage: vale só até a página recarregar */ }
}

export function criarTelaDoFichario(motor: MotorDePerfil, opcoes: OpcoesDoFichario = {}): TelaDoFichario {
  const armazem = opcoes.armazem ?? criarArmazemDoPerfil(motor);
  const raiz = el("section", "fich");
  const anunciador = com(el("p", "fich-anuncio"), { "aria-live": "polite", "aria-atomic": "true" }); // fica fora do que se redesenha: o leitor de tela só anuncia texto que muda no mesmo nó
  const conteudo = el("div", "fich-conteudo");
  const voos = el("div", "fich-rev-voos"); // a camada das cartas que voam da revelação ao bolso (fora do que se redesenha)
  voos.setAttribute("aria-hidden", "true");
  raiz.append(anunciador, conteudo, voos);

  let alvo: string | null = null; // nulo = a própria pessoa
  let ficha: RespostaFichario | null = null;
  let erroDaFicha = "";
  let selecionada: Selecao | null = null;
  let ordemLocal: string[] | null = null; // a ordem que a pessoa acabou de fazer, até o app confirmar
  let envios = 0;
  let pendentes = 0;
  let leituras = 0;
  let nota = "";
  let notaDeErro = false;
  let arrasto: Arrasto | null = null;
  let suprimirClique = false;
  let redesenharDepois = false;
  let proprioVisto = armazem.estado().proprio;
  let encerrada = false;
  let geracaoDeAbrir = 0; // cada abrir() é uma geração: imagem grande que chega de um fichário anterior não entra na lista das guardadas
  let enfase: Enfase | null = null; // a carta aberta no centro (T2); só existe com `selecionada`
  let vista = 0; // a página (ou o par de folhas) à vista
  let folhas: 1 | 2 = 1;
  let focoDepois: string | null = null; // o id da carta que ganha o foco depois do próximo desenho (a vista mudou)
  let destaqueAgora: ReadonlySet<string> = new Set(); // as cartas do destaque (selo discreto)
  let larguraDoPalco = 0;
  let alturaDoPalco = 0;
  let observador: ResizeObserver | null = null;
  // ---- a revelação de insígnia nova (spec 054, fatia 3): o modelo (`fichario-revelacao-modelo.ts`) decide a fila e o estado; as peças (`fichario-revelacao-pecas.ts`) montam e animam
  let sessao: SessaoDeRevelacao | null = null;
  let detalhesDaSessao = new Map<string, InsigniaDoPerfil>(); // as novas que ainda não estão na lista do app (nome, raridade, camadas)
  let overlay: OverlayDeRevelacao | null = null; // a revelação de sempre (spec 042, 14), por cima do fichário
  let atelie: Atelie | null = null, embrulhos: EmbrulhosAbertos | null = null, abertoAntes = false; // o Ateliê (spec 057) e os embrulhos: camadas por cima, fora do que se redesenha
  let dispensada = false; // a pessoa fechou a revelação com cartas ainda de costas: só reabre pelo clique no verso do bolso
  let esperaDaFolha = 0; // até quando a folha ainda está virando
  let emVoo = 0; // voos de carta em curso
  const voando = new Set<string>(); // as que já pediram voo (a revelação fechada depois não as assenta de novo)
  let filaDeVoos: Promise<void> = Promise.resolve();
  const jaEntraram = new Set<string>(); // as que já assentaram no bolso nesta sessão do app
  const vistasAEnviar: string[] = [];
  let enviandoVistas = false;
  const fabrica: FabricaDeCartas = criarFabricaDeCartas(() => pintarCartas(), () => calma());
  /** Espera o fichário parar de abrir ou fechar: montar carta e compor imagem no meio da animação tomam os quadros dela. O teto é só para uma transição que não termine não segurar a fila para sempre. */
  async function calma(): Promise<void> {
    const ate = performance.now() + 3000;
    while (!encerrada && performance.now() < ate && (abrindoObjeto || fechamento !== null || (entrada !== null && entradaT0 !== 0))) await new Promise<void>((ok) => { window.setTimeout(ok, 60); });
  }
  const montadoCom = new Map<string, number>(); // o acabamento com que cada carta do bolso foi montada
  const bolsosDeMotor: BolsosDeMotor = criarBolsosDeMotor({ item: (id) => carregarItem(id).then((it) => { montadoCom.set(id, acabamentoDe(id)); return it; }), leve: () => leve(), calma: () => calma(), aoPrever: (pista) => aquecerAPlaca(pista) });
  let esfriar: (() => void) | null = null; // desfaz o aquecimento em curso
  /**
   * A primeira abertura de cada execução do app perdia ~1 s de quadros com a página livre: era a placa de vídeo compilando os efeitos do livro e das cartas (não fica guardado de uma execução para outra).
   * Com o fichário ainda fechado e a página ociosa, eles são desenhados por 0,7 s numa opacidade que não se vê; o clique que abre tira tudo na hora. Uma vez por execução; no modo leve não há animação a proteger.
   */
  function aquecerAPlaca(pista: HTMLElement): void {
    if (placaAquecida) return;
    const rodar = (): void => {
      if (placaAquecida || encerrada || !fechado || abrindoObjeto || fechamento !== null || leve() || document.hidden) return;
      placaAquecida = true;
      const folha = (): HTMLElement => el("div", "fich-folha", undefined, [el("div", "fich-grade", undefined, Array.from({ length: POR_FOLHA }, () => el("div", "fich-bolso", undefined, [el("span", "fich-carta fich-falta", undefined, [el("span", "fich-face fich-verso")])])))]);
      const livro = el("div", "fich-livro inclinado", undefined, [folha(), el("div", "fich-lombada"), folha()]);
      livro.dataset["folhas"] = "2";
      const no = com(el("div", "fich-palco fich-aquecer", undefined, [livro]), { "aria-hidden": "true" });
      pista.classList.add("aquecendo");
      raiz.append(no);
      const peca = montarLivro3d(livro, { leve: false, nome: tituloDaTela(), capa: true, frente: () => frente() }); // o 3D que gira na abertura, com a capa no meio do caminho
      if (peca.capa !== null) peca.capa.no.style.transform = peca.capa.pose(0.4);
      const fim = window.setTimeout(() => esfriar?.(), 700);
      esfriar = () => { esfriar = null; window.clearTimeout(fim); peca.desmontar(); no.remove(); pista.classList.remove("aquecendo"); };
    };
    if (typeof window.requestIdleCallback === "function") window.requestIdleCallback(rodar, { timeout: 1500 }); else window.setTimeout(rodar, 200);
  }
  /** As cartas da primeira folha (a que está em uso primeiro, depois na ordem da folha) montam com o fichário ainda fechado, no ocioso: quando ele abre, a moldura já está lá. */
  function previrCartas(): void {
    if (encerrada) return;
    const m = modelo();
    const interativas = m.obtidas.filter((i) => i.carta !== undefined && !i.carta.solo && !emRevelacao(i.id)); // a carta que ainda não assentou não monta o motor
    const primeiras = [...interativas.filter((i) => i.id === m.emUso), ...interativas.filter((i) => i.id !== m.emUso)].slice(0, POR_FOLHA).map((i) => i.id);
    preverImagens();
    if (primeiras.length > 0) bolsosDeMotor.prever(primeiras, larguraDaCarta);
  }
  /** A imagem parada das cartas da vista que vai abrir, no tamanho em que o bolso vai nascer: na abertura a composição espera a animação, e sem isto o bolso ficaria só com a arte pequena até o fim dela. */
  function preverImagens(): void {
    const w = conteudo.clientWidth, h = conteudo.clientHeight;
    if (encerrada || !fechado || ficha === null || w <= 0 || h <= 0) return;
    larguraDaCarta = larguraDoBolso(w, h) || larguraDaCarta;
    const n = folhasPorVista(w), de = vistaDoItem(vista * folhas * POR_FOLHA, n) * n * POR_FOLHA;
    for (const i of modelo().obtidas.slice(de, de + n * POR_FOLHA)) fabrica.pedir(pedidoDe(i), "baixa");
  }
  let esperaDaMedida = 0;
  const medidaDoFechado = typeof ResizeObserver === "undefined" ? null : new ResizeObserver(() => { window.clearTimeout(esperaDaMedida); if (fechado) esperaDaMedida = window.setTimeout(preverImagens, 250); }); // a janela mudou com ele fechado: o bolso vai nascer noutro tamanho
  medidaDoFechado?.observe(conteudo);

  const meuId = (): string => armazem.estado().proprio?.eu.id ?? "";
  const souEu = (): boolean => alvo === null || alvo === "eu" || (meuId() !== "" && alvo === meuId());
  const idDaLeitura = (): string => (souEu() ? (meuId() !== "" ? meuId() : "eu") : (alvo ?? "eu"));

  function anunciar(texto: string): void { anunciador.textContent = ""; anunciador.textContent = texto; }

  // ---------------------------------------------------------------- o que a tela mostra

  // ---------------------------------------------------------------- o fichário vestido (spec 057, 5)
  let visualDeProva: object | null = null; // o que o Ateliê está só experimentando
  let visualEscolhido: object | null = null; // o que a pessoa escolheu e o app ainda não confirmou
  let abertura: AberturaEspecial | null = null;
  let tomPosto = 1;
  /** O `visual` que vale agora: a prova, o que acabou de escolher, o do perfil próprio ou o da leitura (o do amigo só vem na leitura dele). */
  function visualBruto(): unknown {
    if (visualDeProva !== null) return visualDeProva;
    if (souEu()) return visualEscolhido ?? armazem.estado().proprio?.visual ?? ficha?.visual;
    return ficha?.visual;
  }
  const vestido = (): Vestido | null => resolverTema(visualBruto());
  /** O que vale para a tela toda (bolso, tom dos sons, material); idempotente. */
  function vestirATela(v: Vestido | null): void {
    aplicarBolso(conteudo, v?.bolso ?? "liso");
    const t = v?.tema.tom ?? 1;
    if (t !== tomPosto) { tomPosto = t; definirTom(t); }
    if (v !== null) void prepararMaterial(v.tema.material);
  }
  const frente = (vivo = false): HTMLElement => frenteDaCapa(vestido(), { vivo: vivo && !leve() });
  /** Troca o que está à vista, sem redesenhar: o objeto fechado, o livro aberto e o que estiver voando. */
  function revestir(): void {
    if (encerrada) return;
    const v = vestido();
    vestirATela(v);
    const suave = !leve();
    if (objetoNo !== null && objetoNo.isConnected) {
      vestirNo(objetoNo, v);
      trocarFrente(objetoNo.querySelector(".fich-face.frente > .fich-arte:not(.ev-saindo)"), frente(true), suave);
      ziperNo?.pingente(v?.pingente ?? "metal");
    }
    const livro = conteudo.querySelector<HTMLElement>(".fich-livro");
    if (livro !== null) { vestirNo(livro, v); if (suave) livro.animate([{ opacity: 0.6 }, { opacity: 1 }], { duration: 200, easing: "ease-out" }); }
  }
  function vestir(visual: object | null, o: { readonly provar?: boolean } = {}): void {
    if (o.provar === true) visualDeProva = visual;
    else { visualDeProva = null; visualEscolhido = visual; }
    revestir();
  }
  const soltarVida = pausarAVida(raiz);
  raiz.addEventListener("pointerdown", () => { abertura?.cancelar(); abertura = null; }, { capture: true });

  // ---------------------------------------------------------------- os acabamentos (spec 057, 3.1)
  /** O Ateliê só existe na própria conta e quando o app o manda. */
  const atelieMeu = (): AtelieDoPerfil | undefined => (souEu() ? (armazem.estado().proprio?.atelie ?? ficha?.atelie) : undefined);
  /** O acabamento (1 Especial, 2 Prisma, 3 Estelar) que a carta mostra: o em uso na própria, o que o amigo mostra na dele; 0 = original. */
  function acabamentoDe(id: string): number {
    const n = souEu() ? atelieMeu()?.cartas[id]?.emUso : ficha?.acabamentos?.[id];
    return n === 1 || n === 2 || n === 3 ? n : 0;
  }

  function modelo(comRevelacao = true): Modelo {
    const proprio = armazem.estado().proprio;
    if (souEu()) {
      const base = ficha !== null && ficha.erro === undefined ? ficha.insignias : (proprio?.insignias ?? []);
      const frescas = new Map((proprio?.insignias ?? []).map((i) => [i.id, i] as const)); // a escolha de moldura volta primeiro pelo perfil: a tela não espera a leitura do fichário
      const lista = base.map((i) => { const p = frescas.get(i.id); return p === undefined ? i : { ...i, nivel: p.nivel, moldura: p.moldura }; });
      const ordenadas = ordenarObtidas(lista, ordemLocal ?? ficha?.ordem ?? []);
      const obtidas = comRevelacao ? listaComRevelacao(ordenadas, sessao, detalhesDaSessao) : ordenadas; // as novas ainda de costas ocupam o bolso delas, no fim
      return { eu: true, obtidas, faltando: filtrarFaltando(ficha?.faltando, obtidas), emUso: proprio?.eu.insignia ?? ficha?.emUso ?? null };
    }
    return { eu: false, obtidas: ficha?.insignias ?? [], faltando: [], emUso: ficha?.emUso ?? null };
  }

  function tituloDaTela(): string {
    if (souEu()) return "Meu fichário";
    const p = armazem.estado().membros.find((m) => m.id === alvo);
    return p === undefined ? "Fichário de um amigo" : `Fichário de ${p.apelido}`;
  }

  async function ler(): Promise<void> {
    const minha = ++leituras;
    const id = idDaLeitura();
    try {
      const lida = await motor.perfilFichario(id);
      if (encerrada || minha !== leituras) return;
      ficha = lida; erroDaFicha = "";
      prepararSessao(); reenviarVistas();
      previrCartas();
      if (pendentes === 0) ordemLocal = null;
    } catch (e) {
      if (encerrada || minha !== leituras) return;
      ficha = null; erroDaFicha = frase(e);
    }
    desenhar();
  }

  async function abrir(id?: string | null, aba?: AbaDoAtelie): Promise<void> {
    alvo = id === undefined || id === null || id === "" ? null : id;
    const minha = ++geracaoDeAbrir;
    geracaoDaAbertura++; ziperVoltando = false;
    fecharCamadas();
    visualDeProva = null; visualEscolhido = null; abertura?.cancelar(); abertura = null;
    for (const id of grandesGuardadas.splice(0)) soltarGrande(id, true); // o fichário de outra conta: as imagens grandes do anterior saem antes de o modelo trocar
    ficha = null; erroDaFicha = ""; selecionada = null; ordemLocal = null; nota = ""; notaDeErro = false; vista = 0;
    anunciador.textContent = "";
    terminarEntrada(false); terminarViragem();
    overlay?.destruir(); overlay = null; dispensada = false; voos.replaceChildren(); voando.clear(); filaDeVoos = Promise.resolve(); sessao = null; detalhesDaSessao = new Map(); esperaDaFolha = 0; // a revelação é da conta que abre: a sessão nasce de novo quando a leitura chegar
    ziperNo?.desmontar(); ziperNo = null; // a casca reaproveita esta tela (telas-casca.ts): o zíper do fichário de antes não pode abrir o de agora
    chaveDoFichario = souEu() ? "eu" : String(alvo);
    limparFechamento(); fechadoAMao = false; itensDoMotor.clear(); decodificadas.clear();
    fechado = !abertos.has(chaveDoFichario); giroX = 0; giroY = 0; vistaF = VISTA_AJUSTADA; objetoNo = null; abrindoObjeto = false; arrastouObjeto = false;
    entrada = fechado ? "capa" : "cartas"; entradaT0 = 0; // a abertura roda quando o livro aparecer de verdade (pode esperar a leitura); fechado, só depois do clique
    desenhar();
    if (!armazem.estado().leu) await armazem.recarregar(); // o nome do amigo, a moldura e a própria conta vêm do armazém
    if (aba !== undefined && !armazem.podeAtelie()) await armazem.recarregar(); // o armazém da casca pode ter lido o perfil antes de o servidor responder: quem pediu a aba (a barra) já sabe do Ateliê
    if (aba !== undefined && !encerrada && minha === geracaoDeAbrir && souEu()) abrirAtelie(aba); // antes da leitura do fichário: o Ateliê só precisa do perfil
    await ler();
    if (!encerrada && minha === geracaoDeAbrir && semFilaDeNovas()) abrirOsEmbrulhos(); // sem fila de insígnia: o embrulho não disputa com a revelação
  }

  // ---------------------------------------------------------------- o Ateliê e os embrulhos (spec 057)

  const semFilaDeNovas = (): boolean => (ficha?.novas ?? []).length === 0 && (sessao === null || deCostas(sessao).length === 0);

  /** O fichário atrás do Ateliê segue a aba: aberto para ver os bolsos, fechado para ver a capa e o pingente. */
  function deixar(aberto: boolean): void {
    pularFechamento();
    if (aberto) { if (fechado) { abrirOFechado(); ziperNo?.pular(); } }
    else if (!fechado) { fecharEnfase(); fecharOFichario(); }
    else if (abrindoObjeto) { geracaoDaAbertura++; abrindoObjeto = false; ziperNo?.subir(); }
  }
  const vistoDoGuia = armazemDoGuia(motor);
  /** O guia do Ateliê, com uma insígnia da pessoa de exemplo: a que está em ênfase ou a que ela usa. */
  function abrirGuia(de: { readonly dono: Element; voltar(): HTMLElement | null }, preferida: string | null): void {
    const d = dadosDoArmazem(armazem, {}), p = armazem.estado().proprio;
    if (d === null || p === null) return;
    const i = exemploDeInsignia(p.insignias, preferida ?? p.eu.insignia);
    const pedido = i === null ? null : { ...pedidoDe(i, tamanhoDaCarta(88, window.devicePixelRatio || 1)), acabamento: 0 };
    abrirGuiaDoAtelie({
      onde: raiz, dono: de.dono, voltar: de.voltar, leve, armazem: vistoDoGuia,
      dados: { pessoa: d.pessoa, carta: i === null || pedido === null ? null : { id: i.id, arte: i.arte, url: fabrica.pronta(pedido) }, cor: d.visual.cor },
      ...(pedido === null ? {} : { imagem: fabrica.obter(pedido, true) }),
    });
  }
  let guiaMostrado = false; // sem armazém nenhum (storage bloqueado) o guia ainda só abre sozinho uma vez
  let novidadeMarcada = false;
  const botaoDoAtelie = (): HTMLButtonElement => {
    const b = com(el("button", "bt bt-secundario fich-atelie", undefined, [icone("agulha"), el("span", "bt-rotulo", "Ateliê")]), { type: "button", "data-foco": "atelie", "aria-label": "Abrir o Ateliê", title: "Ateliê: personalize o seu fichário" });
    b.addEventListener("click", () => abrirAtelie());
    pintarNovidade(b);
    return b;
  };
  /** A aura e o selo "Novo" do botão do Ateliê, até a primeira abertura. */
  function pintarNovidade(b: HTMLElement | null = conteudo.querySelector<HTMLElement>(".fich-atelie")): void {
    if (b === null) return;
    const modo = armazem.modoDoApp(); // transmitindo ou assistindo (foco), a aura infinita não gasta CPU
    const aviso = avisoDoAtelie(guiaMostrado || guiaFoiVisto(vistoDoGuia), auraParada(leve(), modo));
    b.classList.toggle("novo", aviso !== "nenhum");
    b.classList.toggle("parada", aviso === "parada");
    const selo = b.querySelector(".bt-selo");
    if (aviso === "nenhum") selo?.remove();
    else if (selo === null) b.append(el("span", "bt-selo", "Novo"));
    b.setAttribute("aria-label", aviso === "nenhum" ? "Abrir o Ateliê" : "Abrir o Ateliê, novidade");
  }
  /** Com `aba` a pessoa pediu essa aba de fora ("Editar perfil"): entra direto nela, sem o guia da primeira vez por cima (ele fica para a primeira abertura pelo botão). */
  function abrirAtelie(aba?: AbaDoAtelie): void {
    if (atelie !== null) return;
    const primeiraVez = aba === undefined && !guiaMostrado && !guiaFoiVisto(vistoDoGuia);
    abertoAntes = !fechado;
    atelie = atelieDoArmazem(armazem, {
      ...(aba === undefined ? {} : { aba }),
      vestir: (v, provar) => vestir(v, { provar }), mudo, leve, guia: (de) => abrirGuia(de, null), guiaVisto: () => guiaFoiVisto(vistoDoGuia),
      aoMudarDeAba: (a) => { const q = ficharioNaAba(a); if (q !== null) deixar(q); },
      aoFechar: () => {
        atelie?.desmontar(); atelie = null; raiz.classList.remove("com-atelie");
        if (abertoAntes) deixar(true);
        conteudo.querySelector<HTMLElement>('[data-foco="atelie"]')?.focus();
        dicas.cena(cenaDeAgora());
        conduzirRevelacao(); // a insígnia nova que esperou o Ateliê fechar
      },
    });
    if (atelie === null) return;
    raiz.classList.add("com-atelie");
    raiz.append(atelie.elemento);
    if (aba !== undefined) atelie.elemento.querySelector<HTMLElement>(`[data-foco="aba-${aba}"]`)?.focus();
    dicas.cena(null); // o fichário vira o provador: nada de mãozinha por baixo
    if (primeiraVez) { // a primeira vez já entra com o guia; fechado, o foco vai para o "?" dele
      const painelDoAtelie = atelie.elemento;
      guiaMostrado = true;
      abrirGuia({ dono: painelDoAtelie, voltar: () => painelDoAtelie.querySelector<HTMLElement>('[data-foco="atl-ajuda"]') }, null);
      painelDoAtelie.querySelector('[data-foco="atl-ajuda"]')?.removeAttribute("data-novo");
      pintarNovidade();
    }
  }
  function abrirOsEmbrulhos(): void {
    if (embrulhos !== null || !souEu()) return;
    embrulhos = embrulhosDoArmazem(armazem, { mudo, leve, aoFechar: () => { embrulhos = null; if (!encerrada) dicas.cena(cenaDeAgora()); } });
    if (embrulhos !== null) { fecharGuiaDoAtelie(); dicas.cena(null); raiz.append(embrulhos.elemento); } // uma camada por vez: o que chegou agora é o que a pessoa vê
  }
  /** Outro fichário, ou a tela saindo: as camadas não sobrevivem a quem as abriu. */
  function fecharCamadas(): void {
    fecharGuiaDoAtelie();
    atelie?.desmontar(); atelie = null; raiz.classList.remove("com-atelie");
    embrulhos?.fechar(); embrulhos = null;
  }

  // ---------------------------------------------------------------- reordenar

  function aplicarOrdem(nova: string[], id: string, seguir = false): void {
    const m = modelo();
    if (!m.eu || mesmaOrdem(nova, idsDe(m.obtidas))) return;
    if (ficha === null || ficha.erro !== undefined) { // sem a leitura do fichário a tela mostra a ordem do catálogo: guardar a partir dela trocaria a ordem da conta em todos os aparelhos
      nota = "Ainda não li a ordem do seu fichário. Tente de novo em instantes."; notaDeErro = true;
      anunciar(nota);
      desenhar();
      void ler();
      return;
    }
    const insignia = m.obtidas.find((i) => i.id === id);
    ordemLocal = nova;
    if (seguir) vista = vistaDoItem(nova.indexOf(id), folhas); // a carta movida pelo teclado leva a vista junto
    anunciar(frasePosicao(insignia?.nome ?? "Insígnia", nova.indexOf(id) + 1, nova.length));
    nota = ""; notaDeErro = false;
    if (seguir) focoDepois = id;
    desenhar();
    const meu = ++envios;
    pendentes++;
    motor.ficharioOrdenar(nova).then((r) => {
      pendentes--;
      if (encerrada || meu !== envios) return;
      ficha = { ...r, ordem: r.ordem ?? nova };
      ordemLocal = null; erroDaFicha = "";
      desenhar();
    }).catch(async (e: unknown) => {
      pendentes--;
      if (encerrada || meu !== envios) return;
      ordemLocal = null; // volta ao que o app tem
      nota = `${frase(e)} A ordem voltou ao que estava.`; notaDeErro = true;
      anunciar("Não consegui guardar a ordem. Ela voltou ao que estava.");
      desenhar();
      await ler();
    });
  }

  function moverNoTeclado(id: string, passo: number | "inicio" | "fim"): void {
    const ids = idsDe(modelo().obtidas);
    const nova = passo === "inicio" ? moverPara(ids, id, 0) : passo === "fim" ? moverPara(ids, id, ids.length - 1) : moverPasso(ids, id, passo);
    aplicarOrdem(nova, id, true);
  }

  function ligarArrasto(no: HTMLElement, id: string): void {
    no.addEventListener("pointerdown", (e) => {
      suprimirClique = false;
      if (e.button !== 0) return;
      const toque = e.pointerType === "touch";
      if (toque && (arrasto !== null || selecionada !== null || abrindoObjeto)) return; // um segundo dedo não inicia outra reordenação
      const a: Arrasto = { id, ponteiro: e.pointerId, x0: e.clientX, y0: e.clientY, no, ativo: false, toque, espera: 0, de: -1, alvo: -1, caixas: [] };
      arrasto = a;
      // dedo: segurar ~450 ms sem andar levanta a carta do plástico (uma vibração, se o aparelho tiver) e ela passa a seguir o dedo, com a mesma reordenação do mouse; andar antes disso é virar a página ou rolar, como sempre
      if (toque) a.espera = window.setTimeout(() => { a.espera = 0; if (arrasto !== a) return; if (!a.no.isConnected) { arrasto = null; return; } /* a tela foi redesenhada com o dedo parado: a carta é outra, este arrasto não vale */ ativar(a); a.no.classList.add("levantada"); try { navigator.vibrate?.(12); } catch { /* sem vibração */ } }, PRESSAO_LONGA_MS);
      try { no.setPointerCapture(e.pointerId); } catch { /* sem captura o arrasto só não segue fora do botão */ }
    });
    // a reordenação já começou: o navegador não pode tomar o dedo para rolar ou virar a página (só vale antes de o dedo se mexer, por isso o ouvinte não é passivo)
    no.addEventListener("touchmove", (e) => { if (arrasto?.toque === true && arrasto.ativo && e.cancelable) e.preventDefault(); }, { passive: false });
    no.addEventListener("contextmenu", (e) => { if (arrasto?.toque === true) e.preventDefault(); }); // a pressão longa do toque abriria o menu do sistema
    /** O arrasto começou (mouse: passou da distância; dedo: pressão longa): mede os bolsos uma vez e marca a carta. */
    function ativar(a: Arrasto): void {
      a.ativo = true;
      a.caixas = [...conteudo.querySelectorAll<HTMLElement>("[data-bolso]")].map((li) => ({ li, r: li.getBoundingClientRect() })); // medidas uma vez: durante o arrasto só o dedo se move
      a.de = a.caixas.findIndex((c) => c.li.dataset["bolso"] === id);
      a.no.classList.add("arrastando");
      conteudo.classList.add("fich-arrastando");
    }
    no.addEventListener("pointermove", (e) => {
      const a = arrasto;
      if (a === null || a.id !== id || e.pointerId !== a.ponteiro) return;
      const dx = e.clientX - a.x0;
      const dy = e.clientY - a.y0;
      if (!a.ativo) {
        if (a.toque) { // ainda não levantou: andar além da folga é rolagem, giro ou a página virando, não reordenação
          if (Math.hypot(dx, dy) > FOLGA_DA_PRESSAO) { window.clearTimeout(a.espera); a.espera = 0; arrasto = null; }
          return;
        }
        if (Math.hypot(dx, dy) < DISTANCIA_DO_ARRASTO) return;
        ativar(a);
      }
      a.no.style.transform = `translate(${dx}px, ${dy}px)`;
      const x = e.clientX, y = e.clientY;
      let melhor = -1, menor = Infinity;
      a.caixas.forEach((c, k) => {
        const cx = c.r.left + c.r.width / 2, cy = c.r.top + c.r.height / 2;
        const dentro = x >= c.r.left && x <= c.r.right && y >= c.r.top && y <= c.r.bottom;
        const d = dentro ? -1 : Math.hypot(x - cx, y - cy);
        if (d < menor) { menor = d; melhor = k; }
      });
      if (melhor !== a.alvo) {
        a.alvo = melhor;
        a.caixas.forEach((c, k) => {
          if (k === melhor && k !== a.de) c.li.dataset["lado"] = k < a.de ? "antes" : "depois";
          else delete c.li.dataset["lado"];
        });
      }
    });
    const soltar = (e: PointerEvent, confirmar: boolean): void => {
      const a = arrasto;
      if (a === null || a.id !== id || e.pointerId !== a.ponteiro) return;
      arrasto = null;
      window.clearTimeout(a.espera); a.espera = 0;
      try { no.releasePointerCapture(e.pointerId); } catch { /* já solto */ }
      if (!a.ativo) return;
      suprimirClique = true; // o clique que o navegador manda depois do arrasto não abre a carta
      setTimeout(() => { suprimirClique = false; }, 0); // o clique vem logo depois do pointerup; se não vier (soltou fora do botão), a flag não pode engolir o próximo Enter ou Espaço
      a.no.classList.remove("arrastando", "levantada");
      a.no.style.transform = "";
      conteudo.classList.remove("fich-arrastando");
      const vizinha = a.alvo >= 0 ? a.caixas[a.alvo]?.li.dataset["bolso"] : undefined; // a insígnia do bolso, e não o número dele: a lista pode ter mudado no meio do arrasto (o catálogo carregou)
      for (const c of a.caixas) delete c.li.dataset["lado"];
      if (confirmar && vizinha !== undefined && a.alvo !== a.de) aplicarOrdem(moverJunto(idsDe(modelo().obtidas), id, vizinha, a.alvo > a.de), id);
      else if (redesenharDepois) desenhar();
      redesenharDepois = false;
      focarSlot(id);
    };
    no.addEventListener("pointerup", (e) => soltar(e, true));
    no.addEventListener("pointercancel", (e) => soltar(e, false));
    no.addEventListener("lostpointercapture", (e) => soltar(e, false));
  }

  // ---------------------------------------------------------------- as cartas

  function focarSlot(id: string): void { conteudo.querySelector<HTMLElement>(`[data-foco="${CSS.escape(`slot-${id}`)}"]`)?.focus(); }

  const cartasDaVista = (): HTMLElement[] => [...conteudo.querySelectorAll<HTMLElement>("[data-slot]")];

  /** Setas sem modificador andam pelas cartas da vista (uma parada só no Tab); na ponta, a seta lateral passa de folha. */
  function andarPelasCartas(de: HTMLElement, tecla: string): boolean {
    const todos = cartasDaVista();
    const k = todos.indexOf(de);
    if (k < 0) return false;
    const ponta = k === 0 ? "inicio" : k === todos.length - 1 ? "fim" : "meio";
    const passoDeVista = teclaDeVista(tecla, ponta);
    if (passoDeVista !== 0) { irParaVista(vista + passoDeVista, passoDeVista < 0 ? "fim" : "inicio"); return true; }
    const dest = destinoDoFoco(tecla, k, todos.length);
    if (dest === null) return false;
    const destino = todos[dest];
    if (destino === undefined) return false;
    for (const t of todos) t.tabIndex = t === destino ? 0 : -1;
    destino.focus();
    return true;
  }

  /** Passa de página; `foco` diz qual carta recebe o foco na nova vista (a primeira ou a última), nulo = o foco não anda. */
  function irParaVista(nova: number, foco: "inicio" | "fim" | null = null): void {
    const total = totalDeVistas(bolsos().length, folhas);
    const v = vistaValida(nova, total);
    if (v === vista) return;
    const direcao = v > vista ? "dir" : "esq";
    aquecerSom(); // botão, seta, roda ou tecla: o áudio já está de pé quando a folha vira
    pularEntrada();
    const velhas = capturarFolhas(); // as folhas de antes, para a página virar por cima do desenho novo
    vista = v;
    desenhar(direcao, velhas);
    if (foco !== null) { const t = cartasDaVista(); const alvoFoco = foco === "inicio" ? t[0] : t[t.length - 1]; for (const c of t) c.tabIndex = c === alvoFoco ? 0 : -1; alvoFoco?.focus(); }
  }

  const bolsos = (): Bolso[] => { const m = modelo(); return bolsosDoFichario(m.obtidas, m.faltando); };

  function cartaDeObtida(i: InsigniaDoPerfil, pos: number, total: number, m: Modelo): HTMLElement {
    const emUso = i.id === m.emUso;
    const aberta = selecionada?.tipo === "obtida" && selecionada.id === i.id;
    const url = fabrica.pronta(pedidoDe(i));
    const filhos: Node[] = [faceDaCarta(i, url)];
    filhos.push(rotuloDaCarta(i));
    // selos discretos (só ícone; o texto está na dica): em uso no nome e no destaque
    const selos: Node[] = [];
    if (emUso) selos.push(com(el("span", "fich-selo fich-selo-uso", undefined, [icone("pessoa")]), { title: m.eu ? "Em uso no seu nome" : "Em uso no nome" }));
    if (destaqueAgora.has(i.id)) selos.push(com(el("span", "fich-selo fich-selo-destaque", undefined, [icone("estrela")]), { title: "No destaque" }));
    if (selos.length > 0) filhos.push(el("span", "fich-selos", undefined, selos));
    const b = com(el("button", `fich-carta${m.eu ? " fich-movel" : ""}`, undefined, filhos), {
      type: "button", "aria-pressed": String(aberta), "aria-label": rotuloDoSlot(i.nome, nivelPorExtenso(i.nivel), pos + 1, total, emUso, m.eu, destaqueAgora.has(i.id)),
      "data-slot": i.id, "data-foco": `slot-${i.id}`, "data-raridade": i.raridade,
    });
    b.classList.toggle("aberta", aberta);
    let esperaDoHover = 0;
    b.addEventListener("pointerenter", (e) => { if (e.pointerType === "mouse" && !aberta && !leve()) esperaDoHover = window.setTimeout(() => precarregar(i.id, "baixa"), 70); }); // 70 ms: passar o mouse por cima não pede imagem de todas as cartas; no modo leve (live) o hover não pede nada
    b.addEventListener("pointerleave", () => { window.clearTimeout(esperaDoHover); soltarPalpite(i.id); });
    b.addEventListener("click", () => {
      if (suprimirClique) { suprimirClique = false; return; }
      selecionada = aberta ? null : { tipo: "obtida", id: i.id };
      if (selecionada !== null) dicas.fez("aberto-tirar");
      desenhar();
      if (selecionada === null) focarSlot(i.id); // aberta, o foco vai para a carta em ênfase
    });
    b.addEventListener("keydown", (e) => {
      if (m.eu && (e.altKey || e.ctrlKey) && !e.shiftKey) {
        const passo = e.key === "ArrowLeft" || e.key === "ArrowUp" ? -1 : e.key === "ArrowRight" || e.key === "ArrowDown" ? 1 : e.key === "Home" ? "inicio" : e.key === "End" ? "fim" : null;
        if (passo !== null) { e.preventDefault(); moverNoTeclado(i.id, passo); }
        return;
      }
      if (!e.altKey && !e.ctrlKey && !e.metaKey && andarPelasCartas(b, e.key)) e.preventDefault();
    });
    if (m.eu) ligarArrasto(b, i.id);
    return b;
  }

  /** O verso do que falta: sem arte e sem cor de raridade. A especial que falta chega sem nome: a carta se chama "Especial". */
  function cartaDeFalta(f: InsigniaQueFalta): HTMLElement {
    const aberta = selecionada?.tipo === "falta" && selecionada.id === f.id;
    const nome = nomeDaFalta(f);
    const b = com(el("button", "fich-carta fich-falta", undefined, [versoDaCarta(f)]), { type: "button", "aria-pressed": String(aberta), "aria-label": requisitoDaFalta(f) !== null ? `Ainda não tem. ${dicaDaFalta(f)}` : `${nome}, ainda não tem. ${dicaDaFalta(f)}`, "data-slot": f.id, "data-foco": `slot-${f.id}` });
    b.classList.toggle("aberta", aberta);
    b.addEventListener("click", () => { selecionada = aberta ? null : { tipo: "falta", id: f.id }; if (selecionada !== null) dicas.fez("aberto-tirar"); desenhar(); if (selecionada === null) focarSlot(f.id); });
    b.addEventListener("keydown", (e) => { if (!e.altKey && !e.ctrlKey && !e.metaKey && andarPelasCartas(b, e.key)) e.preventDefault(); });
    return b;
  }

  /** O pedido da imagem parada de uma carta, no tamanho que a grade mostra agora. */
  function pedidoDe(i: InsigniaDoPerfil, largura?: number): Parameters<FabricaDeCartas["pronta"]>[0] {
    return { id: i.id, camadas: i.carta?.camadas ?? [], solo: i.carta?.solo ?? true, arte: i.arte, largura: largura ?? tamanhoDaCarta(larguraDaCarta, window.devicePixelRatio || 1), acabamento: acabamentoDe(i.id) };
  }
  let larguraDaCarta = 120;
  /** A largura da imagem da carta em ênfase: a carta chega a ~500 px de largura na tela (700 de altura), então a imagem do voo tem 640 px; a grade usa a menor da escada que cobre o bolso. */
  const GRANDE = 640;
  /** A imagem do zoom nítido: o teto da arte do pacote (LARGURA_NITIDA); só nasce quando a carta assenta ampliada e é solta ao fechar. */
  const NITIDA = LARGURA_NITIDA;

  /** Põe nas cartas da vista a imagem que já saiu e pede as que faltam (uma de cada vez, a fila é da fábrica). */
  function pintarCartas(): void {
    if (encerrada) return;
    const porId = new Map(modelo().obtidas.map((i) => [i.id, i] as const));
    for (const img of conteudo.querySelectorAll<HTMLImageElement>("img[data-carta]")) {
      const i = porId.get(img.dataset["carta"] ?? "");
      if (i === undefined) continue;
      const com = montadoCom.get(i.id);
      if (com !== undefined && com !== acabamentoDe(i.id)) { montadoCom.delete(i.id); bolsosDeMotor.refazer(i.id); }
      const p = pedidoDe(i);
      const url = fabrica.pronta(p);
      if (url !== null) { if (img.src !== url) img.src = url; img.parentElement?.classList.add("pronta"); }
      else fabrica.pedir(p);
      if (img.parentElement !== null && !emRevelacao(i.id)) bolsosDeMotor.ligar(img.parentElement, i.id); // a carta de verdade (motor parado, com moldura) cobre a imagem quando fica pronta
    }
    enfase?.repintar(); // saiu uma imagem: a carta em ênfase que a esperava (voou só com a forma) a mostra
  }

  // ---- antes do clique: o que a ênfase vai precisar (a imagem grande já decodificada e o item do motor) começa a vir quando o mouse toca o bolso e, no toque, quando o dedo aperta

  const decodificadas = new Map<string, HTMLImageElement>(); // segura as imagens grandes já decodificadas das últimas cartas tocadas: o navegador as guarda enquanto alguém as referencia
  const itensDoMotor = new Map<string, { readonly t: number; readonly item: ItemDaCarta | null }>();
  const pedidosDeItem = new Set<string>();
  const VALIDADE_DO_ITEM = 30_000;
  const itemEmCache = (id: string): ItemDaCarta | null | undefined => { const c = itensDoMotor.get(id); return c !== undefined && performance.now() - c.t < VALIDADE_DO_ITEM ? c.item : undefined; };
  /** O item com o acabamento de agora (o guardado é o do app, sem ele). */
  function vestirItem(id: string, item: ItemDaCarta | null): ItemDaCarta | null {
    const n = acabamentoDe(id);
    return item === null || n === 0 ? item : ({ ...item, acabamento: n } as ItemDaCarta);
  }
  function carregarItem(id: string): Promise<ItemDaCarta | null> {
    const guardado = itemEmCache(id);
    if (guardado !== undefined) return Promise.resolve(vestirItem(id, guardado));
    pedidosDeItem.add(id);
    return motor.perfilCarta(id, souEu() ? undefined : (alvo ?? undefined)).then((item) => { itensDoMotor.set(id, { t: performance.now(), item }); return vestirItem(id, item); }).finally(() => { pedidosDeItem.delete(id); }); // no fichário de um amigo, o app confere se ELE tem a secreta; o modo leve da resposta já chegou ao armazém (o motor nasce no modo certo)
  }
  function decodificar(url: string): void {
    if (decodificadas.has(url)) return;
    const im = new Image();
    im.decoding = "async"; im.src = url;
    decodificadas.set(url, im);
    if (decodificadas.size > GRANDES_GUARDADAS) { const velha = decodificadas.keys().next().value; if (velha !== undefined) decodificadas.delete(velha); }
    void im.decode().catch(() => undefined);
  }
  /** As imagens grandes (640 px) que a tela guarda além da carta em ênfase: só as últimas; as mais velhas são soltas (cada uma é um data: de centenas de KB). */
  const GRANDES_GUARDADAS = 3;
  const grandesGuardadas: string[] = []; // ids, a mais recente por último
  let ultimoToque: string | null = null; // o bolso que o dedo apertou por último: o que ele pediu não se cancela ao sair
  function guardarGrande(id: string): void {
    const k = grandesGuardadas.indexOf(id);
    if (k >= 0) grandesGuardadas.splice(k, 1);
    grandesGuardadas.push(id);
    while (grandesGuardadas.length > GRANDES_GUARDADAS) { const velho = grandesGuardadas.shift(); if (velho !== undefined) soltarGrande(velho); }
  }
  function soltarGrande(id: string, forcar = false): void {
    if (!forcar && (enfase?.id === id || (selecionada?.tipo === "obtida" && selecionada.id === id))) return; // a que está em ênfase fica
    const i = modelo().obtidas.find((x) => x.id === id);
    if (i === undefined) return;
    const g = pedidoDe(i, GRANDE);
    if (g.largura === pedidoDe(i).largura) return; // a grade usa esta mesma imagem
    const url = fabrica.pronta(g);
    if (url !== null) decodificadas.delete(url);
    fabrica.liberar(g);
  }
  /** O mouse saiu do bolso: o palpite do hover que ainda espera na fila (ninguém olha mais) sai dela. */
  function soltarPalpite(id: string): void {
    if (ultimoToque === id) return;
    const i = modelo().obtidas.find((x) => x.id === id);
    if (i === undefined) return;
    const g = pedidoDe(i, GRANDE);
    if (g.largura === pedidoDe(i).largura || (selecionada?.tipo === "obtida" && selecionada.id === id)) return;
    if (fabrica.pronta(g) === null) fabrica.cancelar(g); // o que já está assando termina e entra no guardado
  }
  /**
   * Pede a imagem grande da carta, a decodifica quando sair e pede o item do motor. Não toca o áudio: o hover não acorda o áudio do PC.
   * `"baixa"` (hover): fica atrás das miniaturas da grade e sai da fila se o mouse sair antes; `true` (o aperto, que já é o gesto): na frente.
   */
  function precarregar(id: string, prioridade: boolean | "baixa" = true): void {
    const i = modelo().obtidas.find((x) => x.id === id);
    if (i === undefined || encerrada) return;
    const grande = pedidoDe(i, GRANDE);
    if (grande.largura !== pedidoDe(i).largura) {
      fabrica.pedir(grande, prioridade);
      const geracao = geracaoDeAbrir;
      void fabrica.obter(grande, prioridade).then((url) => { if (url === null) return; if (geracao !== geracaoDeAbrir) { fabrica.liberar(grande); return; } decodificar(url); guardarGrande(id); }); // de um fichário anterior: a imagem não entra na lista, e o pedido é solto
    }
    if (!pedidosDeItem.has(id) && itemEmCache(id) === undefined) void carregarItem(id).catch(() => undefined);
  }

  function medirCartas(): void {
    const c = conteudo.querySelector<HTMLElement>(".fich-bolso");
    const w = c?.getBoundingClientRect().width ?? 0;
    if (w > 0) larguraDaCarta = w;
  }

  // ---------------------------------------------------------------- a carta em ênfase (T2)

  const origemDe = (id: string) => (): HTMLElement | null => conteudo.querySelector<HTMLElement>(`[data-foco="${CSS.escape(`slot-${id}`)}"]`);
  /**
   * O modo leve do app (live no ar, assistindo, Cinema, jogo em tela cheia, "Animações leves") e o som (sino, teste automático) moram no armazém, que vive mais que a tela: vêm já na abertura do fichário
   * (`perfil.fichario`) e na carta, e mudam por aviso do app, sem sondar (até 2 s depois de a live começar). Antes de o app dizer, os sons ficam mudos.
   */
  const reduzido = (): boolean => typeof matchMedia === "function" && matchMedia("(prefers-reduced-motion: reduce)").matches;
  const escolhido = (): boolean => armazem.modoDoApp().leve; // o modo leve é só a escolha da pessoa (o botão da folha ou "Animações leves"): nem a live, nem o PC fraco o ligam sozinhos
  const leve = (): boolean => escolhido() || reduzido(); // o "reduzir movimento" do Windows é escolha de acessibilidade: corta as transições e cala o som, sem ligar o botão
  const leveDaRevelacao = (): boolean => revelacaoEhLeve(leve(), armazem.modoDoApp().transmitindo); // na live a revelação (e só ela) segue leve
  const mudo = (): boolean => somMudo(armazem.modoDoApp(), reduzido());
  const tocar = (som: Som, pan?: number): void => sons.tocar(som, mudo(), pan);
  const aquecerSom = (): void => sons.aquecer(mudo());
  /** A ambiência (a "sala" do fichário): só com o fichário ABERTO e à vista (fechado, a capa em ênfase não conta), mais baixa com a carta em ênfase; some com fade ao fechar e ao sair, e cala como os outros sons. */
  let comLivroNaTela = false;
  let somDaCarta = false; // a carta em ênfase tem som próprio tocando (a abertura, ou o ambiente da única): a cama do fichário quase some
  const sincronizarAmbiencia = (): void => sons.ambiente(comLivroNaTela && !fechado && !encerrada, enfase !== null, mudo, somDaCarta && enfase !== null);

  // ---------------------------------------------------------------- as dicas da primeira vez (sem texto): uma mãozinha faz o gesto uma vez e some quando a pessoa o faz

  /** Onde e como cada dica faz o gesto agora (px relativos à tela do fichário); nulo = o alvo não está à vista. */
  function alvoDaDica(id: DicaId, v: Variante): AlvoDeDica | null {
    const base = raiz.getBoundingClientRect();
    const ponto = (x: number, y: number): { x: number; y: number } => ({ x: x - base.left, y: y - base.top });
    const caixa = (sel: string): DOMRect | null => { const n = raiz.querySelector<HTMLElement>(sel); if (n === null) return null; const r = n.getBoundingClientRect(); return r.width > 0 && r.height > 0 ? r : null; };
    switch (id) {
      case "fechado-girar": { const r = caixa(".fich-objeto"); return r === null ? null : { tipo: "arrastar", de: ponto(r.right - r.width * 0.1, r.top + r.height * 0.55), para: ponto(r.left + r.width * 0.3, r.top + r.height * 0.42) }; }
      case "fechado-zoom": { const r = caixa(".fich-objeto"); return r === null ? null : { tipo: v === "toque" ? "pinca" : "roda", de: ponto(r.left + r.width / 2, r.top + r.height / 2) }; }
      case "fechado-abrir": { // puxar o zíper pela lingueta de verdade; de costas ela não aparece: a mão vai ao botão "Abrir"
        if (!capaAFrente(giroY)) { const b = caixa('[data-foco="abrir-fichario"]'); return b === null ? null : { tipo: "clique", de: ponto(b.left + b.width / 2, b.top + b.height / 2) }; }
        const r = caixa(".fich-objeto"), z = caixa(".zp-lingueta");
        if (r === null || z === null) return null;
        const x = z.left + z.width / 2, y = z.top + z.height * 0.3;
        return { tipo: "arrastar", de: ponto(x, y), para: ponto(x + r.width * 0.37, y) };
      }
      case "aberto-tirar": { const r = caixa("[data-slot]"); return r === null ? null : { tipo: "clique", de: ponto(r.left + r.width / 2, r.top + r.height / 2) }; }
      case "aberto-girar": { const r = caixa(".fich-livro"); return r === null ? null : { tipo: "arrastar", de: ponto(r.left + 7, r.top + r.height * 0.55), para: ponto(r.left + r.width * 0.3, r.top + r.height * 0.5) }; }
      case "enfase-inclinar": { const r = caixa(".enf-voo"); return r === null ? null : { tipo: "arrastar", de: ponto(r.right - r.width * 0.07, r.top + r.height * 0.5), para: ponto(r.right - r.width * 0.34, r.top + r.height * 0.58) }; }
      case "enfase-virar": { const r = enfase?.vira() === true ? caixa(".enf-voo") : null; return r === null ? null : { tipo: "arrastar", de: ponto(r.left + r.width * 0.07, r.top + r.height * 0.5), para: ponto(r.left + r.width * 0.93, r.top + r.height * 0.5) }; }
      case "enfase-lupa": { const r = raiz.querySelector(".enf.sem-zoom") !== null ? null : caixa(".enf-voo"); return r === null ? null : { tipo: v === "toque" ? "pinca" : "roda", de: ponto(r.left + r.width / 2, r.top + r.height / 2) }; }
      case "enfase-guardar": { const r = caixa('[data-foco="fechar-enfase"]'); return r === null ? null : { tipo: "pulso", de: ponto(r.left + r.width / 2, r.top + r.height / 2) }; }
    }
  }
  /** O que a dica deixa de fazer: nada de gesto na cara de quem está noutra coisa (revelação aberta ou carta voando), no modo leve, com movimento reduzido ou com o app pedindo silêncio (live, assistindo, Cinema, jogo em tela cheia). */
  const semDicas = (): boolean => !dicaPermitida({ revelacaoAberta: overlay !== null, cartaVoando: emVoo > 0, leve: leve(), appSabido: armazem.modoDoApp().sabido, appPedeSilencio: appPedeSilencio(armazem.modoDoApp()), transmitindo: armazem.modoDoApp().transmitindo });
  /** Onde as dicas vistas moram: no app, o próprio app (a página da casca não tem `localStorage`: gravar ali falhava calado e a dica voltava a cada abertura); no navegador, o `localStorage`. */
  const armazemDeDicas = motor.dicasVistas === undefined || motor.dicasMarcar === undefined ? undefined : {
    getItem: (chave: string): string | null => (chave === CHAVE_DICAS ? JSON.stringify(motor.dicasVistas?.() ?? []) : null),
    setItem: (chave: string, valor: string): void => { if (chave !== CHAVE_DICAS) return; try { const v: unknown = JSON.parse(valor); if (Array.isArray(v)) motor.dicasMarcar?.(v.filter((x): x is string => typeof x === "string")); } catch { /* valor ruim: nada a marcar */ } },
  };
  const dicas = criarDicas(raiz, {
    leve: () => leve(),
    ...(armazemDeDicas === undefined ? {} : { armazem: armazemDeDicas }),
    // ampliado, os alvos (o puxador, as bordas, o X) saem da tela; com o guia na frente, a dica tocaria escondida e já contaria como vista
    pronto: () => !semDicas() && !guiaAberto() && !(fechado && (vistaF.s > 1.02 || molaDoObjeto !== null)) && (fechado || entrada === null) && fechamento === null && arrasto === null && !abrindoObjeto && giroAberto === null && !gestoDoObjeto && !document.hidden && raiz.getClientRects().length > 0 && (selecionada === null || (enfase !== null && enfase.parada())),
    alvo: alvoDaDica,
  });
  raiz.addEventListener("pointerdown", (e) => dicas.ponteiro(e.pointerType), { capture: true });
  /** A cena de agora: o objeto fechado, o livro aberto ou a carta em ênfase (a que falta não tem gestos). */
  function cenaDeAgora(): CenaDeDica | null {
    if (semDicas() || atelie !== null || embrulhos !== null) return null;
    if (selecionada !== null) return selecionada.tipo === "obtida" ? "enfase" : null;
    if (fechado) return conteudo.querySelector(".fich-objeto") !== null ? "fechado" : null;
    return conteudo.querySelector(".fich-livro") !== null ? "aberto" : null;
  }

  /** O que a ênfase mostra agora de uma carta da conta. */
  function dadosDaEnfase(i: InsigniaDoPerfil, m: Modelo): DadosDaEnfase {
    const k = m.obtidas.findIndex((x) => x.id === i.id);
    const acabamento = acabamentoDaEnfase(i.id);
    return { insignia: i, eu: m.eu, emUso: i.id === m.emUso, posicao: k + 1, total: m.obtidas.length, molduras: armazem.estado().molduras, ...(m.eu ? { destaque: destaqueDaEnfase(i, m) } : {}), ...(acabamento === undefined ? {} : { acabamento }) };
  }

  const falhaDoAtelie = (ok: boolean): string | null => (ok ? null : (armazem.estado().erro || "Não consegui agora. Tente de novo."));

  /** A escada da carta própria (só com o Ateliê): o que escolher e o que falta. */
  function acabamentoDaEnfase(id: string): DadosDaEnfase["acabamento"] {
    const a = atelieMeu(), c = a?.cartas[id];
    if (a === undefined || c === undefined || !armazem.podeAtelie()) return undefined;
    return {
      liberado: c.liberado, emUso: c.emUso, passo: c.passo, proximo: c.proximo, custo: c.reforco, saldo: a.retalhos,
      escolher: (valor) => armazem.atelie({ acao: "acabamento", insignia: id, valor }).then(falhaDoAtelie),
      reforcar: () => armazem.atelie({ acao: "reforcar", insignia: id }).then(falhaDoAtelie),
      guia: (de) => abrirGuia(de, id),
    };
  }

  /** O "★ Destaque" da carta (só a própria): o destaque de agora vem do perfil próprio (que já traz a escolha nova antes de o app confirmar). */
  function destaqueDaEnfase(i: InsigniaDoPerfil, m: Modelo): NonNullable<DadosDaEnfase["destaque"]> {
    const escolhidas = escolhidasDoDestaque(m.obtidas, armazem.estado().proprio !== null ? armazem.estado().proprio?.destaque : ficha?.destaque); // o perfil próprio já lido manda (sem "destaque" = nenhum); a ficha só vale antes dele
    const ativo = escolhidas.includes(i.id);
    return {
      ativo, cheio: !ativo && escolhidas.length >= DESTAQUE_MAX,
      atuais: escolhidas.map((id) => m.obtidas.find((x) => x.id === id)).filter((x): x is InsigniaDoPerfil => x !== undefined),
      alternar: () => { const passo = passoDoDestaque(escolhidas, i.id); if (passo.acao !== "trocar") void armazem.destacar(passo.lista); },
      trocar: (sai) => { void armazem.destacar(destaqueTrocado(escolhidas, sai, i.id)); },
    };
  }

  function acoesDaEnfase(id: string): AcoesDaEnfase {
    return {
      usar: (usar) => { void armazem.escolher({ insignia: usar ? id : null }); },
      moldura: (n) => { void armazem.escolher({ molduraDe: id, moldura: n }); },
      carta: (alvoId) => carregarItem(alvoId),
      itemPronto: itemEmCache,
      bolso: bolsosDeMotor,
      imagem: (i) => fabrica.pronta(pedidoDe(i, NITIDA)) ?? fabrica.pronta(pedidoDe(i, GRANDE)), // a miniatura da grade nunca: esticada na ênfase ela é o degrau que a pessoa via
      nitida: (i) => fabrica.obter(pedidoDe(i, NITIDA)),
      liberarNitida: (i) => fabrica.liberar(pedidoDe(i, NITIDA)),
      aoFechar: fecharEnfase,
      gesto: (id) => dicas.fez(id),
      assentou: () => dicas.quieto(),
      leve,
      ...(armazem.podeDefinirLeve() ? { alternarLeve: () => { void armazem.definirLeve(!escolhido()); }, leveLigado: escolhido } : {}),
      mudo,
      somProprio: (tocando) => { if (somDaCarta === tocando) return; somDaCarta = tocando; sincronizarAmbiencia(); },
    };
  }

  /** Trocou de carta na ênfase: o que a anterior ainda esperava na fila de imagens (a grande e a nítida) não será mais olhado e sai dela. */
  function soltarImagensDaAnterior(idNovo: string): void {
    const antes = enfase;
    if (antes === null || antes.id === idNovo) return;
    const i = modelo().obtidas.find((x) => x.id === antes.id);
    if (i === undefined) return;
    for (const w of largurasSoltaveis(pedidoDe(i).largura, GRANDE, NITIDA)) fabrica.cancelar(pedidoDe(i, w)); // sem cancelar o que a grade da mesma carta usa (GRANDE pode ser o degrau dela)
  }

  /** Abre, atualiza ou fecha a ênfase conforme `selecionada`; chamado no fim de cada desenho (a ênfase mora em `raiz`, fora do que se redesenha). */
  function sincronizarEnfase(m: Modelo): void {
    const sel = selecionada;
    if (sel === null) {
      if (enfase !== null) { const saiu = enfase.id; enfase.fechar(); enfase = null; conteudo.inert = false; conteudo.classList.remove("em-foco"); if (!grandesGuardadas.includes(saiu)) soltarGrande(saiu); } // a imagem de 640 px da que fechou só fica se ainda é uma das últimas guardadas
      return;
    }
    if (sel.tipo === "obtida") {
      const i = m.obtidas.find((x) => x.id === sel.id);
      if (i === undefined) { selecionada = null; sincronizarEnfase(m); return; }
      if (enfase !== null && enfase.id === i.id) { enfase.atualizar(dadosDaEnfase(i, m)); return; }
      soltarImagensDaAnterior(i.id);
      const saiu = enfase?.id; // a de antes: sai das guardadas se já não é uma das últimas
      enfase?.destruir();
      if (saiu !== undefined) { enfase = null; if (!grandesGuardadas.includes(saiu)) soltarGrande(saiu); }
      fabrica.pedir(pedidoDe(i, GRANDE)); // a imagem maior sai enquanto a carta voa
      const geracao = geracaoDeAbrir;
      void fabrica.obter(pedidoDe(i, GRANDE)).then((url) => { if (url === null) return; if (geracao !== geracaoDeAbrir) { fabrica.liberar(pedidoDe(i, GRANDE)); return; } if (pedidoDe(i, GRANDE).largura !== pedidoDe(i).largura) guardarGrande(i.id); }); // entra na conta das guardadas: a memória não cresce com cada carta aberta
      enfase = abrirEnfase(origemDe(i.id), dadosDaEnfase(i, m), acoesDaEnfase(i.id));
    } else {
      const f = m.faltando.find((x) => x.id === sel.id);
      if (f === undefined) { selecionada = null; sincronizarEnfase(m); return; }
      if (enfase !== null && enfase.id === f.id) return;
      soltarImagensDaAnterior(f.id);
      enfase?.destruir();
      enfase = abrirEnfaseDaFalta(origemDe(f.id), f, fecharEnfase, leve);
    }
    conteudo.inert = true; // o foco e o leitor de tela ficam na carta; a grade volta ao fechar
    conteudo.classList.toggle("fundo-leve", leve());
    conteudo.classList.add("em-foco"); // o fichário segue atrás, só desfoca e escurece (a câmera foca na carta)
    raiz.append(enfase.elemento);
  }

  function fecharEnfase(): void {
    const id = selecionada?.id;
    selecionada = null;
    desenhar();
    if (id !== undefined) focarSlot(id);
  }

  // ---------------------------------------------------------------- o fichário fechado: um objeto 3D (só CSS 3D) que se gira antes de abrir

  /** Fechado até alguém abrir: a primeira vez de cada fichário na sessão (o próprio e o de cada amigo). Abrir é um clique, Enter, Espaço, o botão ou qualquer tecla; o modo leve vai direto para aberto. */
  let fechado = false;
  let chaveDoFichario = "eu";
  let giroY = 0, giroX = 0; // onde o objeto está (assenta em múltiplos de 180° em Y)
  let vistaF: Vista = VISTA_AJUSTADA; // o zoom e o deslocamento do objeto fechado (1 = ajustado); só muda por roda, pinça ou o botão, e volta com a mola
  let fimDoZoom = 0;
  let cancelarCouro: () => void = () => {}; // tira da fila o pedido do couro aveludado desta montagem
  let gestoDoObjeto = false; // com o dedo ou o botão apertado nele
  let objetoNo: HTMLElement | null = null;
  let molaDoObjeto: Animation | null = null;
  let quadroDoObjeto = 0;
  let abrindoObjeto = false;
  let arrastouObjeto = false;
  let couroTocado = false;
  let ziperNo: Ziper | null = null; // o zíper do objeto fechado de agora (o objeto é refeito a cada desenho)
  let geracaoDaAbertura = 0; // sobe a cada abertura do objeto e a cada troca de fichário: a abertura que esperava o zíper confere antes de abrir
  let ziperVoltando = false; // o fichário acabou de fechar: o objeto nasce com o zíper aberto e ele sobe quando o objeto aparece

  // sempre a mesma lista de funções (translate, scale, rotateX, rotateY): a mola do WAAPI interpola função a função, sem cair numa matriz que escolhe o caminho errado do giro. Sem will-change: a escala de verdade refaz a textura nítida
  const cssGiro = (rx: number, ry: number, v: Vista = vistaF): string => `translate(${v.x.toFixed(1)}px, ${v.y.toFixed(1)}px) scale(${v.s.toFixed(3)}) rotateX(${rx.toFixed(2)}deg) rotateY(${ry.toFixed(2)}deg)`;
  function pintarObjeto(): void {
    quadroDoObjeto = 0;
    if (objetoNo !== null) objetoNo.style.transform = cssGiro(giroX, giroY);
  }
  function pedirQuadroDoObjeto(): void { if (quadroDoObjeto === 0) quadroDoObjeto = requestAnimationFrame(pintarObjeto); }

  /** Leva o objeto até (rx, ry) com a mola da inspeção da carta (WAAPI, ~350 ms) e deixa o valor final no estilo: parado, nada roda. */
  function assentarObjeto(rx: number, ry: number, duracao = 350, mola = true, vista: Vista = VISTA_AJUSTADA): Promise<void> {
    const no = objetoNo;
    if (no === null) return Promise.resolve();
    molaDoObjeto?.cancel();
    window.cancelAnimationFrame(quadroDoObjeto); quadroDoObjeto = 0;
    const de = cssGiro(giroX, giroY);
    giroX = rx; giroY = ry; vistaF = vista;
    no.style.transform = cssGiro(rx, ry);
    if (leve() || duracao <= 0) return Promise.resolve();
    const a = no.animate([{ transform: de }, { transform: cssGiro(rx, ry) }], { duration: duracao, easing: mola ? "cubic-bezier(.34, 1.56, .64, 1)" : "cubic-bezier(.3, .7, .3, 1)" });
    molaDoObjeto = a;
    return a.finished.then(() => { if (molaDoObjeto === a) { molaDoObjeto = null; dicas.quieto(); } }, () => { /* interrompida */ });
  }

  /** O quanto o objeto pode estar torto (o hover inclina até 7° em Y e 5° em X) para abrir na hora: a capa absorve esse giro no começo da abertura. */
  const TORTO_MAXIMO = 10;
  /** De onde a capa parte: o retângulo da frente do objeto fechado (em px da janela) e o giro que ela ainda leva. Medido antes de o objeto sair da tela. */
  interface OrigemDaCapa { readonly x: number; readonly y: number; readonly w: number; readonly h: number; readonly ry: number }
  let origemDaCapa: OrigemDaCapa | null = null;

  function abrirOFechado(): void {
    if (fechado && abrindoObjeto && ziperNo?.correndo === true) { ziperNo.pular(); return; } // o segundo clique, toque ou tecla no meio da corrida: o zíper vai ao fim e abre na hora
    if (!fechado || abrindoObjeto || fechamento !== null) return; // fechando: a tecla ou o clique não reabre no meio (nem deixa a capa pendurada)
    abrindoObjeto = true;
    esfriar?.();
    const minha = ++geracaoDaAbertura;
    dicas.fez("fechado-abrir");
    const ir = (): void => {
      if (minha !== geracaoDaAbertura) return; // outro fichário (ou o fechamento) tomou a tela no meio da corrida: esta abertura não vale mais
      abrindoObjeto = false;
      dicas.quieto();
      if (!fechado || encerrada) return;
      pintarObjeto();
      const frente = objetoNo?.querySelector<HTMLElement>(".fich-face.frente") ?? null;
      if (frente !== null && !leve()) { const r = frente.getBoundingClientRect(); if (r.width > 0 && r.height > 0) origemDaCapa = { x: r.left, y: r.top, w: r.width, h: r.height, ry: giroY - Math.round(giroY / 360) * 360 }; }
      fechado = false; fechadoAMao = false; marcarAberto(chaveDoFichario);
      entrada = "capa"; entradaT0 = 0; // a capa nasce do objeto, gira na lombada e as cartas assentam em cascata
      desenhar();
    };
    const resto = giroY - Math.round(giroY / 360) * 360;
    const deFrente = Math.abs(resto) <= TORTO_MAXIMO && Math.abs(giroX) <= TORTO_MAXIMO && Math.abs(vistaF.s - 1) <= 0.02; // de frente (ou quase): não precisa esperar a mola
    // o zíper corre até o fim (sozinho, ou na hora no modo leve) e só então a capa abre; se o objeto está torto, ele se endireita enquanto isso
    const z = ziperNo;
    const ziper = z === null ? Promise.resolve() : new Promise<void>((ok) => z.correr(ok));
    const endireitou = deFrente ? Promise.resolve() : assentarObjeto(0, Math.round(giroY / 360) * 360, 200, false); // de costas ou muito torto: primeiro vira a capa para a frente
    if (deFrente && (z === null || z.noFim() || leve())) { ir(); return; }
    void Promise.all([ziper, endireitou]).then(ir);
  }

  /**
   * O miolo visto de lado, de cima e de baixo: UM bloco de folhas inteiras entre as duas capas. Cada folha tem uma largura e um tom na PROFUNDIDADE do objeto (a mesma sequência fixa para as três faces de borda:
   * o objeto é igual toda vez, parado, sem sorteio); cada face só põe esse eixo na sua direção. Assim as linhas finas ficam na mesma profundidade na lateral, no topo e na base, e as quinas casam.
   */
  interface FolhaDoMaco { readonly x: number; readonly w: number; readonly tom: number }
  /** As folhas do maço: posição e largura em % do bloco (de 0 a 100, da capa da frente à de trás) e o tom. */
  function macoDeFolhas(): FolhaDoMaco[] {
    const N = 26;
    let semente = 7;
    const quase = (): number => { semente = (semente * 48271) % 2147483647; return semente / 2147483647; }; // 0..1, sempre a mesma sequência
    const pesos = Array.from({ length: N }, () => 0.9 + quase() * 0.2);
    const soma = pesos.reduce((a, b) => a + b, 0);
    let x = 0;
    return pesos.map((p) => {
      const w = (p / soma) * 100;
      const f: FolhaDoMaco = { x, w, tom: Math.round(18 + quase() * 7) };
      x += w;
      return f;
    });
  }
  /** O fundo do bloco para um eixo de profundidade (`dir` aponta da capa da frente para a de trás): folhas de tom próprio separadas por uma linha fina, e a sombra junto de cada capa, simétrica (vale igual nas três faces). */
  function fundoDoMaco(dir: string): string {
    const ps: string[] = [];
    for (const m of macoDeFolhas()) {
      const linha = Math.min(0.9, m.w * 0.3);
      const fimDaFolha = m.x + m.w - linha;
      ps.push(`color-mix(in srgb, var(--barra-texto) ${m.tom}%, var(--barra-fundo)) ${m.x.toFixed(2)}% ${fimDaFolha.toFixed(2)}%`, `rgba(8, 3, 16, .55) ${fimDaFolha.toFixed(2)}% ${(m.x + m.w).toFixed(2)}%`);
    }
    const sombra = `linear-gradient(${dir}, rgba(6, 2, 12, .45), rgba(6, 2, 12, .15) 7%, transparent 16%, transparent 84%, rgba(6, 2, 12, .15) 93%, rgba(6, 2, 12, .45))`;
    return `${sombra}, linear-gradient(${dir}, ${ps.join(", ")})`;
  }
  /** Uma metade da faixa de tecido do zíper (uma presa em cada capa): `face` e `meia` dizem onde ela fica e o zíper a recorta atrás do puxador. */
  const metadeDaFaixa = (face: "topo" | "lado" | "base", meia: "frente" | "tras"): HTMLElement => { const n = el("span", "fich-faixa", undefined, [el("i", "fich-faixa-grao")]); n.dataset["faixa"] = face; /* o grão do couro mora num filho: o recorte do zíper muda o estilo da metade a cada quadro, e uma declaração com var() num data URL de MBs refaz a string inteira a cada recálculo (774 ms de 900 na corrida do zíper) */ n.dataset["meia"] = meia; return n; };
  /** A lateral (oposta à lombada): as duas bordas de capa, o bloco de folhas (de cima a baixo; a profundidade corre da esquerda, frente, para a direita) e, por cima, a faixa de tecido que o esconde enquanto o zíper está fechado. */
  function folhasDoLado(): HTMLElement[] {
    const maco = el("span", "fich-maco-lado");
    maco.style.backgroundImage = fundoDoMaco("90deg");
    return [el("span", "fich-capa-lado de-tras"), el("span", "fich-capa-lado de-frente"), maco, metadeDaFaixa("lado", "frente"), metadeDaFaixa("lado", "tras")];
  }
  /** O topo e a base: as bordas das duas capas, o MESMO bloco de folhas (a profundidade corre na vertical: o topo tem a frente embaixo; a base, em cima) e a faixa de tecido por cima dele. */
  function facesDeTopoEBase(): HTMLElement[] { return [bordaDoMaco("topo", "to top"), bordaDoMaco("base", "to bottom")]; }
  /** Uma face de borda (topo ou base) ou, com `quina` de 0 a 3, uma faceta de quina (o zíper a abre pelo `data-quina` das metades da faixa). */
  function bordaDoMaco(cls: "topo" | "base", dir: string, quina = -1, geo?: Record<string, string>): HTMLElement {
    const macoNo = el("span", "fich-maco-topo");
    macoNo.style.backgroundImage = fundoDoMaco(dir);
    const meias = [metadeDaFaixa(cls, "frente"), metadeDaFaixa(cls, "tras")];
    if (quina >= 0) for (const m of meias) m.dataset["quina"] = String(quina);
    const no = el("div", `fich-face borda ${cls}${quina >= 0 ? ` quina q${quina}` : ""}`, undefined, [el("span", "fich-capa-topo de-tras"), el("span", "fich-capa-topo de-frente"), macoNo, ...meias]);
    if (geo) for (const [k, v] of Object.entries(geo)) no.style.setProperty(k, v);
    return no;
  }
  /**
   * As quinas de fora (as duas do lado oposto à lombada) são arredondadas na capa; a parede (lateral, topo e base) as acompanha com N facetas finas por quina (6 de 15 graus; 2 de 45 no modo leve), pedaços planos do mesmo tecido
   * e do mesmo maço de folhas (a "mesma peça dobrada"): 0 a N-1 em cima (iguais ao topo, da mais perto do topo à mais perto da lateral), N a 2N-1 embaixo (iguais à base, da lateral à base). Cada uma é a corda de um arco de 90/N graus
   * (vértices no raio --rr): largura 2r.sen(a/2) (com 0,6 px de sobra, para a emenda não abrir) e distância r.cos(a/2) do centro do arco. O ângulo e a posição vêm das variáveis `--qa`, `--qw`, `--qd`; o tom do bisel vai de um lado ao outro (`--qt`).
   */
  function facetasDasQuinas(): HTMLElement[] {
    const n = leve() ? 2 : 6, passo = 90 / n, rad = (g: number): number => (g * Math.PI) / 180;
    const fs: HTMLElement[] = [];
    for (let k = 0; k < n; k++) {
      const meio = (k + 0.5) * passo, g = {
        "--qw": (2 * Math.sin(rad(passo / 2))).toFixed(5), "--qd": Math.cos(rad(passo / 2)).toFixed(5),
        "--qa": `${meio.toFixed(3)}deg`, "--qt": (1 - (k + 0.5) / n).toFixed(4), // em cima: quanto do tom do topo ainda vale (1 junto do topo, 0 junto da lateral)
      };
      fs.push(bordaDoMaco("topo", "to top", k, g));
    }
    for (let k = 0; k < n; k++) {
      const meio = (k + 0.5) * passo - 90, g = {
        "--qw": (2 * Math.sin(rad(passo / 2))).toFixed(5), "--qd": Math.cos(rad(passo / 2)).toFixed(5),
        "--qa": `${meio.toFixed(3)}deg`, "--qt": ((k + 0.5) / n).toFixed(4), // embaixo: 0 junto da lateral, 1 junto da base
      };
      fs.push(bordaDoMaco("base", "to bottom", n + k, g));
    }
    return fs;
  }

  let botoesDoFechado: { readonly abrir: HTMLElement; readonly zoom: HTMLElement } | null = null;
  function objetoFechado(): HTMLElement {
    const nome = tituloDaTela();
    const face = (cls: string, filhos: Node[] = []): HTMLElement => el("div", `fich-face ${cls}`, undefined, [el("i", "fich-grao"), ...filhos]); // o grão do couro num filho (não no fundo da face): ver .fich-grao
    const v = vestido();
    const faceDaFrente = com(face("frente", [frente(true)]), { title: nome }); // direção D1: medalhão com a patinha e cantoneiras, sem texto (o nome fica no title e no aria-label do botão Abrir); outro material = outra classe no lugar de `couro`
    const verso = face("verso", [arteDoVerso()]);
    const lombada = face("lado lombada couro", [com(el("span", "fich-etiqueta", undefined, [patinha()]), { title: nome })]); // couro (direção A): a etiqueta costurada com a patinha em baixo-relevo, sem texto; outro material da lombada = outra classe no lugar de `couro`. O nome fica no aria-label do botão Abrir
    const folhas = face("lado miolo", folhasDoLado());
    const [topo, base] = facesDeTopoEBase();
    ziperNo?.desmontar();
    const ziper = criarZiper({ leve, aoAbrir: abrirOFechado, aoPegar: aquecerSom, tocar, aberto: ziperVoltando, pingente: v?.pingente, aoAssentar: () => { if (redesenharDepois) { redesenharDepois = false; desenhar(); } } });
    ziperNo = ziper;
    const objeto = com(el("div", "fich-objeto", undefined, [verso, lombada, folhas, topo!, base!, ...facetasDasQuinas(), faceDaFrente, ziper.elemento]), { "aria-hidden": "true" });
    vestirNo(objeto, v);
    ziper.usarFaixas(objeto.querySelectorAll<HTMLElement>(".fich-faixa"));
    objeto.style.transform = cssGiro(giroX, giroY);
    objetoNo = objeto;
    const botao = com(el("button", "bt bt-primario fich-abrir", undefined, [icone("livroAberto"), el("span", "bt-rotulo", "Abrir")]), { type: "button", "data-foco": "abrir-fichario", "aria-label": `Abrir ${nome}`, title: "Abrir (Enter)" });
    botao.addEventListener("keydown", (e) => { if (e.repeat) e.preventDefault(); }); // Enter segurado repete o clique do botão: isso pularia a corrida do zíper
    botao.addEventListener("click", (e) => { e.stopPropagation(); abrirOFechado(); });
    const zoomBtn = com(el("button", "bt bt-secundario fich-zoom", undefined, [icone("lupa"), el("span", "bt-rotulo", "Ver de perto")]), { type: "button", "data-foco": "fich-zoom", "aria-pressed": "false", "aria-label": "Ver o fichário de perto", title: "Ver de perto (Z)" });
    botoesDoFechado = { abrir: botao, zoom: zoomBtn };
    const palco = el("div", "fich-fechado", undefined, [objeto]);
    palco.dataset["fechado"] = "1";

    // zoom do objeto fechado (roda, pinça e o botão): a escala é de verdade (sem will-change), então a textura se refaz nítida; o teto vem da tela. Ampliado, arrastar move a vista e o objeto fica onde foi deixado; solto perto de 1, volta com a mola
    const MAXZ = zoomMaximoDoFichario(window.devicePixelRatio || 1);
    const toques = new Map<number, { x: number; y: number }>();
    const centroDoPalco = (): { cx: number; cy: number } => { const r = palco.getBoundingClientRect(); return { cx: r.left + r.width / 2, cy: r.top + r.height / 2 }; };
    const baseDoObjeto = (): { w: number; h: number } => ({ w: objeto.offsetWidth, h: objeto.offsetHeight });
    const pintarZoom = (): void => { const z = vistaF.s > 1.02; zoomBtn.setAttribute("aria-pressed", String(z)); zoomBtn.replaceChildren(icone(z ? "lupaMenos" : "lupa"), el("span", "bt-rotulo", z ? "Voltar" : "Ver de perto")); zoomBtn.setAttribute("aria-label", z ? "Voltar ao tamanho normal" : "Ver o fichário de perto"); zoomBtn.title = z ? "Voltar ao tamanho normal (Z)" : "Ver de perto (Z)"; };
    const aplicarVista = (v: Vista): void => { vistaF = prender(v, baseDoObjeto(), MAXZ); pintarZoom(); pedirQuadroDoObjeto(); };
    cancelarCouro(); cancelarCouro = agendarCouro(); // o couro aveludado sai uma vez, no ocioso depois de montar (nunca no meio do gesto)
    const soltarZoom = (): void => {
      window.clearTimeout(fimDoZoom);
      fimDoZoom = window.setTimeout(() => { if (vistaF.s < ZOOM_VOLTA) void assentarObjeto(0, faceDoFichario(giroY)).then(() => { pintarZoom(); }); }, 200);
    };
    zoomBtn.addEventListener("pointerdown", (e) => e.stopPropagation());
    zoomBtn.addEventListener("click", (e) => {
      e.stopPropagation();
      if (abrindoObjeto) return;
      dicas.fez("fechado-zoom");
      if (vistaF.s > 1.15) void assentarObjeto(0, faceDoFichario(giroY)).then(() => { pintarZoom(); });
      else void assentarObjeto(giroX, giroY, 350, true, { s: Math.min(2.2, MAXZ), x: 0, y: 0 }).then(() => { pintarZoom(); });
      pintarZoom();
    });
    palco.addEventListener("wheel", (e) => {
      if (abrindoObjeto || fechamento !== null) return;
      e.preventDefault();
      const dy = e.deltaMode === 1 ? e.deltaY * 16 : e.deltaY;
      const { cx, cy } = centroDoPalco();
      molaDoObjeto?.cancel(); molaDoObjeto = null;
      dicas.fez("fechado-zoom");
      aplicarVista(ancorar(vistaF, zoomDaRoda(vistaF.s, dy, MAXZ), e.clientX - cx, e.clientY - cy, baseDoObjeto(), MAXZ));
      soltarZoom();
    }, { passive: false });

    let inicio: { x: number; y: number; ry: number; rx: number; id: number; gira: boolean } | null = null;
    /** Ampliado, pegar na BORDINHA do objeto (ou com Shift) gira e inclina, como a carta em ênfase; pegar no meio move a vista. */
    const naBordaDoObjeto = (e: PointerEvent): boolean => {
      if (e.shiftKey) return true;
      const r = objeto.getBoundingClientRect();
      const m = Math.min(r.width, r.height) * 0.14;
      return e.clientX - r.left < m || r.right - e.clientX < m || e.clientY - r.top < m || r.bottom - e.clientY < m;
    };
    const tamanho = (): { w: number; h: number } => { const r = objeto.getBoundingClientRect(); return { w: Math.max(1, objetoNo === objeto ? objeto.offsetWidth : r.width), h: Math.max(1, objeto.offsetHeight) }; };
    // o áudio acorda no pointerdown (o gesto de verdade), não no hover: passar o mouse não pode ligar o áudio do PC
    objeto.addEventListener("pointerdown", (e) => {
      aquecerSom();
      if (e.button !== 0 || abrindoObjeto || ziperNo?.pegado === true) return; // com o puxador na mão, outro dedo no objeto não gira nem pinça; antes do set: um clique direito cujo pointerup cai fora deixaria a entrada no Map e todo arrasto virava pinça
      toques.set(e.pointerId, { x: e.clientX, y: e.clientY });
      if (toques.size >= 2) { inicio = null; arrastouObjeto = true; gestoDoObjeto = true; molaDoObjeto?.cancel(); molaDoObjeto = null; return; } // dois dedos: pinça
      molaDoObjeto?.finish();
      gestoDoObjeto = true; arrastouObjeto = false; couroTocado = false; objeto.style.cursor = "";
      inicio = { x: e.clientX, y: e.clientY, ry: giroY, rx: giroX, id: e.pointerId, gira: vistaF.s <= 1.02 || naBordaDoObjeto(e) };
      try { objeto.setPointerCapture(e.pointerId); } catch { /* sem captura: o gesto acaba no pointerup da janela */ }
      palco.classList.add("girando");
    });
    palco.addEventListener("pointermove", (e) => {
      const antes = toques.get(e.pointerId);
      if (antes !== undefined) {
        const agora = { x: e.clientX, y: e.clientY };
        if (toques.size === 2) { dicas.fez("fechado-zoom"); // a pinça: o zoom segue a distância dos dedos, ancorado entre eles, e a vista acompanha o ponto médio
          const [a0, b0] = [...toques.values()];
          const p0 = pinca(a0!, b0!);
          toques.set(e.pointerId, agora);
          const [a1, b1] = [...toques.values()];
          const p1 = pinca(a1!, b1!);
          if (p0.d > 0) {
            const { cx, cy } = centroDoPalco();
            const nv = ancorar(vistaF, vistaF.s * p1.d / p0.d, p0.mx - cx, p0.my - cy, baseDoObjeto(), MAXZ);
            aplicarVista({ s: nv.s, x: nv.x + (p1.mx - p0.mx), y: nv.y + (p1.my - p0.my) });
          }
          return;
        }
        toques.set(e.pointerId, agora);
        if (inicio !== null && e.pointerId === inicio.id && vistaF.s > 1.02 && !inicio.gira) { // ampliado: arrastar no meio move a vista (na borda ou com Shift, gira e inclina)
          if (!arrastouObjeto && Math.hypot(agora.x - inicio.x, agora.y - inicio.y) > 6) arrastouObjeto = true;
          if (arrastouObjeto) aplicarVista({ s: vistaF.s, x: vistaF.x + (agora.x - antes.x), y: vistaF.y + (agora.y - antes.y) });
          return;
        }
      }
      const t = tamanho();
      if (inicio !== null && e.pointerId === inicio.id) {
        const dx = e.clientX - inicio.x, dy = e.clientY - inicio.y;
        if (!arrastouObjeto && viraArrasto(dx, dy)) { arrastouObjeto = true; dicas.fez("fechado-girar"); if (!couroTocado) { couroTocado = true; tocar("couro"); } }
        if (arrastouObjeto) { giroY = inicio.ry + giroDoFichario(dx, t.w); giroX = inicio.rx + inclinacaoDoFichario(dy, t.h); pedirQuadroDoObjeto(); }
        return;
      }
      if (e.pointerType === "mouse" && vistaF.s > 1.02 && inicio === null) { objeto.style.cursor = naBordaDoObjeto(e) ? "grab" : "move"; return; } // ampliado: a bordinha avisa que gira
      if (objeto.style.cursor !== "") objeto.style.cursor = "";
      if (e.pointerType !== "mouse" || abrindoObjeto || molaDoObjeto !== null || vistaF.s > 1.02 || ziperNo?.pegado === true) return; // com o puxador na mão o objeto não inclina
      // hover: inclina de leve para o lado do cursor (ângulos pequenos; o objeto volta ao sair)
      const r = objeto.getBoundingClientRect();
      const nx = Math.max(-1, Math.min(1, (e.clientX - (r.left + r.width / 2)) / (r.width / 2 || 1)));
      const ny = Math.max(-1, Math.min(1, (e.clientY - (r.top + r.height / 2)) / (r.height / 2 || 1)));
      giroY = faceDoFichario(giroY) + nx * 7; giroX = 0 - ny * 5;
      pedirQuadroDoObjeto();
    });
    const soltar = (e: PointerEvent): void => {
      const eraPinca = toques.size >= 2;
      toques.delete(e.pointerId);
      if (eraPinca) { palco.classList.remove("girando"); /* a pinça zerou o gesto de um dedo (inicio nulo): sem isto a classe ficava presa */ window.setTimeout(() => { arrastouObjeto = false; gestoDoObjeto = false; }, 60); soltarZoom(); }
      if (inicio === null || e.pointerId !== inicio.id) return;
      inicio = null; gestoDoObjeto = false;
      palco.classList.remove("girando");
      if (!arrastouObjeto) { if (e.type === "pointerup") { arrastouObjeto = false; /* o click abre */ } return; }
      window.setTimeout(() => { arrastouObjeto = false; }, 60); // o clique que fecha o arrasto não abre; se ele não vier, a flag não pode engolir o próximo
      if (vistaF.s > 1.02) { soltarZoom(); return; } // ampliado: o objeto fica onde a mão o deixou
      void assentarObjeto(0, faceDoFichario(giroY)).then(() => { if (redesenharDepois) { redesenharDepois = false; desenhar(); } });
      if (!couroTocado) tocar("couro");
    };
    objeto.addEventListener("dragstart", (e) => e.preventDefault()); // o arrasto nativo (de seleção, imagem ou link) tomaria o ponteiro e travaria o giro
    objeto.addEventListener("pointerup", soltar);
    objeto.addEventListener("pointercancel", soltar);
    objeto.addEventListener("lostpointercapture", soltar);
    palco.addEventListener("pointerleave", () => { if (inicio === null && !abrindoObjeto && vistaF.s <= 1.02 && (giroX !== 0 || giroY % 180 !== 0)) void assentarObjeto(0, faceDoFichario(giroY), 260, false); });
    // clique no objeto, ao lado dele ou na tela: abre (o clique que fecha um arrasto não abre)
    palco.addEventListener("click", () => { if (arrastouObjeto) { arrastouObjeto = false; return; } abrirOFechado(); });
    return palco;
  }
  /** A cena dos atalhos: a insígnia ampliada, o fichário fechado ou o aberto; nulo sem o fichário na tela. */
  const cenaDoAtalho = (): CenaDoAtalho | null => (raiz.getClientRects().length === 0 ? null : selecionada !== null ? "insignia" : fechado ? "fechado" : conteudo.querySelector(".fich-livro") !== null ? "aberto" : null);
  function atalhoDaTecla(e: KeyboardEvent): ReturnType<typeof atalhoDe> {
    const cena = cenaDoAtalho();
    if (cena === null || fechamento !== null) return null;
    const campo = e.target instanceof Element && e.target.closest("input, select, textarea, [contenteditable]") !== null;
    return atalhoDe(cena, e, { campo, coberta: atelie !== null || embrulhos !== null || overlay !== null || guiaAberto() || cobertoPeloApp(document) });
  }
  const atalhos = (e: KeyboardEvent): void => {
    const a = atalhoDaTecla(e);
    if (a === null) return;
    if (selecionada !== null) { if (enfase?.atalho(a) === true) e.preventDefault(); return; }
    const alvoDoBotao = conteudo.querySelector<HTMLElement>(a === "som" ? '[data-foco="fich-som"]' : a === "leve" ? '[data-foco="fich-leve"]' : '[data-foco="fich-zoom"]');
    if (alvoDoBotao === null) return;
    e.preventDefault(); aquecerSom(); alvoDoBotao.click();
  };
  window.addEventListener("keydown", atalhos, true); // antes do "qualquer tecla abre": a letra do atalho não abre o fichário
  /** Qualquer tecla (menos Tab, modificadores e Esc, que sai da tela) abre o fichário fechado. */
  const teclaAbreOFechado = (e: KeyboardEvent): void => {
    if (atelie !== null || embrulhos !== null || cobertoPeloApp(document)) return; // o teclado é da camada de cima
    if (!fechado || e.repeat || raiz.getClientRects().length === 0 || e.defaultPrevented || e.altKey || e.ctrlKey || e.metaKey) return; // a tecla segurada não repete e não pula a corrida do zíper
    if (e.target instanceof Element && e.target.closest("button, a, [role='button'], input, select, textarea, [contenteditable]") !== null) return; // o Voltar, o som e o Abrir fazem o que são (Enter e Espaço no Abrir clicam nele)
    if (["Tab", "Shift", "Control", "Alt", "Meta", "Escape", "CapsLock"].includes(e.key)) return;
    e.preventDefault(); aquecerSom(); abrirOFechado(); // o teclado também é um gesto: o som da abertura sai na hora
  };
  window.addEventListener("keydown", teclaAbreOFechado, true); // na janela: o foco costuma estar fora do fichário (no corpo ou na barra)

  // ---------------------------------------------------------------- abrir o fichário e virar a página (só transform e opacity, WAAPI; parado, nada roda)

  /** A abertura: a capa fechada, o giro dela na lombada e as cartas assentando em cascata (≤ ~650 ms); reabrir na mesma sessão é só as cartas. Clique ou tecla pulam; o modo leve é um fade curto. */
  let entrada: "capa" | "cartas" | null = null;
  let entradaT0 = 0; // quando a abertura começou (a primeira vez que o fichário aparece); um redesenho no meio refaz as animações já nesse ponto, sem reiniciar
  let entradaAnims: Animation[] = [];
  let entradaTimer = 0;
  const DURACAO_DA_CAPA = 680, DURACAO_DAS_CARTAS = 340;
  const PERSPECTIVA = "perspective(3200px)"; // longe o bastante para a capa larga não "estourar" a tela ao vir para perto da câmera

  /** Tira o objeto 3D da abertura ou do fechamento (a capa que gira, as paredes, as argolas): ele foi montado com o livro em perspectiva parada, e sem ele o livro parado cai exatamente no mesmo quadro. */
  function desmontar3dDaTransicao(livro: HTMLElement | null): void {
    if (objeto3d === null || giroAberto !== null) return; // o giro pela borda tem o 3D dele
    objeto3d.desmontar(); objeto3d = null;
    if (livro !== null) { livro.classList.remove("inclinado"); livro.style.transform = ""; }
  }
  /** Põe o livro em perspectiva parada com o 3D montado (a capa que gira vem junto). Só fora do modo leve. */
  function montar3dDaTransicao(livro: HTMLElement): Livro3d {
    objeto3d?.desmontar();
    livro.classList.add("inclinado");
    livro.style.transform = cssAberto(0, 0);
    const g = montarLivro3d(livro, { leve: false, nome: tituloDaTela(), capa: true, frente: () => frente() });
    objeto3d = g;
    return g;
  }

  function terminarEntrada(pulando: boolean): void {
    window.clearTimeout(entradaTimer);
    window.removeEventListener("keydown", pularEntrada, true);
    if (pulando) { abertura?.cancelar(); abertura = null; }
    if (pulando) for (const a of entradaAnims) { try { a.finish(); } catch { /* já acabou */ } }
    entradaAnims = [];
    conteudo.querySelector(".fich-capa")?.remove();
    desmontar3dDaTransicao(conteudo.querySelector<HTMLElement>(".fich-livro"));
    const espiar = entrada !== null;
    origemDaCapa = null;
    entrada = null;
    if (espiar && !pulando) espiarAsEstelares();
    dicas.quieto();
    if (sessao !== null) window.requestAnimationFrame(conduzirRevelacao); // a abertura acabou: a carta nova pode entrar
  }

  /** Estelar: na primeira abertura do fichário na sessão, a carta espia para fora do bolso e volta (até 3, 600 ms). */
  function espiarAsEstelares(): void {
    if (leve() || espiaram.has(chaveDoFichario)) return;
    const cartas = [...conteudo.querySelectorAll<HTMLElement>(".fich-bolso:has(> .bpre-3) > .fich-carta")].slice(0, 3);
    if (cartas.length === 0) return;
    espiaram.add(chaveDoFichario);
    cartas.forEach((c, k) => {
      const li = c.parentElement as HTMLElement;
      li.style.zIndex = "8";
      const a = c.animate([{ transform: "none" }, { transform: "translateY(-17%) rotate(-3deg)", offset: 0.45, easing: "ease-in-out" }, { transform: "translateY(-15%) rotate(2deg)", offset: 0.62 }, { transform: "none" }], { duration: 600, delay: k * 90, easing: "cubic-bezier(.3,.9,.4,1)" });
      void a.finished.catch(() => undefined).then(() => { li.style.zIndex = ""; });
    });
  }

  /** A capa sobre a folha da direita (a única, no estreito), com a dobradiça na lombada do meio no largo; devolve onde ela ficou (`f`, em px da janela) e se o livro é largo. Nulo se não há onde medir. */
  function colocarCapa(livro: HTMLElement, capa: HTMLElement): { f: DOMRect; ox: number; largo: boolean } | null {
    const palco = livro.parentElement;
    const folhasNo = [...livro.querySelectorAll<HTMLElement>(".fich-folha")];
    const alvo = folhasNo[folhasNo.length - 1];
    if (palco === null || alvo === undefined) return null;
    palco.classList.add("com-capa"); // o palco vira a referência de posição da capa (o livro faz fade e levaria a capa junto)
    const p = palco.getBoundingClientRect(), f = alvo.getBoundingClientRect();
    if (f.width <= 0 || f.height <= 0) return null;
    const largo = folhasNo.length === 2;
    const lombada = livro.querySelector<HTMLElement>(".fich-lombada")?.getBoundingClientRect();
    const ox = largo && lombada !== undefined ? lombada.left + lombada.width / 2 - f.left : 0; // onde a capa gira: a lombada do meio (a borda esquerda, se há uma folha só)
    capa.style.cssText = `left:${f.left - p.left}px;top:${f.top - p.top}px;width:${f.width}px;height:${f.height}px;right:auto;bottom:auto;transform-origin:${ox}px 50%`;
    palco.append(capa);
    return { f, ox, largo };
  }

  /** Mais o transform de partida que a põe exatamente onde estava a frente do objeto fechado: o mesmo retângulo no primeiro quadro (a proporção do objeto, 0,72, é quase a da folha, 0,75: o ajuste de escala mal se nota). */
  function capaNascendoDoObjeto(livro: HTMLElement, capa: HTMLElement, o: OrigemDaCapa): { de: string; largo: boolean } | null {
    const pos = colocarCapa(livro, capa);
    if (pos === null) return null;
    const { f, ox, largo } = pos;
    const sx = o.w / f.width, sy = o.h / f.height;
    const tx = o.x + o.w / 2 - f.left - ox - sx * (f.width / 2 - ox), ty = o.y + o.h / 2 - f.top - f.height / 2;
    return { de: `${PERSPECTIVA} translate(${tx.toFixed(2)}px, ${ty.toFixed(2)}px) scale(${sx.toFixed(4)}, ${sy.toFixed(4)}) rotateY(${o.ry.toFixed(2)}deg)`, largo };
  }

  function animarEntrada(livro: HTMLElement): void {
    if (entrada === null) return;
    const comCapa = entrada === "capa";
    const primeiroQuadro = entradaT0 === 0;
    if (primeiroQuadro) { entradaT0 = performance.now(); marcarAberto(chaveDoFichario); window.addEventListener("keydown", pularEntrada, true); } // uma tecla pula mesmo com o foco fora do fichário (o foco costuma estar na barra)
    const total = comCapa ? DURACAO_DA_CAPA : DURACAO_DAS_CARTAS;
    const passou = performance.now() - entradaT0;
    if (passou >= total) { terminarEntrada(false); return; }
    if (leve()) { livro.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 140, easing: "ease-out" }); terminarEntrada(false); return; }
    const anims: Animation[] = [];
    if (comCapa) {
      const capa = com(el("div", "fich-capa", undefined, [el("i", "fich-grao"), frente()]), { "aria-hidden": "true" }); // a mesma arte da frente do objeto (medalhão e cantoneiras, ou a capa vestida); a capa tapa o livro até começar a abrir
      vestirNo(capa, vestido());
      const nascer = origemDaCapa !== null ? capaNascendoDoObjeto(livro, capa, origemDaCapa) : null;
      if (nascer === null) livro.append(capa); // sem o objeto para partir (não deveria ocorrer): a capa cobre o livro todo, como sempre
      const de = nascer?.de ?? `${PERSPECTIVA} translate(0px, 0px) scale(1, 1) rotateY(0deg)`;
      const parada = `${PERSPECTIVA} translate(0px, 0px) scale(1, 1)`;
      // com o objeto 3D (o normal): a capa plana só voa do objeto até a folha; ao chegar, a capa de couro com espessura (a mesma, no mesmo retângulo) toma o lugar no mesmo quadro e gira presa na lombada até
      // ficar embaixo da folha da esquerda, onde é a capa esquerda do aberto (no estreito, dobrada para trás). Sem ele (sem de onde partir), a capa plana gira como sempre.
      // O 3D é montado no quadro seguinte (montar custa um quadro em máquina sem GPU, e o voo da capa plana não pode esperar por isso): de frente, com ou sem ele, o livro é o mesmo quadro.
      const com3d: boolean = nascer !== null;
      const VOO = 144, GIRO = 336;
      const esquerdaNo = livro.querySelector<HTMLElement>(".fich-folha");
      if (nascer !== null && nascer.largo && esquerdaNo !== null) esquerdaNo.style.opacity = "0"; // até o 3D assumir a entrada dela
      const girar3d = (): void => {
        if (entrada === null || !livro.isConnected) { if (esquerdaNo !== null) esquerdaNo.style.opacity = ""; return; }
        const giro3 = montar3dDaTransicao(livro).capa;
        if (esquerdaNo !== null) esquerdaNo.style.opacity = "";
        if (giro3 === null) return;
        const novas: Animation[] = [
          giro3.no.animate([{ visibility: "hidden" }, { visibility: "visible" }], { duration: VOO, easing: "steps(1, end)", fill: "forwards" }),
          giro3.no.animate([{ transform: giro3.pose(0) }, { transform: giro3.pose(1) }], { duration: GIRO, delay: VOO, easing: "cubic-bezier(.5, 0, .3, 1)", fill: "both" }),
        ];
        for (const n of giro3.esquerda) novas.push(n.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 110, delay: VOO + GIRO * 0.72, easing: "ease-out", fill: "backwards" })); // a folha da esquerda e o bloco dela só aparecem depois que a capa passou
        const t = performance.now() - entradaT0;
        for (const a of novas) a.currentTime = t;
        entradaAnims.push(...novas);
      };
      if (com3d) {
        window.requestAnimationFrame(girar3d);
      }
      if (com3d) {
        capa.classList.add("l3-fina");
        anims.push(capa.animate([
          { transform: de, opacity: 1, offset: 0, easing: "cubic-bezier(.22, .8, .3, 1)" },
          { transform: `${parada} rotateY(0deg)`, opacity: 1, offset: 0.97 },
          { transform: `${parada} rotateY(0deg)`, opacity: 0, offset: 1 },
        ], { duration: VOO, fill: "forwards" }));
      } else anims.push(capa.animate([
        { transform: de, opacity: 1, offset: 0, easing: "cubic-bezier(.22, .8, .3, 1)" },
        { transform: `${parada} rotateY(0deg)`, opacity: 1, offset: nascer === null ? 0.28 : 0.3, easing: "cubic-bezier(.5, 0, .3, 1)" },
        { transform: `${parada} rotateY(-70deg)`, opacity: 1, offset: 0.8 },
        { transform: `${parada} rotateY(-100deg)`, opacity: 0, offset: 1 },
      ], { duration: nascer === null ? 360 : 480, fill: "forwards" }));
      if (nascer !== null) {
        // o livro surge junto com a capa (a moldura e as folhas vazias); no largo a folha da esquerda aparece um pouco depois, por baixo da capa. Com o 3D o fade acaba antes de a capa girar (a opacidade achata o 3D)
        anims.push(livro.animate([{ opacity: 0 }, { opacity: 1 }], { duration: com3d ? VOO - 4 : 220, easing: "ease-out", fill: "backwards" }));
        const esquerda = livro.querySelector<HTMLElement>(".fich-folha");
        if (!com3d && nascer.largo && esquerda !== null) anims.push(esquerda.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 220, delay: 110, easing: "ease-out", fill: "backwards" }));
      }
    }
    const bolsos = [...livro.querySelectorAll<HTMLElement>(".fich-bolso")];
    const base = comCapa ? 300 : 0, dur = comCapa ? 200 : 180;
    const passo = bolsos.length > 1 ? Math.min(comCapa ? 26 : 14, (total - base - dur) / (bolsos.length - 1)) : 0;
    bolsos.forEach((b, k) => anims.push(b.animate([{ opacity: 0, transform: "translateY(12px) scale(.95)" }, { opacity: 1, transform: "none" }], { duration: dur, delay: base + k * passo, easing: "cubic-bezier(.2, .8, .25, 1)", fill: "backwards" })));
    for (const a of anims) a.currentTime = passou;
    entradaAnims = anims;
    window.clearTimeout(entradaTimer);
    entradaTimer = window.setTimeout(() => terminarEntrada(false), total - passou + 30);
    const v = comCapa && primeiroQuadro ? vestido() : null;
    if (v !== null) { abertura?.cancelar(); abertura = efeitoDeAbertura(raiz, livro.getBoundingClientRect(), v.tema.id); }
    if (primeiroQuadro && comCapa) tocar("abrir"); // depois de as animações partirem: o primeiro som monta o áudio (custa), e a capa não pode esperar por isso
  }

  /** Qualquer toque ou tecla pula a abertura (o gesto continua valendo: o clique na capa só a pula, não abre a carta que está embaixo). */
  function pularEntrada(e?: Event): void {
    if (entrada === null || fechado) return; // fechado, o clique é o que abre
    if (e instanceof KeyboardEvent && (e.defaultPrevented || atalhoDaTecla(e) !== null)) return; // o atalho vale sem cortar a abertura
    if (e instanceof PointerEvent && e.target instanceof Element && e.target.closest(".fich-capa") !== null) { suprimirClique = true; window.setTimeout(() => { suprimirClique = false; }, 400); }
    terminarEntrada(true);
  }
  raiz.addEventListener("pointerdown", pularEntrada, { capture: true });

  // ---------------------------------------------------------------- fechar de novo: o inverso da abertura (≤ ~540 ms; só transform e opacity, WAAPI)

  /** O fechamento em curso: as animações, o que está por cima do livro (a capa e a cópia do livro que some) e a fase (1: as cartas saem e a capa gira de volta; 2: a capa voa para o objeto fechado). */
  interface Fechamento { fase: 1 | 2; anims: Animation[]; timer: number; capa: HTMLElement | null; fantasma: HTMLElement | null; livro: HTMLElement | null }
  let fechamento: Fechamento | null = null;
  let fechadoAMao = false; // a pessoa fechou: o objeto fica (o modo leve não o pula como pula o de quando a tela abre)
  let liberarDesenho = false;
  const DURACAO_DO_GIRO_DE_VOLTA = 300, ATRASO_DA_CAPA = 90, DURACAO_DO_VOO_DA_CAPA = 240;

  function limparFechamento(manterCapa = false): void {
    const f = fechamento;
    if (f === null) return;
    fechamento = null;
    dicas.quieto();
    window.clearTimeout(f.timer);
    if (!manterCapa) for (const a of f.anims) { try { a.cancel(); } catch { /* já acabou */ } }
    if (!manterCapa) f.capa?.remove();
    f.fantasma?.remove();
    desmontar3dDaTransicao(f.livro);
    conteudo.querySelector(".fich-palco.com-capa")?.classList.remove("com-capa");
  }

  /**
   * O fichário volta a ser o objeto fechado (onde se gira e se reabre com a abertura completa). Pulado no meio, ou no modo leve, é um corte com um fade curto do objeto;
   * no fim do voo a capa que chegou se dissolve sobre o objeto (a mesma gravação nos dois), sem piscar.
   */
  function concluirFechamento(): void {
    const f = fechamento;
    const noFimDoVoo = f !== null && f.fase === 2 && f.capa !== null && objetoNo !== null && objetoNo.isConnected;
    const capa = noFimDoVoo ? f.capa : null;
    limparFechamento(noFimDoVoo);
    conteudo.inert = false;
    fechado = true; fechadoAMao = true; giroX = 0; giroY = 0; vistaF = VISTA_AJUSTADA; abrindoObjeto = false; geracaoDaAbertura++; sincronizarAmbiencia();
    desmarcarAberto(chaveDoFichario); // fechou à mão: ao sair e voltar nesta sessão o fichário aparece fechado (abrir de novo volta a gravar)
    if (!noFimDoVoo) { liberarDesenho = true; try { desenhar(); } finally { liberarDesenho = false; } }
    redesenharDepois = false;
    const objeto = objetoNo;
    if (objeto !== null) {
      objeto.style.visibility = "";
      if (capa !== null) {
        capa.remove(); // a capa já se desenha como a face do objeto (vestirComoObjeto): a troca é no mesmo quadro, sem fade
      } else if (!reduzido()) objeto.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 140, easing: "ease-out" });
    }
    if (ziperVoltando) { ziperVoltando = false; ziperNo?.subir(); }
    if (atelie === null) conteudo.querySelector<HTMLElement>('[data-foco="abrir-fichario"]')?.focus(); // Enter abre de novo (com o Ateliê aberto, o foco fica nele)
  }

  function pularFechamento(): void { if (fechamento !== null) concluirFechamento(); }

  function fecharOFichario(): void {
    if (fechado || fechamento !== null || encerrada || selecionada !== null || arrasto?.ativo === true) return;
    const livro = conteudo.querySelector<HTMLElement>(".fich-livro");
    if (livro === null) return;
    molaDoAberto?.cancel(); molaDoAberto = null; fimDaMola = null; // o fim da mola desmontaria o 3D do fechamento; o fechamento desmonta o do giro ao montar o dele
    terminarEntrada(true); terminarViragem();
    fechadoAMao = true;
    if (leve()) { concluirFechamento(); tocar("fechar"); return; }
    ziperVoltando = true; // o objeto que vai aparecer nasce com o zíper aberto e ele sobe de volta
    const capa = com(el("div", "fich-capa", undefined, [el("i", "fich-grao"), frente()]), { "aria-hidden": "true" });
    vestirNo(capa, vestido());
    const pos = colocarCapa(livro, capa);
    if (pos === null) { concluirFechamento(); tocar("fechar"); return; }
    const anims: Animation[] = [];
    const bolsos = [...livro.querySelectorAll<HTMLElement>(".fich-bolso")];
    bolsos.forEach((b, k) => anims.push(b.animate([{ opacity: 1, transform: "none" }, { opacity: 0, transform: "translateY(10px) scale(.95)" }], { duration: 150, delay: (bolsos.length - 1 - k) * 8, easing: "cubic-bezier(.4, 0, .8, .6)", fill: "forwards" })));
    const parada = `${PERSPECTIVA} translate(0px, 0px) scale(1, 1)`;
    // com o objeto 3D: a capa de couro com espessura, que estava assentada embaixo da folha da esquerda, gira de volta presa na lombada até cobrir a folha da direita; a capa plana (igual a ela) espera invisível
    // e só aparece quando o voo começa (`voarACapa` a leva ao objeto fechado). A folha da esquerda e o bloco dela saem antes, para a capa não atravessá-los.
    const g3 = montar3dDaTransicao(livro);
    const giro3 = g3.capa;
    if (giro3 !== null) {
      capa.classList.add("l3-fina");
      anims.push(capa.animate([{ opacity: 0 }, { opacity: 0 }], { duration: ATRASO_DA_CAPA + DURACAO_DO_GIRO_DE_VOLTA, fill: "forwards" }));
      anims.push(giro3.no.animate([{ transform: giro3.pose(1) }, { transform: giro3.pose(0) }], { duration: DURACAO_DO_GIRO_DE_VOLTA, delay: ATRASO_DA_CAPA, easing: "cubic-bezier(.3, .7, .3, 1)", fill: "both" }));
      for (const n of giro3.esquerda) anims.push(n.animate([{ opacity: 1 }, { opacity: 0 }], { duration: 90, easing: "ease-in", fill: "forwards" }));
    } else {
      desmontar3dDaTransicao(livro);
      anims.push(capa.animate([
        { transform: `${parada} rotateY(-100deg)`, opacity: 0, offset: 0, easing: "cubic-bezier(.3, .7, .3, 1)" },
        { transform: `${parada} rotateY(-70deg)`, opacity: 1, offset: 0.25, easing: "cubic-bezier(.3, 0, .3, 1)" },
        { transform: `${parada} rotateY(0deg)`, opacity: 1, offset: 1 },
      ], { duration: DURACAO_DO_GIRO_DE_VOLTA, delay: ATRASO_DA_CAPA, fill: "both" }));
    }
    fechamento = { fase: 1, anims, timer: window.setTimeout(voarACapa, ATRASO_DA_CAPA + DURACAO_DO_GIRO_DE_VOLTA + 10), capa, fantasma: null, livro };
    conteudo.inert = true; // fechando, nada do conteúdo responde (Enter num bolso não abre a ênfase sem origem); um toque ainda pula o fechamento
    // o som só depois do primeiro quadro: o primeiro som monta o áudio (~25 ms com o contexto frio, na mesma tarefa do clique) e o primeiro quadro não pode esperar por isso
    window.requestAnimationFrame(() => window.setTimeout(() => { if (!encerrada) tocar("fechar"); }, 0));
  }

  /**
   * A capa plana, ao voar, passa a se desenhar como a face do objeto parado: quinas, costura, sombra de dentro e grão do couro nas MEDIDAS que ela terá depois de reduzida (dividas pela escala), e as argolas da lombada somem. Assim a troca pelo objeto é o mesmo quadro: nada de argolas pela capa, costura dobrada nem grão de outro tamanho.
   */
  function vestirComoObjeto(capa: HTMLElement, face: HTMLElement, sx: number, sy: number): void {
    const cs = getComputedStyle(face);
    const r = [cs.borderTopLeftRadius, cs.borderTopRightRadius, cs.borderBottomRightRadius, cs.borderBottomLeftRadius].map((v) => `${(parseFloat(v) / sx).toFixed(2)}px / ${(parseFloat(v) / sy).toFixed(2)}px`);
    capa.style.borderTopLeftRadius = r[0]!; capa.style.borderTopRightRadius = r[1]!; capa.style.borderBottomRightRadius = r[2]!; capa.style.borderBottomLeftRadius = r[3]!;
    capa.style.setProperty("--sx", sx.toFixed(4)); capa.style.setProperty("--sy", sy.toFixed(4)); capa.style.setProperty("--u", (1 / sx).toFixed(4));
    capa.style.setProperty("--rrs", `${((parseFloat(cs.borderTopRightRadius) - 12) / sx).toFixed(2)}px`);
    capa.style.setProperty("--pad", `${(parseFloat(cs.getPropertyValue("--pad")) / sx).toFixed(2)}px`);
    capa.style.setProperty("--couro-tam", `${(TAMANHO_DO_LADRILHO / sx).toFixed(2)}px ${(TAMANHO_DO_LADRILHO / sy).toFixed(2)}px`);
    capa.classList.add("voando");
  }

  /** A capa fechada sobre a folha voa até onde o objeto fechado vai ficar, enquanto a cópia do livro (sem as cartas) some; no fim o objeto aparece no lugar dela. */
  function voarACapa(): void {
    const f = fechamento;
    if (f === null || f.capa === null || f.livro === null) return;
    f.fase = 2;
    const capa = f.capa;
    const r = raiz.getBoundingClientRect(), c = capa.getBoundingClientRect(), l = f.livro.getBoundingClientRect();
    const esquerdaSumida = Number(getComputedStyle(f.livro.querySelector(".fich-folha") ?? f.livro).opacity) < 0.01; // cancelar as animações devolve a opacidade dela: o fantasma precisa nascer com a folha ainda sumida
    for (const a of f.anims) { try { a.cancel(); } catch { /* já acabou */ } }
    f.anims = [];
    desmontar3dDaTransicao(f.livro); // a capa de couro chegou ao mesmo retângulo da plana, que agora aparece e voa: o 3D sai sem diferença na tela
    const fantasma = f.livro.cloneNode(true) as HTMLElement; // as cartas já saíram: a moldura e as folhas vazias somem junto com a capa que parte
    fantasma.inert = true; fantasma.setAttribute("aria-hidden", "true");
    for (const n of fantasma.querySelectorAll<HTMLElement>(".fich-bolso > *")) n.style.opacity = "0";
    if (esquerdaSumida) { const e = fantasma.querySelector<HTMLElement>(".fich-folha"); if (e !== null) e.style.opacity = "0"; }
    fantasma.style.cssText = `position:absolute;left:${l.left - r.left}px;top:${l.top - r.top}px;margin:0;pointer-events:none;z-index:8`;
    capa.style.cssText = `left:${c.left - r.left}px;top:${c.top - r.top}px;width:${c.width}px;height:${c.height}px;right:auto;bottom:auto;transform-origin:0px 0px;z-index:9`;
    raiz.append(fantasma, capa);
    f.fantasma = fantasma;
    liberarDesenho = true; fechado = true; sincronizarAmbiencia();
    try { desenhar(); } finally { liberarDesenho = false; } // o palco com o livro sai; a capa e a cópia já estão em `raiz`
    conteudo.inert = true; // o desenho liberou o conteúdo: o objeto só responde quando o fechamento acaba
    const frente = objetoNo?.querySelector<HTMLElement>(".fich-face.frente") ?? null;
    if (objetoNo !== null) objetoNo.style.visibility = "hidden"; // nunca opacity: menor que 1 achata o 3D e a face media 2% menor (sem a perspectiva) que o objeto parado
    const o = frente?.getBoundingClientRect();
    if (o === undefined || o.width <= 0 || c.width <= 0) { concluirFechamento(); return; }
    const sx = o.width / c.width, sy = o.height / c.height;
    vestirComoObjeto(capa, frente!, sx, sy);
    f.anims.push(
      capa.animate([{ transform: "none" }, { transform: `translate(${(o.left - c.left).toFixed(2)}px, ${(o.top - c.top).toFixed(2)}px) scale(${sx.toFixed(4)}, ${sy.toFixed(4)})` }], { duration: DURACAO_DO_VOO_DA_CAPA, easing: "cubic-bezier(.3, .7, .3, 1)", fill: "forwards" }),
      fantasma.animate([{ opacity: 1 }, { opacity: 0 }], { duration: DURACAO_DO_VOO_DA_CAPA - 40, easing: "ease-in", fill: "forwards" }),
    );
    f.timer = window.setTimeout(() => { if (fechamento === f) concluirFechamento(); }, DURACAO_DO_VOO_DA_CAPA + 20);
  }
  raiz.addEventListener("pointerdown", pularFechamento, { capture: true });
  // Esc fecha o fichário aberto quando nenhuma carta está em ênfase (a ênfase trata o Esc dela e o barra; um Esc que só pulou a abertura não fecha). Na janela: o foco costuma estar no corpo da página.
  let escPulouAAbertura = false;
  const antesDoEsc = (e: KeyboardEvent): void => { escPulouAAbertura = e.key === "Escape" && entrada !== null && !fechado; };
  const escFechaOFichario = (e: KeyboardEvent): void => {
    if (e.key === "Escape" && overlay !== null) { e.preventDefault(); overlay.pedirFechar(); return; } // a revelação é a camada de cima: o Esc é dela
    if (e.key !== "Escape" || e.defaultPrevented || escPulouAAbertura || fechado || selecionada !== null || arrasto !== null || raiz.getClientRects().length === 0) return;
    if (e.target instanceof Element && e.target.closest("input, select, textarea, [contenteditable]") !== null) return;
    if (conteudo.querySelector(".fich-livro") === null) return;
    e.preventDefault(); fecharOFichario();
  };
  window.addEventListener("keydown", antesDoEsc, true);
  window.addEventListener("keydown", escFechaOFichario);
  // o áudio acorda no gesto que anuncia o próximo som (apertar num bolso ou numa carta), para o primeiro som sair na hora; sem tocar nada, e nada se o som está calado
  raiz.addEventListener("pointerdown", (e) => {
    if (e.target instanceof Element && e.target.closest('[data-foco="fechar-fichario"]') !== null) aquecerSom(); // o botão de fechar: o áudio acorda no aperto, antes do clique que fecha
    const bolso = e.target instanceof Element ? e.target.closest<HTMLElement>(".fich-carta, [data-slot]") : null;
    if (bolso === null) return;
    aquecerSom();
    if (bolso.dataset["slot"] !== undefined && selecionada === null) { ultimoToque = bolso.dataset["slot"]; precarregar(bolso.dataset["slot"], true); } // o toque (sem hover) e o clique rápido: a imagem grande e o item já vêm antes do click
  }, { capture: true });

  /** Uma folha como estava antes de a página virar: a cópia (sem foco nem ids) e onde ela estava no livro. */
  interface FolhaVelha { readonly no: HTMLElement; readonly x: number; readonly y: number; readonly w: number; readonly h: number }
  let viragemTimer = 0;
  let viragemAnims: Animation[] = [];

  function capturarFolhas(): FolhaVelha[] {
    const livro = conteudo.querySelector<HTMLElement>(".fich-livro");
    if (livro === null) return [];
    const r0 = livro.getBoundingClientRect();
    return [...livro.querySelectorAll<HTMLElement>(".fich-folha")].map((f) => {
      const r = f.getBoundingClientRect();
      const no = f.cloneNode(true) as HTMLElement;
      for (const n of [no, ...no.querySelectorAll<HTMLElement>("*")]) for (const a of ["data-slot", "data-foco", "data-bolso", "data-pos", "tabindex", "id"]) n.removeAttribute(a);
      no.inert = true; no.setAttribute("aria-hidden", "true");
      return { no, x: r.left - r0.left - livro.clientLeft, y: r.top - r0.top - livro.clientTop, w: r.width, h: r.height };
    });
  }

  function terminarViragem(): void {
    window.clearTimeout(viragemTimer);
    for (const a of viragemAnims) { try { a.cancel(); } catch { /* já acabou */ } }
    viragemAnims = [];
    for (const n of conteudo.querySelectorAll(".fich-folha-velha, .fich-viragem-sombra")) n.remove();
  }

  /**
   * A página vira na lombada: a metade que sai gira até ficar de lado (~130 ms, sombra suave que cresce) e a que chega desce do outro lado (~150 ms, a sombra some). A folha que ainda não foi trocada fica parada por baixo
   * (uma cópia da antiga) até a nova pousar. Com uma folha só, a antiga sobe pela lombada e some (ou a nova desce por cima da antiga). O desenho novo já está embaixo: virar de novo no meio só corta esta animação.
   */
  function animarViragem(livro: HTMLElement, direcao: "dir" | "esq", velhas: readonly FolhaVelha[]): void {
    terminarViragem();
    if (velhas.length === 0) return;
    tocar("pagina", direcao === "dir" ? 0.22 : -0.22); // o pan sutil segue o lado de onde a folha vira
    if (leve()) { livro.animate([{ opacity: 0.55 }, { opacity: 1 }], { duration: 120, easing: "ease-out" }); return; }
    const novas = [...livro.querySelectorAll<HTMLElement>(".fich-folha")];
    const colocar = (v: FolhaVelha, z: number): HTMLElement => { const n = v.no; n.classList.add("fich-folha-velha"); n.style.cssText = `left:${v.x}px;top:${v.y}px;width:${v.w}px;height:${v.h}px;z-index:${z}`; livro.append(n); return n; };
    const sombra = (n: HTMLElement, de: number, ate: number, delay: number, dur: number): Animation => { const s = el("span", "fich-viragem-sombra"); n.append(s); return s.animate([{ opacity: de }, { opacity: ate }], { duration: dur, delay, fill: "both", easing: "ease-in-out" }); };
    const gira = (n: HTMLElement, origem: string, de: number, ate: number, delay: number, dur: number, easing: string): Animation => {
      n.style.transformOrigin = origem; n.style.backfaceVisibility = "hidden";
      return n.animate([{ transform: `${PERSPECTIVA} rotateY(${de}deg)` }, { transform: `${PERSPECTIVA} rotateY(${ate}deg)` }], { duration: dur, delay, fill: "both", easing });
    };
    const SAI = "cubic-bezier(.5, 0, .9, .6)", CHEGA = "cubic-bezier(.1, .5, .3, 1)";
    const D1 = 130, D2 = 150;
    const anims: Animation[] = [];
    if (velhas.length === 2 && novas.length === 2) {
      const [eV, dV] = velhas as [FolhaVelha, FolhaVelha];
      const [eN, dN] = novas as [HTMLElement, HTMLElement];
      if (direcao === "dir") {
        colocar(eV, 5); // a esquerda de antes fica parada até a nova pousar por cima
        const sai = colocar(dV, 6);
        anims.push(gira(sai, "0% 50%", 0, -90, 0, D1, SAI), sombra(sai, 0, 0.5, 0, D1));
        eN.style.zIndex = "7";
        anims.push(gira(eN, "100% 50%", 90, 0, D1, D2, CHEGA), sombra(eN, 0.5, 0, D1, D2));
      } else {
        colocar(dV, 5);
        const sai = colocar(eV, 6);
        anims.push(gira(sai, "100% 50%", 0, 90, 0, D1, SAI), sombra(sai, 0, 0.5, 0, D1));
        dN.style.zIndex = "7";
        anims.push(gira(dN, "0% 50%", -90, 0, D1, D2, CHEGA), sombra(dN, 0.5, 0, D1, D2));
      }
    } else {
      const v0 = velhas[0]!, n0 = novas[0];
      if (n0 === undefined) return;
      const D = D1 + D2;
      if (direcao === "dir") {
        const sai = colocar(v0, 6);
        anims.push(gira(sai, "0% 50%", 0, -100, 0, D, "cubic-bezier(.4, 0, .6, 1)"), sombra(sai, 0, 0.5, 0, D), sai.animate([{ opacity: 1 }, { opacity: 1, offset: 0.7 }, { opacity: 0 }], { duration: D, fill: "both" }));
      } else {
        colocar(v0, 5);
        n0.style.zIndex = "7";
        anims.push(gira(n0, "0% 50%", -100, 0, 0, D, "cubic-bezier(.4, 0, .6, 1)"), sombra(n0, 0.5, 0, 0, D));
      }
    }
    viragemAnims = anims;
    viragemTimer = window.setTimeout(terminarViragem, D1 + D2 + 40);
  }

  // o toque: arrastar o dedo de lado vira a página (a reordenação no toque é a pressão longa na carta, tratada em ligarArrasto; aqui o dedo só vira a página)
  let toque: { readonly id: number; readonly x: number; readonly y: number; readonly t: number } | null = null;
  conteudo.addEventListener("pointerdown", (e) => {
    toque = e.pointerType === "mouse" || selecionada !== null || !(e.target instanceof Element) || e.target.closest(".fich-livro") === null ? null : { id: e.pointerId, x: e.clientX, y: e.clientY, t: performance.now() };
  });
  conteudo.addEventListener("pointerup", (e) => {
    const t = toque; toque = null;
    if (t === null || t.id !== e.pointerId || suprimirClique) return; // a carta que acabou de ser reordenada pelo dedo não vira a página
    const dx = e.clientX - t.x, dy = e.clientY - t.y;
    if (Math.abs(dx) < 56 || Math.abs(dx) < Math.abs(dy) * 1.5 || performance.now() - t.t > 800) return;
    suprimirClique = true; window.setTimeout(() => { suprimirClique = false; }, 0); // o dedo que passou a página não abre a carta onde soltou
    irParaVista(vista + (dx < 0 ? 1 : -1));
  });
  conteudo.addEventListener("pointercancel", () => { toque = null; });

  // ---------------------------------------------------------------- o fichário ABERTO inclinável pelas bordas: arrastar na faixa externa (o couro em volta das folhas e um halo por fora) gira o livro em 3D
  // e mostra a capa por fora e o verso, sem fechar; soltar volta com mola. O meio continua sendo das cartas (o clique e a reordenação seguem iguais). Só mouse e caneta: o dedo de lado vira a página.

  interface GiroDoAberto { readonly id: number; readonly x0: number; readonly y0: number; readonly livro: HTMLElement; readonly w: number; readonly h: number; ativo: boolean }
  let giroAberto: GiroDoAberto | null = null;
  let angulosDoAberto = { rx: 0, ry: 0 };
  let quadroDoAberto = 0;
  let molaDoAberto: Animation | null = null;
  let fimDaMola: ((redesenhar: boolean) => void) | null = null; // o fim pendente da mola (desmontar o 3D e liberar o livro); agarrar de novo o roda na hora
  let bordaDoAbertoAgora = false;
  const MOLA_DO_ABERTO = "cubic-bezier(.34, 1.4, .64, 1)"; // a mola do objeto fechado, um pouco mais contida: o livro é grande
  // a perspectiva mora no próprio transform (nenhum ancestral a dá): sempre a mesma lista de funções, a mola interpola função a função
  const cssAberto = (rx: number, ry: number): string => `perspective(${PERSPECTIVA_DO_ABERTO}px) rotateX(${rx.toFixed(2)}deg) rotateY(${ry.toFixed(2)}deg)`;
  let objeto3d: Livro3d | null = null; // as capas com espessura, o bloco de folhas e as argolas: só existem do primeiro movimento do giro até o livro assentar
  const livroAtual = (): HTMLElement | null => conteudo.querySelector<HTMLElement>(".fich-livro");
  /** Pode inclinar agora: livro à vista e quieto (sem abertura, fechamento, carta em ênfase nem reordenação). */
  const podeInclinar = (): boolean => !fechado && fechamento === null && entrada === null && selecionada === null && enfase === null && arrasto === null && !encerrada;
  function pintarAberto(): void {
    quadroDoAberto = 0;
    const g = giroAberto;
    if (g !== null && g.livro.isConnected) { g.livro.style.transform = cssAberto(angulosDoAberto.rx, angulosDoAberto.ry); objeto3d?.angulos(angulosDoAberto.rx, angulosDoAberto.ry); }
  }
  function marcarBordaDoAberto(dentro: boolean): void {
    if (dentro === bordaDoAbertoAgora) return;
    bordaDoAbertoAgora = dentro;
    conteudo.classList.toggle("borda-do-livro", dentro);
  }
  conteudo.addEventListener("pointerdown", (e) => {
    if (e.button !== 0 || e.pointerType === "touch" || !podeInclinar() || !(e.target instanceof Element)) return;
    if (e.target.closest("button, a, input, select, textarea, nav, .fich-seta") !== null) return; // as cartas (botões) e os controles seguem o que sempre fizeram
    const livro = livroAtual();
    if (livro === null || !naBordaDoLivro(e.clientX, e.clientY, livro.getBoundingClientRect())) return;
    if (molaDoAberto !== null) { const fimAntes = fimDaMola; molaDoAberto.cancel(); molaDoAberto = null; fimDaMola = null; fimAntes?.(false); } // agarrar no meio da mola: o fim dela roda já, para não desmontar o 3D do giro novo depois
    const r = livro.getBoundingClientRect();
    giroAberto = { id: e.pointerId, x0: e.clientX, y0: e.clientY, livro, w: Math.max(1, r.width), h: Math.max(1, r.height), ativo: false };
    angulosDoAberto = { rx: 0, ry: 0 };
    aquecerSom();
    try { conteudo.setPointerCapture(e.pointerId); } catch { /* sem captura o arrasto só não segue fora da tela */ }
  });
  conteudo.addEventListener("pointermove", (e) => {
    const g = giroAberto;
    if (g === null) {
      if (e.pointerType === "mouse" && e.buttons === 0 && !fechado) { const livro = livroAtual(); marcarBordaDoAberto(livro !== null && podeInclinar() && !(e.target instanceof Element && e.target.closest("button, a, nav") !== null) && naBordaDoLivro(e.clientX, e.clientY, livro.getBoundingClientRect())); }
      return;
    }
    if (e.pointerId !== g.id) return;
    const dx = e.clientX - g.x0, dy = e.clientY - g.y0;
    if (!g.ativo) {
      if (!viraArrasto(dx, dy)) return; // abaixo do limiar ainda é um clique na borda
      g.ativo = true;
      angulosDoAberto = giroDoAberto(dx, dy, g.w, g.h);
      g.livro.classList.add("inclinado"); conteudo.classList.add("inclinando");
      g.livro.style.transform = cssAberto(angulosDoAberto.rx, angulosDoAberto.ry); // a perspectiva já no mesmo quadro: a capa recuada só cai no retângulo do livro parado com ela
      objeto3d?.desmontar(); objeto3d = montarLivro3d(g.livro, { leve: leve(), nome: tituloDaTela(), frente: () => frente() });
      objeto3d.angulos(angulosDoAberto.rx, angulosDoAberto.ry);
      dicas.fez("aberto-girar");
      tocar("couro");
    }
    angulosDoAberto = giroDoAberto(dx, dy, g.w, g.h);
    if (quadroDoAberto === 0) quadroDoAberto = requestAnimationFrame(pintarAberto);
  });
  function soltarAberto(e: PointerEvent): void {
    const g = giroAberto;
    if (g === null || e.pointerId !== g.id) return;
    giroAberto = null;
    try { conteudo.releasePointerCapture(e.pointerId); } catch { /* já solto */ }
    if (!g.ativo) return;
    if (quadroDoAberto !== 0) { window.cancelAnimationFrame(quadroDoAberto); quadroDoAberto = 0; }
    suprimirClique = true; window.setTimeout(() => { suprimirClique = false; }, 0); // o clique que fecha o arrasto não abre a carta onde soltou
    conteudo.classList.remove("inclinando");
    const { rx, ry } = angulosDoAberto;
    angulosDoAberto = { rx: 0, ry: 0 };
    const meu = objeto3d;
    const fim = (redesenhar = true): void => {
      if (objeto3d !== meu) return; // o fechamento (ou outro giro) já é dono do 3D e do livro: não derruba o dele
      g.livro.classList.remove("inclinado"); g.livro.style.transform = ""; objeto3d?.desmontar(); objeto3d = null;
      if (redesenhar && redesenharDepois) { redesenharDepois = false; desenhar(); }
    };
    if (leve() || !g.livro.isConnected) { fim(); return; }
    const a = g.livro.animate([{ transform: cssAberto(rx, ry) }, { transform: cssAberto(0, 0) }], { duration: 420, easing: MOLA_DO_ABERTO });
    g.livro.style.transform = cssAberto(0, 0);
    molaDoAberto = a; fimDaMola = fim;
    a.onfinish = () => { if (molaDoAberto === a) { molaDoAberto = null; fimDaMola = null; } fim(); };
    a.oncancel = () => { if (molaDoAberto === a) molaDoAberto = null; };
    tocar("couro");
  }
  conteudo.addEventListener("dragstart", (e) => e.preventDefault()); // sem o arrasto nativo: ele tomaria o ponteiro no meio da inclinação pela borda
  conteudo.addEventListener("pointerup", soltarAberto);
  conteudo.addEventListener("pointercancel", soltarAberto);
  conteudo.addEventListener("lostpointercapture", soltarAberto);
  conteudo.addEventListener("pointerleave", () => marcarBordaDoAberto(false));


  // ---------------------------------------------------------------- a revelação de insígnia nova (spec 054, fatia 3)

  /** Monta a sessão de revelação com as novas que o app mandou (só as que ele descreveu; uma repetida usa o bolso que já existe). A sessão em curso só muda se chegou carta que ela não conhece. */
  function prepararSessao(): void {
    if (!souEu() || ficha === null || ficha.erro !== undefined) return;
    const base = modelo(false).obtidas;
    const tem = new Map(base.map((i) => [i.id, i] as const));
    const detalhes = new Map(detalhesDaSessao);
    const pendentes: CartaNova[] = [];
    for (const n of ficha.novas ?? []) {
      if (sessao?.estados[n.id] === "virada") continue; // já virada aqui: só falta o app confirmar (reenviarVistas)
      const i = tem.get(n.id) ?? insigniaDaNova(n);
      if (i === null) continue; // o app não descreveu a carta: fica só com o aviso
      if (!tem.has(n.id)) detalhes.set(n.id, i);
      pendentes.push({ id: n.id, raridade: i.raridade, origem: n.origem });
    }
    if (pendentes.length === 0) {
      const lida = new Set(base.map((i) => i.id));
      // acabou e a lista do app já tem as viradas: a sessão sai e a ordem passa a ser a do app
      const assentadas = (x: SessaoDeRevelacao): boolean => x.fila.every((p) => x.entrou.includes(p.id));
      if (sessao !== null && acabou(sessao) && assentadas(sessao) && overlay === null && emVoo === 0 && vistasAEnviar.length === 0 && !enviandoVistas && sessao.fila.every((p) => p.repetida || lida.has(p.id))) { sessao = null; detalhesDaSessao = new Map(); }
      return;
    }
    const atual = sessao;
    if (atual !== null && !acabou(atual) && pendentes.every((p) => atual.estados[p.id] !== undefined)) return;
    sessao = retomarSessao(montarFila(pendentes, base.map((i) => i.id), folhas), jaEntraram);
    detalhesDaSessao = detalhes;
    const primeira = proximaDeCostas(sessao);
    const indice = primeira === null ? -1 : bolsos().findIndex((b) => b.tipo === "obtida" && b.id === primeira.id);
    if (indice >= 0) vista = vistaDoItem(indice, folhas); // o fichário abre na folha do próximo bolso livre
  }

  /** Marcar como vista só quando a carta vira, uma por vez e em segundo plano; falhou, tenta de novo na próxima leitura (`reenviarVistas`). */
  function enviarVistas(ids: readonly string[]): void {
    for (const id of ids) if (!vistasAEnviar.includes(id)) vistasAEnviar.push(id);
    if (enviandoVistas) return;
    enviandoVistas = true;
    void (async () => {
      try {
        while (vistasAEnviar.length > 0 && !encerrada) {
          const id = vistasAEnviar[0]!;
          try { await motor.insigniasVistas([id]); } catch { /* a próxima leitura traz de novo como nova e a tela manda outra vez */ }
          vistasAEnviar.shift();
        }
      } finally { enviandoVistas = false; }
    })();
  }
  function reenviarVistas(): void {
    if (sessao === null) return;
    const ainda = new Set((ficha?.novas ?? []).map((n) => n.id));
    enviarVistas(Object.entries(sessao.estados).filter(([id, e]) => e === "virada" && ainda.has(id)).map(([id]) => id));
  }

  /** Esta carta está na revelação (de costas, ou virada e a caminho do bolso)? Então o bolso dela está vazio e o motor da carta não monta. A repetida nunca: o bolso dela já existe. */
  const emRevelacao = (id: string): boolean => {
    const s = sessao;
    const p = s?.fila.find((x) => x.id === id);
    return s !== null && p !== undefined && !p.repetida && papelNaTela(s, id) !== null;
  };
  const detalheDaNova = (id: string): InsigniaDoPerfil | undefined => detalhesDaSessao.get(id) ?? modelo().obtidas.find((x) => x.id === id);

  /** O som da revelação: o do fichário (ligado, fora do modo leve e do movimento reduzido, e só com o app deixando). A live o calou pelo aviso do app (`perfil.mudou`). */
  const podeSoar = (): boolean => revelacaoPodeSoar(!mudo() && sons.ligado, armazem.modoDoApp().transmitindo);

  /** O verso da carta que ficou de costas no bolso (a revelação fechou no meio): clicar reabre a revelação. */
  function versoNoBolso(i: InsigniaDoPerfil): HTMLElement {
    const b = versoDaNova(i.id, i.raridade);
    b.addEventListener("click", () => { if (suprimirClique) { suprimirClique = false; return; } abrirRevelacao(true); });
    b.addEventListener("keydown", (e) => { if (!e.altKey && !e.ctrlKey && !e.metaKey && andarPelasCartas(b, e.key)) e.preventDefault(); });
    return b;
  }

  /** As cartas ainda de costas, na ordem da fila, como a página da revelação as quer. */
  function itensPendentes(): ItemDaRevelacao[] {
    const s = sessao;
    if (s === null) return [];
    const novas = new Map((ficha?.novas ?? []).map((n) => [n.id, n] as const));
    const itens: ItemDaRevelacao[] = [];
    for (const p of deCostas(s)) {
      const n = novas.get(p.id), i = detalheDaNova(p.id);
      if (n !== undefined && i !== undefined) itens.push(itemDaRevelacao(n, i));
    }
    return itens;
  }

  /** Abre a revelação de sempre por cima do fichário, com as cartas de costas. Sozinha só uma vez por abertura (`dispensada`); o clique no verso (`pedida`) a reabre. */
  function abrirRevelacao(pedida: boolean): void {
    if (sessao === null || encerrada || overlay !== null || (atelie !== null && !pedida) || (dispensada && !pedida) || (!pedida && !revelacaoAbreSozinha(armazem.modoDoApp().transmitindo, armazem.modoDoApp().foco)) || fechado || entrada !== null || fechamento !== null || selecionada !== null || !souEu() || performance.now() < esperaDaFolha) return;
    const itens = itensPendentes();
    if (itens.length === 0) return;
    dispensada = false;
    fecharGuiaDoAtelie();
    overlay = abrirRevelacaoNaCasca(raiz, {
      itens, leve: leveDaRevelacao(), som: podeSoar(),
      aoVista: virarCartas, aoVoar: voarCarta, aoFechar: aoFecharARevelacao,
      aoFalhar: () => { overlay = null; dispensada = true; desenhar(); }, // não carregou: as cartas seguem novas, de costas nos bolsos
    });
    desenhar(); // os bolsos das novas esperam vazios enquanto a revelação está aberta
  }
  function conduzirRevelacao(): void { abrirRevelacao(false); }

  /** A página virou estas cartas (uma por clique; todas no "Virar todas"): a vista sai agora (e só agora). */
  function virarCartas(ids: readonly string[]): void {
    let s = sessao;
    if (s === null) return;
    const viradas: string[] = [];
    for (const id of ids) if (s.estados[id] === "deCostas") { s = virar(s, id); viradas.push(id); }
    if (viradas.length === 0) return;
    sessao = s;
    enviarVistas(viradas);
    const primeira = detalheDaNova(viradas[0]!);
    anunciar(viradas.length === 1 && primeira !== undefined ? anuncioDaVirada(primeira.nome, primeira.raridade) : `${viradas.length} novas insígnias reveladas.`);
    for (const id of viradas) { const i = detalheDaNova(id); if (i !== undefined) fabrica.pedir(pedidoDe(i, GRANDE)); } // a imagem nítida já está pronta quando ela voar
  }

  /** A carta virada vai sair da revelação: nasce na camada de voo no lugar dela, a página segue para a próxima e a carta vai ao bolso (na folha certa). */
  function voarCarta(p: VooPedido): void {
    const ov = overlay;
    if (ov === null) return;
    const s = sessao;
    const passo = s?.fila.find((x) => x.id === p.id);
    const i = detalheDaNova(p.id);
    if (s === null || passo === undefined || i === undefined || s.estados[p.id] !== "virada" || s.entrou.includes(p.id) || voando.has(p.id)) { ov.seguir(); return; }
    voando.add(p.id);
    const d = ov.deslocamento();
    const r0 = raiz.getBoundingClientRect();
    const de: Retangulo = { x: p.x + d.x - r0.left, y: p.y + d.y - r0.top, w: p.w, h: p.h };
    const voo = cartaDeVoo(faceDaCarta(i, fabrica.pronta(pedidoDe(i, GRANDE)) ?? fabrica.pronta(pedidoDe(i))), de, i.raridade);
    voos.append(voo);
    ov.seguir();
    filaDeVoos = filaDeVoos.then(() => levarAoBolso(voo, de, passo.id, passo.repetida));
  }

  /** O retângulo da carta no bolso (ou o que sobra do bolso vazio depois do espaço de 4%), em px da camada de voo; nulo se o bolso não está à vista. */
  function destinoDoBolso(id: string): Retangulo | null {
    const li = conteudo.querySelector<HTMLElement>(`[data-bolso="${CSS.escape(id)}"]`);
    if (li === null) return null;
    const c = li.querySelector<HTMLElement>(".fich-carta");
    const b = (c ?? li).getBoundingClientRect();
    if (b.width < 4) return null;
    const folga = c === null ? b.width * 0.04 : 0;
    const r0 = raiz.getBoundingClientRect();
    return { x: b.left - r0.left + folga, y: b.top - r0.top + folga, w: b.width - 2 * folga, h: b.height - 2 * folga };
  }

  async function levarAoBolso(voo: HTMLElement, de: Retangulo, id: string, repetida: boolean): Promise<void> {
    emVoo++;
    try {
      if (encerrada) { voo.remove(); return; }
      const indice = bolsos().findIndex((b) => b.tipo === "obtida" && b.id === id);
      if (indice >= 0 && !fechado) {
        const alvoDaFolha = vistaDoItem(indice, folhas);
        if (alvoDaFolha !== vista) { irParaVista(alvoDaFolha); await new Promise<void>((ok) => window.setTimeout(ok, leve() ? 0 : 320)); } // a folha termina de virar antes de a carta chegar
      }
      const para = encerrada ? null : destinoDoBolso(id);
      if (para === null) { voo.remove(); } else {
        if (!leveDaRevelacao()) window.setTimeout(() => { if (!encerrada) tocar("guardar"); }, Math.round(TEMPOS_DA_REVELACAO.voo * (repetida ? TEMPOS_DA_REVELACAO.fatorDaRepetida : 1) * 0.8)); // o "tuc" quando ela encosta
        await voarParaOBolso(voo, de, para, repetida, leveDaRevelacao(), voos).fim;
      }
    } finally { emVoo--; }
    if (encerrada) return;
    if (sessao !== null) sessao = assentar(sessao, id);
    jaEntraram.add(id);
    desenhar();
  }

  /** A revelação fechou (botão, Esc ou o fim): as viradas que não voaram ("Virar todas") entram direto nos bolsos em sequência rápida; as de costas seguem novas e esperam o clique no verso. */
  function aoFecharARevelacao(): void {
    overlay = null;
    const s = sessao;
    const soltas = s === null ? [] : s.fila.filter((p) => s.estados[p.id] === "virada" && !s.entrou.includes(p.id) && !voando.has(p.id)).map((p) => p.id);
    for (const id of soltas) { if (sessao !== null) sessao = assentar(sessao, id); jaEntraram.add(id); }
    dispensada = sessao !== null && deCostas(sessao).length > 0;
    desenhar();
    if (soltas.length > 0) {
      const quais = new Set(soltas);
      const nos = [...conteudo.querySelectorAll<HTMLElement>("[data-slot]")].filter((n) => quais.has(n.dataset["slot"] ?? ""));
      if (nos.length > 0) animarLote(nos, leveDaRevelacao());
    }
    const proxima = sessao === null ? null : proximaDeCostas(sessao);
    if (proxima !== null) focarSlot(proxima.id);
    else abrirOsEmbrulhos();
  }

  // ---------------------------------------------------------------- o fichário aberto

  /** O botão de som do fichário (um só, discreto, no topo): liga e desliga os sons do fichário e da carta (a preferência é deste PC). */
  function botaoDeSom(): HTMLElement {
    const b = com(el("button", "bt bt-util fich-ico fich-som"), { type: "button", "data-foco": "fich-som" });
    const pintar = (): void => {
      const rotulo = sons.ligado ? "Som do fichário: ligado" : "Som do fichário: desligado";
      b.replaceChildren(icone(sons.ligado ? "som" : "semSom"), el("span", "bt-rotulo", "Som"));
      b.setAttribute("aria-pressed", String(sons.ligado)); b.setAttribute("aria-label", rotulo); b.title = `${rotulo} (S)`;
    };
    pintar();
    b.addEventListener("click", () => { sons.definir(!sons.ligado); pintar(); overlay?.definirSom(podeSoar()); if (sons.ligado) tocar("pagina"); });
    return b;
  }

  /** O botão do modo leve das cartas (a folha, ao lado do som): menos efeito nas cartas e na abertura. Só a pessoa o liga; o app lembra para sempre (a opção "Animações leves", neste PC). Sem o app, não aparece. */
  let pararDoBotaoDeLeve: (() => void) | null = null;
  function botaoDeLeve(): HTMLElement | null {
    if (!armazem.podeDefinirLeve()) return null;
    const b = com(el("button", "bt bt-util fich-ico fich-leve", undefined, [icone("leve"), el("span", "bt-rotulo", "Leve")]), { type: "button", "data-foco": "fich-leve" });
    const pintar = (): void => {
      const ligado = escolhido();
      b.setAttribute("aria-pressed", String(ligado)); b.setAttribute("aria-label", ligado ? "Modo leve: ligado" : "Modo leve: desligado");
      b.title = "Menos efeitos nas insígnias, para PC mais simples (L)";
    };
    pintar();
    b.addEventListener("click", () => { void armazem.definirLeve(!escolhido()); });
    pararDoBotaoDeLeve?.(); // cada desenhar() faz um botão novo: só o último fica ouvindo
    pararDoBotaoDeLeve = armazem.aoModoLeve(() => { if (b.isConnected) pintar(); });
    return b;
  }

  /** Fechar o fichário (na doca): a capa volta e o objeto fechado reaparece. Só com o livro à vista. */
  function botaoDeFechar(): HTMLElement {
    const b = com(el("button", "bt bt-secundario fich-fecha-livro", undefined, [icone("fecharLivro"), el("span", "bt-rotulo", "Fechar")]), { type: "button", "data-foco": "fechar-fichario", "aria-label": "Fechar o fichário (Esc)", title: "Fechar o fichário (Esc)" });
    b.addEventListener("click", () => fecharOFichario());
    return b;
  }

  function folhaDe(itens: readonly Bolso[], primeiro: number, m: Modelo, total: number): HTMLElement {
    const grade = com(el("ul", "fich-grade"), { "aria-label": m.eu ? "Suas insígnias" : "Insígnias" });
    for (let k = 0; k < POR_FOLHA; k++) {
      const b = itens[k];
      const li = el("li", "fich-bolso");
      if (b === undefined) li.classList.add("vazio");
      else if (b.tipo === "obtida") {
        li.dataset["bolso"] = b.id; li.dataset["pos"] = String(primeiro + k);
        const repetida = sessao?.fila.find((p) => p.id === b.id)?.repetida === true;
        const papel = sessao === null || repetida ? null : papelNaTela(sessao, b.id);
        if (papel === "reservado" || (papel === "costas" && overlay !== null)) li.classList.add("reservado"); // a carta está na revelação ou a caminho: o bolso espera vazio
        else if (papel === "costas") li.append(versoNoBolso(b.insignia)); // a revelação fechou no meio: o verso reabre
        else {
          li.append(cartaDeObtida(b.insignia, primeiro + k, total, m));
          const n = acabamentoDe(b.id);
          bolsoDoAcabamento(li, n as 0 | 1 | 2 | 3);
          const c = m.eu ? atelieMeu()?.cartas[b.id] : undefined; // carta sem acabamento liberado e com escada mostra quanto falta
          if (c !== undefined && c.liberado === 0 && c.proximo !== null) li.append(progressoDoAcabamento(c.passo, c.proximo));
        }
      } else li.append(cartaDeFalta(b.falta));
      grade.append(li);
    }
    return el("div", "fich-folha", undefined, [grade]);
  }

  function livroAberto(m: Modelo): HTMLElement {
    const todos = bolsos();
    const total = totalDeVistas(todos.length, folhas);
    vista = vistaValida(vista, total);
    const partes = folhasDaVista(todos, vista, folhas);
    const primeiro = vista * folhas * POR_FOLHA;
    const livro = el("div", "fich-livro");
    livro.dataset["folhas"] = String(folhas);
    vestirNo(livro, vestido());
    const lombada = el("div", "fich-lombada");
    lombada.setAttribute("aria-hidden", "true");
    const nFolhas = partes.map((p, f) => folhaDe(p, primeiro + f * POR_FOLHA, m, m.obtidas.length));
    if (folhas === 2) livro.append(nFolhas[0]!, lombada, nFolhas[1]!); else livro.append(lombada, nFolhas[0]!);
    return livro; // o couro por fora, as capas com espessura e o bloco de folhas são montados só ao inclinar (`fichario-livro3d.ts`): parado, o livro não os tem
  }

  function seta(direcao: -1 | 1, total: number): HTMLElement {
    const b = com(el("button", `bt bt-secundario fich-seta ${direcao < 0 ? "ant" : "prox"}`, undefined, [icone(direcao < 0 ? "setaEsquerda" : "setaDireita")]), { type: "button", "aria-label": direcao < 0 ? "Página anterior" : "Próxima página", "data-foco": direcao < 0 ? "pagina-ant" : "pagina-prox" });
    b.disabled = direcao < 0 ? vista <= 0 : vista >= total - 1;
    b.addEventListener("click", () => irParaVista(vista + direcao));
    return b;
  }

  function bolinhas(total: number): HTMLElement {
    const nav = com(el("nav", "fich-bolinhas"), { "aria-label": "Páginas do fichário" });
    if (total <= 1) return nav;
    for (let v = 0; v < total; v++) {
      const b = com(el("button", `fich-bolinha${v === vista ? " on" : ""}`), { type: "button", "aria-label": folhas === 2 ? `Páginas ${v * 2 + 1} e ${v * 2 + 2}` : `Página ${v + 1}`, "aria-current": v === vista ? "page" : "false" });
      b.addEventListener("click", () => irParaVista(v));
      nav.append(b);
    }
    return nav;
  }

  /** A doca de baixo, no mesmo lugar com o fichário fechado e aberto: o Ateliê (só na própria conta), o principal no meio e, à direita, ver de perto ou fechar. */
  function doca(meio: HTMLElement | null, direita: HTMLElement | null, comAtelie: boolean): HTMLElement {
    const lado = (classe: string, no: HTMLElement | null): HTMLElement => el("div", classe, undefined, no === null ? [] : [no]);
    return el("div", "fich-doca", undefined, [lado("fich-doca-lado", comAtelie ? botaoDoAtelie() : null), lado("fich-doca-meio", meio), lado("fich-doca-lado dir", direita)]);
  }

  // ---------------------------------------------------------------- a tela

  function desenhar(virada: "dir" | "esq" | null = null, velhas: readonly FolhaVelha[] = []): void {
    if (encerrada) return;
    if (arrasto?.ativo === true || gestoDoObjeto || giroAberto?.ativo === true || ziperNo?.ocupado === true || (fechamento !== null && !liberarDesenho)) { redesenharDepois = true; return; } // redesenhar agora destruiria a carta que está na mão (ou o fechamento que está a meio)
    redesenharDepois = false; // este desenho cumpre o que estava adiado
    if (arrasto !== null) { window.clearTimeout(arrasto.espera); arrasto = null; } // só chega aqui com o arrasto ainda pendente (dedo parado esperando a pressão longa): os nós vão ser refeitos
    const foco = (document.activeElement as HTMLElement | null)?.dataset["foco"];
    const dentro = conteudo.contains(document.activeElement);
    const eu = souEu();
    const estado = armazem.estado();
    const m = modelo();
    vestirATela(vestido());
    raiz.classList.toggle("sem-mola", leve());
    const comAtelie = eu && armazem.podeAtelie();
    if (comAtelie && !novidadeMarcada) { // viu o próprio fichário com o Ateliê: o selo NOVO da barra lateral sai (num pedido só dele: um app antigo recusa o id sem levar outras dicas junto)
      novidadeMarcada = true;
      if (motor.dicasVistas?.().includes(DICA_DA_NOVIDADE) !== true) motor.dicasMarcar?.([DICA_DA_NOVIDADE]);
    }
    destaqueAgora = new Set(escolhidasDoDestaque(m.obtidas, eu && estado.proprio !== null ? estado.proprio.destaque : ficha?.destaque));

    const topo = el("div", "fich-topo");
    if (opcoes.aoVoltar !== undefined) {
      const voltar = com(el("button", "botao com-icone", undefined, [icone("voltar"), el("span", "", "Voltar")]), { type: "button", "data-foco": "voltar" });
      voltar.addEventListener("click", () => opcoes.aoVoltar?.());
      topo.append(voltar);
    }
    const carregando = !eu && (ficha === null || ficha.carregando) && erroDaFicha === "";
    const resumo = carregando ? "" : resumoDoFichario(m.obtidas.length, eu && ficha !== null ? m.faltando.length : null);
    // pouco texto: só o contador "N/M" (o resumo por extenso fica na dica); a lista só tem o M de quem é a própria pessoa
    const contador = carregando ? "" : eu && ficha !== null ? `${m.obtidas.length}/${m.obtidas.length + m.faltando.length}` : String(m.obtidas.length);
    topo.append(el("div", "fich-titulos", undefined, [el("h2", "fich-titulo", tituloDaTela()), com(el("span", "fich-contador", contador), { title: resumo, "aria-label": resumo, role: "img" })]));
    const botaoLeve = botaoDeLeve();
    topo.append(el("div", "fich-acoes-topo bandeja", undefined, botaoLeve === null ? [botaoDeSom()] : [botaoDeSom(), botaoLeve]));

    const filhos: Node[] = [topo];
    const erro = !eu ? (erroDaFicha !== "" ? erroDaFicha : (ficha?.erro ?? "")) : (estado.proprio === null && ficha === null ? (erroDaFicha !== "" ? erroDaFicha : estado.erro) : "");
    let palco: HTMLElement | null = null;
    let livroNovo: HTMLElement | null = null;
    let comDoca = false;
    if (carregando) filhos.push(el("p", "t-apoio", "Abrindo o fichário..."));
    else if (erro !== "") filhos.push(com(el("p", "erro-texto", erro), { role: "alert" }));
    else if (eu && estado.proprio === null && ficha === null) filhos.push(el("p", "t-apoio", "Lendo o seu fichário..."));
    else {
      if (nota !== "") filhos.push(com(el("p", notaDeErro ? "erro-texto" : "t-apoio", nota), { role: notaDeErro ? "alert" : "status" }));
      if (eu && estado.erro !== "") filhos.push(com(el("p", "erro-texto", estado.erro), { role: "alert" }));
      if (m.obtidas.length === 0 && m.faltando.length === 0) filhos.push(el("p", "t-apoio fich-vazio", fraseDoEstojoVazio(eu, ficha?.carregando === true)));
      else {
        if (fechado && leve() && !fechadoAMao) { fechado = false; marcarAberto(chaveDoFichario); entrada = "cartas"; } // modo leve: sem objeto, direto para aberto
        comDoca = true;
        if (fechado) {
          filhos.push(objetoFechado(), doca(botoesDoFechado!.abrir, botoesDoFechado!.zoom, comAtelie));
        } else {
        if (entrada !== null && entradaT0 === 0) { // o livro vai nascer: o palco ocupa a largura do conteúdo. Sem saber já quantas folhas cabem, ele nascia com uma e o observador o desenhava de novo no mesmo quadro
          const cabem = conteudo.clientWidth > 0 ? folhasPorVista(conteudo.clientWidth) : folhas;
          larguraDoPalco = 0; // o palco é novo: a medida do livro de antes faria o observador ver um redimensionamento no meio da abertura, e pulá-la
          if (cabem !== folhas) { const primeiroVisivel = vista * folhas * POR_FOLHA; folhas = cabem; vista = vistaDoItem(primeiroVisivel, folhas); }
        }
        const total = totalDeVistas(bolsos().length, folhas);
        vista = vistaValida(vista, total);
        const livro = livroAberto(m);
        livroNovo = livro;
        palco = el("div", "fich-palco", undefined, [seta(-1, total), livro, seta(1, total)]);
        palco.dataset["folhas"] = String(folhas);
        observar(palco);
        filhos.push(palco, doca(bolinhas(total), botaoDeFechar(), comAtelie));
        const alvos = [...livro.querySelectorAll<HTMLElement>("[data-slot]")];
        const parada = alvos.find((s) => s.dataset["foco"] === foco) ?? alvos.find((s) => s.classList.contains("aberta")) ?? alvos[0]; // uma parada só no Tab: a que está à vista
        for (const s of alvos) s.tabIndex = s === parada ? 0 : -1;
        }
      }
    }
    if (!comDoca && comAtelie) filhos.push(doca(null, null, true)); // carregando ou vazio: o Ateliê continua à mão
    if (selecionada !== null && palco === null) selecionada = null; // sem fichário à vista não há carta aberta
    const comEnfase = enfase !== null;
    conteudo.inert = false; // o redesenho refaz a grade; a ênfase, se aberta, a deixa inerte de novo logo abaixo
    conteudo.replaceChildren(...filhos);
    if (palco !== null) { medirCartas(); pintarCartas(); }
    if (livroNovo !== null) { if (virada !== null) animarViragem(livroNovo, virada, velhas); animarEntrada(livroNovo); }
    sincronizarEnfase(m);
    comLivroNaTela = palco !== null; sincronizarAmbiencia();
    dicas.cena(cenaDeAgora());
    if (entrada === null) conduzirRevelacao();
    if (selecionada !== null) { /* o foco fica na carta em ênfase */ }
    else if (focoDepois !== null) { focarSlot(focoDepois); focoDepois = null; }
    else if (dentro && foco !== undefined && !comEnfase) {
      // o elemento que tinha o foco pode ter sumido (a carta foi para outra página, o detalhe fechou): o foco vai para a parada do Tab da vista, não para o corpo da página
      (conteudo.querySelector<HTMLElement>(`[data-foco="${CSS.escape(foco)}"]`) ?? conteudo.querySelector<HTMLElement>('[data-slot][tabindex="0"]'))?.focus();
    }
  }

  /** Mede o palco: largura que cabe decide uma ou duas folhas; mudar o número de folhas refaz a vista (a carta aberta segue na mesma posição). */
  function observar(palco: HTMLElement): void {
    observador?.disconnect();
    if (typeof ResizeObserver === "undefined") return;
    observador = new ResizeObserver((entradas) => {
      const w = entradas[0]?.contentRect.width ?? 0;
      const h = entradas[0]?.contentRect.height ?? 0;
      if (w <= 0) return;
      const primeira = larguraDoPalco === 0;
      const mudou = Math.abs(w - larguraDoPalco) >= 1 || Math.abs(h - alturaDoPalco) >= 1; // o palco é container size e centraliza na vertical: só a altura mudar também desloca a capa
      larguraDoPalco = w; alturaDoPalco = h;
      const novas = folhasPorVista(w);
      if (novas !== folhas) {
        const primeiroVisivel = vista * folhas * POR_FOLHA;
        folhas = novas;
        vista = vistaDoItem(primeiroVisivel, folhas);
        desenhar();
      } else if (!primeira) {
        // a capa nasceu em px da janela de antes: redimensionar no meio da abertura (680 ms) a deixaria no lugar velho, então a abertura termina (a carta já está onde deve)
        if (mudou && entrada === "capa" && entradaT0 !== 0 && !fechado) pularEntrada();
        medirCartas(); pintarCartas();
      }
    });
    observador.observe(palco);
  }

  const soltarMudar = armazem.aoMudar(() => {
    const p = armazem.estado().proprio;
    const mudouProprio = p !== proprioVisto;
    if (p?.visual !== proprioVisto?.visual) visualEscolhido = null; // o app respondeu: vale o que ele diz
    proprioVisto = p;
    desenhar();
    if (mudouProprio && souEu() && pendentes === 0) void ler(); // cópias, data e ordem podem ter mudado (insígnia nova, outra escolha)
  });
  const soltarFichario = armazem.aoFichario((id) => { if (id === idDaLeitura()) void ler(); });
  const soltarLeve = armazem.aoModoLeve((_leve, som) => {
    if (som === false) { sons.calarJa(); cortarSomDaCartaJa(); }
    overlay?.definirSom(podeSoar()); // o app calou (live) ou o modo leve mudou: a revelação só toca enquanto pode // o app calou o som (a live começou): corta já, sem o fade longo
    enfase?.definirLeve(); sincronizarAmbiencia();
    raiz.classList.toggle("sem-mola", leve()); pintarNovidade();
  });
  const soltarFalhaDoLeve = armazem.aoFalharOLeve((aviso) => { nota = aviso; notaDeErro = true; anunciar(aviso); enfase?.aviso(aviso); desenhar(); }); // a opção não ficou gravada: diz o motivo e o que fazer
  let rodaEm = 0;
  raiz.addEventListener("wheel", (e) => {
    if (selecionada !== null) return; // com a carta em ênfase a roda é do zoom
    const t = Date.now();
    if (t - rodaEm < 380 || Math.abs(e.deltaY) < 4) return;
    rodaEm = t;
    irParaVista(vista + (e.deltaY > 0 ? 1 : -1));
  }, { passive: true });
  raiz.addEventListener("keydown", (e) => {
    if (e.key === "Escape" && selecionada !== null && arrasto === null && !e.defaultPrevented) { e.preventDefault(); fecharEnfase(); return; }
    // seta de lado com o foco fora das cartas (que já andam entre elas): passa a página
    if ((e.key === "ArrowLeft" || e.key === "ArrowRight") && selecionada === null && !e.defaultPrevented && !e.altKey && !e.ctrlKey && !e.metaKey && !e.shiftKey && !(e.target instanceof Element && e.target.closest("[data-slot], .fich-bolinha") !== null)) { e.preventDefault(); irParaVista(vista + (e.key === "ArrowLeft" ? -1 : 1)); return; }
    if ((e.key === "PageUp" || e.key === "PageDown") && !e.defaultPrevented && !e.altKey && !e.ctrlKey && !e.metaKey) { e.preventDefault(); irParaVista(vista + (e.key === "PageUp" ? -1 : 1)); }
  });
  desenhar();

  return {
    elemento: raiz,
    abrir,
    vestir,
    desmontar() { encerrada = true; esfriar?.(); medidaDoFechado?.disconnect(); window.clearTimeout(esperaDaMedida); fecharCamadas(); soltarVida(); abertura?.cancelar(); definirTom(1); overlay?.destruir(); overlay = null; voos.replaceChildren(); window.clearTimeout(fimDoZoom); cancelarCouro(); ziperNo?.desmontar(); ziperNo = null; dicas.desmontar(); window.cancelAnimationFrame(quadroDoAberto); molaDoAberto?.cancel(); window.removeEventListener("keydown", atalhos, true); window.removeEventListener("keydown", teclaAbreOFechado, true); window.removeEventListener("keydown", antesDoEsc, true); window.removeEventListener("keydown", escFechaOFichario); limparFechamento(); window.cancelAnimationFrame(quadroDoObjeto); molaDoObjeto?.cancel(); leituras++; observador?.disconnect(); enfase?.destruir(); enfase = null; terminarEntrada(false); terminarViragem(); fabrica.descartar(); bolsosDeMotor.encerrar(); sons.encerrar(); soltarMudar(); soltarFichario(); soltarLeve(); pararDoBotaoDeLeve?.(); pararDoBotaoDeLeve = null; soltarFalhaDoLeve(); },
    armazem,
  };
}

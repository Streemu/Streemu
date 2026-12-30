// Transmitir e "Sua transmissão" na casca (módulo `transmitir`): a escolha da fonte é a protagonista, as opções ficam ao lado nas janelas largas e o botão principal fica sempre à vista (no pé do painel de opções ou, na janela estreita, no rodapé).
// A página só desenha e pede: regras, textos e captura são do app. Desmontada a cada saída (as miniaturas não ficam na memória).
// O mesmo desenho serve de painel à direita do Início nas janelas largas (`montarPainelDeTransmitir`): o rascunho é o do módulo, então o que se escolhe num lugar aparece no outro.

import "./transmitir.css";
import { com, el } from "../dom";
import { icone } from "../icones";
import type { Motor } from "../contrato";
import type { Modulo } from "../modulo";
import { ErroDaPonte } from "../ponte";
import { botao, cartao, criarPagina, erroComTentar, esqueleto, estadoVazio, mumuDorminhoca, secao } from "./base";
import {
  BUSCA_A_PARTIR_DE, LARGURA_COM_LATERAL, criarCarregador, filtrarPessoas, inicialDe, proximoNaGrade,
  type EstadoDoTransmitir, type Fonte, type Miniatura,
} from "./transmitir.modelo";
import { COPIAR_LINK_DA_LIVE, DICA_DO_LINK, ancoraDe } from "./palco-modelo";
import type { TelaWeb } from "./tipos";
import { criarConversa, type Conversa } from "./reacoes-conversa";
import type { EstadoDasReacoes } from "./reacoes-modelo";

export interface Vista {
  abrir(): Promise<void>;
  desmontar(): void;
}

export const telaTransmitir: TelaWeb = {
  nome: "transmitir",
  politica: "desmontar",
  criar({ motor }) {
    const elemento = el("div", "tx-pagina"); // não `.pagina`: essa é a grade de colunas das Novidades
    // o pedido de "Convidados" já atendido sobrevive à desmontagem: senão a lista roubaria o foco em toda volta
    const memoria = { pedidoDeConvidados: 0 };
    let vista: Vista | null = null;
    return {
      elemento,
      async abrir() {
        vista ??= montar(elemento, motor.modulo<EstadoDoTransmitir>("transmitir"), memoria, null, motor.modulo<EstadoDasReacoes>("reacoes"));
        await vista.abrir();
      },
      desmontar() {
        vista?.desmontar();
        vista = null;
        elemento.replaceChildren();
      },
    };
  },
};

/** O que muda no painel do Início: sem cabeçalho nem "Voltar às lives", um cartão só, e o "Começar" passa pela guarda de clique da tela que o hospeda. */
interface ModoPainel { podeClicar(): boolean }

/**
 * A preparação dentro do Início. O app é avisado (`transmitir.painel`) para listar e fotografar as janelas enquanto o painel existe: abrir de novo repete o aviso (a página recarregada
 * ou a tela de volta), desmontar o retira. Com a live no ar quem cuida dela é o bloco "Sua transmissão" do Início, e o painel sai.
 */
export function montarPainelDeTransmitir(raiz: HTMLElement, motor: Motor, podeClicar: () => boolean): Vista {
  const armazem = motor.modulo<EstadoDoTransmitir>("transmitir");
  const vista = montar(raiz, armazem, { pedidoDeConvidados: 0 }, { podeClicar });
  const avisar = (aberto: boolean): Promise<unknown> => armazem.acao("painel", { aberto }).catch(() => {}); // fora da tela o app já sabe que fechou
  return {
    async abrir() {
      void avisar(true); // antes do obter: as mensagens chegam na ordem, e o app já responde com o painel aberto
      await vista.abrir();
    },
    desmontar() {
      vista.desmontar();
      void avisar(false);
    },
  };
}

interface OpcaoSegmentada { readonly valor: number; readonly rotulo: string; readonly selo?: string }

/** Um `radiogroup` de botões: setas escolhem, como o resto do sistema. Os botões são reaproveitados (o foco não se perde a cada estado). */
export function segmentado(rotulo: string, aoEscolher: (valor: number) => void) {
  const grupo = com(el("div", "segmentos tx-segmentos"), { role: "radiogroup", "aria-label": rotulo });
  const botoes = new Map<number, HTMLButtonElement>();
  const elemento = el("div", "tx-opcao", undefined, [el("span", "rotulo", rotulo), grupo]);
  const marcar = (valor: number): void => {
    for (const [v, b] of botoes) { b.setAttribute("aria-checked", String(v === valor)); b.tabIndex = v === valor ? 0 : -1; }
  };
  const escolher = (valor: number): void => { marcar(valor); aoEscolher(valor); };
  grupo.addEventListener("keydown", (e) => {
    const lista = [...botoes.values()];
    const destino = proximoNaGrade(lista.indexOf(e.target as HTMLButtonElement), e.key, lista.length, lista.length);
    if (destino === null) return;
    e.preventDefault();
    lista[destino]!.focus();
    lista[destino]!.click();
  });
  return {
    elemento,
    desenhar(opcoes: readonly OpcaoSegmentada[], atual: number): void {
      for (const opcao of opcoes) {
        if (botoes.has(opcao.valor)) continue;
        const no = com(el("button", "segmento", opcao.rotulo), { type: "button", role: "radio" });
        if (opcao.selo !== undefined) no.append(el("span", "selo suave tx-beta", opcao.selo));
        no.addEventListener("click", () => escolher(opcao.valor));
        botoes.set(opcao.valor, no);
        grupo.append(no);
      }
      marcar(atual);
    },
  };
}

/** Põe os filhos na ordem pedida mexendo só no que está fora do lugar (o foco e a rolagem ficam). */
function ordenar(pai: HTMLElement, filhos: readonly HTMLElement[]): void {
  filhos.forEach((filho, i) => { if (pai.children[i] !== filho) pai.insertBefore(filho, pai.children[i] ?? null); });
  while (pai.children.length > filhos.length) pai.lastElementChild!.remove();
}

function campoDeBusca(rotulo: string, aoMudar: () => void): HTMLInputElement {
  const campo = com(el("input", "campo tx-busca"), { type: "search", placeholder: rotulo, "aria-label": rotulo, maxlength: "40", autocomplete: "off" });
  campo.addEventListener("input", aoMudar);
  return campo;
}

const TEMPO_PARA_VER = 400; // ms entre a marca mudar e um clique valer para ela

function montar(raiz: HTMLElement, armazem: Modulo<EstadoDoTransmitir>, memoria: { pedidoDeConvidados: number }, painel: ModoPainel | null = null, reacoes: Modulo<EstadoDasReacoes> | null = null): Vista {
  let vivo = true;
  let conversa: Conversa | null = null; // spec 041: nasce na primeira vez que a live está no ar (o painel do Início não a tem)

  // ---------------------------------------------------------------- andaime

  const voltar = com(el("button", "botao grande com-icone", undefined, [icone("voltar"), el("span", "", "Voltar às lives")]), { type: "button" });
  voltar.addEventListener("click", () => void agir("voltar"));
  const pagina = painel === null ? criarPagina({ titulo: "Transmitir", icone: "transmitir", acoes: [voltar], comLateral: true }) : null;
  const rolagem = el("div", "tx-rolagem"); // só no painel: as fontes e as escolhas rolam, o botão fica
  // o que se desenha: a página inteira, ou o cartão do painel (título, miolo que rola e o botão no pé)
  const elemento = pagina?.elemento ?? com(el("section", "pg-cartao tx-painel", undefined, [el("h2", "t-secao", undefined, [icone("transmitir", 20), el("span", "", "Transmitir")]), rolagem]), { "aria-label": "Transmitir" });
  elemento.classList.add("tx");
  const corpo = pagina?.corpo ?? rolagem;
  const lateral = pagina?.lateral ?? null;
  const colunas = pagina?.corpo.parentElement ?? null;
  const titulo = pagina?.elemento.querySelector<HTMLElement>(".pg-titulo") ?? null;
  const area = pagina?.elemento.querySelector<HTMLElement>(".pg-area") ?? rolagem;

  const recusa = com(el("p", "tx-recusa"), { role: "alert" }); // no rodapé da preparação
  const recusaNoAr = com(el("p", "tx-recusa"), { role: "alert" }); // no painel da live, que não tem rodapé
  const falha = com(el("p", "tx-falha"), { role: "alert" });
  const progresso = com(el("p", "tx-progresso"), { "aria-live": "polite" });
  let marcada: string | null = null, vistaNoAperto: string | null = null;
  let anterior: string | null = null, trocouEm = -Infinity; // o app trocou a marcada sozinho
  /** A fonte que a pessoa tem em mente: a que acabou de mudar debaixo do mouse ainda não foi vista, e mandar a anterior faz o app pedir para conferir. */
  const aVista = (): string | null => performance.now() - trocouEm < TEMPO_PARA_VER ? anterior : marcada;
  const comecar = botao("Começar a transmitir", () => {
    if (painel !== null && !painel.podeClicar()) return; // a guarda do Início: o clique que chega logo depois de a tela mudar era para o que estava ali
    comecar.disabled = true; // o app confirma em seguida; a resposta visual é no mesmo quadro
    comecar.textContent = "Preparando…";
    const fonte = vistaNoAperto ?? aVista();
    vistaNoAperto = null;
    void agir("comecar", { modo: armazem.estado?.modo ?? "preparar", ...(fonte === null ? {} : { fonte }) }); // o modo que o botão mostrava: se a live caiu nesse meio-tempo, o app recusa
  }, "primario");
  comecar.classList.add("tx-comecar");
  // `marcada` é a fonte à vista; `vistaNoAperto`, a que a pessoa via ao apertar: o aperto que traz o app de volta refaz a escolha automática, e ela pode mudar antes de o botão ser solto
  comecar.addEventListener("pointerdown", () => { vistaNoAperto = aVista(); });
  // arrastou para fora ou desistiu: o próximo Enter vale pelo que está à vista. No toque o pointerleave vem ao soltar o dedo, antes do click e já sem botão apertado: esse não conta
  comecar.addEventListener("pointerleave", (e) => { if (e.buttons !== 0) vistaNoAperto = null; });
  for (const fim of ["pointercancel", "keydown"]) comecar.addEventListener(fim, () => { vistaNoAperto = null; });
  const rodape = el("div", "tx-rodape", undefined, [el("div", "tx-rodape-linha", undefined, [el("div", "tx-mensagens", undefined, [falha, recusa, progresso]), comecar])]);
  elemento.append(rodape);

  /** Na preparação em tela larga o botão principal (com o andamento e a falha) fica no pé do painel de opções; abaixo disso, no rodapé. */
  function posicionarRodape(): void {
    if (painel !== null) { rodape.classList.add("tx-pe"); return; } // no painel o botão é sempre o pé do cartão
    const largo = modoMontado === "preparo" && elemento.clientWidth >= LARGURA_COM_LATERAL;
    const destino = largo ? opcoes : elemento;
    rodape.classList.toggle("tx-pe", largo);
    if (rodape.parentElement === destino) return;
    const foco = rodape.contains(document.activeElement) ? document.activeElement as HTMLElement : null;
    destino.append(rodape);
    foco?.focus();
  }
  const aoRedimensionar = typeof ResizeObserver === "undefined" ? null : new ResizeObserver(() => posicionarRodape());
  if (painel === null) aoRedimensionar?.observe(elemento);

  // ---------------------------------------------------------------- oferta de 30 FPS

  const ofertaTitulo = el("h2", "t-secao tx-oferta-titulo", "");
  const ofertaTexto = el("p", "tx-oferta-texto", "");
  const ofertaAceitar = botao("Usar 30 FPS", () => void agir("sugestao", { aceitar: true }), "suave");
  const ofertaRecusar = botao("Agora não", () => void agir("sugestao", { aceitar: false }));
  const oferta = com(el("section", "aviso-ambar tx-oferta", undefined, [ofertaTitulo, ofertaTexto, el("div", "tx-botoes", undefined, [ofertaAceitar, ofertaRecusar])]), { "aria-live": "polite" });

  // ---------------------------------------------------------------- fontes

  const grade = com(el("div", "tx-grade"), { role: "radiogroup", "aria-label": "O que mostrar" });
  const vazio = el("div", "tx-vazio"); // o vazio de sempre; a Mumu só é montada quando não há o que mostrar
  const carregando = el("div", "tx-carregando");
  const fontes = painel === null ? secao("O que mostrar", [carregando, grade, vazio])
    : el("div", "tx-fontes", undefined, [el("span", "rotulo", "O que mostrar"), carregando, grade, vazio]); // no painel o título da seção é "Transmitir": este é um rótulo como os outros
  let esperaDoEsqueleto: ReturnType<typeof setTimeout> | null = null;

  interface Cartao { readonly no: HTMLButtonElement; readonly imagem: HTMLImageElement; readonly nome: HTMLElement; tipo: string }
  const cartoes = new Map<string, Cartao>();
  const imagens = new Map<string, HTMLImageElement>();

  const carregador = criarCarregador(
    (id, versao) => armazem.acao<Miniatura>("miniatura", { id, versao }),
    (id, dados) => {
      const imagem = imagens.get(id);
      if (imagem === undefined) return;
      if (dados === null) {
        if (imagem === imagemNoAr) { imagem.removeAttribute("src"); imagem.hidden = true; } // sem miniatura da live: fica o ícone, não a imagem da anterior
        return;
      }
      imagem.src = dados;
      imagem.hidden = false;
    },
  );
  const observador = typeof IntersectionObserver === "undefined" ? null : new IntersectionObserver((entradas) => {
    for (const e of entradas) carregador.visivel((e.target as HTMLElement).dataset["fonte"]!, e.isIntersecting);
  }, { root: area, rootMargin: "120px" });
  const observar = (id: string, no: HTMLElement): void => {
    no.dataset["fonte"] = id;
    if (observador === null) carregador.visivel(id, true);
    else observador.observe(no);
  };

  const novaImagem = (): HTMLImageElement => {
    const imagem = com(el("img", "tx-imagem"), { alt: "", decoding: "async", loading: "lazy" });
    imagem.hidden = true;
    return imagem;
  };

  function criarCartao(fonte: Fonte): Cartao {
    const imagem = novaImagem();
    const nome = el("span", "tx-nome", "");
    const no = com(el("button", "tx-fonte", undefined, [
      el("span", "tx-quadro", undefined, [icone(fonte.tipo === "tela" ? "monitor" : "janela", 32), imagem]),
      el("span", "tx-legenda", undefined, [icone(fonte.tipo === "tela" ? "monitor" : "janela", 16), nome]),
      el("span", "tx-marca", undefined, [icone("ok", 14)]),
    ]), { type: "button", role: "radio" });
    no.addEventListener("click", () => escolherFonte(fonte.id));
    imagens.set(fonte.id, imagem);
    observar(fonte.id, no);
    return { no, imagem, nome, tipo: fonte.tipo };
  }

  function marcarFonte(selecionada: string | null): void {
    marcada = selecionada;
    let foco: HTMLButtonElement | null = null;
    for (const [id, c] of cartoes) {
      c.no.setAttribute("aria-checked", String(id === selecionada));
      c.no.tabIndex = -1;
      if (id === selecionada) foco = c.no;
    }
    foco ??= grade.querySelector<HTMLButtonElement>(".tx-fonte");
    if (foco !== null) foco.tabIndex = 0;
  }

  function escolherFonte(id: string): void {
    marcarFonte(id);
    comecar.disabled = false;
    void agir("selecionar", { id });
  }

  grade.addEventListener("keydown", (e) => {
    const lista = [...grade.querySelectorAll<HTMLButtonElement>(".tx-fonte")];
    const indice = lista.indexOf(e.target as HTMLButtonElement);
    if (indice < 0) return;
    const colunasDaGrade = lista.filter((n) => n.offsetTop === lista[0]!.offsetTop).length;
    const destino = proximoNaGrade(indice, e.key, lista.length, colunasDaGrade);
    if (destino === null) return;
    e.preventDefault();
    lista[destino]!.focus();
    lista[destino]!.click();
  });

  function desenharFontes(estado: EstadoDoTransmitir): void {
    const f = estado.fontes!;
    if (f.carregando && cartoes.size === 0) {
      esperaDoEsqueleto ??= setTimeout(() => { if (vivo) carregando.replaceChildren(esqueleto(4)); }, 150);
    } else {
      if (esperaDoEsqueleto !== null) clearTimeout(esperaDoEsqueleto);
      esperaDoEsqueleto = null;
      carregando.replaceChildren();
    }
    const presentes = new Set(f.itens.map((i) => i.id));
    for (const [id, c] of cartoes) {
      if (presentes.has(id)) continue;
      observador?.unobserve(c.no);
      c.imagem.removeAttribute("src");
      cartoes.delete(id);
      imagens.delete(id);
      carregador.esquecer(id);
    }
    ordenar(grade, f.itens.map((fonte) => {
      let c = cartoes.get(fonte.id);
      if (c === undefined) cartoes.set(fonte.id, (c = criarCartao(fonte)));
      if (c.nome.textContent !== fonte.nome) {
        c.nome.textContent = fonte.nome;
        c.no.setAttribute("aria-label", fonte.nome);
        c.no.title = fonte.nome;
      }
      carregador.querer(fonte.id, f.geracao);
      return c.no;
    }));
    if (marcada !== null && f.selecionada !== marcada) { anterior = marcada; trocouEm = performance.now(); }
    marcarFonte(f.selecionada);
    vazio.hidden = f.carregando || f.itens.length > 0;
    if (!vazio.hidden) {
      if (vazio.childElementCount === 0) vazio.append(estadoVazio({ frase: f.vazio, ...(painel === null ? { ilustracao: mumuDorminhoca("pg-mumu") } : {}) })); // no Início a Mumu é a das lives: uma por tela
      const frase = vazio.querySelector<HTMLElement>(".pg-vazio-frase")!;
      if (frase.textContent !== f.vazio) frase.textContent = f.vazio;
    }
  }

  // ---------------------------------------------------------------- opções

  const qualidade = segmentado("Qualidade", (altura) => void agir("qualidade", { altura }));
  const quadros = segmentado("FPS", (fps) => void agir("fps", { fps }));
  const som = segmentado("Som", (valor) => void agir("som", { som: valor }));
  som.elemento.classList.add("tx-som");
  const privacidade = segmentado("Privacidade", (valor) => void agir("privada", { ligada: valor === 1 }));

  const buscaDeAmigos = campoDeBusca("Buscar amigo", () => { if (armazem.estado) desenharAmigos(armazem.estado); });
  const contagem = el("p", "t-apoio tx-contagem", "");
  const amigos = el("ul", "tx-pessoas");
  const semAmigos = el("p", "t-apoio", "");
  const linhasDeAmigos = new Map<string, { li: HTMLLIElement; caixa: HTMLInputElement; nome: HTMLElement }>();
  const convites = el("div", "tx-convites", undefined, [buscaDeAmigos, contagem, amigos, semAmigos]);

  function desenharAmigos(estado: EstadoDoTransmitir): void {
    const p = estado.privacidade;
    convites.hidden = !p?.privada;
    if (!p) return;
    buscaDeAmigos.hidden = p.amigos.length <= BUSCA_A_PARTIR_DE;
    semAmigos.textContent = p.vazio;
    semAmigos.hidden = p.amigos.length > 0;
    const marcados = p.amigos.filter((a) => a.marcado).length;
    contagem.textContent = `${marcados} de ${p.maximo} convidados`;
    contagem.hidden = p.amigos.length === 0;
    const presentes = new Set(p.amigos.map((a) => a.id));
    for (const id of linhasDeAmigos.keys()) if (!presentes.has(id)) linhasDeAmigos.delete(id);
    const visiveis = filtrarPessoas(p.amigos, buscaDeAmigos.hidden ? "" : buscaDeAmigos.value);
    ordenar(amigos, visiveis.map((amigo) => {
      let linha = linhasDeAmigos.get(amigo.id);
      if (linha === undefined) {
        const caixa = com(el("input", "tx-caixa"), { type: "checkbox" });
        const nome = el("span", "tx-pessoa-nome", "");
        caixa.addEventListener("change", () => void agir("convidado", { id: amigo.id, marcado: caixa.checked }));
        linha = { li: el("li", "tx-pessoa", undefined, [el("label", "tx-rotulo-caixa", undefined, [caixa, nome])]), caixa, nome };
        linhasDeAmigos.set(amigo.id, linha);
      }
      linha.caixa.checked = amigo.marcado;
      linha.nome.textContent = amigo.nome;
      return linha.li;
    }));
  }

  const listaAvancados = el("div", "tx-avancados-lista");
  const avancados = el("details", "tx-avancados", undefined, [el("summary", "", "Avançados"), listaAvancados]);
  const interruptores = new Map<string, HTMLButtonElement>();

  function desenharAvancados(estado: EstadoDoTransmitir): void {
    for (const opcao of estado.avancados ?? []) {
      let chave = interruptores.get(opcao.id);
      if (chave === undefined) {
        const no = com(el("button", "interruptor"), { type: "button", role: "switch", "aria-label": opcao.rotulo });
        no.addEventListener("click", () => {
          const ligado = no.getAttribute("aria-checked") !== "true";
          no.setAttribute("aria-checked", String(ligado));
          void agir("avancado", { opcao: opcao.id, ligado });
        });
        listaAvancados.append(el("div", "tx-avancado", undefined, [
          el("div", "linha-opcao", undefined, [el("span", "", opcao.rotulo), no]),
          el("p", "t-nota", opcao.nota),
        ]));
        interruptores.set(opcao.id, no);
        chave = no;
      }
      chave.setAttribute("aria-checked", String(opcao.ligado));
    }
  }

  // as escolhas num bloco à parte do botão: travá-las durante a preparação não trava o andamento e a falha
  const escolhas = el("div", "tx-escolhas", undefined, [qualidade.elemento, quadros.elemento, som.elemento, privacidade.elemento, convites, avancados]);
  const opcoes = painel === null ? cartao([escolhas], "tx-opcoes") : el("div", "tx-opcoes", undefined, [escolhas]);

  // ---------------------------------------------------------------- sua transmissão

  const imagemNoAr = novaImagem();
  const iconeNoAr = el("span", "tx-quadro-icone");
  const quadroNoAr = el("div", "tx-quadro tx-quadro-no-ar", undefined, [iconeNoAr, imagemNoAr]);
  const jogo = el("h2", "tx-jogo", "");
  const detalhe = el("p", "t-apoio", "");
  const quem = com(el("ul", "tx-quem"), { "aria-label": "Quem está assistindo" });
  const resumo = com(el("p", "tx-resumo"), { "aria-live": "polite" });
  const previa = botao("Ver sua prévia", () => void agir("previa"), "suave");
  const copiarLink = com(botao(COPIAR_LINK_DA_LIVE, () => void agir("copiarLink", ancoraDe(copiarLink))), { title: DICA_DO_LINK });
  const trocar = botao("Trocar fonte ou qualidade", () => void agir("trocar"));
  const encerrar = botao("Encerrar transmissão", () => void agir("encerrar"), "perigo");
  const noAr = cartao([
    quadroNoAr,
    el("div", "tx-no-ar-texto", undefined, [el("span", "selo ao-vivo", "AO VIVO"), jogo, detalhe, resumo, quem, el("div", "tx-botoes", undefined, [previa, copiarLink, trocar, encerrar])]),
  ], "tx-no-ar");

  const buscaDeConvidados = campoDeBusca("Buscar pessoa", () => { if (armazem.estado) desenharConvidados(armazem.estado); });
  const naSala = el("p", "t-apoio", "");
  const listaConvidados = el("ul", "tx-pessoas");
  const semConvidados = el("p", "t-apoio", "");
  const painelDeConvidados = secao("Convidados", [naSala, buscaDeConvidados, listaConvidados, semConvidados]);
  painelDeConvidados.tabIndex = -1;
  const linhasDeConvidados = new Map<string, { li: HTMLLIElement; nome: HTMLElement; acao: HTMLButtonElement; convidada: boolean }>();

  function desenharConvidados(estado: EstadoDoTransmitir): void {
    const c = estado.live?.convidados;
    if (!c) return;
    naSala.textContent = c.resumo;
    buscaDeConvidados.hidden = c.pessoas.length <= BUSCA_A_PARTIR_DE;
    semConvidados.textContent = c.vazio;
    semConvidados.hidden = c.pessoas.length > 0;
    const presentes = new Set(c.pessoas.map((p) => p.id));
    for (const id of linhasDeConvidados.keys()) if (!presentes.has(id)) linhasDeConvidados.delete(id);
    ordenar(listaConvidados, filtrarPessoas(c.pessoas, buscaDeConvidados.hidden ? "" : buscaDeConvidados.value).map((pessoa) => {
      let linha = linhasDeConvidados.get(pessoa.id);
      if (linha === undefined) {
        const nome = el("span", "tx-pessoa-nome", "");
        const acao = com(el("button", "botao"), { type: "button" });
        const foto = com(el("span", "avatar", inicialDe(pessoa.nome)), { "aria-hidden": "true" });
        const nova = { li: el("li", "tx-pessoa", undefined, [foto, nome, acao]), nome, acao, convidada: pessoa.convidada };
        acao.addEventListener("click", () => {
          acao.disabled = true;
          void agir(nova.convidada ? "remover" : "convidar", { id: pessoa.id }).finally(() => { acao.disabled = false; });
        });
        linhasDeConvidados.set(pessoa.id, (linha = nova));
      }
      linha.convidada = pessoa.convidada;
      linha.nome.textContent = pessoa.nome;
      linha.li.setAttribute("aria-label", `${pessoa.nome}, ${pessoa.convidada ? "convidado" : "não convidado"}`);
      linha.li.classList.toggle("tx-convidada", pessoa.convidada);
      linha.acao.textContent = pessoa.convidada ? "Remover" : "Convidar";
      linha.acao.setAttribute("aria-label", `${linha.acao.textContent} ${pessoa.nome}`);
      return linha.li;
    }));
  }

  function desenharNoAr(estado: EstadoDoTransmitir): void {
    const live = estado.live!;
    jogo.textContent = live.jogo;
    detalhe.textContent = live.privada ? `${live.qualidade} · só convidados` : live.qualidade;
    resumo.textContent = live.resumo;
    previa.textContent = live.previa;
    copiarLink.hidden = !live.linkDaLive;
    // refeita só quando muda: a foto não volta a ser decodificada a cada aviso
    const chaveDeQuem = JSON.stringify(live.quem);
    if (chaveDeQuem !== quemMostrado) {
      quemMostrado = chaveDeQuem;
      quem.replaceChildren(...live.quem.map((p) => el("li", "tx-espectador", undefined, [
        p.foto === null ? el("span", "avatar", inicialDe(p.nome)) : com(el("img", "avatar"), { src: p.foto, alt: "", decoding: "async" }),
        el("span", "", p.nome),
      ])));
    }
    quem.hidden = live.quem.length === 0;
    quadroNoAr.hidden = live.fonte === null;
    if (live.fonte !== null) {
      iconeNoAr.replaceChildren(icone(live.fonte.tipo === "tela" ? "monitor" : "janela", 32));
      if (!imagens.has(live.fonte.id)) { imagens.set(live.fonte.id, imagemNoAr); observar(live.fonte.id, quadroNoAr); }
      carregador.querer(live.fonte.id, live.versao);
    }
  }

  // ---------------------------------------------------------------- estado

  let modoMontado = "";
  let quemMostrado = "";

  function desenhar(estado: EstadoDoTransmitir): void {
    if (!vivo) return;
    const noArAgora = estado.modo === "minhaLive";
    if (noArAgora && painel !== null) return; // o Início mostra "Sua transmissão" e tira o painel; até lá fica o último preparo
    const chave = noArAgora ? `live:${estado.live?.convidados != null}` : "preparo";
    if (chave !== modoMontado) {
      modoMontado = chave;
      if (lateral === null) corpo.replaceChildren(fontes, opcoes);
      else {
        if (noArAgora && conversa === null && reacoes !== null) { conversa = criarConversa(reacoes); void conversa.abrir(); }
        corpo.replaceChildren(oferta, ...(noArAgora ? [noAr, ...(conversa === null ? [] : [conversa.elemento])] : [fontes]));
        lateral.replaceChildren(...(noArAgora ? (estado.live?.convidados != null ? [painelDeConvidados] : []) : [opcoes]));
        colunas!.classList.toggle("com-lateral", lateral.childElementCount > 0);
        lateral.hidden = lateral.childElementCount === 0;
      }
      rodape.hidden = noArAgora;
      elemento.classList.toggle("tx-ao-vivo", noArAgora);
      posicionarRodape();
    }
    if (titulo !== null && titulo.textContent !== estado.titulo) titulo.textContent = estado.titulo;

    oferta.hidden = estado.sugestao === null;
    if (estado.sugestao !== null) {
      ofertaTitulo.textContent = estado.sugestao.titulo;
      ofertaTexto.textContent = estado.sugestao.texto;
      ofertaAceitar.textContent = estado.sugestao.aceitar;
      ofertaRecusar.textContent = estado.sugestao.recusar;
    }

    if (noArAgora) {
      desenharNoAr(estado);
      desenharConvidados(estado);
      if (estado.pedidoDeConvidados > memoria.pedidoDeConvidados && estado.live?.convidados != null) {
        memoria.pedidoDeConvidados = estado.pedidoDeConvidados;
        painelDeConvidados.scrollIntoView({ block: "start" });
        (buscaDeConvidados.hidden ? painelDeConvidados : buscaDeConvidados).focus();
      }
    } else {
      desenharFontes(estado);
      const o = estado.opcoes!;
      qualidade.desenhar(o.alturas, o.altura);
      quadros.desenhar(o.quadros.map((q) => ({ valor: q.valor, rotulo: String(q.valor), ...(q.beta ? { selo: "BETA" } : {}) })), o.fps);
      som.desenhar(o.sons, o.som);
      privacidade.elemento.hidden = !estado.privacidade;
      if (estado.privacidade) privacidade.desenhar([{ valor: 0, rotulo: "Aberta ao grupo" }, { valor: 1, rotulo: "Só convidados" }], estado.privacidade.privada ? 1 : 0);
      desenharAmigos(estado);
      desenharAvancados(estado);
      // ocupado: nada de mexer na escolha no meio da preparação (o andamento, no pé do painel, continua legível)
      corpo.inert = estado.ocupado;
      escolhas.inert = estado.ocupado;
      voltar.disabled = estado.ocupado;
      comecar.textContent = estado.botao;
      comecar.disabled = !estado.podeComecar;
      falha.textContent = estado.falha ?? "";
      falha.hidden = estado.falha === null;
      progresso.textContent = estado.progresso;
      progresso.hidden = estado.progresso === "";
    }
    if (noArAgora) { corpo.inert = false; escolhas.inert = false; voltar.disabled = false; }
  }

  async function agir(nome: string, dados: object = {}): Promise<void> {
    recusa.hidden = true;
    recusaNoAr.hidden = true;
    try { await armazem.acao(nome, dados); }
    catch (e) {
      if (!vivo) return;
      const onde = rodape.hidden ? recusaNoAr : recusa;
      onde.textContent = e instanceof ErroDaPonte ? e.frase : "Não consegui falar com o app. Saia e volte para esta tela; se continuar, reabra o Streemu.";
      onde.hidden = false;
      if (armazem.estado) desenhar(armazem.estado); // desfaz o que a página tinha adiantado
    }
  }

  noAr.append(recusaNoAr);
  recusa.hidden = true;
  recusaNoAr.hidden = true;
  falha.hidden = true;
  progresso.hidden = true;
  oferta.hidden = true;
  rodape.hidden = true;
  raiz.replaceChildren(elemento);

  const soltar = armazem.aoMudar(desenhar);

  return {
    async abrir() {
      try {
        const estado = await armazem.obter();
        desenhar(estado);
      } catch (e) {
        if (!vivo) return;
        modoMontado = "";
        rodape.hidden = true;
        posicionarRodape();
        lateral?.replaceChildren(); // o erro é a tela inteira: nada das opções de uma leitura anterior
        if (lateral !== null) lateral.hidden = true;
        colunas?.classList.remove("com-lateral");
        corpo.replaceChildren(erroComTentar(e, () => void this.abrir(), { telaInteira: painel === null }));
      }
    },
    desmontar() {
      vivo = false;
      soltar();
      conversa?.desmontar();
      if (esperaDoEsqueleto !== null) clearTimeout(esperaDoEsqueleto);
      observador?.disconnect();
      aoRedimensionar?.disconnect();
      carregador.limpar();
      for (const imagem of imagens.values()) imagem.removeAttribute("src");
      imagens.clear();
      cartoes.clear();
    },
  };
}

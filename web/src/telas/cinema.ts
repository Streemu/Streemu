// O Cinema na casca (módulo `cinema`): a lista, a entrada e a sessão. A página só desenha e pede; o vídeo é um painel nativo que o app põe por cima do "buraco" medido aqui (`cinema.area`).
// Nada de HTML por cima do vídeo: os controles sobre ele são os do mpv.

import "./cinema.css";
import { com, el } from "../dom";
import { icone } from "../icones";
import type { Modulo } from "../modulo";
import { ErroDaPonte } from "../ponte";
import { mandarSoltos } from "./arquivos-modelo";
import { botao, cartao, criarPagina, erroComTentar, esqueleto, estadoVazio, mumuDorminhoca, rodapeComMumu } from "./base";
import {
  SEM_AREA, criarImagens, destinoDoSolto, medirArea, mesmaArea, painelDepoisDaFila, quantasPessoas, teclaDoCinema, textoDoProgresso,
  type Area, type CartaoDoCinema, type FilaVista, type EstadoDoCinema, type OpcaoDoCinema, type PessoaDoCinema, type SessaoDoCinema,
} from "./cinema-modelo";
import { inicialDe } from "./transmitir.modelo";
import type { TelaWeb } from "./tipos";

interface Vista { abrir(): Promise<void>; sair(): void }

export const telaCinema: TelaWeb = {
  nome: "cinema",
  politica: "manter",
  criar({ motor }) {
    const elemento = el("div", "cn-raiz");
    let vista: Vista | null = null;
    return {
      elemento,
      async abrir() {
        vista ??= montar(elemento, motor.modulo<EstadoDoCinema>("cinema"));
        await vista.abrir();
      },
      sair() { vista?.sair(); },
    };
  },
};

/** Põe os filhos na ordem pedida mexendo só no que está fora do lugar (o foco e a rolagem ficam). */
function ordenar(pai: HTMLElement, filhos: readonly HTMLElement[]): void {
  filhos.forEach((filho, i) => { if (pai.children[i] !== filho) pai.insertBefore(filho, pai.children[i] ?? null); });
  while (pai.children.length > filhos.length) pai.lastElementChild!.remove();
}

/** Reaproveita o nó de cada chave; quem saiu é solto. */
function porChave<N>(mapa: Map<string, N>, chaves: readonly string[], criar: (chave: string) => N): N[] {
  for (const chave of [...mapa.keys()]) if (!chaves.includes(chave)) mapa.delete(chave);
  return chaves.map((chave) => {
    let no = mapa.get(chave);
    if (no === undefined) mapa.set(chave, (no = criar(chave)));
    return no;
  });
}

const escrever = (no: HTMLElement, texto: string): void => { if (no.textContent !== texto) no.textContent = texto; };

function montar(raiz: HTMLElement, armazem: Modulo<EstadoDoCinema>): Vista {
  let aVista = false;
  let painelAberto = true;
  let filaVista: FilaVista | null = null;
  let confirmarSaida = 0;

  // ---------------------------------------------------------------- pedidos

  const recusa = com(el("p", "cn-recusa"), { role: "alert" });
  async function agir(acao: string, dados: object = {}): Promise<void> {
    escrever(recusa, "");
    try {
      await armazem.acao(acao, dados);
    } catch (e) {
      escrever(recusa, e instanceof ErroDaPonte ? e.frase : "Não consegui falar com o app. Tente de novo.");
      if (armazem.estado !== undefined) desenhar(armazem.estado); // devolve o que o clique adiantou na tela
    }
  }
  const naSessao = (acao: string, dados: object = {}): void => {
    const id = armazem.estado?.sessao?.id;
    if (id !== undefined) void agir(acao, { sessao: id, ...dados });
  };

  // ---------------------------------------------------------------- imagens (capa e fotos), pedidas uma vez por chave

  const imagem = criarImagens((chave) => armazem.acao<{ imagem: string | null }>("imagem", { chave }).then((r) => r.imagem));
  /** Um quadro que mostra a inicial (ou o ícone) até a imagem da chave chegar. */
  function figura(classe: string, chave: string | null, reserva: Node | string): HTMLElement {
    const no = com(el("span", classe), { "aria-hidden": "true" });
    no.dataset["chave"] = chave ?? "";
    no.append(reserva);
    if (chave !== null) void imagem(chave).then((url) => {
      if (url !== null && no.dataset["chave"] === chave) no.replaceChildren(com(el("img", ""), { src: url, alt: "" }));
    });
    return no;
  }
  const avatar = (p: PessoaDoCinema): HTMLElement => com(figura("cn-avatar", p.foto, inicialDe(p.nome)), { title: p.nome });

  // ---------------------------------------------------------------- lista

  const criar = botao("Criar sessão", () => void agir("criar"), "primario");
  const retomar = botao("Voltar à sessão", () => void agir("retomar"), "suave");
  const lista = criarPagina({ titulo: "Cinema", icone: "cinema", acoes: [retomar, criar] });
  lista.elemento.classList.add("cn-lista");
  const avisoLista = com(el("p", "cn-aviso"), { role: "status" });
  const cartoes = el("div", "cn-grade");
  const vazio = estadoVazio({
    frase: "Nenhum filme aberto agora. Crie uma sessão e chame a turma.",
    ilustracao: mumuDorminhoca("cn-mumu"),
  });
  lista.corpo.append(avisoLista, vazio, cartoes);
  const rodapeDaLista = rodapeComMumu(); // poucas sessões e nenhum filme tocando: a Mumu espia do pé da tela
  rodapeDaLista.hidden = true;
  lista.area.append(rodapeDaLista);
  const nosDosCartoes = new Map<string, HTMLElement>();

  /** A capa sem pôster é um ingresso. */
  const ingresso = (): HTMLElement => el("span", "cn-ingresso", undefined, [icone("cinema")]);
  const tocando = (estado: string): boolean => estado === "Em reprodução"; // o texto do app (CinemaStatus.cs)

  function cartaoDaSessao(c: CartaoDoCinema, no: HTMLElement): void {
    const assinatura = JSON.stringify(c);
    if (no.dataset["assinatura"] === assinatura) return;
    const tinhaFoco = no.contains(document.activeElement);
    no.dataset["assinatura"] = assinatura;
    const entrar = botao("Entrar", () => void agir("entrar", { id: c.id }), "primario");
    entrar.setAttribute("aria-label", `Entrar em ${c.nome}, com ${c.anfitriao}`);
    no.replaceChildren(
      el("div", "cn-capa-caixa", undefined, [figura("cn-capa", c.capa, ingresso()), ...(tocando(c.estado) ? [el("span", "selo suave cn-selo", "Passando agora")] : [])]),
      el("h2", "cn-nome", c.nome),
      el("p", "cn-dono", [`Com ${c.anfitriao}`, c.estado, quantasPessoas(c.pessoas)].filter((t) => t !== "").join(" · ")),
      el("div", "cn-rodape-cartao", undefined, [el("div", "cn-avatares", undefined, c.quem.map(avatar)), entrar]),
    );
    if (tinhaFoco) entrar.focus();
  }

  // ---------------------------------------------------------------- entrada

  const voltar = com(el("button", "botao grande com-icone", undefined, [icone("voltar"), el("span", "", "Voltar ao Cinema")]), { type: "button" });
  voltar.addEventListener("click", () => void agir("voltar"));
  const entrada = criarPagina({ titulo: "Entrar na sessão", icone: "cinema", acoes: [voltar] });
  entrada.elemento.classList.add("cn-entrada");
  const tituloDaEntrada = entrada.elemento.querySelector<HTMLElement>(".pg-titulo")!;
  const avisoEntrada = com(el("p", "cn-aviso"), { role: "status" });
  const capaDaEntrada = el("div", "cn-capa-grande");
  const pergunta = el("h2", "t-secao");
  const opcoes = el("div", "cn-opcoes");
  const progresso = com(el("progress", "cn-progresso"), { max: "100", "aria-label": "Download do filme" });
  const textoDoDownload = com(el("p", "cn-suave"), { "aria-live": "off" });
  const rodapeDaEntrada = el("p", "cn-suave");
  entrada.corpo.append(avisoEntrada, el("div", "cn-entrada-colunas", undefined, [capaDaEntrada, cartao([pergunta, opcoes, progresso, textoDoDownload, rodapeDaEntrada])]));
  const nosDasOpcoes = new Map<string, { no: HTMLElement; titulo: HTMLElement; detalhe: HTMLElement; botao: HTMLButtonElement }>();

  function opcaoDaEntrada(codigo: string): { no: HTMLElement; titulo: HTMLElement; detalhe: HTMLElement; botao: HTMLButtonElement } {
    const titulo = el("h3", "cn-opcao-titulo"), detalhe = el("p", "cn-suave");
    const acionar = botao("", () => {
      const e = armazem.estado?.entrada;
      if (e === null || e === undefined) return;
      acionar.disabled = true; // o app confirma em seguida: o clique duplo não pede duas vezes
      const acao = codigo === "assistir" ? "assistir" : codigo === "tenho" || e.tipo === "criar" ? "escolher" : e.tipo === "baixando" ? "parar" : "baixar";
      void agir(acao, { id: e.id }).finally(() => { if (armazem.estado !== undefined) desenhar(armazem.estado); });
    });
    return { no: el("div", "cn-opcao", undefined, [el("div", "cn-opcao-texto", undefined, [titulo, detalhe]), acionar]), titulo, detalhe, botao: acionar };
  }

  function desenharOpcao(o: OpcaoDoCinema, no: ReturnType<typeof opcaoDaEntrada>): void {
    escrever(no.titulo, o.titulo);
    escrever(no.detalhe, o.detalhe);
    escrever(no.botao, o.rotulo);
    no.botao.disabled = !o.habilitado;
    no.botao.className = o.primario ? "botao grande primario" : "botao grande suave";
    no.botao.setAttribute("aria-label", `${o.rotulo}: ${o.titulo}`);
  }

  // ---------------------------------------------------------------- sessão

  const tituloDaSessao = el("h1", "cn-titulo");
  const donoDaSessao = el("p", "cn-suave");
  const paraOCatalogo = botao("Voltar ao Cinema", () => void agir("voltar"));
  const alternarPainel = botao("Painel", () => { painelAberto = !painelAberto; if (armazem.estado !== undefined) desenhar(armazem.estado); });
  const telaCheia = botao("Tela cheia", () => naSessao("telaCheia"));
  const sairDaSessao = botao("Sair", () => {
    if (confirmarSaida !== 0) { clearTimeout(confirmarSaida); desarmarSaida(); naSessao("sair"); return; }
    // sair encerra o filme (e a sala, para quem é o anfitrião): o segundo clique confirma, sem caixa por cima do vídeo
    escrever(sairDaSessao, "Sair mesmo?");
    confirmarSaida = window.setTimeout(desarmarSaida, 4000);
  });
  function desarmarSaida(): void { confirmarSaida = 0; escrever(sairDaSessao, "Sair"); }
  const barra = el("header", "cn-barra", undefined, [
    el("div", "cn-titulos", undefined, [tituloDaSessao, donoDaSessao]),
    el("div", "cn-acoes", undefined, [paraOCatalogo, alternarPainel, telaCheia, sairDaSessao]),
  ]);
  const buraco = com(el("div", "cn-buraco"), { "aria-label": "Vídeo", role: "img" });
  const linha = com(el("p", "cn-linha"), { role: "status" });

  const tocar = botao("Tocar", () => naSessao("tocar"), "primario");
  const voltar10 = botao("−10 s", () => naSessao("pular", { segundos: -10 }));
  const avancar10 = botao("+10 s", () => naSessao("pular", { segundos: 10 }));
  const tempo = el("span", "cn-suave");
  const controles = el("div", "cn-controles", undefined, [tocar, voltar10, avancar10, tempo]);

  function caixa(rotulo: string, aoMudar: (ligado: boolean) => void, dica: string) {
    const marca = com(el("input", "cn-caixa"), { type: "checkbox" });
    marca.addEventListener("change", () => aoMudar(marca.checked));
    return { marca, no: com(el("label", "cn-escolha", undefined, [marca, el("span", "", rotulo)]), { title: dica }) };
  }
  const todos = caixa("Todos controlam", (ligado) => naSessao("todos", { ligado }), "Quem está junto também pode pausar e pular.");
  const transmitir = caixa("Transmitir para quem não tem o arquivo", (ligado) => naSessao("transmitir", { ligado }), "Quem não tem o arquivo assiste sem baixar, em qualidade menor.");
  const esperar = caixa("Esperar todos", (ligado) => naSessao("esperar", { ligado }), "O filme começa quando todos estiverem prontos.");
  const comecar = botao("Começar agora", () => naSessao("comecar"), "primario");
  const escolhas = el("section", "cn-bloco", undefined, [todos.no, transmitir.no, esperar.no, comecar]);

  const pessoas = com(el("ul", "cn-pessoas"), { "aria-label": "Na sala" });
  const sala = el("section", "cn-bloco", undefined, [el("h2", "t-secao", "Na sala"), pessoas]);
  const nosDasPessoas = new Map<string, HTMLElement>();

  const tituloDaFila = el("h2", "t-secao", "Fila");
  const itens = com(el("ol", "cn-fila"), { "aria-label": "Fila" });
  const anterior = botao("Anterior", () => naSessao("fila.anterior"));
  const proximo = botao("Próximo", () => naSessao("fila.proximo"));
  const adicionar = botao("Adicionar", () => naSessao("fila.adicionar"), "suave");
  const botoesDaFila = el("div", "cn-fila-botoes", undefined, [anterior, proximo, adicionar]);
  const fila = el("section", "cn-bloco", undefined, [tituloDaFila, itens, botoesDaFila]);
  const nosDaFila = new Map<string, HTMLLIElement>();
  let arrastado: number | null = null;

  const painel = el("aside", "cn-painel", undefined, [linha, controles, escolhas, sala, fila]);
  const sessao = el("section", "cn-sessao", undefined, [barra, el("div", "cn-corpo", undefined, [buraco, painel])]);

  function mover(de: number, para: number): void {
    const s = armazem.estado?.sessao;
    if (!s || para < 0 || para >= s.fila.itens.length || para === de) return;
    naSessao("fila.mover", { indice: de, para, nome: s.fila.itens[de] });
  }

  function itemDaFila(): HTMLLIElement {
    const no = com(el("li", "cn-item"), { tabindex: "0" });
    const posicao = () => Number(no.dataset["indice"]);
    const pedir = (acao: string) => naSessao(acao, { indice: posicao(), nome: no.dataset["nome"] ?? "" });
    const minha = () => armazem.estado?.sessao?.fila.minha === true;
    const iconeDe = (nome: Parameters<typeof icone>[0], rotulo: string, aoClicar: () => void): HTMLButtonElement => {
      const b = com(el("button", "cn-mini", undefined, [icone(nome)]), { type: "button", "aria-label": rotulo, title: rotulo });
      b.addEventListener("click", aoClicar);
      return b;
    };
    const nome = el("span", "cn-item-nome");
    const acoes = el("span", "cn-item-acoes", undefined, [
      (() => { const b = com(el("button", "botao", "Tocar"), { type: "button" }); b.addEventListener("click", () => pedir("fila.tocar")); return b; })(),
      (() => { const b = iconeDe("setaBaixo", "Subir na fila", () => mover(posicao(), posicao() - 1)); b.classList.add("cima"); return b; })(),
      iconeDe("setaBaixo", "Descer na fila", () => mover(posicao(), posicao() + 1)),
      iconeDe("falha", "Tirar da fila", () => pedir("fila.remover")),
    ]);
    no.append(nome, acoes);
    no.addEventListener("keydown", (e) => {
      if (!minha() || e.target !== no) return;
      if (e.key === "Enter") pedir("fila.tocar");
      else if (e.key === "Delete") pedir("fila.remover");
      else if (e.altKey && (e.key === "ArrowUp" || e.key === "ArrowDown")) mover(posicao(), posicao() + (e.key === "ArrowUp" ? -1 : 1));
      else return;
      e.preventDefault();
    });
    no.addEventListener("dragstart", (e) => { arrastado = posicao(); e.dataTransfer?.setData("text/plain", String(arrastado)); });
    no.addEventListener("dragend", () => { arrastado = null; });
    no.addEventListener("dragover", (e) => { if (arrastado !== null) e.preventDefault(); });
    no.addEventListener("drop", (e) => {
      if (arrastado === null) return;
      e.preventDefault();
      e.stopPropagation();
      mover(arrastado, posicao());
      arrastado = null;
    });
    return no;
  }

  function desenharSessao(s: SessaoDoCinema): void {
    escrever(tituloDaSessao, s.titulo);
    escrever(donoDaSessao, s.anfitriao ? "Sua sessão" : `Com ${s.dono}`);
    escrever(linha, s.linha);
    const daVez = { sessao: s.id, aberta: s.fila.aberta };
    painelAberto = painelDepoisDaFila(painelAberto, filaVista, daVez); // a tecla L e o botão Fila do mpv alternam o painel
    filaVista = daVez;
    painel.hidden = !painelAberto;
    alternarPainel.setAttribute("aria-pressed", String(painelAberto));
    telaCheia.hidden = false;

    controles.hidden = s.controles === null;
    if (s.controles !== null) {
      escrever(tocar, s.controles.aguardando ? "Começar agora" : s.controles.tocando ? "Pausar" : "Tocar");
      tocar.disabled = voltar10.disabled = avancar10.disabled = !s.controles.podeControlar;
      escrever(tempo, s.controles.tempo);
    }

    escolhas.hidden = s.opcoes === null;
    if (s.opcoes !== null) {
      todos.marca.checked = s.opcoes.todos;
      transmitir.marca.checked = s.opcoes.transmitir;
      esperar.marca.checked = s.opcoes.esperar;
      esperar.no.hidden = !s.opcoes.esperarVisivel;
      comecar.hidden = !s.opcoes.esperarVisivel;
    }

    sala.hidden = s.pessoas.length === 0;
    const chaves = s.pessoas.map((p, i) => `${i}:${p.nome}`);
    ordenar(pessoas, porChave(nosDasPessoas, chaves, () => el("li", "cn-pessoa")).map((no, i) => {
      const p = s.pessoas[i]!;
      const assinatura = JSON.stringify(p);
      if (no.dataset["assinatura"] !== assinatura) {
        no.dataset["assinatura"] = assinatura;
        no.replaceChildren(avatar(p), el("span", "cn-pessoa-nome", p.papel === null ? p.nome : `${p.nome} (${p.papel})`), el("span", `cn-estado ${p.tom}`, p.estado ?? ""));
      }
      return no;
    }));

    fila.hidden = !s.fila.minha && s.fila.itens.length === 0;
    escrever(tituloDaFila, s.fila.minha ? "Fila" : `Fila de ${s.fila.dono}`);
    botoesDaFila.hidden = !s.fila.minha;
    anterior.disabled = s.fila.atual <= 0;
    proximo.disabled = s.fila.atual < 0 || s.fila.atual >= s.fila.itens.length - 1;
    const repetidos = new Map<string, number>();
    const daFila = s.fila.itens.map((nome) => { const n = repetidos.get(nome) ?? 0; repetidos.set(nome, n + 1); return `${n}:${nome}`; });
    ordenar(itens, porChave(nosDaFila, daFila, itemDaFila).map((no, i) => {
      const nome = s.fila.itens[i]!;
      no.dataset["indice"] = String(i);
      no.dataset["nome"] = nome;
      no.draggable = s.fila.minha;
      no.classList.toggle("atual", i === s.fila.atual);
      no.classList.toggle("minha", s.fila.minha);
      if (i === s.fila.atual) no.setAttribute("aria-current", "true"); else no.removeAttribute("aria-current");
      escrever(no.querySelector<HTMLElement>(".cn-item-nome")!, nome);
      return no;
    }));
  }

  // ---------------------------------------------------------------- troca de vista

  const carregando = esqueleto(3);
  raiz.append(carregando, lista.elemento, entrada.elemento, sessao, recusa);
  lista.elemento.hidden = entrada.elemento.hidden = sessao.hidden = true;
  let falha: HTMLElement | null = null; // o erro de abertura, se está na tela

  function tirarFalha(): void {
    falha?.remove();
    falha = null;
  }

  function desenhar(e: EstadoDoCinema): void {
    carregando.hidden = true;
    tirarFalha();
    lista.elemento.hidden = e.vista !== "lista";
    entrada.elemento.hidden = e.vista !== "entrada";
    sessao.hidden = e.vista !== "sessao";

    if (e.vista === "lista") {
      escrever(avisoLista, e.aviso ?? e.semRede ?? "");
      retomar.hidden = !e.participando;
      criar.disabled = e.participando || e.semRede !== null;
      vazio.hidden = e.sessoes.length > 0 || e.semRede !== null;
      rodapeDaLista.hidden = e.sessoes.length === 0 || e.sessoes.length > 3 || e.participando || e.sessoes.some((c) => tocando(c.estado));
      ordenar(cartoes, porChave(nosDosCartoes, e.sessoes.map((c) => c.id), () => cartao([], "cn-cartao")).map((no, i) => { cartaoDaSessao(e.sessoes[i]!, no); return no; }));
    } else if (e.vista === "entrada" && e.entrada !== null) {
      const en = e.entrada;
      escrever(tituloDaEntrada, en.titulo);
      escrever(entrada.apoio, [en.subtitulo, en.estado].filter((t) => t !== "").join(" · "));
      entrada.apoio.hidden = entrada.apoio.textContent === "";
      escrever(avisoEntrada, e.aviso ?? "");
      if (capaDaEntrada.dataset["assinatura"] !== `${en.id}|${en.capa}`) {
        capaDaEntrada.dataset["assinatura"] = `${en.id}|${en.capa}`;
        capaDaEntrada.replaceChildren(figura("cn-capa", en.capa, ingresso()));
      }
      escrever(pergunta, en.pergunta);
      ordenar(opcoes, porChave(nosDasOpcoes, en.opcoes.map((o) => o.codigo), opcaoDaEntrada).map((no, i) => { desenharOpcao(en.opcoes[i]!, no); return no.no; }));
      progresso.hidden = textoDoDownload.hidden = en.progresso === null;
      if (en.progresso !== null) {
        progresso.value = en.progresso.pct;
        escrever(textoDoDownload, textoDoProgresso(en.progresso));
      }
      escrever(rodapeDaEntrada, en.rodape);
    } else if (e.sessao !== null) desenharSessao(e.sessao);
    pedirMedida();
  }

  armazem.aoMudar((e) => { if (aVista) desenhar(e); });

  // ---------------------------------------------------------------- o buraco do vídeo

  let enviada: Area | null = null;
  let quadro = 0;
  function medir(): void {
    quadro = 0;
    if (!aVista) return;
    const temVideo = armazem.estado?.vista === "sessao";
    const area = temVideo ? medirArea(buraco.getBoundingClientRect()) : SEM_AREA;
    if (enviada !== null && mesmaArea(area, enviada)) return;
    // sem sessão à vista o app já esconde o vídeo: não precisa contar
    if (!temVideo) { enviada = area; return; }
    enviada = area;
    armazem.acao("area", area).catch(() => { enviada = null; });
  }
  function pedirMedida(): void { if (quadro === 0) quadro = requestAnimationFrame(medir); }
  const observador = new ResizeObserver(pedirMedida);
  observador.observe(buraco);
  observador.observe(raiz);

  // ---------------------------------------------------------------- teclado e arrastar

  function aoTeclar(e: KeyboardEvent): void {
    if (armazem.estado?.vista !== "sessao" || e.defaultPrevented) return;
    const alvo = e.target instanceof Element ? e.target : null;
    const foco = alvo?.closest('input[type="text"], input[type="search"], textarea') ? "texto" : alvo?.closest("button, input, select, a, [tabindex]") ? "controle" : "fora";
    const tecla = teclaDoCinema(e.key, foco, e.ctrlKey || e.metaKey || e.altKey);
    if (tecla === null) return;
    e.preventDefault();
    void agir("tecla", { tecla });
  }

  function soltaArquivo(e: DragEvent): boolean { return e.dataTransfer?.types.includes("Files") === true && armazem.estado !== undefined && destinoDoSolto(armazem.estado) !== null; }
  raiz.addEventListener("dragover", (e) => { if (soltaArquivo(e)) { e.preventDefault(); raiz.classList.add("cn-soltando"); } });
  raiz.addEventListener("dragleave", (e) => { if (!raiz.contains(e.relatedTarget as Node | null)) raiz.classList.remove("cn-soltando"); });
  raiz.addEventListener("drop", (e) => {
    raiz.classList.remove("cn-soltando");
    if (!soltaArquivo(e)) return;
    e.preventDefault();
    const destino = destinoDoSolto(armazem.estado!)!;
    const webview = (window as unknown as { chrome?: { webview?: unknown } }).chrome?.webview;
    const mandou = mandarSoltos(webview, e.dataTransfer!.files);
    void (async () => {
      if (destino.criar) await agir("criar");
      if (mandou) await agir("soltar", { id: destino.id });
      else escrever(recusa, "Não deu para receber o arquivo arrastado. Use o botão de escolher.");
    })();
  });

  return {
    async abrir() {
      aVista = true;
      enviada = null; // o app esquece a medida ao recarregar e ao trocar de vista
      document.addEventListener("keydown", aoTeclar);
      window.addEventListener("resize", pedirMedida);
      document.addEventListener("scroll", pedirMedida, true);
      try {
        desenhar(await armazem.obter());
      } catch (e) {
        carregando.hidden = true;
        const nadaNaTela = lista.elemento.hidden && entrada.elemento.hidden && sessao.hidden;
        tirarFalha();
        falha = erroComTentar(e, () => { tirarFalha(); void this.abrir(); }, { telaInteira: nadaNaTela });
        raiz.append(falha);
      }
    },
    sair() {
      aVista = false;
      escrever(recusa, "");
      if (confirmarSaida !== 0) { clearTimeout(confirmarSaida); desarmarSaida(); }
      document.removeEventListener("keydown", aoTeclar);
      window.removeEventListener("resize", pedirMedida);
      document.removeEventListener("scroll", pedirMedida, true);
      if (quadro !== 0) { cancelAnimationFrame(quadro); quadro = 0; }
    },
  };
}

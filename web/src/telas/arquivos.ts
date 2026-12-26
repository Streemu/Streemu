// A tela Arquivos (spec 048, fatia E): à esquerda o envio (para quem, o quê), à direita o que está em andamento e o histórico. Só desenha e pede; quem decide é o app
// (Ui/Web/ArquivosDaPonte.cs). Arrastar e soltar entrega os arquivos direto ao app, que guarda os caminhos.

import "./arquivos.css";
import { com, el } from "../dom";
import { icone } from "../icones";
import { setasNoGrupo } from "../vitrine-secoes";
import { AMIGOS_PARA_BUSCAR, criarEsperaDoHistorico, filtrarAmigos, mandarSoltos } from "./arquivos-modelo";
import type { Amigo, Andamento, Escolhido, EstadoDeArquivos, EstadoDoHistorico, EstadoDosAmigos, ItemDoHistorico } from "./arquivos-modelo";
import { escrever, falhou, linhaDeArquivo, listaComTrava, listaPorChave, type Peca } from "./arquivos-linhas";
import { botao, criarPagina, erroComTentar, esqueleto, estadoVazio, mumuDorminhoca } from "./base";
import type { TelaWeb } from "./tipos";
import type { Motor } from "../contrato";

const webview = (): unknown => (globalThis as { chrome?: { webview?: unknown } }).chrome?.webview;

/** Arquivo solto fora da área não pode abrir nem navegar a página. Vale para a casca inteira, por isso entra uma vez. */
let protegido = false;
function naoNavegarComArquivoSolto(): void {
  if (protegido) return;
  protegido = true;
  const temArquivo = (e: DragEvent): boolean => e.dataTransfer?.types.includes("Files") === true;
  document.addEventListener("dragover", (e) => {
    if (e.defaultPrevented || !temArquivo(e)) return; // a área de soltar já tratou
    e.preventDefault();
    if (e.dataTransfer !== null) e.dataTransfer.dropEffect = "none";
  });
  document.addEventListener("drop", (e) => { if (temArquivo(e)) e.preventDefault(); });
}

/** Desliga o botão enquanto a ação corre e mostra a recusa. */
function comOcupado(no: HTMLButtonElement, acao: () => Promise<unknown>, textoOcupado?: string): void {
  if (no.disabled) return;
  const texto = no.textContent ?? "";
  no.disabled = true;
  no.setAttribute("aria-busy", "true");
  if (textoOcupado !== undefined) no.textContent = textoOcupado;
  acao().catch(falhou).finally(() => {
    no.disabled = no.dataset["desligado"] === "sim";
    no.removeAttribute("aria-busy");
    if (textoOcupado !== undefined) no.textContent = texto;
  });
}

function montarTela(motor: Motor, tela: HTMLElement, corpo: HTMLElement): { carregar(): void } {
  const arquivos = motor.modulo<EstadoDeArquivos>("arquivos");
  const amigos = motor.modulo<EstadoDosAmigos>("arquivosamigos");
  const historico = motor.modulo<EstadoDoHistorico>("arquivoshistorico");

  // ---- para quem
  const busca = com(el("input", "campo arq-busca"), { type: "search", placeholder: "Procurar amigo", "aria-label": "Procurar amigo" });
  const lista = com(el("div", "arq-amigos"), { role: "radiogroup", "aria-label": "Para quem" });
  const semAmigos = estadoVazio({ frase: "Ninguém da sala está online agora. Quando um amigo entrar, ele aparece aqui." });
  const semAchado = el("p", "arq-apoio", "Nenhum amigo com esse nome.");
  let todos: readonly Amigo[] = [];
  let escolhido: string | null = null;
  const marcar = (): void => {
    const marcados = [...lista.querySelectorAll<HTMLElement>(".arq-amigo")];
    for (const no of marcados) no.setAttribute("aria-checked", String(no.dataset["id"] === escolhido));
    const comTab = marcados.find((no) => no.dataset["id"] === escolhido) ?? marcados[0];
    for (const no of marcados) no.tabIndex = no === comTab ? 0 : -1;
  };
  const acertarAmigos = listaPorChave<Amigo>(lista, (a) => a.id, (a) => {
    const avatar = com(el("span", "avatar"), { "aria-hidden": "true" });
    const nome = el("span", "nome");
    const insignia = com(el("img", "arq-insignia"), { alt: "", width: "24", height: "24", decoding: "async" });
    const no = com(el("button", "arq-amigo", undefined, [avatar, nome, insignia]), { type: "button", role: "radio", "data-id": a.id });
    no.addEventListener("click", () => { arquivos.acao("amigo", { id: a.id }).catch(falhou); });
    let foto: string | null = null;
    return {
      no,
      atualizar(amigo) {
        if (amigo.foto !== foto) {
          foto = amigo.foto;
          avatar.replaceChildren(...(foto === null ? [] : [com(el("img", "arq-foto"), { src: foto, alt: "", decoding: "async" })]));
          if (foto === null) avatar.textContent = amigo.letra;
        } else if (foto === null) escrever(avatar, amigo.letra);
        escrever(nome, amigo.apelido);
        if (amigo.corDoNome === null) delete nome.dataset["cor"];
        else nome.dataset["cor"] = amigo.corDoNome;
        insignia.hidden = amigo.insignia === null;
        if (amigo.insignia !== null && insignia.getAttribute("src") !== amigo.insignia) insignia.src = amigo.insignia;
      },
    };
  });
  const desenharAmigos = (): void => {
    const vistos = filtrarAmigos(todos, busca.value);
    busca.hidden = todos.length < AMIGOS_PARA_BUSCAR;
    if (busca.hidden) busca.value = "";
    semAmigos.hidden = todos.length > 0;
    semAchado.hidden = todos.length === 0 || vistos.length > 0;
    lista.hidden = vistos.length === 0;
    acertarAmigos(vistos);
    marcar();
  };
  busca.addEventListener("input", desenharAmigos);
  setasNoGrupo(lista, ".arq-amigo", (no) => no.click());

  // ---- o que mandar
  const escolher = botao("Escolher arquivos", () => comOcupado(escolher, () => arquivos.acao("escolher")));
  const area = el("div", "arq-soltar", undefined, [
    com(el("img", "arq-gato"), { src: "/arte/arquivos-gato.png", alt: "", width: "100", height: "100", decoding: "async" }),
    el("p", "arq-soltar-frase", "Arraste os arquivos para cá"),
    el("p", "arq-apoio", "ou escolha no computador"),
    escolher,
  ]);
  // vale soltar em qualquer ponto da tela, como no app; quem se realça é o quadro
  let dentro = 0;
  let ligado = false;
  const comArquivo = (e: DragEvent): boolean => ligado && e.dataTransfer?.types.includes("Files") === true;
  const realce = (ativo: boolean): void => { area.classList.toggle("sobre", ativo); };
  tela.addEventListener("dragenter", (e) => { if (!comArquivo(e)) return; e.preventDefault(); dentro++; realce(true); });
  tela.addEventListener("dragleave", () => { dentro = Math.max(0, dentro - 1); if (dentro === 0) realce(false); });
  tela.addEventListener("dragover", (e) => {
    if (!comArquivo(e)) return;
    e.preventDefault();
    e.dataTransfer!.dropEffect = "copy";
  });
  tela.addEventListener("drop", (e) => {
    dentro = 0;
    realce(false);
    if (!comArquivo(e)) return; // o documento já impede a navegação
    e.preventDefault();
    const soltos = e.dataTransfer?.files;
    if (soltos === undefined || soltos.length === 0) return;
    mandarSoltos(webview(), soltos);
    arquivos.acao("soltar").catch(falhou);
  });
  const escolhidos = el("ul", "arq-escolhidos");
  const acertarEscolhidos = listaPorChave<Escolhido>(escolhidos, (a) => a.id, (a) => {
    const nome = el("span", "arq-nome-texto");
    const tamanho = el("span", "arq-apoio");
    const tirar = com(el("button", "botao arq-tirar", undefined, [icone("falha", 16)]), { type: "button" });
    tirar.addEventListener("click", () => comOcupado(tirar, () => arquivos.acao("tirar", { id: a.id })));
    const no = el("li", "arq-nome", undefined, [nome, tamanho, tirar]);
    return {
      no,
      atualizar(item) {
        escrever(nome, item.nome);
        escrever(tamanho, item.tipo === "programa" ? `${item.tamanho} · programa` : item.tamanho);
        tirar.setAttribute("aria-label", `Tirar ${item.nome}`);
      },
    };
  });
  const aviso = com(el("p", "aviso-ambar arq-aviso"), { role: "status" });
  aviso.hidden = true;
  const rodape = com(el("p", "arq-apoio arq-rodape-texto"), { "aria-live": "polite" });
  const enviar = botao("Enviar arquivos", () => comOcupado(enviar, () => arquivos.acao("enviar"), "Enviando..."), "primario");
  const envio = el("div", "arq-envio", undefined, [
    el("section", "pg-secao", undefined, [el("h2", "t-secao", "Para quem"), busca, lista, semAchado, semAmigos]),
    el("section", "pg-secao", undefined, [el("h2", "t-secao", "Arquivos"), area, escolhidos, aviso]),
    el("div", "arq-rodape", undefined, [rodape, enviar]),
  ]);

  // ---- em andamento
  const andamento = el("ul", "arq-lista");
  const acertarAndamento = listaComTrava<Andamento>(andamento, (a) => a.pedido, (a): Peca<Andamento> => linhaDeArquivo((codigo) =>
    arquivos.acao("pedido", { pedido: a.pedido, codigo })));
  const semAndamento = el("p", "arq-apoio", "Nada em andamento.");

  // ---- histórico
  let aba: "recebidos" | "enviados" = "recebidos";
  let itens: EstadoDoHistorico = { recebidos: [], enviados: [] };
  const abas = com(el("div", "segmentos"), { role: "radiogroup", "aria-label": "Histórico" });
  const nomesDasAbas = [["recebidos", "Recebidos"], ["enviados", "Enviados"]] as const;
  const botoesDasAbas = nomesDasAbas.map(([valor, texto]) => {
    const b = com(el("button", "segmento", texto), { type: "button", role: "radio", "data-aba": valor });
    b.addEventListener("click", () => { aba = valor; desenharHistorico(); });
    abas.append(b);
    return b;
  });
  setasNoGrupo(abas, ".segmento", (no) => no.click());
  const limpar = botao("Limpar histórico", () => comOcupado(limpar, () => historico.acao("limpar")));
  const listas = { recebidos: el("ul", "arq-lista"), enviados: el("ul", "arq-lista") };
  const areaDoHistorico = el("div", "arq-historico", undefined, [listas.recebidos, listas.enviados]);
  const acertarLista = (no: HTMLElement) => listaComTrava<ItemDoHistorico>(no, (i) => i.id, (i): Peca<ItemDoHistorico> => linhaDeArquivo((codigo) =>
    historico.acao("acao", { id: i.id, codigo })));
  const acertarRecebidos = acertarLista(listas.recebidos);
  const acertarEnviados = acertarLista(listas.enviados);
  const semHistorico = el("p", "arq-apoio", "Nada por aqui ainda.");
  const desenharHistorico = (): void => {
    for (const b of botoesDasAbas) {
      const marcada = b.dataset["aba"] === aba;
      b.setAttribute("aria-checked", String(marcada));
      b.tabIndex = marcada ? 0 : -1;
    }
    acertarRecebidos(itens.recebidos);
    acertarEnviados(itens.enviados);
    listas.recebidos.hidden = aba !== "recebidos";
    listas.enviados.hidden = aba !== "enviados";
    semHistorico.hidden = itens[aba].length > 0;
    limpar.hidden = itens.recebidos.length + itens.enviados.length === 0;
  };
  const espera = criarEsperaDoHistorico((estado) => { itens = estado; desenharHistorico(); }, {
    ocupada: () => areaDoHistorico.matches(":hover") || areaDoHistorico.contains(document.activeElement),
    prazo: (fim, ms) => { const t = setTimeout(fim, ms); return () => clearTimeout(t); },
  });
  areaDoHistorico.addEventListener("pointerleave", () => espera.liberar());
  // o foco só saiu depois que o novo dono o recebeu
  areaDoHistorico.addEventListener("focusout", () => queueMicrotask(() => espera.liberar()));
  const pasta = el("strong", "");
  const trocarPasta = botao("Alterar pasta", () => comOcupado(trocarPasta, () => arquivos.acao("trocarPasta")));
  const acompanhar = el("div", "arq-acompanhar", undefined, [
    el("section", "pg-secao", undefined, [el("h2", "t-secao", "Em andamento"), andamento, semAndamento]),
    el("section", "pg-secao", undefined, [
      el("div", "pg-secao-topo", undefined, [el("h2", "t-secao", "Histórico"), limpar]),
      abas, areaDoHistorico, semHistorico,
      el("p", "arq-apoio", "Fica só neste PC: os últimos 200 arquivos ou 90 dias."),
    ]),
    el("div", "arq-pasta", undefined, [el("span", "arq-apoio", undefined, [document.createTextNode("Você recebe em "), pasta]), trocarPasta]),
  ]);

  const colunas = el("div", "arq-colunas", undefined, [envio, acompanhar]);
  const desligado = el("div", "arq-desligado"); // a Mumu só é montada se o envio estiver desligado
  const carregando = esqueleto(3);
  let falha: HTMLElement | null = null;
  colunas.hidden = desligado.hidden = carregando.hidden = true;
  corpo.classList.add("arq-tela");
  corpo.replaceChildren(carregando, desligado, colunas);

  const desenharEstado = (estado: EstadoDeArquivos): void => {
    carregando.hidden = true;
    falha?.remove();
    falha = null;
    desligado.hidden = estado.ligado;
    if (!estado.ligado && desligado.childElementCount === 0) desligado.append(estadoVazio({ frase: "O envio de arquivo ainda não está liberado neste PC.", ilustracao: mumuDorminhoca("pg-mumu") }));
    colunas.hidden = !estado.ligado;
    ligado = estado.ligado;
    if (!estado.ligado) return;
    escolhido = estado.amigo;
    marcar();
    acertarEscolhidos(estado.escolhidos);
    escolhidos.hidden = estado.escolhidos.length === 0;
    aviso.hidden = estado.aviso === null;
    escrever(aviso, estado.aviso ?? "");
    escrever(rodape, estado.rodape);
    enviar.dataset["desligado"] = estado.podeEnviar ? "" : "sim";
    if (enviar.getAttribute("aria-busy") === null) enviar.disabled = !estado.podeEnviar;
    acertarAndamento(estado.andamento);
    andamento.hidden = estado.andamento.length === 0;
    semAndamento.hidden = estado.andamento.length > 0;
    escrever(pasta, estado.pasta);
  };
  arquivos.aoMudar(desenharEstado);
  amigos.aoMudar((e) => { todos = e.amigos; desenharAmigos(); });
  historico.aoMudar((e) => espera.receber(e));
  desenharAmigos();
  desenharHistorico();

  return {
    carregar() {
      // o esqueleto só aparece se demorar mais que um piscar
      const depois = arquivos.estado === undefined ? setTimeout(() => { carregando.hidden = false; }, 150) : undefined;
      Promise.all([arquivos.obter(), amigos.obter(), historico.obter()]).then(
        ([estado, deAmigos, deHistorico]) => {
          clearTimeout(depois);
          todos = deAmigos.amigos;
          desenharAmigos();
          espera.receber(deHistorico);
          desenharEstado(estado);
        },
        (erro: unknown) => {
          clearTimeout(depois);
          carregando.hidden = true;
          colunas.hidden = desligado.hidden = true;
          falha?.remove();
          falha = erroComTentar(erro, () => this.carregar(), { telaInteira: true });
          corpo.append(falha);
        },
      );
    },
  };
}

export const telaArquivos: TelaWeb = {
  nome: "arquivos",
  politica: "manter",
  criar({ motor }) {
    naoNavegarComArquivoSolto();
    const pagina = criarPagina({ titulo: "Arquivos", icone: "enviar", apoio: "Mande arquivos direto para um amigo." });
    pagina.elemento.classList.add("arq-pagina");
    let tela: ReturnType<typeof montarTela> | null = null;
    return {
      elemento: pagina.elemento,
      abrir() {
        tela ??= montarTela(motor, pagina.elemento, pagina.corpo);
        tela.carregar();
      },
    };
  },
};

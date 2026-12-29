// Os emotes do grupo na tela Grupos (spec 061, plano 3.3 e 3.4): a linha no cartão, o painel "Emotes do grupo" e o fluxo de adicionar. As listas, os envios e as permissões são do app
// (módulo `emotesgrupo`, Ui/Web/EmotesDoGrupoDaPonte.cs); aqui só o desenho e a conversão da imagem, que roda nesta página (o original nunca sai do computador).

import "./reacoes-conversa.css"; // a prévia usa as classes da conversa, para o tamanho do emote ser o de lá
import "./emotes-grupo.css";
import { com, el } from "../dom";
import { avisar } from "../dialogo";
import { converter, decodificar, ErroDeImagem, sugerirNome, type Fonte, type Partes } from "../emotes-conversor.js";
import { icone } from "../icones";
import { abrirMenuSuspenso } from "../menu";
import type { Motor } from "../contrato";
import { ErroDaPonte } from "../ponte";
import {
  ativos, base64, cheio, daPagina, DONO_CUIDA, enviarEmote, erroDoNome, itensDoMenu, LIMITE_PADRAO, linhaDoCartao, outroGrupoComONome, QUEM_VE, vidaDaFonte,
  type EmoteDoGrupo, type EstadoDosEmotesDoGrupo, type GrupoComEmotes, type Removido, type Resposta,
} from "./emotes-grupo-modelo";
import { aoPedirPainel, painelPedido, pedidoAtendido } from "./emotes-grupo-pedido";
import { animarComOMouse, animarEmote, imagemDoEmote, pararEmote } from "./reacoes-emotes";

export interface EmotesDoGrupo {
  /** O lugar dos emotes no cartão de um grupo. Fica vazio (sem altura) num grupo sem o recurso. */
  linha(grupo: string): HTMLElement;
  /** A tela Grupos está à vista: lê o estado e devolve o painel, se havia um aberto. */
  mostrar(): void;
  /** A tela saiu de vista: o painel espera escondido, sem perder o que a pessoa fez. */
  esconder(): void;
}

const FALHOU = "Não consegui falar com o app. Tente de novo.";
const ERROS_DO_NOME = new Set(["emote_nome_usado", "emote_nome_invalido"]);
const frase = (e: unknown): string => e instanceof ErroDaPonte ? e.frase : FALHOU;

const dados = (bytes: Uint8Array): string => `data:image/png;base64,${base64(bytes)}`;

const botao = (texto: string, classe: string, aoClicar?: () => void, foco?: string): HTMLButtonElement => {
  const b = com(el("button", classe, texto), { type: "button" });
  if (foco !== undefined) b.dataset["foco"] = foco;
  // aria-disabled em vez de disabled: o foco do teclado não some enquanto a ação anda
  if (aoClicar !== undefined) b.addEventListener("click", () => { if (b.getAttribute("aria-disabled") !== "true") aoClicar(); });
  return b;
};
const ligado = (b: HTMLElement, sim: boolean): void => { b.setAttribute("aria-disabled", String(!sim)); };

/** A imagem do emote ou, enquanto ela não chega (ou se foi bloqueada), um quadrado macio do mesmo tamanho. */
function figura(e: EmoteDoGrupo): HTMLElement {
  if (e.estado === "bloqueado") return el("span", "eg-vazio bloqueado", undefined, [icone("olhoCortado", 20)]);
  if (!e.pronto) return el("span", "eg-vazio");
  const img = imagemDoEmote(daPagina(e));
  img.addEventListener("error", () => img.replaceWith(el("span", "eg-vazio")), { once: true });
  return img;
}

type Vista =
  | { readonly tipo: "grade" }
  | { readonly tipo: "adicionar" }
  | { readonly tipo: "renomear" | "remover" | "denunciar"; readonly emote: EmoteDoGrupo };

interface Painel {
  readonly grupo: string;
  esconder(sim: boolean): void;
  atualizar(): void;
  fechar(): void;
}

export function criarEmotesDoGrupo(motor: Motor): EmotesDoGrupo {
  const modulo = motor.modulo<EstadoDosEmotesDoGrupo>("emotesgrupo");
  const linhas = new Map<string, { readonly no: HTMLElement; marca: string }>();
  const SEM_NADA = JSON.stringify(linhaDoCartao(undefined)); // como o lugar nasce: escondido e vazio
  const pedidas = new Set<string>();
  let estado: EstadoDosEmotesDoGrupo | undefined;
  let painel: Painel | null = null;
  let ligada = false;
  let aVista = false;

  const grupoDe = (id: string): GrupoComEmotes | undefined => estado?.grupos[id];
  const pedir = async (acao: string, pedido: object): Promise<Resposta> => {
    try { return await modulo.acao<Resposta>(acao, pedido); }
    catch (e) { return { ok: false, erro: "ponte", texto: frase(e) }; }
  };

  // ---- a linha no cartão ----

  const pintarLinha = (id: string): void => {
    const feita = linhas.get(id);
    if (feita === undefined) return;
    const linha = linhaDoCartao(grupoDe(id));
    const marca = JSON.stringify(linha);
    if (marca === feita.marca) return;
    feita.marca = marca;
    const { no } = feita;
    const comFoco = no.contains(document.activeElement);
    no.hidden = linha.tipo === "nada";
    const abrir = (adicionar: boolean): void => abrirPainel(id, adicionar);
    if (linha.tipo === "nada") no.replaceChildren();
    else if (linha.tipo === "falha") {
      no.replaceChildren(el("span", "eg-frase t-apoio", "Não deu para ler os emotes."), botao("Tentar de novo", "botao", () => void pedir("abrir", { grupo: id }), `eg:${id}`));
    } else if (linha.tipo === "vazio") {
      no.replaceChildren(
        el("span", "eg-frase t-apoio", linha.adicionar ? "Criem os emotes de vocês" : "Ainda sem emotes"),
        botao(linha.adicionar ? "Adicionar" : "Ver emotes", "botao", () => abrir(linha.adicionar), `eg:${id}`),
      );
    } else {
      const tira = com(el("span", "eg-tira", undefined, linha.miniaturas.map((e) => figura(e))), { "aria-hidden": "true" });
      const ver = botao("Ver emotes", "botao eg-ver", () => abrir(false), `eg:${id}`);
      if (linha.novos > 0) {
        ver.classList.add("com-novidade");
        ver.setAttribute("aria-label", `Ver emotes, ${linha.novos === 1 ? "1 novo" : `${linha.novos} novos`}`);
      }
      no.replaceChildren(tira, el("span", "eg-conta t-apoio", `${linha.quantos} de ${linha.limite}`), ver);
      // as miniaturas que o app ainda não tem: pede uma vez por grupo
      if (!pedidas.has(id) && linha.miniaturas.some((e) => !e.pronto && e.estado === "ativo")) {
        pedidas.add(id);
        void pedir("abrir", { grupo: id });
      }
    }
    if (comFoco) no.querySelector<HTMLElement>("button")?.focus();
  };

  const desenhar = (novo: EstadoDosEmotesDoGrupo): void => {
    estado = novo;
    for (const id of linhas.keys()) pintarLinha(id);
    painel?.atualizar();
    atenderPedido();
  };

  /** O "Ver" da central: abre o painel daquele grupo quando a tela está à vista e a lista, na mão. */
  const atenderPedido = (): void => {
    const grupo = painelPedido();
    if (grupo === null || !aVista) return;
    const g = grupoDe(grupo);
    if (g === undefined || g.situacao === "carregando") return;
    pedidoAtendido();
    if (painel !== null && painel.grupo !== grupo) painel.fechar();
    abrirPainel(grupo, false);
  };
  aoPedirPainel(atenderPedido);

  // ---- o painel ----

  const abrirPainel = (grupo: string, adicionar: boolean): void => {
    if (painel !== null || grupoDe(grupo)?.emotes === undefined) return;
    painel = criarPainel(grupo, adicionar);
  };

  function criarPainel(grupo: string, direto: boolean): Painel {
    const raiz = document.getElementById("raiz");
    const quemAbriu = document.activeElement as HTMLElement | null;
    const agora = (): GrupoComEmotes => grupoDe(grupo)!;
    let vista: Vista = { tipo: "grade" };
    let ocupada = false; // uma ação da vista está no ar: Esc e "Voltar" esperam
    let serie = 0; // cada troca de vista invalida o que estava sendo preparado
    let fechado = false; // ESTE painel: a resposta que chegar depois sai como aviso flutuante, mesmo com outro aberto no mesmo grupo
    let largarFonte = (): void => {}; // a imagem aberta no fluxo de adicionar

    const titulo = com(el("h2", "eg-titulo"), { id: "eg-titulo", tabindex: "-1" });
    const conta = el("span", "eg-total t-apoio");
    const voltar = com(botao("", "botao eg-icone", () => ir({ tipo: "grade" })), { "aria-label": "Voltar", title: "Voltar" });
    voltar.append(icone("voltar", 18));
    const fecharBotao = com(botao("", "botao eg-icone", () => fechar()), { "aria-label": "Fechar", title: "Fechar" });
    fecharBotao.append(icone("falha", 18));
    const corpo = el("div", "eg-corpo");
    const erroGeral = com(el("p", "eg-erro erro-texto"), { role: "alert" });
    const pe = el("div", "eg-pe");
    const anuncio = com(el("p", "somente-leitor"), { role: "status" });
    const caixa = com(el("div", "eg", undefined, [
      el("div", "eg-topo", undefined, [voltar, titulo, conta, fecharBotao]), corpo, erroGeral, pe, anuncio,
    ]), { role: "dialog", "aria-modal": "true", "aria-labelledby": titulo.id, tabindex: "-1" });
    const fundo = el("div", "eg-fundo", undefined, [caixa]);

    const errar = (texto: string): void => { erroGeral.textContent = texto; };
    const anunciar = (texto: string): void => { anuncio.textContent = ""; requestAnimationFrame(() => { anuncio.textContent = texto; }); };

    /** O resultado de um pedido cujo painel já foi fechado (o X fecha na hora, o pedido segue). */
    const avisarDepois = (r: Resposta, sucesso: string, falha = r.texto ?? FALHOU): void => {
      if (r.ok === true) avisar(sucesso, "sucesso"); else avisar(falha, "erro");
    };

    function fechar(): void {
      serie++;
      fechado = true;
      largarFonte();
      painel = null;
      fundo.remove();
      if (raiz !== null) raiz.inert = false;
      // o botão que abriu pode ter sido refeito junto com a linha do cartão
      const alvo = quemAbriu?.isConnected ? quemAbriu : document.querySelector<HTMLElement>(`[data-foco="${CSS.escape(`eg:${grupo}`)}"]`);
      alvo?.focus();
    }

    // ---- a grade ----

    const itens = new Map<string, { readonly no: HTMLLIElement; marca: string }>();
    const grade = com(el("ul", "eg-grade"), { "aria-label": "Emotes" });
    const vazio = el("p", "eg-grade-vazia t-apoio");
    const extras = el("div", "eg-extras");
    const nota = el("p", "eg-nota t-apoio");
    let marcados = new Set<string>(); // os "novos" de quando o dono abriu: a marca fica enquanto o painel está aberto
    let removidos: readonly Removido[] = [];
    let abertos = { impedidos: false, removidos: false };
    let piscar: string | null = null;

    const chave = com(botao("", "interruptor", () => {
      const todos = agora().todos === false;
      errar("");
      void pedir("permitir", { grupo, todos }).then((r) => { if (r.ok !== true) errar(r.texto ?? FALHOU); });
    }, "eg-todos"), { role: "switch", id: "eg-todos" });
    const soEu = el("div", "eg-so-eu", undefined, [chave, com(el("label", "", "Só eu adiciono emotes"), { for: chave.id })]);
    const adicionar = botao("Adicionar emote", "botao grande primario com-icone eg-adicionar", () => ir({ tipo: "adicionar" }), "eg-adicionar");

    const lerRemovidos = async (): Promise<void> => {
      if (agora().dono !== true) return;
      try {
        const r = await modulo.acao<{ ok?: boolean; emotes?: Removido[] }>("removidos", { grupo });
        if (r.ok === true) removidos = r.emotes ?? [];
      } catch { /* sem a lista, a seção só não aparece */ }
      if (!fechado && vista.tipo === "grade") pintarExtras();
    };

    const escolher = (e: EmoteDoGrupo, acao: string): void => {
      errar("");
      if (acao === "renomear" || acao === "remover" || acao === "denunciar") { ir({ tipo: acao, emote: e }); return; }
      const impedir = acao === "impedir";
      void pedir("impedir", { grupo, conta: e.porId, impedir }).then((r) => {
        const quem = e.por ?? "Essa pessoa";
        if (r.ok === true) anunciar(impedir ? `${quem} não adiciona mais emotes.` : `${quem} voltou a poder adicionar.`);
        else errar(r.texto ?? FALHOU);
      });
    };

    const abrirMenuDo = (ancora: HTMLButtonElement, e: EmoteDoGrupo): void => {
      if (ancora.getAttribute("aria-expanded") === "true") return;
      abrirMenuSuspenso(ancora, { titulo: `:${e.nome}:`, itens: itensDoMenu(agora(), e), aoEscolher: (acao) => escolher(e, acao) });
      const solto = ancora.nextElementSibling as HTMLElement;
      // preso à tela, e não à grade que rola: nunca sai cortado nem empurra a rolagem
      const a = ancora.getBoundingClientRect(), m = solto.getBoundingClientRect();
      solto.style.position = "fixed";
      solto.style.right = "auto";
      solto.style.left = `${Math.max(8, Math.min(a.left, innerWidth - m.width - 8))}px`;
      solto.style.top = `${a.bottom + m.height + 8 > innerHeight ? Math.max(8, a.top - m.height - 4) : a.bottom + 4}px`;
    };

    const item = (e: EmoteDoGrupo): HTMLLIElement => {
      const novo = marcados.has(e.id);
      const bloqueado = e.estado === "bloqueado";
      const b = com(el("button", "eg-emote", undefined, [figura(e), el("span", "eg-nome", e.nome)]), {
        type: "button", tabindex: "-1", "aria-haspopup": "menu", "aria-expanded": "false",
        "aria-label": `:${e.nome}:${bloqueado ? ", bloqueado pela moderação" : ""}${novo ? ", novo" : ""}`,
        title: bloqueado ? "Bloqueado pela moderação" : `:${e.nome}:`,
      });
      b.dataset["foco"] = e.id;
      if (bloqueado) b.classList.add("bloqueado");
      if (novo) b.classList.add("com-novidade");
      if (itensDoMenu(agora(), e).length > 0) b.addEventListener("click", () => abrirMenuDo(b, e));
      animarComOMouse(b, () => b.querySelector("img"), () => estado?.animar !== false);
      return el("li", "eg-item", undefined, [b]);
    };

    const colunas = (): number => {
      const nos = [...grade.children] as HTMLElement[];
      const topo = nos[0]?.offsetTop;
      return Math.max(1, nos.filter((n) => n.offsetTop === topo).length);
    };
    const botoesDaGrade = (): HTMLButtonElement[] => [...grade.querySelectorAll<HTMLButtonElement>(".eg-emote")];
    /** Um só ponto de parada no Tab; as setas andam pela grade. */
    const marcarParada = (alvo?: HTMLElement | null): void => {
      const todos = botoesDaGrade();
      const atual = alvo ?? todos.find((b) => b.tabIndex === 0) ?? todos[0];
      for (const b of todos) b.tabIndex = b === atual ? 0 : -1;
    };
    grade.addEventListener("focusin", (ev) => { if ((ev.target as HTMLElement).classList.contains("eg-emote")) marcarParada(ev.target as HTMLElement); });
    grade.addEventListener("keydown", (ev) => {
      const todos = botoesDaGrade();
      const i = todos.indexOf(ev.target as HTMLButtonElement);
      if (i < 0) return;
      const passo: Record<string, number> = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -colunas(), ArrowDown: colunas(), Home: -todos.length, End: todos.length };
      const d = passo[ev.key];
      if (d === undefined) return;
      ev.preventDefault();
      const j = ev.key === "Home" ? 0 : ev.key === "End" ? todos.length - 1 : i + d;
      todos[j]?.focus();
    });

    const pintarExtras = (): void => {
      const g = agora();
      const comFoco = extras.contains(document.activeElement) ? (document.activeElement as HTMLElement).dataset["foco"] : undefined;
      const secao = (qual: "impedidos" | "removidos", rotulo: string, linhasDaSecao: readonly HTMLElement[]): HTMLElement[] => {
        if (linhasDaSecao.length === 0) return [];
        const lista = el("ul", "eg-lista", undefined, linhasDaSecao);
        lista.hidden = !abertos[qual];
        lista.id = `eg-${qual}`;
        const cabeca = com(botao("", "eg-dobra", () => {
          abertos = { ...abertos, [qual]: !abertos[qual] };
          pintarExtras();
        }, `eg-${qual}`), { "aria-expanded": String(abertos[qual]), "aria-controls": lista.id });
        cabeca.append(icone(abertos[qual] ? "setaBaixo" : "setaDireita", 14), el("span", "", `${rotulo} (${linhasDaSecao.length})`));
        return [el("div", "eg-secao", undefined, [cabeca, lista])];
      };
      const impedidos = (g.dono === true ? g.impedidos ?? [] : []).map((p) => el("li", "eg-linha-extra", undefined, [
        el("span", "eg-quem", p.nome ?? "Alguém do grupo"),
        com(botao("Voltar a permitir", "botao", () => {
          errar("");
          void pedir("impedir", { grupo, conta: p.id, impedir: false }).then((r) => {
            if (r.ok === true) anunciar(`${p.nome ?? "Essa pessoa"} voltou a poder adicionar.`); else errar(r.texto ?? FALHOU);
          });
        }, `permitir:${p.id}`), { "aria-label": p.nome === null ? "Voltar a deixar adicionar" : `Voltar a deixar ${p.nome} adicionar` }),
      ]));
      const tirados = (g.dono === true ? removidos : []).map((r) => {
        const imagem = r.imagem === null ? el("span", "eg-vazio") : com(el("img", "emote"), { src: r.imagem, alt: "" });
        return el("li", "eg-linha-extra", undefined, [
          imagem,
          el("span", "eg-quem", undefined, [el("strong", "", `:${r.nome}:`), ...(r.por === null ? [] : [el("span", "t-apoio", `de ${r.por}`)])]),
          com(botao("Liberar", "botao", () => {
            errar("");
            void pedir("liberar", { grupo, id: r.id }).then((resposta) => {
              if (resposta.ok !== true) { errar(resposta.texto ?? FALHOU); return; }
              removidos = removidos.filter((x) => x.id !== r.id);
              pintarExtras();
              anunciar(`:${r.nome}: liberado. Já pode ser adicionado de novo.`);
              titulo.focus();
            });
          }, `liberar:${r.id}`), { "aria-label": `Liberar :${r.nome}:`, title: "Deixa adicionar esta imagem de novo" }),
        ]);
      });
      extras.replaceChildren(...secao("impedidos", "Impedidos", impedidos), ...secao("removidos", "Removidos", tirados));
      if (comFoco !== undefined) extras.querySelector<HTMLElement>(`[data-foco="${CSS.escape(comFoco)}"]`)?.focus();
    };

    const pintarGrade = (): void => {
      const g = agora();
      const lista = g.emotes ?? [];
      const comFoco = grade.contains(document.activeElement) ? (document.activeElement as HTMLElement).dataset["foco"] : undefined;
      const lugarDoFoco = botoesDaGrade().findIndex((b) => b === document.activeElement);
      const vivos = new Set<string>();
      let anterior: ChildNode | null = null;
      for (const e of lista) {
        vivos.add(e.id);
        const marca = JSON.stringify([e, marcados.has(e.id), g.dono, g.impedidos]);
        let feito = itens.get(e.id);
        if (feito === undefined || feito.marca !== marca) {
          const no = item(e);
          feito?.no.replaceWith(no);
          itens.set(e.id, (feito = { no, marca }));
        }
        const vizinho: ChildNode | null = anterior === null ? grade.firstChild : anterior.nextSibling;
        if (feito.no !== vizinho) grade.insertBefore(feito.no, vizinho);
        anterior = feito.no;
      }
      for (const [id, feito] of itens) if (!vivos.has(id)) { feito.no.remove(); itens.delete(id); }
      if (piscar !== null && itens.has(piscar)) {
        const no = itens.get(piscar)!.no;
        piscar = null;
        no.classList.add("eg-chegou");
        no.scrollIntoView({ block: "nearest" });
        marcarParada(no.querySelector<HTMLElement>(".eg-emote"));
      }
      marcarParada();
      grade.hidden = lista.length === 0;
      vazio.hidden = lista.length > 0;
      vazio.textContent = g.podeAdicionar === true ? "Nenhum emote ainda. O primeiro é por sua conta." : "Nenhum emote ainda.";
      conta.textContent = `${ativos(g)} de ${g.limite ?? LIMITE_PADRAO}`;

      const lotado = cheio(g);
      nota.textContent = g.podeAdicionar !== true ? DONO_CUIDA : lotado ? "O grupo está cheio. Remova um para adicionar outro." : "";
      nota.hidden = nota.textContent === "";
      soEu.hidden = g.dono !== true;
      chave.setAttribute("aria-checked", String(g.todos === false));
      adicionar.hidden = g.podeAdicionar !== true;
      ligado(adicionar, !lotado);
      pe.hidden = soEu.hidden && adicionar.hidden; // a frase fica no corpo: rodapé vazio não aparece
      pintarExtras();

      // o que tinha o foco saiu (removido): o vizinho o recebe
      if (comFoco !== undefined && (document.activeElement === document.body || !caixa.contains(document.activeElement))) {
        const todos = botoesDaGrade();
        (todos.find((b) => b.dataset["foco"] === comFoco) ?? todos[Math.min(lugarDoFoco, todos.length - 1)] ?? titulo).focus();
      }
    };

    // ---- renomear, remover, denunciar ----

    const campoDoNome = (inicial: string, menosId: string | undefined, aoMudarNome: (valido: boolean) => void) => {
      const entrada = com(el("input", "campo"), { type: "text", id: "eg-nome", maxlength: "20", autocomplete: "off", spellcheck: "false", "aria-describedby": "eg-nome-erro eg-nome-codigo" });
      entrada.value = inicial;
      const erro = com(el("p", "erro-texto eg-erro-campo"), { id: "eg-nome-erro", role: "alert" });
      const codigo = com(el("p", "eg-codigo t-apoio"), { id: "eg-nome-codigo" });
      let tocado = false;
      const conferir = (doServidor?: string): boolean => {
        const nome = entrada.value;
        const falha = doServidor ?? erroDoNome(nome, agora(), menosId);
        const mostrar = falha !== null && (tocado || doServidor !== undefined || (inicial !== "" && menosId === undefined));
        erro.textContent = mostrar ? falha : "";
        entrada.setAttribute("aria-invalid", String(mostrar));
        const outro = falha === null ? outroGrupoComONome(nome, grupo) : null;
        codigo.textContent = outro === null ? (falha === null ? `Nas mensagens: :${nome}:` : "") : `${outro} já tem :${nome}:. Com dois iguais, nenhum aparece no menu.`;
        codigo.classList.toggle("atencao", outro !== null);
        aoMudarNome(falha === null);
        return falha === null;
      };
      entrada.addEventListener("input", () => {
        tocado = true;
        const limpo = entrada.value.toLowerCase().replace(/[\s-]+/g, "_"); // espaço e maiúscula viram o que vale, sem bronca
        if (limpo !== entrada.value) { const em = entrada.selectionStart; entrada.value = limpo; entrada.setSelectionRange(em, em); }
        conferir();
      });
      const bloco = el("div", "eg-campo", undefined, [com(el("label", "rotulo", "Nome"), { for: entrada.id }), entrada, erro, codigo]);
      return { bloco, entrada, conferir };
    };

    /** O formulário de uma ação sobre um emote: corpo, "Cancelar" e o verbo. */
    const perguntar = (nome: string, conteudo: readonly HTMLElement[], verbo: string, classe: string, fazer: (b: HTMLButtonElement) => void) => {
      titulo.textContent = nome;
      const enviar = com(el("button", classe, verbo), { type: "submit" });
      const cancelar = botao("Cancelar", "botao grande", () => ir({ tipo: "grade" }));
      const form = com(el("form", "eg-form", undefined, [...conteudo, el("div", "eg-botoes", undefined, [cancelar, enviar])]), { novalidate: "" });
      form.addEventListener("submit", (ev) => {
        ev.preventDefault();
        if (!ocupada && enviar.getAttribute("aria-disabled") !== "true") fazer(enviar);
      });
      corpo.replaceChildren(form);
      enviar.parentElement!.before(erroGeral);
      return { enviar, cancelar };
    };

    const emDestaque = (e: EmoteDoGrupo): HTMLElement => el("div", "eg-destaque", undefined, [figura(e), el("strong", "", `:${e.nome}:`)]);

    const vistaRenomear = (e: EmoteDoGrupo): void => {
      let enviar: HTMLButtonElement | null = null;
      const campo = campoDoNome(e.nome, e.id, (valido) => { if (enviar !== null) ligado(enviar, valido && campo.entrada.value !== e.nome); });
      ({ enviar } = perguntar(`Renomear :${e.nome}:`, [emDestaque(e), campo.bloco], "Renomear", "botao grande primario", (b) => {
        ocupada = true;
        ligado(b, false);
        b.textContent = "Renomeando…";
        const nome = campo.entrada.value;
        void pedir("renomear", { grupo, id: e.id, nome }).then((r) => {
          ocupada = false;
          if (fechado) { avisarDepois(r, `:${e.nome}: agora é :${nome}:`); return; }
          if (r.ok === true) { ir({ tipo: "grade" }, e.id); anunciar(`:${e.nome}: agora é :${nome}:`); return; }
          b.textContent = "Renomear";
          ligado(b, true);
          if (r.erro !== undefined && ERROS_DO_NOME.has(r.erro)) campo.conferir(r.texto); else errar(r.texto ?? FALHOU);
          campo.entrada.focus();
        });
      }));
      campo.conferir();
      campo.entrada.focus();
      campo.entrada.select();
    };

    const vistaRemover = (e: EmoteDoGrupo): void => {
      const aviso = el("p", "eg-texto", "As mensagens antigas com ele passam a mostrar o código.");
      const { cancelar } = perguntar(`Remover :${e.nome}:?`, [emDestaque(e), aviso], "Remover", "botao grande perigo", () => {
        ir({ tipo: "grade" }); // some na hora; se o servidor recusar, a releitura o traz de volta
        void pedir("remover", { grupo, id: e.id }).then((r) => {
          if (fechado) { avisarDepois(r, `:${e.nome}: removido`, `Não deu para remover :${e.nome}:. ${r.texto ?? FALHOU}`); return; }
          if (r.ok !== true) { errar(`Não deu para remover :${e.nome}:. ${r.texto ?? FALHOU}`); return; }
          anunciar(`:${e.nome}: removido`);
          void lerRemovidos();
        });
      });
      cancelar.focus(); // o Enter não pode apagar sem querer
    };

    const vistaDenunciar = (e: EmoteDoGrupo): void => {
      const escolhas = (estado?.categorias ?? []).map((c) => el("label", "eg-opcao", undefined, [
        com(el("input", ""), { type: "radio", name: "eg-categoria", value: c.codigo }), el("span", "", c.rotulo),
      ]));
      const grupoDeEscolhas = el("fieldset", "eg-opcoes", undefined, [el("legend", "rotulo", "O que há de errado?"), ...escolhas]);
      const texto = com(el("textarea", "campo eg-detalhes"), { id: "eg-detalhes", maxlength: "500", rows: "2" });
      let enviar: HTMLButtonElement | null = null;
      grupoDeEscolhas.addEventListener("change", () => { if (enviar !== null) ligado(enviar, true); });
      ({ enviar } = perguntar(`Denunciar :${e.nome}:`, [grupoDeEscolhas, com(el("label", "rotulo", "Detalhes (opcional)"), { for: texto.id }), texto], "Enviar denúncia", "botao grande primario", (b) => {
        const categoria = grupoDeEscolhas.querySelector<HTMLInputElement>("input:checked")?.value;
        if (categoria === undefined) return;
        ocupada = true;
        ligado(b, false);
        void pedir("denunciar", { grupo, id: e.id, categoria, ...(texto.value.trim() === "" ? {} : { texto: texto.value }) }).then((r) => {
          ocupada = false;
          const recebida = "Recebemos sua denúncia. Quem enviou não fica sabendo que foi você.";
          if (fechado) { avisarDepois(r, recebida); return; }
          if (r.ok !== true) { ligado(b, true); errar(r.texto ?? FALHOU); return; }
          ir({ tipo: "grade" }, e.id);
          avisar(recebida, "sucesso");
        });
      }));
      ligado(enviar, false);
      grupoDeEscolhas.querySelector<HTMLInputElement>("input")?.focus();
    };

    // ---- adicionar ----

    const arquivo = com(el("input", ""), { type: "file", accept: "image/png,image/jpeg,image/gif,image/webp", tabindex: "-1", "aria-hidden": "true" });
    arquivo.hidden = true;
    caixa.append(arquivo);
    arquivo.addEventListener("change", () => {
      const f = arquivo.files?.[0];
      arquivo.value = ""; // o mesmo arquivo de novo também vale
      if (f !== undefined) void receber(f);
    });
    let nomeDigitado: string | null = null;

    const soltar = (erro?: string): void => {
      titulo.textContent = "Adicionar emote";
      const area = botao("", "eg-soltar", () => arquivo.click(), "eg-soltar");
      area.append(icone("somar", 28), el("strong", "", "Escolher imagem"), el("span", "", "ou arraste para cá"), el("span", "t-nota", "PNG, JPEG, GIF ou WebP"));
      const falha = com(el("p", "erro-texto eg-erro-campo", erro ?? ""), { role: "alert" });
      const aoVivo = estado?.aoVivo === true ? [el("p", "eg-ao-vivo", undefined, [icone("aviso", 16), el("span", "", "Você está ao vivo. Preparar a imagem pode pesar um instante no jogo.")])] : [];
      corpo.replaceChildren(area, falha, ...aoVivo);
      area.focus();
    };

    const preparando = (): void => {
      corpo.replaceChildren(com(el("div", "eg-preparando", undefined, [el("span", "eg-vazio grande"), el("p", "", "Preparando a imagem…")]), { role: "status" }));
      titulo.focus();
    };

    async function receber(f: File): Promise<void> {
      if (vista.tipo !== "adicionar" || ocupada) return;
      const minha = ++serie;
      errar("");
      largarFonte(); // a imagem anterior sai
      preparando();
      try {
        const fonte = await decodificar(f);
        const vida = vidaDaFonte(fonte.quadros);
        if (minha !== serie) { vida.largar(); return; } // chegou tarde: ninguém vai usar
        largarFonte = vida.largar;
        const partes = await vida.usar(() => converter(fonte, { ajuste: "caber" }));
        if (minha !== serie) return;
        const quadrada = Math.abs(partes.recorte.largura - partes.recorte.altura) <= 1;
        revisar(fonte, vida, partes, quadrada, nomeDigitado ?? sugerirNome(f.name));
      } catch (e) {
        if (minha !== serie) return;
        soltar(e instanceof ErroDeImagem ? e.message : "Não deu para abrir essa imagem. Escolha outra.");
      }
    }

    const revisar = (fonte: Fonte, vida: ReturnType<typeof vidaDaFonte>, primeiras: Partes, quadrada: boolean, nome: string): void => {
      titulo.textContent = "Adicionar emote";
      let partes = primeiras;
      let convertendo = false;
      let enviar: HTMLButtonElement | null = null;
      let nomeBom = false;
      const conferirBotao = (): void => { if (enviar !== null && !ocupada) ligado(enviar, nomeBom && !convertendo); };
      const campo = campoDoNome(nome, undefined, (valido) => { nomeBom = valido; conferirBotao(); });
      campo.entrada.addEventListener("input", () => { nomeDigitado = campo.entrada.value; atualizarConversa(); });

      const imagem = (grande: boolean): HTMLImageElement => {
        const img = com(el("img", "emote"), { src: dados(grande ? partes.g : partes.p), alt: "" });
        const tira = grande ? partes.ga : partes.pa;
        if (tira !== undefined) Object.assign(img.dataset, { anim: dados(tira), quadros: String(partes.quadros), ms: String(partes.ms) });
        return img;
      };
      const previa = el("div", "eg-previa");
      const conversas = com(el("div", "eg-conversas"), { "aria-hidden": "true" });
      let andando: HTMLImageElement[] = [];
      const pintarImagens = (): void => {
        for (const i of andando) pararEmote(i);
        const grande = imagem(true);
        andando = [grande];
        previa.replaceChildren(grande);
        conversas.replaceChildren(...(["escuro", "claro"] as const).map((tema) => {
          const pequena = imagem(false), solta = imagem(false);
          andando.push(pequena, solta);
          return el("div", `eg-conversa ${tema}`, undefined, [
            el("span", "rc-texto", undefined, [el("strong", "", "Mimi"), document.createTextNode(" bora "), pequena]), el("span", "rc-texto so-emotes", undefined, [solta]),
          ]);
        }));
        if (estado?.animar !== false) requestAnimationFrame(() => { for (const i of andando) animarEmote(i); });
      };
      const atualizarConversa = (): void => { previa.setAttribute("aria-label", `Prévia de :${campo.entrada.value}:`); };
      previa.setAttribute("role", "img");

      const preencher = com(botao("", "interruptor", () => {
        if (convertendo || ocupada) return;
        const sim = preencher.getAttribute("aria-checked") !== "true";
        preencher.setAttribute("aria-checked", String(sim));
        convertendo = true;
        conferirBotao();
        previa.classList.add("eg-refazendo");
        const minha = serie;
        void vida.usar(() => converter(fonte, { ajuste: sim ? "preencher" : "caber" })).then((novas) => {
          if (minha !== serie) return;
          partes = novas;
          pintarImagens();
        }, (e) => {
          if (minha !== serie) return;
          preencher.setAttribute("aria-checked", String(!sim));
          errar(e instanceof ErroDeImagem ? e.message : FALHOU);
        }).finally(() => {
          convertendo = false;
          previa.classList.remove("eg-refazendo");
          conferirBotao();
        });
      }), { role: "switch", "aria-checked": "false", id: "eg-preencher" });
      const corte = quadrada ? [] : [el("div", "eg-preencher", undefined, [preencher, com(el("label", "", "Preencher o quadrado (corta as bordas)"), { for: preencher.id })])];
      const semAnimacao = fonte.semAnimacao ? [el("p", "t-apoio", "A animação deste arquivo não pôde ser lida: ele entra parado.")] : [];

      const trocar = botao("Trocar imagem", "botao grande", () => arquivo.click());
      enviar = com(el("button", "botao grande primario", "Adicionar"), { type: "submit" });
      const form = com(el("form", "eg-form", undefined, [
        el("div", "eg-revisar", undefined, [
          el("div", "eg-coluna", undefined, [previa, ...corte]),
          el("div", "eg-coluna eg-dados", undefined, [campo.bloco, el("span", "rotulo", "Na conversa"), conversas, ...semAnimacao]),
        ]),
        el("div", "eg-botoes", undefined, [el("p", "eg-quem-ve t-apoio", QUEM_VE), trocar, enviar]),
      ]), { novalidate: "" });
      form.addEventListener("submit", (ev) => {
        ev.preventDefault();
        if (ocupada || convertendo || !campo.conferir()) { campo.entrada.focus(); return; }
        void mandar(campo.entrada.value);
      });

      const mandar = async (nomeFinal: string): Promise<void> => {
        const b = enviar!;
        ocupada = true;
        errar("");
        ligado(b, false);
        ligado(trocar, false);
        campo.entrada.readOnly = true;
        b.textContent = "Adicionando…";
        const r = await enviarEmote(pedir, grupo, nomeFinal, partes);
        ocupada = false;
        if (fechado) { avisarDepois(r, `:${nomeFinal}: adicionado`); return; }
        if (r.ok === true) {
          piscar = r.id ?? null;
          nomeDigitado = null;
          ir({ tipo: "grade" }, r.id ?? undefined);
          anunciar(`:${nomeFinal}: adicionado`);
          return;
        }
        b.textContent = "Adicionar";
        campo.entrada.readOnly = false;
        ligado(trocar, true);
        conferirBotao();
        if (r.erro !== undefined && ERROS_DO_NOME.has(r.erro)) { campo.conferir(r.texto); campo.entrada.focus(); }
        else { errar(r.texto ?? FALHOU); b.focus(); }
      };

      corpo.replaceChildren(form);
      enviar.parentElement!.before(erroGeral);
      pintarImagens();
      atualizarConversa();
      campo.conferir();
      campo.entrada.focus();
      campo.entrada.select();
    };

    // ---- as vistas ----

    function ir(nova: Vista, foco?: string): void {
      if (ocupada) return;
      const antes = vista;
      vista = nova;
      serie++;
      largarFonte(); // sair do fluxo de adicionar (ou recomeçar) solta a imagem aberta
      errar("");
      pe.before(erroGeral);
      const naGrade = nova.tipo === "grade";
      caixa.dataset["vista"] = nova.tipo;
      voltar.hidden = naGrade;
      conta.hidden = !naGrade;
      if (!naGrade) pe.hidden = true;
      if (nova.tipo === "grade") {
        nomeDigitado = null;
        titulo.textContent = `Emotes de ${agora().nome}`;
        corpo.replaceChildren(nota, grade, vazio, extras);
        pintarGrade();
        const alvo = foco ?? ("emote" in antes ? antes.emote.id : undefined);
        const b = alvo === undefined ? undefined : botoesDaGrade().find((x) => x.dataset["foco"] === alvo);
        if (b !== undefined) { marcarParada(b); b.focus(); }
        else (adicionar.hidden || adicionar.getAttribute("aria-disabled") === "true" ? botoesDaGrade()[0] ?? titulo : adicionar).focus();
      } else if (nova.tipo === "adicionar") soltar();
      else if (nova.tipo === "renomear") vistaRenomear(nova.emote);
      else if (nova.tipo === "remover") vistaRemover(nova.emote);
      else vistaDenunciar(nova.emote);
    }

    pe.append(soEu, adicionar);
    fundo.addEventListener("mousedown", (e) => { if (e.target === fundo) e.preventDefault(); });
    fundo.addEventListener("click", (e) => { if (e.target === fundo && vista.tipo === "grade") fechar(); }); // na grade não há o que perder
    fundo.addEventListener("keydown", (e) => {
      e.stopPropagation(); // os atalhos das telas não valem com o painel aberto
      if (e.key === "Escape") {
        e.preventDefault();
        if (ocupada) return;
        if (vista.tipo === "grade") fechar(); else ir({ tipo: "grade" });
        return;
      }
      if (e.key !== "Tab") return;
      const focaveis = [...caixa.querySelectorAll<HTMLElement>("button, input:not([type='file']), textarea")]
        .filter((n) => n.tabIndex >= 0 && n.closest("[hidden]") === null);
      const i = focaveis.indexOf(document.activeElement as HTMLElement);
      const seguinte = focaveis[i < 0 ? (e.shiftKey ? focaveis.length - 1 : 0) : (i + (e.shiftKey ? -1 : 1) + focaveis.length) % focaveis.length];
      e.preventDefault();
      seguinte?.focus();
    });
    // arrastar um arquivo vale no painel inteiro; fora dele o navegador abriria a imagem no lugar do app
    const temArquivo = (e: DragEvent): boolean => e.dataTransfer?.types.includes("Files") === true;
    fundo.addEventListener("dragover", (e) => {
      if (!temArquivo(e)) return;
      e.preventDefault();
      const g = agora();
      const aceita = g.podeAdicionar === true && !cheio(g) && !ocupada;
      e.dataTransfer!.dropEffect = aceita ? "copy" : "none";
      caixa.classList.toggle("eg-arrastando", aceita);
    });
    fundo.addEventListener("dragleave", (e) => { if (!fundo.contains(e.relatedTarget as Node | null)) caixa.classList.remove("eg-arrastando"); });
    fundo.addEventListener("drop", (e) => {
      if (!temArquivo(e)) return;
      e.preventDefault();
      caixa.classList.remove("eg-arrastando");
      const f = e.dataTransfer?.files[0];
      const g = agora();
      if (f === undefined || ocupada || g.podeAdicionar !== true || cheio(g)) return;
      if (vista.tipo !== "adicionar") ir({ tipo: "adicionar" });
      void receber(f);
    });

    document.body.append(fundo);
    if (raiz !== null) raiz.inert = true;
    const dono = agora().dono === true;
    if (dono) marcados = new Set((agora().emotes ?? []).filter((e) => e.novo).map((e) => e.id));
    caixa.dataset["leve"] = estado?.animar === false ? "1" : "";
    ir({ tipo: "grade" });
    if (direto && agora().podeAdicionar === true && !cheio(agora())) ir({ tipo: "adicionar" });
    void pedir("abrir", { grupo });
    if (dono) {
      if (marcados.size > 0) void pedir("visto", { grupo });
      void lerRemovidos();
    }

    return {
      grupo,
      esconder(sim) {
        fundo.hidden = sim;
        if (raiz !== null) raiz.inert = !sim;
      },
      atualizar() {
        const g = grupoDe(grupo);
        if (g === undefined || g.situacao === "sem" || g.emotes === undefined) { fechar(); return; } // saí do grupo ou o recurso foi desligado
        caixa.dataset["leve"] = estado?.animar === false ? "1" : "";
        // nas outras vistas não se refaz nada: o que a pessoa digitou fica
        if (vista.tipo === "grade") { titulo.textContent = `Emotes de ${g.nome}`; pintarGrade(); }
      },
      fechar,
    };
  }

  return {
    linha(grupo) {
      const no = el("div", "eg-linha");
      no.hidden = true;
      linhas.set(grupo, { no, marca: SEM_NADA });
      pintarLinha(grupo); // na hora, para o cartão novo não pular de altura
      return no;
    },
    mostrar() {
      if (!ligada) {
        ligada = true;
        modulo.aoMudar(desenhar);
      }
      painel?.esconder(false);
      aVista = true;
      void modulo.obter().then(desenhar, () => {}); // sem o módulo (navegador ou app antigo), nada aparece
      atenderPedido();
    },
    esconder() { aVista = false; painel?.esconder(true); },
  };
}

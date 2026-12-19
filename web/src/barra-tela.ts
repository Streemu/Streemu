// A barra lateral da casca (spec 047, seções 3 e 3.1; plano 048, F8a e F8b): logo e recolher, Transmitir ("Sua transmissão" na live), Início, "Assistindo (N)", Cinema/Arquivos/Insígnias, o cabeçalho
// "Amigos · grupo" com a lista, a fileira de Avisos/Marcar problema/Atualizar e o rodapé com o próprio perfil e a engrenagem. Só desenha e avisa quem a usa; os dados do perfil vêm do armazém da F7
// (uma fonte só da lista, do cartão e das molduras) e o resto do estado, do `motor.barra` (no app, a ponte; no navegador, o motor falso). Nenhum texto do app vira HTML.
//
// Dois modos. No NAVEGADOR (motor falso, `?tela=casca`) a barra decide sozinha o recolhido (lembrança) e o hover, como na F8a. No APP (`peloApp`) quem decide é o app: a largura da janelinha da barra,
// o recolhido (`barra.recolher`), o hover por cima do conteúdo (o app vê o mouse) e a vista marcada; a página só desenha o estado que o app manda e pede o espaço do cartão (`barra.hover`).

import {
  acoesDoCartao, agruparAmigos, descricaoDoAmigo, detalheDaTransmissao, deveFecharOCartao, devePiscarOSelo, estadoPadraoDaBarra, naLive, gravarRecolhida, itensVisiveis, lerHover, lerRecolhida, mesmoEstado,
  percentualDeXp, pontoDaEngrenagem, quantasInsigniasNovas, rotuloDaEngrenagem, rotuloDosAvisos, rotuloNv, tituloDoOffline, type ItemDaBarra, type Lembranca,
} from "./barra-modelo";
import { abrirCartaoDePerfil, type CartaoAberto } from "./cartao-perfil";
import type { DestinoDoApp, EstadoDaBarra, Motor, PessoaDoPerfil, RetanguloCss } from "./contrato";
import { com, el } from "./dom";
import { icone } from "./icones";
import { nomeDoSelo } from "./fichario-revelacao-modelo";
import { dicaDoXp, percentualDoXp } from "./nivel-modelo";
import { pintarXp } from "./nivel-xp";
import { chavesNovas } from "./novidades-tela";
import type { ArmazemDoPerfil } from "./perfil-estado";
import { cliqueNoCartao, destinoDaAncora, insigniaEmUso, temNivelDaConta } from "./perfil-modelo";
import { avatarComMoldura, insigniaComMoldura } from "./perfil-pecas";

/** Para onde a barra leva na tela do navegador (a casca de prova): um item da barra ou a engrenagem. */
export type DestinoDaBarra = ItemDaBarra | "configuracoes";

export interface OpcoesDaBarra {
  readonly motor: Motor;
  /** Nulo no motor do navegador (sem Perfil): a barra mostra os itens e o rodapé sem pessoa. */
  readonly armazem: ArmazemDoPerfil | null;
  readonly lembranca: Lembranca;
  /** Dentro do app (a segunda WebView2): o app manda o estado e decide a largura; a barra pede tudo pelo `motor.barra`. */
  readonly peloApp?: boolean;
  /** A pessoa escolheu um destino (a barra já fechou o hover). No app o dono o repassa a `barra.ir`; no navegador a casca de prova mostra a tela. */
  readonly aoIr: (destino: DestinoDoApp, extra?: { readonly retangulo?: RetanguloCss; readonly id?: string; readonly categoria?: "perfil" }) => void;
  /** O chip "Assistir" de quem está ao vivo (no app é `sala.assistir`; no motor falso só registra). */
  readonly aoAssistir: (pessoa: PessoaDoPerfil) => void;
  /** "Ver fichário" no cartão (a barra já fechou o cartão e o hover). */
  readonly aoVerFichario: (pessoa: PessoaDoPerfil) => void;
  /** Convidar e Enviar arquivo, os botões do cartão de um amigo. */
  readonly aoAcaoDoCartao?: (id: "convidar" | "enviar", pessoa: PessoaDoPerfil) => void;
}

export interface BarraLateral {
  /** O trilho: ocupa a coluna da esquerda da casca. */
  readonly elemento: HTMLElement;
  /** Qual item está à vista (aria-current); nulo = nenhum da barra (Novidades, por exemplo). Só vale no navegador: no app a vista vem do estado. */
  marcarAtivo(destino: DestinoDaBarra | null): void;
  /** Fecha a barra aberta por hover e o cartão (a troca de tela chama antes de mostrar a nova). */
  fecharTudo(): void;
  /** Lê de novo o ponto da engrenagem (diagnóstico e novidades vistas). */
  atualizarPonto(): Promise<void>;
  /** Devolve o foco ao que abriu o fichário (a linha do amigo ou o avatar); sem ele, a engrenagem. */
  devolverFoco(): void;
  /** Lê o estado do app e começa a escutar as mudanças; devolve quando o primeiro desenho com ele saiu. */
  iniciar(): Promise<void>;
  /** Solta os ouvintes. */
  desmontar(): void;
}

/** A lembrança do navegador: o localStorage, sem quebrar se ele estiver bloqueado. No app o recolhido é do app (`barra.recolher`), não desta lembrança. */
export function lembrancaDoNavegador(): Lembranca {
  return {
    ler(chave) { try { return globalThis.localStorage.getItem(chave); } catch { return null; } },
    gravar(chave, valor) { try { globalThis.localStorage.setItem(chave, valor); } catch { /* sem onde guardar: a barra só não lembra */ } },
  };
}

/** O motor do navegador não tem Perfil: a frase fica fixa (a barra não espera uma leitura que não vem). */
export const FRASE_SEM_PERFIL = "O perfil não está disponível aqui.";

const ATRASO_ABRIR = 140;
const ATRASO_FECHAR = 160;
/**
 * Largura do cartão (360) mais o respiro dos lados. A FONTE é o app (`LarguraDoCartaoDaBarra` em MainForm.BarraWeb.cs): é ele quem dimensiona a janelinha, então o valor tem de ser o mesmo; aqui a espera só confere
 * que a janelinha já cresceu (com uma folga de 2 px por causa do arredondamento de dp para pixel).
 */
const LARGURA_DO_CARTAO = 380;
const FOLGA_DO_ARREDONDAMENTO = 2;

function nomeNaCor(p: Pick<PessoaDoPerfil, "apelido" | "cor">, classe: string): HTMLElement {
  const n = el("span", `nome ${classe}`, p.apelido);
  if (p.cor !== null) n.dataset["cor"] = p.cor;
  return n;
}

const retanguloDe = (b: HTMLElement): RetanguloCss => {
  const r = b.getBoundingClientRect();
  return { x: Math.round(r.left), y: Math.round(r.top), largura: Math.round(r.width), altura: Math.round(r.height) };
};

export function criarBarraLateral(o: OpcoesDaBarra): BarraLateral {
  const { motor, armazem, lembranca } = o;
  const peloApp = o.peloApp === true;
  const trilho = el("div", "casca-trilho");
  const barra = com(el("aside", "barra"), { "aria-label": "Barra lateral" });
  trilho.append(barra);
  if (peloApp) trilho.dataset["peloApp"] = "1";

  let est: EstadoDaBarra = estadoPadraoDaBarra();
  /**
   * O selo de insígnias novas acabou de aparecer (ou crescer) fora da live: ele pisca uma vez (900 ms, igual ao keyframe do barra.css). A barra se redesenha por qualquer mudança (o perfil chega, o hover), e cada desenho
   * recria o elemento; por isso o instante do começo fica guardado e o desenho de dentro da janela continua a animação de onde ela estava (`animation-delay` negativo), em vez de cortá-la ou repeti-la.
   */
  let piscaDesde: number | null = null;
  const DURACAO_DO_PISCA = 900;
  const piscando = (): number | null => {
    if (piscaDesde === null) return null;
    const passou = performance.now() - piscaDesde;
    if (passou >= DURACAO_DO_PISCA) { piscaDesde = null; return null; }
    return passou;
  };
  let recolhidaLocal = lerRecolhida(lembranca);
  const hoverLigado = lerHover(lembranca);
  let porHoverLocal = false;
  let offlineAberto = false;
  let ativoLocal: DestinoDaBarra | null = null;
  let ponto: ReturnType<typeof pontoDaEngrenagem> = null;
  let cartao: CartaoAberto | null = null;
  let abrindoCartao = false;
  let mouseDentro = false;
  let temporizador: ReturnType<typeof setTimeout> | null = null;
  let origemDoFoco: string | null = null;
  let saidasDoPonto = 0;
  let aplicadoDoPonto = 0;

  const limpaTemporizador = (): void => { if (temporizador !== null) { clearTimeout(temporizador); temporizador = null; } };
  /** A barra está desenhada aberta (com rótulos)? No app: não recolhida ou aberta por cima pelo app; no navegador: a lembrança ou o hover local. */
  const aberta = (): boolean => (peloApp ? !est.recolhida || est.hover : !recolhidaLocal || porHoverLocal); // com a barra recolhida o cartão abre AO LADO do trilho: a página segue desenhando o trilho (a janelinha é larga, a barra não)
  const recolhidaAgora = (): boolean => (peloApp ? est.recolhida : recolhidaLocal);
  const vistaAtiva = (): string | null => (peloApp ? est.vista : ativoLocal);

  function aplicarEstado(): void {
    trilho.dataset["estado"] = aberta() ? (recolhidaAgora() ? "hover" : "aberta") : "recolhida";
    trilho.dataset["largo"] = peloApp && cartao !== null && aberta() ? "1" : "0"; // largo = a barra aberta numa janelinha de barra + cartão; o trilho segue do tamanho do trilho
  }

  function fecharHover(): void {
    limpaTemporizador();
    if (peloApp || !porHoverLocal) return; // no app o hover é do app
    porHoverLocal = false;
    aplicarEstado();
  }

  /**
   * No app o cartão é uma camada por cima da tela: a janelinha da barra é larga, mas o app só deixa à vista a barra e o retângulo do cartão (a tela de baixo aparece no resto). Quem sabe onde o cartão está é esta
   * página, então ela o diz ao app a cada vez que ele é posto ou cresce (o fichário chegou); só manda o que mudou.
   */
  let retanguloInformado = "";
  function informarOndeEstaOCartao(r: DOMRect): void {
    if (!peloApp || motor.barra === undefined) return;
    const teto = (n: number): number => Math.min(20000, Math.max(0, Math.round(n)));
    const retangulo = { x: teto(r.left), y: teto(r.top), largura: teto(Math.ceil(r.width)), altura: teto(Math.ceil(r.height)) };
    const chave = JSON.stringify(retangulo);
    if (chave === retanguloInformado) return;
    retanguloInformado = chave;
    void motor.barra.barraHover(true, retangulo).catch(() => undefined);
  }

  function fecharCartao(): void {
    cartao?.fechar(); // o aoFechar do cartão devolve o espaço (barra.hover aberta:false)
    cartao = null;
  }

  /** Espera a janelinha da barra crescer até o cartão caber (o app a redimensiona; o `resize` chega depois). Passa do prazo e segue: o cartão se ajusta ao que houver. */
  async function esperarLargura(): Promise<void> {
    const limite = Date.now() + 400;
    // espera a janelinha crescer E o app confirmar o espaço no estado (`cartao`): o aceite do `barra.hover` sai antes da checagem adiada dele, que pode recusar
    while ((document.documentElement.clientWidth < barra.offsetWidth + LARGURA_DO_CARTAO - FOLGA_DO_ARREDONDAMENTO || !est.cartao) && Date.now() < limite) await new Promise<void>((r) => requestAnimationFrame(() => r()));
  }

  /** Cada âncora (avatar do rodapé, linha de amigo) abre o cartão dela; clicar de novo na mesma fecha. O mesmo comportamento do Perfil das Configurações. */
  async function abrirParaAncora(ancora: HTMLElement, id: string, pessoa: PessoaDoPerfil | null): Promise<void> {
    if (armazem === null || abrindoCartao) return;
    if (cliqueNoCartao(cartao?.pessoaId ?? null, id) === "fechar") { fecharCartao(); return; }
    fecharCartao();
    if (peloApp && motor.barra !== undefined) {
      abrindoCartao = true;
      let aceitou = false;
      try { aceitou = await motor.barra.barraHover(true); } catch { aceitou = false; } finally { abrindoCartao = false; }
      if (!aceitou) { // vídeo na tela, menu aberto...: a barra não pode crescer por cima. Amigo cai no menu de sempre; o próprio cartão, nas Configurações > Perfil
        if (pessoa !== null && !pessoa.eu) o.aoIr("menuAmigo", { id: pessoa.id });
        else o.aoIr("configuracoes", { categoria: "perfil" });
        return;
      }
      cartao = null;
      aplicarEstado();
      if (aberta()) trilho.dataset["largo"] = "1";
      await esperarLargura();
      if (!est.cartao) { // o app aceitou na hora mas recusou na checagem adiada (vídeo entrou, menu abriu): sem espaço o cartão não abre; o menu de sempre faz o papel
        trilho.dataset["largo"] = "0";
        aplicarEstado();
        void motor.barra.barraHover(false).catch(() => undefined);
        if (pessoa !== null && !pessoa.eu) o.aoIr("menuAmigo", { id: pessoa.id });
        else o.aoIr("configuracoes", { categoria: "perfil" });
        return;
      }
    }
    retanguloInformado = "";
    const alvo = ancora.isConnected ? ancora : barra.querySelector<HTMLElement>(`[data-abre-cartao="${CSS.escape(id)}"]`);
    if (alvo === null) { if (peloApp) void motor.barra?.barraHover(false).catch(() => undefined); return; }
    cartao = abrirCartaoDePerfil({
      armazem, ancora: alvo, pessoaId: id, daBarra: true, aoPosicionar: informarOndeEstaOCartao,
      aoVerFichario: (p) => { origemDoFoco = (document.activeElement as HTMLElement | null)?.dataset["foco"] ?? null; cartao = null; fecharHover(); if (peloApp) void motor.barra?.barraHover(false).catch(() => undefined); aplicarEstado(); o.aoVerFichario(p); },
      aoFechar: () => {
        cartao = null;
        if (peloApp) { void motor.barra?.barraHover(false).catch(() => undefined); aplicarEstado(); }
        else if (!mouseDentro) fecharHover();
      },
      acoes: (p) => acoesDoCartao(est, p),
      aoAcao: (acao, p) => { if (acao === "convidar" || acao === "enviar") o.aoAcaoDoCartao?.(acao, p); },
    });
    aplicarEstado();
  }

  /** A barra se desenha de novo: o cartão aberto passa à âncora nova (a mesma pessoa). */
  function religarAncora(): void {
    if (cartao === null) return;
    const nova = barra.querySelector<HTMLElement>(`[data-abre-cartao="${CSS.escape(cartao.pessoaId)}"]`);
    if (destinoDaAncora(nova !== null) === "fechar" || nova === null) fecharCartao(); // a pessoa foi para o grupo recolhido: sem âncora na tela, o cartão fecha
    else cartao.trocarAncora(nova);
  }

  function ir(destino: DestinoDoApp, extra?: { readonly retangulo?: RetanguloCss; readonly id?: string; readonly categoria?: "perfil" }): void {
    fecharCartao();
    fecharHover(); // antes de qualquer troca de tela
    if (!peloApp && (destino === "inicio" || destino === "transmitir" || destino === "assistindo" || destino === "cinema" || destino === "arquivos" || destino === "mumu" || destino === "configuracoes")) {
      ativoLocal = destino;
      desenhar();
    }
    o.aoIr(destino, extra);
  }

  // ---------------------------------------------------------------- as peças

  function topo(): HTMLElement {
    // o logo de verdade (gato dormindo + nome): imagem de fundo do CSS (data:, sem baixar nada); o nome continua acessível pelo role=img
    const logo = el("span", "barra-logo", undefined, [com(el("span", "barra-logo-img"), { role: "img", "aria-label": "Streemu" })]);
    const aberto = !recolhidaAgora();
    const recolher = com(el("button", "barra-icone barra-recolher", undefined, [icone(aberto ? "setaEsquerda" : "setaDireita", 18)]), {
      type: "button", "aria-label": aberto ? "Recolher a barra" : "Abrir a barra", "aria-expanded": String(aberto), title: aberto ? "Recolher a barra" : "Manter a barra aberta", "data-foco": "recolher",
    });
    recolher.addEventListener("click", () => {
      if (peloApp) { void motor.barra?.barraRecolher(!est.recolhida).catch(() => undefined); return; } // o app responde com o estado novo (barra.mudou)
      recolhidaLocal = !recolhidaLocal;
      gravarRecolhida(lembranca, recolhidaLocal);
      fecharHover();
      aplicarEstado();
      desenhar();
    });
    return el("div", "barra-topo", undefined, [logo, recolher]);
  }

  function itemDaBarra(i: ReturnType<typeof itensVisiveis>[number]): HTMLElement {
    const vivo = i.id === "transmitir" && est.suaTransmissao !== null;
    const filhos: Node[] = [icone(i.icone, 22), el("span", "barra-rotulo", i.rotulo)];
    if (i.selo !== null) {
      const passou = i.nomeAcessivel !== undefined ? piscando() : null;
      const selo = el("span", passou !== null ? "barra-selo pisca" : "barra-selo", i.selo);
      if (passou !== null) selo.style.animationDelay = `-${Math.round(passou)}ms`;
      filhos.push(selo);
    }
    const rotuloAcessivel = vivo && est.suaTransmissao !== null ? `${i.rotulo}, ${detalheDaTransmissao(est.suaTransmissao)}` : i.nomeAcessivel ?? (i.selo !== null ? `${i.rotulo}, ${i.selo}` : i.rotulo);
    const b = com(el("button", `barra-item${i.id === "transmitir" ? " destaque" : ""}${vivo ? " ao-vivo" : ""}`, undefined, filhos), { type: "button", title: rotuloAcessivel, "aria-label": rotuloAcessivel, "data-foco": `item-${i.id}` });
    b.style.height = `${i.altura}px`; // Transmitir 42, os outros 36 (047 §3)
    if (vistaAtiva() === i.id) b.setAttribute("aria-current", "page");
    b.addEventListener("click", () => ir(i.id));
    return b;
  }

  /** Sua transmissão: o item e, logo abaixo, a linha do jogo e dos espectadores com "Minha live" (a prévia) e "Encerrar live". */
  function blocoDaTransmissao(item: HTMLElement): HTMLElement {
    const t = est.suaTransmissao;
    if (t === null) return item;
    const minha = com(el("button", "barra-mini", undefined, [icone("olho", 16), el("span", "barra-mini-rotulo", t.minhaLiveAberta ? "Fechar prévia" : "Minha live")]), {
      type: "button", title: t.minhaLiveAberta ? "Fechar a prévia da sua live" : "Ver a prévia da sua live", "aria-label": t.minhaLiveAberta ? "Fechar a prévia da sua live" : "Ver a prévia da sua live", "aria-pressed": String(t.minhaLiveAberta), "data-foco": "minha-live",
    });
    minha.addEventListener("click", () => ir("minhaLive"));
    const encerrar = com(el("button", "barra-mini perigo", undefined, [icone("falha", 16), el("span", "barra-mini-rotulo", "Encerrar live")]), { type: "button", title: "Encerrar a sua live", "aria-label": "Encerrar a sua live", "data-foco": "encerrar-live" });
    encerrar.addEventListener("click", () => ir("encerrarLive"));
    return el("div", "barra-transmissao", undefined, [item, el("p", "barra-detalhe t-apoio", detalheDaTransmissao(t)), el("div", "barra-minis", undefined, [minha, encerrar])]);
  }

  function itens(): HTMLElement {
    const nav = com(el("nav", "barra-itens"), { "aria-label": "Telas" });
    for (const i of itensVisiveis(est)) {
      const botao = itemDaBarra(i);
      nav.append(i.id === "transmitir" ? blocoDaTransmissao(botao) : botao);
    }
    return nav;
  }

  function linhaDeAmigo(p: PessoaDoPerfil, molduras: Readonly<Record<number, string>>): HTMLElement {
    const vivo = p.aoVivo === true;
    const estado = vivo ? "" : p.online ? "online" : "offline";
    const b = com(el("button", "barra-amigo"), { type: "button", "aria-haspopup": "dialog", "data-abre-cartao": p.id, "data-foco": `amigo-${p.id}`, "aria-label": descricaoDoAmigo(p), title: p.apelido });
    b.classList.toggle("offline", !p.online && !vivo);
    const nv = rotuloNv(p.nivelConta);
    b.append(
      avatarComMoldura(p, molduras, 36),
      el("span", "barra-amigo-texto", undefined, [
        el("span", "barra-amigo-nome", undefined, [nomeNaCor(p, "barra-amigo-apelido"), ...(nv !== null ? [el("span", "etiqueta-nv", nv)] : [])]),
        el("span", `barra-amigo-estado t-apoio${estado === "online" ? " online" : ""}`, estado), // a classe só pinta a bolinha verde do "online"
      ]),
    );
    // a insígnia equipada fecha a linha à direita, com a moldura do nível; só com arte, e a dica é só o nome (como a lista do WinForms; o leitor de tela o ouve na descrição da linha)
    if (p.insignia !== null && p.insigniaNome !== undefined && p.insigniaNome !== "" && typeof p.insigniaArte === "string" && p.insigniaArte !== "") {
      const nivel = p.nivel !== null && p.nivel > 0 ? Math.trunc(p.nivel) : 0;
      b.append(com(el("span", "barra-amigo-insignia", undefined, [insigniaComMoldura({ arte: p.insigniaArte, nivel, moldura: null }, molduras, 36)]), { title: p.insigniaNome, "aria-hidden": "true" }));
    }
    b.addEventListener("click", () => { void abrirParaAncora(b, p.id, p); });
    const li = el("li", "barra-amigo-item", undefined, [b]);
    if (vivo) {
      // o chip fica ao lado do botão da linha (botão dentro de botão não vale) e ocupa o lugar da linha de status
      const vendo = p.assistindo === true;
      const chip = com(el("button", `barra-assistir${vendo ? " vendo" : ""}`, vendo ? "Assistindo" : "Assistir"), {
        type: "button", "aria-label": vendo ? `Fechar a live de ${p.apelido}` : `Assistir a live de ${p.apelido}`, "aria-pressed": String(vendo), "data-foco": `assistir-${p.id}`,
      });
      chip.addEventListener("click", () => o.aoAssistir(p));
      li.append(chip);
    }
    return li;
  }

  function cabecalho(): HTMLElement {
    const cab = el("div", "barra-amigos-cab");
    if (est.filtroGrupo !== null) {
      // "Amigos" e a seta nunca cortam; só o nome do grupo leva as reticências (o nome inteiro está no title e no aria-label)
      const grupo = est.filtroGrupo;
      const texto = el("span", "barra-seletor-texto", undefined, [el("span", "barra-seletor-amigos", "Amigos"), ...(grupo !== "" ? [el("span", "barra-seletor-grupo", `· ${grupo}`)] : [])]);
      const rotuloDoFiltro = grupo !== "" ? `Filtrar amigos por grupo: ${grupo}` : "Filtrar amigos por grupo";
      const seletor = com(el("button", "barra-seletor", undefined, [texto, icone("setaBaixo", 14)]), {
        type: "button", "aria-haspopup": "menu", "aria-label": rotuloDoFiltro, title: rotuloDoFiltro, "data-foco": "filtro-grupo",
      });
      seletor.addEventListener("click", () => ir("filtroGrupo", { retangulo: retanguloDe(seletor) }));
      cab.append(seletor);
    } else cab.append(el("h3", "barra-secao", "Amigos"));
    if (est.itens.grupos) {
      const gerir = com(el("button", "barra-icone barra-grupos", undefined, [icone("grupos", 18)]), { type: "button", "aria-label": "Gerenciar grupos", title: "Gerenciar grupos", "data-foco": "grupos" });
      if (vistaAtiva() === "grupos") gerir.setAttribute("aria-current", "page");
      gerir.addEventListener("click", () => ir("grupos"));
      cab.append(gerir);
    }
    return cab;
  }

  function amigos(): HTMLElement {
    const estado = armazem?.estado();
    const molduras = estado?.molduras ?? {};
    const g = agruparAmigos(estado?.membros ?? []);
    const secao = com(el("section", "barra-amigos"), { "aria-label": "Amigos" });
    // o cabeçalho (seletor de grupo) fica fixo; só a lista rola, numa caixa que no trilho tem sempre um número inteiro de avatares (nunca um cortado ao meio, barra-amigos-rolagem em barra.css)
    secao.append(cabecalho());
    const rolagem = el("div", "barra-amigos-rolagem");
    secao.append(el("div", "barra-amigos-caixa", undefined, [rolagem]));
    const ul = el("ul", "barra-lista");
    for (const p of [...g.aoVivo, ...g.online]) ul.append(linhaDeAmigo(p, molduras));
    rolagem.append(ul);
    if (g.offline.length > 0) {
      const idLista = "barra-offline";
      // no trilho o título some e fica o "+N" (o nome acessível é sempre o título, pelo aria-label)
      const cab = com(el("button", "barra-offline-cab", undefined, [icone(offlineAberto ? "setaBaixo" : "setaDireita", 14), el("span", "barra-offline-titulo", tituloDoOffline(g.offline.length)), el("span", "barra-offline-n", `+${g.offline.length}`)]), {
        type: "button", "aria-expanded": String(offlineAberto), "aria-controls": idLista, "aria-label": tituloDoOffline(g.offline.length), title: tituloDoOffline(g.offline.length), "data-foco": "offline",
      });
      cab.addEventListener("click", () => { offlineAberto = !offlineAberto; desenhar(); });
      rolagem.append(cab);
      const lista = com(el("ul", "barra-lista"), { id: idLista });
      lista.hidden = !offlineAberto;
      if (offlineAberto) for (const p of g.offline) lista.append(linhaDeAmigo(p, molduras));
      rolagem.append(lista);
    }
    return secao;
  }

  /** Avisos (o sino e a Atividade recente, no mesmo menu), Marcar problema e, só com versão nova, Atualizar. */
  function fileira(): HTMLElement {
    const f = el("div", "barra-fileira");
    const rotuloAvisos = est.avisos.silenciado ? `Avisos silenciados: ${rotuloDosAvisos(est.avisos)}` : est.avisos.atividadeNova ? "Avisos: há atividade nova do grupo" : "Avisos";
    const avisos = com(el("button", "barra-icone barra-avisos", undefined, [icone(est.avisos.silenciado ? "sinoMudo" : "sino", 20)]), { type: "button", "aria-haspopup": "menu", "aria-label": rotuloAvisos, title: rotuloAvisos, "data-foco": "avisos" });
    if (est.avisos.atividadeNova) avisos.append(el("span", "barra-ponto novidade"));
    avisos.addEventListener("click", () => ir("avisos", { retangulo: retanguloDe(avisos) }));
    const problema = com(el("button", "barra-icone", undefined, [icone("problema", 20)]), { type: "button", "aria-label": "Marcar problema", title: "Marcar problema (avisa o diagnóstico)", "data-foco": "problema" });
    problema.addEventListener("click", () => ir("marcarProblema"));
    f.append(avisos, problema);
    if (est.atualizacao) {
      const atualizar = com(el("button", "barra-icone barra-atualizar", undefined, [icone("atualizar", 20)]), { type: "button", "aria-label": "Atualizar o Streemu agora", title: "Há versão nova: atualizar agora", "data-foco": "atualizar" });
      atualizar.addEventListener("click", () => ir("atualizar"));
      f.append(atualizar);
    }
    return f;
  }

  function rodape(): HTMLElement {
    const estado = armazem?.estado();
    const proprio = estado?.proprio ?? null;
    const linha = el("div", "barra-rodape");
    const engrenagem = com(el("button", "barra-icone barra-engrenagem", undefined, [icone("ajustes", 20)]), { type: "button", "aria-label": rotuloDaEngrenagem(ponto), title: rotuloDaEngrenagem(ponto), "data-foco": "engrenagem" });
    if (vistaAtiva() === "configuracoes") engrenagem.setAttribute("aria-current", "page");
    if (ponto !== null) engrenagem.append(el("span", `barra-ponto ${ponto}`));
    engrenagem.addEventListener("click", () => ir("configuracoes"));
    if (proprio === null) {
      const aviso = armazem === null ? el("span", "barra-eu-vazio t-apoio", FRASE_SEM_PERFIL)
        : estado?.erro ? com(el("span", "barra-eu-vazio erro-texto", estado.erro), { role: "alert" }) : el("span", "barra-eu-vazio t-apoio", "Lendo o seu perfil...");
      linha.append(aviso, engrenagem);
      return linha;
    }
    const eu = proprio.eu;
    const nv = rotuloNv(eu.nivelConta);
    const novas = quantasInsigniasNovas(est);
    const avatar = com(el("button", "barra-eu-avatar", undefined, [avatarComMoldura(eu, estado?.molduras ?? {}, 36), ...(novas > 0 ? [el("span", "barra-ponto insignias")] : [])]), {
      type: "button", "aria-label": novas > 0 ? `Abrir o seu cartão, ${eu.apelido}, ${nomeDoSelo(novas)}` : `Abrir o seu cartão, ${eu.apelido}`, "aria-haspopup": "dialog", "data-abre-cartao": eu.id || "eu", "data-foco": "eu",
    });
    avatar.addEventListener("click", () => { void abrirParaAncora(avatar, eu.id || "eu", eu); });
    // com o XP em números (só a própria conta liberada): o detalhe vai na dica e no leitor de tela, a tela fica só com "Nv N" e a barra; sem ele, só a porcentagem de sempre
    const dadosDeXp = proprio.xp ?? null;
    const pct = Math.round(dadosDeXp !== null ? percentualDoXp(dadosDeXp) : percentualDeXp(proprio.fracaoConta));
    const xp = com(el("div", "barra-xp", undefined, [el("span", "barra-xp-cheio")]), { role: "progressbar", "aria-label": dadosDeXp !== null ? dicaDoXp(dadosDeXp) : "Progresso do nível da conta", "aria-valuemin": "0", "aria-valuemax": "100", "aria-valuenow": String(pct) });
    pintarXp(xp.firstElementChild as HTMLElement, "barra", dadosDeXp, proprio.fracaoConta);
    const texto = el("div", "barra-eu-texto", undefined, [
      el("span", "barra-amigo-nome", undefined, [nomeNaCor(eu, "barra-amigo-apelido"), ...(nv !== null ? [el("span", "etiqueta-nv", nv)] : [])]),
      ...(temNivelDaConta(eu.nivelConta, dadosDeXp) ? [xp] : []), // sem nível (sem a chave das insígnias) não há barra
    ]);
    if (dadosDeXp !== null) texto.title = dicaDoXp(dadosDeXp);
    const emUso = insigniaEmUso(proprio.insignias, eu.insignia);
    linha.append(avatar, texto, engrenagem);
    if (emUso !== null) {
      // a insígnia abre o mesmo cartão do avatar (ancorado nele); o CartaoDaInsignia fica para depois
      const ins = com(el("button", "barra-insignia", undefined, [insigniaComMoldura(emUso, estado?.molduras ?? {}, 32)]), { type: "button", "aria-label": `Insígnia em uso: ${emUso.nome}. Abrir o seu cartão.`, title: emUso.nome, "aria-haspopup": "dialog", "data-abre-cartao": eu.id || "eu", "data-foco": "insignia" });
      ins.addEventListener("click", () => { void abrirParaAncora(avatar, eu.id || "eu", eu); });
      linha.append(ins);
    }
    return linha;
  }

  function desenhar(): void {
    aplicarEstado();
    const foco = (document.activeElement as HTMLElement | null)?.dataset["foco"];
    const dentro = barra.contains(document.activeElement);
    const rolagem = barra.querySelector<HTMLElement>(".barra-amigos-rolagem")?.scrollTop ?? 0; // o redesenho recria a lista: sem isto a rolagem voltaria ao topo
    barra.replaceChildren(topo(), itens(), amigos(), fileira(), rodape());
    const lista = barra.querySelector<HTMLElement>(".barra-amigos-rolagem");
    if (lista !== null && rolagem > 0) lista.scrollTop = rolagem;
    if (dentro && foco !== undefined) barra.querySelector<HTMLElement>(`[data-foco="${CSS.escape(foco)}"]`)?.focus();
    religarAncora();
  }

  // ---------------------------------------------------------------- hover do navegador (só recolhida e com o interruptor ligado; no app o hover é do app)

  barra.addEventListener("pointerenter", () => {
    mouseDentro = true;
    if (peloApp) return;
    limpaTemporizador();
    if (!recolhidaLocal || !hoverLigado || porHoverLocal) return;
    temporizador = setTimeout(() => { temporizador = null; if (mouseDentro && recolhidaLocal) { porHoverLocal = true; aplicarEstado(); desenhar(); } }, ATRASO_ABRIR);
  });
  barra.addEventListener("pointerleave", () => {
    mouseDentro = false;
    if (peloApp) return;
    limpaTemporizador();
    if (!porHoverLocal || cartao !== null) return; // com o cartão aberto a barra espera: fecha quando o cartão fechar
    temporizador = setTimeout(() => { temporizador = null; if (!mouseDentro) { fecharHover(); desenhar(); } }, ATRASO_FECHAR);
  });
  barra.addEventListener("keydown", (e) => { if (e.key === "Escape" && porHoverLocal && cartao === null) { e.preventDefault(); fecharHover(); desenhar(); } });

  // ---------------------------------------------------------------- o ponto da engrenagem (no app vem no estado; no navegador lê o diagnóstico e as novidades)

  async function atualizarPonto(): Promise<void> {
    if (peloApp) return;
    const minha = ++saidasDoPonto; // duas leituras podem se cruzar: a que saiu antes de uma já aplicada não vence
    let falha = false;
    let novidades = 0;
    try { falha = (await motor.diagObter()).estado === "erro"; } catch { /* sem o Diagnóstico a engrenagem fica sem o vermelho */ }
    try { novidades = chavesNovas(await motor.novidadesObter()).size; } catch { /* idem para o roxo */ }
    if (minha < aplicadoDoPonto) return;
    aplicadoDoPonto = minha;
    const novo = pontoDaEngrenagem(falha, novidades);
    if (novo === ponto) return;
    ponto = novo;
    desenhar();
  }

  /** O app mandou o estado: só redesenha se algo mudou de fato. */
  function aplicar(novo: EstadoDaBarra): void {
    if (mesmoEstado(novo, est)) return;
    const est0 = est;
    est = novo;
    if (devePiscarOSelo(est0, novo)) piscaDesde = performance.now(); else if (quantasInsigniasNovas(novo) === 0 || naLive(novo)) piscaDesde = null;
    ponto = novo.engrenagem;
    if (deveFecharOCartao(est0, novo) && cartao !== null && !abrindoCartao) fecharCartao(); // o app fechou a barra por cima ou tirou o espaço (vídeo, menu): o cartão não tem onde ficar
    desenhar();
  }

  const soltar: Array<() => void> = [];
  if (armazem !== null) soltar.push(armazem.aoMudar(() => desenhar()));
  if (!peloApp) {
    soltar.push(motor.aoMudarDiag(() => { void atualizarPonto(); }));
    soltar.push(motor.aoAbrirTela(() => { void atualizarPonto(); })); // ao sair das Novidades o app marca as vistas: o roxo se apaga
  }
  aplicarEstado();
  desenhar();

  return {
    elemento: trilho,
    marcarAtivo(destino) { if (destino === ativoLocal) return; ativoLocal = destino; desenhar(); },
    fecharTudo() { fecharCartao(); fecharHover(); },
    atualizarPonto,
    devolverFoco() { (barra.querySelector<HTMLElement>(`[data-foco="${CSS.escape(origemDoFoco ?? "engrenagem")}"]`) ?? barra.querySelector<HTMLElement>('[data-foco="engrenagem"]'))?.focus(); },
    async iniciar() {
      if (motor.barra !== undefined) {
        soltar.push(motor.barra.aoMudarBarra(aplicar));
        try { aplicar(await motor.barra.barraObter()); } catch { /* sem o estado do app a barra fica com o de sempre */ }
      }
      if (!peloApp) void atualizarPonto();
    },
    desmontar() { fecharCartao(); limpaTemporizador(); for (const s of soltar) s(); },
  };
}

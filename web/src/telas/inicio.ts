// A Início na casca: quem está ao vivo, a minha live, os convites e o que impede de ver o grupo. O estado e as ações são do módulo `inicio` (MainForm.InicioWeb.cs); aqui só se desenha.

import "./inicio.css";
import { com, el } from "../dom";
import type { Motor } from "../contrato";
import { avisar } from "../dialogo";
import { icone } from "../icones";
import type { Modulo } from "../modulo";
import { ErroDaPonte } from "../ponte";
import { botao, criarPagina, erroComTentar, esqueleto, estadoVazio, mumuDorminhoca } from "./base";
import {
  acaoDaLive, assinaturaDoLayout, chaveDosRostos, cliqueCedoDemais, inicialDe, miniaturasAPedir, mostraPainel, ordenarEstavel, outroAlvoAqui, textoDeApoio, textoDeAssistindo, vazioDoInicio,
  type Convite, type EstadoDoInicio, type LiveNoInicio, type LugarAntigo, type MinhaLive, type Miniatura, type PessoaNoInicio,
} from "./inicio-modelo";
import { comReserva } from "../perfil-pecas";
import { montarPedidosDeArquivo, type PedidosNaTela } from "./arquivos-pedidos";
import { criarCartaoDasOutrasVersoes } from "./inicio-outras";
import { COPIAR_LINK_DA_LIVE, DICA_DO_LINK, ancoraDe } from "./palco-modelo";
import { montarPainelDeTransmitir, type Vista } from "./transmitir";
import type { TelaWeb } from "./tipos";

const ESPERA_DO_ESQUELETO_MS = 150;
const PESSOAS_A_MOSTRA = 5;
/** Ao voltar à tela, o desenho da visita anterior aparece até o estado de agora chegar: ninguém mirou nele. */
const ESTADO_DA_VOLTA_MS = 500;
/**
 * Sem mouse nem teclado na página há mais que isto, ninguém estava mirando: é a janela que volta do jogo ou da bandeja, e o estado de agora chega por cima de um desenho velho.
 * (O `visibilitychange` não serve: na WebView2 ele não muda com o host escondido.)
 */
const SEM_NINGUEM_MS = 10_000;
/** O que responde a clique nesta tela: os botões e a imagem de cada live. */
const ALVOS = "button, .ini-tela";

/** Quem é o alvo. Quem é refeito a cada estado leva `data-alvo` e continua sendo o mesmo; os outros são o próprio nó. */
const alvoDe = (no: HTMLElement): unknown => no.dataset["alvo"] ?? no;
const comAlvo = <T extends HTMLElement>(no: T, alvo: string): T => { no.dataset["alvo"] = alvo; return no; };

const fraseDe = (e: unknown): string => (e instanceof ErroDaPonte ? e.frase : "Não consegui falar com o app. Tente de novo; se continuar, reabra o Streemu.");

/** Troca o texto só quando mudou: não refaz o nó nem interrompe o leitor de tela. */
const escrever = (no: HTMLElement, texto: string): void => { if (no.textContent !== texto) no.textContent = texto; };

function nomeNaCor(nome: string, cor: string | null, classe: string): HTMLElement {
  const no = el("span", `nome ${classe}`, nome);
  if (cor !== null) no.dataset["cor"] = cor;
  return no;
}

function retrato(p: PessoaNoInicio, classe: string): HTMLElement {
  const inicial = (): HTMLElement => com(el("span", `ini-retrato ${classe}`, inicialDe(p.nome)), { "aria-hidden": "true" });
  if (p.avatar === null) return inicial();
  return comReserva(com(el("img", `ini-retrato ${classe}`), { src: p.avatar, alt: "", decoding: "async" }), inicial);
}

/** Parado sem `disabled`, que tiraria o foco de quem usa o teclado. */
const travar = (no: HTMLElement, parado: boolean): void => { if (parado) no.setAttribute("aria-disabled", "true"); else no.removeAttribute("aria-disabled"); };

/**
 * Um botão com o trabalho ocupado na hora do clique; o erro vira aviso na página. `pode` é obrigatório: todo botão desta tela pode mudar de lugar
 * sozinho (convite que sai, live que acaba), e o clique que cai onde há pouco havia outro botão era para o outro.
 */
function botaoDeAcao(texto: string, tipo: "neutro" | "primario" | "suave" | "perigo", fazer: () => Promise<unknown>, pode: () => boolean): HTMLButtonElement {
  const no = botao(texto, () => {
    if (no.getAttribute("aria-disabled") === "true" || !pode()) return;
    travar(no, true);
    no.setAttribute("aria-busy", "true");
    void fazer()
      .catch((e: unknown) => avisar(fraseDe(e), "erro"))
      .finally(() => { travar(no, false); no.removeAttribute("aria-busy"); });
  }, tipo);
  return no;
}

interface Cartao {
  readonly no: HTMLElement;
  atualizar(live: LiveNoInicio, palcoCheio: boolean): void;
  imagem(dados: string | null): void;
}

export const telaInicio: TelaWeb = {
  nome: "inicio",
  politica: "manter",
  criar({ motor }) {
    let modulo: Modulo<EstadoDoInicio> | null = null;
    let estado: EstadoDoInicio | null = null;
    let ordem: string[] = [];
    let assinatura = "";
    let mudouEm = -Infinity;
    let lugares: LugarAntigo[] = [];
    let clique: { readonly alvo: unknown; readonly x: number; readonly y: number; readonly quando: number } | null = null;
    const cartoes = new Map<string, Cartao>();
    const convites = new Map<string, HTMLElement>();
    const versoes = new Map<string, string>();
    const pedindo = new Set<string>();
    let registradoDe = -1;
    let voltouEm = -Infinity;
    let mexeuEm = -Infinity;
    /** Descarta a sobra de um clique duplo, sem nada na tela; só o log fica sabendo, uma vez por mudança. */
    const ignorar = (desde: number): false => {
      if (registradoDe !== desde) {
        registradoDe = desde;
        void modulo?.acao("cliqueIgnorado").catch(() => {});
      }
      return false;
    };
    const podeClicar = (): boolean => {
      const antes = clique === null ? null : outroAlvoAqui(lugares, clique.alvo, clique.x, clique.y, clique.quando);
      return antes === null || ignorar(antes.ate);
    };
    /** Chame ANTES de mexer na tela: guarda onde estava cada coisa clicável. Só mede quando algo vai sair do lugar. */
    function anotarLugares(): void {
      if (performance.now() - voltouEm < ESTADO_DA_VOLTA_MS) return;
      mudouEm = performance.now();
      lugares = lugares.filter((l) => cliqueCedoDemais(l.ate, mudouEm));
      if (mudouEm - mexeuEm > SEM_NINGUEM_MS) return;
      for (const no of pagina.elemento.querySelectorAll<HTMLElement>(ALVOS)) {
        const { left, top, right, bottom } = no.getBoundingClientRect();
        if (right > left && bottom > top) lugares.push({ alvo: alvoDe(no), left, top, right, bottom, ate: mudouEm });
      }
    }

    const todos = botaoDeAcao("Assistir todos juntos", "suave", () => modulo!.acao("assistirTodos"), podeClicar);
    todos.hidden = true;
    const pagina = criarPagina({ titulo: "Início", icone: "inicio", apoio: "", acoes: [todos] });
    pagina.apoio.hidden = true;
    pagina.elemento.classList.add("ini-pg");
    for (const tipo of ["pointermove", "pointerdown", "keydown"]) pagina.elemento.addEventListener(tipo, () => { mexeuEm = performance.now(); }, true);
    // na captura: chega antes do botão, que pergunta `podeClicar`. Pelo teclado (`detail` 0) vale o meio do botão em foco; o `click()` da própria página não passa pela guarda
    pagina.elemento.addEventListener("click", (e) => {
      const no = e.isTrusted ? (e.target as HTMLElement).closest<HTMLElement>(ALVOS) : null;
      if (no === null) { clique = null; return; }
      const r = e.detail === 0 ? no.getBoundingClientRect() : null;
      // `timeStamp`: a hora do clique, e não a de quando a página conseguiu atendê-lo
      clique = { quando: e.timeStamp, alvo: alvoDe(no), x: r === null ? e.clientX : (r.left + r.right) / 2, y: r === null ? e.clientY : (r.top + r.bottom) / 2 };
    }, true);

    const avisoDaSala = el("div", "ini-avisos");
    const linhaDoAviso = com(el("p", "ini-aviso"), { role: "status", "aria-live": "polite" });
    const salaCaixa = el("div", "ini-sala pg-cartao");
    const salaFrase = el("p", "ini-sala-frase");
    const salaApoio = el("p", "ini-sala-apoio", "Se demorar, confira a sua internet.");
    const salaGrupos = botaoDeAcao("Abrir Grupos", "primario", () => motor.irParaTela("grupos"), podeClicar);
    salaCaixa.append(salaFrase, salaApoio, salaGrupos);
    avisoDaSala.append(salaCaixa, linhaDoAviso);
    salaCaixa.hidden = true;
    linhaDoAviso.hidden = true;

    const listaDeConvites = el("div", "ini-convites");
    const pedidos = el("div", "ini-pedidos");
    const minhaCaixa = el("div", "ini-minha");
    // a minha live antes dos convites: recusar um convite não pode puxar o "Parar transmissão" para debaixo do mouse
    const lado = el("div", "ini-lado", undefined, [minhaCaixa, listaDeConvites, pedidos]);
    let pedidosDeArquivo: PedidosNaTela | null = null;

    const grade = el("div", "ini-grade");
    const resto = el("div", "ini-resto");
    const outras = criarCartaoDasOutrasVersoes({
      motor, podeClicar: () => podeClicar(), antesDeMexer: () => { if (estado !== null) anotarLugares(); },
      focoDepois: () => pagina.area.focus({ preventScroll: true }), // nunca num botão
    });
    const ajustarOutras = (): void => outras.ajustar(estado, !pedidos.hidden && pedidos.childElementCount > 0); // um pedido de arquivo na tela: o cartão espera
    const palco = el("div", "ini-palco", undefined, [grade, resto, outras.no]);
    // sem o painel a coluna principal não existe para o layout (`display: contents`); com ele, avisos, convites e lives ficam nela e nada que chega empurra o painel
    const principal = el("div", "ini-principal", undefined, [avisoDaSala, lado, palco]);
    const lugarDoPainel = el("div", "ini-painel");
    const ini = el("div", "ini", undefined, [principal, lugarDoPainel]); // o painel por último: o Tab passa pela coluna principal antes
    pagina.corpo.append(ini);
    let painel: Vista | null = null;
    let naTela = false;

    /** Põe ou tira a preparação da direita conforme a largura, a própria live e o grupo (`mostraPainel`). Fora da tela ela é solta: as miniaturas não ficam na memória. */
    function ajustarPainel(): void {
      const largura = pagina.elemento.clientWidth;
      if (naTela && largura === 0 && painel !== null) return; // janela sumindo: nada muda
      const quer = naTela && estado !== null && mostraPainel(motor.temApp(), largura, estado);
      if (quer === (painel !== null)) return;
      ini.classList.toggle("com-painel", quer);
      pagina.elemento.classList.toggle("com-painel", quer);
      if (quer) {
        // o painel não sai do lugar com o que chega na outra coluna: a guarda dele conta só da mudança que o trouxe, e vale para o painel inteiro: o segundo clique de quem parou a live não pode começar outra
        const chegou = mudouEm;
        painel = montarPainelDeTransmitir(lugarDoPainel, motor, () => !cliqueCedoDemais(chegou, clique?.quando ?? performance.now()) || ignorar(chegou));
        void painel.abrir();
      } else {
        // o "Começar" trava no clique e solta o foco para o body: também conta como estava no painel
        const tinhaFoco = document.activeElement === document.body || lugarDoPainel.contains(document.activeElement);
        painel!.desmontar();
        painel = null;
        lugarDoPainel.replaceChildren();
        if (tinhaFoco) pagina.area.focus({ preventScroll: true }); // nunca num botão: o Enter seguinte não pode parar a live que começou
      }
      if (estado !== null) desenharVazio(estado);
    }
    if (typeof ResizeObserver !== "undefined") new ResizeObserver(() => ajustarPainel()).observe(pagina.elemento);

    // ------------------------------------------------------------------ cartão de uma live

    function criarCartao(id: string): Cartao {
      const tela = comAlvo(el("div", "ini-tela"), `live:${id}`);
      const vazio = el("span", "ini-sem-imagem", undefined, [icone("monitor", 32)]);
      const imagem = com(el("img", "ini-imagem"), { alt: "", decoding: "async" });
      imagem.hidden = true;
      const tempo = el("span", "ini-tempo");
      const vendo = el("span", "selo suave ini-vendo", undefined, [icone("olho", 14), el("span", "", "Assistindo")]);
      tela.append(vazio, imagem, el("span", "selo ao-vivo ini-ao-vivo", "AO VIVO"), tempo, vendo);

      const foto = el("span", "ini-foto");
      const nome = el("h2", "ini-nome");
      const detalhe = el("p", "ini-detalhe");
      const pessoas = el("div", "ini-pessoas");
      const contagem = el("span", "ini-contagem");
      const rostos = el("span", "ini-rostos");
      pessoas.append(rostos, contagem);
      const acoes = el("div", "ini-acoes");
      const info = el("div", "ini-info", undefined, [el("div", "ini-quem", undefined, [foto, el("div", "ini-textos", undefined, [nome, detalhe])]), pessoas, acoes]);
      const no = com(el("article", "ini-cartao pg-cartao", undefined, [tela, info]), { "data-id": id });

      let feito = "";
      let chaveDoRosto = "";
      let rostosDesenhados = "";
      let principal: HTMLButtonElement | null = null;
      tela.addEventListener("click", () => { if (podeClicar()) principal?.click(); });

      return {
        no,
        imagem(dados) {
          imagem.hidden = dados === null;
          if (dados === null) imagem.removeAttribute("src"); else imagem.src = dados;
        },
        atualizar(live, palcoCheio) {
          const novaChave = `${live.avatar ?? ""}|${live.nome}|${live.cor ?? ""}`;
          if (novaChave !== chaveDoRosto) {
            chaveDoRosto = novaChave;
            foto.replaceChildren(retrato(live, "grande"));
            nome.replaceChildren(nomeNaCor(live.nome, live.cor, ""));
          }
          escrever(detalhe, live.qualidade === "" ? live.jogo : `${live.jogo} · ${live.qualidade}`);
          escrever(tempo, live.tempo);
          vendo.hidden = !live.vendo;
          no.classList.toggle("vendo", live.vendo);
          escrever(contagem, textoDeAssistindo(live.assistindo));
          const chave = chaveDosRostos(live.pessoas);
          if (chave !== rostosDesenhados) {
            rostosDesenhados = chave;
            rostos.replaceChildren(...live.pessoas.slice(0, PESSOAS_A_MOSTRA).map((p) => com(retrato(p, "pequeno"), { title: p.nome })));
            pessoas.title = live.pessoas.map((p) => p.nome).join(", ");
          }
          const acao = acaoDaLive(live, palcoCheio);
          if (acao === feito) return;
          feito = acao;
          const tinhaFoco = acoes.contains(document.activeElement);
          if (acao === "voltar") {
            principal = botaoDeAcao("Voltar à live", "primario", () => motor.irParaTela("palco"), podeClicar);
            acoes.replaceChildren(principal, botaoDeAcao("Parar", "neutro", () => modulo!.acao("parar", { id }), podeClicar));
          } else if (acao === "assistir") {
            principal = botaoDeAcao("Assistir", "primario", () => modulo!.acao("assistir", { id }), podeClicar);
            acoes.replaceChildren(principal);
          } else {
            principal = botao(acao === "cheio" ? "Assistir" : "Abrindo…", () => {}, "primario");
            travar(principal, true);
            if (acao === "cheio") principal.title = "A janela de streams está cheia: feche uma para abrir outra.";
            acoes.replaceChildren(principal);
            if (acao === "desistir") acoes.append(botaoDeAcao("Parar", "neutro", () => modulo!.acao("parar", { id }), podeClicar));
          }
          // Assistir, Voltar e a imagem fazem o mesmo; o "Parar" não: quem mirava a imagem não pode fechar a live
          for (const no of acoes.querySelectorAll("button")) comAlvo(no, no === principal ? `live:${id}` : `live:${id}:parar`);
          if (tinhaFoco) principal.focus();
        },
      };
    }

    // ------------------------------------------------------------------ convites e a minha live

    function criarConvite(c: Convite): HTMLElement {
      const titulo = el("h2", "ini-convite-titulo", c.conectando ? `Conectando com ${c.nome}…` : `${c.nome} convidou você`);
      const apoio = el("p", "ini-convite-apoio", c.conectando ? "Abrindo a transmissão. Espere um instante." : "Transmissão privada: só quem foi convidado vê.");
      const no = com(el("div", "ini-convite ini-bloco pg-cartao", undefined, [el("div", "ini-bloco-textos", undefined, [titulo, apoio])]), { "data-id": c.id, "data-chave": `${c.nome}|${c.conectando}` });
      const botoes = [
        botaoDeAcao("Aceitar", "primario", () => modulo!.acao("aceitar", { id: c.id }), podeClicar),
        botaoDeAcao("Recusar", "neutro", () => modulo!.acao("recusar", { id: c.id }), podeClicar),
      ];
      // conectando, eles ficam no lugar e travados: sem eles o cartão encolheria e o "Aceitar" do convite seguinte subiria para debaixo do mouse sem a guarda saber
      if (c.conectando) for (const b of botoes) travar(b, true);
      no.append(el("div", "ini-acoes", undefined, botoes));
      return no;
    }

    function desenharConvites(lista: readonly Convite[]): void {
      for (const [id, no] of convites) if (!lista.some((c) => c.id === id)) { no.remove(); convites.delete(id); }
      lista.forEach((c, i) => {
        let no = convites.get(c.id);
        if (no === undefined || no.dataset["chave"] !== `${c.nome}|${c.conectando}`) {
          const novo = criarConvite(c);
          const tinhaFoco = no?.contains(document.activeElement) === true;
          if (no === undefined) listaDeConvites.insertBefore(novo, listaDeConvites.children[i] ?? null); else no.replaceWith(novo);
          if (tinhaFoco) { novo.tabIndex = -1; novo.focus(); } // aceitar troca o bloco: o foco fica nele
          convites.set(c.id, novo);
        }
      });
    }

    function copiarLink(): HTMLButtonElement {
      const no = botaoDeAcao(COPIAR_LINK_DA_LIVE, "neutro", () => modulo!.acao("copiarLink", ancoraDe(no)), podeClicar);
      return comAlvo(com(no, { title: DICA_DO_LINK }), "minha:link");
    }

    let chaveDaMinha = "";
    const minhaDetalhe = el("p", "ini-detalhe");
    const minhaContagem = el("p", "ini-contagem");
    function desenharMinha(m: MinhaLive | null): void {
      if (m === null) { if (chaveDaMinha !== "") { chaveDaMinha = ""; minhaCaixa.replaceChildren(); } return; }
      escrever(minhaDetalhe, `${m.jogo} · ${m.qualidade}`);
      escrever(minhaContagem, `${textoDeAssistindo(m.assistindo)} · no ar ${m.tempo === "agora" ? "agora" : `há ${m.tempo}`}`);
      const chave = `${m.previa}|${m.privada}|${m.linkDaLive}`;
      if (chave === chaveDaMinha) return;
      chaveDaMinha = chave;
      const acoes = el("div", "ini-acoes", undefined, [
        // sem `data-alvo` de propósito: refeito, ele faz o contrário, e o clique duplo abriria e fecharia a prévia
        ...(m.semPrevia ? [] : [botaoDeAcao(m.previa ? "Fechar sua prévia" : "Ver sua prévia", "suave", () => modulo!.acao("previa"), podeClicar)]),
        ...(m.linkDaLive ? [copiarLink()] : []),
        comAlvo(botaoDeAcao("Ajustar", "neutro", () => motor.irParaTela("transmitir"), podeClicar), "minha:ajustar"),
        comAlvo(botaoDeAcao("Parar transmissão", "perigo", () => modulo!.acao("encerrar"), podeClicar), "minha:parar"),
      ]);
      const tinhaFoco = Array.from(minhaCaixa.querySelectorAll("button")).find((b) => b === document.activeElement);
      const topo = el("div", "ini-minha-topo", undefined, [el("h2", "ini-convite-titulo", m.privada ? "Sua transmissão privada" : "Sua transmissão"), el("span", "selo ao-vivo", "AO VIVO")]);
      minhaCaixa.replaceChildren(el("div", "pg-cartao ini-bloco ini-minha-cartao", undefined, [el("div", "ini-bloco-textos", undefined, [topo, minhaDetalhe, minhaContagem]), acoes]));
      // pelo nome, e não pela posição: o botão do link entra e sai do meio, e o foco de "Ajustar" cairia em "Parar transmissão". Se era o do link que saiu, vai para a prévia
      if (tinhaFoco !== undefined) {
        const botoes = Array.from(acoes.children) as HTMLButtonElement[];
        (botoes.find((b) => b.dataset["alvo"] === tinhaFoco.dataset["alvo"]) ?? botoes[0])?.focus();
      }
    }

    // ------------------------------------------------------------------ o que ocupa o lugar dos cartões

    let vazioFeito = "";
    function desenharVazio(e: EstadoDoInicio): void {
      const tipo = vazioDoInicio(e) ?? "";
      const chave = tipo === "semGrupo" ? `${tipo}|${e.sala.frase}` : `${tipo}|${painel !== null}|${e.podeTransmitir === true}`;
      if (chave === vazioFeito) return;
      vazioFeito = chave;
      if (tipo === "semGrupo") {
        resto.replaceChildren(estadoVazio({ frase: e.sala.frase, ilustracao: mumuDorminhoca("ini-mumu"), botao: { texto: "Abrir Grupos", aoClicar: () => { if (podeClicar()) void motor.irParaTela("grupos"); } } }));
      } else if (tipo === "mumu") {
        const mumu = mumuDorminhoca("ini-mumu");
        // o botão some com o painel à vista, que já faz isso (spec 014), e no navegador que não transmite (celular)
        const botaoDoVazio = { texto: "Transmitir", aoClicar: () => void motor.irParaTela("transmitir") };
        resto.replaceChildren(estadoVazio({ frase: "Ninguém está transmitindo", ilustracao: mumu, ...(painel === null && (motor.temApp() || e.podeTransmitir === true) ? { botao: botaoDoVazio } : {}) }));
      } else if (tipo === "so") resto.replaceChildren(el("p", "ini-so", "Só você está ao vivo agora."));
      else resto.replaceChildren();
    }

    // ------------------------------------------------------------------ desenho

    function desenhar(e: EstadoDoInicio): void {
      const primeira = estado === null;
      estado = e;
      const nova = assinaturaDoLayout(e);
      if (nova !== assinatura) { if (!primeira && assinatura !== "") anotarLugares(); assinatura = nova; }
      pagina.elemento.dataset["leve"] = e.leve ? "1" : "";

      const apoio = textoDeApoio(e.lives.length);
      pagina.apoio.hidden = apoio === null;
      escrever(pagina.apoio, apoio ?? "");
      todos.hidden = !e.assistirTodos;

      salaCaixa.hidden = e.sala.situacao === "ligada" || vazioDoInicio(e) === "semGrupo"; // sem grupo e sem live, o vazio do palco diz o mesmo
      escrever(salaFrase, e.sala.frase);
      salaApoio.hidden = e.sala.situacao !== "fora" || e.sala.apoio === false;
      salaGrupos.hidden = e.sala.situacao !== "semGrupo";
      linhaDoAviso.hidden = e.aviso === null;
      escrever(linhaDoAviso, e.aviso?.texto ?? "");
      linhaDoAviso.classList.toggle("atencao", e.aviso?.atencao === true);

      desenharConvites(e.convites);
      desenharMinha(e.minha);

      const lives = ordenarEstavel(ordem, e.lives);
      ordem = lives.map((l) => l.id);
      for (const [id, c] of cartoes) if (!ordem.includes(id)) { c.no.remove(); cartoes.delete(id); versoes.delete(id); }
      lives.forEach((live, i) => {
        let c = cartoes.get(live.id);
        if (c === undefined) cartoes.set(live.id, (c = criarCartao(live.id)));
        c.atualizar(live, e.palcoCheio);
        if (live.miniatura === null && versoes.delete(live.id)) c.imagem(null);
        if (grade.children[i] !== c.no) grade.insertBefore(c.no, grade.children[i] ?? null);
      });
      grade.dataset["n"] = String(Math.min(lives.length, 4));
      grade.classList.toggle("uma", lives.length === 1);
      grade.hidden = lives.length === 0;
      desenharVazio(e);
      ajustarPainel();
      ajustarOutras();
      pedirMiniaturas(e.lives);
    }

    function pedirMiniaturas(lives: readonly LiveNoInicio[]): void {
      for (const id of miniaturasAPedir(lives, versoes, pedindo)) {
        pedindo.add(id);
        void modulo!.acao<Miniatura>("miniatura", { id })
          .then((m) => {
            const cartao = cartoes.get(id);
            if (cartao === undefined || m.versao === null || m.dados === undefined) return;
            versoes.set(id, m.versao);
            cartao.imagem(m.dados);
          })
          .catch(() => {}) // sem miniatura o cartão fica com o ícone; o próximo estado tenta de novo
          .finally(() => pedindo.delete(id));
      }
    }

    function carregar(): void {
      const atraso = setTimeout(() => { if (estado === null) { vazioFeito = "carregando"; resto.replaceChildren(esqueleto(3)); } }, ESPERA_DO_ESQUELETO_MS);
      modulo!.obter()
        .then((e) => { if (estado === null) desenhar(e); })
        .catch((e: unknown) => {
          if (estado !== null) { avisar(fraseDe(e), "erro"); return; }
          vazioFeito = "erro";
          resto.replaceChildren(erroComTentar(e, () => { resto.replaceChildren(); vazioFeito = ""; carregar(); }, { telaInteira: true }));
        })
        .finally(() => clearTimeout(atraso));
    }

    return {
      elemento: pagina.elemento,
      abrir() {
        if (modulo === null) {
          modulo = motor.modulo<EstadoDoInicio>("inicio");
          modulo.aoMudar(desenhar);
          // um pedido que chega ou sai empurra o que está embaixo, como um convite: vale a mesma guarda de clique
          // o aviso vem ANTES de a lista mudar: o cartão das outras versões se acerta logo depois
          pedidosDeArquivo = montarPedidosDeArquivo(pedidos, motor, () => { if (estado !== null) anotarLugares(); queueMicrotask(ajustarOutras); });
        } else pedidosDeArquivo?.atualizar();
        lugares = [];
        voltouEm = performance.now();
        ordem = []; // voltando à tela, a ordem do app vale de novo
        naTela = true;
        if (painel !== null) void painel.abrir(); // a tela voltou (ou a página recarregou): o app precisa ouvir de novo que o painel está aqui
        else ajustarPainel();
        outras.abrir();
        carregar();
      },
      sair() {
        naTela = false;
        lugares = [];
        clique = null;
        ajustarPainel();
      },
    };
  },
};

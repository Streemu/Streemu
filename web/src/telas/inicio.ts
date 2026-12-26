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
  acaoDaLive, assinaturaDoLayout, chaveDosRostos, cliqueCedoDemais, inicialDe, miniaturasAPedir, mostraPainel, ordenarEstavel, textoDeApoio, textoDeAssistindo, vazioDoInicio,
  type Convite, type EstadoDoInicio, type LiveNoInicio, type MinhaLive, type Miniatura, type PessoaNoInicio,
} from "./inicio-modelo";
import { comReserva } from "../perfil-pecas";
import { montarPedidosDeArquivo, type PedidosNaTela } from "./arquivos-pedidos";
import { montarPainelDeTransmitir, type Vista } from "./transmitir";
import type { TelaWeb } from "./tipos";

const ESPERA_DO_ESQUELETO_MS = 150;
const PESSOAS_A_MOSTRA = 5;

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
 * sozinho (convite que sai, live que acaba), e o clique que chega logo depois era para o que estava ali antes.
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
    let mudouEm = 0;
    const cartoes = new Map<string, Cartao>();
    const convites = new Map<string, HTMLElement>();
    const versoes = new Map<string, string>();
    const pedindo = new Set<string>();
    let avisadoDe = -1;
    const podeClicar = (desde = mudouEm): boolean => {
      if (!cliqueCedoDemais(desde, performance.now())) return true;
      // diz o que houve (um clique sem resposta parece defeito) e registra, uma vez por mudança
      if (avisadoDe !== desde) {
        avisadoDe = desde;
        avisar("A tela acabou de mudar de lugar. Clique de novo.", "info");
        void modulo?.acao("cliqueIgnorado").catch(() => {});
      }
      return false;
    };

    const todos = botaoDeAcao("Assistir todos juntos", "suave", () => modulo!.acao("assistirTodos"), podeClicar);
    todos.hidden = true;
    const pagina = criarPagina({ titulo: "Início", icone: "inicio", apoio: "", acoes: [todos] });
    pagina.apoio.hidden = true;
    pagina.elemento.classList.add("ini-pg");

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
    const palco = el("div", "ini-palco", undefined, [grade, resto]);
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
        // o painel não sai do lugar com o que chega na outra coluna: a guarda dele conta só da mudança que o trouxe (a live que acabou, onde estava o "Parar transmissão")
        const chegou = mudouEm;
        painel = montarPainelDeTransmitir(lugarDoPainel, motor, () => podeClicar(chegou));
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
      const tela = el("div", "ini-tela");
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
      tela.addEventListener("click", () => principal?.click());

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
          if (tinhaFoco) principal.focus();
        },
      };
    }

    // ------------------------------------------------------------------ convites e a minha live

    function criarConvite(c: Convite): HTMLElement {
      const titulo = el("h2", "ini-convite-titulo", c.conectando ? `Conectando com ${c.nome}…` : `${c.nome} convidou você`);
      const apoio = el("p", "ini-convite-apoio", c.conectando ? "Abrindo a transmissão. Espere um instante." : "Transmissão privada: só quem foi convidado vê.");
      const no = com(el("div", "ini-convite ini-bloco pg-cartao", undefined, [el("div", "ini-bloco-textos", undefined, [titulo, apoio])]), { "data-id": c.id, "data-chave": `${c.nome}|${c.conectando}` });
      if (!c.conectando) {
        no.append(el("div", "ini-acoes", undefined, [
          botaoDeAcao("Aceitar", "primario", () => modulo!.acao("aceitar", { id: c.id }), podeClicar),
          botaoDeAcao("Recusar", "neutro", () => modulo!.acao("recusar", { id: c.id }), podeClicar),
        ]));
      }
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

    let chaveDaMinha = "";
    const minhaDetalhe = el("p", "ini-detalhe");
    const minhaContagem = el("p", "ini-contagem");
    function desenharMinha(m: MinhaLive | null): void {
      if (m === null) { if (chaveDaMinha !== "") { chaveDaMinha = ""; minhaCaixa.replaceChildren(); } return; }
      escrever(minhaDetalhe, `${m.jogo} · ${m.qualidade}`);
      escrever(minhaContagem, `${textoDeAssistindo(m.assistindo)} · no ar ${m.tempo === "agora" ? "agora" : `há ${m.tempo}`}`);
      const chave = `${m.previa}|${m.privada}`;
      if (chave === chaveDaMinha) return;
      chaveDaMinha = chave;
      const acoes = el("div", "ini-acoes", undefined, [
        botaoDeAcao(m.previa ? "Fechar sua prévia" : "Ver sua prévia", "suave", () => modulo!.acao("previa"), podeClicar),
        botaoDeAcao("Ajustar", "neutro", () => motor.irParaTela("transmitir"), podeClicar),
        botaoDeAcao("Parar transmissão", "perigo", () => modulo!.acao("encerrar"), podeClicar),
      ]);
      const comFoco = Array.from(minhaCaixa.querySelectorAll("button")).indexOf(document.activeElement as HTMLButtonElement);
      const topo = el("div", "ini-minha-topo", undefined, [el("h2", "ini-convite-titulo", m.privada ? "Sua transmissão privada" : "Sua transmissão"), el("span", "selo ao-vivo", "AO VIVO")]);
      minhaCaixa.replaceChildren(el("div", "pg-cartao ini-bloco ini-minha-cartao", undefined, [el("div", "ini-bloco-textos", undefined, [topo, minhaDetalhe, minhaContagem]), acoes]));
      if (comFoco >= 0) (acoes.children[comFoco] as HTMLButtonElement | undefined)?.focus();
    }

    // ------------------------------------------------------------------ o que ocupa o lugar dos cartões

    let vazioFeito = "";
    function desenharVazio(e: EstadoDoInicio): void {
      const tipo = vazioDoInicio(e) ?? "";
      const chave = tipo === "semGrupo" ? `${tipo}|${e.sala.frase}` : `${tipo}|${painel !== null}`;
      if (chave === vazioFeito) return;
      vazioFeito = chave;
      if (tipo === "semGrupo") {
        resto.replaceChildren(estadoVazio({ frase: e.sala.frase, ilustracao: mumuDorminhoca("ini-mumu"), botao: { texto: "Abrir Grupos", aoClicar: () => { if (podeClicar()) void motor.irParaTela("grupos"); } } }));
      } else if (tipo === "mumu") {
        const mumu = mumuDorminhoca("ini-mumu");
        // o botão some com o painel à vista, que já faz isso (spec 014), e no navegador, de onde não dá para transmitir
        const botaoDoVazio = { texto: "Transmitir", aoClicar: () => void motor.irParaTela("transmitir") };
        resto.replaceChildren(estadoVazio({ frase: "Ninguém está transmitindo", ilustracao: mumu, ...(painel === null && motor.temApp() ? { botao: botaoDoVazio } : {}) }));
      } else if (tipo === "so") resto.replaceChildren(el("p", "ini-so", "Só você está ao vivo agora."));
      else resto.replaceChildren();
    }

    // ------------------------------------------------------------------ desenho

    function desenhar(e: EstadoDoInicio): void {
      const primeira = estado === null;
      estado = e;
      const nova = assinaturaDoLayout(e);
      if (nova !== assinatura) { if (!primeira && assinatura !== "") mudouEm = performance.now(); assinatura = nova; }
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
          pedidosDeArquivo = montarPedidosDeArquivo(pedidos, motor, () => { if (estado !== null) mudouEm = performance.now(); });
        } else pedidosDeArquivo?.atualizar();
        ordem = []; // voltando à tela, a ordem do app vale de novo
        naTela = true;
        if (painel !== null) void painel.abrir(); // a tela voltou (ou a página recarregou): o app precisa ouvir de novo que o painel está aqui
        else ajustarPainel();
        carregar();
      },
      sair() {
        naTela = false;
        ajustarPainel();
      },
    };
  },
};

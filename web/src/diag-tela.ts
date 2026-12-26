import type { AcaoDoDiagnostico, EnvioDoHistorico, EstadoDosDetalhes, ModoDoDiagnostico, Motor, RespostaDiagnostico, TextoDoApp } from "./contrato";
import { com, el } from "./dom";
import {
  AVISO_DO_ANONIMO, DICA_SO_QUANDO_MARCAR, FRASE_DE_PRIVACIDADE, HISTORICO_VAZIO, LINHA_DA_IA, NOTA_DA_SERIE, OPCOES_DE_MODO, PRAZO_DE_APAGAR_MS,
  linhaDoEnvio, modoVizinho, resumoDe, rotuloDeMarcar,
} from "./diag-modelo";
import { ErroDaPonte } from "./ponte";

function frase(erro: unknown): string {
  return erro instanceof ErroDaPonte ? erro.frase : "Não consegui falar com o app. Saia e volte para esta tela; se continuar, reabra o Streemu.";
}

/** A categoria Diagnóstico das Configurações (F9): o conteúdo que a `config-tela` põe no painel dela. Tem estado e escuta próprios (`diag.obter`, `diag.mudou`, módulo `detalhes`). */
export interface TelaDeDiagnostico {
  /** O nó a pôr no painel; o mesmo nó vale em todo desenho (ele se refaz sozinho). */
  readonly elemento: HTMLElement;
  /** A categoria ficou à vista: lê o estado do app se ainda não leu. */
  mostrar(): void;
  /** Lê de novo (a pessoa trocou para esta aba ou voltou às Configurações: o app só avisa mudança com a aba à vista). */
  recarregar(): Promise<void>;
  /** A pessoa trocou de categoria dentro das Configurações: fecha o registro ao vivo e pede ao app para parar de juntar linhas. */
  sair(): void;
  /** A tela inteira saiu de vista: só esconde o painel. Fora das Configurações a ponte recusa o pedido; o app fecha o registro sozinho. */
  saiuDaTela(): void;
}

/** O texto aberto na página (o que sobe, o sobre ou um envio); `chave` diz de quem é. */
interface Aberto extends TextoDoApp {
  readonly chave: string;
}

/**
 * Desenha o Diagnóstico por cartões, como o resto das Configurações: resumo, escolha do envio (três opções, grupo de rádio), botões, séries da live enviadas (interruptor e histórico, com ver e apagar), ferramentas
 * e os detalhes técnicos com o log ao vivo. A página só mostra e pede: o app é quem grava (`diag.definirModo`, `config.definir` do interruptor, módulo `detalhes`) e avisa de volta. Nenhum texto do app vira HTML
 * (`el` usa `textContent`). Os textos da spec 018 (a frase de privacidade, o aviso do anônimo e a linha da IA) ficam sempre visíveis; o resto que se explica sozinho vai no tooltip.
 */
export function criarTelaDeDiagnostico(motor: Motor): TelaDeDiagnostico {
  let atual: RespostaDiagnostico | null = null;
  let ocupado = false;
  let falhouLeitura = false;
  let aberto: Aberto | null = null;
  // Leituras cruzadas, como na config-tela: um estado mais novo (aviso do app, resposta do pedido) não é coberto por uma leitura velha que volta depois.
  let saidas = 0;
  let aplicada = 0;
  const detalhes = motor.modulo<EstadoDosDetalhes>("detalhes");

  const raiz = el("div", "diag-tela");
  const erro = com(el("p", "erro-texto config-erro"), { role: "alert" });
  const corpo = el("div", "diag-corpo");
  // A confirmação de uma ação ("Relatório copiado.") mora num nó fixo: o leitor de tela só anuncia o que muda dentro de uma região viva que já estava na página.
  const status = com(el("p", "t-apoio diag-status"), { role: "status", "aria-live": "polite" });
  // O cartão do resumo também é fixo: recriar a região viva a cada desenho faz o leitor de tela perder (ou repetir) o anúncio; só o conteúdo e a classe do tom trocam.
  const resumoPonto = com(el("span", "diag-ponto diag-ponto-neutro"), { "aria-hidden": "true" });
  // Só o título é região viva: o detalhe traz a hora do último contato, que muda a cada minuto e faria o leitor de tela repetir o resumo sem que nada tenha mudado de fato.
  const resumoTitulo = com(el("span", "config-rotulo"), { role: "status", "aria-live": "polite" });
  const resumoDetalhe = el("span", "t-apoio");
  const resumoCartao = el("div", "config-cartao diag-resumo", undefined, [resumoPonto, el("div", "diag-resumo-textos", undefined, [resumoTitulo, resumoDetalhe])]);

  // O registro também é fixo: o log rola sozinho e a rolagem de quem está lendo não pode se perder a cada desenho.
  const registroBotao = com(el("button", "botao", "Detalhes técnicos e log ao vivo"), { type: "button", "aria-expanded": "false", "data-opcao": "registro" });
  const registroTecnico = el("p", "diag-tecnico mono");
  const registroLog = com(el("pre", "diag-registro"), { tabindex: "0", "aria-label": "Log do app ao vivo" });
  const registroCorpo = el("div", "diag-registro-corpo", undefined, [registroTecnico, registroLog]);
  registroCorpo.hidden = true;
  const registro = el("section", "diag-grupo diag-registro-grupo", undefined, [el("div", "diag-botoes", undefined, [registroBotao]), registroCorpo]);
  registroBotao.addEventListener("click", () => abrirRegistro(registroCorpo.hidden === true));
  raiz.append(erro, resumoCartao, corpo, registro, status);

  function mostrarRegistro(abrir: boolean): void {
    registroCorpo.hidden = !abrir;
    registroBotao.setAttribute("aria-expanded", String(abrir));
  }

  function abrirRegistro(abrir: boolean): void {
    mostrarRegistro(abrir);
    if (abrir) desenharRegistro(detalhes.estado);
    void pedir(() => detalhes.acao("registro", { aberto: abrir }));
  }

  function desenharRegistro(estado: EstadoDosDetalhes | undefined): void {
    const r = estado?.registro;
    if (registroCorpo.hidden || !r) return;
    const noFim = registroLog.scrollHeight - registroLog.scrollTop - registroLog.clientHeight < 24;
    const texto = r.linhas.join("\n");
    if (registroTecnico.textContent !== r.tecnico) registroTecnico.textContent = r.tecnico;
    if (registroLog.textContent !== texto) {
      registroLog.textContent = texto;
      if (noFim) registroLog.scrollTop = registroLog.scrollHeight;
    }
  }

  function desenhar(): void {
    registro.hidden = atual === null;
    if (atual === null) {
      resumoCartao.hidden = true;
      corpo.replaceChildren(el("p", "t-apoio", falhouLeitura ? "Não deu para ler o diagnóstico." : "Lendo o diagnóstico do app..."));
      return;
    }
    const comFoco = (document.activeElement as HTMLElement | null)?.dataset["opcao"]; // o desenho refaz os controles: o foco volta para o mesmo
    const rolagem = corpo.querySelector<HTMLElement>(".diag-texto pre")?.scrollTop ?? 0;
    const r = atual;
    atualizarResumo(r);
    corpo.replaceChildren(envio(r), series(r), ferramentas());
    const texto = corpo.querySelector<HTMLElement>(".diag-texto pre");
    if (texto) texto.scrollTop = rolagem;
    if (comFoco) focar(comFoco);
  }

  function focar(opcao: string): void {
    corpo.querySelector<HTMLElement>(`[data-opcao="${opcao}"]`)?.focus();
  }

  function atualizarResumo(r: RespostaDiagnostico): void {
    const s = resumoDe(r);
    resumoCartao.hidden = false;
    resumoPonto.className = `diag-ponto diag-ponto-${s.tom}`;
    // só mexe no texto que mudou: reescrever o mesmo texto também dispara o anúncio de alguns leitores
    if (resumoTitulo.textContent !== s.titulo) resumoTitulo.textContent = s.titulo;
    if (resumoDetalhe.textContent !== s.detalhe) resumoDetalhe.textContent = s.detalhe;
  }

  function envio(r: RespostaDiagnostico): HTMLElement {
    const grupo = com(el("div", "diag-modos"), { role: "radiogroup", "aria-labelledby": "diag-envio-legenda" });
    for (const o of OPCOES_DE_MODO) {
      const marcado = o.modo === r.modo;
      const idDica = `diag-modo-${o.modo}-dica`;
      const b = com(el("button", "diag-modo", o.rotulo), {
        type: "button", role: "radio", "aria-checked": String(marcado), "aria-describedby": idDica, "data-opcao": `modo-${o.modo}`, title: o.dica, tabindex: marcado ? "0" : "-1",
      });
      b.addEventListener("click", () => void escolherModo(o.modo));
      b.addEventListener("keydown", (e) => {
        // Seta move o foco; Espaço ou Enter escolhe (o clique do botão). Escolher o modo muda o que sai do PC: não vale passar de seta em seta sem querer.
        const passo = e.key === "ArrowRight" || e.key === "ArrowDown" ? 1 : e.key === "ArrowLeft" || e.key === "ArrowUp" ? -1 : 0;
        if (passo === 0) return;
        e.preventDefault();
        const vizinho = modoVizinho(o.modo, passo);
        const alvo = grupo.querySelector<HTMLButtonElement>(`[data-opcao="modo-${vizinho}"]`);
        for (const outro of grupo.querySelectorAll<HTMLButtonElement>(".diag-modo")) outro.tabIndex = outro === alvo ? 0 : -1;
        alvo?.focus();
      });
      const dica = el("span", "somente-leitor", o.dica); // o tooltip é do mouse; o leitor de tela lê a dica por aqui
      dica.id = idDica;
      grupo.append(b, dica);
    }
    const legenda = el("h3", "t-secao diag-legenda", "Envio");
    legenda.id = "diag-envio-legenda";
    const saibaMais = com(el("button", "diag-link", "Saiba mais"), { type: "button", "data-opcao": "saiba-mais", title: "Abre a política no navegador" });
    saibaMais.addEventListener("click", () => void pedir(() => detalhes.acao("saibaMais")));
    const filhos: Node[] = [
      legenda, grupo,
      el("p", "t-apoio", FRASE_DE_PRIVACIDADE), el("p", "t-apoio", AVISO_DO_ANONIMO), el("p", "t-apoio", undefined, [el("span", "", `${LINHA_DA_IA} `), saibaMais]),
      el("div", "diag-botoes", undefined, [
        botaoDeAcao("marcar", rotuloDeMarcar(r.atalho), "marcar"),
        botaoDeTexto("previa", "Ver o que é enviado", () => detalhes.acao<TextoDoApp>("previa")),
        botaoDeTexto("sobre", "Sobre o diagnóstico", () => detalhes.acao<TextoDoApp>("sobre")),
      ]),
    ];
    if (aberto?.chave === "previa") filhos.push(painelDeTexto(aberto, [botaoDaPasta()]));
    if (aberto?.chave === "sobre") filhos.push(painelDeTexto(aberto, []));
    return el("section", "diag-grupo", undefined, filhos);
  }

  function series(r: RespostaDiagnostico): HTMLElement {
    const idRotulo = "diag-so-marcar-rotulo";
    const idDica = "diag-so-marcar-dica";
    const rotulo = el("span", "config-rotulo", "Só enviar a série da live quando eu marcar");
    rotulo.id = idRotulo;
    const dica = el("span", "somente-leitor", DICA_SO_QUANDO_MARCAR);
    dica.id = idDica;
    const chave = com(el("button", "interruptor"), { type: "button", role: "switch", "aria-checked": String(r.soQuandoMarcar), "aria-labelledby": idRotulo, "aria-describedby": idDica, "data-opcao": "so-marcar" });
    chave.addEventListener("click", () => void alternarSoQuandoMarcar(chave.getAttribute("aria-checked") !== "true"));
    const cartao = el("div", "config-cartao", undefined, [rotulo, chave, dica]);
    cartao.title = DICA_SO_QUANDO_MARCAR;

    const lista = r.historico.length === 0
      ? el("p", "t-apoio", HISTORICO_VAZIO)
      : el("ul", "diag-historico", undefined, r.historico.map(itemDoHistorico));
    const legenda = el("h3", "t-secao diag-legenda", "Séries da live enviadas");
    legenda.title = NOTA_DA_SERIE;
    return el("section", "diag-grupo", undefined, [legenda, cartao, lista]);
  }

  function itemDoHistorico(e: EnvioDoHistorico): HTMLElement {
    const chave = `envio:${e.id}`;
    const linha = linhaDoEnvio(e);
    const ver = botaoDeTexto(chave, "Ver", () => detalhes.acao<TextoDoApp>("envio", { id: e.id }));
    ver.setAttribute("aria-label", `Ver o envio de ${linha}`);
    const filhos: Node[] = [el("span", "diag-envio-linha", linha), ver];
    if (aberto?.chave === chave) {
      const apagar = com(el("button", "botao perigo", "Apagar este envio"), { type: "button", "data-opcao": `apagar-${e.id}` });
      apagar.addEventListener("click", () => void apagarEnvio(e.id, apagar));
      filhos.push(painelDeTexto(aberto, [apagar, botaoDaPasta()]));
    }
    return el("li", "diag-envio", undefined, filhos);
  }

  function ferramentas(): HTMLElement {
    const legenda = el("h3", "t-secao diag-legenda", "Ferramentas");
    return el("section", "diag-grupo", undefined, [legenda, el("div", "diag-botoes", undefined, [
      botaoDeAcao("copiarRelatorio", "Copiar relatório", "copiar-relatorio"),
      botaoDeAcao("abrirPastaLogs", "Abrir pasta de logs", "abrir-logs"),
    ])]);
  }

  function botaoDeAcao(acao: AcaoDoDiagnostico, rotulo: string, id: string): HTMLButtonElement {
    const b = com(el("button", "botao", rotulo), { type: "button", "data-opcao": id });
    b.addEventListener("click", () => void pedirAcao(acao));
    return b;
  }

  /** Abre (ou fecha, no segundo clique) o texto que o app mandar, logo abaixo. */
  function botaoDeTexto(chave: string, rotulo: string, ler: () => Promise<TextoDoApp>): HTMLButtonElement {
    const b = com(el("button", "botao", rotulo), { type: "button", "data-opcao": `ver-${chave}`, "aria-expanded": String(aberto?.chave === chave) });
    b.addEventListener("click", () => {
      if (aberto?.chave === chave) { fechar(); return; }
      b.disabled = true;
      void pedir(async () => {
        const t = await ler();
        aberto = { chave, titulo: t.titulo, texto: t.texto };
        desenhar();
        focar(`texto-${chave}`);
      }).finally(() => { b.disabled = false; });
    });
    return b;
  }

  function fechar(): void {
    const chave = aberto?.chave;
    aberto = null;
    desenhar();
    if (chave !== undefined) focar(`ver-${chave}`);
  }

  function painelDeTexto(a: Aberto, botoes: readonly HTMLElement[]): HTMLElement {
    const fecharBotao = com(el("button", "botao", "Fechar"), { type: "button", "data-opcao": `fechar-${a.chave}` });
    fecharBotao.addEventListener("click", fechar);
    const texto = com(el("pre", "", a.texto), { tabindex: "0", "data-opcao": `texto-${a.chave}`, "aria-label": a.titulo });
    return el("div", "diag-texto", undefined, [el("h4", "config-rotulo", a.titulo), texto, el("div", "diag-botoes", undefined, [...botoes, fecharBotao])]);
  }

  function botaoDaPasta(): HTMLButtonElement {
    const b = com(el("button", "botao", "Abrir a pasta local"), { type: "button", "data-opcao": "abrir-pasta" });
    b.addEventListener("click", () => void pedir(() => detalhes.acao("abrirPasta")));
    return b;
  }

  /** O app pergunta antes de apagar; o item some pelo `diag.mudou`. */
  async function apagarEnvio(id: string, botao: HTMLButtonElement): Promise<void> {
    botao.disabled = true;
    await pedir(async () => {
      const r = await detalhes.acao<{ apagado: boolean }>("apagar", { id }, { prazoMs: PRAZO_DE_APAGAR_MS });
      if (r.apagado && aberto?.chave === `envio:${id}`) { aberto = null; await reler(); desenhar(); }
    });
    botao.disabled = false;
  }

  /** Pede ao app uma ação e mostra a frase dele se ele recusar. */
  async function pedir(acao: () => Promise<unknown>): Promise<void> {
    erro.textContent = "";
    try { await acao(); }
    catch (e) { erro.textContent = frase(e); }
  }

  async function pedirAcao(acao: AcaoDoDiagnostico): Promise<void> {
    status.textContent = "";
    await pedir(async () => {
      await motor.diagAcao(acao);
      if (acao === "copiarRelatorio") status.textContent = "Relatório copiado. Cole no Discord ou mande para análise.";
    });
  }

  async function escolherModo(modo: ModoDoDiagnostico): Promise<void> {
    if (ocupado || atual === null || atual.modo === modo) return; // um pedido por vez
    ocupado = true;
    erro.textContent = "";
    try {
      const ficou = await motor.diagDefinirModo(modo);
      aplicada = ++saidas; // a resposta do app é um estado novo: leitura que saiu antes dela não pode vencê-la
      atual = { ...atual, modo: ficou };
    } catch (e) {
      erro.textContent = `Não deu para mudar o diagnóstico. ${frase(e)}`;
      await reler();
    } finally {
      ocupado = false;
      desenhar();
    }
  }

  async function alternarSoQuandoMarcar(ligado: boolean): Promise<void> {
    if (ocupado || atual === null) return;
    ocupado = true;
    erro.textContent = "";
    try {
      const ficou = await motor.configDefinir("soQuandoMarcarSerie", ligado);
      aplicada = ++saidas;
      atual = { ...atual, soQuandoMarcar: ficou };
    } catch (e) {
      erro.textContent = `Não deu para mudar essa opção. ${frase(e)}`;
      await reler();
    } finally {
      ocupado = false;
      desenhar();
    }
  }

  /** Lê sem desenhar nem mexer no erro (quem chama decide). */
  async function reler(): Promise<void> {
    const minha = ++saidas;
    try {
      const lida = await motor.diagObter();
      if (minha >= aplicada) { aplicada = minha; atual = lida; }
      falhouLeitura = false;
    } catch { falhouLeitura = atual === null; /* fica o que já estava na tela */ }
  }

  /** Uma leitura por vez: quem pede enquanto uma já está a caminho espera a mesma (abrir a aba pede de dois lugares). */
  let lendo: Promise<void> | null = null;
  function recarregar(): Promise<void> {
    lendo ??= (async () => {
      erro.textContent = "";
      await reler();
      if (atual === null) erro.textContent = "Não deu para ler o diagnóstico do app. Saia e volte para esta tela; se continuar, reabra o Streemu.";
      desenhar();
    })().finally(() => { lendo = null; });
    return lendo;
  }

  // Os ouvintes entram antes de qualquer leitura: um aviso que chegue durante a primeira não se perde.
  motor.aoMudarDiag((r) => { aplicada = ++saidas; atual = r; desenhar(); });
  detalhes.aoMudar(desenharRegistro);
  desenhar();
  return {
    elemento: raiz,
    mostrar() { if (atual === null) void recarregar(); },
    recarregar,
    sair() { if (registroCorpo.hidden === false) abrirRegistro(false); },
    saiuDaTela() { mostrarRegistro(false); },
  };
}

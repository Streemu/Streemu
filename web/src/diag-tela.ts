import type { AcaoDoDiagnostico, ModoDoDiagnostico, Motor, RespostaDiagnostico } from "./contrato";
import { com, el } from "./dom";
import {
  AVISO_DO_ANONIMO, DICA_SO_QUANDO_MARCAR, DICA_VER_E_APAGAR, FRASE_DE_PRIVACIDADE, HISTORICO_VAZIO, LINHA_DA_IA, NOTA_DA_SERIE, OPCOES_DE_MODO,
  linhaDoEnvio, modoVizinho, resumoDe, rotuloDeMarcar,
} from "./diag-modelo";
import { ErroDaPonte } from "./ponte";

function frase(erro: unknown): string {
  return erro instanceof ErroDaPonte ? erro.frase : "Não consegui falar com o app. Saia e volte para esta tela; se continuar, reabra o Streemu.";
}

/** A categoria Diagnóstico das Configurações (F9): o conteúdo que a `config-tela` põe no painel dela. Tem estado e escuta próprios (`diag.obter`, `diag.mudou`). */
export interface TelaDeDiagnostico {
  /** O nó a pôr no painel; o mesmo nó vale em todo desenho (ele se refaz sozinho). */
  readonly elemento: HTMLElement;
  /** A categoria ficou à vista: lê o estado do app se ainda não leu. */
  mostrar(): void;
  /** Lê de novo (a pessoa trocou para esta aba ou voltou às Configurações: o app só avisa mudança com a aba à vista). */
  recarregar(): Promise<void>;
}

/**
 * Desenha o Diagnóstico por cartões, como o resto das Configurações: resumo, escolha do envio (três opções, grupo de rádio), botões, séries da live enviadas (interruptor e histórico só leitura), ferramentas e o
 * que ainda só existe no app. A página só mostra e pede: o app é quem grava (`diag.definirModo`, `config.definir` do interruptor) e avisa de volta (`diag.mudou`). Nenhum texto do app vira HTML (`el` usa `textContent`).
 * Os textos da spec 018 (a frase de privacidade, o aviso do anônimo e a linha da IA) ficam sempre visíveis; o resto que se explica sozinho vai no tooltip.
 */
export function criarTelaDeDiagnostico(motor: Motor): TelaDeDiagnostico {
  let atual: RespostaDiagnostico | null = null;
  let ocupado = false;
  let falhouLeitura = false;
  // Leituras cruzadas, como na config-tela: um estado mais novo (aviso do app, resposta do pedido) não é coberto por uma leitura velha que volta depois.
  let saidas = 0;
  let aplicada = 0;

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
  raiz.append(erro, resumoCartao, corpo, status);

  const botoesDeAcao = new Set<HTMLButtonElement>();

  function desenhar(): void {
    const opcaoComFoco = (document.activeElement as HTMLElement | null)?.dataset["opcao"]; // o desenho refaz os controles: o foco volta para o mesmo
    botoesDeAcao.clear();
    if (atual === null) {
      resumoCartao.hidden = true;
      corpo.replaceChildren(el("p", "t-apoio", falhouLeitura ? "Não deu para ler o diagnóstico." : "Lendo o diagnóstico do app..."));
      return;
    }
    const r = atual;
    atualizarResumo(r);
    corpo.replaceChildren(envio(r), series(r), ferramentas(), avancado());
    if (opcaoComFoco) corpo.querySelector<HTMLElement>(`[data-opcao="${opcaoComFoco}"]`)?.focus();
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
    return el("section", "diag-grupo", undefined, [
      legenda, grupo,
      el("p", "t-apoio", FRASE_DE_PRIVACIDADE), el("p", "t-apoio", AVISO_DO_ANONIMO), el("p", "t-apoio", LINHA_DA_IA),
      el("div", "diag-botoes", undefined, [
        botaoDeAcao("marcar", rotuloDeMarcar(r.atalho), "marcar"),
        botaoDeAcao("verEnviado", "Ver o que é enviado", "ver-enviado"),
        botaoDeAcao("sobre", "Sobre o diagnóstico", "sobre"),
      ]),
    ]);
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
      : el("ul", "diag-historico", undefined, r.historico.map((e) => el("li", "diag-envio", linhaDoEnvio(e))));
    const legenda = el("h3", "t-secao diag-legenda", "Séries da live enviadas");
    legenda.title = NOTA_DA_SERIE;
    return el("section", "diag-grupo", undefined, [legenda, cartao, lista, faixaAbrirNoApp(DICA_VER_E_APAGAR)]);
  }

  function ferramentas(): HTMLElement {
    const legenda = el("h3", "t-secao diag-legenda", "Ferramentas");
    return el("section", "diag-grupo", undefined, [legenda, el("div", "diag-botoes", undefined, [
      botaoDeAcao("copiarRelatorio", "Copiar relatório", "copiar-relatorio"),
      botaoDeAcao("abrirPastaLogs", "Abrir pasta de logs", "abrir-logs"),
    ])]);
  }

  /** O que a web ainda não tem (encoder, latência SRT, detalhes técnicos e o log ao vivo): cada um só leva ao app, como o Firewall em Sistema. */
  function avancado(): HTMLElement {
    const legenda = el("h3", "t-secao diag-legenda", "Avançado");
    return el("section", "diag-grupo", undefined, [
      legenda,
      cartaoDeAbrirNoApp("avancado", "Encoder e latência SRT", "Deixe o encoder em Automático, a menos que a live não comece. A latência vale também para as lives que você assiste. Os dois voltam ao padrão quando o app abre."),
      cartaoDeAbrirNoApp("detalhes", "Detalhes técnicos e log ao vivo", "O estado do envio com o id do PC e da sessão, e o log do app ao vivo."),
    ]);
  }

  function cartaoDeAbrirNoApp(id: string, texto: string, dica: string): HTMLElement {
    const idRotulo = `diag-${id}-rotulo`;
    const rotulo = el("span", "config-rotulo", texto);
    rotulo.id = idRotulo;
    const b = com(el("button", "botao", "Abrir no app"), { type: "button", "data-opcao": id, "aria-labelledby": idRotulo });
    if (!motor.podeAbrirNoApp()) b.disabled = true;
    else b.addEventListener("click", () => void pedir(() => motor.configAbrirNoApp("diagnostico")));
    const c = el("div", "config-cartao", undefined, [rotulo, b]);
    c.title = dica;
    return c;
  }

  /** A frase curta com o botão que abre a tela do app nesta categoria (ver e apagar um envio é do app por enquanto). */
  function faixaAbrirNoApp(texto: string): HTMLElement {
    const filhos: Node[] = [el("span", "", texto)];
    if (motor.podeAbrirNoApp()) {
      const b = com(el("button", "botao", "Abrir no app"), { type: "button", "data-opcao": "ver-e-apagar" });
      b.addEventListener("click", () => void pedir(() => motor.configAbrirNoApp("diagnostico")));
      filhos.push(b);
    }
    return el("div", "config-frase", undefined, filhos);
  }

  function botaoDeAcao(acao: AcaoDoDiagnostico, rotulo: string, id: string): HTMLButtonElement {
    const b = com(el("button", "botao", rotulo), { type: "button", "data-opcao": id });
    if (!motor.podeAbrirNoApp()) b.disabled = true; // sem a tela do app (navegador) os botões que abrem janela dela não têm o que abrir
    b.addEventListener("click", () => void pedirAcao(acao));
    botoesDeAcao.add(b);
    return b;
  }

  /** Pede ao app uma ação e mostra a frase dele se ele recusar. */
  async function pedir(acao: () => Promise<void>): Promise<void> {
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

  // O ouvinte entra antes de qualquer leitura: um aviso que chegue durante a primeira não se perde.
  motor.aoMudarDiag((r) => { aplicada = ++saidas; atual = r; desenhar(); });
  desenhar();
  return {
    elemento: raiz,
    mostrar() { if (atual === null) void recarregar(); },
    recarregar,
  };
}

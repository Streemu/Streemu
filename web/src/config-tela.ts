import { CATEGORIAS, FRASE_SO_LEITURA, TEXTO_REINICIANDO, categoriaPorId, categoriasVisiveis,interruptorLigado, motivoDoBloqueio, opcaoEditavel, opcoesDaCategoria, rotuloDoCanal, soAbreNoApp, temSoLeitura, valorParaEnviar } from "./config-modelo";
import type { CategoriaDaTela, IdDaCategoria, OpcaoDeConfig } from "./config-modelo";
import type { CategoriaDeConfig, Motor, RespostaConfig } from "./contrato";
import { com, el } from "./dom";
import { icone } from "./icones";
import { criarTelaDeDiagnostico } from "./diag-tela";
import type { ArmazemDoPerfil } from "./perfil-estado";
import { criarTelaDePerfil } from "./perfil-tela";
import { ErroDaPonte } from "./ponte";

const TITULO = "Configurações";
const PADRAO: IdDaCategoria = "aparencia";

type OpcaoInterruptor = OpcaoDeConfig & { readonly controle: { readonly tipo: "interruptor" } };
const ehInterruptor = (o: OpcaoDeConfig): o is OpcaoInterruptor => o.controle.tipo === "interruptor";

export function frase(erro: unknown): string {
  return erro instanceof ErroDaPonte ? erro.frase : "Não consegui falar com o app. Saia e volte para esta tela; se continuar, reabra o Streemu.";
}

/**
 * Desenha as Configurações por categoria (047, seção 4). A página só mostra e pede: o app é quem grava (`config.definir`, pelo mesmo código da tela dele) e avisa de volta (`config.mudou`), e é por esse aviso
 * e pela resposta que a tela se desenha de novo. Faixas: o combo no topo (S), a coluna de categorias de 220 (M) e os cartões até 800 (L) são só CSS (`config.css`, `@container`); os dois seletores existem sempre.
 * Nenhum texto do app vira HTML (`el` usa `textContent`).
 * @param versaoApp a versão que o app disse no `app.iniciar` (a opção "Versão instalada" de Sistema).
 */
/** Acima disto o tempo da troca de aba não vai ao app (a janela esteve escondida e a pintura só veio ao voltar). */
const LIMITE_MS_CATEGORIA = 10_000;

/** `armazemDoPerfil`: quem já tem o armazém da F7 (a casca com a barra lateral) o passa, e as duas telas leem de uma fonte só; sem ele (o app de hoje) a categoria Perfil cria o seu. */
export async function montarConfiguracoes(raiz: HTMLElement, motor: Motor, versaoApp: string, armazemDoPerfil?: ArmazemDoPerfil): Promise<void> {
  let atual: RespostaConfig | null = null;
  let selecionada: IdDaCategoria = PADRAO;
  let ocupado = false;
  let reiniciando = false; // spec 053: a interface nova mudou e o app está fechando; a opção diz isso até a janela sumir
  // Leituras cruzadas: cada leitura leva um número ao sair; se um estado mais novo (aviso do app ou resposta do alternar) já foi aplicado, a leitura velha que volta depois não desenha por cima.
  let saidas = 0;
  let aplicada = 0;

  const erro = com(el("p", "erro-texto config-erro"), { role: "alert" });
  const painel = el("section", "config-painel");
  const combo = com(el("select", "campo config-combo"), { "aria-label": "Categoria das configurações" });
  const nav = com(el("nav", "config-categorias"), { "aria-label": "Categorias das configurações" });
  const botoesDaNav = new Map<IdDaCategoria, HTMLButtonElement>();
  const diagnostico = criarTelaDeDiagnostico(motor); // F9: a categoria Diagnóstico tem tela própria (diag-tela.ts)
  const perfil = motor.perfil === undefined ? null : criarTelaDePerfil(motor.perfil, armazemDoPerfil === undefined ? {} : { armazem: armazemDoPerfil }); // F7: a categoria Perfil também (perfil-tela.ts); o motor do navegador não tem e fica a frase

  for (const c of categoriasVisiveis(motor.podeAbrirNoApp())) {
    const opcao = el("option", "", c.rotulo);
    opcao.value = c.id;
    combo.append(opcao);
    const botao = com(el("button", "config-categoria", undefined, [icone(c.icone), el("span", "", c.rotulo)]), { type: "button" });
    botao.addEventListener("click", () => escolher(c.id));
    botoesDaNav.set(c.id, botao);
    nav.append(botao);
  }
  combo.addEventListener("change", () => escolher(combo.value as IdDaCategoria));

  raiz.replaceChildren(
    el("header", "pagina-cabecalho", undefined, [el("h1", "pagina-titulo", TITULO)]),
    el("div", "config-corpo", undefined, [combo, nav, el("div", "config-lado", undefined, [erro, painel])]),
  );

  function escolher(id: IdDaCategoria): void {
    const inicio = performance.now();
    const mudou = id !== selecionada;
    if (mudou) perfil?.fecharCartao();
    selecionada = id;
    erro.textContent = "";
    desenhar();
    if (mudou) informarCategoria(inicio);
    if (mudou && id === "diagnostico") void diagnostico.recarregar(); // o app só avisa mudança do Diagnóstico com a aba à vista
  }

  /**
   * Telemetria (plano 048): diz ao app qual aba está à vista. Com `inicio` (só a troca de aba: clique até a pintura) manda também o tempo; sem ele (abertura ou volta às Configurações) só a página,
   * porque aquela medida inclui a montagem e a ida e volta do `config.obter`, que não se compara à troca de categoria do WinForms. Acima de 10 s o tempo não vale (janela escondida entre o clique e a pintura): vai só a página.
   * Falha da ponte não pode quebrar a página: some em silêncio.
   */
  function informarCategoria(inicio?: number): void {
    try {
      const pagina = selecionada;
      if (inicio === undefined) { motor.configCategoria(pagina).catch(() => { /* telemetria */ }); return; }
      requestAnimationFrame(() => {
        const ms = Math.round(performance.now() - inicio);
        try { (ms >= 0 && ms <= LIMITE_MS_CATEGORIA ? motor.configCategoria(pagina, ms) : motor.configCategoria(pagina)).catch(() => { /* telemetria */ }); } catch { /* telemetria */ }
      });
    } catch { /* telemetria */ }
  }

  function desenhar(): void {
    for (const [id, botao] of botoesDaNav) {
      if (id === selecionada) botao.setAttribute("aria-current", "true"); else botao.removeAttribute("aria-current");
      botao.classList.toggle("selecionada", id === selecionada);
    }
    combo.value = selecionada;
    const categoria = categoriaPorId(selecionada) ?? CATEGORIAS[0]!;
    const opcaoComFoco = (document.activeElement as HTMLElement | null)?.dataset["opcao"]; // o desenho refaz os controles: o foco volta para o mesmo
    painel.replaceChildren(...conteudoDoPainel(categoria));
    painel.setAttribute("aria-labelledby", "config-titulo-categoria");
    if (opcaoComFoco) painel.querySelector<HTMLElement>(`[data-opcao="${opcaoComFoco}"]`)?.focus();
  }

  function conteudoDoPainel(categoria: CategoriaDaTela): Node[] {
    const titulo = el("h2", "t-secao config-titulo", categoria.rotulo);
    titulo.id = "config-titulo-categoria";
    const filhos: Node[] = [titulo];
    if (atual === null) { filhos.push(el("p", "t-apoio", "Lendo as configurações do app...")); return filhos; }
    const r = atual;
    if (categoria.telaPropria === "diagnostico") {
      filhos.push(diagnostico.elemento);
      diagnostico.mostrar();
      return filhos;
    }
    if (categoria.telaPropria === "perfil" && perfil !== null) { // F7: o cartão, o fichário e os amigos; o resto do Perfil (nome, avatar, conta) segue na tela do app
      filhos.push(perfil.elemento, faixaDeFrase("Para mudar o nome, o avatar e a conta, use a tela do app.", categoria.abrirNoApp));
      perfil.mostrar();
      return filhos;
    }
    if (categoria.aindaNaoChegou) {
      filhos.push(faixaDeFrase(categoria.aindaNaoChegou, categoria.abrirNoApp));
      return filhos;
    }
    if (temSoLeitura(categoria, r)) filhos.push(faixaDeFrase(FRASE_SO_LEITURA, categoria.abrirNoApp));
    for (const o of opcoesDaCategoria(categoria, r)) if (!soAbreNoApp(o, motor)) filhos.push(cartao(o, r));
    return filhos;
  }

  /** A frase curta da categoria e, quando o motor sabe, o botão que abre a tela do app nela. */
  function faixaDeFrase(texto: string, categoria: CategoriaDeConfig): HTMLElement {
    const filhos: Node[] = [el("span", "", texto)];
    if (motor.podeAbrirNoApp()) {
      const botao = com(el("button", "botao", "Abrir no app"), { type: "button" });
      botao.addEventListener("click", () => void pedir(() => motor.configAbrirNoApp(categoria)));
      filhos.push(botao);
    }
    return el("div", "config-frase", undefined, filhos);
  }

  function cartao(o: OpcaoDeConfig, r: RespostaConfig): HTMLElement {
    const idRotulo = `config-${o.id}-rotulo`;
    const idDica = `config-${o.id}-dica`;
    const rotulo = el("span", "config-rotulo", o.rotulo);
    rotulo.id = idRotulo;
    const filhos: Node[] = [rotulo, controleDe(o, r, idRotulo, o.dica ? idDica : undefined)];
    const estado = estadoDaOpcao(o, r);
    if (estado) filhos.push(com(el("span", "config-estado t-apoio", estado), { role: "status" })); // o que bloqueia ou o que está acontecendo fica à vista, não só no tooltip
    if (o.dica) {
      const dica = el("span", "somente-leitor", o.dica); // o tooltip é do mouse; o leitor de tela lê a dica por aqui
      dica.id = idDica;
      filhos.push(dica);
    }
    const c = el("div", "config-cartao", undefined, filhos);
    if (o.dica) c.title = o.dica;
    return c;
  }

  function controleDe(o: OpcaoDeConfig, r: RespostaConfig, idRotulo: string, idDica: string | undefined): HTMLElement {
    const c = o.controle;
    if (c.tipo === "versao") return el("span", "config-valor mono", versaoApp);
    if (c.tipo === "valor") return el("span", "config-valor", rotuloDoCanal(r.valores[c.chave]));
    if (c.tipo === "botao") {
      const b = com(el("button", "botao", c.rotulo), { type: "button", "data-opcao": o.id, "aria-labelledby": idRotulo });
      if (idDica) b.setAttribute("aria-describedby", idDica);
      if ("abrirNoApp" in c.acao && !motor.podeAbrirNoApp()) b.disabled = true;
      else if ("procurarAtualizacao" in c.acao) {
        b.addEventListener("click", () => {
          if (b.disabled) return;
          b.disabled = true;
          b.textContent = "Procurando...";
          void pedir(() => motor.procurarAtualizacao()).finally(() => { b.disabled = false; b.textContent = c.rotulo; });
        });
      } else {
        const acao = c.acao;
        b.addEventListener("click", () => void pedir(() => ("tela" in acao ? motor.abrirTela(acao.tela) : motor.configAbrirNoApp(acao.abrirNoApp))));
      }
      return b;
    }
    const ligado = ehInterruptor(o) && interruptorLigado(o, r);
    const b = com(el("button", "interruptor"), { type: "button", role: "switch", "aria-checked": String(ligado), "aria-labelledby": idRotulo, "data-opcao": o.id });
    if (idDica) b.setAttribute("aria-describedby", idDica);
    if (!opcaoEditavel(o) || motivoDoBloqueio(o, r) !== undefined || (o.reinicia && reiniciando)) b.disabled = true; // só leitura até a fatia que a liberar (a frase da categoria diz onde mudar), ou bloqueada agora (spec 053)
    else if (ehInterruptor(o)) b.addEventListener("click", () => void alternar(o, b.getAttribute("aria-checked") !== "true"));
    return b;
  }

  /** A linha de estado da opção (spec 053): o motivo do bloqueio, o reinício a caminho ou o erro da última troca. */
  function estadoDaOpcao(o: OpcaoDeConfig, r: RespostaConfig): string | undefined {
    if (!o.reinicia) return undefined;
    if (reiniciando) return TEXTO_REINICIANDO;
    const erroDaTroca = r.valores.interfaceNovaErro;
    return motivoDoBloqueio(o, r) ?? (typeof erroDaTroca === "string" ? erroDaTroca : undefined);
  }

  /** Pede ao app uma ação (abrir uma tela) e mostra a frase dele se ele recusar. */
  async function pedir(acao: () => Promise<void>): Promise<void> {
    erro.textContent = "";
    try { await acao(); }
    catch (e) { erro.textContent = frase(e); }
  }

  async function alternar(o: OpcaoInterruptor, ligadoNovo: boolean): Promise<void> {
    if (ocupado || atual === null) return; // um pedido por vez: o app responde em milissegundos e o clique duplo não deve inverter duas vezes
    ocupado = true;
    erro.textContent = "";
    try {
      const chave = o.controle.chave;
      if (chave !== "dicasDeUso" && chave !== "animacoesLeves" && chave !== "avisosDesligados" && chave !== "interfaceNova") return; // a tela só chama com as editáveis; o tipo exige a conferência
      const ficou = await motor.configDefinir(chave, valorParaEnviar(o, ligadoNovo));
      aplicada = ++saidas; // a resposta do app é um estado novo: leitura que saiu antes dela não pode vencê-la
      atual = { ...atual, valores: { ...atual.valores, [chave]: ficou, ...(o.reinicia ? { interfaceNovaErro: undefined } : {}) } };
      if (o.reinicia) reiniciando = true;
    } catch (e) {
      erro.textContent = `Não deu para mudar essa opção. ${frase(e)}`;
      const minha = ++saidas;
      try {
        const lida = await motor.configObter();
        if (minha >= aplicada) { aplicada = minha; atual = lida; }
      } catch { /* fica o que já estava na tela */ }
    } finally {
      ocupado = false;
      desenhar();
    }
  }

  /** Lê de novo (a primeira vez e a cada volta à tela: o estado pode ter mudado pela tela do app sem aviso). Sem resposta, a frase do erro fica no alto e a tela segue com o que tinha. */
  async function recarregar(): Promise<void> {
    const minha = ++saidas;
    try {
      const lida = await motor.configObter();
      if (minha >= aplicada) { aplicada = minha; atual = lida; }
      // F9: o app pode pedir uma aba (o sinal do diagnóstico abre direto no Diagnóstico); vem uma vez só, então vale mesmo se esta leitura perdeu a corrida
      if (lida.irPara !== undefined && categoriaPorId(lida.irPara) !== undefined && lida.irPara !== selecionada) {
        selecionada = lida.irPara;
        if (selecionada === "diagnostico") void diagnostico.recarregar();
      }
      erro.textContent = "";
    } catch (e) {
      // Já há um desenho bom: a falha de uma releitura não o apaga nem o cobre de erro.
      if (atual === null) erro.textContent = `Não deu para ler as configurações do app. ${frase(e)}`;
    }
    desenhar();
  }

  // Os ouvintes entram ANTES do primeiro await: um aviso que chegue durante a primeira leitura não se perde.
  motor.aoMudarConfig((r) => { aplicada = ++saidas; atual = r; if (r.valores.interfaceNovaErro !== undefined) reiniciando = false; desenhar(); }); // erro da troca: o app não vai reiniciar
  // Ao voltar às Configurações o app esqueceu a aba (saiu da tela): a página diz de novo qual está à vista, sem tempo.
  motor.aoAbrirTela((tela) => {
    perfil?.fecharCartao(); // o cartão do Perfil flutua sobre a página inteira: não pode ficar aberto ao trocar de tela
    if (tela === "configuracoes") {
      void recarregar().then(() => informarCategoria());
      if (selecionada === "perfil") void perfil?.recarregar();
    }
  });
  desenhar(); // a moldura já aparece enquanto o app responde
  await recarregar();
  informarCategoria(); // a aba da abertura, sem tempo
}

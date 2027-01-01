import { APARELHOS, CATEGORIAS, TEXTO_REINICIANDO, categoriaPorId, categoriasVisiveis, comPendentes, emGrupos, interruptorLigado, motivoDoBloqueio, opcoesDaCategoria, previaDoSelo, semUsoAqui, valorParaEnviar } from "./config-modelo";
import type { Aparelho } from "./captura-web";
import { consumirPedidoDeOutrosAparelhos } from "./destino-outros-aparelhos";
import type { CategoriaDaTela, Controle, IdDaCategoria, OpcaoDeConfig } from "./config-modelo";
import type { ChaveEditavel, EstadoDosAjustes, Motor, RespostaConfig, ValorDeConfig } from "./contrato";
import { com, el } from "./dom";
import { icone } from "./icones";
import { criarTelaDeDiagnostico } from "./diag-tela";
import { LINK_DO_ANDROID, linhasDeOutrosAparelhos } from "./outros-aparelhos-modelo";
import { criarLinhaDeAparelho } from "./outros-aparelhos-tela";
import type { EstadoDaMinhaConta } from "./perfil-conta-modelo";
import type { ArmazemDoPerfil } from "./perfil-estado";
import { criarTelaDePerfil } from "./perfil-tela";
import { ErroDaPonte } from "./ponte";
import { marcaDaTela, rodapeComMumu } from "./telas/base";

const TITULO = "Configurações";
const PADRAO: IdDaCategoria = "aparencia";

export function frase(erro: unknown): string {
  return erro instanceof ErroDaPonte ? erro.frase : "Não consegui falar com o app. Saia e volte para esta tela; se continuar, reabra o Streemu.";
}

/** Um cartão de opção: o nó fica o mesmo entre os desenhos (foco, rolagem e arraste não se perdem). */
interface Cartao {
  readonly no: HTMLElement;
  atualizar(r: RespostaConfig): void;
}

interface Controlado {
  readonly no: HTMLElement;
  /** Devolve a linha de estado do próprio controle, se ele tem uma (o Firewall). */
  atualizar(r: RespostaConfig, desabilitado: boolean): string | undefined;
}

/** Acima disto o tempo da troca de aba não vai ao app (a janela esteve escondida e a pintura só veio ao voltar). */
const LIMITE_MS_CATEGORIA = 10_000;

/**
 * Desenha as Configurações por categoria (047, seção 4). A página só mostra e pede: o app é quem grava (`config.definir`, pelo mesmo código da tela dele) e avisa de volta (`config.mudou`), e é por esse aviso
 * e pela resposta que a tela se atualiza. Faixas: o combo no topo (S), a coluna de categorias (M) e as seções lado a lado (larga) são só CSS (`config.css`, `@container`); os dois seletores existem sempre.
 * Nenhum texto do app vira HTML (`el` usa `textContent`).
 * @param versaoApp a versão que o app disse no `app.iniciar` (a opção "Versão instalada" de Sistema).
 * @param armazemDoPerfil quem já tem o armazém da F7 (a casca com a barra lateral) o passa, e as duas telas leem de uma fonte só; sem ele (o app de hoje) a categoria Perfil cria o seu.
 */
export async function montarConfiguracoes(raiz: HTMLElement, motor: Motor, versaoApp: string, armazemDoPerfil?: ArmazemDoPerfil): Promise<void> {
  let atual: RespostaConfig | null = null;
  let selecionada: IdDaCategoria = PADRAO;
  let reiniciando = false; // spec 053: a interface nova mudou e o app está fechando; a opção diz isso até a janela sumir
  // Leituras cruzadas: cada leitura leva um número ao sair; se um estado mais novo (aviso do app ou resposta de uma troca) já foi aplicado, a leitura velha que volta depois não desenha por cima.
  let saidas = 0;
  let aplicada = 0;
  // Trocas na ordem dos cliques; a resposta velha de uma chave com outra troca a caminho não volta a tela para trás.
  let fila: Promise<void> = Promise.resolve();
  const aCaminho = new Map<ChaveEditavel, number>();
  let desenhado = "";

  const erro = com(el("p", "erro-texto config-erro"), { role: "alert" });
  const painel = el("section", "config-painel");
  const combo = com(el("select", "campo config-combo"), { "aria-label": "Categoria das configurações" });
  const nav = com(el("nav", "config-categorias"), { "aria-label": "Categorias das configurações" });
  const botoesDaNav = new Map<IdDaCategoria, HTMLButtonElement>();
  const cartoes = new Map<string, Cartao>();
  const diagnostico = criarTelaDeDiagnostico(motor); // F9: a categoria Diagnóstico tem tela própria (diag-tela.ts)
  const perfil = motor.perfil === undefined ? null : criarTelaDePerfil(motor.perfil, { conta: motor.modulo<EstadoDaMinhaConta>("minhaconta"), ...(armazemDoPerfil === undefined ? {} : { armazem: armazemDoPerfil }) }); // F7: a categoria Perfil também (perfil-tela.ts); o motor do navegador não tem e fica a frase
  const ajustes = motor.modulo<EstadoDosAjustes>("ajustes"); // Firewall e selo de exemplo
  const aparelhos = linhasDeOutrosAparelhos(motor.temApp(), navigator as Aparelho); // o aparelho não muda com a página aberta

  for (const c of categoriasVisiveis(motor.temApp())) {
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
    el("header", "pagina-cabecalho", undefined, [marcaDaTela("ajustes", [el("h1", "pg-titulo pagina-titulo", TITULO)])]),
    el("div", "config-corpo", undefined, [combo, nav, el("div", "config-lado", undefined, [erro, painel])]),
  );

  function escolher(id: IdDaCategoria): void {
    const inicio = performance.now();
    const mudou = id !== selecionada;
    if (mudou) { perfil?.fecharCartao(); diagnostico.sair(); }
    selecionada = id;
    erro.textContent = "";
    desenhar();
    if (mudou) { informarCategoria(inicio); aoEntrarNaCategoria(); }
  }

  /** O app só avisa o que mudou com a categoria à vista: ao entrar, a página pergunta. */
  function aoEntrarNaCategoria(): void {
    if (selecionada === "diagnostico") void diagnostico.recarregar();
    if (selecionada !== "sistema" || !motor.temApp()) return;
    ajustes.obter().catch(() => { /* o cartão fica com "Conferindo" */ });
    ajustes.acao("conferirFirewall").catch(() => { /* idem */ });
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
    desenharPainel(categoriaPorId(selecionada) ?? CATEGORIAS[0]!);
  }

  /** O painel só é remontado quando muda o conjunto de cartões; no resto, cada um se atualiza no lugar. */
  function desenharPainel(categoria: CategoriaDaTela): void {
    const r = atual;
    const lista = r === null || categoria.telaPropria !== undefined ? [] : opcoesDaCategoria(categoria, r).filter((o) => !semUsoAqui(o, motor, aparelhos));
    const assinatura = r === null ? "lendo" : `${categoria.id}:${lista.map((o) => o.id).join(",")}`;
    if (assinatura !== desenhado) {
      desenhado = assinatura;
      const comFoco = (document.activeElement as HTMLElement | null)?.dataset["opcao"];
      painel.replaceChildren(...montarPainel(categoria, r, lista));
      painel.setAttribute("aria-labelledby", "config-titulo-categoria");
      if (comFoco) painel.querySelector<HTMLElement>(`[data-opcao="${comFoco}"]`)?.focus();
    }
    if (r === null) return;
    if (categoria.telaPropria === "diagnostico") diagnostico.mostrar();
    else if (categoria.telaPropria === "perfil") perfil?.mostrar();
    else for (const o of lista) cartoes.get(o.id)!.atualizar(r);
  }

  function montarPainel(categoria: CategoriaDaTela, r: RespostaConfig | null, lista: readonly OpcaoDeConfig[]): Node[] {
    const titulo = el("h2", "t-secao config-titulo", categoria.rotulo);
    titulo.id = "config-titulo-categoria";
    if (r === null) return [titulo, el("p", "t-apoio", "Lendo as configurações do app...")];
    if (categoria.telaPropria === "diagnostico") return [titulo, diagnostico.elemento];
    if (categoria.telaPropria === "perfil") {
      // Encaixe do Perfil: nome, avatar e conta (fatia A2) entram na própria tela de Perfil (perfil-tela.ts).
      if (perfil !== null) return [titulo, perfil.elemento];
      return [titulo, el("div", "config-frase", undefined, [el("span", "", categoria.aindaNaoChegou ?? "")])];
    }
    const grupos = emGrupos(lista).map((g, i) => {
      const nos = g.opcoes.map((o) => cartaoDe(o).no);
      if (g.titulo === undefined) return el("section", "config-grupo", undefined, nos);
      const h = el("h3", "t-secao config-grupo-titulo", g.titulo);
      h.id = `config-grupo-${categoria.id}-${i}`;
      const destino = g.titulo === APARELHOS;
      if (destino) h.tabIndex = -1; // o "Ver como" do cartão do Início põe o foco aqui
      return com(el("section", "config-grupo", undefined, [h, ...nos]), { "aria-labelledby": h.id, ...(destino ? { "data-grupo": "outros-aparelhos" } : {}) });
    });
    return [titulo, el("div", "config-grupos", undefined, grupos), rodapeComMumu()]; // ela só se desenha se sobrarem 200 px (categoria curta)
  }

  function cartaoDe(o: OpcaoDeConfig): Cartao {
    let cartao = cartoes.get(o.id);
    if (cartao === undefined) cartoes.set(o.id, (cartao = criarCartao(o)));
    return cartao;
  }

  function criarCartao(o: OpcaoDeConfig): Cartao {
    if (o.controle.tipo === "aparelho") {
      const versao = o.controle.versao;
      const no = criarLinhaDeAparelho(aparelhos.find((l) => l.versao === versao)!, {
        abrirNavegador: () => void pedir(() => ajustes.acao("abrirNavegador")),
        copiarLinkDoAndroid: async () => {
          if (motor.temApp()) await ajustes.acao("copiarLinkAndroid");
          else await navigator.clipboard.writeText(LINK_DO_ANDROID);
        },
      });
      return { no, atualizar: () => undefined };
    }
    const idRotulo = `config-${o.id}-rotulo`;
    const idDica = `config-${o.id}-dica`;
    const rotulo = el("span", "config-rotulo", o.rotulo);
    rotulo.id = idRotulo;
    const estado = com(el("span", "config-estado t-apoio"), { role: "status" }); // o que bloqueia ou o que está acontecendo fica à vista, não só no tooltip
    estado.hidden = true;
    const controle = criarControle(o, o.controle, idRotulo, o.dica ? idDica : undefined);
    const no = el("div", `config-cartao config-cartao-${o.controle.tipo}`, undefined, [rotulo, controle.no, estado]);
    if (o.dica) {
      const dica = el("span", "somente-leitor", o.dica); // o tooltip é do mouse; o leitor de tela lê a dica por aqui
      dica.id = idDica;
      no.append(dica);
      no.title = o.dica;
    }
    return {
      no,
      atualizar(r) {
        const motivo = motivoDoBloqueio(o, r);
        const desabilitado = motivo !== undefined || (o.reinicia === true && reiniciando) || (o.ativaSe !== undefined && !o.ativaSe(r));
        const erroDaTroca = o.reinicia ? r.valores.interfaceAntigaErro : undefined;
        const texto = controle.atualizar(r, desabilitado)
          ?? (o.reinicia && reiniciando ? TEXTO_REINICIANDO : motivo ?? (typeof erroDaTroca === "string" ? erroDaTroca : undefined));
        estado.hidden = texto === undefined;
        if (estado.textContent !== (texto ?? "")) estado.textContent = texto ?? "";
      },
    };
  }

  /** `c` é o controle da opção sem o "aparelho", que é uma linha inteira (`criarCartao`). */
  function criarControle(o: OpcaoDeConfig, c: Exclude<Controle, { readonly tipo: "aparelho" }>, idRotulo: string, idDica: string | undefined): Controlado {
    const descrito: Record<string, string> = idDica === undefined ? {} : { "aria-describedby": idDica };
    if (c.tipo === "versao") return { no: el("span", "config-valor mono", versaoApp), atualizar: () => undefined };
    if (c.tipo === "interruptor") {
      const b = com(el("button", "interruptor"), { type: "button", role: "switch", "aria-checked": "false", "aria-labelledby": idRotulo, "data-opcao": o.id, ...descrito });
      b.addEventListener("click", () => definir(o, c.chave, valorParaEnviar({ ...o, controle: c }, b.getAttribute("aria-checked") !== "true")));
      return {
        no: b,
        atualizar(r, desabilitado) {
          b.setAttribute("aria-checked", String(interruptorLigado({ ...o, controle: c }, r)));
          b.disabled = desabilitado;
          return undefined;
        },
      };
    }
    if (c.tipo === "escolha" && c.lista) {
      const select = com(el("select", "campo config-lista"), { "aria-labelledby": idRotulo, "data-opcao": o.id, ...descrito });
      for (const e of c.opcoes) {
        const item = el("option", "", e.rotulo);
        item.value = e.valor;
        select.append(item);
      }
      select.addEventListener("change", () => definir(o, c.chave, select.value));
      return {
        no: select,
        atualizar(r, desabilitado) {
          const v = String(r.valores[c.chave] ?? "");
          if (select.value !== v) select.value = v;
          select.disabled = desabilitado;
          return undefined;
        },
      };
    }
    if (c.tipo === "escolha") {
      const grupo = com(el("div", "config-segmentos"), { role: "radiogroup", "aria-labelledby": idRotulo, ...descrito });
      const radios = c.opcoes.map((e) => {
        const radio = com(el("input", ""), { type: "radio", name: `config-${o.id}`, value: e.valor, "data-opcao": `${o.id}-${e.valor}` });
        radio.addEventListener("change", () => definir(o, c.chave, e.valor));
        grupo.append(el("label", "config-segmento", undefined, [radio, el("span", "", e.rotulo)]));
        return radio;
      });
      return {
        no: grupo,
        atualizar(r, desabilitado) {
          for (const radio of radios) { radio.checked = radio.value === r.valores[c.chave]; radio.disabled = desabilitado; }
          return undefined;
        },
      };
    }
    if (c.tipo === "faixa") {
      const entrada = com(el("input", "config-faixa"), { type: "range", min: String(c.min), max: String(c.max), step: String(c.passo), "aria-labelledby": idRotulo, "data-opcao": o.id, ...descrito });
      const numero = el("output", "config-valor mono");
      let arrastando = false;
      const encher = (): void => { entrada.style.setProperty("--cheio", `${((Number(entrada.value) - c.min) / (c.max - c.min || 1)) * 100}%`); };
      entrada.addEventListener("input", () => {
        arrastando = true;
        encher();
        numero.textContent = `${entrada.value}%`;
        if (atual !== null) cartoes.get("selo-previa")?.atualizar({ ...atual, valores: { ...atual.valores, [c.chave]: Number(entrada.value) } }); // a prévia acompanha o arraste
      });
      entrada.addEventListener("change", () => { arrastando = false; definir(o, c.chave, Number(entrada.value)); });
      return {
        no: el("div", "config-faixa-grupo", undefined, [entrada, numero]),
        atualizar(r, desabilitado) {
          entrada.disabled = desabilitado;
          if (arrastando) return undefined;
          entrada.value = String(r.valores[c.chave] ?? c.max);
          encher();
          numero.textContent = `${entrada.value}%`;
          return undefined;
        },
      };
    }
    if (c.tipo === "previaSelo") return criarPrevia();
    if (c.tipo === "firewall") {
      const b = com(el("button", "botao", "Liberar agora"), { type: "button", "data-opcao": o.id, ...descrito });
      b.addEventListener("click", () => {
        b.disabled = true;
        void pedir(() => ajustes.acao("firewall", {}, { prazoMs: 6 * 60_000 }));
      });
      return {
        no: b,
        atualizar() {
          const f = ajustes.estado?.firewall;
          const texto = f?.estado === "liberado" ? "Abrir o Firewall" : "Liberar agora";
          if (b.textContent !== texto) b.textContent = texto;
          b.disabled = f === undefined || f.estado === "verificando" || f.ocupado;
          return f?.frase ?? "Conferindo o Firewall do Windows...";
        },
      };
    }
    const b = com(el("button", "botao", c.rotulo), { type: "button", "data-opcao": o.id, "aria-labelledby": idRotulo, ...descrito });
    const acao = c.acao;
    b.addEventListener("click", () => {
      if ("tela" in acao) void pedir(() => motor.abrirTela(acao.tela));
      else if ("verSelo" in acao) void pedir(() => ajustes.acao("verSelo"));
      else if ("verReacoes" in acao) void pedir(() => ajustes.acao("verReacoes"));
      else {
        b.disabled = true;
        b.textContent = "Procurando...";
        void pedir(() => motor.procurarAtualizacao()).finally(() => { b.disabled = false; b.textContent = c.rotulo; });
      }
    });
    return { no: b, atualizar: () => undefined };
  }

  /** A maquete do selo: uma tela pequena com o selo no canto, no estilo, tamanho e opacidade escolhidos (`Ui/LiveBadge.cs`). */
  function criarPrevia(): Controlado {
    const selo = el("span", "selo", undefined, [el("span", "selo-ponto"), el("span", "selo-texto", "AO VIVO"), el("span", "selo-detalhe", "3 assistindo · 12:34")]);
    const fotos = el("span", "selo-fotos", undefined, ["B", "C", "R"].map((l) => el("span", "selo-foto", l))); // exemplo, como no selo real
    const marca = el("div", "selo-marca", undefined, [selo, fotos]);
    const desligado = el("span", "selo-desligado t-apoio", "Sinal desligado");
    const no = com(el("div", "selo-previa", undefined, [marca, desligado]), { role: "img" });
    return {
      no,
      atualizar(r) {
        const p = previaDoSelo(r);
        no.setAttribute("aria-label", p.ligado ? "Prévia do sinal de ao vivo sobre a tela" : "Prévia: sinal desligado");
        marca.hidden = !p.ligado;
        desligado.hidden = p.ligado;
        marca.className = `selo-marca selo-${p.canto}${p.centro ? " selo-no-centro" : ""}`;
        selo.className = `selo selo-${p.estilo} selo-${p.tamanho}${p.piscar ? " selo-piscando" : ""}`;
        marca.style.opacity = String(p.opacidade);
        fotos.hidden = !p.fotos;
        return undefined;
      },
    };
  }

  /** Pede ao app uma ação (abrir uma tela, o Firewall) e mostra a frase dele se ele recusar. */
  async function pedir(acao: () => Promise<unknown>): Promise<void> {
    erro.textContent = "";
    try { await acao(); }
    catch (e) { erro.textContent = frase(e); desenhar(); }
  }

  /** A tela muda no clique; o app grava e responde o valor que ficou (recusou: volta ao que ele tem, com a frase). A opção que reinicia o app só muda depois do aceite. */
  function definir(o: OpcaoDeConfig, chave: ChaveEditavel, valor: ValorDeConfig): void {
    if (atual === null) return;
    erro.textContent = "";
    const aplicar = (v: ValorDeConfig): void => {
      if (atual !== null) atual = { ...atual, valores: { ...atual.valores, [chave]: v, ...(o.reinicia ? { interfaceAntigaErro: undefined } : {}) } };
      aplicada = ++saidas; // um estado mais novo: leitura que saiu antes não pode vencê-lo
    };
    if (!o.reinicia) { aplicar(valor); desenhar(); }
    aCaminho.set(chave, (aCaminho.get(chave) ?? 0) + 1);
    fila = fila.then(async () => {
      try {
        const ficou = await motor.configDefinir(chave, valor);
        const restam = (aCaminho.get(chave) ?? 1) - 1;
        aCaminho.set(chave, restam);
        if (o.reinicia) reiniciando = true;
        if (restam === 0) aplicar(ficou);
      } catch (e) {
        aCaminho.set(chave, (aCaminho.get(chave) ?? 1) - 1);
        erro.textContent = `Não deu para mudar essa opção. ${frase(e)}`;
        const minha = ++saidas;
        try {
          const lida = await motor.configObter();
          if (minha >= aplicada) { aplicada = minha; atual = comPendentes(lida, atual, aCaminho); }
        } catch { /* fica o que já estava na tela */ }
      }
      desenhar();
    });
  }

  /** Lê de novo (a primeira vez e a cada volta à tela: o estado pode ter mudado pela tela do app sem aviso). Sem resposta, a frase do erro fica no alto e a tela segue com o que tinha. */
  async function recarregar(): Promise<void> {
    const minha = ++saidas;
    try {
      const lida = await motor.configObter();
      if (minha >= aplicada) { aplicada = minha; atual = comPendentes(lida, atual, aCaminho); }
      // F9: o app pode pedir uma aba (o sinal do diagnóstico abre direto no Diagnóstico); vem uma vez só, então vale mesmo se esta leitura perdeu a corrida
      if (lida.irPara !== undefined && lida.irPara !== selecionada && categoriaPorId(lida.irPara) !== undefined) {
        diagnostico.sair(); // o registro ao vivo não segue juntando linhas com a aba fora da vista
        selecionada = lida.irPara;
      }
      erro.textContent = "";
    } catch (e) {
      // Já há um desenho bom: a falha de uma releitura não o apaga nem o cobre de erro.
      if (atual === null) erro.textContent = `Não deu para ler as configurações do app. ${frase(e)}`;
    }
    // "Ver como" no cartão do Início (spec 063): Sistema, rolado até "Em outros aparelhos"
    const aosAparelhos = consumirPedidoDeOutrosAparelhos();
    if (aosAparelhos && selecionada !== "sistema") {
      diagnostico.sair();
      perfil?.fecharCartao();
      selecionada = "sistema";
    }
    desenhar();
    aoEntrarNaCategoria();
    if (aosAparelhos) mostrarOutrosAparelhos();
  }

  function mostrarOutrosAparelhos(): void {
    const secao = painel.querySelector<HTMLElement>('[data-grupo="outros-aparelhos"]');
    if (secao === null) return;
    requestAnimationFrame(() => { // depois de a tela estar à vista
      // só o painel rola: o scrollIntoView também subiria a página inteira, que não volta sozinha
      painel.scrollTop += secao.getBoundingClientRect().top - painel.getBoundingClientRect().top;
      secao.querySelector<HTMLElement>("h3")?.focus({ preventScroll: true });
    });
  }

  // Os ouvintes entram ANTES do primeiro await: um aviso que chegue durante a primeira leitura não se perde.
  motor.aoMudarConfig((r) => { aplicada = ++saidas; atual = comPendentes(r, atual, aCaminho); if (r.valores.interfaceAntigaErro !== undefined) reiniciando = false; desenhar(); }); // erro da troca: o app não vai reiniciar
  ajustes.aoMudar(() => desenhar());
  motor.aoFecharTela(() => { perfil?.fecharCartao(); diagnostico.saiuDaTela(); });
  // Ao voltar às Configurações o app esqueceu a aba (saiu da tela): a página diz de novo qual está à vista, sem tempo.
  motor.aoAbrirTela((tela) => {
    perfil?.fecharCartao(); // o cartão do Perfil flutua sobre a página inteira: não pode ficar aberto ao trocar de tela
    if (tela !== "configuracoes") { diagnostico.saiuDaTela(); return; }
    void recarregar().then(() => informarCategoria());
    if (selecionada === "perfil") void perfil?.recarregar();
  });
  desenhar(); // a moldura já aparece enquanto o app responde
  await recarregar();
  informarCategoria(); // a aba da abertura, sem tempo
}

// O menu de emotes (spec 060, 5.1; spec 061): uma grade que se mexe. Sem emote de grupo é só a grade dos globais; com grupos, ganha abas que rolam até a seção e um título em cada uma, para em cinco
// linhas e, com mais de 30, tem busca. O mesmo desenho na janelinha do app por cima do vídeo (`menu-janela.ts`) e suspenso na "Conversa da live".
// Teclado: a grade é uma parada só (setas, Home/End, Enter/Espaço); com busca e abas o Tab passa por elas; Esc e o Tab na ponta fecham. Quem abre decide o que fazer com a escolha.

import "./reacoes-menu.css";
import { com, el } from "../dom";
import { ANDANDO_NO_MENU, buscarNoMenu, catalogo, catalogoDaLive, MENU_COM_BUSCA, proximoNoMenu, secoesDoMenu, type EmoteDaPagina, type SecaoDoMenu } from "./emotes-modelo";
import { animarEmote, imagemDoEmote, pararEmote, ROTULO_DOS_EMOTES } from "./reacoes-emotes";
import { codigoDoEmote } from "./reacoes-modelo";

export interface MenuDeEmotes {
  readonly elemento: HTMLElement;
  focar(): void;
  /** Os que estão à vista se mexem, até 21 (ou param). Parar é obrigatório ao fechar: fora de vista nada pode gastar. */
  animar(ligado: boolean): void;
  /** O catálogo mudou ou uma imagem chegou: redesenha sem perder o foco, a busca nem a rolagem. */
  atualizar(): void;
}

interface Item { readonly botao: HTMLButtonElement; chave: string }

export function criarMenuDeEmotes(acoes: { aoEscolher(nome: string): void; aoFechar(): void; grupos?: readonly string[] }): MenuDeEmotes {
  const itens = new Map<string, Item>();
  const busca = com(el("input", "campo emt-busca"), { type: "text", placeholder: "Buscar", "aria-label": "Buscar emote", autocomplete: "off", spellcheck: "false" }) as HTMLInputElement;
  const abas = com(el("div", "emt-abas"), { role: "group", "aria-label": "Seções dos emotes" });
  const rolagem = el("div", "emt-rolagem");
  const nada = com(el("p", "emt-nada", "Nenhum emote com esse nome."), { role: "status" });
  const pe = com(el("div", "emt-pe", ROTULO_DOS_EMOTES), { "aria-hidden": "true" });
  const elemento = com(el("div", "emt"), { role: "dialog", "aria-label": ROTULO_DOS_EMOTES, tabindex: "-1" });
  let secoes: SecaoDoMenu[] = [];
  let montado = "";
  let ligado = false;
  let andando = new Set<HTMLImageElement>();
  let quadro = 0;
  let rotulo = ROTULO_DOS_EMOTES; // com emote de grupo o menu não é só da Mumu

  const imagemDe = (b: Element): HTMLImageElement | null => b.querySelector<HTMLImageElement>("img.emote");
  const visiveis = (): HTMLButtonElement[] => [...elemento.querySelectorAll<HTMLButtonElement>(".emt-item")].filter((b) => !b.closest("[hidden]"));

  // --------------------------------------------------------------- quem se mexe

  /** À vista na rolagem; sem rolagem (ou ainda fora da tela), todos. */
  const aVista = (b: HTMLElement): boolean =>
    !rolagem.isConnected || rolagem.clientHeight === 0 || (b.offsetTop + b.offsetHeight > rolagem.scrollTop && b.offsetTop < rolagem.scrollTop + rolagem.clientHeight);

  function repor(): void {
    const agora = new Set(ligado ? visiveis().filter(aVista).map(imagemDe).filter((i): i is HTMLImageElement => i !== null && i.dataset["anim"] !== undefined).slice(0, ANDANDO_NO_MENU) : []);
    for (const i of andando) if (!agora.has(i)) pararEmote(i);
    andando = agora;
    for (const i of agora) animarEmote(i);
  }

  function criarItem(nome: string): Item {
    const botao = com(el("button", "emt-item"), { type: "button", tabindex: "-1", "aria-label": codigoDoEmote(nome), "data-emote": nome });
    botao.addEventListener("click", () => acoes.aoEscolher(nome));
    // o que passou dos 21 (ou está fora da conta) se mexe sob o mouse ou o foco
    const comecar = (): void => { const i = imagemDe(botao); if (ligado && i !== null) animarEmote(i); };
    const parar = (): void => { const i = imagemDe(botao); if (i !== null && !andando.has(i)) pararEmote(i); };
    botao.addEventListener("pointerenter", comecar);
    botao.addEventListener("pointerleave", parar);
    botao.addEventListener("focus", comecar);
    botao.addEventListener("blur", parar);
    return { botao, chave: "" };
  }

  function itemDe(e: EmoteDaPagina): HTMLButtonElement {
    let item = itens.get(e.nome);
    if (item === undefined) itens.set(e.nome, (item = criarItem(e.nome)));
    const chave = `${e.id}:${e.pronto}:${e.animado}`;
    if (item.chave !== chave) {
      item.chave = chave;
      const antes = imagemDe(item.botao);
      if (antes !== null) { pararEmote(antes); andando.delete(antes); }
      item.botao.replaceChildren(e.pronto ? imagemDoEmote(e) : el("span", "emt-vazio")); // o quadrado tem o mesmo lugar: nada pula quando a imagem chega
    }
    return item.botao;
  }

  // --------------------------------------------------------------- desenho

  const irPara = (secao: HTMLElement): void => {
    rolagem.scrollTo({ top: secao.offsetTop, behavior: matchMedia("(prefers-reduced-motion: reduce)").matches ? "auto" : "smooth" });
  };
  const secoesNaTela = (): HTMLElement[] => [...rolagem.querySelectorAll<HTMLElement>(".emt-secao:not([hidden])")];

  function marcarAba(id: string): void {
    for (const b of abas.querySelectorAll<HTMLButtonElement>("button")) {
      const sim = b.dataset["secao"] === id;
      b.setAttribute("tabindex", sim ? "0" : "-1");
      if (sim) b.setAttribute("aria-current", "true");
      else b.removeAttribute("aria-current");
    }
  }

  function filtrar(): void {
    const achadas = buscarNoMenu(secoes, busca.value);
    const nomes = new Set(achadas.flatMap((s) => s.emotes.map((e) => e.nome)));
    for (const [nome, item] of itens) item.botao.hidden = !nomes.has(nome);
    for (const s of rolagem.querySelectorAll<HTMLElement>(".emt-secao")) s.hidden = !achadas.some((a) => a.id === s.dataset["secao"]);
    nada.hidden = achadas.some((s) => s.emotes.length > 0);
    repor();
  }

  function atualizar(): void {
    const novas = secoesDoMenu(catalogoDaLive(catalogo(), acoes.grupos));
    const total = novas.reduce((n, s) => n + s.emotes.length, 0);
    const comBusca = total > MENU_COM_BUSCA, comSecoes = novas.length > 1 || comBusca;
    const forma = JSON.stringify([comBusca, novas.map((s) => [s.id, s.nome, s.emotes.map((e) => e.nome)])]);
    secoes = novas;
    rotulo = novas.length > 1 ? "Emotes" : ROTULO_DOS_EMOTES;
    elemento.setAttribute("aria-label", rotulo);
    if (!elemento.querySelector(".emt-item:hover, .emt-item:focus")) { pe.textContent = rotulo; pe.classList.remove("codigo"); }
    if (forma === montado) { // só chegou imagem: cada botão troca o que tem dentro
      for (const s of novas) for (const e of s.emotes) itemDe(e);
      repor();
      return;
    }
    const focado = document.activeElement instanceof HTMLElement && elemento.contains(document.activeElement) ? document.activeElement : null;
    const rolado = rolagem.scrollTop;
    montado = forma;
    const vivos = new Set(novas.flatMap((s) => s.emotes.map((e) => e.nome)));
    for (const nome of itens.keys()) if (!vivos.has(nome)) itens.delete(nome);

    if (!comSecoes) {
      elemento.replaceChildren(el("div", "emt-grade", undefined, novas[0]!.emotes.map(itemDe)), pe);
    } else {
      rolagem.classList.toggle("fixa", comBusca); // com busca a altura não muda ao filtrar
      rolagem.replaceChildren(...novas.map((s) => com(el("div", "emt-secao", undefined, [
        ...(novas.length > 1 ? [el("h3", "emt-titulo", s.nome)] : []),
        el("div", "emt-grade", undefined, s.emotes.map(itemDe)),
      ]), { role: "group", "aria-label": s.nome, "data-secao": s.id })), nada);
      abas.replaceChildren(...novas.map((s) => {
        const b = com(el("button", "emt-aba", s.nome), { type: "button", tabindex: "-1", title: s.nome, "data-secao": s.id });
        b.addEventListener("click", () => {
          busca.value = "";
          filtrar();
          marcarAba(s.id);
          irPara(rolagem.querySelector<HTMLElement>(`.emt-secao[data-secao="${s.id}"]`)!);
        });
        return b;
      }));
      elemento.replaceChildren(...(comBusca ? [busca] : []), ...(novas.length > 1 ? [abas] : []), rolagem, pe);
      marcarAba(novas[0]!.id);
      nada.hidden = true;
      if (!comBusca) busca.value = "";
      filtrar();
      rolagem.scrollTop = rolado;
    }
    if (focado !== null) (focado.isConnected ? focado : elemento).focus({ preventScroll: true });
    repor();
  }

  // --------------------------------------------------------------- uso

  const dizer = (alvo: EventTarget | null): void => {
    const nome = alvo instanceof Element ? alvo.closest<HTMLElement>(".emt-item")?.dataset["emote"] : undefined;
    pe.textContent = nome === undefined ? rotulo : codigoDoEmote(nome);
    pe.classList.toggle("codigo", nome !== undefined);
  };
  elemento.addEventListener("pointerover", (e) => dizer(e.target));
  elemento.addEventListener("pointerleave", () => dizer(document.activeElement));
  elemento.addEventListener("focusin", (e) => dizer(e.target));
  elemento.addEventListener("mousedown", (e) => { if (e.target !== busca) e.preventDefault(); }); // o clique não tira o cursor do campo de quem abriu
  rolagem.addEventListener("scroll", () => {
    if (quadro !== 0) return;
    quadro = requestAnimationFrame(() => {
      quadro = 0;
      const todas = secoesNaTela();
      // no fim da rolagem a última pode não chegar ao alto: a aba clicada continua marcada
      if (rolagem.scrollTop + rolagem.clientHeight < rolagem.scrollHeight - 1) {
        const atual = [...todas].reverse().find((s) => s.offsetTop <= rolagem.scrollTop + 8) ?? todas[0];
        if (atual !== undefined) marcarAba(atual.dataset["secao"] ?? "");
      }
      repor();
    });
  });
  busca.addEventListener("input", () => { rolagem.scrollTop = 0; filtrar(); });

  const focarGrade = (): void => {
    const todos = visiveis();
    (todos.find(aVista) ?? todos[0])?.focus();
  };

  elemento.addEventListener("keydown", (e) => {
    const parar = (): void => { e.preventDefault(); e.stopPropagation(); };
    const naBusca = e.target === busca, naAba = e.target instanceof Element && e.target.classList.contains("emt-aba");
    if (e.key === "Escape") {
      parar();
      if (busca.value !== "") { busca.value = ""; filtrar(); busca.focus(); } else acoes.aoFechar();
      return;
    }
    if (e.key === "Tab") {
      parar();
      const paradas: { dentro: boolean; focar(): void }[] = [];
      if (busca.isConnected) paradas.push({ dentro: naBusca, focar: () => busca.focus() });
      if (abas.isConnected) paradas.push({ dentro: naAba, focar: () => abas.querySelector<HTMLElement>('[tabindex="0"]')?.focus() });
      paradas.push({ dentro: !naBusca && !naAba, focar: focarGrade });
      const onde = e.target === elemento ? -1 : paradas.findIndex((p) => p.dentro);
      const vai = paradas.length === 1 ? undefined : paradas[onde + (e.shiftKey ? -1 : 1)];
      if (vai === undefined) acoes.aoFechar();
      else vai.focar();
      return;
    }
    if (naBusca) {
      if (e.key === "ArrowDown") { parar(); visiveis()[0]?.focus(); }
      else if (e.key === "Enter" && !e.isComposing) { parar(); const primeiro = busca.value.trim() === "" ? undefined : visiveis()[0]; primeiro?.click(); }
      return;
    }
    // digitar com o menu aberto já busca, da grade ou de uma aba: o foco vai para o campo antes de a letra entrar
    if (!naBusca && busca.isConnected && !e.ctrlKey && !e.metaKey && !e.altKey && (e.key === "Backspace" || (e.key.length === 1 && e.key !== " "))) { e.stopPropagation(); busca.focus(); return; }
    if (naAba) {
      const lista = [...abas.querySelectorAll<HTMLButtonElement>("button")];
      const atual = lista.indexOf(e.target as HTMLButtonElement);
      if (e.key === "ArrowDown") { parar(); secoesNaTela()[atual]?.querySelector<HTMLElement>(".emt-item:not([hidden])")?.focus(); return; }
      const vai = e.key === "ArrowRight" ? (atual + 1) % lista.length : e.key === "ArrowLeft" ? (atual - 1 + lista.length) % lista.length : e.key === "Home" ? 0 : e.key === "End" ? lista.length - 1 : null;
      if (vai !== null) { parar(); lista[vai]!.focus(); lista[vai]!.click(); }
      return;
    }
    const todos = visiveis();
    const atual = todos.indexOf(document.activeElement as HTMLButtonElement);
    const grades = [...elemento.querySelectorAll<HTMLElement>(".emt-grade")].map((g) => g.querySelectorAll(".emt-item:not([hidden])").length).filter((n) => n > 0);
    const grade = todos[0]?.parentElement;
    const colunas = grade === undefined || grade === null ? 1 : getComputedStyle(grade).gridTemplateColumns.split(" ").length;
    const vai = proximoNoMenu(grades, colunas, Math.max(0, atual), e.key);
    if (vai === null) return;
    parar();
    todos[atual < 0 && e.key !== "End" ? 0 : vai]!.focus(); // sem nenhum escolhido, a seta entra no primeiro
  });

  atualizar();

  return {
    elemento,
    focar: () => {
      elemento.focus({ preventScroll: true });
      requestAnimationFrame(() => elemento.classList.add("emt-visto")); // a chegada é uma vez: redesenhar não faz tudo pular de novo
    },
    animar: (sim) => {
      ligado = sim;
      if (!sim) {
        for (const i of elemento.querySelectorAll<HTMLImageElement>("img.emote")) pararEmote(i);
        andando = new Set();
      } else repor();
    },
    atualizar,
  };
}

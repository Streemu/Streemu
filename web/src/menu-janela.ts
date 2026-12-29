// A janela de página do app (a segunda janelinha, `Ui/Web/JanelaDePagina.cs`): o app diz o que desenhar pelo módulo `menu` (menu, menu de emotes, caixa de denúncia, ou "uma pergunta vem aí", que
// chega pelos diálogos de sempre), a página desenha, diz o tamanho e devolve a escolha. Nada é guardado aqui.

import "./menu.css";
import type { Motor } from "./contrato";
import { com, el } from "./dom";
import { desenharMenu, type ItemDoMenu } from "./menu";
import { relatar } from "./erros";
import { aoMudarCatalogo } from "./telas/emotes-modelo";
import { criarMenuDeEmotes, type MenuDeEmotes } from "./telas/reacoes-menu";

export interface CategoriaDaDenuncia {
  readonly codigo: string;
  readonly rotulo: string;
  /** A categoria aceita anexar a imagem da tela. */
  readonly imagem: boolean;
}

export type EstadoDaJanela =
  | { readonly seq: number; readonly tipo: "nada" | "dialogo" }
  | { readonly seq: number; readonly tipo: "menu"; readonly titulo?: string | null; readonly itens: readonly ItemDoMenu[] }
  | { readonly seq: number; readonly tipo: "emotes"; readonly animar: boolean; readonly grupos?: readonly string[] | null }
  | {
    readonly seq: number; readonly tipo: "denuncia"; readonly titulo: string; readonly texto: string; readonly podeCapturar: boolean; readonly textoMax: number;
    readonly categorias: readonly CategoriaDaDenuncia[];
  };

/** O que a caixa mostra e permite com a categoria escolhida: a imagem some onde não pode ser anexada (e nunca é pedida ali). */
export function regraDaDenuncia(categorias: readonly CategoriaDaDenuncia[], escolhida: string | null, podeCapturar: boolean): { podeEnviar: boolean; mostraImagem: boolean } {
  const categoria = categorias.find((c) => c.codigo === escolhida);
  return { podeEnviar: categoria !== undefined, mostraImagem: podeCapturar && (categoria?.imagem ?? true) };
}

type Enviar = (acao: "escolher" | "fechar" | "enviar" | "medido" | "pronta", dados: object) => void;

function desenharDenuncia(estado: Extract<EstadoDaJanela, { tipo: "denuncia" }>, enviar: Enviar): { elemento: HTMLElement; focar(): void } {
  const { seq } = estado;
  let escolhida: string | null = null;
  const titulo = com(el("h2", "denuncia-titulo", estado.titulo), { id: `denuncia-${seq}` });
  const radios = estado.categorias.map((c) => com(el("input", ""), { type: "radio", name: `categoria-${seq}`, value: c.codigo }));
  const opcoes = com(el("fieldset", "", undefined, radios.map((r, i) => el("label", "denuncia-opcao", undefined, [r, el("span", "", estado.categorias[i]!.rotulo)]))), { "aria-label": estado.texto });
  const texto = com(el("textarea", ""), { maxlength: String(estado.textoMax), "aria-label": "Conte mais (opcional)" });
  const contador = el("span", "denuncia-contador", `0/${estado.textoMax}`);
  const imagem = com(el("input", ""), { type: "checkbox" });
  imagem.checked = true;
  const linhaDaImagem = el("label", "denuncia-opcao", undefined, [imagem, el("span", "", "Anexar imagem da tela")]);
  const cancelar = com(el("button", "botao grande", "Cancelar"), { type: "button" });
  const mandar = com(el("button", "botao grande primario", "Enviar"), { type: "button" });
  const aplicar = (): void => {
    const regra = regraDaDenuncia(estado.categorias, escolhida, estado.podeCapturar);
    mandar.disabled = !regra.podeEnviar;
    linhaDaImagem.hidden = !regra.mostraImagem;
  };
  const confirmar = (): void => {
    const regra = regraDaDenuncia(estado.categorias, escolhida, estado.podeCapturar);
    if (!regra.podeEnviar) return;
    mandar.disabled = true; // um clique só
    enviar("enviar", { seq, categoria: escolhida, texto: texto.value, anexar: regra.mostraImagem && imagem.checked });
  };
  for (const r of radios) r.addEventListener("change", () => { escolhida = r.value; aplicar(); });
  texto.addEventListener("input", () => { contador.textContent = `${texto.value.length}/${estado.textoMax}`; });
  cancelar.addEventListener("click", () => enviar("fechar", { seq }));
  mandar.addEventListener("click", confirmar);
  const caixa = com(el("div", "denuncia", undefined, [
    titulo, el("p", "", estado.texto), opcoes, el("p", "", "Quer contar mais? (opcional)"), texto, contador, linhaDaImagem, el("div", "denuncia-botoes", undefined, [cancelar, mandar]),
  ]), { role: "dialog", "aria-modal": "true", "aria-labelledby": titulo.id });
  caixa.addEventListener("keydown", (e) => {
    if (e.key === "Escape") { e.preventDefault(); enviar("fechar", { seq }); }
    else if (e.key === "Enter" && e.target === texto) { e.preventDefault(); confirmar(); }
  });
  aplicar();
  return { elemento: caixa, focar: () => radios[0]?.focus() };
}

/** Monta a página da janela e avisa o app de que ela está pronta. */
export async function montarJanelaDePagina(raiz: HTMLElement, motor: Motor): Promise<void> {
  const modulo = motor.modulo<EstadoDaJanela>("menu");
  const janela = el("div", "janela");
  raiz.replaceChildren(janela);
  const enviar: Enviar = (acao, dados) => { void modulo.acao(acao, dados).catch((e) => { console.warn("[menu] o app não recebeu", acao, e); relatar(e, "ouvinte"); }); };

  let atual: EstadoDaJanela = { seq: 0, tipo: "nada" };
  let medida = "";
  let emotes: MenuDeEmotes | null = null;
  /** O tamanho do que está na tela (a caixa do diálogo mora fora da `.janela`). Só manda quando muda. */
  const medir = (): void => {
    if (atual.tipo === "nada") return;
    const alvo = atual.tipo === "dialogo" ? document.querySelector<HTMLElement>(".dlg") : janela.firstElementChild as HTMLElement | null;
    if (alvo === null || alvo.offsetWidth === 0) return;
    // scrollHeight não conta a borda: sem somá-la a janela fica 2 px menor que o conteúdo e rola
    const dados = { seq: atual.seq, largura: Math.ceil(alvo.offsetWidth), altura: Math.ceil(Math.max(alvo.offsetHeight, alvo.scrollHeight + alvo.offsetHeight - alvo.clientHeight)) };
    const chave = `${dados.seq}:${dados.largura}x${dados.altura}`;
    if (chave === medida) return;
    medida = chave;
    enviar("medido", dados);
  };

  const desenhar = (estado: EstadoDaJanela): void => {
    if (estado.seq === atual.seq && estado.tipo === atual.tipo) return;
    atual = estado;
    emotes?.animar(false); // escondida, a janela não pode seguir animando
    emotes = null;
    janela.replaceChildren();
    if (estado.tipo === "menu") {
      const menu = desenharMenu({ titulo: estado.titulo ?? null, itens: estado.itens, aoEscolher: (item) => enviar("escolher", { seq: estado.seq, item }), aoFechar: () => enviar("fechar", { seq: estado.seq }) });
      janela.append(menu.elemento);
      menu.focar();
    } else if (estado.tipo === "emotes") {
      emotes = criarMenuDeEmotes({ aoEscolher: (item) => enviar("escolher", { seq: estado.seq, item }), aoFechar: () => enviar("fechar", { seq: estado.seq }), grupos: estado.grupos ?? undefined });
      janela.append(emotes.elemento);
      emotes.focar();
      emotes.animar(estado.animar);
    } else if (estado.tipo === "denuncia") {
      const caixa = desenharDenuncia(estado, enviar);
      janela.append(caixa.elemento);
      caixa.focar();
    }
    medir();
  };
  // o submenu que abre, a caixa da imagem que some e a pergunta que entra mudam o tamanho: a mutação basta (não depende de a janela estar desenhando)
  new MutationObserver(medir).observe(document.body, { subtree: true, childList: true, attributes: true, attributeFilter: ["hidden"] });
  modulo.aoMudar(desenhar);
  aoMudarCatalogo(() => { emotes?.atualizar(); medir(); });
  desenhar(await modulo.obter());
  enviar("pronta", {});
}

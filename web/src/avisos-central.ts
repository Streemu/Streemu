// A central do sino (camada à direita, por cima da tela) e a montagem dos avisos globais da casca: as faixas acima, o corpo das telas abaixo.

import "./avisos.css";
import { criarControleDosAvisos, iconeDaAtividade, type ControleDosAvisos, type EstadoDosAvisos, type VistaDosAvisos } from "./avisos-modelo";
import type { Motor } from "./contrato";
import { avisar } from "./dialogo";
import { com, el } from "./dom";
import { criarFaixas } from "./faixas";
import { icone } from "./icones";
import { ErroDaPonte } from "./ponte";
import { pedirPainelDosEmotes } from "./telas/emotes-grupo-pedido";

export interface Central {
  readonly elemento: HTMLElement;
  atualizar(vista: VistaDosAvisos): void;
}

function botao(texto: string, classe: string, aoClicar: () => void): HTMLButtonElement {
  const no = com(el("button", `botao ${classe}`.trim(), texto), { type: "button" });
  no.addEventListener("click", aoClicar);
  return no;
}

export function criarCentral(controle: Pick<ControleDosAvisos, "agir" | "fechar">): Central {
  const fechar = botao("Fechar", "", () => controle.fechar());
  const titulo = el("h2", "central-titulo", undefined, [icone("sino", 20), el("span", "", "Avisos")]);
  const silencioTexto = el("p", "central-silencio");
  const ligar = botao("Ligar as notificações", "primario", () => controle.agir("ligar"));
  const prazos = com(el("div", "central-prazos"), { role: "group", "aria-label": "Silenciar por" });
  const lista = el("ul", "central-lista");
  const vazio = el("p", "central-vazio");
  const tema = botao("", "suave", () => controle.agir("tema"));
  const painel = com(el("div", "central-painel", undefined, [
    el("header", "central-topo", undefined, [titulo, fechar]),
    el("section", "central-secao", undefined, [el("h3", "t-secao", "Notificações"), silencioTexto, ligar, el("p", "central-rotulo", "Silenciar por"), prazos]),
    el("section", "central-secao central-atividades", undefined, [el("h3", "t-secao", "Atividade recente"), lista, vazio]),
    el("section", "central-secao", undefined, [tema]),
  ]), { role: "dialog", "aria-label": "Avisos" });
  const fundo = com(el("div", "central-fundo"), { "aria-hidden": "true" });
  fundo.addEventListener("click", () => controle.fechar());
  const elemento = el("div", "central", undefined, [fundo, painel]);
  elemento.hidden = true;
  elemento.addEventListener("keydown", (e) => { if (e.key === "Escape") { e.preventDefault(); controle.fechar(); } });

  let prazosFeitos = "", atividadesFeitas = "", antes: HTMLElement | null = null;

  return {
    elemento,
    atualizar({ estado, central }) {
      if (estado !== undefined && central) preencher(estado);
      if (central === !elemento.hidden) return;
      elemento.hidden = !central;
      if (central) {
        antes = document.activeElement instanceof HTMLElement ? document.activeElement : null;
        fechar.focus();
      } else if (antes?.isConnected) antes.focus();
    },
  };

  function preencher(estado: EstadoDosAvisos): void {
    if (silencioTexto.textContent !== estado.silencio.texto) silencioTexto.textContent = estado.silencio.texto;
    ligar.hidden = !estado.silencio.ativo;
    const chave = estado.silencio.prazos.join("|");
    if (chave !== prazosFeitos) {
      prazosFeitos = chave;
      prazos.replaceChildren(...estado.silencio.prazos.map((texto, indice) => botao(texto, "central-prazo", () => controle.agir("silenciar", { prazo: indice }))));
    }
    const linhas = JSON.stringify(estado.atividades);
    if (linhas !== atividadesFeitas) {
      atividadesFeitas = linhas;
      lista.replaceChildren(...estado.atividades.map((a) => {
        const linha = el("li", a.novo ? "central-linha nova" : "central-linha", undefined, [
          icone(iconeDaAtividade(a.tipo), 18),
          el("div", "central-linha-texto", undefined, [
            el("span", "", a.texto),
            el("small", "", [a.novo ? "novo" : "", a.quando, a.grupo ?? ""].filter((s) => s !== "").join(" · ")),
          ]),
        ]);
        const grupo = a.emotesDe;
        if (typeof grupo === "string") {
          const ver = botao("Ver", "central-ver", () => { pedirPainelDosEmotes(grupo); controle.agir("verEmotes"); });
          ver.setAttribute("aria-label", `Ver emotes: ${a.texto}`);
          linha.classList.add("leva");
          linha.addEventListener("click", (e) => { if (e.target !== ver) ver.click(); }); // a linha inteira vale; o teclado usa o botão
          linha.append(ver);
        }
        return linha;
      }));
    }
    lista.hidden = estado.atividades.length === 0;
    vazio.hidden = estado.atividades.length > 0;
    if (vazio.textContent !== estado.vazio) vazio.textContent = estado.vazio;
    const troca = estado.temaClaro ? "Trocar para o tema escuro" : "Trocar para o tema claro";
    if (tema.textContent !== troca) tema.textContent = troca;
  }
}

export interface AvisosGlobais {
  /** Onde as telas entram (embaixo das faixas). */
  readonly corpo: HTMLElement;
  readonly controle: ControleDosAvisos;
}

/** Põe as faixas, o corpo e a central em `raiz`. No site (sem módulos) nada aparece. */
export function montarAvisos(raiz: HTMLElement, motor: Motor): AvisosGlobais {
  const modulo = motor.modulo<EstadoDosAvisos>("avisos");
  let central: Central | null = null;
  const faixas = criarFaixas({ agir: (acao, dados) => controle.agir(acao, dados) });
  const controle: ControleDosAvisos = criarControleDosAvisos(
    modulo,
    (vista) => { faixas.atualizar(vista.estado); central?.atualizar(vista); },
    (erro) => avisar(erro instanceof ErroDaPonte ? erro.frase : "Não deu para fazer isso agora. Tente de novo.", "erro"),
  );
  central = criarCentral(controle);
  const corpo = el("div", "casca-corpo", undefined, [central.elemento]);
  raiz.classList.add("com-faixas");
  raiz.append(faixas.elemento, corpo);
  controle.iniciar();
  return { corpo, controle };
}

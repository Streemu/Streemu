// O painel de UMA insígnia da própria pessoa (spec 048, F7; spec 042, 7.6): usar a insígnia e escolher a moldura que ela mostra. As molduras já alcançadas valem; as que ainda faltam ficam apagadas, para mostrar o
// que vem pela frente; "Sem moldura" e "Acompanhar o nível" vêm antes. Quem manda é o app: o clique só pede (`perfilEscolher`); o painel se refaz com a resposta dele.

import type { EscolhaDoPerfil, InsigniaDoPerfil } from "./contrato";
import { com, el } from "./dom";
import { legendaDasFaixas, nivelPorExtenso, opcaoAtual, opcoesDeMoldura, rotuloDoNivel, vizinhoNoGrupo } from "./perfil-modelo";
import { insigniaComMoldura, type Molduras } from "./perfil-pecas";

const RARIDADE: Readonly<Record<InsigniaDoPerfil["raridade"], string>> = { comum: "Comum", incomum: "Incomum", rara: "Rara", ultrarara: "Ultrarara", unica: "Única" };

export interface AcoesDoDetalhe {
  /** Pede ao app. Devolve verdadeiro se valeu. */
  escolher(escolha: EscolhaDoPerfil): Promise<boolean>;
}

export interface OpcoesDoDetalhe {
  /** As molduras ainda não alcançadas ficam atrás de "Ver as próximas (N)". Sem a opção (o Perfil das Configurações) todas aparecem, como sempre. */
  readonly recolherFuturas?: boolean;
  /** Com `recolherFuturas`: se já estão à mostra (a tela guarda, porque o painel se refaz a cada escolha). */
  readonly futurasAbertas?: boolean;
  readonly aoAlternarFuturas?: (aberto: boolean) => void;
}

/** O painel. `emUso`: esta é a insígnia que a pessoa mostra agora. Cada botão leva `data-foco` para o foco voltar a ele depois de o painel se refazer. */
export function criarDetalheDaInsignia(i: InsigniaDoPerfil, emUso: boolean, molduras: Molduras, acoes: AcoesDoDetalhe, opcoes: OpcoesDoDetalhe = {}): HTMLElement {
  const recolher = opcoes.recolherFuturas === true;
  const idRotulo = `detalhe-${i.id}-moldura`;
  const topo = el("div", "detalhe-topo", undefined, [
    insigniaComMoldura(i, molduras, 64),
    el("div", "detalhe-nome", undefined, [
      el("h4", "detalhe-titulo", i.nome),
      el("span", "t-apoio", `${nivelPorExtenso(i.nivel)} · ${RARIDADE[i.raridade]}`),
    ]),
  ]);

  const usar = com(el("button", "botao", emUso ? "Em uso" : "Usar esta insígnia"), { type: "button", "data-foco": `usar-${i.id}` });
  if (emUso) { usar.disabled = true; usar.setAttribute("aria-pressed", "true"); }
  else usar.addEventListener("click", () => void acoes.escolher({ insignia: i.id }));
  const filhosDeAcoes: Node[] = [usar];
  if (emUso) {
    const tirar = com(el("button", "botao", "Não mostrar insígnia"), { type: "button", "data-foco": "tirar" });
    tirar.addEventListener("click", () => void acoes.escolher({ insignia: null }));
    filhosDeAcoes.push(tirar);
  }

  const atual = opcaoAtual(i);
  const grupo = com(el("div", "moldura-opcoes", undefined, []), { role: "radiogroup", "aria-labelledby": idRotulo });
  const titulo = el("span", "detalhe-legenda", "Moldura que aparece para os amigos");
  titulo.id = idRotulo;

  const fixa = (rotulo: string, valor: number | null, marcada: boolean, foco: string): HTMLButtonElement => {
    const b = com(el("button", "moldura-fixa", rotulo), { type: "button", role: "radio", "aria-checked": String(marcada), "data-foco": foco });
    b.classList.toggle("marcada", marcada);
    b.addEventListener("click", () => { if (!marcada) void acoes.escolher({ molduraDe: i.id, moldura: valor }); });
    return b;
  };
  grupo.append(
    fixa("Acompanhar o nível", null, atual === "acompanha", `mol-acompanha-${i.id}`),
    fixa("Sem moldura", 0, atual === "nenhuma", `mol-0-${i.id}`),
  );
  const miniaturas = el("div", "moldura-miniaturas");
  const futuras = el("div", "moldura-miniaturas moldura-futuras");
  for (const o of opcoesDeMoldura(i)) {
    const alcancada = o.estado !== "futura";
    const marcada = typeof atual === "number" && atual === o.nivel;
    const b = com(el("button", "moldura-opcao"), {
      type: "button", role: "radio", "aria-checked": String(marcada), title: alcancada ? o.rotulo : `${o.rotulo} (ainda não alcançada)`, "aria-label": alcancada ? o.rotulo : `${o.rotulo}, ainda não alcançada`,
      "data-foco": `mol-${o.nivel}-${i.id}`,
    });
    b.classList.toggle("marcada", marcada);
    b.classList.toggle("futura", !alcancada);
    if (!alcancada) b.setAttribute("aria-disabled", "true");
    b.append(insigniaComMoldura(i, molduras, 44, o.nivel), el("span", "moldura-opcao-rotulo", rotuloDoNivel(o.nivel)));
    b.addEventListener("click", () => { if (alcancada && !marcada) void acoes.escolher({ molduraDe: i.id, moldura: o.nivel }); });
    (recolher && !alcancada ? futuras : miniaturas).append(b);
  }
  grupo.append(miniaturas); // as miniaturas são radios do MESMO grupo (leitor de tela: "moldura X de 19")
  const extras: Node[] = [];
  if (recolher && futuras.childElementCount > 0) {
    // As que faltam ficam atrás de um botão (opção do fichário): o painel não vira só uma grade de molduras. O botão fica fora do radiogroup.
    futuras.hidden = !opcoes.futurasAbertas;
    grupo.append(futuras);
    const n = futuras.childElementCount;
    const ver = com(el("button", "moldura-ver-futuras", opcoes.futurasAbertas === true ? "Esconder as próximas" : `Ver as próximas (${n})`), { type: "button", "aria-expanded": String(opcoes.futurasAbertas === true), "data-foco": `futuras-${i.id}` });
    ver.addEventListener("click", () => {
      const abrir = futuras.hidden;
      futuras.hidden = !abrir;
      ver.setAttribute("aria-expanded", String(abrir));
      ver.textContent = abrir ? "Esconder as próximas" : `Ver as próximas (${n})`;
      opcoes.aoAlternarFuturas?.(abrir);
    });
    extras.push(ver);
  }
  ligarSetasDoGrupo(grupo);

  return com(el("section", "detalhe", undefined, [
    topo,
    el("div", "detalhe-acoes", undefined, filhosDeAcoes),
    titulo, grupo, ...extras,
    el("p", "t-apoio detalhe-faixas", legendaDasFaixas()),
  ]), { "aria-label": `Insígnia ${i.nome}` });
}

/**
 * Um radiogroup de verdade, como o do Diagnóstico (F9): só o marcado (ou, sem marcado, o primeiro) entra na ordem do Tab (tabindex móvel); as setas passam ao vizinho e o escolhem, dando a volta nas pontas.
 * As molduras ainda não alcançadas (aria-disabled) ficam de fora da ordem. A tela se redesenha a cada escolha e devolve o foco pelo data-foco, então o foco acompanha a escolha.
 */
export function ligarSetasDoGrupo(grupo: HTMLElement): void {
  const radios = (): HTMLElement[] => [...grupo.querySelectorAll<HTMLElement>('[role="radio"]')].filter((r) => r.getAttribute("aria-disabled") !== "true");
  const todos = radios();
  const marcado = todos.find((r) => r.getAttribute("aria-checked") === "true") ?? todos[0];
  for (const r of grupo.querySelectorAll<HTMLElement>('[role="radio"]')) r.tabIndex = r === marcado ? 0 : -1;
  grupo.addEventListener("keydown", (e) => {
    const passo = e.key === "ArrowRight" || e.key === "ArrowDown" ? 1 : e.key === "ArrowLeft" || e.key === "ArrowUp" ? -1 : 0;
    if (passo === 0) return;
    const lista = radios();
    const de = lista.indexOf(document.activeElement as HTMLElement);
    if (de < 0 || lista.length === 0) return;
    e.preventDefault();
    const alvo = lista[vizinhoNoGrupo(lista.length, de, passo)]!;
    alvo.focus();
    alvo.click();
  });
}

// A tela Grupos (spec 048, fatia D): os grupos da conta em cartões, com as pessoas de cada um. A página só desenha o módulo `grupos` e pede as ações; as regras, os textos e as
// perguntas ("Sair do grupo?") são do app (Ui/Web/GruposDaPonte.cs e MainForm.GruposWeb.cs).

import "../perfil.css";
import "./grupos.css";
import type { TipoDeAviso } from "../contrato";
import { com, el } from "../dom";
import { icone } from "../icones";
import { abrirMenuSuspenso } from "../menu";
import { avatarComMoldura, dataSegura, insigniaComMoldura, type Molduras } from "../perfil-pecas";
import { ErroDaPonte } from "../ponte";
import { cartao, criarPagina, erroComTentar, esqueleto, estadoVazio, grade, rodapeComMumu } from "./base";
import { criarEmotesDoGrupo } from "./emotes-grupo";
import type { TelaWeb } from "./tipos";

export interface PessoaDoGrupo {
  readonly id: string;
  readonly apelido: string;
  readonly real: string | null;
  readonly dono: boolean;
  readonly eu: boolean;
  readonly cor: string | null;
  readonly nivel: number | null;
  readonly nivelConta: number | null;
  readonly insignia: string | null;
  readonly insigniaNome: string | null;
}

export interface Grupo {
  readonly id: string;
  readonly nome: string;
  readonly dono: boolean;
  readonly detalhe: string;
  /** Nulo = os detalhes ainda não chegaram. */
  readonly pessoas: readonly PessoaDoGrupo[] | null;
}

export interface EstadoDosGrupos {
  readonly carregando: boolean;
  readonly ocupado: boolean;
  readonly aviso: { readonly texto: string; readonly erro: boolean; readonly seq: number } | null;
  readonly vazio: string;
  readonly arte?: string | null;
  readonly limiteNome: number;
  readonly limiteConvite: number;
  readonly grupos: readonly Grupo[];
  readonly avatares: Readonly<Record<string, string>>;
  readonly artes: Readonly<Record<string, string>>;
}

export type AcaoDoGrupo = "copiar" | "renomear" | "trocar" | "sair" | "remover";

/** O que o menu "Mais" do cartão oferece (só o dono tem o menu). */
export const MENU_DO_DONO: readonly { readonly id: AcaoDoGrupo; readonly rotulo: string; readonly perigo?: boolean }[] = [
  { id: "renomear", rotulo: "Renomear" },
  { id: "trocar", rotulo: "Trocar o convite" },
  { id: "sair", rotulo: "Sair do grupo", perigo: true },
];

/** A marca de um cartão: se ela não mudou, o cartão fica como está (o foco e a rolagem não se perdem). */
/** O `data:` é grande demais para comparar inteiro (vale o tamanho); o endereço de foto tem sempre o mesmo tamanho, então vale ele. */
const marcaDoAvatar = (a: string | undefined): string | number => (a === undefined ? 0 : a.startsWith("/") ? a : a.length);

export function marcaDoCartao(g: Grupo, e: Pick<EstadoDosGrupos, "avatares" | "artes">, molduras: number): string {
  const imagens = (g.pessoas ?? []).map((p) => `${marcaDoAvatar(e.avatares[p.id])}.${p.insignia === null ? 0 : (e.artes[p.insignia]?.length ?? 0)}`);
  return JSON.stringify([g, imagens, molduras]); // "ocupado" fica fora: refazer o cartão perderia o foco
}

/** Com um ou dois grupos os cartões são largos; com mais, a grade normal (base.css). */
export function classeDaGrade(quantos: number): string {
  return quantos > 2 ? "pg-grade" : `pg-grade grupos-poucos${quantos === 2 ? " grupos-dois" : ""}`;
}

export const telaGrupos: TelaWeb = {
  nome: "grupos",
  politica: "manter",
  criar({ motor }) {
    const pagina = criarPagina({ titulo: "Grupos", icone: "grupos" });
    const modulo = motor.modulo<EstadoDosGrupos>("grupos");
    const emotes = criarEmotesDoGrupo(motor); // a linha no cartão e o painel: módulo próprio (spec 061)
    let molduras: Molduras = {};
    let ligada = false;
    let ultimo: EstadoDosGrupos | undefined;
    let avisoVisto = 0;

    const aviso = com(el("p", "grupos-aviso"), { role: "status" });
    aviso.hidden = true;
    const mostrarAviso = (texto: string, tipo: TipoDeAviso): void => {
      aviso.textContent = texto;
      aviso.classList.toggle("erro", tipo === "erro");
      aviso.hidden = texto === "";
    };
    const falhou = (e: unknown): void => mostrarAviso(e instanceof ErroDaPonte ? e.frase : "Não consegui falar com o app. Tente de novo.", "erro");

    const pedir = async (acao: string, dados: object): Promise<boolean> => {
      try {
        const r = await modulo.acao<{ ok?: boolean }>(acao, dados);
        return r.ok === true;
      } catch (e) {
        falhou(e);
        return false;
      }
    };
    // ocupado: os controles ficam com aria-disabled (e não disabled) para o foco do teclado não sumir; a guarda é aqui
    const ocupado = (): boolean => ultimo?.ocupado === true;
    const doGrupo = (acao: AcaoDoGrupo, grupo: string, extra: object = {}): void => {
      if (!ocupado()) void pedir(acao, { grupo, ...extra });
    };

    const formulario = (titulo: string, rotulo: string, exemplo: string, botaoTexto: string, acao: "criar" | "entrar", campo: "nome" | "convite") => {
      const entrada = com(el("input", "campo"), { type: "text", id: `grupos-${acao}`, "aria-label": rotulo, placeholder: exemplo, autocomplete: "off", spellcheck: "false" });
      const enviar = com(el("button", acao === "criar" ? "botao grande primario" : "botao grande", botaoTexto), { type: "submit" });
      const form = el("form", "grupos-form", undefined, [com(el("label", "rotulo", titulo), { for: entrada.id }), el("div", "grupos-linha", undefined, [entrada, enviar])]);
      form.addEventListener("submit", (ev) => {
        ev.preventDefault();
        if (ocupado()) return;
        void pedir(acao, { [campo]: entrada.value }).then((ok) => { if (ok) entrada.value = ""; });
      });
      return { form, entrada, enviar };
    };
    const criar = formulario("Criar um grupo", "Nome do novo grupo", "Nome do grupo", "Criar", "criar", "nome");
    const entrar = formulario("Entrar com convite", "Código ou link do convite", "Código ou link", "Entrar", "entrar", "convite");
    const formularios = cartao([criar.form, entrar.form], "grupos-forms");
    const lista = el("div", "grupos-lista");
    pagina.corpo.append(aviso, formularios, lista);
    // a Mumu espia do pé quando sobra altura; com a lista vazia ou quebrada ela sai (o vazio tem a arte dele)
    const rodape = rodapeComMumu();
    rodape.hidden = true;
    pagina.area.append(rodape);

    const linhaDaPessoa = (g: Grupo, p: PessoaDoGrupo, e: EstadoDosGrupos): HTMLElement => {
      const nome = com(el("span", "nome", p.apelido), { title: p.apelido });
      if (p.cor !== null) nome.dataset["cor"] = p.cor;
      const papel = [p.real === null ? "" : p.real, p.dono ? "dono" : "", p.eu ? "você" : ""].filter((t) => t !== "").join(" · ");
      const li = el("li", "grupos-pessoa", undefined, [
        avatarComMoldura({ apelido: p.apelido, avatar: e.avatares[p.id] ?? null, nivel: p.nivel }, molduras, 36),
        el("span", "grupos-quem", undefined, [nome]),
        ...(papel === "" ? [] : [com(el("span", "grupos-papel t-apoio", papel), { title: papel })]),
      ]);
      if (p.nivelConta !== null) li.append(el("span", "grupos-nv", `Nv ${p.nivelConta}`));
      if (p.insignia !== null && dataSegura(e.artes[p.insignia]) !== null) {
        li.append(com(el("span", "grupos-insignia", undefined, [insigniaComMoldura({ arte: e.artes[p.insignia]!, nivel: p.nivel ?? 0, moldura: null }, molduras, 32)]), {
          title: p.insigniaNome ?? "", role: "img", "aria-label": `Insígnia ${p.insigniaNome ?? ""}`,
        }));
      }
      if (g.dono && !p.dono && !p.eu) {
        const tirar = com(el("button", "botao grupos-icone", undefined, [icone("falha", 16)]), {
          type: "button", "aria-label": `Remover ${p.apelido} do grupo`, title: "Remover do grupo", "data-foco": `remover:${g.id}:${p.id}`,
        });
        tirar.addEventListener("click", () => doGrupo("remover", g.id, { pessoa: p.id }));
        li.append(tirar);
      }
      return li;
    };

    const cartaoDoGrupo = (g: Grupo, e: EstadoDosGrupos): HTMLElement => {
      const botaoDoCartao = (texto: string, acao: AcaoDoGrupo): HTMLButtonElement => {
        const b = com(el("button", "botao grande", texto), { type: "button", "data-foco": `${acao}:${g.id}` });
        b.addEventListener("click", () => doGrupo(acao, g.id));
        return b;
      };
      const acoes = el("div", "grupos-acoes", undefined, [botaoDoCartao("Copiar convite", "copiar")]);
      if (g.dono) {
        const mais = com(el("button", "botao grupos-icone", undefined, [icone("mais", 18)]), {
          type: "button", "aria-label": `Mais opções de ${g.nome}`, title: "Mais", "aria-haspopup": "menu", "aria-expanded": "false", "data-foco": `mais:${g.id}`,
        });
        let fechar: (() => void) | null = null;
        mais.addEventListener("click", () => {
          if (mais.getAttribute("aria-expanded") === "true") { fechar?.(); fechar = null; return; }
          if (ocupado()) return;
          fechar = abrirMenuSuspenso(mais, { titulo: g.nome, itens: MENU_DO_DONO, aoEscolher: (id) => doGrupo(id as AcaoDoGrupo, g.id) });
        });
        acoes.append(mais);
      } else {
        acoes.append(botaoDoCartao("Sair", "sair"));
      }
      const pessoas = g.pessoas === null
        ? esqueleto(1)
        : el("ul", "grupos-pessoas", undefined, g.pessoas.map((p) => linhaDaPessoa(g, p, e)));
      return com(cartao([
        el("div", "grupos-topo", undefined, [
          el("div", "grupos-titulos", undefined, [el("h2", "t-secao", g.nome), el("span", "t-apoio", g.detalhe)]),
          acoes,
        ]),
        emotes.linha(g.id),
        pessoas,
      ], "grupos-cartao"), { "data-grupo": g.id });
    };

    const feitos = new Map<string, { marca: string; no: HTMLElement }>();
    let malha: HTMLElement | null = null;
    /** A grade saiu da página (vazio ou erro): a próxima leitura a monta de novo. */
    const esquecerGrade = (): void => { feitos.clear(); malha = null; };
    const marcarOcupado = (nos: Iterable<Element>, sim: boolean): void => { for (const no of nos) no.setAttribute("aria-disabled", String(sim)); };
    const desenhar = (e: EstadoDosGrupos): void => {
      ultimo = e;
      if (e.aviso !== null && e.aviso.seq !== avisoVisto) { avisoVisto = e.aviso.seq; mostrarAviso(e.aviso.texto, e.aviso.erro ? "erro" : "info"); }
      for (const f of [criar, entrar]) { f.entrada.readOnly = e.ocupado; marcarOcupado([f.entrada, f.enviar], e.ocupado); }
      criar.entrada.maxLength = e.limiteNome;
      entrar.entrada.maxLength = e.limiteConvite;
      pagina.elemento.setAttribute("aria-busy", String(e.ocupado));
      if (e.grupos.length === 0) {
        esquecerGrade();
        rodape.hidden = true;
        const arte = dataSegura(e.arte);
        const ilustracao = arte === null ? undefined : com(el("img", "grupos-mumu"), { src: arte, alt: "" });
        lista.replaceChildren(estadoVazio(ilustracao === undefined ? { frase: e.vazio } : { frase: e.vazio, ilustracao }));
        return;
      }
      rodape.hidden = false;
      if (malha === null) { malha = grade([], 320); lista.replaceChildren(malha); }
      malha.className = classeDaGrade(e.grupos.length);
      const foco = (document.activeElement as HTMLElement | null)?.dataset?.["foco"];
      const vivos = new Set<string>();
      let anterior: HTMLElement | null = null;
      for (const g of e.grupos) {
        vivos.add(g.id);
        const marca = marcaDoCartao(g, e, Object.keys(molduras).length);
        let feito = feitos.get(g.id);
        if (feito === undefined || feito.marca !== marca) {
          const no = cartaoDoGrupo(g, e);
          feito?.no.replaceWith(no);
          feitos.set(g.id, (feito = { marca, no }));
        }
        const vizinho: ChildNode | null = anterior === null ? malha.firstChild : anterior.nextSibling;
        if (feito.no !== vizinho) malha.insertBefore(feito.no, vizinho);
        anterior = feito.no;
      }
      for (const [id, feito] of feitos) if (!vivos.has(id)) { feito.no.remove(); feitos.delete(id); }
      marcarOcupado(malha.querySelectorAll("button"), e.ocupado);
      if (foco !== undefined && document.activeElement === document.body) pagina.elemento.querySelector<HTMLElement>(`[data-foco="${CSS.escape(foco)}"]`)?.focus();
    };

    const carregar = (): void => {
      const espera = setTimeout(() => { if (ultimo === undefined) lista.replaceChildren(esqueleto()); }, 150);
      void modulo.obter().then(desenhar, (erro) => { esquecerGrade(); rodape.hidden = true; lista.replaceChildren(erroComTentar(erro, carregar, { telaInteira: true })); }).finally(() => clearTimeout(espera));
    };

    return {
      elemento: pagina.elemento,
      abrir() {
        if (!ligada) {
          ligada = true;
          modulo.aoMudar(desenhar);
          void motor.perfil?.perfilMolduras().then((m) => { molduras = m; if (ultimo !== undefined) desenhar(ultimo); }, () => {});
        }
        carregar();
        emotes.mostrar();
      },
      sair: () => emotes.esconder(),
    };
  },
};

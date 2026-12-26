// O módulo `grupos` no navegador. Textos, limites, ordem (dono primeiro, depois o nome), validações e perguntas são os do app (Ui/Web/GruposDaPonte.cs, MainForm.GruposWeb.cs,
// MainForm.Grupos.cs e GruposView). O código de convite só aparece na tela quando a cópia falha, e nunca vai a log.

import type { PedidoDeDialogo, TipoDeAviso } from "../contrato";
import type { RespostaDeDialogo } from "../dialogo";
import { codigoDeConvite } from "../entrada-convite";
import type { GrupoDetalhado, GruposWeb } from "../grupos-web";
import { ErroDaPonte } from "../ponte";
import type { PreferenciasWeb } from "../preferencias-web";
import { ErroDeSessao } from "../sessao-web";
import type { EstadoDosGrupos, Grupo, PessoaDoGrupo } from "../telas/grupos";
import type { CanalWeb, ModuloWeb } from "./canal";
import type { ContaESalas, GrupoDaLista } from "./conta-e-salas";
import { visualSeguro } from "./visual";

export const LIMITE_DO_NOME = 40, LIMITE_DO_CONVITE = 200;
const VALIDADE_DO_DETALHE_MS = 60_000;

export const TEXTOS = {
  vazio: "Um grupo é o seu círculo no Streemu: as pessoas dele veem quando você está online e ao vivo, e você vê as delas. Crie o seu ou entre com o convite de um amigo.",
  confirmaSair: "Você deixa de ver as pessoas deste grupo. Se for o último, o grupo é apagado.",
  confirmaTrocar: "O convite antigo deixa de valer agora. Quem ainda não entrou precisa do novo. Trocar?",
  semNome: "Dê um nome ao grupo (até 40 letras).",
  semConvite: "Cole o código ou o link do convite.",
  conviteErrado: "Esse convite não parece certo. Cole o código (16 letras e números) ou o link inteiro.",
  sumiuGrupo: "Esse grupo mudou. Abra a tela Grupos de novo e tente outra vez.",
  ocupado: "Espere o pedido anterior terminar e tente de novo.",
  naoDeuCerto: "Não deu certo. Tente de novo.",
  semConviteAgora: "Não consegui o convite agora. Tente de novo.",
  linkCopiado: "Link do convite copiado. Quem abrir entra no grupo depois de confirmar.",
  conviteTitulo: "Convite para um grupo",
  conviteTexto: "Você recebeu um convite para entrar num grupo do Streemu.\n\nEntrando, as pessoas do grupo passam a ver quando você está online e ao vivo, e você vê as delas. Só aceite se você conhece quem mandou.\n\nEntrar no grupo?",
  conviteRecusado: "Você não entrou no grupo. O convite continua valendo para quem o recebeu.",
} as const;

export const confirmaRemover = (apelido: string): string => `Remover ${apelido !== "" ? apelido : "esta pessoa"} do grupo? Ela é avisada e só volta com um convite novo.`;

export function detalheDoGrupo(papel: string | undefined, pessoas: number | undefined): string {
  const meu = papel === "dono" ? "você é o dono" : papel === "membro" ? "você é membro" : "carregando...";
  const quantas = pessoas === undefined ? "" : pessoas === 1 ? "1 pessoa · " : `${pessoas} pessoas · `;
  return quantas + meu;
}

export interface DependenciasDosGrupos {
  readonly salas: ContaESalas;
  readonly api: GruposWeb;
  readonly canal: Pick<CanalWeb, "emitir">;
  readonly origem: string;
  readonly copiar: (texto: string) => Promise<void>;
  readonly perguntar: (pedido: PedidoDeDialogo) => Promise<RespostaDeDialogo>;
  readonly avisar: (texto: string, tipo: TipoDeAviso) => void;
  readonly agora: () => number;
  readonly agendar: (acao: () => void, ms: number) => () => void;
  readonly preferencias: (conta: string) => Pick<PreferenciasWeb, "nome">;
}

export interface GruposDoNavegador extends ModuloWeb {
  /** Pergunta se a pessoa quer entrar no grupo do convite do link; devolve se entrou. */
  perguntarConvite(codigo: string): Promise<boolean>;
}

interface Detalhe { readonly info: GrupoDetalhado; readonly em: number }

export function criarGruposDoNavegador(deps: DependenciasDosGrupos): GruposDoNavegador {
  const { salas, api, canal, agora } = deps;
  const detalhes = new Map<string, Detalhe>();
  let aviso: EstadoDosGrupos["aviso"] = null;
  let ocupado = false, emAndamento = false, carregando = false;

  const logada = () => (salas.situacao.tipo === "logada" ? salas.situacao : null);
  const grupoDaConta = (id: string): GrupoDaLista | undefined => logada()?.grupos.find((g) => g.id === id);
  const linkDoConvite = (convite: string): string => `${deps.origem}/g/${convite.replaceAll("-", "").toUpperCase()}`;

  // a sala vale mais que o detalhe guardado: foto trocada ou removida aparece na hora
  const visualDoMembro = (m: GrupoDetalhado["membros"][number]) => visualSeguro((salas.visDe(m.id) ?? m).vis);

  function fotos(): Record<string, string> {
    const saida: Record<string, string> = {};
    for (const g of logada()?.grupos ?? []) {
      for (const m of detalhes.get(g.id)?.info.membros ?? []) {
        const foto = visualDoMembro(m).foto;
        if (foto !== null) saida[m.id] = foto;
      }
    }
    return saida;
  }

  function pessoas(info: GrupoDetalhado): PessoaDoGrupo[] {
    const eu = logada()?.conta ?? "";
    const nomes = deps.preferencias(eu);
    return info.membros.map((m) => {
      const souEu = m.id === eu;
      const nome = souEu ? m.apelido : nomes.nome(m.id, m.apelido);
      const visual = visualDoMembro(m);
      return {
        id: m.id, apelido: nome || "(sem apelido)", real: nome === m.apelido ? null : m.apelido, dono: m.papel === "dono", eu: souEu,
        cor: visual.cor, nivel: null, nivelConta: visual.nivelConta, insignia: null, insigniaNome: null,
      };
    }).sort((a, b) => Number(b.dono) - Number(a.dono) || a.apelido.localeCompare(b.apelido, "pt-BR", { sensitivity: "accent" }));
  }

  function grupo(g: GrupoDaLista): Grupo {
    const info = detalhes.get(g.id)?.info;
    return {
      id: g.id, nome: g.nome || "(sem nome)", dono: info?.papel === "dono",
      detalhe: detalheDoGrupo(info?.papel, info?.membros.length), pessoas: info ? pessoas(info) : null,
    };
  }

  const estado = (): EstadoDosGrupos => ({
    carregando, ocupado, aviso, vazio: TEXTOS.vazio, arte: null, limiteNome: LIMITE_DO_NOME, limiteConvite: LIMITE_DO_CONVITE,
    grupos: (logada()?.grupos ?? []).map(grupo), avatares: fotos(), artes: {},
  });
  const emitir = (): void => canal.emitir("grupos", estado());
  salas.aoMudar(() => { if (logada()) emitir(); });

  function avisar(texto: string, erro = false): void {
    aviso = { texto, erro, seq: (aviso?.seq ?? 0) + 1 };
    emitir();
  }

  async function buscarDetalhe(id: string): Promise<GrupoDetalhado | null> {
    try {
      const info = await api.obter(id);
      detalhes.set(id, { info, em: agora() });
      return info;
    } catch (e) {
      // um grupo que falha não derruba os outros
      if (e instanceof ErroDeSessao && e.status === 401) await salas.conferir();
      return null;
    }
  }

  const velho = (id: string): boolean => agora() - (detalhes.get(id)?.em ?? -Infinity) > VALIDADE_DO_DETALHE_MS;

  async function carregarDetalhes(): Promise<void> {
    if (carregando) return;
    const faltam = (logada()?.grupos ?? []).filter((g) => velho(g.id));
    if (faltam.length === 0) return;
    carregando = true;
    emitir();
    try {
      for (const g of faltam) if (await buscarDetalhe(g.id)) emitir();
    } finally {
      carregando = false;
      emitir();
    }
  }

  // num passo à parte: o estado que o `obter` devolve não pode chegar depois do `mudou` com os detalhes
  const pedirDetalhes = (): void => { deps.agendar(() => void carregarDetalhes(), 0); };

  async function atualizarLista(): Promise<void> {
    await salas.recarregar().catch(() => {}); // a ação já valeu; sem rede a lista se acerta na próxima leitura
    pedirDetalhes();
    emitir();
  }

  async function copiarLink(convite: string): Promise<boolean> {
    try { await deps.copiar(linkDoConvite(convite)); return true; }
    catch { return false; }
  }

  async function executar(fazer: () => Promise<void>): Promise<void> {
    ocupado = true;
    emitir(); // a ação começa sem `await`: a cópia acontece ainda dentro do clique
    try { await fazer(); }
    catch (e) {
      avisar(e instanceof ErroDeSessao ? e.frase : TEXTOS.naoDeuCerto, true);
      if (e instanceof ErroDeSessao && e.status === 401) await salas.conferir();
    } finally {
      ocupado = false;
      emitir();
    }
  }

  /** Um pedido por vez; `ok` é falso quando a ação deixou um aviso de erro. */
  async function rodar(fazer: () => Promise<void>): Promise<{ ok: boolean }> {
    if (emAndamento) throw new ErroDaPonte("ocupado", TEXTOS.ocupado);
    emAndamento = true;
    const antes = aviso?.seq ?? 0;
    try { await fazer(); }
    finally { emAndamento = false; }
    return { ok: !(aviso?.erro && aviso.seq !== antes) };
  }

  const texto = (v: unknown, maximo: number): string => (typeof v === "string" ? v.slice(0, maximo).trim() : "");

  function doPedido(dados: Readonly<Record<string, unknown>>, soDono: boolean): GrupoDaLista {
    const g = grupoDaConta(String(dados["grupo"] ?? ""));
    if (!g || (soDono && detalhes.get(g.id)?.info.papel !== "dono")) throw new ErroDaPonte("valor_invalido", TEXTOS.sumiuGrupo);
    return g;
  }

  /** Depois da pergunta: o grupo ainda é meu? A resposta pode ter demorado. */
  function aindaNoGrupo(id: string): boolean {
    if (grupoDaConta(id)) return true;
    avisar(TEXTOS.sumiuGrupo, true);
    return false;
  }

  /** Para o que é só do dono: pergunta ao servidor de novo se ainda sou. Nulo = não dá para seguir (o aviso já saiu). */
  async function aindaSouDono(id: string): Promise<GrupoDetalhado | null> {
    if (!aindaNoGrupo(id)) return null;
    const info = await buscarDetalhe(id);
    if (info?.papel === "dono") return info;
    avisar(info ? TEXTOS.sumiuGrupo : TEXTOS.naoDeuCerto, true);
    return null;
  }

  async function confirmar(titulo: string, pergunta: string, acao: string, tipo: "primario" | "perigo"): Promise<boolean> {
    const r = await deps.perguntar({ titulo, texto: pergunta, botoes: [{ id: "cancelar", rotulo: "Cancelar" }, { id: "sim", rotulo: acao, tipo }] });
    return r.botao === "sim";
  }

  const apelidoDeQuemEntra = (): string => logada()?.nome || "amigo"; // o mesmo "amigo" do app sem nome

  async function entrarNoGrupo(convite: string): Promise<{ ok: boolean; frase: string }> {
    const codigo = codigoDeConvite(convite);
    if (!codigo) return { ok: false, frase: TEXTOS.conviteErrado };
    try {
      const r = await api.entrar(codigo, apelidoDeQuemEntra());
      salas.entrouNoGrupo(r.id);
      detalhes.delete(r.id);
      await atualizarLista();
      return { ok: true, frase: `Você entrou no grupo "${r.nome}".` };
    } catch (e) {
      return { ok: false, frase: e instanceof ErroDeSessao ? e.frase : TEXTOS.naoDeuCerto };
    }
  }

  async function criar(nome: string): Promise<void> {
    const r = await api.criar(nome, apelidoDeQuemEntra());
    salas.entrouNoGrupo(r.id);
    detalhes.delete(r.id);
    await atualizarLista();
    const copiado = await copiarLink(r.convite);
    avisar(`Grupo "${r.nome}" criado. ` + (copiado ? "O link do convite foi copiado: mande a quem você quer no grupo." : "Use Copiar convite e mande o link a quem você quer no grupo."));
  }

  async function copiar(id: string): Promise<void> {
    // com o convite já carregado não há rede no meio: o navegador só copia logo depois do clique
    const convite = detalhes.get(id)?.info.convite ?? (await buscarDetalhe(id))?.convite;
    if (!convite) return avisar(TEXTOS.semConviteAgora, true);
    if (await copiarLink(convite)) avisar(TEXTOS.linkCopiado);
    else avisar(`O navegador não deixou copiar. Copie este link: ${linkDoConvite(convite)}`, true);
  }

  async function renomear(g: GrupoDaLista): Promise<void> {
    const r = await deps.perguntar({
      titulo: "Renomear o grupo", texto: "Novo nome do grupo (até 40 letras):",
      botoes: [{ id: "salvar", rotulo: "Salvar", tipo: "primario" }, { id: "cancelar", rotulo: "Cancelar" }],
      campo: { maximo: LIMITE_DO_NOME, valor: g.nome },
    });
    if (r.botao !== "salvar") return;
    const novo = texto(r.texto, LIMITE_DO_NOME);
    if (!novo) return avisar(TEXTOS.semNome, true);
    if (!(await aindaSouDono(g.id))) return;
    await executar(async () => {
      const feito = await api.renomear(g.id, novo);
      detalhes.delete(g.id);
      await atualizarLista();
      avisar(`Grupo renomeado para "${feito.nome}".`);
    });
  }

  async function trocar(g: GrupoDaLista): Promise<void> {
    if (!(await confirmar("Trocar o convite", TEXTOS.confirmaTrocar, "Trocar", "primario"))) return;
    if (!(await aindaSouDono(g.id))) return;
    await executar(async () => {
      const { convite } = await api.novoConvite(g.id);
      const info = detalhes.get(g.id)?.info;
      if (info) detalhes.set(g.id, { info: { ...info, convite }, em: agora() }); // o Copiar seguinte já leva o novo
      avisar((await copiarLink(convite)) ? "Convite novo gerado e copiado. O antigo não vale mais." : "Convite novo gerado; o antigo não vale mais. Toque em Copiar convite para pegar o link.");
    });
  }

  async function sair(g: GrupoDaLista): Promise<void> {
    if (!(await confirmar("Sair do grupo", TEXTOS.confirmaSair, "Sair", "perigo"))) return;
    if (!aindaNoGrupo(g.id)) return;
    await executar(async () => {
      const r = await api.sair(g.id);
      detalhes.delete(g.id);
      await atualizarLista();
      avisar(`Você saiu do grupo "${g.nome}".` + (r.acabou ? " Era a última pessoa: o grupo foi apagado." : ""));
    });
  }

  async function remover(g: GrupoDaLista, pessoa: PessoaDoGrupo): Promise<void> {
    if (!(await confirmar("Remover do grupo", confirmaRemover(pessoa.apelido), "Remover", "perigo"))) return;
    const info = await aindaSouDono(g.id);
    if (!info) return;
    if (!info.membros.some((m) => m.id === pessoa.id)) return avisar(TEXTOS.sumiuGrupo, true);
    await executar(async () => {
      await api.remover(g.id, pessoa.id);
      detalhes.delete(g.id);
      await atualizarLista();
      avisar("Pessoa removida do grupo.");
    });
  }

  function comTexto(valor: string, frase: string, fazer: () => Promise<void>): Promise<{ ok: boolean }> | { ok: boolean } {
    if (valor) return rodar(() => executar(fazer));
    avisar(frase, true);
    return { ok: false };
  }

  return {
    async obter() {
      await salas.carregar();
      pedirDetalhes();
      return estado();
    },
    acoes: {
      criar: (d) => { const nome = texto(d["nome"], LIMITE_DO_NOME); return comTexto(nome, TEXTOS.semNome, () => criar(nome)); },
      entrar: (d) => {
        const convite = texto(d["convite"], LIMITE_DO_CONVITE);
        return comTexto(convite, TEXTOS.semConvite, async () => {
          const r = await entrarNoGrupo(convite);
          avisar(r.frase, !r.ok);
        });
      },
      copiar: (d) => { const g = doPedido(d, false); return rodar(() => executar(() => copiar(g.id))); },
      renomear: (d) => { const g = doPedido(d, true); return rodar(() => renomear(g)); },
      trocar: (d) => { const g = doPedido(d, true); return rodar(() => trocar(g)); },
      sair: (d) => { const g = doPedido(d, false); return rodar(() => sair(g)); },
      remover: (d) => {
        const g = doPedido(d, true);
        const alvo = grupo(g).pessoas?.find((p) => p.id === d["pessoa"]);
        if (!alvo || alvo.dono || alvo.eu) throw new ErroDaPonte("valor_invalido", TEXTOS.sumiuGrupo);
        return rodar(() => remover(g, alvo));
      },
    },
    async perguntarConvite(codigo) {
      const r = await deps.perguntar({
        titulo: TEXTOS.conviteTitulo, texto: TEXTOS.conviteTexto, focoNoSeguro: true,
        botoes: [{ id: "nao", rotulo: "Agora não" }, { id: "entrar", rotulo: "Entrar no grupo", tipo: "primario" }],
      });
      if (r.botao !== "entrar") { deps.avisar(TEXTOS.conviteRecusado, "info"); return false; }
      let entrou = false;
      await rodar(() => executar(async () => {
        const feito = await entrarNoGrupo(codigo);
        entrou = feito.ok;
        deps.avisar(feito.frase, feito.ok ? "sucesso" : "erro");
        avisar(feito.frase, !feito.ok);
      }));
      return entrou;
    },
  };
}

// A conexão que as telas do navegador dividem: a conta (`/web/estado`) e UMA sala por grupo dela, como o app faz com a SalaUnida (Net/SalaUnida.cs). Sem tela.
// O relay tem uma Sala por grupo e só troca a conexão do MESMO dispositivo na mesma sala (fecho 4000): várias salas ao mesmo tempo, e o app do PC junto, não se derrubam.
// A página nunca registra convite, e nada aqui vai a log.

import type { MensagemDeUso } from "../pulso-de-uso";
import { criarSalaWeb, urlDaSala, type AnuncioDeLive, type EstadoDaSala, type MembroDaSala, type RetratoDaSala, type SalaWeb, type SocketDaSala } from "../sala-web";
import type { SessaoWeb } from "../sessao-web";

export interface GrupoDaLista { readonly id: string; readonly nome: string }

export type Situacao =
  | { readonly tipo: "carregando" }
  | { readonly tipo: "deslogada" }
  | { readonly tipo: "logada"; readonly conta: string; readonly nome: string; readonly grupos: readonly GrupoDaLista[] };

export interface SituacaoDaSala {
  readonly situacao: "ligada" | "fora" | "semGrupo";
  readonly frase: string;
  /** Falso esconde o "Se demorar, confira a sua internet": o motivo não é a rede. */
  readonly apoio?: boolean;
}

export const FRASE_SEM_GRUPO = "Você ainda não está em nenhum grupo. Crie um ou entre com o convite de um amigo.";
export const FRASE_ENTRANDO = "Entrando na sala do grupo...";
export const FRASE_RECONECTANDO = "Reconectando à sala do grupo...";
export const FRASE_OUTRA_ABA = "O Streemu está aberto em outra aba. Feche a outra para ver as lives aqui.";

export interface DependenciasDaConta {
  readonly sessao: Pick<SessaoWeb, "estado" | "sair">;
  /** A origem da página (`location.origin`). */
  readonly origem: string;
  readonly abrirSocket: (url: string) => SocketDaSala;
  readonly agendar: (acao: () => void, ms: number) => () => void;
}

/** O que chega das salas e interessa a quem está assistindo (assistir-grade.ts) ou transmitindo (transmitir-web.ts). */
export interface SinalDaSala {
  /** `sala` é a sala por onde a mensagem chegou: quem transmite responde por ela. */
  receberDe(de: string, msg: Record<string, unknown>, cx: string, sala: SalaWeb): void;
  naoEntregue(para: string, cx?: string): void;
  liveEncerrada(conta: string): void;
  membros(retrato: RetratoDaSala): void;
  /** Contas que estavam num grupo meu e não estão mais em nenhum. */
  perdeuOGrupo(contas: ReadonlySet<string>): void;
  /** A moderação mandou parar a minha live. */
  encerrarMinhaLive?(): void;
}

export interface ContaESalas {
  aoSinal(ouvinte: SinalDaSala): () => void;
  /** A sala do grupo em que essa pessoa está ao vivo; sem live, uma em que ela está; nulo se nenhuma sala ligada a tem. */
  salaDe(conta: string): SalaWeb | null;
  /** O id da live pública dessa pessoa agora; `null` se ela está numa sala sem live; `undefined` se nenhuma sala ligada a vê. */
  liveDe(conta: string): string | null | undefined;
  /** Alguma sala tem retrato agora. */
  temSalaLigada(): boolean;
  /** A live dessa pessoa é de um navegador: o membro ao vivo diz a versão `web`. */
  peloNavegador(conta: string): boolean;
  /** Põe, atualiza ou tira (`null`) a minha live em TODAS as salas, inclusive as de grupos em que eu entrar depois. */
  anunciar(anuncio: AnuncioDeLive | null): void;
  /** O uso é da conta, não do grupo: sai por UMA sala conectada (o servidor junta os minutos), como no app. `false` sem nenhuma. */
  enviarUso(mensagem: MensagemDeUso): boolean;
  /** O `vis` dessa pessoa agora, esteja ela ligada ou não; `undefined` se nenhum retrato a tem. Quem está numa sala vale mais que a lista de ausentes de outra. */
  visDe(conta: string): { readonly vis: unknown } | undefined;
  readonly situacao: Situacao;
  /** A conta: pedidos ao mesmo tempo dividem a resposta; a falha de rede não fica guardada. */
  carregar(): Promise<Situacao>;
  /** Lê `/web/estado` de novo (depois de criar, entrar, sair ou renomear) e acerta as salas. */
  recarregar(): Promise<void>;
  /** A conexão que nem abre, ou um 401, não diz o motivo: pode ser a sessão vencida. */
  conferir(): Promise<void>;
  sessaoAcabou(): void;
  /** Esta aba tem a vez: as salas podem abrir. */
  ativar(): void;
  /** Fecha as salas (a página saiu). */
  encerrar(): void;
  sair(): Promise<void>;
  /** Entrou (ou voltou) num grupo: vale conectar de novo, mesmo que a sala tenha fechado antes. */
  entrouNoGrupo(id: string): void;
  /** Uma linha por pessoa das salas conectadas; entre os grupos vale a que está ao vivo. */
  membros(): readonly MembroDaSala[];
  situacaoDaSala(): SituacaoDaSala;
  /** O que a pessoa precisa saber sobre os grupos (removido), ou nulo. */
  aviso(): string | null;
  aoMudar(ouvinte: () => void): () => void;
}

interface Ligada {
  sala: SalaWeb | null;
  estado: "entrando" | "ligada" | "reconectando" | "outra_aba";
  retrato: RetratoDaSala | null;
  /** Quem é do grupo pelo último retrato (ligados e ausentes); fica durante a reconexão. */
  gente: ReadonlySet<string>;
}

function gruposDe(lista: readonly Record<string, unknown>[] | undefined): GrupoDaLista[] {
  return (lista ?? []).flatMap((g) => (typeof g["id"] === "string" ? [{ id: g["id"], nome: typeof g["nome"] === "string" ? g["nome"] : "" }] : []));
}

export function criarContaESalas({ sessao, origem, abrirSocket, agendar }: DependenciasDaConta): ContaESalas {
  let situacao: Situacao = { tipo: "carregando" };
  let carga: Promise<Situacao> | null = null;
  let conferindo: Promise<void> | null = null;
  let ativa = false;
  let aviso: string | null = null;
  const salas = new Map<string, Ligada>();
  let anuncio: AnuncioDeLive | null = null;
  // grupos de que a sala me tirou: o índice do servidor pode demorar a saber, e reabrir entraria em laço
  const fora = new Set<string>();
  const ouvintes = new Set<() => void>();
  const sinais = new Set<SinalDaSala>();
  const cadaSinal = (fazer: (s: SinalDaSala) => void): void => {
    for (const sinal of [...sinais]) {
      try { fazer(sinal); } catch (e) { console.warn("[salas] quem assiste falhou", e); }
    }
  };

  const avisarTodos = (): void => {
    for (const ouvinte of [...ouvintes]) {
      try { ouvinte(); } catch (e) { console.warn("[salas] um ouvinte falhou", e); }
    }
  };

  function fechar(id: string): void {
    const ligada = salas.get(id);
    if (!ligada) return;
    salas.delete(id); // antes do parar: o aviso "parada" da sala não mexe mais em nada
    ligada.sala?.parar();
  }
  const fecharTodas = (): void => { for (const id of [...salas.keys()]) fechar(id); };

  /** Entre os candidatos, quem não está em mais nenhum grupo (fora o que está saindo). */
  function conferirQuemSumiu(candidatos: ReadonlySet<string>, saindo?: string): void {
    const perdidos = new Set([...candidatos].filter((conta) => ![...salas].some(([id, l]) => id !== saindo && l.gente.has(conta))));
    if (perdidos.size) cadaSinal((s) => s.perdeuOGrupo(perdidos));
  }

  function mudouASala(id: string, ligada: Ligada, estado: EstadoDaSala): void {
    if (salas.get(id) !== ligada || estado.tipo === "parada") return;
    if (estado.tipo === "sessao") return sessaoAcabou();
    if (estado.tipo === "removido" || estado.tipo === "saiu") return saiuDoGrupo(id, estado.tipo);
    if (estado.tipo === "conectada") ligada.estado = "ligada";
    else {
      ligada.estado = estado.tipo;
      ligada.retrato = null; // o retrato velho mostraria uma live que já acabou
      if (estado.tipo === "reconectando" && !estado.abriu) void conferir();
    }
    avisarTodos();
  }

  function saiuDoGrupo(id: string, motivo: "removido" | "saiu"): void {
    fora.add(id);
    const ligada = salas.get(id);
    if (ligada) conferirQuemSumiu(ligada.gente, id); // antes de fechar: o `web_parar` ainda sai pela sala
    fechar(id);
    if (situacao.tipo === "logada") {
      if (motivo === "removido") aviso = `Você foi removido do grupo ${situacao.grupos.find((g) => g.id === id)?.nome ?? ""}.`;
      situacao = { ...situacao, grupos: situacao.grupos.filter((g) => g.id !== id) };
    }
    avisarTodos();
    void recarregar().catch(() => {}); // sem rede fica a lista sem o grupo; a próxima leitura acerta
  }

  function abrir(id: string, apelido: string): void {
    const ligada: Ligada = { sala: null, estado: "entrando", retrato: null, gente: new Set() };
    salas.set(id, ligada);
    ligada.sala = criarSalaWeb({
      apelido,
      abrirSocket: () => abrirSocket(urlDaSala(origem, id)),
      agendar,
      ouvintes: {
        aoMudarEstado: (e) => mudouASala(id, ligada, e),
        aoReceberMembros: (r) => {
          if (salas.get(id) !== ligada) return;
          const antes = ligada.gente;
          ligada.gente = new Set([...r.membros, ...(r.ausentes ?? [])].map((m) => m.id));
          ligada.retrato = r;
          conferirQuemSumiu(new Set([...antes].filter((conta) => !ligada.gente.has(conta))));
          cadaSinal((s) => s.membros(r));
          avisarTodos();
        },
        aoReceberDe: (de, _apelido, msg, cx) => { const sala = ligada.sala; if (salas.get(id) === ligada && sala) cadaSinal((s) => s.receberDe(de, msg, cx, sala)); },
        aoNaoEntregar: (para, cx) => { if (salas.get(id) === ligada) cadaSinal((s) => s.naoEntregue(para, cx)); },
        aoEncerrarLive: (conta) => { if (salas.get(id) === ligada) cadaSinal((s) => s.liveEncerrada(conta)); }, // o retrato seguinte já vem sem a live
        aoEncerrarMinhaLive: () => { if (salas.get(id) === ligada) cadaSinal((s) => s.encerrarMinhaLive?.()); },
      },
    });
    if (anuncio) ligada.sala.anunciar(anuncio); // grupo em que entrei durante a live
  }

  function sincronizar(): void {
    if (!ativa || situacao.tipo !== "logada") return;
    const devem = new Set(situacao.grupos.map((g) => g.id));
    for (const [id, ligada] of [...salas]) {
      if (devem.has(id)) continue;
      conferirQuemSumiu(ligada.gente, id); // saí do grupo em outro lugar
      fechar(id);
    }
    // apelido vazio: a sala mantém o que já tem; qualquer outro texto renomearia a pessoa no grupo
    for (const g of situacao.grupos) if (!salas.has(g.id)) abrir(g.id, situacao.nome);
  }

  async function ler(): Promise<Situacao> {
    const estado = await sessao.estado();
    if (!estado.logada) { sessaoAcabou(); return situacao; }
    if (situacao.tipo === "deslogada") return situacao; // saiu enquanto a leitura voltava
    situacao = { tipo: "logada", conta: estado.conta ?? "", nome: estado.nome ?? "", grupos: gruposDe(estado.grupos).filter((g) => !fora.has(g.id)) };
    sincronizar();
    avisarTodos();
    return situacao;
  }

  function sessaoAcabou(): void {
    if (situacao.tipo === "deslogada") return;
    situacao = { tipo: "deslogada" };
    aviso = null;
    fecharTodas();
    avisarTodos();
  }

  async function recarregar(): Promise<void> { await ler(); }

  function conferir(): Promise<void> {
    conferindo ??= sessao.estado()
      .then((e) => { if (!e.logada) sessaoAcabou(); }, () => {}) // sem rede não dá para saber: segue tentando
      .finally(() => { conferindo = null; });
    return conferindo;
  }

  return {
    get situacao() { return situacao; },
    carregar() {
      if (situacao.tipo !== "carregando") return Promise.resolve(situacao);
      carga ??= ler().finally(() => { carga = null; });
      return carga;
    },
    recarregar,
    conferir,
    sessaoAcabou,
    ativar() { ativa = true; sincronizar(); avisarTodos(); },
    encerrar() { ativa = false; fecharTodas(); },
    async sair() {
      await sessao.sair();
      sessaoAcabou();
    },
    entrouNoGrupo(id) { fora.delete(id); aviso = null; },
    membros() {
      const porId = new Map<string, MembroDaSala>();
      for (const { retrato } of salas.values()) {
        for (const m of retrato?.membros ?? []) {
          const ja = porId.get(m.id);
          if (ja === undefined || (!ja.ao_vivo && m.ao_vivo)) porId.set(m.id, m);
        }
      }
      return [...porId.values()];
    },
    situacaoDaSala() {
      if (situacao.tipo === "logada" && situacao.grupos.length === 0) return { situacao: "semGrupo", frase: FRASE_SEM_GRUPO };
      if (!ativa) return { situacao: "fora", frase: FRASE_OUTRA_ABA, apoio: false };
      const estados = [...salas.values()].map((s) => s.estado);
      if (estados.includes("ligada")) return { situacao: "ligada", frase: "" };
      if (estados.includes("outra_aba")) return { situacao: "fora", frase: FRASE_OUTRA_ABA, apoio: false };
      return { situacao: "fora", frase: estados.includes("reconectando") ? FRASE_RECONECTANDO : FRASE_ENTRANDO };
    },
    aviso: () => aviso,
    aoSinal(ouvinte) {
      sinais.add(ouvinte);
      return () => { sinais.delete(ouvinte); };
    },
    salaDe(conta) {
      let qualquer: SalaWeb | null = null;
      for (const { sala, retrato } of salas.values()) {
        const m = retrato?.membros.find((x) => x.id === conta);
        if (!m) continue;
        if (m.ao_vivo) return sala;
        qualquer ??= sala;
      }
      return qualquer;
    },
    temSalaLigada: () => [...salas.values()].some((l) => l.retrato !== null),
    peloNavegador: (conta) => [...salas.values()].some(({ retrato }) => retrato?.membros.some((m) => m.id === conta && !!m.ao_vivo && m.versao === "web") === true),
    anunciar(novo) {
      anuncio = novo;
      for (const { sala } of salas.values()) sala?.anunciar(novo);
    },
    enviarUso: (mensagem) => [...salas.values()].some(({ sala }) => sala?.enviarUso(mensagem) === true),
    visDe(conta) {
      let ausente: { vis: unknown } | undefined;
      for (const ligada of salas.values()) {
        const dentro = ligada.retrato?.membros.find((m) => m.id === conta);
        if (dentro) return { vis: dentro.vis };
        const fora = ligada.retrato?.ausentes?.find((m) => m.id === conta);
        if (fora) ausente ??= { vis: fora.vis };
      }
      return ausente;
    },
    liveDe(conta) {
      let visto: null | undefined;
      for (const { retrato } of salas.values()) {
        const m = retrato?.membros.find((x) => x.id === conta);
        if (m?.ao_vivo) return m.ao_vivo.sala;
        if (m) visto = null;
      }
      return visto;
    },
    aoMudar(ouvinte) {
      ouvintes.add(ouvinte);
      return () => { ouvintes.delete(ouvinte); };
    },
  };
}

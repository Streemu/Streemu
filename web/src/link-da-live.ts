// A entrada pelo link da live (spec 059) na interface do navegador, sem DOM: usa o código que a página /l/ guardou nesta aba, entra no grupo e abre a live.
// O clique em "Assistir no navegador" já foi o aceite, com o nome do grupo na tela: aqui não há segunda pergunta.

import { abrirLiveDoLink, type Grade } from "./assistir-grade";
import type { PedidoDeDialogo, TipoDeAviso } from "./contrato";
import type { RespostaDeDialogo } from "./dialogo";
import { esquecerLinkDaLive, linkDaLivePendente } from "./entrada-convite";
import type { EntradaPeloLink } from "./grupos-web";
import type { ContaESalas } from "./modulos-web/conta-e-salas";
import { ErroDeSessao } from "./sessao-web";

/** Mais folga que a do `#live=`: a sala do grupo recém-entrado ainda vai abrir e conectar. */
export const PRAZO_DA_SALA_NOVA_MS = 40_000;
/** Quanto se espera a live que parou voltar: o mesmo tempo que o link segue valendo. */
export const ESPERA_DA_LIVE_PARADA_MS = 10 * 60_000;

export const TEXTOS_DO_LINK = {
  titulo: "Link da live",
  acabou: "Esta live já acabou. Peça um link novo a quem te mandou.",
  semResposta: "Não deu certo. Tente de novo.",
  propria: "Este é o link da sua própria live.",
  parou: "A live parou agora há pouco. Se ela voltar, abre aqui.",
  naoAchou: "Não achei a live agora. Ela aparece no Início se voltar.",
  semSala: "Você entrou no grupo, mas não consegui atualizar a lista. Recarregue a página para ver a live.",
} as const;

export type TelaDoLink = "inicio" | "grupos" | "palco";

export interface DependenciasDaEntradaPeloLink {
  readonly salas: Pick<ContaESalas, "situacao" | "entrouNoGrupo" | "recarregar" | "conferir" | "membros" | "aoMudar" | "situacaoDaSala">;
  readonly entrar: (codigo: string) => Promise<EntradaPeloLink>;
  readonly grade: Pick<Grade, "assistir" | "pecas" | "aoMudar">;
  readonly agendar: (acao: () => void, ms: number) => () => void;
  readonly perguntar: (pedido: PedidoDeDialogo) => Promise<RespostaDeDialogo>;
  readonly avisar: (texto: string, tipo: TipoDeAviso) => void;
}

/** Devolve a função que usa o código pendente; sem código, ou sem a conta carregada, não faz nada. */
export function criarEntradaPeloLink(deps: DependenciasDaEntradaPeloLink): (abrirTela: (tela: TelaDoLink) => void) => Promise<void> {
  const { salas, avisar } = deps;
  let emCurso = false;

  // recusa em caixa, não em aviso que some: quem acabou de criar a conta precisa ler o motivo
  const explicar = async (texto: string): Promise<void> => {
    await deps.perguntar({ titulo: TEXTOS_DO_LINK.titulo, texto, botoes: [{ id: "ok", rotulo: "Entendi", tipo: "primario" }] });
  };

  /** O grupo e a live, ou null quando não deu (e a pessoa já foi avisada). O código só fica guardado se ainda puder dar certo depois. */
  async function pedir(codigo: string, abrirTela: (tela: TelaDoLink) => void): Promise<EntradaPeloLink | null> {
    for (;;) {
      try { return await deps.entrar(codigo); }
      catch (e) {
        const falha = e instanceof ErroDeSessao ? e : null;
        // a sessão venceu: o código espera o login
        if (falha?.status === 401) { await salas.conferir(); return null; }
        const passageira = falha !== null && (falha.status === 0 || falha.status === 429 || falha.status >= 500);
        if (!passageira) {
          esquecerLinkDaLive();
          if (falha?.codigo === "muitos_grupos") abrirTela("grupos"); // o caminho para sair de um
          const semLink = falha?.codigo === "link_invalido" || falha?.codigo === "nao_encontrado";
          await explicar(semLink ? TEXTOS_DO_LINK.acabou : (falha?.frase ?? TEXTOS_DO_LINK.semResposta));
          return null;
        }
        const r = await deps.perguntar({
          titulo: TEXTOS_DO_LINK.titulo, texto: falha.frase,
          botoes: [{ id: "desistir", rotulo: "Desistir" }, { id: "tentar", rotulo: "Tentar de novo", tipo: "primario" }],
        });
        if (r.botao !== "tentar") { esquecerLinkDaLive(); return null; }
      }
    }
  }

  /** Espera a live de quem criou o link, sem pedido de rede: só reage ao que as salas contam. Abrir outra live ou sair da conta desiste. */
  function esperarLive(dono: string, eu: string, abrirTela: (tela: TelaDoLink) => void, prazoMs: number): { esperando(): boolean; desistir(): void } {
    const temAVez = (): boolean => salas.situacaoDaSala().apoio !== false;
    // o Streemu em outra aba: esta só procura quando a outra fechar, e a pessoa precisa saber disso
    if (!temAVez()) avisar(salas.situacaoDaSala().frase, "info");
    const abertas = new Set(deps.grade.pecas().map((p) => p.conta));
    let esperando = true;
    let parar = (): void => {};
    const ouvintes: (() => void)[] = [];
    const largar = (): void => { esperando = false; for (const soltar of ouvintes.splice(0)) soltar(); };
    const desistir = (): void => { largar(); parar(); };
    ouvintes.push(
      deps.grade.aoMudar(() => { if (deps.grade.pecas().some((p) => !abertas.has(p.conta))) desistir(); }),
      salas.aoMudar(() => { if (salas.situacao.tipo === "deslogada") desistir(); }),
    );
    parar = abrirLiveDoLink({
      salas, live: "", dono, eu, agendar: deps.agendar, prazoMs, temAVez,
      grade: { assistir: (alvo) => { largar(); abrirTela("palco"); return deps.grade.assistir(alvo); } },
      naoAchou: () => { largar(); avisar(TEXTOS_DO_LINK.naoAchou, "info"); },
    });
    return { esperando: () => esperando, desistir };
  }

  async function usar(codigo: string, eu: string, abrirTela: (tela: TelaDoLink) => void): Promise<void> {
    const r = await pedir(codigo, abrirTela);
    if (!r) return;
    esquecerLinkDaLive();
    const jaEra = salas.situacao.tipo === "logada" && salas.situacao.grupos.some((g) => g.id === r.id);
    salas.entrouNoGrupo(r.id);
    await salas.recarregar().catch(() => {});
    const situacao = salas.situacao;
    if (situacao.tipo !== "logada") return;
    if (!situacao.grupos.some((g) => g.id === r.id)) return explicar(TEXTOS_DO_LINK.semSala);
    if (!jaEra) avisar(`Você entrou no grupo "${r.nome}".`, "sucesso");
    if (r.conta === eu) return avisar(TEXTOS_DO_LINK.propria, "info");
    if (r.sala !== null) { esperarLive(r.conta, eu, abrirTela, PRAZO_DA_SALA_NOVA_MS); return; }
    const espera = esperarLive(r.conta, eu, abrirTela, ESPERA_DA_LIVE_PARADA_MS);
    if (!espera.esperando()) return;
    // sem await: a espera segue com a caixa fechada, e a troca para o palco (a live voltou) a fecha
    void deps.perguntar({
      titulo: TEXTOS_DO_LINK.titulo, texto: TEXTOS_DO_LINK.parou,
      botoes: [{ id: "desistir", rotulo: "Desistir" }, { id: "esperar", rotulo: "Esperar", tipo: "primario" }],
    }).then((resposta) => { if (resposta.botao === "desistir") espera.desistir(); });
  }

  return async (abrirTela) => {
    const codigo = linkDaLivePendente();
    const situacao = salas.situacao;
    if (!codigo || emCurso || situacao.tipo !== "logada") return;
    emCurso = true;
    try { await usar(codigo, situacao.conta, abrirTela); }
    finally { emCurso = false; }
  };
}

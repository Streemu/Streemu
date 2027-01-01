// O cartão "outras versões" do Início (spec 063, 4), a parte sem tela: quando perguntar ao servidor, o "mostrou" de uma vez por dia e a resposta que ainda não chegou.
// É a regra do navegador (e da prova); no app do Windows a mesma regra está em C# (Net/OutrasVersoes.cs), porque a página dele não tem token nem `localStorage`.
// Na dúvida, silêncio: nada daqui lança nem avisa a pessoa.

import type { Armazem } from "./armazem-web";

/** Tempo escondido a partir do qual voltar à página conta como abri-la de novo. */
export const FUNDO_QUE_REABRE_MS = 30 * 60_000;

export type RespostaDoCartao = "ver" | "fechou";

export interface DependenciasDaRegra {
  readonly guarda: Armazem;
  /** O `GET`: o que falta, ou nulo = não mostrar (sem rota, sem rede, demora, resposta estranha). */
  readonly consultar: (conta: string) => Promise<readonly string[] | null>;
  /** O `POST`: verdadeiro só se o servidor confirmou. */
  readonly responder: (conta: string, acao: "mostrou" | RespostaDoCartao) => Promise<boolean>;
  /** O que `faltam` devolve pode ter mudado. */
  readonly mudou: () => void;
  readonly agora: () => number;
}

export interface RegraDasOutrasVersoes {
  /** Na primeira vez por abertura (e quando a conta muda) consulta em segundo plano; com uma resposta pendente, só tenta mandá-la. */
  conferir(conta: string | null): Promise<void>;
  /** O que falta para esta conta conhecer; vazio = não mostrar. */
  faltam(conta: string | null): readonly string[];
  /** O cartão está de fato na tela: manda "mostrou", uma vez por dia de Brasília. */
  mostrou(conta: string | null): Promise<void>;
  /** "Ver como" ou ✕: some na hora, e a resposta fica guardada até o servidor confirmar. */
  responder(conta: string | null, acao: RespostaDoCartao): Promise<void>;
  saiuDaFrente(): void;
  /** Depois de 30 minutos fora, ou noutro dia de Brasília, é uma abertura nova. Devolve se reabriu. */
  voltouParaFrente(): boolean;
  /** De tempos em tempos com a página aberta: virar o dia de Brasília também é abertura nova. Devolve se reabriu. */
  tique(): boolean;
}

// dias de Brasília, como o servidor conta (sem horário de verão desde 2019)
export const diaDeBrasilia = (ms: number): string => new Date(ms - 3 * 60 * 60_000).toISOString().slice(0, 10);

const chaveDaPendente = (conta: string): string => `streemu.outrasVersoes.pendente:${conta}`;
const chaveDoDia = (conta: string): string => `streemu.outrasVersoes.mostrou:${conta}`;

export function criarRegraDasOutrasVersoes(deps: DependenciasDaRegra): RegraDasOutrasVersoes {
  const { guarda, agora } = deps;
  let conta: string | null = null;
  let consultado = false;
  let lista: readonly string[] = [];
  let diaDaConsulta = "";
  let tentouMostrar = "";
  let saiuEm: number | null = null;
  let geracao = 0; // sobe ao trocar de conta, reabrir ou responder: resposta que saiu antes está velha

  const hoje = (): string => diaDeBrasilia(agora());
  const pendente = (c: string): RespostaDoCartao | null => {
    const v = guarda.ler(chaveDaPendente(c));
    return v === "ver" || v === "fechou" ? v : null;
  };

  function zerar(nova: string | null): void {
    const tinha = lista.length > 0;
    conta = nova;
    consultado = false;
    lista = [];
    diaDaConsulta = tentouMostrar = "";
    geracao += 1;
    if (tinha) deps.mudou();
  }

  async function enviarPendente(c: string): Promise<void> {
    const acao = pendente(c);
    if (acao === null) return;
    try { if (await deps.responder(c, acao)) guarda.gravar(chaveDaPendente(c), ""); }
    catch { /* fica para a próxima abertura */ }
  }

  function faltam(c: string | null): readonly string[] {
    // de um dia para o outro a resposta envelhece (o servidor conta os dias): some até a próxima abertura
    if (c === null || c !== conta || diaDaConsulta !== hoje() || pendente(c) !== null) return [];
    return lista;
  }

  return {
    faltam,
    async conferir(c) {
      if (c !== conta) zerar(c);
      if (c === null || consultado) return;
      consultado = true;
      diaDaConsulta = hoje();
      const minha = geracao;
      try {
        if (pendente(c) !== null) { await enviarPendente(c); return; } // a pessoa já respondeu: nesta abertura o cartão não aparece de qualquer jeito
        const veio = await deps.consultar(c);
        if (minha !== geracao || veio === null || veio.length === 0) return;
        lista = veio;
        deps.mudou();
      } catch { /* silêncio */ }
    },
    async mostrou(c) {
      const dia = hoje();
      if (c === null || faltam(c).length === 0 || tentouMostrar === dia || guarda.ler(chaveDoDia(c)) === dia) return;
      tentouMostrar = dia;
      try { if (await deps.responder(c, "mostrou")) guarda.gravar(chaveDoDia(c), dia); }
      catch { /* o servidor conta de novo outro dia */ }
    },
    async responder(c, acao) {
      if (c === null || c !== conta) return;
      guarda.gravar(chaveDaPendente(c), acao); // antes de mandar: se a página fechar no meio, vai na próxima abertura
      lista = [];
      geracao += 1;
      deps.mudou();
      await enviarPendente(c);
    },
    saiuDaFrente() { saiuEm ??= agora(); },
    voltouParaFrente() {
      const saiu = saiuEm;
      saiuEm = null;
      if ((saiu === null || agora() - saiu < FUNDO_QUE_REABRE_MS) && (!consultado || diaDaConsulta === hoje())) return false;
      zerar(conta);
      return true;
    },
    tique() {
      if (!consultado || diaDaConsulta === hoje()) return false;
      zerar(conta);
      return true;
    },
  };
}

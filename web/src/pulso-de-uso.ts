// Pulso de uso por conta no navegador (spec 042, 7.7; spec 063, F2): a mesma regra e a mesma mensagem do app (app/Streemu/Net/PulsoDeUso.cs); quem valida é relay/uso.js.
// Regra pura: sem rede, sem temporizador e sem relógio próprio (a hora vem em cada chamada). Quem liga às salas e às lives é modulos-web/uso.ts.
// O que muda em relação ao app é o intervalo entre os passos: o app dá um por segundo, e o navegador atrasa o temporizador da aba em segundo plano. Por isso cada passo também conta
// os minutos do relógio desde o anterior (com o que estava em uso lá), até PASSO_MAXIMO_MS; um buraco maior é o computador dormindo ou a página congelada, e não conta.

/** Quantos minutos entram em cada mensagem (a sala lê no máximo 5). */
export const MINUTOS_POR_PULSO = 5;
/** A sala descarta o que vier em menos de 30 s (`USO_RITMO_MS`); a folga é para o relógio dela. */
export const RITMO_MINIMO_MS = 31_000;
export const CONTAS_POR_MINUTO = 16;
/** A aba em segundo plano pode passar um minuto sem temporizador; mais que isto entre dois passos é o computador que dormiu. */
export const PASSO_MAXIMO_MS = 90_000;
/** Mais que isto desde o passo anterior é temporizador atrasado: aí o bloco vai já com MINUTOS_COM_ATRASO minutos fechados. Com um passo por minuto, o 5º minuto fechado só seria visto
 *  quando o 1º já tem quase 6 min, e a sala o recusaria. */
export const PASSO_ATRASADO_MS = 30_000;
export const MINUTOS_COM_ATRASO = 4;
/** A sala só aceita minuto que começou há no máximo 6 min: com mais de 5 de idade já se arrisca a ser recusado, e é descartado aqui. */
const IDADE_MAXIMA_EM_MINUTOS = 5;
/** O minuto em curso só vai depois deste segundo: com o relógio do aparelho adiantado, a sala recusaria um minuto "do futuro". */
const FOLGA_DO_RELOGIO_S = 10;
const ID_DE_CONTA = /^c-[a-z0-9]{12}$/;

/** Os nomes que o relay lê em `r`. O navegador não tem filme nem arquivo. */
const RECURSOS = ["transmite", "assiste"] as const;
type Recurso = (typeof RECURSOS)[number];

/** Cada recurso vem nulo quando não está em uso; em uso, traz as contas do outro lado (pode ser vazio: transmitir sem plateia também é uso). */
export type UsoAgora = { readonly [R in Recurso]: readonly string[] | null };

export type MensagemDeUso = {
  readonly t: "uso";
  readonly m: readonly { readonly min: number; readonly r: readonly Recurso[]; readonly com: readonly string[] }[];
};

export interface PulsoDeUso {
  /** Chamado de tempos em tempos e a cada mudança. Devolve a mensagem quando é hora de mandar. `pronto` falso (sem conta ou sem sala) apaga o que havia. */
  passo(agoraMs: number, pronto: boolean, uso: UsoAgora): MensagemDeUso | null;
  /** A página vai fechar ou a pessoa vai sair da conta: o que há sai agora, mesmo com o recurso em uso e sem esperar o ritmo. */
  encerrar(agoraMs: number, pronto: boolean, uso: UsoAgora): MensagemDeUso | null;
}

interface Minuto { readonly r: Set<Recurso>; readonly com: Set<string> }

const algum = (uso: UsoAgora): boolean => RECURSOS.some((r) => uso[r] !== null);
const minutoDe = (ms: number): number => Math.floor(ms / 60_000);

export function criarPulsoDeUso(): PulsoDeUso {
  const pendentes = new Map<number, Minuto>();
  let ultimoEnvio = -Infinity;
  let antes: { readonly ms: number; readonly uso: UsoAgora } | null = null;

  function marcar(min: number, uso: UsoAgora): void {
    if (!algum(uso)) return;
    const minuto = pendentes.get(min) ?? { r: new Set<Recurso>(), com: new Set<string>() };
    pendentes.set(min, minuto);
    for (const recurso of RECURSOS) {
      const contas = uso[recurso];
      if (contas === null) continue;
      minuto.r.add(recurso);
      for (const conta of contas) if (minuto.com.size < CONTAS_POR_MINUTO && ID_DE_CONTA.test(conta)) minuto.com.add(conta);
    }
  }

  /** Conta o que houve desde o passo anterior e o que há agora, e tira o que a sala recusaria. Devolve o minuto atual. */
  function juntar(agoraMs: number, uso: UsoAgora): number {
    const atual = minutoDe(agoraMs);
    if (antes && agoraMs >= antes.ms && agoraMs - antes.ms <= PASSO_MAXIMO_MS) {
      for (let min = minutoDe(antes.ms); min <= atual; min++) marcar(min, antes.uso);
    }
    marcar(atual, uso);
    for (const min of [...pendentes.keys()]) if (min < atual - IDADE_MAXIMA_EM_MINUTOS) pendentes.delete(min);
    return atual;
  }

  function montar(agoraMs: number, atual: number, incluirAtual: boolean): MensagemDeUso | null {
    const atualEntra = incluirAtual && Math.floor(agoraMs / 1000) % 60 >= FOLGA_DO_RELOGIO_S;
    const saem = [...pendentes].filter(([min]) => min < atual || (min === atual && atualEntra)).sort(([a], [b]) => a - b).slice(-MINUTOS_POR_PULSO);
    if (saem.length === 0) return null;
    for (const [min] of saem) pendentes.delete(min);
    ultimoEnvio = agoraMs;
    return { t: "uso", m: saem.map(([min, { r, com }]) => ({ min, r: RECURSOS.filter((x) => r.has(x)), com: [...com] })) };
  }

  function esquecer(): null {
    pendentes.clear();
    antes = null;
    return null;
  }

  return {
    passo(agoraMs, pronto, uso) {
      if (!pronto) return esquecer();
      const bastam = antes && agoraMs - antes.ms > PASSO_ATRASADO_MS ? MINUTOS_COM_ATRASO : MINUTOS_POR_PULSO;
      const atual = juntar(agoraMs, uso);
      antes = { ms: agoraMs, uso };
      const parado = !algum(uso);
      // vai com o bloco de minutos fechados, ou quando o último recurso parou e sobrou algo
      if (!parado && [...pendentes.keys()].filter((min) => min < atual).length < bastam) return null;
      if (agoraMs - ultimoEnvio < RITMO_MINIMO_MS) return null;
      return montar(agoraMs, atual, parado);
    },
    encerrar(agoraMs, pronto, uso) {
      if (!pronto) return esquecer();
      const atual = juntar(agoraMs, uso);
      antes = null; // o desmonte que vem depois não conta de novo a partir daqui
      return montar(agoraMs, atual, true);
    },
  };
}

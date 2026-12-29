// Os tipos do módulo `palco` (CONTRATO-INTERFACE 3.22, Ui/Web/PalcoDaPonte.cs) e as regras puras da página: gestos, volume, envio por quadro, teclas e textos.

export type EstadoDaLive = "abrindo" | "tocando" | "pausada" | "consertando" | "falhou";
export type NivelDaQualidade = "boa" | "alerta" | "ruim" | "normalizada";

export interface PessoaNoPalco { readonly nome: string; readonly foto: string | null }

export interface LiveDoPalco {
  /** Opaco, só vale nesta sessão. */
  readonly id: string;
  readonly nome: string;
  readonly jogo: string;
  /** Início da live em ms desde 1970 (UTC). */
  readonly desde: number | null;
  readonly foto: string | null;
  /** A prévia da própria live. */
  readonly previa: boolean;
  readonly estado: EstadoDaLive;
  readonly frase: string | null;
  readonly qualidade: { readonly nivel: NivelDaQualidade; readonly frase: string } | null;
  readonly volume: number;
  readonly mudo: boolean;
  readonly quem: readonly PessoaNoPalco[];
  readonly proporcao: number;
  readonly podeDenunciar: boolean;
  readonly podeConsertar: boolean;
  /** Está na janela pequena. */
  readonly pequena: boolean;
  /** O nome da cor do nome do amigo (spec 042), ou nulo. */
  readonly cor: string | null;
  /** A qualidade que o amigo anuncia ("1080p 60 FPS"), ou nulo. */
  readonly anunciada: string | null;
  /** Pode reagir agora (spec 041). */
  readonly reacoes: boolean;
  /** A primeira live assistida desde que as reações existem: o botão Reagir chama a atenção até o campo abrir. */
  readonly reagirNovo: boolean;
  /** Só na minha prévia: dá para copiar o link da live agora (spec 059). Quem decide é o app. */
  readonly linkDaLive: boolean;
}

export type TipoDeGesto = "clique" | "duploClique" | "arrastoComeco" | "arrastoFim" | "menu" | "moveu" | "reagir";

/** Um gesto feito sobre o vídeo (a página não o vê: a janela nativa está por cima). `n` só cresce. */
export interface GestoDoPalco {
  readonly n: number;
  readonly id: string;
  readonly tipo: TipoDeGesto;
  readonly x: number;
  readonly y: number;
  readonly alvo: string | null;
}

export interface EstadoDoPalcoWeb {
  readonly lives: readonly LiveDoPalco[];
  readonly telaCheia: string | null;
  readonly somSegueFoco: boolean;
  readonly atalhoPequena: string | null;
  readonly gesto: GestoDoPalco | null;
  /** Aviso do app enquanto há vídeo à vista (some sozinho). */
  readonly aviso: string | null;
  /** As mensagens sobre os vídeos estão à vista. */
  readonly mostrarReacoes: boolean;
  /** Os emotes da Mumu podem se mexer (spec 060). */
  readonly animarEmotes: boolean;
}

export const temVideo = (l: LiveDoPalco): boolean => l.estado === "tocando" && !l.pequena;

/** Os botões do link (spec 059): só na própria prévia, enquanto o app diz que vale, e só onde há quem atenda (a faixa solta não os tem). */
export const mostraLinkDaLive = (l: LiveDoPalco, temAcao: boolean): boolean => temAcao && l.previa && l.linkDaLive === true;

export const COPIAR_LINK_DA_LIVE = "Copiar link da live";

/** O retângulo do botão em px CSS, como o app o espera: é onde o menu "Link para qual grupo?" se apoia. Pelo teclado o botão pode estar rolado para fora da vista: a posição negativa vira a borda, senão o app recusa. */
export function ancoraDe(botao: Element): { x: number; y: number; largura: number; altura: number } {
  const r = botao.getBoundingClientRect();
  return { x: Math.max(0, Math.round(r.x)), y: Math.max(0, Math.round(r.y)), largura: Math.round(r.width), altura: Math.round(r.height) };
}

/** A dica do botão: o limite que a pessoa precisa saber antes de mandar o link para fora (spec 059, seção 6). */
export const DICA_DO_LINK = "Quem abrir entra no grupo, até 10 minutos depois da live. Para divulgar fora, use um grupo separado.";

/** O gesto a tratar agora, ou nulo. `ultimo` nulo = a tela acabou de montar: o que já estava lá não vale. Devolve também o `n` a lembrar. */
export function novoGesto(ultimo: number | null, gesto: GestoDoPalco | null): { readonly gesto: GestoDoPalco | null; readonly n: number } {
  if (gesto === null) return { gesto: null, n: ultimo ?? 0 };
  if (ultimo === null) return { gesto: null, n: gesto.n };
  return gesto.n > ultimo ? { gesto, n: gesto.n } : { gesto: null, n: ultimo };
}

export const PASSO_DO_VOLUME = 5;
export const limitarVolume = (v: number): number => Math.min(100, Math.max(0, Math.round(Number.isFinite(v) ? v : 0)));
/** Depois disso sem o app confirmar, vale o que o app diz (recusou ou perdeu o pedido). */
export const ESPERA_DO_VOLUME_MS = 1500;

/** O volume que a pessoa acabou de escolher: o estado antigo que ainda está chegando não o puxa para trás. */
export function criarVolumeLocal() {
  const meus = new Map<string, { valor: number; em: number; arrastando: boolean }>();
  return {
    mexer(id: string, valor: number, agora: number, arrastando = false): number {
      const v = limitarVolume(valor);
      meus.set(id, { valor: v, em: agora, arrastando });
      return v;
    },
    /** O app recusou este valor: volta a valer o dele (a não ser que a pessoa já tenha escolhido outro). */
    recusado(id: string, valor: number): void {
      if (meus.get(id)?.valor === valor) meus.delete(id);
    },
    soltar(id: string, agora: number): void {
      const m = meus.get(id);
      if (m !== undefined) meus.set(id, { ...m, arrastando: false, em: agora });
    },
    mostrar(id: string, doApp: number, agora: number): number {
      const m = meus.get(id);
      if (m === undefined) return doApp;
      if (m.arrastando || (m.valor !== doApp && agora - m.em < ESPERA_DO_VOLUME_MS)) return m.valor;
      meus.delete(id);
      return doApp;
    },
  };
}

/** No máximo um envio por chave e por quadro, só o último valor. `agendar` é o `requestAnimationFrame` (nos testes, uma fila). */
export function criarEnvioPorQuadro<T>(agendar: (fazer: () => void) => void, enviar: (chave: string, valor: T) => void) {
  const fila = new Map<string, T>();
  let marcado = false;
  const descarregar = (): void => {
    marcado = false;
    const agora = [...fila];
    fila.clear();
    for (const [chave, valor] of agora) enviar(chave, valor);
  };
  return {
    pedir(chave: string, valor: T): void {
      fila.set(chave, valor);
      if (!marcado) { marcado = true; agendar(descarregar); }
    },
    descarregar,
  };
}

export const ESPERAS_DO_LAYOUT: readonly number[] = [100, 300, 900];
/** Devolve o cancelamento. */
export type Agendar = (ms: number, fazer: () => void) => () => void;

/** Só manda o layout quando ele muda; `n` numera os envios desta página. Recusado, tenta de novo poucas vezes, enquanto for o pedido atual e a tela estiver à vista. */
export function criarEnviadorDeLayout<M extends object>(enviar: (mensagem: M & { n: number }) => Promise<unknown>, agendar: Agendar, aVista: () => boolean) {
  let ultimo = "";
  let n = 0;
  let cancelar: (() => void) | null = null;
  const parar = (): void => { cancelar?.(); cancelar = null; };
  function tentar(mensagem: M, chave: string, vez: number): void {
    enviar({ n: ++n, ...mensagem }).catch(() => {
      if (ultimo !== chave) return;
      const espera = ESPERAS_DO_LAYOUT[vez];
      // desistiu: o próximo pedido igual vai de novo
      if (espera === undefined || !aVista()) { ultimo = ""; return; }
      cancelar = agendar(espera, () => {
        cancelar = null;
        if (ultimo !== chave) return;
        if (aVista()) tentar(mensagem, chave, vez + 1); else ultimo = "";
      });
    });
  }
  return {
    mandar(mensagem: M): boolean {
      const chave = JSON.stringify(mensagem);
      if (chave === ultimo) return false;
      ultimo = chave;
      parar();
      tentar(mensagem, chave, 0);
      return true;
    },
    /** O app esqueceu (página recarregada, tela reaberta): o próximo vai mesmo que seja igual. */
    esquecer(): void { parar(); ultimo = ""; },
  };
}

export type TeclaDoPalco =
  | { readonly tipo: "sair" }
  | { readonly tipo: "telaCheia" }
  | { readonly tipo: "mudo" }
  | { readonly tipo: "reagir" }
  | { readonly tipo: "volume"; readonly passos: number };

/** Esc, F, M, R e setas na peça com foco (ou na faixa de controles). Num controle deslizante ou campo, as setas são dele. */
export function teclaDoPalco(tecla: string, foco: "peca" | "deslizante" | "texto", comModificador: boolean): TeclaDoPalco | null {
  if (comModificador || foco === "texto") return null;
  switch (tecla) {
    case "Escape": return { tipo: "sair" };
    case "f": case "F": return { tipo: "telaCheia" };
    case "m": case "M": return { tipo: "mudo" };
    case "r": case "R": return { tipo: "reagir" };
    case "ArrowUp": case "ArrowRight": return foco === "peca" ? { tipo: "volume", passos: 1 } : null;
    case "ArrowDown": case "ArrowLeft": return foco === "peca" ? { tipo: "volume", passos: -1 } : null;
    default: return null;
  }
}

/** "agora há pouco", "12 min", "1 h 05". */
export function tempoNoAr(desde: number | null, agora: number): string {
  if (desde === null) return "";
  const min = Math.floor((agora - desde) / 60_000);
  if (min < 1) return "agora há pouco";
  return min < 60 ? `${min} min` : `${Math.floor(min / 60)} h ${String(min % 60).padStart(2, "0")}`;
}

/** A versão que cabe numa peça pequena (até duas linhas). */
export function textoCurto(l: LiveDoPalco): string {
  if (l.pequena) return "Na janela pequena";
  switch (l.estado) {
    case "abrindo": return "Abrindo…";
    case "pausada": return "Pausada.";
    case "consertando": return "Consertando…";
    case "falhou": return "A imagem não chegou.";
    default: return "";
  }
}

/** O que aparece no lugar do vídeo enquanto ele não está tocando. A frase do app (o motivo de verdade) vale mais que a padrão. */
export function textoNoLugar(l: LiveDoPalco): string {
  if (l.pequena) return "Na janela pequena";
  if (l.frase !== null && l.frase !== "") return l.frase;
  switch (l.estado) {
    case "abrindo": return l.previa ? "Abrindo sua prévia…" : `Abrindo a live de ${l.nome}…`;
    case "pausada": return l.previa ? "Sua live está pausada." : `${l.nome} pausou a live.`;
    case "consertando": return "Tentando consertar…";
    case "falhou": return "A imagem não chegou. A live pode ter pausado ou a conexão caiu: feche e abra de novo.";
    default: return "";
  }
}

export const NOMES_DA_QUALIDADE: Readonly<Record<NivelDaQualidade, string>> = { boa: "Boa", alerta: "Instável", ruim: "Ruim", normalizada: "Voltou" };

export const assistindo = (quem: readonly PessoaNoPalco[]): string => (quem.length === 0 ? "" : `${quem.length} assistindo: ${quem.map((p) => p.nome).join(", ")}`);

export const SUMIR_DEPOIS_MS = 2500;

export interface SituacaoDosControles {
  readonly ultimoMovimento: number;
  readonly agora: number;
  /** Foco de teclado dentro da faixa. */
  readonly focoDeTeclado: boolean;
  /** Um controle apertado (arrastando o volume). */
  readonly emUso: boolean;
}

/** Quanto falta para a faixa da tela cheia sumir: 0 = some agora; nulo = fica (há quem a esteja usando). */
export function faltaParaSumir(s: SituacaoDosControles): number | null {
  if (s.focoDeTeclado || s.emUso) return null;
  return Math.max(0, SUMIR_DEPOIS_MS - (s.agora - s.ultimoMovimento));
}

/** A faixa solta mora numa janela de cada tipo, e cada uma só controla a sua live. */
export type PapelDaFaixa = "cheia" | "pequena";

export function liveDosControles(e: EstadoDoPalcoWeb, papel: PapelDaFaixa): LiveDoPalco | null {
  return e.lives.find((l) => (papel === "cheia" ? l.id === e.telaCheia : l.pequena)) ?? null;
}

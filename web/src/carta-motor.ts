// O motor da carta em ênfase (plano 048, F7b): o Costura de verdade (foil, relevo, inclinação pelo ponteiro, lente WebGL) e a abertura da carta ("Rever a abertura"), os mesmos arquivos do fichário de sempre.
// Eles saem do app, da memória, na mesma origem desta página (`/motor/<arquivo>`, lista fechada em `Ui/Web/ArtesDaCasca.cs`) e só são carregados na primeira vez que uma carta é aberta; a CSP não muda.
// Ao fechar a ênfase a carta é destruída (a página volta a não ter nenhuma animação). Os scripts ficam em memória (texto parado), as camadas e as texturas, não.
// Sem este motor (prova no navegador sem os arquivos, falha de carga) a ênfase mostra a imagem parada: nunca vira janela de erro.

import type { ItemDaCarta } from "./contrato";

interface CartaMontada {
  destruir(): void;
  definirLeve(leve: boolean): void;
  /** A entrada da carta (a abertura do Costura; no modo leve, um fade curto). Termina quando a entrada acaba; nunca rejeita. */
  abrir?(opcoes?: { semAquecer?: boolean; pular?: boolean }): Promise<unknown>;
  /** A mão que segura a carta (inspeção pelas bordas): vira ao verso, inclina o holo e a paralaxe (`x` e `y` em -1..1, como o mouse) e solta (volta ao centro). Motor antigo: ausentes. */
  virar?(): void;
  inclinar?(x: number, y: number): void;
  solta?(): void;
  readonly elemento?: HTMLElement;
  readonly pronta?: Promise<unknown>;
  /** O relevo (matelassê da moldura, selos, etiqueta) já aplicado; motor antigo: ausente. */
  readonly relevoPronto?: Promise<unknown>;
}

/** Os sons da revelação (`revelacao-som.js`, o mesmo de quando a carta é ganha): um mixer próprio com teto de 0,22. */
interface SomDaRevelacao {
  readonly GIRO: number;
  planejar(raridade: string): unknown;
  ambiente(atraso?: number): void;
  pararAmbiente(): void;
  parar(): void;
  /** O buraco negro da Mumu brilhante (ausente num `revelacao-som.js` antigo): sob a cama do ambiente; `pararAmbiente` e `parar` o desligam junto. */
  buracoNegro?(atraso?: number): void;
  pararBuracoNegro?(): void;
  buracoNegroPerto?(p: number): void;
  buracoNegroPuxa?(forca: number): void;
  buracoNegroGrao?(): void;
  renderizarParaProva?(segundos: number, opcoes?: { cama?: boolean; buraco?: boolean; env?: (s: number) => number; perto?: [number, number][]; puxar?: [number, number][]; graos?: number[] }): Promise<{ esq: Float32Array; dir: Float32Array; taxa: number }>;
}

interface Globais {
  SomRevelacao?: SomDaRevelacao;
  MotorInsignia?: { montar(host: HTMLElement, manifest: unknown, base: string, opcoes?: { leve?: boolean; animarSempre?: boolean; acabamento?: number }): CartaMontada; chaveDaRaridade(r: string): string };
  RevelacaoInsignia?: { criar(o: Record<string, unknown>): NucleoDaRevelacao };
}

export interface NucleoDaRevelacao {
  definirLeve(leve: boolean): void;
  apresentar(item: unknown): void;
  pronta(): Promise<unknown>;
  clicar(): void;
  parar(): void;
  destruirInsignia(): void;
  zerar(): void;
}

const g = (): Globais => window as unknown as Globais;

const SCRIPTS = ["/motor/motor-insignia.js", "/motor/motor-costura.js"] as const;
const FOLHAS = ["/motor/motor-insignia.css"] as const;
const SCRIPTS_DA_ABERTURA = ["/motor/revelacao-insignia.js"] as const;
const FOLHAS_DA_ABERTURA = ["/motor/revelacao-insignia.css"] as const;

let carregando: Promise<boolean> | null = null;
let carregandoAbertura: Promise<boolean> | null = null;

function script(src: string): Promise<void> {
  return new Promise((ok, erro) => {
    const s = document.createElement("script");
    s.src = src; s.async = false;
    s.onload = () => ok();
    s.onerror = () => erro(new Error(src));
    document.head.append(s);
  });
}

function folha(href: string): Promise<void> {
  return new Promise((ok) => {
    const l = document.createElement("link");
    l.rel = "stylesheet"; l.href = href;
    l.onload = () => ok();
    l.onerror = () => ok(); // sem a folha a carta ainda monta; só a aparência de um detalhe se perde
    document.head.append(l);
  });
}

async function carregarTudo(scripts: readonly string[], folhas: readonly string[]): Promise<boolean> {
  try {
    await Promise.all(folhas.map(folha));
    for (const s of scripts) await script(s); // em ordem: o Costura se registra no MotorInsignia
    return true;
  } catch { return false; }
}

/** Carrega o motor da carta (uma vez); falso = não deu (a ênfase fica com a imagem parada). */
export function carregarMotor(): Promise<boolean> {
  if (carregando === null && g().MotorInsignia?.montar !== undefined) return Promise.resolve(true); // com a carga em curso, espera o fim: entre o 1º e o 2º script o MotorInsignia já existe, mas sem o Costura (um clique rápido montava a insígnia na versão simples)
  carregando ??= carregarTudo(SCRIPTS, FOLHAS).then((ok) => { if (!ok) carregando = null; return ok && g().MotorInsignia?.montar !== undefined; });
  return carregando;
}

/** Carrega o núcleo da abertura (uma vez), depois do motor. */
export async function carregarAbertura(): Promise<boolean> {
  if (!(await carregarMotor())) return false;
  await carregarSom(); // antes do núcleo: ele pega o `SomRevelacao` ao nascer
  if (g().RevelacaoInsignia?.criar !== undefined) return true;
  carregandoAbertura ??= carregarTudo(SCRIPTS_DA_ABERTURA, FOLHAS_DA_ABERTURA).then((ok) => { if (!ok) carregandoAbertura = null; return ok && g().RevelacaoInsignia?.criar !== undefined; });
  return carregandoAbertura;
}

/** O manifesto que o motor lê: o do app com a raridade (chave interna) e a cor, como o fichário de sempre. */
function manifestoDe(item: ItemDaCarta): Record<string, unknown> {
  const r = g().MotorInsignia?.chaveDaRaridade(item.raridade) ?? "comum";
  const cor = item.manifest["cor"];
  return { ...item.manifest, raridade: r, cor: typeof cor === "string" ? cor : "#d8dde6" };
}

/** Monta a carta no `host` (que já tem tamanho: o motor mede a largura). Devolve nulo se o motor não montou; a página fica com a imagem parada. */
export function montarCarta(host: HTMLElement, item: ItemDaCarta & { readonly acabamento?: number }, leve: boolean): CartaMontada | null {
  const motor = g().MotorInsignia;
  if (motor === undefined) return null;
  try { return motor.montar(host, manifestoDe(item), item.base, { leve, ...(item.acabamento !== undefined ? { acabamento: item.acabamento } : {}) }); } catch { return null; }
}

/**
 * Quando o motor já mostra a carta (o Costura a esconde até a folha, as imagens e o relevo/tecido estarem prontos, no máximo 2,5 s, quando a entrada vai tocar: `relevoPronto` do motor; até lá a imagem parada, que já é a carta completa com a moldura, é o que se vê): é o momento de tirar a imagem parada de baixo,
 * para as duas cartas não se sobreporem. Motor sem esse esconderijo (o antigo): já. Confere só um atributo de estilo a cada 40 ms, com teto.
 */
export function quandoMostrando(host: HTMLElement, limiteMs = 3000): Promise<void> {
  return new Promise((ok) => {
    const casa = host.firstElementChild as HTMLElement | null;
    const palco = casa?.shadowRoot === null || casa?.shadowRoot === undefined ? null : [...casa.shadowRoot.children].find((n): n is HTMLElement => n instanceof HTMLDivElement) ?? null;
    if (palco === null) { ok(); return; }
    const t0 = performance.now();
    const olhar = (): void => {
      if (!palco.isConnected || palco.style.visibility !== "hidden" || performance.now() - t0 > limiteMs) { ok(); return; }
      window.setTimeout(olhar, 40);
    };
    olhar();
  });
}

/** O item como o núcleo da abertura o quer (com a raridade e a cor do manifesto). */
export function itemDaAbertura(item: ItemDaCarta): unknown {
  return { id: item.id, nome: item.nome, frase: item.frase, raridade: item.raridade, base: item.base, manifest: item.manifest };
}

/** A estrutura do verso e da frente que o núcleo da abertura usa (a mesma do `fichario.html`). */
export function montarAbertura(area: HTMLElement): { verso: HTMLElement; frente: HTMLElement } {
  area.classList.add("rc");
  const verso = document.createElement("div");
  verso.className = "verso"; verso.setAttribute("aria-hidden", "true");
  for (const c of ["ceu", "halo", "face", "luz"]) { const d = document.createElement("div"); d.className = c; verso.append(d); }
  const frente = document.createElement("div");
  frente.className = "frente";
  area.append(verso, frente);
  return { verso, frente };
}

/**
 * `podeSoar`: o núcleo guarda o `SomRevelacao` do instante em que nasce (troca-se o global só durante a criação) e recebe SEMPRE um invólucro: cada chamada que toca (virar, revelar, ambiente, aquecer...) só chega ao som
 * de verdade enquanto `podeSoar()` for verdadeiro NAQUELE momento, e as que calam (parar*) sempre chegam. Sem isto, mudar o som ou esconder a página no meio do rever deixava o núcleo chamar o objeto real, que recria o
 * contexto de áudio e toca mudo (e na live vazava na transmissão). GIRO e planejar passam sempre: são o relógio (o verso espera a música como quando se ganha a carta, para a animação ser a mesma).
 */
export function criarNucleoDaAbertura(verso: HTMLElement, frente: HTMLElement, aoFrente: () => void, aoFalhar: () => void, podeSoar: () => boolean = () => true): NucleoDaRevelacao | null {
  const r = g().RevelacaoInsignia;
  if (r === undefined) return null;
  const real = somReal;
  try {
    if (real !== null) {
      const sempre = new Set(["GIRO", "planejar", "resolucao", "parar", "pararAmbiente", "pararAntecipacao"]);
      const capa: Record<string, unknown> = {};
      for (const [k, v] of Object.entries(real)) {
        if (typeof v !== "function" || sempre.has(k)) { capa[k] = v; continue; }
        capa[k] = (...a: unknown[]): unknown => { try { return podeSoar() ? (v as (...x: unknown[]) => unknown).apply(real, a) : undefined; } catch { return undefined; } };
      }
      g().SomRevelacao = capa as unknown as SomDaRevelacao;
    }
    return r.criar({ verso, frente, enviar: () => { /* local: o app não é avisado de nada */ }, aoFrente, aoFalhar });
  } catch { return null; } finally { if (real !== null) g().SomRevelacao = real; }
}

// ---------------------------------------------------------------- o som das cartas (o mesmo `revelacao-som.js` do fichário de sempre; nada novo)

const SOM = "/motor/revelacao-som.js";
let somReal: SomDaRevelacao | null = null;
let carregandoSom: Promise<SomDaRevelacao | null> | null = null;
let ambienteQuer = false, abertoNaAbertura = false, fechamentoDoSom = 0;

/** Carrega o som da revelação (uma vez); nulo = não deu (a carta fica muda, nunca um erro). */
export function carregarSom(): Promise<SomDaRevelacao | null> {
  if (somReal !== null) return Promise.resolve(somReal);
  carregandoSom ??= script(SOM).then(() => { somReal = g().SomRevelacao ?? null; return somReal; }, () => { carregandoSom = null; return null; });
  return carregandoSom;
}

/** O contexto de áudio da revelação só fecha quando ninguém precisa dele (depois do fade de saída do ambiente). */
function agendarFechamentoDoSom(): void {
  window.clearTimeout(fechamentoDoSom);
  fechamentoDoSom = window.setTimeout(() => { if (!ambienteQuer && !abertoNaAbertura) somReal?.parar(); }, 1700);
}

/** O ambiente da carta única ("nuvens passando", a cama da Mumu brilhante) enquanto ela está à mostra: sobe em 4 s e sai em 1,2 s. Idempotente. */
export function ambienteDaCarta(quer: boolean): void {
  if (quer === ambienteQuer) return;
  ambienteQuer = quer;
  if (quer) {
    window.clearTimeout(fechamentoDoSom);
    void carregarSom().then((s) => { if (s !== null && ambienteQuer) { s.ambiente(0.2); s.buracoNegro?.(0.2); } }); // o buraco negro nasce e sai junto com a cama (mesmos fades, mesma sala), sob ela
  } else if (somReal !== null) {
    somReal.pararAmbiente();
    agendarFechamentoDoSom();
  }
}

/** O app mandou calar o som (a live começou): corta o ambiente da carta, o buraco negro e o que a abertura agendou, sem os fades de saída. Idempotente; o ambiente volta pelo `ambienteDaCarta(true)` quando puder. */
export function cortarSomDaCartaJa(): void {
  ambienteQuer = false;
  window.clearTimeout(fechamentoDoSom);
  somReal?.parar();
}

/** O ponteiro chegando perto do buraco negro (`p`, 0 a 1: veja `proximidadeDoBuracoNegro`). Sem ambiente da carta tocando não há buraco negro e isto não faz nada. */
export function buracoNegroPerto(p: number): void { if (ambienteQuer) somReal?.buracoNegroPerto?.(p); }

/** Outro som da carta tocou: o buraco negro o "puxa" de leve (0 a 1). Idem: sem ambiente, nada. */
export function buracoNegroPuxa(forca: number): void { if (ambienteQuer && forca > 0) somReal?.buracoNegroPuxa?.(forca); }

/** A abertura vai tocar o som da revelação (música, virada e, na única, o ambiente dela): o ambiente da carta cede a vez. */
export function somDaAberturaComeca(): void {
  ambienteDaCarta(false);
  abertoNaAbertura = true;
  window.clearTimeout(fechamentoDoSom);
}

/** A abertura acabou (ou foi pulada, ou a carta fechou): corta tudo o que ela agendou e libera o áudio. */
export function somDaAberturaAcabou(): void {
  if (!abertoNaAbertura) return;
  abertoNaAbertura = false;
  somReal?.parar();
}

/** Corta o som da abertura já (a pessoa desligou o som, a página escondeu); a animação segue. */
export function silenciarAbertura(): void { if (abertoNaAbertura) somReal?.parar(); }

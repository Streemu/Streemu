// A carta de verdade dentro do bolso da grade (plano 048, F7b): o MESMO motor Costura da ênfase monta cada carta PARADA, uma vez, já com a moldura (tecido, costura, selos e etiqueta) e a arte, e ela é o mesmo objeto
// no bolso, no voo de saída e na ênfase (a ênfase "empresta" este nó para o voo: borda, selos, arte e foil se movem juntos desde o primeiro quadro, e `devolver` o põe de volta no bolso ao guardar).
// Custo: as cartas à vista (IntersectionObserver) e as PRÉ-MONTADAS (`prever`: as da primeira folha, montadas fora da tela com o fichário ainda fechado, no ocioso, para já estarem prontas quando ele abre), até 2 por vez
// (1 no modo leve) com a página livre entre uma rodada e outra, no máximo `max` montadas (a mais antiga fora da vista sai primeiro), cada uma montada uma única vez e guardada por carta (a grade se redesenha à vontade:
// o nó é só movido para o bolso novo). Montada no modo leve do motor (`leve: true`): sem foil, sem laço de quadro, sem WebGL; nada anima. As orelhas ficam de fora (o bolso as cortaria).
// Sem motor, sem item (carta sem insígnia interativa) ou com falha, o bolso fica com a imagem parada de sempre.

import { carregarMotor, montarCarta } from "./carta-motor";
import type { ItemDaCarta } from "./contrato";

export interface BolsosDeMotor {
  /** Registra o bolso (`face`) que mostra a carta `id`: se já há carta montada ela vai para ele; se não, e ele estiver à vista, entra na fila. Pode ser chamada a cada redesenho. */
  ligar(face: HTMLElement, id: string): void;
  /** Pré-monta, fora da tela e na ordem dada (a mais provável de ser clicada primeiro), as cartas que a primeira folha vai mostrar; `largura` é a do bolso em px (a conta da folha). Pode ser chamada de novo com outra lista. */
  prever(ids: readonly string[], largura: number): void;
  /** A carta montada e pronta, para o voo da ênfase (sai do bolso: `devolver` a recoloca). Nulo = não há (ainda). */
  pegar(id: string): HTMLElement | null;
  /** Recoloca no bolso a carta emprestada (ou a guarda até o próximo `ligar`, se o bolso saiu da tela). */
  devolver(id: string, no: HTMLElement): void;
  /** O acabamento da carta mudou (spec 057): a montada sai e monta de novo com o item novo; a emprestada ao voo sai quando voltar. */
  refazer(id: string): void;
  /** A tela saiu: desmonta tudo. */
  encerrar(): void;
}

export interface OpcoesDosBolsos {
  /** O item do motor (do app, com cache da tela). */
  item(id: string): Promise<ItemDaCarta | null>;
  /** Modo leve das cartas: menos cartas montadas ao mesmo tempo. */
  leve(): boolean;
  /** Resolve quando a tela não está no meio de uma transição: só então uma carta monta ou aparece. */
  calma?(): Promise<void>;
  /** Todas as pré-montadas (`prever`) ficaram prontas, ainda na espera fora da tela (`pista`). */
  aoPrever?(pista: HTMLElement): void;
  /** O teto de cartas montadas (padrão 16; 8 no modo leve). */
  max?: number;
}

interface Montada { readonly host: HTMLElement; palco: HTMLElement | null; readonly motor: { destruir(): void }; face: HTMLElement | null; espera: HTMLElement | null; pronta: boolean; emprestada: boolean; t: number; velha?: boolean }

const livre = (): Promise<void> => new Promise((ok) => {
  const w = window as unknown as { requestIdleCallback?: (f: () => void, o?: { timeout: number }) => number };
  if (typeof w.requestIdleCallback === "function") w.requestIdleCallback(() => ok(), { timeout: 120 });
  else setTimeout(ok, 16);
});

/**
 * A folha do motor mora num <link> dentro da sombra da carta. Mover o nó (o empréstimo ao voo da ênfase) o RECARREGA: por um quadro a carta fica sem estilo (um retângulo escuro, sem moldura nem arte) e depois volta: a piscada.
 * Aqui o texto da folha (já carregada, mesma origem) vira uma folha construída adotada pela sombra e o <link> sai: mover o nó não recarrega nada. Falso = não deu (a carta não será emprestada).
 */
function firmarFolha(raiz: ShadowRoot): boolean {
  const link = raiz.querySelector<HTMLLinkElement>("link[rel=stylesheet]");
  if (link === null) return raiz.adoptedStyleSheets.length > 0; // folha inline ou já firmada
  try {
    const regras = link.sheet?.cssRules;
    if (regras === undefined) return false;
    const folha = new CSSStyleSheet();
    folha.replaceSync([...regras].map((r) => r.cssText).join("\n")); // a folha do motor não tem url() nem @font-face: o texto vale em qualquer base
    raiz.adoptedStyleSheets = [...raiz.adoptedStyleSheets, folha];
    link.remove();
    return true;
  } catch { return false; }
}

/** O estilo que entra na sombra do motor: sem orelhas (o bolso as cortaria) e a carta sem o recuo que as acomoda. */
const ESTILO = ".ors, .ore { display: none !important; }";

export function criarBolsosDeMotor(op: OpcoesDosBolsos): BolsosDeMotor {
  const montadas = new Map<string, Montada>();
  const rostos = new Map<string, HTMLElement>(); // o bolso de agora de cada carta
  const idDe = new WeakMap<Element, string>();
  const visiveis = new Set<string>();
  const previstas = new Set<string>(); // as que devem montar mesmo sem bolso à vista (a primeira folha, ainda com o fichário fechado)
  const semItem = new Set<string>(); // sem insígnia interativa ou com falha: fica a imagem parada
  const fila: string[] = [];
  let ativos = 0, encerrado = false, semMotor = false, larguraEspera = 120;
  let pistaDeEspera: HTMLElement | null = null; // onde as pré-montadas esperam (fora da tela)
  const teto = (): number => op.max ?? (op.leve() ? 8 : 16);
  const paralelas = (): number => (op.leve() ? 1 : 2);

  const observador = typeof IntersectionObserver === "function"
    ? new IntersectionObserver((entradas) => {
      for (const e of entradas) {
        const id = idDe.get(e.target);
        if (id === undefined) continue;
        if (e.isIntersecting) { visiveis.add(id); pedir(id); } else visiveis.delete(id);
      }
    }, { rootMargin: "80px" })
    : null;

  function pedir(id: string, frente = false): void {
    if (encerrado || semMotor || montadas.has(id) || semItem.has(id)) return;
    const k = fila.indexOf(id);
    if (k >= 0) { if (!frente) return; fila.splice(k, 1); }
    if (frente) fila.unshift(id); else fila.push(id);
    acordar();
  }

  /** O bolso de agora dessa carta, se está na página e à vista e já tem tamanho. */
  function bolsoDe(id: string): HTMLElement | null {
    const face = rostos.get(id);
    return face !== undefined && face.isConnected && visiveis.has(id) && face.offsetWidth >= 12 ? face : null;
  }

  /** Um lugar fora da tela, com a mesma largura e o mesmo contêiner do bolso (os tamanhos da carta saem dele), para montar com o fichário fechado. */
  function lugarDeEspera(): HTMLElement {
    if (pistaDeEspera === null) {
      pistaDeEspera = document.createElement("div");
      pistaDeEspera.className = "fich-espera";
      pistaDeEspera.setAttribute("aria-hidden", "true");
      document.body.append(pistaDeEspera);
    }
    const lugar = document.createElement("div");
    lugar.className = "fich-espera-bolso";
    lugar.style.width = `${Math.round(larguraEspera)}px`;
    pistaDeEspera.append(lugar);
    return lugar;
  }

  /** Abre vaga: tira a montada mais antiga que não está à vista nem emprestada. Falso = todas valem, não monta mais. */
  function abrirVaga(): boolean {
    if (montadas.size < teto()) return true;
    let alvo: string | null = null, t = Infinity;
    for (const [id, m] of montadas) if (!m.emprestada && !visiveis.has(id) && m.t < t) { alvo = id; t = m.t; }
    if (alvo === null) return false;
    soltar(alvo);
    return true;
  }

  function soltar(id: string): void {
    const m = montadas.get(id);
    if (m === undefined) return;
    montadas.delete(id);
    try { m.motor.destruir(); } catch { /* já saiu */ }
    m.host.remove();
    m.espera?.remove();
    m.face?.classList.remove("tem-motor");
  }

  async function montar(id: string): Promise<void> {
    if (bolsoDe(id) === null && !previstas.has(id)) return;
    const item = await op.item(id).catch(() => null);
    if (encerrado) return;
    if (item === null) { semItem.add(id); return; }
    if (montadas.has(id) || !abrirVaga()) return;
    const bolso = bolsoDe(id);
    if (bolso === null && !previstas.has(id)) return;
    const espera = bolso === null ? lugarDeEspera() : null;
    const alvo = bolso ?? espera!;
    const host = document.createElement("div");
    host.className = "fich-motor";
    alvo.append(host); // o motor mede a largura do hospedeiro ao montar: ele já tem o tamanho do bolso
    const motor = montarCarta(host, item, true);
    if (motor === null) { host.remove(); espera?.remove(); semItem.add(id); return; }
    const m: Montada = { host, palco: null, motor, face: bolso, espera, pronta: false, emprestada: false, t: performance.now() };
    montadas.set(id, m);
    const casa = host.firstElementChild as (HTMLElement & { shadowRoot: ShadowRoot | null }) | null;
    const raiz = casa?.shadowRoot ?? null;
    if (raiz !== null) {
      // folha construída, não <style>: a CSP da casca web bloqueia <style> inline e as orelhas apareciam cortadas pela boca do bolso
      try { const folha = new CSSStyleSheet(); folha.replaceSync(ESTILO); raiz.adoptedStyleSheets = [...raiz.adoptedStyleSheets, folha]; } catch { /* sem folha construída: a carta fica com as orelhas e não é emprestada (firmarFolha também falharia) */ }
      const palco = [...raiz.children].find((n): n is HTMLElement => n instanceof HTMLDivElement);
      if (palco !== undefined) { palco.style.transform = "none"; m.palco = palco; } // sem o recuo das orelhas: a carta ocupa o bolso inteiro
    }
    // aquece escondida (o motor espera a folha, as imagens e o relevo, no máximo 2,5 s) e só então a carta cobre a imagem parada
    void (motor as unknown as { abrir?: (o: { pular: boolean }) => Promise<unknown> }).abrir?.({ pular: true }).catch(() => undefined).then(async () => {
      await op.calma?.();
      if (encerrado || montadas.get(id) !== m) return;
      // o aquecimento do motor desiste da folha em 2,5 s: a carta pesada (muitas camadas) num PC ocupado chegava aqui com o <link> ainda sem `sheet`, `firmarFolha` falhava e a carta NUNCA ficava pronta (sem `tem-motor`, sem empréstimo: o voo saía vazio). Espera a folha chegar, até 6 s
      let firmada = raiz !== null && firmarFolha(raiz);
      for (let n = 0; !firmada && raiz !== null && n < 24; n++) {
        await new Promise<void>((ok) => setTimeout(ok, 250));
        if (encerrado || montadas.get(id) !== m) return;
        firmada = firmarFolha(raiz);
      }
      m.pronta = firmada; // sem folha firmada a carta não é emprestada: mover o nó a deixaria um quadro sem estilo
      if (m.pronta && m.face !== null) m.face.classList.add("tem-motor");
      if (m.espera !== null && pistaDeEspera !== null && [...previstas].every((p) => semItem.has(p) || montadas.get(p)?.pronta === true)) op.aoPrever?.(pistaDeEspera);
    });
  }

  /** Põe a fila para andar: até `paralelas()` trabalhadores, cada um tirando uma carta por vez e deixando a página livre entre uma e outra. */
  function acordar(): void {
    while (!encerrado && !semMotor && ativos < paralelas() && fila.length > 0) {
      ativos++;
      void trabalhar().finally(() => { ativos--; acordar(); });
    }
  }

  let motorPronto: Promise<boolean> | null = null;
  async function trabalhar(): Promise<void> {
    motorPronto ??= carregarMotor();
    if (!(await motorPronto)) { semMotor = true; fila.length = 0; return; } // sem motor: só a imagem parada
    while (!encerrado && fila.length > 0) {
      const id = fila.shift()!;
      if (montadas.has(id) || semItem.has(id)) continue;
      await op.calma?.();
      if (encerrado) return;
      try { await montar(id); } catch { semItem.add(id); }
      await livre();
    }
  }

  return {
    ligar(face, id) {
      if (encerrado) return;
      rostos.set(id, face);
      if (idDe.get(face) !== id) { idDe.set(face, id); observador?.observe(face); }
      const m = montadas.get(id);
      if (m !== undefined) {
        m.t = performance.now();
        if (!m.emprestada && m.host.parentElement !== face) {
          m.face?.classList.remove("tem-motor");
          face.append(m.host);
          m.face = face;
          m.espera?.remove(); m.espera = null;
          if (m.pronta) face.classList.add("tem-motor");
        }
      } else if (observador === null) { visiveis.add(id); pedir(id); }
    },
    prever(ids, largura) {
      if (encerrado) return;
      if (largura > 0) larguraEspera = largura;
      const novas = ids.filter((id) => !montadas.has(id) && !semItem.has(id));
      for (const id of ids) previstas.add(id);
      for (let k = novas.length - 1; k >= 0; k--) pedir(novas[k]!, true); // a primeira da lista (a mais provável de ser clicada) sai primeiro
    },
    pegar(id) {
      const m = montadas.get(id);
      if (m === undefined || !m.pronta || m.emprestada) return null;
      m.emprestada = true;
      if (m.palco !== null) m.palco.style.transform = "translateY(2.5%)"; // o mesmo recuo do motor da ênfase (que acomoda as orelhas): a troca de um pelo outro não pula
      m.face?.classList.remove("tem-motor"); // por baixo, a imagem parada volta a aparecer enquanto a carta voa
      return m.host;
    },
    devolver(id, no) {
      const m = montadas.get(id);
      if (m === undefined || m.host !== no) { no.remove(); return; }
      m.emprestada = false;
      if (m.velha === true) { soltar(id); pedir(id, true); return; }
      if (m.palco !== null) m.palco.style.transform = "none";
      const face = rostos.get(id);
      if (face !== undefined && face.isConnected) { face.append(no); m.face = face; face.classList.add("tem-motor"); }
      else no.remove();
    },
    refazer(id) {
      const m = montadas.get(id);
      semItem.delete(id);
      if (m === undefined) return;
      if (m.emprestada) { m.velha = true; return; }
      soltar(id);
      pedir(id, true);
    },
    encerrar() {
      encerrado = true;
      observador?.disconnect();
      fila.length = 0;
      for (const id of [...montadas.keys()]) soltar(id);
      pistaDeEspera?.remove(); pistaDeEspera = null;
      rostos.clear(); visiveis.clear(); previstas.clear();
    },
  };
}

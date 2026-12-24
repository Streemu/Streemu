// A imagem parada de cada carta do fichário (plano 048, F7b): as camadas da carta (as mesmas que a miniatura do fichário de sempre empilha) viram UMA imagem pequena, feita uma vez, na largura que a tela mostra.
// Por que aqui e não no app: o app só tem as camadas em WebP e o GDI+ não as lê; o navegador as lê, reduz e solta. Uma carta por vez, com a página livre entre uma camada e outra, para o fichário abrir sem engasgar.
// O resultado fica guardado (`data:`, a CSP da casca já o aceita) até a tela sair; trocar o tamanho só refaz o que ficou pequeno demais. A grade nunca anima nem pede quadro: é só <img>.

import { dataSegura } from "./perfil-pecas";

/** A proporção da carta (5 x 7), a mesma do motor. */
export const ALTURA_POR_LARGURA = 7 / 5;

export interface PedidoDeCarta {
  readonly id: string;
  /** Nomes de arquivo das camadas, de baixo para cima; vazio = só a `arte`. */
  readonly camadas: readonly string[];
  /** Uma arte pequena do rosto (inteira, sem cortar) em vez de camadas cheias. */
  readonly solo: boolean;
  /** O rosto em 72 px (`data:`), a reserva quando as camadas não carregam. */
  readonly arte: string | null;
  /** A largura do arquivo (px), da escada de `tamanhoDaCarta`. */
  readonly largura: number;
  /** O acabamento em uso (spec 057): a moldura e o foil mudam, então a imagem guardada não serve para outro. */
  readonly acabamento?: number;
}

export interface FabricaDeCartas {
  /** A imagem pronta (ou nulo se ainda não saiu / não deu). Nunca espera. */
  pronta(pedido: PedidoDeCarta): string | null;
  /** Faz a imagem (uma de cada vez, fila) e avisa quando sair. Pedir de novo o que está na fila não duplica. `urgente` (o bolso que o dedo apertou) passa na frente das miniaturas da grade; `"baixa"` (o palpite do hover) fica atrás de tudo o que não é baixa, até das miniaturas que chegarem depois. */
  pedir(pedido: PedidoDeCarta, urgente?: boolean | "baixa"): void;
  /** Esquece a fila e as imagens (a tela saiu). */
  descartar(): void;
  /** A imagem, esperando a vez na fila se preciso; nulo se não deu ou se foi descartada antes de sair. */
  obter(pedido: PedidoDeCarta, urgente?: boolean | "baixa"): Promise<string | null>;
  /** Solta a imagem deste pedido (a de alta resolução da ênfase, ao fechar): a memória volta. O que ainda espera na fila sai dela sem ser assado. */
  liberar(pedido: PedidoDeCarta): void;
  /** Tira da fila o pedido que ainda não começou (a carta que ninguém mais olha); o que já está sendo assado termina. */
  cancelar(pedido: PedidoDeCarta): void;
}

/** O endereço de uma camada: só `/insignia/<id>/<arquivo>` (servido da memória do app) ou `data:` de imagem; qualquer outra coisa não é pedida. */
export function enderecoDaCamada(id: string, arquivo: string): string | null {
  if (arquivo.startsWith("data:")) return dataSegura(arquivo);
  if (!/^[a-z0-9][a-z0-9._-]{0,47}$/.test(id) || !/^[a-z0-9][a-z0-9._-]{0,63}$/.test(arquivo) || arquivo.includes("..")) return null;
  return `/insignia/${id}/${arquivo}`;
}

function carregar(url: string): Promise<HTMLImageElement> {
  return new Promise((ok, erro) => {
    const img = new Image();
    img.decoding = "async";
    img.onload = () => ok(img);
    img.onerror = () => erro(new Error("imagem"));
    img.src = url;
  });
}

const livre = (): Promise<void> => new Promise((ok) => {
  const w = window as unknown as { requestIdleCallback?: (f: () => void, o?: { timeout: number }) => number };
  if (typeof w.requestIdleCallback === "function") w.requestIdleCallback(() => ok(), { timeout: 250 });
  else setTimeout(ok, 16);
});

/** Desenha a imagem cobrindo a caixa (como `object-fit: cover`). */
function cobrir(g: CanvasRenderingContext2D, img: HTMLImageElement, w: number, h: number): void {
  const k = Math.max(w / img.naturalWidth, h / img.naturalHeight);
  const dw = img.naturalWidth * k, dh = img.naturalHeight * k;
  g.drawImage(img, (w - dw) / 2, (h - dh) / 2, dw, dh);
}

async function assar(p: PedidoDeCarta): Promise<string | null> {
  const w = Math.max(32, Math.round(p.largura)), h = Math.round(w * ALTURA_POR_LARGURA);
  const tela = document.createElement("canvas");
  tela.width = w; tela.height = h;
  const g = tela.getContext("2d");
  if (g === null) return null;
  g.imageSmoothingQuality = "high";
  const urls = (p.solo || p.camadas.length === 0 ? [] : p.camadas).map((a) => enderecoDaCamada(p.id, a)).filter((u): u is string => u !== null);
  if (urls.length > 0) {
    for (const u of urls) {
      const img = await carregar(u);
      await livre(); // a decodificação de uma camada grande não vem junto com a próxima
      cobrir(g, img, w, h);
      img.src = "";
    }
  } else {
    // só o rosto (a carta sem camadas): fundo escuro com a arte inteira no meio, como a miniatura "solo" do fichário de sempre
    const arte = dataSegura(p.arte);
    const rosto = p.solo && p.camadas[0] !== undefined ? enderecoDaCamada(p.id, p.camadas[0]) : null; // o rosto maior do pacote; a arte de 72 px é a reserva
    if (rosto !== null) { try { return await desenharSolo(g, tela, rosto, w, h); } catch { /* cai na arte pequena */ } }
    if (arte === null) return null;
    return await desenharSolo(g, tela, arte, w, h);
  }
  return await codificar(tela);
}

async function desenharSolo(g: CanvasRenderingContext2D, tela: HTMLCanvasElement, url: string, w: number, h: number): Promise<string> {
  const fundo = g.createRadialGradient(w / 2, h * 0.42, 0, w / 2, h * 0.42, h * 0.7);
  fundo.addColorStop(0, "#3d3658");
  fundo.addColorStop(1, "#24203a");
  g.fillStyle = fundo;
  g.fillRect(0, 0, w, h);
  const img = await carregar(url);
  const lado = w * 0.72;
  g.drawImage(img, (w - lado) / 2, (h - lado) / 2, lado, lado);
  return await codificar(tela);
}

/** O navegador que não codifica WebP devolve PNG: serve igual. Pelo `toBlob` a codificação sai da thread da página (o `toDataURL` de uma carta grande parava a tela ~100 ms); o `data:` sai do FileReader, também sem travar. */
async function codificar(tela: HTMLCanvasElement): Promise<string> {
  const blob = await new Promise<Blob | null>((ok) => { try { tela.toBlob(ok, "image/webp", 0.86); } catch { ok(null); } });
  if (blob === null) return tela.toDataURL("image/webp", 0.86);
  return await new Promise<string>((ok, erro) => { const l = new FileReader(); l.onload = () => ok(String(l.result)); l.onerror = () => erro(new Error("leitura")); l.readAsDataURL(blob); });
}

export function criarFabricaDeCartas(aoSair: () => void, calma?: () => Promise<void>): FabricaDeCartas {
  const prontas = new Map<string, string>();
  const naFila = new Set<string>();
  const fila: Array<{ chave: string; pedido: PedidoDeCarta; baixa: boolean }> = [];
  const esperando = new Map<string, Array<(url: string | null) => void>>();
  const descartadas = new Set<string>();
  let rodando = false, encerrada = false;
  const chaveDe = (p: PedidoDeCarta): string => `${p.id}|${p.largura}|${p.solo ? "s" : "c"}|${p.camadas.join(",")}|${p.arte === null ? "" : p.arte.length}|${p.acabamento ?? 0}`;

  /** Tira da fila o que ainda não começou a ser assado (quem esperava recebe nulo); falso = já está assando ou nunca foi pedido. */
  function tirarDaFila(chave: string): boolean {
    const k = fila.findIndex((x) => x.chave === chave);
    if (k < 0) return false;
    fila.splice(k, 1); naFila.delete(chave);
    for (const ok of esperando.get(chave) ?? []) ok(null);
    esperando.delete(chave);
    return true;
  }

  async function rodar(): Promise<void> {
    if (rodando) return;
    rodando = true;
    try {
      while (!encerrada && fila.length > 0) {
        if (calma !== undefined) await calma(); // nada de compor imagem no meio de uma animação da tela
        if (encerrada || fila.length === 0) break;
        const { chave, pedido } = fila.shift()!;
        let feita: string | null = null;
        try {
          const url = await assar(pedido);
          if (url !== null && !encerrada) { if (!descartadas.has(chave)) prontas.set(chave, url); feita = url; }
        } catch { /* camada que não carrega: a carta fica com a arte pequena */ }
        naFila.delete(chave); descartadas.delete(chave);
        for (const ok of esperando.get(chave) ?? []) ok(feita);
        esperando.delete(chave);
        if (!encerrada) aoSair();
        await livre();
      }
    } finally { rodando = false; }
  }

  return {
    pronta(p) { return prontas.get(chaveDe(p)) ?? null; },
    pedir(p, urgente = false) {
      const chave = chaveDe(p);
      if (encerrada || prontas.has(chave)) return;
      const baixa = urgente === "baixa";
      if (naFila.has(chave)) { // pedida de novo antes de sair: volta a valer (e, se urgente, vai para a frente; um pedido normal tira o da baixa prioridade do fundo)
        descartadas.delete(chave);
        const k = fila.findIndex((x) => x.chave === chave);
        if (urgente === true) { if (k >= 0) { const [e] = fila.splice(k, 1); fila.unshift({ ...e!, baixa: false }); } } // sempre sem a marca de baixa: a que já era a primeira e baixa não pode cair atrás das miniaturas
        else if (!baixa && k >= 0 && fila[k]!.baixa) { const [e] = fila.splice(k, 1); const b = fila.findIndex((x) => x.baixa); fila.splice(b < 0 ? fila.length : b, 0, { ...e!, baixa: false }); }
        return;
      }
      naFila.add(chave);
      if (urgente === true) fila.unshift({ chave, pedido: p, baixa: false });
      else if (baixa) fila.push({ chave, pedido: p, baixa: true });
      else { const b = fila.findIndex((x) => x.baixa); fila.splice(b < 0 ? fila.length : b, 0, { chave, pedido: p, baixa: false }); } // antes da primeira de baixa prioridade
      void rodar();
    },
    descartar() {
      encerrada = true; fila.length = 0; naFila.clear(); prontas.clear();
      for (const lista of esperando.values()) for (const ok of lista) ok(null);
      esperando.clear();
    },
    obter(p, urgente = false) {
      const chave = chaveDe(p);
      const feita = prontas.get(chave);
      if (feita !== undefined) return Promise.resolve(feita);
      if (encerrada) return Promise.resolve(null);
      return new Promise((ok) => {
        const lista = esperando.get(chave) ?? [];
        lista.push(ok);
        esperando.set(chave, lista);
        this.pedir(p, urgente);
      });
    },
    liberar(p) {
      const chave = chaveDe(p);
      prontas.delete(chave);
      if (naFila.has(chave) && !tirarDaFila(chave)) descartadas.add(chave); // já assando: quando sair não fica guardada, ninguém a quer mais
    },
    cancelar(p) { tirarDaFila(chaveDe(p)); },
  };
}

// A ponte da interface com o motor (docs/CONTRATO-INTERFACE.md, seções 1 e 2; spec 048, seção 5).
// A tela chama `ponte.chamar("app.iniciar", {...})` e escuta `ponte.aoEvento("app.tema", ...)`; o que carrega a mensagem é o Transporte.
// Hoje só existe o transporte do WebView2 (`window.chrome.webview`). O transporte WebSocket do navegador (spec 045) entra no lugar dele
// sem mudar a tela: fica para a 045.

import { TETO_BYTES, VERSAO_CONTRATO } from "./envelope";
import type { Comandos, Eventos } from "./envelope";

/** O que carrega as mensagens, nos dois sentidos. A mensagem é um objeto (o JSON do envelope); quem implementa o serializa. */
export interface Transporte {
  enviar(mensagem: object): void;
  /** Registra quem recebe o que o motor manda (respostas e eventos). Devolve a função que desfaz o registro. */
  aoReceber(ouvinte: (mensagem: unknown) => void): () => void;
}

/** Erro devolvido pelo motor (`ok: false`), ou da própria ponte (prazo, mensagem grande demais). A tela decide pelo `codigo` e mostra a `frase`. */
export class ErroDaPonte extends Error {
  constructor(readonly codigo: string, readonly frase: string) {
    super(`${codigo}: ${frase}`);
    this.name = "ErroDaPonte";
  }
}

export interface OpcoesDaPonte {
  /** Quanto esperar a resposta de um comando. O motor local responde em milissegundos; o padrão é 10 s. */
  readonly prazoMs?: number;
}

export interface Ponte {
  /** `prazoMsDaChamada`: só para o comando que o app demora a responder (o padrão é o da ponte). */
  chamar<T extends keyof Comandos>(tipo: T, dados: Comandos[T]["entrada"], prazoMsDaChamada?: number): Promise<Comandos[T]["saida"]>;
  /** Escuta um evento do motor. Devolve a função que para de escutar. */
  aoEvento<T extends keyof Eventos>(tipo: T, ouvinte: (dados: Eventos[T]) => void): () => void;
  /** Solta o transporte e rejeita os pedidos que ainda esperam. */
  encerrar(): void;
}

interface Pendente {
  readonly resolver: (dados: never) => void;
  readonly rejeitar: (erro: ErroDaPonte) => void;
  readonly relogio: ReturnType<typeof setTimeout>;
}

const codificador = new TextEncoder();

function ehObjeto(x: unknown): x is Record<string, unknown> {
  return typeof x === "object" && x !== null && !Array.isArray(x);
}

export function criarPonte(transporte: Transporte, opcoes: OpcoesDaPonte = {}): Ponte {
  const prazoMs = opcoes.prazoMs ?? 10_000;
  const pendentes = new Map<string, Pendente>();
  const ouvintes = new Map<string, Set<(dados: never) => void>>();
  let contador = 0;
  let encerrada = false;
  const sufixo = Math.random().toString(36).slice(2, 8);

  const parar = transporte.aoReceber((mensagem) => {
    // mensagem malformada ou de outra coisa: ignora (a ponte nunca lança por causa do que chegou)
    if (!ehObjeto(mensagem) || typeof mensagem["v"] !== "number") return;
    if (typeof mensagem["re"] === "string") {
      const pendente = pendentes.get(mensagem["re"]);
      if (!pendente) return; // resposta sem pedido (ou já vencido): ignora
      pendentes.delete(mensagem["re"]);
      clearTimeout(pendente.relogio);
      if (mensagem["ok"] === true) { pendente.resolver((mensagem["dados"] ?? {}) as never); return; }
      const erro = mensagem["erro"];
      if (mensagem["ok"] === false && ehObjeto(erro) && typeof erro["codigo"] === "string" && typeof erro["frase"] === "string") {
        pendente.rejeitar(new ErroDaPonte(erro["codigo"], erro["frase"]));
      } else {
        pendente.rejeitar(new ErroDaPonte("resposta_invalida", "O app respondeu fora do formato. Reabra o Streemu; se continuar, avise o grupo."));
      }
      return;
    }
    if (typeof mensagem["tipo"] === "string") {
      for (const ouvinte of [...(ouvintes.get(mensagem["tipo"]) ?? [])]) { // cópia: um ouvinte que registra outro no mesmo evento não faz o novo ser visitado agora
        try { ouvinte((mensagem["dados"] ?? {}) as never); } catch { /* um ouvinte com defeito não pode calar os outros */ }
      }
    }
  });

  return {
    chamar<T extends keyof Comandos>(tipo: T, dados: Comandos[T]["entrada"], prazoMsDaChamada?: number): Promise<Comandos[T]["saida"]> {
      const id = `c${++contador}-${sufixo}`;
      if (encerrada) return Promise.reject(new ErroDaPonte("ponte_encerrada", "A ponte com o app foi encerrada e o pedido não foi enviado."));
      const mensagem = { v: VERSAO_CONTRATO, id, tipo, dados };
      let texto: string;
      try { texto = JSON.stringify(mensagem); }
      catch { return Promise.reject(new ErroDaPonte("dados_invalidos", "Os dados do pedido não puderam virar JSON e não foram enviados.")); }
      if (codificador.encode(texto).length > TETO_BYTES) {
        return Promise.reject(new ErroDaPonte("mensagem_grande_demais", "O pedido passou de 1 MiB e não foi enviado. Mande menos dados de uma vez."));
      }
      return new Promise((resolver, rejeitar) => {
        const relogio = setTimeout(() => {
          pendentes.delete(id);
          rejeitar(new ErroDaPonte("sem_resposta", "O app não respondeu a tempo. Tente de novo; se continuar, reabra o Streemu."));
        }, prazoMsDaChamada ?? prazoMs);
        pendentes.set(id, { resolver: resolver as (dados: never) => void, rejeitar, relogio });
        try { transporte.enviar(mensagem); }
        catch (e) {
          pendentes.delete(id);
          clearTimeout(relogio);
          rejeitar(new ErroDaPonte("transporte_falhou", `Não consegui falar com o app (${e instanceof Error ? e.message : "erro"}). Reabra o Streemu.`));
        }
      });
    },

    aoEvento<T extends keyof Eventos>(tipo: T, ouvinte: (dados: Eventos[T]) => void): () => void {
      const lista = ouvintes.get(tipo) ?? new Set<(dados: never) => void>();
      lista.add(ouvinte as (dados: never) => void);
      ouvintes.set(tipo, lista);
      return () => { lista.delete(ouvinte as (dados: never) => void); };
    },

    encerrar(): void {
      encerrada = true;
      parar();
      for (const [id, pendente] of pendentes) {
        clearTimeout(pendente.relogio);
        pendente.rejeitar(new ErroDaPonte("ponte_encerrada", "A ponte com o app foi encerrada antes da resposta."));
        pendentes.delete(id);
      }
      ouvintes.clear();
    },
  };
}

/** O que o WebView2 põe em `window.chrome.webview` (só o que a ponte usa). */
interface WebviewDoApp {
  postMessage(mensagem: unknown): void;
  addEventListener(tipo: "message", ouvinte: (e: { data: unknown }) => void): void;
  removeEventListener(tipo: "message", ouvinte: (e: { data: unknown }) => void): void;
}

/**
 * O transporte do app: o WebView2 entrega à página o que o C# posta (`PostWebMessageAsJson`) como objeto em `e.data`, e o que a página
 * posta (`postMessage(objeto)`) chega ao C# como JSON. Fora do app (`window.chrome.webview` não existe) não há com quem falar: lança.
 */
export function transporteWebview2(): Transporte {
  const webview = (globalThis as { chrome?: { webview?: WebviewDoApp } }).chrome?.webview;
  if (!webview) throw new Error("Esta página não está dentro do app do Streemu (window.chrome.webview não existe).");
  return {
    enviar: (mensagem) => webview.postMessage(mensagem),
    aoReceber(ouvinte) {
      const aoMensagem = (e: { data: unknown }): void => ouvinte(e.data);
      webview.addEventListener("message", aoMensagem);
      return () => webview.removeEventListener("message", aoMensagem);
    },
  };
}

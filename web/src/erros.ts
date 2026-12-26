// Os erros da própria página que vão para a telemetria do app (`erro_web`, docs/TELEMETRIA.md): só o nome do erro e arquivo:linha:coluna, nunca a mensagem, a pilha ou um endereço.
// Cada erro vai uma vez, até o teto; a falha ao relatar é engolida (relatar nunca relata a si mesmo). Do `ErroDaPonte` só vão os códigos que nascem na página (`CODIGOS_DA_PAGINA`); os que
// chegam do app (a resposta de erro) ele mesmo conta, e `ponte_encerrada` é o fim normal da página.

import type { ErroDaPagina } from "./envelope";
import { ErroDaPonte } from "./ponte";

export const TETO_DE_RELATOS = 20;
const CODIGOS_DA_PAGINA: ReadonlySet<string> = new Set(["sem_resposta", "resposta_invalida", "transporte_falhou", "mensagem_grande_demais", "dados_invalidos"]);
const NOME_DE_ERRO = /^[A-Za-z]{0,35}(Error|Exception)$/;

export type ContextoDoErro = ErroDaPagina["contexto"];
export type EnviarRelato = (dados: ErroDaPagina) => Promise<unknown>;
export type Relatar = (erro: unknown, contexto: ContextoDoErro, onde?: string) => void;

/** `.../dist/principal.js:12:34` vira `principal.js:12:34`. Só o nome do arquivo, linha e coluna; o resto nunca sai daqui. */
export function ondeDe(texto: string): string | undefined {
  return /(?:^|[/\s(@])([A-Za-z0-9_-]{1,40}\.m?js):(\d{1,7}):(\d{1,7})(?!\d)/.exec(texto)?.slice(1).join(":");
}

export function criarRelator(enviar: EnviarRelato, teto = TETO_DE_RELATOS): Relatar {
  const vistos = new Set<string>();
  return (erro, contexto, onde) => {
    try {
      const daPonte = erro instanceof ErroDaPonte;
      if (daPonte && !CODIGOS_DA_PAGINA.has(erro.codigo)) return;
      const e = erro as { name?: unknown; stack?: unknown } | null | undefined;
      const nome = daPonte ? erro.codigo : typeof e?.name === "string" && NOME_DE_ERRO.test(e.name) ? e.name : "outro";
      const lugar = daPonte ? undefined : onde ?? (typeof e?.stack === "string" ? ondeDe(e.stack) : undefined);
      // o erro da ponte vai uma vez por código: a mesma falha pode voltar por um `catch` ou como promessa solta
      const chave = daPonte ? `ponte|${nome}` : `${nome}|${lugar ?? ""}|${contexto}`;
      if (vistos.size >= teto || vistos.has(chave)) return;
      vistos.add(chave);
      enviar({ tipo: nome, ...(lugar === undefined ? {} : { onde: lugar }), contexto }).catch(() => {});
    } catch { /* relatar nunca vira outro erro */ }
  };
}

/** O que a `window` tem e o relator usa (os testes passam um de mentira). */
export interface AlvoDeErros {
  addEventListener(tipo: string, ouvinte: (e: never) => void): void;
}

interface EventoDeErro { readonly message?: unknown; readonly error?: unknown; readonly filename?: string; readonly lineno?: number; readonly colno?: number }

let atual: Relatar = () => {};

/** Para os `catch` que indicam defeito. Sem ponte ligada (navegador, testes) não faz nada. */
export const relatar: Relatar = (erro, contexto, onde) => atual(erro, contexto, onde);

export function ligarRelatorDeErros(ponte: { chamar(tipo: "app.erroDaPagina", dados: ErroDaPagina): Promise<unknown> }, alvo: AlvoDeErros = window as unknown as AlvoDeErros): void {
  atual = criarRelator((dados) => ponte.chamar("app.erroDaPagina", dados));
  // sem captura: a falha de um recurso (imagem) não sobe até a window
  alvo.addEventListener("error", (e: EventoDeErro) => {
    if (typeof e.message !== "string") return;
    if (e.error == null && e.message.startsWith("ResizeObserver")) return; // aviso do navegador, não é defeito
    atual(e.error, "inesperado", e.filename ? ondeDe(`${e.filename}:${e.lineno ?? 0}:${e.colno ?? 0}`) : undefined);
  });
  alvo.addEventListener("unhandledrejection", (e: { readonly reason?: unknown }) => atual(e.reason, "promessa"));
}

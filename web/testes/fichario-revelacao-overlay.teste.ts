import assert from "node:assert/strict";
import test from "node:test";
import { abrirRevelacaoNaCasca } from "../src/fichario-revelacao-overlay";

// DOM mínimo: só o que o overlay toca. A página do iframe é simulada por quem chama `ouvir`.
type Fn = (e: unknown) => void;
class No {
  className = ""; textContent = ""; dataset: Record<string, string> = {}; src = ""; removido = false;
  contentWindow = { postMessage: (): void => undefined };
  setAttribute(): void { /* sem efeito */ }
  append(): void { /* sem efeito */ }
  remove(): void { this.removido = true; }
  focus(): void { /* sem efeito */ }
  getBoundingClientRect(): { left: number; top: number } { return { left: 0, top: 0 }; }
}

test("página que trava depois de iniciada: pedirFechar sai sozinho em ~1 s", async () => {
  const g = globalThis as unknown as Record<string, unknown>;
  const ouvintes: Fn[] = [];
  const nos: No[] = [];
  g["document"] = { baseURI: "http://localhost/", createElement: () => { const n = new No(); nos.push(n); return n; } };
  g["window"] = {
    setTimeout: (f: () => void, ms: number) => setTimeout(f, ms), clearTimeout: (t: number) => clearTimeout(t),
    addEventListener: (_t: string, f: Fn) => { ouvintes.push(f); }, removeEventListener: (): void => undefined,
  };
  g["location"] = { origin: "http://localhost" };
  let fechou = 0;
  const pai = new No() as unknown as HTMLElement;
  const ov = abrirRevelacaoNaCasca(pai, { itens: [], leve: true, som: false, aoVista: () => undefined, aoVoar: () => undefined, aoFechar: () => { fechou++; }, aoFalhar: () => undefined });
  const quadro = nos.find((n) => n.contentWindow !== undefined && n.className === "fich-rev-quadro") as No;
  ouvintes[0]?.({ source: quadro.contentWindow, origin: "http://localhost", data: { tipo: "iniciada" } });
  ov.pedirFechar();
  assert.equal(fechou, 0, "espera a página responder");
  await new Promise((r) => setTimeout(r, 1100));
  assert.equal(fechou, 1, "sem resposta, o overlay fecha");
  assert.equal((ov.elemento as unknown as No).removido, true);
});

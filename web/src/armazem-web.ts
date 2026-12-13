// O que o motor web guarda no navegador (CONTRATO 3.8: tema, dicas, avisos e animações são locais; as vistas das Novidades vão por `localStorage`).
// A interface existe para o motor não tocar `localStorage` direto: o teste põe um armazém em memória.

export interface Armazem {
  ler(chave: string): string | null;
  gravar(chave: string, valor: string): void;
}

/** O `localStorage` do navegador. Se ele estiver bloqueado (aba privada, política), guarda só na memória da página: a tela funciona e a escolha não sobrevive ao recarregar. */
export function armazemDoNavegador(): Armazem {
  const memoria = new Map<string, string>();
  return {
    ler(chave: string): string | null {
      try { return localStorage.getItem(chave); } catch { return memoria.get(chave) ?? null; }
    },
    gravar(chave: string, valor: string): void {
      memoria.set(chave, valor);
      try { localStorage.setItem(chave, valor); } catch { /* bloqueado: fica na memória */ }
    },
  };
}

/** Um armazém só na memória (testes e quando não há `localStorage`). */
export function armazemEmMemoria(): Armazem {
  const mapa = new Map<string, string>();
  return { ler: (c) => mapa.get(c) ?? null, gravar: (c, v) => { mapa.set(c, v); } };
}

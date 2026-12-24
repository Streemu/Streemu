// Só o que o web/testes/ usa do node:test e do node:assert, para o `npm run tipos` checar os testes sem trazer o @types/node (a tela roda no navegador:
// os tipos do Node não devem valer nos arquivos de web/src).

declare module "node:test" {
  export default function test(nome: string, corpo: () => void | Promise<void>): void;
}

declare module "node:assert/strict" {
  interface Assert {
    equal(real: unknown, esperado: unknown, mensagem?: string): void;
    deepEqual(real: unknown, esperado: unknown, mensagem?: string): void;
    ok(valor: unknown, mensagem?: string): void;
    rejects(promessa: Promise<unknown>, validar?: (erro: unknown) => boolean): Promise<void>;
  }
  const assert: Assert;
  export default assert;
}
declare module "node:fs" {
  export function readFileSync(caminho: string, codificacao: "utf8"): string;
}

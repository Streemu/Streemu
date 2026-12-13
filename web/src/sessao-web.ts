// A sessão da página no navegador (CONTRATO 5; site/web-sessao.js). O cookie é HttpOnly e a página nunca o vê: ela só pergunta ao Worker do site se está logada.
// Toda chamada leva `X-Streemu-Web: 1` (o Worker recusa sem ele) e nunca guarda credencial: o corpo nunca traz `acesso`, `segredo` nem `codigo`.

export interface GrupoDaConta { readonly [campo: string]: unknown }

export interface EstadoDaSessao {
  readonly logada: boolean;
  readonly conta?: string;
  readonly nome?: string | null;
  readonly grupos?: readonly GrupoDaConta[];
}

/** Falha que o Worker explicou (`erro` e `texto` da resposta) ou falha de rede (`erro: "servidor_indisponivel"`). */
export class ErroDeSessao extends Error {
  constructor(readonly codigo: string, readonly frase: string, readonly status: number) {
    super(`${codigo} (HTTP ${status}): ${frase}`);
  }
}

export type Buscar = (url: string, inicio: RequestInit) => Promise<Response>;

const FRASE_REDE = "Não consegui falar com o servidor. Confira a conexão e tente de novo.";

/** Pedido ao Worker do site com o cabeçalho que ele exige; falha vira `ErroDeSessao`. Ex.: `chamarWeb(buscar, "GET", "/web/estado")`. */
export async function chamarWeb(buscar: Buscar, metodo: "GET" | "POST", caminho: string, corpo?: object): Promise<unknown> {
  const cabecalhos: Record<string, string> = { "x-streemu-web": "1" };
  if (corpo !== undefined) cabecalhos["content-type"] = "application/json";
  let r: Response;
  try {
    r = await buscar(caminho, { method: metodo, headers: cabecalhos, credentials: "same-origin", body: corpo === undefined ? undefined : JSON.stringify(corpo) });
  } catch { throw new ErroDeSessao("servidor_indisponivel", FRASE_REDE, 0); }
  const json = (await r.json().catch(() => ({}))) as { erro?: string; texto?: string };
  if (!r.ok) throw new ErroDeSessao(json.erro ?? "erro_desconhecido", json.texto ?? FRASE_REDE, r.status);
  return json;
}

export interface SessaoWeb {
  /** Nunca falha por estar deslogada: devolve `{ logada: false }`. Só a rede fora do ar vira `ErroDeSessao`. */
  estado(): Promise<EstadoDaSessao>;
  /** Entra com o token do Firebase que a página `/entrar` já obteve; o Worker grava o cookie e devolve só a conta. */
  entrar(token: string, nome?: string): Promise<EstadoDaSessao>;
  sair(): Promise<void>;
}

/** Ex.: `criarSessaoWeb((u, i) => fetch(u, i)).estado()`. */
export function criarSessaoWeb(buscar: Buscar): SessaoWeb {
  return {
    async estado() { return (await chamarWeb(buscar, "GET", "/web/estado")) as EstadoDaSessao; },
    async entrar(token, nome) {
      const r = (await chamarWeb(buscar, "POST", "/web/entrar", nome === undefined ? { token } : { token, nome })) as EstadoDaSessao;
      return { ...r, logada: true };
    },
    async sair() { await chamarWeb(buscar, "POST", "/web/sair", {}); },
  };
}

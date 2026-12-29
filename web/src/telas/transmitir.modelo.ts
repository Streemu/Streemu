// O que o app diz no módulo `transmitir` (CONTRATO-INTERFACE 3.17) e as regras da página que dá para testar sem navegador.

export type ModoDoTransmitir = "preparar" | "trocar" | "minhaLive";

export interface Fonte {
  readonly id: string;
  readonly tipo: "tela" | "janela";
  readonly nome: string;
}

export interface OpcaoDeValor {
  readonly valor: number;
  readonly rotulo: string;
}

export interface Pessoa {
  readonly id: string;
  readonly nome: string;
}

export interface Convidado extends Pessoa {
  readonly convidada: boolean;
}

export interface LiveNoAr {
  readonly jogo: string;
  readonly qualidade: string;
  readonly assistindo: number;
  readonly resumo: string;
  readonly previaAberta: boolean;
  readonly previa: string;
  readonly privada: boolean;
  /** Dá para copiar o link da live agora (spec 059). Quem decide é o app. */
  readonly linkDaLive: boolean;
  readonly quem: readonly (Pessoa & { readonly foto: string | null })[];
  readonly fonte: Fonte | null;
  readonly versao: number;
  readonly convidados: null | { readonly pessoas: readonly Convidado[]; readonly resumo: string; readonly vazio: string };
}

export interface Sugestao {
  readonly titulo: string;
  readonly texto: string;
  readonly aceitar: string;
  readonly recusar: string;
}

export interface EstadoDoTransmitir {
  readonly modo: ModoDoTransmitir;
  readonly titulo: string;
  readonly coluna: boolean;
  readonly ocupado: boolean;
  readonly progresso: string;
  readonly falha: string | null;
  readonly botao: string;
  readonly pedidoDeConvidados: number;
  readonly sugestao: Sugestao | null;
  readonly live: LiveNoAr | null;
  // só na preparação (preparar e trocar)
  readonly podeComecar?: boolean;
  readonly fontes?: {
    readonly carregando: boolean;
    readonly geracao: number;
    readonly vazio: string;
    readonly selecionada: string | null;
    readonly itens: readonly Fonte[];
  };
  readonly opcoes?: {
    readonly altura: number;
    readonly alturas: readonly OpcaoDeValor[];
    readonly fps: number;
    readonly quadros: readonly { readonly valor: number; readonly beta: boolean }[];
    readonly som: number;
    readonly sons: readonly OpcaoDeValor[];
  };
  readonly privacidade?: null | {
    readonly privada: boolean;
    readonly maximo: number;
    readonly frase: string;
    readonly vazio: string;
    readonly amigos: readonly (Pessoa & { readonly marcado: boolean })[];
  };
  readonly avancados?: readonly { readonly id: string; readonly rotulo: string; readonly nota: string; readonly ligado: boolean }[];
}

/** A largura da área (px) a partir da qual há coluna lateral (base.css) e o botão principal vai para o pé dela. */
export const LARGURA_COM_LATERAL = 1180;

/** Acima de quantas pessoas a busca aparece. */
export const BUSCA_A_PARTIR_DE = 6;

const semAcento = (texto: string): string => texto.normalize("NFD").replace(/\p{M}/gu, "").toLowerCase().trim();

export function filtrarPessoas<T extends Pessoa>(pessoas: readonly T[], busca: string): readonly T[] {
  const alvo = semAcento(busca);
  return alvo === "" ? pessoas : pessoas.filter((p) => semAcento(p.nome).includes(alvo));
}

export const inicialDe = (nome: string): string => ([...nome.trim()][0] ?? "?").toUpperCase();

/** A seta num grupo de opções em grade: para onde o foco (e a escolha) vai; `null` = a tecla não é daqui. */
export function proximoNaGrade(indice: number, tecla: string, total: number, colunas: number): number | null {
  if (total <= 0) return null;
  const passo = Math.max(1, colunas);
  switch (tecla) {
    case "ArrowRight": return (indice + 1) % total;
    case "ArrowLeft": return (indice - 1 + total) % total;
    case "ArrowDown": return indice + passo < total ? indice + passo : indice;
    case "ArrowUp": return indice - passo >= 0 ? indice - passo : indice;
    case "Home": return 0;
    case "End": return total - 1;
    default: return null;
  }
}

export interface Miniatura {
  readonly id: string;
  readonly versao: number;
  readonly imagem: string | null;
}

export interface Carregador {
  /** A fonte está (ou deixou de estar) na área visível. */
  visivel(id: string, visivel: boolean): void;
  /** A versão que o app quer à vista; maior que a mostrada pede de novo (só as visíveis). */
  querer(id: string, versao: number): void;
  esquecer(id: string): void;
  limpar(): void;
}

/** A mesma regra da tela do app: só as fontes à vista são capturadas, uma por vez por fonte, e de novo só quando a versão sobe. */
export function criarCarregador(pedir: (id: string, versao: number) => Promise<Miniatura>, aplicar: (id: string, imagem: string | null) => void): Carregador {
  interface Item { visivel: boolean; querida: number; mostrada: number; emVoo: boolean }
  const itens = new Map<string, Item>();
  const de = (id: string): Item => {
    let item = itens.get(id);
    if (item === undefined) itens.set(id, (item = { visivel: false, querida: 0, mostrada: 0, emVoo: false }));
    return item;
  };
  const tentar = (id: string, item: Item): void => {
    if (!item.visivel || item.emVoo || item.querida <= item.mostrada) return;
    item.emVoo = true;
    const versao = item.querida;
    void pedir(id, versao).then(
      (m) => { if (itens.get(id) === item) { item.mostrada = Math.max(versao, m.versao); aplicar(id, m.imagem); } },
      () => { if (itens.get(id) === item) item.mostrada = versao; }, // recusa (a janela fechou): não insiste até a próxima versão
    ).finally(() => { item.emVoo = false; if (itens.get(id) === item) tentar(id, item); });
  };
  return {
    visivel(id, visivel) { const item = de(id); item.visivel = visivel; tentar(id, item); },
    querer(id, versao) { const item = de(id); item.querida = versao; tentar(id, item); },
    esquecer(id) { itens.delete(id); },
    limpar() { itens.clear(); },
  };
}

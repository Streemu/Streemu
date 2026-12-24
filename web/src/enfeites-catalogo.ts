// O catálogo dos enfeites do Ateliê na página (spec 057, seção 4): o NOME que a pessoa lê e o conjunto de cada um. Os ids são os de relay/enfeites.js (relay/teste-atelie.mjs confere); raridade, preço e
// posse vêm do servidor em `atelie`. O desenho de cada valor mora nos módulos `enfeites-*.ts`/`.css`. Só dados, sem DOM (testável em Node).

export type LugarDeEnfeite = "capa" | "bolso" | "pingente" | "fonte" | "efeito" | "placa";
export type RaridadeDeEnfeite = "comum" | "incomum" | "rara" | "ultrarara" | "unica";

export const LUGARES: readonly LugarDeEnfeite[] = ["capa", "bolso", "pingente", "fonte", "efeito", "placa"];
export const PADRAO: Readonly<Record<LugarDeEnfeite, string>> = { capa: "couro", bolso: "liso", pingente: "metal", fonte: "padrao", efeito: "nenhum", placa: "nenhuma" };

/** `<lugar>-<valor>` -> nome. A ordem é a da tela. */
export const NOMES: Readonly<Record<string, string>> = {
  "capa-couro": "Couro", "capa-tecido": "Tecido", "capa-fosco": "Fosco", "capa-jeans": "Jeans remendado", "capa-cortica": "Mural de cortiça", "capa-matelasse": "Matelassê", "capa-biblioteca": "Biblioteca",
  "capa-vitral": "Vitral", "capa-bosque": "Bosque", "capa-fliperama": "Fliperama", "capa-grimorio": "Grimório", "capa-aurora": "Aurora", "capa-relicario": "Relicário", "capa-horizonte": "Horizonte",
  "bolso-liso": "Liso", "bolso-leitoso": "Leitoso", "bolso-bolinhas": "Bolinhas", "bolso-listras": "Listras", "bolso-costurado": "Costurado", "bolso-glitter": "Glitter", "bolso-folhas": "Folhas",
  "bolso-perola": "Pérola", "bolso-vitral": "Vitral", "bolso-constelacao": "Constelação", "bolso-neon": "Neon", "bolso-prisma": "Prisma", "bolso-horizonte": "Horizonte",
  "pingente-metal": "Metal", "pingente-patinha": "Patinha", "pingente-pipoca": "Pipoca", "pingente-estrela": "Estrela", "pingente-coracao": "Coração", "pingente-cogumelo": "Cogumelo", "pingente-lanterna": "Lanterna",
  "pingente-guizo": "Guizo", "pingente-vitral": "Vitral", "pingente-controle": "Controle", "pingente-lua": "Lua", "pingente-cristal": "Cristal",
  "fonte-padrao": "Padrão", "fonte-livro": "Livro", "fonte-caderno": "Caderno", "fonte-carta": "Carta", "fonte-gibi": "Gibi", "fonte-terminal": "Terminal", "fonte-cartaz": "Cartaz", "fonte-conto": "Conto", "fonte-rabisco": "Rabisco",
  "efeito-nenhum": "Nenhum", "efeito-contorno": "Contorno", "efeito-pop": "Pop", "efeito-costura": "Costura", "efeito-ouro": "Ouro", "efeito-neon": "Neon", "efeito-aurora": "Aurora", "efeito-aovivo": "Ao vivo",
  "efeito-estelar": "Estelar", "efeito-encanto": "Encanto", "efeito-horizonte": "Horizonte",
  "placa-nenhuma": "Nenhuma", "placa-xadrez": "Xadrez", "placa-bolinhas": "Bolinhas", "placa-cozinha": "Cozinha", "placa-noite": "Noite", "placa-bosque": "Bosque", "placa-fogueira": "Fogueira", "placa-vitral": "Vitral",
  "placa-fliperama": "Fliperama", "placa-aurora": "Aurora",
};

export const valorDe = (id: string): string => id.slice(id.indexOf("-") + 1);
export const lugarDe = (id: string): LugarDeEnfeite | null => LUGARES.find((l) => id.startsWith(`${l}-`)) ?? null;
/** O valor é conhecido naquele lugar? (o que vem de fora passa por aqui antes de virar classe CSS) */
export const valorConhecido = (lugar: LugarDeEnfeite, valor: unknown): valor is string => typeof valor === "string" && Object.prototype.hasOwnProperty.call(NOMES, `${lugar}-${valor}`);

/** Peças do mesmo mundo. "Vestir conjunto" usa o que a pessoa já tem; capa, bolso e pingente juntos acendem o brilho de conjunto completo. */
export interface ConjuntoDeEnfeites { readonly id: string; readonly nome: string; readonly pecas: Readonly<Partial<Record<LugarDeEnfeite, string>>> }
export const CONJUNTOS: readonly ConjuntoDeEnfeites[] = [
  { id: "vitral", nome: "Vitral", pecas: { capa: "vitral", bolso: "vitral", pingente: "vitral", placa: "vitral" } },
  { id: "bosque", nome: "Bosque", pecas: { capa: "bosque", bolso: "folhas", pingente: "cogumelo", placa: "bosque", fonte: "conto" } },
  { id: "fliperama", nome: "Fliperama", pecas: { capa: "fliperama", bolso: "neon", pingente: "controle", placa: "fliperama", efeito: "neon", fonte: "terminal" } },
  { id: "grimorio", nome: "Grimório", pecas: { capa: "grimorio", bolso: "constelacao", pingente: "lua", placa: "noite", efeito: "encanto", fonte: "conto" } },
  { id: "aurora", nome: "Aurora", pecas: { capa: "aurora", bolso: "prisma", pingente: "cristal", placa: "aurora", efeito: "aurora" } },
];

/** O conjunto cujas três peças do fichário (capa, bolso e pingente) estão em uso, ou null. */
export function conjuntoCompleto(v: { readonly capa: string; readonly bolso: string; readonly pingente: string }): ConjuntoDeEnfeites | null {
  return CONJUNTOS.find((c) => c.pecas.capa === v.capa && c.pecas.bolso === v.bolso && c.pecas.pingente === v.pingente) ?? null;
}

// ---- o que o servidor manda (chave `atelie` da leitura da própria conta)

export interface ItemDoCatalogo {
  readonly id: string;
  readonly raridade: RaridadeDeEnfeite;
  /** `livre`, `nivel:N`, `acabamentos:N`, `insignia:<id>` ou `sorteio`. */
  readonly ganho: string;
  /** Em retalhos; `null` = não se costura. */
  readonly preco: number | null;
  readonly tem: boolean;
}
/** A escada de uma insígnia (só as que têm acabamento). */
export interface CartaNoAtelie {
  /** Cópias + reforços. */
  readonly passo: number;
  /** O maior acabamento liberado: 0 (original), 1 Especial, 2 Prisma, 3 Estelar. */
  readonly liberado: number;
  readonly emUso: number;
  /** O passo do próximo; `null` = escada completa. */
  readonly proximo: number | null;
  /** O preço de +1 passo, em retalhos; `null` = completa. */
  readonly reforco: number | null;
}
/** O nome enfeitado; campo ausente = padrão. É também o `est` que os amigos recebem em `vis`. */
export interface EstiloDoNome { readonly fonte?: string; readonly efeito?: string; readonly placa?: string }
export interface AtelieDoPerfil {
  readonly retalhos: number;
  readonly catalogo: readonly ItemDoCatalogo[];
  /** Enfeites que chegaram no embrulho e a pessoa ainda não abriu, do mais antigo ao mais novo. */
  readonly novos: readonly string[];
  readonly cartas: Readonly<Record<string, CartaNoAtelie>>;
  readonly nome: EstiloDoNome;
}
export const ACABAMENTOS = ["Original", "Especial", "Prisma", "Estelar"] as const;

export type AcaoDoAtelie =
  | { readonly acao: "costurar"; readonly item: string }
  | { readonly acao: "reforcar"; readonly insignia: string }
  | { readonly acao: "acabamento"; readonly insignia: string; readonly valor: number }
  | { readonly acao: "nome"; readonly fonte: string | null; readonly efeito: string | null; readonly placa: string | null }
  | { readonly acao: "vistos"; readonly itens: readonly string[] };

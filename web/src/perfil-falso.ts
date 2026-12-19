// O Perfil do motor de mentira (spec 048, F7): dados fictícios e ricos para as provas e as fotos no navegador, sem app. Arte de mentira em SVG `data:` (o app manda PNG; a página trata os dois do mesmo jeito).
// A regra de escolha é a do app: só insígnia da conta, moldura só até o nível alcançado, e a que a pessoa escolhe fica até ela trocar.

import type { EscolhaDoPerfil, InsigniaDoPerfil, InsigniaQueFalta, MotorDePerfil, NovaDoPerfil, PessoaDoPerfil, QuemMudou, RespostaFichario, RespostaPerfilProprio, VisualDoFichario } from "./contrato";
import { CORES, TIPOS, normalizarNome, visualConhecido } from "./fichario-visual-modelo";
import { ErroDaPonte } from "./ponte";

const CORES_DA_FAIXA = ["#b87333", "#c4ccd6", "#e6b422", "#a463d6", "#ff6fb5"] as const;

/** A faixa (0 a 4) do nível da moldura (1-4 cobre, 5-8 prata, 9-12 ouro, 13-16 ametista, 17 lendário). */
export function faixaDoNivel(nivel: number): number {
  return Math.min(Math.floor((nivel - 1) / 4), 4);
}

function svg(corpo: string): string {
  return `data:image/svg+xml;utf8,${encodeURIComponent(`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 72 72">${corpo}</svg>`)}`;
}

/** A arte de mentira de uma insígnia: um rosto de gato com o tom do id. */
function arteFalsa(id: string, tom: number): string {
  return svg(
    `<rect width="72" height="72" rx="14" fill="hsl(${tom} 55% 42%)"/><path d="M14 30 L20 10 L32 22 Z M58 30 L52 10 L40 22 Z" fill="hsl(${tom} 55% 30%)"/>` +
    `<ellipse cx="36" cy="40" rx="22" ry="19" fill="hsl(${tom} 60% 62%)"/><circle cx="28" cy="38" r="3" fill="#1b1424"/><circle cx="44" cy="38" r="3" fill="#1b1424"/>` +
    `<path d="M32 47 Q36 51 40 47" stroke="#1b1424" stroke-width="2" fill="none" stroke-linecap="round"/><title>${id}</title>`,
  );
}

/** A moldura de mentira do nível: o anel da faixa com um enfeite a mais por nível dentro da faixa (a de verdade é o PNG do app). */
export function molduraFalsa(nivel: number): string {
  const faixa = faixaDoNivel(nivel);
  const cor = CORES_DA_FAIXA[faixa] ?? "#b87333";
  const n = faixa === 4 ? 4 : ((nivel - 1) % 4) + 1;
  const pontas = Array.from({ length: n }, (_, i) => {
    const a = (-90 + (i - (n - 1) / 2) * 24) * Math.PI / 180;
    return `<circle cx="${(36 + 33 * Math.cos(a)).toFixed(1)}" cy="${(36 + 33 * Math.sin(a)).toFixed(1)}" r="3" fill="${cor}"/>`;
  }).join("");
  return svg(`<circle cx="36" cy="36" r="30.5" fill="none" stroke="${cor}" stroke-width="3"/>${pontas}`);
}

/** `copias`/`desde`/`dica` exercitam o fichário: cópias 3, sem data (`desde: null`), sem dica (`dica: null`). */
interface Dono { id: string; nivel: number; nome: string; raridade: InsigniaDoPerfil["raridade"]; tom: number; copias: number; desde: string | null; dica: string | null }

const CATALOGO: readonly Dono[] = [
  { id: "mumu-convencida", nivel: 7, nome: "Mumu convencida", raridade: "rara", tom: 330, copias: 3, desde: "2026-12-03T15:20:00Z", dica: "Aparece depois de assistir a lives do grupo por uma semana." },
  { id: "mumu-shiny", nivel: 12, nome: "Mumu brilhante", raridade: "unica", tom: 48, copias: 1, desde: "2026-12-08T01:10:00Z", dica: "Só quem estava na sala no dia do primeiro pacote ganha esta." },
  { id: "gato-cozy", nivel: 17, nome: "Gato cozy", raridade: "comum", tom: 20, copias: 1, desde: null, dica: "Vem com a conta nova: é a insígnia de boas-vindas." },
  { id: "lua-pipoca", nivel: 3, nome: "Lua de pipoca", raridade: "incomum", tom: 210, copias: 2, desde: "2026-12-10T22:45:00Z", dica: null },
  { id: "cafe-quente", nivel: 0, nome: "Café quente", raridade: "comum", tom: 28, copias: 1, desde: "2026-12-11T12:00:00Z", dica: "Entre no Streemu cedo, antes das nove da manhã." },
  { id: "estrela-cadente", nivel: 14, nome: "Estrela cadente", raridade: "ultrarara", tom: 270, copias: 1, desde: "2026-12-12T03:30:00Z", dica: "Faça uma live com quatro ou mais pessoas assistindo." },
  { id: "nuvem-fofa", nivel: 5, nome: "Nuvem fofa", raridade: "comum", tom: 190, copias: 1, desde: "2026-12-09T18:05:00Z", dica: "Fique na sala por uma noite inteira." },
];

/** O que ainda falta na conta de mentira: uma com dica, uma sem e uma de texto longo (a página não pode quebrar), e duas especiais (sem nome nem raridade, como o app as manda; uma com dica, outra sem). */
const FALTANDO: readonly InsigniaQueFalta[] = [
  { id: "acampamento", nome: "Acampamento", raridade: "incomum", dica: "Junte três amigos para ver a mesma live." },
  { id: "meia-noite", nome: "Coruja da meia-noite", raridade: "rara", dica: null },
  { id: "maratona", nome: "Maratona de filmes", raridade: "ultrarara", dica: "Termine um filme inteiro no modo cinema com o grupo e, depois, assista a outro no mesmo dia sem sair da sala." },
  { id: "especial-1", dica: null },
  { id: "especial-2", dica: "Dada quando o grupo comemora junto." },
  { id: "especial-3", dica: "Chegue ao nível 5 da conta." }, // as cartas de nível (spec 044, 5.6): bolso sem nome, com o requisito
  { id: "especial-4", dica: "Chegue ao nível 10 da conta." },
  { id: "especial-5", dica: "Chegue ao nível 20 da conta." },
  { id: "especial-6", dica: "Vem no sorteio a cada nível da conta." },
];

/** A ordem que a pessoa já tinha salva: as outras (insígnias novas) vão ao fim, na ordem do catálogo. */
const ORDEM_INICIAL: readonly string[] = ["gato-cozy", "mumu-shiny", "mumu-convencida"];

/** As camadas que a prova serve (o `servir.mjs` lê as duas insígnias do repositório): as outras ficam só com o rosto, como o app faz com quem não tem camadas. */
const CAMADAS_DE_PROVA: Readonly<Record<string, readonly string[]>> = {
  "mumu-convencida": ["fundo.webp", "mumu.webp"],
  "mumu-shiny": ["fundo.webp", "mumu.webp", "frente.webp"], // a lista parada do app: a PRIMEIRA fase (estado A); mumu-b, mini-buraco e fundo-leve só o motor carrega
};

/**
 * Os manifestos reduzidos que a prova entrega ao motor Costura (os de verdade são de `app/Streemu/Insignias/<id>/manifest.json`; aqui só o que a carta em ênfase precisa, para não pôr 10 KB de JSON no pacote).
 * Em prova, `servir.mjs` serve as camadas dessas duas insígnias.
 */
const MANIFESTOS_DE_PROVA: Readonly<Record<string, Readonly<Record<string, unknown>>>> = {
  "mumu-shiny": {
    id: "mumu-shiny", motor: "costura", nome: "Mumu brilhante", raridade: "unica", cor: "#7dffd6", abertura: "buraco-negro",
    // a mecânica do buraco negro (lente WebGL, estado B, mini buraco) como no manifest.json de verdade: sem isto a prova não a exercita
    momento: { tipo: "continua", limiar: 0.35, volta: 3000 },
    lente: { camada: "fundo", centroCamada: "mumu-b", centro: [0.499, 0.578], pico: 0.3, ocioso: 1500, sombra: 0.03, leve: "fundo-leve.webp" },
    escapam: { qtd: 10, cor: "#B9A8F4", alcance: 12, estado: "b" }, tamanho: [1000, 1400], janela: [0.035, 0.085, 0.93, 0.89], layout: "arte-inteira", parallax: 44, insignia: "insignia-128.png", rosto: [0.5, 0.28],
    camadasCostura: [
      { nome: "fundo", arquivo: "fundo.webp", z: -2.6 },
      { nome: "mumu", arquivo: "mumu.webp", z: 0.6, escala: 1, estado: "a", foil: "vies", sai: { acima: true } },
      { nome: "mumu-b", arquivo: "mumu-b.webp", z: 0.6, escala: 1, estado: "b", foil: "vies", sai: { acima: true } },
      { nome: "mini-buraco", arquivo: "mini-buraco.webp", z: 0.6, em: "mumu-b", estado: "b", escala: 0.75, origem: [0.499, 0.578] },
      { nome: "frente", arquivo: "frente.webp", z: 2.6 },
    ],
    camadas: [{ nome: "fundo", arquivo: "fundo.webp", profundidade: -0.9, z: -2.6 }, { nome: "mumu", arquivo: "mumu.webp", profundidade: 0.35, z: 0.6, sai: { acima: true } }, { nome: "frente", arquivo: "frente.webp", profundidade: 0.8, z: 2.6 }],
    mascaras: { foil: "foil.webp" }, foil: { tipo: "textura", arquivo: "foil-estrelas.webp" },
    relevo: { arquivo: "relevo-estrelas.webp", camada: "mumu", intensidade: 0.8, cor: "#e4b764", tile: 0.5, rosto: [0.5, 0.5, 0.3, 0.19, 0.12] },
    acabamento: { fundo: ["moire", { tipo: "textura", arquivo: "foil-estrelas.webp", forca: 0.4 }] },
  },
  "mumu-convencida": {
    id: "mumu-convencida", motor: "costura", nome: "Mumu convencida", raridade: "rara", cor: "#ffd36e", tamanho: [1000, 1400], janela: [0.05, 0.035, 0.9, 0.645], insignia: "insignia-128.png", rosto: [0.5, 0.38],
    camadasCostura: [{ nome: "fundo", arquivo: "fundo.webp", z: -2.6 }, { nome: "mumu", arquivo: "mumu.webp", z: 0.6, escala: 1, sai: { acima: true } }],
    camadas: [{ nome: "fundo", arquivo: "fundo.webp", profundidade: -0.6, z: -2.6 }, { nome: "mumu", arquivo: "mumu.webp", profundidade: 0.05, z: 0.6 }],
  },
};

type CamadasDeProva = Readonly<Record<string, readonly string[]>>;

function insigniaDe(d: Dono, moldura: number | null, todas: CamadasDeProva = CAMADAS_DE_PROVA, arte: string = arteFalsa(d.id, d.tom)): InsigniaDoPerfil {
  const camadas = todas[d.id];
  return { id: d.id, nome: d.nome, raridade: d.raridade, arte, nivel: d.nivel, moldura, dica: d.dica, ...(camadas === undefined ? {} : { carta: { camadas, solo: false } }) };
}

/** O fichário próprio traz também as cópias e a data (o de um amigo não). */
function insigniaPropria(d: Dono, moldura: number | null, todas: CamadasDeProva = CAMADAS_DE_PROVA, arte?: string): InsigniaDoPerfil {
  return { ...insigniaDe(d, moldura, todas, arte), copias: d.copias, desde: d.desde };
}

/**
 * SÓ NA PROVA (`?cartas=todas` no servidor de prova `servir.mjs`, que lê a pasta local das cartas se ela existir; sem ela a lista não chega e a prova segue com os dados de sempre): TODAS as cartas atuais como obtidas, com a arte e o manifesto reais,
 * sem nenhuma bloqueada, para conferir cada uma (transbordo no zoom, moldura, foil). Nada disto entra no app: o app nunca tem `__cartasDeProva`.
 */
interface CartaLocal { readonly id: string; readonly manifest: Record<string, unknown>; readonly arquivos: readonly string[] }
interface ModoCartasTodas { readonly catalogo: readonly Dono[]; readonly manifestos: Readonly<Record<string, Readonly<Record<string, unknown>>>>; readonly camadas: CamadasDeProva }

const semAcento = (t: string): string => t.normalize("NFD").replace(/\p{M}/gu, "");

function cartasDaProva(): ModoCartasTodas | null {
  // a CSP da página não deixa rede (connect-src 'none'): o servidor de prova entrega a lista como um script do mesmo origin (`/prova/cartas.js`, que ele só põe na página com `?cartas=todas` e a pasta local presente)
  const lista = (globalThis as { __cartasDeProva?: readonly CartaLocal[] }).__cartasDeProva;
  if (typeof location === "undefined" || new URLSearchParams(location.search).get("cartas") !== "todas" || !Array.isArray(lista) || lista.length === 0) return null;
  const catalogo: Dono[] = [], manifestos: Record<string, Record<string, unknown>> = {}, camadas: Record<string, readonly string[]> = {};
  const niveis = [7, 12, 3, 5, 9, 2, 14, 1, 6, 10];
  lista.forEach((c, i) => {
    const m = c.manifest;
    const raridade = semAcento(String(m["raridade"] ?? "comum")) as Dono["raridade"];
    const nome = typeof m["nome"] === "string" ? m["nome"] : c.id;
    catalogo.push({ id: c.id, nivel: niveis[i % niveis.length]!, nome, raridade, tom: (i * 47) % 360, copias: 1, desde: "2026-12-10T12:00:00Z", dica: null });
    // as cartas que o catálogo do app ainda não tem estão no formato antigo (sem `motor` nem `z`): a prova as roda no Costura, que é o que o app vai usar, com o z de sempre (fundo atrás, frente na frente)
    const cs = Array.isArray(m["camadas"]) ? (m["camadas"] as Record<string, unknown>[]) : [];
    manifestos[c.id] = { ...m, raridade, motor: "costura", camadas: cs.map((l, k) => ({ ...l, ...(typeof l["z"] === "number" ? {} : { z: k === 0 ? -2.6 : l["nome"] === "frente" ? 2.6 : 0.6 }) })) };
    camadas[c.id] = cs.map((l) => String(l["arquivo"])).filter((a) => a.length > 0 && c.arquivos.includes(a));
  });
  return { catalogo, manifestos, camadas };
}

const AMIGOS: readonly { id: string; apelido: string; online: boolean; insignia: string | null; cor: string | null; nivelConta: number; ids: readonly string[]; niveis: readonly number[]; aoVivo?: boolean; destaque?: readonly string[]; visual?: VisualDoFichario }[] = [
  { id: "c-bbbbbbbbbbbb", apelido: "Lia", online: true, aoVivo: true, insignia: "mumu-shiny", cor: "roxo-degrade", nivelConta: 11, ids: ["mumu-shiny", "estrela-cadente", "gato-cozy"], niveis: [9, 13, 4], destaque: ["estrela-cadente", "mumu-shiny"], visual: { tipo: "tecido", cor: "lavanda", nome: "Cantinho da Lia" } },
  { id: "c-cccccccccccc", apelido: "Teo", online: true, insignia: "mumu-convencida", cor: "lilas", nivelConta: 4, ids: ["mumu-convencida", "lua-pipoca"], niveis: [2, 1] },
  { id: "c-dddddddddddd", apelido: "Duda", online: true, aoVivo: true, insignia: "nuvem-fofa", cor: "dourado-degrade", nivelConta: 16, ids: ["nuvem-fofa", "cafe-quente", "gato-cozy", "estrela-cadente", "lua-pipoca"], niveis: [16, 6, 17, 10, 8] },
  { id: "c-eeeeeeeeeeee", apelido: "Caio", online: false, insignia: "cafe-quente", cor: "preto-branco", nivelConta: 2, ids: ["cafe-quente"], niveis: [1] },
  { id: "c-ffffffffffff", apelido: "Nina", online: false, insignia: null, cor: null, nivelConta: 9, ids: ["lua-pipoca", "nuvem-fofa"], niveis: [5, 3] },
];

const EU = "c-aaaaaaaaaaaa";

/**
 * `?novas=1` e `?novas=3` na página de prova (spec 054): as insígnias novas da conta de mentira. 3 = a carta do nível 5, a do nível 10 e uma do sorteio que a conta já tinha (a repetida). As ids são do catálogo de mentira
 * e continuam em `insignias` (o app esconde as novas até virarem; a prova da coreografia, fatia 3, decide como mostrar).
 */
export function novasDaProva(q: string | null): readonly NovaDoPerfil[] {
  const n = Math.trunc(Number(q ?? 0));
  const todas: readonly NovaDoPerfil[] = [{ id: "nuvem-fofa", origem: "nivel" }, { id: "lua-pipoca", origem: "nivel" }, { id: "mumu-convencida", origem: "sorteio" }];
  return n >= 3 ? todas : n === 2 ? todas.slice(0, 2) : n === 1 ? [{ id: "estrela-cadente", origem: "sorteio" }] : [];
}

/** `?novas=3`: a insígnia do sorteio que a conta já tinha (a repetida). */
const REPETIDAS_DA_PROVA: ReadonlySet<string> = new Set(["mumu-convencida"]);

/** O Perfil de mentira. `escolhaInicial`: a insígnia e as molduras escolhidas de saída (para as fotos). */
export function criarPerfilFalso(escolhaInicial: { insignia?: string | null; molduras?: Readonly<Record<string, number>>; destaque?: readonly string[]; visual?: VisualDoFichario } = {}): MotorDePerfil {
  let catalogo: readonly Dono[] = CATALOGO, faltando: readonly InsigniaQueFalta[] = FALTANDO, manifestos = MANIFESTOS_DE_PROVA, camadas: CamadasDeProva = CAMADAS_DE_PROVA, arteReal = false;
  const arteDe = (d: Dono): string | undefined => (arteReal ? `/insignia/${d.id}/insignia-128.png` : undefined);
  // `?cartas=todas` (só a prova): as cartas reais, todas obtidas
  const todas = cartasDaProva();
  if (todas !== null) { catalogo = todas.catalogo; faltando = []; manifestos = todas.manifestos; camadas = todas.camadas; arteReal = true; }
  let emUso: string | null = escolhaInicial.insignia === undefined ? "mumu-convencida" : escolhaInicial.insignia;
  const molduras = new Map<string, number>(Object.entries(escolhaInicial.molduras ?? { "mumu-shiny": 8 }));
  let ordem: string[] = [...ORDEM_INICIAL];
  let destaque: string[] = [...(escolhaInicial.destaque ?? [])];
  let visualProprio: VisualDoFichario | undefined = visualConhecido(escolhaInicial.visual);
  let novas: readonly NovaDoPerfil[] = novasDaProva(typeof location !== "undefined" ? new URLSearchParams(location.search).get("novas") : null);
  const ouvintes = new Set<(quem: QuemMudou, id?: string, leve?: boolean, som?: boolean) => void>();
  const avisar = (quem: QuemMudou, id?: string): void => { for (const aoMudar of [...ouvintes]) aoMudar(quem, id); };
  // `?leve=1` na página de prova liga o modo leve do app (como a live no ar faria) e `?som=0` o calar (o sino): a tela e a carta o seguem, como pela ponte (o fichário já abre sabendo)
  let leveEscolhido: boolean | null = null; // o botão "leve" do fichário (na prova só dura até recarregar a página)
  const modoDaProva = (): { leve: boolean; som: boolean } => {
    const q = typeof location !== "undefined" ? new URLSearchParams(location.search) : new URLSearchParams();
    return { leve: leveEscolhido ?? q.get("leve") === "1", som: q.get("som") !== "0" };
  };
  const avisarModo = (): { leve: boolean; som: boolean } => { const m = modoDaProva(); for (const aoMudar of [...ouvintes]) aoMudar("leve", undefined, m.leve, m.som); return m; };
  const dono = (id: string): Dono | undefined => catalogo.find((d) => d.id === id);
  // como o app: a insígnia nova (ainda não virada) fica fora da lista até virar; a repetida (a conta já tinha uma cópia) continua nela. A prova da revelação (spec 054, fatia 3) vira as que saíram daqui
  const visiveis = (): readonly Dono[] => catalogo.filter((d) => REPETIDAS_DA_PROVA.has(d.id) || !novas.some((n) => n.id === d.id));
  const novasComDetalhe = (): NovaDoPerfil[] => novas.map((n) => {
    const d = dono(n.id);
    if (d === undefined) return { ...n };
    const i = insigniaDe(d, null, camadas, arteDe(d));
    const m = manifestos[n.id]; // as que têm manifesto de prova viram de verdade na revelação; as outras usam a frente simples com a arte (como o app faz sem insígnia interativa)
    return { ...n, nome: i.nome, raridade: i.raridade, arte: i.arte, nivel: i.nivel, ...(i.carta === undefined ? {} : { carta: i.carta }), ...(m === undefined ? {} : { revelacao: { frase: typeof m["frase"] === "string" ? m["frase"] : "Só quem chegou primeiro tem.", base: `/insignia/${n.id}/`, manifest: m } }) };
  });
  const nivelMostrado = (id: string): number => { const d = dono(id); if (!d) return 0; const m = molduras.get(id); return m === undefined ? d.nivel : Math.min(m, d.nivel); };

  const eu = (): PessoaDoPerfil => ({
    id: EU, apelido: "Mimi", avatar: null, insignia: emUso, cor: "rosa-degrade", nivel: emUso && nivelMostrado(emUso) > 0 ? nivelMostrado(emUso) : null, nivelConta: 7, online: true, eu: true,
  });
  const proprio = (nota?: string): RespostaPerfilProprio => ({
    comConta: true, carregando: false, eu: eu(), fracaoConta: 0.42, total: visiveis().length,
    xp: { nivel: 7, atual: 28, proximo: 72, total: 364, fracao: 28 / 72, texto: "Nível 7 · 28/72 XP" }, // a página de prova mostra o XP como a conta liberada
    insignias: visiveis().map((d) => insigniaDe(d, molduras.get(d.id) ?? null, camadas, arteDe(d))),
    ...(nota === undefined ? {} : { nota, notaDeErro: false }),
    ...(destaque.length > 0 ? { destaque: [...destaque] } : {}),
    ...(visualProprio === undefined ? {} : { visual: visualProprio }),
    ...(novas.length > 0 ? { novas: novasComDetalhe() } : {}),
  });
  const amigo = (a: (typeof AMIGOS)[number]): PessoaDoPerfil => {
    const n = a.insignia ? (a.niveis[a.ids.indexOf(a.insignia)] ?? 0) : 0;
    const d = a.insignia ? dono(a.insignia) : undefined;
    return {
      id: a.id, apelido: a.apelido, avatar: null, insignia: a.insignia, cor: a.cor, nivel: n > 0 ? n : null, nivelConta: a.nivelConta, online: a.online, eu: false, ...(a.aoVivo === true ? { aoVivo: true } : {}),
      ...(d === undefined ? {} : { insigniaNome: d.nome, insigniaArte: arteFalsa(d.id, d.tom) }),
    };
  };

  return {
    async perfilObter() { const modo = avisarModo(); return { ...proprio(), ...modo }; },
    async leveDefinir(leve) { leveEscolhido = leve; avisarModo(); return leve; },
    async perfilEscolher(e: EscolhaDoPerfil) {
     
      if (e.insignia !== undefined) {
        if (e.insignia !== null && !dono(e.insignia)) throw new ErroDaPonte("valor_invalido", "Essa insígnia não está na sua conta. Escolha outra.");
        emUso = e.insignia;
      }
      if (e.molduraDe !== undefined) {
        const d = dono(e.molduraDe);
        if (!d) throw new ErroDaPonte("valor_invalido", "Essa insígnia não está na sua conta. Escolha outra.");
        if (e.moldura === null || e.moldura === undefined) molduras.delete(d.id);
        else if (e.moldura > d.nivel) throw new ErroDaPonte("valor_invalido", "Essa moldura ainda não foi alcançada nessa insígnia. Escolha uma já alcançada.");
        else molduras.set(d.id, e.moldura);
      }
      avisar("eu");
      return proprio("Salvo. Seus amigos já veem assim.");
    },
    async salaMembros() { return [eu(), ...AMIGOS.map(amigo)]; },
    async perfilFichario(id): Promise<RespostaFichario> {
     
      const modo = avisarModo();
      if (id === EU) {
        return {
          ...modo, id, carregando: false, eu: true, emUso, nivelConta: 7, ordem, faltando: faltando,
          insignias: visiveis().map((d) => insigniaPropria(d, molduras.get(d.id) ?? null, camadas, arteDe(d))),
          ...(destaque.length > 0 ? { destaque: [...destaque] } : {}),
          ...(visualProprio === undefined ? {} : { visual: visualProprio }),
          ...(novas.length > 0 ? { novas: novasComDetalhe() } : {}),
        };
      }
      const a = AMIGOS.find((x) => x.id === id);
      if (!a) return { id, carregando: false, erro: "O fichário dessa pessoa não está disponível agora.", insignias: [], emUso: null, nivelConta: null };
      return {
        ...modo, id, carregando: false, emUso: a.insignia, nivelConta: a.nivelConta, ...(a.destaque === undefined ? {} : { destaque: [...a.destaque] }), ...(a.visual === undefined ? {} : { visual: a.visual }),
        insignias: a.ids.map((i, k) => { const d = dono(i); return d ? { ...insigniaDe(d, null, camadas, arteDe(d)), nivel: a.niveis[k] ?? 0 } : null; }).filter((x): x is InsigniaDoPerfil => x !== null),
      };
    },
    async perfilDestacar(nova): Promise<RespostaFichario> {
     
      const conhecidos = new Set(catalogo.map((d) => d.id));
      if (nova.length > 3 || new Set(nova).size !== nova.length || nova.some((i) => !conhecidos.has(i))) throw new ErroDaPonte("valor_invalido", "Essa insígnia não está na sua conta. Escolha outra.");
      destaque = [...nova];
      avisar("eu");
      return {
        id: EU, carregando: false, eu: true, emUso, nivelConta: 7, ordem, faltando: faltando,
        insignias: visiveis().map((d) => insigniaPropria(d, molduras.get(d.id) ?? null, camadas, arteDe(d))),
        ...(destaque.length > 0 ? { destaque: [...destaque] } : {}),
      };
    },
    async insigniasVistas(ids) {
      // como o app: só o que era novo vale; o resto é ignorado
      if (!novas.some((n) => ids.includes(n.id))) return novasComDetalhe();
      novas = novas.filter((n) => !ids.includes(n.id));
      avisar("novas");
      return novasComDetalhe();
    },
    async ficharioVisualDefinir(novo): Promise<RespostaFichario> {
     
      // as mesmas regras do app e do relay: id que existe e nome dentro da regra
      const nome = normalizarNome(novo.nome);
      if ((novo.tipo !== undefined && !TIPOS.some((t) => t.id === novo.tipo)) || (novo.cor !== undefined && !CORES.some((c) => c.id === novo.cor)) || !nome.ok) {
        throw new ErroDaPonte("requisicao_invalida", nome.ok ? "O pedido de personalizar o fichário veio fora do formato. Reabra o Streemu; se continuar, avise o grupo." : nome.motivo);
      }
      visualProprio = visualConhecido({ ...novo, nome: nome.nome ?? undefined });
      avisar("eu");
      return {
        id: EU, carregando: false, eu: true, emUso, nivelConta: 7, ordem, faltando: faltando,
        insignias: visiveis().map((d) => insigniaPropria(d, molduras.get(d.id) ?? null, camadas, arteDe(d))),
        ...(destaque.length > 0 ? { destaque: [...destaque] } : {}),
        ...(visualProprio === undefined ? {} : { visual: visualProprio }),
      };
    },
    async ficharioOrdenar(nova): Promise<RespostaFichario> {
     
      const conhecidos = new Set(catalogo.map((d) => d.id));
      if (new Set(nova).size !== nova.length || nova.some((i) => !conhecidos.has(i))) throw new ErroDaPonte("valor_invalido", "Essa ordem tem uma insígnia que não é da sua conta. Abra o fichário de novo.");
      ordem = [...nova];
      avisar("fichario", EU);
      return {
        id: EU, carregando: false, eu: true, emUso, nivelConta: 7, ordem, faltando: faltando,
        insignias: visiveis().map((d) => insigniaPropria(d, molduras.get(d.id) ?? null, camadas, arteDe(d))),
      };
    },
    async perfilCarta(id, _dono) {
     
      const d = dono(id);
      const m = manifestos[id];
      if (d === undefined || m === undefined) return null; // as outras do motor falso não têm insígnia interativa: ficam com a imagem parada
      const { leve, som } = avisarModo();
      return { id, nome: d.nome, frase: arteReal && typeof m["frase"] === "string" && m["frase"] !== "" ? m["frase"] : id === "mumu-shiny" ? "Rara até entre as estrelas!" : "Só quem chegou primeiro tem. E ela sabe disso.", raridade: arteReal ? d.raridade : id === "mumu-shiny" ? "unica" : "rara", base: `/insignia/${id}/`, manifest: m, leve, som };
    },
    async perfilMolduras() { return Object.fromEntries(Array.from({ length: 17 }, (_, i) => [i + 1, molduraFalsa(i + 1)])); },
    aoMudarPerfil(aoMudar) { ouvintes.add(aoMudar); return () => { ouvintes.delete(aoMudar); }; },
  };
}

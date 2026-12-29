// O palco de mentira (prova no navegador e testes): `?tela=palco&palco=0|1|2|3|4|muitas|abrindo|pausada|consertando|falhou|pequena|previa|telacheia` (a faixa solta: `?tela=palco-controles&palco=telacheia&papel=cheia` ou `&palco=pequena&papel=pequena`); `&sozinha=1` deixa só a segunda live. No lugar do vídeo que o app desenharia, um retângulo só desta prova,
// posto onde o `layout` mandou: é ele que mostra se o encaixe está certo. Não há vídeo nenhum.

import { ErroDaPonte } from "../ponte";
import type { EstadoDaLive, EstadoDoPalcoWeb, LiveDoPalco } from "../telas/palco-modelo";
import type { ModuloFalso } from "./canal";

type Mutavel<T> = { -readonly [K in keyof T]: T[K] extends readonly (infer U)[] ? U[] : T[K] };
export type PalcoFalso = Mutavel<EstadoDoPalcoWeb>;

const NOMES = ["Bruno", "Lia", "Ana", "Duda", "Caio", "Nina"];
const JOGOS = ["Minecraft", "Rocket League", "Stardew Valley", "Hollow Knight", "Valheim", "Celeste"];

export function liveDeExemplo(i: number, estado: EstadoDaLive = "tocando", agora = Date.now()): LiveDoPalco {
  return {
    id: `p${i + 1}`, nome: NOMES[i % NOMES.length]!, jogo: JOGOS[i % JOGOS.length]!, desde: agora - (i + 1) * 7 * 60_000, foto: null, previa: false, estado, frase: null,
    qualidade: estado === "tocando" ? (i === 1 ? { nivel: "alerta", frase: "Sua conexão oscilou agora há pouco." } : { nivel: "boa", frase: "Chegando bem." }) : null,
    volume: 100, mudo: false, quem: NOMES.slice(1, 2 + (i % 4)).map((nome) => ({ nome, foto: null })), proporcao: 16 / 9,
    podeDenunciar: true, podeConsertar: true, pequena: false, cor: i === 1 ? "lilas" : null, anunciada: "1080p 60 FPS", reacoes: i !== 1, reagirNovo: i === 0 && parametro("reacoes") === "nova", linkDaLive: false,
  };
}

const ESTADOS: readonly EstadoDaLive[] = ["abrindo", "pausada", "consertando", "falhou"];

export function palcoDeExemplo(caso: string | null = "2"): PalcoFalso {
  const agora = Date.now();
  // nos casos de estado, a segunda de duas lives é a diferente
  const estado = ESTADOS.find((e) => e === caso);
  const doisNomeados = estado !== undefined || caso === "pequena" || caso === "previa" || caso === "telacheia";
  const n = caso === "muitas" ? 6 : doisNomeados ? 2 : Math.min(4, Math.max(0, Number(caso ?? "2") || 0));
  const lives = Array.from({ length: n }, (_, i) => liveDeExemplo(i, i === 1 && estado !== undefined ? estado : "tocando", agora));
  // a faixa solta mostra a segunda live: nestes dois casos ela aceita reações, para o botão aparecer
  if (caso === "pequena" || caso === "telacheia") lives[1] = { ...lives[1]!, reacoes: true };
  if (caso === "pequena") lives[1] = { ...lives[1]!, pequena: true };
  if (caso === "previa") lives[1] = { ...lives[1]!, nome: "Sua prévia", previa: true, podeDenunciar: false, quem: [], reacoes: false, reagirNovo: false, linkDaLive: true };
  if (typeof location !== "undefined" && new URLSearchParams(location.search).get("sozinha") === "1") lives.splice(0, 1);
  return { lives, telaCheia: caso === "telacheia" ? "p2" : null, somSegueFoco: false, atalhoPequena: "Ctrl+Alt+M", gesto: null, aviso: null, mostrarReacoes: true, animarEmotes: true };
}

function achar(e: PalcoFalso, id: unknown): number {
  const i = e.lives.findIndex((l) => l.id === id);
  if (i < 0) throw new ErroDaPonte("valor_invalido", "Essa live já saiu do palco.");
  return i;
}
function mudar(e: PalcoFalso, id: unknown, o: (l: LiveDoPalco) => Partial<LiveDoPalco>): void {
  const i = achar(e, id);
  e.lives[i] = { ...e.lives[i]!, ...o(e.lives[i]!) };
}

interface Retangulo { readonly id: string; readonly x: number; readonly y: number; readonly w: number; readonly h: number }

/** Os retângulos da prova: sem toque (o clique passa para a página), com o número da peça no canto. */
function desenharVideos(pecas: readonly Retangulo[]): void {
  if (typeof document === "undefined") return; // nos testes não há página
  document.querySelectorAll(".prova-video").forEach((n) => n.remove());
  for (const p of pecas) {
    const no = document.createElement("div");
    no.className = "prova-video";
    no.textContent = `vídeo ${p.id}`;
    Object.assign(no.style, {
      position: "fixed", left: `${p.x}px`, top: `${p.y}px`, width: `${p.w}px`, height: `${p.h}px`, boxSizing: "border-box", pointerEvents: "none", zIndex: "5",
      border: "2px dashed #C09CD0", background: "rgba(98, 43, 156, .45)", color: "#F7EDF8", font: "12px sans-serif", padding: "4px",
    });
    document.body.append(no);
  }
}

const parametro = (nome: string): string | null => (typeof location === "undefined" ? null : new URLSearchParams(location.search).get(nome));
const gestoDeReagir = (e: PalcoFalso, id: string): void => { e.gesto = { n: (e.gesto?.n ?? 0) + 1, id, tipo: "reagir", x: 0, y: 0, alvo: null }; };

export function criarPalcoFalso(estado: () => PalcoFalso = () => palcoDeExemplo(typeof location === "undefined" ? "2" : new URLSearchParams(location.search).get("palco") ?? "2")): ModuloFalso<PalcoFalso> {
  return {
    estado,
    acoes: {
      // `&compondo=1` (só na prova): o campo de reagir da primeira live abre sozinho, para a foto
      layout: (e, d) => {
        desenharVideos(d["pecas"] as readonly Retangulo[]);
        if (parametro("compondo") === "1" && e.gesto === null && e.lives[0] !== undefined) gestoDeReagir(e, e.lives[0].id);
      },
      // `&reacoes=recusa` mostra a frase de recusa com o texto ficando no campo
      reagir: (e, d) => {
        const l = e.lives[achar(e, d["id"])]!;
        if (!l.reacoes || parametro("reacoes") === "recusa") throw new ErroDaPonte("valor_invalido", "Espere um instante.");
      },
      emotes: (e, d) => { achar(e, d["id"]); return { emote: parametro("emote") }; },
      // `&reacoes=nova` mostra a aura do botão Reagir na primeira live
      abriuReagir: (e, d) => mudar(e, d["id"], () => ({ reagirNovo: false })),
      mostrarReacoes: (e, d) => { e.mostrarReacoes = d["ligado"] === true; },
      compor: (e, d) => { achar(e, d["id"]); gestoDeReagir(e, String(d["id"])); },
      volume: (e, d) => mudar(e, d["id"], () => ({ volume: Number(d["valor"]), mudo: false })),
      mudo: (e, d) => mudar(e, d["id"], (l) => ({ mudo: !l.mudo })),
      telaCheia: (e, d) => { achar(e, d["id"]); e.telaCheia = e.telaCheia === d["id"] ? null : String(d["id"]); },
      pequena: (e, d) => mudar(e, d["id"], (l) => ({ pequena: !l.pequena })),
      consertar: (e, d) => mudar(e, d["id"], () => ({ estado: "tocando", frase: null })),
      denunciar: (e, d) => { achar(e, d["id"]); },
      // o link da live (spec 059): copiar e o menu são do app; aqui só se confere que o pedido veio de uma prévia que o mostra
      copiarLink: (e, d) => { if (!e.lives[achar(e, d["id"])]!.linkDaLive) throw new ErroDaPonte("valor_invalido", "O link só existe com a sua live no ar e pública."); },
      opcoesDoLink: (e, d) => { achar(e, d["id"]); },
      parar: (e, d) => { e.lives.splice(achar(e, d["id"]), 1); if (e.telaCheia === d["id"]) e.telaCheia = null; },
      somSegueFoco: (e, d) => { e.somSegueFoco = d["ligado"] === true; },
      imagem: () => ({ imagem: null }),
      tecla: (e, d) => { if (d["tecla"] === "esc") e.telaCheia = null; },
      controles: () => {},
    },
  };
}

export const palcoFalso = criarPalcoFalso();

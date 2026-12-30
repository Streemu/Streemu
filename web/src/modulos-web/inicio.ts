// O módulo `inicio` no navegador (CONTRATO-INTERFACE, "Início"): as lives dos amigos de todos os grupos. Assistir abre a tela do palco, na mesma página.

import { MAXIMO_DE_LIVES, type AlvoDaGrade, type Grade } from "../assistir-grade";
import { PROTO_WEB, recusaPrevia } from "../assistir-web";
import { ErroDaPonte } from "../ponte";
import type { Anfitriao } from "../transmitir-web";
import type { PreferenciasWeb } from "../preferencias-web";
import type { MembroDaSala } from "../sala-web";
import type { EstadoDoInicio, LiveNoInicio, MinhaLive } from "../telas/inicio-modelo";
import { FRASE_SO_NO_APP, type CanalWeb, type ModuloWeb } from "./canal";
import type { ContaESalas } from "./conta-e-salas";
import { visualSeguro } from "./visual";

export const FRASE_LIVE_ACABOU = "Essa transmissão não está mais no ar. Espere a pessoa começar de novo.";
const RENOVAR_TEMPO_MS = 60_000;

/** Há quanto tempo está no ar, como o app escreve (Ui/Web/InicioDaPonte.cs, `TempoNoAr`): "agora", "12 min", "1 h 05 min". `desde` em milissegundos. */
export function tempoNoAr(desde: number, agora: number): string {
  const minutos = Math.floor(Math.max(0, agora - desde) / 60_000);
  if (minutos < 1) return "agora";
  return minutos < 60 ? `${minutos} min` : `${Math.floor(minutos / 60)} h ${String(minutos % 60).padStart(2, "0")} min`;
}

export interface DependenciasDoInicio {
  readonly salas: ContaESalas;
  readonly canal: Pick<CanalWeb, "emitir">;
  readonly grade: Grade;
  /** Abre a tela do palco. */
  readonly irAoPalco: () => void;
  /** Frase quando este navegador não consegue tocar as lives, ou nulo. */
  readonly semSuporte: () => string | null;
  readonly agora: () => number;
  readonly agendar: (acao: () => void, ms: number) => () => void;
  /** A opção local "Animações leves". */
  readonly leve: () => boolean;
  readonly preferencias: (conta: string) => Pick<PreferenciasWeb, "nome">;
  /** A minha transmissão por este navegador. */
  readonly anfitriao: Pick<Anfitriao, "estado" | "encerrar" | "aoMudar">;
  readonly podeTransmitir: () => boolean;
  readonly copiarLinkDaLive: () => Promise<void>;
}

export function criarInicioWeb(deps: DependenciasDoInicio): ModuloWeb & { atualizar(): void } {
  const { salas, canal, grade, agora, agendar } = deps;
  let relogio = false;
  const conta = (): string => (salas.situacao.tipo === "logada" ? salas.situacao.conta : "");

  function aoVivo(): MembroDaSala[] {
    if (salas.situacao.tipo !== "logada") return [];
    const eu = conta();
    return salas.membros().filter((m) => m.ao_vivo && m.id !== eu).sort((a, b) => a.apelido.localeCompare(b.apelido, "pt-BR"));
  }

  const alvoDe = (m: MembroDaSala, nomes: Pick<PreferenciasWeb, "nome">): AlvoDaGrade => ({
    conta: m.id, apelido: nomes.nome(m.id, m.apelido), sala: m.ao_vivo!.sala, proto: m.proto, jogo: typeof m.ao_vivo!.jogo === "string" && m.ao_vivo!.jogo !== "" ? m.ao_vivo!.jogo : "Jogo",
  });

  const abrindo = (fase: string | undefined): boolean => fase === "pedindo" || fase === "conectando" || fase === "reconectando";

  function live(m: MembroDaSala, nomes: Pick<PreferenciasWeb, "nome">): LiveNoInicio {
    const l = m.ao_vivo!;
    const peca = grade.pecas().find((p) => p.conta === m.id);
    return {
      id: m.id, nome: nomes.nome(m.id, m.apelido), cor: visualSeguro(m.vis).cor, avatar: visualSeguro(m.vis).foto,
      jogo: typeof l.jogo === "string" && l.jogo !== "" ? l.jogo : "Jogo",
      qualidade: typeof l.qualidade === "string" ? l.qualidade : "",
      tempo: tempoNoAr(l.desde, agora()),
      assistindo: l.assistindo, vendo: peca?.fase === "assistindo",
      abrindo: abrindo(peca?.fase), podeDesistir: abrindo(peca?.fase),
      miniatura: null, pessoas: [],
    };
  }

  /** O cartão "Sua transmissão", só da live desta página (a do app em outro aparelho não aparece aqui). */
  function minha(): MinhaLive | null {
    const e = deps.anfitriao.estado;
    if (e.tipo !== "noAr") return null;
    return {
      jogo: e.mostra.charAt(0).toUpperCase() + e.mostra.slice(1), qualidade: `${e.qualidade.altura}p ${e.qualidade.fps} FPS`, tempo: tempoNoAr(e.desde, agora()),
      assistindo: e.espectadores.length, previa: false, privada: false, linkDaLive: true,
      semPrevia: true, // a prévia daqui fica na tela Transmitir ("Ajustar")
    };
  }

  function estado(): EstadoDoInicio {
    const nomes = deps.preferencias(conta());
    const aviso = salas.aviso();
    const lives = aoVivo().map((m) => live(m, nomes));
    const meu = minha();
    if (lives.length > 0 || meu !== null) ligarRelogio();
    return {
      sala: salas.situacaoDaSala(), aviso: aviso === null ? null : { texto: aviso, atencao: true }, lives,
      minha: meu, convites: [], assistirTodos: cabemTodas(lives) , palcoCheio: grade.quantas() >= MAXIMO_DE_LIVES, leve: deps.leve(), podeTransmitir: deps.podeTransmitir(),
    };
  }

  /** Mais de uma live que ainda não está aberta, e todas cabem. */
  function cabemTodas(lives: readonly LiveNoInicio[]): boolean {
    const fora = lives.filter((l) => !l.vendo && !l.abrindo).length;
    return lives.length > 1 && fora > 0 && grade.quantas() + fora <= MAXIMO_DE_LIVES;
  }

  /** Pede uma live; a recusa vira a frase que a Início mostra. */
  function abrir(m: MembroDaSala): void {
    const alvo = alvoDe(m, deps.preferencias(conta()));
    const recusa = deps.semSuporte() ?? recusaPrevia(alvo);
    if (recusa !== null) throw new ErroDaPonte((m.proto ?? 0) > PROTO_WEB ? "pagina_velha" : "sem_navegador", recusa);
    const resposta = grade.assistir(alvo);
    if (resposta === "cheio") throw new ErroDaPonte("dado_recusado", `Já são ${MAXIMO_DE_LIVES} lives abertas: feche uma para abrir outra.`);
    if (resposta === "sem_sala") throw new ErroDaPonte("dado_recusado", "Sem conexão com a sala. Espere reconectar e tente de novo.");
  }

  const atualizar = (): void => { if (salas.situacao.tipo === "logada") canal.emitir("inicio", estado()); };

  // o "há N min" envelhece sozinho: só há relógio com alguém ao vivo
  function ligarRelogio(): void {
    if (relogio) return;
    relogio = true;
    agendar(() => { relogio = false; if (aoVivo().length > 0 || minha() !== null) atualizar(); }, RENOVAR_TEMPO_MS);
  }

  salas.aoMudar(atualizar);
  grade.aoMudar(atualizar);
  deps.anfitriao.aoMudar(atualizar);
  const soNoApp = (): never => { throw new ErroDaPonte("indisponivel", FRASE_SO_NO_APP); };

  return {
    atualizar,
    async obter() {
      await salas.carregar();
      return estado();
    },
    acoes: {
      assistir(dados) {
        const m = aoVivo().find((x) => x.id === dados["id"]);
        if (!m) throw new ErroDaPonte("dado_recusado", FRASE_LIVE_ACABOU);
        abrir(m);
        deps.irAoPalco();
      },
      assistirTodos() {
        const lives = aoVivo();
        const abertas = new Set(grade.pecas().filter((p) => p.fase !== "encerrada").map((p) => p.conta));
        let abriu = 0, motivo: unknown = null;
        for (const m of lives.filter((x) => !abertas.has(x.id))) {
          try { abrir(m); abriu += 1; }
          catch (e) { motivo = e; } // uma que não dá (app velho) não impede as outras
        }
        if (abriu === 0 && motivo !== null) throw motivo;
        deps.irAoPalco();
      },
      parar: (dados) => grade.parar(String(dados["id"] ?? "")),
      miniatura: () => ({ versao: null }),
      cliqueIgnorado: () => {},
      encerrar: () => deps.anfitriao.encerrar(),
      copiarLink: () => deps.copiarLinkDaLive(),
      aceitar: soNoApp, recusar: soNoApp, previa: soNoApp,
    },
  };
}

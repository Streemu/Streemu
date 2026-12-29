// A barra do motor falso (navegador de prova e testes): estado fictício, sem app. Serve para ver os itens que só aparecem em certas condições (Sua transmissão, Assistindo (N), selos, seletor de grupo,
// Atualizar) com `?barra=` na casca de prova, e para os testes. Os destinos só ficam registrados em `chamadas`.

import { estadoPadraoDaBarra } from "./barra-modelo";
import type { EstadoDaBarra, MotorDaBarra, RetanguloCss } from "./contrato";

export interface BarraFalsa extends MotorDaBarra {
  /** O que a página pediu, na ordem (para os testes). */
  readonly chamadas: string[];
  /** Onde o cartão disse que estava (o `retangulo` do `barraHover`), na ordem. */
  readonly retangulosDoCartao: RetanguloCss[];
  /** Troca o estado e avisa quem escuta (como o app faria). */
  definir(parte: Partial<EstadoDaBarra>): void;
}

/** `cenario`: `novidade` (o NOVO do Ateliê no item Insígnias, fora da live), `ao-vivo` (a própria live, uma live aberta no palco, selos, seletor de grupo e versão nova) `grupo-longo` (só o filtro com um nome comprido) ou nulo (o estado de sempre). */
export function criarBarraFalsa(cenario: string | null = null, novas: string | null = null): BarraFalsa {
  let estado: EstadoDaBarra = estadoPadraoDaBarra();
  if (cenario === "ao-vivo") {
    estado = {
      ...estado, suaTransmissao: { jogo: "Jogo de teste", espectadores: 2, minhaLiveAberta: false, linkDaLive: true }, assistindo: 2, selos: { arquivos: 3, mumu: true, insignias: 0 }, filtroGrupo: "Todos os grupos",
      avisos: { silenciado: true, texto: "Silenciadas até 15:30", atividadeNova: true }, atualizacao: true, engrenagem: "novidade",
    };
  }
  if (cenario === "novidade") estado = { ...estado, selos: { ...estado.selos, mumu: true } };
  // `?novas=N` (spec 054): N insígnias novas, com selo numérico e o pontinho no avatar; combina com `?barra=ao-vivo` (na live o selo não pisca)
  const quantas = Math.max(0, Math.min(99, Math.trunc(Number(novas ?? 0)) || 0));
  if (quantas > 0) estado = { ...estado, selos: { ...estado.selos, insignias: quantas } };
  if (cenario === "grupo-longo") estado = { ...estado, filtroGrupo: "Galera do campeonato de sexta à noite" }; // só para ver o corte do nome do grupo
  const ouvintes = new Set<(e: EstadoDaBarra) => void>();
  const chamadas: string[] = [];
  const retangulosDoCartao: RetanguloCss[] = [];
  const avisar = (): void => { for (const o of [...ouvintes]) o(estado); };
  return {
    chamadas,
    retangulosDoCartao,
    definir(parte) { estado = { ...estado, ...parte }; avisar(); },
    async barraObter() { return estado; },
    aoMudarBarra(aoMudar) { ouvintes.add(aoMudar); return () => { ouvintes.delete(aoMudar); }; },
    async barraIr(destino, extra) { chamadas.push(`ir:${destino}${extra?.id !== undefined ? `:${extra.id}` : ""}`); },
    async barraRecolher(recolhida) { chamadas.push(`recolher:${recolhida}`); estado = { ...estado, recolhida }; avisar(); },
    async barraHover(aberta, retangulo) {
      if (retangulo !== undefined) { retangulosDoCartao.push(retangulo); return true; } // só diz onde o cartão está: o espaço já foi dado
      chamadas.push(`hover:${aberta}`); estado = { ...estado, cartao: aberta }; avisar(); return true;
    },
    async barraPronta() { chamadas.push("pronta"); },
    async salaAssistir(id, abrir) { chamadas.push(`assistir:${id}:${abrir ? "abrir" : "fechar"}`); },
    async salaConvidar(id) { chamadas.push(`convidar:${id}`); },
    async arquivoEnviar(id) { chamadas.push(`enviar:${id}`); },
  };
}

// A troca de telas da casca: qual está à vista, quem é avisado e quem é desmontado. Sem DOM próprio, para os testes rodarem sem navegador.

import type { AbaDoAtelie } from "../atelie-modelo";
import { relatar } from "../erros";
import type { ContextoDaTela, InstanciaDaTela, TelaWeb } from "./tipos";

export interface TelasDaCasca {
  /** Mostra a tela e esconde as outras; devolve falso se a página não a conhece, e então nada muda. `atelie`: só o fichário o usa. */
  abrir(nome: string, id?: string, atelie?: AbaDoAtelie): Promise<boolean>;
  /** Esconde todas (outra coisa está à vista no mesmo lugar). */
  esconder(): void;
  /**
   * A página saiu de vista (o app foi para uma tela WinForms: `tela.fechada`): solta o que se desmonta, mas não troca o que está à vista. Esconder faria a volta mostrar um quadro vazio
   * até o `tela.aberta` chegar; o app suspende o navegador escondido em 5 s.
   */
  saiuDeVista(): void;
}

export interface TelaMontada {
  readonly nome: string;
  readonly politica: TelaWeb["politica"];
  readonly instancia: InstanciaDaTela;
}

export interface OpcoesDaTroca {
  /** Chamado quando a tela à vista deixa de ser a mesma: é onde as perguntas da tela são canceladas. */
  readonly aoDeixar?: () => void;
}

/**
 * Uma tela com defeito não derruba as outras: `criar` ou `abrir` que lança vira `falhou` no elemento dela, e a abertura seguinte monta a tela de novo, do zero.
 * `vazio` faz o elemento de reserva de quem não conseguiu nem ser criada.
 */
export function instanciaSegura(tela: TelaWeb, ctx: ContextoDaTela, vazio: () => HTMLElement, falhou: (elemento: HTMLElement, erro: unknown) => void): InstanciaDaTela {
  let real: InstanciaDaTela | null = null;
  let reserva: HTMLElement | null = null;
  let quebrada = false;
  const soltar = (qual: InstanciaDaTela | null): void => {
    try { qual?.desmontar?.(); } catch (e) { console.warn(`[casca] a tela ${tela.nome} não saiu limpa`, e); relatar(e, "tela"); }
  };
  try { real = tela.criar(ctx); }
  catch (e) { reserva = vazio(); falhou(reserva, e); }
  return {
    get elemento() { return (real?.elemento ?? reserva)!; },
    async abrir(id, atelie) {
      if (real === null || quebrada) {
        const antigo = (real?.elemento ?? reserva)!;
        soltar(real);
        let nova: InstanciaDaTela;
        try { nova = tela.criar(ctx); }
        catch (e) { falhou(antigo, e); return; }
        nova.elemento.hidden = antigo.hidden;
        antigo.replaceWith(nova.elemento);
        real = nova;
        reserva = null;
        quebrada = false;
      }
      const atual = real;
      try { await atual.abrir(id, atelie); }
      catch (e) { if (real === atual) quebrada = true; falhou(atual.elemento, e); }
    },
    sair() { real?.sair?.(); },
    desmontar() { real?.desmontar?.(); },
  };
}

export function criarTrocaDeTelas(telas: readonly TelaMontada[], { aoDeixar }: OpcoesDaTroca = {}): TelasDaCasca {
  let atual: TelaMontada | null = null;
  const tentar = (tela: TelaMontada, passo: () => void): void => {
    try { passo(); } catch (e) { console.warn(`[casca] a tela ${tela.nome} não saiu limpa`, e); relatar(e, "tela"); } // um erro aqui não pode impedir a troca
  };
  /** Sai a tela atual (se não for a que fica) e desmonta as que pedem isso. */
  const sair = (fica: TelaMontada | null): void => {
    if (atual !== null && atual !== fica) { const saindo = atual; aoDeixar?.(); tentar(saindo, () => saindo.instancia.sair?.()); }
    for (const t of telas) if (t !== fica && t.politica === "desmontar") tentar(t, () => t.instancia.desmontar?.());
  };
  return {
    async abrir(nome, id, atelie) {
      const alvo = telas.find((t) => t.nome === nome);
      if (alvo === undefined) return false;
      sair(alvo);
      atual = alvo;
      for (const t of telas) t.instancia.elemento.hidden = t !== alvo;
      await alvo.instancia.abrir(id, atelie);
      return true;
    },
    esconder() {
      sair(null);
      atual = null;
      for (const t of telas) t.instancia.elemento.hidden = true;
    },
    saiuDeVista() {
      sair(null);
      atual = null;
    },
  };
}

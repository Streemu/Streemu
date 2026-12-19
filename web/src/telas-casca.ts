// As telas da casca que a página já tem (Novidades e Configurações), montadas uma vez e depois só mostradas e escondidas. Antes moravam no principal.ts; a casca da F8a (barra lateral) as usa no
// elemento da direita, e o app continua a usá-las direto na raiz. Sem mudança de comportamento.

import { montarConfiguracoes } from "./config-tela";
import type { Motor } from "./contrato";
import { com, el } from "./dom";
import { criarTelaDoFichario, type TelaDoFichario } from "./fichario-tela";
import { montarNovidades } from "./novidades-tela";
import { criarArmazemDoPerfil, type ArmazemDoPerfil } from "./perfil-estado";
import { ErroDaPonte } from "./ponte";

export function mostrarFalha(raiz: HTMLElement, titulo: string, erro: unknown): void {
  const frase = erro instanceof ErroDaPonte ? erro.frase : "Não consegui falar com o app. Saia e volte para esta tela; se continuar, reabra o Streemu.";
  const aviso = el("p", "pagina-apoio", `Não deu para abrir ${titulo}. ${frase}`);
  aviso.setAttribute("role", "alert");
  raiz.replaceChildren(aviso);
}

export interface TelasDaCasca {
  /** Mostra a tela (`novidades`, `configuracoes` ou `fichario`) e esconde as outras; devolve falso se a página não a conhece (a de teste da casca), e então nada muda. `id`: de quem é o fichário (ausente = a própria pessoa). */
  abrir(nome: string, id?: string): Promise<boolean>;
  /** Esconde todas (outra coisa está à vista no mesmo lugar). Solta o fichário, como ao trocar de tela. */
  esconder(): void;
  /**
   * A página saiu de vista (o app foi para uma tela WinForms: `tela.fechada`): solta o fichário, mas não troca o que está à vista. Esconder as outras faria a volta a elas mostrar um quadro vazio até o
   * `tela.aberta` chegar; elas são leves (sem som, sem laço de quadros) e o app suspende o navegador escondido em 5 s.
   */
  saiuDeVista(): void;
}

export interface OpcoesDasTelasDaCasca {
  /** Com ele o fichário mostra "Voltar" (a casca de prova do navegador); no app a barra lateral é o caminho. */
  readonly aoVoltarDoFichario?: () => void;
}

/**
 * A casca tem três telas na mesma página (F6; o fichário, F2): as Novidades e as Configurações são montadas na primeira vez que a pessoa as abre e depois só se mostram e se escondem (as Novidades
 * se refazem sozinhas por `novidades.aberta`, as Configurações por `tela.aberta`).
 * O fichário é diferente: ele é DESMONTADO a cada saída (outra tela, `esconder`, `saiuDeVista`) e montado de novo na volta. Escondido com `hidden` ele seguia vivo: a ambiência tocando nas outras
 * telas, o laço de quadros e o motor da carta em ênfase (o `requestAnimationFrame` só desacelera com a PÁGINA escondida, não com uma div), as imagens grandes e os atalhos de teclado na `window`.
 * O armazém do perfil fica (um só, criado aqui quando a página não deu um): ele guarda o modo leve e o som que o app já disse, e um armazém novo deixaria o fichário mudo até o próximo aviso.
 * Quais fichários já foram abertos mora no `sessionStorage` (fichario-tela.ts): a volta não repete a capa.
 */
export function montarTelasDaCasca(raiz: HTMLElement, motor: Motor, versaoApp: string, armazemDoPerfil?: ArmazemDoPerfil, opcoes: OpcoesDasTelasDaCasca = {}): TelasDaCasca {
  const novidades = el("div", "pagina");
  const configuracoes = el("div", "config-pagina");
  const fichario = el("div", "fich-pagina");
  novidades.hidden = configuracoes.hidden = fichario.hidden = true;
  raiz.append(novidades, configuracoes, fichario);
  const montadas = new Set<string>();
  let telaDoFichario: TelaDoFichario | null = null;
  let armazemDoFichario: ArmazemDoPerfil | null = armazemDoPerfil ?? null;
  /** Desmonta o fichário (som, laços, motores, imagens, ouvintes) e tira o DOM dele. Idempotente. */
  function soltarFichario(): void {
    const tela = telaDoFichario;
    telaDoFichario = null;
    if (tela !== null) { try { tela.desmontar(); } catch (e) { console.warn("[casca] o fichário não desmontou limpo", e); } } // um erro aqui não pode impedir a troca de tela
    fichario.replaceChildren();
  }
  return {
    async abrir(nome, id) {
      const alvo = nome === "novidades" ? novidades : nome === "configuracoes" ? configuracoes : nome === "fichario" ? fichario : null;
      if (alvo === null) return false;
      if (alvo !== fichario) soltarFichario();
      novidades.hidden = alvo !== novidades;
      configuracoes.hidden = alvo !== configuracoes;
      fichario.hidden = alvo !== fichario;
      if (alvo === fichario) {
        if (motor.perfil === undefined) { fichario.replaceChildren(el("p", "pagina-apoio", "O fichário ainda não está nesta tela. Use o app por enquanto.")); return true; }
        armazemDoFichario ??= criarArmazemDoPerfil(motor.perfil);
        if (telaDoFichario === null) {
          telaDoFichario = criarTelaDoFichario(motor.perfil, { armazem: armazemDoFichario, ...(opcoes.aoVoltarDoFichario === undefined ? {} : { aoVoltar: opcoes.aoVoltarDoFichario }) });
          fichario.replaceChildren(com(telaDoFichario.elemento, { "aria-label": "Fichário" }));
        }
        const tela = telaDoFichario;
        await tela.abrir(id ?? null);
        if (telaDoFichario === tela) tela.elemento.querySelector<HTMLElement>('[data-foco="voltar"]')?.focus(); // saiu durante a leitura: a tela já foi desmontada e o foco não pode ir para ela
        return true;
      }
      if (montadas.has(nome)) return true; // já montada: ela mesma se refaz ao voltar (e tenta de novo se a primeira leitura falhou)
      montadas.add(nome);
      try {
        if (alvo === novidades) await montarNovidades(alvo, motor);
        else await montarConfiguracoes(alvo, motor, versaoApp, armazemDoPerfil);
      } catch (e) { mostrarFalha(alvo, alvo === novidades ? "as Novidades" : "as Configurações", e); } // dentro da página: ao voltar à tela, a nova tentativa desenha por cima do aviso
      return true;
    },
    esconder() { soltarFichario(); novidades.hidden = configuracoes.hidden = fichario.hidden = true; },
    saiuDeVista() { soltarFichario(); },
  };
}

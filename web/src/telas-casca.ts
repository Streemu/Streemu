// As telas da casca que a página já tem (Novidades e Configurações), montadas uma vez e depois só mostradas e escondidas. Antes moravam no principal.ts; a casca da F8a (barra lateral) as usa no
// elemento da direita, e o app continua a usá-las direto na raiz. Sem mudança de comportamento.

import { montarConfiguracoes } from "./config-tela";
import type { Motor } from "./contrato";
import { com, el } from "./dom";
import { criarTelaDoFichario, type TelaDoFichario } from "./fichario-tela";
import { montarNovidades } from "./novidades-tela";
import type { ArmazemDoPerfil } from "./perfil-estado";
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
  /** Esconde todas (outra coisa está à vista no mesmo lugar). */
  esconder(): void;
}

export interface OpcoesDasTelasDaCasca {
  /** Com ele o fichário mostra "Voltar" (a casca de prova do navegador); no app a barra lateral é o caminho. */
  readonly aoVoltarDoFichario?: () => void;
}

/**
 * A casca tem três telas na mesma página (F6; o fichário, F2): cada uma é montada na primeira vez que a pessoa a abre e depois só se mostra e se esconde (as Novidades se refazem sozinhas por
 * `novidades.aberta`, as Configurações por `tela.aberta`; o fichário relê a cada `abrir`, que traz o id).
 */
export function montarTelasDaCasca(raiz: HTMLElement, motor: Motor, versaoApp: string, armazemDoPerfil?: ArmazemDoPerfil, opcoes: OpcoesDasTelasDaCasca = {}): TelasDaCasca {
  const novidades = el("div", "pagina");
  const configuracoes = el("div", "config-pagina");
  const fichario = el("div", "fich-pagina");
  novidades.hidden = configuracoes.hidden = fichario.hidden = true;
  raiz.append(novidades, configuracoes, fichario);
  const montadas = new Set<string>();
  let telaDoFichario: TelaDoFichario | null = null;
  return {
    async abrir(nome, id) {
      const alvo = nome === "novidades" ? novidades : nome === "configuracoes" ? configuracoes : nome === "fichario" ? fichario : null;
      if (alvo === null) return false;
      novidades.hidden = alvo !== novidades;
      configuracoes.hidden = alvo !== configuracoes;
      fichario.hidden = alvo !== fichario;
      if (alvo === fichario) {
        if (motor.perfil === undefined) { fichario.replaceChildren(el("p", "pagina-apoio", "O fichário ainda não está nesta tela. Use o app por enquanto.")); return true; }
        if (telaDoFichario === null) {
          telaDoFichario = criarTelaDoFichario(motor.perfil, { ...(armazemDoPerfil === undefined ? {} : { armazem: armazemDoPerfil }), ...(opcoes.aoVoltarDoFichario === undefined ? {} : { aoVoltar: opcoes.aoVoltarDoFichario }) });
          fichario.replaceChildren(com(telaDoFichario.elemento, { "aria-label": "Fichário" }));
        }
        await telaDoFichario.abrir(id ?? null);
        telaDoFichario.elemento.querySelector<HTMLElement>('[data-foco="voltar"]')?.focus();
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
    esconder() { novidades.hidden = configuracoes.hidden = fichario.hidden = true; },
  };
}

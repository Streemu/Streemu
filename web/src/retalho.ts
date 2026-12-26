// O retalho do cabeçalho na cor da capa do fichário da própria pessoa: uma leitura só do perfil na abertura (nunca com o palco aberto); depois, o que o armazém do perfil ler. Sem capa escolhida, ou se o ícone não se ler nela, vale a ameixa
// do tema (telas.css). A conta é pura (testada em testes/retalho.teste.ts).

import type { MotorDePerfil, VisualDoFichario } from "./contrato";
import { corPorId, type CorDeFichario } from "./fichario-visual-modelo";

/** A cor do ícone do retalho (`--retalho-icone` em telas.css). */
export const ICONE_DO_RETALHO = "#FFFFFF";

const luminancia = (hex: string): number => {
  const canal = (i: number): number => { const v = parseInt(hex.slice(i, i + 2), 16) / 255; return v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; };
  return 0.2126 * canal(1) + 0.7152 * canal(3) + 0.0722 * canal(5);
};

/** O contraste WCAG entre duas cores `#RRGGBB`. */
export function contraste(a: string, b: string): number {
  const [x, y] = [luminancia(a), luminancia(b)];
  return (Math.max(x, y) + 0.05) / (Math.min(x, y) + 0.05);
}

/** Couro e linha do retalho para esta cor de capa; nulo = o padrão (sem escolha, ou o ícone não daria contraste 3:1). */
export function coresDoRetalho(cor: Pick<CorDeFichario, "base" | "claro"> | undefined): { readonly cor: string; readonly linha: string } | null {
  return cor === undefined || contraste(cor.base, ICONE_DO_RETALHO) < 3 ? null : { cor: cor.base, linha: cor.claro };
}

/** Aplica (ou tira) as cores da capa no documento. Sem documento (testes no Node) não faz nada. */
export function aplicarRetalho(visual: VisualDoFichario | null | undefined): void {
  if (typeof document === "undefined") return;
  const estilo = document.documentElement.style;
  const cores = coresDoRetalho(corPorId(visual?.cor));
  if (cores === null) { estilo.removeProperty("--retalho-cor"); estilo.removeProperty("--retalho-linha"); return; }
  estilo.setProperty("--retalho-cor", cores.cor);
  estilo.setProperty("--retalho-linha", cores.linha);
}

/**
 * Veste o retalho sem esperar a tela do Perfil ou o fichário criarem o armazém: chame a cada tela aberta. Lê o perfil que o app já guarda UMA vez, em tempo ocioso (depois do primeiro desenho) e nunca
 * com o palco aberto (fica para a primeira tela que não for ele). Na abertura do app a conta pode ainda estar sendo lida, ou não haver conta entrada, e a resposta vem sem a capa: aí espera um aviso "eu" e lê de novo. Lida a conta,
 * não fica ouvinte: as trocas seguintes chegam pelo armazém do perfil (perfil-estado.ts). Uma falha fica calada: o retalho padrão continua.
 */
export function retalhoNaPrimeiraTela(motor: Pick<MotorDePerfil, "perfilObter" | "aoMudarPerfil">, ocioso: (fazer: () => void) => void = quandoOcioso): (tela: string) => void {
  let lido = false, agendado = false, aberta = "";
  const ler = (): void => {
    agendado = false;
    if (aberta === "palco") return; // o palco abriu antes da folga: a próxima tela agenda de novo
    lido = true;
    void motor.perfilObter().then((p) => {
      aplicarRetalho(p.visual);
      if (!p.carregando && p.comConta) return; // sem conta na abertura: o login chega depois, e o aviso "eu" é quem relê a capa
      const soltar = motor.aoMudarPerfil((quem) => {
        if (quem !== "eu") return;
        soltar();
        lido = false;
        agendar();
      });
    }).catch(() => undefined);
  };
  const agendar = (): void => {
    if (lido || agendado || aberta === "palco") return;
    agendado = true;
    ocioso(ler);
  };
  return (tela) => { aberta = tela; agendar(); };
}

function quandoOcioso(fazer: () => void): void {
  if (typeof requestIdleCallback === "function") requestIdleCallback(fazer, { timeout: 2000 }); else setTimeout(fazer, 200);
}

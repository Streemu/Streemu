// O que o Diagnóstico das Configurações mostra, sem DOM (testável em Node): os textos (copiados da tela WinForms e da spec 018), o resumo por estado, as três escolhas de envio, a linha de cada envio do histórico.
// Os textos obrigatórios da 018 (a frase de privacidade, o aviso de que anônimo não é anonimato completo e a linha da IA) ficam sempre visíveis; o resto que se explica sozinho vai no tooltip, como no resto das Configurações.

import type { AcaoDoDiagnostico, EnvioDoHistorico, EstadoDoDiagnostico, MotivoDoEnvio, ModoDoDiagnostico, RespostaDiagnostico } from "./contrato";

/** O que o app sabe fazer pelos botões (`diag.acao`); tem de ser a mesma lista do app (`DiagnosticoDaPonte.Acoes`). */
export const ACOES: readonly AcaoDoDiagnostico[] = ["marcar", "verEnviado", "sobre", "copiarRelatorio", "abrirPastaLogs"];
/** Os três estados da 018, na ordem da tela (`DiagnosticoDaPonte.Modos`). */
export const MODOS: readonly ModoDoDiagnostico[] = ["ligado", "anonimo", "desligado"];

/** Spec 018: a frase de privacidade da página Diagnóstico (a mesma da tela WinForms). Sempre visível. */
export const FRASE_DE_PRIVACIDADE =
  "Dados do PC e logs para a equipe do Streemu, sem IP ou senhas. Desligado, nenhum log nem dado do PC sai; segue só a contagem de uso, sem guardar quem foi.";
/** Spec 018: o aviso do anônimo. Sempre visível. */
export const AVISO_DO_ANONIMO =
  "Anônimo ajuda a achar bugs sem dizer quem você é (sem seu nome, seu Discord nem o nome dos amigos). Anônimo não é anonimato completo: cruzando os dados, dá para chegar em você.";
/** Spec 018, D31: a linha da IA. Sempre visível. O "Saiba mais" (a política) abre pela tela do app. */
export const LINHA_DA_IA = "A equipe usa ferramentas de IA para ler o diagnóstico, sem o seu nome.";

export const NOTA_DA_SERIE =
  "A série segundo a segundo da live (quadros, sincronia) fica 7 dias só no seu PC. Ela só sobe se você marcar um problema, se o app tiver uma falha grave, se a live tiver um problema que dura vários minutos ou se um amigo da mesma live marcar um problema. O que subiu aparece aqui por 30 dias.";
export const DICA_SO_QUANDO_MARCAR = "Com isto ligado, só a sua marcação sobe a série da live. O diagnóstico em si não desliga.";
export const HISTORICO_VAZIO = "Nada da série da live foi enviado nos últimos 30 dias.";
export const DICA_VER_E_APAGAR = "Para ver o que foi enviado e apagar um envio do servidor, abra pelo app.";

export interface OpcaoDeModo {
  readonly modo: ModoDoDiagnostico;
  readonly rotulo: string;
  /** O que a escolha faz, quando o rótulo não basta: vira tooltip (e texto para o leitor de tela). */
  readonly dica: string;
}

/** As três escolhas de envio, com os rótulos dos interruptores do app ("Enviar diagnóstico", "Enviar diagnóstico anônimo") e o desligado. */
export const OPCOES_DE_MODO: readonly OpcaoDeModo[] = [
  { modo: "ligado", rotulo: "Enviar diagnóstico", dica: "Manda log e dados do PC com o seu nome no app e o id do seu PC, para a equipe achar e consertar bugs." },
  { modo: "anonimo", rotulo: "Enviar diagnóstico anônimo", dica: "Manda log e dados do PC sem o seu nome, o seu Discord nem o nome dos amigos que o Streemu conhece." },
  { modo: "desligado", rotulo: "Não enviar", dica: "Nenhum log nem dado do PC sai. Se você marcar um problema, uma janela mostra o que iria e só envia se você pedir." },
];

export interface ResumoDoDiagnostico {
  readonly titulo: string;
  readonly detalhe: string;
  /** Para a cor e o ícone do resumo: ok (verde), erro (vermelho) ou neutro (cinza). */
  readonly tom: "ok" | "erro" | "neutro";
}

/** O resumo por estado, com os títulos da tela WinForms ("Preparando diagnóstico", "Envio confirmado pelo servidor"). A hora do último contato entra no detalhe do "em dia". */
export function resumoDe(r: Pick<RespostaDiagnostico, "estado" | "ultimoOkUtc">, formatarHora: (iso: string) => string = horaLocal): ResumoDoDiagnostico {
  const e: EstadoDoDiagnostico = r.estado;
  if (e === "ok") {
    const hora = r.ultimoOkUtc !== null ? ` Último contato com o servidor: ${formatarHora(r.ultimoOkUtc)}.` : "";
    return { tom: "ok", titulo: "Diagnóstico em dia", detalhe: `Envio confirmado pelo servidor.${hora}` };
  }
  if (e === "erro") return { tom: "erro", titulo: "Diagnóstico com problema", detalhe: "O último envio não foi confirmado. Nada se perde: fica guardado no PC e o app tenta de novo sozinho. Os detalhes técnicos estão na tela do app." };
  if (e === "desligado") return { tom: "neutro", titulo: "Diagnóstico desligado", detalhe: "Nenhum log nem dado do PC sai. Segue só o essencial: a contagem de uso e de falhas graves, sem guardar quem foi." };
  return { tom: "neutro", titulo: "Preparando diagnóstico", detalhe: "Ainda sem confirmação do servidor. Se você acabou de mudar a escolha, ela vale a partir da próxima abertura." };
}

/** "13:05" no fuso de quem está olhando (o app manda UTC). Texto fora do formato volta vazio: a página nunca mostra o que não entende. */
export function horaLocal(iso: string): string {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return "";
  return `${String(d.getHours()).padStart(2, "0")}:${String(d.getMinutes()).padStart(2, "0")}`;
}

/** "08/12 01:40" no fuso de quem está olhando, como a lista do app ("dd/MM HH:mm"). */
export function dataLocal(iso: string): string {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return "";
  return `${String(d.getDate()).padStart(2, "0")}/${String(d.getMonth() + 1).padStart(2, "0")} ${horaLocal(iso)}`;
}

/** O motivo do envio em português, como a lista do app o escreve. */
export function motivoEmTexto(m: MotivoDoEnvio): string {
  switch (m) {
    case "marcou": return "você marcou um problema";
    case "falhaGrave": return "falha grave do app";
    case "problemaNaLive": return "problema que durou na live";
    case "pedidoDeAmigo": return "um amigo da live marcou um problema";
    default: return "envio da série da live";
  }
}

/** O tamanho como a lista do app ("842 KB", "1,5 MB"). */
export function tamanhoEmTexto(kb: number): string {
  if (kb >= 1024) return `${(Math.round((kb / 1024) * 10) / 10).toString().replace(".", ",")} MB`;
  return `${kb} KB`;
}

/** A linha de um envio: "08/12 01:40 · você marcou um problema · 3 arquivo(s), 842 KB" (com "(anônimo)" depois do motivo). */
export function linhaDoEnvio(e: EnvioDoHistorico): string {
  const anonimo = e.anonimo ? " (anônimo)" : "";
  return `${dataLocal(e.quandoUtc)} · ${motivoEmTexto(e.motivo)}${anonimo} · ${e.arquivos} arquivo(s), ${tamanhoEmTexto(e.kb)}`;
}

/** O rótulo do botão "Marcar problema", com o atalho quando o app o disse. */
export function rotuloDeMarcar(atalho: string | undefined): string {
  return atalho ? `Marcar problema (${atalho})` : "Marcar problema";
}

/** O modo à direita do que a pessoa escolheu com a seta: roving tabindex do grupo de rádio. */
export function modoVizinho(atual: ModoDoDiagnostico, passo: 1 | -1): ModoDoDiagnostico {
  const i = MODOS.indexOf(atual);
  return MODOS[(i + passo + MODOS.length) % MODOS.length] ?? atual;
}

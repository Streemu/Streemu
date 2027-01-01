// Liga a regra do pulso de uso (pulso-de-uso.ts) às lives e às salas do navegador: olha o que está em uso de tempos em tempos e a cada mudança, e manda por UMA sala.
// Só a versão do navegador monta este módulo (navegador.ts): dentro do app do Windows quem manda o pulso é o C# (MainForm.Uso.cs).
// Sem fila nem reenvio, como no app: a sala não confirma o pulso ao cliente, e o que não saiu por falta de conexão se perde.

import type { Grade } from "../assistir-grade";
import { criarPulsoDeUso, type MensagemDeUso, type UsoAgora } from "../pulso-de-uso";
import type { Anfitriao } from "../transmitir-web";
import type { ContaESalas } from "./conta-e-salas";

/** O minuto é o que conta; o passo curto só serve para o bloco sair logo e para o intervalo entre passos ficar dentro do aceito. */
export const PASSO_DO_USO_MS = 5_000;

export interface DependenciasDoUso {
  readonly salas: Pick<ContaESalas, "situacao" | "situacaoDaSala" | "enviarUso" | "aoMudar">;
  readonly grade: Pick<Grade, "pecas" | "aoMudar">;
  readonly anfitriao: Pick<Anfitriao, "estado" | "aoMudar">;
  readonly agora: () => number;
  readonly agendar: (acao: () => void, ms: number) => () => void;
}

export interface UsoWeb {
  /** A página vai fechar ou a pessoa vai sair da conta: chame antes de parar as lives e de fechar as salas. */
  encerrar(): void;
}

export function ligarUsoWeb({ salas, grade, anfitriao, agora, agendar }: DependenciasDoUso): UsoWeb {
  const pulso = criarPulsoDeUso();
  let falhou = false;

  function usoDeAgora(): UsoAgora {
    const minha = anfitriao.estado;
    const vendo = grade.pecas().filter((p) => p.fase === "assistindo").map((p) => p.conta);
    return { transmite: minha.tipo === "noAr" ? minha.espectadores.map((e) => e.conta) : null, assiste: vendo.length > 0 ? vendo : null };
  }

  function dar(como: (agoraMs: number, pronto: boolean, uso: UsoAgora) => MensagemDeUso | null): void {
    try {
      const pronto = salas.situacao.tipo === "logada" && salas.situacaoDaSala().situacao === "ligada";
      const mensagem = como(agora(), pronto, usoDeAgora());
      if (mensagem) salas.enviarUso(mensagem);
    } catch (e) {
      // o uso é um extra: nunca derruba a tela, e é chamado a cada poucos segundos (um aviso só)
      if (!falhou) console.warn("[uso] o pulso de uso falhou", e);
      falhou = true;
    }
  }

  const passo = (): void => dar(pulso.passo);
  const bater = (): void => { agendar(() => { bater(); passo(); }, PASSO_DO_USO_MS); };
  bater();
  // o começo e o fim de uma live são vistos na hora, sem esperar o temporizador
  salas.aoMudar(passo);
  grade.aoMudar(passo);
  anfitriao.aoMudar(passo);
  return { encerrar: () => dar(pulso.encerrar) };
}

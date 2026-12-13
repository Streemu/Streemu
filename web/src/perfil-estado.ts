// O que a tela do Perfil sabe do app, em um lugar só (spec 048, F7): o perfil próprio, a lista da sala e as molduras. A tela e o cartão flutuante leem daqui e se desenham de novo pelo aviso `aoMudar`.
// Sem DOM (testável em Node). Regras: o app é quem decide (a escolha vale na resposta dele); leitura que saiu antes de um estado mais novo não desenha por cima (as leituras se cruzam: o aviso do app,
// a resposta da escolha e a primeira leitura); uma falha da ponte vira a frase dela em `erro`, nunca exceção solta.

import type { EscolhaDoPerfil, MotorDePerfil, PessoaDoPerfil, RespostaFichario, RespostaPerfilProprio } from "./contrato";
import { ErroDaPonte } from "./ponte";

export interface EstadoDoPerfil {
  readonly proprio: RespostaPerfilProprio | null;
  readonly membros: readonly PessoaDoPerfil[];
  /** As molduras de 1 a 17 como `data:`; vazio até a primeira leitura. */
  readonly molduras: Readonly<Record<number, string>>;
  /** A frase da última falha ao falar com o app (vazio = tudo bem). */
  readonly erro: string;
  /** A primeira leitura já terminou (bem ou mal). */
  readonly leu: boolean;
}

export interface ArmazemDoPerfil {
  estado(): EstadoDoPerfil;
  /** Lê tudo de novo (perfil, sala e, na primeira vez, as molduras). Nunca rejeita. */
  recarregar(): Promise<void>;
  /** Pede a escolha ao app. Verdadeiro se valeu; falso com a frase em `erro` (o perfil volta ao que o app tem). */
  escolher(escolha: EscolhaDoPerfil): Promise<boolean>;
  /** O fichário de alguém da sala (a primeira resposta pode vir `carregando`; o aviso `aoFichario` diz quando chega). */
  fichario(id: string): Promise<RespostaFichario>;
  /** Chama `aoMudar` a cada mudança do estado (leitura, escolha, aviso do app). Devolve a função que cancela. */
  aoMudar(aoMudar: () => void): () => void;
  /** Chama `aoChegar` quando o app avisa que o fichário de `id` chegou. */
  aoFichario(aoChegar: (id: string) => void): () => void;
  encerrar(): void;
}

export function frase(erro: unknown): string {
  return erro instanceof ErroDaPonte ? erro.frase : "Não consegui falar com o app. Saia e volte para esta tela; se continuar, reabra o Streemu.";
}

export function criarArmazemDoPerfil(motor: MotorDePerfil): ArmazemDoPerfil {
  let atual: EstadoDoPerfil = { proprio: null, membros: [], molduras: {}, erro: "", leu: false };
  const ouvintes = new Set<() => void>();
  const ouvintesFichario = new Set<(id: string) => void>();
  let saidasEu = 0, aplicadaEu = 0, saidasSala = 0, aplicadaSala = 0;
  let moldurasLidas = false;
  let encerrado = false;

  const mudar = (parte: Partial<EstadoDoPerfil>): void => {
    if (encerrado) return;
    atual = { ...atual, ...parte };
    for (const aoMudar of [...ouvintes]) { try { aoMudar(); } catch { /* um ouvinte com defeito não cala os outros */ } }
  };

  async function lerProprio(): Promise<void> {
    const minha = ++saidasEu;
    try {
      const lido = await motor.perfilObter();
      if (minha >= aplicadaEu) { aplicadaEu = minha; mudar({ proprio: lido, erro: "" }); }
    } catch (e) { if (atual.proprio === null) mudar({ erro: frase(e) }); }
  }

  async function lerMembros(): Promise<void> {
    const minha = ++saidasSala;
    try {
      const lidos = await motor.salaMembros();
      if (minha >= aplicadaSala) { aplicadaSala = minha; mudar({ membros: lidos }); }
    } catch (e) { if (atual.membros.length === 0) mudar({ erro: frase(e) }); }
  }

  async function lerMolduras(): Promise<void> {
    if (moldurasLidas) return;
    try { const molduras = await motor.perfilMolduras(); moldurasLidas = true; mudar({ molduras }); } catch { /* sem moldura a tela mostra só a arte; tenta de novo na próxima leitura */ }
  }

  const parar = motor.aoMudarPerfil((quem, id) => {
    if (quem === "eu") void lerProprio();
    else if (quem === "sala") void lerMembros();
    else if (id !== undefined) for (const aoChegar of [...ouvintesFichario]) { try { aoChegar(id); } catch { /* idem */ } }
  });

  return {
    estado: () => atual,
    async recarregar() {
      await Promise.all([lerProprio(), lerMembros(), lerMolduras()]);
      mudar({ leu: true });
    },
    async escolher(escolha) {
      const minha = ++saidasEu; // a resposta da escolha é um estado novo: a leitura que saiu antes dela não vence
      try {
        const novo = await motor.perfilEscolher(escolha);
        if (minha >= aplicadaEu) { aplicadaEu = minha; mudar({ proprio: novo, erro: "" }); }
        return true;
      } catch (e) {
        const motivo = frase(e);
        await lerProprio(); // volta ao que o app tem (a leitura limpa o erro; a frase entra depois dela)
        mudar({ erro: motivo });
        return false;
      }
    },
    fichario: (id) => motor.perfilFichario(id),
    aoMudar(aoMudar) { ouvintes.add(aoMudar); return () => { ouvintes.delete(aoMudar); }; },
    aoFichario(aoChegar) { ouvintesFichario.add(aoChegar); return () => { ouvintesFichario.delete(aoChegar); }; },
    encerrar() { encerrado = true; parar(); ouvintes.clear(); ouvintesFichario.clear(); },
  };
}

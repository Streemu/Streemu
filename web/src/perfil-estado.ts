// O que a tela do Perfil sabe do app, em um lugar só (spec 048, F7): o perfil próprio, a lista da sala e as molduras. A tela e o cartão flutuante leem daqui e se desenham de novo pelo aviso `aoMudar`.
// Sem DOM (testável em Node). Regras: o app é quem decide (a escolha vale na resposta dele); leitura que saiu antes de um estado mais novo não desenha por cima (as leituras se cruzam: o aviso do app,
// a resposta da escolha e a primeira leitura); uma falha da ponte vira a frase dela em `erro`, nunca exceção solta.

import type { AcaoDoAtelie, AtelieDoPerfil, EscolhaDoPerfil, MotorDePerfil, PessoaDoPerfil, RespostaFichario, RespostaPerfilProprio, VisualDoFichario } from "./contrato";
import { ErroDaPonte } from "./ponte";
import { PADRAO, valorConhecido, type EstiloDoNome } from "./enfeites-catalogo";
import { visualConhecido } from "./fichario-visual-modelo";
import { aplicarRetalho } from "./retalho";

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
  /** Spec 042, 7.8: grava o destaque (até 3 ids; vazio limpa). Vale na hora na tela (o estado já traz o novo) e o app confirma; falso com a frase em `erro` se recusar (o perfil volta ao que o app tem). */
  destacar(insignias: readonly string[]): Promise<boolean>;
  /** Spec 042, 7.9: grava o fichário personalizado (tipo, cor e nome; o pedido troca tudo, campo ausente = padrão). Vale na hora na tela (`estado().proprio.visual` já traz o novo) e o app confirma; falso com a frase em `erro` se recusar (volta ao que o app tem). */
  personalizar(visual: VisualDoFichario): Promise<boolean>;
  /** O Ateliê existe para esta conta agora? (o motor sabe e o app mandou `atelie`) */
  podeAtelie(): boolean;
  /**
   * Spec 057: faz uma ação do Ateliê. Acabamento e nome valem na hora na tela (voltam se o app recusar); costurar, reforçar e vistos esperam o servidor, que é quem decide saldo e posse.
   * Falso com a frase em `erro` se não deu.
   */
  atelie(acao: AcaoDoAtelie): Promise<boolean>;
  /** O fichário de alguém da sala (a primeira resposta pode vir `carregando`; o aviso `aoFichario` diz quando chega). */
  fichario(id: string): Promise<RespostaFichario>;
  /** Chama `aoMudar` a cada mudança do estado (leitura, escolha, aviso do app). Devolve a função que cancela. */
  aoMudar(aoMudar: () => void): () => void;
  /** Chama `aoMudar` quando o app avisa que o modo leve ou o som mudou (live no ar, assistindo, Cinema, jogo em tela cheia, "Animações leves", sino). `som` ausente = o aviso não diz (fica o que já se sabe). */
  aoModoLeve(aoMudar: (leve: boolean, som?: boolean) => void): () => void;
  /** O que o app já disse do modo leve e do som (pela resposta do fichário ou da carta, ou por aviso); `sabido` falso = ainda não disse, e os sons ficam mudos. Vive mais que a tela do fichário. */
  modoDoApp(): { readonly leve: boolean; readonly som: boolean; readonly sabido: boolean; readonly transmitindo: boolean; readonly foco: boolean };
  /** O botão "leve" existe? (o motor sabe gravar a opção; o navegador sem app não) */
  podeDefinirLeve(): boolean;
  /** Liga ou desliga o modo leve das cartas, que só a pessoa muda e o app lembra para sempre. Vale na hora na tela; se o app recusar, volta ao que ele tem. Devolve o valor que ficou. */
  definirLeve(leve: boolean): Promise<boolean>;
  /** Chama `aoFalhar` com o motivo e a próxima ação quando o app não conseguiu gravar o modo leve (o valor já voltou ao que estava). */
  aoFalharOLeve(aoFalhar: (aviso: string) => void): () => void;
  /** Chama `aoChegar` quando o app avisa que o fichário de `id` chegou. */
  aoFichario(aoChegar: (id: string) => void): () => void;
  encerrar(): void;
}

export function frase(erro: unknown): string {
  return erro instanceof ErroDaPonte ? erro.frase : "Não consegui falar com o app. Saia e volte para esta tela; se continuar, reabra o Streemu.";
}

/** O nome sem o que é padrão ou desconhecido (o que o app devolveria). */
function estiloDaAcao(a: Extract<AcaoDoAtelie, { acao: "nome" }>): EstiloDoNome {
  const escolhido = (lugar: "fonte" | "efeito" | "placa"): { [k: string]: string } => { const v = a[lugar]; return valorConhecido(lugar, v) && v !== PADRAO[lugar] ? { [lugar]: v } : {}; };
  return { ...escolhido("fonte"), ...escolhido("efeito"), ...escolhido("placa") };
}

/** O perfil como ficará, para as ações que dá para adiantar; `null` = só o servidor sabe. */
function adiantado(proprio: RespostaPerfilProprio, a: AcaoDoAtelie): RespostaPerfilProprio | null {
  const atelie = proprio.atelie;
  if (atelie === undefined) return null;
  if (a.acao === "nome") {
    const nome = estiloDaAcao(a);
    const { estilo: _antigo, ...eu } = proprio.eu;
    return { ...proprio, eu: Object.keys(nome).length > 0 ? { ...eu, estilo: nome } : eu, atelie: { ...atelie, nome } };
  }
  if (a.acao === "acabamento") {
    const carta = atelie.cartas[a.insignia];
    if (carta === undefined || a.valor < 0 || a.valor > carta.liberado) return null;
    return { ...proprio, atelie: { ...atelie, cartas: { ...atelie.cartas, [a.insignia]: { ...carta, emUso: a.valor } } } };
  }
  return null;
}

/** O perfil com o Ateliê que o app devolveu: o nome do cabeçalho anda junto. */
function comAtelie(proprio: RespostaPerfilProprio, atelie: AtelieDoPerfil): RespostaPerfilProprio {
  const { estilo: _antigo, ...eu } = proprio.eu;
  return { ...proprio, atelie, eu: Object.keys(atelie.nome).length > 0 ? { ...eu, estilo: atelie.nome } : eu };
}

export function criarArmazemDoPerfil(motor: MotorDePerfil): ArmazemDoPerfil {
  let atual: EstadoDoPerfil = { proprio: null, membros: [], molduras: {}, erro: "", leu: false };
  const ouvintes = new Set<() => void>();
  const ouvintesFichario = new Set<(id: string) => void>();
  const ouvintesLeve = new Set<(leve: boolean, som?: boolean) => void>();
  const ouvintesFalhaLeve = new Set<(aviso: string) => void>();
  let sequenciaLeve = 0; // só a última chamada de definirLeve aplica a resposta: um clique duplo não deixa a resposta velha desfazer o novo
  let modo = { leve: false, som: false, sabido: false, transmitindo: false, foco: false };
  let saidasEu = 0, aplicadaEu = 0, saidasSala = 0, aplicadaSala = 0;
  let moldurasLidas = false;
  let encerrado = false;

  const mudar = (parte: Partial<EstadoDoPerfil>): void => {
    if (encerrado) return;
    atual = { ...atual, ...parte };
    if (parte.proprio !== undefined) aplicarRetalho(atual.proprio?.visual);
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

  const parar = motor.aoMudarPerfil((quem, id, leve, som, transmitindo, foco) => {
    if (quem === "leve") {
      if (leve === undefined) return;
      modo = { leve, som: som ?? modo.som, sabido: true, transmitindo: transmitindo ?? modo.transmitindo, foco: foco ?? modo.foco }; // o armazém guarda: a tela do fichário nasce já sabendo
      for (const aoMudar of [...ouvintesLeve]) { try { aoMudar(leve, som); } catch { /* idem */ } }
    }
    else if (quem === "eu" || quem === "novas") void lerProprio(); // `novas` (spec 054): o conjunto de novas mudou; `conta.visual.obter` traz a lista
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
    async destacar(insignias) {
      const proprio = atual.proprio;
      if (proprio === null) return false;
      const minha = ++saidasEu; // vale na hora e uma leitura que saiu antes não a desfaz
      aplicadaEu = minha;
      const { destaque: _antigo, ...resto } = proprio;
      mudar({ proprio: insignias.length > 0 ? { ...resto, destaque: [...insignias] } : resto, erro: "" });
      try { await motor.perfilDestacar(insignias); return true; }
      catch (e) {
        const motivo = frase(e);
        await lerProprio(); // volta ao que o app tem
        mudar({ erro: motivo });
        return false;
      }
    },
    async personalizar(visual) {
      const proprio = atual.proprio;
      if (proprio === null) return false;
      const minha = ++saidasEu; // vale na hora e uma leitura que saiu antes dela não a desfaz
      aplicadaEu = minha;
      const { visual: _antigo, ...resto } = proprio;
      const novo = visualConhecido(visual); // só o que o app conhece; tudo no padrão limpa a chave
      mudar({ proprio: novo === undefined ? resto : { ...resto, visual: novo }, erro: "" });
      try { await motor.ficharioVisualDefinir(visual); return true; }
      catch (e) {
        const motivo = frase(e);
        await lerProprio(); // volta ao que o app tem
        mudar({ erro: motivo });
        return false;
      }
    },
    podeAtelie: () => motor.atelieFazer !== undefined && atual.proprio?.atelie !== undefined,
    async atelie(acao) {
      const proprio = atual.proprio;
      if (proprio?.atelie === undefined || motor.atelieFazer === undefined) return false;
      const minha = ++saidasEu; // uma leitura que saiu antes não desfaz o que a pessoa pediu
      const adiante = adiantado(proprio, acao);
      if (adiante !== null) { aplicadaEu = minha; mudar({ proprio: adiante, erro: "" }); }
      try {
        const atelie = await motor.atelieFazer(acao);
        if (minha >= aplicadaEu && atual.proprio !== null) { aplicadaEu = minha; mudar({ proprio: comAtelie(atual.proprio, atelie), erro: "" }); }
        return true;
      } catch (e) {
        const motivo = frase(e);
        await lerProprio(); // volta ao que o app tem
        mudar({ erro: motivo });
        return false;
      }
    },
    fichario: (id) => motor.perfilFichario(id),
    aoMudar(aoMudar) { ouvintes.add(aoMudar); return () => { ouvintes.delete(aoMudar); }; },
    modoDoApp: () => modo,
    podeDefinirLeve: () => motor.leveDefinir !== undefined,
    async definirLeve(leve) {
      const antes = modo.leve;
      const aplicar = (v: boolean): void => { modo = { ...modo, leve: v, sabido: true }; for (const aoMudar of [...ouvintesLeve]) { try { aoMudar(v, undefined); } catch { /* idem */ } } };
      if (motor.leveDefinir === undefined) return antes;
      const minha = ++sequenciaLeve;
      if (leve !== antes) aplicar(leve); // vale na hora; o aviso do app confirma
      try { const ficou = await motor.leveDefinir(leve); if (minha === sequenciaLeve && ficou !== modo.leve) aplicar(ficou); return minha === sequenciaLeve ? ficou : modo.leve; }
      catch (e) {
        if (minha !== sequenciaLeve) return modo.leve;
        if (modo.leve !== antes) aplicar(antes);
        const aviso = `Não consegui guardar o modo leve. ${frase(e)}`;
        for (const aoFalhar of [...ouvintesFalhaLeve]) { try { aoFalhar(aviso); } catch { /* idem */ } }
        return antes;
      }
    },
    aoFalharOLeve(aoFalhar) { ouvintesFalhaLeve.add(aoFalhar); return () => { ouvintesFalhaLeve.delete(aoFalhar); }; },
    aoModoLeve(aoMudar) { ouvintesLeve.add(aoMudar); return () => { ouvintesLeve.delete(aoMudar); }; },
    aoFichario(aoChegar) { ouvintesFichario.add(aoChegar); return () => { ouvintesFichario.delete(aoChegar); }; },
    encerrar() { encerrado = true; parar(); ouvintes.clear(); ouvintesFichario.clear(); ouvintesLeve.clear(); ouvintesFalhaLeve.clear(); },
  };
}

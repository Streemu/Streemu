// O Motor da tela Novidades sobre a ponte, ou seja, o mesmo código de tela falando com o app (spec 048, F5). Aprovado pelo dono do Motor em 2026-12-08 (spec 045 D7; T13 do plano 045).
//
// Tema: o app só conhece "claro" e "escuro" (o "auto" é decidido do lado do C#, que manda o tema já resolvido pelo `app.iniciar` e pelo evento `app.tema`). Não há comando
// de trocar o tema pela ponte (CONTRATO 3.1: quem troca é a Aparência do app), então `definirTema` recusa com uma frase clara em vez de trocar só a página.

import type { ModoDeTema, Motor } from "./contrato";
import type { NomeDoTema } from "./envelope";
import type { Ponte } from "./ponte";

/** O que a tela precisa do motor da ponte antes de desenhar: o motor e o tema que o app já tinha ao responder `app.iniciar`. */
export interface MotorIniciado {
  readonly motor: Motor;
  readonly versaoApp: string;
  /** A tela da casca à vista quando o app respondeu (F6); nulo se o app não disse. */
  readonly tela: string | null;
}

export const ERRO_TROCAR_TEMA = "A troca de tema pela ponte não existe: o tema é o da Aparência do app. Mude lá e a página acompanha.";

/**
 * O motor sobre a ponte, com o tema inicial dado. Já escuta `app.tema` (a troca de tema do app chega à página sem recarregar). Use `iniciarMotorPonte` na página; esta função
 * existe separada para os testes.
 */
export function criarMotorPonte(ponte: Ponte, temaInicial: NomeDoTema = "escuro"): Motor {
  return montar(ponte, temaInicial).motor;
}

interface Montado {
  readonly motor: Motor;
  /** Aplica o tema que `app.iniciar` devolveu, a menos que um evento `app.tema` mais novo já tenha chegado. */
  readonly temaDoIniciar: (nome: NomeDoTema) => void;
}

function montar(ponte: Ponte, temaInicial: NomeDoTema): Montado {
  let atual: ModoDeTema = temaInicial;
  let chegouEvento = false;
  const ouvintes = new Set<(modo: ModoDeTema) => void>();
  const mudar = (nome: NomeDoTema): void => {
    if (nome === atual) return;
    atual = nome;
    for (const aoMudar of [...ouvintes]) {
      try { aoMudar(nome); } catch { /* um ouvinte com defeito não pode calar os outros */ }
    }
  };
  ponte.aoEvento("app.tema", (dados) => {
    if (dados.nome !== "claro" && dados.nome !== "escuro") return; // o app só manda claro ou escuro; o resto é ignorado
    chegouEvento = true;
    mudar(dados.nome);
  });
  const motor: Motor = {
    tema: (): ModoDeTema => atual,
    definirTema(_modo: ModoDeTema): void {
      throw new Error(ERRO_TROCAR_TEMA);
    },
    aoMudarTema(aoMudar: (modo: ModoDeTema) => void): () => void {
      ouvintes.add(aoMudar);
      return () => { ouvintes.delete(aoMudar); };
    },
    podeProcurarAtualizacao: () => false, // a ponte não tem comando de atualização (CONTRATO 3.x): o app procura pela tela dele
    aoAbrirNovidades: (aoAbrir) => ponte.aoEvento("novidades.aberta", () => aoAbrir()),
    novidadesObter: () => ponte.chamar("novidades.obter", {}),
    async novidadesVistas(chaves) {
      await ponte.chamar("novidades.vistas", { chaves });
    },
    // F6 (PROPOSTA ao dono do Motor): Configurações e navegação entre as telas da casca
    configObter: () => ponte.chamar("config.obter", {}),
    async configDefinir(chave, valor) {
      return (await ponte.chamar("config.definir", { chave, valor })).valor;
    },
    aoMudarConfig: (aoMudar) => ponte.aoEvento("config.mudou", (dados) => aoMudar(dados)),
    podeAbrirNoApp: () => true,
    async configAbrirNoApp(categoria) {
      await ponte.chamar("config.abrirNoApp", { categoria });
    },
    async configCategoria(pagina, ms) {
      await ponte.chamar("config.categoria", ms === undefined ? { pagina } : { pagina, ms });
    },
    async abrirTela(tela) {
      await ponte.chamar("tela.abrir", { tela });
    },
    aoAbrirTela: (aoAbrir) => ponte.aoEvento("tela.aberta", (dados) => { if (typeof dados.tela === "string") aoAbrir(dados.tela); }),
    // F9 (PROPOSTA ao dono do Motor): Diagnóstico
    diagObter: () => ponte.chamar("diag.obter", {}),
    async diagDefinirModo(modo) {
      return (await ponte.chamar("diag.definirModo", { modo })).modo;
    },
    async diagAcao(acao) {
      await ponte.chamar("diag.acao", { acao });
    },
    aoMudarDiag: (aoMudar) => ponte.aoEvento("diag.mudou", (dados) => aoMudar(dados)),
    // F7 (PROPOSTA ao dono do Motor): Perfil
    perfil: {
      perfilObter: () => ponte.chamar("conta.visual.obter", {}),
      perfilEscolher: (escolha) => ponte.chamar("conta.visual.escolher", escolha),
      async salaMembros() { return (await ponte.chamar("sala.membros", {})).membros; },
      perfilFichario: (id) => ponte.chamar("perfil.fichario", { id }),
      async perfilMolduras() {
        const bruto = (await ponte.chamar("perfil.molduras", {})).molduras;
        const saida: Record<number, string> = {};
        for (const [nivel, png] of Object.entries(bruto)) if (typeof png === "string" && png.startsWith("data:image/png;base64,")) saida[Number(nivel)] = png;
        return saida;
      },
      aoMudarPerfil: (aoMudar) => ponte.aoEvento("perfil.mudou", (dados) => {
        if (dados.quem === "eu" || dados.quem === "sala" || dados.quem === "fichario") aoMudar(dados.quem, typeof dados.id === "string" ? dados.id : undefined);
      }),
    },
  };
  return { motor, temaDoIniciar: (nome) => { if (!chegouEvento) mudar(nome); } };
}

/**
 * O que a página do app faz ao abrir: escuta `app.tema` e só então pergunta `app.iniciar` (um evento que chegue no meio não se perde), e devolve o motor com o tema que o app já tem.
 * Rejeita com `ErroDaPonte` se o app recusar o início.
 */
export async function iniciarMotorPonte(ponte: Ponte, versaoUi: string): Promise<MotorIniciado> {
  const { motor, temaDoIniciar } = montar(ponte, "escuro");
  const r = await ponte.chamar("app.iniciar", { interface: "app", versaoUi });
  temaDoIniciar(r.tema);
  return { motor, versaoApp: r.versaoApp, tela: typeof r.tela === "string" ? r.tela : null };
}

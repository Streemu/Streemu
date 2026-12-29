// O Motor da tela Novidades sobre a ponte, ou seja, o mesmo código de tela falando com o app (spec 048, F5). Aprovado pelo dono do Motor em 2026-12-08 (spec 045 D7; T13 do plano 045).
//
// Tema: o app só conhece "claro" e "escuro" (o "auto" é decidido do lado do C#, que manda o tema já resolvido pelo `app.iniciar` e pelo evento `app.tema`). Não há comando
// de trocar o tema pela ponte (CONTRATO 3.1: quem troca é a Aparência do app), então `definirTema` recusa com uma frase clara em vez de trocar só a página.

import type { ModoDeTema, Motor } from "./contrato";
import type { NomeDoTema } from "./envelope";
import { relatar } from "./erros";
import { criarModulos } from "./modulo";
import type { Ponte } from "./ponte";

/** O que a tela precisa do motor da ponte antes de desenhar: o motor e o tema que o app já tinha ao responder `app.iniciar`. */
export interface MotorIniciado {
  readonly motor: Motor;
  readonly versaoApp: string;
  /** A tela da casca à vista quando o app respondeu (F6); nulo se o app não disse. */
  readonly tela: string | null;
  /** F2: a pessoa da tela à vista (o `fichario`); nulo = a própria ou nenhuma. */
  readonly telaId: string | null;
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
  /** Soma as dicas já vistas que o `app.iniciar` devolveu. */
  readonly dicasDoIniciar: (lista: readonly string[]) => void;
}

function montar(ponte: Ponte, temaInicial: NomeDoTema): Montado {
  let atual: ModoDeTema = temaInicial;
  let chegouEvento = false;
  const ouvintes = new Set<(modo: ModoDeTema) => void>();
  const mudar = (nome: NomeDoTema): void => {
    if (nome === atual) return;
    atual = nome;
    for (const aoMudar of [...ouvintes]) {
      try { aoMudar(nome); } catch (e) { relatar(e, "ouvinte"); /* um ouvinte com defeito não pode calar os outros */ }
    }
  };
  ponte.aoEvento("app.tema", (dados) => {
    if (dados.nome !== "claro" && dados.nome !== "escuro") return; // o app só manda claro ou escuro; o resto é ignorado
    chegouEvento = true;
    mudar(dados.nome);
  });
  // quem escuta o modo leve: a resposta de `insignia.carta` o traz mesmo quando a carta é nula (sem insígnia interativa) e o avisa aqui, como o evento `perfil.mudou` faria
  const ouvintesDoLeve = new Set<(quem: "leve", id?: string, leve?: boolean, som?: boolean, transmitindo?: boolean, foco?: boolean) => void>();
  /** O modo leve e o som que uma resposta traz (carta ou fichário): avisa quem escuta, como o evento `perfil.mudou` faria. */
  const avisarModo = (leve: unknown, som: unknown, transmitindo?: unknown, foco?: unknown): void => {
    if (typeof leve !== "boolean") return;
    for (const aviso of [...ouvintesDoLeve]) { try { aviso("leve", undefined, leve, typeof som === "boolean" ? som : undefined, typeof transmitindo === "boolean" ? transmitindo : undefined, typeof foco === "boolean" ? foco : undefined); } catch (e) { relatar(e, "ouvinte"); /* ouvinte com defeito não derruba a carta */ } }
  };
  // as dicas da primeira vez: a lista vem no `app.iniciar` e cresce aqui na hora (a tela pode ser recriada antes de o app responder)
  const dicasVistas = new Set<string>();
  const motor: Motor = {
    modulo: criarModulos(ponte),
    async irParaTela(tela, id) { await ponte.chamar("tela.ir", id === undefined ? { tela } : { tela, id }); },
    tema: (): ModoDeTema => atual,
    definirTema(_modo: ModoDeTema): void {
      throw new Error(ERRO_TROCAR_TEMA);
    },
    aoMudarTema(aoMudar: (modo: ModoDeTema) => void): () => void {
      ouvintes.add(aoMudar);
      return () => { ouvintes.delete(aoMudar); };
    },
    podeProcurarAtualizacao: () => true,
    async procurarAtualizacao() { await ponte.chamar("atualizacao.procurar", {}); },
    aoAbrirNovidades: (aoAbrir) => ponte.aoEvento("novidades.aberta", () => aoAbrir()),
    novidadesObter: () => ponte.chamar("novidades.obter", {}),
    async novidadesVistas(chaves) {
      await ponte.chamar("novidades.vistas", { chaves });
    },
    // F6 (PROPOSTA ao dono do Motor): Configurações e navegação entre as telas da casca
    configObter: () => ponte.chamar("config.obter", {}),
    async configDefinir(chave, valor) {
      return (await ponte.chamar("config.definir", { chave, valor })).valor as typeof valor;
    },
    aoMudarConfig: (aoMudar) => ponte.aoEvento("config.mudou", (dados) => aoMudar(dados)),
    temApp: () => true,
    async configCategoria(pagina, ms) {
      await ponte.chamar("config.categoria", ms === undefined ? { pagina } : { pagina, ms });
    },
    async abrirTela(tela) {
      await ponte.chamar("tela.abrir", { tela });
    },
    aoAbrirTela: (aoAbrir) => ponte.aoEvento("tela.aberta", (dados) => { if (typeof dados.tela === "string") aoAbrir(dados.tela, typeof dados.id === "string" ? dados.id : undefined, dados.atelie === "nome" ? "nome" : undefined); }),
    aoFecharTela: (aoFechar) => ponte.aoEvento("tela.fechada", () => aoFechar()),
    // F9 (PROPOSTA ao dono do Motor): Diagnóstico
    diagObter: () => ponte.chamar("diag.obter", {}),
    async diagDefinirModo(modo) {
      return (await ponte.chamar("diag.definirModo", { modo })).modo;
    },
    async diagAcao(acao) {
      await ponte.chamar("diag.acao", { acao });
    },
    aoMudarDiag: (aoMudar) => ponte.aoEvento("diag.mudou", (dados) => aoMudar(dados)),
    // F8b (PROPOSTA ao dono do Motor): a barra lateral na segunda WebView2 do app (CONTRATO 3.11)
    barra: {
      barraObter: () => ponte.chamar("barra.obter", {}),
      aoMudarBarra: (aoMudar) => ponte.aoEvento("barra.mudou", (dados) => aoMudar(dados)),
      async barraIr(destino, extra) { await ponte.chamar("barra.ir", { destino, ...extra }); },
      async barraRecolher(recolhida) { await ponte.chamar("barra.recolher", { recolhida }); },
      async barraHover(aberta, retangulo) { return (await ponte.chamar("barra.hover", retangulo === undefined ? { aberta } : { aberta, retangulo })).aberta; },
      async barraPronta() { await ponte.chamar("barra.pronta", {}); },
      async salaAssistir(id, abrir) { await ponte.chamar("sala.assistir", { id, abrir }); },
      async salaConvidar(id) { await ponte.chamar("sala.convidar", { id }); },
      async arquivoEnviar(id) { await ponte.chamar("arquivo.enviar", { id }); },
    },
    // F7 (PROPOSTA ao dono do Motor): Perfil
    perfil: {
      async perfilObter() {
        const r = await ponte.chamar("conta.visual.obter", {});
        avisarModo(r.leve, r.som, r.transmitindo, r.foco); // a primeira leitura já traz o modo leve e o som
        return r;
      },
      perfilEscolher: (escolha) => ponte.chamar("conta.visual.escolher", escolha),
      dicasVistas: () => [...dicasVistas],
      dicasMarcar(ids) {
        const novas = ids.filter((i) => !dicasVistas.has(i));
        if (novas.length === 0) return;
        for (const i of novas) dicasVistas.add(i);
        ponte.chamar("fichario.dicas.vistas", { ids: novas }).catch(() => { /* o app não gravou: a dica só volta na próxima abertura */ });
      },
      async leveDefinir(leve) { return (await ponte.chamar("config.definir", { chave: "animacoesLeves", valor: leve })).valor === true; }, // a mesma opção das Configurações: o app a grava por conta
      async salaMembros() {
        // a arte da insígnia equipada vem uma vez por id (`insigniaArtes`); aqui cada pessoa a recebe pelo id da sua insígnia
        const r = await ponte.chamar("sala.membros", {});
        const artes = r.insigniaArtes;
        if (artes === undefined) return r.membros;
        return r.membros.map((m) => { const a = m.insignia === null ? undefined : artes[m.insignia]; return a === undefined ? m : { ...m, insigniaArte: a }; });
      },
      async perfilFichario(id) {
        const r = await ponte.chamar("perfil.fichario", { id });
        avisarModo(r.leve, r.som, r.transmitindo, r.foco); // o fichário já abre sabendo se está em modo leve e se pode tocar som
        return r;
      },
      ficharioOrdenar: (ordem) => ponte.chamar("fichario.ordem", { ordem }),
      perfilDestacar: (insignias) => ponte.chamar("conta.destaque.definir", { insignias }),
      async insigniasVistas(ids) { return (await ponte.chamar("conta.insignia.vista", { ids })).novas; },
      ficharioVisualDefinir: (visual) => ponte.chamar("fichario.visual.definir", { tipo: visual.tipo ?? null, cor: visual.cor ?? null, nome: visual.nome ?? null, bolso: visual.bolso ?? null, pingente: visual.pingente ?? null, fonte: visual.fonte ?? null }),
      // o app espera até 15 s por tentativa HTTP e enfileira as ações: com os 10 s da ponte a tela desistia do que ainda ia dar certo
      async atelieFazer(acao) { return (await ponte.chamar("atelie.acao", acao, { prazoMs: 40_000 })).atelie; },
      async perfilCarta(id, dono) {
        const r = await ponte.chamar("insignia.carta", dono === undefined ? { id } : { id, dono });
        avisarModo(r.leve, r.som, r.transmitindo, r.foco);
        return r.carta === null ? null : { ...r.carta, ...(typeof r.leve === "boolean" ? { leve: r.leve } : {}), ...(typeof r.som === "boolean" ? { som: r.som } : {}) };
      },
      async perfilMolduras() {
        const bruto = (await ponte.chamar("perfil.molduras", {})).molduras;
        const saida: Record<number, string> = {};
        for (const [nivel, png] of Object.entries(bruto)) if (typeof png === "string" && png.startsWith("data:image/png;base64,")) saida[Number(nivel)] = png;
        return saida;
      },
      aoMudarPerfil: (aoMudar) => { ouvintesDoLeve.add(aoMudar); const parar = ponte.aoEvento("perfil.mudou", (dados) => {
        if (dados.quem === "leve") { if (typeof dados.leve === "boolean") aoMudar("leve", undefined, dados.leve, typeof dados.som === "boolean" ? dados.som : undefined, typeof dados.transmitindo === "boolean" ? dados.transmitindo : undefined, typeof dados.foco === "boolean" ? dados.foco : undefined); }
        else if (dados.quem === "eu" || dados.quem === "sala" || dados.quem === "fichario" || dados.quem === "novas") aoMudar(dados.quem, typeof dados.id === "string" ? dados.id : undefined);
      }); return () => { ouvintesDoLeve.delete(aoMudar); parar(); }; },
    },
  };
  return { motor, temaDoIniciar: (nome) => { if (!chegouEvento) mudar(nome); }, dicasDoIniciar: (lista) => { for (const i of lista) dicasVistas.add(i); } };
}

/**
 * O que a página do app faz ao abrir: escuta `app.tema` e só então pergunta `app.iniciar` (um evento que chegue no meio não se perde), e devolve o motor com o tema que o app já tem.
 * Rejeita com `ErroDaPonte` se o app recusar o início.
 */
export async function iniciarMotorPonte(ponte: Ponte, versaoUi: string): Promise<MotorIniciado> {
  const { motor, temaDoIniciar, dicasDoIniciar } = montar(ponte, "escuro");
  const r = await ponte.chamar("app.iniciar", { interface: "app", versaoUi });
  temaDoIniciar(r.tema);
  if (Array.isArray(r.dicasVistas)) dicasDoIniciar(r.dicasVistas.filter((x): x is string => typeof x === "string"));
  return { motor, versaoApp: r.versaoApp, tela: typeof r.tela === "string" ? r.tela : null, telaId: typeof r.telaId === "string" ? r.telaId : null };
}

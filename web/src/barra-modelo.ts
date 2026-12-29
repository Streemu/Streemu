// O que a barra lateral da casca mostra, sem DOM (testável em Node): os itens, a ordem da lista de amigos (ao vivo, online, offline), a contagem do "Offline — N", a etiqueta "Nv N", o ponto da engrenagem e o
// estado lembrado (recolhida). Spec 047, seções 3 e 3.1; plano 048, F8a. A tela (barra-tela.ts) só desenha o que sai daqui.

import { COPIAR_LINK_DA_LIVE } from "./telas/palco-modelo";
import type { EstadoDaBarra, PessoaDoPerfil } from "./contrato";
import { nomeDoSelo, textoDoSelo } from "./fichario-revelacao-modelo";
import type { NomeDeIcone } from "./icones";

export type ItemDaBarra = "transmitir" | "inicio" | "assistindo" | "cinema" | "arquivos" | "mumu";

export interface DescricaoDoItem {
  readonly id: ItemDaBarra;
  readonly rotulo: string;
  readonly icone: NomeDeIcone;
  /** Altura em px da linha: Transmitir é o destaque (42); os outros têm 36 (passo de 40). */
  readonly altura: number;
  /** O selo ao lado do rótulo (arquivos pendentes, NOVO do item Insígnias, id `mumu`); nulo = nenhum. */
  readonly selo: string | null;
  /** O nome para o leitor de tela quando o selo pede um nome próprio ("Insígnias, 3 novas"); ausente = rótulo e selo. */
  readonly nomeAcessivel?: string;
}

/**
 * Os itens possíveis da barra (047 §3, decisão de 2026-12-13): Transmitir (vira "Sua transmissão" na live), Início, "Assistindo (N)" (só com live aberta no palco), Cinema, Arquivos e Insígnias (id `mumu`,
 * que a ponte usa; o rótulo era "Mumu" até 2026-12-17 e na WinForms continua; só quando o app os liga). Grupos deixou de ser item: o seletor do cabeçalho de Amigos abre a escolha de grupo e "Gerenciar grupos". Diagnóstico, Novidades, Configurações e Apoiar saíram da barra.
 */
export const ITENS: readonly Omit<DescricaoDoItem, "selo">[] = [
  { id: "transmitir", rotulo: "Transmitir", icone: "transmitir", altura: 42 },
  { id: "inicio", rotulo: "Início", icone: "inicio", altura: 36 },
  { id: "assistindo", rotulo: "Assistindo", icone: "olho", altura: 36 },
  { id: "cinema", rotulo: "Cinema", icone: "cinema", altura: 36 },
  { id: "arquivos", rotulo: "Arquivos", icone: "enviar", altura: 36 },
  { id: "mumu", rotulo: "Insígnias", icone: "insignias", altura: 36 },
];

/** O estado de sempre (motor do navegador e a primeira pintura): sem live, todos os itens, sem selos. */
export function estadoPadraoDaBarra(): EstadoDaBarra {
  return {
    vista: null, recolhida: false, hover: false, hoverPermitido: true, cartao: false, suaTransmissao: null, assistindo: 0,
    itens: { cinema: true, arquivos: true, mumu: true, grupos: true }, rotuloCinema: null, selos: { arquivos: 0, mumu: false, insignias: 0 },
    filtroGrupo: null, avisos: { silenciado: false, texto: "Notificações", atividadeNova: false }, atualizacao: false, engrenagem: null, convite: "iniciar",
  };
}

/** Quantas insígnias novas a conta tem (spec 054); estado de um app mais velho, sem o campo, vale zero. */
export const quantasInsigniasNovas = (e: Pick<EstadoDaBarra, "selos">): number => {
  const n = Number(e.selos.insignias);
  return Number.isFinite(n) && n > 0 ? Math.trunc(n) : 0;
};

/** A live está no ar (a própria ou uma aberta no palco): sem animação de entrada no selo (spec 054, seção 4). */
export const naLive = (e: Pick<EstadoDaBarra, "suaTransmissao" | "assistindo">): boolean => e.suaTransmissao !== null || e.assistindo > 0;

/** O selo do item Insígnias (número ou NOVO) está à vista neste estado. */
export const temSeloNasInsignias = (e: Pick<EstadoDaBarra, "selos">): boolean => e.selos.mumu || quantasInsigniasNovas(e) > 0;

/** O selo pisca uma vez quando aparece (o número ou o NOVO) ou quando o número cresce, só fora da live (spec 054, decisão 1). */
export const devePiscarOSelo = (antes: EstadoDaBarra, depois: EstadoDaBarra): boolean =>
  (quantasInsigniasNovas(depois) > quantasInsigniasNovas(antes) || (!temSeloNasInsignias(antes) && temSeloNasInsignias(depois))) && !naLive(depois);

/** Os itens que aparecem agora, na ordem, com o rótulo e o selo do momento. */
export function itensVisiveis(e: EstadoDaBarra): readonly DescricaoDoItem[] {
  const saida: DescricaoDoItem[] = [];
  for (const i of ITENS) {
    if (i.id === "assistindo" && e.assistindo <= 0) continue;
    if (i.id === "cinema" && !e.itens.cinema) continue;
    if (i.id === "arquivos" && !e.itens.arquivos) continue;
    if (i.id === "mumu" && !e.itens.mumu) continue;
    let rotulo = i.rotulo;
    let selo: string | null = null;
    let nomeAcessivel: string | undefined;
    if (i.id === "transmitir" && e.suaTransmissao !== null) rotulo = "Sua transmissão";
    else if (i.id === "assistindo") rotulo = `Assistindo (${Math.trunc(e.assistindo)})`;
    else if (i.id === "cinema" && e.rotuloCinema !== null && e.rotuloCinema !== "") rotulo = e.rotuloCinema;
    else if (i.id === "arquivos" && e.selos.arquivos > 0) selo = String(Math.min(99, Math.trunc(e.selos.arquivos)));
    else if (i.id === "mumu") {
      // spec 054: com insígnia nova o número (até 9+) toma o lugar do NOVO da Mumu; o NOVO volta quando não há nova
      const novas = quantasInsigniasNovas(e);
      if (novas > 0) { selo = textoDoSelo(novas); nomeAcessivel = nomeDoSelo(novas); }
      else if (e.selos.mumu) { selo = "NOVO"; nomeAcessivel = `${i.rotulo}, novidade`; }
    }
    saida.push({ ...i, rotulo, selo, ...(nomeAcessivel === undefined ? {} : { nomeAcessivel }) });
  }
  return saida;
}

/** A segunda linha de "Sua transmissão": o jogo e quantos assistem. */
export function detalheDaTransmissao(t: NonNullable<EstadoDaBarra["suaTransmissao"]>): string {
  const n = Math.max(0, Math.trunc(t.espectadores));
  const quem = n === 0 ? "ninguém assistindo" : n === 1 ? "1 assistindo" : `${n} assistindo`;
  return t.jogo !== "" ? `${t.jogo} · ${quem}` : quem;
}

/** O botão do link: o rótulo de sempre ou, por alguns segundos, se copiou. A barra aparece também onde não há aviso flutuante. */
export function botaoDoLink(t: NonNullable<EstadoDaBarra["suaTransmissao"]>): { readonly rotulo: string; readonly icone: "link" | "ok" | "aviso" } {
  if (t.linkCopiado === true) return { rotulo: "Link copiado", icone: "ok" };
  if (t.linkCopiado === false) return { rotulo: "O link não foi copiado", icone: "aviso" };
  return { rotulo: COPIAR_LINK_DA_LIVE, icone: "link" };
}

/** O cabeçalho do seletor de grupo: "Amigos · Todos os grupos". Sem seletor (um grupo só), só "Amigos". */
export function cabecalhoDeAmigos(filtroGrupo: string | null): string {
  return filtroGrupo === null || filtroGrupo === "" ? "Amigos" : `Amigos · ${filtroGrupo}`;
}

/** O rótulo da fileira de Avisos: o texto curto do app quando silenciado ("Silenciadas até 15:30"), senão "Avisos". */
export function rotuloDosAvisos(a: EstadoDaBarra["avisos"]): string {
  return a.silenciado && a.texto !== "" ? a.texto : "Avisos";
}

export type IdDaAcaoDoCartao = "convidar" | "enviar";

export interface AcaoDoCartao { readonly id: IdDaAcaoDoCartao; readonly rotulo: string }

/** Os botões do cartão de um amigo (os do antigo menu da foto): só para quem está online, nunca para a própria pessoa. Convidar some com a live pública (ele já pode assistir). */
export function acoesDoCartao(e: EstadoDaBarra, p: Pick<PessoaDoPerfil, "online" | "eu">): readonly AcaoDoCartao[] {
  if (p.eu || !p.online) return [];
  const acoes: AcaoDoCartao[] = [];
  if (e.convite === "iniciar") acoes.push({ id: "convidar", rotulo: "Convidar para uma transmissão privada" });
  else if (e.convite === "enviar") acoes.push({ id: "convidar", rotulo: "Convidar" });
  if (e.itens.arquivos) acoes.push({ id: "enviar", rotulo: "Enviar arquivo" });
  return acoes;
}

/** A página mexe na barra a cada mudança do estado, mas só redesenha se algo mudou (o app já só manda quando muda; isto protege do eco). */
export function mesmoEstado(a: EstadoDaBarra, b: EstadoDaBarra): boolean {
  return JSON.stringify(a) === JSON.stringify(b);
}

/** O que o chip da lista pede ao app: abrir a live se ele diz "Assistir", fechar se diz "Assistindo". O app só age se isto bate com o estado dele (`sala.assistir`, CONTRATO 3.11). */
export function intencaoDoChip(p: Pick<PessoaDoPerfil, "assistindo">): boolean {
  return p.assistindo !== true;
}

/** O cartão aberto perde o lugar quando o app fecha a barra por cima (`hover` cai) ou tira o espaço do cartão (`cartao` cai: um menu abriu, vídeo entrou); com a barra aberta de vez só o segundo acontece. */
export function deveFecharOCartao(antes: EstadoDaBarra, depois: EstadoDaBarra): boolean {
  return (antes.hover && !depois.hover) || (antes.cartao && !depois.cartao);
}

export interface AmigosAgrupados {
  /** Quem está transmitindo agora. */
  readonly aoVivo: readonly PessoaDoPerfil[];
  /** Online e não transmitindo. */
  readonly online: readonly PessoaDoPerfil[];
  readonly offline: readonly PessoaDoPerfil[];
}

const porNome = (a: PessoaDoPerfil, b: PessoaDoPerfil): number => a.apelido.localeCompare(b.apelido, "pt-BR", { sensitivity: "base" });

/** Ao vivo primeiro, depois online, depois offline, cada grupo em ordem de nome; a própria pessoa não entra (ela é a linha do rodapé). Quem está ao vivo está online, mesmo que o app não o diga. */
export function agruparAmigos(membros: readonly PessoaDoPerfil[]): AmigosAgrupados {
  const amigos = membros.filter((p) => !p.eu);
  const aoVivo = amigos.filter((p) => p.aoVivo === true).sort(porNome);
  const online = amigos.filter((p) => p.aoVivo !== true && p.online).sort(porNome);
  const offline = amigos.filter((p) => p.aoVivo !== true && !p.online).sort(porNome);
  return { aoVivo, online, offline };
}

/** O título do grupo recolhido: "Offline — 3". */
export function tituloDoOffline(n: number): string {
  return `Offline — ${n}`;
}

/** A etiqueta colada ao nome: "Nv 11" (o nível da CONTA). Sem nível (o servidor não disse ou a conta é nova), nulo: a barra não inventa. */
export function rotuloNv(nivelConta: number | null): string | null {
  return nivelConta !== null && Number.isFinite(nivelConta) && nivelConta > 0 ? `Nv ${Math.trunc(nivelConta)}` : null;
}

/** A frase do leitor de tela da linha de um amigo. */
export function descricaoDoAmigo(p: PessoaDoPerfil): string {
  const estado = p.aoVivo === true ? "ao vivo" : p.online ? "online" : "offline";
  const nv = rotuloNv(p.nivelConta);
  const ins = p.insignia !== null && p.insigniaNome !== undefined && p.insigniaNome !== "" ? `, insígnia ${p.insigniaNome}` : "";
  return `${p.apelido}, ${estado}${nv !== null ? `, ${nv}` : ""}${ins}. Abrir o cartão.`;
}

/** A frase do leitor de tela do rodapé: o botão é um só, então ela diz tudo o que está desenhado nele (e o detalhe do XP, que só vai na dica). `xp` é a frase de `dicaDoXp`, quando há números. */
export function descricaoDoProprio(p: { readonly apelido: string; readonly nivelConta: number | null; readonly xp: string | null; readonly insignia: string | null; readonly novas: number }): string {
  const partes = [`Abrir o seu cartão, ${p.apelido}`, rotuloNv(p.nivelConta), p.xp, p.insignia !== null ? `insígnia em uso: ${p.insignia}` : null, p.novas > 0 ? nomeDoSelo(p.novas) : null];
  return partes.filter((t) => t !== null && t !== "").join(", ");
}

/** A largura da barra de XP do rodapé, de 0 a 100 (só a própria pessoa tem XP; o de amigo nunca sai do servidor). */
export function percentualDeXp(fracao: number): number {
  return Math.round(Math.max(0, Math.min(1, Number.isFinite(fracao) ? fracao : 0)) * 100);
}

export type PontoDaEngrenagem = "falha" | "novidade" | null;

/** Vermelho (falha no Diagnóstico) tem prioridade sobre roxo (novidade ainda não vista); tudo certo = nenhum ponto. */
export function pontoDaEngrenagem(falhaNoDiagnostico: boolean, novidadesNaoVistas: number): PontoDaEngrenagem {
  if (falhaNoDiagnostico) return "falha";
  return novidadesNaoVistas > 0 ? "novidade" : null;
}

/** O rótulo da engrenagem para o leitor de tela e o tooltip: diz o motivo do ponto. */
export function rotuloDaEngrenagem(ponto: PontoDaEngrenagem): string {
  if (ponto === "falha") return "Configurações: falha no Diagnóstico";
  if (ponto === "novidade") return "Configurações: há novidade que você ainda não viu";
  return "Configurações";
}

// ---------------------------------------------------------------- o que a barra lembra

/** Onde a barra guarda o que lembra. No navegador é o localStorage; na F8b o app troca por uma chamada da ponte (é só esta interface que muda). */
export interface Lembranca {
  ler(chave: string): string | null;
  gravar(chave: string, valor: string): void;
}

export const CHAVE_RECOLHIDA = "streemu.barra.recolhida";
export const CHAVE_HOVER = "streemu.barra.hover";

/** A barra recolhida (rail)? Sem nada lembrado, aberta. */
export function lerRecolhida(l: Lembranca): boolean {
  return l.ler(CHAVE_RECOLHIDA) === "1";
}

export function gravarRecolhida(l: Lembranca, recolhida: boolean): void {
  l.gravar(CHAVE_RECOLHIDA, recolhida ? "1" : "0");
}

/** "Barra abre no hover" (047 §3.1): ligado por padrão. */
export function lerHover(l: Lembranca): boolean {
  return l.ler(CHAVE_HOVER) !== "0";
}

/** Só a lembrança em memória (testes e quem não tem onde guardar). */
export function lembrancaEmMemoria(inicial: Readonly<Record<string, string>> = {}): Lembranca {
  const m = new Map(Object.entries(inicial));
  return { ler: (c) => m.get(c) ?? null, gravar: (c, v) => { m.set(c, v); } };
}

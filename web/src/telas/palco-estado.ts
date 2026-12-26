// Estado local do palco (CONTRATO-INTERFACE 3.22): a ordem, o preset, o foco e a peça fixada. Puro e imutável (cada operação devolve um estado novo); o layout é do palco-layout.ts.
// O preset escolhido é lembrado POR NÚMERO DE LIVES e só na memória da página.
import { MAX_PECAS, calcularLayout, presetAutomatico, presetsValidos } from "./palco-layout";
import type { Preset, ResultadoLayout, Tamanho } from "./palco-layout";

export interface EstadoDoPalco {
  /** Todas as lives ao vivo, na ordem do palco (pode passar de 4; o palco mostra as 4 primeiras, com o foco e a peça fixada sempre incluídos). */
  readonly ids: readonly string[];
  readonly foco: string | null;
  /** Peça fixada: o layout automático nunca a tira do Foco. Só uma ação da pessoa (focar outra, trocar, soltar) a solta. */
  readonly fixada: string | null;
  /** Preset escolhido pela pessoa, por número de peças visíveis. */
  readonly presets: Readonly<Record<number, Preset>>;
  /** Live que acabou de entrar sem roubar o foco: a página mostra um aviso discreto e depois chama `limparAviso`. */
  readonly entrouAgora: string | null;
  /** Lives que estão na janela pequena: não ocupam célula enquanto houver outra no palco. */
  readonly fora: readonly string[];
}

export function estadoInicial(): EstadoDoPalco {
  return { ids: [], foco: null, fixada: null, presets: {}, entrouAgora: null, fora: [] };
}

/** As peças que o palco mostra: no máximo `MAX_PECAS`, e o foco e a fixada nunca ficam de fora (entram no lugar das últimas). Quem está na janela pequena só conta se não sobrar mais ninguém. */
export function visiveis(e: EstadoDoPalco): readonly string[] {
  const dentro = e.ids.filter((x) => !e.fora.includes(x));
  const base = dentro.length > 0 ? dentro : e.ids;
  if (base.length <= MAX_PECAS) return base;
  const obrigatorias = [e.fixada, e.foco].filter((x): x is string => x !== null && base.includes(x));
  const unicas = [...new Set(obrigatorias)];
  const demais = base.filter((x) => !unicas.includes(x)).slice(0, MAX_PECAS - unicas.length);
  const escolhidas = new Set([...unicas, ...demais]);
  return base.filter((x) => escolhidas.has(x)); // mantém a ordem do palco
}

/** A peça grande de agora: o foco, ou a primeira quando ele está fora do palco (o foco guardado volta quando a live volta). */
export function focoMostrado(e: EstadoDoPalco): string | null {
  const v = visiveis(e);
  return e.foco !== null && v.includes(e.foco) ? e.foco : v[0] ?? null;
}

export function tirarDoPalco(e: EstadoDoPalco, fora: readonly string[]): EstadoDoPalco {
  return fora.length === e.fora.length && fora.every((x) => e.fora.includes(x)) ? e : { ...e, fora: [...fora] };
}

/** Live nova entra no fim, SEM roubar o foco; só a primeira de todas recebe o foco (não havia outro). */
export function entrarLive(e: EstadoDoPalco, id: string): EstadoDoPalco {
  if (e.ids.includes(id)) return e;
  return { ...e, ids: [...e.ids, id], foco: e.foco ?? id, entrouAgora: e.ids.length === 0 ? null : id };
}

export function limparAviso(e: EstadoDoPalco): EstadoDoPalco {
  return e.entrouAgora === null ? e : { ...e, entrouAgora: null };
}

/** Live que cai some e o layout se refaz; se era o foco, o foco passa à fixada (se houver) ou à primeira que sobrou. */
export function sairLive(e: EstadoDoPalco, id: string): EstadoDoPalco {
  if (!e.ids.includes(id)) return e;
  const ids = e.ids.filter((x) => x !== id);
  const fixada = e.fixada === id ? null : e.fixada;
  const foco = e.foco === id ? (fixada ?? ids[0] ?? null) : e.foco;
  return { ...e, ids, fixada, foco, entrouAgora: e.entrouAgora === id ? null : e.entrouAgora };
}

/** Põe o palco de acordo com as lives que o app mandou, sem perder a ordem que a pessoa montou. A primeira leva de lives não é "quem entrou agora". */
export function sincronizar(e: EstadoDoPalco, ids: readonly string[]): EstadoDoPalco {
  let novo = e.ids.filter((id) => !ids.includes(id)).reduce(sairLive, e);
  const vinham = ids.filter((id) => !novo.ids.includes(id));
  const estavaVazio = novo.ids.length === 0;
  novo = vinham.reduce(entrarLive, novo);
  return estavaVazio && vinham.length > 0 ? limparAviso(novo) : novo;
}

/** Arrastar uma peça sobre outra troca as duas de lugar. Quem vai para o lugar do foco passa a ter o foco (o lugar grande é do que a pessoa puxou para lá). */
export function trocar(e: EstadoDoPalco, a: string, b: string): EstadoDoPalco {
  const i = e.ids.indexOf(a);
  const j = e.ids.indexOf(b);
  if (i < 0 || j < 0 || i === j) return e;
  const ids = [...e.ids];
  ids[i] = b;
  ids[j] = a;
  if (e.foco === a) return tirarDoFoco({ ...e, ids }, b);
  if (e.foco === b) return tirarDoFoco({ ...e, ids }, a);
  return { ...e, ids };
}

/** Ação da pessoa que muda o foco: se a fixada perde o foco, a fixação cai (ela pediu outra coisa). */
function tirarDoFoco(e: EstadoDoPalco, novo: string): EstadoDoPalco {
  return { ...e, foco: novo, fixada: e.fixada !== null && e.fixada !== novo ? null : e.fixada };
}

export function focar(e: EstadoDoPalco, id: string): EstadoDoPalco {
  return e.ids.includes(id) ? tirarDoFoco(e, id) : e;
}

/** Fixa a peça e a põe no foco. */
export function fixar(e: EstadoDoPalco, id: string): EstadoDoPalco {
  return e.ids.includes(id) ? { ...e, foco: id, fixada: id } : e;
}

export function soltar(e: EstadoDoPalco): EstadoDoPalco {
  return e.fixada === null ? e : { ...e, fixada: null };
}

/** Escolha na barra do topo para o número atual de peças; `null` volta ao automático. */
export function escolherPreset(e: EstadoDoPalco, preset: Preset | null): EstadoDoPalco {
  const n = visiveis(e).length;
  const presets = { ...e.presets };
  if (preset === null || !presetsValidos(n).includes(preset)) delete presets[n];
  else presets[n] = preset;
  // escolher uma disposição sem destaque é pedir outra coisa: a fixação cai
  return { ...e, presets, fixada: preset === "foco" || preset === "janelinha" ? e.fixada : null };
}

/** Preset que vale agora: o lembrado para este número de peças, ou o automático. */
export function presetEfetivo(e: EstadoDoPalco): Preset {
  const n = visiveis(e).length;
  const lembrado = e.presets[n];
  // fixada: entrar ou sair live muda o número de peças, mas o destaque que a pessoa fixou continua grande
  if (e.fixada !== null && n >= 2 && visiveis(e).includes(e.fixada)) return lembrado === "janelinha" ? "janelinha" : "foco";
  return lembrado !== undefined && presetsValidos(n).includes(lembrado) ? lembrado : presetAutomatico(n);
}

/** Clique no vídeo de uma peça: Foco nela; na que já é a grande do Foco, volta ao automático. Na Janelinha só troca a grande (e clicar na grande não muda nada). */
export function clicarNaPeca(e: EstadoDoPalco, id: string): EstadoDoPalco {
  if (!visiveis(e).includes(id) || visiveis(e).length < 2) return e;
  const preset = presetEfetivo(e);
  if (preset === "janelinha") return focoMostrado(e) === id ? e : focar(e, id);
  if (preset === "foco" && focoMostrado(e) === id) return escolherPreset(e, null);
  return escolherPreset(focar(e, id), "foco");
}

/** O preset que o palco desenha. Com a grande sem vídeo, a Janelinha vira Foco até ele voltar: as miniaturas cobririam o texto e os botões dela. */
export function presetDoPalco(e: EstadoDoPalco, comVideo: (id: string) => boolean): Preset {
  const preset = presetEfetivo(e);
  const grande = focoMostrado(e);
  return preset === "janelinha" && grande !== null && !comVideo(grande) ? "foco" : preset;
}

/** Em tela cheia só a peça dela entra, ocupando tudo e sem barra (os controles são a janela por cima). */
export function layoutDoEstado(e: EstadoDoPalco, palco: Tamanho, dpr: number, proporcoes?: Readonly<Record<string, number>>, telaCheia: string | null = null, comVideo: (id: string) => boolean = () => true): ResultadoLayout {
  const extra = proporcoes === undefined ? {} : { proporcoes };
  if (telaCheia !== null && e.ids.includes(telaCheia)) return calcularLayout({ ids: [telaCheia], preset: "cheio", foco: telaCheia, barra: 0, ...extra }, palco, dpr);
  return calcularLayout({ ids: visiveis(e), preset: presetDoPalco(e, comVideo), foco: focoMostrado(e), ...extra }, palco, dpr);
}

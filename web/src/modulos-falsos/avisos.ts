// A central do sino e as faixas de mentira. ?avisos=1 abre a central sobre a tela do ?tela=; ?faixas=1 mostra as duas faixas.

import type { EstadoDosAvisos } from "../avisos-modelo";
import type { ModuloFalso } from "./canal";

type Editavel<T> = { -readonly [K in keyof T]: T[K] };

const parametro = (nome: string): string | null => (typeof location === "undefined" ? null : new URLSearchParams(location.search).get(nome));

export const avisosFalso: ModuloFalso<Editavel<EstadoDosAvisos>> = {
  estado: () => ({
    aberta: parametro("avisos") !== null,
    sobre: parametro("tela") ?? "novidades",
    silencio: { ativo: false, texto: "Notificações ligadas", prazos: ["15 minutos", "1 hora", "3 horas", "8 horas", "24 horas", "Até ligar de novo"] },
    atividades: [
      { texto: "Bruno está ao vivo: Stardew Valley", quando: "agora", tipo: "live", grupo: null, novo: true },
      { texto: "Ana começou a assistir você", quando: "há 12 min", tipo: "assistindo", grupo: "Jogatina de sexta", novo: false },
      { texto: "Caio abriu um filme", quando: "ontem", tipo: "filme", grupo: null, novo: false },
      // ?avisos=emote: a linha do dono, que leva ao painel (spec 061)
      ...(parametro("avisos") === "emote" ? [{ texto: "Teteu adicionou :festa:", quando: "há 2 h", tipo: "emote", grupo: null, novo: true, emotesDe: "g1" }] : []),
    ],
    vazio: "Nada por aqui ainda. Quando alguém do grupo entrar ao vivo ou abrir um filme, aparece aqui.",
    temaClaro: false,
    atualizacao: parametro("faixas") === null ? null : {
      texto: "Nova versão do Streemu (0.7.0 · 23/12/2026). Atualiza sozinho quando você não estiver transmitindo nem assistindo.",
      notas: "• Telas novas\n• Correções", botao: "Atualizar agora", ocupado: false,
    },
    diagnostico: parametro("faixas") === null ? null : {
      texto: "O Streemu envia um diagnóstico do app para achar problemas. Sem tela, áudio nem nomes.", detalhe: "O aviso inteiro", desligar: true, saibaMais: true,
    },
  }),
  acoes: {
    silenciar: (e, d) => { e.silencio = { ...e.silencio, ativo: true, texto: `Silenciadas por ${e.silencio.prazos[Number(d["prazo"])]}` }; },
    ligar: (e) => { e.silencio = { ...e.silencio, ativo: false, texto: "Notificações ligadas" }; },
    tema: (e) => { e.temaClaro = !e.temaClaro; },
    fechar: (e) => { e.aberta = false; },
    verEmotes: (e) => { e.aberta = false; },
    atualizar: (e) => { if (e.atualizacao) e.atualizacao = { ...e.atualizacao, botao: "Baixando 40%...", ocupado: true }; },
    "faixa.ok": (e) => { e.diagnostico = null; },
    "faixa.desligar": (e) => { e.diagnostico = null; },
    "faixa.saibaMais": () => {},
    "faixa.politica": () => {},
  },
};

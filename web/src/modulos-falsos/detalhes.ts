import type { EstadoDosDetalhes } from "../contrato";
import type { ModuloFalso } from "./canal";

type Mutavel = { registro: EstadoDosDetalhes["registro"] };

const LINHAS = [
  "13:04:58.120 Diagnóstico: envio confirmado pelo servidor.",
  "13:05:02.431 Firewall ligado na rede atual (privada).",
  "13:05:09.007 Transmissão: captura de monitor iniciada em 1080p60.",
];

/** O módulo `detalhes` de mentira, com textos fictícios. */
export const detalhesFalso: ModuloFalso<Mutavel> = {
  estado: () => ({ registro: null }),
  acoes: {
    registro: (e, dados) => { e.registro = dados["aberto"] === true ? { tecnico: "✓ Diagnóstico em dia: envio confirmado (PC p-1234, sessão s-1)", linhas: LINHAS } : null; },
    previa: () => ({ titulo: "O que é enviado", texto: "Diagnóstico identificado.\n\nVAI SUBIR NO PRÓXIMO ENVIO\n- streemu.log (120 KB): log desta abertura\n\nFICA SÓ NO SEU PC\n- nada" }),
    sobre: () => ({ titulo: "Sobre o diagnóstico do Streemu", texto: "O QUE VAI NO DIAGNÓSTICO\n\nTexto de exemplo." }),
    envio: () => ({ titulo: "O que foi enviado", texto: "Enviado em 08/12/2026 01:40.\nMotivo: você marcou um problema.\nArquivos: streemu.log, eventos.ndjson (842 KB no total)." }),
    apagar: () => ({ apagado: true }),
    saibaMais: () => ({}),
    abrirPasta: () => ({}),
  },
};

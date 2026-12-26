// A tela Mumu de mentira (prova no navegador e testes). ?mumu=dorme começa sem recado novo; ?mumu=falha faz o envio falhar.

import type { EstadoDaMumu } from "../telas/mumu-modelo";
import { ErroDaPonte } from "../ponte";
import { arteDeMentira } from "./arte-de-mentira";
import type { ModuloFalso } from "./canal";

const modo = (): string => (typeof location === "undefined" ? "" : new URLSearchParams(location.search).get("mumu") ?? "");

export const mumuFalso: ModuloFalso<EstadoDaMumu & { enviados: string[] }> = {
  estado: () => ({
    titulo: "Cantinho da Mumu",
    padrao: "Oi! Aqui é a Mumu. Ainda não tenho recado novo, mas passei só para dizer: obrigada por usar o Streemu com a gente.",
    recados: [
      { id: "r2", titulo: "Novidade no filme", texto: "Agora dá para assistir juntos com a fila de filmes. Chama a galera e escolhe o primeiro.", data: "20/12/2026", dataExtenso: "20 de dezembro de 2026", novo: modo() !== "dorme" },
      { id: "r1", titulo: "Recado da Mumu", texto: "Bem-vindos ao cantinho!", data: "01/12/2026", dataExtenso: "1 de dezembro de 2026", novo: false },
    ],
    arte: modo() === "dorme" ? "quarto" : "acenando",
    textoFeedback: "Qualquer opinião serve: o que gostou, o que incomodou, o que faltou. A gente lê tudo com carinho.",
    textoMax: 1000,
    textoRedes: "Siga o Streemu no Instagram para ver as novidades e encontrar quem também usa.",
    enviando: false,
    enviados: [],
  }),
  acoes: {
    "feedback.enviar": (estado, dados) => {
      if (modo() === "falha") return { ok: false, frase: "Não deu para mandar. Confira a internet e tente de novo." };
      estado.enviados.push(String(dados["texto"]));
      return { ok: true, frase: "Recebido! A Mumu agradece e a equipe vai ler." };
    },
    instagram: () => {
      if (modo() === "falha") throw new ErroDaPonte("falhou", "Não deu para abrir o navegador. Procure @streemuapp no Instagram.");
    },
    arte: (_, dados) => ({ nome: dados["nome"], url: dados["nome"] === "quarto" ? arteDeMentira(1280, 720) : arteDeMentira(480, 640) }),
  },
};

// O módulo `minhaconta` de mentira (prova no navegador e testes): conta de exemplo em memória; "excluir" e "sair" só mudam o que a tela mostra.

import type { EstadoDaMinhaConta } from "../perfil-conta-modelo";
import { ErroDaPonte } from "../ponte";
import type { ModuloFalso } from "./canal";

type Estado = { -readonly [K in keyof EstadoDaMinhaConta]: EstadoDaMinhaConta[K] };

const recusa = (frase: string): ErroDaPonte => new ErroDaPonte("valor_invalido", frase);

function semConta(e: Estado): void {
  e.temConta = false;
  e.geracao++;
  e.podeVincular = false;
  e.situacao = "Você não está em uma conta.";
}

export const minhaContaFalsa: ModuloFalso<Estado> = {
  estado: () => ({
    temConta: true, geracao: 1, nome: "Amigo de Exemplo", nomeMaximo: 24, avatar: null, temAvatar: false, usarDiscord: true, participarDiscord: false,
    situacao: "Você entra com e-mail e senha.", podeVincular: true, espera: null, aviso: null, temEndereco: false,
    textos: {
      sairDestePc: "Sai só deste computador.",
      vincular: "Entre também pelo Google.",
      sairDeTodos: "Derruba a sessão em todos os aparelhos.",
      excluir: "Apaga a conta e o que está nela.",
    },
  }),
  acoes: {
    salvarNome(e, dados) {
      const nome = typeof dados["nome"] === "string" ? dados["nome"].trim() : "";
      if (nome === "") throw recusa("Escreva um nome com pelo menos uma letra.");
      if (nome.length > e.nomeMaximo) throw recusa(`O nome tem no máximo ${e.nomeMaximo} letras. Encurte e salve de novo.`);
      e.nome = nome;
      return { ok: true, texto: "Nome salvo." };
    },
    escolherAvatar(e) { e.temAvatar = true; },
    removerAvatar(e) { e.temAvatar = false; e.avatar = null; },
    tentarFoto(e) { e.foto = null; },
    usarDiscord(e, dados) { e.usarDiscord = dados["ligado"] === true; },
    participarDiscord(e, dados) { e.participarDiscord = dados["ligado"] === true; },
    entrar(e) { e.geracao++; e.temConta = true; e.situacao = "Você entra com e-mail e senha."; e.podeVincular = true; },
    sairDestePc: semConta,
    excluir: semConta,
    sairDeTodos(e) { e.espera = "Aguardando o navegador..."; },
    vincular(e) { e.espera = "Aguardando o navegador..."; },
    cancelar(e) { e.espera = null; },
    copiarEndereco: () => ({}),
  },
};

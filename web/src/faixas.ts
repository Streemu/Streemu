// As faixas do topo da casca: versão nova e diagnóstico. Os nós ficam e só o conteúdo muda, para o foco e o "O que mudou" aberto não se perderem a cada estado.

import "./faixas.css";
import type { ControleDosAvisos, EstadoDosAvisos } from "./avisos-modelo";
import { com, el } from "./dom";
import { icone } from "./icones";

export interface Faixas {
  readonly elemento: HTMLElement;
  atualizar(estado: EstadoDosAvisos | undefined): void;
}

function botao(texto: string, classe: string, aoClicar: () => void): HTMLButtonElement {
  const no = com(el("button", `botao ${classe}`.trim(), texto), { type: "button" });
  no.addEventListener("click", aoClicar);
  return no;
}

const escrever = (no: HTMLElement, texto: string): void => { if (no.textContent !== texto) no.textContent = texto; };

export function criarFaixas(controle: Pick<ControleDosAvisos, "agir">): Faixas {
  const textoNovo = el("p", "faixa-texto");
  const instalar = botao("Atualizar agora", "primario", () => controle.agir("atualizar"));
  const notas = el("p", "faixa-notas");
  const mudou = el("details", "faixa-mudou", undefined, [el("summary", "", "O que mudou"), notas]);
  const atualizacao = com(el("section", "faixa-app faixa-nova", undefined, [icone("atualizar", 20), textoNovo, instalar, mudou]), { "aria-label": "Versão nova" });

  const textoDiag = el("p", "faixa-texto");
  const ok = botao("Tudo certo", "primario faixa-par", () => controle.agir("faixa.ok"));
  const desligar = botao("Desligar", "faixa-par", () => controle.agir("faixa.desligar"));
  const saibaMais = botao("Saiba mais", "suave", () => controle.agir("faixa.saibaMais"));
  const politica = botao("Como cuidamos dos seus dados", "faixa-link", () => controle.agir("faixa.politica"));
  const diagnostico = com(el("section", "faixa-app faixa-diag", undefined, [icone("escudo", 20), textoDiag, el("div", "faixa-botoes", undefined, [ok, desligar, saibaMais, politica])]), { "aria-label": "Diagnóstico" });

  atualizacao.hidden = diagnostico.hidden = true;
  const elemento = com(el("div", "faixas", undefined, [atualizacao, diagnostico]), { "aria-live": "polite" });
  elemento.hidden = true;

  return {
    elemento,
    atualizar(estado) {
      const u = estado?.atualizacao ?? null, d = estado?.diagnostico ?? null;
      atualizacao.hidden = u === null;
      if (u !== null) {
        escrever(textoNovo, u.texto);
        escrever(instalar, u.botao);
        instalar.disabled = u.ocupado;
        escrever(notas, u.notas);
        mudou.hidden = u.notas === "";
      }
      diagnostico.hidden = d === null;
      if (d !== null) {
        escrever(textoDiag, d.texto);
        textoDiag.title = d.detalhe;
        desligar.hidden = !d.desligar;
        saibaMais.hidden = !d.saibaMais;
      }
      elemento.hidden = u === null && d === null;
    },
  };
}

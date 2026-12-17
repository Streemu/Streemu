// Só a prova no navegador (?tela=convite): a maquete do cartão de convite da interface nova (spec 053) que a WinForms desenha em MainForm.ConviteInterface.cs, com os mesmos textos
// (ConviteInterfaceNova.cs) e a paleta dos tokens. O app nunca monta esta página: quem ainda não aceitou está na WinForms.
import { com, el } from "./dom";

export const CONVITE = {
  titulo: "Interface nova",
  texto: "Visual novo, fichário de insígnias e nível. Dá para voltar quando quiser.",
  aceitar: "Quero testar",
  recusar: "Agora não",
  reiniciando: "O app vai reiniciar...",
} as const;

export function montarProvaDoConvite(raiz: HTMLElement): void {
  const texto = el("p", "t-corpo", CONVITE.texto);
  const aceitar = com(el("button", "botao grande primario", CONVITE.aceitar), { type: "button" });
  const recusar = com(el("button", "botao grande", CONVITE.recusar), { type: "button" });
  const cartao = com(el("section", "cartao convite-prova", undefined, [el("h2", "t-secao", CONVITE.titulo), texto, el("div", "convite-prova-botoes", undefined, [aceitar, recusar])]), {
    role: "dialog", "aria-label": CONVITE.titulo,
  });
  const fundo = el("div", "convite-prova-fundo", undefined, [cartao]);
  aceitar.addEventListener("click", () => { texto.textContent = CONVITE.reiniciando; aceitar.disabled = recusar.disabled = true; });
  recusar.addEventListener("click", () => { cartao.hidden = true; });
  raiz.replaceChildren(fundo);
  aceitar.focus();
}

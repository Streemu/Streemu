// A entrada (sem conta): a tela cheia, a primeira impressão do app. Arte de um lado, ação do outro; o estado e os textos de resposta vêm do módulo `entrada` (Ui/Web/ContaDaPonte.cs),
// como na EntradaView do WinForms. Sai da tela = desmonta: o código digitado some.

import "./entrada.css";
import { com, el } from "../dom";
import type { Motor } from "../contrato";
import { ErroDaPonte } from "../ponte";
import { erroComTentar, esqueleto } from "./base";
import { apagar, CASAS, codigoDe, deveEnviarSozinho, digitar, escrever, vazias, type Casas, type EstadoDaEntrada } from "./entrada-modelo";
import type { TelaWeb } from "./tipos";

const frase = (e: unknown): string => (e instanceof ErroDaPonte ? e.frase : "Não consegui falar com o app. Reabra o Streemu e tente de novo.");

function montar(elemento: HTMLElement, motor: Motor): () => void {
  const modulo = motor.modulo<EstadoDaEntrada>("entrada");
  let estado: EstadoDaEntrada | undefined;
  let digitos = vazias();
  let ultimoEnviado = "";
  let passoMostrado = 0;
  let pedindo = false;
  let morta = false;

  const titulo = el("h1", "entrada-titulo", "Boas-vindas ao Streemu");
  const dica = com(el("p", "entrada-dica"), { id: "entrada-dica", "aria-live": "polite" });
  const casas: HTMLInputElement[] = [];
  const grupo = com(el("div", "entrada-casas"), { role: "group", "aria-labelledby": "entrada-rotulo", "aria-describedby": "entrada-dica" });
  for (let i = 0; i < CASAS; i++) {
    const casa = com(el("input", "campo entrada-casa"), { type: "text", inputmode: "numeric", pattern: "[0-9]*", autocomplete: i === 0 ? "one-time-code" : "off", "aria-label": `Dígito ${i + 1} de ${CASAS}` });
    casa.addEventListener("input", () => aplicar(digitar(digitos, i, casa.value)));
    casa.addEventListener("paste", (e) => { e.preventDefault(); aplicar(escrever(digitos, i, e.clipboardData?.getData("text") ?? "")); });
    casa.addEventListener("focus", () => casa.select());
    casa.addEventListener("keydown", (e) => {
      if (e.key === "Backspace") { e.preventDefault(); aplicar(apagar(digitos, i)); return; }
      if (e.key === "ArrowLeft" || e.key === "ArrowRight") { e.preventDefault(); casas[Math.max(0, Math.min(CASAS - 1, i + (e.key === "ArrowLeft" ? -1 : 1)))]?.focus(); }
    });
    casas.push(casa);
    grupo.append(casa);
  }
  const campo = el("div", "entrada-campo", undefined, [com(el("span", "rotulo", "Código de acesso"), { id: "entrada-rotulo" }), grupo]);

  const entrar = com(el("button", "botao grande primario entrada-botao", "Entrar no Streemu"), { type: "submit" });
  const copiar = com(el("button", "botao grande", "Copiar endereço"), { type: "button" });
  const outro = com(el("button", "entrada-link entrada-outro", "Pedir outro código"), { type: "button" });
  const formulario = com(el("form", "entrada-form", undefined, [campo, dica, entrar, copiar, outro]), { novalidate: "" });
  const site = com(el("button", "entrada-link", "Criar no site"), { type: "button" });
  const privacidade = com(el("button", "entrada-link", "Privacidade"), { type: "button" });

  // no navegador a entrada é a porta do site: o caminho para instalar o app fica à vista
  const baixar = motor.temApp() ? [] : [com(el("a", "entrada-link", "Baixar o app"), { href: "/baixar/instalador" })];
  const painel = el("div", "entrada-acao", undefined, [
    el("p", "entrada-olho", "Seu espaço para jogar junto"),
    titulo,
    el("p", "entrada-frase", "Chega aí! Junte-se à galera!"),
    formulario,
    el("p", "entrada-conta", undefined, [el("span", "", "Ainda não tem conta? "), site]),
    el("footer", "entrada-rodape", undefined, [el("span", "", "Uma conta para você e seus amigos se acharem."), privacidade, ...baixar]),
  ]);
  const tela = el("div", "entrada", undefined, [com(el("div", "entrada-arte", undefined, [el("div", "entrada-mumu")]), { "aria-hidden": "true" }), painel]);

  function mostrarErroLocal(e: unknown): void { dica.textContent = frase(e); dica.classList.add("erro"); }

  function pedir(acao: string, dados: object = {}): Promise<unknown> {
    return modulo.acao(acao, dados).catch((e) => { if (!morta) mostrarErroLocal(e); });
  }

  /** Uma ação que o app demora a responder: sem segundo pedido no meio. */
  async function pedirUmaVez(acao: string, dados: object = {}): Promise<void> {
    if (pedindo) return;
    pedindo = true;
    desenharBotoes();
    try { await pedir(acao, dados); }
    finally { pedindo = false; if (!morta) desenharBotoes(); }
  }

  function enviarCodigo(): void {
    const codigo = codigoDe(digitos);
    if (codigo === "") { void pedirUmaVez("entrar"); return; }
    ultimoEnviado = codigo;
    void pedirUmaVez("codigo", { codigo });
  }

  function limparCasas(): void {
    digitos = vazias();
    ultimoEnviado = "";
    for (const casa of casas) casa.value = "";
  }

  function aplicar(c: Casas): void {
    digitos = [...c.digitos];
    casas.forEach((casa, i) => { casa.value = digitos[i] ?? ""; });
    casas[c.foco]?.focus();
    if (estado !== undefined && !pedindo && deveEnviarSozinho(digitos, estado, ultimoEnviado)) enviarCodigo();
  }

  function desenharBotoes(): void {
    const ocupado = pedindo || estado?.ocupado === true;
    entrar.disabled = ocupado;
    entrar.setAttribute("aria-busy", String(ocupado));
    outro.disabled = ocupado;
  }

  function desenhar(e: EstadoDaEntrada): void {
    estado = e;
    if (tela.parentElement === null) elemento.replaceChildren(tela);
    campo.hidden = e.passo !== 2;
    dica.textContent = e.dica?.texto ?? "";
    dica.classList.toggle("erro", e.dica?.erro === true);
    copiar.hidden = !e.temEndereco;
    outro.hidden = e.passo !== 2;
    desenharBotoes();
    if (e.passo === passoMostrado) return;
    passoMostrado = e.passo;
    if (e.passo === 2) { casas[0]?.focus(); return; }
    limparCasas();
    entrar.focus();
  }

  formulario.addEventListener("submit", (ev) => { ev.preventDefault(); enviarCodigo(); });
  site.addEventListener("click", () => void pedirUmaVez("entrar"));
  privacidade.addEventListener("click", () => void pedir("privacidade"));
  outro.addEventListener("click", () => { limparCasas(); casas[0]?.focus(); void pedirUmaVez("entrar"); });
  copiar.addEventListener("click", () => {
    void modulo.acao("copiarEndereco").then(() => { if (!morta) { dica.textContent = "Endereço copiado. Cole no navegador e entre por lá."; dica.classList.remove("erro"); } }, (e) => { if (!morta) mostrarErroLocal(e); });
  });

  const soltar = modulo.aoMudar((e) => { if (!morta) desenhar(e); });
  const carregando = setTimeout(() => { if (estado === undefined && !morta) elemento.replaceChildren(esqueleto(2)); }, 150);
  const ler = (): void => {
    modulo.obter().then((e) => { if (!morta) desenhar(e); }, (e) => { if (!morta) elemento.replaceChildren(erroComTentar(e, ler, { telaInteira: true })); });
  };
  ler();

  return () => {
    morta = true;
    clearTimeout(carregando);
    soltar();
    for (const casa of casas) casa.value = "";
    digitos = vazias();
    elemento.replaceChildren();
  };
}

export const telaEntrada: TelaWeb = {
  nome: "entrada",
  politica: "desmontar",
  criar({ motor }) {
    const elemento = el("div", "entrada-pagina");
    let desmontar: (() => void) | null = null;
    return {
      elemento,
      abrir() { desmontar ??= montar(elemento, motor); },
      desmontar() { desmontar?.(); desmontar = null; },
    };
  },
};

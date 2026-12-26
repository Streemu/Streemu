// O Perfil das Configurações que não é insígnia: nome da conta com a prévia "como seus amigos veem", avatar, Discord e conta. Os nós são montados uma vez e atualizados no lugar
// (um aviso do app nunca tira o foco nem o que está sendo digitado). Perguntas de "sair" e "excluir" são do app (diálogo dele); a página só pede.

import "./perfil-conta.css";
import { com, el } from "./dom";
import { ErroDaPonte } from "./ponte";
import type { Modulo } from "./modulo";
import { semImagem } from "./perfil-pecas";
import { erroComTentar } from "./telas/base";
import { botoesDaFoto, inicialDoNome, podeSalvarNome, problemaDoNome, semModulo, textoDoCampo, type EstadoDaMinhaConta } from "./perfil-conta-modelo";

export interface ContaDoPerfil {
  /** Nome e avatar (antes do cartão e dos amigos). */
  readonly topo: HTMLElement;
  /** Discord e conta (depois). */
  readonly rodape: HTMLElement;
  /** A categoria ficou à vista: lê o estado (os avisos do app atualizam depois). */
  mostrar(): void;
  /** A cor do nome na prévia (a do cartão). */
  definirCor(cor: string | null): void;
  desmontar(): void;
}

const frase = (e: unknown): string => (e instanceof ErroDaPonte ? e.frase : "Não consegui falar com o app. Saia e volte para esta tela.");

function botao(texto: string, classe = ""): HTMLButtonElement {
  return com(el("button", classe === "" ? "botao grande" : `botao grande ${classe}`, texto), { type: "button" });
}

function cartao(titulo: string, filhos: readonly Node[], classe = ""): HTMLElement {
  return el("section", classe === "" ? "conta-cartao" : `conta-cartao ${classe}`, undefined, [el("h3", "t-secao", titulo), ...filhos]);
}

function chave(rotulo: string, nota: string, id: string, aoMudar: (ligado: boolean) => void): { linha: HTMLElement; botao: HTMLButtonElement } {
  const idRotulo = `conta-${id}`, idNota = `${idRotulo}-nota`;
  const b = com(el("button", "interruptor"), { type: "button", role: "switch", "aria-checked": "false", "aria-labelledby": idRotulo, "aria-describedby": idNota, "data-conta": id });
  b.addEventListener("click", () => aoMudar(b.getAttribute("aria-checked") !== "true"));
  const textos = el("div", "conta-chave-textos", undefined, [com(el("span", "conta-chave-rotulo", rotulo), { id: idRotulo }), com(el("span", "t-apoio", nota), { id: idNota })]);
  return { linha: el("div", "conta-chave", undefined, [textos, b]), botao: b };
}

export function criarContaDoPerfil(modulo: Modulo<EstadoDaMinhaConta>): ContaDoPerfil {
  let estado: EstadoDaMinhaConta | null = null;
  let nomeAnterior: string | null = null;
  let geracao: number | null = null;
  let falha: HTMLElement | null = null;
  let salvando = false;
  let cor: string | null = null;

  const topo = el("div", "conta-bloco");
  const rodape = el("div", "conta-bloco");
  topo.hidden = true;
  rodape.hidden = true;

  // ---------------------------------------------------------------- nome e avatar
  const imagem = com(el("img", "conta-avatar-imagem"), { alt: "", width: "88", height: "88" });
  const inicial = el("span", "conta-avatar-inicial");
  const avatar = com(el("div", "conta-avatar", undefined, [imagem, inicial]), { "aria-hidden": "true" });
  imagem.addEventListener("error", () => semImagem(imagem, inicial));
  const campo = com(el("input", "campo"), { type: "text", id: "conta-nome", autocomplete: "off", spellcheck: "false", "data-foco": "nome" });
  const salvar = com(el("button", "botao grande primario", "Salvar"), { type: "submit" });
  const previa = el("span", "nome conta-previa-nome");
  const recado = com(el("p", "conta-recado"), { "aria-live": "polite" });
  const escolher = botao("Escolher imagem");
  const remover = botao("Remover");
  const fotoTexto = com(el("span", "conta-recado"), { "aria-live": "polite" });
  const fotoTentar = botao("Tentar de novo");
  const fotoLinha = el("div", "conta-foto", undefined, [fotoTexto, fotoTentar]);
  const formulario = com(el("form", "conta-nome-linha", undefined, [campo, salvar]), { novalidate: "" });
  const cartaoDoNome = cartao("Seu nome", [el("div", "conta-identidade", undefined, [
    avatar,
    el("div", "conta-identidade-textos", undefined, [
      com(el("label", "rotulo", "Nome da conta"), { for: "conta-nome" }),
      formulario,
      el("p", "conta-previa", undefined, [el("span", "t-apoio", "Como seus amigos veem: "), previa]),
      el("p", "t-apoio", "É o nome da sua conta, em todos os aparelhos. Sem imagem, aparece a inicial."),
      el("div", "conta-botoes", undefined, [escolher, remover]),
      fotoLinha,
      recado,
    ]),
  ])]);
  topo.append(cartaoDoNome);

  // ---------------------------------------------------------------- Discord
  const discordAvatar = chave("Usar meu avatar do Discord", "Mostra a foto da sua conta do Discord quando você não escolheu uma imagem.", "discord-avatar", (ligado) => void pedir("usarDiscord", { ligado }));
  const discordParticipar = chave("Botão Participar sem abrir o navegador", "Experimental: você e quem entra na sua live precisam estar nesta versão do Streemu.", "discord-participar", (ligado) => void pedir("participarDiscord", { ligado }));

  // ---------------------------------------------------------------- conta
  const situacao = el("p", "conta-situacao");
  const entrar = botao("Entrar ou criar conta", "primario");
  const sairDestePc = botao("Sair deste PC");
  const vincular = botao("Vincular o Google");
  const sairDeTodos = botao("Sair de todos os dispositivos");
  const excluir = botao("Excluir minha conta", "perigo");
  const textoSair = el("p", "t-apoio"), textoVincular = el("p", "t-apoio"), textoTodos = el("p", "t-apoio"), textoExcluir = el("p", "t-apoio");
  const linha = (b: HTMLButtonElement, texto: HTMLElement): HTMLElement => el("div", "conta-acao", undefined, [b, texto]);
  const linhaSair = linha(sairDestePc, textoSair), linhaVincular = linha(vincular, textoVincular), linhaTodos = linha(sairDeTodos, textoTodos);
  const espera = el("p", "conta-espera-texto");
  const cancelar = botao("Cancelar");
  const cartaoEspera = com(el("div", "conta-espera", undefined, [espera, cancelar]), { role: "status" });
  const aviso = com(el("p", "conta-recado"), { "aria-live": "polite" });
  const copiar = botao("Copiar endereço");
  const perigo = cartao("Zona de perigo", [linha(excluir, textoExcluir)], "conta-perigo");
  const discord = cartao("Discord", [discordAvatar.linha, discordParticipar.linha]);
  rodape.append(
    discord,
    cartao("Conta", [situacao, el("div", "conta-botoes", undefined, [entrar]), cartaoEspera, aviso, el("div", "conta-botoes", undefined, [copiar]), linhaSair, linhaVincular, linhaTodos]),
    perigo,
  );

  function dizer(no: HTMLElement, texto: string, erro: boolean): void {
    no.textContent = texto;
    no.classList.toggle("erro", erro);
  }

  function desenharNome(): void {
    if (estado === null) return;
    salvar.disabled = !podeSalvarNome(campo.value, estado, salvando);
    const digitado = campo.value.trim();
    previa.textContent = digitado === "" ? estado.nome : digitado;
    if (cor === null) delete previa.dataset["cor"];
    else previa.dataset["cor"] = cor;
    inicial.textContent = inicialDoNome(previa.textContent);
    const problema = digitado === estado.nome ? null : problemaDoNome(campo.value, estado.nomeMaximo);
    campo.setAttribute("aria-invalid", String(problema !== null && campo.value !== ""));
  }

  function desenhar(e: EstadoDaMinhaConta): void {
    estado = e;
    falha?.remove();
    falha = null;
    cartaoDoNome.hidden = false;
    topo.hidden = false;
    rodape.hidden = false;
    campo.maxLength = e.nomeMaximo;
    campo.disabled = !e.temConta;
    const texto = textoDoCampo(campo.value, nomeAnterior, e.nome, geracao === null || geracao === e.geracao);
    geracao = e.geracao;
    if (campo.value !== texto) campo.value = texto;
    nomeAnterior = e.nome;
    imagem.hidden = e.avatar === null;
    inicial.hidden = e.avatar !== null;
    if (e.avatar !== null && imagem.getAttribute("src") !== e.avatar) imagem.setAttribute("src", e.avatar);
    const botoes = botoesDaFoto(e);
    remover.disabled = botoes.remover;
    if (botoes.escolherETentar !== null) escolher.disabled = fotoTentar.disabled = botoes.escolherETentar;
    fotoLinha.hidden = !e.foto;
    fotoTexto.textContent = e.foto?.texto ?? "";
    fotoTentar.hidden = e.foto?.tentar !== true;
    discordAvatar.botao.setAttribute("aria-checked", String(e.usarDiscord));
    discordParticipar.botao.setAttribute("aria-checked", String(e.participarDiscord));

    const esperando = e.espera !== null;
    situacao.textContent = e.situacao;
    entrar.parentElement!.hidden = e.temConta;
    linhaSair.hidden = linhaTodos.hidden = perigo.hidden = !e.temConta;
    discord.hidden = e.navegador === true;
    if (e.navegador === true) perigo.hidden = true;
    sairDestePc.textContent = e.navegador === true ? "Sair" : "Sair deste PC";
    escolher.parentElement!.hidden = e.semFoto === true;
    linhaVincular.hidden = !e.podeVincular;
    textoSair.textContent = e.textos.sairDestePc;
    textoVincular.textContent = e.textos.vincular;
    textoTodos.textContent = e.textos.sairDeTodos;
    textoExcluir.textContent = e.textos.excluir;
    for (const b of [sairDestePc, vincular, sairDeTodos, excluir]) b.disabled = esperando;
    cartaoEspera.hidden = !esperando;
    espera.textContent = e.espera ?? "";
    dizer(aviso, e.aviso?.texto ?? "", e.aviso?.erro === true);
    copiar.parentElement!.hidden = !e.temEndereco;
    desenharNome();
  }

  // quem desiste por demora é o app (o prazo dele não conta enquanto a pessoa responde a uma pergunta)
  async function pedir(acao: string, dados: object = {}, onde: HTMLElement = recado): Promise<Record<string, unknown> | null> {
    dizer(onde, "", false);
    try { return await modulo.acao<Record<string, unknown>>(acao, dados); }
    catch (e) { dizer(onde, frase(e), true); return null; }
  }

  async function salvarNome(): Promise<void> {
    if (estado === null || !podeSalvarNome(campo.value, estado, salvando)) return;
    salvando = true;
    desenharNome();
    const enviado = campo.value.trim();
    const r = await pedir("salvarNome", { nome: enviado });
    salvando = false;
    if (r !== null && r["ok"] === true && estado !== null && campo.value.trim() === enviado) campo.value = estado.nome; // salvo: o rascunho acabou (o servidor pode ter ajeitado os espaços)
    if (r !== null && typeof r["texto"] === "string") dizer(recado, r["texto"], r["ok"] !== true);
    desenharNome();
  }

  async function pedirDaFoto(acao: string): Promise<void> {
    const r = await pedir(acao);
    if (r !== null && typeof r["aviso"] === "string") dizer(recado, r["aviso"], r["erro"] === true);
  }

  async function escolherAvatar(): Promise<void> {
    escolher.disabled = true;
    await pedirDaFoto("escolherAvatar");
    escolher.disabled = estado?.ocupada === true;
  }

  campo.addEventListener("input", () => { dizer(recado, "", false); desenharNome(); });
  campo.addEventListener("keydown", (e) => { if (e.key === "Escape" && estado !== null) { campo.value = estado.nome; desenharNome(); } });
  formulario.addEventListener("submit", (e) => { e.preventDefault(); void salvarNome(); });
  escolher.addEventListener("click", () => void escolherAvatar());
  remover.addEventListener("click", () => void pedirDaFoto("removerAvatar"));
  fotoTentar.addEventListener("click", () => void pedirDaFoto("tentarFoto"));
  entrar.addEventListener("click", () => void pedir("entrar", {}, aviso));
  sairDestePc.addEventListener("click", () => void pedir("sairDestePc", {}, aviso));
  vincular.addEventListener("click", () => void pedir("vincular", {}, aviso));
  sairDeTodos.addEventListener("click", () => void pedir("sairDeTodos", {}, aviso));
  excluir.addEventListener("click", () => void pedir("excluir", {}, aviso));
  cancelar.addEventListener("click", () => void pedir("cancelar", {}, aviso));
  copiar.addEventListener("click", () => void pedir("copiarEndereco", {}, aviso).then((r) => { if (r !== null) dizer(aviso, "Endereço copiado. Cole no navegador.", false); }));

  function mostrar(): void {
    modulo.obter().then(desenhar, (e) => {
      if (semModulo(e)) { topo.hidden = true; rodape.hidden = true; return; } // o motor do navegador não tem o módulo: a seção some
      if (estado !== null) return; // o que já está desenhado continua valendo
      falha?.remove();
      falha = erroComTentar(e, mostrar);
      cartaoDoNome.hidden = true;
      topo.hidden = false;
      topo.append(falha);
    });
  }

  const soltar = modulo.aoMudar(desenhar);
  return {
    topo,
    rodape,
    mostrar,
    definirCor(nova) { cor = nova; desenharNome(); },
    desmontar() { soltar(); },
  };
}

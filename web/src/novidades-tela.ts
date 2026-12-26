import type { Motor, RespostaNovidades } from "./contrato";
import { frase } from "./config-tela";
import { el, idDaVersao } from "./dom";
import { cartaoDaVersao } from "./novidades-leitura";
import { marcarEscolhida, montarIndice, montarPilulas } from "./novidades-navegacao";
import { marcaDaTela } from "./telas/base";

const TITULO = "Novidades";
const APOIO = "O que mudou em cada versão do Streemu. Tudo aqui já está no seu app.";
const APOIO_NO_NAVEGADOR = "O que mudou em cada versão do Streemu.";

/** No navegador o botão não tem app por trás (a página já é a versão do site): fica desabilitado e a frase, visível, diz o porquê. */
const MOTIVO_SEM_ATUALIZACAO = "Aqui não dá para procurar: o app é que se atualiza.";

/** O que o botão chama: o motor que procura, ou nulo quando este motor não procura. */
type Procurar = (() => Promise<void>) | null;

function botaoAtualizacao(procurar: Procurar): HTMLButtonElement {
  const botao = el("button", "botao", "Procurar atualização");
  botao.type = "button";
  if (procurar === null) {
    botao.disabled = true;
    botao.title = MOTIVO_SEM_ATUALIZACAO;
    return botao;
  }
  let recusa: HTMLElement | null = null; // a frase da recusa, numa legenda ao lado do botão; some no próximo clique
  botao.addEventListener("click", () => {
    if (botao.disabled) return;
    botao.disabled = true;
    botao.textContent = "Procurando...";
    recusa?.remove();
    recusa = null;
    // o app mostra o resultado nos avisos dele; se recusar, a frase dele fica à vista (não derruba a tela) e o botão volta
    void procurar()
      .catch((e: unknown) => {
        recusa = el("span", "legenda", frase(e));
        recusa.setAttribute("role", "status");
        botao.after(recusa);
      })
      .finally(() => { botao.disabled = false; botao.textContent = "Procurar atualização"; });
  });
  return botao;
}

function cartaoSuaVersao(instalada: string, procurar: Procurar): HTMLElement {
  const filhos = [el("div", "legenda", "SUA VERSÃO"), el("div", "sua-versao-rotulo mono", instalada), botaoAtualizacao(procurar)];
  if (procurar === null) filhos.push(el("p", "legenda", MOTIVO_SEM_ATUALIZACAO)); // visível: o title do botão desabilitado não aparece com o mouse
  return el("aside", "cartao-sua-versao", undefined, filhos);
}

function faixaVersao(instalada: string, procurar: Procurar): HTMLElement {
  const lado: HTMLElement[] = [botaoAtualizacao(procurar)];
  if (procurar === null) lado.unshift(el("span", "legenda faixa-motivo", MOTIVO_SEM_ATUALIZACAO)); // visível também aqui (880 a 1179 px): o title do botão desabilitado não aparece
  return el("div", "faixa", undefined, [el("span", "faixa-texto", `Versão ${instalada}`), el("div", "faixa-lado", undefined, lado)]);
}

export function chavesNovas(r: RespostaNovidades): Set<string> {
  const vistas = new Set(r.vistas ?? []);
  // vistas === null é a primeira abertura: o motor ainda não registrou nada, então nada é "novo".
  if (r.vistas === null) return new Set();
  return new Set(r.versoes.flatMap((v) => v.itens.map((i) => i.chave)).filter((c) => !vistas.has(c)));
}

/** O app destaca com borda o primeiro cartão que for "Não lançado" ou a versão instalada (NovidadesLeitura.cs:233). */
function rotuloDoCartaoAtual(r: RespostaNovidades): string | undefined {
  return r.versoes.find((v) => v.rotulo === "Não lançado" || v.rotulo === r.versaoInstalada)?.rotulo;
}

function escolherVersao(raiz: HTMLElement, rotulo: string): void {
  marcarEscolhida(raiz, rotulo);
  document.getElementById(idDaVersao(rotulo))?.scrollIntoView({ block: "start" });
}

/** `noApp` falso (navegador): não há versão instalada nem o que procurar, então o cartão e a faixa de versão nem aparecem. */
function montarCorpo(r: RespostaNovidades, raiz: HTMLElement, procurar: Procurar, noApp: boolean): HTMLElement {
  const novas = chavesNovas(r);
  const ctx = { versaoInstalada: r.versaoInstalada, novas, rotuloAtual: rotuloDoCartaoAtual(r) };
  const escolher = (rotulo: string): void => escolherVersao(raiz, rotulo);
  const leitura = el("main", "leitura", undefined, r.versoes.map((v) => cartaoDaVersao(v, ctx)));
  leitura.tabIndex = 0;
  const lateral = el("div", "lateral", undefined, [cartaoSuaVersao(r.versaoInstalada, procurar)]);
  return el("div", "area", undefined, [
    montarPilulas(r.versoes, escolher),
    montarIndice(r.versoes, r.versaoInstalada, novas, escolher),
    el("div", "coluna-leitura", undefined, noApp ? [faixaVersao(r.versaoInstalada, procurar), leitura] : [leitura]),
    ...(noApp ? [lateral] : []),
  ]);
}

function desenhar(raiz: HTMLElement, resposta: RespostaNovidades, procurar: Procurar, noApp: boolean): void {
  const cabecalho = el("header", "pagina-cabecalho", undefined, [marcaDaTela("novidades", [
    el("h1", "pg-titulo pagina-titulo", TITULO),
    el("p", "pg-apoio", noApp ? APOIO : APOIO_NO_NAVEGADOR),
  ])]);
  raiz.replaceChildren(cabecalho, montarCorpo(resposta, raiz, procurar, noApp));
  marcarEscolhida(raiz, resposta.versoes[0]?.rotulo ?? "");
}

/** A tela mudou de verdade desde o último desenho? (só as vistas e a versão mudam entre duas entradas na tela; evita refazer a página e perder a rolagem à toa). */
export function mudouDesdeODesenho(antes: RespostaNovidades, agora: RespostaNovidades): boolean {
  return JSON.stringify([antes.versaoInstalada, antes.vistas, antes.versoes.length]) !== JSON.stringify([agora.versaoInstalada, agora.vistas, agora.versoes.length]);
}

/**
 * A leitura que desenha a tela. Leituras podem se cruzar (a primeira ainda pendente quando a pessoa volta à tela): cada uma ganha um número, e o resultado de uma leitura mais velha
 * que a já desenhada é descartado. Erro: só sobe se nada foi desenhado ainda (quem chama mostra o aviso); com a tela já boa, uma leitura que falha não a troca pelo erro.
 */
export function criarCarregador(
  obter: () => Promise<RespostaNovidades>,
  desenharNova: (r: RespostaNovidades) => void,
): () => Promise<void> {
  let atual: RespostaNovidades | null = null;
  let iniciadas = 0;
  let aplicada = 0;
  return async () => {
    const minha = ++iniciadas;
    let nova: RespostaNovidades;
    try { nova = await obter(); }
    catch (e) { if (atual === null) throw e; return; }
    if (minha < aplicada) return; // chegou depois de uma leitura mais nova já desenhada
    aplicada = minha;
    if (atual !== null && !mudouDesdeODesenho(atual, nova)) return;
    atual = nova;
    desenharNova(nova);
  };
}

/**
 * Desenha as Novidades. A página NÃO marca nada como visto ao abrir: no app, quem marca é o C#, quando a pessoa SAI da tela (a mesma regra da tela WinForms; as bolinhas de "novo"
 * ficam enquanto ela lê). Ao voltar para a tela o app avisa (`novidades.aberta`): ela pergunta de novo e só se redesenha se as vistas mudaram.
 * (O `visibilitychange` não serve: medido na WebView2, o `visibilityState` segue `visible` com o host escondido.)
 */
export async function montarNovidades(raiz: HTMLElement, motor: Motor): Promise<void> {
  const procurar: Procurar = motor.podeProcurarAtualizacao() ? () => motor.procurarAtualizacao() : null;
  const carregar = criarCarregador(() => motor.novidadesObter(), (nova) => desenhar(raiz, nova, procurar, motor.temApp()));
  // O ouvinte entra ANTES do primeiro await: uma abertura que chegue durante a primeira leitura não se perde, e se a primeira leitura falhar, voltar à tela tenta de novo
  // (quem chama mostra a falha dentro de `raiz`; o desenho seguinte a troca pela tela).
  motor.aoAbrirNovidades(() => { void carregar().catch(() => { /* sem resposta agora: fica o que já está na tela */ }); });
  await carregar();
}

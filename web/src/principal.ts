import "./estilo.css";
import { montarConfiguracoes } from "./config-tela";
import type { ModoDeTema, Motor, VersaoNovidades } from "./contrato";
import { el } from "./dom";
import { armazemDoNavegador } from "./armazem-web";
import { criarMotorFalso } from "./motor-falso";
import { criarMotorWeb } from "./motor-web";
import gerado from "./novidades.gerado.json";
import { iniciarMotorPonte } from "./motor-ponte";
import { montarNovidades } from "./novidades-tela";
import { ErroDaPonte, criarPonte, transporteWebview2 } from "./ponte";
import { montarVitrine } from "./vitrine";

// Parâmetros só para a prova no navegador (motor falso): ?tema=claro|escuro|auto, ?vistas=pares|nenhuma (pares = o mesmo estado das fotos do app),
// ?tela=novidades|configuracoes|vitrine (a vitrine dos componentes é a F4; as Configurações, a F6) e ?casca=app (o que a casca do app já marca no HTML que entrega: nunca arranjo de celular).
function lerParametros(): { tema: ModoDeTema | null; vistas: string | null; tela: string; casca: string | null } {
  const q = new URLSearchParams(location.search);
  const tema = q.get("tema");
  return {
    tema: tema === "claro" || tema === "escuro" || tema === "auto" ? tema : null,
    vistas: q.get("vistas"),
    tela: q.get("tela") ?? "novidades",
    casca: q.get("casca"),
  };
}

/** A versão desta página, que ela diz ao app em `app.iniciar` (CONTRATO 3.1). */
const VERSAO_UI = "048-f6";

/** A versão instalada que o motor falso mostra (a mesma das Novidades de prova). */
const VERSAO_DE_PROVA = "0.6.0";

/**
 * Dentro do app a página fala com o app pela ponte; fora dele (navegador, host de prova, testes) usa o motor falso. Só `window.chrome.webview` não basta: o host de prova das fotos também é um
 * WebView2, sem ponte nenhuma. O que distingue o app é a casca ter entregado o HTML com o raiz já marcado `data-casca="app"` (RecursosWeb.PaginaDaCasca); o `?casca=app` da prova só é lido depois.
 */
function dentroDoApp(): boolean {
  return document.documentElement.dataset["casca"] === "app" && (globalThis as { chrome?: { webview?: unknown } }).chrome?.webview !== undefined;
}

function mostrarFalha(raiz: HTMLElement, titulo: string, erro: unknown): void {
  const frase = erro instanceof ErroDaPonte ? erro.frase : "Não consegui falar com o app. Saia e volte para esta tela; se continuar, reabra o Streemu.";
  const aviso = el("p", "pagina-apoio", `Não deu para abrir ${titulo}. ${frase}`);
  aviso.setAttribute("role", "alert");
  raiz.replaceChildren(aviso);
}

/** O que a tela monta depois do início: o motor, a versão que o app disse e a tela da casca à vista (nula = Novidades, a primeira da casca). */
type Seguir = (motor: Motor, versaoApp: string, tela: string | null) => Promise<void>;

/**
 * Dentro do app: o `app.iniciar` pode falhar (o app ainda subindo, prazo). Os ouvintes de `novidades.aberta` e de `tela.aberta` entram ANTES dele e, enquanto a página está no aviso de falha, voltar a
 * qualquer tela tenta o início de novo (o `app.iniciar` devolve a tela de agora); sem isso o aviso ficaria até reabrir o app.
 */
async function iniciarNoApp(raiz: HTMLElement, seguir: Seguir): Promise<void> {
  const ponte = criarPonte(transporteWebview2());
  let falhou = false;
  let tentando = false;
  const tentar = async (): Promise<void> => {
    if (tentando) return;
    tentando = true;
    try {
      const { motor, versaoApp, tela } = await iniciarMotorPonte(ponte, VERSAO_UI);
      falhou = false;
      await seguir(motor, versaoApp, tela);
    } catch (e) {
      falhou = true;
      mostrarFalha(raiz, "esta tela", e);
    } finally { tentando = false; }
  };
  const reabriu = (): void => { if (falhou) void tentar(); };
  ponte.aoEvento("novidades.aberta", reabriu);
  ponte.aoEvento("tela.aberta", reabriu);
  await tentar();
}

async function iniciar(): Promise<void> {
  const { tema, vistas, tela, casca } = lerParametros();
  const raiz = document.getElementById("raiz");
  if (!raiz) throw new Error("Elemento #raiz ausente no index.html; esperado <div id=\"raiz\">.");
  const noApp = dentroDoApp(); // antes de ler o ?casca=app da prova: só a marca do HTML da casca vale
  if (casca === "app") document.documentElement.dataset["casca"] = "app";
  if (noApp) {
    // No app o tema é o da Aparência (já resolvido pelo C#, sem "auto") e a casca já marcou data-casca="app" no HTML.
    await iniciarNoApp(raiz, (motor, versaoApp, telaDoApp) => montarTela(raiz, motor, versaoApp, telaDoApp ?? "novidades"));
    return;
  }
  if (motorWebPedido()) { // o navegador de verdade (T12 do plano 045): a página do site marca data-motor="web"; ?motor=web serve para tentar localmente
    await montarTela(raiz, criarMotorWeb({ armazem: armazemDoNavegador(), versoes: gerado as unknown as readonly VersaoNovidades[] }), VERSAO_UI, tela);
    return;
  }
  // Sem tema pedido, a vitrine segue o sistema (Automático); as telas seguem escuras, como as fotos do T7.
  await montarTela(raiz, criarMotorFalso(vistas, tema ?? (tela === "vitrine" ? "auto" : "escuro")), VERSAO_DE_PROVA, tela);
}

/** Motor do navegador em vez do falso. O falso continua o padrão: as fotos e as provas (`capturar.ps1`, `comparar-motores.mjs`) dependem dele. */
function motorWebPedido(): boolean {
  return document.documentElement.dataset["motor"] === "web" || new URLSearchParams(location.search).get("motor") === "web";
}

async function montarTela(raiz: HTMLElement, motor: Motor, versaoApp: string, tela: string): Promise<void> {
  const raizDoc = document.documentElement;
  raizDoc.dataset["tema"] = motor.tema();
  motor.aoMudarTema((modo) => { raizDoc.dataset["tema"] = modo; });
  if (tela === "vitrine") { montarVitrine(raiz, motor); return; }

  // A casca tem duas telas na mesma página (F6): cada uma é montada na primeira vez que o app a abre e depois só se mostra e se esconde (as Novidades se refazem sozinhas por `novidades.aberta`,
  // as Configurações por `tela.aberta`). Nome de tela que a página não conhece (a de teste da casca) deixa tudo como está.
  const novidades = el("div", "pagina");
  const configuracoes = el("div", "config-pagina");
  novidades.hidden = configuracoes.hidden = true;
  raiz.replaceChildren(novidades, configuracoes);
  const montadas = new Set<string>();
  const abrir = async (nome: string): Promise<void> => {
    const alvo = nome === "novidades" ? novidades : nome === "configuracoes" ? configuracoes : null;
    if (alvo === null) return;
    novidades.hidden = alvo !== novidades;
    configuracoes.hidden = alvo !== configuracoes;
    if (montadas.has(nome)) return; // já montada: ela mesma se refaz ao voltar (e tenta de novo se a primeira leitura falhou)
    montadas.add(nome);
    try {
      if (alvo === novidades) await montarNovidades(alvo, motor);
      else await montarConfiguracoes(alvo, motor, versaoApp);
    } catch (e) { mostrarFalha(alvo, alvo === novidades ? "as Novidades" : "as Configurações", e); } // dentro da página: ao voltar à tela, a nova tentativa desenha por cima do aviso
  };
  motor.aoAbrirTela((nome) => { void abrir(nome); });
  await abrir(tela === "configuracoes" ? "configuracoes" : "novidades");
}

void iniciar();

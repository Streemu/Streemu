import "./estilo.css";
import type { ModoDeTema, Motor } from "./contrato";
import { el } from "./dom";
import { criarMotorFalso } from "./motor-falso";
import { iniciarMotorPonte } from "./motor-ponte";
import { montarNovidades } from "./novidades-tela";
import { ErroDaPonte, criarPonte, transporteWebview2 } from "./ponte";
import { montarVitrine } from "./vitrine";

// Parâmetros só para a prova no navegador (motor falso): ?tema=claro|escuro|auto, ?vistas=pares|nenhuma (pares = o mesmo estado das fotos do app),
// ?tela=vitrine (a vitrine dos componentes, F4) e ?casca=app (o que a casca do app já marca no HTML que entrega: nunca arranjo de celular).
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
const VERSAO_UI = "048-f5";

/**
 * Dentro do app a página fala com o app pela ponte; fora dele (navegador, host de prova, testes) usa o motor falso. Só `window.chrome.webview` não basta: o host de prova das fotos também é um
 * WebView2, sem ponte nenhuma. O que distingue o app é a casca ter entregado o HTML com o raiz já marcado `data-casca="app"` (RecursosWeb.PaginaDaCasca); o `?casca=app` da prova só é lido depois.
 */
function dentroDoApp(): boolean {
  return document.documentElement.dataset["casca"] === "app" && (globalThis as { chrome?: { webview?: unknown } }).chrome?.webview !== undefined;
}

function mostrarFalha(raiz: HTMLElement, erro: unknown): void {
  const frase = erro instanceof ErroDaPonte ? erro.frase : "Não consegui falar com o app. Saia e volte para esta tela; se continuar, reabra o Streemu.";
  const aviso = el("p", "pagina-apoio", `Não deu para abrir as Novidades. ${frase}`);
  aviso.setAttribute("role", "alert");
  raiz.replaceChildren(aviso);
}

/**
 * Dentro do app: o `app.iniciar` pode falhar (o app ainda subindo, prazo). O ouvinte de `novidades.aberta` entra ANTES dele e, enquanto a página está no aviso de falha, voltar à tela
 * tenta o início de novo; sem isso o aviso ficaria até reabrir o app.
 */
async function iniciarNoApp(raiz: HTMLElement, seguir: (motor: Motor) => Promise<void>): Promise<void> {
  const ponte = criarPonte(transporteWebview2());
  let falhou = false;
  let tentando = false;
  const tentar = async (): Promise<void> => {
    if (tentando) return;
    tentando = true;
    try {
      const { motor } = await iniciarMotorPonte(ponte, VERSAO_UI);
      falhou = false;
      await seguir(motor);
    } catch (e) {
      falhou = true;
      mostrarFalha(raiz, e);
    } finally { tentando = false; }
  };
  ponte.aoEvento("novidades.aberta", () => { if (falhou) void tentar(); });
  await tentar();
}

async function iniciar(): Promise<void> {
  const { tema, vistas, tela, casca } = lerParametros();
  const raizDoc = document.documentElement;
  const raiz = document.getElementById("raiz");
  if (!raiz) throw new Error("Elemento #raiz ausente no index.html; esperado <div id=\"raiz\">.");
  const noApp = dentroDoApp(); // antes de ler o ?casca=app da prova: só a marca do HTML da casca vale
  if (casca === "app") raizDoc.dataset["casca"] = "app";
  if (noApp) {
    // No app o tema é o da Aparência (já resolvido pelo C#, sem "auto") e a casca já marcou data-casca="app" no HTML.
    await iniciarNoApp(raiz, (motor) => montarTela(raiz, motor, tela));
    return;
  }
  // Sem tema pedido, a vitrine segue o sistema (Automático); a tela Novidades segue escura, como as fotos do T7.
  await montarTela(raiz, criarMotorFalso(vistas, tema ?? (tela === "vitrine" ? "auto" : "escuro")), tela);
}

async function montarTela(raiz: HTMLElement, motor: Motor, tela: string): Promise<void> {
  const raizDoc = document.documentElement;
  raizDoc.dataset["tema"] = motor.tema();
  motor.aoMudarTema((modo) => { raizDoc.dataset["tema"] = modo; });
  if (tela === "vitrine") { montarVitrine(raiz, motor); return; }
  const pagina = document.createElement("div");
  pagina.className = "pagina";
  raiz.replaceChildren(pagina);
  try { await montarNovidades(pagina, motor); }
  catch (e) { mostrarFalha(pagina, e); } // dentro da página: ao voltar à tela, a nova tentativa desenha por cima do aviso
}

void iniciar();

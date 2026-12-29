import "./estilo.css";
import { montarCasca } from "./casca-web";
import { montarCascaDoNavegador } from "./casca-navegador";
import type { ModoDeTema, Motor, RespostaConfig, VersaoNovidades } from "./contrato";
import { armazemDoNavegador } from "./armazem-web";
import { criarBarraFalsa } from "./barra-falsa";
import { ligarDialogosDoApp } from "./dialogo";
import { ligarRelatorDeErros, relatar } from "./erros";
import { montarBarraNoApp } from "./barra-app";
import { montarJanelaDePagina } from "./menu-janela";
import { montarControlesDoPalco } from "./telas/palco-controles";
import { ligarCatalogo } from "./telas/emotes-modelo";
import { CONFIG_PADRAO, criarMotorFalso } from "./motor-falso";
import { criarMotorWeb } from "./motor-web";
import gerado from "./novidades.gerado.json";
import { iniciarMotorPonte } from "./motor-ponte";
import { criarPonte, transporteWebview2 } from "./ponte";
import { retalhoNaPrimeiraTela } from "./retalho";
import { mostrarFalha, montarTelasDaCasca } from "./telas-casca";
import { montarVitrine } from "./vitrine";

// Parâmetros só para a prova no navegador (motor falso): ?tema=claro|escuro|auto, ?vistas=pares|nenhuma (pares = o mesmo estado das fotos do app),
// ?tela=novidades|configuracoes|vitrine|casca (a vitrine dos componentes é a F4; as Configurações, a F6; a casca com a barra lateral, a F8a) e ?casca=app (o que a casca do app já marca no HTML que entrega: nunca arranjo de celular).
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

/** O que a tela monta depois do início: o motor, a versão que o app disse e a tela da casca à vista (nula = Novidades, a primeira da casca). */
type Seguir = (motor: Motor, versaoApp: string, tela: string | null, telaId: string | null) => Promise<void>;

/**
 * Dentro do app: o `app.iniciar` pode falhar (o app ainda subindo, prazo). Os ouvintes de `novidades.aberta` e de `tela.aberta` entram ANTES dele e, enquanto a página está no aviso de falha, voltar a
 * qualquer tela tenta o início de novo (o `app.iniciar` devolve a tela de agora); sem isso o aviso ficaria até reabrir o app.
 */
async function iniciarNoApp(raiz: HTMLElement, seguir: Seguir): Promise<void> {
  const ponte = criarPonte(transporteWebview2(), {
    aoFalharOuvinte: (e) => relatar(e, "ouvinte"),
    aoFalharPedido: (e) => relatar(e, "promessa"),
  });
  ligarRelatorDeErros(ponte); // primeiro de tudo: um erro já no início é o que mais interessa
  ligarDialogosDoApp(ponte); // antes do app.iniciar: uma pergunta feita logo na entrada não se perde
  let falhou = false;
  let tentando = false;
  const tentar = async (): Promise<void> => {
    if (tentando) return;
    tentando = true;
    try {
      const { motor, versaoApp, tela, telaId } = await iniciarMotorPonte(ponte, VERSAO_UI);
      falhou = false;
      await seguir(motor, versaoApp, tela, telaId);
    } catch (e) {
      falhou = true;
      relatar(e, "tela");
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
  if (noApp && document.documentElement.dataset["tela"] === "barra") {
    // F8b: a segunda WebView2 do app, só da barra lateral (RecursosWeb.PaginaDaBarra marca o HTML). Mesmo pacote, só esta tela.
    await iniciarNoApp(raiz, async (motor) => {
      document.documentElement.dataset["tema"] = motor.tema();
      motor.aoMudarTema((modo) => { document.documentElement.dataset["tema"] = modo; });
      await montarBarraNoApp(raiz, motor);
    });
    return;
  }
  if (noApp && document.documentElement.dataset["tela"] === "menu") {
    // A janela de página (menus, pergunta por cima do palco e a caixa de denúncia; RecursosWeb.PaginaDoMenu).
    await iniciarNoApp(raiz, async (motor) => {
      document.documentElement.dataset["tema"] = motor.tema();
      motor.aoMudarTema((modo) => { document.documentElement.dataset["tema"] = modo; });
      await ligarCatalogoDe(motor);
      await montarJanelaDePagina(raiz, motor);
    });
    return;
  }
  if (noApp && document.documentElement.dataset["tela"] === "palco-controles") {
    // A faixa de controles da tela cheia e da janela pequena do palco, na janela de página por cima do vídeo.
    await iniciarNoApp(raiz, async (motor) => {
      document.documentElement.dataset["tema"] = motor.tema();
      motor.aoMudarTema((modo) => { document.documentElement.dataset["tema"] = modo; });
      void ligarCatalogoDe(motor);
      await montarControlesDoPalco(raiz, motor, papelDaFaixa());
    });
    return;
  }
  if (noApp) {
    // No app o tema é o da Aparência (já resolvido pelo C#, sem "auto") e a casca já marcou data-casca="app" no HTML.
    await iniciarNoApp(raiz, (motor, versaoApp, telaDoApp, telaId) => {
      void ligarCatalogoDe(motor); // a tela não espera: até a resposta valem os emotes que vieram na página
      return montarTela(raiz, motor, versaoApp, telaDoApp ?? "novidades", telaId);
    });
    return;
  }
  if (document.documentElement.dataset["motor"] === "web") { // o navegador de verdade (T12 do plano 045): só a página do site marca, e é a única que liga os módulos
    await montarCascaDoNavegador(raiz, gerado as unknown as readonly VersaoNovidades[], VERSAO_UI);
    return;
  }
  if (motorWebPedido()) { // ?motor=web: tentar o motor localmente, sem os módulos
    await montarTela(raiz, criarMotorWeb({ armazem: armazemDoNavegador(), versoes: gerado as unknown as readonly VersaoNovidades[] }), VERSAO_UI, tela);
    return;
  }
  if (new URLSearchParams(location.search).get("sons") === "1") { // a página de prova dos sons (só aqui, no servidor de prova; o app nunca a monta)
    const { montarProvaDeSons } = await import("./sons-prova");
    montarProvaDeSons(raiz);
    return;
  }
  if (tela === "emotes") { // spec 061, só prova: o menu de emotes sozinho, como a janelinha do app (?grupos=0|1|3 no módulo de mentira)
    const motorDaProva = criarMotorFalso(vistas, tema ?? "escuro", configDaProva(null));
    document.documentElement.dataset["tema"] = motorDaProva.tema();
    await ligarCatalogoDe(motorDaProva);
    const { montarProvaDoMenu } = await import("./emotes-prova");
    montarProvaDoMenu(raiz);
    return;
  }
  if (tela === "convite") { // spec 053: a maquete do cartão de convite que a WinForms desenha (só prova)
    document.documentElement.dataset["tema"] = tema ?? "escuro";
    const { montarProvaDoConvite } = await import("./convite-interface-prova");
    montarProvaDoConvite(raiz);
    return;
  }
  // Sem tema pedido, a vitrine segue o sistema (Automático); as telas seguem escuras, como as fotos do T7.
  // ?barra=ao-vivo mostra a barra com a própria live, "Assistindo (N)", selos, seletor de grupo e versão nova (só na casca de prova)
  const barra = tela === "casca" ? criarBarraFalsa(new URLSearchParams(location.search).get("barra"), new URLSearchParams(location.search).get("novas")) : undefined;
  const falso = criarMotorFalso(vistas, tema ?? (tela === "vitrine" ? "auto" : "escuro"), configDaProva(new URLSearchParams(location.search).get("interfaceNova")), undefined, barra);
  void ligarCatalogoDe(falso);
  await montarTela(raiz, falso, VERSAO_DE_PROVA, tela, new URLSearchParams(location.search).get("id")); // ?id=c-... abre o fichário de um amigo na prova
}

/** O catálogo de emotes do app (spec 061); sem o módulo, vale o que veio na página. */
const ligarCatalogoDe = (motor: Motor): Promise<void> => (motor.modulo === undefined ? Promise.resolve() : ligarCatalogo(motor.modulo("emotes")));

/**
 * Spec 053, só a prova: `?interfaceNova=1` (convidada, desligada), `ligada`, `live` (bloqueada) ou `erro` põe a opção "Interface nova (beta)" em Sistema e abre as Configurações nessa aba.
 * Sem o parâmetro, o padrão de sempre (a opção some, como numa conta sem convite).
 */
function configDaProva(modo: string | null): RespostaConfig {
  if (modo === null) return CONFIG_PADRAO;
  const valores = { ...CONFIG_PADRAO.valores, interfaceNova: modo === "ligada", ...(modo === "erro" ? { interfaceNovaErro: "O servidor não gravou a escolha. Tente de novo em instantes." } : {}) };
  return { valores, bloqueadas: modo === "live" ? { interfaceNova: "Disponível quando a live acabar." } : {}, irPara: "sistema" };
}

/** Motor do navegador em vez do falso. O falso continua o padrão: as fotos e as provas (`capturar.ps1`, `comparar-motores.mjs`) dependem dele. */
function motorWebPedido(): boolean {
  return new URLSearchParams(location.search).get("motor") === "web";
}

/** Em qual janela a faixa do palco está: o app marca `data-papel` no HTML (na prova, `?papel=`). */
function papelDaFaixa(): "cheia" | "pequena" {
  return (document.documentElement.dataset["papel"] ?? new URLSearchParams(location.search).get("papel")) === "pequena" ? "pequena" : "cheia";
}

async function montarTela(raiz: HTMLElement, motor: Motor, versaoApp: string, tela: string, telaId: string | null = null): Promise<void> {
  const raizDoc = document.documentElement;
  raizDoc.dataset["tema"] = motor.tema();
  motor.aoMudarTema((modo) => { raizDoc.dataset["tema"] = modo; });
  if (tela === "vitrine") { montarVitrine(raiz, motor); return; }
  if (tela === "palco-controles" && !dentroDoApp()) { await montarControlesDoPalco(raiz, motor, papelDaFaixa()); return; } // a faixa solta, na prova

  // F8a: a casca com a barra lateral (só no navegador/motor falso: dentro do app a barra ainda não aparece, vem na F8b).
  if (tela === "casca" && !dentroDoApp()) { await montarCasca(raiz, motor, versaoApp); return; }
  // A casca tem duas telas na mesma página (F6): cada uma é montada na primeira vez que o app a abre e depois só se mostra e se esconde (telas-casca.ts). Nome de tela que a página não conhece
  // (a de teste da casca) deixa tudo como está.
  raiz.replaceChildren();
  const telas = montarTelasDaCasca(raiz, motor, versaoApp);
  const retalho = motor.perfil === undefined ? undefined : retalhoNaPrimeiraTela(motor.perfil); // a cor da capa no cabeçalho: uma leitura, depois do desenho e fora do palco
  motor.aoAbrirTela((nome, id, atelie) => { retalho?.(nome); void telas.abrir(nome, id, atelie); });
  motor.aoFecharTela(() => telas.saiuDeVista()); // o app foi para uma tela WinForms: o fichário desmonta (som, laços, imagens) em vez de ficar vivo escondido
  if (!dentroDoApp()) (window as unknown as { __abrirTela?: (nome: string, id?: string) => Promise<boolean> }).__abrirTela = (nome, id) => telas.abrir(nome, id); // gancho só das provas no navegador (conferir-fichario.mjs: trocar de fichário no meio da corrida do zíper)
  const abriu = await telas.abrir(tela, telaId ?? undefined);
  if (!abriu) await telas.abrir("novidades"); // nome que a página não conhece (ou a de teste da casca)
  retalho?.(abriu ? tela : "novidades");
}

void iniciar();

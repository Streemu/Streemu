import "./estilo.css";
import type { ModoDeTema } from "./contrato";
import { criarMotorFalso } from "./motor-falso";
import { montarNovidades } from "./novidades-tela";
import { montarVitrine } from "./vitrine";

// Parâmetros só para a prova: ?tema=claro|escuro|auto, ?vistas=pares|nenhuma (pares = o mesmo estado das fotos do app),
// ?tela=vitrine (a vitrine dos componentes, F4) e ?casca=app (o que a ponte marcará no app do PC: nunca arranjo de celular).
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

async function iniciar(): Promise<void> {
  const { tema, vistas, tela, casca } = lerParametros();
  // Sem tema pedido, a vitrine segue o sistema (Automático); a tela Novidades segue escura, como as fotos do T7.
  const inicial: ModoDeTema = tema ?? (tela === "vitrine" ? "auto" : "escuro");
  const motor = criarMotorFalso(vistas, inicial);
  const raizDoc = document.documentElement;
  raizDoc.dataset["tema"] = motor.tema();
  motor.aoMudarTema((modo) => { raizDoc.dataset["tema"] = modo; });
  if (casca === "app") raizDoc.dataset["casca"] = "app";
  const raiz = document.getElementById("raiz");
  if (!raiz) throw new Error("Elemento #raiz ausente no index.html; esperado <div id=\"raiz\">.");
  if (tela === "vitrine") { montarVitrine(raiz, motor); return; }
  const pagina = document.createElement("div");
  pagina.className = "pagina";
  raiz.replaceChildren(pagina);
  await montarNovidades(pagina, motor);
}

void iniciar();

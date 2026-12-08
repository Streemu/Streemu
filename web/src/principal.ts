import "./estilo.css";
import { criarMotorFalso } from "./motor-falso";
import { montarNovidades } from "./novidades-tela";

// Parâmetros só para a prova (T7): ?tema=claro e ?vistas=pares|nenhuma (pares = o mesmo estado das fotos do app).
function lerParametros(): { tema: string; vistas: string | null } {
  const q = new URLSearchParams(location.search);
  return { tema: q.get("tema") ?? "escuro", vistas: q.get("vistas") };
}

async function iniciar(): Promise<void> {
  const { tema, vistas } = lerParametros();
  document.documentElement.dataset["tema"] = tema;
  const raiz = document.getElementById("raiz");
  if (!raiz) throw new Error("Elemento #raiz ausente no index.html; esperado <div id=\"raiz\">.");
  const pagina = document.createElement("div");
  pagina.className = "pagina";
  raiz.replaceChildren(pagina);
  await montarNovidades(pagina, criarMotorFalso(vistas));
}

void iniciar();

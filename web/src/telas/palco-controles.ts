// A faixa de controles solta (`palco-controles`): a mesma barra do palco dentro da janela de página que o app põe sobre o vídeo em tela cheia e na janela pequena.
// Aparece ao mexer o mouse e some em ~2,5 s; não some com foco de teclado nem com um controle em uso. Só o app sabe esconder a janela, então a página avisa (`palco.controles`).

import "./palco.css";
import { el } from "../dom";
import type { Motor } from "../contrato";
import {
  PASSO_DO_VOLUME, faltaParaSumir, liveDosControles, novoGesto, teclaDoPalco, type EstadoDoPalcoWeb, type PapelDaFaixa,
} from "./palco-modelo";
import { criarBarra, criarComandos, criarFotos, escrever, type Barra } from "./palco-barra";

export async function montarControlesDoPalco(raiz: HTMLElement, motor: Motor, papel: PapelDaFaixa): Promise<void> {
  const armazem = motor.modulo<EstadoDoPalcoWeb>("palco");
  // a janela é da altura da barra: a recusa aparece na própria linha dela e este parágrafo só a anuncia ao leitor de tela
  const recusa = el("p", "pl-recusa somente-leitor");
  recusa.setAttribute("role", "alert");
  const comandos = criarComandos(armazem, (f) => { escrever(recusa, f); if (f !== "") barra.avisar(f); barra.volume(); });
  // o menu de emotes é outra janela: enquanto ele está aberto a faixa espera, mesmo com o mouse fora dela
  const comMenu: typeof comandos = {
    ...comandos,
    async emotes(id, ancora) {
      menusAbertos++;
      reavaliar();
      try { return await comandos.emotes(id, ancora); }
      finally { menusAbertos--; mexeu(); }
    },
  };
  const barra: Barra = criarBarra(comMenu, criarFotos(armazem), {
    focar: () => {}, fixar: () => {}, reagir: () => barra.reagir(),
    // foco num botão segura a faixa à vista: quem terminou de escrever quer o vídeo de volta
    fechouOCampo: () => { if (document.activeElement instanceof HTMLElement) document.activeElement.blur(); mexeu(); },
  });
  const faixa = el("div", "pl-faixa", undefined, [recusa, barra.elemento]);
  raiz.replaceChildren(faixa);
  raiz.classList.add("pl-solta");

  let ultimoMovimento = performance.now();
  let emUso = false;
  let menusAbertos = 0; // um clique novo pode chegar antes de o pedido anterior terminar
  let visivel = true;
  let prazo = 0;
  let ultimoGesto: number | null = null;
  let ultimoAviso: string | null = null;

  function mostrar(v: boolean): void {
    if (v === visivel) return;
    visivel = v;
    faixa.classList.toggle("sumida", !v);
    document.documentElement.classList.toggle("pl-sem-cursor", !v);
    // quem esconde a janela é o app; se ele não atender, o conteúdo some e fica o fundo opaco da janela (nada a dizer à pessoa)
    armazem.acao("controles", { visiveis: v }).catch(() => {});
  }

  function reavaliar(): void {
    clearTimeout(prazo);
    const falta = faltaParaSumir({ ultimoMovimento, agora: performance.now(), emUso: emUso || menusAbertos > 0, focoDeTeclado: faixa.querySelector(":focus-visible") !== null });
    if (falta === null) return;
    if (falta === 0) mostrar(false);
    else prazo = window.setTimeout(reavaliar, falta);
  }

  function mexeu(): void {
    ultimoMovimento = performance.now();
    mostrar(true);
    reavaliar();
  }

  function desenhar(e: EstadoDoPalcoWeb): void {
    const g = novoGesto(ultimoGesto, e.gesto);
    ultimoGesto = g.n;
    const live = liveDosControles(e, papel);
    faixa.hidden = live === null;
    if (live === null) return;
    barra.atualizar(live, { focado: false, fixado: false, podeFocar: false, telaCheia: e.telaCheia === live.id, atalhoPequena: e.atalhoPequena, mostrarReacoes: e.mostrarReacoes, animarEmotes: e.animarEmotes });
    if (g.gesto !== null && g.gesto.id === live.id) {
      mexeu(); // primeiro: a faixa precisa estar à vista para o campo receber o foco
      if (g.gesto.tipo === "reagir") barra.reagir();
    }
    if (e.aviso !== null && e.aviso !== ultimoAviso) { barra.avisar(e.aviso); mexeu(); }
    ultimoAviso = e.aviso;
  }

  document.addEventListener("pointermove", mexeu);
  document.addEventListener("pointerdown", () => { emUso = true; mexeu(); });
  for (const fim of ["pointerup", "pointercancel"]) document.addEventListener(fim, () => { emUso = false; mexeu(); });
  document.addEventListener("focusin", reavaliar);
  document.addEventListener("focusout", () => window.setTimeout(reavaliar, 0));
  document.addEventListener("keydown", (ev) => {
    mexeu();
    const e = armazem.estado;
    const live = e === undefined ? null : liveDosControles(e, papel);
    if (live === null) return;
    const alvo = ev.target instanceof Element ? ev.target : null;
    const t = teclaDoPalco(ev.key, alvo?.matches('input[type="range"]') ? "deslizante" : "peca", ev.ctrlKey || ev.metaKey || ev.altKey);
    if (t === null || ev.defaultPrevented) return;
    ev.preventDefault();
    if (t.tipo === "sair") void comandos.agir("tecla", { id: live.id, tecla: "esc" });
    else if (t.tipo === "telaCheia") void comandos.agir("telaCheia", { id: live.id });
    else if (t.tipo === "reagir") { if (!ev.repeat) barra.reagir(); }
    else if (live.previa) return;
    else if (t.tipo === "mudo") comandos.mudo(live.id);
    else { comandos.volume(live.id, comandos.volumeDe(live) + t.passos * PASSO_DO_VOLUME); barra.volume(); }
  });

  armazem.aoMudar(desenhar);
  desenhar(await armazem.obter());
  reavaliar();
}

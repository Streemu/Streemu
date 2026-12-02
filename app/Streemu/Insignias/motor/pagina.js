/* Página host da insígnia (spec 042, seção Insígnias). O app manda os dados com PostWebMessageAsJson depois do "iniciada":
     { tipo: "insignia", manifest: {...}, base: "mumu-shiny/", leve: bool, fundo: "#rrggbb" }   monta a insignia e toca a abertura
     { tipo: "leve", leve: bool }                                                            liga/desliga o modo leve com a insignia aberta
     { tipo: "fundo", fundo: "#rrggbb" }                                                     o tema do app mudou com a insignia aberta
   A página responde ao app com { tipo: "iniciada" | "aberta" | "fechar" | "erro", texto? }. */
(function () {
  "use strict";
  const ponte = window.chrome && window.chrome.webview;
  const enviar = (msg) => { try { if (ponte) ponte.postMessage(msg); } catch (_) { /* o app já fechou a janela */ } };
  const reduz = window.matchMedia("(prefers-reduced-motion: reduce)");
  let insignia = null, leveDoApp = false;

  // Modo leve = o app pediu (live no ar, assistindo, jogo em tela cheia) OU a pessoa desligou as animações do Windows: sem foil, sem efeitos animados, abertura simples.
  const leve = () => leveDoApp || reduz.matches;
  const aplicarLeve = () => { if (insignia) insignia.definirLeve(leve()); };
  if (reduz.addEventListener) reduz.addEventListener("change", aplicarLeve);

  const definirFundo = (cor) => { if (cor && /^#[0-9a-f]{6}$/i.test(cor)) document.documentElement.style.setProperty("--fundo", cor); };

  function montar(d) {
    if (insignia) { insignia.destruir(); insignia = null; }
    definirFundo(d.fundo);
    leveDoApp = !!d.leve;
    try {
      insignia = window.MotorInsignia.montar(document.getElementById("insignia"), d.manifest, d.base, { leve: leve() });
      insignia.abrir().then(() => enviar({ tipo: "aberta" }));
    } catch (e) {
      enviar({ tipo: "erro", texto: String(e && e.message || e) });
    }
  }

  if (ponte) {
    ponte.addEventListener("message", (e) => {
      const d = e.data;
      if (!d || typeof d !== "object") return;
      if (d.tipo === "insignia") montar(d);
      else if (d.tipo === "leve") { leveDoApp = !!d.leve; aplicarLeve(); }
      else if (d.tipo === "fundo") definirFundo(d.fundo);
    });
  }

  document.getElementById("fechar").addEventListener("click", () => enviar({ tipo: "fechar" }));
  document.addEventListener("keydown", (e) => { if (e.key === "Escape") { e.preventDefault(); enviar({ tipo: "fechar" }); } });
  for (const nome of ["contextmenu", "dragstart", "selectstart"]) document.addEventListener(nome, (e) => e.preventDefault());

  window.addEventListener("error", (e) => enviar({ tipo: "erro", texto: String(e.message || "erro") }));
  enviar({ tipo: "iniciada" });
})();

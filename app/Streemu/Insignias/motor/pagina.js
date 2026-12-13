/* Página host da insígnia (spec 042, seção Insígnias). O app manda os dados com PostWebMessageAsJson depois do "iniciada":
     { tipo: "insignia", manifest: {...}, base: "https://insignia.streemu.invalid/mumu-shiny/", leve: bool, fundo: "#rrggbb", som: bool }   monta a insignia e toca a abertura
       som = a opção de sons do app deixa tocar; só a única usa: o ambiente "nuvens passando" da revelação (revelacao-som.js), sem a música, e mudo no modo leve (spec 042, 14.4)
     { tipo: "leve", leve: bool }                                                            liga/desliga o modo leve com a insignia aberta
     { tipo: "fundo", fundo: "#rrggbb" }                                                     o tema do app mudou com a insignia aberta
   A página responde ao app com { tipo: "iniciada" | "aberta" | "fechar" | "erro", texto? } (e { tipo: "medida" } só na medição de Debug, ver abaixo).
   O app entrega esta página por NavigateToString (InsigniaInterativa.PaginaComEndereco), por isso as camadas vêm com o endereço completo em "base". */
(function () {
  "use strict";
  const scriptT0 = Math.round(performance.now() * 10) / 10;
  const ponte = window.chrome && window.chrome.webview;
  const enviar = (msg) => { try { if (ponte) ponte.postMessage(msg); } catch (_) { /* o app já fechou a janela */ } };
  const reduz = window.matchMedia("(prefers-reduced-motion: reduce)");
  let insignia = null, leveDoApp = false, somDoApp = false, unica = false, aberta = false;

  // Medição (só quando o app pede, em Debug ou teste: STREEMU_TEST_INSIGNIA_MEDIR): tempos da abertura, tempo de cada quadro e tarefas longas. Vai ao app em { tipo: "medida" }.
  let medida = null;
  const agora = () => Math.round(performance.now() * 10) / 10;
  function iniciarMedida() {
    const m = medida = { t: { script: scriptT0 }, quadros: [], longtasks: [], loaf: [], imgs: {}, fases: [], visivel: document.visibilityState, acabou: false };
    const observar = (tipo, destino, extra) => {
      try {
        const po = new PerformanceObserver((lista) => { for (const e of lista.getEntries()) destino.push(extra(e)); });
        po.observe({ type: tipo, buffered: true });
      } catch (_) { /* este navegador não conhece o tipo */ }
    };
    observar("longtask", m.longtasks, (e) => [Math.round(e.startTime), Math.round(e.duration)]);
    observar("long-animation-frame", m.loaf, (e) => [Math.round(e.startTime), Math.round(e.duration), Math.round(e.blockingDuration || 0)]);
    observar("paint", [], (e) => { m.t[e.name] = Math.round(e.startTime * 10) / 10; return 0; });
    let ultimo = 0;
    const laco = (t) => {
      if (m.acabou) return;
      if (ultimo) m.quadros.push([Math.round(t), Math.round((t - ultimo) * 10) / 10]);
      ultimo = t;
      requestAnimationFrame(laco);
    };
    requestAnimationFrame((t) => { m.t.primeiroQuadro = Math.round(t * 10) / 10; laco(t); });
  }
  function medirImagens() {
    if (!medida) return;
    for (const img of document.images) {
      const nome = (img.getAttribute("src") || "").split("/").pop();
      img.decode().then(() => { medida.imgs[nome] = agora(); }, () => { medida.imgs[nome] = -1; });
    }
  }
  document.addEventListener("securitypolicyviolation", (e) => { if (medida) medida.csp = (medida.csp || []).concat([e.violatedDirective + " " + e.blockedURI]); });
  // os foils de canvas do Costura são gerados depois da abertura: espera a fila esvaziar (no máximo ~2,5 s) para a medida incluí-los
  function esperarFila(n) {
    const mc = window.MotorCostura;
    if (mc && mc.fila && mc.fila() > 0 && n < 17) { setTimeout(() => esperarFila(n + 1), 150); return; }
    setTimeout(terminarMedida, n ? 300 : 0);
  }
  function terminarMedida() {
    const m = medida; if (!m || m.acabou) return;
    m.acabou = true;
    const q = m.quadros.map((x) => x[1]).sort((a, b) => a - b);
    const abertura = m.quadros.filter((x) => x[0] >= m.t.montar && x[0] <= m.t.aberta).map((x) => x[1]).sort((a, b) => a - b);
    const resumo = (v) => v.length ? { n: v.length, p50: v[Math.floor(v.length * 0.5)], p95: v[Math.floor(v.length * 0.95)], pior: v[v.length - 1], acima33: v.filter((x) => x > 33.4).length, acima50: v.filter((x) => x > 50).length, acima100: v.filter((x) => x > 100).length } : null;
    m.resumoTudo = resumo(q); m.resumoAbertura = resumo(abertura);
    m.lentos = m.quadros.filter((x) => x[1] > 20).map((x) => x.join("@")).join(" ");
    m.piores = m.quadros.slice().sort((a, b) => b[1] - a[1]).slice(0, 8);
    m.quadros = undefined;
    // motor Costura (se for a carta): nível de qualidade escolhido, medidas dele e o custo de cada etapa da montagem ({n, d} síncrono; {n, passo, cpu} tarefa da fila)
    try {
      if (insignia && insignia.qualidade) { m.qualidade = insignia.qualidade; m.costuraMedidas = insignia.medidas; }
      if (window.MotorCostura && window.MotorCostura.marcas) m.marcasCostura = window.MotorCostura.marcas.map((x) => x.passo != null ? x.n + " passo=" + x.passo + " cpu=" + x.cpu : x.n + " d=" + x.d);
    } catch (e) { /* medição nunca quebra a carta */ }
    const r1 = (n) => Math.round(n * 10) / 10;
    const nav = performance.getEntriesByType("navigation")[0];
    if (nav) m.navegacao = { inicio: r1(nav.startTime), buscar: r1(nav.fetchStart), pedido: r1(nav.requestStart), resposta: r1(nav.responseStart), fim: r1(nav.responseEnd), dom: r1(nav.domInteractive), carregado: r1(nav.loadEventEnd) };
    m.recursos = performance.getEntriesByType("resource").map((e) => [e.name.split("/").pop(), r1(e.startTime), r1(e.requestStart), r1(e.responseEnd)]);
    enviar({ tipo: "medida", medida: m });
  }

  // Modo leve = o app pediu (live no ar, assistindo, jogo em tela cheia) OU a pessoa desligou as animações do Windows: sem foil, sem efeitos animados, abertura simples.
  const leve = () => leveDoApp || reduz.matches;
  const aplicarLeve = () => { if (insignia) insignia.definirLeve(leve()); ambiente(); };

  /* Ambiente da carta única: entra assim que a frente aparece para a pessoa (a fase "unica:giro" da abertura, o flash com a insígnia surgindo; o ambiente sobe devagar, em 4 s) e só sai com a janela, ou com o modo
     leve (a live começou, o jogo abriu); voltando do leve, entra de novo. O AudioContext nasce sem gesto dentro da página: o app abre a WebView2 com a autoplay liberada
     (InsigniaInterativa). Falha de áudio nunca quebra a carta (o SomRevelacao engole os erros). */
  const ATRASO_AMBIENTE = 0.8; // conta do selo "ÚNICA": selo (450 ms) + pausa (500 ms) até o flash; 0,8 s entra ~150 ms antes da frente, pedido em 2026-12-02 para casar com o flash
  function ambiente() {
    const som = window.SomRevelacao;
    if (!som) return;
    try {
      if (somDoApp && unica && aberta && !leve()) som.ambiente(ATRASO_AMBIENTE);
      else som.pararAmbiente();
    } catch (_) { /* sem som, a carta segue */ }
  }
  function calar() { try { if (window.SomRevelacao) window.SomRevelacao.parar(); } catch (_) { /* nada a parar */ } }
  if (reduz.addEventListener) reduz.addEventListener("change", aplicarLeve);

  const definirFundo = (cor) => { if (cor && /^#[0-9a-f]{6}$/i.test(cor)) document.documentElement.style.setProperty("--fundo", cor); };

  function montar(d) {
    if (d.medir && !medida) iniciarMedida();
    if (medida) medida.t.montar = agora();
    if (insignia) { insignia.destruir(); insignia = null; }
    definirFundo(d.fundo);
    leveDoApp = !!d.leve;
    const raridade = d.manifest && typeof d.manifest.raridade === "string" ? d.manifest.raridade.normalize("NFD").replace(/[\u0300-\u036f]/g, "").toLowerCase() : ""; // o manifesto diz "única"
    somDoApp = d.som === true; unica = raridade === "unica"; aberta = false;
    calar();
    try {
      const t0 = performance.now(), marcas = { tipo: "marcas" };
      insignia = window.MotorInsignia.montar(document.getElementById("insignia"), d.manifest, d.base, { leve: leve(), pausa: d.pausa, marca: (n) => { if (medida) medida.fases.push([n, agora()]); if (n === "unica:selo") { aberta = true; ambiente(); } } });
      marcas.montou = performance.now() - t0;
      if (medida) { medida.t.montado = agora(); medirImagens(); }
      const imgs = Array.from(document.querySelectorAll("#insignia img"));
      const pronta = Promise.all(imgs.map((i) => i.decode().catch(() => {}))).then(() => { marcas.decodificou = performance.now() - t0; });
      const abertura = insignia.abrir();
      requestAnimationFrame(() => requestAnimationFrame(() => { marcas.quadro = performance.now() - t0; pronta.then(() => enviar(marcas)); }));
      abertura.then(() => {
        enviar({ tipo: "aberta" });
        aberta = true; ambiente();
        if (medida) { medida.t.aberta = agora(); setTimeout(() => esperarFila(0), 700); }
      });
    } catch (e) {
      enviar({ tipo: "erro", texto: String(e && e.message || e) });
    }
  }

  if (ponte) {
    ponte.addEventListener("message", (e) => {
      const d = e.data;
      if (!d || typeof d !== "object") return;
      if (d.tipo === "insignia") montar(d);
      else if (d.tipo === "limpar") { calar(); aberta = false; if (insignia) { insignia.destruir(); insignia = null; } } // o cartão fechou: a página espera, vazia, o próximo
      else if (d.tipo === "leve") { leveDoApp = !!d.leve; aplicarLeve(); }
      else if (d.tipo === "fundo") definirFundo(d.fundo);
    });
  }

  const fechar = () => { calar(); enviar({ tipo: "fechar" }); };
  document.getElementById("fechar").addEventListener("click", fechar);
  document.addEventListener("keydown", (e) => { if (e.key === "Escape") { e.preventDefault(); fechar(); } });
  window.addEventListener("pagehide", calar);
  for (const nome of ["contextmenu", "dragstart", "selectstart"]) document.addEventListener(nome, (e) => e.preventDefault());

  window.addEventListener("error", (e) => enviar({ tipo: "erro", texto: String(e.message || "erro") }));
  enviar({ tipo: "iniciada" });
})();
